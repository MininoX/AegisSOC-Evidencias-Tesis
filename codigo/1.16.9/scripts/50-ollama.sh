#!/usr/bin/env bash
set -Eeuo pipefail
source "$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/common.sh"
require_root
require_centos_stream10

# Installs the official Linux build and systemd unit.
curl -fsSL https://ollama.com/install.sh | sh

# Expose the API to the laboratory LAN. The firewall rule below limits clients
# to 192.168.254.0/24; Ollama's HTTP API does not provide authentication.
install -d -m 0755 /etc/systemd/system/ollama.service.d
cat > /etc/systemd/system/ollama.service.d/override.conf <<'OVERRIDE'
[Service]
Environment="OLLAMA_HOST=0.0.0.0:11434"
OVERRIDE
systemctl daemon-reload
systemctl enable --now ollama
systemctl restart ollama
allow_lab_tcp_port 11434
firewall-cmd --reload

MODEL="${OLLAMA_MODEL:-qwen3:4b-instruct-2507-q4_K_M}"
sudo -u "${APP_USER}" ollama pull "${MODEL}"
if [[ -f "${APP_ENV}" ]]; then
  sed -i '/^OLLAMA_MODEL=/d' "${APP_ENV}"
  printf 'OLLAMA_MODEL=%s\n' "${MODEL}" >> "${APP_ENV}"
  chown "${APP_USER}:${APP_USER}" "${APP_ENV}"
  chmod 0640 "${APP_ENV}"
  if systemctl cat aegissoc-api.service >/dev/null 2>&1; then
    systemctl restart aegissoc-api
  fi
fi
ollama list
systemctl --no-pager --full status ollama
printf '\nOllama API para la LAN: http://%s:11434/api/tags\n' "${LAB_IP}"
printf 'API sin autenticación; el firewall limita el acceso a 192.168.254.0/24.\n'
