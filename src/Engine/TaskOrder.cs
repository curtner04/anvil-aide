using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Tasks;

namespace AnvilAide.Engine
{
    /// <summary>
    /// The order a round runs its due tasks in (DESIGN section 8). Normally <see cref="TaskIds.Priority"/>; with Settings > Safety >
    /// "Randomize task order" (<see cref="Core.AutomationSettings.RandomizeTaskOrder"/>) a fresh shuffle each round, but never one that
    /// breaks an order a task depends on (<see cref="MustRunBefore"/>).
    /// </summary>
    public static class TaskOrder
    {
        /// <summary>
        /// Orders a task depends on, as (first, then) pairs: the first runs before the second whenever both are in the same round. My stats
        /// reads the own stat card, and PvP odds, Auto forge gear's Equip/Sell, the pet plan and the clan scan (which finds you in the member
        /// list by the card's name) all need it fresh in the round that runs them (DESIGN section 8, Wave 4). The forge upgrade too: its Auto Forge fills
        /// the game's stack of kept items, and a card older than the refresh interval and an hour stopped it there with the gear unsold (live 2026-12-02 08:39).
        /// </summary>
        public static readonly string[][] MustRunBefore =
        {
            new[] { TaskIds.OwnCard, TaskIds.ForgeUpgrade },
            new[] { TaskIds.OwnCard, TaskIds.Pets },
            new[] { TaskIds.OwnCard, TaskIds.Mounts },
            new[] { TaskIds.OwnCard, TaskIds.Pvp },
            new[] { TaskIds.OwnCard, TaskIds.Forge },
            new[] { TaskIds.OwnCard, TaskIds.Clan },
        };

        /// <summary>True when <paramref name="first"/> must run before <paramref name="then"/> in a round that has both.</summary>
        public static bool Precedes(string first, string then)
        {
            foreach (var p in MustRunBefore) if (p[0] == first && p[1] == then) return true;
            return false;
        }

        /// <summary>Priority rank: the index in <see cref="TaskIds.Priority"/>, unknown ids last.</summary>
        public static int Rank(string id)
        {
            int i = Array.IndexOf(TaskIds.Priority, id);
            return i < 0 ? TaskIds.Priority.Length : i;
        }

        /// <summary>
        /// A random order of <paramref name="tasks"/> that keeps <see cref="MustRunBefore"/>: each step picks uniformly among the tasks whose
        /// predecessors (those in the list) have all been placed, so every allowed order can come up. <paramref name="random"/> is uniform in
        /// [0, 1); null or a broken value picks the first candidate. Returns a new list; the input is not changed.
        /// </summary>
        public static List<ITask> Shuffle(IList<ITask> tasks, Func<double> random)
        {
            var left = (tasks ?? new ITask[0]).Where(t => t != null).ToList();
            var result = new List<ITask>(left.Count);
            while (left.Count > 0)
            {
                var ready = left.Where(t => !left.Any(o => !ReferenceEquals(o, t) && Precedes(o.Id, t.Id))).ToList();
                if (ready.Count == 0) ready = left.ToList();   // cannot happen with an acyclic table; never loop forever
                ITask pick = ready[Pick(ready.Count, random)];
                result.Add(pick);
                left.Remove(pick);
            }
            return result;
        }

        /// <summary>
        /// Adds <paramref name="task"/> to a round's list that is already in order (a task the round itself makes due: My stats after a power
        /// change, the forge upgrade when its timer is gone). Off: the list is sorted by priority again, as before. On: the task goes to a random
        /// place after every task it must follow and before every task it must precede, so the shuffle and the dependencies both hold.
        /// </summary>
        public static void Insert(List<ITask> list, ITask task, bool randomize, Func<double> random)
        {
            if (list == null || task == null || list.Contains(task)) return;
            if (!randomize)
            {
                list.Add(task);
                Sort(list);
                return;
            }
            int lo = 0, hi = list.Count;
            for (int i = 0; i < list.Count; i++)
            {
                if (Precedes(list[i].Id, task.Id)) lo = Math.Max(lo, i + 1);
                if (Precedes(task.Id, list[i].Id)) hi = Math.Min(hi, i);
            }
            if (hi < lo) hi = lo;   // only with a list that already broke the table
            list.Insert(lo + Pick(hi - lo + 1, random), task);
        }

        /// <summary>Stable sort by <see cref="TaskIds.Priority"/> (unknown ids last, in their current order).</summary>
        public static void Sort(List<ITask> list)
        {
            if (list == null) return;
            var sorted = list.Select((t, i) => new { t, i }).OrderBy(x => Rank(x.t.Id)).ThenBy(x => x.i).Select(x => x.t).ToList();
            list.Clear();
            list.AddRange(sorted);
        }

        static int Pick(int count, Func<double> random)
        {
            if (count <= 1) return 0;
            double r = random == null ? 0 : random();
            if (double.IsNaN(r) || r < 0) r = 0; else if (r >= 1) r = 0.999999;
            return Math.Min(count - 1, (int)(r * count));
        }
    }
}
