using System;
using System.Linq;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// Live 2026-11-05 22:26: after a force-stop BlueStacks showed its home screen in PORTRAIT (research\captures\w5-bluestacks-launcher-portrait.png,
// captured through Anvil Aide's own raw screencap). The classifier calls it Unknown, so 0.3.2's first watch (which waited for a wide
// Landscape frame) never reopened the game. The app in front decides now, in the idle watch and in a round's start-up.
public static partial class Tests
{
    [TestGroup("EngineGamePortrait")]
    static void EngineGamePortraitTests()
    {
        Frame home = Capture("02-home.png"), portrait = Capture("w5-bluestacks-launcher-portrait.png"), blank = new Frame(1080, 1920);
        Check(new ScreenClassifier(null).Classify(portrait).Id == ScreenId.Unknown, "The live portrait BlueStacks home screen is Unknown to the classifier (only the app in front tells)");

        Func<bool, EnRig> newRig = startOnHome =>
        {
            var rig = new EnRig(s => { s.Automation.PassiveWatch = true; s.Automation.Rewards.CollectOffline = false; }, screen: home);
            rig.Add("eggs", c => TaskOutcome.Done("checked", c.Clock.UtcNow.AddHours(3)));
            rig.Create();
            rig.Device.OnInput = line => { if (line == "launch") { rig.Device.SetFrame(home); rig.Device.GameForeground = true; rig.Device.ShellReplies[GcFocus] = GcGame; } };
            if (startOnHome) { EnExec(rig, "start"); rig.Pump(); }
            return rig;
        };

        // ---- the idle watch: portrait home screen, BlueStacks' launcher in front -> reopened
        using (var rig = newRig(true))
        {
            long mark = rig.Host.GetLog(0).LastId;
            GcClose(rig, portrait, GcLauncher);
            GcIdle(rig, 20);
            Check(GcLaunches(rig) == 1, "Portrait home screen with the launcher in front: the game is opened again (launches " + GcLaunches(rig) + ")");
            Check(GcLogged(rig, mark, "The game closed: BlueStacks shows its home screen."), "...and the log says why");
        }

        // ---- the idle watch: an unknown screen of the GAME itself is not a closed game, and is silent
        using (var rig = newRig(true))
        {
            long mark = rig.Host.GetLog(0).LastId;
            rig.Device.SetFrame(blank); rig.Device.GameForeground = true; rig.Device.ShellReplies[GcFocus] = GcGame;
            GcIdle(rig, 120);
            Check(GcLaunches(rig) == 0, "An unknown screen with the game in front: nothing is launched");
            Check(!GcLogged(rig, mark, "another app") && !GcLogged(rig, mark, "The game closed"), "...and nothing about another app or a closed game is logged");
            int dumps = rig.Device.ForegroundReads;
            Check(dumps <= 3, "...and the app in front is asked at most about once a minute (" + dumps + " times in 2 minutes)");
        }

        // ---- a round's start-up: portrait home screen with the launcher in front -> launched at once, not after 45 s
        using (var rig = newRig(false))
        {
            GcClose(rig, portrait, GcLauncher);
            EnExec(rig, "start");
            rig.Pump();
            Check(GcLaunches(rig) == 1, "A round that finds the portrait home screen opens the game (launches " + GcLaunches(rig) + ")");
            Check(rig.Clock.Now - EnStart < TimeSpan.FromSeconds(40), "...without waiting 45 s for the unknown screen (" + (rig.Clock.Now - EnStart).TotalSeconds.ToString("0") + " s)");
        }

        // ---- a round's start-up: another app in front (a second game in the same instance) -> never opened over it
        using (var rig = newRig(false))
        {
            long mark = rig.Host.GetLog(0).LastId;
            rig.Device.SetFrame(blank); rig.Device.GameForeground = false; rig.Device.ShellReplies[GcFocus] = GcOther;
            EnExec(rig, "start");
            rig.Pump(1);
            Check(GcLaunches(rig) == 0, "A round with another app in front does not open Forge Master over it, even after 45 s");
            Check(GcLogged(rig, mark, "BlueStacks shows another app (com.example.warriors): Forge Master is not opened over it."), "...the log says so");
            Check(GcLogged(rig, mark, "Forge Master was not opened over it."), "...and the round's problem names the other app");
        }

        // ---- a round's start-up: the focus cannot be read -> the old rule (unknown for 45 s, then launch) still works
        using (var rig = newRig(false))
        {
            rig.Device.SetFrame(portrait); rig.Device.GameForeground = false; rig.Device.ShellReplies.Remove(GcFocus);
            EnExec(rig, "start");
            rig.Pump();
            Check(GcLaunches(rig) == 1, "Focus unreadable: the unknown screen is treated as the launcher after 45 s (launches " + GcLaunches(rig) + ")");
        }

        // ================================================================ breaking the app-in-front rule (scenarios from the stopped launch review)
        const string Vending = "  mCurrentFocus=Window{9d8e7f6 u0 com.android.vending/com.google.android.finsky.activities.MainActivity}";
        const string GoogleSignIn = "  mCurrentFocus=Window{4c5d6e7 u0 com.google.android.gms/com.google.android.gms.auth.uiflows.addaccount.AddAccountActivity}";
        const string CrashDialog = "  mCurrentFocus=Window{5a6b7c8 u0 Application Error: com.hariwn.legendofcivilizations}";
        Func<EnRig, long, string> lastWarn = (rig, after) =>
        {
            var e = rig.Host.GetLog(after).Entries.LastOrDefault(x => x.Message.Contains("The round could not start"));
            return e == null ? null : e.Message;
        };

        // ---- the idle watch, portrait home screen, with something other than the launcher in front: never reopened
        foreach (string focus in new[] { Vending, GoogleSignIn, CrashDialog, "  mCurrentFocus=null", "", GcOther })
            using (var rig = newRig(true))
            {
                GcClose(rig, portrait, focus);
                GcIdle(rig, 150);
                Check(GcLaunches(rig) == 0 && rig.Device.Taps().Count == 0, "Portrait frame, [" + focus.Trim() + "] in front: the idle watch opens nothing");
            }
        // ---- ...and asks about once a minute, no faster, for as long as another app is in front
        using (var rig = newRig(true))
        {
            GcClose(rig, portrait, Vending);
            int before = rig.Device.ForegroundReads;
            GcIdle(rig, 600);
            Check(rig.Device.ForegroundReads - before <= 11, "A ten-minute Play Store update costs at most about one focus read a minute (" + (rig.Device.ForegroundReads - before) + " reads)");
            Check(GcLaunches(rig) == 0, "...and nothing is launched");
        }
        // ---- ...and the game is reopened within a minute once the Play Store is gone and the launcher is in front
        using (var rig = newRig(true))
        {
            GcClose(rig, portrait, Vending);
            GcIdle(rig, 100);
            rig.Device.ShellReplies[GcFocus] = GcLauncher;
            GcIdle(rig, 70);
            Check(GcLaunches(rig) == 1, "After the Play Store closed, the game is opened (launches " + GcLaunches(rig) + ")");
        }

        // ---- a scheduled round while the game shows an unknown screen for the whole start-up (a long loading screen, an ad, a battle)
        using (var rig = newRig(false))
        {
            long mark = rig.Host.GetLog(0).LastId;
            rig.Device.SetFrame(blank); rig.Device.GameForeground = true; rig.Device.ShellReplies[GcFocus] = GcGame;
            int before = rig.Device.ForegroundReads;
            EnExec(rig, "start");
            rig.Pump(1);
            int reads = rig.Device.ForegroundReads - before;
            Check(GcLaunches(rig) == 0 && rig.Device.Taps().Count == 0, "The game in front with an unknown screen is never relaunched, whatever the wait (launches " + GcLaunches(rig) + ")");
            Check(reads >= 1 && reads <= 10, "...and the app in front is not read on every 2-second look (" + reads + " reads in the minute)");
            string w = lastWarn(rig, mark);
            Check(w != null && w.Contains("The game did not start") && !w.Contains("another app"), "...the round ends with 'did not start', not with another app [" + w + "]");
        }
        // ---- a wide frame with the game's own package in front is not the launcher either
        using (var rig = newRig(false))
        {
            rig.Device.SetFrame(Capture("w5-bluestacks-launcher.png")); rig.Device.GameForeground = true; rig.Device.ShellReplies[GcFocus] = GcGame;
            EnExec(rig, "start");
            rig.Pump(1);
            Check(GcLaunches(rig) == 0, "A wide frame with the game in front: the round does not relaunch it (launches " + GcLaunches(rig) + ")");
        }

        // ---- the Play Store in front, then later rounds that fail for other reasons: the old cause is not carried over
        using (var rig = newRig(false))
        {
            long mark = rig.Host.GetLog(0).LastId;
            rig.Device.SetFrame(portrait); rig.Device.GameForeground = false; rig.Device.ShellReplies[GcFocus] = Vending;
            int before = rig.Device.ForegroundReads;
            EnExec(rig, "start");
            rig.Pump(1);
            string w = lastWarn(rig, mark);
            Check(GcLaunches(rig) == 0 && w != null && w.Contains("BlueStacks shows another app (com.android.vending)"), "The Play Store in front: not opened over, the round says why [" + w + "]");
            Check(rig.Device.ForegroundReads - before <= 10, "...asking about the app in front at most every few seconds (" + (rig.Device.ForegroundReads - before) + " reads)");
            mark = rig.Host.GetLog(0).LastId;
            rig.Device.SetFrame(blank); rig.Device.GameForeground = true; rig.Device.ShellReplies[GcFocus] = GcGame;
            EnExec(rig, "start");
            rig.Pump(1);
            w = lastWarn(rig, mark);
            Check(w != null && w.Contains("The game did not start") && !w.Contains("another app") && !w.Contains("vending"), "A later round that fails with the game in front does not name the old Play Store [" + w + "]");
            mark = rig.Host.GetLog(0).LastId;
            rig.Device.SetFrame(portrait); rig.Device.GameForeground = false; rig.Device.ShellReplies[GcFocus] = GcLauncher;
            rig.Device.OnInput = null;   // the launch does nothing: the game never comes
            EnExec(rig, "start");
            rig.Pump(1);
            w = lastWarn(rig, mark);
            Check(w != null && w.Contains("The game did not start") && !w.Contains("another app"), "...nor does a round whose launch did not take [" + w + "]");
        }

        // ---- the Play Store (a game update) was in front for a while, then the launcher: the game is opened then, not before
        using (var rig = newRig(false))
        {
            Action<string> inner = rig.Device.OnInput;
            int seen = 0;
            rig.Device.OnInput = line => { if (line == FakeDevice.ForegroundReadLine && ++seen == 3) rig.Device.ShellReplies[GcFocus] = GcLauncher; inner(line); };
            rig.Device.SetFrame(portrait); rig.Device.GameForeground = false; rig.Device.ShellReplies[GcFocus] = Vending;
            EnExec(rig, "start");
            rig.Pump();
            Check(GcLaunches(rig) == 1 && rig.Clock.Now - EnStart > TimeSpan.FromSeconds(5), "The Play Store finished, the launcher came: the game is opened then, not before (launches " + GcLaunches(rig) + ", " + (rig.Clock.Now - EnStart).TotalSeconds.ToString("0") + " s)");
        }

        // ---- a launch that does not take: one launch per 20 s, not a storm, and about one focus read per launch
        using (var rig = newRig(false))
        {
            rig.Device.OnInput = null;
            GcClose(rig, portrait, GcLauncher);
            int before = rig.Device.ForegroundReads;
            EnExec(rig, "start");
            rig.Pump(1);
            int launches = GcLaunches(rig), reads = rig.Device.ForegroundReads - before;
            Check(launches >= 2 && launches <= 4, "The game never comes up: relaunched every 20 s for the minute, not on every look (launches " + launches + ")");
            Check(reads <= launches + 1, "...and the focus is read about once per launch, not on every look (" + reads + " reads)");
        }

        // ---- the focus read throws in a round: 'cannot be told', the old rule (unknown for 45 s) still opens the game, once
        using (var rig = newRig(false))
        {
            rig.Device.SetFrame(portrait); rig.Device.GameForeground = false;
            Action<string> inner = rig.Device.OnInput;
            rig.Device.OnInput = line => { if (line == FakeDevice.ForegroundReadLine) throw new DeviceException("adb offline"); inner(line); };
            EnExec(rig, "start");
            rig.Pump();
            Check(GcLaunches(rig) == 1, "An exception in the focus read is 'cannot be told': the game is opened after 45 s, once (launches " + GcLaunches(rig) + ")");
        }
        // ---- the instance was just started (the 180 s path): the launcher in front is opened at once, not after 45 s
        using (var rig = newRig(false))
        {
            rig.Controller.IsOpenNow = false;
            rig.Controller.OnOpen = () => GcClose(rig, portrait, GcLauncher);
            EnExec(rig, "start");
            rig.Pump();
            Check(rig.Controller.Calls.Contains("open") && GcLaunches(rig) == 1, "A round that started BlueStacks opens the game from its portrait home screen (launches " + GcLaunches(rig) + ")");
            Check(rig.Clock.Now - EnStart < TimeSpan.FromSeconds(60), "...without waiting 45 s for the unknown screen (" + (rig.Clock.Now - EnStart).TotalSeconds.ToString("0") + " s)");
        }
        // ---- "I'm playing" arrives while the round reads the app in front: nothing is launched afterwards
        using (var rig = newRig(false))
        {
            GcClose(rig, portrait, GcLauncher);
            Action<string> inner = rig.Device.OnInput;
            bool paused = false;
            rig.Device.OnInput = line => { if (!paused && line == FakeDevice.ForegroundReadLine) { paused = true; EnExec(rig, "pause", "minutes", 5); } inner(line); };
            EnExec(rig, "start");
            rig.Pump();
            Check(paused && GcLaunches(rig) == 0, "I'm playing during the focus read: the game is not opened after it (launches " + GcLaunches(rig) + ")");
        }

        // ---- review fix: the focus cannot be read and the frame is unknown: the 45 s rule must not turn into a focus read on every 2-second look
        using (var rig = newRig(false))
        {
            rig.Device.SetFrame(portrait); rig.Device.GameForeground = false; rig.Device.ShellReplies.Remove(GcFocus);
            int before = rig.Device.ForegroundReads;
            EnExec(rig, "start");
            rig.Pump();
            int reads = rig.Device.ForegroundReads - before;
            Check(GcLaunches(rig) == 1 && rig.Clock.Now - EnStart >= TimeSpan.FromSeconds(44), "Focus unreadable, unknown frame: still launched once, not before 45 s (launches " + GcLaunches(rig) + ", " + (rig.Clock.Now - EnStart).TotalSeconds.ToString("0") + " s)");
            Check(reads <= 8, "...and the unreadable focus is asked about every few seconds, not on every look (" + reads + " reads)");
        }

        // ---- review fix: a wide frame of ANOTHER app in the middle of a round (the game was up, then something else came to the front)
        //      is not BlueStacks' home screen: Forge Master is not opened over it
        Func<string, EnRig> midRound = focus =>
        {
            var rig = newRig(false);
            rig.Device.SetFrame(home);
            rig.Device.Enqueue(home);
            rig.Device.Enqueue(Capture("w5-bluestacks-launcher.png"));
            rig.Device.ShellReplies[GcFocus] = focus;
            return rig;
        };
        using (var rig = midRound(GcLauncher))
        {
            EnExec(rig, "start");
            rig.Pump(1);
            Check(GcLaunches(rig) == 1, "Control: a wide frame in the middle of a round with the launcher in front opens the game (launches " + GcLaunches(rig) + ")");
        }
        using (var rig = midRound(GcOther))
        {
            long mark = rig.Host.GetLog(0).LastId;
            EnExec(rig, "start");
            rig.Pump(1);
            string w = lastWarn(rig, mark);
            Check(GcLaunches(rig) == 0 && rig.Device.Taps().Count == 0, "A wide frame of another app in the middle of a round: Forge Master is not opened over it (launches " + GcLaunches(rig) + ")");
            Check(w != null && w.Contains("BlueStacks shows another app (com.example.warriors)"), "...and the round says why [" + w + "]");
        }
        using (var rig = midRound(GcLauncher))
        {
            Action<string> inner = rig.Device.OnInput;
            bool paused = false;
            rig.Device.OnInput = line => { if (!paused && line == FakeDevice.ForegroundReadLine) { paused = true; EnExec(rig, "pause", "minutes", 5); } inner(line); };
            EnExec(rig, "start");
            rig.Pump();
            Check(paused && GcLaunches(rig) == 0, "I'm playing during the mid-round focus read: the game is not opened after it (launches " + GcLaunches(rig) + ")");
        }
    }
}
