using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Device;
using AnvilAide.Tasks;
using AnvilAide.Game;
using AnvilAide.Vision;
using AnvilAide.Remote;
using AnvilAide.Engine;

// Regressions found while validating Anvil Aide against the owner's live game (each names the capture it came from).
public static partial class Tests
{
    [TestGroup("LiveRegressions")]
    static void LiveRegressionTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Console.WriteLine("  (Windows OCR unavailable: live regressions skipped)"); return; }

        // 2026-11-05 03:18: plain OCR dropped the narrow "1h" of "1h 56m", so the egg task scheduled itself an hour early.
        var pets = Readers.Pets(Capture("w3-pets-1h57.png"), ocr);
        Check(pets.Left.State == SlotState.Timer && pets.Left.Remaining == new TimeSpan(1, 56, 0), "egg timer '1h 56m' keeps its hour (" + pets.Left + ")");
        Check(pets.Right.State == SlotState.Timer && pets.Right.Remaining == new TimeSpan(1, 57, 0), "egg timer '1h 57m' keeps its hour (" + pets.Right + ")");
        // the white-ink reader must not disturb labels that already read well
        var a = Readers.Pets(Capture("21-pets.png"), ocr);
        Check(a.Left.Remaining == new TimeSpan(0, 39, 9) && a.Right.Remaining == new TimeSpan(0, 39, 9), "egg timer '39m 9s' (" + a.Left + ")");
        var b = Readers.Pets(Capture("23-pets-ready.png"), ocr);
        Check(b.Left.Remaining == TimeSpan.FromSeconds(53), "egg timer '53s' (" + b.Left + ")");
        var c = Readers.Pets(Capture("27-pets-after-hatch.png"), ocr);
        Check(c.Left.State == SlotState.Empty && c.Right.State == SlotState.Ready, "Empty and Ready labels are not read as timers");

        // 2026-11-05 03:21: after Collect the coins fly across the popup header; the frame read as Unknown and the Navigator
        // gave up ("could not reach the home screen"). The collecting frame is now the reward popup, and an Unknown moment
        // in between is waited out instead of stopping the task.
        Check(new ScreenClassifier(ocr).Classify(Capture("w3-offline-reward-collecting.png")).Id == ScreenId.OfflineReward,
            "the popup with flying coins and a grey Collect button is still the Offline Reward popup");
        Frame settled = Capture("w3-offline-reward-manual.png"), collecting = Capture("w3-offline-reward-collecting.png"), home = Capture("02-home.png");
        var grey = new Frame(1080, 1920);
        grey.Fill(grey.Bounds, 128, 128, 128);
        Target collect = Catalog.OfflineReward.Collect, close = Catalog.OfflineReward.Close;
        // after Collect: two calm frames, then three Unknown frames (the Close tap's own check lands on the first), then calm again
        var device = new ScriptedDevice(settled);
        device.OnTap = (x, y, d) =>
        {
            if (x == collect.TapX && y == collect.TapY) d.Script = n => n <= 2 ? collecting : n <= 5 ? grey : collecting;
            else if (x == close.TapX && y == close.TapY) d.Script = n => home;
        };
        var clock = new TestClock();
        var input = new SafeInput(device, ocr, clock, ms => { clock.Now = clock.Now.AddMilliseconds(ms); });
        input.DiagnosticsFolder = System.IO.Path.Combine(scratch, "diagnostics-live-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        var nav = new Navigator(input).GoTo(ScreenId.Home, new NavOptions { CollectOfflineReward = true, Task = "rewards" });
        Check(nav.Arrived && nav.OfflineRewardCollected, "an animating (Unknown) moment after Collect is waited out and Home is reached (" + nav + ")");
        Check(nav.Steps.Any(st => st.StartsWith("waited for the screen to settle", StringComparison.Ordinal)), "the navigator says it waited for the screen to settle (" + string.Join(" / ", nav.Steps) + ")");
        Check(device.Taps.Count == 2, "exactly two taps (Collect, Close), none on the unknown frames (" + string.Join("; ", device.Taps) + ")");
    }

    [TestGroup("LivePvpAfterFight")]
    static void LivePvpAfterFightTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        // 2026-11-05 03:31: after closing the fight result the real game shows the league page, not the opponent list; the task
        // stopped as Blocked after one fight. It must open the new list from the league page and go on.
        var p = new BattPvp();
        var sim = BattPvpSim(p);
        sim.Link(BResult, "PvpResult.Close", BLeague);
        var env = BattNewEnv(sim, BattPvpSettings(autoFight: true, keep: 3), new[] { "pvp-fight" });
        env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
        TaskOutcome o = BattPvpTask(p).Run(env.Ctx);
        var names = env.Names.ToList();
        int close = names.IndexOf("PvpResult.Close");
        Check(o.Status == TaskStatus.Done && o.Summary.Contains("fought Charlie"), "the fight is reported and the run is Done, not Blocked (" + o.Summary + ")");
        Check(close >= 0 && close + 1 < names.Count && names[close + 1] == "PvpLeague.Challenge", "after the result the list is opened again from the league page [" + env.Taken + "]");
        Check(env.History.Count("pvp-scans") == 2, "the new opponents were scanned after the fight");
        BattAssertSafe("PvP after fight via league", env, "pvp");
    }

    [TestGroup("LiveCloseDialog")]
    static void LiveCloseDialogTests()
    {
        // 2026-11-05 03:53: BlueStacks showed a second exit dialog ("Close Forge Masters", Qt672QWindow 525x252, Cancel + Close
        // in the top-left panel). The closer only knew "BlueStacks Exit Window", so it fell back to taskkill /F after 60 s.
        var confirm = new TopLevelWindow { Pid = 7, Title = "Close Forge Masters", ClassName = "Qt672QWindow", Width = 525, Height = 252, Visible = true };
        Check(ExitDialog.LooksLikeConfirmDialog(confirm, "Forge Masters"), "the 'Close Forge Masters' dialog is recognised for Forge Masters");
        Check(!ExitDialog.LooksLikeConfirmDialog(confirm, "Galaxy Defense"), "it is never taken for another instance's dialog");
        var other = new TopLevelWindow { Pid = 7, Title = "Close Galaxy Defense", ClassName = "Qt672QWindow", Width = 525, Height = 252, Visible = true };
        Check(ExitDialog.Find(new[] { other }, new[] { 7 }, new[] { "Galaxy Defense", "The Tower" }, "Forge Masters") == null, "a dialog naming another instance is never picked");
        Check(ExitDialog.Find(new[] { confirm }, new[] { 8 }, new[] { "Galaxy Defense" }, "Forge Masters") == null, "a dialog of another process is never picked");
        Check(ExitDialog.Find(new[] { confirm }, new[] { 7 }, new[] { "Galaxy Defense", "The Tower" }, "Forge Masters") == confirm, "our own confirmation dialog is picked");
        Frame shot = Capture("w3-close-dialog-confirm.png");
        int x, y;
        Check(ExitDialog.TryFindConfirmCloseButton(shot, out x, out y) && Math.Abs(x - 283) <= 6 && Math.Abs(y - 121) <= 6, "the Close button is found on the real dialog at " + x + "," + y + " (expected about 283,121)");
        Check(!ExitDialog.TryFindCloseButton(shot, out x, out y), "the first dialog's finder does not fire on it (it searches the ad-free bottom only)");
        // remove the white Cancel button: no click point
        var noCancel = shot.Crop(new Rect(0, 0, shot.Width, shot.Height));
        noCancel.Fill(new Rect(140, 100, 100, 40), 44, 49, 80);
        Check(!ExitDialog.TryFindConfirmCloseButton(noCancel, out x, out y), "without the white Cancel button beside it, nothing is clicked");
        var plain = new Frame(525, 252);
        plain.Fill(plain.Bounds, 44, 49, 80);
        Check(!ExitDialog.TryFindConfirmCloseButton(plain, out x, out y), "a dialog without an orange-red button gives no click point");
        Check(ExitDialog.TryFindCloseButton(Capture("90-bluestacks-exit-window.png"), out x, out y), "the first dialog still works");

        // 03:58: posted clicks did not close that dialog (three clicks on the right spot, then taskkill /F); its "Close" button
        // pressed through UI Automation closed the instance in 3.4 s. The closer now tries that first.
        var inst = new BlueStacksInstanceInfo { Id = "Pie64_2", DisplayName = "Forge Masters" };
        var ops = new LiveWindowOps { Dialog = confirm, Shot = shot, InvokeWorks = true };
        var tc = new TestClock();
        var closer = new InstanceCloser(ops, tc, ms => { tc.Now = tc.Now.AddMilliseconds(ms); });
        CloseResult r = closer.Close(inst, new[] { "The Tower", "Galaxy Defense" }, TimeSpan.FromSeconds(60));
        Check(r.Closed && ops.Invoked == 1 && ops.Clicks == 0 && ops.Kills == 0, "the confirmation dialog's Close is pressed through UI Automation, no mouse message, no taskkill (" + string.Join("; ", r.Steps) + ")");
        ops = new LiveWindowOps { Dialog = confirm, Shot = shot, InvokeWorks = false, ClickWorks = true };
        tc = new TestClock();
        closer = new InstanceCloser(ops, tc, ms => { tc.Now = tc.Now.AddMilliseconds(ms); });
        r = closer.Close(inst, new[] { "The Tower", "Galaxy Defense" }, TimeSpan.FromSeconds(60));
        Check(r.Closed && ops.Clicks == 1 && ops.LastClick == "283,121", "without UI Automation the colour click on the verified button is the fallback (" + string.Join("; ", r.Steps) + ")");
        ops = new LiveWindowOps { Dialog = other, Shot = shot, InvokeWorks = true, ClickWorks = true };
        tc = new TestClock();
        closer = new InstanceCloser(ops, tc, ms => { tc.Now = tc.Now.AddMilliseconds(ms); });
        r = closer.Close(inst, new[] { "The Tower", "Galaxy Defense" }, TimeSpan.FromSeconds(60));
        Check(ops.Invoked == 0 && ops.Clicks == 0, "a dialog that names another instance is never pressed or clicked");
    }

    /// <summary>A scripted window layer: one player (pid 7), a dialog after the close request, exit when Close is pressed.</summary>
    sealed class LiveWindowOps : IWindowOps, IButtonInvoker
    {
        public TopLevelWindow Dialog; public Frame Shot; public bool InvokeWorks, ClickWorks;
        public int Invoked, Clicks, Kills; public string LastClick;
        bool asked, exited;
        public void Advance(int ms) { }
        public IList<PlayerProcess> FindPlayers(BlueStacksInstanceInfo instance) { return exited ? new List<PlayerProcess>() : new List<PlayerProcess> { new PlayerProcess { Pid = 7, Title = instance.DisplayName } }; }
        public bool RequestClose(int pid) { asked = true; return true; }
        public IList<TopLevelWindow> WindowsOf(int pid) { return asked && !exited && pid == Dialog.Pid ? new List<TopLevelWindow> { Dialog } : new List<TopLevelWindow>(); }
        public Frame CaptureClient(IntPtr window) { return Shot; }
        public bool PostClick(IntPtr window, int x, int y) { Clicks++; LastClick = x + "," + y; if (ClickWorks) exited = true; return true; }
        public bool HasExited(int pid) { return exited; }
        public bool Kill(int pid, bool force) { Kills++; exited = true; return true; }
        public bool InvokeButton(IntPtr window, string name, out string detail)
        {
            detail = InvokeWorks ? "invoked" : "0 buttons named '" + name + "'";
            if (!InvokeWorks) return false;
            Invoked++; exited = true; return true;
        }
    }

    [TestGroup("LiveServerMaintenance")]
    static void LiveServerMaintenanceTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }

        // 2026-11-05 09:59-10:54: "Servers under maintenance! Please come back later. / Tap to reconnect". It stays ConnectionLost (only
        // the reconnect tap leaves it) and is flagged, so the engine waits minutes between taps instead of counting failed rounds.
        var classifier = new ScreenClassifier(ocr);
        Classification m = classifier.Classify(Capture("w4-servers-maintenance.png"));
        Check(m.Id == ScreenId.ConnectionLost && m.Confidence >= ScreenClassifier.Trusted && m.ServerMaintenance, "the server maintenance screen is 'connection lost' flagged as maintenance (" + m + ")");

        // 10:55-12:29: after the reconnect the game showed the Offline Reward popup over a BLACK screen (Home not drawn yet). It read as
        // Unknown ("Dim2, close button y 1480") and nothing was tapped for hours.
        foreach (var f in new[] { "w4-offline-reward-black.png", "w4-offline-reward-black-2.png" })
        {
            Classification c = classifier.Classify(Capture(f));
            Check(c.Id == ScreenId.OfflineReward && c.Confidence >= ScreenClassifier.Trusted, f + " is the Offline Reward popup over a black screen (" + c + ")");
        }
        var info = Readers.OfflineReward(Capture("w4-offline-reward-black.png"), ocr);
        Check(info.Ok && info.Collectable && info.CollectionTime == new TimeSpan(3, 28, 0), "its reader reads 3h 28m and a blue Collect (" + AnvilAide.Core.Json.Serialize(new { info.CollectionTime, info.Crowns, info.Hammers, info.Collectable }) + ")");
        var info2 = Readers.OfflineReward(Capture("w4-offline-reward-black-2.png"), ocr);
        Check(info2.Ok && info2.Collectable && info2.CollectionTime == new TimeSpan(5, 2, 0), "the later frame reads 5h 2m");

        // The black-backdrop popup does not open doors elsewhere: the twice-dimmed screens still classify as before.
        Check(classifier.Classify(Capture("52-opp-profile-top.png")).Id == ScreenId.OpponentProfile, "the opponent profile (also twice dimmed) is unchanged");

        // The navigator collects it and closes it.
        Frame black = Capture("w4-offline-reward-black.png"), home = Capture("02-home.png");
        Target collect = Catalog.OfflineReward.Collect, close = Catalog.OfflineReward.Close, reconnect = Catalog.ConnectionLost.Reconnect;
        var device = new ScriptedDevice(black);
        device.OnTap = (x, y, d) =>
        {
            if (x == collect.TapX && y == collect.TapY) d.Script = n => black;   // the popup stays, now collected
            else if (x == close.TapX && y == close.TapY) d.Script = n => home;
        };
        var clock = new TestClock();
        var input = new SafeInput(device, ocr, clock, ms => { clock.Now = clock.Now.AddMilliseconds(ms); });
        input.DiagnosticsFolder = System.IO.Path.Combine(scratch, "diagnostics-maint-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        NavResult nav = new Navigator(input).GoTo(ScreenId.Home, new NavOptions { CollectOfflineReward = true, Task = "round" });
        Check(nav.Arrived && nav.OfflineRewardCollected && device.Taps.Count == 2, "from the black-backdrop popup the navigator collects, closes and reaches Home (" + nav + "; taps " + string.Join(" ", device.Taps) + ")");

        // The engine during a maintenance: one reconnect tap now, none for 10 minutes, quiet status (no error, no failed rounds);
        // when the servers are back the reconnect leads to the black popup, which is collected, and the round goes on.
        using (var rig = new EnRig(screen: Capture("w4-servers-maintenance.png")))
        {
            rig.Add("eggs");
            bool serversBack = false;
            int reconnects = 0;
            string tapReconnect = "tap " + reconnect.TapX + " " + reconnect.TapY, tapCollect = "tap " + collect.TapX + " " + collect.TapY, tapClose = "tap " + close.TapX + " " + close.TapY;
            rig.Device.OnInput = line =>
            {
                if (line == tapReconnect) { reconnects++; if (serversBack) rig.Device.SetFrame(black); }
                else if (line == tapClose) rig.Device.SetFrame(home);
            };
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Host.Iterate();
            RemoteStatus st = host.GetStatus();
            Check(reconnects == 1, "maintenance: one reconnect tap at once (" + reconnects + "; inputs " + string.Join(" | ", rig.Device.Inputs) + ")");
            Check(st.State != "error" && (st.Activity ?? "").Contains("Servers under maintenance"), "the status is a calm 'Servers under maintenance', not an error (" + st.State + ": " + st.Activity + " / " + st.StateText + ")");
            Check(EnCount(rig, "eggs") == 0, "no task runs during the maintenance");

            rig.Clock.Advance(TimeSpan.FromMinutes(5));
            rig.Host.Iterate();
            Check(reconnects == 1, "five minutes later: no new tap (" + reconnects + ")");

            rig.Clock.Advance(TimeSpan.FromMinutes(6));
            rig.Host.Iterate();
            Check(reconnects == 2 && host.GetStatus().State != "error", "after 10 minutes: the next reconnect tap, still calm (" + reconnects + ", " + host.GetStatus().State + ")");

            serversBack = true;
            rig.Clock.Advance(TimeSpan.FromMinutes(11));
            rig.Host.Iterate();
            Check(reconnects == 3 && rig.Device.Inputs.Contains(tapCollect) && rig.Device.Inputs.Contains(tapClose), "servers back: reconnect, then the black-backdrop reward is collected and closed (inputs " + string.Join(" | ", rig.Device.Inputs) + ")");
            Check(EnCount(rig, "eggs") == 1, "and the due task runs in the same round");
            Check(host.GetStatus().State != "error", "no error left over (" + host.GetStatus().State + ")");
        }
    }

    [TestGroup("LiveMaintenanceNotice")]
    static void LiveMaintenanceNoticeTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        // 2026-11-05 12:36, after collecting the reward over black: "Notice / We will be taking down the servers in a few minutes for
        // some maintenance. A few servers will be merged. / Okay". The engine backed off 30 minutes and would have kept doing so
        // while the notice stayed up. It is now acknowledged once.
        var classifier = new ScreenClassifier(ocr);
        foreach (var f in new[] { "w4-maintenance-notice.png", "OLD:maintenance-announcement-before.png" })
        {
            Frame frame = GameFrame(f);
            Classification c = classifier.Classify(frame);
            Check(c.Id == ScreenId.Maintenance && c.Announcement && c.Confidence >= ScreenClassifier.Trusted, f + " is the maintenance announcement (" + c + ")");
            var device = new FakeDevice(frame);
            var input = NewSafeInput(device, false);
            InputResult ok = input.Tap(Catalog.Maintenance.Okay, ScreenId.Maintenance, "round");
            Check(ok.Ok, f + ": its Okay verifies (blue, reads 'Okay') and is tapped (" + ok + ")");
        }
        // a blue button without the announcement's words is NOT the announcement (and gets no tap)
        Frame home = Capture("02-home.png");
        Frame fake = Dimmed(home, 0.1);
        fake.Fill(new Rect(175, 712, 730, 495), 255, 255, 255);
        fake.Fill(new Rect(395, 1008, 290, 140), 0, 102, 255);
        Classification fc = classifier.Classify(fake);
        Check(fc.Id != ScreenId.Maintenance, "a white popup with a blue button but no maintenance words is not the announcement (" + fc + ")");
        // the navigator acknowledges it and arrives Home when it goes away
        Frame notice = Capture("w4-maintenance-notice.png");
        var sd = new ScriptedDevice(notice);
        sd.OnTap = (x, y, d) => { if (Math.Abs(x - 540) <= 20 && y >= 1008 && y <= 1150) d.Script = n => home; };
        var clock = new TestClock();
        var si = new SafeInput(sd, ocr, clock, ms => { clock.Now = clock.Now.AddMilliseconds(ms); });
        si.DiagnosticsFolder = System.IO.Path.Combine(scratch, "diagnostics-notice-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        NavResult nav = new Navigator(si).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
        Check(nav.Arrived && nav.AnnouncementDismissed && sd.Taps.Count == 1, "the navigator acknowledges the notice and reaches Home (" + nav + "; taps " + string.Join(" ", sd.Taps) + ")");
        // 12:51: the game queues notices: "We will be taking down the servers..." then "The following servers have been merged: ...",
        // whose taller panel puts Okay at y about 1150. Both are acknowledged one after the other, then Home.
        Frame merged = Capture("w4-maintenance-notice-merged.png");
        Classification mc = classifier.Classify(merged);
        Check(mc.Id == ScreenId.Maintenance && mc.Announcement && mc.Button.CenterY > 1120 && mc.Button.CenterY < 1180, "the 'servers have been merged' notice is an announcement with its Okay located lower (" + mc + ", button " + mc.Button + ")");
        var q = new ScriptedDevice(notice);
        int okays = 0;
        q.OnTap = (x, y, d) =>
        {
            okays++;
            if (okays == 1 && y >= 1008 && y <= 1150) d.Script = n => merged;
            else if (okays == 2 && y >= 1078 && y <= 1222) d.Script = n => home;
        };
        var qi = new SafeInput(q, ocr, clock, ms => { clock.Now = clock.Now.AddMilliseconds(ms); });
        qi.DiagnosticsFolder = si.DiagnosticsFolder;
        NavResult qn = new Navigator(qi).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
        Check(qn.Arrived && qn.Announcements.Count == 2 && q.Taps.Count == 2, "a queue of two notices is acknowledged one after the other, then Home (" + qn + "; taps " + string.Join(" ", q.Taps) + ")");
        Check(qn.Announcements.Count == 2 && qn.Announcements[1].IndexOf("merged", StringComparison.OrdinalIgnoreCase) >= 0, "the second notice's words are kept for the log (" + (qn.Announcements.Count > 1 ? qn.Announcements[1] : "") + ")");

        // switched off: no tap, the Maintenance blocker as before
        var sd2 = new ScriptedDevice(notice);
        var si2 = new SafeInput(sd2, ocr, clock, ms => { clock.Now = clock.Now.AddMilliseconds(ms); });
        si2.DiagnosticsFolder = si.DiagnosticsFolder;
        NavResult nav2 = new Navigator(si2).GoTo(ScreenId.Home, new NavOptions { Task = "round", DismissAnnouncement = false });
        Check(!nav2.Arrived && nav2.Blocker == Blocker.Maintenance && sd2.Taps.Count == 0, "with DismissAnnouncement off it stays the Maintenance blocker, no tap");
        // the dark 'servers under maintenance' screen never gets the Okay tap (it has no such button)
        var sd3 = new ScriptedDevice(Capture("w4-servers-maintenance.png"));
        var si3 = new SafeInput(sd3, ocr, clock, ms => { clock.Now = clock.Now.AddMilliseconds(ms); });
        si3.DiagnosticsFolder = si.DiagnosticsFolder;
        NavResult nav3 = new Navigator(si3).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
        Check(nav3.Blocker == Blocker.ConnectionLost && nav3.ServerMaintenance && sd3.Taps.Count == 0, "the dark maintenance screen is ConnectionLost (maintenance) with no tap from the navigator (" + nav3 + ")");
    }

    [TestGroup("LiveNoticeWords")]
    static void LiveNoticeWordsTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        // Review of 0.2.1 (2026-11-05): the first gate let ANY one-button "Notice" through on the word "notice". Only maintenance
        // announcements may be acknowledged; account, update, shop, spending and gem wording never; a white "logged in on another
        // device" notice is the signed-in-elsewhere hold. Frames: the real notice with its body repainted.
        var classifier = new ScreenClassifier(ocr);
        Frame notice = Capture("w4-maintenance-notice.png");
        var never = new[]
        {
            new[] { "You have been logged in on another device." },
            new[] { "Your account has been logged in", "elsewhere." },
            new[] { "A new version is available.", "Please update the app." },
            new[] { "Spend 500 diamonds to refresh", "the shop?" },
            new[] { "Go to the Shop to buy more gems." },
            new[] { "Thanks for playing!" },
            new[] { "The servers are fine.", "Buy the server pass for 100 gems." },
        };
        foreach (var lines in never)
        {
            Frame f = PaintNotice(notice, lines);
            Classification c = classifier.Classify(f);
            Check(!(c.Id == ScreenId.Maintenance && c.Announcement), "'" + string.Join(" ", lines) + "' is never an announcement to acknowledge (" + c + ")");
            var device = new FakeDevice(f);
            NavResult nav = new Navigator(NewSafeInput(device, false)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            // 0.3.7: a harmless one-Okay info notice ("Thanks for playing!") is an Announcement and gets exactly one verified Okay tap; every other wording gets none
            bool harmlessInfo = string.Join(" ", lines) == "Thanks for playing!";
            Check(harmlessInfo ? device.Inputs.Count <= 1 : device.Inputs.Count == 0, "...and " + (harmlessInfo ? "at most the one Okay tap of an info announcement is made" : "nothing is tapped on it") + " (" + nav + ")");
        }
        Classification elsewhere = classifier.Classify(PaintNotice(notice, "You have been logged in on another device."));
        Check(elsewhere.Id == ScreenId.LoggedInElsewhere, "a white notice saying the account is open on another device is the signed-in-elsewhere hold (" + elsewhere + ")");

        var acknowledged = new[]
        {
            new[] { "We will be taking down the servers", "in a few minutes for some maintenance." },
            new[] { "Servers are down for maintenance." },
            new[] { "The following servers have been merged:", "Server 3 into Server 2" },
        };
        foreach (var lines in acknowledged)
        {
            Classification c = classifier.Classify(PaintNotice(notice, lines));
            Check(c.Id == ScreenId.Maintenance && c.Announcement, "'" + string.Join(" ", lines) + "' is a maintenance announcement (" + c + ")");
        }
        Check(NoticeWords.Maintenance("Server management news") == false && NoticeWords.Denied("server management") == false, "short words are matched whole ('gem' is not found in 'management')");
    }

    [TestGroup("LiveOwnCardRefresh")]
    static void LiveOwnCardRefreshTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        // The name plate's power on Home ("339m") tells the engine that the gear changed since My stats were read.
        foreach (var f in new[] { "02-home.png", "w3-now.png", "w3-league-after-fight.png" })
        {
            double? p = Readers.HomePower(Capture(f), ocr);
            Check(p.HasValue && Math.Abs(p.Value - 339e6) < 1e6, f + ": Home power reads 339m (" + (p.HasValue ? p.Value.ToString("0") : "null") + ")");
        }

        // The engine: passive watch on Home with a card of a different power makes My stats due shortly and forced (reads although fresh).
        using (var rig = new EnRig(screen: Capture("02-home.png")))
        {
            rig.Add("ownCard", c => TaskOutcome.Done("read", c.Clock.UtcNow.AddHours(6)));   // like the real task: next read in RefreshHours
            var host = rig.Create();
            host.Knowledge.OwnCard = new AnvilAide.Core.StatCard { Name = "Corvo58", Power = 320e6, Complete = true, CapturedUtc = rig.Clock.Now, Source = "own" };
            rig.Host.Scheduler.Apply("ownCard", TaskOutcome.Done("read", rig.Clock.Now.AddHours(6)), rig.Clock.Now, rig.Settings.Automation, false);
            EnExec(rig, "start");
            rig.Host.Iterate();   // Start runs a round: at Home the plate says 339m, the card 320m
            EnTask own = rig.Tasks.First(t => t.Id == "ownCard");
            Check(own.Runs.Count == 1 && own.LastContext != null && own.LastContext.Forced, "a power change seen at the start of a round adds My stats to that round as a forced read (runs " + own.Runs.Count + ")");
            // the fake task does not update the card, as if the profile kept saying 320m: the same 339m must not ask again and again
            for (int i = 0; i < 12; i++) { rig.Clock.Advance(TimeSpan.FromMinutes(5)); rig.Host.Iterate(); }
            Check(own.Runs.Count == 1, "the same power value does not trigger My stats again within hours (runs " + own.Runs.Count + " after an hour of passive watching)");
        }
        // Run now from the dashboard or the phone is a forced run.
        using (var rig = new EnRig())
        {
            rig.Add("ownCard");
            rig.Create();
            EnExec(rig, "runNow", "task", "ownCard");
            rig.Pump(3);
            EnTask own = rig.Tasks.First(t => t.Id == "ownCard");
            Check(own.Runs.Count == 1 && own.LastContext != null && own.LastContext.Forced, "Run now hands the task a forced context");
        }
    }

    /// <summary>The real notice with its body text replaced (the title "Notice", the panel and the Okay button stay).</summary>
    static Frame PaintNotice(Frame notice, params string[] lines)
    {
        using (System.Drawing.Bitmap bmp = notice.ToBitmap())
        using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.FillRectangle(System.Drawing.Brushes.White, 200, 800, 680, 200);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var font = new System.Drawing.Font("Arial", 30, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel))
            {
                float y = 815;
                foreach (string line in lines)
                {
                    var size = g.MeasureString(line, font);
                    g.DrawString(line, font, System.Drawing.Brushes.Black, 540 - size.Width / 2, y);
                    y += 42;
                }
            }
            return Frame.FromBitmap(bmp);
        }
    }

    /// <summary>True when an input line is one tap on an announcement's Okay button whose top and bottom are given.</summary>
    static bool OkayTapIn(string line, int top, int bottom)
    {
        string[] p = line.Split(' ');
        int x, y;
        return p.Length == 3 && p[0] == "tap" && int.TryParse(p[1], out x) && int.TryParse(p[2], out y) && Math.Abs(x - 540) <= 20 && y > top && y < bottom;
    }

    /// <summary>A device whose frames after each tap follow a script of the capture count since that tap.</summary>
    sealed class ScriptedDevice : IDevice
    {
        public readonly System.Collections.Generic.List<string> Taps = new System.Collections.Generic.List<string>();
        public Func<int, Frame> Script;
        public Action<int, int, ScriptedDevice> OnTap;
        int sinceTap;
        readonly Frame start;
        public ScriptedDevice(Frame start) { this.start = start; }
        public Frame Capture() { sinceTap++; return Script == null ? start : Script(sinceTap); }
        public void Tap(int x, int y) { Taps.Add(x + "," + y); sinceTap = 0; if (OnTap != null) OnTap(x, y, this); }
        public void Swipe(int x1, int y1, int x2, int y2, int ms) { Taps.Add("swipe"); }
        public void Key(int code) { Taps.Add("key " + code); }
        public string Shell(string cmd) { return ""; }
        public bool IsGameForeground() { return true; }
        public string ForegroundPackage() { return AnvilAide.Device.AdbDevice.GamePackage; }
        public void LaunchGame() { Taps.Add("launch"); }
        public void StopGame() { Taps.Add("stop"); }
    }
}
