#!/usr/bin/env python3
"""Verify and persist one recovered trial from the existing read-only recording.

Only writes local evidence/progress files; never operates VMs or monitoring.
"""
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
    result_path = root / (stem + '-recovery.json')
    if result_path.exists():
        print(json.dumps({'already_recorded': True, 'trial': args.trial, 'progress': progress}))
        return
    if progress['next_trial'] != args.trial or progress['completed_cycles'] != args.trial - 1:
        raise RuntimeError('Trial does not match recorded progress')
    shutdown = json.loads((root / (stem + '-shutdown.json')).read_text())
    if shutdown['trial'] != args.trial or not shutdown['recovery_pending']:
        raise RuntimeError('A verified shutdown is required before recovery')
    raw = Path(progress['capture_file']).read_bytes()
    # A live writer may be appending its final line. Preserve complete lines only.
    complete = raw[:raw.rfind(b'\n') + 1]
    rows = [json.loads(line) for line in complete.splitlines()]
    last = next(row for row in reversed(rows) if row['kind'] == 'sample')
    stamp = datetime.datetime.fromisoformat
    age = (datetime.datetime.now(datetime.timezone.utc) - stamp(last['observer_received_utc'])).total_seconds()
    if not 0 <= age <= 15 or last.get('error_type'):
        raise RuntimeError('Fresh, successful capture is required')
    states = {'probe': last['probe']['success'], 'vmware': last['vmware'][0]['power_state'],
              'host': last['checkmk'][0][1], 'ping': last['checkmk_services'][0][2]}
    if states != {'probe': True, 'vmware': 'POWERED_ON', 'host': 0, 'ping': 0}:
        print(json.dumps({'recovery_pending': True, 'trial': args.trial, 'states': states}))
        return
    cutoff = stamp(progress['next_trial_not_before_utc'])
    events = [e for e in last['aegissoc']['events'] if stamp(e['received_at']) >= cutoff]
    ids = {e['id'] for e in events}
    links = [link for link in last['aegissoc']['links'] if link['event_id'] in ids]
    expected = set(shutdown['expected_rules'])
    if {link['rule_key'] for link in links} != expected or len(links) != len(expected):
        raise RuntimeError('Link changes need review before closing this trial')
    recovery = [e for e in events if e['normalized_data'].get('vmPowerState') == 'POWERED_ON'
                or e['normalized_data'].get('checkmkState') in ('UP', 'OK')]
    expected_count = 3 if 'CHECKMK_SERVICE_CRITICAL' in expected else 2
    if len(recovery) != expected_count:
        print(json.dumps({'recovery_events_pending': True, 'trial': args.trial,
                          'expected': expected_count, 'observed': len(recovery)}))
        return
    report = {'kind': f'real availability series 1; trial {args.trial} completed',
              'trial': args.trial, 'planned_trials': progress['planned_cycles'], 'completed_cycle': True,
              'verified_at_utc': last['observer_received_utc'], 'states': states, 'recovery_events': recovery,
              'incident_numbers': sorted({link['incident_number'] for link in links}),
              'extra_incidents_during_recovery': 0, 'snapshot_sha256': hashlib.sha256(complete).hexdigest()}
    (root / (stem + '-complete-snapshot.jsonl')).write_bytes(complete)
    result_path.write_text(json.dumps(report, indent=2, ensure_ascii=False) + '\n')
    progress.update(completed_cycles=args.trial, next_trial=args.trial + 1,
                    next_trial_not_before_utc=last['observer_received_utc'], last_recovery=states)
    if args.trial == progress['planned_cycles']:
        progress.update(series_complete=True, next_trial=None)
    progress.pop('pending_recovery_trial', None)
    progress_path.write_text(json.dumps(progress, indent=2) + '\n')
    print(json.dumps(report, ensure_ascii=False))


if __name__ == '__main__':
    main()
