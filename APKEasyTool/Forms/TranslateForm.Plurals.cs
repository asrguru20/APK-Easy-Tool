using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace APKEasyTool
{
    // Texts with a number ("3 min / day", "%d lessons") live in res/values/plurals.xml.
    // Each <item quantity="..."> is shown as its own row named "plurals:<name>:<quantity>".
    public partial class TranslateForm
    {
        const string PluralPrefix = "plurals:";
        const string PluralsBackupFileName = "aet_plurals_original.xml";

        string DefaultPluralsPath { get { return Path.Combine(projectDir, "res", "values", "plurals.xml"); } }
        string PluralsBackupPath { get { return Path.Combine(projectDir, PluralsBackupFileName); } }
        string TargetPluralsPath { get { return Path.Combine(projectDir, "res", "values-" + loadedLang, "plurals.xml"); } }
        string PluralsOriginalPath { get { return File.Exists(PluralsBackupPath) ? PluralsBackupPath : DefaultPluralsPath; } }

        static string PluralKey(string name, string quantity)
        {
            return PluralPrefix + name + ":" + quantity;
        }

        // "plurals:name:quantity" -> raw inner XML of the item. originals: skip empty/technical/untranslatable items.
        internal static Dictionary<string, string> ReadPlurals(string file, bool originals)
        {
            var result = new Dictionary<string, string>();
            if (!File.Exists(file))
                return result;
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.Load(file);
            foreach (XmlElement p in doc.DocumentElement.SelectNodes("plurals"))
            {
                string name = p.GetAttribute("name");
                if (String.IsNullOrEmpty(name))
                    continue;
                if (originals && p.GetAttribute("translatable") == "false")
                    continue;
                foreach (XmlElement item in p.SelectNodes("item"))
                {
                    string key = PluralKey(name, item.GetAttribute("quantity"));
                    if (result.ContainsKey(key))
                        continue;
                    if (originals && (item.InnerXml.Trim().Length == 0 || IsTechnical(item.InnerText.Trim())))
                        continue;
                    result[key] = item.InnerXml;
                }
            }
            return result;
        }

        // Adds the plural rows to the table; returns how many.
        int AddPluralRows()
        {
            var originals = ReadPlurals(PluralsOriginalPath, true);
            if (originals.Count == 0)
                return 0;
            var existing = ReadPlurals(TargetPluralsPath, false);
            foreach (var kv in originals)
            {
                if (kv.Value.Contains("&lt;"))
                    literalTagNames.Add(kv.Key);
                string tr;
                existing.TryGetValue(kv.Key, out tr);
                table.Rows.Add(kv.Key, ToDisplay(kv.Value), tr == null ? "" : ToDisplay(tr), "");
            }
            return originals.Count;
        }

        // res/values-XX/plurals.xml: every plurals with at least one translated item. Android needs the whole
        // set of quantities, so items without a translation get the original text.
        void WriteTargetPlurals(Dictionary<string, string> translations)
        {
            if (!File.Exists(PluralsOriginalPath))
                return;
            var source = new XmlDocument { PreserveWhitespace = true };
            source.Load(PluralsOriginalPath);
            string path = TargetPluralsPath;
            var doc = LoadOrCreate(path);
            bool any = false;
            foreach (XmlElement sp in source.DocumentElement.SelectNodes("plurals"))
            {
                string name = sp.GetAttribute("name");
                XmlElement tp = FindPlurals(doc, name);
                bool translated = sp.SelectNodes("item").Cast<XmlElement>().Any(i => Translated(translations, PluralKey(name, i.GetAttribute("quantity"))) != null);
                if (!translated)
                {
                    // Only drop what we manage: rows the user cleared. Plurals the app already had stay.
                    if (tp != null && sp.SelectNodes("item").Cast<XmlElement>().Any(i => translations.ContainsKey(PluralKey(name, i.GetAttribute("quantity")))))
                    {
                        RemoveWithIndent(tp);
                        tp = null;
                    }
                    if (tp != null)
                        any = true;
                    continue;
                }
                if (tp == null)
                    tp = AppendPlurals(doc, name);
                FillItems(tp, sp, translations, true);
                any = true;
            }
            if (!any && !File.Exists(path))
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            SaveXml(doc, path);
        }

        // res/values/plurals.xml: translated text when "every device" is on, otherwise the original back from the backup.
        void WriteDefaultPlurals(Dictionary<string, string> translations, bool useTranslations)
        {
            if (!File.Exists(DefaultPluralsPath))
                return;
            if (!File.Exists(PluralsBackupPath))
                File.Copy(DefaultPluralsPath, PluralsBackupPath);
            var source = new XmlDocument { PreserveWhitespace = true };
            source.Load(PluralsBackupPath);
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.Load(DefaultPluralsPath);
            foreach (XmlElement sp in source.DocumentElement.SelectNodes("plurals"))
            {
                XmlElement tp = FindPlurals(doc, sp.GetAttribute("name"));
                if (tp != null)
                    FillItems(tp, sp, translations, useTranslations);
            }
            SaveXml(doc, DefaultPluralsPath);
            if (!useTranslations)
                File.Delete(PluralsBackupPath); // default plurals are back to the original
        }

        // Rebuilds the items of target from source, using translations where there are any.
        void FillItems(XmlElement target, XmlElement source, Dictionary<string, string> translations, bool useTranslations)
        {
            XmlDocument doc = target.OwnerDocument;
            string name = source.GetAttribute("name");
            // A refused translation has no entry: keep what the file has for it.
            var kept = new Dictionary<string, string>();
            foreach (XmlElement old in target.SelectNodes("item"))
                kept[old.GetAttribute("quantity")] = old.InnerXml;
            while (target.HasChildNodes)
                target.RemoveChild(target.FirstChild);
            foreach (XmlElement si in source.SelectNodes("item"))
            {
                string quantity = si.GetAttribute("quantity");
                string key = PluralKey(name, quantity);
                XmlElement item = doc.CreateElement("item");
                item.SetAttribute("quantity", quantity);
                string tr = useTranslations ? Translated(translations, key) : null;
                if (tr != null)
                    SetValue(item, tr, key);
                else if (useTranslations && !translations.ContainsKey(key) && kept.ContainsKey(quantity))
                    item.InnerXml = kept[quantity];
                else
                    item.InnerXml = si.InnerXml;
                target.AppendChild(doc.CreateWhitespace("\n        "));
                target.AppendChild(item);
            }
            target.AppendChild(doc.CreateWhitespace("\n    "));
        }

        static string Translated(Dictionary<string, string> translations, string key)
        {
            string tr;
            return translations.TryGetValue(key, out tr) && !String.IsNullOrEmpty(tr) ? tr : null;
        }

        static XmlElement FindPlurals(XmlDocument doc, string name)
        {
            foreach (XmlElement el in doc.DocumentElement.SelectNodes("plurals"))
                if (el.GetAttribute("name") == name)
                    return el;
            return null;
        }

        static XmlElement AppendPlurals(XmlDocument doc, string name)
        {
            XmlElement el = doc.CreateElement("plurals");
            el.SetAttribute("name", name);
            XmlElement root = doc.DocumentElement;
            XmlNode tail = root.LastChild != null && root.LastChild.NodeType == XmlNodeType.Whitespace ? root.LastChild : null;
            root.InsertBefore(doc.CreateWhitespace("\n    "), tail);
            root.InsertBefore(el, tail);
            if (tail == null)
                root.AppendChild(doc.CreateWhitespace("\n"));
            return el;
        }

        static void RemoveWithIndent(XmlElement el)
        {
            XmlNode prev = el.PreviousSibling;
            if (prev != null && prev.NodeType == XmlNodeType.Whitespace)
                el.ParentNode.RemoveChild(prev);
            el.ParentNode.RemoveChild(el);
        }
    }
}
