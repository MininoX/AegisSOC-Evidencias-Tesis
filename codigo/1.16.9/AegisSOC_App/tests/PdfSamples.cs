using System.Text.Json;

// Reproducible visual regression fixtures: dotnet run --project tests/Checks.csproj -- --pdf-samples
public static class PdfSamples
{
    public static void Run()
    {
        var directory = Environment.GetEnvironmentVariable("AEGISSOC_PDF_CHECK_DIR") ?? "/tmp/aegissoc-qa/layout";
        Directory.CreateDirectory(directory);
        var id = Guid.Parse("b32174ba-46c6-4bdf-97ee-079e4be77f72");
        var sentence = "La revisión debe contrastar la detección de Suricata con la evidencia original, el inventario y el contexto del incidente. ";
        var longText = string.Concat(Enumerable.Repeat(sentence, 25));
        var row = new Dictionary<string, object?>
        {
            ["id"] = id, ["title"] = "Revisión de conexiones y eventos de seguridad en la infraestructura: investigación extendida para comprobar la legibilidad y la continuidad del informe",
            ["createdAt"] = DateTime.UtcNow, ["modelName"] = "modelo-de-prueba", ["analystDecision"] = "accepted", ["analystComment"] = longText,
            ["inputEventIds"] = new[] { id }, ["resultJson"] = JsonSerializer.Serialize(new { summary = longText, findings = new[] { longText, longText }, recommendations = new[] { longText }, limitations = new[] { "No se han ejecutado acciones de respuesta." }, confidence = .75 }),
            ["evidence"] = new List<Dictionary<string, object?>> { new() { ["id"] = id, ["title"] = "Detección Suricata: tráfico sospechoso", ["source"] = "pfsense-suricata", ["severity"] = "high", ["occurredAt"] = DateTime.UtcNow, ["assetKey"] = "192.0.2.25" } }
        };
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Santiago");
        File.WriteAllBytes(Path.Combine(directory, "analysis-long.pdf"), ReportPdf.Create("ai", [row], new { single = true, total = 1 }, zone));
        row["title"] = "Investigación de acceso QA"; row["modelVersion"] = "modelo-de-prueba"; row["promptVersion"] = "aegissoc-soc-v3"; row["analystComment"] = "Evidencia revisada";
        row["resultJson"] = JsonSerializer.Serialize(new { summary = "Resumen de prueba con evidencia", findings = new[] { "Evento de prueba" }, recommendations = new[] { "Revisar evidencia" }, confidence = .6, limitations = new[] { "Servicio simulado para pruebas" } });
        File.WriteAllBytes(Path.Combine(directory, "analysis-short.pdf"), ReportPdf.Create("ai", [row], new { single = true, total = 1 }, zone));
        File.WriteAllBytes(Path.Combine(directory, "empty.pdf"), ReportPdf.Create("events", [], new { total = 0, filters = new { Source = "pfsense-suricata", Category = "alert" } }, zone));
        File.WriteAllBytes(Path.Combine(directory, "partial.pdf"), ReportPdf.Create("events", [new() { ["id"] = id, ["title"] = new string('x', 300), ["description"] = longText }], new { total = 10005, truncated = true, filters = new { Search = "detección", From = "2026-11-01T00:00:00Z", To = "2026-11-04T00:00:00Z" } }, zone));
        Console.WriteLine("PDF samples: " + directory);
    }
}
