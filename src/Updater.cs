using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace RouterWatch
{
    /// Gets new versions from the app's own GitHub releases. A release holds update.json (version, notes, sha256) and Router-Watch.zip.
    class Updater
    {
        public static readonly string[] Files = { "RouterWatch.exe", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll", "README.txt", "WebView2-LICENSE.txt" };
        static string Source
        {
            get
            {
#if TEST
                return Environment.GetEnvironmentVariable("ROUTERWATCH_TEST_UPDATES") ?? "http://127.0.0.1:1/";
#else
                return "https://github.com/aduseii/RouterWatch/releases/latest/download/";
#endif
            }
        }
        static string Here { get { return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); } }
        static string Waiting { get { return Path.Combine(Here, "update"); } }

        public string Version = "", Notes = "";
        public bool Ready { get { return Version.Length > 0; } }

        static WebClient Web() { var w = new WebClient { Encoding = System.Text.Encoding.UTF8 }; w.Headers["User-Agent"] = "RouterWatch/" + Program.Version; return w; }

        /// Downloads a newer version if there is one. Returns null when all is well, or what went wrong.
        public string Check()
        {
            try
            {
                string text;
                using (var w = Web())
                    try { text = w.DownloadString(Source + "update.json"); }
                    catch (WebException ex)
                    {
                        var r = ex.Response as HttpWebResponse;
                        return r != null && r.StatusCode == HttpStatusCode.NotFound ? "No updates have been published yet." : "Couldn't reach GitHub. Check your internet, then try again.";
                    }
                var info = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text);
                Version latest;
                if (!System.Version.TryParse(Convert.ToString(info["version"]), out latest)) return "The update information is damaged. Try again later.";
                if (latest <= new Version(Program.Version)) { this.Version = ""; return null; }
                if (this.Version == latest.ToString()) return null;

                byte[] zip; using (var w = Web()) zip = w.DownloadData(Source + "Router-Watch.zip");
                string hash; using (var h = SHA256.Create()) hash = PhoneServer.Hex(h.ComputeHash(zip));
                if (!string.Equals(hash, Convert.ToString(info["sha256"]), StringComparison.OrdinalIgnoreCase)) return "The update didn't download properly. Try again.";

                if (Directory.Exists(Waiting)) Directory.Delete(Waiting, true);
                Directory.CreateDirectory(Waiting);
                using (var z = new ZipArchive(new MemoryStream(zip)))
                    foreach (var e in z.Entries.Where(x => Files.Contains(x.Name)))      // known file names only, so nothing can land elsewhere
                        using (var from = e.Open()) using (var to = File.Create(Path.Combine(Waiting, e.Name))) from.CopyTo(to);
                if (!Files.Where(f => !f.EndsWith(".txt")).All(f => File.Exists(Path.Combine(Waiting, f)))) return "The update is incomplete. Try again later.";
                object n; Notes = info.TryGetValue("notes", out n) ? Convert.ToString(n) : ""; this.Version = latest.ToString();
                return null;
            }
            catch (Exception ex) { Store.Log("Update: " + ex); return "The update didn't work. Try again later."; }
        }

        /// Swaps the files in and starts the new version. Windows lets a running program be renamed, so the old files step aside first.
        public bool Apply(bool hidden)
        {
            var moved = new List<string>();
            try
            {
                foreach (string f in Files.Where(x => File.Exists(Path.Combine(Waiting, x))))
                {
                    string now = Path.Combine(Here, f), old = now + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    if (File.Exists(now)) File.Move(now, old);
                    moved.Add(f);
                    File.Copy(Path.Combine(Waiting, f), now);
                }
                Program.StartAgain("--updated" + (hidden ? " --tray" : ""));
                return true;
            }
            catch (Exception ex)
            {
                Store.Log("Update swap: " + ex);
                foreach (string f in moved)
                    try { string now = Path.Combine(Here, f), old = now + ".old"; if (File.Exists(old)) { if (File.Exists(now)) File.Delete(now); File.Move(old, now); } }
                    catch (Exception back) { Store.Log("Update undo: " + back.Message); }
                return false;
            }
        }

        public static void CleanUp()
        {
            try { foreach (string f in Files) File.Delete(Path.Combine(Here, f + ".old")); if (Directory.Exists(Waiting)) Directory.Delete(Waiting, true); }
            catch (Exception) { }   // still in use; the next start tries again
        }
    }
}
