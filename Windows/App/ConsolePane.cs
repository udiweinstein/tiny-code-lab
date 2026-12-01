using System;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using TinyCodeLab.Interp;

namespace TinyCodeLab
{
    /// <summary>The output window. Also the console of the interpreter: the interpreter thread writes into a
    /// buffer and blocks while waiting for input.</summary>
    sealed class ConsolePane : IConsoleIO
    {
        public readonly RichTextBox Box = new RichTextBox();
        readonly object lk = new object();
        readonly StringBuilder pending = new StringBuilder();
        SemaphoreSlim inputSem;
        string inputResult;
        bool waiting;
        int inputStart;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 30 };
        public Action NeedsVisible;
        public Control Host;          // a control with a window handle, used to marshal calls to the UI thread

        static readonly Color Gray = Color.FromArgb(120, 120, 120);

        public ConsolePane()
        {
            Box.ReadOnly = true;
            Box.BackColor = Color.FromArgb(251, 251, 251);
            Box.ForeColor = Color.FromArgb(30, 30, 30);
            Box.Font = new Font("Consolas", 12f);
            Box.BorderStyle = BorderStyle.None;
            Box.DetectUrls = false;
            Box.HideSelection = false;
            Box.ScrollBars = RichTextBoxScrollBars.Vertical;
            Box.WordWrap = true;
            Box.KeyDown += OnKeyDown;
            Box.KeyPress += OnKeyPress;
            timer.Tick += (s, e) => Flush();
        }

        public void SetFontSize(float pt) { Box.Font = new Font("Consolas", pt); }

        void Append(string s, Color? color = null)
        {
            if (s.Length == 0) return;
            Box.SelectionStart = Box.TextLength;
            Box.SelectionLength = 0;
            Box.SelectionColor = color ?? Color.FromArgb(30, 30, 30);
            Box.AppendText(s);
            Box.SelectionStart = Box.TextLength;
            Box.ScrollToCaret();
        }

        public void Flush()
        {
            string s;
            lock (lk) { s = pending.ToString(); pending.Clear(); }
            Append(s);
        }

        bool EndsWithNewline() { return Box.TextLength == 0 || Box.Text.EndsWith("\n"); }

        // ---------- run lifecycle (UI thread) ----------

        public void Reset()
        {
            lock (lk) pending.Clear();
            Box.Clear();
            inputStart = 0;
            waiting = false;
            Box.ReadOnly = true;
        }

        public void StartRun() { timer.Start(); }

        public void EndRun(CSError error)
        {
            timer.Stop();
            Flush();
            CancelInput();
            if (!EndsWithNewline()) Append("\n");
            if (error != null)
            {
                if (error.Kind == ErrKind.Stopped) Append("\n■ " + error.Msg + "\n", Gray);
                else
                {
                    string kind = error.Kind == ErrKind.Syntax ? "שגיאת תחביר" : "שגיאה";
                    Append("\n⚠ " + kind + " בשורה " + error.Line + ":\n" + error.Msg + "\n", Color.Firebrick);
                }
            }
            else Append("\n— התוכנית הסתיימה —\n", Gray);
        }

        public void ShowNote(System.Collections.Generic.List<string> lines)
        {
            if (lines == null || lines.Count == 0) return;
            Append("\nהערות מההמרה ל-C# (ייתכן שקשורות לשגיאה):\n" + string.Join("\n", lines.ConvertAll(l => "• " + l)) + "\n", Gray);
        }

        public void ShowSyntaxError(CSError e)
        {
            Append("⚠ שגיאת תחביר בשורה " + e.Line + ":\n" + e.Msg + "\n\nהתוכנית לא הורצה. תקן את השורה המסומנת ונסה שוב.\n", Color.Firebrick);
        }

        // ---------- input ----------

        void BeginInput()
        {
            if (NeedsVisible != null) NeedsVisible();
            waiting = true;
            Box.ReadOnly = false;
            Box.SelectionStart = Box.TextLength;
            Box.SelectionLength = 0;
            inputStart = Box.TextLength;
            Box.SelectionColor = Color.FromArgb(0, 70, 200);
            Box.Focus();
            Box.ScrollToCaret();
        }

        void Submit()
        {
            if (!waiting) return;
            string text = Box.Text.Substring(Math.Min(inputStart, Box.TextLength));
            waiting = false;
            Box.ReadOnly = true;
            Box.SelectionStart = Box.TextLength;
            Box.SelectionColor = Color.FromArgb(30, 30, 30);
            Box.AppendText("\n");
            SemaphoreSlim sem;
            lock (lk) { inputResult = text; sem = inputSem; }
            if (sem != null) sem.Release();
        }

        public void CancelInput()
        {
            if (!waiting) return;
            waiting = false;
            Box.ReadOnly = true;
            SemaphoreSlim sem;
            lock (lk) { inputResult = null; sem = inputSem; }
            if (sem != null) sem.Release();
        }

        public void FocusIfWaiting() { if (waiting) Box.Focus(); }

        void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (!waiting) return;
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Submit(); return; }
            if ((e.KeyCode == Keys.Back || e.KeyCode == Keys.Left) && Box.SelectionStart <= inputStart && Box.SelectionLength == 0)
                e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Home) { e.SuppressKeyPress = true; Box.SelectionStart = inputStart; }
            if (e.KeyCode == Keys.Delete && Box.SelectionStart < inputStart) e.SuppressKeyPress = true;
        }

        void OnKeyPress(object sender, KeyPressEventArgs e)
        {
            if (!waiting) return;
            if (Box.SelectionStart < inputStart) { Box.SelectionStart = Box.TextLength; Box.SelectionLength = 0; }
        }

        // ---------- IConsoleIO (called from the interpreter thread) ----------

        public void Write(string s) { lock (lk) pending.Append(s); }

        public string ReadLine()
        {
            var sem = new SemaphoreSlim(0);
            lock (lk) { inputSem = sem; inputResult = null; }
            Host.BeginInvoke((Action)(() => { Flush(); BeginInput(); }));
            sem.Wait();
            lock (lk) return inputResult;
        }

        public void Clear()
        {
            lock (lk) pending.Clear();
            Host.BeginInvoke((Action)(() => { Box.Clear(); inputStart = 0; }));
        }
    }
}
