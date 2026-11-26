using System;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Tasks;

// The owner, 2026-11-05: "If a timer ends at noon, can we randomize the time between it finishing and progressing the next task? Could be a
// setting any user can tweak." Settings > Rounds: a random wait between RandomDelayMinMinutes and RandomDelayMaxMinutes after every
// deadline a task names, drawn once per deadline and saved with it.
public static partial class Tests
{
    [TestGroup("SchedulerRandomWait")]
    static void SchedulerRandomWaitTests()
    {
        var clock = new ManualClock(EnStart);
        DateTime noon = clock.Now.AddHours(2);

        // settings: clamps and order
        var r = new RoundOptions { RandomDelayMinMinutes = -3, RandomDelayMaxMinutes = 500 };
        r.Normalize();
        Check(r.RandomDelayMinMinutes == 0 && r.RandomDelayMaxMinutes == RoundOptions.RandomDelayLimitMinutes, "The random wait is clamped to 0.." + RoundOptions.RandomDelayLimitMinutes + " minutes");
        r = new RoundOptions { RandomDelayMinMinutes = 8, RandomDelayMaxMinutes = 3 };
        r.Normalize();
        Check(r.RandomDelayMinMinutes == 8 && r.RandomDelayMaxMinutes == 8, "A maximum below the minimum is raised to it");
        Check(new AutomationSettings().Rounds.RandomDelayMaxMinutes == 0, "Off by default (0 and 0)");

        // off: the timer as named
        var off = new AutomationSettings();
        var s0 = EnScheduler(clock, "rw-off", new EnTask("eggs"));
        s0.Apply("eggs", TaskOutcome.Done("hatched", noon), clock.Now, off, false);
        Equal(noon, s0.Peek("eggs").NextDue.Value, "Off: the task runs when its timer ends");

        // on, 1..5 minutes: the draw decides where in the range
        var on = new AutomationSettings();
        on.Rounds.RandomDelayMinMinutes = 1; on.Rounds.RandomDelayMaxMinutes = 5;
        foreach (var c in new[] { Tuple.Create(0.0, 60), Tuple.Create(0.5, 180), Tuple.Create(0.999999, 300) })
        {
            var s = EnScheduler(clock, "rw-on", new EnTask("eggs"));
            double draw = c.Item1;
            s.NextRandom = () => draw;
            s.Apply("eggs", TaskOutcome.Done("hatched", noon), clock.Now, on, false);
            Equal(noon.AddSeconds(c.Item2), s.Peek("eggs").NextDue.Value, "1..5 minutes, draw " + draw + ": the task runs " + c.Item2 + " s after its timer");
            Check(s.Peek("eggs").RandomWait == TimeSpan.FromSeconds(c.Item2), "...and the slot remembers the wait (" + s.Peek("eggs").RandomWait + ")");
        }

        // a real random source stays inside the range, and is not the same every time
        {
            var s = EnScheduler(clock, "rw-real", new EnTask("eggs"));
            var waits = Enumerable.Range(0, 60).Select(i => { s.Apply("eggs", TaskOutcome.Done("hatched", noon), clock.Now, on, false); return (s.Peek("eggs").NextDue.Value - noon).TotalSeconds; }).ToList();
            Check(waits.All(w => w >= 60 && w <= 300), "Every wait lies between 1 and 5 minutes (" + waits.Min() + ".." + waits.Max() + " s)");
            Check(waits.Distinct().Count() > 10, "...and they differ (" + waits.Distinct().Count() + " different values in 60)");
        }

        // NothingToDo with a named deadline (a forge upgrade timer) gets it too; a plain recheck and failure back-offs do not
        {
            var s = EnScheduler(clock, "rw-kinds", new EnTask("forgeUpgrade"), new EnTask("research"), new EnTask("clan"));
            s.NextRandom = () => 0.5;
            s.Apply("forgeUpgrade", TaskOutcome.Nothing("upgrading", noon), clock.Now, on, false);
            Equal(noon.AddMinutes(3), s.Peek("forgeUpgrade").NextDue.Value, "A timer reported with NothingToDo gets the random wait");
            s.Apply("research", TaskOutcome.Fail("could not read"), clock.Now, on, false);
            Equal(clock.Now.AddMinutes(5), s.Peek("research").NextDue.Value, "A failure back-off is not delayed");
            s.Apply("clan", TaskOutcome.Done("scanned"), clock.Now, on, false);
            Equal(clock.Now.AddMinutes(on.Rounds.RecheckMinutes), s.Peek("clan").NextDue.Value, "The plain recheck (no deadline named) is not delayed");
        }

        // saved with the deadline: a restart does not draw again
        {
            string path = Path.Combine(scratch, "rw-persist-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
            var p1 = new Scheduler(clock, new StateStore(path));
            p1.SetTasks(new ITask[] { new EnTask("eggs") });
            p1.NextRandom = () => 0.25;
            p1.Apply("eggs", TaskOutcome.Done("hatched", noon), clock.Now, on, false);
            p1.Persist();
            var p2 = new Scheduler(clock, new StateStore(path));
            p2.SetTasks(new ITask[] { new EnTask("eggs") });
            Equal(noon.AddMinutes(2), p2.Peek("eggs").NextDue.Value, "After a restart the task still runs at the same randomised time");
        }

        // the daily reset is a timer too
        {
            var s = EnScheduler(clock, "rw-reset", new EnTask("dungeons"), new EnTask("pvp"));
            s.NextRandom = () => 0.5;
            DateTime before = new DateTime(2026, 11, 5, 23, 50, 0, DateTimeKind.Utc), after = new DateTime(2026, 11, 6, 0, 0, 30, DateTimeKind.Utc);
            s.ApplyDailyReset(before, on);
            Check(s.ApplyDailyReset(after, on), "The reset is applied");
            DateTime due = new DateTime(2026, 11, 6, 0, 0, 0, DateTimeKind.Utc) + BattleSupport.ResetGrace;
            Equal(due.AddMinutes(3), s.Peek("dungeons").NextDue.Value, "After the daily reset dungeons wait the random time too");
            Equal(due.AddMinutes(3), s.Peek("pvp").NextDue.Value, "...and so does PvP");
            var s2 = EnScheduler(clock, "rw-reset-off", new EnTask("dungeons"));
            s2.ApplyDailyReset(before, off); s2.ApplyDailyReset(after, off);
            Equal(due, s2.Peek("dungeons").NextDue.Value, "Off: the reset tasks are due right after the grace");
        }

        // Run now is never delayed
        {
            var s = EnScheduler(clock, "rw-force", new EnTask("eggs"));
            s.NextRandom = () => 0.5;
            s.Apply("eggs", TaskOutcome.Done("hatched", noon), clock.Now, on, false);
            s.RunNow("eggs", clock.Now);
            Check(s.DueTasks(clock.Now, on, true, TimeSpan.Zero).Any(t => t.Id == "eggs"), "Run now makes the task due at once, whatever the random wait");
        }
    }
}
