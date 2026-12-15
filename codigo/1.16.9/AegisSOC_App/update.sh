#!/usr/bin/env bash
set -Eeuo pipefail

APP_USER=aegissoc
APP_HOME=/home/aegissoc
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"

[[ ${EUID} -eq 0 ]] || { echo 'Ejecuta con sudo: sudo bash update.sh' >&2; exit 1; }
grep -q 'CentOS Stream release 10' /etc/centos-release || { echo 'Requiere CentOS Stream 10.' >&2; exit 1; }
id "$APP_USER" >/dev/null 2>&1 || { echo "No existe el usuario ${APP_USER}." >&2; exit 1; }
[[ -s "$APP_HOME/app.env" ]] || { echo "Falta ${APP_HOME}/app.env; no parece una instalación existente." >&2; exit 1; }
[[ -f "$SCRIPT_DIR/database/004_collectors_and_correlation.sql" ]] || { echo 'No encuentro la migración 004 en este paquete.' >&2; exit 1; }
[[ -f "$SCRIPT_DIR/database/005_integration_diagnostics.sql" ]] || { echo 'No encuentro la migración 005 en este paquete.' >&2; exit 1; }
[[ -f "$SCRIPT_DIR/database/006_asset_provenance.sql" ]] || { echo 'No encuentro la migración 006 en este paquete.' >&2; exit 1; }
[[ -f "$SCRIPT_DIR/database/007_inventory_and_checkmk_severity.sql" ]] || { echo 'No encuentro la migración 007 en este paquete.' >&2; exit 1; }
[[ -f "$SCRIPT_DIR/database/008_ai_ad_hoc_analysis.sql" ]] || { echo 'No encuentro la migración 008 en este paquete.' >&2; exit 1; }
[[ -f "$SCRIPT_DIR/database/009_expanded_incident_rules.sql" ]] || { echo 'No encuentro la migración 009 en este paquete.' >&2; exit 1; }
[[ -f "$SCRIPT_DIR/database/010_operator_experience.sql" ]] || { echo 'Falta la migración 010.' >&2; exit 1; }
command -v pg_dump >/dev/null && command -v dotnet >/dev/null && command -v node >/dev/null || {
  echo 'Faltan PostgreSQL, .NET SDK o Node; este actualizador no instala dependencias del sistema.' >&2
  exit 1
}

BACKUP_DIR="$APP_HOME/backups"
install -d -o root -g root -m 0700 "$BACKUP_DIR"
BACKUP_FILE="$BACKUP_DIR/aegissoc_pre_update_$(date +%Y%m%d_%H%M%S).dump"
echo "[1/4] Respaldando PostgreSQL en ${BACKUP_FILE}…"
runuser -u postgres -- pg_dump -Fc -d aegissoc > "$BACKUP_FILE"
chmod 0600 "$BACKUP_FILE"

echo '[2/4] Preparando frontend antes de reiniciar servicios…'
AEGISSOC_FRONTEND_BUILD_ONLY=true bash "$SCRIPT_DIR/install-frontend.sh"
PREVIOUS_API=""
if [[ -L "$APP_HOME/publish" ]]; then PREVIOUS_API="$(readlink -f "$APP_HOME/publish")"; fi
PREVIOUS_WEB=""
if [[ -L /usr/share/nginx/aegissoc ]]; then PREVIOUS_WEB="$(readlink -f /usr/share/nginx/aegissoc)"; fi
rollback_update(){
 if [[ -n "$PREVIOUS_API" && -d "$PREVIOUS_API" && -L "$APP_HOME/publish" ]]; then ln -sfn "$PREVIOUS_API" "$APP_HOME/publish.rollback"; mv -Tf "$APP_HOME/publish.rollback" "$APP_HOME/publish"; systemctl restart aegissoc-api || true; fi
 if [[ -n "$PREVIOUS_WEB" && -d "$PREVIOUS_WEB" && -L /usr/share/nginx/aegissoc ]]; then ln -sfn "$PREVIOUS_WEB" /usr/share/nginx/aegissoc.rollback; mv -Tf /usr/share/nginx/aegissoc.rollback /usr/share/nginx/aegissoc; systemctl reload nginx || true; fi
 echo "Actualización incompleta. Se intentó restaurar la publicación previa; respaldo de base: $BACKUP_FILE" >&2
}
trap rollback_update ERR
echo '[3/4] Compilando API, aplicando migraciones una vez y activando…'
bash "$SCRIPT_DIR/install-api.sh"
PREVIOUS_API="$(readlink -f "$APP_HOME/releases/api/previous" 2>/dev/null || true)"
echo '[4/4] Activando el frontend preparado…'
AEGISSOC_FRONTEND_SKIP_BUILD=true bash "$SCRIPT_DIR/install-frontend.sh"
PREVIOUS_WEB="$(readlink -f /usr/share/nginx/aegissoc-releases/previous 2>/dev/null || true)"

echo 'Comprobaciones finales:'
curl --fail --show-error --max-time 10 http://127.0.0.1:8080/health
echo
curl --fail --silent --show-error --insecure --max-time 10 https://127.0.0.1/ >/dev/null
systemctl is-active --quiet aegissoc-api nginx
trap - ERR
printf 'Actualización completada. Respaldo: %s\n' "$BACKUP_FILE"
printf 'Consola: https://aegissoc.test/\n'
printf 'La actualización no instala ni reinicia PostgreSQL, Wazuh, Checkmk, Ollama o pfSense/Suricata.\n'
