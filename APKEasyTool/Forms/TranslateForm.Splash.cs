using System;
using System.Drawing;
using System.Windows.Forms;

namespace APKEasyTool
{
    // Splash screen part of the "Icon, splash and package" tab.
    public partial class TranslateForm
    {
        readonly PictureBox splashBox = new PictureBox();
        readonly Button splashColorBtn = new Button();
        readonly RadioButton splashIconRadio = new RadioButton();
        readonly RadioButton splashFileRadio = new RadioButton();
        readonly RadioButton splashPlainRadio = new RadioButton();
        readonly Button splashApplyBtn = new Button();
        readonly Button splashRestoreBtn = new Button();
        readonly Label splashInfo = new Label();
        Color splashColor = Color.White;
        string splashLogoPath;

        void AddSplashControls(TableLayoutPanel page)
        {
            page.Controls.Add(Header("Splash screen (shown while the app opens)"));
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            splashBox.Size = new Size(S(108), S(192));
            splashBox.BorderStyle = BorderStyle.FixedSingle;
            row.Controls.Add(splashBox);

            var options = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            splashColorBtn.AutoSize = true;
            splashColorBtn.Click += (s, e) =>
            {
                using (var d = new ColorDialog { Color = splashColor, FullOpen = true })
                    if (d.ShowDialog(this) == DialogResult.OK)
                    {
                        splashColor = d.Color;
                        ShowSplash();
                    }
            };
            splashIconRadio.Text = "Logo: the app icon (the new one, if you chose one above)";
            splashFileRadio.Text = "Logo: another picture...";
            splashPlainRadio.Text = "No logo, only the color";
            options.Controls.Add(splashColorBtn);
            foreach (RadioButton r in new[] { splashIconRadio, splashFileRadio, splashPlainRadio })
            {
                r.AutoSize = true;
                options.Controls.Add(r);
            }
            splashIconRadio.Checked = true;
            splashIconRadio.Click += (s, e) => ShowSplash();
            splashPlainRadio.Click += (s, e) => ShowSplash();
            splashFileRadio.Click += (s, e) => ChooseSplashLogo();

            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            splashApplyBtn.Text = "Change splash screen";
            splashApplyBtn.AutoSize = true;
            splashApplyBtn.Font = new Font(Font, FontStyle.Bold);
            splashApplyBtn.Click += ApplySplash_Click;
            splashRestoreBtn.Text = "Restore the app's own";
            splashRestoreBtn.AutoSize = true;
            splashRestoreBtn.Click += RestoreSplash_Click;
            buttons.Controls.Add(splashApplyBtn);
            buttons.Controls.Add(splashRestoreBtn);
            options.Controls.Add(buttons);
            row.Controls.Add(options);
            page.Controls.Add(row);

            splashInfo.AutoSize = true;
            splashInfo.MaximumSize = new Size(S(760), 0);
            splashInfo.ForeColor = SystemColors.GrayText;
            page.Controls.Add(splashInfo);
        }

        void ChooseSplashLogo()
        {
            using (var ofd = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.webp", Title = "Choose the splash logo (a PNG without background looks best)" })
            {
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        AppEditTools.LoadImage(ofd.FileName).Dispose();
                        splashLogoPath = ofd.FileName;
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "This picture can't be opened:\n" + ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }
            if (splashLogoPath == null)
                splashIconRadio.Checked = true;
            ShowSplash();
        }

        // A copy, which the caller disposes; null = plain.
        Image SplashLogo()
        {
            if (splashPlainRadio.Checked)
                return null;
            if (splashFileRadio.Checked && splashLogoPath != null)
                return AppEditTools.LoadImage(splashLogoPath);
            Image icon = newIconBox.Image ?? currentIconBox.Image;
            return icon == null ? null : new Bitmap(icon);
        }

        void ShowSplash()
        {
            splashColorBtn.Text = "Color: " + SplashScreen.Hex(splashColor) + " ...";
            try
            {
                using (Image logo = SplashLogo())
                    SetImage(splashBox, SplashScreen.Preview(splashColor, logo, splashBox.ClientSize.Width, splashBox.ClientSize.Height));
            }
            catch
            {
                SetImage(splashBox, null);
            }
        }

        void LoadSplash()
        {
            splashLogoPath = null;
            splashIconRadio.Checked = true;
            splashColor = Color.White;
            try
            {
                SplashScreen.Info info = SplashScreen.Read(projectDir);
                bool applied = SplashScreen.IsApplied(projectDir);
                splashApplyBtn.Enabled = info.Found;
                splashRestoreBtn.Enabled = applied;
                splashColor = SplashScreen.ColorOf(info.Color) ?? Color.White;
                splashInfo.Text = !info.Found ? "This app has no start screen, so there is no splash screen to change."
                    : (applied ? "✔ Changed in this project. If you haven't yet, press Compile in the main window.\n" : "") +
                    (info.OldAndroidToo ? "Works on all Android versions." : "Works on Android 12 and newer. On older phones this app has no separate splash picture, so nothing changes there.") +
                    (info.OwnPage == "" ? "" : "\n" + info.OwnPage + ": that may still appear after this screen; it can't be changed here.") +
                    "\nAndroid 12 and newer always show a short splash screen, so it can be made plain but not removed. The app's code is not touched.";
            }
            catch (Exception ex)
            {
                splashApplyBtn.Enabled = false;
                splashRestoreBtn.Enabled = projectDir != null && SplashScreen.IsApplied(projectDir);
                splashInfo.Text = "The splash screen can't be read: " + ex.Message;
            }
            ShowSplash();
        }

        void ApplySplash_Click(object sender, EventArgs e)
        {
            try
            {
                bool plain = splashPlainRadio.Checked;
                string path = splashFileRadio.Checked ? splashLogoPath : null;
                using (Image logo = SplashLogo())
                {
                    if (logo == null && !plain)
                    {
                        MessageBox.Show(this, "The app icon can't be shown here. Choose a picture or \"No logo\".", Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    SplashScreen.Apply(projectDir, splashColor, logo);
                }
                LoadSplash();
                splashPlainRadio.Checked = plain;
                if (path != null)
                {
                    splashLogoPath = path;
                    splashFileRadio.Checked = true;
                }
                ShowSplash();
                MessageBox.Show(this, "✔ The splash screen is changed in this project.\n\nNext: press Compile in the main window, then install the app and open it.", Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Changing the splash screen failed:\n" + ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                LoadSplash();
            }
        }

        void RestoreSplash_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, "Put the app's own splash screen back?", Program.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            try
            {
                SplashScreen.Restore(projectDir);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Restore failed:\n" + ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            LoadSplash();
        }
    }
}
