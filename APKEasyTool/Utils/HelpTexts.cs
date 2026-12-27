using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    // Texts of games and other apps with files of their own for each language:
    //  - JSON files where the English text itself is the key, so the English file lists only the exceptions
    //    ("Add Word": "Ajouter un mot" is in fr.json only). The other languages tell which texts there are.
    //  - help pages (HTML), lists (XML) and notes (TXT) that exist once per language: help-EN.html, help-FR.html ...
    public static partial class ExternalTexts
    {
        const string Codes = "en|de|es|fr|it|ja|jp|sv|se|nl|pt|ru|ar|fa|ko|kr|zh|cn|tw|tr|pl|fi|da|dk|no|nb|cs|cz|hu|el|gr|ro|id|in|hi|he|iw|uk|ua|vi|th|sk|sl|hr|sr|bg|et|lt|lv|ca|ms|bn|ur";
        static readonly Regex LangFolder = new Regex(@"^(" + Codes + @")([_\-]r?[A-Za-z]{2})?$", RegexOptions.IgnoreCase);
        static readonly Regex LangSuffix = new Regex(@"[._\- ](" + Codes + @")([_\-]r?[A-Z]{2})?$", RegexOptions.IgnoreCase);

        /// <summary>"html/help-EN.html" -> "html/help*.html" and "en"; a file without a language gets "".</summary>
        public static string LanguagePattern(string rel, out string code)
        {
            code = "";
            string[] parts = rel.Replace('\\', '/').Split('/');
            string file = parts[parts.Length - 1], ext = Path.GetExtension(file), name = file.Substring(0, file.Length - ext.Length);
            Match m = LangSuffix.Match(name);
            if (m.Success)
            {
                code = m.Groups[1].Value.ToLowerInvariant();
                name = name.Substring(0, m.Index);
            }
            else if (LangFolder.IsMatch(name))
            {
                code = LangFolder.Match(name).Groups[1].Value.ToLowerInvariant();
                name = "";
            }
            else
                for (int i = parts.Length - 2; i >= 0 && code == ""; i--)
                    if (LangFolder.IsMatch(parts[i]))
                    {
                        code = LangFolder.Match(parts[i]).Groups[1].Value.ToLowerInvariant();
                        parts[i] = "*";
                    }
            parts[parts.Length - 1] = name + "*" + ext;
            return String.Join("/", parts).ToLowerInvariant();
        }

        #region Texts the English JSON file leaves out
        static readonly Regex IdLike = new Regex(@"^[a-z0-9]+([_.\-][A-Za-z0-9]+)+$|^[a-z]+([A-Z][a-z0-9]*)+$|^[A-Z0-9]+(_[A-Z0-9]+)+$");

        static List<string> HiddenKeys(string projectDir, string enFile, object enRoot)
        {
            var en = enRoot as IDictionary<string, object>;
            var hidden = new List<string>();
            if (en == null)
                return hidden;
            string code, pattern = LanguagePattern(Path.GetFileName(enFile), out code);
            var known = new HashSet<string>(en.Keys);
            foreach (string f in Directory.GetFiles(Path.GetDirectoryName(enFile), "*.json").OrderByDescending(x => new FileInfo(x).Length))
            {
                if (f == enFile || LanguagePattern(Path.GetFileName(f), out code) != pattern || code == "")
                    continue;
                IDictionary<string, object> other;
                try { other = Ser().DeserializeObject(File.ReadAllText(f, Encoding.UTF8)) as IDictionary<string, object>; }
                catch { continue; }
                if (other == null)
                    continue;
                foreach (var kv in other)
                    if (kv.Value is string && Regex.IsMatch(kv.Key, @"\p{L}") && known.Add(kv.Key))
                        hidden.Add(kv.Key);
            }
            // Keys such as "menu_title" are names, not texts: then the English file is simply older than the others.
            var texts = hidden.Where(k => !IdLike.IsMatch(k)).ToList();
            return texts.Count(k => k.Contains(" ")) >= 3 && texts.Count * 2 >= hidden.Count ? texts : new List<string>();
        }

        /// <summary>Marks texts found only in the program of the game.</summary>
        public const string ProgramMark = "inside the program (may never be shown)";
        const string ProgramKey = "program|/";

        // Some texts are in no language file at all; the game still looks them up there, so adding them is enough.
        // In the program they are stored next to the texts we know, which tells them from the thousands of others.
        static List<string> ProgramTexts(string projectDir, HashSet<string> known)
        {
            var found = new List<string>();
            string lib = Path.Combine(projectDir, "lib");
            if (known.Count == 0 || !Directory.Exists(lib))
                return found;
            string dir = new[] { "arm64-v8a", "armeabi-v7a", "x86_64", "x86" }.Select(a => Path.Combine(lib, a)).FirstOrDefault(Directory.Exists);
            if (dir == null)
                return found;
            const int near = 15;
            foreach (string file in Directory.GetFiles(dir, "*.so"))
            {
                byte[] b = File.ReadAllBytes(file);
                var last = new Queue<string>(); // the texts just before this one
                int start = 0, after = 0;
                for (int i = 0; i <= b.Length; i++)
                {
                    if (i < b.Length && b[i] != 0)
                    {
                        if (b[i] < 32 && b[i] != 9 && b[i] != 10)
                            start = b.Length + 1; // not a text
                        continue;
                    }
                    int length = i - start;
                    if (length >= 2 && length <= 400)
                    {
                        string s = Encoding.UTF8.GetString(b, start, length);
                        if (s.Contains(" ") && known.Contains(s))
                        {
                            found.AddRange(last);
                            last.Clear();
                            after = near;
                        }
                        else if (after > 0)
                        {
                            after--;
                            found.Add(s);
                        }
                        else
                        {
                            last.Enqueue(s);
                            if (last.Count > near)
                                last.Dequeue();
                        }
                    }
                    start = i + 1;
                }
            }
            return found.Where(s => !known.Contains(s) && IsProgramSentence(s)).Distinct().ToList();
        }

        static bool IsProgramSentence(string s)
        {
            return Regex.IsMatch(s, @"^[A-Z][A-Za-z]*[ ,'][^\n]*[^\s]$") &&
                !Regex.IsMatch(s, @"[{}<>=\\|;_#/@]|::|!!|%[^dsi%]|[a-z][A-Z]|\bLL|\s:|:%") &&
                !Regex.IsMatch(s, @"\b(error|warning|failed|invalid|test|node|cells|sku|layer|debug|not found)\b", RegexOptions.IgnoreCase);
        }

        /// <summary>Texts of the program for files whose English texts are their own keys.</summary>
        static List<string> ProgramTextsFor(string projectDir, IEnumerable<string> enFiles)
        {
            var known = new HashSet<string>();
            foreach (string f in enFiles)
            {
                object root = Ser().DeserializeObject(ReadOriginal(projectDir, JsonBackupDir, f));
                List<string> hidden = HiddenKeys(projectDir, f, root);
                if (hidden.Count == 0)
                    continue;
                known.UnionWith(hidden);
                known.UnionWith(((IDictionary<string, object>)root).Keys);
            }
            return ProgramTexts(projectDir, known);
        }
        #endregion

        #region Help pages, lists and notes
        /// <summary>Every file that exists once per language (all languages).</summary>
        static List<IGrouping<string, KeyValuePair<string, string>>> LanguageGroups(string projectDir)
        {
            string assets = Path.Combine(projectDir, "assets");
            var files = new List<KeyValuePair<string, string>>(); // pattern -> file
            if (Directory.Exists(assets))
                foreach (string f in Directory.EnumerateFiles(assets, "*.*", SearchOption.AllDirectories))
                    if (Regex.IsMatch(f, @"\.(html?|xml|txt)$", RegexOptions.IgnoreCase))
                    {
                        string code;
                        files.Add(new KeyValuePair<string, string>(LanguagePattern(Rel(projectDir, f), out code), f));
                    }
            return files.GroupBy(x => x.Key, x => x).Where(g => g.Count() > 1 && g.Select(x => CodeOf(projectDir, x.Value)).Any(c => c != "" && c != "en")).ToList();
        }

        static string CodeOf(string projectDir, string file)
        {
            string code;
            LanguagePattern(Rel(projectDir, file), out code);
            return code;
        }

        static HashSet<string> LanguageFiles(string projectDir)
        {
            return new HashSet<string>(LanguageGroups(projectDir).SelectMany(g => g).Select(x => x.Value));
        }

        /// <summary>The English one of each group: "-EN", or the one without a language.</summary>
        public static List<string> FindHelpFiles(string projectDir)
        {
            return LanguageGroups(projectDir)
                .Select(g => g.Select(x => x.Value).FirstOrDefault(f => CodeOf(projectDir, f) == "en") ?? g.Select(x => x.Value).FirstOrDefault(f => CodeOf(projectDir, f) == ""))
                .Where(f => f != null).OrderBy(f => f, StringComparer.Ordinal).ToList();
        }

        static List<ExtText> LoadHelp(string projectDir)
        {
            var list = new List<ExtText>();
            foreach (string file in FindHelpFiles(projectDir))
            {
                string rel = Rel(projectDir, file);
                ScanHelp(file, ReadOriginal(projectDir, JsonBackupDir, file), (n, text) =>
                {
                    list.Add(new ExtText { Key = rel + "|#" + n, Original = text, Where = rel });
                    return null;
                });
            }
            return list;
        }

        static int SaveHelp(string projectDir, Dictionary<string, string> translations, bool replace, string lang, bool rtl)
        {
            int files = 0;
            foreach (string file in FindHelpFiles(projectDir))
            {
                string rel = Rel(projectDir, file), original = ReadOriginal(projectDir, JsonBackupDir, file);
                int count = 0;
                string updated = ScanHelp(file, original, (n, text) =>
                {
                    string tr;
                    if (!translations.TryGetValue(rel + "|#" + n, out tr) || tr == "")
                        return null;
                    count++;
                    return tr;
                });
                if (count > 0 && rtl && Regex.IsMatch(file, @"\.html?$", RegexOptions.IgnoreCase))
                    updated = RightToLeft(updated);
                if (replace)
                {
                    if (updated == File.ReadAllText(file, Encoding.UTF8))
                        continue;
                    WriteWithBackup(projectDir, JsonBackupDir, file, updated);
                    files++;
                    continue;
                }
                string backup = Path.Combine(projectDir, JsonBackupDir, file.Substring(projectDir.Length + 1));
                if (File.Exists(backup))
                    File.Copy(backup, file, true); // the English file stays original
                string name = Path.GetFileNameWithoutExtension(file);
                Match m = LangSuffix.Match(name);
                if (count == 0 || !m.Success || m.Groups[1].Value.ToLowerInvariant() != "en")
                    continue;
                string code = lang.Split('-')[0];
                if (code.ToLowerInvariant() == "en")
                    continue; // never over the source
                code = m.Groups[1].Value == "EN" ? code.ToUpperInvariant() : code;
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(file), name.Substring(0, m.Groups[1].Index) + code + Path.GetExtension(file)), updated, Utf8NoBom);
                files++;
            }
            return files;
        }

        static string RightToLeft(string html)
        {
            html = Regex.Replace(html, @"\bdir=([""'])ltr\1", "dir=\"rtl\"", RegexOptions.IgnoreCase);
            html = Regex.Replace(html, @"(<style\b[^>]*>)(.*?)(</style>)", m => m.Groups[1].Value + Mirror(m.Groups[2].Value) + m.Groups[3].Value, RegexOptions.Singleline | RegexOptions.IgnoreCase);
            html = Regex.Replace(html, @"(\sstyle="")([^""]*)("")", m => m.Groups[1].Value + Mirror(m.Groups[2].Value) + m.Groups[3].Value, RegexOptions.IgnoreCase);
            return Regex.Replace(html, @"<html\b[^>]*>", m => Regex.Replace(m.Value, @"\sdir=(""[^""]*""|'[^']*')", "", RegexOptions.IgnoreCase).Insert(5, " dir=\"rtl\""), RegexOptions.IgnoreCase);
        }

        static string Mirror(string css)
        {
            css = Regex.Replace(css, @"\b((?:padding|margin|border)-)(left|right)\b", m => m.Groups[1].Value + (m.Groups[2].Value == "left" ? "right" : "left"));
            return Regex.Replace(css, @"\b((?:text-align|float)\s*:\s*)(left|right)\b", m => m.Groups[1].Value + (m.Groups[2].Value == "left" ? "right" : "left"));
        }

        // Calls edit(number, text) for each text; what it returns (null = keep) goes into the returned file.
        static string ScanHelp(string file, string content, Func<int, string, string> edit)
        {
            if (content.IndexOf('\0') >= 0)
                return content;
            string ext = Path.GetExtension(file).ToLowerInvariant();
            return ext == ".txt" ? ScanNotes(content, edit) : ext == ".xml" ? ScanList(content, edit) : ScanPage(content, edit);
        }

        static string ScanNotes(string content, Func<int, string, string> edit)
        {
            int n = 0;
            return Regex.Replace(content, @"^([ \t]*(?:[•*\-–·][ \t]+)?)([^\r\n]*?\p{L}[^\r\n]*?)([ \t]*)(?=\r?$)", m =>
                m.Groups[1].Value + (edit(n++, m.Groups[2].Value) ?? m.Groups[2].Value) + m.Groups[3].Value, RegexOptions.Multiline);
        }

        static readonly Regex ListText = new Regex(@"(?<open><[A-Za-z][\w.\-]*(?:\s+[\w:.\-]+=""[^""]*"")*\s+(?:name|title|label|text|caption|description)="")(?<text>[^""]+)(?<close>""(?:\s+[\w:.\-]+=""[^""]*"")*\s*>)|(?<open>>)(?<text>[^<>]+)(?<close></)");

        // Titles and texts of an XML list. Entries without anything inside (<word name="cat"/>) are the
        // app's data, such as the words to practise, and stay.
        static string ScanList(string content, Func<int, string, string> edit)
        {
            int n = 0;
            return ListText.Replace(content, m =>
            {
                string raw = m.Groups["text"].Value, text = System.Net.WebUtility.HtmlDecode(raw).Trim();
                if (!Regex.IsMatch(text, @"\p{L}") || Regex.IsMatch(text, @"^[a-z0-9_./\-]+$"))
                    return m.Value; // no words, or a file or id
                string tr = edit(n++, text);
                return tr == null ? m.Value : m.Groups["open"].Value + EscapeXml(tr) + m.Groups["close"].Value;
            });
        }

        static string EscapeXml(string s)
        {
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        static readonly Regex HtmlTag = new Regex(@"<!--.*?-->|<(script|style)\b.*?</\1>|</?([A-Za-z][\w\-]*)[^>]*>|<![^>]*>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        static readonly HashSet<string> InlineTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "b", "i", "u", "em", "strong", "span", "a", "font", "small", "big", "sup", "sub", "img" };

        // One text per paragraph, list item or heading; bold words and links stay inside it, so it can be translated as a whole.
        static string ScanPage(string content, Func<int, string, string> edit)
        {
            var sb = new StringBuilder();
            int from = 0, n = 0;
            Action<int> flush = to =>
            {
                string raw = content.Substring(from, to - from);
                Match m = Regex.Match(raw, @"^(\s*)(.*?)(\s*)$", RegexOptions.Singleline);
                string text = Regex.Replace(Decode(m.Groups[2].Value), @"\s+", " ").Trim(), tr = null;
                if (Regex.IsMatch(Regex.Replace(text, "<[^>]*>|&\\w+;", ""), @"\p{L}"))
                    tr = edit(n++, text);
                sb.Append(tr == null ? raw : m.Groups[1].Value + Regex.Replace(tr, @"&(?!#?\w+;)", "&amp;") + m.Groups[3].Value);
            };
            foreach (Match tag in HtmlTag.Matches(content))
            {
                if (InlineTags.Contains(tag.Groups[2].Value))
                    continue;
                flush(tag.Index);
                sb.Append(tag.Value);
                from = tag.Index + tag.Length;
            }
            flush(content.Length);
            return sb.ToString();
        }

        // Readable letters for the translator; &lt; &gt; &amp; keep their meaning as they are.
        static string Decode(string html)
        {
            return Regex.Replace(html, @"&#?\w+;", m =>
            {
                string c = System.Net.WebUtility.HtmlDecode(m.Value);
                return c == "<" || c == ">" || c == "&" ? m.Value : c;
            });
        }
        #endregion
    }
}
