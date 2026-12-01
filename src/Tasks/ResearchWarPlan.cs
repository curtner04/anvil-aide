using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Core;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// The arithmetic behind <see cref="ResearchOptions.LineUpForWar"/> (the owner, 2026-11-30: "line research for the start of a war day where that gives
    /// points (days 2 and 5 right now)"). A war day scores finished research ("Finish Tech Tree I..V Upgrade"), and a research counts when it is claimed,
    /// so a research that finishes shortly before such a day is kept unclaimed and claimed as the day begins. The war's calendar is <see cref="EggPlan"/>'s.
    /// No input, no screen: <see cref="ResearchTask"/> asks, tests check.
    /// </summary>
    public static class ResearchWarPlan
    {
        /// <summary>The claim waits this long past the day's start: the start is worked out from the war page's countdown, so a minute either way is normal.</summary>
        public static readonly TimeSpan StartMargin = TimeSpan.FromMinutes(2);
        /// <summary>A finished research is never kept for longer than this: the research slot stands still meanwhile.</summary>
        public static readonly TimeSpan MaxHold = TimeSpan.FromDays(1);
        /// <summary>How long the next research is taken to be when no research length was seen yet.</summary>
        public static readonly TimeSpan UnknownNext = TimeSpan.FromHours(8);

        static readonly Regex Objective = new Regex(@"\b(tech\s*tree|research)\b", RegexOptions.IgnoreCase);

        /// <summary>True for a war objective that is about finishing research ("Finish Tech Tree IV Upgrade").</summary>
        public static bool IsResearchObjective(string name)
        {
            return !string.IsNullOrEmpty(name) && Objective.IsMatch(name);
        }

        /// <summary>
        /// The war days that score finished research. A day whose objectives the clan war reading has read counts when one of them is about research;
        /// a day it has not read counts when it is one of <paramref name="typed"/> (the Research card's days). <paramref name="fromReading"/> says how many
        /// days came from the reading.
        /// </summary>
        public static List<int> Days(ClanWarSnapshot war, IList<int> typed, out int fromReading)
        {
            fromReading = 0;
            var read = new Dictionary<int, bool>();
            if (war != null)
            {
                if (war.Days != null)
                    foreach (ClanWarDay d in war.Days)
                    {
                        if (d == null || d.Day < 1 || d.Day > 6 || d.Actions == null || d.Actions.Count == 0) continue;
                        bool research = d.Actions.Any(a => a != null && IsResearchObjective(a.Name));
                        // a list read only in part says yes when a research row was seen, and nothing otherwise
                        if (research || d.ActionsComplete) read[d.Day] = research || (read.ContainsKey(d.Day) && read[d.Day]);
                    }
                if (war.InWar && !war.Ended && war.Day >= 1 && war.Day <= 6 && war.TodayActions != null && war.TodayActions.Count > 0)
                {
                    bool research = war.TodayActions.Any(a => a != null && IsResearchObjective(a.Name));
                    if (research || war.TodayComplete) read[war.Day] = research || (read.ContainsKey(war.Day) && read[war.Day]);
                }
            }
            var days = new List<int>();
            for (int day = 1; day <= 6; day++)
            {
                bool research;
                if (read.TryGetValue(day, out research)) { fromReading++; if (research) days.Add(day); }
                else if (typed != null && typed.Contains(day)) days.Add(day);
            }
            return days;
        }

        /// <summary>
        /// Whether a research that is finished at <paramref name="now"/> should wait for the war day starting at <paramref name="dayStart"/> instead of being
        /// claimed: the day (with <see cref="StartMargin"/>) has not begun, it begins within <see cref="MaxHold"/>, and the next research started now
        /// (<paramref name="nextLength"/>, or <see cref="UnknownNext"/>) would not be finished before it begins, so this is the last research that could be
        /// claimed as the day starts.
        /// </summary>
        public static bool ShouldHold(DateTime now, DateTime dayStart, TimeSpan? nextLength)
        {
            if (now >= dayStart + StartMargin) return false;
            if (dayStart - now > MaxHold) return false;
            if (now >= dayStart) return true;   // inside the margin: a minute or two more
            TimeSpan next = nextLength.HasValue && nextLength.Value > TimeSpan.Zero ? nextLength.Value : UnknownNext;
            return now + next > dayStart;
        }

        /// <summary>When a kept research is claimed: the day's start plus the margin.</summary>
        public static DateTime ClaimAt(DateTime dayStart) { return dayStart + StartMargin; }
    }
}
