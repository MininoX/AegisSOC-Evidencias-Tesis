#!/usr/bin/env python3
"""Ten real sequential SSH/IDS trials; reconcile native sources and rendered rows.

Existing source-level oracle from run-lab-security-series.py is retained.
Browser evidence is recorded independently by observe-lab-browser.cjs.
"""
import argparse
import datetime as dt
import hashlib
import importlib.util
import json
from pathlib import Path
import subprocess
import time

SCRIPTS=Path(__file__).resolve().parent
spec=importlib.util.spec_from_file_location('security_oracle',SCRIPTS/'run-lab-security-series.py')
oracle=importlib.util.module_from_spec(spec);spec.loader.exec_module(oracle)
ROOT=oracle.ROOT
OUT=ROOT/'browser-latency'
SERIES='security-visible-01'
PREFIX='aegis_vis_trial'
VERSION='1.16.7'
def save(path,data):
 with path.open('x') as f:path.chmod(0o600);json.dump(data,f,indent=2)
def rendered():
 rows=[]
 for line in (OUT/'rendered-rows.jsonl').read_text().splitlines():
  try:rows.append(json.loads(line))
  except ValueError:pass
 return rows
def main():
 capture=OUT/(SERIES+'.jsonl')
 if capture.exists():raise RuntimeError('Existing evidence is preserved; choose a new declared series')
 if {r['resource'] for r in rendered() if r['kind']=='page_ready'}!={'events','incidents'}:raise RuntimeError('Both real browser pages must be ready before stimuli')
 save(OUT/(SERIES+'-protocol.json'),{'version':VERSION,'repetitions':10,'stimuli':'Same five sequential rejected SSH public-key attempts (0.2 s gaps) plus one real exact UDP IDS marker as the previous series. Different reserved nonexistent username per repetition.','oracle':'Reconcile five unique native SSH ports and all native Wazuh 5710/5712 IDs; one original IDS alert; all corresponding normalized events and predeclared rule links; VMware ON and host/PING UP/OK.','timing_origins':['First SSH attempt start (primary)','Last SSH attempt end (secondary; never substituted for primary)','Each source event observed in rendered events table'],'browser_rule':'UUID-bearing row is within viewport in a visible document after two animation frames. Match incident UUID plus displayed lastSeen against current source events. Detail evidence is checked separately.','context':'Windows and existing incident cases remain intact; warm-context measurements, not ten empty-database creations.','phase':'Prespecified unequal 12/13/14 s inter-trial waits; no alignment with the collector timer.'})
 recorder=subprocess.Popen(['python3','-u',str(SCRIPTS/'capture-lab-validation.py'),'--scenario','security','--duration','360','--output',str(capture)],stdout=subprocess.DEVNULL)
 try:
  time.sleep(4)
  for number in range(1,11):
   rows=oracle.read_rows(capture);samples=[r for r in rows if r['kind']=='sample']
   if len(samples)<3 or not all(oracle.stable(r) for r in samples[-3:]):raise RuntimeError('Stable three-sample baseline required')
   baseline=samples[-3]['observer_received_utc'];label=f'{SERIES}-trial-{number:02d}'
   print(json.dumps({'trial':number,'phase':'starting'}),flush=True)
   stimuli=json.loads(subprocess.check_output(['python3',str(SCRIPTS/'emit-lab-security.py'),'--label',label,'--username',f'{PREFIX}_{number:02d}','--apply'],text=True))
   deadline=time.monotonic()+45
   while True:
    selected=[r for r in oracle.read_rows(capture) if r['kind']=='manifest' or r.get('observer_received_utc','')>=baseline]
    result=oracle.classify(selected,stimuli,oracle.source_evidence(stimuli))
    if result:
     wanted={e['id'] for e in result['events']}
     shown={e['id'] for r in rendered() if r['kind']=='rendered' and r['resource']=='events' for e in r['rows']}
     if wanted<=shown:break
    if time.monotonic()>deadline:raise RuntimeError('Missing source/DB/browser evidence; retain partial trial and stop')
    time.sleep(.5)
   raw=''.join(json.dumps(r)+'\n' for r in selected).encode();p=OUT/(label+'-snapshot.jsonl')
   with p.open('xb') as f:p.chmod(0o600);f.write(raw)
   result.update(trial=number,completed=True,stimuli=stimuli,snapshot_file=p.name,snapshot_sha256=hashlib.sha256(raw).hexdigest())
   save(OUT/(label+'.json'),result)
   print(json.dumps({'trial':number,'phase':'complete','counts':result['counts'],'first_ssh_to_links_seconds':result['first_ssh_start_to_all_links_seconds']}),flush=True)
   if number<10:time.sleep(12+number%3)
 finally:
  recorder.wait()
if __name__=='__main__':
 p=argparse.ArgumentParser();p.add_argument('--output',type=Path,default=OUT);p.add_argument('--series',choices=['security-visible-01','security-visible-02'],default=SERIES);a=p.parse_args();OUT=a.output;SERIES=a.series
 if SERIES=='security-visible-02':PREFIX='aegis_fast_trial';VERSION='1.16.8'
 main()
