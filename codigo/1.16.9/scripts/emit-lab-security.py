#!/usr/bin/env python3
"""Emit bounded real SSH/UDP stimuli against the reserved lab endpoint only.

The pilot/trial usernames were verified absent before the experiment. This
helper never supplies a password, changes accounts, or injects log records.
"""
import argparse
import datetime
import json
from pathlib import Path
import re
import socket
import subprocess


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--username', required=True)
    parser.add_argument('--label', required=True)
    parser.add_argument('--apply', action='store_true')
    args = parser.parse_args()
    allowed = {'aegis_sec_pilot_01', 'aegis_vis_pilot_01'} | {f'aegis_sec_trial_{n:02d}' for n in range(1, 11)} | {f'aegis_vis_trial_{n:02d}' for n in range(1, 11)} | {f'aegis_fast_trial_{n:02d}' for n in range(1, 11)}
    if args.username not in allowed or not re.fullmatch('[a-z0-9-]{1,60}', args.label):
        parser.error('Only the reserved nonexistent users and safe run labels are allowed')
    root = Path.home() / '.local/state/aegissoc/validation/2026-11-08'
    path = root / (args.label + '-stimuli.json')
    if path.exists():
        raise RuntimeError('Stimulus evidence already exists; do not repeat a trial silently')
    report = {'kind': 'five real rejected SSH public-key attempts plus one controlled UDP IDS marker',
              'label': args.label, 'username': args.username, 'target': '192.168.254.105',
              'apply': args.apply}
    if not args.apply:
        print(json.dumps(report))
        return
    remote = r'''
import datetime,json,subprocess,time
name=USERNAME
ssh=['sudo','-u','minino','ssh','-T','-o','BatchMode=yes','-o','StrictHostKeyChecking=yes','-o','ConnectTimeout=5','-o','PreferredAuthentications=publickey','-o','IdentitiesOnly=yes']
attempts=[]
for number in range(1,6):
 started=datetime.datetime.now(datetime.timezone.utc).isoformat()
 p=subprocess.run(ssh+[name+'@192.168.254.105','true'],capture_output=True,text=True,timeout=10)
 r={'attempt':number,'started_utc':started,'finished_utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'exit_code':p.returncode,'stderr':p.stderr.strip()};attempts.append(r)
 if p.returncode!=255 or 'Permission denied' not in p.stderr:break
 time.sleep(0.2)
print(json.dumps(attempts))
'''.replace('USERNAME', repr(args.username))
    attempts = json.loads(subprocess.check_output(
        ['ssh', '-o', 'BatchMode=yes', '-o', 'StrictHostKeyChecking=yes', '-o', 'ConnectTimeout=8',
         'minino@192.168.254.5', 'sudo -n python3 -'], input=remote, text=True))
    report['attempts'] = attempts
    report['all_five_rejected'] = len(attempts) == 5 and all(
        r['exit_code'] == 255 and 'Permission denied' in r['stderr'] for r in attempts)
    if report['all_five_rejected']:
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
            sock.bind(('192.168.250.110', 0))
            packet = {'source_ip': '192.168.250.110', 'source_port': sock.getsockname()[1],
                      'destination_ip': '192.168.254.105', 'destination_port': 45679,
                      'sent_utc': datetime.datetime.now(datetime.timezone.utc).isoformat(), 'signature_id': '1000105'}
            packet['bytes_sent'] = sock.sendto(('AEGISSOC_SECURITY_V1:' + args.label).encode(),
                                              ('192.168.254.105', 45679))
            report['packet'] = packet
    root.mkdir(parents=True, exist_ok=True, mode=0o700)
    with path.open('x') as stream:
        path.chmod(0o600)
        json.dump(report, stream, indent=2)
        stream.write('\n')
    print(json.dumps(report), flush=True)
    if not report['all_five_rejected']:
        raise RuntimeError('An attempt failed unexpectedly; no UDP marker was emitted')


if __name__ == '__main__':
    main()
