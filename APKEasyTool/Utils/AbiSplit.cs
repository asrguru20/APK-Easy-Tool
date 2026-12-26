using APKEasyTool.Enums;
using APKEasyTool.Utils;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace APKEasyTool
{
    /// <summary>
    /// Prepares a finished APK for Cafe Bazaar and Myket: one smaller APK per processor type (only that type's
    /// native libraries), each with its own version code, target SDK raised when it is too low, aligned and signed.
    /// </summary>
    public static class AbiSplit
    {
        // Lowest target SDK the stores accept, from their own pages (read 2026-12-26):
        // Myket: 34 since 1 Aban 1405 / 2026-10-23, https://myket.ir/docs/news/target-sdk-34/
        // Cafe Bazaar: 32, https://developers.cafebazaar.ir/fa/guidelines/developers-panel/common-errors
        const int MyketTarget = 34, BazaarTarget = 32;
        const string All = "all"; // nothing to split: one APK for every phone

        class Choice
        {
            public int TargetSdk; // 0 = leave it
            public List<string> Abis = new List<string>();
            public int FirstCode;
        }

        public static string OutputPath(string apk, string abi)
        {
            return Path.Combine(Path.GetDirectoryName(apk), Path.GetFileNameWithoutExtension(apk) + "_" + (abi == All ? "store" : abi) + ".apk");
        }

        public static async Task<bool> Run(MainForm main, string apk)
        {
            List<KeyValuePair<string, long>> abis;
            byte[] manifest;
            AbiTools.ManifestInfo info;
            try
            {
                abis = AbiTools.List(apk);
                manifest = AbiTools.ReadManifest(apk);
                info = AbiTools.Parse(manifest);
            }
            catch (Exception ex)
            {
                MessageBox.Show(main, "Could not read the APK:\n" + ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            Report report = null;
            main.DisableForm();
            main.LogOutput("Checking the APK for what the stores reject...", MainForm.Type.Info);
            try
            {
                report = await Examine(main, apk);
            }
            catch (Exception ex)
            {
                main.LogOutput("The store check could not be done: " + ex.Message, MainForm.Type.Warning);
                report = new Report();
            }
            finally
            {
                main.EnableForm();
            }
            Choice choice = Ask(main, apk, abis, info, report);
            if (choice == null)
                return false;

            // Every APK must be signed, but not installed: a phone can only hold one of them.
            bool install = main.installApkChkBox.Checked;
            var done = new List<string>();
            string failed = null;
            try
            {
                main.installApkChkBox.Checked = false;
                for (int i = 0; i < choice.Abis.Count && failed == null; i++)
                    if (await MakeOne(main, apk, choice.Abis[i], AbiTools.Patch(manifest, choice.FirstCode + i, choice.TargetSdk)))
                        done.Add(OutputPath(apk, choice.Abis[i]));
                    else
                        failed = choice.Abis[i];
            }
            finally
            {
                main.installApkChkBox.Checked = install;
                main.EnableForm();
            }

            if (done.Count > 0)
                await Remember(main, report.Package, choice.FirstCode + done.Count - 1, done[0]);
            string list = String.Join("\n", done.Select((f, i) => Path.GetFileName(f) + "   " + Size(new FileInfo(f).Length) + "   version code " + (choice.FirstCode + i)));
            main.LogOutput((failed == null ? "Ready for the store:\n" : "Failed for " + failed + ". Finished:\n") + list, failed == null ? MainForm.Type.Info : MainForm.Type.Error);
            if (done.Count == 0)
            {
                MessageBox.Show(main, "Making the APK for " + failed + " failed. Please read the log.", Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            if (MessageBox.Show(main, (failed == null ? "" : "Making the APK for " + failed + " failed (see the log).\n\n") +
                    "Ready (the complete APK was " + Size(new FileInfo(apk).Length) + "):\n\n" + list + (done.Count > 1 ? "\n\nUpload them together in one release." : "") + "\n\nOpen the folder?",
                    Program.Name, MessageBoxButtons.YesNo, failed == null ? MessageBoxIcon.Information : MessageBoxIcon.Warning) == DialogResult.Yes)
                Process.Start("explorer.exe", "/select,\"" + done[0] + "\"");
            return failed == null;
        }

        class Report
        {
            public string Package = "", Parts = "", Key = ""; // Key: fingerprint of the key that will sign, when it can be read
            public List<StoreIssue> Issues = new List<StoreIssue>();
            public StoreCheck.Made Last;
        }

        static string HistoryFile { get { return Path.Combine(KeysForm.Folder, "store-history.xml"); } }

        static async Task<Report> Examine(MainForm main, string apk)
        {
            var r = new Report { Package = await Phone.PackageOf(apk) };
            string java = Apktool.GetJavaPath(), jks = main.useJksCheckBox.Checked ? main.jksFileTxtBox.Text : "", password = main.jksPass.Text, pem = main.pemFileTxtBox.Text;
            await Task.Run(() =>
            {
                r.Parts = StoreCheck.SizeParts(apk);
                r.Issues = StoreCheck.Analyze(CMD.ProcessStartWithOutput(Variables.RealPath("Resources\\aapt2.exe"), "dump badging \"" + apk + "\""), StoreCheck.FindGateways(apk));
                r.Last = StoreCheck.Last(HistoryFile, r.Package);
                if (r.Last == null)
                    return;
                try
                {
                    if (jks != "")
                        r.Key = KeyTool.Inspect(java, jks, password).Sha256;
                    else
                        using (var sha = System.Security.Cryptography.SHA256.Create())
                        using (var cert = new System.Security.Cryptography.X509Certificates.X509Certificate2(pem))
                            r.Key = KeyTool.Normalize(BitConverter.ToString(sha.ComputeHash(cert.RawData)).Replace("-", ""));
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex); // signing itself reports a bad key
                }
            });
            return r;
        }

        // For the next version of the same app: its version code must be higher and its key the same.
        static async Task Remember(MainForm main, string package, int code, string apk)
        {
            string java = Apktool.GetJavaPath().Trim('"');
            try
            {
                await Task.Run(() =>
                {
                    string output = CMD.ProcessStartWithOutput(java, "-jar " + Variables.ApkSignerPath.Replace(" sign ", " verify ") + "--print-certs \"" + apk + "\"");
                    StoreCheck.Remember(HistoryFile, package, code, StoreCheck.SignerOf(output));
                });
            }
            catch (Exception ex)
            {
                main.LogOutput("Could not write down this version for the next time: " + ex.Message, MainForm.Type.Warning);
            }
        }

        static async Task<bool> MakeOne(MainForm main, string apk, string abi, byte[] manifest)
        {
            string output = OutputPath(apk, abi);
            string temp = Path.Combine(Path.GetTempPath(), "aet_abi_" + Guid.NewGuid().ToString("N"));
            string work = Path.Combine(temp, "work.apk"), manifestFile = Path.Combine(temp, "AndroidManifest.xml");
            try
            {
                main.DisableForm();
                main.LogOutput("---------------------------\n");
                main.LogOutput("Making the APK for " + (abi == All ? "all processors" : abi) + "...", MainForm.Type.Info);
                Apktool.processType = ProcessType.SevenZip;
                int code = 0;
                await Task.Factory.StartNew(() =>
                {
                    Directory.CreateDirectory(temp);
                    File.Copy(apk, work);
                    File.WriteAllBytes(manifestFile, manifest);
                    // 7-Zip leaves the other files' data as it is, so libraries that must stay uncompressed do.
                    string others = String.Concat(AbiTools.Folders(work).Where(a => abi != All && a != abi).Select(a => " \"lib\\" + a + "\\*\""));
                    string sevenZip = Variables.RealPath("Resources\\7z.exe");
                    if (others != "")
                        CMD.StartProgram(sevenZip, "d -tzip -ssc \"" + work + "\"" + others, true, out code);
                    if (code == 0)
                        CMD.StartProgram(sevenZip, "u -tzip -ssc \"" + work + "\" \"" + manifestFile + "\"", true, out code);
                });
                if (code != 0 || !Check(work, abi, manifest))
                {
                    main.LogOutput("Removing the other processors' libraries failed.", MainForm.Type.Error);
                    return false;
                }
                if (!await Apktool.ZipAlign(work, work)) // also signs when "Sign APK" is on
                    return false;
                if (!main.signApkCheckBox.Checked && !await Apktool.Sign(work, work))
                    return false;
                File.Copy(work, output, true);
                return true;
            }
            catch (Exception ex)
            {
                main.LogOutput("Could not make the APK for " + abi + ": " + ex.Message, MainForm.Type.Error);
                return false;
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { }
            }
        }

        static bool Check(string apk, string abi, byte[] manifest)
        {
            List<string> left = AbiTools.Folders(apk);
            return (abi == All || (left.Count == 1 && left[0] == abi)) && AbiTools.ReadManifest(apk).SequenceEqual(manifest);
        }

        static string Size(long bytes)
        {
            return (bytes / 1048576.0).ToString("0.0") + " MB";
        }

        static Choice Ask(MainForm main, string apk, List<KeyValuePair<string, long>> abis, AbiTools.ManifestInfo info, Report report)
        {
            long total = new FileInfo(apk).Length, libs = abis.Sum(a => a.Value);
            Func<int, int> px = n => (int)(n * main.DeviceDpi / 96f);
            using (var f = new Form
            {
                Text = "Prepare for Cafe Bazaar / Myket - " + Path.GetFileName(apk),
                Font = SystemFonts.MessageBoxFont,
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
                Action<string, Color> note = (text, color) => p.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(px(620), 0), ForeColor = color, UseMnemonic = false, Margin = new Padding(3, 4, 3, 4) });
                Color gray = SystemColors.GrayText, orange = Color.FromArgb(150, 80, 0), red = Color.FromArgb(180, 0, 0);
                bool split = abis.Count > 1;
                note("Complete APK: " + Size(total) + ". " + (split ? "Make a smaller, signed APK for each of these:"
                    : abis.Count == 1 ? "It has libraries for " + abis[0].Key + " only, so there is nothing to split."
                    : "It has no processor-specific libraries: one APK fits every phone, splitting would not make it smaller."), SystemColors.ControlText);
                if (report.Parts != "")
                    note("Made of: " + report.Parts + ".", gray);
                if (split)
                    note("Only arm64-v8a is the smallest choice, but then older phones can't install the app. Uploading both keeps them, and each phone still downloads only its own.", gray);
                var boxes = new List<CheckBox>();
                foreach (var abi in split ? abis : new List<KeyValuePair<string, long>> { new KeyValuePair<string, long>(All, libs) })
                {
                    var box = new CheckBox
                    {
                        Tag = abi.Key,
                        AutoSize = true,
                        Checked = !split || abi.Key == "arm64-v8a" || abi.Key == "armeabi-v7a",
                        Visible = split,
                        Text = abi.Key + "   about " + Size(total - libs + abi.Value) + (abi.Key == "arm64-v8a" ? "   (new phones)" : abi.Key == "armeabi-v7a" ? "   (older phones)" : "   (emulators; the stores have no such type)")
                    };
                    boxes.Add(box);
                    p.Controls.Add(box);
                    List<string> missing = split ? AbiTools.MissingLibraries(apk, abi.Key) : new List<string>();
                    if (missing.Count > 0)
                        note("       " + abi.Key + " lacks " + missing.Count + " libraries the others have (" + String.Join(", ", missing.Take(3)) + (missing.Count > 3 ? " ..." : "") + "). Test it on such a phone.", orange);
                }
                if (abis.Count > 0 && !abis.Any(a => a.Key == "arm64-v8a" || a.Key == "x86_64"))
                    note("There is no 64-bit version (arm64-v8a) of its libraries: the newest phones run only 64-bit apps and can't use this one.", orange);

                // Version code
                var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
                var first = new NumericUpDown { Minimum = 1, Maximum = 2100000000 - 5, Width = px(120), Value = Math.Max(1, Math.Min(2100000000 - 5, Math.Max((long)info.VersionCode + (split ? 1 : 0), report.Last == null ? 0 : (long)report.Last.VersionCode + 1))) };
                row.Controls.Add(new Label { Text = split ? "First version code:" : "Version code:", AutoSize = true, Padding = new Padding(0, 5, 0, 0) });
                row.Controls.Add(first);
                p.Controls.Add(row);
                note("This APK has version code " + info.VersionCode + ". " + (split ? "Each new APK gets the next number, arm64-v8a the higher one, as both stores require. " : "") +
                    "It must be higher than every version you already uploaded, also a rejected one." +
                    (report.Last == null ? "" : " The last one made here was " + report.Last.VersionCode + " (" + report.Last.Date + ")."), gray);

                // SDK versions
                var target = new CheckBox { AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 8, 3, 0) };
                if (info.TargetSdk < MyketTarget)
                {
                    bool can = AbiTools.CanRaiseTarget(info);
                    target.Text = "Raise the target SDK from " + info.TargetSdk + " to " + MyketTarget;
                    target.Enabled = target.Checked = can;
                    p.Controls.Add(target);
                    note("Myket refuses apps below " + MyketTarget + (info.TargetSdk < BazaarTarget ? ", Cafe Bazaar below " + BazaarTarget : " (Cafe Bazaar accepts " + BazaarTarget + " and up)") + ". " +
                        (can ? "Android applies stricter rules to the app then, so try it on an Android 14 or newer phone before publishing."
                            : info.UnexportedFilters > 0 ? "It can't be raised here: " + info.UnexportedFilters + " components lack android:exported and the app would not install. Decompile it and use \"Compile, then prepare\", which adds that."
                            : "It can't be raised here because the app does not state one; set targetSdkVersion in apktool.yml and compile again."), orange);
                }
                else
                    note("Target SDK " + info.TargetSdk + ": accepted by both stores.", gray);
                note("Minimum SDK " + info.MinSdk + ": the oldest Android the app was made for. It is left as it is; a lower number would let it install on phones where it crashes.", gray);

                // Signature
                if (!main.useJksCheckBox.Checked && Path.GetFileName(main.pk8FileTxtBox.Text).Equals("apkeasytool.pk8", StringComparison.OrdinalIgnoreCase))
                    note("Signing key: the test key that comes with this program. Everyone has it. Use your own (Split APK, stores, phone > My signing keys) before the first upload; " +
                        "later versions must be signed with the same key.", orange);
                else
                    note("Every version must have the same package name and signing key as the one already in the store.", gray);
                if (report.Last != null && report.Last.Sha256 != "" && report.Key != "" && report.Last.Sha256 != report.Key)
                    note("Another signing key than last time (" + report.Last.Date + "). If that version is in the store, this one will be refused as its update. Choose the right key: Split APK, stores, phone > My signing keys.", red);

                foreach (StoreIssue issue in report.Issues)
                    note((issue.Serious ? "✖  " : "•  ") + issue.Text, issue.Serious ? red : orange);
                if (report.Issues.Count == 0 && report.Parts != "")
                    note("✔  No permissions, payments or marks found that the stores usually object to.", gray);
                note("Not checked: whether the app crashes, copyright, and Google Play Protect. Install and try the app before you upload it.", gray);
                var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(3, 10, 3, 0) };
                var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
                var ok = new Button { Text = "Make APKs", AutoSize = true, DialogResult = DialogResult.OK };
                foreach (var box in boxes)
                    box.CheckedChanged += (s, e) => ok.Enabled = boxes.Any(b => b.Checked);
                ok.Enabled = boxes.Any(b => b.Checked);
                buttons.Controls.Add(cancel);
                buttons.Controls.Add(ok);
                p.Controls.Add(buttons);
                f.Controls.Add(p);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                if (f.ShowDialog(main) != DialogResult.OK)
                    return null;
                return new Choice { TargetSdk = target.Checked ? MyketTarget : 0, Abis = boxes.Where(b => b.Checked).Select(b => (string)b.Tag).ToList(), FirstCode = (int)first.Value };
            }
        }
    }
}
