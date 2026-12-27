using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace APKEasyTool
{
    /// <summary>One link of the app: where it goes, and the words and picture the user presses for it.</summary>
    public class AppLink
    {
        public string Value;                               // address, e-mail or app id, as it is now
        public string Type;                                // as shown
        public string Label = "";                          // words shown in the app, "" when not known
        public string LabelString;                         // name of the string that holds the label
        public List<LinkPlace> LabelPlaces = new List<LinkPlace>(); // or its places in the app's files
        public string Picture;                             // name of its picture, null when not known
        public bool PictureInRes;                          // a drawable, else a picture in assets
        public List<LinkPlace> Places = new List<LinkPlace>();
        public bool Main;                                  // the user of the app meets it; false: used by the app or a library
        public int MaxLength;                              // 0 = any; inside a compiled program the space is fixed
        public bool Changed;
        public bool Continued;                             // the app puts something behind it, such as its package name
        public bool LabelEditable { get { return LabelString != null || LabelPlaces.Count > 0; } }
    }

    /// <summary>The n-th link (or text) of a file.</summary>
    public class LinkPlace
    {
        public string File;  // relative path
        public string Kind;  // "link" or "text"
        public int Number;
    }

    /// <summary>
    /// Lists the links and e-mail addresses in an app and changes them. Each file is seen as a row of links (and, in data
    /// files and pages, of texts); a change is written down in aet_links.txt with the original, so it can be taken back,
    /// and put in again after the translation has rebuilt a file from its original.
    /// </summary>
    public static partial class AppLinks
    {
        public const string RecordFile = "aet_links.txt";
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        static readonly Encoding Bytes = Encoding.GetEncoding(28591); // one letter per byte

        #region Finding links and texts in a file
        class Token
        {
            public int Index, Length;
            public string Value;
        }

        const string Stop = @"\s""'<>\\`{}|^\u0000-\u0020\u007F-\uFFFF";
        // JSON may write https:\/\/ ; &quot; and &lt; end a link in a page
        static readonly Regex Link = new Regex(
            @"(?<![A-Za-z0-9])(?:(?:https?|market|bazaar|myket|tg|whatsapp|instagram|fb|twitter|intent):(?:\\?/){2}|mailto:|tel:|sms:|smsto:)(?:\\/|&(?!(?:quot|lt|gt|apos|nbsp|\#0?3[49]);)|[^&" + Stop + @"])*" +
            @"|(?<![A-Za-z0-9._%+\-\\/@])[A-Za-z0-9][A-Za-z0-9._%+\-]*@(?:[A-Za-z0-9][A-Za-z0-9\-]*\.)+[A-Za-z]{2,12}(?![A-Za-z0-9\-@])");
        static readonly Regex SmaliText = new Regex(@"^(?:[ \t]*const-string(?:/jumbo)? [vp]\d+, |\.field [^\n""]* = )""((?:[^""\\\n]|\\.)*)""", RegexOptions.Multiline);
        static readonly Regex TagText = new Regex(@">([^<>]+)<");
        static readonly Regex TextAttr = new Regex(@"\sandroid:(?:text|title|summary|contentDescription)=""([^""]*)""");
        static readonly Regex JsonText = new Regex(@"""((?:[^""\\\r\n]|\\.)*)""");

        static string Ext(string file)
        {
            return Path.GetExtension(file).ToLowerInvariant();
        }

        static bool IsMarkup(string file)
        {
            string e = Ext(file);
            return e == ".xml" || e == ".html" || e == ".htm" || e == ".plist" || e == ".xhtml";
        }

        static string Read(string file)
        {
            return Ext(file) == ".so" ? Bytes.GetString(File.ReadAllBytes(file)) : File.ReadAllText(file, Encoding.UTF8);
        }

        static void Write(string file, string text)
        {
            if (Ext(file) == ".so")
                File.WriteAllBytes(file, Bytes.GetBytes(text));
            else
                File.WriteAllText(file, text, Utf8);
        }

        static string Decode(string raw, string file)
        {
            if (IsMarkup(file))
                return System.Net.WebUtility.HtmlDecode(raw);
            return Ext(file) == ".json" || Ext(file) == ".js" || Ext(file) == ".smali" ? Regex.Replace(raw, @"\\(u[0-9a-fA-F]{4}|.)", m =>
            {
                string e = m.Groups[1].Value;
                return e.Length == 5 ? ((char)Convert.ToInt32(e.Substring(1), 16)).ToString() : e == "n" ? "\n" : e == "t" ? "\t" : e == "r" ? "" : e;
            }) : raw;
        }

        static string Encode(string value, string old, string file)
        {
            if (IsMarkup(file))
                return value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
            if (Ext(file) == ".json")
            {
                value = value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");
                return old.Contains("\\/") ? value.Replace("/", "\\/") : value;
            }
            if (Ext(file) == ".smali") // code keeps other letters as \u0627
                return String.Concat(value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Select(c => c > '~' ? "\\u" + ((int)c).ToString("x4") : c.ToString()).ToArray());
            return value;
        }

        static void AddLinks(List<Token> list, string text, int from, int length, string file)
        {
            foreach (Match m in Link.Matches(text.Substring(from, length)))
            {
                string raw = m.Value.TrimEnd('.', ',', ';', ':', '!', ')', ']', '*');
                if (m.Value.StartsWith(raw + ")", StringComparison.Ordinal) && raw.LastIndexOf('(') > raw.LastIndexOf(')'))
                    raw += ")";
                Match mail = Regex.Match(raw, @"^mailto:([^?&%]+@[^?&]+)");
                int skip = mail.Success ? 7 : 0; // the address itself, so it is one with its other places
                if (mail.Success)
                    raw = mail.Groups[1].Value;
                list.Add(new Token { Index = from + m.Index + skip, Length = raw.Length, Value = Decode(raw, file) });
            }
        }

        static List<Token> Tokens(string text, string file, string kind)
        {
            var list = new List<Token>();
            string ext = Ext(file);
            if (kind == "link")
            {
                if (ext == ".smali")
                {
                    if (text.IndexOf(':') >= 0)
                        foreach (Match m in SmaliText.Matches(text))
                            if (m.Groups[1].Value.IndexOf(':') >= 0 || m.Groups[1].Value.IndexOf('@') >= 0)
                                AddLinks(list, text, m.Groups[1].Index, m.Groups[1].Length, file);
                }
                else if (ext == ".so")
                {
                    AddLinks(list, text, 0, text.Length, file);
                    // a whole text of the program: ends with a zero, readable from its start
                    list.RemoveAll(t => t.Index + t.Length >= text.Length || text[t.Index + t.Length] != '\0' || t.Index == 0 || text[t.Index - 1] != '\0');
                }
                else
                    AddLinks(list, text, 0, text.Length, file);
                return list;
            }
            IEnumerable<Match> found = ext == ".smali" ? SmaliText.Matches(text).Cast<Match>() : IsMarkup(file) ? TagText.Matches(text).Cast<Match>() : ext == ".json" ? JsonText.Matches(text).Cast<Match>() : new Match[0];
            if (ext == ".xml")
                found = found.Concat(TextAttr.Matches(text).Cast<Match>()).OrderBy(m => m.Index);
            foreach (Match m in found)
            {
                Group g = m.Groups[1];
                string raw = g.Value.Trim();
                if (raw != "")
                    list.Add(new Token { Index = g.Index + g.Value.IndexOf(raw, StringComparison.Ordinal), Length = raw.Length, Value = Decode(raw, file) });
            }
            return list;
        }
        #endregion

        #region Changing
        class Record
        {
            public string File, Kind, Old, New;
            public int Number;
        }

        static List<Record> LoadRecords(string projectDir)
        {
            string file = Path.Combine(projectDir, RecordFile);
            var list = new List<Record>();
            if (File.Exists(file))
                foreach (string[] p in File.ReadAllLines(file, Encoding.UTF8).Select(l => l.Split('\t')).Where(p => p.Length == 5))
                    list.Add(new Record { File = p[0], Kind = p[1], Number = int.Parse(p[2]), Old = p[3].Replace("\\n", "\n"), New = p[4].Replace("\\n", "\n") });
            return list;
        }

        static void SaveRecords(string projectDir, List<Record> records)
        {
            string file = Path.Combine(projectDir, RecordFile);
            records.RemoveAll(r => r.Old == r.New);
            if (records.Count == 0)
                File.Delete(file);
            else
                File.WriteAllLines(file, records.Select(r => String.Join("\t", new[] { r.File, r.Kind, r.Number.ToString(), r.Old.Replace("\n", "\\n"), r.New.Replace("\n", "\\n") })).ToArray(), Utf8);
        }

        // Words that are one of the app's texts: only what they were is kept here.
        public static void RememberString(string projectDir, string name, string before, string now)
        {
            List<Record> records = LoadRecords(projectDir);
            Record r = records.FirstOrDefault(x => x.Kind == "string" && x.File == name);
            if (r == null)
                records.Add(r = new Record { Kind = "string", File = name, Old = before });
            r.New = now;
            SaveRecords(projectDir, records);
        }

        /// <summary>The words before they were changed here, or null.</summary>
        public static string OriginalString(string projectDir, string name)
        {
            return LoadRecords(projectDir).Where(x => x.Kind == "string" && x.File == name).Select(x => x.Old).FirstOrDefault();
        }

        // Originals kept by the translation may have been made after the link was changed.
        static void RestoreInBackups(string projectDir, Record r, string value)
        {
            var places = new List<string> { "aet_backup_json/" + r.File, "aet_backup_web/" + r.File };
            if (r.File == "res/values/strings.xml")
                places.Add("aet_strings_original.xml");
            foreach (string file in places.Select(p => Path.Combine(projectDir, p)).Where(File.Exists))
            {
                string text = Read(file);
                List<Token> tokens = Tokens(text, file, r.Kind);
                int at = r.Number < tokens.Count && tokens[r.Number].Value == value ? r.Number : tokens.FindLastIndex(t => t.Value == value);
                if (at >= 0)
                    Write(file, Put(text, tokens[at], r.Old, file, 0));
            }
        }

        static string Put(string text, Token t, string value, string file, int space)
        {
            if (Ext(file) == ".so") // same place, same size: what is left becomes zeros
                return text.Remove(t.Index, space).Insert(t.Index, value + new string('\0', space - value.Length));
            return text.Remove(t.Index, t.Length).Insert(t.Index, Encode(value, text.Substring(t.Index, t.Length), file));
        }

        /// <summary>Why a new address can't be used, or null when it can.</summary>
        public static string Problem(AppLink link, string value)
        {
            if (value == "")
                return "Write the new address.";
            if (value.Any(c => c <= ' ' || c > '~') || value.IndexOfAny("\"'<>\\`".ToCharArray()) >= 0)
                return "An address has no spaces, quotes or Persian letters.";
            if (link.MaxLength > 0 && value.Length > link.MaxLength)
                return "This address is inside the app's compiled program, where it can have at most " + link.MaxLength + " letters. The new one has " + value.Length + ".";
            Func<string, string> marks = s => String.Join(" ", Regex.Matches(s, @"%(?:\d+\$)?[sd]").Cast<Match>().Select(m => m.Value).ToArray());
            if (marks(value) != marks(link.Value))
                return "The app puts something in at " + marks(link.Value) + ": keep that part" + (marks(link.Value) == "" ? " out." : ".");
            if (link.Type == TypeMail ? !Regex.IsMatch(value, @"^[^@/:]+@[^@/:]+\.[A-Za-z]{2,}$") : link.Type == TypeApp ? !Regex.IsMatch(value, @"^[A-Za-z]\w*(\.\w+)+$") : !Regex.IsMatch(value, @"^[a-z]+:\S+"))
                return link.Type == TypeMail ? "This is not an e-mail address." : link.Type == TypeApp ? "This is not a package name, such as com.example.app." : "Start with https:// (or market://, bazaar://, myket://, mailto:, tel:).";
            Match whole = Link.Match(value);
            if (link.Type != TypeApp && (!whole.Success || whole.Value != value || ".,;:!*".IndexOf(value[value.Length - 1]) >= 0))
                return "This address can't be used here.";
            if (link.Type != TypeApp && (TypeOf(value) == TypeMail) != (link.Type == TypeMail))
                return "Here the app opens a page, not an e-mail address.";
            return null;
        }

        /// <summary>Writes a new value at these places. value null = the original ones.</summary>
        public static int Change(string projectDir, IEnumerable<LinkPlace> places, string value)
        {
            if (value == "")
                value = null;
            List<Record> records = LoadRecords(projectDir);
            int changed = 0;
            foreach (var g in places.GroupBy(p => p.File))
            {
                string file = Path.Combine(projectDir, g.Key);
                string text = Read(file), before = text;
                // From the end of the file, so the places before stay where they are.
                foreach (LinkPlace p in g.OrderByDescending(p => p.Kind).ThenByDescending(p => p.Number))
                {
                    List<Token> tokens = Tokens(text, file, p.Kind);
                    if (p.Number >= tokens.Count)
                        continue;
                    Token t = tokens[p.Number];
                    Record r = records.FirstOrDefault(x => x.File == p.File && x.Kind == p.Kind && x.Number == p.Number);
                    string now = value ?? (r == null ? t.Value : r.Old);
                    if (now == t.Value)
                        continue;
                    if (r == null)
                        records.Add(r = new Record { File = p.File, Kind = p.Kind, Number = p.Number, Old = t.Value });
                    text = Put(text, t, now, file, Math.Max(r.Old.Length, t.Length));
                    if (value == null)
                        RestoreInBackups(projectDir, r, t.Value);
                    r.New = now;
                    changed++;
                }
                if (text != before)
                    Write(file, text);
            }
            SaveRecords(projectDir, records);
            return changed;
        }

        /// <summary>Saving a translation writes files again from their originals: the changed links go in again,
        /// also in a language file that is new.</summary>
        public static void Reapply(string projectDir)
        {
            List<Record> records = LoadRecords(projectDir);
            if (records.Count == 0)
                return;
            foreach (var g in records.Where(r => r.Kind != "string" && Ext(r.File) != ".smali" && Ext(r.File) != ".so").GroupBy(r => r.File).ToList())
            {
                string file = Path.Combine(projectDir, g.Key);
                if (!File.Exists(file))
                    continue;
                string text = Read(file), before = text;
                foreach (Record r in g.OrderByDescending(r => r.Kind).ThenByDescending(r => r.Number))
                {
                    List<Token> tokens = Tokens(text, file, r.Kind);
                    int at = r.Number < tokens.Count && (tokens[r.Number].Value == r.Old || tokens[r.Number].Value == r.New) ? r.Number : -1;
                    if (at < 0) // the texts around it changed
                        at = tokens.FindLastIndex(t => t.Value == r.Old);
                    if (at < 0)
                        continue;
                    r.Number = at;
                    if (tokens[at].Value == r.Old)
                        text = Put(text, tokens[at], r.New, file, 0);
                }
                foreach (string sibling in Siblings(projectDir, g.Key).Where(s => !records.Any(r => r.File == s)))
                {
                    string other = Path.Combine(projectDir, sibling), content = Read(other), was = content;
                    foreach (var link in g.Where(r => r.Kind == "link").GroupBy(r => r.Old).Where(x => x.Select(r => r.New).Distinct().Count() == 1))
                    {
                        List<Token> tokens = Tokens(content, other, "link");
                        for (int i = tokens.Count - 1; i >= 0; i--)
                            if (tokens[i].Value == link.Key)
                            {
                                content = Put(content, tokens[i], link.First().New, other, 0);
                                records.Add(new Record { File = sibling, Kind = "link", Number = i, Old = link.Key, New = link.First().New });
                            }
                    }
                    if (content != was)
                        Write(other, content);
                }
                if (text != before)
                    Write(file, text);
            }
            SaveRecords(projectDir, records);
        }

        // The same file in other languages: res/values-fa/strings.xml, lang/fa.json
        static IEnumerable<string> Siblings(string projectDir, string rel)
        {
            string root = projectDir.TrimEnd('\\', '/'), file = Path.Combine(root, rel);
            IEnumerable<string> files = new string[0];
            if (Regex.IsMatch(rel, @"^res/values[^/]*/strings\.xml$"))
                files = Directory.GetDirectories(Path.Combine(root, "res"), "values-*").Select(d => Path.Combine(d, "strings.xml")).Where(File.Exists);
            else if (Ext(rel) == ".json")
                files = Directory.GetFiles(Path.GetDirectoryName(file), "*.json");
            return files.Select(f => f.Substring(root.Length + 1).Replace('\\', '/')).Where(f => f != rel).ToList();
        }
        #endregion

        #region Listing
        public const string TypeWeb = "Web page", TypeMail = "E-mail", TypeStore = "App store", TypeApp = "App in a store", TypePhone = "Phone", TypeChat = "Messenger";

        public static string TypeOf(string value)
        {
            if (Regex.IsMatch(value, @"^(market|bazaar|myket):|^https?://(play\.google\.com/store|(www\.)?cafebazaar\.ir/|(www\.)?myket\.ir/)"))
                return TypeStore;
            if (Regex.IsMatch(value, @"^(tg|whatsapp|instagram|fb|twitter)://|^https?://(t\.me|wa\.me|telegram\.me)/"))
                return TypeChat;
            if (Regex.IsMatch(value, "^(tel|sms|smsto):"))
                return TypePhone;
            return value.StartsWith("mailto:") || !value.Contains("://") && value.Contains("@") ? TypeMail : TypeWeb;
        }

        // Names of formats, not addresses anybody opens.
        static readonly Regex Noise = new Regex(@"^https?://(schemas?\.|www\.w3\.org|w3\.org|xml\.org|xmlpull\.org|purl\.org|([a-z]+\.)?apache\.org|jdom\.org|ns\.adobe\.com|json-schema\.org|(www\.)?example\.(com|org)|localhost|127\.|10\.0\.|java\.sun\.com|xmlns\.|my\.netscape\.com|backend\.userland|(www\.)?slf4j\.org|www\.apple\.com/DTDs|\W|$)|\.(dtd|xsd)$|@example\.|^user@email\.|^(mailto|tel|sms|smsto):?$|^[a-z]+:/{2}$|^https?://[^./]+/?$", RegexOptions.IgnoreCase);
        // Addresses the app talks to by itself.
        static readonly Regex Server = new Regex(@"^https?://((api|apis|cdn|static|img|images?|audio|video|media|download|upload|graph|config|ws|push|ads?|track|tracking|events?|log|logs|analytics|staging|dev|test|mobcdn|content|assets|storage|s3)\d*[.\-]|[^/]*(firebaseio|googleapis|appspot|cloudfront|amazonaws|crashlytics|app-measurement|googlesyndication|doubleclick|adjust|appsflyer|branch\.io|sentry|akamai|gstatic|cloudfunctions|googletagmanager|googleadservices)\.?)|/(api|v\d+|graphql|rest)(/|$)|\.(json|xml|php|asmx|png|jpe?g|gif|webp|svg|mp3|mp4|zip|js|css)(\?|$)|access_token|[?&][\w]+=$|^https?://[^/]*%s|^https?://(www\.)?google\.com/?$|^https?://(translate|accounts|docs)\.google\.|bing\.com/translator|youtube\.com/(embed|get_video|$)|dropboxusercontent|^https?://([\w\-]+\.)*(github\.(com|io)|developer\.android\.com|firebase\.google\.com|wikipedia\.org|wikimedia\.org|unity-assetbundles[\w\-]*\.[\w.]+|creativecommons\.org|opensource\.org)(/|$)", RegexOptions.IgnoreCase);
        static readonly Regex Vendor = new Regex(@"^(com/(google|facebook|firebase|android|adjust|appsflyer|squareup|bumptech|applovin|unity3d|vungle|inmobi|chartboost|startapp|flurry|tapjoy|mopub|ironsource|appodeal|yandex|my/target|amazon|onesignal|crashlytics|github|braze|appboy|airbnb|mikepenz|segment|amplitude|mixpanel|stripe|revenuecat|zendesk|intercom|helpshift|twitter|linkedin|tencent|alipay|huawei|xiaomi|samsung|microsoft|adcolony|mbridge|bytedance|pangle|fyber|smaato|criteo|moat|iab|instabug|bugsnag|newrelic|datadog|launchdarkly|optimizely)|android|androidx|kotlin|kotlinx|okhttp3|okio|retrofit2|dagger|javax?|io/(reactivex|realm|sentry|branch|fabric|grpc|intercom|ktor|opencensus|perfmark)|org/(apache|json|jdom2?|slf4j|jsoup|junit|chromium|webrtc|greenrobot|joda|koin|bouncycastle|conscrypt|tensorflow|threeten|reactivestreams)|zendesk|bolts|rx|coil|butterknife|timber|j\$|net/openid|tv/superawesome)(/|$)");
        static readonly Regex LibraryString = new Regex(@"^(library_|define_|com_facebook|firebase_|google_|gcm_|common_google|project_id|default_web|abc_|mtrl_|fab_|exo_|appboy_|com_braze|com_appboy|about_libraries|zui_|zs_|ucrop|cast_|default_font)", RegexOptions.IgnoreCase);

        static bool IsServer(AppLink l)
        {
            return l.Type == TypeWeb && Server.IsMatch(l.Value);
        }

        static string Rel(string projectDir, string file)
        {
            return file.Substring(projectDir.Length + 1).Replace('\\', '/');
        }

        static List<string> CodeFolders(string projectDir)
        {
            return Directory.GetDirectories(projectDir, "smali*").Where(d => Regex.IsMatch(Path.GetFileName(d), @"^smali(_classes\d+)?$")).ToList();
        }

        // "com/tflat": packages of the app itself, from its start screen, its main class, its own name and most of its screens.
        static HashSet<string> OwnPackages(string projectDir)
        {
            string manifest = File.ReadAllText(Path.Combine(projectDir, "AndroidManifest.xml"), Encoding.UTF8);
            string package = Regex.Match(manifest, @"<manifest\b[^>]*\spackage=""([^""]+)""").Groups[1].Value;
            Func<string, string> two = n =>
            {
                string[] p = (n.StartsWith(".") ? package + n : n).Split('.');
                return p.Length < 3 ? "" : p[0] + "/" + p[1];
            };
            var own = new HashSet<string> { two(package + ".x"), two(Regex.Match(manifest, @"<application\b[^>]*?\sandroid:name=""([^""]+)""").Groups[1].Value) };
            foreach (Match m in Regex.Matches(manifest, @"<activity(?:-alias)?\b(?<open>[^>]*[^/])>(?<body>.*?)</activity", RegexOptions.Singleline))
                if (m.Groups["body"].Value.Contains("android.intent.category.LAUNCHER"))
                    foreach (Match n in Regex.Matches(m.Groups["open"].Value, @"android:(?:name|targetActivity)=""([^""]+)"""))
                        own.Add(two(n.Groups[1].Value));
            var screens = Regex.Matches(manifest, @"<activity\b[^>]*?\sandroid:name=""([^""]+)""").Cast<Match>().Select(m => two(m.Groups[1].Value)).Where(n => n != "" && !Vendor.IsMatch(n)).GroupBy(n => n).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (screens != null)
                own.Add(screens.Key);
            own.RemoveWhere(n => n == "" || Vendor.IsMatch(n));
            return own;
        }

        static readonly Regex GameLibrary = new Regex(@"cocos|game|main|native-lib", RegexOptions.IgnoreCase);

        /// <param name="everything">also the code of libraries and addresses only the app itself uses (slow for big apps)</param>
        /// <param name="lang">language whose words are shown as labels</param>
        public static List<AppLink> Find(string projectDir, bool everything, string lang, CancellationToken stop)
        {
            projectDir = projectDir.TrimEnd('\\', '/');
            var all = new List<AppLink>();
            var labels = new LabelFinder(projectDir, lang);
            HashSet<string> own = OwnPackages(projectDir);
            List<string> code = CodeFolders(projectDir);

            var files = new List<string>();
            if (everything)
                files.AddRange(code.SelectMany(d => Directory.EnumerateFiles(d, "*.smali", SearchOption.AllDirectories)));
            else
                files.AddRange(code.SelectMany(d => own.Select(o => Path.Combine(d, o.Replace('/', '\\')))).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.smali", SearchOption.AllDirectories)));
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2)), CancellationToken = stop };
            var found = new List<KeyValuePair<string, AppLink>>();
            var withLinks = new Dictionary<string, List<Token>>();
            var ownClass = new Regex("L(?:" + String.Join("|", own.Select(Regex.Escape).ToArray()) + ")/[^;\\s]+;");
            Func<string, bool> isMine = f =>
            {
                string rel = Rel(projectDir, f), cls = rel.Substring(rel.IndexOf('/') + 1);
                return own.Any(o => cls.StartsWith(o + "/", StringComparison.Ordinal));
            };
            Parallel.ForEach(files, options, f =>
            {
                string text;
                try { text = File.ReadAllText(f, Encoding.UTF8); }
                catch (IOException) { return; } // a path Windows can't open
                if (isMine(f))
                    labels.Uses(f, new HashSet<string>(ownClass.Matches(text).Cast<Match>().Select(m => m.Value)));
                List<Token> tokens = Tokens(text, f, "link");
                if (tokens.Any(t => !Noise.IsMatch(t.Value)))
                    lock (withLinks)
                        withLinks[f] = tokens;
            });
            Parallel.ForEach(withLinks, options, x =>
            {
                string f = x.Key, text = File.ReadAllText(f, Encoding.UTF8), rel = Rel(projectDir, f);
                List<Token> tokens = x.Value;
                bool mine = isMine(f) && !Regex.IsMatch(rel, @"/(facebook|twitter|google)/|licen[cs]e", RegexOptions.IgnoreCase);
                for (int i = 0; i < tokens.Count; i++)
                {
                    if (Noise.IsMatch(tokens[i].Value))
                        continue;
                    var link = NewLink(tokens[i].Value, rel, i);
                    link.Continued = LabelFinder.IsContinued(text, tokens[i].Index);
                    if (mine)
                        labels.FromCode(link, f, text, tokens[i].Index);
                    link.Main = mine && (link.Label != "" || !IsServer(link));
                    lock (found)
                        found.Add(new KeyValuePair<string, AppLink>(rel + "|" + i.ToString("0000"), link));
                }
            });
            all.AddRange(found.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Value));

            labels.FromResources(all);
            foreach (string f in DataFiles(projectDir, "assets"))
            {
                stop.ThrowIfCancellationRequested();
                FromData(all, f, Rel(projectDir, f));
            }
            string lib = Path.Combine(projectDir, "lib");
            if (Directory.Exists(lib))
                foreach (string f in Directory.EnumerateFiles(lib, "*.so", SearchOption.AllDirectories))
                {
                    stop.ThrowIfCancellationRequested();
                    if (Path.GetFileName(f) == "libapp.so" || !everything && !GameLibrary.IsMatch(Path.GetFileName(f)) || new FileInfo(f).Length > 150 * 1024 * 1024)
                        continue; // Flutter's program keeps the length of each text: can't be changed this way
                    string text = Read(f);
                    List<Token> tokens = Tokens(text, f, "link");
                    for (int i = 0; i < tokens.Count; i++)
                        if (!Noise.IsMatch(tokens[i].Value) && tokens[i].Length > 9)
                        {
                            AppLink l = NewLink(tokens[i].Value, Rel(projectDir, f), i);
                            l.MaxLength = tokens[i].Length;
                            l.Main = GameLibrary.IsMatch(Path.GetFileName(f)) && !IsServer(l) && !Regex.IsMatch(l.Value, @"googlesource|github\.com|openssl|curl|gnu\.org");
                            all.Add(l);
                        }
                }
            return Join(projectDir, all).Where(l => everything || l.Main).ToList();
        }

        static AppLink NewLink(string value, string rel, int number)
        {
            var l = new AppLink { Value = value, Type = TypeOf(value) };
            l.Places.Add(new LinkPlace { File = rel, Kind = "link", Number = number });
            return l;
        }

        // The same address behind the same words is one entry.
        static List<AppLink> Join(string projectDir, List<AppLink> all)
        {
            List<Record> records = LoadRecords(projectDir);
            var changed = new HashSet<string>(records.Select(r => r.File + "|" + r.Kind + "|" + r.Number));
            var original = records.GroupBy(r => r.File + "|" + r.Kind + "|" + r.Number).ToDictionary(g => g.Key, g => g.First().Old);
            Func<LinkPlace, string> id = p => p.File + "|" + p.Kind + "|" + p.Number;
            var list = new List<AppLink>();
            foreach (var g in all.GroupBy(l => l.Value + "\n" + (l.LabelString ?? l.Label)))
            {
                AppLink first = g.First();
                foreach (AppLink l in g.Skip(1))
                {
                    first.Places.AddRange(l.Places.Where(p => !first.Places.Any(q => id(q) == id(p))));
                    first.LabelPlaces.AddRange(l.LabelPlaces);
                    first.Picture = first.Picture ?? l.Picture;
                    first.Main |= l.Main;
                    first.Continued |= l.Continued;
                    if (l.MaxLength > 0)
                        first.MaxLength = first.MaxLength == 0 ? l.MaxLength : Math.Min(first.MaxLength, l.MaxLength);
                }
                if (first.MaxLength > 0) // a shortened one may grow to its first length again
                {
                    string old;
                    first.MaxLength = first.Places.Where(p => p.File.EndsWith(".so")).Min(p => Math.Max(first.Value.Length, original.TryGetValue(id(p), out old) ? old.Length : 0));
                }
                first.Changed = first.Places.Concat(first.LabelPlaces).Any(p => changed.Contains(id(p))) || first.LabelString != null && changed.Contains(first.LabelString + "|string|0");
                first.Main |= first.Changed;
                list.Add(first);
            }
            return list.OrderByDescending(l => l.Main).ThenByDescending(l => l.Label != "").ToList(); // in the order found
        }

        static IEnumerable<string> DataFiles(string projectDir, string folder)
        {
            string dir = Path.Combine(projectDir, folder);
            if (!Directory.Exists(dir))
                return new string[0];
            return Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories).Where(f =>
            {
                string e = Ext(f), name = Path.GetFileName(f);
                return (e == ".json" || e == ".plist" || e == ".xml" || e == ".html" || e == ".htm" || e == ".js" || e == ".txt") &&
                    !Regex.IsMatch(name, @"licen[sc]e|notice|third.?party|\.min\.js$|^cordova|native-bridge", RegexOptions.IgnoreCase) && new FileInfo(f).Length < (e == ".js" ? 20 : 4) * 1024 * 1024;
            });
        }

        static readonly Regex Anchor = new Regex(@"<a\b[^>]*?\shref=(?:""(?<to>[^""]*)""|'(?<to>[^']*)')[^>]*>(?<in>.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        static readonly Regex PlistDict = new Regex(@"<dict>(?:(?!</?dict>).)*</dict>", RegexOptions.Singleline);
        static readonly Regex PlistPair = new Regex(@"<key>([^<]*)</key>\s*<string>([^<]*)</string>");
        static readonly Regex JsonObject = new Regex(@"\{[^{}]*\}");
        static readonly Regex JsonPair = new Regex(@"""([^""\\]*)""\s*:\s*""((?:[^""\\]|\\.)*)""");
        static readonly Regex AppKey = new Regex(@"bundle|package|^pkg|^app_?id$|identifier", RegexOptions.IgnoreCase);
        static readonly Regex NameKey = new Regex(@"^(app|name|title|label|text|caption|app_?name|display_?name)$", RegexOptions.IgnoreCase);
        static readonly Regex AppId = new Regex(@"^[a-z]\w*(\.\w+){2,}$", RegexOptions.IgnoreCase);

        static void FromData(List<AppLink> all, string file, string rel)
        {
            string text = File.ReadAllText(file, Encoding.UTF8);
            bool json = Ext(file) == ".json", plist = Ext(file) == ".plist";
            List<Token> links = Tokens(text, file, "link");
            if (links.Count == 0 && !json && !plist)
                return;
            List<Token> texts = json || plist || IsMarkup(file) ? Tokens(text, file, "text") : new List<Token>();
            var made = new Dictionary<int, AppLink>();
            for (int i = 0; i < links.Count; i++)
                if (!Noise.IsMatch(links[i].Value))
                {
                    AppLink l = NewLink(links[i].Value, rel, i);
                    l.Main = (!Server.IsMatch(l.Value) && Ext(file) != ".js" || l.Type != TypeWeb) && rel.IndexOf("eula", StringComparison.OrdinalIgnoreCase) < 0;
                    if (json) // "radio_url": "https://..."
                    {
                        Match k = Regex.Match(text.Substring(Math.Max(0, links[i].Index - 120), Math.Min(120, links[i].Index)), @"""([^""\\]+)""\s*:\s*""[^""]*$");
                        if (k.Success)
                            l.Label = "(" + k.Groups[1].Value + ")";
                    }
                    made[i] = l;
                    all.Add(l);
                }

            if (json || plist) // {"title": "...", "url": "..."} or a list of apps with their names and pictures
                foreach (Match o in (json ? JsonObject : PlistDict).Matches(text))
                {
                    var pairs = (json ? JsonPair : PlistPair).Matches(o.Value).Cast<Match>().ToList();
                    if (pairs.Count < 2 || pairs.Count > 40)
                        continue;
                    Match name = pairs.FirstOrDefault(p => NameKey.IsMatch(p.Groups[1].Value) && Regex.IsMatch(p.Groups[2].Value, @"\p{L}"));
                    if (name == null)
                        continue;
                    var here = made.Where(x => links[x.Key].Index > o.Index && links[x.Key].Index < o.Index + o.Length).Select(x => x.Value).ToList();
                    Match app = pairs.FirstOrDefault(p => AppKey.IsMatch(p.Groups[1].Value) && AppId.IsMatch(p.Groups[2].Value));
                    if (app != null)
                    {
                        int n = texts.FindIndex(t => t.Index == o.Index + app.Groups[2].Index);
                        if (n >= 0)
                        {
                            var l = new AppLink { Value = texts[n].Value, Type = TypeApp, Main = true };
                            l.Places.Add(new LinkPlace { File = rel, Kind = "text", Number = n });
                            here.Add(l);
                            all.Add(l);
                        }
                    }
                    int at = texts.FindIndex(t => t.Index == o.Index + name.Groups[2].Index);
                    foreach (AppLink l in here.Where(x => (x.Label == "" || x.Label.StartsWith("(")) && at >= 0))
                    {
                        l.Label = texts[at].Value;
                        l.LabelPlaces.Add(new LinkPlace { File = rel, Kind = "text", Number = at });
                        // "Short": "tracingfree" -> market/tracingfree.png
                        l.Picture = pairs.Where(p => p != name && p != app).Select(p => p.Groups[2].Value).FirstOrDefault(v => Regex.IsMatch(v, @"^[\w\-./]+$") && !v.Contains("//"));
                        if (l.Picture != null)
                            l.Picture = Path.GetFileNameWithoutExtension(l.Picture.Split('/').Last());
                    }
                }
            else if (IsMarkup(file))
                foreach (Match a in Anchor.Matches(text))
                    foreach (var x in made.Where(x => links[x.Key].Index >= a.Groups["to"].Index && links[x.Key].Index < a.Groups["to"].Index + a.Groups["to"].Length))
                    {
                        int from = a.Groups["in"].Index, to = from + a.Groups["in"].Length;
                        x.Value.Label = Regex.Replace(System.Net.WebUtility.HtmlDecode(Regex.Replace(a.Groups["in"].Value, "<[^>]*>", "")), @"\s+", " ").Trim();
                        var parts = Enumerable.Range(0, texts.Count).Where(n => texts[n].Index >= from && texts[n].Index < to).ToList();
                        if (parts.Count == 1)
                            x.Value.LabelPlaces.Add(new LinkPlace { File = rel, Kind = "text", Number = parts[0] });
                        Match img = Regex.Match(a.Groups["in"].Value, @"<img\b[^>]*?\ssrc=[""']([^""']+)");
                        if (img.Success)
                            x.Value.Picture = Path.GetFileNameWithoutExtension(img.Groups[1].Value.Split('/').Last());
                    }
        }
        #endregion
    }
}
