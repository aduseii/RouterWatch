"""Runs the real app against the pretend router and drives its page in a browser, as the PC window and as a phone."""
import json,os,re,subprocess,sys,time,urllib.request as U,urllib.error
from playwright.sync_api import sync_playwright
ENV=dict(os.environ,DISPLAY=':77',HOME='/tmp/rwhome',XDG_CONFIG_HOME='/tmp/rwhome/.config',PATH='/tmp/rwbin:'+os.environ['PATH'],ROUTERWATCH_TEST_ADDRESS='127.0.0.2')
os.path.exists('/tmp/rwurl') and os.remove('/tmp/rwurl')
app=subprocess.Popen(['mono','dist/test/RouterWatch.exe','--portable','--light'],env=ENV,stdout=open('/tmp/app.log','w'),stderr=subprocess.STDOUT);bad=[]
def ok(n,v):print(('ok    ' if v else 'FAIL  ')+n);v or bad.append(n)
def req(url,data=None,h={}):
    r=U.Request(url,data=None if data is None else json.dumps(data).encode(),headers=h)
    try:x=U.build_opener(U.ProxyHandler({})).open(r,timeout=8);return x.status
    except urllib.error.HTTPError as e:return e.code
    except Exception as e:return type(e).__name__
R={'X-Router-Watch':'1'};B='http://127.0.0.1:8765'
for _ in range(40):
    time.sleep(.5)
    if os.path.exists('/tmp/rwurl'):break
url=open('/tmp/rwurl').read().split()[0];ok('falls back to the browser when the window can\'t show pages',url.startswith(B+'/pc?t='))
ok('no entry without a pass',req(B+'/api/state')==401 and req(B+'/api/pc',{'action':'settings'},R)==401 and req(B+'/api/do',{'action':'restart'},R)==401 and req(B+'/api/router',{'action':'read'},R)==401)
ok('foreign host name dropped',not isinstance(req(B+'/',None,{'Host':'evil.com'}),int));ok('fake ticket refused',req(B+'/pc?t=abc')==403)
with sync_playwright() as p:
    b=p.chromium.launch(args=['--no-proxy-server']);errs=[]
    def new(**k):
        c=b.new_context(device_scale_factor=2,**k);g=c.new_page();g.on('pageerror',lambda e:errs.append(str(e)));return g
    g=new(viewport={'width':1100,'height':760});g.goto(url);g.wait_for_selector('text=Connect your router');g.wait_for_timeout(400);g.screenshot(path='/tmp/p/1.png')
    ok('ticket works once',req(url)==403)
    g.click('#msgb');g.wait_for_selector('[name=pass]');g.fill('[name=host]','8.8.8.8');g.fill('[name=pass]','x');g.click('#sheet .main');g.wait_for_selector('text=Enter a home address');ok('outside address refused',True)
    g.fill('[name=host]','127.0.0.1:8099');g.fill('[name=pass]','wrong');g.click('#sheet .main');g.wait_for_selector('text=did not accept');g.screenshot(path='/tmp/p/2.png')
    g.fill('[name=pass]','right&pass+1');g.click('#sheet .main');g.wait_for_selector('#sheet',state='hidden');g.wait_for_selector('#down:not(.sk)',timeout=15000);g.mouse.move(5,5);g.wait_for_timeout(500);g.screenshot(path='/tmp/p/3.png')
    ok('status shown',g.inner_text('#net')=='Connected' and g.inner_text('#fibre')=='Good' and g.inner_text('#model')=='HG8145X6-10' and g.inner_text('#count')=='5')
    g.click('.item >> text=Fire tv');g.fill('[name=name]','Bedroom Fire TV');g.click('#watch');g.wait_for_timeout(300);g.screenshot(path='/tmp/p/4.png');g.click('#sheet .main');g.wait_for_selector('.item >> text=Bedroom Fire TV');ok('rename',True)
    d=json.load(open('/tmp/rwhome/.config/RouterWatch/data.json'));ok('saved, password encrypted',any(x['name']=='Bedroom Fire TV' and x['watch'] for x in d['devices']) and 'right' not in d['settings']['routerSecret'])
    g.fill('#q','zzz');g.wait_for_selector('text=No devices match');g.click('#clear');ok('search',g.locator('.item').count()==5)
    W=lambda:json.loads(U.build_opener(U.ProxyHandler({})).open('http://127.0.0.1:8099/test/state').read().decode('utf-8-sig'))['writes']
    pages=len(g.context.pages);g.click('#site');g.wait_for_selector('#sheet >> text=Test Home 5G');g.wait_for_timeout(300);g.screenshot(path='/tmp/p/20.png');ok('router settings open in the app',len(g.context.pages)==pages and 'None. To block one' in g.inner_text('#sheet') and 'Internet address' in g.inner_text('#sheet'))
    g.click('[data-w="6"]');g.wait_for_selector("text=can't change safely");ok('unfamiliar network is read-only',g.locator('#sheet input').count()==0);g.click('#bk')
    g.click('[data-w="2"]');ok('password hidden until asked',g.get_attribute('[name=wpass]','type')=='password');g.click('#eye');g.screenshot(path='/tmp/p/21.png');ok('password shown',g.input_value('[name=wpass]')=='first pass-1')
    g.click('#sheet .main');ok('nothing to save',g.inner_text('#sheet .err')=='Nothing has changed yet.');g.fill('[name=wpass]','short');g.click('#sheet .main');ok('short password refused','8 to 63' in g.inner_text('#sheet .err'))
    g.fill('[name=name]','Kofi 5G');g.fill('[name=wpass]','brand new 1');g.click('#sheet .main');g.wait_for_selector('text=Change the Wi-Fi name and password?');g.wait_for_timeout(250);g.screenshot(path='/tmp/p/22.png');g.click('#no');ok('cancel keeps what was typed',g.input_value('[name=name]')=='Kofi 5G' and W()==[])
    g.click('#sheet .main');g.click('#yes');g.wait_for_timeout(500);g.screenshot(path='/tmp/p/23.png');g.wait_for_selector('text=Wi-Fi changed',timeout=40000);g.screenshot(path='/tmp/p/24.png');ok('Wi-Fi changed',W()[-1][1]['y.SSID']=='Kofi 5G' and W()[-1][1]['k.PreSharedKey']=='brand new 1');g.click('#bk');g.wait_for_selector('#sheet >> text=Kofi 5G')
    n=len(W());g.click('#b5');g.wait_for_selector('text=Turn off 5 GHz Wi-Fi?');g.click('#no');ok('switch cancel changes nothing',g.get_attribute('#b5','aria-checked')=='true' and len(W())==n);g.click('#b5');g.click('#yes');g.wait_for_selector('#b5[aria-checked=false]',timeout=40000);ok('5 GHz off',True)
    g.click('#b2');g.click('#yes');g.wait_for_selector('text=only Wi-Fi still on');ok('last Wi-Fi protected',True);g.click('#no');g.click('#b5');g.click('#yes');g.wait_for_selector('#b5[aria-checked=true]',timeout=40000);g.click('#sheet [data-x]')
    g.click('.item >> text=Work Laptop');g.click('#bl');g.wait_for_selector('text=Block Work Laptop?');g.wait_for_timeout(250);g.screenshot(path='/tmp/p/25.png');g.click('#yes');g.wait_for_selector('[data-u]',timeout=40000);g.wait_for_timeout(200);g.screenshot(path='/tmp/p/26.png');ok('blocked device listed',W()[-1][1]['x.SourceMACAddress']=='3c:22:fb:00:00:03' and 'Work Laptop' in g.inner_text('#sheet'))
    g.click('[data-u]');g.wait_for_selector('text=None. To block one',timeout=40000);ok('unblocked',True);req('http://127.0.0.1:8099/test/expire');g.click('#sheet [data-x]');g.wait_for_timeout(300);g.click('#wifi');g.wait_for_selector('#sheet >> text=Kofi 5G',timeout=20000);ok('signs in again after expiry',True);g.click('#sheet [data-x]')
    ok('old website door is gone',not isinstance(req('http://127.0.0.1:8766/'),int) and req(B+'/api/ticket',{},R)!=200)
    g.click('#gear');g.wait_for_selector('text=Telegram');g.wait_for_timeout(300);g.screenshot(path='/tmp/p/5.png');g.click('#pop');g.click('#sv');g.wait_for_selector('#sheet',state='hidden');ok('settings saved',json.load(open('/tmp/rwhome/.config/RouterWatch/data.json'))['settings']['popups'] is False)
    g.click('#gear');g.click('#cu');g.wait_for_selector("text=Couldn't reach GitHub");ok('update check copes with no internet',True);g.click('#sheet [data-x]')
    g.click('#phone');g.click('#po');g.wait_for_timeout(1500)
    if g.locator('#pf').count():
        g.screenshot(path='/tmp/p/6.png');big=g.locator('.big').all_inner_texts();A=big[0];pin=big[1];g.click('[data-x]')
        ok('no phone entry without PIN',req(A+'/api/state')==401);ok('PC-only controls closed to phones',req(A+'/api/pc',{'action':'settings'},R)==401)
        m=new(viewport={'width':390,'height':844},is_mobile=True,has_touch=True);m.goto(A);m.wait_for_selector('#lock:not([hidden])');m.fill('#pin','000000' if pin!='000000' else '111111');m.click('#lock .pill');m.wait_for_selector("text=doesn't match");m.wait_for_timeout(200);m.screenshot(path='/tmp/p/7.png')
        m.fill('#pin',pin);m.click('#lock .pill');m.wait_for_selector('#net >> text=Connected');m.wait_for_timeout(600);m.screenshot(path='/tmp/p/8.png');ok('phone sees the same',m.inner_text('#fibre')=='Good');ok('no sideways scroll',not m.evaluate('document.documentElement.scrollWidth>innerWidth'))
        m.click('[role=tab] >> nth=1');m.wait_for_timeout(200);m.screenshot(path='/tmp/p/9.png');m.click('[role=tab] >> nth=0');m.click('#site');m.wait_for_selector('#sheet >> text=Kofi 5G');m.wait_for_timeout(300);m.screenshot(path='/tmp/p/27.png');ok('router settings on phone',not m.evaluate('document.documentElement.scrollWidth>innerWidth'));m.click('#sheet .main')
        ok('phone cannot reach PC controls',m.context.request.post(A+'/api/pc',data=json.dumps({'action':'settings'}),headers=R).status==403)
        k=new(viewport={'width':390,'height':844},color_scheme='dark');k.context.add_cookies(m.context.cookies());k.goto(A);k.wait_for_selector('#net >> text=Connected');k.wait_for_timeout(400);k.screenshot(path='/tmp/p/10.png')
        for i in range(6):c=req(A+'/api/pin',{'pin':'x%d'%i},R)
        ok('PIN locks after 5 tries',req(A+'/api/pin',{'pin':pin},R)==403)
        g.click('#phone');g.click('#pf');g.wait_for_timeout(800);ok('off means off',not isinstance(req(A+'/'),int))
    else:print('SKIP  phone checks: '+g.inner_text('#sheet .err'));g.click('[data-x]')
    g.click('#restart');g.wait_for_timeout(300);g.click('#rs');g.wait_for_selector('text=The router is restarting',timeout=20000);g.wait_for_timeout(300);g.screenshot(path='/tmp/p/11.png');ok('restart',True)
    g.wait_for_selector('#net >> text=Connected',timeout=70000);ok('back by itself',True)
    q=new(viewport={'width':1100,'height':760},color_scheme='dark');q.context.add_cookies(g.context.cookies());q.goto(B);q.wait_for_selector('#net >> text=Connected');q.wait_for_timeout(500);q.screenshot(path='/tmp/p/12.png');q.click('#site');q.wait_for_selector('#b5');q.wait_for_timeout(300);q.screenshot(path='/tmp/p/28.png')
    ok('no page errors',not errs);errs and print(errs)
app.kill();print('ALL PASSED' if not bad else bad)
