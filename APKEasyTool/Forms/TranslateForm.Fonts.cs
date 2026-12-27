using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace APKEasyTool
{
    // "Fonts" tab: see which fonts the app uses and change them.
    public partial class TranslateForm
    {
        readonly ListBox fontList = new ListBox();
        readonly Label fontUsageLbl = new Label();
        readonly Label fontStatus = new Label();
        readonly Button fontRestoreBtn = new Button();

        const string FontFilter = "Fonts (*.ttf;*.otf)|*.ttf;*.otf";

        Control BuildFontsPage()
        {
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 9 };
            for (int i = 0; i < 9; i++)
                page.RowStyles.Add(i == 4 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

            // The font family used by the one-click buttons: built-in Vazirmatn or a folder the user picks (e.g. IRANYekanX).
            var setRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
            setRow.Controls.Add(new Label { Text = "Replacement font:", AutoSize = true, Padding = new Padding(0, 7, 0, 0), Font = new Font(Font, FontStyle.Bold) });
            fontSetLbl.AutoSize = true;
            fontSetLbl.Padding = new Padding(0, 7, 6, 0);
            setRow.Controls.Add(fontSetLbl);
            var chooseSetBtn = new Button { Text = "Choose font folder...", AutoSize = true };
            chooseSetBtn.Click += ChooseFontFolder_Click;
            setRow.Controls.Add(chooseSetBtn);
            builtInSetBtn.Text = "Use built-in Vazirmatn";
            builtInSetBtn.AutoSize = true;
            builtInSetBtn.Click += (s, e) => { SaveFontFolder(""); LoadReplacementSet(); };
            setRow.Controls.Add(builtInSetBtn);
            setRow.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(S(860), 0),
                ForeColor = SystemColors.GrayText,
                Text = "A folder with the weights of one font (Thin ... Black, TTF/OTF; subfolders are fine). " +
                    "The buttons below then use the same weight automatically: Bold → Bold, Medium → Medium. Only use fonts you have a license for."
            });
            page.Controls.Add(setRow, 0, 0);

            page.Controls.Add(Header("Default text font"), 0, 1);
            fontUsageLbl.AutoSize = true;
            fontUsageLbl.MaximumSize = new Size(S(860), 0);
            page.Controls.Add(fontUsageLbl, 0, 2);

            var defaultRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
            var setDefaultBtn = new Button { Text = "Set app font", AutoSize = true, Font = new Font(Font, FontStyle.Bold) };
            setDefaultBtn.Click += SetDefaultFont_Click;
            defaultRow.Controls.Add(setDefaultBtn);
            var setDefaultFileBtn = new Button { Text = "From a file...", AutoSize = true };
            setDefaultFileBtn.Click += SetDefaultFontFromFile_Click;
            defaultRow.Controls.Add(setDefaultFileBtn);
            defaultRow.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(S(640), 0),
                Padding = new Padding(0, 6, 0, 0),
                ForeColor = SystemColors.GrayText,
                Text = "Makes the app theme and every text style that uses the system font (sans-serif / Roboto) use the replacement font, " +
                    "each weight with the matching file (sans-serif-medium → Medium, -light → Light)."
            });
            page.Controls.Add(defaultRow, 0, 3);

            var filesBox = new GroupBox
            {
                Text = "Font files inside the app  (letters = languages the font can show, \"Persian ✔\" = has پ گ ی;  used by = the code method, style or layout that loads it)",
                Dock = DockStyle.Fill
            };
            fontList.Dock = DockStyle.Fill;
            fontList.IntegralHeight = false;
            fontList.HorizontalScrollbar = true;
            filesBox.Controls.Add(fontList);
            page.Controls.Add(filesBox, 0, 4);

            var fileButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
            var replaceOneBtn = new Button { Text = "Replace selected (same weight)", AutoSize = true, Font = new Font(Font, FontStyle.Bold) };
            replaceOneBtn.Click += (s, e) => ReplaceFonts(false, false);
            var replaceAllBtn = new Button { Text = "Replace all (same weight)", AutoSize = true, Font = new Font(Font, FontStyle.Bold) };
            replaceAllBtn.Click += (s, e) => ReplaceFonts(true, false);
            var replaceFileBtn = new Button { Text = "Replace selected with a file...", AutoSize = true };
            replaceFileBtn.Click += (s, e) => ReplaceFonts(false, true);
            fontRestoreBtn.Text = "Restore original fonts";
            fontRestoreBtn.AutoSize = true;
            fontRestoreBtn.Click += RestoreFonts_Click;
            fontStatus.AutoSize = true;
            fontStatus.Padding = new Padding(0, 8, 0, 0);
            fileButtons.Controls.Add(replaceOneBtn);
            fileButtons.Controls.Add(replaceAllBtn);
            fileButtons.Controls.Add(replaceFileBtn);
            fileButtons.Controls.Add(fontRestoreBtn);
            fileButtons.Controls.Add(fontStatus);
            page.Controls.Add(fileButtons, 0, 5);

            page.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(S(860), 0),
                ForeColor = Color.FromArgb(150, 80, 0),
                Text = "Changes are applied right away; press Compile in the main window afterwards. " +
                    "\"Replace all\" skips icon fonts and fonts made only for another script (Thai, Hindi, Georgian...), so icons and those languages keep working. " +
                    "Apps that choose fonts only in code (Jetpack Compose, games) may not change. Monospace and serif fonts are left alone."
            }, 0, 6);
            LoadReplacementSet();
            return page;
        }

        readonly Label fontSetLbl = new Label();
        readonly Button builtInSetBtn = new Button();
        FontTools.FontSet replacementSet;

        static string BuiltInFontFolder
        {
            get { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Resources", "Fonts", "Vazirmatn"); }
        }

        // The chosen folder is remembered next to the AI settings (empty = built-in Vazirmatn).
        string FontFolderFile
        {
            get { return Path.Combine(Path.GetDirectoryName(settingsFile), "font_folder.txt"); }
        }

        void SaveFontFolder(string folder)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FontFolderFile));
                File.WriteAllText(FontFolderFile, folder ?? "");
            }
            catch { }
        }

        void LoadReplacementSet()
        {
            string folder = "";
            try
            {
                if (File.Exists(FontFolderFile))
                    folder = File.ReadAllText(FontFolderFile).Trim();
            }
            catch { }
            bool builtIn = folder == "" || !Directory.Exists(folder);
            replacementSet = FontTools.FontSet.Load(builtIn ? BuiltInFontFolder : folder, builtIn);
            if (replacementSet.Faces.Count == 0)
                fontSetLbl.Text = builtIn ? "built-in Vazirmatn is missing (Resources\\Fonts\\Vazirmatn)" : "no TTF/OTF fonts in " + folder;
            else
                fontSetLbl.Text = replacementSet + (builtIn ? "  - built in" : "  - " + folder) + "   [" +
                    String.Join(" ", replacementSet.Faces.Where(x => !x.Italic).Select(x => x.Weight)) + "]";
            builtInSetBtn.Enabled = !builtIn;
        }

        void ChooseFontFolder_Click(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog { Description = "Folder with the font's TTF/OTF files (all weights)" })
            {
                if (replacementSet != null && !replacementSet.BuiltIn)
                    fbd.SelectedPath = replacementSet.Folder;
                if (fbd.ShowDialog(this) != DialogResult.OK)
                    return;
                var set = FontTools.FontSet.Load(fbd.SelectedPath, false);
                if (set.Faces.Count == 0)
                {
                    MessageBox.Show(this, "No TTF or OTF fonts in this folder (WOFF/WOFF2 can't be used in Android apps).", Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                SaveFontFolder(fbd.SelectedPath);
                LoadReplacementSet();
            }
        }

        bool HaveReplacementSet()
        {
            if (replacementSet != null && replacementSet.Faces.Count > 0)
                return true;
            MessageBox.Show(this, "Choose a font folder first (\"Choose font folder...\").", Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        void ScanFonts()
        {
            fontList.Items.Clear();
            if (projectDir == null)
                return;
            try
            {
                var fonts = FontTools.FindFonts(projectDir);
                foreach (var f in fonts)
                    fontList.Items.Add(f);
                FindFontUsageInBackground(fonts);
                var usage = FontTools.FontUsage(projectDir);
                string desc = usage.Count == 0
                    ? "No text style sets a font: the app uses the phone's system font (Roboto on most phones)."
                    : "Text styles use: " + String.Join(", ", usage.Take(6).Select(kv => Describe(kv.Key) + " ×" + kv.Value)) + ".";
                if (usage.Any(kv => kv.Key == "@font/" + FontTools.DefaultFontName))
                    desc += "\nYour font is already set as the app font.";
                fontUsageLbl.Text = desc;
                fontStatus.Text = fontList.Items.Count == 0 ? "No font files in this app." : "";
            }
            catch (Exception ex)
            {
                fontStatus.Text = "Scan failed: " + ex.Message;
            }
            fontRestoreBtn.Enabled = FontTools.HasBackup(projectDir);
        }

        int fontScanId;

        // Searching all smali for the font names takes a few seconds on big apps: do it off the UI thread,
        // then redraw the list. A newer scan (other project, after Replace) makes an older one stop.
        void FindFontUsageInBackground(System.Collections.Generic.List<FontTools.FontFile> fonts)
        {
            if (fonts.Count == 0)
                return;
            int id = ++fontScanId;
            string dir = projectDir;
            fontStatus.Text = "Looking for where each font is used...";
            System.Threading.Tasks.Task.Run(() =>
            {
                try { FontTools.FindUsage(dir, fonts, () => id != fontScanId); }
                catch (Exception ex)
                {
                    // Parallel work wraps the real error in an AggregateException ("One or more errors occurred").
                    Exception inner = ex is AggregateException ? ((AggregateException)ex).Flatten().InnerExceptions[0] : ex;
                    foreach (var f in fonts)
                        if (f.UsedBy == null)
                            f.UsedBy = "search failed: " + inner.GetType().Name + ": " + inner.Message;
                }
            }).ContinueWith(t =>
            {
                if (id != fontScanId || IsDisposed)
                    return;
                int sel = fontList.SelectedIndex;
                fontList.BeginUpdate();
                for (int i = 0; i < fontList.Items.Count; i++)
                    fontList.Items[i] = fontList.Items[i]; // re-reads ToString()
                fontList.EndUpdate();
                fontList.SelectedIndex = sel;
                fontStatus.Text = "";
            }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
        }

        static string Describe(string family)
        {
            if (family.StartsWith("sans-serif") || family == "roboto")
                return family + " (system font)";
            return family;
        }

        string PickFont(string title)
        {
            using (var ofd = new OpenFileDialog { Filter = FontFilter, Title = title })
                return ofd.ShowDialog(this) == DialogResult.OK ? ofd.FileName : null;
        }

        void SetDefaultFont_Click(object sender, EventArgs e)
        {
            if (projectDir == null || !HaveReplacementSet())
                return;
            ApplyDefaultFont(() => FontTools.SetDefaultFont(projectDir, replacementSet), replacementSet.Name);
        }

        void SetDefaultFontFromFile_Click(object sender, EventArgs e)
        {
            if (projectDir == null)
                return;
            string font = PickFont("Choose the font for the app's text");
            if (font == null)
                return;
            ApplyDefaultFont(() => FontTools.SetDefaultFont(projectDir, font), FontTools.FamilyName(font) ?? Path.GetFileName(font));
        }

        void ApplyDefaultFont(Func<FontTools.DefaultFontResult> apply, string name)
        {
            try
            {
                var r = apply();
                ScanFonts();
                fontStatus.Text = "App font set: " + r.Themes + " themes, " + r.StyleItems + " text styles, " + r.LayoutAttrs + " layout attributes.";
                MessageBox.Show(this, "\"" + name + "\" is now the app font.\n\n" + fontStatus.Text +
                    "\nWeights: " + String.Join(", ", r.Weights) + "\n\nPress Compile in the main window.", Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not set the font:\n" + ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // fromFile = old behaviour: one font file the user picks; otherwise the replacement font, weight for weight.
        void ReplaceFonts(bool all, bool fromFile)
        {
            if (projectDir == null)
                return;
            var targets = all ? fontList.Items.Cast<FontTools.FontFile>().ToList()
                : fontList.SelectedItem != null ? new[] { (FontTools.FontFile)fontList.SelectedItem }.ToList() : null;
            if (targets == null || targets.Count == 0)
            {
                MessageBox.Show(this, all ? "This app has no font files." : "Select a font in the list first.", Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                if (fromFile)
                {
                    string font = PickFont("Font that replaces " + targets[0].RelPath);
                    if (font == null)
                        return;
                    FontTools.ReplaceFont(projectDir, targets[0].RelPath, font);
                    ScanFonts();
                    fontStatus.Text = "1 font file replaced. Press Compile in the main window.";
                    return;
                }
                if (!HaveReplacementSet())
                    return;
                var skipped = all ? targets.Where(f => f.Icons || FontTools.IsOtherScriptFont(f)).ToList() : new System.Collections.Generic.List<FontTools.FontFile>();
                targets = targets.Except(skipped).ToList();
                if (!all && FontTools.IsOtherScriptFont(targets[0]) &&
                    MessageBox.Show(this, Path.GetFileName(targets[0].RelPath) + " is made for " + targets[0].Scripts + ".\nText in that language will " +
                        "no longer show if it is replaced with " + replacementSet.Name + ". Replace it anyway?", Program.Name,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    return;
                if (!all && targets[0].Icons &&
                    MessageBox.Show(this, Path.GetFileName(targets[0].RelPath) + " holds the app's icons, not letters. If it is replaced, the icons show as empty boxes.\nReplace it anyway?", Program.Name,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    return;
                var done = FontTools.ReplaceFonts(projectDir, targets, replacementSet);
                ScanFonts();
                fontStatus.Text = done.Count + " font file(s) replaced" + (skipped.Count > 0 ? ", " + skipped.Count + " kept (icons, other scripts)" : "") +
                    ". Press Compile in the main window.";
                MessageBox.Show(this, "Replaced with " + replacementSet.Name + ":\n" + String.Join("\n", done.Take(30)) + (done.Count > 30 ? "\n..." : "") +
                    (skipped.Count > 0 ? "\n\nKept (icons, or made for another script):\n" + String.Join("\n", skipped.Select(s => Path.GetFileName(s.RelPath) + "  [" + s.Scripts + "]")) : "") +
                    "\n\nPress Compile in the main window.", Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not replace the font:\n" + ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void RestoreFonts_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, "Put the original fonts and text styles back?", Program.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            try
            {
                int n = FontTools.Restore(projectDir);
                ScanFonts();
                fontStatus.Text = n + " files restored.";
            }
            catch (Exception ex)
            {
                fontStatus.Text = "Restore failed: " + ex.Message;
            }
        }
    }
}
