#!/usr/bin/env python3
"""Verify all ten availability trials and summarize persistence latency bounds.

This does not measure browser visibility or validate the other thesis scenarios.
"""
import argparse
import datetime
import hashlib
import json
from pathlib import Path
import statistics


def sha256(path):
    digest = hashlib.sha256()
    with path.open('rb') as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            digest.update(chunk)
    return digest.hexdigest()


def summarize(root):
    progress = json.loads((root / 'availability-series-01-progress.json').read_text())
    if progress['completed_cycles'] != 10 or progress['planned_cycles'] != 10:
        raise ValueError('All ten shutdown/recovery cycles must be complete')
    trials = []
    categories = {}
    event_ids = set()
    counts = {'tp': 0, 'fn': 0, 'fp': 0, 'uncorrelated_events': 0, 'capture_error_samples': 0,
              'additional_recovery_incidents': 0, 'recovery_events': 0}
    for number in range(1, 11):
        stem = f'availability-series-01-trial-{number:02d}'
        shutdown = json.loads((root / (stem + '-shutdown.json')).read_text())
        recovery = json.loads((root / (stem + '-recovery.json')).read_text())
        if shutdown['trial'] != number or recovery['trial'] != number or not recovery['completed_cycle']:
            raise ValueError('Inconsistent trial metadata')
        verified = {}
        for phase, report, suffix in [('shutdown', shutdown, '-shutdown-snapshot.jsonl'),
                                      ('recovery', recovery, '-complete-snapshot.jsonl')]:
            digest = sha256(root / (stem + suffix))
            if digest != report['snapshot_sha256']:
                raise ValueError(f'Trial {number}: {phase} snapshot checksum mismatch')
            verified[phase] = digest
        expected = set(shutdown['expected_rules'])
        observed = {m['rule_key'] for m in shutdown['metrics']}
        if observed != expected or len(shutdown['metrics']) != len(expected):
            raise ValueError(f'Trial {number}: event-level oracle needs review')
        counts['tp'] += shutdown['correct_links']
        counts['fn'] += len(shutdown['missing_expected_rules'])
        counts['fp'] += len(shutdown['unexpected_rules'])
        counts['uncorrelated_events'] += len(shutdown.get('uncorrelated_events', []))
        counts['capture_error_samples'] += shutdown.get('capture_error_samples', 0)
        counts['additional_recovery_incidents'] += recovery.get('extra_incidents_during_recovery', 0)
        counts['recovery_events'] += len(recovery['recovery_events'])
        metrics = []
        for metric in shutdown['metrics']:
            if metric['event_id'] in event_ids:
                raise ValueError('Evidence was counted in more than one trial')
            event_ids.add(metric['event_id'])
            raw_lower, upper = metric['persistence_latency_bounds_seconds']
            if upper < 0 or raw_lower > upper or metric['persistence_to_link_seconds'] < 0:
                raise ValueError('Time origin inconsistency needs review')
            lower = max(0, raw_lower)
            item = {**metric, 'physical_persistence_latency_bounds_seconds': [lower, upper]}
            metrics.append(item)
            categories.setdefault(metric['rule_key'], []).append(item)
        trials.append({'trial': number, 'shutdown_snapshots_verified': verified,
                       'recovered_at_utc': recovery['verified_at_utc'], 'metrics': metrics,
                       'recovery_event_ids': [e['id'] for e in recovery['recovery_events']]})
    statistics_by_rule = {}
    for key, metrics in categories.items():
        if len(metrics) != 10:
            raise ValueError('Each observed rule must have ten samples in this series')
        intervals = [m['physical_persistence_latency_bounds_seconds'] for m in metrics]
        median = [statistics.median(v[i] for v in intervals) for i in (0, 1)]
        statistics_by_rule[key] = {
            'samples': len(metrics), 'median_persistence_seconds_bounds': median,
            'minimum_persistence_seconds_bounds': [min(v[i] for v in intervals) for i in (0, 1)],
            'maximum_persistence_seconds_bounds': [max(v[i] for v in intervals) for i in (0, 1)],
            'median_persistence_to_link_seconds': statistics.median(m['persistence_to_link_seconds'] for m in metrics),
            'median_threshold_5s': 'met_for_database_persistence' if median[1] <= 5 else
                                    'not_met' if median[0] > 5 else 'indeterminate_due_to_sampling',
        }
    if not counts['tp']:
        raise ValueError('No classified links')
    return {'kind': 'real-source availability experiment; database persistence only',
            'generated_utc': datetime.datetime.now(datetime.timezone.utc).isoformat(),
            'completed_cycles': 10, 'asset': 'CentOS10_BASE', 'counts': counts,
            'unique_correlated_events': len(event_ids),
            'recall_percent_in_sample': 100 * counts['tp'] / (counts['tp'] + counts['fn']),
            'precision_percent_in_sample': 100 * counts['tp'] / (counts['tp'] + counts['fp']),
            'per_rule': statistics_by_rule, 'trials': trials,
            'configuration': {'aegissoc_poll_seconds': 2, 'correlation_seconds': 1,
                              'checkmk_host_check_seconds': 1, 'checkmk_ping_service_seconds': 60,
                              'checkmk_icmp_packets': 3, 'checkmk_icmp_timeout_seconds': 1},
            'limitations': [
                'One asset and availability scenario; connectivity/security scenarios are not measured here.',
                'Persistence in PostgreSQL is observed; browser rendering is not measured.',
                'Latency has sampling uncertainty; median bounds are not point estimates or confidence intervals.',
                'VMware uses its OFF transition; host/PING use independent network-loss observations.',
                'A negative raw lower bound reflects observation overlap; physical bounds intersect it with nonnegative latency.',
                'Precision and recall apply to the prespecified oracle and this selected sample, not all production traffic.',
                'PING service latency exceeds five seconds; five-second consolidation/visibility across all signals is not established.',
                'No SUS participant responses were collected.',
            ]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path.home() / '.local/state/aegissoc/validation/2026-11-08')
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    result = summarize(args.root)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2, ensure_ascii=False) + '\n')
    print(json.dumps({k: result[k] for k in ('completed_cycles', 'counts', 'per_rule', 'recall_percent_in_sample', 'precision_percent_in_sample')}, ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
