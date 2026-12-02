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
    /// The pet grid of the Pets page and a pet's info popup (live 2026-11-19, research\live-w19). The grid is five columns of 106 px tiles on a white page,
    /// 165 px apart, scrolling between y 165 and 897 above the equipped strip. Eggs sit in the same grid, drawn smaller; they are skipped.
    /// </summary>
    public static partial class Readers
    {
        /// <summary>The page's white (the grid background); a tile's art, frame and label are not.</summary>
        static bool PageWhite(byte r, byte g, byte b) { return r > 235 && g > 235 && b > 235; }

        /// <summary>
        /// The pet tiles fully inside the grid's viewport on this frame, top to bottom and left to right. A tile is a run of non-white pixels 98..112 px
        /// tall down the column's probe line (gaps of up to 8 px, where the label's white letters cross it, are bridged) whose top band, middle or bottom band row is
        /// non-white across at least 95 px of the column: an egg's run is shorter and narrower. Tiles cut by the viewport's edges are left for the next scroll.
        /// </summary>
        public static List<Rect> PetTiles(Frame frame)
        {
            var tiles = new List<Rect>();
            Frame f;
            if (frame == null || !frame.TryNormalise(out f)) return tiles;
            for (int col = 0; col < Layout.PetColumnX.Length; col++)
            {
                int x0 = Layout.PetColumnX[col], probe = x0 + 9;
                foreach (int[] run in Runs(f, probe, Layout.PetGridTop, Layout.PetGridBottom, true))
                {
                    int top = run[0], bottom = run[1], len = bottom - top + 1;
                    if (len < 98 || len > 112) continue;
                    if (top <= Layout.PetGridTop || bottom >= Layout.PetGridBottom) continue;
                    // live p09 (2026-11-19): a pet's art can be white in the middle row, so the tile's rarity band near its top and bottom count too
                    int across = 0;
                    foreach (int y in new[] { top + 5, top + len / 2, bottom - 5 })
                        foreach (int[] h in Runs(f, y, x0 - 6, x0 + Layout.PetTileSize + 6, false)) across = Math.Max(across, h[1] - h[0] + 1);
                    if (across < 95) continue;
                    tiles.Add(new Rect(x0, top, Layout.PetTileSize, len));
                }
            }
            return tiles.OrderBy(t => t.Y / 40).ThenBy(t => t.X).ToList();
        }

        /// <summary>
        /// The unhatched eggs fully inside the grid's viewport, top to bottom and left to right (0.6.1, live 2026-11-28 research\live-w28\eggs). An egg is
        /// drawn without a tile: down the column's centre line it is one 128..140 px run (the egg and its "Egg" label, gaps up to 16 px bridged: the
        /// egg's white highlight crosses the line), at most 100 px wide at any row, and the corner where a tile's frame would be is white. Measured on
        /// Legendary, Epic, Rare and Common eggs: 133..134 px tall, 83..95 px wide, no ink in the corner; tiles are 112 px tall with 79..100 ink pixels
        /// in that corner. The Pets list sorts the rarest first (pets, then that rarity's eggs), so the first egg is the rarest and the last the lowest.
        /// </summary>
        public static List<Rect> EggCells(Frame frame)
        {
            var cells = new List<Rect>();
            Frame f;
            if (frame == null || !frame.TryNormalise(out f)) return cells;
            for (int col = 0; col < Layout.PetColumnX.Length; col++)
            {
                int x0 = Layout.PetColumnX[col], centre = x0 + Layout.PetTileSize / 2;
                foreach (int[] run in Runs(f, centre, Layout.PetGridTop, Layout.PetGridBottom, true, 235, 15))
                {
                    int top = run[0], bottom = run[1], len = bottom - top + 1;
                    if (len < 128 || len > 140) continue;
                    if (top <= Layout.PetGridTop || bottom >= Layout.PetGridBottom) continue;
                    int widest = 0;
                    for (int y = top + 10; y < bottom - 5; y += 10)
                        foreach (int[] h in Runs(f, y, x0 - 6, x0 + Layout.PetTileSize + 6, false)) widest = Math.Max(widest, h[1] - h[0] + 1);
                    if (widest > 100) continue;
                    if (Px.Fraction(f, new Rect(x0 + 2, top + 2, 10, 10), PageWhite) < 0.9) continue;
                    cells.Add(new Rect(x0, top, Layout.PetTileSize, len));
                }
            }
            return cells.OrderBy(t => t.Y / 40).ThenBy(t => t.X).ToList();
        }

        /// <summary>
        /// The rarity of the egg in a cell of <see cref="EggCells"/>, from the colour of its shell (0.6.3, measured on every egg of research\live-w28\eggs):
        /// of the strongly coloured pixels in the cell's top 95 px, Epic eggs are all green (hue 100..160), Rare eggs 95% blue (170..220) with brown spots,
        /// Legendary eggs orange and red with about 22% yellow (hue 45..80), and the Common egg brown (hue 0..40) with no yellow. Null for any other egg
        /// (the rarities above Legendary were not seen yet): the stock count then takes the rarity of the next known egg in the list.
        /// </summary>
        public static string EggRarity(Frame frame, Rect cell)
        {
            Frame f;
            if (frame == null || !frame.TryNormalise(out f)) return null;
            int n = 0, green = 0, blue = 0, yellow = 0, warm = 0;
            byte[] p = f.Bgra;
            for (int y = Math.Max(0, cell.Y); y < Math.Min(f.Height, cell.Y + 95); y++)
                for (int x = Math.Max(0, cell.X); x < Math.Min(f.Width, cell.X + cell.Width); x++)
                {
                    int i = (y * f.Width + x) * 4;
                    int b = p[i], g = p[i + 1], r = p[i + 2];
                    int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                    if (max < 90 || max == 0 || (max - min) < 0.45 * max) continue;   // value below 0.35 or saturation below 0.45
                    double d = max - min, h;
                    if (max == r) h = 60 * (((g - b) / d) % 6);
                    else if (max == g) h = 60 * ((b - r) / d + 2);
                    else h = 60 * ((r - g) / d + 4);
                    if (h < 0) h += 360;
                    n++;
                    if (h >= 90 && h < 170) green++;
                    else if (h >= 170 && h < 250) blue++;
                    else if (h >= 45 && h < 90) yellow++;
                    else if (h < 45 || h >= 330) warm++;
                }
            if (n < 600) return null;
            if (green >= 0.7 * n) return "Epic";
            if (blue >= 0.7 * n) return "Rare";
            if (warm + yellow >= 0.8 * n)
            {
                if (yellow >= 0.12 * n) return "Legendary";
                if (yellow <= 0.05 * n) return "Common";
            }
            return null;
        }

        /// <summary>
        /// Non-white runs along a column (vertical) or a row (horizontal), with gaps of up to 8 px bridged. White is above <paramref name="white"/> in all
        /// three channels: the pets page's white (235); the Mounts panel passes 245, because a Common mount tile is filled with a pale grey of 236.
        /// </summary>
        static List<int[]> Runs(Frame f, int fixedCoord, int from, int to, bool vertical, int white = 235, int maxGap = 8)
        {
            var runs = new List<int[]>();
            int start = -1, lastInk = -100;
            byte[] p = f.Bgra;
            for (int v = from; v <= to; v++)
            {
                int x = vertical ? fixedCoord : v, y = vertical ? v : fixedCoord;
                if (x < 0 || y < 0 || x >= f.Width || y >= f.Height) continue;
                int i = (y * f.Width + x) * 4;
                bool ink = !(p[i + 2] > white && p[i + 1] > white && p[i] > white);
                if (!ink) continue;
                if (start >= 0 && v - lastInk > maxGap + 1) { runs.Add(new[] { start, lastInk }); start = -1; }
                if (start < 0) start = v;
                lastInk = v;
            }
            if (start >= 0) runs.Add(new[] { start, lastInk });
            return runs;
        }

        /// <summary>
        /// True when something covers the grid: the dark "+468m" power toast that follows an Equip or Remove (y 355..435, all across) or anything
        /// else drawn over the white margin left of the tiles. A covered grid is neither tapped nor measured; wait for it to clear.
        /// </summary>
        public static bool PetGridCovered(Frame frame)
        {
            Frame f;
            if (frame == null || !frame.TryNormalise(out f)) return true;
            return Px.Fraction(f, Layout.PetGridMargin, PageWhite) < 0.97;
        }

        /// <summary>The largest forward move measured: past it fewer than one whole tile row would be on screen in both frames.</summary>
        public const int PetMaxShift = 626;
        /// <summary>A shift whose frames differ by more than this (mean grey difference) does not line the grid up at all.</summary>
        public const double PetAlignError = 12.0;

        /// <summary>
        /// How far the grid moved between two frames (positive: the content moved up, a forward scroll), as every shift whole rows (165 px) apart that
        /// lines the frames up (<see cref="GridShifts"/>). 0.5.3: the old single answer took one row too few or too many over rows of look-alike pets
        /// and stopped or skipped rows (live 2026-11-19..25: scans read 10, 24, 82, 84 and 168 pets of one list).
        /// </summary>
        public static GridShift PetGridShifts(Frame before, Frame after)
        {
            return GridShifts(before, after, Layout.PetGrid, Layout.PetPitch, PetMaxShift, PetAlignError);
        }

        /// <summary>True when two frames show the grid in the same place (no scroll happened: the top or the end of the list).</summary>
        public static bool PetGridStill(Frame before, Frame after) { return GridStill(before, after, Layout.PetGrid); }

        // Heroic, Infinite and Eternal are the Ascension 3+ rarities (the game's 2026-11 update; the egg timers in the tech tree name them too).
        static readonly Regex Bracket = new Regex(@"^[\[\(\{\|l1I]?\s*(common|uncommon|rare|epic|legendary|mythic|ultimate|heroic|infinite|eternal)\s*[\]\)\}\|lI1]?\s*(.*)$", RegexOptions.IgnoreCase);
        static readonly Regex FlatLine = new Regex(@"^\s*([0-9][0-9.,]*\s?[kmbtq]?)\s*(damage|health)\b", RegexOptions.IgnoreCase);
        static readonly Regex LevelLine = new Regex(@"\bLv\.?\s*([0-9]{1,3})\b", RegexOptions.IgnoreCase);

        /// <summary>
        /// The lock at the top right of a pet's or a mount's info popup (0.5.5): false when it shows the open padlock on its blue square (unlocked), true for
        /// the black closed padlock with no blue (locked), null when it shows neither clearly. Measured on every popup capture: unlocked 35..40% blue in
        /// <see cref="Layout.PetInfoLockIcon"/>, locked 0% blue and 66..73% black in <see cref="Layout.PetInfoPadlock"/>.
        /// </summary>
        public static bool? PopupLocked(Frame f)
        {
            if (f == null) return null;
            double blue = Px.Fraction(f, Layout.PetInfoLockIcon, Px.BrightBlue);
            if (blue >= 0.25) return false;
            if (blue < 0.03 && Px.Fraction(f, Layout.PetInfoPadlock, Px.NearBlack) >= 0.5) return true;
            return null;
        }

        /// <summary>
        /// A pet's info popup: "[Epic] Tiger", "1.3m Damage", "3.42m Health", then one line per substat ("+14.3% Melee Damage"); the icon tile's
        /// "Lv. N" or "Equipped"; and whether the action button is the blue Equip or the red Remove (the pet is equipped).
        /// </summary>
        public static PetInfoInfo PetInfo(Frame frame, IOcr ocr)
        {
            var info = new PetInfoInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            var facts = new FrameFacts(f, null);
            bool remove;
            if (!ScreenClassifier.PetInfoShown(facts, out remove))
            {
                info.Note("this frame is not a pet's info popup");
                info.Confidence = 0;
                return info;
            }
            info.RemoveButton = remove;
            info.EquipButton = !remove;
            info.Locked = PopupLocked(f);
            info.Pet = PopupCard(f, ocr, info, remove);
            if (info.Pet != null) info.Pet.Locked = info.Locked;
            return info;
        }

        /// <summary>
        /// The text of a pet's or a mount's info popup (the game draws both the same way): "[Rare] Crab", flat damage and health, the substat lines, and the
        /// icon tile's "Lv. N". Sets <paramref name="info"/>'s confidence and notes.
        /// </summary>
        static PetCard PopupCard(Frame f, IOcr ocr, ReadResult info, bool remove)
        {
            var pet = new PetCard { Equipped = remove };
            int got = 0;

            var lines = new List<string>();
            foreach (Attempt a in new[] { Attempt.Plain2, Attempt.Invert2 })
            {
                lines = Rd.Lines(ocr, f, Layout.PetInfoText, a).Select(l => l.Text).ToList();
                if (lines.Count >= 3) break;
            }
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                Match m = Bracket.Match(line);
                if (m.Success && pet.Rarity == null)
                {
                    pet.Rarity = Cap(m.Groups[1].Value);
                    string name = Rd.Tidy(m.Groups[2].Value.Trim(' ', ']', ')', '}', '|'));
                    pet.Name = name.Length > 0 ? name : null;
                    continue;
                }
                m = FlatLine.Match(line);
                if (m.Success)
                {
                    double v;
                    if (Parse.TryAmount(m.Groups[1].Value.Replace(" ", "").Replace(",", "."), out v))
                    {
                        if (m.Groups[2].Value.StartsWith("d", StringComparison.OrdinalIgnoreCase)) { if (pet.Damage <= 0) pet.Damage = v; }
                        else if (pet.Health <= 0) pet.Health = v;
                    }
                    continue;
                }
                string stat; double pct;
                if (Parse.TryStatLine(line, out stat, out pct) && !pet.Stats.ContainsKey(stat)) pet.Stats[stat] = pct;
            }
            // The rarity is drawn in its colour (orange for Legendary): a missed bracket line gets a coloured-ink read of the top of the text.
            if (pet.Rarity == null)
            {
                OcrLine top = Rd.FirstLine(ocr, f, new Rect(Layout.PetInfoText.X, Layout.PetInfoText.Y, Layout.PetInfoText.Width, 70), t => Bracket.IsMatch(t.Trim()),
                    Attempt.Orange2, Attempt.Orange3, Attempt.White2, Attempt.Plain3);
                if (top != null)
                {
                    Match m = Bracket.Match(top.Text.Trim());
                    pet.Rarity = Cap(m.Groups[1].Value);
                    string name = Rd.Tidy(m.Groups[2].Value.Trim(' ', ']', ')', '}', '|'));
                    pet.Name = name.Length > 0 ? name : null;
                }
            }
            if (pet.Rarity != null) got++; else info.Note("rarity not read ('" + string.Join(" | ", lines) + "')");
            if (pet.Damage > 0) got++; else info.Note("flat damage not read");
            if (pet.Health > 0) got++; else info.Note("flat health not read");
            if (pet.Stats.Count > 0) got++; else info.Note("no substat line read");

            string label = Rd.Text(ocr, f, Layout.PetInfoIconLabel, Attempt.Plain2) ?? "";
            Match lv = LevelLine.Match(label);
            int level;
            if (lv.Success && int.TryParse(lv.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out level)) pet.Level = level;

            info.Confidence = Share(got, 4);
            return pet;
        }

        static string Cap(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return char.ToUpperInvariant(s[0]) + s.Substring(1).ToLowerInvariant();
        }
    }
}
