#!/bin/sh
# Builds dist/ from the VERSION file. "build.sh test" makes a copy that the tests can point at pretend addresses.
# It compiles against Microsoft's own .NET Framework 4.7.2 reference files, never Mono's: Mono has extra functions
# that Windows lacks, and using one makes the app crash at start on a real PC (that was the bug in 3.0.0).
set -e; cd "$(dirname "$0")"; V=$(tr -d '\r\n ' < VERSION); D=dist/RouterWatch; T=; [ "$1" = test ] && T=-d:TEST && D=dist/test
N=microsoft.netframework.referenceassemblies.net472; R=.ref/build/.NETFramework/v4.7.2
if [ ! -f $R/mscorlib.dll ]; then
  mkdir -p .ref; curl -fsSL -o .ref/ref.zip https://api.nuget.org/v3-flatcontainer/$N/1.0.3/$N.1.0.3.nupkg
  echo "ffa0a5570a39f911399164d0581ffddef99b5e3dfbaa5f220e5ce22969bcf57c  .ref/ref.zip" | sha256sum -c - >/dev/null; unzip -qo .ref/ref.zip -d .ref
fi
rm -rf $D; mkdir -p $D
echo "namespace RouterWatch { static class BuildInfo { public const string Version = \"$V\"; } } " > dist/Version.cs
sed -i "1i using System.Reflection; [assembly: AssemblyVersion(\"$V.0\")] [assembly: AssemblyFileVersion(\"$V.0\")]" dist/Version.cs
REF=; for a in mscorlib System System.Core System.Drawing System.Windows.Forms System.Web.Extensions System.Security System.IO.Compression Microsoft.CSharp; do REF="$REF -r:$R/$a.dll"; done
mcs -noconfig -nostdlib -target:winexe -optimize+ -platform:x64 -nowarn:414 $T -out:$D/RouterWatch.exe -win32icon:src/app.ico -resource:src/app.ico,app.ico -resource:src/ui.html,ui.html -resource:src/icon.png,icon.png \
 $REF -r:lib/Microsoft.Web.WebView2.Core.dll -r:lib/Microsoft.Web.WebView2.WinForms.dll src/*.cs dist/Version.cs
cp lib/* README.txt $D/
[ -n "$T" ] && exit 0
# release files
python3 iphone/build.py dist/Router-Watch.js; rm -rf dist/z dist/Router-Watch.zip; mkdir dist/z; cp -r $D "dist/z/Router Watch"; (cd dist/z && zip -qr ../Router-Watch.zip "Router Watch"); rm -rf dist/z
python3 - "$V" <<'P'
import hashlib,json,re,sys
v=sys.argv[1]; m=re.search(r'^## '+re.escape(v)+r'\s*\n(.*?)(?=^## |\Z)',open('CHANGES.md',encoding='utf-8').read(),re.S|re.M); assert m,'CHANGES.md needs a section for '+v
json.dump({'version':v,'notes':' '.join(m[1].split()),'sha256':hashlib.sha256(open('dist/Router-Watch.zip','rb').read()).hexdigest()},open('dist/update.json','w'))
P
