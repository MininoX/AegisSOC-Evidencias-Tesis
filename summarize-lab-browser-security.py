#!/usr/bin/env python3
"""Verify real source/DB/browser evidence; retain timing bounds and failed goals."""
import argparse,datetime as dt,hashlib,importlib.util,json,statistics
from pathlib import Path
from zoneinfo import ZoneInfo
spec=importlib.util.spec_from_file_location('oracle',Path(__file__).with_name('run-lab-security-series.py'));oracle=importlib.util.module_from_spec(spec);spec.loader.exec_module(oracle)
def stamp(x):return dt.datetime.fromisoformat(x).timestamp()
def summarize(root,series):
 protocol=json.loads((root/(series+'-protocol.json')).read_text())
 rows=[json.loads(x) for x in (root/'rendered-rows.jsonl').read_text().splitlines()]
 if any(r['kind'] in ['fatal','browser_error'] for r in rows):raise ValueError('Browser errors require review')
 clocks=[json.loads((root/f'clock-{phase}.json').read_text()) for phase in ['before','after']]
 offset=[min(c['collector_minus_observer_seconds_bounds'][0] for c in clocks),max(c['collector_minus_observer_seconds_bounds'][1] for c in clocks)]
 # A union conservatively retains pre/post transport uncertainty rather than
 # narrowing the range by assuming a perfectly constant clock offset.
 def visible(resource,id,date=None,correlated=False):
  found=[]
  for r in rows:
   if r['kind']!='rendered' or r['resource']!=resource:continue
   if r['visibility']!='visible':raise ValueError('Hidden rows cannot count')
   for v in r['rows']:
    if v['id']!=id or (date and v['cells'][6]!=date) or (correlated and v['cells'][6]!='Vinculado a incidente'):continue
    if abs(r['browser_epoch_ms']/1000-stamp(r['browser_utc']))>.05:raise ValueError('Browser monotonic/wall-clock disagreement')
    found.append(r['browser_epoch_ms']/1000)
  if not found:raise ValueError(f'No rendered {resource} evidence for {id} / {date}')
  return min(found)
 trials=[];event_ids=set();counts={}
 for n in range(1,11):
  p=root/(f'{series}-trial-{n:02d}.json');t=json.loads(p.read_text());snap=root/t['snapshot_file']
  if hashlib.sha256(snap.read_bytes()).hexdigest()!=t['snapshot_sha256']:raise ValueError('Snapshot hash mismatch')
  captured=[json.loads(x) for x in snap.read_text().splitlines()]
  checked=oracle.classify(captured,t['stimuli'],t['source_evidence'])
  if not checked or checked['counts']!=t['counts'] or {e['id'] for e in checked['events']}!={e['id'] for e in t['events']}:raise ValueError('Source/DB oracle mismatch')
  start=stamp(t['stimuli']['attempts'][0]['started_utc']);end=stamp(t['stimuli']['attempts'][-1]['finished_utc'])
  appearances=[];metrics=[]
  for e in t['events']:
   if e['id'] in event_ids:raise ValueError('An event was counted twice')
   event_ids.add(e['id']);at=visible('events',e['id']);correlated=visible('events',e['id'],correlated=True);appearances.append(correlated)
   if e['source']=='wazuh':bounds=[at+offset[0]-end,at+offset[1]-start];origin='Whole five-SSH-attempt physical interval; conservative per-event origin, not Wazuh manager analysis timestamp'
   else:bounds=[at-stamp(t['stimuli']['packet']['sent_utc'])]*2;origin='Local UDP send-call start and same-host browser clock'
   metrics.append({'id':e['id'],'source':e['source'],'visible_browser_epoch':at,'visible_correlated_browser_epoch':correlated,'source_to_visible_seconds_bounds':bounds,'origin':origin})
  cases={}
  for l in t['links']:cases.setdefault(l['incident_id'],[]).append(l['event_id'])
  case_times=[];case_views=[]
  for id,ids in cases.items():
   latest=max(stamp(e['occurred_at']) for e in t['events'] if e['id'] in ids)
   expected=dt.datetime.fromtimestamp(latest,ZoneInfo('America/Santiago')).strftime('%d-%m-%Y, %H:%M:%S')
   at=visible('incidents',id,date=expected);case_times.append(at);case_views.append({'id':id,'last_seen_displayed':expected,'visible_browser_epoch':at})
  ready=max(appearances+case_times)
  for k,v in t['counts'].items():counts[k]=counts.get(k,0)+v
  trials.append({'trial':n,'snapshot_sha256':t['snapshot_sha256'],'metrics':metrics,'incident_rows':case_views,'first_ssh_to_all_rendered_seconds_bounds':[ready+o-start for o in offset],'last_ssh_to_all_rendered_seconds_bounds':[ready+o-end for o in offset],'all_events_source_to_visible_seconds_bounds':[max(m['source_to_visible_seconds_bounds'][i] for m in metrics) for i in [0,1]],'first_ssh_to_all_links_seconds':t['first_ssh_start_to_all_links_seconds']})
 def stats(key):
  values=[t[key] for t in trials];median=[statistics.median(v[i] for v in values) for i in [0,1]]
  return {'samples':10,'median_seconds_bounds':median,'minimum_seconds_bounds':[min(v[i] for v in values) for i in [0,1]],'maximum_seconds_bounds':[max(v[i] for v in values) for i in [0,1]],'criterion_5_seconds':'met_within_measured_bounds' if median[1]<=5 else 'not_met' if median[0]>5 else 'indeterminate_with_clock_origin_uncertainty'}
 return {'kind':'Ten real SSH/diagnostic-IDS repetitions with independently observed Chromium rendered rows','series':series,'version':protocol['version'],'completed_trials':10,'counts':counts,'unique_events':len(event_ids),'clock_offset_seconds_bounds':offset,'browser_evidence_sha256':hashlib.sha256((root/'rendered-rows.jsonl').read_bytes()).hexdigest(),'timings':{k:stats(k) for k in ['first_ssh_to_all_rendered_seconds_bounds','last_ssh_to_all_rendered_seconds_bounds','all_events_source_to_visible_seconds_bounds']},'trials':trials,'limitations':['Headless Chrome engine, not a physical display or human usability test.','A row within the viewport is measured after two animation frames; incident detail evidence is checked separately.','Primary scenario origin is first SSH attempt start; last-attempt timing is secondary and never replaces it.','Per-Wazuh-event physical occurrence is conservatively bounded by the complete five-attempt interval; native manager analysis timestamp is not substituted.','Pre/post SSH clock-offset bounds include transport/scheduling uncertainty.','Specific IDS diagnostic signature and retained correlation windows; not general attack accuracy or independent cold-start cases.','These trials do not measure a segment outage or availability power-off.']}
def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--root',type=Path,required=True);p.add_argument('--series',required=True);p.add_argument('--output',type=Path,required=True);a=p.parse_args();r=summarize(a.root,a.series);a.output.write_text(json.dumps(r,indent=2)+'\n');print(json.dumps({k:r[k] for k in ['version','completed_trials','counts','timings']},indent=2))
if __name__=='__main__':main()
