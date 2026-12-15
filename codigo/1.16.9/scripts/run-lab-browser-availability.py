#!/usr/bin/env python3
"""Repeat availability timings with real power cycles and a rendering observer.

Measures three prespecified primary signals. Other source/context links are
retained and reported, not automatically scored as true or false positives.
"""
import datetime as dt,hashlib,importlib.util,json,subprocess,time
from pathlib import Path
S=Path(__file__).resolve().parent
spec=importlib.util.spec_from_file_location('oracle',S/'run-lab-security-series.py');o=importlib.util.module_from_spec(spec);spec.loader.exec_module(o)
OUT=o.ROOT/'browser-latency/v1.16.8';LABEL='availability-visible-02'
def save(p,v):
 with p.open('x') as f:p.chmod(0o600);json.dump(v,f,indent=2)
def browser_ids():
 ids=set()
 for line in (OUT/'rendered-rows.jsonl').read_text().splitlines():
  try:r=json.loads(line)
  except ValueError:continue
  if r['kind']=='rendered' and r['resource']=='events':ids.update(v['id'] for v in r['rows'])
 return ids
def main():
 capture=OUT/(LABEL+'.jsonl')
 if capture.exists():raise RuntimeError('Preserve existing evidence')
 save(OUT/(LABEL+'-protocol.json'),{'version':'1.16.8','planned_repetitions':10,'target_vm':'vm-1007','target_asset':'CentOS10_BASE','target_ip':'192.168.254.105','action':'Real vCenter power-off and power-on after ten seconds; independent external watchdog requests power-on at 15 seconds. Collector and pfSense remain powered on.','primary_rules':['VMWARE_VM_POWERED_OFF','CHECKMK_HOST_DOWN','CHECKMK_SERVICE_CRITICAL'],'time_origin':'External vCenter power-off request start to visible UUID-bearing rows; this conservatively includes command execution. Off confirmation is also retained as a later physical bound.','context':'Existing security and deduplication context and Wazuh startup activity remain intact; additional events/links are retained for review and not blindly scored as false positives. This series measures primary availability latencies, not overall classification accuracy.','phase':'Inter-trial unequal delays 3/4/5 seconds after three stable recovery samples; no alignment to source polling.'})
 recorder=subprocess.Popen(['python3','-u',str(S/'capture-lab-validation.py'),'--scenario','availability','--duration','1200','--stop-label',LABEL,'--output',str(capture)],stdout=subprocess.DEVNULL)
 try:
  time.sleep(4)
  for n in range(1,11):
   rows=o.read_rows(capture);samples=[r for r in rows if r['kind']=='sample']
   if len(samples)<3 or not all(o.stable(r) for r in samples[-3:]):raise RuntimeError('Stable responding ON/UP/OK baseline required')
   baseline=samples[-3]['observer_received_utc'];label=f'{LABEL}-trial-{n:02d}'
   print(json.dumps({'trial':n,'phase':'starting'}),flush=True)
   intervention=OUT/(label+'-power.json')
   subprocess.run(['python3',str(S/'lab-vcenter-power-cycle.py'),'--vm','vm-1007','--label',label,'--output',str(intervention),'--apply'],check=True,stdout=subprocess.DEVNULL)
   power=json.loads(intervention.read_text());deadline=time.monotonic()+120
   while True:
    selected=[r for r in o.read_rows(capture) if r['kind']=='manifest' or r.get('observer_received_utc','')>=baseline]
    samples=[r for r in selected if r['kind']=='sample']
    if any(r.get('error_type') for r in samples):raise RuntimeError('Capture errors require review before another intervention')
    data=samples[-1]['aegissoc'];events=[e for e in data['events'] if dt.datetime.fromisoformat(e['received_at'])>=dt.datetime.fromisoformat(power['off_request_started_utc'])]
    primary={}
    for e in events:
     d=e['normalized_data'];rule=None
     if e['source']=='vmware' and d.get('vmPowerState')=='POWERED_OFF':rule='VMWARE_VM_POWERED_OFF'
     if e['source']=='checkmk' and d.get('checkmkState')=='DOWN' and d.get('serviceName')=='Host':rule='CHECKMK_HOST_DOWN'
     if e['source']=='checkmk' and d.get('checkmkState')=='CRIT' and d.get('serviceName')=='PING':rule='CHECKMK_SERVICE_CRITICAL'
     if rule:
      if rule in primary and primary[rule]['id']!=e['id']:raise RuntimeError('Duplicate primary outage transition needs review')
      primary[rule]=e
    expected={(e['id'],rule) for rule,e in primary.items()};links=[l for l in data['links'] if l['event_id'] in {e['id'] for e in events}]
    found={(l['event_id'],l['rule_key']) for l in links}
    down_probes=[r for r in samples if not r['probe']['success']]
    ready=len(primary)==3 and expected<=found and {e['id'] for e in primary.values()}<=browser_ids()
    recovered=len(samples)>=3 and all(o.stable(r) for r in samples[-3:])
    if ready and recovered and len(down_probes)>=2:break
    if time.monotonic()>deadline:raise RuntimeError('Missing source, browser or recovery evidence; no further power cycles')
    time.sleep(.5)
   raw=''.join(json.dumps(r)+'\n' for r in selected).encode();snapshot=OUT/(label+'-snapshot.jsonl')
   with snapshot.open('xb') as f:snapshot.chmod(0o600);f.write(raw)
   report={'trial':n,'power':power,'primary_events':primary,'events':events,'links':links,'primary_expected_links':[{'event_id':id,'rule_key':rule} for id,rule in sorted(expected)],'other_links_for_review':[l for l in links if (l['event_id'],l['rule_key']) not in expected],'recovery_verified_utc':samples[-1]['observer_received_utc'],'snapshot_file':snapshot.name,'snapshot_sha256':hashlib.sha256(raw).hexdigest()}
   save(OUT/(label+'.json'),report);print(json.dumps({'trial':n,'phase':'complete','primary_events':3,'other_links_for_review':len(report['other_links_for_review']),'recovered':True}),flush=True)
   if n<10:time.sleep(3+n%3)
 finally:
  stop_code="from pathlib import Path; p=Path('/var/tmp/aegissoc-validation/stop-"+LABEL+"'); p.parent.mkdir(parents=True,exist_ok=True,mode=0o700); p.touch()"
  subprocess.run(['ssh','-o','BatchMode=yes','minino@192.168.254.5','sudo -n python3 -'],input=stop_code,text=True,check=True)
  recorder.wait(timeout=40)
if __name__=='__main__':main()
