using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    /// <summary>A text with its tags and placeholders swapped for [[0]], [[1]] ... markers.</summary>
    public class ProtectedText
    {
        public string Masked = "";
        public List<string> Tokens = new List<string>();
    }

    /// <summary>
    /// Keeps the structure of an Android string away from the translator: tags and their attributes
    /// (&lt;annotation font="dynamic"&gt;, &lt;b&gt;, &lt;xliff:g id="x"&gt;), format specifiers (%s, %d, %1$s)
    /// and backslash escapes (\n, \', \") are replaced by unique markers before the text is sent, and put
    /// back afterwards. Validate() checks that a translation kept every tag, attribute and placeholder.
    /// </summary>
    public static class StringShape
    {
        // One tag, one format specifier, or one backslash escape, in the order they appear.
        static readonly Regex Piece = new Regex(
            @"(?<tag></?[A-Za-z][\w:.\-]*(?:\s+(?:[^<>""']|""[^""]*""|'[^']*')*)?/?>)" +
            @"|(?<ph>%(?:\d+\$)?[\-#+ 0,(]*\d*(?:\.\d+)?[A-Za-z])" +
            @"|(?<esc>\\[nrt'""@?\\])", RegexOptions.Compiled);

        static readonly Regex Marker = new Regex(@"\[\[(\d+)\]\]", RegexOptions.Compiled);
        static readonly Regex Space = new Regex(@"\s+", RegexOptions.Compiled);

        class Pieces
        {
            public readonly List<string> Tags = new List<string>();
            public readonly List<string> Placeholders = new List<string>();
            public readonly List<string> Escapes = new List<string>();
        }

        static Pieces Split(string text)
        {
            var p = new Pieces();
            foreach (Match m in Piece.Matches(text ?? ""))
            {
                if (m.Groups["tag"].Success)
                    p.Tags.Add(NormalizeTag(m.Value));
                else if (m.Groups["ph"].Success)
                    p.Placeholders.Add(m.Value);
                else if (m.Value != "\\'" && m.Value != "\\\"")
                    p.Escapes.Add(m.Value); // quotes are escaped again on every save, so they may differ freely
            }
            return p;
        }

        // Attribute order and spacing are not the translator's business: compare what the tag means.
        static string NormalizeTag(string tag)
        {
            tag = Space.Replace(tag.Trim(), " ");
            tag = tag.Replace("\" ", "\"").Replace(" \"", "\"");
            return tag;
        }

        /// <summary>Replace tags, placeholders and escapes with [[n]] markers.</summary>
        public static ProtectedText Protect(string text)
        {
            var result = new ProtectedText();
            text = text ?? "";
            var sb = new StringBuilder();
            int pos = 0, n = 0;
            foreach (Match m in Piece.Matches(text))
            {
                sb.Append(text, pos, m.Index - pos);
                result.Tokens.Add(m.Value);
                sb.Append("[[").Append(n++).Append("]]");
                pos = m.Index + m.Length;
            }
            sb.Append(text, pos, text.Length - pos);
            result.Masked = sb.ToString();
            return result;
        }

        /// <summary>Put the protected pieces back. Fails when a marker was dropped, doubled or invented.</summary>
        public static bool TryRestore(string masked, IList<string> tokens, out string text, out string reason)
        {
            text = null;
            reason = null;
            masked = masked ?? "";
            for (int i = 0; i < tokens.Count; i++)
            {
                int count = CountMarker(masked, i);
                if (count == 0)
                {
                    reason = "lost " + Describe(tokens[i]);
                    return false;
                }
                if (count > 1)
                {
                    reason = "doubled " + Describe(tokens[i]);
                    return false;
                }
            }
            foreach (Match m in Marker.Matches(masked))
            {
                int index;
                if (!Int32.TryParse(m.Groups[1].Value, out index) || index < 0 || index >= tokens.Count)
                {
                    reason = "invented marker " + m.Value;
                    return false;
                }
            }
            text = Marker.Replace(masked, m => tokens[Int32.Parse(m.Groups[1].Value)]);
            if (text.IndexOf("[[", StringComparison.Ordinal) >= 0)
            {
                reason = "leftover marker";
                text = null;
                return false;
            }
            return true;
        }

        static int CountMarker(string s, int index)
        {
            string needle = "[[" + index + "]]";
            int count = 0, at = s.IndexOf(needle, StringComparison.Ordinal);
            while (at >= 0)
            {
                count++;
                at = s.IndexOf(needle, at + needle.Length, StringComparison.Ordinal);
            }
            return count;
        }

        static string Describe(string piece)
        {
            if (piece.Length > 0 && piece[0] == '<')
                return "tag " + piece;
            if (piece.Length > 0 && piece[0] == '%')
                return "placeholder " + piece;
            return "escape " + piece;
        }

        /// <summary>
        /// True when the translation kept every tag (same order, same attributes), every placeholder
        /// (same count, kind, index and effective order) and every escape of the source.
        /// </summary>
        public static bool Validate(string source, string translation, out string reason)
        {
            reason = null;
            if (translation == null || translation.Trim().Length == 0)
            {
                reason = "empty translation";
                return false;
            }
            var a = Split(source);
            var b = Split(translation);

            string tagProblem, ignored;
            if (!SameSequence(a.Tags, b.Tags, "tag", out tagProblem))
            {
                reason = tagProblem;
                return false;
            }
            // Some originals have a lone <br> or <Image>: then the translation may have it too.
            if (!Balanced(b.Tags, out tagProblem) && Balanced(a.Tags, out ignored))
            {
                reason = tagProblem;
                return false;
            }
            if (a.Placeholders.Count != b.Placeholders.Count)
            {
                reason = "placeholders changed (" + String.Join(" ", a.Placeholders.ToArray()) + " -> " +
                    String.Join(" ", b.Placeholders.ToArray()) + ")";
                return false;
            }
            // Numbered ones (%1$s ... %2$s) may change places: other languages have another word order.
            if (a.Placeholders.TrueForAll(x => x.Contains("$")) && b.Placeholders.TrueForAll(x => x.Contains("$")))
            {
                a.Placeholders.Sort(StringComparer.Ordinal);
                b.Placeholders.Sort(StringComparer.Ordinal);
            }
            for (int i = 0; i < a.Placeholders.Count; i++)
            {
                if (!String.Equals(a.Placeholders[i], b.Placeholders[i], StringComparison.Ordinal))
                {
                    reason = "placeholder " + a.Placeholders[i] + " became " + b.Placeholders[i] + " (or moved)";
                    return false;
                }
            }
            if (!SameSet(a.Escapes, b.Escapes, "escape", out tagProblem))
            {
                reason = tagProblem;
                return false;
            }
            return true;
        }

        static bool SameSequence(List<string> expected, List<string> actual, string kind, out string problem)
        {
            problem = null;
            if (expected.Count == actual.Count)
            {
                for (int i = 0; i < expected.Count; i++)
                {
                    if (String.Equals(expected[i], actual[i], StringComparison.Ordinal))
                        continue;
                    problem = kind + (expected.Count == 1 ? "" : " #" + (i + 1)) + " changed: " + expected[i] + " -> " + actual[i];
                    return false;
                }
                return true;
            }
            for (int i = 0; i < expected.Count; i++)
            {
                bool found = actual.Contains(expected[i]);
                if (!found)
                {
                    problem = kind + " " + expected[i] + " is missing";
                    return false;
                }
            }
            foreach (string extra in actual)
            {
                bool wasThere = false;
                foreach (string e in expected)
                    if (String.Equals(e, extra, StringComparison.Ordinal))
                        wasThere = true;
                if (!wasThere)
                {
                    problem = kind + " " + extra + " was added";
                    return false;
                }
            }
            problem = kind + " count changed (" + expected.Count + " -> " + actual.Count + ")";
            return false;
        }

        static bool SameSet(List<string> expected, List<string> actual, string kind, out string problem)
        {
            problem = null;
            foreach (string e in expected)
                if (!actual.Contains(e))
                {
                    problem = kind + " " + e + " is missing";
                    return false;
                }
            foreach (string extra in actual)
                if (!expected.Contains(extra))
                {
                    problem = kind + " " + extra + " was added";
                    return false;
                }
            return true;
        }

        // Every opened tag must be closed in the right order.
        static bool Balanced(List<string> tags, out string problem)
        {
            problem = null;
            var stack = new Stack<string>();
            foreach (string tag in tags)
            {
                if (tag.StartsWith("</", StringComparison.Ordinal))
                {
                    string name = TagName(tag);
                    if (stack.Count == 0 || stack.Peek() != name)
                    {
                        problem = "tag " + tag + " does not close the previous tag";
                        return false;
                    }
                    stack.Pop();
                }
                else if (tag.StartsWith("<?", StringComparison.Ordinal) || tag.EndsWith("/>", StringComparison.Ordinal))
                    continue;
                else
                    stack.Push(TagName(tag));
            }
            if (stack.Count > 0)
            {
                problem = "tag <" + stack.Peek() + "> is never closed";
                return false;
            }
            return true;
        }

        static string TagName(string tag)
        {
            int i = tag.StartsWith("</", StringComparison.Ordinal) ? 2 : 1;
            int start = i;
            while (i < tag.Length && (Char.IsLetterOrDigit(tag[i]) || tag[i] == ':' || tag[i] == '.' || tag[i] == '-' || tag[i] == '_'))
                i++;
            return tag.Substring(start, i - start).ToLowerInvariant();
        }
    }
}
