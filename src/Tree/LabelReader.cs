using System;
using System.Collections.Generic;
using System.Text;
using AnvilAide.Vision;

namespace AnvilAide.Tree
{
    /// <summary>What the level label of a node (or of the node panel) says.</summary>
    public sealed class LabelReading
    {
        /// <summary>True when every glyph matched a template confidently and the text is a level label.</summary>
        public bool Valid;
        /// <summary>Current level (0..Max). For a "Max" label this is <see cref="Max"/> when known, otherwise 0 (see <see cref="IsMax"/>).</summary>
        public int Level;
        /// <summary>Highest level shown ("n/m"), or 0 when the label only says "Max" (the node's maximum is not printed then).</summary>
        public int Max;
        /// <summary>True for the green "Max" label (or an "n/n" label).</summary>
        public bool IsMax;
        /// <summary>The recognised text ("3/5", "Max"); unknown glyphs appear as '?'.</summary>
        public string Text = "";
        /// <summary>0..1: the weakest glyph match, reduced when a second template matches nearly as well.</summary>
        public double Confidence;
        /// <summary>Bounding box of the text in frame coordinates (empty when no text was found).</summary>
        public Rect TextBox;

        public override string ToString()
        {
            return Valid ? Text + " (" + Confidence.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + ")" : "unreadable '" + Text + "'";
        }
    }

    /// <summary>
    /// Reads the level labels under tech nodes ("0/5" .. "4/5", "0/1", "Max") and in the node panel with glyph templates.
    /// Windows OCR misreads this outlined font ("0/5" becomes "015"), so each glyph is matched by shape instead.
    ///
    /// Method: every glyph is white fill inside a thick black outline. The white pixels of the label box that are NOT connected
    /// to the box border are glyph fill; each connected piece is one glyph (a glyph's counter, such as the inside of a 0, is
    /// dark and cannot confuse it). Each glyph's mask is compared with the stored templates (<see cref="GlyphData"/>, generated
    /// from real captures; the same images are kept in assets\templates\tree) by intersection over union, allowing a one pixel shift.
    /// </summary>
    public static class LabelReader
    {
        // The label box below a node: text rows are cy+67..cy+97; the dark pill (timer / Complete) starts at cy+100.
        internal const int BoxHalfWidth = 50, BoxTop = 63, BoxHeight = 37;

        /// <summary>The level label inside the open node panel is centred here (SCREENS.md: icon (218,725), level "0/5" (218,802)).</summary>
        public static readonly Rect PanelBox = new Rect(168, 782, 100, 37);

        const double MinGlyphScore = 0.72;
        const double MinMargin = 0.08;

        /// <summary>Reads the label below a node whose circle centre is (cx, cy).</summary>
        public static LabelReading ReadNode(Frame frame, int cx, int cy)
        {
            return Read(frame, new Rect(cx - BoxHalfWidth, cy + BoxTop, BoxHalfWidth * 2, BoxHeight));
        }

        /// <summary>Reads the level label in the node panel (below the panel icon). The panel must be fully open (not dimmed).</summary>
        public static LabelReading ReadPanel(Frame frame)
        {
            return Read(frame, PanelBox);
        }

        /// <summary>Reads the label whose text lies inside <paramref name="box"/> (white fill, black outline, white or plain background).</summary>
        public static LabelReading Read(Frame frame, Rect box)
        {
            var reading = new LabelReading();
            List<Glyph> glyphs = Extract(frame, box);
            if (glyphs.Count == 0 || glyphs.Count > 8) return reading;

            Rect text = default(Rect);
            var sb = new StringBuilder();
            double confidence = 1;
            bool allMatched = true;
            foreach (Glyph g in glyphs)
            {
                text = text.IsEmpty ? g.Bounds : text.Union(g.Bounds);
                double best = 0, second = 0;
                char c = '?';
                foreach (GlyphTemplate t in GlyphTemplate.All)
                {
                    double s = Similarity(g, t);
                    if (s > best) { second = best; best = s; c = t.Char; }
                    else if (s > second && t.Char != c) second = s;
                }
                // The second best must be another character: variants of the same character do not count against it.
                double rival = 0;
                foreach (GlyphTemplate t in GlyphTemplate.All)
                    if (t.Char != c) rival = Math.Max(rival, Similarity(g, t));
                if (best < MinGlyphScore || best - rival < MinMargin) { sb.Append('?'); allMatched = false; confidence = Math.Min(confidence, best); continue; }
                sb.Append(c);
                confidence = Math.Min(confidence, Math.Min(best, 0.5 + (best - rival)));
            }
            reading.TextBox = text;
            reading.Text = sb.ToString();
            reading.Confidence = allMatched ? confidence : 0;
            if (!allMatched) return reading;

            if (reading.Text == "Max") { reading.Valid = true; reading.IsMax = true; return reading; }
            int slash = reading.Text.IndexOf('/');
            int level, max;
            if (slash > 0 && slash < reading.Text.Length - 1 && int.TryParse(reading.Text.Substring(0, slash), out level) && int.TryParse(reading.Text.Substring(slash + 1), out max)
                && max >= 1 && level >= 0 && level <= max && reading.Text.IndexOf('/', slash + 1) < 0 && IsDigits(reading.Text))
            {
                reading.Valid = true; reading.Level = level; reading.Max = max; reading.IsMax = level == max;
            }
            else reading.Confidence = 0;
            return reading;
        }

        static bool IsDigits(string text)
        {
            foreach (char c in text) if (c != '/' && (c < '0' || c > '9')) return false;
            return true;
        }

        // ------------------------------------------------------------------ glyph extraction

        internal sealed class Glyph
        {
            public int X, Y, Width, Height, Area;
            /// <summary>Row-major mask of the bounding box.</summary>
            public bool[] Mask;
            /// <summary>Bounding box in frame coordinates.</summary>
            public Rect Bounds;

            public string ToText()
            {
                var sb = new StringBuilder();
                for (int y = 0; y < Height; y++)
                {
                    for (int x = 0; x < Width; x++) sb.Append(Mask[y * Width + x] ? '#' : '.');
                    if (y < Height - 1) sb.Append('\n');
                }
                return sb.ToString();
            }
        }

        /// <summary>Glyph fill pieces of the label box, left to right.</summary>
        internal static List<Glyph> Extract(Frame f, Rect box)
        {
            var glyphs = new List<Glyph>();
            Rect b = box.Intersect(f.Bounds);
            if (b.IsEmpty || b.Width < 12 || b.Height < 12) return glyphs;
            int w = b.Width, h = b.Height;
            var bright = new bool[w * h];
            byte[] p = f.Bgra;
            for (int y = 0; y < h; y++)
            {
                int i = ((b.Y + y) * f.Width + b.X) * 4;
                for (int x = 0; x < w; x++, i += 4)
                    bright[y * w + x] = ((p[i] * 29 + p[i + 1] * 150 + p[i + 2] * 77) >> 8) > 190;
            }

            // Background: bright pixels connected (4-way) to a bright pixel on the box border.
            var background = new bool[w * h];
            var stack = new Stack<int>();
            Action<int> seed = i => { if (bright[i] && !background[i]) { background[i] = true; stack.Push(i); } };
            for (int x = 0; x < w; x++) { seed(x); seed((h - 1) * w + x); }
            for (int y = 0; y < h; y++) { seed(y * w); seed(y * w + w - 1); }
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                int x = i % w, y = i / w;
                if (x > 0) seed(i - 1);
                if (x < w - 1) seed(i + 1);
                if (y > 0) seed(i - w);
                if (y < h - 1) seed(i + w);
            }

            // Fill pieces: remaining bright pixels, 8-connected.
            var label = new int[w * h];
            var pieces = new List<Glyph>();
            for (int start = 0; start < w * h; start++)
            {
                if (!bright[start] || background[start] || label[start] != 0) continue;
                int id = pieces.Count + 1;
                var pixels = new List<int>();
                label[start] = id; stack.Push(start);
                int x0 = w, y0 = h, x1 = -1, y1 = -1;
                while (stack.Count > 0)
                {
                    int i = stack.Pop();
                    pixels.Add(i);
                    int x = i % w, y = i / w;
                    if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            int j = ny * w + nx;
                            if (bright[j] && !background[j] && label[j] == 0) { label[j] = id; stack.Push(j); }
                        }
                }
                var g = new Glyph { X = x0, Y = y0, Width = x1 - x0 + 1, Height = y1 - y0 + 1, Area = pixels.Count };
                g.Mask = new bool[g.Width * g.Height];
                foreach (int i in pixels) g.Mask[(i / w - y0) * g.Width + (i % w - x0)] = true;
                g.Bounds = new Rect(b.X + x0, b.Y + y0, g.Width, g.Height);
                pieces.Add(g);
            }

            // Drop specks, and pieces that sit wholly inside a bigger piece's box (holes, never glyphs).
            foreach (Glyph g in pieces)
            {
                if (g.Area < 5 || g.Height < 4) continue;
                bool inside = false;
                foreach (Glyph o in pieces)
                    if (!ReferenceEquals(o, g) && o.Area > g.Area && g.X >= o.X && g.Y >= o.Y && g.X + g.Width <= o.X + o.Width && g.Y + g.Height <= o.Y + o.Height) { inside = true; break; }
                if (!inside) glyphs.Add(g);
            }
            glyphs.Sort((a, c) => a.X.CompareTo(c.X));
            return glyphs;
        }

        /// <summary>Intersection over union of two glyph masks, taking the best of one pixel shifts in each direction.</summary>
        internal static double Similarity(Glyph g, GlyphTemplate t)
        {
            if (Math.Abs(g.Width - t.Width) > 3 || Math.Abs(g.Height - t.Height) > 3) return 0;
            double best = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int inter = 0, union = 0;
                    int w = Math.Max(g.Width, t.Width) + 2, h = Math.Max(g.Height, t.Height) + 2;
                    for (int y = -1; y < h - 1; y++)
                        for (int x = -1; x < w - 1; x++)
                        {
                            bool a = At(g.Mask, g.Width, g.Height, x, y);
                            bool c = At(t.Mask, t.Width, t.Height, x - dx, y - dy);
                            if (a || c) union++;
                            if (a && c) inter++;
                        }
                    if (union > 0) best = Math.Max(best, (double)inter / union);
                }
            return best;
        }

        static bool At(bool[] mask, int w, int h, int x, int y)
        {
            return x >= 0 && y >= 0 && x < w && y < h && mask[y * w + x];
        }
    }

    /// <summary>A stored glyph shape. The character is one of 0-9, '/', 'M', 'a', 'x'.</summary>
    internal sealed class GlyphTemplate
    {
        public char Char;
        public int Width, Height;
        public bool[] Mask;

        // Built once, before any thread can read it (the type initialiser is thread-safe).
        static readonly List<GlyphTemplate> all = Load();

        public static List<GlyphTemplate> All { get { return all; } }

        static List<GlyphTemplate> Load()
        {
            var list = new List<GlyphTemplate>();
            foreach (KeyValuePair<string, string> kv in GlyphData.Entries)
            {
                string[] rows = kv.Value.Split('\n');
                int h = rows.Length, w = rows[0].Length;
                var mask = new bool[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++) mask[y * w + x] = rows[y][x] == '#';
                list.Add(new GlyphTemplate { Char = kv.Key[0], Width = w, Height = h, Mask = mask });
            }
            return list;
        }

        public static GlyphTemplate FromGlyph(char c, LabelReader.Glyph g)
        {
            return new GlyphTemplate { Char = c, Width = g.Width, Height = g.Height, Mask = g.Mask };
        }
    }
}
