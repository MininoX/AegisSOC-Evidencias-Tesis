using System.Text.Json;
public static class RuleCatalog
{
    public static readonly string[] Keys = ["SURICATA_HIGH_ALERT", "PFSENSE_BLOCK_BURST", "WAZUH_SURICATA_SAME_ASSET", "WAZUH_INTEGRITY_AUTH_FAILURE", "CHECKMK_SECURITY_DOWNTIME", "WAZUH_HIGH_SEVERITY", "WAZUH_AUTH_FAILURE_BURST", "WAZUH_FILE_INTEGRITY_CHANGE", "WAZUH_MALWARE_ROOTKIT", "WAZUH_PRIVILEGE_ESCALATION", "CHECKMK_HOST_DOWN", "CHECKMK_SERVICE_CRITICAL", "CHECKMK_MULTI_SERVICE_DEGRADED", "VMWARE_VM_POWERED_OFF"];
    public static object[] Templates => Keys.Select(key => (object)new { key, name = Names.GetValueOrDefault(key, key), sources = Sources(key) }).ToArray();
    public static readonly Dictionary<string, string> Names = new() { ["SURICATA_HIGH_ALERT"] = "Alerta de red alta o crítica", ["PFSENSE_BLOCK_BURST"] = "Ráfaga de bloqueos de firewall", ["WAZUH_SURICATA_SAME_ASSET"] = "Coincidencia de red y endpoint", ["WAZUH_INTEGRITY_AUTH_FAILURE"] = "Integridad y fallos de acceso", ["CHECKMK_SECURITY_DOWNTIME"] = "Disponibilidad y alerta de seguridad", ["WAZUH_HIGH_SEVERITY"] = "Alerta de endpoint alta o crítica", ["WAZUH_AUTH_FAILURE_BURST"] = "Ráfaga de fallos de acceso", ["WAZUH_FILE_INTEGRITY_CHANGE"] = "Cambio de integridad", ["WAZUH_MALWARE_ROOTKIT"] = "Posible malware", ["WAZUH_PRIVILEGE_ESCALATION"] = "Uso de privilegios", ["CHECKMK_HOST_DOWN"] = "Equipo no disponible", ["CHECKMK_SERVICE_CRITICAL"] = "Servicio crítico", ["CHECKMK_MULTI_SERVICE_DEGRADED"] = "Varios servicios degradados", ["VMWARE_VM_POWERED_OFF"] = "Máquina virtual apagada" };
    public static string[] Sources(string key) => key switch { "WAZUH_SURICATA_SAME_ASSET" => ["wazuh", "pfsense-suricata"], "CHECKMK_SECURITY_DOWNTIME" => ["checkmk", "wazuh", "pfsense-suricata"], _ when key.StartsWith("WAZUH") => ["wazuh"], _ when key.StartsWith("CHECKMK") => ["checkmk"], _ when key.StartsWith("VMWARE") => ["vmware"], _ => ["pfsense-suricata"] };
    public static string? Validate(string key, JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) return "La condición debe ser un objeto.";
        if (json.TryGetProperty("templateKey", out var templateValue) && templateValue.ValueKind != JsonValueKind.String) return "Selecciona una plantilla válida.";
        var template = json.TryGetProperty("templateKey", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : key;
        if (template is null || !Keys.Contains(template)) return "Elige una plantilla de detección compatible.";
        var allowed = new HashSet<string>(["templateKey", "schemaVersion", "sources", "windowSeconds", "threshold", "deduplicateSeconds", "incident"]);
        if (json.EnumerateObject().Any(p => !allowed.Contains(p.Name))) return "La condición incluye campos sin soporte. Usa los controles de la plantilla; match y groupBy no son editables.";
        foreach (var (field, min, max) in new[] { ("windowSeconds", 10, 86400), ("threshold", 1, 100000), ("deduplicateSeconds", 10, 604800) })
            if (!json.TryGetProperty(field, out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var n) || n < min || n > max) return $"{field}: ingresa un entero entre {min} y {max}.";
        if (!json.TryGetProperty("sources", out var sources) || sources.ValueKind != JsonValueKind.Array || !sources.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : null).Order().SequenceEqual(Sources(template).Order())) return "Las fuentes deben coincidir con la plantilla seleccionada.";
        if (!json.TryGetProperty("incident", out var incident) || incident.ValueKind != JsonValueKind.Object || !incident.TryGetProperty("title", out var title) || title.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(title.GetString())) return "Escribe el título del incidente que generará la regla.";
        if (!incident.TryGetProperty("severity", out var severity) || (severity.ValueKind == JsonValueKind.String ? severity.GetString() : null) is not ("low" or "medium" or "high" or "critical" or "informational")) return "Selecciona la severidad del incidente.";
        if (!incident.TryGetProperty("status", out var status) || (status.ValueKind == JsonValueKind.String ? status.GetString() : null) is not ("open" or "investigating" or "contained")) return "Selecciona el estado inicial del incidente.";
        return null;
    }
}
