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

    // The heavy research reserved for the day (the owner, 2026-12-01: "line up a heavy research (like rank 5) so it's ready at the start of the war day
    // where tech research is rewarded. So it'd have to look a couple days in advance and adjust timers as necessary").
    [TestGroup("ResearchWarLineUp")]
    static void ResearchWarLineUpTests()
    {
        // ---- the option and the tiers
        var fresh = new AutomationSettings(); fresh.Normalize();
        Check(fresh.Research.ReserveForWar, "ResearchOptions: the heavy research is reserved by default (once the line-up is on)");
        ResearchOptions back = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<ResearchOptions>("{\"LineUpForWar\":true}");
        Check(back.LineUpForWar && back.ReserveForWar, "ResearchOptions: settings saved before the option load with it on");
        Check(TechTreeNames.Of("forge:15:1") == "Equipment Sell Price III" && TechTreeNames.Tier("forge:15:1") == 2 && TechTreeNames.TierName(2) == "III", "TechTreeNames: Equipment Sell Price III (forge:15:1) is tier III (" + TechTreeNames.Of("forge:15:1") + ", " + TechTreeNames.Tier("forge:15:1") + ")");
        Check(TechTreeNames.Tier("forge:0:0") == 0 && TechTreeNames.Tier("forge:99:0") == -1 && TechTreeNames.Tier("nonsense") == -1, "TechTreeNames: tier I at the top, -1 for no node");

        // ---- the points of a tier on a day, from the war reading
        var war = new ClanWarSnapshot { InWar = true, Day = 1 };
        war.Days.Add(new ClanWarDay { Day = 2, ActionsComplete = true, Actions = new List<ClanWarAction> {
            new ClanWarAction { Name = "Finish Tech Tree I Upgrade", Points = 920 }, new ClanWarAction { Name = "Finish Tech Tree IV Upgrade", Points = 47800 },
            new ClanWarAction { Name = "Finish Tech Tree V Upgrade", Points = 90700 }, new ClanWarAction { Name = "Finish Tech Tree VI Upgrade", Points = 150000 } } });
        Check(ResearchWarPlan.PointsFor(war, 2, 4) == 90700 && ResearchWarPlan.PointsFor(war, 2, 0) == 920 && ResearchWarPlan.PointsFor(war, 2, 5) == 150000, "ResearchWarPlan: tier V scores 90,700 on day 2, tier I 920, VI not mistaken for V");
        Check(ResearchWarPlan.PointsFor(war, 5, 4) == 0 && ResearchWarPlan.PointsFor(null, 2, 4) == 0, "ResearchWarPlan: an unread day or no reading scores 0 (unknown)");

        // ---- the candidates: per tree and tier the open node with the lowest level; locked, maxed and unread nodes are not
        Func<int, int, int, int, bool, TreeNode> node = (row, col, level, max, locked) => new TreeNode { Id = TreeMap.MakeId("forge", row, col), Row = row, Col = col, Level = level, Max = max, Locked = locked };
        var map = new TreeMap { Tree = "forge" };
        map.Nodes.Add(node(0, 0, 5, 5, false));            // tier I, maxed
        map.Nodes.Add(node(0, 2, 3, 5, false));            // tier I
        map.Nodes.Add(node(15, 1, 1, 5, false));           // tier III, level 1
        map.Nodes.Add(node(14, 0, 0, 5, false));           // tier III, level 0: wins tier III
        map.Nodes.Add(node(28, 0, 0, 5, true));            // tier V, locked
        map.Nodes.Add(node(29, 1, -1, 5, false));          // tier V, level unread
        map.Nodes[3].LengthMinutes = 600; map.Nodes[3].LengthLevel = 0;
        map.Nodes[1].LengthMinutes = 90; map.Nodes[1].LengthLevel = 2;   // seen at an older level: unknown now
        List<LineUpCandidate> cands = ResearchWarPlan.Candidates(map, 0);
        Check(cands.Count == 2 && cands.Any(c => c.NodeId == "forge:0:2" && c.Tier == 0 && !c.Length.HasValue) && cands.Any(c => c.NodeId == "forge:14:0" && c.Tier == 2 && c.Length == TimeSpan.FromMinutes(600)),
            "ResearchWarPlan: candidates are one open node per tier, its time only when seen at its level (" + string.Join("; ", cands) + ")");
        TreeMap again = TreeMap.FromJson(map.ToJson());
        Check(again.Find("forge:14:0").KnownLength == TimeSpan.FromMinutes(600) && again.Find("forge:0:2").LengthLevel == 2, "TreeMap: research times are saved with the map");

        // ---- deciding: day 2 starts in 30 hours
        DateTime now = new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc);
        DateTime dayStart = now.AddHours(30);
        Func<string, int, double?, int, LineUpCandidate> cand = (id, tier, hours, goal) => new LineUpCandidate { Tree = id.Split(':')[0], NodeId = id, Name = id, Tier = tier, Length = hours.HasValue ? TimeSpan.FromHours(hours.Value) : (TimeSpan?)null, GoalOrder = goal };

        LineUpDecision d = ResearchWarPlan.Decide(now, dayStart, new[] { cand("forge:1:0", 0, 1, 0), cand("power:30:0", 4, 20, 1), cand("spt:20:0", 2, 6, 2) }, 2);
        Check(d.Action == LineUpAction.FillFirst && d.Heavy.NodeId == "power:30:0" && d.StartBy == dayStart.AddHours(-20) && d.HeavyIfNoFill,
            "ResearchWarPlan: the tier V node (20h) is reserved and starts by 20h before the day; shorter research first (" + d + ")");
        d = ResearchWarPlan.Decide(now, dayStart, new[] { cand("forge:1:0", 0, 1, 0), cand("power:30:0", 4, null, 1) }, 2);
        Check(d.Action == LineUpAction.Peek && d.Heavy.NodeId == "power:30:0", "ResearchWarPlan: a higher tier whose time is not known is read first (" + d + ")");
        d = ResearchWarPlan.Decide(now, dayStart, new[] { cand("forge:1:0", 0, 1, 0), cand("power:30:0", 4, null, 1) }, 0);
        Check(d.Action == LineUpAction.FillFirst && d.Heavy.NodeId == "forge:1:0", "ResearchWarPlan: no reads left: the best known node (" + d + ")");
        d = ResearchWarPlan.Decide(now, dayStart, new[] { cand("power:30:0", 4, 60, 1), cand("spt:20:0", 2, 6, 2) }, 2);
        Check(d.Action == LineUpAction.FillFirst && d.Heavy.NodeId == "spt:20:0", "ResearchWarPlan: a 60h tier V cannot end before the day ends: the tier III one (" + d + ")");
        d = ResearchWarPlan.Decide(now, dayStart, new[] { cand("power:30:0", 4, 20, 1), cand("forge:30:0", 4, 18, 0) }, 2);
        Check(d.Heavy.NodeId == "forge:30:0", "ResearchWarPlan: the same tier: the earlier goal's tree (" + d + ")");
        d = ResearchWarPlan.Decide(now, dayStart, new[] { cand("power:30:0", 4, 34, 1) }, 2);
        Check(d.Action == LineUpAction.StartHeavy && d.Heavy.NodeId == "power:30:0", "ResearchWarPlan: 34h, the day is 30h away: start it now, it ends 4h into the day (" + d + ")");
        d = ResearchWarPlan.Decide(now, now.AddHours(50), new[] { cand("power:30:0", 4, 20, 1) }, 2);
        Check(d.Action == LineUpAction.FillFirst && !d.HeavyIfNoFill, "ResearchWarPlan: 30h to spare: when nothing short fits, research goes on as usual (" + d + ")");
        d = ResearchWarPlan.Decide(now, now.AddDays(4), new[] { cand("power:30:0", 4, 20, 1) }, 2);
        Check(d.Action == LineUpAction.None, "ResearchWarPlan: the day is 4 days away: not yet (" + d + ")");
        d = ResearchWarPlan.Decide(dayStart.AddHours(2), dayStart, new[] { cand("power:30:0", 4, 20, 1), cand("spt:20:0", 2, 6, 2) }, 2);
        Check(d.Action == LineUpAction.StartHeavy && d.Heavy.NodeId == "power:30:0", "ResearchWarPlan: during the day: the tier V that ends 2h before the day does (" + d + ")");
        d = ResearchWarPlan.Decide(dayStart.AddHours(10), dayStart, new[] { cand("power:30:0", 4, 20, 1), cand("spt:20:0", 2, 6, 2) }, 2);
        Check(d.Action == LineUpAction.StartHeavy && d.Heavy.NodeId == "spt:20:0", "ResearchWarPlan: 14h of the day left: the 6h tier III (" + d + ")");
        d = ResearchWarPlan.Decide(dayStart.AddHours(23.5), dayStart, new[] { cand("spt:20:0", 2, 0.2, 2) }, 2);
        Check(d.Action == LineUpAction.None, "ResearchWarPlan: the day is almost over (" + d + ")");
        d = ResearchWarPlan.Decide(now, dayStart, new LineUpCandidate[0], 2);
        Check(d.Action == LineUpAction.None, "ResearchWarPlan: no open node: nothing reserved");

        // ---- holding the reserved research, and the status line
        Check(ResearchWarPlan.ShouldHoldLinedUp(dayStart.AddHours(-20), dayStart) && ResearchWarPlan.ShouldHoldLinedUp(dayStart.AddMinutes(1), dayStart), "ResearchWarPlan: the reserved research is kept up to a day, through the margin");
        Check(!ResearchWarPlan.ShouldHoldLinedUp(dayStart.AddHours(-25), dayStart) && !ResearchWarPlan.ShouldHoldLinedUp(dayStart.AddMinutes(3), dayStart), "ResearchWarPlan: not for more than a day, not after the margin");
        var l = new ResearchLineUp { Day = 2, DayStartUtc = dayStart, Tree = "power", NodeId = "power:30:0", Name = "Belt Bonus V", Tier = 4, Points = 90700, LengthMinutes = 1200, StartByUtc = dayStart.AddHours(-20) };
        Func<DateTime, string> clock = t => t.ToString("HH:mm");
        string line = ResearchWarPlan.Describe(l, now, clock);
        Check(line.Contains("Reserved for war day 2") && line.Contains("Belt Bonus V") && line.Contains("Tech Tree V") && line.Contains("+90,700 war points") && line.Contains("started by 04:00") && line.Contains("starts 00:00"),
            "ResearchWarPlan: the reservation says what, which day, its points and when it starts (" + line + ")");
        l.Started = true;
        line = ResearchWarPlan.Describe(l, now, clock);
        Check(line.Contains("Lined up for war day 2") && line.Contains("kept unclaimed"), "ResearchWarPlan: once started it says it is kept for the day (" + line + ")");
        string json = AnvilAide.Core.Json.Serialize(new ResearchStatus { LineUp = l });
        ResearchStatus st;
        Check(AnvilAide.Core.Json.TryDeserialize(json, out st) && st.LineUp != null && st.LineUp.Started && st.LineUp.Tier == 4 && st.LineUp.DayStartUtc == dayStart, "ResearchStatus: the line-up is saved with the status");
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
                CoreEnv env = NewResearchEnv(w, false, s => { s.Research.LineUpForWar = lineUp; s.Research.ReserveForWar = false; if (tweak != null) tweak(s); });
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
