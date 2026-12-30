import os
"""Pretend HG8145X6-10 (GNMTNNCE) for testing. Logs every request; flags anything outside the read-only list."""
import base64, json, random, re, sys, threading, time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
PORT = int(sys.argv[1]); LOG = sys.argv[2]
S = dict(sid=None, conn_token={}, tok=None, down=0, t0=time.time(), logins=0, bad=0)
WRITES = re.compile(r'(set|add|del|complex|setajax)\.cgi')
def esc(s): return ''.join(c if c.isalnum() else '\\x%02x' % b for c in s for b in c.encode())
def rec(n, *a): return 'new %s(%s)' % (n, ','.join('"%s"' % esc(x) for x in a))
DEV = [("192.168.100.7","02:00:5e:00:00:02","SSID1","Online","","Ama phone"),("192.168.100.12","3c:22:fb:00:00:03","SSID5","Online","Work-Laptop",""),
 ("192.168.100.23","a4:83:e7:00:00:04","SSID5","Offline","iPad","--"),("192.168.100.30","00:1a:79:00:00:05","LAN2","Online","","Living room TV"),
 ("192.168.100.31","b8:27:eb:00:00:06","LAN1","Online","fire-tv","--"),("192.168.100.40","da:a1:19:00:00:07","SSID1","Online","Galaxy-S24","")]
WL = [dict(n=1,ssid='Test Home',psk='first pass-1',radio='1',beacon='WPAand11i'),dict(n=2,ssid='Test Home 5G',psk='first pass-1',radio='2',beacon='11i'),dict(n=6,ssid='Newer Net',psk='abcdefgh',radio='2',beacon='WPA3')]
RADIO = {'1':'1','2':'1'}; BL = []
S.update(writes=[], filter='0', mode='0')
class H(BaseHTTPRequestHandler):
    protocol_version = 'HTTP/1.1'
    def log_message(self, *a): pass
    def out(self, body, code=200, cookie=None, ctype=None):
        b = ('\ufeff' + body).encode(); self.send_response(code); self.send_header('Content-Length', len(b))
        self.send_header('Content-Type', ctype or 'text/html; charset=UTF-8')      # as the real HG8145X6-10 does
        if cookie: self.send_header('Set-Cookie', cookie)
        self.end_headers(); self.wfile.write(b)
    def go(self, m):
        body = self.rfile.read(int(self.headers.get('Content-Length') or 0)).decode()
        path = self.path.split('?')[0]
        with open(LOG, 'a') as f: f.write(json.dumps([m, self.path, 'WRITE' if WRITES.search(path) else '']) + '\n')
        import urllib.parse as u; q = dict(u.parse_qsl(body, keep_blank_values=True)); ck = self.headers.get('Cookie') or ''
        if S['down'] > time.time(): self.close_connection = True; self.connection.close(); return
        if path == '/asp/GetRandCount.asp':
            t = '%064x' % random.getrandbits(256); S['conn_token'][self.client_address] = t; return self.out(t)
        if path == '/login.cgi':
            ok = q.get('x.X_HW_Token') == S['conn_token'].get(self.client_address) and q.get('UserName') == 'root' and base64.b64decode(q.get('PassWord','')) == b'right&pass+1'
            if not ok: S['bad'] += 1; return self.out('<html><form action="login.cgi"><input id="txt_Username"></form></html>')
            S['logins'] += 1; S['sid'] = '%032x' % random.getrandbits(128)
            return self.out("<html><script>var pageName = 'index.asp'; top.location.replace(pageName);</script></html>", cookie=os.environ.get('OLD','CookieHttp')+'=sid=%s:Language:english:id=1;path=/;HttpOnly' % S['sid'])
        if path == '/': return self.out("<html><script>var ProductName = '%s';</script><form action='login.cgi'><input id='txt_Username'></form></html>" % S.get('model','HG8145X6\\x2d10'))
        if path == '/test/model': S['model'] = self.path.split('?')[1]; return self.out('ok')
        if path == '/test/expire': S['sid'] = None; return self.out('ok')
        if path == '/test/state': return self.out(json.dumps({k: S[k] for k in ('logins','bad','sid','writes')}))
        if not S['sid'] or os.environ.get('OLD','CookieHttp') + '=sid=' + S['sid'] not in ck: return self.out('<html><title>403 Forbidden</title></html>', 403)
        if path == '/index.asp': return self.out("<html><title>HG8145X6-10</title><script>var ProductName = 'HG8145X6\\x2d10';</script><h1>Router home</h1><a href='/html/wifi.asp'>Wi-Fi</a><iframe id='f'></iframe><script src='/resource/menu.js'></script></html>")
        if path == '/resource/menu.js': return self.out("document.getElementById('f').src='http://"+self.headers.get('Host')+"/html/frame.asp?'+(document.cookie.indexOf('Language')>0?'ok':'nocookie');", ctype='text/html')
        if path == '/html/frame.asp': return self.out('<html><p>Frame content '+self.path.split('?')[1]+'</p></html>')
        if path == '/html/amp/wlanbasic/WlanBasic.asp':
            only = {'2G':'1','5G':'2'}.get(self.path.partition('?')[2]); S['form'] = '%032x' % random.getrandbits(128); D = 'InternetGatewayDevice.LANDevice.1.WLANConfiguration.'; L = [w for w in WL if not only or w['radio'] == only]
            a = ','.join(rec('stWlan', D+str(w['n']), 'ath', '1', w['ssid'], '1', '64', '1', w['beacon'], 'None', 'None', '1', '104-bit', 'TKIPEncryption', 'PSKAuthentication', 'AESEncryption', 'PSKAuthentication', 'TKIPandAESEncryption', 'PSKAuthentication', '3600', '192.168.0.100', '1812', 'K', '1', 'InternetGatewayDevice.LANDevice.1.WiFi.Radio.'+w['radio'], 'SMS4', 'WAPIPSK', '', '3810', '2', '0', '0') for w in L)
            b = ','.join(rec('stPreSharedKey', D+str(w['n'])+'.PreSharedKey.1', w['psk'], '') for w in L); c = ','.join(rec('stWpsPin', D+str(w['n'])+'.WPS', 'PushButton', '12345670', 'AP', '1') for w in L)
            d = ','.join(rec('stWlanWifi', D+str(w['n']), 'ath', '1', w['ssid'], '11ax', '0', '100', 'GH', '1', '1') for w in L)
            return self.out("<html><script>var wifiPasswordMask='0';var kppUsedFlag='0';function stWlan(domain,name,enable,ssid,wlHide,DeviceNum,wmmEnable,BeaconType,BasicEncryptionModes,BasicAuthenticationMode,KeyIndex,EncryptionLevel,WPAEncryptionModes,WPAAuthenticationMode,IEEE11iEncryptionModes,IEEE11iAuthenticationMode,X_HW_WPAand11iEncryptionModes,X_HW_WPAand11iAuthenticationMode,WPARekey,RadiusServer,RadiusPort,RadiusKey,X_HW_ServiceEnable,LowerLayers,X_HW_WAPIEncryptionModes,X_HW_WAPIAuthenticationMode,X_HW_WAPIServer,X_HW_WAPIPort,X_HW_WPSConfigurated,UAPSDEnable,IsolationEnable){}\nfunction stPreSharedKey(domain, psk, kpp){}\nfunction stWpsPin(domain, X_HW_ConfigMethod, DevicePassword, X_HW_PinGenerator, Enable){}\nvar WlanWifiArr = new Array(%s,null);var WlanArr = new Array(%s,null);var wpaPskKey = new Array(%s,null);var wpsPinNum = new Array(%s,null);</script><input type=\"hidden\" name=\"onttoken\" id=\"hwonttoken\" value=\"%s\"></html>" % (d, a, b, c, S['form']))
        if path == '/html/amp/wlanbasic/set.cgi':
            t = q.pop('x.X_HW_Token', ''); S['writes'].append([self.path, q])
            if t != S.get('form'): return self.out('bad form code', 403)
            S['form'] = None
            if os.environ.get('STUBBORN'): return self.out('<html>ok</html>')
            if 'SetWifiCoverEnable' in self.path: RADIO[q['x.RadioInst']] = q['x.Enable']
            else:
                w = [w for w in WL if str(w['n']) == q['w.SsidInst']][0]; w['ssid'] = q['y.SSID']; w['psk'] = q['k.PreSharedKey']
                self.close_connection = True; self.connection.close(); return          # a real one can drop the line here
            return self.out('<html>ok</html>')
        if path == '/html/bbsp/wlanmacfilter/wlanmacfilter.asp': return self.out("<html><script>function stMacFilter(domain,SourceMACAddress,SSIDName,DeviceName,Enable){}\nvar enableFilter = '%s';var Mode = '%s';var MacFilterSrc = new Array(%s);</script></html>" % (S['filter'], S['mode'], ','.join([rec('stMacFilter', *b) for b in BL]+['null'])))
        if path == '/html/bbsp/macfilter/macfilter.asp': return self.out("<html><script>var MacFilter = new Array(null);</script></html>")
        if path.startswith('/html/bbsp/wlanmacfilter/'):
            if q.get('x.X_HW_Token') != S['tok']: return self.out('bad token', 403)
            S['tok'] = None; q.pop('x.X_HW_Token'); S['writes'].append([self.path, q])
            if path.endswith('add.cgi'): BL.append(['InternetGatewayDevice.X_HW_Security.WLANMacFilter.%d' % (len(BL)+1), q['x.SourceMACAddress'], q['x.SSIDName'], q['x.DeviceName'], '1'])
            elif path.endswith('del.cgi'): BL[:] = [b for b in BL if b[0] not in q]
            else: S['filter'] = q['x.MacFilterRight']; S['mode'] = q['x.MacFilterPolicy']
            return self.out('<html>ok</html>')
        if path.endswith('GetRandToken.asp') and os.environ.get('NOTOKEN'): return self.out('Forbidden',403)
        if path.endswith('GetRandToken.asp'): S['tok'] = '%064x' % random.getrandbits(256); return self.out(S['tok'])
        if 'x.X_HW_Token' in q and q['x.X_HW_Token'] != S['tok']: return self.out('bad token', 403)
        if path == '/logout.cgi': S['sid'] = None; return self.out('<html>bye</html>')
        I = 'InternetGatewayDevice.'
        if path.endswith('GetLanUserDevInfo.asp'):
            r = [rec('USERDevice', I+'LANDevice.1.X_HW_UserDev.%d' % i, ip, mac, port, 'DHCP', 'android-dhcp-14' if mac.startswith(('02','da')) else 'MSFT 5.0' if mac.startswith('3c') else '', st, 'WIFI', '1:5', host, '1','1','0', alias,'0','1','0','0') for i,(ip,mac,port,st,host,alias) in enumerate(DEV,1)]
            return self.out('function USERDevice(Domain,IpAddr,MacAddr,Port,IpType,DevType,DevStatus,PortType,Time,HostName,IPv4Enabled,IPv6Enabled,DeviceType,UserDevAlias,UserSpecifiedDeviceType,LeaseTimeRemaining,TrafficSendRate,TrafficRecvRate) { this.Domain = Domain; }\nvar UserDevList = new Array(%s,null);' % ','.join(r))
        if path.endswith('GetLanUserDhcpInfo.asp'): return self.out('<html>404</html>', 404)
        if path.endswith('getwanlist.asp'):
            a = [I+'WANDevice.1.WANConnectionDevice.1.WANPPPConnection.1','0','0','AlwaysOn','02:00:5E:00:00:01','Connected','ERROR_NONE','','ACS_HSI','1','','','Connected','IP_Routed','10.0.0.2','10.0.0.3','1','0','1.1.1.1','u','***','AlwaysOn','4294967295','10','4294967295','0','0','TR069_INTERNET','','0','180','1','1','1','0','Specified','0','1492','bras','DetectBidirectionally','283901','0','','0']
            return self.out('function() { var PPPWanList = new Array(%s,null); }' % rec('WanPPP', *a))
        if path.endswith('getSmartDiagnoseResult.asp'): return self.out("function() { var opticInfo = '\\x2d15\\x2e93'; var ontPonMode = 'gpon'; var gponStatus = 'O5'; }")
        if path.endswith('opticinfo.asp'):
            import math; t = time.time() - S['t0']; rx = int(218688461836 + 3.2e6*t + 1.6e6*6*(1-math.cos(t/6))); tx = int(8014968164 + 2.4e5*t)
            return self.out('<html><script>function stStats(domain,ErrorsSent,ErrorsReceived,DiscardPacketsReceived,BytesSent,BytesReceived,PacketsSent,PacketsReceived) {}\nvar Stats = new Array(%s,null);</script></html>' % rec('stStats', I+'WANDevice.1.X_GponInterafceConfig.Stats','0','0','0',str(tx),str(rx),'1','1'))
        if path.endswith('wlan_list.asp'):
            w = [rec('stWlanInfo', I+'LANDevice.1.WLANConfiguration.%d'%n, 'ath', s, '1','1', b) for n,s,b in ((1,'Test Home','2.4GHz'),(5,'Test Home 5G','5GHz'))]
            return self.out("function stWlanInfo(domain,name,ssid,X_HW_ServiceEnable,enable,X_HW_RFBand,bindenable) {}\nvar WlanInfo = new Array(%s,null)\nfunction newWlan(tid) { return new stWlanInfo('domain','SSID'+tid,'','0','1','','0'); }\nfunction stRadio(domain,OperatingFrequencyBand,Enable) {}\nvar Radio = new Array(%s,%s,null);" % (','.join(w), rec('stRadio', I+'LANDevice.1.WiFi.Radio.1','2.4GHz',RADIO['1']), rec('stRadio', I+'LANDevice.1.WiFi.Radio.2','5GHz',RADIO['2'])))
        if path == '/CustomApp/set.cgi' and 'ResetBoard' in self.path: S['down'] = time.time() + 20; S['sid'] = None; self.connection.close(); return
        return self.out('<html>404 Not Found</html>', 404)
    def do_GET(self): self.go('GET')
    def do_POST(self): self.go('POST')
ThreadingHTTPServer(('127.0.0.1', PORT), H).serve_forever()
