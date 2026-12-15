using System.Security.Claims;
using System.Text.Json;
using Npgsql;

public static class RequestScope
{
    private const string SiteClaim = "aegissocSite";
    public const string SiteRequired = "EXISTS (SELECT FROM site)";

    public static Guid? SiteId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(SiteClaim), out var id) ? id : null;

    public static void SetSite(ClaimsPrincipal user, Guid? site)
    {
        var identity = (ClaimsIdentity)user.Identity!;
        var previous = identity.FindFirst(SiteClaim);
        if (previous is not null) identity.RemoveClaim(previous);
        if (site.HasValue) identity.AddClaim(new Claim(SiteClaim, site.Value.ToString()));
    }

    public static async Task<NpgsqlConnection> OpenAsync(string db, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var connection = new NpgsqlConnection(db);
        try
        {
            await connection.OpenAsync(ct);
            if (SiteId(user) is Guid site)
            {
                await using var cmd = new NpgsqlCommand("""
                    SET ROLE aegissoc_site;
                    SELECT set_config('aegissoc.site_id',@site,false), set_config('aegissoc.actor_id',@actor,false)
                    """, connection);
                cmd.Parameters.AddWithValue("site", site.ToString());
                cmd.Parameters.AddWithValue("actor", user.FindFirstValue(ClaimTypes.NameIdentifier)!);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public static Guid? ReadSiteId(JsonDocument body)
    {
        if (!body.RootElement.TryGetProperty("siteId", out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String || !Guid.TryParse(value.GetString(), out var id))
            throw new ArgumentException("Selecciona una sede válida.");
        return id;
    }

    public static async Task ValidateSiteAsync(NpgsqlConnection c, Guid? site, bool required)
    {
        if (site.HasValue)
        {
            if (await ConsoleEndpoints.ScalarAsync(c, "SELECT count(*) FROM site WHERE id=@id AND organization_id IS NOT NULL", [("id", site.Value)]) == 0)
                throw new ArgumentException("Selecciona una sede asociada a una organización.");
        }
        else if (required && await ConsoleEndpoints.ScalarAsync(c, "SELECT count(*) FROM site", []) > 0)
            throw new ArgumentException("Asigna una sede a la cuenta.");
    }
}
