#!/usr/bin/env python3
"""Read-only source/DB recorder for controlled LAN-to-external-target isolation."""
import argparse,json,os,subprocess
from pathlib import Path
REMOTE=r'''
import base64,datetime,json,pathlib,socket,ssl,subprocess,time,urllib.request
ROOT=pathlib.Path('/var/tmp/aegissoc-validation');ROOT.mkdir(mode=0o700,exist_ok=True)
stop=ROOT/'stop-segment-egress';started=datetime.datetime.now(datetime.timezone.utc).isoformat()
def now():return datetime.datetime.now(datetime.timezone.utc).isoformat()
def sql(q):return json.loads(subprocess.check_output(['sudo','-u','postgres','psql','-X','-At','-d','aegissoc','-c',q],text=True))
r=sql("SELECT row_to_json(t) FROM (SELECT endpoint,secret_ref FROM integration_config WHERE type='vmware' AND enabled LIMIT 1)t");u,p=pathlib.Path(r['secret_ref'][5:]).read_text().splitlines()[:2];base=r['endpoint'].rstrip('/');context=ssl._create_unverified_context()
def req(path,method='GET',headers=None):
 with urllib.request.urlopen(urllib.request.Request(base+path,method=method,headers=headers or {}),context=context,timeout=10) as x:
  raw=x.read();return json.loads(raw) if raw else None
s=req('/api/session','POST',{'Authorization':'Basic '+base64.b64encode((u+':'+p).encode()).decode()});headers={'vmware-api-session-id':s}
def live(q):
 with socket.socket(socket.AF_UNIX) as sock:
  sock.connect('/omd/sites/aegissoc_monitor/tmp/run/live');sock.sendall(q);sock.shutdown(socket.SHUT_WR);b=b''
  while True:
   c=sock.recv(65536)
   if not c:break
   b+=c
  return json.loads(b)
def emit(x):print(json.dumps(x),flush=True)
emit({'kind':'manifest','scenario':'Controlled egress from the entire 192.168.254.0/24 lab segment towards the one external control destination 192.168.250.110; IPv4 new flows, existing administration states preserved. Not total loss of all segment traffic or a layer-2 outage.','started_utc':started,'asset':'CentOS10_BASE','checkmk_service':'AEGIS LAB SEGMENT EGRESS TCP45680','probe':'Collector .254.5 to external control .250.110 TCP45680, .25-second connect timeout; test guest .254.105 emits 25 uniquely identified UDP packets to the same destination port45678.','oracle':'25 real blocked guest UDP packets -> PFSENSE_BLOCK_BURST; one actual Checkmk service CRIT -> CHECKMK_SERVICE_CRITICAL; recovery OK has no new incident. Both VMs ON, host UP, API/database/source health and administration remain available. All native source packets and normalized UUIDs are reconciled; unrelated main-host probe traffic is retained outside the target-asset oracle.'})
try:
 deadline=time.monotonic()+1800
 while time.monotonic()<deadline and not stop.exists():
  tick=time.monotonic();row={'kind':'sample','started_utc':now()}
  try:
   probe={'started_utc':now()}
   try:
    with socket.create_connection(('192.168.250.110',45680),timeout=.25):probe['success']=True
   except OSError:probe['success']=False
   probe['finished_utc']=now();row['probe']=probe
   row['checkmk_host']=live(b'GET hosts\nColumns: name state last_state_change last_check\nFilter: name = CentOS10_BASE\nOutputFormat: json\n\n')
   row['checkmk_service']=live(b'GET services\nColumns: host_name description state last_state_change last_check check_interval retry_interval max_check_attempts plugin_output\nFilter: host_name = CentOS10_BASE\nFilter: description = AEGIS LAB SEGMENT EGRESS TCP45680\nOutputFormat: json\n\n')
   row['vmware']=[v for v in req('/api/vcenter/vm',headers=headers) if v['vm'] in ['vm-1007','vm-41']]
   row['aegissoc']=sql("""SELECT json_build_object('observed_utc',clock_timestamp(),'events',(SELECT COALESCE(json_agg(e),'[]') FROM (SELECT id,source,source_reference,occurred_at,received_at,asset_key,category,severity,title,normalized_data FROM normalized_event WHERE asset_key='CentOS10_BASE' AND received_at>=CAST('%s' AS timestamptz) ORDER BY received_at,id)e),'links',(SELECT COALESCE(json_agg(l),'[]') FROM (SELECT i.id AS incident_id,i.incident_number,i.status,r.rule_key,ie.event_id,ie.added_at FROM incident_event ie JOIN incident i ON i.id=ie.incident_id LEFT JOIN correlation_rule r ON r.id=i.rule_id JOIN normalized_event e ON e.id=ie.event_id WHERE e.asset_key='CentOS10_BASE' AND e.received_at>=CAST('%s' AS timestamptz) ORDER BY ie.added_at,ie.event_id)l),'sources',(SELECT json_agg(t) FROM (SELECT type,health,last_sync FROM integration_config WHERE enabled ORDER BY type)t))"""%(started,started))
  except Exception as e:row['error_type']=type(e).__name__
  row['finished_utc']=now();emit(row);time.sleep(max(0,.5-(time.monotonic()-tick)))
finally:
 req('/api/session','DELETE',headers);emit({'kind':'finished','finished_utc':now()})
'''
def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);a=p.parse_args();a.output.parent.mkdir(mode=0o700,exist_ok=True)
 with a.output.open('x') as f:
  a.output.chmod(0o600)
  proc=subprocess.Popen(['ssh','-o','BatchMode=yes','-o','ConnectTimeout=8','minino@192.168.254.5','sudo -n python3 -'],stdin=subprocess.PIPE,stdout=f,text=True);proc.stdin.write(REMOTE);proc.stdin.close();code=proc.wait()
  if code:raise RuntimeError('Source recorder failed; retain partial data')
if __name__=='__main__':main()
