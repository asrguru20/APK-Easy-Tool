using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace APKEasyTool
{
    public static partial class AppLinks
    {
        /// <summary>
        /// Finds the words and the picture of the button that opens a link. In the code the link stands in what happens after
        /// a press; the button is known there by its number (0x7f...), which leads to its place in a layout or menu.
        /// </summary>
        class LabelFinder
        {
            class Resource
            {
                public string Type, Name, Number;
                public string File; // of the code that looks it up
            }

            const string Ns = "http://schemas.android.com/apk/res/android", AppNs = "http://schemas.android.com/apk/res-auto";
            readonly string projectDir;
            readonly string lang;
            readonly Dictionary<string, Resource> byNumber = new Dictionary<string, Resource>();
            readonly Dictionary<string, List<XmlElement>> views = new Dictionary<string, List<XmlElement>>();
            readonly Dictionary<string, string> idByPlainName = new Dictionary<string, string>(); // "btnmoreapps" -> "btn_more_apps"
            readonly Dictionary<string, string> strings = new Dictionary<string, string>();
            readonly HashSet<string> settings = new HashSet<string>(); // keys of lines in settings pages
            readonly Dictionary<string, List<string>> users = new Dictionary<string, List<string>>(); // class -> files that name it
            readonly List<KeyValuePair<string, XmlDocument>> xmls = new List<KeyValuePair<string, XmlDocument>>();

            public LabelFinder(string projectDir, string lang)
            {
                this.projectDir = projectDir;
                this.lang = lang;
                string res = Path.Combine(projectDir, "res"), numbers = Path.Combine(res, "values", "public.xml");
                if (File.Exists(numbers))
                    foreach (Match m in Regex.Matches(File.ReadAllText(numbers, Encoding.UTF8), @"<public type=""(\w+)"" name=""([^""]+)"" id=""(0x[0-9a-fA-F]+)"""))
                        byNumber[m.Groups[3].Value.ToLowerInvariant()] = new Resource { Type = m.Groups[1].Value, Name = m.Groups[2].Value, Number = m.Groups[3].Value };
                foreach (string dir in new[] { "layout", "menu", "xml" }.Select(d => Path.Combine(res, d)).Where(Directory.Exists))
                    foreach (string f in Directory.GetFiles(dir, "*.xml"))
                    {
                        var doc = new XmlDocument();
                        try { doc.Load(f); }
                        catch (XmlException) { continue; }
                        xmls.Add(new KeyValuePair<string, XmlDocument>(Rel(projectDir, f), doc));
                        foreach (XmlElement el in doc.GetElementsByTagName("*"))
                        {
                            string id = NameOf(el.GetAttribute("id", Ns));
                            if (id == null)
                            {
                                id = el.GetAttribute("key", Ns);
                                if (id == "")
                                    id = el.GetAttribute("key", AppNs);
                                if (id == "")
                                    continue;
                                settings.Add(id);
                            }
                            List<XmlElement> l;
                            if (!views.TryGetValue(id, out l))
                                views[id] = l = new List<XmlElement>();
                            l.Add(el);
                            idByPlainName[id.Replace("_", "").ToLowerInvariant()] = id;
                        }
                    }
                ReadStrings("values");
                if (!String.IsNullOrEmpty(lang))
                    ReadStrings("values-" + lang);
            }

            public void Uses(string file, IEnumerable<string> classes)
            {
                lock (users)
                    foreach (string c in classes)
                    {
                        List<string> l;
                        if (!users.TryGetValue(c, out l))
                            users[c] = l = new List<string>();
                        l.Add(file);
                    }
            }

            void ReadStrings(string folder)
            {
                string file = Path.Combine(projectDir, "res", folder, "strings.xml");
                if (!File.Exists(file))
                    return;
                foreach (Match m in Regex.Matches(File.ReadAllText(file, Encoding.UTF8), @"<string name=""([^""]+)""[^>]*?(?<!/)>(.*?)</string>", RegexOptions.Singleline))
                    if (m.Groups[2].Value.Trim() != "")
                        strings[m.Groups[1].Value] = m.Groups[2].Value;
            }

            // "@id/more" or "@+id/more" -> "more"
            static string NameOf(string reference)
            {
                int slash = reference.IndexOf('/');
                return reference.StartsWith("@") && slash > 0 ? reference.Substring(slash + 1) : null;
            }

            static string Words(string xml)
            {
                string s = Regex.Replace(System.Net.WebUtility.HtmlDecode(System.Net.WebUtility.HtmlDecode(xml)), "<[^>]*>", "");
                return Regex.Replace(Regex.Replace(s, @"\\([""'@?])", "$1").Replace("\\n", " "), @"\s+", " ").Trim().Trim('"');
            }

            #region From the code
            static readonly Regex Method = new Regex(@"^\.method (?<head>[^\n]*?)(?<name>[^\s(]+)\([^\n]*\n(?<body>.*?)^\.end method", RegexOptions.Multiline | RegexOptions.Singleline);
            static readonly Regex Number = new Regex(@"^\s*const(?:/high16)? ([vp]\d+), (0x7f[0-9a-fA-F]{1,6})\b");

            // "https://my.com/?app=" + getPackageName()
            public static bool IsContinued(string text, int at)
            {
                var next = text.Substring(at, Math.Min(1500, text.Length - at)).Split('\n').Skip(1).Select(l => l.Trim()).Where(l => l != "" && l[0] != '.').Take(20).ToList();
                int first = next.FindIndex(l => l.StartsWith("invoke-"));
                if (first < 0 || !Regex.IsMatch(next[first], @"StringBuilder;->(append|<init>)\(Ljava/lang/String;\)"))
                    return false;
                return next.Skip(first + 1).TakeWhile(l => !l.Contains("StringBuilder;->toString(") && l[0] != ':').Any(l => l.Contains("StringBuilder;->append("));
            }

            public void FromCode(AppLink link, string file, string text, int at)
            {
                if (WordsBeside(link, file, text, at))
                    return;
                Resource r = Pressed(file, text, at, 0);
                if (r != null)
                    Describe(link, r, text);
            }

            static Resource In(string file, Resource r)
            {
                return new Resource { Type = r.Type, Name = r.Name, Number = r.Number, File = file };
            }

            // new Item("Other apps", "https://..."): the words are given together with the link
            bool WordsBeside(AppLink link, string file, string text, int at)
            {
                int start = text.LastIndexOf('\n', at) + 1;
                Match own = Regex.Match(text.Substring(start, at - start), @"const-string(?:/jumbo)? ([vp]\d+),");
                if (!own.Success)
                    return false;
                string[] after = text.Substring(at, Math.Min(900, text.Length - at)).Split('\n').Skip(1).Select(l => l.Trim()).Where(l => l != "" && !l.StartsWith(".")).Take(6).ToArray();
                string call = after.TakeWhile(l => !l.StartsWith(":")).FirstOrDefault(l => l.StartsWith("invoke-"));
                if (call == null || !call.Contains("Ljava/lang/String;") || !Regex.IsMatch(call, @"-><init>\(|->add\w*\(|->put\w*\(") || !Regex.IsMatch(call, @"\{[^}]*\b" + own.Groups[1].Value + @"\b"))
                    return false;
                List<Token> texts = Tokens(text, file, "text");
                foreach (int i in Enumerable.Range(0, texts.Count).Where(i => Math.Abs(texts[i].Index - at) < 500).OrderBy(i => Math.Abs(texts[i].Index - at)))
                {
                    string v = texts[i].Value, before = text.Substring(text.LastIndexOf('\n', texts[i].Index) + 1).Split('"')[0];
                    Match reg = Regex.Match(before, @"const-string(?:/jumbo)? ([vp]\d+),");
                    int from = Math.Min(at, texts[i].Index), to = Math.Max(at, texts[i].Index);
                    if (!reg.Success || !Regex.IsMatch(call, @"\{[^}]*\b" + reg.Groups[1].Value + @"\b") || text.IndexOf("invoke-", from, to - from, StringComparison.Ordinal) >= 0)
                        continue;
                    if (v.Contains("://") || v.Contains("@") || !Regex.IsMatch(v, @"[^\x00-\x7F]|^\p{Lu}.*\p{Ll}") || !Regex.IsMatch(v, @"\p{L}"))
                        continue;
                    link.Label = v;
                    link.LabelPlaces.Add(new LinkPlace { File = Rel(projectDir, file), Kind = "text", Number = i });
                    return true;
                }
                return false;
            }

            // The button (or its words or picture) that leads to this place in the code.
            Resource Pressed(string file, string text, int at, int depth)
            {
                Match method = Method.Matches(text).Cast<Match>().FirstOrDefault(m => at >= m.Index && at < m.Index + m.Length);
                if (method == null || depth > 3)
                    return null;
                string body = method.Groups["body"].Value;
                Resource r = Case(body, at - method.Groups["body"].Index);
                if (r != null)
                    return In(file, r);
                string name = method.Groups["name"].Value, cls = Regex.Match(text, @"^\.class [^\n]*?(L[^;\s]+;)", RegexOptions.Multiline).Groups[1].Value;
                if (cls == "")
                    return null;
                if (!name.StartsWith("<") && name != "onClick" && name != "invoke" && name != "run")
                {
                    // a helper such as openWebsite(): who calls it?
                    foreach (string f in Nearby(file, cls))
                    {
                        string other = f == file ? text : File.ReadAllText(f, Encoding.UTF8);
                        int call = other.IndexOf(cls + "->" + name + "(", StringComparison.Ordinal);
                        if (call < 0 || f == file && call >= method.Index && call < method.Index + method.Length)
                            continue;
                        r = Pressed(f, other, call, depth + 1);
                        if (r != null)
                            return r;
                    }
                    return null;
                }
                // a class of its own for one button: where is it made?
                foreach (string f in Nearby(file, cls).Where(f => f != file))
                {
                    string other = File.ReadAllText(f, Encoding.UTF8);
                    int made = other.IndexOf(cls + "-><init>(", StringComparison.Ordinal);
                    if (made < 0)
                        made = other.IndexOf("new-instance ", StringComparison.Ordinal) < 0 ? -1 : Regex.Match(other, @"new-instance [vp]\d+, " + Regex.Escape(cls)).Index;
                    if (made <= 0)
                        continue;
                    r = ViewBefore(other, made);
                    if (r != null)
                        return In(f, r);
                }
                return null;
            }

            // Files that name this class: its own first, then those of its folder.
            IEnumerable<string> Nearby(string file, string cls)
            {
                string dir = Path.GetDirectoryName(file), outer = Path.GetFileNameWithoutExtension(file).Split('$')[0];
                List<string> l;
                if (!users.TryGetValue(cls, out l))
                    return new[] { file };
                return l.OrderBy(f => f == file ? 0 : Path.GetDirectoryName(f) != dir ? 3 : Path.GetFileNameWithoutExtension(f).Split('$')[0] == outer ? 1 : 2).ThenBy(f => f, StringComparer.Ordinal).Take(60);
            }

            static readonly Regex Key = new Regex(@"^\s*const-string(?:/jumbo)? [vp]\d+, ""([^""]+)""");

            // a line of a settings page, known in the code by its key
            Resource Setting(string line)
            {
                Match k = Key.Match(line);
                return k.Success && settings.Contains(k.Groups[1].Value) ? new Resource { Type = "id", Name = k.Groups[1].Value } : null;
            }

            Resource Get(string number)
            {
                Resource r;
                return byNumber.TryGetValue(number.ToLowerInvariant(), out r) && (r.Type == "id" || r.Type == "string" || r.Type == "drawable" || r.Type == "mipmap") ? r : null;
            }

            // Which "case" of the method the link stands in: a switch, or "if the pressed button is ...".
            Resource Case(string body, int at)
            {
                var target = new Dictionary<string, Resource>(); // label in the code -> button
                foreach (Match m in Regex.Matches(body, @"(0x7f[0-9a-fA-F]{6}) -> (:sswitch_\w+)"))
                {
                    Resource r = Get(m.Groups[1].Value);
                    if (r != null)
                        target[m.Groups[2].Value] = r;
                }
                foreach (Match t in Regex.Matches(body, @"\.packed-switch (0x7f[0-9a-fA-F]{6})(?<to>[^.]*)\.end packed-switch"))
                {
                    int number = Int32.Parse(t.Groups[1].Value.Substring(2), NumberStyles.HexNumber);
                    foreach (Match l in Regex.Matches(t.Groups["to"].Value, @":pswitch_\w+"))
                    {
                        Resource r = Get("0x" + (number++).ToString("x"));
                        if (r != null)
                            target[l.Value] = r;
                    }
                }
                string[] lines = body.Split('\n');
                int here = body.Substring(0, Math.Min(at, body.Length)).Count(c => c == '\n');
                Func<int, Resource> compared = i =>
                {
                    for (int k = i - 1; k >= Math.Max(0, i - 6); k--)
                    {
                        Match c = Number.Match(lines[k]);
                        if (c.Success && Regex.IsMatch(lines[i], @"\b" + c.Groups[1].Value + @"\b"))
                            return Get(c.Groups[2].Value);
                    }
                    return null;
                };
                for (int i = 0; i < lines.Length; i++)
                {
                    Match e = Regex.Match(lines[i], @"^\s*if-eq [vp]\d+, [vp]\d+, (:cond_\w+)");
                    Resource r = e.Success ? compared(i) : null;
                    if (r != null)
                        target[e.Groups[1].Value] = r;
                }
                for (int i = Math.Min(here, lines.Length - 1); i >= 0; i--)
                {
                    string line = lines[i].Trim();
                    Resource r;
                    if (target.TryGetValue(line, out r))
                        return r;
                    if (line.StartsWith("if-ne ") && (r = compared(i)) != null)
                        return r;
                    if ((r = Setting(line)) != null)
                        return r;
                }
                return null;
            }

            static readonly Regex SetListener = new Regex(@"^\s*invoke-\w+(?:/range)? \{([vp]\d+), [vp]\d+\}, .*->setOn(?:Click|LongClick|Touch|PreferenceClick)Listener\(");
            static readonly Regex SetButton = new Regex(@"^\s*invoke-\w+(?:/range)? \{[vp]\d+, ([vp]\d+), [vp]\d+\}, .*->set(?:Positive|Negative|Neutral)Button\(I");

            // The button that gets the listener made at this place.
            Resource ViewBefore(string text, int at)
            {
                Match method = Method.Matches(text).Cast<Match>().FirstOrDefault(m => at >= m.Index && at < m.Index + m.Length);
                if (method == null)
                    return null;
                string[] lines = text.Substring(method.Index, method.Length).Split('\n');
                int here = text.Substring(method.Index, at - method.Index).Count(c => c == '\n');
                for (int i = here; i < Math.Min(lines.Length, here + 30); i++)
                {
                    if (i > here + 1 && lines[i].Contains("new-instance "))
                        break;
                    Match set = SetListener.Match(lines[i]);
                    if (set.Success) // when it can't be followed, no words are better than those of another button
                        return ViewIn(text, lines, i, set.Groups[1].Value, 0);
                    set = SetButton.Match(lines[i]);
                    if (set.Success)
                        return ConstBefore(lines, i, set.Groups[1].Value);
                }
                for (int i = here - 1; i >= Math.Max(0, here - 40); i--)
                {
                    if (lines[i].Contains("Listener;)V"))
                        break; // from here on it is about another button
                    Match n = Number.Match(lines[i]);
                    Resource r = n.Success ? Get(n.Groups[2].Value) : null;
                    if (r != null && r.Type == "id")
                        return r;
                    if ((r = Setting(lines[i])) != null || (r = InBinding(lines[i])) != null)
                        return r;
                }
                return null;
            }

            Resource InBinding(string line)
            {
                string id;
                Match b = Regex.Match(line, @"Binding;->(\w+):L");
                return b.Success && idByPlainName.TryGetValue(b.Groups[1].Value.Replace("_", "").ToLowerInvariant(), out id) ? new Resource { Type = "id", Name = id } : null;
            }

            Resource ConstBefore(string[] lines, int at, string register)
            {
                for (int i = at - 1; i >= 0; i--)
                {
                    Match n = Number.Match(lines[i]);
                    if (n.Success && n.Groups[1].Value == register)
                        return Get(n.Groups[2].Value);
                }
                return null;
            }

            // Which view a register holds: found by its number, by its key, or kept in a field before.
            Resource ViewIn(string text, string[] lines, int at, string register, int depth)
            {
                for (int i = at - 1; i >= 0 && depth < 4; i--)
                {
                    string line = lines[i].Trim();
                    if (Regex.IsMatch(line, @"^move-object(/\w+)? " + register + ","))
                        return ViewIn(text, lines, i, line.Substring(line.LastIndexOf(' ') + 1), depth + 1);
                    if (line == "move-result-object " + register)
                    {
                        string call = lines.Take(i).Reverse().Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("invoke-")) ?? "";
                        foreach (string r in Regex.Matches(call.Split('}')[0], @"[vp]\d+").Cast<Match>().Select(m => m.Value).Reverse())
                        {
                            for (int k = i - 1; k >= Math.Max(0, i - 25); k--)
                                if (Regex.IsMatch(lines[k], @"^\s*const\S* " + r + ","))
                                {
                                    Match n = Number.Match(lines[k]);
                                    Resource found = n.Success ? Get(n.Groups[2].Value) : Setting(lines[k]);
                                    if (found != null)
                                        return found;
                                    break;
                                }
                        }
                        return null;
                    }
                    Match field = Regex.Match(line, @"^iget-object " + register + @", [vp]\d+, (L[^;]+;->[^:]+:)");
                    if (!field.Success)
                        continue;
                    Resource b = InBinding(line);
                    if (b != null)
                        return b;
                    Match put = Regex.Match(text, @"^\s*iput-object ([vp]\d+), [vp]\d+, " + Regex.Escape(field.Groups[1].Value), RegexOptions.Multiline);
                    Match method = put.Success ? Method.Matches(text).Cast<Match>().FirstOrDefault(m => put.Index >= m.Index && put.Index < m.Index + m.Length) : null;
                    if (method == null)
                        return null;
                    int from = put.Groups[1].Index;
                    return ViewIn(text, text.Substring(method.Index, method.Length).Split('\n'), text.Substring(method.Index, from - method.Index).Count(c => c == '\n'), put.Groups[1].Value, depth + 1);
                }
                return null;
            }

            // Pages used by a class and the ones inside it.
            readonly Dictionary<string, HashSet<string>> pages = new Dictionary<string, HashSet<string>>();
            HashSet<string> PagesOf(string file)
            {
                string dir = Path.GetDirectoryName(file), outer = Path.GetFileNameWithoutExtension(file).Split('$')[0];
                lock (pages)
                {
                    HashSet<string> set;
                    if (pages.TryGetValue(dir + "\\" + outer, out set))
                        return set;
                    pages[dir + "\\" + outer] = set = new HashSet<string>();
                    foreach (string f in Directory.GetFiles(dir, outer + "*.smali").Where(f => Path.GetFileNameWithoutExtension(f).Split('$')[0] == outer))
                    {
                        string text = File.ReadAllText(f, Encoding.UTF8);
                        Resource r;
                        foreach (Match m in Regex.Matches(text, @"0x7f[0-9a-fA-F]{6}"))
                            if (byNumber.TryGetValue(m.Value.ToLowerInvariant(), out r) && (r.Type == "layout" || r.Type == "menu" || r.Type == "xml"))
                                set.Add(r.Type + "/" + r.Name);
                        foreach (Match m in Regex.Matches(text, @"/databinding/(\w+)Binding;"))
                            set.Add("layout/" + Regex.Replace(m.Groups[1].Value, "(?<!^)([A-Z])", "_$1").ToLowerInvariant());
                    }
                    return set;
                }
            }
            #endregion

            #region Words and picture
            void Describe(AppLink link, Resource r, string code)
            {
                if (r.Type == "string")
                    SetLabel(link, r.Name);
                else if (r.Type == "drawable" || r.Type == "mipmap")
                {
                    SetPicture(link, "@drawable/" + r.Name);
                    // new ListItem(R.string.more, R.drawable.more): the words stand just before the picture
                    Match p = Regex.Match(code, @"const [vp]\d+, " + r.Number + @"\b");
                    if (p.Success)
                        foreach (string line in code.Substring(0, p.Index).Split('\n').Reverse().Take(14))
                        {
                            Match n = Number.Match(line);
                            Resource s = n.Success ? Get(n.Groups[2].Value) : null;
                            if (s != null && s.Type == "string")
                            {
                                SetLabel(link, s.Name);
                                break;
                            }
                        }
                }
                else
                {
                    List<XmlElement> places;
                    if (!views.TryGetValue(r.Name, out places))
                        return;
                    // the same name may stand in several pages: only those this code uses
                    Func<XmlElement, string> page = el =>
                    {
                        string[] p = xmls.First(x => x.Value == el.OwnerDocument).Key.Split('/', '.');
                        return p[1] + "/" + p[2];
                    };
                    if (places.Select(page).Distinct().Count() > 1)
                    {
                        HashSet<string> used = PagesOf(r.File);
                        List<XmlElement> here = places.Where(el => used.Contains(page(el))).ToList();
                        if (here.Count == 0)
                        {
                            var labels = places.Select(el => { var l = new AppLink(); FromView(l, el); return l.Label; }).Distinct().ToList();
                            if (labels.Count > 1)
                                return;
                        }
                        else
                            places = here;
                    }
                    foreach (XmlElement el in places)
                    {
                        FromView(link, el);
                        if (link.Label != "")
                            break;
                    }
                }
            }

            void FromView(AppLink link, XmlElement view)
            {
                var all = new[] { view }.Concat(view.GetElementsByTagName("*").Cast<XmlElement>()).ToList();
                foreach (string attr in new[] { "text", "title", "contentDescription" })
                    foreach (XmlElement el in all)
                    {
                        string t = el.GetAttribute(attr, Ns);
                        if (t == "")
                            t = el.GetAttribute(attr, AppNs);
                        if (t != "" && link.Label == "")
                            SetText(link, t, el, attr);
                    }
                foreach (string attr in new[] { "src", "srcCompat", "icon", "drawableStart", "drawableLeft", "drawableTop", "background" })
                    foreach (XmlElement el in all)
                    {
                        string p = el.GetAttribute(attr, Ns);
                        if (p == "")
                            p = el.GetAttribute(attr, AppNs);
                        SetPicture(link, p);
                    }
            }

            void SetText(AppLink link, string t, XmlElement el, string attr)
            {
                if (t.StartsWith("@string/"))
                    SetLabel(link, t.Substring(8));
                else if (!t.StartsWith("@") && !t.StartsWith("?") && Regex.IsMatch(t, @"\p{L}"))
                {
                    link.Label = t;
                    // written in the layout itself: the same text, found again in the file
                    KeyValuePair<string, XmlDocument> x = xmls.FirstOrDefault(d => d.Value == el.OwnerDocument);
                    string file = Path.Combine(projectDir, x.Key);
                    List<Token> texts = Tokens(Read(file), file, "text");
                    var at = Enumerable.Range(0, texts.Count).Where(i => texts[i].Value == t).ToList();
                    if (at.Count == 1)
                        link.LabelPlaces.Add(new LinkPlace { File = x.Key, Kind = "text", Number = at[0] });
                }
            }

            void SetLabel(AppLink link, string name)
            {
                string s;
                if (!strings.TryGetValue(name, out s) || Words(s) == "" || Regex.IsMatch(name, "dummy|placeholder", RegexOptions.IgnoreCase))
                    return;
                link.Label = Words(s);
                link.LabelString = Regex.IsMatch(s, @"<|&lt;|%\d*\$?[sd]") ? null : name;
            }

            void SetPicture(AppLink link, string reference)
            {
                if (link.Picture != null || !Regex.IsMatch(reference, @"^@(drawable|mipmap)/"))
                    return;
                string name = NameOf(reference), res = Path.Combine(projectDir, "res");
                if (Directory.GetDirectories(res, "drawable*").Any(d => File.Exists(Path.Combine(d, name + ".png")) || File.Exists(Path.Combine(d, name + ".jpg"))))
                {
                    link.Picture = name;
                    link.PictureInRes = true;
                }
            }
            #endregion

            // Links in strings, menus and settings pages.
            public void FromResources(List<AppLink> all)
            {
                string res = Path.Combine(projectDir, "res");
                if (!Directory.Exists(res))
                    return;
                var seen = new Dictionary<string, AppLink>();
                // the language shown comes first, so its words become the label
                foreach (string f in Directory.GetDirectories(res, "values*").Select(d => Path.Combine(d, "strings.xml")).Where(File.Exists).OrderBy(f => Path.GetFileName(Path.GetDirectoryName(f)) == "values-" + lang ? 0 : 1).ThenBy(f => f, StringComparer.Ordinal))
                {
                    string folder = Path.GetFileName(Path.GetDirectoryName(f));
                    bool shown = folder == "values" || folder == "values-" + lang;
                    string text = File.ReadAllText(f, Encoding.UTF8), rel = Rel(projectDir, f);
                    List<Token> tokens = Tokens(text, f, "link");
                    for (int i = 0; i < tokens.Count; i++)
                    {
                        if (Noise.IsMatch(tokens[i].Value))
                            continue;
                        int open = text.LastIndexOf("<string name=\"", tokens[i].Index, StringComparison.Ordinal), end = text.IndexOf("</string>", tokens[i].Index, StringComparison.Ordinal);
                        if (open < 0 || end < 0)
                            continue;
                        string name = Regex.Match(text.Substring(open), @"^<string name=""([^""]+)""").Groups[1].Value;
                        string value = text.Substring(open, end - open);
                        value = value.Substring(value.IndexOf('>') + 1);
                        AppLink l = NewLink(tokens[i].Value, rel, i), same;
                        // the same text in another language belongs to the same entry
                        if (seen.TryGetValue(name + "|" + l.Value, out same))
                        {
                            same.Places.AddRange(l.Places);
                            continue;
                        }
                        seen[name + "|" + l.Value] = l;
                        l.Main = shown && !LibraryString.IsMatch(name) && !IsServer(l);
                        l.LabelString = null;
                        l.Label = LabelInText(value, tokens[i].Value) ?? "(" + name + ")";
                        all.Add(l);
                    }
                }
                foreach (var x in xmls)
                {
                    string file = Path.Combine(projectDir, x.Key), text = null;
                    List<Token> tokens = null;
                    foreach (XmlElement el in x.Value.GetElementsByTagName("*"))
                    {
                        string to = el.GetAttribute("data", Ns);
                        if (to.IndexOf(':') < 0 || Noise.IsMatch(to))
                            continue;
                        text = text ?? Read(file);
                        tokens = tokens ?? Tokens(text, file, "link");
                        string address = to.StartsWith("mailto:") ? to.Substring(7) : to;
                        int at = tokens.FindIndex(t => t.Value == address);
                        if (at < 0)
                            continue;
                        AppLink l = NewLink(address, x.Key, at);
                        l.Main = true;
                        if (el.ParentNode is XmlElement)
                            FromView(l, (XmlElement)el.ParentNode);
                        all.Add(l);
                    }
                }
            }

            // <a href="link">words</a>, else the text around the link
            static string LabelInText(string value, string link)
            {
                string s = System.Net.WebUtility.HtmlDecode(System.Net.WebUtility.HtmlDecode(value)).Replace("\\\"", "\"").Replace("\\'", "'");
                Match a = Anchor.Matches(s).Cast<Match>().FirstOrDefault(m => m.Groups["to"].Value.Contains(link));
                string t = a == null ? Words(value).Replace(link, "…") : Words(a.Groups["in"].Value);
                if (!Regex.IsMatch(t.Replace("mailto:", ""), @"\p{L}"))
                    return null;
                return t.Length > 90 ? t.Substring(0, 87) + "..." : t;
            }
        }
    }
}
