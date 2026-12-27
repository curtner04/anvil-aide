using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>
    /// Screen readers: pure functions of a frame and an <see cref="IOcr"/>, each returning a typed result with a confidence. A reader
    /// never throws on bad pixels or OCR trouble; fields it cannot read stay null/Unknown and the confidence drops. Where Windows OCR
    /// is known to misread a field (a slash read as a digit, a percent sign read as "0/0"), the repair is applied and noted.
    /// </summary>
    public static partial class Readers
    {
        static Frame Prep(Frame frame, ReadResult result)
        {
            Frame f;
            if (frame != null && frame.TryNormalise(out f)) return f;
            result.Note("the frame is not a 9:16 portrait game frame");
            result.Confidence = 0;
            return null;
        }

        /// <summary>True for a reading like "164m", "32.6m" or "7m": a power always carries a k/m/b/t/q suffix.</summary>
        static bool HasMagnitude(string text)
        {
            return text != null && Regex.IsMatch(text, @"\d\s?[kmbtq]", RegexOptions.IgnoreCase);
        }

        /// <summary>
        /// True (with the result zeroed and a note) when the popup's red close button is not where this popup draws it: the frame is a
        /// different screen, and a reader that only samples colours would otherwise report a "Win" on the green Home page.
        /// </summary>
        static bool NotThisPopup(Frame f, int closeY, string what, ReadResult result)
        {
            if (new FrameFacts(f, null).CloseButtonAt(closeY)) return false;
            result.Note("this frame is not the " + what + " popup (no close button at y " + closeY + ")");
            result.Confidence = 0;
            return true;
        }

        static double Share(int got, int total) { return total <= 0 ? 0 : Math.Round((double)got / total, 2); }

        // ================================================================ offline reward

        /// <summary>The Offline Reward popup: collection time, rates, totals and whether Collect is still blue.</summary>
        public static OfflineRewardInfo OfflineReward(Frame frame, IOcr ocr)
        {
            var info = new OfflineRewardInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            int got = 0;

            // The whole line: "Collection time: 11h 40m (max)" is wider than a time that is still counting and reaches past x 740 on both sides.
            string timeText = Rd.First(ocr, f, new Rect(150, 535, 780, 50), s => { TimeSpan t; bool m; return TryCollectionTime(s, out t, out m); }, Attempt.Plain2, Attempt.White2, Attempt.Plain3);
            TimeSpan time; bool atMax;
            if (TryCollectionTime(timeText, out time, out atMax)) { info.CollectionTime = time; info.AtMax = atMax; got++; } else info.Note("collection time not read ('" + timeText + "')");

            double v; char unit;
            string crownRate = Rd.First(ocr, f, new Rect(385, 722, 125, 52), s => { double a; char u; return TextUtil.TryRate(s, out a, out u); }, Attempt.White2, Attempt.Plain2, Attempt.White3, Attempt.Plain3);
            if (TextUtil.TryRate(crownRate, out v, out unit)) { info.CrownsPerSecond = v * (unit == 's' ? 1 : unit == 'm' ? 1.0 / 60 : 1.0 / 3600); got++; } else info.Note("crown rate not read ('" + crownRate + "')");
            string hammerRate = Rd.First(ocr, f, new Rect(580, 722, 125, 52), s => { double a; char u; return TextUtil.TryRate(s, out a, out u); }, Attempt.White2, Attempt.Plain2, Attempt.White3, Attempt.Plain3);
            if (TextUtil.TryRate(hammerRate, out v, out unit)) { info.HammersPerMinute = v * (unit == 'm' ? 1 : unit == 's' ? 60 : 1.0 / 60); got++; } else info.Note("hammer rate not read ('" + hammerRate + "')");

            string totals = Rd.First(ocr, f, new Rect(190, 1035, 700, 90), s => TextUtil.FindAmounts(s).Count == 2, Attempt.White2, Attempt.Invert2, Attempt.White3, Attempt.Plain3);
            List<double> amounts = TextUtil.FindAmounts(totals);
            if (amounts.Count >= 2) { info.Crowns = amounts[0]; info.Hammers = amounts[1]; got++; } else info.Note("totals not read ('" + totals + "')");

            Rect button = new Rect(440, 1215, 200, 60);
            if (Px.Fraction(f, button, Px.BrightBlue) >= 0.3) { info.Collect = CollectState.Collectable; got++; }
            else if (Px.Fraction(f, button, A.ButtonBlueOrGrey) >= 0.3) { info.Collect = CollectState.Collected; got++; }
            else info.Note("the Collect button was not recognised");
            info.Confidence = Share(got, 5);
            return info;
        }

        static readonly System.Text.RegularExpressions.Regex ZeroMinutes = new System.Text.RegularExpressions.Regex(@"(?<=\dh\s*)[Oo](?=\s*m(?![a-z]))", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>The popup's collection time. A whole hour reads "4h 0m", and OCR often gives the lone zero as a letter ("4h Om"); that zero is repaired here only.</summary>
        internal static bool TryCollectionTime(string text, out TimeSpan time)
        {
            bool atMax;
            return TryCollectionTime(text, out time, out atMax);
        }

        /// <summary>"(max)" after the time (live 2026-11-18: "11h 40m (max)"), as OCR gives it: "(max)", "(max", "(rnax)", "(MAX)".</summary>
        /// <summary>A one that OCR gave as a letter in an hour or minute count ("Ilh 40m" for "11h 40m"); only right before h or m, never inside a word.</summary>
        static readonly System.Text.RegularExpressions.Regex OneAsLetter = new System.Text.RegularExpressions.Regex(@"(?<![A-Za-z0-9])[0-9Il|]*[Il|][0-9Il|]*(?=[hm](?![a-z]))", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        static readonly System.Text.RegularExpressions.Regex MaxMark = new System.Text.RegularExpressions.Regex(@"[\(\[\{]\s*(?:m|rn)\s*[a@]\s*[x×]\s*[\)\]\}]?", System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// The collection time, and whether the game marks it "(max)". Without this the parser took the bracket as the timer and read "max", so a
        /// full reward was never read and never collected (live 2026-11-18, only-when-full on).
        /// </summary>
        internal static bool TryCollectionTime(string text, out TimeSpan time, out bool atMax)
        {
            string s = text ?? "";
            atMax = MaxMark.IsMatch(s);
            if (atMax) s = MaxMark.Replace(s, " ").Trim();
            s = OneAsLetter.Replace(s, m => m.Value.Replace('I', '1').Replace('l', '1').Replace('|', '1'));
            if (Parse.TryDuration(ZeroMinutes.Replace(s, "0"), out time)) return true;
            // the label's colon not read ("Collection time 11h 40m"): the time is what follows "time"
            int at = s.LastIndexOf("time", StringComparison.OrdinalIgnoreCase);
            if (at >= 0 && Parse.TryDuration(ZeroMinutes.Replace(s.Substring(at + 4).Trim(' ', ':', ';', '.'), "0"), out time)) return true;
            atMax = false;
            return false;
        }

        // ================================================================ pets

        /// <summary>
        /// The centres of the lamps over the egg slots (0.6.19): the dark shade of each lamp crosses <see cref="Layout.PetLampY"/> as two short runs about
        /// 50 px apart (x 297..346 over the first of three slots, live 2026-12-07). The navy band behind them is not counted (its blue is far above its red).
        /// </summary>
        public static List<int> PetLampCentres(Frame frame)
        {
            var centres = new List<int>();
            Frame f;
            if (frame == null || !frame.TryNormalise(out f)) return centres;
            int first = -1, last = -1;
            for (int x = 150; x <= 960; x++)
            {
                var p = f.Px(x, Layout.PetLampY);
                bool shade = p.r < 90 && Math.Abs(p.r - p.b) < 20;
                if (!shade) continue;
                if (first >= 0 && x - last > 60) { if (last - first >= 35 && last - first <= 65) centres.Add((first + last + 1) / 2); first = -1; }
                if (first < 0) first = x;
                last = x;
            }
            if (first >= 0 && last - first >= 35 && last - first <= 65) centres.Add((first + last + 1) / 2);
            return centres;
        }

        /// <summary>
        /// How many egg slots the Pets tab shows (0.6.19): 2, or 3 once the third slot is unlocked, told by the lamps over them (<see cref="PetLampCentres"/>);
        /// 0 when the lamps match no known layout. Nothing on the slot row is tapped while the layout is unknown.
        /// </summary>
        public static int EggSlotCount(Frame frame)
        {
            List<int> lamps = PetLampCentres(frame);
            foreach (int n in Layout.PetSlotCounts)
            {
                if (lamps.Count != n) continue;
                bool all = true;
                for (int i = 0; i < n && all; i++) all = Math.Abs(lamps[i] - Layout.PetSlotCentreX(i, n)) <= 10;
                if (all) return n;
            }
            return 0;
        }

        /// <summary>The egg slots of the Pets tab, left to right (two, or three once the third is unlocked).</summary>
        public static PetsInfo Pets(Frame frame, IOcr ocr)
        {
            var info = new PetsInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            int n = EggSlotCount(f);
            if (n == 0)
            {
                info.Note("the egg slot row matches no known layout (lamps at " + string.Join(", ", PetLampCentres(f)) + ")");
                info.Confidence = 0;
                return info;
            }
            int known = 0;
            for (int i = 0; i < n; i++)
            {
                EggSlot s = ReadSlot(f, ocr, Layout.PetSlotLabel(i, n));
                info.Slots.Add(s);
                if (s.State != SlotState.Unknown) known++;
                else info.Note(PetsInfo.SlotName(i, n) + " slot label not read ('" + s.Text + "')");
            }
            info.Confidence = known / (double)n;
            return info;
        }

        static EggSlot ReadSlot(Frame f, IOcr ocr, Rect label)
        {
            var slot = new EggSlot { State = SlotState.Unknown, Text = "" };
            bool green = Px.Fraction(f, label, Px.BrightGreen) >= 0.04;
            // A white timer ("1h 56m"): read the white ink first, because plain OCR drops a short "1h" and would report 56m.
            if (!green)
            {
                TimeSpan d; string whiteText;
                if (WhiteNumbers.TryReadDuration(ocr, f, label, out d, out whiteText))
                {
                    slot.State = SlotState.Timer; slot.Remaining = d; slot.Text = whiteText;
                    return slot;
                }
            }
            foreach (Attempt a in new[] { Attempt.Plain2, Attempt.White2, Attempt.Plain3, Attempt.Invert2 })
            {
                string text = Rd.Text(ocr, f, label, a);
                if (slot.Text.Length == 0) slot.Text = text;
                TimeSpan t;
                if (Fuzzy.Contains(text, "ready")) { slot.State = SlotState.Ready; slot.Text = text; return slot; }
                if (Fuzzy.Contains(text, "empty")) { slot.State = SlotState.Empty; slot.Text = text; return slot; }
                if (TextUtil.TryFindDuration(text, out t) && t > TimeSpan.Zero) { slot.State = SlotState.Timer; slot.Remaining = t; slot.Text = text; return slot; }
            }
            if (green) { slot.State = SlotState.Ready; }   // green label, text unreadable: the only green label is "Ready!"
            return slot;
        }

        /// <summary>The egg popup (ready egg, hatching egg or the empty-slot offer).</summary>
        public static EggInfo EggPopup(Frame frame, IOcr ocr)
        {
            var info = new EggInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            int got = 0;

            OcrLine[] lines = Rd.Lines(ocr, f, new Rect(345, 830, 560, 150), Attempt.Plain2);
            if (lines.Length < 2) lines = Rd.Lines(ocr, f, new Rect(345, 830, 560, 150), Attempt.Invert2);
            string all = string.Join(" ", lines.Select(l => l.Text));
            foreach (OcrLine l in lines)
            {
                Match m = Regex.Match(l.Text, @"^[\[\(\{]\s*(\w+)\s*[\]\)\}]\s*(.*)$");
                if (m.Success && info.Name == null)
                {
                    info.Rarity = char.ToUpperInvariant(m.Groups[1].Value[0]) + m.Groups[1].Value.Substring(1).ToLowerInvariant();
                    info.Name = "[" + info.Rarity + "] " + (m.Groups[2].Value.Length > 0 ? Rd.Tidy(m.Groups[2].Value) : "Egg");
                    got++;
                }
            }
            if (info.Name == null) info.Note("egg name not read ('" + all + "')");
            int hatch = all.IndexOf("hatch", StringComparison.OrdinalIgnoreCase);
            TimeSpan t;
            if (hatch > 0 && TextUtil.TryFindDuration(all.Substring(0, hatch).Replace(" to", ""), out t)) { info.HatchTime = t; got++; }
            else info.Note("hatch time not read");

            string progress = Rd.Text(ocr, f, new Rect(345, 1000, 560, 130), Attempt.Plain2);
            bool inProgress = Fuzzy.Contains(progress, "hatching in progress");
            bool complete = Fuzzy.Contains(progress, "complete");
            bool barBlue = Px.Fraction(f, new Rect(380, 1060, 320, 55), Px.BrightBlue) >= 0.5;
            // a blue button is not enough: while an egg hatches the same place may hold a paid Skip button, so the word must read "Hatch"
            info.HatchButton = Px.Fraction(f, new Rect(440, 1215, 200, 40), Px.BrightBlue) >= 0.4
                && Rd.FirstLine(ocr, f, new Rect(440, 1195, 200, 80), t => Fuzzy.Contains(t, "hatch"), Attempt.Plain2, Attempt.White2, Attempt.Plain3) != null;
            info.SlotsFull = Fuzzy.Contains(Rd.Text(ocr, f, new Rect(345, 1095, 560, 70), Attempt.Plain2), "slots full");
            if (info.SlotsFull) info.HatchButton = false;   // the grey Hatch of a list egg while both slots are busy
            if (inProgress || barBlue) info.Kind = complete ? EggPopupKind.ReadyEgg : EggPopupKind.HatchingEgg;
            else info.Kind = info.HatchButton ? EggPopupKind.EmptySlot : EggPopupKind.Unknown;
            if (info.Kind != EggPopupKind.Unknown) got++; else info.Note("could not tell the popup kind");
            info.Confidence = Share(got, 3);
            return info;
        }

        // ================================================================ tech tree root

        /// <summary>Where the "n/5" level label sits on a tech node panel.</summary>
        public static readonly Rect TechPanelLevelRect = new Rect(190, 788, 60, 36);

        /// <summary>
        /// Plug-in point for the tree wave's glyph label reader: given the frame and <see cref="TechPanelLevelRect"/> it returns
        /// (level, max level) or null. Until one is set, <see cref="TechPanelInfo.Level"/> stays unknown (never a guess).
        /// </summary>
        public static Func<Frame, Rect, Tuple<int, int>> TechPanelLevelReader { get; set; }

        static readonly string[] TreeNames = { "Forge", "Power", "Skills, Pets & Tech", "Sigma" };

        /// <summary>The cards of the Tech Tree root: name, percentage, running research time or "(Complete)".</summary>
        public static TechRootInfo TechRoot(Frame frame, IOcr ocr)
        {
            var info = new TechRootInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            int present = 0, good = 0;
            for (int i = 0; i < 4; i++)
            {
                int cx = 335 + 410 * (i % 2), top = 260 + 352 * (i / 2);
                var card = new TechCard { Index = i };
                card.Present = Px.Fraction(f, new Rect(cx - 150, top, 300, 55), A.Dark) >= 0.5;
                info.Cards.Add(card);
                if (!card.Present) continue;
                present++;
                Rect region = new Rect(cx - 165, top - 10, 330, 300);
                OcrLine[] lines = Rd.Lines(ocr, f, region, Attempt.Plain2).OrderBy(l => l.Rect.Y).ToArray();
                card.Text = string.Join(" | ", lines.Select(l => l.Text));
                if (lines.Length == 0) continue;
                string name = Rd.Tidy(lines[0].Text);
                string best = TreeNames.OrderBy(n => Fuzzy.Whole(n, name)).First();
                card.Name = Fuzzy.Whole(best, name) <= Math.Max(1, best.Length / 4) ? best : name;
                OcrLine percentLine = lines.Skip(1).FirstOrDefault(l => Regex.IsMatch(l.Text, @"\d"));
                if (percentLine != null)
                {
                    double pct;
                    if (TextUtil.TryPercent(percentLine.Text, out pct)) card.Percent = pct;
                    TimeSpan t;
                    if (Fuzzy.Contains(percentLine.Text, "complete") && percentLine.Text.IndexOf('(') >= 0) card.Complete = true;
                    else if (percentLine.Text.IndexOf('(') >= 0 && Parse.TryDuration(percentLine.Text, out t)) card.Remaining = t;
                }
                if (card.Name != null && card.Percent.HasValue) good++;
                else info.Note("card " + i + " not fully read: " + card.Text);
            }
            double potions;
            if (TextUtil.TryFindAmount(Rd.Text(ocr, f, new Rect(100, 45, 160, 48), Attempt.Plain2), out potions)) info.Potions = potions;
            info.Confidence = present == 0 ? 0 : Share(good, present);
            return info;
        }

        // ================================================================ tech node panel

        /// <summary>A tech node's panel (title, effect, status line, research button). The level label is not read (see <see cref="TechPanelInfo.Level"/>).</summary>
        public static TechPanelInfo TechPanel(Frame frame, IOcr ocr)
        {
            var info = new TechPanelInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            int got = 0;

            OcrLine title = Rd.FirstLine(ocr, f, new Rect(290, 675, 640, 55), s => Regex.Matches(s, "[A-Za-z]").Count >= 4, Attempt.White2, Attempt.White3, Attempt.Plain2);
            if (title != null) { info.Title = Rd.FixRomanSuffix(Rd.Tidy(title.Text)); got++; } else info.Note("node title not read");
            string effect = Rd.First(ocr, f, new Rect(290, 725, 640, 50), s => s.IndexOf('(') >= 0 && Regex.Matches(s, "[A-Za-z]").Count >= 4, Attempt.Invert2, Attempt.Plain2, Attempt.White2);
            if (effect.Length > 0) { info.Effect = Rd.Tidy(effect); got++; } else info.Note("node effect not read");

            // status line: the red text above the button
            string status = "";
            if (Px.Fraction(f, new Rect(200, 995, 680, 45), Px.StrongRed) >= 0.01) status = Rd.Tidy(Rd.First(ocr, f, new Rect(200, 995, 680, 45), s => s.Length > 8, Attempt.Plain2, Attempt.Invert2));
            info.Status = status;
            info.AnotherResearchRunning = status.Length > 0 && Fuzzy.Contains(status, "another technology");

            // level label "0/5": plain OCR cannot read it reliably (it returns "615" for 0/5), so only the raw text is kept for diagnostics,
            // unless the tree wave's glyph label reader has been plugged in
            info.LevelText = Rd.Text(ocr, f, TechPanelLevelRect, Attempt.White2);
            var plug = TechPanelLevelReader;
            if (plug != null)
            {
                Tuple<int, int> level = null;
                try { level = plug(f, TechPanelLevelRect); } catch (Exception ex) { info.Note("the level reader failed: " + ex.Message); }
                if (level != null) { info.Level = level.Item1; info.MaxLevel = level.Item2; }
            }

            Rect button = new Rect(440, 1075, 200, 70);
            if (Px.Fraction(f, button, Px.BrightBlue) >= 0.35) info.Button = ResearchButton.Startable;
            else if (Px.Fraction(f, button, A.ButtonGrey) >= 0.35) info.Button = ResearchButton.Blocked;
            else info.Button = ResearchButton.Other;
            string time = Rd.First(ocr, f, new Rect(415, 1040, 250, 62), s => { TimeSpan t; return TextUtil.TryFindDuration(s, out t); }, Attempt.Plain2, Attempt.White2, Attempt.Plain3);
            TimeSpan d;
            if (TextUtil.TryFindDuration(time, out d)) { info.Duration = d; got++; } else info.Note("research time not read ('" + time + "')");
            double? cost = Rd.VoteAmount(ocr, f, new Rect(430, 1095, 230, 60), Attempt.Plain2, Attempt.Plain3, Attempt.White2, Attempt.White3, Attempt.Invert2);
            // 0.5.9: a short cost ("1k") alone in its box comes back empty from every attempt (live 2026-11-27, research\live-w27\w27-research-cost-1k);
            // read with the time above it, as the whole button, it is read
            if (!cost.HasValue && info.Duration.HasValue) cost = CostAfterTime(ocr, f, new Rect(400, 1035, 280, 140), info.Duration.Value);
            if (cost.HasValue) { info.PotionCost = cost.Value; got++; } else info.Note("potion cost not read");
            info.GemIcon = Px.Count(f, new Rect(430, 1030, 230, 140), Px.PinkGem) > SafeInput.GemPixelLimit;
            info.Confidence = Share(got, 5);
            return info;
        }

        static readonly Attempt[] ButtonCostAttempts =
        {
            new Attempt(2, OcrPreprocess.None, InkKind.White), new Attempt(3, OcrPreprocess.None, InkKind.White), new Attempt(4, OcrPreprocess.None, InkKind.White),
            Attempt.White3, Attempt.White2
        };

        /// <summary>
        /// The cost printed under the time on a research button, read with the whole button ("20h 32m 1k"). A reading counts only when its last
        /// word is an amount and the words before it still give exactly the time already read (so "20h 32m" alone never yields "32m"); the value
        /// needs two agreeing readings and no rival that two readings also gave. Null when that does not hold.
        /// </summary>
        internal static double? CostAfterTime(IOcr ocr, Frame f, Rect button, TimeSpan time)
        {
            var votes = new Dictionary<double, int>();
            foreach (Attempt a in ButtonCostAttempts)
            {
                string text = Rd.Tidy(Rd.Text(ocr, f, button, a));
                Match m = Regex.Match(text, @"^(?<before>.*\S)\s+(?<cost>\d[\d.,]*\s?[kmbKMB]?)$");
                if (!m.Success) continue;
                TimeSpan t; double v;
                if (!TextUtil.TryFindDuration(m.Groups["before"].Value, out t) || t != time) continue;
                if (!TextUtil.TryFindAmount(m.Groups["cost"].Value, out v) || v <= 0) continue;
                int n; votes.TryGetValue(v, out n); votes[v] = n + 1;
            }
            if (votes.Count == 0) return null;
            var best = votes.OrderByDescending(kv => kv.Value).First();
            if (best.Value < 2 || votes.Any(kv => kv.Key != best.Key && kv.Value >= 2)) return null;
            return best.Key;
        }

        // ================================================================ dungeons

        static readonly string[] DungeonNames = { "Hammer Thief", "Ghost Town", "Invasion", "Zombie Rush" };
        static readonly int[] DungeonNameY = { 290, 555, 815, 1075 };
        static readonly int[] DungeonKeyY = { 350, 610, 872, 1133 };
        static readonly int[] DungeonOpenY = { 395, 665, 926, 1188 };

        /// <summary>The dungeon list: name and key counter of each card.</summary>
        public static DungeonsInfo Dungeons(Frame frame, IOcr ocr)
        {
            var info = new DungeonsInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            int good = 0;
            for (int i = 0; i < 4; i++)
            {
                var row = new DungeonRow { Index = i };
                string name = Rd.Tidy(Rd.First(ocr, f, new Rect(190, DungeonNameY[i], 450, 70), s => Regex.Matches(s, "[A-Za-z]").Count >= 5, Attempt.Plain2, Attempt.White2, Attempt.Plain3));
                name = Regex.Replace(name, @"^[^A-Za-z]+", "");
                string best = DungeonNames.OrderBy(n => Fuzzy.Whole(n, name)).First();
                row.Name = Fuzzy.Whole(best, name) <= Math.Max(2, best.Length / 3) ? best : name;
                string keys = Rd.First(ocr, f, new Rect(760, DungeonKeyY[i] - 26, 140, 52), s => { int a, b; bool r; return TextUtil.TryFindCounter(s, out a, out b, out r); }, Attempt.White2, Attempt.White3, Attempt.Plain3, Attempt.Plain2);
                row.KeysText = keys;
                int n, d; bool repaired;
                if (TextUtil.TryFindCounter(keys, out n, out d, out repaired)) { row.Keys = n; row.MaxKeys = d; good++; }
                else info.Note("keys of dungeon " + i + " not read ('" + keys + "')");
                row.OpenButton = Px.Fraction(f, new Rect(790, DungeonOpenY[i], 80, 30), Px.BrightBlue) >= 0.15;
                info.Rows.Add(row);
            }
            info.Confidence = Share(good, 4);
            return info;
        }

        /// <summary>The dungeon modal: name, difficulty, reward, keys and whether Sweep Last / Enter are enabled.</summary>
        public static DungeonModalInfo DungeonModal(Frame frame, IOcr ocr)
        {
            var info = new DungeonModalInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            if (NotThisPopup(f, Layout.DungeonModalCloseY, "dungeon", info)) return info;
            int got = 0;
            string name = Rd.Tidy(Rd.First(ocr, f, new Rect(340, 490, 400, 80), s => Regex.Matches(s, "[A-Za-z]").Count >= 5, Attempt.Plain2, Attempt.Invert2, Attempt.White2));
            string best = DungeonNames.OrderBy(n => Fuzzy.Whole(n, name)).First();
            info.Name = Fuzzy.Whole(best, name) <= Math.Max(2, best.Length / 3) ? best : name;
            if (info.Name.Length > 0) got++;

            string diff = Rd.First(ocr, f, new Rect(460, 850, 160, 45), s => Regex.IsMatch(s, @"\d+\s*[-–]\s*\d+"), Attempt.Plain3, Attempt.Invert3, Attempt.White3, Attempt.Plain2);
            Match m = Regex.Match(diff, @"(\d+)\s*[-–]\s*(\d+)");
            if (m.Success)
            {
                info.DifficultyMajor = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture); info.DifficultyMinor = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                info.Difficulty = info.DifficultyMajor + "-" + info.DifficultyMinor; got++;
            }
            else info.Note("difficulty not read ('" + diff + "')");

            string reward = Rd.First(ocr, f, new Rect(490, 945, 320, 60), s => TextUtil.FindAmounts(s).Count >= 2, Attempt.Invert3, Attempt.Plain2, Attempt.Invert2, Attempt.Plain3);
            List<double> amounts = TextUtil.FindAmounts(reward);
            if (amounts.Count < 2)
            {
                // Ghost Town pays one amount beside a green ticket ("Reward: 571", live 2026-11-14), not hammers and crowns.
                string single = Rd.First(ocr, f, new Rect(490, 945, 320, 60), s => TextUtil.FindAmounts(s).Count == 1, Attempt.Invert3, Attempt.Plain2, Attempt.Invert2, Attempt.Plain3);
                List<double> one = TextUtil.FindAmounts(single);
                if (one.Count == 1) { info.RewardAmount = one[0]; got++; }
                else info.Note("reward not read ('" + reward + "')");
            }
            else { info.RewardHammers = amounts[0]; info.RewardCrowns = amounts[1]; got++; }

            string keys = Rd.First(ocr, f, new Rect(480, 1055, 180, 70), s => { int a, b; bool r; return TextUtil.TryFindCounter(s, out a, out b, out r); }, Attempt.Plain2, Attempt.White2, Attempt.Plain3);
            int n, d; bool repaired;
            if (TextUtil.TryFindCounter(keys, out n, out d, out repaired)) { info.Keys = n; info.MaxKeys = d; got++; } else info.Note("keys not read ('" + keys + "')");

            info.SweepEnabled = Px.Fraction(f, new Rect(240, 1205, 250, 55), Px.BrightBlue) >= 0.3;
            info.EnterEnabled = Px.Fraction(f, new Rect(580, 1205, 270, 55), Px.BrightBlue) >= 0.3;
            info.ArrowLeft = Px.Fraction(f, new Rect(315, 825, 50, 50), Px.BrightBlue) >= 0.3;
            info.ArrowRight = Px.Fraction(f, new Rect(715, 825, 50, 50), Px.BrightBlue) >= 0.3;
            info.Confidence = Share(got, 4);
            return info;
        }

        // ================================================================ PvP

        /// <summary>The PvP league page: league name, season end, own rank and stars.</summary>
        public static PvpLeagueInfo PvpLeague(Frame frame, IOcr ocr)
        {
            var info = new PvpLeagueInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            int got = 0;
            // the name is centred: "Platinum League" (live 2026-11-16) runs from x 355 to 725, wider than "Gold League"
            string league = Rd.Tidy(Rd.First(ocr, f, new Rect(300, 215, 480, 80), s => Fuzzy.Contains(s, "league"), Attempt.Plain2, Attempt.White2));
            if (league.Length > 0) { info.League = league; got++; } else info.Note("league name not read");

            // Between seasons (live 2026-11-15/16) the same line reads "New Season in: 13h 1m" and the Challenge button gives way to "Season has ended!": that time is when
            // the next season starts, never the time left in this one.
            info.SeasonEnded = ScreenClassifier.SeasonEndedBand(f);
            // "New Season in: 23h 53m" ends at x 750, past the end of "Season ends in: 3d 19h"; the dark bar behind the line runs to x 775
            string season = Rd.First(ocr, f, new Rect(370, 290, 400, 50), s => { TimeSpan t; return Parse.TryDuration(s, out t); }, Attempt.Plain2, Attempt.White2, Attempt.Plain3);
            if (!info.SeasonEnded && Fuzzy.Contains(season, "new season")) info.SeasonEnded = true;
            TimeSpan left;
            if (Parse.TryDuration(season, out left))
            {
                if (info.SeasonEnded) info.NewSeasonIn = left; else info.SeasonEnds = left;
                got++;
            }
            else info.Note((info.SeasonEnded ? "new season start" : "season end") + " not read ('" + season + "')");

            string rank = Rd.First(ocr, f, new Rect(185, 1455, 70, 55), s => Regex.IsMatch(s, @"^\D*\d{1,3}\D*$"), Attempt.White2, Attempt.Plain3, Attempt.Plain2, Attempt.Invert2);
            Match rm = Regex.Match(rank, @"\d{1,3}");
            if (rm.Success) { info.OwnRank = int.Parse(rm.Value, CultureInfo.InvariantCulture); got++; } else info.Note("own rank not read ('" + rank + "')");

            int? stars = WhiteNumbers.ReadInt(ocr, f, new Rect(795, 1462, 90, 40));
            if (stars.HasValue) { info.OwnStars = Math.Abs(stars.Value); got++; } else info.Note("own stars not read");
            string own = Rd.Tidy(Rd.First(ocr, f, new Rect(395, 1440, 260, 36), s => Regex.Matches(s, "[A-Za-z0-9]").Count >= 3, Attempt.Invert2, Attempt.White2, Attempt.Plain2));
            if (own.Length > 0) info.OwnName = own;
            info.Confidence = Share(got, 4);
            return info;
        }

        /// <summary>Choose an Opponent: tickets and the five rows (name, power, stars the win is worth).</summary>
        public static OpponentsInfo ChooseOpponent(Frame frame, IOcr ocr)
        {
            var info = new OpponentsInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            int got = 0, total = 1;
            string tickets = Rd.First(ocr, f, new Rect(520, 492, 100, 48), s => { int a, b; bool r; return TextUtil.TryFindCounter(s, out a, out b, out r); }, Attempt.White2, Attempt.White3, Attempt.Plain2);
            int n, d; bool repaired;
            if (TextUtil.TryFindCounter(tickets, out n, out d, out repaired)) { info.Tickets = n; info.MaxTickets = d; got++; } else info.Note("tickets not read ('" + tickets + "')");
            for (int i = 0; i < 5; i++)
            {
                int y = Layout.OpponentRowY[i];
                var row = new OpponentRow { Index = i };
                OcrLine name = Rd.FirstLine(ocr, f, new Rect(295, y - 45, 340, 90), s => Regex.Matches(s, "[A-Za-z0-9]").Count >= 3 && !Regex.IsMatch(s, @"^\W*[\d.,]+\s?[kmbtq]\W*$", RegexOptions.IgnoreCase), Attempt.Plain2, Attempt.Invert2, Attempt.Plain3, Attempt.White2);
                if (name != null) row.Name = Rd.Tidy(name.Text);
                double? power = Rd.VoteAmount(ocr, f, new Rect(335, y + 8, 150, 36), t => Regex.IsMatch(t, @"\d\s?[kmbtq]", RegexOptions.IgnoreCase), 2,
                    Attempt.Orange3, Attempt.Orange2, Attempt.Plain3, Attempt.Invert3, Attempt.Plain2, Attempt.Invert2);
                if (power.HasValue) row.Power = power.Value;
                int? stars = WhiteNumbers.ReadInt(ocr, f, new Rect(745, y - 68, 90, 36));
                if (stars.HasValue) row.Stars = Math.Abs(stars.Value);
                row.ChallengeButton = Px.Fraction(f, new Rect(700, y, 140, 36), A.ButtonBlueOrGrey) >= 0.4;
                total += 3;
                if (row.Name != null) got++;
                if (row.Power.HasValue) got++;
                if (row.Stars.HasValue) got++;
                if (row.Name == null || !row.Power.HasValue || !row.Stars.HasValue) info.Note("row " + i + " incomplete: " + row);
                info.Rows.Add(row);
            }
            info.Confidence = Share(got, total);
            return info;
        }

        /// <summary>The PvP "Result" popup: Win or Lose and the stars gained.</summary>
        public static PvpResultInfo PvpResult(Frame frame, IOcr ocr)
        {
            var info = new PvpResultInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            if (NotThisPopup(f, Layout.PvpResultCloseY, "PvP result", info)) return info;
            int got = 0;
            // the verdict is orange text over the player's avatar; the player's half of the tile is green for a win
            string verdict = Rd.First(ocr, f, new Rect(375, 895, 120, 50), s => Fuzzy.Contains(s, "win") || Fuzzy.Contains(s, "lose") || Fuzzy.Contains(s, "loss") || Fuzzy.Contains(s, "defeat"),
                Attempt.Orange3, Attempt.Orange2, Attempt.Plain3, Attempt.White3);
            bool greenTile = Px.Fraction(f, new Rect(300, 830, 120, 60), A.TileGreen) >= 0.5;
            bool redTile = Px.Fraction(f, new Rect(300, 830, 120, 60), A.TileRed) >= 0.5;
            if (Regex.IsMatch(verdict, @"^\W*w\w{1,2}n\W*$", RegexOptions.IgnoreCase) || (Fuzzy.Contains(verdict, "win") && !Fuzzy.Contains(verdict, "lose"))) { info.Outcome = FightOutcome.Win; got++; }
            else if (Fuzzy.Contains(verdict, "lose") || Fuzzy.Contains(verdict, "loss") || Fuzzy.Contains(verdict, "defeat")) { info.Outcome = FightOutcome.Lose; got++; }
            else if (greenTile) { info.Outcome = FightOutcome.Win; info.Note("verdict text not read ('" + verdict + "'); decided by the green tile"); got++; }
            else if (redTile) { info.Outcome = FightOutcome.Lose; info.Note("verdict text not read ('" + verdict + "'); decided by the red tile"); got++; }
            else info.Note("verdict not read ('" + verdict + "')");

            int? stars = WhiteNumbers.ReadInt(ocr, f, new Rect(540, 1075, 80, 50));
            if (stars.HasValue) { info.Stars = info.Outcome == FightOutcome.Lose && stars.Value > 0 ? -stars.Value : stars.Value; got++; } else info.Note("stars not read");
            string own = Rd.Tidy(Rd.First(ocr, f, new Rect(340, 935, 190, 40), s => Regex.Matches(s, "[A-Za-z0-9]").Count >= 3, Attempt.Plain2, Attempt.Invert2));
            string opp = Rd.Tidy(Rd.First(ocr, f, new Rect(540, 935, 240, 40), s => Regex.Matches(s, "[A-Za-z0-9]").Count >= 3, Attempt.Plain2, Attempt.Invert2));
            if (own.Length > 0) info.OwnName = own;
            if (opp.Length > 0) info.OpponentName = opp;
            info.Confidence = Share(got, 2);
            return info;
        }
    }
}
