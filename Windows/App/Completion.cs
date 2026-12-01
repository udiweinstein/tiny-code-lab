using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TinyCodeLab.Interp;

namespace TinyCodeLab
{
    /// <summary>A popup that never takes the keyboard focus from the editor.</summary>
    sealed class PopupForm : Form
    {
        public readonly ListBox List = new ListBox();
        public Action<int> ItemClicked;
        public PopupForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(200, 200, 205);
            Padding = new Padding(1);
            List.Dock = DockStyle.Fill;
            List.BorderStyle = BorderStyle.None;
            List.DrawMode = DrawMode.OwnerDrawFixed;
            List.ItemHeight = 22;
            List.IntegralHeight = false;
            List.DrawItem += DrawRow;
            List.MouseDown += (s, e) =>
            {
                int i = List.IndexFromPoint(e.Location);
                if (i >= 0) { List.SelectedIndex = i; if (ItemClicked != null) ItemClicked(i); }
            };
            Controls.Add(List);
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x00000080;   // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return cp;
            }
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) { m.Result = (IntPtr)3; return; }   // WM_MOUSEACTIVATE -> MA_NOACTIVATE
            base.WndProc(ref m);
        }

        static Color BadgeColor(CKind k, out string letter)
        {
            switch (k)
            {
                case CKind.Keyword: letter = "K"; return Color.FromArgb(175, 82, 222);
                case CKind.Type: letter = "T"; return Color.FromArgb(10, 110, 255);
                case CKind.Class: letter = "C"; return Color.FromArgb(48, 176, 199);
                case CKind.Method: letter = "M"; return Color.FromArgb(255, 45, 85);
                case CKind.Property: letter = "P"; return Color.FromArgb(255, 149, 0);
                case CKind.Variable: letter = "V"; return Color.FromArgb(88, 86, 214);
                default: letter = "S"; return Color.FromArgb(52, 199, 89);
            }
        }

        void DrawRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var item = (CItem)List.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using (var bg = new SolidBrush(sel ? Color.FromArgb(10, 110, 255) : Color.White)) g.FillRectangle(bg, e.Bounds);
            string letter;
            var color = BadgeColor(item.Kind, out letter);
            var badge = new Rectangle(e.Bounds.X + 6, e.Bounds.Y + 3, 16, 16);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var bb = new SolidBrush(sel ? Color.FromArgb(230, 255, 255, 255) : color)) g.FillRectangle(bb, badge);
            using (var f = new Font("Segoe UI", 8f, FontStyle.Bold))
            using (var lb = new SolidBrush(sel ? color : Color.White))
            {
                var sz = g.MeasureString(letter, f);
                g.DrawString(letter, f, lb, badge.X + (16 - sz.Width) / 2 + 0.5f, badge.Y + (16 - sz.Height) / 2 + 0.5f);
            }
            using (var f = new Font("Consolas", 10.5f))
            using (var tb = new SolidBrush(sel ? Color.White : Color.Black))
            {
                g.DrawString(item.Text, f, tb, e.Bounds.X + 28, e.Bounds.Y + 2);
                float mw = g.MeasureString(item.Text, f).Width;
                using (var df = new Font("Segoe UI", 8.5f))
                using (var db = new SolidBrush(sel ? Color.FromArgb(225, 255, 255, 255) : Color.Gray))
                {
                    var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, Alignment = StringAlignment.Far };
                    float x = e.Bounds.X + 28 + mw + 10;
                    g.DrawString(item.Detail, df, db, new RectangleF(x, e.Bounds.Y + 4, Math.Max(e.Bounds.Right - x - 6, 10), 18), fmt);
                }
            }
        }
    }

    sealed class CompletionController
    {
        readonly CodeBox box;
        readonly PopupForm popup = new PopupForm();
        readonly CompletionEngine engine = new CompletionEngine();
        List<CItem> items = new List<CItem>();
        int wordStart;
        const int RowH = 22, PanelW = 380;

        public bool Enabled = true;
        public bool IsJava { get { return engine.IsJava; } set { engine.IsJava = value; } }
        public bool Visible { get { return popup.Visible; } }

        public CompletionController(CodeBox b)
        {
            box = b;
            popup.ItemClicked = i => Accept();
        }

        /// <summary>Called after the user typed a character (the character is already in the text).</summary>
        public void AfterTyping(char c)
        {
            if (c == '.' || CompletionEngine.IsIdentChar(c)) Update(false); else Hide();
        }

        public void Hide() { if (popup.Visible) popup.Hide(); }
        public void SetEnabled(bool on) { Enabled = on; if (!on) Hide(); }

        public void Update(bool force)
        {
            if (!Enabled || box.ReadOnly || box.SelectionLength != 0) { Hide(); return; }
            int start;
            var list = engine.Suggest(box.Text, box.SelectionStart, force, out start);
            if (list == null) { Hide(); return; }
            items = list;
            wordStart = start;
            popup.List.BeginUpdate();
            popup.List.Items.Clear();
            foreach (var it in items) popup.List.Items.Add(it);
            popup.List.EndUpdate();
            popup.List.SelectedIndex = 0;
            Position(start);
        }

        void Position(int start)
        {
            int rows = Math.Min(items.Count, 10);
            int h = rows * RowH + 2;
            var pt = box.GetPositionFromCharIndex(Math.Min(start, box.TextLength));
            var screenPt = box.PointToScreen(new Point(pt.X, pt.Y + box.Font.Height + 4));
            var area = Screen.FromControl(box).WorkingArea;
            int x = Math.Min(screenPt.X, area.Right - PanelW);
            int y = screenPt.Y;
            if (y + h > area.Bottom) y = box.PointToScreen(new Point(0, pt.Y)).Y - h - 2;
            popup.Bounds = new Rectangle(x, y, PanelW, h);
            if (!popup.Visible) popup.Show(box.FindForm());
            popup.List.TopIndex = 0;
        }

        public void Move(int delta)
        {
            if (items.Count == 0) return;
            popup.List.SelectedIndex = Math.Max(0, Math.Min(items.Count - 1, popup.List.SelectedIndex + delta));
        }

        public void Accept()
        {
            int i = popup.List.SelectedIndex;
            if (i < 0 || i >= items.Count) { Hide(); return; }
            var item = items[i];
            int caret = box.SelectionStart;
            int len = Math.Max(0, caret - wordStart);
            Hide();
            box.Focus();
            box.Select(wordStart, len);
            box.SelectedText = item.Text;
            if (item.Kind == CKind.Snippet) box.ExpandSnippetPublic();
        }
    }
}
