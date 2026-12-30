// Variables used by Scriptable.
// These must be at the very top of the file. Do not edit.
// icon-color: blue; icon-glyph: wifi;

// Router Watch for iPhone. Runs on the phone itself: no PC and no server.
// Your router login is kept in the iPhone's Keychain and is only sent to your router, on your home Wi-Fi.
// The app never changes a router setting. Anything saved on the router's own site is your own tap.

const KEY = "router-watch";
const VERSION = "@@VERSION@@";
const UPDATES = "https://github.com/aduseii/RouterWatch/releases/latest/download/";
const PAGE = @@PAGE@@;

function load() { try { return Keychain.contains(KEY) ? JSON.parse(Keychain.get(KEY)) : {}; } catch (e) { return {}; } }
function save(s) { Keychain.set(KEY, JSON.stringify(s)); }
const homeAddress = h => /^(192\.168|10\.\d{1,3}|172\.(1[6-9]|2\d|3[01]))\.\d{1,3}\.\d{1,3}$/.test(h);

async function askLogin(s, note) {
  while (true) {
    const a = new Alert();
    a.title = "Connect your router";
    a.message = note || "Enter the login you use on the router's web page. You only do this once.";
    a.addTextField("Router address", s.host || "192.168.100.1");
    a.addTextField("Username", s.user || "root");
    a.addSecureTextField("Password", "");
    a.addAction("Save and connect");
    a.addCancelAction("Cancel");
    if (await a.presentAlert() === -1) return false;
    const host = a.textFieldValue(0).trim(), user = a.textFieldValue(1).trim(), pass = a.textFieldValue(2);
    if (!homeAddress(host)) { note = "Enter a home address, such as 192.168.100.1."; continue; }
    if (!user || !pass) { note = "Enter both the username and the password."; continue; }
    if (host !== s.host) s.model = "";
    Object.assign(s, { host, user, pass });
    return true;
  }
}

async function tell(title, message, action) {
  const a = new Alert(); a.title = title; a.message = message; a.addAction(action); a.addCancelAction("Close");
  return await a.presentAlert() === 0;
}

const wait = ms => new Promise(r => Timer.schedule(ms, false, r));

// Opens the page as part of the router's own address, then signs in from inside it.
async function open(view, s) {
  await view.loadHTML(PAGE, "http://" + s.host + "/");
  const args = [s.user, s.pass, s.model || "", s.names || {}].map(x => JSON.stringify(x)).join(",");
  return await view.evaluateJavaScript("boot(" + args + ").then(completion)", true);
}

async function main() {
  const s = load();
  if (!s.pass && !(await askLogin(s))) return;
  const view = new WebView();
  while (true) {
    let r;
    try { r = await open(view, s); } catch (e) { r = { result: "unreachable" }; }
    if (r.result === "ok") { s.model = r.model; save(s); break; }
    if (r.result === "rejected") {
      s.pass = ""; save(s);
      if (!(await askLogin(s, "The router didn't accept that login. Check it, and close the router's page if it is open on another device. After a few tries, wait 5 minutes because the router locks itself."))) return;
    } else if (r.result === "other") {
      if (!(await tell("This isn't your saved router", "A different router (" + r.model + ") answers at " + s.host + ", so your password was not sent. Connect to your home Wi-Fi.", "Try again"))) return;
    } else if (r.result === "busy") {
      if (!(await tell("The router is busy", "Wait a minute, then try again.", "Try again"))) return;
    } else if (r.result === "unsupported" || r.result === "notrouter") {
      if (!(await tell("Router not recognised", "What answers at " + s.host + " isn't a Huawei router this app knows. Check the address.", "Change address"))) return;
      if (!(await askLogin(s))) return;
    } else {
      if (!(await tell("Can't reach the router", "Connect this phone to your home Wi-Fi. If iPhone asked about devices on your network, turn on Settings > Privacy & Security > Local Network > Scriptable.", "Try again"))) return;
    }
  }

  let open_ = true, lastSignIn = Date.now();
  const closed = view.present(true).then(() => { open_ = false; });
  while (open_) {
    await wait(1000);
    if (!open_) break;
    try {
      const v = JSON.parse(await view.evaluateJavaScript(
        "JSON.stringify({app:!!window.__app,again:!!window.__again,names:window.__names||'',login:!!document.getElementById('txt_Username')})"));
      if (v.names) { s.names = JSON.parse(v.names); save(s); }
      // The router signs people out after a while. Sign in again, but never more than once in 30 seconds.
      if ((v.login || (v.app && v.again)) && Date.now() - lastSignIn > 30000) {
        lastSignIn = Date.now();
        const r = await open(view, s);
        if (r.result === "rejected") { s.pass = ""; save(s); await view.evaluateJavaScript("say('The router no longer accepts the saved login. Close this page and open Router Watch again to enter it.')"); break; }
      }
    } catch (e) { /* a page is still loading */ }
  }
  await closed;
  // Free the router's sign-in for other devices.
  try { await view.loadHTML(PAGE, "http://" + s.host + "/"); await view.evaluateJavaScript("token().catch(()=>'').then(t=>ask('logout',{'x.X_HW_Token':t})).then(()=>completion(1),()=>completion(0))", true); } catch (e) {}
}

// Runs after the page is closed, so it never slows opening. A new version is saved over this file and used next time.
const newer = (a, b) => { const x = a.split(".").map(Number), y = b.split(".").map(Number); for (let i = 0; i < 3; i++) if (x[i] !== y[i]) return x[i] > y[i]; return false; };
async function update() {
  try {
    const q = new Request(UPDATES + "update.json"); q.timeoutInterval = 10;
    const info = await q.loadJSON();
    if (!info || !/^\d+\.\d+\.\d+$/.test(info.version) || !newer(info.version, VERSION)) return;
    const r = new Request(UPDATES + "Router-Watch.js"); r.timeoutInterval = 20;
    const code = await r.loadString();
    // Only a complete copy of this same app, of exactly that version, may replace it.
    if (!code.startsWith("// Variables used by Scriptable.") || !code.includes('const VERSION = "' + info.version + '"') || !code.trimEnd().endsWith("Script.complete();")) return;
    const path = module.filename;
    let fm = FileManager.local(); try { const c = FileManager.iCloud(); if (path.startsWith(c.documentsDirectory())) fm = c; } catch (e) {}
    fm.writeString(path, code);
  } catch (e) { /* offline or nothing published: try next time */ }
}

await main();
await update();
Script.complete();
