#!/usr/bin/env python3
"""Read-only recorder for CentOS10_BASE availability/connectivity experiments.

Captures actual vCenter state, Checkmk Livestatus and AegisSOC persistence.
Does not operate the VM, inject events or measure rendered-browser visibility.
Credentials stay on the existing collector host and never enter the output.
"""
import argparse
import datetime
import json
import os
import re
from pathlib import Path
import subprocess

REMOTE = r'''
import base64,datetime,json,pathlib,socket,ssl,subprocess,sys,time,urllib.request
duration=int(sys.argv[1])
scenario=sys.argv[2]
stop_file=pathlib.Path(sys.argv[3]) if len(sys.argv)>3 else None
if stop_file:stop_file.parent.mkdir(parents=True,exist_ok=True,mode=0o700)
assert scenario in ('availability','connectivity','security')
def now():return datetime.datetime.now(datetime.timezone.utc).isoformat()
def sql(statement):
 return json.loads(subprocess.check_output(['sudo','-u','postgres','psql','-X','-At','-v','ON_ERROR_STOP=1','-d','aegissoc','-c',statement],text=True))
row=sql("SELECT row_to_json(t) FROM (SELECT endpoint,secret_ref,config FROM integration_config WHERE type='vmware' AND enabled LIMIT 1) t")
user,password=pathlib.Path(row['secret_ref'][5:]).read_text().splitlines()[:2]
context=ssl._create_unverified_context() if row['config'].get('verifyTls') is False else ssl.create_default_context()
base=row['endpoint'].rstrip('/')
def req(path,method='GET',headers=None):
 with urllib.request.urlopen(urllib.request.Request(base+path,method=method,headers=headers or {}),context=context,timeout=10) as r:
  b=r.read();return json.loads(b) if b else None
session=req('/api/session','POST',{'Authorization':'Basic '+base64.b64encode((user+':'+password).encode()).decode()})
headers={'vmware-api-session-id':session}
started=now();deadline=time.monotonic()+duration
def emit(value):print(json.dumps(value),flush=True)
def live(query):
 with socket.socket(socket.AF_UNIX,socket.SOCK_STREAM) as sock:
  sock.settimeout(5);sock.connect('/omd/sites/aegissoc_monitor/tmp/run/live')
  sock.sendall(query);sock.shutdown(socket.SHUT_WR);chunks=[]
  while True:
   chunk=sock.recv(65536)
   if not chunk:break
   chunks.append(chunk)
  return json.loads(b''.join(chunks))
oracle={'expected_rule_links':['VMWARE_VM_POWERED_OFF','CHECKMK_HOST_DOWN'],'possible_service_rule':'CHECKMK_SERVICE_CRITICAL if PING changes to CRIT; evaluate against its actual source observation','off_to_on':'recovery events; not a new powered-off incident'} if scenario=='availability' else {'expected_rule_links':['PFSENSE_BLOCK_BURST','CHECKMK_HOST_DOWN'],'firewall':'25 generated UDP packets to 192.168.254.1:45678; threshold 20; reconcile every packet using the separate sender manifest and original filterlog','possible_service_rule':'CHECKMK_SERVICE_CRITICAL if PING changes to CRIT','negative_controls':['VMware remains POWERED_ON; no new VMWARE_VM_POWERED_OFF evidence','Generic firewall events alone must not satisfy security cross-source rules'],'recovery':'host UP and PING OK; no extra incident required','context':'Review prior Wazuh/Suricata security signals before intervention'}
if scenario=='security':
 oracle={'expected_rule_links':['WAZUH_AUTH_FAILURE_BURST','SURICATA_HIGH_ALERT','WAZUH_SURICATA_SAME_ASSET'],'stimuli':'Five rejected SSH public-key attempts against a verified nonexistent guest user, plus one exact UDP marker detected by the actual WAN IDS; use separate sender manifests','conditional_rule':'WAZUH_HIGH_SEVERITY if stock Wazuh aggregate authentication rules emit high-severity evidence','negative_controls':['VMware remains POWERED_ON; Checkmk host/PING stay UP/OK','No new availability/security-downtime link without a qualifying outage interval'],'context':'Preserve all startup and prior source signals; classify original source alerts before scoring. Deduplication and correlation windows can carry earlier context between trials. A diagnostic marker signature does not establish general attack detection accuracy.'}
emit({'kind':'manifest','recorder_version':4,'scenario':scenario,'started_utc':started,'asset':'CentOS10_BASE','vm_id':'vm-1007','ip':'192.168.254.105','sample_interval_seconds':1,'duration_seconds':duration,'independent_probe':{'protocol':'icmp','packets_per_sample':1,'timeout_seconds':1},'checkmk_columns':['name','state','last_state_change','last_check','check_interval_minutes','retry_interval_minutes','max_check_attempts','state_type'],'checkmk_service_columns':['host_name','description','state','last_state_change','last_check','check_interval_minutes','plugin_output'],'oracle':oracle,'limitations':['The number of completed cycles must be counted from evidence.','Source transitions are bounded by successive observations, not exact physical timestamps.','One lost ICMP packet does not by itself prove an outage; confirm sustained failure and source observations.','Database visibility is observed; browser rendering is not measured.']})
try:
 while time.monotonic()<deadline:
  if stop_file and stop_file.exists():break
  tick=time.monotonic();record={'kind':'sample'}
  try:
   probe_start=now()
   probe=subprocess.run(['ping','-n','-c','1','-W','1','192.168.254.105'],capture_output=True,text=True,timeout=2)
   record['probe']={'started_utc':probe_start,'finished_utc':now(),'success':probe.returncode==0,'exit_code':probe.returncode}
   record['source_request_start_utc']=now()
   record['vmware']=[v for v in req('/api/vcenter/vm',headers=headers) if v['vm']=='vm-1007']
   record['source_request_end_utc']=now()
   record['checkmk']=live(b'GET hosts\nColumns: name state last_state_change last_check check_interval retry_interval max_check_attempts state_type\nFilter: name = CentOS10_BASE\nOutputFormat: json\n\n')
   record['checkmk_services']=live(b'GET services\nColumns: host_name description state last_state_change last_check check_interval plugin_output\nFilter: host_name = CentOS10_BASE\nFilter: description = PING\nOutputFormat: json\n\n')
   record['aegissoc']=sql("""
SELECT json_build_object(
 'observed_utc',clock_timestamp(),
 'events',(SELECT COALESCE(json_agg(e),'[]') FROM (SELECT id,source,source_reference,occurred_at,received_at,asset_key,category,severity,title,normalized_data FROM normalized_event WHERE asset_key='CentOS10_BASE' AND received_at>=CAST('%s' AS timestamptz) ORDER BY received_at,id) e),
 'links',(SELECT COALESCE(json_agg(l),'[]') FROM (SELECT i.id AS incident_id,i.incident_number,i.created_at,i.status,r.rule_key,ie.event_id,ie.added_at FROM incident_event ie JOIN incident i ON i.id=ie.incident_id LEFT JOIN correlation_rule r ON r.id=i.rule_id JOIN normalized_event e ON e.id=ie.event_id WHERE e.asset_key='CentOS10_BASE' AND e.received_at>=CAST('%s' AS timestamptz) ORDER BY ie.added_at,ie.event_id) l)
)
""" % (started,started))
  except Exception as error:
   # Error classes only: connection errors can contain endpoint credentials.
   record['error_type']=type(error).__name__
  emit(record)
  time.sleep(max(0,1-(time.monotonic()-tick)))
finally:
 try:req('/api/session','DELETE',headers)
 finally:emit({'kind':'finished','finished_utc':now()})
'''


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--duration', type=int, default=1800)
    parser.add_argument('--scenario', choices=('availability', 'connectivity', 'security'), default='availability')
    parser.add_argument('--stop-label', help='Optional safe label for a collector-local graceful stop marker')
    args = parser.parse_args()
    if not 3 <= args.duration <= 3600:
        parser.error('Duration must be between 3 and 3600 seconds')
    if args.stop_label and not re.fullmatch('[a-z0-9-]{1,60}', args.stop_label):
        parser.error('Stop label must contain only lowercase letters, digits and hyphens')
    args.output.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    previous = None
    command = ['ssh', '-T', '-o', 'BatchMode=yes', '-o', 'StrictHostKeyChecking=yes',
               '-o', 'ConnectTimeout=8', '-o', 'ServerAliveInterval=15',
               'minino@192.168.254.5', 'sudo -n python3 - ' + str(args.duration) + ' ' + args.scenario]
    if args.stop_label:
        command[-1] += ' /var/tmp/aegissoc-validation/stop-' + args.stop_label
    with args.output.open('x') as output:
        os.chmod(args.output, 0o600)
        with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True) as process:
            process.stdin.write(REMOTE)
            process.stdin.close()
            for line in process.stdout:
                record = json.loads(line)
                record['observer_received_utc'] = datetime.datetime.now(datetime.timezone.utc).isoformat()
                output.write(json.dumps(record) + '\n')
                output.flush()
                if record['kind'] != 'sample':
                    print(json.dumps(record), flush=True)
                    continue
                power = (record.get('vmware') or [{}])[0].get('power_state')
                checkmk = record.get('checkmk') or [[]]
                state = checkmk[0][1] if len(checkmk[0]) > 1 else None
                data = record.get('aegissoc', {})
                summary = (power, state, len(data.get('events', [])), len(data.get('links', [])), record.get('error_type'))
                if summary != previous:
                    print(json.dumps({'observed_utc': record.get('source_request_end_utc'), 'power': power,
                                      'checkmk_state': state, 'events': summary[2], 'links': summary[3], 'error': summary[4]}), flush=True)
                    previous = summary
            if process.wait() != 0:
                raise RuntimeError('Remote recorder failed; retain the partial output')


if __name__ == '__main__':
    main()
