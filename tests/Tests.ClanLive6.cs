using System;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// Live 2026-11-06 05:09 (research\captures\w6-clan-members-5-dot.png, captured through Anvil Aide's own raw screencap): EmberHold grew to
// 5/50 with a rank section "R3 3/7", and a red notification dot sat on the Missions tab. The dot broke the idle-tab check (the strip read
// 92% black, 5% red), so the page was Unknown on some frames: the scan read 4 members, the X was refused, and every round stalled on the
// clan page for three hours. The owner: "To get out of the clan page you can just click any of the menu buttons on the bottom. The red X will
// take you back to the game's home screen."
public static partial class Tests
{
    const string ClMembers6 = "w6-clan-members-5-dot.png";

    [TestGroup("ClanLive6")]
    static void ClanLive6Tests()
    {
        var classifier = new ScreenClassifier(null);
        Frame live = Capture(ClMembers6);
        Check(classifier.Classify(live).Id == ScreenId.ClanMembers, "The live 5-member page with a red dot on the Missions tab is ClanMembers (" + classifier.Classify(live) + ")");

        // a bigger blob over the Missions strip: the tab bar cannot be read, but the page with the X in the clan slot is still a clan page
        Frame blob = ClEdit(ClMembers6, f => { for (int y = 1636; y < 1652; y++) for (int x = 330; x < 470; x++) f.SetPx(x, y, 230, 30, 40); });
        Classification cb = classifier.Classify(blob);
        Check(cb.Id == ScreenId.ClanOtherTab && cb.Confidence >= ScreenClassifier.Trusted, "A tab bar that cannot be read is still a clan page that can be left (ClanOtherTab, trusted) (" + cb + ")");
        // the Members tab selected but the page around the list is not as captured (the header painted over)
        Frame noHeader = ClEdit(ClMembers6, f => { for (int y = 100; y < 185; y++) for (int x = 760; x < 930; x++) f.SetPx(x, y, 255, 255, 255); });
        Classification ch = classifier.Classify(noHeader);
        Check(ch.Id == ScreenId.ClanOtherTab && ch.Confidence >= ScreenClassifier.Trusted, "The Members tab over an unfamiliar page is a clan page to leave, never read as the list (" + ch + ")");
        // on both, the only targets: the verified X (and the Members tab, which refuses an already blue tab)
        foreach (Frame f in new[] { blob, noHeader })
        {
            var input = new SafeInput(new AnvilAide.Device.FakeDevice(f), null) { DryRun = true };
            InputResult x = input.Tap(Catalog.ClanOtherTab.Close, ScreenId.ClanOtherTab, "clan");
            Check(x.Ok, "...the red X can be tapped there (" + x + ")");
            InputResult mt = input.Tap(Catalog.ClanOtherTab.MembersTab, ScreenId.ClanOtherTab, "clan");
            Check(!mt.Ok, "...but not the Members tab that is already selected (" + mt.Reason + ")");
            int bad = 0;
            for (int y = 40; y < Layout.ClanTabBarTop; y += 37)
                for (int xx = 20; xx < 1060; xx += 43)
                    if (input.TapManual(xx, y).Ok) bad++;
            Check(bad == 0, "...and nothing on the page above the tab bar can be tapped, even by hand (" + bad + " accepted)");
        }

        // ---- the reader: every row, ranks from the section header, the ages, the end of the list
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the live clan reader checks are skipped"); return; }
        ClanMembersInfo info = Readers.ClanMembers(live, ocr);
        Check(info.ClanName == "EmberHold [HOLD]" && info.MemberCount == 5 && info.MemberCapacity == 50, "Header: EmberHold [HOLD], 5/50 (" + info.ClanName + ", " + info.MemberCount + "/" + info.MemberCapacity + ")");
        Check(info.Rows.Count == 5 && info.ReachedEnd && info.SkippedRows == 0, "All five rows are read and the end of the list is seen (" + info.Rows.Count + " rows, end " + info.ReachedEnd + ")");
        Func<string, ClanMemberRow> row = n => info.Rows.FirstOrDefault(r => r.Name == n);
        var expect = new[] {
            Tuple.Create("KRV9", "Leader", 1.58e9, "41m ago"), Tuple.Create("QuickArrow52741", "R3", 2.03e9, "34m ago"),
            Tuple.Create("Pella", "R3", 1.81e9, "7h ago"), Tuple.Create("Marblehorni", "R3", 1.48e9, "1h ago") };
        foreach (var e in expect)
        {
            ClanMemberRow r = row(e.Item1);
            Check(r != null && r.Role == e.Item2 && r.Power.HasValue && Math.Abs(r.Power.Value - e.Item3) < 1e7 && r.LastActiveText == e.Item4,
                e.Item1 + ": " + e.Item2 + ", " + e.Item3 + ", " + e.Item4 + " (" + (r == null ? "missing" : r.Role + ", " + r.Power + ", " + r.LastActiveText) + ")");
        }
        ClanMemberRow me = info.Rows.FirstOrDefault(r => r.IsSelf);
        Check(me != null && me.Role == "Commander" && me.LastActiveText == "self", "The own row: Commander, self (the section rank never overrides a row's own)");

        // the pieces
        Check(Readers.LastActiveFrom("lh ago") == "1h ago" && Readers.LastActiveFrom("lOm ago") == "10m ago" && Readers.LastActiveFrom("Om") == null && Readers.LastActiveFrom("7h ago") == "7h ago",
            "Age slips: 'lh ago' is 1h ago, 'lOm ago' 10m ago; a bare 'Om' is not an age");
        Check(Readers.CanonicalRole("R 3") == "R3" && Readers.CanonicalRole("R3") == "R3" && Readers.CanonicalRole("Leader") == "Leader", "Ranks: 'R 3' and 'R3' are R3");
        Check(Readers.ReadSectionRank(live, ocr, Rect.FromEdges(20, 761, 400, 829)) == "R3", "The section header 'R3 3/7' gives R3");

        // ---- the task on the live page: read, then ALWAYS back to Home through the X
        {
            BattSim sim = new BattSim("02-home.png").Link("02-home.png", "Nav.Clan", ClMembers6).Link(ClMembers6, "ClanMembers.Close", "02-home.png");
            BattEnv e = BattNewEnv(sim, s => { s.Clan.Enabled = true; s.Clan.InactiveDays = 3; });
            e.Ctx.Knowledge.OwnCard = new StatCard { Name = "Corvo58", Power = 355e6 };
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Done && o.Summary.StartsWith("Scanned 5 clan member(s)", StringComparison.Ordinal) && !o.Summary.Contains("first page"), "The live page: Done, 5 members, the whole list (" + o.Summary + ")");
            Check(e.Names.SequenceEqual(new[] { "Nav.Clan", "ClanMembers.Close" }) && sim.Current == "02-home.png", "...clan icon, read, X, Home [" + e.Taken + "]");
            ClAssertOnlySafe("Clan scan, live 5 members", e);
        }
    }
}
