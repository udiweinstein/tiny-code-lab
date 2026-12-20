using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace TinyCodeLab
{
    /// <summary>One ready-made code entry: a free name, the button label, the code text and whether it shows in the bar.
    /// "¦" in the text marks where the caret ends up.</summary>
    public class SnippetRecord
    {
        public string Id = Guid.NewGuid().ToString();
        public string Name = "";
        public string Label = "";
        public string Text = "";
        /// <summary>Optional short word: typing it in the code and pressing Tab inserts this entry.</summary>
        public string Command;
        public bool Enabled = true;
        /// <summary>Set for the four original entries (they keep their smart behaviour until the text is edited).</summary>
        public string Builtin;
    }

    public class AppSettings
    {
        public string LastCode;
        public string Language = "csharp";
        public int FontSize = 12;
        public bool ShowOutput = true;
        public bool ShowMemory;
        public bool ShowTrace;
        public bool ShowSnippetBar = true;
        public bool CompletionEnabled = true;
        public int WinX = -1, WinY = -1, WinW = 1200, WinH = 800;
        public bool Maximized;
        public List<SnippetRecord> Snippets;
        public long LastUpdateCheck;

        static string PathFile
        {
            get
            {
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TinyCodeLab");
                return System.IO.Path.Combine(dir, "settings.json");
            }
        }

        static AppSettings shared;
        /// <summary>One settings object for all windows.</summary>
        public static AppSettings Shared { get { return shared ?? (shared = Load()); } }

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(PathFile))
                {
                    var s = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<AppSettings>(File.ReadAllText(PathFile));
                    if (s != null) return s;
                }
            }
            catch { }
            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathFile));
                File.WriteAllText(PathFile, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(this));
            }
            catch { }
        }
    }

    static class SnippetStore
    {
        public static List<SnippetRecord> Defaults()
        {
            return new List<SnippetRecord> {
                new SnippetRecord { Name = "הדפס + קלט", Label = "הדפס + קלט", Builtin = "printread",
                    Text = "Console.WriteLine(\"message\");\nint num = int.Parse(Console.ReadLine());¦" },
                new SnippetRecord { Name = "לולאת for", Label = "for", Builtin = "for", Command = "for", Enabled = false,
                    Text = "for (int i = 0; i < ¦; i++)\n{\n    \n}" },
                new SnippetRecord { Name = "מערך שלמים", Label = "מערך", Builtin = "array",
                    Text = "int[] arr = { 5, -3, 12, 0, 47, -18, 7, 12, 100, -1 };¦" },
                new SnippetRecord { Name = "פעולה להדפסת מערך", Label = "הדפסת מערך", Builtin = "printarray",
                    Text = "static void PrintArray(int[] arr)\n{\n    for (int i = 0; i < arr.Length; i++)\n    {\n        Console.Write(arr[i] + \" \");\n    }\n    Console.WriteLine();\n}¦" },
                new SnippetRecord { Name = "קטע חדש", Label = "חדש", Command = "if", Enabled = false,
                    Text = "if()\n{\n\n}" },
            };
        }
    }
}
