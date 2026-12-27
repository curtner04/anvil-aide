using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 2026-11-11 (research\live-w11): Auto forge gear and the forge upgrade use the game's own Auto Forge. Home's blue Auto button opens the Auto Forge popup, Start
// runs it, the blue button becomes a bare spinning icon while it runs (ScreenId.AutoRunning), and tapping that icon stops it. Every item that is not a kept
// target is sold by the game itself; kept targets wait as forged-item popups. The run is shared by ForgeTask and ForgeUpgradeTask (AutoForgeRun).
public static partial class Tests
{
    // ================================================================================================ a scripted game with an Auto Forge run

    /// <summary>
    /// The numbers of a scripted Auto Forge: hammers fall by one batch at once and then one batch every 1.5 seconds (12 a second at 18), and every hammer
    /// brings 117 crowns, like the live capture (w11-auto-forge-running-coins.png). The run starts with Start and ends with the stop tap.
    /// </summary>
    sealed class AutoGame
    {
        readonly TestClock clock;
        public double Hammers0 = 15254, Crowns0 = 3510;
        public int Batch = 18;
        public double SecondsPerBatch = 1.5;
        public double CrownsPerHammer = 117;
        public DateTime? StartedAt;
        public bool Running;
        public int Starts, Stops;

        public AutoGame(TestClock clock) { this.clock = clock; }

        /// <summary>The game keeps forging this long after the stop tap (the tap is on its way, the batch is finished).</summary>
        public double StopLagSeconds;

        public double Spent(double extraSeconds = 0)
        {
            if (!Running || !StartedAt.HasValue) return 0;
            double t = (clock.Now - StartedAt.Value).TotalSeconds + extraSeconds;
            return Batch * (1 + Math.Floor(t / SecondsPerBatch));
        }
        public double Hammers { get { return Math.Max(0, Hammers0 - Spent()); } }
        public double Crowns { get { return Crowns0 + CrownsPerHammer * Spent(); } }

        public string Start() { Hammers0 = Hammers; Crowns0 = Crowns; StartedAt = clock.Now; Running = true; Starts++; return "running"; }
        public string Stop() { Hammers0 = Math.Max(0, Hammers0 - Spent(StopLagSeconds)); Crowns0 = Crowns0 + CrownsPerHammer * Spent(StopLagSeconds); Running = false; StartedAt = null; Stops++; return "stopped"; }

        public HammerInfo HammerInfo() { return new HammerInfo { Count = Math.Floor(Hammers), CountLow = Math.Floor(Hammers), Confidence = 1 }; }
        public CrownsInfo CrownInfo() { return new CrownsInfo { Crowns = Math.Floor(Crowns), CrownsLow = Math.Floor(Crowns) - 10, Confidence = 1 }; }
        public AutoForgeInfo PopupInfo() { return new AutoForgeInfo { HammersAtOnce = Batch, StartButton = true, ContinueWhenFound = true, Confidence = 1 }; }
    }

    static Frame AF(string name) { return W11(name); }

    /// <summary>The live Home / popup / running / stopped captures as a scripted game around an <see cref="AutoGame"/>.</summary>
    static BattSim AutoSim(AutoGame game, string start = "home")
    {
        var sim = new BattSim(BHome);
        sim.Register("home", AF("w11-home-after-queue")).Register("popup", AF("w11-auto-forge-popup")).Register("running", AF("w11-auto-forge-running"))
           .Register("coins", AF("w11-auto-forge-running-coins")).Register("stopped", AF("w11-auto-forge-stopped"));
        sim.Link("home", "Home.AutoForge", "popup").Link("popup", "AutoForge.Close", "home").Link("popup", "AutoForge.Start", game.Start)
           .Link("running", "Home.AutoForgeStop", game.Stop).Link("coins", "Home.AutoForgeStop", game.Stop).Link("stopped", "Home.AutoForge", "popup");
        sim.Jump(start);
        return sim;
    }

    static readonly string[] AutoGuards = { "auto-forge", "forge", "forge-decision" };

    static BattEnv AutoEnv(BattSim sim, AutoGame game, out ForgeTask task, Action<AutomationSettings> tweak = null, TestClock clock = null)
    {
        BattEnv env = BattNewEnv(sim, s => { s.Forge.Compare = true; s.Forge.AutoForgeGear = true; s.Forge.ReserveHammers = 100; s.Forge.HammersPerRun = 100; if (tweak != null) tweak(s); }, AutoGuards, clock);
        env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
        task = new ForgeTask { HammerReader = (f, o) => game.HammerInfo(), PowerReader = (f, o) => null };
        task.AutoRun.CrownReader = (f, o) => game.CrownInfo();
        task.AutoRun.PopupReader = (f, o) => game.PopupInfo();
        env.Sim = sim;
        return env;
    }

    /// <summary>Every tap of an Auto Forge run is one of these targets (the popup's own Keep / Filter / hammers / Continue controls are never in the catalog).</summary>
    static readonly string[] AutoTargets = { "Home.AutoForge", "AutoForge.Start", "AutoForge.Close", "Home.AutoForgeStop", "ForgedItem.Equip", "ForgedItem.Sell", "Home.Anvil", "Home.WaitingItem", "Home.WaitingStack", "Home.WaitingStackLarge", "Home.WaitingStackHuge" };

    static void AutoAssertSafe(string label, BattEnv env, string owner = "forge")
    {
        var bad = new List<string>();
        foreach (IntendedInput i in env.Input.Intended)
        {
            if (i.Task != owner) bad.Add("task '" + i.Task + "' on " + i);
            if (Array.IndexOf(AutoTargets, i.Name) < 0) bad.Add(i + " is not an Auto Forge target");
            foreach (Zone z in Catalog.Forbidden(i.Screen)) if (z.Rect.Contains(i.X1, i.Y1)) bad.Add(i + " is inside the forbidden zone " + z.Name);
            if (i.Kind != "tap") bad.Add(i + " is not a tap");
        }
        // the popup's controls: Keep rows, Filter switch, substat boxes, hammers dropdown, Continue box
        foreach (IntendedInput i in env.Input.Intended)
            if (i.Screen == ScreenId.AutoForge && i.Name != "AutoForge.Start" && i.Name != "AutoForge.Close") bad.Add(i + " touches the popup");
        Check(bad.Count == 0, label + ": only Auto, Start, Close of the popup, the verified stop icon and Sell/Equip were tapped, never a setting of the popup" + (bad.Count == 0 ? "" : " (" + string.Join("; ", bad) + ")"));
    }

    // ================================================================================================ the screens, the readers, the catalog

    [TestGroup("AutoForgeRunScreens")]
    static void AutoForgeRunScreensTests()
    {
        IOcr ocr = GameOcr();
        var classifier = new ScreenClassifier(ocr);

        // ---- the live captures
        foreach (var t in new[] {
            ("w11-auto-forge-running", ScreenId.AutoRunning), ("w11-auto-forge-running-coins", ScreenId.AutoRunning), ("w11-auto-forge-stopped", ScreenId.Home),
            ("w11-home-after-queue", ScreenId.Home), ("w11-auto-forge-popup", ScreenId.AutoForge), ("w11-forged-popup-queue-1", ScreenId.ForgedItem) })
        {
            Classification c = classifier.Classify(W11(t.Item1));
            Check(c.Id == t.Item2 && c.Confidence >= ScreenClassifier.Trusted, t.Item1 + " is " + t.Item2 + " (" + c + ")");
        }
        Check(classifier.Classify(GameFrame("02-home.png")).Id == ScreenId.Home && classifier.Classify(GameFrame(BAutoForge)).Id == ScreenId.AutoForge, "The older Home and Auto Forge captures are still Home and AutoForge");

        // ---- the icon is told from the blue button and from anything else on the panel
        {
            Frame blueOnRunning = Edited(AF("w11-auto-forge-running"), f => f.Fill(Layout.HomeAutoSpinner, 0, 93, 255));
            Check(classifier.Classify(blueOnRunning).Id != ScreenId.AutoRunning, "A blue face where the spinning icon is: not a running Auto Forge (" + classifier.Classify(blueOnRunning) + ")");
            Frame bare = Edited(AF("w11-auto-forge-running"), f => f.Fill(Layout.HomeAutoSpinner, 231, 231, 231));
            Check(classifier.Classify(bare).Id != ScreenId.AutoRunning, "A bare grey panel without the icon: not a running Auto Forge (" + classifier.Classify(bare) + ")");
            Frame gem = Edited(AF("w11-auto-forge-running"), f => f.Fill(new Rect(880, 1525, 40, 40), 255, 60, 110));
            Check(classifier.Classify(gem).Id != ScreenId.AutoRunning, "A pink gem mark over the icon: not a running Auto Forge (" + classifier.Classify(gem) + ")");
        }

        // ---- the catalog: the stop icon belongs to the running screen alone, and nothing else of Home does
        {
            Target stop = Catalog.Find("Home.AutoForgeStop");
            Check(stop != null && stop.Guard == null && stop.BelongsTo(ScreenId.AutoRunning) && !stop.BelongsTo(ScreenId.Home), "Home.AutoForgeStop belongs to AutoRunning only and needs no guard (stopping spends nothing)");
            foreach (var t in new[] { "Home.Anvil", "Home.AutoForge", "Home.ForgeLevel", "Home.OwnStats", "Nav.Dungeons", "Nav.Pvp", "Nav.Panel", "Nav.Clan" })
                Check(!Catalog.Find(t).BelongsTo(ScreenId.AutoRunning), t + " cannot be tapped while the game's Auto Forge is running");
            Check(Catalog.CloseTargetOf(ScreenId.AutoRunning) == null, "The running screen has no close button");
            Check(Catalog.Forbidden(ScreenId.AutoRunning).Any(z => z.Name == "Chat") && Catalog.Forbidden(ScreenId.AutoRunning).Any(z => z.Name == "AutoToggle+Skills") && Catalog.Forbidden(ScreenId.AutoRunning).Any(z => z.Name == "ShopNav"),
                "The running screen keeps Home's forbidden zones (chat, the AUTO toggle and skills, the shop)");
            Check(Catalog.Find("AutoForge.Start").Guard == "auto-forge", "Start needs the 'auto-forge' guard");
            Check(!Catalog.All.Any(t => t.BelongsTo(ScreenId.AutoForge) && t.Name != "AutoForge.Start" && t.Name != "AutoForge.Close"), "The Auto Forge popup has two targets, Start and Close: its Keep, Filter, hammers and Continue controls cannot be tapped");
        }

        // ---- SafeInput: the stop tap works on the running screen only; the anvil and the nav bar are refused there
        {
            var sim = new BattSim(BHome);
            sim.Register("running", AF("w11-auto-forge-running")).Register("stopped", AF("w11-auto-forge-stopped")).Register("coins", AF("w11-auto-forge-running-coins"));
            foreach (string name in new[] { "running", "coins" })
            {
                sim.Jump(name);
                BattEnv env = BattNewEnv(sim, null, AutoGuards);
                InputResult r = env.Input.Tap(Catalog.Home.AutoForgeStop, ScreenId.AutoRunning, "forge");
                Check(r.Ok && r.Sent && r.Screen == ScreenId.AutoRunning, "The stop icon is tapped on " + name + " (" + r.Reason + ")");
                foreach (Target t in new[] { Catalog.Home.Anvil, Catalog.Home.AutoForge, Catalog.Nav.Dungeons, Catalog.Home.ForgeLevel })
                {
                    InputResult x = env.Input.Tap(t, ScreenId.Home, "forge");
                    InputResult y = env.Input.Tap(t, ScreenId.AutoRunning, "forge");
                    Check(!x.Ok && !y.Ok, t.Name + " is refused while the game's Auto Forge is running (" + x.Refusal + ", " + y.Refusal + ")");
                }
            }
            sim.Jump("stopped");
            BattEnv env2 = BattNewEnv(sim, null, AutoGuards);
            Check(!env2.Input.Tap(Catalog.Home.AutoForgeStop, ScreenId.AutoRunning, "forge").Ok && !env2.Input.Tap(Catalog.Home.AutoForgeStop, ScreenId.Home, "forge").Ok, "On Home with the blue Auto button the stop target is refused");
            Check(env2.Input.Tap(Catalog.Home.AutoForge, ScreenId.Home, "forge").Ok, "...and the blue Auto button is tapped");
        }

        // ---- the navigator does not walk away from a running Auto Forge, and does not tap
        {
            var sim = new BattSim(BHome);
            sim.Register("running", AF("w11-auto-forge-running")).Jump("running");
            BattEnv env = BattNewEnv(sim, null, AutoGuards);
            NavResult nav = env.Ctx.Nav.GoTo(ScreenId.Home, new NavOptions { Task = "eggs" });
            Check(!nav.Arrived && nav.Screen == ScreenId.AutoRunning && env.Input.Intended.Count == 0 && nav.Why.Contains("Auto Forge"), "GoTo Home from a running Auto Forge stops without a tap and says why (" + nav.Why + ")");
        }

        // ---- the readers on the live captures
        if (ocr == null) { Check(true, "No OCR engine: the crown reader checks are skipped"); return; }
        foreach (var t in new[] { ("w11-auto-forge-running", 3520.0, 3510.0), ("w11-auto-forge-running-coins", 13000.0, 12000.0), ("w11-auto-forge-stopped", 14200.0, 14100.0), ("w11-home-after-queue", 3510.0, 3500.0) })
        {
            CrownsInfo c = Readers.HomeCrowns(AF(t.Item1), ocr);
            Check(c.Crowns == t.Item2 && c.CrownsLow == t.Item3 && c.Confidence == 1 && c.UnitRead, "The crown balance on " + t.Item1 + " reads " + t.Item2 + " with its low end " + t.Item3 + " (read " + c.Crowns + "/" + c.CrownsLow + "; " + string.Join("; ", c.Notes) + ")");
        }
        Check(Readers.HomeCrowns(new Frame(1080, 1920), ocr).Confidence == 0 && Readers.HomeCrowns(AF("w11-auto-forge-running"), null).Confidence == 0, "A blank frame and a missing text engine read no crowns");
        {
            // the Auto Forge popup of the live capture: 18 hammers at once, Start, Continue checked
            AutoForgeInfo a = Readers.AutoForge(AF("w11-auto-forge-popup"), ocr);
            Check(a.HammersAtOnce == 18 && a.StartButton && a.ContinueWhenFound, "The live Auto Forge popup: 18 hammers at once, Start, Continue checked (" + a.HammersAtOnce + ", " + a.StartButton + ", " + a.ContinueWhenFound + ")");
            HammerInfo h = Readers.Hammers(AF("w11-auto-forge-running"), ocr);
            // the glow and the hammer icon can smudge a digit in front of the count (415236): a reading is never LOWER than the truth, so the run (which only
            // believes counts that are not above the last one) is not fooled
            Check(!h.Count.HasValue || h.Count.Value >= 15236, "The hammer count under the glowing anvil is never read below the true 15236 (" + h.Count + ")");
        }
    }

    // ================================================================================================ Auto forge gear through the Auto button

    /// <summary>The kept-target queue of the live capture after a stop: popup 1 (Equip, then Sell the replaced item), popup 2 (Sell).</summary>
    static void AutoQueue(BattSim sim, AutoGame game, string endsAt = "stopped")
    {
        sim.Register("q1", AF("w11-forged-popup-queue-1")).Register("s1", AF("w11-after-equip-swap")).Register("q2", AF("w11-forged-popup-queue-2"));
        sim.Link("q1", "ForgedItem.Equip", "s1").Link("q1", "ForgedItem.Sell", "q2").Link("s1", "ForgedItem.Sell", "q2").Link("q2", "ForgedItem.Sell", endsAt);
    }

    [TestGroup("AutoForgeRun")]
    static void AutoForgeRunTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the Auto Forge run tests are skipped"); return; }

        foreach (string owner in new[] { "forge", "forgeUpgrade" })
        {
            var clock = new TestClock();
            var game = new AutoGame(clock);
            ForgeTask task;
            BattEnv env = AutoEnv(AutoSim(game), game, out task, null, clock);
            var result = task.AutoRun.Execute(env.Ctx, new AutoForgeSpec { Owner = owner }, task,
                new ForgeTask.RunState { EquippedAny = true, Owner = owner });
            Check(result.WaitForCard && result.NotStarted && game.Starts == 0 && !env.Names.Any(),
                owner + " waits for stats after a pre-run stack Equip without starting a batch");
        }

        // ---- the run starts, is watched and is stopped by the verified icon; the popup's own settings are never tapped
        {
            var clock = new TestClock();
            var game = new AutoGame(clock);
            BattSim sim = AutoSim(game);
            sim.Sequence("running", "coins", "running", "coins", "running");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            TaskOutcome o = task.Run(env.Ctx);
            double used = 15254 - game.Hammers;
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop" }), "Auto, Start, then the verified stop icon, nothing else [" + env.Taken + "] (" + o.Summary + ")");
            Check(game.Starts == 1 && game.Stops == 1 && !game.Running && sim.Current == "stopped", "The run was started once and stopped once; the game is back on Home (" + game.Starts + "/" + game.Stops + ", " + sim.Current + ")");
            Check(used >= 18 && used <= 100, "The run used " + used + " hammers, within HammersPerRun 100 and above the reserve (" + game.Hammers + " left)");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("Auto Forge") && o.Summary.Contains("hammers") && o.Summary.Contains("crowns 3.5k to") && o.NextDueUtc.HasValue, "Done, with hammers and crowns in the summary (" + o.Status + ": " + o.Summary + ")");
            var rec = env.History.Read<AutoForgeRecord>("autoforge", 5);
            Check(rec.Count == 1 && rec[0].HammersBefore == 15254 && rec[0].HammersAfter == game.Hammers && rec[0].CrownsBefore == 3500 && rec[0].CrownsAfter > 3500 && rec[0].Runs == 1 && rec[0].SoldByGame > 0 && rec[0].StopReason != null,
                "The history has one record with the hammers and crowns before and after and what the game sold (" + (rec.Count == 0 ? "none" : rec[0].HammersBefore + "->" + rec[0].HammersAfter + ", crowns " + rec[0].CrownsBefore + "->" + rec[0].CrownsAfter + ", sold " + rec[0].SoldByGame + ", " + rec[0].StopReason) + ")");
            Check(env.Ctx.Knowledge.Gear == null, "No forged item was compared (the game sold them itself)");
            AutoAssertSafe("Auto forge gear", env);
        }

        // ---- the reserve: a run never starts without room, and is stopped before the count gets there
        {
            var clock = new TestClock();
            var game = new AutoGame(clock);
            ForgeTask task;
            BattEnv env = AutoEnv(AutoSim(game), game, out task, s => { s.Forge.ReserveHammers = 15240; s.Forge.HammersPerRun = 2000; }, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Close" }) && game.Starts == 0 && env.Sim.Current == "home", "Reserve 15,240 with 15,254 hammers (less than two batches above it): the popup is read and closed with its X, Start is never tapped [" + env.Taken + "]");
            Check(o.Status == TaskStatus.NothingToDo && o.Summary.Contains("reserve") && o.NextDueUtc.HasValue && o.NextDueUtc.Value > env.Clock.Now.AddMinutes(100), "...nothing to do, and it looks again later (" + o.Status + ": " + o.Summary + ")");
            AutoAssertSafe("reserve, not started", env);

            clock = new TestClock(); game = new AutoGame(clock);
            env = AutoEnv(AutoSim(game), game, out task, s => { s.Forge.ReserveHammers = 15200; s.Forge.HammersPerRun = 2000; }, clock);
            o = task.Run(env.Ctx);
            Check(game.Starts == 1 && game.Stops == 1 && game.Hammers >= 15200, "Reserve 15,200: the run starts, is stopped before the count gets there (" + game.Hammers + " left)");
            Check(o.Summary.Contains("reserve") && o.Status == TaskStatus.Done, "...and says it reached the reserve (" + o.Summary + ")");
            AutoAssertSafe("reserve, stopped early", env);

            // the larger the room, the longer it runs, but never into the reserve
            clock = new TestClock(); game = new AutoGame(clock);
            env = AutoEnv(AutoSim(game), game, out task, s => { s.Forge.ReserveHammers = 14900; s.Forge.HammersPerRun = 2000; }, clock);
            task.Run(env.Ctx);
            Check(game.Hammers >= 14900 && game.Hammers < 15100 && game.Stops == 1, "Reserve 14,900 with 15,254 hammers: it runs for a while and stops above the reserve (" + game.Hammers + " left)");
        }

        // ---- HammersPerRun caps one run
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            ForgeTask task;
            BattEnv env = AutoEnv(AutoSim(game), game, out task, s => s.Forge.HammersPerRun = 200, clock);
            TaskOutcome o = task.Run(env.Ctx);
            double used = 15254 - game.Hammers;
            Check(used >= 50 && used <= 200 && game.Stops == 1, "HammersPerRun 200: the run used " + used + " hammers, not more than the limit, and a margin of a batch plus 6 s of spending short of it");
            Check(o.Summary.Contains("limit"), "...and the summary names the limit (" + o.Summary + ")");

            clock = new TestClock(); game = new AutoGame(clock);
            env = AutoEnv(AutoSim(game), game, out task, s => s.Forge.HammersPerRun = 10, clock);
            o = task.Run(env.Ctx);
            Check(game.Starts == 0 && env.Names.Take(3).SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Close", "Home.Anvil" }),
                "HammersPerRun 10 is below the game's 18 hammers at once: the popup is closed unchanged and the anvil is used (one hammer a tap) [" + env.Taken + "]");
        }

        // ---- kept targets after the stop are decided: green equips and the replaced item is sold, the next one is decided on its own
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoSim(game);
            AutoQueue(sim, game);
            sim.Link("running", "Home.AutoForgeStop", () => { game.Stop(); return "q1"; }).Link("coins", "Home.AutoForgeStop", () => { game.Stop(); return "q1"; });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop", "ForgedItem.Equip", "ForgedItem.Sell", "ForgedItem.Sell" }) && sim.Current == "stopped",
                "After the stop: Equip the green Void Necklace, Sell the replaced Gamma Collar, then popup 2 is decided on its own (Sell) [" + env.Taken + "]");
            var rows = env.History.Read<GearRecord>("gear", 20);
            Check(rows.Count == 3 && rows.Count(r => r.Decision == "equipped") == 1 && rows.Count(r => r.Reason != null && r.Reason.StartsWith("sold: sold the replaced Gamma Collar")) == 1, "The gear history has the Equip, the replaced item's sale and popup 2 (" + string.Join(" | ", rows.Select(r => r.Decision)) + ")");
            var rec = env.History.Read<AutoForgeRecord>("autoforge", 5);
            Check(rec.Count == 1 && rec[0].KeptDecided == 2 && rec[0].KeptEquipped == 1 && rec[0].KeptSold == 2, "The Auto Forge record counts the kept items: 2 decided, 1 equipped, 2 sold (" + (rec.Count == 0 ? "none" : rec[0].KeptDecided + "/" + rec[0].KeptEquipped + "/" + rec[0].KeptSold) + ")");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("equipped Void Necklace") && o.LeftForUser == null && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - env.Clock.Now).TotalMinutes - 5) < 0.5, "Done, the Equip is in the summary, the next run waits for My stats (" + o.Summary + ")");
            AutoAssertSafe("queued targets", env);
        }

        // ---- a kept item that is not clearly better is left for you: the run is already stopped, the popup stays
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoSim(game);
            AutoQueue(sim, game);
            sim.Link("running", "Home.AutoForgeStop", () => { game.Stop(); return "q2"; }).Link("coins", "Home.AutoForgeStop", () => { game.Stop(); return "q2"; });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            task.PowerReader = (f, o2) => 500e6;   // the name plate shows another power than the own card: the gear changed since My stats read it
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop" }) && sim.Current == "q2" && o.LeftForUser != null && o.StopRound,
                "A queued popup that cannot be decided stays on screen for you, the run is already stopped [" + env.Taken + "] (" + o.Summary + ")");
        }

        // ---- a popup in the middle of the run is decided, then the run goes on (it was not stopped by the game)
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoSim(game);
            AutoQueue(sim, game, "running");
            sim.Register("midrun", AF("w11-auto-forge-running")).Sequence("midrun", "running", "q1");
            sim.Link("popup", "AutoForge.Start", () => { game.Start(); return "midrun"; });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, s => s.Forge.HammersPerRun = 400, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start", "ForgedItem.Equip", "ForgedItem.Sell", "ForgedItem.Sell", "Home.AutoForgeStop" }) && game.Stops == 1 && sim.Current == "stopped",
                "A popup during the run: Equip, Sell the replaced item, Sell the next, the run goes on and is stopped at its limit [" + env.Taken + "] (" + o.Summary + ")");
            AutoAssertSafe("popup mid-run", env);

            // the game ended the run by itself after the popups (Continue unchecked): started again while the limit is not reached
            clock = new TestClock(); game = new AutoGame(clock);
            sim = AutoSim(game);
            AutoQueue(sim, game, "stopped");
            sim.Link("q2", "ForgedItem.Sell", () => { game.Stop(); game.Hammers0 -= 40; return "stopped"; });
            sim.Register("midrun", AF("w11-auto-forge-running")).Sequence("midrun", "running", "q1");
            sim.Link("popup", "AutoForge.Start", () => { game.Start(); return game.Starts == 1 ? "midrun" : "running"; });
            env = AutoEnv(sim, game, out task, s => s.Forge.HammersPerRun = 300, clock);
            o = task.Run(env.Ctx);
            Check(game.Starts == 2 && env.Names.Count(n => n == "AutoForge.Start") == 2 && env.Names.Last() == "Home.AutoForgeStop" && game.Hammers >= 15254 - 300 - 18,
                "The game ended its run after a kept item: it is started again, and the run's limit counts both runs [" + env.Taken + "] (" + (15254 - game.Hammers) + " used; " + o.Summary + ")");
        }

        // ---- a screen the run does not know: no tap, an attention note with a picture
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoSim(game);
            sim.Register("midunk", AF("w11-auto-forge-running")).Sequence("midunk", Enumerable.Repeat(BUnknown, 30).ToArray());
            sim.Link("popup", "AutoForge.Start", () => { game.Start(); return "midunk"; });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start" }) && o.Status == TaskStatus.Attention && o.Summary.Contains("may still be running"),
                "A screen that stays unknown during the run: nothing is tapped (the stop is tried for a minute, never on an unknown frame), you are told the run may still be going [" + env.Taken + "] (" + o.Status + ": " + o.Summary + ")");

            // a known but unexpected screen (the Dungeons page) is not tapped either
            clock = new TestClock(); game = new AutoGame(clock);
            sim = AutoSim(game);
            sim.Register("midd", AF("w11-auto-forge-running")).Sequence("midd", BDungeons);
            sim.Link("popup", "AutoForge.Start", () => { game.Start(); return "midd"; });
            env = AutoEnv(sim, game, out task, s => s.Forge.HammersPerRun = 1000, clock);
            o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start" }) && o.Status == TaskStatus.Attention && o.StopRound && o.Summary.Contains("may still be running") && o.Summary.Contains("Dungeons"), "An unexpected known screen ends the work without a tap, with an Attention that ends the round (" + o.Status + ": " + o.Summary + ")");
        }

        // ---- the stop that does not work is reported loudly, and is tried a few times only
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoSim(game);
            sim.Link("running", "Home.AutoForgeStop", "running").Link("coins", "Home.AutoForgeStop", "running");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            TaskOutcome o = task.Run(env.Ctx);
            int stops = env.Names.Count(n => n == "Home.AutoForgeStop");
            Check(stops >= 10 && stops <= 20 && o.Status == TaskStatus.Attention && o.Attention != null && o.Summary.Contains("may still be running") && o.Summary.Contains("could not stop it") && o.StopRound,
                "A stop tap that does nothing is kept up for about a minute (every 3.5 s), then you are told the run may still be going (" + stops + " taps; " + o.Status + ": " + o.Summary + ")");
        }

        // ---- Stop pressed (or the task switched off) during the run: the run is stopped, never left spending hammers
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoSim(game);
            bool stopRequested = false;
            sim.Link("popup", "AutoForge.Start", () => { stopRequested = true; return game.Start(); });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            env.Ctx.ShouldContinue = () => !stopRequested;
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop" }) && game.Stops == 1 && o.Status == TaskStatus.Blocked && o.Summary.Contains("Stop was pressed"),
                "Stop pressed right after Start: the verified stop icon is tapped and the task ends Blocked [" + env.Taken + "] (" + o.Status + ": " + o.Summary + ")");
        }

        // ---- hammer counts that cannot be believed
        {
            // a count that jumps up (a smudged digit in front) or falls absurdly is not believed; the run still stops above the reserve
            var clock = new TestClock(); var game = new AutoGame(clock);
            int calls = 0;
            ForgeTask task;
            BattEnv env = AutoEnv(AutoSim(game), game, out task, s => { s.Forge.ReserveHammers = 15100; s.Forge.HammersPerRun = 2000; }, clock);
            task.HammerReader = (f, o) =>
            {
                HammerInfo h = game.HammerInfo();
                if (!game.Running) return h;
                calls++;
                if (calls % 3 == 0) { h.Count = h.CountLow = h.Count + 400000; }       // 415 236: the icon's smudge in front
                else if (calls % 3 == 1) { h.Count = h.CountLow = Math.Floor((h.Count.Value % 1000)); }   // 236: the thousands dropped
                return h;
            };
            task.Run(env.Ctx);
            Check(game.Hammers >= 15100 && game.Stops == 1, "Smudged and dropped digits in the hammer count do not fool the reserve (" + game.Hammers + " left, " + calls + " readings)");

            // a count that cannot be read for a very long time: the projection keeps the reserve safe meanwhile, but past the hard limit the run is stopped
            clock = new TestClock(); game = new AutoGame(clock);
            env = AutoEnv(AutoSim(game), game, out task, s => { s.Forge.ReserveHammers = 100; s.Forge.HammersPerRun = 2000; }, clock);
            task.HammerReader = (f, o) => game.Running ? new HammerInfo() : game.HammerInfo();
            TaskOutcome blind = task.Run(env.Ctx);
            Check(game.Stops == 1 && blind.Summary.Contains("could not be read for 45 seconds") && 15254 - game.Hammers < 700, "A hammer count that stays unreadable ends the run after 45 seconds, far past the old 12 (" + (15254 - game.Hammers) + " used; " + blind.Summary + ")");
        }

        // ---- the guards, the screens it starts from, a dry run
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoSim(game, "running");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo && o.Summary.Contains("already running") && o.NextDueUtc.HasValue, "A running Auto Forge that is not ours is not touched: no tap, look again later (" + o.Summary + ")");

            clock = new TestClock(); game = new AutoGame(clock);
            sim = AutoSim(game);
            env = AutoEnv(sim, game, out task, null, clock);
            env.Input.DisableGuard("auto-forge");
            env.Input.DisableGuard("forge");
            o = task.Run(env.Ctx);
            Check(env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo && o.Summary.Contains("guards"), "With the 'auto-forge' and 'forge' guards off nothing is forged (" + o.Summary + ")");

            clock = new TestClock(); game = new AutoGame(clock);
            sim = AutoSim(game);
            env = AutoEnv(sim, game, out task, null, clock);
            env.Input.DisableGuard("forge-decision");
            o = task.Run(env.Ctx);
            Check(env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo && o.Summary.Contains("guards"), "Without the decision guard nothing is forged either (" + o.Summary + ")");

            clock = new TestClock(); game = new AutoGame(clock);
            sim = AutoSim(game);
            env = AutoEnv(sim, game, out task, null, clock);
            env.Input.DisableGuard("auto-forge");
            sim.Register("anvil", AF("w11-auto-forge-stopped")).Link("home", "Home.Anvil", "home");
            o = task.Run(env.Ctx);
            Check(env.Names.Length > 0 && env.Names[0] == "Home.Anvil" && game.Starts == 0, "With only the 'forge' (anvil) guard on, the anvil is the way to forge (the Auto button is not used) [" + env.Taken + "]");

            clock = new TestClock(); game = new AutoGame(clock);
            sim = AutoSim(game);
            env = AutoEnv(sim, game, out task, null, clock);
            env.Input.DryRun = true;
            o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge" }) && game.Starts == 0 && o.Summary.Contains("Dry run") && sim.Current == "home", "A dry run records the Auto tap and sends nothing (" + o.Summary + ")");
        }

        // ---- the engine derives the guards: Start needs 'auto-forge', the anvil stays the fallback
        {
            var a = new AutomationSettings();
            Check(!AnvilAide.Engine.EngineHost.DeriveGuards(a).Contains("auto-forge"), "Nothing on: no Auto Forge guard");
            a.Forge.AutoForgeGear = true;
            Equal("auto-forge,forge,forge-decision", string.Join(",", AnvilAide.Engine.EngineHost.DeriveGuards(a).OrderBy(x => x, StringComparer.Ordinal)), "Auto forge gear opens Start, the anvil (fallback) and Sell/Equip");
            a.Forge.AutoForgeGear = false; a.ForgeUpgrade.Enabled = true;
            Equal("auto-forge,forge-decision,forge-upgrade", string.Join(",", AnvilAide.Engine.EngineHost.DeriveGuards(a).OrderBy(x => x, StringComparer.Ordinal)), "The forge upgrade with 'forge gear for crowns' opens Start and Sell/Equip, never the anvil");
            a.ForgeUpgrade.ForgeForCrowns = false;
            Equal("forge-upgrade", string.Join(",", AnvilAide.Engine.EngineHost.DeriveGuards(a).OrderBy(x => x, StringComparer.Ordinal)), "...and without that option only its own guard");
            Check(new AutomationSettings().ForgeUpgrade.ForgeForCrowns && Json.Deserialize<AutomationSettings>("{\"ForgeUpgrade\":{\"Enabled\":true,\"KeepCrowns\":5}}").ForgeUpgrade.ForgeForCrowns, "Forge for crowns is on by default, also for settings saved before it existed");
        }
    }

    // ================================================================================================ the forge upgrade forges for crowns

    /// <summary>
    /// The forge upgrade's game: Home, the forge panel states, the Auto Forge popup and run, and the kept-target queue. The Forge Level button opens
    /// <paramref name="panel"/> evaluated when it is tapped, so the panel can show the crowns the run earned.
    /// </summary>
    static ForgeWorld UpgradeAutoWorld(out AutoGame game, Func<AutoGame, string> panel, Action<CoreSim, AutoGame> script = null, Action<AutomationSettings> tweak = null, double crowns = 396000, bool queue = false)
    {
        AutoGame g = null;
        ForgeWorld w = ForgeRun("home", "tier2", s =>
        {
            g = new AutoGame(s.Clock) { Hammers0 = 15254, Crowns0 = crowns };
            s.Frame("popup", AF("w11-auto-forge-popup")).Frame("running", AF("w11-auto-forge-running"))
             .Frame("tier2rich", () => ForgeCached("tier2rich", () => FgBalance(FgTier(2), "440k")))
             .Frame("greyPoor", () => ForgeCached("greyPoor", () => FgBalance(FgGrey(FgTier(2)), "2k")));
            s.Link("home", Catalog.Home.AutoForge, "popup").Link("popup", Catalog.AutoForge.Close, "home").Link("popup", Catalog.AutoForge.Start, () => g.Start());
            s.Link("running", Catalog.Home.AutoForgeStop, () => { g.Stop(); return queue ? "q1" : "home"; });
            s.Link("home", Catalog.Home.ForgeLevel, () => panel(g));
            foreach (string st in new[] { "tier2rich", "greyPoor" }) s.Link(st, FgClose, "home");
            s.Link("tier2rich", FgButton(FgTier(2)), "start");
            ForgeActions(s, L("start", "progress"));
            s.Frame("q1", AF("w11-forged-popup-queue-1")).Frame("s1", AF("w11-after-equip-swap")).Frame("q2", AF("w11-forged-popup-queue-2"));
            s.Link("q1", Catalog.ForgedItem.Equip, "s1").Link("s1", Catalog.ForgedItem.Sell, "q2").Link("q2", Catalog.ForgedItem.Sell, "home");
            if (script != null) script(s, g);
        }, tweak: tweak);
        game = g;
        w.Env.Input.EnableGuard("auto-forge"); w.Env.Input.EnableGuard("forge-decision");
        w.Env.Ctx.Knowledge.OwnCard = BattOwnerCard(w.Sim.Clock.Now);
        return w;
    }

    static ForgeUpgradeTask UpgradeAutoTask(AutoGame game)
    {
        var task = new ForgeUpgradeTask();
        task.Popups.HammerReader = (f, o) => game.HammerInfo();
        task.Popups.PowerReader = (f, o) => null;
        task.Popups.AutoRun.CrownReader = (f, o) => game.CrownInfo();
        task.Popups.AutoRun.PopupReader = (f, o) => game.PopupInfo();
        return task;
    }

    [TestGroup("AutoForgeRunUpgrade")]
    static void AutoForgeRunUpgradeTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the forge-for-crowns tests are skipped"); return; }
        string[] full = { "Home.ForgeLevel", "Close", "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop", "Home.ForgeLevel", "ForgeUpgrade.TierUp", "ForgeUpgrade.StartUpgrade", "Close" };

        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => { s.ForgeUpgrade.KeepCrowns = 400000; s.OwnCard.Enabled = true; });
            w.Env.Ctx.Knowledge.OwnCard.Source = "hypothetical";
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(o.WaitForCard && o.LeftForUser == null && game.Starts == 0 && Join(ForgeTaps(w)) == "Home.ForgeLevel > Close",
                "Upgrade waits on Home for real stats before spending hammers (" + o.Summary + ")");
        }

        // ---- the last Tier Up block costs 30k, 395k crowns are not enough with 400k kept: forge until 431k, buy it, start the upgrade, stop forging
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => g.Crowns > 425000 ? "tier2rich" : "tier2", tweak: s => s.ForgeUpgrade.KeepCrowns = 400000);
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(ForgeTaps(w).SequenceEqual(full), "Tier Up cannot be paid: the panel closes, Auto, Start, the verified stop, the panel opens again, Tier Up, Start Upgrade, close [" + Join(ForgeTaps(w)) + "] (" + o.Summary + ")");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("orged gear for crowns") && o.Summary.Contains("bought tier 3/3") && o.Summary.Contains("started the upgrade") && w.Sim.State == "home", "Done: forged for crowns, bought the block, started the upgrade, the game is on Home (" + o.Summary + ")");
            Check(game.Starts == 1 && game.Stops == 1 && !game.Running && game.Hammers >= 100 && game.Crowns >= 431000, "One run, stopped once the crowns reached 431k (" + Math.Round(game.Crowns) + " crowns, " + game.Hammers + " hammers left)");
            Check(w.Env.Input.Intended.All(i => i.Task == "forgeUpgrade"), "Every tap carries the forge upgrade's name");
            Check(w.Env.Input.Intended.Count(i => i.Name == "Home.AutoForge") == 1 && ForgeTaps(w).Last() == "Close" && w.Env.Ctx.Knowledge.ForgeUpgrade != null && w.Env.Ctx.Knowledge.ForgeUpgrade.State == "inProgress", "No forging after the upgrade started (one Auto tap), knowledge says in progress");
            Check(w.Env.History.Records.Any(r => r.Key == "autoforge" && ((AutoForgeRecord)r.Value).Purpose.StartsWith("Forge upgrade") && ((AutoForgeRecord)r.Value).CrownsAfter >= 431000), "The history has the run with its purpose and crowns");
            ForgeNeverSkips("forge for crowns", w);
        }

        // ---- the setting off: the old behaviour, no forging
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => { s.ForgeUpgrade.KeepCrowns = 400000; s.ForgeUpgrade.ForgeForCrowns = false; });
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close" && game.Starts == 0 && o.Summary.Contains("not bought") && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - w.Sim.Clock.Now - ForgeUpgradeTask.BlockedRecheck).TotalMinutes) < 2,
                "With 'forge gear for crowns' off the block is simply not bought and it looks again in 2 hours [" + Join(ForgeTaps(w)) + "] (" + o.Summary + ")");
        }

        // ---- its safety guards off (nothing derives them without the setting): the block is simply not bought
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => s.ForgeUpgrade.KeepCrowns = 400000);
            w.Env.Input.DisableGuard("auto-forge");
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close" && game.Starts == 0 && o.Summary.Contains("not bought"), "Without the 'auto-forge' guard it does not forge and waits as before (" + o.Summary + ")");
        }

        // ---- the hammers are at the reserve before the crowns are enough: it says so, buys nothing, looks again later
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => { s.ForgeUpgrade.KeepCrowns = 400000; s.ForgeUpgrade.ReserveHammers = 15000; });
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(ForgeTaps(w).SequenceEqual(new[] { "Home.ForgeLevel", "Close", "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop" }) && game.Hammers >= 15000 && game.Stops == 1,
                "Reserve 15,000: the run is stopped above it, nothing is bought [" + Join(ForgeTaps(w)) + "] (" + game.Hammers + " left)");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("reserve") && o.Summary.Contains("Tier Up needs 431k") && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - w.Sim.Clock.Now - ForgeUpgradeTask.BlockedRecheck).TotalMinutes) < 2, "...it says the hammers are at the reserve and looks again in 2 hours (" + o.Summary + ")");

            w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => { s.ForgeUpgrade.KeepCrowns = 400000; s.ForgeUpgrade.ReserveHammers = 15240; });
            o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(ForgeTaps(w).SequenceEqual(new[] { "Home.ForgeLevel", "Close", "Home.AutoForge", "Close" }) && game.Starts == 0 && o.Summary.Contains("not possible") && o.Summary.Contains("reserve"),
                "Hammers within two batches of the reserve: the popup is closed unchanged, Start is never tapped [" + Join(ForgeTaps(w)) + "] (" + o.Summary + ")");
        }

        // ---- a crown balance that cannot be read: no run (the goal could not be watched)
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => s.ForgeUpgrade.KeepCrowns = 400000);
            ForgeUpgradeTask task = UpgradeAutoTask(game);
            task.Popups.AutoRun.CrownReader = (f, o) => new CrownsInfo();
            TaskOutcome o = task.Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close" && game.Starts == 0 && o.Summary.Contains("crown balance"), "Without a readable crown balance the Auto button is not even tapped (" + o.Summary + ")");
        }

        // ---- a grey Tier Up (not enough crowns) with a readable price is handled the same way
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => g.Crowns >= 31000 ? "tier2rich" : "greyPoor", crowns: 2000, tweak: s => s.ForgeUpgrade.KeepCrowns = 0);
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(ForgeTaps(w).SequenceEqual(full),
                "A grey Tier Up with 2k of 30k: forge, then the block and the upgrade [" + Join(ForgeTaps(w)) + "] (" + o.Summary + ")");
            Check(o.Summary.Contains("started the upgrade") && game.Starts == 1, "...and the upgrade started with one run (" + o.Summary + ")");
        }

        // ---- the kept targets of the run are decided under the forge upgrade's name (green equips, the replaced item is sold)
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => g.Crowns > 425000 ? "tier2rich" : "tier2", tweak: s => s.ForgeUpgrade.KeepCrowns = 400000, queue: true);
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            string[] expect = { "Home.ForgeLevel", "Close", "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop", "ForgedItem.Equip", "ForgedItem.Sell", "ForgedItem.Sell", "Home.ForgeLevel", "ForgeUpgrade.TierUp", "ForgeUpgrade.StartUpgrade", "Close" };
            Check(ForgeTaps(w).SequenceEqual(expect) && w.Env.Input.Intended.All(i => i.Task == "forgeUpgrade"), "Kept items after the run: Equip, Sell the replaced one, Sell the next; then the panel and the upgrade [" + Join(ForgeTaps(w)) + "] (" + o.Summary + ")");
        }

        // ---- a kept item that cannot be decided stays for you; the upgrade goes on after you decide
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => g.Crowns > 425000 ? "tier2rich" : "tier2", tweak: s => s.ForgeUpgrade.KeepCrowns = 400000, queue: true);
            ForgeUpgradeTask task = UpgradeAutoTask(game);
            task.Popups.PowerReader = (f, o) => 500e6;
            TaskOutcome o = task.Run(w.Env.Ctx);
            Check(ForgeTaps(w).SequenceEqual(new[] { "Home.ForgeLevel", "Close", "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop" }) && o.LeftForUser != null && o.StopRound && w.Sim.State == "q1",
                "An undecidable kept item stays on screen for you and nothing else is tapped (" + o.Summary + ")");
        }

        // ---- an unknown screen during the run ends the work with no tap; a running Auto Forge of yours is not touched
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => s.ForgeUpgrade.KeepCrowns = 400000, script: (s, g) =>
            {
                s.Frame("unk", () => GameFrame(BUnknown));
                s.Link("popup", Catalog.AutoForge.Start, () => { g.Start(); return "unk"; });
            });
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(ForgeTaps(w).SequenceEqual(new[] { "Home.ForgeLevel", "Close", "Home.AutoForge", "AutoForge.Start" }) && o.Status == TaskStatus.Attention, "An unknown screen during the run: no further tap, the owner is told (" + o.Status + ": " + o.Summary + ")");

            w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => s.ForgeUpgrade.KeepCrowns = 400000);
            w.Sim.State = "running";
            o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(w.Env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo && o.Summary.Contains("Auto Forge") && o.NextDueUtc.HasValue, "A running Auto Forge: the forge upgrade waits, no tap (" + o.Summary + ")");
        }

        // ---- review: one slipped high crown reading must not end the run (the best reading only rises, so the goal is judged on the current reading)
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => g.Crowns > 425000 ? "tier2rich" : "tier2", tweak: s => s.ForgeUpgrade.KeepCrowns = 400000);
            ForgeUpgradeTask task = UpgradeAutoTask(game);
            Func<Frame, IOcr, CrownsInfo> inner = task.Popups.AutoRun.CrownReader;
            int calls = 0;
            task.Popups.AutoRun.CrownReader = (f, o2) => { calls++; return calls == 3 ? new CrownsInfo { Crowns = 9e9, CrownsLow = 9e9, Confidence = 1 } : inner(f, o2); };
            TaskOutcome o = task.Run(w.Env.Ctx);
            Check(game.Stops == 1 && game.Crowns >= 431000 && ForgeTaps(w).SequenceEqual(full), "One slipped high reading does not stop the run early (" + Math.Round(game.Crowns) + " crowns at the stop; " + o.Summary + ")");
        }

        // ---- review: the crowns already cover the goal (the panel lags): no hammer is spent
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "tier2", crowns: 500000, tweak: s => s.ForgeUpgrade.KeepCrowns = 400000);
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(game.Starts == 0 && !ForgeTaps(w).Contains("AutoForge.Start") && !ForgeTaps(w).Contains("Home.AutoForgeStop"), "Crowns already above the goal: Start is never tapped [" + Join(ForgeTaps(w)) + "] (" + o.Summary + ")");
        }

        // ---- the forge upgrade's own flow is unchanged when the crowns are enough
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => s.ForgeUpgrade.KeepCrowns = 0, script: (s, g) => { ForgeActions(s, L("tier2", "start")); });
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > ForgeUpgrade.TierUp > ForgeUpgrade.StartUpgrade > Close" && game.Starts == 0, "Enough crowns: no forging, Tier Up and Start Upgrade as before (" + Join(ForgeTaps(w)) + ")");
        }
    }
}
