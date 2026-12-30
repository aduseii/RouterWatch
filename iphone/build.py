"""Makes Router-Watch.js: iphone/app.js + src/ui.html, with iphone/api.js as the page's data source."""
import json,re,sys
v=open('VERSION').read().strip(); ui=open('src/ui.html',encoding='utf-8').read()
page=ui[:ui.index('/*api*/')]+open('iphone/api.js',encoding='utf-8').read()+ui[ui.index('/*/api*/')+8:]
page=re.sub(r'<!--links-->.*?<!--/links-->','',page).rstrip()
assert page.count('\nload();\n</script>')==1
page=page.replace('\nload();\n</script>',"\nwindow.say=t=>{clearTimeout(timer);$('msg').hidden=false;$('live').hidden=true;$('msgh').hidden=$('msgb').hidden=true;$('msgt').textContent=t};window.__app=true;\n</script>")
out=open('iphone/app.js',encoding='utf-8').read().replace('@@VERSION@@',v).replace('@@PAGE@@',json.dumps(page).replace('</','<\\/'))
open(sys.argv[1],'w',encoding='utf-8').write(out)
