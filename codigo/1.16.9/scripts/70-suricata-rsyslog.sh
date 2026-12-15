#!/usr/bin/env bash
set -Eeuo pipefail
source "$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/common.sh"
require_root
require_centos_stream10

RSYSLOG_CONF=/etc/rsyslog.d/20-pfsense-suricata.conf
dnf -y install rsyslog
cat > "${RSYSLOG_CONF}" <<'RSYSLOG'
module(load="imudp")
input(type="imudp" port="514" ruleset="pfsense_remote")

ruleset(name="pfsense_remote") {
    if ($fromhost-ip == "192.168.254.1") then {
        action(type="omfile" file="/var/log/pfsense-remote.log")
        stop
    }
}
RSYSLOG
install -o root -g root -m 0640 /dev/null /var/log/pfsense-remote.log
# Permit the AegisSOC collector to read the log; rsyslog remains its writer.
chown root:aegissoc /var/log/pfsense-remote.log
cat > /etc/logrotate.d/pfsense-remote <<'LOGROTATE'
/var/log/pfsense-remote.log {
    daily
    size 100M
    rotate 14
    compress
    missingok
    notifempty
    create 0640 root aegissoc
    postrotate
        /usr/bin/systemctl reload rsyslog >/dev/null 2>&1 || true
    endscript
}
LOGROTATE
chmod 0644 /etc/logrotate.d/pfsense-remote
systemctl enable --now rsyslog
systemctl restart rsyslog
allow_pfsense_udp_port 514
firewall-cmd --reload
ss -lunp | grep ':514'
printf 'Captura de prueba: tcpdump -ni any udp port 514\n'
printf 'En pfSense, configura Remote Syslog hacia %s UDP/514 y limita origen al firewall.\n' "${LAB_IP}"
