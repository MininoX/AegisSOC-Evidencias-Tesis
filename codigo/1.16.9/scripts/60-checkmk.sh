#!/usr/bin/env bash
set -Eeuo pipefail
source "$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/common.sh"
require_root
require_centos_stream10

# Checkmk's official download endpoint/package names can change. Download the
# exact RPM build already validated in this lab into /root/checkmk-rpm first.
RPM_FILE="${CHECKMK_RPM:-/root/checkmk-rpm/check-mk-community-2.5.0p17-el10-38.x86_64.rpm}"
[[ -s "${RPM_FILE}" ]] || {
  echo "No encuentro ${RPM_FILE}. Descarga el RPM Community 2.5.0p17 para EL10 x86_64 desde Checkmk y vuelve a ejecutar." >&2
  exit 1
}
dnf -y install https://dl.fedoraproject.org/pub/epel/epel-release-latest-10.noarch.rpm wget curl tar
# Install the supplied RPM with dependencies resolved from enabled repositories.
dnf -y install "${RPM_FILE}"

SITE="${CHECKMK_SITE:-aegissoc_monitor}"
if [[ ! "${SITE}" =~ ^[A-Za-z][A-Za-z0-9_]{0,15}$ ]]; then
  echo "Nombre de sitio Checkmk inválido: ${SITE}. Usa 1-16 caracteres: letras, números y guion bajo; debe comenzar con letra." >&2
  exit 1
fi
if ! omd sites | awk '{print $1}' | grep -qx "${SITE}"; then
  omd create "${SITE}"
fi
# Bind to the VM's LAN address so Checkmk redirects browsers to a usable URL.
# 0.0.0.0 is only a wildcard bind address and must not be advertised to clients.
omd config "${SITE}" set APACHE_TCP_ADDR "${LAB_IP}"
omd config "${SITE}" set APACHE_TCP_PORT 5000
omd update-apache-config "${SITE}"
omd start "${SITE}"
allow_lab_tcp_port 5000
firewall-cmd --reload
omd status "${SITE}"
omd version

printf 'Checkmk: http://%s:5000/%s/ (limita acceso al laboratorio; configura HTTPS antes de usar fuera de la red de prueba).\n' "${LAB_IP}" "${SITE}"
printf 'El firewall permite el puerto 5000 solo desde 192.168.254.0/24. Configura un usuario/token REST de solo lectura.\n'
