using System.Security.Claims;
using System.Text.Json;
using Npgsql;

public static class SessionPolicy
{
    public const int MaxSeconds = 31536000;
    public static async Task<int> ReadAsync(NpgsqlConnection c)
    {
        await using var q = new NpgsqlCommand("SELECT value::text FROM app_setting WHERE key='SESSION_TIMEOUT_SECONDS'", c);
        return int.TryParse(Convert.ToString(await q.ExecuteScalarAsync()), out var seconds) && seconds is >= 0 and <= MaxSeconds ? seconds : 1800;
    }
    public static DateTimeOffset? ExpiresAt(int seconds) => seconds == 0 ? null : DateTimeOffset.UtcNow.AddSeconds(seconds);
    public static async Task<Guid> CreateAsync(NpgsqlConnection c, Guid userId)
    {
        var id = Guid.NewGuid();
        await using var q = new NpgsqlCommand("DELETE FROM app_session WHERE expires_at<=now(); INSERT INTO app_session(id,user_id,expires_at) VALUES(@id,@uid,CASE WHEN @s=0 THEN NULL ELSE now()+make_interval(secs=>@s) END)", c);
        q.Parameters.AddWithValue("id", id); q.Parameters.AddWithValue("uid", userId); q.Parameters.AddWithValue("s", await ReadAsync(c));
        await q.ExecuteNonQueryAsync(); return id;
    }
    public static async Task<bool> ValidateAsync(NpgsqlConnection c, Guid sessionId, Guid userId, string? role, int version)
    {
        // Expiration is checked in PostgreSQL before recording activity, including with polling.
        await using var q = new NpgsqlCommand("""
            UPDATE app_session s SET last_seen_at=now(),
                expires_at=CASE WHEN p.seconds=0 THEN NULL ELSE now()+make_interval(secs=>p.seconds) END
            FROM app_user u, (SELECT value::integer AS seconds FROM app_setting WHERE key='SESSION_TIMEOUT_SECONDS') p
            WHERE s.id=@sid AND s.user_id=@uid AND u.id=s.user_id AND u.enabled
                AND u.role=@role AND u.session_version=@version
                AND (s.expires_at IS NULL OR s.expires_at>now())
            RETURNING s.id
            """, c);
        q.Parameters.AddWithValue("sid", sessionId); q.Parameters.AddWithValue("uid", userId);
        q.Parameters.AddWithValue("role", role ?? ""); q.Parameters.AddWithValue("version", version);
        return await q.ExecuteScalarAsync() is Guid;
    }
    public static async Task SaveAsync(NpgsqlConnection c, int seconds, ClaimsPrincipal user)
    {
        await using var tx = await c.BeginTransactionAsync();
        await using var q = new NpgsqlCommand("""
            UPDATE app_setting SET value=CAST(@value AS jsonb),updated_by=@uid,updated_at=now() WHERE key='SESSION_TIMEOUT_SECONDS';
            DELETE FROM app_session WHERE expires_at<=now();
            UPDATE app_session SET expires_at=CASE WHEN @s=0 THEN NULL ELSE last_seen_at+make_interval(secs=>@s) END;
            """, c, tx);
        q.Parameters.AddWithValue("value", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        q.Parameters.AddWithValue("uid", Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!));
        q.Parameters.AddWithValue("s", seconds);
        await q.ExecuteNonQueryAsync();
        await AuditConnection.WriteAsync(c, user.Identity!.Name!, "settings.update", "setting", "SESSION_TIMEOUT_SECONDS", new { timeoutSeconds = seconds }, user, tx);
        await tx.CommitAsync();
    }
    public static async Task<List<object>> SettingsAsync(string db)
    {
        await using var c = new NpgsqlConnection(db); await c.OpenAsync();
        var rows = ConsoleEndpoints.EffectiveSettings();
        rows.Insert(0, new { id="SESSION_TIMEOUT_SECONDS", key="Expiración de sesión", value=(await ReadAsync(c)).ToString(), description="Segundos de inactividad. 0 significa sin expiración. Editable desde esta pantalla.", readOnly=false });
        return rows;
    }
}
