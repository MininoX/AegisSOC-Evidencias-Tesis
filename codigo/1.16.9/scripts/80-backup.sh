#!/usr/bin/env bash
set -Eeuo pipefail
source "$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/common.sh"
require_root
require_centos_stream10

DEST="${1:-/var/backups/aegissoc}"
install -d -o postgres -g postgres -m 0700 "${DEST}"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
runuser -u postgres -- pg_dump --format=custom --file="${DEST}/aegissoc-${STAMP}.dump" aegissoc
chown postgres:postgres "${DEST}/aegissoc-${STAMP}.dump"
chmod 0600 "${DEST}/aegissoc-${STAMP}.dump"
printf 'Backup creado: %s\n' "${DEST}/aegissoc-${STAMP}.dump"
printf 'Copia el archivo fuera de esta VM y prueba restaurarlo en una base temporal.\n'
