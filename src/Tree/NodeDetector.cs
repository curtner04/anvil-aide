using System;
using System.Collections.Generic;
using AnvilAide.Vision;

namespace AnvilAide.Tree
{
    /// <summary>Measured facts about the tech tree screen (1080x1920 reference frame; see SCREENS.md "Tech tree page").</summary>
    public static class TreeGeometry
    {
        /// <summary>The scrolling viewport used for registration and node detection (y 190..1585).</summary>
        public static readonly Rect Viewport = new Rect(150, 190, 780, 1395);

        /// <summary>Full-width band of the viewport, used by the node detector (nodes can sit left of x=150 in other trees).</summary>
        public static readonly Rect NodeBand = new Rect(0, 190, 1080, 1395);

        /// <summary>The corridor x used for drags: an empty white strip between the nodes and the info button, so a drag never presses a node.</summary>
        public const int CorridorX = 930;

        /// <summary>A node is only tapped when its measured centre is inside this band.</summary>
        public const int SafeTop = 300, SafeBottom = 1450;

        /// <summary>
        /// At the very top or bottom of a tree a node cannot be scrolled into the safe band: on the real captures the first row sits at
        /// y 283/284 (31-tech-power-top.png, the Forge page 0 fixture) and the last row can sit near y 1500. A node whose whole ring is
        /// on screen (the detector requires y 252..1523) may be tapped there, but only when the tree really is at its end.
        /// </summary>
        public const int EdgeTop = 260, EdgeBottom = 1515;

        /// <summary>Distance between node rows in the Power tree (about 206 px).</summary>
        public const int RowPitch = 206;

        /// <summary>Outer radius of a node circle including its black outline.</summary>
        public const double NodeRadius = 61.5;

        /// <summary>The level label sits this far below the node centre (text rows cy+67..cy+97).</summary>
        public const int LabelOffsetY = 82;
    }

    /// <summary>The fill style of a node ring: it tells whether a node can be researched.</summary>
    public enum NodeStyle
    {
        Unknown,
        /// <summary>Brown fill: unlocked, still has levels to research (or is being researched).</summary>
        Brown,
        /// <summary>White fill with a grey rim: not unlocked yet (a prerequisite node has no level).</summary>
        Grey,
        /// <summary>Green fill: maxed ("Max").</summary>
        Green,
    }

    /// <summary>The dark bar under a node's label.</summary>
    public enum PillKind
    {
        None,
        /// <summary>Research in progress: the bar shows the remaining time.</summary>
        Timer,
        /// <summary>The bar says "Complete": the research is done and can be claimed.</summary>
        Complete,
    }

    /// <summary>A node circle found in a frame.</summary>
    public sealed class DetectedNode
    {
        /// <summary>Circle centre in frame coordinates.</summary>
        public int X, Y;
        /// <summary>Ring fit, 0..1 (1 = a perfect black ring).</summary>
        public double Score;
        public NodeStyle Style;
        /// <summary>True for the higher-tier style: an orange star over the icon.</summary>
        public bool Star;
        /// <summary>True when the red notification dot sits at the top right of the node (a finished research waits to be claimed).</summary>
        public bool Badge;
        public PillKind Pill;
        /// <summary>The dark bar below the label (empty when there is none); its text is the remaining time or "Complete".</summary>
        public Rect PillBox;
        /// <summary>The rectangle that holds the level label text.</summary>
        public Rect LabelBox;
        /// <summary>True when the whole label box lies inside the viewport, so the label could be read.</summary>
        public bool LabelVisible;
        /// <summary>The level label, when it was read (see <see cref="NodeDetector.Detect"/>).</summary>
        public LabelReading Label;

        public override string ToString()
        {
            return "(" + X + "," + Y + ") " + Style + (Star ? " star" : "") + (Badge ? " badge" : "") + (Pill != PillKind.None ? " " + Pill : "")
                + " " + (Label == null ? "?" : Label.ToString());
        }
    }

    /// <summary>
    /// Finds node circles in a tech tree frame. A node is a disc with a thick black outline (about 5 px at radius 56..61),
    /// so the search looks for rings of black pixels instead of assuming columns: every tree has different columns
    /// (Power x = 375/540/705, Forge about 340/540/740, Skills/Pets/Tech 375/540/705 plus wider rows).
    /// </summary>
    public static class NodeDetector
    {
        const int DarkLimit = 50;
        const int Step = 4;

        // Ring sample offsets, built once. Radii are measured: black outline 56.5..61.5, brown/green/grey rim 47..56.
        static readonly int[][] Mid = Ring(58.5, 72), Inner = Ring(57.0, 72), Outer = Ring(60.5, 72), Beyond = Ring(66.5, 72), Rim = Ring(52.0, 24);
        static readonly int[][] Axis = { new[] { -58, 0 }, new[] { 58, 0 }, new[] { 0, -58 }, new[] { 0, 58 } };

        static int[][] Ring(double radius, int count)
        {
            var offsets = new int[count][];
            for (int i = 0; i < count; i++)
            {
                double a = 2 * Math.PI * i / count;
                offsets[i] = new[] { (int)Math.Round(radius * Math.Cos(a)), (int)Math.Round(radius * Math.Sin(a)) };
            }
            return offsets;
        }

        /// <summary>
        /// Detects fully visible nodes inside <paramref name="viewport"/> (default: the tree band y 190..1585), top to bottom then left to right.
        /// With <paramref name="readLabels"/> each node's level label is read as well (<see cref="DetectedNode.Label"/>).
        /// </summary>
        public static List<DetectedNode> Detect(Frame frame, bool readLabels = true, Rect? viewport = null)
        {
            Rect view = (viewport ?? TreeGeometry.NodeBand).Intersect(frame.Bounds);
            var result = new List<DetectedNode>();
            if (view.IsEmpty) return result;

            int width = frame.Width;
            byte[] p = frame.Bgra;
            // The dark mask covers the whole frame width but only the viewport rows (indexed by absolute y for simplicity).
            var dark = new bool[frame.Width * frame.Height];
            for (int y = view.Y; y < view.Bottom; y++)
            {
                int i = (y * width + view.X) * 4;
                for (int x = view.X; x < view.Right; x++, i += 4)
                    dark[y * width + x] = ((p[i] * 29 + p[i + 1] * 150 + p[i + 2] * 77) >> 8) < DarkLimit;
            }

            int r = 62;   // keep the whole ring (and a pixel of margin) inside the viewport
            int minX = view.X + r, maxX = view.Right - r, minY = view.Y + r, maxY = view.Bottom - r;
            var found = new List<DetectedNode>();
            for (int cy = minY; cy <= maxY; cy += Step)
            {
                for (int cx = minX; cx <= maxX; cx += Step)
                {
                    bool axis = true;
                    for (int k = 0; k < 4 && axis; k++) axis = dark[(cy + Axis[k][1]) * width + cx + Axis[k][0]];
                    if (!axis) continue;
                    DetectedNode node = Refine(dark, width, view, cx, cy);
                    if (node != null) found.Add(node);
                }
            }

            // Non-maximum suppression: one node per 50 px neighbourhood, best ring first.
            found.Sort((a, b) => b.Score.CompareTo(a.Score));
            foreach (DetectedNode n in found)
            {
                bool near = false;
                foreach (DetectedNode k in result)
                    if (Math.Abs(k.X - n.X) < 50 && Math.Abs(k.Y - n.Y) < 50) { near = true; break; }
                if (!near) result.Add(n);
            }
            result.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));

            foreach (DetectedNode n in result)
            {
                Describe(frame, view, n);
                if (readLabels && n.LabelVisible) n.Label = LabelReader.ReadNode(frame, n.X, n.Y);
            }
            return result;
        }

        static DetectedNode Refine(bool[] dark, int width, Rect view, int cx0, int cy0)
        {
            double best = 0;
            int bx = 0, by = 0;
            for (int dy = -3; dy <= 3; dy++)
                for (int dx = -3; dx <= 3; dx++)
                {
                    int cx = cx0 + dx, cy = cy0 + dy;
                    if (cx - 62 < view.X || cx + 62 >= view.Right || cy - 62 < view.Y || cy + 62 >= view.Bottom) continue;
                    if (cx - 68 < 0 || cx + 68 >= width || cy - 68 < 0 || cy + 68 >= dark.Length / width) continue;
                    // The red "claim" badge (top right, angles 270..355 degrees) covers part of the ring: score the rest as well.
                    double full = RingScore(dark, width, cx, cy, false);
                    double s = full >= 0.93 ? full : (RingScore(dark, width, cx, cy, true) >= 0.97 ? full + 0.04 : 0);
                    if (s > best) { best = s; bx = cx; by = cy; }
                }
            if (best <= 0) return null;
            // A real node is surrounded by white: a big black blob has a dark ring at r=66 as well.
            int beyond = 0;
            for (int i = 0; i < Beyond.Length; i++) if (dark[(by + Beyond[i][1]) * width + bx + Beyond[i][0]]) beyond++;
            if (beyond > Beyond.Length * 0.3) return null;
            return new DetectedNode { X = bx, Y = by, Score = Math.Min(1, best) };
        }

        static double RingScore(bool[] dark, int width, int cx, int cy, bool skipBadgeSector)
        {
            int hits = 0, count = 0;
            for (int i = 0; i < Mid.Length; i++)
            {
                if (skipBadgeSector && i >= 54) continue;
                count += 3;
                if (dark[(cy + Mid[i][1]) * width + cx + Mid[i][0]]) hits++;
                if (dark[(cy + Inner[i][1]) * width + cx + Inner[i][0]]) hits++;
                if (dark[(cy + Outer[i][1]) * width + cx + Outer[i][0]]) hits++;
            }
            return (double)hits / count;
        }

        /// <summary>Fills in style, star, badge, pill and the label box of a detected node.</summary>
        static void Describe(Frame f, Rect view, DetectedNode n)
        {
            n.LabelBox = new Rect(n.X - LabelReader.BoxHalfWidth, n.Y + LabelReader.BoxTop, LabelReader.BoxHalfWidth * 2, LabelReader.BoxHeight);
            n.LabelVisible = n.LabelBox.Y >= view.Y && n.LabelBox.Bottom <= view.Bottom;

            // Rim colour at radius 52, averaged over 24 angles.
            int sr = 0, sg = 0, sb = 0;
            foreach (int[] o in Rim) { var px = f.Px(n.X + o[0], n.Y + o[1]); sr += px.r; sg += px.g; sb += px.b; }
            sr /= Rim.Length; sg /= Rim.Length; sb /= Rim.Length;
            if (sr > sg + 35 && sg >= sb) n.Style = NodeStyle.Brown;
            else if (sg > sr + 35 && sg > sb + 35) n.Style = NodeStyle.Green;
            else if (Math.Abs(sr - sg) < 24 && Math.Abs(sg - sb) < 24 && sg > 110) n.Style = NodeStyle.Grey;
            else n.Style = NodeStyle.Unknown;

            n.Star = Px.Count(f, new Rect(n.X - 50, n.Y - 50, 100, 100), (r, g, b) => r > 220 && g > 110 && g < 190 && b < 70) >= 60;
            n.Badge = Px.Count(f, new Rect(n.X + 28, n.Y - 60, 34, 34), (r, g, b) => r > 215 && g < 70 && b < 80) >= 50;

            Rect pillArea = new Rect(n.X - 100, n.Y + 98, 200, 36).Intersect(view);
            if (pillArea.Height >= 30)
            {
                int bar = Px.Count(f, pillArea, (r, g, b) => r >= 52 && r <= 70 && Math.Abs(r - g) <= 3 && Math.Abs(g - b) <= 3);
                if (bar >= 1200)
                {
                    n.Pill = n.Badge ? PillKind.Complete : PillKind.Timer;
                    int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
                    int greenMin = int.MaxValue, greenMax = int.MinValue;
                    for (int y = pillArea.Y; y < pillArea.Bottom; y++)
                        for (int x = pillArea.X; x < pillArea.Right; x++)
                        {
                            var px = f.Px(x, y);
                            if (px.r >= 52 && px.r <= 70 && Math.Abs(px.r - px.g) <= 3 && Math.Abs(px.g - px.b) <= 3)
                            { if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y; }
                            else if (px.g > 150 && px.r < 80 && px.b < 80) { if (x < greenMin) greenMin = x; if (x > greenMax) greenMax = x; }
                        }
                    n.PillBox = Rect.FromEdges(minX - 4, minY - 3, maxX + 5, maxY + 4);
                    // Fallback when the red badge is hidden: "Complete" is wider than any timer.
                    if (n.Pill == PillKind.Timer && greenMax - greenMin >= 104) n.Pill = PillKind.Complete;
                }
            }
        }
    }
}
