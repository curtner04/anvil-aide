using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// Review of the 0.3.3 reader changes: rank sections, the ink box, age slips. Rows come from the live 2026-11-06 capture (w6-clan-members-5-dot.png).
public static partial class Tests
{
    /// <summary>Source card tops in the live 5-member capture: 0 KRV9 (Leader), 1 Corvo58 (own, Commander), 2 QuickArrow52741 (R3), 3 Pella (R3), 4 Marblehorni (R3).</summary>
    static readonly int[] CrCardTops = { 490, 632, 833, 975, 1117 };

    /// <summary>
    /// A made-up list from the live page. Items: "C0".."C4" a card (suffix "x" = its rank label painted out), "H:text" a section header drawn in a
    /// 76 px gap like the game's (text with the black rule under it), "B" a header-like blob that no OCR can read.
    /// </summary>
    static Frame CrList(params string[] items)
    {
        Frame src = Capture(ClMembers6);
        Frame f = ClCopy(src);
        f.Fill(new Rect(0, Layout.ClanListTop, 1080, Layout.ClanListBottom - Layout.ClanListTop), 255, 255, 255);
        ClPaste(src, new Rect(25, 1490, 90, 70), f, 25, 1490);
        int y = 490;
        foreach (string item in items)
        {
            if (item[0] == 'C')
            {
                int i = item[1] - '0';
                ClPaste(src, new Rect(33, CrCardTops[i], 1014, 125), f, 33, y, Layout.ClanListBottom);
                if (item.EndsWith("x", StringComparison.Ordinal)) { if (i == 1) f.Fill(new Rect(700, y + 40, 340, 50), 0, 93, 255); else f.Fill(new Rect(700, y + 40, 340, 50), 206, 206, 206); }
                y += 142;
            }
            else
            {
                f.Fill(new Rect(33, y + 55, 1014, 4), 0, 0, 0);
                if (item == "B") f.Fill(new Rect(34, y + 12, 70, 28), 0, 0, 0);
                else
                    using (Bitmap bmp = f.ToBitmap())
                    using (Graphics gfx = Graphics.FromImage(bmp))
                    using (var font = new Font("Arial", 22f, FontStyle.Bold, GraphicsUnit.Pixel))
                    {
                        gfx.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                        gfx.DrawString(item.Substring(2), font, Brushes.Black, 34f, y + 12f);
                        Array.Copy(Frame.FromBitmap(bmp).Bgra, f.Bgra, f.Bgra.Length);
                    }
                y += 76;
            }
        }
        return f;
    }

    [TestGroup("ClanReviewReader")]
    static void ClanReviewReaderTests()
    {
        // ---- age slips never invent an age from words
        Check(Readers.RepairAge("lh ago") == "1h ago" && Readers.RepairAge("lOm ago") == "10m ago" && Readers.RepairAge("Ih ago") == "1h ago", "RepairAge: lh, lOm, Ih with 'ago'");
        Check(Readers.RepairAge("|h ago") == "1h ago", "RepairAge: a bar read for the one ('|h ago' is 1h ago) (" + Readers.RepairAge("|h ago") + ")");
        foreach (string word in new[] { "Om", "Oh", "O ago", "Om ago", "Online", "Offline", "Idle", "Ill", "Ohm", "lm", "Ih", "Id", "Il", "ll ago", "Old", "Iw" })
            Check(Readers.LastActiveFrom(word) == null || Readers.LastActiveFrom(word) == "Online" || Readers.LastActiveFrom(word) == "Offline",
                "'" + word + "' is not an age (" + (Readers.LastActiveFrom(word) ?? "null") + ")");
        Check(Readers.LastActiveFrom("lh ago") == "1h ago" && Readers.LastActiveFrom("7h ago") == "7h ago" && Readers.LastActiveFrom("lOm ago") == "10m ago" && Readers.LastActiveFrom("34m ago") == "34m ago", "Real ages and the live slips still read");
        Check(Readers.LastActiveFrom("Online") == "Online" && Readers.LastActiveFrom("Offline") == "Offline", "Online and Offline still read");

        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the section checks are skipped"); return; }
        Func<Frame, ClanMembersInfo> read = f => Readers.ClanMembers(f, ocr);

        // a clan page that is only leave-only (tab bar unreadable, header unknown) is never read as the list
        Frame blobBar = ClEdit(ClMembers6, f => f.Fill(new Rect(330, 1636, 140, 16), 230, 30, 40));
        Frame noHeader = ClEdit(ClMembers6, f => f.Fill(new Rect(760, 100, 170, 85), 255, 255, 255));
        foreach (Frame page in new[] { blobBar, noHeader })
        {
            ClanMembersInfo r = read(page);
            Check(r.Confidence == 0 && r.Rows.Count == 0, "A leave-only clan page is not read as the member list (" + r.Rows.Count + " rows, confidence " + r.Confidence + ")");
        }

        // the clan task on such a page: nothing on the page is tapped, the page is left through the X, the round ends (no loop, no stall)
        foreach (var variant in new[] { ("unreadable tab bar", blobBar), ("Members tab, header unknown", noHeader) })
        {
            BattSim sim = new BattSim("02-home.png").Register("clan-leave-only", variant.Item2).Link("02-home.png", "Nav.Clan", "clan-leave-only").Link("clan-leave-only", "ClanOtherTab.Close", "02-home.png")
                .Link("clan-leave-only", "ClanOtherTab.MembersTab", "clan-leave-only");
            BattEnv e = BattNewEnv(sim, s => { s.Clan.Enabled = true; s.Clan.InactiveDays = 3; });
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            Check(o.Status != TaskStatus.Done && sim.Current == "02-home.png" && e.Names.SequenceEqual(new[] { "Nav.Clan", "ClanOtherTab.Close" }),
                variant.Item1 + ": no scan, the page is left by its X, Home again [" + e.Taken + "] (" + o.Status + ")");
            ClAssertOnlySafe("Clan leave-only page: " + variant.Item1, e);
        }
        Func<ClanMembersInfo, string, ClanMemberRow> row = (i, n) => i.Rows.FirstOrDefault(r => r.Name == n);

        // the rebuilt live list reads like the live page
        ClanMembersInfo live = read(CrList("C0", "C1", "H:R3 3/7", "C2", "C3", "C4"));
        Check(live.Rows.Count == 5 && row(live, "Pella") != null && row(live, "Pella").Role == "R3", "The rebuilt live list reads like the capture (" + live.Rows.Count + " rows)");

        // a header gives its rank to rows that read none
        ClanMembersInfo sec = read(CrList("C0", "C1", "H:R3 3/7", "C2x", "C3x", "C4x"));
        Check(sec.Rows.Count == 5 && row(sec, "Pella") != null && row(sec, "Pella").Role == "R3" && row(sec, "Marblehorni") != null && row(sec, "Marblehorni").Role == "R3",
            "Rows without a readable rank take the section's R3 (" + string.Join(", ", sec.Rows.Select(r => r.Name + "=" + r.Role)) + ")");
        Check(row(sec, "KRV9").Role == "Leader" && row(sec, "Corvo58") != null || sec.Rows.First(r => r.IsSelf).Role == "Commander", "...the rows above the header keep Leader / Commander");

        // a row's own rank wins over the header, and the own row is never given one
        ClanMembersInfo own = read(CrList("C2", "H:R3 3/7", "C0", "C1", "C2x"));
        Check(own.Rows.Count == 4 && own.Rows[1].Name == "KRV9" && own.Rows[1].Role == "Leader" && own.Rows[2].IsSelf && own.Rows[2].Role == "Commander" && own.Rows[3].Role == "R3",
            "Under an R3 header: the Leader keeps Leader, the own row Commander, an erased rank takes R3 (" + string.Join(", ", own.Rows.Select(r => r.Name + "=" + r.Role)) + ")");
        ClanMembersInfo ownErased = read(CrList("C2", "H:R3 3/7", "C1x"));
        Check(ownErased.Rows.Count == 2 && ownErased.Rows[1].IsSelf && ownErased.Rows[1].Role == null, "The own row without a readable rank stays without one under a header (" + (ownErased.Rows.Count > 1 ? ownErased.Rows[1].Role ?? "null" : "no row") + ")");

        // a header that is not a rank is ignored
        foreach (string text in new[] { "H:Elders 3/7", "H:Members 3/7", "H:R6 3/7", "H:R0 3/7", "H:Rank 3 3/7", "H:Recruits 3/7" })
        {
            ClanMembersInfo other = read(CrList("C0", "C1", text, "C3x"));
            ClanMemberRow s = row(other, "Pella");
            Check(s != null && s.Role == null, "'" + text.Substring(2) + "' is not a rank: the row stays without one (" + (s == null ? "no row" : s.Role ?? "null") + ")");
        }
        // a second, different section: the new header's rank, and an unreadable header gives no rank (never the section above)
        ClanMembersInfo two = read(CrList("C0", "H:R3 3/7", "C2x", "H:R2 1/7", "C3x"));
        Check(row(two, "QuickArrow52741") != null && row(two, "QuickArrow52741").Role == "R3" && row(two, "Pella") != null && row(two, "Pella").Role == "R2",
            "Two sections: R3 then R2 (" + string.Join(", ", two.Rows.Select(r => r.Name + "=" + r.Role)) + ")");
        // "R1 2/7" reads as "RI 217" with Windows OCR: R1, never the R3 above
        ClanMembersInfo rone = read(CrList("C0", "H:R3 3/7", "C2x", "H:R1 2/7", "C3x"));
        Check(row(rone, "Pella") != null && (row(rone, "Pella").Role == "R1" || row(rone, "Pella").Role == null), "An 'R1 2/7' header (OCR: 'RI 217', '217', ...) gives R1 or nothing, never the R3 above (" + string.Join(", ", rone.Rows.Select(r => r.Name + "=" + r.Role)) + ")");
        Check(Readers.ReadSectionRank(CrList("C0", "H:R1 2/7", "C3x"), ocr, Rect.FromEdges(20, 619, 400, 704)) != "R3", "...and the section is never read as R3");
        ClanMembersInfo stale = read(CrList("C0", "H:R3 3/7", "C2x", "B", "C3x"));
        Check(row(stale, "QuickArrow52741") != null && row(stale, "QuickArrow52741").Role == "R3" && row(stale, "Pella") != null && row(stale, "Pella").Role == null,
            "A header the reader cannot read never lends the section above's rank (" + string.Join(", ", stale.Rows.Select(r => r.Name + "=" + r.Role)) + ")");
        ClanMembersInfo staleWord = read(CrList("C0", "H:R3 3/7", "C2x", "H:Elders 1/7", "C3x"));
        Check(row(staleWord, "Pella") != null && row(staleWord, "Pella").Role == null, "A header with another word never lends the section above's rank (" + string.Join(", ", staleWord.Rows.Select(r => r.Name + "=" + r.Role)) + ")");

        // the end of the list with sections
        ClanMembersInfo end = read(CrList("C0", "C1", "H:R3 3/7", "C2", "C3", "C4"));
        Check(end.ReachedEnd && end.SkippedRows == 0, "The live list with its section ends (white below the last card)");
        ClanMembersInfo tail = read(CrList("C0", "C1", "H:R3 3/7", "C2", "C3", "C4", "H:R2 0/7"));
        Console.WriteLine("  trailing empty section: rows " + tail.Rows.Count + ", end " + tail.ReachedEnd + ", count " + tail.MemberCount);
        // a list cut by the page edge while a section is on screen (the header says 5 members, so the count test cannot call it complete by itself)
        ClanMembersInfo longList = read(CrList("C0", "C1", "H:R3 3/7", "C2", "C3", "C4", "C2", "C3", "C4", "C2"));
        Check(longList.Rows.All(r => r.Rect.Bottom <= Layout.ClanListBottom) && longList.Rows.Count(r => r.Role == "R3") == longList.Rows.Count - 2, "A longer list with a section: whole cards only, every row below the header is R3 (" + longList.Rows.Count + " rows)");
    }
}
