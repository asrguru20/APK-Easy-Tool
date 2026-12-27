using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace APKEasyTool
{
    /// <summary>
    /// The colours of a decompiled app. Apps give one colour many names (Rosetta: 55 for its blue), so colours are
    /// grouped by value and changed together, everywhere the resources name them; the see-through part is kept.
    /// Every change is written down in aet_colors.txt with its original, so it can be changed again or restored.
    /// Pictures and code are not touched.
    /// </summary>
    public static class AppColors
    {
        public const string RecordFile = "aet_colors.txt"; // file <tab> number of the colour in it <tab> original <tab> now

        public class Group
        {
            public string Original;   // #RRGGBB in the unchanged app
            public string Now;        // #RRGGBB
            public bool Night;        // used in dark mode only
            public List<string> Roles = new List<string>(); // Primary, Accent ...
            public List<string> Names = new List<string>();
            public int Uses;          // places that show it, as far as the resources tell
            public string Key { get { return (Night ? "n" : "d") + Original; } }
            public bool Grey
            {
                get
                {
                    int rgb = Convert.ToInt32(Original.Substring(1), 16), r = rgb >> 16, g = (rgb >> 8) & 255, b = rgb & 255;
                    return Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) <= 14;
                }
            }
        }

        class Token
        {
            public string File, Name, Original, Now; // File: relative; Name: of a <color>, else ""
            public int Index;
            public bool Night;
        }

        static readonly Regex Hex = new Regex(@"(?<=(?<!:text=|:hint=)""|>)#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3,4})(?=[""<])");
        static readonly Regex ColorRef = new Regex(@"@color/([\w.]+)");
        // Colours that come with Android's own libraries; most are never shown.
        static readonly Regex LibraryName = new Regex(@"^(abc_|mtrl_|m3_|material_|design_|cardview_|common_google|com_facebook|browser_actions|exo_|notification_|ripple_material|tooltip_|androidx_)|_material_(light|dark)");

        static string Rgb(string hex)
        {
            string h = hex.Substring(1).ToUpperInvariant();
            if (h.Length <= 4)
                h = String.Concat(h.Select(c => "" + c + c));
            return "#" + h.Substring(h.Length - 6);
        }

        static string Alpha(string hex)
        {
            return hex.Length == 9 ? hex.Substring(1, 2) : hex.Length == 5 ? "" + hex[1] + hex[1] : "";
        }

        static string Recolor(string hex, string rgb)
        {
            return "#" + Alpha(hex) + rgb.Substring(1).ToLowerInvariant();
        }

        // Files of the app that hold colours: colour and theme lists, drawings and layouts; not the app icon.
        static List<string> Files(string projectDir)
        {
            string res = Path.Combine(projectDir, "res");
            var list = new List<string>();
            if (!Directory.Exists(res))
                return list;
            foreach (string dir in Directory.GetDirectories(res))
            {
                string kind = Path.GetFileName(dir).Split('-')[0];
                if (kind == "values")
                    list.AddRange(new[] { "colors.xml", "styles.xml", "drawables.xml" }.Select(n => Path.Combine(dir, n)).Where(File.Exists));
                else if (kind == "color" || kind == "drawable" || kind == "layout")
                    list.AddRange(Directory.GetFiles(dir, "*.xml").Where(f => !Path.GetFileName(f).Contains("launcher") && !Path.GetFileName(f).StartsWith("aet_")));
            }
            return list;
        }

        static ParallelOptions Threads()
        {
            return new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2)) };
        }

        static Dictionary<string, string[]> Record(string projectDir)
        {
            string f = Path.Combine(projectDir, RecordFile);
            return !File.Exists(f) ? new Dictionary<string, string[]>()
                : File.ReadAllLines(f, Encoding.UTF8).Select(l => l.Split('\t')).Where(p => p.Length == 4).ToDictionary(p => p[0] + "\t" + p[1]);
        }

        public static bool IsChanged(string projectDir)
        {
            return File.Exists(Path.Combine(projectDir, RecordFile));
        }

        static List<Token> Tokens(string projectDir, Dictionary<string, int> references)
        {
            string root = projectDir.TrimEnd('\\', '/');
            var record = Record(projectDir);
            var all = new List<Token>();
            Parallel.ForEach(Files(root), Threads(), file =>
            {
                string text = File.ReadAllText(file, Encoding.UTF8), rel = file.Substring(root.Length + 1), folder = Path.GetFileName(Path.GetDirectoryName(file));
                bool list = folder.StartsWith("values") && Path.GetFileName(file) == "colors.xml";
                var mine = new List<Token>();
                int n = 0;
                foreach (Match m in Hex.Matches(text))
                {
                    var t = new Token { File = rel, Index = n++, Now = m.Value, Original = m.Value, Name = "", Night = folder.Contains("-night") };
                    string[] p;
                    if (record.TryGetValue(rel + "\t" + t.Index, out p) && p[3] == m.Value)
                        t.Original = p[2];
                    if (Alpha(t.Original) == "00")
                        continue; // invisible
                    if (list)
                    {
                        int at = text.LastIndexOf("name=\"", m.Index, StringComparison.Ordinal);
                        if (at >= 0)
                            t.Name = text.Substring(at + 6, text.IndexOf('"', at + 6) - at - 6);
                    }
                    mine.Add(t);
                }
                var refs = references == null ? null : ColorRef.Matches(text).Cast<Match>().Select(m => m.Groups[1].Value).ToList();
                lock (all)
                {
                    all.AddRange(mine);
                    if (refs != null)
                        foreach (string r in refs)
                        {
                            int c;
                            references.TryGetValue(r, out c);
                            references[r] = c + 1;
                        }
                }
            });
            return all;
        }

        /// <summary>The app's colours, the theme's main ones first, then the most used.</summary>
        public static List<Group> Read(string projectDir)
        {
            var references = new Dictionary<string, int>();
            List<Token> tokens = Tokens(projectDir, references);
            var groups = new Dictionary<string, Group>();
            foreach (var g in tokens.GroupBy(t => (t.Night ? "n" : "d") + Rgb(t.Original)))
            {
                var x = new Group
                {
                    Original = g.Key.Substring(1),
                    Night = g.Key[0] == 'n',
                    Now = g.GroupBy(t => Rgb(t.Now)).OrderByDescending(n => n.Count()).First().Key,
                    Names = g.Where(t => t.Name != "").Select(t => t.Name).Distinct().ToList()
                };
                foreach (string name in x.Names)
                {
                    int c;
                    references.TryGetValue(name, out c);
                    x.Uses += LibraryName.IsMatch(name) ? 0 : c + 1; // + 1: the code may use it too
                }
                x.Uses += g.Count(t => t.Name == "");
                // The names used most come first: they say best what the colour is for.
                x.Names = x.Names.OrderBy(n => LibraryName.IsMatch(n) ? 1 : 0).ThenByDescending(n => references.ContainsKey(n) ? references[n] : 0).ThenBy(n => n, StringComparer.Ordinal).ToList();
                groups[g.Key] = x;
            }

            foreach (bool night in new[] { false, true })
                foreach (var role in Roles(projectDir))
                {
                    string value = role.Value;
                    for (int i = 0; i < 6 && value.StartsWith("@color/"); i++)
                        value = ColorValue(projectDir, value.Substring(7), night);
                    if (!value.StartsWith("#"))
                        continue;
                    string rgb = Rgb(value), name = Last(projectDir, role.Value, night);
                    Group found = groups.Values.Where(x => x.Night == night && (name == "" ? x.Now == rgb : x.Names.Contains(name))).OrderByDescending(x => x.Now == rgb).FirstOrDefault();
                    if (found != null && !found.Roles.Contains(role.Key))
                        found.Roles.Add(role.Key);
                }
            return groups.Values.Where(x => x.Uses > 0 || x.Roles.Count > 0)
                .OrderBy(x => x.Roles.Count > 0 ? 0 : 1).ThenByDescending(x => x.Uses).ThenBy(x => x.Key, StringComparer.Ordinal).ToList();
        }

        // Name of the last colour in a chain of @color/ references.
        static string Last(string projectDir, string value, bool night)
        {
            string name = "";
            for (int i = 0; i < 6 && value.StartsWith("@color/"); i++)
            {
                name = value.Substring(7);
                value = ColorValue(projectDir, name, night);
            }
            return name;
        }

        static string ColorValue(string projectDir, string name, bool night)
        {
            foreach (string folder in night ? new[] { "values-night", "values" } : new[] { "values" })
            {
                string f = Path.Combine(projectDir, "res", folder, "colors.xml");
                Match m = File.Exists(f) ? Regex.Match(File.ReadAllText(f, Encoding.UTF8), "<color name=\"" + Regex.Escape(name) + "\">([^<]+)<") : Match.Empty;
                if (m.Success)
                    return m.Groups[1].Value.Trim();
            }
            return "";
        }

        static readonly string[][] RoleNames =
        {
            new[] { "Primary", "colorPrimary", "android:colorPrimary" }, new[] { "Primary dark", "colorPrimaryDark", "colorPrimaryVariant", "android:colorPrimaryDark" },
            new[] { "Secondary", "colorSecondary" }, new[] { "Accent", "colorAccent", "android:colorAccent" }, new[] { "Status bar", "android:statusBarColor" },
            new[] { "Page background", "android:windowBackground", "android:colorBackground" },
        };

        static readonly Regex LibraryTheme = new Regex(@"facebook|Translucent|Transparent|PlayCore|AppInvite|Dialog|NoDisplay|Preview|GooglePlay|Zendesk|FirebaseUI", RegexOptions.IgnoreCase);

        // Themes that say what the app looks like: the app's own, that of its start screen, then the one most screens use.
        static IEnumerable<string> Themes(string manifest)
        {
            Func<string, string> theme = tag => Regex.Match(tag, @"\sandroid:theme=""@style/([^""]+)""").Groups[1].Value;
            yield return theme(Regex.Match(manifest, @"<application\b[^>]*>").Value);
            var screens = Regex.Matches(manifest, @"<activity\b[^>]*?(?:/>|>.*?</activity>)", RegexOptions.Singleline).Cast<Match>().Select(m => m.Value).ToList();
            foreach (string s in screens.Where(s => s.Contains("android.intent.category.LAUNCHER\"")).Select(s => theme(s.Substring(0, s.IndexOf('>') + 1))))
                yield return s;
            foreach (string s in screens.Select(s => theme(s.Substring(0, s.IndexOf('>') + 1))).Where(s => s != "" && !LibraryTheme.IsMatch(s)).GroupBy(s => s).OrderByDescending(g => g.Count()).Select(g => g.Key).Take(3))
                yield return s;
        }

        // What the app's own themes say; the defaults of Android's libraries behind them are not the app's colours.
        static Dictionary<string, string> Roles(string projectDir)
        {
            var roles = new Dictionary<string, string>();
            string manifest = Path.Combine(projectDir, "AndroidManifest.xml");
            if (!File.Exists(manifest))
                return roles;
            var styles = SplashScreen.ReadStyles(projectDir);
            foreach (string theme in Themes(File.ReadAllText(manifest, Encoding.UTF8)).Distinct().ToList())
            {
                var items = new Dictionary<string, string>();
                string style = theme;
                for (int i = 0; i < 15 && styles.ContainsKey(style) && !Regex.IsMatch(style, @"^(Base|Platform|Theme|ThemeOverlay)\.(AppCompat|Material|Design|V\d|Leanback|SplashScreen|Holo)"); i++)
                {
                    foreach (var item in styles[style].Items)
                        if (!items.ContainsKey(item.Key))
                            items[item.Key] = item.Value;
                    style = styles[style].Parent;
                }
                foreach (string[] r in RoleNames)
                    foreach (string item in r.Skip(1))
                    {
                        string value;
                        if (roles.ContainsKey(r[0]) || !items.TryGetValue(item, out value))
                            continue;
                        for (int i = 0; i < 6 && value.StartsWith("?"); i++) // ?colorPrimary, ?attr/brand: another entry of the theme
                        {
                            string name = value.Substring(value.IndexOf('/') + 1).TrimStart('?');
                            if (!items.TryGetValue(name, out value))
                                value = "";
                        }
                        if (value.StartsWith("#") || value.StartsWith("@color/"))
                            roles[r[0]] = value;
                    }
            }
            return roles;
        }

        /// <summary>Gives groups (by Key) a new colour; the original colour puts it back. Returns the number of changed places.</summary>
        public static int Apply(string projectDir, Dictionary<string, Color> wanted)
        {
            string root = projectDir.TrimEnd('\\', '/'), recordPath = Path.Combine(root, RecordFile);
            var record = Record(projectDir);
            var todo = new Dictionary<string, Dictionary<int, string>>();
            int places = 0;
            foreach (Token t in Tokens(projectDir, null))
            {
                Color c;
                if (!wanted.TryGetValue((t.Night ? "n" : "d") + Rgb(t.Original), out c))
                    continue;
                string rgb = SplashScreen.Hex(c), now = rgb == Rgb(t.Original) ? t.Original : Recolor(t.Original, rgb), key = t.File + "\t" + t.Index;
                if (now == t.Now)
                    continue;
                if (now == t.Original)
                    record.Remove(key);
                else
                    record[key] = new[] { t.File, t.Index.ToString(), t.Original, now };
                if (!todo.ContainsKey(t.File))
                    todo[t.File] = new Dictionary<int, string>();
                todo[t.File][t.Index] = now;
                places++;
            }
            // Old entries go only after the files are written, new ones are there before: a stop halfway can still be restored.
            var both = Record(projectDir);
            foreach (var r in record)
                if (!both.ContainsKey(r.Key))
                    both[r.Key] = r.Value;
            if (both.Count > 0)
                Save(recordPath, both);
            Parallel.ForEach(todo, Threads(), f =>
            {
                string file = Path.Combine(root, f.Key), text = File.ReadAllText(file, Encoding.UTF8);
                int n = 0;
                File.WriteAllText(file, Hex.Replace(text, m =>
                {
                    string now;
                    return f.Value.TryGetValue(n++, out now) ? now : m.Value;
                }), new UTF8Encoding(false));
            });
            if (record.Count > 0)
                Save(recordPath, record);
            else
                File.Delete(recordPath);
            return places;
        }

        static void Save(string path, Dictionary<string, string[]> record)
        {
            File.WriteAllLines(path, record.Values.OrderBy(p => p[0], StringComparer.Ordinal).ThenBy(p => Int32.Parse(p[1])).Select(p => String.Join("\t", p)), new UTF8Encoding(false));
        }

        /// <summary>All colours as they were.</summary>
        public static void Restore(string projectDir)
        {
            var wanted = new Dictionary<string, Color>();
            foreach (Token t in Tokens(projectDir, null).Where(t => t.Now != t.Original))
                wanted[(t.Night ? "n" : "d") + Rgb(t.Original)] = ColorTranslator.FromHtml(Rgb(t.Original));
            Apply(projectDir, wanted);
            File.Delete(Path.Combine(projectDir, RecordFile));
        }
    }
}
