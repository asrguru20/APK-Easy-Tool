using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    /// <summary>What a translated old version of an app gives to a freshly decompiled new version.</summary>
    public class TransferMatch
    {
        /// <summary>row name in the new version -> translation from the old one.</summary>
        public Dictionary<string, string> Values = new Dictionary<string, string>();
        /// <summary>Rows of Values that already have a different translation in the new version.</summary>
        public HashSet<string> Replaces = new HashSet<string>();
        public int SameName;  // same name and same original text (or name only, when the old original is unknown)
        public int SameText;  // renamed in the new version, found by its original text
        public int Changed;   // was translated, but the app changed the original text
        public int Missing;   // no translation in the old version (new texts mostly)
    }

    /// <summary>
    /// Brings the translation, icon, app name and package name of an edited old version over to a new one.
    /// Nothing here writes files: the edit window shows the result and saves it with its normal Save.
    /// </summary>
    public static class ProjectTransfer
    {
        static readonly Regex Spaces = new Regex(@"\s+");
        static readonly Regex ArabicScript = new Regex(@"[\u0600-\u06FF\uFB50-\uFDFF\uFE70-\uFEFE]");

        static string Norm(string s)
        {
            return Spaces.Replace(s ?? "", " ").Trim();
        }

        static bool Has(Dictionary<string, string> map, string key)
        {
            string v;
            return map.TryGetValue(key, out v) && !String.IsNullOrEmpty(v) && v.Trim() != "";
        }

        // Plural items only match items of the same quantity: "one" and "other" often share their original text.
        static string TextKey(string name, string original)
        {
            string quantity = name.StartsWith("plurals:", StringComparison.Ordinal) ? name.Substring(name.LastIndexOf(':')) : "";
            return quantity + "\n" + Norm(original);
        }

        /// <summary>
        /// True when the old version's default texts were replaced by the translation and no copy of the
        /// original was kept: its "originals" are then translations and can't be compared with the new version.
        /// </summary>
        public static bool OriginalsWereReplaced(Dictionary<string, string> oldOriginals, Dictionary<string, string> oldTranslations, bool arabicScript)
        {
            int replaced = 0, total = 0;
            foreach (var kv in oldOriginals)
            {
                string tr;
                bool same = oldTranslations.TryGetValue(kv.Key, out tr) && Norm(tr) == Norm(kv.Value);
                total++;
                if (same || (arabicScript && ArabicScript.IsMatch(kv.Value)))
                    replaced++;
            }
            return total > 0 && replaced * 2 > total;
        }

        /// <summary>Default texts that are visibly in the target language count as translations when res/values-xx lacks them.</summary>
        public static void AddTranslatedDefaults(Dictionary<string, string> oldOriginals, Dictionary<string, string> oldTranslations)
        {
            foreach (var kv in oldOriginals)
                if (!Has(oldTranslations, kv.Key) && ArabicScript.IsMatch(kv.Value))
                    oldTranslations[kv.Key] = kv.Value;
        }

        /// <param name="originalsReplaced">see OriginalsWereReplaced: match by name, guarded by samePlaceholders.</param>
        /// <param name="samePlaceholders">(new original, translation) -> the format specifiers agree.</param>
        public static TransferMatch Match(Dictionary<string, string> oldOriginals, Dictionary<string, string> oldTranslations,
            Dictionary<string, string> newOriginals, Dictionary<string, string> newTranslations,
            bool originalsReplaced, Func<string, string, bool> samePlaceholders)
        {
            // original text -> its translation; null when the same text was translated in different ways.
            var byText = new Dictionary<string, string>();
            foreach (var kv in oldOriginals)
            {
                if (!Has(oldTranslations, kv.Key))
                    continue;
                string key = TextKey(kv.Key, kv.Value), tr = oldTranslations[kv.Key], seen;
                if (!byText.TryGetValue(key, out seen))
                    byText[key] = tr;
                else if (seen != null && Norm(seen) != Norm(tr))
                    byText[key] = null;
            }

            var result = new TransferMatch();
            foreach (var row in newOriginals)
            {
                string name = row.Key, old, value;
                bool translated = Has(oldTranslations, name);
                bool hasOwn = Has(newTranslations, name);
                if (translated && (originalsReplaced
                        ? samePlaceholders(row.Value, oldTranslations[name])
                        : oldOriginals.TryGetValue(name, out old) && Norm(old) == Norm(row.Value)))
                {
                    value = oldTranslations[name];
                    result.SameName++;
                    if (hasOwn && Norm(newTranslations[name]) != Norm(value))
                        result.Replaces.Add(name);
                }
                else if (hasOwn)
                    continue; // the app's own translation of a new or changed text is newer than ours
                else if (byText.TryGetValue(TextKey(name, row.Value), out value) && value != null)
                    result.SameText++;
                else
                {
                    if (translated)
                        result.Changed++;
                    else
                        result.Missing++;
                    continue;
                }
                result.Values[name] = value;
            }
            return result;
        }

        /// <summary>The icon this tool put into the old version, or null when its icon was never changed.</summary>
        public static string ChangedIcon(string projectDir)
        {
            string manifest = File.ReadAllText(Path.Combine(projectDir, "AndroidManifest.xml"), Encoding.UTF8);
            if (!Regex.IsMatch(manifest, @"<application\b[^>]*android:icon=""@mipmap/aet_icon"""))
                return null;
            foreach (string density in new[] { "xxxhdpi", "xxhdpi", "xhdpi", "hdpi", "mdpi" })
                foreach (string dir in new[] { "mipmap-" + density, "mipmap-" + density + "-v4" })
                {
                    string f = Path.Combine(projectDir, "res", dir, "aet_icon.png");
                    if (File.Exists(f))
                        return f;
                }
            return null;
        }

        /// <summary>A renamed app still has the class names of the original package in its manifest.</summary>
        public static bool WasRenamedFrom(string oldProjectDir, string newPackage)
        {
            string manifest = File.ReadAllText(Path.Combine(oldProjectDir, "AndroidManifest.xml"), Encoding.UTF8);
            return newPackage != "" && manifest.Contains("\"" + newPackage + ".");
        }
    }
}
