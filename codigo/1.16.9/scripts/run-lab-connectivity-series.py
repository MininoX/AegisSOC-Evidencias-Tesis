#!/usr/bin/env python3
"""Run ten real, recoverable connectivity trials on the reserved lab VM.

Requires the narrow logged pfSense UDP block rule and the successful pilot.
Only lab-network-intervention.py mutates the guest; source capture is read-only.
"""
import datetime as dt
import hashlib
import json
from pathlib import Path
import statistics
import subprocess
import time

ROOT = Path.home() / '.local/state/aegissoc/validation/2026-11-08'
CAPTURE = ROOT / 'connectivity-series-01.jsonl'
SSH = ['ssh', '-o', 'BatchMode=yes', '-o', 'StrictHostKeyChecking=yes',
       '-o', 'ConnectTimeout=8', 'minino@192.168.254.5']
STAMP = dt.datetime.fromisoformat


def emit(value):
    print(json.dumps(value), flush=True)


def save(path, value):
    with path.open('x') as stream:
        path.chmod(0o600)
        json.dump(value, stream, indent=2)
        stream.write('\n')


def capture_rows():
    raw = CAPTURE.read_bytes()
    return [json.loads(line) for line in raw[:raw.rfind(b'\n') + 1].splitlines()]


def stable(row):
    return (row.get('kind') == 'sample' and not row.get('error_type') and
            row['probe']['success'] and row['vmware'][0]['power_state'] == 'POWERED_ON' and
            row['checkmk'][0][1] == 0 and row['checkmk_services'][0][2] == 0)


def source_evidence(label, ports):
    # Constants and validated labels only; no credentials leave the source host.
    remote = r'''
import json,pathlib,re,subprocess
ports=set(PORTS)
lines=[]
with pathlib.Path('/var/log/pfsense-remote.log').open() as stream:
 for line in stream:
  match=re.search(r'filterlog(?:\[\d+\])?:\s*(.*)',line)
  if not match:continue
  f=match[1].split(',')
  if len(f)>21 and f[18]=='192.168.254.105' and f[19]=='192.168.254.1' and f[20].isdigit() and int(f[20]) in ports and f[21]=='45678':lines.append(line.rstrip())
cmd=['sudo','-u','minino','ssh','-o','BatchMode=yes','-o','StrictHostKeyChecking=yes','-o','ConnectTimeout=8','minino@192.168.254.105','sudo -n journalctl --no-pager -o json -u aegissoc-LABEL-disconnect.service -u aegissoc-LABEL-restore.service']
journal=[]
for line in subprocess.check_output(cmd,text=True).splitlines():
 r=json.loads(line);journal.append({k:r.get(k) for k in ['__REALTIME_TIMESTAMP','MESSAGE','_SYSTEMD_UNIT']})
print(json.dumps({'original_filterlog':lines,'guest_journal':journal}))
'''.replace('PORTS', repr(ports)).replace('LABEL', label)
    # The main host's minino identity has the already trusted guest SSH key.
    return json.loads(subprocess.check_output(SSH + ['sudo -n python3 -'], input=remote, text=True))


def classify(rows, intervention, cutoff):
    samples = [r for r in rows if r.get('kind') == 'sample' and not r.get('error_type')]
    if not samples or not all(stable(r) for r in samples[-3:]):
        return None
    failures = [i for i, r in enumerate(samples) if not r['probe']['success']]
    if not failures:
        return None
    first, last = failures[0], failures[-1]
    if first == 0 or last - first < 1 or any(r['probe']['success'] for r in samples[first:last + 1]):
        raise RuntimeError('A sustained outage following a responding baseline is required')
    if any(r['vmware'][0]['power_state'] != 'POWERED_ON' for r in samples):
        raise RuntimeError('VMware negative control failed')
    data = samples[-1]['aegissoc']
    events = [e for e in data['events'] if STAMP(e['received_at']) > STAMP(cutoff)]
    ids = {e['id'] for e in events}
    links = [v for v in data['links'] if v['event_id'] in ids]
    ports = {str(p['source_port']) for p in intervention['packets']}
    blocks = [e for e in events if e['source'] == 'pfsense-suricata' and
              e['normalized_data'].get('action') == 'block' and
              e['normalized_data'].get('srcIp') == '192.168.254.105' and
              e['normalized_data'].get('dstIp') == '192.168.254.1' and
              str(e['normalized_data'].get('dstPort')) == '45678' and
              str(e['normalized_data'].get('srcPort')) in ports]
    if len(blocks) != 25 or {str(e['normalized_data'].get('srcPort')) for e in blocks} != ports:
        return None
    down = [e for e in events if e['source'] == 'checkmk' and e['normalized_data'].get('checkmkState') in ['DOWN', 'CRIT']]
    up = [e for e in events if e['source'] == 'checkmk' and e['normalized_data'].get('checkmkState') in ['UP', 'OK']]
    if len(down) != 2 or len(up) != 2:
        return None
    expected = {(e['id'], 'PFSENSE_BLOCK_BURST') for e in blocks}
    expected.update((e['id'], 'CHECKMK_HOST_DOWN' if e['normalized_data'].get('serviceName') == 'Host' else
                     'CHECKMK_SERVICE_CRITICAL') for e in down)
    observed = {(v['event_id'], v['rule_key']) for v in links}
    if observed != expected or len(links) != len(expected):
        return None
    if len(events) != 29 or any(r.get('error_type') for r in rows):
        raise RuntimeError('Unexpected events or capture errors require review')
    origin = [samples[first - 1]['probe']['started_utc'], samples[first]['probe']['finished_utc']]
    metrics = []
    sender = {str(p['source_port']): p for p in intervention['packets']}
    for e in blocks + down:
        link = next(v for v in links if v['event_id'] == e['id'])
        metric = {'event_id': e['id'], 'rule_key': link['rule_key'], 'received_at': e['received_at'],
                  'linked_at': link['added_at'], 'persistence_to_link_seconds':
                  (STAMP(link['added_at']) - STAMP(e['received_at'])).total_seconds()}
        if e in down:
            bounds = [(STAMP(e['received_at']) - STAMP(t)).total_seconds() for t in reversed(origin)]
            if bounds[1] < 0:
                raise RuntimeError('Time origin inconsistency')
            metric['raw_persistence_latency_bounds_seconds'] = bounds
            metric['physical_persistence_latency_bounds_seconds'] = [max(0, bounds[0]), bounds[1]]
        else:
            packet = sender[str(e['normalized_data']['srcPort'])]
            metric['guest_send_to_persistence_seconds_assuming_synchronized_clocks'] = (
                STAMP(e['received_at']) - STAMP(packet['sent_utc'])).total_seconds()
        metrics.append(metric)
    return {'counts': {'generated_udp': 25, 'normalized_blocks': 25, 'outage_events': 2,
                       'recovery_events': 2, 'tp': 27, 'fn': 0, 'fp': 0},
            'network_loss_bounds_utc': origin, 'metrics': metrics,
            'events': events, 'links': links, 'vmware_remained_on': True}


def main():
    ROOT.mkdir(parents=True, exist_ok=True, mode=0o700)
    if any(ROOT.glob('connectivity-series-01-trial-*.json')) or CAPTURE.exists():
        raise RuntimeError('Series evidence already exists; review rather than overwrite or restart')
    helper = Path(__file__).with_name('lab-network-intervention.py').read_text()
    # Isolate threshold windows from the pilot and every previous trial.
    pilot = json.loads((ROOT / 'connectivity-pilot-01-intervention.json').read_text())
    previous_send = STAMP(pilot['packets'][-1]['sent_utc']).timestamp()
    reports = []
    with subprocess.Popen(['python3', '-u', str(Path(__file__).with_name('capture-lab-validation.py')),
                           '--scenario', 'connectivity', '--duration', '1500', '--output', str(CAPTURE)],
                          stdout=subprocess.DEVNULL) as recorder:
        try:
            for number in range(1, 11):
                while time.time() < previous_send + 125:
                    if recorder.poll() is not None:
                        raise RuntimeError('Recorder ended before the series')
                    time.sleep(1)
                deadline = time.monotonic() + 30
                while True:
                    rows = capture_rows() if CAPTURE.exists() else []
                    samples = [r for r in rows if r['kind'] == 'sample']
                    if len(samples) >= 3 and all(stable(r) for r in samples[-3:]):
                        break
                    if time.monotonic() > deadline:
                        raise RuntimeError('Stable baseline missing')
                    time.sleep(1)
                if (dt.datetime.now(dt.timezone.utc) - STAMP(samples[-1]['observer_received_utc'])).total_seconds() > 10:
                    raise RuntimeError('Capture is stale')
                baseline = samples[-3]['observer_received_utc']
                cutoff = samples[-1]['aegissoc']['observed_utc']
                label = f'connectivity-series-01-trial-{number:02d}'
                check = '''import json,subprocess
sql="SELECT json_build_object('security', (SELECT count(*) FROM normalized_event WHERE asset_key='CentOS10_BASE' AND occurred_at>=now()-interval '600 seconds' AND (source='wazuh' OR category='alert')), 'blocks', (SELECT count(*) FROM normalized_event WHERE occurred_at>=now()-interval '120 seconds' AND source='pfsense-suricata' AND normalized_data->>'srcIp'='192.168.254.105' AND normalized_data->>'dstIp'='192.168.254.1' AND normalized_data->>'action'='block'))"
print(subprocess.check_output(['sudo','-u','postgres','psql','-X','-At','-d','aegissoc','-c',sql],text=True))
'''
                context = json.loads(subprocess.check_output(SSH + ['sudo -n python3 -'], input=check, text=True))
                if context['security'] or context['blocks']:
                    raise RuntimeError('Source windows are not isolated; review context before intervening')
                emit({'trial': number, 'phase': 'starting', 'utc': dt.datetime.now(dt.timezone.utc).isoformat()})
                command = 'ssh -o BatchMode=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=8 minino@192.168.254.105 "sudo -n python3 - --label ' + label + ' --apply"'
                intervention = json.loads(subprocess.check_output(SSH + [command], input=helper, text=True))
                save(ROOT / (label + '-intervention.json'), intervention)
                previous_send = STAMP(intervention['packets'][-1]['sent_utc']).timestamp()
                deadline = time.monotonic() + 100
                while True:
                    rows = capture_rows()
                    trial_rows = [r for r in rows if r['kind'] == 'manifest' or r.get('observer_received_utc', '') >= baseline]
                    result = classify(trial_rows, intervention, cutoff)
                    if result is not None:
                        break
                    if recorder.poll() is not None or time.monotonic() > deadline:
                        raise RuntimeError('Incomplete trial; inspect sources before any further intervention')
                    time.sleep(1)
                evidence = source_evidence(label, [p['source_port'] for p in intervention['packets']])
                # Ports can be reused after 125 s. Keep only original lines from this trial's time window.
                started_local = STAMP(intervention['preflight_utc']).astimezone(dt.timezone(dt.timedelta(hours=-3)))
                lines = []
                for line in evidence['original_filterlog']:
                    stamp = dt.datetime.strptime(str(started_local.year) + ' ' + ' '.join(line.split()[:3]), '%Y %b %d %H:%M:%S').replace(tzinfo=started_local.tzinfo)
                    if stamp >= started_local.replace(microsecond=0):
                        lines.append(line)
                evidence['original_filterlog'] = lines
                if len(lines) != 25 or not any('Conexión activada con éxito' in r.get('MESSAGE', '') for r in evidence['guest_journal']):
                    raise RuntimeError('Original packet count or local restoration journal needs review')
                snapshot = ROOT / (label + '-snapshot.jsonl')
                raw = ''.join(json.dumps(r) + '\n' for r in trial_rows).encode()
                with snapshot.open('xb') as stream:
                    snapshot.chmod(0o600)
                    stream.write(raw)
                result.update(trial=number, completed=True, snapshot_sha256=hashlib.sha256(raw).hexdigest(),
                              snapshot_file=snapshot.name, source_evidence=evidence, intervention=intervention)
                save(ROOT / (label + '.json'), result)
                reports.append(result)
                emit({'trial': number, 'phase': 'complete', 'counts': result['counts'], 'vmware_remained_on': True})
            summary = {'kind': 'ten real endpoint-connectivity trials', 'completed_trials': 10,
                       'counts': {k: sum(r['counts'][k] for r in reports) for k in reports[0]['counts']},
                       'trial_snapshots': {r['trial']: r['snapshot_sha256'] for r in reports},
                       'limitations': ['Endpoint-only outage, not a complete segment outage.',
                                       'Browser visibility and SUS are not measured.',
                                       'UDP sender clock uncertainty is not independently bounded.',
                                       'Precision/recall apply to this prespecified oracle and sample.']}
            metrics = [m for r in reports for m in r['metrics']]
            summary['per_rule'] = {}
            for key in sorted({m['rule_key'] for m in metrics}):
                group = [m for m in metrics if m['rule_key'] == key]
                item = {'samples': len(group), 'median_persistence_to_link_seconds': statistics.median(m['persistence_to_link_seconds'] for m in group)}
                if key != 'PFSENSE_BLOCK_BURST':
                    item['median_persistence_latency_bounds_seconds'] = [statistics.median(m['physical_persistence_latency_bounds_seconds'][i] for m in group) for i in (0, 1)]
                else:
                    item['median_guest_send_to_persistence_seconds_assuming_synchronized_clocks'] = statistics.median(m['guest_send_to_persistence_seconds_assuming_synchronized_clocks'] for m in group)
                summary['per_rule'][key] = item
            save(ROOT / 'connectivity-series-01-summary.json', summary)
            emit(summary)
        finally:
            # Capture has a bounded lifetime and closes its vCenter session normally.
            # Do not terminate its SSH pipe abruptly; complete the bounded capture.
            emit({'recorder': 'waiting for bounded capture to close its read session'})
            recorder.wait()


if __name__ == '__main__':
    main()
