using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>
    /// What a Summon row shows (0.6.8, the war clutch; live 2026-12-02, research\live-w49\clutch and clutch2): the balance it spends, the button's price,
    /// the amount on its toggle and the button's colour. The Mounts popup's Summon x1 (<see cref="MountSummonInfo"/>) and the Skills tab's Summon x5
    /// (<see cref="SkillSummonInfo"/>) look alike.
    /// </summary>
    public abstract class SummonRowInfo
    {
        /// <summary>The balance the button spends (mount keys, skill tickets); null when not read.</summary>
        public double? Balance;
        /// <summary>The price on the Summon button; null when not read.</summary>
        public double? Cost;
        /// <summary>The digits the toggle shows ("1", "15", "50"; "5", ...); null when not read.</summary>
        public string Toggle;
        /// <summary>The Summon button is blue (the balance covers its price). Grey with a red price when it does not.</summary>
        public bool Blue;
        /// <summary>The price is drawn in red (not affordable).</summary>
        public bool CostRed;
        /// <summary>A pink gem mark is on or near the Summon row or the balance.</summary>
        public bool Gem;

        /// <summary>The only toggle amount Anvil Aide presses at (it never changes the toggle).</summary>
        protected abstract string Required { get; }
        /// <summary>"mount-key", "skill-ticket": names the balance in the notes.</summary>
        protected abstract string Unit { get; }

        /// <summary>The toggle shows <see cref="Required"/>.</summary>
        public bool AtRequired { get { return Toggle == Required; } }

        /// <summary>Null when the Summon button may be pressed on this frame; else why not.</summary>
        public string Problem(double keep)
        {
            if (Gem) return "a pink gem mark is on or near the Summon row";
            if (Toggle == null) return "the summon amount toggle could not be read";
            if (!AtRequired) return "the summon toggle shows x" + Toggle + ", not x" + Required + " (Anvil Aide never changes it)";
            if (!Blue || CostRed) return "the Summon button is not blue (the " + Unit + "s do not cover its price)";
            if (!Balance.HasValue) return "the " + Unit + " balance could not be read";
            if (!Cost.HasValue || Cost.Value <= 0) return "the Summon x" + Required + " price could not be read";
            if (Balance.Value - Cost.Value < keep) return "a summon would leave " + Num(Balance.Value - Cost.Value) + " " + Unit + "s, below the " + Num(keep) + " to keep";
            return null;
        }

        /// <summary>How many presses the balance allows above <paramref name="keep"/>; -1 when the row could not be read.</summary>
        public int Presses(double keep)
        {
            if (Gem || !AtRequired || !Balance.HasValue) return -1;
            if ((!Blue || CostRed) && (!Cost.HasValue || Balance.Value < Cost.Value)) return 0;   // grey with a red price: the balance does not cover one summon
            if (!Cost.HasValue || Cost.Value <= 0) return -1;
            double spare = Balance.Value - Math.Max(0, keep);
            return spare < Cost.Value ? 0 : (int)Math.Floor(spare / Cost.Value);
        }

        internal static string Num(double v) { return ((long)Math.Round(v)).ToString(System.Globalization.CultureInfo.InvariantCulture); }

        public override string ToString()
        {
            return Unit + "s " + (Balance.HasValue ? Num(Balance.Value) : "?") + ", x" + (Toggle ?? "?") + " costs " + (Cost.HasValue ? Num(Cost.Value) : "?") + (Blue ? ", blue" : ", not blue") + (CostRed ? ", red price" : "") + (Gem ? ", GEM" : "");
        }
    }

    /// <summary>The Mounts popup's Summon x1 row and key balance (0.6.8; live 2026-12-02, research\live-w49\clutch).</summary>
    public sealed class MountSummonInfo : SummonRowInfo
    {
        /// <summary>The mount keys in the balance pill under the title (146 in 02-mounts-popup); null when not read.</summary>
        public double? Keys { get { return Balance; } set { Balance = value; } }
        /// <summary>The toggle reads x1 (the only amount the war clutch presses).</summary>
        public bool X1 { get { return AtRequired; } }
        protected override string Required { get { return "1"; } }
        protected override string Unit { get { return "key"; } }
    }

    /// <summary>The Skills tab's Summon x5 row and ticket balance (0.6.8; live 2026-12-02, research\live-w49\clutch2): 182 tickets for five skills.</summary>
    public sealed class SkillSummonInfo : SummonRowInfo
    {
        /// <summary>The skill tickets at the panel's top left ("12.8k"); null when not read.</summary>
        public double? Tickets { get { return Balance; } set { Balance = value; } }
        /// <summary>The toggle reads x5 (the only amount the war clutch presses).</summary>
        public bool X5 { get { return AtRequired; } }
        protected override string Required { get { return "5"; } }
        protected override string Unit { get { return "skill ticket"; } }
    }

    public static partial class Readers
    {
        /// <summary>The digits of the key balance pill (white on a dark pill; the key icon sits left of it).</summary>
        internal static readonly Rect MountKeysBox = new Rect(500, 476, 128, 44);
        /// <summary>The price under "Summon x1" (white on blue, red on grey), right of the key icon.</summary>
        internal static readonly Rect MountSummonCostBox = new Rect(528, 1342, 110, 48);
        /// <summary>The x1 / x15 / x50 toggle's white digits on its blue pill.</summary>
        internal static readonly Rect MountToggleBox = new Rect(244, 1374, 104, 48);
        /// <summary>The Summon button's top band, above its words.</summary>
        internal static readonly Rect MountSummonTop = new Rect(410, 1280, 270, 12);
        /// <summary>The Summon button with the toggle, the "i" and the summon level (where a gem mark would show).</summary>
        internal static readonly Rect MountSummonArea = new Rect(240, 1265, 660, 160);
        /// <summary>The button's title "Summon x1" (white on blue or grey).</summary>
        internal static readonly Rect MountSummonTitleBox = new Rect(410, 1292, 270, 52);

        /// <summary>The skill-ticket balance's digits at the panel's top left ("12.8k"; the pill is x 85..210, y 50..92, its plus is left of it).</summary>
        internal static readonly Rect SkillTicketsBox = new Rect(100, 48, 120, 46);
        /// <summary>The price right of the ticket icon under "Summon x5" (x 530..610, y 1488..1528).</summary>
        internal static readonly Rect SkillSummonCostBox = new Rect(520, 1482, 110, 52);
        /// <summary>The x5 toggle's pill (x 278..372, y 1510..1552).</summary>
        internal static readonly Rect SkillToggleBox = new Rect(272, 1506, 106, 50);
        /// <summary>The button's top band, above its words (blue y 1420..1543; the red dot is at its top right, x ~680).</summary>
        internal static readonly Rect SkillSummonTop = new Rect(410, 1423, 240, 10);
        /// <summary>The button's title "Summon x5" (y 1435..1480).</summary>
        internal static readonly Rect SkillSummonTitleBox = new Rect(400, 1428, 290, 58);
        /// <summary>The Summon row with the toggle, the "i" and the summon level (where a gem mark would show).</summary>
        internal static readonly Rect SkillSummonArea = new Rect(240, 1400, 660, 170);

        /// <summary>Reads the Mounts popup's key balance and Summon row. Never throws; what was not read stays null.</summary>
        public static MountSummonInfo MountSummon(Frame frame, IOcr ocr)
        {
            var info = new MountSummonInfo();
            ReadSummonRow(info, frame, ocr, MountKeysBox, MountSummonCostBox, MountToggleBox, MountSummonTop, MountSummonArea, MountSummonTitleBox);
            return info;
        }

        /// <summary>Reads the Skills tab's ticket balance and Summon row. Never throws; what was not read stays null.</summary>
        public static SkillSummonInfo SkillSummon(Frame frame, IOcr ocr)
        {
            var info = new SkillSummonInfo();
            ReadSummonRow(info, frame, ocr, SkillTicketsBox, SkillSummonCostBox, SkillToggleBox, SkillSummonTop, SkillSummonArea, SkillSummonTitleBox);
            return info;
        }

        static void ReadSummonRow(SummonRowInfo info, Frame frame, IOcr ocr, Rect balance, Rect cost, Rect toggle, Rect top, Rect area, Rect title)
        {
            Frame f;
            if (frame == null || !frame.TryNormalise(out f)) return;
            info.Blue = Px.Fraction(f, top, Px.BrightBlue) >= 0.8;
            info.CostRed = Px.Count(f, cost, Px.StrongRed) > 60;
            info.Gem = Px.Count(f, area, Px.PinkGem) > SafeInput.GemPixelLimit || Px.Count(f, balance.Inflate(30), Px.PinkGem) > SafeInput.GemPixelLimit;
            if (ocr == null) return;
            info.Balance = WhiteAmount(ocr, f, balance);
            info.Cost = info.CostRed ? Rd.VoteAmount(ocr, f, cost, Attempt.Orange3, Attempt.Orange2) : WhiteAmount(ocr, f, cost);
            // The amount is on the toggle and in the button's title ("Summon x1"): both must agree when both are read.
            string pill = SummonAmount(ocr, f, toggle), name = SummonAmount(ocr, f, title);
            if (pill != null && name != null) info.Toggle = pill == name ? pill : null;
            else info.Toggle = pill ?? name;
        }

        static readonly Regex SummonAmountText = new Regex(@"[xX×]\s*([0-9lIi|!sS]{1,2})\b");

        /// <summary>"1", "5", "15", "35" or "50" from a white "x1" / "x5" / "x15" / "x50" (OCR's "xl" is x1, "xS" is x5); null when none of them is read.</summary>
        static string SummonAmount(IOcr ocr, Frame f, Rect box)
        {
            foreach (Attempt a in new[] { Attempt.White3, Attempt.White2, Attempt.Invert3, Attempt.Plain3, Attempt.Invert2 })
            {
                Match m = SummonAmountText.Match(Rd.Text(ocr, f, box, a));
                if (!m.Success) continue;
                string v = Regex.Replace(Regex.Replace(m.Groups[1].Value, "[lIi|!]", "1"), "[sS]", "5");
                if (v == "1" || v == "5" || v == "15" || v == "35" || v == "50") return v;
            }
            return null;
        }

        // ================================================================ the pet merge picker (0.6.8; live 2026-12-02, research\live-w49\clutch2)

        /// <summary>A Common tile's plain background (224,224,224). A picked tile is darker, a Locked or Equipped one is faded towards white (a locked green
        /// (28,255,65) shows as (119,255,141)), an egg has no tile: none of them is this grey.</summary>
        static bool CommonTileGrey(byte r, byte g, byte b) { return Math.Abs(r - 224) <= 6 && Math.Abs(g - 224) <= 6 && Math.Abs(b - 224) <= 6; }

        /// <summary>
        /// The free Common pets on the merge picker's grid (<see cref="Layout.PetMergeGrid"/>): whole tiles only (a tile cut by the grid's edges is left out),
        /// in reading order. A tile counts when an 80 px square at its middle is at least 25% the Common grey along 40 px or more of its height. Never throws.
        /// </summary>
        public static List<Rect> MergeFodderTiles(Frame frame) { return MergeFodderTiles(frame, Layout.PetMergeColumnX, Layout.PetMergeGrid); }

        /// <summary>The free Common mounts on the mount merge picker's grid (0.6.9): the pet reading on the mount grid's columns (the Common grey is the same).</summary>
        public static List<Rect> MountMergeFodderTiles(Frame frame) { return MergeFodderTiles(frame, Layout.MountMergeColumnX, Layout.MountMergeGrid); }

        static List<Rect> MergeFodderTiles(Frame frame, int[] columns, Rect grid)
        {
            var tiles = new List<Rect>();
            Frame f;
            if (frame == null || !frame.TryNormalise(out f)) return tiles;
            foreach (int cx in columns)
            {
                int runStart = -1, last = -1;
                for (int cy = grid.Y + 40; cy <= grid.Bottom - 40 + 6; cy += 6)
                {
                    bool on = cy <= grid.Bottom - 40 && GreyShare(f, cx, cy) >= 0.25;
                    if (on) { if (runStart < 0) runStart = cy; last = cy; continue; }
                    if (runStart >= 0 && last - runStart >= 40)
                    {
                        // the label "Lv. 1" makes the tile's lower part less grey: its middle sits about 24 px below the run's
                        int mid = (runStart + last) / 2 + 24;
                        var t = new Rect(cx - 53, mid - 53, 106, 106);
                        if (t.Y >= grid.Y && t.Bottom <= grid.Bottom) tiles.Add(t);
                    }
                    runStart = -1;
                }
            }
            tiles.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
            return tiles;
        }

        static double GreyShare(Frame f, int cx, int cy)
        {
            int n = 0, g = 0;
            for (int y = cy - 40; y <= cy + 40; y += 4)
                for (int x = cx - 40; x <= cx + 40; x += 4) { var p = f.Px(x, y); n++; if (CommonTileGrey(p.r, p.g, p.b)) g++; }
            return (double)g / n;
        }

        /// <summary>The share of the merge grid's sampled pixels that differ between two frames (0..1): 0 once a drag no longer moves the list.</summary>
        public static double MergeGridChange(Frame a, Frame b)
        {
            Frame fa, fb;
            if (a == null || b == null || !a.TryNormalise(out fa) || !b.TryNormalise(out fb)) return 1;
            Rect grid = Layout.PetMergeGrid;
            int n = 0, d = 0;
            for (int y = grid.Y + 5; y < grid.Bottom; y += 6)
                for (int x = grid.X + 5; x < grid.Right; x += 6)
                {
                    var p = fa.Px(x, y); var q = fb.Px(x, y); n++;
                    if (Math.Abs(p.r - q.r) + Math.Abs(p.g - q.g) + Math.Abs(p.b - q.b) > 90) d++;
                }
            return n == 0 ? 1 : (double)d / n;
        }

        /// <summary>The header's Upgrade is blue (a pet is picked) rather than grey.</summary>
        public static bool MergeUpgradeBlue(Frame frame)
        {
            Frame f;
            return frame != null && frame.TryNormalise(out f) && Px.Fraction(f, Layout.PetMergeUpgradeTop, (r, g, b) => b > 220 && r < 40 && g > 60 && g < 130) >= 0.8;
        }

        /// <summary>The header's Upgrade is the grey of "nothing picked" (163,163,163).</summary>
        public static bool MergeUpgradeGrey(Frame frame)
        {
            Frame f;
            return frame != null && frame.TryNormalise(out f) && Px.Fraction(f, Layout.PetMergeUpgradeTop, (r, g, b) => Math.Abs(r - 163) <= 8 && Math.Abs(g - 163) <= 8 && Math.Abs(b - 163) <= 8) >= 0.8;
        }

        static readonly Regex OneSelected = new Regex(@"^\s*[1lI|]\s*Se[l1I]ected\b", RegexOptions.IgnoreCase);

        /// <summary>The header says exactly "1 Selected" (one pet is picked). Needs the OCR engine.</summary>
        public static bool MergeOneSelected(Frame frame, IOcr ocr)
        {
            Frame f;
            if (ocr == null || frame == null || !frame.TryNormalise(out f)) return false;
            foreach (Attempt a in new[] { Attempt.Plain3, Attempt.Plain2, Attempt.Invert3 })
                if (OneSelected.IsMatch(Rd.Text(ocr, f, Layout.PetMergeSelected, a) ?? "")) return true;
            return false;
        }

        /// <summary>
        /// The skill cards whose copies bar is full and green (0.6.9; live 2026-12-02 research\live-w49\clutch3 02: "4/4" and "3/3" green, the rest white or
        /// dark): the skills Upgrade All levels. A bar is counted when at least half of its middle is that green. Never throws.
        /// </summary>
        public static List<Rect> SkillsReady(Frame frame)
        {
            var bars = new List<Rect>();
            Frame f;
            if (frame == null || !frame.TryNormalise(out f)) return bars;
            for (int row = 0; row < Layout.SkillBarRows; row++)
                foreach (int cx in Layout.SkillCardColumnX)
                {
                    var bar = new Rect(cx - 55, Layout.SkillBarFirstY + row * Layout.SkillBarPitch - 8, 110, 16);
                    if (Px.Fraction(f, bar, SkillBarGreen) >= 0.5) bars.Add(bar);
                }
            return bars;
        }

        static bool SkillBarGreen(byte r, byte g, byte b) { return g > 200 && r < 90 && b < 90; }

        /// <summary>A white number on a dark or blue ground: "146", "47", "12.8k".</summary>
        static double? WhiteAmount(IOcr ocr, Frame f, Rect box)
        {
            double? v = Rd.VoteAmount(ocr, f, box, null, 2, Attempt.White3, Attempt.White2, Attempt.Invert3, Attempt.Plain3);
            if (v.HasValue) return v;
            int? n = WhiteNumbers.ReadInt(ocr, f, box);
            return n.HasValue && n.Value >= 0 ? (double?)n.Value : null;
        }
    }
}
