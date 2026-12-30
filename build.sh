#!/bin/sh
# Builds dist/ from the VERSION file. "build.sh test" makes a copy that the tests can point at pretend addresses.
set -e; cd "$(dirname "$0")"; V=$(tr -d '\r\n ' < VERSION); D=dist/RouterWatch; T=; [ "$1" = test ] && T=-d:TEST && D=dist/test
rm -rf $D; mkdir -p $D
echo "namespace RouterWatch { static class BuildInfo { public const string Version = \"$V\"; } } " > dist/Version.cs
sed -i "1i using System.Reflection; [assembly: AssemblyVersion(\"$V.0\")] [assembly: AssemblyFileVersion(\"$V.0\")]" dist/Version.cs
mcs -sdk:4.5 -target:winexe -optimize+ -platform:x64 -nowarn:414 $T -out:$D/RouterWatch.exe -win32icon:src/app.ico -resource:src/app.ico,app.ico -resource:src/ui.html,ui.html -resource:src/icon.png,icon.png \
 -r:System.Windows.Forms.dll,System.Drawing.dll,System.Web.Extensions.dll,System.Security.dll,System.IO.Compression.dll,lib/Microsoft.Web.WebView2.Core.dll,lib/Microsoft.Web.WebView2.WinForms.dll src/*.cs dist/Version.cs
cp lib/* README.txt $D/
[ -n "$T" ] && exit 0
# release files
python3 iphone/build.py dist/Router-Watch.js; rm -rf dist/z dist/Router-Watch.zip; mkdir dist/z; cp -r $D "dist/z/Router Watch"; (cd dist/z && zip -qr ../Router-Watch.zip "Router Watch"); rm -rf dist/z
python3 - "$V" <<'P'
import hashlib,json,re,sys
v=sys.argv[1]; m=re.search(r'^## '+re.escape(v)+r'\s*\n(.*?)(?=^## |\Z)',open('CHANGES.md',encoding='utf-8').read(),re.S|re.M); assert m,'CHANGES.md needs a section for '+v
json.dump({'version':v,'notes':' '.join(m[1].split()),'sha256':hashlib.sha256(open('dist/Router-Watch.zip','rb').read()).hexdigest()},open('dist/update.json','w'))
P
