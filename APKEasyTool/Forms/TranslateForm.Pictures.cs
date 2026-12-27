using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace APKEasyTool
{
    // "Pictures" tab: buttons and titles whose words are part of a picture.
    public partial class TranslateForm
    {
        readonly TabPage picturesPage = new TabPage();
        readonly ListView picList = new ListView();
        readonly TextBox picSearch = new TextBox();
        readonly CheckBox picAllChk = new CheckBox();
        readonly Button picReplaceBtn = new Button();
        readonly Button picSaveBtn = new Button();
        readonly Button picRestoreBtn = new Button();
        readonly Label picStatus = new Label();
        List<PictureSwap.Picture> pictures = new List<PictureSwap.Picture>();
        string picturesOf;
        int picRound; // a newer list stops the loading of older previews
        const int PicLimit = 400;

        Control BuildPicturesPage()
        {
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
            for (int i = 0; i < 6; i++)
                page.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            page.Controls.Add(Header("Pictures with words"), 0, 0);
            page.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(S(820), 0),
                Text = "Games often draw their buttons and titles as pictures. Save a picture, put your words on it in any picture program, then replace it here: " +
                    "all sizes and languages of it are replaced together. Pictures the app has in several languages come first; they nearly always contain words."
            }, 0, 1);

            var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            bar.Controls.Add(new Label { Text = "Search:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            picSearch.Width = S(200);
            picSearch.TextChanged += (s, e) => ShowPictures();
            bar.Controls.Add(picSearch);
            picAllChk.Text = "Show all pictures";
            picAllChk.AutoSize = true;
            picAllChk.Padding = new Padding(6, 4, 0, 0);
            picAllChk.CheckedChanged += (s, e) => ShowPictures();
            bar.Controls.Add(picAllChk);
            page.Controls.Add(bar, 0, 2);

            picList.Dock = DockStyle.Fill;
            picList.View = View.LargeIcon;
            picList.MultiSelect = false;
            picList.HideSelection = false;
            picList.ShowItemToolTips = true;
            picList.LargeImageList = new ImageList { ImageSize = new Size(Math.Min(256, S(150)), Math.Min(256, S(80))), ColorDepth = ColorDepth.Depth32Bit };
            picList.SelectedIndexChanged += (s, e) => UpdatePictureButtons();
            picList.DoubleClick += (s, e) => ReplacePicture();
            page.Controls.Add(picList, 0, 3);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            picSaveBtn.Text = "Save picture as...";
            picSaveBtn.Click += (s, e) => SavePicture();
            picReplaceBtn.Text = "Replace with picture...";
            picReplaceBtn.Font = new Font(Font, FontStyle.Bold);
            picReplaceBtn.Click += (s, e) => ReplacePicture();
            picRestoreBtn.Text = "Original picture";
            picRestoreBtn.Click += (s, e) => PictureAction("Restoring", p => PictureSwap.Restore(projectDir, p));
            foreach (Button b in new[] { picSaveBtn, picReplaceBtn, picRestoreBtn })
            {
                b.AutoSize = true;
                b.Enabled = false;
                buttons.Controls.Add(b);
            }
            page.Controls.Add(buttons, 0, 4);
            picStatus.AutoSize = true;
            picStatus.MaximumSize = new Size(S(820), 0);
            picStatus.ForeColor = SystemColors.GrayText;
            page.Controls.Add(picStatus, 0, 5);
            return page;
        }

        PictureSwap.Picture SelectedPicture()
        {
            return picList.SelectedItems.Count == 0 ? null : picList.SelectedItems[0].Tag as PictureSwap.Picture;
        }

        void UpdatePictureButtons()
        {
            PictureSwap.Picture p = SelectedPicture();
            picSaveBtn.Enabled = picReplaceBtn.Enabled = p != null;
            picRestoreBtn.Enabled = p != null && p.Changed;
        }

        async void LoadPictures(bool again)
        {
            if (projectDir == null || !again && picturesOf == projectDir)
                return;
            string dir = projectDir;
            picturesOf = dir;
            pictures = new List<PictureSwap.Picture>();
            ShowPictures();
            picStatus.Text = "Looking for pictures...";
            try
            {
                List<PictureSwap.Picture> found = await Task.Run(() => PictureSwap.Find(dir));
                if (dir != projectDir || IsDisposed)
                    return;
                pictures = found;
                ShowPictures();
            }
            catch (Exception ex)
            {
                if (dir == projectDir && !IsDisposed)
                    picStatus.Text = "The pictures can't be read: " + ex.Message;
            }
        }

        async void ShowPictures()
        {
            int round = ++picRound;
            string dir = projectDir, find = picSearch.Text.Trim();
            PictureSwap.Picture selected = SelectedPicture();
            List<PictureSwap.Picture> all = pictures.Where(p => (picAllChk.Checked || find != "" || p.LikelyText) && p.Main.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0).ToList(), shown = all.Take(PicLimit).ToList();
            picList.BeginUpdate();
            picList.Items.Clear();
            picList.LargeImageList.Images.Clear();
            foreach (PictureSwap.Picture p in shown)
            {
                var item = new ListViewItem((p.Changed ? "✔ " : "") + p.Name) { Tag = p, ToolTipText = p.Main + "\n" + p.Files.Count + " files" + (p.Languages > 0 ? ", also in " + p.Languages + " other languages" : "") };
                picList.Items.Add(item);
                if (selected != null && selected.Main == p.Main)
                    item.Selected = true;
            }
            picList.EndUpdate();
            UpdatePictureButtons();
            picStatus.Text = pictures.Count == 0 ? "No pictures found." : shown.Count + " of " + pictures.Count + " pictures shown" + (all.Count > shown.Count ? " (use the search to see others)" : "") +
                ". ✔ = replaced. After replacing, press Compile in the main window.";
            Size size = picList.LargeImageList.ImageSize;
            for (int i = 0; i < shown.Count; i++)
            {
                string file = Path.Combine(dir, shown[i].Main);
                Bitmap small = await Task.Run(() => Thumbnail(file, size));
                if (round != picRound || IsDisposed)
                {
                    small.Dispose();
                    return;
                }
                picList.LargeImageList.Images.Add(small);
                picList.Items[i].ImageIndex = i;
            }
        }

        static Bitmap Thumbnail(string file, Size size)
        {
            var b = new Bitmap(size.Width, size.Height);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.FromArgb(150, 165, 180)); // white and black words both show on it
                try
                {
                    using (Image i = PictureSwap.Load(file))
                    using (Bitmap f = PictureSwap.Fit(i, size, true))
                        g.DrawImage(f, 0, 0, size.Width, size.Height);
                }
                catch
                {
                    g.DrawString("?", SystemFonts.CaptionFont, Brushes.White, 4, 4);
                }
            }
            return b;
        }

        void SavePicture()
        {
            PictureSwap.Picture p = SelectedPicture();
            if (p == null)
                return;
            using (var sfd = new SaveFileDialog { FileName = Path.GetFileName(p.Main), Filter = "This picture|*" + Path.GetExtension(p.Main) })
                if (sfd.ShowDialog(this) == DialogResult.OK)
                    try
                    {
                        File.Copy(Path.Combine(projectDir, p.Main), sfd.FileName, true);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "The picture could not be saved:\n" + ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
        }

        void ReplacePicture()
        {
            if (SelectedPicture() == null)
                return;
            using (var ofd = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.webp", Title = "New picture (same shape as the old one looks best)" })
                if (ofd.ShowDialog(this) == DialogResult.OK)
                    PictureAction("Replacing", p =>
                    {
                        using (Image i = AppEditTools.LoadImage(ofd.FileName))
                            PictureSwap.Replace(projectDir, p, i);
                    });
        }

        void PictureAction(string what, Action<PictureSwap.Picture> action)
        {
            PictureSwap.Picture p = SelectedPicture();
            if (p == null)
                return;
            try
            {
                Cursor = Cursors.WaitCursor;
                action(p);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, what + " the picture failed:\n" + ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
            p.Changed = p.Files.Any(f => File.Exists(Path.Combine(projectDir, PictureSwap.BackupDirName, f)));
            ShowPictures();
        }
    }
}
