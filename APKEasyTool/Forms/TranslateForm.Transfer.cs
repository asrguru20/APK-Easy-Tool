using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace APKEasyTool
{
    // "Bring from old version": translation, app name, icon and package name of an already edited old
    // version of the app, put into this window for the new version. Written to disk only by Save.
    public partial class TranslateForm
    {
        internal class TransferPlan
        {
            public string OldDir;
            public TransferMatch Texts = new TransferMatch();
            public int OldTranslated;         // translated texts in the old version
            public bool OriginalsReplaced;    // old originals are gone, matched by name only
            public bool OldReplacesDefault;   // the old version shows the translation on every phone
            public string AppName;            // null = nothing to bring over
            public string IconPath;
            public string Package;
            public bool SameApp;              // false = the package names don't look related
        }

        void TransferBtn_Click(object sender, EventArgs e)
        {
            if (cts != null || table == null || projectDir == null)
                return;
            string oldDir;
            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = "Select the decompiled folder of the OLD version, the one you already translated.\n" +
                    "Only have its APK? Decompile that APK first.";
                fbd.SelectedPath = Path.GetDirectoryName(projectDir.TrimEnd('\\', '/')) ?? "";
                if (fbd.ShowDialog(this) != DialogResult.OK)
                    return;
                oldDir = fbd.SelectedPath;
            }
            if (SameFolder(oldDir, projectDir))
            {
                MessageBox.Show(this, "This is the folder that is open now. Open the NEW version here, then choose the folder of the OLD version.",
                    Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!File.Exists(Path.Combine(oldDir, "AndroidManifest.xml")) || !File.Exists(Path.Combine(oldDir, "res", "values", "strings.xml")))
            {
                MessageBox.Show(this, "This folder doesn't look like a decompiled APK.\n\nExpected: AndroidManifest.xml and res\\values\\strings.xml",
                    Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            grid.EndEdit();
            try
            {
                Cursor = Cursors.WaitCursor;
                TransferPlan plan = BuildTransferPlan(oldDir);
                Cursor = Cursors.Default;
                if (plan.Texts.Values.Count == 0 && plan.AppName == null && plan.IconPath == null && plan.Package == null)
                {
                    MessageBox.Show(this, "Nothing to bring over: no translation in \"" + loadedLang + "\", changed icon, app name or package name was found in\n" + oldDir +
                        "\n\nIf it was translated into another language, choose that language code first.",
                        Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                ShowTransferDialog(plan);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not read the old version:\n" + ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        static bool SameFolder(string a, string b)
        {
            Func<string, string> full = p => Path.GetFullPath(p).TrimEnd('\\', '/');
            return String.Equals(full(a), full(b), StringComparison.OrdinalIgnoreCase);
        }

        static Dictionary<string, string> Displayed(Dictionary<string, string> raw)
        {
            return raw.ToDictionary(kv => kv.Key, kv => ToDisplay(kv.Value));
        }

        internal TransferPlan BuildTransferPlan(string oldDir)
        {
            var plan = new TransferPlan { OldDir = oldDir };
            bool arabic = RtlLanguages.Contains(loadedLang.Split('-')[0].ToLowerInvariant()) && !IsHebrewScript(loadedLang);

            // Old Android texts, as the grid would show them.
            string values = Path.Combine(oldDir, "res", "values"), target = Path.Combine(oldDir, "res", "values-" + loadedLang);
            string backup = Path.Combine(oldDir, BackupFileName), pluralsBackup = Path.Combine(oldDir, PluralsBackupFileName);
            string defaults = Path.Combine(values, "strings.xml"), targetStrings = Path.Combine(target, "strings.xml");
            bool hasBackup = File.Exists(backup);
            var oldDefaults = Displayed(ReadStrings(defaults, true));
            var oldOriginals = hasBackup ? Displayed(ReadStrings(backup, true)) : oldDefaults;
            var oldTranslations = File.Exists(targetStrings) ? Displayed(ReadStrings(targetStrings, false)) : new Dictionary<string, string>();
            if (!hasBackup)
                plan.OriginalsReplaced = ProjectTransfer.OriginalsWereReplaced(oldOriginals, oldTranslations, arabic);

            // App name first: it uses the old strings before plurals are added.
            List<string> labels = LauncherLabels(File.ReadAllText(Path.Combine(oldDir, "AndroidManifest.xml"), Encoding.UTF8));
            string oldName = OldAppName(labels, oldTranslations, defaults);
            if (appNameBox.Enabled && !String.IsNullOrEmpty(oldName) && oldName != originalAppName && oldName != appNameBox.Text.Trim())
                plan.AppName = oldName;

            // Did "every device" replace the default texts? A renamed app alone also leaves a backup, so look at the texts.
            var labelNames = new HashSet<string>(labels.Where(l => l.StartsWith("@string/")).Select(l => l.Substring(8)));
            string now;
            plan.OldReplacesDefault = plan.OriginalsReplaced || (hasBackup &&
                oldOriginals.Any(kv => !labelNames.Contains(kv.Key) && oldDefaults.TryGetValue(kv.Key, out now) && now != kv.Value));

            var newOriginals = new Dictionary<string, string>();
            var newTranslations = new Dictionary<string, string>();
            if (currentSource == TextSource.Android)
            {
                string pluralsFile = File.Exists(pluralsBackup) ? pluralsBackup : Path.Combine(values, "plurals.xml");
                foreach (var kv in Displayed(ReadPlurals(pluralsFile, true)))
                    oldOriginals[kv.Key] = kv.Value;
                foreach (var kv in Displayed(ReadPlurals(Path.Combine(target, "plurals.xml"), false)))
                {
                    // Untranslated quantities are saved with the original text: those are not translations.
                    string original;
                    if (plan.OriginalsReplaced || !oldOriginals.TryGetValue(kv.Key, out original) || original != kv.Value)
                        oldTranslations[kv.Key] = kv.Value;
                }
                string arraysBackup = Path.Combine(oldDir, ArraysBackupFileName), oldArrays = Path.Combine(values, "arrays.xml");
                string arraysFile = File.Exists(arraysBackup) ? arraysBackup : oldArrays;
                // Matched by name only: item 3 is the same text only while the list has the same length.
                var sameLength = plan.OriginalsReplaced ? StringArrays.SameLength(arraysFile, ArraysOriginalPath) : null;
                foreach (var kv in Displayed(ReadArrays(oldDir, arraysFile)))
                    if (sameLength == null || sameLength.Contains(StringArrays.NameOf(kv.Key)))
                        oldOriginals[kv.Key] = kv.Value;
                foreach (var kv in Displayed(StringArrays.ReadTranslations(Path.Combine(target, "arrays.xml"), arraysFile)))
                    if (sameLength == null || sameLength.Contains(StringArrays.NameOf(kv.Key)))
                        oldTranslations[kv.Key] = kv.Value;
                if (plan.OriginalsReplaced && arabic)
                    ProjectTransfer.AddTranslatedDefaults(oldOriginals, oldTranslations);
                foreach (DataRow r in table.Rows)
                {
                    newOriginals[(string)r["Name"]] = r["Original"] as string ?? "";
                    newTranslations[(string)r["Name"]] = r["Translation"] as string ?? "";
                }
            }
            else
            {
                // JSON / web texts: compare by their stable key instead of the row number.
                bool web = currentSource == TextSource.Web;
                plan.OriginalsReplaced = false;
                oldTranslations = ExternalTexts.LoadSidecar(oldDir, web, loadedLang).ToDictionary(kv => kv.Key, kv => Lines(kv.Value));
                oldOriginals = new Dictionary<string, string>();
                foreach (ExtText t in web ? ExternalTexts.LoadWeb(oldDir, true) : ExternalTexts.LoadJson(oldDir))
                    oldOriginals[t.Key] = Lines(t.Original);
                foreach (DataRow r in table.Rows)
                {
                    string key;
                    if (!extKeys.TryGetValue((string)r["Name"], out key))
                        continue;
                    newOriginals[key] = r["Original"] as string ?? "";
                    newTranslations[key] = r["Translation"] as string ?? "";
                }
            }
            plan.OldTranslated = oldTranslations.Count(kv => !String.IsNullOrEmpty(kv.Value));
            plan.Texts = ProjectTransfer.Match(oldOriginals, oldTranslations, newOriginals, newTranslations, plan.OriginalsReplaced, SamePlaceholders);
            if (currentSource != TextSource.Android)
                plan.Texts = ByRowName(plan.Texts);

            plan.IconPath = ProjectTransfer.ChangedIcon(oldDir);
            string oldPkg = AppEditTools.GetPackage(oldDir), newPkg = AppEditTools.GetPackage(projectDir);
            // Another package can still be the same app: its class names or most of its texts say so.
            plan.SameApp = oldPkg == newPkg || ProjectTransfer.WasRenamedFrom(oldDir, newPkg) ||
                (plan.OldTranslated > 0 && plan.Texts.SameName * 2 > plan.OldTranslated);
            if (oldPkg != "" && oldPkg != newPkg)
                plan.Package = oldPkg;
            return plan;
        }

        // Hebrew and Yiddish are right-to-left too, but don't use Arabic letters.
        static bool IsHebrewScript(string lang)
        {
            return new[] { "he", "iw", "yi" }.Contains(lang.Split('-')[0].ToLowerInvariant());
        }

        TransferMatch ByRowName(TransferMatch m)
        {
            var rowOf = extKeys.GroupBy(kv => kv.Value).ToDictionary(g => g.Key, g => g.First().Key);
            m.Values = m.Values.ToDictionary(kv => rowOf[kv.Key], kv => kv.Value);
            m.Replaces = new HashSet<string>(m.Replaces.Select(k => rowOf[k]));
            return m;
        }

        // Name under the launcher icon in the old version: translated text, else default text, else the literal label.
        static string OldAppName(List<string> labels, Dictionary<string, string> translations, string defaultsFile)
        {
            Dictionary<string, string> defaults = null;
            foreach (string label in labels.Where(l => l.StartsWith("@string/")).Select(l => l.Substring(8)))
            {
                string v;
                if (translations.TryGetValue(label, out v) && v.Trim() != "")
                    return v.Trim();
                if (defaults == null)
                    defaults = Displayed(ReadStrings(defaultsFile, false));
                if (defaults.TryGetValue(label, out v) && v.Trim() != "")
                    return v.Trim();
            }
            string literal = labels.FirstOrDefault(l => l != "" && !l.StartsWith("@"));
            return literal == null ? null : XmlDecode(literal).Trim();
        }

        void ShowTransferDialog(TransferPlan plan)
        {
            using (var f = new Form
            {
                Text = "Bring from old version - " + Path.GetFileName(plan.OldDir.TrimEnd('\\', '/')),
                Font = Font,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                ShowIcon = false,
                StartPosition = FormStartPosition.CenterParent,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                AutoScroll = true,
                MaximumSize = Screen.PrimaryScreen.WorkingArea.Size
            })
            {
                var p = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(12) };
                Func<string, bool, bool, CheckBox> check = (text, enabled, on) =>
                {
                    var c = new CheckBox { Text = text, AutoSize = true, Enabled = enabled, Checked = enabled && on, UseMnemonic = false, Margin = new Padding(3, 8, 3, 0) };
                    p.Controls.Add(c);
                    return c;
                };
                Action<string, Color> note = (text, color) => p.Controls.Add(new Label
                {
                    Text = text, AutoSize = true, MaximumSize = new Size(S(560), 0), ForeColor = color, UseMnemonic = false, Margin = new Padding(S(22), 0, 3, 0)
                });
                Color gray = SystemColors.GrayText, orange = Color.FromArgb(150, 80, 0);
                TransferMatch t = plan.Texts;

                if (!plan.SameApp)
                    note("The package names don't look related. Is this really the old version of the same app?", orange);

                var texts = check("Translation: " + t.Values.Count + " of " + table.Rows.Count + " texts (" + loadedLang + ")", t.Values.Count > 0, true);
                if (plan.OldTranslated == 0)
                    note("The old version has no translation in \"" + loadedLang + "\".", gray);
                else
                    note((t.SameText > 0 ? t.SameText + " of them were renamed in the new version and found by their text. " : "") +
                        (t.Changed > 0 ? t.Changed + " are left empty because the app changed them. " : "") +
                        (t.Missing > 0 ? t.Missing + " have no old translation. " : "") +
                        (t.Changed + t.Missing > 0 ? "Auto-translate can fill those afterwards." : ""), gray);
                if (plan.OriginalsReplaced && t.Values.Count > 0)
                    note("The old version no longer has its original texts, so texts are matched by name only. " +
                        "If the app changed what a text says, its old translation comes over too.", orange);
                CheckBox replace = null;
                if (t.Replaces.Count > 0)
                {
                    replace = check("Also replace " + t.Replaces.Count + " texts that already have a different translation here", true, true);
                    replace.Margin = new Padding(S(22), 4, 3, 0);
                    texts.CheckedChanged += (s, e) => replace.Enabled = texts.Checked;
                }
                var name = check("App name: " + (plan.AppName ?? "nothing to bring over"), plan.AppName != null, true);
                var icon = check(plan.IconPath != null ? "App icon:" : "App icon: not changed in the old version", plan.IconPath != null, true);
                PictureBox pic = null;
                if (plan.IconPath != null)
                {
                    pic = new PictureBox { Size = new Size(S(64), S(64)), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(S(22), 2, 3, 0), Image = AppEditTools.LoadImage(plan.IconPath) };
                    p.Controls.Add(pic);
                }
                var pkg = check(plan.Package != null ? "Package name: " + plan.Package : "Package name: same in both versions", plan.Package != null, plan.SameApp);
                note("To install over the old version, the package name and the signing key must be the same as before.\n" +
                    "Removed ads, changed links, fonts and the right-to-left layout are not brought over: do them again in their tabs.", gray);

                var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(3, 12, 3, 0) };
                var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
                var ok = new Button { Text = "Bring over", AutoSize = true, DialogResult = DialogResult.OK };
                buttons.Controls.Add(cancel);
                buttons.Controls.Add(ok);
                p.Controls.Add(buttons);
                f.Controls.Add(p);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                bool go = f.ShowDialog(this) == DialogResult.OK;
                if (pic != null)
                    SetImage(pic, null);
                if (!go)
                    return;
                int filled = ApplyTransfer(plan, texts.Checked, replace == null || replace.Checked, name.Checked, icon.Checked, pkg.Checked);
                int left = table.Rows.Cast<DataRow>().Count(r => String.IsNullOrWhiteSpace(r["Translation"] as string));
                MessageBox.Show(this, "Brought over" + (texts.Checked ? ": " + filled + " texts" : "") + ". Nothing is written yet: check it, then press Save." +
                    (left > 0 ? "\n\n" + left + " texts are still untranslated. Auto-translate (AI) translates only those." : ""),
                    Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        // Puts the chosen parts into the window. Returns how many texts were filled in.
        internal int ApplyTransfer(TransferPlan plan, bool texts, bool replaceExisting, bool appName, bool icon, bool package)
        {
            int filled = 0;
            if (texts)
            {
                // Detached while filling: thousands of single updates would each resize the grid.
                grid.DataSource = null;
                try
                {
                    foreach (DataRow r in table.Rows)
                    {
                        string row = (string)r["Name"], value;
                        if (!plan.Texts.Values.TryGetValue(row, out value) || (!replaceExisting && plan.Texts.Replaces.Contains(row)))
                            continue;
                        // App name not wanted: its text row must not bring it in either.
                        if (plan.AppName != null && !appName && appLabelStringNames.Contains(row))
                            continue;
                        r["Translation"] = value;
                        filled++;
                    }
                }
                finally
                {
                    grid.DataSource = table;
                }
                if (plan.OldReplacesDefault && filled > 0 && currentSource == TextSource.Android)
                    applyDefaultChk.Checked = true;
                string guide = Path.Combine(plan.OldDir, GuideFile);
                if (File.Exists(guide) && LoadGuide().Trim() == "")
                {
                    File.Copy(guide, Path.Combine(projectDir, GuideFile), true);
                    UpdateGuideButton();
                }
            }
            if (appName && plan.AppName != null)
                appNameBox.Text = plan.AppName;
            if (icon && plan.IconPath != null)
            {
                SetImage(newIconBox, AppEditTools.LoadImage(plan.IconPath));
                pendingIconPath = plan.IconPath;
                ShowSplash();
            }
            if (package && plan.Package != null)
                newPkgBox.Text = plan.Package;
            dirty = true;
            ApplyFilter();
            return filled;
        }
    }
}
