using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    /// <summary>Search and replace in the translation table.</summary>
    public static class TextFind
    {
        /// <param name="wholeWords">a word inside a longer one doesn't count; a zero-width non-joiner ends a word</param>
        public static Regex Pattern(string find, bool wholeWords)
        {
            if (String.IsNullOrEmpty(find))
                return null;
            string p = Regex.Escape(find);
            if (wholeWords)
                p = @"(?<![\p{L}\p{M}\p{Nd}])" + p + @"(?![\p{L}\p{M}\p{Nd}])";
            return new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        // "\n", tags and placeholders belong to the app: words inside them are never touched.
        static readonly Regex Fixed = new Regex(@"<[^<>]*>|\\[nrt""'\\@?]|\\u[0-9a-fA-F]{4}|%(?:\d+\$)?[-#+0,(]*\d*(?:\.\d+)?[a-zA-Z]|&#?\w+;|\{\{?[^{}]*\}\}?");

        public static List<Match> Find(string text, Regex pattern)
        {
            if (pattern == null || String.IsNullOrEmpty(text))
                return new List<Match>();
            List<Match> found = pattern.Matches(text).Cast<Match>().ToList();
            if (found.Count == 0)
                return found;
            List<Match> kept = Fixed.Matches(text).Cast<Match>().ToList();
            return found.Where(m => !kept.Any(k => m.Index < k.Index + k.Length && k.Index < m.Index + m.Length)).ToList();
        }

        /// <param name="most">how many to replace from the start; the text is taken literally</param>
        public static string Replace(string text, Regex pattern, string with, int most, out int count)
        {
            List<Match> found = Find(text, pattern).Take(most).ToList();
            count = found.Count;
            for (int i = found.Count - 1; i >= 0; i--)
                text = text.Remove(found[i].Index, found[i].Length).Insert(found[i].Index, with);
            return text;
        }
    }
}
