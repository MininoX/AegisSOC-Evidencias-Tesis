#!/usr/bin/env python3
"""Install narrow active TCP checks for the reserved lab host; no general defaults."""
import json,pathlib,subprocess,time,urllib.request
SVC='AEGIS LAB SEGMENT EGRESS TCP45680'
config=json.loads(subprocess.check_output(['sudo','-u','postgres','psql','-X','-At','-d','aegissoc','-c',"SELECT row_to_json(t) FROM (SELECT endpoint,secret_ref FROM integration_config WHERE type='checkmk' AND enabled LIMIT 1)t"],text=True));user,secret=pathlib.Path(config['secret_ref'][5:]).read_text().splitlines()[:2];base=config['endpoint'].rstrip('/')
def req(path,method='GET',body=None,headers=None):
 h={'Authorization':'Bearer '+user+' '+secret,'Accept':'application/json',**(headers or {})}
 if body is not None:h['Content-Type']='application/json'
 q=urllib.request.Request(base+'/'+path,method=method,data=json.dumps(body).encode() if body is not None else None,headers=h)
 with urllib.request.urlopen(q,timeout=30) as r:
  raw=r.read();return (json.loads(raw) if raw else None,dict(r.headers))
def main():
 out=pathlib.Path('/var/tmp/aegissoc-validation/checkmk-segment-egress-config.json')
 if out.exists():raise RuntimeError('Existing configuration ledger must be preserved')
 out.parent.mkdir(mode=0o700,exist_ok=True)
 host={'host_name':{'match_on':['CentOS10_BASE'],'operator':'one_of'}}
 service={**host,'service_description':{'match_on':[SVC+'$'],'operator':'one_of'}}
 rules=[('active_checks:tcp',{'port':45680,'svc_description':SVC,'hostname':'192.168.250.110','timeout':1.0},host),('extra_service_conf:check_interval',1/60,service),('extra_service_conf:retry_interval',1/60,service),('extra_service_conf:max_check_attempts',1,service)]
 ledger={'service':SVC,'target_ip':'192.168.250.110','target_port':45680,'perspective':'Active TCP check runs on collector 192.168.254.5, in the same LAN segment as the reserved host. It probes the external control destination, not a local daemon on the guest.','rules':[]}
 with out.open('x') as f:out.chmod(0o600);json.dump(ledger,f)
 for name,value,conditions in rules:
  existing,_=req('domain-types/rule/collections/all?ruleset_name='+name.replace(':','%3A'))
  body={'ruleset':name,'folder':'/','properties':{'description':'AEGISSOC temporary segment egress validation'},'value_raw':repr(value),'conditions':conditions}
  r,_=req('domain-types/rule/collections/all','POST',body);ledger['rules'].append({'id':r['id'],'body':body,'previous_rule_ids':[x['id'] for x in existing.get('value',[])]})
  out.write_text(json.dumps(ledger,indent=2))
 changes,headers=req('domain-types/activation_run/collections/pending_changes')
 _,h=req('domain-types/activation_run/collections/pending_changes')
 act,_=req('domain-types/activation_run/actions/activate-changes/invoke','POST',{'redirect':False,'sites':['aegissoc_monitor'],'force_foreign_changes':False},{'If-Match':h['ETag']});ledger['activation_id']=act['id'];out.write_text(json.dumps(ledger,indent=2));print(json.dumps({'created_rule_ids':[r['id'] for r in ledger['rules']],'activation_id':act['id']}))
if __name__=='__main__':main()
