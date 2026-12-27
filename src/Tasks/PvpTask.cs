using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// PvP odds and the optional auto-fight (DESIGN section 9). League, Challenge (free: it only opens Choose an Opponent), then for each
    /// of the five rows the avatar is tapped (free) to open the opponent's profile, the whole card is read (the stat list is scrolled
    /// through SafeInput) and the profile is closed. Odds come from <see cref="OpponentRanking"/> against <see cref="Knowledge.OwnCard"/>;
    /// the scan is published to <see cref="Knowledge.Pvp"/> and appended to the "pvp-scans" history. A scan ends early at an opponent worth the
    /// full <see cref="TopStars"/> stars with at least <see cref="SureWin"/> to win: no later row can be worth more, so the rest is not opened.
    /// <para>
    /// Auto-fight (settings Pvp.AutoFight, SafeInput guard "pvp-fight" which the engine enables only from the settings) spends a ticket
    /// on the recommended opponent when tickets exceed KeepTickets and the chance to win is at least MinWinProbability; the own card and the
    /// opponent's card must both be complete reads. The list is scanned again after every fight (it changes).
    /// </para>
    /// </summary>
    public sealed class PvpTask : BattleTaskBase
    {
        public const string FightGuard = "pvp-fight";

        /// <summary>A hard cap on the fights of one run (a run never needs more than the five tickets).</summary>
        public const int MaxFightsPerRun = 5;

        /// <summary>The most stars a win can give (the top row of the list).</summary>
        public const int TopStars = 5;

        /// <summary>The chance to win at which a <see cref="TopStars"/> opponent ends the scan (the owner, 2026-12-27: "90% or higher").</summary>
        public const double SureWin = 0.9;

        static readonly TimeSpan FightTimeout = TimeSpan.FromSeconds(100);

        public override string Id { get { return TaskIds.Pvp; } }
        public override string Name { get { return "PvP scan"; } }

        public override bool IsEnabled(AutomationSettings settings)
        {
            return settings != null && settings.Pvp != null && (settings.Pvp.ScanEnabled || settings.Pvp.AutoFight);
        }

        /// <summary>Simulator options (tests lower the seed counts; the default is the design's 1,000 seeds plus the sensitivity band).</summary>
        public OddsOptions Odds = new OddsOptions();

        // Test seams: the real readers by default.
        public Func<Frame, IOcr, OpponentsInfo> OpponentsReader = Readers.ChooseOpponent;
        public Func<Frame, IOcr, PvpLeagueInfo> LeagueReader = Readers.PvpLeague;
        public Func<Frame, IOcr, PvpResultInfo> ResultReader = Readers.PvpResult;
        /// <summary>Reads the opponent profile that is open (default: <see cref="Readers.ProfileScanner"/>, which scrolls the stat list).</summary>
        public Func<TaskContext, ProfileRead> ProfileReader;

        sealed class Scan
        {
            public PvpScan Published;
            public OpponentsInfo List;
            public int Tickets = -1;
        }

        protected override TaskOutcome RunCore(TaskContext ctx)
        {
            PvpOptions opt = ctx.Settings.Pvp;
            DateTime now = ctx.Clock.UtcNow;
            StatCard own = ctx.Knowledge.OwnCard;
            string problem = BattlePvp.OwnCardProblem(own, now, ctx.Settings);
            if (problem != null)
            {
                // Never a 5-minute retry: each retry is a whole round (the game kept open or reopened). With My stats off nothing will ever
                // publish a card, so wait a refresh interval and say what to switch on; with it on, give the My stats task time to read (or back off).
                if (!ctx.Settings.OwnCard.Enabled)
                    return TaskOutcome.Nothing("PvP odds need my stats (" + problem + "): turn on My stats in the settings.", now.AddHours(Math.Max(1, ctx.Settings.OwnCard.RefreshHours)));
                return TaskOutcome.Nothing("PvP odds need my stats first (" + problem + "): the My stats task reads them, then the scan runs.", now.AddMinutes(30));
            }

            NavResult nav = BattleSupport.Go(ctx, Id, ScreenId.PvpLeague);
            if (!nav.Arrived) return TaskOutcome.FromNav(nav);
            Frame leagueFrame = ctx.Input.Capture();
            PvpLeagueInfo league = LeagueReader(leagueFrame, ctx.Ocr);
            int rank = league != null && league.OwnRank.HasValue ? league.OwnRank.Value : -1;
            if (league != null && league.SeasonEnded) return SeasonOver(ctx, league);

            nav = BattleSupport.Go(ctx, Id, ScreenId.ChooseOpponent);
            if (!nav.Arrived) return TaskOutcome.FromNav(nav);

            var summary = new List<string>();
            int fights = 0;
            Scan last = null;
            TaskOutcome stop = null;
            int ticketsBeforeFight = -1;
            bool autoFight = opt.AutoFight;
            if (autoFight && !ctx.Input.IsGuardEnabled(FightGuard))
            {
                summary.Add("auto-fight skipped: the '" + FightGuard + "' safety guard is off");
                autoFight = false;
            }
            if (autoFight && !own.Complete) { summary.Add("auto-fight skipped: the own stat card is not a complete read"); autoFight = false; }

            for (int round = 0; ; round++)
            {
                if (BattleSupport.IsCancelled(ctx)) { stop = BattleSupport.Cancelled(); break; }
                stop = ScanOnce(ctx, own, rank, autoFight ? Math.Max(SureWin, opt.MinWinProbability) : SureWin, out last);
                if (stop != null) break;
                BattlePvp.Record(ctx, last.Published);
                if (round == 0) summary.Add(ScanSummary(last.Published));
                else summary.Add("rescanned after the fight: " + BattlePvp.Recommendation(last.Published.Candidates));

                if (!autoFight) break;
                if (fights > 0 && last.Tickets >= 0 && ticketsBeforeFight >= 0 && last.Tickets >= ticketsBeforeFight)
                {
                    summary.Add("no further fight: the ticket count did not drop after the last fight (" + last.Tickets + ")");
                    break;
                }
                string why;
                PvpCandidate target = FightTarget(opt, last, fights, out why);
                if (target == null) { if (why != null) summary.Add("no fight: " + why); break; }
                ticketsBeforeFight = last.Tickets;
                stop = Fight(ctx, own, last, target, out why);
                if (stop != null) break;
                fights++;
                summary.Add((ctx.Input.DryRun ? "would fight " : "fought ") + BattlePvp.Describe(target) + ": " + why);
                if (fights >= MaxFightsPerRun) break;
            }
            if (stop != null)
            {
                if (summary.Count > 0 && !string.IsNullOrEmpty(stop.Summary)) stop.Summary = stop.Summary + " Earlier this run: " + string.Join("; ", summary) + ".";
                if (stop.Status != TaskStatus.Attention && !BattleSupport.IsCancelled(ctx)) BattleSupport.TryHome(ctx, Id);
                return stop;
            }
            BattleSupport.TryHome(ctx, Id);

            DateTime after = ctx.Clock.UtcNow;
            int tickets = last == null ? -1 : last.Tickets;
            DateTime next = tickets == 0 ? BattleSupport.NextResetUtc(after) : after.AddHours(Math.Max(1, opt.RescanHours));
            return TaskOutcome.Done(string.Join("; ", summary) + ".", next);
        }

        /// <summary>
        /// The league between two seasons (live 2026-11-15 19:06 to 2026-11-16 19:00 ET, the Monday break): "Season has ended!" where the Challenge button belongs.
        /// There is nothing to scan or fight, so the task leaves the page and comes back a few minutes after "New Season in" (or after the next daily reset, when
        /// the new season starts, if that time was not read). Before 0.3.12 the page was Unknown and blocked every round overnight.
        /// </summary>
        TaskOutcome SeasonOver(TaskContext ctx, PvpLeagueInfo league)
        {
            BattleSupport.TryHome(ctx, Id);
            DateTime after = ctx.Clock.UtcNow;
            DateTime next = league.NewSeasonIn.HasValue && league.NewSeasonIn.Value > TimeSpan.Zero && league.NewSeasonIn.Value < TimeSpan.FromDays(3)
                ? after + league.NewSeasonIn.Value + TimeSpan.FromMinutes(5) : BattleSupport.NextResetUtc(after);
            if (next < after.AddMinutes(10)) next = after.AddMinutes(10);
            var where = new List<string>();
            if (!string.IsNullOrEmpty(league.League)) where.Add(league.League);
            if (league.OwnRank.HasValue) where.Add("rank " + league.OwnRank.Value);
            if (league.OwnStars.HasValue) where.Add(league.OwnStars.Value + " stars");
            string start = league.NewSeasonIn.HasValue ? "The new season starts in " + TaskHelpers.Duration(league.NewSeasonIn.Value) + "; the scan runs again then." : "The scan runs again after the daily reset, when the new season starts.";
            return TaskOutcome.Nothing("The PvP season has ended" + (where.Count > 0 ? " (" + string.Join(", ", where) + ")" : "") + ", so there is no one to challenge. " + start, next);
        }

        // ================================================================ scan

        /// <summary>Reads the opponents in row order. <paramref name="enough"/> is the chance to win at which a top-star opponent ends the scan.</summary>
        TaskOutcome ScanOnce(TaskContext ctx, StatCard own, int rank, double enough, out Scan result)
        {
            result = null;
            Frame frame;
            Classification c = BattleSupport.Look(ctx, out frame);
            if (!BattleSupport.Trusted(c, ScreenId.ChooseOpponent))
            {
                if (BattleSupport.IsUnknown(c)) return BattleSupport.NeedsCapture(ctx, "opponent list", frame, ctx.Clock.UtcNow.AddHours(1));
                return BattleSupport.BlockedOutcome("Expected Choose an Opponent but the game shows " + c.Id + ".", c.ToString(), BattleSupport.SaveFrame(ctx, frame, "pvp-unexpected-" + c.Id));
            }
            OpponentsInfo list = OpponentsReader(frame, ctx.Ocr);
            if (list == null || list.Rows.Count == 0 || list.Confidence < 0.5)
                return new TaskOutcome { Status = TaskStatus.Failed, Summary = "Could not read the five opponents.", Detail = list == null ? null : string.Join("; ", list.Notes), DiagnosticFile = BattleSupport.SaveFrame(ctx, frame, "pvp-list-unreadable") };

            var rows = new List<int>();
            var cards = new List<StatCard>();
            var stars = new List<int>();
            var notes = new List<string>();
            string early = null;
            foreach (OpponentRow row in list.Rows.OrderBy(r => r.Index))
            {
                if (BattleSupport.IsCancelled(ctx)) return BattleSupport.Cancelled();
                int i = row.Index;
                StatCard card = null;
                TaskOutcome stop = ReadOpponent(ctx, row, out card, notes);
                if (stop != null) return stop;
                int rowStars = row.Stars.HasValue && row.Stars.Value > 0 ? row.Stars.Value : Math.Max(1, 5 - i);
                if (!row.Stars.HasValue) notes.Add("row " + (i + 1) + ": stars not read, assumed +" + rowStars);
                rows.Add(i); cards.Add(card); stars.Add(rowStars);

                // Only stars that were really read and a whole profile may end the scan; anything less certain keeps comparing.
                int unread = list.Rows.Count - rows.Count;
                if (unread == 0 || row.Stars != TopStars || card == null || !card.Complete) continue;
                PvpCandidate top = BattlePvp.Rank(own, new[] { i }, new[] { card }, new[] { rowStars }, Odds)[0];
                if (top.Odds == null || !top.Odds.Valid || top.WinProbability < enough) continue;
                early = "Stopped there: +" + TopStars + " at " + BattleSupport.Pct(top.WinProbability) + " to win is good enough, so the other " + unread + " opponent(s) were not opened.";
                break;
            }

            List<PvpCandidate> candidates = BattlePvp.Rank(own, rows, cards, stars, Odds);
            DateTime now = ctx.Clock.UtcNow;
            var scan = new PvpScan
            {
                ScannedUtc = now, Own = own, Candidates = candidates, Tickets = list.Tickets.HasValue ? list.Tickets.Value : -1, Rank = rank
            };
            string note = BattlePvp.Recommendation(candidates);
            if (early != null) note += " " + early;
            if (BattlePvp.OwnCardAging(own, now, ctx.Settings)) note += " (The own stat card is " + Math.Round((now - own.CapturedUtc).TotalHours, 1).ToString(CultureInfo.InvariantCulture) + " h old.)";
            if (notes.Count > 0) note += " " + string.Join("; ", notes) + ".";
            scan.Note = note;
            result = new Scan { Published = scan, List = list, Tickets = scan.Tickets };
            return null;
        }

        /// <summary>Opens the opponent in a row, reads the whole card, closes the profile. A row that cannot be opened is noted and skipped.</summary>
        TaskOutcome ReadOpponent(TaskContext ctx, OpponentRow row, out StatCard card, List<string> notes)
        {
            card = null;
            int i = row.Index;
            if (i < 0 || i > 4) return null;
            InputResult tap = ctx.Input.Tap(Catalog.ChooseOpponent.Avatar(i), ScreenId.ChooseOpponent, Id);
            if (!tap.Ok)
            {
                if (tap.Refusal == Refusal.TaskDisabled) return TaskOutcome.Refused(tap);
                notes.Add("row " + (i + 1) + " could not be opened (" + tap.Reason + ")");
                return null;
            }
            WaitResult w = ctx.Input.WaitFor(ScreenId.OpponentProfile, BattleSupport.OpenTimeout);
            if (!w.Matched)
            {
                if (BattleSupport.Trusted(w.Last, ScreenId.ChooseOpponent)) { notes.Add("row " + (i + 1) + " did not open a profile"); return null; }
                if (BattleSupport.IsUnknown(w.Last)) return BattleSupport.NeedsCapture(ctx, "opponent profile", w.Frame, ctx.Clock.UtcNow.AddHours(1), "after tapping the avatar of row " + (i + 1));
                return BattleSupport.BlockedOutcome("Expected the opponent's profile but the game shows " + w.Last.Id + ".", w.Last.ToString(), BattleSupport.SaveFrame(ctx, w.Frame, "pvp-unexpected-" + w.Last.Id));
            }

            ProfileRead read = ProfileReader != null ? ProfileReader(ctx) : new Readers.ProfileScanner(ctx.Input, ctx.Ocr, ctx.Sleep, () => BattleSupport.IsCancelled(ctx)).ReadFull(false, Id);
            if (BattleSupport.IsCancelled(ctx)) return BattleSupport.Cancelled();   // paused mid-read: no more swipes, nothing is published
            if (read != null && read.Card != null)
            {
                card = read.Card;
                if (string.IsNullOrEmpty(card.Name)) card.Name = row.Name;
                if (card.Power <= 0 && row.Power.HasValue) card.Power = row.Power.Value;
                card.Source = "opponent";
                card.CapturedUtc = ctx.Clock.UtcNow;
                if (!card.Complete) notes.Add((card.Name ?? "row " + (i + 1)) + ": the profile read is incomplete (" + (read.Notes.Count > 0 ? read.Notes[0] : "?") + ")");
            }
            else notes.Add("row " + (i + 1) + ": the profile could not be read");

            InputResult close = ctx.Input.Tap(Catalog.Profile.CloseOpponent, ScreenId.OpponentProfile, Id);
            if (!close.Ok) return TaskOutcome.Refused(close, "Could not close the opponent's profile: " + close.Reason);
            WaitResult back = ctx.Input.WaitFor(ScreenId.ChooseOpponent, BattleSupport.OpenTimeout);
            if (!back.Matched)
            {
                if (BattleSupport.IsUnknown(back.Last)) return BattleSupport.NeedsCapture(ctx, "opponent list", back.Frame, ctx.Clock.UtcNow.AddHours(1), "after closing the profile of row " + (i + 1));
                return BattleSupport.BlockedOutcome("After closing a profile the game shows " + back.Last.Id + ".", back.Last.ToString(), BattleSupport.SaveFrame(ctx, back.Frame, "pvp-unexpected-" + back.Last.Id));
            }
            return null;
        }

        static string ScanSummary(PvpScan scan)
        {
            int valid = scan.Candidates.Count(c => c.Odds != null && c.Odds.Valid);
            string s = "scanned " + scan.Candidates.Count + " opponent(s), " + valid + " with odds; " + BattlePvp.Recommendation(scan.Candidates).TrimEnd('.');
            if (scan.Tickets >= 0) s += "; " + scan.Tickets + " ticket(s)";
            return s;
        }

        // ================================================================ fight

        /// <summary>The candidate worth a ticket, or null with the reason.</summary>
        static PvpCandidate FightTarget(PvpOptions opt, Scan scan, int fightsSoFar, out string why)
        {
            why = null;
            if (fightsSoFar >= MaxFightsPerRun) { why = "the per-run limit of " + MaxFightsPerRun + " fights is reached"; return null; }
            if (scan.Tickets < 0) { why = "the ticket count could not be read"; return null; }
            if (scan.Tickets <= opt.KeepTickets) { why = scan.Tickets + " ticket(s), keeping " + opt.KeepTickets; return null; }
            PvpCandidate best = BattlePvp.Best(scan.Published);
            if (best == null || best.Odds == null || !best.Odds.Valid) { why = "no opponent could be simulated"; return null; }
            // The recommendation maximises expected stars, so a long shot can outrank a safe win. A ticket is only spent on an opponent
            // whose chance to win meets the minimum and whose whole profile was read: the best of those, if any.
            PvpCandidate pick = scan.Published.Candidates
                .Where(c => c.Odds != null && c.Odds.Valid && c.Card != null && c.Card.Complete && c.WinProbability >= opt.MinWinProbability)
                .OrderByDescending(c => c.ExpectedStars).ThenByDescending(c => c.WinProbability).ThenBy(c => c.Row).FirstOrDefault();
            if (pick != null) return pick;
            PvpCandidate safest = scan.Published.Candidates.Where(c => c.Odds != null && c.Odds.Valid).OrderByDescending(c => c.WinProbability).First();
            if (safest.WinProbability >= opt.MinWinProbability) { why = "the opponent with the best chance to win was not read completely"; return null; }
            why = "the best chance to win is " + BattleSupport.Pct(safest.WinProbability) + ", below the " + BattleSupport.Pct(opt.MinWinProbability) + " you set";
            return null;
        }

        TaskOutcome Fight(TaskContext ctx, StatCard own, Scan scan, PvpCandidate target, out string resultText)
        {
            resultText = "";
            int row = target.Row;
            // The list must still be the one that was scanned: same name in the same row, and its Challenge button there.
            Frame frame;
            Classification c = BattleSupport.Look(ctx, out frame);
            if (!BattleSupport.Trusted(c, ScreenId.ChooseOpponent))
                return BattleSupport.BlockedOutcome("Before the fight the game shows " + (c == null ? "?" : c.Id.ToString()) + " instead of Choose an Opponent.", c == null ? null : c.ToString(), BattleSupport.SaveFrame(ctx, frame, "pvp-before-fight"));
            OpponentsInfo fresh = OpponentsReader(frame, ctx.Ocr);
            OpponentRow shown = fresh == null ? null : fresh.Rows.FirstOrDefault(r => r.Index == row);
            OpponentRow scanned = scan.List == null ? null : scan.List.Rows.FirstOrDefault(r => r.Index == row);
            string wanted = scanned != null && !string.IsNullOrEmpty(scanned.Name) ? scanned.Name : (target.Card == null ? null : target.Card.Name);
            // Names like "SwiftLynx61909" and "SwiftLynx61908" differ by one character, so the power on the row must match as well.
            bool samePower = scanned == null || shown == null || !scanned.Power.HasValue || !shown.Power.HasValue
                || Math.Abs(scanned.Power.Value - shown.Power.Value) <= 0.02 * Math.Max(scanned.Power.Value, shown.Power.Value);
            if (shown == null || !shown.ChallengeButton || !samePower || (wanted != null && !BattleSupport.SameName(shown.Name, wanted)))
                return BattleSupport.BlockedOutcome("The opponent list changed since the scan (row " + (row + 1) + " is not " + (wanted ?? "the same player") + " any more); no ticket was spent.", null, BattleSupport.SaveFrame(ctx, frame, "pvp-list-changed"));
            // the ticket count on the fresh frame must still be above the amount to keep (an unreadable count was already refused at the scan)
            if (!fresh.Tickets.HasValue || fresh.Tickets.Value <= ctx.Settings.Pvp.KeepTickets)
                return BattleSupport.BlockedOutcome("The ticket count on the list is " + (fresh.Tickets.HasValue ? fresh.Tickets.Value.ToString() : "unreadable") + " (keeping " + ctx.Settings.Pvp.KeepTickets + "); no ticket was spent.");

            InputResult tap = ctx.Input.Tap(Catalog.ChooseOpponent.Challenge(row), ScreenId.ChooseOpponent, Id);
            if (!tap.Ok) return TaskOutcome.Refused(tap, "The fight was refused: " + tap.Reason);
            if (ctx.Input.DryRun) { resultText = "dry run, the Challenge tap was not sent"; return null; }   // the screen can never change

            WaitResult w = ctx.Input.WaitFor(ScreenId.PvpResult, FightTimeout);
            if (!w.Matched)
            {
                if (BattleSupport.IsUnknown(w.Last) || (w.Last != null && w.Last.Id == ScreenId.PvpBattle))
                    return BattleSupport.BlockedOutcome("The fight is still running or its result screen did not show; will look again later.", w.Last == null ? null : w.Last.ToString(), BattleSupport.SaveFrame(ctx, w.Frame, "pvp-fight-unfinished"));
                return BattleSupport.BlockedOutcome("After the fight the game shows " + w.Last.Id + ".", w.Last.ToString(), BattleSupport.SaveFrame(ctx, w.Frame, "pvp-unexpected-" + w.Last.Id));
            }
            PvpResultInfo result = ResultReader(w.Frame, ctx.Ocr);
            string outcome = result == null ? "Unknown" : result.Outcome.ToString();
            int starsGained = result != null && result.Stars.HasValue ? result.Stars.Value : 0;
            BattlePvp.RecordFight(ctx, new PvpFightRecord
            {
                Utc = ctx.Clock.UtcNow, Row = row, Opponent = target.Card == null ? null : target.Card.Name, Outcome = outcome, Stars = starsGained,
                PredictedWin = target.WinProbability, PredictedLow = target.WinLow, PredictedHigh = target.WinHigh,
                Own = own, OpponentCard = target.Card, Note = "auto-fight"
            });
            resultText = outcome + (result != null && result.Stars.HasValue ? " " + (starsGained >= 0 ? "+" : "") + starsGained + " stars" : "");

            InputResult close = ctx.Input.Tap(Catalog.PvpResult.Close, ScreenId.PvpResult, Id);
            if (!close.Ok) return TaskOutcome.Refused(close, "Could not close the fight result: " + close.Reason);
            // Live 2026-11-05: after the result the real game goes back to the league page, not the opponent list. Open the (new)
            // list from there so the next scan sees the opponents the game offers now.
            WaitResult back = ctx.Input.WaitFor(new[] { ScreenId.ChooseOpponent, ScreenId.PvpLeague }, BattleSupport.OpenTimeout);
            if (back.Matched && back.Last != null && back.Last.Id == ScreenId.PvpLeague)
            {
                NavResult nav = BattleSupport.Go(ctx, Id, ScreenId.ChooseOpponent);
                if (!nav.Arrived) return TaskOutcome.FromNav(nav, "After the fight the opponent list could not be opened again: " + nav);
                return null;
            }
            if (!back.Matched)
            {
                if (BattleSupport.IsUnknown(back.Last)) return BattleSupport.NeedsCapture(ctx, "opponent list", back.Frame, ctx.Clock.UtcNow.AddHours(1), "after the fight result");
                return BattleSupport.BlockedOutcome("After the fight result the game shows " + back.Last.Id + ".", back.Last.ToString(), BattleSupport.SaveFrame(ctx, back.Frame, "pvp-unexpected-" + back.Last.Id));
            }
            return null;
        }
    }
}
