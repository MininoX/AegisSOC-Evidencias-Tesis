export const VALUE_NAMES: Record<string, string> = {
  critical: "Crítica",
  high: "Alta",
  medium: "Media",
  low: "Baja",
  informational: "Informativa",
  unknown: "Sin clasificar",
  open: "Abierto",
  active: "Casos activos",
  analyzed: "Analizados",
  investigating: "En investigación",
  contained: "Contenido",
  resolved: "Resuelto",
  closed: "Cerrado",
  healthy: "Operativa",
  degraded: "Degradada",
  offline: "Sin conexión",
  received: "Recibido",
  normalized: "Normalizado",
  correlated: "Vinculado a incidente",
  ignored: "Ignorado",
  error: "Error de procesamiento",
  admin: "Administrador",
  operator: "Operador SOC",
  viewer: "Solo lectura",
  host: "Equipo",
  server: "Servidor",
  vm: "Máquina virtual",
  network: "Dirección de red",
  manual: "Registro manual",
  wazuh: "Wazuh",
  checkmk: "Checkmk",
  ollama: "Ollama",
  vmware: "VMware",
  "pfsense-suricata": "pfSense / Suricata",
  accepted: "Aceptado",
  rejected: "Rechazado",
  edited: "Con observaciones",
  queued: "En espera",
  running: "Analizando",
  completed: "Completado",
  failed: "Fallido",
  cancelled: "Cancelado",
  alert: "Alerta de seguridad",
  firewall: "Tráfico del firewall",
  endpoint: "Seguridad de equipos",
  availability: "Disponibilidad",
  virtualization: "Virtualización",
};
export const FIELD_NAMES: Record<string, string> = {
  localIp: "IP local",
  externalIp: "IP externa",
  externalIpSource: "Origen de IP externa",
  srcIp: "IP de origen",
  dstIp: "IP de destino",
  srcPort: "Puerto de origen",
  dstPort: "Puerto de destino",
  protocol: "Protocolo",
  signatureId: "Regla de Suricata",
  classification: "Clasificación",
  action: "Acción",
  id: "Identificador",
  assetKey: "Activo",
  hostname: "Nombre del equipo",
  ipAddress: "Dirección IP",
  assetType: "Tipo de activo",
  sources: "Fuentes",
  criticality: "Criticidad",
  lastSeen: "Última evidencia",
  lastSync: "Última revisión",
  lastEventAt: "Último evento",
  lastError: "Diagnóstico",
  lastInventoryCount: "Equipos / VMs",
  health: "Conexión",
  enabled: "Habilitada",
  endpoint: "Dirección del servicio",
  type: "Integración",
  source: "Fuente",
  occurredAt: "Fecha del evento",
  category: "Categoría",
  title: "Título",
  processingStatus: "Procesamiento",
  analystSeverity: "Severidad asignada por el analista",
  acknowledgedAt: "Reconocido el",
  incidentNumber: "Caso",
  incidentId: "Incidente relacionado",
  modelName: "Modelo IA",
  modelVersion: "Versión del modelo",
  promptVersion: "Versión del análisis",
  resultJson: "Resultado",
  createdAt: "Fecha de creación",
  updatedAt: "Última modificación",
  description: "Descripción",
  ruleKey: "Identificador de regla",
  ruleJson: "Condición de detección",
  name: "Nombre",
  version: "Versión",
  severity: "Severidad",
  status: "Estado",
  siteId: "Sede",
  assignedTo: "Responsable",
  resolution: "Resolución",
  username: "Usuario",
  displayName: "Nombre visible",
  role: "Rol",
  lastLoginAt: "Último acceso",
  actor: "Usuario",
  entityType: "Tipo de registro",
  entityId: "Registro relacionado",
  key: "Parámetro",
  value: "Valor efectivo",
  analystDecision: "Decisión del analista",
  analystComment: "Observaciones",
  firstSeen: "Primera evidencia",
  readOnly: "Gestionado por el servicio",
};
const time24 = new Intl.DateTimeFormat("es-CL", {
  hour: "2-digit",
  minute: "2-digit",
  second: "2-digit",
  hourCycle: "h23",
});

export function formatTime24(date: Date): string {
  return time24.format(date);
}

export function label(key: string) {
  return (
    FIELD_NAMES[key] ||
    key.replace(/([A-Z])/g, " $1").replace(/^./, (x) => x.toUpperCase())
  );
}
export function display(key: string, value: unknown): string {
  if (value === null || value === undefined || value === "")
    return key === "ipAddress" ? "No informada por la fuente" : ["localIp", "externalIp", "externalIpSource"].includes(key) ? "No disponible" : "Sin información";
  if (key === "externalIpSource") return value === "connection" ? "Observada por el servidor" : value === "client" ? "Reportada por navegador (ipify)" : String(value);
  if (typeof value === "boolean") return value ? "Sí" : "No";
  if (Array.isArray(value))
    return value.length
      ? value.map((x) => VALUE_NAMES[String(x)] || String(x)).join(", ")
      : "Sin registros asociados";
  if (typeof value === "object") return JSON.stringify(value, null, 2);
  if (
    /At$|Seen$|Sync$/.test(key) &&
    typeof value === "string" &&
    !Number.isNaN(Date.parse(value))
  )
    return new Date(value).toLocaleString("es-CL", { hourCycle: "h23" });
  return VALUE_NAMES[String(value)] || String(value);
}
export function apiError(
  e: any,
  fallback = "No pudimos completar la operación. Inténtalo nuevamente.",
): string {
  return (
    (e?.name === "TimeoutError" ? "El servidor tardó demasiado en responder. Vuelve a actualizar." : "") ||
    e?.error?.error ||
    e?.error?.detail ||
    (e?.status === 401
      ? "Tu sesión terminó. Inicia sesión nuevamente."
      : e?.status === 403
        ? "Tu cuenta no tiene permiso para esta acción."
        : e?.status === 429
          ? "Hay demasiadas solicitudes. Espera un momento y vuelve a intentarlo."
          : e?.status === 0
            ? "No hay conexión con el servidor. Comprueba tu conexión y reintenta."
            : fallback)
  );
}
export function isoDate(value: string) {
  return value ? new Date(value).toISOString() : "";
}
