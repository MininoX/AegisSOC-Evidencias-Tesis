using System.Security.Claims;
using System.Text.Json;
using Npgsql;

public static class SocOperations
{
    private static readonly HashSet<string> Severities =
        ["informational", "low", "medium", "high", "critical", "unknown"];

    public static void MapEndpoints(WebApplication app, string db)
    {
        app.MapPut("/api/v1/events/{id:guid}/triage", async Task<IResult> (Guid id, JsonDocument body, ClaimsPrincipal user) =>
        {
            var input = body.RootElement;
            var acknowledge = input.TryGetProperty("acknowledge", out var ack);
            if (acknowledge && ack.ValueKind != JsonValueKind.True)
                return Results.BadRequest(new { error = "El reconocimiento debe ser afirmativo." });

            string? severity = null;
            if (input.TryGetProperty("severity", out var value))
            {
                severity = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                if (severity is null || !Severities.Contains(severity))
                    return Results.BadRequest(new { error = "Selecciona una severidad válida." });
            }
            if (!acknowledge && severity is null)
                return Results.BadRequest(new { error = "Reconoce o clasifica la alerta." });

            await using var c = await RequestScope.OpenAsync(db, user);
            await using var tx = await c.BeginTransactionAsync();
            var rows = await ConsoleEndpoints.QueryAsync(c, """
                UPDATE normalized_event
                SET acknowledged_at=CASE WHEN @ack THEN COALESCE(acknowledged_at,now()) ELSE acknowledged_at END,
                    analyst_severity=COALESCE(@severity,analyst_severity)
                WHERE id=@id
                RETURNING id,acknowledged_at AS "acknowledgedAt",analyst_severity AS "analystSeverity"
                """, [("id", id), ("ack", acknowledge), ("severity", severity)]);
            if (rows.Count == 0) return Results.NotFound();
            await ConsoleEndpoints.AuditAsync(c, user, "event.triage", "event", id.ToString(), new { acknowledge, severity });
            await tx.CommitAsync();
            return Results.Ok(rows[0]);
        }).RequireAuthorization("operator");

        app.MapPost("/api/v1/incidents/{id:guid}/evidence", async Task<IResult> (Guid id, JsonDocument body, ClaimsPrincipal user) =>
        {
            var eventIds = EventIds(body);
            if (eventIds.Length == 0) return Results.BadRequest(new { error = "Selecciona al menos un evento." });
            await using var c = await RequestScope.OpenAsync(db, user);
            await using var tx = await c.BeginTransactionAsync();
            var denied = await CheckRoutineIncidentAsync(c, id, user, allowCritical: true);
            if (denied is not null) return denied;
            var linked = await LinkEvidenceAsync(c, id, eventIds);
            if (linked.Length > 0)
                await ConsoleEndpoints.AuditAsync(c, user, "incident.evidence.add", "incident", id.ToString(), new { eventIds = linked });
            await tx.CommitAsync();
            return Results.Ok(new { added = linked.Length });
        }).RequireAuthorization("operator");
    }

    public static Guid[] EventIds(JsonDocument body)
    {
        if (!body.RootElement.TryGetProperty("eventIds", out var ids)) return [];
        if (ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() > 200)
            throw new ArgumentException("eventIds debe ser un arreglo de hasta 200 UUID.");
        var result = new HashSet<Guid>();
        foreach (var item in ids.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || !Guid.TryParse(item.GetString(), out var id))
                throw new ArgumentException("eventIds contiene un UUID no válido.");
            result.Add(id);
        }
        return [.. result];
    }

    public static async Task<Guid[]> LinkEvidenceAsync(NpgsqlConnection c, Guid incidentId, Guid[] eventIds)
    {
        if (eventIds.Length == 0) return [];
        var events = await ConsoleEndpoints.QueryAsync(c, "SELECT id FROM normalized_event WHERE id=ANY(@ids) ORDER BY id FOR KEY SHARE", [("ids", eventIds)]);
        if (events.Count != eventIds.Length)
            throw new ArgumentException("Uno o más eventos no existen.");
        var linked = await ConsoleEndpoints.QueryAsync(c, """
            INSERT INTO incident_event(incident_id,event_id)
            SELECT @incident,id FROM normalized_event WHERE id=ANY(@ids)
            ON CONFLICT DO NOTHING RETURNING event_id
            """, [("incident", incidentId), ("ids", eventIds)]);
        if (linked.Count > 0)
            await ConsoleEndpoints.QueryAsync(c, """
                UPDATE incident SET last_seen=GREATEST(last_seen,(SELECT max(occurred_at) FROM normalized_event WHERE id=ANY(@ids))),
                    updated_at=now() WHERE id=@incident
                """, [("incident", incidentId), ("ids", eventIds)]);
        return linked.Select(row => (Guid)row["event_id"]!).ToArray();
    }

    public static async Task<IResult?> CheckRoutineIncidentAsync(NpgsqlConnection c, Guid id, ClaimsPrincipal user, bool allowCritical = false)
    {
        var rows = await ConsoleEndpoints.QueryAsync(c, "SELECT severity FROM incident WHERE id=@id FOR UPDATE", [("id", id)]);
        if (rows.Count == 0) return Results.NotFound();
        if (!allowCritical && Equals(rows[0]["severity"], "critical") && !user.IsInRole("admin")) return Results.Forbid();
        return null;
    }
}
