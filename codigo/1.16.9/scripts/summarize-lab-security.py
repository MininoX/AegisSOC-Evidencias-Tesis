#!/usr/bin/env python3
"""Verify ten frozen real security trials; retain warm-context limitations."""
import argparse
import datetime as dt
import hashlib
import json
from pathlib import Path
import statistics


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path.home() / '.local/state/aegissoc/validation/2026-11-08')
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    reports = []
    event_ids = set()
    for number in range(1, 11):
        r = json.loads((args.root / f'security-series-01-trial-{number:02d}.json').read_text())
        if r['trial'] != number or not r['completed']:
            raise ValueError('Incomplete trial')
        raw = (args.root / r['snapshot_file']).read_bytes()
        if hashlib.sha256(raw).hexdigest() != r['snapshot_sha256']:
            raise ValueError('Snapshot SHA-256 mismatch')
        rows = [json.loads(line) for line in raw.splitlines()]
        samples = [row for row in rows if row['kind'] == 'sample']
        if any(row.get('error_type') or not row['probe']['success'] or
               row['vmware'][0]['power_state'] != 'POWERED_ON' or row['checkmk'][0][1] != 0 or
               row['checkmk_services'][0][2] != 0 for row in samples):
            raise ValueError('Negative control or source capture failed')
        captured = {e['id']: e for e in samples[-1]['aegissoc']['events']}
        ids = {e['id'] for e in r['events']}
        if len(ids) != len(r['events']) or ids.intersection(event_ids) or any(captured.get(e['id']) != e for e in r['events']):
            raise ValueError('Duplicate or inconsistent normalized evidence')
        event_ids.update(ids)
        native = r['source_evidence']['original_wazuh_alerts']
        refs = {'wazuh:' + str(a['id']) for a in native}
        auth = [e for e in r['events'] if e['source'] == 'wazuh']
        network = [e for e in r['events'] if e['source'] == 'pfsense-suricata']
        if {e['source_reference'] for e in auth} != refs or len(auth) != len(native) or len(network) != 1:
            raise ValueError('Original/normalized evidence does not reconcile')
        if any(str(a['rule']['id']) not in ['5710', '5712'] or a['agent']['id'] != '001' or
               a.get('data', {}).get('srcuser') != r['stimuli']['username'] for a in native):
            raise ValueError('Native alert identity/classification changed')
        if len({str(a['data']['srcport']) for a in native}) != 5:
            raise ValueError('The five SSH source flows do not reconcile')
        attempts = r['stimuli']['attempts']
        if len(attempts) != 5 or any(a['exit_code'] != 255 or 'Permission denied' not in a['stderr'] for a in attempts):
            raise ValueError('A controlled authentication attempt was not rejected')
        n = network[0]['normalized_data']
        lines = r['source_evidence']['original_suricata_lines']
        if (str(n.get('signatureId')) != '1000105' or n.get('srcPort') != r['stimuli']['packet']['source_port'] or
                n.get('srcIp') != '192.168.250.110' or n.get('dstIp') != '192.168.254.105' or len(lines) != 1):
            raise ValueError('IDS marker identity changed')
        if '[1:1000105:1]' not in lines[0] or f":{n['srcPort']} -> 192.168.254.105:45679" not in lines[0]:
            raise ValueError('Original IDS record mismatch')
        expected = {(e['id'], 'WAZUH_AUTH_FAILURE_BURST') for e in auth}
        expected.update((e['id'], 'WAZUH_SURICATA_SAME_ASSET') for e in r['events'])
        expected.add((network[0]['id'], 'SURICATA_HIGH_ALERT'))
        expected.update((e['id'], 'WAZUH_HIGH_SEVERITY') for e in auth if e['severity'] in ['high', 'critical'])
        links = [link for link in samples[-1]['aegissoc']['links'] if link['event_id'] in ids]
        if links != r['links'] or {(l['event_id'], l['rule_key']) for l in links} != expected or len(links) != len(expected):
            raise ValueError('Observed links disagree with the declared oracle')
        ready = max(dt.datetime.fromisoformat(l['added_at']) for l in links)
        for field, origin in [('first_ssh_start_to_all_links_seconds', attempts[0]['started_utc']),
                              ('last_ssh_end_to_all_links_seconds', attempts[-1]['finished_utc'])]:
            if abs(r[field] - (ready - dt.datetime.fromisoformat(origin)).total_seconds()) > 0.000001:
                raise ValueError('Recorded timing differs from the captured evidence timestamps')
        reports.append(r)
    result = {'kind': 'verified ten real SSH/diagnostic-IDS-marker repetitions with warm correlation context',
              'generated_utc': dt.datetime.now(dt.timezone.utc).isoformat(), 'version': '1.16.6',
              'completed_trials': 10, 'unique_normalized_events': len(event_ids),
              'counts': {k: sum(r['counts'][k] for r in reports) for k in reports[0]['counts']},
              'precision_percent_in_sample': 100, 'recall_percent_in_sample': 100,
              'timings': {}, 'per_rule': {}, 'trials': [],
              'limitations': ['Specific diagnostic IDS signature and bounded invalid-user SSH attempts; general attack detection accuracy is not established.',
                              'Correlation/deduplication context carries across repetitions; ten independent cold-start incident creations were not tested.',
                              'Native Wazuh rule 5712 is conditionally expected; source alerts and five distinct SSH flows are reconciled per trial.',
                              'Precision, recall and absence of missing records are restricted to the declared oracle and selected source evidence.',
                              'Timing uses main-host SSH start/end and database evidence-link timestamps; UDP marker generation/transmission delay is included.',
                              'First-attempt and last-attempt timings are both reported; they are different origins and must not be substituted silently.',
                              'Browser rendering and SUS participants are not measured by this experiment.']}
    for field in ['first_ssh_start_to_all_links_seconds', 'last_ssh_end_to_all_links_seconds']:
        values = [r[field] for r in reports]
        result['timings'][field] = {'samples': 10, 'median': statistics.median(values), 'minimum': min(values), 'maximum': max(values)}
    for key in sorted({l['rule_key'] for r in reports for l in r['links']}):
        delays = [(dt.datetime.fromisoformat(l['added_at']) - dt.datetime.fromisoformat(next(e['received_at'] for e in r['events'] if e['id'] == l['event_id']))).total_seconds()
                  for r in reports for l in r['links'] if l['rule_key'] == key]
        result['per_rule'][key] = {'links': len(delays), 'median_persistence_to_link_seconds': statistics.median(delays)}
    result['trials'] = [{k: r[k] for k in ['trial', 'snapshot_file', 'snapshot_sha256', 'counts', 'events', 'links', 'first_ssh_start_to_all_links_seconds', 'last_ssh_end_to_all_links_seconds']} for r in reports]
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2) + '\n')
    print(json.dumps({k: result[k] for k in ['completed_trials', 'unique_normalized_events', 'counts', 'timings', 'per_rule']}, indent=2))


if __name__ == '__main__':
    main()
