using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

// Native, in-process collectors. Source health represents the ability to read
// the source; it does not imply that a source has produced security events.
public sealed class IntegrationWorker : BackgroundService
{
    private readonly string _connectionString;
    private readonly IHttpClientFactory _clients;
    private readonly ILogger<IntegrationWorker> _logger;
    public static int PollSeconds(string type) => ReadInterval(type == "ollama" ? "AEGISSOC_OLLAMA_POLL_SECONDS" : "AEGISSOC_POLL_SECONDS", type == "ollama" ? 30 : 1);
    public static int CorrelationSeconds => ReadInterval("AEGISSOC_CORRELATION_SECONDS", 1);
    private static int ReadInterval(string name, int fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        if (!int.TryParse(value, out var seconds) || seconds is < 1 or > 300)
            throw new InvalidOperationException($"{name} requiere segundos enteros entre 1 y 300.");
        return seconds;
    }

    public IntegrationWorker(string connectionString, IHttpClientFactory clients, ILogger<IntegrationWorker> logger)
    {
        _connectionString = connectionString;
        _clients = clients;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Each source family and correlation have their own serial loop. A slow
        // vCenter/Ollama request cannot hold up log ingestion or rule evaluation.
        var tasks = new[] { "wazuh", "pfsense-suricata", "checkmk", "vmware", "ollama" }
            .Select(type => PollAsync(() => RunCycleAsync(type, stoppingToken), PollSeconds(type), type, stoppingToken))
            .Append(PollAsync(() => EvaluateRulesAsync(stoppingToken), CorrelationSeconds, "correlation", stoppingToken));
        await Task.WhenAll(tasks);
    }

    private async Task PollAsync(Func<Task> action, int seconds, string name, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        try
        {
            do
            {
                try { await action(); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex) { _logger.LogError(ex, "Integration loop {Loop} failed", name); }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    public async Task<object> TestConnectionAsync(Guid id, CancellationToken ct)
    {
        await using var c = new NpgsqlConnection(_connectionString); await c.OpenAsync(ct);
        var rows = await ConsoleEndpoints.QueryAsync(c, "SELECT id,name,type,endpoint,config::text,secret_ref FROM integration_config WHERE id=@id", [("id", id)], ct);
        if (rows.Count == 0) throw new ArgumentException("No existe esta fuente."); var row = rows[0]; using var cfg = JsonDocument.Parse((string)row["config"]!);
        var source = new Integration(id, (string)row["name"]!, (string)row["type"]!, (string?)row["endpoint"], cfg.RootElement, (string?)row["secret_ref"]);
        try
        {
            if (source.Type is "wazuh" or "pfsense-suricata")
            {
                var path = String(source.Config, "logFile") ?? (source.Type == "wazuh" ? "/var/ossec/logs/alerts/alerts.json" : "/var/log/pfsense-remote.log");
                var checkpoint = await GetOffsetAsync(source.Id, ct); await LogReader.ReadAsync(path, checkpoint.Offset, checkpoint.Identity, ct);
            }
            else if (source.Type == "ollama") await CheckOllamaAsync(source, ct);
            else if (source.Type == "checkmk")
            {
                var credentials = ReadSecret(source.SecretRef); using var client = NewHttpClient(source.Config);
                await GetCheckmkCollectionAsync(client, RequireHttpEndpoint(source.Endpoint, requireLocalLab: true), credentials.User, credentials.Password, "domain-types/host/collections/all?columns=name&columns=state", ct);
            }
            else if (source.Type == "vmware")
            {
                var endpoint = RequireHttpEndpoint(source.Endpoint, requireHttps: true); var credentials = ReadSecret(source.SecretRef); using var client = NewHttpClient(source.Config);
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint + "/api/session"); request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials.User + ":" + credentials.Password)));
                using var response = await client.SendAsync(request, ct); response.EnsureSuccessStatusCode(); var session = (await response.Content.ReadAsStringAsync(ct)).Trim().Trim('"');
                try { using var inventory = new HttpRequestMessage(HttpMethod.Get, endpoint + "/api/vcenter/vm"); inventory.Headers.TryAddWithoutValidation("vmware-api-session-id", session); using var inventoryResponse = await client.SendAsync(inventory, ct); inventoryResponse.EnsureSuccessStatusCode(); }
                finally { using var logout = new HttpRequestMessage(HttpMethod.Delete, endpoint + "/api/session"); logout.Headers.TryAddWithoutValidation("vmware-api-session-id", session); using var logoutResponse = await client.SendAsync(logout, ct); }
            }
            await SetHealthAsync(id, "healthy", null, ct); return new { message = "Conexión verificada: " + source.Name + ". La fuente respondió correctamente." };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { await SetHealthAsync(id, "offline", ex.Message, ct); throw new ArgumentException("No se pudo leer la fuente. " + ex.Message); }
    }

    private async Task RunCycleAsync(string type, CancellationToken ct)
    {
        List<Integration> sources;
        await using (var connection = new NpgsqlConnection(_connectionString))
        {
            await connection.OpenAsync(ct);
            await using var command = new NpgsqlCommand("SELECT id,name,type,endpoint,enabled,config::text,secret_ref FROM integration_config WHERE enabled AND type=@type ORDER BY name", connection);
            command.Parameters.AddWithValue("type", type);
            await using var reader = await command.ExecuteReaderAsync(ct);
            sources = [];
            while (await reader.ReadAsync(ct))
            {
                var config = JsonDocument.Parse(reader.GetString(5)).RootElement.Clone();
                sources.Add(new Integration(reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3), config, reader.IsDBNull(6) ? null : reader.GetString(6)));
            }
        }

        foreach (var source in sources)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                int? inventoryCount = null;
                switch (source.Type)
                {
                    case "pfsense-suricata": await CollectFileAsync(source, "suricata", ct); break;
                    case "wazuh": await CollectFileAsync(source, "wazuh", ct); break;
                    case "checkmk": inventoryCount = await CollectCheckmkAsync(source, ct); break;
                    case "ollama": await CheckOllamaAsync(source, ct); break;
                    case "vmware": inventoryCount = await CollectVmwareAsync(source, ct); break;
                    default: throw new InvalidOperationException("Unknown integration type");
                }
                var inventorySource = source.Type is "checkmk" or "vmware";
                var noInventory = inventorySource && inventoryCount == 0;
                var diagnostic = noInventory
                    ? source.Type == "vmware"
                        ? "vCenter respondió correctamente, pero la API no devolvió VMs visibles. Revisa permisos de lectura de inventario y propagación sobre las carpetas/centros de datos."
                        : "Checkmk respondió correctamente, pero no devolvió hosts monitorizados. Agrega hosts y activa los cambios en Checkmk."
                    : null;
                await SetHealthAsync(source.Id, noInventory ? "degraded" : "healthy", diagnostic, ct, inventoryCount);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning("Integration {Integration} ({Type}) check failed: {Message}", source.Name, source.Type, ex.Message);
                var detail = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
                if (detail.Length > 500) detail = detail[..500];
                await SetHealthAsync(source.Id, ex is UnauthorizedAccessException or InvalidDataException ? "degraded" : "offline", detail, ct);
            }
        }
    }

    private async Task CollectFileAsync(Integration source, string collector, CancellationToken ct)
    {
        var configured = String(source.Config, "logFile");
        var path = collector == "wazuh"
            ? (configured ?? "/var/ossec/logs/alerts/alerts.json")
            : (configured ?? "/var/log/pfsense-remote.log");
        var fullPath = Path.GetFullPath(path);
        var requiredRoot = collector == "wazuh" ? "/var/ossec/logs/alerts/" : "/var/log/";
        if (!fullPath.StartsWith(requiredRoot, StringComparison.Ordinal))
            throw new FileNotFoundException("El log está fuera de su directorio permitido.");
        var checkpoint = await GetOffsetAsync(source.Id, ct);
        var batch = await LogReader.ReadAsync(fullPath, checkpoint.Offset, checkpoint.Identity, ct);
        var length = LogReader.CompleteLength(batch.Bytes); var parseErrors = 0;
        var text = Encoding.UTF8.GetString(batch.Bytes, 0, length);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (collector == "wazuh") await ProcessWazuhLineAsync(source, line.TrimEnd('\r'), ct);
                else await ProcessSuricataLineAsync(source, line.TrimEnd('\r'), ct);
            }
            catch (Exception ex) when (ex is JsonException or FormatException) { parseErrors++; }
        }
        // Never jump over backlog or incomplete records. The next cycle resumes here.
        await SaveOffsetAsync(source.Id, batch.Offset + length, batch.Identity, ct);
        await using var c = new NpgsqlConnection(_connectionString); await c.OpenAsync(ct);
        await ConsoleEndpoints.QueryAsync(c, "INSERT INTO integration_telemetry(integration_id,backlog_bytes,parse_errors) VALUES(@id,@backlog,@errors) ON CONFLICT(integration_id) DO UPDATE SET backlog_bytes=EXCLUDED.backlog_bytes,parse_errors=integration_telemetry.parse_errors+EXCLUDED.parse_errors,updated_at=now()", [("id", source.Id), ("backlog", batch.Remaining + batch.Bytes.Length - length), ("errors", parseErrors)], ct);
        if (parseErrors > 0) _logger.LogWarning("{Source}: {Errors} records could not be parsed", source.Name, parseErrors);
    }

    private async Task ProcessSuricataLineAsync(Integration source, string line, CancellationToken ct)
    {
        var parsed = NetworkTextLog.Parse(line, String(source.Config, "timezone") ?? "America/Santiago");
        if (parsed is not null)
        {
            var types = Array(source.Config, "eventTypes");
            if (parsed.Category == "alert" && types.Count > 0 && !types.Contains("alert", StringComparer.OrdinalIgnoreCase)) return;
            await InsertEventAsync(source, parsed.Reference, parsed.OccurredAt, parsed.AssetIp, parsed.Category, parsed.Severity,
                parsed.Title, line, parsed.Normalized, ct, parsed.AssetIp, "network");
            return;
        }
        var payload = NetworkTextLog.EvePayload(line);
        if (payload is null) return;
        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        var eventType = String(root, "event_type") ?? "unknown";
        var allowedTypes = Array(source.Config, "eventTypes");
        if (allowedTypes.Count == 0) allowedTypes = ["alert", "drop"];
        if (!allowedTypes.Contains(eventType, StringComparer.OrdinalIgnoreCase)) return;

        var alert = Prop(root, "alert");
        var srcIp = String(root, "src_ip");
        var dstIp = String(root, "dest_ip");
        var signature = String(alert, "signature");
        var signatureId = String(alert, "signature_id");
        var numericSeverity = Integer(alert, "severity");
        var severity = numericSeverity switch { 1 => "critical", 2 => "high", 3 => "medium", _ => "low" };
        var when = ParseTime(String(root, "timestamp"));
        var sourceRef = $"suricata:{String(root, "flow_id") ?? "na"}:{String(root, "timestamp") ?? Hash(line)}:{signatureId ?? eventType}";
        var assetKey = IsPrivateIp(dstIp) ? dstIp : IsPrivateIp(srcIp) ? srcIp : null;
        var normalized = new
        {
            eventType,
            srcIp,
            srcPort = Integer(root, "src_port"),
            dstIp,
            dstPort = Integer(root, "dest_port"),
            protocol = String(root, "proto"),
            flowId = String(root, "flow_id"),
            signatureId,
            signature,
            action = String(alert, "action"),
            sensor = String(root, "host")
        };
        await InsertEventAsync(source, sourceRef, when, assetKey, eventType == "drop" ? "alert" : eventType, severity,
            signature ?? $"Suricata {eventType}", payload, normalized, ct, assetKey, "network");
    }

    private async Task ProcessWazuhLineAsync(Integration source, string line, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        var rule = Prop(root, "rule");
        var agent = Prop(root, "agent");
        var level = Integer(rule, "level") ?? 0;
        var minLevel = Integer(source.Config, "minimumLevel") ?? 3;
        if (level < minLevel) return;
        var agentId = String(agent, "id");
        var agentName = String(agent, "name");
        var agentIp = String(agent, "ip");
        var ruleId = String(rule, "id");
        var groups = Array(rule, "groups");
        var authFailure = groups.Any(g => g.Contains("auth", StringComparison.OrdinalIgnoreCase) &&
            (g.Contains("fail", StringComparison.OrdinalIgnoreCase) || g.Contains("invalid", StringComparison.OrdinalIgnoreCase) || g.Contains("denied", StringComparison.OrdinalIgnoreCase)));
        var description = String(rule, "description") ?? "Wazuh alert";
        var severity = level switch { >= 12 => "critical", >= 8 => "high", >= 5 => "medium", >= 3 => "low", _ => "informational" };
        var timestamp = String(root, "timestamp");
        var sourceRef = "wazuh:" + (String(root, "id") ?? Hash(line));
        var normalized = new
        {
            eventType = "wazuh-alert",
            agentId,
            agentName,
            agentIp,
            ruleId,
            ruleGroups = groups,
            ruleLevel = level,
            description,
            location = String(root, "location"),
            authFailure,
            srcIp = String(Prop(root, "data"), "srcip"),
            user = String(Prop(root, "data"), "srcuser")
        };
        var assetKey = agentName;
        var aliases = IsPrivateIp(agentIp) ? new[] { agentIp! } : System.Array.Empty<string>();
        await InsertEventAsync(source, sourceRef, ParseTime(timestamp), assetKey, "endpoint", severity, description, line, normalized, ct,
            IsPrivateIp(agentIp) ? agentIp : null, "server", agentName, aliases);
    }

    private async Task CheckOllamaAsync(Integration source, CancellationToken ct)
    {
        var root = new Uri(RequireHttpEndpoint(source.Endpoint, requireLocalLab: true));
        var baseUrl = root.ToString().TrimEnd('/');
        using var response = await _clients.CreateClient("integrations").GetAsync(baseUrl + "/api/tags", ct);
        response.EnsureSuccessStatusCode();
    }

    private async Task<int> CollectCheckmkAsync(Integration source, CancellationToken ct)
    {
        var endpoint = RequireHttpEndpoint(source.Endpoint, requireLocalLab: true);
        var (username, password) = ReadSecret(source.SecretRef);
        using var client = NewHttpClient(source.Config);
        var hosts = await GetCheckmkCollectionAsync(client, endpoint, username, password,
            "domain-types/host/collections/all?columns=name&columns=state&columns=address", ct);
        var hostNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hostStates = 0;
        foreach (var item in hosts)
        {
            var ext = Prop(item, "extensions");
            if (ext.ValueKind != JsonValueKind.Object) ext = item;
            var attributes = Prop(ext, "attributes");
            var name = String(ext, "name") ?? String(attributes, "name") ?? String(item, "id") ?? String(item, "title");
            var state = Integer(ext, "state") ?? Integer(attributes, "state");
            if (string.IsNullOrWhiteSpace(name)) continue;
            hostNames.Add(name);
            await TouchAssetAsync(source, name, name, String(ext, "address") ?? String(attributes, "ipaddress"), "host", ct);
            if (state is null) continue;
            hostStates++;
            await ProcessCheckmkStateAsync(source, "host:" + name, name, "Host", state.Value,
                String(ext, "plugin_output") ?? String(attributes, "plugin_output"), name, ct);
        }
        if (hosts.Count > 0 && hostStates == 0)
            throw new InvalidDataException("Checkmk devolvió hosts, pero ningún estado. Revisa las columnas de la API REST en Help > Developer resources > REST API.");

        var services = await GetCheckmkCollectionAsync(client, endpoint, username, password,
            "domain-types/service/collections/all?columns=host_name&columns=description&columns=state&columns=plugin_output", ct);
        var serviceStates = 0;
        foreach (var item in services)
        {
            var ext = Prop(item, "extensions");
            if (ext.ValueKind != JsonValueKind.Object) ext = item;
            var attributes = Prop(ext, "attributes");
            var host = String(ext, "host_name") ?? String(attributes, "host_name");
            var name = String(ext, "description") ?? String(attributes, "description");
            var state = Integer(ext, "state") ?? Integer(attributes, "state");
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(name)) continue;
            hostNames.Add(host);
            await TouchAssetAsync(source, host, host, null, "host", ct);
            if (state is null) continue;
            serviceStates++;
            await ProcessCheckmkStateAsync(source, $"service:{host}:{name}", host, name, state.Value,
                String(ext, "plugin_output") ?? String(attributes, "plugin_output"), host, ct);
        }
        if (services.Count > 0 && serviceStates == 0)
            throw new InvalidDataException("Checkmk devolvió servicios, pero ningún estado de servicio. Revisa la respuesta del endpoint de estado de servicios.");
        return hostNames.Count;
    }

    private async Task<List<JsonElement>> GetCheckmkCollectionAsync(HttpClient client, string endpoint, string username, string password, string relativePath, CancellationToken ct)
    {
        var url = endpoint.TrimEnd('/') + "/" + relativePath;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {username} {password}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var result = Prop(doc.RootElement, "value");
        if (result.ValueKind != JsonValueKind.Array)
            throw new JsonException("Respuesta Checkmk inválida: no contiene la colección 'value'. Verifica la ruta y permisos de la API REST.");
        return result.EnumerateArray().Select(x => x.Clone()).ToList();
    }

    private async Task ProcessCheckmkStateAsync(Integration source, string itemKey, string host, string service, int state, string? output, string assetKey, CancellationToken ct)
    {
        var current = state.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var prior = await GetItemStateAsync(source.Id, itemKey, ct);
        if (prior == current) return;
        if (prior is null && state == 0) { await SaveItemStateAsync(source.Id, itemKey, current, ct); return; }
        var stateName = service == "Host" ? state switch { 0 => "UP", 1 => "DOWN", 2 => "UNREACH", _ => "UNKNOWN" }
            : state switch { 0 => "OK", 1 => "WARN", 2 => "CRIT", _ => "UNKNOWN" };
        var severity = service == "Host"
            ? state switch { 0 => "informational", 1 => "critical", 2 => "high", _ => "medium" }
            : state switch { 0 => "informational", 1 => "medium", 2 => "critical", _ => "high" };
        var title = prior is null
            ? $"Checkmk {service} {host}/{(service == "Host" ? "" : service)}: {stateName}"
            : $"Checkmk cambió a {stateName}: {host} / {service}";
        var payload = new { hostName = host, serviceName = service, checkmkState = stateName, state, previousState = prior, pluginOutput = output };
        await InsertEventAsync(source, $"checkmk:{itemKey}:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}", DateTimeOffset.UtcNow,
            assetKey, "availability", severity, title, output ?? title, payload, ct, null, "host", host);
        await SaveItemStateAsync(source.Id, itemKey, current, ct);
    }

    private async Task ProcessVmwareStateAsync(Integration source, string vmId, string name, string power, string? guestOs, CancellationToken ct)
    {
        var itemKey = "vm:" + vmId;
        var prior = await GetItemStateAsync(source.Id, itemKey, ct);
        if (prior == power) return;
        if (prior is null) { await SaveItemStateAsync(source.Id, itemKey, power, ct); return; }
        var severity = power == "POWERED_ON" ? "informational" : "medium";
        var title = prior is null ? $"VMware: estado inicial de {name}: {power}" : $"VMware: {name} cambió de {prior} a {power}";
        var payload = new { hostName = name, vmId, vmPowerState = power, previousPowerState = prior, guestOs };
        await InsertEventAsync(source, $"vmware:{vmId}:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}", DateTimeOffset.UtcNow,
            name, "virtualization", severity, title, guestOs ?? title, payload, ct, null, "vm", name);
        await SaveItemStateAsync(source.Id, itemKey, power, ct);
    }

    private async Task<int> CollectVmwareAsync(Integration source, CancellationToken ct)
    {
        var endpoint = RequireHttpEndpoint(source.Endpoint, requireHttps: true);
        var (username, password) = ReadSecret(source.SecretRef);
        using var client = NewHttpClient(source.Config);
        using var login = new HttpRequestMessage(HttpMethod.Post, endpoint.TrimEnd('/') + "/api/session");
        login.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}")));
        using var loginResponse = await client.SendAsync(login, ct);
        loginResponse.EnsureSuccessStatusCode();
        var session = (await loginResponse.Content.ReadAsStringAsync(ct)).Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(session)) throw new InvalidOperationException("vCenter returned an empty session token");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint.TrimEnd('/') + "/api/vcenter/vm");
            request.Headers.TryAddWithoutValidation("vmware-api-session-id", session);
            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("Unexpected vCenter VM response");
            var vms = doc.RootElement.EnumerateArray().ToArray();
            foreach (var vm in vms)
            {
                var id = String(vm, "vm");
                var name = String(vm, "name");
                var power = String(vm, "power_state") ?? "UNKNOWN";
                if (string.IsNullOrWhiteSpace(id)) continue;
                string? ipAddress = null;
                string? guestHostname = null;
                if (power == "POWERED_ON")
                {
                    using var identityRequest = new HttpRequestMessage(HttpMethod.Get, endpoint.TrimEnd('/') + "/api/vcenter/vm/" + Uri.EscapeDataString(id) + "/guest/identity");
                    identityRequest.Headers.TryAddWithoutValidation("vmware-api-session-id", session);
                    using var identityResponse = await client.SendAsync(identityRequest, ct);
                    if (identityResponse.IsSuccessStatusCode)
                    {
                        using var identity = JsonDocument.Parse(await identityResponse.Content.ReadAsStringAsync(ct));
                        ipAddress = String(identity.RootElement, "ip_address");
                        guestHostname = String(identity.RootElement, "host_name");
                    }
                    // VMware Tools may be unavailable. Inventory/state still remain usable.
                    else if (identityResponse.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadRequest))
                        _logger.LogWarning("Guest IP unavailable for VM {Vm}: HTTP {Status}", name ?? id, (int)identityResponse.StatusCode);
                }
                await TouchAssetAsync(source, name ?? id, guestHostname ?? name ?? id, ipAddress, "vm", ct);
                // Wazuh may know the same guest by its hostname without reporting an IP (manager agent).
                if (IPAddress.TryParse(ipAddress, out _) && !string.IsNullOrWhiteSpace(guestHostname) && guestHostname.Contains('.') && !guestHostname.EndsWith(".localdomain", StringComparison.OrdinalIgnoreCase))
                {
                    await using var c = new NpgsqlConnection(_connectionString); await c.OpenAsync(ct);
                    await ConsoleEndpoints.QueryAsync(c, "UPDATE asset SET ip_address=CAST(@ip AS inet),updated_at=now() WHERE asset_key=@host AND ip_address IS NULL", [("ip", ipAddress), ("host", guestHostname)], ct);
                }
                await ProcessVmwareStateAsync(source, id, name ?? id, power, String(vm, "guest_OS"), ct);
            }
            return vms.Length;
        }
        finally
        {
            try
            {
                using var logout = new HttpRequestMessage(HttpMethod.Delete, endpoint.TrimEnd('/') + "/api/session");
                logout.Headers.TryAddWithoutValidation("vmware-api-session-id", session);
                using var logoutResponse = await client.SendAsync(logout, ct); logoutResponse.EnsureSuccessStatusCode();
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { _logger.LogWarning("Could not close vCenter session for {Source}: {Message}", source.Name, ex.Message); }
        }
    }

    private async Task InsertEventAsync(Integration source, string sourceRef, DateTimeOffset occurredAt, string? assetKey,
        string category, string severity, string title, string description, object normalized, CancellationToken ct,
        string? ipAddress = null, string assetType = "host", string? hostname = null, IEnumerable<string>? assetAliases = null)
    {
        var rawJson = JsonSerializer.Serialize(new { source = source.Type, reference = sourceRef, raw = description, normalized });
        var normalizedJson = JsonSerializer.Serialize(normalized);
        var fingerprint = Hash(rawJson);
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using (var exists = new NpgsqlCommand("SELECT 1 FROM normalized_event WHERE source=@source AND source_reference=@ref LIMIT 1", connection, tx))
        {
            exists.Parameters.AddWithValue("source", source.Type);
            exists.Parameters.AddWithValue("ref", sourceRef);
            if (await exists.ExecuteScalarAsync(ct) is not null) { await tx.RollbackAsync(ct); return; }
        }
        Guid? assetId = null;
        var canonicalAssetKey = assetKey;
        if (string.IsNullOrWhiteSpace(canonicalAssetKey)) canonicalAssetKey = null;
        if (!string.IsNullOrWhiteSpace(assetKey))
        {
            await using (var alias = new NpgsqlCommand("SELECT min(a.asset_key) FROM asset_alias aa JOIN asset a ON a.id=aa.asset_id WHERE aa.alias_value=@value HAVING count(DISTINCT a.id)=1", connection, tx))
            {
                alias.Parameters.AddWithValue("value", assetKey);
                var resolved = await alias.ExecuteScalarAsync(ct);
                if (resolved is string knownKey) canonicalAssetKey = knownKey;
            }
            await using var asset = new NpgsqlCommand("INSERT INTO asset(asset_key,hostname,ip_address,asset_type,last_seen,updated_at) VALUES(@key,@host,CAST(NULLIF(@ip,'') AS inet),@type,@observed,now()) ON CONFLICT(asset_key) DO UPDATE SET hostname=COALESCE(NULLIF(EXCLUDED.hostname,''),asset.hostname),ip_address=COALESCE(EXCLUDED.ip_address,asset.ip_address),last_seen=GREATEST(asset.last_seen,EXCLUDED.last_seen),updated_at=now() RETURNING id", connection, tx);
            asset.Parameters.AddWithValue("key", canonicalAssetKey!);
            asset.Parameters.AddWithValue("host", string.IsNullOrWhiteSpace(hostname) ? canonicalAssetKey! : hostname);
            asset.Parameters.AddWithValue("ip", IPAddress.TryParse(ipAddress, out _) ? ipAddress! : "");
            asset.Parameters.AddWithValue("type", assetType);
            asset.Parameters.AddWithValue("observed", occurredAt.ToUniversalTime());
            assetId = (Guid?)await asset.ExecuteScalarAsync(ct);
            await using (var provenance = new NpgsqlCommand("INSERT INTO asset_source(asset_id,source,source_key,first_seen,last_seen) VALUES(@asset,@source,@key,now(),now()) ON CONFLICT(asset_id,source) DO UPDATE SET source_key=EXCLUDED.source_key,last_seen=now()", connection, tx))
            {
                provenance.Parameters.AddWithValue("asset", assetId!.Value);
                provenance.Parameters.AddWithValue("source", source.Type);
                provenance.Parameters.AddWithValue("key", assetKey);
                await provenance.ExecuteNonQueryAsync(ct);
            }
            if (assetAliases is not null)
            {
                foreach (var aliasValue in assetAliases.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    await using var saveAlias = new NpgsqlCommand("INSERT INTO asset_alias(asset_id,source,alias_value) VALUES(@asset,@source,@alias) ON CONFLICT(source,alias_value) DO UPDATE SET asset_id=EXCLUDED.asset_id", connection, tx);
                    saveAlias.Parameters.AddWithValue("asset", assetId!.Value); saveAlias.Parameters.AddWithValue("source", source.Type); saveAlias.Parameters.AddWithValue("alias", aliasValue);
                    await saveAlias.ExecuteNonQueryAsync(ct);
                }
            }
        }
        var rawId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        await using (var raw = new NpgsqlCommand("INSERT INTO raw_event(id,source,source_reference,raw_payload,payload_sha256) VALUES(@id,@source,@ref,CAST(@payload AS jsonb),@hash)", connection, tx))
        {
            raw.Parameters.AddWithValue("id", rawId); raw.Parameters.AddWithValue("source", source.Type);
            raw.Parameters.AddWithValue("ref", sourceRef); raw.Parameters.AddWithValue("payload", rawJson); raw.Parameters.AddWithValue("hash", fingerprint);
            await raw.ExecuteNonQueryAsync(ct);
        }
        await using (var evt = new NpgsqlCommand("INSERT INTO normalized_event(id,raw_event_id,source,source_reference,occurred_at,asset_key,asset_id,category,severity,title,description,fingerprint,processing_status,normalized_data) VALUES(@id,@raw,@source,@ref,@time,@asset,@assetid,@category,@severity,@title,@description,@fingerprint,'normalized',CAST(@data AS jsonb))", connection, tx))
        {
            evt.Parameters.AddWithValue("id", eventId); evt.Parameters.AddWithValue("raw", rawId); evt.Parameters.AddWithValue("source", source.Type);
            evt.Parameters.AddWithValue("ref", sourceRef); evt.Parameters.AddWithValue("time", occurredAt.ToUniversalTime());
            evt.Parameters.AddWithValue("asset", (object?)canonicalAssetKey ?? DBNull.Value); evt.Parameters.AddWithValue("assetid", (object?)assetId ?? DBNull.Value);
            evt.Parameters.AddWithValue("category", category); evt.Parameters.AddWithValue("severity", severity); evt.Parameters.AddWithValue("title", title);
            evt.Parameters.AddWithValue("description", description.Length > 4000 ? description[..4000] : description);
            evt.Parameters.AddWithValue("fingerprint", fingerprint); evt.Parameters.AddWithValue("data", normalizedJson);
            await evt.ExecuteNonQueryAsync(ct);
        }
        await using (var activity = new NpgsqlCommand("UPDATE integration_config SET last_event_at=now() WHERE id=@id", connection, tx))
        {
            activity.Parameters.AddWithValue("id", source.Id);
            await activity.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    // Keep provenance even when a polled host is healthy and therefore emits no state-change event.
    private async Task TouchAssetAsync(Integration source, string assetKey, string hostname, string? ipAddress, string assetType, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(assetKey)) return;
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        Guid assetId;
        await using (var asset = new NpgsqlCommand("INSERT INTO asset(asset_key,hostname,ip_address,asset_type,last_seen,updated_at) VALUES(@key,@host,CAST(NULLIF(@ip,'') AS inet),@type,now(),now()) ON CONFLICT(asset_key) DO UPDATE SET hostname=COALESCE(NULLIF(EXCLUDED.hostname,''),asset.hostname),ip_address=COALESCE(EXCLUDED.ip_address,asset.ip_address),asset_type=CASE WHEN asset.asset_type IN ('host','unknown') THEN EXCLUDED.asset_type ELSE asset.asset_type END,last_seen=now(),updated_at=now() RETURNING id", connection, tx))
        {
            asset.Parameters.AddWithValue("key", assetKey);
            asset.Parameters.AddWithValue("host", hostname);
            asset.Parameters.AddWithValue("ip", IPAddress.TryParse(ipAddress, out _) ? ipAddress! : "");
            asset.Parameters.AddWithValue("type", assetType);
            assetId = (Guid)(await asset.ExecuteScalarAsync(ct) ?? throw new InvalidOperationException("No se pudo guardar el activo observado"));
        }
        await using (var provenance = new NpgsqlCommand("INSERT INTO asset_source(asset_id,source,source_key,first_seen,last_seen) VALUES(@asset,@source,@key,now(),now()) ON CONFLICT(asset_id,source) DO UPDATE SET source_key=EXCLUDED.source_key,last_seen=now()", connection, tx))
        {
            provenance.Parameters.AddWithValue("asset", assetId);
            provenance.Parameters.AddWithValue("source", source.Type);
            provenance.Parameters.AddWithValue("key", assetKey);
            await provenance.ExecuteNonQueryAsync(ct);
        }
        if (IPAddress.TryParse(ipAddress, out _))
        {
            // Inventory establishes the address-to-host link before network logs
            // arrive. Conflicting aliases are never picked arbitrarily on read.
            await using var alias = new NpgsqlCommand("INSERT INTO asset_alias(asset_id,source,alias_value) VALUES(@asset,@source,@ip) ON CONFLICT(source,alias_value) DO UPDATE SET asset_id=EXCLUDED.asset_id", connection, tx);
            alias.Parameters.AddWithValue("asset", assetId);
            alias.Parameters.AddWithValue("source", source.Type);
            alias.Parameters.AddWithValue("ip", ipAddress!);
            await alias.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public Task EvaluateCorrelationsAsync(CancellationToken ct = default) => EvaluateRulesAsync(ct);

    private async Task EvaluateRulesAsync(CancellationToken ct)
    {
        List<Rule> rules;
        await using (var connection = new NpgsqlConnection(_connectionString))
        {
            await connection.OpenAsync(ct);
            await using var command = new NpgsqlCommand("SELECT id,rule_key,name,description,rule_json::text FROM correlation_rule WHERE enabled", connection);
            await using var reader = await command.ExecuteReaderAsync(ct);
            rules = [];
            while (await reader.ReadAsync(ct)) rules.Add(new Rule(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), JsonDocument.Parse(reader.GetString(4)).RootElement.Clone()));
        }
        foreach (var rule in rules)
        {
            try { await EvaluateRuleAsync(rule, ct); }
            catch (Exception ex) { _logger.LogError(ex, "Correlation rule {RuleKey} failed", rule.Key); }
        }
    }

    private async Task<List<RuleMatch>> EvaluateRuleAsync(Rule rule, CancellationToken ct, bool simulate = false)
    {
        var windowSeconds = Math.Clamp(Integer(rule.Json, "windowSeconds") ?? 300, 10, 86400);
        var minEvents = Math.Clamp(Integer(rule.Json, "threshold") ?? 1, 1, 100000);
        var sources = Array(rule.Json, "sources");
        if (sources.Count == 0) return [];
        var events = new List<EventRow>();
        await using (var connection = new NpgsqlConnection(_connectionString))
        {
            await connection.OpenAsync(ct);
            await using var command = new NpgsqlCommand("SELECT id,source,occurred_at,asset_key,category,severity,title,normalized_data::text FROM normalized_event WHERE occurred_at>=now()-(@window * interval '1 second') AND occurred_at<=now() AND source=ANY(@sources) ORDER BY occurred_at DESC,id", connection);
            command.Parameters.AddWithValue("window", windowSeconds); command.Parameters.AddWithValue("sources", sources.ToArray());
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) events.Add(new EventRow(reader.GetGuid(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6), JsonDocument.Parse(reader.GetString(7)).RootElement.Clone()));
        }

        var groups = new Dictionary<string, List<EventRow>>(StringComparer.Ordinal);
        switch (String(rule.Json, "templateKey") ?? rule.Key)
        {
            case "SURICATA_HIGH_ALERT":
                foreach (var e in events.Where(e => e.Source == "pfsense-suricata" && e.Category == "alert" && (e.Severity is "high" or "critical")))
                    AddGroup(groups, Group(e.Data, "srcIp", "destIp", "signatureId"), [e]);
                break;
            case "PFSENSE_BLOCK_BURST":
                foreach (var e in events.Where(e => e.Source == "pfsense-suricata" && String(e.Data, "action") == "block"))
                    AddGroup(groups, Group(e.Data, "srcIp", "destIp"), [e]);
                break;
            case "WAZUH_SURICATA_SAME_ASSET":
                foreach (var set in events.Where(e => IsSecuritySignal(e) && !string.IsNullOrWhiteSpace(e.AssetKey)).GroupBy(e => e.AssetKey!, StringComparer.OrdinalIgnoreCase))
                    if (set.Select(e => e.Source).Distinct().Contains("wazuh") && set.Select(e => e.Source).Distinct().Contains("pfsense-suricata")) AddGroup(groups, set.Key, set.ToList());
                break;
            case "WAZUH_INTEGRITY_AUTH_FAILURE":
                foreach (var set in events.Where(e => e.Source == "wazuh").GroupBy(e => String(e.Data, "agentId") ?? e.AssetKey ?? "unknown", StringComparer.OrdinalIgnoreCase))
                {
                    var hasIntegrity = set.Any(e => Array(e.Data, "ruleGroups").Any(g => g.Equals("syscheck", StringComparison.OrdinalIgnoreCase)));
                    var hasAuthFailure = set.Any(e => Boolean(e.Data, "authFailure") == true);
                    if (hasIntegrity && hasAuthFailure) AddGroup(groups, set.Key, set.ToList());
                }
                break;
            case "WAZUH_HIGH_SEVERITY":
                foreach (var e in events.Where(e => e.Source == "wazuh" && (e.Severity is "critical" or "high")))
                    AddGroup(groups, Group(e.Data, "agentId", "ruleId"), [e]);
                break;
            case "WAZUH_AUTH_FAILURE_BURST":
                foreach (var set in events.Where(e => e.Source == "wazuh" && Boolean(e.Data, "authFailure") == true)
                    .GroupBy(e => $"{String(e.Data, "agentId") ?? e.AssetKey ?? "unknown-agent"}|{String(e.Data, "srcIp") ?? "unknown-source"}|{String(e.Data, "user") ?? "unknown-user"}", StringComparer.OrdinalIgnoreCase))
                    AddGroup(groups, set.Key, set.ToList());
                break;
            case "WAZUH_FILE_INTEGRITY_CHANGE":
                foreach (var e in events.Where(e => e.Source == "wazuh" && Array(e.Data, "ruleGroups").Any(g => g.Contains("syscheck", StringComparison.OrdinalIgnoreCase))))
                    AddGroup(groups, String(e.Data, "agentId") ?? e.AssetKey ?? "unknown-agent", [e]);
                break;
            case "WAZUH_MALWARE_ROOTKIT":
                foreach (var e in events.Where(e => e.Source == "wazuh" &&
                    (Array(e.Data, "ruleGroups").Any(g => new[] { "malware", "virus", "trojan", "rootkit", "rootcheck" }.Any(k => g.Contains(k, StringComparison.OrdinalIgnoreCase))) ||
                     (String(e.Data, "description") ?? e.Title).Contains("malware", StringComparison.OrdinalIgnoreCase))))
                    AddGroup(groups, Group(e.Data, "agentId", "ruleId"), [e]);
                break;
            case "WAZUH_PRIVILEGE_ESCALATION":
                foreach (var e in events.Where(e => e.Source == "wazuh" &&
                    (Array(e.Data, "ruleGroups").Any(g => g.Contains("sudo", StringComparison.OrdinalIgnoreCase) || g.Contains("privilege", StringComparison.OrdinalIgnoreCase)) ||
                     (String(e.Data, "description") ?? e.Title).Contains("privilege escalation", StringComparison.OrdinalIgnoreCase))))
                    AddGroup(groups, Group(e.Data, "agentId", "ruleId"), [e]);
                break;
            case "CHECKMK_SECURITY_DOWNTIME":
                var securityLookback = Math.Clamp(Integer(Prop(rule.Json, "match"), "securityAlertWithinSeconds") ?? windowSeconds, 1, windowSeconds);
                foreach (var cmk in events.Where(e => e.Source == "checkmk" && e.Category == "availability" && (String(e.Data, "checkmkState") is "CRIT" or "DOWN" or "UNREACH")))
                {
                    var host = String(cmk.Data, "hostName") ?? cmk.AssetKey;
                    if (string.IsNullOrWhiteSpace(host)) continue;
                    // End this outage at the next observed noncritical state of
                    // the same host/service. Keep late-arriving security evidence
                    // from the actual outage, but exclude activity after recovery.
                    var recovery = events.Where(e => e.OccurredAt > cmk.OccurredAt && SameCheckmkSignal(cmk, e) &&
                            String(e.Data, "checkmkState") is "UP" or "OK" or "WARN")
                        .Select(e => (DateTimeOffset?)e.OccurredAt).Min();
                    var related = events.Where(e => IsSecuritySignal(e) &&
                        e.OccurredAt >= cmk.OccurredAt.AddSeconds(-securityLookback) &&
                        (recovery is null || e.OccurredAt < recovery.Value) &&
                        (MatchesHost(e, host) || (!string.IsNullOrWhiteSpace(cmk.AssetKey) && MatchesHost(e, cmk.AssetKey)))).ToList();
                    if (related.Count > 0) AddGroup(groups, Group(cmk.Data, "hostName", "serviceName"), related.Append(cmk).ToList());
                }
                break;
            case "CHECKMK_HOST_DOWN":
                foreach (var e in events.Where(e => e.Source == "checkmk" && e.Category == "availability" && String(e.Data, "serviceName") == "Host" &&
                    (String(e.Data, "checkmkState") is "DOWN" or "UNREACH")))
                    AddGroup(groups, String(e.Data, "hostName") ?? e.AssetKey ?? e.Id.ToString(), [e]);
                break;
            case "CHECKMK_SERVICE_CRITICAL":
                foreach (var e in events.Where(e => e.Source == "checkmk" && e.Category == "availability" && String(e.Data, "serviceName") != "Host" && String(e.Data, "checkmkState") == "CRIT"))
                    AddGroup(groups, Group(e.Data, "hostName", "serviceName"), [e]);
                break;
            case "CHECKMK_MULTI_SERVICE_DEGRADED":
                foreach (var set in events.Where(e => e.Source == "checkmk" && e.Category == "availability" && String(e.Data, "serviceName") != "Host" &&
                    (String(e.Data, "checkmkState") is "WARN" or "CRIT"))
                    .GroupBy(e => String(e.Data, "hostName") ?? e.AssetKey ?? "unknown-host", StringComparer.OrdinalIgnoreCase))
                    if (set.Select(e => String(e.Data, "serviceName")).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= minEvents)
                        AddGroup(groups, set.Key, set.ToList());
                break;
            case "VMWARE_VM_POWERED_OFF":
                foreach (var e in events.Where(e => e.Source == "vmware" && e.Category == "virtualization" &&
                    String(e.Data, "previousPowerState") == "POWERED_ON" && String(e.Data, "vmPowerState") == "POWERED_OFF"))
                    AddGroup(groups, String(e.Data, "vmId") ?? e.AssetKey ?? e.Id.ToString(), [e]);
                break;
        }

        var matches = new List<RuleMatch>();
        foreach (var group in groups.Where(g => g.Value.Select(e => e.Id).Distinct().Count() >= minEvents))
        {
            var unique = group.Value.DistinctBy(e => e.Id).ToList();
            matches.Add(new RuleMatch(group.Key, unique.Count, unique.Select(e => e.Id).Take(20).ToArray()));
            if (!simulate) await FireIncidentAsync(rule, group.Key, unique, ct);
        }
        return matches;
    }
    public record RuleMatch(string Group, int EventCount, Guid[] SampleEventIds);
    public Task<List<RuleMatch>> SimulateAsync(string key, JsonElement json, CancellationToken ct) => EvaluateRuleAsync(new Rule(Guid.Empty, key, "Simulación", "", json), ct, true);

    private async Task FireIncidentAsync(Rule rule, string grouping, List<EventRow> events, CancellationToken ct)
    {
        var groupKey = Hash(grouping);
        var dedupeSeconds = Math.Clamp(Integer(rule.Json, "deduplicateSeconds") ?? 900, 10, 604800);
        var incidentSpec = Prop(rule.Json, "incident");
        var severity = String(incidentSpec, "severity") ?? "medium";
        if (severity is not ("informational" or "low" or "medium" or "high" or "critical")) severity = "medium";
        var status = String(incidentSpec, "status") ?? "open";
        if (status is not ("open" or "investigating" or "contained")) status = "open";
        var title = String(incidentSpec, "title") ?? rule.Name;
        var assetKey = events.Select(e => e.AssetKey).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));

        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using (var gate = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@key,0))", connection, tx)) { gate.Parameters.AddWithValue("key", rule.Id + ":" + groupKey); await gate.ExecuteNonQueryAsync(ct); }
        var consumed = new HashSet<Guid>();
        await using (var q = new NpgsqlCommand("SELECT event_id FROM correlation_consumed WHERE rule_id=@rule AND group_key=@key", connection, tx))
        {
            q.Parameters.AddWithValue("rule", rule.Id); q.Parameters.AddWithValue("key", groupKey); await using var r = await q.ExecuteReaderAsync(ct); while (await r.ReadAsync(ct)) consumed.Add(r.GetGuid(0));
        }
        var fresh = events.Where(e => !consumed.Contains(e.Id)).ToList();
        if (fresh.Count == 0) return;
        Guid? incidentId = null;
        string? priorStatus = null;
        await using (var prior = new NpgsqlCommand("SELECT f.incident_id,i.status,f.last_fired_at FROM correlation_firing f JOIN incident i ON i.id=f.incident_id WHERE f.rule_id=@rule AND f.group_key=@key FOR UPDATE OF f", connection, tx))
        {
            prior.Parameters.AddWithValue("rule", rule.Id); prior.Parameters.AddWithValue("key", groupKey);
            await using var reader = await prior.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct)) { incidentId = reader.GetGuid(0); priorStatus = reader.GetString(1); }
        }
        var createNew = incidentId is null || priorStatus is "resolved" or "closed";
        if (!createNew)
        {
            await using var age = new NpgsqlCommand("SELECT now()-last_fired_at > (@seconds * interval '1 second') FROM correlation_firing WHERE rule_id=@rule AND group_key=@key", connection, tx);
            age.Parameters.AddWithValue("seconds", dedupeSeconds); age.Parameters.AddWithValue("rule", rule.Id); age.Parameters.AddWithValue("key", groupKey);
            createNew = Convert.ToBoolean(await age.ExecuteScalarAsync(ct));
        }
        if (createNew)
        {
            await using var create = new NpgsqlCommand("INSERT INTO incident(rule_id,asset_id,title,description,severity,status,first_seen,last_seen) VALUES(@rule,(SELECT id FROM asset WHERE asset_key=@asset LIMIT 1),@title,@description,@severity,@status,@first,@last) RETURNING id", connection, tx);
            create.Parameters.AddWithValue("rule", rule.Id); create.Parameters.AddWithValue("asset", (object?)assetKey ?? DBNull.Value);
            create.Parameters.AddWithValue("title", title); create.Parameters.AddWithValue("description", $"Correlación automática {rule.Key}; evidencia nueva: {fresh.Count} eventos.");
            create.Parameters.AddWithValue("first", fresh.Min(e => e.OccurredAt)); create.Parameters.AddWithValue("last", fresh.Max(e => e.OccurredAt));
            create.Parameters.AddWithValue("severity", severity); create.Parameters.AddWithValue("status", status);
            incidentId = (Guid?)await create.ExecuteScalarAsync(ct);
        }
        else
        {
            await using var update = new NpgsqlCommand("UPDATE incident SET last_seen=GREATEST(last_seen,@last),updated_at=now() WHERE id=@id", connection, tx);
            update.Parameters.AddWithValue("last", fresh.Max(e => e.OccurredAt));
            update.Parameters.AddWithValue("id", incidentId!.Value); await update.ExecuteNonQueryAsync(ct);
        }
        foreach (var evt in events)
        {
            await using var mark = new NpgsqlCommand("INSERT INTO correlation_consumed(rule_id,group_key,event_id) VALUES(@rule,@key,@event) ON CONFLICT DO NOTHING", connection, tx);
            mark.Parameters.AddWithValue("rule", rule.Id); mark.Parameters.AddWithValue("key", groupKey); mark.Parameters.AddWithValue("event", evt.Id); await mark.ExecuteNonQueryAsync(ct);
        }
        foreach (var evt in fresh)
        {
            await using var link = new NpgsqlCommand("INSERT INTO incident_event(incident_id,event_id,relation) VALUES(@incident,@event,'correlated') ON CONFLICT DO NOTHING", connection, tx);
            link.Parameters.AddWithValue("incident", incidentId!.Value); link.Parameters.AddWithValue("event", evt.Id); await link.ExecuteNonQueryAsync(ct);
        }
        await using (var firing = new NpgsqlCommand("INSERT INTO correlation_firing(rule_id,group_key,incident_id,last_fired_at) VALUES(@rule,@key,@incident,now()) ON CONFLICT(rule_id,group_key) DO UPDATE SET incident_id=EXCLUDED.incident_id,last_fired_at=now()", connection, tx))
        {
            firing.Parameters.AddWithValue("rule", rule.Id); firing.Parameters.AddWithValue("key", groupKey); firing.Parameters.AddWithValue("incident", incidentId!.Value); await firing.ExecuteNonQueryAsync(ct);
        }
        await using (var statusUpdate = new NpgsqlCommand("UPDATE normalized_event SET processing_status='correlated' WHERE id=ANY(@ids)", connection, tx)) { statusUpdate.Parameters.AddWithValue("ids", fresh.Select(e => e.Id).ToArray()); await statusUpdate.ExecuteNonQueryAsync(ct); }
        if (createNew)
        {
            await using var audit = new NpgsqlCommand("INSERT INTO audit_log(actor,action,entity_type,entity_id,details) VALUES('aegissoc-correlation','rule.fire','incident',@id,CAST(@details AS jsonb))", connection, tx);
            audit.Parameters.AddWithValue("id", incidentId!.Value.ToString()); audit.Parameters.AddWithValue("details", JsonSerializer.Serialize(new { rule = rule.Key, evidenceCount = events.Count })); await audit.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    private async Task<(long Offset, string? Identity)> GetOffsetAsync(Guid id, CancellationToken ct)
    {
        await using var c = new NpgsqlConnection(_connectionString); await c.OpenAsync(ct);
        await using var q = new NpgsqlCommand("SELECT byte_offset,file_identity FROM integration_checkpoint WHERE integration_id=@id", c); q.Parameters.AddWithValue("id", id);
        await using var reader = await q.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return (0, null);
        return (reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }

    private async Task SaveOffsetAsync(Guid id, long offset, string fileIdentity, CancellationToken ct)
    {
        await using var c = new NpgsqlConnection(_connectionString); await c.OpenAsync(ct);
        await using var q = new NpgsqlCommand("INSERT INTO integration_checkpoint(integration_id,byte_offset,file_identity) VALUES(@id,@offset,@identity) ON CONFLICT(integration_id) DO UPDATE SET byte_offset=EXCLUDED.byte_offset,file_identity=EXCLUDED.file_identity,updated_at=now()", c);
        q.Parameters.AddWithValue("id", id); q.Parameters.AddWithValue("offset", offset); q.Parameters.AddWithValue("identity", fileIdentity); await q.ExecuteNonQueryAsync(ct);
    }

    private async Task<string?> GetItemStateAsync(Guid id, string key, CancellationToken ct)
    {
        await using var c = new NpgsqlConnection(_connectionString); await c.OpenAsync(ct);
        await using var q = new NpgsqlCommand("SELECT state_value FROM integration_item_state WHERE integration_id=@id AND item_key=@key", c);
        q.Parameters.AddWithValue("id", id); q.Parameters.AddWithValue("key", key); return (string?)await q.ExecuteScalarAsync(ct);
    }

    private async Task SaveItemStateAsync(Guid id, string key, string value, CancellationToken ct)
    {
        await using var c = new NpgsqlConnection(_connectionString); await c.OpenAsync(ct);
        await using var q = new NpgsqlCommand("INSERT INTO integration_item_state(integration_id,item_key,state_value) VALUES(@id,@key,@value) ON CONFLICT(integration_id,item_key) DO UPDATE SET state_value=EXCLUDED.state_value,updated_at=now()", c);
        q.Parameters.AddWithValue("id", id); q.Parameters.AddWithValue("key", key); q.Parameters.AddWithValue("value", value); await q.ExecuteNonQueryAsync(ct);
    }

    private async Task SetHealthAsync(Guid id, string health, string? error, CancellationToken ct, int? inventoryCount = null)
    {
        await using var c = new NpgsqlConnection(_connectionString); await c.OpenAsync(ct);
        await using var q = new NpgsqlCommand("UPDATE integration_config SET health=@health,last_error=@error,last_sync=now(),last_inventory_count=COALESCE(@count,last_inventory_count),updated_at=now() WHERE id=@id", c);
        q.Parameters.AddWithValue("id", id); q.Parameters.AddWithValue("health", health); q.Parameters.AddWithValue("error", (object?)error ?? DBNull.Value); q.Parameters.AddWithValue("count", (object?)inventoryCount ?? DBNull.Value); await q.ExecuteNonQueryAsync(ct);
    }

    private HttpClient NewHttpClient(JsonElement config)
    {
        var handler = new HttpClientHandler();
        if (Boolean(config, "verifyTls") == false) handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
    }

    private static (string User, string Password) ReadSecret(string? secretRef)
    {
        if (string.IsNullOrWhiteSpace(secretRef) || !secretRef.StartsWith("file:", StringComparison.Ordinal)) throw new InvalidOperationException("Secret reference must use file:/home/aegissoc/secrets/<name>");
        var path = Path.GetFullPath(secretRef[5..]);
        if (!path.StartsWith("/home/aegissoc/secrets/", StringComparison.Ordinal) || !File.Exists(path)) throw new FileNotFoundException("Integration credential file is missing or outside the secret directory", path);
        var lines = File.ReadAllLines(path);
        if (lines.Length < 2 || string.IsNullOrWhiteSpace(lines[0]) || string.IsNullOrWhiteSpace(lines[1])) throw new InvalidOperationException("Credential file must have username on line 1 and secret on line 2");
        return (lines[0].Trim(), lines[1].Trim());
    }

    private static string RequireHttpEndpoint(string? value, bool requireLoopback = false, bool requireLocalLab = false, bool requireHttps = false)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
            (requireLoopback && !uri.IsLoopback) || (requireLocalLab && !IsLocalLabHost(uri)) || (requireHttps && uri.Scheme != "https"))
            throw new InvalidOperationException("Endpoint must be an absolute HTTP(S) URL without embedded credentials");
        return uri.ToString().TrimEnd('/');
    }

    private static bool IsLocalLabHost(Uri uri) => uri.IsLoopback ||
        string.Equals(uri.Host, "192.168.254.5", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(uri.Host, "aegissoc.test", StringComparison.OrdinalIgnoreCase);

    private static async Task<List<JsonElement>> GetCollectionAsync(HttpClient client, string url, CancellationToken ct)
    {
        using var response = await client.GetAsync(url, ct); response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var value = Prop(doc.RootElement, "value");
        return value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(x => x.Clone()).ToList() : [];
    }

    private static void AddGroup(Dictionary<string, List<EventRow>> groups, string key, List<EventRow> events)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        if (!groups.TryGetValue(key, out var list)) groups[key] = list = [];
        list.AddRange(events);
    }

    private static bool MatchesHost(EventRow evt, string host)
    {
        var candidates = new[]
        {
            evt.AssetKey,
            String(evt.Data, "agentName"), String(evt.Data, "agentIp"),
            String(evt.Data, "srcIp"), String(evt.Data, "destIp")
        };
        return !string.IsNullOrWhiteSpace(host) && candidates.Any(value =>
            !string.IsNullOrWhiteSpace(value) && string.Equals(value, host, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSecuritySignal(EventRow evt) =>
        evt.Source == "wazuh" && (evt.Category == "alert" || evt.Category == "endpoint" &&
            (Boolean(evt.Data, "authFailure") == true || evt.Severity is "high" or "critical" ||
             Array(evt.Data, "ruleGroups").Any(g => g.Contains("syscheck", StringComparison.OrdinalIgnoreCase) ||
                 g.Contains("rootcheck", StringComparison.OrdinalIgnoreCase) ||
                 g.Contains("malware", StringComparison.OrdinalIgnoreCase) ||
                 g.Contains("vulnerability", StringComparison.OrdinalIgnoreCase)))) ||
        evt.Source == "pfsense-suricata" && evt.Category == "alert";

    private static bool SameCheckmkSignal(EventRow outage, EventRow candidate) =>
        candidate.Source == "checkmk" && candidate.Category == "availability" &&
        string.Equals(String(outage.Data, "serviceName"), String(candidate.Data, "serviceName"), StringComparison.OrdinalIgnoreCase) &&
        (!string.IsNullOrWhiteSpace(outage.AssetKey) && !string.IsNullOrWhiteSpace(candidate.AssetKey)
            ? string.Equals(outage.AssetKey, candidate.AssetKey, StringComparison.OrdinalIgnoreCase)
            : string.Equals(String(outage.Data, "hostName"), String(candidate.Data, "hostName"), StringComparison.OrdinalIgnoreCase));

    private static string Group(JsonElement data, params string[] keys) => string.Join("|", keys.Select(k => String(data, k) ?? (k == "destIp" ? String(data, "dstIp") : null) ?? "-"));
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    private static DateTimeOffset ParseTime(string? value) => DateTimeOffset.TryParse(value, out var result) ? result : DateTimeOffset.UtcNow;
    private static JsonElement Prop(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;
    private static string? String(JsonElement element, string name) { var value = Prop(element, name); return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False ? value.ToString() : null; }
    private static int? Integer(JsonElement element, string name) { var value = Prop(element, name); return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : int.TryParse(value.ToString(), out number) ? number : null; }
    private static bool? Boolean(JsonElement element, string name) { var value = Prop(element, name); return value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null; }
    private static List<string> Array(JsonElement element, string name) { var value = Prop(element, name); return value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList() : []; }
    private static bool IsPrivateIp(string? value) { if (!IPAddress.TryParse(value, out var ip)) return false; var b = ip.GetAddressBytes(); return ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && (b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and <= 31); }

    private sealed record Integration(Guid Id, string Name, string Type, string? Endpoint, JsonElement Config, string? SecretRef);
    private sealed record Rule(Guid Id, string Key, string Name, string Description, JsonElement Json);
    private sealed record EventRow(Guid Id, string Source, DateTimeOffset OccurredAt, string? AssetKey, string Category, string Severity, string Title, JsonElement Data);
}
