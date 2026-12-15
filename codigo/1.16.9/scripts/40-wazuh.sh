#!/usr/bin/env bash
set -Eeuo pipefail
source "$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/common.sh"
require_root
require_centos_stream10

INSTALLER=/root/wazuh-install.sh
WAZUH_PACKAGES=(wazuh-manager wazuh-indexer wazuh-dashboard)
installed_count=0
for package in "${WAZUH_PACKAGES[@]}"; do
  if rpm -q "${package}" >/dev/null 2>&1; then
    ((installed_count += 1))
  fi
done

if (( installed_count > 0 && installed_count < ${#WAZUH_PACKAGES[@]} )); then
  echo "Instalación parcial de Wazuh detectada (${installed_count}/${#WAZUH_PACKAGES[@]} paquetes)." >&2
  echo "No se volverá a ejecutar el asistente automáticamente para evitar una reinstalación sobre componentes incompletos." >&2
  echo "Revisa /var/log/wazuh-install.log y el estado de los paquetes antes de limpiar o continuar." >&2
  exit 1
fi

if (( installed_count == 0 )); then
  curl -fsSLo "${INSTALLER}" https://packages.wazuh.com/4.14/wazuh-install.sh
  chmod 0700 "${INSTALLER}"
  # Nginx already owns 443 for the AegisSOC application. Configure Wazuh's
  # dashboard port during installation; changing it afterward is too late.
  "${INSTALLER}" -a -p 5601
fi

# Keep the dashboard off port 443, reserved for the AegisSOC/Nginx front end.
DASH_CONF=/etc/wazuh-dashboard/opensearch_dashboards.yml
if [[ -f "${DASH_CONF}" ]]; then
  if grep -q '^server.port:' "${DASH_CONF}"; then
    sed -i 's/^server.port:.*/server.port: 5601/' "${DASH_CONF}"
  else
    printf '\nserver.port: 5601\n' >> "${DASH_CONF}"
  fi
  if grep -q '^server.host:' "${DASH_CONF}"; then
    sed -i 's/^server.host:.*/server.host: 0.0.0.0/' "${DASH_CONF}"
  else
    printf 'server.host: 0.0.0.0\n' >> "${DASH_CONF}"
  fi
fi
systemctl enable --now wazuh-manager wazuh-indexer wazuh-dashboard
systemctl restart wazuh-dashboard
# Give the AegisSOC service read-only access to Wazuh's structured alerts file.
# Default ACLs cover files created by rotation; reapply the ACL at boot and
# periodically because Wazuh/logrotate can replace the file with a new inode.
dnf -y install acl
cat > /usr/local/sbin/aegissoc-wazuh-alerts-acl <<'ACL_SCRIPT'
#!/usr/bin/env bash
set -Eeuo pipefail
for directory in /var/ossec /var/ossec/logs /var/ossec/logs/alerts; do
  [[ -d "$directory" ]] && setfacl -m u:aegissoc:--x "$directory"
done
if [[ -d /var/ossec/logs/alerts ]]; then
  setfacl -m u:aegissoc:rx,d:u:aegissoc:r-X /var/ossec/logs/alerts
  if [[ -f /var/ossec/logs/alerts/alerts.json ]]; then
    setfacl -m u:aegissoc:r-- /var/ossec/logs/alerts/alerts.json
  fi
fi
ACL_SCRIPT
chmod 0750 /usr/local/sbin/aegissoc-wazuh-alerts-acl
cat > /etc/systemd/system/aegissoc-wazuh-acl.service <<'ACL_UNIT'
[Unit]
Description=Maintain read-only AegisSOC access to Wazuh alerts
After=local-fs.target

[Service]
Type=oneshot
ExecStart=/usr/local/sbin/aegissoc-wazuh-alerts-acl
ACL_UNIT
cat > /etc/systemd/system/aegissoc-wazuh-acl.timer <<'ACL_TIMER'
[Unit]
Description=Reapply AegisSOC Wazuh alert ACL after log rotation

[Timer]
OnBootSec=10s
OnUnitActiveSec=30s
Unit=aegissoc-wazuh-acl.service

[Install]
WantedBy=timers.target
ACL_TIMER
systemctl daemon-reload
systemctl enable --now aegissoc-wazuh-acl.timer
systemctl start aegissoc-wazuh-acl.service
if [[ -f /var/ossec/logs/alerts/alerts.json ]]; then
  runuser -u aegissoc -- test -r /var/ossec/logs/alerts/alerts.json || {
    echo 'La cuenta aegissoc aún no puede leer alerts.json; revisa ACL/SELinux.' >&2
    getfacl /var/ossec/logs/alerts/alerts.json >&2 || true
    command -v ausearch >/dev/null 2>&1 && ausearch -m AVC -ts recent >&2 || true
    exit 1
  }
fi
# Expose the dashboard and Wazuh agent enrollment/telemetry ports only to the
# lab subnet. The Wazuh indexer and manager API remain closed to LAN clients.
allow_lab_tcp_port 1514
allow_lab_tcp_port 1515
allow_lab_tcp_port 5601
firewall-cmd --reload
systemctl --no-pager --full status wazuh-manager wazuh-indexer wazuh-dashboard
printf '\nGuarda las credenciales generadas del instalador en un gestor seguro.\n'
printf 'Dashboard Wazuh: https://%s:5601 (restringido a la red local).\n' "${LAB_IP}"
