using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 0.3.16: "Only collect the offline reward when it is full" (the owner, 2026-11-16, for the achievements). The popup's collection time is repainted on
// the real capture (00-launch.png) and follows the test clock, so a reward can count up or stand still at its cap. Nothing touches an emulator.
public static partial class Tests
{
    static readonly Color OfflineHeaderBg = Color.FromArgb(14, 17, 27);

    static string OfflineText(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? (int)t.TotalHours + "h " + t.Minutes + "m" : t.Minutes + "m " + t.Seconds + "s";
    }

    /// <summary>The Offline Reward popup (blue Collect) showing this collection time.</summary>
    static Frame OfflinePopupAt(Frame popup, TimeSpan t)
    {
        return PaintText(popup, new Rect(340, 538, 400, 46), "Collection time: " + OfflineText(t), OfflineHeaderBg, Color.FromArgb(40, 235, 40), 27f);
    }

    /// <summary>A popup whose time is <paramref name="at"/>(clock): counting (start + elapsed) or standing at a cap.</summary>
    static CoreSim OfflineSim(Func<DateTime, TimeSpan> at)
    {
        const string home = "02-home.png", collected = "01-home.png";
        Frame basePopup = GameFrame("00-launch.png");
        var cache = new Dictionary<string, Frame>();
        CoreSim sim = new CoreSim("popup");
        sim.Frame("popup", () =>
        {
            string text = OfflineText(at(sim.Clock.Now));
            Frame f;
            if (!cache.TryGetValue(text, out f)) cache[text] = f = OfflinePopupAt(basePopup, at(sim.Clock.Now));
            return f;
        });
        return sim.Link(home, Catalog.Home.OfflineHammer, "popup").Link("popup", Catalog.OfflineReward.Collect, collected)
            .Link("popup", Catalog.OfflineReward.Close, home).Link(collected, Catalog.OfflineReward.Close, home);
    }

    static CoreEnv OfflineFullEnv(Func<DateTime, TimeSpan> at, double? capMinutes = null)
    {
        CoreSim sim = OfflineSim(at);
        CoreEnv env = NewCore(sim, false, s => s.Rewards.OnlyWhenFull = true);
        if (capMinutes.HasValue) env.Ctx.Knowledge.OfflineReward = new OfflineRewardStatus { ReadUtc = sim.Clock.Now.AddDays(-1), CapMinutes = capMinutes };
        return env;
    }

    static double MinutesFrom(DateTime? due, DateTime now) { return due.HasValue ? (due.Value - now).TotalMinutes : double.NaN; }

    [TestGroup("RewardsOnlyWhenFull")]
    static void RewardsOnlyWhenFullTests()
    {
        // ---- the option and its defaults
        var plain = new AutomationSettings();
        Check(!plain.Rewards.OnlyWhenFull && RewardOptions.CollectsOnTheWay(plain), "Only when full is off by default; the popup is collected on the way");
        AutomationSettings old = Json.Deserialize<AutomationSettings>("{\"Rewards\":{\"CollectOffline\":true}}");
        old.Normalize();
        Check(old.Rewards.CollectOffline && !old.Rewards.OnlyWhenFull, "An older settings file loads with only-when-full off");
        plain.Rewards.OnlyWhenFull = true;
        Check(!RewardOptions.CollectsOnTheWay(plain) && plain.Clone().Rewards.OnlyWhenFull, "Only when full: nothing is collected on the way, and the option survives a clone");
        plain.Rewards.OnlyWhenFull = false; plain.Rewards.CollectOffline = false;
        Check(!RewardOptions.CollectsOnTheWay(plain) && RewardOptions.CollectsOnTheWay(null), "Collection off: nothing is collected on the way");

        // ---- the learned cap is saved with the knowledge
        {
            var k = new Knowledge();
            k.OfflineReward = new OfflineRewardStatus { ReadUtc = new DateTime(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc), CollectionMinutes = 100, CapMinutes = 288, CollectedFull = true };
            string file = Path.Combine(scratch, "knowledge-offline-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
            var store = new KnowledgeStore(file);
            Check(store.Save(k), "Knowledge with the offline reward saves");
            var back = new Knowledge();
            store.Load(back);
            Check(back.OfflineReward != null && back.OfflineReward.CapMinutes == 288 && back.OfflineReward.CollectionMinutes == 100 && back.OfflineReward.CollectedFull,
                "The offline reward status (learned cap) loads back");
        }

        // ---- a whole hour: OCR gives the lone zero of "4h 0m" as a letter
        {
            TimeSpan t;
            Check(Readers.TryCollectionTime("Collection time: 4h Om", out t) && t == TimeSpan.FromHours(4), "'4h Om' reads as 4h 0m");
            Check(Readers.TryCollectionTime("Collection time: 4h 0m", out t) && t == TimeSpan.FromHours(4), "'4h 0m' reads as 4h 0m");
            Check(Readers.TryCollectionTime("Collection time: 6h 39m", out t) && t == new TimeSpan(6, 39, 0), "'6h 39m' still reads");
            Check(Readers.TryCollectionTime("Collection time: 21m 18s", out t) && t == new TimeSpan(0, 21, 18), "'21m 18s' still reads");
            Check(!Readers.TryCollectionTime("Om", out t) && !Readers.TryCollectionTime("Om ago", out t), "A lone 'Om' without hours is not turned into a time");
        }

        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: only-when-full task tests skipped"); return; }

        // ---- the repainted popup reads as painted
        {
            Frame basePopup = GameFrame("00-launch.png");
            foreach (TimeSpan t in new[] { TimeSpan.FromMinutes(130), TimeSpan.FromHours(4), TimeSpan.FromMinutes(245), TimeSpan.FromMinutes(21.3) })
            {
                OfflineRewardInfo r = Readers.OfflineReward(OfflinePopupAt(basePopup, t), ocr);
                Check(r.CollectionTime.HasValue && Math.Abs((r.CollectionTime.Value - t).TotalSeconds) < 1 && r.Collectable,
                    "Fixture: the repainted popup reads " + OfflineText(t) + " (" + (r.CollectionTime.HasValue ? OfflineText(r.CollectionTime.Value) : "nothing") + "; " + string.Join("; ", r.Notes) + ")");
            }
        }

        // ---- not full yet (2h 10m, below the 4h base cap): read, closed with its X, back when it should be full
        {
            CoreEnv env = OfflineFullEnv(now => TimeSpan.FromMinutes(130));
            DateTime start = env.Sim.Clock.Now;
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && !env.Taps.Contains("OfflineReward.Collect") && env.Taps.Contains("OfflineReward.Close") && env.Sim.State == "02-home.png",
                "Only when full: a 2h 10m reward is not collected, the popup is closed with its X (" + o.Status + ": " + o.Summary + "; " + Join(env.Taps) + ")");
            Check(o.Summary.Contains("Not full yet") && o.Summary.Contains("2h 10m"), "Only when full: the summary says how far it is (" + o.Summary + ")");
            double due = MinutesFrom(o.NextDueUtc, start);
            Check(due > 110 && due < 113, "Only when full: the next look is when it reaches 4h (" + due.ToString("0.0") + " minutes)");
            Check((env.Sim.Clock.Now - start).TotalSeconds < RewardsTask.FullCheckWait.TotalSeconds, "Only when full: a reward below the cap is not watched");
            OfflineRewardStatus st = env.Ctx.Knowledge.OfflineReward;
            Check(st != null && st.CollectionMinutes == 130 && st.CapMinutes == null && st.FullAtUtc.HasValue, "Only when full: the read is published (no cap learned)");
            TasksSafe("Rewards only when full (not full)", env);
        }

        // ---- full: 4h 0m standing still for the whole watch -> collected, the cap is learned
        {
            CoreEnv env = OfflineFullEnv(now => TimeSpan.FromHours(4));
            DateTime start = env.Sim.Clock.Now;
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.Done && Join(env.Taps) == "OfflineReward.Collect > OfflineReward.Close" && env.Sim.State == "02-home.png",
                "Only when full: a reward standing still at 4h is collected, then closed (" + o.Status + ": " + o.Summary + "; " + Join(env.Taps) + ")");
            Check(o.Summary.Contains("full offline reward"), "Only when full: the summary says it was full (" + o.Summary + ")");
            Check((env.Sim.Clock.Now - start).TotalSeconds >= RewardsTask.FullCheckWait.TotalSeconds, "Only when full: it watched the popup for over a minute first");
            OfflineRewardStatus st = env.Ctx.Knowledge.OfflineReward;
            Check(st != null && st.CapMinutes == 240 && st.CollectedFull && st.CollectedUtc.HasValue, "Only when full: the cap (4h) is learned and the full collection noted");
            double due = MinutesFrom(o.NextDueUtc, env.Sim.Clock.Now);
            Check(due > 238 && due < 243, "Only when full: the next look is one cap later (" + due.ToString("0.0") + " minutes)");
            TasksSafe("Rewards only when full (full)", env);
        }

        // ---- at 4h 5m but still counting (research raised the cap): not collected, looked at again in 30 minutes
        {
            DateTime t0 = DateTime.MinValue;
            CoreEnv env = null;
            env = OfflineFullEnv(now => { if (t0 == DateTime.MinValue) t0 = now; return TimeSpan.FromMinutes(245) + (now - t0); });
            DateTime start = env.Sim.Clock.Now;
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && !env.Taps.Contains("OfflineReward.Collect") && env.Sim.State == "02-home.png",
                "Only when full: a reward still counting past 4h is not collected (" + o.Status + ": " + o.Summary + "; " + Join(env.Taps) + ")");
            Check(o.Summary.Contains("still counting"), "Only when full: the summary says it is still counting (" + o.Summary + ")");
            double due = MinutesFrom(o.NextDueUtc, env.Sim.Clock.Now);
            Check(Math.Abs(due - RewardsTask.FullRecheck.TotalMinutes) < 1, "Only when full: still counting is looked at again in 30 minutes (" + due.ToString("0.0") + ")");
            TasksSafe("Rewards only when full (counting)", env);
        }

        // ---- a learned cap of 5h: 4h 30m is not full yet and is not watched; the next look is at 5h
        {
            CoreEnv env = OfflineFullEnv(now => TimeSpan.FromMinutes(270), 300);
            DateTime start = env.Sim.Clock.Now;
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            double due = MinutesFrom(o.NextDueUtc, start);
            Check(o.Status == TaskStatus.NothingToDo && !env.Taps.Contains("OfflineReward.Collect") && due > 30 && due < 33 && (env.Sim.Clock.Now - start).TotalSeconds < 60,
                "Only when full: with a learned 5h cap, 4h 30m waits for 5h without watching (" + o.Summary + ", next in " + due.ToString("0.0") + " min)");
            Check(env.Ctx.Knowledge.OfflineReward.CapMinutes == 300, "Only when full: the learned cap is kept");
        }

        // ---- a learned cap of 4h, but the time keeps counting past it: the cap is forgotten (research raised it)
        {
            DateTime t0 = DateTime.MinValue;
            CoreEnv env = OfflineFullEnv(now => { if (t0 == DateTime.MinValue) t0 = now; return TimeSpan.FromMinutes(242) + (now - t0); }, 240);
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && !env.Taps.Contains("OfflineReward.Collect") && env.Ctx.Knowledge.OfflineReward.CapMinutes == null,
                "Only when full: a reward counting past the learned cap is not collected and the cap is forgotten (" + o.Summary + ")");
        }

        // ---- a learned cap of 4h 48m, reached and standing still: collected
        {
            CoreEnv env = OfflineFullEnv(now => TimeSpan.FromMinutes(288), 288);
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.Done && env.Taps.Contains("OfflineReward.Collect") && env.Ctx.Knowledge.OfflineReward.CapMinutes == 288,
                "Only when full: at the learned cap (4h 48m) and standing still it is collected (" + o.Summary + ")");
        }

        // ---- from Home: the hammer opens the popup; not full -> closed again
        {
            CoreEnv env = OfflineFullEnv(now => TimeSpan.FromMinutes(30));
            env.Sim.State = "02-home.png";
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && Join(env.Taps) == "Home.OfflineHammer > OfflineReward.Close" && env.Sim.State == "02-home.png",
                "Only when full: from Home the hammer opens the popup, which is closed again (" + Join(env.Taps) + ")");
        }

        // ---- already collected (grey button): nothing pressed
        {
            CoreSim sim = OfflineSim(now => TimeSpan.FromHours(4));
            sim.Link("02-home.png", Catalog.Home.OfflineHammer, "01-home.png");
            sim.State = "02-home.png";
            CoreEnv env = NewCore(sim, false, s => s.Rewards.OnlyWhenFull = true);
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && !env.Taps.Contains("OfflineReward.Collect") && env.Sim.State == "02-home.png" && o.NextDueUtc.HasValue,
                "Only when full: a grey Collect button is not pressed (" + o.Summary + ")");
        }

        // ---- other walks past the start-up popup never collect it in this mode
        {
            CoreEnv env = OfflineFullEnv(now => TimeSpan.FromHours(4));
            NavResult nav = TaskHelpers.GoTo(env.Ctx, "eggs", ScreenId.Home);
            Check(nav.Arrived && !nav.OfflineRewardCollected && !env.Taps.Contains("OfflineReward.Collect") && env.Taps.Contains("OfflineReward.Close"),
                "Only when full: another task's walk to Home closes the popup without collecting it (" + Join(env.Taps) + ")");
        }

        // ---- dry run: nothing sent
        {
            CoreSim sim = OfflineSim(now => TimeSpan.FromHours(4));
            CoreEnv env = NewCore(sim, true, s => s.Rewards.OnlyWhenFull = true);
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(env.Sim.Inputs.Count == 0 && o.Status != TaskStatus.Done, "Only when full: a dry run sends nothing (" + o.Status + ": " + o.Summary + ")");
        }

        // ---- Stop during the watch: nothing collected
        {
            CoreEnv env = OfflineFullEnv(now => TimeSpan.FromHours(4));
            int asked = 0;
            env.Ctx.ShouldContinue = () => ++asked < 3;
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(!env.Taps.Contains("OfflineReward.Collect") && o.Status != TaskStatus.Done, "Only when full: Stop during the watch collects nothing (" + o.Status + ": " + o.Summary + ")");
        }
    }
}
