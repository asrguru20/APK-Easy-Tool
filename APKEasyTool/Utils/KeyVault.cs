using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace APKEasyTool
{
    public class SavedKey
    {
        public string Name = "", File = "", Password = "", Sha256 = "", Added = "";
    }

    /// <summary>
    /// The user's own signing keys in one folder on this computer. Passwords are stored so that only this Windows user
    /// can read them (KeystorePassword); that makes the folder alone useless on another computer, so there is an
    /// encrypted backup file with its own password.
    /// </summary>
    public class KeyVault
    {
        const string ListFile = "keys.xml";
        readonly string dir;
        public readonly List<SavedKey> Keys = new List<SavedKey>();
        public string LastBackup = ""; // fingerprints in the last backup

        public KeyVault(string dir)
        {
            this.dir = dir;
            string list = Path.Combine(dir, ListFile);
            if (!File.Exists(list))
                return;
            XElement root = XDocument.Load(list).Root;
            LastBackup = (string)root.Attribute("backup") ?? "";
            foreach (XElement k in root.Elements("key"))
                Keys.Add(new SavedKey { Name = (string)k.Attribute("name") ?? "", File = (string)k.Attribute("file") ?? "", Sha256 = (string)k.Attribute("sha256") ?? "",
                    Added = (string)k.Attribute("added") ?? "", Password = KeystorePassword.Unprotect((string)k.Attribute("password")) });
        }

        public string PathOf(SavedKey key)
        {
            return Path.Combine(dir, key.File);
        }

        void Save()
        {
            Directory.CreateDirectory(dir);
            var root = new XElement("keys", new XAttribute("backup", LastBackup), Keys.Select(k => new XElement("key", new XAttribute("name", k.Name), new XAttribute("file", k.File),
                new XAttribute("sha256", k.Sha256), new XAttribute("added", k.Added), new XAttribute("password", KeystorePassword.Protect(k.Password)))));
            string list = Path.Combine(dir, ListFile), temp = list + ".tmp";
            new XDocument(root).Save(temp);
            if (File.Exists(list))
                File.Replace(temp, list, null); // never a half-written list
            else
                File.Move(temp, list);
        }

        /// <summary>Copies a checked keystore into the folder. Returns the entry; the same key is not stored twice.</summary>
        public SavedKey Add(string file, string password, string name, string sha256)
        {
            return Add(File.ReadAllBytes(file), Path.GetExtension(file), password, name, sha256, DateTime.Now.ToString("yyyy-MM-dd"));
        }

        SavedKey Add(byte[] data, string extension, string password, string name, string sha256, string added)
        {
            SavedKey same = Keys.FirstOrDefault(k => k.Sha256 == sha256);
            if (same != null && File.Exists(PathOf(same)) && same.Password != "")
                return same;
            Directory.CreateDirectory(dir);
            string safe = Regex.Replace(name, @"[^\w\-. ]", "_").Trim(' ', '.');
            if (safe == "")
                safe = "key";
            if (extension != ".jks" && extension != ".keystore" && extension != ".p12")
                extension = ".jks";
            string file = safe + extension;
            for (int i = 2; File.Exists(Path.Combine(dir, file)); i++)
                file = safe + " " + i + extension;
            File.WriteAllBytes(Path.Combine(dir, file), data);
            if (same != null)
                Keys.Remove(same); // its file or password was lost
            var key = new SavedKey { Name = name, File = file, Password = password, Sha256 = sha256, Added = added };
            Keys.Add(key);
            Save();
            return key;
        }

        string Fingerprints()
        {
            return String.Join(",", Keys.Select(k => k.Sha256).OrderBy(s => s, StringComparer.Ordinal));
        }

        public bool NeedsBackup
        {
            get { return Keys.Count > 0 && LastBackup != Fingerprints(); }
        }

        #region Backup
        // File: magic, salt (16), IV (16), AES-256-CBC data, HMAC-SHA256 over everything before it.
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("AETKEYS1");
        const int Rounds = 300000;

        public void Backup(string target, string password)
        {
            byte[] plain;
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    var root = new XElement("keys");
                    foreach (SavedKey k in Keys)
                    {
                        if (!File.Exists(PathOf(k)) || k.Password == "")
                            throw new InvalidDataException("The file or the password of the key \"" + k.Name + "\" is missing. Add that key again first.");
                        root.Add(new XElement("key", new XAttribute("name", k.Name), new XAttribute("file", k.File), new XAttribute("sha256", k.Sha256), new XAttribute("added", k.Added), new XAttribute("password", k.Password)));
                        using (Stream s = zip.CreateEntry(k.File).Open())
                        {
                            byte[] data = File.ReadAllBytes(PathOf(k));
                            s.Write(data, 0, data.Length);
                        }
                    }
                    using (Stream s = zip.CreateEntry(ListFile).Open())
                        new XDocument(root).Save(s);
                }
                plain = ms.ToArray();
            }
            byte[] file = Encrypt(plain, password);
            Array.Clear(plain, 0, plain.Length);
            string temp = target + ".tmp";
            File.WriteAllBytes(temp, file);
            Decrypt(File.ReadAllBytes(temp), password); // a backup that can't be opened is worse than none
            if (File.Exists(target))
                File.Delete(target);
            File.Move(temp, target);
            LastBackup = Fingerprints();
            Save();
        }

        /// <summary>Adds the keys of a backup that are not here yet. Returns how many were added.</summary>
        public int Restore(string source, string password)
        {
            int added = 0;
            using (var zip = new ZipArchive(new MemoryStream(Decrypt(File.ReadAllBytes(source), password)), ZipArchiveMode.Read))
            {
                XElement root;
                using (Stream s = zip.GetEntry(ListFile).Open())
                    root = XDocument.Load(s).Root;
                foreach (XElement k in root.Elements("key"))
                {
                    byte[] data;
                    using (Stream s = zip.GetEntry((string)k.Attribute("file")).Open())
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        data = ms.ToArray();
                    }
                    string sha = (string)k.Attribute("sha256");
                    bool here = Keys.Any(x => x.Sha256 == sha && File.Exists(PathOf(x)) && x.Password != "");
                    Add(data, Path.GetExtension((string)k.Attribute("file")), (string)k.Attribute("password"), (string)k.Attribute("name"), sha, (string)k.Attribute("added"));
                    if (!here)
                        added++;
                }
            }
            return added;
        }

        static byte[][] Derive(string password, byte[] salt)
        {
            using (var kdf = new Rfc2898DeriveBytes(password, salt, Rounds, HashAlgorithmName.SHA256))
                return new[] { kdf.GetBytes(32), kdf.GetBytes(32) };
        }

        public static byte[] Encrypt(byte[] plain, string password)
        {
            byte[] salt = new byte[16], iv = new byte[16];
            using (var random = RandomNumberGenerator.Create())
            {
                random.GetBytes(salt);
                random.GetBytes(iv);
            }
            byte[][] keys = Derive(password, salt);
            using (var aes = Aes.Create())
            using (var mac = new HMACSHA256(keys[1]))
            {
                aes.Key = keys[0];
                aes.IV = iv;
                byte[] data;
                using (ICryptoTransform t = aes.CreateEncryptor())
                    data = t.TransformFinalBlock(plain, 0, plain.Length);
                byte[] body = Magic.Concat(salt).Concat(iv).Concat(data).ToArray();
                return body.Concat(mac.ComputeHash(body)).ToArray();
            }
        }

        public static byte[] Decrypt(byte[] file, string password)
        {
            int head = Magic.Length + 32;
            if (file.Length < head + 48 || !file.Take(Magic.Length).SequenceEqual(Magic))
                throw new InvalidDataException("This is not a key backup of APK Easy Tool.");
            byte[] body = file.Take(file.Length - 32).ToArray();
            byte[][] keys = Derive(password, file.Skip(Magic.Length).Take(16).ToArray());
            using (var aes = Aes.Create())
            using (var mac = new HMACSHA256(keys[1]))
            {
                if (!mac.ComputeHash(body).SequenceEqual(file.Skip(body.Length)))
                    throw new CryptographicException("Wrong password, or the backup file is damaged.");
                aes.Key = keys[0];
                aes.IV = file.Skip(Magic.Length + 16).Take(16).ToArray();
                using (ICryptoTransform t = aes.CreateDecryptor())
                    return t.TransformFinalBlock(body, head, body.Length - head);
            }
        }
        #endregion
    }
}
