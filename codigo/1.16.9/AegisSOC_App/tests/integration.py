#!/usr/bin/env python3
"""Run against a disposable local PostgreSQL database, never development/production data.
Requires local `sudo -n -u postgres` for CREATE/DROP DATABASE and the dev DB credential.
"""
import base64,hashlib,http.cookiejar,json,os,pathlib,secrets,subprocess,tempfile,threading,time,urllib.request,urllib.error,urllib.parse,uuid
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
ROOT=pathlib.Path(__file__).resolve().parents[2]
DB='aegissoc_check_'+uuid.uuid4().hex[:12]
COUNT=0
PORT=int(os.environ.get('AEGISSOC_TEST_PORT','18080'))
PG_ADMIN=['sudo','-n','-u','postgres']
if os.environ.get('AEGISSOC_TEST_PG_ADMIN_PASSWORD'):
 PG_ADMIN=[]
 os.environ.update(PGHOST='127.0.0.1',PGUSER='postgres',PGPASSWORD=os.environ['AEGISSOC_TEST_PG_ADMIN_PASSWORD'])
BASE=f'http://127.0.0.1:{PORT}/api/v1/'

def run(args,**kw):return subprocess.run(args,check=True,capture_output=True,text=True,**kw)
def sql(text):return run(PG_ADMIN+['psql','-X','-At','-v','ON_ERROR_STOP=1','-d',DB],input=text).stdout.strip()
def check(value,description):
 global COUNT
 COUNT+=1
 if not value:raise AssertionError(description)
 print('PASS',description)
class Ollama(BaseHTTPRequestHandler):
 pause_next=False
 entered=threading.Event()
 release=threading.Event()
 def do_POST(self):
  if self.headers.get('Transfer-Encoding','').lower()=='chunked':
   chunks=[]
   while True:
    size=int(self.rfile.readline().strip().split(b';')[0],16)
    if size==0:self.rfile.readline();break
    chunks.append(self.rfile.read(size));self.rfile.read(2)
   payload=b''.join(chunks)
  else:payload=self.rfile.read(int(self.headers.get('Content-Length','0')))
  if Ollama.pause_next:
   Ollama.pause_next=False;Ollama.entered.set();Ollama.release.wait(10)
  request=json.loads(payload);answer={'summary':'Resumen de prueba con evidencia','findings':['Evento de prueba'],'recommendations':['Revisar evidencia'],'confidence':0.6,'limitations':['Servicio simulado para pruebas']}
  body=json.dumps({'model':request.get('model'),'response':json.dumps(answer)}).encode();self.send_response(200);self.send_header('Content-Type','application/json');self.end_headers()
  try:self.wfile.write(body)
  except BrokenPipeError:pass
 def log_message(self,*args):pass
class Client:
 def __init__(self):self.jar=http.cookiejar.CookieJar();self.opener=urllib.request.build_opener(urllib.request.HTTPCookieProcessor(self.jar))
 def request(self,path,method='GET',data=None,csrf=True,extra_headers=None):
  headers=dict(extra_headers or {})
  if method not in ('GET','HEAD') and csrf:headers['X-XSRF-TOKEN']=self.request('auth/csrf')[1]['csrfToken']
  if data is not None:headers['Content-Type']='application/json'
  req=urllib.request.Request(BASE+path,data=json.dumps(data).encode() if data is not None else None,headers=headers,method=method)
  try:r=self.opener.open(req,timeout=45)
  except urllib.error.HTTPError as e:r=e
  body=r.read();kind=r.headers.get('Content-Type','');value=json.loads(body) if 'json' in kind and body else body
  return r.status,value,r.headers
 def login(self,user,password):return self.request('auth/login','POST',{'username':user,'password':password},False)
server=None;api=None
with tempfile.TemporaryDirectory(prefix='aegissoc-integration-') as temp:
 try:
  run(PG_ADMIN+['createdb','-O',os.environ.get('POSTGRES_USER','aegissoc'),DB])
  migrations=[ROOT/'scripts/001_init.sql']+sorted((ROOT/'AegisSOC_App/database').glob('*.sql'))
  for migration in migrations:run(PG_ADMIN+['psql','-X','-v','ON_ERROR_STOP=1','-d',DB],input=migration.read_text())
  password=secrets.token_urlsafe(24);salt=secrets.token_bytes(16);digest=hashlib.pbkdf2_hmac('sha256',password.encode(),salt,600000)
  stored='pbkdf2-sha256$600000$'+base64.b64encode(salt).decode()+'$'+base64.b64encode(digest).decode()
  sql("INSERT INTO app_user(username,display_name,password_hash,role) VALUES ('qa_admin','Administrador QA','"+stored+"','admin'),('qa_viewer','Consulta QA','"+stored+"','viewer');")
  # An old event outside the first 200 must still be searchable.
  sql("INSERT INTO raw_event(id,source,raw_payload) SELECT md5('raw'||g)::uuid,'wazuh','{}'::jsonb FROM generate_series(1,240) g; INSERT INTO normalized_event(id,raw_event_id,source,occurred_at,asset_key,category,severity,title,fingerprint) SELECT md5('event'||g)::uuid,md5('raw'||g)::uuid,'wazuh',now()-(g*interval '10 minutes'),'qa-host','alert','high',CASE WHEN g=240 THEN 'historic-needle' ELSE 'Fixture '||g END,repeat('0',64) FROM generate_series(1,240)g;")
  server=ThreadingHTTPServer(('127.0.0.1',0),Ollama);threading.Thread(target=server.serve_forever,daemon=True).start()
  env={**os.environ,'POSTGRES_DB':DB,'POSTGRES_HOST':'127.0.0.1','ASPNETCORE_ENVIRONMENT':'Development','ASPNETCORE_URLS':f'http://127.0.0.1:{PORT}','AEGISSOC_KEYRING':temp+'/keys','AEGISSOC_RUN_COLLECTORS':'false','AEGISSOC_RETENTION_DAYS':'0','OLLAMA_BASE_URL':f'http://127.0.0.1:{server.server_port}'}
  log=open(temp+'/api.log','w');api=subprocess.Popen(['dotnet',str(ROOT/'AegisSOC_App/api/bin/Debug/net10.0/AegisSoc.Api.dll')],env=env,cwd=ROOT/'AegisSOC_App/api',stdout=log,stderr=log)
  for _ in range(100):
   try:
    urllib.request.urlopen(f'http://127.0.0.1:{PORT}/health',timeout=1);break
   except (OSError,urllib.error.URLError):time.sleep(.1)
  else:raise RuntimeError('Test API did not start: '+pathlib.Path(temp+'/api.log').read_text()[-4000:])
  anon=Client();admin=Client();viewer=Client()
  check(anon.request('browse/events')[0]==401,'Unauthenticated requests denied')
  check(admin.login('qa_admin',password)[0]==200,'Administrator login')
  check(viewer.login('qa_viewer',password)[0]==200,'Viewer login')
  check(anon.request('admin/sites')[0]==401,'Site options require authentication')
  check(viewer.request('admin/sites')[0]==403,'Site options require administrator role')
  code,sites,_=admin.request('admin/sites')
  check(code==200 and sites==[],'Incident and user forms can load site options without configured sites')
  check(admin.request('browse/incidents?status=investigating&statusCounts=true')[0]==200,'Initial incident tab loads with status counts')
  check(admin.request('browse/users')[0]==200,'User and role list loads with the current schema')
  own_audit=admin.request('browse/audit?actor=qa_admin')[1]
  check(own_audit['total']>0 and all(row['actor']=='qa_admin' for row in own_audit['items']),'Audit user filter is exact')
  check(admin.request('browse/audit?actor=missing-user')[1]['total']==0,'Unknown audit actor returns an empty list')
  check({'qa_admin','qa_viewer'} <= {row['actor'] for row in admin.request('admin/audit/users')[1]},'Audit filter options include recorded users')
  check(viewer.request('admin/audit/users')[0]==403,'Audit user options restricted to administrators')
  for fmt in ['csv','json','pdf']:
   code,body,headers=admin.request('exports/audit?format='+fmt+'&actor=qa_viewer')
   check(code==200 and headers['X-Export-Count']=='1',fmt+' audit export respects selected user')
   if fmt=='json':check(all(row['actor']=='qa_viewer' for row in body['items']),'Audit JSON contains only selected user')
  check(viewer.request('browse/users')[0]==403,'Viewer cannot read user administration')
  check(viewer.request('exports/audit?format=pdf')[0]==403,'Viewer cannot export audit PDF')
  check(viewer.request('assets','POST',{'assetKey':'forbidden'})[0]==403,'Viewer cannot create assets')
  check(admin.request('assets','POST',{'assetKey':'no-csrf'},False)[0]==400,'Missing CSRF header rejected')
  result=admin.request('browse/events?search=historic-needle')[1];check(result['total']==1 and result['items'][0]['title']=='historic-needle','Search reaches records beyond 24 hours and the first 200')
  check(admin.request('browse/events?page=2&pageSize=50')[1]['total']==240,'Pagination reports complete count')
  check(admin.request('browse/events?source=checkmk')[1]['total']==0,'Source filter applied in database')
  check(admin.request('browse/events?search=%25')[1]['total']==0,'Search wildcard escaped')
  check(admin.request('browse/events?sort=source&direction=asc')[0]==200,'Column ordering accepts field names safely')
  check(admin.request('browse/events?sort=%27%3BSELECT+1')[0]==200,'Invalid ordering cannot inject SQL')
  check(admin.request('browse/events?from=2026-11-01T12:00')[0]==400,'Offsetless dates rejected')
  check(admin.request('exports/events?format=pdf&from=2026-11-02T00:00:00Z&to=2026-11-01T00:00:00Z')[0]==400,'Reverse export period rejected')
  created=admin.request('assets','POST',{'assetKey':'qa-host','hostname':'Prueba','ipAddress':'192.0.2.1','criticality':'high','assetType':'host'});check(created[0]==200,'Create asset');asset=created[1]
  check(admin.request('assets/'+asset['id'],'PUT',{'hostname':'Nombre actualizado'})[0]==200,'Update asset transaction commits')
  check(admin.request('details/assets/'+asset['id'])[1]['record']['hostname']=='Nombre actualizado','Read asset after update')
  for forwarded,reported,local,external,source in [
   ('192.168.1.24','8.8.8.8','192.168.1.24','8.8.8.8','client'),
   ('8.8.4.4','1.1.1.1',None,'8.8.4.4','connection'),
   ('::ffff:192.168.1.24','not-an-ip','192.168.1.24',None,None),
   ('fd00::24','2606:4700:4700::1111','fd00::24','2606:4700:4700::1111','client'),
   ('192.168.1.24','10.1.2.3','192.168.1.24',None,None),
  ]:
   response=admin.request('assets/'+asset['id'],'PUT',{'hostname':'Nombre actualizado'},extra_headers={'X-Forwarded-For':forwarded,'X-Client-Public-IP':reported})
   check(response[0]==200,'Audit connection capture does not block action')
   rows=admin.request('browse/audit?actor=qa_admin&search=asset.update')[1]['items']
   record=rows[0]
   check((record['localIp'],record['externalIp'],record['externalIpSource'])==(local,external,source),'Audit captures connection and NAT report provenance: '+forwarded)
  legacy=admin.request('admin/audit')[1]
  check(all('localIp' in row and 'externalIp' in row for row in legacy),'Legacy audit API includes connection addresses')

  check(admin.request('assets','POST',{'assetKey':'bad-ip','ipAddress':'not-an-ip'})[0]==400,'Invalid address returns useful validation')
  browsed=admin.request('browse/assets')[1]['items'][0];check(browsed['ipAddress']=='192.0.2.1' and 'criticality' not in browsed,'Assets show a clean IP without unused criticality')
  check(admin.request('browse/assets?severity=critical')[1]['total']==1,'Legacy asset severity filter cannot hide inventory')
  check(admin.request('browse/assets?to=2000-01-01T00:00:00Z')[1]['total']==0,'Asset period actually filters last observation')
  for category in ['alert','firewall']:
   admin.request('events','POST',{'source':'pfsense-suricata','occurredAt':time.strftime('%Y-%m-%dT%H:%M:%SZ',time.gmtime()),'category':category,'severity':'medium','title':'Network QA '+category,'rawPayload':{'test':'network'}})
  network_query='source=pfsense-suricata&category=alert'
  filtered=admin.request('browse/events?'+network_query)[1]
  check(filtered['total']==1 and filtered['items'][0]['category']=='alert','Suricata filter separates alerts from firewall traffic')
  for fmt in ['csv','json','pdf']:
   code,body,headers=admin.request('exports/events?format='+fmt+'&'+network_query)
   check(code==200 and headers['X-Export-Count']=='1',fmt.upper()+' respects network category filter')
  rule={'ruleKey':'QA_CUSTOM','name':'Detección QA','enabled':False,'ruleJson':{'templateKey':'WAZUH_HIGH_SEVERITY','sources':['wazuh'],'windowSeconds':86400,'threshold':1,'deduplicateSeconds':900,'incident':{'title':'Prueba','severity':'high','status':'open'}}}
  response=admin.request('rules','POST',rule);check(response[0]==201,'Rule JSONB insert succeeds');rule_id=response[1]['id']
  rule['ruleJson']['threshold']=2;check(admin.request('rules/'+rule_id,'PUT',rule)[0]==200,'Rule condition update succeeds')
  check(json.loads(admin.request('details/rules/'+rule_id)[1]['record']['ruleJson'])['threshold']==2,'Rule condition round trip matches saved value')
  check(admin.request('rules/simulate','POST',rule)[1]['groups']>0,'Rule simulation finds matches without creating incidents')
  rule['ruleJson']['match']={};check(admin.request('rules/'+rule_id,'PUT',rule)[0]==400,'Unsupported condition cannot silently save');del rule['ruleJson']['match']
  event=admin.request('events','POST',{'source':'wazuh','occurredAt':time.strftime('%Y-%m-%dT%H:%M:%SZ',time.gmtime()),'category':'alert','severity':'high','title':'=1+2','assetKey':'qa-host','rawPayload':{'test':'csv'}});check(event[0]==202,'Create evidence');event_id=event[1]['eventId']
  combined=admin.request('browse/events?asset=qa-host&source=wazuh&severity=high&category=alert')[1]
  check(combined['total']==241 and any(e['id']==event_id for e in combined['items']),'Combined indexed filters retain exact total and newest matching evidence')
  check(admin.request('browse/events?asset=missing-host&source=wazuh')[1]['total']==0,'Asset filter excludes unrelated source evidence')
  check('rawPayload' in admin.request('details/events/'+event_id)[1]['evidence'],'Event details include original evidence')
  case=admin.request('incidents','POST',{'title':'Caso QA','severity':'high','eventIds':[event_id],'assignedTo':'Analista QA'})[1];case_id=case['id']
  cases_by_source=admin.request('browse/incidents?source=wazuh&status=active')[1]['items']
  check(any(row['id']==case_id for row in cases_by_source),'Array source predicate retains the active case linked to Wazuh evidence')
  check(admin.request('browse/assets?source=wazuh&asset=qa-host')[1]['total']==1,'Array source and exact asset predicates retain discovered inventory')
  seen=case['lastSeen'];check(admin.request('incidents/'+case_id,'PUT',{'status':'investigating','resolution':'En revisión'})[0]==200,'Incident workflow update')
  check(admin.request('details/incidents/'+case_id)[1]['record']['lastSeen']==seen,'Administrative edit does not alter evidence time')
  check(admin.request('incidents/'+case_id+'/comments','POST',{'body':'Revisé la evidencia'})[0]==200,'Case comments saved')
  check(len(admin.request('details/incidents/'+case_id)[1]['comments'])==1,'Case timeline includes comments')
  check(admin.request('incidents/'+case_id,'DELETE',{})[0]==204,'Closing retains case')
  for fmt in ['csv','json','pdf']:
   code,body,headers=admin.request('exports/events?'+urllib.parse.urlencode({'format':fmt,'search':'=1+2','timezone':'America/Santiago'}));check(code==200 and headers['X-Export-Count']=='1',fmt.upper()+' uses exact same filtered evidence')
   if fmt=='csv':check(b'"\t=1+2"' in body,'CSV formula is treated as text')
   if fmt=='json':check(body['metadata']['timezone']=='America/Santiago' and body['items'][0]['title']=='=1+2','JSON preserves faithful data and metadata')
   if fmt=='pdf':
    check(body[:5]==b'%PDF-','PDF contains a valid PDF signature');out=pathlib.Path('/tmp/aegissoc-qa/filtered-report.pdf');out.parent.mkdir(exist_ok=True);out.write_bytes(body)
  code,multi,_=admin.request('exports/events?format=pdf&search=Fixture%201')
  check(code==200 and multi[:5]==b'%PDF-','Multi-page PDF export renders larger result sets')
  pathlib.Path('/tmp/aegissoc-qa/multipage-report.pdf').write_bytes(multi)
  check(admin.request('reports/assets?format=json&to=2000-01-01T00:00:00Z')[1]['metadata']['total']==0,'Legacy report route shares date filters')
  check(all(row['readOnly'] for row in admin.request('browse/settings')[1]['items'] if row['id']!='SESSION_TIMEOUT_SECONDS'),'Effective settings catalogue marks host-managed values')
  check(admin.request('admin/settings','POST',{'key':'fake','value':True})[0]==400,'Unsupported settings cannot pretend to configure services')
  job=admin.request('ai/analyses/generate','POST',{'eventIds':[event_id]});check(job[0]==202,'AI work queued')
  for _ in range(100):
   time.sleep(.1);state=admin.request('ai/jobs/'+job[1]['id'])[1]
   if state['state'] in ['completed','failed']:break
  check(state['state']=='completed','Persistent AI work completes with test provider');analysis=json.loads(state['result']);analysis_id=analysis['id']
  check(admin.request('ai/analyses/'+analysis_id+'/review','PUT',{'decision':'accepted','comment':'Evidencia revisada'})[0]==200,'Analyst review recorded')
  check(analysis['title']=='Evento · =1+2','AI name generated from evidence')
  check(admin.request('browse/ai?search='+urllib.parse.quote(analysis['title']))[1]['total']==1,'AI name is searchable')
  for invalid in ['', ' ', 'x'*241, 42]:
   check(admin.request('ai/analyses/'+analysis_id+'/title','PUT',{'title':invalid})[0]==400,'Invalid analysis name rejected '+str(invalid)[:12])
  check(viewer.request('ai/analyses/'+analysis_id+'/title','PUT',{'title':'Forbidden'})[0]==403,'Viewer cannot rename analysis')
  check(admin.request('ai/analyses/'+str(uuid.uuid4())+'/title','PUT',{'title':'Missing'})[0]==404,'Renaming missing analysis returns 404')
  check(admin.request('ai/analyses/'+analysis_id+'/title','PUT',{'title':'  Investigación de acceso QA  '})[0]==200,'Administrator can rename analysis')
  check(admin.request('browse/ai?search='+urllib.parse.quote('Investigación de acceso QA'))[1]['total']==1,'Renamed analysis is searchable')
  check(admin.request('details/ai/'+analysis_id)[1]['record']['title']=='Investigación de acceso QA','Trimmed name persists in details')
  check(anon.request('exports/ai/'+analysis_id)[0]==401,'Individual download requires authentication')
  check(viewer.request('exports/audit/'+analysis_id)[0]==403,'Individual audit download enforces admin role')
  check(admin.request('exports/audit/'+analysis_id)[0]==404,'UUID report route rejects numeric audit identifiers safely')
  check(admin.request('exports/ai/'+str(uuid.uuid4()))[0]==404,'Missing individual report returns 404')
  check(admin.request('exports/ai/'+analysis_id+'?timezone=Invalid/Zone')[0]==400,'Individual report validates timezone')
  check(viewer.request('exports/ai/'+analysis_id)[0]==403,'Viewer cannot download individual AI reports')
  code,pdf,headers=admin.request('exports/ai/'+analysis_id)
  check(code==200 and pdf.startswith(b'%PDF-') and headers['Content-Type']=='application/pdf','Administrator can download individual AI report')
  pathlib.Path('/tmp/aegissoc-qa/analysis-individual.pdf').write_bytes(pdf)
  check(sql("SELECT count(*) FROM audit_log WHERE action='report.export' AND entity_id='"+analysis_id+"'")=='1','Individual report download audited')
  for resource in ['ai','incidents','assets','audit','rules','integrations','users']:
   code,pdf,_=admin.request('exports/'+resource+'?format=pdf')
   check(code==200 and pdf.startswith(b'%PDF-'),'Branded PDF renders '+resource)
   pathlib.Path('/tmp/aegissoc-qa/'+resource+'-report.pdf').write_bytes(pdf)
  custom=admin.request('ai/analyses/generate','POST',{'incidentId':case_id,'title':'Revisión individual del caso'})
  for _ in range(100):
   time.sleep(.1);custom_state=admin.request('ai/jobs/'+custom[1]['id'])[1]
   if custom_state['state'] in ['completed','failed']:break
  check(custom_state['state']=='completed' and json.loads(custom_state['result'])['title']=='Revisión individual del caso','Custom AI name survives asynchronous generation')
  check(admin.request('ai/analyses/generate','POST',{'eventIds':[event_id],'title':'x'*241})[0]==400,'Generation rejects overlong name before queueing')
  # Reapply backfill on a legacy blank title; preserve already named analyses.
  sql("UPDATE ai_analysis SET title='' WHERE id='"+analysis_id+"'")
  sql((ROOT/'AegisSOC_App/database/013_analysis_titles.sql').read_text())
  check(admin.request('details/ai/'+analysis_id)[1]['record']['title']=='Evento · =1+2','Legacy blank name backfilled from evidence')
  check(admin.request('browse/ai?search='+urllib.parse.quote('Revisión individual del caso'))[1]['total']==1,'Title migration preserves existing custom names')
  sql("UPDATE ai_job SET state='running',result_json=NULL,updated_at=now()-interval '32 minutes' WHERE id='"+job[1]['id']+"'")
  api.terminate();api.wait(timeout=15)
  api=subprocess.Popen(['dotnet',str(ROOT/'AegisSOC_App/api/bin/Debug/net10.0/AegisSoc.Api.dll')],env=env,cwd=ROOT/'AegisSOC_App/api',stdout=log,stderr=log)
  for _ in range(100):
   try:
    urllib.request.urlopen(f'http://127.0.0.1:{PORT}/health',timeout=1);break
   except (OSError,urllib.error.URLError):time.sleep(.1)
  for _ in range(100):
   recovered=admin.request('ai/jobs/'+job[1]['id'])[1]
   if recovered['state']=='completed':break
   time.sleep(.1)
  check(recovered['state']=='completed','Expired AI work lease recovers after API restart')
  check(sql("SELECT count(*) FROM ai_analysis WHERE job_id='"+job[1]['id']+"'")=='1','Recovered job reuses analysis without duplicate output')
  # Make audit fail to prove that a write cannot commit without its audit record.
  sql("CREATE FUNCTION qa_fail_audit() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN IF NEW.action='asset.update' THEN RAISE EXCEPTION 'qa audit failure'; END IF; RETURN NEW; END$$; CREATE TRIGGER qa_fail BEFORE INSERT ON audit_log FOR EACH ROW EXECUTE FUNCTION qa_fail_audit();")
  check(admin.request('assets/'+asset['id'],'PUT',{'hostname':'Must rollback'})[0]==500,'Audit failure returns error')
  check(admin.request('details/assets/'+asset['id'])[1]['record']['hostname']=='Nombre actualizado','Audit failure rolls back data mutation')
  sql('DROP TRIGGER qa_fail ON audit_log; DROP FUNCTION qa_fail_audit();')
  own=admin.request('auth/me')[1]['user']['id'];check(admin.request('admin/users/'+own,'PUT',{'enabled':False})[0]==409,'Last administrator cannot be disabled')
  cookie=next(c.value for c in viewer.jar if c.name=='aegissoc.sid');check(viewer.request('auth/logout','POST',{})[0]==204,'Logout succeeds')
  replay=urllib.request.Request(BASE+'auth/me',headers={'Cookie':'aegissoc.sid='+cookie})
  try:urllib.request.urlopen(replay);replay_status=200
  except urllib.error.HTTPError as e:replay_status=e.code
  check(replay_status==401,'Copied session cookie invalid after logout')
  check(viewer.request('auth/me')[0]==401,'Logged-out browser cannot restore session')
  correlation=run(['dotnet',str(ROOT/'AegisSOC_App/tests/bin/Debug/net10.0/Checks.dll'),'--correlation'],env={**env,'POSTGRES_DB':DB})
  print(correlation.stdout.strip());check('5000-event limit' in correlation.stdout,'Correlation regression suite')
  sql("INSERT INTO raw_event(id,source,raw_payload) SELECT md5('export-raw'||g)::uuid,'export-cap','{}'::jsonb FROM generate_series(1,10005)g; INSERT INTO normalized_event(raw_event_id,source,occurred_at,category,severity,title,fingerprint) SELECT md5('export-raw'||g)::uuid,'export-cap',now(),'alert','low','Export cap',repeat('6',64) FROM generate_series(1,10005)g")
  cap=admin.request('exports/events?format=json&source=export-cap')
  check(cap[0]==200 and cap[1]['metadata']['truncated'] and len(cap[1]['items'])==5000 and cap[2]['X-Total-Count']=='10005','Default export is capped at 5,000')
  ranged='reports/events/range?source=export-cap'
  head=admin.request(ranged+'&format=json&recordFrom=1&recordTo=100')
  check(head[0]==200 and len(head[1]['items'])==100 and head[1]['items']==cap[1]['items'][:100], 'Report interval 1–100 returns exactly those 100 rows')
  check(head[1]['metadata']['recordFrom']==1 and head[1]['metadata']['recordTo']==100 and head[2]['X-Export-Truncated']=='false','JSON and headers confirm requested interval')
  part=admin.request(ranged+'&format=json&recordFrom=5001&recordTo=10000')
  check(part[0]==200 and len(part[1]['items'])==5000 and not ({x['id'] for x in part[1]['items']} & {x['id'] for x in cap[1]['items']}),'A manual range may start beyond 5,000 and include 5,000 rows')
  for fmt in ['csv','pdf']:
   code,body,headers=admin.request(ranged+'&format='+fmt+'&recordFrom=10004&recordTo=10005')
   check(code==200 and headers['X-Export-Count']=='2' and '-10004-10005.' in headers['Content-Disposition'],fmt+' respects a noninitial interval')
  check(admin.request(ranged+'&format=json')[0]==400,'Range endpoint never falls back to the default export')
  for bounds in ['recordFrom=1','recordFrom=0&recordTo=1','recordFrom=5&recordTo=4','recordFrom=1.5&recordTo=2','recordFrom=10005&recordTo=10006','recordFrom=1&recordTo=5001']:
   check(admin.request(ranged+'&format=json&'+bounds)[0]==400,'Invalid manual range rejected: '+bounds)
  check(admin.request('exports/events?format=json&source=export-cap&recordFrom=1&recordTo=5001')[0]==400,'Legacy export cannot bypass the maximum interval')
  # Recoverability: restore a real dump into a second disposable database.
  dump_bytes=subprocess.run(PG_ADMIN+['pg_dump','-Fc','-d',DB],check=True,capture_output=True).stdout
  restore_db=DB+'_restore';run(PG_ADMIN+['createdb','-O',os.environ.get('POSTGRES_USER','aegissoc'),restore_db])
  try:
   subprocess.run(PG_ADMIN+['pg_restore','--exit-on-error','-d',restore_db],input=dump_bytes,check=True,capture_output=True)
   restored=run(PG_ADMIN+['psql','-X','-At','-d',restore_db,'-c','SELECT count(*) FROM normalized_event']).stdout.strip();check(int(restored)==int(sql('SELECT count(*) FROM normalized_event')),'Backup restores schema and evidence in isolated database')
  finally:run(PG_ADMIN+['dropdb','--force',restore_db])
  # Session policy is persisted, authorized, audited and enforced by the server.
  check(viewer.login('qa_viewer',password)[0]==200,'Viewer can start a fresh session')
  check(viewer.request('admin/settings/session','PUT',{'timeoutSeconds':0})[0]==403,'Viewer cannot change session policy')
  for invalid in [-1,1.5,'never',31536001,None]:
   check(admin.request('admin/settings/session','PUT',{'timeoutSeconds':invalid})[0]==400,'Invalid session timeout rejected '+repr(invalid))
  check(admin.request('admin/settings/session','PUT',{'timeoutSeconds':2},False)[0]==400,'Session policy requires CSRF protection')
  check(admin.request('admin/settings/session','PUT',{'timeoutSeconds':2})[0]==200,'Administrator can save timeout in seconds')
  check(sql("SELECT value::text FROM app_setting WHERE key='SESSION_TIMEOUT_SECONDS'")=='2','Session policy persists in PostgreSQL')
  check(sql("SELECT count(*) FROM audit_log WHERE action='settings.update' AND entity_id='SESSION_TIMEOUT_SECONDS'")=='1','Policy change is audited')
  sql("UPDATE app_session SET last_seen_at=now()-interval '10 seconds',expires_at=now()-interval '1 second' WHERE user_id=(SELECT id FROM app_user WHERE username='qa_viewer')")
  check(viewer.request('auth/me')[0]==401,'Expired session denied by server')
  check(admin.request('admin/settings/session','PUT',{'timeoutSeconds':0})[0]==200,'No-expiration policy can be enabled')
  check(viewer.request('auth/me')[0]==401,'Disabling expiry cannot restore an expired session')
  check(viewer.login('qa_viewer',password)[1]['expiresAt'] is None,'No-expiration login returns no deadline')
  sql("UPDATE app_session SET last_seen_at=now()-interval '400 days' WHERE user_id=(SELECT id FROM app_user WHERE username='qa_viewer')")
  check(viewer.request('auth/me')[0]==200,'No-expiration session remains valid after long inactivity')
  sql("UPDATE app_session SET last_seen_at=now()-interval '10 seconds' WHERE user_id=(SELECT id FROM app_user WHERE username='qa_viewer')")
  check(admin.request('admin/settings/session','PUT',{'timeoutSeconds':2})[0]==200,'Finite expiry can be restored without restart')
  check(viewer.request('auth/me')[0]==401,'New timeout applies to existing sessions')
  check(admin.request('admin/settings/session','PUT',{'timeoutSeconds':1})[0]==200,'One-second timeout is supported')
  check(viewer.login('qa_viewer',password)[0]==200,'Short session starts successfully')
  time.sleep(1.3)
  check(viewer.request('auth/me')[0]==401,'Session expires after actual elapsed seconds without activity')
  check(admin.login('qa_admin',password)[0]==200,'Administrator can sign in after expiry')
  check(admin.request('admin/settings/session','PUT',{'timeoutSeconds':1800})[0]==200,'Restore default session policy')
  # Site scope uses actual organization/asset relations and isolated user sessions.
  check(admin.request('admin/users','POST',{'username':'qa_operator','displayName':'Operador QA','role':'operator','password':password})[0]==201,'Administrator can assign the fixed operator role')
  operator=Client();check(operator.login('qa_operator',password)[0]==200,'Operator login in legacy single-scope installation')
  check(operator.request('admin/users')[0]==403 and operator.request('browse/rules')[0]==403 and operator.request('details/integrations/'+str(uuid.uuid4()))[0]==403,'Operator cannot read administration or configuration')
  check(operator.request('assets','POST',{'assetKey':'forbidden'})[0]==403,'Operator cannot administer assets')
  check(operator.request('ai/analyses/'+analysis_id+'/title','PUT',{'title':'Forbidden'})[0]==403,'Operator cannot modify AI analysis')
  check(operator.request('browse/audit')[1]['total']==1,'Operator audit shows only own activity')
  check(viewer.login('qa_viewer',password)[0]==200,'Viewer session before activating site scope')

  site_a,site_b=str(uuid.uuid4()),str(uuid.uuid4())
  sql(f"""
   INSERT INTO organization(name) VALUES ('QA Norte'),('QA Sur');
   INSERT INTO site(id,organization_id,name)
   SELECT '{site_a}'::uuid,id,'Sede A' FROM organization WHERE name='QA Norte'
   UNION ALL SELECT '{site_b}'::uuid,id,'Sede B' FROM organization WHERE name='QA Sur';
  """)
  check(operator.request('browse/events')[0]==401 and viewer.request('dashboard/summary')[0]==401,'Unassigned sessions fail closed when sites exist')
  users=admin.request('browse/users')[1]['items']
  operator_id=next(user['id'] for user in users if user['username']=='qa_operator')
  viewer_id=next(user['id'] for user in users if user['username']=='qa_viewer')
  check(admin.request('admin/users/'+operator_id,'PUT',{'siteId':site_a})[0]==200,'Administrator assigns operator to a site')
  check(admin.request('admin/users/'+viewer_id,'PUT',{'siteId':site_b})[0]==200,'Administrator assigns viewer to another organization and site')
  check(len(admin.request('admin/sites')[1])==2,'Site options include both organizations')
  check(operator.login('qa_operator',password)[1]['user']['siteId']==site_a and viewer.login('qa_viewer',password)[1]['user']['siteId']==site_b,'Sessions carry the assigned site')
  a_asset=admin.request('assets','POST',{'assetKey':'qa-site-a'})[1]['id']
  check(admin.request('assets/'+a_asset,'PUT',{'siteId':site_a})[0]==200,'Administrator can assign an existing asset to a site')
  b_asset=admin.request('assets','POST',{'assetKey':'qa-site-b','siteId':site_b})[1]['id']
  check(operator.request('browse/assets')[1]['total']==1 and viewer.request('assets')[1][0]['id']==b_asset,'Inventory obeys site on both list APIs and pooled connections')
  check(operator.request('details/assets/'+b_asset)[0]==404 and viewer.request('details/assets/'+a_asset)[0]==404,'Cross-site asset IDs are hidden')

  def fixture_event(asset_key,title,timestamp):
   response=admin.request('events','POST',{'source':'qa-scope','assetKey':asset_key,'category':'alert','title':title,'severity':'high','occurredAt':timestamp,'rawPayload':{'fixture':title}})
   check(response[0]==202,'Seed event '+title)
   return response[1]['eventId']
  first=fixture_event('qa-site-a','QA inicio','2026-09-06T04:00:00Z')
  last=fixture_event('qa-site-a','QA cierre','2026-09-07T02:59:59.999999Z')
  outside=fixture_event('qa-site-a','QA día siguiente','2026-09-07T03:00:00Z')
  foreign=fixture_event('qa-site-b','QA otro sitio','2026-09-06T15:00:00Z')
  check(operator.request('browse/events?source=qa-scope')[1]['total']==3 and len(viewer.request('events')[1])==1,'Events are scoped, including legacy list')
  check(operator.request('details/events/'+first)[1]['evidence']['rawPayload'] is not None and operator.request('details/events/'+foreign)[0]==404,'Raw evidence inherits event scope')
  check(operator.request('dashboard/summary')[1]['assetsMonitored']==1,'Dashboard metrics use site scope')
  check(operator.request('facets/events/assets?source=qa-scope')[1]==['qa-site-a'] and
        operator.request('facets/events/assets?source=checkmk')[1]==[],'Report asset choices respect source and site')
  check(admin.request('facets/assets/assets?source=qa-scope')[1]==['qa-site-a','qa-site-b'],'Inventory report options use source provenance')
  check(operator.request('events/'+foreign+'/triage','PUT',{'severity':'low'})[0]==404,'Operator cannot triage foreign evidence')
  check(viewer.request('events/'+foreign+'/triage','PUT',{'severity':'low'})[0]==403,'Viewer cannot triage even within own site')
  code,triage,_=operator.request('events/'+first+'/triage','PUT',{'acknowledge':True,'severity':'medium'})
  check(code==200 and triage['acknowledgedAt'] and triage['analystSeverity']=='medium','Operator can acknowledge and classify')
  check(operator.request('details/events/'+first)[1]['record']['severity']=='high','Analyst decision preserves original severity')

  case=operator.request('incidents','POST',{'title':'QA caso de sede','severity':'medium','assignedTo':'Turno QA','eventIds':[first],'siteId':site_b})
  check(case[0]==201,'Operator creates a routine case in own site even with a foreign site in payload')
  case_id=case[1]['id']
  check(operator.request('incidents/'+case_id,'PUT',{'status':'investigating','assignedTo':'Analista QA'})[0]==200,'Operator updates and assigns a routine case')
  counts=operator.request('browse/incidents?status=investigating&statusCounts=true&search=QA%20caso%20de%20sede')[1]
  check(counts['total']==1 and counts['statusCounts']['investigating']==1 and counts['statusCounts']['active']==1,'Incident status counts respect filters and site')
  check(operator.request('browse/incidents?status=closed&statusCounts=true&search=QA%20caso%20de%20sede')[1]['statusCounts']['investigating']==1,'Tab counts ignore only the current status')
  check(viewer.request('details/incidents/'+case_id)[0]==404,'Incident details are hidden across sites')
  check(operator.request('incidents/'+case_id+'/comments','POST',{'body':'Comentario QA'})[0]==200,'Operator can comment')
  check(operator.request('incidents/'+case_id+'/evidence','POST',{'eventIds':[last,foreign]})[0]==400,'Mixed evidence request rejected atomically')
  check(operator.request('details/incidents/'+case_id)[1]['eventCount']==1,'Rejected evidence did not partially persist')
  check(operator.request('incidents/'+case_id+'/evidence','POST',{'eventIds':[last]})[1]['added']==1 and operator.request('incidents/'+case_id+'/evidence','POST',{'eventIds':[last]})[1]['added']==0,'Evidence attachment is idempotent')
  check(operator.request('incidents/'+case_id+'/evidence','DELETE',{'eventIds':[last]})[0]==405,'No evidence deletion route')
  critical=admin.request('incidents','POST',{'title':'QA crítico','severity':'critical','siteId':site_a})[1]['id']
  check(operator.request('incidents/'+critical,'DELETE')[0]==403 and operator.request('incidents/'+critical,'PUT',{'severity':'low'})[0]==403,'Operator cannot close or downgrade a critical case')
  check(operator.request('incidents/'+case_id,'DELETE')[0]==204,'Operator can close routine case')
  mixed=admin.request('incidents','POST',{'title':'QA caso mixto','siteId':site_a,'eventIds':[first,foreign]})[1]['id']
  check(operator.request('details/incidents/'+mixed)[0]==404 and admin.request('details/incidents/'+mixed)[0]==200,'Mixed-site case remains visible only to administrator')
  check(operator.request('exports/events/'+foreign)[0]==404,'Individual export cannot bypass site scope')
  check(viewer.request('reports/events?format=json')[0]==403,'Viewer cannot generate reports')
  period='source=qa-scope&fromDate=2026-09-06&toDate=2026-09-06&timezone=America/Santiago'
  preview=operator.request('browse/events?'+period)[1]
  check(preview['total']==2 and {row['id'] for row in preview['items']}=={first,last},'Calendar preview includes both edges of the 23-hour Santiago day')
  for fmt in ['csv','json','pdf']:
   code,data,headers=operator.request('reports/events?format='+fmt+'&'+period)
   check(code==200 and headers['X-Export-Count']=='2',fmt+' export uses identical calendar and site bounds')
  check(operator.request('reports/events?format=json&fromDate=2026-09-07&toDate=2026-09-06')[0]==400,'Reversed calendar range rejected')
  check(operator.request('browse/events?fromDate=2026-02-30')[0]==400,'Invalid calendar date rejected')
  audit=operator.request('exports/audit?format=json')[1]['items']
  check({row['actor'] for row in audit}=={'qa_operator'} and 'incident.evidence.add' in {row['action'] for row in audit},'Operator exports own site audit only')
  admin_audit=next(row for row in admin.request('browse/audit')[1]['items'] if row['actor']=='qa_admin')
  check(operator.request('details/audit/'+str(audit[0]['id']))[0]==200 and operator.request('details/audit/'+str(admin_audit['id']))[0]==404,'Audit details enforce actor and site by numeric ID')
  check(operator.request('admin/audit/users')[0]==403,'Operator cannot enumerate other audit actors')
  check(operator.request('browse/audit?actor=qa_admin')[1]['total']==0,'Audit user filter cannot escape operator scope')
  check(viewer.request('ai/analyses/generate','POST',{'eventIds':[foreign]})[0]==403,'Viewer cannot generate AI analyses')
  check(operator.request('ai/analyses/generate','POST',{'eventIds':[foreign]})[0]==404,'Operator cannot analyze another site event')
  check(operator.request('ai/analyses/generate','POST',{'eventIds':[first,foreign]})[0]==404,'Mixed-site AI request rejected before queueing')
  check(operator.request('ai/analyses/generate','POST',{'incidentId':mixed})[0]==404,'Operator cannot analyze mixed-site incident')
  check(operator.request('ai/jobs/'+job[1]['id'])[0]==404,'Operator cannot read administrator AI job')
  ai_request=operator.request('ai/analyses/generate','POST',{'eventIds':[first],'title':'Análisis operador'})
  check(ai_request[0]==202,'Operator can queue an AI analysis within own site')
  for _ in range(100):
   generated=operator.request('ai/jobs/'+ai_request[1]['id'])[1]
   if generated['state'] in ['completed','failed']:break
   time.sleep(.1)
  check(generated['state']=='completed','Operator analysis completes through scoped worker')
  generated_record=json.loads(generated['result'])
  check(operator.request('details/ai/'+generated_record['id'])[1]['record']['inputEventIds']==[first],'Operator analysis uses selected site evidence')
  check(viewer.request('details/ai/'+generated_record['id'])[0]==404,'Another site cannot read operator analysis')
  event_preview=operator.request('details/events/'+first)[1]['analysisPreview']
  check(event_preview['id']==generated_record['id'] and json.loads(event_preview['resultJson'])['summary'],'Event detail includes the latest authorized single-event analysis')
  check(admin.request('details/events/'+foreign)[1]['analysisPreview'] is None,'Event without direct analysis has no preview')
  check(viewer.request('ai/jobs/'+ai_request[1]['id'])[0]==403,'Viewer cannot poll AI jobs')
  case_ai=operator.request('ai/analyses/generate','POST',{'incidentId':case_id})
  check(case_ai[0]==202,'Operator can analyze a visible incident')
  for _ in range(100):
   case_state=operator.request('ai/jobs/'+case_ai[1]['id'])[1]
   if case_state['state'] in ['completed','failed']:break
   time.sleep(.1)
  check(case_state['state']=='completed','Operator incident analysis completes')
  case_preview=operator.request('details/incidents/'+case_id)[1]['analysisPreview']
  check(case_preview['id']==json.loads(case_state['result'])['id'] and json.loads(case_preview['resultJson'])['summary'],'Incident detail includes the latest authorized analysis')
  check(operator.request('details/events/'+first)[1]['analysisPreview']['id']==event_preview['id'],'Incident analysis does not replace the event preview')
  analyzed_events=operator.request('browse/events?status=analyzed&source=qa-scope&pageSize=1')[1]
  check(analyzed_events['total']==1 and [row['id'] for row in analyzed_events['items']]==[first],
        'Analyzed events include only authorized events with a direct analysis')
  check(operator.request('browse/events?status=analyzed&source=qa-scope&pageSize=1&page=2')[1]['items']==[],
        'Analyzed event view preserves pagination')
  check(viewer.request('browse/events?status=analyzed&source=qa-scope')[1]['total']==0,
        'Analyzed event view respects the reader site')
  analyzed_cases=operator.request('browse/incidents?status=analyzed&statusCounts=true&search=QA%20caso')[1]
  check(analyzed_cases['total']==1 and analyzed_cases['statusCounts']['analyzed']==1 and analyzed_cases['items'][0]['id']==case_id,
        'Analyzed incidents preserve search and count analyzed cases regardless of lifecycle state')
  analyzed_export=operator.request('exports/incidents?format=json&status=analyzed&search=QA%20caso')[1]
  check([row['id'] for row in analyzed_export['items']]==[case_id],'Incident export respects the Analyzed tab')

  Ollama.entered.clear();Ollama.release.clear();Ollama.pause_next=True
  running_id=operator.request('ai/analyses/generate','POST',{'eventIds':[first],'title':'Primero en curso'})[1]['id']
  check(Ollama.entered.wait(6),'First analysis starts inference')
  queued_id=operator.request('ai/analyses/generate','POST',{'eventIds':[first],'title':'Segundo en espera'})[1]['id']
  remaining_id=operator.request('ai/analyses/generate','POST',{'eventIds':[first],'title':'Tercero en espera'})[1]['id']
  queue=operator.request('ai/jobs')[1]
  check([(row['id'],row['state'],row['title']) for row in queue]==[
   (running_id,'running','Primero en curso'),(queued_id,'queued','Segundo en espera'),(remaining_id,'queued','Tercero en espera')
  ],'AI queue lists own jobs with names in creation order')
  check(viewer.request('ai/jobs')[0]==403 and admin.request('ai/jobs/'+queued_id,'DELETE')[0]==404,'AI queue and cancel enforce account permissions')
  check(operator.request('ai/jobs/'+queued_id,'DELETE')[0]==204 and operator.request('ai/jobs/'+queued_id,'DELETE')[0]==204,'Queued cancellation is idempotent')
  check(operator.request('ai/jobs/'+running_id,'DELETE')[0]==204,'Running analysis can be cancelled')
  for _ in range(50):
   remaining=operator.request('ai/jobs/'+remaining_id)[1]
   if remaining['state'] in ['completed','failed']:break
   time.sleep(.1)
  check(remaining['state']=='completed' and not Ollama.release.is_set(),'Cancelling inference releases the worker to process the next job')
  Ollama.release.set()
  cancelled=operator.request('ai/jobs?tracked='+running_id+','+queued_id)[1]
  check([row['state'] for row in cancelled]==['cancelled','cancelled'] and
        sql(f"SELECT count(*) FROM ai_analysis WHERE job_id IN ('{running_id}','{queued_id}')")=='0','Cancelled jobs persist without an analysis result')
  check(operator.request('ai/jobs/'+remaining_id,'DELETE')[0]==409,'Completed analysis cannot be cancelled')
  check(sql(f"SELECT count(*) FROM audit_log WHERE action='ai.analysis.cancel' AND entity_id IN ('{running_id}','{queued_id}')")=='2','Cancellations are audited once')
  Ollama.entered.clear();Ollama.release.clear()
  check(operator.request('admin/users/'+operator_id,'PUT',{'siteId':site_b})[0]==403,'Operator cannot change own scope')
  Ollama.pause_next=True
  revoked_job=operator.request('ai/analyses/generate','POST',{'eventIds':[first]})
  check(revoked_job[0]==202 and Ollama.entered.wait(5),'Operator analysis reaches inference before scope change')
  check(admin.request('admin/users/'+operator_id,'PUT',{'siteId':site_b})[0]==200 and operator.request('browse/events')[0]==401,'Scope changes revoke existing sessions')
  Ollama.release.set()
  for _ in range(100):
   revoked_state=admin.request('ai/jobs/'+revoked_job[1]['id'])[1]
   if revoked_state['state'] in ['completed','failed']:break
   time.sleep(.1)
  check(revoked_state['state']=='failed' and sql("SELECT count(*) FROM ai_analysis WHERE job_id='"+revoked_job[1]['id']+"'")=='0','Scope change during inference prevents saving an analysis')
  # Simulate a new connection so this additional sign-in has its own login rate-limit bucket.
  relogin=operator.request('auth/login','POST',{'username':'qa_operator','password':password},False,extra_headers={'X-Forwarded-For':'127.0.0.2'})
  check(relogin[0]==200 and operator.request('ai/jobs/'+ai_request[1]['id'])[0]==404,'Site change hides old AI job even after a new login')
  print('ALL PASS:',COUNT,'integration checks')
 except Exception:
  if pathlib.Path(temp+'/api.log').exists():print('API log tail:',pathlib.Path(temp+'/api.log').read_text()[-5000:])
  raise
 finally:
  if api:api.terminate();api.wait(timeout=15)
  if server:server.shutdown()
  subprocess.run(PG_ADMIN+['dropdb','--if-exists','--force',DB],capture_output=True)
