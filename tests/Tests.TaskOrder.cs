using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Tasks;

// The owner, 2026-11-19: Settings > Safety > "Randomize task order", off by default. Each round runs its due tasks in a shuffled order, but keeps
// My stats first (the owner, 2026-12-23: "always the number one priority"; before that only ahead of the tasks that read the card) and the "I'm playing" pause. Fakes and fixtures only:
// EnTask, the engine rig on FakeDevice and the 02-home capture; nothing here reaches an emulator.
public static partial class Tests
{
    static readonly string[] ToAll = { "ownCard", "forgeUpgrade", "rewards", "research", "eggs", "pets", "dungeons", "pvp", "forge", "clan", "clanWar" };

    /// <summary>A repeatable stand-in for the random source: the given draws in turn, then round again.</summary>
    static Func<double> ToDraws(params double[] draws) { int i = 0; return () => draws[i++ % draws.Length]; }

    static List<ITask> ToTasks(params string[] ids) { return ids.Select(id => (ITask)new EnTask(id)).ToList(); }

    static string ToIds(IEnumerable<ITask> tasks) { return string.Join(",", tasks.Select(t => t.Id)); }

    /// <summary>What ran before My stats in an order, or null when nothing did (or it is not in the round).</summary>
    static string ToBroken(IList<ITask> order)
    {
        int own = order.Select(t => t.Id).ToList().IndexOf("ownCard");
        return own > 0 ? order[0].Id + " ran before ownCard" : null;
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

        // ---- My stats goes before everything
        Check(TaskOrder.Precedes("ownCard", "pvp") && TaskOrder.Precedes("ownCard", "forge") && TaskOrder.Precedes("ownCard", "pets") && TaskOrder.Precedes("ownCard", "clan")
            && TaskOrder.Precedes("ownCard", "forgeUpgrade"), "My stats comes before the forge upgrade, PvP, Auto forge gear, Pets and Clan");
        Check(TaskIds.Priority.Where(id => id != "ownCard").All(id => TaskOrder.Precedes("ownCard", id)), "...and before every other task, the war clutch and the rallies included");
        Check(!TaskOrder.Precedes("pvp", "ownCard") && !TaskOrder.Precedes("eggs", "research") && !TaskOrder.Precedes("ownCard", "ownCard"), "Nothing else is tied");
        Equal("ownCard", TaskIds.Priority[0], "The fixed priority order starts with My stats too");

        // ---- Shuffle keeps My stats first, uses the draws, and can reach every allowed order
        {
            var tasks = ToTasks(ToAll);
            Equal(ToIds(tasks), ToIds(TaskOrder.Shuffle(tasks, () => 0)), "Draws of 0 always pick the first ready task: the priority order");
            Equal(string.Join(",", ToAll), ToIds(tasks), "Shuffle returns a new list and leaves the input alone");
            Equal("ownCard,clanWar,clan,forge,pvp,dungeons,pets,eggs,research,rewards,forgeUpgrade", ToIds(TaskOrder.Shuffle(tasks, () => 0.999)),
                "Draws near 1 pick the last ready task, and My stats still comes first of all");
            var rng = new Random(20261119);
            var seen = new HashSet<string>();
            bool pvpBeforeEggs = false;
            for (int i = 0; i < 400; i++)
            {
                var order = TaskOrder.Shuffle(tasks, () => rng.NextDouble());
                string broken = ToBroken(order);
                if (broken != null) { Check(false, "A shuffle moved My stats: " + broken + " (" + ToIds(order) + ")"); break; }
                Check(order.Count == tasks.Count && order.Distinct().Count() == tasks.Count, "A shuffle keeps every task once");
                seen.Add(ToIds(order));
                var ids = order.Select(t => t.Id).ToList();
                if (ids.IndexOf("pvp") < ids.IndexOf("eggs")) pvpBeforeEggs = true;
            }
            Check(seen.Count > 300, "400 shuffles give many different orders (" + seen.Count + ")");
            Check(pvpBeforeEggs, "The other tasks really move: PvP can run before Eggs");

            // every allowed order of a small set comes up: ownCard, pvp, eggs has 2 orders with ownCard first
            var small = ToTasks("ownCard", "pvp", "eggs");
            var orders = new HashSet<string>();
            var r2 = new Random(7);
            for (int i = 0; i < 200; i++) orders.Add(ToIds(TaskOrder.Shuffle(small, () => r2.NextDouble())));
            Equal("ownCard,eggs,pvp|ownCard,pvp,eggs", string.Join("|", orders.OrderBy(o => o, StringComparer.Ordinal)), "Both allowed orders of My stats, PvP, Eggs come up, and none without My stats first");

            Equal("", ToIds(TaskOrder.Shuffle(new List<ITask>(), () => 0.5)), "An empty round stays empty");
            Equal("eggs,research", ToIds(TaskOrder.Shuffle(ToTasks("eggs", "research"), () => double.NaN)), "A broken draw picks the first ready task instead of throwing");
            Equal("pvp,clan", ToIds(TaskOrder.Shuffle(ToTasks("pvp", "clan"), () => 0)), "Without My stats in the round the others are free to run");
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
                Check(ToBroken(shuffled) == null && shuffled.Count == 5, "On, draw " + d + ": My stats goes in first (" + ToIds(shuffled) + ")");
            }
            var late = ToTasks("eggs", "rewards", "pvp", "research");
            TaskOrder.Insert(late, new EnTask("ownCard"), true, () => 0.999);
            Equal("ownCard,eggs,rewards,pvp,research", ToIds(late), "On: My stats goes first even when no card reader leads the list");
            var up = ToTasks("pvp", "eggs");
            TaskOrder.Insert(up, new EnTask("forgeUpgrade"), true, () => 0.999);
            Equal("pvp,eggs,forgeUpgrade", ToIds(up), "On: a task with no ties can go anywhere, the end included");
            var reader = ToTasks("ownCard", "eggs", "research");
            TaskOrder.Insert(reader, new EnTask("pets"), true, () => 0);
            Equal("ownCard,pets,eggs,research", ToIds(reader), "On: a task goes after My stats even when the draw says first");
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
            Check(ToIds(mixed) != fixedOrder && ToBroken(mixed) == null, "On: a different order that keeps My stats first (" + ToIds(mixed) + ")");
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

        // ---- a whole round on the engine rig: off runs the priority order; on runs the shuffle behind My stats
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
            Equal("ownCard,clan,pvp,pets,eggs,research,rewards", string.Join(",", rig.Order), "On: the round runs the shuffled order, My stats first");

            // the next round shuffles again (a fresh draw per round)
            rig.Order.Clear();
            host.Scheduler.OrderRandom = ToDraws(0.3, 0.8, 0.1, 0.6, 0.95, 0.2, 0.5);
            rig.Advance(TimeSpan.FromMinutes(21));
            Equal(1, rig.Pump(), "On: the next round runs when the tasks are due again");
            Check(string.Join(",", rig.Order) != "ownCard,clan,pvp,pets,eggs,research,rewards" && ToBroken(rig.Order.Select(id => (ITask)new EnTask(id)).ToList()) == null && rig.Order.Count == roundIds.Length,
                "On: the next round has a new order, every task once, My stats first (" + string.Join(",", rig.Order) + ")");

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
            Check(ToBroken(rig.Order.Select(id => (ITask)new EnTask(id)).ToList()) == null, "...My stats first (" + string.Join(",", rig.Order) + ")");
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
            // only ownCard is ready (no draw); then research, eggs, pvp (priority order): 0 picks research, which presses "I'm playing"
            host.Scheduler.OrderRandom = ToDraws(0);
            EnExec(rig, "start");
            rig.Pump();
            Equal("ownCard,research", string.Join(",", rig.Order), "On: the round stops after the task during which you pressed I'm playing");
            rig.Advance(TimeSpan.FromMinutes(31));
            rig.Pump();
            Equal("ownCard,research,eggs,pvp", string.Join(",", rig.Order), "On: after the pause the tasks left run, and nothing runs twice");
        }

        // ---- Start always reads My stats again, first, however fresh the card is (the owner, 2026-12-23), also ahead of the war clutch and the rallies
        foreach (bool shuffle in new[] { false, true })
        {
            using (var rig = new EnRig(tweak: s => { ToEnableAll(s); s.Automation.RandomizeTaskOrder = shuffle; }))
            {
                bool forced = false;
                bool fail = false;
                foreach (string id in new[] { "warClutch", "rallies", "eggs", "research" }) rig.Add(id, c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddMinutes(20)));
                rig.Add("ownCard", c => { forced = c.Forced; return fail ? TaskOutcome.Fail("no") : TaskOutcome.Done("read", c.Clock.UtcNow.AddHours(6)); });
                var host = rig.Create();
                host.Scheduler.OrderRandom = () => 0.999;
                string mode = shuffle ? "On: " : "Off: ";
                Equal(0, rig.Pump(), mode + "nothing runs before Start is pressed");
                EnExec(rig, "start");
                rig.Pump();
                Check(rig.Order.Count == 5 && rig.Order[0] == "ownCard" && forced, mode + "the first round starts with a fresh read of My stats (" + string.Join(",", rig.Order) + ")");

                rig.Order.Clear();
                rig.Advance(TimeSpan.FromMinutes(21));
                rig.Pump();
                Check(rig.Order.Count == 4 && !rig.Order.Contains("ownCard"), mode + "later rounds read My stats on its own schedule (" + string.Join(",", rig.Order) + ")");

                rig.Order.Clear(); forced = false; fail = true;
                EnExec(rig, "stop");
                rig.Advance(TimeSpan.FromMinutes(21));
                Equal(0, rig.Pump(), mode + "nothing runs while stopped");
                EnExec(rig, "start");
                rig.Pump();
                Check(rig.Order.Count == 5 && rig.Order[0] == "ownCard" && forced, mode + "Start again: My stats is read again first, though the card is only 42 minutes old (" + string.Join(",", rig.Order) + ")");
                rig.Order.Clear(); forced = false; fail = false;
                rig.Advance(TimeSpan.FromMinutes(21));
                rig.Pump();
                Check(rig.Order.Count > 0 && rig.Order[0] == "ownCard" && forced, mode + "a read that failed is asked for again, afresh and first (" + string.Join(",", rig.Order) + ")");
            }
        }
        using (var rig = new EnRig(tweak: s => { ToEnableAll(s); s.Automation.OwnCard.Enabled = false; }))
        {
            rig.Add("eggs"); rig.Add("ownCard");
            rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Equal("eggs", string.Join(",", rig.Order), "With My stats switched off Start does not read it");
        }
    }
}
