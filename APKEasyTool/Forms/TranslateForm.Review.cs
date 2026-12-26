using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace APKEasyTool
{
    // "Review translation": lists doubtful translations; they can be corrected right in the list. See TranslationReview.
    public partial class TranslateForm
    {
        void Review_Click(object sender, EventArgs e)
        {
            if (table == null)
                return;
            grid.EndEdit();
            var rows = table.Rows.Cast<DataRow>().ToDictionary(r => (string)r["Name"]);
            List<ReviewIssue> issues = TranslationReview.Check(rows.Values.Select(r => new[] { (string)r["Name"], r["Original"] as string ?? "", r["Translation"] as string ?? "" }), loadedLang);
            if (issues.Count == 0)
            {
                bool any = rows.Values.Any(r => !String.IsNullOrWhiteSpace(r["Translation"] as string));
                MessageBox.Show(this, any ? "No problems found in the translated texts." : "Nothing is translated yet.", Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (ShowReview(issues, rows))
            {
                dirty = true;
                UpdateCount();
                grid.Invalidate();
            }
        }

        // One line per text, the worst first. Returns true when something was changed.
        bool ShowReview(List<ReviewIssue> issues, Dictionary<string, DataRow> rows)
        {
            var t = new DataTable();
            foreach (string c in new[] { "Problem", "Name", "Original", "Translation" })
                t.Columns.Add(c, typeof(string));
            foreach (var g in issues.GroupBy(i => i.Name))
                t.Rows.Add(String.Join("\n", g.Select(i => i.Problem)), g.Key, rows[g.Key]["Original"], rows[g.Key]["Translation"]);
            t.AcceptChanges();

            using (var f = new Form { Text = "Review translation (" + loadedLang + ")", Font = Font, AutoScaleMode = AutoScaleMode.None, Size = new Size(S(1000), S(620)), StartPosition = FormStartPosition.CenterParent, ShowIcon = false, MinimizeBox = false })
            {
                var hint = new Label { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(S(6)), MaximumSize = new Size(S(970), 0),
                    Text = t.Rows.Count + " texts are worth a look, the most serious first. Correct them in the Translation column. Not every one is a mistake." };
                var list = new DataGridView
                {
                    Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, DataSource = t,
                    AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells,
                    ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, SelectionMode = DataGridViewSelectionMode.CellSelect
                };
                list.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
                list.DataBindingComplete += (s, a) =>
                {
                    int[] widths = { 28, 16, 28, 28 };
                    for (int i = 0; i < list.Columns.Count; i++)
                    {
                        list.Columns[i].FillWeight = widths[i];
                        list.Columns[i].ReadOnly = i != 3;
                    }
                    list.Columns[1].DefaultCellStyle.ForeColor = SystemColors.GrayText;
                    list.Columns[3].DefaultCellStyle.Alignment = grid.Columns["Translation"].DefaultCellStyle.Alignment;
                };

                var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(S(4)) };
                var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
                var ok = new Button { Text = "Use these corrections", AutoSize = true, DialogResult = DialogResult.OK };
                var clear = new Button { Text = "Empty the selected ones (to translate again)", AutoSize = true };
                clear.Click += (s, a) =>
                {
                    list.EndEdit();
                    foreach (int i in list.SelectedCells.Cast<DataGridViewCell>().Select(c => c.RowIndex).Distinct().ToList())
                        list.Rows[i].Cells[3].Value = "";
                };
                buttons.Controls.Add(cancel);
                buttons.Controls.Add(ok);
                buttons.Controls.Add(clear);
                if (loadedLang.Split('-')[0] == "fa")
                {
                    // In all texts, not only the listed columns' selection: it never changes what a text says.
                    int n = t.Rows.Cast<DataRow>().Count(r => TranslationReview.HasArabicForms((string)r["Translation"]));
                    if (n > 0)
                    {
                        var letters = new Button { Text = "Correct Arabic letters to Persian (" + n + ")", AutoSize = true };
                        letters.Click += (s, a) =>
                        {
                            list.EndEdit();
                            foreach (DataRow r in t.Rows)
                                r["Translation"] = TranslationReview.FixPersianLetters(r["Translation"] as string ?? "");
                            letters.Enabled = false;
                        };
                        buttons.Controls.Add(letters);
                    }
                }
                f.Controls.Add(list);
                f.Controls.Add(hint);
                f.Controls.Add(buttons);
                f.CancelButton = cancel;
                if (f.ShowDialog(this) != DialogResult.OK)
                    return false;
                list.EndEdit();
                ((CurrencyManager)f.BindingContext[t]).EndCurrentEdit();

                bool changed = false;
                foreach (DataRow r in t.Rows)
                {
                    string now = r["Translation"] as string ?? "";
                    DataRow target = rows[(string)r["Name"]];
                    if (now == (target["Translation"] as string ?? ""))
                        continue;
                    target["Translation"] = now;
                    changed = true;
                }
                return changed;
            }
        }
    }
}
