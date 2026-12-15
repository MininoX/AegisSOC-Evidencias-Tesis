using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using Npgsql;

var roleNames = new HashSet<string>(["admin", "operator", "viewer"], StringComparer.Ordinal);
var severityNames = new HashSet<string>(["informational", "low", "medium", "high", "critical", "unknown"], StringComparer.Ordinal);
var incidentStatuses = new HashSet<string>(["open", "investigating", "contained", "resolved", "closed"], StringComparer.Ordinal);
var assetCriticalities = new HashSet<string>(["low", "medium", "high", "critical"], StringComparer.Ordinal);
var integrationTypes = new HashSet<string>(["pfsense-suricata", "wazuh", "checkmk", "vmware", "ollama"], StringComparer.Ordinal);
var db = BuildConnectionString();

// The bootstrap is an offline console operation; the web API has no public setup endpoint.
if (args.Length > 0 && args[0] == "bootstrap-admin")
{
    await BootstrapAdminAsync(db);
    return;
}

var builder = WebApplication.CreateBuilder(args);
var keyPath = Environment.GetEnvironmentVariable("AEGISSOC_KEYRING") ?? (builder.Environment.IsDevelopment() ? Path.Combine(builder.Environment.ContentRootPath, ".keys") : "/home/aegissoc/secrets/dpkeys");
Directory.CreateDirectory(keyPath);
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keyPath)).SetApplicationName("AegisSOC");
builder.Services.Configure<ForwardedHeadersOptions>(o => { o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto; o.KnownProxies.Add(IPAddress.Loopback); });
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "aegissoc.sid";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.Path = "/api/v1";
    options.SlidingExpiration = false;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
    options.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    options.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
    options.Events.OnValidatePrincipal = async c =>
    {
        var idText = c.Principal?.FindFirstValue(ClaimTypes.NameIdentifier); var role = c.Principal?.FindFirstValue(ClaimTypes.Role); var versionText = c.Principal?.FindFirstValue("sessionVersion");
        if (!Guid.TryParse(c.Principal?.FindFirstValue("sessionId"), out var sid) || !Guid.TryParse(idText, out var uid) || !int.TryParse(versionText, out var sessionVersion)) { c.RejectPrincipal(); await c.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme); return; }
        try
        {
            await using var connection = new NpgsqlConnection(db); await connection.OpenAsync();
            var valid = await SessionPolicy.ValidateAsync(connection, sid, uid, role, sessionVersion);
            if (valid && role != "admin")
            {
                var scope = await QueryOneAsync(connection, $"SELECT s.id AS site_id,{RequestScope.SiteRequired} AS required FROM app_user u LEFT JOIN site s ON s.id=u.site_id AND s.organization_id IS NOT NULL WHERE u.id=@id AND u.role=@role AND u.session_version=@version AND u.enabled", ("id", uid), ("role", role), ("version", sessionVersion));
                valid = scope.Count > 0 && (scope["site_id"] is Guid || !(bool)scope["required"]!);
                if (valid) RequestScope.SetSite(c.Principal!, scope["site_id"] as Guid?);
            }
            if (!valid) { c.RejectPrincipal(); await c.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme); }
        }
        catch { c.RejectPrincipal(); await c.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme); }
    };
});
builder.Services.AddAuthorization(o =>
{
    o.AddPolicy("viewer", p => p.RequireAuthenticatedUser().RequireRole("admin", "operator", "viewer"));
    o.AddPolicy("operator", p => p.RequireAuthenticatedUser().RequireRole("admin", "operator"));
    o.AddPolicy("admin", p => p.RequireAuthenticatedUser().RequireRole("admin"));
});
var ollamaTimeoutSecondsText = Environment.GetEnvironmentVariable("OLLAMA_TIMEOUT_SECONDS");
var ollamaTimeoutSeconds = string.IsNullOrWhiteSpace(ollamaTimeoutSecondsText)
    ? 600
    : int.TryParse(ollamaTimeoutSecondsText, out var configuredOllamaTimeoutSeconds) &&
      configuredOllamaTimeoutSeconds is >= 60 and <= 1800
        ? configuredOllamaTimeoutSeconds
        : throw new InvalidOperationException("OLLAMA_TIMEOUT_SECONDS debe ser un entero entre 60 y 1800.");
builder.Services.AddHttpClient("ollama", client =>
{
    client.Timeout = TimeSpan.FromSeconds(ollamaTimeoutSeconds);
});
builder.Services.AddHttpClient("integrations", client => { client.Timeout = TimeSpan.FromSeconds(12); });
var runCollectors = !string.Equals(Environment.GetEnvironmentVariable("AEGISSOC_RUN_COLLECTORS"), "false", StringComparison.OrdinalIgnoreCase);
if (runCollectors) builder.Services.AddHostedService<IntegrationWorker>(sp => new IntegrationWorker(db, sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<IntegrationWorker>>()));
builder.Services.AddRateLimiter(o => o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
    ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
    { Window = TimeSpan.FromMinutes(1), PermitLimit = 8, QueueLimit = 0, AutoReplenishment = true })));
builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);
builder.Services.AddSingleton<AiWorkQueue>(sp => new AiWorkQueue(db, sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<AiWorkQueue>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<AiWorkQueue>());
builder.Services.AddHostedService<RetentionWorker>(sp => new RetentionWorker(db, sp.GetRequiredService<ILogger<RetentionWorker>>()));
var app = builder.Build();
app.MapConsoleEndpoints(db);
SocOperations.MapEndpoints(app, db);
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.Equals("/health"))
        ctx.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
    await next();
});
app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (Npgsql.PostgresException ex) when (!ctx.Response.HasStarted)
    {
        app.Logger.LogError(ex, "Database operation failed: {TraceId}", ctx.TraceIdentifier);
        var conflict = ex.SqlState is "23505" or "23503";
        ctx.Response.StatusCode = conflict ? 409 : ex.SqlState.StartsWith("22") || ex.SqlState == "23514" ? 400 : 500;
        await ctx.Response.WriteAsJsonAsync(new { error = conflict ? "El registro ya existe o está relacionado con otros datos." : ctx.Response.StatusCode == 400 ? "Revisa los valores ingresados y la dirección IP." : "No se pudo completar la operación. Vuelve a intentarlo.", traceId = ctx.TraceIdentifier });
    }
    catch (ArgumentException ex) when (!ctx.Response.HasStarted) { ctx.Response.StatusCode = 400; await ctx.Response.WriteAsJsonAsync(new { error = ex.Message }); }
    catch (Exception ex) when (!ctx.Response.HasStarted && ex is not OperationCanceledException)
    {
        app.Logger.LogError(ex, "Operation failed: {TraceId}", ctx.TraceIdentifier); ctx.Response.StatusCode = 500; await ctx.Response.WriteAsJsonAsync(new { error = "No se pudo completar la operación. Reintenta y comunica el identificador si el problema continúa.", traceId = ctx.TraceIdentifier });
    }
});
app.UseForwardedHeaders();
app.Use(async (ctx, next) =>
{
    AuditConnection.Current.Value = AuditConnection.Capture(ctx);
    try { await next(); }
    finally { AuditConnection.Current.Value = null; }
});
app.UseRateLimiter();
app.UseAuthentication();

// Validate JSON objects once, including malformed requests, before business operations.
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Method is "POST" or "PUT" or "PATCH" && ctx.Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) == true)
    {
        ctx.Request.EnableBuffering();
        try
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            if (body.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("El contenido debe ser un objeto JSON.");
            if (body.RootElement.TryGetProperty("enabled", out var enabled) && enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException("El estado habilitado debe ser Sí o No.");
            if (body.RootElement.TryGetProperty("config", out var config) && config.ValueKind != JsonValueKind.Object) throw new ArgumentException("La configuración de la fuente debe ser un objeto.");
        }
        catch (JsonException) { ctx.Response.StatusCode = 400; await ctx.Response.WriteAsJsonAsync(new { error = "El contenido enviado no es JSON válido." }); return; }
        finally { ctx.Request.Body.Position = 0; }
    }
    await next();
});

// Double-submit CSRF check. Angular's HttpClient sends XSRF-TOKEN as X-XSRF-TOKEN.
app.Use(async (ctx, next) =>
{
    var method = ctx.Request.Method;
    var unsafeMethod = method is "POST" or "PUT" or "PATCH" or "DELETE";
    var exempt = ctx.Request.Path.Equals("/api/v1/auth/login") || ctx.Request.Path.Equals("/api/v1/auth/csrf");
    if (unsafeMethod && !exempt && ctx.Request.Cookies.ContainsKey("aegissoc.sid"))
    {
        var cookie = ctx.Request.Cookies["XSRF-TOKEN"];
        var header = ctx.Request.Headers["X-XSRF-TOKEN"].FirstOrDefault();
        if (string.IsNullOrEmpty(cookie) || string.IsNullOrEmpty(header) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(cookie), Encoding.UTF8.GetBytes(header)))
        { ctx.Response.StatusCode = 400; await ctx.Response.WriteAsJsonAsync(new { error = "CSRF validation failed." }); return; }
    }
    await next();
});
app.UseAuthorization();

app.MapGet("/health", async Task<IResult> () =>
{
    try { await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var cmd = new NpgsqlCommand("SELECT id FROM app_session LIMIT 0; SELECT job_id,title FROM ai_analysis LIMIT 0; SELECT id FROM incident_comment LIMIT 0; SELECT rule_id FROM correlation_consumed LIMIT 0; SELECT site_id FROM app_user LIMIT 0; SELECT acknowledged_at FROM normalized_event LIMIT 0; SELECT site_id,session_version FROM ai_job LIMIT 0; SELECT local_ip,external_ip,external_ip_source FROM audit_log LIMIT 0; SELECT 1", c); await cmd.ExecuteScalarAsync(); return Results.Ok(new { status = "ok", database = "ok" }); }
    catch { return Results.Problem("La base de datos o sus migraciones no están disponibles.", statusCode: 503); }
});

var auth = app.MapGroup("/api/v1/auth");
auth.MapGet("/csrf", (HttpContext ctx) =>
{
    var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    ctx.Response.Cookies.Append("XSRF-TOKEN", token, new CookieOptions { HttpOnly = false, Secure = !app.Environment.IsDevelopment() || ctx.Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = TimeSpan.FromMinutes(30) });
    return Results.Ok(new { csrfToken = token });
});
auth.MapPost("/login", async Task<IResult> (LoginRequest request, HttpContext ctx) =>
{
    if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrEmpty(request.Password)) return Results.BadRequest(new { error = "Usuario y contraseña requeridos." });
    await using var c = new NpgsqlConnection(db); await c.OpenAsync();
    await using var q = new NpgsqlCommand($"SELECT u.id,username,display_name,password_hash,role,enabled,locked_until,session_version,s.id,{RequestScope.SiteRequired} FROM app_user u LEFT JOIN site s ON s.id=u.site_id AND s.organization_id IS NOT NULL WHERE lower(username)=lower(@u)", c);
    q.Parameters.AddWithValue("u", request.Username.Trim());
    await using var r = await q.ExecuteReaderAsync();
    if (!await r.ReadAsync()) { await Task.Delay(Random.Shared.Next(180, 320)); return Results.Unauthorized(); }
    var id = r.GetGuid(0); var username = r.GetString(1); var name = r.GetString(2); var hash = r.GetString(3); var role = r.GetString(4); var enabled = r.GetBoolean(5); var locked = r.IsDBNull(6) ? (DateTimeOffset?)null : new DateTimeOffset(DateTime.SpecifyKind(r.GetDateTime(6), DateTimeKind.Utc)); var sessionVersion = r.GetInt32(7);
    var site = r.IsDBNull(8) ? (Guid?)null : r.GetGuid(8); var siteRequired = r.GetBoolean(9);
    await r.CloseAsync();
    if (!enabled || (locked.HasValue && locked.Value > DateTimeOffset.UtcNow) || !VerifyPassword(request.Password, hash))
    {
        await using var bad = new NpgsqlCommand("UPDATE app_user SET failed_logins=failed_logins+1, locked_until=CASE WHEN failed_logins+1>=5 THEN now()+interval '15 minutes' ELSE locked_until END, updated_at=now() WHERE id=@id", c); bad.Parameters.AddWithValue("id", id); await bad.ExecuteNonQueryAsync();
        await AuditAsync(c, username, "auth.login_failed", "user", id.ToString(), new { });
        await Task.Delay(Random.Shared.Next(180, 320)); return Results.Unauthorized();
    }
    if (role != "admin" && siteRequired && site is null) return Results.Forbid();
    await using (var ok = new NpgsqlCommand("UPDATE app_user SET failed_logins=0,locked_until=NULL,last_login_at=now(),updated_at=now() WHERE id=@id", c)) { ok.Parameters.AddWithValue("id", id); await ok.ExecuteNonQueryAsync(); }
    var sessionId = await SessionPolicy.CreateAsync(c, id);
    var principal = MakePrincipal(id, username, name, role, sessionVersion, sessionId);
    RequestScope.SetSite(principal, role == "admin" ? null : site);
    await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, new AuthenticationProperties { IsPersistent = false, AllowRefresh = false, ExpiresUtc = DateTimeOffset.MaxValue });
    await ConsoleEndpoints.AuditAsync(c, principal, "auth.login", "user", id.ToString(), new { });
    return Results.Ok(new { expiresAt = SessionPolicy.ExpiresAt(await SessionPolicy.ReadAsync(c)), user = new { id, username, displayName = name, role, siteId = RequestScope.SiteId(principal) } });
}).RequireRateLimiting("login");
auth.MapGet("/me", async (HttpContext ctx) => { await using var c = new NpgsqlConnection(db); await c.OpenAsync(); return Results.Ok(new { expiresAt = SessionPolicy.ExpiresAt(await SessionPolicy.ReadAsync(c)), user = new { id = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), username = ctx.User.Identity?.Name, displayName = ctx.User.FindFirstValue("displayName"), role = ctx.User.FindFirstValue(ClaimTypes.Role), siteId = RequestScope.SiteId(ctx.User) } }); }).RequireAuthorization("viewer");
auth.MapPost("/logout", async Task<IResult> (HttpContext ctx, ClaimsPrincipal user) =>
{
    await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    ctx.Response.Cookies.Delete("XSRF-TOKEN", new CookieOptions { Path = "/", Secure = !app.Environment.IsDevelopment() || ctx.Request.IsHttps, SameSite = SameSiteMode.Strict });
    try
    {
        await using var c = new NpgsqlConnection(db); await c.OpenAsync();
        await using var revoke = new NpgsqlCommand("DELETE FROM app_session WHERE user_id=@id; UPDATE app_user SET session_version=session_version+1 WHERE id=@id", c);
        revoke.Parameters.AddWithValue("id", Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!)); await revoke.ExecuteNonQueryAsync();
        await ConsoleEndpoints.AuditAsync(c, user, "auth.logout", "user", user.FindFirstValue(ClaimTypes.NameIdentifier), new { });
    }
    catch (Exception ex) { app.Logger.LogError(ex, "Could not persist logout revocation; browser cookie removed"); }
    return Results.NoContent();
}).RequireAuthorization("viewer");

// Operational reads are available to all authenticated roles in this deployment.
app.MapGet("/api/v1/dashboard/summary", async Task<IResult> (ClaimsPrincipal user) =>
{
    await using var c = await RequestScope.OpenAsync(db, user);
    var metrics = await QueryOneAsync(c, "SELECT (SELECT count(*) FROM incident WHERE status IN ('open','investigating','contained')) AS \"openIncidents\",(SELECT count(*) FROM normalized_event WHERE severity='critical' AND occurred_at>=now()-interval '24 hours') AS \"criticalEvents24h\",(SELECT count(*) FROM asset) AS \"assetsMonitored\",(SELECT count(*) FROM integration_config WHERE enabled AND health='healthy') AS \"integrationsHealthy\",(SELECT count(*) FROM integration_config WHERE enabled) AS \"integrationsEnabled\"");
    var incidents = await QueryAsync(c, "SELECT i.id,i.incident_number AS \"incidentNumber\",i.title,i.severity,i.status,i.last_seen AS \"lastSeen\",i.assigned_to AS \"assignedTo\",a.asset_key AS \"assetKey\" FROM incident i LEFT JOIN asset a ON a.id=i.asset_id ORDER BY (i.status IN ('open','investigating','contained')) DESC,CASE i.severity WHEN 'critical' THEN 0 WHEN 'high' THEN 1 WHEN 'medium' THEN 2 ELSE 3 END,i.updated_at ASC LIMIT 8");
    var events = await QueryAsync(c, "SELECT id,occurred_at AS \"occurredAt\",source,asset_key AS \"assetKey\",category,severity,title FROM normalized_event WHERE occurred_at>=now()-interval '24 hours' ORDER BY occurred_at DESC LIMIT 10");
    var sources = await QueryAsync(c, "SELECT name, type, enabled, health, last_sync AS \"lastSync\", last_event_at AS \"lastEventAt\", last_error AS \"lastError\", last_inventory_count AS \"lastInventoryCount\" FROM integration_config ORDER BY name");
    return Results.Json(new { openIncidents = metrics["openIncidents"], criticalEvents24h = metrics["criticalEvents24h"], assetsMonitored = metrics["assetsMonitored"], integrationsHealthy = metrics["integrationsHealthy"], integrationsEnabled = metrics["integrationsEnabled"], recentIncidents = incidents, recentEvents = events, sourceHealth = sources });
}).RequireAuthorization("viewer");
app.MapGet("/api/v1/events", async Task<IResult> (int? limit, ClaimsPrincipal user) =>
{
    await using var c = await RequestScope.OpenAsync(db, user); return Results.Json(await QueryAsync(c, "SELECT id,occurred_at AS \"occurredAt\",source,asset_key AS \"assetKey\",category,severity,title,processing_status AS \"processingStatus\",acknowledged_at AS \"acknowledgedAt\",analyst_severity AS \"analystSeverity\" FROM normalized_event ORDER BY occurred_at DESC LIMIT @n", ("n", Math.Clamp(limit ?? 200, 1, 1000))));
}).RequireAuthorization("viewer");
app.MapPost("/api/v1/events", async Task<IResult> (JsonDocument body) =>
{
    var source = Str(body, "source"); var category = Str(body, "category"); var title = Str(body, "title"); var severity = Str(body, "severity")?.Trim().ToLowerInvariant();
    if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(title) || !DateTimeOffset.TryParse(Str(body, "occurredAt"), out var occurred) || !severityNames.Contains(severity ?? "") || !body.RootElement.TryGetProperty("rawPayload", out var raw) || (raw.ValueKind != JsonValueKind.Object && raw.ValueKind != JsonValueKind.Array)) return Results.BadRequest(new { error = "source, occurredAt, category, severity, title y rawPayload JSON requeridos." });
    var rawJson = raw.GetRawText(); var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawJson))).ToLowerInvariant(); var rawId = Guid.NewGuid(); var eventId = Guid.NewGuid(); await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync();
    await using (var q = new NpgsqlCommand("INSERT INTO raw_event(id,source,source_reference,received_at,raw_payload,payload_sha256) VALUES(@id,@s,@ref,now(),CAST(@raw AS jsonb),@hash)", c, tx)) { q.Parameters.AddWithValue("id", rawId); q.Parameters.AddWithValue("s", source); q.Parameters.AddWithValue("ref", (object?)Str(body, "sourceReference") ?? DBNull.Value); q.Parameters.AddWithValue("raw", rawJson); q.Parameters.AddWithValue("hash", hash); await q.ExecuteNonQueryAsync(); }
    await using (var q = new NpgsqlCommand("INSERT INTO normalized_event(id,raw_event_id,source,source_reference,occurred_at,received_at,asset_key,category,severity,title,description,fingerprint,processing_status) VALUES(@id,@raw,@s,@ref,@occurred,now(),@asset,@cat,@sev,@title,@desc,@hash,'received')", c, tx)) { q.Parameters.AddWithValue("id", eventId); q.Parameters.AddWithValue("raw", rawId); q.Parameters.AddWithValue("s", source); q.Parameters.AddWithValue("ref", (object?)Str(body, "sourceReference") ?? DBNull.Value); q.Parameters.AddWithValue("occurred", occurred.ToUniversalTime()); q.Parameters.AddWithValue("asset", (object?)Str(body, "assetKey") ?? DBNull.Value); q.Parameters.AddWithValue("cat", category); q.Parameters.AddWithValue("sev", severity!); q.Parameters.AddWithValue("title", title); q.Parameters.AddWithValue("desc", (object?)Str(body, "description") ?? DBNull.Value); q.Parameters.AddWithValue("hash", hash); await q.ExecuteNonQueryAsync(); }
    await tx.CommitAsync(); return Results.Accepted($"/api/v1/events/{eventId}", new { eventId, processingStatus = "received" });
}).RequireAuthorization("admin");
app.MapGet("/api/v1/incidents", async Task<IResult> (ClaimsPrincipal user) =>
{
    await using var c = await RequestScope.OpenAsync(db, user); return Results.Json(await QueryAsync(c, "SELECT i.id,i.incident_number AS \"incidentNumber\",i.title,i.description,i.severity,i.status,i.first_seen AS \"firstSeen\",i.last_seen AS \"lastSeen\",i.assigned_to AS \"assignedTo\",i.resolution,a.asset_key AS \"assetKey\",COALESCE((SELECT array_agg(DISTINCT e.source ORDER BY e.source) FROM incident_event ie JOIN normalized_event e ON e.id=ie.event_id WHERE ie.incident_id=i.id),ARRAY[]::text[]) AS sources FROM incident i LEFT JOIN asset a ON a.id=i.asset_id ORDER BY i.last_seen DESC LIMIT 1000"));
}).RequireAuthorization("viewer");
app.MapPost("/api/v1/incidents", async Task<IResult> (JsonDocument body, ClaimsPrincipal u) =>
{
    var title = Str(body, "title"); var severity = Str(body, "severity") ?? "medium"; if (string.IsNullOrWhiteSpace(title) || !severityNames.Contains(severity)) return Results.BadRequest(new { error = "title y severity válidos son obligatorios." });
    if (severity == "critical" && !u.IsInRole("admin")) return Results.Forbid();
    var eventIds = SocOperations.EventIds(body);
    await using var c = await RequestScope.OpenAsync(db, u); await using var tx = await c.BeginTransactionAsync();
    var site = RequestScope.SiteId(u);
    if (u.IsInRole("admin"))
    {
        site = RequestScope.ReadSiteId(body);
        await RequestScope.ValidateSiteAsync(c, site, required: false);
    }
    var row = await QueryOneInTransactionAsync(c, "INSERT INTO incident(title,description,severity,status,assigned_to,first_seen,last_seen,site_id) VALUES(@t,@d,@s,'open',@a,now(),now(),@site) RETURNING id,incident_number AS \"incidentNumber\",title,severity,status,first_seen AS \"firstSeen\",last_seen AS \"lastSeen\",assigned_to AS \"assignedTo\"", tx, ("t", title), ("d", Str(body, "description")), ("s", severity), ("a", Str(body, "assignedTo")), ("site", site));
    if (row.GetValueOrDefault("id") is not Guid incidentId) return Results.Problem("No se pudo recuperar el ID del incidente creado.", statusCode: 500);
    await SocOperations.LinkEvidenceAsync(c, incidentId, eventIds);
    await ConsoleEndpoints.AuditAsync(c, u, "incident.create", "incident", incidentId.ToString(), new { title, severity, assignedTo = Str(body, "assignedTo"), eventIds }); await tx.CommitAsync(); return Results.Created($"/api/v1/incidents/{incidentId}", row);
}).RequireAuthorization("operator");
app.MapPut("/api/v1/incidents/{id:guid}", async Task<IResult> (Guid id, JsonDocument body, ClaimsPrincipal u) =>
{
    var title = Str(body, "title"); if (title is not null && string.IsNullOrWhiteSpace(title)) return Results.BadRequest(new { error = "Escribe un título para el incidente." }); var status = Str(body, "status"); var severity = Str(body, "severity"); if (status is not null && !incidentStatuses.Contains(status) || severity is not null && !severityNames.Contains(severity)) return Results.BadRequest(new { error = "Estado o severidad no válida." });
    await using var c = await RequestScope.OpenAsync(db, u); await using var tx = await c.BeginTransactionAsync(); var denied = await SocOperations.CheckRoutineIncidentAsync(c, id, u);
    if (denied != null) return denied;
    if (severity == "critical" && !u.IsInRole("admin")) return Results.Forbid();
    var row = await QueryOneAsync(c, "UPDATE incident SET title=COALESCE(@t,title),description=COALESCE(@d,description),severity=COALESCE(@s,severity),status=COALESCE(@st,status),assigned_to=COALESCE(@a,assigned_to),resolution=COALESCE(@r,resolution),updated_at=now() WHERE id=@id RETURNING id,incident_number AS \"incidentNumber\",title,severity,status,last_seen AS \"lastSeen\",assigned_to AS \"assignedTo\"", ("t", title), ("d", Str(body, "description")), ("s", severity), ("st", status), ("a", Str(body, "assignedTo")), ("r", Str(body, "resolution")), ("id", id)); if (row.Count == 0) return Results.NotFound(); await ConsoleEndpoints.AuditAsync(c, u, "incident.update", "incident", id.ToString(), new { status, severity, assignedTo = Str(body, "assignedTo") }); await tx.CommitAsync(); return Results.Ok(row);
}).RequireAuthorization("operator");
app.MapDelete("/api/v1/incidents/{id:guid}", async Task<IResult> (Guid id, ClaimsPrincipal user) =>
{
    await using var c = await RequestScope.OpenAsync(db, user); await using var tx = await c.BeginTransactionAsync();
    var denied = await SocOperations.CheckRoutineIncidentAsync(c, id, user);
    if (denied != null) return denied;
    await QueryOneAsync(c, "UPDATE incident SET status='closed',updated_at=now() WHERE id=@id RETURNING id", ("id", id));
    await ConsoleEndpoints.AuditAsync(c, user, "incident.close", "incident", id.ToString(), new { });
    await tx.CommitAsync();
    return Results.NoContent();
}).RequireAuthorization("operator");

app.MapGet("/api/v1/assets", async Task<IResult> (ClaimsPrincipal user) => { await using var c = await RequestScope.OpenAsync(db, user); return Results.Json(await QueryAsync(c, "SELECT a.id,a.asset_key AS \"assetKey\",a.hostname,a.ip_address::text AS \"ipAddress\",a.asset_type AS \"assetType\",a.criticality,a.last_seen AS \"lastSeen\",a.metadata,COALESCE((SELECT array_agg(DISTINCT src.source ORDER BY src.source) FROM (SELECT es.source FROM asset_source es WHERE es.asset_id=a.id UNION SELECT e.source FROM normalized_event e WHERE e.asset_id=a.id OR (e.asset_id IS NULL AND e.asset_key=a.asset_key)) src),ARRAY[]::text[]) AS sources FROM asset a ORDER BY a.asset_key LIMIT 2000")); }).RequireAuthorization("viewer");
app.MapPost("/api/v1/assets", async Task<IResult> (JsonDocument b, ClaimsPrincipal u) =>
{
    var key = Str(b, "assetKey"); if (string.IsNullOrWhiteSpace(key)) return Results.BadRequest(new { error = "assetKey requerido." }); var crit = Str(b, "criticality") ?? "medium"; if (!assetCriticalities.Contains(crit)) return Results.BadRequest(new { error = "criticality no válida." });
    await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync(); var site = RequestScope.ReadSiteId(b); await RequestScope.ValidateSiteAsync(c, site, required: false); var row = await QueryOneAsync(c, "INSERT INTO asset(asset_key,hostname,ip_address,asset_type,criticality,site_id) VALUES(@k,@h,CAST(NULLIF(@ip,'') AS inet),@t,@c,@site) RETURNING id,asset_key AS \"assetKey\",hostname,ip_address::text AS \"ipAddress\",asset_type AS \"assetType\",criticality,last_seen AS \"lastSeen\"", ("k", key), ("h", Str(b, "hostname")), ("ip", Str(b, "ipAddress")), ("t", Str(b, "assetType") ?? "unknown"), ("c", crit), ("site", site)); await ConsoleEndpoints.QueryAsync(c, "INSERT INTO asset_source(asset_id,source,source_key) VALUES(@id,'manual',@key)", [("id", row["id"]), ("key", key)]); await AuditAsync(c, u.Identity?.Name!, "asset.create", "asset", Convert.ToString(row["id"]), new { key, siteId = site }); await tx.CommitAsync(); return Results.Ok(row);
}).RequireAuthorization("admin");
app.MapPut("/api/v1/assets/{id:guid}", async Task<IResult> (Guid id, JsonDocument b, ClaimsPrincipal u) =>
{
    var key = Str(b, "assetKey"); if (key is not null && string.IsNullOrWhiteSpace(key)) return Results.BadRequest(new { error = "El identificador del activo no puede estar vacío." }); var crit = Str(b, "criticality"); if (crit is not null && !assetCriticalities.Contains(crit)) return Results.BadRequest(new { error = "criticality no válida." }); await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync(); var site = RequestScope.ReadSiteId(b); await RequestScope.ValidateSiteAsync(c, site, required: false); var row = await QueryOneAsync(c, "UPDATE asset SET asset_key=COALESCE(@k,asset_key),hostname=COALESCE(@h,hostname),ip_address=COALESCE(CAST(NULLIF(@ip,'') AS inet),ip_address),asset_type=COALESCE(@t,asset_type),criticality=COALESCE(@crit,criticality),site_id=CASE WHEN @changeSite THEN @site::uuid ELSE site_id END,updated_at=now() WHERE id=@id RETURNING id,asset_key AS \"assetKey\",hostname,ip_address::text AS \"ipAddress\",asset_type AS \"assetType\",criticality,last_seen AS \"lastSeen\"", ("k", key), ("h", Str(b, "hostname")), ("ip", Str(b, "ipAddress")), ("t", Str(b, "assetType")), ("crit", crit), ("site", site), ("changeSite", b.RootElement.TryGetProperty("siteId", out _)), ("id", id)); if (row.Count == 0) return Results.NotFound(); await AuditAsync(c, u.Identity?.Name!, "asset.update", "asset", id.ToString(), new { siteId = site, siteChanged = b.RootElement.TryGetProperty("siteId", out _) }); await tx.CommitAsync(); return Results.Ok(row);
}).RequireAuthorization("admin");
app.MapDelete("/api/v1/assets/{id:guid}", async Task<IResult> (Guid id, ClaimsPrincipal u) => { await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync(); await using var q = new NpgsqlCommand("DELETE FROM asset WHERE id=@id", c); q.Parameters.AddWithValue("id", id); if (await q.ExecuteNonQueryAsync() == 0) return Results.NotFound(); await AuditAsync(c, u.Identity?.Name!, "asset.delete", "asset", id.ToString(), new { }); await tx.CommitAsync(); return Results.NoContent(); }).RequireAuthorization("admin");

// Integration and rule management. Secrets are represented only by secret_ref and are never returned.
app.MapGet("/api/v1/integrations", async Task<IResult> () => { await using var c = new NpgsqlConnection(db); await c.OpenAsync(); return Results.Json(await QueryAsync(c, "SELECT id,name,type,endpoint,enabled,health,last_sync AS \"lastSync\",last_event_at AS \"lastEventAt\",last_error AS \"lastError\",last_inventory_count AS \"lastInventoryCount\" FROM integration_config ORDER BY name")); }).RequireAuthorization("admin");
app.MapPost("/api/v1/integrations", async Task<IResult> (JsonDocument b, ClaimsPrincipal u) =>
{
    var name = Str(b, "name"); var type = Str(b, "type"); if (string.IsNullOrWhiteSpace(name) || !integrationTypes.Contains(type ?? "")) return Results.BadRequest(new { error = "name y type válido requeridos." }); if (b.RootElement.TryGetProperty("config", out var configValue) && ContainsSecretField(configValue)) return Results.BadRequest(new { error = "No envíes secretos en config; usa un secret_ref gestionado en el host." }); var config = JsonValue(b, "config"); await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync(); var row = await QueryOneAsync(c, "INSERT INTO integration_config(name,type,endpoint,enabled,config,secret_ref) VALUES(@n,@t,@e,@en,CAST(@cfg AS jsonb),@sr) RETURNING id,name,type,endpoint,enabled,health,last_sync AS \"lastSync\"", ("n", name), ("t", type), ("e", Str(b, "endpoint")), ("en", Bool(b, "enabled") ?? false), ("cfg", config ?? "{}"), ("sr", Str(b, "secretRef"))); await AuditAsync(c, u.Identity?.Name!, "integration.create", "integration", Convert.ToString(row["id"]), new { name, type }); await tx.CommitAsync(); return Results.Created($"/api/v1/integrations/{row["id"]}", row);
}).RequireAuthorization("admin");
app.MapPut("/api/v1/integrations/{id:guid}", async Task<IResult> (Guid id, JsonDocument b, ClaimsPrincipal u) =>
{
    if (b.RootElement.TryGetProperty("config", out var configValue) && ContainsSecretField(configValue)) return Results.BadRequest(new { error = "No envíes secretos en config; usa un secret_ref gestionado en el host." }); var enabled = Bool(b, "enabled"); await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync(); var row = await QueryOneAsync(c, "UPDATE integration_config SET name=COALESCE(@n,name),endpoint=COALESCE(@e,endpoint),enabled=COALESCE(@en,enabled),config=COALESCE(CAST(@cfg AS jsonb),config),secret_ref=COALESCE(@sr,secret_ref),updated_at=now() WHERE id=@id RETURNING id,name,type,endpoint,enabled,health,last_sync AS \"lastSync\"", ("n", Str(b, "name")), ("e", Str(b, "endpoint")), ("en", enabled), ("cfg", JsonValue(b, "config")), ("sr", Str(b, "secretRef")), ("id", id)); if (row.Count == 0) return Results.NotFound(); await AuditAsync(c, u.Identity?.Name!, "integration.update", "integration", id.ToString(), new { }); await tx.CommitAsync(); return Results.Ok(row);
}).RequireAuthorization("admin");
app.MapDelete("/api/v1/integrations/{id:guid}", async Task<IResult> (Guid id, ClaimsPrincipal u) => { await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync(); await using var q = new NpgsqlCommand("DELETE FROM integration_config WHERE id=@id", c); q.Parameters.AddWithValue("id", id); if (await q.ExecuteNonQueryAsync() == 0) return Results.NotFound(); await AuditAsync(c, u.Identity?.Name!, "integration.delete", "integration", id.ToString(), new { }); await tx.CommitAsync(); return Results.NoContent(); }).RequireAuthorization("admin");

app.MapGet("/api/v1/rules", async Task<IResult> () => { await using var c = new NpgsqlConnection(db); await c.OpenAsync(); return Results.Json(await QueryAsync(c, "SELECT id,rule_key AS \"ruleKey\",name,description,enabled,version,updated_at AS \"updatedAt\",rule_json AS \"ruleJson\" FROM correlation_rule ORDER BY name")); }).RequireAuthorization("admin");
app.MapPost("/api/v1/rules", async Task<IResult> (JsonDocument b, ClaimsPrincipal u) =>
{
    var key = Str(b, "ruleKey"); var name = Str(b, "name"); if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(name) || !b.RootElement.TryGetProperty("ruleJson", out var rule) || rule.ValueKind != JsonValueKind.Object) return Results.BadRequest(new { error = "ruleKey, name y ruleJson objeto son obligatorios." }); if (RuleCatalog.Validate(key!, rule) is string ruleError) return Results.BadRequest(new { error = ruleError }); await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync(); var row = await QueryOneAsync(c, "INSERT INTO correlation_rule(rule_key,name,description,enabled,version,rule_json) VALUES(@k,@n,@d,@e,@v,CAST(@j AS jsonb)) RETURNING id,rule_key AS \"ruleKey\",name,enabled,version,updated_at AS \"updatedAt\"", ("k", key), ("n", name), ("d", Str(b, "description") ?? ""), ("e", Bool(b, "enabled") ?? true), ("v", Str(b, "version") ?? "1"), ("j", rule.GetRawText())); await AuditAsync(c, u.Identity?.Name!, "rule.create", "rule", Convert.ToString(row["id"]), new { key, name }); await tx.CommitAsync(); return Results.Created($"/api/v1/rules/{row["id"]}", row);
}).RequireAuthorization("admin");
app.MapPut("/api/v1/rules/{id:guid}", async Task<IResult> (Guid id, JsonDocument b, ClaimsPrincipal u) =>
{
    await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync();
    var existing = await QueryOneAsync(c, "SELECT rule_key FROM correlation_rule WHERE id=@id", ("id", id)); if (existing.Count == 0) return Results.NotFound();
    var json = b.RootElement.TryGetProperty("ruleJson", out var rr) && rr.ValueKind == JsonValueKind.Object ? rr.GetRawText() : null;
    if (b.RootElement.TryGetProperty("ruleJson", out _) && json is null) return Results.BadRequest(new { error = "La condición debe ser un objeto." });
    if (json is not null && RuleCatalog.Validate(Convert.ToString(existing["rule_key"])!, rr) is string ruleError) return Results.BadRequest(new { error = ruleError }); var row = await QueryOneAsync(c, "UPDATE correlation_rule SET name=COALESCE(@n,name),description=COALESCE(@d,description),enabled=COALESCE(@e,enabled),version=COALESCE(@v,version),rule_json=COALESCE(CAST(@j AS jsonb),rule_json),updated_at=now() WHERE id=@id RETURNING id,rule_key AS \"ruleKey\",name,enabled,version,updated_at AS \"updatedAt\"", ("n", Str(b, "name")), ("d", Str(b, "description")), ("e", Bool(b, "enabled")), ("v", Str(b, "version")), ("j", json), ("id", id)); if (row.Count == 0) return Results.NotFound(); await AuditAsync(c, u.Identity?.Name!, "rule.update", "rule", id.ToString(), new { }); await tx.CommitAsync(); return Results.Ok(row);
}).RequireAuthorization("admin");
app.MapDelete("/api/v1/rules/{id:guid}", async Task<IResult> (Guid id, ClaimsPrincipal u) => { await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync(); await using var q = new NpgsqlCommand("DELETE FROM correlation_rule WHERE id=@id", c); q.Parameters.AddWithValue("id", id); if (await q.ExecuteNonQueryAsync() == 0) return Results.NotFound(); await AuditAsync(c, u.Identity?.Name!, "rule.delete", "rule", id.ToString(), new { }); await tx.CommitAsync(); return Results.NoContent(); }).RequireAuthorization("admin");

// User and administration endpoints.
var admin = app.MapGroup("/api/v1/admin").RequireAuthorization("admin");
admin.MapGet("/sites", async () =>
{
    await using var c = new NpgsqlConnection(db); await c.OpenAsync();
    return Results.Ok(await QueryAsync(c, """
        SELECT s.id,s.name,o.name AS organization FROM site s
        JOIN organization o ON o.id=s.organization_id ORDER BY o.name,s.name
        """));
});
admin.MapGet("/users", async Task<IResult> () => { await using var c = new NpgsqlConnection(db); await c.OpenAsync(); return Results.Json(await QueryAsync(c, "SELECT id,username,display_name AS \"displayName\",role,site_id AS \"siteId\",enabled,last_login_at AS \"lastLoginAt\",created_at AS \"createdAt\" FROM app_user ORDER BY username")); });
admin.MapPost("/users", async Task<IResult> (JsonDocument b, ClaimsPrincipal u) =>
{
    var user = Str(b, "username")?.Trim(); var display = Str(b, "displayName"); var role = Str(b, "role"); var password = Str(b, "password"); if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(display) || !roleNames.Contains(role ?? "") || password is null || password.Length < 14) return Results.BadRequest(new { error = "username, displayName, rol válido y contraseña de al menos 14 caracteres requeridos." }); await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync(); var site = RequestScope.ReadSiteId(b);
    if (role == "admin" && site.HasValue) return Results.BadRequest(new { error = "La administración abarca toda la instalación." });
    await RequestScope.ValidateSiteAsync(c, site, required: role != "admin");
    var hash = HashPassword(password); var row = await QueryOneAsync(c, "INSERT INTO app_user(username,display_name,password_hash,role,enabled,site_id) VALUES(@u,@n,@p,@r,COALESCE(@en,true),@site) RETURNING id,username,display_name AS \"displayName\",role,site_id AS \"siteId\",enabled,last_login_at AS \"lastLoginAt\"", ("u", user), ("n", display), ("p", hash), ("r", role), ("en", Bool(b, "enabled")), ("site", site)); await AuditAsync(c, u.Identity?.Name!, "user.create", "user", Convert.ToString(row["id"]), new { username = user, role, siteId = site }); await tx.CommitAsync(); return Results.Created($"/api/v1/admin/users/{row["id"]}", row);
});
admin.MapPut("/users/{id:guid}", async Task<IResult> (Guid id, JsonDocument b, ClaimsPrincipal actor) =>
{
    var role = Str(b, "role"); var password = Str(b, "password"); if (role is not null && !roleNames.Contains(role) || password is not null && password.Length < 14) return Results.BadRequest(new { error = "Rol no válido o contraseña menor a 14 caracteres." }); await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync(); await using (var gate = new NpgsqlCommand("SELECT pg_advisory_xact_lock(91743211)", c, tx)) await gate.ExecuteNonQueryAsync(); var before = await QueryOneInTransactionAsync(c, "SELECT role,enabled,site_id FROM app_user WHERE id=@id FOR UPDATE", tx, ("id", id)); if (before.Count == 0) return Results.NotFound(); var oldAdmin = Convert.ToString(before["role"]) == "admin" && Convert.ToBoolean(before["enabled"]); var newAdmin = (role ?? Convert.ToString(before["role"])) == "admin" && (Bool(b, "enabled") ?? Convert.ToBoolean(before["enabled"])); if (oldAdmin && !newAdmin && await ScalarLongAsync(c, "SELECT count(*) FROM app_user WHERE role='admin' AND enabled", tx) <= 1) return Results.Conflict(new { error = "No se puede quitar o desactivar al último administrador activo." });
    var finalRole = role ?? (string)before["role"]!;
    var site = finalRole == "admin" ? null : b.RootElement.TryGetProperty("siteId", out _)
        ? RequestScope.ReadSiteId(b) : before["site_id"] as Guid?;
    await RequestScope.ValidateSiteAsync(c, site, required: finalRole != "admin");
    var row = await QueryOneInTransactionAsync(c, "UPDATE app_user SET display_name=COALESCE(@n,display_name),role=COALESCE(@r,role),site_id=@site,enabled=COALESCE(@en,enabled),password_hash=COALESCE(@p,password_hash),session_version=session_version+1,failed_logins=CASE WHEN @p IS NULL THEN failed_logins ELSE 0 END,locked_until=CASE WHEN @p IS NULL THEN locked_until ELSE NULL END,updated_at=now() WHERE id=@id RETURNING id,username,display_name AS \"displayName\",role,site_id AS \"siteId\",enabled,last_login_at AS \"lastLoginAt\"", tx, ("n", Str(b, "displayName")), ("r", role), ("en", Bool(b, "enabled")), ("p", password is null ? null : HashPassword(password)), ("site", site), ("id", id)); await AuditAsync(c, actor.Identity?.Name!, "user.update", "user", id.ToString(), new { role, siteId = site, enabled = Bool(b, "enabled"), passwordChanged = password is not null }, tx); await tx.CommitAsync(); return Results.Ok(row);
});
admin.MapDelete("/users/{id:guid}", async Task<IResult> (Guid id, ClaimsPrincipal actor) =>
{
    if (Guid.TryParse(actor.FindFirstValue(ClaimTypes.NameIdentifier), out var self) && self == id) return Results.Conflict(new { error = "No puedes eliminar tu propia cuenta." }); await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync(); await using (var gate = new NpgsqlCommand("SELECT pg_advisory_xact_lock(91743211)", c, tx)) await gate.ExecuteNonQueryAsync(); var row = await QueryOneInTransactionAsync(c, "SELECT username,role,enabled FROM app_user WHERE id=@id FOR UPDATE", tx, ("id", id)); if (row.Count == 0) return Results.NotFound(); if (Convert.ToString(row["role"]) == "admin" && Convert.ToBoolean(row["enabled"]) && await ScalarLongAsync(c, "SELECT count(*) FROM app_user WHERE role='admin' AND enabled", tx) <= 1) return Results.Conflict(new { error = "No se puede eliminar al último administrador activo." }); await using var q = new NpgsqlCommand("DELETE FROM app_user WHERE id=@id", c, tx); q.Parameters.AddWithValue("id", id); await q.ExecuteNonQueryAsync(); await AuditAsync(c, actor.Identity?.Name!, "user.delete", "user", id.ToString(), new { username = row["username"] }, tx); await tx.CommitAsync(); return Results.NoContent();
});
admin.MapGet("/audit", async Task<IResult> (int? limit) => { await using var c = new NpgsqlConnection(db); await c.OpenAsync(); return Results.Json(await QueryAsync(c, ReadModels.AuditQuery + " ORDER BY created_at DESC LIMIT @n", ("n", Math.Clamp(limit ?? 500, 1, 2000)))); });
admin.MapGet("/settings", async () => Results.Ok(await SessionPolicy.SettingsAsync(db)));
admin.MapPut("/settings/session", async Task<IResult> (JsonDocument body, ClaimsPrincipal user) =>
{
    if (!body.RootElement.TryGetProperty("timeoutSeconds", out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var seconds) || seconds is < 0 or > SessionPolicy.MaxSeconds)
        return Results.BadRequest(new { error = "Introduce segundos enteros entre 1 y 31536000, o 0 para no expirar." });
    await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await SessionPolicy.SaveAsync(c, seconds, user);
    return Results.Ok(new { timeoutSeconds = seconds });
});
admin.MapMethods("/settings/{key?}", ["POST", "PUT", "DELETE"], () => Results.BadRequest(new { error = "Los parámetros efectivos se gestionan en el archivo de entorno del servicio. Esta vista es de solo lectura." }));

app.MapGet("/api/v1/ai/analyses", async Task<IResult> (ClaimsPrincipal user) => { await using var c = await RequestScope.OpenAsync(db, user); return Results.Json(await QueryAsync(c, "SELECT id,title,incident_id AS \"incidentId\",model_name AS \"modelName\",model_version AS \"modelVersion\",prompt_version AS \"promptVersion\",result_json AS \"resultJson\",analyst_decision AS \"analystDecision\",analyst_comment AS \"analystComment\",created_at AS \"createdAt\" FROM ai_analysis ORDER BY created_at DESC LIMIT 500")); }).RequireAuthorization("viewer");
AiWorkQueue.Map(app, db);

// Legacy report URL uses the same filters, limits and formats as table exports.
app.MapGet("/api/v1/reports/{kind}", (string kind, HttpContext ctx) => ConsoleEndpoints.ExportAsync(kind, ctx, db)).RequireAuthorization("operator");

app.Run();

static string BuildConnectionString()
{
    var password = Environment.GetEnvironmentVariable("POSTGRES_PASSWORD") ?? throw new InvalidOperationException("POSTGRES_PASSWORD no está configurada.");
    var pgHost = Environment.GetEnvironmentVariable("POSTGRES_HOST") ?? "127.0.0.1";
    if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") == "Development" && pgHost != "localhost" && (!IPAddress.TryParse(pgHost, out var address) || !IPAddress.IsLoopback(address))) throw new InvalidOperationException("Desarrollo requiere PostgreSQL local; no se permite conectar la base de CentOS.");
    var b = new NpgsqlConnectionStringBuilder { Host = Environment.GetEnvironmentVariable("POSTGRES_HOST") ?? "127.0.0.1", Database = Environment.GetEnvironmentVariable("POSTGRES_DB") ?? "aegissoc", Username = Environment.GetEnvironmentVariable("POSTGRES_USER") ?? "aegissoc", Password = password, Timeout = 5, CommandTimeout = 20, Pooling = true, MaxPoolSize = 50 };
    if (int.TryParse(Environment.GetEnvironmentVariable("POSTGRES_PORT"), out var port)) b.Port = port;
    return b.ConnectionString;
}
static ClaimsPrincipal MakePrincipal(Guid id, string username, string displayName, string role, int sessionVersion, Guid sessionId) => new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Name, username), new Claim("displayName", displayName), new Claim(ClaimTypes.Role, role), new Claim("sessionVersion", sessionVersion.ToString()), new Claim("sessionId", sessionId.ToString()) }, CookieAuthenticationDefaults.AuthenticationScheme));
static string HashPassword(string password) { const int iterations = 600_000; var salt = RandomNumberGenerator.GetBytes(16); var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32); return $"pbkdf2-sha256${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}"; }
static bool VerifyPassword(string password, string stored) { try { var p = stored.Split('$'); if (p.Length != 4 || p[0] != "pbkdf2-sha256") return false; var salt = Convert.FromBase64String(p[2]); var expected = Convert.FromBase64String(p[3]); var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, int.Parse(p[1]), HashAlgorithmName.SHA256, expected.Length); return CryptographicOperations.FixedTimeEquals(actual, expected); } catch { return false; } }
static string? Str(JsonDocument d, string k) => d.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
static bool? Bool(JsonDocument d, string k) => d.RootElement.TryGetProperty(k, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) ? v.GetBoolean() : null;
static string? JsonValue(JsonDocument d, string k) => d.RootElement.TryGetProperty(k, out var v) && v.ValueKind is not JsonValueKind.Null ? v.GetRawText() : null;
static bool ContainsSecretField(JsonElement value)
{
    if (value.ValueKind == JsonValueKind.Object)
    {
        foreach (var property in value.EnumerateObject())
        {
            var key = property.Name.Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
            if (key.Contains("password") || key.Contains("token") || key.Contains("secret") || key.Contains("apikey") || key.Contains("authorization") || key.Contains("privatekey")) return true;
            if (ContainsSecretField(property.Value)) return true;
        }
    }
    else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) if (ContainsSecretField(item)) return true;
    return false;
}
static async Task<List<Dictionary<string, object?>>> QueryAsync(NpgsqlConnection c, string sql, params (string Key, object? Value)[] args) => await QueryRowsAsync(c, sql, null, args);
static async Task<List<Dictionary<string, object?>>> QueryRowsAsync(NpgsqlConnection c, string sql, NpgsqlTransaction? tx, params (string Key, object? Value)[] args) { await using var q = new NpgsqlCommand(sql, c, tx); foreach (var (k, v) in args) q.Parameters.AddWithValue(k, v ?? DBNull.Value); await using var r = await q.ExecuteReaderAsync(); var list = new List<Dictionary<string, object?>>(); while (await r.ReadAsync()) { var row = new Dictionary<string, object?>(); for (var i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = await r.IsDBNullAsync(i) ? null : r.GetValue(i); list.Add(row); } return list; }
static async Task<Dictionary<string, object?>> QueryOneAsync(NpgsqlConnection c, string sql, params (string Key, object? Value)[] args) => (await QueryRowsAsync(c, sql, null, args)).FirstOrDefault() ?? new();
static async Task<Dictionary<string, object?>> QueryOneInTransactionAsync(NpgsqlConnection c, string sql, NpgsqlTransaction tx, params (string Key, object? Value)[] args) => (await QueryRowsAsync(c, sql, tx, args)).FirstOrDefault() ?? new();
static async Task<long> ScalarLongAsync(NpgsqlConnection c, string sql, NpgsqlTransaction tx, params object?[] args) { await using var q = new NpgsqlCommand(sql, c, tx); if (args.Length > 0) q.Parameters.AddWithValue("ids", args[0]!); return Convert.ToInt64(await q.ExecuteScalarAsync()); }
static Task AuditAsync(NpgsqlConnection c, string actor, string action, string entity, string? id, object details, NpgsqlTransaction? tx = null) =>
    AuditConnection.WriteAsync(c, actor, action, entity, id, details, tx: tx);
static async Task BootstrapAdminAsync(string db)
{
    await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync(); await using (var gate = new NpgsqlCommand("SELECT pg_advisory_xact_lock(91743211)", c, tx)) await gate.ExecuteNonQueryAsync(); await using var count = new NpgsqlCommand("SELECT count(*) FROM app_user", c, tx); if (Convert.ToInt64(await count.ExecuteScalarAsync()) > 0) throw new InvalidOperationException("Ya existen cuentas; el bootstrap inicial está deshabilitado.");
    Console.Write("Usuario administrador inicial: "); var username = Console.ReadLine()?.Trim(); Console.Write("Nombre visible: "); var name = Console.ReadLine()?.Trim(); Console.Write("Contraseña (14+ caracteres): "); var password = ReadSecret(); Console.WriteLine(); if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(name) || password.Length < 14) throw new InvalidOperationException("Datos incompletos o contraseña menor a 14 caracteres."); await using var q = new NpgsqlCommand("INSERT INTO app_user(username,display_name,password_hash,role) VALUES(@u,@n,@p,'admin')", c, tx); q.Parameters.AddWithValue("u", username); q.Parameters.AddWithValue("n", name); q.Parameters.AddWithValue("p", HashPassword(password)); await q.ExecuteNonQueryAsync(); await tx.CommitAsync(); Console.WriteLine($"Cuenta administradora '{username}' creada. Guarda la contraseña en tu gestor seguro.");
}
static string ReadSecret() { var b = new StringBuilder(); while (true) { var k = Console.ReadKey(true); if (k.Key == ConsoleKey.Enter) break; if (k.Key == ConsoleKey.Backspace && b.Length > 0) b.Length--; else if (!char.IsControl(k.KeyChar)) b.Append(k.KeyChar); } return b.ToString(); }
record LoginRequest(string Username, string Password);
