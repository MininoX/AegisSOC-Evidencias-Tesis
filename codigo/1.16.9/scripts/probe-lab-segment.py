#!/usr/bin/env python3
"""One eligibility diagnostic for routed lab-segment isolation, not ten trials.

Collector remains on 192.168.254.0/24. No interfaces, IPs or routes are changed.
Only the already authorized lab pfSense VM is power-cycled with a separate
external restore process. Source/collector observations stay local during loss.
"""
import argparse,datetime as dt,json,socket,subprocess,time
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
ROOT=Path.home()/'.local/state/aegissoc/validation/2026-11-08/browser-latency/v1.16.8'
REMOTE=r'''
import datetime,json,subprocess,time,urllib.request
started=datetime.datetime.now(datetime.timezone.utc).isoformat()
def ping(ip):return subprocess.run(['ping','-n','-c','1','-W','1',ip],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL).returncode==0
def sql(q):return json.loads(subprocess.check_output(['sudo','-u','postgres','psql','-X','-At','-d','aegissoc','-c',q],text=True))
print(json.dumps({'kind':'manifest','started_utc':started,'duration_seconds':150,'scope':'Routed isolation of LAN-Ksa behind pfSense; not a layer-2 switch failure. Guest and collector stay on the same LAN; native source eligibility is evaluated, never assumed.'}),flush=True)
end=time.monotonic()+150
while time.monotonic()<end:
 r={'kind':'sample','started_utc':datetime.datetime.now(datetime.timezone.utc).isoformat()}
 try:
  with urllib.request.urlopen('http://127.0.0.1:8080/health',timeout=2) as x:r['local_api']=json.load(x)
  r['gateway_responds']=ping('192.168.254.1');r['guest_responds']=ping('192.168.254.105')
  r['sources']=sql("SELECT COALESCE(json_agg(t),'[]') FROM (SELECT type,health,last_sync FROM integration_config WHERE enabled ORDER BY type)t")
  r['events']=sql("SELECT COALESCE(json_agg(t),'[]') FROM (SELECT id,source,source_reference,occurred_at,received_at,asset_key,category,title,normalized_data FROM normalized_event WHERE received_at>CAST('%s' AS timestamptz) AND (source='checkmk' AND asset_key IN ('vCenter','CentOS10_BASE') OR source='vmware' AND normalized_data->>'vmId'='vm-41') ORDER BY received_at)t"%started)
 except Exception as e:r['error_type']=type(e).__name__
 r['finished_utc']=datetime.datetime.now(datetime.timezone.utc).isoformat();print(json.dumps(r),flush=True);time.sleep(.5)
print(json.dumps({'kind':'finished','finished_utc':datetime.datetime.now(datetime.timezone.utc).isoformat()}),flush=True)
'''
def now():return dt.datetime.now(dt.timezone.utc).isoformat()
def tcp(ip,port):
 start=now()
 try:
  with socket.create_connection((ip,port),timeout=.4):ok=True
 except OSError:ok=False
 return {'started_utc':start,'finished_utc':now(),'success':ok,'port':port}
def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--apply',action='store_true');a=p.parse_args()
 print(json.dumps({'scope':'One routed-segment eligibility diagnostic, not a completed thesis series','apply':a.apply,'target_vm':'vm-41','collector_network_unchanged':'192.168.254.0/24'}),flush=True)
 if not a.apply:return
 if (ROOT/'segment-external.jsonl').exists():raise RuntimeError('Existing evidence must be preserved')
 remote_path='/var/tmp/aegissoc-validation/segment-local-observer.py';log='/var/tmp/aegissoc-validation/segment-local-observer.jsonl'
 setup="import pathlib,subprocess\np=pathlib.Path(%r);p.parent.mkdir(parents=True,exist_ok=True,mode=0o700);p.write_text(%r);p.chmod(0o600)\nf=pathlib.Path(%r);f.open('x').close();f.chmod(0o600)\nsubprocess.run(['systemd-run','--quiet','--unit=aegissoc-segment-observer-01','--property=RuntimeMaxSec=180','--property=StandardOutput=append:'+str(f),'/usr/bin/python3',str(p)],check=True)"%(remote_path,REMOTE,log)
 subprocess.run(['ssh','-o','BatchMode=yes','minino@192.168.254.5','sudo -n python3 -'],input=setup,text=True,check=True)
 power=None;deadline=time.monotonic()+140;count=0
 with (ROOT/'segment-external.jsonl').open('x') as f,ThreadPoolExecutor(2) as pool:
  (ROOT/'segment-external.jsonl').chmod(0o600)
  while time.monotonic()<deadline:
   a1=pool.submit(tcp,'192.168.254.5',443);a2=pool.submit(tcp,'192.168.254.105',22)
   row={'kind':'external_probe','observed_utc':now(),'collector_https':a1.result(),'guest_ssh':a2.result()};f.write(json.dumps(row)+'\n');f.flush();count+=1
   if count==6:
    power=subprocess.Popen(['python3',str(Path(__file__).with_name('lab-vcenter-power-cycle.py')),'--vm','vm-41','--label','segment-eligibility-01','--output',str(ROOT/'segment-power.json'),'--apply'],stdout=subprocess.DEVNULL)
   if count%10==0:print(json.dumps({'probes':count,'collector_https':row['collector_https']['success'],'guest_ssh':row['guest_ssh']['success']}),flush=True)
   time.sleep(.25)
 if power and power.wait(timeout=30):raise RuntimeError('Inspect power/restoration evidence; do not repeat')
 print('Bounded external capture complete; retrieve the collector-local log after its 150-second duration.',flush=True)
if __name__=='__main__':main()
