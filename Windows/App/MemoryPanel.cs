using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using TinyCodeLab.Interp;

namespace TinyCodeLab
{
    /// <summary>Draws the call stack (left) and the heap (right) with arrows from references to objects.</summary>
    sealed class MemoryPanel : ScrollableControl
    {
        MemSnapshot snapshot;
        Dictionary<string, MemValue> previous = new Dictionary<string, MemValue>();
        HashSet<int> previousHeap = new HashSet<int>();
        HashSet<string> changed = new HashSet<string>();
        HashSet<int> newHeap = new HashSet<int>();

        sealed class Box
        {
            public Rectangle Rect; public string Title; public Color Tint; public List<MemVar> Rows;
            public int? HeapId; public bool Emphasize; public string EmptyText;
        }
        List<Box> stackBoxes = new List<Box>(), staticBoxes = new List<Box>(), heapBoxes = new List<Box>();
        int? staticHeaderY;
        int heapX, colW = 200;
        const int Pad = 12, HeaderH = 24, TitleH = 26, RowH = 24, GapY = 12, GapX = 52;

        float fontSize = 10f;
        static readonly Color Canvas = Color.FromArgb(246, 246, 247);
        static readonly Color ChangedBg = Color.FromArgb(255, 237, 140);
        static readonly Color ArrowColor = Color.FromArgb(90, 64, 190);
        static readonly Color Sep = Color.FromArgb(215, 215, 218);

        public MemoryPanel()
        {
            DoubleBuffered = true;
            AutoScroll = true;
            BackColor = Canvas;
            ResizeRedraw = true;
        }

        bool isJava;
        public bool IsJava { get { return isJava; } set { isJava = value; Relayout(); Invalidate(); } }

        /// <summary>Types are stored C#-style; Java shows String / boolean.</summary>
        string TypeLabel(string t)
        {
            if (!isJava) return t;
            int b = t.IndexOf('[');
            string bse = b >= 0 ? t.Substring(0, b) : t;
            string rest = b >= 0 ? t.Substring(b) : "";
            if (bse == "string") bse = "String"; else if (bse == "bool") bse = "boolean";
            return bse + rest;
        }

        public float FontSize { get { return fontSize; } set { fontSize = value; Invalidate(); } }

        public void Reset()
        {
            snapshot = null; previous = new Dictionary<string, MemValue>(); previousHeap = new HashSet<int>();
            changed = new HashSet<string>(); newHeap = new HashSet<int>();
            Relayout(); Invalidate();
        }

        static bool Same(MemValue a, MemValue b) { return a != null && b != null && a.SameAs(b); }

        public void UpdateSnapshot(MemSnapshot snap, bool highlight = true)
        {
            var cur = new Dictionary<string, MemValue>();
            foreach (var f in snap.Frames) foreach (var v in f.Vars) cur[v.Key] = v.Value;
            foreach (var f in snap.Statics) foreach (var v in f.Vars) cur[v.Key] = v.Value;
            foreach (var h in snap.Heap) foreach (var v in h.Rows) cur[v.Key] = v.Value;
            changed = new HashSet<string>();
            if (highlight)
                foreach (var kv in cur)
                {
                    MemValue old;
                    if (!previous.TryGetValue(kv.Key, out old) || !Same(old, kv.Value)) changed.Add(kv.Key);
                }
            var ids = new HashSet<int>(snap.Heap.Select(h => h.Id));
            newHeap = (previous.Count == 0 || !highlight) ? new HashSet<int>() : new HashSet<int>(ids.Where(i => !previousHeap.Contains(i)));
            previous = cur; previousHeap = ids; snapshot = snap;
            Relayout(); Invalidate();
        }

        static int BoxHeight(int rows) { return TitleH + Math.Max(rows, 1) * RowH + 4; }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }

        void Relayout()
        {
            int avail = Math.Max(ClientSize.Width, 420);
            colW = Math.Min(300, Math.Max(150, (avail - 2 * Pad - GapX) / 2));
            int stackX = Pad;
            heapX = Pad + colW + GapX;
            stackBoxes = new List<Box>(); staticBoxes = new List<Box>(); heapBoxes = new List<Box>();
            staticHeaderY = null;
            int y = Pad + HeaderH;
            if (snapshot != null)
            {
                for (int i = snapshot.Frames.Count - 1; i >= 0; i--)
                {
                    var f = snapshot.Frames[i];
                    int h = BoxHeight(f.Vars.Count);
                    bool top = i == snapshot.Frames.Count - 1;
                    stackBoxes.Add(new Box { Rect = new Rectangle(stackX, y, colW, h), Title = f.Title,
                        Tint = Color.FromArgb(top ? 100 : 55, 10, 110, 255), Rows = f.Vars, Emphasize = top,
                        EmptyText = f.Vars.Count == 0 ? "(אין משתנים)" : null });
                    y += h + GapY;
                }
                if (snapshot.Statics.Count > 0)
                {
                    y += 6; staticHeaderY = y; y += HeaderH;
                    foreach (var f in snapshot.Statics)
                    {
                        int h = BoxHeight(f.Vars.Count);
                        staticBoxes.Add(new Box { Rect = new Rectangle(stackX, y, colW, h), Title = f.Title, Tint = Color.FromArgb(60, 140, 140, 140), Rows = f.Vars });
                        y += h + GapY;
                    }
                }
            }
            int hy = Pad + HeaderH;
            if (snapshot != null)
            {
                foreach (var o in snapshot.Heap)
                {
                    int h = BoxHeight(o.Rows.Count);
                    var baseColor = o.Kind == HeapKind.Array ? Color.FromArgb(255, 149, 0) : Color.FromArgb(52, 199, 89);
                    int alpha = newHeap.Contains(o.Id) ? 115 : 50;
                    heapBoxes.Add(new Box { Rect = new Rectangle(heapX, hy, colW, h), Title = TypeLabel(o.Title) + "   #" + o.Id,
                        Tint = Color.FromArgb(alpha, baseColor), Rows = o.Rows, HeapId = o.Id,
                        EmptyText = o.Rows.Count == 0 ? (o.Kind == HeapKind.Random ? "(מחולל מספרים)" : "(ריק)") : null });
                    hy += h + GapY;
                }
            }
            AutoScrollMinSize = new Size(heapX + colW + Pad, Math.Max(y, hy) + Pad);
        }

        static Color Over(Color tint, Color back)
        {
            float a = tint.A / 255f;
            return Color.FromArgb((int)(tint.R * a + back.R * (1 - a)), (int)(tint.G * a + back.G * (1 - a)), (int)(tint.B * a + back.B * (1 - a)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Canvas);
            g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);
            using (var hf = new Font("Segoe UI", 9.5f, FontStyle.Bold))
            using (var hb = new SolidBrush(Color.Gray))
            {
                g.DrawString("מחסנית (Stack)", hf, hb, Pad, Pad + 3);
                g.DrawString("ערימה (Heap)", hf, hb, heapX, Pad + 3);
                if (staticHeaderY.HasValue) g.DrawString("משתנים סטטיים", hf, hb, Pad, staticHeaderY.Value + 3);
            }
            if (snapshot == null)
            {
                using (var f = new Font("Segoe UI", 10.5f))
                    g.DrawString("לחץ על \"הרץ בשלבים\" כדי לראות איך המחסנית והערימה משתנות\nבכל צעד של התוכנית", f, Brushes.Gray,
                        new RectangleF(Pad, Pad + 60, Math.Max(ClientSize.Width - 2 * Pad, 100), 60));
                return;
            }
            if (heapBoxes.Count == 0)
                using (var f = new Font("Segoe UI", 9.5f))
                    g.DrawString("(אין אובייקטים בערימה)", f, Brushes.Gray, heapX, Pad + HeaderH + 4);

            var heapRects = new Dictionary<int, Rectangle>();
            foreach (var b in heapBoxes) if (b.HeapId.HasValue) heapRects[b.HeapId.Value] = b.Rect;
            var arrows = new List<KeyValuePair<Point, int>>();
            foreach (var b in stackBoxes.Concat(staticBoxes).Concat(heapBoxes)) DrawBox(g, b, arrows);
            foreach (var a in arrows)
            {
                Rectangle r;
                if (heapRects.TryGetValue(a.Value, out r)) DrawArrow(g, a.Key, r);
            }
            string stepText = snapshot.Note ?? "צעד " + snapshot.Step;
            using (var f = new Font("Segoe UI", 8.5f))
            {
                var sz = g.MeasureString(stepText, f);
                g.DrawString(stepText, f, Brushes.Gray, Math.Max(ClientSize.Width - sz.Width - 10, heapX), Pad + 4);
            }
        }

        static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void DrawBox(Graphics g, Box b, List<KeyValuePair<Point, int>> arrows)
        {
            var r = b.Rect;
            using (var path = Round(r, 7))
            {
                g.FillPath(Brushes.White, path);
                var oldClip = g.Clip;
                g.SetClip(path, CombineMode.Intersect);
                using (var tb = new SolidBrush(Over(b.Tint, Color.White))) g.FillRectangle(tb, r.X, r.Y, r.Width, TitleH);
                for (int i = 0; i < b.Rows.Count; i++)
                    if (changed.Contains(b.Rows[i].Key))
                        using (var cb = new SolidBrush(ChangedBg)) g.FillRectangle(cb, r.X, r.Y + TitleH + i * RowH, r.Width, RowH);
                using (var sp = new Pen(Sep))
                    for (int i = 1; i <= b.Rows.Count; i++) g.DrawLine(sp, r.X, r.Y + TitleH + i * RowH, r.Right, r.Y + TitleH + i * RowH);
                g.Clip = oldClip;
                using (var pen = new Pen(b.Emphasize ? Color.RoyalBlue : Sep, b.Emphasize ? 1.5f : 1f)) g.DrawPath(pen, path);
            }
            var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            using (var tf = new Font("Consolas", fontSize, FontStyle.Bold))
                g.DrawString(isJava && b.Title == "Main()" ? "main()" : b.Title, tf, Brushes.Black, new RectangleF(r.X + 8, r.Y + 4, r.Width - 16, TitleH), fmt);
            if (b.EmptyText != null && b.Rows.Count == 0)
            {
                using (var f = new Font("Segoe UI", 8.5f))
                    g.DrawString(b.EmptyText, f, Brushes.Gray, new RectangleF(r.X + 8, r.Y + TitleH + 5, r.Width - 16, RowH), fmt);
                return;
            }
            using (var mono = new Font("Consolas", fontSize))
            using (var nameF = new Font("Consolas", fontSize, FontStyle.Bold))
            using (var typeF = new Font("Segoe UI", fontSize - 1f))
            using (var argb = new SolidBrush(ArrowColor))
            {
                for (int i = 0; i < b.Rows.Count; i++)
                {
                    var v = b.Rows[i];
                    int ry = r.Y + TitleH + i * RowH;
                    int textY = ry + 4;
                    int leftW = (int)((r.Width - 16) * 0.5);
                    float x = r.X + 8;
                    if (!string.IsNullOrEmpty(v.Type))
                    {
                        g.DrawString(TypeLabel(v.Type) + " ", typeF, Brushes.Gray, x, textY);
                        x += g.MeasureString(TypeLabel(v.Type) + " ", typeF).Width - 4;
                    }
                    g.DrawString(v.Name, nameF, Brushes.Black, new RectangleF(x, textY - 1, Math.Max(leftW - (x - r.X - 8), 10), RowH), fmt);
                    var area = new RectangleF(r.X + 8 + leftW, textY - 1, r.Width - 16 - leftW, RowH);
                    switch (v.Value.Kind)
                    {
                        case MemKind.Text:
                        {
                            string t = v.Value.Text;
                            Brush br = t == "null" ? Brushes.Gray : (t.StartsWith("\"") ? Brushes.Firebrick : Brushes.Black);
                            var sz = g.MeasureString(t, mono);
                            float w = Math.Min(sz.Width, area.Width);
                            g.DrawString(t, mono, br, new RectangleF(area.Right - w - 2, area.Y, w + 4, RowH), fmt);
                            break;
                        }
                        case MemKind.Unassigned:
                            g.DrawString("?", mono, Brushes.Gray, area.Right - 14, area.Y);
                            break;
                        case MemKind.Ref:
                        {
                            int cy = ry + RowH / 2, cx = r.Right - 14;
                            g.FillEllipse(argb, cx - 4, cy - 4, 8, 8);
                            string s = "#" + v.Value.RefId;
                            var sz = g.MeasureString(s, mono);
                            g.DrawString(s, mono, argb, cx - 8 - sz.Width, textY - 1);
                            arrows.Add(new KeyValuePair<Point, int>(new Point(cx + 4, cy), v.Value.RefId));
                            break;
                        }
                    }
                }
            }
        }

        static void DrawArrow(Graphics g, Point p, Rectangle target)
        {
            var end = new Point(target.X, target.Y + TitleH / 2);
            float dx = Math.Max(36, Math.Abs(end.X - p.X) * 0.5f);
            using (var pen = new Pen(Color.FromArgb(230, ArrowColor), 1.8f) { StartCap = LineCap.Round })
                g.DrawBezier(pen, p, new PointF(p.X + dx, p.Y), new PointF(end.X - dx, end.Y), end);
            using (var br = new SolidBrush(ArrowColor))
                g.FillPolygon(br, new[] { new Point(end.X, end.Y), new Point(end.X - 9, end.Y - 5), new Point(end.X - 9, end.Y + 5) });
        }
    }
}
