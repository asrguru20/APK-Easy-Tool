using APKEasyTool.Utils;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace APKEasyTool
{
    /// <summary>Everything that talks to a connected phone: choosing it, installing with an explanation, finding a crash.</summary>
    public static class Phone
    {
        static string Adb { get { return Variables.RealPath("Resources\\adb.exe"); } }

        static Task<string> Run(string arguments)
        {
            return Task.Run(() => CMD.ProcessStartWithOutput(Adb, arguments));
        }

        /// <summary>Serial number of the phone to use; null when there is none or the user cancelled (already told).</summary>
        public static async Task<string> Pick(MainForm main, IWin32Window owner)
        {
            await Run("start-server"); // first, or its start messages mix with the list
            List<PhoneDevice> devices = PhoneTools.ParseDevices(await Run("devices -l"));
            string reason = PhoneTools.NoDeviceReason(devices);
            if (reason != null)
            {
                main.LogOutput(reason.Replace("\n\n", "\n"), MainForm.Type.Error);
                MessageBox.Show(owner, reason, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            devices = devices.Where(d => d.Ready).ToList();
            if (devices.Count == 1)
                return devices[0].Serial;

            using (var f = new Form { Text = "Which phone?", Font = main.Font, AutoScaleMode = AutoScaleMode.None, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowIcon = false,
                StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink })
            {
                int unit = f.Font.Height;
                var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(unit / 2) };
                var list = new ListBox { Width = unit * 26, Height = unit * 8 };
                list.Items.AddRange(devices.Cast<object>().ToArray());
                list.SelectedIndex = 0;
                list.DoubleClick += (s, e) => f.DialogResult = DialogResult.OK;
                var buttons = new FlowLayoutPanel { AutoSize = true };
                var ok = new Button { Text = "Use this one", AutoSize = true, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
                buttons.Controls.Add(ok);
                buttons.Controls.Add(cancel);
                p.Controls.Add(new Label { Text = "More than one phone or emulator is connected:", AutoSize = true });
                p.Controls.Add(list);
                p.Controls.Add(buttons);
                f.Controls.Add(p);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                return f.ShowDialog(owner) == DialogResult.OK ? ((PhoneDevice)list.SelectedItem).Serial : null;
            }
        }

        /// <summary>
        /// Runs an adb install command on the phone. When it fails, says why in plain words and, if the app already on
        /// the phone is in the way, offers to remove that one (only after a clear yes: its data is lost).
        /// </summary>
        public static async Task<bool> Install(MainForm main, string serial, string command, string apk)
        {
            for (bool retried = false; ; retried = true)
            {
                int exitCode = 0;
                var output = new StringBuilder();
                await Task.Factory.StartNew(() => CMD.StartProgram(Adb, "-s \"" + serial + "\" " + command, true, null, output, out exitCode));
                string text;
                lock (output)
                    text = output.ToString();
                if (exitCode == 0 && !text.Contains("Failure ["))
                    return true;

                InstallProblem problem = PhoneTools.ExplainInstall(text);
                main.LogOutput("\n" + Lang.INS_FAIL_MBOX, MainForm.Type.Error);
                main.LogOutput(problem.Text.Replace("\n\n", "\n"), MainForm.Type.Warning);
                string package = problem.Package != "" ? problem.Package : await PackageOf(apk);
                if (!problem.UninstallHelps || retried || !IsPackage(package))
                {
                    MessageBox.Show(main, "The app was not installed.\n\n" + problem.Text + (problem.Code == "" ? "" : "\n\n(" + problem.Code + ")"),
                        Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                if (MessageBox.Show(main, "The app was not installed.\n\n" + problem.Text + "\n\nUninstall " + package + " from the phone now and try again?\n" +
                    "Its data on the phone (login, progress, downloads) will be deleted and can't be brought back.",
                    Program.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return false;
                int uninstallCode = 0;
                await Task.Factory.StartNew(() => CMD.StartProgram(Adb, "-s \"" + serial + "\" uninstall " + package, true, out uninstallCode));
                if (uninstallCode != 0)
                {
                    MessageBox.Show(main, "The app could not be removed. Uninstall it on the phone itself, then try again.", Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
        }

        static bool IsPackage(string s)
        {
            return Regex.IsMatch(s ?? "", @"^[A-Za-z]\w*(\.\w+)+$");
        }

        public static Task<string> PackageOf(string apk)
        {
            return Task.Run(() =>
            {
                if (!File.Exists(apk))
                    return "";
                string s = CMD.ProcessStartWithOutput(Variables.RealPath("Resources\\aapt2.exe"), "dump packagename \"" + apk + "\"").Trim();
                return IsPackage(s) ? s : "";
            });
        }

        /// <summary>Starts the app on the phone and shows why it crashes.</summary>
        public static async Task ShowCrash(MainForm main, string package)
        {
            string serial = await Pick(main, main);
            if (serial != null)
                using (var f = new CrashForm(main.Font, serial, package))
                    f.ShowDialog(main);
        }

        class CrashForm : Form
        {
            readonly string adb;
            readonly TextBox packageBox = new TextBox();
            readonly Button startBtn = new Button { Text = "Start the app and watch", AutoSize = true };
            readonly Button copyBtn = new Button { Text = "Copy for AI or developer", AutoSize = true, Enabled = false };
            readonly Label status = new Label { AutoSize = true };
            readonly Label title = new Label { AutoSize = true };
            readonly TextBox log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill };
            readonly Timer timer = new Timer { Interval = 2000 };
            string since, watched;
            bool busy;

            public CrashForm(Font font, string serial, string package)
            {
                adb = "-s \"" + serial + "\" ";
                Font = font;
                AutoScaleMode = AutoScaleMode.None;
                int unit = font.Height;
                Text = "Why does the app crash? - " + serial;
                ShowIcon = false;
                MinimizeBox = false;
                StartPosition = FormStartPosition.CenterParent;
                Size = new Size(unit * 52, unit * 36);

                var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(unit / 2) };
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                for (int i = 0; i < 3; i++)
                    root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
                packageBox.Text = package;
                packageBox.Width = unit * 18;
                bar.Controls.Add(new Label { Text = "Package name:", AutoSize = true, Padding = new Padding(0, unit / 3, 0, 0) });
                bar.Controls.Add(packageBox);
                bar.Controls.Add(startBtn);
                bar.Controls.Add(copyBtn);
                root.Controls.Add(bar, 0, 0);
                title.Font = new Font(font, FontStyle.Bold);
                title.MaximumSize = status.MaximumSize = new Size(unit * 48, 0);
                status.Padding = new Padding(0, unit / 3, 0, unit / 3);
                root.Controls.Add(title, 0, 1);
                root.Controls.Add(status, 0, 2);
                root.Controls.Add(log, 0, 3);
                Controls.Add(root);
                status.Text = "Install the app first. Then press Start: the app opens on the phone, and when it crashes the reason appears here.";

                startBtn.Click += async (s, e) => await Start();
                copyBtn.Click += (s, e) => Clipboard.SetText("My Android app " + watched + " crashes. Explain in simple words why and what to change.\r\n\r\n" + title.Text + "\r\n\r\n" + log.Text);
                timer.Tick += async (s, e) => await Look();
                FormClosed += (s, e) => timer.Dispose();
            }

            Task<string> Shell(string arguments)
            {
                return Run(adb + arguments);
            }

            async Task Start()
            {
                string package = packageBox.Text.Trim();
                if (!IsPackage(package))
                {
                    status.Text = "Enter the app's package name, for example com.example.app";
                    return;
                }
                startBtn.Enabled = false;
                timer.Stop();
                title.Text = log.Text = "";
                copyBtn.Enabled = false;
                try
                {
                    if (!(await Shell("shell pm path " + package)).Contains("package:"))
                    {
                        Say(package + " is not installed on this phone. Install it first.");
                        return;
                    }
                    // Only what happens from now on, by the phone's own clock. The phone's log is not cleared.
                    string now = (await Shell("shell date +%m-%d_%H:%M:%S")).Trim();
                    if (!Regex.IsMatch(now, @"^\d\d-\d\d_\d\d:\d\d:\d\d$"))
                    {
                        Say("The phone did not answer. Unlock it, check the cable and try again.");
                        return;
                    }
                    since = now.Replace('_', ' ') + ".000";
                    watched = package;
                    await Shell("shell am force-stop " + package);
                    string started = await Shell("shell monkey -p " + package + " -c android.intent.category.LAUNCHER 1");
                    if (started.Contains("not found") && !started.Contains("No activities")) // LDPlayer has no "monkey"
                    {
                        const string icon = "-a android.intent.action.MAIN -c android.intent.category.LAUNCHER ";
                        string activity = PhoneTools.LauncherActivity(await Shell("shell cmd package resolve-activity --brief " + icon + package), package);
                        started = activity == null ? "No activities found" : await Shell("shell \"am start " + icon + "-n '" + activity + "'\"");
                    }
                    if (started.Contains("No activities found"))
                    {
                        Say("This app has no icon to start it with. Open it on the phone another way; it is being watched.");
                    }
                    else
                        Say("The app is starting on the phone. Do there what makes it crash. Waiting ...");
                    if (!IsDisposed)
                        timer.Start();
                }
                finally
                {
                    if (!IsDisposed)
                        startBtn.Enabled = true;
                }
            }

            void Say(string text)
            {
                if (!IsDisposed)
                    status.Text = text;
            }

            async Task Look()
            {
                if (busy)
                    return;
                busy = true;
                try
                {
                    string package = watched;
                    string output = await Shell("logcat -d -b crash,main,system -v threadtime -T \"" + since + "\" AndroidRuntime:V DEBUG:V ActivityManager:V *:S");
                    CrashReport r = PhoneTools.FindCrash(output, package);
                    if (r == null || IsDisposed || !timer.Enabled)
                        return;
                    timer.Stop();
                    title.Text = r.Title.Length > 400 ? r.Title.Substring(0, 400) + " ..." : r.Title;
                    status.Text = r.Hint;
                    log.Text = r.Details;
                    copyBtn.Enabled = true;
                }
                finally
                {
                    busy = false;
                }
            }
        }
    }
}
