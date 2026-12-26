using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace APKEasyTool
{
    /// <summary>"My signing keys": keeps the user's keystores in one place on this computer and backs them up.</summary>
    public class KeysForm : Form
    {
        public static string Folder { get { return Variables.GetPath() + "Keys"; } }

        readonly MainForm main;
        readonly KeyVault vault;
        readonly string java;
        readonly ListView list = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Dock = DockStyle.Fill, ShowItemToolTips = true };
        readonly Label status = new Label { AutoSize = true, Dock = DockStyle.Fill };
        readonly Button use = new Button { Text = "Sign with this key", AutoSize = true };
        readonly Button backup = new Button { Text = "Back up...", AutoSize = true };

        public KeysForm(MainForm main)
        {
            this.main = main;
            java = Apktool.GetJavaPath();
            vault = new KeyVault(Folder);
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.None;
            Text = "My signing keys";
            ShowIcon = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            int unit = Font.Height;
            Size = new Size(unit * 48, unit * 26);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(unit / 2) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++)
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(unit * 45, 0), Text = "An app in a store can only be updated with the key it was first signed with. The keys stay on this computer (" + Folder + "); only your Windows account can read their passwords." }, 0, 0);
            list.Columns.Add("Name", unit * 13);
            list.Columns.Add("In use", unit * 4);
            list.Columns.Add("Added", unit * 7);
            list.Columns.Add("Fingerprint (SHA-256)", unit * 20);
            list.SelectedIndexChanged += (s, e) => use.Enabled = list.SelectedItems.Count == 1;
            list.DoubleClick += (s, e) => UseSelected();
            root.Controls.Add(list, 0, 1);
            status.Padding = new Padding(0, unit / 4, 0, unit / 4);
            root.Controls.Add(status, 0, 2);

            var row1 = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            var addCurrent = new Button { Text = "Add the key I sign with now", AutoSize = true, Enabled = main.useJksCheckBox.Checked && File.Exists(main.jksFileTxtBox.Text) };
            var addFile = new Button { Text = "Add a key file...", AutoSize = true };
            var create = new Button { Text = "Create a new key...", AutoSize = true };
            addCurrent.Click += async (s, e) => await Add(main.jksFileTxtBox.Text, main.jksPass.Text);
            addFile.Click += async (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "Keystore (*.jks, *.keystore, *.p12)|*.jks;*.keystore;*.p12|All files|*.*" })
                    if (d.ShowDialog(this) == DialogResult.OK)
                        await Add(d.FileName, null);
            };
            create.Click += async (s, e) => await CreateKey();
            use.Click += (s, e) => UseSelected();
            row1.Controls.AddRange(new Control[] { use, addCurrent, addFile, create });
            root.Controls.Add(row1, 0, 3);

            var row2 = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            var restore = new Button { Text = "Restore from backup...", AutoSize = true };
            var open = new Button { Text = "Open folder", AutoSize = true };
            backup.Click += async (s, e) => await BackUp();
            restore.Click += async (s, e) => await RestoreKeys();
            open.Click += (s, e) => { Directory.CreateDirectory(Folder); Process.Start("explorer.exe", "\"" + Folder + "\""); };
            row2.Controls.AddRange(new Control[] { backup, restore, open });
            root.Controls.Add(row2, 0, 4);
            Controls.Add(root);
            Fill();
        }

        void Fill()
        {
            list.Items.Clear();
            foreach (SavedKey k in vault.Keys)
            {
                bool current = main.useJksCheckBox.Checked && String.Equals(main.jksFileTxtBox.Text, vault.PathOf(k), StringComparison.OrdinalIgnoreCase);
                string problem = !File.Exists(vault.PathOf(k)) ? " (file missing)" : k.Password == "" ? " (password unknown)" : "";
                list.Items.Add(new ListViewItem(new[] { k.Name + problem, current ? "✔" : "", k.Added, k.Sha256 }) { Tag = k, ToolTipText = k.File });
            }
            use.Enabled = false;
            backup.Enabled = vault.Keys.Count > 0;
            status.ForeColor = vault.NeedsBackup ? Color.FromArgb(150, 80, 0) : SystemColors.GrayText;
            status.Text = vault.Keys.Count == 0 ? "No keys saved yet." : vault.NeedsBackup ? "Not backed up yet. If this computer breaks, these apps can never be updated again: press Back up and keep the file somewhere else too."
                : "All keys are in your last backup.";
        }

        void UseSelected()
        {
            if (list.SelectedItems.Count != 1)
                return;
            var k = (SavedKey)list.SelectedItems[0].Tag;
            if (!File.Exists(vault.PathOf(k)) || k.Password == "")
            {
                Tell("The file or the password of this key is missing. Add the key again, or restore it from a backup.", MessageBoxIcon.Warning);
                return;
            }
            main.jksFileTxtBox.Text = vault.PathOf(k);
            main.jksPass.Text = k.Password;
            main.useJksCheckBox.Checked = true;
            Fill();
        }

        // Asks for the password when it is not known; a key is only stored after Java could open it.
        async Task Add(string file, string password)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            for (;;)
            {
                if (String.IsNullOrEmpty(password))
                {
                    string[] a = Ask("Add " + Path.GetFileName(file), "Add", new[] { "Name in this list:", "*Password of the key file:" }, name);
                    if (a == null)
                        return;
                    name = a[0].Trim() == "" ? name : a[0].Trim();
                    password = a[1];
                }
                KeyTool.Info info = null;
                await Busy(() => info = KeyTool.Inspect(java, file, password));
                if (info == null)
                    return;
                if (info.Error == "")
                {
                    bool known = vault.Keys.Any(k => k.Sha256 == info.Sha256);
                    SavedKey key = null;
                    await Busy(() => key = vault.Add(file, password, name, info.Sha256));
                    Fill();
                    if (known && key != null)
                        Tell("This key is already in the list as \"" + key.Name + "\".", MessageBoxIcon.Information);
                    return;
                }
                Tell(info.Error, MessageBoxIcon.Warning);
                if (info.Error != "The password is wrong.")
                    return;
                password = null;
            }
        }

        async Task CreateKey()
        {
            string[] a = Ask("Create a new key", "Create", new[] { "Name (your name or brand, English letters):", "*Password (6 characters or more):", "*Password again:" }, "");
            if (a == null)
                return;
            if (a[1].Length < 6 || a[1] != a[2])
            {
                Tell(a[1] != a[2] ? "The two passwords are not the same." : "The password needs 6 characters or more.", MessageBoxIcon.Warning);
                return;
            }
            string name = a[0].Trim() == "" ? "My key" : a[0].Trim();
            string temp = Path.Combine(Path.GetTempPath(), "aet_key_" + Guid.NewGuid().ToString("N") + ".jks");
            try
            {
                await Busy(() =>
                {
                    KeyTool.Create(java, temp, a[1], name);
                    KeyTool.Info info = KeyTool.Inspect(java, temp, a[1]);
                    if (info.Error != "")
                        throw new InvalidDataException(info.Error);
                    vault.Add(temp, a[1], name, info.Sha256);
                });
                Fill();
            }
            finally
            {
                try { File.Delete(temp); } catch { }
            }
        }

        async Task BackUp()
        {
            string[] a = Ask("Back up " + vault.Keys.Count + " key(s)", "Next", new[] { "*Choose a password for the backup (8 characters or more):", "*Password again:" }, "",
                "Without this password the backup can't be opened, by nobody. Write it down somewhere safe.");
            if (a == null)
                return;
            if (a[0].Length < 8 || a[0] != a[1])
            {
                Tell(a[0] != a[1] ? "The two passwords are not the same." : "The password needs 8 characters or more.", MessageBoxIcon.Warning);
                return;
            }
            using (var d = new SaveFileDialog { Filter = "Key backup (*.aetkeys)|*.aetkeys", FileName = "signing-keys-" + DateTime.Now.ToString("yyyy-MM-dd") + ".aetkeys" })
            {
                if (d.ShowDialog(this) != DialogResult.OK)
                    return;
                bool ok = false;
                await Busy(() => { vault.Backup(d.FileName, a[0]); ok = true; });
                Fill();
                if (ok)
                    Tell("The backup is ready and was checked:\n" + d.FileName + "\n\nCopy it to a USB stick, another computer or your own cloud storage. It is encrypted with your password.", MessageBoxIcon.Information);
            }
        }

        async Task RestoreKeys()
        {
            using (var d = new OpenFileDialog { Filter = "Key backup (*.aetkeys)|*.aetkeys" })
            {
                if (d.ShowDialog(this) != DialogResult.OK)
                    return;
                string[] a = Ask("Restore " + Path.GetFileName(d.FileName), "Restore", new[] { "*Password of the backup:" }, "");
                if (a == null)
                    return;
                int n = -1;
                await Busy(() => n = vault.Restore(d.FileName, a[0]));
                Fill();
                if (n >= 0)
                    Tell(n == 0 ? "All keys of this backup were already here." : n + " key(s) restored.", MessageBoxIcon.Information);
            }
        }

        // Java and the encryption take a second or two: keep the window alive meanwhile.
        async Task Busy(Action work)
        {
            Enabled = false;
            UseWaitCursor = true;
            string error = null;
            try
            {
                await Task.Run(work);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            Enabled = true;
            UseWaitCursor = false;
            if (error != null)
                Tell(error, MessageBoxIcon.Error);
        }

        void Tell(string text, MessageBoxIcon icon)
        {
            MessageBox.Show(this, text, Program.Name, MessageBoxButtons.OK, icon);
        }

        // One box per label; a label that starts with * is a password. Null = cancelled.
        string[] Ask(string title, string okText, string[] labels, string first, string hint = null)
        {
            int unit = Font.Height;
            using (var f = new Form { Text = title, Font = Font, AutoScaleMode = AutoScaleMode.None, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowIcon = false,
                StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink })
            {
                var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(unit / 2) };
                TextBox[] boxes = labels.Select(l => new TextBox { Width = unit * 22, UseSystemPasswordChar = l[0] == '*' }).ToArray();
                for (int i = 0; i < labels.Length; i++)
                {
                    p.Controls.Add(new Label { Text = labels[i].TrimStart('*'), AutoSize = true });
                    p.Controls.Add(boxes[i]);
                }
                if (labels[0][0] != '*')
                    boxes[0].Text = first;
                if (hint != null)
                    p.Controls.Add(new Label { Text = hint, AutoSize = true, MaximumSize = new Size(unit * 22, 0), ForeColor = Color.FromArgb(150, 80, 0) });
                var buttons = new FlowLayoutPanel { AutoSize = true };
                var ok = new Button { Text = okText, AutoSize = true, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
                buttons.Controls.Add(ok);
                buttons.Controls.Add(cancel);
                p.Controls.Add(buttons);
                f.Controls.Add(p);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                return f.ShowDialog(this) == DialogResult.OK ? boxes.Select(b => b.Text).ToArray() : null;
            }
        }
    }
}
