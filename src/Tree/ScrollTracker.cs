using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Tree
{
    /// <summary>
    /// Per-device scroll calibration. A drag of D px over M ms moves the tree by about D * (0.986 + 1.13 * D/M) * Scale px: the
    /// first two terms are measured on the owner's BlueStacks (400 px / 2000 ms gave 473..496, 400 px / 600 ms gave 685..712) and
    /// <see cref="Scale"/> (the median of observed / prior over the last unclamped steps) adapts them to another PC.
    /// Persistable with Core.Json (public properties).
    /// </summary>
    public sealed class ScrollCalibration
    {
        public const int Keep = 15;

        /// <summary>Observed shift divided by the prior prediction, median of the recent steps (1.0 until measured).</summary>
        public double Scale { get; set; } = 1.0;
        /// <summary>The recent observed ratios, newest last.</summary>
        public List<double> Ratios { get; set; } = new List<double>();

        /// <summary>The prediction before any learning, in px of content movement.</summary>
        public static double Prior(int dragPx, int ms)
        {
            double v = (double)dragPx / Math.Max(1, ms);
            return dragPx * (0.986 + 1.13 * v);
        }

        /// <summary>Predicted content shift (positive number) for a drag of <paramref name="dragPx"/> px over <paramref name="ms"/> ms.</summary>
        public int Predict(int dragPx, int ms)
        {
            return (int)Math.Round(Prior(dragPx, ms) * Scale);
        }

        /// <summary>The drag length that should move the content by about <paramref name="shift"/> px at the given speed.</summary>
        public int DragFor(int shift, int ms)
        {
            // shift = D * (0.986 + 1.13 * D / ms) * Scale is a quadratic in D.
            double a = 1.13 * Scale / ms, b = 0.986 * Scale;
            return (int)Math.Round((-b + Math.Sqrt(b * b + 4 * a * shift)) / (2 * a));
        }

        /// <summary>Records a measured, unclamped step.</summary>
        public void Observe(int dragPx, int ms, int shift)
        {
            double prior = Prior(dragPx, ms);
            if (prior < 1 || shift <= 0) return;
            double ratio = (double)shift / prior;
            if (ratio < 0.3 || ratio > 3) return;
            Ratios.Add(ratio);
            while (Ratios.Count > Keep) Ratios.RemoveAt(0);
            var sorted = Ratios.OrderBy(r => r).ToList();
            Scale = sorted[sorted.Count / 2];
        }

        public string ToJson() { return Json.Serialize(this); }

        public static ScrollCalibration FromJson(string json)
        {
            ScrollCalibration c;
            return Json.TryDeserialize(json, out c) && c.Ratios != null && c.Scale > 0.2 && c.Scale < 5 ? c : new ScrollCalibration();
        }
    }

    /// <summary>The outcome of one measured scroll step.</summary>
    public sealed class StepResult
    {
        /// <summary>True when the shift was measured with confidence (the offset was updated).</summary>
        public bool Measured;
        /// <summary>How far the content moved up (positive = scrolled towards the bottom of the tree).</summary>
        public int Shift;
        /// <summary>The measured step was far shorter than predicted: the end of the tree stopped it.</summary>
        public bool HitEnd;
        public string Note = "";

        public override string ToString() { return (Measured ? "shift " + Shift : "unmeasured") + (HitEnd ? " (end)" : "") + (Note.Length > 0 ? " " + Note : ""); }
    }

    /// <summary>
    /// Tracks where the viewport is inside a tech tree. Everything is measured, nothing is assumed (DESIGN.md section 6):
    /// <list type="number">
    /// <item><description>Anchor: drag towards the top until two consecutive registrations show no movement; offset := 0.</description></item>
    /// <item><description>Step: drag, then <see cref="Registration.VerticalShift"/> against the previous frame in a window of at most +/-95 px
    /// (less than half the 206 px node pitch, so a one-row alias is never inside it) around the calibrated prediction. When no window
    /// result is confident the tracker tries windows around other predictions (a drag cut short by the end of the tree) before giving up.</description></item>
    /// <item><description>Refine: the nodes seen in both frames give the exact shift (circle centres are precise to a pixel); disagreement with the
    /// registration means doubt.</description></item>
    /// <item><description>Landmarks: when a TreeMap is known, detected nodes are compared with the map and the offset is corrected, so errors never accumulate.</description></item>
    /// </list>
    /// "Offset" is the content y that sits at screen y = 0: content y = screen y + Offset, so the top anchor has Offset 0.
    /// </summary>
    public sealed class ScrollTracker
    {
        public const int Window = 95;
        const int DragCentreY = 900;

        readonly ITreeDriver driver;
        List<DetectedNode> nodeCache;
        Frame nodeCacheFrame;

        public ScrollTracker(ITreeDriver driver, ScrollCalibration calibration = null)
        {
            this.driver = driver;
            Calibration = calibration ?? new ScrollCalibration();
        }

        public ScrollCalibration Calibration { get; private set; }

        /// <summary>The latest settled capture.</summary>
        public Frame Frame { get; private set; }

        /// <summary>True when <see cref="Offset"/> can be trusted (set by a successful anchor, cleared by any doubt).</summary>
        public bool Known { get; private set; }

        /// <summary>Content y at screen y = 0 (0 at the top anchor, growing as the tree is scrolled towards its bottom).</summary>
        public int Offset { get; private set; }

        /// <summary>True after a measured step was cut short by the end of the tree.</summary>
        public bool AtBottom { get; private set; }

        /// <summary>The offset at which the bottom was reached (valid when <see cref="AtBottom"/> was seen), otherwise int.MaxValue.</summary>
        public int BottomOffset { get; private set; } = int.MaxValue;

        public int Steps { get; private set; }
        public int Anchors { get; private set; }
        public int Doubts { get; private set; }
        public int Captures { get; private set; }

        /// <summary>Known nodes in content coordinates (map nodes); when set, every measured frame corrects the offset against them.</summary>
        public IList<TreeNode> Landmarks { get; set; }

        /// <summary>Set after a step when the frame disagreed with the landmarks or the node shift (the offset was dropped).</summary>
        public string DoubtReason { get; private set; }

        /// <summary>True when the last landmark comparison found the frame inconsistent with the map (wrong place or the map changed).</summary>
        public bool LandmarkMismatch { get; private set; }

        // ------------------------------------------------------------------ capture

        /// <summary>Captures until two consecutive frames are identical (the content stopped gliding).</summary>
        public Frame Capture()
        {
            Frame a = driver.Capture(); Captures++;
            for (int i = 0; i < 5; i++)
            {
                Frame b = driver.Capture(); Captures++;
                bool same = Registration.ErrorAt(a, b, TreeGeometry.Viewport, 0) < 0.6;
                a = b;
                if (same) break;
            }
            return Frame = a;
        }

        /// <summary>Nodes in the latest frame (labels not read), cached per frame.</summary>
        public List<DetectedNode> Nodes(bool readLabels = false)
        {
            if (Frame == null) Capture();
            if (nodeCache == null || !ReferenceEquals(nodeCacheFrame, Frame)|| (readLabels && nodeCache.Any(n => n.LabelVisible && n.Label == null)))
            {
                nodeCache = NodeDetector.Detect(Frame, readLabels);
                nodeCacheFrame = Frame;
            }
            return nodeCache;
        }

        /// <summary>Drops the cached frame (the screen changed, for example a panel opened) but keeps the position: the next step or check captures afresh.</summary>
        public void Invalidate()
        {
            Frame = null;
            nodeCache = null;
            nodeCacheFrame = null;
        }

        /// <summary>Forgets the position (after an unmeasurable step, or when something else may have scrolled the tree).</summary>
        public void Lose(string reason)
        {
            Known = false;
            Doubts++;
            DoubtReason = reason;
        }

        // ------------------------------------------------------------------ anchor

        /// <summary>
        /// Drags towards the top until two consecutive confident registrations measure |shift| &lt;= 2, then sets Offset to 0.
        /// Returns false when the position could not be established (for example an unreadable, texture-less screen).
        /// </summary>
        public bool Anchor(int maxDrags = 60)
        {
            Anchors++;
            AtBottom = false;
            Known = false;
            Frame before = Capture();
            int still = 0, failures = 0;
            const int dragPx = 400, ms = 600;
            for (int i = 0; i < maxDrags; i++)
            {
                driver.Drag(DragCentreY - dragPx / 2, DragCentreY + dragPx / 2, ms);   // finger down: content moves down, view goes to the top
                Frame after = Capture();
                int predicted = -Calibration.Predict(dragPx, ms);
                ShiftResult m = Measure(before, after, predicted);
                if (!m.Confident)
                {
                    // Texture-less or still moving: keep dragging a few times, then give up.
                    if (++failures > 3) { DoubtReason = "could not measure the scroll while anchoring at the top"; return false; }
                    before = after;
                    continue;
                }
                failures = 0;
                if (Math.Abs(m.Shift) <= 2)
                {
                    if (++still >= 2)
                    {
                        Offset = 0; Known = true; AtBottom = false; DoubtReason = null; Frame = after;
                        return true;
                    }
                }
                else
                {
                    still = 0;
                    if (m.Shift < 0 && Math.Abs(m.Shift) >= 0.25 * Math.Abs(predicted)) Calibration.Observe(dragPx, ms, -m.Shift);
                }
                before = after;
            }
            DoubtReason = "the tree kept moving while anchoring at the top";
            return false;
        }

        // ------------------------------------------------------------------ measured steps

        /// <summary>
        /// Moves the view by about <paramref name="delta"/> px (positive = towards the bottom of the tree), measured.
        /// A step is one drag of 240..400 px over 2000 ms, so a very small delta overshoots; callers must tolerate that.
        /// </summary>
        public StepResult Move(int delta)
        {
            int sign = delta >= 0 ? 1 : -1;
            int want = Math.Max(Math.Abs(delta), 200);
            int dragPx = Math.Max(240, Math.Min(400, Calibration.DragFor(want, 2000)));
            return Step(dragPx, 2000, sign > 0);
        }

        /// <summary>One measured drag. Updates Offset on success; on failure the position is lost (<see cref="Known"/> = false).</summary>
        public StepResult Step(int dragPx, int ms, bool forward)
        {
            var result = new StepResult();
            if (!Known) { result.Note = "position unknown"; return result; }
            Frame before = Frame ?? Capture();
            List<DetectedNode> beforeNodes = Nodes(false);
            int predicted = Calibration.Predict(dragPx, ms) * (forward ? 1 : -1);
            if (forward) driver.Drag(DragCentreY + dragPx / 2, DragCentreY - dragPx / 2, ms);
            else driver.Drag(DragCentreY - dragPx / 2, DragCentreY + dragPx / 2, ms);
            Frame after = Capture();
            Steps++;

            ShiftResult m = Measure(before, after, predicted);
            if (!m.Confident)
            {
                Lose("scroll step not measurable");
                result.Note = "no confident registration";
                return result;
            }
            int shift = m.Shift;

            // Cross-check and refine with the nodes both frames show.
            List<DetectedNode> afterNodes = Nodes(false);
            int refined;
            int votes = NodeShift(beforeNodes, afterNodes, shift, out refined);
            if (votes >= 2) shift = refined;

            bool expectedDirection = forward ? shift > -3 : shift < 3;
            if (!expectedDirection)
            {
                Lose("scroll went the wrong way");
                result.Note = "wrong direction";
                return result;
            }

            // The end of the tree (or the top) stops a drag: a measured shift below a quarter of the prediction. A step that is merely
            // shorter than predicted is a device that scrolls less than expected (the calibration learns it), not the end.
            int absShift = Math.Abs(shift), absPredicted = Math.Abs(predicted);
            bool tiny = absShift < 0.25 * absPredicted;
            result.HitEnd = tiny;
            result.Shift = shift;
            result.Measured = true;
            Offset += shift;
            if (Offset < 0) Offset = 0;                      // the content cannot move above its top
            if (!tiny) Calibration.Observe(dragPx, ms, absShift);
            if (forward && tiny) { AtBottom = true; BottomOffset = Offset; }
            else if (forward) AtBottom = false;

            ApplyLandmarks();
            if (!Known) result.Note = DoubtReason;
            return result;
        }

        /// <summary>
        /// Measures the shift between two frames: windows of +/-95 px around the prediction first, then around other plausible shifts
        /// (every 190 px towards 0, then beyond the prediction) so a drag cut short by the end of the tree is still measured.
        /// </summary>
        ShiftResult Measure(Frame before, Frame after, int predicted)
        {
            // A calibrated device repeats its shifts within a few percent: the first window is then narrower (cheaper to search).
            int first = PrimaryWindow(predicted);
            var windows = new List<int[]> { new[] { predicted, first } };
            if (first < Window) windows.Add(new[] { predicted, Window });
            int sign = predicted >= 0 ? 1 : -1;
            for (int k = 1; k * 190 <= Math.Abs(predicted) + 95; k++) windows.Add(new[] { predicted - sign * k * 190, Window });
            windows.Add(new[] { 0, Window });
            for (int k = 1; k <= 2; k++) windows.Add(new[] { predicted + sign * k * 190, Window });
            var seen = new HashSet<long>();
            ShiftResult best = new ShiftResult { Shift = predicted, Error = double.MaxValue };
            foreach (int[] w in windows)
            {
                int centre = Math.Max(-1000, Math.Min(1000, w[0]));
                if (!seen.Add((long)(centre / 8) * 1000 + w[1])) continue;
                ShiftResult r = Registration.VerticalShift(before, after, TreeGeometry.Viewport, centre, w[1]);
                if (r.Confident) return r;
                if (r.Error < best.Error) best = r;
            }
            best.Confident = false;
            return best;
        }

        /// <summary>The half-width of the first search window: 95 px until the calibration has seen a few steps, then three times their spread (at least 45 px).</summary>
        int PrimaryWindow(int predicted)
        {
            List<double> ratios = Calibration.Ratios;
            if (ratios.Count < 5) return Window;
            double spread = ratios.Max() - ratios.Min();
            double prior = Math.Abs(predicted) / Math.Max(0.3, Calibration.Scale);
            return Math.Max(45, Math.Min(Window, (int)(prior * spread * 1.5) + 30));
        }

        /// <summary>
        /// The exact shift from nodes seen in both frames: pairs in the same column whose vertical difference is within 4 px of the
        /// registration result vote; the median of the votes is returned. 0 votes means the frames share no node.
        /// </summary>
        static int NodeShift(List<DetectedNode> before, List<DetectedNode> after, int registered, out int refined)
        {
            var votes = new List<int>();
            foreach (DetectedNode a in before)
                foreach (DetectedNode b in after)
                {
                    if (Math.Abs(a.X - b.X) > 2) continue;
                    int d = a.Y - b.Y;
                    if (Math.Abs(d - registered) <= 4) votes.Add(d);
                }
            votes.Sort();
            refined = votes.Count == 0 ? registered : votes[votes.Count / 2];
            return votes.Count;
        }

        // ------------------------------------------------------------------ landmarks

        /// <summary>
        /// Compares the detected nodes with <see cref="Landmarks"/>: same column (+/-8 px) and within 40 px vertically after the current
        /// offset. A consistent residual of a few pixels corrects the offset; a larger or inconsistent one drops the position.
        /// </summary>
        public void ApplyLandmarks()
        {
            LandmarkMismatch = false;
            if (Landmarks == null || Landmarks.Count == 0 || !Known) return;
            var residuals = new List<int>();
            int unmatched = 0;
            foreach (DetectedNode n in Nodes(false))
            {
                TreeNode best = null; int bestD = int.MaxValue;
                foreach (TreeNode l in Landmarks)
                {
                    if (Math.Abs(l.X - n.X) > 8) continue;
                    int d = (n.Y + Offset) - l.Y;
                    if (Math.Abs(d) < Math.Abs(bestD)) { bestD = d; best = l; }
                }
                if (best != null && Math.Abs(bestD) <= 40) residuals.Add(bestD); else unmatched++;
            }
            if (residuals.Count == 0)
            {
                // Nothing known on screen: no information (a gap in the map or a blank stretch).
                return;
            }
            residuals.Sort();
            int median = residuals[residuals.Count / 2];
            int spread = residuals[residuals.Count - 1] - residuals[0];
            if (spread > 12 || (unmatched > residuals.Count && residuals.Count < 3))
            {
                LandmarkMismatch = true;
                Lose("frame does not match the tree map (spread " + spread + " px, " + unmatched + " unknown nodes)");
                return;
            }
            // Measured steps are accurate to a few pixels: a bigger residual means the view moved without us (or the map is off), and a
            // residual near the node pitch could be the neighbouring row, so it is never "corrected", only doubted.
            if (Math.Abs(median) > 12)
            {
                LandmarkMismatch = true;
                Lose("frame is " + median + " px off the tree map");
                return;
            }
            if (median != 0) Offset -= median;
        }

        /// <summary>Content y to screen y at the current offset.</summary>
        public int ToScreenY(int contentY) { return contentY - Offset; }
    }
}
