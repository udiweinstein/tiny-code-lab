using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using TinyCodeLab.Interp;

namespace TinyCodeLab
{
    /// <summary>RichTextBox with auto-indent, cw/cr tab snippets, plain paste and its own undo stack
    /// (RichTextBox undo is unreliable once the text is re-coloured).</summary>
    sealed class CodeBox : RichTextBox
    {
        public Action<string> AfterEdit;       // called after a user edit
        readonly Stack<State> undo = new Stack<State>();
        readonly Stack<State> redo = new Stack<State>();
        string committed = "";
        int committedCaret;
        readonly Timer burst = new Timer { Interval = 700 };
        bool inBurst;
        public bool Programmatic;              // set while the program changes the text itself
        bool isJava;
        public bool IsJava { get { return isJava; } set { isJava = value; if (Completion != null) Completion.IsJava = value; } }
        public CompletionController Completion;

        public Func<string, SnippetRecord> CommandLookup;   // finds the ready-made code whose command is the word
        public Action<SnippetRecord> OnCommand;

        /// <summary>word + Tab -> the ready-made code whose command is that word (replaces the word).</summary>
        bool ExpandCommand()
        {
            if (SelectionLength != 0 || CommandLookup == null) return false;
            int caret = SelectionStart;
            int start = caret;
            while (start > 0 && (char.IsLetterOrDigit(Text[start - 1]) || Text[start - 1] == '_')) start--;
            if (start == caret) return false;
            if (start > 0 && Text[start - 1] == '.') return false;
            var rec = CommandLookup(Text.Substring(start, caret - start));
            if (rec == null) return false;
            Completion.Hide();
            Select(start, caret - start);
            SelectedText = "";
            if (OnCommand != null) OnCommand(rec);
            return true;
        }

        public bool ExpandSnippetPublic() { return ExpandSnippet(); }

        struct State { public string Text; public int Caret; }

        public CodeBox()
        {
            Completion = new CompletionController(this);
            VScroll += (s, e) => Completion.Hide();
            MouseDown += (s, e) => Completion.Hide();
            LostFocus += (s, e) => Completion.Hide();
            burst.Tick += (s, e) => { burst.Stop(); inBurst = false; committed = Text; committedCaret = SelectionStart; };
        }

        public void ResetHistory()
        {
            undo.Clear(); redo.Clear(); committed = Text; committedCaret = SelectionStart; inBurst = false; burst.Stop();
        }

        protected override void OnTextChanged(EventArgs e)
        {
            if (!Programmatic)
            {
                if (!inBurst)
                {
                    undo.Push(new State { Text = committed, Caret = committedCaret });
                    if (undo.Count > 200) { var arr = undo.Reverse().Skip(1).ToArray(); undo.Clear(); foreach (var a in arr) undo.Push(a); }
                    inBurst = true;
                }
                redo.Clear();
                burst.Stop(); burst.Start();
            }
            base.OnTextChanged(e);
        }

        void Restore(State s)
        {
            Completion.Hide();
            Programmatic = true;
            try { Text = s.Text; SelectionStart = Math.Min(s.Caret, TextLength); SelectionLength = 0; }
            finally { Programmatic = false; }
            committed = Text; committedCaret = SelectionStart; inBurst = false; burst.Stop();
            if (AfterEdit != null) AfterEdit(Text);
        }

        void DoUndo()
        {
            if (undo.Count == 0) return;
            redo.Push(new State { Text = Text, Caret = SelectionStart });
            Restore(undo.Pop());
        }

        void DoRedo()
        {
            if (redo.Count == 0) return;
            undo.Push(new State { Text = Text, Caret = SelectionStart });
            Restore(redo.Pop());
        }

        int LineStart(int pos)
        {
            if (pos <= 0) return 0;
            return Text.LastIndexOf('\n', pos - 1) + 1;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!ReadOnly)
            {
                if (Completion.Visible)
                {
                    switch (keyData)
                    {
                        case Keys.Up: Completion.Move(-1); return true;
                        case Keys.Down: Completion.Move(1); return true;
                        case Keys.PageUp: Completion.Move(-8); return true;
                        case Keys.PageDown: Completion.Move(8); return true;
                        case Keys.Tab: if (ExpandCommand()) return true; Completion.Accept(); return true;
                        case Keys.Enter: Completion.Accept(); return true;
                        case Keys.Escape: Completion.Hide(); return true;
                        case Keys.Left: case Keys.Right: case Keys.Home: case Keys.End: Completion.Hide(); break;
                    }
                }
                else if (keyData == Keys.Escape) { Completion.Update(true); return true; }
                if (keyData == (Keys.Control | Keys.Space)) { Completion.Update(true); return true; }
                switch (keyData)
                {
                    case Keys.Control | Keys.Z: DoUndo(); return true;
                    case Keys.Control | Keys.Y:
                    case Keys.Control | Keys.Shift | Keys.Z: DoRedo(); return true;
                    case Keys.Control | Keys.V:
                        if (Clipboard.ContainsText()) SelectedText = Clipboard.GetText().Replace("\r\n", "\n");
                        return true;
                    case Keys.Shift | Keys.Insert:
                        if (Clipboard.ContainsText()) SelectedText = Clipboard.GetText().Replace("\r\n", "\n");
                        return true;
                    case Keys.Enter: SmartEnter(); return true;
                    case Keys.Tab: if (!ExpandCommand() && !ExpandSnippet()) SelectedText = "    "; return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (!ReadOnly && e.KeyChar == '}')
            {
                int caret = SelectionStart;
                int ls = LineStart(caret);
                string before = Text.Substring(ls, caret - ls);
                if (before.Length > 0 && before.Trim().Length == 0 && SelectionLength == 0)
                {
                    int remove = Math.Min(4, before.Length);
                    Select(caret - remove, remove);
                    SelectedText = "";
                }
            }
            base.OnKeyPress(e);
            char typed = e.KeyChar;
            if (!ReadOnly && !char.IsControl(typed) && !e.Handled)
                BeginInvoke((Action)(() => Completion.AfterTyping(typed)));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Back && Completion.Visible)
                BeginInvoke((Action)(() => Completion.Update(false)));
        }

        void SmartEnter()
        {
            int caret = SelectionStart;
            int ls = LineStart(caret);
            string before = Text.Substring(ls, caret - ls);
            string indent = new string(before.TakeWhile(c => c == ' ' || c == '\t').ToArray());
            string trimmed = before.Trim();
            string extra = trimmed.EndsWith("{") ? "    " : "";
            int after = caret + SelectionLength;
            char next = after < TextLength ? Text[after] : '\0';
            if (trimmed.EndsWith("{") && next == '}')
            {
                string s = "\n" + indent + extra;
                SelectedText = s + "\n" + indent;
                SelectionStart = caret + s.Length;
                SelectionLength = 0;
            }
            else SelectedText = "\n" + indent + extra;
        }

        bool ExpandSnippet()
        {
            if (SelectionLength != 0) return false;
            int caret = SelectionStart;
            int start = caret;
            while (start > 0 && (char.IsLetterOrDigit(Text[start - 1]) || Text[start - 1] == '_')) start--;
            string word = Text.Substring(start, caret - start).ToLowerInvariant();
            if (word != "cw" && word != "cr" && !(IsJava && word == "sout")) return false;
            if (start > 0 && Text[start - 1] == '.') return false;
            Select(start, caret - start);
            if (word == "cw" || word == "sout")
            {
                string call = IsJava ? "System.out.println(" : "Console.WriteLine(";
                SelectedText = call + ");";
                SelectionStart = start + call.Length; SelectionLength = 0;
            }
            else
            {
                int ls = LineStart(start);
                string before = Text.Substring(ls, start - ls).Trim();
                bool inExpr = before.EndsWith("(") || before.EndsWith("+");
                string read = IsJava ? "sc.nextLine()" : "Console.ReadLine()";
                SelectedText = inExpr ? read : read + ";";
            }
            return true;
        }

        /// <summary>Inserts text at the caret; "¦" marks where the caret ends up. Extra lines get the current indentation.</summary>
        public void InsertSnippet(string snippet)
        {
            Completion.Hide();
            int caret = SelectionStart;
            int ls = LineStart(caret);
            string before = Text.Substring(ls, caret - ls);
            string indent = new string(before.TakeWhile(c => c == ' ' || c == '\t').ToArray());
            string text = snippet.Replace("\r\n", "\n").Replace("\n", "\n" + indent);
            int marker = text.IndexOf('¦');
            if (marker >= 0) text = text.Remove(marker, 1);
            int start = SelectionStart;
            SelectedText = text;
            SelectionStart = start + (marker >= 0 ? marker : text.Length);
            SelectionLength = 0;
            Focus();
        }
    }

    sealed class LineNumbers : Control
    {
        readonly CodeBox box;
        public int CurrentLine = -1, ErrorLine = -1;      // 1-based
        public LineNumbers(CodeBox b)
        {
            box = b;
            DoubleBuffered = true;
            Width = 48;
            Dock = DockStyle.Left;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.FromArgb(244, 244, 244));
            using (var pen = new Pen(Color.FromArgb(218, 218, 218))) g.DrawLine(pen, Width - 1, 0, Width - 1, Height);
            if (box.TextLength == 0 && box.GetFirstCharIndexFromLine(0) < 0) return;
            int first = box.GetLineFromCharIndex(box.GetCharIndexFromPosition(new Point(1, 1)));
            using (var br = new SolidBrush(Color.Gray))
            using (var fnt = new Font(box.Font.FontFamily, box.Font.Size - 1f))
            {
                for (int line = first; ; line++)
                {
                    int ci = box.GetFirstCharIndexFromLine(line);
                    if (ci < 0) break;
                    var p = box.GetPositionFromCharIndex(ci);
                    if (p.Y > Height) break;
                    string s = (line + 1).ToString();
                    bool cur = line + 1 == CurrentLine, err = line + 1 == ErrorLine;
                    var color = err ? Color.Firebrick : cur ? Color.FromArgb(200, 120, 0) : Color.Gray;
                    using (var b2 = new SolidBrush(color))
                    {
                        var sz = g.MeasureString(s, fnt);
                        g.DrawString(s, fnt, b2, Width - 8 - sz.Width, p.Y + 1);
                        if (cur || err) g.DrawString(err ? "●" : "▶", fnt, b2, 2, p.Y + 1);
                    }
                }
            }
        }
    }

    /// <summary>The code editor: CodeBox + line numbers + syntax colours.</summary>
    sealed class CodeEditor : Panel
    {
        public readonly CodeBox Box = new CodeBox();
        readonly LineNumbers gutter;
        readonly Timer hlTimer = new Timer { Interval = 220 };
        int currentLine = -1, errorLine = -1;
        public event EventHandler UserChanged;

        static readonly Color Fg = Color.FromArgb(30, 30, 30);
        static readonly Color Kw = Color.FromArgb(171, 13, 145);
        static readonly Color Ty = Color.FromArgb(28, 110, 176);
        static readonly Color Cls = Color.FromArgb(5, 117, 117);
        static readonly Color Num = Color.FromArgb(28, 0, 207);
        static readonly Color Str = Color.FromArgb(196, 26, 22);
        static readonly Color Com = Color.FromArgb(0, 117, 0);
        static readonly Color CurBg = Color.FromArgb(255, 241, 170);
        static readonly Color ErrBg = Color.FromArgb(255, 205, 205);

        static readonly Regex NumRx = new Regex(@"\b\d+(\.\d+)?([eE][+-]?\d+)?d?\b", RegexOptions.Compiled);
        static readonly Regex KwCs = new Regex(@"\b(using|namespace|class|static|const|if|else|switch|case|break|default|for|while|do|foreach|in|continue|return|new|true|false|null|public|private|protected|internal|readonly|this|override)\b", RegexOptions.Compiled);
        static readonly Regex TyCs = new Regex(@"\b(int|double|char|string|bool|var|void)\b", RegexOptions.Compiled);
        static readonly Regex LibCs = new Regex(@"\b(Console|Math|Convert|Random)\b", RegexOptions.Compiled);
        static readonly Regex KwJava = new Regex(@"\b(import|package|class|static|final|if|else|switch|case|break|default|for|while|do|continue|return|new|true|false|null|public|private|protected|this|extends|implements|interface|abstract|try|catch|finally|throw|throws)\b", RegexOptions.Compiled);
        static readonly Regex TyJava = new Regex(@"\b(int|double|char|boolean|String|var|void)\b", RegexOptions.Compiled);
        static readonly Regex LibJava = new Regex(@"\b(System|Math|Integer|Double|Character|Scanner|Random)\b", RegexOptions.Compiled);
        Regex KwRx = KwCs, TyRx = TyCs, LibRx = LibCs;
        public Language Lang
        {
            set
            {
                bool j = value == Language.Java;
                KwRx = j ? KwJava : KwCs; TyRx = j ? TyJava : TyCs; LibRx = j ? LibJava : LibCs;
                Box.IsJava = j;
                Rehighlight();
            }
        }
        static readonly Regex StrRx = new Regex("[$@]?\"(?:\\\\.|[^\"\\\\\\n])*\"", RegexOptions.Compiled);
        static readonly Regex ChRx = new Regex(@"'(?:\\.|[^'\\\n])'", RegexOptions.Compiled);
        static readonly Regex LineComRx = new Regex(@"//[^\n]*", RegexOptions.Compiled);
        static readonly Regex BlockComRx = new Regex(@"/\*[\s\S]*?\*/", RegexOptions.Compiled);
        static readonly Regex ClassDeclRx = new Regex(@"\bclass\s+([A-Za-z_][A-Za-z_0-9]*)", RegexOptions.Compiled);

        [DllImport("user32.dll")] static extern int SendMessage(IntPtr h, int msg, int w, ref Point p);
        [DllImport("user32.dll")] static extern int SendMessage(IntPtr h, int msg, int w, int l);
        const int WM_SETREDRAW = 0x0B, EM_GETSCROLLPOS = 0x4DD, EM_SETSCROLLPOS = 0x4DE;

        public CodeEditor()
        {
            Box.Dock = DockStyle.Fill;
            Box.Font = new Font("Consolas", 12f);
            Box.BorderStyle = BorderStyle.None;
            Box.WordWrap = false;
            Box.AcceptsTab = true;
            Box.DetectUrls = false;
            Box.HideSelection = false;
            Box.AllowDrop = false;
            Box.ScrollBars = RichTextBoxScrollBars.ForcedBoth;
            Box.BackColor = Color.White;
            Box.ForeColor = Fg;
            Box.EnableAutoDragDrop = false;
            gutter = new LineNumbers(Box);
            Controls.Add(Box);
            Controls.Add(gutter);
            Box.TextChanged += (s, e) =>
            {
                gutter.Invalidate();
                if (!Box.Programmatic) { hlTimer.Stop(); hlTimer.Start(); if (UserChanged != null) UserChanged(this, EventArgs.Empty); }
            };
            Box.VScroll += (s, e) => gutter.Invalidate();
            Box.Resize += (s, e) => gutter.Invalidate();
            Box.FontChanged += (s, e) => gutter.Invalidate();
            Box.AfterEdit = t => { Rehighlight(); };
            hlTimer.Tick += (s, e) => { hlTimer.Stop(); Rehighlight(); };
            Box.HandleCreated += (s, e) => Box.BeginInvoke(new Action(Rehighlight));
        }

        public string CodeText
        {
            get { return Box.Text.Replace("\r\n", "\n"); }
            set
            {
                Box.Programmatic = true;
                try { Box.Text = value ?? ""; Box.SelectionStart = 0; }
                finally { Box.Programmatic = false; }
                Box.ResetHistory();
                Rehighlight();
            }
        }

        /// <summary>Replaces the whole text so that Undo brings the old text back.</summary>
        public void ReplaceAll(string text)
        {
            Box.Select(0, Box.TextLength);
            Box.SelectedText = text;
            Box.SelectionStart = 0; Box.SelectionLength = 0;
            ClearErrorLine();
            Rehighlight();
        }

        public void InsertImport(string line)
        {
            int ss = Box.SelectionStart, sl = Box.SelectionLength;
            Box.Select(0, 0);
            Box.SelectedText = line + "\n\n";
            Box.Select(ss + line.Length + 2, sl);
            Rehighlight();
        }

        public void SetFontSize(float pt)
        {
            Box.Font = new Font("Consolas", pt);
            gutter.Invalidate();
        }

        public void Rehighlight()
        {
            if (!Box.IsHandleCreated) return;
            string t = Box.Text;
            int ss = Box.SelectionStart, sl = Box.SelectionLength;
            var scroll = new Point();
            SendMessage(Box.Handle, EM_GETSCROLLPOS, 0, ref scroll);
            SendMessage(Box.Handle, WM_SETREDRAW, 0, 0);
            bool prev = Box.Programmatic;
            Box.Programmatic = true;
            try
            {
                Box.SelectAll();
                Box.SelectionColor = Fg;
                Box.SelectionBackColor = Box.BackColor;
                Action<Regex, Color> paint = (rx, c) =>
                {
                    foreach (Match m in rx.Matches(t)) { Box.Select(m.Index, m.Length); Box.SelectionColor = c; }
                };
                paint(NumRx, Num); paint(KwRx, Kw); paint(TyRx, Ty); paint(LibRx, Cls);
                var names = ClassDeclRx.Matches(t).Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
                if (names.Count > 0) paint(new Regex(@"\b(" + string.Join("|", names.Select(Regex.Escape)) + @")\b"), Cls);
                paint(StrRx, Str); paint(ChRx, Str); paint(LineComRx, Com); paint(BlockComRx, Com);
                Action<int, Color> band = (line, c) =>
                {
                    if (line < 1) return;
                    int st = Box.GetFirstCharIndexFromLine(line - 1);
                    if (st < 0) return;
                    int en = t.IndexOf('\n', st);
                    if (en < 0) en = t.Length;
                    Box.Select(st, Math.Max(en - st, 0));
                    Box.SelectionBackColor = c;
                };
                band(currentLine, CurBg);
                band(errorLine, ErrBg);
                Box.Select(ss, sl);
                Box.SelectionColor = Fg;
                Box.SelectionBackColor = Box.BackColor;
            }
            finally
            {
                Box.Programmatic = prev;
                SendMessage(Box.Handle, EM_SETSCROLLPOS, 0, ref scroll);
                SendMessage(Box.Handle, WM_SETREDRAW, 1, 0);
                Box.Invalidate();
                gutter.Invalidate();
            }
        }

        void ScrollTo(int line)
        {
            int st = Box.GetFirstCharIndexFromLine(line - 1);
            if (st < 0) return;
            Box.Programmatic = true;
            try { Box.Select(st, 0); Box.ScrollToCaret(); }
            finally { Box.Programmatic = false; }
        }

        public void MarkCurrentLine(int line)
        {
            currentLine = line; gutter.CurrentLine = line;
            ScrollTo(line);
            Rehighlight();
        }
        public void ClearCurrentLine() { if (currentLine < 0) return; currentLine = -1; gutter.CurrentLine = -1; Rehighlight(); }
        public void MarkErrorLine(int line)
        {
            errorLine = line; gutter.ErrorLine = line;
            ScrollTo(line);
            Rehighlight();
        }
        public void ClearErrorLine() { if (errorLine < 0) return; errorLine = -1; gutter.ErrorLine = -1; Rehighlight(); }
    }
}
