using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// Battle / gear / clan chores (src\Tasks: DungeonTask, PvpTask, ForgeTask, ClanTask, ClanHistory, PassiveWatch).
// Scripted games are built from the real captures in research\captures (BattSim); the readers that cannot be fed by a capture
// (dungeon keys above zero, the dungeon battle) are scripted through the tasks' reader seams. Nothing here touches an emulator.
public static partial class Tests
{
    // ================================================================================================ infrastructure

    const string BHome = "02-home.png", BDungeons = "40-dungeons.png", BLeague = "50-skull-menu.png", BChoose = "51-choose-opponent.png", BOpp = "52-opp-profile-top.png",
        BBattle = "54-battle-1.png", BBattle2 = "55-battle-2.png", BResult = "56-battle-3.png", BClanJoin = "60-clan-entry.png", BForged = "81-forge-item.png",
        BAfterSell = "82-after-sell.png", BAutoForge = "83-auto-forge.png", BUnknown = "90-bluestacks-exit-window.png", BModal = "modal-blue";

    /// <summary>In-memory IHistory that stores every record as JSON, like the real files do, so serialisation problems show up.</summary>
    sealed class BattMemoryHistory : IHistory
    {
        public readonly Dictionary<string, List<string>> Files = new Dictionary<string, List<string>>();
        public void Append(string name, object record)
        {
            List<string> list;
            if (!Files.TryGetValue(name, out list)) Files[name] = list = new List<string>();
            list.Add(Json.Serialize(record));
        }
        public IList<T> Read<T>(string name, int max)
        {
            List<string> list;
            if (!Files.TryGetValue(name, out list)) return new List<T>();
            return list.Skip(Math.Max(0, list.Count - max)).Select(j => Json.Deserialize<T>(j)).ToList();
        }
        public int Count(string name) { List<string> l; return Files.TryGetValue(name, out l) ? l.Count : 0; }
    }

    /// <summary>
    /// A scripted game: tapping a catalog target on a screen shows the next screen (a capture file name or a registered synthetic frame);
    /// the link may run a side effect first (a key is used, a ticket is spent). A "sequence" shows several frames on successive captures
    /// (a battle that ends in its result).
    /// </summary>
    sealed class BattSim
    {
        public readonly FakeDevice Device = new FakeDevice();
        public readonly List<string> Taps = new List<string>();
        readonly Dictionary<string, Frame> frames = new Dictionary<string, Frame>();
        readonly Dictionary<string, Func<string>> links = new Dictionary<string, Func<string>>();
        readonly Dictionary<string, string[]> sequences = new Dictionary<string, string[]>();
        public string Current { get; private set; }

        public BattSim(string start)
        {
            Show(start);
            Device.OnInput = line =>
            {
                if (!line.StartsWith("tap ", StringComparison.Ordinal)) return;
                string[] p = line.Split(' ');
                int x = int.Parse(p[1]), y = int.Parse(p[2]);
                Target t = Catalog.All.FirstOrDefault(c => c.TapX == x && c.TapY == y && links.ContainsKey(Current + "|" + c.Name));
                Taps.Add(t == null ? "?" + x + "," + y : t.Name);
                if (t != null) Show(links[Current + "|" + t.Name]());
            };
        }

        Frame Get(string name)
        {
            Frame f;
            if (!frames.TryGetValue(name, out f)) frames[name] = f = GameFrame(name);
            return f;
        }

        void Show(string name)
        {
            Device.SetFrame(Get(name));
            string[] seq;
            if (sequences.TryGetValue(name, out seq))
            {
                Device.Enqueue(Get(name));
                foreach (string s in seq) Device.Enqueue(Get(s));
                Current = seq[seq.Length - 1];
            }
            else Current = name;
        }

        /// <summary>Shows a screen as if the game moved there by itself.</summary>
        public void Jump(string name) { Show(name); }
        public BattSim Register(string name, Frame frame) { frames[name] = frame; return this; }
        public BattSim Link(string from, string target, Func<string> to) { links[from + "|" + target] = to; return this; }
        public BattSim Link(string from, string target, string to) { links[from + "|" + target] = () => to; return this; }
        public BattSim Sequence(string name, params string[] then) { sequences[name] = then; return this; }

        /// <summary>The links of the screens the battle tasks pass through.</summary>
        public BattSim Standard()
        {
            Link(BHome, "Nav.Dungeons", BDungeons).Link(BDungeons, "Nav.CloseDungeons", BHome);
            Link(BHome, "Nav.Pvp", BLeague).Link(BLeague, "Nav.ClosePvp", BHome).Link(BLeague, "PvpLeague.Challenge", BChoose).Link(BChoose, "ChooseOpponent.Close", BLeague);
            for (int i = 0; i < 5; i++) Link(BChoose, "ChooseOpponent.Avatar" + i, BOpp);
            Link(BOpp, "Profile.CloseOpponent", BChoose).Link(BResult, "PvpResult.Close", BChoose);
            Link(BHome, "Nav.Clan", BClanJoin).Link(BClanJoin, "ClanJoin.Close", BHome);
            Link(BHome, "Home.AutoForge", BAutoForge).Link(BAutoForge, "AutoForge.Close", BHome);
            Link(BForged, "ForgedItem.Sell", BAfterSell).Link(BForged, "ForgedItem.Equip", BAfterSell);
            Link(BHome, "Home.Anvil", BForged).Link(BAfterSell, "Home.Anvil", BForged);
            Link(BAfterSell, "Nav.Dungeons", BDungeons).Link(BAfterSell, "Nav.Pvp", BLeague).Link(BAfterSell, "Nav.Clan", BClanJoin).Link(BAfterSell, "Home.AutoForge", BAutoForge);
            return this;
        }
    }

    sealed class BattEnv
    {
        public TaskContext Ctx;
        public SafeInput Input;
        public TestClock Clock;
        public BattMemoryHistory History;
        public BattSim Sim;
        public string[] Names { get { return Input.Intended.Select(i => i.Name).ToArray(); } }
        public string Taken { get { return string.Join(", ", Names); } }
    }

    static BattEnv BattNewEnv(BattSim sim, Action<AutomationSettings> tweak = null, string[] guards = null, TestClock clock = null)
    {
        clock = clock ?? new TestClock();
        SafeInput input = NewSafeInput(sim.Device, dryRun: false, clock: clock);
        if (guards != null) foreach (string g in guards) input.EnableGuard(g);
        var settings = new AutomationSettings();
        if (tweak != null) tweak(settings);
        settings.Normalize();
        var history = new BattMemoryHistory();
        var c = clock;
        var ctx = new TaskContext
        {
            Input = input, Nav = new Navigator(input), Ocr = GameOcr(), Clock = clock, Settings = settings, Knowledge = new Knowledge(), History = history,
            Sleep = ms => { c.Now = c.Now.AddMilliseconds(ms); }, DataFolder = Path.Combine(scratch, "tasks")
        };
        return new BattEnv { Ctx = ctx, Input = input, Clock = clock, History = history, Sim = sim };
    }

    /// <summary>The own card of a the owner-like player (the real own capture: 14.2m damage, 83.5m health, ranged).</summary>
    static StatCard BattOwnerCard(DateTime now)
    {
        var c = new StatCard
        {
            Name = "Corvo58", Power = 339e6, ForgeLevel = 19, TotalDamage = 14.2e6, TotalHealth = 83.5e6, Skills = 3, Pets = 3, Mount = true, Weapon = WeaponKind.Ranged,
            CapturedUtc = now.AddHours(-1), Source = "own", Complete = true
        };
        foreach (var kv in new Dictionary<string, double> { { "Critical Chance", 40 }, { "Critical Damage", 278 }, { "Double Chance", 54.6 }, { "Damage", 47.5 }, { "Ranged Damage", 28.5 }, { "Attack Speed", 137 }, { "Health", 57.3 } })
            c.Stats[kv.Key] = kv.Value;
        return c;
    }

    static StatCard BattCard(string name, double power, double damage, double health, bool complete = true)
    {
        var c = new StatCard { Name = name, Power = power, TotalDamage = damage, TotalHealth = health, ForgeLevel = 20, Pets = 3, Weapon = WeaponKind.Melee, Source = "opponent", Complete = complete };
        c.Stats["Critical Damage"] = 50; c.Stats["Health"] = 20; c.Stats["Melee Damage"] = 20;
        return c;
    }

    static Frame BattCopy(Frame f) { return new Frame(f.Width, f.Height, (byte[])f.Bgra.Clone()); }

    /// <summary>The dungeon window with live (blue) Sweep Last, Enter and right-arrow buttons: the captures only have the grey, no-keys version.</summary>
    static Frame BattBlueModal()
    {
        Frame f = BattCopy(GameFrame("41-dungeon-modal-hammer.png"));
        f.Fill(new Rect(240, 1205, 250, 55), 0, 100, 255);
        f.Fill(new Rect(580, 1205, 270, 55), 0, 100, 255);
        f.Fill(new Rect(715, 825, 50, 50), 0, 100, 255);
        return f;
    }

    /// <summary>Every input a task recorded must belong to the task, avoid every forbidden zone and gem-ish target, and swipe only in the stat list.</summary>
    static void BattAssertSafe(string label, BattEnv env, string taskId)
    {
        var bad = new List<string>();
        string[] banned = { "skip", "buy", "shop", "slot", "create", "cancel", "upgrade", "premium", "gem", "anvil", "fairy", "chooser", "choose.", "autotoggle" };
        foreach (IntendedInput i in env.Input.Intended)
        {
            if (i.Task != taskId) bad.Add("task name '" + i.Task + "' on " + i);
            if (i.Kind == "tap")
            {
                foreach (Zone z in Catalog.Forbidden(i.Screen)) if (z.Rect.Contains(i.X1, i.Y1)) bad.Add(i + " is inside forbidden zone " + z.Name);
                string n = i.Name.ToLowerInvariant();
                foreach (string w in banned) if (n.Contains(w) && !n.StartsWith("chooseopponent.", StringComparison.Ordinal)) bad.Add(i + " looks like a gem or shop target");
                if (Catalog.Find(i.Name) == null) bad.Add(i.Name + " is not a catalog target");
            }
            // the stat list of a profile; since 0.3.10 the clan member list too, and only for the clan scan
            else if (i.Kind == "swipe" && i.Name != "Profile.StatList" && !(i.Name == "ClanMembers.List" && taskId == "clan" && i.Screen == ScreenId.ClanMembers)) bad.Add(i + " swipes outside the stat list (or, for the clan scan, the member list)");
        }
        Check(bad.Count == 0, label + ": every input is a catalog target of the task, outside every forbidden zone, no gem or shop target" + (bad.Count == 0 ? "" : " (" + string.Join("; ", bad) + ")"));
    }

    static bool BattNeedOcr(string what)
    {
        if (GameOcr() != null) return false;
        Check(true, "No OCR engine: " + what + " skipped");
        return true;
    }

    // ================================================================================================ dungeons

    sealed class BattDungeons
    {
        public int[] Keys = { 2, 1, 0, 0 };
        public int Opened = -1;
        public bool ArrowRight;
        public string[] Stage = { "18-9", "12-3", "9-9", "5-2" };
        public int Enters;
        /// <summary>Per Enter: true = win (a key is used, the stage advances), false = loss (the key is kept).</summary>
        public Queue<bool> Fights = new Queue<bool>();
        public string AfterSweep = BModal, AfterEnter = "dng-battle";
    }

    static BattSim BattDungeonSim(BattDungeons d)
    {
        var sim = new BattSim(BHome).Register(BModal, BattBlueModal()).Register("dng-battle", GameFrame(BUnknown)).Sequence("dng-battle", BModal).Standard();
        for (int i = 0; i < 4; i++)
        {
            int row = i;
            sim.Link(BDungeons, "Dungeons.Open" + row, () => { d.Opened = row; return BModal; });
        }
        sim.Link(BModal, "DungeonModal.SweepLast", () => { if (d.AfterSweep == BModal) d.Keys[d.Opened]--; return d.AfterSweep; });
        sim.Link(BModal, "DungeonModal.Enter", () =>
        {
            d.Enters++;
            bool win = d.Fights.Count > 0 && d.Fights.Dequeue();
            if (win) { d.Keys[d.Opened]--; d.Stage[d.Opened] = "next"; }
            return d.AfterEnter;
        });
        sim.Link(BModal, "DungeonModal.ArrowRight", () => { d.ArrowRight = false; d.Stage[d.Opened] = "top"; return BModal; });
        sim.Link(BModal, "DungeonModal.Close", BDungeons);
        return sim;
    }

    static DungeonTask BattDungeonTask(BattDungeons d)
    {
        return new DungeonTask
        {
            PageReader = (f, o) =>
            {
                var info = new DungeonsInfo { Confidence = 1 };
                for (int i = 0; i < 4; i++) info.Rows.Add(new DungeonRow { Index = i, Name = DungeonIds.DisplayName(DungeonIds.All[i]), Keys = d.Keys[i], MaxKeys = 2, OpenButton = true });
                return info;
            },
            ModalReader = (f, o) => new DungeonModalInfo
            {
                Name = DungeonIds.DisplayName(DungeonIds.All[Math.Max(0, d.Opened)]), Difficulty = d.Stage[Math.Max(0, d.Opened)], Keys = d.Keys[Math.Max(0, d.Opened)], MaxKeys = 2,
                ArrowLeft = true, ArrowRight = d.ArrowRight, SweepEnabled = d.Keys[Math.Max(0, d.Opened)] > 0, EnterEnabled = d.Keys[Math.Max(0, d.Opened)] > 0, Confidence = 1
            }
        };
    }

    static Action<AutomationSettings> BattDungeonSettings(string mode0 = DungeonModes.Sweep, string mode1 = DungeonModes.Sweep, string mode2 = DungeonModes.Off, string mode3 = DungeonModes.Off, int maxFailed = 1)
    {
        return s =>
        {
            s.Dungeons.Enabled = true; s.Dungeons.MaxFailedPerDay = maxFailed;
            s.Dungeons.Modes[DungeonIds.HammerThief] = mode0; s.Dungeons.Modes[DungeonIds.GhostTown] = mode1; s.Dungeons.Modes[DungeonIds.Invasion] = mode2; s.Dungeons.Modes[DungeonIds.ZombieRush] = mode3;
        };
    }

    [TestGroup("TasksBattleDungeons")]
    static void TasksBattleDungeonTests()
    {
        // the synthetic window still classifies as the dungeon window
        Check(new ScreenClassifier(null).Classify(BattBlueModal()).Id == ScreenId.DungeonModal, "The dungeon window with blue buttons (test frame) still reads as the dungeon window");

        // ---- enabled / disabled
        var t0 = new DungeonTask();
        var s0 = new AutomationSettings();
        Check(!t0.IsEnabled(s0), "Dungeons are off by default");
        BattDungeonSettings()(s0);
        Check(t0.IsEnabled(s0) && t0.Id == "dungeons", "Dungeons are on when enabled with a mode");
        BattDungeonSettings(DungeonModes.Off, DungeonModes.Off, DungeonModes.Off, DungeonModes.Off)(s0);
        Check(!t0.IsEnabled(s0), "Dungeons are off when every dungeon is Off");
        {
            var d = new BattDungeons();
            var env = BattNewEnv(BattDungeonSim(d), BattDungeonSettings(DungeonModes.Off, DungeonModes.Off));
            TaskOutcome o = BattDungeonTask(d).Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && env.Input.Intended.Count == 0 && env.Sim.Device.Captures == 0, "Every dungeon Off: nothing to do, nothing captured or tapped");
        }

        // ---- sweep with keys: the key count drops, then NextDue is the next reset
        {
            var d = new BattDungeons();
            var env = BattNewEnv(BattDungeonSim(d), BattDungeonSettings());
            TaskOutcome o = BattDungeonTask(d).Run(env.Ctx);
            string[] expected = { "Nav.Dungeons", "Dungeons.Open0", "DungeonModal.SweepLast", "DungeonModal.SweepLast", "DungeonModal.Close", "Dungeons.Open1", "DungeonModal.SweepLast", "DungeonModal.Close", "Nav.CloseDungeons" };
            Check(env.Names.SequenceEqual(expected), "Sweep: both dungeons with keys are opened, swept once per key and closed, then back to Home [" + env.Taken + "]");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("Hammer Thief x2") && o.Summary.Contains("Ghost Town x1"), "Sweep outcome names the sweeps: " + o.Summary);
            Check(d.Keys[0] == 0 && d.Keys[1] == 0, "The scripted game used every key");
            DungeonStatus st = env.Ctx.Knowledge.Dungeons;
            Check(st != null && st.Keys[DungeonIds.HammerThief] == 0 && st.Keys[DungeonIds.GhostTown] == 0 && st.Stage[DungeonIds.HammerThief] == "18-9", "Knowledge.Dungeons publishes keys 0 and the stage");
            DateTime reset = new DateTime(2026, 11, 6, 0, 0, 0, DateTimeKind.Utc);
            Check(o.NextDueUtc.HasValue && o.NextDueUtc.Value >= reset && o.NextDueUtc.Value <= reset.AddMinutes(10), "NextDue is the next 00:00 UTC (plus a short grace): " + o.NextDueUtc);
            Check(env.Sim.Current == BHome, "The game is left on Home");
            BattAssertSafe("Sweep scenario", env, "dungeons");
            Check(env.Input.Intended.All(i => i.Name != "DungeonModal.Enter"), "Sweep mode never presses Enter");
        }

        // ---- keys already spent today: no navigation at all
        {
            var d = new BattDungeons();
            var env = BattNewEnv(BattDungeonSim(d), BattDungeonSettings());
            env.Ctx.Knowledge.Dungeons = new DungeonStatus { ObservedUtc = env.Clock.Now.AddHours(-2) };
            foreach (string id in DungeonIds.All) env.Ctx.Knowledge.Dungeons.Keys[id] = 0;
            TaskOutcome o = BattDungeonTask(d).Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && env.Input.Intended.Count == 0 && env.Sim.Device.Captures == 0 && o.NextDueUtc.HasValue && o.NextDueUtc.Value.Date == new DateTime(2026, 11, 6), "Known zero keys since the reset: NothingToDo until tomorrow's reset without touching the game");
            // yesterday's zero is not today's
            env.Ctx.Knowledge.Dungeons.ObservedUtc = new DateTime(2026, 11, 4, 22, 0, 0, DateTimeKind.Utc);
            TaskOutcome again = BattDungeonTask(d).Run(env.Ctx);
            Check(again.Status == TaskStatus.Done && d.Keys[0] == 0, "Zero keys seen before the reset do not stop today's sweep");
        }

        // ---- 0/2 on the real capture: nothing to do until the reset
        if (!BattNeedOcr("real dungeon list"))
        {
            var sim = new BattSim(BHome).Standard();
            var env = BattNewEnv(sim, BattDungeonSettings(DungeonModes.Sweep, DungeonModes.Sweep, DungeonModes.Sweep, DungeonModes.Sweep));
            TaskOutcome o = new DungeonTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && o.NextDueUtc.HasValue && o.NextDueUtc.Value.Date == new DateTime(2026, 11, 6), "Real capture 40-dungeons (0/2 keys everywhere): NothingToDo until the next reset (" + o.Summary + ")");
            Check(env.Names.SequenceEqual(new[] { "Nav.Dungeons", "Nav.CloseDungeons" }), "With no keys the dungeons are never opened [" + env.Taken + "]");
            Check(env.Ctx.Knowledge.Dungeons != null && DungeonIds.All.All(id => env.Ctx.Knowledge.Dungeons.Keys[id] == 0), "The zero keys are published");
            BattAssertSafe("Zero keys scenario", env, "dungeons");
        }

        // ---- the sweep result is a screen nobody has captured: no further tap, Attention, a saved frame
        {
            var d = new BattDungeons { AfterSweep = BUnknown };
            var env = BattNewEnv(BattDungeonSim(d), BattDungeonSettings());
            TaskOutcome o = BattDungeonTask(d).Run(env.Ctx);
            Check(o.Status == TaskStatus.Attention && o.Attention.Contains("needs a capture of the dungeon sweep result screen"), "Unknown screen after Sweep Last: Attention asks for a capture (" + o.Summary + ")");
            Check(env.Names.Last() == "DungeonModal.SweepLast" && env.Names.Count(n => n == "DungeonModal.SweepLast") == 1, "Nothing is tapped after the unknown screen appears [" + env.Taken + "]");
            Check(o.DiagnosticFile != null && File.Exists(o.DiagnosticFile), "The unknown frame is saved for diagnostics");
            BattAssertSafe("Unknown sweep result scenario", env, "dungeons");
        }

        // ---- a sweep that does not use a key stops after one tap
        {
            var d = new BattDungeons();
            var sim = BattDungeonSim(d);
            sim.Link(BModal, "DungeonModal.SweepLast", BModal);   // the key does not drop
            var env = BattNewEnv(sim, BattDungeonSettings());
            TaskOutcome o = BattDungeonTask(d).Run(env.Ctx);
            Check(o.Status == TaskStatus.Failed && env.Names.Count(n => n == "DungeonModal.SweepLast") == 1, "A sweep whose key count does not drop is not repeated (" + o.Summary + ")");
        }

        // ---- progress without the fight guard sweeps instead
        {
            var d = new BattDungeons { Keys = new[] { 2, 0, 0, 0 } };
            var env = BattNewEnv(BattDungeonSim(d), BattDungeonSettings(DungeonModes.Progress, DungeonModes.Off));
            TaskOutcome o = BattDungeonTask(d).Run(env.Ctx);
            Check(!env.Names.Contains("DungeonModal.Enter") && env.Names.Count(n => n == "DungeonModal.SweepLast") == 2 && o.Status == TaskStatus.Done, "Progress with the dungeon-fight guard off never presses Enter and sweeps the keys (" + o.Summary + ")");
            Check(env.Ctx.Knowledge.Dungeons.Note != null && env.Ctx.Knowledge.Dungeons.Note.Contains("guard"), "The status says why it only swept");
        }

        // ---- progress with the guard: a win, then a loss (limit 1) falls back to sweeping the last key
        {
            var d = new BattDungeons { Keys = new[] { 3, 0, 0, 0 } };
            d.Fights.Enqueue(true); d.Fights.Enqueue(false);
            var env = BattNewEnv(BattDungeonSim(d), BattDungeonSettings(DungeonModes.Progress, DungeonModes.Off), new[] { "dungeon-fight" });
            TaskOutcome o = BattDungeonTask(d).Run(env.Ctx);
            string[] expected = { "Nav.Dungeons", "Dungeons.Open0", "DungeonModal.Enter", "DungeonModal.Enter", "DungeonModal.SweepLast", "DungeonModal.SweepLast", "DungeonModal.Close", "Nav.CloseDungeons" };
            Check(env.Names.SequenceEqual(expected), "Progress: win, loss, then Sweep Last for the remaining keys [" + env.Taken + "]");
            Check(d.Enters == 2 && d.Keys[0] == 0, "Two fights and two sweeps used the three keys (keys " + d.Keys[0] + ")");
            Check(env.Ctx.Knowledge.Dungeons.FailedToday[DungeonIds.HammerThief] == 1, "The loss is counted for the day");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("Fought Hammer Thief x2 (1 won)") && o.Summary.Contains("swept Hammer Thief x2"), "The outcome reports fights and sweeps: " + o.Summary);
            BattAssertSafe("Progress scenario", env, "dungeons");
        }

        // ---- progress first steps to the highest difficulty with the right arrow
        {
            var d = new BattDungeons { Keys = new[] { 1, 0, 0, 0 }, ArrowRight = true };
            d.Fights.Enqueue(true);
            var env = BattNewEnv(BattDungeonSim(d), BattDungeonSettings(DungeonModes.Progress, DungeonModes.Off), new[] { "dungeon-fight" });
            BattDungeonTask(d).Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Nav.Dungeons", "Dungeons.Open0", "DungeonModal.ArrowRight", "DungeonModal.Enter", "DungeonModal.Close", "Nav.CloseDungeons" }), "Progress steps to the highest unlocked difficulty before Enter [" + env.Taken + "]");
        }

        // ---- Enter that never leaves the window did not start a fight: not counted as a loss, swept instead
        {
            var d = new BattDungeons { Keys = new[] { 2, 0, 0, 0 }, AfterEnter = BModal };
            var env = BattNewEnv(BattDungeonSim(d), BattDungeonSettings(DungeonModes.Progress, DungeonModes.Off), new[] { "dungeon-fight" });
            TaskOutcome o = BattDungeonTask(d).Run(env.Ctx);
            Check(env.Names.Count(n => n == "DungeonModal.Enter") == 1 && env.Names.Count(n => n == "DungeonModal.SweepLast") == 2, "An Enter that leaves the window unchanged is tapped once, then the keys are swept [" + env.Taken + "]");
            DungeonStatus st = env.Ctx.Knowledge.Dungeons;
            Check(!st.FailedToday.ContainsKey(DungeonIds.HammerThief) || st.FailedToday[DungeonIds.HammerThief] == 0, "...and is not counted as a lost fight");
        }

        // ---- more failures allowed per day
        {
            var d = new BattDungeons { Keys = new[] { 3, 0, 0, 0 } };
            d.Fights.Enqueue(false); d.Fights.Enqueue(false); d.Fights.Enqueue(true);
            var env = BattNewEnv(BattDungeonSim(d), BattDungeonSettings(DungeonModes.Progress, DungeonModes.Off, maxFailed: 2), new[] { "dungeon-fight" });
            TaskOutcome o = BattDungeonTask(d).Run(env.Ctx);
            Check(d.Enters == 2 && env.Ctx.Knowledge.Dungeons.FailedToday[DungeonIds.HammerThief] == 2 && env.Names.Count(n => n == "DungeonModal.SweepLast") == 3, "Two losses are allowed with MaxFailedPerDay 2, then the three keys are swept (" + o.Summary + ")");
        }

        // ---- the battle screen is unknown: stop with Attention, tap nothing else
        {
            var d = new BattDungeons { Keys = new[] { 2, 0, 0, 0 }, AfterEnter = BUnknown };
            d.Fights.Enqueue(true);
            var env = BattNewEnv(BattDungeonSim(d), BattDungeonSettings(DungeonModes.Progress, DungeonModes.Off), new[] { "dungeon-fight" });
            TaskOutcome o = BattDungeonTask(d).Run(env.Ctx);
            Check(o.Status == TaskStatus.Attention && o.Attention.Contains("needs a capture of the dungeon battle or result screen") && env.Names.Last() == "DungeonModal.Enter", "Unknown battle/result screen: Attention and no further tap (" + o.Summary + ")");
        }

        // ---- cancellation and device trouble never throw
        {
            var d = new BattDungeons();
            var env = BattNewEnv(BattDungeonSim(d), BattDungeonSettings());
            var cts = new System.Threading.CancellationTokenSource(); cts.Cancel();
            env.Ctx.Cancel = cts.Token;
            TaskOutcome o = BattDungeonTask(d).Run(env.Ctx);
            Check(o.Status == TaskStatus.Blocked && env.Input.Intended.Count == 0, "A cancelled run does nothing");
            var brokenEnv = BattNewEnv(BattDungeonSim(new BattDungeons()), BattDungeonSettings());
            var failing = new DungeonTask { PageReader = (f, ocr) => { throw new InvalidOperationException("boom"); } };
            TaskOutcome crashed = failing.Run(brokenEnv.Ctx);
            Check(crashed.Status == TaskStatus.Failed, "An unexpected exception becomes a Failed outcome, not a throw (" + crashed.Summary + ")");
        }
    }

    // ================================================================================================ PvP

    sealed class BattPvp
    {
        public int Tickets = 4;
        public int Challenged = -1;
        public bool DropTickets = true;
        public int ListReads;
        public bool RenameAtFight;
        public int? TicketsOnSecondRead;
        public bool DoublePowerAtFight;
        public int ProfileCalls;
        public List<StatCard> Cards = new List<StatCard>
        {
            BattCard("Alpha", 900e6, 100e6, 800e6), BattCard("Bravo", 600e6, 60e6, 500e6), BattCard("Charlie", 30e6, 3e6, 15e6), BattCard("Delta", 20e6, 2e6, 10e6), BattCard("Echo", 5e6, 1e6, 5e6)
        };
        public string[] Names = { "Alpha", "Bravo", "Charlie", "Delta", "Echo" };
    }

    static BattSim BattPvpSim(BattPvp p)
    {
        var sim = new BattSim(BHome).Standard().Sequence(BBattle, BBattle2, BResult);
        for (int i = 0; i < 5; i++)
        {
            int row = i;
            sim.Link(BChoose, "ChooseOpponent.Challenge" + row, () => { p.Challenged = row; if (p.DropTickets) p.Tickets--; return BBattle; });
        }
        return sim;
    }

    static PvpTask BattPvpTask(BattPvp p, bool realReaders = false)
    {
        var task = new PvpTask { Odds = new OddsOptions { Seeds = 200, SensitivitySeeds = 50 } };
        task.LeagueReader = (f, o) => new PvpLeagueInfo { League = "Gold League", OwnRank = 17, Confidence = 1 };
        task.ProfileReader = ctx =>
        {
            StatCard c = p.Cards[p.ProfileCalls % p.Cards.Count].Clone();
            p.ProfileCalls++;
            return new ProfileRead { Card = c, Confidence = 1, HeaderOk = true, ReachedEnd = true };
        };
        if (!realReaders)
        {
            task.OpponentsReader = (f, o) =>
            {
                p.ListReads++;
                var info = new OpponentsInfo { Tickets = p.ListReads >= 2 && p.TicketsOnSecondRead.HasValue ? p.TicketsOnSecondRead.Value : p.Tickets, MaxTickets = 5, Confidence = 1 };
                for (int i = 0; i < 5; i++)
                    info.Rows.Add(new OpponentRow { Index = i, Name = p.RenameAtFight && p.ListReads >= 2 ? "Other" + i : p.Names[i], Power = 1e6 * (i + 1) * (p.DoublePowerAtFight && p.ListReads >= 2 ? 2 : 1), Stars = 5 - i, ChallengeButton = true });
                return info;
            };
            task.ResultReader = (f, o) => new PvpResultInfo { Outcome = AnvilAide.Game.FightOutcome.Win, Stars = 5, OwnName = "Corvo58", OpponentName = p.Challenged >= 0 ? p.Names[p.Challenged] : null, Confidence = 1 };
        }
        return task;
    }

    static Action<AutomationSettings> BattPvpSettings(bool autoFight = false, int keep = 0, double minWin = 0.8)
    {
        return s => { s.Pvp.ScanEnabled = true; s.Pvp.AutoFight = autoFight; s.Pvp.KeepTickets = keep; s.Pvp.MinWinProbability = minWin; };
    }

    static string[] BattScanTaps(int rows)
    {
        var list = new List<string> { "Nav.Pvp", "PvpLeague.Challenge" };
        for (int i = 0; i < rows; i++) { list.Add("ChooseOpponent.Avatar" + i); list.Add("Profile.CloseOpponent"); }
        return list.ToArray();
    }

    [TestGroup("TasksBattlePvp")]
    static void TasksBattlePvpTests()
    {
        var t0 = new PvpTask();
        var s0 = new AutomationSettings();
        Check(t0.IsEnabled(s0) && t0.Id == "pvp" && !s0.Pvp.AutoFight, "The PvP scan is on by default and auto-fight is off");
        s0.Pvp.ScanEnabled = false;
        Check(!t0.IsEnabled(s0), "PvP is off when neither scanning nor fighting is on");

        // ---- no own card, or one that is too old: a clear outcome, nothing touched
        {
            var p = new BattPvp();
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings());
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && o.Summary.Contains("my stats") && o.NextDueUtc.HasValue && o.NextDueUtc.Value <= env.Clock.Now.AddMinutes(35) && o.NextDueUtc.Value >= env.Clock.Now.AddMinutes(25) && env.Sim.Device.Captures == 0 && env.Input.Intended.Count == 0,
                "No own card: NothingToDo 'needs my stats', due in about 30 minutes (the My stats task reads the card in between), game untouched (" + o.Summary + ")");
            StatCard old = BattOwnerCard(env.Clock.Now); old.CapturedUtc = env.Clock.Now.AddHours(-20);
            env.Ctx.Knowledge.OwnCard = old;
            o = BattPvpTask(p).Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && o.Summary.Contains("my stats") && env.Input.Intended.Count == 0, "A 20 hour old own card (refresh every 6 h) is too stale: ask for the My stats task first (" + o.Summary + ")");
        }

        // ---- the scan of five rows
        {
            var p = new BattPvp();
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings());
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            var expected = BattScanTaps(5).Concat(new[] { "ChooseOpponent.Close", "Nav.ClosePvp" }).ToArray();
            Check(env.Names.SequenceEqual(expected), "Scan: league, Challenge (free), then each avatar and its close, then back to Home [" + env.Taken + "]");
            Check(o.Status == TaskStatus.Done && !env.Names.Any(n => n.StartsWith("ChooseOpponent.Challenge", StringComparison.Ordinal)), "A scan never presses a row's Challenge (that spends a ticket)");
            PvpScan scan = env.Ctx.Knowledge.Pvp;
            Check(scan != null && scan.Candidates.Count == 5 && scan.Tickets == 4 && scan.Rank == 17 && scan.Own != null && scan.Own.Name == "Corvo58", "Knowledge.Pvp holds five candidates, 4 tickets, rank 17 and the own card");
            Check(scan != null && scan.Candidates.All(c => c.Odds != null && c.Odds.Valid && c.WinLow <= c.WinProbability + 1e-9 && c.WinHigh + 1e-9 >= c.WinProbability), "Every candidate has odds and a band");
            PvpCandidate best = scan == null ? null : scan.Candidates.FirstOrDefault(c => c.Recommended);
            Check(best != null && scan.Candidates.Count(c => c.Recommended) == 1 && best.Row == 2 && best.Card.Name == "Charlie", "The recommendation is the best expected stars: Charlie in row 3 (" + (best == null ? "none" : best.Row + " " + best.Card.Name) + ")");
            Check(scan != null && scan.Candidates[0].WinProbability < 0.1 && scan.Candidates[2].WinProbability > 0.9 && scan.Candidates[4].WinProbability > 0.9, "Odds: hopeless against the strongest, near-certain against the weak ("
                + string.Join(", ", scan.Candidates.Select(c => c.Card.Name + " " + BattleSupport.Pct(c.WinProbability))) + ")");
            Check(scan != null && Math.Abs(scan.Candidates[2].ExpectedStars - scan.Candidates[2].WinProbability * 3) < 1e-9 && scan.Candidates.Select(c => c.Stars).SequenceEqual(new[] { 5, 4, 3, 2, 1 }), "Expected stars = P(win) x the row's stars");
            Check(scan != null && scan.Note.Contains("Best: Charlie (+3)"), "The note states the recommendation: " + (scan == null ? "" : scan.Note));
            Check(env.History.Count("pvp-scans") == 1, "One 'pvp-scans' history record was appended");
            PvpScanRecord rec = env.History.Read<PvpScanRecord>("pvp-scans", 5).Single();
            Check(rec.Candidates.Count == 5 && rec.Candidates.Count(c => c.Recommended) == 1 && rec.Candidates[2].Card != null && rec.Candidates[2].Card.TotalDamage == 3e6 && rec.Tickets == 4, "The history record round-trips with the five cards");
            Check(o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - env.Clock.Now.AddHours(6)).TotalMinutes) < 30, "NextDue is the rescan interval (6 h) when tickets remain: " + o.NextDueUtc);
            Check(env.Sim.Current == BHome, "The game is left on Home");
            BattAssertSafe("PvP scan", env, "pvp");
        }

        // ---- a sure win worth 5 stars ends the scan (the owner, 2026-12-27)
        {
            StatCard weak = BattCard("Alpha", 30e6, 3e6, 15e6);
            var p = new BattPvp(); p.Cards[0] = weak;
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings());
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            PvpScan scan = env.Ctx.Knowledge.Pvp;
            Check(env.Names.SequenceEqual(BattScanTaps(1).Concat(new[] { "ChooseOpponent.Close", "Nav.ClosePvp" })), "A +5 opponent at 90% or better: no other profile is opened [" + env.Taken + "]");
            Check(o.Status == TaskStatus.Done && scan != null && scan.Candidates.Count == 1 && scan.Candidates[0].Recommended && scan.Candidates[0].WinProbability >= 0.9 && scan.Note.Contains("other 4 opponent(s) were not opened"),
                "The +5 opponent is the recommendation and the note says why the scan stopped (" + (scan == null ? "" : scan.Note) + ")");
            BattAssertSafe("PvP early stop", env, "pvp");

            p = new BattPvp(); p.Cards[0] = weak;
            env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true, keep: 3), new[] { "pvp-fight" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            o = BattPvpTask(p).Run(env.Ctx);
            Check(p.Challenged == 0 && p.Tickets == 3 && env.Names.Take(5).SequenceEqual(BattScanTaps(1).Concat(new[] { "ChooseOpponent.Challenge0" })), "Auto-fight fights the sure +5 opponent straight after its profile [" + env.Taken + "]");
            BattAssertSafe("PvP early stop auto-fight", env, "pvp");
        }
        {
            // an incomplete profile, or stars that were not read, never end the scan
            var p = new BattPvp(); p.Cards[0] = BattCard("Alpha", 30e6, 3e6, 15e6, complete: false);
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings());
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            BattPvpTask(p).Run(env.Ctx);
            Check(env.Ctx.Knowledge.Pvp.Candidates.Count == 5, "An incompletely read +5 opponent does not end the scan");

            p = new BattPvp(); p.Cards[0] = BattCard("Alpha", 30e6, 3e6, 15e6);
            env = BattNewEnv(BattPvpSim(p), BattPvpSettings());
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            PvpTask task = BattPvpTask(p);
            var reader = task.OpponentsReader;
            task.OpponentsReader = (f, r) => { OpponentsInfo info = reader(f, r); info.Rows[0].Stars = null; return info; };
            task.Run(env.Ctx);
            Check(env.Ctx.Knowledge.Pvp.Candidates.Count == 5, "Stars that were only assumed do not end the scan");
        }
        {
            // the thresholds: below 90% the scan goes on, and a higher auto-fight minimum counts instead of 90%
            var p = new BattPvp(); p.Cards[0] = BattCard("Long", 300e6, 36e6, 225e6);
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings());
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            BattPvpTask(p).Run(env.Ctx);
            PvpScan scan = env.Ctx.Knowledge.Pvp;
            Check(scan.Candidates.Count == 5 && scan.Candidates[0].WinProbability < 0.9, "A +5 opponent below 90% (" + BattleSupport.Pct(scan.Candidates[0].WinProbability) + ") does not end the scan");

            StatCard close = null; double chance = 0;
            StatCard me = BattOwnerCard(env.Clock.Now);
            for (double k = 1; k > 0.02 && close == null; k -= 0.01)
            {
                StatCard card = BattCard("Close", 300e6, 36e6 * k, 225e6 * k);
                chance = BattlePvp.Rank(me, new[] { 0 }, new[] { card }, new[] { 5 }, new OddsOptions { Seeds = 200, SensitivitySeeds = 50 })[0].WinProbability;
                if (chance >= 0.9 && chance < 1) close = card;
            }
            Check(close != null, "A +5 opponent between 90% and 100% exists for this test (" + BattleSupport.Pct(chance) + ")");
            if (close != null)
            {
                foreach (bool strict in new[] { false, true })
                {
                    p = new BattPvp(); p.Cards[0] = close;
                    env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true, keep: 4, minWin: strict ? 1 : 0.8), new[] { "pvp-fight" });
                    env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
                    BattPvpTask(p).Run(env.Ctx);
                    Check(env.Ctx.Knowledge.Pvp.Candidates.Count == (strict ? 5 : 1), strict ? "With a minimum chance of 100% set, " + BattleSupport.Pct(chance) + " does not end the scan" : "With the minimum at 80%, " + BattleSupport.Pct(chance) + " ends the scan");
                }
            }
        }

        // ---- no tickets: wait for the reset
        {
            var p = new BattPvp { Tickets = 0 };
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings());
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            Check(o.Status == TaskStatus.Done && o.NextDueUtc.HasValue && o.NextDueUtc.Value.Date == new DateTime(2026, 11, 6), "With 0 tickets the next scan is due at the reset (" + o.NextDueUtc + ")");
        }

        // ---- an unreadable profile ranks last and never gets recommended
        {
            var p = new BattPvp();
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings());
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            var task = BattPvpTask(p);
            int calls = 0;
            task.ProfileReader = ctx => { calls++; return calls == 3 ? null : new ProfileRead { Card = p.Cards[calls - 1].Clone(), Confidence = 1, HeaderOk = true }; };
            TaskOutcome o = task.Run(env.Ctx);
            PvpScan scan = env.Ctx.Knowledge.Pvp;
            Check(o.Status == TaskStatus.Done && scan.Candidates[2].Odds != null && !scan.Candidates[2].Odds.Valid && !scan.Candidates[2].Recommended && scan.Candidates.Count(c => c.Recommended) == 1 && scan.Candidates[3].Recommended,
                "A profile that could not be read has no odds and is never recommended (best is row " + string.Join(",", scan.Candidates.Where(c => c.Recommended).Select(c => c.Row)) + ")");
        }

        // ---- auto-fight is refused without its guard
        {
            var p = new BattPvp();
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true));   // no guard enabled
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("guard") && !env.Names.Any(n => n.StartsWith("ChooseOpponent.Challenge", StringComparison.Ordinal)) && p.Challenged == -1, "Auto-fight is on but the 'pvp-fight' guard is off: scan only, no ticket spent (" + o.Summary + ")");
            // even a direct tap request is refused by SafeInput
            InputResult direct = env.Input.Tap(Catalog.ChooseOpponent.Challenge(2), ScreenId.ChooseOpponent, "pvp");
            Check(direct.Refusal != Refusal.None, "A Challenge tap without the guard is refused by SafeInput as well (" + direct.Refusal + ")");
        }

        // ---- auto-fight with the guard: one fight, then it stops at the tickets to keep
        {
            var p = new BattPvp();
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true, keep: 3), new[] { "pvp-fight" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            var expected = BattScanTaps(5).Concat(new[] { "ChooseOpponent.Challenge2", "PvpResult.Close" }).Concat(BattScanTaps(5).Skip(2)).Concat(new[] { "ChooseOpponent.Close", "Nav.ClosePvp" }).ToArray();
            Check(env.Names.SequenceEqual(expected), "Auto-fight: scan, one fight against the recommended row, close the result, rescan, stop at the kept tickets [" + env.Taken + "]");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("fought Charlie") && o.Summary.Contains("Win"), "The outcome reports the fight: " + o.Summary);
            Check(p.Challenged == 2 && p.Tickets == 3, "One ticket was spent on row 3");
            Check(env.History.Count("pvp-fights") == 1 && env.History.Count("pvp-scans") == 2, "The fight went to 'pvp-fights' and both scans to 'pvp-scans'");
            PvpFightRecord fight = env.History.Read<PvpFightRecord>("pvp-fights", 3).Single();
            Check(fight.Opponent == "Charlie" && fight.Outcome == "Win" && fight.Stars == 5 && fight.Own != null && fight.Own.Name == "Corvo58" && fight.OpponentCard != null && fight.OpponentCard.TotalDamage == 3e6 && fight.PredictedWin > 0.9,
                "The fight record has both cards, the result and the odds given beforehand");
            BattAssertSafe("PvP auto-fight", env, "pvp");
        }

        // ---- auto-fight conditions
        {
            var p = new BattPvp { Cards = new List<StatCard> { BattCard("Alpha", 900e6, 100e6, 800e6), BattCard("Bravo", 600e6, 60e6, 500e6), BattCard("Charlie", 500e6, 80e6, 600e6), BattCard("Delta", 400e6, 70e6, 550e6), BattCard("Echo", 300e6, 60e6, 480e6) } };
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true), new[] { "pvp-fight" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            Check(o.Status == TaskStatus.Done && p.Challenged == -1 && o.Summary.Contains("below the 80%"), "No fight when even the best chance is below the minimum (" + o.Summary + ")");
        }
        {
            var p = new BattPvp();
            p.Cards[2] = BattCard("Charlie", 30e6, 3e6, 15e6, complete: false);
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true), new[] { "pvp-fight" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            Check(p.Challenged != 2 && p.Challenged != -1, "The opponent whose profile was read incompletely is never fought; the best complete read is (row " + (p.Challenged + 1) + ": " + o.Summary + ")");
        }
        {
            // only the incomplete read would qualify: no ticket is spent at all
            var p = new BattPvp { Cards = new List<StatCard> { BattCard("Alpha", 900e6, 100e6, 800e6), BattCard("Bravo", 600e6, 60e6, 500e6), BattCard("Charlie", 30e6, 3e6, 15e6, complete: false), BattCard("Delta", 400e6, 70e6, 550e6), BattCard("Echo", 300e6, 60e6, 480e6) } };
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true), new[] { "pvp-fight" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            Check(p.Challenged == -1 && o.Summary.Contains("not read completely"), "No fight when the only opponent worth fighting was read incompletely (" + o.Summary + ")");
        }
        {
            // the recommendation (most expected stars) is a long shot, but a safe opponent exists: the safe one is fought
            var p = new BattPvp { Cards = new List<StatCard> { BattCard("Long", 300e6, 36e6, 225e6), BattCard("Alpha", 900e6, 100e6, 800e6), BattCard("Bravo", 600e6, 60e6, 500e6), BattCard("Delta", 400e6, 70e6, 550e6), BattCard("Echo", 5e6, 1e6, 5e6) } };
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true, keep: 3), new[] { "pvp-fight" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            PvpCandidate longShot = env.Ctx.Knowledge.Pvp.Candidates.Single(c => c.Row == 0);
            Check(longShot.WinProbability < 0.8 && longShot.Recommended, "The long shot (5 stars, " + BattleSupport.Pct(longShot.WinProbability) + " to win) is the recommendation");
            Check(p.Challenged == 4 && o.Status == TaskStatus.Done, "Auto-fight skips the long shot and fights the opponent that meets the minimum chance (row " + (p.Challenged + 1) + ": " + o.Summary + ")");
            BattAssertSafe("PvP long shot", env, "pvp");
        }
        {
            var p = new BattPvp();
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true), new[] { "pvp-fight" });
            StatCard own = BattOwnerCard(env.Clock.Now); own.Complete = false;
            env.Ctx.Knowledge.OwnCard = own;
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            Check(p.Challenged == -1 && o.Summary.Contains("not a complete read"), "No auto-fight with an incomplete own card (" + o.Summary + ")");
        }
        {
            var p = new BattPvp { Tickets = 3 };
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true, keep: 3), new[] { "pvp-fight" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            Check(p.Challenged == -1 && o.Summary.Contains("keeping 3"), "Tickets at the amount to keep are not spent (" + o.Summary + ")");
        }
        {
            var p = new BattPvp { RenameAtFight = true };
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true), new[] { "pvp-fight" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            Check(o.Status == TaskStatus.Blocked && p.Challenged == -1 && o.Summary.Contains("changed since the scan"), "A list that changed between the scan and the fight is not fought (" + o.Summary + ")");
        }
        {
            var p = new BattPvp { DoublePowerAtFight = true };   // same name on the row, a different player behind it
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true), new[] { "pvp-fight" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            Check(o.Status == TaskStatus.Blocked && p.Challenged == -1 && o.Summary.Contains("changed since the scan"), "A row whose power changed since the scan is not challenged even if the name matches (" + o.Summary + ")");
        }
        {
            var p = new BattPvp { TicketsOnSecondRead = 0 };
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true), new[] { "pvp-fight" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            Check(o.Status == TaskStatus.Blocked && p.Challenged == -1 && o.Summary.Contains("ticket count"), "Tickets that ran out between the scan and the fight are not challenged (" + o.Summary + ")");
        }
        {
            var p = new BattPvp { DropTickets = false };
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true), new[] { "pvp-fight" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
            Check(env.Names.Count(n => n == "ChooseOpponent.Challenge2") == 1 && o.Summary.Contains("did not drop"), "If the ticket count does not drop after a fight, no second fight is made (" + o.Summary + ")");
        }

        // ---- the real readers on the real captures (all five rows open the same captured opponent; an own card too weak for a sure win keeps the scan going)
        if (!BattNeedOcr("real PvP readers"))
        {
            var p = new BattPvp();
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings());
            StatCard weakOwn = BattOwnerCard(env.Clock.Now); weakOwn.TotalDamage /= 100; weakOwn.TotalHealth /= 100;
            env.Ctx.Knowledge.OwnCard = weakOwn;
            var task = new PvpTask { Odds = new OddsOptions { Seeds = 150, SensitivitySeeds = 40 } };
            TaskOutcome o = task.Run(env.Ctx);
            PvpScan scan = env.Ctx.Knowledge.Pvp;
            Check(o.Status == TaskStatus.Done && scan != null && scan.Candidates.Count == 5 && scan.Tickets == 4 && scan.Rank == 17, "Real captures: five candidates, 4 tickets, league rank 17 (" + o.Summary + ")");
            Check(scan != null && scan.Candidates.All(c => c.Card != null && c.Card.Name == "SwiftLynx61909" && c.Card.TotalDamage == 6.33e6 && c.Card.TotalHealth == 24.4e6 && c.Card.Complete && c.Odds.Valid), "Each row's profile is read in full (name, damage, health, complete)");
            Check(scan != null && scan.Candidates.Select(c => c.Stars).SequenceEqual(new[] { 5, 4, 3, 2, 1 }) && scan.Candidates.All(c => c.WinProbability < 0.9), "Stars come from the list (+5..+1); an own card a hundred times weaker is no sure win ("
                + string.Join(", ", scan.Candidates.Select(c => BattleSupport.Pct(c.WinProbability))) + ")");
            Check(env.Input.Intended.Count(i => i.Kind == "swipe") > 0, "The stat list scrolls are swipes inside the stat list corridor");
            BattAssertSafe("PvP scan on real captures", env, "pvp");

            env = BattNewEnv(BattPvpSim(new BattPvp()), BattPvpSettings());
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            new PvpTask { Odds = new OddsOptions { Seeds = 150, SensitivitySeeds = 40 } }.Run(env.Ctx);
            scan = env.Ctx.Knowledge.Pvp;
            Check(scan != null && scan.Candidates.Count == 1 && scan.Candidates[0].Row == 0 && scan.Candidates[0].Recommended && scan.Candidates[0].WinProbability > 0.9,
                "Real captures: a 6.3m / 24m opponent is no match for 14m / 83m, so the scan stops at the +5 row and recommends it");
        }

        // ---- real list, result and profile readers with an auto-fight
        if (!BattNeedOcr("real auto-fight"))
        {
            var p = new BattPvp { DropTickets = false };
            var env = BattNewEnv(BattPvpSim(p), BattPvpSettings(autoFight: true, keep: 0), new[] { "pvp-fight" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            PvpTask task = BattPvpTask(p, realReaders: true);
            TaskOutcome o = task.Run(env.Ctx);
            Check(p.Challenged == 2 && env.Names.Count(n => n == "ChooseOpponent.Challenge2") == 1 && env.Names.Count(n => n.StartsWith("ChooseOpponent.Challenge", StringComparison.Ordinal)) == 1, "Real list reader: the recommended row 3 (Kelda on the capture) is fought once; the ticket count (still 4 on the capture) stops a second fight (" + o.Summary + ")");
            PvpFightRecord fight = env.History.Count("pvp-fights") == 0 ? null : env.History.Read<PvpFightRecord>("pvp-fights", 2).FirstOrDefault();
            Check(fight != null && fight.Outcome == "Win" && fight.Stars == 5, "Real result reader: Win +5 is recorded (" + (fight == null ? "no record" : fight.Outcome + " " + fight.Stars + " " + fight.Opponent) + ")");
            BattAssertSafe("PvP real auto-fight", env, "pvp");
        }
    }

    // ================================================================================================ forge, gear and hammers

    static ForgedItemInfo BattForgedInfo(double newPrimary, double newCritDamage)
    {
        // the game's arrows agree with the numbers (green on the better main stat, red on the worse)
        bool newIsBigger = newPrimary > 1.22e6;
        var equipped = new ItemCard { Name = "Virtual Bow", Age = "Multiverse", Level = 60, PrimaryStat = "Damage", PrimaryValue = 1.22e6, Weapon = WeaponKind.Ranged, GameArrow = newIsBigger ? -1 : 1 };
        equipped.Stats["Critical Damage"] = 17.4; equipped.Stats["Ranged Damage"] = 14.2;
        var fresh = new ItemCard { Name = "Space Pistol", Age = "Space", Level = 115, PrimaryStat = "Damage", PrimaryValue = newPrimary, Weapon = WeaponKind.Ranged, IsNew = true, GameArrow = newIsBigger ? 1 : -1 };
        fresh.Stats["Critical Damage"] = newCritDamage; fresh.Stats["Ranged Damage"] = 14.2;
        return new ForgedItemInfo { Equipped = equipped, New = fresh, Confidence = 1 };
    }

    static Action<AutomationSettings> BattForgeSettings(bool gear = true, int reserve = 100)
    {
        return s => { s.Forge.Compare = true; s.Forge.AutoForgeGear = gear; s.Forge.ReserveHammers = reserve; };
    }

    [TestGroup("TasksBattleForge")]
    static void TasksBattleForgeTests()
    {
        BattleGear.OddsSeeds = 100;
        var t0 = new ForgeTask();
        var s0 = new AutomationSettings();
        Check(!t0.IsEnabled(s0) && t0.Id == "forge" && t0.Name == "Auto forge gear" && !s0.Forge.AutoForgeGear && s0.Forge.Compare, "Auto forge gear is off by default; comparing a forged item (passive) stays on");
        s0.Forge.AutoForgeGear = true;
        Check(t0.IsEnabled(s0), "Auto forge gear is on when its option is on");
        s0.Forge.AutoForgeGear = false; s0.Forge.AutoForge = true; s0.Forge.AutoDecide = true; s0.Forge.Compare = true;
        Check(!t0.IsEnabled(s0), "The old Auto Forge / Decide for me settings no longer switch the task on");
        Check(!new AutomationSettings().Forge.AutoForge && !new AutomationSettings().Forge.AutoDecide, "...and both are off for a fresh install");

        // ---- off: nothing happens
        {
            var env = BattNewEnv(new BattSim(BHome).Standard(), BattForgeSettings(gear: false), new[] { "forge", "forge-decision" });
            TaskOutcome o = new ForgeTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && env.Input.Intended.Count == 0 && o.NextDueUtc.HasValue && o.NextDueUtc.Value - env.Clock.Now >= TimeSpan.FromHours(12), "Auto forge gear off: nothing to do, no tap, no look for 12 hours (" + o.Summary + ")");
        }

        // ---- a popup on screen, no own card: compared (unknown), published, left for the owner, nothing tapped (real capture and readers)
        if (!BattNeedOcr("real forged item"))
        {
            var env = BattNewEnv(new BattSim(BForged).Standard(), BattForgeSettings(), new[] { "forge", "forge-decision" });
            TaskOutcome o = new ForgeTask().Run(env.Ctx);
            GearCompare g = env.Ctx.Knowledge.Gear;
            Check(o.Status == TaskStatus.Done && env.Input.Intended.Count == 0 && env.Sim.Current == BForged, "A forged item with no own card is left alone: no tap at all (" + o.Summary + ")");
            Check(g != null && g.Verdict == "unknown" && g.Decision == "left for the owner" && env.History.Count("gear") == 1, "...it is published as 'unknown', left for the owner, one history record");
        }

        // ---- a popup on screen, own card fresh: the policy sells a worse item (real capture and readers)
        if (!BattNeedOcr("real automatic sell"))
        {
            var env = BattNewEnv(new BattSim(BForged).Standard(), BattForgeSettings(reserve: 10000000), new[] { "forge", "forge-decision" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = new ForgeTask().Run(env.Ctx);
            GearCompare g = env.Ctx.Knowledge.Gear;
            Check(env.Names.SequenceEqual(new[] { "ForgedItem.Sell" }) && g.Decision == "sold" && env.Sim.Current == BAfterSell, "A forged item left on screen is compared and, being much weaker, sold; then the run ends below the reserve [" + env.Taken + "] (" + o.Summary + ")");
            Check(g.Equipped.Name == "Virtual Bow" && g.New.Name == "Space Pistol" && g.Delta != null && g.Delta.DpsChangePercent < 0 && !g.Passive, "Knowledge.Gear: Virtual Bow vs Space Pistol (damage " + (g.Delta == null ? "?" : g.Delta.DpsChangePercent.ToString("0") + "%") + ")");
            GearRecord rec = env.History.Read<GearRecord>("gear", 1)[0];
            Check(env.History.Count("gear") == 1 && rec.Decision == "sold" && !string.IsNullOrEmpty(rec.Reason) && rec.Reason.StartsWith("sold", StringComparison.Ordinal), "The 'gear' history says what was decided and why (" + rec.Reason + ")");
            BattAssertSafeForge("Forge popup sell", env);

            var off = BattNewEnv(new BattSim(BForged).Standard(), BattForgeSettings(), new[] { "forge" });
            off.Ctx.Knowledge.OwnCard = BattOwnerCard(off.Clock.Now);
            o = new ForgeTask().Run(off.Ctx);
            Check(off.Input.Intended.Count == 0 && off.Ctx.Knowledge.Gear.Decision == "left for the owner" && o.Summary.Contains("guard"), "With the 'forge-decision' guard off nothing is tapped and the popup is left (" + o.Summary + ")");
        }

        // ---- equip a better item (scripted card reading): the own card becomes an estimate, the run stops
        {
            var env = BattNewEnv(new BattSim(BForged).Standard(), BattForgeSettings(reserve: 10000000), new[] { "forge", "forge-decision" });
            StatCard own = BattOwnerCard(env.Clock.Now);
            env.Ctx.Knowledge.OwnCard = own;
            var task = new ForgeTask { ItemReader = (f, o) => BattForgedInfo(3e6, 40) };
            TaskOutcome o2 = task.Run(env.Ctx);
            GearCompare g = env.Ctx.Knowledge.Gear;
            Check(env.Names.SequenceEqual(new[] { "ForgedItem.Equip" }) && g.Verdict == "better" && g.Decision == "equipped", "A clearly better weapon is equipped (" + o2.Summary + ")");
            StatCard after = env.Ctx.Knowledge.OwnCard;
            Check(after != null && after.Source == "hypothetical" && !after.Complete && after.TotalDamage > own.TotalDamage && after.CapturedUtc == own.CapturedUtc && after.Power == own.Power, "After Equip the own card is replaced by the estimate (Source 'hypothetical', not Complete, last read power kept)");
            BattAssertSafeForge("Forge equip", env);
        }

        // ---- the decided popup lingers for a few captures: it is never decided twice
        {
            var sim = new BattSim(BForged).Standard().Register("stale", BattCopy(GameFrame(BForged))).Sequence("stale", "stale", "stale", BAfterSell).Link(BForged, "ForgedItem.Equip", "stale");
            var env = BattNewEnv(sim, BattForgeSettings(reserve: 10000000), new[] { "forge", "forge-decision" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            var task = new ForgeTask { ItemReader = (f, o) => BattForgedInfo(3e6, 40) };
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "ForgedItem.Equip" }) && o.Status == TaskStatus.Done, "A popup still on screen after Equip is not equipped or sold a second time [" + env.Taken + "] (" + o.Summary + ")");
            Check(env.History.Count("gear") == 1, "...and is compared once");
        }
        {
            var sim = new BattSim(BForged).Standard().Link(BForged, "ForgedItem.Equip", BForged);   // the tap changes nothing
            var env = BattNewEnv(sim, BattForgeSettings(), new[] { "forge", "forge-decision" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            var task = new ForgeTask { ItemReader = (f, o) => BattForgedInfo(3e6, 40) };
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "ForgedItem.Equip" }) && o.Status == TaskStatus.Blocked && o.Summary.Contains("same popup"), "A popup that never goes away after Equip stops the run after one tap [" + env.Taken + "] (" + o.Summary + ")");
        }
        {
            var env = BattNewEnv(new BattSim(BForged).Standard(), BattForgeSettings(), new[] { "forge", "forge-decision" });
            env.Input.DryRun = true;
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            StatCard own = env.Ctx.Knowledge.OwnCard;
            var task = new ForgeTask { ItemReader = (f, o) => BattForgedInfo(3e6, 40) };
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "ForgedItem.Equip" }) && o.Status == TaskStatus.Done && env.History.Count("gear") == 1 && env.Ctx.Knowledge.Gear.Decision == "left for the owner", "Dry run: one intended Equip, recorded as left for the owner, no repeat while the screen cannot change [" + env.Taken + "]");
            Check(ReferenceEquals(env.Ctx.Knowledge.OwnCard, own), "Dry run: an Equip that was not sent does not turn the own card into an estimate");
        }

        // ---- reasons the decision is left to the owner
        {
            Func<Action<BattEnv>, ForgeTask, Tuple<BattEnv, TaskOutcome>> run = (prep, task) =>
            {
                var env = BattNewEnv(new BattSim(BForged).Standard(), BattForgeSettings(), new[] { "forge", "forge-decision" });
                env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
                prep(env);
                return Tuple.Create(env, task.Run(env.Ctx));
            };
            var good = new ForgeTask { ItemReader = (f, o) => BattForgedInfo(3e6, 40) };
            var r1 = run(e => e.Ctx.Knowledge.OwnCard = null, good);
            Check(r1.Item1.Input.Intended.Count == 0 && r1.Item1.Ctx.Knowledge.Gear.Verdict == "unknown" && r1.Item1.Ctx.Knowledge.Gear.Decision == "left for the owner", "No own card: the item is not decided (" + r1.Item2.Summary + ")");
            var r2 = run(e => { StatCard old = BattOwnerCard(e.Clock.Now); old.CapturedUtc = e.Clock.Now.AddHours(-30); e.Ctx.Knowledge.OwnCard = old; }, good);
            Check(r2.Item1.Input.Intended.Count == 0 && r2.Item2.Summary.Contains("older"), "A stale own card is not enough to sell or equip (" + r2.Item2.Summary + ")");
            var r2b = run(e => { StatCard est = BattOwnerCard(e.Clock.Now); est.Source = "hypothetical"; est.Complete = false; e.Ctx.Knowledge.OwnCard = est; }, good);
            Check(r2b.Item1.Input.Intended.Count == 0 && r2b.Item2.Summary.Contains("estimate"), "The estimate an Equip leaves behind is never decided on (" + r2b.Item2.Summary + ")");
            var r2c = run(e => { StatCard part = BattOwnerCard(e.Clock.Now); part.Complete = false; e.Ctx.Knowledge.OwnCard = part; }, good);
            Check(r2c.Item1.Input.Intended.Count == 0 && r2c.Item2.Summary.Contains("not read completely"), "An incomplete own card is never decided on (" + r2c.Item2.Summary + ")");
            var r3 = run(e => { }, new ForgeTask { ItemReader = (f, o) => new ForgedItemInfo { Confidence = 0 } });
            Check(r3.Item1.Input.Intended.Count == 0 && r3.Item1.Ctx.Knowledge.Gear.Verdict == "unknown", "An unreadable popup is not decided");
            var half = BattForgedInfo(3e6, 40); half.Confidence = 0.5;
            var r4 = run(e => { }, new ForgeTask { ItemReader = (f, o) => half });
            Check(r4.Item1.Input.Intended.Count == 0 && r4.Item2.Summary.Contains("not read completely"), "A half-read popup is not decided (" + r4.Item2.Summary + ")");
        }

        // ---- the legacy game Auto Forge is never opened or started
        {
            var env = BattNewEnv(new BattSim(BHome).Standard(), s => { s.Forge.AutoForge = true; s.Forge.AutoDecide = true; s.Forge.AutoForgeGear = false; }, new[] { "auto-forge", "forge-decision" });
            TaskOutcome o = new ForgeTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && env.Input.Intended.Count == 0, "The old Auto Forge setting on its own taps nothing, even with its guard on");
        }

        // ---- the Home and Auto Forge readers on the real captures
        if (!BattNeedOcr("hammer readers"))
        {
            foreach (string file in new[] { "02-home.png", "96-home.png", "99d-home.png" })
            {
                HammerInfo h = Readers.Hammers(GameFrame(file), GameOcr());
                Check(h.Count.HasValue && h.Count.Value > 1000 && h.Count.Value < 100000 && h.Confidence == 1, "Hammers on " + file + " read " + (h.Count.HasValue ? h.Count.Value.ToString() : "nothing"));
            }
            Check(Readers.Hammers(GameFrame("02-home.png"), GameOcr()).Count == 20696, "Hammers on 02-home.png is 20696");
            Check(Readers.Hammers(new Frame(1080, 1920), GameOcr()).Confidence == 0 && Readers.Hammers(new Frame(1920, 1080), GameOcr()).Confidence == 0, "Hammers on blank frames report no confidence and do not throw");
            AutoForgeInfo a = Readers.AutoForge(GameFrame(BAutoForge), GameOcr());
            Check(a.HammersAtOnce == 18 && a.StartButton && a.ContinueWhenFound && a.Confidence == 1, "Auto Forge popup: 18 hammers at once, Start button, continue box checked (read " + a.HammersAtOnce + ", start " + a.StartButton + ", continue " + a.ContinueWhenFound + ")");
            Check(Readers.AutoForge(GameFrame("02-home.png"), GameOcr()).Confidence == 0, "The Auto Forge reader refuses another screen");
        }
    }

    /// <summary>
    /// BattAssertSafe for Auto forge gear: Home.Anvil (one hammer per tap, guard "forge") is the one target whose name BattAssertSafe flags, and
    /// nothing else but the anvil, Sell and Equip may be tapped.
    /// </summary>
    static void BattAssertSafeForge(string label, BattEnv env)
    {
        var bad = new List<string>();
        foreach (IntendedInput i in env.Input.Intended)
        {
            if (i.Task != "forge") bad.Add("task name '" + i.Task + "' on " + i);
            if (i.Kind != "tap") bad.Add(i + " is not a tap");
            if (i.Name != "Home.Anvil" && i.Name != "ForgedItem.Sell" && i.Name != "ForgedItem.Equip") bad.Add(i + " is not the anvil, Sell or Equip");
            foreach (Zone z in Catalog.Forbidden(i.Screen)) if (z.Rect.Contains(i.X1, i.Y1)) bad.Add(i + " is inside forbidden zone " + z.Name);
            Target t = Catalog.Find(i.Name);
            if (t == null) bad.Add(i.Name + " is not a catalog target");
            else if (t.Guard != "forge" && t.Guard != "forge-decision") bad.Add(i.Name + " has guard " + t.Guard);
        }
        Check(bad.Count == 0, label + ": only the anvil, Sell and Equip were tapped, outside every forbidden zone, no gem or shop target" + (bad.Count == 0 ? "" : " (" + string.Join("; ", bad) + ")"));
    }

    // ================================================================================================ passive watch

    static void BattClassifiedInspect(BattEnv env, string file, out PassiveResult result, string overrideScreen = null)
    {
        Frame f = GameFrame(file);
        Classification c = new ScreenClassifier(GameOcr()).Classify(f);
        result = PassiveWatch.Inspect(env.Ctx, f, c);
    }

    [TestGroup("TasksBattlePassive")]
    static void TasksBattlePassiveTests()
    {
        if (BattNeedOcr("passive watch")) return;
        BattleGear.OddsSeeds = 100;
        PassiveWatch.Odds = new OddsOptions { Seeds = 200, SensitivitySeeds = 50 };
        try
        {
            // ---- forged item
            {
                var sim = new BattSim(BForged).Standard();
                var env = BattNewEnv(sim, null);
                env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
                PassiveResult r;
                BattClassifiedInspect(env, BForged, out r);
                GearCompare g = env.Ctx.Knowledge.Gear;
                Check(r.Handled && g != null && g.Passive && g.Equipped.Name == "Virtual Bow" && g.New.Name == "Space Pistol" && g.Delta != null && g.Decision == "left for the owner", "Passive: a forged item is compared (Passive = true): " + r.Summary);
                Check(env.Input.Intended.Count == 0 && sim.Device.Inputs.Count == 0 && sim.Device.Captures == 0, "Passive forged-item watch records no input and does not even capture");
                Check(env.History.Count("gear") == 1, "The comparison went to the gear history");
                BattClassifiedInspect(env, BForged, out r);
                Check(r.Handled && env.History.Count("gear") == 1 && r.Summary.Contains("already"), "The same popup on the next poll is not compared again: " + r.Summary);
                BattClassifiedInspect(env, "02-home.png", out r);
                Check(!r.Handled, "A Home frame is not passive-watch material");
                BattClassifiedInspect(env, BForged, out r);
                Check(env.History.Count("gear") == 2, "After another screen was seen, the popup counts as a new one");
                Check(sim.Device.Inputs.Count == 0 && env.Input.Intended.Count == 0, "Still no input after every poll");
                // a changed own card re-runs the comparison
                env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now.AddMinutes(5));
                BattClassifiedInspect(env, BForged, out r);
                Check(env.History.Count("gear") == 3, "A newer own card is a reason to compare the same popup again");
            }

            // ---- forged item without an own card, comparing off
            {
                var env = BattNewEnv(new BattSim(BForged).Standard(), null);
                PassiveResult r;
                BattClassifiedInspect(env, BForged, out r);
                Check(r.Handled && env.Ctx.Knowledge.Gear != null && env.Ctx.Knowledge.Gear.Verdict == "unknown" && env.Ctx.Knowledge.Gear.Delta == null, "Without an own card the popup is recorded as 'unknown', not guessed");
                var off = BattNewEnv(new BattSim(BForged).Standard(), s => s.Forge.Compare = false);
                BattClassifiedInspect(off, BForged, out r);
                Check(r.Handled && off.Ctx.Knowledge.Gear == null && off.History.Count("gear") == 0, "With comparing switched off nothing is published");
            }

            // ---- opponent profile
            {
                var sim = new BattSim(BOpp).Standard();
                var env = BattNewEnv(sim, null);
                env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
                PassiveResult r;
                BattClassifiedInspect(env, BOpp, out r);
                PvpScan scan = env.Ctx.Knowledge.Pvp;
                Check(r.Handled && scan != null && scan.Candidates.Count == 1 && scan.Note.StartsWith("Passive") && scan.Candidates[0].Card.Name == "SwiftLynx61909" && scan.Candidates[0].Odds.Valid, "Passive: an opponent profile gives a single-candidate 'Passive' scan: " + (scan == null ? r.Summary : scan.Note));
                Check(scan != null && scan.Candidates[0].WinProbability > 0.9 && scan.Candidates[0].WinLow <= scan.Candidates[0].WinProbability && !scan.Candidates[0].Card.Complete && scan.Candidates[0].Card.Stats.Count >= 3, "The odds come from the visible page only (not marked complete, " + (scan == null ? 0 : scan.Candidates[0].Card.Stats.Count) + " stat lines)");
                Check(env.Input.Intended.Count == 0 && sim.Device.Inputs.Count == 0 && sim.Device.Captures == 0, "Passive profile watch records no input and does not scroll");
                Check(env.History.Count("pvp-scans") == 1 && env.History.Read<PvpScanRecord>("pvp-scans", 1)[0].Passive, "A passive scan goes to the pvp-scans history, flagged Passive");
                BattClassifiedInspect(env, BOpp, out r);
                Check(r.Handled && env.History.Count("pvp-scans") == 1 && r.Summary.Contains("already"), "The same profile on the next poll is not published again: " + r.Summary);
                env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now.AddMinutes(10));
                BattClassifiedInspect(env, BOpp, out r);
                Check(env.History.Count("pvp-scans") == 2, "A newer own card refreshes the odds");
                // leaving the profile and coming back counts as new
                BattClassifiedInspect(env, BChoose, out r);
                Check(!r.Handled, "Choose an Opponent itself is not handled passively");
                BattClassifiedInspect(env, BOpp, out r);
                Check(env.History.Count("pvp-scans") == 3, "Re-opening the profile publishes again");
            }
            {
                var env = BattNewEnv(new BattSim(BOpp).Standard(), null);
                PassiveResult r;
                BattClassifiedInspect(env, BOpp, out r);
                Check(r.Handled && env.Ctx.Knowledge.Pvp == null && r.Summary.Contains("my stats"), "Without an own card an opponent profile gets no odds: " + r.Summary);
            }

            // ---- pvp result
            {
                var sim = new BattSim(BResult).Standard();
                var env = BattNewEnv(sim, null);
                env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
                var known = new PvpScan { ScannedUtc = env.Clock.Now, Own = env.Ctx.Knowledge.OwnCard };
                known.Candidates.Add(new PvpCandidate { Row = 0, Card = BattCard("SwiftLynx61909", 164e6, 6.33e6, 24.4e6), Stars = 5, Odds = new OddsResult { Valid = true }, WinProbability = 0.97, WinLow = 0.9, WinHigh = 1 });
                env.Ctx.Knowledge.Pvp = known;
                PassiveResult r;
                BattClassifiedInspect(env, BResult, out r);
                Check(r.Handled && r.Summary.Contains("Win") && env.History.Count("pvp-fights") == 1, "Passive: a PvP result is recorded: " + r.Summary);
                PvpFightRecord fight = env.History.Read<PvpFightRecord>("pvp-fights", 1)[0];
                Check(fight.Passive && fight.Outcome == "Win" && fight.Stars == 5 && fight.Opponent == "SwiftLynx61909" && fight.PredictedWin == 0.97 && fight.OpponentCard != null && fight.Own != null, "The record has the result, both cards and the odds we gave");
                BattClassifiedInspect(env, BResult, out r);
                Check(env.History.Count("pvp-fights") == 1, "The same result popup is not recorded twice");
                Check(env.Input.Intended.Count == 0 && sim.Device.Inputs.Count == 0, "No input for a watched result");
            }

            // ---- things it must ignore
            {
                var env = BattNewEnv(new BattSim(BHome).Standard(), null);
                env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
                Frame f = GameFrame(BForged);
                Check(!PassiveWatch.Inspect(env.Ctx, f, new Classification(ScreenId.ForgedItem, 0.3, "weak")).Handled, "A low-confidence classification is ignored");
                Check(!PassiveWatch.Inspect(env.Ctx, f, new Classification(ScreenId.Unknown, 0, "unknown")).Handled, "An unknown screen is ignored");
                Check(!PassiveWatch.Inspect(env.Ctx, f, null).Handled && !PassiveWatch.Inspect(null, f, null).Handled && !PassiveWatch.Inspect(env.Ctx, null, new Classification(ScreenId.ForgedItem, 1, "")).Handled, "Null arguments never throw");
                env.Ctx.Settings.PassiveWatch = false;
                Check(!PassiveWatch.Inspect(env.Ctx, f, new Classification(ScreenId.ForgedItem, 1, "forced")).Handled && env.History.Count("gear") == 0, "With PassiveWatch off nothing is read or recorded");
            }

            // ---- source check: passive watch never reaches for input or navigation
            {
                string src = File.ReadAllText(Path.Combine(project, "src", "Tasks", "PassiveWatch.cs"));
                string code = string.Join("\n", src.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
                Check(!code.Contains("ctx.Input") && !code.Contains("ctx.Nav") && !code.Contains(".Tap(") && !code.Contains("Swipe") && !code.Contains("DragCorridor") && !code.Contains("ProfileScanner"), "PassiveWatch.cs never uses ctx.Input, ctx.Nav, taps, swipes or the scrolling profile scanner");
            }
        }
        finally { PassiveWatch.Odds = null; }
    }

    // ================================================================================================ clan

    static readonly DateTime BattT0 = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);

    static ClanSnapshot BattClanSnap(DateTime at, string note, params string[] rows)
    {
        var s = new ClanSnapshot { ScannedUtc = at, ClanName = "Anvil", Note = note };
        foreach (string row in rows)
        {
            string[] p = row.Split('|');   // name|role|power|text
            s.Members.Add(new ClanMember { Name = p[0], Role = p[1], Power = double.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture), LastActiveText = p.Length > 3 ? p[3] : null });
        }
        return s;
    }

    [TestGroup("TasksBattleClanHistory")]
    static void TasksBattleClanHistoryTests()
    {
        // ---- age text
        var ages = new (string text, double minutes, double slackMinutes)[]
        {
            ("Online", 0, 0), ("online", 0, 0), ("Just now", 0, 0), ("15m ago", 15, 1), ("15 min ago", 15, 1), ("3h ago", 180, 60), ("3 hours ago", 180, 60), ("2d ago", 2880, 1440), ("2 days ago", 2880, 1440),
            ("1w ago", 10080, 10080), ("1mo ago", 43200, 43200), ("12h", 720, 60), ("  45m ago ", 45, 1)
        };
        foreach (var a in ages)
        {
            TimeSpan age, slack;
            bool ok = ClanHistory.TryParseAge(a.text, out age, out slack);
            Check(ok && Math.Abs(age.TotalMinutes - a.minutes) < 1e-6 && Math.Abs(slack.TotalMinutes - a.slackMinutes) < 1e-6, "Age '" + a.text + "' = " + a.minutes + " min (+" + a.slackMinutes + " rounding)" + (ok ? "" : " [not parsed]"));
        }
        foreach (string bad in new[] { null, "", "   ", "never", "ago", "abc 12", "12" })
        {
            TimeSpan age, slack;
            Check(!ClanHistory.TryParseAge(bad, out age, out slack), "Age '" + (bad ?? "null") + "' is not an age");
        }
        Check(ClanHistory.LastSeenFromText(BattT0, "3h ago") == BattT0.AddHours(-3) && ClanHistory.LastSeenFromText(BattT0, "Online") == BattT0 && ClanHistory.LastSeenFromText(BattT0, "x") == null, "LastSeenFromText is scan time minus age");

        // ---- a garbled age cannot push the estimate out of DateTime's range
        {
            TimeSpan age, slack;
            Check(!ClanHistory.TryParseAge("9999y ago", out age, out slack) && !ClanHistory.TryParseAge("9999mo ago", out age, out slack) && ClanHistory.LastSeenFromText(BattT0, "9999y ago") == null, "An absurd age ('9999y ago') is unreadable, not an exception");
            var weird = new ClanHistory();
            weird.Add(BattClanSnap(BattT0, null, "Zed|R1|1000|9999y ago", "Yan|R1|1000|3h ago"));
            Check(weird.Members.Count == 2 && weird.Find("Zed").LastSeenUtc == null && weird.Find("Yan").LastSeenUtc == BattT0.AddHours(-3), "A member with an absurd age is kept with an unknown last activity");
        }

        // ---- a scan read back from the history is the same scan even though JSON keeps whole milliseconds
        {
            var store = new BattMemoryHistory();
            DateTime exact = BattT0.AddTicks(7777);   // 0.78 ms past the second, like a real clock
            ClanSnapshot snap = BattClanSnap(exact, null, "Ann|Leader|50000000|1d ago");
            ClanHistory.Save(store, snap);
            ClanHistory loaded = ClanHistory.Load(store, exact);
            loaded.Add(snap);
            Check(loaded.SnapshotCount == 1 && loaded.Find("Ann").Scans == 1 && loaded.Find("Ann").PowerHistory.Count == 1, "The snapshot just saved and the same one in memory count once (" + loaded.SnapshotCount + " snapshots)");
        }

        // ---- merging
        var h = new ClanHistory();
        h.Add(BattClanSnap(BattT0.AddHours(30), null, "Ann|Leader|50000000|1d ago", "Bob|R3|20000000|Online", "Cid|R1|9000000|3d ago", "Dee|R1|1000|", "Eve|R2|7000000|Online"));
        h.Add(BattClanSnap(BattT0, null, "Ann|Leader|48000000|3h ago", "Bob|R3|20000000|2d ago", "Cid|R1|10000000|2d ago", "Dee|R1|1000|", "Fay|R1|5000000|5d ago", "Eve|R2|7000000|Online"));   // added out of order
        h.Add(BattClanSnap(BattT0.AddHours(6), null, "Ann|Leader|49000000|9h ago", "Bob|R3|20000000|2d ago", "Cid|R1|11000000|2d ago", "Dee|R1|1000|", "Fay|R1|5000000|5d ago", "Eve|R2|7000000|Online"));
        Check(h.SnapshotCount == 3, "Three snapshots are held");
        Func<string, ClanMemberHistory> m = n => h.Find(n);
        Check(m("Ann").LastSeenUtc == BattT0.AddHours(-3), "Same inactive stretch: the minimum 'scan time - age' over the snapshots is kept (Ann " + m("Ann").LastSeenUtc + ")");
        Check(m("Bob").LastSeenUtc == BattT0.AddHours(30), "Active again: a later snapshot that says 'Online' replaces the old estimate (Bob " + m("Bob").LastSeenUtc + ")");
        Check(m("Cid").LastSeenUtc == BattT0.AddDays(-2), "'2d ago' seen twice stays at scan time minus 2 days (Cid " + m("Cid").LastSeenUtc + ")");
        Check(m("Dee").LastSeenUtc == null && h.Unknown().Select(x => x.Name).SequenceEqual(new[] { "Dee" }), "No readable 'last active' means unknown, not guessed");
        Check(m("Eve").LastSeenUtc == BattT0.AddHours(30), "Online in every snapshot: last seen is the newest scan");
        Check(!m("Fay").InLatest && m("Ann").InLatest && h.Members.Count == 6, "Fay left the clan (not in the newest scan) but is kept; the others are current");
        Check(m("Ann").Role == "Leader" && m("Ann").LastActiveText == "1d ago" && m("Ann").Power == 50000000, "Role, power and text come from the newest snapshot");
        Check(h.Members.Take(5).All(x => x.InLatest) && !h.Members.Last().InLatest, "Current members are listed first");

        // ---- inactive
        DateTime asOf = BattT0.AddHours(30);
        List<ClanMemberHistory> inactive = h.Inactive(asOf, 1.0);
        Check(inactive.Select(x => x.Name).SequenceEqual(new[] { "Cid", "Ann" }), "Inactive for 1+ days as of the last scan: longest first, left and unknown members excluded (" + string.Join(",", inactive.Select(x => x.Name)) + ")");
        Check(h.Inactive(asOf, 3).Select(x => x.Name).SequenceEqual(new[] { "Cid" }), "Inactive for 3+ days as of the last scan: only Cid (" + string.Join(",", h.Inactive(asOf, 3).Select(x => x.Name)) + ")");
        Check(h.Inactive(BattT0.AddDays(10), 3).Count == 4, "Ten days later all four members with a known time are inactive (" + h.Inactive(BattT0.AddDays(10), 3).Count + ")");
        Check(h.Inactive(asOf, 0).Count == 4, "A zero-day threshold lists everyone with a known time (" + h.Inactive(asOf, 0).Count + ")");

        // ---- power trend
        Check(m("Cid").PowerHistory.Select(p => p.Power).SequenceEqual(new[] { 10000000.0, 11000000.0, 9000000.0 }) && m("Cid").PowerChange == -1000000 && m("Cid").PowerTrend == "down" && Math.Abs(m("Cid").PowerChangePercent + 10) < 1e-9, "Cid's power went 10m, 11m, 9m: down 10%");
        Check(m("Ann").PowerTrend == "up" && m("Ann").PowerChange == 2000000 && m("Eve").PowerTrend == "flat" && m("Eve").PowerChange == 0, "Ann is up, Eve is flat");
        Check(new ClanHistory().Members.Count == 0 && ClanHistory.FromSnapshots(null).Members.Count == 0 && new ClanHistory().ToMergedSnapshot() == null, "An empty history is empty");

        // ---- partial scans never remove anybody; duplicates and empty scans are ignored
        {
            var p = ClanHistory.FromSnapshots(new[]
            {
                BattClanSnap(BattT0, null, "Ann|Leader|1|1h ago", "Bob|R3|1|Online"),
                BattClanSnap(BattT0.AddHours(12), ClanHistory.PartialNote, "Ann|Leader|1|13h ago")
            });
            Check(p.Find("Bob").InLatest && p.Find("Ann").InLatest && p.Inactive(BattT0.AddHours(12), 0).Any(x => x.Name == "Ann"), "A first-page-only scan does not mark the members it did not show as gone");
            p.Add(BattClanSnap(BattT0.AddHours(12), null, "Zed|R1|1|1m ago"));
            Check(p.SnapshotCount == 2, "A second snapshot with the same scan time is ignored");
            p.Add(new ClanSnapshot { ScannedUtc = BattT0.AddHours(20) });
            p.Add(null);
            Check(p.SnapshotCount == 2, "An empty or null snapshot is ignored (a failed read must not erase history)");
            var full = ClanHistory.FromSnapshots(new[] { BattClanSnap(BattT0, null, "Ann|L|1|1h ago", "Bob|R3|1|Online"), BattClanSnap(BattT0.AddHours(12), null, "Ann|L|1|13h ago") });
            Check(!full.Find("Bob").InLatest, "A complete scan without Bob does mark him as gone");
        }

        // ---- merged snapshot
        {
            ClanSnapshot merged = h.ToMergedSnapshot();
            Check(merged.ScannedUtc == BattT0.AddHours(30) && merged.ClanName == "Anvil" && merged.Members.Count == 5 && merged.Members.Single(x => x.Name == "Bob").LastSeenUtc == BattT0.AddHours(30) && merged.Members.All(x => x.Name != "Fay"),
                "The merged snapshot has the current members with their merged last-seen times");
        }

        // ---- CSV
        {
            var c = ClanHistory.FromSnapshots(new[]
            {
                BattClanSnap(BattT0, null, "Ann, the \"Great\"|Leader|50000000|3d ago", "=cmd|R1|5|Online", "Old|R1|1|9d ago", "NoTime|R1|2|"),
                BattClanSnap(BattT0.AddDays(1), null, "Ann, the \"Great\"|Leader|55000000|4d ago", "=cmd|R1|5|Online", "NoTime|R1|2|")
            });
            string csv = c.ToCsv(BattT0.AddDays(1), 3);
            string[] lines = csv.Split(new[] { "\r\n" }, StringSplitOptions.None);
            Check(lines[0] == "Name,Role,Power,LastSeenUtc,InactiveDays,LastActive,PowerChange,PowerChangePercent,Status" && lines.Length == 6 && lines[5] == "", "CSV: header, one line per member ever seen, CRLF endings (" + lines.Length + " lines)");
            Check(lines[1].StartsWith("\"Ann, the \"\"Great\"\"\",Leader,55000000,2026-10-29T12:00:00Z,4.0,4d ago,5000000,10.0,inactive", StringComparison.Ordinal), "CSV quotes commas and quotes and writes ISO times and invariant numbers: " + lines[1]);
            Check(lines.Any(l => l.StartsWith("'=cmd,", StringComparison.Ordinal) && l.EndsWith(",active", StringComparison.Ordinal)), "CSV neutralises a name that starts with =");
            Check(lines.Any(l => l.StartsWith("NoTime,", StringComparison.Ordinal) && l.EndsWith(",unknown", StringComparison.Ordinal)) && lines.Any(l => l.StartsWith("Old,", StringComparison.Ordinal) && l.EndsWith(",left", StringComparison.Ordinal)), "CSV statuses: unknown and left");
            Check(ClanHistory.FromSnapshots(null).ToCsv(BattT0, 3) == "Name,Role,Power,LastSeenUtc,InactiveDays,LastActive,PowerChange,PowerChangePercent,Status\r\n", "An empty history exports just the header");
        }

        // ---- persistence by month
        {
            var mem = new BattMemoryHistory();
            Check(ClanHistory.HistoryName(new DateTime(2026, 11, 5, 3, 0, 0, DateTimeKind.Utc)) == "clan/2026-11", "History file name is clan/<yyyy-MM>");
            ClanHistory.Save(mem, BattClanSnap(new DateTime(2026, 10, 31, 20, 0, 0, DateTimeKind.Utc), null, "Ann|Leader|50000000|3h ago", "Bob|R3|20000000|Online"));
            ClanHistory.Save(mem, BattClanSnap(new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc), null, "Ann|Leader|51000000|1d ago", "Bob|R3|21000000|5h ago"));
            Check(mem.Count("clan/2026-10") == 1 && mem.Count("clan/2026-11") == 1, "Each month has its own file");
            ClanHistory back = ClanHistory.Load(mem, new DateTime(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc), months: 2);
            Check(back.SnapshotCount == 2 && back.Find("Ann").PowerHistory.Count == 2 && back.Find("Bob").LastSeenUtc == new DateTime(2026, 11, 2, 3, 0, 0, DateTimeKind.Utc), "Loading two months merges both files (Bob last seen " + back.Find("Bob").LastSeenUtc + ")");
            Check(ClanHistory.Load(mem, new DateTime(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc), months: 1).SnapshotCount == 1 && ClanHistory.Load(null, BattT0).SnapshotCount == 0, "Loading one month reads one file; no history is empty");
            ClanSnapshot stored = mem.Read<ClanSnapshot>("clan/2026-10", 1)[0];
            Check(stored.Members[0].LastSeenUtc == new DateTime(2026, 10, 31, 17, 0, 0, DateTimeKind.Utc) && stored.Members[0].LastSeenUtc.Value.Kind == DateTimeKind.Utc, "A saved snapshot keeps each member's single-scan estimate (UTC) through JSON");
        }
    }

    [TestGroup("TasksBattleClanTask")]
    static void TasksBattleClanTaskTests()
    {
        var t0 = new ClanTask();
        var s0 = new AutomationSettings();
        Check(!t0.IsEnabled(s0) && t0.Id == "clan", "Clan activity is off by default");
        s0.Clan.Enabled = true;
        Check(t0.IsEnabled(s0), "Clan activity turns on with the setting");
        Check(Readers.ClanMembersReady && Readers.ClanMembers(new Frame(1080, 1920), null).Confidence == 0 && Readers.ClanMembers(new Frame(1080, 1920), null).Notes.Count > 0, "The member list reader is plugged in and reads nothing from a blank frame (the clan checks are in Tests.Clan.cs)");

        // ---- not in a clan: the Join a Clan window
        {
            var sim = new BattSim(BHome).Standard();
            var env = BattNewEnv(sim, s => s.Clan.Enabled = true);
            TaskOutcome o = new ClanTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - env.Clock.Now).TotalHours - 12) < 0.1, "Not in a clan: NothingToDo with a 12 hour recheck (" + o.Summary + " due " + o.NextDueUtc + ")");
            Check(env.Names.SequenceEqual(new[] { "Nav.Clan", "ClanJoin.Close" }) && env.Sim.Current == BHome, "The Join a Clan window is opened and closed with its own X [" + env.Taken + "]");
            Check(env.Ctx.Knowledge.Clan != null && env.Ctx.Knowledge.Clan.Note == "Not in a clan" && env.History.Files.Count == 0, "Knowledge says 'Not in a clan' and no history is written");
            BattAssertSafe("Clan not in a clan", env, "clan");
        }

        // ---- an unrecognised screen after the clan icon: nothing more is tapped (the clan page itself is covered in Tests.Clan.cs)
        {
            var sim = new BattSim(BHome).Standard().Link(BHome, "Nav.Clan", BUnknown);
            var env = BattNewEnv(sim, s => s.Clan.Enabled = true);
            TaskOutcome o = new ClanTask().Run(env.Ctx);
            Check(!o.Ok && env.Names.SequenceEqual(new[] { "Nav.Clan" }), "Unknown screen after the clan icon: not done, only the clan icon was tapped [" + env.Taken + "] (" + o.Summary + ")");
            BattAssertSafe("Clan unknown page", env, "clan");
        }

        // ---- a plugged-in reader: the integration path, scan twice three days apart
        {
            var sim = new BattSim(BHome).Standard().Link(BHome, "Nav.Clan", "w5-clan-members.png").Link("w5-clan-members.png", "ClanMembers.Close", BHome);
            var env = BattNewEnv(sim, s => { s.Clan.Enabled = true; s.Clan.InactiveDays = 3; });
            ClanMembersInfo page = new ClanMembersInfo { ClanName = "Anvil", Confidence = 1, ReachedEnd = true };
            Action<string, string, double, string> row = (n, r, p, t) => page.Rows.Add(new ClanMemberRow { Name = n, Role = r, Power = p, LastActiveText = t });
            row("Alice", "Leader", 50e6, "Online"); row("Bob", "R3", 20e6, "4d ago"); row("Cara", "R1", 10e6, "15m ago");
            var task = new ClanTask { MembersReader = (f, o) => page };
            TaskOutcome o1 = task.Run(env.Ctx);
            Check(o1.Status == TaskStatus.Done && o1.Summary.Contains("Scanned 3") && o1.Summary.Contains("1 inactive") && o1.Summary.Contains("Bob") && !o1.Summary.Contains("first page"), "First scan: 3 members, Bob inactive (" + o1.Summary + ")");
            Check(env.History.Count("clan/2026-11") == 1 && o1.NextDueUtc.HasValue && Math.Abs((o1.NextDueUtc.Value - env.Clock.Now).TotalHours - 12) < 0.1, "The scan is stored in clan/2026-11 and the next one is due in ScanEveryHours");
            ClanSnapshot k1 = env.Ctx.Knowledge.Clan;
            Check(k1.Members.Count == 3 && k1.Members.Single(x => x.Name == "Bob").LastSeenUtc == new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc).AddDays(-4) && k1.ClanName == "Anvil" && k1.Note == null, "Knowledge.Clan has the merged members");

            env.Clock.Now = env.Clock.Now.AddDays(3);
            sim.Jump(BHome);
            page.Rows.Clear();
            row("Alice", "Leader", 52e6, "3d ago"); row("Bob", "R3", 20e6, "7d ago"); row("Cara", "R1", 11e6, "Online");
            TaskOutcome o2 = task.Run(env.Ctx);
            Check(o2.Summary.Contains("2 inactive") && o2.Summary.IndexOf("Bob", StringComparison.Ordinal) < o2.Summary.IndexOf("Alice", StringComparison.Ordinal), "Three days later Bob and Alice are inactive, longest first (" + o2.Summary + ")");
            ClanSnapshot k2 = env.Ctx.Knowledge.Clan;
            DateTime first = new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc);
            Check(k2.Members.Single(x => x.Name == "Alice").LastSeenUtc == first && k2.Members.Single(x => x.Name == "Bob").LastSeenUtc == first.AddDays(-4) && k2.Members.Single(x => x.Name == "Cara").LastSeenUtc > first.AddDays(2.9) && k2.Members.Single(x => x.Name == "Cara").LastSeenUtc < first.AddDays(3.1), "Merged last-seen: Alice unchanged, Bob unchanged, Cara active again");
            Check(env.History.Count("clan/2026-11") == 2, "Both scans are in the month file");

            // a first-page-only reader says so and keeps its members as 'current'
            page.Rows.Clear(); page.ReachedEnd = false;
            row("Alice", "Leader", 52e6, "Online");
            env.Clock.Now = env.Clock.Now.AddHours(13);
            sim.Jump(BHome);
            TaskOutcome o3 = task.Run(env.Ctx);
            Check(o3.Summary.Contains("first page only") && env.Ctx.Knowledge.Clan.Members.Count == 3 && env.Ctx.Knowledge.Clan.Note == ClanHistory.PartialNote, "A first-page scan is reported as partial and nobody disappears (" + o3.Summary + ")");

            // an unreadable page does not wipe what is known
            var bad = new ClanTask { MembersReader = (f, o) => new ClanMembersInfo { Confidence = 0 } };
            env.Clock.Now = env.Clock.Now.AddHours(13);
            sim.Jump(BHome);
            TaskOutcome o4 = bad.Run(env.Ctx);
            Check(o4.Status == TaskStatus.Attention && env.Ctx.Knowledge.Clan.Members.Count == 3, "An unreadable page asks for a capture and keeps the known members");
            BattAssertSafe("Clan plugged reader", env, "clan");
        }
    }

    // ================================================================================================ safety (all tasks)

    [TestGroup("TasksBattleSafety")]
    static void TasksBattleSafetyTests()
    {
        // The battle tasks never hold or build a device, never enable a guard themselves, and never offer a gem option.
        string[] files = { "BattleSupport.cs", "BattleGear.cs", "BattlePvp.cs", "DungeonTask.cs", "PvpTask.cs", "ForgeTask.cs", "ClanTask.cs", "ClanHistory.cs", "PassiveWatch.cs" };
        foreach (string f in files)
        {
            string src = File.ReadAllText(Path.Combine(project, "src", "Tasks", f));
            string code = string.Join("\n", src.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            var bad = new[] { "IDevice", "AdbDevice", "AdbClient", "TapManual", "EnableGuard", "DisableGuard", "Process.Start", "device.Tap", "device.Swipe", ".Key(" }.Where(w => code.Contains(w)).ToList();
            Check(bad.Count == 0, f + " reaches no device, never changes a guard" + (bad.Count == 0 ? "" : " (found " + string.Join(", ", bad) + ")"));
        }
        // Guard names and options: nothing about gems anywhere in what the battle tasks use.
        foreach (string guard in new[] { DungeonTask.FightGuard, PvpTask.FightGuard, ForgeTask.StartGuard, ForgeTask.DecisionGuard })
            Check(guard.IndexOf("gem", StringComparison.OrdinalIgnoreCase) < 0 && Catalog.All.Any(t => t.Guard == guard), "Guard '" + guard + "' exists in the catalog and is not a gem guard");
        Check(!typeof(AutomationSettings).Assembly.GetTypes().Where(t => t.Namespace == "AnvilAide.Core" && t.Name.EndsWith("Options", StringComparison.Ordinal) && t.Name != "NotifyOptions")
            .SelectMany(t => t.GetFields()).Any(f => f.Name.IndexOf("gem", StringComparison.OrdinalIgnoreCase) >= 0), "No automation option is about gems");

        // The targets each task may tap, checked against the catalog: none overlaps a forbidden zone of its screen, none has a gem guard.
        var taskTargets = new[]
        {
            "Dungeons.Open0", "Dungeons.Open1", "Dungeons.Open2", "Dungeons.Open3", "DungeonModal.SweepLast", "DungeonModal.Enter", "DungeonModal.ArrowRight", "DungeonModal.Close",
            "PvpLeague.Challenge", "ChooseOpponent.Avatar0", "ChooseOpponent.Avatar4", "ChooseOpponent.Challenge0", "ChooseOpponent.Challenge4", "Profile.CloseOpponent", "PvpResult.Close", "ChooseOpponent.Close",
            "ForgedItem.Sell", "ForgedItem.Equip", "Home.AutoForge", "AutoForge.Start", "AutoForge.Close", "ClanJoin.Close", "Nav.Clan"
        };
        foreach (string name in taskTargets)
        {
            Target t = Catalog.Find(name);
            bool clash = t != null && t.Screens.Any(sc => Catalog.Forbidden(sc).Any(z => z.Rect.Intersects(t.Rect) || z.Rect.Contains(t.TapX, t.TapY)));
            Check(t != null && !clash, "Target " + name + " is in the catalog and clear of every forbidden zone of its screens");
        }
        Check(Catalog.Find("ForgedItem.Sell").Guard == "forge-decision" && Catalog.Find("ForgedItem.Equip").Guard == "forge-decision" && Catalog.Find("ChooseOpponent.Challenge2").Guard == "pvp-fight"
            && Catalog.Find("DungeonModal.Enter").Guard == "dungeon-fight" && Catalog.Find("AutoForge.Start").Guard == "auto-forge", "Everything that spends a ticket, key fight, hammer or item decision is behind a guard");

        // A pink gem mark on the very button a task wants is refused, whichever task asks (a Sweep Last button with a gem pasted over it).
        {
            Frame modal = BattBlueModal();
            modal.Fill(new Rect(300, 1215, 30, 30), 255, 60, 200);   // a pink gem mark on the button
            var sim = new BattSim("41-dungeon-modal-hammer.png").Register(BModal, modal);
            sim.Jump(BModal);
            SafeInput input = NewSafeInput(sim.Device, dryRun: false);
            InputResult r = input.Tap(Catalog.DungeonModal.SweepLast, ScreenId.DungeonModal, "dungeons");
            Check(r.Refusal != Refusal.None && input.Intended.Count == 0, "A Sweep Last button with a pink gem mark pasted on it is refused (" + r.Refusal + "): no gem button is ever pressed");
        }
    }
}
