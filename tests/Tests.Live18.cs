using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 0.3.23, from the owner's three screenshots of 2026-11-18 (the captures are AA's own diagnostics of that morning, research\live-w17\w18-*.png):
// - the forge panel (09:11, 09:59) flickered between ForgeUpgrade and Unknown: its animated rows (Multiverse squares, Divine stars, Eternal leaves) were
//   read from one pixel, so the panel was not found and its Close was refused. Rows are now read from a patch by majority.
// - the dungeon window after a sweep (09:13, 09:29): reward icons fly over its white body, so it was Unknown and its Close was refused.
// - the offline reward "Collection time: 11h 40m (max)": the bracket was taken for the time, nothing was read, nothing collected.
// - "pressing the red X will leave any screen where a red X is available": an unknown screen with a red X is left with one verified tap of that X.
// - Home "Forge Level 22" with no timer under it: no upgrade is running, so the forge upgrade is brought forward.
// Nothing here touches an emulator.
public static partial class Tests
{
    const string W18ForgeLive1 = "W17:w18-forge-complete-live1.png", W18ForgeLive2 = "W17:w18-forge-complete-live2.png";
    const string W18DungeonTickets = "W17:w18-dungeon-modal-tickets.png", W18DungeonPotions = "W17:w18-dungeon-modal-potions.png";
    const string W18HomeIdle = "W17:w18-home-forge-idle.png";

    static Frame L18Draw(string file, Action<Graphics> draw)
    {
        using (Bitmap bmp = GameFrame(file).ToBitmap())
        using (Graphics g = Graphics.FromImage(bmp))
        {
            draw(g);
            return Frame.FromBitmap(bmp);
        }
    }

    /// <summary>The live forge panel with its table and title painted over: a screen Anvil Aide does not know, with the panel's red X at y 1735.</summary>
    static Frame L18UnknownWithX(Action<Graphics> more = null)
    {
        return L18Draw(W18ForgeLive2, g =>
        {
            g.FillRectangle(new SolidBrush(Color.FromArgb(120, 90, 60)), 60, 150, 960, 1450);
            if (more != null) more(g);
        });
    }

    static bool L18OnX(int x, int y) { return Math.Abs(x - 540) <= 50 && Math.Abs(y - 1735) <= 44; }

    [TestGroup("Live18ForgeRows")]
    static void Live18ForgeRowsTests()
    {
        foreach (string file in new[] { W18ForgeLive1, W18ForgeLive2, W18ForgeComplete })
        {
            Frame frame = GameFrame(file);
            var facts = new FrameFacts(frame, null);
            ForgeGeometry g = ForgeGeometry.Find(frame, facts.CloseButtonY);
            Check(g != null && g.TableRows == 10 && g.TableTop >= 490 && g.TableTop <= 510 && g.TableBottom >= 1230 && g.TableBottom <= 1250,
                file + ": the animated table reads as its ten whole rows (" + (g == null ? "none" : g.TableRows + " rows, " + g.TableTop + ".." + g.TableBottom) + ")");
            Check(g != null && g.HasAction && g.ActionBlue, file + ": the blue Upgrade button is found (" + (g == null ? "" : g.Action.ToString()) + ")");
        }
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: the rest is skipped)"); return; }
        var cls = new ScreenClassifier(GameOcr());
        foreach (string file in new[] { W18ForgeLive1, W18ForgeLive2 })
        {
            Frame frame = GameFrame(file);
            Classification c = cls.Classify(frame);
            Check(c.Id == ScreenId.ForgeUpgrade && c.Confidence >= ScreenClassifier.Trusted, file + " is ForgeUpgrade (" + c + ")");
            ForgePanelInfo info = Readers.ForgePanel(frame, GameOcr());
            Check(info.State == ForgePanelState.Complete && info.Level == 22, file + ": Complete, level 22 (" + info.State + ", " + info.Level + ")");
        }
    }

    [TestGroup("Live18DungeonModal")]
    static void Live18DungeonModalTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        var cls = new ScreenClassifier(GameOcr());
        foreach (string file in new[] { W18DungeonTickets, W18DungeonPotions })
        {
            Classification c = cls.Classify(GameFrame(file));
            Check(c.Id == ScreenId.DungeonModal, file + ": the dungeon window with reward icons over its body is DungeonModal (" + c + ")");
            Frame dark = L18Draw(file, g => g.FillRectangle(new SolidBrush(Color.FromArgb(30, 30, 40)), 60, 300, 960, 1300));
            Check(cls.Classify(dark).Id != ScreenId.DungeonModal, file + ": with its body painted over it is not DungeonModal");
        }
    }

    [TestGroup("Live18OfflineMax")]
    static void Live18OfflineMaxTests()
    {
        TimeSpan t; bool max;
        Check(Readers.TryCollectionTime("Collection time: 11h 40m (max)", out t, out max) && t == new TimeSpan(11, 40, 0) && max, "'11h 40m (max)' reads 11h 40m, at max (" + t + ", " + max + ")");
        Check(Readers.TryCollectionTime("Collection time: 11h 40m (rnax", out t, out max) && t == new TimeSpan(11, 40, 0) && max, "'(rnax' (OCR) is the max mark too");
        Check(Readers.TryCollectionTime("Collection time 11h 40m (max)", out t, out max) && t == new TimeSpan(11, 40, 0) && max, "without the colon it still reads");
        Check(Readers.TryCollectionTime("Collection time: Ilh 40m (max)", out t, out max) && t == new TimeSpan(11, 40, 0) && max, "'Ilh' (OCR's 11h) reads 11h (" + t + ")");
        Check(Readers.TryCollectionTime("Collection time: 1h l5m", out t, out max) && t == new TimeSpan(1, 15, 0), "'l5m' reads 15m (" + t + ")");
        Check(Readers.TryCollectionTime("Collection time: 6h 39m", out t, out max) && t == new TimeSpan(6, 39, 0) && !max, "no mark: not at max");
        Check(Readers.TryCollectionTime("Collection time: 11h 40m (max)", out t) && t == new TimeSpan(11, 40, 0), "the two-argument read gives the time too");
        Check(!Readers.TryCollectionTime("(max)", out t, out max), "a lone '(max)' is not a time");

        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the popup tests are skipped"); return; }
        Frame basePopup = GameFrame("00-launch.png");
        Frame maxPopup = PaintText(basePopup, new Rect(200, 538, 680, 46), "Collection time: 11h 40m (max)", OfflineHeaderBg, Color.FromArgb(40, 235, 40), 27f);
        OfflineRewardInfo r = Readers.OfflineReward(maxPopup, ocr);
        Check(r.CollectionTime == new TimeSpan(11, 40, 0) && r.AtMax && r.Collectable, "the repainted popup reads 11h 40m at max (" + r.CollectionTime + ", " + r.AtMax + "; " + string.Join("; ", r.Notes) + ")");

        // only when full: the "(max)" popup is collected at once, without the one-minute watch, and its cap is learned
        const string home = "02-home.png", collected = "01-home.png";
        CoreSim sim = new CoreSim("popup");
        sim.Frame("popup", () => maxPopup);
        sim.Link(home, Catalog.Home.OfflineHammer, "popup").Link("popup", Catalog.OfflineReward.Collect, collected)
            .Link("popup", Catalog.OfflineReward.Close, home).Link(collected, Catalog.OfflineReward.Close, home);
        CoreEnv env = NewCore(sim, false, s => s.Rewards.OnlyWhenFull = true);
        DateTime start = env.Sim.Clock.Now;
        TaskOutcome o = new RewardsTask().Run(env.Ctx);
        Check(o.Status == TaskStatus.Done && Join(env.Taps) == "OfflineReward.Collect > OfflineReward.Close" && env.Sim.State == home,
            "Only when full: a reward marked (max) is collected, then closed (" + o.Status + ": " + o.Summary + "; " + Join(env.Taps) + ")");
        Check((env.Sim.Clock.Now - start).TotalSeconds < RewardsTask.FullCheckWait.TotalSeconds, "...at once, without watching it for a minute");
        Check(o.Summary.Contains("max"), "...and the summary says it was marked max (" + o.Summary + ")");
        OfflineRewardStatus st = env.Ctx.Knowledge.OfflineReward;
        Check(st != null && st.CapMinutes == 700 && st.CollectedFull, "the cap (11h 40m) is learned and the full collection noted (" + (st == null ? "none" : st.CapMinutes + "") + ")");
        TasksSafe("Rewards only when full (max)", env);
    }

    [TestGroup("Live18RedX")]
    static void Live18RedXTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        var cls = new ScreenClassifier(GameOcr());
        Frame unknown = L18UnknownWithX();
        var facts = new FrameFacts(unknown, null);
        Check(cls.Classify(unknown).Id == ScreenId.Unknown && facts.CloseButtonY >= 1700 && facts.CloseButtonY <= 1770, "the painted panel is Unknown with its red X at y " + facts.CloseButtonY);
        Frame home = GameFrame(W16Home);

        {   // the X leaves it, then the walk carries on
            var sd = new ScriptedDevice(unknown);
            sd.OnTap = (x, y, d) => { if (L18OnX(x, y)) d.Script = n => home; };
            NavResult nav = new Navigator(AnnInput(sd)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(nav.Arrived && sd.Taps.Count == 1 && nav.LeftByRedX == 1 && L18OnX(int.Parse(sd.Taps[0].Split(',')[0]), int.Parse(sd.Taps[0].Split(',')[1])),
                "an unknown screen with a red X: one tap on the X, then Home (" + nav + "; taps " + string.Join(" ", sd.Taps) + ")");
        }
        {   // the same screen stays: the X is not tapped again
            var sd = new ScriptedDevice(unknown);
            NavResult nav = new Navigator(AnnInput(sd)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(!nav.Arrived && nav.Blocker == Blocker.Stuck && sd.Taps.Count == 1, "an unknown screen that stays after its X: tapped once only (" + nav + "; taps " + sd.Taps.Count + ")");
        }
        {   // dry run
            var sd = new ScriptedDevice(unknown);
            var input = AnnInput(sd); input.DryRun = true;
            new Navigator(input).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(sd.Taps.Count == 0, "dry run: nothing is sent");
        }
        {   // switched off
            var sd = new ScriptedDevice(unknown);
            new Navigator(AnnInput(sd)).GoTo(ScreenId.Home, new NavOptions { Task = "round", LeaveUnknownByRedX = false });
            Check(sd.Taps.Count == 0, "with LeaveUnknownByRedX off nothing is tapped");
        }
        {   // a pink gem next to the X
            Frame gem = L18UnknownWithX(g => g.FillEllipse(new SolidBrush(Color.FromArgb(255, 60, 200)), 600, 1715, 36, 36));
            var sd = new ScriptedDevice(gem);
            new Navigator(AnnInput(sd)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(sd.Taps.Count == 0, "a pink gem next to the X: nothing is tapped (" + string.Join(" ", sd.Taps) + ")");
        }
        {   // a red circle without the white cross
            Frame plain = L18UnknownWithX(g => g.FillRectangle(new SolidBrush(Color.FromArgb(220, 40, 40)), 512, 1707, 56, 56));
            var sd = new ScriptedDevice(plain);
            InputResult x = AnnInput(sd).TapCloseX(new FrameFacts(plain, null).CloseButtonY, -1, "round");
            Check(!x.Ok && sd.Taps.Count == 0, "a red circle with no white cross is refused (" + x.Reason + ")");
        }
        {   // a known screen is not closed this way
            var sd = new ScriptedDevice(GameFrame(W18ForgeLive2));
            InputResult x = AnnInput(sd).TapCloseX(1735, -1, "round");
            Check(!x.Ok && x.Refusal == Refusal.WrongScreen && sd.Taps.Count == 0, "the known forge panel is refused by TapCloseX (" + x.Refusal + ": " + x.Reason + ")");
        }
        {   // a known popup with a Yes / Buy button is not unknown: the Defeat popup is still closed by its Okay, never by a red X path
            var sd = new ScriptedDevice(GameFrame(W17Defeat));
            InputResult x = AnnInput(sd).TapCloseX(1735, -1, "round");
            Check(!x.Ok && sd.Taps.Count == 0, "the Defeat popup is refused by TapCloseX (" + x.Reason + ")");
        }
    }

    [TestGroup("Live18HomeForge")]
    static void Live18HomeForgeTests()
    {
        Check(EngineHost.ForgeTimerExpected(null) && EngineHost.ForgeTimerExpected(new ForgeUpgradeStatus { State = "inProgress" }), "a missing timer is news when an upgrade was running or nothing is known");
        Check(!EngineHost.ForgeTimerExpected(new ForgeUpgradeStatus { State = "waiting" }) && !EngineHost.ForgeTimerExpected(new ForgeUpgradeStatus { State = "needed" }),
            "...but not while the forge waits for crowns, or once it is already flagged");
        Check(!EngineHost.NoForgeTimer(new HomeForgeInfo { Level = 22, TimerUnreadable = true }) && !EngineHost.NoForgeTimer(new HomeForgeInfo()), "an unreadable timer or an unread level is not 'no timer'");
        IOcr ocr = GameOcr();
        if (ocr == null) { Console.WriteLine("  (Windows OCR unavailable: the rest is skipped)"); return; }
        HomeForgeInfo idle = Readers.HomeForge(GameFrame(W18HomeIdle), ocr);
        Check(EngineHost.NoForgeTimer(idle) && idle.Level == 22, "The owner's Home capture: Forge Level 22 with no timer (" + idle.Level + ", " + idle.Timer + ", " + string.Join("; ", idle.Notes) + ")");
        Check(!EngineHost.NoForgeTimer(Readers.HomeForge(FgHomeTimer(), ocr)), "Home with a running timer is not 'no timer'");

        foreach (string before in new[] { "inProgress", "waiting" })
        {
            using (var rig = new EnRig(s => { s.Automation.PassiveWatch = false; s.Automation.Rewards.CollectOffline = false; s.Automation.ForgeUpgrade.Enabled = true; }, screen: GameFrame(W18HomeIdle)))
            {
                var seen = new List<string>();
                rig.Add("ownCard", c => TaskOutcome.Done("read", c.Clock.UtcNow.AddMinutes(30)));
                EnTask fu = rig.Add("forgeUpgrade", c =>
                {
                    seen.Add(c.Knowledge.ForgeUpgrade == null ? "none" : c.Knowledge.ForgeUpgrade.State);
                    c.Knowledge.ForgeUpgrade = new ForgeUpgradeStatus { ObservedUtc = c.Clock.UtcNow, Level = 22, State = before };
                    return TaskOutcome.Done("looked", c.Clock.UtcNow.AddHours(6));
                });
                var host = rig.Create();
                EnExec(rig, "start");
                rig.Pump();
                int first = fu.Runs.Count;
                rig.Advance(TimeSpan.FromMinutes(40));
                rig.Pump();
                if (before == "inProgress")
                    Check(fu.Runs.Count == first + 1 && seen.Last() == "needed" && rig.Device.Taps().Count == 0,
                        "an upgrade thought running, Home shows no timer: the forge upgrade runs in the next round, flagged 'needed', with no tap of its own (runs " + string.Join(",", seen) + ")");
                else
                    Check(fu.Runs.Count == first, "the forge waiting for crowns: no timer is expected, so nothing is brought forward (runs " + fu.Runs.Count + ")");
            }
        }
    }
}
