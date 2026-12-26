using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace APKEasyTool
{
    /// <summary>
    /// Text lists (menus, settings choices) in res/values/arrays.xml. Every item is its own text named
    /// "arrays:name:index". Many lists are not shown to the user but compared by the app's code (ids, setting
    /// values): translating those breaks the app, so they are left out here and never touched.
    /// </summary>
    public static class StringArrays
    {
        public const string Prefix = "arrays:";

        public static string Key(string name, int index)
        {
            return Prefix + name + ":" + index;
        }

        public static IEnumerable<XmlElement> Arrays(XmlDocument doc)
        {
            return doc.DocumentElement.ChildNodes.OfType<XmlElement>().Where(e => e.Name == "string-array" || e.Name == "array");
        }

        public static List<XmlElement> Items(XmlElement array)
        {
            return array.ChildNodes.OfType<XmlElement>().Where(e => e.Name == "item").ToList();
        }

        public static XmlElement Find(XmlDocument doc, string name)
        {
            return Arrays(doc).FirstOrDefault(a => a.GetAttribute("name") == name);
        }

        // categories_id_array, theme_values, languageCodes ...
        static readonly Regex CodeName = new Regex(@"(?:^|_|(?<=[a-z0-9])(?=[A-Z]))(?i:values?|ids?|keys?|codes?|urls?|locales?)(?=$|_|\d|[A-Z])");
        // light, dark_mode, en-us, mode.auto / DARK_MODE
        static readonly Regex CodeValue = new Regex(@"^([a-z0-9_.:/\-]+|[A-Z0-9]+(_[A-Z0-9]+)+)$");
        // references, colours, sizes, playback speeds, booleans
        static readonly Regex NotText = new Regex(@"^([@?#].*|-?[\d.,]+\s?(x|dp|dip|sp|px|pt|in|mm)?|true|false)$", RegexOptions.Singleline);
        static readonly Regex EntryValues = new Regex(@"\bentryValues=""@(?:\*?[\w.]+:)?array/([^""]+)""");

        /// <summary>Lists that hold the stored values of a setting (entryValues in res/xml).</summary>
        public static HashSet<string> SettingValues(string projectDir)
        {
            var result = new HashSet<string>();
            string res = Path.Combine(projectDir, "res");
            if (!Directory.Exists(res))
                return result;
            foreach (string dir in Directory.GetDirectories(res, "xml*"))
                foreach (string file in Directory.GetFiles(dir, "*.xml"))
                    foreach (Match m in EntryValues.Matches(File.ReadAllText(file, Encoding.UTF8)))
                        result.Add(m.Groups[1].Value);
            return result;
        }

        static bool IsText(string value, Func<string, bool> isTechnical)
        {
            return value != "" && !NotText.IsMatch(value) && !isTechnical(value);
        }

        /// <summary>False for lists the app's code works with instead of showing them.</summary>
        public static bool IsShown(XmlElement array, HashSet<string> settingValues, Func<string, bool> isTechnical)
        {
            string name = array.GetAttribute("name");
            if (name == "" || array.GetAttribute("translatable") == "false" || settingValues.Contains(name) || CodeName.IsMatch(name))
                return false;
            var texts = Items(array).Select(i => i.InnerText.Trim()).Where(t => IsText(t, isTechnical)).ToList();
            return texts.Count > 0 && !texts.All(t => CodeValue.IsMatch(t));
        }

        /// <summary>"arrays:name:index" -> raw inner XML of the shown texts.</summary>
        public static Dictionary<string, string> ReadOriginals(string file, HashSet<string> settingValues, Func<string, bool> isTechnical)
        {
            var result = new Dictionary<string, string>();
            if (!File.Exists(file))
                return result;
            foreach (XmlElement array in Arrays(Load(file)).Where(a => IsShown(a, settingValues, isTechnical)))
            {
                List<XmlElement> items = Items(array);
                for (int i = 0; i < items.Count; i++)
                    if (IsText(items[i].InnerText.Trim(), isTechnical))
                        result[Key(array.GetAttribute("name"), i)] = items[i].InnerXml;
            }
            return result;
        }

        /// <summary>
        /// Translations in res/values-xx/arrays.xml. A list of another length than the original can't be matched
        /// item by item and is skipped; items that only repeat the original count as not translated.
        /// </summary>
        public static Dictionary<string, string> ReadTranslations(string file, string originalFile)
        {
            var result = new Dictionary<string, string>();
            if (!File.Exists(file) || !File.Exists(originalFile))
                return result;
            XmlDocument original = Load(originalFile);
            foreach (XmlElement array in Arrays(Load(file)))
            {
                string name = array.GetAttribute("name");
                XmlElement source = Find(original, name);
                if (source == null)
                    continue;
                List<XmlElement> items = Items(array), from = Items(source);
                if (items.Count != from.Count)
                    continue;
                for (int i = 0; i < items.Count; i++)
                    if (items[i].InnerXml != from[i].InnerXml)
                        result[Key(name, i)] = items[i].InnerXml;
            }
            return result;
        }

        /// <summary>Names of the lists that have the same number of items in both files.</summary>
        public static HashSet<string> SameLength(string fileA, string fileB)
        {
            if (!File.Exists(fileA) || !File.Exists(fileB))
                return new HashSet<string>();
            XmlDocument b = Load(fileB);
            return new HashSet<string>(Arrays(Load(fileA)).Where(a =>
            {
                XmlElement other = Find(b, a.GetAttribute("name"));
                return other != null && Items(other).Count == Items(a).Count;
            }).Select(a => a.GetAttribute("name")));
        }

        /// <summary>"arrays:name:index" -> name</summary>
        public static string NameOf(string key)
        {
            return key.Substring(Prefix.Length, key.LastIndexOf(':') - Prefix.Length);
        }

        /// <summary>Puts the source's items into target, with the translation where there is one. setValue(item, text, key) writes it.</summary>
        public static void Fill(XmlElement target, XmlElement source, Dictionary<string, string> translations, Action<XmlElement, string, string> setValue)
        {
            XmlDocument doc = target.OwnerDocument;
            string name = source.GetAttribute("name");
            List<XmlElement> items = Items(source);
            // A text without a row (left out, or refused on save) keeps what the file has.
            List<string> kept = Items(target).Select(i => i.InnerXml).ToList();
            while (target.HasChildNodes)
                target.RemoveChild(target.FirstChild);
            for (int i = 0; i < items.Count; i++)
            {
                XmlElement item = doc.CreateElement("item");
                string key = Key(name, i), text;
                if (translations != null && translations.TryGetValue(key, out text) && !String.IsNullOrEmpty(text))
                    setValue(item, text, key);
                else if (translations != null && !translations.ContainsKey(key) && kept.Count == items.Count)
                    item.InnerXml = kept[i];
                else
                    item.InnerXml = items[i].InnerXml;
                target.AppendChild(doc.CreateWhitespace("\n        "));
                target.AppendChild(item);
            }
            target.AppendChild(doc.CreateWhitespace("\n    "));
        }

        /// <summary>
        /// Updates a res/values-xx/arrays.xml document. Android takes a list as a whole, so a partly translated one
        /// gets the original text for the rest. Lists without a translation row are not touched. Returns true when
        /// the document holds any list.
        /// </summary>
        public static bool WriteTarget(XmlDocument doc, XmlDocument source, Dictionary<string, string> translations, Action<XmlElement, string, string> setValue)
        {
            foreach (XmlElement from in Arrays(source).ToList())
            {
                string name = from.GetAttribute("name");
                int count = Items(from).Count;
                var rows = Enumerable.Range(0, count).Select(i => Key(name, i)).Where(translations.ContainsKey).ToList();
                if (rows.Count == 0)
                    continue;
                XmlElement to = Find(doc, name);
                if (rows.All(k => String.IsNullOrEmpty(translations[k])))
                {
                    // Cleared by the user. The app's own list of another length never was in the rows: keep it.
                    if (to != null && Items(to).Count == count)
                        Remove(to);
                    continue;
                }
                if (to == null)
                    to = Append(doc, from.Name, name);
                Fill(to, from, translations, setValue);
            }
            return Arrays(doc).Any();
        }

        static XmlDocument Load(string file)
        {
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.Load(file);
            return doc;
        }

        static XmlElement Append(XmlDocument doc, string tag, string name)
        {
            XmlElement el = doc.CreateElement(tag);
            el.SetAttribute("name", name);
            XmlElement root = doc.DocumentElement;
            XmlNode tail = root.LastChild != null && root.LastChild.NodeType == XmlNodeType.Whitespace ? root.LastChild : null;
            root.InsertBefore(doc.CreateWhitespace("\n    "), tail);
            root.InsertBefore(el, tail);
            if (tail == null)
                root.AppendChild(doc.CreateWhitespace("\n"));
            return el;
        }

        static void Remove(XmlElement el)
        {
            XmlNode prev = el.PreviousSibling;
            if (prev != null && prev.NodeType == XmlNodeType.Whitespace)
                el.ParentNode.RemoveChild(prev);
            el.ParentNode.RemoveChild(el);
        }
    }
}
