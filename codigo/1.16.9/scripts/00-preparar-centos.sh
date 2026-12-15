#!/usr/bin/env bash
set -Eeuo pipefail
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
source "${SCRIPT_DIR}/common.sh"
require_root
require_centos_stream10

log "Ajustando hostname y resolución local"
hostnamectl set-hostname "${LAB_HOST}"
if ! grep -qE '^[[:space:]]*192\.168\.254\.5[[:space:]].*\baegissoc\.test\b' /etc/hosts; then
  printf '%s %s aegissoc\n' "${LAB_IP}" "${LAB_HOST}" >> /etc/hosts
fi

log "Actualizando sistema e instalando herramientas base"
dnf -y update
dnf -y install https://dl.fedoraproject.org/pub/epel/epel-release-latest-10.noarch.rpm
dnf -y install curl wget git jq vim-enhanced firewalld chrony rsync \
  nginx postgresql-server postgresql nodejs npm dotnet-sdk-10.0 \
  policycoreutils-python-utils tcpdump bind-utils tar gzip zstd openssl

# Angular 21 needs a supported Node.js runtime. Some CentOS mirrors may ship an
# older Node version, so add the official NodeSource 22.x RPM repository only
# when the distro package does not meet Angular's minimum.
NODE_VERSION="$(node -p 'process.versions.node')"
if ! NODE_VERSION="${NODE_VERSION}" node -e 'const [a,b]=process.env.NODE_VERSION.split(".").map(Number);if(!((a===20&&b>=19)||(a===22&&b>=12)||a===24))process.exit(1)'; then
  log "Node ${NODE_VERSION} no cumple Angular 21; configurando NodeSource 22.x"
  curl -fsSL https://rpm.nodesource.com/setup_22.x | bash -
  dnf -y install nodejs
fi

ensure_app_user
if [[ ! -d "${APP_HOME}/.git" ]]; then
  runuser -u "${APP_USER}" -- git -C "${APP_HOME}" init
fi
cat > "${APP_HOME}/.gitignore" <<'GITIGNORE'
app.env
secrets/
backups/
*.pem
*.key
GITIGNORE
chown "${APP_USER}:${APP_USER}" "${APP_HOME}/.gitignore"
chmod 0640 "${APP_HOME}/.gitignore"

log "Activando servicios base y firewalld"
systemctl enable --now chronyd nginx
ensure_firewalld

log "Abriendo los puertos externos requeridos, limitados a la LAN; Syslog solo desde pfSense"
for port in 22 443 5000 5601 11434; do
  allow_lab_tcp_port "${port}"
done
allow_pfsense_udp_port 514
firewall-cmd --reload

log "Verificación"
hostnamectl
ip -br address
ip route
firewall-cmd --list-all
