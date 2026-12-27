using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml;

namespace APKEasyTool
{
    // "Links" tab: web pages, e-mail addresses and store pages the app opens, with the words and picture of their buttons.
    public partial class TranslateForm
    {
        readonly TabPage linksPage = new TabPage();
        readonly ListView linkList = new ListView();
        readonly TextBox linkSearch = new TextBox();
        readonly CheckBox linkAllChk = new CheckBox();
        readonly TextBox linkLabelBox = new TextBox();
        readonly TextBox linkValueBox = new TextBox();
        readonly CheckBox linkSameChk = new CheckBox();
        readonly PictureBox linkPic = new PictureBox();
        readonly Button linkApplyBtn = new Button();
        readonly Button linkPicBtn = new Button();
        readonly Button linkOriginalBtn = new Button();
        readonly Button linkOpenBtn = new Button();
        readonly Label linkNote = new Label();
        readonly Label linkStatus = new Label();
        List<AppLink> links = new List<AppLink>();
        List<PictureSwap.Picture> linkPictures = new List<PictureSwap.Picture>();
        string linksOf;
        CancellationTokenSource linkStop;

        Control BuildLinksPage()
        {
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7 };
            for (int i = 0; i < 7; i++)
                page.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            page.Controls.Add(Header("Links and e-mail addresses"), 0, 0);
            page.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(S(820), 0),
                Text = "Everything the app opens outside itself: web pages, e-mail addresses, store pages. The words are those of the button in the app, where they could be found. " +
                    "Select one to give it a new address, new words or a new picture. Changes are written to the app at once."
            }, 0, 1);

            var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            bar.Controls.Add(new Label { Text = "Search:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            linkSearch.Width = S(200);
            linkSearch.TextChanged += (s, e) => ShowLinks(null);
            bar.Controls.Add(linkSearch);
            linkAllChk.Text = "Also show addresses only the app itself and its libraries use";
            linkAllChk.AutoSize = true;
            linkAllChk.Padding = new Padding(6, 4, 0, 0);
            linkAllChk.CheckedChanged += (s, e) => LoadLinks(true);
            bar.Controls.Add(linkAllChk);
            page.Controls.Add(bar, 0, 2);

            linkList.Dock = DockStyle.Fill;
            linkList.View = View.Details;
            linkList.FullRowSelect = true;
            linkList.MultiSelect = false;
            linkList.HideSelection = false;
            linkList.ShowItemToolTips = true;
            linkList.SmallImageList = new ImageList { ImageSize = new Size(S(28), S(28)), ColorDepth = ColorDepth.Depth32Bit };
            linkList.Columns.Add("Words in the app", S(230));
            linkList.Columns.Add("Goes to", S(330));
            linkList.Columns.Add("Kind", S(90));
            linkList.Columns.Add("Found in", S(150));
            linkList.SelectedIndexChanged += (s, e) => ShowLink();
            page.Controls.Add(linkList, 0, 3);

            var edit = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 3 };
            edit.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            edit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            edit.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            edit.Controls.Add(Lbl("Words:"), 0, 0);
            edit.Controls.Add(Lbl("Goes to:"), 0, 1);
            linkLabelBox.Dock = linkValueBox.Dock = DockStyle.Fill;
            edit.Controls.Add(linkLabelBox, 1, 0);
            edit.Controls.Add(linkValueBox, 1, 1);
            linkSameChk.AutoSize = true;
            edit.Controls.Add(linkSameChk, 1, 2);
            linkPic.Size = new Size(S(72), S(72));
            linkPic.SizeMode = PictureBoxSizeMode.Zoom;
            linkPic.BackColor = Color.FromArgb(150, 165, 180); // white and black pictures both show on it
            edit.Controls.Add(linkPic, 2, 0);
            edit.SetRowSpan(linkPic, 3);
            page.Controls.Add(edit, 0, 4);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            linkApplyBtn.Text = "Change";
            linkApplyBtn.Font = new Font(Font, FontStyle.Bold);
            linkApplyBtn.Click += (s, e) => ChangeLink();
            linkPicBtn.Text = "New picture...";
            linkPicBtn.Click += (s, e) => ChangeLinkPicture();
            linkOriginalBtn.Text = "Original";
            linkOriginalBtn.Click += (s, e) => RestoreLink();
            linkOpenBtn.Text = "Open to see";
            linkOpenBtn.Click += (s, e) => OpenLink();
            foreach (Button b in new[] { linkApplyBtn, linkPicBtn, linkOriginalBtn, linkOpenBtn })
            {
                b.AutoSize = true;
                buttons.Controls.Add(b);
            }
            linkNote.AutoSize = true;
            linkNote.MaximumSize = new Size(S(480), 0);
            linkNote.Padding = new Padding(6, 6, 0, 0);
            buttons.Controls.Add(linkNote);
            page.Controls.Add(buttons, 0, 5);
            linkStatus.AutoSize = true;
            linkStatus.MaximumSize = new Size(S(820), 0);
            linkStatus.ForeColor = SystemColors.GrayText;
            page.Controls.Add(linkStatus, 0, 6);
            FormClosed += (s, e) => { if (linkStop != null) linkStop.Cancel(); };
            ShowLink();
            return page;
        }

        AppLink SelectedLink()
        {
            return linkList.SelectedItems.Count == 0 ? null : linkList.SelectedItems[0].Tag as AppLink;
        }

        PictureSwap.Picture PictureOf(AppLink l)
        {
            if (l == null || l.Picture == null)
                return null;
            string folder = l.PictureInRes ? "res/" : "assets/";
            return linkPictures.Where(p => p.Main.StartsWith(folder) && p.Name.Equals(l.Picture, StringComparison.OrdinalIgnoreCase)).OrderByDescending(p => p.Files.Count).FirstOrDefault();
        }

        async void LoadLinks(bool again, AppLink select = null)
        {
            if (projectDir == null || !again && linksOf == projectDir)
                return;
            string dir = projectDir, lang = loadedLang;
            bool everything = linkAllChk.Checked;
            linksOf = dir;
            if (linkStop != null)
                linkStop.Cancel();
            var stop = linkStop = new CancellationTokenSource();
            linkStatus.Text = everything ? "Looking through the whole app, this can take a minute..." : "Looking for links...";
            try
            {
                List<PictureSwap.Picture> pics = null;
                List<AppLink> found = await Task.Run(() =>
                {
                    pics = PictureSwap.Find(dir);
                    return AppLinks.Find(dir, everything, lang, stop.Token);
                });
                if (stop != linkStop || dir != projectDir || IsDisposed)
                    return;
                links = found;
                linkPictures = pics;
                ShowLinks(select);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (stop == linkStop && !IsDisposed)
                    linkStatus.Text = "The links can't be read: " + ex.Message;
            }
        }

        static bool SamePlace(AppLink a, AppLink b)
        {
            return a.Places[0].File == b.Places[0].File && a.Places[0].Kind == b.Places[0].Kind && a.Places[0].Number == b.Places[0].Number;
        }

        void ShowLinks(AppLink select)
        {
            select = select ?? SelectedLink();
            string find = linkSearch.Text.Trim();
            List<AppLink> shown = links.Where(l => (l.Label + "\n" + l.Value).IndexOf(find, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            linkList.BeginUpdate();
            linkList.Items.Clear();
            linkList.SmallImageList.Images.Clear();
            foreach (AppLink l in shown)
            {
                string file = l.Places[0].File;
                PictureSwap.Picture p = PictureOf(l);
                var item = new ListViewItem((l.Changed || p != null && p.Changed ? "✔ " : "") + l.Label) { Tag = l, ToolTipText = l.Value + "\n" + String.Join("\n", l.Places.Take(8).Select(x => x.File).Distinct().ToArray()) };
                item.SubItems.Add(l.Value);
                item.SubItems.Add(l.Type);
                item.SubItems.Add(file.Substring(file.LastIndexOf('/') + 1) + (l.Places.Count > 1 ? " +" + (l.Places.Count - 1) : ""));
                if (p != null)
                {
                    linkList.SmallImageList.Images.Add(Thumbnail(Path.Combine(projectDir, p.Main), linkList.SmallImageList.ImageSize));
                    item.ImageIndex = linkList.SmallImageList.Images.Count - 1;
                }
                linkList.Items.Add(item);
                if (select != null && SamePlace(l, select))
                {
                    item.Selected = true;
                    item.EnsureVisible();
                }
            }
            linkList.EndUpdate();
            linkStatus.Text = links.Count == 0 ? "No links found." : (shown.Count < links.Count ? shown.Count + " of " : "") + links.Count + " entries. ✔ = changed. Afterwards press Compile in the main window." +
                (linkAllChk.Checked ? " Addresses the app uses to get its data are here too: leave those alone unless you know what they do." : "");
            ShowLink();
        }

        void ShowLink()
        {
            AppLink l = SelectedLink();
            PictureSwap.Picture p = PictureOf(l);
            if (linkPic.Image != null)
                linkPic.Image.Dispose();
            linkPic.Image = null;
            linkPic.Visible = p != null;
            if (p != null)
                try { linkPic.Image = PictureSwap.Load(Path.Combine(projectDir, p.Main)); }
                catch (Exception) { linkPic.Visible = false; }
            linkLabelBox.Text = l == null ? "" : l.Label;
            linkLabelBox.RightToLeft = Regex.IsMatch(linkLabelBox.Text, @"[\u0590-\u08FF]") ? RightToLeft.Yes : RightToLeft.No;
            linkValueBox.Text = l == null ? "" : l.Value;
            linkLabelBox.Enabled = l != null && l.LabelEditable;
            linkValueBox.Enabled = linkApplyBtn.Enabled = l != null;
            linkPicBtn.Enabled = p != null;
            linkOriginalBtn.Enabled = l != null && (l.Changed || p != null && p.Changed);
            linkOpenBtn.Enabled = l != null && Regex.IsMatch(l.Value, "^https?://") && !l.Value.Contains("%s");
            int others = l == null ? 0 : links.Count(x => x != l && x.Value == l.Value);
            linkSameChk.Visible = others > 0;
            linkSameChk.Checked = false;
            linkSameChk.Text = "Change the address in the " + others + " other " + (others == 1 ? "entry" : "entries") + " that have it, too";
            linkNote.Text = l != null && l.Continued ? "The app itself writes something behind this address, often its package name (" + l.Value + "...). End the new one so that this fits, for example with ?app=" : l == null || l.LabelEditable ? "" : l.Label == "" ? "The words of this one were not found." :
                l.Label.StartsWith("(") ? "Name of the text in the app; the words can be changed in the Texts tab." : "These words are part of a longer text: change them in the Texts tab.";
        }

        void LinkAction(Action action, AppLink select)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                action();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Changing the link failed:\n" + ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
            LoadLinks(true, select);
        }

        void ChangeLink()
        {
            AppLink l = SelectedLink();
            if (l == null)
                return;
            string value = linkValueBox.Text.Trim(), label = linkLabelBox.Text.Trim();
            bool newValue = value != l.Value, newLabel = l.LabelEditable && label != l.Label;
            List<AppLink> all = linkSameChk.Visible && linkSameChk.Checked ? links.Where(x => x.Value == l.Value).ToList() : new List<AppLink> { l };
            string problem = newValue ? all.Select(x => AppLinks.Problem(x, value)).FirstOrDefault(x => x != null) : null;
            if (problem == null && newLabel && label == "")
                problem = "Write the words for this link.";
            if (problem == null && newLabel && l.LabelString != null && currentSource != TextSource.Android && table != null)
                problem = "These words are among the Android texts: choose those as the source in the Texts tab first.";
            if (problem != null)
            {
                MessageBox.Show(this, problem, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!newValue && !newLabel)
                return;
            LinkAction(() =>
            {
                if (newLabel)
                {
                    if (l.LabelString != null)
                        SetLinkString(l.LabelString, label);
                    else
                        AppLinks.Change(projectDir, l.LabelPlaces, label);
                }
                if (newValue)
                    AppLinks.Change(projectDir, all.SelectMany(x => x.Places), value);
            }, l);
        }

        // Words that are one of the app's texts are changed where the translation is, so both tabs agree.
        void SetLinkString(string name, string words)
        {
            DataRow row = table == null ? null : table.Rows.Cast<DataRow>().FirstOrDefault(r => (string)r["Name"] == name);
            if (row == null)
                throw new Exception("The text \"" + name + "\" is not in the list of the Texts tab.");
            string before = row["Translation"] as string ?? "";
            row["Translation"] = words;
            if (!SaveStrings(true) || lastRejected != null && lastRejected.Any(x => x.StartsWith(name + ":")))
            {
                row["Translation"] = before;
                throw new Exception(lastSaveError ?? "The new words can't be used here.");
            }
            AppLinks.RememberString(projectDir, name, before, words);
            // An app that was translated before has the same words as its default text, which phones in other languages show.
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.Load(DefaultStringsPath);
            XmlElement el = FindString(doc, name);
            if (el != null && before != "" && ToDisplay(el.InnerXml).Trim() == before.Trim())
            {
                SetValue(el, words);
                SaveXml(doc, DefaultStringsPath);
            }
        }

        void RestoreLink()
        {
            AppLink l = SelectedLink();
            if (l == null)
                return;
            PictureSwap.Picture p = PictureOf(l);
            LinkAction(() =>
            {
                string before = l.LabelString == null ? null : AppLinks.OriginalString(projectDir, l.LabelString);
                if (before != null && currentSource == TextSource.Android)
                    SetLinkString(l.LabelString, before);
                AppLinks.Change(projectDir, l.Places.Concat(l.LabelPlaces), null);
                if (p != null && p.Changed)
                    PictureSwap.Restore(projectDir, p);
            }, l);
        }

        void ChangeLinkPicture()
        {
            AppLink l = SelectedLink();
            PictureSwap.Picture p = PictureOf(l);
            if (p == null)
                return;
            using (var ofd = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.webp", Title = "New picture (same shape as the old one looks best)" })
                if (ofd.ShowDialog(this) == DialogResult.OK)
                    LinkAction(() =>
                    {
                        using (Image i = AppEditTools.LoadImage(ofd.FileName))
                            PictureSwap.Replace(projectDir, p, i);
                        picturesOf = null; // the Pictures tab reads again
                    }, l);
        }

        void OpenLink()
        {
            AppLink l = SelectedLink();
            if (l != null && Regex.IsMatch(l.Value, "^https?://"))
                try { Process.Start(l.Value); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }
}
