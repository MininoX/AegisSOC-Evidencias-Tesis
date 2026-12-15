#!/usr/bin/env bash
set -Eeuo pipefail

readonly APP_USER="aegissoc"
readonly APP_HOME="/home/aegissoc"
readonly APP_ENV="${APP_HOME}/app.env"
readonly LAB_IP="192.168.254.5"
readonly LAB_HOST="aegissoc.test"

require_root() {
  if [[ ${EUID} -ne 0 ]]; then
    echo "Ejecuta con sudo: sudo $0" >&2
    exit 1
  fi
}

require_centos_stream10() {
  [[ -r /etc/centos-release ]] || { echo "No se detectó CentOS Stream." >&2; exit 1; }
  grep -Eq 'CentOS Stream release 10' /etc/centos-release || {
    echo "Este script requiere CentOS Stream 10." >&2
    exit 1
  }
  [[ $(uname -m) == x86_64 ]] || { echo "Se requiere arquitectura x86_64." >&2; exit 1; }
}

ensure_app_user() {
  if ! id "${APP_USER}" >/dev/null 2>&1; then
    useradd --create-home --home-dir "${APP_HOME}" --shell /bin/bash "${APP_USER}"
  fi
  install -d -o "${APP_USER}" -g "${APP_USER}" -m 0750 "${APP_HOME}"
  install -d -o "${APP_USER}" -g "${APP_USER}" -m 0750 \
    "${APP_HOME}/api" "${APP_HOME}/frontend" "${APP_HOME}/db" \
    "${APP_HOME}/nginx" "${APP_HOME}/secrets" "${APP_HOME}/backups" \
    "${APP_HOME}/publish" "${APP_HOME}/logs"
}

ensure_firewalld() {
  systemctl enable --now firewalld
}

allow_lab_tcp_port() {
  local port="$1"
  local rule="rule family=\"ipv4\" source address=\"192.168.254.0/24\" port port=\"${port}\" protocol=\"tcp\" accept"
  ensure_firewalld
  if ! firewall-cmd --permanent --query-rich-rule="${rule}" >/dev/null; then
    firewall-cmd --permanent --add-rich-rule="${rule}"
  fi
}

allow_pfsense_udp_port() {
  local port="$1"
  local rule="rule family=\"ipv4\" source address=\"192.168.254.1/32\" port port=\"${port}\" protocol=\"udp\" accept"
  ensure_firewalld
  if ! firewall-cmd --permanent --query-rich-rule="${rule}" >/dev/null; then
    firewall-cmd --permanent --add-rich-rule="${rule}"
  fi
}

log() { printf '\n[%s] %s\n' "$(date '+%F %T')" "$*"; }
