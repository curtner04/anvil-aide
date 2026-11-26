using System;
using System.Collections.Generic;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>How much of the screen is covered by a modal backdrop.</summary>
    public enum Dimming
    {
        /// <summary>The bottom navigation is at full brightness: a full-screen page, or a popup drawn over a bright page.</summary>
        Bright,
        /// <summary>A popup over a page (the page is darkened to about 10 %).</summary>
        Dim1,
        /// <summary>A popup over a popup (darkened twice) or an opaque black overlay.</summary>
        Dim2,
        /// <summary>Anything else.</summary>
        Other
    }

    /// <summary>
    /// Cheap measurements of one frame, computed lazily and cached: backdrop dimming, the red close button, the navigation
    /// X, colour fractions of rectangles and small OCR crops. The classifier, the catalog verifiers and the readers all use it.
    /// </summary>
    public sealed class FrameFacts
    {
        readonly Dictionary<string, string> text = new Dictionary<string, string>();
        int[] navLum;
        int[] navRed;
        Dimming? dimming;
        int? closeY;
        int? topLeftLum;

        public FrameFacts(Frame frame, IOcr ocr)
        {
            Frame = frame;
            Ocr = ocr;
        }

        public Frame Frame { get; private set; }
        public IOcr Ocr { get; private set; }

        // ---------------------------------------------------------------- pixels

        public double Frac(Rect r, PxTest test) { return Px.Fraction(Frame, r, test); }

        public bool Has(Rect r, PxTest test, double min) { return Px.Fraction(Frame, r, test) >= min; }

        /// <summary>95th-percentile luminance of a region (0..255): ignores a few specks, sees dimmed icons.</summary>
        public int Lum95(Rect region)
        {
            Rect r = region.Intersect(Frame.Bounds);
            if (r.IsEmpty) return 0;
            var h = new int[256];
            byte[] p = Frame.Bgra;
            int n = 0;
            for (int y = r.Y; y < r.Bottom; y++)
            {
                int i = (y * Frame.Width + r.X) * 4;
                for (int x = r.X; x < r.Right; x++, i += 4) { h[(p[i + 2] * 77 + p[i + 1] * 150 + p[i] * 29) >> 8]++; n++; }
            }
            int acc = 0;
            for (int v = 255; v >= 0; v--) { acc += h[v]; if (acc * 100 >= n * 5) return v; }
            return 0;
        }

        // ---------------------------------------------------------------- navigation bar

        void EnsureNav()
        {
            if (navLum != null) return;
            navLum = new int[5]; navRed = new int[5];
            for (int s = 0; s < 5; s++)
            {
                Rect r = Layout.NavSlot(s);
                navLum[s] = Lum95(r);
                navRed[s] = Px.Count(Frame, r, Px.StrongRed);
            }
        }

        public int NavLum(int slot) { EnsureNav(); return navLum[slot]; }

        /// <summary>The nav slot that shows the red round X (its panel is open), or -1.</summary>
        public int NavCloseSlot
        {
            get
            {
                EnsureNav();
                for (int s = 0; s < 5; s++) if (navRed[s] >= 4500) return s;
                return -1;
            }
        }

        /// <summary>See <see cref="Dimming"/>. Judged from the bottom navigation icons, which are always drawn under a backdrop.</summary>
        public Dimming Dimming
        {
            get
            {
                if (dimming.HasValue) return dimming.Value;
                EnsureNav();
                int bright = 0, dim = 0, dark = 0;
                for (int s = 0; s < 5; s++)
                {
                    if (navLum[s] >= 100) bright++;
                    else if (navLum[s] >= 9) dim++;
                    else dark++;
                }
                Dimming d;
                if (bright >= 4) d = Dimming.Bright;
                else if (dim >= 4) d = Dimming.Dim1;
                else if (dark >= 4) d = Dimming.Dim2;
                else d = Dimming.Other;
                dimming = d;
                return d;
            }
        }

        /// <summary>Brightness of the top-left corner: the player's name plate shows through a dimmed Home, a black overlay hides it.</summary>
        public int TopLeftLum
        {
            get
            {
                if (!topLeftLum.HasValue) topLeftLum = Lum95(new Rect(0, 0, 540, 120));
                return topLeftLum.Value;
            }
        }

        // ---------------------------------------------------------------- the round close button

        /// <summary>
        /// Centre y of the red round close button found in the central column (y 1100..1860), or -1 when there is none.
        /// The button is a 96 px tall circle spanning x 485..594; wide red buttons (Leave, Sell) and red table rows are rejected.
        /// </summary>
        public int CloseButtonY
        {
            get
            {
                if (closeY.HasValue) return closeY.Value;
                closeY = FindCloseButton();
                return closeY.Value;
            }
        }

        int FindCloseButton()
        {
            byte[] p = Frame.Bgra;
            int w = Frame.Width;
            int runStart = -1;
            for (int y = 1000; y <= 1870; y++)
            {
                int count = 0, minX = 9999, maxX = 0;
                int row = y * w * 4;
                for (int x = 470; x < 610; x++)
                {
                    int i = row + x * 4;
                    if (Px.StrongRed(p[i + 2], p[i + 1], p[i])) { count++; if (x < minX) minX = x; if (x > maxX) maxX = x; }
                }
                // A circle row: many red pixels, none outside the circle's column (a wide button reaches both edges of the window).
                bool redRow = count >= 30 && minX >= 478 && maxX <= 602;
                if (redRow) { if (runStart < 0) runStart = y; }
                else if (runStart >= 0)
                {
                    int len = y - runStart;
                    if (len >= 80 && len <= 110) return (runStart + y - 1) / 2;
                    runStart = -1;
                }
            }
            if (runStart >= 0) { int len = 1871 - runStart; if (len >= 80 && len <= 110) return (runStart + 1870) / 2; }
            return -1;
        }

        /// <summary>True when a close button circle was found within <paramref name="tolerance"/> px (the circle height jitters by 1) of <paramref name="y"/>.</summary>
        public bool CloseButtonAt(int y, int tolerance = 2)
        {
            int c = CloseButtonY;
            return c >= 0 && Math.Abs(c - y) <= tolerance;
        }

        // ---------------------------------------------------------------- text

        /// <summary>Lower-case OCR text of a crop (lines joined by a space), cached. Empty without an OCR engine.</summary>
        public string Text(Rect r, int upscale = 2, OcrPreprocess pre = OcrPreprocess.None)
        {
            if (Ocr == null) return "";
            string key = r + "/" + upscale + "/" + pre;
            string cached;
            if (text.TryGetValue(key, out cached)) return cached;
            string value;
            try
            {
                OcrLine[] lines = Ocr.Read(Frame, r, upscale, pre);
                var parts = new List<string>();
                foreach (OcrLine l in lines) parts.Add(l.Text);
                value = string.Join(" ", parts);
            }
            catch (Exception) { value = ""; }
            text[key] = value;
            return value;
        }

        /// <summary>True when the crop reads as <paramref name="word"/> (tolerating OCR slips). False without an OCR engine.</summary>
        public bool TextHas(Rect r, string word, int upscale = 2, OcrPreprocess pre = OcrPreprocess.None)
        {
            return Fuzzy.Contains(Text(r, upscale, pre), word);
        }
    }

    /// <summary>Tolerant text matching for OCR output (letters only, case-insensitive).</summary>
    public static class Fuzzy
    {
        static string Letters(string s)
        {
            var sb = new System.Text.StringBuilder();
            if (s != null) foreach (char c in s) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        /// <summary>True when <paramref name="needle"/> occurs in <paramref name="haystack"/> with at most one slip per 5 letters.</summary>
        public static bool Contains(string haystack, string needle)
        {
            string h = Letters(haystack), n = Letters(needle);
            if (n.Length == 0) return true;
            if (h.Length == 0) return false;
            int limit = n.Length / 5;
            return Distance(h, n) <= limit;
        }

        /// <summary>The smallest edit distance between the needle and any substring of the haystack.</summary>
        public static int Distance(string h, string n)
        {
            // Sellers' algorithm: edit distance with a free start and end in the haystack.
            var prev = new int[n.Length + 1];
            var cur = new int[n.Length + 1];
            for (int j = 0; j <= n.Length; j++) prev[j] = j;
            int best = prev[n.Length];
            for (int i = 1; i <= h.Length; i++)
            {
                cur[0] = 0;
                for (int j = 1; j <= n.Length; j++)
                {
                    int cost = h[i - 1] == n[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                }
                if (cur[n.Length] < best) best = cur[n.Length];
                var t = prev; prev = cur; cur = t;
            }
            return best;
        }

        /// <summary>Edit distance between two whole strings (letters and digits only).</summary>
        public static int Whole(string a, string b)
        {
            string x = Letters(a), y = Letters(b);
            var prev = new int[y.Length + 1];
            var cur = new int[y.Length + 1];
            for (int j = 0; j <= y.Length; j++) prev[j] = j;
            for (int i = 1; i <= x.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= y.Length; j++)
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (x[i - 1] == y[j - 1] ? 0 : 1));
                var t = prev; prev = cur; cur = t;
            }
            return prev[y.Length];
        }
    }
}
