using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Core;
using AnvilAide.Tree;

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

        // ================================================================ the heavy research lined up for the day

        /// <summary>The line-up looks this far ahead for a research day (the owner: "look a couple days in advance").</summary>
        public static readonly TimeSpan PlanAhead = TimeSpan.FromDays(3);
        /// <summary>A research started during the day must end at least this long before the day ends.</summary>
        public static readonly TimeSpan EndMargin = TimeSpan.FromHours(1);
        /// <summary>At most this many node panels are opened per run only to read their research time.</summary>
        public const int PeeksPerRun = 2;

        /// <summary>
        /// The nodes worth reserving: per tree and tier, the open node (unlocked, not maxed, level read) with the lowest level, so at most one per tier
        /// and tree. <paramref name="goalOrder"/> is the position of the tree's first goal (an earlier goal wins a tie).
        /// </summary>
        public static List<LineUpCandidate> Candidates(TreeMap map, int goalOrder)
        {
            var list = new List<LineUpCandidate>();
            if (map == null || map.Nodes == null) return list;
            foreach (var g in map.InOrder().Where(n => !n.Maxed && !n.Locked && !n.LevelUnknown)
                                           .Select(n => new { Node = n, Tier = TechTreeNames.Tier(n.Id) }).Where(x => x.Tier >= 0).GroupBy(x => x.Tier))
            {
                TreeNode n = g.OrderBy(x => x.Node.Level).First().Node;
                list.Add(new LineUpCandidate { Tree = map.Tree, NodeId = n.Id, Name = TechTreeNames.Label(n), Tier = g.Key, Level = n.Level, Length = n.KnownLength, GoalOrder = goalOrder });
            }
            return list;
        }

        /// <summary>The points the clan war reading shows for finishing a node of <paramref name="tier"/> on <paramref name="day"/> ("Finish Tech Tree V Upgrade"); 0 when not read.</summary>
        public static double PointsFor(ClanWarSnapshot war, int day, int tier)
        {
            if (war == null || tier < 0) return 0;
            var rx = new Regex(@"tech\s*tree\s+" + TechTreeNames.TierName(tier) + @"\b", RegexOptions.IgnoreCase);
            IEnumerable<ClanWarAction> rows = Enumerable.Empty<ClanWarAction>();
            if (war.Days != null) rows = rows.Concat(war.Days.Where(d => d != null && d.Day == day && d.Actions != null).SelectMany(d => d.Actions));
            if (war.Day == day && war.TodayActions != null) rows = rows.Concat(war.TodayActions);
            ClanWarAction row = rows.FirstOrDefault(a => a != null && !string.IsNullOrEmpty(a.Name) && rx.IsMatch(a.Name));
            return row == null ? 0 : row.Points;
        }

        /// <summary>
        /// What the idle research slot should do for the research day that starts at <paramref name="dayStart"/> (it may already be running).
        /// <list type="bullet">
        /// <item><description>The heavy research is the highest-tier candidate (an earlier goal's tree wins a tie) that, started now, ends before the day ends.
        /// A candidate whose time is not known yet is read first (<see cref="LineUpAction.Peek"/>) while <paramref name="peeksLeft"/> allows, else passed over.</description></item>
        /// <item><description>During the day, or when it would not be done before the day starts anyway: start it now.</description></item>
        /// <item><description>Otherwise shorter research runs first as long as it ends by <c>dayStart - length</c> (<see cref="LineUpAction.FillFirst"/>). When
        /// none does, the heavy one starts now if it would wait at most <see cref="MaxHold"/> for the day, else research goes on as usual (too early to tell).</description></item>
        /// </list>
        /// </summary>
        public static LineUpDecision Decide(DateTime now, DateTime dayStart, IEnumerable<LineUpCandidate> candidates, int peeksLeft)
        {
            DateTime dayEnd = dayStart + EggPlan.Day;
            if (now >= dayEnd - EndMargin) return LineUpDecision.None("war day is almost over");
            if (dayStart - now > PlanAhead) return LineUpDecision.None("war day starts in more than " + (int)PlanAhead.TotalDays + " days");
            List<LineUpCandidate> ordered = (candidates ?? Enumerable.Empty<LineUpCandidate>()).Where(c => c != null)
                .OrderByDescending(c => c.Tier).ThenBy(c => c.GoalOrder).ToList();
            LineUpCandidate heavy = null;
            foreach (LineUpCandidate c in ordered)
            {
                if (!c.Length.HasValue)
                {
                    if (peeksLeft > 0) return new LineUpDecision { Action = LineUpAction.Peek, Heavy = c, Why = "read the research time of " + c.Name };
                    continue;
                }
                if (c.Length.Value <= TimeSpan.Zero || now + c.Length.Value > dayEnd - EndMargin) continue;
                heavy = c; break;
            }
            if (heavy == null) return LineUpDecision.None(ordered.Count == 0 ? "no open node in the goals' trees" : "no open node can be finished before the war day ends");
            TimeSpan length = heavy.Length.Value;
            DateTime startBy = dayStart - length;
            if (now >= dayStart) return new LineUpDecision { Action = LineUpAction.StartHeavy, Heavy = heavy, StartBy = now, Why = "war day is on and it ends before the day does" };
            if (now >= startBy) return new LineUpDecision { Action = LineUpAction.StartHeavy, Heavy = heavy, StartBy = startBy, Why = "it is time to start it (it ends " + TaskHelpers.Duration(now + length - dayStart) + " into the day)" };
            TimeSpan wait = startBy - now;
            return new LineUpDecision { Action = LineUpAction.FillFirst, Heavy = heavy, StartBy = startBy, HeavyIfNoFill = wait <= MaxHold,
                Why = "research that ends within " + TaskHelpers.Duration(wait) + " runs first" };
        }

        /// <summary>Whether the finished, lined-up research waits for its day: until the day (plus the margin) begins, for at most <see cref="MaxHold"/>.</summary>
        public static bool ShouldHoldLinedUp(DateTime now, DateTime dayStart)
        {
            return now < dayStart + StartMargin && dayStart - now <= MaxHold;
        }

        /// <summary>"Wed 7:00 PM": a time in this PC's time zone, with the weekday because the day can be days away.</summary>
        public static string LocalClock(DateTime utc)
        {
            return DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("ddd h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// One line for people: what is reserved, for which day, and why. <paramref name="clock"/> prints a time (local on the app's pages, UTC in the log).
        /// </summary>
        public static string Describe(ResearchLineUp l, DateTime now, Func<DateTime, string> clock)
        {
            if (l == null) return "";
            string what = l.Name + " (Tech Tree " + TechTreeNames.TierName(l.Tier) + (l.Points > 0 ? ", +" + l.Points.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture) + " war points" : "")
                + ", " + TaskHelpers.Duration(TimeSpan.FromMinutes(l.LengthMinutes)) + ")";
            string day = "war day " + l.Day;
            if (now >= l.DayStartUtc)
                return (l.Started ? "Lined up for " + day + ": " + what + " is running and is claimed as soon as it ends; " : "Reserved for " + day + ": " + what + "; ")
                    + "finished research scores today, so the highest tier that ends before the day does goes next.";
            if (l.Started)
                return "Lined up for " + day + " (starts " + clock(l.DayStartUtc) + "): " + what + " was started so it is ready as the day begins; a finished one is kept unclaimed until then, because the day only counts research claimed on it.";
            return "Reserved for " + day + " (starts " + clock(l.DayStartUtc) + "): " + what + ". It is started by " + clock(l.StartByUtc)
                + " so it is ready as the day begins; until then only research that ends by that time is started.";
        }
    }

    public enum LineUpAction { None, Peek, StartHeavy, FillFirst }

    /// <summary>A node the war-day line-up could reserve (<see cref="ResearchWarPlan.Candidates"/>).</summary>
    public sealed class LineUpCandidate
    {
        public string Tree;
        public string NodeId;
        public string Name;
        public int Tier;
        public int Level;
        /// <summary>Its research time from the current level; null when not seen at this level.</summary>
        public TimeSpan? Length;
        public int GoalOrder;
        public override string ToString() { return Name + " (" + NodeId + ", tier " + (Tier + 1) + ", " + (Length.HasValue ? TaskHelpers.Duration(Length.Value) : "time unknown") + ")"; }
    }

    /// <summary>The answer of <see cref="ResearchWarPlan.Decide"/>.</summary>
    public sealed class LineUpDecision
    {
        public LineUpAction Action;
        /// <summary>The reserved node (Peek: the node whose time to read).</summary>
        public LineUpCandidate Heavy;
        /// <summary>The latest start that has the heavy research ready as the day begins (FillFirst: research started now must end by then).</summary>
        public DateTime StartBy;
        /// <summary>FillFirst: when nothing ends in time, start the heavy research now (it waits at most a day); otherwise go on as usual.</summary>
        public bool HeavyIfNoFill;
        public string Why = "";
        public static LineUpDecision None(string why) { return new LineUpDecision { Action = LineUpAction.None, Why = why }; }
        public override string ToString() { return Action + (Heavy == null ? "" : " " + Heavy) + ": " + Why; }
    }
}
