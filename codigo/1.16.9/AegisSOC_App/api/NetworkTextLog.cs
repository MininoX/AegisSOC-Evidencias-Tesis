using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// pfSense forwards Suricata's fast alerts and filterlog, not only EVE JSON.
public static class NetworkTextLog
{
    public sealed record Event(string Reference, DateTimeOffset OccurredAt, string Category, string Severity,
        string Title, string? AssetIp, object Normalized);
    private static readonly Regex Alert = new(@"\bsuricata(?:\[\d+\])?:\s*(?:\[\*\*\]\s*)?\[(?<gid>\d+):(?<sid>\d+):(?<rev>\d+)\]\s*(?<signature>.*?)\s*(?:\[\*\*\]\s*)?\[Classification:\s*(?<classification>.*?)\]\s*\[Priority:\s*(?<priority>\d+)\]\s*\{(?<protocol>[^}]+)\}\s*(?<src>\S+)\s*->\s*(?<dst>\S+)", RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    private static readonly Regex Filter = new(@"\bfilterlog(?:\[\d+\])?:\s*(?<csv>.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    public static string? EvePayload(string line)
    {
        var start = Regex.Match(line, @"\{\s*""");
        var end = line.LastIndexOf('}');
        return start.Success && end > start.Index ? line[start.Index..(end + 1)] : null;
    }
    public static Event? Parse(string line, string timezone, DateTimeOffset? now = null)
    {
        var match = Alert.Match(line);
        if (match.Success)
        {
            var (src, srcPort) = Endpoint(match.Groups["src"].Value, match.Groups["protocol"].Value);
            var (dst, dstPort) = Endpoint(match.Groups["dst"].Value, match.Groups["protocol"].Value);
            if (src is null || dst is null) return null;
            var priority = int.Parse(match.Groups["priority"].Value, CultureInfo.InvariantCulture);
            var signature = match.Groups["signature"].Value.Trim();
            return new("suricata-fast:" + Hash(line), Time(line, timezone, now), "alert", priority switch { 1 => "critical", 2 => "high", 3 => "medium", _ => "low" }, signature,
                Private(dst) ? dst : Private(src) ? src : null,
                new { eventType = "alert", format = "suricata-fast", signature, signatureId = match.Groups["sid"].Value, generatorId = match.Groups["gid"].Value, revision = match.Groups["rev"].Value, classification = match.Groups["classification"].Value, priority, protocol = match.Groups["protocol"].Value, srcIp = src, srcPort, dstIp = dst, dstPort });
        }
        match = Filter.Match(line);
        if (!match.Success) return null;
        var fields = match.Groups["csv"].Value.Split(',');
        if (fields.Length < 9 || fields[6] is not ("block" or "pass")) return null;
        var ipv6 = fields[8] == "6";
        if (!ipv6 && fields[8] != "4") return null;
        var srcIndex = ipv6 ? 15 : 18;
        var protocolIndex = ipv6 ? 12 : 16;
        if (fields.Length <= srcIndex + 1 || !IPAddress.TryParse(fields[srcIndex], out _) || !IPAddress.TryParse(fields[srcIndex + 1], out _)) return null;
        var source = fields[srcIndex]; var destination = fields[srcIndex + 1]; var action = fields[6];
        var hasPorts = new[] { "tcp", "udp", "sctp" }.Contains(fields[protocolIndex], StringComparer.OrdinalIgnoreCase);
        string? Port(int index) => hasPorts && fields.Length > index ? fields[index] : null;
        return new("pfsense-filterlog:" + Hash(line), Time(line, timezone, now), "firewall", action == "block" ? "low" : "informational",
            $"pfSense {action}: {source} → {destination}", Private(source) ? source : Private(destination) ? destination : null,
            new { eventType = "firewall", action, direction = fields[7], interfaceName = fields[4], reason = fields[5], protocol = fields[protocolIndex], srcIp = source, dstIp = destination, srcPort = Port(srcIndex + 2), dstPort = Port(srcIndex + 3) });
    }
    private static (string? Ip, int? Port) Endpoint(string value, string protocol)
    {
        // fast.log writes IPv6 endpoints as address:port (or [address]:port).
        if (IPAddress.TryParse(value, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) return (value, null);
        if (!new[] { "TCP", "UDP", "SCTP" }.Contains(protocol, StringComparer.OrdinalIgnoreCase))
            return IPAddress.TryParse(value.Trim('[', ']'), out _) ? (value.Trim('[', ']'), null) : (null, null);
        var colon = value.LastIndexOf(':');
        if (colon > 0 && int.TryParse(value[(colon + 1)..], out var port) && port is >= 0 and <= 65535)
        {
            var address = value[..colon].Trim('[', ']');
            if (IPAddress.TryParse(address, out _)) return (address, port);
        }
        return IPAddress.TryParse(value, out _) ? (value, null) : (null, null);
    }
    public static DateTimeOffset Time(string line, string timezone, DateTimeOffset? reference = null)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timezone);
        var now = TimeZoneInfo.ConvertTime(reference ?? DateTimeOffset.UtcNow, zone);
        var prefix = Regex.Match(line, @"^(?<date>[A-Z][a-z]{2}\s+\d{1,2}\s+\d{2}:\d{2}:\d{2})\s").Groups["date"].Value;
        prefix = Regex.Replace(prefix, @"\s+", " ");
        if (!DateTime.TryParseExact($"{now.Year} {prefix}", "yyyy MMM d HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            throw new FormatException("El registro de red no contiene una fecha syslog válida.");
        if (local > now.DateTime.AddDays(1)) local = local.AddYears(-1);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }
    private static bool Private(string? value)
    {
        if (!IPAddress.TryParse(value, out var ip)) return false;
        var bytes = ip.GetAddressBytes();
        return bytes.Length == 4 ? bytes[0] == 10 || bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31 || bytes[0] == 192 && bytes[1] == 168 : (bytes[0] & 0xfe) == 0xfc;
    }
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
