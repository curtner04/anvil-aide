using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    public static partial class Readers
    {
        /// <summary>The scrolling stat list of a profile popup.</summary>
        public static readonly Rect ProfileStatList = new Rect(255, 1172, 650, 245);
        const int ListTop = 1180, ListBottom = 1412;

        static readonly int[] SkillSlotX = { 260, 342, 425 };
        static readonly int[] PetSlotX = { 505, 588, 670 };

        /// <summary>
        /// One page of a profile popup (own "i" or an opponent): header, equipped skills / pets / mount and the stat lines currently visible.
        /// <see cref="ProfileScanner"/> scrolls the list and merges the pages.
        /// </summary>
        public static ProfileRead Profile(Frame frame, IOcr ocr, bool own)
        {
            var read = new ProfileRead();
            Frame f = Prep(frame, read);
            if (f == null) return read;
            var card = new StatCard { Source = own ? "own" : "opponent", CapturedUtc = DateTime.UtcNow };
            read.Card = card;
            int headerGot = 0;

            // right column: "Lv. 19 Forge", "14.2m Total Damage", "83.5m Total Health"
            OcrLine[] right = Rd.Lines(ocr, f, new Rect(600, 345, 300, 95), Attempt.Plain2);
            foreach (OcrLine l in right)
            {
                Match lv = Regex.Match(l.Text, @"L\w{0,2}\.?\s*(\d+)\s*Forge", RegexOptions.IgnoreCase);
                if (lv.Success && card.ForgeLevel == 0) { card.ForgeLevel = int.Parse(lv.Groups[1].Value, CultureInfo.InvariantCulture); headerGot++; continue; }
                double v;
                if (Fuzzy.Contains(l.Text, "total damage") && TextUtil.TryFindAmount(l.Text, out v) && card.TotalDamage == 0) { card.TotalDamage = v; headerGot++; }
                else if (Fuzzy.Contains(l.Text, "total health") && TextUtil.TryFindAmount(l.Text, out v) && card.TotalHealth == 0) { card.TotalHealth = v; headerGot++; }
            }

            // left column: name, optional clan tag, power
            string name = Rd.Tidy(Rd.First(ocr, f, new Rect(300, 322, 330, 40), s => Regex.Matches(s, "[A-Za-z0-9]").Count >= 3, Attempt.Invert2, Attempt.White2, Attempt.Plain2));
            card.Name = CleanName(name);
            string clan = Rd.Tidy(Rd.First(ocr, f, new Rect(345, 362, 200, 40), s => s.IndexOf('[') >= 0 || s.IndexOf(']') >= 0, Attempt.Plain2, Attempt.White2));
            Match clanTag = Regex.Match(clan, @"[\[\(]\s*([A-Za-z0-9]{1,6})\s*[\]\)]");
            if (clanTag.Success) card.ClanTag = clanTag.Groups[1].Value;
            foreach (Rect probe in new[] { new Rect(300, 318, 330, 135), new Rect(345, 362, 200, 40), new Rect(350, 402, 100, 34), new Rect(340, 364, 130, 38) })
            {
                foreach (Attempt a in new[] { Attempt.Plain2, Attempt.Plain3, Attempt.Orange3 })
                {
                    bool found = false;
                    foreach (OcrLine l in Rd.Lines(ocr, f, probe, a).OrderBy(x => x.Rect.Y))
                    {
                        double p;
                        if (l.Text.IndexOf('[') < 0 && Regex.IsMatch(l.Text, @"^\W*\d[\d.,]*\s?[kmbtq]\W*$", RegexOptions.IgnoreCase) && TextUtil.TryFindAmount(l.Text, out p)) { card.Power = p; found = true; break; }
                    }
                    if (found) break;
                }
                if (card.Power > 0) break;
            }
            if (card.Power > 0) headerGot++;
            read.HeaderOk = headerGot >= 4 && card.Name != null && card.Name.Length >= 3;
            if (!read.HeaderOk) read.Note("header incomplete (read " + headerGot + " of 4 numbers, name '" + card.Name + "')");

            // equipment strips: skills and pets are round / square icons on the white panel; the mount is the grey tile
            for (int i = 0; i < 3; i++)
            {
                if (HasIcon(f, SkillSlotX[i])) card.Skills++;
                if (HasIcon(f, PetSlotX[i])) card.Pets++;
            }
            card.Mount = Px.Fraction(f, new Rect(655, 935, 165, 52), IconPixel) >= 0.12;
            read.FairyIcon = own && Px.Fraction(f, new Rect(790, 1075, 70, 60), A.Saturated) >= 0.15;

            // stat lines
            foreach (OcrLine l in Rd.Lines(ocr, f, ProfileStatList, Attempt.Plain2))
            {
                string stat; double pct;
                if (!TextUtil.TryStat(l.Text, out stat, out pct)) continue;
                bool full = l.Rect.Y >= ListTop && l.Rect.Bottom <= ListBottom;
                read.Lines.Add(new StatLine { Stat = stat, Percent = pct, Text = l.Text, FullyVisible = full, Rect = l.Rect });
            }
            ApplyStats(card, read.Lines);
            card.Complete = read.HeaderOk && read.Lines.Count >= 3 && read.Lines.All(l => l.FullyVisible);
            read.Confidence = Math.Min(1.0, (read.HeaderOk ? 0.6 : 0.3 * headerGot / 4.0) + (read.Lines.Count >= 3 ? 0.4 : 0.1 * read.Lines.Count));
            return read;
        }

        static bool IconPixel(byte r, byte g, byte b) { return Math.Min(r, Math.Min(g, b)) < 190; }

        static bool HasIcon(Frame f, int x)
        {
            return Px.Fraction(f, new Rect(x - 30, 1072, 60, 62), IconPixel) >= 0.3;
        }

        static string CleanName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            // the shield or other icon beside the name comes back as short junk tokens: keep the longest token
            string[] tokens = name.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string best = tokens.OrderByDescending(t => t.Length).First();
            return best.Trim(',', '.', ':', ';', '|', '\'', '"', '-');
        }

        static void ApplyStats(StatCard card, IEnumerable<StatLine> lines)
        {
            card.Stats.Clear();
            foreach (StatLine l in lines) card.Stats[l.Stat] = l.Percent;
            bool ranged = card.Stats.ContainsKey("Ranged Damage"), melee = card.Stats.ContainsKey("Melee Damage");
            card.Weapon = ranged && !melee ? WeaponKind.Ranged : melee && !ranged ? WeaponKind.Melee : WeaponKind.Unknown;
        }

        /// <summary>
        /// Reads a whole profile: the first page, then scrolls the stat list (dragging inside it through <see cref="SafeInput"/>) until a
        /// page adds nothing new, and merges every stat line over the pages. Lines cut off at the edge of the list are only trusted when
        /// a later page shows them whole.
        /// </summary>
        public sealed class ProfileScanner
        {
            readonly SafeInput input;
            readonly IOcr ocr;
            readonly Action<int> settle;
            readonly Func<bool> cancelled;

            /// <param name="settle">Waits (milliseconds) after a scroll for the list to stop moving; defaults to a real sleep.</param>
            /// <param name="cancelled">True once the task was cancelled (Pause): no further swipe is sent and the read stays incomplete.</param>
            public ProfileScanner(SafeInput input, IOcr ocr, Action<int> settle = null, Func<bool> cancelled = null)
            {
                this.input = input; this.ocr = ocr;
                this.settle = settle ?? (ms => Thread.Sleep(ms));
                this.cancelled = cancelled;
            }

            /// <summary>True when the last <see cref="ReadFull"/> was cut short by a cancel.</summary>
            public bool WasCancelled { get; private set; }

            public int MaxPages = 8;
            /// <summary>How far one scroll drags the finger (the list moves about the same).</summary>
            public int ScrollPixels = 190;

            public ProfileRead ReadFull(bool own, string task = null)
            {
                ScreenId expected = own ? ScreenId.OwnProfile : ScreenId.OpponentProfile;
                ProfileRead merged = null;
                var best = new Dictionary<string, StatLine>(StringComparer.OrdinalIgnoreCase);
                var order = new List<string>();
                WasCancelled = false;
                for (int page = 0; page < MaxPages; page++)
                {
                    if (cancelled != null && cancelled()) { WasCancelled = true; if (merged != null) merged.Note("cancelled"); break; }
                    ProfileRead now = Readers.Profile(input.Capture(), ocr, own);
                    if (merged == null) merged = now;
                    int changes = 0;
                    foreach (StatLine l in now.Lines)
                    {
                        StatLine have;
                        if (!best.TryGetValue(l.Stat, out have)) { best[l.Stat] = l; order.Add(l.Stat); changes++; }
                        else if (!have.FullyVisible && l.FullyVisible) { best[l.Stat] = l; changes++; }
                        else if (have.FullyVisible && l.FullyVisible && Math.Abs(have.Percent - l.Percent) > 1e-9) { merged.Note("conflicting readings for " + l.Stat + ": " + have.Percent + " and " + l.Percent + " (kept the latest)"); best[l.Stat] = l; }
                    }
                    merged.Pages = page + 1;
                    if (page > 0 && changes == 0) { merged.ReachedEnd = true; break; }
                    if (cancelled != null && cancelled()) { WasCancelled = true; merged.Note("cancelled"); break; }
                    InputResult r = input.DragCorridor(Catalog.Profile.StatList, -ScrollPixels, 1200, expected, task);
                    if (!r.Ok) { merged.Note("could not scroll the stat list: " + r.Reason); break; }
                    settle(450);
                }
                if (merged == null) return new ProfileRead();
                merged.Lines.Clear();
                foreach (string s in order) merged.Lines.Add(best[s]);
                merged.UnconfirmedPartialLines.Clear();
                foreach (StatLine l in merged.Lines) if (!l.FullyVisible) merged.UnconfirmedPartialLines.Add(l.Stat);
                ApplyStats(merged.Card, merged.Lines);
                merged.Card.Complete = merged.HeaderOk && merged.ReachedEnd && merged.UnconfirmedPartialLines.Count == 0 && merged.Lines.Count >= 3;
                merged.Confidence = merged.Card.Complete ? 1.0 : Math.Min(0.9, merged.Confidence);
                if (!merged.ReachedEnd) merged.Note("the end of the stat list was not confirmed");
                return merged;
            }
        }
    }
}
