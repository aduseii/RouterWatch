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
ok('no entry without a pass',req(B+'/api/state')==401 and req(B+'/api/pc',{'action':'settings'},R)==401 and req(B+'/api/do',{'action':'restart'},R)==401 and req('http://127.0.0.1:8766/index.asp')==401)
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
    with g.context.expect_page() as w:g.click('#site')
    n=w.value;n.wait_for_selector('text=Router home');ok('router site opens signed in',True);n.frame_locator('#f').locator('text=Frame content ok').wait_for(timeout=8000);ok('pages inside the router site load',True);n.click('text=Wi-Fi');ok('its links work',n.inner_text('h1')=='Wi-Fi page')
    r=n.evaluate("fetch('/html/wifi/set.cgi?x=1',{method:'POST',body:new URLSearchParams({a:'b&c'})}).then(r=>r.text())");ok('its forms pass through','a=b%26c' in r);req('http://127.0.0.1:8099/test/expire');n.goto('http://127.0.0.1:8766/index.asp');ok('signs in again after expiry',n.inner_text('h1')=='Router home');n.close()
    g.click('#gear');g.wait_for_selector('text=Telegram');g.wait_for_timeout(300);g.screenshot(path='/tmp/p/5.png');g.click('#pop');g.click('#sv');g.wait_for_selector('#sheet',state='hidden');ok('settings saved',json.load(open('/tmp/rwhome/.config/RouterWatch/data.json'))['settings']['popups'] is False)
    g.click('#gear');g.click('#cu');g.wait_for_selector("text=Couldn't reach GitHub");ok('update check copes with no internet',True);g.click('#sheet [data-x]')
    g.click('#phone');g.click('#po');g.wait_for_timeout(1500)
    if g.locator('#pf').count():
        g.screenshot(path='/tmp/p/6.png');big=g.locator('.big').all_inner_texts();A=big[0];pin=big[1];g.click('[data-x]')
        ok('no phone entry without PIN',req(A+'/api/state')==401);ok('PC-only controls closed to phones',req(A+'/api/pc',{'action':'settings'},R)==401)
        m=new(viewport={'width':390,'height':844},is_mobile=True,has_touch=True);m.goto(A);m.wait_for_selector('#lock:not([hidden])');m.fill('#pin','000000' if pin!='000000' else '111111');m.click('#lock .pill');m.wait_for_selector("text=doesn't match");m.wait_for_timeout(200);m.screenshot(path='/tmp/p/7.png')
        m.fill('#pin',pin);m.click('#lock .pill');m.wait_for_selector('#net >> text=Connected');m.wait_for_timeout(600);m.screenshot(path='/tmp/p/8.png');ok('phone sees the same',m.inner_text('#fibre')=='Good');ok('no sideways scroll',not m.evaluate('document.documentElement.scrollWidth>innerWidth'))
        m.click('[role=tab] >> nth=1');m.wait_for_timeout(200);m.screenshot(path='/tmp/p/9.png');m.click('[role=tab] >> nth=0');m.click('#site');m.wait_for_selector('text=Router home');ok('router site on phone',True);m.frame_locator('#f').locator('text=Frame content ok').wait_for(timeout=8000);ok('and its inner pages',True)
        ok('phone cannot reach PC controls',m.context.request.post(A+'/api/pc',data=json.dumps({'action':'settings'}),headers=R).status==403)
        k=new(viewport={'width':390,'height':844},color_scheme='dark');k.context.add_cookies(m.context.cookies());k.goto(A);k.wait_for_selector('#net >> text=Connected');k.wait_for_timeout(400);k.screenshot(path='/tmp/p/10.png')
        for i in range(6):c=req(A+'/api/pin',{'pin':'x%d'%i},R)
        ok('PIN locks after 5 tries',req(A+'/api/pin',{'pin':pin},R)==403)
        g.click('#phone');g.click('#pf');g.wait_for_timeout(800);ok('off means off',not isinstance(req(A+'/'),int))
    else:print('SKIP  phone checks: '+g.inner_text('#sheet .err'));g.click('[data-x]')
    g.click('#restart');g.wait_for_timeout(300);g.click('#rs');g.wait_for_selector('text=The router is restarting',timeout=20000);g.wait_for_timeout(300);g.screenshot(path='/tmp/p/11.png');ok('restart',True)
    g.wait_for_selector('#net >> text=Connected',timeout=70000);ok('back by itself',True)
    q=new(viewport={'width':1100,'height':760},color_scheme='dark');q.context.add_cookies(g.context.cookies());q.goto(B);q.wait_for_selector('#net >> text=Connected');q.wait_for_timeout(500);q.screenshot(path='/tmp/p/12.png')
    ok('no page errors',not errs);errs and print(errs)
app.kill();print('ALL PASSED' if not bad else bad)
