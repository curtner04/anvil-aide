using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;

namespace AnvilAide.Tree
{
    /// <summary>One node of a tech tree as the app remembers it. Public settable properties so Core.Json can persist it.</summary>
    public sealed class TreeNode
    {
        /// <summary><c>tree:row:col</c>, for example <c>power:3:1</c>. Rows and columns count from 0 in the tree's own geometry.</summary>
        public string Id { get; set; }
        public int Row { get; set; }
        public int Col { get; set; }
        /// <summary>Circle centre in content coordinates (screen y plus the scroll offset; 0 at the top anchor).</summary>
        public int X { get; set; }
        public int Y { get; set; }
        /// <summary>Current level, or -1 when it has not been read.</summary>
        public int Level { get; set; } = -1;
        /// <summary>Highest level (5 for most nodes, 1 for some), or 0 when it has not been read yet.</summary>
        public int Max { get; set; }
        /// <summary>True when the node is maxed (green "Max").</summary>
        public bool IsMax { get; set; }
        /// <summary>Learned from the node panel title the first time the node is opened ("Belt Level Up III"); may be empty.</summary>
        public string Name { get; set; }
        /// <summary>
        /// Locked: the ring is white/grey, meaning a prerequisite node has no level yet, so the node cannot be researched. Set from the ring colour
        /// by every survey and may be set by the panel check as well (see <see cref="LockNote"/>).
        /// </summary>
        public bool Locked { get; set; }
        /// <summary>The status text stored when the panel said the node is locked (for review); empty otherwise.</summary>
        public string LockNote { get; set; }
        public NodeStyle Style { get; set; }
        /// <summary>The higher-tier look (orange star over the icon).</summary>
        public bool Star { get; set; }
        /// <summary>The dark bar under the label shows a running timer: this node is being researched.</summary>
        public bool Researching { get; set; }
        /// <summary>The research of this node finished and waits to be claimed (red dot / "Complete" bar).</summary>
        public bool Complete { get; set; }
        /// <summary>When the node was last seen on screen (UTC), as supplied by the surveying code.</summary>
        public DateTime SeenUtc { get; set; }
        /// <summary>
        /// How long researching this node takes, in minutes, as last seen (its Research button's time, or the tree card's timer right after the start);
        /// 0 when never seen. Valid for <see cref="LengthLevel"/> only: the next level takes longer. Used by the war-day line-up (ResearchWarPlan).
        /// </summary>
        public double LengthMinutes { get; set; }
        /// <summary>The level the node had when <see cref="LengthMinutes"/> was seen (the research from that level to the next); -1 when never seen.</summary>
        public int LengthLevel { get; set; } = -1;

        /// <summary>The research time from the current level, when it was seen at this level; null otherwise.</summary>
        public TimeSpan? KnownLength { get { return LengthMinutes > 0 && LengthLevel >= 0 && LengthLevel == Level ? TimeSpan.FromMinutes(LengthMinutes) : (TimeSpan?)null; } }

        /// <summary>True when the level could not be read (needs a rescan before the planner can use this node).</summary>
        public bool LevelUnknown { get { return Level < 0; } }

        /// <summary>Levels still to research (0 for a maxed node; unknown levels count as 0).</summary>
        public bool Maxed { get { return IsMax || (Max > 0 && Level >= Max); } }

        public override string ToString()
        {
            return Id + " (" + X + "," + Y + ") " + (Level < 0 ? "?" : Level.ToString()) + "/" + (Max > 0 ? Max.ToString() : "?") + (IsMax ? " MAX" : "") + (Locked ? " locked" : "") + (string.IsNullOrEmpty(Name) ? "" : " " + Name);
        }

        public TreeNode Clone() { return (TreeNode)MemberwiseClone(); }
    }

    /// <summary>A node as seen in one frame, converted to content coordinates (input of <see cref="TreeMap.Build"/>).</summary>
    public sealed class NodeObservation
    {
        public int X, Y;
        public NodeStyle Style;
        public bool Star, Badge;
        public PillKind Pill;
        /// <summary>Null when the label was not visible or could not be read.</summary>
        public LabelReading Label;
        public DateTime SeenUtc;
    }

    /// <summary>
    /// All nodes of one tree in content coordinates. Order is row then column ("tree order", used by the research modes).
    /// Persist with <see cref="ToJson"/> / <see cref="FromJson"/> (Core.Json).
    /// </summary>
    public sealed class TreeMap
    {
        /// <summary>Row clustering: two node centres closer than this vertically are one row; the same for columns horizontally.</summary>
        public const int RowTolerance = 14, ColTolerance = 18;

        /// <summary>Format version of the persisted map.</summary>
        public int Version { get; set; } = 1;
        /// <summary>Short tree name used in node ids ("power", "forge", "spt", "sigma").</summary>
        public string Tree { get; set; }
        public List<TreeNode> Nodes { get; set; } = new List<TreeNode>();
        /// <summary>Scroll offset at which the bottom of the tree was reached (the largest offset a view can have), 0 when unknown.</summary>
        public int MaxOffset { get; set; }
        public DateTime SurveyedUtc { get; set; }
        /// <summary>The calibration in effect at the end of the survey (informational; the app keeps one per device).</summary>
        public double CalibrationScale { get; set; } = 1.0;

        public TreeNode Find(string id)
        {
            foreach (TreeNode n in Nodes) if (string.Equals(n.Id, id, StringComparison.Ordinal)) return n;
            return null;
        }

        /// <summary>Nodes in tree order (row, then column).</summary>
        public List<TreeNode> InOrder()
        {
            return Nodes.OrderBy(n => n.Row).ThenBy(n => n.Col).ToList();
        }

        public static string MakeId(string tree, int row, int col) { return tree + ":" + row + ":" + col; }

        public string ToJson() { return Json.SerializeIndented(this); }

        /// <summary>Returns null for text that is not a map.</summary>
        public static TreeMap FromJson(string json)
        {
            TreeMap map;
            if (!Json.TryDeserialize(json, out map) || map.Nodes == null) return null;
            return map;
        }

        // ------------------------------------------------------------------ building

        /// <summary>
        /// Builds a map from observations: observations within a few pixels of each other are one node (the latest reading with a valid
        /// label wins), rows and columns come from clustering the distinct y and x values, ids are <c>tree:row:col</c>.
        /// When <paramref name="previous"/> is given, a node found within 14 px of a previous node keeps that node's id, name and lock note
        /// (names are learned once and ids must stay stable between surveys); other nodes get fresh ids that cannot collide with kept ones.
        /// </summary>
        public static TreeMap Build(string tree, IEnumerable<NodeObservation> observations, TreeMap previous = null)
        {
            // 1. merge observations of the same node (same column, within RowTolerance vertically)
            var merged = new List<List<NodeObservation>>();
            foreach (NodeObservation o in observations.OrderBy(o => o.Y).ThenBy(o => o.X))
            {
                List<NodeObservation> group = null;
                foreach (var g in merged)
                    if (Math.Abs(g[0].X - o.X) <= ColTolerance && Math.Abs(g[0].Y - o.Y) <= RowTolerance) { group = g; break; }
                if (group == null) merged.Add(new List<NodeObservation> { o }); else group.Add(o);
            }

            var map = new TreeMap { Tree = tree };
            var nodes = new List<TreeNode>();
            foreach (var g in merged)
            {
                var n = new TreeNode { X = (int)Math.Round(g.Average(o => (double)o.X)), Y = (int)Math.Round(g.Average(o => (double)o.Y)) };
                // The newest observation that read a valid label defines level/state; otherwise the newest observation.
                NodeObservation read = g.Where(o => o.Label != null && o.Label.Valid).OrderByDescending(o => o.SeenUtc).FirstOrDefault();
                NodeObservation last = read ?? g.OrderByDescending(o => o.SeenUtc).First();
                n.Style = last.Style; n.Star = g.Any(o => o.Star); n.SeenUtc = g.Max(o => o.SeenUtc);
                n.Researching = last.Pill == PillKind.Timer;
                n.Complete = last.Pill == PillKind.Complete || last.Badge;
                if (read != null)
                {
                    n.IsMax = read.Label.IsMax;
                    n.Level = read.Label.IsMax && read.Label.Max == 0 ? -2 : read.Label.Level;   // resolved below
                    n.Max = read.Label.Max;
                }
                else if (last.Style == NodeStyle.Green) { n.IsMax = true; n.Level = -2; }
                n.Locked = last.Style == NodeStyle.Grey;
                nodes.Add(n);
            }

            // Max nodes print no maximum: take it from the other nodes of the tree (the most common maximum, 5 when nothing was read).
            int commonMax = nodes.Where(n => n.Max > 0).GroupBy(n => n.Max).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            if (commonMax == 0) commonMax = 5;
            foreach (TreeNode n in nodes)
                if (n.Level == -2) { n.Max = commonMax; n.Level = commonMax; }

            // 2. rows and columns by clustering
            List<int> rowCentres = Cluster(nodes.Select(n => n.Y), RowTolerance);
            List<int> colCentres = Cluster(nodes.Select(n => n.X), ColTolerance);
            foreach (TreeNode n in nodes)
            {
                n.Row = NearestIndex(rowCentres, n.Y);
                n.Col = NearestIndex(colCentres, n.X);
                n.Id = MakeId(tree, n.Row, n.Col);
            }

            // 3. keep ids, names and lock notes of known nodes
            var kept = new HashSet<string>();
            var matched = new HashSet<TreeNode>();
            if (previous != null)
            {
                foreach (TreeNode n in nodes)
                {
                    TreeNode old = null; int best = int.MaxValue;
                    foreach (TreeNode p in previous.Nodes)
                    {
                        int d = Math.Abs(p.X - n.X) + Math.Abs(p.Y - n.Y);
                        if (Math.Abs(p.X - n.X) <= ColTolerance && Math.Abs(p.Y - n.Y) <= RowTolerance && d < best && !kept.Contains(p.Id)) { best = d; old = p; }
                    }
                    if (old == null) continue;
                    n.Id = old.Id; n.Row = old.Row; n.Col = old.Col;
                    if (string.IsNullOrEmpty(n.Name)) n.Name = old.Name;
                    if (n.Locked && !string.IsNullOrEmpty(old.LockNote)) n.LockNote = old.LockNote;
                    if (n.LengthMinutes <= 0) { n.LengthMinutes = old.LengthMinutes; n.LengthLevel = old.LengthLevel; }
                    kept.Add(n.Id); matched.Add(n);
                }
            }
            // Ids must be unique: a new node whose computed id is taken (by a kept node or a twin) moves to a fresh row slot.
            int nextRow = Math.Max(nodes.Count == 0 ? 0 : nodes.Max(n => n.Row), previous == null || previous.Nodes.Count == 0 ? 0 : previous.Nodes.Max(p => p.Row)) + 1;
            var taken = new HashSet<string>(kept);
            foreach (TreeNode n in nodes)
            {
                if (matched.Contains(n)) continue;
                while (taken.Contains(n.Id)) { n.Row = nextRow++; n.Id = MakeId(tree, n.Row, n.Col); }
                taken.Add(n.Id);
            }

            map.Nodes = nodes.OrderBy(n => n.Row).ThenBy(n => n.Col).ToList();
            return map;
        }

        static List<int> Cluster(IEnumerable<int> values, int tolerance)
        {
            var sorted = values.OrderBy(v => v).ToList();
            var centres = new List<int>();
            var current = new List<int>();
            foreach (int v in sorted)
            {
                if (current.Count > 0 && v - current[current.Count - 1] > tolerance) { centres.Add((int)Math.Round(current.Average())); current.Clear(); }
                current.Add(v);
            }
            if (current.Count > 0) centres.Add((int)Math.Round(current.Average()));
            return centres;
        }

        static int NearestIndex(List<int> centres, int v)
        {
            int best = 0;
            for (int i = 1; i < centres.Count; i++) if (Math.Abs(centres[i] - v) < Math.Abs(centres[best] - v)) best = i;
            return best;
        }
    }
}
