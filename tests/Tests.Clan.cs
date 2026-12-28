using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The clan support (2026-11-05, live captures research\captures\w5-clan-*.png): the two clan page screens, their catalog targets and forbidden zones,
// the navigator, the member-list reader and the Clan activity task. Nothing here touches an emulator.
public static partial class Tests
{
    const string ClMembers = "w5-clan-members.png", ClMembers2 = "w5-clan-members-2.png", ClMissions = "w5-clan-missions.png", ClClosedHome = "w5-clan-closed-home.png";

    static Frame ClCopy(Frame f) { return new Frame(f.Width, f.Height, (byte[])f.Bgra.Clone()); }
    static Frame ClEdit(string file, Action<Frame> edit) { Frame f = ClCopy(Capture(file)); edit(f); return f; }

    static bool ClIsClanPage(ScreenId id) { return id == ScreenId.ClanMembers || id == ScreenId.ClanOtherTab; }

    /// <summary>Copies a rectangle of one frame onto another at the same place (or at <paramref name="toY"/>), never below <paramref name="limitY"/>.</summary>
    static void ClPaste(Frame from, Rect area, Frame to, int toX, int toY, int limitY = 1920)
    {
        for (int y = 0; y < area.Height; y++)
            for (int x = 0; x < area.Width; x++)
            {
                if (toY + y >= limitY) return;
                var p = from.Px(area.X + x, area.Y + y);
                to.SetPx(toX + x, toY + y, p.r, p.g, p.b);
            }
    }

    /// <summary>
    /// The Members tab with a made-up member list built from the real rows: kind 0 = the grey KRV9 row, 1 = the blue own row, -1 = a grey row whose name
    /// is painted out (unreadable). Rows sit on the game's 142 px pitch from y 490; the one that crosses the grey band at the bottom is cut off like the game does.
    /// </summary>
    static Frame ClList(params int[] kinds)
    {
        Frame src = Capture(ClMembers);
        Frame f = ClCopy(src);
        f.Fill(new Rect(0, Layout.ClanListTop, 1080, Layout.ClanListBottom - Layout.ClanListTop), 255, 255, 255);
        ClPaste(src, new Rect(25, 1490, 90, 70), f, 25, 1490);   // the red back button stays
        for (int i = 0; i < kinds.Length; i++)
        {
            int top = 490 + 142 * i;
            ClPaste(src, new Rect(33, kinds[i] == 1 ? 632 : 490, 1014, 125), f, 33, top, Layout.ClanListBottom);
            if (kinds[i] < 0) f.Fill(new Rect(158, top + 4, 480, 48), 206, 206, 206);
        }
        return f;
    }

    // ================================================================================================ screens

    [TestGroup("ClanScreens")]
    static void ClanScreensTests()
    {
        var cls = new ScreenClassifier(GameOcr());
        Func<Frame, Classification> classify = f => cls.Classify(f);

        // ---- every live capture
        var members = classify(Capture(ClMembers));
        Check(members.Id == ScreenId.ClanMembers && members.Confidence >= ScreenClassifier.Trusted, "The Members tab is ClanMembers (" + members + ")");
        Check(classify(Capture(ClMembers2)).Id == ScreenId.ClanMembers, "The same page again is ClanMembers");
        var missions = classify(Capture(ClMissions));
        Check(missions.Id == ScreenId.ClanOtherTab && missions.Confidence >= ScreenClassifier.Trusted, "The Missions tab is ClanOtherTab (" + missions + ")");
        Check(classify(Capture(ClClosedHome)).Id == ScreenId.Home && classify(Capture("w5-home-forge-timer-5h50m.png")).Id == ScreenId.Home, "Home after the red X, and the Home with the 5h 50m timer, are Home");
        {
            // new members are only ever appended (stored values keep their numbers): 0.3.6 appended AutoRunning and the four war screens after ClanOtherTab
            var ids = Enum.GetValues(typeof(ScreenId)).Cast<ScreenId>().ToList();
            Check(ids.SkipWhile(s => s != ScreenId.ClanOtherTab).SequenceEqual(new[] { ScreenId.ClanOtherTab, ScreenId.AutoRunning, ScreenId.ClanWar, ScreenId.WarResults, ScreenId.WarDay, ScreenId.WarRewards, ScreenId.Announcement, ScreenId.UpdateRequired, ScreenId.Mounts, ScreenId.MountInfo, ScreenId.PetMerge, ScreenId.MountMerge, ScreenId.ClanRallies })
                && (int)ScreenId.AutoRunning == (int)ScreenId.ClanOtherTab + 1,
                "ClanOtherTab keeps its number and is followed only by AutoRunning, the four war screens, Announcement, UpdateRequired, Mounts, MountInfo, PetMerge, MountMerge and ClanRallies (stored values keep their numbers)");
        }

        // ---- no other capture is a clan page, and the clan pages are never any other screen
        int wrong = 0;
        foreach (var e in ExpectedScreens)
        {
            if (e.file.StartsWith("w5-clan", StringComparison.Ordinal) || e.file.StartsWith("w6-clan", StringComparison.Ordinal)) continue;
            Frame f = Frame.FromPng(Path.Combine(captures, e.file));
            if (ClIsClanPage(classify(f).Id)) { wrong++; Console.WriteLine("DIAG " + e.file + " was read as a clan page"); }
        }
        Check(wrong == 0, "No other capture (Home, PvP, dungeons, pets, tech, popups, the clan entry window) is read as a clan page (" + wrong + " wrong)");
        Check(classify(Capture("60-clan-entry.png")).Id == ScreenId.ClanJoin && classify(Capture("61-clan-search.png")).Id == ScreenId.ClanJoin, "The Join a Clan window is still ClanJoin");

        // ---- the evidence is several things, not one pixel
        Func<string, Frame, ScreenId, bool> expect = (what, f, id) =>
        {
            Classification c = classify(f);
            bool ok = c.Id == id;
            Check(ok, what + " -> " + id + (ok ? "" : " (got " + c + ")"));
            return ok;
        };
        Rect memTab = Layout.ClanTabBands[0], misTab = Layout.ClanTabBands[1], lockTab = Layout.ClanTabBands[2], warTab = Layout.ClanTabBands[3];
        Action<Frame, Rect, byte, byte, byte> paint = (f, r, R, G, B) => f.Fill(r, R, G, B);
        // other tabs selected
        expect("War selected (blue) and Members idle (dark)", ClEdit(ClMembers, f => { paint(f, memTab, 12, 18, 32); paint(f, warTab, 0, 93, 255); }), ScreenId.ClanOtherTab);
        expect("The locked tab selected", ClEdit(ClMembers, f => { paint(f, memTab, 12, 18, 32); paint(f, lockTab, 0, 93, 255); }), ScreenId.ClanOtherTab);
        // A clan page that cannot be fully read (the X in the clan slot over the page's band) is ClanOtherTab since 2026-11-06: it can always
        // be LEFT through the verified X, and it is never read as the member list (the owner: "To get out of the clan page you can just click any
        // of the menu buttons on the bottom"; before, such a page was Unknown and every round stalled on it).
        expect("Members selected on the Missions page's tab bar over a Members header (a page to leave, not the list)", ClEdit(ClMissions, f => { paint(f, misTab, 12, 18, 32); paint(f, memTab, 0, 93, 255); }), ScreenId.ClanOtherTab);
        // ambiguous tab bars: leave only
        expect("Two tabs blue (a cross-fade): a page to leave", ClEdit(ClMembers, f => paint(f, misTab, 0, 93, 255)), ScreenId.ClanOtherTab);
        expect("No tab blue: a page to leave", ClEdit(ClMembers, f => paint(f, memTab, 12, 18, 32)), ScreenId.ClanOtherTab);
        expect("A tab that is neither blue nor dark: a page to leave", ClEdit(ClMissions, f => paint(f, warTab, 200, 200, 200)), ScreenId.ClanOtherTab);
        // the page frame
        expect("No grey band at the page edges", ClEdit(ClMembers, f => { paint(f, new Rect(0, 1650, 40, 40), 255, 255, 255); }), ScreenId.Unknown);
        expect("The Members tab without the clan header (a page to leave, not the list)", ClEdit(ClMembers, f => paint(f, new Rect(0, 0, 1080, 200), 255, 255, 255)), ScreenId.ClanOtherTab);
        // a long, user-chosen clan name runs across the right half of the header's first line: still the Members tab
        expect("A long clan name across the header's first line (to x 930)", ClEdit(ClMembers, f => { for (int x = 600; x < 930; x += 16) f.Fill(new Rect(x, 24, 9, 54), 255, 255, 255); }), ScreenId.ClanMembers);
        expect("The Members tab without the white page margins (a page to leave, not the list)", ClEdit(ClMembers, f => paint(f, new Rect(0, 600, 30, 600), 30, 30, 60)), ScreenId.ClanOtherTab);
        // the clan slot
        Frame home = Capture("02-home.png");
        expect("The clan slot back to the banner (no red X): not a clan page", ClEdit(ClMembers, f => ClPaste(home, Layout.NavSlot(Layout.ClanSlot), f, Layout.NavSlot(Layout.ClanSlot).X, Layout.NavSlot(Layout.ClanSlot).Y)), ScreenId.Unknown);
        expect("The Missions page without the X in the clan slot", ClEdit(ClMissions, f => ClPaste(home, Layout.NavSlot(Layout.ClanSlot), f, Layout.NavSlot(Layout.ClanSlot).X, Layout.NavSlot(Layout.ClanSlot).Y)), ScreenId.Unknown);
        // a dialog over the page darkens everything (the member popup, a Rally confirmation): nothing is tappable there
        Frame dark = new Frame(1080, 1920);
        Func<Frame, double, Frame> dim = (f, a) => Blend(f, dark, a);
        expect("The Members page under a dimming popup", dim(Capture(ClMembers), 0.85), ScreenId.Unknown);
        expect("The Missions page under a dimming popup", dim(Capture(ClMissions), 0.85), ScreenId.Unknown);
        // cross-fades between the clan pages and everything else are never a confident wrong clan page
        int blends = 0, bad = 0;
        foreach (string clan in new[] { ClMembers, ClMissions })
            foreach (var e in ExpectedScreens.Where(x => !x.file.StartsWith("w5-clan", StringComparison.Ordinal) && !x.file.StartsWith("w6-clan", StringComparison.Ordinal)).Where((x, i) => i % 3 == 0))
            {
                Frame other = Frame.FromPng(Path.Combine(captures, e.file));
                if (!other.IsReference) continue;
                foreach (double alpha in new[] { 0.3, 0.5, 0.7 })
                {
                    blends++;
                    ScreenId id = classify(Blend(Capture(clan), other, alpha)).Id;
                    bool fromClan = clan == ClMembers ? ScreenId.ClanMembers == id : ScreenId.ClanOtherTab == id;
                    if (id != ScreenId.Unknown && id != e.id && !fromClan) { bad++; Console.WriteLine("DIAG blend " + clan + " + " + e.file + " @" + alpha + " -> " + id); }
                }
            }
        Check(bad == 0, "A cross-fade of a clan page and another screen is Unknown or one of the two (" + blends + " blends, " + bad + " wrong)");

        // ---- the classifier is fast on the clan pages too
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 5; i++) { classify(Capture(ClMembers)); classify(Capture(ClMissions)); }
        Check(watch.ElapsedMilliseconds < 4000, "Classifying the clan pages is quick (" + watch.ElapsedMilliseconds + " ms for 10 frames incl. PNG decoding)");
    }

    // ================================================================================================ catalog

    [TestGroup("ClanCatalog")]
    static void ClanCatalogTests()
    {
        Func<Frame, SafeInput> si = f => NewSafeInput(new FakeDevice(f), dryRun: true);
        Func<Target, ScreenId, Frame, InputResult> tap = (t, s, f) => si(f).Tap(t, s, "clan");

        // ---- registered, named, on the right screens
        Check(Catalog.Find("ClanMembers.Close") == Catalog.ClanMembers.Close && Catalog.Find("ClanOtherTab.Close") == Catalog.ClanOtherTab.Close && Catalog.Find("ClanOtherTab.MembersTab") == Catalog.ClanOtherTab.MembersTab,
            "The clan targets are in the catalog by name");
        Check(Catalog.ClanMembers.Close.BelongsTo(ScreenId.ClanMembers) && !Catalog.ClanMembers.Close.BelongsTo(ScreenId.ClanOtherTab) && Catalog.ClanOtherTab.Close.BelongsTo(ScreenId.ClanOtherTab)
            && Catalog.ClanOtherTab.MembersTab.BelongsTo(ScreenId.ClanOtherTab) && !Catalog.ClanOtherTab.MembersTab.BelongsTo(ScreenId.ClanMembers), "Each target belongs to exactly its own clan screen");
        Check(Catalog.CloseTargetOf(ScreenId.ClanMembers) == Catalog.ClanMembers.Close && Catalog.CloseTargetOf(ScreenId.ClanOtherTab) == Catalog.ClanOtherTab.Close, "The navigator's close target of each clan page is its X");
        Check(Catalog.All.Where(t => t.BelongsTo(ScreenId.ClanMembers)).Select(t => t.Name).OrderBy(n => n).SequenceEqual(new[] { "ClanMembers.Close", "ClanOtherTab.WarTab" }), "ClanMembers has two targets: the X and the War tab (0.3.6)");
        Check(Catalog.All.Where(t => t.BelongsTo(ScreenId.ClanOtherTab)).Select(t => t.Name).OrderBy(n => n).SequenceEqual(new[] { "ClanOtherTab.Close", "ClanOtherTab.MembersTab", "ClanOtherTab.WarTab" }), "ClanOtherTab has three targets: the X, the Members tab and the War tab (0.3.6)");
        Check(Catalog.ClanMembers.Close.Guard == null && Catalog.ClanOtherTab.Close.Guard == null && Catalog.ClanOtherTab.MembersTab.Guard == null, "No clan target needs a guard (none of them spends anything)");
        Check(Catalog.ClanMembers.Close.TapX == 757 && Catalog.ClanMembers.Close.TapY == 1810, "The X is tapped on the clan slot's circle (757,1810)");

        // ---- the X: verified on the real pixels (red circle AND white cross)
        InputResult r = tap(Catalog.ClanMembers.Close, ScreenId.ClanMembers, Capture(ClMembers));
        Check(r.Ok && !r.Sent && r.Action.Contains("757,1810"), "ClanMembers.Close is accepted on the Members tab (" + r.Reason + ")");
        r = tap(Catalog.ClanOtherTab.Close, ScreenId.ClanOtherTab, Capture(ClMissions));
        Check(r.Ok, "ClanOtherTab.Close is accepted on the Missions tab (" + r.Reason + ")");
        r = tap(Catalog.ClanMembers.Close, ScreenId.ClanMembers, Capture(ClMissions));
        Check(!r.Ok && r.Refusal == Refusal.WrongScreen, "ClanMembers.Close is refused on the Missions page: wrong screen (" + r.Refusal + ")");
        r = tap(Catalog.ClanOtherTab.Close, ScreenId.ClanOtherTab, Capture(ClMembers));
        Check(!r.Ok && r.Refusal == Refusal.WrongScreen, "ClanOtherTab.Close is refused on the Members tab: wrong screen (" + r.Refusal + ")");
        r = tap(Catalog.ClanMembers.Close, ScreenId.ClanMembers, Capture("02-home.png"));
        Check(!r.Ok, "The X is refused on Home, where the clan slot shows the banner (" + r.Refusal + ")");
        Frame noCross = ClEdit(ClMembers, f =>
        {
            for (int y = 1780; y < 1840; y++) for (int x = 722; x < 792; x++) { var p = f.Px(x, y); if (p.r > 225 && p.g > 225 && p.b > 225) f.SetPx(x, y, 225, 30, 30); }
        });
        r = tap(Catalog.ClanMembers.Close, ScreenId.ClanMembers, noCross);
        Check(!r.Ok && r.Refusal == Refusal.VerifierFailed, "A red circle without the white cross is refused by the verifier (" + r.Refusal + ")");
        r = tap(Catalog.ClanMembers.Close, ScreenId.ClanMembers, ClEdit(ClMembers, f => f.Fill(new Rect(707, 1765, 100, 90), 0, 0, 0)));
        Check(!r.Ok, "The X is refused when the clan slot is empty (" + r.Refusal + ")");

        // ---- the Members tab: needs the word, and an idle tab (OCR)
        if (GameOcr() == null) Check(true, "No OCR engine: the Members tab target checks are skipped");
        else
        {
            r = tap(Catalog.ClanOtherTab.MembersTab, ScreenId.ClanOtherTab, Capture(ClMissions));
            Check(r.Ok && r.Action.Contains("177,1670"), "ClanOtherTab.MembersTab is accepted on the Missions tab (" + r.Reason + " " + r.Action + ")");
            r = tap(Catalog.ClanOtherTab.MembersTab, ScreenId.ClanOtherTab, ClEdit(ClMissions, f => f.Fill(Layout.ClanMembersTabWord, 12, 18, 32)));
            Check(!r.Ok && r.Refusal == Refusal.VerifierFailed, "The Members tab is refused when its label is gone (" + r.Refusal + ")");
            r = tap(Catalog.ClanOtherTab.MembersTab, ScreenId.ClanOtherTab, ClEdit(ClMissions, f => f.Fill(Layout.ClanMembersTab, 0, 93, 255)));
            Check(!r.Ok, "The Members tab is refused when it is blue (selected) and the page still reads as another tab (" + r.Refusal + ")");
            r = tap(Catalog.ClanOtherTab.MembersTab, ScreenId.ClanMembers, Capture(ClMembers));
            Check(!r.Ok, "The Members tab is refused on the Members tab itself");
        }

        // ---- forbidden zones: no clan target touches one, and every forbidden thing is covered
        foreach (ScreenId s in new[] { ScreenId.ClanMembers, ScreenId.ClanOtherTab })
            foreach (Target t in Catalog.All.Where(x => x.BelongsTo(s)))
                foreach (Zone z in Catalog.Forbidden(s))
                    Check(!z.Rect.Intersects(t.Rect) && !z.Rect.Contains(t.TapX, t.TapY), t.Name + " does not overlap " + z.Name + " on " + s);
        // 0.3.10: the member rows are carved around the list's drag corridor (MemberRows* tiles), and the corridor itself is a zone that refuses every tap
        {
            var zs = Catalog.Forbidden(ScreenId.ClanMembers);
            Rect rows = new Rect(0, Layout.ClanListTop, 1080, Layout.ClanTabBarTop - Layout.ClanListTop);
            var rowZones = zs.Where(z => z.Name.StartsWith("MemberRows", StringComparison.Ordinal)).ToList();
            int uncovered = 0;
            for (int y = rows.Y; y < rows.Bottom; y += 7) for (int x = rows.X; x < rows.Right; x += 7) if (!rowZones.Any(z => z.Rect.Contains(x, y))) uncovered++;
            Check(zs.Count(z => z.Name == "ClanHeader" || z.Name == "ClanAnnouncement") == 2 && rowZones.Count >= 2 && uncovered == 0
                && rowZones.Count(z => z.DragCorridor != null) == 1 && rowZones.Single(z => z.DragCorridor != null).Rect.Equals(Catalog.ClanMembers.List.Rect),
                "The Members tab forbids its header, announcement and every point of the member rows (" + uncovered + " uncovered); only the corridor's zone lets its drag through");
        }
        Check(Catalog.Forbidden(ScreenId.ClanOtherTab).Any(z => z.Name == "ClanPageContent" && z.Rect.Y == 0 && z.Rect.Bottom == Layout.ClanTabBarTop && z.Rect.Width == 1080), "The other tabs forbid everything above the tab bar");
        Check(Catalog.Forbidden(ScreenId.ClanOtherTab).Any(z => z.Name == "GemBalance") && Catalog.Forbidden(ScreenId.ClanMembers).Any(z => z.Name == "ShopNav"), "The global zones (gem balance, Shop nav) still apply on the clan pages");

        // every point that matters, refused for a manual tap too (the phone's screen view uses TapManual)
        Frame list = ClList(0, 0, 1, 0, 0, 0, 0, 0);
        var points = new List<(string what, Frame f, int x, int y)>
        {
            ("settings gear", Capture(ClMembers), 1016, 157), ("gear (left edge)", Capture(ClMembers), 950, 112), ("gear (bottom right)", Capture(ClMembers), 1078, 204),
            ("announcement pencil", Capture(ClMembers), 980, 452), ("announcement card button", Capture(ClMembers), 1038, 452), ("announcement text", Capture(ClMembers), 150, 282),
            ("the member KRV9", Capture(ClMembers), 540, 552), ("the member's avatar", Capture(ClMembers), 100, 552), ("the own row", Capture(ClMembers), 540, 694), ("a role label", Capture(ClMembers), 960, 551),
            ("the red back button", Capture(ClMembers), 70, 1525), ("empty list space", Capture(ClMembers), 540, 1100),
            ("a cut-off Rally", Capture(ClMissions), 837, 1410),
            ("mission info button", Capture(ClMissions), 907, 330), ("gem balance", Capture(ClMissions), 975, 70), ("gem plus", Capture(ClMissions), 900, 90), ("energy", Capture(ClMissions), 140, 70),
            ("the Missions sub-tab", Capture(ClMissions), 416, 1488), ("the Rallies sub-tab", Capture(ClMissions), 664, 1488), ("the mission card", Capture(ClMissions), 540, 450), ("the back button", Capture(ClMissions), 70, 1525),
            ("Shop (Members)", Capture(ClMembers), 970, 1810), ("Shop (Missions)", Capture(ClMissions), 970, 1810)
        };
        for (int row = 0; row < 8; row++) points.Add(("composited row " + row, list, 540, 552 + 142 * row));
        foreach (var p in points)
        {
            InputResult m = NewSafeInput(new FakeDevice(p.f), dryRun: true).TapManual(p.x, p.y);
            Check(!m.Ok && m.Refusal == Refusal.ForbiddenZone, "A tap on the " + p.what + " (" + p.x + "," + p.y + ") is refused as a forbidden zone (" + (m.Ok ? "ACCEPTED" : m.Refusal.ToString()) + ")");
        }
        // the grid sweep: above the tab bar of either clan page a person can tap nothing but the three whole blue Rally buttons (0.6.30)
        List<RallyButton> rally = Readers.RallyButtonFaces(Capture(ClMissions));
        Check(rally.Count == 3 && rally.All(b => !b.Red) && new[] { 488, 801, 1114 }.All(y => rally.Any(b => b.Rect.Contains(837, y))), "The Missions page has three whole Rally buttons (" + string.Join(", ", rally) + ")");
        foreach (string file in new[] { ClMembers, ClMissions })
        {
            SafeInput person = NewSafeInput(new FakeDevice(Capture(file)), dryRun: true);
            person.SaveDiagnostics = false;
            var pressed = new HashSet<int>();
            int wrong = 0; string first = null;
            for (int y = 2; y < Layout.ClanTabBarTop; y += 9)
                for (int x = 2; x < 1080; x += 9)
                {
                    if (!person.TapManual(x, y).Ok) continue;
                    int at = file == ClMissions ? rally.FindIndex(b => b.Rect.Contains(x, y)) : -1;
                    if (at >= 0) pressed.Add(at);
                    else { wrong++; if (first == null) first = x + "," + y; }
                }
            Check(wrong == 0, "A manual tap above the tab bar of " + file + " is refused" + (file == ClMissions ? " outside the Rally buttons" : "") + " (" + wrong + " accepted, first " + first + ")");
            if (file == ClMissions) Check(GameOcr() == null || pressed.Count == 3, "...and each of the three Rally buttons can be pressed by hand (" + pressed.Count + ")");
        }
        // what is tappable: the tab bar and the X
        InputResult tab = NewSafeInput(new FakeDevice(Capture(ClMissions)), dryRun: true).TapManual(178, 1668);
        InputResult x1 = NewSafeInput(new FakeDevice(Capture(ClMissions)), dryRun: true).TapManual(757, 1810);
        Check(tab.Ok && x1.Ok, "On the Missions page the tab bar and the X can be tapped (" + tab.Reason + " / " + x1.Reason + ")");
    }

    // ================================================================================================ navigator

    static SimGame ClanSim(string start, string clanPage)
    {
        return new SimGame(start)
            .Link("02-home.png", "Nav.Clan", clanPage)
            .Link(ClMembers, "ClanMembers.Close", "02-home.png").Link(ClMembers2, "ClanMembers.Close", "02-home.png")
            .Link(ClMissions, "ClanOtherTab.Close", "02-home.png").Link(ClMissions, "ClanOtherTab.MembersTab", ClMembers)
            .Link("60-clan-entry.png", "ClanJoin.Close", "02-home.png");
    }

    [TestGroup("ClanNavigator")]
    static void ClanNavigatorTests()
    {
        Check(Navigator.CanReach(ScreenId.ClanMembers) && Navigator.CanReach(ScreenId.ClanJoin) && Navigator.CanReach(ScreenId.Home), "The navigator can reach ClanMembers");
        SimGame g; NavResult r;

        g = ClanSim("02-home.png", ClMembers); r = Go(g, ScreenId.ClanMembers);
        Check(r.Arrived && r.Screen == ScreenId.ClanMembers && g.Taps.SequenceEqual(new[] { "Nav.Clan" }), "Home to the member list: the clan icon only (" + string.Join(" > ", g.Taps) + ")");

        g = ClanSim("02-home.png", "60-clan-entry.png"); r = Go(g, ScreenId.ClanMembers);
        Check(!r.Arrived && r.Blocker == Blocker.NotInClan && r.Screen == ScreenId.ClanJoin && g.Taps.SequenceEqual(new[] { "Nav.Clan" }), "Not in a clan: the Join a Clan window stops the walk as NotInClan, nothing else is tapped (" + r + ")");
        r = Go(g, ScreenId.Home);
        Check(r.Arrived && g.Taps.SequenceEqual(new[] { "Nav.Clan", "ClanJoin.Close" }), "...and Home leaves it with its own X (" + string.Join(" > ", g.Taps) + ")");

        g = ClanSim(ClMembers, ClMembers); r = Go(g, ScreenId.ClanMembers);
        Check(r.Arrived && g.Taps.Count == 0, "Already on the Members tab: no tap");
        g = ClanSim(ClMembers, ClMembers); r = Go(g, ScreenId.Home);
        Check(r.Arrived && r.Screen == ScreenId.Home && g.Taps.SequenceEqual(new[] { "ClanMembers.Close" }), "Members tab to Home: the clan X (" + string.Join(" > ", g.Taps) + ")");
        g = ClanSim(ClMissions, ClMissions); r = Go(g, ScreenId.Home);
        Check(r.Arrived && g.Taps.SequenceEqual(new[] { "ClanOtherTab.Close" }), "Another tab to Home: the clan X, no tab needed (" + string.Join(" > ", g.Taps) + ")");
        g = ClanSim("02-home.png", ClMissions); r = Go(g, ScreenId.Home);
        Check(r.Arrived && g.Taps.Count == 0, "Home to Home: no tap");
        g = ClanSim(ClMissions, ClMissions); r = Go(g, ScreenId.PvpLeague);
        Check(!r.Arrived && g.Taps.Count >= 1 && g.Taps[0] == "ClanOtherTab.Close" && g.Taps.All(t => t == "ClanOtherTab.Close" || t == "Nav.Pvp" || t.StartsWith("?", StringComparison.Ordinal)), "From the Missions tab to another page the walk starts with the X (" + string.Join(" > ", g.Taps) + ")");

        if (GameOcr() == null) Check(true, "No OCR engine: the Members tab walk is skipped");
        else
        {
            g = ClanSim("02-home.png", ClMissions); r = Go(g, ScreenId.ClanMembers);
            Check(r.Arrived && r.Screen == ScreenId.ClanMembers && g.Taps.SequenceEqual(new[] { "Nav.Clan", "ClanOtherTab.MembersTab" }), "The page opens on Missions: the Members tab brings the list (" + string.Join(" > ", g.Taps) + ")");
            g = ClanSim(ClMissions, ClMissions); r = Go(g, ScreenId.ClanMembers);
            Check(r.Arrived && g.Taps.SequenceEqual(new[] { "ClanOtherTab.MembersTab" }), "Missions to Members: only the tab");
        }

        // a clan member never lands in the Join a Clan window: asking for it from the clan page is refused, not looped
        g = ClanSim(ClMembers, ClMembers); r = Go(g, ScreenId.ClanJoin);
        Check(!r.Arrived && r.Blocker == Blocker.Unsupported && g.Taps.Count == 0, "From the member list there is no way to the Join a Clan window: Unsupported, no tap (" + r + ")");
        g = ClanSim("02-home.png", ClMembers); r = Go(g, ScreenId.ClanJoin);
        Check(!r.Arrived && g.Taps.SequenceEqual(new[] { "Nav.Clan" }) && r.Screen == ScreenId.ClanMembers, "Asking for the Join a Clan window as a clan member opens the page once and stops (" + string.Join(" > ", g.Taps) + ")");

        // a stuck X ends as Stuck after three taps, never a loop of other taps
        g = new SimGame(ClMembers); r = Go(g, ScreenId.Home);
        Check(!r.Arrived && r.Blocker == Blocker.Stuck && g.Taps.Count == 3 && g.Taps.All(t => t.StartsWith("?", StringComparison.Ordinal) || t == "ClanMembers.Close"), "An X that does nothing ends as Stuck after 3 taps (" + r + ")");
    }

    // ================================================================================================ reader

    [TestGroup("ClanReader")]
    static void ClanReaderTests()
    {
        // pure text rules
        string[] onlineForms = { "Online", "nline", "nnline", "Onlin", "online" };
        foreach (string t in onlineForms) Equal("Online", Readers.LastActiveFrom(t), "'" + t + "' reads as Online");
        Equal("15m ago", Readers.LastActiveFrom("15m ago"), "15m ago is kept as shown");
        Equal("3h ago", Readers.LastActiveFrom("3h ago"), "3h ago is kept as shown");
        Equal("2d ago", Readers.LastActiveFrom("Last seen 2d ago"), "An age inside other words keeps the age part");
        Equal("12 min ago", Readers.LastActiveFrom("12 min ago"), "'12 min ago' is an age");
        Equal("Offline", Readers.LastActiveFrom("Offline"), "Offline (no age) is kept as Offline");
        Equal("Just now", Readers.LastActiveFrom("just now"), "Just now is kept");
        Check(Readers.LastActiveFrom("Leader") == null && Readers.LastActiveFrom("") == null && Readers.LastActiveFrom(null) == null && Readers.LastActiveFrom("1.58b") == null, "A role, a power or nothing is not a last-active text");
        Equal("Leader", Readers.CanonicalRole("Leader"), "Role Leader"); Equal("Commander", Readers.CanonicalRole("Comrnander"), "Role Commander survives a slip");
        Equal("R3", Readers.CanonicalRole("R3"), "Role R3"); Equal("Elder", Readers.CanonicalRole("Elder"), "Role Elder"); Equal("Member", Readers.CanonicalRole(" Member "), "Role Member");
        Check(Readers.CanonicalRole("gem") == null && Readers.CanonicalRole(null) == null, "Junk is not a role");
        int have, cap;
        Check(Readers.TryMemberCount("Members: 2/50", out have, out cap) && have == 2 && cap == 50, "Members: 2/50");
        Check(Readers.TryMemberCount("members: 2150", out have, out cap) && have == 2 && cap == 50, "Members: 2150 is 2 of 50 (the slash read as a one)");
        Check(Readers.TryMemberCount("members: 12150", out have, out cap) && have == 12 && cap == 50, "Members: 12150 is 12 of 50");
        Check(Readers.TryMemberCount("members: 50150", out have, out cap) && have == 50 && cap == 50, "Members: 50150 is 50 of 50");
        Check(!Readers.TryMemberCount("members:", out have, out cap) && !Readers.TryMemberCount("", out have, out cap), "No count in the text: false");

        // the hook is plugged in
        Check(Readers.ClanMembersReady && Readers.ClanMembersReader != null, "The member list reader is plugged in (ClanMembersReady)");
        ClanMembersInfo blank = Readers.ClanMembers(new Frame(1080, 1920), GameOcr());
        Check(blank.Confidence == 0 && blank.Rows.Count == 0 && blank.Notes.Count > 0, "A blank frame reads as nothing, with a note (" + string.Join("; ", blank.Notes) + ")");
        var saved = Readers.ClanMembersReader;
        try
        {
            Readers.ClanMembersReader = (f, o) => { throw new InvalidOperationException("boom"); };
            ClanMembersInfo failed = Readers.ClanMembers(Capture(ClMembers), GameOcr());
            Check(failed.Confidence == 0 && failed.Notes.Any(n => n.Contains("boom")), "A reader that throws is a confidence 0 reading with the reason");
            Readers.ClanMembersReader = null;
            Check(!Readers.ClanMembersReady && Readers.ClanMembers(Capture(ClMembers), GameOcr()).Confidence == 0, "Without a reader the hook says so and reads nothing");
        }
        finally { Readers.ClanMembersReader = saved; }

        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the reader checks are skipped"); return; }

        // ---- the live capture
        foreach (string file in new[] { ClMembers, ClMembers2 })
        {
            ClanMembersInfo info = Readers.ClanMembers(Capture(file), ocr);
            string head = file + ": ";
            Check(info.Confidence >= 0.9, head + "confidence " + info.Confidence + " (" + string.Join("; ", info.Notes) + ")");
            Equal("EmberHold [HOLD]", info.ClanName, head + "clan name");
            Equal("Tier-E", info.Tier, head + "tier");
            Check(info.TotalPower.HasValue && Math.Abs(info.TotalPower.Value - 1.94e9) < 1e6, head + "total power 1.94b (" + info.TotalPower + ")");
            Check(info.MemberCount == 2 && info.MemberCapacity == 50, head + "members 2 of 50 (" + info.MemberCount + "/" + info.MemberCapacity + ")");
            Check(info.Rows.Count == 2 && info.SkippedRows == 0, head + "two rows, none skipped (" + info.Rows.Count + ")");
            ClanMemberRow a = info.Rows[0], b = info.Rows[1];
            Equal("KRV9", a.Name, head + "row 1 name"); Equal("Leader", a.Role, head + "row 1 role");
            Check(a.Power.HasValue && Math.Abs(a.Power.Value - 1.58e9) < 1e6, head + "row 1 power 1.58b (" + a.Power + ")");
            // the second capture was taken a moment later: KRV9 had gone offline (dark grey text, the game's own offline form)
            Equal(file == ClMembers ? "Online" : "2m ago", a.LastActiveText, head + "row 1 last active"); Check(!a.IsSelf, head + "row 1 is not the own row");
            Check(Fuzzy.Whole("Corvo58", b.Name) <= 1, head + "row 2 name reads Corvo58 within one slip (OCR reads '" + b.Name + "'; the task takes the own card's spelling)");
            Equal("Commander", b.Role, head + "row 2 role");
            Check(b.Power.HasValue && Math.Abs(b.Power.Value - 355e6) < 1e4, head + "row 2 power 355m (" + b.Power + ")");
            Check(b.IsSelf && b.LastActiveText == "self", head + "row 2 is the own row (blue, no last-active line): 'self'");
            Check(a.Rect.Y >= 486 && a.Rect.Y <= 494 && a.Rect.Height >= 118 && b.Rect.Y >= 628 && b.Rect.Y <= 636 && b.Rect.X == 33, head + "row rectangles sit where the cards are (" + a.Rect + ", " + b.Rect + ")");
            Check(info.ReachedEnd, head + "the list ends (white below the last row, 2 of 2 read)");
        }

        // ---- a frame that is not the Members tab reads as nothing
        foreach (string other in new[] { ClMissions, ClClosedHome, "02-home.png", "60-clan-entry.png" })
        {
            ClanMembersInfo wrongPage = Readers.ClanMembers(Capture(other), ocr);
            Check(wrongPage.Confidence == 0 && wrongPage.Rows.Count == 0, other + " is not the Members tab: nothing is read");
        }

        // ---- composited lists: the real rows copied to more positions
        Func<Frame, ClanMembersInfo> read = f => Readers.ClanMembers(f, ocr);
        ClanMembersInfo three = read(ClList(0, 0, 1));
        Check(three.Rows.Count == 3 && three.Rows.Select(x => x.Rect.Y).Zip(new[] { 490, 632, 774 }, (y, e) => Math.Abs(y - e) <= 4).All(x => x) && three.ReachedEnd && three.Rows[2].IsSelf && !three.Rows[0].IsSelf && !three.Rows[1].IsSelf,
            "Three rows (the own row last): rows 142 px apart, only the blue one is the own row, the list ends (" + three.Rows.Count + " rows at " + string.Join(",", three.Rows.Select(x => x.Rect.Y)) + ")");
        ClanMembersInfo seven = read(ClList(0, 0, 0, 1, 0, 0, 0));
        Check(seven.Rows.Count == 7 && seven.Rows.Select((x, i) => Math.Abs(x.Rect.Y - (490 + 142 * i)) <= 4).All(x => x) && seven.Rows.Count(x => x.IsSelf) == 1 && seven.Rows[3].IsSelf && seven.SkippedRows == 0,
            "Seven rows fill the page: positions " + string.Join(",", seven.Rows.Select(x => x.Rect.Y)) + ", own row 4th (" + seven.Rows.Count + " read, " + seven.SkippedRows + " skipped)");
        Check(seven.Rows.All(x => x.Name == "KRV9" || Fuzzy.Whole("Corvo58", x.Name) <= 1) && seven.Rows.Where(x => !x.IsSelf).All(x => x.Role == "Leader" && x.LastActiveText == "Online"), "Every composited row is read like its original");
        ClanMembersInfo cut = read(ClList(0, 0, 0, 0, 0, 0, 0, 0));
        Check(cut.Rows.Count == 7 && cut.SkippedRows == 1 && !cut.ReachedEnd, "An eighth row cut off by the page edge is not read and the list is NOT at its end (" + cut.Rows.Count + " read, " + cut.SkippedRows + " skipped, end " + cut.ReachedEnd + ")");
        ClanMembersInfo unreadable = read(ClList(0, -1, 0));
        Check(unreadable.Rows.Count == 2 && unreadable.SkippedRows == 1 && !unreadable.ReachedEnd && unreadable.Rows.All(x => x.Name == "KRV9"), "A row whose name cannot be read is skipped, never invented; the list is not called complete");
        ClanMembersInfo none = read(ClList());
        Check(none.Confidence == 0 && none.Rows.Count == 0 && none.Notes.Count > 0, "A page with no rows reads as nothing (" + string.Join("; ", none.Notes) + ")");
        ClanMembersInfo allBlank = read(ClList(-1, -1));
        Check(allBlank.Rows.Count == 0 && allBlank.Confidence == 0 && allBlank.SkippedRows == 2, "A page whose names are all unreadable reads as nothing (2 skipped)");

        // ---- an offline row, rendered with a plain font (the game's own offline text has not been captured)
        Frame offline = ClEdit(ClMembers, f =>
        {
            f.Fill(new Rect(158, 576, 340, 34), 206, 206, 206);
            using (Bitmap bmp = f.ToBitmap())
            using (Graphics gfx = Graphics.FromImage(bmp))
            using (var font = new Font("Arial", 19f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(Color.FromArgb(70, 70, 70)))
            {
                gfx.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                gfx.DrawString("3h ago", font, brush, 160f, 580f);
                Frame back = Frame.FromBitmap(bmp);
                Array.Copy(back.Bgra, f.Bgra, f.Bgra.Length);
            }
        });
        ClanMembersInfo off = read(offline);
        Check(off.Rows.Count == 2 && off.Rows[0].LastActiveText == "3h ago", "An offline row reads its age as shown ('" + (off.Rows.Count > 0 ? off.Rows[0].LastActiveText : "-") + "')");
    }

    // ================================================================================================ task

    static BattSim ClBattSim(string clanPage)
    {
        return new BattSim("02-home.png")
            .Link("02-home.png", "Nav.Clan", clanPage)
            .Link(ClMembers, "ClanMembers.Close", "02-home.png").Link(ClMissions, "ClanOtherTab.Close", "02-home.png").Link(ClMissions, "ClanOtherTab.MembersTab", ClMembers)
            .Link("60-clan-entry.png", "ClanJoin.Close", "02-home.png");
    }

    static readonly string[] ClanTaps = { "Nav.Clan", "ClanMembers.Close", "ClanOtherTab.Close", "ClanOtherTab.MembersTab", "ClanJoin.Close" };

    /// <summary>Nothing the clan task did may have touched a row, the gear, the announcement buttons, a Rally button, War or chat: only the clan icon, the tab bar's Members tab and the Xs.</summary>
    static void ClAssertOnlySafe(string label, BattEnv env)
    {
        var bad = new List<string>();
        foreach (IntendedInput i in env.Input.Intended)
        {
            // 0.3.10: the member list is scrolled with slow drags through the plain middle of the cards, and with nothing else
            if (i.Kind == "swipe")
            {
                bool listDrag = i.Name == "ClanMembers.List" && i.Screen == ScreenId.ClanMembers && i.Ms >= 1500 && i.X1 == 640 && i.X2 == 640
                    && Catalog.ClanMembers.List.Rect.Contains(i.X1, i.Y1) && Catalog.ClanMembers.List.Rect.Contains(i.X2, i.Y2) && i.Y1 - i.Y2 >= 150;
                if (!listDrag) bad.Add(i + " is not a slow upward drag through the middle of the member cards");
                continue;
            }
            if (!ClanTaps.Contains(i.Name)) bad.Add(i.Name + " is not one of the clan task's targets");
            if (i.Kind != "tap") bad.Add(i + " is not a tap");
            if (ClIsClanPage(i.Screen) && i.Y1 < Layout.ClanTabBarTop) bad.Add(i + " is above the clan tab bar");
            if (i.Screen == ScreenId.ClanOtherTab && i.Name == "ClanOtherTab.MembersTab" && !(Layout.ClanMembersTab.Contains(i.X1, i.Y1))) bad.Add(i + " is not on the Members tab");
            if ((i.X1 >= 940 && i.Y1 >= 100 && i.Y1 <= 215) || (i.X1 >= 930 && i.Y1 >= 405 && i.Y1 <= 500 && ClIsClanPage(i.Screen))) bad.Add(i + " is on the gear or the announcement buttons");
            if (ClIsClanPage(i.Screen) && i.X1 >= 700 && i.X1 <= 930 && i.Y1 >= 440 && i.Y1 <= 1440) bad.Add(i + " is on a Rally button");
            if (i.Screen == ScreenId.Home && i.Y1 >= 1640 && i.Y1 <= 1745) bad.Add(i + " is on the chat strip");
        }
        Check(bad.Count == 0, label + ": only the clan icon, the Members tab and the clan X were tapped, and only the member list was dragged (" + string.Join("; ", bad) + ")");
        BattAssertSafe(label, env, "clan");
    }

    [TestGroup("ClanTask")]
    static void ClanTaskTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: the clan task checks are skipped"); return; }
        Func<BattSim, BattEnv> env = sim => BattNewEnv(sim, s => { s.Clan.Enabled = true; s.Clan.InactiveDays = 3; });

        // ---- Home -> clan icon -> Members -> read -> X -> Home
        {
            BattSim sim = ClBattSim(ClMembers);
            BattEnv e = env(sim);
            e.Ctx.Knowledge.OwnCard = new StatCard { Name = "Corvo58", Power = 339e6 };
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Done && o.Summary.StartsWith("Scanned 2 clan member(s)", StringComparison.Ordinal) && !o.Summary.Contains("first page") && o.Summary.Contains("nobody is inactive"), "A scan: Done, 2 members, nobody inactive (" + o.Summary + ")");
            Check(e.Names.SequenceEqual(new[] { "Nav.Clan", "ClanMembers.Close" }) && sim.Current == "02-home.png", "Home -> clan icon -> Members -> X -> Home [" + e.Taken + "]");
            ClanSnapshot k = e.Ctx.Knowledge.Clan;
            Check(k != null && k.ClanName == "EmberHold [HOLD]" && k.Members.Count == 2 && k.Note == null, "Knowledge has the clan name and both members, complete (note " + (k == null ? "-" : k.Note) + ")");
            ClanMember mdt = k.Members.Single(m => m.Name == "KRV9"), me = k.Members.Single(m => m.Name == "Corvo58");
            Check(mdt.Role == "Leader" && Math.Abs(mdt.Power - 1.58e9) < 1e6 && mdt.LastActiveText == "Online" && mdt.LastSeenUtc == e.Clock.Now, "KRV9: Leader, 1.58b, Online, seen now");
            Check(me.Role == "Commander" && Math.Abs(me.Power - 355e6) < 1e4 && me.LastActiveText == "self" && me.LastSeenUtc == e.Clock.Now, "Corvo58 (own row, spelled as the own card has it): Commander, 355m, active now");
            Check(e.History.Count("clan/2026-11") == 1 && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - e.Clock.Now).TotalHours - 12) < 0.1, "One scan in the month file, next one in ScanEveryHours");
            ClAssertOnlySafe("Clan scan", e);

            // an hour later the same page: still nobody inactive, the history has two scans, the own row is never inactive
            e.Clock.Now = e.Clock.Now.AddDays(5);
            TaskOutcome o2 = new ClanTask().Run(e.Ctx);
            Check(o2.Status == TaskStatus.Done && o2.Summary.Contains("nobody is inactive") && e.History.Count("clan/2026-11") == 2, "A scan five days later: still nobody is inactive (the own row is 'self', KRV9 is online) (" + o2.Summary + ")");
            ClAssertOnlySafe("Clan scan twice", e);
        }

        // ---- the same page a moment later: KRV9 shows "2m ago" (the game's offline form, captured live)
        {
            BattSim sim = ClBattSim(ClMembers2).Link(ClMembers2, "ClanMembers.Close", "02-home.png");
            BattEnv e = env(sim);
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            ClanMember mdt = e.Ctx.Knowledge.Clan == null ? null : e.Ctx.Knowledge.Clan.Members.SingleOrDefault(m => m.Name == "KRV9");
            Check(o.Status == TaskStatus.Done && mdt != null && mdt.LastActiveText == "2m ago" && mdt.LastSeenUtc == e.Clock.Now.AddMinutes(-2), "KRV9 '2m ago' is stored as seen two minutes before the scan (" + o.Summary + ")");
            ClAssertOnlySafe("Clan scan, second capture", e);
        }

        // ---- the page opens on the Missions tab
        {
            BattSim sim = ClBattSim(ClMissions);
            BattEnv e = env(sim);
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Done && e.Names.SequenceEqual(new[] { "Nav.Clan", "ClanOtherTab.MembersTab", "ClanMembers.Close" }) && sim.Current == "02-home.png", "The page opens on Missions: Members tab, read, X [" + e.Taken + "] (" + o.Summary + ")");
            ClAssertOnlySafe("Clan other tab", e);
        }

        // ---- not in a clan
        {
            BattSim sim = ClBattSim("60-clan-entry.png");
            BattEnv e = env(sim);
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - e.Clock.Now).TotalHours - 12) < 0.1, "Not in a clan: NothingToDo, recheck in 12 hours (" + o.Summary + ")");
            Check(e.Names.SequenceEqual(new[] { "Nav.Clan", "ClanJoin.Close" }) && sim.Current == "02-home.png" && e.Ctx.Knowledge.Clan.Note == "Not in a clan" && e.History.Files.Count == 0, "The window is opened and closed with its own X; nothing is stored [" + e.Taken + "]");
            ClAssertOnlySafe("Clan not in a clan", e);
        }

        // ---- an unreadable page: the frame is kept, nothing on the page is tapped, the page is closed
        foreach (var bad in new[] { ("no rows", ClList()), ("unreadable names", ClList(-1, -1)) })
        {
            BattSim sim = ClBattSim(ClMembers).Register("clan-unreadable", bad.Item2).Link("02-home.png", "Nav.Clan", "clan-unreadable").Link("clan-unreadable", "ClanMembers.Close", "02-home.png");
            BattEnv e = env(sim);
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Attention && o.Attention.Contains("could not be read") && o.DiagnosticFile != null && File.Exists(o.DiagnosticFile), bad.Item1 + ": Attention 'could not be read' with the frame saved (" + o.Summary + ")");
            Check(e.Names.SequenceEqual(new[] { "Nav.Clan", "ClanMembers.Close" }) && sim.Current == "02-home.png", bad.Item1 + ": the page was still closed with its X, nothing else tapped [" + e.Taken + "]");
            Check(o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - e.Clock.Now).TotalHours - 6) < 0.1 && e.History.Files.Count == 0, bad.Item1 + ": tried again in 6 hours, nothing written to the history");
            ClAssertOnlySafe("Clan unreadable (" + bad.Item1 + ")", e);
        }
        {
            // an unreadable page does not wipe what is known
            BattSim sim = ClBattSim(ClMembers);
            BattEnv e = env(sim);
            new ClanTask().Run(e.Ctx);
            int before = e.Ctx.Knowledge.Clan.Members.Count;
            sim.Register("clan-unreadable", ClList()).Link("02-home.png", "Nav.Clan", "clan-unreadable").Link("clan-unreadable", "ClanMembers.Close", "02-home.png");
            e.Clock.Now = e.Clock.Now.AddHours(13);
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Attention && e.Ctx.Knowledge.Clan.Members.Count == before && e.Ctx.Knowledge.Clan.Note != ClanTask.NeedsCaptureNote, "An unreadable page keeps the members already known");
        }

        // ---- dry run: the tap is recorded, nothing is sent, the screen never changes
        {
            BattSim sim = ClBattSim(ClMembers);
            BattEnv e = env(sim);
            e.Input.DryRun = true;
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && o.Summary.StartsWith("Dry run", StringComparison.Ordinal) && sim.Device.Inputs.Count == 0, "Dry run: recorded, nothing sent (" + o.Summary + ", " + sim.Device.Inputs.Count + " inputs)");
            Check(e.Names.All(n => n == "Nav.Clan"), "Dry run: only the clan icon was even considered [" + e.Taken + "]");
        }

        // ---- the X does nothing: the scan is kept, the owner is told the page is still open
        {
            BattSim sim = new BattSim("02-home.png").Link("02-home.png", "Nav.Clan", ClMembers);
            BattEnv e = env(sim);
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Attention && o.Summary.Contains("Scanned 2 clan member(s)") && o.Summary.Contains("could not be closed") && e.Ctx.Knowledge.Clan.Members.Count == 2, "A page that will not close: the scan is kept and Attention says so (" + o.Summary + ")");
            Check(e.Names.Count(n => n == "ClanMembers.Close") == 3 && e.Names.All(n => n == "Nav.Clan" || n == "ClanMembers.Close"), "Only the X was retried (3 taps) [" + e.Taken + "]");
            ClAssertOnlySafe("Clan page that will not close", e);
        }

        // ---- an unrecognised screen after the clan icon: nothing is tapped, nothing is read
        {
            BattSim sim = ClBattSim(BUnknown);
            BattEnv e = env(sim);
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            Check(!o.Ok && e.Names.SequenceEqual(new[] { "Nav.Clan" }), "An unknown screen after the clan icon: nothing more is tapped (" + o.Status + ", " + o.Summary + ") [" + e.Taken + "]");
        }

        // ---- a plugged-in reader (the test seam): history, inactivity and the first-page note, on the real navigation
        {
            BattSim sim = ClBattSim(ClMembers);
            BattEnv e = env(sim);
            ClanMembersInfo page = new ClanMembersInfo { ClanName = "Anvil", Confidence = 1, ReachedEnd = true };
            Action<string, string, double, string, bool> row = (n, r, p, t, self) => page.Rows.Add(new ClanMemberRow { Name = n, Role = r, Power = p, LastActiveText = t, IsSelf = self });
            row("Alice", "Leader", 50e6, "Online", false); row("Bob", "R3", 20e6, "4d ago", false); row("Cara", "R1", 10e6, "15m ago", false); row("Me", "Commander", 5e6, null, true);
            var task = new ClanTask { MembersReader = (f, o) => page };
            TaskOutcome o1 = task.Run(e.Ctx);
            Check(o1.Status == TaskStatus.Done && o1.Summary.Contains("Scanned 4") && o1.Summary.Contains("1 inactive") && o1.Summary.Contains("Bob") && !o1.Summary.Contains("first page"), "First scan: 4 members, Bob inactive, the own row is not (" + o1.Summary + ")");
            Check(e.Ctx.Knowledge.Clan.Members.Single(m => m.Name == "Me").LastActiveText == "self" && e.Names.SequenceEqual(new[] { "Nav.Clan", "ClanMembers.Close" }), "The own row is stored as 'self' and the page was closed");
            e.Clock.Now = e.Clock.Now.AddDays(3);
            page.Rows.Clear(); row("Alice", "Leader", 52e6, "3d ago", false); row("Bob", "R3", 20e6, "7d ago", false); row("Cara", "R1", 11e6, "Online", false); row("Me", "Commander", 5e6, null, true);
            TaskOutcome o2 = task.Run(e.Ctx);
            Check(o2.Summary.Contains("2 inactive") && o2.Summary.IndexOf("Bob", StringComparison.Ordinal) < o2.Summary.IndexOf("Alice", StringComparison.Ordinal) && !o2.Summary.Contains("Me"), "Three days later Bob and Alice are inactive, longest first, never the own row (" + o2.Summary + ")");

            // fewer rows than the header's member count: a first page only, nobody disappears
            e.Clock.Now = e.Clock.Now.AddHours(13);
            page.Rows.Clear(); page.ReachedEnd = true; page.MemberCount = 9; row("Alice", "Leader", 52e6, "Online", false);
            TaskOutcome o3 = task.Run(e.Ctx);
            Check(o3.Summary.Contains("first page only") && e.Ctx.Knowledge.Clan.Members.Count == 4 && e.Ctx.Knowledge.Clan.Note == ClanHistory.PartialNote, "1 row read of 9 members: reported as a first page, nobody disappears (" + o3.Summary + ")");
            e.Clock.Now = e.Clock.Now.AddHours(13);
            page.MemberCount = null; page.ReachedEnd = false;
            Check(task.Run(e.Ctx).Summary.Contains("first page only"), "A reader that says the list does not end reports a first page");
            ClAssertOnlySafe("Clan plugged reader", e);
        }
    }

    // ================================================================================================ history texts

    [TestGroup("ClanHistoryTexts")]
    static void ClanHistoryTextsTests()
    {
        DateTime t = new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc);
        Check(ClanHistory.LastSeenFromText(t, "Online") == t, "Online is now");
        Check(ClanHistory.LastSeenFromText(t, "self") == t && ClanHistory.LastSeenFromText(t, "Self") == t, "The own row ('self') is now");
        Check(ClanHistory.LastSeenFromText(t, "15m ago") == t.AddMinutes(-15) && ClanHistory.LastSeenFromText(t, "3h ago") == t.AddHours(-3) && ClanHistory.LastSeenFromText(t, "2d ago") == t.AddDays(-2), "15m / 3h / 2d ago are scan time minus the age");
        Check(ClanHistory.LastSeenFromText(t, "Offline") == null && ClanHistory.LastSeenFromText(t, "Last seen 2d ago") == t.AddDays(-2), "A bare 'Offline' has no time (nobody is called inactive on it); 'Last seen 2d ago' does");
        Check(ClanHistory.LastSeenFromText(t, "Just now") == t && ClanHistory.LastSeenFromText(t, "1w ago") == t.AddDays(-7) && ClanHistory.LastSeenFromText(t, "") == null && ClanHistory.LastSeenFromText(t, null) == null, "Just now, 1w ago, nothing");
        var h = new ClanHistory();
        var snap = new ClanSnapshot { ScannedUtc = t, ClanName = "EmberHold [HOLD]" };
        snap.Members.Add(new ClanMember { Name = "Owner", Role = "Commander", Power = 355e6, LastActiveText = ClanHistory.SelfText, LastSeenUtc = t });
        snap.Members.Add(new ClanMember { Name = "Off", Role = "Member", Power = 1e6, LastActiveText = "Offline", LastSeenUtc = null });
        h.Add(snap);
        Check(h.Inactive(t.AddDays(10), 3).All(m => m.Name != "Owner" || m.InactiveFor(t.AddDays(10)) >= TimeSpan.FromDays(9)), "The own row ages like anyone after the scan (10 days later it is the scan that is old, not 'self')");
        Check(h.Inactive(t, 3).Count == 0 && h.Unknown().Any(m => m.Name == "Off") && h.Unknown().All(m => m.Name != "Owner"), "Right after the scan nobody is inactive; an 'Offline' member without an age is unknown, the own row is not");
    }
}
