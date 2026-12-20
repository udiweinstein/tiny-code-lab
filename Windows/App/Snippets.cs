using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace TinyCodeLab
{
    /// <summary>The table editor window for the ready-made code list.</summary>
    sealed class SnippetEditorForm : Form
    {
        public List<SnippetRecord> Records;
        public Action<List<SnippetRecord>> Changed;
        public Action<SnippetRecord> Try;
        readonly DataGridView grid = new DataGridView();
        readonly TextBox code = new TextBox();
        bool loading;

        public SnippetEditorForm(List<SnippetRecord> records)
        {
            Records = records;
            Text = "עריכת קוד מוכן";
            Size = new Size(980, 520);
            MinimumSize = new Size(700, 380);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            Font = new Font("Segoe UI", 9.5f);

            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.RowHeadersVisible = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.BackgroundColor = Color.White;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "מוצג", Name = "show", FillWeight = 12 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "שם", Name = "name", FillWeight = 50 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "תווית (על הכפתור)", Name = "label", FillWeight = 30 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "פקודה (+TAB)", Name = "command", FillWeight = 20 });
            grid.CellValueChanged += OnCell;
            grid.CurrentCellDirtyStateChanged += (s, e) => { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.SelectionChanged += (s, e) => LoadSelected();

            code.Multiline = true;
            code.AcceptsReturn = true;
            code.AcceptsTab = true;
            code.ScrollBars = ScrollBars.Both;
            code.WordWrap = false;
            code.Font = new Font("Consolas", 11f);
            code.TextChanged += (s, e) =>
            {
                if (loading || Selected < 0) return;
                Records[Selected].Text = code.Text.Replace("\r\n", "\n");
                Records[Selected].Builtin = null;
                Save();
            };

            var label = new Label { Text = "הטקסט שיוכנס לקוד  (הסימן ¦ מציין איפה יעמוד הסמן אחרי ההכנסה)", AutoSize = true, ForeColor = Color.DimGray };
            var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 400 };
            Controls.Add(split);

            var leftButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 74, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Padding = new Padding(2) };
            Func<string, EventHandler, Button> btn = (t, h) => { var b = new Button { Text = t, AutoSize = true, Margin = new Padding(3) }; b.Click += h; leftButtons.Controls.Add(b); return b; };
            btn("＋ הוסף", (s, e) => Add());
            btn("－ מחק", (s, e) => Delete());
            btn("↑", (s, e) => MoveRow(-1));
            btn("↓", (s, e) => MoveRow(1));
            btn("החזר ברירת מחדל", (s, e) => Restore());
            btn("ייצוא לקובץ…", (s, e) => Export());
            btn("ייבוא מקובץ…", (s, e) => Import());
            split.Panel1.Controls.Add(grid);
            grid.Dock = DockStyle.Fill;
            split.Panel1.Controls.Add(leftButtons);

            var tryBtn = new Button { Text = "▶ נסה בעורך", AutoSize = true, Dock = DockStyle.Bottom };
            tryBtn.Click += (s, e) => { if (Selected >= 0 && Try != null) Try(Records[Selected]); };
            code.Dock = DockStyle.Fill;
            split.Panel2.Controls.Add(code);
            split.Panel2.Controls.Add(tryBtn);
            label.Dock = DockStyle.Top;
            label.Padding = new Padding(0, 6, 0, 6);
            split.Panel2.Controls.Add(label);
            label.BringToFront(); // keep order: label top, code fill, button bottom
            code.BringToFront();

            FillGrid();
            FormClosing += (s, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };
        }

        int Selected { get { return grid.CurrentRow == null ? -1 : grid.CurrentRow.Index; } }

        void Save() { if (Changed != null) Changed(Records); }

        public void Reload(List<SnippetRecord> records) { Records = records; FillGrid(); }

        void FillGrid()
        {
            loading = true;
            grid.Rows.Clear();
            foreach (var r in Records) grid.Rows.Add(r.Enabled, r.Name, r.Label, r.Command ?? "");
            loading = false;
            if (grid.Rows.Count > 0) grid.CurrentCell = grid.Rows[0].Cells[1];
            LoadSelected();
        }

        void LoadSelected()
        {
            loading = true;
            int i = Selected;
            if (i >= 0 && i < Records.Count) { code.Text = Records[i].Text.Replace("\n", "\r\n"); code.Enabled = true; }
            else { code.Text = ""; code.Enabled = false; }
            loading = false;
        }

        void OnCell(object sender, DataGridViewCellEventArgs e)
        {
            if (loading || e.RowIndex < 0 || e.RowIndex >= Records.Count) return;
            var r = Records[e.RowIndex];
            var row = grid.Rows[e.RowIndex];
            r.Enabled = row.Cells[0].Value is bool && (bool)row.Cells[0].Value;
            r.Name = Convert.ToString(row.Cells[1].Value) ?? "";
            r.Label = Convert.ToString(row.Cells[2].Value) ?? "";
            string cmd = (Convert.ToString(row.Cells[3].Value) ?? "").Trim();
            r.Command = cmd.Length == 0 ? null : cmd;
            Save();
        }

        void Add()
        {
            Records.Add(new SnippetRecord { Name = "קטע חדש", Label = "חדש", Text = "" });
            Save();
            FillGrid();
            grid.CurrentCell = grid.Rows[Records.Count - 1].Cells[1];
            grid.BeginEdit(true);
        }

        void Delete()
        {
            int i = Selected;
            if (i < 0) return;
            Records.RemoveAt(i);
            Save();
            FillGrid();
            if (Records.Count > 0) grid.CurrentCell = grid.Rows[Math.Min(i, Records.Count - 1)].Cells[1];
        }

        void MoveRow(int d)
        {
            int i = Selected;
            if (i < 0 || i + d < 0 || i + d >= Records.Count) return;
            var t = Records[i]; Records[i] = Records[i + d]; Records[i + d] = t;
            Save();
            FillGrid();
            grid.CurrentCell = grid.Rows[i + d].Cells[1];
        }

        void Restore()
        {
            var have = new HashSet<string>(Records.Where(r => r.Builtin != null).Select(r => r.Builtin));
            var missing = SnippetStore.Defaults().Where(d => d.Builtin != null && !have.Contains(d.Builtin)).ToList();
            if (missing.Count == 0)
            {
                MessageBox.Show(this, "קטע מקורי שערכת את הטקסט שלו נחשב קטע שלך. כדי לקבל שוב את המקורי, מחק את הקטע ולחץ שוב.",
                    "כל הקטעים המקוריים כבר ברשימה");
                return;
            }
            Records.InsertRange(0, missing);
            Save();
            FillGrid();
        }

        void Export()
        {
            using (var dlg = new SaveFileDialog { Filter = "JSON|*.json", FileName = "קוד מוכן.json" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { File.WriteAllText(dlg.FileName, new JavaScriptSerializer().Serialize(Records)); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "הייצוא נכשל"); }
            }
        }

        void Import()
        {
            using (var dlg = new OpenFileDialog { Filter = "JSON|*.json" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                List<SnippetRecord> list;
                try { list = new JavaScriptSerializer().Deserialize<List<SnippetRecord>>(File.ReadAllText(dlg.FileName)); }
                catch { list = null; }
                if (list == null) { MessageBox.Show(this, "הקובץ אינו רשימת קוד מוכן תקינה.", "הייבוא נכשל"); return; }
                foreach (var r in list) r.Id = Guid.NewGuid().ToString();
                var res = MessageBox.Show(this, "לייבא " + list.Count + " קטעים.\nכן = הוסף לסוף הרשימה הקיימת\nלא = החלף את הרשימה כולה",
                    "ייבוא", MessageBoxButtons.YesNoCancel);
                if (res == DialogResult.Yes) Records.AddRange(list);
                else if (res == DialogResult.No) Records = list;
                else return;
                Save();
                FillGrid();
            }
        }
    }
}
