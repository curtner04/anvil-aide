using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>The hammer count under the anvil on Home ("20696").</summary>
    public sealed class HammerInfo : ReadResult
    {
        public double? Count { get; set; }
        /// <summary>The count minus one printed unit when it was printed with a k/m suffix ("21.4k" can mean 21,400 to 21,499); equal to Count for a bare number. Null when unread.</summary>
        public double? CountLow { get; set; }
        /// <summary>The raw text that was read, for diagnostics.</summary>
        public string Text { get; set; }
    }

    /// <summary>The crown balance in the top bar of Home.</summary>
    public sealed class CrownsInfo : ReadResult
    {
        public double? Crowns { get; set; }
        /// <summary>The balance minus one printed unit ("14.2k" can mean 14,200 to 14,299): what a price is compared with.</summary>
        public double? CrownsLow { get; set; }
        /// <summary>The balance was printed with a unit letter (k, m, ...).</summary>
        public bool UnitRead { get; set; }
        public string Text { get; set; }
    }

    /// <summary>What the Auto Forge popup shows before Start: how many hammers one run uses at once.</summary>
    public sealed class AutoForgeInfo : ReadResult
    {
        /// <summary>"Number of hammers used at once" (18 on the owner's capture).</summary>
        public int? HammersAtOnce { get; set; }
        /// <summary>The blue Start button is present.</summary>
        public bool StartButton { get; set; }
        /// <summary>The "Continue forging when target equipment is found" box shows a green check.</summary>
        public bool ContinueWhenFound { get; set; }
    }

    public static partial class Readers
    {
        /// <summary>Where the hammer count sits under the anvil on Home (white outlined digits on the dark anvil).</summary>
        public static readonly Rect HomeHammerCount = new Rect(480, 1570, 190, 60);

        /// <summary>
        /// The hammer count on Home. The caller must already know the frame is Home (the classifier says so); this reader only checks
        /// that the text is a bare number, never guesses, and reports confidence 0 when it cannot read one.
        /// </summary>
        public static HammerInfo Hammers(Frame frame, IOcr ocr)
        {
            // A bare count must be whole (live 2026-11-19: during the game's Auto Forge "+120" crown popups and coins cover digits, and this reader
            // believed "4" for 15,146, "39" and "72039" for 14,039, "414071" for 14,071). The strict reader checks the geometry of a whole count; only a
            // count printed with a unit letter ("21.4k"), which the strict reader does not take, is still read by the vote below.
            HammerInfo whole = HammersWhileForging(frame, ocr);
            if (whole.Count.HasValue) return whole;
            var info = new HammerInfo { Text = "" };
            Frame f = Prep(frame, info);
            if (f == null) return info;
            Func<string, bool> bare = t => Regex.IsMatch(t ?? "", @"^\W{0,2}\d[\d,.]*\s?[kmbtq]\W{0,2}$", RegexOptions.IgnoreCase);
            // the same vote as Rd.VoteAmount (most frequent value, ties to the earlier attempt, stop at two agreeing), keeping the printed unit
            var votes = new List<KeyValuePair<double, int>>();
            var units = new Dictionary<double, double>();
            foreach (Attempt a in new[] { Attempt.Plain2, Attempt.White2, Attempt.Plain3, Attempt.Invert2, Attempt.White3 })
            {
                // one line on the count's own row: a "+119" popup's line sits lower (live 2026-11-19: top 1604 against 1586 to 1592) and read "119m"
                List<OcrLine> lines = Rd.Lines(ocr, f, HomeHammerCount, a).ToList();
                if (lines.Count != 1 || lines[0].Rect.Y < HammerRowTop || lines[0].Rect.Y > HammerRowBottom || lines[0].Rect.Height > MaxHammerDigitHeight + 1) continue;
                string text = lines[0].Text;
                double v;
                if (!bare(text) || !AnvilAide.Game.TextUtil.TryFindAmount(text, out v)) continue;
                int idx = votes.FindIndex(c => Math.Abs(c.Key - v) < 1e-9);
                if (idx < 0) { votes.Add(new KeyValuePair<double, int>(v, 1)); units[v] = PrintedUnit(text); }
                else votes[idx] = new KeyValuePair<double, int>(votes[idx].Key, votes[idx].Value + 1);
                if (votes.Any(c => c.Value >= 2)) break;
            }
            double? count = null;
            if (votes.Count > 0)
            {
                int best = 0;
                for (int i = 1; i < votes.Count; i++) if (votes[i].Value > votes[best].Value) best = i;
                // two agreeing readings, as the strict reader asks (one "119m" off a "+119" popup was taken for 119,000,000 hammers)
                if (votes[best].Value >= 2) count = votes[best].Key;
            }
            if (count.HasValue && count.Value >= 0)
            {
                info.Count = count.Value;
                // "21.4k" is only exact to its printed unit (100): the lower end of what it can mean is what a reserve is compared with
                info.CountLow = Math.Max(0, count.Value - units[count.Value]);
                info.Text = Rd.Tidy(Rd.Text(ocr, f, HomeHammerCount, Attempt.Plain2));
                info.Confidence = 1;
            }
            else info.Note("the hammer count was not read");
            return info;
        }

        /// <summary>Where the group "hammer icon + digits" is centred under the anvil on Home (live: 480..603 for 14977, 482..604 for 14836).</summary>
        const double HammerGroupCentre = 542;
        /// <summary>The width of the hammer icon, with its gap, left of the digits.</summary>
        const int HammerIconWidth = 34;
        /// <summary>
        /// How far the group's centre may be from <see cref="HammerGroupCentre"/>. Clean live frames: 541 to 543. A "+120" popup over the first digits
        /// moves the read line left: 535.5 and 537 for "12039" over 14,039 (live 2026-11-19), so 6 let that through.
        /// </summary>
        const double HammerCentreTolerance = 4;
        /// <summary>The tallest the digits' word may be (clean: 24 to 30).</summary>
        const int MaxHammerDigitHeight = 30;
        /// <summary>Where the top of the count's line is on clean frames (1586 to 1592 live).</summary>
        const int HammerRowTop = 1580, HammerRowBottom = 1598;

        /// <summary>
        /// The hammer count while the game's Auto Forge runs, read strictly (2026-11-11, research\live-w11\autorun2). During a run crown coins, "Free!",
        /// flying item cards and "+118" popups cover digits, and the plain reader then returns a SHORTER or longer number ("45" for 14945, "12" for 14912,
        /// "119851" for 14851 under a popup) that looks plausible. This reader believes a count only when it is whole: the digits are the only text of
        /// the line, the digits are as wide as whole digits are, the icon-plus-digits group is centred under the anvil as on every clean frame, and
        /// two readings (different preparations) agree. Anything else is "unreadable" (Count null): a hidden count is never turned into a wrong number.
        /// </summary>
        public static HammerInfo HammersWhileForging(Frame frame, IOcr ocr)
        {
            var info = new HammerInfo { Text = "" };
            Frame f = Prep(frame, info);
            if (f == null) return info;
            var votes = new Dictionary<double, int>();
            foreach (Attempt a in new[] { Attempt.White2, Attempt.Plain2, Attempt.White3, Attempt.Plain3, Attempt.Invert2 })
            {
                foreach (OcrLine l in Rd.Lines(ocr, f, HomeHammerCount, a))
                {
                    Match m = Regex.Match(l.Text ?? "", @"^(\W{0,2}[a-zA-Z]?\W{0,2}\s?)?(\d{1,7})\s?$");
                    if (!m.Success) continue;
                    // a line that starts with a mark the engine saw in the icon (a "a ", "• ") includes the icon: its rectangle starts at the icon
                    bool withIcon = m.Groups[1].Success && m.Groups[1].Length > 0;
                    double left = withIcon ? l.Rect.X : l.Rect.X - HammerIconWidth;
                    double centre = (left + l.Rect.X + l.Rect.Width) / 2;
                    if (Math.Abs(centre - HammerGroupCentre) > HammerCentreTolerance) continue;
                    // the digits' own height: a "+120" popup over the count is taller and sits higher (live 2026-11-19: 31-40 against 24-30)
                    OcrWord last = l.Words != null && l.Words.Length > 0 ? l.Words[l.Words.Length - 1] : null;
                    if (last != null && last.Rect.Height > MaxHammerDigitHeight) continue;
                    int digits = m.Groups[2].Length;
                    double perDigit = (double)(l.Rect.Width - (withIcon ? HammerIconWidth : 0)) / digits;
                    if (perDigit < 12 || perDigit > 22) continue;
                    double v;
                    if (!double.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out v)) continue;
                    int n; votes.TryGetValue(v, out n); votes[v] = n + 1;
                }
                if (votes.Values.Any(c => c >= 2)) break;
            }
            var agreed = votes.Where(p => p.Value >= 2).ToList();
            if (agreed.Count == 1)
            {
                info.Count = info.CountLow = agreed[0].Key;
                info.Text = agreed[0].Key.ToString("0", CultureInfo.InvariantCulture);
                info.Confidence = 1;
            }
            else info.Note(votes.Count == 0 ? "the hammer count is not whole (hidden or covered)" : "the hammer readings did not agree");
            return info;
        }

        static readonly Regex PrintedAmount =new Regex(@"(\d[\d,]*)(?:\.(\d+))?\s?([kmbtq]?)(?![A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// What one step of the last printed digit is worth: "21.4k" is 100, "1.2m" is 100,000. A bare number ("21421", Home's way of printing
        /// hammers) is exact and gives 0.
        /// </summary>
        internal static double PrintedUnit(string text)
        {
            Match m = PrintedAmount.Match(text ?? "");
            if (!m.Success || !m.Groups[3].Success || m.Groups[3].Length == 0) return 0;
            double unit = 1;
            switch (char.ToLowerInvariant(m.Groups[3].Value[0]))
            {
                case 'k': unit = 1e3; break;
                case 'm': unit = 1e6; break;
                case 'b': unit = 1e9; break;
                case 't': unit = 1e12; break;
                case 'q': unit = 1e15; break;
            }
            return unit / Math.Pow(10, m.Groups[2].Success ? m.Groups[2].Value.Length : 0);
        }

        static readonly Rect[] AutoForgeAtOnceBoxes = { new Rect(635, 1255, 150, 75), new Rect(630, 1250, 200, 85), new Rect(640, 1262, 120, 60), new Rect(620, 1245, 250, 95) };

        /// <summary>The Auto Forge popup: hammers used at once, the Start button and the "continue" check box.</summary>
        public static AutoForgeInfo AutoForge(Frame frame, IOcr ocr)
        {
            var info = new AutoForgeInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            if (NotThisPopup(f, Layout.AutoForgeCloseY, "Auto Forge", info)) return info;
            int got = 0;
            foreach (Rect box in AutoForgeAtOnceBoxes)
            {
                foreach (Attempt a in new[] { Attempt.Plain2, Attempt.Plain3, Attempt.White2, Attempt.Invert2, Attempt.White3 })
                {
                    foreach (OcrLine l in Rd.Lines(ocr, f, box, a))
                    {
                        Match m = Regex.Match(l.Text, @"^\W{0,2}(\d{1,5})\W{0,2}$");
                        int n;
                        if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n > 0) { info.HammersAtOnce = n; break; }
                    }
                    if (info.HammersAtOnce.HasValue) break;
                }
                if (info.HammersAtOnce.HasValue) break;
            }
            if (info.HammersAtOnce.HasValue) got++; else info.Note("the number of hammers used at once was not read");
            info.StartButton = Px.Fraction(f, new Rect(440, 1550, 200, 60), Px.BrightBlue) >= 0.3;
            if (info.StartButton) got++; else info.Note("the blue Start button was not seen");
            info.ContinueWhenFound = Px.Fraction(f, new Rect(870, 1390, 50, 50), Px.BrightGreen) >= 0.05;
            info.Confidence = Share(got, 2);
            return info;
        }
    }
}
