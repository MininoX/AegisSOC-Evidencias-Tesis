#!/usr/bin/env python3
"""One eligibility pilot plus ten controlled CIDR egress trials with real sources.

The disabled temporary rule is enabled only after a verified pfSense-local
20-second recovery daemon is armed. Its automatic restoration ends each cut.
"""
import argparse,datetime as dt,hashlib,json,shlex,subprocess,time
from pathlib import Path
S=Path(__file__).resolve().parent
ROOT=Path.home()/'.local/state/aegissoc/validation/2026-11-08/segment-egress'
SVC='AEGIS LAB SEGMENT EGRESS TCP45680'
RUN='segment-egress-04'
BROWSER=ROOT/'browser-v2'
SSH=['ssh','-o','BatchMode=yes','-o','ConnectTimeout=8','minino@192.168.254.5']
SENDER=r'''
import datetime,json,socket,sys,time,subprocess,re
print(json.dumps({'ready':True,'utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'ntp':subprocess.check_output(['timedatectl','show','-p','NTPSynchronized','--value'],text=True).strip()}),flush=True)
reserved=[]
for line in sys.stdin:
 r=json.loads(line)
 if r.get('clock'):
  print(json.dumps({'epoch':time.time()}),flush=True);continue
 label=r['label']
 if not re.fullmatch('seg-egress-(pilot|trial)-[0-9]{2}',label):raise RuntimeError('Invalid reserved label')
 packets=[];sockets=[]
 try:
  for n in range(25):
   sock=socket.socket(socket.AF_INET,socket.SOCK_DGRAM);sock.bind(('192.168.254.105',0));sockets.append(sock)
  for n,sock in enumerate(sockets,1):
   p={'sequence':n,'source_port':sock.getsockname()[1],'sent_utc':datetime.datetime.now(datetime.timezone.utc).isoformat()};p['bytes_sent']=sock.sendto(('AEGISSOC_SEGMENT:'+label+':'+str(n)).encode(),('192.168.250.110',45678));packets.append(p);time.sleep(.02)
 finally:
  reserved.extend(sockets)
 print(json.dumps({'label':label,'source_ip':'192.168.254.105','destination_ip':'192.168.250.110','destination_port':45678,'packets':packets}),flush=True)
'''
def save(p,v):
 with p.open('x') as f:p.chmod(0o600);json.dump(v,f,indent=2)
def rows(p):
 b=p.read_bytes();return [json.loads(x) for x in b[:b.rfind(b'\n')+1].splitlines()]
def stable(r):
 return not r.get('error_type') and r['probe']['success'] and r['checkmk_host'][0][1]==0 and r['checkmk_service'][0][2]==0 and len(r['vmware'])==2 and all(v['power_state']=='POWERED_ON' for v in r['vmware']) and all(x['health']=='healthy' for x in r['aegissoc']['sources'])
def fw(op,label=''):
 return json.loads(subprocess.check_output(['node',str(S/'pfsense-lab-rule.cjs'),op,label],text=True))
def source_packets(ports,packets):
 code="""import pathlib,json,re,datetime as dt
from zoneinfo import ZoneInfo
ports=set(PORTS);found=[]
start=dt.datetime.fromisoformat(START).timestamp()-2
end=dt.datetime.fromisoformat(END).timestamp()+2
with pathlib.Path('/var/log/pfsense-remote.log').open('rb') as f:
 f.seek(0,2);f.seek(max(0,f.tell()-4194304));f.readline()
 for raw in f:
  line=raw.decode(errors='replace').strip();m=re.search(r'filterlog(?:\\[\\d+\\])?:\\s*(.*)',line)
  if not m:continue
  try: epoch=dt.datetime.strptime('2026 '+line[:15],'%Y %b %d %H:%M:%S').replace(tzinfo=ZoneInfo('America/Santiago')).timestamp()
  except ValueError: continue
  if not start<=epoch<=end:continue
  a=m[1].split(',')
  if len(a)>21 and a[18]=='192.168.254.105' and a[19]=='192.168.250.110' and a[20].isdigit() and int(a[20]) in ports and a[21]=='45678':found.append(line)
print(json.dumps(found))
""".replace('PORTS',repr(ports)).replace('START',repr(packets['packets'][0]['sent_utc'])).replace('END',repr(packets['packets'][-1]['sent_utc']))
 return json.loads(subprocess.check_output(SSH+['sudo -n python3 -'],input=code,text=True))
def classify(samples,activation,packets):
 if any(r.get('error_type') for r in samples):raise RuntimeError('Source capture errors require review')
 if any(r['checkmk_host'][0][1]!=0 or any(v['power_state']!='POWERED_ON' for v in r['vmware']) for r in samples):raise RuntimeError('Host/VM ON control failed')
 data=samples[-1]['aegissoc'];cut=dt.datetime.fromisoformat(activation['request_started_utc']);fresh=[e for e in data['events'] if dt.datetime.fromisoformat(e['received_at'])>=cut];ports={str(p['source_port']) for p in packets['packets']}
 blocks=[e for e in fresh if e['source']=='pfsense-suricata' and e['normalized_data'].get('action')=='block' and e['normalized_data'].get('srcIp')=='192.168.254.105' and e['normalized_data'].get('dstIp')=='192.168.250.110' and str(e['normalized_data'].get('dstPort'))=='45678' and str(e['normalized_data'].get('srcPort')) in ports]
 down=[e for e in fresh if e['source']=='checkmk' and e['normalized_data'].get('serviceName')==SVC and e['normalized_data'].get('checkmkState')=='CRIT'];up=[e for e in fresh if e['source']=='checkmk' and e['normalized_data'].get('serviceName')==SVC and e['normalized_data'].get('checkmkState')=='OK']
 if len(blocks)!=25 or len(down)!=1 or len(up)!=1:return None
 review_path=ROOT/'reviewed-background.json'
 reviewed={r['event_id'] for r in json.loads(review_path.read_text())} if review_path.exists() else set()
 background=[e for e in fresh if e['id'] in reviewed]
 if any(l['event_id'] in reviewed for l in data['links']):raise RuntimeError('Reviewed background acquired a correlation; stop')
 fresh=[e for e in fresh if e['id'] not in reviewed]
 if len(fresh)!=27:raise RuntimeError('Unexpected fresh target events require review before scoring')
 expected={(e['id'],'PFSENSE_BLOCK_BURST') for e in blocks}|{(down[0]['id'],'CHECKMK_SERVICE_CRITICAL')};ids={e['id'] for e in fresh};links=[l for l in data['links'] if l['event_id'] in ids];observed={(l['event_id'],l['rule_key']) for l in links}
 if observed-expected:raise RuntimeError('Unexpected correlation: do not automatically score it as correct')
 if observed!=expected:return None
 if not all(stable(r) for r in samples[-3:]):return None
 fail=[i for i,r in enumerate(samples) if not r['probe']['success']]
 if len(fail)<2 or fail[0]==0:raise RuntimeError('Independent sustained egress loss is missing')
 return {'background_events':background,'events':fresh,'links':links,'network_loss_collector_utc_bounds':[samples[fail[0]-1]['probe']['started_utc'],samples[fail[0]]['probe']['finished_utc']],'counts':{'generated_udp':25,'original_blocks':25,'normalized_blocks':25,'critical_events':1,'recovery_events':1,'tp':26,'fp':0,'fn':0},'negative_controls':'Reserved guest and pfSense remain ON; host remains UP, all source health remains healthy, SSH/API/browser administration preserved. Main-host control probe traffic is outside this target-asset correlation oracle.'}
def main():
 global RUN
 parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--run',choices=['segment-egress-04','segment-egress-05','segment-egress-06'],default=RUN);parser.add_argument('--start-trial',type=int,default=0);options=parser.parse_args();RUN=options.run
 if not 0<=options.start_trial<=10:raise ValueError('Invalid trial number')
 browser=rows(BROWSER/'rendered-rows.jsonl')
 if {r['resource'] for r in browser if r['kind']=='page_ready'}!={'events','incidents'} or any(r['kind'] in ['finished','fatal'] for r in browser):raise RuntimeError('Corrected viewport observer must be ready')
 cap=ROOT/(RUN+'.jsonl')
 if cap.exists():raise RuntimeError('Existing evidence preserved')
 save(ROOT/(RUN+'-protocol.json'),{'version':'1.16.9','pilot':int(options.start_trial==0),'repetitions':11-max(1,options.start_trial),'start_trial':options.start_trial,'continuation':'RUN06 resumes trials6..10 after explicit review of unrelated, unlinked Wazuh533 during trial5; no stimulus or timing criterion changed.','scope':'All IPv4 new flows from 192.168.254.0/24 towards only the external control destination 192.168.250.110 are temporarily blocked. This is CIDR-scoped lab-segment egress isolation toward one target, not all WAN traffic, established administration sessions, VPN traffic or a layer-2 outage.','two_workloads':'Collector .254.5 active TCP checks and independent probes fail; guest .254.105 emits 25 real blocked UDP packets. Both are behind the same rule; neither guest NIC is disconnected.','checkmk_perspective':'Active TCP service is attached to the reserved lab host to represent its segment egress; the actual probe runs on collector .254.5 and targets .250.110:45680. This is not a guest-local daemon check.','oracle':'25 distinct original filterlog blocks -> 25 normalized blocks and PFSENSE_BLOCK_BURST links; actual Checkmk TCP service CRIT -> one CHECKMK_SERVICE_CRITICAL link; OK recovery has no extra incident. No generic firewall-only security cross-source links.','context':'Correlation/deduplication windows are retained. These are ten new evidence batches, not ten independent cold-start incident creations.','phase':'Fixed 3/4/5 second inter-trial recovery waits, independent of source polling phase.','policy_gate':'UDP is sent only after an independently observed failed TCP connection confirms live policy application, not merely a successful configuration response. All guest UDP source ports remain reserved throughout the run to prevent tuple reuse.', 'recovery':'Independently armed pfSense daemon disables only tracker1794162063 after20seconds; v2 daemon reloads current configuration after sleeping; actual eligibility pilot02 verified changed=true automatic restoration. Earlier partial runs are retained separately.','browser_evidence_directory':'browser-v2','trial_labels':'pilot04, trials11..20; trial numbers1..10; prior pilot02/trials01..02 retained as instrumentation diagnostics, excluded from final series.','timing':'Source packet clocks and collector network-loss bounds reconciled with real UUID-bearing Chrome rendering. Automated scrolling makes all current-page rows enter the viewport; scroll latency is included.'})
 nested=['ssh','-T','-o','BatchMode=yes','-o','StrictHostKeyChecking=yes','minino@192.168.254.105','python3 -u -c '+shlex.quote(SENDER)]
 sender=subprocess.Popen(SSH+[' '.join(shlex.quote(x) for x in nested)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,bufsize=1)
 def rpc(v):sender.stdin.write(json.dumps(v)+'\n');sender.stdin.flush();return json.loads(sender.stdout.readline())
 ready=json.loads(sender.stdout.readline())
 if ready.get('ntp')!='yes':raise RuntimeError('Guest clock not synchronized')
 clocks=[]
 for _ in range(8):
  a=time.time();r=rpc({'clock':True});b=time.time();clocks.append({'round_trip':b-a,'guest_minus_observer_bounds':[r['epoch']-b,r['epoch']-a]})
 save(ROOT/(RUN+'-guest-clock-before.json'),{'samples':clocks,'offset_bounds':min(clocks,key=lambda r:r['round_trip'])['guest_minus_observer_bounds']})
 time.sleep(8)
 recorder=subprocess.Popen(['python3',str(S/'capture-lab-egress.py'),'--output',str(cap),'--stop-label',RUN])
 try:
  time.sleep(4)
  for number in range(options.start_trial,11):
   label='seg-egress-pilot-04' if number==0 else f'seg-egress-trial-{number+10:02d}'
   allrows=rows(cap);samples=[r for r in allrows if r['kind']=='sample']
   if len(samples)<3 or not all(stable(r) for r in samples[-3:]):raise RuntimeError('Fresh stable baseline required')
   baseline=samples[-3]['started_utc'];print(json.dumps({'label':label,'phase':'starting'}),flush=True)
   arm=fw('arm',label);activation=fw('enable',label)
   applied_deadline=time.monotonic()+8
   while True:
    observed=[r for r in rows(cap) if r['kind']=='sample' and r.get('started_utc','')>=activation['request_started_utc']]
    if observed and observed[-1].get('probe',{}).get('success') is False:break
    if time.monotonic()>applied_deadline:raise RuntimeError('Live policy has not caused an actual probe failure; do not emit packets')
    time.sleep(.1)
   packets=rpc({'label':label});save(ROOT/(label+'-stimuli.json'),{'arm':arm,'activation':activation,'packets':packets})
   deadline=time.monotonic()+50
   while True:
    selected=[r for r in rows(cap) if r['kind']=='manifest' or r.get('started_utc','')>=baseline];samples=[r for r in selected if r['kind']=='sample'];result=classify(samples,activation,packets)
    if result:
     rendered=rows(BROWSER/'rendered-rows.jsonl')
     ids={v['id'] for r in rendered if r['kind']=='rendered' and r['resource']=='events' for v in r['rows'] if v['cells'][6]=='Vinculado a incidente'}
     if {e['id'] for e in result['events'] if e['normalized_data'].get('checkmkState')!='OK'}<=ids:break
    if time.monotonic()>deadline:raise RuntimeError('Missing source/correlation/recovery evidence; stop further interventions')
    time.sleep(.5)
   native=source_packets([p['source_port'] for p in packets['packets']],packets)
   if len(native)!=25:raise RuntimeError('Original packet reconciliation incomplete')
   restoration=fw('restore-status',label)
   if restoration['result'].get('restored') is not True:raise RuntimeError('Independent restoration not confirmed')
   raw=''.join(json.dumps(r)+'\n' for r in selected).encode();snapshot=ROOT/(label+'-snapshot.jsonl')
   with snapshot.open('xb') as f:snapshot.chmod(0o600);f.write(raw)
   result.update(label=label,trial=number,pilot=number==0,activation=activation,packets=packets,restoration=restoration,original_filterlog=native,snapshot_file=snapshot.name,snapshot_sha256=hashlib.sha256(raw).hexdigest());save(ROOT/(label+'.json'),result)
   print(json.dumps({'label':label,'phase':'complete','counts':result['counts']}),flush=True)
   time.sleep(3+number%3)
 finally:
  try:fw('disable')
  finally:
   subprocess.run(SSH+['sudo -n touch /var/tmp/aegissoc-validation/stop-'+RUN],check=True);recorder.wait(timeout=40);sender.stdin.close();sender.wait(timeout=15)
if __name__=='__main__':main()
