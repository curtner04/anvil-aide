using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The game's forced update page (live 2026-11-16 05:17, research\live-w16\w16-update-required.png): a near-black screen with the title
// "Update required!", one wide blue Update button and a small blue Support button. 0.3.12 did not know it, so every round failed as "an unknown
// screen". 0.3.13 knows the page (ScreenId.UpdateRequired), taps NOTHING on it (Update opens the store, Support a help page), and pauses the
// round until the game has been updated by hand. Nothing here touches an emulator: captures, FakeDevice and the engine rig only.
public static partial class Tests
{
    static Frame UrFrame() { return GameFrame(W16Update); }

    /// <summary>The real update page with something drawn on it (another button, a gem, a red X, other words).</summary>
    static Frame UrDraw(Frame source, Action<Graphics> draw)
    {
        using (Bitmap bmp = source.ToBitmap())
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            draw(g);
            return Frame.FromBitmap(bmp);
        }
    }

    static SafeInput UrInput(IDevice device, bool withOcr = true)
    {
        var clock = new TestClock();
        var input = new SafeInput(device, withOcr ? GameOcr() : null, clock, ms => { clock.Now = clock.Now.AddMilliseconds(ms); });
        input.DiagnosticsFolder = Path.Combine(scratch, "diagnostics-update-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        return input;
    }

    static int UrTouches(FakeDevice d) { return d.Inputs.Count(i => i.StartsWith("tap", StringComparison.Ordinal) || i.StartsWith("swipe", StringComparison.Ordinal)); }

    [TestGroup("UpdateRequired")]
    static void UpdateRequiredTests()
    {
        // the enum: appended at the end, so every stored value keeps its number
        // (0.5.0 appended Mounts and MountInfo after it)
        Check(Enum.GetValues(typeof(ScreenId)).Cast<ScreenId>().SkipWhile(s => s != ScreenId.UpdateRequired).SequenceEqual(new[] { ScreenId.UpdateRequired, ScreenId.Mounts, ScreenId.MountInfo, ScreenId.PetMerge, ScreenId.MountMerge, ScreenId.ClanRallies }) && (int)ScreenId.UpdateRequired == (int)ScreenId.Announcement + 1,
            "UpdateRequired was appended after Announcement, and only Mounts, MountInfo, PetMerge (0.6.8), MountMerge (0.6.9) and ClanRallies (0.6.13) follow it");
        Check(Catalog.NoTapScreen(ScreenId.UpdateRequired), "the update page is a no-tap screen");
        Check(Catalog.All.All(t => !t.BelongsTo(ScreenId.UpdateRequired)), "no catalog target belongs to the update page (" + Catalog.All.Count + " targets)");
        Check(Catalog.Forbidden(ScreenId.UpdateRequired).All(z => z.DragCorridor == null), "and no drag corridor is opened on it");

        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: the rest is skipped)"); return; }
        var cls = new ScreenClassifier(GameOcr());
        Frame page = UrFrame();
        Classification c = cls.Classify(page);
        Check(c.Id == ScreenId.UpdateRequired && c.Confidence >= ScreenClassifier.Trusted, "the live capture of 2026-11-16 05:17 is UpdateRequired (" + c + ")");
        Check(!c.Button.IsEmpty && c.Button.X >= 360 && c.Button.Right <= 720 && c.Button.Y >= 845 && c.Button.Bottom <= 975, "its Update button is located, for the log only (" + c.Button + ")");
        Check((c.Text ?? "").IndexOf("update", StringComparison.OrdinalIgnoreCase) >= 0, "the title is read (" + c.Text + ")");

        Rect update, support;
        Check(ScreenClassifier.UpdateRequiredLayout(page, out update, out support) && Math.Abs(support.CenterX - 540) <= 25 && support.CenterY > 1740 && support.CenterY < 1850,
            "the layout finds the Update button and the small Support button at the bottom (" + update + " / " + support + ")");

        // without text recognition the page is never accepted (it stays an unknown, untouchable screen)
        Classification blind = new ScreenClassifier(null).Classify(page);
        Check(blind.Id != ScreenId.UpdateRequired, "without OCR the page is not UpdateRequired (" + blind + ")");
        var blindDevice = new FakeDevice(page);
        InputResult blindTap = UrInput(blindDevice, false).TapManual(540, 909, "test");
        Check(!blindTap.Ok && blindDevice.Inputs.Count == 0, "...and nothing on it is tapped either (" + blindTap + ")");

        // the navigator stops on it at once, with its own blocker and no input
        foreach (ScreenId goal in new[] { ScreenId.Home, ScreenId.Pets, ScreenId.Dungeons })
        {
            var d = new FakeDevice(page);
            NavResult nav = new Navigator(UrInput(d)).GoTo(goal, new NavOptions { Task = "round" });
            Check(!nav.Arrived && nav.Blocker == Blocker.UpdateRequired && d.Inputs.Count == 0 && nav.Taps == 0, "going to " + goal + ": the walk stops as UpdateRequired, nothing is sent (" + nav + "; " + string.Join(" | ", d.Inputs) + ")");
        }

        // a task that meets it after a tap, or through the navigator, stops the round with the same blocker
        {
            var d = new FakeDevice(page);
            var input = UrInput(d);
            var ctx = new TaskContext { Input = input, Nav = new Navigator(input), Ocr = GameOcr(), Clock = new TestClock(), Sleep = ms => { } };
            TaskOutcome seen = TaskHelpers.KnownBlocker(ctx, "eggs", c, page, "after a tap");
            Check(seen != null && seen.Blocker == Blocker.UpdateRequired && seen.StopRound && seen.Status == TaskStatus.Blocked, "KnownBlocker turns the page into the UpdateRequired blocker and stops the round (" + (seen == null ? "null" : seen.Summary) + ")");
            TaskOutcome nav = TaskOutcome.FromNav(ctx.Nav.GoTo(ScreenId.Pets, new NavOptions { Task = "eggs" }));
            Check(nav.Blocker == Blocker.UpdateRequired && nav.StopRound && d.Inputs.Count == 0, "FromNav of a walk that met the page stops the round (" + nav.Summary + ")");
        }
    }

    [TestGroup("UpdateRequired")]
    static void UpdateRequiredSweepTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        var cls = new ScreenClassifier(GameOcr());
        // every other capture under research\ (the fixtures of every earlier session) is something else: no false positive anywhere
        int total = 0, wrong = 0;
        string self = Path.GetFullPath(Path.Combine(project, "research", "live-w16", "w16-update-required.png"));
        foreach (string path in Directory.GetFiles(Path.Combine(project, "research"), "*.png", SearchOption.AllDirectories))
        {
            if (string.Equals(Path.GetFullPath(path), self, StringComparison.OrdinalIgnoreCase)) continue;
            Frame f;
            try { f = Frame.FromPng(path); } catch (Exception) { continue; }
            total++;
            Classification c = cls.Classify(f);
            if (c.Id == ScreenId.UpdateRequired) { wrong++; Check(false, Path.GetFileName(path) + " is wrongly UpdateRequired (" + c + ")"); }
        }
        Check(total > 150, "the sweep covered the research captures (" + total + " pictures)");
        Check(wrong == 0, "no other capture is UpdateRequired (" + wrong + " of " + total + ")");
        // the dark maintenance screen and the white notices keep their own meaning
        Classification maint = cls.Classify(Capture("w4-servers-maintenance.png"));
        Check(maint.Id == ScreenId.ConnectionLost && maint.ServerMaintenance, "the dark 'servers under maintenance' screen is still ConnectionLost (maintenance) (" + maint + ")");
        Classification notice = cls.Classify(PaintNotice(Capture("w4-maintenance-notice.png"), "A new version is available.", "Please update the app."));
        Check(notice.Id != ScreenId.UpdateRequired && !(notice.Id == ScreenId.Maintenance && notice.Announcement), "a white notice about an update is neither the update page nor an announcement to acknowledge (" + notice + ")");
    }

    [TestGroup("UpdateRequired")]
    static void UpdateRequiredRefusalTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        Frame page = UrFrame();
        var device = new FakeDevice(page);
        var input = UrInput(device);
        input.SaveDiagnostics = false;   // hundreds of refusals: no picture for each

        // ---- every catalog target, on the screen it belongs to: refused because the screen is the update page (one target per screen keeps it quick;
        // a target behind a guard that is off is refused even before the screen is looked at, which is a refusal too)
        int tried = 0, wrongReason = 0;
        foreach (var group in Catalog.All.Where(t => t.Screens.Length > 0).GroupBy(t => t.Screens[0]))
        {
            Target t = group.FirstOrDefault(x => x.Guard == null) ?? group.First();
            InputResult r = input.Tap(t, t.Screens[0], "test");
            tried++;
            bool expected = r.Refusal == Refusal.NoTapScreen || (t.Guard != null && r.Refusal == Refusal.GuardOff);
            if (r.Ok || !expected) { wrongReason++; Check(false, t.Name + " on the update page was not refused as a no-tap screen (" + r + ")"); }
        }
        Check(tried > 20 && wrongReason == 0, "a target of every screen is refused on the update page as a no-tap screen (" + tried + " screens)");

        // ---- a target made to sit exactly on Update, or on Support, and claiming to belong to the page: still refused
        foreach (var spot in new[] { new { Name = "Update", Rect = new Rect(380, 865, 320, 90) }, new { Name = "Support", Rect = new Rect(465, 1768, 150, 54) } })
        {
            var fake = new Target("Test.UpdatePage." + spot.Name, new[] { ScreenId.UpdateRequired }, spot.Rect, null);
            InputResult r = input.Tap(fake, ScreenId.UpdateRequired, "test");
            Check(!r.Ok && r.Refusal == Refusal.NoTapScreen, "a target on " + spot.Name + " that claims the page is refused (" + r + ")");
        }

        // ---- manual taps (the phone's screen view) anywhere, the two buttons included
        int points = 0, sent = 0;
        var xs = new[] { 60, 300, 540, 780, 1020 };
        var ys = new[] { 100, 500, 686, 1040, 1300, 1600, 1880 };
        var spots = xs.SelectMany(x => ys.Select(y => new[] { x, y })).Concat(new[] { new[] { 540, 909 }, new[] { 540, 1795 }, new[] { 400, 880 }, new[] { 600, 1780 } });
        foreach (int[] p in spots)
        {
            points++;
            InputResult r = input.TapManual(p[0], p[1], "test");
            if (r.Ok) { sent++; Check(false, "a manual tap at " + p[0] + "," + p[1] + " went through (" + r + ")"); }
        }
        Check(sent == 0 && points > 30, "every manual tap on the page is refused, Update (540,909) and Support (540,1795) included (" + points + " points)");

        // ---- swipes: a corridor that claims the page, and a real list corridor
        var corridor = new Corridor("Test.UpdatePage.Swipe", new[] { ScreenId.UpdateRequired }, new Rect(100, 300, 880, 1400));
        InputResult swipe = input.Swipe(corridor, 540, 1500, 540, 500, 600, ScreenId.UpdateRequired, "test");
        Check(!swipe.Ok && swipe.Refusal == Refusal.NoTapScreen, "a swipe across the page is refused (" + swipe + ")");
        InputResult drag = input.DragCorridor(Catalog.ClanMembers.List, -200, 1500, ScreenId.ClanMembers, "test");
        Check(!drag.Ok, "a list drag on the page is refused (" + drag + ")");
        Check(device.Inputs.Count == 0, "nothing at all reached the device (" + string.Join(" | ", device.Inputs) + ")");

        // ---- the gate is narrow: anything that is not exactly this page is not UpdateRequired, and the navigator taps nothing on it
        var cls = new ScreenClassifier(GameOcr());
        Color blue = Color.FromArgb(0, 102, 255);
        var bp = page.Px(420, 909);
        Color buttonBlue = Color.FromArgb(bp.r, bp.g, bp.b);
        var sp = page.Px(470, 1795);
        Color supportBlue = Color.FromArgb(sp.r, sp.g, sp.b);
        var bg = page.Px(540, 640);
        Color dark = Color.FromArgb(bg.r, bg.g, bg.b);
        Action<string, Frame> notThePage = (what, f) =>
        {
            Classification c = cls.Classify(f);
            Check(c.Id != ScreenId.UpdateRequired, what + " is not UpdateRequired (" + c + ")");
            var d = new FakeDevice(f);
            NavResult nav = new Navigator(UrInput(d)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(UrTouches(d) == 0 && !nav.Arrived, what + ": nothing is tapped (" + nav + "; " + string.Join(" | ", d.Inputs) + ")");
        };
        notThePage("a third blue button lower down", UrDraw(page, g => g.FillRectangle(new SolidBrush(blue), 380, 1200, 320, 90)));
        notThePage("a second blue button beside Update", UrDraw(page, g => g.FillRectangle(new SolidBrush(blue), 130, 870, 200, 80)));
        notThePage("a small blue mark in a corner", UrDraw(page, g => g.FillRectangle(new SolidBrush(blue), 980, 60, 30, 30)));
        notThePage("a pink gem pixel cluster beside Update", UrDraw(page, g => g.FillRectangle(new SolidBrush(Color.FromArgb(235, 60, 150)), 730, 900, 8, 8)));
        notThePage("a red close X in the corner", UrDraw(page, g => { g.FillEllipse(Brushes.Red, 960, 90, 60, 60); g.DrawLine(new Pen(Color.White, 6), 975, 105, 1005, 135); g.DrawLine(new Pen(Color.White, 6), 1005, 105, 975, 135); }));
        notThePage("another title", UrDraw(page, g =>
        {
            g.FillRectangle(new SolidBrush(dark), 120, 640, 840, 90);
            using (var font = new Font("Arial", 46, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("Special offer!", font, Brushes.White, 380, 662);
        }));
        notThePage("an Update button that reads Buy", UrDraw(page, g =>
        {
            g.FillRectangle(new SolidBrush(buttonBlue), 400, 878, 280, 64);
            using (var font = new Font("Arial", 44, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("Buy", font, Brushes.White, 500, 884);
        }));
        notThePage("a Support button that reads Shop", UrDraw(page, g =>
        {
            g.FillRectangle(new SolidBrush(supportBlue), 472, 1774, 136, 44);
            using (var font = new Font("Arial", 30, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("Shop", font, Brushes.White, 504, 1778);
        }));
        notThePage("the page without its Support button", UrDraw(page, g => g.FillRectangle(new SolidBrush(dark), 440, 1750, 200, 90)));
        notThePage("the page with the Update button moved to the side", UrDraw(page, g =>
        {
            using (Bitmap copy = page.ToBitmap()) g.DrawImage(copy, new Rectangle(200, 850, 340, 120), new Rectangle(370, 850, 340, 120), GraphicsUnit.Pixel);
            g.FillRectangle(new SolidBrush(dark), 540, 850, 200, 120);
        }));
    }

    [TestGroup("UpdateRequired")]
    static void UpdateRequiredEngineTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        Frame page = UrFrame(), home = Capture("02-home.png");
        Func<EnRig, int> pushes = r => r.Transport.Posts.Count(p => p.Headers != null && p.Headers.ContainsKey("Title") && (p.Headers["Title"] ?? "").Contains("needs an update"));

        // ---- 05:17 on 2026-11-16: the round starts on the update page. Before 0.3.13 it failed as "an unknown screen" again and again.
        using (var rig = new EnRig(screen: page))
        {
            rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Host.Iterate();
            rig.Host.Notifier.Flush();
            RemoteStatus st = host.GetStatus();
            Check(UrTouches(rig.Device) == 0 && EnCount(rig, "eggs") == 0, "the update page: nothing is tapped and no task runs (" + string.Join(" | ", rig.Device.Inputs) + ")");
            Check(st.State != "error" && (st.Attention ?? "").Contains(EngineHost.UpdateRequiredText), "the round pauses with the clear message, not an error (" + st.State + ": " + st.StateText + " / " + st.Attention + ")");
            Check((st.Activity ?? "").Contains("needs an update"), "the activity line says when it looks again (" + st.Activity + ")");
            Check(pushes(rig) == 1, "the phone is told once (" + pushes(rig) + " of " + rig.Transport.Posts.Count + " messages)");
            Check(!rig.Transport.Posts.Any(p => (p.Body ?? "").Contains("Unknown") || (p.Headers != null && p.Headers.ContainsKey("Title") && (p.Headers["Title"] ?? "").Contains("cannot start"))), "no 'cannot start the game' or 'Unknown' message");
            string[] pictures = Directory.Exists(rig.Link.Input.DiagnosticsFolder) ? Directory.GetFiles(rig.Link.Input.DiagnosticsFolder, "*update-required*.png") : new string[0];
            Check(pictures.Length == 1, "the page is saved to diagnostics once (" + pictures.Length + ")");

            // no spinning: no round before the half hour is up, however often the engine looks
            Check(rig.Pump() == 0, "right after: no further round");
            rig.Advance(TimeSpan.FromMinutes(20));
            Check(rig.Pump() == 0 && UrTouches(rig.Device) == 0, "20 minutes later: still no round, still nothing tapped");
            rig.Advance(TimeSpan.FromMinutes(11));
            int later = rig.Pump();
            st = host.GetStatus();
            Check(later == 1 && UrTouches(rig.Device) == 0 && EnCount(rig, "eggs") == 0, "after 30 minutes: exactly one round looks again and taps nothing (" + later + " rounds)");
            Check(pushes(rig) == 1 && st.State != "error" && (st.Attention ?? "").Contains(EngineHost.UpdateRequiredText), "still one message, still the calm attention (" + pushes(rig) + "; " + st.State + ")");

            // the game was updated by hand: the next round reaches Home, the task runs, the banner goes
            rig.Device.SetFrame(home);
            rig.Advance(TimeSpan.FromMinutes(31));
            rig.Pump();
            st = host.GetStatus();
            Check(EnCount(rig, "eggs") == 1 && string.IsNullOrEmpty(st.Attention) && st.State != "error", "after the update the round reaches Home and the task runs; the attention is gone (" + st.State + ": " + st.Attention + ")");
            Check(UrTouches(rig.Device) == 0, "still nothing tapped (" + string.Join(" | ", rig.Device.Inputs) + ")");
        }

        // ---- Resume looks at once: still on the page = the banner comes back without a second message; updated = the round runs
        using (var rig = new EnRig(screen: page))
        {
            rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Host.Iterate();
            EnExec(rig, "resume");
            Check(rig.Pump() == 1 && UrTouches(rig.Device) == 0 && EnCount(rig, "eggs") == 0, "Resume on the page looks again at once and taps nothing");
            Check(pushes(rig) == 1 && (host.GetStatus().Attention ?? "").Contains(EngineHost.UpdateRequiredText), "the banner is back, no second message (" + pushes(rig) + ")");
            rig.Device.SetFrame(home);
            EnExec(rig, "resume");
            rig.Pump();
            Check(EnCount(rig, "eggs") == 1 && string.IsNullOrEmpty(host.GetStatus().Attention), "updated, then Resume: the round runs at once (" + host.GetStatus().Attention + ")");
        }

        // ---- the page shows up in the middle of a round (the game asked for the update while a task ran): the round stops after that task
        using (var rig = new EnRig())
        {
            rig.Add("eggs", ctx => { rig.Device.SetFrame(page); return TaskOutcome.FromNav(ctx.Nav.GoTo(ScreenId.Pets, new NavOptions { Task = "eggs" })); });
            rig.Add("research");
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Host.Iterate();
            rig.Host.Notifier.Flush();
            RemoteStatus st = host.GetStatus();
            Check(rig.Order.Count > 0 && rig.Order.Last() == "eggs", "no task runs after the one that met the page (order " + string.Join(", ", rig.Order) + ")");
            Check(UrTouches(rig.Device) == 0 && st.State != "error" && (st.Attention ?? "").Contains(EngineHost.UpdateRequiredText) && pushes(rig) == 1,
                "mid-round: nothing tapped, the same calm attention and one message (" + st.State + ": " + st.Attention + "; " + pushes(rig) + ")");
            Check(rig.Pump() == 0, "and no round runs again before the half hour");
        }
    }
}
