using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using AnvilAide.Tree;
using AnvilAide.Vision;

// Wave 4 review of the Engine <-> Tasks seam (scheduling semantics, guards, knowledge persistence). Every group here pins one defect found by
// reading the code; each FAILS on the wave-3 code and should pass once the finding is fixed. Helpers are prefixed Fet.
public static partial class Tests
{
    // ================================================================================================ helpers

    static EngineHost FetHost(EnRig rig) { return rig.Host; }

    static void FetStart(EnRig rig)
    {
        rig.Create();
        EnExec(rig, "start");
    }

    // ================================================================================================ F1: forged-item popup blocks the round

    [TestGroup("FindEngineTasksForgedPopup")]
    static void FindEngineTasksForgedPopupTests()
    {
        if (GameOcr() == null) { Console.WriteLine("SKIP forged popup: no OCR engine"); return; }
        // A forged item is on screen (the owner forged by hand and left it, or an earlier round did). The navigator reports Blocker.NeedsDecision.
        // DESIGN 9a / ForgeTask: the popup must reach ForgeTask (compare, publish, maybe Equip/Sell); the engine must not call that "cannot reach Home".
        using (var rig = new EnRig(s => { s.Automation.PassiveWatch = false; s.Automation.Forge.AutoForgeGear = true; }, screen: GameFrame("81-forge-item.png")))
        {
            var forge = new ForgeTask();
            rig.Add("forge", c => forge.Run(c));
            rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            RemoteStatus s = host.GetStatus();
            Check(host.Knowledge.Gear != null, "A forged-item popup on screen reaches ForgeTask (Knowledge.Gear is published) instead of failing the round [state " + s.State + ": " + s.StateText + "]");
            Check(s.State != "error", "A forged-item popup is not an engine error [" + s.StateText + "]");
            Check(rig.Device.Taps().Count == 0, "...and nothing is tapped without an own stat card (Auto forge gear never decides blind)");
        }
    }

    // ================================================================================================ F2: PvP needs the own card, but runs before it

    [TestGroup("FindEngineTasksPvpNeedsOwnCard")]
    static void FindEngineTasksPvpNeedsOwnCardTests()
    {
        int pvp = Array.IndexOf(TaskIds.Priority, TaskIds.Pvp), own = Array.IndexOf(TaskIds.Priority, TaskIds.OwnCard);
        Check(own >= 0 && own < pvp, "The own card is read before PvP in the round order (ownCard " + own + ", pvp " + pvp + ")");
        // the owner, 2026-12-02: "the daily order of operations should start as My Stats > Forge Upgrade"
        // 0.6.8, 0.6.13: the war clutch and the rally task go ahead of the forge upgrade; each has only minutes, which it would miss behind a full round
        // 0.6.23 (the owner, 2026-12-23): My stats goes ahead of those two as well
        Check(TaskIds.Priority.Where(id => id != TaskIds.WarClutch && id != TaskIds.Rallies).Take(2).SequenceEqual(new[] { TaskIds.OwnCard, TaskIds.ForgeUpgrade }) && TaskOrder.Precedes(TaskIds.OwnCard, TaskIds.ForgeUpgrade)
            && TaskIds.Priority[0] == TaskIds.OwnCard && TaskIds.Priority[1] == TaskIds.WarClutch && TaskIds.Priority[2] == TaskIds.Rallies,
            "A round starts with My stats, then the forge upgrade (only the war clutch and the rally task, when due, go between), and a shuffled order keeps My stats before it (" + string.Join(",", TaskIds.Priority) + ")");

        // the first round on a fresh install: the card must exist when PvP runs
        using (var rig = new EnRig())
        {
            bool cardSeenByPvp = false;
            rig.Add("pvp", c => { cardSeenByPvp = c.Knowledge.OwnCard != null; return TaskOutcome.Done("scanned", c.Clock.UtcNow.AddHours(6)); });
            rig.Add("ownCard", c => { c.Knowledge.OwnCard = BattOwnerCard(c.Clock.UtcNow); return TaskOutcome.Done("read", c.Clock.UtcNow.AddHours(6)); });
            FetStart(rig);
            rig.Pump();
            Check(cardSeenByPvp, "In the first round PvP finds the own card already read (order: " + string.Join(",", rig.Order) + ")");
        }

        // the real PvpTask without a card asks again in 5 minutes. With "My stats" switched off nothing will ever publish a card:
        // every 5 minutes the engine must not open the game for a task that cannot succeed.
        using (var rig = new EnRig(s => { s.Automation.OwnCard.Enabled = false; s.Automation.Eggs.Enabled = false; s.Automation.Research.Enabled = false; s.Automation.Rewards.CollectOffline = false; s.Automation.Forge.Compare = false; }))
        {
            var realPvp = new PvpTask();
            rig.Add("pvp", c => realPvp.Run(c));
            FetStart(rig);
            int rounds = 0;
            for (int minute = 0; minute < 120; minute += 5)
            {
                rounds += rig.Pump();
                rig.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
            }
            Check(rounds <= 3, "PvP with no own card and My stats off does not start a full round every 5 minutes (" + rounds + " rounds in 2 hours)");
        }
    }

    // ================================================================================================ F3: compare-only Forge forces a round every recheck

    [TestGroup("FindEngineTasksIdleForge")]
    static void FindEngineTasksIdleForgeTests()
    {
        // Defaults: Auto forge gear is off (Forge.Compare, the passive comparison, is on and needs no task). With the other chores waiting hours
        // for their timers, the Forge task must not wake the engine and the game every 30 minutes.
        using (var rig = new EnRig())
        {
            var forge = new ForgeTask();
            rig.Add("forge", c => forge.Run(c));
            rig.Add("research", c => TaskOutcome.Done("started", c.Clock.UtcNow.AddHours(17)));
            rig.Add("eggs", c => TaskOutcome.Done("started", c.Clock.UtcNow.AddHours(8)));
            FetStart(rig);
            int rounds = rig.Pump();
            for (int minute = 0; minute < 6 * 60; minute += 5)
            {
                rig.Advance(TimeSpan.FromMinutes(5));
                rounds += rig.Pump();
            }
            Check(rounds <= 2, "With research and eggs waiting for their timers and Auto forge gear at its default (off), the engine does not run a round every recheck interval (" + rounds + " rounds in 6 hours)");
        }
    }

    // ================================================================================================ F5: a pause turns a core task into 'nothing to do'

    [TestGroup("FindEngineTasksCancelledCore")]
    static void FindEngineTasksCancelledCoreTests()
    {
        // The core tasks answer a pause with TaskHelpers.Cancelled() = NothingToDo ("Stopped: the round was cancelled."). RunRound only treats a
        // cancelled run as 'interrupted, stays due' when the outcome is NOT ok, so the task is booked as a success and sleeps for the recheck.
        using (var rig = new EnRig())
        {
            bool first = true;
            rig.Add("research", c =>
            {
                if (!first) return TaskOutcome.Done("started", c.Clock.UtcNow.AddHours(5));
                first = false;
                EnExec(rig, "pause", "minutes", 30);
                return TaskHelpers.Cancelled();
            });
            FetStart(rig);
            rig.Pump();
            TaskSlot slot = EnSlot(rig, "research");
            Check(slot.LastOk != true, "A task that stopped because of a pause is not recorded as a success (LastOk " + slot.LastOk + ", '" + slot.LastSummary + "')");
            EnExec(rig, "resume");
            rig.Pump();
            Check(EnCount(rig, "research") == 2, "After Resume the interrupted task runs again at once, not after the recheck interval (ran " + EnCount(rig, "research") + "x)");
        }
    }

    // ================================================================================================ F6: settings changed during a round

    [TestGroup("FindEngineTasksSettingsMidRound")]
    static void FindEngineTasksSettingsMidRoundTests()
    {
        // A task switched off while a round runs must not start, and a spending option turned off must close its guard before the next task.
        using (var rig = new EnRig(s => { s.Automation.Pvp.AutoFight = true; }))
        {
            bool guardSeen = true;
            rig.Add("research", c =>
            {
                Settings s = rig.Host.GetSettings();
                s.Automation.Eggs.Enabled = false;
                s.Automation.Pvp.AutoFight = false;
                rig.Host.SaveSettings(s);
                return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(5));
            });
            rig.Add("eggs");
            rig.Add("pvp", c => { guardSeen = c.Input.IsGuardEnabled("pvp-fight"); return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(6)); });
            FetStart(rig);
            rig.Pump();
            Check(EnCount(rig, "eggs") == 0, "A task switched off by the user during the round does not start afterwards (eggs ran " + EnCount(rig, "eggs") + "x)");
            Check(!guardSeen, "Turning Auto-fight off during a round closes the 'pvp-fight' guard before the next task runs");
        }
    }

    // ================================================================================================ F8: the daily reset ignores the tasks' grace period

    [TestGroup("FindEngineTasksResetGrace")]
    static void FindEngineTasksResetGraceTests()
    {
        // Dungeon and PvP tasks plan their post-reset run at 00:00 UTC + BattleSupport.ResetGrace so the game has refilled keys and tickets.
        // Scheduler.ApplyDailyReset pulls them to exactly 00:00:00, where a 'keys: 0' read would push the dungeon task to the NEXT day.
        using (var rig = new EnRig(s => s.Automation.Dungeons.Enabled = true))
        {
            rig.Add("dungeons", c => TaskOutcome.Nothing("no keys", BattleSupport.NextResetUtc(c.Clock.UtcNow)));
            rig.Settings.Automation.Rounds.RecheckMinutes = 360;
            FetStart(rig);
            rig.Pump();
            rig.Advance(new DateTime(2026, 11, 6, 0, 0, 5, DateTimeKind.Utc) - rig.Clock.Now);
            rig.Host.Iterate();
            Check(EnCount(rig, "dungeons") == 1, "Five seconds after the reset the dungeon task has not run yet (the game is still refilling the keys)");
            rig.Advance(BattleSupport.ResetGrace);
            rig.Host.Iterate();
            DateTime reset = new DateTime(2026, 11, 6, 0, 0, 0, DateTimeKind.Utc);
            Check(EnCount(rig, "dungeons") == 2, "(setup) the reset made the dungeon task run a second time");
            DateTime ran = rig.Tasks[0].Runs.Last();
            Check(ran >= reset + BattleSupport.ResetGrace, "After the daily reset the dungeon task first runs at 00:00 UTC plus the grace period, as the task asked (it ran at " + ran.ToString("HH:mm:ss") + ", i.e. before the game had refilled the keys)");
        }
    }

    // ================================================================================================ F9: knowledge persistence

    [TestGroup("FindEngineTasksKnowledgeRoundTrip")]
    static void FindEngineTasksKnowledgeRoundTripTests()
    {
        var k = new Knowledge();
        k.Eggs = (EggStatus)FetFill(typeof(EggStatus), 0);
        k.Research = (ResearchStatus)FetFill(typeof(ResearchStatus), 0);
        k.OwnCard = (StatCard)FetFill(typeof(StatCard), 0);
        k.Pvp = (PvpScan)FetFill(typeof(PvpScan), 0);
        k.Gear = (GearCompare)FetFill(typeof(GearCompare), 0);
        k.Clan = (ClanSnapshot)FetFill(typeof(ClanSnapshot), 0);
        k.Dungeons = (DungeonStatus)FetFill(typeof(DungeonStatus), 0);
        k.Calibration = (ScrollCalibration)FetFill(typeof(ScrollCalibration), 0);
        k.SetTreeMap("forge", (TreeMap)FetFill(typeof(TreeMap), 0));

        string path = Path.Combine(scratch, "fet-knowledge-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
        var store = new KnowledgeStore(path);
        Check(store.Save(k), "A fully populated Knowledge saves");
        var back = new Knowledge();
        Check(store.Load(back) && store.Warnings.Count == 0, "...and loads without warnings [" + string.Join("; ", store.Warnings) + "]");

        var diffs = new List<string>();
        FetDiff(k.Eggs, back.Eggs, "Eggs", diffs);
        FetDiff(k.Research, back.Research, "Research", diffs);
        FetDiff(k.OwnCard, back.OwnCard, "OwnCard", diffs);
        FetDiff(k.Pvp, back.Pvp, "Pvp", diffs);
        FetDiff(k.Gear, back.Gear, "Gear", diffs);
        FetDiff(k.Clan, back.Clan, "Clan", diffs);
        FetDiff(k.Dungeons, back.Dungeons, "Dungeons", diffs);
        FetDiff(k.Calibration, back.Calibration, "Calibration", diffs);
        FetDiff(k.GetTreeMap("forge"), back.GetTreeMap("forge"), "TreeMap.forge", diffs);
        Check(diffs.Count == 0, "Every field of every knowledge part survives a save and load as it was (" + diffs.Count + " differences" + (diffs.Count == 0 ? "" : ": " + string.Join("; ", diffs.Take(12))) + ")");

        // a stat card keeps its case-insensitive lookup, and loaded dates are UTC
        Check(back.OwnCard != null && back.OwnCard.Stats.Count > 0 && back.OwnCard.Stat(back.OwnCard.Stats.Keys.First().ToUpperInvariant()) != 0, "A loaded own card still looks stats up case-insensitively");
        Check(back.Eggs != null && back.Eggs.ObservedUtc.Kind == DateTimeKind.Utc && back.Eggs.NoEggsCheckedUtc.HasValue && back.Eggs.NoEggsCheckedUtc.Value.Kind == DateTimeKind.Utc, "Loaded egg dates are UTC");
    }

    // ================================================================================================ F10: battle tasks swallow the lost connection

    sealed class FetLostConnectionTask : BattleTaskBase
    {
        public override string Id { get { return TaskIds.Dungeons; } }
        public override string Name { get { return "Dungeons"; } }
        public override bool IsEnabled(AutomationSettings settings) { return true; }
        protected override TaskOutcome RunCore(TaskContext ctx) { throw new AnvilAide.Device.DeviceException("adb: device offline"); }
    }

    [TestGroup("FindEngineTasksLostConnection")]
    static void FindEngineTasksLostConnectionTests()
    {
        // EngineHost.RunTask treats a DeviceException as 'the connection is dead': disconnect and stop the round. BattleTaskBase (dungeons, PvP,
        // forge, clan) catches it first and returns a plain Failed outcome, so the round goes on into the dead connection with the next task.
        using (var rig = new EnRig())
        {
            var lost = new FetLostConnectionTask();
            rig.Add("dungeons", c => lost.Run(c));
            rig.Add("pvp");
            rig.Settings.Automation.Dungeons.Enabled = true;
            FetStart(rig);
            int disconnects = rig.Link.Disconnects;
            rig.Pump(1);
            Check(EnCount(rig, "pvp") == 0 || rig.Link.Disconnects > disconnects, "After a battle task lost the connection the round stops or the link is dropped (pvp ran " + EnCount(rig, "pvp") + "x, disconnects " + (rig.Link.Disconnects - disconnects) + ")");
        }
        TaskOutcome core = new FetLostConnectionCore().Run(NewCore(new CoreSim("02-home.png")).Ctx);
        TaskOutcome battle = new FetLostConnectionTask().Run(NewCore(new CoreSim("02-home.png")).Ctx);
        Check(core.StopRound == battle.StopRound, "Core and battle tasks report a lost connection the same way (core StopRound " + core.StopRound + ", battle StopRound " + battle.StopRound + ")");
    }

    sealed class FetLostConnectionCore : CoreTask
    {
        public override string Id { get { return TaskIds.Eggs; } }
        public override bool IsEnabled(AutomationSettings settings) { return true; }
        protected override TaskOutcome Execute(TaskContext ctx) { throw new AnvilAide.Device.DeviceException("adb: device offline"); }
    }

    // ================================================================================================ verified: guard names

    [TestGroup("FindEngineTasksGuardNames")]
    static void FindEngineTasksGuardNamesTests()
    {
        // Every guard a catalog target asks for, and the guards the tasks test for, against the guards the engine can derive from the options.
        var managed = new HashSet<string>(new[] { "pvp-fight", "auto-forge", "forge-decision", "dungeon-fight", "forge", "forge-upgrade", "pets", "mounts", "pet-lock", "mount-lock",
            "mount-summon", "skill-summon", "pet-merge", "mount-merge", "skill-upgrade" }, StringComparer.OrdinalIgnoreCase);   // 0.6.8/0.6.9: the war clutch's five
        var neverOn = new HashSet<string>(new[] { "skills", "fairy-change" }, StringComparer.OrdinalIgnoreCase);
        var catalogGuards = new HashSet<string>(Catalog.All.Where(t => t.Guard != null).Select(t => t.Guard), StringComparer.OrdinalIgnoreCase);
        Check(catalogGuards.All(g => managed.Contains(g) || neverOn.Contains(g)), "Every guard the catalog names is either managed by the engine or deliberately never enabled (" + string.Join(",", catalogGuards) + ")");
        Check(new[] { DungeonTask.FightGuard, PvpTask.FightGuard, ForgeTask.StartGuard, ForgeTask.DecisionGuard, ForgeTask.AnvilGuard }.All(g => managed.Contains(g)), "Every guard a task tests for is managed by the engine");
        // forge-upgrade: its catalog targets belong to the Forge upgrade task (tested with it); every other managed guard has a target here
        Check(managed.All(g => catalogGuards.Contains(g) || g == "forge-upgrade"), "Every managed guard is asked for by at least one catalog target");
        var a = new AutomationSettings();
        a.Pvp.AutoFight = true; a.Forge.AutoForge = true; a.Forge.AutoForgeGear = true; a.ForgeUpgrade.Enabled = true; a.Dungeons.Enabled = true; a.Dungeons.Modes[DungeonIds.GhostTown] = DungeonModes.Progress; a.Pets.AutoEquip = true; a.Mounts.AutoEquip = true; a.Pets.AutoLock = true; a.Mounts.AutoLock = true;
        a.WarClutch.Enabled = true; a.Mounts.WarClutchSummon = true; a.WarClutch.SkillSummon = true; a.Pets.WarClutchMerge = true; a.Mounts.WarClutchMerge = true; a.WarClutch.SkillUpgrade = true;   // the war clutch's five
        // auto-forge (Start in the game's Auto Forge window) is derived by Auto forge gear and by the forge upgrade's "forge gear for crowns" (the owner, 2026-11-11)
        Check(managed.SetEquals(EngineHost.DeriveGuards(a)), "Turning on every spending option derives exactly the managed guards");
        Check(!Catalog.All.Any(t => t.Guard == null && (t.Name.IndexOf("Anvil", StringComparison.OrdinalIgnoreCase) >= 0 || t.Name.IndexOf("Sell", StringComparison.OrdinalIgnoreCase) >= 0 || t.Name.IndexOf("UpgradeAll", StringComparison.OrdinalIgnoreCase) >= 0)), "Targets that spend hammers, sell items or spend skill tickets all carry a guard");
        foreach (ITask task in TaskRegistry.CreateAll())
        {
            var off = new AutomationSettings();
            off.Eggs.Enabled = off.Research.Enabled = off.Pvp.ScanEnabled = off.OwnCard.Enabled = off.Forge.Compare = off.Forge.AutoForgeGear = off.ForgeUpgrade.Enabled = false; off.Rewards.CollectOffline = false; off.Pets.Enabled = false; off.Mounts.Enabled = false; off.Rallies.Enabled = false;
            Check(!task.IsEnabled(off), "Task '" + task.Id + "' is off when none of its options is on (never run unless enabled)");
        }
    }

    // ================================================================================================ reflection filler and comparer

    static readonly DateTime FetWhen = new DateTime(2026, 11, 5, 13, 14, 15, 678, DateTimeKind.Utc);

    static object FetFill(Type t, int depth)
    {
        Type u = Nullable.GetUnderlyingType(t);
        if (u != null) return FetFill(u, depth);
        if (t == typeof(string)) return "text" + depth;
        if (t == typeof(bool)) return true;
        if (t == typeof(int)) return 7 + depth;
        if (t == typeof(long)) return 70L + depth;
        if (t == typeof(double)) return 12.5 + depth;
        if (t == typeof(float)) return 3.25f;
        if (t == typeof(DateTime)) return FetWhen.AddMinutes(depth);
        if (t == typeof(TimeSpan)) return TimeSpan.FromMinutes(90 + depth);
        if (t.IsEnum) { Array v = Enum.GetValues(t); return v.GetValue(v.Length > 1 ? 1 : 0); }
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
        {
            var list = (IList)Activator.CreateInstance(t);
            if (depth < 7) list.Add(FetFill(t.GetGenericArguments()[0], depth + 1));
            return list;
        }
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            var dict = (IDictionary)Activator.CreateInstance(t);
            Type[] a = t.GetGenericArguments();
            dict.Add(a[0] == typeof(string) ? (object)"k1" : FetFill(a[0], depth + 1), FetFill(a[1], depth + 1));
            return dict;
        }
        if (t.IsClass)
        {
            object o = Activator.CreateInstance(t, true);
            foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (p.GetIndexParameters().Length == 0 && p.GetSetMethod(true) != null) p.SetValue(o, FetFill(p.PropertyType, depth + 1));
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (!f.IsInitOnly) f.SetValue(o, FetFill(f.FieldType, depth + 1));
            return o;
        }
        throw new NotSupportedException("FetFill: " + t);
    }

    static void FetDiff(object a, object b, string path, List<string> diffs)
    {
        if (a == null && b == null) return;
        if (a == null || b == null) { diffs.Add(path + ": " + (a == null ? "null" : "set") + " -> " + (b == null ? "null" : "set")); return; }
        Type t = a.GetType();
        if (a is DateTime)
        {
            var x = (DateTime)a; var y = (DateTime)b;
            if (x.ToUniversalTime().Ticks / 10000 != y.ToUniversalTime().Ticks / 10000 || y.Kind != DateTimeKind.Utc) diffs.Add(path + ": " + x.ToString("o") + " -> " + y.ToString("o"));
            return;
        }
        if (t.IsPrimitive || t == typeof(string) || t.IsEnum || t == typeof(TimeSpan))
        {
            if (!a.Equals(b)) diffs.Add(path + ": " + a + " -> " + b);
            return;
        }
        if (a is IDictionary)
        {
            var da = (IDictionary)a; var db = (IDictionary)b;
            if (da.Count != db.Count) { diffs.Add(path + ": " + da.Count + " entries -> " + db.Count); return; }
            foreach (object key in da.Keys)
            {
                if (!db.Contains(key)) { diffs.Add(path + "[" + key + "] missing"); continue; }
                FetDiff(da[key], db[key], path + "[" + key + "]", diffs);
            }
            return;
        }
        if (a is IList)
        {
            var la = (IList)a; var lb = (IList)b;
            if (la.Count != lb.Count) { diffs.Add(path + ": " + la.Count + " items -> " + lb.Count); return; }
            for (int i = 0; i < la.Count; i++) FetDiff(la[i], lb[i], path + "[" + i + "]", diffs);
            return;
        }
        foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.GetIndexParameters().Length == 0 && p.GetSetMethod(true) != null) FetDiff(p.GetValue(a), p.GetValue(b), path + "." + p.Name, diffs);
        foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            FetDiff(f.GetValue(a), f.GetValue(b), path + "." + f.Name, diffs);
    }
}
