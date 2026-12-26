using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    /// <summary>
    /// Right-to-left layout for normal Android apps (optional). Android mirrors a screen by itself, but only when the
    /// manifest allows it and the layouts say start/end instead of left/right. This turns both on, and on request
    /// makes the app right-to-left on every phone, whatever its language. Every change is written down in
    /// aet_rtl.txt and undone one by one, so edits made later by other tools in the same files stay.
    /// </summary>
    public static class RtlLayout
    {
        public const string RecordFile = "aet_rtl.txt";

        public class Result
        {
            public int Places, Files, Icons, Themes;
        }

        static readonly Dictionary<string, string> Names = BuildNames();
        static readonly string[] GravityNames = { "android:gravity", "android:layout_gravity", "android:foregroundGravity" };

        static Dictionary<string, string> BuildNames()
        {
            var d = new Dictionary<string, string>
            {
                { "android:layout_marginLeft", "android:layout_marginStart" }, { "android:layout_marginRight", "android:layout_marginEnd" },
                { "android:paddingLeft", "android:paddingStart" }, { "android:paddingRight", "android:paddingEnd" },
                { "android:layout_toLeftOf", "android:layout_toStartOf" }, { "android:layout_toRightOf", "android:layout_toEndOf" },
                { "android:layout_alignLeft", "android:layout_alignStart" }, { "android:layout_alignRight", "android:layout_alignEnd" },
                { "android:layout_alignParentLeft", "android:layout_alignParentStart" }, { "android:layout_alignParentRight", "android:layout_alignParentEnd" },
                { "app:layout_goneMarginLeft", "app:layout_goneMarginStart" }, { "app:layout_goneMarginRight", "app:layout_goneMarginEnd" },
            };
            foreach (string a in new[] { "Left", "Right" })
                foreach (string b in new[] { "Left", "Right" })
                    d["app:layout_constraint" + a + "_to" + b + "Of"] = "app:layout_constraint" + Relative(a) + "_to" + Relative(b) + "Of";
            return d;
        }

        static string Relative(string side)
        {
            return side == "Left" ? "Start" : "End";
        }

        public static bool IsApplied(string projectDir)
        {
            return File.Exists(Path.Combine(projectDir, RecordFile));
        }

        /// <param name="everyPhone">right-to-left also when the phone's language is not</param>
        public static Result Apply(string projectDir, bool everyPhone)
        {
            Undo(projectDir); // start from the app's own state: running twice gives the same result
            var result = new Result();
            var record = new List<string>();
            try
            {
                string res = Path.Combine(projectDir, "res");
                HashSet<string> usable = UsableNames(res);
                foreach (string file in XmlFiles(res, "layout"))
                    Change(projectDir, file, record, result, (index, tag, parent, attrs) => FixTag(tag, parent, attrs, usable));
                FixIcons(projectDir, res, record, result);
                foreach (string file in XmlFiles(res, "values").Where(f => Path.GetFileName(f) == "styles.xml"))
                    FixStyles(projectDir, file, record, result);
                FixManifest(projectDir, record);
                if (everyPhone)
                    ForceThemes(projectDir, res, record, result);
            }
            finally
            {
                // Also after a failure half way: what was changed can then still be undone.
                File.WriteAllLines(Path.Combine(projectDir, RecordFile), record.ToArray(), new UTF8Encoding(false));
            }
            return result;
        }

        #region Layout files
        static IEnumerable<string> XmlFiles(string res, string kind)
        {
            if (!Directory.Exists(res))
                yield break;
            foreach (string dir in Directory.GetDirectories(res, kind + "*"))
            {
                string name = Path.GetFileName(dir);
                if ((name == kind || name.StartsWith(kind + "-")) && !name.Contains("-ldrtl"))
                    foreach (string f in Directory.GetFiles(dir, "*.xml"))
                        yield return f;
            }
        }

        // The app's own copy of ConstraintLayout must know the start/end names, and its animations must not still use left/right.
        static HashSet<string> UsableNames(string res)
        {
            var usable = new HashSet<string>(Names.Where(n => n.Key.StartsWith("android:")).Select(n => n.Key));
            string attrsFile = Path.Combine(res, "values", "attrs.xml");
            if (!File.Exists(attrsFile))
                return usable;
            bool motion = XmlFiles(res, "xml").Any(f => Regex.IsMatch(File.ReadAllText(f, Encoding.UTF8), "layout_constraint(Left|Right)_"));
            if (motion)
                return usable;
            string attrs = File.ReadAllText(attrsFile, Encoding.UTF8);
            var app = Names.Where(n => n.Key.StartsWith("app:")).ToList();
            if (app.All(n => !attrs.Contains("\"" + n.Key.Substring(4) + "\"") || attrs.Contains("\"" + n.Value.Substring(4) + "\"")))
                foreach (var n in app)
                    usable.Add(n.Key);
            return usable;
        }

        // One start, end or empty tag. Values may hold a raw '>'.
        static readonly Regex Tag = new Regex(@"<(?<close>/)?(?<name>[A-Za-z_][\w.$\-]*)(?<attrs>(?:\s+[\w:.\-]+=(?:""[^""]*""|'[^']*'))*)(?<end>\s*/?>)");
        static readonly Regex Attr = new Regex(@"(?<space>\s+)(?<name>[\w:.\-]+)=""(?<value>[^""]*)""");

        class Edit
        {
            public string Attrs;
            public readonly List<string[]> Steps = new List<string[]>(); // kind, new, old
        }

        static string EditTags(string text, Func<int, string, string, string, string> edit)
        {
            var open = new Stack<string>();
            int index = -1;
            return Tag.Replace(text, m =>
            {
                if (m.Groups["close"].Success)
                {
                    if (open.Count > 0)
                        open.Pop();
                    return m.Value;
                }
                index++;
                string attrs = m.Groups["attrs"].Value;
                string changed = edit(index, m.Groups["name"].Value, open.Count > 0 ? open.Peek() : "", attrs);
                if (!m.Groups["end"].Value.Contains("/"))
                    open.Push(m.Groups["name"].Value);
                return changed == attrs ? m.Value : "<" + m.Groups["name"].Value + changed + m.Groups["end"].Value;
            });
        }

        static void Change(string projectDir, string file, List<string> record, Result result, Func<int, string, string, string, Edit> fix)
        {
            string text = File.ReadAllText(file, Encoding.UTF8);
            string rel = file.Substring(projectDir.TrimEnd('\\', '/').Length + 1);
            var steps = new List<string>();
            string updated = EditTags(text, (index, tag, parent, attrs) =>
            {
                Edit e = fix(index, tag, parent, attrs);
                foreach (string[] s in e.Steps)
                    steps.Add(String.Join("\t", new[] { s[0], rel, index.ToString(), s[1], s[2] }));
                return e.Attrs;
            });
            if (steps.Count == 0)
                return;
            File.WriteAllText(file, updated, new UTF8Encoding(false));
            record.AddRange(steps);
            result.Places += steps.Count;
            result.Files++;
        }

        static bool HasAttr(string attrs, string name)
        {
            return attrs.Contains(" " + name + "=\"") || Regex.IsMatch(attrs, @"\s" + Regex.Escape(name) + "=\"");
        }

        static Edit FixTag(string tag, string parent, string attrs, HashSet<string> usable)
        {
            var e = new Edit { Attrs = attrs };
            if (attrs == "")
                return e;
            // The code opens a side menu by its side: with another name for it the app would crash.
            // The top view of a file counts too, as the file may be included in such a menu.
            bool inDrawer = parent == "" || parent.EndsWith("DrawerLayout");
            e.Attrs = Attr.Replace(attrs, m =>
            {
                string name = m.Groups["name"].Value, value = m.Groups["value"].Value, to;
                if (usable.Contains(name) && Names.TryGetValue(name, out to) && !HasAttr(attrs, to))
                {
                    e.Steps.Add(new[] { "name", to, name });
                    return m.Groups["space"].Value + to + "=\"" + value + "\"";
                }
                if (GravityNames.Contains(name) && !(inDrawer && name == "android:layout_gravity"))
                {
                    string g = RelativeGravity(value);
                    if (g != value)
                    {
                        e.Steps.Add(new[] { "value", name + "=" + g, value });
                        return m.Groups["space"].Value + name + "=\"" + g + "\"";
                    }
                }
                return m.Value;
            });
            return e;
        }

        static string RelativeGravity(string value)
        {
            string[] parts = value.Split('|');
            if (parts.Contains("left") && parts.Contains("right"))
                return value; // fills the width
            return String.Join("|", parts.Select(p => p == "left" ? "start" : p == "right" ? "end" : p));
        }
        #endregion

        #region Icons, styles, manifest
        // Arrows that point along the reading direction. Not: up and down, or player buttons (also "forward 30").
        static readonly Regex ArrowName = new Regex(@"(^|_)(back|forward|chevron|arrow)(_|\d|$)");
        static readonly Regex NotArrow = new Regex(@"(^|_)(up|down|top|bottom|drop|dropdown|expand|collapse|skip|play|player|media|exo|fast|rewind|replay|refresh|background|camera|north|south|sync|swap)(_|\d|$)|(back|forward|backward)_?(5|10|15|20|30|45|60)(_|s|$)");

        static void FixIcons(string projectDir, string res, List<string> record, Result result)
        {
            // Names the app already has a mirrored picture for
            var mirrored = new HashSet<string>();
            if (Directory.Exists(res))
                foreach (string dir in Directory.GetDirectories(res, "drawable*-ldrtl*"))
                    foreach (string f in Directory.GetFiles(dir))
                        mirrored.Add(Path.GetFileNameWithoutExtension(f));
            foreach (string file in XmlFiles(res, "drawable"))
            {
                string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                if (!ArrowName.IsMatch(name) || NotArrow.IsMatch(name) || mirrored.Contains(Path.GetFileNameWithoutExtension(file)))
                    continue;
                int before = result.Files, places = result.Places;
                Change(projectDir, file, record, result, (index, tag, parent, attrs) =>
                {
                    var e = new Edit { Attrs = attrs };
                    if (index == 0 && tag == "vector" && !HasAttr(attrs, "android:autoMirrored"))
                    {
                        e.Attrs = attrs + " android:autoMirrored=\"true\"";
                        e.Steps.Add(new[] { "added", "android:autoMirrored=true", "" });
                    }
                    return e;
                });
                result.Icons += result.Files - before;
                result.Files = before;
                result.Places = places;
            }
            MirrorPictures(projectDir, res, mirrored, record, result);
        }

        // Old apps have pictures (PNG) instead: a mirrored copy goes in the folder Android uses for right-to-left
        // languages. That folder follows the phone's language, so on other phones these arrows keep their side.
        static void MirrorPictures(string projectDir, string res, HashSet<string> mirrored, List<string> record, Result result)
        {
            if (!Directory.Exists(res))
                return;
            foreach (string dir in Directory.GetDirectories(res, "drawable*"))
            {
                // drawable, drawable-hdpi, drawable-hdpi-v4 ...: with other qualifiers the order of the names matters
                Match q = Regex.Match(Path.GetFileName(dir), @"^drawable(-(?:l|m|h|xh|xxh|xxxh|no)dpi)?(-v\d+)?$");
                if (!q.Success)
                    continue;
                foreach (string file in Directory.GetFiles(dir, "*.png"))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (name.EndsWith(".9") || !ArrowName.IsMatch(name.ToLowerInvariant()) || NotArrow.IsMatch(name.ToLowerInvariant()) || mirrored.Contains(name))
                        continue;
                    string rel = Path.Combine("res", "drawable-ldrtl" + q.Groups[1].Value + (q.Groups[2].Success ? "-v17" : ""), Path.GetFileName(file));
                    string target = Path.Combine(projectDir, rel);
                    if (File.Exists(target))
                        continue;
                    try
                    {
                        using (var picture = new Bitmap(file))
                        using (var copy = new Bitmap(picture.Width, picture.Height, PixelFormat.Format32bppArgb))
                        {
                            for (int y = 0; y < picture.Height; y++)
                                for (int x = 0; x < picture.Width; x++)
                                    copy.SetPixel(picture.Width - 1 - x, y, picture.GetPixel(x, y));
                            Directory.CreateDirectory(Path.GetDirectoryName(target));
                            record.Add(String.Join("\t", new[] { "created", rel, "", "", "" }));
                            copy.Save(target, ImageFormat.Png);
                        }
                        result.Icons++;
                    }
                    catch (ArgumentException)
                    {
                        // Not a picture Windows can read (WebP named .png): that arrow keeps its side.
                    }
                }
            }
        }

        static readonly Regex Style = new Regex(@"<style\s+(?<attrs>[^>]*?)(?:/>|>(?<body>.*?)</style>)", RegexOptions.Singleline);
        static readonly Regex Item = new Regex(@"<item name=""(?<name>[^""]+)"">(?<value>[^<]*)</item>");

        static string StyleName(Match style)
        {
            return Regex.Match(style.Groups["attrs"].Value, @"name=""([^""]*)""").Groups[1].Value;
        }

        static void FixStyles(string projectDir, string file, List<string> record, Result result)
        {
            string rel = file.Substring(projectDir.TrimEnd('\\', '/').Length + 1);
            var steps = new List<string>();
            string text = File.ReadAllText(file, Encoding.UTF8);
            string updated = Style.Replace(text, s =>
            {
                if (!s.Groups["body"].Success)
                    return s.Value;
                string style = StyleName(s), body = s.Groups["body"].Value;
                string changed = Item.Replace(body, i =>
                {
                    string name = i.Groups["name"].Value, value = i.Groups["value"].Value, to;
                    if (name.StartsWith("android:") && Names.TryGetValue(name, out to) && !body.Contains("\"" + to + "\""))
                    {
                        steps.Add(String.Join("\t", new[] { "sname", rel, style, to, name }));
                        return i.Value.Replace("\"" + name + "\"", "\"" + to + "\"");
                    }
                    if (GravityNames.Contains(name) && RelativeGravity(value) != value)
                    {
                        steps.Add(String.Join("\t", new[] { "svalue", rel, style, name + "=" + RelativeGravity(value), value }));
                        return "<item name=\"" + name + "\">" + RelativeGravity(value) + "</item>";
                    }
                    return i.Value;
                });
                return changed == body ? s.Value : s.Value.Replace(body, changed);
            });
            if (steps.Count == 0)
                return;
            File.WriteAllText(file, updated, new UTF8Encoding(false));
            record.AddRange(steps);
            result.Places += steps.Count;
            result.Files++;
        }

        static readonly Regex Application = new Regex(@"<application\b[^>]*>", RegexOptions.Singleline);
        static readonly Regex Supports = new Regex(@"\sandroid:supportsRtl=""([^""]*)""");

        static void FixManifest(string projectDir, List<string> record)
        {
            string file = Path.Combine(projectDir, "AndroidManifest.xml");
            string text = File.ReadAllText(file, Encoding.UTF8);
            Match app = Application.Match(text);
            if (!app.Success)
                return;
            Match now = Supports.Match(app.Value);
            if (now.Success && now.Groups[1].Value == "true")
                return;
            string tag = now.Success ? Supports.Replace(app.Value, " android:supportsRtl=\"true\"", 1) : app.Value.Insert("<application".Length, " android:supportsRtl=\"true\"");
            File.WriteAllText(file, text.Remove(app.Index, app.Length).Insert(app.Index, tag), new UTF8Encoding(false));
            record.Add(String.Join("\t", new[] { "manifest", "AndroidManifest.xml", "", "true", now.Success ? now.Groups[1].Value : "" }));
        }

        const string ForcedItem = "<item name=\"android:layoutDirection\">rtl</item>";

        // Without this the direction follows the phone's language. A view reads the attribute from its theme when it has none itself.
        static void ForceThemes(string projectDir, string res, List<string> record, Result result)
        {
            string manifest = File.ReadAllText(Path.Combine(projectDir, "AndroidManifest.xml"), Encoding.UTF8);
            var themes = new HashSet<string>(Regex.Matches(manifest, @"android:theme=""@style/([^""]+)""").Cast<Match>().Select(m => m.Groups[1].Value));
            themes.UnionWith(SplashScreen.OriginalThemes(projectDir)); // the start screen's theme, behind the one made for the splash
            foreach (string file in XmlFiles(res, "values").Where(f => Path.GetFileName(f) == "styles.xml"))
            {
                string rel = file.Substring(projectDir.TrimEnd('\\', '/').Length + 1);
                var steps = new List<string>();
                string text = File.ReadAllText(file, Encoding.UTF8);
                string updated = Style.Replace(text, s =>
                {
                    string style = StyleName(s), body = s.Groups["body"].Value;
                    if (!themes.Contains(style) || body.Contains("\"android:layoutDirection\""))
                        return s.Value;
                    steps.Add(String.Join("\t", new[] { "forced", rel, style, "", s.Groups["body"].Success ? "" : "empty" }));
                    return "<style " + s.Groups["attrs"].Value.TrimEnd() + ">" + "\n        " + ForcedItem + (body == "" ? "\n    " : body) + "</style>";
                });
                if (steps.Count == 0)
                    continue;
                File.WriteAllText(file, updated, new UTF8Encoding(false));
                record.AddRange(steps);
                result.Themes += steps.Count;
            }
        }
        #endregion

        #region Undo
        /// <summary>Takes back exactly what Apply changed.</summary>
        public static void Undo(string projectDir)
        {
            string recordPath = Path.Combine(projectDir, RecordFile);
            if (!File.Exists(recordPath))
                return;
            var steps = File.ReadAllLines(recordPath, Encoding.UTF8).Select(l => l.Split('\t')).Where(p => p.Length == 5).ToList();
            foreach (var g in steps.GroupBy(p => p[1]))
            {
                string file = Path.Combine(projectDir, g.Key);
                if (!File.Exists(file))
                    continue;
                if (g.Any(p => p[0] == "created"))
                {
                    File.Delete(file);
                    string dir = Path.GetDirectoryName(file);
                    if (!Directory.EnumerateFileSystemEntries(dir).Any())
                        Directory.Delete(dir);
                    continue;
                }
                string text = File.ReadAllText(file, Encoding.UTF8), updated = text;
                var tags = g.Where(p => p[0] == "name" || p[0] == "value" || p[0] == "added").ToLookup(p => p[2]);
                if (tags.Count > 0)
                    updated = EditTags(updated, (index, tag, parent, attrs) =>
                    {
                        foreach (string[] p in tags[index.ToString()])
                            attrs = UndoAttr(attrs, p);
                        return attrs;
                    });
                var styles = g.Where(p => p[0] == "sname" || p[0] == "svalue" || p[0] == "forced").ToLookup(p => p[2]);
                if (styles.Count > 0)
                    updated = Style.Replace(updated, s =>
                    {
                        string all = s.Value;
                        foreach (string[] p in styles[StyleName(s)])
                            all = UndoItem(all, p);
                        return all;
                    });
                foreach (string[] p in g.Where(p => p[0] == "manifest"))
                    updated = Application.Replace(updated, m => Supports.Replace(m.Value, p[4] == "" ? "" : " android:supportsRtl=\"" + p[4] + "\"", 1), 1);
                if (updated != text)
                    File.WriteAllText(file, updated, new UTF8Encoding(false));
            }
            File.Delete(recordPath);
        }

        static string UndoAttr(string attrs, string[] p)
        {
            if (p[0] == "name")
                return Regex.Replace(attrs, @"(\s)" + Regex.Escape(p[3]) + "=\"", "$1" + p[4] + "=\"");
            int eq = p[3].IndexOf('=');
            string name = p[3].Substring(0, eq), now = " " + name + "=\"" + p[3].Substring(eq + 1) + "\"";
            return attrs.Replace(now, p[0] == "added" ? "" : " " + name + "=\"" + p[4] + "\"");
        }

        static string UndoItem(string style, string[] p)
        {
            if (p[0] == "forced")
            {
                style = style.Replace("\n        " + ForcedItem, "");
                return p[4] == "empty" ? Regex.Replace(style, @">\s*</style>$", " />") : style;
            }
            if (p[0] == "sname")
                return style.Replace("<item name=\"" + p[3] + "\">", "<item name=\"" + p[4] + "\">");
            int eq = p[3].IndexOf('=');
            string open = "<item name=\"" + p[3].Substring(0, eq) + "\">";
            return style.Replace(open + p[3].Substring(eq + 1) + "</item>", open + p[4] + "</item>");
        }
        #endregion
    }
}
