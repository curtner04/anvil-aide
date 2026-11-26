using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Tree;
using AnvilAide.Vision;

// Tech tree navigation tests (src\Tree): label reader, node detector, scroll tracker, tree map, navigator, research planner.
// The scroll tests run against FakeTreeView: the real Power tree, stitched from research\scroll\s00..s07, scrolled with the measured
// drag law (400 px / 2000 ms moves 473..496 px, 400 px / 600 ms moves 685..712 px) plus noise and glide.
public static partial class Tests
{
    // ------------------------------------------------------------------------------------------ fixtures

    static Frame TreeFrame(string relative)
    {
        return Frame.FromPng(Path.Combine(project, relative.Replace('/', Path.DirectorySeparatorChar)));
    }

    static Frame TreeFixture(string name)
    {
        return Frame.FromPng(Path.Combine(project, "research", "tree-fixtures", name));
    }

    /// <summary>Compact description of the nodes found in a frame: "x,y,Style[*],label" (label "?" when hidden or unreadable, * = star).</summary>
    static string[] DescribeNodes(Frame f)
    {
        return NodeDetector.Detect(f).Select(n => n.X + "," + n.Y + "," + n.Style + (n.Star ? "*" : "") + "," + (n.Label != null && n.Label.Valid ? n.Label.Text : "?")).ToArray();
    }

    /// <summary>Compares detected nodes with the expected ones (same count, each within 3 px, same style, star and label).</summary>
    static void CheckNodes(Frame f, string name, params string[] expected)
    {
        List<DetectedNode> found = NodeDetector.Detect(f);
        Equal(expected.Length, found.Count, name + ": node count");
        int ok = 0;
        foreach (string e in expected)
        {
            string[] p = e.Split(',');
            int x = int.Parse(p[0]), y = int.Parse(p[1]);
            DetectedNode n = found.FirstOrDefault(d => Math.Abs(d.X - x) <= 3 && Math.Abs(d.Y - y) <= 3);
            bool star = p[2].EndsWith("*");
            string style = p[2].TrimEnd('*');
            string text = n == null ? "-" : n.Label != null && n.Label.Valid ? n.Label.Text : "?";
            if (n != null && n.Style.ToString() == style && n.Star == star && text == p[3]) ok++;
            else Check(false, name + ": expected " + e + " but found " + (n == null ? "nothing" : n.X + "," + n.Y + "," + n.Style + (n.Star ? "*" : "") + "," + text));
        }
        Check(ok == expected.Length, name + ": all " + expected.Length + " nodes match (position, style, star, label)");
    }

    // ------------------------------------------------------------------------------------------ labels and detection

    [TestGroup("Tree labels and nodes")]
    static void TreeLabelTests()
    {
        // Tech tree page 31 (Power, scrolled): brown nodes are unlocked, grey ones locked; the two nodes at the bottom have their label cut off.
        Frame f31 = Capture("31-tech-power-top.png");
        CheckNodes(f31, "31",
            "375,284,Brown,1/5", "705,284,Brown,1/5", "375,490,Brown,1/5", "705,490,Brown,1/5", "375,695,Brown,1/5", "705,695,Brown,1/5",
            "375,901,Brown,1/5", "705,901,Brown,0/5", "540,1107,Grey,0/5", "540,1313,Grey,0/5", "375,1519,Grey*,?", "705,1518,Grey*,?");
        Frame f32 = Capture("32-tech-power-scroll1.png");
        CheckNodes(f32, "32",
            "540,343,Grey,0/5", "375,549,Grey*,0/5", "705,549,Grey*,0/5", "375,755,Grey*,0/5", "705,755,Grey*,0/5",
            "375,961,Grey*,0/5", "705,961,Grey*,0/5", "375,1167,Grey*,0/5", "705,1167,Grey*,0/5", "540,1373,Grey,0/5");

        // The eight scroll captures: green nodes say Max, brown ones n/5.
        CheckNodes(Frame.FromPng(Path.Combine(scroll, "s00.png")), "s00",
            "375,411,Green,Max", "705,411,Green,Max", "375,617,Green,Max", "705,617,Green,Max", "375,823,Green,Max", "705,823,Green,Max",
            "375,1029,Green,Max", "705,1029,Green,Max", "540,1235,Green,Max", "540,1441,Green,Max");
        CheckNodes(Frame.FromPng(Path.Combine(scroll, "s03.png")), "s03",
            "375,413,Green*,Max", "705,413,Green*,Max", "375,619,Green*,Max", "705,619,Green*,Max", "375,825,Green*,Max", "705,825,Green*,Max",
            "540,1031,Green,Max", "540,1237,Green,Max", "375,1443,Brown,1/5", "705,1443,Brown,2/5");
        CheckNodes(Frame.FromPng(Path.Combine(scroll, "s04.png")), "s04",
            "375,329,Green*,Max", "705,329,Green*,Max", "540,535,Green,Max", "540,741,Green,Max", "375,946,Brown,1/5", "705,946,Brown,2/5",
            "375,1152,Brown,2/5", "705,1152,Brown,2/5", "375,1358,Brown,2/5", "705,1358,Brown,2/5");
        CheckNodes(Frame.FromPng(Path.Combine(scroll, "s05.png")), "s05",
            "375,465,Brown,2/5", "705,465,Brown,2/5", "375,671,Brown,2/5", "705,671,Brown,2/5", "375,877,Brown,1/5", "705,877,Brown,1/5",
            "540,1082,Brown,2/5", "540,1288,Brown,1/5", "375,1494,Brown*,?", "705,1494,Brown*,?");
        CheckNodes(Frame.FromPng(Path.Combine(scroll, "s06.png")), "s06",
            "540,398,Brown,2/5", "540,604,Brown,1/5", "375,810,Brown*,3/5", "705,810,Brown*,1/5", "375,1016,Brown*,1/5", "705,1016,Brown*,3/5",
            "375,1222,Brown*,1/5", "705,1222,Brown*,1/5", "375,1428,Brown*,2/5", "705,1428,Brown*,1/5");
        CheckNodes(Frame.FromPng(Path.Combine(scroll, "s07.png")), "s07",
            "375,303,Brown*,1/5", "705,303,Brown*,3/5", "375,509,Brown*,1/5", "705,509,Brown*,1/5", "375,715,Brown*,2/5", "705,715,Brown*,1/5",
            "540,921,Brown,1/5", "540,1127,Green,Max", "375,1333,Brown,1/5", "705,1333,Brown,1/5");

        // Old captures of other trees: 0/1 and 4/5 exist only there. The Forge tree has a different column layout.
        CheckNodes(TreeFixture("fm-forge-page0.png"), "forge page 0",
            "540,283,Green,Max", "540,489,Brown,1/5", "540,695,Brown,1/5", "375,901,Brown*,1/5", "705,901,Brown,1/5", "375,1107,Brown,0/5",
            "705,1107,Brown,0/5", "540,1313,Grey*,0/5", "705,1518,Grey*,?", "375,1519,Grey,?");
        List<DetectedNode> forge1 = NodeDetector.Detect(TreeFixture("fm-forge-page1.png"));
        Check(forge1.Any(n => n.X == 540 || Math.Abs(n.X - 540) <= 2) && forge1.Any(n => n.Label != null && n.Label.Text == "0/1" && n.Label.Max == 1), "forge page 1 has a node reading 0/1 (max 1)");
        Check(forge1.Count(n => n.Label != null && n.Label.Valid && n.Label.Text == "0/5") >= 6, "forge page 1: the other labels read 0/5");
        List<DetectedNode> power4 = NodeDetector.Detect(TreeFixture("fm-power-4of5.png"));
        DetectedNode four = power4.FirstOrDefault(n => n.Label != null && n.Label.Text == "4/5");
        Check(four != null && four.Label.Level == 4 && four.Label.Max == 5 && !four.Label.IsMax && Math.Abs(four.X - 540) <= 2, "4/5 is read (fm-power-4of5.png)");

        // The SPT tree (coloured icons) is detected by the same ring search, without assuming columns.
        List<DetectedNode> spt = NodeDetector.Detect(TreeFixture("fm-spt-page.png"));
        Equal(10, spt.Count, "SPT page: ten nodes");
        Check(spt.Count(n => n.Label != null && n.Label.Valid && n.Label.Text == "0/5") == 8 && spt.All(n => n.Style == NodeStyle.Grey), "SPT page: eight readable 0/5 labels on grey nodes");

        // Pills: running research shows the dark timer bar, a finished one a red badge and the Complete bar.
        List<DetectedNode> researching = NodeDetector.Detect(TreeFixture("fm-power-researching.png"));
        DetectedNode run = researching.FirstOrDefault(n => n.Pill != PillKind.None);
        Check(run != null && run.Pill == PillKind.Timer && !run.Badge && run.PillBox.Width > 140 && run.PillBox.Width < 190 && Math.Abs(run.X - 375) <= 2 && run.Label.Text == "2/5", "running research: timer pill under the 2/5 node");
        Equal(1, researching.Count(n => n.Pill != PillKind.None), "running research: only one pill");
        List<DetectedNode> complete = NodeDetector.Detect(TreeFixture("fm-power-complete.png"));
        DetectedNode done = complete.FirstOrDefault(n => n.Pill != PillKind.None);
        Check(done != null && done.Pill == PillKind.Complete && done.Badge && Math.Abs(done.X - 540) <= 2 && done.Label.Text == "1/5", "finished research: Complete bar and red badge (the badge covers part of the ring, the node is still found)");
        Equal(1, complete.Count(n => n.Badge), "finished research: one badge");
        Check(NodeDetector.Detect(f31).All(n => n.Pill == PillKind.None && !n.Badge), "no pill or badge on the plain tree");

        // The panel's own level label uses the same glyphs (33: "0/5" under the icon; old fixture: "3/5").
        LabelReading panel = LabelReader.ReadPanel(Capture("33-tech-node-panel-locked.png"));
        Check(panel.Valid && panel.Text == "0/5" && panel.Level == 0 && panel.Max == 5, "panel level label reads 0/5 (33-tech-node-panel-locked.png)");
        LabelReading panel2 = LabelReader.ReadPanel(Frame.FromPng(Path.Combine(project, "research", "old-fm-fixtures", "tech-research-timer.png")));
        Check(panel2.Valid && panel2.Text == "3/5" && panel2.Level == 3, "panel level label reads 3/5 (old fixture tech-research-timer.png)");

        // Confidence is meaningful: clean reads are high, and a box with no text is unreadable instead of a guess.
        LabelReading clean = LabelReader.ReadNode(f31, 375, 284);
        Check(clean.Valid && clean.Confidence > 0.7, "a clean 1/5 label has confidence " + clean.Confidence.ToString("F2"));
        LabelReading blank = LabelReader.Read(f31, new Rect(850, 1000, 100, 37));
        Check(!blank.Valid && blank.Confidence == 0, "an empty box is unreadable");
        LabelReading cut = LabelReader.Read(f31, new Rect(325, 346, 52, 37));   // the right half ("5") is outside the box
        Check(!cut.Valid, "a label cut in half is unreadable, not misread (" + cut + ")");
        LabelReading junk =LabelReader.Read(f31, new Rect(300, 195, 100, 37));
        Check(!junk.Valid, "a box over a node outline is not read as a label");

        // Every glyph of every label in every capture must be recognised: no '?' in any valid-looking label.
        int labels = 0, bad = 0;
        foreach (Frame fr in new[] { f31, f32 }.Concat(Enumerable.Range(0, 8).Select(i => Frame.FromPng(Path.Combine(scroll, "s0" + i + ".png")))))
            foreach (DetectedNode n in NodeDetector.Detect(fr).Where(n => n.LabelVisible))
            {
                labels++;
                if (n.Label == null || !n.Label.Valid) bad++;
            }
        Check(labels >= 90 && bad == 0, "all " + labels + " visible labels in the Power captures are readable (" + bad + " not)");

        // Robustness: sub-pixel shifts of the same text (the labels sit at x = node centre, so positions vary) still read the same.
        int good = 0, tried = 0;
        foreach (int dx in new[] { -2, -1, 0, 1, 2 })
            foreach (int dy in new[] { -2, 0, 2 })
            {
                tried++;
                LabelReading r = LabelReader.ReadNode(f31, 375 + dx, 284 + dy);
                if (r.Valid && r.Text == "1/5") good++;
            }
        Check(good == tried, "1/5 is read at every +/-2 px offset of the centre guess (" + good + "/" + tried + ")");
    }

    // ------------------------------------------------------------------------------------------ the harness: stitched tree + fake view

    sealed class TreeCanvas
    {
        public Frame Chrome;       // a full frame: everything outside the scroll viewport (title band, tab bar) is static
        public Frame Canvas;       // 1080 x Height: the scrolled content, canvas row 0 = screen y 207 at offset 0
        public int Height;
        public int[] SourceOffsets;
    }

    const int ViewTop = 207, ViewHeight = 1379;   // the game clips the tree to screen y 207..1585
    static readonly int[] StitchShifts = { 473, 484, 482, 496, 688, 685, 712 };
    static TreeCanvas stitchedTree;

    static TreeCanvas Stitched()
    {
        if (stitchedTree != null) return stitchedTree;
        var frames = Enumerable.Range(0, 8).Select(i => Frame.FromPng(Path.Combine(scroll, "s0" + i + ".png"))).ToArray();
        var off = new int[8];
        for (int i = 1; i < 8; i++) off[i] = off[i - 1] + StitchShifts[i - 1];
        int height = off[7] + ViewHeight;
        var canvas = new Frame(1080, height);
        // Seam rows: where two neighbouring captures agree best (white gaps between node rows), nearest the middle of the overlap.
        var bound = new int[9];
        bound[8] = height;
        for (int k = 1; k < 8; k++)
        {
            int lo = off[k] + 250, hi = off[k - 1] + ViewHeight - 250;
            int best = (lo + hi) / 2; long bestCost = long.MaxValue;
            for (int c = lo; c <= hi; c++)
            {
                long cost = 0;
                int ya = c - off[k - 1] + ViewTop, yb = c - off[k] + ViewTop;
                for (int x = 0; x < 1080 && cost < bestCost; x++)
                {
                    var a = frames[k - 1].Px(x, ya); var b = frames[k].Px(x, yb);
                    cost += Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b);
                }
                cost = cost * 1000 + Math.Abs(c - (lo + hi) / 2);   // tie-break towards the middle
                if (cost < bestCost) { bestCost = cost; best = c; }
            }
            bound[k] = best;
        }
        for (int k = 0; k < 8; k++)
            for (int c = bound[k]; c < bound[k + 1]; c++)
                Buffer.BlockCopy(frames[k].Bgra, ((c - off[k] + ViewTop) * 1080) * 4, canvas.Bgra, c * 1080 * 4, 1080 * 4);
        stitchedTree = new TreeCanvas { Chrome = frames[0], Canvas = canvas, Height = height, SourceOffsets = off };
        return stitchedTree;
    }

    /// <summary>
    /// The tech tree screen as a device: renders 1080x1920 frames for any content offset (title band and tab bar static) and scrolls
    /// with the measured drag law: shift = drag * (0.986 + 1.13 * drag / ms) * SpeedFactor, plus noise, plus glide (captures right after
    /// a drag still show motion), clamped at the top and the bottom.
    /// </summary>
    sealed class FakeTreeView : ITreeDriver
    {
        readonly TreeCanvas tree;
        readonly Random rng;
        double position, target;
        int glide;

        public double SpeedFactor = 1.0;
        public double NoisePercent = 1.5;     // standard deviation of the shift, in percent
        public double NoisePixels = 3;        // plus a uniform +/- jitter
        public int GlideFrames = 0;           // captures after a drag that show the content still moving
        public int Captures, Drags;
        public readonly List<string> DragLog = new List<string>();
        public readonly List<int[]> Taps = new List<int[]>();
        public Func<Frame, Frame> FrameFilter;   // e.g. blank the screen

        public FakeTreeView(int seed, double startOffset = 0, TreeCanvas canvas = null) { tree = canvas ?? Stitched(); rng = new Random(seed); position = target = startOffset; }

        public int MaxOffset { get { return tree.Height - ViewHeight; } }
        public int TrueOffset { get { return (int)Math.Round(position); } }
        public void SetOffset(double offset) { position = target = Math.Max(0, Math.Min(MaxOffset, offset)); glide = 0; }

        public Frame RenderAt(int offset)
        {
            var f = new Frame(1080, 1920, (byte[])tree.Chrome.Bgra.Clone());
            offset = Math.Max(0, Math.Min(MaxOffset, offset));
            for (int y = ViewTop; y < ViewTop + ViewHeight; y++)
                Buffer.BlockCopy(tree.Canvas.Bgra, (offset + y - ViewTop) * 1080 * 4, f.Bgra, y * 1080 * 4, 1080 * 4);
            return f;
        }

        public Frame Capture()
        {
            Captures++;
            if (glide > 0)
            {
                position += (target - position) / (glide + 1);
                glide--;
                if (glide == 0) position = target;
            }
            Frame f = RenderAt(TrueOffset);
            return FrameFilter != null ? FrameFilter(f) : f;
        }

        double Gaussian() { double u = 1 - rng.NextDouble(), v = rng.NextDouble(); return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v); }

        public void Drag(int fromY, int toY, int ms)
        {
            Drags++;
            DragLog.Add(fromY + ">" + toY + " " + ms + "ms");
            int px = fromY - toY;   // finger up = content up = forward
            double law = ScrollCalibration.Prior(Math.Abs(px), ms) * Math.Sign(px) * SpeedFactor;
            double shift = law * (1 + Gaussian() * NoisePercent / 100) + (rng.NextDouble() * 2 - 1) * NoisePixels;
            target = Math.Max(0, Math.Min(MaxOffset, position + shift));
            glide = GlideFrames;
            if (glide == 0) position = target;
        }

        public void TapNode(int x, int y) { Taps.Add(new[] { x, y, TrueOffset }); }
    }

    static TreeMap truthMap;

    /// <summary>The real node map of the stitched tree: nodes detected at exact offsets (no scrolling noise) and merged.</summary>
    static TreeMap TruthMap()
    {
        if (truthMap == null) truthMap = TruthMapOf(null);
        return truthMap;
    }

    /// <summary>A copy of the stitched tree with rows cut from the top and/or bottom, so the first row sits higher and the last row lower.</summary>
    static TreeCanvas Trimmed(int top, int bottom)
    {
        TreeCanvas src = Stitched();
        int height = src.Height - top - bottom;
        var canvas = new Frame(1080, height);
        Buffer.BlockCopy(src.Canvas.Bgra, top * 1080 * 4, canvas.Bgra, 0, height * 1080 * 4);
        return new TreeCanvas { Chrome = src.Chrome, Canvas = canvas, Height = height, SourceOffsets = src.SourceOffsets };
    }

    static TreeMap TruthMapOf(TreeCanvas canvas)
    {
        var view = new FakeTreeView(1, 0, canvas);
        var obs = new List<NodeObservation>();
        for (int o = 0; ; o += 250)
        {
            int offset = Math.Min(o, view.MaxOffset);
            foreach (DetectedNode n in NodeDetector.Detect(view.RenderAt(offset)))
                obs.Add(new NodeObservation { X = n.X, Y = n.Y + offset, Style = n.Style, Star = n.Star, Badge = n.Badge, Pill = n.Pill, Label = n.Label, SeenUtc = new DateTime(2026, 11, 5) });
            if (offset == view.MaxOffset) break;
        }
        TreeMap built = TreeMap.Build("power", obs);
        built.MaxOffset = view.MaxOffset;
        return built;
    }

    static TreeNavigator NewNavigator(FakeTreeView view, ScrollCalibration calibration = null)
    {
        return new TreeNavigator(view, calibration, () => new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc));
    }

    // ------------------------------------------------------------------------------------------ harness checks and scroll tracking

    [TestGroup("Tree scrolling")]
    static void TreeScrollTests()
    {
        TreeCanvas tree = Stitched();
        Equal(4020 + ViewHeight, tree.Height, "stitched Power tree height is the last offset plus the viewport (" + tree.Height + ")");

        // The harness reproduces the captures: rendering at a source offset gives that capture back inside the viewport.
        var probe = new FakeTreeView(1);
        for (int k = 0; k < 8; k++)
        {
            Frame real = Frame.FromPng(Path.Combine(scroll, "s0" + k + ".png"));
            double err = Registration.ErrorAt(real, probe.RenderAt(tree.SourceOffsets[k]), TreeGeometry.Viewport, 0);
            Check(err < 0.6, "fake view at offset " + tree.SourceOffsets[k] + " reproduces s0" + k + " (error " + err.ToString("F2") + ")");
        }

        // The drag law: 400 px / 2000 ms gives 473..496 (measured), 400 px / 600 ms gives 685..712, and the ends clamp.
        var law = new FakeTreeView(2, 1000) { NoisePercent = 0, NoisePixels = 0 };
        law.Drag(1100, 700, 2000);
        Near(485, law.TrueOffset - 1000, 12, "400 px over 2000 ms moves about 485 px");
        law.SetOffset(1000);
        law.Drag(1100, 700, 600);
        Near(696, law.TrueOffset - 1000, 20, "400 px over 600 ms moves about 696 px");
        law.SetOffset(100);
        law.Drag(700, 1100, 2000);
        Equal(0, law.TrueOffset, "dragging towards the top clamps at 0");
        law.SetOffset(law.MaxOffset - 100);
        law.Drag(1100, 700, 2000);
        Equal(law.MaxOffset, law.TrueOffset, "dragging towards the bottom clamps at the end");

        // Calibration maths.
        var cal = new ScrollCalibration();
        Equal(485, cal.Predict(400, 2000), "prior prediction of 400 px / 2000 ms");
        Near(696, cal.Predict(400, 600), 3, "prior prediction of 400 px / 600 ms");
        foreach (int want in new[] { 200, 300, 485, 700 })
        {
            int px = cal.DragFor(want, 2000);
            Near(want, cal.Predict(px, 2000), 4, "DragFor(" + want + ") predicts " + want);
        }
        for (int i = 0; i < 6; i++) cal.Observe(400, 2000, 340 + i % 2);
        Near(0.70, cal.Scale, 0.02, "calibration scale learns the observed ratio");
        ScrollCalibration restored = ScrollCalibration.FromJson(cal.ToJson());
        Near(cal.Scale, restored.Scale, 1e-9, "calibration persists through JSON");
        Equal(cal.Ratios.Count, restored.Ratios.Count, "calibration history persists");
        Check(ScrollCalibration.FromJson("not json").Scale == 1.0 && ScrollCalibration.FromJson("{\"Scale\":99}").Scale == 1.0, "bad calibration JSON falls back to the prior");

        // Anchoring from many random starts, with noise and glide, always lands on exactly the top.
        var rnd = new Random(7);
        int worstDrags = 0, anchored = 0, trials = 0;
        var starts = new List<double> { 0, 1, 40, tree.Height - ViewHeight, tree.Height - ViewHeight - 30 };
        for (int i = 0; i < 10; i++) starts.Add(rnd.Next(0, tree.Height - ViewHeight + 1));
        foreach (double start in starts)
        {
            trials++;
            var view = new FakeTreeView(100 + trials, start) { GlideFrames = trials % 3 };
            var tracker = new ScrollTracker(view);
            bool ok = tracker.Anchor();
            if (ok && tracker.Known && tracker.Offset == 0 && view.TrueOffset == 0) anchored++;
            else Check(false, "anchor from offset " + start + " failed (true offset " + view.TrueOffset + ", " + tracker.DoubtReason + ")");
            worstDrags = Math.Max(worstDrags, view.Drags);
        }
        Equal(trials, anchored, "anchoring from " + trials + " different starts lands on offset 0 every time");
        Check(worstDrags <= 14, "anchoring needs at most 14 drags (worst " + worstDrags + ")");

        // Measured steps from the top to the bottom: the offset equals the true offset after every step, and the bottom is detected.
        foreach (double speed in new[] { 1.0, 0.7, 1.3, 0.85 })
        {
            var view = new FakeTreeView((int)(speed * 100), 800) { SpeedFactor = speed, GlideFrames = 2 };
            var tracker = new ScrollTracker(view);
            Check(tracker.Anchor(), "speed " + speed + ": anchor");
            int steps = 0, worst = 0;
            while (!tracker.AtBottom && steps < 30)
            {
                StepResult r = tracker.Step(400, 2000, true);
                steps++;
                if (!r.Measured) { Check(false, "speed " + speed + ": step " + steps + " not measured (" + r.Note + ")"); break; }
                worst = Math.Max(worst, Math.Abs(tracker.Offset - view.TrueOffset));
            }
            Check(tracker.AtBottom && Math.Abs(tracker.BottomOffset - view.MaxOffset) <= 2, "speed " + speed + ": bottom detected at " + tracker.BottomOffset + " (true " + view.MaxOffset + ") after " + steps + " steps");
            Check(worst <= 2, "speed " + speed + ": offset never differs from the true offset by more than 2 px (worst " + worst + ")");
            Near(speed, tracker.Calibration.Scale, 0.1, "speed " + speed + ": calibration scale converged to " + tracker.Calibration.Scale.ToString("F2"));
        }

        // Backwards: from the bottom up to the top again, measured, with the top detected.
        {
            var view = new FakeTreeView(55, 0) { GlideFrames = 1 };
            var tracker = new ScrollTracker(view);
            tracker.Anchor();
            while (!tracker.AtBottom) tracker.Step(400, 2000, true);
            int back = 0;
            while (tracker.Offset > 0 && back < 30)
            {
                StepResult r = tracker.Step(400, 2000, false);
                back++;
                if (!r.Measured) { Check(false, "backward step " + back + " not measured"); break; }
                if (Math.Abs(tracker.Offset - view.TrueOffset) > 2) { Check(false, "backward step " + back + " drifted: " + tracker.Offset + " vs " + view.TrueOffset); break; }
            }
            Equal(0, view.TrueOffset, "backward steps reach the top");
            Equal(0, tracker.Offset, "the tracker agrees it is at the top");
        }

        // Drags are safe: all inside the corridor's vertical range and never short.
        {
            var view = new FakeTreeView(66, 1500);
            var nav = NewNavigator(view);
            nav.Survey("power");
            bool inside = true, longEnough = true;
            foreach (string d in view.DragLog)
            {
                string[] p = d.Split(' ')[0].Split('>');
                int a = int.Parse(p[0]), b = int.Parse(p[1]);
                if (Math.Min(a, b) < 260 || Math.Max(a, b) > 1540) inside = false;
                if (Math.Abs(a - b) < 240) longEnough = false;
            }
            Check(inside && longEnough, "every drag stays inside y 260..1540 and is at least 240 px long (" + view.DragLog.Count + " drags)");
        }

        // A screen that cannot be measured (blank) is reported, never guessed.
        {
            var view = new FakeTreeView(77, 600) { FrameFilter = f => new Frame(1080, 1920) };
            var tracker = new ScrollTracker(view);
            Check(!tracker.Anchor() && !tracker.Known, "a blank screen cannot be anchored (reported, not guessed)");
            var step = tracker.Step(400, 2000, true);
            Check(!step.Measured && step.Note.Contains("unknown"), "stepping without a known position is refused");
        }

        // A drag that does not move the tree at all at the bottom is recognised as the end (second registration around 0).
        {
            var view = new FakeTreeView(88, 0) { NoisePercent = 0, NoisePixels = 0 };
            var tracker = new ScrollTracker(view);
            tracker.Anchor();
            while (!tracker.AtBottom) tracker.Step(400, 2000, true);
            StepResult again = tracker.Step(400, 2000, true);
            Check(again.Measured && again.Shift == 0 && again.HitEnd && tracker.AtBottom && Math.Abs(tracker.Offset - view.MaxOffset) <= 2, "a step at the very bottom measures 0 and keeps the bottom flag");
        }
    }

    // ------------------------------------------------------------------------------------------ survey and navigation

    [TestGroup("Tree navigation")]
    static void TreeNavigationTests()
    {
        TreeMap truth = TruthMap();
        Check(truth.Nodes.Count >= 34 && truth.Nodes.Count <= 44, "the stitched tree has a plausible node count (" + truth.Nodes.Count + ")");
        Check(truth.Nodes.All(n => n.Level >= 0 && n.Max > 0), "the truth map has every level");
        Check(truth.Nodes.Select(n => n.Id).Distinct().Count() == truth.Nodes.Count, "node ids are unique");
        Equal(3, truth.Nodes.Select(n => n.Col).Distinct().Count(), "three columns (x 375 / 540 / 705)");
        Check(truth.Nodes.Select(n => n.Row).Distinct().Count() >= 14, "at least 14 rows");

        // Survey with a noisy, gliding view from different starts: same nodes, positions within 3 px, same labels.
        foreach (int seed in new[] { 1, 2, 3 })
        {
            var view = new FakeTreeView(seed, seed * 1500) { GlideFrames = seed % 3, SpeedFactor = 0.9 + seed * 0.1 };
            var nav = NewNavigator(view);
            Stopwatch watch = Stopwatch.StartNew();
            SurveyResult s = nav.Survey("power");
            Check(s.Success, "survey " + seed + " succeeds (" + s.Error + ")");
            if (!s.Success) continue;
            Equal(truth.Nodes.Count, s.Map.Nodes.Count, "survey " + seed + " finds every node (" + s.Map.Nodes.Count + ")");
            int matched = 0, worst = 0;
            foreach (TreeNode n in s.Map.Nodes)
            {
                TreeNode t = truth.Nodes.FirstOrDefault(x => Math.Abs(x.X - n.X) <= 4 && Math.Abs(x.Y - n.Y) <= 4);
                if (t == null) continue;
                worst = Math.Max(worst, Math.Max(Math.Abs(t.X - n.X), Math.Abs(t.Y - n.Y)));
                if (t.Level == n.Level && t.Max == n.Max && t.IsMax == n.IsMax && t.Locked == n.Locked && t.Star == n.Star && t.Id == n.Id) matched++;
            }
            Equal(truth.Nodes.Count, matched, "survey " + seed + ": position (worst " + worst + " px), id, level, max, lock and star all equal the truth");
            Equal(0, s.UnreadLabels, "survey " + seed + ": no unread labels");
            Near(view.MaxOffset, s.Map.MaxOffset, 3, "survey " + seed + ": bottom offset");
            Check(s.Steps >= 6 && s.Steps <= 18, "survey " + seed + " used " + s.Steps + " steps in " + watch.ElapsedMilliseconds + " ms");
        }

        // The map persists through JSON and ids survive a re-survey.
        {
            var view = new FakeTreeView(4, 3000);
            var nav = NewNavigator(view);
            SurveyResult first = nav.Survey("power");
            first.Map.Find(first.Map.Nodes[5].Id).Name = "Belt Level Up III";
            TreeMap restored = TreeMap.FromJson(first.Map.ToJson());
            Check(restored != null && restored.Nodes.Count == first.Map.Nodes.Count && restored.Find(first.Map.Nodes[5].Id).Name == "Belt Level Up III" && restored.Tree == "power", "the map persists through JSON including node names");
            Equal(first.Map.Nodes[3].X, restored.Nodes[3].X, "persisted positions are exact");
            Check(TreeMap.FromJson("garbage") == null && TreeMap.FromJson("{}") != null && TreeMap.FromJson("{}").Nodes.Count == 0, "bad map JSON gives null, an empty object an empty map");
            SurveyResult second = NewNavigator(new FakeTreeView(5, 100)).Survey("power", restored);
            bool sameIds = second.Success && second.Map.Nodes.Count == restored.Nodes.Count && second.Map.Nodes.All(n => restored.Find(n.Id) != null && Math.Abs(restored.Find(n.Id).Y - n.Y) <= 4);
            Check(sameIds, "re-surveying with the previous map keeps every node id");
            Equal("Belt Level Up III", second.Success ? second.Map.Find(first.Map.Nodes[5].Id).Name : "", "learned node names survive a re-survey");
        }

        // GoToNode: every node, from random starts, reaches the right node with a measured point inside the safe band.
        var rnd = new Random(11);
        var map = truth;
        int checks = 0, wrong = 0, maxSteps = 0;
        foreach (TreeNode target in map.Nodes.Where((n, index) => index % 3 == 0))
        {
            var view = new FakeTreeView(1000 + checks, rnd.Next(0, map.MaxOffset + 1)) { GlideFrames = checks % 3, SpeedFactor = 0.85 + (checks % 5) * 0.08 };
            var nav = NewNavigator(view);
            NodeTarget t = nav.GoToNode(map, target.Id);
            checks++;
            if (!t.Success) { Check(false, "GoToNode " + target.Id + " failed: " + t.Reason); wrong++; continue; }
            int trueScreenY = target.Y - view.TrueOffset;
            bool right = Math.Abs(t.X - target.X) <= 3 && Math.Abs(t.Y - trueScreenY) <= 3 && t.Y >= TreeGeometry.SafeTop && t.Y <= TreeGeometry.SafeBottom
                && Math.Abs(nav.Tracker.Offset - view.TrueOffset) <= 3;
            if (!right) { Check(false, "GoToNode " + target.Id + " measured (" + t.X + "," + t.Y + ") but the node is at (" + target.X + "," + trueScreenY + "), offset " + nav.Tracker.Offset + " vs " + view.TrueOffset); wrong++; }
            maxSteps = Math.Max(maxSteps, view.Drags);
        }
        Equal(0, wrong, "GoToNode reached " + checks + " nodes (every third) from random starts, each exactly (most drags used: " + maxSteps + ")");

        // Tapping goes through the verified target only, inside the safe band.
        {
            var view = new FakeTreeView(21, 2500);
            var nav = NewNavigator(view);
            NodeTarget t = nav.GoToNode(map, map.Nodes[10].Id);
            Check(t.Success && nav.Tap(t) && view.Taps.Count == 1 && view.Taps[0][0] == t.X && view.Taps[0][1] == t.Y, "Tap sends the measured point");
            Check(nav.Tracker.Known && nav.Tracker.Frame == null, "after a tap the scroll position is kept but the cached screen is dropped");
            Check(!nav.Tap(new NodeTarget { Success = true, X = 540, Y = 200 }) && !nav.Tap(new NodeTarget { Success = true, X = 540, Y = 1500 }) && !nav.Tap(new NodeTarget { Success = false, X = 540, Y = 800 }) && !nav.Tap(null) && view.Taps.Count == 1, "Tap refuses points outside the safe band and failed targets");
            NodeTarget missing = nav.GoToNode(map, "power:99:9");
            Check(!missing.Success && missing.Reason.Contains("not in the map"), "an unknown node id fails cleanly");
        }

        // Long session: one navigator, every node in shuffled order and then random ones, a tap now and then, zero drift all the way.
        // AA_TREE_STRESS=<n> multiplies the session length (and uses rougher scrolling) for a deeper local run.
        {
            int stress = 1;
            int.TryParse(Environment.GetEnvironmentVariable("AA_TREE_STRESS"), out stress);
            stress = Math.Max(1, stress);
            var view = new FakeTreeView(31, 2000) { GlideFrames = 1, NoisePercent = stress > 1 ? 3 : 2, NoisePixels = stress > 1 ? 8 : 4 };
            var nav = NewNavigator(view);
            int failures = 0, worstDrift = 0, visits = 0;
            var order = map.Nodes.OrderBy(n => rnd.Next()).ToList();
            for (int i = 0; i < 40 * stress; i++) order.Add(map.Nodes[rnd.Next(map.Nodes.Count)]);
            for (int i = 0; i < order.Count; i++)
            {
                TreeNode target = order[i];
                NodeTarget t = nav.GoToNode(map, target.Id);
                visits++;
                if (!t.Success) { failures++; Check(false, "long session visit " + i + " to " + target.Id + " failed: " + t.Reason); continue; }
                int trueY = target.Y - view.TrueOffset;
                worstDrift = Math.Max(worstDrift, Math.Max(Math.Abs(t.Y - trueY), Math.Abs(nav.Tracker.Offset - view.TrueOffset)));
                if (i % 7 == 3) nav.Tap(t);   // the panel would open; the tracker must look at the screen again
            }
            Equal(0, failures, "long session: all " + visits + " visits succeeded");
            Check(worstDrift <= 3, "long session: worst difference between the tracker and the real offset is " + worstDrift + " px");
        }

        // A tree that changed under the tracker (levels changed, someone scrolled): detected, never mistaken for the old map.
        {
            var view = new FakeTreeView(41, 2000);
            var nav = NewNavigator(view);
            Check(nav.GoToNode(map, map.Nodes[12].Id).Success, "position established");
            view.SetOffset(view.TrueOffset + 257);   // somebody else scrolled
            NodeTarget again = nav.GoToNode(map, map.Nodes[20].Id);
            int ty = map.Nodes[20].Y - view.TrueOffset;
            Check(again.Success && Math.Abs(again.Y - ty) <= 3, "after a foreign scroll the navigator recovers and still finds the node exactly (re-anchors when the map does not fit)");
        }

        // UpdateVisible reads levels back into the map.
        {
            var view = new FakeTreeView(51, 0);
            var nav = NewNavigator(view);
            TreeMap copy = TreeMap.FromJson(map.ToJson());
            // Two levels changed since the survey (a research finished): navigation still works and UpdateVisible reads them back.
            copy.Nodes[3].Level = (copy.Nodes[3].Level + 1) % 5; copy.Nodes[4].Level = (copy.Nodes[4].Level + 2) % 5;
            copy.Nodes[3].IsMax = copy.Nodes[4].IsMax = false;
            NodeTarget t = nav.GoToNode(copy, copy.Nodes[8].Id);
            Check(t.Success, "navigation tolerates a couple of stale levels (" + t.Reason + ")");
            int updated = nav.UpdateVisible(copy);
            int right = copy.Nodes.Count(n => truth.Find(n.Id).Level == n.Level);
            Check(updated >= 8 && right == copy.Nodes.Count, "UpdateVisible refreshed " + updated + " on-screen nodes from the labels (" + right + " of " + copy.Nodes.Count + " now equal the truth)");

            // A map that is wrong everywhere is refused, not trusted: the verification sees the levels disagree.
            TreeMap stale = TreeMap.FromJson(map.ToJson());
            foreach (TreeNode n in stale.Nodes) n.Level = (n.Level + 2) % 5;
            NodeTarget refused = NewNavigator(new FakeTreeView(52, 700)).GoToNode(stale, stale.Nodes[9].Id);
            Check(!refused.Success && refused.Reason.Length > 0, "a map whose levels are all wrong is refused (" + refused.Reason + ")");
        }
    }


    // ------------------------------------------------------------------------------------------ planner

    static TreeNode PNode(int row, int col, int level, int max = 5, bool locked = false, bool isMax = false)
    {
        return new TreeNode { Id = "t:" + row + ":" + col, Row = row, Col = col, X = 375 + col * 165, Y = 400 + row * 206, Level = level, Max = max, Locked = locked, IsMax = isMax || level >= max };
    }

    static TreeMap PMap(params TreeNode[] nodes)
    {
        // Shuffle the stored order: the planner must use tree order, not list order.
        return new TreeMap { Tree = "t", Nodes = nodes.Reverse().ToList() };
    }

    /// <summary>The planner's rules written the plain way, for the random comparison.</summary>
    static string ReferencePick(TreeMap map, ResearchMode mode, string focus, ISet<string> exclude)
    {
        var all = map.Nodes.OrderBy(n => n.Row).ThenBy(n => n.Col).ToList();
        if (mode == ResearchMode.FocusNode)
        {
            var f = all.FirstOrDefault(n => n.Id == focus);
            if (f == null) return "missing";
            if (f.Level >= f.Max) return "focus-maxed";
            if (f.Locked) return "focus-locked";
            if (exclude.Contains(f.Id)) return "none";
            return f.Id;
        }
        var open = all.Where(n => n.Level < n.Max && !n.Locked && !exclude.Contains(n.Id)).ToList();
        if (all.All(n => n.Level >= n.Max)) return "complete";
        if (open.Count == 0) return "none";
        if (mode == ResearchMode.FirstAvailable) return open[0].Id;
        int low = open.Min(n => n.Level);
        return open.First(n => n.Level == low).Id;
    }

    static string PlanKey(PlanResult r)
    {
        switch (r.Status)
        {
            case PlanStatus.Pick: return r.Node.Id;
            case PlanStatus.TreeComplete: return "complete";
            case PlanStatus.FocusMaxed: return "focus-maxed";
            case PlanStatus.FocusLocked: return "focus-locked";
            case PlanStatus.FocusMissing: return "missing";
            case PlanStatus.NothingAvailable: return "none";
            default: return r.Status.ToString();
        }
    }

    [TestGroup("Tree planner")]
    static void TreePlannerTests()
    {
        // Level sweep: every node reaches 1/5 before any reaches 2/5, in tree order.
        TreeMap sweep = PMap(PNode(0, 0, 0), PNode(0, 1, 0), PNode(1, 0, 0), PNode(1, 1, 0), PNode(2, 1, 0));
        var done = new List<string>();
        for (int i = 0; i < 5 * 5; i++)
        {
            PlanResult r = ResearchPlanner.Next(sweep, ResearchMode.LevelSweep);
            Check(r.Status == PlanStatus.Pick, "sweep step " + i + " picks a node");
            done.Add(r.Node.Id + "@" + r.Node.Level);
            r.Node.Level++;
            if (r.Node.Level >= r.Node.Max) r.Node.IsMax = true;
        }
        Equal("t:0:0@0 t:0:1@0 t:1:0@0 t:1:1@0 t:2:1@0 t:0:0@1 t:0:1@1 t:1:0@1 t:1:1@1 t:2:1@1 t:0:0@2 t:0:1@2 t:1:0@2 t:1:1@2 t:2:1@2 t:0:0@3 t:0:1@3 t:1:0@3 t:1:1@3 t:2:1@3 t:0:0@4 t:0:1@4 t:1:0@4 t:1:1@4 t:2:1@4", string.Join(" ", done), "level sweep order: 0/5 for all, then 1/5 for all, and so on");
        Equal(PlanStatus.TreeComplete, ResearchPlanner.Next(sweep, ResearchMode.LevelSweep).Status, "a fully maxed tree is complete");
        Equal(PlanStatus.TreeComplete, ResearchPlanner.Next(sweep, ResearchMode.FirstAvailable).Status, "complete in first-available mode too");

        // Sweep with lower levels further down: the lowest level wins, ties go to the first in tree order.
        TreeMap uneven = PMap(PNode(0, 0, 2), PNode(0, 1, 1), PNode(1, 0, 1), PNode(1, 1, 3), PNode(2, 0, 4));
        Equal("t:0:1", ResearchPlanner.Next(uneven, ResearchMode.LevelSweep).Node.Id, "sweep picks the first node at the lowest level (1)");
        Equal(1, ResearchPlanner.Next(uneven, ResearchMode.LevelSweep).SweepLevel, "sweep reports the level it works on");
        Equal("t:0:0", ResearchPlanner.Next(uneven, ResearchMode.FirstAvailable).Node.Id, "first available ignores levels");

        // Locked nodes are never picked, but they join the sweep the moment they unlock.
        TreeMap locks = PMap(PNode(0, 0, 1), PNode(1, 0, 0, locked: true), PNode(1, 1, 1), PNode(2, 0, 0, locked: true));
        Equal("t:0:0", ResearchPlanner.Next(locks, ResearchMode.LevelSweep).Node.Id, "sweep skips locked level-0 nodes");
        locks.Find("t:1:0").Locked = false;
        Equal("t:1:0", ResearchPlanner.Next(locks, ResearchMode.LevelSweep).Node.Id, "an unlocked node at level 0 is researched before anything reaches 2/5");
        TreeMap onlyLocked = PMap(PNode(0, 0, 5), PNode(1, 0, 0, locked: true));
        PlanResult stuck = ResearchPlanner.Next(onlyLocked, ResearchMode.LevelSweep);
        Check(stuck.Status == PlanStatus.NothingAvailable && stuck.Node == null, "only locked nodes left: nothing available (not complete)");
        Equal(PlanStatus.NothingAvailable, ResearchPlanner.Next(onlyLocked, ResearchMode.FirstAvailable).Status, "the same in first-available mode");

        // First available: top to bottom, left to right; skips maxed and locked nodes.
        TreeMap first = PMap(PNode(0, 0, 5), PNode(0, 1, 5), PNode(1, 0, 2, locked: true), PNode(1, 1, 0), PNode(2, 0, 0));
        Equal("t:1:1", ResearchPlanner.Next(first, ResearchMode.FirstAvailable).Node.Id, "first available skips maxed and locked nodes");
        Equal("t:2:0", ResearchPlanner.Next(first, ResearchMode.FirstAvailable, null, new HashSet<string> { "t:1:1" }).Node.Id, "an excluded node is skipped");

        // Focus: the node until maxed; maxed, locked and missing are reported.
        TreeMap focus = PMap(PNode(0, 0, 0), PNode(1, 0, 4), PNode(2, 0, 5), PNode(3, 0, 0, locked: true));
        Equal("t:1:0", ResearchPlanner.Next(focus, ResearchMode.FocusNode, "t:1:0").Node.Id, "focus picks the focus node while it can be upgraded");
        focus.Find("t:1:0").Level = 5;
        PlanResult maxed = ResearchPlanner.Next(focus, ResearchMode.FocusNode, "t:1:0");
        Check(maxed.Status == PlanStatus.FocusMaxed && maxed.Reason.Contains("Focus node maxed - pick another"), "focus node maxed is reported with the agreed message");
        Equal(PlanStatus.FocusMaxed, ResearchPlanner.Next(focus, ResearchMode.FocusNode, "t:2:0").Status, "a green Max node counts as maxed");
        Equal(PlanStatus.FocusLocked, ResearchPlanner.Next(focus, ResearchMode.FocusNode, "t:3:0").Status, "a locked focus node is reported, not picked");
        Equal(PlanStatus.FocusMissing, ResearchPlanner.Next(focus, ResearchMode.FocusNode, "t:9:9").Status, "an unknown focus id is reported");
        Equal(PlanStatus.FocusMissing, ResearchPlanner.Next(focus, ResearchMode.FocusNode, null).Status, "no focus chosen is reported");

        // Unreadable levels: a sweep refuses to guess; first-available only needs the first node.
        TreeMap unreadable = PMap(PNode(0, 0, 1), PNode(0, 1, -1), PNode(1, 0, 0));
        Equal(PlanStatus.NeedsRescan, ResearchPlanner.Next(unreadable, ResearchMode.LevelSweep).Status, "a sweep with an unreadable level asks for a rescan");
        Equal("t:0:0", ResearchPlanner.Next(unreadable, ResearchMode.FirstAvailable).Node.Id, "first available can still pick a readable first node");
        Equal(PlanStatus.NeedsRescan, ResearchPlanner.Next(null, ResearchMode.LevelSweep).Status, "no map: rescan");
        TreeMap unreadableFirst = PMap(PNode(0, 0, -1), PNode(1, 0, 0));
        Equal(PlanStatus.NeedsRescan, ResearchPlanner.Next(unreadableFirst, ResearchMode.FirstAvailable).Status, "first available with an unreadable first node asks for a rescan");

        // Claim and running research take precedence.
        TreeMap claim = PMap(PNode(0, 0, 1), PNode(1, 0, 0));
        claim.Find("t:1:0").Complete = true;
        PlanResult c = ResearchPlanner.Next(claim, ResearchMode.LevelSweep);
        Check(c.Status == PlanStatus.ClaimFirst && c.Node.Id == "t:1:0", "a finished research is claimed first");
        claim.Find("t:1:0").Complete = false; claim.Find("t:0:0").Researching = true;
        Check(ResearchPlanner.Next(claim, ResearchMode.FirstAvailable).Status == PlanStatus.InProgress, "a running research blocks a new pick");

        // Different maximums (a node with max 1), and a green node without a printed maximum.
        TreeMap mixed = PMap(PNode(0, 0, 1, max: 1), PNode(1, 0, 0, max: 1), PNode(1, 1, 2));
        Equal("t:1:0", ResearchPlanner.Next(mixed, ResearchMode.LevelSweep).Node.Id, "a 1/1 node is maxed, a 0/1 node is open");

        // Random maps against a plain reference implementation, every mode.
        var rnd = new Random(2026);
        int compared = 0;
        for (int round = 0; round < 3000; round++)
        {
            int rows = rnd.Next(1, 8), count = 0;
            var nodes = new List<TreeNode>();
            for (int r = 0; r < rows; r++)
                for (int col = 0; col < 3; col++)
                {
                    if (rnd.Next(3) == 0) continue;
                    int max = rnd.Next(8) == 0 ? 1 : 5;
                    nodes.Add(PNode(r, col, rnd.Next(0, max + 1), max, locked: rnd.Next(4) == 0));
                    count++;
                }
            if (count == 0) continue;
            TreeMap map = PMap(nodes.ToArray());
            var exclude = new HashSet<string>();
            if (rnd.Next(4) == 0) exclude.Add(nodes[rnd.Next(nodes.Count)].Id);
            string focusId = rnd.Next(5) == 0 ? "t:9:9" : nodes[rnd.Next(nodes.Count)].Id;
            foreach (ResearchMode mode in new[] { ResearchMode.LevelSweep, ResearchMode.FirstAvailable, ResearchMode.FocusNode })
            {
                string expected = ReferencePick(map, mode, focusId, exclude);
                string actual = PlanKey(ResearchPlanner.Next(map, mode, focusId, exclude));
                compared++;
                if (expected != actual) Check(false, "random map " + round + " " + mode + ": expected " + expected + " but the planner said " + actual);
            }
        }
        Check(compared > 6000, "the planner agrees with the reference rules on " + compared + " random picks");

        // Sweeping a random map to the end never lets a node get ahead: the level of the picked node never drops below the lowest open one.
        for (int round = 0; round < 200; round++)
        {
            var nodes = new List<TreeNode>();
            for (int r = 0; r < 5; r++) for (int col = 0; col < 2; col++) nodes.Add(PNode(r, col, rnd.Next(0, 3), 5, locked: false));
            TreeMap map = PMap(nodes.ToArray());
            int lastLevel = -1; bool monotone = true; int guard = 0;
            while (guard++ < 200)
            {
                PlanResult r = ResearchPlanner.Next(map, ResearchMode.LevelSweep);
                if (r.Status != PlanStatus.Pick) break;
                if (r.Node.Level < lastLevel) monotone = false;
                lastLevel = r.Node.Level;
                r.Node.Level++;
                r.Node.IsMax = r.Node.Level >= r.Node.Max;
            }
            Check(monotone && map.Nodes.All(n => n.Level == 5), "sweep " + round + " is monotone and ends with every node maxed");
        }
    }

    // ------------------------------------------------------------------------------------------ map building

    [TestGroup("Tree map")]
    static void TreeMapTests()
    {
        // Observations of one node from several frames merge; rows and columns are clustered; Max nodes take the tree's maximum.
        var seen = new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc);
        Func<int, int, string, NodeStyle, bool, int, NodeObservation> obs = (x, y, text, style, star, minutes) =>
        {
            LabelReading label = null;
            if (text != null)
            {
                label = new LabelReading { Text = text, Valid = true, Confidence = 0.9 };
                if (text == "Max") label.IsMax = true;
                else { label.Level = text[0] - '0'; label.Max = text[2] - '0'; label.IsMax = label.Level == label.Max; }
            }
            return new NodeObservation { X = x, Y = y, Style = style, Star = star, Label = label, SeenUtc = seen.AddMinutes(minutes) };
        };
        var list = new List<NodeObservation>
        {
            obs(375, 400, "1/5", NodeStyle.Brown, false, 0), obs(377, 404, "2/5", NodeStyle.Brown, false, 5),   // the same node, seen twice: the newer reading wins
            obs(705, 402, "0/5", NodeStyle.Brown, false, 0),
            obs(375, 608, "Max", NodeStyle.Green, false, 0),
            obs(540, 815, null, NodeStyle.Grey, true, 0),                                                     // label never read
            obs(540, 1021, "0/1", NodeStyle.Grey, false, 0),
        };
        TreeMap map = TreeMap.Build("power", list);
        Equal(5, map.Nodes.Count, "five distinct nodes");
        TreeNode a = map.Nodes.First(n => n.Row == 0 && n.Col == 0);
        Check(a.Id == "power:0:0" && a.Level == 2 && a.Max == 5 && !a.IsMax && !a.Locked && a.X == 376 && a.Y == 402, "merged node: id, newer level (2/5), averaged position");
        TreeNode green = map.Nodes.First(n => n.Row == 1);
        Check(green.IsMax && green.Level == 5 && green.Max == 5, "a Max label takes the tree's usual maximum (5)");
        TreeNode unread = map.Nodes.First(n => n.Row == 2);
        Check(unread.Level == -1 && unread.LevelUnknown && unread.Locked && unread.Star, "an unread label leaves the level unknown (-1); a grey ring means locked");
        TreeNode one = map.Nodes.First(n => n.Row == 3);
        Check(one.Max == 1 && one.Level == 0 && !one.Maxed && one.Locked, "0/1 keeps its own maximum");
        Equal(3, map.Nodes.Select(n => n.Col).Distinct().Count(), "375/705/540 become three columns");
        Check(map.InOrder().Select(n => n.Id).SequenceEqual(new[] { "power:0:0", "power:0:2", "power:1:0", "power:2:1", "power:3:1" }), "tree order is row then column: " + string.Join(" ", map.InOrder().Select(n => n.Id)));

        // Ids are stable: a re-survey where the first row moved by a few pixels and a new node appeared keeps old ids and names.
        a.Name = "Sword Level Up I";
        var second = new List<NodeObservation>
        {
            obs(375, 408, "3/5", NodeStyle.Brown, false, 60), obs(705, 399, "0/5", NodeStyle.Brown, false, 60), obs(375, 612, "Max", NodeStyle.Green, false, 60),
            obs(540, 818, "0/5", NodeStyle.Grey, true, 60), obs(540, 1019, "0/1", NodeStyle.Grey, false, 60), obs(540, 400, "0/5", NodeStyle.Grey, false, 60),
        };
        TreeMap again = TreeMap.Build("power", second, map);
        Check(again.Find("power:0:0") != null && again.Find("power:0:0").Name == "Sword Level Up I" && again.Find("power:0:0").Level == 3, "a re-survey keeps ids and names and takes the new level");
        Equal(6, again.Nodes.Count, "the new node is added");
        Equal(6, again.Nodes.Select(n => n.Id).Distinct().Count(), "ids stay unique (the new node at row 0 col 1 does not steal an id)");
        Check(again.Find("power:0:1") != null && again.Find("power:0:1").Y == 400, "the new node gets the id its place implies when it is free");

        // Locked nodes remember why when the survey keeps a lock note.
        map.Find("power:2:1").LockNote = "Requires Ring Level Up I";
        TreeMap noted = TreeMap.Build("power", second, map);
        Equal("Requires Ring Level Up I", noted.Find("power:2:1").LockNote, "lock notes survive a re-survey while the node stays locked");

        // Empty and degenerate input.
        Equal(0, TreeMap.Build("x", new NodeObservation[0]).Nodes.Count, "no observations give an empty map");
        Check(TreeMap.MakeId("forge", 3, 2) == "forge:3:2", "ids look like tree:row:col");
    }

    // ------------------------------------------------------------------------------------------ review: unusual devices

    [TestGroup("Tree devices")]
    static void TreeDeviceTests()
    {
        // A device that scrolls far less or far more than the owner's BlueStacks (a different DPI / touch slop / frame pacing), rough noise, glide:
        // the survey still builds the right map and navigation stays exact.
        TreeMap truth = TruthMap();
        foreach (double speed in new[] { 0.5, 0.65, 1.5, 1.9 })
        {
            var view = new FakeTreeView((int)(speed * 1000), 1700) { SpeedFactor = speed, NoisePercent = 4, NoisePixels = 6, GlideFrames = 2 };
            var nav = NewNavigator(view);
            SurveyResult s = nav.Survey("power");
            bool same = s.Success && s.Map.Nodes.Count == truth.Nodes.Count
                && s.Map.Nodes.All(n => { TreeNode t = truth.Nodes.FirstOrDefault(x => Math.Abs(x.X - n.X) <= 4 && Math.Abs(x.Y - n.Y) <= 4); return t != null && t.Id == n.Id && t.Level == n.Level && t.Max == n.Max; });
            Check(same, "speed " + speed + ": the survey builds the exact map (" + (s.Success ? s.Map.Nodes.Count + " nodes" : s.Error) + ")");
            if (!s.Success) continue;
            int bad = 0;
            var rnd = new Random((int)(speed * 100));
            for (int i = 0; i < 25; i++)
            {
                TreeNode target = truth.Nodes[rnd.Next(truth.Nodes.Count)];
                NodeTarget t = nav.GoToNode(truth, target.Id);
                if (!t.Success || Math.Abs(t.Y - (target.Y - view.TrueOffset)) > 3 || Math.Abs(t.X - target.X) > 3) { bad++; Check(false, "speed " + speed + ": visit " + i + " to " + target.Id + " " + (t.Success ? "measured the wrong place" : t.Reason)); }
            }
            Equal(0, bad, "speed " + speed + ": 25 random visits are exact (calibration scale " + nav.Tracker.Calibration.Scale.ToString("F2") + ")");
        }
    }

    /// <summary>The stitched tree repeated <paramref name="copies"/> times: the real Power tree has 60 layers (about 12,400 px), the capture series only 5,400.</summary>
    static TreeCanvas Repeated(int copies)
    {
        TreeCanvas src = Stitched();
        int height = src.Height * copies;
        var canvas = new Frame(1080, height);
        for (int k = 0; k < copies; k++) Buffer.BlockCopy(src.Canvas.Bgra, 0, canvas.Bgra, k * src.Height * 1080 * 4, src.Height * 1080 * 4);
        return new TreeCanvas { Chrome = src.Chrome, Canvas = canvas, Height = height, SourceOffsets = src.SourceOffsets };
    }

    [TestGroup("Tree long")]
    static void TreeLongTests()
    {
        // The real Power tree is 60 layers: ~12,400 px. A slow device needs dozens of drags to cross it; limits must not cut the survey short,
        // and the anchor from the very bottom must still reach the top.
        TreeCanvas canvas = Repeated(3);
        foreach (double speed in new[] { 1.0, 0.55 })
        {
            var view = new FakeTreeView(77, canvas.Height - ViewHeight, canvas) { SpeedFactor = speed, GlideFrames = 1 };
            var nav = NewNavigator(view);
            Check(nav.Tracker.Anchor() && view.TrueOffset == 0 && nav.Tracker.Offset == 0, "speed " + speed + ": anchoring from the bottom of a " + canvas.Height + " px tree reaches the top (" + view.Drags + " drags)");
            SurveyResult s = nav.Survey("long");
            Check(s.Success, "speed " + speed + ": survey of the long tree succeeds (" + s.Error + ", " + s.Steps + " steps)");
            if (!s.Success) continue;
            TreeMap truth = TruthMapOf(canvas);
            Equal(truth.Nodes.Count, s.Map.Nodes.Count, "speed " + speed + ": the long survey finds every node (" + s.Map.Nodes.Count + ")");
            Near(view.MaxOffset, s.Map.MaxOffset, 3, "speed " + speed + ": long tree bottom offset");
            var rnd = new Random(3);
            int bad = 0;
            for (int i = 0; i < 20; i++)
            {
                TreeNode target = truth.Nodes[rnd.Next(truth.Nodes.Count)];
                NodeTarget t = nav.GoToNode(s.Map, s.Map.Nodes.OrderBy(n => Math.Abs(n.Y - target.Y) + Math.Abs(n.X - target.X)).First().Id);
                if (!t.Success || Math.Abs(t.Y - (target.Y - view.TrueOffset)) > 3) { bad++; Check(false, "speed " + speed + ": long tree visit " + i + " " + (t.Success ? "wrong place" : t.Reason)); }
            }
            Equal(0, bad, "speed " + speed + ": 20 visits across the long tree are exact");
        }
    }

    // ------------------------------------------------------------------------------------------ review: tree ends and stale taps

    [TestGroup("Tree ends")]
    static void TreeEndTests()
    {
        // On the real captures (31-tech-power-top.png, forge page 0) the first row sits at y 283/284 at the top of the tree, above the safe
        // band (y 300). The stitched series has 127 px of blank space above its first row, which hid this: cut it away (top 127), and cut
        // the bottom so the last row sits at about y 1500.
        TreeCanvas canvas = Trimmed(127, 167);
        TreeMap map = TruthMapOf(canvas);
        int firstY = map.Nodes.Min(n => n.Y), lastY = map.Nodes.Max(n => n.Y);
        Near(284, firstY, 3, "the trimmed tree has its first row at y 284 like the real captures");
        Near(1500, lastY - (canvas.Height - ViewHeight), 3, "the trimmed tree has its last row near y 1500 at the bottom");

        var rnd = new Random(5);
        int tried = 0, wrong = 0;
        foreach (TreeNode target in map.Nodes.Where(n => n.Y <= firstY + 3 || n.Y >= lastY - 3))
        {
            foreach (int variant in new[] { 0, 1, 2 })
            {
                var view = new FakeTreeView(300 + tried, variant == 0 ? 0 : rnd.Next(0, map.MaxOffset + 1), canvas) { GlideFrames = variant };
                var nav = NewNavigator(view);
                NodeTarget t = nav.GoToNode(map, target.Id);
                tried++;
                int trueY = target.Y - view.TrueOffset;
                bool right = t.Success && Math.Abs(t.X - target.X) <= 3 && Math.Abs(t.Y - trueY) <= 3 && t.AtTreeEnd && t.Y >= TreeGeometry.EdgeTop && t.Y <= TreeGeometry.EdgeBottom;
                if (!right) { wrong++; Check(false, "GoToNode " + target.Id + " (content y " + target.Y + ", variant " + variant + ") failed: " + (t.Success ? "measured " + t.X + "," + t.Y : t.Reason)); continue; }
                if (!nav.Tap(t) || view.Taps.Count != 1 || view.Taps[0][1] != t.Y) { wrong++; Check(false, "Tap of the end node " + target.Id + " was refused or went elsewhere"); }
            }
        }
        Equal(0, wrong, "every first-row and last-row node of the trimmed tree is reached and tapped exactly (" + tried + " visits)");

        // Middle nodes never use the edge strips.
        {
            var view = new FakeTreeView(9, 1200, canvas);
            var nav = NewNavigator(view);
            bool strips = false;
            foreach (TreeNode n in map.Nodes.Where(x => x.Y > firstY + 300 && x.Y < lastY - 300 + 0))
            {
                NodeTarget t = nav.GoToNode(map, n.Id);
                if (!t.Success || t.AtTreeEnd || t.Y < TreeGeometry.SafeTop || t.Y > TreeGeometry.SafeBottom) { strips = true; Check(false, "middle node " + n.Id + ": " + t); }
            }
            Check(!strips, "nodes away from the ends are always measured inside the safe band");
        }

        // Tap refuses a point in an edge strip unless the target was verified at the end of the tree, and refuses stale targets.
        {
            var view = new FakeTreeView(10, 2500);
            var nav = NewNavigator(view);
            TreeMap normal = TruthMap();
            NodeTarget t = nav.GoToNode(normal, normal.Nodes[10].Id);
            Check(t.Success && !t.AtTreeEnd, "a middle node of the stitched tree is not an end target");
            var forged = new NodeTarget { Success = true, X = t.X, Y = 280, Offset = t.Offset, Node = t.Node };
            Check(!nav.Tap(forged) && view.Taps.Count == 0, "a target in the top edge strip that was not verified at the tree end is refused");
            forged.Y = 1480;
            Check(!nav.Tap(forged) && view.Taps.Count == 0, "the same for the bottom edge strip");
            forged.AtTreeEnd = true; forged.Y = 200;
            Check(!nav.Tap(forged) && view.Taps.Count == 0, "even an end target is refused above y 260");
            forged.Y = 1530;
            Check(!nav.Tap(forged) && view.Taps.Count == 0, "and below y 1515");
            Check(nav.Tap(t) && view.Taps.Count == 1, "the verified target is tapped");
            Check(!nav.Tap(t) && view.Taps.Count == 1, "the same target cannot be tapped twice (the screen changed after the first tap)");
            NodeTarget again = nav.GoToNode(normal, normal.Nodes[12].Id);
            Check(again.Success && nav.Tap(again), "after a tap the next GoToNode re-measures and taps again");
            NodeTarget third = nav.GoToNode(normal, normal.Nodes[14].Id);
            Check(third.Success, "a third target is measured");
            nav.Tracker.Lose("test: the position was lost after the target was measured");
            Check(!nav.Tap(third) && view.Taps.Count == 2, "a target measured before the tracker lost its position is stale and refused");
        }
    }
}
