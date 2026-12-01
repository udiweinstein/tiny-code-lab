using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using TinyCodeLab.Interp;

namespace TinyCodeLab
{
    /// <summary>Trace table. A column per variable (grouped by function), a column per condition (True / False)
    /// and the output of the step. One row per executed statement; values are shown AFTER the statement ran.</summary>
    sealed class TracePanel : ScrollableControl
    {
        sealed class VarColumn { public string Group, Name; public int Width = 60; public string Key { get { return Group + "\u0001" + Name; } } }
        sealed class CondColumn { public int Id, Line; public string Kind; public int Width = 70; }
        enum RowKind { Start, Normal, End, Error }
        sealed class Row
        {
            public RowKind Kind; public int? Line; public Dictionary<string, string> Values; public Dictionary<int, bool> Conds;
            public string Output; public HashSet<string> Changed;
        }

        readonly List<VarColumn> varCols = new List<VarColumn>();
        readonly List<string> groupOrder = new List<string>();
        readonly List<CondColumn> condCols = new List<CondColumn>();
        readonly List<Row> rows = new List<Row>();
        string[] lines = new string[0];
        int? lastLine, lastSnapLine;
        bool truncated;
        const int MaxRows = 400;
        int outputW = 120;

        const int GroupH = 26, NameH = 24, RowH = 24, Pad = 8, NumW = 34, LineW = 42, InstrW = 140;
        float fontSize = 10f;

        static readonly Color Canvas = Color.FromArgb(251, 251, 251);
        static readonly Color Stripe = Color.FromArgb(244, 244, 245);
        static readonly Color ChangedBg = Color.FromArgb(255, 237, 140);
        static readonly Color HeadBg = Color.FromArgb(237, 237, 239);
        static readonly Color TrueColor = Color.FromArgb(13, 128, 51);
        static readonly Color FalseColor = Color.FromArgb(199, 38, 38);
        static readonly Color Sep = Color.FromArgb(214, 214, 218);

        public TracePanel()
        {
            DoubleBuffered = true;
            AutoScroll = true;
            BackColor = Canvas;
            ResizeRedraw = true;
        }

        bool isJava;
        public bool IsJava { get { return isJava; } set { isJava = value; Invalidate(); } }

        public float FontSize { get { return fontSize; } set { fontSize = value; Relayout(); Invalidate(); } }

        public void Reset(string[] sourceLines)
        {
            varCols.Clear(); groupOrder.Clear(); condCols.Clear(); rows.Clear();
            lines = sourceLines; lastLine = null; lastSnapLine = null; truncated = false;
            Relayout(); Invalidate();
        }

        public void MarkTruncated() { truncated = true; Relayout(); Invalidate(); }

        static string TextFor(MemValue v, MemSnapshot snap)
        {
            switch (v.Kind)
            {
                case MemKind.Text: return v.Text;
                case MemKind.Unassigned: return "?";
                default:
                {
                    var o = snap.Heap.FirstOrDefault(h => h.Id == v.RefId);
                    if (o == null) return "#" + v.RefId;
                    if (o.Kind == HeapKind.Array)
                    {
                        var shown = o.Rows.Take(8).Select(r => r.Value.Kind == MemKind.Text ? r.Value.Text : r.Value.Kind == MemKind.Ref ? "#" + r.Value.RefId : "?");
                        return "[" + string.Join(", ", shown) + (o.Rows.Count > 8 ? ", …" : "") + "]";
                    }
                    return o.Title + " #" + v.RefId;
                }
            }
        }

        public void Add(MemSnapshot snap)
        {
            bool isEnd = snap.Note != null && snap.Note.Contains("בסוף");
            bool isError = snap.Note != null && snap.Note.Contains("שגיאה");
            if (isEnd && lastSnapLine == snap.Line) return;

            var vals = new Dictionary<string, string>();
            Action<List<MemFrame>> take = frames =>
            {
                foreach (var f in frames)
                    foreach (var v in f.Vars)
                    {
                        if (v.Name == "this" || (v.Name == "args" && f.Title.ToLowerInvariant().StartsWith("main"))) continue;
                        string key = f.Title + "\u0001" + v.Name;
                        if (!varCols.Any(c => c.Key == key))
                        {
                            if (!groupOrder.Contains(f.Title)) groupOrder.Add(f.Title);
                            varCols.Add(new VarColumn { Group = f.Title, Name = v.Name });
                        }
                        vals[key] = TextFor(v.Value, snap);
                    }
            };
            take(snap.Frames); take(snap.Statics);

            var conds = new Dictionary<int, bool>();
            foreach (var c in snap.Conds)
            {
                if (!condCols.Any(x => x.Id == c.Id)) condCols.Add(new CondColumn { Id = c.Id, Line = c.Line, Kind = c.Kind });
                conds[c.Id] = c.Result;
            }

            var changed = new HashSet<string>();
            if (rows.Count > 0)
            {
                var p = rows[rows.Count - 1].Values;
                foreach (var kv in vals) { string old; if (!p.TryGetValue(kv.Key, out old) || old != kv.Value) changed.Add(kv.Key); }
            }
            RowKind kind; int? line = lastLine;
            if (rows.Count == 0) { kind = RowKind.Start; line = null; }
            else if (isError) { kind = RowKind.Error; line = snap.Line; }
            else if (isEnd) { kind = RowKind.End; line = null; }
            else kind = RowKind.Normal;
            rows.Add(new Row { Kind = kind, Line = line, Values = vals, Conds = conds, Output = snap.Output, Changed = changed });
            if (rows.Count > MaxRows) rows.RemoveAt(0);
            lastLine = snap.Line; lastSnapLine = snap.Line;
            Relayout(); Invalidate();
            ScrollToLatest();
        }

        void ScrollToLatest()
        {
            int y = GroupH + NameH + rows.Count * RowH;
            AutoScrollPosition = new Point(-AutoScrollPosition.X, Math.Max(0, y - ClientSize.Height + 30));
        }

        string ConditionTitle(CondColumn c)
        {
            if (c.Line < 1 || c.Line > lines.Length) return "תנאי (שורה " + c.Line + ")";
            string src = lines[c.Line - 1];
            if (c.Kind == "?:")
            {
                int q = src.IndexOf('?');
                if (q < 0) return "?:";
                string left = src.Substring(0, q);
                int cut = 0;
                for (int i = 0; i < left.Length; i++)
                {
                    if (left[i] != '=') continue;
                    char prev = i > 0 ? left[i - 1] : ' ', next = i + 1 < left.Length ? left[i + 1] : ' ';
                    if ("=<>!+-*/%".IndexOf(prev) < 0 && next != '=') cut = i + 1;
                }
                string s = left.Substring(cut).Trim();
                if (s.StartsWith("return ")) s = s.Substring(7);
                return s.Length == 0 ? "?:" : s;
            }
            string keyword = c.Kind == "do" ? "while" : c.Kind;
            var m = Regex.Match(src, @"\b" + keyword + @"\s*\(");
            if (!m.Success) return "תנאי (שורה " + c.Line + ")";
            int depth = 0; var content = new System.Text.StringBuilder(); bool started = false;
            for (int i = m.Index + m.Length - 1; i < src.Length; i++)
            {
                char ch = src[i];
                if (ch == '(') { depth++; if (depth == 1) { started = true; continue; } }
                if (ch == ')') { depth--; if (depth == 0) break; }
                if (started) content.Append(ch);
            }
            if (c.Kind == "for")
            {
                var parts = new List<string> { "" };
                int d = 0;
                foreach (char ch in content.ToString())
                {
                    if ("([{".IndexOf(ch) >= 0) d++; else if (")]}".IndexOf(ch) >= 0) d--;
                    if (ch == ';' && d == 0) parts.Add(""); else parts[parts.Count - 1] += ch;
                }
                string cond = parts.Count > 1 ? parts[1].Trim() : "";
                return cond.Length == 0 ? "true" : cond;
            }
            return content.ToString().Trim();
        }

        List<VarColumn> OrderedVarColumns()
        {
            return varCols.Select((c, i) => new { c, i })
                .OrderBy(x => { int g = groupOrder.IndexOf(x.c.Group); return g < 0 ? 0 : g; }).ThenBy(x => x.i)
                .Select(x => x.c).ToList();
        }

        static int Measure(string s, Font f) { return TextRenderer.MeasureText(s, f, new Size(2000, 40), TextFormatFlags.NoPadding).Width; }

        void Relayout()
        {
            using (var mono = new Font("Consolas", fontSize))
            using (var bold = new Font("Consolas", fontSize, FontStyle.Bold))
            {
                foreach (var c in varCols)
                {
                    int w = Measure(c.Name, bold) + 20;
                    foreach (var r in rows) { string v; if (r.Values.TryGetValue(c.Key, out v)) w = Math.Max(w, Measure(v, mono) + 18); }
                    c.Width = Math.Min(200, Math.Max(50, w - 2));
                }
                foreach (var c in condCols) c.Width = Math.Min(160, Math.Max(66, Measure(ConditionTitle(c), bold) + 18));
                int ow = Measure("פלט", bold) + 24;
                foreach (var r in rows) if (!string.IsNullOrEmpty(r.Output)) ow = Math.Max(ow, Measure(Disp(r.Output), mono) + 18);
                outputW = Math.Min(260, Math.Max(96, ow));
            }
            int total = Pad + NumW + LineW + InstrW + outputW;
            foreach (var c in varCols) total += c.Width;
            foreach (var c in condCols) total += c.Width;
            int h = GroupH + NameH + rows.Count * RowH + (truncated ? 28 : 0) + 20;
            AutoScrollMinSize = new Size(total + Pad, h);
        }

        static string Disp(string o) { return o.Replace("\n", "↵"); }

        static void Put(Graphics g, string s, Font f, Color c, float x, float y, float w, StringAlignment align = StringAlignment.Near)
        {
            using (var br = new SolidBrush(c))
            using (var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, Alignment = align })
                g.DrawString(s, f, br, new RectangleF(x, y, Math.Max(w, 1), 20), fmt);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Canvas);
            if (rows.Count == 0)
            {
                using (var f = new Font("Segoe UI", 10.5f))
                    g.DrawString("טבלת מעקב: שורה לכל פקודה שבוצעה, עם עמודה לכל משתנה, לכל תנאי (True / False) ולפלט.\nלחץ על \"הרץ\" או \"הרץ בשלבים\" כדי למלא אותה.",
                        f, Brushes.Gray, new RectangleF(14, 60, Math.Max(ClientSize.Width - 28, 100), 70));
                return;
            }
            var vcols = OrderedVarColumns();
            using (var mono = new Font("Consolas", fontSize))
            using (var monoBold = new Font("Consolas", fontSize, FontStyle.Bold))
            using (var small = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (var medium = new Font("Segoe UI", 9.5f, FontStyle.Bold))
            using (var sepPen = new Pen(Sep))
            {
                int leftW = Pad + NumW + LineW + InstrW;
                var vx = new List<int>(); int x = leftW;
                foreach (var c in vcols) { vx.Add(x); x += c.Width; }
                int condStart = x;
                var cx = new List<int>();
                foreach (var c in condCols) { cx.Add(x); x += c.Width; }
                int outX = x, tableRight = outX + outputW;

                g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);
                int firstY = GroupH + NameH;
                var clip = e.ClipRectangle; clip.Offset(-AutoScrollPosition.X, -AutoScrollPosition.Y);
                for (int i = 0; i < rows.Count; i++)
                {
                    var r = rows[i];
                    int y = firstY + i * RowH;
                    if (y + RowH < clip.Top || y > clip.Bottom) continue;
                    using (var bg = new SolidBrush(i % 2 == 0 ? Color.White : Stripe)) g.FillRectangle(bg, Pad, y, tableRight - Pad, RowH);
                    for (int ci = 0; ci < vcols.Count; ci++)
                        if (r.Changed.Contains(vcols[ci].Key))
                            using (var cb = new SolidBrush(ChangedBg)) g.FillRectangle(cb, vx[ci], y, vcols[ci].Width, RowH);
                    float ty = y + 4;
                    Put(g, (i + 1).ToString(), mono, Color.Gray, Pad + 2, ty, NumW - 8, StringAlignment.Far);
                    switch (r.Kind)
                    {
                        case RowKind.Start: Put(g, "התחלה", medium, Color.Gray, Pad + NumW + 6, ty, LineW + InstrW - 10); break;
                        case RowKind.End: Put(g, "■ סוף התוכנית", medium, Color.SeaGreen, Pad + NumW + 6, ty, LineW + InstrW - 10); break;
                        default:
                            if (r.Line.HasValue)
                            {
                                int ln = r.Line.Value;
                                bool err = r.Kind == RowKind.Error;
                                Put(g, (err ? "⚠ " : "") + ln, mono, err ? Color.Firebrick : Color.Gray, Pad + NumW + 2, ty, LineW - 8, StringAlignment.Far);
                                if (ln >= 1 && ln <= lines.Length)
                                {
                                    string src = lines[ln - 1].Trim();
                                    Put(g, err ? "שגיאה כאן: " + src : src, mono, err ? Color.Firebrick : Color.Black, Pad + NumW + LineW + 4, ty, InstrW - 10);
                                }
                            }
                            break;
                    }
                    for (int ci = 0; ci < vcols.Count; ci++)
                    {
                        string v;
                        if (!r.Values.TryGetValue(vcols[ci].Key, out v)) continue;
                        Color col = v == "null" ? Color.Gray : (v.StartsWith("\"") ? Color.Firebrick : Color.Black);
                        Put(g, v, r.Changed.Contains(vcols[ci].Key) ? monoBold : mono, col, vx[ci] + 4, ty, vcols[ci].Width - 8);
                    }
                    for (int ci = 0; ci < condCols.Count; ci++)
                    {
                        bool res;
                        if (!r.Conds.TryGetValue(condCols[ci].Id, out res)) continue;
                        var c = res ? TrueColor : FalseColor;
                        using (var cb = new SolidBrush(Color.FromArgb(36, c))) g.FillRectangle(cb, cx[ci], y, condCols[ci].Width, RowH);
                        Put(g, res ? "True" : "False", monoBold, c, cx[ci], ty, condCols[ci].Width, StringAlignment.Center);
                    }
                    if (!string.IsNullOrEmpty(r.Output)) Put(g, Disp(r.Output), mono, Color.Black, outX + 4, ty, outputW - 8);
                    if (i == rows.Count - 1) g.FillRectangle(Brushes.RoyalBlue, Pad, y, 3, RowH);
                }
                if (truncated)
                    using (var f = new Font("Segoe UI", 9f))
                        g.DrawString("… הטבלה נעצרה אחרי " + rows.Count + " צעדים. השתמש ב\"הרץ בשלבים\" כדי לראות כל צעד.", f, Brushes.DimGray, Pad + 6, firstY + rows.Count * RowH + 6);

                int gridBottom = firstY + rows.Count * RowH;
                Action<int> vline = vx0 => g.DrawLine(sepPen, vx0, GroupH, vx0, gridBottom);
                vline(Pad + NumW); vline(Pad + NumW + LineW); vline(leftW);
                for (int ci = 0; ci < vcols.Count; ci++) vline(vx[ci] + vcols[ci].Width);
                if (condCols.Count > 0) vline(condStart);
                for (int ci = 0; ci < condCols.Count; ci++) vline(cx[ci] + condCols[ci].Width);
                vline(outX);

                // sticky header
                g.ResetTransform();
                g.TranslateTransform(AutoScrollPosition.X, 0);
                using (var hb = new SolidBrush(HeadBg)) g.FillRectangle(hb, Pad, 0, tableRight - Pad, GroupH + NameH);
                Put(g, "#", small, Color.Gray, Pad + 2, GroupH + 5, NumW - 8, StringAlignment.Far);
                Put(g, "שורה", small, Color.Gray, Pad + NumW + 2, GroupH + 5, LineW - 8, StringAlignment.Far);
                Put(g, "הפקודה שבוצעה", small, Color.Gray, Pad + NumW + LineW + 6, GroupH + 5, InstrW - 10);
                int gi = 0;
                while (gi < vcols.Count)
                {
                    string grp = vcols[gi].Group; int gj = gi, w = 0;
                    while (gj < vcols.Count && vcols[gj].Group == grp) { w += vcols[gj].Width; gj++; }
                    using (var gb = new SolidBrush(Color.FromArgb(60, 10, 110, 255))) g.FillRectangle(gb, vx[gi], 0, w, GroupH);
                    Put(g, isJava && grp == "Main()" ? "main()" : grp, small, Color.Black, vx[gi] + 6, 6, w - 10);
                    gi = gj;
                }
                for (int ci = 0; ci < vcols.Count; ci++) Put(g, vcols[ci].Name, monoBold, Color.Black, vx[ci] + 4, GroupH + 3, vcols[ci].Width - 8);
                if (condCols.Count > 0)
                {
                    using (var ob = new SolidBrush(Color.FromArgb(70, 255, 149, 0))) g.FillRectangle(ob, condStart, 0, outX - condStart, GroupH);
                    Put(g, "תנאים", small, Color.Black, condStart + 6, 6, outX - condStart - 10);
                    for (int ci = 0; ci < condCols.Count; ci++) Put(g, ConditionTitle(condCols[ci]), monoBold, Color.Black, cx[ci] + 4, GroupH + 3, condCols[ci].Width - 8);
                }
                using (var gb = new SolidBrush(Color.FromArgb(70, 52, 199, 89))) g.FillRectangle(gb, outX, 0, outputW, GroupH);
                Put(g, "פלט", small, Color.Black, outX + 6, 6, outputW - 10);
                Put(g, "פלט של הפקודה", small, Color.Gray, outX + 6, GroupH + 5, outputW - 10);
                g.DrawLine(sepPen, Pad, GroupH + NameH, tableRight, GroupH + NameH);
            }
        }

        protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }
    }
}
