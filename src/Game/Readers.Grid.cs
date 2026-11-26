using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>One way two frames of a tile grid line up: the shift and its mean grey difference.</summary>
    public struct GridShiftCandidate
    {
        public int Shift;
        public double Error;
        public override string ToString() { return Shift + " (" + Error.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + ")"; }
    }

    /// <summary>How far a tile grid moved: the shifts that line the frames up, best first (<see cref="Readers.GridShifts"/>).</summary>
    public sealed class GridShift
    {
        public List<GridShiftCandidate> Candidates = new List<GridShiftCandidate>();
        /// <summary>True when the best shift lines up plainly better than every other row alias: the frames alone decide the move.</summary>
        public bool Clear;
        public int Best { get { return Candidates.Count == 0 ? 0 : Candidates[0].Shift; } }
        public override string ToString() { return string.Join(", ", Candidates) + (Clear ? "" : ", unsure"); }
    }

    public static partial class Readers
    {
        /// <summary>
        /// How far a grid of tiles <paramref name="pitch"/> px apart moved inside <paramref name="viewport"/> between two frames (positive: the content
        /// moved up, a forward scroll), as every shift one or more whole rows apart that lines the frames up. A grid repeats every row, and rows of
        /// look-alike tiles line up almost as well one row off as at the true shift (live 2026-11-25: the mount scan read 35..75 of 121 mounts that way,
        /// and the pet scan read 10..168). So the answer is the best shift and its row aliases that still line up; <see cref="GridShift.Clear"/> says when
        /// the best one plainly wins. A shift near 0 (the end of the list) stays a candidate: look-alike rows moved by exactly one row look unmoved.
        /// Null when nothing lines up (something covers the grid, or it moved more than <paramref name="maxShift"/>).
        /// </summary>
        public static GridShift GridShifts(Frame before, Frame after, Rect viewport, int pitch, int maxShift, double alignError)
        {
            Frame a, b;
            if (before == null || after == null || !before.TryNormalise(out a) || !after.TryNormalise(out b)) return null;
            double[] errors = Registration.Profile(a, b, viewport, 0, maxShift);
            int best = 0;
            for (int i = 1; i < errors.Length; i++) if (errors[i] < errors[best]) best = i;
            if (errors[best] > alignError) return null;
            var all = new List<GridShiftCandidate>();
            for (int k = -4; k <= 4; k++)
            {
                int c0 = best + k * pitch, pick = -1;
                for (int s = Math.Max(0, c0 - 6); s <= Math.Min(maxShift, c0 + 6); s++) if (pick < 0 || errors[s] < errors[pick]) pick = s;
                if (pick >= 0) all.Add(new GridShiftCandidate { Shift = pick, Error = errors[pick] });
            }
            all = all.OrderBy(c => c.Error).ToList();
            GridShiftCandidate top = all[0];
            double margin = Math.Max(2.0, 0.35 * top.Error);
            var plausible = all.Where(c => c.Equals(top) || (c.Error <= top.Error + 10 && c.Error <= alignError)).ToList();
            return new GridShift
            {
                Candidates = plausible,
                Clear = all.Skip(1).All(c => c.Error >= top.Error + margin)
            };
        }

        /// <summary>True when two frames show the grid in the same place inside <paramref name="viewport"/> (no scroll happened).</summary>
        static bool GridStill(Frame before, Frame after, Rect viewport)
        {
            Frame a, b;
            if (before == null || after == null || !before.TryNormalise(out a) || !after.TryNormalise(out b)) return false;
            return Registration.ErrorAt(a, b, viewport, 0) < 4;
        }
    }
}
