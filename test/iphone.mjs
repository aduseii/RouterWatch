// Runs the real script against a pretend Scriptable and a pretend router.
import {createRequire} from 'module';import fs from 'fs';import http from 'http';
const {chromium}=createRequire('/opt/npm-tools/node_modules/')('playwright');
const R='http://127.0.0.1:8099',src=fs.readFileSync('dist/Router-Watch.js','utf8').replace('const homeAddress = h => ','const homeAddress = h => h === "127.0.0.1:8099" || ');
const get=p=>new Promise(r=>http.get(R+p,x=>{let d='';x.on('data',c=>d+=c).on('end',()=>r(d.replace('\ufeff','')))}));
const O=R,b=await chromium.launch({args:['--no-proxy-server']});
const chain={},log=[],sleep=ms=>new Promise(r=>setTimeout(r,ms));let answers=[],page,dismiss,errs=[],opts={viewport:{width:390,height:844},deviceScaleFactor:2,isMobile:true,hasTouch:true};
class Alert{constructor(){this.f=[]}addTextField(p,v){this.f.push(v)}addSecureTextField(p,v){this.f.push(v)}addAction(){}addCancelAction(){}textFieldValue(i){return this.f[i]}
  async presentAlert(){const a=answers.shift();log.push(this.title+' | '+this.message);if(!a)return -1;if(Array.isArray(a))a.forEach((v,i)=>{if(v!=null)this.f[i]=v});return 0}}
class WebView{async loadHTML(h){if(!page){const c=await b.newContext(opts);page=await c.newPage();page.on('pageerror',e=>errs.push(e.message))}
    await page.route(O+'/__app',r=>r.fulfill({contentType:'text/html',body:h}));await page.goto(O+'/__app');await page.unroute(O+'/__app')}
  async evaluateJavaScript(js,cb){return cb?page.evaluate(j=>new Promise(r=>{window.completion=r;eval(j)}),js):page.evaluate(j=>eval(j),js)}
  present(){return new Promise(r=>dismiss=r)}}
const V=fs.readFileSync('VERSION','utf8').trim(),web={},files={'/icloud/Router Watch.js':src},disk=root=>({documentsDirectory:()=>root,writeString:(p,t)=>{files[p]=root+'|'+t}});
class Request{constructor(u){this.k=u.split('/').pop()}async loadJSON(){return JSON.parse(await this.loadString())}async loadString(){if(!(this.k in web))throw new Error('offline');return web[this.k]}}
const env={Request,FileManager:{iCloud:()=>disk('/icloud'),local:()=>disk('/local')},module:{filename:'/icloud/Router Watch.js'},Alert,WebView,Keychain:{contains:k=>k in chain,get:k=>chain[k],set:(k,v)=>{chain[k]=v}},Timer:{schedule:(ms,r,f)=>setTimeout(f,ms)},Script:{complete(){}}};
const run=()=>new (Object.getPrototypeOf(async()=>{}).constructor)(...Object.keys(env),src)(...Object.values(env));
const st=async()=>JSON.parse(await get('/test/state')),ok=(n,v)=>console.log((v?'ok    ':'FAIL  ')+n);
answers=[['127.0.0.1:8099',null,'wrong'],[null,null,'right&pass+1']];let p=run();await sleep(9000);let s=await st();
ok('wrong password sent once, then asked again',s.bad===1&&s.logins===1);ok('login saved',JSON.parse(chain['router-watch']).pass==='right&pass+1');
await page.screenshot({path:'/tmp/ph1.png',fullPage:true});console.log('      '+(await page.innerText('#live')).replace(/\n+/g,' | '));console.log('      '+(await page.textContent('#list')).replace(/\n+/g,' | '));
await page.click('[role=tab] >> nth=1');await page.click('.item >> text=fire-tv');await page.fill('[name=name]','Bedroom Fire TV');await page.click('#sheet .main');await sleep(1500);ok('name kept on phone',chain['router-watch'].includes('Bedroom Fire TV'));
await get('/test/expire');await sleep(34000);ok('signs in again by itself',(await page.innerText('#live')).includes('Connected')&&(await st()).logins===2);ok('name still there',(await page.textContent('#list')).includes('Bedroom Fire TV'));
await page.click('[role=tab] >> nth=0');await page.click('#site');await page.waitForSelector('text=Router home');ok('router site opens signed in',true);dismiss();await p;ok('signed out on close',(await st()).sid===null);
answers=[];p=run();await sleep(6000);ok('second opening asks nothing',log.length===2&&(await page.textContent('#list')).includes('Bedroom Fire TV'));
await page.click('#restart');await page.click('#rs');await sleep(3000);ok('restart message',(await page.innerText('#msg')).trim().startsWith('The router is restarting'));await sleep(42000);ok('back by itself',(await page.innerText('#live')).includes('Connected'));dismiss();await p;
const before=await st();await get('/test/model?OTHER');await get('/test/expire');p=run();await p;s=await st();ok('password not sent to a different router',s.logins===before.logins&&s.bad===before.bad&&log.at(-1).startsWith("This isn't your saved router"));
const mine=files['/icloud/Router Watch.js'];ok('no update published: file untouched',mine===src);await get('/test/model?HG8145X6-10');
const next=src.replace('const VERSION = "'+V+'"','const VERSION = "9.0.0"'),up=async(v,c)=>{web['update.json']=JSON.stringify({version:v});web['Router-Watch.js']=c;p=run();await sleep(5000);dismiss();await p};
await up(V,next);ok('same version ignored',files['/icloud/Router Watch.js']===src);await up('9.0.0',next.slice(0,9000));ok('cut-off download refused',files['/icloud/Router Watch.js']===src);
await up('9.0.0',next);ok('new version saved in place',files['/icloud/Router Watch.js']==='/icloud|'+next);console.log('page errors:',errs);await b.close();process.exit();
