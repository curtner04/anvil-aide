using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>One way of reading a crop: enlargement and pixel preparation.</summary>
    public struct Attempt
    {
        public int Upscale;
        public OcrPreprocess Pre;
        /// <summary>When set, the crop is first turned into black-on-white ink of this colour family.</summary>
        public InkKind Ink;

        public Attempt(int upscale, OcrPreprocess pre, InkKind ink = InkKind.None) { Upscale = upscale; Pre = pre; Ink = ink; }
        public static readonly Attempt Plain2 = new Attempt(2, OcrPreprocess.None), Plain3 = new Attempt(3, OcrPreprocess.None),
            Invert2 = new Attempt(2, OcrPreprocess.Invert), Invert3 = new Attempt(3, OcrPreprocess.Invert),
            White2 = new Attempt(2, OcrPreprocess.WhiteTextOnDark), White3 = new Attempt(3, OcrPreprocess.WhiteTextOnDark),
            Orange3 = new Attempt(3, OcrPreprocess.None, InkKind.Orange), Orange2 = new Attempt(2, OcrPreprocess.None, InkKind.Orange),
            Dark2 = new Attempt(2, OcrPreprocess.None, InkKind.Dark), Dark3 = new Attempt(3, OcrPreprocess.None, InkKind.Dark), Dark4 = new Attempt(4, OcrPreprocess.None, InkKind.Dark),
            Blue2 = new Attempt(2, OcrPreprocess.None, InkKind.Blue), Blue3 = new Attempt(3, OcrPreprocess.None, InkKind.Blue);
        public override string ToString() { return Upscale + "x " + Pre + (Ink == InkKind.None ? "" : " " + Ink); }
    }

    /// <summary>
    /// Text colours that Windows OCR cannot read directly (light, coloured text with a dark outline). <c>Orange</c> means any bright saturated colour.
    /// <c>Blue</c> is the war Result line's blue clan score; <c>Dark</c> is small dark grey or black text on a light grey card (a member's "8h ago",
    /// read as "Bh ago" without it).
    /// </summary>
    public enum InkKind { None, Orange, Green, White, Blue, Dark }

    /// <summary>Pixel preparation for coloured game text: the ink colour becomes black on white.</summary>
    public static class Ink
    {
        /// <summary>White margin around an ink image (the OCR padding repeats edge pixels, which would smear ink touching the edge).</summary>
        public const int Margin = 10;

        public static Frame Make(Frame crop, InkKind kind)
        {
            if (kind == InkKind.None) return crop;
            int w = crop.Width, h = crop.Height;
            var on = new bool[w * h];
            byte[] s = crop.Bgra;
            for (int i = 0, p = 0; i < s.Length; i += 4, p++)
            {
                byte b = s[i], g = s[i + 1], r = s[i + 2];
                int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                // Power numbers are orange, green or red depending on how they compare with the player's own; all are saturated and bright.
                on[p] = kind == InkKind.White ? (min > 236)
                      : kind == InkKind.Orange ? (max > 110 && max - min > 70)
                      : kind == InkKind.Blue ? (b > 200 && r < 120 && b - r > 100)
                      : kind == InkKind.Dark ? (max < 130 && max - min < 40)
                                               : (g > 150 && r < 110 && b < 110);
            }
            var result = new Frame(w + 2 * Margin, h + 2 * Margin);
            result.Fill(result.Bounds, 255, 255, 255);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (on[y * w + x]) result.SetPx(Margin + x, Margin + y, 0, 0, 0);
            return result;
        }
    }

    /// <summary>Shared OCR plumbing for the readers: multi-attempt reads, line access, safe failures (a reader never throws on OCR trouble).</summary>
    internal static class Rd
    {
        public static OcrLine[] Lines(IOcr ocr, Frame f, Rect rect, Attempt a)
        {
            if (ocr == null) return new OcrLine[0];
            Rect r = rect.Intersect(f.Bounds);
            if (r.IsEmpty) return new OcrLine[0];
            try
            {
                if (a.Ink == InkKind.None) return ocr.Read(f, r, a.Upscale, a.Pre);
                // Ink preparation works on a crop; shift the answer back to frame coordinates.
                Frame crop = Ink.Make(f.Crop(r), a.Ink);
                OcrLine[] lines = ocr.Read(crop, crop.Bounds, a.Upscale, a.Pre);
                int dx = r.X - Ink.Margin, dy = r.Y - Ink.Margin;
                return lines.Select(l => new OcrLine(l.Text, new Rect(l.Rect.X + dx, l.Rect.Y + dy, l.Rect.Width, l.Rect.Height),
                    l.Words.Select(w => new OcrWord(w.Text, new Rect(w.Rect.X + dx, w.Rect.Y + dy, w.Rect.Width, w.Rect.Height))).ToArray())).ToArray();
            }
            catch (Exception ex) when (ex is OcrUnavailableException || ex is ArgumentException || ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException)
            {
                return new OcrLine[0];
            }
        }

        public static string Text(IOcr ocr, Frame f, Rect rect, Attempt a)
        {
            return string.Join(" ", Lines(ocr, f, rect, a).Select(l => l.Text));
        }

        public static readonly Attempt[] Default = { Attempt.Plain2, Attempt.Invert2, Attempt.White2, Attempt.Plain3, Attempt.Invert3, Attempt.White3 };
        public static readonly Attempt[] Light = { Attempt.White2, Attempt.White3, Attempt.Plain2, Attempt.Plain3, Attempt.Invert2 };

        /// <summary>The first attempt whose joined text satisfies <paramref name="accept"/>; returns the text, or the best-effort first text when none does.</summary>
        public static string First(IOcr ocr, Frame f, Rect rect, Func<string, bool> accept, out bool accepted, params Attempt[] attempts)
        {
            string firstText = "";
            bool any = false;
            foreach (Attempt a in (attempts == null || attempts.Length == 0 ? Default : attempts))
            {
                string t = Text(ocr, f, rect, a);
                if (!any && t.Length > 0) { firstText = t; any = true; }
                if (t.Length > 0 && accept(t)) { accepted = true; return t; }
            }
            accepted = false;
            return firstText;
        }

        public static string First(IOcr ocr, Frame f, Rect rect, Func<string, bool> accept, params Attempt[] attempts)
        {
            bool ok;
            return First(ocr, f, rect, accept, out ok, attempts);
        }

        /// <summary>Like <see cref="First(IOcr, Frame, Rect, Func{string, bool}, Attempt[])"/> but each line is offered to the predicate on its own.</summary>
        public static OcrLine FirstLine(IOcr ocr, Frame f, Rect rect, Func<string, bool> accept, params Attempt[] attempts)
        {
            foreach (Attempt a in (attempts == null || attempts.Length == 0 ? Default : attempts))
                foreach (OcrLine l in Lines(ocr, f, rect, a))
                    if (accept(l.Text)) return l;
            return null;
        }

        /// <summary>
        /// Reads a number several ways and returns the most frequent value (ties go to the earlier attempt): Windows OCR slips on a digit
        /// now and then ("390" as "320") but not the same way each time.
        /// </summary>
        public static double? VoteAmount(IOcr ocr, Frame f, Rect rect, params Attempt[] attempts)
        {
            return VoteAmount(ocr, f, rect, null, 0, attempts);
        }

        /// <param name="accept">Only readings whose text passes are counted (for example "has a k/m/b suffix"); null accepts all.</param>
        /// <param name="agree">Stop as soon as one value has this many votes (0: always run every attempt).</param>
        public static double? VoteAmount(IOcr ocr, Frame f, Rect rect, Func<string, bool> accept, int agree, params Attempt[] attempts)
        {
            var counts = new List<KeyValuePair<double, int>>();
            foreach (Attempt a in (attempts == null || attempts.Length == 0 ? Default : attempts))
            {
                string text = Text(ocr, f, rect, a);
                double v;
                if (accept != null && !accept(text)) continue;
                if (!TextUtil.TryFindAmount(text, out v)) continue;
                int idx = counts.FindIndex(c => Math.Abs(c.Key - v) < 1e-9);
                if (idx < 0) counts.Add(new KeyValuePair<double, int>(v, 1)); else counts[idx] = new KeyValuePair<double, int>(v, counts[idx].Value + 1);
                if (agree > 0 && counts.Any(c => c.Value >= agree)) break;
            }
            if (counts.Count == 0) return null;
            int best = 0;
            for (int i = 1; i < counts.Count; i++) if (counts[i].Value > counts[best].Value) best = i;
            return counts[best].Key;
        }

        public static string Tidy(string s)
        {
            return Regex.Replace((s ?? "").Replace((char)0xA0, ' '), @"\s+", " ").Trim();
        }

        /// <summary>Roman numerals at the end of a node title come back as "Ill" / "Il" / "ll": restore them.</summary>
        public static string FixRomanSuffix(string title)
        {
            return Regex.Replace(title ?? "", @"\b([IlL1|]{1,3})$", m => new string('I', m.Value.Length));
        }

        public static double Clamp01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    }
}
