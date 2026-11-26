using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>One row of the clan member list.</summary>
    public sealed class ClanMemberRow
    {
        public string Name { get; set; }
        /// <summary>"Leader", "Commander", "R3", ... as the game writes it; null when not read.</summary>
        public string Role { get; set; }
        public double? Power { get; set; }
        /// <summary>"Online", "15m ago", "3h ago", "2d ago" exactly as shown. The own row prints none: it reads <c>"self"</c> (see <see cref="IsSelf"/>).</summary>
        public string LastActiveText { get; set; }
        public Rect Rect { get; set; }
        /// <summary>The player's own row (highlighted blue, no last-active line).</summary>
        public bool IsSelf { get; set; }
        /// <summary>
        /// A rank section header ("R3 7/7", "R4 2") was seen above this row on the same page, whether or not it could be read. A row without one at the
        /// top of a scrolled page belongs to the section of the row before it, which an earlier page showed (see <see cref="Readers.MergeClanPages"/>).
        /// </summary>
        public bool HeaderAbove { get; set; }
        public override string ToString() { return Name + " " + Role + " " + Power + " " + LastActiveText; }
    }

    /// <summary>One visible page of the clan member list.</summary>
    public sealed class ClanMembersInfo : ReadResult
    {
        /// <summary>The header's clan name as printed, with its tag ("EmberHold [HOLD]").</summary>
        public string ClanName { get; set; }
        /// <summary>"Tier-E" as printed (null when not read).</summary>
        public string Tier { get; set; }
        /// <summary>"Total Power: 1.94b" (null when not read).</summary>
        public double? TotalPower { get; set; }
        /// <summary>"Members: 2/50": 2 (null when not read).</summary>
        public int? MemberCount { get; set; }
        /// <summary>"Members: 2/50": 50 (null when not read).</summary>
        public int? MemberCapacity { get; set; }
        public List<ClanMemberRow> Rows { get; private set; } = new List<ClanMemberRow>();
        /// <summary>The page shows the end of the list (nothing further to scroll to), when the reader can tell.</summary>
        public bool ReachedEnd { get; set; }
        /// <summary>Cards seen on the page whose name could not be read (skipped, never invented) or that were cut off by the page edge.</summary>
        public int SkippedRows { get; set; }
    }

    public static partial class Readers
    {
        // ====================================================================================================
        // The clan member list (live captures 2026-11-05, research\live-w5; geometry in SCREENS.md "Clan"). The reader is plugged into
        // ClanMembersReader by default; the hook stays so a test (or a later layout) can replace it.
        // ====================================================================================================

        /// <summary>Plug-in point for the member-list reader. The built-in reader unless a test or a later layout replaces it; null = no reader.</summary>
        public static Func<Frame, IOcr, ClanMembersInfo> ClanMembersReader { get; set; } = ReadClanMembers;

        /// <summary>True when a member-list reader is plugged in (it always is unless somebody removed it).</summary>
        public static bool ClanMembersReady { get { return ClanMembersReader != null; } }

        /// <summary>One page of the clan member list (the Members tab). Never throws and never guesses: unreadable rows are skipped.</summary>
        public static ClanMembersInfo ClanMembers(Frame frame, IOcr ocr)
        {
            var plug = ClanMembersReader;
            if (plug != null)
            {
                try
                {
                    ClanMembersInfo read = plug(frame, ocr);
                    if (read != null) return read;
                }
                catch (Exception ex)
                {
                    var failed = new ClanMembersInfo();
                    failed.Note("the clan member reader failed: " + ex.Message);
                    return failed;
                }
            }
            var info = new ClanMembersInfo();
            info.Note("no clan member list reader is plugged in");
            info.Confidence = 0;
            return info;
        }

        // ---- geometry of the Members tab (1080x1920): header at the top, member cards between the announcement and the grey band at 1586.
        static readonly Rect ClanNameBox = new Rect(180, 22, 560, 62), ClanTierBox = new Rect(180, 84, 330, 32), ClanPowerBox = new Rect(180, 114, 420, 34), ClanCountBox = new Rect(180, 146, 330, 34);
        const int RowLeft = 33, RowWidth = 1014;
        /// <summary>A card is about 125 px tall (rows are 142 px apart).</summary>
        const int RowMinHeight = 100, RowMaxHeight = 150, RowFullHeight = 118;

        /// <summary>The member cards on the page: runs of non-white pixels down the card's middle column that stand on white both sides of the card.</summary>
        static List<Rect> ClanCardRects(Frame f, out int clipped)
        {
            clipped = 0;
            var cards = new List<Rect>();
            int y = Layout.ClanListTop;
            while (y < Layout.ClanListBottom + 40)
            {
                if (!NonWhite(f, 600, y) || !NonWhite(f, 960, y)) { y++; continue; }
                int start = y;
                while (y < Layout.ClanListBottom + 40 && NonWhite(f, 600, y) && NonWhite(f, 960, y)) y++;
                int end = y;   // exclusive
                int height = end - start;
                if (height < RowMinHeight || height > RowMaxHeight + 60) continue;   // a button or bar, not a member card
                // a card has white to its left and right at its middle (the announcement panel, the grey footer and the tab bar do not)
                int mid = start + height / 2;
                if (NonWhite(f, 12, mid) || NonWhite(f, 1068, mid)) continue;
                bool cutTop = start <= Layout.ClanListTop + 2, cutBottom = end >= Layout.ClanListBottom - 1 || height < RowFullHeight;
                if (cutTop || cutBottom) { clipped++; continue; }
                if (height > RowMaxHeight) continue;
                cards.Add(new Rect(RowLeft, start, RowWidth, height));
            }
            return cards;
        }

        /// <summary>The top of the white space above a card: just under the lowest run of at least 10 non-white rows (a card, maybe cut off) between <paramref name="from"/> and the card.</summary>
        static int GapTop(Frame f, int from, int cardTop)
        {
            int run = 0;
            for (int y = cardTop - 1; y >= from; y--)
            {
                if (NonWhite(f, 600, y) && NonWhite(f, 960, y)) { if (++run >= 10) return y + run; }
                else run = 0;
            }
            return from;
        }

        static bool NonWhite(Frame f, int x, int y)
        {
            var p = f.Px(x, y);
            return Math.Min(p.r, Math.Min(p.g, p.b)) < 240;
        }

        /// <summary>True when the strip between two points of the list is plain white (no card begins in it). Ignores the red back button at the left.</summary>
        static bool WhiteStrip(Frame f, int top, int bottom)
        {
            if (bottom <= top) return true;
            return Px.Fraction(f, Rect.FromEdges(130, top, 1047, bottom), Px.BrightWhite) >= 0.995;
        }

        // ---- built-in reader

        /// <summary>
        /// Reads the clan header and the member cards of the Members tab. Name, power, role and last-active line are each read several ways
        /// (different enlargements and ink preparations) and the most frequent reading wins. The own row (highlighted blue) has no last-active
        /// line and reads <c>"self"</c>. A card whose name cannot be read is skipped. <see cref="ClanMembersInfo.ReachedEnd"/> is true only when
        /// no card was skipped and either white follows the last card or the cards read equal the member count.
        /// </summary>
        public static ClanMembersInfo ReadClanMembers(Frame frame, IOcr ocr)
        {
            var info = new ClanMembersInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            if (ocr == null) { info.Note("no text recognition available"); info.Confidence = 0; return info; }
            Classification page = new ScreenClassifier(ocr).Classify(f);
            if (page.Id != ScreenId.ClanMembers || page.Confidence < ScreenClassifier.Trusted)
            {
                info.Note("this frame is not the clan Members tab (" + page + ")");
                info.Confidence = 0;
                return info;
            }

            ReadClanHeader(f, ocr, info);

            int clipped;
            List<Rect> cards = ClanCardRects(f, out clipped);
            info.SkippedRows = clipped;
            // The list is grouped by rank under headers such as "R3 3/7" (live 2026-11-06), drawn in a wider gap between two cards. The short
            // rank on a card ("R3") reads as nothing with Windows OCR, but the header line reads ("R3 317"): rows under a header that have no
            // readable rank of their own get the header's.
            string sectionRank = null;
            bool headerSeen = false;
            int previousBottom = Layout.ClanListTop;
            foreach (Rect card in cards)
            {
                // The gap starts under any card above it: on a scrolled page that is a card cut off by the announcement (live 2026-11-15), which is
                // no header (a header's rule is a few pixels tall, a card is a tall run of grey).
                int gapTop = GapTop(f, previousBottom, card.Y);
                if (card.Y - gapTop >= 40)
                {
                    // A header in the gap decides the section: its rank, or NONE when it is another word or cannot be read. The rank of the
                    // section above must never carry over to rows under a header that was not understood (an "RI 217" for "R1 2/7" would
                    // give R1 members the rank R3). A gap with no ink at all is only space: the section goes on.
                    Rect gap = Rect.FromEdges(20, gapTop + 4, 400, card.Y - 4);
                    if (gap.Height >= 16 && !InkBox(f, gap).IsEmpty) { sectionRank = ReadSectionRank(f, ocr, gap); headerSeen = true; }
                }
                previousBottom = card.Bottom;
                ClanMemberRow row = ReadClanRow(f, ocr, card);
                if (row == null) { info.SkippedRows++; info.Note("a member row at y " + card.Y + " has no readable name: skipped"); continue; }
                if (row.Role == null && sectionRank != null && !row.IsSelf) row.Role = sectionRank;
                row.HeaderAbove = headerSeen;
                info.Rows.Add(row);
            }

            // The end of the list: nothing skipped, and white (not a further card) between the last card and the page's lower edge, or every member read.
            if (info.SkippedRows == 0)
            {
                int bottom = cards.Count == 0 ? Layout.ClanListTop : cards[cards.Count - 1].Bottom;
                bool whiteBelow = WhiteStrip(f, bottom + 4, Layout.ClanListBottom - 2);
                bool allRead = info.MemberCount.HasValue && info.Rows.Count >= info.MemberCount.Value && info.Rows.Count > 0;
                info.ReachedEnd = (whiteBelow && info.Rows.Count > 0) || allRead;
            }
            if (info.MemberCount.HasValue && info.Rows.Count < info.MemberCount.Value && info.ReachedEnd)
                info.Note("the page shows " + info.Rows.Count + " of " + info.MemberCount.Value + " members");

            if (info.Rows.Count == 0) { info.Confidence = 0; info.Note("no member row could be read"); return info; }
            double c = 0.55;
            if (info.ClanName != null) c += 0.15;
            if (info.MemberCount.HasValue && info.Rows.Count == info.MemberCount.Value) c += 0.15;
            if (info.Rows.All(r => r.Power.HasValue && r.Role != null && r.LastActiveText != null)) c += 0.15;
            info.Confidence = Rd.Clamp01(c);
            return info;
        }

        static void ReadClanHeader(Frame f, IOcr ocr, ClanMembersInfo info)
        {
            // the clan name with its tag: white outlined text on the dark header
            var names = new List<string>();
            foreach (Attempt a in new[] { Attempt.White2, Attempt.Plain2, Attempt.White3, Attempt.Invert2, Attempt.Plain3 })
            {
                string t = Rd.Tidy(Rd.Text(ocr, f, ClanNameBox, a));
                t = Regex.Replace(t, @"\(([A-Za-z0-9]{2,6})\)\s*$", "[$1]");
                if (Regex.Matches(t, "[A-Za-z0-9]").Count >= 3) names.Add(t);
            }
            info.ClanName = Majority(names);
            if (info.ClanName == null) info.Note("the clan name was not read");

            foreach (Attempt a in new[] { Attempt.White2, Attempt.Plain2, Attempt.White3, Attempt.Invert2 })
            {
                Match m = Regex.Match(Rd.Text(ocr, f, ClanTierBox, a), @"Tier\W{0,3}([A-Za-z0-9])\b", RegexOptions.IgnoreCase);
                if (m.Success) { info.Tier = "Tier-" + m.Groups[1].Value.ToUpperInvariant(); break; }
            }

            double? power = Rd.VoteAmount(ocr, f, ClanPowerBox, HasMagnitude, 2,
                Attempt.White2, Attempt.Plain2, Attempt.White3, Attempt.Invert2, Attempt.Plain3);
            if (power.HasValue) info.TotalPower = power;

            foreach (Attempt a in new[] { Attempt.White2, Attempt.Plain2, Attempt.White3, Attempt.Invert2, Attempt.Plain3 })
            {
                int have, cap;
                if (TryMemberCount(Rd.Text(ocr, f, ClanCountBox, a), out have, out cap)) { info.MemberCount = have; info.MemberCapacity = cap; break; }
            }
        }

        /// <summary>"Members: 2/50", also with the slash read as a digit one ("Members: 2150") or an L.</summary>
        internal static bool TryMemberCount(string text, out int have, out int capacity)
        {
            have = capacity = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            Match direct = Regex.Match(text, @"(\d{1,3})\s*[/\\]\s*(\d{1,3})");
            if (direct.Success)
            {
                int a = int.Parse(direct.Groups[1].Value, CultureInfo.InvariantCulture), b = int.Parse(direct.Groups[2].Value, CultureInfo.InvariantCulture);
                if (b > 0 && a <= b) { have = a; capacity = b; return true; }
            }
            // "2150": 2, a slash read as 1, 50. Take the split whose capacity is the usual 50, else the first with a smaller or equal count.
            Match run = Regex.Match(text, @"(?<=:\s*|^\s*)(\d{3,6})\b");
            if (!run.Success) run = Regex.Match(text, @"(\d{3,6})\s*$");
            if (!run.Success) return false;
            string d = run.Groups[1].Value;
            int bestHave = 0, bestCap = 0; bool found = false;
            for (int i = 1; i < d.Length - 1; i++)
            {
                if (d[i] != '1') continue;
                int a = int.Parse(d.Substring(0, i), CultureInfo.InvariantCulture), b = int.Parse(d.Substring(i + 1), CultureInfo.InvariantCulture);
                if (b < 1 || b > 100 || a > b) continue;
                if (!found || b == 50) { bestHave = a; bestCap = b; found = true; if (b == 50) break; }
            }
            if (!found) return false;
            have = bestHave; capacity = bestCap;
            return true;
        }

        /// <summary>
        /// <paramref name="name"/> with a capital wherever any reading of it (ignoring case) had one, for letters whose capital has its own shape. Windows
        /// OCR drops such a capital now and then but does not add one: PlumtArte read "plumtArte" in five readings of six (live 2026-11-17,
        /// research\live-w17). Letters whose capital is only a bigger small letter (c o s v w x z) keep the majority's case: "windcarver" was also
        /// read "Windcarver" (live 2026-11-15).
        /// </summary>
        internal static string MostCapitals(IList<string> readings, string name)
        {
            if (name == null) return null;
            char[] chars = name.ToCharArray();
            foreach (string r in readings.Where(x => x != null && x.Length == name.Length && string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
                for (int i = 0; i < chars.Length; i++)
                    if (char.IsUpper(r[i]) && char.IsLower(chars[i]) && "cosvwxz".IndexOf(chars[i]) < 0) chars[i] = r[i];
            return new string(chars);
        }

        static string Majority(IList<string> items)
        {
            if (items.Count == 0) return null;
            return items.GroupBy(s => s, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => items.IndexOf(g.Key)).First().Key;
        }

        static readonly string[] ClanRoleWords = { "Leader", "Co-Leader", "Commander", "Elder", "Member", "Officer", "Deputy", "Captain", "Veteran", "Recruit", "Admin", "Manager" };

        /// <summary>The printed rank: a known word, R1..R5, or another short word seen in at least two readings. Null when unreadable.</summary>
        /// <summary>"R" and the rank digit as read; an S is a 5.</summary>
        static string RankOf(string digit) { return "R" + (digit == "S" || digit == "s" ? "5" : digit); }

        internal static string CanonicalRole(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string t = Regex.Replace(text, @"[^A-Za-z0-9\- ]", " ").Trim();
            // An R5 reads as "RS" (live 2026-11-17, researchive-w17: every reading of the R5 cards), the S being the 5.
            Match whole = Regex.Match(t, @"^[Rr]\s?([1-5Ss])$");
            if (whole.Success) return RankOf(whole.Groups[1].Value);
            foreach (string token in t.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).OrderByDescending(x => x.Length))
            {
                Match r = Regex.Match(token, @"^[Rr]\s?([1-5Ss])$");
                if (r.Success) return RankOf(r.Groups[1].Value);
                string letters = Regex.Replace(token, "[^A-Za-z]", "");
                if (letters.Length < 4) continue;
                foreach (string w in ClanRoleWords)
                {
                    string wl = Regex.Replace(w, "[^A-Za-z]", "");
                    if (Fuzzy.Whole(letters, wl) <= (wl.Length >= 8 ? 2 : wl.Length >= 6 ? 1 : 0)) return w;
                }
            }
            return null;
        }

        /// <summary>A short alphabetic rank word that is not in the known list ("Warlord"): kept as printed when two readings agree.</summary>
        static string OtherRoleWord(string text)
        {
            Match m = Regex.Match(text ?? "", @"\b([A-Z][a-z]{3,11})\b");
            return m.Success ? m.Groups[1].Value : null;
        }

        static ClanMemberRow ReadClanRow(Frame f, IOcr ocr, Rect card)
        {
            int y0 = card.Y;
            bool self = Px.Fraction(f, new Rect(560, y0 + 30, 300, 60), Px.BrightBlue) >= 0.9;
            var row = new ClanMemberRow { Rect = card, IsSelf = self };

            // name: the first word beside the avatar (an icon after it reads as junk tokens; the longest plausible token wins each reading)
            var names = new List<string>();
            Rect nameBox = new Rect(158, y0 + 4, 480, 48);
            foreach (Attempt a in new[] { Attempt.White2, Attempt.White3, Attempt.Plain2, Attempt.Invert2, Attempt.Plain3 })
            {
                string n = NameFrom(Rd.Lines(ocr, f, nameBox, a));
                if (n != null) names.Add(n);
            }
            row.Name = MostCapitals(names, Majority(names));
            if (row.Name == null) return null;

            // power: orange digits after the crossed swords
            Rect powerBox = new Rect(196, y0 + 50, 330, 38);
            row.Power = Rd.VoteAmount(ocr, f, powerBox, HasMagnitude, 2, Attempt.Orange3, Attempt.Orange2, Attempt.Plain3, Attempt.White3, Attempt.Plain2, Attempt.Invert2);

            // role: black text at the right edge of the card
            Rect roleBox = new Rect(730, y0 + 40, 308, 44);
            var roles = new List<string>(); var others = new List<string>();
            foreach (Attempt a in new[] { Attempt.Plain2, Attempt.Plain3, Attempt.Invert2, Attempt.White2, Attempt.Invert3 })
            {
                string t = Rd.Tidy(Rd.Text(ocr, f, roleBox, a));
                string role = CanonicalRole(t);
                if (role != null) roles.Add(role); else { string o = OtherRoleWord(t); if (o != null) others.Add(o); }
            }
            if (roles.Count == 0)
            {
                // Live 2026-11-06: the short rank "R3" (right-aligned, about 30 px wide) reads as nothing in the wide box. Read the dark ink's
                // own box, larger.
                Rect ink = InkBox(f, roleBox);
                if (!ink.IsEmpty)
                    foreach (Attempt a in new[] { Attempt.Plain3, Attempt.Invert3, Attempt.Plain2, Attempt.White3, Attempt.Dark3, Attempt.Dark2 })
                    {
                        string role = CanonicalRole(Rd.Tidy(Rd.Text(ocr, f, ink, a)));
                        if (role != null) roles.Add(role);
                    }
            }
            if (roles.Count == 0)
            {
                // The rank as a clean dark-ink mask in a tight box at the card's right edge, alone and behind a context word (the R5 cards read
                // only this way, as "RS", live 2026-11-17).
                Rect ink = InkBox(f, roleBox);
                if (!ink.IsEmpty)
                    foreach (string t in WhiteNumbers.ReadLineReadings(ocr, f, ink, WhiteNumbers.DarkInk))
                    {
                        string role = CanonicalRole(Rd.Tidy(t));
                        if (role != null && Regex.IsMatch(role, @"^R[1-5]$")) roles.Add(role);
                    }
                if (roles.Count < 2 || roles.Distinct().Count() > 1) roles.Clear();
            }
            row.Role = Majority(roles);
            if (row.Role == null) { string o = Majority(others); if (o != null && others.Count(x => x == o) >= 2) row.Role = o; }

            // last active: the third line (green "Online"); the own row has none
            if (self) row.LastActiveText = "self";
            else row.LastActiveText = ReadLastActive(f, ocr, new Rect(158, y0 + 84, 340, 32), new Rect(158, y0 + 84, 340, 28));
            return row;
        }

        /// <summary>The player's name from the OCR lines of the name box: the longest plausible word that starts near the avatar.</summary>
        static string NameFrom(OcrLine[] lines)
        {
            string best = null;
            foreach (OcrLine line in lines)
                foreach (OcrWord w in line.Words)
                {
                    string t = w.Text.Trim(',', '.', ':', ';', '|', '\'', '"', '-', '!', '(', ')');
                    if (t.Length < 2 || !Regex.IsMatch(t, @"^[\p{L}\p{N}_\-\.]+$") || Regex.Matches(t, @"[\p{L}\p{N}]").Count < 2) continue;
                    if (best == null || t.Length > best.Length) best = t;
                }
            return best;
        }

        /// <summary>The rank of a section header between cards ("R3 3/7", read as "R3 317"): R1..R5, or null when the gap holds no such header.</summary>
        internal static string ReadSectionRank(Frame f, IOcr ocr, Rect gap)
        {
            if (gap.Height < 16 || InkBox(f, gap).IsEmpty) return null;
            var ranks = new List<string>();
            foreach (Attempt a in new[] { Attempt.Plain2, Attempt.Plain3, Attempt.Invert2 })
            {
                // "R2 1/7" reads as "R2 117" or "R2117" (the slash a one, the space lost), and an "R1" as "RI": the rank digit may be followed
                // by anything but a letter. R0, R6 and other words (Elders, Rank) are no rank.
                Match m = Regex.Match(Rd.Tidy(Rd.Text(ocr, f, gap, a)) ?? "", @"^\W*[Rr]\s?([1-5Il|Ss])(?![A-Za-z])");
                if (m.Success) ranks.Add(char.IsDigit(m.Groups[1].Value[0]) || m.Groups[1].Value == "S" || m.Groups[1].Value == "s" ? RankOf(m.Groups[1].Value) : "R1");
            }
            if (ranks.Count >= 2) return Majority(ranks);
            // Live 2026-11-17 (research\live-w17): Windows OCR returned nothing at all for "R5 2" read as it is, while "R4 2" read. The header's
            // words (above its rule) are also read as a clean dark-ink mask, alone and behind a context word, like the age line. Only a reading
            // that starts with a rank counts, and two must agree, so a misread can still only leave the rank unknown.
            Rect words = HeaderWords(f, gap);
            if (!words.IsEmpty)
            {
                var masked = new List<string>();
                foreach (string t in WhiteNumbers.ReadLineReadings(ocr, f, words, WhiteNumbers.DarkInk))
                {
                    Match m = Regex.Match(Rd.Tidy(t) ?? "", @"^\W*[Rr]\s?([1-5Ss])(?![A-Za-z])");
                    if (m.Success) masked.Add(RankOf(m.Groups[1].Value));
                }
                if (masked.Count >= 2 && masked.Distinct().Count() == 1) return masked[0];
                if (masked.Count >= 3) { string top = Majority(masked); if (masked.Count(x => x == top) * 3 >= masked.Count * 2) return top; }
            }
            return null;
        }

        /// <summary>The header's words in a gap between cards: the dark ink above the header's long black rule (a row dark across most of the gap's width).</summary>
        internal static Rect HeaderWords(Frame f, Rect gap)
        {
            int bottom = gap.Bottom;
            for (int y = gap.Y; y < gap.Bottom; y++)
            {
                int dark = 0;
                for (int x = gap.X; x < gap.Right; x++) { var p = f.Px(x, y); if (p.r < 80 && p.g < 80 && p.b < 80) dark++; }
                if (dark * 10 >= gap.Width * 8) { bottom = y; break; }
            }
            Rect above = Rect.FromEdges(gap.X, gap.Y, gap.Right, Math.Max(gap.Y, bottom - 2));
            return above.Height < 12 ? new Rect(0, 0, 0, 0) : above;
        }

        /// <summary>The bounding box of dark text inside <paramref name="area"/> with a margin (empty when there is no ink).</summary>
        internal static Rect InkBox(Frame f, Rect area)
        {
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            for (int y = area.Y; y < area.Bottom; y++)
                for (int x = area.X; x < area.Right; x++)
                {
                    var p = f.Px(x, y);
                    if (p.r < 80 && p.g < 80 && p.b < 80) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
                }
            if (x1 < 0 || x1 - x0 < 6 || y1 - y0 < 8) return new Rect(0, 0, 0, 0);
            return Rect.FromEdges(Math.Max(area.X, x0 - 14), Math.Max(area.Y, y0 - 8), Math.Min(area.Right, x1 + 14), Math.Min(area.Bottom, y1 + 8));
        }

        /// <summary>
        /// Windows OCR's slips in an age. Digits: l, I and | for 1, O and o for 0 ("lh ago" is 1h ago, live 2026-11-06), B for 8, Z and z for 2, S and
        /// s for 5 ("Bh ago", "zd ago", "Sh ago"). The unit: this font's h reads as b right before "ago" ("4b ago" is 4h ago, live 2026-11-15). A g
        /// stays a g: it was read for both an 8 and a 9.
        /// </summary>
        internal static string RepairAge(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            // Letters stand for digits only in a real age line, which always says "ago": a bare "Ih", "Id" or "lm" is noise, never an age.
            // (A look-behind, not \b: a bar has no word boundary before it.)
            if (!Regex.IsMatch(text, @"ag[o0]", RegexOptions.IgnoreCase)) return text;
            string t = Regex.Replace(text, @"(?<![A-Za-z0-9])([0-9lI|OoBZzSs]{1,4})(\s*)b(?=\s*ag[o0])", "$1$2h");
            return Regex.Replace(t, @"(?<![A-Za-z0-9])([0-9lI|OoBZzSs]{1,4})(\s*)(mo|mon|months?|mins?|minutes?|m|hrs?|hours?|h|days?|d|weeks?|wk|w|years?|yrs?|y)\b", m =>
            {
                string digits = m.Groups[1].Value;
                // "om", "Oh" alone: not an age (the game never shows a zero age; it says Online). Any other slip before a unit in a line that says
                // "ago" is a digit: the line is always "<number><unit> ago" ("Sh ago" is 5h ago, live 2026-11-15).
                if (!Regex.IsMatch(digits, @"[0-9lI|BZzSs]")) return m.Value;
                digits = digits.Replace('l', '1').Replace('I', '1').Replace('|', '1').Replace('O', '0').Replace('o', '0')
                    .Replace('B', '8').Replace('Z', '2').Replace('z', '2').Replace('S', '5').Replace('s', '5');
                return digits + m.Groups[2].Value + m.Groups[3].Value;
            });
        }

        static readonly Regex AgeForm = new Regex(@"(\d{1,4})\s*(mo|mon|months?|mins?|minutes?|m|hrs?|hours?|h|days?|d|weeks?|wk|w|years?|yrs?|y)\b", RegexOptions.IgnoreCase);

        /// <summary>"Online" or an offline form ("15m ago", "3h ago", "2d ago", "Offline"), raw as shown; null when no line is there or it reads as neither.</summary>
        internal static string LastActiveFrom(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string t = Rd.Tidy(text);
            if (Fuzzy.Contains(t, "online") && t.Length <= 12) return "Online";
            Match age = AgeForm.Match(t);
            if (!age.Success) age = AgeForm.Match(RepairAge(t));
            if (age.Success) return age.Value.Trim() + (Regex.IsMatch(t, @"ago", RegexOptions.IgnoreCase) || Fuzzy.Contains(t, "ago") ? " ago" : "");
            if (Fuzzy.Contains(t, "offline") && t.Length <= 14) return "Offline";
            if (Regex.IsMatch(t, @"^\W*(just\s+now|now)\W*$", RegexOptions.IgnoreCase)) return "Just now";
            return null;
        }

        static string ReadLastActive(Frame f, IOcr ocr, Rect box, Rect darkBox)
        {
            var found = new List<string>();
            // "Online" is dark green text (read best as bright-coloured ink on white); an offline age is plain text of an unseen colour
            foreach (Attempt a in new[] { Attempt.Orange3, Attempt.Plain3, Attempt.White3, Attempt.Orange2, Attempt.Plain2, Attempt.Invert2, Attempt.White2, Attempt.Invert3 })
            {
                string v = LastActiveFrom(Rd.Text(ocr, f, box, a));
                if (v != null) found.Add(v);
            }
            // An offline age is small dark grey text (41/41/41 on the 206 grey card). Read as it is, it came back as "Bh ago", "4b ago", or as "ago"
            // alone when its first word is short ("11h ago"; live 2026-11-15, research\live-w15): it is also read as a clean dark-ink mask, alone and
            // behind a context word. The box starts under the crossed swords of the power line, so only the age's glyphs are in it.
            foreach (string t in WhiteNumbers.ReadLineReadings(ocr, f, darkBox, WhiteNumbers.DarkInk))
            {
                string v = LastActiveFrom(t);
                if (v != null) found.Add(v);
            }
            return Majority(found);
        }

        // ---- the whole list, page by page

        /// <summary>
        /// Puts the pages of a scrolled member list together (live 2026-11-15: 11 members, about 7 per page, research\live-w15). A row is matched to a
        /// member already seen by its name (ignoring case: OCR drops a capital now and then, "plumtArte"), or else by a spelling that differs only by
        /// OCR's look-alike slips with the same power, so a member shown on two pages counts once. A member is never matched by a second row of the
        /// same page. Each member keeps every reading: the name read most often (a tie between spellings that differ only in case goes to the
        /// one with more capitals, which OCR loses but never adds; any other tie to the first seen), the first role and power read, and the last-active text read most often. A row at the top of a
        /// page without a section header above it on that page continues the section of the member before it (its R1..R5 rank), which an earlier
        /// page showed with its header. The header (clan name, member count) is the first page's; the end of the list is the last page's.
        /// </summary>
        public static ClanMembersInfo MergeClanPages(IList<ClanMembersInfo> pages)
        {
            var merged = new ClanMembersInfo();
            if (pages == null || pages.Count == 0) return merged;
            ClanMembersInfo first = pages.FirstOrDefault(p => p != null && p.ClanName != null) ?? pages[0];
            merged.ClanName = first.ClanName; merged.Tier = first.Tier; merged.TotalPower = first.TotalPower;
            ClanMembersInfo counted = pages.FirstOrDefault(p => p != null && p.MemberCount.HasValue);
            if (counted != null) { merged.MemberCount = counted.MemberCount; merged.MemberCapacity = counted.MemberCapacity; }

            var members = new List<MergedMember>();
            int pageNo = 0;
            foreach (ClanMembersInfo page in pages)
            {
                pageNo++;
                if (page == null) continue;
                foreach (ClanMemberRow row in page.Rows)
                {
                    if (row == null || string.IsNullOrWhiteSpace(row.Name)) continue;
                    // Two rows of one page are always two members, so a member that already has a row from this page is never matched again. An exact
                    // name (ignoring case) wins over a near one, so "Knight01" never takes the row of a "Knight02" read on the same page as itself.
                    var open = members.Where(x => !x.Pages.Contains(pageNo)).ToList();
                    MergedMember m = open.FirstOrDefault(x => x.SameName(row)) ?? open.FirstOrDefault(x => x.NearName(row));
                    if (m == null)
                    {
                        m = new MergedMember();
                        // a row with no rank of its own and no header above it on its page continues the previous member's section
                        if (row.Role == null && !row.IsSelf && !row.HeaderAbove && members.Count > 0)
                        {
                            string before = members[members.Count - 1].Role;
                            if (before != null && Regex.IsMatch(before, @"^R[1-5]$")) m.CarriedRole = before;
                        }
                        members.Add(m);
                    }
                    m.Add(row);
                    m.Pages.Add(pageNo);
                }
            }
            foreach (MergedMember m in members) merged.Rows.Add(m.ToRow());
            ClanMembersInfo last = pages.LastOrDefault(p => p != null);
            merged.ReachedEnd = last != null && last.ReachedEnd;
            merged.SkippedRows = last == null ? 0 : last.SkippedRows;
            if (merged.MemberCount.HasValue && merged.Rows.Count < merged.MemberCount.Value) merged.Note("the pages show " + merged.Rows.Count + " of " + merged.MemberCount.Value + " members");
            foreach (ClanMembersInfo page in pages.Where(p => p != null)) foreach (string n in page.Notes) if (!n.StartsWith("the page shows", StringComparison.Ordinal)) merged.Note(n);
            merged.Confidence = merged.Rows.Count == 0 ? 0 : pages.Where(p => p != null).Max(p => p.Confidence);
            return merged;
        }

        sealed class MergedMember
        {
            readonly List<string> names = new List<string>(), ages = new List<string>();
            public readonly HashSet<int> Pages = new HashSet<int>();
            public string Role, CarriedRole;
            double? power;
            bool self;
            Rect rect;

            public bool SameName(ClanMemberRow row)
            {
                return names.Any(n => string.Equals(n, row.Name, StringComparison.OrdinalIgnoreCase));
            }

            /// <summary>
            /// A near name is the same member only when the two spellings differ by OCR's look-alike slips alone ("Marblehorni" / "Marblehorn1",
            /// "Corvo58" / "Corv058") and the power reads the same (the game prints 3 digits). Any other difference ("Knight01" / "Knight03") is
            /// another member: folding two members together would lose one (review 0.3.10).
            /// </summary>
            public bool NearName(ClanMemberRow row)
            {
                if (!power.HasValue || !row.Power.HasValue || Math.Abs(power.Value - row.Power.Value) > Math.Max(1e6, power.Value * 0.005)) return false;
                string other = LookAlike(row.Name);
                return other.Length >= 4 && names.Any(n => LookAlike(n) == other);
            }

            /// <summary>A name with OCR's look-alike glyphs folded together: i, l, I, | and 1; o, O and 0; s, S and 5; b, B and 8; z, Z and 2; case ignored.</summary>
            static string LookAlike(string name)
            {
                var sb = new System.Text.StringBuilder();
                foreach (char c in (name ?? "").Trim().ToLowerInvariant())
                    sb.Append(c == 'i' || c == 'l' || c == '|' ? '1' : c == 'o' ? '0' : c == 's' ? '5' : c == 'b' ? '8' : c == 'z' ? '2' : c);
                return sb.ToString();
            }

            public void Add(ClanMemberRow row)
            {
                names.Add(row.Name.Trim());
                if (Role == null && row.Role != null) Role = row.Role;
                if (!power.HasValue && row.Power.HasValue) power = row.Power;
                if (row.LastActiveText != null) ages.Add(row.LastActiveText);
                self |= row.IsSelf;
                if (rect.IsEmpty) rect = row.Rect;
            }

            public ClanMemberRow ToRow()
            {
                // the spelling read most often (ties: the first seen), written with the most capitals any reading of it had, because OCR loses
                // capitals ("plumtArte" in most readings of PlumtArte, live 2026-11-17) but does not add them
                var spellings = names.GroupBy(n => n, StringComparer.Ordinal).Select(g => new { Name = g.Key, Count = g.Count(), First = names.IndexOf(g.Key) }).ToList();
                int top = spellings.Max(g => g.Count);
                string lead = spellings.Where(g => g.Count == top).OrderBy(g => g.First).First().Name;
                string name = MostCapitals(names, lead);
                string age = ages.Count == 0 ? null : ages.GroupBy(a => a, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => ages.IndexOf(g.Key)).First().Key;
                if (self) age = "self";
                return new ClanMemberRow { Name = name, Role = Role ?? (self ? null : CarriedRole), Power = power, LastActiveText = age, IsSelf = self, Rect = rect };
            }
        }
    }
}
