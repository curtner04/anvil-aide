using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Vision;

namespace AnvilAide.Tree
{
    /// <summary>Result of <see cref="TreeNavigator.Survey"/>.</summary>
    public sealed class SurveyResult
    {
        public bool Success;
        public string Error = "";
        public TreeMap Map;
        /// <summary>Measured scroll steps used.</summary>
        public int Steps;
        /// <summary>Nodes whose level label could not be read in any frame (their level is -1).</summary>
        public int UnreadLabels;

        public override string ToString()
        {
            return Success ? "surveyed " + (Map == null ? 0 : Map.Nodes.Count) + " nodes in " + Steps + " steps, " + UnreadLabels + " unread" : "survey failed: " + Error;
        }
    }

    /// <summary>A node brought on screen and measured: tap exactly here.</summary>
    public sealed class NodeTarget
    {
        public bool Success;
        public string Reason = "";
        public TreeNode Node;
        /// <summary>The node as detected in the current frame (null on failure).</summary>
        public DetectedNode Detected;
        /// <summary>The measured screen position of the circle centre (inside the safe band when <see cref="Success"/>).</summary>
        public int X, Y;
        /// <summary>The tracker offset at that moment.</summary>
        public int Offset;
        /// <summary>True when the node sits outside the safe band because the tree is at its very top or bottom (see <see cref="TreeGeometry.EdgeTop"/>).</summary>
        public bool AtTreeEnd;
        /// <summary>The level label read in the current frame (may be null or invalid).</summary>
        public LabelReading Label;

        public override string ToString() { return Success ? Node.Id + " at (" + X + "," + Y + ")" : "failed: " + Reason; }
    }

    /// <summary>
    /// Builds tech tree maps and brings nodes on screen, using <see cref="ScrollTracker"/> for every movement (DESIGN.md section 6).
    /// Nothing here taps except <see cref="Tap"/>, and that only inside the safe band at a point that was measured in the latest frame.
    /// </summary>
    public sealed class TreeNavigator
    {
        /// <summary>Nodes are brought to about this screen y (the middle of the safe band), and are accepted anywhere in the comfort band.</summary>
        public const int AimY = 875, ComfortTop = 420, ComfortBottom = 1330;

        readonly ITreeDriver driver;
        readonly Func<DateTime> utcNow;

        public TreeNavigator(ITreeDriver driver, ScrollCalibration calibration = null, Func<DateTime> utcNow = null)
        {
            this.driver = driver;
            this.utcNow = utcNow ?? (() => DateTime.UtcNow);
            Tracker = new ScrollTracker(driver, calibration);
        }

        public ScrollTracker Tracker { get; private set; }

        // ------------------------------------------------------------------ survey

        /// <summary>
        /// Builds the map of the tree that is open on screen: anchor at the top, then measured steps to the bottom, detecting and reading
        /// every node on the way. A step that cannot be measured restarts the survey from the top (twice at most).
        /// </summary>
        public SurveyResult Survey(string tree, TreeMap previous = null)
        {
            var result = new SurveyResult();
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Tracker.Landmarks = null;
                if (!Tracker.Anchor()) { result.Error = Tracker.DoubtReason ?? "cannot anchor"; continue; }
                var observations = new List<NodeObservation>();
                bool ok = true;
                for (int i = 0; i < 120; i++)
                {
                    foreach (DetectedNode n in Tracker.Nodes(true))
                        observations.Add(new NodeObservation
                        {
                            X = n.X, Y = n.Y + Tracker.Offset, Style = n.Style, Star = n.Star, Badge = n.Badge, Pill = n.Pill,
                            Label = n.Label, SeenUtc = utcNow().AddTicks(observations.Count)
                        });
                    if (Tracker.AtBottom) break;
                    StepResult step = Tracker.Step(400, 2000, true);
                    result.Steps++;
                    if (!step.Measured) { ok = false; result.Error = "scroll step not measurable: " + step.Note; break; }
                    if (step.Shift <= 0 && step.HitEnd) break;
                }
                if (!ok) continue;
                if (!Tracker.AtBottom) { result.Error = "the bottom of the tree was not reached"; continue; }
                TreeMap map = TreeMap.Build(tree, observations, previous);
                map.MaxOffset = Tracker.BottomOffset == int.MaxValue ? Tracker.Offset : Tracker.BottomOffset;
                map.SurveyedUtc = utcNow();
                map.CalibrationScale = Tracker.Calibration.Scale;
                result.Map = map;
                result.UnreadLabels = map.Nodes.Count(n => n.Level < 0);
                result.Success = map.Nodes.Count > 0;
                if (!result.Success) result.Error = "no nodes found";
                else result.Error = "";
                Tracker.Landmarks = map.Nodes;
                return result;
            }
            return result;
        }

        // ------------------------------------------------------------------ go to a node

        /// <summary>
        /// Scrolls (measured) until the node is inside the comfort band, then detects it in a fresh frame and returns its measured screen
        /// position. The node must be found within 12 px of where the map says (and look the same: star, neighbours' levels); otherwise the
        /// tracker re-anchors at the top and tries once more, and the call fails rather than guessing.
        /// </summary>
        public NodeTarget GoToNode(TreeMap map, string id)
        {
            TreeNode node = map == null ? null : map.Find(id);
            if (node == null) return new NodeTarget { Reason = "node " + id + " is not in the map" };
            Tracker.Landmarks = map.Nodes;
            string failure = "";
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool ready;
                if (attempt == 0 && Tracker.Known)
                {
                    // Known position: look at the screen again (the game may have changed it since) and correct against the map.
                    Tracker.Capture();
                    Tracker.ApplyLandmarks();
                    ready = Tracker.Known;
                }
                else ready = Tracker.Anchor();
                if (!ready) { failure = "position lost: " + (Tracker.DoubtReason ?? "unknown"); continue; }

                string problem;
                ScrollOutcome outcome = ScrollToBand(map, node, out problem);
                if (outcome == ScrollOutcome.Unreachable) return new NodeTarget { Node = node, Reason = problem };
                if (outcome == ScrollOutcome.Lost) { failure = problem; if (Tracker.Known) Tracker.Lose(problem); continue; }

                string verdict;
                NodeTarget target = Verify(map, node, out verdict);
                if (target != null) return target;
                failure = verdict;
                Tracker.Lose(verdict);
            }
            return new NodeTarget { Node = node, Reason = failure.Length > 0 ? failure : "could not reach the node" };
        }

        enum ScrollOutcome { InBand, Lost, Unreachable }

        /// <summary>Measured steps until the node's expected screen y is inside the comfort band (or as close as the ends of the tree allow).</summary>
        ScrollOutcome ScrollToBand(TreeMap map, TreeNode node, out string problem)
        {
            problem = "";
            for (int i = 0; i < 80; i++)
            {
                int screenY = node.Y - Tracker.Offset;
                if (screenY >= ComfortTop && screenY <= ComfortBottom) return ScrollOutcome.InBand;
                int bottom = BottomOffset(map);
                // At an end of the tree the node cannot be moved any closer to the middle: it is acceptable anywhere its whole ring is on
                // screen (the first row of the real trees sits at y 283, above the safe band; see TreeGeometry.EdgeTop).
                if (screenY < ComfortTop && Tracker.Offset <= 2)
                {
                    if (screenY >= TreeGeometry.EdgeTop + 5) return ScrollOutcome.InBand;
                    problem = "the node sits at y " + screenY + " even at the top of the tree, outside the tappable area";
                    return ScrollOutcome.Unreachable;
                }
                if (screenY > ComfortBottom && Tracker.Offset >= bottom - 2)
                {
                    if (screenY <= TreeGeometry.EdgeBottom - 5) return ScrollOutcome.InBand;
                    problem = "the node sits at y " + screenY + " even at the bottom of the tree, outside the tappable area";
                    return ScrollOutcome.Unreachable;
                }
                StepResult step = Tracker.Move(screenY - AimY);
                if (!step.Measured) { problem = "scroll step not measurable: " + step.Note; return ScrollOutcome.Lost; }
            }
            problem = "the view did not converge on the node";
            return ScrollOutcome.Lost;
        }

        /// <summary>Finds the node in the current frame and checks that this really is it. Returns null (and a verdict) otherwise.</summary>
        NodeTarget Verify(TreeMap map, TreeNode node, out string verdict)
        {
            verdict = "";
            Tracker.Capture();
            List<DetectedNode> nodes = Tracker.Nodes(true);
            Tracker.ApplyLandmarks();
            if (!Tracker.Known) { verdict = Tracker.DoubtReason ?? "frame does not match the map"; return null; }

            DetectedNode found = null;
            int best = int.MaxValue;
            foreach (DetectedNode d in nodes)
            {
                int dx = Math.Abs(d.X - node.X), dy = Math.Abs(d.Y + Tracker.Offset - node.Y);
                if (dx <= 10 && dy <= 12 && dx + dy < best) { best = dx + dy; found = d; }
            }
            if (found == null) { verdict = "the node is not where the map says (offset " + Tracker.Offset + ")"; return null; }

            // Everything on screen must look like the map: levels change slowly and the star pattern never does, so a frame whose nodes
            // mostly disagree is a different part of the tree (the wrong row), however well the circle positions fit.
            int agree = 0, disagree = 0, starAgree = 0, starDisagree = 0;
            foreach (DetectedNode d in nodes)
            {
                TreeNode m = NearestMapNode(map, d.X, d.Y + Tracker.Offset);
                if (m == null) continue;
                if (d.Star == m.Star) starAgree++; else starDisagree++;
                if (ReferenceEquals(d, found) || d.Label == null || !d.Label.Valid || m.Level < 0) continue;
                int level = d.Label.IsMax && d.Label.Max == 0 ? (m.Max > 0 ? m.Max : m.Level) : d.Label.Level;
                if (level == m.Level) agree++; else disagree++;
            }
            if (disagree >= 2 && disagree > agree) { verdict = "the levels on screen disagree with the map (" + disagree + " of " + (agree + disagree) + ")"; return null; }
            if (starDisagree >= 2 && starDisagree > starAgree) { verdict = "the star pattern on screen disagrees with the map (" + starDisagree + " of " + (starAgree + starDisagree) + ")"; return null; }

            int sy = found.Y;
            bool atEnd = false;
            if (sy < TreeGeometry.SafeTop || sy > TreeGeometry.SafeBottom)
            {
                // Outside the safe band only at the real ends of the tree, and never beyond the area where the whole ring is visible.
                bool topEnd = sy < TreeGeometry.SafeTop && sy >= TreeGeometry.EdgeTop && Tracker.Offset <= 2;
                bool bottomEnd = sy > TreeGeometry.SafeBottom && sy <= TreeGeometry.EdgeBottom && Tracker.Offset >= BottomOffset(map) - 2;
                if (!topEnd && !bottomEnd) { verdict = "the node is outside the safe band (y " + sy + ")"; return null; }
                atEnd = true;
            }
            return new NodeTarget { Success = true, Node = node, Detected = found, X = found.X, Y = found.Y, Offset = Tracker.Offset, Label = found.Label, AtTreeEnd = atEnd };
        }

        /// <summary>The largest scroll offset of the tree: from the surveyed map, else from the bottom the tracker has seen, else unknown (int.MaxValue).</summary>
        int BottomOffset(TreeMap map)
        {
            return map.MaxOffset > 0 ? map.MaxOffset : (Tracker.AtBottom ? Tracker.BottomOffset : int.MaxValue);
        }

        static TreeNode NearestMapNode(TreeMap map, int x, int contentY)
        {
            TreeNode best = null; int bestD = int.MaxValue;
            foreach (TreeNode n in map.Nodes)
            {
                int dx = Math.Abs(n.X - x), dy = Math.Abs(n.Y - contentY);
                if (dx <= 10 && dy <= 14 && dx + dy < bestD) { bestD = dx + dy; best = n; }
            }
            return best;
        }

        /// <summary>
        /// Taps the node. Refuses anything that is not a verified, measured target inside the safe band (the integration's SafeInput checks again).
        /// Only a target verified at the very top or bottom of the tree (<see cref="NodeTarget.AtTreeEnd"/>) may sit in the edge strips
        /// (y 260..300 and 1450..1515), where the node ring is still fully on screen.
        /// </summary>
        public bool Tap(NodeTarget target)
        {
            if (target == null || !target.Success) return false;
            bool inBand = target.Y >= TreeGeometry.SafeTop && target.Y <= TreeGeometry.SafeBottom;
            bool inEdge = target.AtTreeEnd && target.Y >= TreeGeometry.EdgeTop && target.Y <= TreeGeometry.EdgeBottom;
            if (!inBand && !inEdge) return false;
            // The point was measured in the latest frame: a target from before another scroll, tap or lost position is stale and is refused
            // (this also stops a second tap with the same target after the panel opened).
            if (!Tracker.Known || Tracker.Frame == null || Tracker.Offset != target.Offset) return false;
            driver.TapNode(target.X, target.Y);
            Tracker.Invalidate();   // the panel opens over the tree; the scroll position stays, but the next step must look at a fresh screen
            return true;
        }

        /// <summary>
        /// Re-reads the nodes on the current screen and updates the matching nodes of the map (level, style, lock, running research, claim).
        /// Returns how many nodes were updated. The tracker position must be known.
        /// </summary>
        public int UpdateVisible(TreeMap map)
        {
            if (!Tracker.Known) return 0;
            Tracker.Landmarks = map.Nodes;
            Tracker.Capture();
            Tracker.ApplyLandmarks();
            if (!Tracker.Known) return 0;
            int updated = 0;
            foreach (DetectedNode d in Tracker.Nodes(true))
            {
                TreeNode m = NearestMapNode(map, d.X, d.Y + Tracker.Offset);
                if (m == null) continue;
                m.Style = d.Style;
                m.Locked = d.Style == NodeStyle.Grey;
                m.Researching = d.Pill == PillKind.Timer;
                m.Complete = d.Pill == PillKind.Complete || d.Badge;
                m.SeenUtc = utcNow();
                if (d.Label != null && d.Label.Valid)
                {
                    m.IsMax = d.Label.IsMax;
                    if (d.Label.Max > 0) m.Max = d.Label.Max;
                    m.Level = d.Label.IsMax ? (m.Max > 0 ? m.Max : (d.Label.Max > 0 ? d.Label.Max : m.Level)) : d.Label.Level;
                }
                else if (d.Style == NodeStyle.Green) m.IsMax = true;
                updated++;
            }
            return updated;
        }
    }
}
