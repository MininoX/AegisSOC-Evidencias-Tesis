#!/usr/bin/env python3
"""Verify ten actual VM cycles and rendered primary availability signals."""
import argparse,datetime as dt,hashlib,json,statistics
from collections import Counter
from pathlib import Path
from zoneinfo import ZoneInfo
def stamp(s):return dt.datetime.fromisoformat(s).timestamp()
def summarize(root):
 rows=[json.loads(x) for x in (root/'rendered-rows.jsonl').read_text().splitlines()]
 def visible(resource,id,date=None,correlated=False):
  seen=[]
  for r in rows:
   if r['kind']!='rendered' or r['resource']!=resource:continue
   for v in r['rows']:
    if v['id']!=id or (date and v['cells'][6]!=date) or (correlated and v['cells'][6]!='Vinculado a incidente'):continue
    if r['visibility']!='visible':raise ValueError('Hidden browser row')
    if abs(r['browser_epoch_ms']/1000-stamp(r['browser_utc']))>.05:raise ValueError('Browser clocks disagree')
    seen.append(r['browser_epoch_ms']/1000)
  if not seen:raise ValueError('Missing rendered evidence '+id)
  return min(seen)
 trials=[];ids=set();additional=Counter();per_rule={}
 expected={'VMWARE_VM_POWERED_OFF','CHECKMK_HOST_DOWN','CHECKMK_SERVICE_CRITICAL'}
 for n in range(1,11):
  t=json.loads((root/f'availability-visible-02-trial-{n:02d}.json').read_text());power=t['power'];raw=(root/t['snapshot_file']).read_bytes()
  if hashlib.sha256(raw).hexdigest()!=t['snapshot_sha256']:raise ValueError('Snapshot checksum mismatch')
  snap=[json.loads(x) for x in raw.splitlines()];samples=[r for r in snap if r['kind']=='sample']
  if any(r.get('error_type') for r in samples):raise ValueError('Source capture errors')
  if not all(r['probe']['success'] and r['vmware'][0]['power_state']=='POWERED_ON' and r['checkmk'][0][1]==0 and r['checkmk_services'][0][2]==0 for r in samples[-3:]):raise ValueError('Recovery incomplete')
  if sum(not r['probe']['success'] for r in samples)<2:raise ValueError('No independently observed sustained network loss')
  watchdog=json.loads((root/f'availability-visible-02-trial-{n:02d}-power.watchdog.json').read_text())
  if watchdog.get('after')!='POWERED_ON' or power['final_state']!='POWERED_ON':raise ValueError('Restoration not independently confirmed')
  if set(t['primary_events'])!=expected:raise ValueError('Primary oracle incomplete')
  last=samples[-1]['aegissoc'];last_events={e['id']:e for e in last['events']};last_links={(l['event_id'],l['rule_key']):l for l in last['links']}
  metrics=[];ready=[]
  for rule,e in t['primary_events'].items():
   if e!=last_events.get(e['id']) or e['id'] in ids:raise ValueError('Event mismatch or duplicate evidence')
   ids.add(e['id']);link=last_links.get((e['id'],rule))
   if not link:raise ValueError('Missing primary relation')
   at=visible('events',e['id']);linked=visible('events',e['id'],correlated=True)
   date=dt.datetime.fromtimestamp(stamp(e['occurred_at']),ZoneInfo('America/Santiago')).strftime('%d-%m-%Y, %H:%M:%S')
   case_at=visible('incidents',link['incident_id'],date=date);ready.extend([linked,case_at])
   bounds=[max(0,at-stamp(power['off_confirmed_utc'])),at-stamp(power['off_request_started_utc'])]
   metric={'event_id':e['id'],'rule_key':rule,'event_visible_browser_epoch':at,'correlated_visible_browser_epoch':linked,'incident_id':link['incident_id'],'incident_visible_browser_epoch':case_at,'physical_off_to_event_visible_seconds_bounds':bounds}
   per_rule.setdefault(rule,[]).append(bounds);metrics.append(metric)
  additional.update(l['rule_key'] for l in t['other_links_for_review'])
  trials.append({'trial':n,'metrics':metrics,'all_primary_rows_and_incidents_seconds_bounds':[max(ready)-stamp(power['off_confirmed_utc']),max(ready)-stamp(power['off_request_started_utc'])],'recovery_verified_utc':t['recovery_verified_utc'],'snapshot_sha256':t['snapshot_sha256'],'additional_links_for_review':len(t['other_links_for_review'])})
 def stats(values):
  median=[statistics.median(v[i] for v in values) for i in [0,1]]
  return {'samples':len(values),'median_seconds_bounds':median,'minimum_seconds_bounds':[min(v[i] for v in values) for i in [0,1]],'maximum_seconds_bounds':[max(v[i] for v in values) for i in [0,1]],'criterion_5_seconds':'met_within_measured_bounds' if median[1]<=5 else 'not_met' if median[0]>5 else 'indeterminate_with_physical_origin_uncertainty'}
 result={'kind':'Ten real VM power cycles with Checkmk/VMware source capture and Chromium rendering','version':'1.16.8','completed_cycles':10,'unique_primary_events':len(ids),'primary_expected_links':30,'primary_links_verified':30,'additional_links_for_review_by_rule':dict(additional),'per_rule_source_to_visible':{k:stats(v) for k,v in per_rule.items()},'all_primary_rows_and_incidents':stats([t['all_primary_rows_and_incidents_seconds_bounds'] for t in trials]),'browser_evidence_sha256':hashlib.sha256((root/'rendered-rows.jsonl').read_bytes()).hexdigest(),'trials':trials,'limitations':['External controller and browser share one host clock; physical power-off is bounded by request start and the first OFF confirmation, not an exact guest power-loss timestamp.','Headless Chrome viewport rendering after two animation frames is measured; human perception/SUS is separate.','Only three prespecified primary availability signals are scored here. Existing security context, boot events and additional links remain preserved for review; overall precision is not inferred from these 30 primary links.','Source snapshots, independent ICMP loss, restored ON/UP/PING OK and a separate restore watchdog are verified in every cycle.','Results use the adjusted 1 s Checkmk PING and acquisition/UI settings; original slow availability results remain valid for their original configuration.','This is one reserved VM, not a segment interruption or a workload-capacity benchmark.']}

 native_path=root/'vcenter-native-events.json'
 if native_path.exists():
  native=json.loads(native_path.read_text());xml=root/'vcenter-native-events.xml'
  if hashlib.sha256(xml.read_bytes()).hexdigest()!=native['native_soap_sha256']:raise ValueError('Native source XML hash mismatch')
  lo,hi=native['vcenter_minus_observer_seconds_bounds'];refined=[];used=set()
  for t in trials:
   power=json.loads((root/f"availability-visible-02-trial-{t['trial']:02d}.json").read_text())['power']
   matches=[e for e in native['events'] if e['type']=='VmPoweredOffEvent' and e['vm_id']=='vm-1007' and stamp(e['created_time'])-hi<=stamp(power['off_confirmed_utc']) and stamp(e['created_time'])-lo>=stamp(power['off_request_started_utc'])]
   if len(matches)!=1 or matches[0]['key'] in used:raise ValueError('Native source event does not uniquely match the physical command interval')
   e=matches[0];used.add(e['key']);ready=max(max(m['correlated_visible_browser_epoch'],m['incident_visible_browser_epoch']) for m in t['metrics'])
   bounds=[ready-stamp(e['created_time'])+lo,ready-stamp(e['created_time'])+hi]
   refined.append(bounds);t['native_source_refinement']={'event_key':e['key'],'created_time':e['created_time'],'native_event_to_all_rendered_seconds_bounds':bounds}
  result['native_source_refinement']={'method':'Post-hoc independent native VmPoweredOffEvent timestamps, uniquely matched inside all ten original command intervals. Original physical interval results are retained.','native_events':len(native['events']),'source_xml_sha256':native['native_soap_sha256'],'vcenter_minus_observer_seconds_bounds':[lo,hi],'all_primary_rows_and_incidents':stats(refined),'limitations':native['limitations']}
 return result

def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--root',type=Path,required=True);p.add_argument('--output',type=Path,required=True);a=p.parse_args();r=summarize(a.root);a.output.write_text(json.dumps(r,indent=2)+'\n');print(json.dumps({k:r[k] for k in ['completed_cycles','unique_primary_events','additional_links_for_review_by_rule','per_rule_source_to_visible','all_primary_rows_and_incidents']},indent=2))
if __name__=='__main__':main()
