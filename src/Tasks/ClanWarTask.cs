using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Clan war (0.3.6, live captures 2026-11-11 in research\live-w11\war): READ ONLY. Opens the clan page's War tab and reads
    /// <list type="bullet">
    /// <item>the header (day, both scores, both clans, our MVP, the day's time left) and today's action rows (a slow drag through the middle of the
    /// rows, until nothing new appears);</item>
    /// <item>Days &amp; Results: the table, and for each day that is new, or not yet over when last read, that day's "Day N Actions" popup (its rows and, once the
    /// day is over, its Result line). A day whose objectives were read once is not read again: they do not change during a war;</item>
    /// <item>the Rewards popup: total points, whether the clan is winning or losing, what that pays and when it can be collected.</item>
    /// </list>
    /// The taps are the War tab, Days &amp; Results, a day link, Rewards, each popup's X and the clan X, every one through <see cref="SafeInput"/>. The rows are text.
    /// The game is ALWAYS taken back to Home through the verified X buttons, whether the read worked or not. Runs every
    /// <see cref="ClanWarOptions.EveryHours"/> hours and again after the daily reset (the war's day changes then).
    /// After the last day (the Monday break, live 2026-11-16) the tab shows the war's Final Result until the next war begins: that is read too (who won, the
    /// final score, the tier points, the last day's Result, whether the rewards were collected), and the next read is due just after the next war begins.
    /// </summary>
    public sealed class ClanWarTask : BattleTaskBase
    {
        /// <summary>How often a player who is not in a clan is re-checked.</summary>
        public static readonly TimeSpan NotInClanRecheck = TimeSpan.FromHours(12);

        /// <summary>How long a War tab that shows no war page is given to finish loading before it counts as "no war".</summary>
        public static readonly TimeSpan WarPageLoadWait = TimeSpan.FromSeconds(6);

        /// <summary>How soon an unreadable war page is tried again.</summary>
        public static readonly TimeSpan UnreadableRetry = TimeSpan.FromHours(1);

        /// <summary>Presses of the rewards' Collect button for one war, at most (one a round): a press that does not collect is not repeated forever.</summary>
        public const int MaxCollectPresses = 2;

        /// <summary>How soon an ended war whose rewards still wait (collecting on, a press left) is read again.</summary>
        public static readonly TimeSpan CollectRetry = TimeSpan.FromHours(1);

        /// <summary>Reads of the popup after Collect, and the pause between them, before it counts as "not collected" (about 6 seconds).</summary>
        public const int CollectReads = 8, CollectPauseMs = 750;

        /// <summary>Pages of one scrolling list before giving up (a day has about 30 rows and a page shows about 9).</summary>
        public const int MaxPages = 16;

        /// <summary>How far one slow drag moves the war page's list (its viewport is about 800 px tall) and a day popup's list (about 700 px).</summary>
        public const int PageDrag = 400, PageStartY = 1350, PopupDrag = 420, DragMs = 1500;

        public override string Id { get { return TaskIds.ClanWar; } }
        public override string Name { get { return "Clan war"; } }

        /// <summary>
        /// Read only the header and today's actions (0.6.8, for <see cref="WarClutchTask"/> in the last minutes of a war day): Days &amp; Results and the Rewards
        /// popup are not opened, and what the earlier reading of the same war had of them is kept.
        /// </summary>
        public bool Quick;

        public override bool IsEnabled(AutomationSettings settings)
        {
            return settings != null && settings.ClanWar != null && settings.ClanWar.Enabled;
        }

        protected override TaskOutcome RunCore(TaskContext ctx)
        {
            ClanWarOptions opt = ctx.Settings.ClanWar;
            DateTime now = ctx.Clock.UtcNow;
            ClanWarSnapshot prev = ctx.Knowledge.ClanWar;
            DateTime next = Next(now, opt);

            NavResult nav = BattleSupport.Go(ctx, Id, ScreenId.ClanWar);
            if (nav.Blocker == Blocker.NotInClan)
            {
                BattleSupport.TryHome(ctx, Id);   // closes the Join a Clan window with its own verified X
                Publish(ctx, prev, now, "Not in a clan");
                return TaskOutcome.Nothing("Not in a clan (the Join a Clan window opened). Will look again in " + (int)NotInClanRecheck.TotalHours + " hours.", now + NotInClanRecheck);
            }
            // The War tab was tapped (or is selected) and the page is not a war: no war is running right now. A war page that is still loading looks the same
            // for a moment (the tab is selected, the page is empty), so wait for it before believing that.
            Func<NavResult, bool> looksLikeNoWar = n => !n.Arrived && n.Screen == ScreenId.ClanOtherTab && (n.Refusal != null || n.Blocker == Blocker.Unsupported || n.Blocker == Blocker.Stuck)
                && !(ctx.Input != null && ctx.Input.DryRun);
            if (looksLikeNoWar(nav) && ctx.Continue)
            {
                WaitResult late = ctx.Input.WaitFor(new[] { ScreenId.ClanWar }, WarPageLoadWait);
                if (late.Matched) nav = BattleSupport.Go(ctx, Id, ScreenId.ClanWar);
            }
            if (!nav.Arrived)
            {
                bool onClanPage = nav.Screen == ScreenId.ClanMembers || nav.Screen == ScreenId.ClanOtherTab || nav.Screen == ScreenId.ClanRallies || nav.Screen == ScreenId.ClanWar || nav.Screen == ScreenId.ClanJoin
                    || nav.Screen == ScreenId.WarResults || nav.Screen == ScreenId.WarDay || nav.Screen == ScreenId.WarRewards;
                bool noWar = looksLikeNoWar(nav);
                if (onClanPage) LeaveToHome(ctx);
                if (noWar)
                {
                    Publish(ctx, prev, now, "The War tab shows no war right now.");
                    return TaskOutcome.Nothing("No war is showing on the clan page's War tab. Will look again in " + opt.EveryHours + " hours.", next);
                }
                TaskOutcome failed = TaskHelpers.NavFailure(ctx, nav, "the clan war page");
                if (!failed.Ok) NoteProblem(ctx, prev, now, failed.Summary);
                return failed;
            }

            var run = new Reading { Ctx = ctx, Notes = new List<string>() };
            ClanWarSnapshot snapshot = null;
            TaskOutcome stop = null;
            try { snapshot = ReadWar(ctx, run, prev, now, out stop); }
            finally { run.HomeProblem = LeaveToHome(ctx); }

            string stuck = run.HomeProblem == null ? "" : " The clan page could not be closed by itself (" + run.HomeProblem + "): close it with the clan icon's red X.";
            if (stop != null)
            {
                if (stuck.Length > 0 && !stop.Ok) stop.Summary = (stop.Summary + stuck).Trim();
                if (stop.Status == TaskStatus.Failed) NoteProblem(ctx, prev, now, stop.Summary);
                return stop;
            }
            snapshot.LastTryUtc = now;
            ctx.Knowledge.ClanWar = snapshot;
            string text = snapshot.Ended ? EndedSummary(snapshot, run.Notes, now) : Summary(snapshot, run.Notes);
            if (snapshot.Ended) next = AfterTheWar(snapshot, now, opt);
            TaskOutcome done = TaskOutcome.Done(text, next);
            if (stuck.Length > 0 || run.CollectPressFailed) { done.Status = TaskStatus.Attention; done.Attention = (done.Summary + stuck).Trim(); done.Summary = done.Attention; }
            return done;
        }

        /// <summary>Every <see cref="ClanWarOptions.EveryHours"/> hours, and no later than the daily reset: the war's day changes then.</summary>
        static DateTime Next(DateTime now, ClanWarOptions opt)
        {
            DateTime byHours = now.AddHours(Math.Max(1, opt.EveryHours));
            DateTime reset = BattleSupport.NextResetUtc(now);
            return reset < byHours ? reset : byHours;
        }

        /// <summary>
        /// Between two wars nothing on the page changes but the countdown, so the next read is a few minutes after "Next War begins in" (the new war's day 1).
        /// When that time was not read, the usual schedule applies (the new war starts at a daily reset). While the rewards still wait to be collected (collecting
        /// on, a press left), the war is read again within <see cref="CollectRetry"/>.
        /// </summary>
        static DateTime AfterTheWar(ClanWarSnapshot s, DateTime now, ClanWarOptions opt)
        {
            DateTime due;
            if (!s.NextWarUtc.HasValue || s.NextWarUtc.Value > now.AddDays(3)) due = Next(now, opt);
            else
            {
                DateTime start = s.NextWarUtc.Value + TimeSpan.FromMinutes(5);
                due = start < now.AddMinutes(10) ? now.AddMinutes(10) : start;
            }
            bool waiting = s.CollectReady && !s.RewardsCollected && opt.CollectRewards && s.CollectPresses < MaxCollectPresses;
            return waiting && now + CollectRetry < due ? now + CollectRetry : due;
        }

        sealed class Reading
        {
            public TaskContext Ctx;
            public List<string> Notes;
            public string HomeProblem;
            /// <summary>Collect was pressed this round and the rewards did not show as collected (the round asks for attention).</summary>
            public bool CollectPressFailed;
        }

        /// <summary>Takes the game back to Home through the verified X buttons, whatever happened (and whatever the cancel token says). Returns why it could not, or null.</summary>
        static string LeaveToHome(TaskContext ctx)
        {
            try
            {
                if (ctx.Nav == null) return null;
                NavResult home = BattleSupport.Go(ctx, TaskIds.ClanWar, ScreenId.Home);
                return home.Arrived ? null : home.Why;
            }
            catch (Exception ex)
            {
                ctx.Warn("Could not return to Home: " + ex.Message);
                return ex.Message;
            }
        }

        /// <summary>
        /// Records a try that could not read the war: what was read before stays as it was (its <see cref="ClanWarSnapshot.ReadUtc"/> unchanged), with
        /// the time of this try and why it failed, so the War tab says the reading is old instead of showing a past day as today.
        /// </summary>
        static void NoteProblem(TaskContext ctx, ClanWarSnapshot prev, DateTime now, string problem)
        {
            if (prev == null) return;
            ClanWarSnapshot s = Json.Deserialize<ClanWarSnapshot>(Json.Serialize(prev));
            if (s == null) return;
            s.LastTryUtc = now; s.LastProblem = string.IsNullOrWhiteSpace(problem) ? "the war page could not be read" : problem;
            ctx.Knowledge.ClanWar = s;
        }

        /// <summary>Records that no war was seen, keeping what was known before (marked as old).</summary>
        static void Publish(TaskContext ctx, ClanWarSnapshot prev, DateTime now, string note)
        {
            ClanWarSnapshot s = prev == null ? new ClanWarSnapshot() : Json.Deserialize<ClanWarSnapshot>(Json.Serialize(prev)) ?? new ClanWarSnapshot();
            s.InWar = false; s.Note = note; s.ReadUtc = now; s.LastTryUtc = now; s.LastProblem = null;
            ctx.Knowledge.ClanWar = s;
        }

        // ================================================================ reading

        ClanWarSnapshot ReadWar(TaskContext ctx, Reading run, ClanWarSnapshot prev, DateTime now, out TaskOutcome stop)
        {
            stop = null;
            List<string> names = ctx.Knowledge.Clan == null || ctx.Knowledge.Clan.Members == null ? null : ctx.Knowledge.Clan.Members.Where(m => m != null).Select(m => m.Name).ToList();

            // ---- the header
            Frame frame;
            // a running war needs its day and our score; the Final Result after the war (0.3.12) has neither, but both clans' names or the final score
            Func<WarHeaderInfo, bool> usable = h => h != null && h.Confidence >= 0.6 && (h.Ended ? h.Ours.Line != null || h.FinalOurs.HasValue : h.Day.HasValue && h.Ours.Score.HasValue);
            WarHeaderInfo header = TaskHelpers.ReadUntil(ctx, f => Readers.ReadWarHeader(f, ctx.Ocr, names), usable, out frame, 3, 700);
            if (!usable(header))
            {
                string file = BattleSupport.SaveFrame(ctx, frame, "clan-war-unreadable");
                string why = header == null ? "no reading" : string.Join("; ", header.Notes);
                string text = "The clan war page could not be read" + (why.Length > 0 ? " (" + why + ")" : "") + ".";
                if (file != null) ctx.Warn(text + " Saved " + file);
                stop = new TaskOutcome { Status = TaskStatus.Failed, Summary = text, NextDueUtc = now + UnreadableRetry, DiagnosticFile = file, Detail = why };
                return null;
            }
            if (header.Ended) return ReadEndedWar(ctx, run, prev, now, header, out stop);

            if (!header.Theirs.Score.HasValue) run.Notes.Add("their score was not read");
            var s = new ClanWarSnapshot { ReadUtc = now, InWar = true, Day = header.Day.Value, Mvp = header.Mvp ?? "" };
            Fill(s.Ours, header.Ours); Fill(s.Theirs, header.Theirs);
            if (header.DayTimeLeft.HasValue) s.DayEndsUtc = now + header.DayTimeLeft.Value;
            bool sameWar = SameWar(prev, s) && prev.Day <= s.Day;

            // ---- today's actions, scrolled to the end
            bool complete;
            List<WarAction> today = ScrollRows(ctx, run, ScreenId.ClanWar, f => Readers.ReadWarPageRows(f, ctx.Ocr), new[] { Catalog.ClanWar.List }, PageDrag, PageStartY, out complete, "today's actions");
            if (today.Count > 0) { s.TodayActions = today.Select(ToAction).ToList(); s.TodayComplete = complete; }
            else if (prev != null && prev.Day == s.Day && prev.TodayActions != null) { s.TodayActions = prev.TodayActions; s.TodayComplete = prev.TodayComplete; run.Notes.Add("today's actions could not be read; the earlier list is kept"); }
            if (!ctx.Continue) { stop = BattleSupport.Cancelled(); return null; }

            if (Quick)
            {
                if (SameWar(prev, s))
                {
                    s.Days = prev.Days; s.OurDaysWon = prev.OurDaysWon; s.TheirDaysWon = prev.TheirDaysWon; s.RewardsTotalPoints = prev.RewardsTotalPoints; s.Outlook = prev.Outlook;
                    s.Rewards = prev.Rewards; s.CollectUtc = prev.CollectUtc; s.CollectReady = prev.CollectReady; s.CollectPresses = prev.CollectPresses;
                }
                return s;
            }

            // ---- Days & Results, and the objectives of each day that is new
            ReadDays(ctx, run, s, header, sameWar ? prev : null, false);
            if (!ctx.Continue) { stop = BattleSupport.Cancelled(); return null; }

            // ---- Rewards
            ReadRewards(ctx, run, s, now);
            return s;
        }

        /// <summary>
        /// The war's Final Result (0.3.12, live 2026-11-16): who won, the final war points, the tier points and when the next war begins, from the page itself;
        /// Days &amp; Results with every day over (so the last day's Result line is read too); and the Rewards popup ("Your clan won this week's War!", and
        /// whether they were collected). There is no action list to read. Before 0.3.12 this page was not recognised and the task said "No war is showing".
        /// </summary>
        ClanWarSnapshot ReadEndedWar(TaskContext ctx, Reading run, ClanWarSnapshot prev, DateTime now, WarHeaderInfo header, out TaskOutcome stop)
        {
            stop = null;
            var s = new ClanWarSnapshot { ReadUtc = now, InWar = true, Ended = true, Mvp = header.Mvp ?? "", WonByUs = header.Won, TierPoints = header.TierPoints };
            Fill(s.Ours, header.Ours); Fill(s.Theirs, header.Theirs);
            if (header.NextWarIn.HasValue) s.NextWarUtc = now + header.NextWarIn.Value;
            bool sameWar = SameWar(prev, s);
            if (sameWar)
            {
                s.Day = prev.Day;
                s.CollectPresses = prev.CollectPresses; s.CollectedByUs = prev.CollectedByUs; s.CollectedUtc = prev.CollectedUtc;   // the presses count for the whole war
            }

            ReadDays(ctx, run, s, header, sameWar ? prev : null, true);
            if (!ctx.Continue) { stop = BattleSupport.Cancelled(); return null; }
            if (s.Days.Count > 0) s.Day = s.Days.Max(d => d.Day);
            if (header.FinalOurs.HasValue && header.FinalTheirs.HasValue) { s.FinalOurs = header.FinalOurs.Value; s.FinalTheirs = header.FinalTheirs.Value; }
            else if (s.Days.Count > 0 && s.Days.All(d => d.Winner.Length > 0 && d.WinningPoints >= 0))
            {
                // the final score is the Worth of the days each clan won
                s.FinalOurs = (int)s.Days.Where(d => d.WonByUs).Sum(d => d.WinningPoints);
                s.FinalTheirs = (int)s.Days.Where(d => !d.WonByUs).Sum(d => d.WinningPoints);
                run.Notes.Add("the final score was counted from Days & Results");
            }

            ReadRewards(ctx, run, s, now, true);
            if (!s.WonByUs.HasValue && (s.Outlook == "won" || s.Outlook == "lost")) s.WonByUs = s.Outlook == "won";
            return s;
        }

        /// <summary>The same war as the earlier reading: the same two clans, and that reading had Days &amp; Results.</summary>
        static bool SameWar(ClanWarSnapshot prev, ClanWarSnapshot s)
        {
            return prev != null && prev.Ours != null && prev.Theirs != null && SameTag(prev.Ours.Tag, s.Ours.Tag) && SameTag(prev.Theirs.Tag, s.Theirs.Tag) && prev.Days != null && prev.Days.Count > 0;
        }

        static void Fill(ClanWarClan to, WarClanSide from)
        {
            to.Tag = from.Tag ?? ""; to.Name = from.Name ?? ""; to.Tier = from.Tier ?? ""; to.Server = from.Server ?? 0; to.Score = from.Score ?? 0;
        }

        static bool SameTag(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && Fuzzy.Whole(a, b) <= Math.Max(1, Math.Min(a.Length, b.Length) / 4);
        }

        static ClanWarAction ToAction(WarAction a)
        {
            return new ClanWarAction { Name = a.Name, Points = a.Points ?? 0, Variable = a.Variable, Gem = ClanWarAction.IsGemAction(a.Name) };
        }

        // ---------------------------------------------------------------- popups

        /// <summary>Taps a target and waits for the screen it opens. Returns false (with a note) when it was refused or the screen did not come.</summary>
        bool Open(TaskContext ctx, Reading run, Target target, ScreenId from, ScreenId to, string what)
        {
            InputResult r;
            TaskOutcome stopped = TaskHelpers.TapOrStop(ctx, Id, target, from, what, out r);
            if (stopped != null) { run.Notes.Add(stopped.Summary); return false; }
            WaitResult w = ctx.Input.WaitFor(new[] { to }, BattleSupport.OpenTimeout);
            if (!w.Matched) { run.Notes.Add(what + " did not open the expected screen (" + (w.Last == null ? "no frame" : w.Last.Id.ToString()) + ")"); return false; }
            return true;
        }

        /// <summary>Taps a popup's X and waits for the screen below it.</summary>
        bool Close(TaskContext ctx, Reading run, Target close, ScreenId popup, ScreenId below, string what)
        {
            InputResult r;
            TaskOutcome stopped = TaskHelpers.TapOrStop(ctx, Id, close, popup, what, out r);
            if (stopped != null) { run.Notes.Add(stopped.Summary); return false; }
            WaitResult w = ctx.Input.WaitFor(new[] { below }, BattleSupport.OpenTimeout);
            if (!w.Matched) { run.Notes.Add(what + " did not return to the screen below (" + (w.Last == null ? "no frame" : w.Last.Id.ToString()) + ")"); return false; }
            return true;
        }

        /// <param name="ended">The war is over: every day is over, the last one included, so each day without a Result line is opened to read it.</param>
        void ReadDays(TaskContext ctx, Reading run, ClanWarSnapshot s, WarHeaderInfo header, ClanWarSnapshot known, bool ended)
        {
            if (!Open(ctx, run, Catalog.ClanWar.DaysResults, ScreenId.ClanWar, ScreenId.WarResults, "Days & Results")) return;

            Frame frame;
            WarResultsInfo results = TaskHelpers.ReadUntil(ctx, f => Readers.ReadWarResults(f, ctx.Ocr, header.Ours.Tag, header.Theirs.Tag), r => r != null && r.Days.Count > 0, out frame, 3, 600);
            if (results == null || results.Days.Count == 0) { run.Notes.Add("the Days & Results table could not be read"); Close(ctx, run, Catalog.WarResults.Close, ScreenId.WarResults, ScreenId.ClanWar, "the Days & Results X"); return; }

            foreach (WarDayRow row in results.Days)
            {
                var day = new ClanWarDay { Day = row.Day, WinningPoints = row.WinningPoints ?? -1, Winner = row.Winner ?? "", HasMvp = row.HasMvp };
                day.WonByUs = day.Winner.Length > 0 && SameTag(day.Winner, s.Ours.Tag);
                ClanWarDay old = known == null ? null : known.Days.FirstOrDefault(d => d.Day == row.Day);
                if (old != null && old.ActionsComplete) { day.Actions = old.Actions; day.ActionsComplete = true; day.ActionsReadUtc = old.ActionsReadUtc; day.HasResult = old.HasResult; day.ResultOurPoints = old.ResultOurPoints; day.ResultTheirPoints = old.ResultTheirPoints; }
                s.Days.Add(day);
            }

            // today's objectives are the page's own list: no popup needed for them
            foreach (ClanWarDay day in s.Days)
            {
                if (day.Day != s.Day || !s.TodayComplete || day.ActionsComplete) continue;
                day.Actions = s.TodayActions; day.ActionsComplete = true; day.ActionsReadUtc = s.ReadUtc;
            }

            foreach (ClanWarDay day in s.Days)
            {
                if (!ctx.Continue) break;
                bool over = ended || day.Day < s.Day || day.Winner.Length > 0;
                bool need = !day.ActionsComplete || (over && !day.HasResult && (ended || day.Day != s.Day));
                if (!need) continue;
                Target link = Catalog.WarResults.Day(day.Day);
                if (link == null) continue;
                if (!Open(ctx, run, link, ScreenId.WarResults, ScreenId.WarDay, "the Day " + day.Day + " link")) break;   // the popup is not open: nothing more to read
                ReadDay(ctx, run, s, day);
                if (!Close(ctx, run, Catalog.WarDay.Close, ScreenId.WarDay, ScreenId.WarResults, "the Day " + day.Day + " X")) break;
            }

            s.OurDaysWon = s.Days.Count(d => d.WonByUs);
            s.TheirDaysWon = s.Days.Count(d => d.Winner.Length > 0 && !d.WonByUs);
            if (ctx.Input.LastFrame != null && Classify(ctx) == ScreenId.WarResults)
                Close(ctx, run, Catalog.WarResults.Close, ScreenId.WarResults, ScreenId.ClanWar, "the Days & Results X");
        }

        static ScreenId Classify(TaskContext ctx)
        {
            Frame f;
            return ctx.Input.Look(out f).Id;
        }

        void ReadDay(TaskContext ctx, Reading run, ClanWarSnapshot s, ClanWarDay day)
        {
            int? shownDay = null;
            WarDayInfo resultPage = null;
            bool complete;
            List<WarAction> rows = ScrollRows(ctx, run, ScreenId.WarDay, f =>
            {
                WarDayInfo d = Readers.ReadWarDay(f, ctx.Ocr);
                if (!shownDay.HasValue && d.Day.HasValue) shownDay = d.Day;
                // The Result line stays below the list while it scrolls: the first page whose line was read in full is kept (the first page alone
                // may have missed it).
                bool full = d.HasResult && d.ResultOurPoints.HasValue && d.ResultTheirPoints.HasValue;
                if (resultPage == null || (full && !(resultPage.ResultOurPoints.HasValue && resultPage.ResultTheirPoints.HasValue)) || (!resultPage.HasResult && d.HasResult)) resultPage = d;
                return d.Rows ?? new WarRowsRead();
            }, new[] { Catalog.WarDay.ListLeft, Catalog.WarDay.ListRight }, PopupDrag, null, out complete, "day " + day.Day + "'s objectives");
            if (shownDay.HasValue && shownDay.Value != day.Day)
            {
                run.Notes.Add("the popup showed day " + shownDay.Value + " instead of day " + day.Day + ": not used");
                return;
            }
            if (rows.Count > 0) { day.Actions = rows.Select(ToAction).ToList(); day.ActionsComplete = complete; day.ActionsReadUtc = s.ReadUtc; }
            if (resultPage != null && resultPage.HasResult && resultPage.ResultOurPoints.HasValue && resultPage.ResultTheirPoints.HasValue)
            {
                day.HasResult = true; day.ResultOurPoints = resultPage.ResultOurPoints.Value; day.ResultTheirPoints = resultPage.ResultTheirPoints.Value;
            }
            else if (resultPage != null && resultPage.HasResult) run.Notes.Add("day " + day.Day + "'s Result line could not be read");
        }

        /// <param name="afterWar">The war is over (its Final Result was read): a blue Collect button may be pressed (<see cref="TryCollect"/>). During a war it never is.</param>
        void ReadRewards(TaskContext ctx, Reading run, ClanWarSnapshot s, DateTime now, bool afterWar = false)
        {
            if (!Open(ctx, run, Catalog.ClanWar.Rewards, ScreenId.ClanWar, ScreenId.WarRewards, "Rewards")) return;
            Frame frame;
            WarRewardsInfo r = TaskHelpers.ReadUntil(ctx, f => Readers.ReadWarRewards(f, ctx.Ocr), x => x != null && x.Confidence >= 0.6, out frame, 3, 600);
            if (r != null && r.Confidence >= 0.5)
            {
                if (r.TotalPoints.HasValue) s.RewardsTotalPoints = r.TotalPoints.Value;
                s.Outlook = r.Outlook ?? "";
                s.Rewards = r.Rewards.Select(x => new ClanWarReward { Name = x.Name, Amount = x.Amount }).ToList();
                s.CollectReady = r.CollectReady;
                s.RewardsCollected = r.Collected;
                if (r.CollectIn.HasValue) s.CollectUtc = now + r.CollectIn.Value;
                if (afterWar && r.CollectReady && !r.Collected) TryCollect(ctx, run, s);
            }
            else run.Notes.Add("the Rewards popup could not be read");
            Close(ctx, run, Catalog.WarRewards.Close, ScreenId.WarRewards, ScreenId.ClanWar, "the Rewards X");
        }

        /// <summary>
        /// 0.3.14 (the owner, 2026-11-16: "Yes" to pressing Collect after a war). One verified tap on the blue Collect button, then the popup must show
        /// "Rewards collected!" where the button was. Never a second tap in the same round, at most <see cref="MaxCollectPresses"/> for one war, never while
        /// <see cref="ClanWarOptions.CollectRewards"/> is off. Anything but that popup after the tap is saved to diagnostics and nothing more is pressed on it.
        /// </summary>
        void TryCollect(TaskContext ctx, Reading run, ClanWarSnapshot s)
        {
            if (!ctx.Settings.ClanWar.CollectRewards) { s.CollectProblem = "collecting is off on the Clan war card"; return; }
            if (s.CollectPresses >= MaxCollectPresses)
            {
                s.CollectProblem = "Collect was pressed " + s.CollectPresses + " times for this war without the rewards showing as collected, so it is not pressed again";
                return;
            }
            if (!ctx.Continue) return;
            InputResult tap = ctx.Input.Tap(Catalog.WarRewards.Collect, ScreenId.WarRewards, Id);
            if (!tap.Ok) { s.CollectProblem = "Collect was not pressed: " + tap.Reason; return; }
            if (!tap.Sent) { s.CollectProblem = "a dry run: Collect was not pressed"; return; }
            s.CollectPresses++;

            Frame frame;
            WarRewardsInfo after = TaskHelpers.ReadUntil(ctx, f => Readers.ReadWarRewards(f, ctx.Ocr), x => x != null && x.Confidence >= 0.6 && x.Collected, out frame, CollectReads, CollectPauseMs);
            if (after != null && after.Collected)
            {
                s.RewardsCollected = true; s.CollectReady = false; s.CollectedByUs = true; s.CollectedUtc = ctx.Clock.UtcNow; s.CollectProblem = null;
                return;
            }
            run.CollectPressFailed = true;
            Classification c = frame == null ? null : new ScreenClassifier(ctx.Ocr).Classify(frame);
            if (c != null && c.Id == ScreenId.WarRewards)
            {
                s.CollectProblem = after != null && after.CollectReady ? "Collect was pressed, but the button is still blue" : "Collect was pressed, but 'Rewards collected!' was not seen";
                return;
            }
            string saved = TaskHelpers.SaveDiagnostic(ctx, frame, Id, "after war collect");
            s.CollectProblem = "after Collect the game showed " + (c == null ? "no picture" : c.Id == ScreenId.Unknown ? "a screen Anvil Aide does not know" : "the " + c.Id + " screen")
                + "; nothing more was pressed on it" + (saved != null ? " (saved to diagnostics)" : "");
        }

        // ================================================================ scrolling lists

        /// <summary>
        /// Reads a list page by page with slow drags (the War page: through the middle of the rows; a day popup: in the panel margin beside them), and merges the pages (a row seen twice, same name and points, counts once).
        /// Stops when a page shows nothing new, when a drag moves nothing, or after <see cref="MaxPages"/>. <paramref name="complete"/> says the end of the list was seen.
        /// </summary>
        List<WarAction> ScrollRows(TaskContext ctx, Reading run, ScreenId screen, Func<Frame, WarRowsRead> read, Corridor[] corridors, int drag, int? startY, out bool complete, string what)
        {
            var all = new List<WarAction>();
            complete = false;
            Frame f = ctx.Input.Capture();
            int pages = 0, corridor = 0;
            bool gap = false;   // some rows were skipped or a page was not read: the list can no longer be called complete
            while (true)
            {
                WarRowsRead page = read(f);
                int added = 0, seen = 0;
                foreach (WarAction row in page.Rows)
                {
                    if (all.Any(a => SameRow(a, row))) seen++; else { all.Add(row); added++; }
                }
                pages++;
                // The whole list is on the first page (war day 6: two rows and an Attack button): nothing to drag.
                if (pages == 1 && page.ListEnds) { complete = true; break; }
                // A page that showed no row at all was not read (a coin popup over the list, a slow frame); it is not the end of the list.
                if (pages > 1 && added == 0 && seen == 0) { run.Notes.Add(what + ": a page could not be read, so the list may be incomplete"); gap = true; break; }
                if (pages > 1 && added == 0) { complete = !gap; break; }
                if (pages > 1 && seen == 0 && added > 0) { run.Notes.Add(what + ": a drag jumped past some rows"); gap = true; drag = Math.Max(150, drag * 6 / 10); }
                if (pages >= MaxPages) { run.Notes.Add(what + ": stopped after " + MaxPages + " pages"); break; }
                if (!ctx.Continue) break;

                // Drag in the corridor. One that is refused, or that moves nothing on the first page, is followed by the next one (the popups have two margins).
                Frame g = null;
                bool dryRun = false, moved = false, refused = false;
                string reason = null;
                for (int c = corridor; c < corridors.Length && !moved; c++)
                {
                    InputResult d = ctx.Input.DragCorridor(corridors[c], -drag, DragMs, screen, Id, startY);
                    if (!d.Ok) { refused = true; reason = d.Reason; continue; }
                    if (!d.Sent) { dryRun = true; break; }   // dry run: nothing moves
                    corridor = c;
                    TaskHelpers.Pause(ctx, 700);
                    g = TaskHelpers.WaitStable(ctx, 2500, 300);
                    moved = TaskHelpers.Difference(f, g) >= 0.004;
                    if (!moved && pages > 1) break;   // after the first page, a drag that moves nothing is the end of the list
                }
                if (dryRun) break;
                if (!moved)
                {
                    if (refused && g == null) { run.Notes.Add(what + ": the list could not be scrolled (" + reason + ")"); break; }
                    // The end of the list, or a drag the game does not scroll from. A short first page is a whole list.
                    complete = (pages > 1 || all.Count < 8) && !gap;
                    if (!complete) run.Notes.Add(what + ": the list did not scroll, only the first " + all.Count + " rows were read");
                    break;
                }
                f = g;
            }
            return all;
        }

        static bool SameRow(WarAction a, WarAction b)
        {
            if (a.Points.HasValue && b.Points.HasValue && a.Points.Value != b.Points.Value) return false;
            if (a.Variable != b.Variable) return false;
            return Fuzzy.Whole(a.Name, b.Name) <= Math.Max(1, Math.Min(a.Name.Length, b.Name.Length) / 10);
        }

        // ================================================================ text

        static string Summary(ClanWarSnapshot s, List<string> notes)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("War day ").Append(s.Day).Append(": ").Append(Num(s.Ours.Score)).Append(" vs ").Append(Num(s.Theirs.Score));
            if (s.Days.Count > 0) sb.Append(", ").Append(s.OurDaysWon).Append(" : ").Append(s.TheirDaysWon).Append(" in days");
            if (s.Outlook.Length > 0) sb.Append(" (").Append(s.Outlook).Append(")");
            sb.Append(". ").Append(s.TodayActions.Count).Append(" of today's actions read, ").Append(s.TodayComplete ? "the list was complete" : "the list may not be complete");
            int future = s.Days.Count(d => d.Actions.Count > 0);
            if (s.Days.Count > 0) sb.Append(", ").Append(future).Append(" of ").Append(s.Days.Count).Append(" days' objectives known");
            sb.Append(".");
            if (notes.Count > 0) sb.Append(" ").Append(string.Join("; ", notes.Take(3))).Append(".");
            return sb.ToString();
        }

        /// <summary>"The war is over: [HOLD] won 13 : 0 against [ASHEN] (+5 tier points), 6 : 0 in days. The rewards were collected. The next war begins in 13h 0m."</summary>
        static string EndedSummary(ClanWarSnapshot s, List<string> notes, DateTime now)
        {
            var sb = new System.Text.StringBuilder("The war is over: ");
            string ours = Clan(s.Ours), theirs = Clan(s.Theirs);
            string score = s.FinalOurs >= 0 && s.FinalTheirs >= 0 ? " " + s.FinalOurs + " : " + s.FinalTheirs : "";
            if (s.WonByUs == true) sb.Append(ours).Append(" won").Append(score).Append(" against ").Append(theirs);
            else if (s.WonByUs == false) sb.Append(theirs).Append(" won").Append(score).Append(" against ").Append(ours);
            else sb.Append(ours).Append(" vs ").Append(theirs).Append(score.Length > 0 ? "," + score : "").Append(" (the winner was not read)");
            if (s.TierPoints.HasValue) sb.Append(" (").Append(s.TierPoints.Value >= 0 ? "+" : "").Append(s.TierPoints.Value).Append(" tier points)");
            if (s.Days.Count > 0) sb.Append(", ").Append(s.OurDaysWon).Append(" : ").Append(s.TheirDaysWon).Append(" in days");
            sb.Append(".");
            if (s.RewardsCollected && s.CollectedByUs && s.CollectedUtc.HasValue && s.CollectedUtc.Value >= s.ReadUtc)
            {
                sb.Append(" Anvil Aide collected the rewards");
                if (s.Rewards.Count > 0) sb.Append(": ").Append(string.Join(", ", s.Rewards.Select(x => x.Amount.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture) + " " + x.Name)));
                sb.Append(".");
            }
            else if (s.RewardsCollected) sb.Append(s.CollectedByUs ? " Anvil Aide collected the rewards." : " The rewards were collected.");
            else if (s.CollectReady) sb.Append(" The rewards wait to be collected").Append(string.IsNullOrEmpty(s.CollectProblem) ? "" : ": " + s.CollectProblem).Append(".");
            if (s.NextWarUtc.HasValue) sb.Append(" The next war begins in ").Append(TaskHelpers.Duration(s.NextWarUtc.Value - now)).Append(".");
            if (notes.Count > 0) sb.Append(" ").Append(string.Join("; ", notes.Take(3))).Append(".");
            return sb.ToString();
        }

        static string Clan(ClanWarClan c)
        {
            if (c == null) return "?";
            if (!string.IsNullOrEmpty(c.Tag)) return "[" + c.Tag + "]";
            return string.IsNullOrEmpty(c.Name) ? "?" : c.Name;
        }

        static string Num(double v) { return v.ToString("#,##0", CultureInfo.InvariantCulture); }
    }
}
