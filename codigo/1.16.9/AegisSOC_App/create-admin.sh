#!/usr/bin/env bash
set -Eeuo pipefail
APP_HOME=/home/aegissoc
APP_ENV="$APP_HOME/app.env"
[[ ${EUID} -eq 0 ]] || { echo 'Ejecuta con sudo: sudo bash create-admin.sh' >&2; exit 1; }
[[ -s "$APP_ENV" && -s "$APP_HOME/publish/AegisSoc.Api.dll" ]] || { echo 'Instala primero la API.' >&2; exit 1; }
DB_PASSWORD="$(sed -n 's/^POSTGRES_PASSWORD=//p' "$APP_ENV" | head -n1)"
[[ -n "$DB_PASSWORD" ]] || { echo 'No se encontró POSTGRES_PASSWORD en app.env.' >&2; exit 1; }
runuser -u aegissoc -- env POSTGRES_HOST=127.0.0.1 POSTGRES_DB=aegissoc POSTGRES_USER=aegissoc POSTGRES_PASSWORD="$DB_PASSWORD" \
  dotnet "$APP_HOME/publish/AegisSoc.Api.dll" bootstrap-admin
unset DB_PASSWORD
