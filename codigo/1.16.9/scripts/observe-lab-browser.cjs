#!/usr/bin/env node
// Real Chromium rendering observer. Never injects application events or API responses.
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require(process.env.AEGISSOC_PLAYWRIGHT_MODULE || 'playwright');
const args = process.argv.slice(2);
const root = args[0];
const duration = Number(args[1] || 1200);
if (!root || !Number.isInteger(duration) || duration < 10 || duration > 3600) throw Error('Usage: observe-lab-browser.cjs PRIVATE_OUTPUT_DIR DURATION_SECONDS');
fs.mkdirSync(root, {recursive:true,mode:0o700});
const credentials = JSON.parse(fs.readFileSync(path.join(root,'observer-credentials.json')));
const output = fs.openSync(path.join(root,'rendered-rows.jsonl'),'wx',0o600);
function emit(row){fs.writeSync(output,JSON.stringify({...row,observer_received_utc:new Date().toISOString()})+'\n');}
const browsers=[];let closing=false;let timer;
async function close(){if(closing)return;closing=true;clearTimeout(timer);await Promise.all(browsers.map(b=>b.close()));emit({kind:'finished'});fs.closeSync(output);}
process.on('SIGTERM',()=>close());process.on('SIGINT',()=>close());
(async()=>{
 emit({kind:'manifest',base_url:'https://192.168.254.5',chrome_executable:process.env.AEGISSOC_CHROME || '/usr/bin/google-chrome',headless:true,timezone:'America/Santiago',viewport:{width:1680,height:1800},method:'Visible UUID-bearing DOM rows, viewport intersection, document visible, two requestAnimationFrame callbacks after mutation; browser-clock timestamp. No synthetic events, response mocking, forced refresh or hidden-tab visibility override.',limitations:['Headless Chromium rendering is measured, not human perception or a physical monitor.','A visible incident row does not by itself prove all linked evidence was rendered in its detail modal.','TLS verification bypass is limited to the existing private-IP lab certificate.']});
 for(const resource of ['events','incidents']){
  const browser=await chromium.launch({executablePath:process.env.AEGISSOC_CHROME || '/usr/bin/google-chrome',headless:true});browsers.push(browser);
  const context=await browser.newContext({ignoreHTTPSErrors:true,timezoneId:'America/Santiago',viewport:{width:1680,height:1800},reducedMotion:'reduce'});
  const page=await context.newPage();
  page.on('pageerror',e=>emit({kind:'browser_error',resource,error:e.message}));
  page.on('requestfailed',r=>emit({kind:'request_failed',resource,url:new URL(r.url()).pathname,error:r.failure()?.errorText}));
  page.on('response',async r=>{if(new URL(r.url()).pathname===`/api/v1/browse/${resource}`){try{const body=await r.json();emit({kind:'api_response',resource,status:r.status(),rows:body.items || body.rows || body});}catch{emit({kind:'api_response_error',resource,status:r.status()})}}});
  await page.exposeBinding('recordRendered',(_,rows)=>emit({kind:'rendered',resource,...rows}));
  await page.addInitScript(()=>{
   let queued=false;const seen=new Map();
   const scan=()=>{queued=false;const rows=[];
    for(const el of document.querySelectorAll('tbody tr[data-record-id]')){
     const r=el.getBoundingClientRect();const visible=document.visibilityState==='visible' && r.width>0 && r.height>0 && r.top>=0 && r.bottom<=innerHeight && getComputedStyle(el).visibility!=='hidden';
     if(!visible)continue;
     const id=el.getAttribute('data-record-id');const cells=[...el.querySelectorAll('td')].map(x=>x.innerText.trim());const fingerprint=JSON.stringify(cells);
     if(seen.get(id)===fingerprint)continue;seen.set(id,fingerprint);rows.push({id,cells,rect:{top:r.top,bottom:r.bottom}});
    }
    if(rows.length)window.recordRendered({browser_epoch_ms:performance.timeOrigin+performance.now(),browser_utc:new Date().toISOString(),visibility:document.visibilityState,rows});
   };
   new MutationObserver(()=>{if(!queued){queued=true;requestAnimationFrame(()=>requestAnimationFrame(scan));}}).observe(document,{childList:true,subtree:true,characterData:true,attributes:true,attributeFilter:['data-record-id']});
  });
  await page.goto('https://192.168.254.5/login');
  await page.locator('[name=username]').fill(credentials.username);await page.locator('[name=password]').fill(credentials.password);
  await page.getByRole('button',{name:'Entrar a AegisSOC'}).click();await page.waitForURL('**/dashboard');
  await page.goto(`https://192.168.254.5/${resource}?asset=CentOS10_BASE${resource==='incidents'?'&status=active':''}`);
  await page.locator('tbody tr[data-record-id]').first().waitFor();
  if(await page.evaluate(()=>document.visibilityState)!=='visible')throw Error('Browser document is not visible');
  await page.screenshot({path:path.join(root,`${resource}-initial.png`)});
  let screenshots=0,lastShot=0;
  page.on('response',async r=>{if(new URL(r.url()).pathname===`/api/v1/browse/${resource}` && Date.now()-lastShot>10000 && screenshots<100){lastShot=Date.now();try{await page.screenshot({path:path.join(root,`${resource}-${String(++screenshots).padStart(3,'0')}.png`)});}catch{}}});
  emit({kind:'page_ready',resource,url:page.url(),browser_version:browser.version()});
 }
 console.log('BROWSER_READY: events and incidents; UUID-based rendering capture active.');
 timer=setTimeout(()=>close(),duration*1000);
})().catch(async e=>{emit({kind:'fatal',error:e.message});console.error(e.message);await close();process.exitCode=1;});
