using System;

namespace AnvilAide.Vision
{
    /// <summary>The outcome of aligning two frames of a scrolling list.</summary>
    public struct ShiftResult
    {
        /// <summary>
        /// How far the content moved UP between the frames, in pixels: after[y] matches before[y + Shift].
        /// Positive = the view scrolled forward (towards the bottom of the content), negative = back towards the top.
        /// </summary>
        public int Shift;

        /// <summary>Mean absolute grey difference (0..255) over the overlap at the best shift. Lower is better.</summary>
        public double Error;

        /// <summary>
        /// Error of the best competing shift (more than a few pixels away, still inside the search window) minus
        /// <see cref="Error"/>. Large = the answer is unambiguous; near 0 = the content repeats and the match could be one row off.
        /// </summary>
        public double Margin;

        /// <summary>True when both the error is low and the margin is high enough to trust the shift.</summary>
        public bool Confident;
    }

    /// <summary>
    /// Vertical frame registration: measures how far a scrolled list moved between two screenshots.
    /// This is the heart of accurate tech-tree scrolling. Node rows repeat every ~206 px, so an unconstrained
    /// search can lock onto the wrong row; the caller passes a predicted shift and a window smaller than half the
    /// row pitch, which removes the alias from the search space (DESIGN.md section 6).
    /// </summary>
    public static class Registration
    {
        /// <summary>A confident match must have at most this mean grey difference. Real matches measure 0.2 to 3; a match one node row off measures 18 or more.</summary>
        public const double MaxConfidentError = 8.0;

        /// <summary>A confident match must beat the best competing shift by at least this much.</summary>
        public const double MinConfidentMargin = 2.0;

        /// <summary>The viewport content must have at least this grey standard deviation, otherwise any shift "matches".</summary>
        public const double MinTexture = 4.0;

        const int ColumnStep = 3;   // sample every third column
        const int RowStep = 2;      // and every second row
        const double MinOverlap = 0.25; // candidates must overlap by at least a quarter of the viewport height

        /// <summary>
        /// Searches shifts in [predicted - window, predicted + window] for the one that best aligns
        /// <paramref name="after"/> to <paramref name="before"/> inside <paramref name="viewport"/>.
        /// </summary>
        public static ShiftResult VerticalShift(Frame before, Frame after, Rect viewport, int predicted, int window)
        {
            if (before.Width != after.Width || before.Height != after.Height) throw new ArgumentException("Frames must have the same size.");
            Rect view = viewport.Intersect(before.Bounds);
            if (view.IsEmpty) throw new ArgumentOutOfRangeException("viewport");
            if (window < 0) window = 0;

            int cols, height = view.Height;
            byte[] prev = SampleColumns(before, view, out cols);
            byte[] cur = SampleColumns(after, view, out cols);

            int maxShift = (int)(height * (1 - MinOverlap));
            int lo = Math.Max(-maxShift, predicted - window), hi = Math.Min(maxShift, predicted + window);
            var result = new ShiftResult { Shift = predicted, Error = double.MaxValue, Margin = 0, Confident = false };
            if (lo > hi) return result;

            var errors = new double[hi - lo + 1];
            for (int d = lo; d <= hi; d++) errors[d - lo] = MeanAbsDiff(prev, cur, cols, height, d);

            int best = 0;
            for (int i = 1; i < errors.Length; i++) if (errors[i] < errors[best]) best = i;
            int exclude = Math.Max(1, Math.Min(30, window / 3));
            double second = double.MaxValue;
            for (int i = 0; i < errors.Length; i++)
                if (Math.Abs(i - best) > exclude && errors[i] < second) second = errors[i];

            result.Shift = lo + best;
            result.Error = errors[best];
            result.Margin = second == double.MaxValue ? 0 : second - errors[best];
            result.Confident = result.Error <= MaxConfidentError && result.Margin >= MinConfidentMargin && Texture(cur, cols, height) >= MinTexture;
            return result;
        }

        /// <summary>
        /// The mean absolute grey difference at every shift in [<paramref name="lo"/>, <paramref name="hi"/>] (index 0 is <paramref name="lo"/>), for a caller
        /// that tells repeating rows apart itself. A shift whose overlap is empty is <see cref="double.MaxValue"/>.
        /// </summary>
        public static double[] Profile(Frame before, Frame after, Rect viewport, int lo, int hi)
        {
            if (before.Width != after.Width || before.Height != after.Height) throw new ArgumentException("Frames must have the same size.");
            Rect view = viewport.Intersect(before.Bounds);
            if (view.IsEmpty) throw new ArgumentOutOfRangeException("viewport");
            if (hi < lo) return new double[0];
            int cols;
            byte[] prev = SampleColumns(before, view, out cols);
            byte[] cur = SampleColumns(after, view, out cols);
            var errors = new double[hi - lo + 1];
            for (int d = lo; d <= hi; d++) errors[d - lo] = Math.Abs(d) >= view.Height ? double.MaxValue : MeanAbsDiff(prev, cur, cols, view.Height, d);
            return errors;
        }

        /// <summary>The mean absolute grey difference at one specific shift (for diagnostics and tests).</summary>
        public static double ErrorAt(Frame before, Frame after, Rect viewport, int shift)
        {
            Rect view = viewport.Intersect(before.Bounds);
            int cols;
            byte[] prev = SampleColumns(before, view, out cols);
            byte[] cur = SampleColumns(after, view, out cols);
            return MeanAbsDiff(prev, cur, cols, view.Height, shift);
        }

        /// <summary>Grey values of every ColumnStep-th column of the viewport, stored row by row.</summary>
        static byte[] SampleColumns(Frame frame, Rect view, out int cols)
        {
            cols = (view.Width + ColumnStep - 1) / ColumnStep;
            var data = new byte[cols * view.Height];
            byte[] p = frame.Bgra;
            for (int y = 0; y < view.Height; y++)
            {
                int src = ((view.Y + y) * frame.Width + view.X) * 4;
                int dst = y * cols;
                for (int c = 0; c < cols; c++, src += 4 * ColumnStep)
                    data[dst + c] = (byte)((p[src] * 29 + p[src + 1] * 150 + p[src + 2] * 77) >> 8);
            }
            return data;
        }

        /// <summary>after[y] is compared with before[y + shift] for every sampled row where both exist.</summary>
        static double MeanAbsDiff(byte[] prev, byte[] cur, int cols, int height, int shift)
        {
            long sum = 0;
            long count = 0;
            int y0 = Math.Max(0, -shift), y1 = Math.Min(height, height - shift);
            // Start rows on a multiple of RowStep so every candidate samples the same rows of `cur`.
            for (int y = (y0 + RowStep - 1) / RowStep * RowStep; y < y1; y += RowStep)
            {
                int a = y * cols, b = (y + shift) * cols;
                for (int c = 0; c < cols; c++)
                {
                    int diff = cur[a + c] - prev[b + c];
                    sum += diff < 0 ? -diff : diff;
                }
                count += cols;
            }
            return count == 0 ? double.MaxValue : (double)sum / count;
        }

        static double Texture(byte[] data, int cols, int height)
        {
            long sum = 0, sumSq = 0, n = 0;
            for (int y = 0; y < height; y += RowStep)
                for (int c = 0; c < cols; c++)
                {
                    int v = data[y * cols + c];
                    sum += v; sumSq += v * v; n++;
                }
            if (n == 0) return 0;
            double mean = (double)sum / n;
            return Math.Sqrt(Math.Max(0, (double)sumSq / n - mean * mean));
        }
    }
}
