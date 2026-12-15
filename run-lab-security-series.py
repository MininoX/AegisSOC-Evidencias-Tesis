#!/usr/bin/env python3
"""Capture ten bounded real SSH/IDS-marker trials on the reserved lab VM.

Scores fresh evidence links, including declared native Wazuh aggregates.
Existing incident/correlation context is preserved between repetitions.
"""
import datetime as dt
import hashlib
import json
from pathlib import Path
import statistics
import subprocess
import time

ROOT = Path.home() / '.local/state/aegissoc/validation/2026-11-08'
SSH = ['ssh', '-o', 'BatchMode=yes', '-o', 'StrictHostKeyChecking=yes',
       '-o', 'ConnectTimeout=8', 'minino@192.168.254.5', 'sudo -n python3 -']
STAMP = dt.datetime.fromisoformat


def save(path, value):
    with path.open('x') as stream:
        path.chmod(0o600)
        json.dump(value, stream, indent=2)
        stream.write('\n')


def read_rows(path):
    raw = path.read_bytes()
    return [json.loads(line) for line in raw[:raw.rfind(b'\n') + 1].splitlines()]


def stable(row):
    return (row.get('kind') == 'sample' and not row.get('error_type') and row['probe']['success'] and
            row['vmware'][0]['power_state'] == 'POWERED_ON' and row['checkmk'][0][1] == 0 and
            row['checkmk_services'][0][2] == 0)


def source_evidence(stimuli):
    remote = r'''
import pathlib,json
name=USERNAME
port=SOURCEPORT
def tail(path,size):
 with pathlib.Path(path).open('rb') as f:
  f.seek(0,2);length=f.tell();start=max(0,length-size);f.seek(start)
  if start:f.readline()
  return f.read().decode(errors='replace').splitlines()
alerts=[]
for line in tail('/var/ossec/logs/alerts/alerts.json',4194304):
 try:r=json.loads(line)
 except ValueError:continue
 if r.get('agent',{}).get('id')=='001' and (r.get('data',{}).get('srcuser')==name or name in r.get('full_log','')):alerts.append(r)
network=[x for x in tail('/var/log/pfsense-remote.log',1048576) if 'suricata' in x and '[1:1000105:1]' in x and '192.168.250.110:'+str(port)+' -> 192.168.254.105:45679' in x]
print(json.dumps({'original_wazuh_alerts':alerts,'original_suricata_lines':network,'scope':'Current source-file tails, 4 MiB Wazuh and 1 MiB network; incomplete reconciliation stops the trial.'}))
'''.replace('USERNAME', repr(stimuli['username'])).replace('SOURCEPORT', str(stimuli['packet']['source_port']))
    return json.loads(subprocess.check_output(SSH, input=remote, text=True))


def classify(rows, stimuli, source):
    samples = [r for r in rows if r['kind'] == 'sample']
    if not samples or any(not stable(r) for r in samples):
        raise RuntimeError('Security trial lost its ON/UP/OK negative control or capture failed')
    alerts = source['original_wazuh_alerts']
    if any(str(a['rule']['id']) not in ['5710', '5712'] for a in alerts):
        raise RuntimeError('A native alert outside the prespecified authentication oracle needs review')
    # Wazuh can replace/augment a base alert with rule 5712 at its native
    # frequency threshold. Distinct source ports reconcile the five real flows.
    ports = {str(a.get('data', {}).get('srcport')) for a in alerts if a.get('data', {}).get('srcport') is not None}
    if len(ports) != 5 or len(source['original_suricata_lines']) != 1:
        return None
    native_refs = {'wazuh:' + str(a['id']) for a in alerts}
    data = samples[-1]['aegissoc']
    auth = [e for e in data['events'] if e['source_reference'] in native_refs]
    ids_alert = [e for e in data['events'] if e['source'] == 'pfsense-suricata' and
                 str(e['normalized_data'].get('signatureId')) == '1000105' and
                 e['normalized_data'].get('srcIp') == '192.168.250.110' and
                 e['normalized_data'].get('dstIp') == '192.168.254.105' and
                 str(e['normalized_data'].get('srcPort')) == str(stimuli['packet']['source_port'])]
    if len(auth) != len(native_refs) or len(ids_alert) != 1:
        return None
    if any(e['normalized_data'].get('authFailure') is not True or
           e['normalized_data'].get('user') != stimuli['username'] for e in auth):
        raise RuntimeError('Authentication aggregate identity needs review')
    events = auth + ids_alert
    event_ids = {e['id'] for e in events}
    fresh = [e for e in data['events'] if STAMP(e['received_at']) >= STAMP(stimuli['attempts'][0]['started_utc'])]
    if {e['id'] for e in fresh} != event_ids:
        raise RuntimeError('Unexpected fresh target events require source classification before scoring')
    expected = {(e['id'], 'WAZUH_AUTH_FAILURE_BURST') for e in auth}
    expected.update((e['id'], 'WAZUH_SURICATA_SAME_ASSET') for e in events)
    expected.add((ids_alert[0]['id'], 'SURICATA_HIGH_ALERT'))
    expected.update((e['id'], 'WAZUH_HIGH_SEVERITY') for e in auth if e['severity'] in ['high', 'critical'])
    links = [l for l in data['links'] if l['event_id'] in event_ids]
    observed = {(l['event_id'], l['rule_key']) for l in links}
    if observed - expected:
        raise RuntimeError('Unexpected rule links need review; do not classify them automatically as correct')
    if observed != expected or len(links) != len(expected):
        return None
    first = STAMP(stimuli['attempts'][0]['started_utc'])
    final = STAMP(stimuli['attempts'][-1]['finished_utc'])
    ready = max(STAMP(l['added_at']) for l in links)
    return {'counts': {'ssh_attempts': 5, 'distinct_native_ssh_source_ports': 5,
                       'native_wazuh_alerts': len(alerts), 'normalized_wazuh_alerts': len(auth),
                       'native_ids_alerts': 1, 'normalized_ids_alerts': 1,
                       'tp': len(expected), 'fn': 0, 'fp': 0},
            'events': events, 'links': links, 'source_evidence': source,
            'all_expected_links_ready_utc': ready.isoformat(),
            'first_ssh_start_to_all_links_seconds': (ready - first).total_seconds(),
            'last_ssh_end_to_all_links_seconds': (ready - final).total_seconds(),
            'persistence_to_link_seconds': [(STAMP(l['added_at']) - STAMP(next(e['received_at'] for e in events if e['id'] == l['event_id']))).total_seconds() for l in links],
            'negative_control': 'All captured samples: VMware ON, independent ICMP responds, Checkmk host UP and PING OK.'}


def main():
    path = ROOT / 'security-series-01.jsonl'
    if path.exists() or any(ROOT.glob('security-series-01-trial-??.json')):
        raise RuntimeError('Evidence already exists; review rather than repeat or overwrite')
    reports = []
    recorder = subprocess.Popen(['python3', '-u', str(Path(__file__).with_name('capture-lab-validation.py')),
                                 '--scenario', 'security', '--duration', '360', '--output', str(path)], stdout=subprocess.DEVNULL)
    try:
        time.sleep(3)
        for number in range(1, 11):
            rows = read_rows(path)
            samples = [r for r in rows if r['kind'] == 'sample']
            if len(samples) < 3 or not all(stable(r) for r in samples[-3:]) or (
                dt.datetime.now(dt.timezone.utc) - STAMP(samples[-1]['observer_received_utc'])).total_seconds() > 10:
                raise RuntimeError('A fresh stable baseline is required before any stimuli')
            baseline = samples[-3]['observer_received_utc']
            label = f'security-series-01-trial-{number:02d}'
            print(json.dumps({'trial': number, 'phase': 'starting'}), flush=True)
            stimuli = json.loads(subprocess.check_output(['python3', str(Path(__file__).with_name('emit-lab-security.py')),
                                      '--label', label, '--username', f'aegis_sec_trial_{number:02d}', '--apply'], text=True))
            deadline = time.monotonic() + 35
            while True:
                rows = read_rows(path)
                selected = [r for r in rows if r['kind'] == 'manifest' or r.get('observer_received_utc', '') >= baseline]
                source = source_evidence(stimuli)
                result = classify(selected, stimuli, source)
                if result is not None:
                    break
                if recorder.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError('Incomplete trial; stop before any further intervention')
                time.sleep(1)
            raw = ''.join(json.dumps(r) + '\n' for r in selected).encode()
            snapshot = ROOT / (label + '-snapshot.jsonl')
            with snapshot.open('xb') as stream:
                snapshot.chmod(0o600)
                stream.write(raw)
            result.update(trial=number, completed=True, stimuli=stimuli,
                          snapshot_file=snapshot.name, snapshot_sha256=hashlib.sha256(raw).hexdigest())
            save(ROOT / (label + '.json'), result)
            reports.append(result)
            print(json.dumps({'trial': number, 'phase': 'complete', 'counts': result['counts'],
                              'last_ssh_end_to_all_links_seconds': result['last_ssh_end_to_all_links_seconds']}), flush=True)
            # Different nonexistent users isolate the 5-event application burst.
            # Native 120 s aggregation and 600 s cross-source context deliberately
            # remain active and are declared; do not claim ten cold-start cases.
            if number < 10:
                time.sleep(12 + number % 3)
        event_ids = [e['id'] for r in reports for e in r['events']]
        if len(event_ids) != len(set(event_ids)):
            raise RuntimeError('Evidence was counted twice')
        summary = {'kind': 'ten real bounded SSH/diagnostic-IDS-marker repetitions; warm correlation context',
                   'completed_trials': 10, 'unique_events': len(event_ids),
                   'counts': {k: sum(r['counts'][k] for r in reports) for k in reports[0]['counts']},
                   'median_first_ssh_start_to_all_links_seconds': statistics.median(r['first_ssh_start_to_all_links_seconds'] for r in reports),
                   'median_last_ssh_end_to_all_links_seconds': statistics.median(r['last_ssh_end_to_all_links_seconds'] for r in reports),
                   'trials': [{k: r[k] for k in ['trial', 'snapshot_file', 'snapshot_sha256', 'counts', 'first_ssh_start_to_all_links_seconds', 'last_ssh_end_to_all_links_seconds']} for r in reports],
                   'limitations': ['Specific diagnostic IDS marker and bounded nonexistent-user attempts, not general attack detection accuracy.',
                                   'Existing deduplication/cross-source context carries between repetitions; these are not ten independent cold-start incident creations.',
                                   'Native Wazuh aggregation can replace/augment base alerts; source alerts and distinct SSH source ports are reconciled.',
                                   'Readiness uses actual evidence-link timestamps in PostgreSQL; browser rendering and SUS are not measured.',
                                   'Timing origins are main-host SSH attempt start/end; the UDP marker follows those attempts and its delay is included.',
                                   'Precision/recall apply only to the prespecified source-level oracle and this sample.']}
        save(ROOT / 'security-series-01-summary.json', summary)
        print(json.dumps(summary), flush=True)
    finally:
        print('Waiting for bounded read-only capture to close its vCenter session.', flush=True)
        recorder.wait()


if __name__ == '__main__':
    main()
