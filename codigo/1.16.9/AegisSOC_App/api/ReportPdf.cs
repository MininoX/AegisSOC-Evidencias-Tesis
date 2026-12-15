using System.Text.Json;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Fonts;

public static class ReportPdf
{
    private static readonly object FontLock = new();
    private static readonly Color Navy = new(12, 39, 70);
    private static readonly Color Blue = new(36, 93, 150);
    private static readonly Color Muted = new(83, 98, 121);
    private static readonly Color Pale = new(240, 245, 250);
    public static byte[] Create(string resource, List<Dictionary<string, object?>> rows, object metadata, TimeZoneInfo zone)
    {
        lock (FontLock) { if (GlobalFontSettings.FontResolver is null) GlobalFontSettings.FontResolver = new ReportFontResolver(); }
        var meta = JsonSerializer.SerializeToElement(metadata);
        var single = meta.TryGetProperty("single", out var one) && one.ValueKind == JsonValueKind.True;
        var generated = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone);
        var code = resource switch { "ai" => "IA", "events" => "EVT", "incidents" => "INC", "assets" => "ACT", "audit" => "AUD", _ => "OPS" };
        var reference = $"AEG-{code}-" + (single && rows.Count == 1 ? ConsoleEndpoints.ValueText(rows[0].GetValueOrDefault("id"))[..8].ToUpperInvariant() : generated.ToString("yyyyMMdd-HHmmss"));
        var doc = new Document(); doc.Info.Title = "AegisSOC - " + (single && rows.Count == 1 && rows[0].GetValueOrDefault("title") is string reportTitle ? reportTitle : (single ? "Informe de " : "Reporte de ") + Label(resource)); doc.Info.Author = "AegisSOC";
        var normal = doc.Styles[StyleNames.Normal]!; normal.Font.Name = "Noto Sans"; normal.Font.Size = 9; normal.Font.Color = Navy; normal.ParagraphFormat.SpaceAfter = 4; normal.ParagraphFormat.LineSpacingRule = LineSpacingRule.Multiple; normal.ParagraphFormat.LineSpacing = 1.2;
        var heading = doc.Styles[StyleNames.Heading2]!; heading.Font.Name = "Noto Sans"; heading.Font.Size = 12; heading.Font.Bold = true; heading.Font.Color = Navy; heading.ParagraphFormat.SpaceBefore = 8; heading.ParagraphFormat.SpaceAfter = 4; heading.ParagraphFormat.KeepWithNext = true;
        var section = doc.AddSection(); section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.TopMargin = Unit.FromCentimeter(3.2); section.PageSetup.BottomMargin = Unit.FromCentimeter(2.1); section.PageSetup.LeftMargin = Unit.FromCentimeter(1.8); section.PageSetup.RightMargin = Unit.FromCentimeter(1.8);
        section.PageSetup.HeaderDistance = Unit.FromCentimeter(.6); section.PageSetup.FooterDistance = Unit.FromCentimeter(.8);
        var header = section.Headers.Primary.AddTable(); header.AddColumn(Unit.FromCentimeter(4.0)); header.AddColumn(Unit.FromCentimeter(13.4));
        header.Borders.Bottom.Color = Blue; header.Borders.Bottom.Width = .8;
        var hr = header.AddRow(); hr.BottomPadding = 6; hr.VerticalAlignment = MigraDoc.DocumentObjectModel.Tables.VerticalAlignment.Center;
        var logo = hr[0].AddImage(Path.Combine(AppContext.BaseDirectory, "Branding", "logo_color.png")); logo.LockAspectRatio = true; logo.Width = Unit.FromCentimeter(3.2);
        var hp = hr[1].AddParagraph("AEGISSOC  /  " + Label(resource).ToUpperInvariant()); hp.Format.Alignment = ParagraphAlignment.Right; hp.Format.Font.Bold = true; hp.Format.Font.Size = 9;
        var rp = hr[1].AddParagraph(reference); rp.Format.Alignment = ParagraphAlignment.Right; rp.Format.Font.Size = 8; rp.Format.Font.Color = Muted;
        var footer = section.Footers.Primary.AddParagraph(); footer.Format.Font.Size = 7; footer.Format.Font.Color = Muted; footer.Format.Borders.Top.Color = Blue; footer.Format.Borders.Top.Width = .5; footer.Format.SpaceBefore = 5;
        footer.Format.AddTabStop(Unit.FromCentimeter(17.4), TabAlignment.Right);
        footer.AddText(Footer(resource)); footer.AddTab(); footer.AddText("Página "); footer.AddPageField(); footer.AddText(" de "); footer.AddNumPagesField();
        var title = section.AddParagraph(single && resource == "ai" ? "Informe de análisis IA" : Label(resource)); title.Format.Font.Size = 24; title.Format.Font.Bold = true; title.Format.SpaceAfter = 6;
        var intro = section.AddParagraph(Introduction(resource)); intro.Format.Font.Color = Muted; intro.Format.SpaceAfter = 10;
        var summary = section.AddTable(); summary.AddColumn(Unit.FromCentimeter(8.7)); summary.AddColumn(Unit.FromCentimeter(8.7)); summary.Shading.Color = Pale;
        var sr = summary.AddRow(); sr.TopPadding = 6; sr.BottomPadding = 6;
        SummaryCell(sr[0], "FECHA DE GENERACIÓN", $"{generated:dd/MM/yyyy HH:mm:ss zzz}");
        var total = meta.TryGetProperty("total", out var count) ? count.GetInt64() : rows.Count;
        SummaryCell(sr[1], single ? "ALCANCE" : "REGISTROS INCLUIDOS", single ? "Informe individual" : Number(rows.Count) + " de " + Number(total));
        var zp = section.AddParagraph("Zona horaria: " + zone.Id); zp.Format.Font.Size = 8; zp.Format.Font.Color = Muted; zp.Format.SpaceBefore = 7;
        var firstRecord = 1L;
        if (meta.TryGetProperty("recordFrom", out var first) && first.ValueKind == JsonValueKind.Number &&
            meta.TryGetProperty("recordTo", out var last) && last.ValueKind == JsonValueKind.Number)
        {
            firstRecord = first.GetInt64();
            var interval = section.AddParagraph($"Intervalo de registros: {Number(firstRecord)} a {Number(last.GetInt64())}");
            interval.Format.Font.Size = 8;
            interval.Format.Font.Color = Muted;
        }
        if (meta.TryGetProperty("truncated", out var partial) && partial.ValueKind == JsonValueKind.True)
        { var warn = section.AddParagraph("EXPORTACIÓN PARCIAL. Se alcanzó el límite de 5.000 registros. Acota el periodo o los filtros para obtener conjuntos completos."); warn.Format.Font.Color = Colors.DarkRed; warn.Format.Font.Bold = true; }
        if (!single && meta.TryGetProperty("filters", out var filters) && filters.ValueKind == JsonValueKind.Object)
        {
            var values = new List<string>();
            foreach (var p in filters.EnumerateObject())
            {
                if (p.Name is "Page" or "PageSize" or "Direction" or "Sort" || p.Value.ValueKind == JsonValueKind.Null || p.Value.ToString() == "") continue;
                if ((p.Name == "From" && filters.TryGetProperty("FromDate", out var fromDay) && fromDay.ValueKind == JsonValueKind.String) ||
                    (p.Name == "To" && filters.TryGetProperty("ToDate", out var toDay) && toDay.ValueKind == JsonValueKind.String)) continue;
                var value = p.Value.ToString(); if (p.Name is "From" or "To" && DateTimeOffset.TryParse(value, out var date)) value = TimeZoneInfo.ConvertTime(date, zone).ToString("dd/MM/yyyy HH:mm zzz");
                values.Add(Label(p.Name) + ": " + HumanValue(value));
            }
            var fp = section.AddParagraph(values.Count > 0 ? "Filtros: " + string.Join(" · ", values) : "Filtros: todos los registros disponibles."); fp.Format.Font.Size = 8; fp.Format.Font.Color = Muted;
        }
        if (rows.Count == 0) section.AddParagraph("No hay registros que coincidan con los filtros seleccionados.");
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i]; var name = HumanValue(row.GetValueOrDefault("title") ?? row.GetValueOrDefault("name") ?? row.GetValueOrDefault("hostname") ?? row.GetValueOrDefault("assetKey") ?? row.GetValueOrDefault("username") ?? row.GetValueOrDefault("action") ?? row.GetValueOrDefault("id"));
            var h = section.AddParagraph((single ? "" : $"{firstRecord + i:D2}  ") + Wrap(name)); h.Format.Font.Size = single ? 16 : 13; h.Format.Font.Bold = true; h.Format.SpaceBefore = 12; h.Format.SpaceAfter = 8; h.Format.KeepWithNext = true;
            if (resource == "ai" && i > 0) h.Format.PageBreakBefore = true;
            var fields = row.Where(pair => pair.Value is not null && pair.Key is not ("title" or "name" or "resultJson" or "evidence" or "inputEventIds" or "ruleJson" or "metadata" or "details" or "config") && FormatValue(pair.Value, zone).Length <= 140).ToList();
            if (fields.Count > 0)
            {
                var table = section.AddTable(); table.AddColumn(Unit.FromCentimeter(4.2)); table.AddColumn(Unit.FromCentimeter(13.2)); table.Borders.Color = new Color(219, 227, 237); table.Borders.Width = .4;
                foreach (var (key, value) in fields)
                { var r = table.AddRow(); r.TopPadding = 2.5; r.BottomPadding = 2.5; r[0].Shading.Color = Pale; var label = r[0].AddParagraph(Label(key)); label.Format.Font.Bold = true; label.Format.SpaceAfter = 0; r[1].AddParagraph(Wrap(key == "externalIpSource" ? (value as string == "connection" ? "Observada por el servidor" : "Reportada por navegador (ipify)") : FormatValue(value, zone))).Format.SpaceAfter = 0; }
            }
            foreach (var (key, value) in row)
            {
                if (value is null || key is "title" or "name" or "resultJson" or "evidence" or "inputEventIds" || fields.Any(f => f.Key == key)) continue;
                Block(section, Label(key), FormatValue(value, zone));
            }
            if (resource == "ai")
            {
                RenderAnalysis(section, row.GetValueOrDefault("resultJson"));
                if (row.GetValueOrDefault("evidence") is List<Dictionary<string, object?>> evidence)
                {
                    section.AddParagraph("Evidencia utilizada", StyleNames.Heading2);
                    section.AddParagraph($"{evidence.Count} evento(s) conservado(s) para consulta. Los identificadores permiten localizar la evidencia original.");
                    foreach (var e in evidence)
                    {
                        var ep = section.AddParagraph(Wrap(ConsoleEndpoints.ValueText(e.GetValueOrDefault("title")))); ep.Format.Font.Bold = true; ep.Format.KeepWithNext = true;
                        var context = section.AddParagraph(Wrap(string.Join(" · ", new[] { FormatValue(e.GetValueOrDefault("occurredAt"), zone), HumanValue(e.GetValueOrDefault("source")), "Activo: " + ConsoleEndpoints.ValueText(e.GetValueOrDefault("assetKey")), HumanValue(e.GetValueOrDefault("severity")) }))); context.Format.KeepWithNext = true;
                        var idp = section.AddParagraph("ID: " + ConsoleEndpoints.ValueText(e.GetValueOrDefault("id"))); idp.Format.Font.Size = 8; idp.Format.Font.Color = Muted;
                    }
                    if (row.GetValueOrDefault("inputEventIds") is Guid[] ids && ids.Length > evidence.Count) section.AddParagraph($"El análisis registra {ids.Length} identificadores de entrada; algunos eventos ya no están disponibles.");
                }
                else if (row.GetValueOrDefault("inputEventIds") is Guid[] ids) Block(section, "Identificadores de evidencia", string.Join("\n", ids));
            }
        }
        var renderer = new PdfDocumentRenderer { Document = doc }; renderer.RenderDocument(); using var ms = new MemoryStream(); renderer.PdfDocument.Save(ms, false); return ms.ToArray();
    }
    private static void SummaryCell(MigraDoc.DocumentObjectModel.Tables.Cell cell, string label, string value)
    { var p = cell.AddParagraph(label); p.Format.Font.Size = 7; p.Format.Font.Color = Muted; var v = cell.AddParagraph(value); v.Format.Font.Size = 11; v.Format.Font.Bold = true; }
    private static void Block(Section section, string title, string text)
    { section.AddParagraph(title, StyleNames.Heading2); foreach (var line in text.Replace("\r", "").Split('\n')) section.AddParagraph(Wrap(line)); }
    private static string FormatValue(object? value, TimeZoneInfo zone) => value switch
    {
        DateTime d => TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)), zone).ToString("dd/MM/yyyy HH:mm:ss zzz"),
        DateTimeOffset d => TimeZoneInfo.ConvertTime(d, zone).ToString("dd/MM/yyyy HH:mm:ss zzz"),
        _ => HumanValue(value)
    };
    private static void RenderAnalysis(Section section, object? raw)
    {
        JsonElement result;
        try { result = raw is string text ? JsonSerializer.Deserialize<JsonElement>(text) : JsonSerializer.SerializeToElement(raw); }
        catch (JsonException) { Block(section, "Resultado del análisis", ConsoleEndpoints.ValueText(raw)); return; }
        if (result.ValueKind != JsonValueKind.Object) { Block(section, "Resultado del análisis", result.ToString()); return; }
        foreach (var (key, title) in new[] { ("summary", "Resumen"), ("findings", "Hallazgos"), ("recommendations", "Recomendaciones para revisión"), ("limitations", "Limitaciones") })
        {
            if (!result.TryGetProperty(key, out var value)) continue;
            section.AddParagraph(title, StyleNames.Heading2);
            if (value.ValueKind == JsonValueKind.Array)
            { var n = 0; foreach (var item in value.EnumerateArray()) section.AddParagraph($"{++n}. " + Wrap(item.ToString())); if (n == 0) section.AddParagraph("Sin elementos informados."); }
            else foreach (var line in value.ToString().Replace("\r", "").Split('\n')) section.AddParagraph(Wrap(line));
        }
        if (result.TryGetProperty("confidence", out var confidence) && confidence.ValueKind == JsonValueKind.Number && confidence.TryGetDouble(out var score) && score is >= 0 and <= 1)
            Block(section, "Confianza declarada por el modelo", $"{score:P0}. Valor declarado; no es una probabilidad calibrada de ataque.");
        foreach (var property in result.EnumerateObject().Where(p => p.Name is not ("summary" or "findings" or "recommendations" or "limitations" or "confidence"))) Block(section, "Información adicional · " + property.Name, property.Value.ToString());
    }
    private static string Introduction(string resource) => resource switch
    {
        "ai" => "Resultados del modelo y revisión del analista. Requieren comprobación humana y no acreditan por sí solos un incidente ni una acción ejecutada.",
        "events" => "Registros normalizados de las fuentes de seguridad y monitoreo, según el alcance de la consulta.",
        "incidents" => "Seguimiento de casos, estado de atención y evidencia relacionada.",
        "assets" => "Inventario de equipos y direcciones observadas, con su procedencia y última evidencia.",
        "audit" => "Trazabilidad de accesos, cambios y acciones administrativas registradas.",
        _ => "Información operacional de la plataforma para consulta y revisión."
    };
    private static string Footer(string resource) => resource switch
    {
        "ai" => "AegisSOC · Análisis asistido · Requiere revisión humana",
        "audit" => "AegisSOC · Auditoría · Uso administrativo autorizado",
        "assets" => "AegisSOC · Inventario · Datos observados en las fuentes",
        "incidents" => "AegisSOC · Incidentes · Conservar trazabilidad del caso",
        _ => "AegisSOC · " + Label(resource) + " · Evidencia para revisión"
    };
    private static string Number(long value) => value.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("es-CL"));
    private static string Wrap(string value) => System.Text.RegularExpressions.Regex.Replace(value, @"\S{75,}", m => string.Join("\u200B", Enumerable.Range(0, (m.Value.Length + 49) / 50).Select(n => m.Value.Substring(n * 50, Math.Min(50, m.Value.Length - n * 50)))));
    private static string HumanValue(object? value)
    {
        if (value is bool b) return b ? "Sí" : "No";
        if (value is string[] values) return string.Join(", ", values.Select(v => ValueLabels.GetValueOrDefault(v, v)));
        var text = ConsoleEndpoints.ValueText(value); return ValueLabels.GetValueOrDefault(text, text);
    }
    private static readonly Dictionary<string, string> ValueLabels = new() { ["wazuh"] = "Wazuh", ["checkmk"] = "Checkmk", ["pfsense-suricata"] = "pfSense / Suricata", ["vmware"] = "VMware", ["ollama"] = "Ollama", ["critical"] = "Crítica", ["high"] = "Alta", ["medium"] = "Media", ["low"] = "Baja", ["informational"] = "Informativa", ["unknown"] = "Sin clasificar", ["open"] = "Abierto", ["investigating"] = "En investigación", ["contained"] = "Contenido", ["resolved"] = "Resuelto", ["closed"] = "Cerrado", ["received"] = "Recibido", ["normalized"] = "Normalizado", ["correlated"] = "Vinculado a incidente", ["healthy"] = "Operativa", ["degraded"] = "Degradada", ["offline"] = "Sin conexión", ["admin"] = "Administrador", ["viewer"] = "Solo consulta",["alert"]="Alerta",["availability"]="Disponibilidad",["virtualization"]="Virtualización",["error"]="Error de procesamiento",["ignored"]="Ignorado",["accepted"]="Aceptado",["rejected"]="Rechazado",["edited"]="Revisado con observaciones",["pending"]="Pendiente de revisión",["manual"]="Registro manual" };
    public static string Label(string key) => Labels.GetValueOrDefault(key, key);
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase) { ["events"] = "Eventos", ["incidents"] = "Incidentes", ["assets"] = "Inventario de activos", ["audit"] = "Auditoría", ["integrations"] = "Fuentes de datos", ["rules"] = "Reglas de detección", ["ai"] = "Análisis IA", ["users"] = "Usuarios", ["settings"] = "Configuración efectiva", ["id"] = "Identificador", ["title"] = "Título", ["name"] = "Nombre", ["source"] = "Fuente", ["sources"] = "Fuentes", ["severity"] = "Severidad", ["status"] = "Estado", ["assetKey"] = "Activo", ["occurredAt"] = "Fecha del evento", ["lastSeen"] = "Última evidencia", ["createdAt"] = "Fecha de creación", ["assignedTo"] = "Responsable", ["incidentNumber"] = "Número de incidente", ["criticality"] = "Criticidad", ["ipAddress"] = "Dirección IP", ["hostname"] = "Nombre del equipo", ["description"] = "Descripción", ["resolution"] = "Resolución", ["Search"] = "Búsqueda", ["From"] = "Desde", ["To"] = "Hasta", ["FromDate"] = "Desde", ["ToDate"] = "Hasta (inclusive)", ["Asset"] = "Activo", ["actor"] = "Usuario", ["localIp"] = "IP local", ["externalIp"] = "IP externa", ["externalIpSource"] = "Origen de IP externa", ["action"] = "Acción", ["enabled"] = "Habilitada", ["health"] = "Estado de conexión",["category"]="Categoría",["processingStatus"]="Procesamiento",["assetType"]="Tipo de activo",["modelName"]="Modelo IA",["modelVersion"]="Versión del modelo",["promptVersion"]="Versión del análisis",["resultJson"]="Resultado del análisis",["incidentId"]="Incidente relacionado",["version"]="Versión",["metadata"]="Datos adicionales",["config"]="Configuración",["details"]="Detalle de la acción",["firstSeen"]="Primera evidencia",["reviewedAt"]="Fecha de revisión",["ruleKey"]="Identificador de regla",["ruleJson"]="Condición de detección",["lastSync"]="Última revisión",["lastEventAt"]="Último evento",["lastInventoryCount"]="Equipos / VMs",["lastError"]="Diagnóstico",["username"]="Usuario",["displayName"]="Nombre visible",["role"]="Rol",["lastLoginAt"]="Último acceso",["updatedAt"]="Última modificación",["type"]="Tipo",["endpoint"]="Dirección del servicio",["analystDecision"]="Decisión del analista",["analystComment"]="Observaciones",["entityType"]="Tipo de registro",["entityId"]="Registro relacionado" };
}
public sealed class ReportFontResolver : IFontResolver
{
    public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic) => new(bold ? "NotoSans-Bold" : "NotoSans-Regular");
    public byte[] GetFont(string faceName) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", faceName + ".ttf"));
}
