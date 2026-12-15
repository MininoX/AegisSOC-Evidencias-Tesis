#!/usr/bin/env python3
"""Read native VM power events and bound vCenter clock through SOAP CurrentTime.

No power or configuration mutations. Session cookie stays only in memory.
"""
import argparse,datetime as dt,hashlib,json,ssl,subprocess,time,urllib.request,xml.etree.ElementTree as E
from pathlib import Path
NS={'v':'urn:vim25'}
ENV='<soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><soapenv:Body>%s</soapenv:Body></soapenv:Envelope>'
LOGIN=r'''
import json,pathlib,subprocess,urllib.request,ssl,xml.etree.ElementTree as E
from xml.sax.saxutils import escape
r=json.loads(subprocess.check_output(['sudo','-u','postgres','psql','-X','-At','-d','aegissoc','-c',"SELECT row_to_json(t) FROM (SELECT endpoint,secret_ref FROM integration_config WHERE type='vmware' AND enabled LIMIT 1)t"],text=True));u,p=pathlib.Path(r['secret_ref'][5:]).read_text().splitlines()[:2];base=r['endpoint'].rstrip('/')
env='<soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/"><soapenv:Body>%s</soapenv:Body></soapenv:Envelope>'
body='<Login xmlns="urn:vim25"><_this type="SessionManager">SessionManager</_this><userName>'+escape(u)+'</userName><password>'+escape(p)+'</password></Login>'
q=urllib.request.Request(base+'/sdk',data=(env%body).encode(),headers={'Content-Type':'text/xml; charset=utf-8','SOAPAction':'"urn:vim25/7.0"'})
with urllib.request.urlopen(q,context=ssl._create_unverified_context(),timeout=10) as x:
 x.read();cookie=x.headers['Set-Cookie'].split(';')[0]
print(json.dumps({'base':base,'cookie':cookie}))
'''
def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--root',type=Path,required=True);a=p.parse_args();out=a.root/'vcenter-native-events.json'
 if out.exists():raise RuntimeError('Existing native evidence is preserved')
 auth=json.loads(subprocess.check_output(['ssh','-o','BatchMode=yes','minino@192.168.254.5','sudo -n python3 -'],input=LOGIN,text=True))
 def soap(body):
  q=urllib.request.Request(auth['base']+'/sdk',data=(ENV%body).encode(),headers={'Content-Type':'text/xml; charset=utf-8','SOAPAction':'"urn:vim25/7.0"','Cookie':auth['cookie']})
  with urllib.request.urlopen(q,context=ssl._create_unverified_context(),timeout=15) as r:return r.read()
 try:
  clocks=[]
  for _ in range(8):
   t0=time.time();x=E.fromstring(soap('<CurrentTime xmlns="urn:vim25"><_this type="ServiceInstance">ServiceInstance</_this></CurrentTime>'));t1=time.time();server=dt.datetime.fromisoformat(x.find('.//v:returnval',NS).text).timestamp();clocks.append({'round_trip_seconds':t1-t0,'vcenter_minus_observer_seconds_bounds':[server-t1,server-t0]})
  first=json.loads((a.root/'availability-visible-02-trial-01.json').read_text())['power']['off_request_started_utc'];last=json.loads((a.root/'availability-visible-02-trial-10.json').read_text())['recovery_verified_utc']
  body='<QueryEvents xmlns="urn:vim25"><_this type="EventManager">EventManager</_this><filter><entity><entity type="VirtualMachine">vm-1007</entity><recursion>self</recursion></entity><time><beginTime>'+first+'</beginTime><endTime>'+last+'</endTime></time><eventTypeId>VmPoweredOffEvent</eventTypeId><eventTypeId>VmPoweredOnEvent</eventTypeId><maxCount>100</maxCount></filter></QueryEvents>'
  raw=soap(body);events=[]
  for e in E.fromstring(raw).findall('.//v:returnval',NS):
   events.append({'key':e.findtext('v:key',namespaces=NS),'type':e.attrib.get('{http://www.w3.org/2001/XMLSchema-instance}type'),'created_time':e.findtext('v:createdTime',namespaces=NS),'vm_id':e.findtext('v:vm/v:vm',namespaces=NS),'message':e.findtext('v:fullFormattedMessage',namespaces=NS)})
  best=min(clocks,key=lambda x:x['round_trip_seconds']);result={'method':'Read-only EventManager.QueryEvents for vm-1007 and the recorded ten-cycle time interval; CurrentTime round-trip clock bounds','generated_utc':dt.datetime.now(dt.timezone.utc).isoformat(),'vcenter_minus_observer_seconds_bounds':best['vcenter_minus_observer_seconds_bounds'],'clock_samples':clocks,'events':events,'native_soap_sha256':hashlib.sha256(raw).hexdigest(),'limitations':['This is a post-hoc independent source-time refinement; the original power-request physical bounds remain reported.','Server clock stability across the recorded ten cycles is assumed, not proven by an earlier vCenter calibration.','A native event creation time need not equal the exact instant of physical power loss.']}
  with out.open('x') as f:out.chmod(0o600);json.dump(result,f,indent=2)
  p=a.root/'vcenter-native-events.xml';p.write_bytes(raw);p.chmod(0o600)
  print(json.dumps({'native_events':len(events),'clock_offset_seconds_bounds':best['vcenter_minus_observer_seconds_bounds'],'event_types':sorted({e['type'] for e in events})}))
 finally:
  soap('<Logout xmlns="urn:vim25"><_this type="SessionManager">SessionManager</_this></Logout>')
if __name__=='__main__':main()
