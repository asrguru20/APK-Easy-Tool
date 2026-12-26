using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace APKEasyTool
{
    // Lists of texts (menus, settings choices) in res/values/arrays.xml, one row per item. See StringArrays.
    public partial class TranslateForm
    {
        const string ArraysBackupFileName = "aet_arrays_original.xml";

        string DefaultArraysPath { get { return Path.Combine(projectDir, "res", "values", "arrays.xml"); } }
        string ArraysBackupPath { get { return Path.Combine(projectDir, ArraysBackupFileName); } }
        string TargetArraysPath { get { return Path.Combine(projectDir, "res", "values-" + loadedLang, "arrays.xml"); } }
        string ArraysOriginalPath { get { return File.Exists(ArraysBackupPath) ? ArraysBackupPath : DefaultArraysPath; } }

        static Dictionary<string, string> ReadArrays(string dir, string originalFile)
        {
            return StringArrays.ReadOriginals(originalFile, StringArrays.SettingValues(dir), IsTechnical);
        }

        // Adds a row for every list item; returns the originals.
        Dictionary<string, string> AddArrayRows()
        {
            var originals = ReadArrays(projectDir, ArraysOriginalPath);
            var existing = StringArrays.ReadTranslations(TargetArraysPath, ArraysOriginalPath);
            foreach (var kv in originals)
            {
                if (kv.Value.Contains("&lt;"))
                    literalTagNames.Add(kv.Key);
                string tr;
                existing.TryGetValue(kv.Key, out tr);
                table.Rows.Add(kv.Key, ToDisplay(kv.Value), tr == null ? "" : ToDisplay(tr), "");
            }
            return originals;
        }

        void WriteTargetArrays(Dictionary<string, string> translations)
        {
            if (translations.Count == 0 || !File.Exists(ArraysOriginalPath))
                return;
            XmlDocument doc = LoadOrCreate(TargetArraysPath);
            if (!StringArrays.WriteTarget(doc, LoadOrCreate(ArraysOriginalPath), translations, SetValue) && !File.Exists(TargetArraysPath))
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(TargetArraysPath));
            SaveXml(doc, TargetArraysPath);
        }

        // res/values/arrays.xml: translated when "every device" is on, otherwise the original back from the backup.
        void WriteDefaultArrays(Dictionary<string, string> translations, bool useTranslations)
        {
            if (!File.Exists(DefaultArraysPath) || (translations.Count == 0 && !File.Exists(ArraysBackupPath)))
                return;
            if (!File.Exists(ArraysBackupPath))
                File.Copy(DefaultArraysPath, ArraysBackupPath);
            XmlDocument source = LoadOrCreate(ArraysBackupPath), doc = LoadOrCreate(DefaultArraysPath);
            var names = new HashSet<string>(translations.Keys.Select(StringArrays.NameOf));
            foreach (XmlElement from in StringArrays.Arrays(source).ToList())
            {
                XmlElement to = StringArrays.Find(doc, from.GetAttribute("name"));
                if (to != null && names.Contains(from.GetAttribute("name")))
                    StringArrays.Fill(to, from, useTranslations ? translations : null, SetValue);
            }
            SaveXml(doc, DefaultArraysPath);
            if (!useTranslations)
                File.Delete(ArraysBackupPath); // default lists are back to the original
        }
    }
}
