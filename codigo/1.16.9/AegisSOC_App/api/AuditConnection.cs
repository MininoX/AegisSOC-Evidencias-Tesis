using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text.Json;
using Npgsql;

// Request-local metadata; background jobs have no connection to report.
public static class AuditConnection
{
    public sealed record Addresses(string? Local, string? External, string? Source);
    public static readonly AsyncLocal<Addresses?> Current = new();

    public static Addresses Capture(HttpContext ctx)
    {
        var remote = Normalize(ctx.Connection.RemoteIpAddress);
        var reported = ctx.Request.Headers["X-Client-Public-IP"].ToString();
        var external = remote is not null && IsPublic(remote) ? remote : null;
        var source = external is null ? null : "connection";
        if (external is null && reported.Length <= 45 && IPAddress.TryParse(reported, out var candidate) && IsPublic(Normalize(candidate)!))
        {
            external = Normalize(candidate);
            source = "client";
        }
        return new(remote is not null && !IsPublic(remote) ? remote.ToString() : null, external?.ToString(), source);
    }

    private static IPAddress? Normalize(IPAddress? ip) => ip?.IsIPv4MappedToIPv6 == true ? ip.MapToIPv4() : ip;
    private static bool IsPublic(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return false;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
            return !(b[0] is 0 or 10 or 127 || b[0] >= 224 || b[0] == 169 && b[1] == 254 ||
                b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 ||
                b[0] == 100 && b[1] is >= 64 and <= 127 || b[0] == 198 && b[1] is 18 or 19 ||
                b[0] == 192 && b[1] == 0 && b[2] is 0 or 2 || b[0] == 198 && b[1] == 51 && b[2] == 100 ||
                b[0] == 203 && b[1] == 0 && b[2] == 113);
        return !ip.IsIPv6LinkLocal && !ip.IsIPv6SiteLocal && !ip.IsIPv6Multicast &&
            (b[0] & 0xe0) == 0x20 && !(b[0] == 0x20 && b[1] == 1 && b[2] == 0x0d && b[3] == 0xb8);
    }

    public static async Task WriteAsync(NpgsqlConnection c, string actor, string action, string entity, string? id,
        object details, ClaimsPrincipal? user = null, NpgsqlTransaction? tx = null)
    {
        var addresses = Current.Value;
        await using var q = new NpgsqlCommand("""
            INSERT INTO audit_log(actor,actor_user_id,site_id,action,entity_type,entity_id,details,local_ip,external_ip,external_ip_source)
            VALUES(@actor,COALESCE(@actorId::uuid,(SELECT id FROM app_user WHERE username=@actor)),@site::uuid,
                @action,@entity,@id,CAST(@details AS jsonb),@local::inet,@external::inet,@source)
            """, c, tx);
        // Scoped roles cannot read app_user. Supply the known actor instead of the lookup in that case.
        if (user is not null)
            q.CommandText = q.CommandText.Replace("COALESCE(@actorId::uuid,(SELECT id FROM app_user WHERE username=@actor))", "@actorId::uuid");
        q.Parameters.AddWithValue("actor", string.IsNullOrWhiteSpace(actor) ? "unknown" : actor);
        q.Parameters.AddWithValue("actorId", (object?)(user?.FindFirstValue(ClaimTypes.NameIdentifier)) ?? DBNull.Value);
        q.Parameters.AddWithValue("site", (object?)RequestScope.SiteId(user ?? new ClaimsPrincipal())?.ToString() ?? DBNull.Value);
        q.Parameters.AddWithValue("action", action); q.Parameters.AddWithValue("entity", entity);
        q.Parameters.AddWithValue("id", (object?)id ?? DBNull.Value);
        q.Parameters.AddWithValue("details", JsonSerializer.Serialize(details));
        q.Parameters.AddWithValue("local", (object?)addresses?.Local ?? DBNull.Value);
        q.Parameters.AddWithValue("external", (object?)addresses?.External ?? DBNull.Value);
        q.Parameters.AddWithValue("source", (object?)addresses?.Source ?? DBNull.Value);
        await q.ExecuteNonQueryAsync();
    }
}
