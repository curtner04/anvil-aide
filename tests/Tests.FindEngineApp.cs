using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Remote;
using AnvilAide.Tasks;

// Wave 4 review of the Engine <-> App/Remote seam (branch wave4/find-engine-app).
// Tests prefixed "Fea" are expected-behaviour checks: those that FAIL document a defect (see the findings report); those that pass pin verified behaviour.
public static partial class Tests
{
    static int FeaFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    [TestGroup("FindEngineApp")]
    static void FindEngineAppTests()
    {
        // ---- F1: switching a task off while a round is running must stop that task from starting later in the same round
        using (var rig = new EnRig())
        {
            var holder = new EngineHost[1];
            rig.Add("eggs", c =>
            {
                // what the phone's setTaskEnabled (or the dashboard switch) does while the round is under way
                holder[0].Execute("setTaskEnabled", new Dictionary<string, object> { { "task", "pvp" }, { "enabled", false } });
                return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(2));
            });
            rig.Add("pvp");
            holder[0] = rig.Create();
            EnExec(rig, "start");
            rig.Pump(3);
            Equal(1, EnCount(rig, "eggs"), "FEA1 the first task ran");
            Equal(0, EnCount(rig, "pvp"), "FEA1 a task switched off during the round does not start afterwards");
        }

        // ---- F2: switching a spending option off during a round must reach the next task (IDesktopHost: 'take effect at the next task')
        using (var rig = new EnRig())
        {
            rig.Settings.Automation.Pvp.AutoFight = true;
            var holder = new EngineHost[1];
            bool? optionSeen = null, guardSeen = null;
            rig.Add("eggs", c =>
            {
                Settings s = holder[0].GetSettings();
                s.Automation.Pvp.AutoFight = false;
                holder[0].SaveSettings(s);
                return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(2));
            });
            rig.Add("pvp", c =>
            {
                optionSeen = c.Settings.Pvp.AutoFight;
                guardSeen = c.Input.IsGuardEnabled("pvp-fight");
                return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(2));
            });
            holder[0] = rig.Create();
            EnExec(rig, "start");
            rig.Pump(3);
            Check(optionSeen == false, "FEA2 the PvP task sees Auto fight switched off in the same round (saw " + optionSeen + ")");
            Check(guardSeen == false, "FEA2 SafeInput's pvp-fight guard is off for the next task (guard enabled: " + guardSeen + ")");
        }

        // ---- F3: the phone port saved on the Phone page applies when phone access is next turned on (not only after a restart)
        {
            int first = FeaFreePort(), second = FeaFreePort();
            using (var rig = new EnRig())
            {
                rig.RemoteOptions = new RemoteOptions { Enabled = false, BindAddress = "127.0.0.1", Port = first };
                EngineHost host = rig.Create();
                RemoteOptions saved = RemoteOptions.Load();          // PhonePage.SavePort while access is off
                saved.Port = second; saved.BindAddress = "127.0.0.1"; saved.Save();
                host.Remote.SetPort(second);                         // PhonePage.SavePort tells the service while it is not running
                bool started = host.Remote.Start();                  // PhonePage.SetEnabled(true)
                Check(started, "FEA3 phone access starts");
                Equal(second, host.Remote.Port, "FEA3 it listens on the port that was saved (not the one captured at engine start)");
                host.Remote.Stop();
            }
        }

        // ---- F4: the dashboard / phone switch for Dungeons: 'on' must be reflected by the task row
        using (var rig = new EnRig())
        {
            foreach (string id in DungeonIds.All) rig.Settings.Automation.Dungeons.Modes[id] = DungeonModes.Off;
            var host = new EngineHost(rig.Settings, new EngineServices
            {
                Clock = rig.Clock, Instance = rig.Controller, Link = rig.Link, Tasks = null, NotifyTransport = rig.Transport,
                StartThread = false, StartRemote = false, RemoteOptions = new RemoteOptions { Enabled = false }, Version = "9.9.9"
            });
            try
            {
                CommandResult r = host.Execute("setTaskEnabled", new Dictionary<string, object> { { "task", "dungeons" }, { "enabled", true } });
                RemoteTask row = host.GetStatus().Tasks.First(t => t.Id == "dungeons");
                Check(!r.Ok || row.Enabled, "FEA4 switching Dungeons on is either refused or shows as on (command ok=" + r.Ok + ", row enabled=" + row.Enabled + ")");
            }
            finally { host.Dispose(); }
        }

        // ---- verified: every real task's switch round-trips through the settings the pages edit
        using (var rig = new EnRig())
        {
            var host = new EngineHost(rig.Settings, new EngineServices
            {
                Clock = rig.Clock, Instance = rig.Controller, Link = rig.Link, Tasks = null, NotifyTransport = rig.Transport,
                StartThread = false, StartRemote = false, RemoteOptions = new RemoteOptions { Enabled = false }, Version = "9.9.9"
            });
            try
            {
                // Taught routines (0.6.0) run only from the Teach tab: no switch, and no row on the Dashboard or the phone.
                CommandResult taught = host.Execute("setTaskEnabled", new Dictionary<string, object> { { "task", TaskIds.Taught }, { "enabled", true } });
                Check(!taught.Ok && host.GetStatus().Tasks.All(t => t.Id != TaskIds.Taught), "FEA5 taught routines cannot be switched on and have no status row");
                foreach (string id in TaskIds.Priority.Where(t => t != TaskIds.Taught))
                {
                    foreach (bool on in new[] { true, false, true })
                    {
                        if (id == TaskIds.Dungeons && on)
                        {
                            Settings s = host.GetSettings();
                            s.Automation.Dungeons.Modes[DungeonIds.HammerThief] = DungeonModes.Sweep;
                            host.SaveSettings(s);
                        }
                        CommandResult r = host.Execute("setTaskEnabled", new Dictionary<string, object> { { "task", id }, { "enabled", on } });
                        RemoteTask row = host.GetStatus().Tasks.First(t => t.Id == id);
                        Check(r.Ok && row.Enabled == on, "FEA5 setTaskEnabled(" + id + ", " + on + ") shows as " + row.Enabled);
                    }
                }
            }
            finally { host.Dispose(); }
        }
    }

    [TestGroup("FindEngineAppSurvey")]
    static void FindEngineAppSurveyTests()
    {
        // ---- F5: "I'm playing" (Pause) cancels the round token; a tree survey must stop scrolling soon after, not run to the bottom of the tree
        {
            ResearchWorld w = NewResearchWorld(RootIdle(), RootForgeTimer());
            CoreEnv env = NewResearchEnv(w, false, null, false, false);   // no stored map: the task surveys first
            var cts = new System.Threading.CancellationTokenSource();
            env.Ctx.Cancel = cts.Token;
            Action<int> baseSleep = env.Ctx.Sleep;
            int swipesAtCancel = -1;
            env.Ctx.Sleep = ms =>
            {
                if (baseSleep != null) baseSleep(ms);
                int swipes = env.Input.Intended.Count(i => i.Kind == "swipe");
                if (swipes >= 3 && !cts.IsCancellationRequested) { swipesAtCancel = swipes; cts.Cancel(); }
            };
            var plugBefore = AnvilAide.Game.Readers.TechPanelLevelReader;
            try { new ResearchTask().Run(env.Ctx); }
            finally { AnvilAide.Game.Readers.TechPanelLevelReader = plugBefore; }   // ResearchTask plugs the label reader for good; other tests expect the default
            int total = env.Input.Intended.Count(i => i.Kind == "swipe");
            Check(swipesAtCancel > 0, "FEA6 the survey scrolled far enough to cancel (" + swipesAtCancel + " swipes)");
            Check(total <= swipesAtCancel + 3, "FEA6 after the cancel (pause) the survey stops scrolling within a few steps (" + (total - swipesAtCancel) + " more swipes after the cancel)");
        }
    }
}
