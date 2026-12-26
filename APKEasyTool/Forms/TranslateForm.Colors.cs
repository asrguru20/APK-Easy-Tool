using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace APKEasyTool
{
    // "Colors" tab.
    public partial class TranslateForm
    {
        readonly TabPage colorsPage = new TabPage();
        readonly DataGridView colorGrid = new DataGridView();
        readonly CheckBox colorGreyChk = new CheckBox();
        readonly Button colorChangeBtn = new Button();
        readonly Button colorResetBtn = new Button();
        readonly Button colorApplyBtn = new Button();
        readonly Button colorRestoreBtn = new Button();
        readonly Label colorStatus = new Label();
        readonly Dictionary<string, Color> colorWanted = new Dictionary<string, Color>(); // chosen, not applied yet
        List<AppColors.Group> colorGroups = new List<AppColors.Group>();
        string colorsOf; // project the list belongs to

        Control BuildColorsPage()
        {
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
            for (int i = 0; i < 5; i++)
                page.RowStyles.Add(i == 2 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            page.Controls.Add(Header("App colors"), 0, 0);
            page.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(S(820), 0),
                Text = "The app's main colors first, then the most used ones. Double-click a color to choose a new one; every place with the same color changes with it. Then press \"Apply colors\"."
            }, 0, 1);

            colorGrid.Dock = DockStyle.Fill;
            colorGrid.ReadOnly = true;
            colorGrid.AllowUserToAddRows = colorGrid.AllowUserToDeleteRows = colorGrid.AllowUserToResizeRows = false;
            colorGrid.RowHeadersVisible = false;
            colorGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            colorGrid.MultiSelect = false;
            colorGrid.BackgroundColor = SystemColors.Window;
            colorGrid.RowTemplate.Height = S(26);
            colorGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            colorGrid.Columns.Add("Now", "Now");
            colorGrid.Columns.Add("New", "New");
            colorGrid.Columns.Add("Mode", "Shown in");
            colorGrid.Columns.Add("Role", "Main color");
            colorGrid.Columns.Add("Uses", "Places");
            colorGrid.Columns.Add("Names", "Names in the app");
            int[] widths = { 90, 90, 100, 170, 60 };
            for (int i = 0; i < widths.Length; i++)
                colorGrid.Columns[i].Width = S(widths[i]);
            colorGrid.Columns["Names"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            foreach (DataGridViewColumn c in colorGrid.Columns)
                c.SortMode = DataGridViewColumnSortMode.NotSortable;
            colorGrid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) ChooseColor(); };
            colorGrid.SelectionChanged += (s, e) => UpdateColorButtons(true);
            page.Controls.Add(colorGrid, 0, 2);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
            colorChangeBtn.Text = "Choose new color...";
            colorChangeBtn.Click += (s, e) => ChooseColor();
            colorResetBtn.Text = "Original color";
            colorResetBtn.Click += (s, e) =>
            {
                AppColors.Group g = SelectedColor();
                if (g != null)
                    SetWanted(g, ColorTranslator.FromHtml(g.Original));
            };
            colorApplyBtn.Text = "Apply colors";
            colorApplyBtn.Font = new Font(Font, FontStyle.Bold);
            colorApplyBtn.Click += (s, e) => ChangeColors(false);
            colorRestoreBtn.Text = "Restore all original colors";
            colorRestoreBtn.Click += (s, e) => ChangeColors(true);
            foreach (Button b in new[] { colorChangeBtn, colorResetBtn, colorApplyBtn, colorRestoreBtn })
            {
                b.AutoSize = true;
                b.Enabled = false;
                buttons.Controls.Add(b);
            }
            colorGreyChk.Text = "Show black, white and greys";
            colorGreyChk.AutoSize = true;
            colorGreyChk.Padding = new Padding(8, 5, 0, 0);
            colorGreyChk.CheckedChanged += (s, e) => ShowColors();
            buttons.Controls.Add(colorGreyChk);
            page.Controls.Add(buttons, 0, 3);

            colorStatus.AutoSize = true;
            colorStatus.MaximumSize = new Size(S(820), 0);
            colorStatus.ForeColor = SystemColors.GrayText;
            page.Controls.Add(colorStatus, 0, 4);
            return page;
        }

        AppColors.Group SelectedColor()
        {
            return colorGrid.SelectedRows.Count == 0 ? null : colorGrid.SelectedRows[0].Tag as AppColors.Group;
        }

        void UpdateColorButtons(bool enabled)
        {
            enabled = enabled && projectDir != null && colorsOf == projectDir;
            colorChangeBtn.Enabled = colorResetBtn.Enabled = enabled && SelectedColor() != null;
            colorApplyBtn.Enabled = enabled && colorWanted.Count > 0;
            colorApplyBtn.Text = "Apply colors" + (colorWanted.Count > 0 ? " (" + colorWanted.Count + ")" : "");
            colorRestoreBtn.Enabled = enabled && AppColors.IsChanged(projectDir);
            colorGrid.Enabled = enabled;
        }

        // Called when the tab is opened or another project is loaded: reading a big app takes a few seconds.
        async void LoadColors(bool again)
        {
            if (projectDir == null || !again && colorsOf == projectDir)
                return;
            string dir = projectDir;
            colorsOf = null;
            colorWanted.Clear();
            colorGroups = new List<AppColors.Group>();
            ShowColors();
            colorStatus.Text = "Reading the app's colors...";
            try
            {
                List<AppColors.Group> found = await Task.Run(() => AppColors.Read(dir));
                if (dir != projectDir || IsDisposed)
                    return;
                colorGroups = found;
                colorsOf = dir;
                string limits = Directory.Exists(Path.Combine(dir, "assets", "flutter_assets")) ? "This is a Flutter app: most of its colors are in its code, so little or nothing changes here.\n"
                    : File.Exists(Path.Combine(dir, "assets", "index.android.bundle")) ? "This is a React Native app: most of its colors are in its code, so little or nothing changes here.\n"
                    : Directory.GetDirectories(dir, "smali*").Any(d => Directory.Exists(Path.Combine(d, "androidx", "compose"))) ? "Some pages of this app may have their colors in the code (Compose); those stay.\n" : "";
                colorStatus.Text = (AppColors.IsChanged(dir) ? "✔ Colors are changed in this project. If you haven't yet, press Compile in the main window.\n" : "") + limits +
                    "Colors inside pictures, animations and code stay as they are, and so does the app icon. Check afterwards that all texts are still easy to read.";
            }
            catch (Exception ex)
            {
                if (dir == projectDir && !IsDisposed)
                    colorStatus.Text = "The colors can't be read: " + ex.Message;
            }
            ShowColors();
        }

        void ShowColors()
        {
            AppColors.Group selected = SelectedColor();
            colorGrid.Rows.Clear();
            foreach (AppColors.Group g in colorGroups.Where(x => colorGreyChk.Checked || !x.Grey || x.Roles.Count > 0 || x.Now != x.Original).Take(150))
            {
                Color now = ColorTranslator.FromHtml(g.Now), wanted;
                bool chosen = colorWanted.TryGetValue(g.Key, out wanted);
                int i = colorGrid.Rows.Add(g.Now, chosen ? SplashScreen.Hex(wanted) : "", g.Night ? "Dark mode" : "Normal", String.Join(", ", g.Roles), g.Uses,
                    String.Join(", ", g.Names.Take(4)) + (g.Names.Count > 4 ? " and " + (g.Names.Count - 4) + " more" : g.Names.Count == 0 ? "(in layouts and drawings)" : ""));
                DataGridViewRow row = colorGrid.Rows[i];
                row.Tag = g;
                Paint(row.Cells["Now"], now);
                if (chosen)
                    Paint(row.Cells["New"], wanted);
                if (selected != null && selected.Key == g.Key)
                    colorGrid.CurrentCell = row.Cells[0];
            }
            UpdateColorButtons(true);
        }

        static void Paint(DataGridViewCell cell, Color c)
        {
            cell.Style.BackColor = cell.Style.SelectionBackColor = c;
            cell.Style.ForeColor = cell.Style.SelectionForeColor = c.R * 299 + c.G * 587 + c.B * 114 > 140000 ? Color.Black : Color.White;
        }

        void ChooseColor()
        {
            AppColors.Group g = SelectedColor();
            if (g == null || !colorChangeBtn.Enabled)
                return;
            Color start;
            if (!colorWanted.TryGetValue(g.Key, out start))
                start = ColorTranslator.FromHtml(g.Now);
            using (var d = new ColorDialog { Color = start, FullOpen = true })
                if (d.ShowDialog(this) == DialogResult.OK)
                    SetWanted(g, d.Color);
        }

        void SetWanted(AppColors.Group g, Color c)
        {
            if (SplashScreen.Hex(c) == g.Now)
                colorWanted.Remove(g.Key);
            else
                colorWanted[g.Key] = c;
            ShowColors();
        }

        async void ChangeColors(bool restore)
        {
            if (restore && MessageBox.Show(this, "Put all original colors back?", Program.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            string dir = projectDir;
            var wanted = new Dictionary<string, Color>(colorWanted);
            UpdateColorButtons(false);
            colorStatus.Text = restore ? "Restoring the colors..." : "Changing the colors...";
            try
            {
                int places = await Task.Run(() =>
                {
                    if (!restore)
                        return AppColors.Apply(dir, wanted);
                    AppColors.Restore(dir);
                    return 0;
                });
                if (IsDisposed)
                    return;
                if (!restore)
                    MessageBox.Show(this, "✔ Colors changed in " + places + " places.\n\nNext: press Compile in the main window, then install the app and look through its pages.", Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                if (IsDisposed)
                    return;
                MessageBox.Show(this, "Changing the colors failed:\n" + ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            LoadColors(true);
        }
    }
}
