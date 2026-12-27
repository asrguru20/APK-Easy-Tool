using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    /// <summary>Find, replace and set the fonts of a decompiled app. Changed files are backed up for Restore.</summary>
    public static class FontTools
    {
        public const string BackupDirName = "aet_backup_fonts";
        public const string DefaultFontName = "aet_font";
        static readonly string[] FontExt = { ".ttf", ".otf", ".ttc" };
        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        // System families we keep: replacing a monospace/serif font with a text font would look wrong.
        // (sans-serif-light/-medium/... are text fonts and do get replaced, each with the same weight.)
        static readonly Regex KeepFamily = new Regex(@"mono|^serif|casual|cursive|smallcaps|condensed", RegexOptions.IgnoreCase);
        static readonly Regex StyleFontItem = new Regex(@"(<item name=""(?:android:)?fontFamily"">)([^<]*)(</item>)");
        static readonly Regex LayoutFontAttr = new Regex(@"((?:android|app):fontFamily="")([^""]*)("")");

        public class FontFile
        {
            public string FullPath, RelPath, Family;
            public long Size;
            /// <summary>Writing systems the font has letters for, e.g. "Latin, Persian ✔".</summary>
            public string Scripts;
            /// <summary>Where the app uses the file (code methods, styles, layouts); null = not searched yet.</summary>
            public string UsedBy;
            /// <summary>Its letters are icons: a text font in its place shows empty boxes.</summary>
            public bool Icons;
            public override string ToString()
            {
                string s = RelPath + "   [" + (Family ?? "?") + ", " + (Size / 1024) + " KB]";
                if (!String.IsNullOrEmpty(Scripts))
                    s += "   letters: " + Scripts;
                if (Icons)
                    s += "   ICONS, keep";
                else if (IconName.IsMatch(Path.GetFileNameWithoutExtension(RelPath)))
                    s += "   ! was an icon font: the app's icons may show as boxes";
                if (UsedBy != null)
                    s += "   |   used by: " + UsedBy;
                return s;
            }
        }

        static readonly Regex IconName = new Regex(@"awesome|iconic|ionicon|flaticon|icon[-_ ]?font|(?<![a-z])icons?(\b|_|-|$)|glyph|material.?design|fontello|typicon|entypo|octicon|icomoon|weather.?icons|symbols?(\b|_|-|$)|materialdrawerfont|emoji", RegexOptions.IgnoreCase);

        static bool IsIconFont(string family, string scripts)
        {
            // An ordinary font put in the place of an icon font keeps the file name, but not the family name.
            return scripts == "symbols only" || IconName.IsMatch(family ?? "") && (scripts == null || !scripts.Contains("Persian"));
        }

        public static List<FontFile> FindFonts(string projectDir)
        {
            var list = new List<FontFile>();
            var roots = new List<string>();
            string res = Path.Combine(projectDir, "res");
            if (Directory.Exists(res))
                roots.AddRange(Directory.GetDirectories(res, "font*"));
            string assets = Path.Combine(projectDir, "assets");
            if (Directory.Exists(assets))
                roots.Add(assets);
            foreach (string root in roots)
                foreach (string f in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
                {
                    if (!FontExt.Contains(Path.GetExtension(f).ToLowerInvariant()))
                        continue;
                    list.Add(new FontFile
                    {
                        FullPath = f,
                        RelPath = f.Substring(projectDir.Length + 1).Replace('\\', '/'),
                        Family = FamilyName(f),
                        Scripts = CoveredScripts(f),
                        Size = new FileInfo(f).Length
                    });
                }
            foreach (FontFile f in list)
                f.Icons = IsIconFont(f.Family, f.Scripts);
            return list.OrderBy(x => x.RelPath).ToList();
        }

        /// <summary>Family name from the font's "name" table (TTF/OTF/TTC), or null.</summary>
        public static string FamilyName(string fontFile)
        {
            try
            {
                byte[] d = File.ReadAllBytes(fontFile);
                int font = 0;
                if (d.Length > 16 && d[0] == 't' && d[1] == 't' && d[2] == 'c' && d[3] == 'f')
                    font = (int)U32(d, 12); // first font of a collection
                int numTables = U16(d, font + 4);
                for (int i = 0; i < numTables; i++)
                {
                    int rec = font + 12 + i * 16;
                    if (Encoding.ASCII.GetString(d, rec, 4) != "name")
                        continue;
                    int table = (int)U32(d, rec + 8);
                    int count = U16(d, table + 2), strings = table + U16(d, table + 4);
                    string fallback = null;
                    for (int j = 0; j < count; j++)
                    {
                        int r = table + 6 + j * 12;
                        int platform = U16(d, r), nameId = U16(d, r + 6), len = U16(d, r + 8), off = U16(d, r + 10);
                        if (nameId != 1 && nameId != 16)
                            continue;
                        string v = platform == 3 || platform == 0
                            ? Encoding.BigEndianUnicode.GetString(d, strings + off, len)
                            : Encoding.ASCII.GetString(d, strings + off, len);
                        if (nameId == 16 && platform == 3)
                            return v; // typographic family, the nicest name
                        if (fallback == null || platform == 3)
                            fallback = v;
                    }
                    return fallback;
                }
            }
            catch { }
            return null;
        }

        // Writing systems shown for a font, each with letters that must all be in the font.
        static readonly KeyValuePair<string, int[]>[] ScriptProbes =
        {
            new KeyValuePair<string, int[]>("Latin", new[] { 0x41, 0x61, 0x7A }),
            new KeyValuePair<string, int[]>("Persian ✔", new[] { 0x627, 0x67E, 0x6AF, 0x6CC }),   // ا پ گ ی
            new KeyValuePair<string, int[]>("Arabic", new[] { 0x627, 0x639, 0x64A }),
            new KeyValuePair<string, int[]>("Urdu", new[] { 0x679, 0x6BA, 0x6D2 }),
            new KeyValuePair<string, int[]>("Hebrew", new[] { 0x5D0, 0x5E9 }),
            new KeyValuePair<string, int[]>("Cyrillic", new[] { 0x416, 0x44F }),
            new KeyValuePair<string, int[]>("Greek", new[] { 0x3A9, 0x3B1 }),
            new KeyValuePair<string, int[]>("Armenian", new[] { 0x531, 0x561 }),
            new KeyValuePair<string, int[]>("Georgian", new[] { 0x10D0, 0x10D8 }),
            new KeyValuePair<string, int[]>("Hindi (Devanagari)", new[] { 0x915, 0x93E }),
            new KeyValuePair<string, int[]>("Bengali", new[] { 0x995, 0x9BE }),
            new KeyValuePair<string, int[]>("Punjabi (Gurmukhi)", new[] { 0xA15, 0xA3E }),
            new KeyValuePair<string, int[]>("Gujarati", new[] { 0xA95, 0xABE }),
            new KeyValuePair<string, int[]>("Tamil", new[] { 0xB95, 0xBBE }),
            new KeyValuePair<string, int[]>("Telugu", new[] { 0xC15, 0xC3E }),
            new KeyValuePair<string, int[]>("Kannada", new[] { 0xC95, 0xCBE }),
            new KeyValuePair<string, int[]>("Malayalam", new[] { 0xD15, 0xD3E }),
            new KeyValuePair<string, int[]>("Sinhala", new[] { 0xD9A, 0xDCF }),
            new KeyValuePair<string, int[]>("Thai", new[] { 0xE01, 0xE32 }),
            new KeyValuePair<string, int[]>("Lao", new[] { 0xE81, 0xEB2 }),
            new KeyValuePair<string, int[]>("Myanmar", new[] { 0x1000, 0x102C }),
            new KeyValuePair<string, int[]>("Khmer", new[] { 0x1780, 0x17B6 }),
            new KeyValuePair<string, int[]>("Ethiopic", new[] { 0x12A0, 0x1208 }),
            new KeyValuePair<string, int[]>("Chinese", new[] { 0x4E2D, 0x6587 }),
            new KeyValuePair<string, int[]>("Japanese kana", new[] { 0x3042, 0x30A2 }),
            new KeyValuePair<string, int[]>("Korean", new[] { 0xAC00, 0xD55C }),
        };

        /// <summary>
        /// Writing systems the font has letters for, read from its character map (cmap), e.g. "Latin, Persian ✔, Arabic".
        /// "Persian ✔" means the Persian-only letters پ گ ی are there too, so the font can show a Persian translation.
        /// Null when the file can't be read.
        /// </summary>
        public static string CoveredScripts(string fontFile)
        {
            try
            {
                Func<int, bool> has = CharMap(File.ReadAllBytes(fontFile));
                if (has == null)
                    return null;
                var names = ScriptProbes.Where(p => p.Value.All(has)).Select(p => p.Key).ToList();
                if (names.Contains("Persian ✔"))
                    names.Remove("Arabic"); // implied
                if (names.Count == 0)
                    return "symbols only";
                return String.Join(", ", names);
            }
            catch
            {
                return null;
            }
        }

        // Lookup "does the font have this character" from the best Unicode cmap subtable (format 12 or 4).
        static Func<int, bool> CharMap(byte[] d)
        {
            int font = 0;
            if (d.Length > 16 && d[0] == 't' && d[1] == 't' && d[2] == 'c' && d[3] == 'f')
                font = (int)U32(d, 12);
            int numTables = U16(d, font + 4), cmap = -1;
            for (int i = 0; i < numTables; i++)
            {
                int rec = font + 12 + i * 16;
                if (Encoding.ASCII.GetString(d, rec, 4) == "cmap")
                    cmap = (int)U32(d, rec + 8);
            }
            if (cmap < 0)
                return null;
            int count = U16(d, cmap + 2), best = -1, bestScore = 0;
            for (int i = 0; i < count; i++)
            {
                int r = cmap + 4 + i * 8;
                int platform = U16(d, r), encoding = U16(d, r + 2), sub = cmap + (int)U32(d, r + 4);
                int format = U16(d, sub);
                int score = format == 12 && (platform == 3 && encoding == 10 || platform == 0) ? 3
                    : format == 4 && (platform == 3 && encoding == 1 || platform == 0) ? 2
                    : format == 4 && platform == 3 && encoding == 0 ? 1 : 0; // symbol fonts
                if (score > bestScore)
                {
                    bestScore = score;
                    best = sub;
                }
            }
            if (best < 0)
                return null;
            int t = best;
            if (U16(d, t) == 12)
            {
                long groups = U32(d, t + 12);
                return c =>
                {
                    for (long g = 0; g < groups; g++)
                    {
                        int p = t + 16 + (int)g * 12;
                        if (c >= U32(d, p) && c <= U32(d, p + 4))
                            return U32(d, p + 8) + (c - U32(d, p)) != 0;
                    }
                    return false;
                };
            }
            int segs = U16(d, t + 6) / 2;
            int ends = t + 14, starts = ends + segs * 2 + 2, deltas = starts + segs * 2, ranges = deltas + segs * 2;
            return c =>
            {
                if (c > 0xFFFF)
                    return false;
                for (int s = 0; s < segs; s++)
                {
                    if (c > U16(d, ends + s * 2))
                        continue;
                    int start = U16(d, starts + s * 2);
                    if (c < start)
                        return false;
                    int delta = U16(d, deltas + s * 2), rangeOff = U16(d, ranges + s * 2);
                    if (rangeOff == 0)
                        return ((c + delta) & 0xFFFF) != 0;
                    int addr = ranges + s * 2 + rangeOff + (c - start) * 2;
                    return addr + 1 < d.Length && U16(d, addr) != 0;
                }
                return false;
            };
        }

        /// <summary>
        /// Fills FontFile.UsedBy: the code methods (smali) that load the file by name, and for res/font fonts the
        /// styles/layouts that use @font/name and the code that uses R.font.name. Slow on big apps: run in the background.
        /// </summary>
        public static void FindUsage(string projectDir, List<FontFile> fonts, Func<bool> cancelled)
        {
            var hits = fonts.ToDictionary(f => f, f => new List<string>());
            // needle -> font: assets fonts are loaded by path ("fonts/x.ttf"), res fonts by id or "@font/x"
            var needles = new List<KeyValuePair<string, FontFile>>();
            var publicIds = ReadPublicIds(projectDir, "font");
            foreach (var f in fonts.Where(x => x.RelPath.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)))
            {
                needles.Add(new KeyValuePair<string, FontFile>("\"" + f.RelPath.Substring(7) + "\"", f));
                needles.Add(new KeyValuePair<string, FontFile>("/" + Path.GetFileName(f.RelPath) + "\"", f));
                needles.Add(new KeyValuePair<string, FontFile>("\"" + Path.GetFileName(f.RelPath) + "\"", f));
            }
            var idNeedles = new Dictionary<string, FontFile>();
            foreach (var f in fonts.Where(x => !x.RelPath.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)))
            {
                string id;
                if (publicIds.TryGetValue(Path.GetFileNameWithoutExtension(f.RelPath), out id))
                    idNeedles[id] = f;
            }

            // Big apps have tens of thousands of smali files: read them in parallel and skip a file quickly
            // unless it mentions a font file name or the font resource type at all.
            var idPrefixes = idNeedles.Keys.Select(k => k.Substring(0, Math.Min(6, k.Length))).Distinct().ToList();
            // Listed up front (not lazily inside Parallel.ForEach), so a folder error shows as itself, not as AggregateException.
            var files = Directory.GetDirectories(projectDir, "smali*")
                .SelectMany(dir => Directory.GetFiles(dir, "*.smali", SearchOption.AllDirectories)).ToList();
            int unreadable = 0;
            System.Threading.Tasks.Parallel.ForEach(files, (file, state) =>
            {
                if (cancelled())
                {
                    state.Stop();
                    return;
                }
                string text;
                try
                {
                    text = File.ReadAllText(LongPath(file));
                }
                catch (Exception)
                {
                    // A locked or unreadable file (antivirus, a build running) must not fail the whole search.
                    System.Threading.Interlocked.Increment(ref unreadable);
                    return;
                }
                bool fontNames = needles.Count > 0 && (text.IndexOf(".ttf\"", StringComparison.OrdinalIgnoreCase) >= 0
                    || text.IndexOf(".otf\"", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf(".ttc\"", StringComparison.OrdinalIgnoreCase) >= 0);
                bool fontIds = idPrefixes.Any(p => text.IndexOf(p, StringComparison.Ordinal) >= 0);
                if (!fontNames && !fontIds)
                    return;
                var local = new List<KeyValuePair<FontFile, string>>();
                try
                {
                    if (fontNames)
                        foreach (var n in needles)
                        {
                            var found = new List<string>();
                            AddCodeHits(text, n.Key, found);
                            local.AddRange(found.Select(h => new KeyValuePair<FontFile, string>(n.Value, h)));
                        }
                    if (fontIds)
                        foreach (var n in idNeedles)
                        {
                            var found = new List<string>();
                            AddCodeHits(text, n.Key, found);
                            local.AddRange(found.Select(h => new KeyValuePair<FontFile, string>(n.Value, h)));
                        }
                }
                catch (Exception)
                {
                    System.Threading.Interlocked.Increment(ref unreadable);
                    return;
                }
                if (local.Count > 0)
                    lock (hits)
                        foreach (var kv in local)
                            hits[kv.Key].Add(kv.Value);
            });
            if (cancelled())
                return;
            foreach (var list in hits.Values)
                list.Sort(StringComparer.Ordinal);
            if (unreadable > 0)
                foreach (var list in hits.Values)
                    list.Add("(" + unreadable + " code files could not be read)");

            // res/font fonts in XML: font families, styles and layouts that say @font/name
            var resFonts = fonts.Where(x => !x.RelPath.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)).ToList();
            if (resFonts.Count > 0)
            {
                var xmlCounts = resFonts.ToDictionary(f => f, f => new Dictionary<string, int>());
                foreach (string file in StyleFiles(projectDir).Concat(LayoutFiles(projectDir))
                    .Concat(Directory.GetDirectories(Path.Combine(projectDir, "res"), "font*").SelectMany(d => Directory.GetFiles(d, "*.xml"))))
                {
                    if (cancelled())
                        return;
                    string text = File.ReadAllText(file, Encoding.UTF8);
                    string kind = file.Contains(Path.DirectorySeparatorChar + "layout") ? "layouts"
                        : file.Contains(Path.DirectorySeparatorChar + "font") ? "font families" : "styles";
                    foreach (var f in resFonts)
                    {
                        int n = Regex.Matches(text, "@font/" + Regex.Escape(Path.GetFileNameWithoutExtension(f.RelPath)) + "\\b").Count;
                        if (n > 0)
                            xmlCounts[f][kind] = (xmlCounts[f].ContainsKey(kind) ? xmlCounts[f][kind] : 0) + n;
                    }
                }
                // XML use first: fonts in styles/layouts are the app's own UI text fonts
                foreach (var f in resFonts)
                    hits[f].InsertRange(0, xmlCounts[f].OrderBy(kv => kv.Key == "styles" ? 0 : kv.Key == "layouts" ? 1 : 2)
                        .Select(kv => kv.Value + " in " + kv.Key + (kv.Key == "font families" ? "" : " (app UI text)")));
            }

            foreach (var f in fonts)
            {
                var list = hits[f].Distinct().ToList();
                f.UsedBy = list.Count == 0 ? "nothing found (maybe unused, or loaded by a computed name)"
                    : String.Join(", ", list.Take(4)) + (list.Count > 4 ? " +" + (list.Count - 4) + " more" : "");
            }
        }

        /// <summary>
        /// Paths of 260+ characters (obfuscated smali in a deep project folder) can't be opened by .NET Framework
        /// unless long paths are switched on; the \\?\ prefix works everywhere.
        /// </summary>
        public static string LongPath(string path)
        {
            if (path.Length < 248 || path.StartsWith(@"\\?\"))
                return path;
            // Callers pass absolute paths (from Directory.GetFiles); GetFullPath itself would fail on a long path.
            return path.StartsWith(@"\\") ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path.Replace('/', '\\');
        }

        // Adds "Class.method" for every place in a smali file that contains the needle.
        static void AddCodeHits(string text, string needle, List<string> into)
        {
            int at = text.IndexOf(needle, StringComparison.Ordinal);
            if (at < 0)
                return;
            Match cls = Regex.Match(text, @"^\.class [^\n]*?L([^;\n]+);", RegexOptions.Multiline);
            string className = cls.Success ? cls.Groups[1].Value : "?";
            className = className.Substring(className.LastIndexOf('/') + 1);
            while (at >= 0)
            {
                int m = text.LastIndexOf("\n.method ", at, StringComparison.Ordinal);
                string method = "";
                if (m >= 0)
                {
                    string line = text.Substring(m + 9, Math.Min(200, text.Length - m - 9));
                    line = line.Substring(0, Math.Max(0, line.IndexOf('(')));
                    method = "." + line.Substring(line.LastIndexOf(' ') + 1);
                    if (method == ".<init>" || method == ".<clinit>")
                        method = "";
                }
                into.Add(className + method);
                at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal);
            }
        }

        // name -> "0x7f..." for one resource type, from res/values/public.xml
        static Dictionary<string, string> ReadPublicIds(string projectDir, string type)
        {
            var result = new Dictionary<string, string>();
            string file = Path.Combine(projectDir, "res", "values", "public.xml");
            if (!File.Exists(file))
                return result;
            foreach (Match m in Regex.Matches(File.ReadAllText(file, Encoding.UTF8),
                "<public type=\"" + type + "\" name=\"([^\"]+)\" id=\"(0x[0-9a-f]+)\""))
                result[m.Groups[1].Value] = m.Groups[2].Value;
            return result;
        }

        static int U16(byte[] d, int i)
        {
            return (d[i] << 8) | d[i + 1];
        }

        static uint U32(byte[] d, int i)
        {
            return (uint)((d[i] << 24) | (d[i + 1] << 16) | (d[i + 2] << 8) | d[i + 3]);
        }

        /// <summary>How text styles/layouts choose their font, e.g. "sans-serif" -> 23.</summary>
        public static List<KeyValuePair<string, int>> FontUsage(string projectDir)
        {
            var counts = new Dictionary<string, int>();
            Action<string> add = v => { counts[v] = counts.ContainsKey(v) ? counts[v] + 1 : 1; };
            var strings = ReadDefaultStrings(projectDir);
            foreach (string file in StyleFiles(projectDir))
                foreach (Match m in StyleFontItem.Matches(File.ReadAllText(file, Encoding.UTF8)))
                    add(Resolve(m.Groups[2].Value.Trim(), strings));
            foreach (string file in LayoutFiles(projectDir))
                foreach (Match m in LayoutFontAttr.Matches(File.ReadAllText(file, Encoding.UTF8)))
                    add(Resolve(m.Groups[2].Value.Trim(), strings));
            return counts.OrderByDescending(kv => kv.Value).ToList();
        }

        /// <summary>Overwrites one font file with another font (file name stays, so the app still finds it).</summary>
        public static void ReplaceFont(string projectDir, string fontRelPath, string newFont)
        {
            if (!IsFontFile(newFont))
                throw new InvalidDataException("\"" + Path.GetFileName(newFont) + "\" is not a TTF/OTF font.");
            string target = Path.Combine(projectDir, fontRelPath.Replace('/', '\\'));
            Backup(projectDir, target);
            string temp = target + ".copying";
            File.Copy(newFont, temp, true);
            File.Copy(temp, target, true);
            File.Delete(temp);
        }

        // TrueType (00 01 00 00 / "true"), OpenType CFF ("OTTO") or a collection ("ttcf").
        public static bool IsFontFile(string file)
        {
            try
            {
                byte[] head = new byte[4];
                using (var fs = File.OpenRead(file))
                    if (fs.Read(head, 0, 4) != 4)
                        return false;
                string tag = Encoding.ASCII.GetString(head);
                return (head[0] == 0 && head[1] == 1 && head[2] == 0 && head[3] == 0) || tag == "OTTO" || tag == "true" || tag == "ttcf";
            }
            catch
            {
                return false;
            }
        }

        // Weight words in font file names, longest first so "extrabold" wins over "bold".
        static readonly KeyValuePair<string, int>[] WeightWords =
        {
            new KeyValuePair<string, int>("extrablack", 950), new KeyValuePair<string, int>("ultrablack", 950),
            new KeyValuePair<string, int>("extralight", 200), new KeyValuePair<string, int>("ultralight", 200),
            new KeyValuePair<string, int>("extrabold", 800), new KeyValuePair<string, int>("ultrabold", 800),
            new KeyValuePair<string, int>("semibold", 600), new KeyValuePair<string, int>("demibold", 600),
            new KeyValuePair<string, int>("hairline", 100), new KeyValuePair<string, int>("regular", 400),
            new KeyValuePair<string, int>("medium", 500), new KeyValuePair<string, int>("normal", 400),
            new KeyValuePair<string, int>("light", 300), new KeyValuePair<string, int>("black", 900),
            new KeyValuePair<string, int>("heavy", 900), new KeyValuePair<string, int>("thin", 100),
            new KeyValuePair<string, int>("bold", 700), new KeyValuePair<string, int>("book", 400),
        };

        /// <summary>
        /// Weight (100..950) and italic flag of a font: from its OS/2 table, or from words in the file name
        /// ("Bold", "Medium"...) when the table says nothing useful. Returns 400 when unknown.
        /// </summary>
        public static int FontWeight(string fontFile, out bool italic)
        {
            string name = Path.GetFileNameWithoutExtension(fontFile).ToLowerInvariant().Replace("-", "").Replace("_", "").Replace(" ", "");
            italic = name.Contains("italic") || name.Contains("oblique");
            int fromName = 0;
            foreach (var w in WeightWords)
                if (name.Contains(w.Key))
                {
                    fromName = w.Value;
                    break;
                }
            int fromTable = 0;
            try
            {
                byte[] d = File.ReadAllBytes(fontFile);
                int font = 0;
                if (d.Length > 16 && d[0] == 't' && d[1] == 't' && d[2] == 'c' && d[3] == 'f')
                    font = (int)U32(d, 12);
                int numTables = U16(d, font + 4);
                for (int i = 0; i < numTables; i++)
                {
                    int rec = font + 12 + i * 16;
                    if (Encoding.ASCII.GetString(d, rec, 4) != "OS/2")
                        continue;
                    int t = (int)U32(d, rec + 8);
                    fromTable = U16(d, t + 4);
                    if ((U16(d, t + 62) & 1) != 0)
                        italic = true;
                }
            }
            catch { }
            // Variable fonts and some old fonts report 400 for every file: trust a weight word in the name then.
            if (fromTable >= 100 && fromTable <= 1000 && !(fromTable == 400 && fromName != 0 && fromName != 400))
                return fromTable;
            return fromName != 0 ? fromName : 400;
        }

        /// <summary>A set of weights of one font family (a folder of TTF/OTF files), used to replace fonts weight for weight.</summary>
        public class FontSet
        {
            public class Face
            {
                public int Weight;
                public bool Italic;
                public string Path;
            }

            public string Name, Folder;
            public bool BuiltIn;
            public List<Face> Faces = new List<Face>();

            /// <summary>All TTF/OTF fonts in the folder and its subfolders (woff/woff2 are ignored: Android can't use them).</summary>
            public static FontSet Load(string folder, bool builtIn)
            {
                var set = new FontSet { Folder = folder, BuiltIn = builtIn };
                if (!Directory.Exists(folder))
                    return set;
                foreach (string f in Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if ((ext != ".ttf" && ext != ".otf") || !IsFontFile(f))
                        continue;
                    bool italic;
                    int w = FontWeight(f, out italic);
                    if (set.Faces.Any(x => x.Weight == w && x.Italic == italic))
                        continue; // first file of a weight wins
                    set.Faces.Add(new Face { Weight = w, Italic = italic, Path = f });
                }
                set.Faces = set.Faces.OrderBy(x => x.Weight).ThenBy(x => x.Italic).ToList();
                var regular = set.Pick(400, false);
                set.Name = regular == null ? System.IO.Path.GetFileName(folder) : (FamilyName(regular) ?? System.IO.Path.GetFileName(folder));
                return set;
            }

            /// <summary>The file closest to the wanted weight (same italic style when the set has it); null for an empty set.</summary>
            public string Pick(int weight, bool italic)
            {
                var pool = Faces.Where(x => x.Italic == italic).ToList();
                if (pool.Count == 0)
                    pool = Faces;
                if (pool.Count == 0)
                    return null;
                // Ties go lighter for normal text and heavier for bold text, like CSS font matching.
                return pool.OrderBy(x => Math.Abs(x.Weight - weight))
                    .ThenBy(x => weight <= 400 ? x.Weight : -x.Weight).First().Path;
            }

            public override string ToString()
            {
                return Name + " (" + Faces.Count(x => !x.Italic) + " weights)";
            }
        }

        /// <summary>Scripts that mean a font is made for one other language (Thai, Hindi...): "Replace all" leaves those alone.</summary>
        public static bool IsOtherScriptFont(FontFile f)
        {
            if (String.IsNullOrEmpty(f.Scripts))
                return false;
            var scripts = f.Scripts.Split(new[] { ", " }, StringSplitOptions.None);
            bool arabicScript = scripts.Any(s => s.StartsWith("Persian") || s == "Arabic" || s == "Urdu");
            bool other = scripts.Any(s => s != "Latin" && s != "Cyrillic" && s != "Greek" && s != "symbols only"
                && !s.StartsWith("Persian") && s != "Arabic" && s != "Urdu");
            return other && !arabicScript;
        }

        /// <summary>Replaces each font file with the set's font of the same weight. Returns "file -> font" lines.</summary>
        public static List<string> ReplaceFonts(string projectDir, IEnumerable<FontFile> targets, FontSet set)
        {
            var done = new List<string>();
            foreach (var t in targets)
            {
                bool italic;
                int w = FontWeight(t.FullPath, out italic);
                string pick = set.Pick(w, italic);
                if (pick == null)
                    throw new InvalidOperationException("The font folder has no TTF/OTF files.");
                ReplaceFont(projectDir, t.RelPath, pick);
                done.Add(Path.GetFileName(t.RelPath) + " (" + w + (italic ? " italic" : "") + ") → " + Path.GetFileName(pick));
            }
            return done;
        }

        public class DefaultFontResult
        {
            public int StyleItems, LayoutAttrs, Themes;
            /// <summary>Weights added, e.g. "400 Vazirmatn-Regular.ttf".</summary>
            public List<string> Weights = new List<string>();
        }

        // System font family -> weight, for giving each text style the set's font of the same weight.
        static int SystemFamilyWeight(string family)
        {
            switch (family)
            {
                case "sans-serif-thin": return 100;
                case "sans-serif-light": return 300;
                case "sans-serif-medium": return 500;
                case "sans-serif-black": return 900;
                default: return 400;
            }
        }

        static string DefaultFontResName(int weight)
        {
            switch (weight)
            {
                case 100: return DefaultFontName + "_thin";
                case 300: return DefaultFontName + "_light";
                case 500: return DefaultFontName + "_medium";
                case 900: return DefaultFontName + "_black";
                default: return DefaultFontName;
            }
        }

        /// <summary>One font file for every weight (the old single-file "Set app font").</summary>
        public static DefaultFontResult SetDefaultFont(string projectDir, string newFont)
        {
            if (!IsFontFile(newFont))
                throw new InvalidDataException("\"" + Path.GetFileName(newFont) + "\" is not a TTF/OTF font.");
            var set = new FontSet { Name = FamilyName(newFont) };
            set.Faces.Add(new FontSet.Face { Weight = 400, Path = newFont });
            return SetDefaultFont(projectDir, set);
        }

        /// <summary>
        /// Adds the font as res/font/aet_font.* and points the app/activity themes plus every
        /// text style and layout that used a system sans-serif font at it.
        /// </summary>
        /// <summary>
        /// Adds the set's fonts as res/font/aet_font*.ttf and points the app/activity themes plus every text style and
        /// layout that used a system sans-serif font at the one of the same weight (sans-serif-medium -> medium...).
        /// </summary>
        public static DefaultFontResult SetDefaultFont(string projectDir, FontSet set)
        {
            var result = new DefaultFontResult();
            string fontDir = Path.Combine(projectDir, "res", "font");
            Directory.CreateDirectory(fontDir);
            if (set.Pick(400, false) == null)
                throw new InvalidOperationException("The font folder has no TTF/OTF files.");

            // Which file each system weight gets; weights that would get the regular file just use it.
            var files = new Dictionary<int, string>();
            foreach (int w in new[] { 400, 100, 300, 500, 900 })
            {
                string pick = set.Pick(w, false);
                if (w == 400 || !String.Equals(pick, files[400], StringComparison.OrdinalIgnoreCase))
                    files[w] = pick;
            }
            // Copy next to the targets first; the previous fonts are removed only after every copy worked,
            // so a failed copy leaves the app font (and the XML that points at it) intact.
            var copied = new Dictionary<string, string>();
            foreach (var kv in files)
            {
                string temp = Path.Combine(fontDir, DefaultFontResName(kv.Key) + ".copying");
                File.Copy(kv.Value, temp, true);
                copied[temp] = DefaultFontResName(kv.Key) + (Path.GetExtension(kv.Value).ToLowerInvariant() == ".otf" ? ".otf" : ".ttf");
            }
            // An app that was made with this tool before already has such files, and its styles use them.
            // Those are originals to keep, and a weight the new font lacks still needs a file.
            var before = Directory.GetFiles(fontDir, DefaultFontName + "*").Where(f => !copied.ContainsKey(f)).ToList();
            if (!DefaultFontAdded(projectDir))
                foreach (string old in before)
                    Backup(projectDir, old);
            string marker = Path.Combine(projectDir, BackupDirName, AddedMarker);
            Directory.CreateDirectory(Path.GetDirectoryName(marker));
            File.WriteAllText(marker, "The app font was set here; res/font/aet_font* are not the app's own unless kept in this folder.");
            foreach (string old in before)
                File.Delete(old);
            foreach (var kv in copied)
                File.Move(kv.Key, Path.Combine(fontDir, kv.Value));
            foreach (string name in before.Select(Path.GetFileNameWithoutExtension).Distinct())
                if (!copied.Values.Any(v => Path.GetFileNameWithoutExtension(v) == name))
                    File.Copy(files[400], Path.Combine(fontDir, name + (Path.GetExtension(files[400]).ToLowerInvariant() == ".otf" ? ".otf" : ".ttf")), true);
            foreach (var kv in files.OrderBy(k => k.Key))
                result.Weights.Add(kv.Key + " " + Path.GetFileName(kv.Value));

            string fontRef = "@font/" + DefaultFontName;
            Func<string, string> refFor = family =>
            {
                int w = SystemFamilyWeight(family);
                return "@font/" + DefaultFontResName(files.ContainsKey(w) ? w : 400);
            };

            var strings = ReadDefaultStrings(projectDir);
            bool hasAppCompatAttr = File.Exists(Path.Combine(projectDir, "res", "values", "attrs.xml")) &&
                File.ReadAllText(Path.Combine(projectDir, "res", "values", "attrs.xml"), Encoding.UTF8).Contains("<attr name=\"fontFamily\"");
            var themes = new HashSet<string>(Regex.Matches(File.ReadAllText(Path.Combine(projectDir, "AndroidManifest.xml"), Encoding.UTF8),
                @"android:theme=""@style/([^""]+)""").Cast<Match>().Select(m => m.Groups[1].Value));

            foreach (string file in StyleFiles(projectDir))
            {
                string text = File.ReadAllText(file, Encoding.UTF8);
                int items = 0, themed = 0;
                string updated = StyleFontItem.Replace(text, m =>
                {
                    string v = Resolve(m.Groups[2].Value.Trim(), strings);
                    if (v == fontRef || KeepFamily.IsMatch(v) || v.StartsWith("@font/"))
                        return m.Value;
                    items++;
                    return m.Groups[1].Value + refFor(v) + m.Groups[3].Value;
                });
                // Themes of the app and its activities get the font too, so plain TextViews use it.
                updated = Regex.Replace(updated, @"<style name=""([^""]+)""([^>]*?)(/>|>(.*?)</style>)", m =>
                {
                    if (!themes.Contains(m.Groups[1].Value))
                        return m.Value;
                    string body = m.Groups[3].Value == "/>" ? "" : m.Groups[4].Value;
                    string add = "";
                    if (!body.Contains("name=\"android:fontFamily\""))
                        add += "\n        <item name=\"android:fontFamily\">" + fontRef + "</item>";
                    if (hasAppCompatAttr && !body.Contains("name=\"fontFamily\""))
                        add += "\n        <item name=\"fontFamily\">" + fontRef + "</item>";
                    if (add == "")
                        return m.Value;
                    themed++;
                    return "<style name=\"" + m.Groups[1].Value + "\"" + m.Groups[2].Value + ">" + body.TrimEnd() + add + "\n    </style>";
                }, RegexOptions.Singleline);
                if (updated != text)
                {
                    Backup(projectDir, file);
                    File.WriteAllText(file, updated, Utf8NoBom);
                    result.StyleItems += items;
                    result.Themes += themed;
                }
            }

            foreach (string file in LayoutFiles(projectDir))
            {
                string text = File.ReadAllText(file, Encoding.UTF8);
                int n = 0;
                string updated = LayoutFontAttr.Replace(text, m =>
                {
                    string v = Resolve(m.Groups[2].Value.Trim(), strings);
                    if (v == fontRef || KeepFamily.IsMatch(v) || v.StartsWith("@font/") || v.StartsWith("?"))
                        return m.Value;
                    n++;
                    return m.Groups[1].Value + refFor(v) + m.Groups[3].Value;
                });
                if (n > 0)
                {
                    Backup(projectDir, file);
                    File.WriteAllText(file, updated, Utf8NoBom);
                    result.LayoutAttrs += n;
                }
            }
            return result;
        }

        public static bool HasBackup(string projectDir)
        {
            return Directory.Exists(Path.Combine(projectDir, BackupDirName));
        }

        /// <summary>Puts back every changed style/layout/font file and removes the added default font.</summary>
        public static int Restore(string projectDir)
        {
            string backupRoot = Path.Combine(projectDir, BackupDirName), fontDir = Path.Combine(projectDir, "res", "font");
            int n = 0;
            // aet_font.ttf and the weights aet_font_medium.ttf ...; those the app had before come back below
            if (DefaultFontAdded(projectDir) && Directory.Exists(fontDir))
                foreach (string f in Directory.GetFiles(fontDir, DefaultFontName + "*"))
                    File.Delete(f);
            if (Directory.Exists(backupRoot))
            {
                File.Delete(Path.Combine(backupRoot, AddedMarker));
                foreach (string f in Directory.EnumerateFiles(backupRoot, "*", SearchOption.AllDirectories))
                {
                    File.Copy(f, Path.Combine(projectDir, f.Substring(backupRoot.Length + 1)), true);
                    n++;
                }
                Directory.Delete(backupRoot, true);
            }
            if (Directory.Exists(fontDir) && !Directory.EnumerateFileSystemEntries(fontDir).Any())
                Directory.Delete(fontDir);
            return n;
        }

        const string AddedMarker = "app_font_set.txt";

        // Was the app font set in this project? Versions before 1.84 left no marker, but kept the styles they changed.
        static bool DefaultFontAdded(string projectDir)
        {
            string root = Path.Combine(projectDir, BackupDirName), res = Path.Combine(root, "res");
            return File.Exists(Path.Combine(root, AddedMarker)) || Directory.Exists(res) &&
                Directory.GetDirectories(res).Any(d => Path.GetFileName(d).StartsWith("values") || Path.GetFileName(d).StartsWith("layout"));
        }

        static void Backup(string projectDir, string file)
        {
            if (Path.GetFileName(file).StartsWith(DefaultFontName) && DefaultFontAdded(projectDir))
                return; // added here, not the app's own
            string backup = Path.Combine(projectDir, BackupDirName, file.Substring(projectDir.Length + 1));
            if (File.Exists(backup))
                return; // keep the very first original
            Directory.CreateDirectory(Path.GetDirectoryName(backup));
            File.Copy(file, backup);
        }

        static IEnumerable<string> StyleFiles(string projectDir)
        {
            string res = Path.Combine(projectDir, "res");
            if (!Directory.Exists(res))
                return new string[0];
            return Directory.GetDirectories(res, "values*").Select(d => Path.Combine(d, "styles.xml")).Where(File.Exists);
        }

        static IEnumerable<string> LayoutFiles(string projectDir)
        {
            string res = Path.Combine(projectDir, "res");
            if (!Directory.Exists(res))
                return new string[0];
            return Directory.GetDirectories(res, "layout*").SelectMany(d => Directory.GetFiles(d, "*.xml"));
        }

        static Dictionary<string, string> ReadDefaultStrings(string projectDir)
        {
            var map = new Dictionary<string, string>();
            string f = Path.Combine(projectDir, "res", "values", "strings.xml");
            if (File.Exists(f))
                foreach (Match m in Regex.Matches(File.ReadAllText(f, Encoding.UTF8), @"<string name=""([^""]+)""[^>]*>([^<]*)</string>"))
                    map[m.Groups[1].Value] = m.Groups[2].Value;
            return map;
        }

        // "@string/m3_ref_typeface_plain_regular" -> "sans-serif"
        static string Resolve(string value, Dictionary<string, string> strings)
        {
            string v;
            if (value.StartsWith("@string/") && strings.TryGetValue(value.Substring(8), out v))
                return v.Trim();
            return value;
        }
    }
}
