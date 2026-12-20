using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using TinyCodeLab.Interp;

namespace TinyCodeLab
{
    sealed class MainForm : Form, IDebugDelegate
    {
        const string StarterCs = "using System;\n\nclass Program\n{\n    static void Main()\n    {\n        Console.WriteLine(\"Hello, World!\");\n    }\n}\n";
        const string StarterJava = "public class Main {\n    public static void main(String[] args) {\n        System.out.println(\"Hello, World!\");\n    }\n}\n";
        string Starter { get { return language == Language.Java ? StarterJava : StarterCs; } }

        Language language = Language.CSharp;
        List<string> translationWarnings = new List<string>();
        ToolStripButton csBtn, javaBtn, completeBtn;

        readonly AppSettings settings;
        readonly CodeEditor editor = new CodeEditor();
        readonly ConsolePane console = new ConsolePane();
        readonly MemoryPanel memory = new MemoryPanel();
        readonly TracePanel trace = new TracePanel();
        readonly Panel body = new Panel { Dock = DockStyle.Fill };
        readonly ToolStrip bar = new ToolStrip();
        readonly ToolStrip snippetBar = new ToolStrip();
        readonly MenuStrip menu = new MenuStrip();
        ToolStripButton newBtn, runBtn, stepRunBtn, stopBtn, formatBtn, stepBtn, overBtn, autoBtn, contBtn, outBtn, memBtn, traceBtn;
        ToolStripSeparator stepSep;
        List<SnippetRecord> snippets;
        ToolStripMenuItem snippetMenuItem;
        readonly System.Windows.Forms.Timer saveTimer = new System.Windows.Forms.Timer { Interval = 1200 };

        bool showOutput, showMemory, showTrace, showSnippetBar;
        float fontPt;
        string currentPath;
        string savedText;

        // run state
        Interpreter interp;
        bool running, debugging, autoPlaying;
        SemaphoreSlim resumeSem;
        DebugAction pendingAction;
        readonly List<Control> oldSplits = new List<Control>();

        readonly bool primary;
        readonly MainForm cascadeFrom;
        bool edited;
        static SnippetEditorForm sharedSnippetForm;
        static event Action<List<SnippetRecord>> SnippetsChanged;

        /// <summary>primary: the first window (restores the last session). Others start with new code, next to the window they came from.</summary>
        public MainForm(bool primary = true, MainForm from = null)
        {
            this.primary = primary;
            cascadeFrom = from;
            settings = AppSettings.Shared;
            Text = "Tiny Code Lab";
            Font = new Font("Segoe UI", 9f);
            fontPt = settings.FontSize >= 8 && settings.FontSize <= 40 ? settings.FontSize : 12;
            showOutput = settings.ShowOutput; showMemory = settings.ShowMemory; showTrace = settings.ShowTrace;
            showSnippetBar = settings.ShowSnippetBar;
            snippets = settings.Snippets ?? SnippetStore.Defaults();
            editor.Box.CommandLookup = w => snippets.FirstOrDefault(r => !string.IsNullOrEmpty(r.Command) && string.Equals(r.Command, w, StringComparison.OrdinalIgnoreCase));
            editor.Box.OnCommand = r => PerformSnippet(r);
            language = settings.Language == "java" ? Language.Java : Language.CSharp;

            if (primary || from == null)
            {
                ClientSize = new Size(Math.Max(settings.WinW, 800), Math.Max(settings.WinH, 560));
                if (settings.WinX >= 0 && settings.WinY >= 0)
                {
                    var r = new Rectangle(settings.WinX, settings.WinY, 200, 100);
                    if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r))) { StartPosition = FormStartPosition.Manual; Location = new Point(settings.WinX, settings.WinY); }
                }
                if (primary && settings.Maximized) WindowState = FormWindowState.Maximized;
            }
            else
            {
                // same size as the window it came from, a little lower and to the right
                ClientSize = from.WindowState == FormWindowState.Normal ? from.ClientSize : new Size(Math.Max(settings.WinW, 800), Math.Max(settings.WinH, 560));
                var at = new Point(from.Location.X + 30, from.Location.Y + 30);
                var area = Screen.FromControl(from).WorkingArea;
                if (!area.Contains(new Rectangle(at, Size))) at = from.WindowState == FormWindowState.Normal ? from.Location : area.Location;
                StartPosition = FormStartPosition.Manual;
                Location = at;
            }

            BuildMenu();
            BuildToolbar();
            BuildSnippetBar();
            Controls.Add(body);
            Controls.Add(snippetBar);
            Controls.Add(bar);
            Controls.Add(menu);
            MainMenuStrip = menu;
            KeyPreview = true;

            editor.Lang = language;
            editor.CodeText = primary && !string.IsNullOrEmpty(settings.LastCode) ? settings.LastCode : Starter;
            savedText = editor.CodeText;
            editor.UserChanged += (s, e) => { edited = true; saveTimer.Stop(); saveTimer.Start(); UpdateTitle(); };
            saveTimer.Tick += (s, e) => { saveTimer.Stop(); settings.LastCode = editor.CodeText; settings.Save(); };
            ApplyFont();
            console.Host = this;
            console.NeedsVisible = () => { if (!showOutput) { showOutput = true; ApplyLayout(); UpdateToggles(); } };
            ApplyLayout();
            ApplySnippetBar();
            UpdateToggles();
            SetRunning(false);
            ApplyLanguageUI();
            ApplyCompletion();
            Deactivate += (s, e) => editor.Box.Completion.Hide();
            UpdateTitle();

            Shown += (s, e) =>
            {
                editor.Rehighlight();
                editor.Box.Focus();
                if (!primary) return;
                var t = new System.Windows.Forms.Timer { Interval = 3000 };
                t.Tick += (s2, e2) => { t.Stop(); t.Dispose(); Updater.Check(this, settings, false); };
                t.Start();
            };
            SnippetsChanged += OnSnippetsChanged;
            FormClosing += OnClosing;
            FormClosed += (s, e) => SnippetsChanged -= OnSnippetsChanged;
        }

        // ---------- UI construction ----------

        ToolStripButton Btn(string text, EventHandler click, string tip = null)
        {
            var b = new ToolStripButton(text) { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = tip, Margin = new Padding(2, 1, 2, 2), Padding = new Padding(4, 2, 4, 2) };
            b.Click += click;
            return b;
        }

        void BuildToolbar()
        {
            bar.GripStyle = ToolStripGripStyle.Hidden;
            csBtn = Btn("C#", (s, e) => ChangeLanguage(Language.CSharp), "C# (Ctrl+1)");
            javaBtn = Btn("Java", (s, e) => ChangeLanguage(Language.Java), "Java (Ctrl+2)");
            newBtn = Btn("＋ חדש", (s, e) => AppContext.Open(this), "פותח חלון חדש לקוד חדש, בלי לסגור את הקיים (Ctrl+N)");
            runBtn = Btn("▶ הרץ", (s, e) => RunOrContinue(), "הרצת התוכנית (F5)");
            stepRunBtn = Btn("הרץ בשלבים", (s, e) => StartRun(true), "הרצה שורה אחרי שורה (F6)");
            stopBtn = Btn("■ עצור", (s, e) => StopProgram(), "עצירה (Shift+F5)");
            stepSep = new ToolStripSeparator();
            stepBtn = Btn("צעד", (s, e) => { autoPlaying = false; Resume(DebugAction.StepInto); }, "צעד אחד, גם לתוך פונקציה (F11)");
            overBtn = Btn("מעל", (s, e) => { autoPlaying = false; Resume(DebugAction.StepOver); }, "צעד מעל קריאה לפונקציה (F10)");
            autoBtn = Btn("אוטומטי", (s, e) => ToggleAuto(), "הרצה בשלבים אוטומטית");
            contBtn = Btn("המשך", (s, e) => Resume(DebugAction.Run), "המשך עד הסוף (F5)");
            formatBtn = Btn("סדר קוד", (s, e) => FormatCode(), "סידור הזחות הקוד (Ctrl+Shift+F)");
            completeBtn = Btn("השלם", (s, e) => { settings.CompletionEnabled = !settings.CompletionEnabled; ApplyCompletion(); }, "");
            outBtn = Btn("פלט", (s, e) => { showOutput = !showOutput; ApplyLayout(); UpdateToggles(); });
            memBtn = Btn("זיכרון", (s, e) => { showMemory = !showMemory; ApplyLayout(); UpdateToggles(); });
            traceBtn = Btn("טבלת מעקב", (s, e) => { showTrace = !showTrace; ApplyLayout(); UpdateToggles(); });
            bar.Items.AddRange(new ToolStripItem[] { csBtn, javaBtn, new ToolStripSeparator(), newBtn, runBtn, stepRunBtn, stopBtn, stepSep, stepBtn, overBtn, autoBtn, contBtn,
                new ToolStripSeparator(), formatBtn, completeBtn, new ToolStripSeparator(), outBtn, memBtn, traceBtn });
        }

        void BuildMenu()
        {
            Func<string, Keys, EventHandler, ToolStripMenuItem> mi = (t, k, h) =>
            {
                var m = new ToolStripMenuItem(t) { ShortcutKeys = k };
                m.Click += h;
                return m;
            };
            var file = new ToolStripMenuItem("File");
            file.DropDownItems.Add(mi("New Window", Keys.Control | Keys.N, (s, e) => AppContext.Open(this)));
            file.DropDownItems.Add(mi("Open…", Keys.Control | Keys.O, (s, e) => OpenFile()));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(mi("Save", Keys.Control | Keys.S, (s, e) => SaveFile(false)));
            file.DropDownItems.Add(mi("Save As…", Keys.Control | Keys.Shift | Keys.S, (s, e) => SaveFile(true)));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(mi("Exit", Keys.None, (s, e) => AppContext.CloseAll()));
            var code = new ToolStripMenuItem("Code");
            code.DropDownItems.Add(mi("Run", Keys.F5, (s, e) => RunOrContinue()));
            code.DropDownItems.Add(mi("Run Step by Step", Keys.F6, (s, e) => StartRun(true)));
            code.DropDownItems.Add(mi("Step", Keys.F11, (s, e) => { if (debugging) { autoPlaying = false; Resume(DebugAction.StepInto); } }));
            code.DropDownItems.Add(mi("Step Over", Keys.F10, (s, e) => { if (debugging) { autoPlaying = false; Resume(DebugAction.StepOver); } }));
            code.DropDownItems.Add(mi("Stop", Keys.Shift | Keys.F5, (s, e) => StopProgram()));
            code.DropDownItems.Add(new ToolStripSeparator());
            code.DropDownItems.Add(mi("Format Code", Keys.Control | Keys.Shift | Keys.F, (s, e) => FormatCode()));
            var lang = new ToolStripMenuItem("Language");
            lang.DropDownItems.Add(mi("C#", Keys.Control | Keys.D1, (s, e) => ChangeLanguage(Language.CSharp)));
            lang.DropDownItems.Add(mi("Java", Keys.Control | Keys.D2, (s, e) => ChangeLanguage(Language.Java)));
            var view = new ToolStripMenuItem("View");
            view.DropDownItems.Add(mi("Bigger Text", Keys.Control | Keys.Oemplus, (s, e) => Zoom(1)));
            view.DropDownItems.Add(mi("Smaller Text", Keys.Control | Keys.OemMinus, (s, e) => Zoom(-1)));
            view.DropDownItems.Add(mi("Actual Size", Keys.Control | Keys.D0, (s, e) => { fontPt = 12; ApplyFont(); }));
            view.DropDownItems.Add(new ToolStripSeparator());
            snippetMenuItem = mi("Show Snippet Bar", Keys.None, (s, e) => { showSnippetBar = !showSnippetBar; ApplySnippetBar(); });
            view.DropDownItems.Add(snippetMenuItem);
            var help = new ToolStripMenuItem("Help");
            help.DropDownItems.Add(mi("Check for Updates…", Keys.None, (s, e) => Updater.Check(this, settings, true)));
            help.DropDownItems.Add(mi("About Tiny Code Lab", Keys.None, (s, e) =>
                MessageBox.Show(this, "Tiny Code Lab " + Updater.CurrentVersion + "\nסביבה קטנה ללימוד תכנות ב-C#\nhttps://github.com/udiweinstein/tiny-code-lab", "About")));
            menu.Items.AddRange(new ToolStripItem[] { file, lang, code, view, help });
        }

        void BuildSnippetBar()
        {
            snippetBar.GripStyle = ToolStripGripStyle.Hidden;
            RebuildSnippetBar();
        }

        void RebuildSnippetBar()
        {
            snippetBar.Items.Clear();
            var edit = Btn("✎", (s, e) => OpenSnippetEditor(), "עריכת רשימת הקוד המוכן: הוספה, מחיקה, עריכה והסתרה");
            snippetBar.Items.Add(edit);
            snippetBar.Items.Add(new ToolStripLabel("הוספת קוד מוכן:") { ForeColor = Color.DimGray });
            for (int i = 0; i < snippets.Count; i++)
            {
                var r = snippets[i];
                if (!r.Enabled) continue;
                var rec = r;
                var b = Btn(string.IsNullOrEmpty(r.Label) ? r.Name : r.Label, (s, e) => PerformSnippet(rec),
                    r.Name + (string.IsNullOrEmpty(r.Text) ? "" : "\n\n" + (r.Text.Length > 300 ? r.Text.Substring(0, 300) : r.Text)));
                snippetBar.Items.Add(b);
            }
        }

        void OnSnippetsChanged(List<SnippetRecord> list)
        {
            snippets = list;
            RebuildSnippetBar();
        }

        void OpenSnippetEditor()
        {
            // one editor and one list for all windows
            if (sharedSnippetForm == null || sharedSnippetForm.IsDisposed)
            {
                sharedSnippetForm = new SnippetEditorForm(snippets);
                sharedSnippetForm.Changed = list =>
                {
                    settings.Snippets = list; settings.Save();
                    var h = SnippetsChanged;
                    if (h != null) h(list);
                };
            }
            else sharedSnippetForm.Reload(snippets);
            sharedSnippetForm.Try = r => PerformSnippet(r);
            if (!sharedSnippetForm.Visible) sharedSnippetForm.Show(this);
            sharedSnippetForm.BringToFront();
        }

        void PerformSnippet(SnippetRecord r)
        {
            if (editor.Box.ReadOnly) { System.Media.SystemSounds.Beep.Play(); return; }
            editor.Box.Focus();
            bool java = language == Language.Java;
            string all = editor.CodeText;
            string text = r.Text;
            switch (r.Builtin)
            {
                case "printread":
                    if (java)
                    {
                        text = "System.out.println(\"message\");\nint num = sc.nextInt();¦";
                        if (!all.Contains("new Scanner(")) text = "Scanner sc = new Scanner(System.in);\n" + text;
                        editor.Box.InsertSnippet(text);
                        if (!editor.CodeText.Contains("import java.util.")) editor.InsertImport("import java.util.Scanner;");
                        editor.Rehighlight();
                        return;
                    }
                    break;
                case "for":
                    text = java ? "for (int i = 0; i < ¦; i++) {\n    \n}" : "for (int i = 0; i < ¦; i++)\n{\n    \n}";
                    break;
                case "array":
                {
                    string name = new[] { "arr", "nums", "numbers", "data" }.FirstOrDefault(n => !Regex.IsMatch(all, @"\b" + n + @"\b")) ?? "arr2";
                    text = "int[] " + name + " = { 5, -3, 12, 0, 47, -18, 7, 12, 100, -1 };¦";
                    break;
                }
                case "printarray":
                    if (Regex.IsMatch(all, @"static\s+void\s+" + (java ? "printArray" : "PrintArray") + @"\s*\("))
                    { System.Media.SystemSounds.Beep.Play(); return; }
                    text = java
                        ? "static void printArray(int[] arr) {\n    for (int i = 0; i < arr.length; i++) {\n        System.out.print(arr[i] + \" \");\n    }\n    System.out.println();\n}¦"
                        : "static void PrintArray(int[] arr)\n{\n    for (int i = 0; i < arr.Length; i++)\n    {\n        Console.Write(arr[i] + \" \");\n    }\n    Console.WriteLine();\n}¦";
                    break;
            }
            editor.Box.InsertSnippet(text);
            editor.Rehighlight();
        }

        void ApplySnippetBar()
        {
            snippetBar.Visible = showSnippetBar;
            snippetMenuItem.Checked = showSnippetBar;
            settings.ShowSnippetBar = showSnippetBar;
        }

        // ---------- layout ----------

        SplitContainer Split(Control a, Control b, Orientation o, double frac)
        {
            var sc = new SplitContainer { Dock = DockStyle.Fill, Orientation = o, SplitterWidth = 5 };
            a.Dock = DockStyle.Fill; b.Dock = DockStyle.Fill;
            sc.Panel1.Controls.Add(a); sc.Panel2.Controls.Add(b);
            bool set = false;
            EventHandler apply = (s, e) =>
            {
                if (set) return;
                int total = o == Orientation.Vertical ? sc.Width : sc.Height;
                if (total < 150) return;
                set = true;
                try { sc.SplitterDistance = Math.Max(sc.Panel1MinSize, Math.Min((int)(total * frac), total - sc.Panel2MinSize - sc.SplitterWidth)); } catch { }
            };
            sc.SizeChanged += apply;
            sc.HandleCreated += apply;
            oldSplits.Add(sc);
            return sc;
        }

        void ApplyLayout()
        {
            bool hadFocus = editor.Box.Focused;
            body.SuspendLayout();
            body.Controls.Clear();
            foreach (var c in new Control[] { editor, console.Box, memory, trace }) if (c.Parent != null) c.Parent.Controls.Remove(c);
            foreach (var sc in oldSplits) sc.Dispose();
            oldSplits.Clear();
            bool outputUnderCode = showOutput && showMemory && showTrace;
            console.Box.Dock = DockStyle.Fill; editor.Dock = DockStyle.Fill; memory.Dock = DockStyle.Fill; trace.Dock = DockStyle.Fill;
            Control left = editor;
            if (outputUnderCode) left = Split(editor, console.Box, Orientation.Horizontal, 0.62);
            var right = new List<Control>();
            if (showMemory) right.Add(memory);
            if (showTrace) right.Add(trace);
            if (showOutput && !outputUnderCode) right.Add(console.Box);
            Control root = left;
            if (right.Count > 0)
            {
                bool onlyOutput = right.Count == 1 && !showMemory && !showTrace;
                Control rightC = right.Count == 1 ? right[0]
                    : Split(right[0], right[1], Orientation.Horizontal, (showOutput && !outputUnderCode) ? 0.62 : 0.5);
                root = Split(left, rightC, Orientation.Vertical, onlyOutput ? 0.55 : (showTrace ? 0.34 : 0.45));
            }
            root.Dock = DockStyle.Fill;
            body.Controls.Add(root);
            body.ResumeLayout(true);
            if (hadFocus) editor.Box.Focus();
            console.FocusIfWaiting();
            settings.ShowOutput = showOutput; settings.ShowMemory = showMemory; settings.ShowTrace = showTrace;
        }

        void UpdateToggles()
        {
            Action<ToolStripButton, bool> mark = (b, on) => { b.BackColor = on ? Color.FromArgb(125, 205, 140) : SystemColors.Control; b.Checked = on; };
            mark(outBtn, showOutput); mark(memBtn, showMemory); mark(traceBtn, showTrace);
        }

        void ApplyFont()
        {
            fontPt = Math.Max(8, Math.Min(40, fontPt));
            editor.SetFontSize(fontPt);
            console.SetFontSize(fontPt);
            memory.FontSize = Math.Max(8, fontPt - 2);
            trace.FontSize = Math.Max(8, fontPt - 2);
            settings.FontSize = (int)fontPt;
        }

        void Zoom(int d) { fontPt += d; ApplyFont(); }

        // ---------- running ----------

        void RunOrContinue()
        {
            if (running && debugging) { Resume(DebugAction.Run); return; }
            StartRun(false);
        }

        void SetRunning(bool r)
        {
            running = r;
            runBtn.Enabled = !r || debugging;
            stepRunBtn.Enabled = !r;
            stopBtn.Enabled = r;
            formatBtn.Enabled = !r;
            UpdateButtons();
        }

        void UpdateButtons()
        {
            bool dbg = running && debugging;
            stepSep.Visible = dbg;
            foreach (var b in new[] { stepBtn, overBtn, autoBtn, contBtn }) b.Visible = dbg;
            bool paused = dbg && resumeSem != null;
            stepBtn.Enabled = paused; overBtn.Enabled = paused; contBtn.Enabled = paused;
            autoBtn.Enabled = dbg;
            autoBtn.Text = autoPlaying ? "⏸ מושהה" : "אוטומטי";
            autoBtn.Text = autoPlaying ? "עצור אוטומטי" : "אוטומטי";
            runBtn.Enabled = !running || dbg;
        }

        void StartRun(bool debug)
        {
            if (running) return;
            editor.ClearErrorLine();
            editor.ClearCurrentLine();
            console.Reset();
            memory.Reset();
            string source = editor.CodeText;
            trace.Reset(source.Split('\n'));
            translationWarnings = new List<string>();
            if (language == Language.Java)
            {
                // Java is a different spelling of the same teaching language: translate (line by line) and run
                var tr = Translate.Code(source, Language.Java, Language.CSharp, true);
                source = tr.Code;
                translationWarnings = tr.Warnings;
            }
            Interp.Program prog;
            try { prog = Api.ParseProgram(source); }
            catch (CSError e)
            {
                console.ShowSyntaxError(e);
                console.ShowNote(translationWarnings);
                editor.MarkErrorLine(e.Line);
                return;
            }
            var ip = new Interpreter(prog, console);
            interp = ip;
            ip.OnFinish = snap => SafeInvoke(() => { memory.UpdateSnapshot(snap, false); trace.Add(snap); });
            debugging = debug;
            autoPlaying = false;
            resumeSem = null;
            if (debug)
            {
                ip.Debug = this;
                if (!showMemory && !showTrace) { showMemory = true; ApplyLayout(); UpdateToggles(); }
                editor.Box.ReadOnly = true;
            }
            else
            {
                ip.Debug = new Recorder(this);
                ip.CaptureEndAlways = true;
            }
            SetRunning(true);
            console.StartRun();
            var t = new Thread(() =>
            {
                CSError err = null;
                try { ip.Run(); }
                catch (CSError e) { err = e; }
                catch (Exception ex) { err = new CSError(ErrKind.Runtime, "שגיאה פנימית: " + ex.Message, 0); }
                SafeInvoke(() => Finished(err));
            }, 256 * 1024 * 1024);
            t.IsBackground = true;
            t.Start();
        }

        void SafeInvoke(Action a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); } catch { }
        }

        void Finished(CSError err)
        {
            console.EndRun(err);
            if (err != null && err.Kind != ErrKind.Stopped) { editor.MarkErrorLine(err.Line); console.ShowNote(translationWarnings); }
            debugging = false;
            autoPlaying = false;
            resumeSem = null;
            editor.ClearCurrentLine();
            editor.Box.ReadOnly = false;
            SetRunning(false);
            interp = null;
        }

        void StopProgram()
        {
            if (!running) return;
            if (interp != null) interp.StopRequested = true;
            autoPlaying = false;
            console.CancelInput();
            var sem = resumeSem;
            if (sem != null) { resumeSem = null; pendingAction = DebugAction.Stop; sem.Release(); }
            UpdateButtons();
        }

        // ---------- step by step ----------

        /// <summary>Called on the interpreter thread; blocks until the user presses a step button.</summary>
        public DebugAction Paused(MemSnapshot snapshot)
        {
            var sem = new SemaphoreSlim(0);
            SafeInvoke(() => ShowPause(snapshot, sem));
            sem.Wait();
            return pendingAction;
        }

        void ShowPause(MemSnapshot snap, SemaphoreSlim sem)
        {
            if (!debugging) { pendingAction = DebugAction.Stop; sem.Release(); return; }
            resumeSem = sem;
            console.Flush();
            memory.UpdateSnapshot(snap);
            trace.Add(snap);
            editor.MarkCurrentLine(snap.Line);
            UpdateButtons();
            if (autoPlaying)
            {
                var tm = new System.Windows.Forms.Timer { Interval = 550 };
                tm.Tick += (s, e) =>
                {
                    tm.Stop(); tm.Dispose();
                    if (autoPlaying && ReferenceEquals(resumeSem, sem)) Resume(DebugAction.StepInto);
                };
                tm.Start();
            }
        }

        void Resume(DebugAction action)
        {
            var sem = resumeSem;
            if (sem == null) return;
            resumeSem = null;
            pendingAction = action;
            if (action == DebugAction.Run) autoPlaying = false;
            editor.ClearCurrentLine();
            UpdateButtons();
            sem.Release();
        }

        void ToggleAuto()
        {
            if (!debugging) return;
            autoPlaying = !autoPlaying;
            UpdateButtons();
            if (autoPlaying) Resume(DebugAction.StepInto);
        }

        /// <summary>Records every step of a normal run (non-blocking) so the trace table is filled without stepping.</summary>
        sealed class Recorder : IDebugDelegate
        {
            readonly MainForm app; int count; const int Limit = 300;
            public Recorder(MainForm a) { app = a; }
            public DebugAction Paused(MemSnapshot snap)
            {
                count++;
                app.SafeInvoke(() => app.trace.Add(snap));
                if (count >= Limit) { app.SafeInvoke(() => app.trace.MarkTruncated()); return DebugAction.Run; }
                return DebugAction.StepInto;
            }
        }

        void ApplyCompletion()
        {
            bool on = settings.CompletionEnabled;
            editor.Box.Completion.SetEnabled(on);
            completeBtn.Text = on ? "✓ השלם" : "✗ השלם";
            completeBtn.BackColor = on ? Color.FromArgb(125, 205, 140) : SystemColors.Control;
            completeBtn.Checked = on;
            completeBtn.ToolTipText = on
                ? "השלמה אוטומטית דולקת: הצעות קופצות תוך כדי הקלדה (Tab/Enter לבחירה, Ctrl+Space לפתיחה ידנית). לחץ כדי לכבות. טיפ: cw או cr + Tab"
                : "השלמה אוטומטית כבויה. לחץ כדי להדליק";
        }

        // ---------- language ----------

        void ApplyLanguageUI()
        {
            bool java = language == Language.Java;
            csBtn.Checked = !java; javaBtn.Checked = java;
            csBtn.BackColor = !java ? Color.FromArgb(150, 190, 245) : SystemColors.Control;
            javaBtn.BackColor = java ? Color.FromArgb(150, 190, 245) : SystemColors.Control;
            editor.Lang = language;
            memory.IsJava = java;
            trace.IsJava = java;
            settings.Language = java ? "java" : "csharp";
        }

        void ChangeLanguage(Language nw)
        {
            if (nw == language) { ApplyLanguageUI(); return; }
            if (running) { System.Media.SystemSounds.Beep.Play(); ApplyLanguageUI(); return; }
            var old = language;
            language = nw;
            currentPath = null;
            ApplyLanguageUI();
            var r = Translate.Code(editor.CodeText, old, nw);
            editor.ReplaceAll(r.Code);
            UserChangedNow();
            if (r.Warnings.Count > 0) ShowConversionWarnings(r.Warnings, nw);
        }

        void ShowConversionWarnings(List<string> warnings, Language nw)
        {
            string msg = "הקוד הוסב ל-" + (nw == Language.Java ? "Java" : "C#") + ", אבל כדאי לבדוק את המקומות הבאים:\n\n"
                + string.Join("\n", warnings.Take(8).Select(w => "• " + w))
                + (warnings.Count > 8 ? "\n• ועוד " + (warnings.Count - 8) + "…" : "")
                + "\n\n(אפשר לבטל את ההמרה עם Ctrl+Z ולחזור לשפה הקודמת.)";
            MessageBox.Show(this, msg, "חלק מהקוד לא הומר אוטומטית");
        }

        // ---------- code / files ----------

        void FormatCode()
        {
            if (running) return;
            int line = editor.Box.GetLineFromCharIndex(editor.Box.SelectionStart);
            string formatted = CodeFormatter.Format(editor.CodeText);
            if (formatted == editor.CodeText) return;
            editor.CodeText = formatted;
            int ci = editor.Box.GetFirstCharIndexFromLine(Math.Min(line, editor.Box.Lines.Length - 1));
            if (ci >= 0) editor.Box.SelectionStart = ci;
            UserChangedNow();
        }

        void UserChangedNow() { edited = true; saveTimer.Stop(); saveTimer.Start(); UpdateTitle(); }

        void UpdateTitle()
        {
            Text = (currentPath != null ? Path.GetFileName(currentPath) + (editor.CodeText != savedText ? " •" : "") + " — " : "") + "Tiny Code Lab";
        }

        bool ConfirmDiscard()
        {
            if (editor.CodeText == savedText) return true;
            return MessageBox.Show(this, "יש שינויים בקוד שלא נשמרו לקובץ.", "להמשיך בלי לשמור?", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
        }

        void OpenFile()
        {
            if (running || !ConfirmDiscard()) return;
            using (var dlg = new OpenFileDialog { Filter = "C# / Java (*.cs;*.java)|*.cs;*.java|All files|*.*" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    string text = File.ReadAllText(dlg.FileName).Replace("\r\n", "\n");
                    var fileLang = dlg.FileName.EndsWith(".java", StringComparison.OrdinalIgnoreCase) ? Language.Java : Language.CSharp;
                    if (fileLang != language) { language = fileLang; ApplyLanguageUI(); }
                    currentPath = dlg.FileName;
                    editor.CodeText = text;
                    savedText = editor.CodeText;
                    UserChangedNow();
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "לא ניתן לפתוח את הקובץ"); }
            }
        }

        bool SaveFile(bool asNew)
        {
            string path = currentPath;
            if (path == null || asNew)
            {
                using (var dlg = new SaveFileDialog {
                    Filter = language == Language.Java ? "Java (*.java)|*.java" : "C# (*.cs)|*.cs",
                    FileName = path != null ? Path.GetFileName(path) : (language == Language.Java ? "Main.java" : "Program.cs") })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                    path = dlg.FileName;
                }
            }
            try
            {
                File.WriteAllText(path, editor.CodeText.Replace("\n", "\r\n"), new System.Text.UTF8Encoding(false));
                currentPath = path;
                savedText = editor.CodeText;
                UpdateTitle();
                return true;
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "השמירה נכשלה"); return false; }
        }

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            // like any editor: ask whether to save changes
            if (e.CloseReason == CloseReason.UserClosing && editor.CodeText != savedText)
            {
                Activate();
                string name = currentPath != null ? Path.GetFileName(currentPath) : "קוד ללא שם";
                var ans = MessageBox.Show(this, "לשמור את השינויים ב-\"" + name + "\"?\nאם לא תשמור, השינויים יאבדו.", "Tiny Code Lab",
                    MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (ans == DialogResult.Cancel || (ans == DialogResult.Yes && !SaveFile(false))) { e.Cancel = true; return; }
            }
            if (running) { StopProgram(); }
            if (edited) settings.LastCode = editor.CodeText;
            settings.Snippets = snippets;
            if (primary)
            {
                settings.Maximized = WindowState == FormWindowState.Maximized;
                var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                settings.WinX = b.X; settings.WinY = b.Y;
                settings.WinW = WindowState == FormWindowState.Normal ? ClientSize.Width : settings.WinW;
                settings.WinH = WindowState == FormWindowState.Normal ? ClientSize.Height : settings.WinH;
            }
            settings.Save();
        }
    }
}
