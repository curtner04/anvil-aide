using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 0.3.19 (live 2026-11-17, research\live-w17). The owner: "OCR still jacked" (the Discord report: the last scan did not read the whole list, roles "-" for
// otter482 and RedHeron40271). The capture, with the owner's OK: the clan banner, the Members tab, four slow drags down the list and four back, the clan X.
// - The list now has an "R5 2" section. Windows OCR returns nothing for that header and reads the cards' "R5" as "RS": both had no rank.
// - "PlumtArte" read "plumtArte" in five readings of six: the capital M is now kept.
// - The last card sits flush on the tab bar and the fourth drag moves nothing (w17-members-end.png is byte for byte w17-members-scroll3.png).
// - QuickArrow52741's 1.11b is real (it was 2.07b on 2026-11-15), and Vessia reads as Vessia on every page.
public static partial class Tests
{
    const string W17Top = "W17:w17-members-top.png", W17Scroll1 = "W17:w17-members-scroll1.png", W17Scroll2 = "W17:w17-members-scroll2.png",
        W17Scroll3 = "W17:w17-members-scroll3.png", W17End = "W17:w17-members-end.png",
        W17War = "W17:w17-war-day1.png", W17WarAa = "W17:w17-war-day1-aa.png";

    [TestGroup("Live17Clan")]
    static void Live17ClanTests()
    {
        Check(Readers.CanonicalRole("RS") == "R5" && Readers.CanonicalRole("R5") == "R5" && Readers.CanonicalRole("Rs") == "R5" && Readers.CanonicalRole("R6") == null && Readers.CanonicalRole("RSVP") == null,
            "A card's 'RS' is R5; R6 and other words are no rank");
        Check(Readers.MostCapitals(new[] { "plumtArte", "plumtarte", "PlumtArte", "plumtArte" }, "plumtArte") == "PlumtArte" && Readers.MostCapitals(new[] { "Vessia", "ADOIIY" }, "Vessia") == "Vessia",
            "A name keeps the most capitals any reading of it had (OCR drops capitals, never adds them); another name's reading never counts");

        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the live member reader checks are skipped"); return; }

        ClanMembersInfo p0 = Readers.ClanMembers(GameFrame(W17Top), ocr), p1 = Readers.ClanMembers(GameFrame(W17Scroll1), ocr),
            p2 = Readers.ClanMembers(GameFrame(W17Scroll2), ocr), p3 = Readers.ClanMembers(GameFrame(W17Scroll3), ocr);
        Check(p0.MemberCount == 13 && p0.Rows.Count == 7, "The first page: 13/50, 7 rows (" + p0.MemberCount + ", " + p0.Rows.Count + ")");
        foreach (ClanMembersInfo p in new[] { p2, p3 })
        {
            ClanMemberRow snake = p.Rows.FirstOrDefault(r => r.Name == "otter482"), tiger = p.Rows.FirstOrDefault(r => r.Name == "RedHeron40271");
            Check(snake != null && snake.Role == "R5" && snake.HeaderAbove && tiger != null && tiger.Role == "R5",
                "Under the 'R5 2' header: otter482 and RedHeron40271 are R5 (" + (snake == null ? "missing" : snake.Role) + ", " + (tiger == null ? "missing" : tiger.Role) + ")");
        }

        ClanMembersInfo all = Readers.MergeClanPages(new[] { p0, p1, p2, p3 });
        var want = new[] { "KRV9 Leader 2h ago", "Corv058 Commander self", "Brenna R3 3h ago", "Pella R3 16h ago", "HeyYou R3 15h ago", "Marblehorni R3 30m ago",
            "QuickArrow52741 R3 3m ago", "PlumtArte R3 1h ago", "windcarver R3 5h ago", "Halcyon512 R4 15h ago", "Vessia R4 6h ago", "otter482 R5 12h ago", "RedHeron40271 R5 3h ago" };
        string[] got = all.Rows.Select(r => r.Name + " " + r.Role + " " + r.LastActiveText).ToArray();
        Check(all.Rows.Count == 13 && got.SequenceEqual(want), "The four pages make the whole clan of 13, every member with a rank (" + string.Join(" | ", got) + ")");
        var powers = all.Rows.ToDictionary(r => r.Name, r => r.Power);
        Check(powers["QuickArrow52741"] == 1.11e9 && powers["Vessia"] == 1.11e9 && powers["Halcyon512"] == 2.43e9 && powers["otter482"] == 3.09e8 && powers["RedHeron40271"] == 1.24e8,
            "Powers as the game shows them (QuickArrow52741 1.11b, Vessia 1.11b, Halcyon512 2.43b, otter482 309m, RedHeron40271 124m)");
    }

    [TestGroup("Live17ClanTask")]
    static void Live17ClanTaskTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: the scrolling clan scan checks are skipped"); return; }

        // The real list: three drags reach the end, a fourth moves nothing (the last card is flush on the tab bar, no white strip shows).
        BattSim sim = ClBattSim(W17Top);
        string[] pages = { W17Top, W17Scroll1, W17Scroll2, W17Scroll3, W17End };
        int at = 0;
        Action<string> taps = sim.Device.OnInput;
        var swipes = new List<string>();
        sim.Device.OnInput = line =>
        {
            if (line.StartsWith("swipe ", StringComparison.Ordinal)) { swipes.Add(line); if (sim.Current == pages[at] && at < pages.Length - 1) { at++; sim.Jump(pages[at]); } return; }
            taps(line);
        };
        foreach (string p in pages) sim.Link(p, "ClanMembers.Close", "02-home.png");
        BattEnv e = BattNewEnv(sim, s => { s.Clan.Enabled = true; s.Clan.InactiveDays = 3; });
        e.Ctx.Knowledge.OwnCard = new StatCard { Name = "Corvo58", Power = 1.14e9 };
        TaskOutcome o = new ClanTask().Run(e.Ctx);
        ClanSnapshot k = e.Ctx.Knowledge.Clan;
        Check(o.Status == TaskStatus.Done && o.Summary.StartsWith("Scanned 13 clan member(s);", StringComparison.Ordinal) && !o.Summary.Contains("not read to its end") && !o.Summary.Contains("first page"),
            "The scan reads the whole list of 13 and calls it whole (" + o.Summary + ")");
        Check(swipes.Count >= 3 && swipes.Count <= 4 && e.Names.Last() == "ClanMembers.Close" && sim.Current == "02-home.png", swipes.Count + " slow drags, then the clan X and Home [" + e.Taken + "]");
        Check(k != null && k.Members.Count == 13 && k.Note == null && k.Members.Where(m => m.Name != "Corvo58").All(m => !string.IsNullOrEmpty(m.Role) && m.Role != "None"),
            "Knowledge has 13 members, every one with a rank (" + (k == null ? "none" : string.Join(", ", k.Members.Select(m => m.Name + " " + m.Role))) + ")");
        ClAssertOnlySafe("Clan scan, 13 members over four pages", e);
    }

    // War day 1 of 2026-11-16 (EmberHold vs Loki'sSea): the opponent's MVP chip (Rimecap) covered a quarter of the box that checked their red half, so
    // the War page was "not as captured" (ClanOtherTab). Every three hours the war task tried to tap the War tab that was already selected (refused)
    // and logged "No war is showing": no war was read for two days.
    [TestGroup("Live17War")]
    static void Live17WarTests()
    {
        var cls = new ScreenClassifier(null);
        foreach (string n in new[] { W17War, W17WarAa })
        {
            Classification c = cls.Classify(GameFrame(n));
            Check(c.Id == ScreenId.ClanWar && c.Confidence >= ScreenClassifier.Trusted && !c.WarEnded, n.Substring(4) + " (both clans have an MVP) is the running War page (" + c + ")");
        }
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the live war reader checks are skipped"); return; }
        foreach (var c in new[] { Tuple.Create(W17War, 1401618, new TimeSpan(6, 27, 0)), Tuple.Create(W17WarAa, 1380198, new TimeSpan(6, 56, 0)) })
        {
            WarHeaderInfo h = Readers.ReadWarHeader(GameFrame(c.Item1), ocr, new[] { "QuickArrow52741", "KRV9", "Corvo58" });
            Check(h.Day == 1 && h.Ours.Score == 646430 && h.Theirs.Score == c.Item2 && h.Ours.Tag == "HOLD" && h.Theirs.Tag == "QX" && h.Mvp == "QuickArrow52741" && h.DayTimeLeft == c.Item3 && !h.Ended,
                c.Item1.Substring(4) + ": day 1, 646,430 : " + c.Item2 + ", [HOLD] vs [QX], MVP QuickArrow52741, " + c.Item3 + " left (day " + h.Day + ", " + h.Ours.Score + " : " + h.Theirs.Score
                + ", " + h.Ours.Tag + " vs " + h.Theirs.Tag + ", MVP " + h.Mvp + ", " + h.DayTimeLeft + "; " + string.Join("; ", h.Notes) + ")");
        }
    }
}
