using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Tasks;

namespace AnvilAide.Engine
{
    /// <summary>
    /// The order a round runs its due tasks in (DESIGN section 8). Normally <see cref="TaskIds.Priority"/>; with Settings > Safety >
    /// "Randomize task order" (<see cref="Core.AutomationSettings.RandomizeTaskOrder"/>) a fresh shuffle each round,
    /// always behind <see cref="AlwaysFirst"/>.
    /// </summary>
    public static class TaskOrder
    {
        /// <summary>
        /// My stats goes before every other task of its round, shuffled or not (the owner, 2026-12-23: "I want my stats to always be the number one
        /// priority"). It reads the own stat card, and PvP odds, Auto forge gear's Equip/Sell, the forge upgrade, the pet and mount picks and the clan scan
        /// (which finds you in the member list by the card's name) all decide on it. Before 0.6.23 only those card readers waited for it, so a
        /// shuffled round could put Clan war, Eggs or the rewards ahead of it.
        /// </summary>
        public const string AlwaysFirst = TaskIds.OwnCard;

        /// <summary>True when <paramref name="first"/> must run before <paramref name="then"/> in a round that has both.</summary>
        public static bool Precedes(string first, string then) { return first == AlwaysFirst && then != AlwaysFirst; }

        /// <summary>Priority rank: the index in <see cref="TaskIds.Priority"/>, unknown ids last.</summary>
        public static int Rank(string id)
        {
            int i = Array.IndexOf(TaskIds.Priority, id);
            return i < 0 ? TaskIds.Priority.Length : i;
        }

        /// <summary>
        /// A random order of <paramref name="tasks"/> that keeps <see cref="Precedes"/>: each step picks uniformly among the tasks whose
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
                if (ready.Count == 0) ready = left.ToList();   // cannot happen while Precedes has no cycle; never loop forever
                ITask pick = ready[Pick(ready.Count, random)];
                result.Add(pick);
                left.Remove(pick);
            }
            return result;
        }

        /// <summary>
        /// Adds <paramref name="task"/> to a round's list that is already in order (a task the round itself makes due: My stats after a power
        /// change, the forge upgrade when its timer is gone). Off: the list is sorted by priority again, as before. On: the task goes to a random
        /// place after every task it must follow and before every task it must precede, so My stats stays first.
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
            if (hi < lo) hi = lo;   // only with a list that already broke the order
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
