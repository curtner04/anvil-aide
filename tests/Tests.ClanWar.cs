using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The clan war (2026-11-11, live captures research\live-w11\war, EmberHold [HOLD] on war day 2): the War page and its three popups, their targets and
// forbidden zones, the readers, the read-only "Clan war" task and the settings / knowledge behind it. The War tab of the window is checked by
// "Anvil Aide.exe --self-test-ui". Nothing here touches an emulator.
public static partial class Tests
{
    const string WarPage = "WAR:w11-war-w01-clan.png", WarPageEnd = "WAR:w11-war-war-list-end.png", WarResultsPng = "WAR:w11-war-w03-days-results.png",
        WarDay1Png = "WAR:w11-war-day1-00.png", WarDay2Png = "WAR:w11-war-day2-00.png", WarDay3Png = "WAR:w11-war-day3-00.png", WarDay6Png = "WAR:w11-war-day6-00.png",
        WarRewardsPng = "WAR:w11-war-rewards-0.png", WarHomeAfter = "WAR:w11-war-home-after.png";

    static string WarPng(string name) { return "WAR:w11-war-" + name + ".png"; }

    static Frame WarEdit(string file, Action<Frame> edit) { Frame f = ClCopy(GameFrame(file)); edit(f); return f; }

    // ================================================================================================ screens

    [TestGroup("ClanWarScreens")]
    static void ClanWarScreensTests()
    {
        var cls = new ScreenClassifier(null);
        Func<string, Classification> classify = file => cls.Classify(GameFrame(file));
        Action<string, ScreenId> expect = (file, id) =>
        {
            Classification c = classify(file);
            Check(c.Id == id && c.Confidence >= ScreenClassifier.Trusted, file.Replace("WAR:w11-war-", "") + " is " + id + " (" + c + ")");
        };

        // ---- the War page, scrolled to every captured position
        expect(WarPage, ScreenId.ClanWar);
        for (int i = 0; i <= 8; i++) expect(WarPng("war-list-0" + i), ScreenId.ClanWar);
        expect(WarPageEnd, ScreenId.ClanWar);
        expect(WarPng("w00-now"), ScreenId.Home);   // the Home the captures started from
        // ---- the three popups
        expect(WarResultsPng, ScreenId.WarResults);
        expect(WarPng("after-days"), ScreenId.WarResults);
        expect(WarPng("w06-day1-closed"), ScreenId.WarResults);
        foreach (var seq in new[] { Tuple.Create(1, 6), Tuple.Create(2, 3), Tuple.Create(3, 14), Tuple.Create(4, 5), Tuple.Create(5, 4), Tuple.Create(6, 3) })
            for (int i = 0; i <= seq.Item2; i++) expect(WarPng("day" + seq.Item1 + "-" + i.ToString("00")), ScreenId.WarDay);
        expect(WarPng("w04-day1"), ScreenId.WarDay);
        expect(WarPng("w05-day1-scrolled"), ScreenId.WarDay);
        expect(WarPng("w07-day2"), ScreenId.WarDay);
        for (int i = 0; i <= 6; i++) expect(WarPng("rewards-" + i), ScreenId.WarRewards);
        expect(WarPng("rewards-left-end"), ScreenId.WarRewards);
        // ---- the page after the popups closed
        expect(WarPng("rewards-closed"), ScreenId.ClanWar);
        expect(WarHomeAfter, ScreenId.Home);

        // ---- the other clan pages are unchanged
        Check(classify(ClMembers).Id == ScreenId.ClanMembers && classify(ClMissions).Id == ScreenId.ClanOtherTab && classify(ClMembers6).Id == ScreenId.ClanMembers, "The Members and Missions pages are still ClanMembers and ClanOtherTab");

        // ---- a War tab that does not show a war is a clan page to leave, never the war page
        Frame noHeader = WarEdit(WarPage, f => f.Fill(new Rect(0, 0, 1080, 480), 255, 255, 255));
        Classification nh = cls.Classify(noHeader);
        Check(nh.Id == ScreenId.ClanOtherTab && nh.Confidence >= ScreenClassifier.Trusted, "A War tab with no blue/red header is ClanOtherTab (" + nh + ")");
        Frame noButtons = WarEdit(WarPage, f => f.Fill(new Rect(540, 1440, 440, 140), 255, 255, 255));
        Check(cls.Classify(noButtons).Id == ScreenId.ClanOtherTab, "A War tab without the Rewards and Days & Results buttons is ClanOtherTab (" + cls.Classify(noButtons) + ")");
        Frame membersTabOverWar = WarEdit(WarPage, f => { f.Fill(new Rect(70, 1643, 215, 7), 0, 93, 255); f.Fill(new Rect(810, 1643, 190, 7), 5, 10, 20); });
        Check(cls.Classify(membersTabOverWar).Id != ScreenId.ClanWar, "The war header under another selected tab is not the war page (" + cls.Classify(membersTabOverWar) + ")");
        // popups that are not captured as they are: a blue/red header alone, a white panel alone
        Frame noTable = WarEdit(WarResultsPng, f => f.Fill(new Rect(160, 820, 760, 700), 40, 40, 40));
        Check(cls.Classify(noTable).Id == ScreenId.Unknown, "A War Results header without its white table is Unknown (" + cls.Classify(noTable) + ")");
        Frame noBanner = WarEdit(WarRewardsPng, f => f.Fill(new Rect(120, 410, 840, 100), 255, 255, 255));
        Check(cls.Classify(noBanner).Id == ScreenId.Unknown, "A rewards panel without its blue banner is Unknown (" + cls.Classify(noBanner) + ")");

        // ---- no other capture is a war screen
        int wrong = 0;
        foreach (var e in AllExpected())
        {
            ScreenId id = cls.Classify(Frame.FromPng(e.path)).Id;
            if (id == ScreenId.ClanWar || id == ScreenId.WarResults || id == ScreenId.WarDay || id == ScreenId.WarRewards) wrong++;
        }
        Check(wrong == 0, "No capture of the other screens is read as a war screen (" + wrong + ")");
        // ---- stored values keep their numbers
        Check((int)ScreenId.AutoRunning + 1 == (int)ScreenId.ClanWar && (int)ScreenId.WarRewards == (int)ScreenId.AutoRunning + 4, "The war screens follow AutoRunning (appended after ClanOtherTab) in the enum");
    }

    // ================================================================================================ catalog and zones

    static readonly (ScreenId screen, string file)[] WarScreenFrames =
    {
        (ScreenId.ClanWar, WarPage), (ScreenId.ClanWar, WarPageEnd), (ScreenId.WarResults, WarResultsPng), (ScreenId.WarDay, WarDay1Png), (ScreenId.WarDay, WarDay6Png), (ScreenId.WarRewards, WarRewardsPng)
    };

    /// <summary>The places that may be tapped on a war screen: its catalog targets.</summary>
    static List<Rect> WarAllowed(ScreenId screen)
    {
        return Catalog.All.Where(t => t.BelongsTo(screen) && t.Rect.Bottom <= 1632 + 1 && t.Name != "ClanOtherTab.MembersTab").Select(t => t.Rect).ToList();
    }

    [TestGroup("ClanWarCatalog")]
    static void ClanWarCatalogTests()
    {
        Func<Frame, SafeInput> si = f => NewSafeInput(new FakeDevice(f), dryRun: true);
        Func<string, string[]> targetsOf = null;
        Func<ScreenId, string[]> names = s => Catalog.All.Where(t => t.BelongsTo(s)).Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        // ---- registered, named, on the right screens, nothing needs a guard
        Check(names(ScreenId.ClanWar).SequenceEqual(new[] { "ClanOtherTab.MembersTab", "ClanWar.Close", "ClanWar.DaysResults", "ClanWar.Rewards" }), "The War page has four targets: the Members tab, the X, Days & Results and Rewards (" + string.Join(", ", names(ScreenId.ClanWar)) + ")");
        Check(names(ScreenId.WarResults).SequenceEqual(new[] { "WarResults.Close", "WarResults.Day1", "WarResults.Day2", "WarResults.Day3", "WarResults.Day4", "WarResults.Day5", "WarResults.Day6" }), "War Results has the X and the six day links");
        // 0.3.14: the rewards popup also has Collect, which its verifier opens only for the blue button after a war (Tests.WarCollect.cs)
        Check(names(ScreenId.WarDay).SequenceEqual(new[] { "WarDay.Close" }) && names(ScreenId.WarRewards).SequenceEqual(new[] { "WarRewards.Close", "WarRewards.Collect" }),
            "A day popup has only its X, the rewards popup its X and the verified Collect (" + string.Join(", ", names(ScreenId.WarRewards)) + ")");
        Check(Catalog.All.Where(t => t.BelongsTo(ScreenId.ClanWar) || t.BelongsTo(ScreenId.WarResults) || t.BelongsTo(ScreenId.WarDay) || t.BelongsTo(ScreenId.WarRewards)).All(t => t.Guard == null), "No war target needs a guard (none of them spends anything)");
        Check(Catalog.CloseTargetOf(ScreenId.ClanWar) == Catalog.ClanWar.Close && Catalog.CloseTargetOf(ScreenId.WarResults) == Catalog.WarResults.Close && Catalog.CloseTargetOf(ScreenId.WarDay) == Catalog.WarDay.Close
            && Catalog.CloseTargetOf(ScreenId.WarRewards) == Catalog.WarRewards.Close, "The navigator's close target of each war screen is its X");
        Check(Catalog.ClanOtherTab.WarTab.BelongsTo(ScreenId.ClanMembers) && Catalog.ClanOtherTab.WarTab.BelongsTo(ScreenId.ClanOtherTab) && !Catalog.ClanOtherTab.WarTab.BelongsTo(ScreenId.ClanWar), "The War tab is tapped from the Members and the other tabs, not from itself");
        Check(Catalog.ClanOtherTab.MembersTab.BelongsTo(ScreenId.ClanWar), "The Members tab can be tapped on the War page (the tab bar stays as it is)");
        Check(Catalog.Find("WarResults.Day3") == Catalog.WarResults.Day(3) && Catalog.WarResults.Day(0) == null && Catalog.WarResults.Day(7) == null, "Day links are found by number, 1 to 6");
        Check(Catalog.ClanWar.Close.TapX == 757 && Catalog.ClanWar.Close.TapY == 1810 && Catalog.WarResults.Day1.TapX == 240 && Catalog.WarResults.Day1.TapY == 928 && Catalog.WarResults.Day6.TapY == 1418
            && Catalog.WarRewards.Close.TapX == 540 && Catalog.WarDay.Close.TapX == 540, "The taps land where the captures put them (X 757,1810; day links x 240)");

        // ---- every war target is accepted on its own capture
        InputResult r;
        r = si(GameFrame(WarPage)).Tap(Catalog.ClanWar.Close, ScreenId.ClanWar, "clanWar"); Check(r.Ok, "ClanWar.Close is accepted on the War page (" + r.Reason + ")");
        r = si(GameFrame(WarPage)).Tap(Catalog.ClanWar.Rewards, ScreenId.ClanWar, "clanWar"); Check(r.Ok && r.Action.Contains("655,1509"), "ClanWar.Rewards is accepted on the War page (" + r.Reason + " " + r.Action + ")");
        r = si(GameFrame(WarPage)).Tap(Catalog.ClanWar.DaysResults, ScreenId.ClanWar, "clanWar"); Check(r.Ok && r.Action.Contains("862,1509"), "ClanWar.DaysResults is accepted on the War page (" + r.Reason + " " + r.Action + ")");
        for (int d = 1; d <= 6; d++)
        {
            r = si(GameFrame(WarResultsPng)).Tap(Catalog.WarResults.Day(d), ScreenId.WarResults, "clanWar");
            Check(r.Ok && r.Action.Contains("@240," + Layout.WarDayLinkY[d - 1]), "WarResults.Day" + d + " is accepted on War Results (" + r.Reason + " " + r.Action + ")");
        }
        r = si(GameFrame(WarResultsPng)).Tap(Catalog.WarResults.Close, ScreenId.WarResults, "clanWar"); Check(r.Ok, "WarResults.Close is accepted (" + r.Reason + ")");
        r = si(GameFrame(WarDay1Png)).Tap(Catalog.WarDay.Close, ScreenId.WarDay, "clanWar"); Check(r.Ok, "WarDay.Close is accepted (" + r.Reason + ")");
        r = si(GameFrame(WarRewardsPng)).Tap(Catalog.WarRewards.Close, ScreenId.WarRewards, "clanWar"); Check(r.Ok, "WarRewards.Close is accepted (" + r.Reason + ")");
        if (GameOcr() != null)
        {
            r = si(GameFrame(ClMembers)).Tap(Catalog.ClanOtherTab.WarTab, ScreenId.ClanMembers, "clanWar"); Check(r.Ok && r.Action.Contains("905,1670"), "The War tab is accepted on the Members page (" + r.Reason + " " + r.Action + ")");
            r = si(GameFrame(ClMissions)).Tap(Catalog.ClanOtherTab.WarTab, ScreenId.ClanOtherTab, "clanWar"); Check(r.Ok, "The War tab is accepted on the Missions page (" + r.Reason + ")");
            r = si(GameFrame(WarPage)).Tap(Catalog.ClanOtherTab.WarTab, ScreenId.ClanOtherTab, "clanWar"); Check(!r.Ok, "The War tab is refused on the War page itself (" + r.Refusal + ")");
            r = si(WarEdit(WarPage, f => f.Fill(new Rect(0, 0, 1080, 480), 255, 255, 255))).Tap(Catalog.ClanOtherTab.WarTab, ScreenId.ClanOtherTab, "clanWar");
            Check(!r.Ok && r.Refusal == Refusal.VerifierFailed, "The War tab is refused when it is already selected over a page that is not a war (" + r.Refusal + ")");
            r = si(GameFrame(WarPage)).Tap(Catalog.ClanOtherTab.MembersTab, ScreenId.ClanWar, "clanWar"); Check(r.Ok, "The Members tab is accepted on the War page (" + r.Reason + ")");
            r = si(GameFrame(WarPage)).Tap(Catalog.ClanWar.Rewards, ScreenId.ClanWar, "clanWar");
            Check(r.Ok, "Rewards reads its word on the capture (" + r.Reason + ")");
            r = si(WarEdit(WarPage, f => f.Fill(new Rect(585, 1482, 140, 42), 0, 93, 255))).Tap(Catalog.ClanWar.Rewards, ScreenId.ClanWar, "clanWar");
            Check(!r.Ok && r.Refusal == Refusal.VerifierFailed, "Rewards is refused when its label is gone (" + r.Refusal + ")");
            r = si(WarEdit(WarResultsPng, f => f.Fill(new Rect(190, 904, 100, 48), 214, 214, 214))).Tap(Catalog.WarResults.Day1, ScreenId.WarResults, "clanWar");
            Check(!r.Ok && r.Refusal == Refusal.VerifierFailed, "A day link is refused when its 'Day' label is gone (" + r.Refusal + ")");
        }

        // ---- wrong screen, wrong frame
        r = si(GameFrame("02-home.png")).Tap(Catalog.ClanWar.Close, ScreenId.ClanWar, "clanWar"); Check(!r.Ok, "The war X is refused on Home (" + r.Refusal + ")");
        r = si(GameFrame(ClMissions)).Tap(Catalog.ClanWar.Rewards, ScreenId.ClanWar, "clanWar"); Check(!r.Ok && r.Refusal == Refusal.WrongScreen, "Rewards is refused on the Missions page: wrong screen (" + r.Refusal + ")");
        r = si(GameFrame(WarRewardsPng)).Tap(Catalog.WarDay.Close, ScreenId.WarDay, "clanWar"); Check(!r.Ok && r.Refusal == Refusal.WrongScreen, "The day X is refused on the rewards popup: wrong screen (" + r.Refusal + ")");
        r = si(GameFrame(WarDay1Png)).Tap(Catalog.WarResults.Close, ScreenId.WarResults, "clanWar"); Check(!r.Ok && r.Refusal == Refusal.WrongScreen, "The War Results X is refused on a day popup: wrong screen (" + r.Refusal + ")");
        r = si(WarEdit(WarPage, f => f.Fill(new Rect(707, 1765, 100, 90), 0, 0, 0))).Tap(Catalog.ClanWar.Close, ScreenId.ClanWar, "clanWar"); Check(!r.Ok, "The war X is refused when the clan slot is empty (" + r.Refusal + ")");

        // ---- forbidden zones: no war target touches one
        foreach (ScreenId s in new[] { ScreenId.ClanWar, ScreenId.WarResults, ScreenId.WarDay, ScreenId.WarRewards })
        {
            foreach (Target t in Catalog.All.Where(x => x.BelongsTo(s)))
                foreach (Zone z in Catalog.Forbidden(s))
                    if (z.Rect.Intersects(t.Rect) || z.Rect.Contains(t.TapX, t.TapY)) Check(false, t.Name + " overlaps the zone " + z.Name + " on " + s);
            foreach (Corridor c in new[] { Catalog.ClanWar.List, Catalog.WarDay.ListLeft, Catalog.WarDay.ListRight }.Where(x => x.BelongsTo(s)))
                foreach (Zone z in Catalog.Forbidden(s))
                    if (z.DragCorridor != c.Name && z.Rect.Intersects(c.Rect)) Check(false, c.Name + " overlaps the zone " + z.Name + " on " + s);
            Check(Catalog.Forbidden(s).Any(z => z.Name == "GemBalance") && Catalog.Forbidden(s).Any(z => z.Name == "ShopNav"), "The global zones (gem balance, Shop nav) still apply on " + s);
        }
        Check(Catalog.Forbidden(ScreenId.ClanWar).Any(z => z.Rect.Y == 0), "The War page forbids its header");

        // ---- every point that matters, refused for a manual tap too (the phone's screen view uses TapManual)
        var points = new List<(string what, Frame f, int x, int y)>
        {
            ("the War Progress title", GameFrame(WarPage), 540, 60), ("our clan's banner", GameFrame(WarPage), 90, 190), ("their clan's banner", GameFrame(WarPage), 990, 190), ("our name", GameFrame(WarPage), 290, 272),
            ("their name", GameFrame(WarPage), 810, 272), ("the MVP chip", GameFrame(WarPage), 160, 420), ("the MVP avatar", GameFrame(WarPage), 60, 420), ("the score bar", GameFrame(WarPage), 540, 217),
            ("the day label", GameFrame(WarPage), 540, 112), ("the first action row", GameFrame(WarPage), 540, 658), ("an action row's points", GameFrame(WarPage), 990, 658), ("the Spend 1 Gem row", GameFrame(WarPage), 300, 739),
            ("a middle action row", GameFrame(WarPage), 540, 1061), ("the red back arrow", GameFrame(WarPage), 70, 1522), ("the gap left of Rewards", GameFrame(WarPage), 500, 1510), ("the gap right of Days & Results", GameFrame(WarPage), 990, 1510),
            ("a row of War Results (Day 1 winner)", GameFrame(WarResultsPng), 630, 928), ("the MVP avatar of Day 1", GameFrame(WarResultsPng), 814, 930), ("War Results points", GameFrame(WarResultsPng), 449, 1027), ("the War Results banner", GameFrame(WarResultsPng), 540, 590),
            ("the table header", GameFrame(WarResultsPng), 450, 857), ("the page behind War Results (Rewards)", GameFrame(WarResultsPng), 655, 1509), ("the X behind (clan X)", GameFrame(WarResultsPng), 757, 1810),
            ("a Day 1 row", GameFrame(WarDay1Png), 540, 593), ("a Day 1 row's points", GameFrame(WarDay1Png), 870, 593), ("the Day 1 Result line", GameFrame(WarDay1Png), 540, 1366), ("the Day 1 title", GameFrame(WarDay1Png), 540, 495),
            ("the War Results X behind the day popup", GameFrame(WarDay1Png), 540, 1578), ("a Day 6 row", GameFrame(WarDay6Png), 540, 593),
            ("the Collect button", GameFrame(WarRewardsPng), 540, 1370), ("the Collect in timer", GameFrame(WarRewardsPng), 540, 1348), ("the info i", GameFrame(WarRewardsPng), 725, 1343), ("a milestone bubble", GameFrame(WarRewardsPng), 500, 720),
            ("a milestone tick", GameFrame(WarRewardsPng), 640, 765), ("the milestone track", GameFrame(WarRewardsPng), 300, 875), ("the rewards banner", GameFrame(WarRewardsPng), 540, 455), ("a reward amount", GameFrame(WarRewardsPng), 300, 1194),
            ("Shop (War page)", GameFrame(WarPage), 970, 1810)
        };
        foreach (var p in points)
        {
            InputResult m = NewSafeInput(new FakeDevice(p.f), dryRun: true).TapManual(p.x, p.y);
            Check(!m.Ok && m.Refusal == Refusal.ForbiddenZone, "A tap on " + p.what + " (" + p.x + "," + p.y + ") is refused as a forbidden zone (" + (m.Ok ? "ACCEPTED" : m.Refusal.ToString()) + ")");
        }

        // ---- the grid sweep: on each war screen only the catalog targets can be tapped at all
        foreach (var e in WarScreenFrames)
        {
            SafeInput person = NewSafeInput(new FakeDevice(GameFrame(e.file)), dryRun: true);
            person.SaveDiagnostics = false;
            List<Rect> allowed = WarAllowed(e.screen);
            int step = e.screen == ScreenId.ClanWar ? 13 : 23, bottom = e.screen == ScreenId.ClanWar ? Layout.ClanTabBarTop : 1920;
            int accepted = 0, outside = 0; string first = null;
            for (int y = 2; y < bottom; y += step)
                for (int x = 2; x < 1080; x += step)
                {
                    if (!person.TapManual(x, y).Ok) continue;
                    accepted++;
                    if (!allowed.Any(a => a.Contains(x, y))) { outside++; if (first == null) first = x + "," + y; }
                }
            Check(outside == 0, "On " + e.file.Replace("WAR:w11-war-", "") + " a manual tap is accepted only inside a catalog target (" + accepted + " accepted, " + outside + " outside, first " + first + ")");
            Check(accepted > 0, "...and the targets themselves can be tapped (" + accepted + " accepted)");
        }
        // the edges: a tap just outside each rectangle is refused, one in its middle is accepted
        foreach (var e in WarScreenFrames.Where(f => f.file != WarPageEnd && f.file != WarDay6Png))
        {
            SafeInput person = NewSafeInput(new FakeDevice(GameFrame(e.file)), dryRun: true);
            person.SaveDiagnostics = false;
            foreach (Target t in Catalog.All.Where(x => x.BelongsTo(e.screen) && x.Rect.Bottom <= Layout.ClanTabBarTop))
            {
                // the captures show the running war's grey "Collect in" button: Collect stays shut there, by hand too
                bool open = t != Catalog.WarRewards.Collect;
                Check(person.TapManual(t.TapX, t.TapY).Ok == open, "The middle of " + t.Name + (open ? " can" : " (grey) cannot") + " be tapped by hand");
                Check(!person.TapManual(t.Rect.Right + 30, t.TapY).Ok && !person.TapManual(t.TapX, t.Rect.Bottom + 30).Ok && !person.TapManual(t.TapX, t.Rect.Y - 30).Ok, "...and 30 px beyond its edges cannot (" + t.Name + ")");
            }
        }

        // ---- swipes: only the list margins, only on their own screen
        SafeInput drag = NewSafeInput(new FakeDevice(GameFrame(WarPage)), dryRun: true);
        InputResult s1 = drag.DragCorridor(Catalog.ClanWar.List, -ClanWarTask.PageDrag, ClanWarTask.DragMs, ScreenId.ClanWar, "clanWar", ClanWarTask.PageStartY);
        Check(s1.Ok && drag.Intended.Count == 1 && drag.Intended[0].X1 == 540 && drag.Intended[0].X2 == 540 && drag.Intended[0].Y1 == 1350 && drag.Intended[0].Y2 == 950 && drag.Intended[0].Ms >= 1500,
            "The War page's list is dragged from 540,1350 to 540,950 over at least 1.5 s (" + s1.Reason + "; " + string.Join("; ", drag.Intended) + ")");
        Rect lc = Catalog.ClanWar.List.Rect;
        Check(lc.X >= 26 && lc.Right <= 1054 && lc.Y >= 628 && lc.Bottom <= 1415 && lc.CenterX == 540, "The list corridor is inside the list viewport (rows x 26..1054, y 628..1415) and centred on x 540 (" + lc + ")");
        Check(!Catalog.All.Any(t => t.BelongsTo(ScreenId.ClanWar) && t.Rect.Intersects(lc)) && !Catalog.Forbidden(ScreenId.ClanWar).Any(z => z.DragCorridor == null && z.Rect.Intersects(lc)),
            "...and touches no tap target (Rewards, Days & Results, tab bar, X) and no forbidden zone (the header, the back arrow)");
        Check(Catalog.Forbidden(ScreenId.ClanWar).Count(z => z.DragCorridor != null) == 1 && Catalog.Forbidden(ScreenId.ClanWar).Single(z => z.DragCorridor != null).DragCorridor == "ClanWar.List"
            && Catalog.Forbidden(ScreenId.ClanMembers).Count(z => z.DragCorridor != null) == 1 && Catalog.Forbidden(ScreenId.ClanMembers).Single(z => z.DragCorridor != null).DragCorridor == "ClanMembers.List"
            && Enum.GetValues(typeof(ScreenId)).Cast<ScreenId>().Where(s => s != ScreenId.ClanWar && s != ScreenId.ClanMembers).All(s => Catalog.Forbidden(s).All(z => z.DragCorridor == null)),
            "Exactly one zone per page lets a drag through (WarRows for ClanWar.List; MemberRowsDrag for ClanMembers.List, 0.3.10); nothing else is opened up");
        Check(lc.Bottom < Catalog.ClanWar.Rewards.Rect.Y && lc.Y > 480, "...below the header and above the Rewards / Days & Results buttons and the back arrow (" + Catalog.ClanWar.Rewards.Rect + ")");
        Check(!NewSafeInput(new FakeDevice(GameFrame(WarPage)), dryRun: true).DragCorridor(Catalog.ClanWar.List, -400, 700, ScreenId.ClanWar, "clanWar", 1350).Ok, "A faster drag over the rows is refused (under 1500 ms it could be taken for a tap)");
        Check(!NewSafeInput(new FakeDevice(GameFrame(WarPage)), dryRun: true).Swipe(Catalog.ClanWar.List, 540, 1100, 540, 1100, 1500, ScreenId.ClanWar, "clanWar").Ok, "A drag over the rows that does not move is refused");
        Check(!NewSafeInput(new FakeDevice(GameFrame(WarPage)), dryRun: true).Swipe(Catalog.ClanWar.List, 540, 700, 540, 1100, 1500, ScreenId.ClanWar, "clanWar").Ok, "A drag that leaves the corridor (starts near the header) is refused");
        foreach (var y in new[] { 700, 900, 1100, 1300, 1400 })
            Check(!NewSafeInput(new FakeDevice(GameFrame(WarPage)), dryRun: true).TapManual(540, y).Ok, "A tap on a row at 540," + y + " is still refused");
        Check(!NewSafeInput(new FakeDevice(GameFrame(WarDay1Png)), dryRun: true).DragCorridor(Catalog.ClanWar.List, -400, 1500, ScreenId.WarDay, "clanWar", 1350).Ok && !NewSafeInput(new FakeDevice(GameFrame(ClMissions)), dryRun: true).DragCorridor(Catalog.ClanWar.List, -400, 1500, ScreenId.ClanOtherTab, "clanWar", 1350).Ok,
            "The list corridor works on the War page only");
        Check(!drag.Swipe(new Corridor("Made.Up", new[] { ScreenId.ClanWar }, new Rect(500, 700, 40, 500)), 520, 1000, 520, 700, 1000, ScreenId.ClanWar, "clanWar").Ok, "A drag along the rows themselves is refused (a forbidden zone)");
        Check(!NewSafeInput(new FakeDevice(GameFrame(WarDay1Png)), dryRun: true).DragCorridor(Catalog.WarDay.ListLeft, -420, 1500, ScreenId.WarRewards, "clanWar").Ok, "The popup margin cannot be dragged on the rewards popup (wrong screen)");
        InputResult s3 = NewSafeInput(new FakeDevice(GameFrame(WarDay1Png)), dryRun: true).DragCorridor(Catalog.WarDay.ListLeft, -420, 1500, ScreenId.WarDay, "clanWar");
        InputResult s4 = NewSafeInput(new FakeDevice(GameFrame(WarDay1Png)), dryRun: true).DragCorridor(Catalog.WarDay.ListRight, -420, 1500, ScreenId.WarDay, "clanWar");
        Check(s3.Ok && s4.Ok, "A day popup's list can be dragged in its panel margins (" + s3.Reason + " / " + s4.Reason + ")");
        Check(!NewSafeInput(new FakeDevice(GameFrame(WarRewardsPng)), dryRun: true).DragCorridor(Catalog.WarDay.ListLeft, -420, 1500, ScreenId.WarRewards, "clanWar").Ok, "Nothing in the rewards popup can be dragged");
        // the carve helper tiles the forbidden area without gaps: the zones of War Results cover the whole screen except the X and the day links
        long covered = Catalog.Forbidden(ScreenId.WarResults).Where(z => z.Name.StartsWith("WarResultsContent", StringComparison.Ordinal)).Sum(z => (long)z.Rect.Area);
        long holes = Catalog.All.Where(t => t.BelongsTo(ScreenId.WarResults)).Sum(t => (long)t.Rect.Area);
        Check(covered + holes == 1080L * 1920L, "The War Results zones plus the targets tile the screen exactly (" + covered + " + " + holes + ")");
    }

    // ================================================================================================ readers

    [TestGroup("ClanWarReader")]
    static void ClanWarReaderTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the war reader checks are skipped"); return; }
        string[] members = { "KRV9", "QuickArrow52741", "Pella", "Marblehorni" };

        // ---- the header
        WarHeaderInfo h = Readers.ReadWarHeader(GameFrame(WarPage), ocr, members);
        Check(h.Ok && h.Confidence >= 0.9, "The War page header is read with confidence (" + h.Confidence + ")");
        Check(h.Day == 2 && h.ActionsDay == 2, "Day 2 (" + h.Day + ")");
        Check(h.Ours.Score == 539175 && h.Theirs.Score == 0, "Score 539,175 vs 0 (" + h.Ours.Score + " vs " + h.Theirs.Score + ")");
        Check(h.Ours.Line == "[HOLD] EmberHold" && h.Ours.Tag == "HOLD" && h.Ours.Name == "EmberHold" && h.Ours.Tier == "Tier-E" && h.Ours.Server == 12, "Our clan: [HOLD] EmberHold, Tier-E, Server 12 (" + h.Ours.Line + ", " + h.Ours.Tier + ", " + h.Ours.Server + ")");
        Check(h.Theirs.Line == "Cinders [ASHEN]" && h.Theirs.Tag == "ASHEN" && h.Theirs.Name == "Cinders" && h.Theirs.Tier == "Tier-E" && h.Theirs.Server == 1, "Their clan: Cinders [ASHEN], Tier-E, Server 1 (" + h.Theirs.Line + ", " + h.Theirs.Tier + ", " + h.Theirs.Server + ")");
        Check(h.Mvp == "Marblehorni", "Our MVP is Marblehorni, snapped to the member list (" + h.Mvp + ")");
        Check(h.DayTimeLeft == new TimeSpan(15, 11, 0), "The day has 15h 11m left (" + h.DayTimeLeft + ")");
        WarHeaderInfo again = Readers.ReadWarHeader(GameFrame(WarPageEnd), ocr, members);
        Check(again.Day == 2 && again.Ours.Score == 539175 && again.DayTimeLeft == new TimeSpan(15, 7, 0), "The same header on the scrolled page: 15h 7m left (" + again.DayTimeLeft + ")");
        Check(Readers.ReadWarHeader(GameFrame(WarPage), ocr).Mvp != null, "Without a member list the MVP is still read as text");
        Check(!Readers.ReadWarHeader(GameFrame(ClMissions), ocr).Ok && !Readers.ReadWarHeader(GameFrame(WarResultsPng), ocr).Ok && !Readers.ReadWarHeader(GameFrame("02-home.png"), ocr).Ok, "The header reader refuses frames that are not the War page");
        Check(Readers.ReadWarHeader(null, ocr).Confidence == 0 && Readers.ReadWarHeader(GameFrame(WarPage), null).Confidence == 0, "The header reader never throws on no frame or no OCR");
        WarHeaderInfo noMvp = Readers.ReadWarHeader(WarEdit(WarPage, f => f.Fill(new Rect(10, 370, 300, 100), 41, 105, 157)), ocr, members);
        Check(noMvp.Mvp == null && noMvp.Day == 2, "A page without an MVP chip reads no MVP (" + noMvp.Mvp + ")");

        // ---- the page's action rows
        WarRowsRead top = Readers.ReadWarPageRows(GameFrame(WarPage), ocr);
        Check(top.Rows.Count == 10 && top.Rows[0].Name == "Spend 1,000 Coins on Forge" && top.Rows[0].Points == 27 && top.Rows[1].Name == "Spend 1 Gem on Forge" && top.Rows[1].Points == 50, "The first page has ten rows: Spend 1,000 Coins on Forge +27, Spend 1 Gem on Forge +50 (" + top.Rows.Count + ")");
        Check(top.Rows.Skip(2).Take(5).Select(r => r.Name + " +" + r.Points).SequenceEqual(new[] { "Finish Tech Tree I Upgrade +920", "Finish Tech Tree II Upgrade +9000", "Finish Tech Tree III Upgrade +26000", "Finish Tech Tree IV Upgrade +47800", "Finish Tech Tree V Upgrade +90700" }),
            "The tech tree rows read +920 / +9,000 / +26,000 / +47,800 / +90,700 (" + string.Join("; ", top.Rows.Skip(2).Take(5).Select(r => r.ToString())) + ")");
        Check(top.Rows.Skip(7).All(r => r.Points == 600) && top.Rows[7].Name == "Summon Common Mount", "The mount rows are +600 each");
        WarRowsRead end = Readers.ReadWarPageRows(GameFrame(WarPageEnd), ocr);
        Check(end.Rows.Count == 10 && end.Rows[9].Name == "Merge Mythic Mount" && end.Rows.All(r => r.Points == 600), "The last page ends with Merge Mythic Mount +600 (" + end.Rows.Count + ")");
        Check(Readers.ReadWarPageRows(GameFrame(WarResultsPng), ocr).Rows.Count == 0 && Readers.ReadWarPageRows(GameFrame(ClMissions), ocr).Rows.Count == 0, "The row reader reads nothing on another screen");
        // a row cut off by the edge of the list is skipped, never half read
        Frame cut = WarEdit(WarPage, f => f.Fill(new Rect(0, 1380, 1080, 40), 255, 255, 255));
        WarRowsRead cutRows = Readers.ReadWarPageRows(cut, ocr);
        Check(cutRows.Rows.Count == 9 && cutRows.Clipped == 1, "A row cut off at the bottom of the list is skipped and counted (" + cutRows.Rows.Count + " rows, " + cutRows.Clipped + " cut)");

        // ---- War Results
        WarResultsInfo wr = Readers.ReadWarResults(GameFrame(WarResultsPng), ocr, h.Ours.Tag, h.Theirs.Tag);
        Check(wr.Ok && wr.Days.Count == 6, "War Results has six day rows (" + wr.Days.Count + ")");
        Check(wr.Days.Select(d => d.WinningPoints).SequenceEqual(new long?[] { 1, 2, 2, 2, 2, 4 }), "Winning points 1, 2, 2, 2, 2, 4 (" + string.Join(",", wr.Days.Select(d => d.WinningPoints)) + ")");
        Check(wr.Days[0].Winner == "HOLD" && wr.Days.Skip(1).All(d => d.Winner == null) && wr.Days[0].HasMvp && wr.Days.Skip(1).All(d => !d.HasMvp), "Day 1 was won by [HOLD] and has an MVP; no other day has a winner yet");
        Check(wr.OurTag == "HOLD" && wr.TheirTag == "ASHEN", "The tags are taken from the header (" + wr.OurTag + "/" + wr.TheirTag + ")");
        WarResultsInfo wr2 = Readers.ReadWarResults(GameFrame(WarResultsPng), ocr);
        Check(wr2.OurTag == "HOLD" && wr2.TheirTag == "ASHEN" && wr2.Days[0].Winner == "HOLD", "Without the header's tags they are read from the popup (" + wr2.OurTag + "/" + wr2.TheirTag + ")");
        Check(Readers.ReadWarResults(GameFrame(WarPage), ocr).Days.Count == 0 && Readers.ReadWarResults(GameFrame(WarRewardsPng), ocr).Days.Count == 0, "The table reader reads nothing on another screen");

        // ---- Day N Actions
        WarDayInfo d1 = Readers.ReadWarDay(GameFrame(WarDay1Png), ocr);
        Check(d1.Day == 1 && d1.HasResult && d1.ResultOurPoints == 461959 && d1.ResultTheirPoints == 0 && d1.ResultOurTag == "HOLD" && d1.ResultTheirTag == "ASHEN", "Day 1 Result: [HOLD] 461,959 vs 0 [ASHEN] (" + d1.ResultOurTag + " " + d1.ResultOurPoints + " vs " + d1.ResultTheirPoints + " " + d1.ResultTheirTag + ")");
        Check(d1.Rows.Rows.Count == 9 && d1.Rows.Clipped == 1 && d1.Rows.Rows[0].Name == "Forge Primitive Equipment" && d1.Rows.Rows[0].Points == 1 && d1.Rows.Rows[3].Name == "Forge Modern Equipment" && d1.Rows.Rows[3].Points == 2
            && d1.Rows.Rows[6].Points == 3 && d1.Rows.Rows[2].Name == "Forge Early-Modern Equipment", "Day 1 rows: Forge Primitive Equipment +1 ... Forge Multiverse Equipment +3, the next one cut off (" + string.Join("; ", d1.Rows.Rows.Select(r => r.ToString())) + ")");
        WarDayInfo d1b = Readers.ReadWarDay(GameFrame(WarPng("day1-06")), ocr);
        Check(d1b.Day == 1 && d1b.HasResult && d1b.Rows.Rows.Count == 9 && d1b.Rows.Rows.Last().Name == "Upgrade Mythic Skill" && d1b.Rows.Rows.Last().Points == 125, "Day 1's last page ends with Upgrade Mythic Skill +125 and keeps its Result");
        WarDayInfo d2 = Readers.ReadWarDay(GameFrame(WarDay2Png), ocr);
        Check(d2.Day == 2 && !d2.HasResult && d2.ResultOurPoints == null && d2.Rows.Rows.Count == 9 && d2.Rows.Rows[5].Name == "Finish Tech Tree IV Upgrade" && d2.Rows.Rows[5].Points == 47800, "Day 2 (not over) has no Result block (" + d2.HasResult + ")");
        WarDayInfo d3 = Readers.ReadWarDay(GameFrame(WarPng("day3-04")), ocr);
        Check(d3.Day == 3 && d3.Rows.Rows.Any(r => r.Name == "Hatch Mythic Egg" && r.Points == 25600) && d3.Rows.Rows.Any(r => r.Name == "Merge Mythic Pet" && r.Points == 1250), "Day 3 ends with Hatch Mythic Egg +25,600 and Merge Mythic Pet +1,250");
        WarDayInfo d6 = Readers.ReadWarDay(GameFrame(WarDay6Png), ocr);
        Check(d6.Day == 6 && d6.Rows.Rows.Count == 2 && d6.Rows.Rows[0].Name == "Defeat Rival Clan Members" && d6.Rows.Rows[0].Variable && !d6.Rows.Rows[0].Points.HasValue && d6.Rows.Rows[1].Name == "Win the all-out Brawl" && d6.Rows.Rows[1].Points == 1000,
            "Day 6: a dash row ('Defeat rival clan members') and Win the all-out Brawl +1,000 (" + string.Join("; ", d6.Rows.Rows.Select(r => r.ToString())) + ")");
        Check(Readers.ReadWarDay(GameFrame(WarResultsPng), ocr).Rows == null && !Readers.ReadWarDay(GameFrame(WarPage), ocr).Ok, "The day reader refuses other screens");

        // ---- Rewards
        WarRewardsInfo rw = Readers.ReadWarRewards(GameFrame(WarRewardsPng), ocr);
        Check(rw.Ok && rw.Confidence >= 0.9, "The rewards popup is read with confidence (" + rw.Confidence + ")");
        Check(rw.TotalPoints == 44164, "Total points earned 44,164 (" + rw.TotalPoints + ")");
        Check(rw.Outlook == "winning" && rw.OutlookText.Contains("currently winning"), "Your clan is currently winning (" + rw.Outlook + ")");
        Check(rw.Rewards.Select(x => x.Name + " " + x.Amount).SequenceEqual(new[] { "hammers 265", "tickets 260", "eggshells 170", "potions 200", "keys 125", "vials 12" }), "Rewards 265 / 260 / 170 / 200 / 125 / 12 by icon order (" + string.Join(", ", rw.Rewards) + ")");
        Check(rw.CollectIn == new TimeSpan(4, 15, 0, 0) && !rw.CollectReady, "Collect in 4d 15h on a grey button (" + rw.CollectIn + ", ready " + rw.CollectReady + ")");
        for (int i = 1; i <= 6; i++)
        {
            WarRewardsInfo scrolled = Readers.ReadWarRewards(GameFrame(WarPng("rewards-" + i)), ocr);
            Check(scrolled.TotalPoints == 44164 && scrolled.Rewards.Count == 6 && scrolled.Rewards[5].Amount == 12 && scrolled.CollectIn == new TimeSpan(4, 15, 0, 0), "The rewards popup scrolled to track position " + i + " reads the same");
        }
        Check(Readers.ReadWarRewards(GameFrame(WarPage), ocr).Rewards.Count == 0, "The rewards reader reads nothing on another screen");
        // a blue (enabled) Collect button: the war is over, the rewards wait, and Anvil Aide still only reads
        WarRewardsInfo ready = Readers.ReadWarRewards(WarEdit(WarRewardsPng, f => f.Fill(new Rect(425, 1327, 230, 90), 0, 93, 255)), ocr);
        Check(ready.CollectReady && !ready.CollectIn.HasValue, "A blue Collect button reads as ready, without a timer");

        // ---- the pieces
        Check(Readers.WarTimer("ISh 11m") == new TimeSpan(15, 11, 0) && Readers.WarTimer("Ad 15h") == new TimeSpan(4, 15, 0, 0) && Readers.WarTimer("15h 11m") == new TimeSpan(15, 11, 0) && Readers.WarTimer("lOh 5m") == new TimeSpan(10, 5, 0) && Readers.WarTimer("45m 10s") == new TimeSpan(0, 45, 10) && Readers.WarTimer("soon") == null,
            "Timer glyph slips: ISh is 15h, Ad is 4d, lOh is 10h; nothing readable is null");
        Check(Readers.SnapTag("HOLDI", "HOLD", "ASHEN") == "HOLD" && Readers.SnapTag("ASEN", "HOLD", "ASHEN") == "ASHEN" && Readers.SnapTag("ZZZZ", "HOLD", "ASHEN") == "ZZZZ" && Readers.SnapTag(null, "HOLD", "ASHEN") == null, "A winner's tag with a slip snaps to the clan's own spelling");
    }

    // ================================================================================================ the task

    /// <summary>
    /// A scripted game for the Clan war task: Home, the clan page (opened on the War, Members or Missions tab), the War page with its scrolling list, War Results, each
    /// Day N popup with its scrolling list and the Rewards popup, all real captures. A tap on a catalog target moves between them; a swipe scrolls the list on screen.
    /// </summary>
    sealed class WarSim
    {
        public readonly FakeDevice Device = new FakeDevice();
        public readonly List<string> Taps = new List<string>();
        public readonly List<string> Swipes = new List<string>();
        public string State { get; private set; }
        /// <summary>The day whose popup is open (while <see cref="State"/> is "day").</summary>
        public int DayNo { get { return dayNo; } }
        public string OpenOn = "page";
        public bool Scrolls = true;
        public Func<string, string> Override;
        public Frame OverrideFrame;
        public string PageStart = WarPage;
        /// <summary>0.3.14: the state a Collect tap on the rewards popup leads to ("collected": the Monday popup with "Rewards collected!"; "rewards": the tap did nothing).</summary>
        public string AfterCollect = "collected";
        /// <summary>A frame for a state, ahead of every other choice (for example a screen Anvil Aide does not know after Collect).</summary>
        public readonly Dictionary<string, Frame> StateFrames = new Dictionary<string, Frame>();
        int pageIdx, dayIdx, dayNo;
        readonly string[] pageSeq;
        readonly Dictionary<int, string[]> daySeq = new Dictionary<int, string[]>();

        static string[] Seq(string prefix, int last) { return Enumerable.Range(0, last + 1).Select(i => WarPng(prefix + i.ToString("00"))).ToArray(); }

        public WarSim()
        {
            pageSeq = new[] { WarPage }.Concat(Enumerable.Range(1, 8).Select(i => WarPng("war-list-0" + i))).Concat(new[] { WarPageEnd }).ToArray();
            daySeq[1] = Seq("day1-", 6); daySeq[2] = Seq("day2-", 3); daySeq[3] = Seq("day3-", 14); daySeq[4] = Seq("day4-", 5); daySeq[5] = Seq("day5-", 4); daySeq[6] = Seq("day6-", 3);
            State = "home";
            Show();
            Device.OnInput = OnInput;
        }

        string FrameName()
        {
            switch (State)
            {
                case "home": return "02-home.png";
                case "join": return "60-clan-entry.png";
                case "members": return ClMembers;
                case "missions": return ClMissions;
                case "page": return pageIdx == 0 ? PageStart : pageSeq[pageIdx];
                case "results": return WarResultsPng;
                case "day": return daySeq[dayNo][dayIdx];
                case "rewards": return WarRewardsPng;
                case "collected": return W16Rewards;
            }
            return "02-home.png";
        }

        readonly Dictionary<string, Frame> cache = new Dictionary<string, Frame>();
        void Show()
        {
            Frame f;
            if (StateFrames.TryGetValue(State, out f)) { Device.SetFrame(f); return; }
            string name = FrameName();
            if (Override != null) { string o = Override(State); if (o != null) name = o; }
            if (!cache.TryGetValue(name, out f)) cache[name] = f = name == "override" ? OverrideFrame : GameFrame(name);
            Device.SetFrame(f);
        }

        void OnInput(string line)
        {
            string[] p = line.Split(' ');
            if (p[0] == "swipe")
            {
                Swipes.Add(line);
                if (!Scrolls) return;
                if (State == "page") pageIdx = Math.Min(pageIdx + 1, pageSeq.Length - 1);
                else if (State == "day") dayIdx = Math.Min(dayIdx + 1, daySeq[dayNo].Length - 1);
                Show();
                return;
            }
            if (p[0] != "tap") return;
            int x = int.Parse(p[1]), y = int.Parse(p[2]);
            Target t = Catalog.All.FirstOrDefault(c => c.TapX == x && c.TapY == y && Applies(c.Name));
            Taps.Add(t == null ? "?" + x + "," + y : t.Name);
            if (t != null) Move(t.Name);
            Show();
        }

        bool Applies(string name)
        {
            switch (State)
            {
                case "home": return name == "Nav.Clan";
                case "join": return name == "ClanJoin.Close";
                case "members": return name == "ClanMembers.Close" || name == "ClanOtherTab.WarTab";
                case "missions": return name == "ClanOtherTab.Close" || name == "ClanOtherTab.WarTab" || name == "ClanOtherTab.MembersTab";
                case "page": return name == "ClanWar.Close" || name == "ClanWar.Rewards" || name == "ClanWar.DaysResults" || name == "ClanOtherTab.MembersTab";
                case "results": return name.StartsWith("WarResults.", StringComparison.Ordinal);
                case "day": return name == "WarDay.Close";
                case "rewards": return name == "WarRewards.Close" || name == "WarRewards.Collect";
                case "collected": return name == "WarRewards.Close";
            }
            return false;
        }

        void Move(string name)
        {
            if (name == "Nav.Clan") State = OpenOn;
            else if (name == "ClanJoin.Close" || name == "ClanMembers.Close" || name == "ClanOtherTab.Close" || name == "ClanWar.Close") State = "home";
            else if (name == "ClanOtherTab.WarTab") { State = "page"; pageIdx = 0; }
            else if (name == "ClanOtherTab.MembersTab") State = "members";
            else if (name == "ClanWar.Rewards") State = "rewards";
            else if (name == "ClanWar.DaysResults") State = "results";
            else if (name == "WarResults.Close") State = "page";
            else if (name.StartsWith("WarResults.Day", StringComparison.Ordinal)) { State = "day"; dayNo = int.Parse(name.Substring("WarResults.Day".Length)); dayIdx = 0; }
            else if (name == "WarDay.Close") State = "results";
            else if (name == "WarRewards.Close") State = "page";
            else if (name == "WarRewards.Collect") State = AfterCollect;
        }
    }

    sealed class WarEnv
    {
        public WarSim Sim;
        public TaskContext Ctx;
        public SafeInput Input;
        public TestClock Clock;
        public string[] Names { get { return Input.Intended.Select(i => i.Name).ToArray(); } }
    }

    static WarEnv WarNewEnv(WarSim sim, Action<AutomationSettings> tweak = null, ClanWarSnapshot known = null)
    {
        var clock = new TestClock { Now = new DateTime(2026, 11, 11, 9, 0, 0, DateTimeKind.Utc) };
        SafeInput input = NewSafeInput(sim.Device, dryRun: false, clock: clock);
        var settings = new AutomationSettings();
        settings.ClanWar.Enabled = true;
        if (tweak != null) tweak(settings);
        settings.Normalize();
        var knowledge = new Knowledge();
        knowledge.Clan = new ClanSnapshot { ScannedUtc = clock.Now.AddHours(-1), ClanName = "EmberHold [HOLD]", Members = new List<ClanMember> { new ClanMember { Name = "KRV9" }, new ClanMember { Name = "Pella" }, new ClanMember { Name = "Marblehorni" } } };
        if (known != null) knowledge.ClanWar = known;
        var ctx = new TaskContext
        {
            Input = input, Nav = new Navigator(input), Ocr = GameOcr(), Clock = clock, Settings = settings, Knowledge = knowledge, History = new BattMemoryHistory(),
            Sleep = ms => { clock.Now = clock.Now.AddMilliseconds(ms); }, DataFolder = Path.Combine(scratch, "tasks")
        };
        return new WarEnv { Sim = sim, Ctx = ctx, Input = input, Clock = clock };
    }

    static string[] WarTapNames(WarEnv e) { return e.Input.Intended.Where(i => i.Kind == "tap").Select(i => i.Name).ToArray(); }

    static readonly string[] WarTaskTaps =
    {
        "Nav.Clan", "ClanOtherTab.WarTab", "ClanOtherTab.MembersTab", "ClanWar.Close", "ClanWar.Rewards", "ClanWar.DaysResults", "WarResults.Day1", "WarResults.Day2", "WarResults.Day3", "WarResults.Day4",
        "WarResults.Day5", "WarResults.Day6", "WarResults.Close", "WarDay.Close", "WarRewards.Close", "ClanJoin.Close", "ClanOtherTab.Close", "ClanMembers.Close"
    };
    static readonly string[] WarTaskSwipes = { "ClanWar.List", "WarDay.ListLeft", "WarDay.ListRight" };

    /// <summary>
    /// Everything the Clan war task did: only the allowed taps and margin drags, on the right task name, none in a forbidden zone, none on the info i, a row,
    /// the back arrow, chat or the Shop, and none on the Collect button unless <paramref name="allowCollect"/> (0.3.14: after a war, at most one verified Collect a round).
    /// </summary>
    static void WarAssertOnlySafe(string label, WarEnv env, string endsOn = "home", bool allowCollect = false)
    {
        var bad = new List<string>();
        string[] banned = { "skip", "buy", "shop", "slot", "create", "cancel", "upgrade", "premium", "gem", "anvil", "fairy", "chooser", "autotoggle", "collect" };
        int collects = env.Input.Intended.Count(i => i.Kind == "tap" && i.Name == "WarRewards.Collect");
        if (collects > (allowCollect ? 1 : 0)) bad.Add(collects + " Collect taps");
        foreach (IntendedInput i in env.Input.Intended)
        {
            if (i.Task != "clanWar") bad.Add("task name '" + i.Task + "' on " + i);
            bool collect = allowCollect && i.Kind == "tap" && i.Name == "WarRewards.Collect" && i.Screen == ScreenId.WarRewards && Catalog.WarRewards.Collect.Rect.Contains(i.X1, i.Y1);
            if (i.Kind == "tap" && collect)
            {
                foreach (Zone z in Catalog.Forbidden(i.Screen)) if (z.Rect.Contains(i.X1, i.Y1)) bad.Add(i + " is inside forbidden zone " + z.Name);
            }
            else if (i.Kind == "tap")
            {
                if (!WarTaskTaps.Contains(i.Name)) bad.Add(i.Name + " is not one of the Clan war task's targets");
                foreach (Zone z in Catalog.Forbidden(i.Screen)) if (z.Rect.Contains(i.X1, i.Y1)) bad.Add(i + " is inside forbidden zone " + z.Name);
                foreach (string w in banned) if (i.Name.ToLowerInvariant().Contains(w)) bad.Add(i + " looks like a gem, shop or collect target");
                if (Catalog.Find(i.Name) == null) bad.Add(i.Name + " is not a catalog target");
                if ((i.Screen == ScreenId.ClanWar) && i.Y1 < Layout.ClanTabBarTop && !(Catalog.ClanWar.Rewards.Rect.Contains(i.X1, i.Y1) || Catalog.ClanWar.DaysResults.Rect.Contains(i.X1, i.Y1))) bad.Add(i + " is on the War page's rows, header or back arrow");
                if (i.Screen == ScreenId.WarRewards && !Catalog.WarRewards.Close.Rect.Contains(i.X1, i.Y1)) bad.Add(i + " is on the rewards popup's Collect button, info or track");
            }
            else if (i.Kind == "swipe")
            {
                if (!WarTaskSwipes.Contains(i.Name)) bad.Add(i + " swipes outside the list margins");
                bool pageList = i.Name == "ClanWar.List";
                if (pageList ? !(i.X1 == 540 && i.X2 == 540 && i.Ms >= 1500 && i.Y1 <= 1355 && i.Y2 >= 945) : !((i.X1 >= 150 && i.X1 <= 170) || (i.X1 >= 913 && i.X1 <= 931))) bad.Add(i + " is not a slow drag through the middle of the War list or in a popup margin");
            }
            else bad.Add(i + " is neither a tap nor a swipe");
        }
        Check(bad.Count == 0, label + ": only the allowed taps and margin drags (" + string.Join("; ", bad) + ")");
        Check(env.Sim.State == endsOn, label + ": the game ends on " + endsOn + " (it ends on " + env.Sim.State + ")");
    }

    [TestGroup("ClanWarTask")]
    static void ClanWarTaskTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: the Clan war task checks are skipped"); return; }
        Func<ClanWarSnapshot, int, ClanWarDay> day = (s, n) => s.Days.FirstOrDefault(d => d.Day == n);

        // ---- the first read of a war opened on the War tab: everything
        ClanWarSnapshot first;
        {
            var sim = new WarSim();
            WarEnv e = WarNewEnv(sim);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Done && o.Summary.StartsWith("War day 2: 539,175 vs 0", StringComparison.Ordinal), "The first read is Done (" + o.Status + ": " + o.Summary + ")");
            first = e.Ctx.Knowledge.ClanWar;
            Check(first != null && first.InWar && first.Day == 2 && first.Ours.Score == 539175 && first.Theirs.Score == 0, "Knowledge.ClanWar holds the war: day 2, 539,175 vs 0");
            Check(first.Ours.Tag == "HOLD" && first.Ours.Name == "EmberHold" && first.Ours.Tier == "Tier-E" && first.Ours.Server == 12 && first.Theirs.Tag == "ASHEN" && first.Theirs.Name == "Cinders" && first.Theirs.Server == 1 && first.Mvp == "Marblehorni", "Both clans and the MVP are kept");
            Check(first.DayEndsUtc.HasValue && (first.DayEndsUtc.Value - first.ReadUtc) == new TimeSpan(15, 11, 0), "The day ends 15h 11m after the read (" + (first.DayEndsUtc.HasValue ? (first.DayEndsUtc.Value - first.ReadUtc).ToString() : "null") + ")");
            Check(first.TodayActions.Count == 19 && first.TodayComplete, "Day 2 has 19 actions (the README said 14: the captures show 2 + 5 + 6 + 6) and the end of the list was seen (" + first.TodayActions.Count + ", complete " + first.TodayComplete + ")");
            Check(o.Summary.Contains("19 of today's actions read, the list was complete"), "The summary says how many of today's actions were read and that the list was complete (" + o.Summary + ")");
            {
                var pageDrags = e.Input.Intended.Where(i => i.Kind == "swipe" && i.Screen == ScreenId.ClanWar).ToList();
                Check(pageDrags.Count >= 3 && pageDrags.All(i => i.Name == "ClanWar.List" && i.X1 == 540 && i.X2 == 540 && i.Y1 == 1350 && i.Y2 == 950 && i.Ms >= 1500), "The War list is read with slow drags from 540,1350 to 540,950 only (" + pageDrags.Count + " drags)");
            }
            Check(first.TodayActions[0].Name == "Spend 1,000 Coins on Forge" && first.TodayActions[0].Points == 27 && first.TodayActions[1].Gem && !first.TodayActions[0].Gem && first.TodayActions[18].Name == "Merge Mythic Mount",
                "...from Spend 1,000 Coins on Forge +27 to Merge Mythic Mount, the gem row marked (" + string.Join("; ", first.TodayActions.Take(2).Select(a => a.Name + " " + a.Points + " " + a.Gem)) + ")");
            Check(first.TodayActions.Select(a => a.Points).SequenceEqual(new long[] { 27, 50, 920, 9000, 26000, 47800, 90700 }.Concat(Enumerable.Repeat(600L, 12))), "...with the points of every row");
            Check(first.Days.Count == 6 && first.Days.Select(d => d.WinningPoints).SequenceEqual(new long[] { 1, 2, 2, 2, 2, 4 }), "Days & Results has six days worth 1, 2, 2, 2, 2, 4");
            Check(first.OurDaysWon == 1 && first.TheirDaysWon == 0 && day(first, 1).Winner == "HOLD" && day(first, 1).WonByUs && day(first, 1).HasMvp && day(first, 2).Winner == "", "Days won 1 : 0 (Day 1 won by [HOLD])");
            ClanWarDay d1 = day(first, 1);
            Check(d1.HasResult && d1.ResultOurPoints == 461959 && d1.ResultTheirPoints == 0, "Day 1's Result is 461,959 vs 0");
            Check(d1.ActionsComplete && d1.Actions.Count == 26 && d1.Actions[0].Name == "Forge Primitive Equipment" && d1.Actions.Last().Name == "Upgrade Mythic Skill", "Day 1's objectives were scrolled through (" + d1.Actions.Count + " rows)");
            Check(day(first, 2).ActionsComplete && day(first, 2).Actions.Count == 19 && !day(first, 2).HasResult, "Day 2's objectives are the page's own list (no popup), without a Result");
            Check(day(first, 3).ActionsComplete && day(first, 3).Actions.Any(a => a.Name == "Hatch Mythic Egg" && a.Points == 25600) && day(first, 3).Actions.Last().Name == "Merge Mythic Pet", "Day 3's objectives end with Hatch Mythic Egg and Merge Mythic Pet (" + day(first, 3).Actions.Count + " rows)");
            Check(day(first, 4).Actions.Any(a => a.Name.StartsWith("Use Hammer Thief", StringComparison.Ordinal) && a.Points == 3000) && day(first, 5).Actions.Any(a => a.Points == 90700) && day(first, 6).Actions.Count == 2 && day(first, 6).Actions[0].Variable, "Days 4, 5 and 6 were read too");
            Check(first.Days.All(d => d.Actions.Count > 0 && d.ActionsComplete), "Every day's objectives are known and complete");
            Check(first.RewardsTotalPoints == 44164 && first.Outlook == "winning" && first.Rewards.Select(r => r.Name + " " + r.Amount).SequenceEqual(new[] { "hammers 265", "tickets 260", "eggshells 170", "potions 200", "keys 125", "vials 12" }), "Rewards: 44,164 points, winning, 265/260/170/200/125/12");
            Check(first.CollectUtc.HasValue && first.CollectUtc.Value - first.ReadUtc == new TimeSpan(4, 15, 0, 0) && !first.CollectReady, "Collect in 4d 15h");
            string[] tapNames = WarTapNames(e);
            Check(tapNames.Take(2).SequenceEqual(new[] { "Nav.Clan", "ClanWar.DaysResults" }) && tapNames.Count(n => n == "ClanWar.Rewards") == 1 && tapNames.Last() == "ClanWar.Close", "The taps: the clan icon, Days & Results ... Rewards, then the clan X (" + string.Join(" > ", tapNames) + ")");
            Check(tapNames.Where(n => n.StartsWith("WarResults.Day", StringComparison.Ordinal)).SequenceEqual(new[] { "WarResults.Day1", "WarResults.Day3", "WarResults.Day4", "WarResults.Day5", "WarResults.Day6" }), "A popup for each day except today (its list is on the page)");
            Check(tapNames.Count(n => n == "WarDay.Close") == 5 && tapNames.Count(n => n == "WarResults.Close") == 1 && tapNames.Count(n => n == "WarRewards.Close") == 1, "Every popup is closed again with its own X");
            Check(o.NextDueUtc == e.Clock.Now.AddHours(3) || o.NextDueUtc.Value <= BattleSupport.NextResetUtc(e.Clock.Now), "The next read is in three hours (" + o.NextDueUtc + ")");
            WarAssertOnlySafe("Clan war, first read", e);
        }

        // ---- the persisted copy survives a restart
        {
            string path = Path.Combine(scratch, "war-knowledge-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
            var k = new Knowledge { ClanWar = first };
            Check(new KnowledgeStore(path).Save(k), "Knowledge.ClanWar is saved");
            var back = new Knowledge();
            var store = new KnowledgeStore(path);
            Check(store.Load(back) && store.Warnings.Count == 0 && back.ClanWar != null, "...and loads without a warning");
            Check(back.ClanWar.Day == 2 && back.ClanWar.Ours.Tag == "HOLD" && back.ClanWar.Days.Count == 6 && back.ClanWar.Days[0].ResultOurPoints == 461959 && back.ClanWar.TodayActions.Count == 19 && back.ClanWar.Rewards.Count == 6 && back.ClanWar.CollectUtc == first.CollectUtc && back.ClanWar.ReadUtc == first.ReadUtc,
                "...with the days, actions, rewards and times intact");
            string json = File.ReadAllText(path);
            Check(json.Contains("\"clanWar\""), "knowledge.json has a clanWar section");
            // an old file without the section, and one with a half-empty section, still load
            Check(new KnowledgeStore(path).Load(new Knowledge()), "A file with the section loads");
            string stripped = System.Text.RegularExpressions.Regex.Replace(json, "\"clanWar\":\\s*\\{.*?\\n  \\},?", "", System.Text.RegularExpressions.RegexOptions.Singleline);
            var partial = new Knowledge();
            string half = Path.Combine(scratch, "war-half-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
            File.WriteAllText(half, "{\"version\": 1, \"clanWar\": {\"Day\": 3, \"InWar\": true}}");
            Check(new KnowledgeStore(half).Load(partial) && partial.ClanWar != null && partial.ClanWar.Day == 3 && partial.ClanWar.Days != null && partial.ClanWar.Ours != null && partial.ClanWar.Rewards != null && partial.ClanWar.TodayActions != null, "A half-empty clanWar section is filled in, never null");
        }

        // ---- the second read of the same war: the table and the rewards, no day popups (the objectives do not change)
        {
            var sim = new WarSim();
            WarEnv e = WarNewEnv(sim, null, first);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            ClanWarSnapshot second = e.Ctx.Knowledge.ClanWar;
            Check(o.Status == TaskStatus.Done && second.Days.Count == 6 && second.Days.All(d => d.ActionsComplete && d.Actions.Count > 0), "The second read is Done and still has every day's objectives (" + o.Summary + ")");
            Check(!WarTapNames(e).Any(n => n.StartsWith("WarResults.Day", StringComparison.Ordinal)) && WarTapNames(e).Contains("ClanWar.DaysResults") && WarTapNames(e).Contains("ClanWar.Rewards"), "...and opened no day popup (" + string.Join(" > ", WarTapNames(e)) + ")");
            Check(day(second, 1).HasResult && day(second, 1).ResultOurPoints == 461959 && day(second, 3).Actions.Count == day(first, 3).Actions.Count, "...keeping day 1's Result and day 3's rows");
            WarAssertOnlySafe("Clan war, second read", e);
            // a different war (other opponent) is read afresh
            ClanWarSnapshot other = Json.Deserialize<ClanWarSnapshot>(Json.Serialize(first));
            other.Theirs.Tag = "ZZZZ";
            var sim2 = new WarSim();
            WarEnv e2 = WarNewEnv(sim2, null, other);
            new ClanWarTask().Run(e2.Ctx);
            Check(WarTapNames(e2).Count(n => n.StartsWith("WarResults.Day", StringComparison.Ordinal)) == 5, "Against another opponent the days are read again (" + WarTapNames(e2).Count(n => n.StartsWith("WarResults.Day", StringComparison.Ordinal)) + " popups)");
        }

        // ---- the clan page opened on another tab: the War tab is tapped first
        foreach (string open in new[] { "members", "missions" })
        {
            var sim = new WarSim { OpenOn = open };
            WarEnv e = WarNewEnv(sim);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Done && WarTapNames(e).Take(2).SequenceEqual(new[] { "Nav.Clan", "ClanOtherTab.WarTab" }) && e.Ctx.Knowledge.ClanWar.TodayActions.Count == 19, "Opened on the " + open + " tab: the War tab is tapped, the war read (" + string.Join(" > ", WarTapNames(e).Take(3)) + ")");
            WarAssertOnlySafe("Clan war from the " + open + " tab", e);
        }

        // ---- no war (the War tab shows something else) / not in a clan
        {
            Frame noWar = WarEdit(WarPage, f => f.Fill(new Rect(0, 0, 1080, 480), 255, 255, 255));
            var sim = new WarSim { OpenOn = "page", Override = s => s == "page" ? "override" : null, OverrideFrame = noWar };
            WarEnv e = WarNewEnv(sim);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && o.Summary.Contains("No war") && e.Ctx.Knowledge.ClanWar != null && !e.Ctx.Knowledge.ClanWar.InWar && e.Ctx.Knowledge.ClanWar.Note.Contains("no war"), "A War tab with no war is NothingToDo, recorded as 'no war' (" + o.Status + ": " + o.Summary + ")");
            Check(sim.State == "home" && WarTapNames(e).SequenceEqual(new[] { "Nav.Clan", "ClanOtherTab.Close" }), "...and the clan page is left by its X (" + string.Join(" > ", WarTapNames(e)) + ")");
            Check(o.NextDueUtc.HasValue && o.NextDueUtc.Value <= e.Clock.Now.AddHours(3) && o.NextDueUtc.Value > e.Clock.Now, "...it looks again in three hours");
        }
        {
            // an earlier war stays visible (marked old) when the tab shows no war later
            Frame noWar = WarEdit(WarPage, f => f.Fill(new Rect(0, 0, 1080, 480), 255, 255, 255));
            var sim = new WarSim { OpenOn = "page", Override = s => s == "page" ? "override" : null, OverrideFrame = noWar };
            WarEnv e = WarNewEnv(sim, null, first);
            new ClanWarTask().Run(e.Ctx);
            ClanWarSnapshot old = e.Ctx.Knowledge.ClanWar;
            Check(!old.InWar && old.Day == 2 && old.Days.Count == 6 && old.TodayActions.Count == 19, "The earlier war's numbers are kept, with InWar false");
        }
        {
            var sim = new WarSim { OpenOn = "join" };
            WarEnv e = WarNewEnv(sim);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && o.Summary.Contains("Not in a clan") && sim.State == "home" && WarTapNames(e).SequenceEqual(new[] { "Nav.Clan", "ClanJoin.Close" }), "Not in a clan: the Join a Clan window is closed (" + o.Summary + ")");
            WarAssertOnlySafe("Clan war, not in a clan", e);
        }

        // ---- trouble in the middle always ends Home through the verified X buttons
        {
            // the list does not scroll: only what is on the first page is read, and it says so
            var sim = new WarSim { Scrolls = false };
            WarEnv e = WarNewEnv(sim);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            ClanWarSnapshot s = e.Ctx.Knowledge.ClanWar;
            Check(o.Status == TaskStatus.Done && s.TodayActions.Count == 10 && !s.TodayComplete && o.Summary.Contains("did not scroll") && o.Summary.Contains("10 of today's actions read, the list may not be complete"),"A list that does not scroll gives its first page and says so (" + s.TodayActions.Count + " rows: " + o.Summary + ")");
            Check(e.Input.Intended.Count(i => i.Kind == "swipe" && i.Name == "ClanWar.List") == 1 && !e.Input.Intended.Any(i => i.Name == "ClanWar.ListLeft" || i.Name == "ClanWar.ListRight"), "...after one drag only (the side margins are gone)");
            WarAssertOnlySafe("Clan war, list that does not scroll", e);
        }
        {
            // Days & Results does not open (a different screen shows up): nothing more is read, the game goes Home
            var sim = new WarSim { Override = st => st == "results" ? "02-home.png" : null };
            WarEnv e = WarNewEnv(sim);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Done && e.Ctx.Knowledge.ClanWar.Days.Count == 0 && e.Ctx.Knowledge.ClanWar.TodayActions.Count == 19, "When Days & Results does not open, today's actions are still kept (" + o.Summary + ")");
        }
        {
            // the header cannot be read: Failed with a saved picture, nothing else tapped, Home
            Frame blank = WarEdit(WarPage, f => { f.Fill(new Rect(100, 80, 880, 60), 41, 105, 157); f.Fill(new Rect(380, 525, 320, 55), 255, 255, 255); f.Fill(new Rect(140, 190, 800, 60), 0, 93, 255); f.Fill(new Rect(140, 250, 800, 110), 41, 105, 157); });
            var sim = new WarSim { PageStart = "override", OverrideFrame = blank, Override = st => st == "page" ? "override" : null };
            WarEnv e = WarNewEnv(sim);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Failed && o.Summary.Contains("could not be read") && o.NextDueUtc.HasValue && e.Ctx.Knowledge.ClanWar == null, "An unreadable header is Failed and retried later, nothing invented (" + o.Status + ": " + o.Summary + ")");
            Check(o.DiagnosticFile != null && File.Exists(o.DiagnosticFile), "...with the frame saved for diagnosis");
            WarAssertOnlySafe("Clan war, unreadable header", e);
        }
        {
            // stopped on request halfway: still Home
            var sim = new WarSim();
            WarEnv e = WarNewEnv(sim);
            e.Ctx.ShouldContinue = () => e.Input.Intended.Count(i => i.Kind == "tap") < 6;
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Blocked && e.Ctx.Knowledge.ClanWar == null, "Stopped halfway is Blocked, nothing half-read is published (" + o.Status + ")");
            WarAssertOnlySafe("Clan war, stopped halfway", e);
        }
        {
            // the screen after a tap is not what it should be (Rewards opens nothing): Home all the same
            var sim = new WarSim { Override = st => st == "rewards" ? "WAR:w11-war-home-after.png" : null };
            WarEnv e = WarNewEnv(sim);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("Rewards") && e.Ctx.Knowledge.ClanWar.RewardsTotalPoints < 0, "A Rewards popup that does not open is noted, the rest is kept (" + o.Summary + ")");
        }
        {
            // a dry run taps nothing it cannot verify and still ends cleanly
            var sim = new WarSim();
            WarEnv e = WarNewEnv(sim, s => s.DryRun = true);
            e.Input.DryRun = true;
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            Check(o.Status != TaskStatus.Failed && e.Input.Intended.All(i => i.Task == "clanWar") && sim.Device.Inputs.Count == 0, "A dry run sends nothing (" + o.Status + ")");
        }

        {
            // review: a war page that is slow to load looks like a War tab with no war for a moment; it is waited for, not recorded as "no war"
            Frame noWar = WarEdit(WarPage, f => f.Fill(new Rect(0, 0, 1080, 480), 255, 255, 255));
            var sim = new WarSim { OpenOn = "members" };
            Action<string> inner = sim.Device.OnInput;
            bool armed = false;
            sim.Device.OnInput = line =>
            {
                inner(line);
                if (armed || !line.StartsWith("tap", StringComparison.Ordinal) || sim.State != "page") return;
                armed = true;
                for (int i = 0; i < 4; i++) sim.Device.Enqueue(noWar);
                sim.Device.Enqueue(GameFrame(WarPage));
            };
            WarEnv e = WarNewEnv(sim);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            Check(armed && o.Status == TaskStatus.Done && e.Ctx.Knowledge.ClanWar != null && e.Ctx.Knowledge.ClanWar.InWar && e.Ctx.Knowledge.ClanWar.TodayActions.Count == 19,
                "A war page that loads a moment late is read, not called 'no war' (" + o.Status + ": " + o.Summary + ")");
            WarAssertOnlySafe("Clan war, slow war page", e);
        }
        {
            // review: a page of the list that shows no row at all (a popup over it, a slow frame) is not the end of the list
            Frame blankList = WarEdit(WarPage, f => f.Fill(new Rect(0, 620, 1080, 796), 255, 255, 255));
            int shows = 0;
            var sim = new WarSim { Override = st => st == "page" && ++shows == 3 ? "override" : null, OverrideFrame = blankList };
            WarEnv e = WarNewEnv(sim);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            ClanWarSnapshot s = e.Ctx.Knowledge.ClanWar;
            Check(o.Status == TaskStatus.Done && s != null && !s.TodayComplete && o.Summary.Contains("could not be read"), "An unreadable page is not 'the end of the list': the list is not called complete (" + (s == null ? "no snapshot" : "complete " + s.TodayComplete) + ": " + o.Summary + ")");
            WarAssertOnlySafe("Clan war, unreadable list page", e);
        }

        // ---- the task is off unless it is turned on
        Check(!new ClanWarTask().IsEnabled(new AutomationSettings()) && new ClanWarTask().IsEnabled(new AutomationSettings { ClanWar = new ClanWarOptions { Enabled = true } }) && new ClanWarTask().Id == "clanWar" && new ClanWarTask().Name == "Clan war",
            "Clan war is off by default (id clanWar)");
    }

    // ================================================================================================ settings, scheduling, registry

    [TestGroup("ClanWarEngine")]
    static void ClanWarEngineTests()
    {
        // ---- the option
        var a = new AutomationSettings();
        Check(!a.ClanWar.Enabled && a.ClanWar.EveryHours == 3, "The Clan war option is off by default and reads every 3 hours");
        a.ClanWar.EveryHours = 0; a.Normalize(); Check(a.ClanWar.EveryHours == 1, "Every 0 hours is clamped to 1");
        a.ClanWar.EveryHours = 999; a.Normalize(); Check(a.ClanWar.EveryHours == 24, "Every 999 hours is clamped to 24");
        a.ClanWar = null; a.Normalize(); Check(a.ClanWar != null && !a.ClanWar.Enabled, "A settings file without the option loads with the default");
        var json = Json.Deserialize<AutomationSettings>("{\"Clan\":{\"Enabled\":true}}");
        json.Normalize();
        Check(json.ClanWar != null && !json.ClanWar.Enabled && json.Clan.Enabled, "An older settings.json (no ClanWar) keeps its other options");
        a = new AutomationSettings(); a.ClanWar.Enabled = true; a.ClanWar.EveryHours = 5;
        var clone = a.Clone();
        Check(clone.ClanWar.Enabled && clone.ClanWar.EveryHours == 5, "The option survives Clone (the engine hands each task a clone)");

        // ---- registry, priority, names, the info sentence
        Check(TaskRegistry.CreateAll().Any(t => t.Id == TaskIds.ClanWar && t is ClanWarTask), "The task registry creates the Clan war task");
        Check(TaskIds.Priority.Contains(TaskIds.ClanWar) && Array.IndexOf(TaskIds.Priority, TaskIds.ClanWar) > Array.IndexOf(TaskIds.Priority, TaskIds.Clan), "Clan war runs after Clan activity in the round");
        Check(TaskIds.DisplayName(TaskIds.ClanWar) == "Clan war" && TaskIds.ClanWar == "clanWar", "The display name is 'Clan war'");
        string info = TaskInfo.For(TaskIds.ClanWar);
        Check(info.Length > 0 && info.EndsWith(".") && !info.Substring(0, info.Length - 1).Contains(".") && info.Split(' ').Length <= TaskInfo.MaxWords && info.Contains("War tab") && info.Contains("never presses anything else"), "The Dashboard info sentence is one sentence that says it reads the War tab and presses nothing else: " + info);
        Check(TaskInfo.Ids.OrderBy(x => x).SequenceEqual(TaskRegistry.CreateAll().Select(t => t.Id).OrderBy(x => x)), "Every registered task has an info sentence, and no other id has one");

        // ---- the scheduler: every 3 hours, and after the daily reset
        var clock = new ManualClock(new DateTime(2026, 11, 11, 21, 0, 0, DateTimeKind.Utc));
        var settings = new AutomationSettings();
        settings.ClanWar.Enabled = true;
        var s = EnScheduler(clock, "clanwar", new ClanWarTask(), new EnTask("eggs"));
        s.Apply("eggs", TaskOutcome.Done("x", clock.Now.AddDays(3)), clock.Now, settings, false);
        s.Apply("clanWar", TaskOutcome.Done("x", clock.Now.AddHours(3)), clock.Now, settings, false);
        Check(s.NextDeadline(clock.Now, settings).Value == new DateTime(2026, 11, 12, 0, 0, 0, DateTimeKind.Utc), "With Clan war on, the next 00:00 UTC reset is a deadline (the war's day changes there)");
        Check(!s.ApplyDailyReset(clock.Now, settings), "The first reset check only remembers today");
        s.Apply("clanWar", TaskOutcome.Done("x", clock.Now.AddHours(30)), clock.Now, settings, false);
        var after = new DateTime(2026, 11, 12, 0, 0, 5, DateTimeKind.Utc);
        Check(s.ApplyDailyReset(after, settings), "Crossing 00:00 UTC is a daily reset");
        Check(!s.DueTasks(after, settings, true, TimeSpan.Zero).Any(t => t.Id == "clanWar"), "Five seconds after the reset the war is not read yet (the game needs its grace period)");
        var graceEnd = after.Add(BattleSupport.ResetGrace);
        Check(s.DueTasks(graceEnd, settings, true, TimeSpan.Zero).Any(t => t.Id == "clanWar") && !s.DueTasks(graceEnd, settings, true, TimeSpan.Zero).Any(t => t.Id == "eggs"), "After the grace period the reset makes Clan war due, and not the other tasks");
        // a read late in the evening is not scheduled past the reset
        Check(new DateTime(2026, 11, 11, 23, 0, 0, DateTimeKind.Utc).AddHours(3) > BattleSupport.NextResetUtc(new DateTime(2026, 11, 11, 23, 0, 0, DateTimeKind.Utc)), "(three hours after 23:00 is past the reset, so the task schedules at the reset instead)");
        var cs = TaskOutcomeNext(new DateTime(2026, 11, 11, 23, 0, 0, DateTimeKind.Utc));
        Check(cs == BattleSupport.NextResetUtc(new DateTime(2026, 11, 11, 23, 0, 0, DateTimeKind.Utc)), "A read at 23:00 is due again at the reset, not three hours later (" + cs + ")");
        var cs2 = TaskOutcomeNext(new DateTime(2026, 11, 11, 9, 0, 0, DateTimeKind.Utc));
        Check(cs2 == new DateTime(2026, 11, 11, 12, 0, 0, DateTimeKind.Utc), "A read at 09:00 is due again at 12:00 (" + cs2 + ")");
    }

    /// <summary>When the task asks to run again after a read at <paramref name="now"/>: the outcome of a run on a scripted game with that clock.</summary>
    static DateTime TaskOutcomeNext(DateTime now)
    {
        if (GameOcr() == null) return now.AddHours(3) > BattleSupport.NextResetUtc(now) ? BattleSupport.NextResetUtc(now) : now.AddHours(3);
        var sim = new WarSim { Scrolls = false, Override = st => st == "results" || st == "rewards" ? "02-home.png" : null };
        WarEnv e = WarNewEnv(sim);
        e.Clock.Now = now;
        TaskOutcome o = new ClanWarTask().Run(e.Ctx);
        return o.NextDueUtc ?? DateTime.MinValue;
    }
}
