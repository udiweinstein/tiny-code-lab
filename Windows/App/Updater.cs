using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace TinyCodeLab
{
    /// <summary>Checks GitHub for a newer release. Only the public releases page is contacted; nothing about the user is sent.</summary>
    static class Updater
    {
        const string Repo = "udiweinstein/tiny-code-lab";

        public static string CurrentVersion
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
        }

        public static bool IsNewer(string a, string b)
        {
            Func<string, int[]> parts = s =>
            {
                var l = new List<int>();
                foreach (var p in s.Trim(' ', 'v', 'V').Split('.')) { int n; l.Add(int.TryParse(p, out n) ? n : 0); }
                return l.ToArray();
            };
            var x = parts(a); var y = parts(b);
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                int p = i < x.Length ? x[i] : 0, q = i < y.Length ? y[i] : 0;
                if (p != q) return p > q;
            }
            return false;
        }

        /// <summary>manual = the user asked: always report the result. Otherwise only speak up when there is a new version.</summary>
        public static void Check(Form owner, AppSettings settings, bool manual)
        {
            if (!manual)
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (now - settings.LastUpdateCheck < 24 * 3600) return;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string tag = null, page = null;
                try
                {
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
                    var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repo + "/releases?per_page=30");
                    req.UserAgent = "TinyCodeLab";
                    req.Accept = "application/vnd.github+json";
                    req.Timeout = 10000;
                    using (var resp = req.GetResponse())
                    using (var rd = new StreamReader(resp.GetResponseStream()))
                    {
                        // the Mac and Windows apps share one repository; Windows releases are tagged "windows-vX.Y.Z"
                        var arr = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(rd.ReadToEnd()) as System.Collections.IEnumerable;
                        if (arr != null)
                            foreach (var o in arr)
                            {
                                var d = o as Dictionary<string, object>;
                                if (d == null) continue;
                                object t, draft, url;
                                if (!d.TryGetValue("tag_name", out t) || !(t is string) || !((string)t).StartsWith("windows-v")) continue;
                                if (d.TryGetValue("draft", out draft) && draft is bool && (bool)draft) continue;
                                tag = ((string)t).Substring("windows-".Length);
                                if (d.TryGetValue("html_url", out url)) page = url as string;
                                break;
                            }
                    }
                }
                catch { }
                if (owner.IsDisposed) return;
                owner.BeginInvoke((Action)(() =>
                {
                    if (tag != null) { settings.LastUpdateCheck = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); settings.Save(); }
                    if (tag == null)
                    {
                        if (manual) MessageBox.Show(owner, "בדוק את החיבור לאינטרנט ונסה שוב.", "לא ניתן לבדוק עדכונים");
                        return;
                    }
                    if (IsNewer(tag, CurrentVersion))
                    {
                        var r = MessageBox.Show(owner, "הגרסה שלך: " + CurrentVersion + ".\nלפתוח את דף ההורדה?", "יש גרסה חדשה: " + tag, MessageBoxButtons.YesNo);
                        if (r == DialogResult.Yes) Process.Start(page ?? "https://github.com/" + Repo + "/releases");
                    }
                    else if (manual) MessageBox.Show(owner, "Tiny Code Lab " + CurrentVersion + " היא הגרסה האחרונה.", "הגרסה שלך מעודכנת");
                }));
            });
        }
    }
}
