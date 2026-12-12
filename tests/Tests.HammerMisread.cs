using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 2026-12-11 (the owner: "Forge upgrade keeps failing to finish its job"): after the game refused to forge past its full stack of kept items and the stack was sorted,
// the hammer count on Home was taken as read: 11,798 then "12,512" (it rose) then "2,313" (a lost leading 1), so the report said "used 10,769, at least 2,022 left".
// Then one count that could not be read ended the whole pass for 20 minutes. 0.6.20 checks that count like the one after a run, reads it again when it is not
// believable, keeps the last believed figure if it stays so, and an unread count after progress is looked at again at once.
public static partial class Tests
{
    [TestGroup("HammerMisread")]
    static void HammerMisreadTests()
    {
        // ---- the plausibility rule
        Check(!AutoForgeRun.Believable(12512, 11798, 60), "A count that rose 714 above the last believed one is not believable");
        Check(!AutoForgeRun.Believable(2313, 12512, 60), "A count that fell 10,199 in a minute is not believable (the game forges at most " + AutoForgeRun.MaxRate + " a second)");
        Check(AutoForgeRun.Believable(11700, 11798, 5) && AutoForgeRun.Believable(11798 + 40, 11798, 0) && AutoForgeRun.Believable(9000, 11798, 60),
            "Small changes, an offline reward and a minute of real forging are believable");

        Frame refused = W27("w27-start-refused-stack");
        // A game whose stack fills after every run (live 2026-11-27 20:14); the count read on Home after the sort is scripted
        Func<Func<int, AutoGame, HammerInfo>, AutoForgeSpec, AutoForgeResult> pass = (afterSort, spec) =>
        {
            var clock = new TestClock(); var game = new AutoGame(clock);
            BattSim sim = WaitingSim(game, "home");
            sim.Register("refused", refused);
            sim.Register("runA", AF("w11-auto-forge-running")).Sequence("runA", "running", "running", "home");
            int starts = 0, left = 0, sorted = -1, reads = 0;
            sim.Link("popup", "AutoForge.Start", () =>
            {
                if (game.Running) game.Stop();
                if (sorted == 0) sorted = 1;
                if (++starts % 2 == 1 && starts > 1) { left = 3; return "refused"; }
                game.Start(); return "runA";
            });
            sim.Link("refused", "Home.WaitingStack", () => "wpopup");
            sim.Link("wpopup", "ForgedItem.Sell", () => { if (--left > 0) return "refused"; sorted++; reads = 0; return "home"; });
            ForgeTask task;
            BattEnv env = AutoEnv(sim, game, out task, null, clock);
            task.AutoRun.HammerReader = (f, o) =>
            {
                return sorted == 0 ? afterSort(reads++, game) : game.HammerInfo();
            };
            AutoForgeResult r = task.AutoRun.Execute(env.Ctx, spec, task, new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade });
            AutoAssertSafe("hammer misread after a sort", env, TaskIds.ForgeUpgrade);
            return r;
        };
        Func<AutoForgeSpec> longPass = () => new AutoForgeSpec { Owner = TaskIds.ForgeUpgrade, ReserveHammers = 0, StopAtCrowns = 100000000, MaxTime = TimeSpan.FromMinutes(5), Purpose = "Forge upgrade (crowns)" };

        {
            // one "2,313" (a lost leading 1), then the real count: the slip is read again and the pass goes on with the real count
            AutoForgeResult r = pass((i, g) => i == 0 ? new HammerInfo { Count = 2313, CountLow = 2313, Confidence = 1 } : g.HammerInfo(), longPass());
            Check(r.Started && r.Failure == null && r.Runs >= 2 && r.HammersAfter.HasValue && r.HammersAfter.Value > 10000 && r.HammersUsed < 5254 && !r.HammersUnread,
                "A slipped '2,313' after the sort is read again; the pass goes on and the report does not believe it (" + r.Runs + " runs; " + r.Describe() + ")");
        }
        {
            // the count keeps reading "2,313": the last believed figure is kept, nothing is stopped on it
            AutoForgeResult r = pass((i, g) => new HammerInfo { Count = 2313, CountLow = 2313, Confidence = 1 }, longPass());
            Check(r.Started && r.Failure == null && r.Runs >= 2 && r.HammersAfter.HasValue && r.HammersAfter.Value > 10000 && !r.ReserveReached,
                "A count that keeps reading '2,313' is never believed: the pass goes on with the last believed figure (" + r.Describe() + ")");
        }
        {
            // the count keeps reading higher than before ("12,512" after 11,798): never believed either
            AutoForgeResult r = pass((i, g) => new HammerInfo { Count = 15254 + 700, CountLow = 15254 + 700, Confidence = 1 }, longPass());
            Check(r.Started && r.Failure == null && r.Runs >= 2 && r.HammersAfter.HasValue && r.HammersAfter.Value <= 15254,
                "A count that rose after the sort is never believed (" + r.Describe() + ")");
        }
        {
            // the count cannot be read at all after the sort: the pass ends there, says so, and marks it as a read hiccup (the forge upgrade looks again at once)
            AutoForgeResult r = pass((i, g) => null, longPass());
            Check(r.Started && r.Failure == null && r.HammersUnread && !r.ReserveReached && r.StopReason != null && r.StopReason.Contains("could not be read"),
                "An unreadable count after the sort ends the pass as a read hiccup, not a limit (" + r.Describe() + ")");
        }
    }
}
