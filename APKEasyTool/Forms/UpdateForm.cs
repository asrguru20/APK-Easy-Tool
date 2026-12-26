using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Windows.Forms;

namespace APKEasyTool
{
    public partial class UpdateForm : Form
    {
        private static MainForm main;
        ReleaseInfo latest;
        WebClient download;

        public UpdateForm(MainForm Main)
        {
            main = Main;
        }

        public UpdateForm()
        {
            InitializeComponent();

            Text = Lang.Localize("update_title", Text);
            // The language files still name the original author's XDA page and Bitbucket server here.
            dlXdaLbl.Text = "GitHub releases";
            label2.Text = "Downloaded from GitHub";
            label75.Text = Lang.Localize("changelog_lbl", label75.Text);
            label1.Text = Lang.Localize("down_lbl", label1.Text);
            cloBtn.Text = Lang.Localize("close_btn", cloBtn.Text);
            dlBtn.Text = Lang.Localize("down_lbl", dlBtn.Text);
            yourVerLbl.Text = Lang.Localize("update_cli_ver", "Your version: ") + " " + Program.Version;
            newVerLbl.Text = Lang.Localize("update_svr_ver", "Latest version: ") + " ...";
            richTextBox1.ReadOnly = true;
            dlBtn.Enabled = false;
            staLbl.Text = Lang.CHK_FOR_UPDATE;

            StartPosition = FormStartPosition.Manual;
            Location = new Point(main.Location.X + 30, main.Location.Y + 30);
            FormClosed += (s, e) => { if (download != null) download.CancelAsync(); };
            backgroundWorker1.RunWorkerAsync();
        }

        private void dlXdaLbl_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            Process.Start(Updates.ReleasesPage);
        }

        private void backgroundWorker1_DoWork(object sender, DoWorkEventArgs e)
        {
            e.Result = Updates.Latest();
        }

        private void backgroundWorker1_RunWorkerCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            if (IsDisposed)
                return;
            if (e.Error != null)
            {
                newVerLbl.Text = Lang.Localize("update_svr_ver", "Latest version: ") + " ?";
                staLbl.Text = Lang.Localize("update_error", "Could not connect to the server");
                richTextBox1.Text = e.Error.Message + "\n\n" + Updates.ReleasesPage;
                return;
            }
            latest = (ReleaseInfo)e.Result;
            newVerLbl.Text = Lang.Localize("update_svr_ver", "Latest version: ") + " " + latest.Version;
            richTextBox1.Text = latest.Notes;
            bool newer = Updates.IsNewer(latest.Version, Program.Version);
            staLbl.Text = newer ? Lang.Localize("ready_stat_lbl", "Ready.") : Lang.NO_UPDATE;
            dlBtn.Enabled = newer && latest.FileUrl != "";
        }

        private void porBtn_Click(object sender, EventArgs e)
        {
            dlBtn.Enabled = false;
            staLbl.Text = Lang.DOWNLOADING_LBL;
            try
            {
                string dir = Path.Combine(Variables.TempPath, "Update");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, latest.FileName);
                download = Updates.Client();
                download.DownloadProgressChanged += (s, a) => { if (!IsDisposed) progressBar1.Value = a.ProgressPercentage; };
                download.DownloadFileCompleted += (s, a) => Downloaded(file, a);
                download.DownloadFileAsync(new Uri(latest.FileUrl), file);
            }
            catch (Exception ex)
            {
                Failed(ex.Message);
            }
        }

        void Downloaded(string file, AsyncCompletedEventArgs e)
        {
            if (IsDisposed || e.Cancelled)
                return;
            if (e.Error != null)
            {
                Failed(e.Error.Message);
                return;
            }
            try
            {
                if (!Updates.IsIntact(file, latest))
                {
                    File.Delete(file);
                    Failed("The downloaded file is damaged. Please try again.");
                    return;
                }
                dlBtn.Enabled = true;
                staLbl.Text = Lang.DOWN_OK_LBL;
                // A running program can't replace itself: show the new files and where they go.
                Process.Start(file);
                Process.Start("explorer.exe", "\"" + Variables.RealPath().TrimEnd('\\') + "\"");
                MessageBox.Show(this, "The new version was downloaded and opened.\n\n1. Close APK Easy Tool.\n2. Copy everything from the zip over this folder and replace the files:\n" +
                    Variables.RealPath(), Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Failed(ex.Message);
            }
        }

        void Failed(string message)
        {
            Debug.WriteLine(message);
            dlBtn.Enabled = true;
            progressBar1.Value = 0;
            staLbl.Text = Lang.Localize("ready_stat_lbl", "Ready.");
            MessageBox.Show(this, message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void cloBtn_Click(object sender, EventArgs e)
        {
            Close();
        }
    }
}
