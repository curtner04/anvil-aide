using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 0.3.10 (live 2026-11-14/15, research\live-w15). The owner: "The days are off. Today is day 6" (the War tab still showed day 5 as today) and "we have 11
// members, not 7. QuickArrow was active 2hrs ago and status in app is unknown".
// - War day 6 starts both scores again at "0 : 0" and OCR returns nothing for a lone "0": every read of the War page failed for 11 hours, and the tab
//   kept the day 5 reading as today. Day 3's Result "[HOLD] 1,330,568 vs 0" was never read either (OCR drops that number).
// - The member list was never scrolled (no capture of a scrolled list): 7 of 11 members. The small grey last-active line read "Bh ago", "4b ago",
//   "Sh ago", or "ago" alone for "11h ago".
// The captures were taken with the owner's OK: one screenshot of the Members page, four slow drags down the list and back, and the read-only war taps.
public static partial class Tests
{
    const string W15Members = "W15:w15-clan-members-11.png", W15MembersTop = "W15:w15-clan-members-11-top.png", W15Scroll1 = "W15:w15-clan-members-11-scroll1.png",
        W15Scroll2 = "W15:w15-clan-members-11-scroll2.png", W15End = "W15:w15-clan-members-11-end.png", W15After = "W15:w15-clan-members-11-after.png",
        W15Day6Start = "W15:w15-war-day6-start.png", W15Day6Brawl = "W15:w15-war-day6-brawl.png", W15Day6Page = "W15:w15-war-day6-page.png",
        W15Results = "W15:w15-war-results-day6.png", W15Day3 = "W15:w15-war-day3-result.png", W15Day5 = "W15:w15-war-day5-result.png";

    // ================================================================================================ the war on day 6

    [TestGroup("Live15War")]
    static void Live15WarTests()
    {
        var cls = new ScreenClassifier(null);
        foreach (string n in new[] { W15Day6Start, W15Day6Brawl, W15Day6Page })
            Check(cls.Classify(GameFrame(n)).Id == ScreenId.ClanWar && cls.Classify(GameFrame(n)).Confidence >= ScreenClassifier.Trusted, n + " is the War page (" + cls.Classify(GameFrame(n)) + ")");
        Check(cls.Classify(GameFrame(W15Results)).Id == ScreenId.WarResults && cls.Classify(GameFrame(W15Day3)).Id == ScreenId.WarDay && cls.Classify(GameFrame(W15Day5)).Id == ScreenId.WarDay,
            "Day 6's War Results and the day 3 and day 5 popups are recognised");

        // Day 6's Attack button (it starts a fight) is never tappable, even by hand: the war page above the tab bar is a forbidden zone
        {
            var input = new SafeInput(new FakeDevice(GameFrame(W15Day6Page)), null) { DryRun = true };
            Check(!input.TapManual(540, 820).Ok && !input.TapManual(470, 790).Ok && !input.TapManual(610, 860).Ok, "The Attack button of war day 6 can never be tapped");
            Check(!Catalog.ClanWar.List.Rect.Intersects(new Rect(450, 775, 180, 100)), "...and the list's drag corridor stays clear of it");
        }

        // Pieces of the score reading
        Check(Readers.WarBarNumber("539,175", true) == 539175 && Readers.WarBarNumber("539, 175", true) == 539175 && Readers.WarBarNumber("1, 330, 568", true) == 1330568
            && Readers.WarBarNumber("O", false) == 0 && Readers.WarBarNumber("", true) == null && Readers.WarBarNumber("12 0", false) == 0, "A half of the score bar: grouped numbers with stray spaces, a lone O, the side's first or last number");

        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the live war reader checks are skipped"); return; }

        // ---- the header of day 6: "0 : 0" (each lone 0 read as white glyphs behind a context); day 2's header is read as before
        foreach (var c in new[] { Tuple.Create(W15Day6Start, new TimeSpan(23, 52, 0)), Tuple.Create(W15Day6Brawl, new TimeSpan(13, 42, 0)), Tuple.Create(W15Day6Page, new TimeSpan(12, 57, 0)) })
        {
            WarHeaderInfo h = Readers.ReadWarHeader(GameFrame(c.Item1), ocr);
            Check(h.Day == 6 && h.ActionsDay == 6 && h.Ours.Score == 0 && h.Theirs.Score == 0 && h.DayTimeLeft == c.Item2 && h.Ours.Tag == "HOLD" && h.Theirs.Tag == "ASHEN" && h.Confidence >= 0.6,
                c.Item1.Substring(4) + ": day 6, 0 : 0, " + c.Item2 + " left (day " + h.Day + ", " + h.Ours.Score + " : " + h.Theirs.Score + ", " + h.DayTimeLeft + ", " + string.Join("; ", h.Notes) + ")");
        }
        {
            WarHeaderInfo h = Readers.ReadWarHeader(GameFrame(WarPage), ocr);
            Check(h.Day == 2 && h.Ours.Score == 539175 && h.Theirs.Score == 0 && !h.Notes.Any(n => n.Contains("lone")), "Day 2 is still 539,175 : 0, from the bar itself (" + h.Ours.Score + " : " + h.Theirs.Score + ")");
        }
        // a side that is not read is never given the other side's number: with our "0" painted out, theirs stays theirs
        {
            Frame f = ClCopy(GameFrame(W15Day6Page));
            var blue = f.Px(300, 216);
            for (int y = 196; y < 240; y++) for (int x = 175; x < 235; x++) f.SetPx(x, y, blue.r, blue.g, blue.b);
            WarHeaderInfo h = Readers.ReadWarHeader(f, ocr);
            Check(!h.Ours.Score.HasValue && h.Theirs.Score == 0, "With our score painted out, ours is unread and theirs is still 0 (" + h.Ours.Score + " : " + h.Theirs.Score + ")");
        }

        // ---- day 6's list: two rows, the whole list on one page (no drag needed)
        foreach (string n in new[] { W15Day6Start, W15Day6Page })
        {
            WarRowsRead rows = Readers.ReadWarPageRows(GameFrame(n), ocr);
            Check(rows.Rows.Count == 2 && rows.Rows[0].Variable && rows.Rows[0].Name == "Defeat Rival Clan Members" && rows.Rows[1].Name == "Win the all-out Brawl" && rows.Rows[1].Points == 1000 && rows.ListEnds,
                n.Substring(4) + ": Defeat Rival Clan Members (varies), Win the all-out Brawl +1,000, and the list ends there (" + string.Join(" | ", rows.Rows) + ", ends " + rows.ListEnds + ")");
        }
        Check(!Readers.ReadWarPageRows(GameFrame(WarPage), ocr).ListEnds && !Readers.ReadWarPageRows(GameFrame(WarPageEnd), ocr).ListEnds, "Day 2's long list never claims to end on one page");

        // ---- War Results on day 6: days 1..5 won by [HOLD], day 6 worth 4 and still open
        {
            WarResultsInfo r = Readers.ReadWarResults(GameFrame(W15Results), ocr, "HOLD", "ASHEN");
            Check(r.Days.Count == 6 && r.Days.Take(5).All(d => d.Winner == "HOLD" && d.HasMvp) && r.Days[5].Winner == null && !r.Days[5].HasMvp
                && r.Days.Select(d => d.WinningPoints ?? -1).SequenceEqual(new long[] { 1, 2, 2, 2, 2, 4 }), "Day 6's War Results: days 1-5 won by HOLD (9 war points), day 6 worth 4 (" + string.Join(" | ", r.Days) + ")");
        }

        // ---- the Result lines: day 3's number is read by its colour, group by group; day 1 and day 5 as before
        foreach (var c in new[] { Tuple.Create(W15Day3, 3, 1330568.0), Tuple.Create(W15Day5, 5, 983681.0), Tuple.Create(WarDay1Png, 1, 461959.0) })
        {
            WarDayInfo d = Readers.ReadWarDay(GameFrame(c.Item1), ocr);
            Check(d.Day == c.Item2 && d.HasResult && d.ResultOurPoints == c.Item3 && d.ResultTheirPoints == 0 && d.ResultOurTag == "HOLD", "Day " + c.Item2 + "'s Result: [HOLD] " + c.Item3.ToString("#,##0") + " vs 0 (" + d.ResultOurTag + " " + d.ResultOurPoints + " vs " + d.ResultTheirPoints + "; " + string.Join("; ", d.Notes) + ")");
        }
        Check(WhiteNumbers.ReadGroupedNumber(ocr, GameFrame(W15Day3), new Rect(160, 1338, 760, 60), WhiteNumbers.BlueInk, afterWidestGap: true) == 1330568
            && WhiteNumbers.ReadGroupedNumber(ocr, GameFrame(W15Day3), new Rect(160, 1338, 760, 60), WhiteNumbers.RedInk, beforeWidestGap: true) == 0, "The blue and the red score of day 3's Result line, each read by its colour");
        Check(!Readers.ReadWarDay(GameFrame(WarDay2Png), ocr).HasResult && Readers.ReadWarDay(GameFrame(WarDay6Png), ocr).Rows.ListEnds, "An unfinished day has no Result; day 6's popup list ends on its first page");
    }

    [TestGroup("Live15WarTask")]
    static void Live15WarTaskTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: the day 6 war task checks are skipped"); return; }

        // ---- a read on day 6: Done, 0 : 0, the two rows without a drag, five days won
        {
            var sim = new WarSim { PageStart = W15Day6Page };
            sim.Override = st => st == "results" ? W15Results : null;
            WarEnv e = WarNewEnv(sim);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            ClanWarSnapshot s = e.Ctx.Knowledge.ClanWar;
            Check(o.Status == TaskStatus.Done && o.Summary.StartsWith("War day 6: 0 vs 0, 5 : 0 in days", StringComparison.Ordinal), "Day 6 is read (" + o.Status + ": " + o.Summary + ")");
            Check(s != null && s.Day == 6 && s.Ours.Score == 0 && s.Theirs.Score == 0 && s.TodayComplete && s.TodayActions.Count == 2 && s.TodayActions[1].Points == 1000 && s.TodayActions[0].Variable,
                "Knowledge holds day 6: 0 : 0, two actions, the list complete");
            Check(s.OurDaysWon == 5 && s.Days.Count == 6 && s.Days[4].Winner == "HOLD" && s.Days[5].Winner == "" && s.LastTryUtc == s.ReadUtc && s.LastProblem == null, "Five days won; this try is recorded as the read itself");
            Check(!e.Input.Intended.Any(i => i.Kind == "swipe" && i.Screen == ScreenId.ClanWar), "The day 6 page (two rows and an Attack button) is not dragged at all");
            WarAssertOnlySafe("Clan war, day 6", e);
        }

        // ---- a page that cannot be read keeps the earlier reading, says when and why, and never moves its read time
        {
            var sim = new WarSim();
            WarEnv e1 = WarNewEnv(sim);
            new ClanWarTask().Run(e1.Ctx);
            ClanWarSnapshot day2 = e1.Ctx.Knowledge.ClanWar;
            Frame blank = ClCopy(GameFrame(W15Day6Page));
            var blue = blank.Px(300, 216); var red = blank.Px(700, 216);
            for (int y = 196; y < 240; y++)
            {
                for (int x = 175; x < 235; x++) blank.SetPx(x, y, blue.r, blue.g, blue.b);
                for (int x = 850; x < 910; x++) blank.SetPx(x, y, red.r, red.g, red.b);
            }
            var sim2 = new WarSim { OverrideFrame = blank };
            sim2.Override = st => st == "page" ? "override" : null;
            WarEnv e2 = WarNewEnv(sim2, null, day2);
            e2.Clock.Now = day2.ReadUtc.AddHours(20);
            DateTime tried = e2.Clock.Now;
            TaskOutcome o = new ClanWarTask().Run(e2.Ctx);
            ClanWarSnapshot kept = e2.Ctx.Knowledge.ClanWar;
            Check(o.Status == TaskStatus.Failed && o.Summary.Contains("a score was not read"), "A day 6 page whose scores cannot be read fails (" + o.Status + ": " + o.Summary + ")");
            Check(kept != null && kept.Day == 2 && kept.ReadUtc == day2.ReadUtc && kept.LastTryUtc == tried && kept.LastProblem != null && kept.LastProblem.Contains("a score was not read") && kept.TodayActions.Count == day2.TodayActions.Count,
                "...the day 2 reading is kept as it was, with the time and reason of the failed try (" + (kept == null ? "null" : kept.Day + ", " + kept.LastTryUtc + ", " + kept.LastProblem) + ")");
            Check(e2.Sim.State == "home", "...and the game is back on Home (" + e2.Sim.State + ")");
        }
    }

    // ================================================================================================ the 11-member clan

    [TestGroup("Live15Clan")]
    static void Live15ClanTests()
    {
        var cls = new ScreenClassifier(null);
        foreach (string n in new[] { W15Members, W15MembersTop, W15Scroll1, W15Scroll2, W15End, W15After })
            Check(cls.Classify(GameFrame(n)).Id == ScreenId.ClanMembers, n.Substring(4) + " is the Members page, scrolled or not (" + cls.Classify(GameFrame(n)) + ")");

        // ---- the drag corridor: a slow drag through the plain middle of the cards; a tap there, a fast drag, or a drag elsewhere is refused
        {
            var input = new SafeInput(new FakeDevice(GameFrame(W15Members)), null) { DryRun = true };
            InputResult d = input.DragCorridor(Catalog.ClanMembers.List, -ClanTask.PageDrag, ClanTask.DragMs, ScreenId.ClanMembers, "clan", ClanTask.PageStartY);
            Check(d.Ok && input.Intended.Count == 1 && input.Intended[0].X1 == 640 && input.Intended[0].Y1 == 1450 && input.Intended[0].Y2 == 1050 && input.Intended[0].Ms == 1500,
                "The member list is dragged slowly from 640,1450 up to 640,1050 (" + d + ")");
            Check(!input.TapManual(640, 1200).Ok && !input.TapManual(300, 900).Ok && !input.TapManual(1000, 900).Ok, "A tap on a member card is refused, also in the drag corridor");
            Check(!new SafeInput(new FakeDevice(GameFrame(W15Members)), null) { DryRun = true }.DragCorridor(Catalog.ClanMembers.List, -400, 700, ScreenId.ClanMembers, "clan", 1450).Ok, "A fast drag over the cards is refused");
            Check(!new SafeInput(new FakeDevice(GameFrame(ClMissions)), null) { DryRun = true }.DragCorridor(Catalog.ClanMembers.List, -400, 1500, ScreenId.ClanOtherTab, "clan", 1450).Ok, "The member corridor cannot be dragged on the Missions tab");
            Check(!new SafeInput(new FakeDevice(GameFrame(W15Members)), null) { DryRun = true }.Swipe(new Corridor("Made.Up", new[] { ScreenId.ClanMembers }, new Rect(300, 700, 40, 600)), 320, 1250, 320, 850, 1500, ScreenId.ClanMembers, "clan").Ok,
                "A drag over the names and powers is refused (a forbidden zone)");
            Rect lc = Catalog.ClanMembers.List.Rect;
            Check(lc.X >= 560 && lc.Right <= 700 && lc.Y > Layout.ClanListTop && lc.Bottom < Layout.ClanTabBarTop, "The corridor lies in the cards' plain middle, inside the list (" + lc + ")");
        }

        // ---- the pieces of the last-active line
        Check(Readers.LastActiveFrom("4b ago") == "4h ago" && Readers.LastActiveFrom("Bh ago") == "8h ago" && Readers.LastActiveFrom("zd ago") == "2d ago" && Readers.LastActiveFrom("Sh ago") == "5h ago"
            && Readers.LastActiveFrom("9b ago") == "9h ago" && Readers.LastActiveFrom("11h ago") == "11h ago", "Age slips of the grey line: 4b, Bh, zd, Sh, 9b are 4h, 8h, 2d, 5h, 9h ago");
        Check(Readers.LastActiveFrom("gh ago") == null && Readers.LastActiveFrom("ago") == null && Readers.LastActiveFrom("Om") == null && Readers.LastActiveFrom("Sh") == null && Readers.LastActiveFrom("Online") == "Online",
            "...a g (read for both 8 and 9), a lone 'ago', 'Om' and an 'Sh' without 'ago' are no age; Online stays Online");

        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the live member reader checks are skipped"); return; }

        // ---- each page: every age is read (the first page before the fix: QuickArrow and Pella unknown, 7 of 7 ages only by luck)
        ClanMembersInfo p0 = Readers.ClanMembers(GameFrame(W15Members), ocr), p1 = Readers.ClanMembers(GameFrame(W15Scroll1), ocr), p2 = Readers.ClanMembers(GameFrame(W15End), ocr);
        Check(p0.ClanName == "EmberHold [HOLD]" && p0.MemberCount == 11 && p0.MemberCapacity == 50 && p0.Rows.Count == 7 && !p0.ReachedEnd, "The first page: EmberHold [HOLD], 11/50, 7 rows, not the end (" + p0.Rows.Count + ", end " + p0.ReachedEnd + ")");
        var first = new[] { Tuple.Create("KRV9", "Leader", "4h ago"), Tuple.Create("QuickArrow52741", "R3", "2h ago"), Tuple.Create("Pella", "R3", "8h ago"), Tuple.Create("Brenna", "R3", "2d ago"),
            Tuple.Create("HeyYou", "R3", "9h ago"), Tuple.Create("Marblehorni", "R3", "7h ago") };
        foreach (var e in first)
        {
            ClanMemberRow r = p0.Rows.FirstOrDefault(x => x.Name == e.Item1);
            Check(r != null && r.Role == e.Item2 && r.LastActiveText == e.Item3, "First page: " + e.Item1 + " " + e.Item2 + " " + e.Item3 + " (" + (r == null ? "missing" : r.Role + " " + r.LastActiveText) + ")");
        }
        Check(p0.Rows.Single(r => r.IsSelf).LastActiveText == "self" && p0.Rows.Single(r => r.IsSelf).Role == "Commander", "The own row: Commander, self");
        Check(!p1.Rows.First().HeaderAbove && p1.Rows.First().Name == "Brenna" && p1.Rows.Single(r => r.Name == "Halcyon512").HeaderAbove && p1.Rows.Single(r => r.Name == "Halcyon512").Role == "R4",
            "A scrolled page: the card cut off at the top is no section header; Halcyon512 is under the 'R4 2' header");
        Check(p1.Rows.Single(r => r.Name == "Halcyon512").LastActiveText == "11h ago" && p2.Rows.Single(r => r.Name == "Vessia").LastActiveText == "6h ago" && p2.ReachedEnd,
            "Halcyon512's '11h ago' (its short first word used to be dropped) and Vessia's '6h ago'; the last page is the end of the list");
        ClanMembersInfo after = Readers.ClanMembers(GameFrame(W15After), ocr);
        Check(after.Rows.Single(r => r.Name == "KRV9").LastActiveText == "5h ago", "KRV9's '5h ago' (read as 'Sh ago') on the later capture (" + after.Rows.Single(r => r.Name == "KRV9").LastActiveText + ")");

        // ---- the pages together: all 11 members, each once, with a rank and an age
        ClanMembersInfo all = Readers.MergeClanPages(new[] { p0, p1, p2 });
        var want = new[] { "KRV9 Leader 4h ago", "Corv058 Commander self", "QuickArrow52741 R3 2h ago", "Pella R3 8h ago", "Brenna R3 2d ago", "HeyYou R3 9h ago", "Marblehorni R3 8h ago",
            "PlumtArte R3 3h ago", "moonrunner R3 6h ago", "Halcyon512 R4 11h ago", "Vessia R4 6h ago" };
        string[] got = all.Rows.Select(r => r.Name + " " + r.Role + " " + r.LastActiveText).ToArray();
        // Marblehorni showed 7h ago on the first page and 8h ago on both later ones: the most frequent reading wins
        Check(all.Rows.Count == 11 && all.MemberCount == 11 && all.ReachedEnd && got.SequenceEqual(want), "The three pages make the whole clan of 11 (" + string.Join(" | ", got) + ")");
        Check(all.Rows.Single(r => r.Name == "moonrunner").Power == 727e6 && all.Rows.Single(r => r.Name == "Halcyon512").Power == 2.34e9, "Powers are kept (moonrunner 727m, Halcyon512 2.34b)");

        // merging rules on made-up pages: case-only differences are one member, a near name needs the same power, the section carries over
        {
            Func<string, string, double?, string, bool, ClanMemberRow> row = (n, role, power, age, header) => new ClanMemberRow { Name = n, Role = role, Power = power, LastActiveText = age, HeaderAbove = header };
            var a = new ClanMembersInfo(); a.MemberCount = 5; a.Rows.Add(row("Alpha", "Leader", 3e9, "1h ago", false)); a.Rows.Add(row("bravo", "R3", 2e9, "2h ago", true)); a.Rows.Add(row("Charlie7", "R3", 1e9, "3h ago", true));
            var b = new ClanMembersInfo(); b.ReachedEnd = true; b.Rows.Add(row("Bravo", null, 2e9, "2h ago", false)); b.Rows.Add(row("CharIie7", null, 1e9, null, false)); b.Rows.Add(row("Delta", null, 5e8, "4d ago", false));
            b.Rows.Add(row("Echo", null, 4e8, "Online", true)); b.Rows.Add(row("Charlie2", null, 9e8, "5h ago", true));
            // review 0.3.10: two rows of one page are always two members, and an exact name wins over a near one
            var k1 = new ClanMembersInfo(); k1.Rows.Add(row("Knight01", "R3", 1.2e9, "1h ago", true)); k1.Rows.Add(row("Knight02", "R3", 1.2e9, "2h ago", true));
            var k2 = new ClanMembersInfo(); k2.Rows.Add(row("Knight02", null, 1.2e9, "2h ago", false)); k2.Rows.Add(row("Knight03", null, 1.2e9, "3h ago", false));
            ClanMembersInfo k = Readers.MergeClanPages(new[] { k1, k2 });
            Check(k.Rows.Select(r => r.Name + " " + r.LastActiveText).SequenceEqual(new[] { "Knight01 1h ago", "Knight02 2h ago", "Knight03 3h ago" }),
                "Near names with the same power on one page stay two members; Knight02 of the next page joins Knight02, and Knight03 is a member of its own (" + string.Join(" | ", k.Rows.Select(r => r.Name)) + ")");
            ClanMembersInfo m = Readers.MergeClanPages(new[] { a, b });
            string[] names = m.Rows.Select(r => r.Name + "/" + r.Role).ToArray();
            Check(names.SequenceEqual(new[] { "Alpha/Leader", "Bravo/R3", "Charlie7/R3", "Delta/R3", "Echo/", "Charlie2/" }),
                "Merged: bravo/Bravo once (the spelling with the capital), CharIie7 (an I for an l, same power) is Charlie7 under its first spelling, Delta continues R3, Echo and Charlie2 under an unread header get no rank, Charlie2 (another power) is another member (" + string.Join(" | ", names) + ")");
        }
    }

    [TestGroup("Live15ClanTask")]
    static void Live15ClanTaskTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: the scrolling clan scan checks are skipped"); return; }

        // ---- the scan scrolls the list: two slow drags, the end of the list, 11 members, then the X
        {
            BattSim sim = ClBattSim(W15Members);
            string[] pages = { W15Members, W15Scroll1, W15End };
            int at = 0;
            Action<string> taps = sim.Device.OnInput;
            var swipes = new List<string>();
            sim.Device.OnInput = line =>
            {
                if (line.StartsWith("swipe ", StringComparison.Ordinal)) { swipes.Add(line); if (sim.Current == pages[at] && at < pages.Length - 1) { at++; sim.Jump(pages[at]); } return; }
                taps(line);
            };
            sim.Link(W15Members, "ClanMembers.Close", "02-home.png").Link(W15Scroll1, "ClanMembers.Close", "02-home.png").Link(W15End, "ClanMembers.Close", "02-home.png");
            BattEnv e = BattNewEnv(sim, s => { s.Clan.Enabled = true; s.Clan.InactiveDays = 3; });
            e.Ctx.Knowledge.OwnCard = new StatCard { Name = "Corvo58", Power = 1.14e9 };
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            ClanSnapshot k = e.Ctx.Knowledge.Clan;
            Check(o.Status == TaskStatus.Done && o.Summary.StartsWith("Scanned 11 clan member(s);", StringComparison.Ordinal) && !o.Summary.Contains("first page") && !o.Summary.Contains("not read to its end"),
                "The scan reads the whole list of 11 (" + o.Summary + ")");
            Check(swipes.Count == 2 && e.Input.Intended.Count(i => i.Kind == "swipe") == 2 && e.Names.Last() == "ClanMembers.Close" && sim.Current == "02-home.png", "Two slow drags, then the clan X and Home [" + e.Taken + "]");
            Check(k != null && k.Members.Count == 11 && k.Note == null && k.Members.All(m => !string.IsNullOrEmpty(m.LastActiveText) && m.LastSeenUtc.HasValue), "Knowledge has 11 members, each with a last-active time");
            ClanMember lance = k.Members.FirstOrDefault(m => m.Name == "QuickArrow52741"), me = k.Members.FirstOrDefault(m => m.Name == "Corvo58"), tempest = k.Members.FirstOrDefault(m => m.Name == "Halcyon512");
            Check(lance != null && lance.LastActiveText == "2h ago" && me != null && me.LastActiveText == ClanHistory.SelfText && tempest != null && tempest.Role == "R4" && tempest.LastActiveText == "11h ago",
                "QuickArrow52741 2h ago (the owner: 'status in app is unknown'), the own row as Corvo58, Halcyon512 R4 11h ago");
            ClAssertOnlySafe("Clan scan, 11 members over three pages", e);
        }

        // ---- review 0.3.10: the row count never makes a scan whole. A member read twice under two spellings on two pages makes 11 rows of a clan of 11
        //      while the 11th member was never read; the scan must still go on to the end of the list, and a count that does not add up stays partial.
        {
            BattSim sim = ClBattSim(W15Members).Link(W15Members, "ClanMembers.Close", "02-home.png").Link(W15Scroll1, "ClanMembers.Close", "02-home.png").Link(W15End, "ClanMembers.Close", "02-home.png");
            string[] pages = { W15Members, W15Scroll1, W15End };
            int at = 0;
            Action<string> taps = sim.Device.OnInput;
            sim.Device.OnInput = line =>
            {
                if (line.StartsWith("swipe ", StringComparison.Ordinal)) { if (sim.Current == pages[at] && at < pages.Length - 1) { at++; sim.Jump(pages[at]); } return; }
                taps(line);
            };
            var task = new ClanTask();
            int call = 0;
            // the second page misreads Marblehorni as "Marblehorn1" with another power: after it, 11 rows are read (one member twice) and Vessia is not
            // read yet. The old scan stopped there and called the clan whole, and Vessia would have "left".
            task.MembersReader = (f, o) =>
            {
                ClanMembersInfo p = Readers.ClanMembers(f, o);
                if (++call == 2)
                    foreach (ClanMemberRow r in p.Rows.Where(r => r.Name == "Marblehorni")) { r.Name = "Marblehorn1"; r.Power = 1.66e9; }
                return p;
            };
            BattEnv e = BattNewEnv(sim, s => { s.Clan.Enabled = true; s.Clan.InactiveDays = 3; });
            TaskOutcome o = task.Run(e.Ctx);
            Check(e.Input.Intended.Count(i => i.Kind == "swipe") == 2 && e.Ctx.Knowledge.Clan.Members.Any(m => m.Name == "Vessia"), "A duplicate that makes 11 rows does not stop the scroll: the end page and Vessia are read [" + e.Taken + "]");
            Check(o.Summary.Contains("more rows than the clan has members") && e.Ctx.Knowledge.Clan.Note == ClanTask.PartialPagesNote,
                "12 rows for 11 members: recorded as partial, so nobody is called gone (" + o.Summary + ")");
        }
        {
            var task = new ClanTask();
            task.MembersReader = (f, o) =>
            {
                var p = new ClanMembersInfo { ClanName = "Test [TST]", MemberCount = 2, MemberCapacity = 50, ReachedEnd = true, Confidence = 0.9 };
                p.Rows.Add(new ClanMemberRow { Name = "Alpha", Role = "Leader", Power = 1e9, LastActiveText = "1h ago" });
                p.Rows.Add(new ClanMemberRow { Name = "Bravo", Role = "R3", Power = 1e9, LastActiveText = "1h ago" });
                p.Rows.Add(new ClanMemberRow { Name = "Bravo2", Role = "R3", Power = 9e8, LastActiveText = "2h ago" });
                return p;
            };
            BattSim sim = ClBattSim(W15Members).Link(W15Members, "ClanMembers.Close", "02-home.png");
            BattEnv e = BattNewEnv(sim, s => { s.Clan.Enabled = true; s.Clan.InactiveDays = 3; });
            TaskOutcome o = task.Run(e.Ctx);
            Check(o.Summary.Contains("more rows than the clan has members") && e.Ctx.Knowledge.Clan.Note != null && e.Ctx.Knowledge.Clan.Note.StartsWith("partial", StringComparison.Ordinal),
                "Three rows of a clan of two: partial, someone may have been read twice (" + o.Summary + ")");
        }

        // ---- 0.3.18: a list whose last card ends flush with the bottom shows no white strip, so no page says "end". The drag that then moves
        //      nothing is the end of the list (13 members, live 2026-11-16/17: every scan read all 13 and still called itself partial). With the
        //      header's count read and matched it is whole; without a count it stays partial.
        foreach (bool counted in new[] { true, false })
        {
            BattSim sim = ClBattSim(W15Members).Link(W15Members, "ClanMembers.Close", "02-home.png").Link(W15Scroll1, "ClanMembers.Close", "02-home.png").Link(W15End, "ClanMembers.Close", "02-home.png");
            string[] pages = { W15Members, W15Scroll1, W15End };
            int at = 0;
            Action<string> taps = sim.Device.OnInput;
            sim.Device.OnInput = line =>
            {
                if (line.StartsWith("swipe ", StringComparison.Ordinal)) { if (sim.Current == pages[at] && at < pages.Length - 1) { at++; sim.Jump(pages[at]); } return; }
                taps(line);
            };
            var task = new ClanTask();
            task.MembersReader = (f, o) =>
            {
                ClanMembersInfo p = Readers.ClanMembers(f, o);
                p.ReachedEnd = false;   // no white strip below the last card
                if (!counted) p.MemberCount = null;
                return p;
            };
            BattEnv e = BattNewEnv(sim, s => { s.Clan.Enabled = true; s.Clan.InactiveDays = 3; });
            e.Ctx.Knowledge.OwnCard = new StatCard { Name = "Corvo58", Power = 1.14e9 };
            TaskOutcome o = task.Run(e.Ctx);
            ClanSnapshot k = e.Ctx.Knowledge.Clan;
            int drags = e.Input.Intended.Count(i => i.Kind == "swipe");
            if (counted)
                Check(o.Status == TaskStatus.Done && drags == 3 && k.Members.Count == 11 && k.Note == null && !o.Summary.Contains("not read to its end"),
                    "No white strip at the end: the drag that moves nothing ends the list, and 11 of 11 is a whole scan (" + drags + " drags; " + o.Summary + ")");
            else
                Check(drags == 3 && k.Note == ClanTask.PartialPagesNote && o.Summary.Contains("not read to its end"),
                    "...without the header's member count the same scan stays partial (" + o.Summary + ")");
            ClAssertOnlySafe("Clan scan, a list that ends flush", e);
        }

        // ---- a list that does not move under the drag: the first page, said so, nobody marked as gone
        {
            BattSim sim = ClBattSim(W15Members).Link(W15Members, "ClanMembers.Close", "02-home.png");
            BattEnv e = BattNewEnv(sim, s => { s.Clan.Enabled = true; s.Clan.InactiveDays = 3; });
            TaskOutcome o = new ClanTask().Run(e.Ctx);
            Check(o.Status == TaskStatus.Done && o.Summary.StartsWith("Scanned 7 of 11 clan member(s) (first page only)", StringComparison.Ordinal) && e.Ctx.Knowledge.Clan.Note == ClanHistory.PartialNote,
                "When the list does not move, 7 of 11 are reported as a first page (" + o.Summary + ")");
            Check(e.Input.Intended.Count(i => i.Kind == "swipe") == 1 && sim.Current == "02-home.png", "...after one drag that moved nothing, back on Home [" + e.Taken + "]");
            ClAssertOnlySafe("Clan scan, a list that does not scroll", e);
        }
    }
}
