-- Additional incident categories based on already ingested Wazuh, Checkmk,
-- and VMware events. New rules are enabled for the lab; reruns preserve an
-- administrator's existing definition and enabled/disabled choice.
BEGIN;
SET ROLE aegissoc;

INSERT INTO correlation_rule(rule_key,name,description,enabled,version,rule_json)
VALUES
('WAZUH_HIGH_SEVERITY','Alerta Wazuh de alta severidad','Genera un incidente por alerta Wazuh high/critical; agrupado por agente y regla.',true,'1.0',
 '{"schemaVersion":1,"sources":["wazuh"],"windowSeconds":300,"threshold":1,"incident":{"severity":"high","title":"Alerta Wazuh de alta severidad","status":"investigating"},"deduplicateSeconds":900}'::jsonb),
('WAZUH_AUTH_FAILURE_BURST','Ráfaga de fallos de autenticación','Detecta cinco o más fallos de autenticación del mismo agente, origen y usuario en cinco minutos.',true,'1.0',
 '{"schemaVersion":1,"sources":["wazuh"],"windowSeconds":300,"threshold":5,"incident":{"severity":"high","title":"Ráfaga de fallos de autenticación","status":"investigating"},"deduplicateSeconds":900}'::jsonb),
('WAZUH_FILE_INTEGRITY_CHANGE','Cambio de integridad de archivos','Crea un incidente ante alerta Wazuh del grupo syscheck/File Integrity Monitoring.',true,'1.0',
 '{"schemaVersion":1,"sources":["wazuh"],"windowSeconds":300,"threshold":1,"incident":{"severity":"medium","title":"Cambio de integridad detectado por Wazuh","status":"investigating"},"deduplicateSeconds":1800}'::jsonb),
('WAZUH_MALWARE_ROOTKIT','Posible malware o rootkit','Detecta grupos Wazuh malware, virus, trojan o rootkit; confirmar con la alerta original antes de concluir infección.',true,'1.0',
 '{"schemaVersion":1,"sources":["wazuh"],"windowSeconds":300,"threshold":1,"incident":{"severity":"critical","title":"Posible malware o rootkit detectado","status":"investigating"},"deduplicateSeconds":1800}'::jsonb),
('WAZUH_PRIVILEGE_ESCALATION','Actividad de sudo o privilegios','Genera un incidente cuando las reglas/grupos Wazuh identifican uso de sudo o escalamiento de privilegios.',true,'1.0',
 '{"schemaVersion":1,"sources":["wazuh"],"windowSeconds":300,"threshold":1,"incident":{"severity":"high","title":"Actividad de sudo o privilegios detectada","status":"investigating"},"deduplicateSeconds":900}'::jsonb),
('CHECKMK_HOST_DOWN','Host monitorizado caído','Genera incidente al recibir cambio Checkmk de host a DOWN o UNREACH.',true,'1.0',
 '{"schemaVersion":1,"sources":["checkmk"],"windowSeconds":300,"threshold":1,"incident":{"severity":"critical","title":"Host monitorizado no disponible","status":"investigating"},"deduplicateSeconds":900}'::jsonb),
('CHECKMK_SERVICE_CRITICAL','Servicio monitorizado crítico','Genera incidente cuando un servicio Checkmk cambia a CRIT.',true,'1.0',
 '{"schemaVersion":1,"sources":["checkmk"],"windowSeconds":300,"threshold":1,"incident":{"severity":"high","title":"Servicio monitorizado en estado CRIT","status":"investigating"},"deduplicateSeconds":900}'::jsonb),
('CHECKMK_MULTI_SERVICE_DEGRADED','Degradación de varios servicios','Agrupa tres o más cambios WARN/CRIT de servicios distintos del mismo host en cinco minutos.',true,'1.0',
 '{"schemaVersion":1,"sources":["checkmk"],"windowSeconds":300,"threshold":3,"incident":{"severity":"high","title":"Degradación simultánea de varios servicios","status":"investigating"},"deduplicateSeconds":900}'::jsonb),
('VMWARE_VM_POWERED_OFF','Máquina virtual apagada','Genera incidente al detectar transición de POWERED_ON a POWERED_OFF. Revisar mantenimiento planificado antes de escalar.',true,'1.0',
 '{"schemaVersion":1,"sources":["vmware"],"windowSeconds":300,"threshold":1,"incident":{"severity":"medium","title":"Máquina virtual apagada","status":"investigating"},"deduplicateSeconds":900}'::jsonb)
ON CONFLICT(rule_key) DO NOTHING;

COMMIT;
