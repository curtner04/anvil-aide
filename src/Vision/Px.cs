using System;

namespace AnvilAide.Vision
{
    /// <summary>A colour test on one pixel.</summary>
    public delegate bool PxTest(byte r, byte g, byte b);

    /// <summary>
    /// Colour predicates for the game's UI. The thresholds come from the retired FM app's tests
    /// (research\r-lessons.md "Color predicates used"); they are deliberately simple and cheap.
    /// </summary>
    public static class Px
    {
        /// <summary>The blue of an active button (B>170, 70&lt;G&lt;180, R&lt;60).</summary>
        public static bool BrightBlue(byte r, byte g, byte b) { return b > 170 && g > 70 && g < 180 && r < 60; }

        /// <summary>The red of a close button or notification dot (R>180, G&lt;80, B&lt;80).</summary>
        public static bool StrongRed(byte r, byte g, byte b) { return r > 180 && g < 80 && b < 80; }

        /// <summary>Green label text such as "Ready!" (G>150, R&lt;90, B&lt;90).</summary>
        public static bool BrightGreen(byte r, byte g, byte b) { return g > 150 && r < 90 && b < 90; }

        /// <summary>The dim backdrop behind a modal (R&lt;35, G&lt;40, B&lt;55).</summary>
        public static bool NearBlack(byte r, byte g, byte b) { return r < 35 && g < 40 && b < 55; }

        /// <summary>White text or panel (all channels above 225).</summary>
        public static bool BrightWhite(byte r, byte g, byte b) { return r > 225 && g > 225 && b > 225; }

        /// <summary>
        /// The pink gem / diamond mark. Deliberately broad so dimmed or antialiased gem pixels count:
        /// R>=45, R>1.65G, B>1.35G, B>=22, B>0.2R, R>1.12B. A false positive only makes the app refuse to tap.
        /// </summary>
        public static bool PinkGem(byte r, byte g, byte b)
        {
            return r >= 45 && b >= 22
                && r * 100 > g * 165
                && b * 100 > g * 135
                && b * 5 > r
                && r * 100 > b * 112;
        }

        /// <summary>The text-free pet-reveal background, about RGB (14,17,27) with tolerance 3.</summary>
        public static bool PetRevealBackground(byte r, byte g, byte b)
        {
            return Math.Abs(r - 14) <= 3 && Math.Abs(g - 17) <= 3 && Math.Abs(b - 27) <= 3;
        }

        /// <summary>Number of pixels in <paramref name="region"/> (clipped to the frame) that pass the test.</summary>
        public static int Count(Frame frame, Rect region, PxTest test)
        {
            Rect r = region.Intersect(frame.Bounds);
            int count = 0;
            byte[] p = frame.Bgra;
            for (int y = r.Y; y < r.Bottom; y++)
            {
                int i = (y * frame.Width + r.X) * 4;
                for (int x = r.X; x < r.Right; x++, i += 4)
                    if (test(p[i + 2], p[i + 1], p[i])) count++;
            }
            return count;
        }

        /// <summary>Fraction (0..1) of the region's pixels that pass the test; 0 for an empty region.</summary>
        public static double Fraction(Frame frame, Rect region, PxTest test)
        {
            Rect r = region.Intersect(frame.Bounds);
            return r.IsEmpty ? 0 : (double)Count(frame, r, test) / r.Area;
        }

        /// <summary>True if any pixel in the region passes the test.</summary>
        public static bool Any(Frame frame, Rect region, PxTest test)
        {
            return Count(frame, region, test) > 0;
        }
    }
}
