using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    public static partial class Readers
    {
        // ================================================================ forged item

        static readonly Rect EquippedCard = new Rect(375, 945, 540, 190);
        static readonly Rect NewCard = new Rect(375, 1205, 540, 200);
        /// <summary>The first line of each card ("[Quantum] Void Necklace"): its own tight crop, so the name can be read with its own preprocessing.</summary>
        static readonly Rect EquippedNameLine = new Rect(380, 950, 520, 45), NewNameLine = new Rect(380, 1206, 520, 45);
        static readonly Regex NameLinePattern = new Regex(@"^[\[\(\{]\s*([A-Za-z\- ]{3,14})\s*[\]\)\}]\s*(.{3,})$");
        /// <summary>What a card is called when its name line could not be read.</summary>
        public const string UnnamedEquipped = "your equipped item", UnnamedNew = "the new item";

        /// <summary>The forged-item popup: the equipped item and the new one, each as an <see cref="ItemCard"/>.</summary>
        public static ForgedItemInfo ForgedItem(Frame frame, IOcr ocr)
        {
            var info = new ForgedItemInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            bool equippedComplete, newComplete;
            info.Equipped = ReadItemCard(f, ocr, EquippedCard, EquippedNameLine, new Rect(170, 1035, 220, 60), info, "equipped", out equippedComplete);
            info.New = ReadItemCard(f, ocr, NewCard, NewNameLine, new Rect(160, 1285, 220, 60), info, "new", out newComplete);
            info.New.IsNew = Rd.FirstLine(ocr, f, new Rect(160, 1340, 230, 60), s => Fuzzy.Contains(s, "new"), Attempt.Plain2, Attempt.White2, Attempt.Plain3) != null;
            // After an Equip the game keeps the popup and swaps the cards: the item that was just equipped keeps its red NEW! (under its icon on
            // the upper card) and the replaced one sits on the lower card.
            info.Equipped.IsNew = Rd.FirstLine(ocr, f, new Rect(160, 1084, 230, 60), s => Fuzzy.Contains(s, "new"), Attempt.Orange2, Attempt.Orange3) != null;   // red on white: only the ink pass reads it
            string kindNote = InferWeaponKinds(info.Equipped, info.New);
            if (kindNote != null) info.Note(kindNote);
            // the name is not needed to decide (primary stat, value, substats and the arrow are), so it does not count towards completeness
            int got = 0;
            foreach (ItemCard c in new[] { info.Equipped, info.New })
                if (c.PrimaryStat != null && c.PrimaryValue > 0) got++;
            info.Confidence = Share(got, 2);
            // a card whose substat lines were not all read (or disagree between readings) is not read completely: callers that decide on it must leave it
            if (!equippedComplete || !newComplete) info.Confidence = Math.Min(info.Confidence, 0.75);
            return info;
        }

        static readonly Regex PrimaryPattern = new Regex(@"(\d[\d.,]*\s?[kmbtq]?)\s*(Damage|Health)\s*(?:[\(\[]\s*(ranged|melee)\s*[\)\]])?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Merges the substat lines of several readings of one item card into <paramref name="stats"/>. Per stat, each reading votes its first
        /// parse; a value that two or more readings agree on (and no other value matches in number) wins, a stat with one reading keeps it, and a
        /// tie between different values is a problem. A line that looks like a stat (has a percent sign, or the garbled "0/0" for it) counts as a
        /// stat line; the card's line count is the largest number that at least two readings reach (one, when only one reading saw any), and fewer
        /// parsed stats than that is a problem. Returns what went wrong, or null when every line was read.
        /// </summary>
        internal static string MergeSubstats(IList<OcrLine[]> passes, Dictionary<string, double> stats)
        {
            var values = new Dictionary<string, List<double>>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            var looking = new List<int>();
            foreach (OcrLine[] lines in passes)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int count = 0;
                foreach (OcrLine l in lines)
                {
                    if (l.Text == null || l.Text.IndexOf('[') >= 0) continue;
                    string stat; double pct;
                    bool parsed = TextUtil.TryStat(l.Text, out stat, out pct);
                    if (l.Text.IndexOf('%') >= 0 || !ReferenceEquals(TextUtil.FixPercent(l.Text), l.Text) || parsed) count++;
                    if (!parsed || !seen.Add(stat)) continue;
                    List<double> list;
                    if (!values.TryGetValue(stat, out list)) { values[stat] = list = new List<double>(); order.Add(stat); }
                    list.Add(pct);
                }
                if (count > 0) looking.Add(count);
            }

            var problems = new List<string>();
            foreach (string stat in order)
            {
                var groups = values[stat].GroupBy(v => Math.Round(v, 6)).Select(g => new { Value = g.Key, Votes = g.Count() }).OrderByDescending(g => g.Votes).ToList();
                if (groups.Count > 1 && (groups[0].Votes < 2 || groups[0].Votes == groups[1].Votes))
                    problems.Add(stat + " was read as " + string.Join(" and ", groups.Select(g => g.Value.ToString("0.##", CultureInfo.InvariantCulture))));
                stats[stat] = groups[0].Value;
            }
            int expected = 0;
            if (looking.Count > 0)
            {
                int need = Math.Min(2, looking.Count);
                for (int n = looking.Max(); n >= 1; n--)
                    if (looking.Count(c => c >= n) >= need) { expected = n; break; }
            }
            if (order.Count < expected) problems.Add(expected + " stat line(s) are printed but only " + order.Count + " could be read");
            return problems.Count == 0 ? null : string.Join("; ", problems);
        }

        static string TitleCase(string s)
        {
            return Regex.Replace(s ?? "", @"(^|\s)([a-z])", m => m.Groups[1].Value + char.ToUpperInvariant(m.Groups[2].Value[0]));
        }

        /// <summary>
        /// The game labels only ranged weapons: "21.4m Damage (ranged)" on a bow, a plain "21.4m Damage" on a melee weapon (the owner, 2026-11-19,
        /// live Black Bow vs Black Spear: "The only indicator that a weapon is ranged is that it says ranged next to the dmg"). Both cards of the
        /// popup are the same slot, so when one Damage card says (ranged) and the other has no label, the other is a melee weapon. Two unlabelled
        /// cards stay unknown (two melee weapons, or gloves: no weapon question). Returns a note when it inferred a kind.
        /// </summary>
        internal static string InferWeaponKinds(ItemCard equipped, ItemCard candidate)
        {
            if (equipped == null || candidate == null) return null;
            if (!string.Equals(equipped.PrimaryStat, "Damage", StringComparison.OrdinalIgnoreCase) || !string.Equals(candidate.PrimaryStat, "Damage", StringComparison.OrdinalIgnoreCase)) return null;
            if (equipped.Weapon == WeaponKind.Ranged && candidate.Weapon == WeaponKind.Unknown)
            { candidate.Weapon = WeaponKind.Melee; return "new item has no (ranged) label next to the ranged one: a melee weapon"; }
            if (candidate.Weapon == WeaponKind.Ranged && equipped.Weapon == WeaponKind.Unknown)
            { equipped.Weapon = WeaponKind.Melee; return "equipped item has no (ranged) label next to the ranged one: a melee weapon"; }
            return null;
        }

        static ItemCard ReadItemCard(Frame f, IOcr ocr, Rect region, Rect nameLine, Rect levelBox, ReadResult owner, string which, out bool complete)
        {
            complete = true;
            var card = new ItemCard();

            // The name line first, on its own crop. Quantum names are blue on white (and on grey) and Windows OCR often returns nothing for them
            // on the plain crop; the ink pass (saturated colour becomes black on white) reads them. Readings are voted; the first spelling wins ties.
            var votes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var spelled = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (Attempt a in new[] { Attempt.Orange2, Attempt.Orange3, Attempt.Plain3, Attempt.Plain2 })
                foreach (OcrLine l in Rd.Lines(ocr, f, nameLine, a))
                {
                    Match m = NameLinePattern.Match(l.Text ?? "");
                    if (!m.Success) continue;
                    // the game prints every word with a capital: a slipped first letter ("void Necklace") is put right
                    string age = TitleCase(Rd.Tidy(m.Groups[1].Value)), nm = TitleCase(Rd.Tidy(m.Groups[2].Value));
                    string key = age + "|" + nm;
                    int n;
                    votes.TryGetValue(key, out n);
                    votes[key] = n + 1;
                    if (!spelled.ContainsKey(key)) spelled[key] = new[] { age, nm };
                }
            if (votes.Count > 0)
            {
                string best = votes.OrderByDescending(v => v.Value).First().Key;   // OrderBy is stable: the earlier (ink) reading wins a tie
                card.Age = spelled[best][0]; card.Name = spelled[best][1];
            }
            // Several readings of the same crop: plain, inverted and white-text, at two sizes; the first that parses wins per field.
            var passes = new List<OcrLine[]>();
            foreach (Attempt a in new[] { Attempt.Plain2, Attempt.Invert2, Attempt.Plain3, Attempt.White2, Attempt.Invert3 })
                passes.Add(Rd.Lines(ocr, f, region, a).OrderBy(l => l.Rect.Y).ToArray());

            foreach (OcrLine[] lines in passes)
            {
                foreach (OcrLine l in lines)
                {
                    if (card.Name == null)
                    {
                        Match m = Regex.Match(l.Text, @"^[\[\(\{]\s*([A-Za-z\- ]{3,14})\s*[\]\)\}]\s*(.{3,})$");
                        if (m.Success) { card.Age = Rd.Tidy(m.Groups[1].Value); card.Name = Rd.Tidy(m.Groups[2].Value); }
                    }
                    if (card.PrimaryStat == null)
                    {
                        Match p = PrimaryPattern.Match(l.Text);
                        double v;
                        if (p.Success && Parse.TryAmount(Regex.Replace(p.Groups[1].Value, @"\s", ""), out v))
                        {
                            card.PrimaryStat = char.ToUpperInvariant(p.Groups[2].Value[0]) + p.Groups[2].Value.Substring(1).ToLowerInvariant();
                            card.PrimaryValue = v;
                            card.Weapon = !p.Groups[3].Success ? WeaponKind.Unknown : p.Groups[3].Value.StartsWith("r", StringComparison.OrdinalIgnoreCase) ? WeaponKind.Ranged : WeaponKind.Melee;
                            card.GameArrow = Arrow(f, l.Rect);
                        }
                    }
                }
            }
            // The kind label: the pass that first read the primary line may have cut "(ranged)" off, so any pass that reads it on that line counts.
            if (card.PrimaryStat != null && card.Weapon == WeaponKind.Unknown)
                foreach (OcrLine[] lines in passes)
                {
                    foreach (OcrLine l in lines)
                    {
                        Match p = PrimaryPattern.Match(l.Text ?? "");
                        if (p.Success && p.Groups[3].Success)
                        { card.Weapon = p.Groups[3].Value.StartsWith("r", StringComparison.OrdinalIgnoreCase) ? WeaponKind.Ranged : WeaponKind.Melee; break; }
                    }
                    if (card.Weapon != WeaponKind.Unknown) break;
                }

            // substat lines: every pass may add lines the others garbled; a value the passes disagree on is voted, and a line that looks like a
            // stat (has a percent sign) but did not parse anywhere makes the card incomplete (a missed line would drive a wrong Sell or Equip)
            string substatProblem = MergeSubstats(passes, card.Stats);
            if (substatProblem != null) { complete = false; owner.Note(which + " item substats not read reliably: " + substatProblem); }

            OcrLine levelLine = Rd.FirstLine(ocr, f, levelBox, s => Regex.IsMatch(s, @"\d{2,3}\s*$"), Attempt.Plain2, Attempt.Plain3, Attempt.White2, Attempt.White3);
            if (levelLine != null)
            {
                Match lv = Regex.Match(levelLine.Text, @"(\d{2,3})\s*$");
                int n;
                if (lv.Success && int.TryParse(lv.Groups[1].Value, out n)) card.Level = n;
            }
            if (card.Name == null)
            {
                // not needed to decide: the primary stat, its value, the substats and the arrow are
                card.Name = which == "equipped" ? UnnamedEquipped : UnnamedNew;
                owner.Note(which + " item name not read (the card is decided without it)");
            }
            if (card.PrimaryStat == null) owner.Note(which + " item primary stat not read");
            return card;
        }

        /// <summary>The game's own up/down triangle right of a primary value: green is better (+1), red is worse (-1).</summary>
        static int Arrow(Frame f, Rect line)
        {
            var zone = new Rect(line.Right - 40, line.Y - 4, 60, line.Height + 10);
            int green = Px.Count(f, zone, (r, g, b) => g > 150 && r < 120 && b < 120);
            int red = Px.Count(f, zone, (r, g, b) => r > 180 && g < 90 && b < 90);
            if (green >= 12 && green > red * 2) return 1;
            if (red >= 12 && red > green * 2) return -1;
            return 0;
        }

        // ================================================================ fairy

        /// <summary>The season fairy popup: name, level, effect and the "Current Fairy Bonus" line.</summary>
        public static FairyInfo FairyPopup(Frame frame, IOcr ocr)
        {
            var info = new FairyInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            int got = 0;
            string name = VoteName(ocr, f, new[] { new Rect(320, 525, 300, 50), new Rect(300, 520, 350, 70) });
            if (name != null) { info.Name = name; got++; } else info.Note("fairy name not read");

            // "Lv. 9" is white outlined text on a white panel: Windows OCR cannot see it, so the level stays unknown unless it is read
            string level = Rd.First(ocr, f, new Rect(190, 625, 125, 45), s => Regex.IsMatch(s, @"\d"), Attempt.White2, Attempt.Plain2);
            Match lv = Regex.Match(level, @"L\w{0,2}\.?\s*(\d{1,3})\s*$");
            if (lv.Success) info.Level = int.Parse(lv.Groups[1].Value, CultureInfo.InvariantCulture); else info.Note("fairy level not read");

            string effectText = Rd.Tidy(Rd.First(ocr, f, new Rect(330, 575, 520, 130), s => { FairyEffect e; return ParseFairyEffect(s, out e); }, Attempt.Plain2, Attempt.Invert2, Attempt.Plain3, Attempt.White2));
            FairyEffect effect;
            if (ParseFairyEffect(effectText, out effect))
            {
                effect.Name = info.Name; effect.Level = info.Level ?? 0;   // 0 = unknown
                info.Effect = effect; got++;
            }
            else info.Note("fairy effect not understood ('" + effectText + "')");

            string bonus = Rd.Tidy(Rd.First(ocr, f, new Rect(330, 722, 330, 85), s => Regex.IsMatch(s, @"\d"), Attempt.Plain2, Attempt.Invert2, Attempt.Plain3));
            Match bm = Regex.Match(bonus, @"([+\-]?\d+(?:\.\d+)?)\s*%\s*([A-Za-z ]+)");
            if (bm.Success)
            {
                info.CurrentBonus = double.Parse(bm.Groups[1].Value, CultureInfo.InvariantCulture);
                info.BonusStat = Rd.Tidy(bm.Groups[2].Value);
                if (info.Effect != null) info.Effect.ShownBonus = info.CurrentBonus.Value;
                got++;
            }
            else info.Note("fairy bonus not read ('" + bonus + "')");
            info.UpgradeCost = Rd.Tidy(Rd.First(ocr, f, new Rect(455, 1125, 180, 50), s => Regex.IsMatch(s, @"\d"), Attempt.Plain2, Attempt.Plain3));
            info.Confidence = Share(got, 3);
            return info;
        }

        /// <summary>"Change your Fairy!": the fairy on the current page (name and effect), whether it is the equipped one and when the season ends.</summary>
        public static FairyChooserInfo FairyChooser(Frame frame, IOcr ocr)
        {
            var info = new FairyChooserInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            int got = 0;
            // the name is on the page and again under "Choose" on the button; the readings are voted
            string name = VoteName(ocr, f, new[] { new Rect(440, 745, 200, 70), new Rect(470, 755, 140, 60), new Rect(440, 1300, 200, 110), new Rect(470, 1355, 140, 50) });
            if (name != null) { info.Name = name; got++; } else info.Note("fairy name not read");
            string effectText = Rd.Tidy(Rd.First(ocr, f, new Rect(240, 850, 600, 170), s => { FairyEffect e; return ParseFairyEffect(s, out e); }, Attempt.Plain2, Attempt.Invert2, Attempt.Plain3, Attempt.White2));
            FairyEffect effect;
            if (ParseFairyEffect(effectText, out effect)) { effect.Name = info.Name; info.Effect = effect; got++; }
            else info.Note("fairy effect not understood ('" + effectText + "')");
            string expires = Rd.First(ocr, f, new Rect(230, 495, 640, 100), s => { TimeSpan t; return TextUtil.TryFindDuration(s, out t); }, Attempt.Plain2, Attempt.White2, Attempt.Plain3);
            TimeSpan left;
            if (TextUtil.TryFindDuration(expires, out left)) { info.Expires = left; got++; } else info.Note("expiry not read ('" + expires + "')");
            Rect choose = new Rect(470, 1335, 140, 50);
            info.IsEquipped = Px.Fraction(f, choose, A.ButtonGrey) >= 0.3 && Px.Fraction(f, choose, Px.BrightBlue) < 0.1;
            info.ArrowLeft = Px.Fraction(f, new Rect(290, 675, 50, 50), Px.BrightBlue) >= 0.3;
            info.ArrowRight = Px.Fraction(f, new Rect(740, 675, 50, 50), Px.BrightBlue) >= 0.3;
            info.Confidence = Share(got, 3);
            return info;
        }

        /// <summary>
        /// Reads a short bold name from several crops and settings and returns the most frequent reading. Windows OCR often slips on a
        /// letter ("Mira" as "Mica"), but not the same way every time. "Choose" and other button words are ignored.
        /// </summary>
        /// <summary>The season fairies the game has (game data: 1vcian/fm fairies.ts, checked in-game 2026-11-05). Unknown names are returned as read.</summary>
        public static readonly string[] KnownFairies = { "Lora", "Mira", "Tira" };

        static string VoteName(IOcr ocr, Frame f, Rect[] rects)
        {
            var votes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var spelling = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Rect r in rects)
                foreach (Attempt a in new[] { Attempt.Plain2, Attempt.Plain3, Attempt.Invert2, Attempt.White3 })
                    foreach (OcrLine l in Rd.Lines(ocr, f, r, a))
                        foreach (string token in Regex.Split(l.Text, @"[^A-Za-z]+"))
                        {
                            if (token.Length < 3 || token.Length > 14 || Fuzzy.Contains(token, "choose") && token.Length <= 8) continue;
                            int n;
                            votes.TryGetValue(token, out n);
                            votes[token] = n + 1;
                            if (!spelling.ContainsKey(token)) spelling[token] = char.ToUpperInvariant(token[0]) + token.Substring(1).ToLowerInvariant();
                        }
            if (votes.Count == 0) return null;
            // The game has exactly three season fairies (Lora, Mira, Tira; 1vcian/fm fairies.ts): readings within one letter of a known
            // name all count for it ("Mica", "Lota" and "Tita" are slips of the bold letter r).
            string known = null; int knownScore = 0; bool tie = false;
            foreach (string name in KnownFairies)
            {
                int score = votes.Where(v => Fuzzy.Whole(v.Key, name) <= 1).Sum(v => v.Value);
                if (score > knownScore) { known = name; knownScore = score; tie = false; }
                else if (score == knownScore && score > 0) tie = true;
            }
            if (known != null && !tie) return known;
            string best = votes.OrderByDescending(v => v.Value).ThenByDescending(v => v.Key.Length).First().Key;
            return spelling[best];
        }

        static string Words(string s)
        {
            var parts = Regex.Split(Rd.Tidy(s), @"\s+").Where(w => w.Length > 0).Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1).ToLowerInvariant());
            return string.Join(" ", parts);
        }

        static double Num(string s)
        {
            return double.Parse(s.Replace('−', '-').Replace('–', '-').Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static readonly Regex GainFor = new Regex(@"Gain\s*\+?\s*(\d+(?:\.\d+)?)\s*%\s*(?:\(\s*\+?\s*\d+(?:\.\d+)?\s*%\s*\)\s*)?([A-Za-z][A-Za-z ]*?)\s+for\s+every\s*([+\-−–]?\s*\d+(?:\.\d+)?)\s*%\s*([A-Za-z][A-Za-z ]*?)\s+you\s+have\s+equipped", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex ReduceFor = new Regex(@"Reduce\s+incoming\s+([A-Za-z ]+?)\s+from\s+([A-Za-z ]+?)\s+by\s*(\d+(?:\.\d+)?)\s*%\s*(?:\([^)]*\)\s*)?for\s+every\s*([+\-−–]?\s*\d+(?:\.\d+)?)\s*%\s*([A-Za-z][A-Za-z ]*?)\s+you\s+have\s+equipped", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex EveryNth = new Regex(@"Every\s+(\d+)\s*(?:st|nd|rd|th)\s+attack\s+deals\s*\+?\s*(\d+(?:\.\d+)?)\s*%\s+more\s+([A-Za-z ]+?)\s*\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex CapPattern = new Regex(@"capped\s+at\s+(\d+(?:\.\d+)?)\s*%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Parses a fairy's rule text into a <see cref="FairyEffect"/>. The three seen on 2026-11-05 (Lv. 9):
        /// Tira "Gain +9.5% (+0.5%) Damage for every +10% Health you have equipped." (Damage, 9.5 per 10 Health);
        /// Mira "Reduce incoming Damage from Critical Hits by 8.5% for every -4% Skill Cooldown you have equipped" (Incoming Critical Damage
        /// Reduction, 8.5 per -4 Skill Cooldown, capped at 70%: the cap stays in <see cref="FairyEffect.RawText"/>);
        /// Lora "Every 5th attack deals +110% more Damage." (a flat 110 Damage on every 5th attack, no per-stat step).
        /// Returns false for any other text: unknown fairies are never guessed.
        /// </summary>
        public static bool ParseFairyEffect(string text, out FairyEffect effect)
        {
            effect = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = Regex.Replace(text.Replace('−', '-').Replace('–', '-'), @"\s+", " ").Trim();
            Match m = GainFor.Match(s);
            if (m.Success)
            {
                effect = new FairyEffect { GainStat = Words(m.Groups[2].Value), GainPerStep = Num(m.Groups[1].Value), StepSize = Num(m.Groups[3].Value), PerStat = Words(m.Groups[4].Value), RawText = s };
                return true;
            }
            m = ReduceFor.Match(s);
            if (m.Success)
            {
                string what = Words(m.Groups[2].Value);   // "Critical Hits"
                effect = new FairyEffect { GainStat = "Incoming " + (what.StartsWith("Critical", StringComparison.Ordinal) ? "Critical " : "") + Words(m.Groups[1].Value) + " Reduction", GainPerStep = Num(m.Groups[3].Value), StepSize = Num(m.Groups[4].Value), PerStat = Words(m.Groups[5].Value), RawText = s };
                return true;
            }
            m = EveryNth.Match(s);
            if (m.Success)
            {
                effect = new FairyEffect { GainStat = Words(m.Groups[3].Value) + " (every " + m.Groups[1].Value + "th attack)", GainPerStep = Num(m.Groups[2].Value), StepSize = 0, PerStat = null, RawText = s };
                return true;
            }
            return false;
        }

        /// <summary>
        /// The fairy's bonus for a given value of its <see cref="FairyEffect.PerStat"/>, counting whole steps only like the game does. Unlike
        /// <c>FairyEffect.BonusFor</c> this understands a negative step (Mira: 8.5% per -4% Skill Cooldown) and never returns a negative bonus.
        /// The cap of the effect (<see cref="FairyCap"/>) is not applied here.
        /// </summary>
        public static double FairyBonus(FairyEffect effect, double perStatValue)
        {
            if (effect == null) return 0;
            if (effect.PerStat == null || effect.StepSize == 0) return effect.GainPerStep;
            double steps = Math.Floor(perStatValue / effect.StepSize + 1e-9);
            return steps <= 0 ? 0 : steps * effect.GainPerStep;
        }

        /// <summary>The cap in "Your total Incoming Critical Damage Reduction is capped at 70%", if the text has one.</summary>
        public static double? FairyCap(string text)
        {
            Match m = CapPattern.Match(text ?? "");
            return m.Success ? (double?)double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
        }
    }
}
