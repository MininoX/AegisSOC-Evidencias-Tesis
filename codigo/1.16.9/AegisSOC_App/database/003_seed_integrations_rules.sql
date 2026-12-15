-- Plantillas iniciales de integraciones y correlación para el laboratorio.
-- Las plantillas de esta migración nacen deshabilitadas. Los adaptadores nativos
-- están implementados en IntegrationWorker; configurar credenciales antes de habilitar.
BEGIN;
SET ROLE aegissoc;

INSERT INTO integration_config(name, type, endpoint, enabled, config)
VALUES
('pfSense Suricata', 'pfsense-suricata', 'udp://192.168.254.5:514', false,
 '{"transport":"syslog-udp","sourceIp":"192.168.254.1","logFile":"/var/log/pfsense-remote.log","expectedFormats":["suricata-eve-json","pfsense-firewall"],"timezone":"America/Santiago","notes":"La recepción syslog funciona por rsyslog; IntegrationWorker lee y normaliza este archivo."}'::jsonb),
('Wazuh local', 'wazuh', 'https://127.0.0.1:55000', false,
 '{"mode":"pull","pollSeconds":60,"alertsFile":"/var/ossec/logs/alerts/alerts.json","alertsEndpoint":"/alerts","agentsSummaryEndpoint":"/agents/summary/status","verifyTls":false,"minimumLevel":3,"notes":"API/archivo accesibles desde el host; configurar el archivo de alertas antes de habilitar."}'::jsonb),
('Checkmk laboratorio', 'checkmk', 'http://192.168.254.5:5000/aegissoc_monitor/check_mk/api/1.0', false,
 '{"mode":"pull","pollSeconds":120,"site":"aegissoc_monitor","hostStatus":true,"serviceStatus":true,"metrics":false,"notes":"Crear usuario de automatización de solo lectura y adaptar el endpoint a la versión REST de la instancia."}'::jsonb),
('Ollama local', 'ollama', 'http://127.0.0.1:11434', false,
 '{"purpose":"incident-analysis","model":"qwen3:4b-instruct-2507-q4_K_M","apiPath":"/api/chat","stream":false,"temperature":0.2,"notes":"El análisis IA implementado usa variables del servicio AegisSOC; este registro es informativo y no cambia esa configuración."}'::jsonb),
('VMware (plantilla)', 'vmware', NULL, false,
 '{"mode":"pull","notes":"Completar solo si se incorpora un vCenter/ESXi al laboratorio; conector REST implementado; requiere credenciales locales."}'::jsonb)
ON CONFLICT (name) DO NOTHING;

INSERT INTO correlation_rule(rule_key, name, description, enabled, version, rule_json)
VALUES
('SURICATA_HIGH_ALERT', 'Alerta alta o crítica de Suricata',
 'Agrupar una alerta IDS alta/crítica por origen, destino y firma. Requiere ingesta normalizada de EVE JSON.', false, '1.0',
 '{"schemaVersion":1,"sources":["pfsense-suricata"],"match":{"eventType":"alert","severity":["critical","high"]},"groupBy":["srcIp","destIp","signatureId"],"windowSeconds":300,"threshold":1,"incident":{"severity":"high","title":"Alerta IDS de alta severidad","status":"open"},"deduplicateSeconds":900}'::jsonb),
('PFSENSE_BLOCK_BURST', 'Ráfaga de tráfico bloqueado',
 'Detectar múltiples bloqueos desde el mismo origen hacia el mismo destino. Requiere parser del log de firewall pfSense.', false, '1.0',
 '{"schemaVersion":1,"sources":["pfsense-suricata"],"match":{"category":"firewall","action":"block"},"groupBy":["srcIp","destIp"],"windowSeconds":120,"threshold":20,"incident":{"severity":"medium","title":"Ráfaga de tráfico bloqueado","status":"open"},"deduplicateSeconds":600}'::jsonb),
('WAZUH_SURICATA_SAME_ASSET', 'Coincidencia de alertas de endpoint y red',
 'Correlacionar alertas de Wazuh y Suricata del mismo activo en diez minutos. Requiere normalización de assetKey.', false, '1.0',
 '{"schemaVersion":1,"sources":["wazuh","pfsense-suricata"],"match":{"sameAsset":true},"groupBy":["assetKey"],"windowSeconds":600,"threshold":2,"incident":{"severity":"high","title":"Coincidencia de alertas de endpoint y red","status":"investigating"},"deduplicateSeconds":1800}'::jsonb),
('WAZUH_INTEGRITY_AUTH_FAILURE', 'Cambio de integridad y fallos de autenticación',
 'Correlacionar syscheck y fallos de autenticación del mismo agente. Ajustar grupos a las alertas reales recibidas.', false, '1.0',
 '{"schemaVersion":1,"sources":["wazuh"],"match":{"requiredGroups":["syscheck","authentication_failed"],"sameAgent":true},"groupBy":["agentId"],"windowSeconds":300,"threshold":2,"incident":{"severity":"high","title":"Cambio de integridad junto a fallos de autenticación","status":"investigating"},"deduplicateSeconds":1800}'::jsonb),
('CHECKMK_SECURITY_DOWNTIME', 'Servicio degradado durante alerta de seguridad',
 'Elevar a incidente si un servicio Checkmk está CRIT/DOWN y hay alerta de seguridad reciente para el host. Requiere ambas fuentes habilitadas.', false, '1.0',
 '{"schemaVersion":1,"sources":["checkmk","wazuh","pfsense-suricata"],"match":{"checkmkState":["CRIT","DOWN"],"securityAlertWithinSeconds":600},"groupBy":["hostName","serviceName"],"windowSeconds":600,"threshold":2,"incident":{"severity":"high","title":"Servicio afectado durante actividad de seguridad","status":"investigating"},"deduplicateSeconds":1800}'::jsonb)
ON CONFLICT (rule_key) DO NOTHING;

COMMIT;
