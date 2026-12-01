using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Tree;
using AnvilAide.Vision;

// Research lined up for a war day (the owner, 2026-11-30: "Research should have an option to line research for the start of a war day where that gives
// points (days 2 and 5 right now)"). A day that scores "Finish Tech Tree I..V Upgrade" counts a research when it is claimed, so a research that finishes
// shortly before such a day is kept unclaimed and claimed as the day begins. The plan's arithmetic, then the scripted run on the live finished-research
// frames (research\live-w11\research-complete). Nothing here touches the emulator.
public static partial class Tests
{
    [TestGroup("ResearchWarPlan")]
    static void ResearchWarPlanTests()
    {
        // ---- the options
        var fresh = new AutomationSettings(); fresh.Normalize();
        Check(!fresh.Research.LineUpForWar && fresh.Research.WarDays.SequenceEqual(new[] { 2, 5 }) && fresh.Research.WarDaysText() == "2, 5", "ResearchOptions: off by default, war days 2 and 5");
        Check(ResearchOptions.ParseWarDays("5 2 2").SequenceEqual(new[] { 2, 5 }) && ResearchOptions.ParseWarDays("4").SequenceEqual(new[] { 4 }), "ResearchOptions: '5 2 2' is days 2 and 5, '4' is day 4");
        Check(ResearchOptions.ParseWarDays("").SequenceEqual(new[] { 2, 5 }) && ResearchOptions.ParseWarDays("0 9").SequenceEqual(new[] { 2, 5 }), "ResearchOptions: nothing usable keeps days 2 and 5");
        var opt = new ResearchOptions { WarDays = new List<int> { 7, 5, 5, 0 } };
        opt.Normalize();
        Check(opt.WarDays.SequenceEqual(new[] { 5 }), "ResearchOptions: days outside 1..6 and repeats are dropped");
        string json = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new ResearchOptions { LineUpForWar = true, WarDays = new List<int> { 2, 5 } });
        ResearchOptions back = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<ResearchOptions>(json);
        Check(back.LineUpForWar && back.WarDays.SequenceEqual(new[] { 2, 5 }), "ResearchOptions: saved and loaded as JSON");

        // ---- which days score research
        Check(ResearchWarPlan.IsResearchObjective("Finish Tech Tree IV Upgrade") && !ResearchWarPlan.IsResearchObjective("Summon Mythic Pet") && !ResearchWarPlan.IsResearchObjective("Spend 1 Gem on Forge"), "ResearchWarPlan: 'Finish Tech Tree IV Upgrade' is a research objective; pets and forge are not");
        int fromReading;
        Check(ResearchWarPlan.Days(null, new[] { 2, 5 }, out fromReading).SequenceEqual(new[] { 2, 5 }) && fromReading == 0, "ResearchWarPlan: no reading, the typed days");
        Func<int, bool, string[], ClanWarDay> dayOf = (n, complete, rows) => new ClanWarDay { Day = n, ActionsComplete = complete, Actions = rows.Select(r => new ClanWarAction { Name = r, Points = 100 }).ToList() };
        var war = new ClanWarSnapshot { InWar = true, Day = 1 };
        war.Days.Add(dayOf(2, true, new[] { "Spend 1,000 Coins on Forge", "Finish Tech Tree I Upgrade", "Finish Tech Tree V Upgrade" }));
        war.Days.Add(dayOf(3, true, new[] { "Hatch Common Egg", "Hatch Rare Egg" }));
        war.Days.Add(dayOf(4, true, new[] { "Finish Tech Tree II Upgrade" }));
        war.Days.Add(dayOf(5, false, new[] { "Spend 1,000 Coins on Forge" }));
        List<int> days = ResearchWarPlan.Days(war, new[] { 2, 3, 5 }, out fromReading);
        Check(days.SequenceEqual(new[] { 2, 4, 5 }) && fromReading == 3, "ResearchWarPlan: read days decide (2 and 4 yes, 3 no), an unread or partly read day falls back to the typed days (5) (" + string.Join(",", days) + ", " + fromReading + " from the reading)");
        var today = new ClanWarSnapshot { InWar = true, Day = 2, TodayComplete = true };
        today.TodayActions.Add(new ClanWarAction { Name = "Summon Common Pet" });
        Check(ResearchWarPlan.Days(today, new[] { 2, 5 }, out fromReading).SequenceEqual(new[] { 5 }) && fromReading == 1, "ResearchWarPlan: today's full list without research takes today out");

        // ---- holding: day 2 starts in 3 hours
        DateTime now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        DateTime start = now.AddHours(3);
        Check(ResearchWarPlan.ShouldHold(now, start, TimeSpan.FromHours(8)), "ResearchWarPlan: an 8h research started now would end after the day starts: keep the finished one");
        Check(!ResearchWarPlan.ShouldHold(now, start, TimeSpan.FromHours(2)), "ResearchWarPlan: a 2h research fits before the day: claim now (that one is kept instead)");
        Check(ResearchWarPlan.ShouldHold(now, start, null) && !ResearchWarPlan.ShouldHold(now, now.AddHours(9), null), "ResearchWarPlan: no length seen: the next is taken as 8h");
        Check(!ResearchWarPlan.ShouldHold(now, now.AddHours(30), TimeSpan.FromDays(3)), "ResearchWarPlan: never kept for more than a day");
        Check(ResearchWarPlan.ShouldHold(start.AddMinutes(1), start, TimeSpan.FromHours(8)) && !ResearchWarPlan.ShouldHold(start.AddMinutes(3), start, TimeSpan.FromHours(8)), "ResearchWarPlan: kept through the 2-minute margin, claimed after it");
        Check(ResearchWarPlan.ClaimAt(start) == start.AddMinutes(2), "ResearchWarPlan: the claim is due 2 minutes into the day");
    }

    [TestGroup("ResearchWarRun")]
    static void ResearchWarRunTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: ResearchWarRun checks skipped"); return; }
        Func<Frame, Rect, Tuple<int, int>> plugBefore = Readers.TechPanelLevelReader;
        Readers.TechPanelLevelReader = null;
        try
        {
            // war day 1 runs for 3 more hours, so day 2 (finished research scores) starts then; the last research took 8 hours
            Func<bool, Action<AutomationSettings>, Action<CoreEnv>, Tuple<ResearchWorld, CoreEnv>> setUp = (lineUp, tweak, knowledge) =>
            {
                Func<bool> closed; Func<int> claimTaps;
                ResearchWorld w = RcWorld(RcLive(RcAfter), () => true, out closed, out claimTaps);
                CoreEnv env = NewResearchEnv(w, false, s => { s.Research.LineUpForWar = lineUp; if (tweak != null) tweak(s); });
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Researching = true;
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                DateTime t = env.Sim.Clock.Now;
                env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = t, InWar = true, Day = 1, DayEndsUtc = t.AddHours(3) };
                env.Ctx.Knowledge.Research = new ResearchStatus { ObservedUtc = t, LastLengthMinutes = 480 };
                if (knowledge != null) knowledge(env);
                return Tuple.Create(w, env);
            };

            // kept: nothing in the tree is tapped, the next run is due as day 2 begins, the Dashboard knows
            {
                var we = setUp(true, null, null);
                ResearchWorld w = we.Item1; CoreEnv env = we.Item2;
                DateTime t = env.Sim.Clock.Now;
                DateTime dayStart = env.Ctx.Knowledge.ClanWar.DayEndsUtc.Value;
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                ResearchStatus r = env.Ctx.Knowledge.Research;
                Check(!w.Claimed && !env.Taps.Contains("TechPanel.Claim") && !env.Taps.Contains("TechPanel.Research") && o.Status == TaskStatus.NothingToDo, "ResearchWarRun: the finished research is kept for war day 2 (" + o.Status + ": " + o.Summary + "; " + Compact(NonSwipe(env)) + ")");
                Check(o.NextDueUtc.HasValue && o.NextDueUtc.Value == ResearchWarPlan.ClaimAt(dayStart), "ResearchWarRun: the next run is due as day 2 begins (" + o.NextDueUtc + ")");
                Check(r != null && r.HeldDay == 2 && r.HeldForUtc == dayStart && !r.Active && r.LastLengthMinutes == 480 && o.Summary.Contains("war day 2"), "ResearchWarRun: the status says which day it waits for and keeps the length seen (" + (r == null ? "none" : r.HeldDay + ", " + r.HeldForUtc + ", " + r.LastLengthMinutes) + ")");
                TasksSafe("Research kept for a war day", env);

                // day 2 has begun: the same research is claimed and the next one started, and its length is remembered
                env.Sim.Clock.Now = ResearchWarPlan.ClaimAt(dayStart).AddSeconds(5);
                o = new ResearchTask().Run(env.Ctx);
                r = env.Ctx.Knowledge.Research;
                Check(w.Claimed && w.Started && o.Status == TaskStatus.Done && env.Taps.Count(x => x == "TechPanel.Claim") == 1, "ResearchWarRun: as day 2 begins the kept research is claimed and the next started (" + o.Status + ": " + o.Summary + ")");
                Check(r != null && r.Active && !r.HeldForUtc.HasValue && r.LastLengthMinutes > 0, "ResearchWarRun: after the claim nothing is held and the new research's length is kept (" + (r == null ? "none" : r.LastLengthMinutes.ToString()) + ")");
                TasksSafe("Research claimed on the war day", env);
            }

            // the next research fits before the day: claimed now, as usual
            {
                var we = setUp(true, null, env => env.Ctx.Knowledge.Research.LastLengthMinutes = 60);
                TaskOutcome o = new ResearchTask().Run(we.Item2.Ctx);
                Check(we.Item1.Claimed && we.Item1.Started, "ResearchWarRun: a 1h next research fits before the day: claimed and started at once (" + o.Summary + ")");
            }
            // the option off: claimed now
            {
                var we = setUp(false, null, null);
                new ResearchTask().Run(we.Item2.Ctx);
                Check(we.Item1.Claimed && we.Item1.Started, "ResearchWarRun: with the option off the finished research is claimed at once");
            }
            // the war reading read day 2's objectives and none is research: claimed now
            {
                var we = setUp(true, null, env => env.Ctx.Knowledge.ClanWar.Days.Add(new ClanWarDay { Day = 2, ActionsComplete = true, Actions = new List<ClanWarAction> { new ClanWarAction { Name = "Summon Common Pet", Points = 50 } } }));
                new ResearchTask().Run(we.Item2.Ctx);
                Check(we.Item1.Claimed, "ResearchWarRun: day 2 without a research objective in the reading: claimed at once");
            }
            // the days typed on the card are only 5: claimed now
            {
                var we = setUp(true, s => s.Research.WarDays = new List<int> { 5 }, null);
                new ResearchTask().Run(we.Item2.Ctx);
                Check(we.Item1.Claimed, "ResearchWarRun: day 2 is not one of the chosen days: claimed at once");
            }
            // no war reading: no calendar, claimed now
            {
                var we = setUp(true, null, env => env.Ctx.Knowledge.ClanWar = null);
                new ResearchTask().Run(we.Item2.Ctx);
                Check(we.Item1.Claimed, "ResearchWarRun: no clan war reading: claimed at once");
            }
        }
        finally { Readers.TechPanelLevelReader = plugBefore; }
    }
}
