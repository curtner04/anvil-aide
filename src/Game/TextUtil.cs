using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>Small helpers shared by the readers for turning noisy OCR lines into values.</summary>
    public static class TextUtil
    {
        /// <summary>
        /// Finds a game timer inside a line that may start with icon junk ("g 3h 55m", "@ 17h 55m"): tries the whole text, then
        /// drops leading words until the rest parses. Returns false when no tail parses.
        /// </summary>
        public static bool TryFindDuration(string text, out TimeSpan duration)
        {
            duration = TimeSpan.Zero;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string[] words = text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int start = 0; start < words.Length; start++)
            {
                string tail = string.Join(" ", words, start, words.Length - start);
                if (Parse.TryDuration(tail, out duration)) return true;
            }
            // A junk glyph glued to the first number ("g3h 55m"): strip leading non-alphanumerics and letters before the first digit.
            Match m = Regex.Match(text, @"\d");
            if (m.Success && m.Index > 0 && Parse.TryDuration(text.Substring(m.Index), out duration)) return true;
            duration = TimeSpan.Zero;
            return false;
        }

        /// <summary>The first amount ("20696", "1.43k", "24.1k") found in a line, ignoring icon junk around it.</summary>
        public static bool TryFindAmount(string text, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            foreach (Match m in Regex.Matches(text, @"\d[\d,]*(?:\.\d+)?\s?[kmbtq]?(?![A-Za-z])", RegexOptions.IgnoreCase))
                if (Parse.TryAmount(m.Value.Replace(" ", ""), out value)) return true;
            return false;
        }

        /// <summary>All amounts in a line, in order.</summary>
        public static List<double> FindAmounts(string text)
        {
            var list = new List<double>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            foreach (Match m in Regex.Matches(text, @"\d[\d,]*(?:\.\d+)?[kmbtq]?(?![A-Za-z0-9])", RegexOptions.IgnoreCase))
            {
                double v;
                if (Parse.TryAmount(m.Value, out v)) list.Add(v);
            }
            return list;
        }

        /// <summary>
        /// Reads a counter such as "4/5" or "0/2". Windows OCR reads the slash as the digit 1 ("415", "012") and sometimes adds an icon
        /// glyph in front, so a 3-digit run whose middle digit is 1 is accepted as "a/b" when a &lt;= b and both are single digits.
        /// <paramref name="repaired"/> says whether that repair was needed.
        /// </summary>
        public static bool TryFindCounter(string text, out int numerator, out int denominator, out bool repaired)
        {
            numerator = denominator = 0; repaired = false;
            if (string.IsNullOrWhiteSpace(text)) return false;
            Match direct = Regex.Match(text, @"(\d{1,3})\s*[/\\]\s*(\d{1,3})");
            if (direct.Success)
            {
                int a = int.Parse(direct.Groups[1].Value, CultureInfo.InvariantCulture), b = int.Parse(direct.Groups[2].Value, CultureInfo.InvariantCulture);
                if (b > 0) { numerator = a; denominator = b; return true; }
            }
            // The last three digits of the line: a, a slash read as 1, b.
            MatchCollection runs = Regex.Matches(Normalise(text), @"\d+");
            if (runs.Count == 0) return false;
            string digits = runs[runs.Count - 1].Value;
            if (digits.Length >= 3)
            {
                string tail = digits.Substring(digits.Length - 3);
                int a = tail[0] - '0', mid = tail[1] - '0', b = tail[2] - '0';
                if (mid == 1 && b > 0 && a <= b) { numerator = a; denominator = b; repaired = true; return true; }
            }
            return false;
        }

        static string Normalise(string s)
        {
            return s.Replace('O', '0').Replace('o', '0').Replace('l', '1').Replace('I', '1').Replace('|', '1');
        }

        /// <summary>The percent sign comes back as "0/0" or "/0" ("+76.30/0 Lifesteal" for "+76.3% Lifesteal"): restores it.</summary>
        public static string FixPercent(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('%') >= 0) return text;
            return Regex.Replace(text, @"(?<=\d)0/0(?=\s|$)", "%");
        }

        /// <summary>
        /// A percentage such as "28.4%", "50.9% (1d 17h)" or the garbled "6.2,10/0". Returns false when no percentage can be read.
        /// </summary>
        public static bool TryPercent(string text, out double percent)
        {
            percent = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text;
            int bracket = s.IndexOf('(');
            if (bracket >= 0) s = s.Substring(0, bracket);
            s = FixPercent(s.Trim());
            s = Regex.Replace(s, @"(\d\.\d+),(\d)", "$1$2");   // "6.2,1%": a stray comma inside the decimals
            Match m = Regex.Match(s, @"(\d{1,3}(?:[.,]\d{1,3})?)\s*%");
            if (!m.Success) return false;
            string number = m.Groups[1].Value.Replace(',', '.');
            // "6.2,1" has lost its decimal digit to a stray comma: keep the digits before and after
            if (number.Count(c => c == '.') > 1) return false;
            return double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out percent);
        }

        /// <summary>
        /// A rate such as "1.12/s" or "1.09/m"; the slash reads as 1 ("1.121s"). Returns the value as shown and its unit (s, m or h).
        /// </summary>
        public static bool TryRate(string text, out double value, out char unit)
        {
            value = 0; unit = ' ';
            if (string.IsNullOrWhiteSpace(text)) return false;
            Match m = Regex.Match(text, @"(\d+(?:\.\d+)?)\s*[/\\]\s*([smh])\b", RegexOptions.IgnoreCase);
            if (!m.Success) m = Regex.Match(text, @"(\d+\.\d+)[1lI|]([smh])\b", RegexOptions.IgnoreCase);
            if (!m.Success) return false;
            if (!double.TryParse(m.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)) return false;
            unit = char.ToLowerInvariant(m.Groups[2].Value[0]);
            return true;
        }

        /// <summary>The canonical stat name and percentage of the first stat line inside <paramref name="text"/>, or false.</summary>
        public static bool TryStat(string text, out string stat, out double pct)
        {
            if (Parse.TryStatLine(text, out stat, out pct)) return true;
            string fixedText = FixPercent(text);
            if (!ReferenceEquals(fixedText, text) && Parse.TryStatLine(fixedText, out stat, out pct)) return true;
            // An icon glyph or stray punctuation in front: retry from the first sign or digit.
            Match m = Regex.Match(text ?? "", @"[+\-−–]?\s*\d");
            if (m.Success && m.Index > 0 && Parse.TryStatLine(text.Substring(m.Index), out stat, out pct)) return true;
            stat = null; pct = 0;
            return false;
        }
    }
}
