#!/usr/bin/env bash
set -Eeuo pipefail
source "$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/common.sh"
require_root

systemctl --no-pager --full status firewalld chronyd nginx postgresql aegissoc-api ollama wazuh-manager wazuh-indexer wazuh-dashboard || true
if command -v omd >/dev/null 2>&1; then
  omd version
  omd status aegissoc_monitor || true
fi
printf '\nPuertos en escucha:\n'
ss -lntup
printf '\nBase de datos:\n'
if command -v pg_isready >/dev/null 2>&1; then pg_isready -h 127.0.0.1 -d aegissoc || true; fi
printf '\nHealth check de AegisSOC (si Nginx/TLS ya está configurado):\n'
curl -sk --max-time 5 "https://${LAB_IP}/health" || true
printf '\nConsola: https://aegissoc.test/\n'
printf 'Los POST de eventos requieren sesión de administrador y token CSRF; no ejecutes el curl anónimo anterior.\n'
