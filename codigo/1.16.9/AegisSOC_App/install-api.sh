#!/usr/bin/env bash
set -Eeuo pipefail

APP_USER=aegissoc
APP_HOME=/home/aegissoc
APP_ENV="$APP_HOME/app.env"
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
API_SRC="$SCRIPT_DIR/api"
API_DST="$APP_HOME/api"

[[ ${EUID} -eq 0 ]] || { echo 'Ejecuta con sudo: sudo bash install-api.sh' >&2; exit 1; }
grep -q 'CentOS Stream release 10' /etc/centos-release || { echo 'Requiere CentOS Stream 10.' >&2; exit 1; }
id "$APP_USER" >/dev/null 2>&1 || { echo "No existe $APP_USER; ejecuta 00-preparar-centos.sh." >&2; exit 1; }
[[ -s "$APP_ENV" ]] || { echo "Falta $APP_ENV; ejecuta 10-postgresql.sh." >&2; exit 1; }
[[ -f "$API_SRC/AegisSoc.Api.csproj" && -f "$SCRIPT_DIR/database/002_security_and_admin.sql" && -f "$SCRIPT_DIR/database/003_seed_integrations_rules.sql" && -f "$SCRIPT_DIR/database/004_collectors_and_correlation.sql" && -f "$SCRIPT_DIR/database/005_integration_diagnostics.sql" && -f "$SCRIPT_DIR/database/006_asset_provenance.sql" && -f "$SCRIPT_DIR/database/007_inventory_and_checkmk_severity.sql" && -f "$SCRIPT_DIR/database/008_ai_ad_hoc_analysis.sql" && -f "$SCRIPT_DIR/database/009_expanded_incident_rules.sql" ]] || { echo 'Faltan los archivos de API o migraciones del paquete.' >&2; exit 1; }
[[ -f "$SCRIPT_DIR/database/010_operator_experience.sql" ]] || { echo 'Falta la migración 010.' >&2; exit 1; }
command -v dotnet >/dev/null || { echo '.NET SDK no está instalado.' >&2; exit 1; }

echo '[1/5] Preparando y compilando la API antes de migrar o reiniciar…'
RELEASES="$APP_HOME/releases/api"
RELEASE_ID="$(date +%Y%m%d_%H%M%S)_$$"
RELEASE="$RELEASES/$RELEASE_ID"
install -d -o "$APP_USER" -g "$APP_USER" -m 0750 "$API_DST" "$RELEASE" "$APP_HOME/logs" "$APP_HOME/secrets/dpkeys"
rsync -a --delete --exclude=obj/ --exclude=bin/ --exclude=.keys/ "$API_SRC/" "$API_DST/"
chown -R "$APP_USER:$APP_USER" "$API_DST" "$APP_HOME/secrets" "$APP_HOME/releases"
chmod 0700 "$APP_HOME/secrets" "$APP_HOME/secrets/dpkeys"
runuser -u "$APP_USER" -- dotnet publish "$API_DST/AegisSoc.Api.csproj" --configuration Release -p:RestoreLockedMode=true --output "$RELEASE"

echo '[2/5] Aplicando migraciones aditivas y plantillas sin sobrescribir personalizaciones…'
for migration in "$SCRIPT_DIR"/database/*.sql; do
 runuser -u postgres -- psql -d aegissoc -v ON_ERROR_STOP=1 < "$migration"
done

echo '[3/5] Activando la nueva publicación…'
if [[ -d "$APP_HOME/publish" && ! -L "$APP_HOME/publish" ]]; then
 mv "$APP_HOME/publish" "$RELEASES/legacy_$RELEASE_ID"
 ln -s "$RELEASES/legacy_$RELEASE_ID" "$APP_HOME/publish"
fi
PREVIOUS_RELEASE="$(readlink -f "$APP_HOME/publish" 2>/dev/null || true)"
if [[ -n "$PREVIOUS_RELEASE" && -d "$PREVIOUS_RELEASE" ]]; then ln -sfn "$PREVIOUS_RELEASE" "$RELEASES/previous"; fi
ln -sfn "$RELEASE" "$APP_HOME/publish.next"
mv -Tf "$APP_HOME/publish.next" "$APP_HOME/publish"
rollback_api(){
 if [[ -n "$PREVIOUS_RELEASE" && -d "$PREVIOUS_RELEASE" ]]; then
  ln -sfn "$PREVIOUS_RELEASE" "$APP_HOME/publish.rollback"
  mv -Tf "$APP_HOME/publish.rollback" "$APP_HOME/publish"
  systemctl restart aegissoc-api || true
  echo "Se restauró la API anterior: $PREVIOUS_RELEASE" >&2
 fi
}
trap rollback_api ERR

echo '[4/5] Instalando el servicio systemd…'
cat > /etc/systemd/system/aegissoc-api.service <<EOF
[Unit]
Description=AegisSOC ASP.NET Core API
After=network-online.target postgresql.service
Wants=network-online.target

[Service]
Type=simple
User=$APP_USER
Group=$APP_USER
WorkingDirectory=$APP_HOME/publish
EnvironmentFile=$APP_ENV
Environment=AEGISSOC_KEYRING=$APP_HOME/secrets/dpkeys
ExecStart=/usr/bin/dotnet $APP_HOME/publish/AegisSoc.Api.dll
Restart=on-failure
RestartSec=5
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=strict
ProtectHome=false
ReadWritePaths=$APP_HOME/logs $APP_HOME/secrets/dpkeys

[Install]
WantedBy=multi-user.target
EOF
chmod 0644 /etc/systemd/system/aegissoc-api.service
restorecon -Rv "$API_DST" "$APP_HOME/publish" "$APP_HOME/secrets" /etc/systemd/system/aegissoc-api.service >/dev/null || true
systemctl daemon-reload
systemctl enable --now aegissoc-api
systemctl restart aegissoc-api

echo '[5/5] Comprobando disponibilidad local…'
for _ in {1..20}; do
  if curl --fail --silent http://127.0.0.1:8080/health >/dev/null; then break; fi
  sleep 2
done
curl --fail --show-error http://127.0.0.1:8080/health
trap - ERR
echo
echo 'API instalada. Luego crea el administrador inicial con: sudo bash create-admin.sh'
