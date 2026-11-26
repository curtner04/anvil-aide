using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 0.3.12 (live 2026-11-15/16, research\live-w16): Monday, the break between two wars and two PvP seasons (Sunday 19:00 to Monday 19:00 ET in standard time).
// - The PvP league page shows "Season has ended!" where the blue Challenge button belongs and "New Season in: 13h 1m" under the league name. The
//   classifier wanted the button, so the page was Unknown: the PvP task blocked every round from 19:06 to 06:00, and the game was left on that page.
// - The War tab shows the war's Final Result: the loser's half of the header turns navy (it was red), "WIN!", "13 : 0", "War has ended!", "+5 Tier Points"
//   and "Next War begins in: 13h 57s". The classifier wanted a red half, so the page was a ClanOtherTab and the task said "No war is showing".
// The captures were taken with the owner's OK ("Grab whatever screen grabs you need"): screenshots and the read-only league and war taps. Four frames come from
// Anvil Aide's own diagnostics of that night.
public static partial class Tests
{
    const string W16League = "W16:w16-pvp-league.png", W16League1906 = "W16:w16-pvp-ended-1906.png", W16League0437 = "W16:w16-pvp-ended-0437.png",
        W16WarFinal = "W16:w16-war-final.png", W16WarFinalBack = "W16:w16-war-final-back.png", W16WarAfterRewards = "W16:w16-war-after-rewards-x.png", W16WarFinal0554 = "W16:w16-war-final-0554.png",
        W16Rewards = "W16:w16-war-rewards-ended.png", W16Results = "W16:w16-war-results-final.png", W16Day6 = "W16:w16-war-day6-result.png", W16ResultsBack = "W16:w16-war-results-back.png",
        W16Home = "W16:w16-now-0600.png", W16Update = "W16:w16-update-required.png";

    static readonly string[] W16WarFinals = { W16WarFinal, W16WarFinalBack, W16WarAfterRewards, W16WarFinal0554 };
    static readonly string[] W16Leagues = { W16League, W16League1906, W16League0437 };

    // ================================================================================================ screens

    [TestGroup("Live16Screens")]
    static void Live16ScreenTests()
    {
        var cls = new ScreenClassifier(null);
        foreach (string n in W16Leagues)
        {
            Classification c = cls.Classify(GameFrame(n));
            Check(c.Id == ScreenId.PvpLeague && c.Confidence >= ScreenClassifier.Trusted && c.SeasonEnded, n.Substring(4) + " is the league page between two seasons (" + c + ")");
        }
        {
            Classification c = cls.Classify(GameFrame("50-skull-menu.png"));
            Check(c.Id == ScreenId.PvpLeague && !c.SeasonEnded, "The league page with its Challenge button is a running season (" + c + ")");
        }
        foreach (string n in W16WarFinals)
        {
            Classification c = cls.Classify(GameFrame(n));
            Check(c.Id == ScreenId.ClanWar && c.Confidence >= ScreenClassifier.Trusted && c.WarEnded, n.Substring(4) + " is the War page's Final Result (" + c + ")");
        }
        foreach (string n in new[] { W15Day6Page, W15Day6Start, WarPage })
        {
            Classification c = cls.Classify(GameFrame(n));
            Check(c.Id == ScreenId.ClanWar && !c.WarEnded, n + " is a running war, not its end (" + c + ")");
        }
        Check(cls.Classify(GameFrame(W16Rewards)).Id == ScreenId.WarRewards && cls.Classify(GameFrame(W16Results)).Id == ScreenId.WarResults && cls.Classify(GameFrame(W16ResultsBack)).Id == ScreenId.WarResults
            && cls.Classify(GameFrame(W16Day6)).Id == ScreenId.WarDay, "After the war the Rewards, War Results and Day 6 popups are recognised as during it");
        Check(cls.Classify(GameFrame(W16Home)).Id == ScreenId.Home, "Monday's Home (an event icon says Ended!) is Home");

        // only the two halves seen (or their mirror) make a war page: both halves navy, or blue beside blue, is not one
        {
            Frame f = ClCopy(GameFrame(W16WarFinal));
            f.Fill(new Rect(0, 150, 535, 320), 14, 17, 27);
            Classification c = cls.Classify(f);
            Check(c.Id == ScreenId.ClanOtherTab, "A War tab with both halves navy is not a war page (" + c + ")");
            Frame g = ClCopy(GameFrame(W16WarFinal));
            g.Fill(new Rect(0, 150, 535, 320), 14, 17, 27);
            g.Fill(new Rect(545, 150, 535, 320), 170, 35, 35);
            Classification m = cls.Classify(g);
            Check(m.Id == ScreenId.ClanWar && m.WarEnded, "The mirror (our half navy, theirs red: a lost war, not seen yet) is an ended war too (" + m + ")");
        }
        // a season-ended band needs the bare grey band AND the line of black text: a band with a blue button, or with no text, is not one
        {
            Frame f = ClCopy(GameFrame(W16League));
            f.Fill(new Rect(330, 1600, 420, 55), 175, 175, 175);
            Check(!ScreenClassifier.SeasonEndedBand(f) && cls.Classify(f).Id == ScreenId.Unknown, "A bare league band without the 'Season has ended!' text is not recognised (" + cls.Classify(f) + ")");
            Frame g = ClCopy(GameFrame(W16League));
            g.Fill(new Rect(420, 1620, 40, 20), 0, 100, 255);
            Check(!ScreenClassifier.SeasonEndedBand(g), "Any blue in the band (a Challenge button coming back) is not the ended season");
        }

        // the sweep: no other capture is an ended season or an ended war
        {
            var wrong = new List<string>();
            int seen = 0;
            foreach (string file in Directory.GetFiles(Path.Combine(project, "research"), "*.png", SearchOption.AllDirectories))
            {
                Frame f;
                try { f = Frame.FromPng(file); } catch { continue; }
                Classification c = cls.Classify(f);
                seen++;
                string name = Path.GetFileName(file);
                bool league = name.StartsWith("w16-pvp-", StringComparison.Ordinal), war = W16WarFinals.Any(w => w.Substring(4) == name);
                if (c.SeasonEnded != league) wrong.Add(name + (c.SeasonEnded ? " is an ended season" : " is not an ended season"));
                if (c.WarEnded != war) wrong.Add(name + (c.WarEnded ? " is an ended war" : " is not an ended war"));
            }
            Check(seen > 200 && wrong.Count == 0, "Of " + seen + " captures, exactly the Monday ones are an ended season or an ended war (" + string.Join("; ", wrong.Take(6)) + ")");
        }

        // taps: Challenge is refused on the ended league (it is not there), the nav X closes it; the war's buttons and X work on the Final Result
        {
            var input = new SafeInput(new FakeDevice(GameFrame(W16League)), null) { DryRun = true };
            Check(!input.Tap(Catalog.PvpLeague.Challenge, ScreenId.PvpLeague, "pvp").Ok, "Challenge is refused on the ended league");
            Check(input.Tap(Catalog.Nav.ClosePvp, ScreenId.PvpLeague, "pvp").Ok, "...and its nav X is accepted");
            var war = new SafeInput(new FakeDevice(GameFrame(W16WarFinal)), GameOcr()) { DryRun = true };   // the buttons are verified by their words too
            if (GameOcr() != null) Check(war.Tap(Catalog.ClanWar.Rewards, ScreenId.ClanWar, "clanWar").Ok && war.Tap(Catalog.ClanWar.DaysResults, ScreenId.ClanWar, "clanWar").Ok && war.Tap(Catalog.ClanWar.Close, ScreenId.ClanWar, "clanWar").Ok,
                "Rewards, Days & Results and the clan X are accepted on the Final Result");
            Check(!war.TapManual(540, 200).Ok && !war.TapManual(230, 210).Ok && !war.TapManual(540, 780).Ok, "...and its header, WIN mark and white area stay untouchable");
            var rewards = new SafeInput(new FakeDevice(GameFrame(W16Rewards)), null) { DryRun = true };
            Check(rewards.Tap(Catalog.WarRewards.Close, ScreenId.WarRewards, "clanWar").Ok && !rewards.TapManual(540, 1403).Ok && !rewards.TapManual(725, 1343).Ok,
                "The ended rewards popup: its X only, never 'Rewards collected!' (where Collect was) or the info i");
        }
    }

    // ================================================================================================ readers

    [TestGroup("Live16Readers")]
    static void Live16ReaderTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the Monday reader checks are skipped"); return; }

        foreach (var c in new[] { Tuple.Create(W16League, new TimeSpan(13, 1, 0)), Tuple.Create(W16League1906, new TimeSpan(23, 53, 0)), Tuple.Create(W16League0437, new TimeSpan(14, 23, 0)) })
        {
            PvpLeagueInfo l = Readers.PvpLeague(GameFrame(c.Item1), ocr);
            Check(l.SeasonEnded && l.NewSeasonIn == c.Item2 && !l.SeasonEnds.HasValue && l.OwnRank == 17 && l.OwnStars == 77 && (l.League ?? "").Contains("Platinum"),
                c.Item1.Substring(4) + ": season ended, new season in " + c.Item2 + ", rank 17, 77 stars (" + l.SeasonEnded + ", " + l.NewSeasonIn + ", " + l.SeasonEnds + ", " + l.OwnRank + ", " + l.OwnStars + ", " + l.League + ")");
        }
        {
            PvpLeagueInfo l = Readers.PvpLeague(GameFrame("50-skull-menu.png"), ocr);
            Check(!l.SeasonEnded && l.SeasonEnds.HasValue && !l.NewSeasonIn.HasValue, "A running season still reads its time left as the season's end (" + l.SeasonEnds + ")");
        }

        foreach (var c in new[] { Tuple.Create(W16WarFinal, new TimeSpan(13, 0, 57)), Tuple.Create(W16WarFinal0554, new TimeSpan(13, 5, 0)) })
        {
            WarHeaderInfo h = Readers.ReadWarHeader(GameFrame(c.Item1), ocr);
            Check(h.Ended && h.Won == true && h.FinalOurs == 13 && h.FinalTheirs == 0 && h.TierPoints == 5 && h.NextWarIn == c.Item2 && h.Confidence >= 0.6,
                c.Item1.Substring(4) + ": the war is over, won 13 : 0, +5 tier points, next war in " + c.Item2 + " (" + h.Ended + ", " + h.Won + ", " + h.FinalOurs + " : " + h.FinalTheirs + ", " + h.TierPoints + ", " + h.NextWarIn
                + ", " + h.Confidence + "; " + string.Join("; ", h.Notes) + ")");
            Check(h.Ours.Tag == "HOLD" && h.Theirs.Tag == "ASHEN" && h.Ours.Tier == "Tier-E" && h.Ours.Server == 12 && (h.Theirs.Server == 1 || !h.Theirs.Server.HasValue) && h.Mvp == "Vessia" && !h.Day.HasValue,
                "...both clans, their tiers and servers, the MVP, and no day (" + h.Ours.Line + " / " + h.Theirs.Line + ", " + h.Ours.Tier + ", " + h.Ours.Server + "/" + h.Theirs.Server + ", " + h.Mvp + ", day " + h.Day + ")");
        }
        {
            WarHeaderInfo h = Readers.ReadWarHeader(GameFrame(W15Day6Page), ocr);
            Check(!h.Ended && h.Day == 6 && !h.FinalOurs.HasValue, "A running day 6 is not read as the end (" + h.Ended + ", day " + h.Day + ")");
        }

        {
            WarRewardsInfo r = Readers.ReadWarRewards(GameFrame(W16Rewards), ocr);
            Check(r.Outlook == "won" && r.Collected && !r.CollectReady && !r.CollectIn.HasValue && r.TotalPoints == 226033,
                "The rewards after the war: won, collected, 226,033 points (" + r.Outlook + ", " + r.Collected + ", " + r.CollectReady + ", " + r.TotalPoints + ", '" + r.OutlookText + "')");
            Check(r.Rewards.Select(x => x.Name + " " + x.Amount).SequenceEqual(new[] { "hammers 265", "tickets 260", "eggshells 170", "potions 200", "keys 125", "vials 12" }),
                "...and what the win paid (" + string.Join(", ", r.Rewards) + ")");
        }
        {
            WarRewardsInfo r = Readers.ReadWarRewards(GameFrame(WarRewardsPng), ocr);
            Check(!r.Collected && (r.Outlook == "winning" || r.Outlook == "losing"), "During the war the rewards are never 'collected' (" + r.Outlook + ", " + r.Collected + ")");
        }

        {
            WarResultsInfo res = Readers.ReadWarResults(GameFrame(W16Results), ocr, "HOLD", "ASHEN");
            Check(res.Days.Count == 6 && res.Days.All(d => d.Winner == "HOLD") && res.Days.Select(d => d.WinningPoints ?? -1).SequenceEqual(new long[] { 1, 2, 2, 2, 2, 4 }),
                "War Results after the war: six days, all won by HOLD, worth 1 2 2 2 2 4 (" + string.Join(", ", res.Days) + ")");
            WarDayInfo d6 = Readers.ReadWarDay(GameFrame(W16Day6), ocr);
            Check(d6.Day == 6 && d6.HasResult && d6.ResultOurPoints == 1000 && d6.ResultTheirPoints == 0, "Day 6's Result after the war: 1,000 vs 0 (" + d6.Day + ", " + d6.ResultOurPoints + " vs " + d6.ResultTheirPoints + ")");
        }
    }

    // ================================================================================================ tasks

    [TestGroup("Live16PvpTask")]
    static void Live16PvpTaskTests()
    {
        // the PvP task between two seasons: the league page, nothing to fight, back to Home, due a few minutes after the new season starts
        foreach (bool realReader in new[] { false, true })
        {
            if (realReader && GameOcr() == null) { Check(true, "No OCR engine: the season-ended PvP task with the real reader is skipped"); continue; }
            var sim = new BattSim(BHome);
            sim.Link(BHome, "Nav.Pvp", W16League).Link(W16League, "Nav.ClosePvp", BHome);
            var env = BattNewEnv(sim, BattPvpSettings(autoFight: true), new[] { PvpTask.FightGuard });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            var task = new PvpTask();
            if (!realReader) task.LeagueReader = (f, o) => new PvpLeagueInfo { League = "Platinum League", OwnRank = 17, OwnStars = 77, SeasonEnded = true, NewSeasonIn = new TimeSpan(13, 1, 0), Confidence = 1 };
            DateTime start = env.Clock.Now;
            TaskOutcome o = task.Run(env.Ctx);
            string label = realReader ? "season ended (real reader)" : "season ended";
            Check(o.Status == TaskStatus.NothingToDo && o.Summary.Contains("season has ended") && o.Summary.Contains("rank 17") && o.Summary.Contains("13h 1m"), label + ": nothing to do, with the rank and the new season's start (" + o.Status + ": " + o.Summary + ")");
            Check(o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - (start + new TimeSpan(13, 6, 0))).TotalMinutes) < 2, label + ": due five minutes after the new season starts (" + (o.NextDueUtc.HasValue ? (o.NextDueUtc.Value - start).ToString() : "none") + ")");
            Check(env.Names.SequenceEqual(new[] { "Nav.Pvp", "Nav.ClosePvp" }), label + ": only the PvP icon and the nav X, never Challenge [" + env.Taken + "]");
            Check(env.Sim.Current == BHome, label + ": the game is back on Home (" + env.Sim.Current + ")");
            BattAssertSafe(label, env, "pvp");
        }
        {
            // "New Season in" not read: the next daily reset (the new season starts then)
            var sim = new BattSim(BHome);
            sim.Link(BHome, "Nav.Pvp", W16League).Link(W16League, "Nav.ClosePvp", BHome);
            var env = BattNewEnv(sim, BattPvpSettings());
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            var task = new PvpTask { LeagueReader = (f, o) => new PvpLeagueInfo { SeasonEnded = true, Confidence = 0.5 } };
            TaskOutcome o = task.Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && o.NextDueUtc == BattleSupport.NextResetUtc(env.Clock.Now) && o.Summary.Contains("daily reset"), "Without the new season's time it waits for the daily reset (" + o.NextDueUtc + ": " + o.Summary + ")");
        }
    }

    [TestGroup("Live16WarTask")]
    static void Live16WarTaskTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: the ended-war task checks are skipped"); return; }

        // the reading of day 6 (live-w15) is what the task knew on Sunday
        var sim6 = new WarSim { PageStart = W15Day6Page };
        sim6.Override = st => st == "results" ? W15Results : null;
        WarEnv e6 = WarNewEnv(sim6);
        new ClanWarTask().Run(e6.Ctx);
        ClanWarSnapshot day6 = e6.Ctx.Knowledge.ClanWar;
        Check(day6 != null && day6.Day == 6 && !day6.Ended, "Sunday's reading: day 6 of a running war");

        // ---- Monday: the Final Result, Days & Results with day 6 won, Day 6's Result, the rewards collected
        {
            WarSim sim = null;
            sim = new WarSim { PageStart = W16WarFinal };
            sim.Override = st => st == "results" ? W16Results : st == "rewards" ? W16Rewards : st == "day" && sim.DayNo == 6 ? W16Day6 : null;
            WarEnv e = WarNewEnv(sim, null, day6);
            e.Clock.Now = day6.ReadUtc.AddHours(20);
            DateTime start = e.Clock.Now;
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            ClanWarSnapshot s = e.Ctx.Knowledge.ClanWar;
            Check(o.Status == TaskStatus.Done && o.Summary.StartsWith("The war is over: [HOLD] won 13 : 0 against [ASHEN] (+5 tier points), 6 : 0 in days. The rewards were collected. The next war begins in 13h 0m.", StringComparison.Ordinal),
                "The ended war is read and reported (" + o.Status + ": " + o.Summary + ")");
            Check(s != null && s.Ended && s.InWar && s.WonByUs == true && s.FinalOurs == 13 && s.FinalTheirs == 0 && s.TierPoints == 5 && s.RewardsCollected && s.Outlook == "won" && s.Day == 6 && s.TodayActions.Count == 0,
                "Knowledge holds the end: won 13 : 0, +5 tier points, rewards collected, the last day 6, no today's list");
            ClanWarDay last = s == null ? null : s.Days.FirstOrDefault(d => d.Day == 6);
            Check(last != null && last.Winner == "HOLD" && last.WonByUs && last.HasResult && last.ResultOurPoints == 1000 && last.ResultTheirPoints == 0 && last.Actions.Count == 2,
                "Day 6 is won, its Result 1,000 vs 0 read from its popup, its two actions kept from Sunday");
            Check(s.NextWarUtc.HasValue && Math.Abs((s.NextWarUtc.Value - (start + new TimeSpan(13, 0, 57))).TotalSeconds) < 120 && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - s.NextWarUtc.Value - TimeSpan.FromMinutes(5)).TotalSeconds) < 1,
                "The next war begins about 13 hours on; the next read is five minutes after it (" + s.NextWarUtc + ", due " + o.NextDueUtc + ")");
            Check(WarTapNames(e).Contains("WarResults.Day6") && !e.Input.Intended.Any(i => i.Kind == "swipe" && i.Screen == ScreenId.ClanWar), "Day 6's popup is opened for its Result; the page has no list to drag");
            WarAssertOnlySafe("Clan war, the Final Result", e);
        }
    }
}
