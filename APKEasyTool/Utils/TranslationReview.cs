using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    public class ReviewIssue
    {
        public string Name = "", Problem = "";
        public int Weight; // 0 = can crash or look broken ... 3 = worth a look
    }

    /// <summary>Finds translations that are broken, unfinished, too long or inconsistent. Only reports, never changes.</summary>
    public static class TranslationReview
    {
        static readonly Regex Shape = new Regex(@"<[^>]*>|\{\{[^}]*\}\}|\{[^{}]*\}|%(?:\d+\$)?[\-#+ 0,(]*\d*(?:\.\d+)?[A-Za-z]|\\[nrt]|\\u[0-9a-fA-F]{4}|&\w+;");
        static readonly Regex Notes = new Regex(@"</?xliff:g\b[^>]*>"); // for translators only, the app never sees them
        static readonly Regex Url = new Regex(@"\S+://\S+|\S+@\S+\.\w+");
        static readonly Regex ArabicLetter = new Regex(@"[\u0620-\u064A\u066E-\u06D3\u06FA-\u06FF]");
        static readonly Regex LatinWord = new Regex(@"[A-Za-z]{2,}");
        static readonly Regex Number = new Regex(@"\d+");
        static readonly string[] ArabicScript = { "fa", "ar", "ur", "ckb", "ps", "sd" };

        /// <param name="rows">name, original, translation</param>
        public static List<ReviewIssue> Check(IEnumerable<string[]> rows, string lang)
        {
            string language = (lang ?? "").Split('-')[0].ToLowerInvariant();
            bool arabic = ArabicScript.Contains(language);
            var list = rows.Where(r => !String.IsNullOrWhiteSpace(r[2])).ToList();
            var issues = new List<ReviewIssue>();

            // Same original, different translations. The most used one is taken as the right one.
            var usual = new Dictionary<string, string>();
            foreach (var g in list.Where(r => !r[0].StartsWith("plurals:") && Plain(r[1]).Length > 1).GroupBy(r => Norm(r[1])))
            {
                var forms = g.GroupBy(r => Norm(r[2])).OrderByDescending(f => f.Count()).ToList();
                if (forms.Count > 1)
                    usual[g.Key] = forms[0].First()[2].Trim();
            }

            foreach (string[] r in list)
            {
                string name = r[0], original = r[1] ?? "", text = r[2], why, other;
                string from = Plain(original), to = Plain(text);
                if (!StringShape.Validate(Notes.Replace(original, ""), Notes.Replace(text, ""), out why))
                    Add(issues, name, 0, "Broken: " + why);
                else if (text.Contains("[["))
                    Add(issues, name, 0, "Leftover marker [[...]]");
                // A sentence, not a font name, file or reference (sans-serif, @string/ok) or a text that already is in the language.
                bool sentence = LatinWord.Matches(from).Count >= 2 && from.Contains(" ") && !(arabic && ArabicLetter.IsMatch(original));
                if (sentence && Norm(original) == Norm(text))
                    Add(issues, name, 1, "Not translated");
                else if (arabic && sentence && to != "" && !ArabicLetter.IsMatch(text) && LatinWord.IsMatch(to))
                    Add(issues, name, 1, "No " + (language == "fa" ? "Persian" : "translated") + " letters in it");
                if (language == "fa" && HasArabicForms(text))
                    Add(issues, name, 2, "Arabic yeh or kaf instead of the Persian letters");
                if (!SameNumbers(from, to))
                    Add(issues, name, 1, "Other numbers than the original");
                // Short texts sit on buttons and tabs, where there is no room to grow.
                if (from.Length > 0 && from.Length <= 30 && to.Length >= from.Length + 10 && to.Length > from.Length * 1.8)
                    Add(issues, name, 2, "Much longer than the original (" + to.Length + " / " + from.Length + "): may be cut off");
                if (usual.TryGetValue(Norm(original), out other) && Norm(other) != Norm(text))
                    Add(issues, name, 3, "Elsewhere translated as: " + other);
            }
            return issues.OrderBy(i => i.Weight).ToList();
        }

        static void Add(List<ReviewIssue> issues, string name, int weight, string problem)
        {
            issues.Add(new ReviewIssue { Name = name, Weight = weight, Problem = problem });
        }

        public static bool HasArabicForms(string s)
        {
            return s.IndexOf('\u064A') >= 0 || s.IndexOf('\u0643') >= 0 || s.IndexOf('\u0649') >= 0;
        }

        /// <summary>ي and ى become ی, ك becomes ک.</summary>
        public static string FixPersianLetters(string s)
        {
            return s.Replace('\u064A', '\u06CC').Replace('\u0649', '\u06CC').Replace('\u0643', '\u06A9');
        }

        // What the user reads: without tags, placeholders and escapes.
        static string Plain(string s)
        {
            return Regex.Replace(Shape.Replace(Url.Replace(s ?? "", " "), " "), @"\s+", " ").Trim();
        }

        static string Norm(string s)
        {
            return Regex.Replace(s ?? "", @"\s+", " ").Trim().ToLowerInvariant();
        }

        // Only a number that vanished or changed counts; "One" -> "1" and words for numbers are fine.
        static bool SameNumbers(string original, string translation)
        {
            var have = Digits(translation);
            var missing = Digits(original).Where(n => !have.Contains(n)).ToList();
            return missing.Count == 0 || have.Count == 0;
        }

        static List<string> Digits(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
                sb.Append(c >= '\u06F0' && c <= '\u06F9' ? (char)('0' + c - '\u06F0') : c >= '\u0660' && c <= '\u0669' ? (char)('0' + c - '\u0660') : c);
            // 1,000 and 1٬000 are the same number
            string plain = Regex.Replace(sb.ToString(), @"(?<=\d)[,٬](?=\d{3})", "");
            return Number.Matches(plain).Cast<Match>().Select(m => m.Value).ToList();
        }
    }
}
