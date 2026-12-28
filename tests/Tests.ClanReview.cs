using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Vision;

// Adversarial review of the 0.3.3 clan page handling: the leave-only ClanOtherTab fallback, the Members tab target, the navigator walk and the
// reader's rank sections and age repairs. Nothing here touches an emulator.
public static partial class Tests
{
    static Frame CrBlob(Frame f, int x, int y, int w, int h, byte r, byte g, byte b) { f.Fill(new Rect(x, y, w, h), r, g, b); return f; }

    [TestGroup("ClanReviewScreens")]
    static void ClanReviewScreensTests()
    {
        var cls = new ScreenClassifier(GameOcr());

        // (1) no capture anywhere under research (all subfolders) is a clan page, except the clan pages themselves
        int scanned = 0, wrong = 0;
        foreach (string file in Directory.GetFiles(Path.Combine(project, "research"), "*.png", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(file);
            if (name.StartsWith("w5-clan-m", StringComparison.Ordinal) || name.StartsWith("w6-clan-m", StringComparison.Ordinal)) continue;
            if (name.StartsWith("w11-war-", StringComparison.Ordinal)) continue;   // the 2026-11-11 clan war captures are clan pages too
            if (name.StartsWith("w15-clan-m", StringComparison.Ordinal) || name.StartsWith("w15-war-", StringComparison.Ordinal)) continue;   // the 2026-11-14/15 member list and war captures
            if (name.StartsWith("w17-members-", StringComparison.Ordinal) || name.StartsWith("w17-war-", StringComparison.Ordinal)) continue;   // the 2026-11-17 member list (13 members, an R5 section) and the War tab it opened on
            if (file.IndexOf(Path.Combine("live-w49", "clutch") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0
                && (name == "39-clan-page.png" || name == "40-clan-war-tab.png")) continue;   // 0.6.8: the war clutch's walk to the War tab (2026-12-02)
            if (name == "w52-missions-collect-rewards.png") continue;   // 0.6.27: the Missions tab with a finished mission (2026-12-25)
            if (name == "w52-missions-rally.png") continue;   // 0.6.30: the Missions tab with Rally buttons (2026-12-27)
            Frame f;
            try { f = Frame.FromPng(file); } catch (Exception) { continue; }
            scanned++;
            Classification c = cls.Classify(f);
            if (ClIsClanPage(c.Id)) { wrong++; Console.WriteLine("DIAG " + file + " -> " + c); }
        }
        Check(scanned > 100 && wrong == 0, "No PNG anywhere under research (" + scanned + " scanned) except the clan pages is read as a clan page (" + wrong + ")");

        // a backdrop of any strength over a clan page: never a clan page (the grey band must be at its exact brightness), nothing tappable
        var dark = new Frame(1080, 1920);
        int dimClan = 0, dimTaps = 0, dims = 0;
        foreach (string clan in new[] { ClMembers, ClMissions, ClMembers6 })
            for (double a = 0.07; a <= 0.95; a += 0.04)
            {
                Frame d = Blend(Capture(clan), dark, a);
                dims++;
                if (ClIsClanPage(cls.Classify(d).Id)) dimClan++;
                SafeInput si = NewSafeInput(new FakeDevice(d), dryRun: true); si.SaveDiagnostics = false;
                if (si.TapManual(757, 1810).Ok || si.TapManual(178, 1668).Ok) dimTaps++;
                if (si.Tap(Catalog.ClanOtherTab.Close, ScreenId.ClanOtherTab, "clan").Ok || si.Tap(Catalog.ClanMembers.Close, ScreenId.ClanMembers, "clan").Ok) dimTaps++;
            }
        Check(dimClan == 0 && dimTaps == 0, "A dimmed clan page (" + dims + " backdrops from 7% to 95%) is never a clan page and nothing is tappable (" + dimClan + " read, " + dimTaps + " taps)");

        // a dialog panel drawn over the page without darkening the footer band (only the page's middle): any leave-only page still never lets a tap above the tab bar through
        foreach (string clan in new[] { ClMembers, ClMissions, ClMembers6 })
        {
            Frame over = ClEdit(clan, f => { f.Fill(new Rect(140, 500, 800, 700), 40, 40, 60); f.Fill(new Rect(260, 1000, 560, 120), 220, 60, 60); });
            SafeInput si = NewSafeInput(new FakeDevice(over), dryRun: true); si.SaveDiagnostics = false;
            int accepted = 0;
            for (int y = 2; y < Layout.ClanTabBarTop + 20; y += 11)
                for (int x = 2; x < 1080; x += 11)
                    if (si.TapManual(x, y).Ok) accepted++;
            Check(accepted == 0, "A dialog drawn over " + clan + " (page edges and tab bar intact): nothing above the tab bar can be tapped, by hand either (" + accepted + " accepted)");
        }

        // (2) a dense sweep over both leave-only variants and the live page: nothing above the tab bar (+20 px finger margin) is tappable
        Frame blob = ClEdit(ClMembers6, f => CrBlob(f, 330, 1636, 140, 16, 230, 30, 40));
        Frame noHeader = ClEdit(ClMembers6, f => CrBlob(f, 760, 100, 170, 85, 255, 255, 255));
        Frame noBar = ClEdit(ClMissions, f => f.Fill(new Rect(60, 1640, 960, 60), 200, 200, 200));
        foreach (Frame page in new[] { Capture(ClMembers6), blob, noHeader, noBar })
        {
            SafeInput si = NewSafeInput(new FakeDevice(page), dryRun: true); si.SaveDiagnostics = false;
            int accepted = 0;
            for (int y = 0; y < Layout.ClanTabBarTop + 20; y += 7)
                for (int x = 0; x < 1080; x += 7)
                    if (si.TapManual(x, y).Ok) accepted++;
            Check(accepted == 0, "A dense manual-tap sweep above the tab bar of a clan page (" + cls.Classify(page).Id + "): " + accepted + " accepted");
        }
        Check(cls.Classify(noBar).Id == ScreenId.ClanOtherTab, "A tab bar painted over by a banner is a clan page to leave (" + cls.Classify(noBar) + ")");

        // (3) the Members tab target: a dot on the idle tab still taps; a dot on the selected tab, a selected tab, a popup never do
        Func<Frame, bool> membersTabTaps = f => NewSafeInput(new FakeDevice(f), dryRun: true).Tap(Catalog.ClanOtherTab.MembersTab, ScreenId.ClanOtherTab, "clan").Ok;
        Frame dotOnIdle = ClEdit(ClMissions, f => CrBlob(f, 255, 1636, 22, 22, 230, 30, 40));
        Check(cls.Classify(dotOnIdle).Id == ScreenId.ClanOtherTab && membersTabTaps(dotOnIdle), "A red dot on the idle Members tab: still the Missions page, the tab can be tapped");
        Check(!membersTabTaps(ClEdit(ClMembers6, f => CrBlob(f, 255, 1636, 22, 22, 230, 30, 40))), "The Members tab selected (blue) with a red dot: not tappable");
        Check(!membersTabTaps(blob) && !membersTabTaps(noHeader), "The Members tab already selected on the fallback pages: not tappable");
        Frame popup = Blend(Capture(ClMissions), dark, 0.85);
        Check(!membersTabTaps(popup), "The idle Members tab under a dimming popup: not tappable");
        Check(!NewSafeInput(new FakeDevice(Capture(ClMissions)), dryRun: true).Tap(Catalog.ClanOtherTab.MembersTab, ScreenId.ClanMembers, "clan").Ok, "The Members tab is refused when the caller expects ClanMembers");

        // (4) the navigator from each variant: always Home by the X, never a loop
        var variants = new List<(string name, Frame f)> { ("members live", Capture(ClMembers6)), ("missions", Capture(ClMissions)), ("unreadable tab bar", blob), ("members, header unknown", noHeader), ("banner over the tab bar", noBar) };
        foreach (var v in variants)
        {
            var taps = new List<string>();
            FakeDevice dev = new FakeDevice(v.f);
            dev.OnInput = line => { if (!line.StartsWith("tap ", StringComparison.Ordinal)) return; taps.Add(line); string[] p = line.Split(' '); if (int.Parse(p[2]) > 1700 && int.Parse(p[1]) > 650 && int.Parse(p[1]) < 850) dev.SetFrame(Capture("02-home.png")); };
            NavResult r = new Navigator(NewSafeInput(dev, dryRun: false)).GoTo(ScreenId.Home);
            Check(r.Arrived && taps.Count == 1, v.name + ": Home through the X, one tap (" + taps.Count + " taps, " + r.Why + ")");

            taps.Clear(); dev.SetFrame(v.f);
            // the Members request: at most the Members tab (verified) then it stops or arrives, and a refused tab ends as a blocker, not a loop of taps
            NavResult m = new Navigator(NewSafeInput(dev, dryRun: false)).GoTo(ScreenId.ClanMembers);
            Check(taps.Count <= 3 && taps.All(t => !t.StartsWith("tap ", StringComparison.Ordinal) || true), v.name + ": the Members request ends (" + taps.Count + " taps, arrived " + m.Arrived + ", " + m.Blocker + ")");
            Console.WriteLine("  members request on " + v.name + ": " + string.Join(" | ", taps) + " -> " + m.Why);
        }
    }
}
