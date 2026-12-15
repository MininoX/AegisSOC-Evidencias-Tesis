#!/usr/bin/env python3
"""Run on the reserved CentOS10_BASE guest. Defaults to read-only preflight.

Fixed lab scope. Arms an independent recovery timer before any disconnect.
The collector and pfSense are never modified by this helper.
"""
import argparse
import datetime
import json
import os
from pathlib import Path
import re
import socket
import subprocess
import time

IP = '192.168.254.105'
PROFILE = 'e5b055cb-5d4a-3cc1-b6f5-0f12c663b090'


def now():
    return datetime.datetime.now(datetime.timezone.utc).isoformat()


def command(*args):
    return subprocess.check_output(args, text=True).strip()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--label', required=True)
    parser.add_argument('--apply', action='store_true')
    args = parser.parse_args()
    if not re.fullmatch(r'[a-z0-9-]{1,40}', args.label):
        parser.error('Label must contain 1–40 lowercase letters, digits or hyphens')
    if os.geteuid() != 0:
        parser.error('Run on the test guest with sudo')
    actual = json.loads(command('ip', '-j', 'address', 'show', 'dev', 'ens33'))
    addresses = {a['local'] for row in actual for a in row['addr_info']}
    if IP not in addresses or command('nmcli', '-g', 'GENERAL.CON-UUID', 'device', 'show', 'ens33') != PROFILE:
        raise RuntimeError('Test guest identity/profile does not match the reserved endpoint')
    if command('timedatectl', 'show', '-p', 'NTPSynchronized', '--value') != 'yes':
        raise RuntimeError('Synchronized guest clock is required')
    report = {'kind': 'controlled test guest network outage', 'label': args.label,
              'preflight_utc': now(), 'ip': IP, 'interface': 'ens33', 'profile_uuid': PROFILE,
              'destination': '192.168.254.1', 'destination_port': 45678,
              'recovery_delay_seconds': 35, 'disconnect_delay_seconds': 5,
              'packets': [], 'applied': False}
    if not args.apply:
        print(json.dumps(report))
        return
    root = Path('/var/tmp/aegissoc-validation')
    root.mkdir(mode=0o700, exist_ok=True)
    path = root / (args.label + '.json')
    # Refuse to overwrite the original intervention manifest.
    with path.open('x') as stream:
        os.chmod(path, 0o600)
        json.dump(report, stream)

    def save():
        temporary = path.with_suffix('.tmp')
        temporary.write_text(json.dumps(report, indent=2) + '\n')
        temporary.chmod(0o600)
        temporary.replace(path)

    restore = 'aegissoc-' + args.label + '-restore'
    cut = 'aegissoc-' + args.label + '-disconnect'
    report.update(restore_unit=restore, disconnect_unit=cut)
    sockets = []
    try:
        for _ in range(25):
            sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
            sock.bind((IP, 0))
            sockets.append(sock)
        command('systemd-run', '--quiet', '--unit=' + restore, '--on-active=35s',
                '--timer-property=AccuracySec=1s', '--', '/usr/bin/nmcli', '--wait', '20',
                'connection', 'up', 'uuid', PROFILE, 'ifname', 'ens33')
        if command('systemctl', 'is-active', restore + '.timer') != 'active':
            raise RuntimeError('Recovery timer is not active; refusing to disconnect')
        report['recovery_armed_utc'] = now()
        save()
        command('systemd-run', '--quiet', '--unit=' + cut, '--on-active=5s',
                '--timer-property=AccuracySec=1s', '--', '/usr/bin/nmcli', '--wait', '5',
                'device', 'disconnect', 'ens33')
        report['disconnect_armed_utc'] = now()
        report['applied'] = True
        save()
        for number, sock in enumerate(sockets, 1):
            packet = {'sequence': number, 'source_port': sock.getsockname()[1], 'sent_utc': now()}
            packet['bytes_sent'] = sock.sendto(('AEGISSOC:' + args.label + ':' + str(number)).encode(),
                                               ('192.168.254.1', 45678))
            report['packets'].append(packet)
            save()
            time.sleep(0.1)
        report['sender_completed_utc'] = now()
        save()
        print(json.dumps(report), flush=True)
    finally:
        for sock in sockets:
            sock.close()


if __name__ == '__main__':
    main()
