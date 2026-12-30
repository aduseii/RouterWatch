let live=null,devices=[],names={},tick=0,last=null,down=-1,up=-1,zeros=0,restartUntil=0,model='',ready=false,oops=0;const mb=v=>v<0?'':v.toFixed(v>=100?0:1);
// READ-ONLY BY DESIGN: ask() refuses every address not listed here. The list holds sign-in, sign-out,
// status pages and the restart command, and nothing that can change a router setting.
const P={token:'/asp/GetRandCount.asp',login:'/login.cgi',logout:'/logout.cgi?RequestFile=html/logout.html',page:'/html/ssmp/common/GetRandToken.asp',
 dev:'/html/bbsp/common/GetLanUserDevInfo.asp',dhcp:'/html/bbsp/common/GetLanUserDhcpInfo.asp',wan:'/html/bbsp/common/getwanlist.asp',ppp:'/html/bbsp/common/get_wan_list_pppwanstat.asp',ipw:'/html/bbsp/common/get_wan_list_ipwanstat.asp',
 optic:'/html/amp/opticinfo/opticinfo.asp',diag:'/html/amp/common/getSmartDiagnoseResult.asp',wifi:'/html/amp/common/wlan_list.asp',home:'/',
 restart:'/CustomApp/set.cgi?x=InternetGatewayDevice.X_HW_DEBUG.SMP.DM.ResetBoard&RequestFile=../CustomApp/mainpage.asp'};
async function ask(key,form,method){
  if(!P[key])throw new Error('Blocked');const c=new AbortController(),t=setTimeout(()=>c.abort(),8000);
  try{const r=await fetch(P[key],{method:method||'POST',signal:c.signal,cache:'no-store',credentials:'same-origin',headers:Object.assign({'X-Requested-With':'XMLHttpRequest'},form?{'Content-Type':'application/x-www-form-urlencoded; charset=UTF-8'}:{}),
    body:form?Object.entries(form).map(([k,v])=>encodeURIComponent(k)+'='+encodeURIComponent(v)).join('&'):undefined});
    return{ok:r.ok,status:r.status,text:(await r.text()).replace(/^\ufeff/,'').trim()}}finally{clearTimeout(t)}}
const isLogin=t=>/login\.cgi|login\.html|txt_username|loginform/i.test(t);
const un=s=>{try{return decodeURIComponent(s.replace(/%/g,'%25').replace(/\\x([0-9a-f]{2})/gi,'%$1')).replace(/\\(.)/g,'$1')}catch(e){return s.replace(/\\x([0-9a-f]{2})/gi,(m,h)=>String.fromCharCode(parseInt(h,16))).replace(/\\(.)/g,'$1')}};
const jsvar=(n,t)=>{const m=t.match(new RegExp('var\\s+'+n+'\\s*=\\s*([\'"])((?:\\\\.|(?!\\1).)*)\\1'));return m?un(m[2]):''};
function records(name,t,names){const d=t.match(new RegExp('function\\s+'+name+'\\s*\\(([^)]*)\\)')),ps=d?d[1].split(',').map(s=>s.trim()):names,out=[];
  const re=new RegExp('new '+name+'\\(((?:"(?:\\\\.|[^"\\\\])*"|\'(?:\\\\.|[^\'\\\\])*\'|[^()"\'])*)\\)','g');let m;
  while(m=re.exec(t)){const a=[...m[1].matchAll(/"((?:\\.|[^"\\])*)"|'((?:\\.|[^'\\])*)'|([^,\s"']+)/g)].map(x=>x[3]!==undefined?x[3]:un(x[1]!==undefined?x[1]:x[2])),o={};ps.forEach((p,i)=>o[p]=i<a.length?a[i]:'');out.push(o)}return out}
const mac=s=>{const h=(s||'').replace(/[^0-9a-f]/gi,'').toUpperCase();return h.length===12?h.match(/../g).join('-'):''};
const clean=s=>{s=(s||'').trim();return s==='--'||s==='0'?'':s};

// Signs in once per opening. A rejected password is reported, never sent again: the router locks itself after a few.
async function signIn(user,pass){
  document.cookie='Cookie=body:Language:english:id=-1;path=/';
  const t=await ask('token');if(!t.ok||!t.text||t.text.includes('<'))return t.status===404?'unsupported':'busy';
  const r=await ask('login',{UserName:user,PassWord:btoa(unescape(encodeURIComponent(pass))),Language:'english','x.X_HW_Token':t.text});
  return !isLogin(r.text)&&r.text.includes('index.asp')?'ok':'rejected'}
async function boot(user,pass,knownModel,saved){
  names=saved||{};
  try{
    const home=await ask('home',null,'GET');model=jsvar('ProductName',home.text);
    // The password only goes to the router it was saved for, not to whatever has this address on another Wi-Fi.
    if(!model)return{result:'notrouter'};if(knownModel&&model!==knownModel)return{result:'other',model};
    const already=await ask('dev');let r='ok';if(!already.ok||isLogin(already.text))r=await signIn(user,pass);
    if(r==='ok'){ready=true;load()}
    return{result:r,model}}
  catch(e){return{result:'unreachable'}}}
async function token(){const t=await ask('page');if(!t.ok||!t.text||t.text.includes('<'))throw new Error('session');return t.text}
// Some firmware refuses that code on a perfectly good session: then only the page that wanted it is skipped.
async function read(key,method,withToken){let code=null;if(withToken)try{code=await token()}catch(e){const d=await ask('dev');if(!d.ok||isLogin(d.text))throw e;return null}
  const r=await ask(key,withToken?{'x.X_HW_Token':code}:null,method);return r.ok&&!isLogin(r.text)?r.text:null}

function parseWan(t){const ppp='domain,a,b,c,m,Status,e,f,Name,g,h,i,ConnectionStatus,Mode,IPAddress,Gateway,n1,n2,dnsstr,u,p,d1,d2,VlanId,v1,v2,l1,ServiceList,x1,x2,x3,x4,x5,x6,x7,x8,x9,y1,y2,y3,Uptime'.split(','),
  ip='domain,a,b,c,m,Status,e,f,Name,g,h,i,ConnectionStatus,Mode,IPMode,IPAddress,SubnetMask,Gateway,n1,n2,dnsstr,VlanId,v1,v2,v3,v4,ServiceList,x1,x2,x3,x4,x5,x6,x7,x8,x9,y1,y2,y3,y4,y5,y6,y7,Uptime'.split(',');
  const all=records('WanPPP',t,ppp).concat(records('WanIP',t,ip)),s=r=>(/INTERNET/i.test(r.ServiceList)?4:0)+((r.ConnectionStatus||r.Status)==='Connected'?2:0);
  return all.sort((a,b)=>s(b)-s(a))[0]||null}
const MAKERS=[['Apple',/iphone|ipad|macbook|imac|apple|airpods|homepod/i],['Samsung',/samsung|galaxy|\bsm-[a-z]\d{3}/i],['Tecno',/tecno|\bcamon\b|\bspark[ -]?(go|\d)|\bpova\b/i],['Infinix',/infinix/i],['itel',/\bitel\b/i],['Xiaomi',/xiaomi|redmi|\bpoco\b|\bmi[ -]?(\d|note|max|mix|box|tv)/i],['Huawei',/huawei|\bmatepad|\bnova[ -]?\d/i],['Honor',/\bhonor\b/i],['Google',/\bpixel\b|chromecast|google/i],['OnePlus',/one ?plus/i],['Oppo',/\boppo\b|\bcph\d{4}/i],['Realme',/realme|\brmx\d{4}/i],['Vivo',/\bvivo\b/i],['Nokia',/nokia/i],['Motorola',/motorola|\bmoto\b/i],['Sony',/\bsony\b|xperia|bravia|playstation/i],['Amazon',/amazon|fire ?tv|\baft[a-z]{1,6}\d*\b|\bkindle\b|\becho\b/i],['LG',/\blg\b|webos/i],['Hisense',/hisense/i],['TCL',/\btcl\b/i]];
const maker=n=>(MAKERS.find(m=>m[1].test(n.replace(/_/g,' '))||m[1].test(n.replace(/[-_]/g,' ')))||[''])[0],runs=t=>{const m=/android-dhcp-(\d+)/i.exec(t||'');return m?'Android '+m[1]:/android/i.test(t||'')?'Android':/^MSFT/i.test(t||'')?'Windows':''};
const noName=n=>/^(localhost|unknown|null|android|host|--|\*)$|^(android|amazon|host|dhcp|ip)[-_][0-9a-f.-]{6,}$/i.test(n||''),pretty=n=>{n=n.includes(' ')?n:n.replace(/[-_]/g,' ').trim();return n===n.toLowerCase()?n.charAt(0).toUpperCase()+n.slice(1):n};
function parseDevices(t,dh,bands){const ps='Domain,IpAddr,MacAddr,Port,IpType,DevType,DevStatus,PortType,Time,HostName,IPv4Enabled,IPv6Enabled,DeviceType,UserDevAlias'.split(','),by={};
  for(const r of records('USERDevice',t,ps).concat(records('USERDeviceNew',t,ps))){const m=mac(r.MacAddr);if(!m)continue;const d=by[m]=by[m]||{mac:m,ip:'',router:'',port:'',online:false,time:'',brand:'',system:''};
    if(/^online$/i.test(r.DevStatus))d.online=true;d.ip=d.ip||r.IpAddr;d.system=d.system||runs(r.DevType);if(!d.router)d.router=[clean(r.UserDevAlias),clean(r.HostName)].find(n=>n&&!noName(n))||'';d.brand=d.brand||maker([r.UserDevAlias,r.HostName].join(' '));
    if(!d.port){const p=/^(SSID|LAN|ETH)\s*(\d+)/i.exec(r.Port||'');d.port=!p?'':p[1].toUpperCase()==='SSID'?'Wi-Fi'+(bands[p[2]]?' '+bands[p[2]]:''):'Cable, port '+p[2]}}
  if(dh)for(const r of records('DHCPInfo',dh,['domain','name','ip','mac'])){const d=by[mac(r.mac)];if(d&&!d.router&&!noName(clean(r.name))){d.router=clean(r.name);d.brand=d.brand||maker(d.router)}}
  return Object.values(by).map(d=>Object.assign(d,{hidden:'26AE'.includes(d.mac[1]),name:names[d.mac]||(d.router?pretty(d.router):d.brand?d.brand+' device':d.system==='Windows'?'Windows PC':d.system&&'26AE'.includes(d.mac[1])?'Android phone':'26AE'.includes(d.mac[1])?'Phone or tablet':'Unnamed device'),brand:d.brand,known:true,watch:false,seen:'Not connected'})).sort((a,b)=>b.online-a.online||a.name.localeCompare(b.name))}
async function full(){
  const wifi=await read('wifi','GET'),bands={},w={v:'Unknown',d:'Not reported by the router',t:''};
  if(wifi){const on=new Set(),ss=[];let seen=false;for(const r of records('stRadio',wifi,['domain','OperatingFrequencyBand','Enable'])){if(!/Radio\.\d/.test(r.domain))continue;seen=true;if(r.Enable==='1')on.add(r.OperatingFrequencyBand[0]==='5'?'5':'2.4')}
    for(const r of records('stWlanInfo',wifi,['domain','name','ssid','X_HW_ServiceEnable','enable','X_HW_RFBand'])){const n=(/\.(\d+)$/.exec(r.domain)||[])[1];if(!n)continue;if(r.X_HW_RFBand)bands[n]=r.X_HW_RFBand[0]==='5'?'5 GHz':'2.4 GHz';if(r.enable==='1'&&r.X_HW_ServiceEnable!=='0'&&r.ssid&&!ss.includes(r.ssid))ss.push(r.ssid)}
    if(seen){w.v=on.size?[...on].sort().join(' and ')+' GHz':'Off';w.t=on.size?'':'warn';w.d=ss.join(', ')}}
  const dev=await read('dev'),dh=dev&&await read('dhcp');if(!dev&&!wifi)throw new Error('session');
  const wt=await read('wan','POST',true),wan=wt&&parseWan(wt),dt=await read('diag','POST',true),rx=dt?parseFloat(jsvar('opticInfo',dt)):NaN;
  const up=wan?+wan.Uptime:0,span=s=>s>=172800?Math.floor(s/86400)+' days':s>=7200?Math.floor(s/3600)+' hours':Math.max(1,Math.floor(s/60))+' min';
  live={net:!wan?'Status unknown':(wan.ConnectionStatus||wan.Status)==='Connected'?'Connected':'No internet',netBad:!!wan&&(wan.ConnectionStatus||wan.Status)!=='Connected',netInfo:up>0?'For '+span(up):'',
    fibre:isNaN(rx)?'':rx>-8?'Too strong':rx>=-24?'Good':rx>=-27?'Weak':'Bad',fibreInfo:isNaN(rx)?'':rx.toFixed(1)+' dBm',fibreTone:isNaN(rx)||(rx<=-8&&rx>=-24)?'':rx<-27?'bad':'warn',wifi:w.v==='Off'||w.v==='Unknown'?w.v:w.v+' on',wifiNames:w.d};
  if(dev)devices=parseDevices(dev,dh,bands)}
async function speed(){let c=null;const o=await read('optic','GET');
  if(o){const r=records('stStats',o,['domain','a','b','c','BytesSent','BytesReceived']),x=r.find(q=>/gpon/i.test(q.domain))||r[0];if(x)c=[+x.BytesReceived,+x.BytesSent]}
  for(const k of ['ppp','ipw']){if(c)break;const t=await read(k,'GET'),x=t&&records('WaninfoStats',t,['domain','BytesSent','BytesReceived'])[0];if(x)c=[+x.BytesReceived,+x.BytesSent]}
  if(!c||c.some(isNaN))return;const now=performance.now();
  if(last&&c[0]>=last.c[0]&&c[1]>=last.c[1]){const s=(now-last.t)/1000,still=c[0]===last.c[0]&&c[1]===last.c[1];zeros=still?zeros+1:0;if(still&&zeros<2&&down>=0)return;down=(c[0]-last.c[0])*8/s/1e6;up=(c[1]-last.c[1])*8/s/1e6}
  last={c,t:now}}


const RESTART='The router is restarting. This usually takes 2 to 4 minutes, and this page comes back by itself.';
const api={simple:true,lost:'Can\u2019t reach the router. Check that this phone is on your home Wi-Fi. Trying again by itself.',
  async state(){let message=null;
    if(Date.now()<api.quiet)message=RESTART;else if(ready)try{if(tick++%4===0||!live)await full();await speed();oops=0;restartUntil=0}catch(e){tick=0;last=null;
      if(e.message==='session')window.__again=true;else if(Date.now()<restartUntil)message=RESTART;else if(++oops>1)message=api.lost}
    return{pc:false,connected:true,model,message,live:live&&{...live,down:mb(down),up:mb(up)},devices,scanned:!!live}},
  quiet:0,
  async act(action,m,name){
    if(action==='rename'){names[m]=name;window.__names=JSON.stringify(names);const d=devices.find(x=>x.mac===m);if(d)d.name=name;return}
    if(action!=='restart')return;let t;try{t=await token()}catch(e){throw new Error('The restart didn\u2019t go through. Nothing was changed. Try again.')}
    restartUntil=Date.now()+360000;api.quiet=Date.now()+25000;live=null;tick=0;down=up=-1;
    ask('restart',{'x.X_HW_Token':t}).then(r=>{if(!r.ok){restartUntil=api.quiet=0;$('acterr').textContent='The router refused to restart from here. Nothing was changed.'}},()=>{})},   // the router drops the line as it goes down
  async site(){clearTimeout(timer);location.href='/index.asp'}};

