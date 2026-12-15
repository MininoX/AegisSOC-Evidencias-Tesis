#!/usr/bin/env bash
# Code-only rollback. Additive database migrations and new evidence are retained.
set -Eeuo pipefail
[[ $EUID -eq 0 && $# -eq 1 ]] || { echo 'Uso: sudo bash rollback.sh /home/aegissoc/backups/deploy-VERSION'; exit 1; }
BACKUP="$(readlink -f "$1")"
[[ "$BACKUP" == /home/aegissoc/backups/deploy-* && -s "$BACKUP/previous-api" && -s "$BACKUP/previous-web" ]]
API="$(cat "$BACKUP/previous-api")"
WEB="$(cat "$BACKUP/previous-web")"
[[ "$API" == /home/aegissoc/releases/api/* && "$WEB" == /usr/share/nginx/aegissoc-releases/* ]]
systemctl stop aegissoc-api
if [[ -d "$API" ]]; then
 ln -sfn "$API" /home/aegissoc/publish.rollback
 mv -Tf /home/aegissoc/publish.rollback /home/aegissoc/publish
fi
if [[ -d "$WEB" ]]; then
 ln -sfn "$WEB" /usr/share/nginx/aegissoc.rollback
 mv -Tf /usr/share/nginx/aegissoc.rollback /usr/share/nginx/aegissoc
fi
# Revoke tickets issued under a configurable/no-expiration policy before old code resumes.
runuser -u postgres -- psql -X -d aegissoc -v ON_ERROR_STOP=1 <<'SQL'
DO $$ BEGIN
 IF to_regclass('public.app_session') IS NOT NULL THEN
  UPDATE app_user SET session_version=session_version+1;
  DELETE FROM app_session;
 END IF;
END $$;
SQL
systemctl start aegissoc-api
nginx -t
systemctl reload nginx
for _ in {1..30}; do
 if curl -fsS --max-time 3 http://127.0.0.1:8080/health; then printf '\nCódigo anterior restaurado. La base se conserva.\n'; exit 0; fi
 sleep 1
done
exit 1
