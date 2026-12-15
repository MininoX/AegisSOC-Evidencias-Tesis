#!/usr/bin/env bash
set -Eeuo pipefail
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
source "${SCRIPT_DIR}/common.sh"
require_root
require_centos_stream10
ensure_app_user

DB_PASSWORD="${POSTGRES_PASSWORD:-}"
if [[ -z "${DB_PASSWORD}" ]]; then
  read -r -s -p "Contraseña PostgreSQL para aegissoc: " DB_PASSWORD
  printf '\n'
fi
[[ ${#DB_PASSWORD} -ge 20 ]] || { echo "Usa una contraseña de al menos 20 caracteres." >&2; exit 1; }

if [[ ! -s /var/lib/pgsql/data/PG_VERSION ]]; then
  postgresql-setup --initdb
fi
dnf -y install postgresql-contrib
systemctl enable --now postgresql
runuser -u postgres -- psql -v ON_ERROR_STOP=1 -v db_password="${DB_PASSWORD}" <<'SQL'
SELECT format('CREATE ROLE aegissoc LOGIN PASSWORD %L', :'db_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'aegissoc')\gexec
ALTER ROLE aegissoc PASSWORD :'db_password';
SELECT format('CREATE DATABASE aegissoc OWNER aegissoc')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'aegissoc')\gexec
ALTER DATABASE aegissoc OWNER TO aegissoc;
SQL

# Restrict PostgreSQL to loopback and require SCRAM for local TCP connections.
# pg_hba.conf uses the first matching rule. Put these loopback rules first so
# CentOS defaults such as `ident` cannot shadow the password-auth rules.
PG_HBA=/var/lib/pgsql/data/pg_hba.conf
PG_HBA_TMP="$(mktemp)"
{
  printf 'host all all 127.0.0.1/32 scram-sha-256\n'
  printf 'host all all ::1/128 scram-sha-256\n'
  awk '!/^host[[:space:]]+all[[:space:]]+all[[:space:]]+(127\.0\.0\.1\/32|::1\/128)[[:space:]]+/' "${PG_HBA}"
} > "${PG_HBA_TMP}"
install -o postgres -g postgres -m 0600 "${PG_HBA_TMP}" "${PG_HBA}"
rm -f "${PG_HBA_TMP}"
sed -i "s/^#\?listen_addresses[[:space:]]*=.*/listen_addresses = '127.0.0.1'/" /var/lib/pgsql/data/postgresql.conf
systemctl restart postgresql

install -d -o "${APP_USER}" -g "${APP_USER}" -m 0750 "${APP_HOME}/db"
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
if [[ -f "${SCRIPT_DIR}/001_init.sql" ]]; then
  install -o "${APP_USER}" -g "${APP_USER}" -m 0640 "${SCRIPT_DIR}/001_init.sql" "${APP_HOME}/db/001_init.sql"
  runuser -u postgres -- psql -d aegissoc -v ON_ERROR_STOP=1 < "${APP_HOME}/db/001_init.sql"
fi

# Write application environment while preserving unrelated existing values.
ENV_TMP="$(mktemp)"
if [[ -f "${APP_ENV}" ]]; then cp "${APP_ENV}" "${ENV_TMP}"; fi
for key in POSTGRES_HOST POSTGRES_DB POSTGRES_USER POSTGRES_PASSWORD ASPNETCORE_ENVIRONMENT ASPNETCORE_URLS OLLAMA_BASE_URL OLLAMA_MODEL; do
  sed -i "/^${key}=/d" "${ENV_TMP}"
done
{
  printf 'POSTGRES_HOST=127.0.0.1\nPOSTGRES_DB=aegissoc\nPOSTGRES_USER=aegissoc\n'
  printf 'POSTGRES_PASSWORD=%s\n' "${DB_PASSWORD}"
  printf 'ASPNETCORE_ENVIRONMENT=Production\nASPNETCORE_URLS=http://127.0.0.1:8080\nOLLAMA_BASE_URL=http://127.0.0.1:11434\n'
  printf 'OLLAMA_MODEL=%s\n' "${OLLAMA_MODEL:-qwen3:4b-instruct-2507-q4_K_M}"
} >> "${ENV_TMP}"
install -o "${APP_USER}" -g "${APP_USER}" -m 0640 "${ENV_TMP}" "${APP_ENV}"
rm -f "${ENV_TMP}"
unset DB_PASSWORD

log "PostgreSQL listo; escucha solo en loopback. Base: aegissoc"
pg_isready -h 127.0.0.1 -d aegissoc
