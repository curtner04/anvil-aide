using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Tasks;

// The owner, 2026-11-19: Settings > Safety > "Randomize task order", off by default. Each round runs its due tasks in a shuffled order, but keeps
// every order a task depends on (My stats before the tasks that read the stat card) and the "I'm playing" pause. Fakes and fixtures only:
// EnTask, the engine rig on FakeDevice and the 02-home capture; nothing here reaches an emulator.
public static partial class Tests
{
    static readonly string[] ToAll = { "ownCard", "forgeUpgrade", "rewards", "research", "eggs", "pets", "dungeons", "pvp", "forge", "clan", "clanWar" };

    /// <summary>A repeatable stand-in for the random source: the given draws in turn, then round again.</summary>
    static Func<double> ToDraws(params double[] draws) { int i = 0; return () => draws[i++ % draws.Length]; }

    static List<ITask> ToTasks(params string[] ids) { return ids.Select(id => (ITask)new EnTask(id)).ToList(); }

    static string ToIds(IEnumerable<ITask> tasks) { return string.Join(",", tasks.Select(t => t.Id)); }

    /// <summary>The first broken dependency in an order, or null when every (first, then) pair holds.</summary>
    static string ToBroken(IList<ITask> order)
    {
        var ids = order.Select(t => t.Id).ToList();
        foreach (var p in TaskOrder.MustRunBefore)
        {
            int a = ids.IndexOf(p[0]), b = ids.IndexOf(p[1]);
            if (a >= 0 && b >= 0 && a > b) return p[1] + " ran before " + p[0];
        }
        return null;
    }

    static void ToEnableAll(Settings s)
    {
        AutomationSettings a = s.Automation;
        a.Rewards.CollectOffline = true; a.Research.Enabled = true; a.Eggs.Enabled = true; a.ForgeUpgrade.Enabled = true; a.OwnCard.Enabled = true;
        a.Pvp.ScanEnabled = true; a.Clan.Enabled = true;
    }

    [TestGroup("TaskOrder")]
    static void TaskOrderTests()
    {
        // ---- the setting: off by default, old files load with it off, it survives Clone and the settings file (Export / import carries settings.json)
        Check(!new AutomationSettings().RandomizeTaskOrder, "Randomize task order is off by default");
        var old = Json.Deserialize<AutomationSettings>("{\"DryRun\":false}");
        Check(old != null && !old.RandomizeTaskOrder, "A settings file from before the option loads with it off");
        var on = new AutomationSettings { RandomizeTaskOrder = true };
        Check(on.Clone().RandomizeTaskOrder, "Clone keeps it on");
        Check(Json.Serialize(on).Contains("\"RandomizeTaskOrder\":true"), "It is written to the settings file by name");
        {
            var saved = new Settings();
            saved.Automation.RandomizeTaskOrder = true;
            var back = Json.Deserialize<Settings>(Json.Serialize(saved));
            Check(back != null && back.Automation.RandomizeTaskOrder, "A whole settings file round trip (what Export / import moves) keeps it on");
            back.Automation.Normalize();
            Check(back.Automation.RandomizeTaskOrder, "Normalize leaves it alone");
        }

        // ---- the dependency table
        Check(TaskOrder.Precedes("ownCard", "pvp") && TaskOrder.Precedes("ownCard", "forge") && TaskOrder.Precedes("ownCard", "pets") && TaskOrder.Precedes("ownCard", "clan")
            && TaskOrder.Precedes("ownCard", "forgeUpgrade"), "My stats comes before the forge upgrade, PvP, Auto forge gear, Pets and Clan");
        Check(!TaskOrder.Precedes("pvp", "ownCard") && !TaskOrder.Precedes("eggs", "research"), "Nothing else is tied");
        foreach (var p in TaskOrder.MustRunBefore)
            Check(TaskOrder.Rank(p[0]) < TaskOrder.Rank(p[1]), "The fixed priority order already keeps " + p[0] + " before " + p[1]);

        // ---- Shuffle keeps every dependency, uses the draws, and can reach every allowed order
        {
            var tasks = ToTasks(ToAll);
            Equal(ToIds(tasks), ToIds(TaskOrder.Shuffle(tasks, () => 0)), "Draws of 0 always pick the first ready task: the priority order");
            Equal(string.Join(",", ToAll), ToIds(tasks), "Shuffle returns a new list and leaves the input alone");
            // the last ready task each time: the five card readers are not ready until My stats has gone, so they come last
            Equal("clanWar,dungeons,eggs,research,rewards,ownCard,clan,forge,pvp,pets,forgeUpgrade", ToIds(TaskOrder.Shuffle(tasks, () => 0.999)),
                "Draws near 1 pick the last ready task, and My stats still comes first among the card readers");
            var rng = new Random(20261119);
            var seen = new HashSet<string>();
            bool ownCardNotFirstOfAll = false, pvpBeforeEggs = false;
            for (int i = 0; i < 400; i++)
            {
                var order = TaskOrder.Shuffle(tasks, () => rng.NextDouble());
                string broken = ToBroken(order);
                if (broken != null) { Check(false, "A shuffle broke a dependency: " + broken + " (" + ToIds(order) + ")"); break; }
                Check(order.Count == tasks.Count && order.Distinct().Count() == tasks.Count, "A shuffle keeps every task once");
                seen.Add(ToIds(order));
                var ids = order.Select(t => t.Id).ToList();
                if (ids[0] != "ownCard" && ids.IndexOf("ownCard") > 0) ownCardNotFirstOfAll = true;
                if (ids.IndexOf("pvp") < ids.IndexOf("eggs")) pvpBeforeEggs = true;
            }
            Check(seen.Count > 300, "400 shuffles give many different orders (" + seen.Count + ")");
            Check(ownCardNotFirstOfAll && pvpBeforeEggs, "Tasks really move: My stats is not pinned to the front and PvP can run before Eggs");

            // every allowed order of a small set comes up: ownCard, pvp, eggs has 3 orders with ownCard before pvp
            var small = ToTasks("ownCard", "pvp", "eggs");
            var orders = new HashSet<string>();
            var r2 = new Random(7);
            for (int i = 0; i < 200; i++) orders.Add(ToIds(TaskOrder.Shuffle(small, () => r2.NextDouble())));
            Equal("eggs,ownCard,pvp|ownCard,eggs,pvp|ownCard,pvp,eggs", string.Join("|", orders.OrderBy(o => o, StringComparer.Ordinal)), "All three allowed orders of My stats, PvP, Eggs come up, and none with PvP first");

            Equal("", ToIds(TaskOrder.Shuffle(new List<ITask>(), () => 0.5)), "An empty round stays empty");
            Equal("eggs,research", ToIds(TaskOrder.Shuffle(ToTasks("eggs", "research"), () => double.NaN)), "A broken draw picks the first ready task instead of throwing");
            Equal("pvp,clan", ToIds(TaskOrder.Shuffle(ToTasks("pvp", "clan"), () => 0)), "Card readers without My stats in the round are free to run");
        }

        // ---- Insert: a task the round itself makes due mid-way (My stats after a power change, the forge upgrade)
        {
            var list = ToTasks("rewards", "eggs", "pvp", "clan");
            var own = new EnTask("ownCard");
            TaskOrder.Insert(list, own, false, () => 0.999);
            Equal("ownCard,rewards,eggs,pvp,clan", ToIds(list), "Off: the added task takes its priority place, whatever the draw");

            foreach (double d in new[] { 0.0, 0.5, 0.999 })
            {
                var shuffled = ToTasks("clan", "eggs", "pvp", "rewards");
                TaskOrder.Insert(shuffled, new EnTask("ownCard"), true, () => d);
                Check(ToBroken(shuffled) == null && shuffled.Count == 5, "On, draw " + d + ": My stats goes before Clan and PvP (" + ToIds(shuffled) + ")");
                Equal("ownCard", shuffled[0].Id, "...which here means first, since Clan is first");
            }
            var late = ToTasks("eggs", "rewards", "pvp", "research");
            TaskOrder.Insert(late, new EnTask("ownCard"), true, () => 0.999);
            Equal("eggs,rewards,ownCard,pvp,research", ToIds(late), "On: My stats can go anywhere up to the first card reader, not after it");
            var up = ToTasks("pvp", "eggs");
            TaskOrder.Insert(up, new EnTask("forgeUpgrade"), true, () => 0.999);
            Equal("pvp,eggs,forgeUpgrade", ToIds(up), "On: a task with no ties can go anywhere, the end included");
            var reader = ToTasks("eggs", "ownCard", "research");
            TaskOrder.Insert(reader, new EnTask("pets"), true, () => 0);
            Equal("eggs,ownCard,pets,research", ToIds(reader), "On: a card reader goes after My stats even when the draw says first");
            var dup = ToTasks("eggs", "pvp");
            TaskOrder.Insert(dup, dup[1], true, () => 0);
            Equal("eggs,pvp", ToIds(dup), "A task already in the round is not added twice");
        }

        // ---- the scheduler: due tasks in priority order when off, shuffled (and still filtered) when on
        {
            var clock = new ManualClock(EnStart);
            var sched = EnScheduler(clock, "to-sched", ToAll.Select(id => (ITask)new EnTask(id)).ToArray());
            var off = new AutomationSettings();
            ToEnableAll(new Settings { Automation = off });
            sched.OrderRandom = () => 0.999;
            string fixedOrder = ToIds(sched.DueTasks(clock.Now, off, true, TimeSpan.Zero));
            Check(fixedOrder.StartsWith("ownCard,forgeUpgrade,rewards,research,eggs,pets"), "Off: the priority order, even with a draw that would reorder (" + fixedOrder + ")");
            var onSet = off.Clone(); onSet.RandomizeTaskOrder = true;
            List<ITask> mixed = sched.DueTasks(clock.Now, onSet, true, TimeSpan.Zero);
            Check(ToIds(mixed) != fixedOrder && ToBroken(mixed) == null, "On: a different order that keeps My stats first among the card readers (" + ToIds(mixed) + ")");
            Equal(string.Join(",", fixedOrder.Split(',').OrderBy(x => x, StringComparer.Ordinal)), string.Join(",", mixed.Select(t => t.Id).OrderBy(x => x, StringComparer.Ordinal)), "On: the same tasks are due, only the order changes");
            Check(sched.Tasks.Select(t => t.Id).SequenceEqual(ToAll), "The dashboard's task rows keep the priority order");
            double waitDraws = 0;
            sched.NextRandom = () => { waitDraws++; return 0.5; };
            sched.DueTasks(clock.Now, onSet, true, TimeSpan.Zero);
            Equal(0.0, waitDraws, "The shuffle draws from its own source, so the random waits are unchanged");

            onSet.Pvp.ScanEnabled = false;
            sched.Park("eggs", "test", clock.Now.AddHours(1));
            var some = sched.DueTasks(clock.Now, onSet, true, TimeSpan.Zero).Select(t => t.Id).ToList();
            Check(!some.Contains("pvp") && !some.Contains("eggs") && some.Contains("ownCard"), "On: a switched-off or parked task is still left out (" + string.Join(",", some) + ")");
        }

        // ---- a whole round on the engine rig: off runs the priority order; on runs the shuffle and keeps the dependencies
        string[] roundIds = { "clan", "pvp", "eggs", "rewards", "research", "pets", "ownCard" };
        using (var rig = new EnRig(tweak: ToEnableAll))
        {
            foreach (string id in roundIds) rig.Add(id);
            var host = rig.Create();
            host.Scheduler.OrderRandom = () => 0.999;
            EnExec(rig, "start");
            Equal(1, rig.Pump(), "Off: one round runs");
            Equal("ownCard,rewards,research,eggs,pets,pvp,clan", string.Join(",", rig.Order), "Off: the round runs the priority order, My stats first");
        }
        using (var rig = new EnRig(tweak: s => { ToEnableAll(s); s.Automation.RandomizeTaskOrder = true; }))
        {
            foreach (string id in roundIds) rig.Add(id, c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddMinutes(20)));
            var host = rig.Create();
            host.Scheduler.OrderRandom = () => 0.999;
            EnExec(rig, "start");
            Equal(1, rig.Pump(), "On: one round runs");
            Equal("eggs,research,rewards,ownCard,clan,pvp,pets", string.Join(",", rig.Order), "On: the round runs the shuffled order, My stats before Clan, PvP and Pets");

            // the next round shuffles again (a fresh draw per round)
            rig.Order.Clear();
            host.Scheduler.OrderRandom = ToDraws(0.3, 0.8, 0.1, 0.6, 0.95, 0.2, 0.5);
            rig.Advance(TimeSpan.FromMinutes(21));
            Equal(1, rig.Pump(), "On: the next round runs when the tasks are due again");
            Check(string.Join(",", rig.Order) != "eggs,research,rewards,ownCard,clan,pvp,pets" && ToBroken(rig.Order.Select(id => (ITask)new EnTask(id)).ToList()) == null && rig.Order.Count == roundIds.Length,
                "On: the next round has a new order, every task once, dependencies kept (" + string.Join(",", rig.Order) + ")");

            // ---- the "I'm playing" pause holds with the shuffle on
            rig.Order.Clear();
            Check(EnExec(rig, "pause", "minutes", 45).Ok && host.GetStatus().State == "paused", "On: Pause is accepted");
            rig.Advance(TimeSpan.FromMinutes(30));
            Equal(0, rig.Pump(), "On: while paused no round runs although every task is due");
            Check(rig.Order.Count == 0 && !EnExec(rig, "runNow", "task", "eggs").Ok, "On: no task ran and Run now respects the pause");
            rig.Advance(TimeSpan.FromMinutes(16));
            host.Scheduler.OrderRandom = () => 0;
            Equal(1, rig.Pump(), "On: when the pause ends the due tasks run");
            Equal(roundIds.Length, rig.Order.Count, "...all of them");
            Check(ToBroken(rig.Order.Select(id => (ITask)new EnTask(id)).ToList()) == null, "...with the dependencies kept (" + string.Join(",", rig.Order) + ")");
        }

        // ---- pausing in the middle of a shuffled round stops it; the rest stay due and run, still in a valid order, after the pause
        using (var rig = new EnRig(tweak: s => { ToEnableAll(s); s.Automation.RandomizeTaskOrder = true; }))
        {
            foreach (string id in new[] { "eggs", "pvp", "ownCard", "research" })
            {
                string me = id;
                rig.Add(id, c =>
                {
                    if (me == "research" && rig.Order.Count == 2) EnExec(rig, "pause", "minutes", 30);
                    return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(5));
                });
            }
            var host = rig.Create();
            // ready ownCard, research, eggs (priority order): 0.999 picks eggs; then ownCard, research: 0.999 picks research, which presses "I'm playing"
            host.Scheduler.OrderRandom = ToDraws(0.999, 0.999, 0, 0);
            EnExec(rig, "start");
            rig.Pump();
            Equal("eggs,research", string.Join(",", rig.Order), "On: the round stops after the task during which you pressed I'm playing");
            rig.Advance(TimeSpan.FromMinutes(31));
            rig.Pump();
            Equal("eggs,research,ownCard,pvp", string.Join(",", rig.Order), "On: after the pause the tasks left run, My stats before PvP, and nothing runs twice");
        }
    }
}
