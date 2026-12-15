using System.Diagnostics;
using System.Text.Json;
public record LogBatch(byte[] Bytes, long Offset, string Identity, long Remaining);
public static class LogReader
{
    public const int BatchLimit = 8 * 1024 * 1024;
    public static async Task<LogBatch> ReadAsync(string path, long offset, string? priorIdentity, CancellationToken ct)
    {
        var remote = Environment.GetEnvironmentVariable("AEGISSOC_REMOTE_LOG_SSH");
        if (!string.IsNullOrWhiteSpace(remote))
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(remote, @"^[a-zA-Z0-9_.-]+@[a-zA-Z0-9.-]+$")) throw new InvalidOperationException("AEGISSOC_REMOTE_LOG_SSH debe ser usuario@host.");
            if (path is not ("/var/ossec/logs/alerts/alerts.json" or "/var/log/pfsense-remote.log")) throw new InvalidOperationException("El lector SSH solo admite los dos logs del laboratorio.");
            var start = new ProcessStartInfo("ssh") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var arg in new[] { "-T", "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes", "-o", "ConnectTimeout=5", "--", remote, $"sudo -n python3 - {path} {offset} {System.Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(priorIdentity ?? ""))}" }) start.ArgumentList.Add(arg);
            using var p = Process.Start(start) ?? throw new IOException("No se pudo iniciar el lector SSH.");
            const string script = """
import os,sys,json,base64,glob
path=sys.argv[1]
offset=int(sys.argv[2])
prior=bytes.fromhex(sys.argv[3]).decode() if len(sys.argv)>3 else ''
def identity(st): return str(st.st_dev)+':'+str(st.st_ino)
selected=path
if prior and identity(os.stat(path))!=prior:
 for candidate in sorted(glob.glob(path+'*')):
  if candidate==path: continue
  try:
   st=os.stat(candidate)
   if identity(st)==prior and offset<st.st_size:
    selected=candidate
    break
  except OSError: pass
with open(selected,'rb') as f:
 st=os.fstat(f.fileno())
 current=identity(st)
 if current!=prior or offset>st.st_size: offset=0
 f.seek(offset)
 data=f.read(8388608)
 print(json.dumps({'identity':current,'offset':offset,'remaining':max(0,st.st_size-offset-len(data)),'data':base64.b64encode(data).decode()}))
""";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(45));
            try
            {
                var output = p.StandardOutput.ReadToEndAsync(timeout.Token); var error = p.StandardError.ReadToEndAsync(timeout.Token);
                await p.StandardInput.WriteAsync(script); p.StandardInput.Close(); await p.WaitForExitAsync(timeout.Token); var errorText = await error;
                if (p.ExitCode != 0) throw new IOException("No se pudo leer el log remoto: " + errorText.Trim());
                using var doc = JsonDocument.Parse(await output); var r = doc.RootElement; return new(Convert.FromBase64String(r.GetProperty("data").GetString()!), r.GetProperty("offset").GetInt64(), r.GetProperty("identity").GetString()!, r.GetProperty("remaining").GetInt64());
            }
            finally { if (!p.HasExited) p.Kill(true); }
        }
        FileStream Open(string file) => new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.Asynchronous);
        var stream = Open(path);
        try
        {
            var identity = await FileIdentityAsync(stream, ct);
            if (!string.IsNullOrEmpty(priorIdentity) && identity != priorIdentity)
            {
                // Drain a renamed file before switching to its replacement.
                foreach (var candidate in Directory.EnumerateFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "*"))
                {
                    if (candidate == path) continue;
                    FileStream? old = null;
                    try
                    {
                        old = Open(candidate);
                        if (await FileIdentityAsync(old, ct) == priorIdentity && offset < old.Length) { await stream.DisposeAsync(); stream = old; old = null; identity = priorIdentity; break; }
                    }
                    catch (IOException) { }
                    finally { if (old is not null) await old.DisposeAsync(); }
                }
            }
            if (identity != priorIdentity || offset > stream.Length) offset = 0;
            stream.Position = offset; var bytes = new byte[(int)Math.Min(BatchLimit, stream.Length - offset)]; var count = 0;
            while (count < bytes.Length) { var n = await stream.ReadAsync(bytes.AsMemory(count), ct); if (n == 0) break; count += n; }
            if (count != bytes.Length) Array.Resize(ref bytes, count);
            return new(bytes, offset, identity, Math.Max(0, stream.Length - offset - count));
        }
        finally { await stream.DisposeAsync(); }
    }
    private static async Task<string> FileIdentityAsync(FileStream stream, CancellationToken ct)
    {
        var start = new ProcessStartInfo("stat") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in new[] { "-L", "-c", "%d:%i", "--", $"/proc/{Environment.ProcessId}/fd/{stream.SafeFileHandle.DangerousGetHandle()}" }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("No se pudo identificar el archivo de log.");
        var output = await process.StandardOutput.ReadToEndAsync(ct); await process.WaitForExitAsync(ct);
        if (process.ExitCode != 0) throw new IOException("No se pudo identificar el archivo de log."); return output.Trim();
    }
    public static int CompleteLength(byte[] bytes) { var newline = Array.LastIndexOf(bytes, (byte)'\n'); if (newline < 0 && bytes.Length == BatchLimit) throw new InvalidDataException("Una línea del log supera 8 MiB. Se conserva el checkpoint; revisa el formato de la fuente."); return newline + 1; }
}
