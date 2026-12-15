#!/usr/bin/env python3
"""Independently reconcile CIDR egress source, links, recovery and visible DOM."""
import argparse,datetime as dt,hashlib,importlib.util,json,statistics
from pathlib import Path
from zoneinfo import ZoneInfo
spec=importlib.util.spec_from_file_location('egress',Path(__file__).with_name('run-lab-segment-egress.py'));oracle=importlib.util.module_from_spec(spec);spec.loader.exec_module(oracle)
def stamp(v):return dt.datetime.fromisoformat(v).timestamp()
def summarize(root):
 oracle.ROOT=root
 browser=root/'browser-v2';raw=(browser/'rendered-rows.jsonl').read_bytes();views=[json.loads(x) for x in raw.splitlines()]
 if any(v['kind'] in ['fatal','browser_error','request_failed','api_response_error'] for v in views):raise ValueError('Browser failure needs explicit review')
 if {v['resource'] for v in views if v['kind']=='page_ready'}!={'events','incidents'}:raise ValueError('Both pages required')
 def offsets(files,key):
  values=[json.loads(f.read_text())[key] for f in files];return [min(v[0] for v in values),max(v[1] for v in values)]
 co=offsets([browser/f'clock-{p}.json' for p in ['before','after']],'collector_minus_observer_seconds_bounds')
 go=offsets([root/f'segment-egress-{run}-guest-clock-before.json' for run in ['04','06']],'offset_bounds')
 def visible(resource,id,after,cell=None):
  candidates=[]
  for r in views:
   if r['kind']!='rendered' or r['resource']!=resource or stamp(r['browser_utc'])<after:continue
   if r['visibility']!='visible' or abs(r['browser_epoch_ms']/1000-stamp(r['browser_utc']))>.05:raise ValueError('Invalid render clock/visibility')
   for v in r['rows']:
    if v['id']==id and (cell is None or v['cells'][6]==cell):candidates.append(r['browser_epoch_ms']/1000)
  if not candidates:raise ValueError(f'Missing actually visible {resource} {id} / {cell}')
  return min(candidates)
 totals={};trials=[];unique=set()
 for n in range(1,11):
  t=json.loads((root/f'seg-egress-trial-{n+10:02d}.json').read_text());snap=(root/t['snapshot_file']).read_bytes()
  if hashlib.sha256(snap).hexdigest()!=t['snapshot_sha256']:raise ValueError('Source snapshot changed')
  samples=[r for r in map(json.loads,snap.splitlines()) if r['kind']=='sample'];v=oracle.classify(samples,t['activation'],t['packets'])
  if any(any(source['health']!='healthy' for source in sample['aegissoc']['sources']) for sample in samples):raise ValueError('Source health negative control failed')
  if not v or v['counts']!=t['counts'] or {e['id'] for e in v['events']}!={e['id'] for e in t['events']}:raise ValueError('Oracle mismatch')
  if not t['restoration']['result'].get('changed') or not t['restoration']['result'].get('restored'):raise ValueError('Actual automatic restoration missing')
  native=t['original_filterlog'];ports={str(p['source_port']) for p in t['packets']['packets']}
  parsed=[line.split(']: ',1)[1].split(',') for line in native]
  if len(parsed)!=25 or {p[20] for p in parsed}!=ports or any(p[3]!='1794162063' or p[6]!='block' or p[18:20]!=['192.168.254.105','192.168.250.110'] or p[21]!='45678' for p in parsed):raise ValueError('Original filterlog tuples do not reconcile')
  after=stamp(t['activation']['request_started_utc'])-.5;linked={l['event_id'] for l in t['links']};times=[];metrics=[]
  sent={str(p['source_port']):stamp(p['sent_utc']) for p in t['packets']['packets']}
  for e in t['events']:
   if e['id'] in unique:raise ValueError('Evidence reused across trials')
   unique.add(e['id']);at=visible('events',e['id'],after);m={'id':e['id'],'source':e['source'],'visible_browser_epoch':at}
   if e['id'] in linked:times.append(visible('events',e['id'],after,'Vinculado a incidente'))
   if e['source']=='pfsense-suricata':
    origin=sent[e['normalized_data']['srcPort']];m['packet_to_visible_seconds_bounds']=[at+o-origin for o in go]
   else:m['normalized_detection_to_visible_seconds_bounds']=[at+o-stamp(e['occurred_at']) for o in co]
   metrics.append(m)
  cases={}
  for l in t['links']:cases.setdefault(l['incident_id'],[]).append(l['event_id'])
  case_views=[]
  for id,ids in cases.items():
   latest=max(stamp(e['occurred_at']) for e in t['events'] if e['id'] in ids);date=dt.datetime.fromtimestamp(latest,ZoneInfo('America/Santiago')).strftime('%d-%m-%Y, %H:%M:%S');at=visible('incidents',id,after,date);times.append(at);case_views.append({'id':id,'last_seen_displayed':date,'visible_browser_epoch':at})
  ready=max(times);lo,hi=map(stamp,t['network_loss_collector_utc_bounds']);critical_native={sample['checkmk_service'][0][3] for sample in samples if sample['checkmk_service'] and sample['checkmk_service'][0][2]==2}
  if len(critical_native)!=1:raise ValueError('Native critical transition must be unique')
  native_critical=critical_native.pop()
  packet_metrics=[m['packet_to_visible_seconds_bounds'] for m in metrics if 'packet_to_visible_seconds_bounds' in m]
  for k,val in t['counts'].items():totals[k]=totals.get(k,0)+val
  trials.append({'trial':n,'label':t['label'],'snapshot_sha256':t['snapshot_sha256'],'loss_to_all_linked_rows_and_cases_seconds_bounds':[ready+co[0]-hi,ready+co[1]-lo],'worst_packet_to_visible_seconds_bounds':[max(v[i] for v in packet_metrics) for i in [0,1]],'native_checkmk_critical_epoch_seconds':native_critical,'native_checkmk_critical_to_all_rendered_seconds_bounds':[ready+co[0]-native_critical-1,ready+co[1]-native_critical],'events':metrics,'incident_rows':case_views,'restoration':t['restoration']['result'],'background_events':[{'id':e['id'],'title':e['title']} for e in t.get('background_events',[])]})
 def stats(key):
  v=[t[key] for t in trials];median=[statistics.median(x[i] for x in v) for i in [0,1]]
  return {'samples':10,'median_seconds_bounds':median,'minimum_seconds_bounds':[min(x[i] for x in v) for i in [0,1]],'maximum_seconds_bounds':[max(x[i] for x in v) for i in [0,1]],'criterion_5_seconds':'met_within_measured_bounds' if median[1]<=5 else 'not_met' if median[0]>5 else 'indeterminate'}
 return {'version':'1.16.9','series':'segment-egress-04 continued as segment-egress-06 without repeating trials','completed_trials':10,'counts':totals,'unique_events':len(unique),'collector_minus_browser_seconds_bounds':co,'guest_minus_browser_seconds_bounds':go,'browser_evidence_sha256':hashlib.sha256(raw).hexdigest(),'timings':{k:stats(k) for k in ['loss_to_all_linked_rows_and_cases_seconds_bounds','worst_packet_to_visible_seconds_bounds','native_checkmk_critical_to_all_rendered_seconds_bounds']},'trials':trials,'limitations':['CIDR-scoped egress interruption toward one external control IP, not all destinations or a layer-2 outage. Established administration flows are preserved.','The Checkmk active TCP probe runs on collector .254.5; its service is attached to the guest asset to represent shared-segment egress. Guest .254.105 independently emits blocked UDP.','Checkmk normalized occurred_at is poll detection time, not native transition time. Secondary native timing uses independently captured Livestatus last_state_change with a full one-second precision interval. It does not replace physical-loss timing.','Primary origin is the interval between last successful and first failed independent TCP probe, not the earlier configuration command. Recovery OK rows are verified separately and excluded from initial incident latency.','Guest clock calibrated before the series; stable offset assumed. Collector offset bounds include pre/post measurements.','Real Chrome viewport clipping and automated table scrolling; its cost is included. Does not measure physical displays or human perception.','Retained correlation windows, one explicit 26-link per-trial oracle; no general attack or global false-positive claim. Extra collector traffic is outside the target-asset oracle.','Trial5 halted on an unrelated Wazuh533 event. Explicit review found no links; it is retained separately, the same trial is scored without repetition, and only the remaining trials6..10 continued in RUN06 (RUN05 stopped before any intervention due to a controller variable-name error).','Earlier pilot01 failed and was manually restored. Pilot02/trials01..02 used incomplete viewport instrumentation and remain diagnostic evidence. Final pilot04 is not among ten scored repetitions.']}
def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--root',type=Path,required=True);p.add_argument('--output',type=Path,required=True);a=p.parse_args();r=summarize(a.root);a.output.write_text(json.dumps(r,indent=2)+'\n');print(json.dumps({k:r[k] for k in ['completed_trials','counts','timings']},indent=2))
if __name__=='__main__':main()
