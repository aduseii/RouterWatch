"""An installed 'old' copy must find, check, swap in and start a newer one, refuse a damaged one, and keep its data."""
import hashlib,http.server,json,os,shutil,subprocess,threading,time,urllib.request as U,zipfile
R=os.getcwd();T='/tmp/upd';shutil.rmtree(T,ignore_errors=True);os.makedirs(T+'/serve');V=open('VERSION').read().strip();N=V.rsplit('.',1)[0]+'.'+str(int(V.rsplit('.',1)[1])+1)
shutil.copytree('dist/test',T+'/old')
open('VERSION','w').write(N+'\n')
try:subprocess.run(['sh','build.sh','test'],check=True,capture_output=True)
finally:open('VERSION','w').write(V+'\n')
z=T+'/serve/Router-Watch.zip'
with zipfile.ZipFile(z,'w',zipfile.ZIP_DEFLATED) as f:
    for n in os.listdir('dist/test'):f.write('dist/test/'+n,'Router Watch/'+n)
    f.writestr('../../evil.exe','no');f.writestr('Router Watch/extra.exe','no')
subprocess.run(['sh','build.sh','test'],check=True,capture_output=True)
good=hashlib.sha256(open(z,'rb').read()).hexdigest();info=lambda h:open(T+'/serve/update.json','w').write(json.dumps({'version':N,'notes':'A test note.','sha256':h}));info('0'*64)
class H(http.server.SimpleHTTPRequestHandler):
    def __init__(s,*a):super().__init__(*a,directory=T+'/serve')
    def log_message(s,*a):pass
threading.Thread(target=http.server.ThreadingHTTPServer(('127.0.0.1',8111),H).serve_forever,daemon=True).start()
home='/tmp/rwupd';shutil.rmtree(home,ignore_errors=True);os.makedirs(home+'/.config/RouterWatch');json.dump({'settings':{'chatId':'555'},'baselineDone':True,'devices':[{'mac':'10-22-33-44-55-66','name':'Old laptop','known':True}]},open(home+'/.config/RouterWatch/data.json','w'))
E=dict(os.environ,DISPLAY=':77',HOME=home,XDG_CONFIG_HOME=home+'/.config',ROUTERWATCH_TEST_UPDATES='http://127.0.0.1:8111/');u='/tmp/rwurl';os.path.exists(u) and os.remove(u)
bad=[]
def ok(n,v):print(('ok    ' if v else 'FAIL  ')+n);v or bad.append(n)
subprocess.Popen(['mono',T+'/old/RouterWatch.exe','--portable','--light'],env=E,stdout=open('/tmp/upd.log','w'),stderr=subprocess.STDOUT)
def enter(k):
    for _ in range(60):
        time.sleep(.5)
        L=open(u).read().split() if os.path.exists(u) else []
        if len(L)>k:break
    o=U.build_opener(U.ProxyHandler({}),U.HTTPCookieProcessor());o.open(L[k]);return o
def pc(o,**a):return json.load(o.open(U.Request('http://127.0.0.1:8765/api/pc',json.dumps(a).encode(),{'X-Router-Watch':'1'})))
def st(o):return json.load(o.open('http://127.0.0.1:8765/api/state'))
o=enter(0);ok('starts as '+V,pc(o,action='settings')['version']==V)
r=pc(o,action='checkupdate');ok('damaged download refused','error' in r and st(o)['update'] is None)
info(good);r=pc(o,action='checkupdate');ok('finds '+N,r.get('version')==N);s=st(o);ok('offered with its note',s['update']=={'version':N,'notes':'A test note.'})
ok('only its own files unpacked',sorted(os.listdir(T+'/old/update'))==sorted(f for f in os.listdir('dist/test')) and not os.path.exists('/tmp/evil.exe') and not os.path.exists(T+'/evil.exe'))
ok('update accepted',pc(o,action='update').get('ok'));o=enter(1);ok('now running '+N,pc(o,action='settings')['version']==N);s=st(o);ok('names and settings kept',any(d['name']=='Old laptop' for d in s['devices']) and pc(o,action='settings')['chat']=='555')
time.sleep(1);ok('old files cleaned up or waiting',not os.path.exists(T+'/old/update'));r=pc(o,action='checkupdate');ok('knows it is the newest',r=={'version':''})
subprocess.run(['pkill','-9','-f','upd/old/RouterWatch.exe']);print('ALL PASSED' if not bad else bad)
