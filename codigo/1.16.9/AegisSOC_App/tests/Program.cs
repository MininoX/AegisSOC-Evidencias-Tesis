using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
if (args.Contains("--correlation"))
{
    await CorrelationChecks.RunAsync(); return;
}
if (args.Contains("--network-log"))
{
    var counts = new Dictionary<string, int>(); string? line;
    while ((line = Console.ReadLine()) != null)
    {
        try { var e = NetworkTextLog.Parse(line, "America/Santiago"); if (e != null) counts[e.Category] = counts.GetValueOrDefault(e.Category) + 1; }
        catch (Exception ex) when (ex is FormatException or JsonException) { counts["errors"] = counts.GetValueOrDefault("errors") + 1; }
    }
    Console.WriteLine(JsonSerializer.Serialize(counts)); return;
}
if (args.Contains("--pdf-samples")) { PdfSamples.Run(); return; }
var assertions = 0;
void Check(bool value, string message) { assertions++; if (!value) throw new Exception(message); }
// The public IP reported by a NAT client is metadata, never a replacement for the observed origin.
var connectionContext = new DefaultHttpContext();
connectionContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("::ffff:192.168.1.24");
connectionContext.Request.Headers["X-Client-Public-IP"] = "8.8.8.8";
var addresses = AuditConnection.Capture(connectionContext);
Check(addresses == new AuditConnection.Addresses("192.168.1.24", "8.8.8.8", "client"), "NAT public IP retains client-reported provenance");
connectionContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("8.8.4.4");
connectionContext.Request.Headers["X-Forwarded-For"] = "1.1.1.1";
Check(AuditConnection.Capture(connectionContext) == new AuditConnection.Addresses(null, "8.8.4.4", "connection"), "Client headers cannot override an observed public origin");
connectionContext.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
foreach (var invalidIp in new[] { "127.0.0.1", "10.1.2.3", "100.64.0.1", "192.0.2.1", "198.51.100.2", "203.0.113.2", "224.0.0.1", "fd00::1", "fe80::1", "2001:db8::1", "::", "bad value", "8.8.8.8, 1.1.1.1" })
{
    connectionContext.Request.Headers["X-Client-Public-IP"] = invalidIp;
    Check(AuditConnection.Capture(connectionContext).External is null, "Invalid or nonpublic NAT report rejected: " + invalidIp);
}
var reference = DateTimeOffset.Parse("2026-11-03T17:00:00Z");
var fastLine = "Oct 30 22:26:45 192.168.254.1 suricata[48722]: [1:2210044:2] SURICATA STREAM Packet with invalid timestamp [Classification: Generic Protocol Command Decode] [Priority: 3] {TCP} 192.168.250.254:47091 -> 172.64.155.209:443";
var network = NetworkTextLog.Parse(fastLine, "America/Santiago", reference)!;
Check(network.Category == "alert" && network.Severity == "medium" && network.AssetIp == "192.168.250.254", "Real pfSense Suricata fast alert recognized");
Check(network.OccurredAt == DateTimeOffset.Parse("2026-10-31T01:26:45Z"), "Historical syslog timestamp uses source timezone");
var data = JsonSerializer.SerializeToElement(network.Normalized);
Check(data.GetProperty("dstPort").GetInt32() == 443 && data.GetProperty("signatureId").GetString() == "2210044", "Suricata endpoints and signature extracted");
Check(NetworkTextLog.Parse(fastLine, "America/Santiago", reference)!.Reference == network.Reference, "Replay has a stable deduplication reference");
Check(NetworkTextLog.Parse("Nov  3 13:24:00 host /usr/sbin/cron[1]: suricata_check_cron_misc.inc", "America/Santiago", reference) == null, "Suricata maintenance commands are not security alerts");
Check(NetworkTextLog.Parse("{\"event_type\":\"alert\"}", "America/Santiago", reference) == null, "EVE JSON remains separate from fast alerts");
Check(NetworkTextLog.EvePayload(fastLine) == null, "Protocol braces are never interpreted as JSON");
Check(NetworkTextLog.EvePayload("Nov 3 host suricata[1]: { \t\"event_type\":\"alert\"}") == "{ \t\"event_type\":\"alert\"}", "EVE JSON with a syslog prefix and whitespace supported");
var firewall = NetworkTextLog.Parse("Nov  3 13:23:37 host filterlog[62622]: 1,6,,1000000103,vmx0,match,block,in,4,0x0,,64,14151,0,DF,17,udp,233,192.168.100.109,255.255.255.255,54522,10001,213", "America/Santiago", reference)!;
Check(firewall.Category == "firewall" && firewall.AssetIp == "192.168.100.109" && firewall.OccurredAt == DateTimeOffset.Parse("2026-11-03T16:23:37Z"), "filterlog PID and original event date supported");
Check(NetworkTextLog.Time("Dec 31 23:59:59 host", "America/Santiago", DateTimeOffset.Parse("2027-01-02T12:00:00Z")).Year == 2027, "Yearless syslog handles December/January rollover in UTC");
var ipv6 = NetworkTextLog.Parse(fastLine.Replace("192.168.250.254:47091", "[fd00::1]:47091").Replace("172.64.155.209:443", "[2001:db8::2]:443"), "America/Santiago", reference)!;
Check(ipv6.AssetIp == "fd00::1", "IPv6 network endpoints supported");
foreach (var text in new[] { "=1+2", "+SUM(A1)", "-1+2", "@SUM(1)", "\t=1+2", "\r=1+2", "  =1+2", "＝1+2" }) Check(ConsoleEndpoints.CsvCell(text).StartsWith("\"\t"), "Unprotected formula prefix");
Check(ConsoleEndpoints.CsvCell("normal, \"texto\"") == "\"normal, \"\"texto\"\"\"", "CSV quotes");
var valid = JsonSerializer.SerializeToElement(new { templateKey = "WAZUH_HIGH_SEVERITY", windowSeconds = 300, threshold = 1, deduplicateSeconds = 900, sources = new[] { "wazuh" }, incident = new { title = "Prueba", severity = "high", status = "open" } });
Check(RuleCatalog.Validate("CUSTOM", valid) == null, "Supported template with custom key");
Check(RuleCatalog.Validate("UNKNOWN", JsonSerializer.SerializeToElement(new { })) != null, "Unknown template rejected");
Check(RuleCatalog.Validate("CUSTOM", JsonSerializer.SerializeToElement(new { templateKey = "WAZUH_HIGH_SEVERITY", windowSeconds = "bad" })) != null, "Invalid numeric type rejected");
var badFilters = new QueryCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { { "from", "2026-11-01T12:00" } });
try { ConsoleEndpoints.Filter.Parse(badFilters); throw new Exception("Offsetless date accepted"); } catch (ArgumentException) { assertions++; }
try { ConsoleEndpoints.Filter.Parse(new QueryCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { { "from", "2026-11-02T00:00:00Z" }, { "to", "2026-11-01T00:00:00Z" } })); throw new Exception("Reverse dates accepted"); } catch (ArgumentException) { assertions++; }
var good = ConsoleEndpoints.Filter.Parse(new QueryCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { { "from", "2026-11-01T12:00:00-03:00" }, { "pageSize", "9999" } }));
Check(good.From!.Value.Hour == 15 && good.PageSize == 200, "Timezone and bound");
Environment.SetEnvironmentVariable("AEGISSOC_REMOTE_LOG_SSH", null);
var root = Path.Combine(Path.GetTempPath(), "aegissoc-check-" + Guid.NewGuid()); Directory.CreateDirectory(root);
try
{
    var path = Path.Combine(root, "alerts.json"); var line = Encoding.UTF8.GetBytes(new string('a', 1023) + "\n");
    await using (var f = File.Create(path)) for (var i = 0; i < 9216; i++) await f.WriteAsync(line);
    var first = await LogReader.ReadAsync(path, 0, null, default); var firstLength = LogReader.CompleteLength(first.Bytes);
    Check(first.Offset == 0 && firstLength == LogReader.BatchLimit && first.Remaining == 1024 * 1024, "Backlog begins at checkpoint");
    var second = await LogReader.ReadAsync(path, firstLength, first.Identity, default); Check(second.Offset == firstLength && second.Bytes.Length == 1024 * 1024 && second.Remaining == 0, "Backlog continuation without data loss");
    await File.AppendAllTextAsync(path, "incomplete"); var third = await LogReader.ReadAsync(path, 9216 * 1024, second.Identity, default); Check(LogReader.CompleteLength(third.Bytes) == 0, "Partial line retained");
    await File.AppendAllTextAsync(path, " complete\n"); var fourth = await LogReader.ReadAsync(path, 9216 * 1024, second.Identity, default); Check(Encoding.UTF8.GetString(fourth.Bytes) == "incomplete complete\n", "Partial line resumes");
    await File.WriteAllTextAsync(path, "rotated\n"); var rotated = await LogReader.ReadAsync(path, 9216 * 1024, second.Identity, default); Check(rotated.Offset == 0, "Truncation resets offset");
    try { LogReader.CompleteLength(new byte[LogReader.BatchLimit]); throw new Exception("Oversized line skipped silently"); } catch (InvalidDataException) { assertions++; }
    await File.WriteAllTextAsync(path, "first\nsecond\n"); var oldFile = await LogReader.ReadAsync(path, 0, null, default);
    File.Move(path, path + ".1"); await File.WriteAllTextAsync(path, "new\n");
    var tail = await LogReader.ReadAsync(path, 6, oldFile.Identity, default); Check(Encoding.UTF8.GetString(tail.Bytes) == "second\n", "Renamed log tail is drained before replacement");
    var replacement = await LogReader.ReadAsync(path, 13, tail.Identity, default); Check(Encoding.UTF8.GetString(replacement.Bytes) == "new\n" && replacement.Offset == 0, "Rotation resumes on replacement after drain");
    var pdf = ReportPdf.Create("events", [new() { { "title", "Prueba de evidencia: detección crítica" }, { "source", "wazuh" }, { "occurredAt", DateTime.UtcNow }, { "description", new string('x', 300) } }], new { total = 1, truncated = false, filters = good }, TimeZoneInfo.FindSystemTimeZoneById("America/Santiago"));
    Check(Encoding.ASCII.GetString(pdf[..5]) == "%PDF-", "Real PDF generated");
    var output = Environment.GetEnvironmentVariable("AEGISSOC_PDF_CHECK_OUTPUT"); if (!string.IsNullOrEmpty(output)) { Directory.CreateDirectory(Path.GetDirectoryName(output)!); await File.WriteAllBytesAsync(output, pdf); }
}
finally { Directory.Delete(root, true); }
Console.WriteLine($"PASS: {assertions} checks (network logs, CSV, rules, filters, backlog, partial lines and PDF)");
