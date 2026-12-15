#!/usr/bin/env python3
"""Bounded power cycles for explicitly reserved lab VMs; independent restore process.

Reads an ephemeral vCenter session through collector SSH. Credentials are not
printed or saved. The restore process runs outside pfSense's routed segment.
Defaults to a read-only preflight. Never operates the collector or vCenter VM.
"""
import argparse,datetime as dt,json,multiprocessing as mp,re,ssl,subprocess,time,urllib.request
from pathlib import Path
ALLOWED={'vm-1007':'CentOS10_BASE','vm-41':'pfSense-Ksa'}
CONTEXT=ssl._create_unverified_context()
def now():return dt.datetime.now(dt.timezone.utc).isoformat()
def request(base,token,path,method='GET'):
 with urllib.request.urlopen(urllib.request.Request(base+path,method=method,headers={'vmware-api-session-id':token}),context=CONTEXT,timeout=10) as r:
  b=r.read();return json.loads(b) if b else None
def restore(base,token,vm,output):
 time.sleep(15)
 r={'attempted_utc':now(),'vm':vm}
 try:
  state=request(base,token,f'/api/vcenter/vm/{vm}/power')['state'];r['before']=state
  if state!='POWERED_ON':request(base,token,f'/api/vcenter/vm/{vm}/power?action=start','POST')
  r['after']=request(base,token,f'/api/vcenter/vm/{vm}/power')['state']
 except Exception as e:r['error_type']=type(e).__name__
 with output.open('x') as f:output.chmod(0o600);json.dump(r,f,indent=2)
def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--vm',choices=ALLOWED,required=True);p.add_argument('--label',required=True);p.add_argument('--output',type=Path,required=True);p.add_argument('--apply',action='store_true');a=p.parse_args()
 if not re.fullmatch('[a-z0-9-]{1,60}',a.label) or a.output.exists():p.error('Safe label and new output file required')
 # stdout is consumed directly in memory; never forwarded to the tool output.
 login=r'''
import json,pathlib,subprocess,urllib.request,ssl,base64
r=json.loads(subprocess.check_output(['sudo','-u','postgres','psql','-X','-At','-d','aegissoc','-c',"SELECT row_to_json(t) FROM (SELECT endpoint,secret_ref FROM integration_config WHERE type='vmware' AND enabled LIMIT 1)t"],text=True));u,p=pathlib.Path(r['secret_ref'][5:]).read_text().splitlines()[:2];base=r['endpoint'].rstrip('/')
q=urllib.request.Request(base+'/api/session',method='POST',headers={'Authorization':'Basic '+base64.b64encode((u+':'+p).encode()).decode()})
with urllib.request.urlopen(q,context=ssl._create_unverified_context(),timeout=10) as x:s=json.load(x)
print(json.dumps({'base':base,'session':s}))
'''
 session=json.loads(subprocess.check_output(['ssh','-o','BatchMode=yes','-o','ConnectTimeout=8','minino@192.168.254.5','sudo -n python3 -'],input=login,text=True));base=session['base'];token=session['session'];watchdog=None;report={'label':a.label,'vm':a.vm,'expected_name':ALLOWED[a.vm],'observer_clock':'External local controller; calibrate against collector clock','apply':a.apply}
 try:
  vm=request(base,token,f'/api/vcenter/vm/{a.vm}')
  if vm['name']!=ALLOWED[a.vm] or vm['power_state']!='POWERED_ON':raise RuntimeError('Reserved VM identity/state mismatch')
  report['preflight_utc']=now()
  if a.apply:
   watchdog=mp.get_context('fork').Process(target=restore,args=(base,token,a.vm,a.output.with_suffix('.watchdog.json')));watchdog.start()
   report['independent_restore_pid']=watchdog.pid;report['off_request_started_utc']=now()
   try:
    request(base,token,f'/api/vcenter/vm/{a.vm}/power?action=stop','POST')
    state=request(base,token,f'/api/vcenter/vm/{a.vm}/power')['state']
    if state!='POWERED_OFF':raise RuntimeError('Power-off not confirmed')
    report['off_confirmed_utc']=now();time.sleep(10)
   finally:
    report['on_request_started_utc']=now()
    if request(base,token,f'/api/vcenter/vm/{a.vm}/power')['state']!='POWERED_ON':request(base,token,f'/api/vcenter/vm/{a.vm}/power?action=start','POST')
    report['on_confirmed_utc']=now();report['final_state']=request(base,token,f'/api/vcenter/vm/{a.vm}/power')['state']
   watchdog.join(25)
   if watchdog.is_alive():raise RuntimeError('Restore watchdog did not finish')
 finally:
  if watchdog and watchdog.is_alive():watchdog.join(25)
  try:request(base,token,'/api/session','DELETE')
  except Exception:pass
  a.output.parent.mkdir(parents=True,exist_ok=True,mode=0o700)
  with a.output.open('x') as f:a.output.chmod(0o600);json.dump(report,f,indent=2)
 print(json.dumps(report))
if __name__=='__main__':main()
