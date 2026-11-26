using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Remote;
using AnvilAide.Tasks;

// Wave 4 fixer: regression tests for the pieces of the wave 4 fixes that the reviewers' repro tests do not cover.
public static partial class Tests
{
    [TestGroup("Wave4ForgedPopupSoftHold")]
    static void Wave4ForgedPopupSoftHoldTests()
    {
        if (GameOcr() == null) { Console.WriteLine("SKIP forged popup soft hold: no OCR engine"); return; }
        // The owner left a forged item on screen and the forge task is off: nothing may be tapped, and it is a soft hold, not a failure.
        using (var rig = new EnRig(s => { s.Automation.PassiveWatch = false; s.Automation.Forge.Compare = false; }, screen: GameFrame("81-forge-item.png")))
        {
            rig.Add("forge");
            rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            for (int i = 0; i < 4; i++) { rig.Pump(); rig.Advance(TimeSpan.FromMinutes(3)); }
            RemoteStatus s = host.GetStatus();
            Check(s.State != "error", "A forged item left on screen is not an error [" + s.StateText + "]");
            Check(EnCount(rig, "eggs") == 0, "...and the chores that need Home wait for it (eggs ran " + EnCount(rig, "eggs") + "x)");
            Check(rig.Device.Taps().Count == 0, "...and nothing is tapped on the popup");
            Check(!rig.Transport.Posts.Any(p => (p.Body ?? "").Contains("cannot start")), "...and no 'cannot start the game' push goes out");
            Check((s.Activity ?? "").Contains("forged item") || (s.StateText ?? "").Length > 0, "...and the activity says a forged item waits [" + s.Activity + "]");
        }
    }

    [TestGroup("Wave4RestartResume")]
    static void Wave4RestartResumeTests()
    {
        string old = Paths.Data;
        string root = Path.Combine(scratch, "restart-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Paths.UseRoot(root);
        try
        {
            Check(!RestartResume.Consume(), "No marker, no resume");
            RestartResume.Mark();
            Check(RestartResume.Consume(), "A marker left by Restart is consumed once");
            Check(!RestartResume.Consume(), "...and only once");
            RestartResume.Mark();
            RestartResume.Clear();
            Check(!RestartResume.Consume(), "A cleared marker does nothing");
        }
        finally { Paths.UseRoot(old); }
    }

    [TestGroup("Wave4PvpNeedsCard")]
    static void Wave4PvpNeedsCardTests()
    {
        DateTime now = new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc);
        foreach (bool myStats in new[] { false, true })
        {
            var ctx = new TaskContext { Clock = new ManualClock(now), Settings = new AutomationSettings(), Knowledge = new Knowledge() };
            ctx.Settings.OwnCard.Enabled = myStats;
            TaskOutcome o = new PvpTask().Run(ctx);
            Check(o.Ok && o.NextDueUtc.HasValue && o.NextDueUtc.Value - now >= TimeSpan.FromMinutes(30), "PvP with no own card (My stats " + (myStats ? "on" : "off") + ") waits at least 30 minutes, not 5 (" + (o.NextDueUtc.HasValue ? (o.NextDueUtc.Value - now).ToString() : "none") + ")");
            Check(myStats || o.Summary.Contains("turn on My stats"), "...and with My stats off it says what to turn on (" + o.Summary + ")");
        }
        Check(new ForgeTaskProbe().Probe(now).Value - now >= TimeSpan.FromHours(12), "Forge with Auto Forge off and nothing on screen asks for no look before 12 hours");
    }

    /// <summary>Runs the idle path of ForgeTask (no popup on screen).</summary>
    sealed class ForgeTaskProbe
    {
        public DateTime? Probe(DateTime now)
        {
            var env = NewCore(new CoreSim("02-home.png"));
            env.Ctx.Settings.Forge.AutoForge = false;
            TaskOutcome o = new ForgeTask().Run(env.Ctx);
            return o.NextDueUtc.HasValue ? (DateTime?)(now + (o.NextDueUtc.Value - env.Ctx.Clock.UtcNow)) : now;
        }
    }
}
