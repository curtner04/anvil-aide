using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Vision;

namespace AnvilAide.Teach
{
    /// <summary>
    /// A small picture cut from a frame the owner taught on (0.6.0): an anchor that names the screen, or the button under his finger. It is kept as
    /// grey pixels (base64) inside the routine or screen file, so the JSON carries everything and Export / import needs nothing else. A picture
    /// with too little contrast for a template match is checked by its mean colour instead.
    /// </summary>
    public sealed class TaughtPicture
    {
        /// <summary>Where it was cut, in 1080x1920 reference pixels.</summary>
        public int X, Y, W, H;
        /// <summary>How far (pixels) it may have moved and still match.</summary>
        public int Slack = 24;
        public double MinScore = 0.85;
        /// <summary>Grey pixels, base64, W*H bytes. Empty for a colour picture.</summary>
        public string Grey = "";
        /// <summary>Mean colour (r, g, b) for a flat picture.</summary>
        public int[] Colour;
        public int ColourTolerance = 30;

        public Rect Rect { get { return new Rect(X, Y, W, H); } }
        public bool IsColour { get { return string.IsNullOrEmpty(Grey); } }
    }

    /// <summary>Where a picture was found on a fresh frame.</summary>
    public struct PictureMatch
    {
        public bool Found;
        public double Score;
        /// <summary>How far it moved from where it was taught (add to a tap point).</summary>
        public int Dx, Dy;
        public string Why;
    }

    /// <summary>Cutting and matching taught pictures, and choosing anchors (Bastion Aide's Drafter algorithm).</summary>
    public static class Pictures
    {
        public const int ButtonSize = 96, AnchorSize = 64, AnchorSlack = 24, ButtonSlack = 30;
        public const int KeepAway = 180, AnchorSpacing = 220;
        /// <summary>Below this luma spread a patch is too flat for a template and is kept as a colour.</summary>
        public const double MinTemplateStd = 12;
        /// <summary>An anchor needs at least this luma spread (a busy patch: text, an icon, an edge).</summary>
        public const double MinAnchorStd = 28;

        static readonly Dictionary<string, GreyImage> cache = new Dictionary<string, GreyImage>();

        public static Rect ButtonRect(int x, int y)
        {
            return new Rect(x - ButtonSize / 2, y - ButtonSize / 2, ButtonSize, ButtonSize).Intersect(new Rect(0, 0, Frame.RefWidth, Frame.RefHeight));
        }

        /// <summary>Cuts a picture: a grey template when the patch has contrast, else its mean colour.</summary>
        public static TaughtPicture Cut(Frame f, Rect r, int slack, double minScore = 0.85)
        {
            r = r.Intersect(f.Bounds);
            if (r.IsEmpty) throw new ArgumentOutOfRangeException("r", "the picture is outside the frame");
            var p = new TaughtPicture { X = r.X, Y = r.Y, W = r.Width, H = r.Height, Slack = slack, MinScore = minScore };
            if (Std(f, r) >= MinTemplateStd) p.Grey = Convert.ToBase64String(f.ToGrey(r).Data);
            else p.Colour = Mean(f, r);
            return p;
        }

        static GreyImage Template(TaughtPicture p)
        {
            lock (cache)
            {
                GreyImage g;
                if (cache.TryGetValue(p.Grey, out g)) return g;
                byte[] data = Convert.FromBase64String(p.Grey);
                if (data.Length != p.W * p.H) throw new FormatException("the picture's pixels do not match its size");
                g = new GreyImage(p.W, p.H, data);
                if (cache.Count > 512) cache.Clear();
                cache[p.Grey] = g;
                return g;
            }
        }

        /// <summary>Looks for the picture near where it was taught.</summary>
        public static PictureMatch Match(Frame f, TaughtPicture p)
        {
            var m = new PictureMatch();
            if (p == null || p.W <= 0 || p.H <= 0) { m.Why = "no picture"; return m; }
            if (f == null || !f.IsReference) { m.Why = "not a 1080x1920 frame"; return m; }
            if (p.IsColour)
            {
                Rect r = p.Rect.Intersect(f.Bounds);
                if (r.IsEmpty || p.Colour == null || p.Colour.Length != 3) { m.Why = "the colour picture is broken"; return m; }
                int[] now = Mean(f, r);
                int d = Math.Max(Math.Abs(now[0] - p.Colour[0]), Math.Max(Math.Abs(now[1] - p.Colour[1]), Math.Abs(now[2] - p.Colour[2])));
                m.Score = 1 - d / 255.0;
                m.Found = d <= p.ColourTolerance && Std(f, r) < MinTemplateStd * 2;
                if (!m.Found) m.Why = "the colour changed (" + now[0] + "," + now[1] + "," + now[2] + " instead of " + p.Colour[0] + "," + p.Colour[1] + "," + p.Colour[2] + ")";
                return m;
            }
            GreyImage template;
            try { template = Template(p); }
            catch (FormatException ex) { m.Why = ex.Message; return m; }
            Rect search = p.Rect.Inflate(Math.Max(0, p.Slack)).Intersect(f.Bounds);
            if (search.Width < p.W || search.Height < p.H) { m.Why = "the picture does not fit"; return m; }
            GreyImage area = f.ToGrey(search);
            TemplateMatch t = TemplateMatcher.Find(area, template, new Rect(0, 0, area.Width, area.Height), p.Slack > 8 ? 2 : 1);
            m.Score = t.Valid ? t.Score : 0;
            if (!t.Valid || t.Score < p.MinScore) { m.Why = "the picture is not there (best match " + m.Score.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + ")"; return m; }
            m.Found = true;
            m.Dx = search.X + t.X - p.X;
            m.Dy = search.Y + t.Y - p.Y;
            return m;
        }

        /// <summary>Null when every anchor is on the frame, else why not.</summary>
        public static string MatchAll(Frame f, IList<TaughtPicture> anchors)
        {
            if (anchors == null || anchors.Count == 0) return "the screen has no taught pictures";
            for (int i = 0; i < anchors.Count; i++)
            {
                PictureMatch m = Match(f, anchors[i]);
                if (!m.Found) return "taught picture " + (i + 1) + " of " + anchors.Count + ": " + m.Why;
            }
            return null;
        }

        /// <summary>
        /// Up to three busy patches, far from each other and from the points to avoid (the finger, which changes when pressed), that looked the same
        /// on the earlier frame (so they are not an animation). Bastion Aide's anchor picker.
        /// </summary>
        public static List<Rect> PickAnchors(Frame f, Frame earlier, IList<int[]> avoid, double steady = 0.97)
        {
            var scored = new List<KeyValuePair<double, Rect>>();
            int top = (int)(Frame.RefHeight * 0.07), bottom = (int)(Frame.RefHeight * 0.95);
            bool useEarlier = earlier != null && earlier.IsReference;
            for (int y = top; y + AnchorSize <= bottom; y += AnchorSize)
                for (int x = 0; x + AnchorSize <= Frame.RefWidth; x += AnchorSize)
                {
                    var r = new Rect(x, y, AnchorSize, AnchorSize);
                    if (avoid != null && avoid.Any(p => Near(r, p[0], p[1]))) continue;
                    double std = Std(f, r);
                    if (std < MinAnchorStd) continue;
                    if (useEarlier && Ncc(f, earlier, r) < steady) continue;
                    scored.Add(new KeyValuePair<double, Rect>(std, r));
                }
            var chosen = new List<Rect>();
            foreach (var kv in scored.OrderByDescending(k => k.Key))
            {
                if (chosen.Any(c => Distance(c, kv.Value) < AnchorSpacing)) continue;
                chosen.Add(kv.Value);
                if (chosen.Count == 3) break;
            }
            return chosen;
        }

        static bool Near(Rect r, int x, int y)
        {
            double cx = r.X + r.Width / 2.0, cy = r.Y + r.Height / 2.0;
            return Math.Sqrt((cx - x) * (cx - x) + (cy - y) * (cy - y)) < KeepAway;
        }

        static double Distance(Rect a, Rect b)
        {
            double dx = (a.X + a.Width / 2.0) - (b.X + b.Width / 2.0), dy = (a.Y + a.Height / 2.0) - (b.Y + b.Height / 2.0);
            return Math.Sqrt(dx * dx + dy * dy);
        }

        static double Luma(Frame f, int x, int y) { var p = f.Px(x, y); return 0.299 * p.r + 0.587 * p.g + 0.114 * p.b; }

        public static double Std(Frame f, Rect r)
        {
            r = r.Intersect(f.Bounds);
            if (r.IsEmpty) return 0;
            double sum = 0, sq = 0; int n = 0;
            for (int y = r.Y; y < r.Y + r.Height; y += 2)
                for (int x = r.X; x < r.X + r.Width; x += 2) { double v = Luma(f, x, y); sum += v; sq += v * v; n++; }
            double mean = sum / n;
            return Math.Sqrt(Math.Max(0, sq / n - mean * mean));
        }

        /// <summary>Correlation of the same patch in two frames (1 = unchanged up to brightness).</summary>
        public static double Ncc(Frame a, Frame b, Rect r)
        {
            double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0; int n = 0;
            for (int y = r.Y; y < r.Y + r.Height; y += 2)
                for (int x = r.X; x < r.X + r.Width; x += 2)
                {
                    double va = Luma(a, x, y), vb = Luma(b, x, y);
                    sa += va; sb += vb; saa += va * va; sbb += vb * vb; sab += va * vb; n++;
                }
            if (n == 0) return 0;
            double cov = sab / n - (sa / n) * (sb / n), da = saa / n - (sa / n) * (sa / n), db = sbb / n - (sb / n) * (sb / n);
            return da <= 1e-6 || db <= 1e-6 ? 0 : cov / Math.Sqrt(da * db);
        }

        public static int[] Mean(Frame f, Rect r)
        {
            long sr = 0, sg = 0, sb = 0, n = 0;
            for (int y = r.Y; y < r.Y + r.Height; y++)
                for (int x = r.X; x < r.X + r.Width; x++) { var p = f.Px(x, y); sr += p.r; sg += p.g; sb += p.b; n++; }
            return n == 0 ? new[] { 0, 0, 0 } : new[] { (int)(sr / n), (int)(sg / n), (int)(sb / n) };
        }
    }
}
