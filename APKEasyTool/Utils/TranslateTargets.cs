using System.IO;

namespace APKEasyTool
{
    /// <summary>
    /// Where a translation is written. "Add a language" only creates res/values-xx (the original language
    /// stays the default); "replace the app's own texts" also writes res/values, which is intentional and
    /// is what makes a Persian-only build show Persian on every phone.
    /// </summary>
    public static class TranslateTargets
    {
        public static string StringsFile(string projectDir, string lang)
        {
            return Path.Combine(projectDir, "res", "values-" + lang, "strings.xml");
        }

        public static string PluralsFile(string projectDir, string lang)
        {
            return Path.Combine(projectDir, "res", "values-" + lang, "plurals.xml");
        }

        public static string DefaultStringsFile(string projectDir)
        {
            return Path.Combine(projectDir, "res", "values", "strings.xml");
        }

        public static string DefaultPluralsFile(string projectDir)
        {
            return Path.Combine(projectDir, "res", "values", "plurals.xml");
        }

        /// <summary>res/values is rewritten when the mode says so, when the app label changes, or to undo an earlier run.</summary>
        public static bool WritesDefault(bool replaceAppTexts, bool renameAppLabel, bool hasBackup)
        {
            return replaceAppTexts || renameAppLabel || hasBackup;
        }
    }
}
