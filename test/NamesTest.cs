using System; using System.Text; using System.Collections.Generic; using RouterWatch;
static class N{ static int bad; static void Is(string w,object g,object x){bool ok=Equals(g,x);if(!ok)bad++;Console.WriteLine((ok?"ok    ":"FAIL  ")+w+": "+g+(ok?"":" (wanted "+x+")"));}
 static void L(List<byte> b,params string[] p){foreach(var s in p){var u=Encoding.UTF8.GetBytes(s);b.Add((byte)u.Length);b.AddRange(u);}b.Add(0);}
 static void RR(List<byte> b,int type,byte[] d,params string[] o){L(b,o);b.AddRange(new byte[]{0,(byte)type,0,1,0,0,0,9,(byte)(d.Length>>8),(byte)d.Length});b.AddRange(d);}
 static byte[] Lb(params string[] p){var b=new List<byte>();L(b,p);return b.ToArray();}
 static List<byte> Head(int n){return new List<byte>{0,0,0x84,0,0,0,0,(byte)n,0,0,0,0};}
 static int Main(){
  var c=new Clue(); var b=Head(1); RR(b,12,Lb("Kofis-iPhone","local"),"7","100","168","192","in-addr","arpa"); Names.ReadMdns(b.ToArray(),b.Count,c,"192.168.100.7"); Is("iPhone name",c.Name,"Kofis-iPhone");
  c=new Clue(); b=Head(2); RR(b,16,Lb("fn=Living room TV","md=BRAVIA 4K"),"x","_googlecast","_tcp","local"); RR(b,12,Lb("abc-123","_googlecast","_tcp","local"),"_googlecast","_tcp","local"); try{Names.ReadMdns(b.ToArray(),b.Count,c,"192.168.100.7");}catch(Exception){} Is("TV name",c.Name,"Living room TV"); Is("TV model",c.Model,"BRAVIA 4K");
  c=new Clue(); b=Head(1); b.AddRange(new byte[]{0xC0,12,0,12}); try{Names.ReadMdns(b.ToArray(),b.Count,c,"1.2.3.4");}catch(Exception){} Is("looping answer ignored",c.Name,"");
  var r=new Random(4); for(int i=0;i<20000;i++){var x=new byte[r.Next(0,200)];r.NextBytes(x);if(x.Length>2)x[2]|=0x80;try{Names.ReadMdns(x,x.Length,new Clue(),"1.2.3.4");}catch(Exception){}} Console.WriteLine("ok    20000 garbled answers survived");
  c=new Clue(); Names.Describe("<friendlyName>[TV] Samsung &amp; Q60</friendlyName><manufacturer>Samsung Electronics</manufacturer><modelName>QE55Q60</modelName>",c); Is("ssdp",c.Name+"|"+c.Model,"[TV] Samsung & Q60|QE55Q60");
  foreach(var t in new[]{"Galaxy-S23-Ultra|Samsung","SM-A546E|Samsung","TECNO-SPARK-10-Pro|Tecno","Infinix-HOT-40i|Infinix","itel-A70|itel","Redmi-Note-12|Xiaomi","iPhone|Apple","Pixel-8|Google","AFTMM|Amazon","ADUSEI|","Emily|","fire-tv|Amazon","Spark-Family|","Mike|","Michael-2|","Mi-9T|Xiaomi","CPH2529|Oppo"}){var p=t.Split('|');Is(p[0],Guess.Maker(p[0]),p[1]);}
  Is("android 14",Guess.System("android-dhcp-14"),"Android 14"); Is("windows",Guess.System("MSFT 5.0"),"Windows"); Is("id is not a name",Guess.Empty("android-3f9a81c2d4"),true); Is("real name",Guess.Empty("Galaxy-A54"),false); Is("model",Guess.Model("iPhone15,3"),"iPhone");
  var d=new Device{Brand="Private address"};Is("silent phone",d.DisplayName+"/"+d.BrandText,"Phone or tablet/Hidden by the phone"); d.System="Android 14";Is("android",d.DisplayName,"Android phone"); d.HostName="Galaxy-S23";Is("named",d.DisplayName+"/"+d.BrandText,"Galaxy S23/Samsung"); d.Name="Mum";Is("own name wins",d.DisplayName,"Mum");
  Console.WriteLine(bad==0?"ALL PASSED":bad+" FAILED"); return bad; } }
