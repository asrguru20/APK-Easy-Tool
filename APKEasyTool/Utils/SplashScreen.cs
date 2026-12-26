using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    /// <summary>
    /// Colour and logo of the screen shown while an app opens. The start screen gets a theme of its own, based on the
    /// one it had, so no file of the app is changed except its theme name in the manifest; Restore puts that back and
    /// deletes the added files. The app's code is never touched.
    /// </summary>
    public static class SplashScreen
    {
        public const string RecordFile = "aet_splash.txt"; // new theme <tab> theme it replaced ("" = none)
        const string Prefix = "aet_splash";
        const string PlatformTheme = "@android:style/Theme.DeviceDefault.Light.DarkActionBar"; // what Android uses when an app names none
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public class Info
        {
            public bool Found;          // the app has a start screen
            public bool OldAndroidToo;  // the theme has a splash picture of its own: Android 11 and older can be changed too
            public string Color = "#FFFFFF"; // now
            public string OwnPage = ""; // why the app may still show something of its own afterwards
        }

        class Start
        {
            public string Activity, Theme; // Theme: the original one, "" = none
            public bool Dedicated, Library;
            public bool StatusBar; // the start theme colours the bar at the top to match its own picture
            public string Background;
        }

        internal class StyleDef
        {
            public string Parent;
            public Dictionary<string, string> Items = new Dictionary<string, string>();
        }

        static readonly Regex Activity = new Regex(@"<(activity-alias|activity)\b[^>]*?(?:/>|>.*?</\1>)", RegexOptions.Singleline);
        static readonly Regex SplashWord = new Regex("splash|launch|startup|starting|boot", RegexOptions.IgnoreCase);

        public static bool IsApplied(string projectDir)
        {
            return File.Exists(Path.Combine(projectDir, RecordFile));
        }

        static Dictionary<string, string> Record(string projectDir)
        {
            string f = Path.Combine(projectDir, RecordFile);
            return !File.Exists(f) ? new Dictionary<string, string>()
                : File.ReadAllLines(f, Encoding.UTF8).Select(l => l.Split('\t')).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
        }

        /// <summary>Names of the app's own themes that were replaced here (other tools must still see them as used).</summary>
        public static IEnumerable<string> OriginalThemes(string projectDir)
        {
            return Record(projectDir).Values.Where(t => t.StartsWith("@style/")).Select(t => t.Substring(7));
        }

        static string Manifest(string projectDir)
        {
            return File.ReadAllText(Path.Combine(projectDir, "AndroidManifest.xml"), Encoding.UTF8);
        }

        static string Attr(string tag, string name)
        {
            Match m = Regex.Match(tag, @"\sandroid:" + name + @"=""([^""]*)""");
            return m.Success ? m.Groups[1].Value : "";
        }

        static string OpenTag(string element)
        {
            return element.Substring(0, element.IndexOf('>') + 1);
        }

        internal static Dictionary<string, StyleDef> ReadStyles(string projectDir)
        {
            var styles = new Dictionary<string, StyleDef>();
            string values = Path.Combine(projectDir, "res", "values");
            if (!Directory.Exists(values))
                return styles;
            foreach (string f in Directory.GetFiles(values, "*.xml"))
            {
                string text = File.ReadAllText(f, Encoding.UTF8);
                foreach (Match m in Regex.Matches(text, @"<style\s+([^>]*?)(?:/>|>(.*?)</style>)", RegexOptions.Singleline))
                {
                    string name = Regex.Match(m.Groups[1].Value, @"\bname=""([^""]+)""").Groups[1].Value;
                    Match parent = Regex.Match(m.Groups[1].Value, @"\bparent=""([^""]*)""");
                    int dot = name.LastIndexOf('.');
                    var s = new StyleDef { Parent = parent.Success ? parent.Groups[1].Value.Replace("@style/", "") : dot > 0 ? name.Substring(0, dot) : "" };
                    foreach (Match i in Regex.Matches(m.Groups[2].Value, @"<item name=""([^""]+)"">([^<]*)</item>"))
                        s.Items[i.Groups[1].Value] = i.Groups[2].Value.Trim();
                    styles[name] = s;
                }
            }
            return styles;
        }

        // The screens the launcher opens (behind aliases too), with the theme they had before any change made here.
        static List<Start> Starts(string projectDir, string manifest)
        {
            var record = Record(projectDir);
            var elements = Activity.Matches(manifest).Cast<Match>().Select(m => m.Value).ToList();
            var names = new HashSet<string>(elements.Where(e => e.Contains("android.intent.category.LAUNCHER\""))
                .Select(e => e.StartsWith("<activity-alias") ? Attr(OpenTag(e), "targetActivity") : Attr(OpenTag(e), "name")));
            string appTheme = Attr(Regex.Match(manifest, @"<application\b[^>]*>").Value, "theme");
            Dictionary<string, StyleDef> styles = ReadStyles(projectDir);
            var list = new List<Start>();
            foreach (string e in elements.Where(x => !x.StartsWith("<activity-alias")))
            {
                string tag = OpenTag(e), name = Attr(tag, "name"), theme = Attr(tag, "theme"), original;
                if (!names.Contains(name))
                    continue;
                if (theme.StartsWith("@style/" + Prefix) && record.TryGetValue(theme.Substring(7), out original))
                    theme = original;
                var s = new Start { Activity = name, Theme = theme, Background = "" };
                bool splashScreen = name.Substring(name.LastIndexOf('.') + 1).IndexOf("splash", StringComparison.OrdinalIgnoreCase) >= 0;
                string style = (theme == "" ? appTheme : theme).Replace("@style/", ""), first = style;
                bool own = theme != "" && theme != appTheme; // until the app's normal theme is reached
                for (int i = 0; i < 15 && styles.ContainsKey(style); i++)
                {
                    if (own && "@style/" + style == appTheme)
                        own = false;
                    if (style.StartsWith("Theme.SplashScreen"))
                        s.Library = true;
                    StyleDef def = styles[style];
                    string bg;
                    if (own && def.Items.ContainsKey("android:statusBarColor"))
                        s.StatusBar = true;
                    if (s.Background == "" && (def.Items.TryGetValue("windowSplashScreenBackground", out bg) || def.Items.TryGetValue("android:windowSplashScreenBackground", out bg) || def.Items.TryGetValue("android:windowBackground", out bg)))
                    {
                        s.Background = bg;
                        // A picture in the app's normal theme stays behind every page: only a theme made for the start may be changed.
                        s.Dedicated = own && (SplashWord.IsMatch(first) || SplashWord.IsMatch(style) || SplashWord.IsMatch(bg) || splashScreen);
                    }
                    style = def.Parent;
                }
                if (s.Library && own || splashScreen)
                    s.Dedicated = true;
                list.Add(s);
            }
            return list;
        }

        static string FindColor(string projectDir, string value, int depth)
        {
            if (value.StartsWith("#"))
                return ColorOf(value).HasValue ? value : "";
            if (depth > 5 || value.StartsWith("?") || value.StartsWith("@android:"))
                return value == "@android:color/black" ? "#000000" : value == "@android:color/white" ? "#FFFFFF" : "";
            string name = value.Substring(value.IndexOf('/') + 1), res = Path.Combine(projectDir, "res");
            if (value.StartsWith("@color/"))
            {
                string colors = Path.Combine(res, "values", "colors.xml");
                Match c = File.Exists(colors) ? Regex.Match(File.ReadAllText(colors, Encoding.UTF8), "<color name=\"" + Regex.Escape(name) + "\">([^<]+)<") : Match.Empty;
                return c.Success ? FindColor(projectDir, c.Groups[1].Value.Trim(), depth + 1) : "";
            }
            if (value.StartsWith("@drawable/"))
                foreach (string dir in Directory.GetDirectories(res, "drawable*").OrderBy(d => d.Length))
                {
                    string f = Path.Combine(dir, name + ".xml");
                    if (!File.Exists(f))
                        continue;
                    foreach (Match m in Regex.Matches(File.ReadAllText(f, Encoding.UTF8), @"android:(?:color|drawable|startColor)=""([^""]+)"""))
                    {
                        string found = FindColor(projectDir, m.Groups[1].Value, depth + 1);
                        if (found != "")
                            return found;
                    }
                }
            return "";
        }

        /// <summary>#RGB, #RRGGBB or #AARRGGBB as a solid colour, or null.</summary>
        public static Color? ColorOf(string text)
        {
            string h = (text ?? "").Trim().TrimStart('#');
            if (!Regex.IsMatch(h, "^([0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$"))
                return null;
            if (h.Length == 3)
                h = "" + h[0] + h[0] + h[1] + h[1] + h[2] + h[2];
            if (h.Length == 8 && h.StartsWith("00"))
                return null; // see-through: not the colour one sees
            int rgb = Convert.ToInt32(h.Substring(h.Length - 6), 16);
            return Color.FromArgb(rgb >> 16, (rgb >> 8) & 255, rgb & 255);
        }

        public static string Hex(Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        public static Info Read(string projectDir)
        {
            var info = new Info();
            string manifest = Manifest(projectDir);
            List<Start> starts = Starts(projectDir, manifest);
            if (starts.Count == 0)
                return info;
            info.Found = true;
            info.OldAndroidToo = starts.Any(s => s.Dedicated);
            string mine = Path.Combine(projectDir, "res", "values", Prefix + ".xml");
            Match now = File.Exists(mine) ? Regex.Match(File.ReadAllText(mine, Encoding.UTF8), "<color name=\"" + Prefix + "_bg\">([^<]+)<") : Match.Empty;
            string color = now.Success ? now.Groups[1].Value : starts.Select(s => s.Background == "" ? "" : FindColor(projectDir, s.Background, 0)).FirstOrDefault(c => c != "");
            Color? parsed = ColorOf(color);
            if (parsed.HasValue)
                info.Color = Hex(parsed.Value);

            if (Directory.Exists(Path.Combine(projectDir, "assets", "flutter_assets")))
                info.OwnPage = "This is a Flutter app";
            else if (starts.Any(s => Regex.IsMatch(s.Activity, "splash", RegexOptions.IgnoreCase) && HasPage(projectDir, s.Activity)))
                info.OwnPage = "The app has its own opening page in its code";
            else if (File.Exists(Path.Combine(projectDir, "assets", "index.android.bundle")))
                info.OwnPage = "This is a React Native app";
            return info;
        }

        // Does the start screen load a layout? Only its theme can be changed here, not that page.
        static bool HasPage(string projectDir, string activity)
        {
            string pub = Path.Combine(projectDir, "res", "values", "public.xml");
            if (activity.StartsWith("."))
                activity = Regex.Match(Manifest(projectDir), @"<manifest\b[^>]*?\spackage=""([^""]+)""").Groups[1].Value + activity;
            string file = Directory.GetDirectories(projectDir, "smali*").Select(d => Path.Combine(d, activity.Replace('.', Path.DirectorySeparatorChar) + ".smali")).FirstOrDefault(File.Exists);
            if (file == null || !File.Exists(pub))
                return false;
            var ids = new HashSet<string>(Regex.Matches(File.ReadAllText(file, Encoding.UTF8), "0x7f[0-9a-f]{6}").Cast<Match>().Select(m => m.Value));
            return ids.Count > 0 && Regex.Matches(File.ReadAllText(pub, Encoding.UTF8), "<public type=\"layout\" name=\"[^\"]+\" id=\"([^\"]+)\"").Cast<Match>().Any(m => ids.Contains(m.Groups[1].Value));
        }

        /// <summary>Gives the start screen this colour and logo (null = plain, no logo). Can be repeated.</summary>
        public static void Apply(string projectDir, Color color, Image logo)
        {
            string manifest = Manifest(projectDir);
            List<Start> starts = Starts(projectDir, manifest);
            if (starts.Count == 0)
                throw new InvalidOperationException("The app has no start screen in its manifest.");
            string appTheme = Attr(Regex.Match(manifest, @"<application\b[^>]*>").Value, "theme");
            DeleteFiles(projectDir);

            string res = Path.Combine(projectDir, "res");
            if (logo != null)
                foreach (var d in new[] { new KeyValuePair<string, int>("xhdpi", 2), new KeyValuePair<string, int>("xxhdpi", 3), new KeyValuePair<string, int>("xxxhdpi", 4) })
                    using (Bitmap b = Logo(logo, 288 * d.Value))
                        b.Save(NewFile(res, "drawable-" + d.Key, Prefix + "_logo.png"), ImageFormat.Png);
            const string head = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n";
            File.WriteAllText(NewFile(res, "drawable", Prefix + ".xml"), head + "<layer-list xmlns:android=\"http://schemas.android.com/apk/res/android\">\n" +
                "    <item>\n        <shape android:shape=\"rectangle\">\n            <solid android:color=\"@color/" + Prefix + "_bg\" />\n        </shape>\n    </item>\n" +
                (logo == null ? "" : "    <item>\n        <bitmap android:gravity=\"center\" android:src=\"@drawable/" + Prefix + "_logo\" />\n    </item>\n") + "</layer-list>\n", Utf8);

            string icon = logo == null ? "@android:color/transparent" : "@drawable/" + Prefix + "_logo";
            var themes = new List<string>(); // original theme of each new one
            string normal = "", v31 = "";
            foreach (Start s in starts)
            {
                if (themes.Contains(s.Theme))
                    continue;
                themes.Add(s.Theme);
                Start any = starts.First(x => x.Theme == s.Theme);
                string parent = s.Theme != "" ? s.Theme : appTheme != "" ? appTheme : PlatformTheme;
                string open = "    <style name=\"" + ThemeName(themes.Count) + "\" parent=\"" + parent + "\"";
                string items = any.Dedicated ? Item("android:windowBackground", "@drawable/" + Prefix) + (any.StatusBar ? Item("android:statusBarColor", "@color/" + Prefix + "_bg") : "") : "";
                if (s.Library)
                    items += Item("windowSplashScreenBackground", "@color/" + Prefix + "_bg") + Item("windowSplashScreenAnimatedIcon", icon);
                normal += items == "" ? open + " />\n" : open + ">\n" + items + "    </style>\n";
                v31 += open + ">\n" + items + Item("android:windowSplashScreenBackground", "@color/" + Prefix + "_bg") + Item("android:windowSplashScreenAnimatedIcon", icon) +
                    Item("android:windowSplashScreenIconBackgroundColor", "@android:color/transparent") + Item("android:windowSplashScreenBrandingImage", "@null") + "    </style>\n";
            }
            File.WriteAllText(NewFile(res, "values", Prefix + ".xml"), head + "<resources>\n    <color name=\"" + Prefix + "_bg\">" + Hex(color) + "</color>\n" + normal + "</resources>\n", Utf8);
            File.WriteAllText(NewFile(res, "values-v31", Prefix + ".xml"), head + "<resources>\n" + v31 + "</resources>\n", Utf8);

            // The record first: whatever happens next can be undone.
            File.WriteAllLines(Path.Combine(projectDir, RecordFile), themes.Select((t, i) => ThemeName(i + 1) + "\t" + t), Utf8);
            var themeOf = new Dictionary<string, string>();
            foreach (Start s in starts)
                themeOf[s.Activity] = "@style/" + ThemeName(themes.IndexOf(s.Theme) + 1);
            string updated = Activity.Replace(manifest, m =>
            {
                string tag = OpenTag(m.Value), theme;
                if (m.Value.StartsWith("<activity-alias") || !themeOf.TryGetValue(Attr(tag, "name"), out theme))
                    return m.Value;
                return SetTheme(tag, theme) + m.Value.Substring(tag.Length);
            });
            File.WriteAllText(Path.Combine(projectDir, "AndroidManifest.xml"), updated, Utf8);
        }

        static string ThemeName(int number)
        {
            return Prefix + "_theme" + number;
        }

        static string Item(string name, string value)
        {
            return "        <item name=\"" + name + "\">" + value + "</item>\n";
        }

        static string SetTheme(string tag, string theme)
        {
            var re = new Regex(@"\sandroid:theme=""[^""]*""");
            if (theme == "")
                return re.Replace(tag, "", 1);
            return re.IsMatch(tag) ? re.Replace(tag, " android:theme=\"" + theme + "\"", 1) : tag.Insert("<activity".Length, " android:theme=\"" + theme + "\"");
        }

        /// <summary>The app's own splash screen again, exactly as it was.</summary>
        public static void Restore(string projectDir)
        {
            var record = Record(projectDir);
            string manifest = Manifest(projectDir);
            string updated = Activity.Replace(manifest, m =>
            {
                string tag = OpenTag(m.Value), theme = Attr(tag, "theme"), original;
                if (!theme.StartsWith("@style/") || !record.TryGetValue(theme.Substring(7), out original))
                    return m.Value;
                return SetTheme(tag, original) + m.Value.Substring(tag.Length);
            });
            if (updated != manifest)
                File.WriteAllText(Path.Combine(projectDir, "AndroidManifest.xml"), updated, Utf8);
            DeleteFiles(projectDir);
            File.Delete(Path.Combine(projectDir, RecordFile));
        }

        static string NewFile(string res, string folder, string name)
        {
            string dir = Path.Combine(res, folder);
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, name);
        }

        static void DeleteFiles(string projectDir)
        {
            foreach (string dir in Directory.GetDirectories(Path.Combine(projectDir, "res")))
                foreach (string name in new[] { Prefix + ".xml", Prefix + "_logo.png" })
                {
                    string f = Path.Combine(dir, name);
                    if (!File.Exists(f))
                        continue;
                    File.Delete(f);
                    if (!Directory.EnumerateFileSystemEntries(dir).Any())
                        Directory.Delete(dir);
                }
        }

        // Android 12+ shows only a circle of two thirds of the picture: the logo stays inside it, so nothing is cut off.
        static Bitmap Logo(Image logo, int size)
        {
            var b = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
                DrawLogo(g, logo, new RectangleF(0, 0, size, size));
            return b;
        }

        static void DrawLogo(Graphics g, Image logo, RectangleF box)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            // The logo's diagonal is the circle's diameter.
            double scale = box.Width * 2 / 3 / Math.Sqrt((double)logo.Width * logo.Width + (double)logo.Height * logo.Height);
            float w = (float)(logo.Width * scale), h = (float)(logo.Height * scale);
            g.DrawImage(logo, new RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
        }

        /// <summary>How it will look on a phone (360 x 640 dp).</summary>
        public static Bitmap Preview(Color color, Image logo, int width, int height)
        {
            var b = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(color);
                float side = width * 288f / 360f;
                if (logo != null)
                    DrawLogo(g, logo, new RectangleF((width - side) / 2, (height - side) / 2, side, side));
            }
            return b;
        }
    }
}
