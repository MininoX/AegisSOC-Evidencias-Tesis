#!/usr/bin/env bash
# Activate a prebuilt, verified release on the existing native CentOS installation.
set -Eeuo pipefail
umask 077
[[ $EUID -eq 0 ]] || { echo 'Ejecuta con sudo.' >&2; exit 1; }
ROOT="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT"
ID="$(cat VERSION)"
[[ "$ID" =~ ^[a-zA-Z0-9][a-zA-Z0-9._-]*$ ]] || { echo "Identificador de publicación no válido." >&2; exit 1; }
[[ -r /etc/centos-release ]] && grep -q 'CentOS Stream release 10' /etc/centos-release
exec 9>/run/lock/aegissoc-deploy.lock
flock -n 9 || { echo 'Ya hay un despliegue activo.' >&2; exit 1; }
sha256sum --check SHA256SUMS >/dev/null
[[ -s api/AegisSoc.Api.dll && -s web/index.html && -s database/013_analysis_titles.sql && -s database/014_soc_operator.sql && -s database/015_ai_operator_audit_connections.sql && -s database/016_ai_job_cancellation.sql && -s api/Branding/logo_color.png && -s web/logo_color.png && -s web/logo_blanco.png ]]
[[ -s /home/aegissoc/app.env && -d /home/aegissoc/publish && -d /usr/share/nginx/aegissoc ]]
[[ ! -e /home/aegissoc/releases/api/$ID && ! -e /usr/share/nginx/aegissoc-releases/$ID ]]
MIGRATION_FROM="${AEGISSOC_MIGRATION_FROM:-2}"
[[ "$MIGRATION_FROM" =~ ^[0-9]{1,3}$ ]] || { echo 'Migración inicial no válida.' >&2; exit 1; }
nginx -t
systemctl is-active --quiet aegissoc-api nginx
runuser -u postgres -- psql -X -d aegissoc -v ON_ERROR_STOP=1 -Atc 'SELECT 1' >/dev/null
python3 - <<'PY'
from pathlib import Path
values=dict(line.split('=',1) for line in Path('/home/aegissoc/app.env').read_text().splitlines() if '=' in line and not line.lstrip().startswith('#'))
assert values.get('POSTGRES_DB','').strip('"\'')=='aegissoc', 'Base productiva inesperada'
assert values.get('POSTGRES_HOST','127.0.0.1').strip('"\'') in ('127.0.0.1','localhost','::1'), 'PostgreSQL debe estar en esta VM'
assert values.get('ASPNETCORE_ENVIRONMENT','Production').strip('"\'')=='Production'
PY
API=/home/aegissoc/releases/api/$ID
WEB=/usr/share/nginx/aegissoc-releases/$ID
BACKUP=/home/aegissoc/backups/deploy-$ID
install -d -m 0700 "$BACKUP"
install -d -o root -g aegissoc -m 0750 /home/aegissoc/releases /home/aegissoc/releases/api "$API"
install -d -o root -g root -m 0755 /usr/share/nginx/aegissoc-releases "$WEB"
cp -a api/. "$API/"
chown -R root:aegissoc "$API"
find "$API" -type d -exec chmod 0750 {} +
find "$API" -type f -exec chmod 0640 {} +
cp -a web/. "$WEB/"
chown -R root:root "$WEB"
find "$WEB" -type d -exec chmod 0755 {} +
find "$WEB" -type f -exec chmod 0644 {} +
restorecon -R "$API" "$WEB"
# Keep immutable instructions with the backup; never copy development env/secrets.
cp rollback.sh "$BACKUP/rollback.sh"
cp VERSION "$BACKUP/VERSION"
cp -a /home/aegissoc/app.env "$BACKUP/app.env"
cp -a /home/aegissoc/secrets/dpkeys "$BACKUP/dpkeys"
cp -a /etc/systemd/system/aegissoc-api.service "$BACKUP/api.service"
cp -a /etc/nginx/conf.d/aegissoc.conf "$BACKUP/nginx.conf"
chmod 0600 "$BACKUP/app.env"
if [[ -L /home/aegissoc/publish ]]; then readlink -f /home/aegissoc/publish > "$BACKUP/previous-api"; else echo "/home/aegissoc/releases/api/legacy-$ID" > "$BACKUP/previous-api"; fi
if [[ -L /usr/share/nginx/aegissoc ]]; then readlink -f /usr/share/nginx/aegissoc > "$BACKUP/previous-web"; else echo "/usr/share/nginx/aegissoc-releases/legacy-$ID" > "$BACKUP/previous-web"; fi
rollback_on_error(){
 local code=$?
 trap - ERR
 echo "Despliegue incompleto; revirtiendo código. Respaldo: $BACKUP" >&2
 bash "$BACKUP/rollback.sh" "$BACKUP" || echo 'Revisa el servicio y el respaldo manualmente.' >&2
 exit "$code"
}
trap rollback_on_error ERR
systemctl stop aegissoc-api
runuser -u postgres -- pg_dump -Fc -d aegissoc > "$BACKUP/database.dump"
pg_restore --list "$BACKUP/database.dump" > "$BACKUP/database.contents"
runuser -u postgres -- psql -X -At -d aegissoc -v ON_ERROR_STOP=1 > "$BACKUP/network-checkpoint.json" <<'SQL'
SELECT row_to_json(c) FROM integration_checkpoint c JOIN integration_config i ON i.id=c.integration_id WHERE i.type='pfsense-suricata';
SQL
for migration in database/*.sql; do
 migration_name="${migration##*/}"
 migration_number="${migration_name%%_*}"
 (( 10#$migration_number >= 10#$MIGRATION_FROM )) || continue
 runuser -u postgres -- psql -X -d aegissoc -v ON_ERROR_STOP=1 < "$migration"
done
# Replay is an explicit recovery operation, not part of routine deployment.
if [[ "${AEGISSOC_REPLAY_NETWORK:-0}" == 1 ]]; then
runuser -u postgres -- psql -X -d aegissoc -v ON_ERROR_STOP=1 <<'SQL'
UPDATE integration_checkpoint c SET byte_offset=0,updated_at=now()
FROM integration_config i WHERE i.id=c.integration_id AND i.type='pfsense-suricata';
SQL
fi
if [[ ! -L /home/aegissoc/publish ]]; then mv /home/aegissoc/publish "/home/aegissoc/releases/api/legacy-$ID"; fi
ln -s "$API" /home/aegissoc/publish.next
mv -Tf /home/aegissoc/publish.next /home/aegissoc/publish
restorecon -h /home/aegissoc/publish
systemctl start aegissoc-api
healthy=false
for _ in {1..30}; do
 if curl --fail --silent --max-time 3 http://127.0.0.1:8080/health > "$BACKUP/health.json"; then healthy=true; break; fi
 sleep 1
done
[[ "$healthy" == true ]]
if [[ ! -L /usr/share/nginx/aegissoc ]]; then mv /usr/share/nginx/aegissoc "/usr/share/nginx/aegissoc-releases/legacy-$ID"; fi
ln -s "$WEB" /usr/share/nginx/aegissoc.next
mv -Tf /usr/share/nginx/aegissoc.next /usr/share/nginx/aegissoc
restorecon -h /usr/share/nginx/aegissoc
nginx -t
systemctl reload nginx
systemctl is-active --quiet aegissoc-api nginx
# Check the configured certificate directly; no TLS verification bypass.
curl --fail --silent --show-error --cacert /etc/pki/tls/certs/aegissoc.test.crt --resolve aegissoc.test:443:127.0.0.1 https://aegissoc.test/ > "$BACKUP/served-index.html"
cmp web/index.html "$BACKUP/served-index.html"
trap - ERR
printf 'DESPLIEGUE OK: %s\nRespaldo y reversión: %s\n' "$ID" "$BACKUP"
