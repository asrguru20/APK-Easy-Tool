using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace APKEasyTool
{
    // Search, highlight and replace in the translation table.
    public partial class TranslateForm
    {
        readonly TextBox replaceBox = new TextBox();
        readonly CheckBox wholeWordChk = new CheckBox();
        readonly Button replaceBtn = new Button();
        readonly Button replaceAllBtn = new Button();
        readonly Button replaceUndoBtn = new Button();
        readonly Label findLbl = new Label();
        readonly Dictionary<string, string[]> lastReplace = new Dictionary<string, string[]>(); // row name -> before, after
        Regex findPattern;
        static readonly Color FoundColor = Color.FromArgb(255, 221, 87);

        Control BuildReplaceRow(ToolTip tip)
        {
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 4) };
            replaceBox.Width = S(220);
            wholeWordChk.Text = "Whole words";
            wholeWordChk.AutoSize = true;
            wholeWordChk.Anchor = AnchorStyles.Left;
            wholeWordChk.CheckedChanged += (s, e) => ApplyFilter();
            tip.SetToolTip(wholeWordChk, "Don't count the word when it is only a part of a longer word.");
            replaceBtn.Text = "Replace";
            replaceBtn.Click += (s, e) => ReplaceNext();
            tip.SetToolTip(replaceBtn, "Replaces the next one, from the selected row on. Only translations are changed.");
            replaceAllBtn.Text = "Replace all";
            replaceAllBtn.Click += (s, e) => ReplaceAll();
            tip.SetToolTip(replaceAllBtn, "Replaces it in all translations at once.");
            replaceUndoBtn.Text = "Undo replace";
            replaceUndoBtn.Click += (s, e) => UndoReplace();
            findLbl.AutoSize = true;
            findLbl.Anchor = AnchorStyles.Left;
            findLbl.ForeColor = SystemColors.GrayText;
            row.Controls.Add(Lbl("Find:"));
            row.Controls.Add(searchBox);
            row.Controls.Add(Lbl("Replace with:"));
            row.Controls.Add(replaceBox);
            row.Controls.Add(wholeWordChk);
            foreach (Button b in new[] { replaceBtn, replaceAllBtn, replaceUndoBtn })
            {
                b.AutoSize = true;
                b.Enabled = false;
                row.Controls.Add(b);
            }
            row.Controls.Add(findLbl);
            searchBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SelectFound(grid.CurrentRow == null ? 0 : grid.CurrentRow.Index + 1); } };
            replaceBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ReplaceNext(); } };
            grid.CellPainting += Grid_CellPainting;
            return row;
        }

        static string Translation(DataRow r)
        {
            return r["Translation"] as string ?? "";
        }

        void UpdateFound()
        {
            int texts = 0, times = 0;
            if (table != null && findPattern != null)
                foreach (DataRow r in table.Rows)
                {
                    int n = TextFind.Find(Translation(r), findPattern).Count;
                    times += n;
                    if (n > 0)
                        texts++;
                }
            findLbl.Text = findPattern == null ? "" : times == 0 ? "not in the translations" : times + (times == 1 ? " time" : " times") + " in " + texts + (texts == 1 ? " translation" : " translations");
            replaceBtn.Enabled = replaceAllBtn.Enabled = times > 0;
            replaceUndoBtn.Enabled = lastReplace.Count > 0;
        }

        static DataRow RowOf(DataGridViewRow r)
        {
            var view = r.DataBoundItem as DataRowView;
            return view == null ? null : view.Row;
        }

        // Selects the next translation with the word; from the top again after the last one.
        bool SelectFound(int from)
        {
            if (findPattern == null)
                return false;
            for (int i = 0; i < grid.Rows.Count; i++)
            {
                DataGridViewRow r = grid.Rows[(Math.Max(0, from) + i) % grid.Rows.Count];
                DataRow d = RowOf(r);
                if (d == null || TextFind.Find(Translation(d), findPattern).Count == 0)
                    continue;
                grid.CurrentCell = r.Cells["Translation"];
                return true;
            }
            return false;
        }

        void ReplaceNext()
        {
            grid.EndEdit();
            if (!SelectFound(grid.CurrentRow == null ? 0 : grid.CurrentRow.Index))
                return;
            int at = grid.CurrentRow.Index;
            DataRow row = RowOf(grid.CurrentRow);
            lastReplace.Clear();
            bool done = ReplaceIn(row, 1) > 0;
            ApplyFilter();
            if (grid.Rows.Count > 0)
                SelectFound(done ? at : at + 1);
            if (!done)
                findLbl.Text = "Not replaced here: it would break a tag or placeholder of the text.";
        }

        void ReplaceAll()
        {
            if (table == null || findPattern == null)
                return;
            grid.EndEdit();
            lastReplace.Clear();
            int times = 0, refused = 0;
            foreach (DataRow r in table.Rows.Cast<DataRow>().ToList())
            {
                int n = ReplaceIn(r, int.MaxValue);
                if (n < 0)
                    refused++;
                else
                    times += n;
            }
            int texts = lastReplace.Count;
            ApplyFilter();
            findLbl.Text = "Replaced " + times + (times == 1 ? " time" : " times") + " in " + texts + (texts == 1 ? " translation" : " translations") + (refused > 0 ? "; " + refused + " left as they were (a tag or placeholder would break)" : "") + ". Press Save to keep it.";
        }

        // Returns how many were replaced, or -1 when the result would break the text.
        int ReplaceIn(DataRow r, int most)
        {
            int n;
            string old = Translation(r), now = TextFind.Replace(old, findPattern, replaceBox.Text, most, out n), why;
            if (n == 0 || now == old)
                return 0;
            string original = r["Original"] as string ?? "";
            if (StringShape.Validate(original, old, out why) && !StringShape.Validate(original, now, out why))
                return -1;
            r["Translation"] = now;
            lastReplace[(string)r["Name"]] = new[] { old, now };
            dirty = true;
            return n;
        }

        void UndoReplace()
        {
            if (table == null)
                return;
            grid.EndEdit();
            foreach (DataRow r in table.Rows)
            {
                string[] was;
                if (lastReplace.TryGetValue((string)r["Name"], out was) && Translation(r) == was[1]) // edited since: stays
                    r["Translation"] = was[0];
            }
            lastReplace.Clear();
            dirty = true;
            ApplyFilter();
        }

        // Cells with the searched word are drawn here, as the grid itself can't mark a part of a text.
        void Grid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (findPattern == null || e.RowIndex < 0 || e.ColumnIndex < 0)
                return;
            string column = grid.Columns[e.ColumnIndex].Name;
            if (column != "Original" && column != "Translation")
                return;
            string text = e.FormattedValue as string ?? "";
            List<Match> found = TextFind.Find(text, findPattern);
            if (found.Count == 0)
                return;
            bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
            bool rtl = e.CellStyle.Alignment == DataGridViewContentAlignment.MiddleRight;
            e.Paint(e.ClipBounds, e.PaintParts & ~DataGridViewPaintParts.ContentForeground);
            var box = new RectangleF(e.CellBounds.X + 2, e.CellBounds.Y + 1, e.CellBounds.Width - 5, e.CellBounds.Height - 3);
            using (var format = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
            {
                if (rtl)
                    format.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
                format.SetMeasurableCharacterRanges(found.Take(32).Select(m => new CharacterRange(m.Index, m.Length)).ToArray()); // 32 is the most it takes
                using (var mark = new SolidBrush(FoundColor))
                    foreach (Region r in e.Graphics.MeasureCharacterRanges(text, e.CellStyle.Font, box, format))
                    {
                        e.Graphics.FillRegion(mark, r);
                        r.Dispose();
                    }
                using (var ink = new SolidBrush(selected ? e.CellStyle.SelectionForeColor : e.CellStyle.ForeColor))
                    e.Graphics.DrawString(text, e.CellStyle.Font, ink, box, format);
            }
            e.Handled = true;
        }
    }
}
