#!/usr/bin/env bash
set -Eeuo pipefail

APP_USER=aegissoc
APP_HOME=/home/aegissoc
SECRET_DIR="$APP_HOME/secrets/integrations"
CHECKMK_SECRET="$SECRET_DIR/checkmk-api"
VMWARE_SECRET="$SECRET_DIR/vmware-api"

[[ ${EUID} -eq 0 ]] || { echo 'Ejecuta: sudo bash configure-connectors.sh' >&2; exit 1; }
grep -q 'CentOS Stream release 10' /etc/centos-release || { echo 'Requiere CentOS Stream 10.' >&2; exit 1; }
id "$APP_USER" >/dev/null 2>&1 || { echo 'No existe el usuario aegissoc.' >&2; exit 1; }
systemctl is-active --quiet postgresql || { echo 'PostgreSQL debe estar iniciado.' >&2; exit 1; }
systemctl is-active --quiet aegissoc-api || { echo 'Primero instala/actualiza la API y confirma aegissoc-api activo.' >&2; exit 1; }
runuser -u postgres -- psql -d aegissoc -Atqc "SELECT to_regclass('public.integration_checkpoint') IS NOT NULL AND to_regclass('public.correlation_firing') IS NOT NULL AND to_regclass('public.asset_source') IS NOT NULL AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema='public' AND table_name='integration_config' AND column_name='last_error') AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema='public' AND table_name='integration_config' AND column_name='last_inventory_count')" | grep -qx t || {
  echo 'Falta aplicar las migraciones de colectores y diagnóstico. Ejecuta update.sh antes de activar los conectores.' >&2; exit 1;
}
runuser -u postgres -- psql -d aegissoc -Atqc "SELECT count(*)=4 FROM integration_config WHERE type IN ('pfsense-suricata','wazuh','checkmk','ollama')" | grep -qx t || {
  echo 'Faltan plantillas de conectores; ejecuta update.sh para cargar la migración 003.' >&2; exit 1;
}
runuser -u postgres -- psql -d aegissoc -Atqc "SELECT count(*)=14 FROM correlation_rule WHERE rule_key IN ('SURICATA_HIGH_ALERT','PFSENSE_BLOCK_BURST','WAZUH_SURICATA_SAME_ASSET','WAZUH_INTEGRITY_AUTH_FAILURE','CHECKMK_SECURITY_DOWNTIME','WAZUH_HIGH_SEVERITY','WAZUH_AUTH_FAILURE_BURST','WAZUH_FILE_INTEGRITY_CHANGE','WAZUH_MALWARE_ROOTKIT','WAZUH_PRIVILEGE_ESCALATION','CHECKMK_HOST_DOWN','CHECKMK_SERVICE_CRITICAL','CHECKMK_MULTI_SERVICE_DEGRADED','VMWARE_VM_POWERED_OFF')" | grep -qx t || {
  echo 'Faltan reglas de correlación; ejecuta update.sh para aplicar las migraciones 003 y 009.' >&2; exit 1;
}
[[ -r /var/log/pfsense-remote.log ]] || { echo 'Falta el receptor pfSense. Ejecuta scripts/70-suricata-rsyslog.sh.' >&2; exit 1; }
runuser -u "$APP_USER" -- test -r /var/log/pfsense-remote.log || { echo 'aegissoc no puede leer el log pfSense; reaplica 70-suricata-rsyslog.sh.' >&2; exit 1; }
[[ -r /var/ossec/logs/alerts/alerts.json ]] || { echo 'Falta el archivo alerts.json de Wazuh. Ejecuta/revisa scripts/40-wazuh.sh.' >&2; exit 1; }
runuser -u "$APP_USER" -- test -r /var/ossec/logs/alerts/alerts.json || { echo 'aegissoc no puede leer las alertas Wazuh; reaplica scripts/40-wazuh.sh.' >&2; exit 1; }
curl --fail --silent --max-time 3 http://127.0.0.1:11434/api/tags >/dev/null || { echo 'Ollama no responde en 127.0.0.1:11434; inicia/revisa Ollama.' >&2; exit 1; }
[[ "$(curl --silent --output /dev/null --max-time 3 --write-out '%{http_code}' http://192.168.254.5:5000/aegissoc_monitor/check_mk/api/1.0/domain-types/host/collections/all)" =~ ^(200|401|403)$ ]] || {
  echo 'No se alcanza la API REST de Checkmk en 192.168.254.5:5000/aegissoc_monitor. Confirma el bind de Apache, el sitio y la ruta API.' >&2; exit 1;
}
ss -lun | grep -Eq '(:514[[:space:]]|:514$)' || { echo 'No se detecta listener UDP/514; ejecuta scripts/70-suricata-rsyslog.sh.' >&2; exit 1; }
install -d -o "$APP_USER" -g "$APP_USER" -m 0700 "$SECRET_DIR"

echo 'Este paso habilita lectores locales. No ejecuta acciones sobre pfSense, Wazuh o Checkmk.'
echo 'En Checkmk crea primero un usuario de automatización de solo lectura.'
read -r -p 'Usuario de automatización Checkmk: ' CHECKMK_USER
[[ -n "$CHECKMK_USER" ]] || { echo 'El usuario Checkmk es obligatorio.' >&2; exit 1; }
read -r -s -p 'Automation secret Checkmk: ' CHECKMK_PASSWORD
printf '\n'
[[ -n "$CHECKMK_PASSWORD" ]] || { echo 'El secreto Checkmk es obligatorio.' >&2; exit 1; }
CHECKMK_API='http://192.168.254.5:5000/aegissoc_monitor/check_mk/api/1.0/domain-types/host/collections/all'
CHECKMK_CURL_CONFIG="$(mktemp /run/aegissoc-checkmk-curl.XXXXXX)"
trap 'rm -f "${CHECKMK_CURL_CONFIG:-}"; unset CHECKMK_PASSWORD 2>/dev/null || true' EXIT
chmod 0600 "$CHECKMK_CURL_CONFIG"
CHECKMK_HEADER="Authorization: Bearer ${CHECKMK_USER} ${CHECKMK_PASSWORD}"
CHECKMK_HEADER_ESCAPED="$(printf '%s' "$CHECKMK_HEADER" | sed 's/\\/\\\\/g; s/"/\\"/g')"
printf 'header = "%s"\n' "$CHECKMK_HEADER_ESCAPED" > "$CHECKMK_CURL_CONFIG"
CHECKMK_AUTH_STATUS="$(curl --config "$CHECKMK_CURL_CONFIG" --silent --output /dev/null --max-time 5 --write-out '%{http_code}' "$CHECKMK_API" || true)"
rm -f "$CHECKMK_CURL_CONFIG"
unset CHECKMK_HEADER CHECKMK_HEADER_ESCAPED
if [[ "$CHECKMK_AUTH_STATUS" != 200 ]]; then
  unset CHECKMK_PASSWORD
  echo "Checkmk respondió HTTP ${CHECKMK_AUTH_STATUS:-sin respuesta} con esas credenciales. No se habilitaron conectores; verifica el usuario automation, su secret y permisos REST de solo lectura." >&2
  exit 1
fi
printf '%s\n%s\n' "$CHECKMK_USER" "$CHECKMK_PASSWORD" > "$CHECKMK_SECRET"
chown "$APP_USER:$APP_USER" "$CHECKMK_SECRET"
chmod 0600 "$CHECKMK_SECRET"
unset CHECKMK_PASSWORD

runuser -u postgres -- psql -d aegissoc -v ON_ERROR_STOP=1 <<'SQL'
UPDATE integration_config
SET endpoint='udp://192.168.254.5:514', enabled=true, health='unknown', last_error=NULL, updated_at=now()
WHERE type='pfsense-suricata';
UPDATE integration_config
SET endpoint='https://127.0.0.1:55000', enabled=true, health='unknown', last_error=NULL,
    config=config || '{"logFile":"/var/ossec/logs/alerts/alerts.json","minimumLevel":3}'::jsonb,
    updated_at=now()
WHERE type='wazuh';
UPDATE integration_config
SET endpoint='http://192.168.254.5:5000/aegissoc_monitor/check_mk/api/1.0', enabled=true,
    health='unknown', last_error=NULL, secret_ref='file:/home/aegissoc/secrets/integrations/checkmk-api',
    config=config || '{"verifyTls":true,"pollSeconds":15}'::jsonb, updated_at=now()
WHERE type='checkmk';
UPDATE integration_config
SET endpoint='http://127.0.0.1:11434', enabled=true, health='unknown', last_error=NULL, updated_at=now()
WHERE type='ollama';
UPDATE correlation_rule SET enabled=true, updated_at=now()
WHERE rule_key IN ('SURICATA_HIGH_ALERT','PFSENSE_BLOCK_BURST','WAZUH_SURICATA_SAME_ASSET','WAZUH_INTEGRITY_AUTH_FAILURE','CHECKMK_SECURITY_DOWNTIME','WAZUH_HIGH_SEVERITY','WAZUH_AUTH_FAILURE_BURST','WAZUH_FILE_INTEGRITY_CHANGE','WAZUH_MALWARE_ROOTKIT','WAZUH_PRIVILEGE_ESCALATION','CHECKMK_HOST_DOWN','CHECKMK_SERVICE_CRITICAL','CHECKMK_MULTI_SERVICE_DEGRADED','VMWARE_VM_POWERED_OFF');
SQL

read -r -p '¿Configurar también VMware vCenter/ESXi? [s/N]: ' VMWARE_ANSWER
if [[ "$VMWARE_ANSWER" =~ ^[sS]$ ]]; then
  read -r -p 'URL base HTTPS de vCenter, por ejemplo https://vcenter.lab: ' VMWARE_ENDPOINT
  read -r -p 'Usuario de solo lectura VMware: ' VMWARE_USER
  read -r -s -p 'Contraseña VMware: ' VMWARE_PASSWORD
  printf '\n'
  [[ "$VMWARE_ENDPOINT" == https://* && -n "$VMWARE_USER" && -n "$VMWARE_PASSWORD" ]] || { echo 'URL HTTPS y credenciales VMware requeridas.' >&2; exit 1; }
  printf '%s\n%s\n' "$VMWARE_USER" "$VMWARE_PASSWORD" > "$VMWARE_SECRET"
  chown "$APP_USER:$APP_USER" "$VMWARE_SECRET"
  chmod 0600 "$VMWARE_SECRET"
  unset VMWARE_PASSWORD
  runuser -u postgres -- psql -d aegissoc -v ON_ERROR_STOP=1 -v endpoint="$VMWARE_ENDPOINT" <<'SQL'
UPDATE integration_config
SET endpoint=:'endpoint', enabled=true, health='unknown',
    secret_ref='file:/home/aegissoc/secrets/integrations/vmware-api',
    last_error=NULL,
    config=config || '{"verifyTls":true}'::jsonb, updated_at=now()
WHERE type='vmware';
SQL
else
  runuser -u postgres -- psql -d aegissoc -v ON_ERROR_STOP=1 <<'SQL'
UPDATE integration_config
SET endpoint=NULL, enabled=false, health='unknown', last_error=NULL, secret_ref=NULL, updated_at=now()
WHERE type='vmware';
SQL
fi

systemctl restart aegissoc-api
echo 'Conectores locales habilitados. Espera hasta 30 segundos y revisa Dashboard > fuentes.'
echo 'Para verificar recolección Suricata, debe haber EVE JSON nuevo en el syslog del pfSense.'
echo 'No se habilitó VMware salvo que se haya configurado aquí.'
