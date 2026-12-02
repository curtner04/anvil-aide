using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 2026-11-11 (research\live-w11\anvil-waiting): the game crashed to the BlueStacks launcher four minutes into a long Auto Forge run. Anvil Aide reopened the game, the run did
// not resume, and the item the run had kept (a target) was left WAITING ON THE ANVIL: Home showed an item card (rarity-coloured square, the item art, a star under it, a red
// dot at its top-right) where the anvil and its hammer count normally are. Auto forge gear then skipped every round ("the hammer count could not be read") until the card was
// tapped by hand. Two halves, both tested here with the live frames and scripted games (nothing touches an emulator):
//  1. Home with an item waiting on the anvil is recognised (a Home variant: Classification.ItemWaiting), opened with ONE verified tap (Catalog.Home.WaitingItem) when Auto forge
//     gear (or the forge upgrade's forge for crowns) is on, and the popup is decided by the existing logic;
//  2. a launcher frame during an Auto Forge run means the game closed: the run is over with it, no Attention, the engine reopens the game, the kept item is opened next round.
public static partial class Tests
{
    static readonly Dictionary<string, Frame> awCache = new Dictionary<string, Frame>();

    /// <summary>A frame of research\live-w11\anvil-waiting ("home-item-waiting", "home-item-waiting-you-died", "popup-after-card-tap", "long-run-0821", "0726-game-closed-mid-run").</summary>
    static Frame AW(string id)
    {
        Frame f;
        if (awCache.TryGetValue(id, out f)) return f;
        f = Frame.FromPng(Path.Combine(project, "research", "live-w11", "anvil-waiting", "w11-anvilwait-" + id + ".png"));
        awCache[id] = f;
        return f;
    }

    static bool IsWaiting(Classification c) { return c.Id == ScreenId.Home && c.Confidence >= ScreenClassifier.Trusted && c.ItemWaiting; }

    /// <summary>The live Home of 2026-11-19 (research\live-w19\anvil-stack): about a dozen kept targets stacked on the anvil after an Auto Forge run with "Continue forging".</summary>
    static Frame StackHome() { return AW2("w19-anvil-stack-home"); }

    static Frame AW2(string name)
    {
        Frame f;
        if (awCache.TryGetValue(name, out f)) return f;
        f = Frame.FromPng(Path.Combine(project, "research", "live-w19", "anvil-stack", name + ".png"));
        awCache[name] = f;
        return f;
    }

    /// <summary>
    /// <see cref="WaitingSim"/> plus the stack: each tap on the stack opens a popup, each Sell shows the stack again until <paramref name="items"/> were opened, then
    /// the plain Home. The first tap on the stack also ends a run that is still going in the scripted game (the game stopped by itself when the stack was full).
    /// </summary>
    static BattSim StackSim(AutoGame game, string start, int items)
    {
        BattSim sim = WaitingSim(game, "home");
        sim.Register("stack", StackHome());
        int left = items;
        sim.Link("stack", "Home.WaitingItem", () => { if (game.Running) game.Stop(); return "wpopup"; });
        sim.Link("wpopup", "ForgedItem.Sell", () => --left > 0 ? "stack" : "home");
        sim.Jump(start);
        return sim;
    }

    /// <summary>
    /// The live shape of 2026-11-19 14:19: one tap on the stack opens the first item; after each Sell the stack shows for a moment (two captures) and then the game
    /// opens the next item BY ITSELF, until <paramref name="items"/> were decided, then the plain Home.
    /// </summary>
    static BattSim AutoOpeningStackSim(AutoGame game, string start, int items)
    {
        BattSim sim = WaitingSim(game, "home");
        sim.Register("stack", StackHome()).Register("flash", StackHome()).Sequence("flash", "flash", "wpopup");
        int left = items;
        sim.Link("stack", "Home.WaitingItem", () => { if (game.Running) game.Stop(); return "wpopup"; });
        sim.Link("wpopup", "ForgedItem.Sell", () => --left > 0 ? "flash" : "home");
        sim.Jump(start);
        return sim;
    }

    /// <summary>The live Home with the item waiting, the popup one tap on the card opens, and the normal Home after the item is sold, as a scripted game around an <see cref="AutoGame"/>.</summary>
    static BattSim WaitingSim(AutoGame game, string start)
    {
        BattSim sim = AutoSim(game);
        sim.Register("waiting", AW("home-item-waiting")).Register("waiting-died", AW("home-item-waiting-you-died")).Register("wpopup", AW("popup-after-card-tap")).Register("closed", AW("0726-game-closed-mid-run"));
        sim.Link("waiting", "Home.WaitingItem", "wpopup").Link("waiting-died", "Home.WaitingItem", "wpopup");
        sim.Link("wpopup", "ForgedItem.Sell", "home");
        sim.Jump(start);
        return sim;
    }

    [TestGroup("AnvilWaiting")]
    static void AnvilWaitingTests()
    {
        IOcr ocr = GameOcr();
        var classifier = new ScreenClassifier(ocr);

        // ---- the two waiting frames are Home with an item waiting, trusted; the rest of Home is as before
        foreach (string id in new[] { "home-item-waiting", "home-item-waiting-you-died" })
        {
            Classification c = classifier.Classify(AW(id));
            Check(IsWaiting(c), id + " is Home with an item waiting on the anvil (" + c + ")");
        }
        Check(classifier.Classify(AW("popup-after-card-tap")).Id == ScreenId.ForgedItem && !classifier.Classify(AW("popup-after-card-tap")).ItemWaiting, "The popup the card tap opened is the forged-item popup, not an item waiting");
        Check(classifier.Classify(AW("0726-game-closed-mid-run")).Id == ScreenId.Landscape, "The launcher frame of the crash is Landscape");
        {
            Classification run = classifier.Classify(AW("long-run-0821"));
            Check(run.Id == ScreenId.AutoRunning && !run.ItemWaiting, "The stack of item cards flying over the anvil during a run is the running screen, never an item waiting (" + run + ")");
        }

        // ---- the sweep: of every PNG under research, only the two waiting frames carry the flag (every Auto Forge running frame and every forged-item popup included)
        {
            var flagged = new List<string>();
            int seen = 0, running = 0, popups = 0, homes = 0;
            foreach (string path in Directory.GetFiles(Path.Combine(project, "research"), "*.png", SearchOption.AllDirectories))
            {
                Frame f;
                try { f = Frame.FromPng(path); } catch (Exception) { continue; }
                Classification c = classifier.Classify(f);
                seen++;
                if (c.Id == ScreenId.AutoRunning) running++;
                if (c.Id == ScreenId.ForgedItem) popups++;
                if (c.Id == ScreenId.Home) homes++;
                if (c.ItemWaiting) flagged.Add(Path.GetFileName(path));
                if (c.ItemWaiting && !(c.Id == ScreenId.Home)) flagged.Add("NOT HOME: " + Path.GetFileName(path));
            }
            flagged.Sort(StringComparer.Ordinal);
            Check(seen > 200 && running >= 15 && popups >= 8 && homes >= 10, "The sweep covered " + seen + " research frames, " + running + " running, " + popups + " forged-item popups, " + homes + " Home");
            Check(flagged.SequenceEqual(new[] { "w11-anvilwait-home-item-waiting-you-died.png", "w11-anvilwait-home-item-waiting.png", "w19-anvil-stack-home.png", "w27-anvil-stack-18-home.png", "w27-start-refused-stack.png" }), "Only the two waiting frames and the three stacks are recognised as an item waiting on the anvil (" + string.Join(", ", flagged) + ")");
        }

        // ---- 2026-11-19: the stack of kept targets an Auto Forge run with "Continue forging" leaves is centred on the anvil, so its front card sits further left
        {
            Classification c = classifier.Classify(StackHome());
            Check(IsWaiting(c), "The stack of kept items on the anvil is Home with an item waiting (" + c + ")");
            int stackLeft = ScreenClassifier.WaitingCardLeft(new FrameFacts(StackHome(), null));
            int oneLeft = ScreenClassifier.WaitingCardLeft(new FrameFacts(AW("home-item-waiting"), null));
            Check(stackLeft >= 396 && stackLeft <= 403 && oneLeft >= 466 && oneLeft <= 471, "...its front card's left outline is found at x " + stackLeft + " (one card: x " + oneLeft + ")");
            Check(ScreenClassifier.WaitingCardTapProblem(new FrameFacts(StackHome(), null), 600) != null && ScreenClassifier.WaitingCardTapProblem(new FrameFacts(StackHome(), null), 500) == null,
                "...a tap at x 600 (the old middle of one card, on the stacked cards and near the dot) is refused there, x 500 is on the front card");
            Frame noDot = Edited(StackHome(), f => f.Fill(new Rect(510, 1458, 40, 40), 52, 28, 255));
            Check(!classifier.Classify(noDot).ItemWaiting, "Without its red dot the stack's front card is not recognised");
        }

        // ---- the card must really be there: each of its marks is needed
        {
            Frame normal = AF("w11-home-after-queue");
            Check(!classifier.Classify(normal).ItemWaiting && classifier.Classify(normal).Id == ScreenId.Home, "A normal Home (the anvil and its count) is not an item waiting");
            Frame noDot = Edited(AW("home-item-waiting"), f => f.Fill(new Rect(586, 1464, 30, 30), 52, 28, 255));
            Check(!classifier.Classify(noDot).ItemWaiting, "Without the red dot the card is not recognised");
            Frame noOutline = Edited(AW("home-item-waiting"), f => { f.Fill(new Rect(466, 1466, 6, 145), 131, 110, 250); f.Fill(new Rect(606, 1466, 8, 145), 131, 110, 250); });
            Check(!classifier.Classify(noOutline).ItemWaiting, "Without its black outline the card is not recognised");
            Frame grey = Edited(AW("home-item-waiting"), f => { f.Fill(new Rect(472, 1470, 16, 130), 200, 200, 200); f.Fill(new Rect(592, 1470, 16, 130), 200, 200, 200); });
            Check(!classifier.Classify(grey).ItemWaiting, "A card whose sides are not rarity-coloured is not recognised (the safe answer)");
            Frame anvil = Edited(AW("home-item-waiting"), f => f.Fill(new Rect(472, 1469, 136, 138), 152, 37, 0));
            Check(!classifier.Classify(anvil).ItemWaiting, "A card that is the anvil's brown is not recognised");
            // the blue Auto button replaced by the spinner (a run is going): the screen is the running screen, so the flag is never read
            Frame spinner = Edited(AW("home-item-waiting"), f => { f.Fill(Layout.HomeAutoSpinner, 231, 231, 231); f.Fill(new Rect(885, 1530, 40, 40), 10, 10, 10); });
            Check(!IsWaiting(classifier.Classify(spinner)), "With the spinner where the Auto button belongs (a run) nothing is an item waiting (" + classifier.Classify(spinner) + ")");
        }

        // ---- the target: one verified tap on the card, nowhere else
        {
            Target t = Catalog.Home.WaitingItem;
            Check(t.BelongsTo(ScreenId.Home) && !t.BelongsTo(ScreenId.AutoRunning) && t.Screens.Length == 1 && t.Guard == null && Catalog.Find("Home.WaitingItem") == t, "Home.WaitingItem belongs to Home only and spends nothing (the popup's Sell / Equip have their own guard)");
            Check(t.TapX == 500 && t.TapY >= 1500 && t.TapY <= 1570 && !Catalog.Forbidden(ScreenId.Home).Any(z => z.Rect.Contains(t.TapX, t.TapY) || z.Rect.Intersect(t.Rect).Area > 0), "...its tap lands on the card, left of its red dot (" + t.TapX + "," + t.TapY + "), clear of every forbidden zone");
            foreach (string id in new[] { "home-item-waiting", "home-item-waiting-you-died", "stack" })
            {
                var sim = new BattSim(BHome);
                sim.Register("x", id == "stack" ? StackHome() : AW(id)).Jump("x");
                BattEnv env = BattNewEnv(sim, null, AutoGuards);
                InputResult r = env.Input.Tap(Catalog.Home.WaitingItem, ScreenId.Home, "forge");
                Check(r.Ok && r.Sent && env.Input.Intended.Count == 1 && env.Input.Intended[0].X1 == t.TapX && env.Input.Intended[0].Y1 == t.TapY, "The card is tapped on " + id + " (" + (r.Ok ? "ok" : r.Refusal + ": " + r.Reason) + ")");
                InputResult anvilTap = env.Input.Tap(Catalog.Home.Anvil, ScreenId.Home, "forge");
                Check(!anvilTap.Ok, "...and the anvil is not tapped there (" + anvilTap.Reason + ")");
            }
            foreach (string name in new[] { "w11-home-after-queue", "w11-auto-forge-stopped" })
            {
                var sim = new BattSim(BHome);
                sim.Register("x", AF(name)).Jump("x");
                BattEnv env = BattNewEnv(sim, null, AutoGuards);
                InputResult r = env.Input.Tap(Catalog.Home.WaitingItem, ScreenId.Home, "forge");
                Check(!r.Ok && r.Refusal == Refusal.VerifierFailed && env.Input.Intended.Count == 0, "On a normal Home (" + name + ") the target is refused: no card, no tap (" + r.Reason + ")");
            }
            foreach (string id in ArIds(159, 172))
            {
                var sim = new BattSim(BHome);
                sim.Register("x", AR2(id)).Jump("x");
                BattEnv env = BattNewEnv(sim, null, AutoGuards);
                Check(!env.Input.Tap(Catalog.Home.WaitingItem, ScreenId.Home, "forge").Ok && env.Input.Intended.Count == 0, "During a run (" + id + ") the card is never tapped");
            }
            {
                var sim = new BattSim(BHome);
                sim.Register("x", AW("long-run-0821")).Jump("x");
                BattEnv env = BattNewEnv(sim, null, AutoGuards);
                Check(!env.Input.Tap(Catalog.Home.WaitingItem, ScreenId.Home, "forge").Ok && env.Input.Intended.Count == 0, "The stack of cards flying over the anvil in a long run is not tapped");
            }
        }

        if (ocr == null) { Check(true, "No OCR engine: the task tests of the waiting item are skipped"); return; }

        // ---- Auto forge gear opens the waiting item with ONE tap and decides the popup with the existing logic (the same taps as the same popup on screen)
        {
            ForgedItemInfo info = Readers.ForgedItem(AW("popup-after-card-tap"), ocr);
            Check(info.Confidence >= 1 && info.Equipped.Name == "Adamantium" && info.Equipped.Age == "Interstellar" && info.Equipped.PrimaryValue == 5.48e6 && info.New.Name == "Orbiter Suit" && info.New.Age == "Quantum" && info.New.PrimaryValue == 50.2e6 && info.New.IsNew,
                "The popup after the card tap is read completely: " + W11Card(info.Equipped) + " / " + W11Card(info.New) + " (" + string.Join("; ", info.Notes) + ")");

            // control: the same popup on screen from the start
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim control = WaitingSim(game, "wpopup");
            ForgeTask task;
            BattEnv cenv = AutoEnv(control, game, out task, null, clock);
            TaskOutcome co = task.Run(cenv.Ctx);
            string[] decided = cenv.Names.TakeWhile(n => n.StartsWith("ForgedItem.", StringComparison.Ordinal)).ToArray();
            Check(decided.Length >= 1, "(control) the popup on screen is decided by the existing logic: " + string.Join(", ", decided));

            clock = new TestClock(); game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "waiting");
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.Length >= 1 && env.Names[0] == "Home.WaitingItem" && env.Names.Count(n => n == "Home.WaitingItem") == 1, "Exactly one tap opens the card, and it is the first tap [" + env.Taken + "]");
            Check(env.Names.Skip(1).Take(decided.Length).SequenceEqual(decided), "...then the popup is decided as the same popup on screen is: " + string.Join(", ", decided) + " [" + env.Taken + "]");
            var rows = env.History.Read<GearRecord>("gear", 10);
            Check(rows.Count >= 1, "...and the gear history has the decision (" + string.Join(" | ", rows.Select(r => r.Decision + ": " + r.Reason)) + ")");
            Check(!o.Summary.Contains("could not be read") && o.Status != TaskStatus.Attention, "The round does not say the hammer count could not be read (" + o.Status + ": " + o.Summary + ")");
            AutoAssertSafe("waiting item", env);
            Check(env.Names.All(n => AutoTargets.Contains(n) || n == "Home.WaitingItem"), "...every tap is a known target [" + env.Taken + "]");
        }

        // ---- the same through the "You Died!" overlay, and the run that follows starts from a fresh, readable Home
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "waiting-died");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.Length >= 2 && env.Names[0] == "Home.WaitingItem" && env.Names[1].StartsWith("ForgedItem.", StringComparison.Ordinal), "Under the You Died overlay the card is opened the same way [" + env.Taken + "]");
            if (env.Names.Length >= 2 && env.Names[1] == "ForgedItem.Sell" && sim.Current != "wpopup")
                Check(env.Names.Skip(2).SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop" }), "...and the next Auto Forge run follows on the readable Home [" + env.Taken + "] (" + o.Summary + ")");
        }

        // ---- the item is not opened when it cannot be decided: the decision guard off, or no usable own card; the skip text says what is on the anvil
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "waiting");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            env.Input.DisableGuard("forge-decision");
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo, "With the decision guard off nothing is tapped, the card stays [" + env.Taken + "] (" + o.Summary + ")");

            clock = new TestClock(); game = new AutoGame(clock);
            sim = WaitingSim(game, "waiting");
            env = AutoEnv(sim, game, out task, null, clock);
            env.Ctx.Knowledge.OwnCard = null;
            o = task.Run(env.Ctx);
            Check(env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo, "Without a usable own card nothing is tapped either (" + o.Summary + ")");

            // the shared run (the forge upgrade's forge for crowns): the guard 'forge-decision' off leaves the card, and says what is on the anvil
            clock = new TestClock(); game = new AutoGame(clock);
            sim = WaitingSim(game, "waiting");
            env = AutoEnv(sim, game, out task, null, clock);
            env.Input.DisableGuard("forge-decision");
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 100000, Purpose = "Forge upgrade (crowns)" };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            Check(r.NotStarted && !r.Started && r.WhyNot != null && r.WhyNot.Contains("a forged item is waiting on the anvil") && env.Input.Intended.Count == 0, "The shared run says a forged item is waiting on the anvil and taps nothing (" + r.WhyNot + ")");
        }

        // ---- the forge upgrade's forge for crowns opens it too (under its own name), then runs
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "waiting");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 5000, Purpose = "Forge upgrade (crowns)" };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            Check(env.Names.Length >= 2 && env.Names[0] == "Home.WaitingItem" && env.Input.Intended.All(i => i.Task == TaskIds.ForgeUpgrade) && r.Failure == null, "Forge for crowns opens the waiting item first, every tap under its own name [" + env.Taken + "]");
            Check(env.Names.Contains("AutoForge.Start") && r.Started, "...and then the run starts from the readable Home [" + env.Taken + "]");
        }

        // ---- 2026-11-19: a stack of kept items is sorted through, one tap and one decision per item, before the forge for crowns starts its run
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = StackSim(game, "stack", 3);
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 5000, Purpose = "Forge upgrade (crowns)" };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            int start = Array.IndexOf(env.Names, "AutoForge.Start");
            Check(env.Names.Count(n => n == "Home.WaitingItem") == 3 && env.Names.Count(n => n == "ForgedItem.Sell") >= 3 && start > 0 && env.Names.Take(start).All(n => n == "Home.WaitingItem" || n.StartsWith("ForgedItem.", StringComparison.Ordinal) || n == "Home.AutoForge"),
                "The stack of three kept items is opened and decided item by item, then the run starts [" + env.Taken + "]");
            Check(r.Started && r.Failure == null && (r.WhyNot == null || !r.WhyNot.Contains("could not be read")) && env.Input.Intended.All(i => i.Task == TaskIds.ForgeUpgrade), "...from the readable Home, every tap under the forge upgrade's name (" + r.WhyNot + ")");
            AutoAssertSafe("stack before the run", env, TaskIds.ForgeUpgrade);
        }

        // ---- live 2026-12-02 08:39: the forge upgrade's run met a full stack of kept items with an own card older than 7 hours and stopped there ("it cannot be
        // decided yet"), so the gear was neither sold nor the upgrade forged on. Now My stats is read in between (navigation only) and the stack is sorted and sold.
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = StackSim(game, "stack", 3);
            sim.Link("stack", "Home.OwnStats", OwnTop).OnSwipe(OwnTop, OwnMid).OnSwipe(OwnMid, OwnEnd)
                .Link(OwnTop, "Profile.CloseOwn", "stack").Link(OwnMid, "Profile.CloseOwn", "stack").Link(OwnEnd, "Profile.CloseOwn", "stack")
                .Link("stack", "Home.Fairy", FairyShot).Link(FairyShot, "Fairy.Close", "stack");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            env.Ctx.Knowledge.OwnCard.CapturedUtc = clock.Now.AddHours(-8);
            env.Ctx.Knowledge.OwnCardStaleSinceUtc = clock.Now.AddHours(-1);
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 5000, Purpose = "Forge upgrade (crowns)" };
            var st = new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, st);
            int stats = Array.IndexOf(env.Names, "Home.OwnStats"), first = Array.IndexOf(env.Names, "Home.WaitingItem"), start = Array.IndexOf(env.Names, "AutoForge.Start");
            StatCard card = env.Ctx.Knowledge.OwnCard;
            Check(stats >= 0 && first > stats && start > first && env.Names.Count(n => n == "Home.WaitingItem") == 3 && env.Names.Count(n => n == "ForgedItem.Sell") >= 3,
                "A card 8 hours old: My stats is read first, then the stack of three is sorted and the run starts [" + env.Taken + "] (" + r.WhyNot + ")");
            Check(r.Started && r.Failure == null && st.CardRefreshTried && card != null && card.Source == "own" && clock.Now - card.CapturedUtc < TimeSpan.FromMinutes(30) && env.Ctx.Knowledge.OwnCardStaleSinceUtc == null,
                "...with a fresh card (read " + (card == null ? "never" : (clock.Now - card.CapturedUtc).ToString()) + " ago) and the stale mark cleared");
            var allowed = new HashSet<string>(AutoTargets) { "Home.OwnStats", "Profile.CloseOwn", "Home.Fairy", "Fairy.Close" };
            Check(env.Input.Intended.All(i => i.Task == TaskIds.ForgeUpgrade && (i.Kind == "swipe" ? i.Screen == ScreenId.OwnProfile : allowed.Contains(i.Name))),
                "...every input is an Auto Forge target, the profile's own read (i, list scrolls, close) or the fairy popup's open/close, under the forge upgrade's name [" + env.Taken + "]");
        }
        // ---- the same with My stats switched off: nothing reads the card, the run stops at the stack as before and says why
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = StackSim(game, "stack", 3);
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, s => s.OwnCard.Enabled = false, clock);
            env.Ctx.Knowledge.OwnCard.CapturedUtc = clock.Now.AddHours(-8);
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 5000, Purpose = "Forge upgrade (crowns)" };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            Check(env.Input.Intended.Count == 0 && r.NotStarted && r.WhyNot != null && r.WhyNot.Contains("older than"), "My stats off: an old card is not read in between, nothing is tapped and the reason is given [" + env.Taken + "] (" + r.WhyNot + ")");
        }

        // ---- the run itself leaves the stack ("Continue forging": the game stops once the stack is full): it is sorted through, then the hammers are read again
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = StackSim(game, "home", 4);
            sim.Register("endrun", AF("w11-auto-forge-running")).Sequence("endrun", "running", "running", "stack");
            sim.Link("popup", "AutoForge.Start", () => { game.Start(); return "endrun"; });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 1e9, MaxRestarts = 0, Purpose = "Forge upgrade (crowns)" };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            Check(env.Names.Length >= 2 && env.Names[0] == "Home.AutoForge" && env.Names[1] == "AutoForge.Start" && env.Names.Count(n => n == "Home.WaitingItem") == 4, "The stack the run left is opened item by item after the run [" + env.Taken + "]");
            Check(r.Started && r.Failure == null && r.KeptDecided >= 4 && r.HammersAfter.HasValue && !r.HammersEstimated, "...each is decided, and the hammer count is read on the clear anvil afterwards (kept " + r.KeptDecided + ", " + r.Describe() + ")");
            AutoAssertSafe("stack after the run", env, TaskIds.ForgeUpgrade);
        }

        // ---- Auto forge gear sorts the stack the same way before it reads the hammers
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = StackSim(game, "stack", 3);
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.Count(n => n == "Home.WaitingItem") == 3 && env.Names.Contains("AutoForge.Start") && !o.Summary.Contains("could not be read"), "Auto forge gear opens the three stacked items, then runs [" + env.Taken + "] (" + o.Summary + ")");
            AutoAssertSafe("stack in Auto forge gear", env);
        }

        // ---- live 2026-11-19 15:56: Black Bow "12.3m Damage (ranged)" equipped, Black Spear "21.4m Damage" new. The game labels only ranged weapons, so the
        // spear is melee; 0.4.6 left it for the owner ("the weapon type was not read on both items"). With his "sell" for another weapon kind it is sold.
        {
            ForgedItemInfo info = Readers.ForgedItem(AW2("w19-melee-spear-vs-ranged-bow"), ocr);
            Check(info.Equipped.Weapon == WeaponKind.Ranged && info.New.Weapon == WeaponKind.Melee && info.Equipped.PrimaryStat == "Damage" && info.New.PrimaryStat == "Damage",
                "Live bow vs spear: the bow reads ranged, the unlabelled spear is inferred melee (" + info.Equipped.Weapon + " / " + info.New.Weapon + "; " + string.Join("; ", info.Notes) + ")");
            ItemDeltaResult d = FgDelta(36.5, -5.2);
            GearDecision sell = GearPolicy.Decide(d, info.Equipped, info.New, new ForgeOptions { WeaponKindChange = "sell" });
            GearDecision leave = GearPolicy.Decide(d, info.Equipped, info.New, new ForgeOptions { WeaponKindChange = "leave" });
            Check(sell.Action == GearAction.Sell && sell.Reason.Contains("melee weapon instead of ranged") && leave.Action == GearAction.Leave,
                "...a melee spear against the ranged bow follows 'another weapon kind': sold with 'sell', left with 'leave' (" + sell.Reason + ")");

            ItemCard bow = FgItem(), plain = FgItem(kind: WeaponKind.Unknown), plain2 = FgItem(kind: WeaponKind.Unknown);
            Check(Readers.InferWeaponKinds(plain, bow) != null && plain.Weapon == WeaponKind.Melee, "An unlabelled equipped weapon next to a ranged new one is melee");
            Check(Readers.InferWeaponKinds(plain2, FgItem(kind: WeaponKind.Unknown)) == null && plain2.Weapon == WeaponKind.Unknown, "Two unlabelled Damage cards (gloves, or two melee weapons) stay unknown");
            ItemCard armour = FgItem(stat: "Health", kind: WeaponKind.Unknown);
            Check(Readers.InferWeaponKinds(FgItem(), armour) == null && armour.Weapon == WeaponKind.Unknown, "A Health card is never made a weapon");
        }

        // ---- live 2026-11-19 14:19: after a Sell the game opens the stack's next item by itself. Each such popup is decided where it is (no tap on the stack, which
        // would land on the popup's Sell), and the run starts once the anvil is clear. 0.4.4 stopped at the second popup ("the game is not on Home (ForgedItem)").
        {
            foreach (string id in new[] { "w19-stack-next-popup-1", "w19-stack-next-popup-2" })
            {
                Classification pc = classifier.Classify(AW2(id));
                Check(pc.Id == ScreenId.ForgedItem && pc.Confidence >= ScreenClassifier.Trusted && !pc.ItemWaiting, id + " (the popup the game opened by itself) is a trusted forged-item popup (" + pc + ")");
            }
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoOpeningStackSim(game, "stack", 3);
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 5000, Purpose = "Forge upgrade (crowns)" };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            int start = Array.IndexOf(env.Names, "AutoForge.Start");
            Check(env.Names.Count(n => n == "Home.WaitingItem") == 1 && env.Names.Count(n => n == "ForgedItem.Sell") >= 3 && start > 0,
                "Forge for crowns: one tap opens the stack, the two popups the game opens by itself are decided where they are, then the run starts [" + env.Taken + "]");
            Check(r.Started && r.Failure == null && (r.WhyNot == null || !r.WhyNot.Contains("not on Home")), "...and the run is not refused for 'not on Home (ForgedItem)' (" + r.WhyNot + ")");
            AutoAssertSafe("self-opening stack before the run", env, TaskIds.ForgeUpgrade);
        }
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoOpeningStackSim(game, "stack", 3);
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.Count(n => n == "Home.WaitingItem") == 1 && env.Names.Count(n => n == "ForgedItem.Sell") >= 3 && env.Names.Contains("AutoForge.Start"), "Auto forge gear: the self-opening stack is decided item by item, then it runs [" + env.Taken + "] (" + o.Summary + ")");
            AutoAssertSafe("self-opening stack in Auto forge gear", env);
        }
        // ---- 0.4.6 (the owner: "Forge upgrade decides it"): with Auto forge gear off, the engine hands a popup on screen to the forge upgrade (popup only). It decides
        // it and the next one the game opens by itself, never taps the stack, and leaves the popup alone when forging for crowns is off.
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoOpeningStackSim(game, "wpopup", 2);
            ForgeTask unused;
            BattEnv env = AutoEnv(sim, game, out unused, s => { s.Forge.AutoForgeGear = false; s.ForgeUpgrade.Enabled = true; s.ForgeUpgrade.ForgeForCrowns = true; }, clock);
            ForgeUpgradeTask up = UpgradeAutoTask(game);
            env.Ctx.PopupOnly = true;
            TaskOutcome o = up.Run(env.Ctx);
            Check(env.Names.Count(n => n == "ForgedItem.Sell") == 2 && env.Names.Count(n => n == "Home.WaitingItem") == 0 && !env.Names.Contains("Home.AutoForge") && env.Input.Intended.All(i => i.Task == TaskIds.ForgeUpgrade),
                "Forge upgrade (popup only) decides the open popup and the next one the game opens, taps nothing else, under its own name [" + env.Taken + "]");
            Check(o.Ok && o.Summary.Contains("(2)") && o.LeftForUser == null, "...and says what it decided (" + o.Status + ": " + o.Summary + ")");
            AutoAssertSafe("forge upgrade popup only", env, TaskIds.ForgeUpgrade);

            var clock2 = new TestClock(); var game2 = new AutoGame(clock2);
            BattEnv env2 = AutoEnv(AutoOpeningStackSim(game2, "wpopup", 2), game2, out unused, s => { s.Forge.AutoForgeGear = false; s.ForgeUpgrade.Enabled = true; s.ForgeUpgrade.ForgeForCrowns = false; }, clock2);
            env2.Ctx.PopupOnly = true;
            TaskOutcome o2 = UpgradeAutoTask(game2).Run(env2.Ctx);
            Check(env2.Input.Intended.Count == 0 && o2.Summary.Contains("left for you"), "...with forging for crowns off it taps nothing and leaves the popup for you (" + o2.Summary + ")");
        }

        // ---- a popup already open when the forge for crowns starts is decided first (it was "not on Home (ForgedItem)", then a 2-hour wait)
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoOpeningStackSim(game, "wpopup", 2);
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 5000, Purpose = "Forge upgrade (crowns)" };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            Check(env.Names.Count(n => n == "Home.WaitingItem") == 0 && env.Names.Count(n => n == "ForgedItem.Sell") >= 2 && r.Started && r.Failure == null,
                "Forge for crowns starting on an open popup decides it and the next one, then runs [" + env.Taken + "] (" + r.WhyNot + ")");
            AutoAssertSafe("open popup before the run", env, TaskIds.ForgeUpgrade);
        }

        // ---- with both forge options off nothing is opened: passive watch only says so, the task and the shared run tap nothing
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "waiting");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, s => { s.Forge.AutoForgeGear = false; s.ForgeUpgrade.Enabled = false; s.ForgeUpgrade.ForgeForCrowns = false; s.PassiveWatch = true; }, clock);
            Check(!task.IsEnabled(env.Ctx.Settings), "Auto forge gear off: the task is not enabled");
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo, "...and run directly it taps nothing [" + env.Taken + "] (" + o.Summary + ")");
            Classification c = new ScreenClassifier(ocr).Classify(AW("home-item-waiting"));
            PassiveResult p = PassiveWatch.Inspect(env.Ctx, AW("home-item-waiting"), c);
            Check(p.Handled && p.Summary.Contains("waiting on the anvil") && p.Summary.Contains("left alone") && env.Input.Intended.Count == 0, "Passive watch says a forged item is waiting on the anvil and that it is left alone (" + p.Summary + ")");
            env.Input.DisableGuard("auto-forge");
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 5000 }, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            Check(r.Unavailable && env.Input.Intended.Count == 0, "The shared run without its guard does not touch the card (" + r.WhyNot + ")");

            BattEnv on = AutoEnv(WaitingSim(new AutoGame(new TestClock()), "waiting"), new AutoGame(new TestClock()), out task, s => { s.PassiveWatch = true; }, null);
            PassiveResult p2 = PassiveWatch.Inspect(on.Ctx, AW("home-item-waiting"), c);
            Check(p2.Handled && p2.Summary.Contains("opens it") && on.Input.Intended.Count == 0, "With Auto forge gear on, passive watch (which never taps) says the next run opens it (" + p2.Summary + ")");

            // passive watch seeing Home also clears the interrupted mark, so a run the user starts later is never mistaken for the interrupted one
            on.Ctx.Knowledge.AutoForgeInterruptedUtc = on.Clock.Now;
            PassiveWatch.Inspect(on.Ctx, AW("home-item-waiting"), c);
            Check(!on.Ctx.Knowledge.AutoForgeInterruptedUtc.HasValue, "Passive watch seeing Home clears the interrupted mark");
        }

        // ================================================================== the game closed during a run

        // ---- the launcher in the middle of a run: the run is over with the game; no Attention, no stop tap; the next round opens the item the run kept
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "home");
            sim.Register("midclose", AF("w11-auto-forge-running")).Sequence("midclose", "running", "coins", "running", "closed");
            sim.Link("popup", "AutoForge.Start", () => { game.Start(); return game.Starts == 1 ? "midclose" : "running"; });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, s => s.Forge.HammersPerRun = 2000, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start" }), "The launcher during the run: nothing more is tapped (no stop tap on a launcher) [" + env.Taken + "]");
            Check(o.Status == TaskStatus.Blocked && o.Attention == null && o.StopRound && o.NextDueUtc.HasValue && !o.Summary.Contains("may still be running"), "...the outcome is Blocked, not an Attention, and ends the round (" + o.Status + ": " + o.Summary + ")");
            Check(System.Text.RegularExpressions.Regex.IsMatch(o.Summary, @"^The game closed during the Auto Forge run \(about [\d,]+ hammers used\); the run ended with it\.$"), "...and says so in plain words (" + o.Summary + ")");
            var rec = env.History.Read<AutoForgeRecord>("autoforge", 5);
            Check(rec.Count == 1 && rec[0].StopReason == "the game closed", "The Auto Forge history records that the game closed (" + (rec.Count == 0 ? "none" : rec[0].StopReason) + ")");
            Check(env.Ctx.Knowledge.AutoForgeInterruptedUtc.HasValue, "The interrupted run is remembered for this session");

            // the engine reopens the game (its own watch); the run did not resume, the item the run kept waits on the anvil
            game.Running = false; game.StartedAt = null;
            int before = env.Input.Intended.Count;
            sim.Jump("waiting");
            env.Clock.Now = env.Clock.Now.AddMinutes(4);
            TaskOutcome next = task.Run(env.Ctx);
            string[] second = env.Names.Skip(before).ToArray();
            Check(second.Length >= 2 && second[0] == "Home.WaitingItem" && second[1].StartsWith("ForgedItem.", StringComparison.Ordinal), "The next round opens the waiting item with one tap and decides it [" + string.Join(", ", second) + "] (" + next.Summary + ")");
            Check(!env.Ctx.Knowledge.AutoForgeInterruptedUtc.HasValue, "...and Home with the blue Auto button clears the interrupted mark (the run did not resume)");
            Check(second.Contains("AutoForge.Start") && second.Count(n => n == "Home.WaitingItem") == 1, "...then the next Auto Forge run starts from a readable count [" + string.Join(", ", second) + "]");
        }

        // ---- the launcher shows for a moment only (a passing wide frame): not a closed game, the run goes on and is stopped as usual
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "home");
            sim.Register("midpass", AF("w11-auto-forge-running")).Sequence("midpass", "running", "closed", "running", "running", "running");
            sim.Link("popup", "AutoForge.Start", () => { game.Start(); return "midpass"; });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, s => s.Forge.HammersPerRun = 200, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop" }) && game.Stops == 1 && o.Status == TaskStatus.Done && !env.Ctx.Knowledge.AutoForgeInterruptedUtc.HasValue,
                "One wide frame in the middle of a run is not a closed game: the run is stopped by its limit [" + env.Taken + "] (" + o.Status + ": " + o.Summary + ")");
        }

        // ---- AA's own interrupted run shows its spinner again after the game is back: it is stopped (verified stop); a run AA did not start is left alone (0.3.7)
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "home");
            sim.Register("midclose", AF("w11-auto-forge-running")).Sequence("midclose", "running", "closed");
            sim.Link("popup", "AutoForge.Start", () => { game.Start(); return game.Starts == 1 ? "midclose" : "running"; });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, s => s.Forge.HammersPerRun = 2000, clock);
            task.Run(env.Ctx);
            int before = env.Input.Intended.Count;
            sim.Jump("running");   // the game is back and its run is going again (the game kept it: not the live case, but possible)
            env.Clock.Now = env.Clock.Now.AddMinutes(4);
            TaskOutcome o = task.Run(env.Ctx);
            string[] second = env.Names.Skip(before).ToArray();
            Check(second.Length >= 1 && second[0] == "Home.AutoForgeStop" && game.Stops >= 1 && !env.Ctx.Knowledge.AutoForgeInterruptedUtc.HasValue, "Its own interrupted run showing the spinner again is stopped with the verified stop [" + string.Join(", ", second) + "] (" + o.Summary + ")");

            // the same screen with no interrupted run on record: not touched
            clock = new TestClock(); game = new AutoGame(clock);
            sim = WaitingSim(game, "running");
            env = AutoEnv(sim, game, out task, null, clock);
            o = task.Run(env.Ctx);
            Check(env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo && o.Summary.Contains("already running"), "A run Anvil Aide did not start is never touched: no tap (" + o.Summary + ")");

            // an interrupted mark is gone once Home shows (the run did not resume), so a run started later by someone else is left alone
            clock = new TestClock(); game = new AutoGame(clock);
            sim = WaitingSim(game, "home");
            env = AutoEnv(sim, game, out task, s => s.Forge.ReserveHammers = 15240, clock);
            env.Ctx.Knowledge.AutoForgeInterruptedUtc = env.Clock.Now;
            task.Run(env.Ctx);
            Check(!env.Ctx.Knowledge.AutoForgeInterruptedUtc.HasValue, "Home with the blue Auto button clears the interrupted mark");
            sim.Jump("running");
            int n0 = env.Input.Intended.Count;
            o = task.Run(env.Ctx);
            Check(env.Input.Intended.Count == n0 && o.Summary.Contains("already running"), "...so a spinner seen afterwards is left alone (" + o.Summary + ")");
        }

        // ---- every other unexpected screen stays an Attention with the round stopped
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoSim(game);
            sim.Register("midd", AF("w11-auto-forge-running")).Sequence("midd", BDungeons);
            sim.Link("popup", "AutoForge.Start", () => { game.Start(); return "midd"; });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, s => s.Forge.HammersPerRun = 1000, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(o.Status == TaskStatus.Attention && o.StopRound && o.Summary.Contains("may still be running") && !env.Ctx.Knowledge.AutoForgeInterruptedUtc.HasValue, "The Dungeons page during a run is still an Attention that ends the round (" + o.Status + ": " + o.Summary + ")");
        }

        // ---- the game closes while the stop is being sent: the run is over with it too
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "home");
            sim.Link("running", "Home.AutoForgeStop", "closed").Link("coins", "Home.AutoForgeStop", "closed");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, s => s.Forge.HammersPerRun = 100, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop" }) && o.Status == TaskStatus.Blocked && o.Attention == null && o.Summary.Contains("The game closed"),
                "A launcher right after the stop tap: the run ended with the game, no Attention [" + env.Taken + "] (" + o.Status + ": " + o.Summary + ")");
        }
    }
}
