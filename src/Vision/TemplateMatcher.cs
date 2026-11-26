using System;

namespace AnvilAide.Vision
{
    /// <summary>The best position of a template inside a search area.</summary>
    public struct TemplateMatch
    {
        public int X, Y;
        /// <summary>Normalised cross-correlation, -1..1 (1 = identical up to brightness and contrast).</summary>
        public double Score;
        public bool Valid;
    }

    /// <summary>
    /// Zero-mean normalised cross-correlation (NCC) on grey images. NCC ignores uniform brightness and contrast
    /// changes, which is what the game's pulsing highlights and dimmed backdrops do to icons.
    /// </summary>
    public static class TemplateMatcher
    {
        /// <summary>
        /// Finds the best top-left position of <paramref name="template"/> whose whole footprint lies inside
        /// <paramref name="search"/> (image coordinates). <paramref name="step"/> &gt; 1 scans a coarse grid and then
        /// refines around the best cell, which is much faster for large windows. Returns Valid=false when the
        /// template does not fit or has no contrast.
        /// </summary>
        public static TemplateMatch Find(GreyImage image, GreyImage template, Rect search, int step = 1)
        {
            var none = new TemplateMatch { Valid = false, Score = -1 };
            Rect area = search.Intersect(new Rect(0, 0, image.Width, image.Height));
            int tw = template.Width, th = template.Height;
            if (area.IsEmpty || area.Width < tw || area.Height < th) return none;

            int n = tw * th;
            long sum = 0;
            for (int i = 0; i < n; i++) sum += template.Data[i];
            double mean = (double)sum / n;
            var centred = new double[n];
            double sumTT = 0;
            for (int i = 0; i < n; i++) { centred[i] = template.Data[i] - mean; sumTT += centred[i] * centred[i]; }
            if (sumTT < 1e-6) return none;

            // Integral images over the search area give each window's sum and sum of squares in O(1).
            int aw = area.Width, ah = area.Height, stride = aw + 1;
            var integral = new long[stride * (ah + 1)];
            var integralSq = new long[stride * (ah + 1)];
            for (int y = 0; y < ah; y++)
            {
                long row = 0, rowSq = 0;
                int src = (area.Y + y) * image.Width + area.X;
                for (int x = 0; x < aw; x++)
                {
                    int v = image.Data[src + x];
                    row += v; rowSq += v * v;
                    integral[(y + 1) * stride + x + 1] = integral[y * stride + x + 1] + row;
                    integralSq[(y + 1) * stride + x + 1] = integralSq[y * stride + x + 1] + rowSq;
                }
            }

            int maxX = aw - tw, maxY = ah - th;
            if (step < 1) step = 1;
            double best = double.MinValue;
            int bestX = 0, bestY = 0;

            Action<int, int> evaluate = (x, y) =>
            {
                double score = Score(image, template, centred, sumTT, integral, integralSq, stride, area, x, y);
                if (score > best) { best = score; bestX = x; bestY = y; }
            };

            for (int y = 0; y <= maxY; y += step)
                for (int x = 0; x <= maxX; x += step)
                    evaluate(x, y);

            if (step > 1)
            {
                int cx = bestX, cy = bestY;
                for (int y = Math.Max(0, cy - step + 1); y <= Math.Min(maxY, cy + step - 1); y++)
                    for (int x = Math.Max(0, cx - step + 1); x <= Math.Min(maxX, cx + step - 1); x++)
                        evaluate(x, y);
            }

            return new TemplateMatch { X = area.X + bestX, Y = area.Y + bestY, Score = best, Valid = true };
        }

        static double Score(GreyImage image, GreyImage template, double[] centred, double sumTT,
            long[] integral, long[] integralSq, int stride, Rect area, int x, int y)
        {
            int tw = template.Width, th = template.Height, n = tw * th;
            long s = integral[(y + th) * stride + x + tw] - integral[y * stride + x + tw] - integral[(y + th) * stride + x] + integral[y * stride + x];
            long sq = integralSq[(y + th) * stride + x + tw] - integralSq[y * stride + x + tw] - integralSq[(y + th) * stride + x] + integralSq[y * stride + x];
            double variance = sq - (double)s * s / n;
            if (variance < 1e-6) return 0;
            double cross = 0;
            int k = 0;
            for (int ty = 0; ty < th; ty++)
            {
                int row = (area.Y + y + ty) * image.Width + area.X + x;
                for (int tx = 0; tx < tw; tx++, k++) cross += image.Data[row + tx] * centred[k];
            }
            return cross / Math.Sqrt(sumTT * variance);
        }
    }
}
