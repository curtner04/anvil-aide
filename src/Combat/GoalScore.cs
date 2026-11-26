using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    /// <summary>
    /// The player's ordered stat goals as points (the owner, 2026-11-19: "target 100% crit, then 100% double, then 400% attack speed ... I wouldn't want it to
    /// sacrifice a 20% double item for a 3% crit item just to satisfy crit"). Goal i (0 = first) weighs Step^i and is worth
    /// <c>weight x 100 x min(total, target) / target</c> points, so:
    /// <list type="bullet">
    /// <item>every percent towards a goal counts in proportion to how far it moves that goal, and nothing past the target counts;</item>
    /// <item>a later goal is not ignored: with the default step 0.6, +20% Double Chance towards a 100% goal (12 points) beats +3% Critical Chance towards the
    /// first 100% goal (3 points);</item>
    /// <item>strength from the combat model is added on top by the caller (<see cref="GoalOptions.StrengthWeight"/> x <see cref="StrengthPoints"/>), so a
    /// stat no goal names still counts through damage and survival.</item>
    /// </list>
    /// Skill Cooldown is shown negative in the game and counted by its size.
    /// </summary>
    public static class GoalScore
    {
        /// <summary>Weight of the goal at <paramref name="place"/> (0 = first).</summary>
        public static double Weight(int place, double step) { return Math.Pow(Clamp(step), Math.Max(0, place)); }

        static double Clamp(double step) { return double.IsNaN(step) || step <= 0 ? 0.6 : Math.Min(1, step); }

        /// <summary>The points one goal is worth at a total (percent as shown).</summary>
        public static double Points(StatGoal goal, int place, double step, double total)
        {
            if (goal == null || !(goal.Target > 0)) return 0;
            double v = Math.Abs(total);
            if (double.IsNaN(v)) v = 0;
            return Weight(place, step) * 100.0 * Math.Min(v, goal.Target) / goal.Target;
        }

        /// <summary>The total of every goal's points for a set of stat totals (stat name to percent as shown).</summary>
        public static double Total(IList<StatGoal> goals, double step, Func<string, double> totals)
        {
            if (goals == null || totals == null) return 0;
            double sum = 0;
            for (int i = 0; i < goals.Count; i++) if (goals[i] != null) sum += Points(goals[i], i, step, totals(goals[i].Stat));
            return sum;
        }

        /// <summary>Each goal before and after a change. <paramref name="before"/> and <paramref name="after"/> give a stat's total (percent as shown).</summary>
        public static List<GoalProgress> Progress(IList<StatGoal> goals, double step, Func<string, double> before, Func<string, double> after)
        {
            var list = new List<GoalProgress>();
            if (goals == null) return list;
            for (int i = 0; i < goals.Count; i++)
            {
                StatGoal g = goals[i];
                if (g == null) continue;
                double b = Math.Abs(before(g.Stat)), a = Math.Abs(after(g.Stat));
                list.Add(new GoalProgress
                {
                    Stat = g.Stat, Target = g.Target, Weight = Weight(i, step), Before = b, After = a,
                    PointsBefore = Points(g, i, step, b), PointsAfter = Points(g, i, step, a)
                });
            }
            return list;
        }

        /// <summary>
        /// The goal points an item swap gains (negative: loses): the card's totals with the worn item's substats taken out and the new item's put in.
        /// 0 when there are no goals or no card.
        /// </summary>
        public static double ItemSwapPoints(GoalOptions options, StatCard card, ItemCard worn, ItemCard candidate, out List<GoalProgress> progress)
        {
            progress = new List<GoalProgress>();
            if (options == null || options.Goals == null || options.Goals.Count == 0 || card == null) return 0;
            Func<string, double> before = s => card.Stat(s);
            Func<string, double> after = s => card.Stat(s) - ItemStat(worn, s) + ItemStat(candidate, s);
            progress = Progress(options.Goals, options.Step, before, after);
            return progress.Sum(p => p.PointsAfter - p.PointsBefore);
        }

        static double ItemStat(ItemCard c, string stat)
        {
            double v;
            return c != null && c.Stats != null && stat != null && c.Stats.TryGetValue(stat, out v) ? v : 0;
        }

        /// <summary>The most a damage or survival gain counts for in <see cref="StrengthPoints"/>: doubling (+100%).</summary>
        public const double StrengthCapPercent = 100;

        /// <summary>
        /// Strength as goal points: 100 x the log of the geometric mean of (1 + damage change) and (1 + survival change), each capped at doubling. About one
        /// point per percent for everyday changes, but the combat model's runaway numbers (Lifesteal can make it call you nearly unkillable: +2471% survival in
        /// the 0.4.0 tests) cannot outweigh the goals: doubling both counts 69 points, less than one first goal reached.
        /// </summary>
        public static double StrengthPoints(double dpsPercent, double survPercent)
        {
            return 50.0 * (LogGain(dpsPercent) + LogGain(survPercent));
        }

        static double LogGain(double percent)
        {
            if (double.IsNaN(percent)) return 0;
            return Math.Log(1 + Math.Max(-95, Math.Min(StrengthCapPercent, percent)) / 100.0);
        }

        /// <summary>Combined strength from the two model numbers, percent: sqrt((1 + dps%) x (1 + survivability%)) - 1, as the stat ranking uses.</summary>
        public static double Strength(double dpsPercent, double survPercent)
        {
            return (Math.Sqrt(Math.Max(0, 1 + dpsPercent / 100.0) * Math.Max(0, 1 + survPercent / 100.0)) - 1) * 100.0;
        }

        /// <summary>The goals that moved, as "Critical Chance 82% to 79% (goal 100%)", joined by "; ". Empty when none moved.</summary>
        public static string DescribeChanges(IEnumerable<GoalProgress> progress)
        {
            if (progress == null) return "";
            var inv = CultureInfo.InvariantCulture;
            return string.Join("; ", progress.Where(p => Math.Abs(p.After - p.Before) >= 0.005).Select(p =>
                p.Stat + " " + p.Before.ToString("0.##", inv) + "% to " + p.After.ToString("0.##", inv) + "% (goal " + p.Target.ToString("0.##", inv) + "%)"));
        }
    }
}
