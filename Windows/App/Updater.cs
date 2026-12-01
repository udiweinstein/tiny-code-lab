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
                    var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repo + "/releases/latest");
                    req.UserAgent = "TinyCodeLab";
                    req.Accept = "application/vnd.github+json";
                    req.Timeout = 10000;
                    using (var resp = req.GetResponse())
                    using (var rd = new StreamReader(resp.GetResponseStream()))
                    {
                        var obj = new JavaScriptSerializer().DeserializeObject(rd.ReadToEnd()) as Dictionary<string, object>;
                        if (obj != null)
                        {
                            object o;
                            if (obj.TryGetValue("tag_name", out o)) tag = o as string;
                            if (obj.TryGetValue("html_url", out o)) page = o as string;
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
                        if (r == DialogResult.Yes) Process.Start(page ?? "https://github.com/" + Repo + "/releases/latest");
                    }
                    else if (manual) MessageBox.Show(owner, "Tiny Code Lab " + CurrentVersion + " היא הגרסה האחרונה.", "הגרסה שלך מעודכנת");
                }));
            });
        }
    }
}
