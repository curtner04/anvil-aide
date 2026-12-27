using System;
using System.Collections.Generic;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Keeps the forge's own level upgrading (the owner, 2026-11-05: the forge toggle was meant to upgrade the forge itself). Home's
    /// "Forge Level N" button opens the "Probability Information" panel (navigation only, free); its bottom section has four states:
    /// <list type="bullet">
    /// <item>Tier Up: a bar of tier blocks and a blue "Tier Up" button with a CROWN price; one press buys one block (only while the crowns
    /// left stay at or above the "keep crowns" setting).</item>
    /// <item>Start Upgrade: every block is full; a blue button starts the timed upgrade.</item>
    /// <item>In progress: a timer bar and a grey Skip button that costs GEMS: never pressed (the classifier calls that screen ForgePanel,
    /// where only the verified Close is tappable).</item>
    /// <item>Complete: the bar reads Complete and a blue "Upgrade" button claims the new level.</item>
    /// </list>
    /// Every press goes through <see cref="Catalog.ForgeUpgrade.ActionAt"/> (a located, blue, gem-free, word-checked button), one at a time,
    /// and each is confirmed by what the game shows next (exactly one more block, a timer, the next level); an unconfirmed press is never repeated.
    /// An unknown panel gets no tap at all: it is closed with its verified X and reported with a saved picture. The game is always left on Home.
    /// </summary>
    public sealed class ForgeUpgradeTask : CoreTask
    {
        /// <summary>The task wakes this long after the upgrade's timer ends.</summary>
        public static readonly TimeSpan TimerGrace = TimeSpan.FromMinutes(1);
        /// <summary>Not enough crowns, or a grey button: look again after this long.</summary>
        public static readonly TimeSpan BlockedRecheck = TimeSpan.FromHours(2);
        /// <summary>An unrecognised panel: the attention banner lifts (and the task runs again) after this long.</summary>
        public static readonly TimeSpan UnknownRecheck = TimeSpan.FromHours(2);
        /// <summary>The upgrade runs but its timer could not be read.</summary>
        public static readonly TimeSpan UnreadableTimerRecheck = TimeSpan.FromMinutes(30);
        /// <summary>A timer longer than this is a misreading, not an upgrade time.</summary>
        public static readonly TimeSpan MaxTimer = TimeSpan.FromDays(60);
        /// <summary>The timer under Home's Forge Level button is one OCR reading of tiny text: a wake that comes from it is never later than this
        /// (the timer is read again then), so one slip ("22h" as "22d") cannot park the claim for weeks.</summary>
        public static readonly TimeSpan HomeTimerCap = TimeSpan.FromHours(6);
        /// <summary>After a claim the next level's first Tier Up may already be available: look again soon.</summary>
        public static readonly TimeSpan AfterClaimRecheck = TimeSpan.FromMinutes(5);

        /// <summary>Panel steps one run may take: a claim, up to 10 tier blocks (from level 20), Start Upgrade, up to <see cref="MaxForgeRuns"/> looks
        /// after forging for crowns (one forging run can pay for several blocks), the look that ends it and a margin. The loop is bounded.</summary>
        const int MaxSteps = 1 + 10 + 1 + MaxForgeRuns + 1 + 3;
        const int ReadTries = 3;
        const int ConfirmTries = 8;
        const int PollMs = 700;

        public override string Id { get { return TaskIds.ForgeUpgrade; } }
        public override bool IsEnabled(AutomationSettings settings) { return settings != null && settings.ForgeUpgrade != null && settings.ForgeUpgrade.Enabled; }

        /// <summary>The readers, replaceable by tests.</summary>
        public Func<Frame, IOcr, HomeForgeInfo> HomeReader = Readers.HomeForge;
        public Func<Frame, IOcr, ForgePanelInfo> PanelReader = Readers.ForgePanel;

        /// <summary>
        /// Decides the forged-item popups of the Auto Forge runs made for crowns (kept targets), exactly as Auto forge gear does; its readers are test seams.
        /// </summary>
        public readonly ForgeTask Popups = new ForgeTask();

        /// <summary>The Auto Forge run's own readers (hammers, crowns, the popup) are test seams too: set them on <c>Popups.AutoRun</c>.</summary>
        AutoForgeRun AutoRun { get { return Popups.AutoRun; } }

        /// <summary>The Auto Forge runs one task run may make for crowns (one per unaffordable Tier Up block, at most the five blocks of a level and a margin).</summary>
        const int MaxForgeRuns = 6;
        /// <summary>The longest one task run watches the game forge for crowns.</summary>
        public static readonly TimeSpan ForgeTime = TimeSpan.FromMinutes(15);
        /// <summary>One Auto Forge burst when the grey button's price was not read (no crown goal to stop at): the panel is read again after it. At level 21
        /// the game's Auto Forge made about 10.7k crowns in 12 seconds, so a burst covers a tier block of about 150k.</summary>
        public static readonly TimeSpan BurstTime = TimeSpan.FromMinutes(3);
        /// <summary>The crowns are still short and the hammers are not at the reserve (the time ran out): look again after this long.</summary>
        public static readonly TimeSpan ForgeAgainRecheck = TimeSpan.FromMinutes(20);
        /// <summary>
        /// The forging for crowns ran out of time (<see cref="ForgeTime"/>) with hammers left and the crowns still short: it goes on in the next round
        /// (0.5.7, the owner 2026-11-27: "Progressing the forge should always take priority"), not 20 minutes later.
        /// </summary>
        public static readonly TimeSpan ForgeOnRecheck = TimeSpan.FromMinutes(1);
        /// <summary>The game's own Auto Forge is running (not ours): look again after this long.</summary>
        public static readonly TimeSpan AutoRunningRecheck = TimeSpan.FromMinutes(10);

        sealed class RunState
        {
            public int Tiers, Claimed, Started;
            /// <summary>Auto Forge runs made for crowns in this task run (each one is followed by a look at the panel).</summary>
            public int ForgeRuns, ForgeTries;
            /// <summary>The kept-item popups of those runs are decided under this state (the forge upgrade's own task name on every tap).</summary>
            public readonly ForgeTask.RunState Popup = new ForgeTask.RunState { Owner = TaskIds.ForgeUpgrade };
            public int Level;
            public int LastFilled = -1, LastTotal = -1;
            /// <summary>What certainly stays after this run's last payment (null before the first). The balance printed in the panel can lag
            /// behind a payment by a frame, so a later block is judged against the lower of the two.</summary>
            public double? CrownsFloor;
            /// <summary>The price read for the last Tier Up paid in this run, and the level it was paid at: a price at the same level never falls.</summary>
            public double? LastPaid;
            public int LastPaidLevel;
            public readonly List<string> Did = new List<string>();
            public bool Changed { get { return Tiers + Claimed + Started + ForgeRuns > 0; } }
            public string DidText { get { string t = string.Join(", ", Did); return t.Length == 0 ? t : char.ToUpperInvariant(t[0]) + t.Substring(1); } }
        }

        sealed class Seen
        {
            public Classification C;
            public Frame Frame;
            public ForgePanelInfo Info;
            public bool Forge { get { return C != null && C.Confidence >= ScreenClassifier.Trusted && (C.Id == ScreenId.ForgePanel || C.Id == ScreenId.ForgeUpgrade); } }
        }

        /// <summary>
        /// A forged-item popup is on screen when the round starts and Auto forge gear is off (the engine hands it here only while forging for crowns is on; the owner
        /// 2026-11-19: "Forge upgrade decides it"). It is decided by the usual rules (<see cref="ForgeTask.HandlePopups"/>: read, compare, Equip / Sell, or left for
        /// you), and so is each popup the game then opens by itself (the next item of a stack of kept items). The stack itself is never tapped here: the forge
        /// upgrade's own run sorts it. The schedule is not booked (the engine's popup-only rule).
        /// </summary>
        TaskOutcome DecideOpenPopup(TaskContext ctx, ForgeUpgradeOptions options, DateTime now)
        {
            DateTime later = now.AddMinutes(10);
            if (options == null || !options.ForgeForCrowns) return TaskOutcome.Nothing("Forging gear for crowns is off, so a forged item on screen is left for you.", later);
            if (!ctx.Input.IsGuardEnabled(ForgeTask.DecisionGuard)) return TaskOutcome.Nothing("The '" + ForgeTask.DecisionGuard + "' safety guard is off, so a forged item on screen is left for you.", later);
            var st = new ForgeTask.RunState { Owner = Id };
            Frame f;
            Classification c = BattleSupport.Look(ctx, out f);
            int decided = 0;
            while (BattleSupport.Trusted(c, ScreenId.ForgedItem) && decided < ForgeTask.MaxWaitingItems)
            {
                TaskOutcome failure;
                ForgeTask.StepEnd end = Popups.HandlePopups(ctx, st, f, out failure);
                decided++;
                if (end == ForgeTask.StepEnd.Failed) { if (st.LeftForUser != null && !st.DryRun) { failure.LeftForUser = st.LeftForUser; failure.LeftForStats = st.LeftForStats; failure.StopRound = true; } return failure; }
                if (end != ForgeTask.StepEnd.Sold && end != ForgeTask.StepEnd.Equipped) break;
                // the game may open the next kept item by itself a moment after the Sell
                c = BattleSupport.Look(ctx, out f);
                for (int k = 0; k < AutoForgeRun.StackSettleLooks && !BattleSupport.Trusted(c, ScreenId.ForgedItem); k++)
                {
                    ctx.Sleep(PollMs);
                    c = BattleSupport.Look(ctx, out f);
                }
            }
            if (decided == 0) return TaskOutcome.Nothing("No forged item is on screen any more.", later);
            var did = new List<string>();
            if (st.Sold > 0) did.Add("sold " + st.Sold);
            if (!string.IsNullOrEmpty(st.EquippedText)) did.Add("equipped " + st.EquippedText);
            if (!string.IsNullOrEmpty(st.LeftText)) did.Add("left " + st.LeftText);
            string text = "Decided the forged item" + (decided > 1 ? "s" : "") + " on screen (" + decided + ")" + (did.Count > 0 ? ": " + string.Join("; ", did) : "") + ".";
            TaskOutcome outcome = st.LeftForUser != null || st.DryRun ? TaskOutcome.Nothing(text, later) : TaskOutcome.Done(text, later);
            if (st.LeftForUser != null && !st.DryRun) { outcome.LeftForUser = st.LeftForUser; outcome.LeftForStats = st.LeftForStats; outcome.StopRound = true; }
            return outcome;
        }

        protected override TaskOutcome Execute(TaskContext ctx)
        {
            ForgeUpgradeOptions options = ctx.Settings.ForgeUpgrade;
            DateTime now = TaskHelpers.Now(ctx);
            if (ctx.PopupOnly) return DecideOpenPopup(ctx, options, now);

            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Home);
            if (!nav.Arrived)
            {
                // the game's own Auto Forge is running (yours): it is not touched, and the forge panel cannot be opened meanwhile
                if (nav.Screen == ScreenId.AutoRunning) return TaskOutcome.Nothing("The game's own Auto Forge is running (the Auto button is a spinning icon), so the forge upgrade waits. Looking again in " + TaskHelpers.Duration(AutoRunningRecheck) + ".", now + AutoRunningRecheck);
                return TaskHelpers.NavFailure(ctx, nav, "the home screen");
            }

            // --- Home: a running timer under the Forge Level button means there is nothing to do until it ends.
            Frame frame;
            HomeForgeInfo home = TaskHelpers.ReadUntil(ctx, f => HomeReader(f, ctx.Ocr), h => h != null && h.Level.HasValue, out frame, 3, 500);
            var run = new RunState { Level = home != null && home.Level.HasValue ? home.Level.Value : 0 };
            if (home != null && home.Timer.HasValue && home.Timer.Value > TimeSpan.Zero && home.Timer.Value < MaxTimer)
            {
                DateTime done = now + home.Timer.Value;
                DateTime wake = done + TimerGrace, cap = now + HomeTimerCap;
                bool capped = wake > cap;
                Publish(ctx, now, run.Level, "inProgress", done, -1, -1, "Upgrading to level " + (run.Level + 1) + " (read under the Forge Level button" + (capped ? "; read again in " + TaskHelpers.Duration(HomeTimerCap) : "") + ").");
                return TaskOutcome.Nothing("Forge level " + Lv(run.Level) + " is upgrading, done in " + TaskHelpers.Duration(home.Timer.Value) + (capped ? " by the timer on Home; reading it again in " + TaskHelpers.Duration(HomeTimerCap) : "") + ".", capped ? cap : wake);
            }

            // --- open the panel (free: it only shows the probabilities and the upgrade)
            TaskOutcome stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.Home.ForgeLevel, ScreenId.Home, "the Forge Level button");
            if (stop != null) return stop;
            WaitResult opened = TaskHelpers.WaitFor(ctx, 5, ScreenId.ForgePanel, ScreenId.ForgeUpgrade);
            if (!opened.Matched) return Unexpected(ctx, opened, "the forge panel did not open after tapping the Forge Level button");

            return Panel(ctx, options, run, now);
        }

        // ================================================================ the panel loop

        TaskOutcome Panel(TaskContext ctx, ForgeUpgradeOptions options, RunState run, DateTime started)
        {
            for (int step = 0; step < MaxSteps; step++)
            {
                if (TaskHelpers.IsCancelled(ctx)) { TaskHelpers.GoHome(ctx, Id); return TaskHelpers.Cancelled(); }
                Seen s = ReadPanel(ctx);
                DateTime now = TaskHelpers.Now(ctx);
                TaskOutcome blocker = s.C == null ? null : TaskHelpers.KnownBlocker(ctx, Id, s.C, s.Frame, "forge panel");
                if (blocker != null) return blocker;
                if (!s.Forge)
                {
                    // The game closed the panel by itself (or showed something else): Home is fine, anything else is not ours to guess.
                    if (IsHome(s) && run.Changed) return Finish(ctx, run, now, "The forge panel closed by itself.");
                    return UnknownPanel(ctx, s, run, "the screen is " + (s.C == null ? "unknown" : s.C.Id.ToString()) + ", not the forge panel");
                }
                ForgePanelInfo info = s.Info;
                if (info.Level.HasValue) run.Level = info.Level.Value;

                switch (info.State)
                {
                    case ForgePanelState.InProgress:
                        if (s.C.Id != ScreenId.ForgePanel) return UnknownPanel(ctx, s, run, "the panel shows an upgrade in progress but is classified as " + s.C.Id);
                        return InProgress(ctx, info, run, now);

                    case ForgePanelState.Complete:
                        {
                            TaskOutcome r = Claim(ctx, s, run, now);
                            if (r != null) return r;
                            break;
                        }
                    case ForgePanelState.TierUp:
                        {
                            TaskOutcome r = TierUp(ctx, options, s, run, now);
                            if (r != null) return r;
                            break;
                        }
                    case ForgePanelState.StartUpgrade:
                        return Start(ctx, s, run, now);

                    case ForgePanelState.Disabled:
                        {
                            TaskOutcome r = Grey(ctx, options, s, run, now);
                            if (r != null) return r;
                            break;
                        }

                    default:
                        return UnknownPanel(ctx, s, run, "the forge panel is not one of the four known states (" + string.Join("; ", info.Notes) + ")");
                }
            }
            Seen last = ReadPanel(ctx);
            return UnknownPanel(ctx, last, run, "the forge panel did not settle within " + MaxSteps + " steps");
        }

        // ---------------------------------------------------------------- a grey button: the crowns are short

        /// <summary>The forge level whose grey panel was last kept as a picture (one per level, not one per look).</summary>
        int greyFrameLevel = -1;

        /// <summary>
        /// The upgrade button is grey. Beside a gold crown icon (a grey Tier Up or a grey Start Upgrade) that means the crowns are short, and the forge
        /// upgrade forges gear for them (the owner, 2026-11-11; again 2026-11-14: "it didn't auto forge gear until I had enough gold"). With a believable price
        /// it forges until the crowns cover it. Without one (live 2026-11-14 at level 22 the grey button's price was not read, and AA 0.3.8 only waited) it
        /// forges in bursts of <see cref="BurstTime"/> and reads the panel again after each, until the button turns blue or the hammers reach the reserve.
        /// Returns null when the panel is open again (the loop reads it), otherwise the outcome that ends the task.
        /// </summary>
        TaskOutcome Grey(TaskContext ctx, ForgeUpgradeOptions options, Seen s, RunState run, DateTime now)
        {
            ForgePanelInfo info = s.Info;
            bool start = info.ActionKind == ForgeLabelKind.StartUpgrade;
            bool crownButton = info.CrownIcon && (info.ActionKind == ForgeLabelKind.TierUp || start);
            string what = start ? "Start Upgrade" : "the next tier block" + (info.TierFilled.HasValue && info.TierTotal.HasValue ? " (" + (info.TierFilled.Value + 1) + "/" + info.TierTotal.Value + ")" : "");
            // The price is checked like a Tier Up's: a lost unit letter would make it look cheap, a dropped digit lower than the block just paid.
            double price = info.Price ?? 0;
            bool believable = info.Price.HasValue && price >= 1000 && !(info.CrownsUnitRead && !info.PriceUnitRead)
                && !(run.LastPaid.HasValue && run.LastPaidLevel == run.Level && price < run.LastPaid.Value);
            string have = info.Crowns.HasValue ? " and you have " + Amount(info.Crowns.Value) : "";
            int blocks = EmptyBlocks(info);
            string costs = believable ? what + " costs " + Amount(price) + " crowns" + AllBlocks(blocks, price) + have
                : crownButton ? what + "'s button is grey and its crown price was not read" + have
                : "the upgrade button is grey" + (info.CrownIcon ? "" : " with no crown price beside it") + have;

            if (crownButton && CanForge(ctx, options, run))
            {
                bool reopened;
                if (!believable) KeepGreyFrame(ctx, s, run);
                double high = price + (info.PriceStep ?? DefaultStep(price)), keep = Math.Max(0, options.KeepCrowns);
                TaskOutcome forged = ForgeForCrowns(ctx, options, run, believable ? high * blocks + keep : (double?)null,
                    Capital(costs) + ".", now, out reopened, believable ? high + keep : (double?)null, blocks);
                return reopened ? null : forged;
            }

            // Not forged: say why, and keep the picture when the panel itself was not understood.
            string why;
            if (!crownButton) why = info.CrownIcon ? "the grey button reads '" + (info.ActionText ?? "").Trim() + "', not Tier Up or Start Upgrade" : "no gold crown icon was found beside it, so it is not known that crowns are what is missing";
            else if (!options.ForgeForCrowns) why = "Forge gear for crowns is off in the settings";
            else if (!ctx.Input.IsGuardEnabled(ForgeTask.StartGuard) || !ctx.Input.IsGuardEnabled(ForgeTask.DecisionGuard)) why = "the forging safety guards are off";
            else why = "gear was forged for crowns " + run.ForgeTries + " times in this run";
            bool more = crownButton && run.ForgeRuns > 0 && options.ForgeForCrowns;
            TimeSpan again = more ? ForgeAgainRecheck : BlockedRecheck;
            Publish(ctx, now, run.Level, "waiting", null, info.TierFilled ?? -1, info.TierTotal ?? -1, Capital(costs) + ".");
            TaskOutcome o = Result(run, "Forge level " + Lv(run.Level) + ": " + costs + ". Not forging gear for crowns: " + why + ". Looking again in " + TaskHelpers.Duration(again) + ".", now + again);
            if (!crownButton)
            {
                o.Detail = info.Notes.Count == 0 ? null : string.Join("; ", info.Notes);
                o.DiagnosticFile = KeepGreyFrame(ctx, s, run);
            }
            return Close(ctx, run, o);
        }

        /// <summary>Keeps the grey panel's picture once per forge level, so a price or icon that was not read can be looked at later.</summary>
        string KeepGreyFrame(TaskContext ctx, Seen s, RunState run)
        {
            if (greyFrameLevel == run.Level) return null;
            greyFrameLevel = run.Level;
            return TaskHelpers.SaveDiagnostic(ctx, s.Frame, Id, "grey-upgrade-button");
        }

        static string Capital(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        // ---------------------------------------------------------------- Complete: claim the new level

        TaskOutcome Claim(TaskContext ctx, Seen s, RunState run, DateTime now)
        {
            ForgePanelInfo info = s.Info;
            if (s.C.Id != ScreenId.ForgeUpgrade || !info.Actionable || info.ActionKind != ForgeLabelKind.Upgrade)
                return UnknownPanel(ctx, s, run, "the finished upgrade's Upgrade button is not a blue, gem-free button that reads Upgrade");
            int level = info.Level ?? run.Level;
            TaskOutcome stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.ForgeUpgrade.ActionAt(info.Action, "upgrade"), ScreenId.ForgeUpgrade, "Upgrade (claim forge level " + Lv(level + 1) + ")");
            if (stop != null) return Close(ctx, run, stop);
            // The level must change (or the panel move on to the next level's tier blocks); the press is never repeated.
            Seen lastSeen = null;
            for (int i = 0; i < ConfirmTries; i++)
            {
                TaskHelpers.Pause(ctx, PollMs);
                Seen after = ReadPanel(ctx, 1);
                TaskOutcome halt = Stopped(ctx, after);
                if (halt != null) return halt;
                lastSeen = after;
                if (IsHome(after)) { Claimed(run, level + 1); return null; }
                if (!after.Forge || after.Info == null) continue;
                bool levelUp = after.Info.Level.HasValue && level > 0 && after.Info.Level.Value == level + 1;
                // The finished upgrade's bar and button are gone: the panel shows the next level's tier blocks (or whatever follows).
                bool moved = after.Info.State != ForgePanelState.Complete && after.Info.State != ForgePanelState.Unknown;
                if (levelUp || moved) { Claimed(run, after.Info.Level ?? (level + 1)); return null; }
            }
            return AfterPress(ctx, run, lastSeen, "Upgrade (claim)", "Upgrade (claim) was pressed at forge level " + Lv(level) + " but the level did not change; it will not be pressed again", "claimed?");
        }

        static void Claimed(RunState run, int newLevel)
        {
            run.Claimed++; run.Level = newLevel; run.LastFilled = run.LastTotal = -1; run.LastPaid = null;
            run.Did.Add("claimed forge level " + newLevel);
        }

        // ---------------------------------------------------------------- Tier Up: one crown payment per block

        TaskOutcome TierUp(TaskContext ctx, ForgeUpgradeOptions options, Seen s, RunState run, DateTime now)
        {
            ForgePanelInfo info = s.Info;
            if (s.C.Id != ScreenId.ForgeUpgrade || !info.Actionable || info.ActionKind != ForgeLabelKind.TierUp)
                return UnknownPanel(ctx, s, run, "the Tier Up button is not a blue, gem-free button that reads Tier Up");
            // Crowns only: the price must be marked by the gold crown icon and be readable, the balance too, and the tier bar must have been read.
            if (!info.CrownIcon || !info.Price.HasValue || info.Price.Value <= 0)
                return UnknownPanel(ctx, s, run, "the Tier Up price is not a readable crown price (" + (info.CrownIcon ? "number not read" : "no gold crown icon") + ")");
            if (!info.CrownsLow.HasValue)
                return UnknownPanel(ctx, s, run, "the crown balance in the panel was not read, so a Tier Up cannot be checked against your crowns");
            if (!info.TierFilled.HasValue || !info.TierTotal.HasValue)
                return UnknownPanel(ctx, s, run, "the tier blocks were not read");

            int filled = info.TierFilled.Value, total = info.TierTotal.Value, level = info.Level ?? run.Level;
            double price = info.Price.Value, have = info.CrownsLow.Value, keep = Math.Max(0, options.KeepCrowns);
            // The price is judged at its HIGH end (one printed unit more: "144k" may be 144.9k) and the balance at its low end (CrownsLow).
            double high = price + (info.PriceStep ?? DefaultStep(price));
            // No real forge price is under a thousand crowns: a bare "144" is a price whose unit letter was lost, and it would make the
            // payment look a thousand times cheaper than it is. The same goes for a price read without a unit next to a balance that has one.
            if (price < 1000)
                return UnknownPanel(ctx, s, run, "the Tier Up price reads " + Amount(price) + " crowns, which is below any real forge price: its unit was probably not read");
            if (info.CrownsUnitRead && !info.PriceUnitRead)
                return UnknownPanel(ctx, s, run, "the Tier Up price (" + Amount(price) + ") was read without a unit letter while the balance has one: the price was probably clipped");
            // Within one run the price at a level never falls: a lower reading is a dropped digit, not a discount.
            if (run.LastPaid.HasValue && run.LastPaidLevel == level && price < run.LastPaid.Value)
                return UnknownPanel(ctx, s, run, "the Tier Up price reads " + Amount(price) + " crowns, lower than the " + Amount(run.LastPaid.Value) + " just paid at this level: a digit was probably lost");
            if (run.CrownsFloor.HasValue) have = Math.Min(have, run.CrownsFloor.Value);
            if (have - high < keep)
            {
                int blocks = EmptyBlocks(info);
                string why = "Tier Up costs " + Amount(price) + " crowns" + AllBlocks(blocks, price) + ", you have " + Amount(have) + " and " + (keep > 0 ? "keep " + Amount(keep) : "none are kept") + ".";
                // The owner (2026-11-11): the forge upgrade forges gear until the crowns cover the price (plus the crowns kept), then buys; (2026-11-19) the
                // goal is every empty block of the tier at that price ("157k x 4"), so one forging session pays for the whole tier
                if (CanForge(ctx, options, run))
                {
                    bool reopened;
                    TaskOutcome forged = ForgeForCrowns(ctx, options, run, high * blocks + keep, why, now, out reopened, high + keep, blocks);
                    return reopened ? null : forged;
                }
                Publish(ctx, now, run.Level, "waiting", null, info.TierFilled.Value, info.TierTotal.Value, why);
                return Close(ctx, run, Result(run, "Forge tier " + (info.TierFilled.Value + 1) + "/" + info.TierTotal.Value + " not bought: " + why + " Looking again in " + TaskHelpers.Duration(BlockedRecheck) + ".", now + BlockedRecheck));
            }

            TaskOutcome stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.ForgeUpgrade.ActionAt(info.Action, "tier up"), ScreenId.ForgeUpgrade,
                "Tier Up (block " + (filled + 1) + "/" + total + " for " + Amount(price) + " crowns)");
            if (stop != null) return Close(ctx, run, stop);

            // Exactly one more block must fill; the press is never repeated on a guess.
            Seen lastSeen = null;
            for (int i = 0; i < ConfirmTries; i++)
            {
                TaskHelpers.Pause(ctx, PollMs);
                Seen next = ReadPanel(ctx, 1);
                TaskOutcome halt = Stopped(ctx, next);
                if (halt != null) return halt;
                lastSeen = next;
                if (!next.Forge || next.Info == null) continue;
                ForgePanelInfo n = next.Info;
                bool sameLevel = !n.Level.HasValue || level <= 0 || n.Level.Value == level;
                if (n.TierTotal.HasValue && n.TierFilled.HasValue)
                {
                    if (n.TierTotal.Value == total && n.TierFilled.Value == filled + 1 && sameLevel)
                    {
                        run.Tiers++; run.LastFilled = filled + 1; run.LastTotal = total;
                        run.CrownsFloor = have - high;
                        run.LastPaid = price; run.LastPaidLevel = level;
                        run.Did.Add("bought tier " + (filled + 1) + "/" + total + " for " + Amount(price) + " crowns");
                        return null;
                    }
                    if (n.TierFilled.Value > filled + 1 || n.TierTotal.Value != total)
                        return Unconfirmed(ctx, run, "Tier Up was pressed at block " + filled + "/" + total + " and the bar then showed " + n.TierFilled.Value + "/" + n.TierTotal.Value + ", not exactly one more block");
                }
            }
            return AfterPress(ctx, run, lastSeen, "Tier Up", "Tier Up was pressed at block " + filled + "/" + total + " but no new block filled; it will not be pressed again", "unknown");
        }

        // ---------------------------------------------------------------- Start Upgrade

        TaskOutcome Start(TaskContext ctx, Seen s, RunState run, DateTime now)
        {
            ForgePanelInfo info = s.Info;
            if (s.C.Id != ScreenId.ForgeUpgrade || !info.Actionable || info.ActionKind != ForgeLabelKind.StartUpgrade)
                return UnknownPanel(ctx, s, run, "the Start Upgrade button is not a blue, gem-free button that reads Start Upgrade");
            if (!info.TierFilled.HasValue || !info.TierTotal.HasValue || info.TierFilled != info.TierTotal || info.TierTotal.Value <= 0)
                return UnknownPanel(ctx, s, run, "Start Upgrade is shown but the tier blocks are not all full");
            int level = info.Level ?? run.Level;
            TaskOutcome stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.ForgeUpgrade.ActionAt(info.Action, "start upgrade"), ScreenId.ForgeUpgrade, "Start Upgrade (forge level " + Lv(level) + " to " + Lv(level + 1) + ")");
            if (stop != null) return Close(ctx, run, stop);

            // The panel must say "Upgrade in progress" with a readable timer.
            Seen lastSeen = null;
            for (int i = 0; i < ConfirmTries; i++)
            {
                TaskHelpers.Pause(ctx, PollMs);
                Seen next = ReadPanel(ctx, 1);
                TaskOutcome halt = Stopped(ctx, next);
                if (halt != null) return halt;
                lastSeen = next;
                if (next.Forge && next.Info != null && next.Info.State == ForgePanelState.InProgress && next.C.Id == ScreenId.ForgePanel)
                {
                    run.Started++;
                    run.Did.Add("started the upgrade to level " + Lv(level + 1));
                    return InProgress(ctx, next.Info, run, TaskHelpers.Now(ctx));
                }
            }
            return AfterPress(ctx, run, lastSeen, "Start Upgrade", "Start Upgrade was pressed but the panel did not show an upgrade in progress; it will not be pressed again", "unknown");
        }

        // ---------------------------------------------------------------- In progress

        TaskOutcome InProgress(TaskContext ctx, ForgePanelInfo info, RunState run, DateTime now)
        {
            int level = info.Level ?? run.Level;
            string did = run.Changed ? run.DidText + ". " : "";
            if (info.Timer.HasValue && info.Timer.Value > TimeSpan.Zero && info.Timer.Value < MaxTimer)
            {
                DateTime done = now + info.Timer.Value;
                Publish(ctx, now, level, "inProgress", done, -1, -1, did + "Upgrading to level " + Lv(level + 1) + ".");
                string summary = did + "Forge level " + Lv(level) + " is upgrading, done in " + TaskHelpers.Duration(info.Timer.Value) + ".";
                TaskOutcome o = run.Changed ? TaskOutcome.Done(summary, done + TimerGrace) : TaskOutcome.Nothing(summary, done + TimerGrace);
                return Close(ctx, run, o);
            }
            Publish(ctx, now, level, "inProgress", null, -1, -1, did + "Upgrading, but the timer was not readable.");
            string text = did + "Forge level " + Lv(level) + " is upgrading but its timer was not readable. Looking again in " + TaskHelpers.Duration(UnreadableTimerRecheck) + ".";
            return Close(ctx, run, run.Changed ? TaskOutcome.Done(text, now + UnreadableTimerRecheck) : TaskOutcome.Nothing(text, now + UnreadableTimerRecheck));
        }

        // ---------------------------------------------------------------- not enough crowns: forge gear for them

        /// <summary>Forging for crowns is wanted (the setting), possible (both of its safety guards are on) and not overdone in this task run.</summary>
        static bool CanForge(TaskContext ctx, ForgeUpgradeOptions options, RunState run)
        {
            return options.ForgeForCrowns && run.ForgeTries < MaxForgeRuns && ctx.Input.IsGuardEnabled(ForgeTask.StartGuard) && ctx.Input.IsGuardEnabled(ForgeTask.DecisionGuard);
        }

        /// <summary>
        /// The next Tier Up block cannot be paid (its price plus the crowns kept is above the balance). The owner (2026-11-11): "Forge upgrade should auto forge gear until
        /// the player has enough gold to start an upgrade, at which point it starts the upgrade and stops forging gear (unless auto forge gear is enabled)."
        /// The panel is closed, the game's Auto Forge runs (<see cref="AutoForgeRun"/>: its hammer reserve, the kept targets decided like Auto forge gear
        /// does) until the crowns reach <paramref name="needCrowns"/> (the price at its high end plus the crowns kept), and the panel is opened again
        /// (<paramref name="reopened"/>), so the existing verified Tier Up / Start Upgrade flow reads it and presses. Returns null with
        /// <paramref name="reopened"/>; otherwise the outcome that ends the task (the game is on Home).
        /// </summary>
        TaskOutcome ForgeForCrowns(TaskContext ctx, ForgeUpgradeOptions options, RunState run, double? needCrowns, string why, DateTime now, out bool reopened,
            double? oneBlock = null, int blocks = 1)
        {
            reopened = false;
            run.ForgeTries++;
            string head = char.ToUpperInvariant(why[0]) + why.Substring(1);
            Publish(ctx, now, run.Level, "waiting", null, run.LastFilled, run.LastTotal, head + " Forging gear for crowns.");

            // the panel closes (its X is verified); the forge runs from Home
            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Home);
            if (!nav.Arrived) return TaskHelpers.NavFailure(ctx, nav, "the home screen before forging for crowns");

            // A crown run can create a popup that blocks My stats. Check the same prerequisite as direct forging
            // while Home is still accessible, including when an earlier batch equipped a new item.
            string needs = ForgeTask.OwnCardNeeded(ctx);
            if (needs != null)
            {
                bool enabled = ctx.Settings.OwnCard != null && ctx.Settings.OwnCard.Enabled;
                var wait = Result(run, head + " Forging for crowns needs My stats: " + needs + ". "
                    + (enabled ? "Waiting for a fresh read." : "Turn on Read my stats."),
                    now + (enabled ? ForgeTask.NeedsStatsRecheck : ForgeTask.NeedsStatsOffRecheck));
                wait.WaitForCard = enabled;
                return wait;
            }

            var spec = new AutoForgeSpec
            {
                Owner = Id, ReserveHammers = options.Reserve(), MaxHammers = options.RunLimit(), StopAtCrowns = needCrowns,
                MaxTime = needCrowns.HasValue ? ForgeTime : BurstTime, MaxRestarts = 6,
                Purpose = needCrowns.HasValue ? "Forge upgrade (crowns)" : "Forge upgrade (crowns, price not read)"
            };
            AutoForgeResult r = AutoRun.Execute(ctx, spec, Popups, run.Popup);
            now = TaskHelpers.Now(ctx);   // forging takes minutes: "look again in ..." counts from its end
            if (r.Started)
            {
                run.ForgeRuns++;
                run.Did.Add("forged gear for crowns (" + r.HammersUsed.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " hammers, crowns " + (r.CrownsBefore.HasValue ? Amount(r.CrownsBefore.Value) : "?") + " to " + (r.CrownsAfter.HasValue ? Amount(r.CrownsAfter.Value) : "?") + ")");
                run.CrownsFloor = null;   // the balance rose: what stayed after an earlier payment no longer limits the next one
            }

            string recap = head + " ";
            if (r.Unavailable)
                return Result(run, recap + "Forge gear for crowns could not use the game's Auto button (" + r.WhyNot + "). Looking again in " + TaskHelpers.Duration(BlockedRecheck) + ".", now + BlockedRecheck);
            if (r.AlreadyRunning)
                return Result(run, "The game's own Auto Forge is already running, so nothing was started. Looking again in " + TaskHelpers.Duration(AutoRunningRecheck) + ".", now + AutoRunningRecheck);
            if (r.WaitForCard)
            {
                var wait = Result(run, recap + r.WhyNot + ".", now + ForgeTask.AfterEquipRecheck);
                wait.WaitForCard = ctx.Settings.OwnCard != null && ctx.Settings.OwnCard.Enabled;
                return wait;
            }
            if (r.NotStarted && r.PopupLeft && run.Popup.LeftForUser != null && !run.Popup.DryRun)
            {
                var pending = TaskOutcome.Nothing(head + " A waiting item blocked forging: " + run.Popup.LeftForUser, now.AddMinutes(10));
                pending.LeftForUser = run.Popup.LeftForUser;
                pending.LeftForStats = run.Popup.LeftForStats;
                pending.StopRound = true;
                return pending;
            }
            if (r.NotStarted)
            {
                // A count that could not be read is a passing hiccup: after progress in this run it is looked at again in the next round, not 20 minutes later
                // (live 2026-12-11 20:37: a tier block was bought, then "the hammer count could not be read" parked the forge upgrade).
                TimeSpan wait = r.ReserveReached ? BlockedRecheck : r.HammersUnread && run.Changed ? ForgeOnRecheck : ForgeAgainRecheck;
                return Result(run, recap + (r.ReserveReached ? "Forging gear for crowns is not possible: " : "Forging gear for crowns was skipped: ") + r.WhyNot + ". Looking again in " + TaskHelpers.Duration(wait) + ".", now + wait);
            }
            if (r.DryRun && !r.Started) return TaskHelpers.DryRun("forge gear for crowns");
            if (r.Failure != null)
            {
                if (r.Started && !r.GameClosed) r.Failure.Summary = "Forged gear for crowns: " + r.Describe() + " " + r.Failure.Summary;
                return r.Failure;
            }
            if (r.PopupLeft)
            {
                string left = run.Popup.LeftForUser ?? "a forged item";
                var o = TaskOutcome.Done("Forged gear for crowns: " + r.Describe() + " A forged item waits for you (" + left + "); the forge upgrade goes on after you decide.", now.AddMinutes(10));
                o.LeftForUser = left; o.LeftForStats = run.Popup.LeftForUser != null && run.Popup.LeftForStats; o.StopRound = true;
                return o;
            }
            if (r.Stopped) return Result(run, "Stopped: " + r.Describe(), now);
            // Without a price there is no goal: a burst that ended on its time (or the game ended it) is followed by a look at the panel, which says whether
            // the button is blue now. The reserve, or a hammer count that could not be watched, ends the forging as it does with a goal.
            bool burstDone = !needCrowns.HasValue && !r.ReserveReached && !r.Unreadable;
            // The goal is every empty block; when the forging stopped short of it but the crowns now pay for at least one block, the panel is
            // opened again and the verified Tier Up flow buys what they cover.
            bool someBlocks = blocks > 1 && oneBlock.HasValue && r.Started && r.CrownsAfter.HasValue && r.CrownsAfter.Value >= oneBlock.Value;
            // The forging stopped only because one hammer count could not be read (live 2026-12-11 20:57, after a stack sort): the hammers are not at the reserve,
            // so the panel is opened again and the pass goes on (each pass counts towards MaxForgeRuns, so this is bounded).
            bool readHiccup = r.Started && r.HammersUnread && !r.ReserveReached && !r.LimitReached && run.ForgeTries < MaxForgeRuns;
            if (!r.GoalReached && !burstDone && !someBlocks && !readHiccup)
            {
                TimeSpan again = r.ReserveReached && !r.Unreadable ? BlockedRecheck : (r.TimeUp || r.HammersUnread) && !r.LimitReached ? ForgeOnRecheck : ForgeAgainRecheck;
                string need = needCrowns.HasValue
                    ? (blocks > 1 ? "The " + blocks + " empty tier blocks need " + Amount(needCrowns.Value) + " crowns (their price and the crowns kept)" : "Tier Up needs " + Amount(needCrowns.Value) + " crowns (its price and the crowns kept)")
                    : "The upgrade button was grey (its price was not read)";
                return Result(run, need + " and you have " + (r.CrownsAfter.HasValue ? Amount(r.CrownsAfter.Value) : "fewer") + ". " + (r.ReserveReached && !r.Unreadable ? "The hammers are at the reserve of " + options.Reserve().ToString("N0", System.Globalization.CultureInfo.InvariantCulture)
                    : r.LimitReached ? "This run's limit of " + options.RunLimit().ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " hammers was reached"
                    : r.TimeUp ? "This pass reached its " + TaskHelpers.Duration(ForgeTime) + " limit and goes on in the next round"
                    : "The forge was stopped before the goal") + "; looking again in " + TaskHelpers.Duration(again) + ".", now + again);
            }

            // the goal is reached: the panel opens again and the existing flow reads the balance and presses
            TaskOutcome open = TaskHelpers.TapOrStop(ctx, Id, Catalog.Home.ForgeLevel, ScreenId.Home, "the Forge Level button");
            if (open != null) return open;
            WaitResult opened = TaskHelpers.WaitFor(ctx, 5, ScreenId.ForgePanel, ScreenId.ForgeUpgrade);
            if (!opened.Matched) return Unexpected(ctx, opened, "the forge panel did not open again after forging for crowns");
            reopened = true;
            return null;
        }

        // ================================================================ reading and closing

        /// <summary>A stop request, or a known blocker (maintenance, connection lost, signed in elsewhere) that showed up after a press.</summary>
        TaskOutcome Stopped(TaskContext ctx, Seen s)
        {
            if (TaskHelpers.IsCancelled(ctx)) return TaskHelpers.Cancelled();
            return s == null || s.C == null ? null : TaskHelpers.KnownBlocker(ctx, Id, s.C, s.Frame, "forge panel");
        }

        /// <summary>Done when this run pressed something (the summary says what), otherwise NothingToDo.</summary>
        static TaskOutcome Result(RunState run, string summary, DateTime next)
        {
            if (!run.Changed) return TaskOutcome.Nothing(summary, next);
            return TaskOutcome.Done(run.DidText + ". " + summary, next);
        }

        Seen ReadPanel(TaskContext ctx, int tries = ReadTries)
        {
            var seen = new Seen();
            for (int i = 0; i < tries; i++)
            {
                if (TaskHelpers.IsCancelled(ctx)) break;
                Frame frame;
                Classification c = ctx.Input.Look(out frame);
                seen.C = c; seen.Frame = frame; seen.Info = null;
                if (!seen.Forge) return seen;
                seen.Info = PanelReader(frame, ctx.Ocr);
                if (seen.Info != null && seen.Info.State != ForgePanelState.Unknown) return seen;
                if (i + 1 < tries) TaskHelpers.Pause(ctx, PollMs);
            }
            return seen;
        }

        /// <summary>Leaves the game on Home (the verified close X) and returns the outcome; a close that fails is reported instead of the outcome.</summary>
        TaskOutcome Close(TaskContext ctx, RunState run, TaskOutcome outcome)
        {
            if (ctx.Input.DryRun) return outcome;
            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Home);
            if (nav.Arrived) return SortLeftovers(ctx, run, outcome);
            TaskOutcome problem = TaskHelpers.NavFailure(ctx, nav, "the home screen after the forge panel");
            if (outcome.Status == TaskStatus.Attention)
            {
                // The attention note, its picture and its recheck time are worth more than the failed walk home (which would land on the
                // 5/15/30 back-off and lose the picture): keep them and add what happened on the way out.
                outcome.Summary += " " + problem.Summary;
                outcome.Attention += " " + problem.Summary;
                if (problem.StopRound) { outcome.StopRound = true; outcome.Blocker = problem.Blocker; }
                if (problem.ConnectionLost) outcome.ConnectionLost = true;
                return outcome;
            }
            problem.Summary = outcome.Summary + " " + problem.Summary;
            return problem;
        }

        /// <summary>
        /// After this run forged for crowns, kept items may still wait on the anvil when the task ends (live 2026-12-02 13:12: the last run stopped on the crown goal,
        /// its stack came after the look, the upgrade started, and the gear stayed there for the 4 days of the upgrade). On Home they are opened and decided like
        /// any other (sold or equipped by the usual rules), and the outcome says so. Nothing is done when no forging ran, the decision guard is off, or the outcome
        /// is an Attention; an item that cannot be decided is left and the outcome says why.
        /// </summary>
        TaskOutcome SortLeftovers(TaskContext ctx, RunState run, TaskOutcome outcome)
        {
            if (run.ForgeRuns == 0 || outcome == null || outcome.Status == TaskStatus.Attention || !ctx.Input.IsGuardEnabled(ForgeTask.DecisionGuard)) return outcome;
            Frame f;
            Classification c = BattleSupport.Look(ctx, out f);
            for (int k = 0; k < AutoForgeRun.AfterRunStackLooks && BattleSupport.Trusted(c, ScreenId.Home) && !c.ItemWaiting; k++)
            {
                ctx.Sleep(PollMs);
                c = BattleSupport.Look(ctx, out f);
            }
            if (!(BattleSupport.Trusted(c, ScreenId.Home) && c.ItemWaiting) && !BattleSupport.Trusted(c, ScreenId.ForgedItem)) return outcome;
            int handled = run.Popup.Handled, sold = run.Popup.Sold, equipped = run.Popup.EquippedCount;
            var res = new AutoForgeResult();
            bool clear = AutoRun.SortWaitingItems(ctx, Popups, run.Popup, res, true, ref f, ref c);
            int n = run.Popup.Handled - handled;
            string note = n > 0 ? " Then sorted the " + n + " forged item" + (n == 1 ? "" : "s") + " left on the anvil (sold " + (run.Popup.Sold - sold) + ", equipped " + (run.Popup.EquippedCount - equipped) + ")." : "";
            if (!clear && res.Failure != null)
            {
                res.Failure.Summary = outcome.Summary + note + " " + res.Failure.Summary;
                return res.Failure;
            }
            if (!clear && res.StopReason != null) note += " Forged items were left on the anvil: " + res.StopReason + ".";
            outcome.Summary += note;
            if (res.PopupLeft && run.Popup.LeftForUser != null && !run.Popup.DryRun) { outcome.LeftForUser = run.Popup.LeftForUser; outcome.LeftForStats = run.Popup.LeftForStats; }
            if (n > 0) ctx.Info("Sorted the forged items left on the anvil after the forge upgrade" + (note.Length > 0 ? ":" + note : "."));
            return outcome;
        }

        TaskOutcome Finish(TaskContext ctx, RunState run, DateTime now, string note)
        {
            Publish(ctx, now, run.Level, "complete", null, run.LastFilled, run.LastTotal, note);
            // After a claim the next level's first Tier Up may be there already: look again in minutes, not hours.
            TimeSpan again = run.Claimed > 0 ? AfterClaimRecheck : BlockedRecheck;
            return Close(ctx, run, TaskOutcome.Done(run.DidText + ". " + note, now + again));
        }

        /// <summary>A press that the game did not confirm: stop, keep a picture, never press again.</summary>
        TaskOutcome Unconfirmed(TaskContext ctx, RunState run, string why, string state = "unknown", Frame picture = null)
        {
            Frame frame = picture ?? ctx.Input.LastFrame;
            DateTime now = TaskHelpers.Now(ctx);
            Publish(ctx, now, run.Level, state, null, run.LastFilled, run.LastTotal, why);
            TaskOutcome o = TaskHelpers.AttentionWithFrame(ctx, Id, frame, why + ".", now + UnknownRecheck);
            if (run.Changed) { o.Summary += " (Done so far: " + run.DidText + ".)"; if (o.Attention != null) o.Attention += " (Done so far: " + run.DidText + ".)"; }
            return Close(ctx, run, o);
        }

        /// <summary>
        /// The press was sent but the window ended without the expected change. When the last frame was neither the forge panel nor Home
        /// (a celebration or confirmation nobody has captured) the note says so instead of "the level did not change".
        /// </summary>
        TaskOutcome AfterPress(TaskContext ctx, RunState run, Seen last, string pressed, string unchanged, string state)
        {
            if (last != null && !last.Forge && !IsHome(last))
            {
                string screen = last.C == null ? "unknown" : last.C.Id.ToString();
                string why = pressed + " was pressed (the press was sent) and the game then showed a screen Anvil Aide does not know (it reads " + screen +
                    "). A picture of it is saved; no other forge button was pressed and the press will not be repeated";
                return Unconfirmed(ctx, run, why, state, last.Frame);
            }
            return Unconfirmed(ctx, run, unchanged, state, last == null ? null : last.Frame);
        }

        static bool IsHome(Seen s) { return s != null && s.C != null && s.C.Id == ScreenId.Home && s.C.Confidence >= ScreenClassifier.Trusted; }

        /// <summary>One printed unit of a price whose step is unknown (a reader that did not say): a tenth of its leading power of ten.</summary>
        /// <summary>
        /// The tier blocks still to buy at the shown price: a Tier Up at block 6/10 has 4 (the next one and the three after it, all at the same price
        /// within a level, the owner 2026-11-19). 1 for a Start Upgrade or when the bar was not read.
        /// </summary>
        internal static int EmptyBlocks(ForgePanelInfo info)
        {
            if (info.ActionKind != ForgeLabelKind.TierUp || !info.TierFilled.HasValue || !info.TierTotal.HasValue) return 1;
            int left = info.TierTotal.Value - info.TierFilled.Value;
            return left >= 1 && left <= info.TierTotal.Value ? left : 1;
        }

        static string AllBlocks(int blocks, double price) { return blocks > 1 ? " (the " + blocks + " empty blocks cost " + Amount(blocks * price) + ")" : ""; }

        static double DefaultStep(double price) { return Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1, price)))) / 10; }

        /// <summary>The panel is not something this task knows: no tap, a saved picture, the verified close X, and a note for the owner.</summary>
        TaskOutcome UnknownPanel(TaskContext ctx, Seen s, RunState run, string why)
        {
            DateTime now = TaskHelpers.Now(ctx);
            Frame frame = (s != null ? s.Frame : null) ?? ctx.Input.LastFrame;
            Publish(ctx, now, run.Level, "unknown", null, run.LastFilled, run.LastTotal, why);
            TaskOutcome o = TaskHelpers.AttentionWithFrame(ctx, Id, frame, "Forge upgrade: " + why + ". Nothing was pressed.", now + UnknownRecheck);
            if (run.Changed) o.Summary += " (Done so far: " + run.DidText + ".)";
            return Close(ctx, run, o);
        }

        TaskOutcome Unexpected(TaskContext ctx, WaitResult w, string what)
        {
            Frame frame = w.Frame ?? ctx.Input.LastFrame;
            ScreenId seen = w.Last == null ? ScreenId.Unknown : w.Last.Id;
            TaskOutcome blocker = TaskHelpers.KnownBlocker(ctx, Id, w.Last, frame, what);
            if (blocker != null) return blocker;
            if (seen == ScreenId.Home) return TaskHelpers.FailWithFrame(ctx, Id, frame, "Forge upgrade stalled: " + what, "the screen is still Home");
            TaskOutcome o = TaskHelpers.AttentionWithFrame(ctx, Id, frame, "Forge upgrade: " + what + " (the screen reads " + seen + "). Nothing else was tapped.", TaskHelpers.Now(ctx) + UnknownRecheck);
            TaskHelpers.GoHome(ctx, Id);
            return o;
        }

        // ================================================================ knowledge and text

        static void Publish(TaskContext ctx, DateTime now, int level, string state, DateTime? done, int filled, int total, string note)
        {
            try
            {
                ctx.Knowledge.ForgeUpgrade = new ForgeUpgradeStatus { ObservedUtc = now, Level = level, State = state, DoneUtc = done, TierFilled = filled, TierTotal = total, Note = note };
            }
            catch (Exception ex) { ctx.Warn("Could not publish the forge upgrade status: " + ex.Message); }
        }

        static string Lv(int level) { return level > 0 ? level.ToString(System.Globalization.CultureInfo.InvariantCulture) : "?"; }

        static string Amount(double v)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (v >= 1e9) return (v / 1e9).ToString("0.##", inv) + "b";
            if (v >= 1e6) return (v / 1e6).ToString("0.##", inv) + "m";
            if (v >= 1e3) return (v / 1e3).ToString("0.##", inv) + "k";
            return v.ToString("0.##", inv);
        }
    }
}
