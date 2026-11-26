using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AnvilAide.Vision
{
    /// <summary>
    /// Turns OCR text into numbers. Every parser returns false rather than guessing: a misread number
    /// (a "1.2m" read as "12m", a "Bh 30m" timer read as 30 minutes) is worse than no number.
    /// Known OCR confusions are repaired first: l / I / | for 1, o / O for 0, b for h.
    /// </summary>
    public static class Parse
    {
        /// <summary>The stat labels the game shows on profile screens, spelled as the game spells them.</summary>
        public static readonly string[] StatNames =
        {
            "Critical Chance", "Critical Damage", "Double Chance", "Damage", "Melee Damage", "Ranged Damage",
            "Attack Speed", "Health", "Health Regen", "Lifesteal", "Block Chance", "Skill Damage", "Skill Cooldown"
        };

        // Alternative spellings and obsolete labels mapped to the canonical name (keys are letters only, lower case).
        static readonly Dictionary<string, string> StatAliases = new Dictionary<string, string>
        {
            { "critchance", "Critical Chance" }, { "critdamage", "Critical Damage" }, { "critmulti", "Critical Damage" },
            { "doubledamagechance", "Double Chance" }, { "healthregeneration", "Health Regen" },
            { "lifesteal", "Lifesteal" }, { "skillcooldownreduction", "Skill Cooldown" }
        };

        // ---------------------------------------------------------------- amounts

        static readonly Regex AmountPattern = new Regex(
            @"^\+?(\d{1,3}(?:,\d{3})+|\d+)(?:\.(\d+))?\s*([kmbtq])?(?:\s*/\s*([smh]))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Reads game numbers: "14.2m", "396k", "1.57b", "20696", "1,234", and rates such as "1.12/s"
        /// (the rate's number is returned; the unit is dropped, see <see cref="TryRatePerSecond"/>).
        /// Suffixes: k = 1e3, m = 1e6, b = 1e9, t = 1e12, q = 1e15.
        /// </summary>
        public static bool TryAmount(string text, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = FixDigits(text.Trim());
            Match m = AmountPattern.Match(s);
            if (!m.Success) return false;
            decimal number;
            string digits = m.Groups[1].Value.Replace(",", "") + (m.Groups[2].Success ? "." + m.Groups[2].Value : "");
            if (!decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number)) return false;
            decimal scale = 1m;
            if (m.Groups[3].Success)
            {
                switch (char.ToLowerInvariant(m.Groups[3].Value[0]))
                {
                    case 'k': scale = 1000m; break;
                    case 'm': scale = 1000000m; break;
                    case 'b': scale = 1000000000m; break;
                    case 't': scale = 1000000000000m; break;
                    case 'q': scale = 1000000000000000m; break;
                }
            }
            try { value = (double)(number * scale); }
            catch (OverflowException) { return false; }
            return true;
        }

        /// <summary>Reads a per-time rate ("1.12/s", "1.09/m", "40/h") and returns it per second.</summary>
        public static bool TryRatePerSecond(string text, out double perSecond)
        {
            perSecond = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = FixDigits(text.Trim());
            Match m = AmountPattern.Match(s);
            if (!m.Success || !m.Groups[4].Success) return false;
            double amount;
            if (!TryAmount(s, out amount)) return false;
            switch (char.ToLowerInvariant(m.Groups[4].Value[0]))
            {
                case 's': perSecond = amount; break;
                case 'm': perSecond = amount / 60.0; break;
                default: perSecond = amount / 3600.0; break;
            }
            return true;
        }

        // ---------------------------------------------------------------- durations

        static readonly Regex DurationPattern = new Regex(
            @"^(?:(\d{1,9})\s*d)?\s*(?:(\d{1,9})\s*h)?\s*(?:(\d{1,9})\s*m)?\s*(?:(\d{1,9})\s*s)?$",   // at most 9 digits: the numbers always fit in a long
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex ClockPattern = new Regex(@"^(?:(\d{1,6}):)?(\d{1,2}):(\d{2})$", RegexOptions.CultureInvariant);

        /// <summary>
        /// Reads a game timer: "1d 17h", "17h 55m", "39m 9s", "42s", "1d17h", "1:02:03". The timer may sit in
        /// brackets after a percentage ("50.9% (1d 17h)") or after a label ("Collection time: 21m 18s").
        /// Impossible combinations (such as "5h 75m"), partial reads (such as "Bh 30m") and decimals ("1.5m") are rejected.
        /// Never throws, whatever the text.
        /// </summary>
        public static bool TryDuration(string text, out TimeSpan duration)
        {
            duration = TimeSpan.Zero;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Replace((char)0xA0, ' ').Trim();   // non-breaking space

            // "50.9% (ld 17h)": the timer is whatever sits in the last pair of brackets.
            int open = s.LastIndexOfAny(new[] { '(', '[' });
            if (open >= 0) s = s.Substring(open + 1);
            else
            {
                int colon = s.LastIndexOf(": ", StringComparison.Ordinal);
                if (colon >= 0) s = s.Substring(colon + 2);
            }
            s = s.Trim(' ', '(', ')', '[', ']');
            if (s.Length == 0) return false;
            // OCR sometimes inserts a comma inside a number ("1,7h" for "17h", seen on real captures). A dot is NOT
            // repaired: "1.5m" is a decimal amount, not a timer, and must not turn into 15 minutes.
            s = Regex.Replace(s, @"(?<=\d),(?=\d)", "");
            s = FixDuration(s);

            Match clock = ClockPattern.Match(s);
            if (clock.Success)
            {
                int h = clock.Groups[1].Success ? int.Parse(clock.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
                int mm = int.Parse(clock.Groups[2].Value, CultureInfo.InvariantCulture);
                int ss = int.Parse(clock.Groups[3].Value, CultureInfo.InvariantCulture);
                if (ss > 59 || (clock.Groups[1].Success && mm > 59)) return false;
                duration = new TimeSpan(h, mm, ss);
                return true;
            }

            Match m = DurationPattern.Match(s);
            if (!m.Success || (!m.Groups[1].Success && !m.Groups[2].Success && !m.Groups[3].Success && !m.Groups[4].Success)) return false;
            long d = Group(m, 1), hr = Group(m, 2), min = Group(m, 3), sec = Group(m, 4);
            if (d > 3650 || hr > 100000 || min > 10000000 || sec > 100000000) return false;
            // A unit below a larger one must be a proper remainder: "1d 30h", "5h 75m" and "2m 90s" are misreads.
            bool larger = m.Groups[1].Success;
            if (m.Groups[2].Success) { if (larger && hr > 23) return false; larger = true; }
            if (m.Groups[3].Success) { if (larger && min > 59) return false; larger = true; }
            if (m.Groups[4].Success && larger && sec > 59) return false;
            duration = new TimeSpan((int)d, 0, 0, 0) + TimeSpan.FromHours(hr) + TimeSpan.FromMinutes(min) + TimeSpan.FromSeconds(sec);
            return true;
        }

        static long Group(Match m, int index)
        {
            return m.Groups[index].Success ? long.Parse(m.Groups[index].Value, CultureInfo.InvariantCulture) : 0;
        }

        /// <summary>Repairs duration OCR: l/I/| to 1 (also before a unit letter), o/O to 0 next to digits, b to h after a number.</summary>
        static string FixDuration(string s)
        {
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                char prev = sb.Length > 0 ? sb[sb.Length - 1] : '\0';
                char next = i + 1 < s.Length ? s[i + 1] : '\0';
                bool digitNear = char.IsDigit(prev) || char.IsDigit(next);
                bool unitNext = next == 'd' || next == 'h' || next == 'm' || next == 's';
                bool tokenStart = sb.Length == 0 || prev == ' ';
                if ((c == 'l' || c == 'I' || c == '|') && (digitNear || (unitNext && tokenStart))) c = '1';
                else if ((c == 'o' || c == 'O') && digitNear) c = '0';
                else if ((c == 'b' || c == 'B') && char.IsDigit(prev) && (next == '\0' || next == ' ' || char.IsDigit(next))) c = 'h';
                sb.Append(c);
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- stat lines

        static readonly Regex StatPattern = new Regex(
            @"^\s*([+\-" + (char)0x2212 + (char)0x2013 + @"]?)\s*(\d{1,3}(?:,\d{3})+|\d+)(?:\.(\d+))?\s*%\s*(.+?)\s*$",   // sign: plus, hyphen, minus sign U+2212, en dash U+2013
            RegexOptions.CultureInvariant);

        /// <summary>
        /// Reads a profile stat line: "+278% Critical Damage", "-6.49% Skill Cooldown". The percentage is returned
        /// as written (278, not 2.78) and the label is matched to <see cref="StatNames"/> (tolerating small OCR slips).
        /// Unknown labels are rejected so a new or garbled stat is never mistaken for a known one.
        /// </summary>
        public static bool TryStatLine(string text, out string stat, out double pct)
        {
            stat = null; pct = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            // Only O/l/I inside the number are repaired. A misread sign or digit is never guessed: it would change the value.
            Match m = StatPattern.Match(FixStatNumber(s));
            if (!m.Success) return false;
            string name = MatchStat(m.Groups[4].Value);
            if (name == null) return false;
            decimal number;
            string digits = m.Groups[2].Value.Replace(",", "") + (m.Groups[3].Success ? "." + m.Groups[3].Value : "");
            if (!decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number)) return false;
            if (m.Groups[1].Value.Length > 0 && m.Groups[1].Value != "+") number = -number;
            stat = name;
            pct = (double)number;
            return true;
        }

        /// <summary>Repairs letters read inside the leading number only (O to 0, l/I to 1), leaving the label alone.</summary>
        static string FixStatNumber(string s)
        {
            int percent = s.IndexOf('%');
            if (percent <= 0) return s;
            return FixDigits(s.Substring(0, percent)) + s.Substring(percent);
        }

        /// <summary>Maps a label (as read by OCR) to the canonical stat name, or null when nothing is close enough.</summary>
        public static string MatchStat(string label)
        {
            string key = LettersOnly(label);
            if (key.Length == 0) return null;
            string alias;
            if (StatAliases.TryGetValue(key, out alias)) return alias;
            string best = null;
            int bestDistance = int.MaxValue;
            foreach (string name in StatNames)
            {
                string candidate = LettersOnly(name);
                int limit = candidate.Length <= 6 ? 1 : 2;
                int d = Distance(key, candidate, limit);
                if (d <= limit && d < bestDistance) { best = name; bestDistance = d; }
            }
            return best;
        }

        static string LettersOnly(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) if (char.IsLetter(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        /// <summary>Levenshtein distance, giving up (returning limit + 1) once it must exceed the limit.</summary>
        static int Distance(string a, string b, int limit)
        {
            if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                int rowMin = cur[0];
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                    if (cur[j] < rowMin) rowMin = cur[j];
                }
                if (rowMin > limit) return limit + 1;
                var t = prev; prev = cur; cur = t;
            }
            return prev[b.Length];
        }

        // ---------------------------------------------------------------- fractions

        static readonly Regex FractionPattern = new Regex(@"^(\d{1,6})\s*[/\\]\s*(\d{1,6})$", RegexOptions.CultureInvariant);

        /// <summary>Reads "4/5" or "0/2" (tickets, keys, research levels). The denominator must be positive.</summary>
        public static bool TryFraction(string text, out int numerator, out int denominator)
        {
            numerator = denominator = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            Match m = FractionPattern.Match(FixDigits(text.Trim()));
            if (!m.Success) return false;
            numerator = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            denominator = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (denominator <= 0) { numerator = denominator = 0; return false; }
            return true;
        }

        // ---------------------------------------------------------------- shared

        /// <summary>Replaces letters OCR confuses with digits (O/o to 0, l/I/| to 1) only where they touch a digit.</summary>
        static string FixDigits(string s)
        {
            if (s.IndexOfAny(new[] { 'O', 'o', 'l', 'I', '|' }) < 0) return s;
            var chars = s.ToCharArray();
            for (int pass = 0; pass < 3; pass++)
            {
                bool changed = false;
                for (int i = 0; i < chars.Length; i++)
                {
                    char c = chars[i];
                    bool digitNear = (i > 0 && char.IsDigit(chars[i - 1])) || (i + 1 < chars.Length && char.IsDigit(chars[i + 1]));
                    if (!digitNear) continue;
                    if (c == 'O' || c == 'o') { chars[i] = '0'; changed = true; }
                    else if (c == 'l' || c == 'I' || c == '|') { chars[i] = '1'; changed = true; }
                }
                if (!changed) break;
            }
            return new string(chars);
        }
    }
}
