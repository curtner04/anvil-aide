using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    // ====================================================================================================
    // The clan war readers (live captures 2026-11-11, research\live-w11\war, EmberHold [HOLD] on war day 2). Everything here only LOOKS at a frame:
    // the screens are text (rows, scores, names, timers), so every value is read several ways (different enlargements and ink preparations) and the
    // most frequent reading wins. Nothing is guessed: a value that cannot be read is null, and the result says so in its notes.
    // ====================================================================================================

    /// <summary>One row of an action list: "Spend 1,000 Coins on Forge" and what it is worth.</summary>
    public sealed class WarAction
    {
        public string Name { get; set; }
        /// <summary>The points of the action ("+920"); null when the row shows a dash (the points depend on the result) or could not be read.</summary>
        public long? Points { get; set; }
        /// <summary>The row shows a dash instead of a number (for example "Defeat rival clan members").</summary>
        public bool Variable { get; set; }
        public Rect Rect { get; set; }
        public override string ToString() { return Name + " " + (Points.HasValue ? "+" + Points.Value : Variable ? "-" : "?"); }
    }

    /// <summary>One clan of the war header: "[HOLD] EmberHold", "Tier-E", "Server 12".</summary>
    public sealed class WarClanSide
    {
        /// <summary>The name line as read, tag included ("[HOLD] EmberHold", "Cinders [ASHEN]").</summary>
        public string Line { get; set; }
        /// <summary>The clan tag without brackets ("HOLD"); null when none was read.</summary>
        public string Tag { get; set; }
        /// <summary>The clan name without its tag ("EmberHold").</summary>
        public string Name { get; set; }
        public string Tier { get; set; }
        public int? Server { get; set; }
        public double? Score { get; set; }
    }

    /// <summary>The header of the War page (day, scores, both clans, MVP, the day's time left).</summary>
    public sealed class WarHeaderInfo : ReadResult
    {
        public int? Day { get; set; }
        public WarClanSide Ours { get; private set; } = new WarClanSide();
        public WarClanSide Theirs { get; private set; } = new WarClanSide();
        /// <summary>The MVP of our clan so far (null when the page shows none).</summary>
        public string Mvp { get; set; }
        /// <summary>The time left of the day ("15h 11m"), read under "Day 2 Actions".</summary>
        public TimeSpan? DayTimeLeft { get; set; }
        /// <summary>The day printed in the "Day N Actions" title (it follows <see cref="Day"/>).</summary>
        public int? ActionsDay { get; set; }

        // ---- the war's Final Result (live 2026-11-16, research\live-w16): shown from the end of the last day until the next war begins

        /// <summary>The page is the war's Final Result: "Final Result" where "Day N" was, "War has ended!", no score bar and no action list.</summary>
        public bool Ended { get; set; }
        /// <summary>Who won (only when <see cref="Ended"/>): true for us, false for them, null when the page did not say clearly.</summary>
        public bool? Won { get; set; }
        /// <summary>The final war points ("13 : 0"), the Worth of the days each clan won (only when <see cref="Ended"/>).</summary>
        public int? FinalOurs { get; set; }
        public int? FinalTheirs { get; set; }
        /// <summary>The tier points the result earned ("+5 Tier Points"); negative for a loss if the game shows one.</summary>
        public int? TierPoints { get; set; }
        /// <summary>"Next War begins in: 13h 57s" (the game leaves out a zero minutes unit: that was 13h 0m 57s).</summary>
        public TimeSpan? NextWarIn { get; set; }
    }

    /// <summary>The rows of an action list that are fully visible on one frame (the page's list or a day's popup).</summary>
    public sealed class WarRowsRead : ReadResult
    {
        public List<WarAction> Rows { get; private set; } = new List<WarAction>();
        /// <summary>Rows cut off by the edge of the list (skipped: the next scroll shows them whole).</summary>
        public int Clipped { get; set; }
        /// <summary>
        /// The whole list is on screen: nothing was cut off or skipped and the last row ends more than a row's height above the bottom of the list's
        /// viewport, so no row can follow it (war day 6 shows two rows and an Attack button; live 2026-11-14). The list need not be dragged.
        /// </summary>
        public bool ListEnds { get; set; }
    }

    /// <summary>One row of the War Results table.</summary>
    public sealed class WarDayRow
    {
        public int Day { get; set; }
        /// <summary>The points that day is worth ("Winning Points" column).</summary>
        public long? WinningPoints { get; set; }
        /// <summary>The tag of the winning clan as read ("HOLD"); null while the day has no winner.</summary>
        public string Winner { get; set; }
        /// <summary>The day has an MVP avatar.</summary>
        public bool HasMvp { get; set; }
        public Rect Rect { get; set; }
        public override string ToString() { return "Day " + Day + " " + WinningPoints + " " + Winner; }
    }

    /// <summary>The "War Results" popup (Days &amp; Results).</summary>
    public sealed class WarResultsInfo : ReadResult
    {
        public List<WarDayRow> Days { get; private set; } = new List<WarDayRow>();
        /// <summary>The tags printed under the two banners (null when not read). The "1 : 0" score itself is derived from the winners.</summary>
        public string OurTag { get; set; }
        public string TheirTag { get; set; }
    }

    /// <summary>The "Day N Actions" popup: the title's day, one page of rows and, for a finished day, the Result line.</summary>
    public sealed class WarDayInfo : ReadResult
    {
        public int? Day { get; set; }
        public WarRowsRead Rows { get; set; }
        /// <summary>A "Result" block is shown (the day is over).</summary>
        public bool HasResult { get; set; }
        public string ResultOurTag { get; set; }
        public double? ResultOurPoints { get; set; }
        public string ResultTheirTag { get; set; }
        public double? ResultTheirPoints { get; set; }
    }

    /// <summary>One reward of the rewards list ("265" of the first icon).</summary>
    public sealed class WarRewardAmount
    {
        public int Index { get; set; }
        /// <summary>"hammers", "tickets", "eggshells", "potions", "keys" or "vials" (by the order of the icons); "reward N" when the list is not the usual six.</summary>
        public string Name { get; set; }
        public double Amount { get; set; }
        public override string ToString() { return Name + " " + Amount; }
    }

    /// <summary>The "War Rewards" popup.</summary>
    public sealed class WarRewardsInfo : ReadResult
    {
        public double? TotalPoints { get; set; }
        /// <summary>
        /// "winning" or "losing" during the war, "won" or "lost" after it ("Your clan won this week's War!", live 2026-11-16), or null (a state that is not one of
        /// these, such as a tie, is kept in <see cref="OutlookText"/>).
        /// </summary>
        public string Outlook { get; set; }
        public string OutlookText { get; set; }
        public List<WarRewardAmount> Rewards { get; private set; } = new List<WarRewardAmount>();
        /// <summary>The "Collect in" timer on the grey button; null when the button shows no timer.</summary>
        public TimeSpan? CollectIn { get; set; }
        /// <summary>
        /// The Collect button is blue (the war is over and the rewards wait). Only <see cref="Catalog.WarRewards.Collect"/> presses it, after
        /// <see cref="Readers.WarCollectProblem"/> has found nothing against it (0.3.14).
        /// </summary>
        public bool CollectReady { get; set; }
        /// <summary>"Rewards collected!" shows where the Collect button was: this war's rewards have been taken (live 2026-11-16).</summary>
        public bool Collected { get; set; }
    }

    public static partial class Readers
    {
        /// <summary>The usual six rewards of a war, in the order the game draws their icons (hammers, skill tickets, eggshells, potions, keys, vials).</summary>
        public static readonly string[] WarRewardNames = { "hammers", "tickets", "eggshells", "potions", "keys", "vials" };

        // ---- geometry (1080x1920; research\live-w11\war\README.md)
        static readonly Rect WarDayBox = new Rect(430, 80, 220, 60), WarBarBox = new Rect(140, 195, 800, 45),
            WarOurName = new Rect(150, 252, 390, 42), WarTheirName = new Rect(545, 252, 390, 42), WarOurTier = new Rect(150, 290, 200, 40), WarTheirTier = new Rect(730, 290, 200, 40),
            WarOurServer = new Rect(150, 324, 250, 34), WarTheirServer = new Rect(700, 324, 230, 34), WarMvpBox = new Rect(100, 386, 190, 28),
            WarTitleBox = new Rect(380, 530, 320, 45), WarTimeBox = new Rect(430, 572, 220, 40),
            // each half of the score bar (blue for us from the emblem to the middle, red for them from the middle to their emblem)
            WarOurScoreBox = new Rect(145, 192, 390, 50), WarTheirScoreBox = new Rect(545, 192, 390, 50),
            // the Final Result page (research\live-w16\w16-war-final.png): "WIN!" beside the winner's emblem, the final "13 : 0" in the middle, "+5 Tier Points"
            // under "War has ended!" and the green "13h 57s" under "Next War begins in:"
            WarOurResultBox = new Rect(160, 180, 170, 65), WarTheirResultBox = new Rect(750, 180, 170, 65), WarFinalScoreBox = new Rect(430, 170, 220, 62),
            WarTierPointsBox = new Rect(400, 568, 280, 46), WarNextWarBox = new Rect(420, 975, 240, 48);
        const int WarBarMiddle = 540;

        static readonly Attempt Ink2 = new Attempt(2, OcrPreprocess.None, InkKind.White), Ink3 = new Attempt(3, OcrPreprocess.None, InkKind.White), Ink4 = new Attempt(4, OcrPreprocess.None, InkKind.White),
            WhiteSoft4 = new Attempt(4, OcrPreprocess.WhiteTextOnDark), Plain4 = new Attempt(4, OcrPreprocess.None), Green3 = new Attempt(3, OcrPreprocess.None, InkKind.Green);

        // ---------------------------------------------------------------- small helpers

        /// <summary>Counts the normalised readings of a crop over several attempts; the most frequent wins, ties go to the earlier attempt. <paramref name="normalize"/> returns null for a reading that is no value.</summary>
        static T WarVote<T>(IOcr ocr, Frame f, Rect rect, Func<string, T> normalize, int agree, params Attempt[] attempts) where T : class
        {
            var values = new List<T>(); var counts = new List<int>();
            foreach (Attempt a in attempts)
            {
                T v = normalize(Rd.Tidy(Rd.Text(ocr, f, rect, a)));
                if (v == null) continue;
                int i = values.FindIndex(x => x.Equals(v));
                if (i < 0) { values.Add(v); counts.Add(1); i = values.Count - 1; } else counts[i]++;
                if (agree > 0 && counts[i] >= agree) return v;
            }
            if (values.Count == 0) return null;
            int best = 0;
            for (int i = 1; i < values.Count; i++) if (counts[i] > counts[best]) best = i;
            return values[best];
        }

        static int? WarVoteInt(IOcr ocr, Frame f, Rect rect, Func<string, int?> normalize, int agree, params Attempt[] attempts)
        {
            string s = WarVote(ocr, f, rect, t => { int? v = normalize(t); return v.HasValue ? v.Value.ToString(CultureInfo.InvariantCulture) : null; }, agree, attempts);
            return s == null ? (int?)null : int.Parse(s, CultureInfo.InvariantCulture);
        }

        /// <summary>"539,175" and "1,000" and a slipped "539'175" as a number; an O or o for 0.</summary>
        static double? WarNumber(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            string t = token.Trim().Replace('O', '0').Replace('o', '0').Replace('\'', ',').Replace('.', ',').Replace('l', '1').Replace('I', '1');
            if (!Regex.IsMatch(t, @"^\d{1,3}(,\d{3})*$|^\d+$")) return null;
            double v;
            return double.TryParse(t.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture, out v) ? v : (double?)null;
        }

        /// <summary>A timer read from game text: the glyph slips of the green timer font ("ISh 11m", "Ad 15h") are repaired before it is parsed.</summary>
        internal static TimeSpan? WarTimer(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            // each number before a unit letter is a token of digits that the font may have drawn as letters: I and l are 1, S is 5, O is 0, A is 4 ("ISh" is 15h, "Ad" is 4d)
            string t = Regex.Replace(text, @"(?<![A-Za-z0-9])([0-9lIS|OoAa]{1,3})(?=[dhm]\b)", m => new string(m.Value.Select(c =>
                c == 'l' || c == 'I' || c == '|' ? '1' : c == 'S' ? '5' : c == 'O' || c == 'o' ? '0' : c == 'A' || c == 'a' ? '4' : c).ToArray()));
            TimeSpan d;
            return TextUtil.TryFindDuration(t, out d) && d > TimeSpan.Zero ? d : (TimeSpan?)null;
        }

        /// <summary>The closing bracket of a clan tag is read as I, l, J, a bracket of another shape or a bar.</summary>
        static string WarRepairTag(string line)
        {
            if (string.IsNullOrEmpty(line)) return line;
            string t = line.Replace('(', '[').Replace('{', '[');
            t = Regex.Replace(t, @"L\[", " [");
            // an opening bracket whose closing bracket was read as I, l, J, ) or a bar at the end of the tag: "[ASHENI" is "[ASHEN]"
            // (two-letter tags too: "[QXI" and "[QXJ" for "[QX]", live 2026-11-17; the game always draws the closing bracket, so a last I or J with none read is it)
            t = Regex.Replace(t, @"\[([A-Za-z0-9]{2,9})[)IlJ|](?=$|\s)", "[$1]");
            // an opening bracket without any closing one: add it
            Match open = Regex.Match(t, @"\[([A-Za-z0-9]{3,9})(?=$|\s)");
            if (open.Success) t = t.Substring(0, open.Index + open.Length) + "]" + t.Substring(open.Index + open.Length);
            return Rd.Tidy(t);
        }

        static string WarName(string text)
        {
            string t = WarRepairTag(text);
            return Regex.Matches(t, "[A-Za-z0-9]").Count >= 3 ? t : null;
        }

        static void WarSplitName(string line, out string tag, out string name)
        {
            tag = null; name = line;
            if (string.IsNullOrEmpty(line)) return;
            Match m = Regex.Match(line, @"\[\s*([A-Za-z0-9]+)\s*\]");
            if (m.Success) { tag = m.Groups[1].Value; name = Rd.Tidy(line.Remove(m.Index, m.Length)); }
        }

        /// <summary>A name read in several ways: the reading with a proper "[TAG]" pair first, otherwise the most frequent.</summary>
        static string WarVoteName(IOcr ocr, Frame f, Rect rect, params Attempt[] attempts)
        {
            var raw = new List<string>();
            foreach (Attempt a in attempts)
            {
                string t = WarName(Rd.Tidy(Rd.Text(ocr, f, rect, a)));
                if (t != null) raw.Add(t);
            }
            if (raw.Count == 0) return null;
            var paired = raw.Where(t => Regex.IsMatch(t, @"\[[A-Za-z0-9]+\]")).ToList();
            var pool = paired.Count > 0 ? paired : raw;
            return pool.GroupBy(s => s, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => pool.IndexOf(g.Key)).First().Key;
        }

        static string WarTier(string text)
        {
            Match m = Regex.Match(text ?? "", @"T[il1]e[a-z.]{0,2}\W{0,3}([A-Za-z])\b");
            return m.Success ? "Tier-" + m.Groups[1].Value.ToUpperInvariant() : null;
        }

        static int? WarServer(string text)
        {
            Match m = Regex.Match(text ?? "", @"Ser\w{0,4}\s*(\d{1,4})");
            int v;
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out v) ? v : (int?)null;
        }

        // ---------------------------------------------------------------- the War page

        /// <summary>
        /// Reads the header of the War page: the day, both scores, both clans, our MVP and the day's time left. <paramref name="knownNames"/> (the clan's members
        /// from the last member scan) lets a slightly misread MVP name snap to the real one; it is never required.
        /// </summary>
        public static WarHeaderInfo ReadWarHeader(Frame frame, IOcr ocr, IEnumerable<string> knownNames = null)
        {
            var info = new WarHeaderInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            if (ocr == null) { info.Note("no text recognition available"); info.Confidence = 0; return info; }
            Classification page = new ScreenClassifier(ocr).Classify(f);
            if (page.Id != ScreenId.ClanWar || page.Confidence < ScreenClassifier.Trusted)
            {
                info.Note("this frame is not the clan War page (" + page + ")");
                info.Confidence = 0;
                return info;
            }
            if (page.WarEnded) return ReadWarFinal(f, ocr, info, knownNames);

            info.Day = WarVoteInt(ocr, f, WarDayBox,t => { Match m = Regex.Match(t, @"D[a-z]{1,2}\s*(\d{1,2})\b"); return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : (int?)null; }, 2,
                Attempt.White2, Attempt.Plain2, Attempt.Invert2, Attempt.White3);
            info.ActionsDay = WarVoteInt(ocr, f, WarTitleBox, t => { Match m = Regex.Match(t, @"D[a-z]{1,2}\s*(\d{1,2})\s*Act"); return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : (int?)null; }, 2,
                Attempt.Plain2, Attempt.White2, Attempt.Plain3);
            if (!info.Day.HasValue) info.Day = info.ActionsDay;

            ReadWarScores(f, ocr, info);
            ReadWarSides(f, ocr, info);

            info.Mvp = ReadWarMvp(f, ocr, knownNames);
            info.DayTimeLeft = WarVoteTimer(ocr, f, WarTimeBox, Attempt.Plain3, Attempt.Plain2, Green3, Plain4);

            double c = 0.4;
            if (info.Day.HasValue) c += 0.1;
            if (info.Ours.Score.HasValue && info.Theirs.Score.HasValue) c += 0.15;
            if (info.Ours.Line != null && info.Theirs.Line != null) c += 0.15;
            if (info.DayTimeLeft.HasValue) c += 0.1;
            if (info.Ours.Tier != null && info.Ours.Server.HasValue) c += 0.1;
            info.Confidence = Rd.Clamp01(c);
            if (!info.Day.HasValue) info.Note("the day was not read");
            if (!(info.Ours.Score.HasValue && info.Theirs.Score.HasValue)) info.Note("a score was not read");
            if (!info.DayTimeLeft.HasValue) info.Note("the day's time left was not read");
            return info;
        }

        static void ReadWarSides(Frame f, IOcr ocr, WarHeaderInfo info)
        {
            info.Ours.Line = WarVoteName(ocr, f, WarOurName, Attempt.Plain3, Attempt.White3, Attempt.Plain2, Attempt.White2, Attempt.Invert2);
            info.Theirs.Line = WarVoteName(ocr, f, WarTheirName, Attempt.Plain2, Attempt.Invert2, Attempt.White2, Attempt.Plain3, Attempt.White3);
            string tag, name;
            WarSplitName(info.Ours.Line, out tag, out name); info.Ours.Tag = tag; info.Ours.Name = name;
            WarSplitName(info.Theirs.Line, out tag, out name); info.Theirs.Tag = tag; info.Theirs.Name = name;
            info.Ours.Tier = WarVote(ocr, f, WarOurTier, WarTier, 2, Attempt.White3, Attempt.Plain3, Attempt.White2, Attempt.Plain2);
            info.Theirs.Tier = WarVote(ocr, f, WarTheirTier, WarTier, 2, Attempt.White3, Attempt.Plain3, Attempt.White2, Attempt.Plain2);
            info.Ours.Server = WarVoteInt(ocr, f, WarOurServer, WarServer, 2, Attempt.Plain2, Attempt.Plain3, Attempt.Invert2);
            info.Theirs.Server = WarVoteInt(ocr, f, WarTheirServer, WarServer, 2, Attempt.Plain2, Attempt.Plain3, Attempt.Invert2);
        }

        /// <summary>
        /// The war's Final Result (live 2026-11-16, research\live-w16\w16-war-final.png). The names, tiers, servers and MVP stand where they do during the war; the
        /// score bar gives way to the final war points ("13 : 0") and the action list to "War has ended!", the tier points and "Next War begins in". Who won is
        /// decided by the header's colours (the loser's half turns navy; seen after a win, assumed the mirror after a loss) and by "WIN!" beside the winner's
        /// emblem: both must agree, or the result stays unknown.
        /// </summary>
        static WarHeaderInfo ReadWarFinal(Frame f, IOcr ocr, WarHeaderInfo info, IEnumerable<string> knownNames)
        {
            info.Ended = true;
            ReadWarSides(f, ocr, info);
            info.Mvp = ReadWarMvp(f, ocr, knownNames);

            Rect left = new Rect(300, 400, 230, 60), right = new Rect(560, 400, 300, 60);
            bool? byColour = Px.Fraction(f, left, A.WarBlue) >= 0.9 && Px.Fraction(f, right, A.NavyBackground) >= 0.9 ? true
                : Px.Fraction(f, left, A.NavyBackground) >= 0.9 && Px.Fraction(f, right, A.WarRed) >= 0.9 ? false : (bool?)null;
            Func<string, string> win = t => Regex.IsMatch(t ?? "", @"W\s*[Il1i|]\s*N", RegexOptions.IgnoreCase) ? "win" : null;
            bool winOurs = WarVote(ocr, f, WarOurResultBox, win, 1, Attempt.White2, Attempt.Plain2, Attempt.Invert2, Attempt.White3) != null;
            bool winTheirs = WarVote(ocr, f, WarTheirResultBox, win, 1, Attempt.White2, Attempt.Plain2, Attempt.Invert2, Attempt.White3) != null;
            bool? byText = winOurs && !winTheirs ? true : winTheirs && !winOurs ? false : (bool?)null;
            if (byColour.HasValue && (!byText.HasValue || byText.Value == byColour.Value)) info.Won = byColour;
            if (byColour.HasValue && byText.HasValue && byText.Value != byColour.Value) info.Note("the header's colours and the WIN mark disagree about who won");
            if (!byText.HasValue) info.Note("no WIN mark was read" + (byColour.HasValue ? " (the result is taken from the header's colours)" : ""));

            string score = WarVote(ocr, f, WarFinalScoreBox, t => { Match m = Regex.Match((t ?? "").Replace('O', '0').Replace('o', '0'), @"^\D*(\d{1,3})\s*[:;.,iIl|]+\s*(\d{1,3})\D*$"); return m.Success ? m.Groups[1].Value + ":" + m.Groups[2].Value : null; }, 2,
                Ink2, Ink3, Attempt.White2, WhiteSoft4, Attempt.White3, Ink4);
            if (score != null)
            {
                string[] parts = score.Split(':');
                info.FinalOurs = int.Parse(parts[0], CultureInfo.InvariantCulture);
                info.FinalTheirs = int.Parse(parts[1], CultureInfo.InvariantCulture);
            }
            else info.Note("the final score was not read");

            info.TierPoints = WarVoteInt(ocr, f, WarTierPointsBox, t => { Match m = Regex.Match(t ?? "", @"([+\-]?)\s*(\d{1,3})\s*T[il1I]er", RegexOptions.IgnoreCase); if (!m.Success) return null; int v = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture); return m.Groups[1].Value == "-" ? -v : v; }, 2,
                Green3, Attempt.Plain3, Attempt.Plain2, Attempt.White3, Plain4);
            info.NextWarIn = WarVoteTimer(ocr, f, WarNextWarBox, Green3, Attempt.Plain3, Attempt.Plain2, Plain4);
            if (!info.NextWarIn.HasValue) info.Note("the time to the next war was not read");

            double c = 0.4;
            if (info.Ours.Line != null && info.Theirs.Line != null) c += 0.15;
            if (info.FinalOurs.HasValue) c += 0.15;
            if (info.Won.HasValue) c += 0.1;
            if (info.NextWarIn.HasValue) c += 0.1;
            if (info.Ours.Tier != null && info.Ours.Server.HasValue) c += 0.1;
            info.Confidence = Rd.Clamp01(c);
            return info;
        }

        /// <summary>
        /// Both scores sit on one bar: ours on the blue half, theirs on the red half. The bar is read whole (a lone "0" beside a long number is read in
        /// the context of the line) and each number is given to the side its words stand on, so a side that was not read is never filled with the
        /// other side's number. A side still missing is read on its own half as white glyphs behind a context: on war day 6 both scores start again at
        /// "0 : 0", and OCR returns nothing at all for a lone "0" (live 2026-11-14, research\live-w15).
        /// </summary>
        static void ReadWarScores(Frame f, IOcr ocr, WarHeaderInfo info)
        {
            var ours = new List<double>(); var theirs = new List<double>();
            foreach (Attempt a in new[] { Ink2, Ink4, WhiteSoft4, Ink3, Attempt.White2 })
            {
                var left = new List<string>(); var right = new List<string>();
                foreach (OcrLine line in Rd.Lines(ocr, f, WarBarBox, a))
                    foreach (OcrWord w in line.Words)
                        (w.Rect.X + w.Rect.Width / 2 < WarBarMiddle ? left : right).Add(w.Text);
                double? o = WarBarNumber(string.Join(" ", left), true), t = WarBarNumber(string.Join(" ", right), false);
                if (o.HasValue) ours.Add(o.Value);
                if (t.HasValue) theirs.Add(t.Value);
            }
            if (ours.Count > 0) info.Ours.Score = ours.GroupBy(v => v).OrderByDescending(g => g.Count()).ThenBy(g => ours.IndexOf(g.Key)).First().Key;
            if (theirs.Count > 0) info.Theirs.Score = theirs.GroupBy(v => v).OrderByDescending(g => g.Count()).ThenBy(g => theirs.IndexOf(g.Key)).First().Key;
            // A side still missing: its white glyphs as a grouped number first (live 2026-11-17, research\live-w17: Windows OCR never read their
            // "1,401,618" on the red half, and the digits-only reading below dropped it too), then as digits alone (a lone "0" on war day 6).
            if (!info.Ours.Score.HasValue) { double? g = WhiteNumbers.ReadGroupedNumber(ocr, f, WarOurScoreBox, null); if (g.HasValue) { info.Ours.Score = g.Value; info.Note("our score was read from its glyphs"); } }
            if (!info.Theirs.Score.HasValue) { double? g = WhiteNumbers.ReadGroupedNumber(ocr, f, WarTheirScoreBox, null); if (g.HasValue) { info.Theirs.Score = g.Value; info.Note("their score was read from its glyphs"); } }
            if (!info.Ours.Score.HasValue) { int? v = WhiteNumbers.ReadInt(ocr, f, WarOurScoreBox); if (v.HasValue && v.Value >= 0) { info.Ours.Score = v.Value; info.Note("our score was read as a lone number"); } }
            if (!info.Theirs.Score.HasValue) { int? v = WhiteNumbers.ReadInt(ocr, f, WarTheirScoreBox); if (v.HasValue && v.Value >= 0) { info.Theirs.Score = v.Value; info.Note("their score was read as a lone number"); } }
        }

        /// <summary>The number on one half of the score bar ("539,175", "539, 175", a lone "O" for 0): ours is the first number there, theirs the last.</summary>
        internal static double? WarBarNumber(string text, bool first)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            // "1, 330, 568": the spaces OCR puts around a separator go (look-arounds, so every separator of a long number is joined in one pass)
            string t = Regex.Replace(text, @"(?<=\d)\s*[,.']\s*(?=\d{3}(?!\d))", ",");
            var tokens = Regex.Matches(t, @"[0-9][0-9,'.]*|\b[Oo]\b").Cast<Match>().Select(m => WarNumber(m.Value)).Where(v => v.HasValue).Select(v => v.Value).ToList();
            if (tokens.Count == 0) return null;
            return first ? tokens[0] : tokens[tokens.Count - 1];
        }

        static TimeSpan? WarVoteTimer(IOcr ocr, Frame f, Rect rect, params Attempt[] attempts)
        {
            string s = WarVote(ocr, f, rect, t => { TimeSpan? d = WarTimer(t); return d.HasValue ? ((long)d.Value.TotalSeconds).ToString(CultureInfo.InvariantCulture) : null; }, 2, attempts);
            return s == null ? (TimeSpan?)null : TimeSpan.FromSeconds(long.Parse(s, CultureInfo.InvariantCulture));
        }

        static string ReadWarMvp(Frame f, IOcr ocr, IEnumerable<string> knownNames)
        {
            var reads = new List<string>();
            foreach (Attempt a in new[] { WhiteSoft4, Attempt.White3, Attempt.Plain3, Plain4, Attempt.White2, Attempt.Plain2 })
            {
                string t = Rd.Tidy(Rd.Text(ocr, f, WarMvpBox, a));
                t = Regex.Replace(t, @"[_\s]+$", "");
                if (Regex.Matches(t, "[A-Za-z0-9]").Count >= 3 && !Regex.IsMatch(t, @"^\W*MVP\W*$", RegexOptions.IgnoreCase)) reads.Add(t);
            }
            if (reads.Count == 0) return null;
            string best = reads.GroupBy(s => s, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => reads.IndexOf(g.Key)).First().Key;
            if (knownNames == null) return best;
            // snap to a clan member's name: the closest known name over every reading, when it is close enough and clearly the closest
            string snapped = null; int bestDist = int.MaxValue; bool tie = false;
            foreach (string known in knownNames.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                int d = reads.Min(r => Fuzzy.Whole(r, known));
                if (d < bestDist) { bestDist = d; snapped = known; tie = false; } else if (d == bestDist) tie = true;
            }
            if (snapped != null && !tie && bestDist <= Math.Max(2, snapped.Length / 4)) return snapped;
            return best;
        }

        // ---------------------------------------------------------------- action rows (the page's list and a day's popup)

        /// <summary>The geometry of one action list.</summary>
        sealed class WarList
        {
            public int Top, Bottom;
            /// <summary>Columns just inside the row's left and right edges, outside its text.</summary>
            public int ProbeLeft, ProbeRight;
            public int NameLeft, NameRight, PointsLeft, PointsRight;
        }

        static readonly WarList WarPageList = new WarList { Top = Layout.WarListTop, Bottom = Layout.WarListBottom + 6, ProbeLeft = 34, ProbeRight = 1046, NameLeft = 40, NameRight = 760, PointsLeft = 820, PointsRight = 1050 },
            WarDayList = new WarList { Top = Layout.WarDayListTop, Bottom = Layout.WarDayListBottom, ProbeLeft = 183, ProbeRight = 897, NameLeft = 190, NameRight = 800, PointsLeft = 780, PointsRight = 908 };

        /// <summary>A neutral grey pixel (the list rows are 214 grey; the page behind them is white).</summary>
        static bool WarRowGrey(Frame f, int x, int y)
        {
            var p = f.Px(x, y);
            int max = Math.Max(p.r, Math.Max(p.g, p.b)), min = Math.Min(p.r, Math.Min(p.g, p.b));
            return max - min <= 12 && min >= 170 && max <= 236;
        }

        /// <summary>Runs of grey down the two probe columns: the rows. A row shorter than 58 px is cut off by the list's edge.</summary>
        static List<Rect> WarRowRects(Frame f, WarList list, out int clipped)
        {
            clipped = 0;
            var rows = new List<Rect>();
            int y = list.Top;
            while (y < list.Bottom)
            {
                if (!(WarRowGrey(f, list.ProbeLeft, y) && WarRowGrey(f, list.ProbeRight, y))) { y++; continue; }
                int start = y;
                while (y < list.Bottom && WarRowGrey(f, list.ProbeLeft, y) && WarRowGrey(f, list.ProbeRight, y)) y++;
                int height = y - start;
                if (height < 20) continue;
                if (height < 58) { clipped++; continue; }
                if (height > 100) continue;   // a panel, not a row
                rows.Add(new Rect(list.ProbeLeft - 8, start, list.ProbeRight - list.ProbeLeft + 16, height));
            }
            return rows;
        }

        static string WarRowName(string text)
        {
            string t = Regex.Replace(Rd.Tidy(text), @"\s*[+\-]\s*[\d,]*$", "");
            return Regex.Matches(t, "[A-Za-z]").Count >= 3 ? t : null;
        }

        /// <summary>
        /// The OCR reads some capitals of this font as lower case ("merge mythic mount", "Summon Common mount"): every word that came back all lower case gets
        /// its capital, except the small words the game keeps lower case ("on", "the", "all-out"). Words with any capital are kept as read.
        /// </summary>
        static string WarCapitalise(string name)
        {
            if (name == null) return null;
            string[] small = { "on", "the", "of", "a", "an", "to", "in", "all-out", "and", "or", "for" };
            return string.Join(" ", name.Split(' ').Select((w, i) =>
            {
                if (w.Length == 0 || (i > 0 && Array.IndexOf(small, w) >= 0)) return w;
                return string.Join("-", w.Split('-').Select(p => p.Length == 0 || !char.IsLower(p[0]) ? p : char.ToUpperInvariant(p[0]) + p.Substring(1)));
            }));
        }

        static string WarVoteRowName(IOcr ocr, Frame f, Rect rect)
        {
            var reads = new List<string>();
            foreach (Attempt a in new[] { Attempt.Plain2, Attempt.Invert2, Attempt.Plain3, Attempt.White2 })
            {
                string t = WarRowName(Rd.Text(ocr, f, rect, a));
                if (t != null) reads.Add(t);
                if (reads.Count(r => r == t) >= 2) break;
            }
            if (reads.Count == 0) return null;
            // the readings differ only in which words lost their capital: compare them capitalised
            reads = reads.Select(WarCapitalise).ToList();
            return reads.GroupBy(s => s, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => reads.IndexOf(g.Key)).First().Key;
        }

        /// <summary>The points of a row ("+920", "+9,000", "+1"); a dash is "variable". Returns false when nothing was read.</summary>
        static bool WarReadPoints(IOcr ocr, Frame f, Rect rect, out long? points, out bool variable)
        {
            points = null; variable = false;
            var counts = new List<KeyValuePair<long, int>>();
            int dashes = 0;
            foreach (Attempt a in new[] { Ink2, Ink3, Ink4, WhiteSoft4, Attempt.Plain2 })
            {
                string t = Rd.Text(ocr, f, rect, a);
                Match m = Regex.Match(t, @"\+\s*(\d[\d,]*)|(?<![A-Za-z0-9])(\d[\d,]*)\s*$");
                if (!m.Success) { if (Regex.IsMatch(t, @"^\W*[-–—]\W*$")) dashes++; continue; }
                long v;
                if (!long.TryParse((m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture, out v)) continue;
                int i = counts.FindIndex(c => c.Key == v);
                if (i < 0) counts.Add(new KeyValuePair<long, int>(v, 1)); else counts[i] = new KeyValuePair<long, int>(v, counts[i].Value + 1);
            }
            if (counts.Count > 0)
            {
                long top = counts.OrderByDescending(c => c.Value).First().Key;
                // The white ink often drops the leading digits of a long number ("+47,800" read as "+ 800"): when another reading ends in the same digits and is
                // longer, that one is the whole number.
                string topDigits = top.ToString(CultureInfo.InvariantCulture);
                foreach (var c in counts.OrderByDescending(c => c.Key))
                {
                    string d = c.Key.ToString(CultureInfo.InvariantCulture);
                    if (c.Key > top && d.Length <= topDigits.Length + 3 && d.EndsWith(topDigits, StringComparison.Ordinal)) { top = c.Key; break; }
                }
                points = top;
                return true;
            }
            if (dashes > 0) { variable = true; return true; }
            // The dash of a row whose points depend on the result is drawn as a small outlined bar that OCR does not read: a short, wide blob of dark pixels
            // (a digit is much taller than 16 px).
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            Rect r = rect.Intersect(f.Bounds);
            for (int y = r.Y; y < r.Bottom; y++)
                for (int x = r.X; x < r.Right; x++)
                {
                    var p = f.Px(x, y);
                    if (p.r < 70 && p.g < 70 && p.b < 70) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
                }
            int w = x1 - x0 + 1, h = y1 - y0 + 1;
            if (x1 >= 0 && w >= 8 && w <= 40 && h >= 4 && h <= 16 && w > h) { variable = true; return true; }
            return false;
        }

        static WarRowsRead ReadWarRows(Frame f, IOcr ocr, WarList list, string what)
        {
            var read = new WarRowsRead();
            int clipped;
            foreach (Rect row in WarRowRects(f, list, out clipped))
            {
                string name = WarVoteRowName(ocr, f, Rect.FromEdges(list.NameLeft, row.Y + 4, list.NameRight, row.Bottom - 4));
                if (name == null) { read.Clipped++; read.Note("a row at y " + row.Y + " has no readable name: skipped"); continue; }
                long? points; bool variable;
                bool got = WarReadPoints(ocr, f, Rect.FromEdges(list.PointsLeft, row.Y + 2, list.PointsRight, row.Bottom - 2), out points, out variable);
                if (!got) read.Note("the points of '" + name + "' were not read");
                read.Rows.Add(new WarAction { Name = name, Points = points, Variable = variable, Rect = row });
            }
            read.Clipped += clipped;
            // more than a row's height (pitch about 81 px on the page, 75 in a popup) of empty list under the last row: nothing follows it
            read.ListEnds = read.Clipped == 0 && read.Rows.Count > 0 && list.Bottom - read.Rows[read.Rows.Count - 1].Rect.Bottom >= 100;
            read.Confidence = read.Rows.Count == 0 ? 0 : Rd.Clamp01(0.6 + 0.4 * read.Rows.Count(r => r.Points.HasValue || r.Variable) / read.Rows.Count);
            if (read.Rows.Count == 0) read.Note("no " + what + " row could be read");
            return read;
        }

        /// <summary>The fully visible action rows of the War page's list (the day's actions).</summary>
        public static WarRowsRead ReadWarPageRows(Frame frame, IOcr ocr)
        {
            var empty = new WarRowsRead();
            Frame f = Prep(frame, empty);
            if (f == null) return empty;
            if (ocr == null) { empty.Note("no text recognition available"); empty.Confidence = 0; return empty; }
            Classification page = new ScreenClassifier(ocr).Classify(f);
            if (page.Id != ScreenId.ClanWar || page.Confidence < ScreenClassifier.Trusted) { empty.Note("this frame is not the clan War page (" + page + ")"); empty.Confidence = 0; return empty; }
            return ReadWarRows(f, ocr, WarPageList, "action");
        }

        // ---------------------------------------------------------------- War Results

        static readonly Rect WarResultsOurSide = new Rect(180, 660, 340, 100), WarResultsTheirSide = new Rect(560, 660, 340, 100);

        /// <summary>
        /// Reads the War Results table: for each row its day, the points that day is worth, the winner's tag and whether it has an MVP.
        /// <paramref name="ourTag"/> and <paramref name="theirTag"/> (from the War page's header) make a slightly misread winner snap to the right clan.
        /// </summary>
        public static WarResultsInfo ReadWarResults(Frame frame, IOcr ocr, string ourTag = null, string theirTag = null)
        {
            var info = new WarResultsInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            if (ocr == null) { info.Note("no text recognition available"); info.Confidence = 0; return info; }
            Classification page = new ScreenClassifier(ocr).Classify(f);
            if (page.Id != ScreenId.WarResults || page.Confidence < ScreenClassifier.Trusted) { info.Note("this frame is not the War Results popup (" + page + ")"); info.Confidence = 0; return info; }

            info.OurTag = ourTag ?? WarSideTag(f, ocr, WarResultsOurSide);
            info.TheirTag = theirTag ?? WarSideTag(f, ocr, WarResultsTheirSide);

            // the table rows: grey bars from x 175 to 905, each 84 px tall, 98 px apart
            int y = 880; int day = 0;
            while (y < 1500)
            {
                if (!(WarRowGrey(f, 182, y) && WarRowGrey(f, 898, y))) { y++; continue; }
                int start = y;
                while (y < 1500 && WarRowGrey(f, 182, y) && WarRowGrey(f, 898, y)) y++;
                if (y - start < 60 || y - start > 110) continue;
                day++;
                var row = new WarDayRow { Day = day, Rect = Rect.FromEdges(175, start, 905, y) };
                ReadWarResultRow(f, ocr, row, info);
                info.Days.Add(row);
            }
            if (info.Days.Count == 0) { info.Confidence = 0; info.Note("no day row could be read"); return info; }
            info.Confidence = Rd.Clamp01(0.5 + 0.5 * info.Days.Count(d => d.WinningPoints.HasValue) / info.Days.Count);
            return info;
        }

        static string WarSideTag(Frame f, IOcr ocr, Rect side)
        {
            return WarVote(ocr, f, side, t => { Match m = Regex.Match(WarRepairTag(t), @"\[([A-Za-z0-9]{2,9})\]"); return m.Success ? m.Groups[1].Value : null; }, 2, Attempt.White3, Attempt.Invert2, Attempt.White2, Attempt.Plain3);
        }

        static void ReadWarResultRow(Frame f, IOcr ocr, WarDayRow row, WarResultsInfo info)
        {
            // "Day 1 1 [HOLD]": the day, the points, the winner, read as white ink on the grey row (the points alone are not read: a lone digit has no context)
            Rect text = new Rect(190, row.Rect.Y, 550, row.Rect.Height);
            var points = new List<long>(); var winners = new List<string>();
            foreach (Attempt a in new[] { Ink3, Ink4, Ink2, WhiteSoft4 })
            {
                string t = Rd.Text(ocr, f, text, a);
                Match m = Regex.Match(t, @"^\W*D[a-z]{1,2}\s*[0-9lI]\s+(\d{1,4})\b\s*(.*)$");
                if (!m.Success) continue;
                points.Add(long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
                string w = WarRepairTag(Rd.Tidy(m.Groups[2].Value));
                Match tag = Regex.Match(w, @"\[?\s*([A-Za-z0-9]{2,9})\s*\]?");
                if (tag.Success && w.Length > 0) winners.Add(tag.Groups[1].Value);
                if (points.Count >= 2 && points.Distinct().Count() == 1) break;
            }
            if (points.Count > 0) row.WinningPoints = points.GroupBy(p => p).OrderByDescending(g => g.Count()).First().Key;
            else info.Note("the winning points of day " + row.Day + " were not read");
            if (winners.Count > 0)
            {
                string w = winners.GroupBy(s => s).OrderByDescending(g => g.Count()).ThenBy(g => winners.IndexOf(g.Key)).First().Key;
                row.Winner = SnapTag(w, info.OurTag, info.TheirTag);
            }
            // an MVP avatar is artwork on the right of the row: plenty of colourful pixels on the grey
            row.HasMvp = Px.Fraction(f, new Rect(776, row.Rect.Y + 6, 80, row.Rect.Height - 12), A.Saturated) >= 0.12;
        }

        /// <summary>A winner's tag read with slips ("HOLD" for "[HOLDI") becomes the clan's own spelling.</summary>
        internal static string SnapTag(string read, string ours, string theirs)
        {
            if (string.IsNullOrEmpty(read)) return read;
            string best = read; int bestDist = int.MaxValue;
            foreach (string known in new[] { ours, theirs })
            {
                if (string.IsNullOrEmpty(known)) continue;
                int d = Fuzzy.Whole(read, known);
                if (d < bestDist && d <= Math.Max(1, known.Length / 4)) { bestDist = d; best = known; }
            }
            return best;
        }

        // ---------------------------------------------------------------- Day N Actions

        /// <summary>One page of the "Day N Actions" popup: the day, the fully visible rows and, on a finished day, the Result line.</summary>
        public static WarDayInfo ReadWarDay(Frame frame, IOcr ocr)
        {
            var info = new WarDayInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            if (ocr == null) { info.Note("no text recognition available"); info.Confidence = 0; return info; }
            Classification page = new ScreenClassifier(ocr).Classify(f);
            if (page.Id != ScreenId.WarDay || page.Confidence < ScreenClassifier.Trusted) { info.Note("this frame is not a Day Actions popup (" + page + ")"); info.Confidence = 0; return info; }

            info.Day = WarVoteInt(ocr, f, new Rect(300, 465, 480, 60), t => { Match m = Regex.Match(t, @"D[a-z]{1,2}\s*(\d{1,2})\s*Act"); return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : (int?)null; }, 2,
                Attempt.Plain2, Attempt.White2, Attempt.Plain3, Attempt.Invert2);
            info.Rows = ReadWarRows(f, ocr, WarDayList, "action");

            // the Result block under the list of a finished day: "Result" and "[HOLD] 461,959 vs 0 [ASHEN]" in the clans' colours
            bool label = Fuzzy.Contains(Rd.Text(ocr, f, new Rect(150, 1290, 780, 45), Attempt.Plain2), "result") || Fuzzy.Contains(Rd.Text(ocr, f, new Rect(150, 1290, 780, 45), Attempt.Plain3), "result");
            if (label) ReadWarResultLine(f, ocr, info);
            info.Confidence = info.Rows.Rows.Count == 0 && !info.HasResult ? 0 : Rd.Clamp01(0.4 + 0.3 * (info.Day.HasValue ? 1 : 0) + 0.3 * info.Rows.Confidence);
            return info;
        }

        /// <summary>The Result line of a finished day, across the popup: "[HOLD] 1,330,568 vs 0 [ASHEN]" (blue, black "vs", red).</summary>
        static readonly Rect WarResultLine = new Rect(160, 1338, 760, 60);

        /// <summary>
        /// Reads the Result line. Each score is read in its own colour first: the blue glyphs after the gap behind our tag, the red glyphs before the
        /// gap in front of theirs. Windows OCR drops some numbers in the line as it is: day 3's "[HOLD] 1,330,568 vs 0" came back as "[HOLD] vs 0"
        /// (live 2026-11-15, research\live-w15), so day 3's result was never filled in. The line's text is the fallback for each score, and gives
        /// the tags.
        /// </summary>
        static void ReadWarResultLine(Frame f, IOcr ocr, WarDayInfo info)
        {
            info.HasResult = true;
            double? oursInk = WhiteNumbers.ReadGroupedNumber(ocr, f, WarResultLine, WhiteNumbers.BlueInk, afterWidestGap: true);
            double? theirsInk = WhiteNumbers.ReadGroupedNumber(ocr, f, WarResultLine, WhiteNumbers.RedInk, beforeWidestGap: true);
            double? oursText = null, theirsText = null;
            foreach (Attempt a in new[] { Attempt.Plain2, Attempt.Invert2, Attempt.Plain3, Plain4 })
            {
                string t = WarRepairTag(Rd.Tidy(Rd.Text(ocr, f, WarResultLine, a)));
                Match m = Regex.Match(t, @"^\W*([A-Za-z0-9]{2,9})\W{0,2}\s*([0-9][0-9,'.]*)?\s*vs\s*([0-9OoDd][0-9,'.]*)\s*\W?\s*([A-Za-z0-9]{2,9})?");
                if (!m.Success) continue;
                if (info.ResultOurTag == null) info.ResultOurTag = m.Groups[1].Value;
                if (info.ResultTheirTag == null && m.Groups[4].Success) info.ResultTheirTag = m.Groups[4].Value;
                double? o = m.Groups[2].Success ? WarNumber(m.Groups[2].Value) : null, th = WarNumber(m.Groups[3].Value.Replace('D', '0').Replace('d', '0'));
                if (!oursText.HasValue && o.HasValue) oursText = o;
                if (!theirsText.HasValue && th.HasValue) theirsText = th;
                if (oursText.HasValue && theirsText.HasValue) break;
            }
            info.ResultOurPoints = oursInk ?? oursText;
            info.ResultTheirPoints = theirsInk ?? theirsText;
            if (oursInk.HasValue && oursText.HasValue && oursInk.Value != oursText.Value) info.Note("our Result score read " + oursInk.Value + " by its colour and " + oursText.Value + " as text; the colour reading is used");
            if (!info.ResultOurPoints.HasValue || !info.ResultTheirPoints.HasValue) info.Note("the day's Result line was not read");
        }

        // ---------------------------------------------------------------- Rewards

        static readonly Rect WarTotalBox = new Rect(200, 520, 680, 60), WarOutlookBox = new Rect(200, 1000, 680, 130), WarCollectBox = new Rect(430, 1330, 220, 80), WarCollectTimer = new Rect(470, 1362, 140, 44),
            WarCollectedBox = new Rect(340, 1378, 400, 52);
        static readonly int[] WarRewardX = { 228, 442, 658 }, WarRewardY = { 1168, 1220 };

        /// <summary>The Collect button of the War Rewards popup (the grey "Collect in: 4d 15h" button measured 430..650 x 1330..1415 on 2026-11-11).</summary>
        public static readonly Rect WarCollectButton = new Rect(425, 1325, 230, 95);
        /// <summary>The dark panel (14,17,27) left and right of the Collect button: plain on every capture (the info i stands at about 725, between them).</summary>
        static readonly Rect WarCollectLeftOf = new Rect(165, 1320, 245, 100), WarCollectRightOf = new Rect(765, 1320, 150, 100);

        /// <summary>
        /// 0.3.14 (the owner, 2026-11-16: yes to collecting the war rewards). Null when the War Rewards popup shows a war that is OVER and one blue Collect button
        /// with nothing to pay; otherwise the reason it must not be pressed. All of these must hold:
        /// <list type="bullet">
        /// <item>the frame is the War Rewards popup (trusted);</item>
        /// <item>the text above the rewards says the war was won or lost ("Your clan won this week's War! Collect the following ..."), not "currently winning ...
        /// when the war ends";</item>
        /// <item>the button is blue and reads Collect, without a time, a number, "Collect in" or "collected";</item>
        /// <item>no pink gem mark on or around it;</item>
        /// <item>the dark panel left and right of it is plain (no second button, no price tag).</item>
        /// </list>
        /// The blue button after a war has not been seen live yet (on 2026-11-16 the owner had collected by hand), so nothing is assumed beyond this.
        /// </summary>
        public static string WarCollectProblem(Frame frame, IOcr ocr)
        {
            Frame f;
            if (frame == null || !frame.TryNormalise(out f)) return "the frame is not a 9:16 portrait game frame";
            if (ocr == null) return "no text recognition available to read the Collect button";
            Classification page = new ScreenClassifier(ocr).Classify(f);
            if (page.Id != ScreenId.WarRewards || page.Confidence < ScreenClassifier.Trusted) return "this is not the War Rewards popup (" + page + ")";

            // the button: blue (the white label takes part of it), no pink gem on or around it, nothing else in the panel beside it
            if (Px.Fraction(f, new Rect(440, 1335, 200, 60), Px.BrightBlue) < 0.45) return "the Collect button is not blue (grey means the war is not over or the rewards were taken)";
            if (Px.Count(f, WarCollectButton.Inflate(30), Px.PinkGem) > SafeInput.GemPixelLimit) return "a pink gem mark is on or near the Collect button";
            if (Px.Fraction(f, WarCollectLeftOf, Px.NearBlack) < 0.97 || Px.Fraction(f, WarCollectRightOf, Px.NearBlack) < 0.97) return "something else stands beside the Collect button (a second button or a price)";

            // the war is over: the after-war wording, never the running war's
            string outlook = "";
            foreach (Attempt a in new[] { Attempt.Plain3, Attempt.Plain2, Attempt.White2, Attempt.Invert2 })
            {
                string t = Rd.Tidy(Rd.Text(ocr, f, WarOutlookBox, a));
                if (Fuzzy.Contains(t, "currently") || Fuzzy.Contains(t, "when the war ends")) return "the popup says the war is still running ('" + t + "')";
                if (Fuzzy.Contains(t, "won this") || Fuzzy.Contains(t, "lost this")) { outlook = t; break; }
            }
            if (outlook.Length == 0) return "the popup does not say the war was won or lost";

            // the label: Collect, and nothing that is a time, a number or another state
            bool collect = false;
            foreach (Attempt a in new[] { Attempt.White2, Attempt.Plain2, Attempt.Invert2, Attempt.Plain3 })
            {
                string t = Rd.Tidy(Rd.Text(ocr, f, WarCollectBox, a));
                if (t.Length == 0) continue;
                TimeSpan d;
                if (Fuzzy.Contains(t, "collect in") || TextUtil.TryFindDuration(t, out d)) return "the button shows a time ('" + t + "')";
                if (Fuzzy.Contains(t, "collected")) return "the button says the rewards were collected ('" + t + "')";
                if (Fuzzy.Contains(t, "collect"))
                {
                    if (t.Any(char.IsDigit)) return "the button shows a number next to Collect ('" + t + "')";
                    collect = true;
                    break;
                }
            }
            return collect ? null : "the button does not read Collect";
        }

        /// <summary>The War Rewards popup: total points, whether the clan is winning or losing now, the rewards that outlook pays and the "Collect in" timer. The milestone track (it scrolls sideways) is not read.</summary>
        public static WarRewardsInfo ReadWarRewards(Frame frame, IOcr ocr)
        {
            var info = new WarRewardsInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            if (ocr == null) { info.Note("no text recognition available"); info.Confidence = 0; return info; }
            Classification page = new ScreenClassifier(ocr).Classify(f);
            if (page.Id != ScreenId.WarRewards || page.Confidence < ScreenClassifier.Trusted) { info.Note("this frame is not the War Rewards popup (" + page + ")"); info.Confidence = 0; return info; }

            string total = WarVote(ocr, f, WarTotalBox, t => { Match m = Regex.Match(t, @"[Tt]otal.{0,20}?(\d[\d,'.]*)\s*$"); double? v = m.Success ? WarNumber(m.Groups[1].Value) : null; return v.HasValue ? ((long)v.Value).ToString(CultureInfo.InvariantCulture) : null; }, 2,
                Attempt.Plain2, Attempt.Invert2, Attempt.Plain3, Attempt.White2);
            if (total != null) info.TotalPoints = double.Parse(total, CultureInfo.InvariantCulture);

            string outlook = null;
            foreach (Attempt a in new[] { Attempt.Plain3, Attempt.Plain2, Attempt.White2, Attempt.Invert2 })
            {
                string t = Rd.Tidy(Rd.Text(ocr, f, WarOutlookBox, a));
                if (t.Length < 8) continue;
                if (outlook == null || t.Length > outlook.Length) outlook = t;
                if (Fuzzy.Contains(t, "currently winning")) { info.Outlook = "winning"; break; }
                if (Fuzzy.Contains(t, "currently losing")) { info.Outlook = "losing"; break; }
                // after the war (live 2026-11-16): "Your clan won this week's War! Collect the following Tier-E rewards:"
                if (Fuzzy.Contains(t, "clan won this")) { info.Outlook = "won"; break; }
                if (Fuzzy.Contains(t, "clan lost this")) { info.Outlook = "lost"; break; }
            }
            if (info.Outlook == null && outlook != null)
            {
                if (Fuzzy.Contains(outlook, "winning")) info.Outlook = "winning"; else if (Fuzzy.Contains(outlook, "losing")) info.Outlook = "losing";
                else if (Fuzzy.Contains(outlook, "won this")) info.Outlook = "won"; else if (Fuzzy.Contains(outlook, "lost this")) info.Outlook = "lost";
            }
            info.OutlookText = outlook;

            // the rewards: three columns by two rows; the amount is the last number of each cell (the icon in front is read as junk now and then)
            for (int row = 0; row < WarRewardY.Length; row++)
                for (int col = 0; col < WarRewardX.Length; col++)
                {
                    var cell = new Rect(WarRewardX[col], WarRewardY[row], 200, 52);
                    int index = row * WarRewardX.Length + col;
                    string amount = WarVote(ocr, f, cell, t =>
                    {
                        Match m = Regex.Match(t, @"(\d[\d,]*(?:\.\d+)?\s?[kmb]?)\s*$", RegexOptions.IgnoreCase);
                        double v;
                        return m.Success && Parse.TryAmount(m.Groups[1].Value.Replace(" ", ""), out v) ? v.ToString("R", CultureInfo.InvariantCulture) : null;
                    }, 2, Attempt.White2, Attempt.Invert2, Attempt.White3, Attempt.Plain2, Attempt.Plain3);
                    if (amount == null) continue;
                    info.Rewards.Add(new WarRewardAmount { Index = index, Amount = double.Parse(amount, CultureInfo.InvariantCulture) });
                }
            for (int i = 0; i < info.Rewards.Count; i++)
                info.Rewards[i].Name = info.Rewards.Count == WarRewardNames.Length ? WarRewardNames[info.Rewards[i].Index] : "reward " + (info.Rewards[i].Index + 1);

            info.CollectReady = Px.Fraction(f, new Rect(440, 1335, 200, 60), Px.BrightBlue) >= 0.3;
            if (!info.CollectReady)
            {
                // after the war, once they are taken: white "Rewards collected!" where the Collect button was (live 2026-11-16)
                foreach (Attempt a in new[] { Attempt.Plain2, Attempt.White2, Attempt.Invert2 })
                    if (Fuzzy.Contains(Rd.Text(ocr, f, WarCollectedBox, a), "rewards collected")) { info.Collected = true; break; }
            }
            if (!info.CollectReady && !info.Collected)
            {
                bool label = false;
                foreach (Attempt a in new[] { Attempt.Plain2, Attempt.Plain3 }) label |= Fuzzy.Contains(Rd.Text(ocr, f, WarCollectBox, a), "collect in");
                if (label) info.CollectIn = WarVoteTimer(ocr, f, WarCollectTimer, Plain4, Attempt.Plain2, Green3, Attempt.Plain3);
            }

            double c = 0.3;
            if (info.TotalPoints.HasValue) c += 0.2;
            if (info.Outlook != null) c += 0.2;
            if (info.Rewards.Count > 0) c += 0.2;
            if (info.CollectIn.HasValue || info.CollectReady || info.Collected) c += 0.1;
            info.Confidence = Rd.Clamp01(c);
            if (!info.TotalPoints.HasValue) info.Note("the total points were not read");
            if (info.Rewards.Count == 0) info.Note("no reward amount was read");
            return info;
        }
    }
}
