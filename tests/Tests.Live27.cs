using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 2026-11-26/27 (research\live-w27): the forge upgrade said "Forging gear for crowns was skipped" for about 16 hours. Two causes, both tested here with live frames:
//  1. about 18 kept items stacked on the anvil moved the front card to x 370, left of what the classifier looked for (x 380) and of the x 500 tap's reach: the
//     stack was not recognised, the hammer count stayed hidden, nothing was forged. 0.5.6 looks from x 330 and taps such a stack at x 440 (Home.WaitingStack);
//  2. Windows OCR read the top bar's "77.1k" as "11.1k" (the outlined 7 looks like a 1 when upscaled), so the vote was contested ("could not be read") or wrong.
//     0.5.6 measures the printed glyphs and drops every reading whose 1s and 7s contradict them before the vote.
public static partial class Tests
{
    /// <summary>The stack of kept items on the anvil (x 300..660, y 1455..1620) moved <paramref name="dx"/> px left, as a larger stack sits (the game centres it).</summary>
    static Frame StackMovedLeft(Frame f, int dx)
    {
        var copy = new Frame(f.Width, f.Height, (byte[])f.Bgra.Clone());
        for (int y = 1455; y < 1620; y++)
            for (int x = 300; x < 660; x++)
            {
                var p = f.Px(x, y);
                copy.SetPx(x - dx, y, p.r, p.g, p.b);
            }
        return copy;
    }

    static Frame W27(string name)
    {
        Frame f;
        if (awCache.TryGetValue(name, out f)) return f;
        f = Frame.FromPng(Path.Combine(project, "research", "live-w27", name + ".png"));
        awCache[name] = f;
        return f;
    }

    [TestGroup("Live27")]
    static void Live27Tests()
    {
        IOcr ocr = GameOcr();
        var classifier = new ScreenClassifier(ocr);
        Frame crowns = W27("w27-home-crowns-a"), bigStack = W27("w27-anvil-stack-18-home"), running = W27("w27-autorunning-70k");

        // ---- the glyphs of "77.1k": two wide 7s with no full-height column, a dot, a narrow full-height 1, a k
        {
            var glyphs = Readers.ShownGlyphs(crowns, Readers.HomeCrownsRect);
            Check(glyphs != null && glyphs.Count == 5, "The top bar's '77.1k' splits into five glyphs (" + (glyphs == null ? "none" : string.Join("; ", glyphs)) + ")");
            Check(Readers.SevensAndOnesContradicted("77.1k", glyphs) == null, "...'77.1k' agrees with them");
            Check(Readers.SevensAndOnesContradicted("11.1k", glyphs) != null && Readers.SevensAndOnesContradicted("71.1k", glyphs) != null && Readers.SevensAndOnesContradicted("77.7k", glyphs) != null,
                "...'11.1k', '71.1k' and '77.7k' contradict them (" + Readers.SevensAndOnesContradicted("11.1k", glyphs) + ")");
            Check(Readers.SevensAndOnesContradicted("77.1", glyphs) == null && Readers.SevensAndOnesContradicted("", glyphs) == null && Readers.SevensAndOnesContradicted("11.1k", null) == null,
                "...a reading that does not pair up with the glyphs one to one, an empty one, or no glyphs, is never judged");
        }

        // ---- the top bar reads 77.1k (it was contested by 11.1k: "the crown balance in the top bar could not be read")
        if (ocr != null)
        {
            CrownsInfo ci = Readers.HomeCrowns(crowns, ocr);
            Check(ci.Crowns == 77100 && ci.CrownsLow == 77000 && ci.UnitRead, "Live Home: the crown balance reads 77.1k (" + ci.Crowns + ", '" + ci.Text + "'; " + string.Join("; ", ci.Notes) + ")");
            HammerInfo hi = Readers.Hammers(crowns, ocr);
            Check(hi.Count == 12354, "...and the hammer count 12354 (" + hi.Count + "; " + string.Join("; ", hi.Notes) + ")");
            CrownsInfo rc = Readers.HomeCrowns(running, ocr);
            Check(rc.Crowns == 70800, "The running screen's 70.8k still reads 70.8k (" + rc.Crowns + "; " + string.Join("; ", rc.Notes) + ")");
            CrownsInfo sc = Readers.HomeCrowns(bigStack, ocr);
            Check(sc.Crowns == 166000, "The big stack's Home reads 166k (" + sc.Crowns + "; " + string.Join("; ", sc.Notes) + ")");
            // 18:08 and 18:14: "the crown balance in the top bar could not be read" skipped the forge upgrade's forging; the frame at 18:36 shows 76.6k
            Frame c766 = W27("w27-home-crowns-766");
            CrownsInfo c7 = Readers.HomeCrowns(c766, ocr);
            Check(c7.Crowns == 76600 && c7.CrownsLow == 76500, "Live Home 18:36: the crown balance reads 76.6k (" + c7.Crowns + ", '" + c7.Text + "'; " + string.Join("; ", c7.Notes) + ")");
            // 19:42 and 20:23: "The Research button of forge:14:2 could not be verified (time read, cost not read)"
            Frame rc1k = W27("w27-research-cost-1k");
            TechPanelInfo tp = Readers.TechPanel(rc1k, ocr);
            var costRect = new Rect(430, 1095, 230, 60);
            string raw = string.Join(" | ", new[] { Attempt.Plain2, Attempt.Plain3, Attempt.White2, Attempt.White3, Attempt.Invert2 }.Select(a => "'" + Rd.Text(ocr, rc1k, costRect, a) + "'"));
            Check(tp.PotionCost == 1000 && tp.Duration == new TimeSpan(20, 32, 0) && tp.Button == ResearchButton.Startable && !tp.GemIcon,
                "Live research panel 20:23: 20h 32m for 1k potions, a blue button, no gem (" + tp.PotionCost + ", " + tp.Duration + ", " + tp.Button + "; " + string.Join("; ", tp.Notes) + "; raw " + raw + ")");
            HammerInfo h7 = Readers.Hammers(c766, ocr);
            Check(h7.Count == 11504, "...and the hammer count 11504 (" + h7.Count + "; " + string.Join("; ", h7.Notes) + ")");
        }

        // ---- the stack of about 18 kept items: Home with an item waiting, opened at x 440
        {
            Classification c = classifier.Classify(bigStack);
            Check(IsWaiting(c), "The stack of about 18 kept items is Home with an item waiting (" + c + ")");
            var ff = new FrameFacts(bigStack, null);
            int left = ScreenClassifier.WaitingCardLeft(ff);
            Check(left >= 366 && left <= 374, "...its front card's left outline is found at x " + left);
            Check(ScreenClassifier.WaitingCardTapProblem(ff, Layout.HomeWaitingCardTap.CenterX) != null && ScreenClassifier.WaitingCardTapProblem(ff, Layout.HomeWaitingStackTap.CenterX) == null,
                "...a tap at x 500 is refused there (too near the card's right edge), x 440 is on the front card");
            Check(Catalog.Home.WaitingCardFor(ff) == Catalog.Home.WaitingStack, "...so the stack's own target is picked");
            Check(Catalog.Home.WaitingCardFor(new FrameFacts(StackHome(), null)) == Catalog.Home.WaitingItem && Catalog.Home.WaitingCardFor(new FrameFacts(AW("home-item-waiting"), null)) == Catalog.Home.WaitingItem
                && Catalog.Home.WaitingCardFor(null) == Catalog.Home.WaitingItem, "One card and the dozen-card stack keep Home.WaitingItem (and no frame means Home.WaitingItem)");
            Check(ScreenClassifier.WaitingCardTapProblem(new FrameFacts(AW("home-item-waiting"), null), Layout.HomeWaitingStackTap.CenterX) != null,
                "...the x 440 tap is refused on one card (x 468..611: it would miss the card)");
            Target t = Catalog.Home.WaitingStack;
            Check(t.BelongsTo(ScreenId.Home) && !t.BelongsTo(ScreenId.AutoRunning) && t.Screens.Length == 1 && t.Guard == null && Catalog.Find("Home.WaitingStack") == t,
                "Home.WaitingStack belongs to Home only and spends nothing");
            Check(t.Verifier(new FrameFacts(crowns, null)) != null && t.Verifier(new FrameFacts(AF("w11-home-after-queue"), null)) != null, "...and is refused on a Home with the anvil and its count");
        }

        // ---- the forge for crowns sorts the big stack (taps at x 440), then starts its run
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "home");
            sim.Register("bigstack", bigStack);
            int left = 3;
            sim.Link("bigstack", "Home.WaitingStack", () => "wpopup");
            sim.Link("wpopup", "ForgedItem.Sell", () => --left > 0 ? "bigstack" : "home");
            sim.Jump("bigstack");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 5000, Purpose = "Forge upgrade (crowns)" };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            Check(env.Names.Count(n => n == "Home.WaitingStack") == 3 && !env.Names.Contains("Home.WaitingItem") && env.Names.Contains("AutoForge.Start"),
                "The big stack is opened at x 440, item by item, then the run starts [" + env.Taken + "]");
            Check(r.Started && r.Failure == null, "...the forge for crowns ran (" + r.WhyNot + ")");
            AutoAssertSafe("big stack before the run", env, TaskIds.ForgeUpgrade);
        }

        // ---- live 2026-12-02 10:49 (the owner's screenshot): a still larger stack put the front card at about x 324, left of x 330, so it was not recognised and the forge
        // upgrade skipped forging ("the hammer count could not be read"). The live 18-card stack, moved left, stands in for it: found from x 170, tapped at x 360 / 280.
        foreach (var t in new[] { (dx: 56, target: Catalog.Home.WaitingStackLarge), (dx: 160, target: Catalog.Home.WaitingStackHuge) })
        {
            Frame moved = StackMovedLeft(bigStack, t.dx);
            Classification c = classifier.Classify(moved, out FrameFacts ff);
            int left = ScreenClassifier.WaitingCardLeft(ff);
            Check(IsWaiting(c) && left >= 366 - t.dx && left <= 374 - t.dx, "A stack " + t.dx + " px further left (front card at x " + left + ") is Home with an item waiting (" + c + ")");
            Check(Catalog.Home.WaitingCardFor(ff) == t.target && t.target.Verifier(ff) == null, "...and is opened by " + t.target.Name + " (picked " + Catalog.Home.WaitingCardFor(ff).Name + ")");
            Check(Catalog.Home.WaitingItem.Verifier(ff) != null && Catalog.Home.WaitingStack.Verifier(ff) != null, "...the x 500 and x 440 taps are refused there (they would miss the front card)");
            Check(t.target.BelongsTo(ScreenId.Home) && t.target.Screens.Length == 1 && t.target.Guard == null && t.target.Verifier(new FrameFacts(crowns, null)) != null
                && t.target.Verifier(new FrameFacts(bigStack, null)) != null, "..." + t.target.Name + " is a Home-only card tap that spends nothing, refused on the plain Home and on the 18-card stack");
        }
        {
            Frame large = StackMovedLeft(bigStack, 56);
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "home");
            sim.Register("larger", large);
            int left = 3;
            sim.Link("larger", "Home.WaitingStackLarge", () => "wpopup");
            sim.Link("wpopup", "ForgedItem.Sell", () => --left > 0 ? "larger" : "home");
            sim.Jump("larger");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 5000, Purpose = "Forge upgrade (crowns)" };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            Check(env.Names.Count(n => n == "Home.WaitingStackLarge") == 3 && env.Names.Contains("AutoForge.Start") && r.Started && r.Failure == null,
                "The larger stack is opened at x 360, item by item, then the forge for crowns runs [" + env.Taken + "] (" + r.WhyNot + ")");
            AutoAssertSafe("larger stack before the run", env, TaskIds.ForgeUpgrade);
        }

        // ---- live 2026-11-27 18:02 (0.5.7): Start left the game on Home with its full stack showing. It is the stack, not a hidden run: it is sorted and
        // Start is tapped again, instead of "Start was tapped but the game did not show a running Auto Forge"
        Frame refused = W27("w27-start-refused-stack");
        {
            FrameFacts facts;
            Classification c = classifier.Classify(refused, out facts);
            Check(c.Id == ScreenId.Home && c.ItemWaiting && Catalog.Home.WaitingCardFor(facts) == Catalog.Home.WaitingStack, "The live 18:02 frame is Home with the big stack waiting (" + c.Id + ", waiting " + c.ItemWaiting + ")");
        }
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "home");
            sim.Register("refused", refused);
            int left = 3, starts = 0;
            sim.Link("popup", "AutoForge.Start", () => ++starts == 1 ? "refused" : game.Start());
            sim.Link("refused", "Home.WaitingStack", () => "wpopup");
            sim.Link("wpopup", "ForgedItem.Sell", () => --left > 0 ? "refused" : "home");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 5000, Purpose = "Forge upgrade (crowns)" };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            int first = Array.IndexOf(env.Names, "AutoForge.Start"), second = Array.LastIndexOf(env.Names, "AutoForge.Start");
            Check(starts == 2 && first >= 0 && second > first && env.Names.Skip(first).Take(second - first).Count(n => n == "Home.WaitingStack") == 3,
                "Start refused by the full stack: the stack is sorted (3 items at x 440), then Start is tapped again [" + env.Taken + "]");
            Check(r.Started && r.Failure == null && r.Runs == 1 && game.Starts == 1 && r.GoalReached, "...the run then goes on to the crown goal, and only the real run is counted (" + r.Runs + " runs; " + r.Describe() + ")");
            AutoAssertSafe("start refused by the stack", env, TaskIds.ForgeUpgrade);
        }
        {
            // a game that keeps refusing: the stack is sorted MaxStackRetries times, then the call ends without a Blocked failure and without guessing
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "home");
            sim.Register("refused", refused);
            int starts = 0;
            sim.Link("popup", "AutoForge.Start", () => { starts++; return "refused"; });
            sim.Link("refused", "Home.WaitingStack", () => "wpopup");
            sim.Link("wpopup", "ForgedItem.Sell", () => "home");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 100, StopAtCrowns = 5000, Purpose = "Forge upgrade (crowns)" };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            Check(starts == AutoForgeRun.MaxStackRetries + 1 && game.Starts == 0 && r.Failure == null && r.NotStarted && !r.Started && r.WhyNot != null && r.WhyNot.Contains("still did not forge"),
                "A game that keeps refusing: " + starts + " Starts, then it stops and says why (" + r.WhyNot + ")");
            AutoAssertSafe("start refused again and again", env, TaskIds.ForgeUpgrade);
        }
        {
            // live 2026-11-27 20:14: the game fills its stack after every run, so every second Start is refused. Each sort lets it forge again, so the
            // pass goes on: only refusals in a row count towards MaxStackRetries
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "home");
            sim.Register("refused", refused);
            sim.Register("runA", AF("w11-auto-forge-running")).Sequence("runA", "running", "running", "home");
            int starts = 0, refusals = 0, left = 0;
            sim.Link("popup", "AutoForge.Start", () =>
            {
                if (game.Running) game.Stop();
                if (++starts % 2 == 1) { refusals++; left = 3; return "refused"; }
                game.Start(); return "runA";
            });
            sim.Link("refused", "Home.WaitingStack", () => "wpopup");
            sim.Link("wpopup", "ForgedItem.Sell", () => --left > 0 ? "refused" : "home");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            var spec = new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 0, StopAtCrowns = 100000000, MaxTime = TimeSpan.FromMinutes(5), Purpose = "Forge upgrade (crowns)" };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            Check(refusals > AutoForgeRun.MaxStackRetries + 1 && r.Failure == null && r.Started && (r.StopReason == null || !r.StopReason.Contains("still did not forge")),
                "A stack that fills after every run: " + refusals + " refusals, each sorted, and the pass goes on (" + r.Runs + " runs; " + r.Describe() + ")");
            AutoAssertSafe("a stack after every run", env, TaskIds.ForgeUpgrade);
        }

        // ---- the Log page's task filter (0.5.7): real lines of 2026-11-27 and the topic each gets
        {
            var cases = new[]
            {
                new[] { "Task forgeUpgrade: Done - Forged gear for crowns (1,178 hammers, crowns 117k to 172k).", null, TaskIds.ForgeUpgrade },
                new[] { "Forge upgrade: Forge upgrade (crowns): started the game's Auto Forge (11,900 hammers, 18 at once).", null, TaskIds.ForgeUpgrade },
                new[] { "Forge upgrade: Forged Black Spear: better (damage +67%, survivability -0%, estimate).", TaskIds.ForgeUpgrade, TaskIds.ForgeUpgrade },
                new[] { "Task forge (forged item on screen): Done - Sold it.", null, TaskIds.Forge },
                new[] { "Auto forge gear: Reached the reserve of 100 hammers.", null, TaskIds.Forge },
                new[] { "Task eggs: Done - Hatched 1, started 1.", null, TaskIds.Eggs },
                new[] { "Mounts: Mount grid: moved 266 px of 266 (4.0), unsure, told by a mount's popup.", null, TaskIds.Mounts },
                new[] { "Offline rewards: collected.", null, TaskIds.Rewards },
                new[] { "Round done: Forge upgrade: Forged gear for crowns: The game's Auto Forge ran 2 times.", null, LogTopics.Rounds },
                new[] { "The round could not start: Could not reach the home screen.", null, LogTopics.Rounds },
                new[] { "Passive watch: A forged item is waiting on the anvil.", null, LogTopics.Watch },
                new[] { "adb -P 5038 -s 127.0.0.1:5575 exec-out screencap took 3445 ms, exit 0", TaskIds.ForgeUpgrade, LogTopics.App },
                new[] { "Raw screencap failed (adb timed out.); using PNG captures for a while.", null, LogTopics.App },
                new[] { "Command runNow: ok", null, LogTopics.App },
                new[] { "Anvil Aide 0.5.6 starting", null, LogTopics.App },
                new[] { "Phone access listening on 0.0.0.0:8765", null, LogTopics.App },
                new[] { "SafeInput refused tap ClanOtherTab.Close @757,1810: WrongScreen", TaskIds.ForgeUpgrade, TaskIds.ForgeUpgrade },
                new[] { "SafeInput refused tap ClanOtherTab.Close @757,1810: WrongScreen", null, LogTopics.Other },
                new[] { "", null, LogTopics.Other },
                new[] { null, "notATask", LogTopics.Other },
            };
            var wrong = cases.Where(k => LogTopics.Of(k[0], k[1]) != k[2]).Select(k => "'" + k[0] + "' -> " + LogTopics.Of(k[0], k[1]) + " (want " + k[2] + ")").ToList();
            Check(wrong.Count == 0, "Every sample log line gets its topic" + (wrong.Count == 0 ? "" : ": " + string.Join("; ", wrong)));
            var topics = LogTopics.All().ToList();
            Check(topics.Count == TaskIds.Priority.Length + LogTopics.Extra.Length && topics.Distinct().Count() == topics.Count && topics.All(t => !string.IsNullOrEmpty(LogTopics.DisplayName(t))),
                "The filter lists every task and the four other topics once, each with a name (" + string.Join(", ", topics.Select(LogTopics.DisplayName)) + ")");
        }

        // ---- the forge upgrade's own hammer limits (0.5.7, the owner: "If forge upgrade follows the hammer limits then those options should be there, too", then
        // "I don't want auto forge to follow the same hammer rules. Progressing the forge should always take priority.")
        {
            var a = new AutomationSettings();
            a.Forge.ReserveHammers = 11000; a.Forge.HammersPerRun = 1000;
            a.Normalize();
            Check(a.ForgeUpgrade.ReserveHammers == 0 && a.ForgeUpgrade.Reserve() == 0 && a.ForgeUpgrade.HammersPerRun == 0 && a.ForgeUpgrade.RunLimit() == int.MaxValue,
                "Auto forge gear's 11,000 reserve and 1,000 per run do not carry over: the forge upgrade keeps 0 and has no run limit by default");
            var json = new System.Web.Script.Serialization.JavaScriptSerializer();
            var old = json.Deserialize<AutomationSettings>("{\"Forge\":{\"ReserveHammers\":11000,\"HammersPerRun\":1000},\"ForgeUpgrade\":{\"Enabled\":true,\"ForgeForCrowns\":true}}");
            old.Normalize();
            Check(old.ForgeUpgrade.Reserve() == 0 && old.Forge.ReserveHammers == 11000, "A settings file from 0.5.6 loads with the forge upgrade keeping 0 hammers and Auto forge gear's 11,000 untouched");
            a.ForgeUpgrade.HammersPerRun = 2000000; a.ForgeUpgrade.ReserveHammers = -5; a.Normalize();
            Check(a.ForgeUpgrade.HammersPerRun == 1000000 && a.ForgeUpgrade.ReserveHammers == 0, "...out-of-range values are clamped (" + a.ForgeUpgrade.HammersPerRun + ", " + a.ForgeUpgrade.ReserveHammers + ")");
            a.ForgeUpgrade.ReserveHammers = 500; a.ForgeUpgrade.HammersPerRun = 300;
            var back = json.Deserialize<AutomationSettings>(json.Serialize(a)); back.Normalize();
            Check(back.ForgeUpgrade.ReserveHammers == 500 && back.ForgeUpgrade.HammersPerRun == 300, "...and both survive a save and load");
        }
        {
            // Auto forge gear's reserve does not stop the forge for crowns any more: only its own does
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => { s.ForgeUpgrade.KeepCrowns = 400000; s.Forge.ReserveHammers = 15240; });
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(game.Starts >= 1 && !o.Summary.Contains("not possible"), "Auto forge gear's reserve of 15,240 does not keep the forge upgrade from forging (" + game.Starts + " starts; " + o.Summary + ")");

            // a pass that runs out of its 15 minutes with hammers left goes on in the next round, not 20 minutes later
            w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => { s.ForgeUpgrade.KeepCrowns = 400000; });
            game.CrownsPerHammer = 1;
            o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(game.Hammers > 100 && o.Summary.Contains("goes on in the next round") && o.NextDueUtc.HasValue
                    && Math.Abs((o.NextDueUtc.Value - w.Sim.Clock.Now - ForgeUpgradeTask.ForgeOnRecheck).TotalMinutes) < 0.5,
                "Out of time with hammers left: it looks again in 1 minute (" + game.Hammers + " left; " + o.Summary + ")");
        }
        {
            // the forge for crowns obeys its own limits, not Auto forge gear's
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => { s.ForgeUpgrade.KeepCrowns = 400000; s.Forge.ReserveHammers = 100; s.ForgeUpgrade.ReserveHammers = 15000; });
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(game.Hammers >= 15000 && game.Stops == 1 && o.Summary.Contains("at the reserve of 15,000"), "The forge upgrade's own reserve of 15,000 stops its run (" + game.Hammers + " left; " + o.Summary + ")");

            w = UpgradeAutoWorld(out game, g => "tier2", tweak: s => { s.ForgeUpgrade.KeepCrowns = 400000; s.Forge.ReserveHammers = 100; s.ForgeUpgrade.ReserveHammers = 100; s.ForgeUpgrade.HammersPerRun = 120; });
            double before = game.Hammers;
            o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(before - game.Hammers <= 120 && game.Stops == 1 && o.Summary.Contains("limit of 120 hammers") && o.NextDueUtc.HasValue
                    && Math.Abs((o.NextDueUtc.Value - w.Sim.Clock.Now - ForgeUpgradeTask.ForgeAgainRecheck).TotalMinutes) < 2,
                "Its 'Hammers per run' of 120 ends the run near 120 hammers and looks again in 20 minutes (" + (before - game.Hammers) + " used; " + o.Summary + ")");
        }
    }
}
