#!/usr/bin/env python3
"""Save a verified shutdown phase from local read-only lab capture files."""
import argparse
import datetime
import hashlib
import json
from pathlib import Path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--trial', type=int, required=True)
    parser.add_argument('--root', type=Path, default=Path.home() / '.local/state/aegissoc/validation/2026-11-08')
    args = parser.parse_args()
    root = args.root
    progress_path = root / 'availability-series-01-progress.json'
    progress = json.loads(progress_path.read_text())
    stem = f'availability-series-01-trial-{args.trial:02d}'
    result_path = root / (stem + '-shutdown.json')
    if result_path.exists():
        print(json.dumps({'already_recorded': True, 'trial': args.trial}))
        return
    if progress['next_trial'] != args.trial or progress['completed_cycles'] != args.trial - 1:
        raise RuntimeError('Trial does not match recorded progress')
    stamp = datetime.datetime.fromisoformat
    cutoff = stamp(progress['next_trial_not_before_utc'])
    raw = Path(progress['capture_file']).read_bytes()
    complete = raw[:raw.rfind(b'\n') + 1]
    rows = [json.loads(line) for line in complete.splitlines()]
    trial_rows = [r for r in rows if r['kind'] == 'sample' and stamp(r['observer_received_utc']) >= cutoff]
    samples = [r for r in trial_rows if not r.get('error_type')]
    last = samples[-1]
    age = (datetime.datetime.now(datetime.timezone.utc) - stamp(last['observer_received_utc'])).total_seconds()
    if not 0 <= age <= 15:
        raise RuntimeError('Fresh, successful capture is required')
    if last['probe']['success'] or last['vmware'][0]['power_state'] != 'POWERED_OFF' or last['checkmk'][0][1] != 1:
        print(json.dumps({'shutdown_pending': True, 'trial': args.trial}))
        return
    fail = next(i for i, r in enumerate(samples) if not r['probe']['success'])
    if fail == 0 or len(samples) - fail < 2 or any(r['probe']['success'] for r in samples[fail:]):
        raise RuntimeError('Stable responding baseline followed by sustained loss is required')
    off = next(i for i, r in enumerate(samples) if r['vmware'][0]['power_state'] == 'POWERED_OFF')
    if off == 0:
        raise RuntimeError('An observed ON baseline is required')
    network = [samples[fail - 1]['probe']['started_utc'], samples[fail]['probe']['finished_utc']]
    power = [samples[off - 1]['source_request_start_utc'], samples[off]['source_request_end_utc']]
    service = last.get('checkmk_services', [])
    if not service or service[0][4] < stamp(network[1]).timestamp():
        print(json.dumps({'native_ping_check_pending': True, 'trial': args.trial}))
        return
    expected = {'VMWARE_VM_POWERED_OFF', 'CHECKMK_HOST_DOWN'}
    if any(r.get('checkmk_services') and r['checkmk_services'][0][2] == 2 for r in samples):
        expected.add('CHECKMK_SERVICE_CRITICAL')
    data = last['aegissoc']
    events = [e for e in data['events'] if stamp(e['received_at']) >= cutoff]
    ids = {e['id'] for e in events}
    links = [link for link in data['links'] if link['event_id'] in ids]
    observed = {link['rule_key'] for link in links}
    if observed != expected or len(links) != len(expected):
        print(json.dumps({'links_need_review_or_are_pending': True, 'trial': args.trial,
                          'missing': sorted(expected - observed), 'unexpected': sorted(observed - expected)}))
        return
    metrics = []
    for event in events:
        matched = [link for link in links if link['event_id'] == event['id']]
        if not matched:
            continue
        origin = power if event['source'] == 'vmware' else network
        link = matched[0]
        metrics.append({'source': event['source'], 'type': event['normalized_data'].get('serviceName', 'vm-power'),
                        'event_id': event['id'], 'rule_key': link['rule_key'], 'received_at': event['received_at'],
                        'linked_at': link['added_at'], 'origin_bounds_utc': origin,
                        'origin_definition': 'VMware power-off observation window' if event['source'] == 'vmware'
                        else 'independent ICMP loss window; includes Checkmk detection time',
                        'persistence_latency_bounds_seconds': [round((stamp(event['received_at']) - stamp(origin[1])).total_seconds(), 6),
                                                               round((stamp(event['received_at']) - stamp(origin[0])).total_seconds(), 6)],
                        'persistence_to_link_seconds': round((stamp(link['added_at']) - stamp(event['received_at'])).total_seconds(), 6)})
        # Preserve the raw observation interval. Persistence can precede our
        # first OFF observation, so its raw lower bound can be negative.
        lower, upper = metrics[-1]['persistence_latency_bounds_seconds']
        metrics[-1]['physical_persistence_latency_bounds_seconds'] = [max(0, lower), upper] if upper >= 0 else None
        metrics[-1]['requires_time_origin_review'] = upper < 0
    report = {'kind': f'real availability series 1; trial {args.trial} shutdown phase', 'trial': args.trial,
              'planned_trials': progress['planned_cycles'], 'completed_cycle': False,
              'trial_not_before_utc': progress['next_trial_not_before_utc'],
              'source_probe_loss_bounds_utc': network, 'vmware_power_off_bounds_utc': power,
              'metrics': metrics, 'expected_rules': sorted(expected), 'correct_links': len(links),
              'missing_expected_rules': [], 'unexpected_rules': [], 'recovery_pending': True,
              'uncorrelated_events': [e for e in events if not any(link['event_id'] == e['id'] for link in links)],
              'capture_error_samples': sum(bool(r.get('error_type')) for r in trial_rows),
              'snapshot_sha256': hashlib.sha256(complete).hexdigest(),
              'limitations': ['Database persistence is observed, not browser visibility.',
                              'Sampling gives latency bounds rather than exact physical times.',
                              'PING service retains its 60-second interval.']}
    (root / (stem + '-shutdown-snapshot.jsonl')).write_bytes(complete)
    result_path.write_text(json.dumps(report, indent=2, ensure_ascii=False) + '\n')
    progress['pending_recovery_trial'] = args.trial
    progress_path.write_text(json.dumps(progress, indent=2) + '\n')
    print(json.dumps(report, ensure_ascii=False))


if __name__ == '__main__':
    main()
