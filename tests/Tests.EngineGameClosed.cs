using System;
using System.Linq;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The game closed and BlueStacks showed its own home screen (live 2026-11-05 20:45-20:58, research\captures\w5-bluestacks-launcher.png).
// The owner: "If this ever happens just click Forge Master to reopen." The passive watch now asks for a round, and the round opens the game
// (the launch intent, as tapping its icon does) - only when BlueStacks' launcher has the focus, never during "I'm playing".
public static partial class Tests
{
    const string GcFocus = "dumpsys window | grep mCurrentFocus";
    const string GcLauncher = "  mCurrentFocus=Window{e2b1654 u0 com.uncube.launcher3/com.bluestacks.launcher.activity.HomeActivity}";
    const string GcOther = "  mCurrentFocus=Window{1a2b3c4 u0 com.example.warriors/com.unity3d.player.UnityPlayerActivity}";
    const string GcGame = "  mCurrentFocus=Window{3f03ff6 u0 com.hariwn.legendofcivilizations/com.unity3d.player.UnityPlayerActivity}";

    static int GcLaunches(EnRig rig) { return rig.Device.Inputs.Count(l => l == "launch"); }

    /// <summary>The game closes: the device shows the launcher, and the foreground app is <paramref name="focus"/>.</summary>
    static void GcClose(EnRig rig, Frame launcher, string focus)
    {
        rig.Device.SetFrame(launcher);
        rig.Device.GameForeground = false;
        rig.Device.ShellReplies[GcFocus] = focus;
    }

    /// <summary>Passive looks over <paramref name="seconds"/> (one every 4 s), as the idle engine makes them.</summary>
    static void GcIdle(EnRig rig, int seconds)
    {
        for (int t = 0; t < seconds; t += 4) { rig.Clock.Advance(TimeSpan.FromSeconds(4)); rig.Host.Iterate(); }
    }

    static bool GcLogged(EnRig rig, long after, string text) { return rig.Host.GetLog(after).Entries.Any(e => e.Message.Contains(text)); }

    [TestGroup("EngineGameClosed")]
    static void EngineGameClosedTests()
    {
        Frame home = Capture("02-home.png"), launcher = Capture("w5-bluestacks-launcher.png");
        Check(new ScreenClassifier(null).Classify(launcher).Id == ScreenId.Landscape, "The live BlueStacks home screen (1920x1080) is Landscape");
        Check(SafeInput.IsLauncherApp("com.bluestacks.launcher") && SafeInput.IsLauncherApp("com.google.android.apps.nexuslauncher") && SafeInput.IsLauncherApp("com.example.home.launcher")
            && !SafeInput.IsLauncherApp("com.gamelauncher.app") && !SafeInput.IsLauncherApp("com.launcherpro.tools") && !SafeInput.IsLauncherApp("com.example.launchertheme"),
            "Known home screens and packages ending in .launcher count; an app that merely has 'launcher' in its name does not (it would be covered)");
        Check(SafeInput.IsLauncherApp("com.uncube.launcher3") && SafeInput.IsLauncherApp("com.android.launcher3") && !SafeInput.IsLauncherApp("com.hariwn.legendofcivilizations")
            && !SafeInput.IsLauncherApp("com.android.vending") && !SafeInput.IsLauncherApp(null), "BlueStacks' and Android's launchers are launchers; the game and the Play Store are not");

        Func<EnRig> newRig = () =>
        {
            var rig = new EnRig(s => { s.Automation.PassiveWatch = true; s.Automation.Rewards.CollectOffline = false; s.Automation.Notify.OnAttention = true; }, screen: home);
            rig.Add("eggs", c => TaskOutcome.Done("checked", c.Clock.UtcNow.AddHours(3)));
            rig.Create();
            // a launch brings the game back on Home
            rig.Device.OnInput = line => { if (line == "launch") { rig.Device.SetFrame(home); rig.Device.GameForeground = true; rig.Device.ShellReplies[GcFocus] = GcGame; } };
            EnExec(rig, "start");
            rig.Pump();   // the start round, on Home
            return rig;
        };

        // ---- the launcher stays: one reopen through a round, which then reaches Home
        using (var rig = newRig())
        {
            Check(GcLaunches(rig) == 0, "Nothing is launched while the game is up");
            long mark = rig.Host.GetLog(0).LastId;
            int roundsBefore = rig.Host.RoundsRun;
            GcClose(rig, launcher, GcLauncher);
            rig.Clock.Advance(TimeSpan.FromSeconds(4)); rig.Host.Iterate();   // first look: not yet
            Check(GcLaunches(rig) == 0, "One look at the launcher is not enough (a passing frame is not a closed game)");
            GcIdle(rig, 16);
            Check(GcLaunches(rig) == 1, "Seen for 10 s or more, the game is opened again (launches " + GcLaunches(rig) + ")");
            Check(rig.Host.RoundsRun > roundsBefore, "...in a round (rounds " + roundsBefore + " -> " + rig.Host.RoundsRun + "), which reaches Home");
            Check(GcLogged(rig, mark, "The game closed: BlueStacks shows its home screen. Opening Forge Master again."), "The log says why the game was opened");
            Check(rig.Device.Taps().Count == 0, "No tap: the game is opened with its launch intent");
            GcIdle(rig, 60);
            Check(GcLaunches(rig) == 1, "Back on Home, nothing more is launched");
        }

        // ---- another app in front (a second game in the same instance): never opened over it
        using (var rig = newRig())
        {
            long mark = rig.Host.GetLog(0).LastId;
            GcClose(rig, launcher, GcOther);
            GcIdle(rig, 120);
            Check(GcLaunches(rig) == 0, "Another app in front: Forge Master is not opened over it");
            Check(rig.Host.GetLog(mark).Entries.Count(e => e.Message.Contains("another app (com.example.warriors)")) == 1, "...and the log says so once");
        }

        // ---- "I'm playing": never opened (opening the game here can sign the phone out)
        using (var rig = newRig())
        {
            EnExec(rig, "pause", "minutes", 30);
            GcClose(rig, launcher, GcLauncher);
            GcIdle(rig, 120);
            Check(GcLaunches(rig) == 0, "During I'm playing the game is not opened");
        }

        // ---- the game keeps closing: one reopen per 5 minutes, three within an hour, then Attention; Resume gives a fresh count.
        // (The reopen round runs on the engine pass after the one that saw the launcher, so each wait includes one more pass.)
        using (var rig = newRig())
        {
            GcClose(rig, launcher, GcLauncher);
            GcIdle(rig, 20);
            Check(GcLaunches(rig) == 1, "Close 1: opened again (launches " + GcLaunches(rig) + ")");
            GcClose(rig, launcher, GcLauncher);
            GcIdle(rig, 60);
            Check(GcLaunches(rig) == 1, "Closed again at once: no second launch within 5 minutes (launches " + GcLaunches(rig) + ")");
            GcIdle(rig, 300);
            Check(GcLaunches(rig) == 2, "Still closed after 5 minutes: opened a second time (launches " + GcLaunches(rig) + ")");
            GcClose(rig, launcher, GcLauncher);
            GcIdle(rig, 320);
            Check(GcLaunches(rig) == 3, "Close 3 within the hour: opened a third time (launches " + GcLaunches(rig) + ")");
            GcClose(rig, launcher, GcLauncher);
            GcIdle(rig, 400);
            Check(GcLaunches(rig) == 3, "A fourth close within the hour is not reopened (launches " + GcLaunches(rig) + ")");
            string att = rig.Host.GetStatus().Attention;
            Check(att != null && att.Contains("keeps closing"), "...the banner says the game keeps closing [" + att + "]");
            rig.Host.Notifier.Flush();
            Check(rig.Transport.Posts.Count(p => (p.Body != null && p.Body.Contains("keeps closing")) || (p.Headers != null && p.Headers.Values.Any(v => v != null && v.Contains("keeps closing")))) == 1,
                "...and one push says so (" + rig.Transport.Posts.Count + " posts: " + string.Join(" | ", rig.Transport.Posts.Select(p => p.Body)) + ")");
            EnExec(rig, "resume");
            GcIdle(rig, 20);
            Check(GcLaunches(rig) == 4, "After Resume the game is opened again (launches " + GcLaunches(rig) + ")");
            string after = rig.Host.GetStatus().Attention;
            Check(after == null || !after.Contains("keeps closing"), "...and the banner is gone [" + after + "]");
        }

        // ---- review: the read-only adb allowlist lets the focus read through (the real connection refuses every other shell command)
        Check(AdbDevice.IsObservationCommand("dumpsys window | grep mCurrentFocus"), "The focus read is on the read-only allowlist");

        // ---- review: states in which the game is never opened
        using (var rig = newRig())
        {
            EnExec(rig, "stop");
            GcClose(rig, launcher, GcLauncher);
            GcIdle(rig, 120);
            Check(GcLaunches(rig) == 0, "With the engine stopped the game is not opened");
        }
        using (var rig = newRig())
        {
            rig.Controller.IsOpenNow = false;   // BlueStacks closed (between rounds on purpose, or by hand)
            GcClose(rig, launcher, GcLauncher);
            GcIdle(rig, 120);
            Check(GcLaunches(rig) == 0 && !rig.Controller.Calls.Contains("open"), "With the instance closed nothing is launched and BlueStacks is not started for it (calls: " + string.Join(",", rig.Controller.Calls) + ")");
        }
        using (var rig = newRig())
        {
            GcClose(rig, launcher, GcGame);   // a wide frame while the game's own package is in front: an ad, not a closed game
            GcIdle(rig, 120);
            Check(GcLaunches(rig) == 0, "A wide in-game frame (the game itself in front) is not a closed game");
        }
        foreach (string focus in new[] { "  mCurrentFocus=Window{9d8e7f6 u0 com.android.vending/com.google.android.finsky.activities.MainActivity}", "  mCurrentFocus=null", "", "  mCurrentFocus=Window{5a6b7c8 u0 Application Error: com.hariwn.legendofcivilizations}" })
            using (var rig = newRig())
            {
                GcClose(rig, launcher, focus);
                GcIdle(rig, 120);
                Check(GcLaunches(rig) == 0, "Not opened over [" + focus.Trim() + "] (the Play Store, no focus, a system dialog)");
            }
        // a signed-in-elsewhere hold (a round met the blocker), then the game vanishes: never opened over the hold
        using (var rig = new EnRig(s => { s.Automation.PassiveWatch = true; s.Automation.Rewards.CollectOffline = false; }, screen: home))
        {
            bool kicked = false;
            rig.Add("eggs", c => kicked ? new TaskOutcome { Status = TaskStatus.Attention, Blocker = Blocker.LoggedInElsewhere, Attention = "The game is signed in on another device.", Summary = "signed in elsewhere", StopRound = true } : TaskOutcome.Done("checked", c.Clock.UtcNow.AddHours(3)));
            rig.Create();
            rig.Device.OnInput = line => { if (line == "launch") { rig.Device.SetFrame(home); rig.Device.GameForeground = true; rig.Device.ShellReplies[GcFocus] = GcGame; } };
            EnExec(rig, "start");
            rig.Pump();
            kicked = true;
            EnExec(rig, "runNow", "task", "eggs");
            rig.Pump();
            Check(rig.Host.GetStatus().Attention != null && rig.Host.GetStatus().Attention.Contains("another device"), "The round met the hold");
            GcClose(rig, launcher, GcLauncher);
            GcIdle(rig, 120);
            Check(GcLaunches(rig) == 0, "During the signed-in-elsewhere hold the game is not opened");
            EnExec(rig, "resume");
            GcIdle(rig, 20);
            Check(GcLaunches(rig) == 1, "After Resume it is opened (launches " + GcLaunches(rig) + ")");
        }
        // The passive look itself sees the kick (no round needed) and holds before the game can vanish and be opened over it.
        if (GameOcr() != null)
        {
            using (var rig = newRig())
            {
                rig.Device.SetFrame(DarkDialog("You are logged in on", "another device."));
                GcIdle(rig, 8);
                Check(rig.Host.GetStatus().Attention != null && rig.Host.GetStatus().Attention.Contains("another device"), "A passive look at the signed-in-elsewhere screen holds the engine");
                GcClose(rig, launcher, GcLauncher);
                GcIdle(rig, 120);
                Check(GcLaunches(rig) == 0 && rig.Device.Taps().Count == 0, "...and the game that vanishes afterwards is not opened over it, nothing is tapped");
                Check(rig.Transport.Posts.Count(p => p.Headers != null && p.Headers.ContainsKey("Title") && p.Headers["Title"] == "Signed in on another device") <= 1, "...with a single push");
            }
        }
        else Console.WriteLine("SKIP passive signed-in-elsewhere check: no OCR engine");

        // ---- review: the focus read fails (a DeviceException): no launch, no wedge, and the game is opened once the read works again
        using (var rig = newRig())
        {
            bool broken = true;
            rig.Device.OnInput = line =>
            {
                if (line == "launch") { rig.Device.SetFrame(home); rig.Device.GameForeground = true; rig.Device.ShellReplies[GcFocus] = GcGame; }
                if (broken && line == FakeDevice.ForegroundReadLine) throw new DeviceException("adb offline");
            };
            GcClose(rig, launcher, GcLauncher);
            GcIdle(rig, 90);
            Check(GcLaunches(rig) == 0, "When the focus cannot be read nothing is opened");
            Check(rig.Host.GetStatus().State != "error", "...and the engine did not wedge (" + rig.Host.GetStatus().State + ")");
            broken = false;
            GcIdle(rig, 90);
            Check(GcLaunches(rig) == 1, "...and once the read works the game is opened (launches " + GcLaunches(rig) + ")");
        }

        // ---- review: the person moves on between the watch's look and the round: another game started from the home screen, Pause, Stop, BlueStacks closed
        Action<string, Action<EnRig>> raceCase = (label, change) =>
        {
            using (var rig = newRig())
            {
                int shells = 0;
                rig.Device.OnInput = line =>
                {
                    if (line == "launch") { rig.Device.SetFrame(home); rig.Device.GameForeground = true; rig.Device.ShellReplies[GcFocus] = GcGame; }
                    if (line == FakeDevice.ForegroundReadLine && ++shells == 2) change(rig);   // the watch's own read was the first; the next read comes in the round
                };
                GcClose(rig, launcher, GcLauncher);
                GcIdle(rig, 15);
                Check(GcLaunches(rig) == 0, label + ": not launched (launches " + GcLaunches(rig) + ")");
                GcIdle(rig, 400);
                Check(GcLaunches(rig) == 0, label + ": not launched later either (launches " + GcLaunches(rig) + ")");
                RemoteStatus st = rig.Host.GetStatus();
                Check(st.State != "error" && (st.Attention == null || !st.Attention.Contains("cannot")), label + ": no error state or alarm (" + st.State + ", " + st.Attention + ")");
            }
        };
        raceCase("Another game started from the home screen right after the look", rig => { rig.Device.ShellReplies[GcFocus] = GcOther; });
        using (var rig = newRig())
        {
            // "I'm playing" arrives while the request is pending; the pause ends 60 s later and the owner has meanwhile started the other game
            int shells = 0;
            rig.Device.OnInput = line =>
            {
                if (line == "launch") { rig.Device.SetFrame(home); rig.Device.GameForeground = true; rig.Device.ShellReplies[GcFocus] = GcGame; }
                if (line == FakeDevice.ForegroundReadLine && ++shells == 1) { EnExec(rig, "pause", "minutes", 1); }
            };
            GcClose(rig, launcher, GcLauncher);
            GcIdle(rig, 20);
            rig.Device.ShellReplies[GcFocus] = GcOther;   // the other game is in front, as a wide frame
            GcIdle(rig, 300);
            Check(GcLaunches(rig) == 0, "A request that was pending when 'I'm playing' came does not open the game over another app when the pause ends (launches " + GcLaunches(rig) + ")");
        }
        using (var rig = newRig())
        {
            int shells = 0;
            rig.Device.OnInput = line =>
            {
                if (line == "launch") { rig.Device.SetFrame(home); rig.Device.GameForeground = true; rig.Device.ShellReplies[GcFocus] = GcGame; }
                if (line == FakeDevice.ForegroundReadLine && ++shells == 1) { EnExec(rig, "stop"); }
            };
            GcClose(rig, launcher, GcLauncher);
            GcIdle(rig, 60);
            Check(GcLaunches(rig) == 0, "Stop while the request is pending: the game is not opened (launches " + GcLaunches(rig) + ")");
        }

        // ---- review: a dry run sends nothing, so it must neither pretend the game keeps closing nor push
        using (var rig = new EnRig(s => { s.Automation.PassiveWatch = true; s.Automation.Rewards.CollectOffline = false; s.Automation.DryRun = true; s.Automation.Notify.OnAttention = true; }, screen: home))
        {
            rig.Add("eggs", c => TaskOutcome.Done("checked", c.Clock.UtcNow.AddHours(3)));
            rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            long mark = rig.Host.GetLog(0).LastId;
            GcClose(rig, launcher, GcLauncher);
            GcIdle(rig, 1500);
            string att = rig.Host.GetStatus().Attention;
            Check(GcLaunches(rig) == 0 && (att == null || !att.Contains("keeps closing")), "Dry run: nothing is launched and no 'keeps closing' alarm (" + att + ")");
            Check(GcLogged(rig, mark, "Dry run: the game closed"), "...and the log says what would have happened");
        }

        // ---- review: what the game shows after the reopen
        if (GameOcr() != null)
        {
            Action<Frame, string, Action<EnRig>> afterLaunch = (frame, label, extra) =>
            {
                using (var rig = new EnRig(s => { s.Automation.PassiveWatch = true; s.Automation.Rewards.CollectOffline = true; }, screen: home))
                {
                    rig.Add("eggs", c => TaskOutcome.Done("checked", c.Clock.UtcNow.AddHours(3)));
                    rig.Create();
                    rig.Device.OnInput = line =>
                    {
                        if (line == "launch") { rig.Device.SetFrame(frame); rig.Device.GameForeground = true; rig.Device.ShellReplies[GcFocus] = GcGame; }
                        else if (line.StartsWith("tap ") && rig.Device.Inputs.Count(l => l == "launch") > 0 && label == "offline") rig.Device.SetFrame(home);   // Collect / Close leaves the popup
                    };
                    EnExec(rig, "start");
                    rig.Pump();
                    rig.Device.Inputs.Clear();
                    GcClose(rig, launcher, GcLauncher);
                    GcIdle(rig, 40);
                    extra(rig);
                }
            };
            afterLaunch(Capture("w5-offline-after-relaunch.png"), "offline", rig =>
            {
                Check(GcLaunches(rig) == 1, "Offline Reward after the reopen: one launch");
                Check(rig.Device.Taps().Count >= 1, "...the popup is dealt with by the round (" + rig.Device.Taps().Count + " taps)");
                string att = rig.Host.GetStatus().Attention;
                Check(att == null && rig.Host.GetStatus().State != "error", "...and nothing needs attention (" + att + ")");
                GcIdle(rig, 120);
                Check(GcLaunches(rig) == 1, "...and nothing more is launched");
            });
            afterLaunch(DarkDialog("You are logged in on", "another device."), "elsewhere", rig =>
            {
                Check(GcLaunches(rig) == 1, "Signed in elsewhere after the reopen: one launch only");
                Check(rig.Host.GetStatus().Attention != null && rig.Host.GetStatus().Attention.Contains("another device"), "...the engine holds");
                Check(rig.Device.Taps().Count == 0, "...nothing is tapped (no reconnect)");
                GcClose(rig, launcher, GcLauncher);
                GcIdle(rig, 400);
                Check(GcLaunches(rig) == 1, "...and the game is not opened again while the hold lasts (launches " + GcLaunches(rig) + ")");
            });
        }
        else Console.WriteLine("SKIP after-reopen screen checks: no OCR engine");
    }
}
