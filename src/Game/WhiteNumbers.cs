using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>
    /// Reads small white numbers with a dark outline or on a dark pill ("+5", "13", a lone "5") that Windows OCR ignores when they are
    /// read as they are. The white ink is cut out as a clean black-on-white mask; a single digit is then given a short context
    /// ("88") rendered beside it, because the engine does not report isolated one-character lines.
    /// </summary>
    public static class WhiteNumbers
    {
        const int Threshold = 226;

        /// <summary>Returns the digits (and a leading + or -) found in the crop, or null when nothing readable was there.</summary>
        public static string Read(IOcr ocr, Frame f, Rect rect)
        {
            if (ocr == null) return null;
            Rect r = rect.Intersect(f.Bounds);
            if (r.IsEmpty) return null;
            Frame crop = f.Crop(r);
            Rect ink;
            if (!InkBounds(crop, out ink)) return null;

            // 1. the ink mask alone (works for "+5", "13")
            Frame mask = Mask(crop, ink, 4);
            foreach (int up in new[] { 3, 4 })
            {
                string t = Digits(ocr, mask, up);
                if (t != null) return t;
            }

            // 2. a single glyph needs company: "88" in a matching size comes first and is ignored
            int h = ink.Height;
            foreach (int gap in new[] { 4, 8 })
                foreach (int font in new[] { h - 1, h + 3, h + 1, h + 5 })
                {
                    Frame strip = WithContext(crop, ink, font, gap);
                    foreach (int up in new[] { 3, 4 })
                    {
                        string t = DigitsAfterContext(ocr, strip, up);
                        if (t != null) return t;
                    }
                }
            return null;
        }

        /// <summary>The integer value of <see cref="Read"/> (negative when a minus sign was read), or null.</summary>
        public static int? ReadInt(IOcr ocr, Frame f, Rect rect)
        {
            string s = Read(ocr, f, rect);
            if (s == null) return null;
            int v;
            if (!int.TryParse(s.TrimStart('+', '-'), NumberStyles.None, CultureInfo.InvariantCulture, out v)) return null;
            return s.StartsWith("-", StringComparison.Ordinal) ? -v : v;
        }

        /// <summary>
        /// Reads a white outlined timer label such as "1h 56m" or "2h 21m". Windows OCR silently drops a short first word like
        /// "1h" when the label is read as it is (it returns just "56m"), so the white ink is cut out as a mask and also read with an
        /// "88" context in front. Only a reading whose WHOLE text is a duration counts; the longest such reading wins.
        /// </summary>
        public static bool TryReadDuration(IOcr ocr, Frame f, Rect rect, out TimeSpan duration, out string text)
        {
            duration = TimeSpan.Zero; text = null;
            if (ocr == null) return false;
            Rect r = rect.Intersect(f.Bounds);
            if (r.IsEmpty) return false;
            Frame crop = f.Crop(r);
            Rect ink;
            if (!InkBounds(crop, out ink)) return false;
            var readings = new List<string>();
            Frame mask = Mask(crop, ink, 4);
            foreach (int up in new[] { 2, 3, 4 }) readings.Add(LineText(ocr, mask, up, false));
            int h = ink.Height;
            foreach (int gap in new[] { 10, 18 })
                foreach (int font in new[] { h, h + 4 })
                {
                    Frame strip = WithContext(crop, ink, font, gap);
                    foreach (int up in new[] { 2, 3 }) readings.Add(LineText(ocr, strip, up, true));
                }
            // Keep the readings that parse completely. A reading that is another reading minus its first word ("56m" vs "1h 56m") is
            // the dropped-word failure and is discarded; the rest is decided by majority (ties: the longer duration).
            var parsed = new List<KeyValuePair<string, TimeSpan>>();
            foreach (string t in readings)
            {
                TimeSpan d;
                if (string.IsNullOrWhiteSpace(t)) continue;
                string clean = Regex.Replace(t.Trim(), @"\s+", " ");
                if (Parse.TryDuration(clean, out d) && d > TimeSpan.Zero) parsed.Add(new KeyValuePair<string, TimeSpan>(clean, d));
            }
            var kept = parsed.Where(a => !parsed.Any(b => b.Key.Length > a.Key.Length && b.Key.EndsWith(" " + a.Key, StringComparison.Ordinal))).ToList();
            if (kept.Count == 0) return false;
            var best = kept.GroupBy(k => k.Key).OrderByDescending(g => g.Count()).ThenByDescending(g => g.First().Value).First();
            duration = best.First().Value; text = best.Key;
            return true;
        }

        /// <summary>
        /// Reads a number with thousands separators ("1,330,568", "983,681", "0") drawn in one ink colour, which Windows OCR drops when it is read
        /// as it is (live 2026-11-15: the war Result line "[HOLD] 1,330,568 vs 0" came back as "[HOLD] vs 0"). The glyphs of that colour are cut
        /// out as a black-on-white mask. With <paramref name="afterWidestGap"/> (or <paramref name="beforeWidestGap"/>) only the glyphs after
        /// (before) the widest gap between them are kept, so a clan tag beside the number ("[HOLD] " or " [ASHEN]") is left out. The mask is read
        /// alone and behind an "88" context; a reading counts only when it is a whole, properly grouped number. The most frequent reading wins
        /// (ties: the first). Null when nothing qualified.
        /// </summary>
        public static double? ReadGroupedNumber(IOcr ocr, Frame f, Rect rect, Func<byte, byte, byte, bool> inkColour, bool afterWidestGap = false, bool beforeWidestGap = false)
        {
            if (ocr == null) return null;
            Rect r = rect.Intersect(f.Bounds);
            if (r.IsEmpty) return null;
            Frame crop = f.Crop(r);
            List<Rect> blobs; Rect bounds;
            if (!GlyphBlobs(crop, out blobs, out bounds, inkColour)) return null;
            blobs = blobs.OrderBy(b => b.X).ToList();
            if ((afterWidestGap || beforeWidestGap) && blobs.Count >= 2)
            {
                int cut = 1, widest = int.MinValue;
                for (int i = 1; i < blobs.Count; i++)
                {
                    int gap = blobs[i].X - (blobs[i - 1].X + blobs[i - 1].Width);
                    if (gap > widest) { widest = gap; cut = i; }
                }
                blobs = afterWidestGap ? blobs.Skip(cut).ToList() : blobs.Take(cut).ToList();
            }
            if (blobs.Count == 0) return null;
            // The digits are the tall blobs; a comma is a short blob on the foot of the line.
            int digitH = blobs.Max(b => b.Height), lineTop = blobs.Min(b => b.Y);
            Func<Rect, bool> isComma = b => b.Height * 10 <= digitH * 6 && b.Y + b.Height / 2 > lineTop + digitH / 2;
            List<Rect> digits = blobs.Where(b => !isComma(b)).ToList();
            if (digits.Count == 0 || digits.Count > 12) return null;
            Rect box = blobs[0];
            foreach (Rect b in blobs) box = box.Union(b);
            // keep every ink pixel of the number's box, widened down a little for a comma's tail
            box = Rect.FromEdges(box.X, box.Y, box.Right, Math.Min(crop.Height, box.Bottom + Math.Max(3, box.Height / 3)));

            // 1. The whole number. A reading counts when it is a properly grouped number with one digit for every digit glyph (so a stray mark read
            //    as an extra "1" is not believed).
            var good = NumberReadings(ocr, crop, box, inkColour)
                .Select(GroupedText).Where(t => t != null && Regex.IsMatch(t, @"^(\d{1,3}(,\d{3})+|\d{1,3})$") && t.Count(char.IsDigit) == digits.Count).ToList();
            if (good.Count > 0)
            {
                string best = good.GroupBy(t => t).OrderByDescending(g => g.Count()).ThenBy(g => good.IndexOf(g.Key)).First().Key;
                return double.Parse(best.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture);
            }

            // 2. Group by group between the commas: Windows OCR returned nothing at all for "1,330,568" read whole, alone or behind a context (live
            //    2026-11-15), but reads "1", "330" and "568" one by one. The first group has one to three digits, every other group three.
            var groups = new List<List<Rect>> { new List<Rect>() };
            foreach (Rect b in blobs)
            {
                if (isComma(b)) { if (groups[groups.Count - 1].Count > 0) groups.Add(new List<Rect>()); }
                else groups[groups.Count - 1].Add(b);
            }
            groups = groups.Where(g => g.Count > 0).ToList();
            if (groups.Count < 2 || groups[0].Count > 3 || groups.Skip(1).Any(g => g.Count != 3)) return null;
            var text = new System.Text.StringBuilder();
            foreach (List<Rect> group in groups)
            {
                Rect gbox = group[0];
                foreach (Rect b in group) gbox = gbox.Union(b);
                string part = DigitGroup(ocr, crop, gbox, inkColour, group.Count);
                if (part == null) return null;
                text.Append(part);
            }
            return double.Parse(text.ToString(), NumberStyles.None, CultureInfo.InvariantCulture);
        }

        /// <summary>The readings of the ink in <paramref name="box"/>: the mask alone at three sizes, then behind an "88" context at two sizes and gaps.</summary>
        static List<string> NumberReadings(IOcr ocr, Frame crop, Rect box, Func<byte, byte, byte, bool> inkColour)
        {
            var keep = new List<Rect> { box };
            var readings = new List<string>();
            Frame mask = Mask(crop, box, 6, inkColour, keep);
            foreach (int up in new[] { 2, 3, 4 }) readings.Add(RawLine(ocr, mask, up, false));
            int h = box.Height;
            foreach (int gap in new[] { 8, 14 })
                foreach (int font in new[] { h, h + 4 })
                {
                    Frame strip = WithContext(crop, box, font, gap, inkColour, keep);
                    foreach (int up in new[] { 2, 3 }) readings.Add(RawLine(ocr, strip, up, true, true));
                }
            return readings.Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
        }

        /// <summary>One group of <paramref name="count"/> digits between the commas of a number, or null when no reading has exactly that many digits.</summary>
        static string DigitGroup(IOcr ocr, Frame crop, Rect box, Func<byte, byte, byte, bool> inkColour, int count)
        {
            var good = NumberReadings(ocr, crop, box, inkColour)
                .Select(t => t.Replace(" ", "").Replace('O', '0').Replace('o', '0'))
                .Where(t => t.Length == count && t.All(char.IsDigit)).ToList();
            if (good.Count == 0) return null;
            return good.GroupBy(t => t).OrderByDescending(g => g.Count()).ThenBy(g => good.IndexOf(g.Key)).First().Key;
        }

        /// <summary>One number as read: the spaces OCR puts around a comma go, a period or apostrophe for a comma is a comma, O or o is 0.</summary>
        static string GroupedText(string t)
        {
            if (string.IsNullOrWhiteSpace(t)) return null;
            t = Regex.Replace(t.Trim(), @"\s*[,.']\s*", ",");
            return t.Replace(" ", "").Replace('O', '0').Replace('o', '0');
        }

        /// <summary>
        /// The text of one short line of <paramref name="inkColour"/> ink in <paramref name="rect"/>, read as a clean black-on-white mask, alone and behind
        /// an "88" context so that a short first word is not dropped (Windows OCR returned "ago" for "11h ago"; live 2026-11-15). Every non-empty
        /// reading is returned, the context removed; none when the crop holds no glyphs. No repairs: the caller knows what the line should say.
        /// </summary>
        public static List<string> ReadLineReadings(IOcr ocr, Frame f, Rect rect, Func<byte, byte, byte, bool> inkColour)
        {
            var readings = new List<string>();
            if (ocr == null) return readings;
            Rect r = rect.Intersect(f.Bounds);
            if (r.IsEmpty) return readings;
            Frame crop = f.Crop(r);
            List<Rect> blobs; Rect ink;
            if (!GlyphBlobs(crop, out blobs, out ink, inkColour)) return readings;
            Frame mask = Mask(crop, ink, 6, inkColour);
            foreach (int up in new[] { 2, 3 }) { string t = RawLine(ocr, mask, up, false); if (!string.IsNullOrWhiteSpace(t)) readings.Add(t); }
            int h = ink.Height;
            foreach (int gap in new[] { 10, 16 })
                foreach (int font in new[] { h, h + 4 })
                {
                    Frame strip = WithContext(crop, ink, font, gap, inkColour);
                    foreach (int up in new[] { 2, 3 }) { string t = RawLine(ocr, strip, up, true); if (!string.IsNullOrWhiteSpace(t)) readings.Add(t); }
                }
            return readings;
        }

        /// <summary>The words of an image left to right as OCR read them (no repairs); with <paramref name="dropContext"/> the leading "88" word must be there and is removed.</summary>
        static string RawLine(IOcr ocr, Frame img, int up, bool dropContext, bool gluedDigits = false)
        {
            try
            {
                var words = new List<OcrWord>();
                foreach (OcrLine l in ocr.Read(img, img.Bounds, up)) words.AddRange(l.Words);
                words.Sort((a, b) => a.Rect.X.CompareTo(b.Rect.X));
                if (dropContext)
                {
                    if (words.Count >= 2 && Regex.IsMatch(words[0].Text, @"^8+$")) { words.RemoveAt(0); return string.Join(" ", words.Select(w => w.Text)); }
                    // a number read glued to its context ("881" for "88" and "1"): the two 8s of the context go
                    if (gluedDigits && words.Count >= 1)
                    {
                        Match m = Regex.Match(string.Join("", words.Select(w => w.Text)), @"^88([\d,.' ]+)$");
                        if (m.Success) return m.Groups[1].Value;
                    }
                    return null;
                }
                return string.Join(" ", words.Select(w => w.Text));
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException) { }
            return null;
        }

        static string LineText(IOcr ocr, Frame img, int up, bool dropContext)
        {
            try
            {
                var words = new List<OcrWord>();
                foreach (OcrLine l in ocr.Read(img, img.Bounds, up)) words.AddRange(l.Words);
                words.Sort((a, b) => a.Rect.X.CompareTo(b.Rect.X));
                if (dropContext)
                {
                    if (words.Count < 2 || !Regex.IsMatch(words[0].Text, @"^8+$")) return null;
                    words.RemoveAt(0);
                }
                // OCR confusions inside a timer: a lone l/I/| before a unit is a 1, O before a unit is a 0.
                return string.Join(" ", words.Select(w => Regex.Replace(w.Text, @"^[lI|!]([dhms])$", "1$1").Replace("O", "0")));
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException) { }
            return null;
        }

        static string Digits(IOcr ocr, Frame mask, int up)
        {
            try
            {
                foreach (OcrLine l in ocr.Read(mask, mask.Bounds, up))
                {
                    string text = l.Text.Replace(" ", "");
                    if (Regex.IsMatch(text, @"^[+\-]?\d{1,3}$")) return text;
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException) { }
            return null;
        }

        static string DigitsAfterContext(IOcr ocr, Frame strip, int up)
        {
            try
            {
                OcrLine[] lines = ocr.Read(strip, strip.Bounds, up);
                var tokens = new List<OcrWord>();
                foreach (OcrLine l in lines) tokens.AddRange(l.Words);
                tokens.Sort((a, b) => a.Rect.X.CompareTo(b.Rect.X));
                if (tokens.Count == 0) return null;
                string all = string.Join("", tokens.Select(t => t.Text));
                Match m = Regex.Match(all, @"^8{2}([+\-]?\d{1,3})$");
                if (m.Success) return m.Groups[1].Value;
                if (tokens.Count >= 2 && Regex.IsMatch(tokens[0].Text, @"^8+$"))
                {
                    string rest = string.Join("", tokens.Skip(1).Select(t => t.Text));
                    if (Regex.IsMatch(rest, @"^[+\-]?\d{1,3}$")) return rest;
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException) { }
            return null;
        }

        /// <summary>The white ink of these numbers (the default ink of every method here).</summary>
        static readonly Func<byte, byte, byte, bool> White = (r, g, b) => Math.Min(r, Math.Min(g, b)) >= Threshold;

        /// <summary>The blue of the war Result line's own clan score ("[HOLD] 1,330,568", 0/93/255 on white; live 2026-11-15).</summary>
        public static readonly Func<byte, byte, byte, bool> BlueInk = (r, g, b) => b > 200 && r < 120 && b - r > 100;

        /// <summary>The red of the war Result line's rival score ("0 [ASHEN]", about 255/20/20 on white).</summary>
        public static readonly Func<byte, byte, byte, bool> RedInk = (r, g, b) => r > 190 && g < 110 && b < 110;

        /// <summary>Small dark grey or black text on a light grey card (a clan member's "8h ago" is 41/41/41 on 206/206/206; live 2026-11-15).</summary>
        public static readonly Func<byte, byte, byte, bool> DarkInk = (r, g, b) => Math.Max(r, Math.Max(g, b)) < 130 && Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) < 40;

        static bool IsInk(Frame f, int x, int y, Func<byte, byte, byte, bool> ink)
        {
            var p = f.Px(x, y);
            return (ink ?? White)(p.r, p.g, p.b);
        }

        /// <summary>
        /// The white blobs that look like glyphs (not too small, not a long outline, not cut by the crop edge) and their union box.
        /// The star icon's white outline and neighbouring artwork are dropped, so only the number is left.
        /// </summary>
        static bool GlyphBlobs(Frame crop, out List<Rect> blobs, out Rect bounds, Func<byte, byte, byte, bool> ink = null)
        {
            int w = crop.Width, h = crop.Height;
            var seen = new bool[w * h];
            blobs = new List<Rect>();
            var stack = new Stack<int>();
            for (int y0 = 0; y0 < h; y0++)
                for (int x0 = 0; x0 < w; x0++)
                {
                    if (seen[y0 * w + x0] || !IsInk(crop, x0, y0, ink)) continue;
                    int minX = x0, maxX = x0, minY = y0, maxY = y0, area = 0;
                    stack.Push(y0 * w + x0); seen[y0 * w + x0] = true;
                    while (stack.Count > 0)
                    {
                        int i = stack.Pop(); int x = i % w, y = i / w; area++;
                        if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y;
                        if (x > 0 && !seen[i - 1] && IsInk(crop, x - 1, y, ink)) { seen[i - 1] = true; stack.Push(i - 1); }
                        if (x < w - 1 && !seen[i + 1] && IsInk(crop, x + 1, y, ink)) { seen[i + 1] = true; stack.Push(i + 1); }
                        if (y > 0 && !seen[i - w] && IsInk(crop, x, y - 1, ink)) { seen[i - w] = true; stack.Push(i - w); }
                        if (y < h - 1 && !seen[i + w] && IsInk(crop, x, y + 1, ink)) { seen[i + w] = true; stack.Push(i + w); }
                    }
                    int bw = maxX - minX + 1, bh = maxY - minY + 1;
                    bool touches = minX == 0 || minY == 0 || maxX == w - 1 || maxY == h - 1;
                    if (area < 10 || bh < 6 || bw > bh * 2 || (touches && area < 60)) continue;
                    blobs.Add(new Rect(minX, minY, bw, bh));
                }
            bounds = new Rect(0, 0, 0, 0);
            foreach (Rect r in blobs) bounds = bounds.Union(r);
            return blobs.Count > 0 && bounds.Height >= 8 && bounds.Height <= 60;
        }

        static bool InkBounds(Frame crop, out Rect bounds)
        {
            List<Rect> blobs;
            return GlyphBlobs(crop, out blobs, out bounds);
        }

        /// <summary>A black-on-white image of the glyph blobs inside <paramref name="ink"/> (<paramref name="keep"/>: only ink inside these boxes; null = every glyph blob).</summary>
        static Frame Mask(Frame crop, Rect ink, int pad, Func<byte, byte, byte, bool> inkColour = null, List<Rect> keep = null)
        {
            List<Rect> blobs = keep; Rect bounds;
            if (blobs == null) GlyphBlobs(crop, out blobs, out bounds, inkColour);
            var m = new Frame(ink.Width + 2 * pad, ink.Height + 2 * pad);
            m.Fill(m.Bounds, 255, 255, 255);
            for (int y = 0; y < ink.Height; y++)
                for (int x = 0; x < ink.Width; x++)
                {
                    int cx = ink.X + x, cy = ink.Y + y;
                    if (!IsInk(crop, cx, cy, inkColour)) continue;
                    bool kept = false;
                    foreach (Rect r in blobs) if (r.Inflate(1).Contains(cx, cy)) { kept = true; break; }
                    if (kept) m.SetPx(pad + x, pad + y, 0, 0, 0);
                }
            return m;
        }

        static Frame WithContext(Frame crop, Rect ink, int fontPx, int gap, Func<byte, byte, byte, bool> inkColour = null, List<Rect> keep = null)
        {
            Frame mask = Mask(crop, ink, 4, inkColour, keep);
            using (var bmp = new System.Drawing.Bitmap(Math.Max(20, fontPx * 2 + 6), mask.Height))
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(System.Drawing.Color.White);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (var font = new System.Drawing.Font("Arial", Math.Max(6, fontPx), System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel))
                    g.DrawString("88", font, System.Drawing.Brushes.Black, 0, 0);
                Frame context = Frame.FromBitmap(bmp);
                var strip = new Frame(context.Width + gap + mask.Width, mask.Height);
                strip.Fill(strip.Bounds, 255, 255, 255);
                for (int y = 0; y < context.Height; y++) for (int x = 0; x < context.Width; x++) { var p = context.Px(x, y); strip.SetPx(x, y, p.r, p.g, p.b); }
                for (int y = 0; y < mask.Height; y++) for (int x = 0; x < mask.Width; x++) { var p = mask.Px(x, y); strip.SetPx(context.Width + gap + x, y, p.r, p.g, p.b); }
                return strip;
            }
        }
    }
}
