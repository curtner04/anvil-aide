using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>
    /// The Mounts popup's grid and a mount's info popup (live 2026-11-25, research\live-w25). The grid is five columns of 105 px tiles, 152 px apart both ways,
    /// on the popup's white panel, scrolling between y 533 and 1251 above the Summon row. Every tile is an owned mount: grey for Common, blue for Rare, with an
    /// "Equipped" or "Locked" label across the equipped and the locked ones. A mount's popup is drawn exactly as a pet's (<see cref="PetInfo"/>).
    /// </summary>
    public static partial class Readers
    {
        /// <summary>The Mounts panel is pure white (255); a Common tile's pale grey fill (236) must read as ink, or its outline breaks into short runs.</summary>
        const int MountPanelWhite = 245;

        /// <summary>
        /// The mount tiles fully inside the grid's viewport on this frame, top to bottom and left to right: a run of non-white pixels 96..112 px tall down the
        /// column's probe line (gaps of up to 8 px bridged) whose top band, middle or bottom band row is non-white across at least 95 px of the column.
        /// Tiles cut by the viewport's edges are left for the next scroll.
        /// </summary>
        public static List<Rect> MountTiles(Frame frame)
        {
            var tiles = new List<Rect>();
            Frame f;
            if (frame == null || !frame.TryNormalise(out f)) return tiles;
            for (int col = 0; col < Layout.MountColumnX.Length; col++)
            {
                int x0 = Layout.MountColumnX[col], probe = x0 + 9;
                foreach (int[] run in Runs(f, probe, Layout.MountGridTop, Layout.MountGridBottom, true, MountPanelWhite))
                {
                    int top = run[0], bottom = run[1], len = bottom - top + 1;
                    if (len < 96 || len > 112) continue;
                    if (top <= Layout.MountGridTop || bottom >= Layout.MountGridBottom) continue;
                    int across = 0;
                    foreach (int y in new[] { top + 5, top + len / 2, bottom - 5 })
                        foreach (int[] h in Runs(f, y, x0 - 6, x0 + Layout.MountTileSize + 6, false, MountPanelWhite)) across = Math.Max(across, h[1] - h[0] + 1);
                    if (across < 95) continue;
                    tiles.Add(new Rect(x0, top, Layout.MountTileSize, len));
                }
            }
            return tiles.OrderBy(t => t.Y / 40).ThenBy(t => t.X).ToList();
        }

        /// <summary>True when something covers the grid (anything drawn over the white margin left of the tiles): no tile is tapped or measured then.</summary>
        public static bool MountGridCovered(Frame frame)
        {
            Frame f;
            if (frame == null || !frame.TryNormalise(out f)) return true;
            return Px.Fraction(f, Layout.MountGridMargin, PageWhite) < 0.97;
        }

        /// <summary>The largest forward move measured: past it fewer than one whole tile row would be on screen in both frames.</summary>
        public const int MountMaxShift = 613;
        /// <summary>A shift whose frames differ by more than this (mean grey difference) does not line the grid up at all.</summary>
        public const double MountAlignError = 12.0;

        /// <summary>
        /// How far the grid moved between two frames (positive: the content moved up, a forward scroll), as every shift one or more whole rows
        /// (152 px) apart that lines the frames up. The grid repeats every row, and rows of look-alike Common tiles line up almost as well one row off
        /// as at the true shift (live 2026-11-25: the old single answer gave up there, and a scan read 35..75 of the mounts). So the answer is the best
        /// shift and its row aliases that still line up; <see cref="GridShift.Clear"/> says when the best one plainly wins. Null when nothing lines up
        /// (something covers the grid, or it moved more than <see cref="MountMaxShift"/>).
        /// </summary>
        public static GridShift MountGridShifts(Frame before, Frame after)
        {
            return GridShifts(before, after, Layout.MountGrid, Layout.MountPitch, MountMaxShift, MountAlignError);
        }

        /// <summary>True when two frames show the grid in the same place (no scroll happened: the top or the end of the list).</summary>
        public static bool MountGridStill(Frame before, Frame after) { return GridStill(before, after, Layout.MountGrid); }

        /// <summary>
        /// A mount's info popup: "[Rare] Crab", "570k Damage", "4.48m Health", two substat lines; the icon tile's "Lv. N"; and whether the action button is the
        /// blue Equip or the red Remove (the mount is equipped). The answer's <see cref="PetInfoInfo.Pet"/> holds the mount.
        /// </summary>
        public static PetInfoInfo MountInfo(Frame frame, IOcr ocr)
        {
            var info = new PetInfoInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            bool remove;
            if (!ScreenClassifier.MountInfoShown(new FrameFacts(f, null), out remove))
            {
                info.Note("this frame is not a mount's info popup");
                info.Confidence = 0;
                return info;
            }
            info.RemoveButton = remove;
            info.EquipButton = !remove;
            info.Locked = PopupLocked(f);
            info.Pet = PopupCard(f, ocr, info, remove);
            if (info.Pet != null) { info.Pet.Name = KnownMountName(info.Pet.Name); info.Pet.Locked = info.Locked; }
            return info;
        }

        /// <summary>The mount names seen live (2026-11-25). OCR reads the cyan Rare title's "Crab" as "Grab" now and then.</summary>
        static readonly string[] MountNames = { "Lily Pad", "Lily Leaf", "Brown Leaf", "Brown Horse", "Dino", "Crab", "Turtle" };

        /// <summary>
        /// A read name one letter away from exactly one known mount name (same length, so a substitution) becomes that name. Anything else,
        /// including a mount the list does not know yet, is kept as read.
        /// </summary>
        internal static string KnownMountName(string read)
        {
            if (string.IsNullOrEmpty(read)) return read;
            foreach (string n in MountNames) if (string.Equals(n, read, StringComparison.OrdinalIgnoreCase)) return n;
            string hit = null;
            foreach (string n in MountNames)
            {
                if (n.Length != read.Length) continue;
                int diff = 0;
                for (int i = 0; i < n.Length && diff < 2; i++) if (char.ToLowerInvariant(n[i]) != char.ToLowerInvariant(read[i])) diff++;
                if (diff != 1) continue;
                if (hit != null) return read;
                hit = n;
            }
            return hit ?? read;
        }
    }
}
