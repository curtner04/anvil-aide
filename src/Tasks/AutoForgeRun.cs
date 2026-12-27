using System;
using System.Collections.Generic;
using System.Globalization;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>What one <see cref="AutoForgeRun"/> may do and when it ends.</summary>
    public sealed class AutoForgeSpec
    {
        /// <summary>The task name handed to SafeInput for every tap ("forge" or "forgeUpgrade").</summary>
        public string Owner;
        /// <summary>Hammers that stay unspent.</summary>
        public int ReserveHammers;
        /// <summary>Hammers this call may use at most (int.MaxValue: only the reserve and the time limit end it).</summary>
        public int MaxHammers = int.MaxValue;
        /// <summary>Stop when the crown balance (its low end) reaches this; null: no crown goal.</summary>
        public double? StopAtCrowns;
        /// <summary>The longest this call watches runs.</summary>
        public TimeSpan MaxTime = TimeSpan.FromMinutes(20);
        /// <summary>How many times a run the game ended by itself (a target was found with "Continue" unchecked) is started again.</summary>
        public int MaxRestarts = 3;
        /// <summary>Why the run is wanted, for the log ("Auto forge gear", "the forge upgrade needs crowns").</summary>
        public string Purpose = "Auto forge gear";
    }

    /// <summary>What an <see cref="AutoForgeRun"/> did. Exactly one of <see cref="Failure"/>, <see cref="Unavailable"/>, <see cref="AlreadyRunning"/>, <see cref="NotStarted"/>,
    /// <see cref="DryRun"/> or a normal end (<see cref="Started"/>) is set.</summary>
    public sealed class AutoForgeResult
    {
        /// <summary>The run was started (at least one Start tap was sent).</summary>
        public bool Started;
        /// <summary>The Auto button or the guard cannot be used: nothing was tapped, the caller may use another way (the anvil).</summary>
        public bool Unavailable;
        /// <summary>The game's own Auto Forge was already running when the call began: nothing was tapped.</summary>
        public bool AlreadyRunning;
        /// <summary>Nothing was started on purpose (hammers at the reserve, a count that cannot be read, ...); <see cref="WhyNot"/> says why.</summary>
        public bool NotStarted;
        public bool WaitForCard;
        public bool DryRun;
        public string WhyNot;
        /// <summary>The outcome that ends the task (a refusal, an unknown screen, a popup left for you, a run that could not be stopped).</summary>
        public TaskOutcome Failure;
        /// <summary>A forged-item popup was left on screen for you (it comes with <see cref="Failure"/> = null; the task ends its round).</summary>
        public bool PopupLeft;

        /// <summary>Why the last run ended ("the crown goal was reached", "the hammer reserve was reached", ...).</summary>
        public string StopReason;
        public bool GoalReached, ReserveReached, LimitReached, TimeUp, Stopped, Unreadable;
        /// <summary>The pass ended (or did not start) only because the hammer count on Home could not be read: a passing hiccup (a slow capture, a coin over the
        /// count), not a limit. The caller may look again soon instead of waiting (live 2026-12-11 20:57: one unread count after a stack sort parked the forge upgrade 20 minutes).</summary>
        public bool HammersUnread;
        public int Runs;
        public double? HammersBefore, HammersAfter, CrownsBefore, CrownsAfter;
        /// <summary>Hammers used (the count before the first Start minus the count after the last stop; the last reading that could be trusted).</summary>
        public int HammersUsed;
        /// <summary>The count after the last stop could not be read, so <see cref="HammersUsed"/> and <see cref="HammersAfter"/> come from the projection (at most this many used, at least this many left).</summary>
        public bool HammersEstimated;
        /// <summary>The run was meant to stop, but Home (the blue Auto button) was never seen again: the game's Auto Forge may still be running.</summary>
        public bool StopUnverified;
        /// <summary>The game closed in the middle of the run (BlueStacks showed its launcher): the run ended with it. <see cref="Failure"/> carries the outcome (no Attention: the engine reopens the game).</summary>
        public bool GameClosed;
        /// <summary>Popups (kept target items) decided during and after the runs, from the popup session.</summary>
        public int KeptDecided, KeptEquipped, KeptSold;

        public string Describe()
        {
            var inv = CultureInfo.InvariantCulture;
            var parts = new List<string>();
            // The hammer count is read from the screen; when the last count could not be read, the numbers come from a projection and say so.
            parts.Add("the game's Auto Forge ran " + Runs + (Runs == 1 ? " time" : " times") + " and used " + (HammersEstimated ? "up to about " : "about ") + HammersUsed.ToString("N0", inv) + " hammers"
                + (HammersAfter.HasValue ? " (" + (HammersEstimated ? "at least " : "") + HammersAfter.Value.ToString("N0", inv) + " left)" : ""));
            if (CrownsBefore.HasValue && CrownsAfter.HasValue) parts.Add("crowns " + BattleSupport.Amount(CrownsBefore.Value) + " to " + BattleSupport.Amount(CrownsAfter.Value));
            // Sales are not seen: the game forges one item per hammer and sells every one that is not a kept target, so the count is derived and said so.
            int sold = Math.Max(0, HammersUsed - KeptDecided);
            parts.Add("that is " + (HammersEstimated ? "up to about " : "about ") + sold.ToString("N0", inv) + " items forged and sold by the game (one per hammer)" + (KeptDecided > 0 ? ", and " + KeptDecided + " kept (equipped " + KeptEquipped + ", sold " + KeptSold + ")" : ""));
            return char.ToUpperInvariant(parts[0][0]) + parts[0].Substring(1) + "; " + string.Join("; ", parts.GetRange(1, parts.Count - 1)) + (StopReason == null ? "." : StopUnverified ? ". It was meant to stop because " + StopReason + ", but the stop was not seen." : ". Stopped because " + StopReason + ".");
        }
    }

    /// <summary>One run, as appended to the "autoforge" history.</summary>
    public sealed class AutoForgeRecord
    {
        public DateTime Utc;
        public string Purpose, StopReason;
        public int Runs, HammersUsed, KeptDecided, KeptEquipped, KeptSold, SoldByGame;
        public double? HammersBefore, HammersAfter, CrownsBefore, CrownsAfter;
    }

    /// <summary>
    /// The game's own Auto Forge as one safe, bounded step (the owner, 2026-11-11: "Auto forge gear should use the auto button"; the forge upgrade forges "until the
    /// player has enough gold to start an upgrade"). Shared by <see cref="ForgeTask"/> (Auto forge gear) and <see cref="ForgeUpgradeTask"/> (crowns for an upgrade).
    /// <para>From Home: tap the blue Auto button (Home.AutoForge, verified blue), read the Auto Forge popup, press Start (AutoForge.Start, guard "auto-forge") WITHOUT
    /// touching the player's own Keep / Filter / hammers-at-once / Continue settings, then watch the run: the screen reads <see cref="ScreenId.AutoRunning"/> while the
    /// game forges (the blue button is a spinning icon), the crown balance in the top bar and the hammer count under the anvil are read (a hammer reading that is higher
    /// than before, or falls faster than anything plausible, is not believed; crown coins can cover the count at times), and the run is stopped with the verified spinning
    /// icon (Home.AutoForgeStop) when the crown goal is reached, the hammers get near the reserve, the run's hammer limit or the time limit is reached, or Stop is pressed.
    /// Forged-item popups (kept targets) are decided by the popup session of <see cref="ForgeTask"/> (green equips and sells the replaced item, the rest per
    /// <see cref="GearPolicy"/>). A popup that appears while the run goes is decided, then the watch goes on; a run the game ended by itself is started again only while
    /// the goal is not reached and hammers are left. An unknown screen is never tapped; a known screen the run does not expect ends the work (with no tap), an unknown one that lasts ends in a loud report.</para>
    /// </summary>
    public sealed class AutoForgeRun
    {
        public const int PollMs = 700;
        /// <summary>
        /// No whole hammer reading for this long ends the run. During a run the count is hidden for stretches (crown coins, flying item cards, "Free!"; live
        /// 2026-11-11: at most 4 to 5 seconds at a time), and the projection (see <see cref="Projected"/>) keeps the reserve safe meanwhile. This limit is
        /// about ten times the longest hidden stretch seen: when nothing has been read for that long, the rate the projection relies on is no longer
        /// checked against anything (the game may have changed state), so the run is stopped.
        /// </summary>
        public static readonly TimeSpan HammersBlindLimit = TimeSpan.FromSeconds(45);
        /// <summary>The hammers the game uses at once when the popup's number cannot be read (the largest choice).</summary>
        public const int DefaultBatch = 18;
        /// <summary>The fastest spending ever assumed (hammers a second): nothing the game does is faster, and a reading that falls faster is a digit slip.</summary>
        public const double MaxRate = 60;
        /// <summary>The padding of the observed spending rate (observed about 7.4 a second at 18 at once).</summary>
        public const double RatePad = 1.5;
        /// <summary>The floor of the assumed rate: one batch every this many seconds (12 a second at 18 at once, 1.6 times what was seen).</summary>
        public const double FloorBatchSeconds = 1.5;
        /// <summary>A rate is measured between two readings at least this many seconds apart (the game spends a whole batch at a time).</summary>
        const double RateWindowSeconds = 4;
        /// <summary>Seconds of spending (at the assumed rate) kept between the projection and a limit: the stop tap is on its way while the game forges on.</summary>
        public const double StopLeadSeconds = 6;
        /// <summary>The stop is tried again this often while the spinning icon is still there.</summary>
        static readonly TimeSpan StopRetry = TimeSpan.FromSeconds(3.5);
        /// <summary>Once decided, the stop is kept up this long before it is reported as not working.</summary>
        public static readonly TimeSpan StopGiveUp = TimeSpan.FromSeconds(60);
        /// <summary>After Home is back, forged-item popups of kept targets may still follow: look this long before calling the run over.</summary>
        static readonly TimeSpan QueueGrace = TimeSpan.FromSeconds(2.1);

        // Test seams: the real readers by default.
        public Func<Frame, IOcr, HammerInfo> HammerReader = Readers.Hammers;
        /// <summary>The reader for frames DURING a run (the count is often covered then); null: <see cref="HammerReader"/>.</summary>
        public Func<Frame, IOcr, HammerInfo> RunHammerReader = Readers.HammersWhileForging;
        public Func<Frame, IOcr, CrownsInfo> CrownReader = Readers.HomeCrowns;
        public Func<Frame, IOcr, AutoForgeInfo> PopupReader = Readers.AutoForge;

        internal sealed class Watch
        {
            public double StartHammers;
            /// <summary>The believed hammer count: the last plausible whole reading (never above the one before, never above the truth as far as a reading can tell).</summary>
            public double Believed;
            /// <summary>When <see cref="Believed"/> was read.</summary>
            public DateTime HammersAt, RunStart;
            public double? CrownsLow, CrownsNow;
            public int GoalHits;
            public int Batch = DefaultBatch;
            public double UsedBefore;     // hammers used by earlier runs of this call
            /// <summary>The fastest spending seen between two readings (hammers a second); only ever rises.</summary>
            public double RateSeen;
            /// <summary>The readings so far (the start counts as one), for measuring the rate.</summary>
            public readonly List<KeyValuePair<DateTime, double>> Readings = new List<KeyValuePair<DateTime, double>>();
            /// <summary>Plausible whole readings taken during this run.</summary>
            public int ReadCount;
            /// <summary>Start was tapped, but the game stayed on Home with its stack of kept items showing: it does not forge while that stack is full.</summary>
            public bool StackRefused;
        }

        /// <summary>How often one call sorts a stack the game refused to forge past and taps Start again before it gives up.</summary>
        internal const int MaxStackRetries = 2;

        /// <summary>
        /// An UPPER bound of the spending rate (hammers a second): the fastest rate seen between two readings, padded by <see cref="RatePad"/>, never below one
        /// batch every <see cref="FloorBatchSeconds"/> seconds, never above <see cref="MaxRate"/>.
        /// </summary>
        internal static double RateUpper(Watch w)
        {
            double floor = w.Batch / FloorBatchSeconds;
            return Math.Min(MaxRate, Math.Max(floor, RatePad * w.RateSeen));
        }

        /// <summary>
        /// The projected hammer count: the believed count minus the most the game can have spent since it was read. A lower bound of the truth for as long as the
        /// game spends no faster than <see cref="RateUpper"/>; it is what the reserve and the run's limit are judged on.
        /// </summary>
        internal static double Projected(Watch w, DateTime now)
        {
            return w.Believed - RateUpper(w) * Math.Max(0, (now - w.HammersAt).TotalSeconds);
        }

        /// <summary>The distance kept between the projection and a limit: the batch the game is in the middle of plus the spending while the stop is on its way.</summary>
        internal static double StopMargin(Watch w)
        {
            return w.Batch + Math.Ceiling(RateUpper(w) * StopLeadSeconds);
        }

        enum Watched { Stopped, EndedByGame, Failed, PopupLeft, GameClosed }

        internal AutoForgeResult Execute(TaskContext ctx, AutoForgeSpec spec, ForgeTask popups, ForgeTask.RunState st)
        {
            var res = new AutoForgeResult();
            int keptBefore = st.Handled, equippedBefore = st.EquippedCount, soldBefore = st.Sold;
            try { Go(ctx, spec, popups, st, res); }
            finally
            {
                res.KeptDecided = st.Handled - keptBefore; res.KeptEquipped = st.EquippedCount - equippedBefore; res.KeptSold = st.Sold - soldBefore;
                if (res.Started) Record(ctx, spec, res);
            }
            return res;
        }

        void Go(TaskContext ctx, AutoForgeSpec spec, ForgeTask popups, ForgeTask.RunState st, AutoForgeResult res)
        {
            if (!ctx.Input.IsGuardEnabled(ForgeTask.StartGuard)) { res.Unavailable = true; res.WhyNot = "the '" + ForgeTask.StartGuard + "' safety guard is off"; return; }
            Frame home;
            Classification c = BattleSupport.Look(ctx, out home);
            if (BattleSupport.Trusted(c, ScreenId.AutoRunning))
            {
                // A run that Anvil Aide started and the game's crash interrupted shows the spinner again once the game is back: that one is stopped (verified stop).
                // Any other running forge is not Anvil Aide's to touch.
                if (!OwnInterruptedRun(ctx, c)) { res.AlreadyRunning = true; res.WhyNot = "the game's Auto Forge is already running"; return; }
                if (!StopInterruptedRun(ctx, spec.Owner, popups, st, res)) return;
                c = BattleSupport.Look(ctx, out home);
            }
            else OwnInterruptedRun(ctx, c);   // Home: the interrupted run did not resume, so nothing is left to stop
            // ---- forged items wait on the anvil (one the game kept after a crash, or the stack of kept targets an earlier run left): each is opened with one verified
            // tap and decided by the usual logic, until the anvil and its hammer count show again
            if (!SortWaitingItems(ctx, popups, st, res, false, ref home, ref c)) return;
            if (BattleSupport.Trusted(c, ScreenId.AutoRunning)) { res.AlreadyRunning = true; res.WhyNot = "the game's Auto Forge is already running"; return; }
            if (!BattleSupport.Trusted(c, ScreenId.Home)) { res.Unavailable = true; res.WhyNot = "the game is not on Home (" + c.Id + ")"; return; }

            double? hammers = ReadHammers(ctx, home);
            if (!hammers.HasValue)
            {
                res.NotStarted = true;
                res.WhyNot = c.ItemWaiting ? "a forged item is waiting on the anvil, so the hammer count is hidden (and hammers that cannot be counted are not spent)" : "the hammer count could not be read, and hammers that cannot be counted are not spent";
                res.HammersUnread = !c.ItemWaiting;
                return;
            }
            double? crowns = ReadCrowns(ctx, home);
            if (spec.StopAtCrowns.HasValue && !crowns.HasValue) { res.NotStarted = true; res.WhyNot = "the crown balance in the top bar could not be read, so a crown goal cannot be watched"; return; }
            res.HammersBefore = hammers; res.CrownsBefore = crowns;
            res.HammersAfter = hammers; res.CrownsAfter = crowns;
            // the crowns already cover the goal: no hammer is spent for it
            if (spec.StopAtCrowns.HasValue && crowns.Value >= spec.StopAtCrowns.Value) { res.GoalReached = true; res.StopReason = "the crowns already cover the goal"; return; }

            DateTime began = ctx.Clock.UtcNow;
            // The highest the count can be now: the last whole reading that was believed, and when. A count read on Home later is checked against it.
            double ceiling = hammers.Value; DateTime ceilingAt = began;
            double usedSoFar = 0;
            int stackRetries = 0;
            for (int run = 0; ; run++)
            {
                // A stack sorted before the first Start may have changed the worn gear.
                // Once started, keep the existing in-run queue and cumulative hammer budget.
                if (!res.Started && st.EquippedAny)
                {
                    res.WhyNot = res.StopReason = "My stats must read the newly equipped gear";
                    res.WaitForCard = true;
                    res.NotStarted = true;
                    return;
                }
                var w = new Watch { StartHammers = hammers.Value, UsedBefore = usedSoFar };
                Frame frame; Classification seen;
                // ---- from Home: Auto button, popup, Start
                if (!StartRun(ctx, spec, w, hammers.Value, res, out frame, out seen))
                {
                    if (!w.StackRefused) return;
                    // the game would not forge with its stack of kept items full: the stack is sorted (each item decided as usual) and Start is tapped again
                    if (++stackRetries > MaxStackRetries)
                    {
                        string why = "the game still did not forge after its stack of kept items was sorted " + MaxStackRetries + " times";
                        if (res.Runs > 0) res.StopReason = why; else { res.NotStarted = true; res.WhyNot = why; }
                        return;
                    }
                    ctx.Info("The game did not start its Auto Forge: its stack of kept items is full. Sorting the stack, then starting again.");
                    Frame sh; Classification sc = BattleSupport.Look(ctx, out sh);
                    if (!SortWaitingItems(ctx, popups, st, res, res.Runs > 0, ref sh, ref sc)) return;
                    if (!BattleSupport.Trusted(sc, ScreenId.Home) || sc.ItemWaiting)
                    {
                        string why = "the game is not back on Home with its anvil showing after the stack was sorted (" + sc.Id + ")";
                        if (res.Runs > 0) res.StopReason = why; else { res.NotStarted = true; res.WhyNot = why; }
                        return;
                    }
                    // The count after the sort is checked like the one after a run (live 2026-12-11 20:54/20:55: 11,798 then "12,512" (up) then "2,313" (a lost leading 1)
                    // were taken as they were). A reading that is not believable is read again; if it stays so, the last believed figure (a lower bound) is kept.
                    bool unbelievable;
                    double? h3 = ReadHammersNear(ctx, sh, ceiling, ceilingAt, out unbelievable);
                    if (!h3.HasValue && !unbelievable)
                    {
                        const string why = "the hammer count could not be read after the stack was sorted, and hammers that cannot be counted are not spent";
                        res.HammersUnread = true;
                        if (res.Runs > 0) res.StopReason = why; else { res.NotStarted = true; res.WhyNot = why; }
                        return;
                    }
                    if (h3.HasValue) { ceiling = h3.Value; ceilingAt = ctx.Clock.UtcNow; }
                    else
                    {
                        ctx.Info("The hammer count read after the stack was sorted is not believable (it rose, or fell faster than the game forges); going on with at least " + hammers.Value.ToString("N0", CultureInfo.InvariantCulture) + ".");
                        h3 = hammers; res.HammersEstimated = true;
                    }
                    hammers = h3; res.HammersAfter = h3;
                    if (res.HammersBefore.HasValue) res.HammersUsed = (int)Math.Max(0, res.HammersBefore.Value - h3.Value);
                    double? c3 = ReadCrowns(ctx, sh);
                    if (c3.HasValue) { crowns = c3; res.CrownsAfter = c3; }
                    if (spec.StopAtCrowns.HasValue && crowns.HasValue && crowns.Value >= spec.StopAtCrowns.Value) { res.GoalReached = true; res.StopReason = "the crown goal was reached"; return; }
                    if (hammers.Value - spec.ReserveHammers <= 2 * DefaultBatch) { res.ReserveReached = true; res.StopReason = "the hammers are at the reserve"; return; }
                    run--;
                    continue;
                }
                // the run started: the next full stack is a new one (live 2026-11-27 20:14: the game fills its stack of 18 every 1.5 min or so, and a pass stopped
                // "after its stack of kept items was sorted 2 times" although each sort let the game forge again); only refusals in a row count
                stackRetries = 0;
                // the first batch is spent at once: the believed count starts one batch below the count on Home
                w.RunStart = ctx.Clock.UtcNow; w.Believed = hammers.Value - w.Batch; w.HammersAt = w.RunStart; w.CrownsLow = crowns;
                w.Readings.Add(new KeyValuePair<DateTime, double>(w.RunStart, hammers.Value));

                // ---- the run: watch it, stop it
                Watched end = WatchAndStop(ctx, spec, w, popups, st, res, began, frame, seen);
                // ---- the numbers for the report: the count on Home after the stop when it is believable, else the projection (what is left AT LEAST)
                double secs = Math.Max(0, (ctx.Clock.UtcNow - w.HammersAt).TotalSeconds);
                double last = Math.Max(0, Projected(w, ctx.Clock.UtcNow));
                double? h2 = null, c2 = null;
                bool closed = end == Watched.GameClosed;
                bool sortEnded = false;
                if (end == Watched.Stopped || end == Watched.EndedByGame)
                {
                    // The kept targets of a run with "Continue forging when target equipment is found" wait on the anvil as a stack (live 2026-11-19) and hide the
                    // hammer count: they are sorted through first (the owner: "when it finds up to X amount of pieces it will stop, at which time you can sort through them").
                    Frame after; Classification ac = BattleSupport.Look(ctx, out after);
                    sortEnded = !SortWaitingItems(ctx, popups, st, res, true, ref after, ref ac);
                    h2 = ReadHammers(ctx, after, 2); c2 = ReadCrowns(ctx, after, 2);
                }
                // the count on Home is believed when it is not above the last believed one and does not fall faster than anything the game does
                if (closed) { last = Math.Max(0, w.Believed); res.HammersEstimated = true; }   // the launcher shows no count: the last whole reading is the best figure there is
                else if (h2.HasValue && h2.Value <= w.Believed && w.Believed - h2.Value <= MaxRate * secs + 300) { last = h2.Value; res.HammersEstimated = false; ceiling = h2.Value; ceilingAt = ctx.Clock.UtcNow; }
                else { res.HammersEstimated = true; ceiling = w.Believed + w.Batch; ceilingAt = w.HammersAt; }
                usedSoFar += Math.Max(0, w.StartHammers - last);
                hammers = last; res.HammersAfter = last;
                if (c2.HasValue && (!crowns.HasValue || c2.Value >= crowns.Value * 0.5)) crowns = c2; else if (w.CrownsLow.HasValue) crowns = w.CrownsLow;
                res.CrownsAfter = crowns;
                res.HammersUsed = (int)Math.Max(0, res.HammersBefore.Value - last);
                if (closed)
                {
                    // The game crashed or was closed: the run is over with it. Not an Attention (the forge is not running any more, nothing spends hammers); the engine
                    // reopens the game (it sees the launcher), and a kept item the game left on the anvil is opened by the next Auto forge gear round.
                    res.GameClosed = true; res.StopReason = "the game closed";
                    res.Failure = GameClosedOutcome(ctx, "The game closed during the Auto Forge run (about " + res.HammersUsed.ToString("N0", CultureInfo.InvariantCulture) + " hammers used); the run ended with it.");
                    return;
                }
                if (end == Watched.Failed || end == Watched.PopupLeft || sortEnded) return;

                // ---- the goal / the limits decide whether a run the game ended by itself is started again
                if (end == Watched.Stopped) return;
                if (!ctx.Continue) { res.StopReason = "Stop was pressed or the task was switched off"; res.Stopped = true; return; }
                if (spec.StopAtCrowns.HasValue && crowns.HasValue && crowns.Value >= spec.StopAtCrowns.Value) { res.GoalReached = true; res.StopReason = "the crown goal was reached"; return; }
                if (res.HammersUsed >= spec.MaxHammers) { res.LimitReached = true; res.StopReason = "the run's hammer limit was reached"; return; }
                if (hammers.Value - spec.ReserveHammers <= 2 * DefaultBatch) { res.ReserveReached = true; res.StopReason = "the hammers are at the reserve"; return; }
                if (ctx.Clock.UtcNow - began >= spec.MaxTime) { res.TimeUp = true; res.StopReason = "the time limit was reached"; return; }
                if (run >= spec.MaxRestarts) { res.StopReason = "the game ended its run " + (run + 1) + " times (it stops at a kept item when 'Continue forging' is off in the game, or when its stack of kept items is full)"; return; }
                ctx.Info("The game ended its Auto Forge run by itself; starting it again.");
            }
        }

        /// <summary>
        /// Opens every forged item that waits on the anvil, one verified tap each (Home.WaitingItem), and has each popup decided by the usual logic
        /// (<see cref="ForgeTask.OpenWaitingItem"/>), until Home shows the anvil again. One item: the one the game kept when it closed during a run (live 2026-11-11).
        /// A stack: the kept targets of a run with "Continue forging when target equipment is found" (live 2026-11-19, research\live-w19\anvil-stack), each tap opens
        /// one of them. <paramref name="home"/> and <paramref name="c"/> are the latest look. True: nothing waits any more, go on. False: the call ends here and
        /// <paramref name="res"/> says why (before a run, <paramref name="afterRun"/> false: not started; after one: the stop reason).
        /// </summary>
        /// <summary>Looks (PollMs apart, plus the capture time) the stack must stay without a popup after a decision before it is tapped.</summary>
        internal const int StackSettleLooks = 4;

        /// <summary>
        /// Looks (PollMs apart) the anvil is watched for the stack of kept items right after a run ends, before it counts as clear. Live 2026-12-02 13:11:54: the forge
        /// upgrade stopped its last run on the crown goal, the first look after the stop showed no card yet, the stack came a moment later, and it was left on the
        /// anvil (the upgrade then ran for 4 days, so nothing opened it). Ends at once when a card or a popup is seen.
        /// </summary>
        internal const int AfterRunStackLooks = 5;

        internal bool SortWaitingItems(TaskContext ctx, ForgeTask popups, ForgeTask.RunState st, AutoForgeResult res, bool afterRun, ref Frame home, ref Classification c)
        {
            int opened = 0;
            bool settled = false;
            int stackLooks = 0;
            if (afterRun)
                for (int k = 0; k < AfterRunStackLooks && BattleSupport.Trusted(c, ScreenId.Home) && !c.ItemWaiting; k++)
                {
                    ctx.Sleep(PollMs);
                    c = BattleSupport.Look(ctx, out home);
                }
            while (true)
            {
                // After a Sell the game shows the stack for a moment and then opens its next item BY ITSELF (live 2026-11-19 14:19, research\live-w19\anvil-stack\
                // w19-stack-next-popup-*.png): that popup is decided where it is, no tap on the stack. A popup already open when the call starts is the same case.
                bool popupOpen = BattleSupport.Trusted(c, ScreenId.ForgedItem);
                if (!popupOpen && !(BattleSupport.Trusted(c, ScreenId.Home) && c.ItemWaiting))
                {
                    // after an item was opened the next card of a stack may still be on its way: one more look a moment later before the anvil counts as clear
                    if (opened == 0 || settled) break;
                    settled = true;
                    ctx.Sleep(PollMs);
                    c = BattleSupport.Look(ctx, out home);
                    continue;
                }
                settled = false;
                // The stack seen right after a decision may be the moment before the game opens the next item by itself: a tap on the stack then would land on
                // the popup (the card's tap point is inside its Sell button). The stack is tapped only once it has stayed, popup-free, for StackSettleLooks looks.
                if (!popupOpen && opened > 0 && stackLooks < StackSettleLooks)
                {
                    stackLooks++;
                    ctx.Sleep(PollMs);
                    c = BattleSupport.Look(ctx, out home);
                    continue;
                }
                stackLooks = 0;
                string why = null;
                if (opened >= ForgeTask.MaxWaitingItems) why = opened + " forged items waiting on the anvil were opened and more are still there";
                else
                {
                    string cannot = popups.WaitingItemBlocked(ctx, st);
                    if (cannot != null) why = "a forged item is waiting on the anvil, and " + cannot;
                }
                if (why != null)
                {
                    if (afterRun) res.StopReason = res.StopReason == null ? why : res.StopReason + "; then " + why; else { res.NotStarted = true; res.WhyNot = why; }
                    return false;
                }
                TaskOutcome failure;
                ForgeTask.StepEnd end;
                if (popupOpen)
                {
                    ctx.Info(opened > 0 ? "The game opened the next forged item of the stack by itself; deciding it." : "A forged item is open on screen; deciding it first.");
                    end = popups.HandlePopups(ctx, st, home, out failure);
                }
                else end = popups.OpenWaitingItem(ctx, st, out failure);
                opened++;
                if (end == ForgeTask.StepEnd.Failed) { res.Failure = failure; return false; }
                if (end == ForgeTask.StepEnd.DryRun)
                {
                    if (afterRun) Left(res, end);
                    else { res.DryRun = true; res.WhyNot = "Dry run: the tap on the item waiting on the anvil was recorded but not sent, so nothing more is done."; }
                    return false;
                }
                if (end == ForgeTask.StepEnd.Left)
                {
                    Left(res, end);
                    if (!afterRun) { res.NotStarted = true; res.WhyNot = "a forged item is waiting for you"; }
                    return false;
                }
                c = BattleSupport.Look(ctx, out home);
            }
            if (opened > 1) ctx.Info("Sorted through " + opened + " forged items that waited on the anvil.");
            return true;
        }

        // ================================================================ start

        /// <summary>Taps Auto, reads the popup, presses Start and waits for the running screen. False: the call ends (res says how).</summary>
        bool StartRun(TaskContext ctx, AutoForgeSpec spec, Watch w, double hammers, AutoForgeResult res, out Frame frame, out Classification seen)
        {
            frame = null; seen = null;
            InputResult tap = ctx.Input.Tap(Catalog.Home.AutoForge, ScreenId.Home, spec.Owner);
            if (!tap.Ok)
            {
                // The Auto button is not there (an older game, a popup sliding in, no blue face): the caller may use the anvil. Anything else is a refusal.
                if (tap.Refusal == Refusal.VerifierFailed) { res.Unavailable = true; res.WhyNot = "the Auto button was not verified (" + tap.Reason + ")"; return false; }
                res.Failure = TaskOutcome.Refused(tap, "The Auto button was not tapped: " + tap.Reason + ".");
                return false;
            }
            if (!tap.Sent) { res.DryRun = true; res.WhyNot = "Dry run: the Auto button tap was recorded but not sent, so nothing more is done."; return false; }

            WaitResult opened = ctx.Input.WaitFor(new[] { ScreenId.AutoForge }, BattleSupport.OpenTimeout);
            if (!opened.Matched) { res.Failure = Trouble(ctx, "Auto Forge popup", opened.Last, opened.Frame); return false; }

            // the popup: the batch size is read, never changed
            AutoForgeInfo info = null;
            Frame popup = opened.Frame;
            for (int i = 0; i < 3; i++)
            {
                info = PopupReader(popup, ctx.Ocr);
                if (info != null && info.HammersAtOnce.HasValue) break;
                if (i == 2) break;
                ctx.Sleep(300);
                popup = ctx.Input.Capture();
            }
            w.Batch = info != null && info.HammersAtOnce.HasValue && info.HammersAtOnce.Value > 0 ? info.HammersAtOnce.Value : DefaultBatch;
            string refuse = null; bool fallback = false;
            if (hammers - spec.ReserveHammers <= 2 * w.Batch)
                { res.ReserveReached = true; refuse = "the hammers (" + hammers.ToString("N0", CultureInfo.InvariantCulture) + ") are not more than the reserve (" + spec.ReserveHammers.ToString("N0", CultureInfo.InvariantCulture) + ") plus two batches of " + w.Batch; }
            else if (spec.MaxHammers < w.Batch)
            {
                refuse = "the run's hammer limit (" + spec.MaxHammers + ") is below the " + w.Batch + " hammers the game uses at once";
                fallback = true;
            }
            if (refuse != null)
            {
                InputResult close = ctx.Input.Tap(Catalog.AutoForge.Close, ScreenId.AutoForge, spec.Owner);
                if (!close.Ok) { res.Failure = TaskOutcome.Refused(close, "The Auto Forge popup was not closed: " + close.Reason + "."); return false; }
                if (close.Sent)
                {
                    WaitResult back = ctx.Input.WaitFor(new[] { ScreenId.Home }, BattleSupport.OpenTimeout);
                    if (!back.Matched) { res.Failure = Trouble(ctx, "Home after the Auto Forge popup", back.Last, back.Frame); return false; }
                }
                res.WhyNot = refuse;
                if (fallback) res.Unavailable = true; else res.NotStarted = true;
                return false;
            }

            InputResult start = ctx.Input.Tap(Catalog.AutoForge.Start, ScreenId.AutoForge, spec.Owner);
            if (!start.Ok)
            {
                ctx.Input.Tap(Catalog.AutoForge.Close, ScreenId.AutoForge, spec.Owner);   // best effort: leave the popup
                res.Failure = TaskOutcome.Refused(start, "Start was not tapped: " + start.Reason + ".");
                return false;
            }
            if (!start.Sent) { res.DryRun = true; res.WhyNot = "Dry run: the Start tap was recorded but not sent, so nothing more is done."; return false; }
            // Start was sent: a run may be going from here on, whatever the screens show next (the report and the history say so)
            bool startedBefore = res.Started;
            res.Started = true; res.Runs++;

            WaitResult running = ctx.Input.WaitFor(new[] { ScreenId.AutoRunning, ScreenId.ForgedItem }, TimeSpan.FromSeconds(6));
            Classification lastSeen = running.Last; Frame lastFrame = running.Frame;
            if (!running.Matched)
            {
                if (BattleSupport.Trusted(lastSeen, ScreenId.Home) && lastSeen.ItemWaiting)
                {
                    // Live 2026-11-27 18:02 (research\live-w27\w27-start-refused-stack.png): the game ended its run because its stack of kept items was full, the look
                    // right after it did not see the stack yet, and the game would not forge again with the stack full: Start left it on Home with the stack showing.
                    // A second look confirms it is still Home (not a run that is just starting); then the caller sorts the stack and taps Start again.
                    ctx.Sleep(PollMs);
                    Frame again; Classification still = BattleSupport.Look(ctx, out again);
                    if (BattleSupport.Trusted(still, ScreenId.Home) && still.ItemWaiting)
                    {
                        w.StackRefused = true;
                        res.Runs--; res.Started = startedBefore;
                        return false;
                    }
                    lastSeen = still; lastFrame = again;
                    if (BattleSupport.Trusted(still, ScreenId.AutoRunning) || BattleSupport.Trusted(still, ScreenId.ForgedItem))
                    {
                        frame = again; seen = still;
                        ctx.Info(spec.Purpose + ": started the game's Auto Forge (" + hammers.ToString("N0", CultureInfo.InvariantCulture) + " hammers, " + w.Batch + " at once).");
                        return true;
                    }
                }
                if (BattleSupport.Trusted(lastSeen, ScreenId.Home) || BattleSupport.Trusted(lastSeen, ScreenId.AutoForge))
                {
                    res.Failure = new TaskOutcome { Status = TaskStatus.Blocked, Summary = "Start was tapped but the game did not show a running Auto Forge (it shows " + lastSeen.Id + "); stopped. If it is running, stop it with the spinning icon.", DiagnosticFile = BattleSupport.SaveFrame(ctx, lastFrame, "autoforge-not-started"), StopRound = true };
                    return false;
                }
                res.Failure = Trouble(ctx, "Auto Forge after Start", lastSeen, lastFrame);
                res.Failure.Summary += " If the game's Auto Forge is running, it goes on until its hammers are used up, or until you stop it with the spinning icon.";
                res.Failure.StopRound = true;   // Start was sent: nothing else is done on a forge that may be running
                return false;
            }
            frame = running.Frame; seen = running.Last;
            ctx.Info(spec.Purpose + ": started the game's Auto Forge (" + hammers.ToString("N0", CultureInfo.InvariantCulture) + " hammers, " + w.Batch + " at once).");
            return true;
        }

        // ================================================================ watch and stop

        /// <summary>What the game showed after a stretch of watching or stopping.</summary>
        enum Queue { Over, Running, Ended }

        Watched WatchAndStop(TaskContext ctx, AutoForgeSpec spec, Watch w, ForgeTask popups, ForgeTask.RunState st, AutoForgeResult res, DateTime began, Frame firstFrame, Classification firstSeen)
        {
            string why = null;
            Frame frame = firstFrame;
            Classification c = firstSeen;
            bool fresh = true;     // the frame that showed the run starting is the first one looked at
            while (true)
            {
                if (!fresh) c = BattleSupport.Look(ctx, out frame);
                fresh = false;

                // Stop pressed or the task switched off: the run is stopped (that tap spends nothing), never left spending hammers
                if (!ctx.Continue) { why = "Stop was pressed or the task was switched off"; res.Stopped = true; break; }

                if (BattleSupport.Trusted(c, ScreenId.AutoRunning))
                {
                    Progress(ctx, w, frame);
                    why = Evaluate(ctx, spec, w, res, began);
                    if (why != null) break;
                }
                else if (BattleSupport.Trusted(c, ScreenId.ForgedItem))
                {
                    TaskOutcome failure;
                    ForgeTask.StepEnd end = popups.HandlePopups(ctx, st, frame, out failure);
                    if (end == ForgeTask.StepEnd.Failed) { res.Failure = failure; return Watched.Failed; }
                    if (end == ForgeTask.StepEnd.Left || end == ForgeTask.StepEnd.DryRun) { Left(res, end); return Watched.PopupLeft; }
                    // the game moved on to Home (the run is over) or to the running screen (it goes on): look again at once
                    continue;
                }
                else if (BattleSupport.Trusted(c, ScreenId.Home))
                {
                    // the game ended the run by itself (a target stopped it, or the hammers ran out); kept targets may still come up
                    Queue q = WaitForQueue(ctx, popups, st, res);
                    if (q == Queue.Ended) return res.Failure != null ? Watched.Failed : Watched.PopupLeft;
                    if (q == Queue.Over) return Watched.EndedByGame;
                    continue;   // it is running after all
                }
                else if (BattleSupport.Trusted(c, ScreenId.Landscape))
                {
                    // BlueStacks' launcher (the game closed or crashed; live 2026-11-11 07:26, four minutes into a run): the run ended with the game. A passing wide frame
                    // is not a closed game: the launcher must still be there a moment later, otherwise the next look is judged as usual (and a run that is still going
                    // is still watched and stopped on its limits).
                    Frame next; Classification again;
                    if (ConfirmLauncher(ctx, out next, out again))
                    {
                        res.GameClosed = true;
                        MarkInterrupted(ctx);
                        ctx.Info("The game closed during the Auto Forge run: BlueStacks shows its launcher.");
                        return Watched.GameClosed;
                    }
                    c = again; frame = next; fresh = true;
                    continue;
                }
                else if (BattleSupport.IsUnknown(c))
                {
                    // Flying item cards, a purple flash, coins over the icon, a transition (live 2026-11-11: one frame in four during a run): never a tap here,
                    // but the run goes on spending, so the projection is judged on every look (no reading comes from this frame). Once the run has to stop,
                    // StopRun waits for a frame it can tap; a screen that stays unknown ends in the hard limit and a loud report.
                    w.CrownsNow = null;
                    why = Evaluate(ctx, spec, w, res, began);
                    if (why != null) break;
                }
                else
                {
                    // A known screen the run does not expect (the user walked away, a popup): nothing is tapped, but the forge may still be spending hammers
                    // with nobody watching the reserve, so this is an Attention that notifies and ends the round, never a quiet "blocked".
                    res.StopUnverified = true;
                    string lost = "The game's Auto Forge may still be running: during the run the game showed " + c.Id + " and Anvil Aide could not stop it. It keeps forging until its hammers are used up, so the hammer reserve may not hold. Stop it with the spinning icon where the Auto button was.";
                    ctx.Warn(lost);
                    res.Failure = new TaskOutcome { Status = TaskStatus.Attention, Summary = lost, Attention = lost, DiagnosticFile = BattleSupport.SaveFrame(ctx, frame, "autoforge-unexpected-" + c.Id), Detail = c.ToString(), NextDueUtc = ctx.Clock.UtcNow.AddHours(1), StopRound = true };
                    return Watched.Failed;
                }
                ctx.Sleep(PollMs);
            }
            if (StopRun(ctx, spec, popups, st, res, why)) return Watched.Stopped;
            if (res.GameClosed) return Watched.GameClosed;
            return res.Failure != null ? Watched.Failed : Watched.PopupLeft;
        }

        static void Left(AutoForgeResult res, ForgeTask.StepEnd end)
        {
            res.PopupLeft = true;
            if (end == ForgeTask.StepEnd.DryRun) res.DryRun = true;
            if (res.StopReason == null) res.StopReason = end == ForgeTask.StepEnd.DryRun ? "it was a dry run" : "a forged item is waiting for you";
        }

        /// <summary>One look at a running frame: the crown balance and the hammer count, each believed only when plausible.</summary>
        void Progress(TaskContext ctx, Watch w, Frame f)
        {
            DateTime now = ctx.Clock.UtcNow;
            CrownsInfo ci = CrownReader == null ? null : CrownReader(f, ctx.Ocr);
            // crowns only rise while the game sells items: a lower reading is a slip
            w.CrownsNow = ci != null ? ci.CrownsLow : null;
            if (ci != null && ci.CrownsLow.HasValue && (!w.CrownsLow.HasValue || ci.CrownsLow.Value >= w.CrownsLow.Value)) w.CrownsLow = ci.CrownsLow;
            Func<Frame, IOcr, HammerInfo> reader = RunHammerReader ?? HammerReader;
            HammerInfo h = reader == null ? null : reader(f, ctx.Ocr);
            if (h != null && h.Count.HasValue)
            {
                double v = h.CountLow.HasValue ? Math.Min(h.CountLow.Value, h.Count.Value) : h.Count.Value;
                double seconds = Math.Max(0, (now - w.HammersAt).TotalSeconds);
                // hammers only fall during a run, and nothing the game does is faster than about 60 a second: anything else is a digit slip or a
                // coin popup over the count, and is not believed (a slip that reads too low only ends the run a little early)
                if (v <= w.Believed && w.Believed - v <= MaxRate * seconds + 150)
                {
                    w.Believed = v; w.HammersAt = now; w.ReadCount++;
                    // the fastest spending seen between this reading and any reading at least RateWindowSeconds older (the start counts as one)
                    foreach (var r in w.Readings)
                    {
                        double span = (now - r.Key).TotalSeconds;
                        if (span >= RateWindowSeconds) w.RateSeen = Math.Max(w.RateSeen, Math.Min(MaxRate, (r.Value - v) / span));
                    }
                    w.Readings.Add(new KeyValuePair<DateTime, double>(now, v));
                    if (w.Readings.Count > 400) w.Readings.RemoveRange(1, 100);   // keep the start and the recent readings
                }
            }
        }

        /// <summary>The reason to stop the run now, or null to watch on.</summary>
        string Evaluate(TaskContext ctx, AutoForgeSpec spec, Watch w, AutoForgeResult res, DateTime began)
        {
            DateTime now = ctx.Clock.UtcNow;
            // The projection: the believed count minus the most the game can have spent since it was read (an upper bound of the spending rate, so a lower
            // bound of the count). The reserve and the run's cap are judged on it with a margin of a batch plus several seconds of spending, because the stop
            // tap is on its way while the game forges on. A count hidden by coins or flying cards for a long stretch therefore costs nothing but a little
            // early stopping; the reserve can only be crossed if the game spends faster than the assumed rate.
            double projected = Projected(w, now);
            double margin = StopMargin(w);
            double used = w.UsedBefore + Math.Max(0, w.StartHammers - projected);   // an upper bound of what this call used
            double blind = Math.Max(0, (now - w.HammersAt).TotalSeconds);

            if (spec.StopAtCrowns.HasValue)
            {
                // the goal must be seen on two looks in a row (a slipped digit on one frame must not end the run early)
                // (the CURRENT reading counts: the best reading so far only rises, so a single slipped high digit would otherwise pass the second look too)
                if (w.CrownsNow.HasValue && w.CrownsNow.Value >= spec.StopAtCrowns.Value) w.GoalHits++; else w.GoalHits = 0;
                if (w.GoalHits >= 2) { res.GoalReached = true; return "the crown goal was reached"; }
            }
            if (projected - margin <= spec.ReserveHammers) { res.ReserveReached = true; return "the hammer reserve was reached"; }
            if (used + margin >= spec.MaxHammers) { res.LimitReached = true; return "the run's hammer limit was reached"; }
            if (now - began >= spec.MaxTime) { res.TimeUp = true; return "the time limit was reached"; }
            if (blind > HammersBlindLimit.TotalSeconds)
            {
                // coins and cards hide the count for a few seconds at a time, never for this long: the rate the projection relies on is no longer checked
                res.Unreadable = true;
                return "the hammer count could not be read for " + (int)HammersBlindLimit.TotalSeconds + " seconds, so the reserve could not be watched";
            }
            return null;
        }

        /// <summary>
        /// The stop, unconditional in intent: once the run has to end, this keeps going until the blue Auto button is verified back (the screen reads Home) or
        /// <see cref="StopGiveUp"/> has passed. It captures again and again, taps the verified spinning icon (Home.AutoForgeStop; SafeInput looks at a fresh frame
        /// and refuses on an unknown one) whenever the icon is there and the last tap had time to work, and waits through frames it cannot tap (flying cards, the
        /// "You Died" overlay, coins over the icon). It never reports the run as stopped unless it saw Home. Kept targets' popups that come up meanwhile are
        /// decided. True: Home is on screen with no popup left. False: <see cref="AutoForgeResult.Failure"/> says why (an Attention outcome that ends the
        /// round: the forge may still be running), or a popup was left for you.
        /// </summary>
        bool StopRun(TaskContext ctx, AutoForgeSpec spec, ForgeTask popups, ForgeTask.RunState st, AutoForgeResult res, string why)
        {
            res.StopReason = why;
            int taps = 0;
            DateTime lastTap = DateTime.MinValue;
            Frame frame = null;
            string lastSeen = "nothing";
            DateTime giveUp = ctx.Clock.UtcNow + StopGiveUp;
            while (ctx.Clock.UtcNow < giveUp)
            {
                Classification c = BattleSupport.Look(ctx, out frame);
                lastSeen = c.Id.ToString();
                if (BattleSupport.Trusted(c, ScreenId.Landscape))
                {
                    // the game closed while the run was being stopped: the run is over with it (nothing is left to stop)
                    Frame next; Classification again;
                    if (ConfirmLauncher(ctx, out next, out again))
                    {
                        res.GameClosed = true;
                        MarkInterrupted(ctx);
                        ctx.Info("The game closed while the Auto Forge run was being stopped: BlueStacks shows its launcher.");
                        return false;
                    }
                    continue;
                }
                if (BattleSupport.Trusted(c, ScreenId.Home))
                {
                    Queue q = WaitForQueue(ctx, popups, st, res);
                    if (q == Queue.Over) return true;
                    if (q == Queue.Ended) return false;
                    continue;
                }
                if (BattleSupport.Trusted(c, ScreenId.ForgedItem))
                {
                    TaskOutcome failure;
                    ForgeTask.StepEnd end = popups.HandlePopups(ctx, st, frame, out failure);
                    if (end == ForgeTask.StepEnd.Failed) { res.Failure = failure; return false; }
                    if (end == ForgeTask.StepEnd.Left || end == ForgeTask.StepEnd.DryRun) { Left(res, end); return false; }
                    continue;
                }
                if (BattleSupport.Trusted(c, ScreenId.AutoRunning))
                {
                    // a second tap only when the first one had time to work (the icon is still there); every tap is verified by SafeInput on a fresh frame
                    if (taps == 0 || ctx.Clock.UtcNow - lastTap >= StopRetry)
                    {
                        InputResult tap = ctx.Input.Tap(Catalog.Home.AutoForgeStop, ScreenId.AutoRunning, spec.Owner);
                        if (tap.Ok) { taps++; lastTap = ctx.Clock.UtcNow; }
                        else if (tap.Refusal == Refusal.TaskDisabled || tap.Refusal == Refusal.DeviceError)
                        {
                            // nothing more can be sent (the task was switched off, the device is gone): say so now, loudly
                            res.StopUnverified = true; res.Failure = StopFailed(ctx, "the stop tap was refused: " + tap.Reason, frame);
                            return false;
                        }
                        // any other refusal (coins over the icon, a frame in between, an overlay): wait and look again, the stop goes on
                    }
                }
                // any other screen (unknown, a popup, an overlay): nothing may be tapped; wait, the run may still be there
                ctx.Sleep(500);
            }
            res.StopUnverified = true;
            res.Failure = StopFailed(ctx, taps == 0 ? "no frame showed the spinning icon in a state that could be tapped (the last screen was " + lastSeen + ")"
                : "the spinning icon did not stop the run after " + taps + (taps == 1 ? " tap" : " taps") + " (the last screen was " + lastSeen + ")", frame);
            return false;
        }

        /// <summary>The stop never worked within <see cref="StopGiveUp"/>: an Attention outcome (it notifies) that ends the round, so nothing else is done on a running forge.</summary>
        static TaskOutcome StopFailed(TaskContext ctx, string what, Frame frame)
        {
            string text = "The game's Auto Forge may still be running: Anvil Aide could not stop it (" + what + "). It keeps forging until its hammers are used up, so the hammer reserve may not hold. Stop it with the spinning icon where the Auto button was.";
            string file = frame == null ? null : BattleSupport.SaveFrame(ctx, frame, "autoforge-stop");
            ctx.Warn(text);
            return new TaskOutcome { Status = TaskStatus.Attention, Summary = text, Attention = text, DiagnosticFile = file, NextDueUtc = ctx.Clock.UtcNow.AddHours(1), StopRound = true };
        }

        /// <summary>
        /// Home is on screen after a run: kept targets may still come up as popups. They are decided until Home has stayed for a moment.
        /// Over: Home stayed. Running: the running screen is back (the run was not over). Ended: a failure or a popup left for you (the result says which).
        /// </summary>
        Queue WaitForQueue(TaskContext ctx, ForgeTask popups, ForgeTask.RunState st, AutoForgeResult res)
        {
            DateTime until = ctx.Clock.UtcNow + QueueGrace;
            while (true)
            {
                Frame f;
                Classification c = BattleSupport.Look(ctx, out f);
                if (BattleSupport.Trusted(c, ScreenId.ForgedItem))
                {
                    TaskOutcome failure;
                    ForgeTask.StepEnd end = popups.HandlePopups(ctx, st, f, out failure);
                    if (end == ForgeTask.StepEnd.Failed) { res.Failure = failure; return Queue.Ended; }
                    if (end == ForgeTask.StepEnd.Left || end == ForgeTask.StepEnd.DryRun) { Left(res, end); return Queue.Ended; }
                    until = ctx.Clock.UtcNow + QueueGrace;
                    continue;
                }
                if (BattleSupport.Trusted(c, ScreenId.AutoRunning)) return Queue.Running;
                if (ctx.Clock.UtcNow >= until) return Queue.Over;
                ctx.Sleep(500);
            }
        }

        // ================================================================ the game closed during a run

        /// <summary>A wide launcher frame must still be there this many looks later (about 2 s) before the game counts as closed.</summary>
        const int LauncherLooks = 3;

        /// <summary>
        /// The launcher was seen: looks a few more times. True: it stayed (the game closed). False: another screen showed (<paramref name="again"/> and <paramref name="frame"/>
        /// are that look), so the wide frame was a passing one.
        /// </summary>
        static bool ConfirmLauncher(TaskContext ctx, out Frame frame, out Classification again)
        {
            frame = null; again = null;
            for (int i = 0; i < LauncherLooks; i++)
            {
                ctx.Sleep(PollMs);
                again = BattleSupport.Look(ctx, out frame);
                if (!BattleSupport.Trusted(again, ScreenId.Landscape)) return false;
            }
            return true;
        }

        /// <summary>The outcome of a run that ended because the game closed: not an Attention (nothing spends hammers any more), the round ends and the engine reopens the game.</summary>
        static TaskOutcome GameClosedOutcome(TaskContext ctx, string text)
        {
            ctx.Warn(text);
            return new TaskOutcome { Status = TaskStatus.Blocked, Summary = text, NextDueUtc = ctx.Clock.UtcNow.AddMinutes(3), StopRound = true };
        }

        static void MarkInterrupted(TaskContext ctx)
        {
            if (ctx.Knowledge != null) ctx.Knowledge.AutoForgeInterruptedUtc = ctx.Clock.UtcNow;
        }

        /// <summary>How long a closed game's run stays "interrupted" (a spinner seen again after this is not Anvil Aide's to stop).</summary>
        static readonly TimeSpan InterruptedLife = TimeSpan.FromHours(6);

        /// <summary>
        /// True when the spinner on <paramref name="c"/> is the Auto Forge run that Anvil Aide started in this session and the game's crash interrupted. A trusted Home screen
        /// clears the mark (the run did not resume, so a later run is somebody else's); so does age.
        /// </summary>
        internal static bool OwnInterruptedRun(TaskContext ctx, Classification c)
        {
            if (ctx == null || ctx.Knowledge == null) return false;
            DateTime? at = ctx.Knowledge.AutoForgeInterruptedUtc;
            if (!at.HasValue) return false;
            if (ctx.Clock.UtcNow - at.Value > InterruptedLife || BattleSupport.Trusted(c, ScreenId.Home)) { ctx.Knowledge.AutoForgeInterruptedUtc = null; return false; }
            return BattleSupport.Trusted(c, ScreenId.AutoRunning);
        }

        /// <summary>
        /// The interrupted run shows its spinner again: stop it with the verified stop (the same unconditional stop as at the end of a run). False: <paramref name="res"/> says why the work
        /// ends (a failure, a popup left for you, or the game closed again). True: Home is on screen and the mark is cleared.
        /// </summary>
        bool StopInterruptedRun(TaskContext ctx, string owner, ForgeTask popups, ForgeTask.RunState st, AutoForgeResult res)
        {
            ctx.Info("The Auto Forge run that was interrupted when the game closed shows its spinner again: stopping it.");
            var spec = new AutoForgeSpec { Owner = owner };
            if (StopRun(ctx, spec, popups, st, res, "the run was interrupted when the game closed"))
            {
                ctx.Knowledge.AutoForgeInterruptedUtc = null;
                res.StopReason = null;
                return true;
            }
            if (res.GameClosed) res.Failure = GameClosedOutcome(ctx, "The game closed again while the interrupted Auto Forge run was being stopped; the run ended with it.");
            return false;
        }

        /// <summary>
        /// For the Auto forge gear task: Anvil Aide's own interrupted run shows the spinner again (<see cref="OwnInterruptedRun"/>); stops it. The result carries the
        /// <see cref="AutoForgeResult.Failure"/> or <see cref="AutoForgeResult.PopupLeft"/> that ends the task; neither: Home is on screen.
        /// </summary>
        internal AutoForgeResult StopInterrupted(TaskContext ctx, string owner, ForgeTask popups, ForgeTask.RunState st)
        {
            var res = new AutoForgeResult();
            StopInterruptedRun(ctx, owner, popups, st, res);
            return res;
        }

        // ================================================================ reads and reports

        /// <summary>Extra hammers a later count may show above the ceiling: offline rewards and the batch the believed count was lowered by (live: about 44 an hour).</summary>
        internal const double CeilingSlack = 2 * DefaultBatch + 100;
        /// <summary>Fresh looks taken when a count on Home is not believable.</summary>
        internal const int RecheckLooks = 3;

        /// <summary>
        /// A count on Home is believable when it is not above <paramref name="ceiling"/> (the last believed whole reading, plus <see cref="CeilingSlack"/>) and has not
        /// fallen faster than anything the game does (<see cref="MaxRate"/>) since then.
        /// </summary>
        internal static bool Believable(double reading, double ceiling, double secondsSince)
        {
            return reading >= 0 && reading <= ceiling + CeilingSlack && ceiling - reading <= MaxRate * Math.Max(0, secondsSince) + 300;
        }

        /// <summary>
        /// Reads the count on Home and checks it (<see cref="Believable"/>), with up to <see cref="RecheckLooks"/> fresh looks a moment apart when it cannot be read or is not
        /// believable. Null with <paramref name="unbelievable"/> false: nothing was read; with it true: only readings that are not believable.
        /// </summary>
        double? ReadHammersNear(TaskContext ctx, Frame home, double ceiling, DateTime ceilingAt, out bool unbelievable)
        {
            unbelievable = false;
            Frame f = home;
            for (int look = 0; look < RecheckLooks; look++)
            {
                if (look > 0) { ctx.Sleep(1500); f = ctx.Input.Capture(); }
                double? h = ReadHammers(ctx, f, look == 0 ? 6 : 3);
                if (!h.HasValue) continue;
                if (Believable(h.Value, ceiling, (ctx.Clock.UtcNow - ceilingAt).TotalSeconds)) { unbelievable = false; return h; }
                unbelievable = true;
                ctx.Info("The hammer count on Home reads " + h.Value.ToString("N0", CultureInfo.InvariantCulture) + ", which is not believable after " + ceiling.ToString("N0", CultureInfo.InvariantCulture) + "; reading it again.");
            }
            return null;
        }

        double? ReadHammers(TaskContext ctx, Frame home, int tries = 6)
        {
            Frame f = home;
            for (int i = 0; i < tries; i++)
            {
                HammerInfo h = HammerReader(f, ctx.Ocr);
                if (h != null && h.Count.HasValue) return h.CountLow.HasValue ? Math.Min(h.CountLow.Value, h.Count.Value) : h.Count.Value;
                if (i + 1 >= tries) break;
                ctx.Sleep(300);
                f = ctx.Input.Capture();
            }
            return null;
        }

        double? ReadCrowns(TaskContext ctx, Frame home, int tries = 3)
        {
            if (CrownReader == null) return null;
            Frame f = home;
            for (int i = 0; i < tries; i++)
            {
                CrownsInfo ci = CrownReader(f, ctx.Ocr);
                if (ci != null && ci.CrownsLow.HasValue) return ci.CrownsLow;
                if (i + 1 >= tries) break;
                ctx.Sleep(300);
                f = ctx.Input.Capture();
            }
            return null;
        }

        /// <summary>The screen is one Anvil Aide cannot work on: an unknown one is saved for a capture, a known one stops the work. No tap.</summary>
        static TaskOutcome Trouble(TaskContext ctx, string what, Classification last, Frame frame)
        {
            if (BattleSupport.IsUnknown(last)) return BattleSupport.NeedsCapture(ctx, what, frame, ctx.Clock.UtcNow.AddHours(1));
            return new TaskOutcome { Status = TaskStatus.Blocked, Summary = "Auto Forge: expected the " + what + " but the game showed " + last.Id + "; stopped.", DiagnosticFile = BattleSupport.SaveFrame(ctx, frame, "autoforge-unexpected-" + last.Id), Detail = last.ToString() };
        }

        static void Record(TaskContext ctx, AutoForgeSpec spec, AutoForgeResult res)
        {
            var rec = new AutoForgeRecord
            {
                Utc = ctx.Clock.UtcNow, Purpose = spec.Purpose, StopReason = res.StopReason, Runs = res.Runs, HammersUsed = res.HammersUsed, KeptDecided = res.KeptDecided,
                KeptEquipped = res.KeptEquipped, KeptSold = res.KeptSold, SoldByGame = Math.Max(0, res.HammersUsed - res.KeptDecided),
                HammersBefore = res.HammersBefore, HammersAfter = res.HammersAfter, CrownsBefore = res.CrownsBefore, CrownsAfter = res.CrownsAfter
            };
            BattleSupport.TryAppend(ctx, HistoryName, rec);
            ctx.Info(spec.Purpose + ": " + res.Describe());
        }

        public const string HistoryName = "autoforge";
    }
}
