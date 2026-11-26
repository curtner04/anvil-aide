using System;
using System.Collections.Generic;
using System.Linq;

namespace AnvilAide.Tree
{
    /// <summary>the owner's three research modes (DESIGN.md section 6.7), chosen per tree.</summary>
    public enum ResearchMode
    {
        /// <summary>Drive one chosen node until it is maxed.</summary>
        FocusNode,
        /// <summary>Research the first node (tree order) at the tree's lowest level, so every node reaches 1/5 before any reaches 2/5, and so on.</summary>
        LevelSweep,
        /// <summary>Research the first node in tree order (top to bottom, left to right) that can still be upgraded.</summary>
        FirstAvailable,
    }

    public enum PlanStatus
    {
        /// <summary>Research <see cref="PlanResult.Node"/> next.</summary>
        Pick,
        /// <summary>Every node of the tree is maxed.</summary>
        TreeComplete,
        /// <summary>Focus mode: the focus node is maxed ("Focus node maxed - pick another").</summary>
        FocusMaxed,
        /// <summary>Focus mode: the focus node is locked; a prerequisite has no level yet. Nothing to research for this focus.</summary>
        FocusLocked,
        /// <summary>Focus mode: no focus node was chosen, or its id is not in the map.</summary>
        FocusMissing,
        /// <summary>Some candidate node has no level reading: survey the tree again (the planner never guesses).</summary>
        NeedsRescan,
        /// <summary>Nodes can still be upgraded in principle but every one of them is locked or excluded right now.</summary>
        NothingAvailable,
        /// <summary>A node shows "Complete": claim it (verified claim button on its panel) before starting anything.</summary>
        ClaimFirst,
        /// <summary>A node of this tree is being researched (timer bar under its label): nothing can be started until it finishes.</summary>
        InProgress,
    }

    public sealed class PlanResult
    {
        public PlanStatus Status;
        /// <summary>The node to research (only for <see cref="PlanStatus.Pick"/>; also the focus node for FocusMaxed/FocusLocked).</summary>
        public TreeNode Node;
        /// <summary>A sentence for logs and the UI.</summary>
        public string Reason = "";
        /// <summary>For level sweep: the level the sweep is working on (the lowest level among unlocked, unmaxed nodes), otherwise -1.</summary>
        public int SweepLevel = -1;

        public bool HasNode { get { return Status == PlanStatus.Pick && Node != null; } }
        public override string ToString() { return Status + (Node != null ? " " + Node.Id : "") + " - " + Reason; }
    }

    /// <summary>
    /// Chooses the next node to research from a <see cref="TreeMap"/>. Pure logic over the map: no screen, no device.
    /// <list type="bullet">
    /// <item><description>A node is <b>maxed</b> when its label said Max (or level == max): never picked.</description></item>
    /// <item><description>A node is <b>locked</b> when its ring is white/grey: never picked (nodes unlock when a prerequisite gets a level).</description></item>
    /// <item><description><b>Level sweep</b>: among unlocked, unmaxed nodes L = the lowest level; the first node in tree order at level L.
    /// Locked nodes join the sweep as soon as they unlock (at level 0, so they are researched before anything reaches L+1).</description></item>
    /// <item><description><b>First available</b>: the first unlocked, unmaxed node in tree order.</description></item>
    /// <item><description><b>Focus</b>: the chosen node while it is unlocked and below its maximum.</description></item>
    /// </list>
    /// Unread levels are never guessed: a candidate without a level makes the result <see cref="PlanStatus.NeedsRescan"/>.
    /// </summary>
    public static class ResearchPlanner
    {
        /// <param name="exclude">Node ids to skip for now (for example a node whose research could not be started because of its cost).</param>
        public static PlanResult Next(TreeMap map, ResearchMode mode, string focusId = null, ISet<string> exclude = null)
        {
            if (map == null || map.Nodes == null) return new PlanResult { Status = PlanStatus.NeedsRescan, Reason = "no tree map yet" };
            List<TreeNode> ordered = map.InOrder();

            // A finished research must be claimed before anything else (its level only counts after the claim); a running one blocks a new start.
            TreeNode finished = ordered.FirstOrDefault(n => n.Complete);
            if (finished != null) return new PlanResult { Status = PlanStatus.ClaimFirst, Node = finished, Reason = "research of " + TechTreeNames.Describe(finished) + " is complete: claim it first" };
            TreeNode running = ordered.FirstOrDefault(n => n.Researching);
            if (running != null) return new PlanResult { Status = PlanStatus.InProgress, Node = running, Reason = TechTreeNames.Describe(running) + " is being researched" };

            if (mode == ResearchMode.FocusNode)
            {
                if (string.IsNullOrEmpty(focusId)) return new PlanResult { Status = PlanStatus.FocusMissing, Reason = "no focus node chosen" };
                TreeNode focus = map.Find(focusId);
                if (focus == null) return new PlanResult { Status = PlanStatus.FocusMissing, Reason = "focus node " + focusId + " is not in the " + map.Tree + " tree map" };
                if (focus.Maxed) return new PlanResult { Status = PlanStatus.FocusMaxed, Node = focus, Reason = "Focus node maxed - pick another" };
                if (focus.Locked) return new PlanResult { Status = PlanStatus.FocusLocked, Node = focus, Reason = "focus node " + TechTreeNames.Describe(focus) + " is locked (a prerequisite has no level yet)" };
                if (focus.LevelUnknown) return new PlanResult { Status = PlanStatus.NeedsRescan, Node = focus, Reason = "level of focus node " + TechTreeNames.Describe(focus) + " is unreadable" };
                if (exclude != null && exclude.Contains(focus.Id)) return new PlanResult { Status = PlanStatus.NothingAvailable, Node = focus, Reason = "focus node " + TechTreeNames.Describe(focus) + " is excluded for now" };
                return new PlanResult { Status = PlanStatus.Pick, Node = focus, Reason = "focus " + TechTreeNames.Describe(focus) + " at level " + focus.Level };
            }

            var open = new List<TreeNode>();       // unlocked, unmaxed, not excluded
            bool anyUnmaxed = false;
            foreach (TreeNode n in ordered)
            {
                if (n.Maxed) continue;
                anyUnmaxed = true;
                if (n.Locked) continue;
                if (exclude != null && exclude.Contains(n.Id)) continue;
                open.Add(n);
            }
            if (!anyUnmaxed) return new PlanResult { Status = PlanStatus.TreeComplete, Reason = "every node of the " + map.Tree + " tree is maxed" };

            TreeNode unreadable = open.FirstOrDefault(n => n.LevelUnknown);
            if (unreadable != null && mode == ResearchMode.LevelSweep)
                return new PlanResult { Status = PlanStatus.NeedsRescan, Node = unreadable, Reason = "level of " + TechTreeNames.Describe(unreadable) + " is unreadable; a sweep needs every level" };
            if (open.Count == 0) return new PlanResult { Status = PlanStatus.NothingAvailable, Reason = "every unmaxed node is locked or excluded" };

            if (mode == ResearchMode.FirstAvailable)
            {
                TreeNode first = open[0];
                if (first.LevelUnknown) return new PlanResult { Status = PlanStatus.NeedsRescan, Node = first, Reason = "level of " + TechTreeNames.Describe(first) + " is unreadable" };
                return new PlanResult { Status = PlanStatus.Pick, Node = first, Reason = "first available node " + TechTreeNames.Describe(first) + " at level " + first.Level };
            }

            int lowest = open.Min(n => n.Level);
            TreeNode pick = open.First(n => n.Level == lowest);
            return new PlanResult { Status = PlanStatus.Pick, Node = pick, SweepLevel = lowest, Reason = "sweep level " + lowest + ": first node at that level is " + TechTreeNames.Describe(pick) };
        }
    }
}
