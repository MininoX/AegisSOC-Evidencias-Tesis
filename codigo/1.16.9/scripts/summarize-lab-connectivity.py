#!/usr/bin/env python3
"""Independently verify ten frozen connectivity reports and their snapshots."""
import argparse
import datetime
import hashlib
import json
from pathlib import Path
import re
import statistics


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path.home() / '.local/state/aegissoc/validation/2026-11-08')
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    reports = []
    ids = set()
    for number in range(1, 11):
        report = json.loads((args.root / f'connectivity-series-01-trial-{number:02d}.json').read_text())
        if report['trial'] != number or not report['completed'] or not report['vmware_remained_on']:
            raise ValueError('Incomplete trial metadata')
        if report['counts'] != {'generated_udp': 25, 'normalized_blocks': 25, 'outage_events': 2,
                                'recovery_events': 2, 'tp': 27, 'fn': 0, 'fp': 0}:
            raise ValueError('Unexpected event/link counts')
        raw = (args.root / report['snapshot_file']).read_bytes()
        if hashlib.sha256(raw).hexdigest() != report['snapshot_sha256']:
            raise ValueError(f'Trial {number}: snapshot SHA-256 mismatch')
        event_ids = [e['id'] for e in report['events']]
        if len(event_ids) != 29 or len(set(event_ids)) != 29 or ids.intersection(event_ids):
            raise ValueError('Duplicate or missing event evidence')
        ids.update(event_ids)
        samples = [json.loads(line) for line in raw.splitlines() if json.loads(line)['kind'] == 'sample']
        if any(r.get('error_type') or r['vmware'][0]['power_state'] != 'POWERED_ON' for r in samples):
            raise ValueError('Source errors or failed VMware negative control')
        last = samples[-1]
        if not last['probe']['success'] or last['checkmk'][0][1] != 0 or last['checkmk_services'][0][2] != 0:
            raise ValueError('Recovery not observed in the frozen snapshot')
        observed_events = {e['id']: e for e in last['aegissoc']['events']}
        if any(observed_events.get(e['id']) != e for e in report['events']):
            raise ValueError('Reported events differ from the frozen capture')
        observed_links = [l for l in last['aegissoc']['links'] if l['event_id'] in event_ids]
        if observed_links != report['links']:
            raise ValueError('Reported links differ from the frozen capture')
        generated_ports = {str(p['source_port']) for p in report['intervention']['packets']}
        lines = report['source_evidence']['original_filterlog']
        fields = [re.search(r'filterlog(?:\[\d+\])?:\s*(.*)', line)[1].split(',') for line in lines]
        if len(fields) != 25 or {f[20] for f in fields} != generated_ports or any(
            f[6] != 'block' or f[18:20] != ['192.168.254.105', '192.168.254.1'] or f[21] != '45678' for f in fields):
            raise ValueError('Original filterlog records do not reconcile with the packet manifest')
        metrics = report['metrics']
        expected_counts = {'PFSENSE_BLOCK_BURST': 25, 'CHECKMK_HOST_DOWN': 1, 'CHECKMK_SERVICE_CRITICAL': 1}
        if {key: sum(m['rule_key'] == key for m in metrics) for key in expected_counts} != expected_counts or len(metrics) != 27:
            raise ValueError('Rule-level oracle mismatch')
        if {(m['event_id'], m['rule_key']) for m in metrics} != {(l['event_id'], l['rule_key']) for l in report['links']}:
            raise ValueError('Reported metrics do not match the observed evidence links')
        reports.append(report)
    summary = {'kind': 'verified real endpoint-connectivity experiment; browser visibility not measured',
               'generated_utc': datetime.datetime.now(datetime.timezone.utc).isoformat(),
               'completed_trials': 10, 'unique_normalized_events': len(ids),
               'counts': {key: sum(r['counts'][key] for r in reports) for key in reports[0]['counts']},
               'precision_percent_in_sample': 100, 'recall_percent_in_sample': 100,
               'per_rule': {}, 'trials': [],
               'configuration': {'aegissoc_poll_seconds': 2, 'correlation_seconds': 1,
                                 'checkmk_host_seconds': 1, 'checkmk_ping_service_seconds': 1,
                                 'icmp_packets': 3, 'icmp_timeout_seconds': 1,
                                 'minimum_burst_separation_seconds': 125},
               'limitations': ['One reserved endpoint; this does not reproduce an entire segment outage.',
                               'Precision, recall and packet reconciliation are restricted to this selected sample and oracle.',
                               'Persistence and evidence links are observed; browser rendering and SUS are not measured.',
                               'Latency bounds express sampling uncertainty, not confidence intervals.',
                               'UDP guest-send latency assumes synchronized clocks; instantaneous checks do not bound historical clock error.',
                               'Connectivity combines actual logged UDP blocking and a separate controlled endpoint disconnect; it does not establish causal blocking of all connectivity.']}
    all_metrics = [m for r in reports for m in r['metrics']]
    for key in ['PFSENSE_BLOCK_BURST', 'CHECKMK_HOST_DOWN', 'CHECKMK_SERVICE_CRITICAL']:
        metrics = [m for m in all_metrics if m['rule_key'] == key]
        item = {'samples': len(metrics), 'median_persistence_to_link_seconds': statistics.median(m['persistence_to_link_seconds'] for m in metrics)}
        if key == 'PFSENSE_BLOCK_BURST':
            item['median_guest_send_to_persistence_seconds_assuming_synchronized_clocks'] = statistics.median(m['guest_send_to_persistence_seconds_assuming_synchronized_clocks'] for m in metrics)
        else:
            item['median_persistence_seconds_bounds'] = [statistics.median(m['physical_persistence_latency_bounds_seconds'][i] for m in metrics) for i in (0, 1)]
            item['median_evidence_link_seconds_bounds'] = [statistics.median(m['physical_persistence_latency_bounds_seconds'][i] + m['persistence_to_link_seconds'] for m in metrics) for i in (0, 1)]
        summary['per_rule'][key] = item
    for report in reports:
        summary['trials'].append({key: report[key] for key in ['trial', 'snapshot_file', 'snapshot_sha256', 'counts', 'network_loss_bounds_utc', 'metrics']})
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(summary, indent=2) + '\n')
    print(json.dumps({k: summary[k] for k in ['completed_trials', 'unique_normalized_events', 'counts', 'per_rule']}, indent=2))


if __name__ == '__main__':
    main()
