using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 2026-11-11 06:46 (research\live-w11\autorun2): the first real Auto forge gear runs of 0.3.6. Three problems, three groups of tests:
//  1. every run stopped after ~150 hammers because the count is hidden for stretches (coins, "Free!", flying cards): a conservative projection replaces the 12 s rule;
//  2. the stop was refused on a frame the classifier called Unknown (the "You Died" overlay turns the top half black; item cards tint the panel): the classifier
//     reads those frames, and the stop is kept up until the blue Auto button is verified back;
//  3. Hammers per run goes up to 1,000,000.
public static partial class Tests
{
    static readonly Dictionary<string, Frame> ar2Cache = new Dictionary<string, Frame>();

    /// <summary>A frame of the live run: "f0159" (the numbered frames, ~1.4 s apart) or "home-after". Cached: the frames are never edited in place.</summary>
    static Frame AR2(string id)
    {
        Frame f;
        if (ar2Cache.TryGetValue(id, out f)) return f;
        string dir = Path.Combine(project, "research", "live-w11", "autorun2");
        foreach (string p in Directory.GetFiles(dir, "*.png"))
        {
            string n = Path.GetFileNameWithoutExtension(p);
            if (n.Contains("-" + id + "-") || n.EndsWith("-" + id, StringComparison.Ordinal)) { f = Frame.FromPng(p); ar2Cache[id] = f; return f; }
        }
        throw new FileNotFoundException("no live frame " + id + " in " + dir);
    }

    static string[] ArIds(int from, int to) { return Enumerable.Range(from, to - from + 1).Select(i => "f0" + i).ToArray(); }

    // ================================================================================================ the frames: screens, taps, readers

    [TestGroup("AutoForgeRunLive")]
    static void AutoForgeRunLiveTests()
    {
        IOcr ocr = GameOcr();
        var classifier = new ScreenClassifier(ocr);

        // ---- every running frame is the running screen: also the ones with item cards flying over the panel (a teal or purple glow tints it), a crown popup over the
        //      icon, and the ones under the "You Died!" overlay (f0163 and f0171 have the top half black; the bottom half is live)
        foreach (string id in ArIds(159, 172))
        {
            Classification c = classifier.Classify(AR2(id));
            Check(c.Id == ScreenId.AutoRunning && c.Confidence >= ScreenClassifier.Trusted, id + " is AutoRunning (" + c + ")");
        }
        {
            Classification d = classifier.Classify(AR2("f0171"));
            Check(d.Id == ScreenId.AutoRunning && d.Confidence >= ScreenClassifier.Trusted, "f0171 (\"You Died!\" over a running forge) is AutoRunning, so the stop can be tapped through it (" + d + ")");
            Classification h = classifier.Classify(AR2("f0155"));
            Check(h.Id == ScreenId.Home && h.Confidence >= ScreenClassifier.Trusted, "f0155 (\"You Died!\" on plain Home, no run) is Home (" + h + ")");
        }
        foreach (string id in new[] { "f0156", "f0157", "f0173", "f0174", "f0175", "f0176", "home-after" })
            Check(classifier.Classify(AR2(id)).Id == ScreenId.Home, id + " (the blue Auto button) is Home");
        Check(classifier.Classify(AR2("f0158")).Id == ScreenId.AutoForge, "f0158 is the Auto Forge popup");

        // ---- never Home or AutoRunning because of the overlay alone: the bottom half must be the live Home / running panel, whatever the top half is
        {
            Frame darkBottom = Edited(AR2("f0155"), f => f.Fill(new Rect(0, 1070, 1080, 600), 23, 23, 23));
            Check(!IsHomeOrRunning(classifier.Classify(darkBottom)), "A black top half over a darkened bottom half (a popup backdrop) is not Home (" + classifier.Classify(darkBottom) + ")");
            Frame noAuto = Edited(AR2("f0155"), f => f.Fill(Layout.HomeAutoSpinner, 231, 231, 231));
            Check(!IsHomeOrRunning(classifier.Classify(noAuto)), "The overlay with nothing where the Auto button or the spinning icon belongs is not Home or running (" + classifier.Classify(noAuto) + ")");
            Frame blackAll = Edited(AR2("f0155"), f => f.Fill(f.Bounds, 0, 0, 0));
            Check(!IsHomeOrRunning(classifier.Classify(blackAll)), "A black frame is not Home (" + classifier.Classify(blackAll) + ")");
            Frame dungeons = Edited(GameFrame(BDungeons), f => f.Fill(new Rect(0, 0, 1080, 1060), 0, 0, 0));
            Check(!IsHomeOrRunning(classifier.Classify(dungeons)), "The Dungeons page with a black top half is not Home (" + classifier.Classify(dungeons) + ")");
            Frame pinkOnIcon = Edited(AR2("f0165"), f => f.Fill(new Rect(880, 1525, 40, 40), 255, 60, 110));
            Check(classifier.Classify(pinkOnIcon).Id != ScreenId.AutoRunning, "A pink gem mark over the icon of a tinted frame is still not the running screen (" + classifier.Classify(pinkOnIcon) + ")");
            Frame blueOnIcon = Edited(AR2("f0165"), f => f.Fill(Layout.HomeAutoSpinner, 0, 93, 255));
            Check(classifier.Classify(blueOnIcon).Id != ScreenId.AutoRunning, "A blue face where the icon is, on a tinted frame, is not the running screen (" + classifier.Classify(blueOnIcon) + ")");
        }

        // ---- SafeInput: the verified stop icon is tapped on every running frame, the overlay ones included; nothing else is
        foreach (string id in ArIds(159, 172))
        {
            var sim = new BattSim(BHome);
            sim.Register("x", AR2(id)).Jump("x");
            BattEnv env = BattNewEnv(sim, null, AutoGuards);
            InputResult r = env.Input.Tap(Catalog.Home.AutoForgeStop, ScreenId.AutoRunning, "forge");
            Check(r.Ok && r.Sent, "The stop icon is tapped on " + id + " (" + (r.Ok ? "ok" : r.Refusal + ": " + r.Reason) + ")");
            foreach (Target t in new[] { Catalog.Home.Anvil, Catalog.Home.AutoForge, Catalog.Nav.Dungeons })
                if (env.Input.Tap(t, ScreenId.AutoRunning, "forge").Ok) Check(false, t.Name + " was tapped on the running frame " + id);
        }
        {
            var sim = new BattSim(BHome);
            sim.Register("x", AR2("f0155")).Jump("x");
            BattEnv env = BattNewEnv(sim, null, AutoGuards);
            Check(!env.Input.Tap(Catalog.Home.AutoForgeStop, ScreenId.AutoRunning, "forge").Ok && !env.Input.Tap(Catalog.Home.AutoForgeStop, ScreenId.Home, "forge").Ok, "On the overlay over plain Home the stop target is refused (no run)");
            Check(env.Input.Tap(Catalog.Home.AutoForge, ScreenId.Home, "forge").Ok, "...and the blue Auto button is tapped through the overlay");
        }

        // ---- the navigator does not walk away from a run under the overlay, and does not tap
        {
            var sim = new BattSim(BHome);
            sim.Register("x", AR2("f0171")).Jump("x");
            BattEnv env = BattNewEnv(sim, null, AutoGuards);
            NavResult nav = env.Ctx.Nav.GoTo(ScreenId.Home, new NavOptions { Task = "eggs" });
            Check(!nav.Arrived && nav.Screen == ScreenId.AutoRunning && env.Input.Intended.Count == 0, "GoTo Home from a run under the \"You Died\" overlay stops without a tap (" + nav.Why + ")");
        }

        // ---- the hammer count, read strictly: whole counts exactly, anything covered is "unreadable", never a wrong number
        if (ocr == null) { Check(true, "No OCR engine: the hammer reader checks are skipped"); return; }
        var readable = new Dictionary<string, double> { { "f0155", 14977 }, { "f0156", 14977 }, { "f0157", 14977 }, { "f0159", 14962 }, { "f0162", 14931 }, { "f0172", 14836 }, { "f0176", 14836 }, { "home-after", 14836 } };
        foreach (var kv in readable)
        {
            HammerInfo h = Readers.HammersWhileForging(AR2(kv.Key), ocr);
            Check(h.Count == kv.Value && h.CountLow == kv.Value && h.Confidence == 1, kv.Key + " reads exactly " + kv.Value + " (" + (h.Count.HasValue ? h.Count.Value.ToString() : "unreadable") + ")");
        }
        // a crown coin hides the 9 of 14945 (f0160) and a crown stack cuts the 14866 (f0169): a person can guess them, the reader may only read them right or not at all
        foreach (var kv in new Dictionary<string, double> { { "f0160", 14945 }, { "f0169", 14866 } })
        {
            HammerInfo h = Readers.HammersWhileForging(AR2(kv.Key), ocr);
            Check(!h.Count.HasValue || h.Count.Value == kv.Value, kv.Key + " is unreadable or exactly " + kv.Value + ", never another number (" + (h.Count.HasValue ? h.Count.Value.ToString() : "unreadable") + ")");
        }
        foreach (string id in new[] { "f0161", "f0163", "f0164", "f0165", "f0166", "f0167", "f0168", "f0170", "f0171", "f0173", "f0174", "f0175" })
        {
            HammerInfo h = Readers.HammersWhileForging(AR2(id), ocr);
            Check(!h.Count.HasValue && h.Confidence == 0, id + " (the count is hidden) is unreadable (" + (h.Count.HasValue ? h.Count.Value.ToString() : "unreadable") + ")");
        }
        // the plain reader slips on these frames ("45" for 14945, "12" for 14912, "119851" under a popup): that is why the run uses the strict one
        Check(Readers.Hammers(AR2("f0171"), ocr).Count != 14836, "(the plain reader's reading of f0171 is not trusted: " + Readers.Hammers(AR2("f0171"), ocr).Count + ")");
        Check(Readers.HammersWhileForging(new Frame(1080, 1920), ocr).Count == null && Readers.HammersWhileForging(AR2("f0159"), null).Count == null, "A blank frame and a missing text engine read no count");
    }

    static bool IsHomeOrRunning(Classification c) { return (c.Id == ScreenId.Home || c.Id == ScreenId.AutoRunning) && c.Confidence >= ScreenClassifier.Trusted; }

    // ================================================================================================ the projection

    /// <summary>the owner's settings of that morning (Hammers to keep 5,000; he typed 5,000 per run): the real frames, the real readers, 1.4 s between frames.</summary>
    static BattSim ReplaySim(Action onStart, Action onStop)
    {
        var sim = new BattSim(BHome);
        sim.Register("home", AR2("f0157")).Register("popup", AR2("f0158")).Register("stopped", AR2("f0176")).Register("tail", AR2("f0171"));
        string[] ids = ArIds(159, 172);
        foreach (string id in ids) sim.Register("r" + id, AR2(id));
        sim.Link("home", "Home.AutoForge", "popup").Link("popup", "AutoForge.Close", "home").Link("popup", "AutoForge.Start", () => { onStart(); return "r" + ids[0]; });
        sim.Link("tail", "Home.AutoForgeStop", () => { onStop(); return "stopped"; }).Link("stopped", "Home.AutoForge", "popup");
        // the real frames in order, then the last one (a hidden count under the overlay) for as long as the run lasts
        sim.Sequence("r" + ids[0], ids.Skip(1).Select(i => "r" + i).Concat(new[] { "tail" }).ToArray());
        sim.Jump("home");
        return sim;
    }

    [TestGroup("AutoForgeRunProjection")]
    static void AutoForgeRunProjectionTests()
    {
        // ---- the rate and the projection, as numbers
        {
            var w = new AutoForgeRun.Watch { Batch = 18, Believed = 1000, HammersAt = new DateTime(2026, 11, 11, 6, 0, 0, DateTimeKind.Utc) };
            Near(12, AutoForgeRun.RateUpper(w), 1e-9, "The assumed rate never falls below one batch every 1.5 s: 12 a second at 18 at once (observed: 7.4)");
            w.RateSeen = 7.4;
            Near(12, AutoForgeRun.RateUpper(w), 1e-9, "The observed 7.4 a second padded by 1.5 is 11.1: the floor of 12 holds");
            w.RateSeen = 30;
            Near(45, AutoForgeRun.RateUpper(w), 1e-9, "A faster game (30 a second) is padded to 45");
            w.RateSeen = 500;
            Near(AutoForgeRun.MaxRate, AutoForgeRun.RateUpper(w), 1e-9, "...and the assumed rate never goes above 60 a second");
            w.RateSeen = 0; w.Batch = 50;
            Near(50 / 1.5, AutoForgeRun.RateUpper(w), 1e-9, "The floor follows the batch size (50 at once: 33 a second)");
            w.Batch = 18;
            Near(880, AutoForgeRun.Projected(w, w.HammersAt.AddSeconds(10)), 1e-9, "10 seconds after the last reading of 1,000 the projection is 1,000 - 10 x 12 = 880");
            Near(90, AutoForgeRun.StopMargin(w), 1e-9, "The stop margin is one batch plus 6 seconds of spending: 18 + 72");
        }

        // ---- the live run, replayed: the real frames in order, the real readers. The old rule (no reading for 12 s) stopped here after ~17 s and ~140 hammers
        {
            var clock = new TestClock();
            DateTime? startAt = null, stopAt = null;
            BattSim sim = ReplaySim(() => startAt = clock.Now, () => stopAt = clock.Now);
            BattEnv env = BattNewEnv(sim, s => { s.Forge.Compare = true; s.Forge.AutoForgeGear = true; s.Forge.ReserveHammers = 5000; s.Forge.HammersPerRun = 400; }, AutoGuards, clock);
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(clock.Now);
            env.Ctx.Sleep = ms => { clock.Now = clock.Now.AddMilliseconds(ms * 2); };   // 700 ms polls become the 1.4 s between the recorded frames
            var task = new ForgeTask { PowerReader = (f, o) => null };
            TaskOutcome o = task.Run(env.Ctx);
            double secs = startAt.HasValue && stopAt.HasValue ? (stopAt.Value - startAt.Value).TotalSeconds : -1;
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop" }), "Auto, Start, the verified stop: nothing else was tapped [" + env.Taken + "] (" + o.Summary + ")");
            Check(secs > 20, "The run went past the old 12 second rule (it ended the live run at 17 s, 12 s after the last whole reading): it lasted " + secs.ToString("0.0") + " s");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("limit") && !o.Summary.Contains("could not be read") && sim.Current == "stopped", "It stopped on the run's hammer limit, not on an unreadable count (" + o.Status + ": " + o.Summary + ")");
            Check(o.Summary.Contains("14,836 left") && o.Summary.Contains("141 hammers"), "The report has the real count read after the stop: 141 used, 14,836 left (" + o.Summary + ")");
            AutoAssertSafe("replay", env);
        }

        // ---- the reserve is never crossed: the worst case, the count hidden right up to the limit, the game at the fastest rate the projection allows (and the stop lagging)
        foreach (double reserve in new[] { 15000.0, 15100, 15150, 15200 })
            AutoWorstCase("hidden from the start, 12 a second, stop 4 s late, reserve " + reserve, reserve, 1.5, 4, t => false);
        AutoWorstCase("hidden from the start, 12 a second, no lag, reserve 15,200", 15200, 1.5, 0, t => false);
        AutoWorstCase("visible for 2 s, then hidden, 12 a second, stop 4 s late, reserve 15,100", 15100, 1.5, 4, t => t < 2);
        AutoWorstCase("a faster game (30 a second, seen for the first 8 s), then hidden, stop 4 s late, reserve 14,000", 14000, 0.6, 4, t => t < 8);
        AutoWorstCase("a count that flickers into view once in six looks, 7.4 a second, stop 4 s late, reserve 14,500", 14500, 18 / 7.4, 4, (t) => ((int)(t / 0.7)) % 6 == 0);
        AutoWorstCase("a count that is read every look, 12 a second, reserve 15,200", 15200, 1.5, 4, t => true);

        // ---- Hammers per run is kept the same way, on the projection
        {
            var clock = new TestClock(); var game = new AutoGame(clock) { StopLagSeconds = 4 };
            ForgeTask task;
            BattEnv env = AutoEnv(AutoSim(game), game, out task, s => { s.Forge.ReserveHammers = 100; s.Forge.HammersPerRun = 300; }, clock);
            task.HammerReader = (f, o2) => game.Starts == 0 ? game.HammerInfo() : new HammerInfo();   // hidden for the whole run and after it
            TaskOutcome o = task.Run(env.Ctx);
            double used = 15254 - game.Hammers;
            Check(game.Stops == 1 && used <= 300 && used >= 100 && o.Summary.Contains("limit"), "Hidden count, Hammers per run 300: the run is ended on the projection and used " + used + " (never above the cap; " + o.Summary + ")");
            Check(o.Summary.Contains("up to about") && o.Summary.Contains("at least"), "...and the report says the numbers are a projection when the count after the stop could not be read either (" + o.Summary + ")");
        }

        // ---- the stop is kept up until the blue Auto button is back
        {
            // a tap that does nothing twice, then works: tried again every 3.5 s, then Home is seen and the task ends Done
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoSim(game);
            var tapTimes = new List<DateTime>();
            sim.Link("running", "Home.AutoForgeStop", () => { tapTimes.Add(clock.Now); return tapTimes.Count < 3 ? "running" : game.Stop(); });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, s => s.Forge.HammersPerRun = 200, clock);
            TaskOutcome o = task.Run(env.Ctx);
            Check(tapTimes.Count == 3 && sim.Current == "stopped" && o.Status == TaskStatus.Done && !o.Summary.Contains("may still be running"), "Two stop taps that do nothing are repeated; the third works and the task ends Done (" + tapTimes.Count + " taps, " + o.Status + ": " + o.Summary + ")");
            Check(tapTimes.Count == 3 && (tapTimes[1] - tapTimes[0]).TotalSeconds >= 3.4 && (tapTimes[2] - tapTimes[1]).TotalSeconds >= 3.4, "...3.5 seconds apart, so a tap that is working is not tapped again too soon");
            AutoAssertSafe("stop retried", env);
        }
        {
            // the stop is refused (the fresh frame SafeInput takes is unknown: item cards, the overlay) for a few seconds: it keeps trying and succeeds when a frame can be tapped
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoSim(game);
            sim.Register("runX", AF("w11-auto-forge-running")).Register("unk", GameFrame(BUnknown));
            var pattern = new List<string>();
            for (int i = 0; i < 12; i++) { pattern.Add("unk"); pattern.Add("runX"); }
            pattern.Add("runX");
            sim.Sequence("runX", pattern.ToArray());
            sim.Link("popup", "AutoForge.Start", () => { game.Start(); return "runX"; });
            sim.Link("runX", "Home.AutoForgeStop", () => game.Stop());
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, s => s.Forge.HammersPerRun = 100, clock);
            TaskOutcome o = task.Run(env.Ctx);
            int stops = env.Names.Count(n => n == "Home.AutoForgeStop");
            Check(stops == 1 && game.Stops == 1 && sim.Current == "stopped" && o.Status == TaskStatus.Done, "Stop taps refused on unknown frames are retried until a frame can be tapped; one tap goes out and the run is stopped (" + stops + " taps; " + o.Status + ": " + o.Summary + ")");
            AutoAssertSafe("stop refused then allowed", env);
        }
        {
            // the stop never works: for a minute it keeps trying, then it says the forge may still be running, notifies (Attention), and ends the round
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoSim(game);
            DateTime? firstTap = null; DateTime? lastTap = null;
            sim.Link("running", "Home.AutoForgeStop", () => { if (!firstTap.HasValue) firstTap = clock.Now; lastTap = clock.Now; return "running"; }).Link("coins", "Home.AutoForgeStop", "running");
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            DateTime t0 = clock.Now;
            TaskOutcome o = task.Run(env.Ctx);
            double spent = (clock.Now - firstTap.Value).TotalSeconds;
            Check(o.Status == TaskStatus.Attention && o.Attention != null && o.StopRound && o.Summary.Contains("The game's Auto Forge may still be running: Anvil Aide could not stop it"), "A stop that never works ends in Attention that stops the round, with the plain words (" + o.Status + ": " + o.Summary + ")");
            Check(spent >= 55 && spent <= 75, "...after about a minute of trying (" + spent.ToString("0.0") + " s after the first tap)");
            Check(!o.Summary.Contains("Stopped because") && o.Summary.Contains("meant to stop") && game.Running, "...and never says the run was stopped when it was not (" + o.Summary + ")");
            AutoAssertSafe("stop never works", env);
        }
        {
            // no frame can ever be tapped (all unknown after the decision): nothing is tapped, the same loud report
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = AutoSim(game);
            sim.Register("midunk", AF("w11-auto-forge-running")).Sequence("midunk", Enumerable.Repeat(BUnknown, 200).ToArray());
            sim.Link("popup", "AutoForge.Start", () => { game.Start(); return "midunk"; });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            DateTime t0 = clock.Now;
            TaskOutcome o = task.Run(env.Ctx);
            double total = (clock.Now - t0).TotalSeconds;
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start" }) && o.Status == TaskStatus.Attention && o.StopRound && o.Summary.Contains("may still be running") && total >= 60,
                "A screen that is unknown for good: no tap at all, a minute of trying, then Attention and the round ends (" + total.ToString("0") + " s; " + o.Summary + ")");
        }

        // ---- a run on the real overlay frames: the stop is tapped through the "You Died" overlay and Home is verified
        {
            var clock = new TestClock();
            BattSim sim = new BattSim(BHome);
            sim.Register("home", AR2("f0157")).Register("popup", AR2("f0158")).Register("over", AR2("f0171")).Register("stopped", AR2("f0176"));
            sim.Link("home", "Home.AutoForge", "popup").Link("popup", "AutoForge.Start", "over").Link("over", "Home.AutoForgeStop", "stopped");
            BattEnv env = BattNewEnv(sim, s => { s.Forge.Compare = true; s.Forge.AutoForgeGear = true; s.Forge.ReserveHammers = 14900; s.Forge.HammersPerRun = 5000; }, AutoGuards, clock);
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(clock.Now);
            var task = new ForgeTask { PowerReader = (f, o) => null };
            sim.Jump("home");
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop" }) && sim.Current == "stopped" && o.Status == TaskStatus.Done,
                "The reserve (14,900) is reached while the \"You Died\" overlay is up: the stop is tapped through it and Home is verified [" + env.Taken + "] (" + o.Status + ": " + o.Summary + ")");
        }

        // ---- the report says only what was seen
        {
            var r = new AutoForgeResult { Started = true, Runs = 1, HammersUsed = 141, HammersAfter = 14836, HammersBefore = 14977, CrownsBefore = 30600, CrownsAfter = 41400, StopReason = "the run's hammer limit was reached" };
            string s = r.Describe();
            Check(s.Contains("used about 141 hammers (14,836 left)") && s.Contains("crowns 30.6k to 41.4k") && s.Contains("about 141 items forged and sold by the game (one per hammer)") && s.EndsWith("Stopped because the run's hammer limit was reached."),
                "A report with a hammer count read after the stop: exact wording, items derived from the hammers and said so (" + s + ")");
            r.HammersEstimated = true;
            s = r.Describe();
            Check(s.Contains("up to about 141 hammers (at least 14,836 left)") && s.Contains("up to about 141 items"), "A report from a projection says 'up to about' and 'at least' (" + s + ")");
            r.StopUnverified = true;
            s = r.Describe();
            Check(!s.Contains("Stopped because") && s.Contains("meant to stop because the run's hammer limit was reached, but the stop was not seen"), "A stop that was not seen is never reported as a stop (" + s + ")");
        }

        // ---- Hammers per run goes up to 1,000,000 (the owner typed 5,000; Auto Forge makes big runs normal), the minimum stays 1
        {
            var f = new ForgeOptions();
            f.HammersPerRun = 5000; f.Normalize(); Equal("5000", f.HammersPerRun.ToString(), "5,000 hammers per run is kept");
            f.HammersPerRun = 1000000; f.Normalize(); Equal("1000000", f.HammersPerRun.ToString(), "1,000,000 hammers per run is kept");
            f.HammersPerRun = 5000000; f.Normalize(); Equal("1000000", f.HammersPerRun.ToString(), "...more than that is brought back to 1,000,000");
            f.HammersPerRun = 0; f.Normalize(); Equal("1", f.HammersPerRun.ToString(), "...and the minimum is 1");
            var round = Json.Deserialize<AutomationSettings>("{\"Forge\":{\"HammersPerRun\":5000,\"ReserveHammers\":5000}}");
            round.Normalize();
            Check(round.Forge.HammersPerRun == 5000 && round.Forge.ReserveHammers == 5000, "A saved 5,000 per run loads as 5,000");
        }
    }

    /// <summary>One scripted run with the count visible only when <paramref name="visible"/> (seconds since Start) says so: the reserve must hold at the end.</summary>
    static void AutoWorstCase(string label, double reserve, double secondsPerBatch, double lag, Func<double, bool> visible)
    {
        var clock = new TestClock();
        var game = new AutoGame(clock) { SecondsPerBatch = secondsPerBatch, StopLagSeconds = lag };
        ForgeTask task;
        BattEnv env = AutoEnv(AutoSim(game), game, out task, s => { s.Forge.ReserveHammers = (int)reserve; s.Forge.HammersPerRun = 1000000; }, clock);
        task.HammerReader = (f, o) =>
        {
            if (!game.Running || !game.StartedAt.HasValue) return game.HammerInfo();
            return visible((clock.Now - game.StartedAt.Value).TotalSeconds) ? game.HammerInfo() : new HammerInfo();
        };
        TaskOutcome o = task.Run(env.Ctx);
        Check(game.Starts == 1 && game.Stops == 1 && !game.Running && game.Hammers >= reserve && o.Status == TaskStatus.Done,
            "Worst case (" + label + "): the run was stopped with " + game.Hammers + " hammers left, not below the reserve (" + o.Status + ": " + o.Summary + ")");
        AutoAssertSafe(label, env);
    }
}
