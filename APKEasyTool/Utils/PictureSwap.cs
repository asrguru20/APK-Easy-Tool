using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    /// <summary>
    /// Pictures of an app, for the ones with words on them. The same picture usually exists in several sizes and
    /// languages (sd/settingsButton.png, ipad/settingsButton-FR.png ...): they are one entry here and replaced together,
    /// each in its own size. The originals are kept in aet_backup_pics.
    /// </summary>
    public static class PictureSwap
    {
        public const string BackupDirName = "aet_backup_pics";

        public class Picture
        {
            public string Name;                             // as shown
            public string Main;                             // largest file without a language: relative path
            public List<string> Files = new List<string>(); // relative paths, all sizes and languages
            public int Languages;                           // how many languages have their own: a sure sign of words
            public bool Changed;
            public bool LikelyText { get { return Languages > 0 || WordName.IsMatch(Name); } }
        }

        static readonly Regex WordName = new Regex(@"button|btn|title|label|text|banner|menu|logo|word|tutorial|help", RegexOptions.IgnoreCase);
        static readonly Regex SizeFolder = new Regex(@"^(x{0,3}hdpi|[lmh]dpi|tvdpi|sd|hd|uhd|fhd|sdr|hdr|ipad|ipadhdr?|iphone|iphonehd|retina|[1-4]x|small|medium|large|xlarge|\d{3,4}(x\d{3,4})?)$", RegexOptions.IgnoreCase);
        static readonly Regex SizeSuffix = new Regex(@"(@[1-4]x|-(hd|ipad|ipadhd))$", RegexOptions.IgnoreCase);

        // Key shared by all sizes and languages of one picture.
        static string KeyOf(string rel, out string language)
        {
            string[] p = rel.Split('/');
            string ext = Path.GetExtension(p[p.Length - 1]);
            language = "";
            if (p[0] == "res") // res/drawable-de-xhdpi/x.png
            {
                string lang = p[1].Split('-').Skip(1).FirstOrDefault(q => q.Length == 2);
                language = lang ?? "";
                return "res/" + p[p.Length - 1].ToLowerInvariant();
            }
            for (int i = 0; i < p.Length - 1; i++)
                if (SizeFolder.IsMatch(p[i]))
                    p[i] = "~";
            p[p.Length - 1] = SizeSuffix.Replace(p[p.Length - 1].Substring(0, p[p.Length - 1].Length - ext.Length), "") + ext;
            return ExternalTexts.LanguagePattern(String.Join("/", p), out language);
        }

        public static List<Picture> Find(string projectDir)
        {
            string root = projectDir.TrimEnd('\\', '/');
            var files = new List<string>();
            string assets = Path.Combine(root, "assets"), res = Path.Combine(root, "res");
            if (Directory.Exists(assets))
                files.AddRange(Directory.EnumerateFiles(assets, "*.*", SearchOption.AllDirectories));
            if (Directory.Exists(res))
                foreach (string d in Directory.GetDirectories(res, "drawable*"))
                    files.AddRange(Directory.GetFiles(d));
            var list = new List<Picture>();
            var parts = files.Where(f => Regex.IsMatch(f, @"(?<!\.9)\.(png|jpe?g)$", RegexOptions.IgnoreCase))
                .Select(f => f.Substring(root.Length + 1).Replace('\\', '/')).Where(f => !Path.GetFileName(f).StartsWith("aet_") && !f.Contains("ic_launcher"))
                .Select(f => { string l; string k = KeyOf(f, out l); return new { File = f, Key = k, Lang = l }; }).ToList();
            foreach (var byKey in parts.GroupBy(x => x.Key))
            {
                // "words-uk" beside no "words" may as well be a kind as a language: one entry each then.
                bool family = byKey.Any(x => x.Lang == "" || x.Lang == "en");
                foreach (var g in byKey.GroupBy(x => family ? "" : x.Lang))
                {
                    var own = g.Where(x => x.Lang == "" || x.Lang == "en" || !family).ToList();
                    string main = own.OrderBy(x => x.Lang == "en" ? 0 : 1).ThenByDescending(x => new FileInfo(Path.Combine(root, x.File)).Length).First().File;
                    list.Add(new Picture
                    {
                        Name = Path.GetFileNameWithoutExtension(main),
                        Main = main,
                        Files = g.Select(x => x.File).OrderBy(x => x, StringComparer.Ordinal).ToList(),
                        Languages = family ? g.Select(x => x.Lang).Where(l => l != "" && l != "en").Distinct().Count() : 0,
                        Changed = g.Any(x => File.Exists(Path.Combine(root, BackupDirName, x.File)))
                    });
                }
            }
            return list.OrderByDescending(p => p.Languages > 0).ThenBy(p => p.Main, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Puts the image in every size and language of the picture. Returns the number of files.</summary>
        public static int Replace(string projectDir, Picture picture, Image image)
        {
            foreach (string rel in picture.Files)
            {
                string file = Path.Combine(projectDir, rel), backup = Path.Combine(projectDir, BackupDirName, rel);
                Size size;
                using (Image old = Load(File.Exists(backup) ? backup : file))
                    size = old.Size;
                if (!File.Exists(backup))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(backup));
                    File.Copy(file, backup);
                }
                bool png = file.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
                using (Bitmap b = Fit(image, size, png))
                    b.Save(file, png ? ImageFormat.Png : ImageFormat.Jpeg);
            }
            return picture.Files.Count;
        }

        public static void Restore(string projectDir, Picture picture)
        {
            foreach (string rel in picture.Files)
            {
                string backup = Path.Combine(projectDir, BackupDirName, rel);
                if (!File.Exists(backup))
                    continue;
                File.Copy(backup, Path.Combine(projectDir, rel), true);
                File.Delete(backup);
                for (string dir = Path.GetDirectoryName(backup); dir.Length > projectDir.TrimEnd('\\', '/').Length && !Directory.EnumerateFileSystemEntries(dir).Any(); dir = Path.GetDirectoryName(dir))
                    Directory.Delete(dir);
            }
        }

        // From memory, so the file can be written again.
        public static Image Load(string file)
        {
            using (var ms = new MemoryStream(File.ReadAllBytes(file)))
            using (Image i = Image.FromStream(ms))
                return new Bitmap(i);
        }

        /// <summary>The whole image, as large as fits; what is left stays transparent (white for JPG).</summary>
        public static Bitmap Fit(Image image, Size size, bool transparent)
        {
            var b = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(transparent ? Color.Transparent : Color.White);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float scale = Math.Min((float)size.Width / image.Width, (float)size.Height / image.Height);
                int w = Math.Max(1, (int)Math.Round(image.Width * scale)), h = Math.Max(1, (int)Math.Round(image.Height * scale));
                using (var attrs = new ImageAttributes())
                {
                    attrs.SetWrapMode(WrapMode.TileFlipXY); // no pale edges
                    g.DrawImage(image, new Rectangle((size.Width - w) / 2, (size.Height - h) / 2, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attrs);
                }
            }
            return b;
        }
    }
}
