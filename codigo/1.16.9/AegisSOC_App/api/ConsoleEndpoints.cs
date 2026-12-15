using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

public static class ConsoleEndpoints
{
    public const int ExportLimit = 5000;
    private const string SourceFilter = "(to_jsonb(r)->>'source'=@source OR COALESCE(to_jsonb(r)->'sources','[]'::jsonb) @> jsonb_build_array(@source::text))";
    // Keep predicates on projected columns so PostgreSQL can push them down to
    // the source tables and use their indexes, without serializing every row.
    private static string SourcePredicate(string resource) => resource switch
    {
        "events" => "r.source=@source",
        "assets" or "incidents" => "@source=ANY(r.sources)",
        _ => SourceFilter
    };
    private static readonly HashSet<string> AdminResources = ["users", "audit", "settings", "integrations", "rules"];
    private static readonly IReadOnlyDictionary<string, string> TimeColumns = new Dictionary<string, string>
    {
        ["events"] = "occurredAt",
        ["incidents"] = "lastSeen",
        ["assets"] = "lastSeen",
        ["audit"] = "createdAt",
        ["ai"] = "createdAt"
    };
    public static void MapConsoleEndpoints(this WebApplication app, string db)
    {
        app.MapGet("/api/v1/browse/{resource}", async Task<IResult> (string resource, HttpContext ctx) =>
        {
            if (!Allowed(resource, ctx.User)) return AdminResources.Contains(resource) ? Results.Forbid() : Results.NotFound();
            if (resource == "settings") { var settings = await SessionPolicy.SettingsAsync(db); return Results.Ok(new { items = settings, total = settings.Count, page = 1, pageSize = 50 }); }
            var filter = Filter.Parse(ctx.Request.Query);
            await using var c = await RequestScope.OpenAsync(db, ctx.User, ctx.RequestAborted);
            var result = await BrowseAsync(c, resource, filter, filter.PageSize, (filter.Page - 1) * filter.PageSize,
                ctx.RequestAborted, AuditActor(resource, ctx.User), resource == "incidents" && ctx.Request.Query["statusCounts"] == "true");
            return Results.Ok(new { items = result.Rows, total = result.Total, page = filter.Page, pageSize = filter.PageSize, statusCounts = result.StatusCounts });
        }).RequireAuthorization("viewer");
        app.MapGet("/api/v1/admin/audit/users", async () =>
        {
            await using var c = new NpgsqlConnection(db); await c.OpenAsync();
            return Results.Ok(await QueryAsync(c, "SELECT DISTINCT actor FROM audit_log ORDER BY actor"));
        }).RequireAuthorization("admin");
        app.MapGet("/api/v1/facets/{resource}/sources", async Task<IResult> (string resource, ClaimsPrincipal user) =>
        {
            if (resource is not ("events" or "assets" or "incidents")) return Results.NotFound();
            await using var c = await RequestScope.OpenAsync(db, user); var rows = await QueryAsync(c, "SELECT DISTINCT source FROM (SELECT source FROM normalized_event UNION SELECT source FROM asset_source) s ORDER BY source"); return Results.Ok(rows.Select(r => r["source"]));
        }).RequireAuthorization("viewer");
        app.MapGet("/api/v1/facets/{resource}/assets", async Task<IResult> (string resource, HttpContext ctx) =>
        {
            if (resource is not ("events" or "assets" or "incidents")) return Results.NotFound();
            var source = ctx.Request.Query["source"].ToString();
            var sourceFilter = source.Length == 0 ? "" : $" AND {SourcePredicate(resource)}";
            await using var c = await RequestScope.OpenAsync(db, ctx.User, ctx.RequestAborted);
            var rows = await QueryAsync(c, $"""
                SELECT DISTINCT r."assetKey" FROM ({ReadModels.Queries[resource]}) r
                WHERE NULLIF(r."assetKey",'') IS NOT NULL{sourceFilter}
                ORDER BY r."assetKey"
                """, source.Length == 0 ? [] : [("source", source)], ctx.RequestAborted);
            return Results.Ok(rows.Select(row => row["assetKey"]));
        }).RequireAuthorization("operator");
        app.MapGet("/api/v1/reports/{resource}/range", (string resource, HttpContext ctx) =>
            ExportAsync(resource, ctx, db, requireRange: true)).RequireAuthorization("operator");
        app.MapGet("/api/v1/exports/{resource}/{id:guid}", async Task<IResult> (string resource, Guid id, HttpContext ctx) =>
        {
            if (!Allowed(resource, ctx.User)) return AdminResources.Contains(resource) ? Results.Forbid() : Results.NotFound();
            if (resource is "settings" or "audit") return Results.NotFound();
            var zoneName = ctx.Request.Query["timezone"].ToString();
            TimeZoneInfo zone; try { zone = TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(zoneName) ? "America/Santiago" : zoneName); }
            catch (TimeZoneNotFoundException) { return Results.BadRequest(new { error = "Zona horaria no válida." }); }
            await using var c = await RequestScope.OpenAsync(db, ctx.User); await using var tx = await c.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
            var rows = await QueryAsync(c, $"SELECT * FROM ({ReadModels.Queries[resource]}) r WHERE r.id=@id", [("id", id)]);
            if (rows.Count == 0) return Results.NotFound();
            if (resource == "ai") rows[0]["evidence"] = await QueryAsync(c, "SELECT e.id,e.title,e.source,e.asset_key AS \"assetKey\",e.severity,e.occurred_at AS \"occurredAt\" FROM normalized_event e JOIN ai_analysis a ON e.id=ANY(a.input_event_ids) WHERE a.id=@id ORDER BY e.occurred_at,e.id", [("id", id)]);
            var metadata = new { total = 1, truncated = false, single = true, filters = new { }, timezone = zone.Id };
            var pdf = ReportPdf.Create(resource, rows, metadata, zone);
            await AuditAsync(c, ctx.User, "report.export", resource, id.ToString(), new { format = "pdf", individual = true }); await tx.CommitAsync();
            return Results.File(pdf, "application/pdf", $"aegissoc-{resource}-{id.ToString()[..8]}.pdf");
        }).RequireAuthorization("operator");
        app.MapPut("/api/v1/ai/analyses/{id:guid}/title", async Task<IResult> (Guid id, JsonDocument body, ClaimsPrincipal user) =>
        {
            var title = body.RootElement.TryGetProperty("title", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(title) || title.Length > 240) return Results.BadRequest(new { error = "Escribe un nombre de 1 a 240 caracteres." });
            await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync();
            var rows = await QueryAsync(c, "UPDATE ai_analysis SET title=@title WHERE id=@id RETURNING id,title", [("title", title), ("id", id)]);
            if (rows.Count == 0) return Results.NotFound();
            await AuditAsync(c, user, "ai.rename", "ai_analysis", id.ToString(), new { title }); await tx.CommitAsync(); return Results.Ok(rows[0]);
        }).RequireAuthorization("admin");
        app.MapGet("/api/v1/exports/{resource}", (string resource, HttpContext ctx) => ExportAsync(resource, ctx, db)).RequireAuthorization("operator");
        app.MapPost("/api/v1/integrations/{id:guid}/test", async Task<IResult> (Guid id, IHttpClientFactory clients, ILogger<IntegrationWorker> logger, ClaimsPrincipal user, HttpContext ctx) =>
        {
            var worker = new IntegrationWorker(db, clients, logger); var result = await worker.TestConnectionAsync(id, ctx.RequestAborted);
            await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await AuditAsync(c, user, "integration.test", "integration", id.ToString(), new { }); return Results.Ok(result);
        }).RequireAuthorization("admin");
        app.MapPost("/api/v1/rules/simulate", async Task<IResult> (JsonDocument body, IHttpClientFactory clients, ILogger<IntegrationWorker> logger, HttpContext ctx) =>
        {
            var key = body.RootElement.TryGetProperty("ruleKey", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : "simulation";
            if (!body.RootElement.TryGetProperty("ruleJson", out var rule) || rule.ValueKind != JsonValueKind.Object) return Results.BadRequest(new { error = "Selecciona una plantilla y completa sus parámetros." });
            if (RuleCatalog.Validate(key!, rule) is string error) return Results.BadRequest(new { error });
            var worker = new IntegrationWorker(db, clients, logger);
            var matches = await worker.SimulateAsync(key!, rule, ctx.RequestAborted);
            return Results.Ok(new { groups = matches.Count, matches, explanation = "Simulación sobre evidencia de la ventana elegida. No crea incidentes ni consume eventos." });
        }).RequireAuthorization("admin");
        app.MapGet("/api/v1/rule-templates", () => Results.Ok(RuleCatalog.Templates)).RequireAuthorization("admin");
        app.MapGet("/api/v1/details/audit/{id:long}", async Task<IResult> (long id, ClaimsPrincipal user) =>
        {
            await using var c = await RequestScope.OpenAsync(db, user);
            var actor = AuditActor("audit", user);
            var sql = ReadModels.AuditQuery + " WHERE id=@id";
            var args = new List<(string, object?)> { ("id", id) };
            if (actor.HasValue)
            {
                sql += " AND actor_user_id=@actor";
                args.Add(("actor", actor.Value));
            }
            var rows = await QueryAsync(c, sql, args);
            return rows.Count == 0 ? Results.NotFound() : Results.Ok(new { record = rows[0] });
        }).RequireAuthorization("operator");
        app.MapGet("/api/v1/details/{resource}/{id:guid}", async Task<IResult> (string resource, Guid id, HttpContext ctx) =>
        {
            if (!Allowed(resource, ctx.User)) return AdminResources.Contains(resource) ? Results.Forbid() : Results.NotFound();
            if (resource is "settings" or "audit") return Results.NotFound();
            await using var c = await RequestScope.OpenAsync(db, ctx.User);
            var rows = await QueryAsync(c, $"SELECT * FROM ({ReadModels.Queries[resource]}) r WHERE r.id=@id", [("id", id)]);
            if (rows.Count == 0) return Results.NotFound();
            var record = rows[0]; var result = new Dictionary<string, object?> { { "record", record } };
            if (resource == "integrations") result["telemetry"] = await QueryAsync(c, "SELECT backlog_bytes AS \"backlogBytes\",parse_errors AS \"parseErrors\",updated_at AS \"updatedAt\" FROM integration_telemetry WHERE integration_id=@id", [("id", id)]);
            if (resource == "events")
            {
                var evidence = await QueryAsync(c, "SELECT e.description,e.normalized_data AS \"normalizedData\",r.raw_payload AS \"rawPayload\",r.payload_sha256 AS \"sha256\" FROM normalized_event e JOIN raw_event r ON r.id=e.raw_event_id WHERE e.id=@id", [("id", id)]);
                result["evidence"] = evidence.FirstOrDefault();
                var analyses = await QueryAsync(c, $"""
                    SELECT id,title,model_name AS "modelName",result_json AS "resultJson",created_at AS "createdAt"
                    FROM ai_analysis a WHERE {AnalysisTarget(resource)}=@id
                    ORDER BY created_at DESC,id DESC LIMIT 1
                    """, [("id", id)], ctx.RequestAborted);
                result["analysisPreview"] = analyses.FirstOrDefault();
                result["incidents"] = await QueryAsync(c, "SELECT i.id,i.incident_number AS \"incidentNumber\",i.title,i.status FROM incident i JOIN incident_event ie ON ie.incident_id=i.id WHERE ie.event_id=@id", [("id", id)]);
            }
            if (resource == "incidents")
            {
                result["events"] = await QueryAsync(c, "SELECT e.id,e.title,e.source,e.severity,e.occurred_at AS \"occurredAt\" FROM normalized_event e JOIN incident_event ie ON ie.event_id=e.id WHERE ie.incident_id=@id ORDER BY e.occurred_at DESC,e.id LIMIT 200", [("id", id)]);
                result["eventCount"] = await ScalarAsync(c, "SELECT count(*) FROM incident_event WHERE incident_id=@id", [("id", id)]);
                result["timeline"] = await QueryAsync(c, "SELECT created_at AS \"createdAt\",actor,action,details FROM audit_log WHERE entity_type='incident' AND entity_id=@key ORDER BY created_at DESC LIMIT 200", [("key", id.ToString())]);
                result["comments"] = await QueryAsync(c, "SELECT id,actor,body,created_at AS \"createdAt\" FROM incident_comment WHERE incident_id=@id ORDER BY created_at DESC LIMIT 200", [("id", id)]);
                var analyses = await QueryAsync(c, $"""
                    SELECT id,title,model_name AS "modelName",result_json AS "resultJson",created_at AS "createdAt"
                    FROM ai_analysis a WHERE {AnalysisTarget(resource)}=@id ORDER BY created_at DESC,id DESC LIMIT 20
                    """, [("id", id)], ctx.RequestAborted);
                result["analyses"] = analyses;
                result["analysisPreview"] = analyses.FirstOrDefault();
            }
            if (resource == "assets")
            {
                result["events"] = await QueryAsync(c, "SELECT id,title,source,severity,occurred_at AS \"occurredAt\" FROM normalized_event WHERE asset_id=@id OR asset_key=(SELECT asset_key FROM asset WHERE id=@id) ORDER BY occurred_at DESC LIMIT 100", [("id", id)]);
                result["incidents"] = await QueryAsync(c, "SELECT id,incident_number AS \"incidentNumber\",title,status FROM incident WHERE asset_id=@id ORDER BY last_seen DESC LIMIT 100", [("id", id)]);
            }
            return Results.Ok(result);
        }).RequireAuthorization("viewer");
        app.MapPost("/api/v1/incidents/{id:guid}/comments", async Task<IResult> (Guid id, JsonDocument body, ClaimsPrincipal user) =>
        {
            var text = body.RootElement.TryGetProperty("body", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(text) || text.Length > 4000) return Results.BadRequest(new { error = "Escribe un comentario de 1 a 4000 caracteres." });
            await using var c = await RequestScope.OpenAsync(db, user); await using var tx = await c.BeginTransactionAsync();
            var denied = await SocOperations.CheckRoutineIncidentAsync(c, id, user, allowCritical: true);
            if (denied is not null) return denied;
            var rows = await QueryAsync(c, "INSERT INTO incident_comment(incident_id,actor,body) VALUES(@id,@actor,@body) RETURNING id,actor,body,created_at AS \"createdAt\"", [("id", id), ("actor", user.Identity!.Name), ("body", text)]);
            await AuditAsync(c, user, "incident.comment", "incident", id.ToString(), new { commentId = rows[0]["id"] }); await tx.CommitAsync(); return Results.Ok(rows[0]);
        }).RequireAuthorization("operator");
        app.MapPut("/api/v1/ai/analyses/{id:guid}/review", async Task<IResult> (Guid id, JsonDocument body, ClaimsPrincipal user) =>
        {
            var decision = body.RootElement.TryGetProperty("decision", out var decisionValue) && decisionValue.ValueKind == JsonValueKind.String ? decisionValue.GetString() : null;
            if (decision is not ("accepted" or "rejected" or "edited")) return Results.BadRequest(new { error = "Selecciona una decisión válida." });
            var comment = body.RootElement.TryGetProperty("comment", out var commentValue) ? commentValue.GetString() : null;
            if (comment?.Length > 4000) return Results.BadRequest(new { error = "El comentario es demasiado largo." });
            await using var c = new NpgsqlConnection(db); await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync();
            var rows = await QueryAsync(c, "UPDATE ai_analysis SET analyst_decision=@d,analyst_comment=@c,reviewed_at=now() WHERE id=@id RETURNING id", [("d", decision), ("c", comment), ("id", id)]);
            if (rows.Count == 0) return Results.NotFound(); await AuditAsync(c, user, "ai.review", "ai_analysis", id.ToString(), new { decision }); await tx.CommitAsync(); return Results.Ok(rows[0]);
        }).RequireAuthorization("admin");
        app.MapGet("/api/v1/platform", () => Results.Ok(new { version = typeof(ConsoleEndpoints).Assembly.GetName().Version?.ToString(3), environment = app.Environment.EnvironmentName, database = "local" == Environment.GetEnvironmentVariable("AEGISSOC_DATABASE_LOCATION") ? "Local" : "Configurada en el servicio" })).RequireAuthorization("viewer");
    }
    private static bool Allowed(string resource, ClaimsPrincipal user) => ReadModels.Queries.ContainsKey(resource) && (!AdminResources.Contains(resource) || user.IsInRole("admin") || resource == "audit" && user.IsInRole("operator"));
    private static Guid? AuditActor(string resource, ClaimsPrincipal user) =>
        resource == "audit" && !user.IsInRole("admin") ? Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!) : null;

    private static TimeZoneInfo ReportZone(string zone)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(zone) ? "America/Santiago" : zone); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        { throw new ArgumentException("Zona horaria no válida."); }
    }

    private static DateTimeOffset StartOfDay(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        // In Santiago the spring transition can skip midnight.
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
    public sealed record Filter(string Search, string Source, string Severity, string Status, string Asset, DateTimeOffset? From, DateTimeOffset? To, int Page, int PageSize, string Sort, string Direction, string Category = "", DateOnly? FromDate = null, DateOnly? ToDate = null, string Actor = "")
    {
        public static Filter Parse(IQueryCollection query)
        {
            DateTimeOffset? Date(string key) { var text = query[key].ToString(); if (text == "") return null; if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) || !System.Text.RegularExpressions.Regex.IsMatch(text, @"(?:Z|[+-]\d\d:\d\d)$")) throw new ArgumentException("Las fechas deben incluir zona horaria. Selecciona el periodo nuevamente."); return d.ToUniversalTime(); }
            DateOnly? Day(string key)
            {
                var text = query[key].ToString();
                if (text == "") return null;
                if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                    date == DateOnly.MinValue || date == DateOnly.MaxValue)
                    throw new ArgumentException("Ingresa fechas válidas para el periodo.");
                return date;
            }

            var from = Date("from"); var to = Date("to");
            var fromDate = Day("fromDate"); var toDate = Day("toDate");
            if ((fromDate.HasValue || toDate.HasValue) && (from.HasValue || to.HasValue))
                throw new ArgumentException("Usa fechas de calendario o marcas de tiempo para el periodo.");
            if (from > to || fromDate > toDate) throw new ArgumentException("La fecha Desde debe ser anterior o igual a Hasta.");
            if (fromDate.HasValue || toDate.HasValue)
            {
                var zone = ReportZone(query["timezone"].ToString());
                if (fromDate.HasValue) from = StartOfDay(fromDate.Value, zone);
                if (toDate.HasValue) to = StartOfDay(toDate.Value.AddDays(1), zone);
            }
            return new(query["search"].ToString().Trim(), query["source"].ToString(), query["severity"].ToString(), query["status"].ToString(), query["asset"].ToString(), from, to, Math.Clamp(int.TryParse(query["page"], out var p) ? p : 1, 1, 1000000), Math.Clamp(int.TryParse(query["pageSize"], out var n) ? n : 50, 1, 200), query["sort"].ToString(), query["direction"] == "asc" ? "ASC" : "DESC", query["category"].ToString(), fromDate, toDate, query["actor"].ToString());
        }
    }
    private static string AnalysisTarget(string resource) => resource == "events"
        ? "CASE WHEN a.incident_id IS NULL AND cardinality(a.input_event_ids)=1 THEN a.input_event_ids[1] END"
        : "a.incident_id";

    public static async Task<(List<Dictionary<string, object?>> Rows, long Total, Dictionary<string, long>? StatusCounts)> BrowseAsync(NpgsqlConnection c, string resource, Filter f, long limit, long offset, CancellationToken ct = default, Guid? auditActor = null, bool countStatuses = false, long? requiredEnd = null)
    {
        var query = ReadModels.Queries[resource]; var clauses = new List<string>(); var args = new List<(string, object?)>();
        if (auditActor.HasValue)
        {
            query = ReadModels.AuditQuery + " WHERE actor_user_id=@actorId";
            args.Add(("actorId", auditActor.Value));
        }
        if (resource == "audit" && f.Actor != "") { clauses.Add("r.actor=@filterActor"); args.Add(("filterActor", f.Actor)); }
        if (f.Search != "") { clauses.Add("row_to_json(r)::text ILIKE @search ESCAPE '\\'"); args.Add(("search", "%" + f.Search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%")); }
        if (resource == "events" && f.Category != "") { clauses.Add("r.category=@category"); args.Add(("category", f.Category)); }
        if (f.Source != "") { clauses.Add(SourcePredicate(resource)); args.Add(("source", f.Source)); }
        if (resource != "assets" && f.Severity != "") { clauses.Add(resource is "events" or "incidents" ? "r.severity=@severity" : "COALESCE(to_jsonb(r)->>'severity',to_jsonb(r)->>'criticality')=@severity"); args.Add(("severity", f.Severity)); }
        if (f.Asset != "") { clauses.Add(resource is "events" or "incidents" or "assets" ? "r.\"assetKey\"=@asset" : "to_jsonb(r)->>'assetKey'=@asset"); args.Add(("asset", f.Asset)); }
        if (TimeColumns.TryGetValue(resource, out var time))
        {
            if (f.From.HasValue) { clauses.Add($"r.\"{time}\">=@from"); args.Add(("from", f.From.Value)); }
            if (f.To.HasValue) { clauses.Add(f.ToDate.HasValue ? $"r.\"{time}\"<@to" : $"r.\"{time}\"<=@to"); args.Add(("to", f.To.Value)); }
        }
        string Where() => clauses.Count > 0 ? " WHERE " + string.Join(" AND ", clauses) : "";
        var analyzed = $"r.id IN (SELECT {AnalysisTarget(resource)} FROM ai_analysis a)";
        Dictionary<string, long>? statusCounts = null;
        if (countStatuses)
        {
            var counts = await QueryAsync(c, $"SELECT status,count(*) AS total,count(*) FILTER (WHERE {analyzed}) AS analyzed FROM ({query}) r{Where()} GROUP BY status", args, ct);
            statusCounts = counts.ToDictionary(row => (string)row["status"]!, row => (long)row["total"]!);
            statusCounts["analyzed"] = counts.Sum(row => (long)row["analyzed"]!);
            statusCounts["active"] = new[] { "open", "investigating", "contained" }.Sum(status => statusCounts.GetValueOrDefault(status));
        }
        if (f.Status == "analyzed" && resource is ("events" or "incidents")) clauses.Add(analyzed);
        else if (f.Status == "active") clauses.Add(resource == "incidents" ? "r.status IN ('open','investigating','contained')" : "to_jsonb(r)->>'status' IN ('open','investigating','contained')");
        else if (f.Status != "") { clauses.Add(resource == "incidents" ? "r.status=@status" : "to_jsonb(r)->>'status'=@status"); args.Add(("status", f.Status)); }
        var where = Where();
        var defaultSort = TimeColumns.TryGetValue(resource, out var timeField) ? $"r.\"{timeField}\"" : "r.id";
        var sort = System.Text.RegularExpressions.Regex.IsMatch(f.Sort, @"^[a-zA-Z][a-zA-Z0-9]*$") ? $"to_jsonb(r)->>'{f.Sort}'" : defaultSort;
        if (f.Sort == "incidentNumber") sort = "(to_jsonb(r)->>'incidentNumber')::bigint";
        if (f.Sort is "severity" or "criticality") sort = $"CASE to_jsonb(r)->>'{f.Sort}' WHEN 'critical' THEN 4 WHEN 'high' THEN 3 WHEN 'medium' THEN 2 WHEN 'low' THEN 1 ELSE 0 END";
        var total = await ScalarAsync(c, $"SELECT count(*) FROM ({query}) r{where}", args, ct);
        if (requiredEnd > total)
            throw new ArgumentException($"El intervalo supera los {total} registros disponibles. Actualiza la vista previa.");
        var rows = await QueryAsync(c, $"SELECT * FROM ({query}) r{where} ORDER BY {sort} {f.Direction} NULLS LAST,r.id LIMIT @limit OFFSET @offset", [.. args, ("limit", limit), ("offset", offset)], ct);
        return (rows, total, statusCounts);
    }
    public static async Task<IResult> ExportAsync(string resource, HttpContext ctx, string db, bool requireRange = false)
    {
        if (!Allowed(resource, ctx.User)) return AdminResources.Contains(resource) ? Results.Forbid() : Results.NotFound();
        var format = ctx.Request.Query["format"].ToString(); if (format is not ("csv" or "json" or "pdf")) return Results.BadRequest(new { error = "Selecciona CSV, JSON o PDF." });
        var filter = Filter.Parse(ctx.Request.Query); var zone = ctx.Request.Query["timezone"].ToString();
        var tz = ReportZone(zone);
        var range = ParseExportRange(ctx.Request.Query);
        if (requireRange && range is null)
            return Results.BadRequest(new { error = "Indica el primer y el último registro de la descarga." });
        await using var c = await RequestScope.OpenAsync(db, ctx.User); await using var tx = await c.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var limit = range is { } requested ? requested.To - requested.From + 1 : ExportLimit;
        var offset = (range?.From ?? 1) - 1;
        var result = await BrowseAsync(c, resource, filter, limit, offset, ctx.RequestAborted,
            AuditActor(resource, ctx.User), requiredEnd: range?.To);
        var truncated = range is null && result.Total > ExportLimit;
        ctx.Response.Headers["X-Total-Count"] = result.Total.ToString(CultureInfo.InvariantCulture);
        ctx.Response.Headers["X-Export-Count"] = result.Rows.Count.ToString(CultureInfo.InvariantCulture);
        ctx.Response.Headers["X-Export-Truncated"] = truncated ? "true" : "false";
        var metadata = new
        {
            generatedAt = DateTimeOffset.UtcNow, timezone = tz.Id, total = result.Total,
            exported = result.Rows.Count, truncated, recordFrom = range?.From, recordTo = range?.To,
            filters = filter
        };
        var suffix = range is { } bounds ? $"-{bounds.From}-{bounds.To}" : "";
        var filename = $"aegissoc-{resource}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}{suffix}.{format}";
        IResult file = format switch
        {
            "json" => Results.File(JsonSerializer.SerializeToUtf8Bytes(new { metadata, items = result.Rows }), "application/json", filename),
            "pdf" => Results.File(ReportPdf.Create(resource, result.Rows, metadata, tz), "application/pdf", filename),
            _ => Results.File(Encoding.UTF8.GetBytes("\ufeff" + SafeCsv(result.Rows)), "text/csv; charset=utf-8", filename)
        };
        await AuditAsync(c, ctx.User, "report.export", resource, null, new { format, metadata });
        await tx.CommitAsync();
        return file;
    }
    private static (long From, long To)? ParseExportRange(IQueryCollection query)
    {
        if (!query.ContainsKey("recordFrom") && !query.ContainsKey("recordTo")) return null;
        if (!long.TryParse(query["recordFrom"], NumberStyles.None, CultureInfo.InvariantCulture, out var from) ||
            !long.TryParse(query["recordTo"], NumberStyles.None, CultureInfo.InvariantCulture, out var to) ||
            from < 1 || to < from)
            throw new ArgumentException("Ingresa dos números enteros positivos. El registro Desde debe ser menor o igual al registro Hasta.");
        if (to - from >= ExportLimit)
            throw new ArgumentException("El intervalo puede incluir hasta 5.000 registros por descarga.");
        return (from, to);
    }
    public static string CsvCell(object? value)
    {
        var s = ValueText(value); var first = s.TrimStart();
        if (first.Length > 0 && ("=+-@\t\r\n＝＋－＠".Contains(first[0]) || s.Length > 0 && "\t\r\n".Contains(s[0]))) s = "\t" + s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }
    public static string SafeCsv(List<Dictionary<string, object?>> rows) { if (rows.Count == 0) return ""; var keys = rows[0].Keys.ToArray(); return string.Join("\r\n", new[] { string.Join(",", keys.Select(CsvCell)) }.Concat(rows.Select(r => string.Join(",", keys.Select(k => CsvCell(r.GetValueOrDefault(k))))))); }
    public static string ValueText(object? v) => v switch { null => "", DateTime d => d.ToUniversalTime().ToString("O"), DateTimeOffset d => d.ToString("O"), Array a => string.Join(", ", a.Cast<object>()), _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "" };
    public static async Task<List<Dictionary<string, object?>>> QueryAsync(NpgsqlConnection c, string sql, IEnumerable<(string, object?)>? args = null, CancellationToken ct = default) { await using var cmd = new NpgsqlCommand(sql, c); if (args is not null) foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value); await using var r = await cmd.ExecuteReaderAsync(ct); var list = new List<Dictionary<string, object?>>(); while (await r.ReadAsync(ct)) { var row = new Dictionary<string, object?>(); for (var i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i); list.Add(row); } return list; }
    public static async Task<long> ScalarAsync(NpgsqlConnection c, string sql, IEnumerable<(string, object?)> args, CancellationToken ct = default) { await using var cmd = new NpgsqlCommand(sql, c); foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value); return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)); }
    public static Task AuditAsync(NpgsqlConnection c, ClaimsPrincipal user, string action, string entity, string? id, object data) =>
        AuditConnection.WriteAsync(c, user.Identity?.Name ?? "system", action, entity, id, data, user);
    public static List<object> EffectiveSettings() => [
        new {id="AEGISSOC_POLL_SECONDS",key="Intervalo de recolección",value=IntegrationWorker.PollSeconds("wazuh").ToString(CultureInfo.InvariantCulture),description="Segundos entre lecturas de cada tipo de fuente. Los ciclos no se solapan; una lectura lenta puede superar este intervalo.",readOnly=true},
        new {id="AEGISSOC_CORRELATION_SECONDS",key="Intervalo de correlación",value=IntegrationWorker.CorrelationSeconds.ToString(CultureInfo.InvariantCulture),description="Segundos entre evaluaciones; se ejecutan independientemente de las fuentes.",readOnly=true},
        new {id="AEGISSOC_OLLAMA_POLL_SECONDS",key="Intervalo de comprobación de IA",value=IntegrationWorker.PollSeconds("ollama").ToString(CultureInfo.InvariantCulture),description="Segundos entre comprobaciones de conectividad de Ollama.",readOnly=true},
        new {id="OLLAMA_BASE_URL",key="Servicio de análisis IA",value=Environment.GetEnvironmentVariable("OLLAMA_BASE_URL")??"http://127.0.0.1:11434",description="Dirección efectiva; gestionada en el archivo de entorno del servicio.",readOnly=true},
        new {id="OLLAMA_MODEL",key="Modelo de análisis IA",value=Environment.GetEnvironmentVariable("OLLAMA_MODEL")??"qwen3:4b-instruct-2507-q4_K_M",description="Modelo efectivo para generar análisis.",readOnly=true},
        new {id="AEGISSOC_RETENTION_DAYS",key="Retención de eventos sin relaciones",value=Environment.GetEnvironmentVariable("AEGISSOC_RETENTION_DAYS")??"0",description="Días. 0 conserva todo. Nunca elimina evidencia enlazada a incidentes o análisis.",readOnly=true},
        new {id="EXPORT_LIMIT",key="Límite por exportación",value=ExportLimit.ToString(CultureInfo.InvariantCulture),description="Registros; la descarga informa cuando se alcanza el límite.",readOnly=true}
    ];
}
