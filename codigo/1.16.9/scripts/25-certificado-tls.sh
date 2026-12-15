#!/usr/bin/env bash
set -Eeuo pipefail
source "$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/common.sh"
require_root
require_centos_stream10

CERT=/etc/pki/tls/certs/aegissoc.test.crt
KEY=/etc/pki/tls/private/aegissoc.test.key
install -d -m 0755 "$(dirname -- "${CERT}")"
install -d -m 0700 "$(dirname -- "${KEY}")"
if [[ ! -s "${CERT}" || ! -s "${KEY}" ]]; then
  openssl req -x509 -newkey rsa:3072 -sha256 -nodes -days 365 \
    -keyout "${KEY}" -out "${CERT}" \
    -subj "/CN=${LAB_HOST}" \
    -addext "subjectAltName=DNS:${LAB_HOST},IP:${LAB_IP}"
  chmod 0600 "${KEY}"
  chmod 0644 "${CERT}"
fi
restorecon -v "${CERT}" "${KEY}" || true
openssl x509 -in "${CERT}" -noout -subject -issuer -dates -ext subjectAltName
printf '\nCertificado creado. Copia solo el CRT al equipo administrador y confíalo para el laboratorio.\n'
printf 'La llave privada debe permanecer en %s.\n' "${KEY}"
