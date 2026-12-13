using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>What the bottom section of the "Probability Information" panel (the forge level's own upgrade) shows.</summary>
    public enum ForgePanelState
    {
        Unknown,
        /// <summary>"Upgrade your forge level in order to forge equipment from higher civilizations": a bar of tier blocks and a blue "Tier Up" button with a crown price.</summary>
        TierUp,
        /// <summary>Every block is filled and a blue "Start Upgrade" button starts the timed upgrade.</summary>
        StartUpgrade,
        /// <summary>"Upgrade in progress....": a timer bar and a grey "Skip" button that costs gems (never pressed).</summary>
        InProgress,
        /// <summary>The bar reads "Complete" and a blue "Upgrade" button claims the new level.</summary>
        Complete,
        /// <summary>The upgrade header (tier blocks) with a grey, gem-free button that is not Skip: the action exists but cannot be pressed yet (not enough crowns).</summary>
        Disabled
    }

    /// <summary>What a button's words say, for the forge panel's bottom button.</summary>
    public enum ForgeLabelKind { None, Skip, TierUp, StartUpgrade, Upgrade }

    /// <summary>
    /// The forge panel read from one frame: level, state, timer, tier blocks, price, crown balance and where the action button is.
    /// The button is LOCATED on the frame (the panel's bottom layout moves with its state and with the screen), never assumed.
    /// </summary>
    public sealed class ForgePanelInfo : ReadResult
    {
        public ForgePanelState State { get; set; }
        public int? Level { get; set; }
        /// <summary>The level the upgrade leads to ("Level 19 > Level 20"): always Level + 1 when both were read.</summary>
        public int? NextLevel { get; set; }
        /// <summary>InProgress: the time left shown in the bar.</summary>
        public TimeSpan? Timer { get; set; }
        /// <summary>The tier-block bar (TierUp and StartUpgrade): blocks filled and blocks in all. Null when the bar was not read cleanly.</summary>
        public int? TierFilled { get; set; }
        public int? TierTotal { get; set; }
        /// <summary>TierUp: the crown price printed on the button.</summary>
        public double? Price { get; set; }
        /// <summary>The size of the price's last printed digit ("144k" is known to within 1000): a caller judges the price at its high end, Price + PriceStep.</summary>
        public double? PriceStep { get; set; }
        /// <summary>The price was printed with a unit letter ("144k"), as read by every agreeing attempt.</summary>
        public bool PriceUnitRead { get; set; }
        /// <summary>The crown balance as printed in the panel's header ("396k" = 396000).</summary>
        public double? Crowns { get; set; }
        /// <summary>The balance minus one unit of its last printed digit: what is certainly there (the game rounds balances).</summary>
        public double? CrownsLow { get; set; }
        /// <summary>The balance was printed with a unit letter ("396k"), as read by every agreeing attempt.</summary>
        public bool CrownsUnitRead { get; set; }
        /// <summary>The located bottom button (empty when none was found).</summary>
        public Rect Action { get; set; }
        public bool ActionBlue { get; set; }
        public bool ActionGrey { get; set; }
        /// <summary>What the button reads.</summary>
        public ForgeLabelKind ActionKind { get; set; }
        public string ActionText { get; set; }
        /// <summary>A pink gem mark is on or beside the button or in the panel's bottom section.</summary>
        public bool Gem { get; set; }
        /// <summary>The price is marked by the gold crown icon (never by a gem).</summary>
        public bool CrownIcon { get; set; }
        /// <summary>The panel's red close button (centre y), or 0.</summary>
        public int CloseY { get; set; }
        public Rect Bar { get; set; }

        /// <summary>True when the action button can be pressed: blue, gem free, and its words are one of the three actions.</summary>
        public bool Actionable
        {
            get
            {
                return !Action.IsEmpty && ActionBlue && !Gem && (ActionKind == ForgeLabelKind.TierUp || ActionKind == ForgeLabelKind.StartUpgrade || ActionKind == ForgeLabelKind.Upgrade);
            }
        }
    }

    /// <summary>What Home shows about the forge: the "Forge Level N" button and the timer under it while an upgrade runs.</summary>
    public sealed class HomeForgeInfo : ReadResult
    {
        public int? Level { get; set; }
        /// <summary>The upgrade timer printed under the button ("22h 16m"); null when none is shown (or it could not be read).</summary>
        public TimeSpan? Timer { get; set; }
        public string TimerText { get; set; }
        /// <summary>Something is printed under the button but it is not a readable duration.</summary>
        public bool TimerUnreadable { get; set; }
        /// <summary>The red notification dot on the button's top right corner: the game wants attention (an upgrade to claim, a tier to buy).</summary>
        public bool Marker { get; set; }
    }

    /// <summary>The words on the forge panel's bottom button.</summary>
    public static class ForgeLabel
    {
        /// <summary>The kind of a button text. Skip always wins; "Start Upgrade" is tested before the plain "Upgrade".</summary>
        public static ForgeLabelKind Kind(string text)
        {
            string t = text ?? "";
            if (Fuzzy.Contains(t, "skip")) return ForgeLabelKind.Skip;
            if (Fuzzy.Contains(t, "start upgrade") || (Fuzzy.Contains(t, "start") && Fuzzy.Contains(t, "upgrade"))) return ForgeLabelKind.StartUpgrade;
            if (Fuzzy.Contains(t, "tier up")) return ForgeLabelKind.TierUp;
            if (Fuzzy.Contains(t, "upgrade")) return ForgeLabelKind.Upgrade;
            return ForgeLabelKind.None;
        }

        /// <summary>
        /// Reads the words of a button (white outlined text on blue, grey or any face) with several settings and returns what they say.
        /// A reading of "Skip" in any attempt wins. Without an OCR engine the kind is None and the text empty.
        /// </summary>
        public static ForgeLabelKind Read(FrameFacts f, Rect button, out string text)
        {
            text = "";
            if (f == null || f.Ocr == null || button.IsEmpty) return ForgeLabelKind.None;
            Rect r = button.Inflate(4);
            string a = f.Text(r, 2, OcrPreprocess.WhiteTextOnDark), b = f.Text(r, 2);
            text = (a + " " + b).Trim();
            ForgeLabelKind kind = Kind(text);
            if (kind == ForgeLabelKind.None)
            {
                string c = f.Text(r, 3, OcrPreprocess.WhiteTextOnDark);
                text = (text + " " + c).Trim();
                kind = Kind(text);
            }
            return kind;
        }
    }

    /// <summary>
    /// Where the panel's parts are on one frame, measured from pixels: the white panel's edges, the coloured probability table, the bar
    /// and the bottom button. The panel's height follows its content and the frames of other devices are scaled differently, so every
    /// offset is a fraction of the panel's width.
    /// </summary>
    public sealed class ForgeGeometry
    {
        public int CloseY, Left, Right, TableTop, TableBottom, TableRows;
        public int Width { get { return Right - Left; } }
        public int CenterX { get { return (Left + Right) / 2; } }
        /// <summary>The bottom button's box (empty when none was found) and whether its face is the active blue (else the disabled grey).</summary>
        public Rect Action;
        public bool ActionBlue;
        /// <summary>The bar above the button (tier blocks, timer or "Complete"); empty when it was not found.</summary>
        public Rect Bar;
        /// <summary>True when the bar is drawn with an outline above and below an inside that is not black (tier blocks, "Complete").</summary>
        public bool BarOutlined;
        public bool HasAction { get { return !Action.IsEmpty; } }
        public bool HasBar { get { return !Bar.IsEmpty; } }

        static bool White(byte r, byte g, byte b) { return r > 225 && g > 225 && b > 225; }
        static bool Black(byte r, byte g, byte b) { return r < 65 && g < 65 && b < 65; }
        static bool Gold(byte r, byte g, byte b) { return r > 180 && g > 65 && g < 215 && b < 75; }
        // The disabled button faces are neutral greys: Skip short of gems (175,175,175), Tier Up short of crowns (163,163,163), the latter
        // seen live on 2026-11-05 22:04 ("Tier Up 131k" in red with 99.6k crowns). Both must be found, or the panel reads as unknown.
        static bool Grey(byte r, byte g, byte b) { return r >= 150 && r <= 190 && Math.Abs(r - g) <= 6 && Math.Abs(g - b) <= 6; }

        public static bool IsGold(byte r, byte g, byte b) { return Gold(r, g, b); }

        /// <summary>
        /// Finds the panel on the frame, given the centre y of its red close button. Returns null when the white panel and the ten-row
        /// probability table are not there (so a frame that is not this panel is never taken for it).
        /// </summary>
        public static ForgeGeometry Find(Frame f, int closeY)
        {
            if (f == null || closeY < 1000 || closeY > 1860) return null;
            int y = closeY - 70;
            int cx = Frame.RefWidth / 2;
            if (!PxWhite(f, cx, y)) return null;
            int left = cx, right = cx;
            while (left > 1 && PxWhite(f, left - 1, y)) left--;
            while (right < f.Width - 2 && PxWhite(f, right + 1, y)) right++;
            int width = right - left;
            if (width < 600 || width > 1000) return null;
            var g = new ForgeGeometry { CloseY = closeY, Left = left, Right = right };
            g.FindTable(f);
            if (g.TableRows < 8) return null;
            g.FindBar(f);
            g.FindAction(f);
            return g;
        }

        static bool PxWhite(Frame f, int x, int y)
        {
            var p = f.Px(x, y);
            return White(p.r, p.g, p.b);
        }

        /// <summary>Counts the coloured rows of the probability table along a column near the panel's right edge.</summary>
        void FindTable(Frame f)
        {
            int x = Right - Math.Max(6, (int)(0.02 * Width));
            int runStart = -1, whiteGap = 0;
            bool onPanel = false;   // the dark backdrop above the panel is not a table row
            var runs = new List<int[]>();   // start, end, colour class of the row's middle
            var shortRuns = new List<int[]>();   // start, end of a row cut by the table's scroll clip (shorter than a whole row)
            for (int y = 150; y < CloseY - 150; y++)
            {
                var p = f.Px(x, y);
                bool white = p.r >= 235 && p.g >= 235 && p.b >= 235;
                if (!onPanel) { if (white) onPanel = true; continue; }
                // The white gap between two rows runs across the whole table; a light spot of a row's pattern (Eternal's leaves) does not.
                if (white) { var q = f.Px(x - 40, y); white = q.r >= 235 && q.g >= 235 && q.b >= 235; }
                if (!white)
                {
                    if (runStart < 0) runStart = y;
                    whiteGap = 0;
                }
                else if (runStart >= 0)
                {
                    whiteGap++;
                    if (whiteGap >= 3)
                    {
                        int end = y - whiteGap + 1;
                        int len = end - runStart;
                        if (len >= 40 && len <= 110) runs.Add(new[] { runStart, end, RowClassOf(f, x, runStart, end) });
                        else if (len >= 4 && len < 40) shortRuns.Add(new[] { runStart, end });
                        runStart = -1; whiteGap = 0;
                    }
                }
            }
            // The table is ten coloured rows whose first five are grey, blue, green, yellow and red (the civilization colours): the window
            // of five that matches in order marks its first row. Other popups with coloured rows (Auto Forge) do not match.
            TableRows = 0; TableTop = TableBottom = -1;
            for (int i = 0; i + 4 < runs.Count; i++)
            {
                if (runs[i][2] != 1 || runs[i + 1][2] != 2 || runs[i + 2][2] != 3 || runs[i + 3][2] != 4 || runs[i + 4][2] != 5) continue;
                int count = Math.Min(10, runs.Count - i);
                int matched = 0;   // a whole thirteen-tier table in view: every row, so the rows under the tenth are not taken for the bar or the button
                while (i + matched < runs.Count && matched < TierClasses.Length && runs[i + matched][2] == TierClasses[matched]) matched++;
                if (matched > 10) count = matched;
                TableRows = count; TableTop = runs[i][0]; TableBottom = runs[i + count - 1][1];
                return;
            }
            // Since the game's 2026-11 update the table has thirteen tiers (Heroic, Infinite and Eternal were added, live 2026-11-18 08:22) and
            // scrolls inside the panel, so its first rows can be out of view. Then eight or more whole rows must follow the tiers' own colour
            // order without a gap; a row cut by the scroll clip just above them marks the table's top (the panel's headers sit above it).
            for (int i = 0; i + 7 < runs.Count; i++)
            {
                for (int k = 0; k < TierClasses.Length; k++)
                {
                    int n = 0;
                    while (i + n < runs.Count && k + n < TierClasses.Length && runs[i + n][2] == TierClasses[k + n]
                        && (n == 0 || runs[i + n][0] - runs[i + n - 1][1] <= 20)) n++;
                    if (n < 8) continue;
                    TableRows = n; TableTop = runs[i][0]; TableBottom = runs[i + n - 1][1];
                    foreach (int[] s in shortRuns)
                        if (s[1] <= TableTop && TableTop - s[1] <= 20) TableTop = s[0];
                    return;
                }
            }
        }

        /// <summary>
        /// The colour class of each tier's row, top to bottom: Primitive, Medieval, Early-Modern, Modern, Space, Interstellar, Multiverse,
        /// Quantum, Underworld, Divine, Heroic, Infinite, Eternal (live 2026-11-18). Divine is orange.
        /// </summary>
        static readonly int[] TierClasses = { 1, 2, 3, 4, 5, 6, 2, 7, 8, 9, 5, 7, 3 };

        /// <summary>
        /// The colour family of one table row: the most common class over a patch of its right half. The newer tiers' rows carry moving patterns
        /// (Multiverse's squares, Divine's stars, Eternal's leaves), so one pixel in the middle can land on a pattern and read as another colour or as
        /// nothing (live 2026-11-18 09:11 and 09:59: the same panel read as the forge panel on one frame and as Unknown on the next).
        /// </summary>
        static int RowClassOf(Frame f, int x, int top, int bottom)
        {
            var votes = new int[10];
            int mid = (top + bottom) / 2, half = Math.Max(4, (bottom - top) / 4);
            for (int y = mid - half; y <= mid + half; y += Math.Max(1, half / 2))
                for (int dx = 0; dx <= 120; dx += 6)
                {
                    var p = f.Px(x - dx, y);
                    votes[RowClass(p.r, p.g, p.b)]++;
                }
            int best = 0;
            for (int k = 1; k < votes.Length; k++) if (votes[k] > votes[best] || best == 0 && votes[k] > 0) best = k;
            // a row needs a clear colour: at least a quarter of the patch
            int total = 0; foreach (int v in votes) total += v;
            return best > 0 && votes[best] * 4 >= total ? best : 0;
        }

        /// <summary>The colour family of a table row's right half: 1 grey, 2 blue, 3 green, 4 yellow, 5 red, 6 purple, 7 deep blue, 8 brown, 9 orange, 0 anything else.</summary>
        static int RowClass(byte r, byte g, byte b)
        {
            if (Math.Abs(r - g) < 16 && Math.Abs(g - b) < 16 && r > 110 && r < 230) return 1;
            if (b > 150 && r < 100 && b > r + 70 && g > 90) return 2;
            if (g > 110 && r < 110 && b < 110 && g > r + 45) return 3;
            if (r > 140 && g > 140 && b < 90) return 4;
            if (r > 160 && g >= 55 && g <= 150 && b < 60 && r > g + 40) return 9;   // orange (Divine)
            if (r > 140 && g < 70 && b < 70) return 5;
            if (r > 100 && b > 150 && g < 60) return 6;                              // purple (Interstellar)
            if (b > 150 && g < 90 && r < 80) return 7;                               // deep blue (Quantum, Infinite)
            if (r >= 60 && r <= 130 && g < 60 && b < 60 && r > g + 30) return 8;     // brown (Underworld)
            return 0;
        }

        /// <summary>The longest run of pixels passing the test on row <paramref name="y"/> between x0 and x1.</summary>
        static int LongestRun(Frame f, int y, int x0, int x1, PxTest test, out int start)
        {
            int best = 0, bestStart = x0, run = 0, runStart = x0;
            for (int x = Math.Max(0, x0); x < Math.Min(f.Width, x1); x++)
            {
                var p = f.Px(x, y);
                if (test(p.r, p.g, p.b)) { if (run == 0) runStart = x; run++; if (run > best) { best = run; bestStart = runStart; } }
                else run = 0;
            }
            start = bestStart;
            return best;
        }

        /// <summary>
        /// The bar above the bottom button: two long black outline bands (top and bottom edge), or one thick band for a bar that is dark
        /// inside. It is searched in the strip between the table and the button.
        /// </summary>
        void FindBar(Frame f)
        {
            int w = Width;
            int x0 = CenterX - (int)(0.5 * w), x1 = CenterX + (int)(0.5 * w);
            int yTop = TableBottom + (int)(0.06 * w), yBottom = CloseY - (int)(0.12 * w);
            var bands = new List<int[]>();
            int bandStart = -1, last = -1;
            for (int y = yTop; y < yBottom; y++)
            {
                int s;
                bool longRun = LongestRun(f, y, x0, x1, Black, out s) >= 0.70 * w;
                if (longRun) { if (bandStart < 0) bandStart = y; last = y; }
                else if (bandStart >= 0 && y - last > 1) { bands.Add(new[] { bandStart, last }); bandStart = -1; }
            }
            if (bandStart >= 0) bands.Add(new[] { bandStart, last });
            if (bands.Count == 0) return;
            // Prefer the pair of outline bands (each a few pixels thick); otherwise one thick band is a dark bar.
            int[] first = bands[0], lastBand = bands[bands.Count - 1];
            int barHeight = lastBand[1] - first[0] + 1;
            if (bands.Count >= 2 && barHeight >= 0.04 * w && barHeight <= 0.14 * w)
            {
                int s;
                LongestRun(f, first[0], x0, x1, Black, out s);
                int len = LongestRun(f, first[0], x0, x1, Black, out s);
                Bar = Rect.FromEdges(s, first[0], s + len, lastBand[1] + 1);
                BarOutlined = true;
            }
            else if (bands.Count == 1 && first[1] - first[0] >= 0.04 * w && first[1] - first[0] <= 0.14 * w)
            {
                int s;
                int len = LongestRun(f, (first[0] + first[1]) / 2, x0, x1, Black, out s);
                Bar = Rect.FromEdges(s, first[0], s + len, first[1] + 1);
            }
        }

        /// <summary>The bottom button: one big blue (or grey) rounded block centred under the bar.</summary>
        void FindAction(Frame f)
        {
            int w = Width;
            Rect area = Rect.FromEdges(Left + (int)(0.12 * w), TableBottom + (int)(0.22 * w), Right - (int)(0.12 * w), CloseY - (int)(0.03 * w));
            Rect blue, grey;
            double blueDensity, greyDensity;
            bool hasBlue = BestBlob(f, area, Px.BrightBlue, out blue, out blueDensity);
            bool hasGrey = BestBlob(f, area, Grey, out grey, out greyDensity);
            if (hasBlue && (!hasGrey || blue.Area >= grey.Area)) { Action = blue; ActionBlue = true; }
            else if (hasGrey) { Action = grey; ActionBlue = false; }
        }

        /// <summary>The largest connected blob of the colour whose box has the size and the position of the bottom button.</summary>
        bool BestBlob(Frame f, Rect area, PxTest test, out Rect box, out double density)
        {
            box = new Rect(0, 0, 0, 0); density = 0;
            const int step = 3;
            int gw = area.Width / step, gh = area.Height / step;
            if (gw <= 0 || gh <= 0) return false;
            var on = new bool[gw * gh];
            for (int j = 0; j < gh; j++)
                for (int i = 0; i < gw; i++)
                {
                    var p = f.Px(area.X + i * step, area.Y + j * step);
                    on[j * gw + i] = test(p.r, p.g, p.b);
                }
            var seen = new bool[on.Length];
            var stack = new Stack<int>();
            int w = Width;
            bool found = false; int bestArea = 0;
            for (int start = 0; start < on.Length; start++)
            {
                if (!on[start] || seen[start]) continue;
                int count = 0, minI = gw, maxI = 0, minJ = gh, maxJ = 0;
                stack.Push(start); seen[start] = true;
                while (stack.Count > 0)
                {
                    int cur = stack.Pop(); int ci = cur % gw, cj = cur / gw; count++;
                    if (ci < minI) minI = ci; if (ci > maxI) maxI = ci; if (cj < minJ) minJ = cj; if (cj > maxJ) maxJ = cj;
                    if (ci > 0 && on[cur - 1] && !seen[cur - 1]) { seen[cur - 1] = true; stack.Push(cur - 1); }
                    if (ci < gw - 1 && on[cur + 1] && !seen[cur + 1]) { seen[cur + 1] = true; stack.Push(cur + 1); }
                    if (cj > 0 && on[cur - gw] && !seen[cur - gw]) { seen[cur - gw] = true; stack.Push(cur - gw); }
                    if (cj < gh - 1 && on[cur + gw] && !seen[cur + gw]) { seen[cur + gw] = true; stack.Push(cur + gw); }
                }
                int bw = (maxI - minI + 1) * step, bh = (maxJ - minJ + 1) * step;
                if (bw < 0.30 * w || bw > 0.52 * w || bh < 0.11 * w || bh > 0.26 * w) continue;
                double d = count * (double)step * step / (bw * bh);
                if (d < 0.40) continue;
                var r = new Rect(area.X + minI * step, area.Y + minJ * step, bw, bh);
                if (Math.Abs(r.CenterX - CenterX) > 0.12 * w) continue;
                if (r.Area > bestArea) { bestArea = r.Area; box = r; density = d; found = true; }
            }
            return found;
        }

        /// <summary>The gold crown icon inside a button's lower half, or an empty rect.</summary>
        public static Rect FindCrown(Frame f, Rect button)
        {
            Rect area = Rect.FromEdges(button.X, button.Y + button.Height * 4 / 10, button.Right, button.Bottom);
            area = area.Intersect(f.Bounds);
            const int step = 2;
            int gw = area.Width / step, gh = area.Height / step;
            if (gw <= 0 || gh <= 0) return new Rect(0, 0, 0, 0);
            var on = new bool[gw * gh];
            for (int j = 0; j < gh; j++)
                for (int i = 0; i < gw; i++)
                {
                    var p = f.Px(area.X + i * step, area.Y + j * step);
                    on[j * gw + i] = Gold(p.r, p.g, p.b);
                }
            var seen = new bool[on.Length];
            var stack = new Stack<int>();
            Rect best = new Rect(0, 0, 0, 0); int bestLeft = int.MaxValue;
            for (int start = 0; start < on.Length; start++)
            {
                if (!on[start] || seen[start]) continue;
                int count = 0, minI = gw, maxI = 0, minJ = gh, maxJ = 0;
                stack.Push(start); seen[start] = true;
                while (stack.Count > 0)
                {
                    int cur = stack.Pop(); int ci = cur % gw, cj = cur / gw; count++;
                    if (ci < minI) minI = ci; if (ci > maxI) maxI = ci; if (cj < minJ) minJ = cj; if (cj > maxJ) maxJ = cj;
                    if (ci > 0 && on[cur - 1] && !seen[cur - 1]) { seen[cur - 1] = true; stack.Push(cur - 1); }
                    if (ci < gw - 1 && on[cur + 1] && !seen[cur + 1]) { seen[cur + 1] = true; stack.Push(cur + 1); }
                    if (cj > 0 && on[cur - gw] && !seen[cur - gw]) { seen[cur - gw] = true; stack.Push(cur - gw); }
                    if (cj < gh - 1 && on[cur + gw] && !seen[cur + gw]) { seen[cur + gw] = true; stack.Push(cur + gw); }
                }
                int bw = (maxI - minI + 1) * step, bh = (maxJ - minJ + 1) * step;
                // a coin: gold, at least 14 px, roughly round, not the whole button
                if (count < 25 || bw < 14 || bh < 14 || Math.Abs(bw - bh) > Math.Max(5, bw * 0.4) || bw > button.Width * 0.4) continue;
                if (minI * step < bestLeft) { bestLeft = minI * step; best = new Rect(area.X + minI * step, area.Y + minJ * step, bw, bh); }
            }
            return best;
        }

        /// <summary>Pink gem pixels in the button grown by <paramref name="margin"/> px, and in the bottom section around it.</summary>
        public int GemPixels(Frame f, int margin)
        {
            if (Action.IsEmpty) return 0;
            Rect area = Action.Inflate(margin);
            return Px.Count(f, area, Px.PinkGem) - Px.Count(f, area.Intersect(DotCorner), Px.PinkGem);
        }

        /// <summary>
        /// The corner where the game draws its red notification dot (top right of the button, half over the button's edge). Its antialiased
        /// rim against the blue face has a few pink-looking pixels that are not a gem mark; a gem icon is a big blob elsewhere on the button.
        /// SafeInput's own gem check around the tap area does not reach this corner.
        /// </summary>
        Rect DotCorner
        {
            get { return Action.IsEmpty ? new Rect(0, 0, 0, 0) : Rect.FromEdges(Action.Right - Action.Width / 6, Action.Y - 40, Action.Right + 40, Action.Y + Action.Height * 35 / 100); }
        }

        /// <summary>Pink gem pixels anywhere in the bottom section (below the table, above the close button): a Skip button's gem, a gem price.</summary>
        public int GemPixelsInSection(Frame f)
        {
            Rect section = Rect.FromEdges(Left + 6, TableBottom + 4, Right - 6, CloseY - 40);
            return Px.Count(f, section, Px.PinkGem) - Px.Count(f, section.Intersect(DotCorner), Px.PinkGem);
        }

        /// <summary>
        /// The red close button of the panel on a frame laid out differently from BlueStacks (the FM frames are 1080x1920 too, but the panel
        /// is wider and the button off centre). Only the reader uses this; the classifier needs the exact circle in the central column.
        /// </summary>
        public static int FindWideClose(Frame f)
        {
            byte[] p = f.Bgra; int w = f.Width;
            int runStart = -1;
            for (int y = 1500; y <= 1880; y++)
            {
                int count = 0, minX = 9999, maxX = 0, row = y * w * 4;
                for (int x = 400; x < 720; x++)
                {
                    int i = row + x * 4;
                    if (Px.StrongRed(p[i + 2], p[i + 1], p[i])) { count++; if (x < minX) minX = x; if (x > maxX) maxX = x; }
                }
                bool redRow = count >= 30 && maxX - minX <= 175;
                if (redRow) { if (runStart < 0) runStart = y; }
                else if (runStart >= 0)
                {
                    int len = y - runStart;
                    if (len >= 80 && len <= 125) return (runStart + y - 1) / 2;
                    runStart = -1;
                }
            }
            return -1;
        }
    }

    public static partial class Readers
    {
        /// <summary>Pink gem pixels beyond which the forge button is treated as gem-priced (same limit as SafeInput's tap check).</summary>
        const int ForgeGemLimit = SafeInput.GemPixelLimit;

        /// <summary>
        /// Reads the forge level panel ("Probability Information"). The caller should know the frame is the panel (the classifier says
        /// ForgePanel or ForgeUpgrade); a frame that is not gets Confidence 0. The four bottom states are told apart by the words above
        /// the bar, the bar itself and the button, and every action state needs the pixel evidence as well as the words.
        /// </summary>
        public static ForgePanelInfo ForgePanel(Frame frame, IOcr ocr)
        {
            var info = new ForgePanelInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            var facts = new FrameFacts(f, ocr);
            int closeY = facts.CloseButtonY;
            if (closeY < 0) closeY = ForgeGeometry.FindWideClose(f);   // a frame with another layout (the FM frames): the geometry decides below
            info.CloseY = Math.Max(0, closeY);
            ForgeGeometry g = closeY < 0 ? null : ForgeGeometry.Find(f, closeY);
            if (g == null)
            {
                info.Note("this frame is not the Probability Information panel (no close button with the panel and its table)");
                info.Confidence = 0;
                return info;
            }
            int got = 0, wanted = 3;

            // ---- level pair
            int level, next;
            if (ReadForgeLevels(f, ocr, g, out level, out next)) { info.Level = level; info.NextLevel = next; got++; }
            else info.Note("the forge level pair was not read");

            // ---- crown balance
            ShownAmountReading balance = ReadShownAmount(f, ocr, new Rect(g.CenterX - (int)(0.21 * g.Width), g.TableTop - (int)(0.23 * g.Width), (int)(0.165 * g.Width), (int)(0.14 * g.Width)));
            if (balance.Read)
            {
                info.Crowns = balance.Value; info.CrownsLow = Math.Max(0, balance.Value - balance.Step); info.CrownsUnitRead = balance.UnitRead;
            }
            else info.Note("the crown balance was not read" + balance.WhyNot);

            // ---- the bottom button
            info.Action = g.Action; info.ActionBlue = g.HasAction && g.ActionBlue; info.ActionGrey = g.HasAction && !g.ActionBlue;
            info.Bar = g.Bar;
            info.Gem = g.GemPixelsInSection(f) > ForgeGemLimit;
            string label = "";
            if (g.HasAction)
            {
                info.ActionKind = ForgeLabel.Read(facts, g.Action, out label);
                info.ActionText = label;
            }
            else info.Note("no big button was found under the bar");

            // ---- the words above the button: header lines and bar text
            int w = g.Width;
            int actionTop = g.HasAction ? g.Action.Y : g.CloseY - (int)(0.45 * w);
            Rect header = Rect.FromEdges(g.Left + (int)(0.03 * w), Math.Max(g.TableBottom + 4, actionTop - (int)(0.29 * w)), g.Right - (int)(0.03 * w), actionTop - (int)(0.015 * w));
            string words = ReadSection(facts, header);
            bool progressWords = Fuzzy.Contains(words, "upgrade in progress");
            bool tierWords = Fuzzy.Contains(words, "upgrade your forge level") || Fuzzy.Contains(words, "higher civilizations") || Fuzzy.Contains(words, "equipment from higher");
            bool completeWord = g.HasBar && Fuzzy.Contains(facts.Text(g.Bar.Inflate(4), 2), "complete") || Fuzzy.Contains(words, "complete");

            // ---- tier blocks
            int filled = -1, total = -1;
            if (g.HasAction && g.HasBar && g.BarOutlined && tierWords && TierBlocks(f, g, out filled, out total)) { info.TierFilled = filled; info.TierTotal = total; }

            // ---- decide the state
            ForgePanelState state = ForgePanelState.Unknown;
            bool skip = info.ActionKind == ForgeLabelKind.Skip;
            if (progressWords && !tierWords)
            {
                if (info.ActionKind == ForgeLabelKind.Upgrade && info.ActionBlue && !info.Gem && completeWord) state = ForgePanelState.Complete;
                else if (skip || (info.ActionGrey && info.Gem)) state = ForgePanelState.InProgress;
            }
            else if (tierWords && !progressWords && !skip && !info.Gem)
            {
                if (info.ActionBlue && info.ActionKind == ForgeLabelKind.StartUpgrade && info.TierTotal.HasValue && info.TierFilled == info.TierTotal && info.TierTotal > 0) state = ForgePanelState.StartUpgrade;
                else if (info.ActionBlue && info.ActionKind == ForgeLabelKind.TierUp && info.TierTotal.HasValue && info.TierFilled < info.TierTotal) state = ForgePanelState.TierUp;
                else if (info.ActionGrey) state = ForgePanelState.Disabled;
            }
            info.State = state;
            if (state == ForgePanelState.Unknown) info.Note("the bottom of the panel was not recognised (header '" + Rd.Tidy(words) + "', button '" + Rd.Tidy(label) + "')");
            else got++;

            // ---- state specifics
            if (state == ForgePanelState.TierUp)
            {
                wanted++;
                Rect crown = ForgeGeometry.FindCrown(f, g.Action);
                info.CrownIcon = !crown.IsEmpty;
                if (!crown.IsEmpty)
                {
                    ShownAmountReading price = ReadShownAmount(f, ocr, ForgePriceBox(crown, g.Action));
                    string disagreement;
                    if (!price.Read || price.Value <= 0) info.Note("the crown price was not read ('" + price.Text + "'" + price.WhyNot + ")");
                    else if (!LabelAgrees(info.ActionText, price.Value, out disagreement)) info.Note("the crown price in the box (" + price.Value + ") is contradicted by the button's own words (" + disagreement + ")");
                    else { info.Price = price.Value; info.PriceStep = price.Step; info.PriceUnitRead = price.UnitRead; got++; }
                }
                else info.Note("no gold crown icon beside the price");
            }
            else if (state == ForgePanelState.Disabled && (info.ActionKind == ForgeLabelKind.TierUp || info.ActionKind == ForgeLabelKind.StartUpgrade))
            {
                // Not enough crowns: the price is printed in red beside the crown icon. Nothing is pressed on a grey button; the price tells the forge
                // upgrade how many crowns to forge for. (A grey Start Upgrade with a crown price has not been seen; it is read the same way if it appears.)
                Rect crown = ForgeGeometry.FindCrown(f, g.Action);
                info.CrownIcon = !crown.IsEmpty;
                if (!crown.IsEmpty)
                {
                    // Red digits with a black outline on grey: the white-text preparations lose them (live 2026-11-19, "157k" at level 23 read once
                    // by the plain 2x attempt and by nothing else, so no vote won). The colour-ink attempts keep only the saturated red strokes.
                    ShownAmountReading price = ReadShownAmount(f, ocr, ForgePriceBox(crown, g.Action), RedPriceAttempts);
                    if (price.Read && price.Value > 0) { info.Price = price.Value; info.PriceStep = price.Step; info.PriceUnitRead = price.UnitRead; }
                    else info.Note("the red crown price was not read ('" + price.Text + "'" + price.WhyNot + ")");
                }
            }
            else if (state == ForgePanelState.InProgress)
            {
                wanted++;
                TimeSpan t;
                if (ReadForgeTimer(f, ocr, g, out t)) { info.Timer = t; got++; }
                else info.Note("the upgrade timer was not read");
            }
            info.Confidence = Share(got, wanted);
            return info;
        }

        /// <summary>OCR of the whole section (header and bar) with two settings, joined.</summary>
        static string ReadSection(FrameFacts facts, Rect region)
        {
            return (facts.Text(region, 2) + " " + facts.Text(region, 2, OcrPreprocess.WhiteTextOnDark)).Trim();
        }

        static readonly Regex LevelPattern = new Regex(@"L\s*e\s*v\s*e\s*[l1I|]\s*(\d{1,3})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>"Level 19 &gt; Level 20" above the table: both numbers, the second one level up.</summary>
        static bool ReadForgeLevels(Frame f, IOcr ocr, ForgeGeometry g, out int level, out int next)
        {
            level = next = 0;
            int w = g.Width;
            Rect band = Rect.FromEdges(g.Left + (int)(0.30 * w), g.TableTop - (int)(0.08 * w), g.Right - 4, g.TableTop - 2);
            foreach (Attempt a in new[] { Attempt.Plain2, Attempt.Plain3, Attempt.Invert2 })
            {
                var numbers = new List<int>();
                foreach (OcrLine l in Rd.Lines(ocr, f, band, a))
                    foreach (Match m in LevelPattern.Matches(l.Text))
                    {
                        int n;
                        if (int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out n)) numbers.Add(n);
                    }
                if (numbers.Count >= 2 && numbers[1] == numbers[0] + 1 && numbers[0] >= 1) { level = numbers[0]; next = numbers[1]; return true; }
            }
            return false;
        }

        /// <summary>
        /// One printed amount ("396k", "1.52m", "144"). The number is an atomic group, so a letter that follows ("144kl", "30kk", "1.44mm")
        /// can never make the pattern settle for a shorter number ("14", "3", "1.4") without a unit: an amount followed by stray letters is
        /// unread. A number that starts in the middle of another ("1.44", ",144") is not an amount of its own.
        /// </summary>
        static readonly Regex ShownAmount = new Regex(@"(?<![\d.,])(?>(\d[\d,]*)(?:\.(\d+))?)\s?([kmbtq]?)(?![A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The box the crown price is printed in: right of the gold crown, inside the button.</summary>
        internal static Rect ForgePriceBox(Rect crown, Rect action) { return Rect.FromEdges(crown.Right + 2, crown.Y - 8, action.Right - 6, crown.Bottom + 8); }

        /// <summary>A printed amount read by voting across OCR attempts.</summary>
        internal sealed class ShownAmountReading
        {
            /// <summary>True when one value won the vote (see <see cref="VoteShownAmount"/>).</summary>
            public bool Read;
            public double Value, Step;
            /// <summary>Every agreeing reading printed a unit letter ("k", "m", ...).</summary>
            public bool UnitRead;
            /// <summary>The first reading's raw text (for the notes).</summary>
            public string Text = "";
            public int Votes, Readings;
            /// <summary>Why nothing won ("; only 1 agreeing reading of 3"), for the notes.</summary>
            public string WhyNot = "";
        }

        /// <summary>The first amount in a reading: its value, the size of its last printed digit and whether a unit letter was printed.</summary>
        internal static bool TryShownAmount(string text, out double value, out double step, out bool unit)
        {
            value = 0; step = 0; unit = false;
            if (string.IsNullOrEmpty(text)) return false;
            foreach (Match m in ShownAmount.Matches(text))
            {
                double v;
                if (!Parse.TryAmount(m.Value.Replace(" ", ""), out v) || v <= 0) continue;
                double scale = 1;
                switch (char.ToLowerInvariant(m.Groups[3].Length > 0 ? m.Groups[3].Value[0] : ' '))
                {
                    case 'k': scale = 1e3; break;
                    case 'm': scale = 1e6; break;
                    case 'b': scale = 1e9; break;
                    case 't': scale = 1e12; break;
                    case 'q': scale = 1e15; break;
                }
                int decimals = m.Groups[2].Success ? m.Groups[2].Value.Length : 0;
                value = v; step = scale / Math.Pow(10, decimals); unit = m.Groups[3].Length > 0;
                return true;   // the first amount of a reading is the one in this box
            }
            return false;
        }

        /// <summary>
        /// The vote over several readings of one amount. A value wins only with at least two agreeing readings AND strictly more votes than
        /// any other value: one lucky reading ("3k" alone), or a split between "3k" and "30k", is not a price. The step is the largest of
        /// the agreeing readings; the unit counts as read only when every agreeing reading printed one.
        /// </summary>
        internal static ShownAmountReading VoteShownAmount(IEnumerable<string> texts)
        {
            var result = new ShownAmountReading();
            var values = new List<double>(); var votes = new List<int>(); var steps = new List<double>(); var units = new List<bool>();
            foreach (string t in texts)
            {
                if (result.Text.Length == 0 && !string.IsNullOrEmpty(t)) result.Text = t;
                double v, s; bool u;
                if (!TryShownAmount(t, out v, out s, out u)) continue;
                result.Readings++;
                int idx = values.FindIndex(k => Math.Abs(k - v) < 1e-6);
                if (idx < 0) { values.Add(v); votes.Add(1); steps.Add(s); units.Add(u); }
                else { votes[idx]++; steps[idx] = Math.Max(steps[idx], s); units[idx] = units[idx] && u; }
            }
            if (values.Count == 0) { result.WhyNot = "; no amount in any reading"; return result; }
            int best = 0;
            for (int i = 1; i < values.Count; i++) if (votes[i] > votes[best]) best = i;
            result.Votes = votes[best];
            if (votes[best] < 2) { result.WhyNot = "; only " + votes[best] + " agreeing reading of " + result.Readings; return result; }
            for (int i = 0; i < values.Count; i++)
            {
                if (i != best && votes[i] >= votes[best]) { result.WhyNot = "; " + values[best] + " and " + values[i] + " tie"; return result; }
                // A rival value that two attempts agreed on is a systematic misreading by one side or the other (a dropped digit repeats):
                // 3 x "3k" against 2 x "30k" is not a price either. A single stray reading is noise and does not count.
                if (i != best && votes[i] >= 2) { result.WhyNot = "; " + values[best] + " (" + votes[best] + " readings) is contested by " + values[i] + " (" + votes[i] + " readings)"; return result; }
            }
            result.Read = true; result.Value = values[best]; result.Step = steps[best]; result.UnitRead = units[best];
            return result;
        }

        /// <summary>Reads a printed amount ("396k", "1.52m", "144k") five ways and votes (see <see cref="VoteShownAmount"/>).</summary>
        static ShownAmountReading ReadShownAmount(Frame f, IOcr ocr, Rect region, Attempt[] attempts = null)
        {
            var texts = new List<string>();
            foreach (Attempt a in attempts ?? new[] { Attempt.White2, Attempt.Plain2, Attempt.White3, Attempt.Plain3, Attempt.Invert2 })
                texts.Add(Rd.Text(ocr, f, region, a));
            List<ShownGlyph> glyphs = ShownGlyphs(f, region);
            ShownAmountReading first = VoteWithGlyphs(texts, glyphs);
            if (first.Read || attempts != null) return first;
            // 0.5.7: the five usual attempts did not settle it (live 2026-11-27 18:36, research\live-w27\w27-home-crowns-766: three empty readings, "76.6k" once and
            // "16.6k" once, so the forge upgrade skipped forging for crowns twice). More attempts are read and the vote runs again over all of them.
            foreach (Attempt a in ExtraShownAttempts) texts.Add(Rd.Text(ocr, f, region, a));
            ShownAmountReading second = VoteWithGlyphs(texts, glyphs);
            if (!second.Read) second.WhyNot += "; also after " + ExtraShownAttempts.Length + " more attempts";
            return second;
        }

        static readonly Attempt[] ExtraShownAttempts =
        {
            new Attempt(2, OcrPreprocess.None, InkKind.White), new Attempt(3, OcrPreprocess.None, InkKind.White), new Attempt(4, OcrPreprocess.None, InkKind.White),
            new Attempt(4, OcrPreprocess.WhiteTextOnDark), new Attempt(4, OcrPreprocess.None), Attempt.Invert3
        };

        static ShownAmountReading VoteWithGlyphs(List<string> texts, List<ShownGlyph> glyphs)
        {
            ShownAmountReading vote = VoteShownAmount(texts);
            // 0.5.6: a reading whose 1s and 7s the printed glyphs contradict is left out of the vote (live 2026-11-27, research\live-w27: "77.1k" in the top bar read
            // three times as 77.1k and twice as 11.1k, so the balance was not read; behind the forge panel 11.1k even won)
            if (glyphs == null) return vote;
            var kept = texts.Select(t => SevensAndOnesContradicted(t, glyphs) == null ? t : "").ToList();
            if (kept.SequenceEqual(texts)) return vote;
            ShownAmountReading fixedVote = VoteShownAmount(kept);
            int dropped = kept.Count(t => t.Length == 0) - texts.Count(t => string.IsNullOrEmpty(t));
            string firstWhy = texts.Select(t => SevensAndOnesContradicted(t, glyphs)).FirstOrDefault(w => w != null);
            fixedVote.WhyNot += "; " + dropped + " reading(s) left out: their 1s and 7s do not match the printed glyphs (" + firstWhy + "; readings: " + string.Join(" | ", texts.Select(t => "'" + t + "'")) + ")";
            if (fixedVote.Text.Length == 0) fixedVote.Text = vote.Text;
            return fixedVote;
        }

        /// <summary>One printed character of a light amount on a dark pill: its columns, its rows and its tallest single column of ink.</summary>
        internal sealed class ShownGlyph
        {
            public int Left, Right, Top, Bottom, TallestColumn;
            public int Width { get { return Right - Left + 1; } }
            public int Height { get { return Bottom - Top + 1; } }
            public override string ToString() { return "x " + Left + ".." + Right + ", h " + Height + ", column " + TallestColumn; }
        }

        /// <summary>
        /// The glyphs of a light (white or dimmed white) amount printed on a dark background, left to right, or null when the box holds no such ink. Ink is a neutral
        /// pixel at least 75 % as bright as the brightest neutral ink in the box; glyphs are runs of columns with ink, split where a column has none (the dark outline
        /// separates the characters). Columns with a single ink pixel are edge noise.
        /// </summary>
        internal static List<ShownGlyph> ShownGlyphs(Frame f, Rect region)
        {
            if (f == null) return null;
            int x0 = Math.Max(0, region.X), y0 = Math.Max(0, region.Y), x1 = Math.Min(f.Width - 1, region.Right - 1), y1 = Math.Min(f.Height - 1, region.Bottom - 1);
            if (x1 - x0 < 8 || y1 - y0 < 8) return null;
            Func<int, int, int> neutral = (x, y) =>
            {
                var p = f.Px(x, y);
                int hi = Math.Max(p.r, Math.Max(p.g, p.b)), lo = Math.Min(p.r, Math.Min(p.g, p.b));
                return hi - lo <= 40 ? (p.r * 30 + p.g * 59 + p.b * 11) / 100 : -1;
            };
            // 0.6.17: ink must lie on the dark pill, with dark background above and below it in its column. The forge panel's balance pill sits on the
            // white panel (live 2026-12-06, research\live-w49\forge: "726k" read twice as "126k"), and without this the white around the pill was the
            // brightest "ink", the whole box one glyph, and the 1-or-7 check could not run.
            int[] darkTop = new int[x1 - x0 + 1], darkBottom = new int[x1 - x0 + 1];
            for (int x = x0; x <= x1; x++)
            {
                darkTop[x - x0] = int.MaxValue; darkBottom[x - x0] = -1;
                for (int y = y0; y <= y1; y++)
                {
                    int l = neutral(x, y);
                    if (l >= 0 && l < 70) { darkTop[x - x0] = Math.Min(darkTop[x - x0], y); darkBottom[x - x0] = y; }
                }
            }
            Func<int, int, int> onPill = (x, y) => y > darkTop[x - x0] && y < darkBottom[x - x0] ? neutral(x, y) : -1;
            int brightest = 0;
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) brightest = Math.Max(brightest, onPill(x, y));
            if (brightest < 90) return null;
            int floor = brightest * 3 / 4;
            var glyphs = new List<ShownGlyph>();
            ShownGlyph cur = null;
            for (int x = x0; x <= x1; x++)
            {
                int count = 0, top = int.MaxValue, bottom = -1;
                for (int y = y0; y <= y1; y++)
                    if (onPill(x, y) >= floor) { count++; top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
                if (count >= 2)
                {
                    if (cur == null) { cur = new ShownGlyph { Left = x, Top = top, Bottom = bottom }; glyphs.Add(cur); }
                    cur.Right = x; cur.Top = Math.Min(cur.Top, top); cur.Bottom = Math.Max(cur.Bottom, bottom); cur.TallestColumn = Math.Max(cur.TallestColumn, count);
                }
                else cur = null;
            }
            return glyphs.Count == 0 ? null : glyphs;
        }

        /// <summary>
        /// Why the 1s and 7s of the reading's amount disagree with the printed glyphs, or null when they agree or cannot be compared (the amount's characters and the
        /// glyphs do not pair up one to one). A 1 is a full-height stem: its tallest column is nearly the digit height. A 7 is a top bar and a slanted stroke: no
        /// column reaches far down, and it is wide (live 2026-11-27: the 1 of "77.1k" 9 px wide with a 21 px column, each 7 14 px wide with 16 px at most, digits 22 px high).
        /// </summary>
        internal static string SevensAndOnesContradicted(string text, List<ShownGlyph> glyphs)
        {
            if (string.IsNullOrEmpty(text) || glyphs == null) return null;
            Match m = ShownAmount.Match(text);
            while (m.Success)
            {
                double v;
                if (Parse.TryAmount(m.Value.Replace(" ", ""), out v) && v > 0) break;
                m = m.NextMatch();
            }
            if (!m.Success) return null;
            string chars = m.Value.Replace(" ", "");
            if (chars.Length != glyphs.Count) return null;
            int digitHeight = 0;
            for (int i = 0; i < chars.Length; i++) if (char.IsDigit(chars[i])) digitHeight = Math.Max(digitHeight, glyphs[i].Height);
            if (digitHeight < 10) return null;
            for (int i = 0; i < chars.Length; i++)
            {
                ShownGlyph g = glyphs[i];
                bool stem = g.TallestColumn >= digitHeight * 0.88;
                bool slant = g.TallestColumn <= digitHeight * 0.82 && g.Width >= digitHeight * 0.5;
                if (chars[i] == '1' && slant) return "character " + (i + 1) + " of '" + chars + "' reads 1 but is printed like a 7 (" + g + ")";
                if (chars[i] == '7' && stem) return "character " + (i + 1) + " of '" + chars + "' reads 7 but is printed like a 1 (" + g + ")";
            }
            return null;
        }

        /// <summary>The grey button's red price: colour ink first (it agreed 4 of 4 live), then the plain and dark-ink readings as further voters.</summary>
        internal static readonly Attempt[] RedPriceAttempts = { Attempt.Orange2, Attempt.Orange3, new Attempt(4, OcrPreprocess.None, InkKind.Orange), Attempt.Plain2, Attempt.Dark2 };

        /// <summary>
        /// The button's own words usually carry the price too ("Tier Up 144k"). When they print amounts, every one of them (a bare one or
        /// two digits is the crown icon's smudge, not an amount) must equal the price read in the box, else the box was clipped or misread.
        /// A label without an amount agrees.
        /// </summary>
        internal static bool LabelAgrees(string label, double price, out string disagreement)
        {
            disagreement = "";
            if (string.IsNullOrEmpty(label)) return true;
            foreach (Match m in ShownAmount.Matches(label))
            {
                double v;
                if (!Parse.TryAmount(m.Value.Replace(" ", ""), out v) || v <= 0) continue;
                if (m.Groups[3].Length == 0 && m.Groups[1].Value.Replace(",", "").Length < 3) continue;
                if (Math.Abs(v - price) > 1e-6) { disagreement = "'" + m.Value.Trim() + "' in '" + Rd.Tidy(label) + "'"; return false; }
            }
            return true;
        }

        /// <summary>
        /// Counts the blocks of the tier bar and how many are filled (blue) from the left. Every block must be clearly blue or clearly white
        /// and the blocks must be about equally wide; anything else (a block mid-animation, an unexpected bar) is not read.
        /// </summary>
        static bool TierBlocks(Frame f, ForgeGeometry g, out int filled, out int total)
        {
            filled = total = 0;
            Rect bar = g.Bar;
            int midY = bar.CenterY;
            int margin = Math.Max(8, g.Action.Width / 16);
            var starts = new List<int>(); var ends = new List<int>();
            bool inRun = false;
            int xFrom = Math.Max(0, bar.X - margin), xTo = Math.Min(f.Width - 1, bar.Right + margin);
            for (int x = xFrom; x <= xTo; x++)
            {
                var p = f.Px(x, midY);
                bool black = p.r < 65 && p.g < 65 && p.b < 65;
                if (black && !inRun) { starts.Add(x); inRun = true; }
                else if (!black && inRun) { ends.Add(x - 1); inRun = false; }
            }
            if (inRun) ends.Add(xTo);
            if (starts.Count < 2 || starts.Count > 13 || starts.Count != ends.Count) return false;
            int count = starts.Count - 1;
            double expected = (starts[count] - ends[0]) / (double)count;
            bool emptySeen = false;
            int fill = 0;
            for (int n = 0; n < count; n++)
            {
                int width = starts[n + 1] - ends[n] - 1;
                if (width < 12 || Math.Abs(width - expected) > expected * 0.2) return false;
                int blue = 0, white = 0, all = 0;
                int y0 = bar.Y + bar.Height / 3, y1 = bar.Bottom - bar.Height / 3;
                for (int y = y0; y <= y1; y += 2)
                    for (int x = ends[n] + Math.Max(3, width / 8); x < starts[n + 1] - Math.Max(3, width / 8); x += 2)
                    {
                        var p = f.Px(x, y);
                        all++;
                        if (p.b > 180 && p.r < 65 && p.g < 145) blue++;
                        if (p.r > 220 && p.g > 220 && p.b > 220) white++;
                    }
                if (all == 0) return false;
                if (blue >= all * 0.95) { if (emptySeen) return false; fill++; }
                else if (white >= all * 0.95) emptySeen = true;
                else return false;
            }
            filled = fill; total = count;
            return true;
        }

        /// <summary>
        /// The time left in the bar of a running upgrade. White text on the blue or dark bar: read with the white-ink mask and with
        /// plain OCR, repairing the usual slips ("ld" for "1d"); the most frequent reading wins. Absurd values (over 60 days) are not a timer.
        /// </summary>
        static bool ReadForgeTimer(Frame f, IOcr ocr, ForgeGeometry g, out TimeSpan timer)
        {
            timer = TimeSpan.Zero;
            int w = g.Width;
            Rect bar = g.HasBar ? g.Bar : Rect.FromEdges(g.Left + (int)(0.12 * w), g.Action.Y - (int)(0.17 * w), g.Right - (int)(0.12 * w), g.Action.Y - (int)(0.04 * w));
            Rect inner = Rect.FromEdges(bar.X + 6, bar.Y + 4, bar.Right - 6, bar.Bottom - 4);
            var readings = new List<TimeSpan>();
            TimeSpan d; string t;
            if (WhiteNumbers.TryReadDuration(ocr, f, inner, out d, out t)) readings.Add(d);
            foreach (Attempt a in new[] { Attempt.Plain2, Attempt.White2, Attempt.Plain3, Attempt.White3, Attempt.Invert3 })
            {
                foreach (OcrLine l in Rd.Lines(ocr, f, inner, a))
                {
                    if (TryTimerText(l.Text, out d)) readings.Add(d);
                }
            }
            readings = readings.Where(r => r > TimeSpan.Zero && r < TimeSpan.FromDays(60)).ToList();
            if (readings.Count == 0) return false;
            var best = readings.GroupBy(r => r).OrderByDescending(grp => grp.Count()).ThenBy(grp => readings.IndexOf(grp.Key)).First();
            timer = best.Key;
            return true;
        }

        /// <summary>The slips Windows OCR makes inside timers: l/I/| for 1, O for 0, S or s for 5, B for 8.</summary>
        /// <summary>
        /// A timer strip's text as a duration, strictly: the repaired WHOLE text first ("sh 50m" is 5h 50m), then the same with junk before
        /// the first digit removed ("g3h 55m" is 3h 55m), and only then <see cref="TextUtil.TryFindDuration"/>'s looser rule, which also
        /// accepts a tail of the words. Without this order a slip inside the first number ("sh") was dropped and only "50m" was read:
        /// a 5h 50m upgrade looked like 50 minutes.
        /// </summary>
        internal static bool TryTimerText(string text, out TimeSpan duration)
        {
            duration = TimeSpan.Zero;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string repaired = RepairTimer(text.Trim());
            if (Parse.TryDuration(repaired, out duration) && duration > TimeSpan.Zero) return true;
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(repaired, @"\d");
            if (m.Success && m.Index > 0 && Parse.TryDuration(repaired.Substring(m.Index), out duration) && duration > TimeSpan.Zero) return true;
            if (TextUtil.TryFindDuration(repaired, out duration) && duration > TimeSpan.Zero) return true;
            if (TextUtil.TryFindDuration(text, out duration) && duration > TimeSpan.Zero) return true;
            duration = TimeSpan.Zero;
            return false;
        }

        internal static string RepairTimer(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var parts = text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                if (p.Length < 2 || "dhms".IndexOf(char.ToLowerInvariant(p[p.Length - 1])) < 0) continue;
                var sb = new System.Text.StringBuilder();
                for (int k = 0; k < p.Length - 1; k++)
                {
                    char c = p[k];
                    if (c == 'l' || c == 'I' || c == '|' || c == '!') c = '1';
                    else if (c == 'O' || c == 'o') c = '0';
                    else if (c == 'S' || c == 's') c = '5';   // live 2026-11-05: "5h 50m" under the Forge Level button read as "sh 50m"
                    else if (c == 'B') c = '8';
                    sb.Append(c);
                }
                sb.Append(p[p.Length - 1]);
                parts[i] = sb.ToString();
            }
            return string.Join(" ", parts);
        }
    }
}
