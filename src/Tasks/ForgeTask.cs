using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// <b>Auto forge gear</b> (task id "forge"; the owner, 2026-11-05: "an option to auto forge gear that keeps me strong"). Off by default.
    /// <para>A run, from Home: read the hammer count (unreadable means no forging), then loop while fewer than
    /// <see cref="ForgeOptions.HammersPerRun"/> hammers were used and the hammers left stay above <see cref="ForgeOptions.ReserveHammers"/>:
    /// tap the anvil (guard "forge": one hammer, one item), wait for the forged-item popup, read both cards, compare them with the own stat
    /// card (<see cref="ItemDelta"/>, always an estimate), let <see cref="GearPolicy"/> decide, and tap Equip or Sell (guard
    /// "forge-decision"). Every item is published to <see cref="Knowledge.Gear"/> and appended to the "gear" history with the decision.</para>
    /// <para>Safety, in order: a complete own card no older than OwnCard.RefreshHours plus an hour (not the estimate left by an earlier Equip, and
    /// not after the engine saw the power on Home change) or no hammer is spent; a popup that cannot be read or compared, whose name-plate power
    /// differs from the own card's, or a guard that is off, is left on screen for the owner and the run stops (TaskOutcome.LeftForUser names it; the same
    /// popup is not decided or recorded again until the own card changes); Stop or switching the task off ends the run before the next anvil tap
    /// and leaves a popup instead of tapping Sell or Equip; any other screen than the popup or Home stops the run; after an Equip the run stops
    /// (the own card is an estimate until My stats reads it again). Dry run stops after the first recorded tap. With
    /// <see cref="TaskContext.PopupOnly"/> only the popup on screen is dealt with.</para>
    /// <para>A forged-item popup already on screen when the task starts (left over, or from the owner's own forging) is handled first, the same way.
    /// Since 0.3.6 (the owner, 2026-11-11: "Auto forge gear should use the auto button") the forging itself is the game's own Auto Forge when the
    /// "auto-forge" guard is on: <see cref="AutoForgeRun"/> starts it from Home, watches it (hammers, the reserve and <see cref="ForgeOptions.HammersPerRun"/>)
    /// and stops it with the verified spinning icon; the items the game sells itself are not seen, and the kept targets that wait as popups are decided
    /// by <see cref="HandlePopups"/> as described above. The anvil loop is the fallback when the Auto button cannot be used. Forge.AutoForge and
    /// Forge.AutoDecide stay in the settings file only for old installs and do nothing.</para>
    /// </summary>
    public sealed class ForgeTask : BattleTaskBase
    {
        /// <summary>Guard of Home.Anvil (spends one hammer per tap).</summary>
        public const string AnvilGuard = "forge";
        /// <summary>The legacy game Auto Forge guard. Kept so the catalog target and the engine's managed guards stay consistent; nothing here taps it.</summary>
        public const string StartGuard = "auto-forge";
        /// <summary>Guard of ForgedItem.Equip and ForgedItem.Sell.</summary>
        public const string DecisionGuard = "forge-decision";

        /// <summary>After an Equip: when the next run may start. My stats has to read the new gear first (the engine notices the changed power on Home).</summary>
        public static readonly TimeSpan AfterEquipRecheck = TimeSpan.FromMinutes(5);
        /// <summary>No usable own card yet: look again soon (an hour when My stats is switched off, because nothing would publish one).</summary>
        public static readonly TimeSpan NeedsStatsRecheck = TimeSpan.FromMinutes(10);
        public static readonly TimeSpan NeedsStatsOffRecheck = TimeSpan.FromHours(1);
        /// <summary>Hammers at or below the reserve: they come back slowly, so look again later.</summary>
        public static readonly TimeSpan BelowReserveRecheck = TimeSpan.FromHours(2);
        /// <summary>The tap on Sell/Equip is followed by Home within this long.</summary>
        public static readonly TimeSpan DecisionTimeout = TimeSpan.FromSeconds(8);

        const int PopupPolls = 25, PopupPollMs = 300;

        /// <summary>Why a run ended because the user (or the settings) said so.</summary>
        const string StopReason = "Auto forge gear was switched off or Stop was pressed";
        const string StopText = "Stopped: " + StopReason + ".";

        /// <summary>The power on the name plate may differ from the own card's power by this much (the engine's own threshold for "gear changed").</summary>
        const double PowerTolerance = 0.002;

        public override string Id { get { return TaskIds.Forge; } }
        public override string Name { get { return TaskIds.DisplayName(TaskIds.Forge); } }

        public override bool IsEnabled(AutomationSettings settings)
        {
            // The dashboard toggle is "Auto forge gear". Comparing a forged item on screen is passive watch's job and needs no task.
            return settings != null && settings.Forge != null && settings.Forge.AutoForgeGear;
        }

        // Test seams: the real readers by default.
        /// <summary>The game's Auto Forge run (its readers are test seams; the hammer reader is this task's <see cref="HammerReader"/>).</summary>
        public readonly AutoForgeRun AutoRun;

        public ForgeTask()
        {
            // Home before and after a run: this task's reader. DURING a run the real reader is the strict one (a covered count is "unreadable", never a wrong number);
            // a test that replaces HammerReader gets its own reader in both places.
            AutoRun = new AutoForgeRun
            {
                HammerReader = (f, o) => HammerReader(f, o),
                RunHammerReader = (f, o) => ReferenceEquals(HammerReader, RealHammers) ? Readers.HammersWhileForging(f, o) : HammerReader(f, o)
            };
        }

        public Func<Frame, IOcr, ForgedItemInfo> ItemReader = Readers.ForgedItem;
        static readonly Func<Frame, IOcr, HammerInfo> RealHammers = Readers.Hammers;
        public Func<Frame, IOcr, HammerInfo> HammerReader = RealHammers;
        /// <summary>The power on the name plate (it shows behind the popup too); null = unreadable.</summary>
        public Func<Frame, IOcr, double?> PowerReader = Readers.HomePower;

        /// <summary>Next: the game showed the next queued forged-item popup at once; it is in <see cref="RunState.NextPopup"/> and is a new item to decide.</summary>
        internal enum StepEnd { Sold, Equipped, Left, DryRun, Failed, Next }

        /// <summary>Queued target items that are dealt with one after the other in one go (a run of the owner's own Auto Forge can queue a handful).</summary>
        const int MaxQueuedPopups = 25;

        internal sealed class RunState
        {
            /// <summary>Anvil taps that were sent (one hammer each).</summary>
            public int Used;
            /// <summary>Items decided (Equip, Sell or left), including a popup that was waiting when the run started.</summary>
            public int Handled, Sold;
            public string EquippedText, LeftText;
            /// <summary>"item: reason" for a popup that stays on screen for the user (becomes TaskOutcome.LeftForUser).</summary>
            public string LeftForUser;
            /// <summary>The popup was left while the own card was not a fresh, complete read (becomes TaskOutcome.LeftForStats).</summary>
            public bool LeftForStats;
            /// <summary>The popup was already left earlier and nothing has changed: nothing was decided or recorded this time.</summary>
            public bool Waiting;
            /// <summary>Hammers believed left (null until the count was read).</summary>
            public double? Remaining;
            public Frame Home;
            public bool DryRun;
            /// <summary>An Equip was tapped in this run: the own card is the estimate that Equip left (accepted for the queued popups that follow at once).</summary>
            public bool EquippedAny;
            /// <summary>The next queued popup (StepEnd.Next).</summary>
            public Frame NextPopup;
            /// <summary>The task name every tap carries (null: this task's own id). The forge upgrade decides the popups of its own Auto Forge runs under its name.</summary>
            public string Owner;
            /// <summary>Items equipped in this state.</summary>
            public int EquippedCount;
        }

        /// <summary>
        /// Decides the forged-item popup on <paramref name="popup"/> and every popup that follows it at once, for the Auto Forge run (<see cref="AutoForgeRun"/>):
        /// the same read / compare / <see cref="GearPolicy"/> / Equip + sell-the-replaced-item steps as Auto forge gear's own loop. The popup ends with Home or the
        /// running Auto screen (<see cref="StepEnd.Sold"/> / <see cref="StepEnd.Equipped"/>), is left for you (<see cref="StepEnd.Left"/>), or fails
        /// (<see cref="StepEnd.Failed"/>, with the outcome to return).
        /// </summary>
        internal StepEnd HandlePopups(TaskContext ctx, RunState st, Frame popup, out TaskOutcome failure)
        {
            return Chain(ctx, ctx.Settings.Forge, st, popup, out failure);
        }

        // ================================================================ a forged item waiting on the anvil

        /// <summary>At most this many items waiting on the anvil one after the other are opened in one go. An Auto Forge run with "Continue forging when target
        /// equipment is found" stacks every kept target on the anvil (live 2026-11-19: about a dozen), and each tap on the stack opens one of them.</summary>
        internal const int MaxWaitingItems = 40;

        /// <summary>
        /// Why an item waiting on the anvil is not opened now, or null when it may be: opening it only makes sense when it can be decided (the decision guard is on and the
        /// own card is complete and recent). Text for "a forged item is waiting on the anvil, and ...".
        /// </summary>
        internal string WaitingItemBlocked(TaskContext ctx, RunState st = null)
        {
            if (!ctx.Input.IsGuardEnabled(DecisionGuard)) return "the '" + DecisionGuard + "' safety guard is off, so it is left alone";
            // the rest of a stack after an Equip in this same go: the estimate that Equip left is the best card there is (as for queued popups)
            string needs = OwnCardNeeded(ctx, st != null && st.EquippedAny);
            return needs == null ? null : "it cannot be decided yet: " + needs;
        }

        /// <summary>True when Home shows an item card on the anvil right now (read only).</summary>
        bool ItemWaitingNow(TaskContext ctx)
        {
            try { Frame f; Classification c = BattleSupport.Look(ctx, out f); return BattleSupport.Trusted(c, ScreenId.Home) && c.ItemWaiting; }
            catch (DeviceException) { return false; }
        }

        /// <summary>
        /// Which of the two waiting-card targets lands on the front card now (<see cref="Catalog.Home.WaitingCardFor"/>): x 500, or x 440 for a large stack. Either is
        /// verified again by SafeInput on its own fresh frame, so a look that is out of date only costs a refused tap.
        /// </summary>
        static Target WaitingCardTarget(TaskContext ctx)
        {
            try { Frame f; ctx.Input.Look(out f); return Catalog.Home.WaitingCardFor(f == null ? null : new FrameFacts(f, null)); }
            catch (DeviceException) { return Catalog.Home.WaitingItem; }
        }

        /// <summary>
        /// Home shows an item card where the anvil belongs (live 2026-11-11, the game kept an item after a crash): ONE verified tap on the card (Catalog.Home.WaitingItem) opens
        /// the usual forged-item popup, which is decided by <see cref="Chain"/> like any other (Equip, Sell, left for you, queued popups). Ends with Home (<see cref="StepEnd.Sold"/>
        /// or <see cref="StepEnd.Equipped"/>), a popup left for you, a dry run or a failure (<paramref name="failure"/>). Nothing is tapped when the card cannot be verified.
        /// </summary>
        internal StepEnd OpenWaitingItem(TaskContext ctx, RunState st, out TaskOutcome failure)
        {
            failure = null;
            string owner = st.Owner ?? Id;
            InputResult tap = ctx.Input.Tap(WaitingCardTarget(ctx), ScreenId.Home, owner);
            if (!tap.Ok)
            {
                failure = TaskOutcome.Refused(tap, Summary(st, "The forged item waiting on the anvil was not opened: " + tap.Reason + "."));
                return StepEnd.Failed;
            }
            if (!tap.Sent) { st.DryRun = true; return StepEnd.DryRun; }
            ctx.Info("A forged item was waiting on the anvil (the game kept it); opened it.");
            WaitResult opened = ctx.Input.WaitFor(new[] { ScreenId.ForgedItem }, BattleSupport.OpenTimeout);
            if (!opened.Matched)
            {
                if (BattleSupport.IsUnknown(opened.Last)) failure = Prefixed(st, BattleSupport.NeedsCapture(ctx, "forged item after tapping the item on the anvil", opened.Frame, ctx.Clock.UtcNow.AddHours(1)));
                else failure = Stopped(st, TaskStatus.Blocked, "After tapping the item waiting on the anvil the game showed " + opened.Last.Id + " instead of the forged item; stopped.", BattleSupport.SaveFrame(ctx, opened.Frame, "forge-waiting-" + opened.Last.Id), opened.Last.ToString());
                return StepEnd.Failed;
            }
            return Chain(ctx, ctx.Settings.Forge, st, opened.Frame, out failure);
        }

        /// <summary>
        /// Goes to Home and opens an item that waits on the anvil, until Home shows the anvil and its hammer count (<see cref="RunState.Home"/> is that frame). Null: Home with the
        /// anvil. Otherwise the outcome that ends the task (an Equip ends the run, a popup left for you, a dry run, a failure, or a card that stays).
        /// </summary>
        TaskOutcome HomeWithoutWaitingItem(TaskContext ctx, ForgeOptions opt, RunState st, DateTime now)
        {
            for (int i = 0; i <= MaxWaitingItems; i++)
            {
                Frame look = null;
                Classification c;
                // after a decision the game may open the stack's next item by itself (live 2026-11-19): that popup is decided where it is, with no tap and no
                // navigation (the navigator never leaves a forged-item popup). The stack itself is tapped only once it has stayed popup-free for a few looks.
                bool popupOpen = false;
                if (i > 0)
                {
                    c = BattleSupport.Look(ctx, out look);
                    for (int k = 0; k < AutoForgeRun.StackSettleLooks && !BattleSupport.Trusted(c, ScreenId.ForgedItem); k++)
                    {
                        ctx.Sleep(AutoForgeRun.PollMs);
                        c = BattleSupport.Look(ctx, out look);
                    }
                    popupOpen = BattleSupport.Trusted(c, ScreenId.ForgedItem);
                    if (!popupOpen && BattleSupport.Trusted(c, ScreenId.Home)) st.Home = look;
                }
                if (!popupOpen)
                {
                    if (st.Home == null)
                    {
                        NavResult nav = BattleSupport.Go(ctx, Id, ScreenId.Home);
                        if (!nav.Arrived) return TaskOutcome.FromNav(nav);
                        st.Home = ctx.Input.Capture();
                    }
                    c = BattleSupport.Look(ctx, out look);
                    if (!(BattleSupport.Trusted(c, ScreenId.Home) && c.ItemWaiting)) { if (BattleSupport.Trusted(c, ScreenId.Home)) st.Home = look; return null; }
                }
                if (i == MaxWaitingItems) return TaskOutcome.Nothing(Summary(st, "Auto forge gear opened " + MaxWaitingItems + " forged items waiting on the anvil and more are still there; the rest are opened on the next run."), now.AddMinutes(Math.Max(15, opt.EveryMinutes)));
                string cannot = WaitingItemBlocked(ctx, st);
                if (cannot != null) return TaskOutcome.Nothing(Summary(st, "Auto forge gear skipped: a forged item is waiting on the anvil, and " + cannot + "."), now.AddMinutes(Math.Max(15, opt.EveryMinutes)));
                TaskOutcome failure;
                StepEnd end;
                if (popupOpen)
                {
                    ctx.Info("The game opened the next forged item of the stack by itself; deciding it.");
                    end = Chain(ctx, opt, st, look, out failure);
                }
                else end = OpenWaitingItem(ctx, st, out failure);
                if (end == StepEnd.Failed) return failure;
                if (end == StepEnd.DryRun) return TaskOutcome.Done(Summary(st, "Dry run: the tap on the item waiting on the anvil was recorded but not sent, so the run stops here."), now.AddMinutes(opt.EveryMinutes));
                if (end != StepEnd.Sold) return Finish(ctx, opt, st, end);
                st.Home = null;   // the anvil is back (or the next kept item): Home is looked at again
            }
            return null;
        }

        protected override TaskOutcome RunCore(TaskContext ctx)
        {
            var st = new RunState();
            TaskOutcome outcome = RunItems(ctx, st);
            // A popup that was left on screen: the engine shows it, pushes it once, keeps BlueStacks open and does not run more tasks in this round.
            // (A dry run leaves nothing for the user: its tap was never sent.)
            if (outcome != null && st.LeftForUser != null && !st.DryRun) { outcome.LeftForUser = st.LeftForUser; outcome.LeftForStats = st.LeftForStats; outcome.StopRound = true; }
            return outcome;
        }

        TaskOutcome RunItems(TaskContext ctx, RunState st)
        {
            ForgeOptions opt = ctx.Settings.Forge;
            DateTime now = ctx.Clock.UtcNow;
            if (!opt.AutoForgeGear) return TaskOutcome.Nothing("Auto forge gear is off.", now.AddHours(24));

            Frame frame;
            Classification c = BattleSupport.Look(ctx, out frame);

            // ---- the game's own Auto Forge is running (yours, or one left by an earlier run): it is not touched
            if (BattleSupport.Trusted(c, ScreenId.AutoRunning))
            {
                // The run Anvil Aide started before the game crashed shows its spinner again: it is stopped (verified stop). Any other run is not touched.
                if (!AutoForgeRun.OwnInterruptedRun(ctx, c))
                    return TaskOutcome.Nothing("The game's own Auto Forge is already running (the Auto button is a spinning icon), so nothing was started. Looking again in " + AlreadyRunningRecheck.TotalMinutes.ToString("0", CultureInfo.InvariantCulture) + " minutes.", now + AlreadyRunningRecheck);
                AutoForgeResult stopped = AutoRun.StopInterrupted(ctx, Id, this, st);
                if (stopped.Failure != null) return stopped.Failure;
                if (stopped.PopupLeft) return Finish(ctx, opt, st, StepEnd.Left);
                c = BattleSupport.Look(ctx, out frame);
            }
            else AutoForgeRun.OwnInterruptedRun(ctx, c);   // Home: the interrupted run did not resume, nothing is left to stop

            // ---- a forged item is already waiting (left over, or the owner forged by hand): it is dealt with first, by the same rules
            if (BattleSupport.Trusted(c, ScreenId.ForgedItem))
            {
                TaskOutcome failure;
                StepEnd end = Chain(ctx, opt, st, frame, out failure);
                if (end == StepEnd.Failed) return failure;
                if (end != StepEnd.Sold) return Finish(ctx, opt, st, end);
                if (ctx.PopupOnly) return TaskOutcome.Done(Summary(st, "Dealt with the forged item that was waiting."), now.AddMinutes(opt.EveryMinutes));
            }
            else
            {
                // The game left the popup (the owner decided it): an identical item forged later is a new one. One unreadable frame (a transition or an
                // animation over the popup) is not "left": the popup may still be there and must not be decided and recorded a second time.
                if (!BattleSupport.IsUnknown(c)) BattleGear.ClearWaiting(ctx);
                // The engine hands over a popup it saw at the start of the round; it is gone, and the regular run does the forging.
                if (ctx.PopupOnly) return TaskOutcome.Nothing("No forged item is on screen any more.", now.AddMinutes(Math.Min(10, opt.EveryMinutes)));
            }

            // ---- no hammer is spent without a usable own card
            string needs = OwnCardNeeded(ctx);
            if (needs != null) return NeedsStats(ctx, st, needs);
            // Forging needs the decision guard and one way to forge: the game's Auto button ("auto-forge") or, when that cannot be used, the anvil ("forge").
            bool autoGuard = ctx.Input.IsGuardEnabled(StartGuard), anvilGuard = ctx.Input.IsGuardEnabled(AnvilGuard);
            if (!ctx.Input.IsGuardEnabled(DecisionGuard) || (!autoGuard && !anvilGuard))
                return TaskOutcome.Nothing(Summary(st, "Auto forge gear is on in the settings but its safety guards ('" + StartGuard + "', '" + AnvilGuard + "', '" + DecisionGuard + "') are off, so nothing is forged."), now.AddHours(1));

            // ---- from Home: the hammer count
            TaskOutcome atHome = HomeWithoutWaitingItem(ctx, opt, st, now);
            if (atHome != null) return atHome;
            double? hammers = ReadHammers(ctx, st.Home);
            if (!hammers.HasValue)
                return TaskOutcome.Nothing(Summary(st, "Auto forge gear skipped: " + (ItemWaitingNow(ctx) ? "a forged item is waiting on the anvil, so the hammer count is hidden" : "the hammer count could not be read") + ", and hammers that cannot be counted are not spent."), now.AddMinutes(Math.Max(15, opt.EveryMinutes)));
            st.Remaining = hammers.Value;
            if (st.Remaining.Value - opt.ReserveHammers <= 0)
                return TaskOutcome.Nothing(Summary(st, "Auto forge gear skipped: " + BattleSupport.Amount(st.Remaining.Value) + " hammers is not above the reserve of " + opt.ReserveHammers.ToString("N0", CultureInfo.InvariantCulture) + "."),
                    now + Longer(opt, BelowReserveRecheck));

            // ---- the owner (2026-11-11): "Auto forge gear should use the auto button". The game's own run does the forging; the anvil below is the fallback
            // for when the Auto button cannot be used (not verified, a hammer limit below the game's batch).
            if (autoGuard)
            {
                TaskOutcome viaAuto = RunViaAuto(ctx, opt, st, anvilGuard);
                if (viaAuto != null) return viaAuto;
            }

            // ---- the loop: one hammer, one item
            StepEnd last = StepEnd.Sold;
            while (st.Used < opt.HammersPerRun && st.Remaining.Value - opt.ReserveHammers > 0)
            {
                // Stop pressed, or Auto forge gear switched off (or its guards) while the run was going: no more hammers.
                if (!ctx.Continue) return Stopped(st, TaskStatus.Blocked, StopText, null);
                needs = OwnCardNeeded(ctx);
                if (needs != null) return NeedsStats(ctx, st, needs);

                InputResult tap = ctx.Input.Tap(Catalog.Home.Anvil, ScreenId.Home, Id);
                if (!tap.Ok)
                {
                    TaskOutcome refused = TaskOutcome.Refused(tap, Summary(st, "The anvil was not tapped: " + tap.Reason + "."));
                    return refused;
                }
                if (!tap.Sent)
                {
                    st.DryRun = true;
                    return TaskOutcome.Done(Summary(st, "Dry run: the anvil tap was recorded but not sent, so the run stops here."), now.AddMinutes(opt.EveryMinutes));
                }
                st.Used++;
                st.Remaining = st.Remaining.Value - 1;

                Frame popup;
                TaskOutcome notShown = WaitForPopup(ctx, st, out popup);
                if (notShown != null) return notShown;

                TaskOutcome failure;
                last = Chain(ctx, opt, st, popup, out failure);
                if (last == StepEnd.Failed) return failure;
                if (last != StepEnd.Sold) break;
                RefreshRemaining(ctx, st);
            }
            return Finish(ctx, opt, st, last);
        }

        // ================================================================ the game's Auto Forge

        /// <summary>The game's own Auto Forge was already running: look again after this long.</summary>
        public static readonly TimeSpan AlreadyRunningRecheck = TimeSpan.FromMinutes(10);

        /// <summary>
        /// One Auto forge gear run through the game's Auto button: the shared <see cref="AutoForgeRun"/> (limited by <see cref="ForgeOptions.HammersPerRun"/> and
        /// <see cref="ForgeOptions.ReserveHammers"/>) and the decisions on the kept targets that follow. Null: the Auto button cannot be used and the anvil is
        /// allowed instead (the caller carries on with its anvil loop).
        /// </summary>
        TaskOutcome RunViaAuto(TaskContext ctx, ForgeOptions opt, RunState st, bool anvilGuard)
        {
            DateTime now = ctx.Clock.UtcNow;
            var spec = new AutoForgeSpec
            {
                Owner = Id, ReserveHammers = opt.ReserveHammers, MaxHammers = opt.HammersPerRun, MaxTime = TimeSpan.FromSeconds(Math.Min(4 * 3600, 60 + (double)opt.HammersPerRun)), MaxRestarts = 3, Purpose = "Auto forge gear"
            };
            AutoForgeResult r = AutoRun.Execute(ctx, spec, this, st);

            if (r.WaitForCard) return NeedsStats(ctx, st, r.WhyNot);
            if (r.Unavailable)
            {
                if (anvilGuard) { ctx.Info("Auto forge gear: " + r.WhyNot + "; forging with the anvil instead."); return null; }
                return TaskOutcome.Nothing(Summary(st, "Auto forge gear could not use the game's Auto button (" + r.WhyNot + ") and the anvil guard is off, so nothing was forged."), now.AddHours(1));
            }
            if (r.AlreadyRunning)
                return TaskOutcome.Nothing("The game's own Auto Forge is already running, so nothing was started. Looking again in " + AlreadyRunningRecheck.TotalMinutes.ToString("0", CultureInfo.InvariantCulture) + " minutes.", now + AlreadyRunningRecheck);
            if (r.NotStarted)
                return TaskOutcome.Nothing(Summary(st, "Auto forge gear skipped: " + r.WhyNot + "."), r.ReserveReached ? now + Longer(opt, BelowReserveRecheck) : now.AddMinutes(Math.Max(15, opt.EveryMinutes)));
            if (r.DryRun && !r.Started)
            {
                st.DryRun = true;
                return TaskOutcome.Done(Summary(st, r.WhyNot), now.AddMinutes(opt.EveryMinutes));
            }
            if (r.Failure != null)
            {
                if (r.Started && !r.GameClosed) r.Failure.Summary = AutoText(r, st) + " " + r.Failure.Summary;
                return r.Failure;
            }

            string text = AutoText(r, st);
            if (r.Stopped) return new TaskOutcome { Status = TaskStatus.Blocked, Summary = text + " " + StopText };
            DateTime next;
            string tail;
            if (st.LeftForUser != null) { tail = "The popup stays on screen for you."; next = now.AddMinutes(Math.Min(10, opt.EveryMinutes)); }
            else if (st.EquippedAny) { tail = "Stopped after the Equip: My stats reads the new gear before the next run."; next = now + AfterEquipRecheck; }
            else if (r.ReserveReached && !r.Unreadable) { tail = "Reached the reserve of " + opt.ReserveHammers.ToString("N0", CultureInfo.InvariantCulture) + " hammers."; next = now + Longer(opt, BelowReserveRecheck); }
            else { tail = ""; next = now.AddMinutes(opt.EveryMinutes); }
            return TaskOutcome.Done(text + (tail.Length > 0 ? " " + tail : ""), next);
        }

        /// <summary>"The game's Auto Forge ran 1 time and used about 140 hammers (15,113 left); crowns 3.52k to 14.2k; that is about 137 items forged and sold by the game (one per hammer), and 3 kept (...). Kept items: equipped Void Necklace (...)."</summary>
        static string AutoText(AutoForgeResult r, RunState st)
        {
            string text = r.Describe();
            var parts = new List<string>();
            if (st.EquippedText != null) parts.Add("equipped " + st.EquippedText);
            if (st.LeftText != null) parts.Add("left " + st.LeftText + " for you");
            return parts.Count == 0 ? text : text + " Kept items: " + string.Join("; ", parts) + ".";
        }

        // ================================================================ one item

        /// <summary>
        /// Handles the forged-item popup on <paramref name="popup"/>: read, compare, decide, tap Equip or Sell, record, and wait for Home.
        /// Returns what happened; <see cref="StepEnd.Failed"/> comes with the outcome to return.
        /// </summary>
        StepEnd Step(TaskContext ctx, ForgeOptions opt, RunState st, Frame popup, out TaskOutcome failure)
        {
            failure = null;
            ForgedItemInfo info = ReadPopup(ctx, ref popup);
            string itemName = ItemName(info);
            bool readable = BattleGear.Readable(info);

            // ---- the swapped popup an Equip leaves: the replaced item is sold without a second decision, when it is the swap Anvil Aide made.
            // Any other popup of that shape (the owner equipped by hand, or the cards cannot be matched) is never decided on: it is left.
            string swapWhy = null;
            if (BattleGear.LooksSwapped(info))
            {
                ForgedItemInfo before = BattleGear.PendingSwap(ctx);
                swapWhy = before == null ? "it shows an item that was just equipped, but Anvil Aide did not equip it" : BattleGear.SwapMismatch(before, info);
                if (swapWhy == null) return SellReplaced(ctx, st, info, out failure);
                swapWhy = "this looks like the swapped popup after an Equip, but " + swapWhy;
            }

            // ---- the same popup that was already left (and the own card has not changed since): nothing to decide, nothing to record
            // The same waiting Delta Armor read as level 112, 12 and 312. Level is not used in a decision.
            // Ignore it only when retaining a refusal. Swap checks and OCR agreement keep exact levels.
            string signature = readable ? BattleGear.Signature(info, ctx.Knowledge.OwnCard, waitingOnly: true) : null;
            string earlier;
            bool statsOnly;
            if (signature != null && BattleGear.IsWaiting(ctx, signature, out earlier, out statsOnly))
            {
                st.Waiting = true;
                st.LeftText = itemName + " (" + Trim(earlier) + ")";
                st.LeftForUser = itemName + ": " + Trim(earlier);
                st.LeftForStats = statsOnly && swapWhy == null && info.Confidence >= 1 && ctx.Input.IsGuardEnabled(DecisionGuard);
                return StepEnd.Left;
            }

            // ---- every doubt ends with the popup left on screen: a Sell cannot be undone and an Equip replaces the worn item
            string whyNot = null;
            bool lasting = true;   // false for a pause the user caused (guard off, Stop): the popup is decided again once it is over
            GearCompare gear = null;
            GearDecision decision = null;
            st.LeftForStats = false;
            if (swapWhy != null) whyNot = swapWhy;
            else if (!readable || !(info.Confidence >= 1)) whyNot = "the popup was not read completely";
            else if (!ctx.Input.IsGuardEnabled(DecisionGuard)) { whyNot = "the '" + DecisionGuard + "' safety guard is off"; lasting = false; }
            // after an Equip of this run the own card is that Equip's estimate and the name plate shows the new power: both are expected for the queued popups
            else
            {
                whyNot = OwnCardNeeded(ctx, st.EquippedAny) ?? (st.EquippedAny ? null : PowerChanged(ctx, popup));
                st.LeftForStats = whyNot != null;
            }

            if (whyNot == null)
            {
                string note;
                gear = BattleGear.Compare(ctx, info, false, out note);
                if (gear.Verdict == "unknown" || gear.Delta == null) whyNot = note ?? "it could not be compared";
                else
                {
                    decision = GearPolicy.Decide(gear.Delta, info.Equipped, info.New, opt, ctx.Settings.Goals, ctx.Knowledge.OwnCard);
                    if (decision.Action == GearAction.Leave) whyNot = decision.Reason;
                    else if (!ctx.Continue)
                    {
                        // Stop was pressed or Auto forge gear was switched off while the popup was being read: no Sell or Equip is tapped any more
                        whyNot = StopReason + " (it would have " + (decision.Action == GearAction.Equip ? "equipped" : "sold") + " it: " + Trim(decision.Reason) + ")";
                        lasting = false;
                    }
                }
            }
            if (whyNot != null)
            {
                if (gear == null) gear = BattleGear.Unjudged(ctx, info);
                gear.Decision = "left for the owner";
                BattleGear.Record(ctx, gear, "left for the owner: " + whyNot);
                // Only a card check that blocked comparison can trigger recovery. A genuine policy refusal
                // during a queue after Equip must stay a refusal, even though the card is now an estimate.
                if (lasting && signature != null) BattleGear.Wait(ctx, signature, whyNot, st.LeftForStats);
                else BattleGear.ClearWaiting(ctx);
                st.Handled++;
                st.LeftText = itemName + " (" + Trim(whyNot) + ")";
                st.LeftForUser = itemName + ": " + Trim(whyNot);
                ctx.Info(BattleGear.Describe(gear) + " Left for you: " + Trim(whyNot) + ".");
                return StepEnd.Left;
            }

            bool equip = decision.Action == GearAction.Equip;
            Target target = equip ? Catalog.ForgedItem.Equip : Catalog.ForgedItem.Sell;
            InputResult tap = ctx.Input.Tap(target, ScreenId.ForgedItem, st.Owner ?? Id);
            if (!tap.Ok)
            {
                gear.Decision = "left for the owner";
                BattleGear.Record(ctx, gear, "left for the owner: " + tap.Reason);
                BattleGear.ClearWaiting(ctx);
                st.Handled++;
                st.LeftText = itemName + " (" + tap.Reason + ")";
                st.LeftForUser = itemName + ": " + Trim(tap.Reason);
                failure = TaskOutcome.Refused(tap, Summary(st, (equip ? "Equip" : "Sell") + " was not tapped: " + tap.Reason + "."));
                return StepEnd.Failed;
            }
            if (!tap.Sent)
            {
                // dry run: nothing changed on screen, and nothing is claimed (no "equipped" record, no estimate card)
                gear.Decision = "left for the owner";
                BattleGear.Record(ctx, gear, "dry run, would have " + (equip ? "equipped" : "sold") + ": " + decision.Reason);
                st.Handled++;
                st.DryRun = true;
                st.LeftText = itemName + " (dry run: would have " + (equip ? "equipped" : "sold") + " it, " + Trim(decision.Reason) + ")";
                return StepEnd.DryRun;
            }

            gear.Decision = equip ? "equipped" : "sold";
            BattleGear.Record(ctx, gear, (equip ? "equipped: " : "sold: ") + decision.Reason);
            BattleGear.ClearWaiting(ctx);
            st.Handled++;
            if (equip)
            {
                // the game keeps the popup and swaps the cards: remember what was on it, so the replaced item can be verified and sold
                BattleGear.SetPendingSwap(ctx, info);
                st.EquippedAny = true;
                st.EquippedCount++;
                BattleGear.AfterEquip(ctx, gear);
                st.EquippedText = itemName + " (" + Signed(gear.Delta.DpsChangePercent) + " damage, " + Signed(gear.Delta.SurvivabilityChangePercent) + " survivability)";
            }
            else st.Sold++;
            ctx.Info(BattleGear.Describe(gear) + " " + (equip ? "Equipped it" : "Sold it") + ": " + Trim(decision.Reason) + ".");

            return equip ? AfterEquipTap(ctx, st, info, itemName, out failure) : AfterSellTap(ctx, st, info, itemName, out failure);
        }

        /// <summary>
        /// Deals with one popup and with every popup that follows it at once (target items can queue: after a Sell or Equip the game shows the next
        /// one). Each is a new item, decided on its own. A queue after an Equip ends as <see cref="StepEnd.Equipped"/>: the own card is an estimate.
        /// </summary>
        StepEnd Chain(TaskContext ctx, ForgeOptions opt, RunState st, Frame popup, out TaskOutcome failure)
        {
            for (int n = 0; ; n++)
            {
                StepEnd end = Step(ctx, opt, st, popup, out failure);
                if (end != StepEnd.Next) return end == StepEnd.Sold && st.EquippedAny ? StepEnd.Equipped : end;
                if (n + 1 >= MaxQueuedPopups)
                {
                    st.LeftForUser = "a forged item: more than " + MaxQueuedPopups + " popups followed each other";
                    failure = Stopped(st, TaskStatus.Blocked, "More than " + MaxQueuedPopups + " forged-item popups followed each other; stopped.", null);
                    return StepEnd.Failed;
                }
                popup = st.NextPopup; st.NextPopup = null;
            }
        }

        // ================================================================ after Equip / Sell

        /// <summary>
        /// After the Equip tap. The game keeps the popup and swaps the cards (the new item is now equipped, the old one is on the lower card): the
        /// swapped popup is verified against what was read before the tap and the replaced item is sold. A game that goes straight Home (an older
        /// version) ends the step too. The unswapped popup still on screen for a moment is waited out.
        /// </summary>
        StepEnd AfterEquipTap(TaskContext ctx, RunState st, ForgedItemInfo before, string itemName, out TaskOutcome failure)
        {
            failure = null;
            Classification last = null;
            Frame lastFrame = null;
            DateTime end = ctx.Clock.UtcNow + DecisionTimeout;
            while (true)
            {
                Frame f = null;
                Classification c = null;
                try { c = BattleSupport.Look(ctx, out f); } catch (DeviceException) { }
                if (c != null)
                {
                    last = c; lastFrame = f;
                    if (BattleSupport.Trusted(c, ScreenId.Home) || BattleSupport.Trusted(c, ScreenId.AutoRunning)) { if (c.Id == ScreenId.Home) st.Home = f; BattleGear.ClearPendingSwap(ctx); return StepEnd.Equipped; }
                    if (BattleSupport.Trusted(c, ScreenId.ForgedItem))
                    {
                        ForgedItemInfo after = ItemReader(f, ctx.Ocr);
                        if (BattleGear.LooksSwapped(after) && BattleGear.SwapMismatch(before, after) == null) return SellReplaced(ctx, st, after, out failure);
                    }
                }
                if (ctx.Clock.UtcNow >= end) break;
                ctx.Sleep(PopupPollMs);
            }
            failure = NotAfterTap(ctx, st, itemName, "Equip", last, lastFrame, "the swapped popup");
            return StepEnd.Failed;
        }

        /// <summary>
        /// Sells the replaced item on the swapped popup (the lower card; its Equip button is never tapped). No second decision: the Equip was the
        /// decision. The caller has verified that <paramref name="swapped"/> is the swap of the Equip Anvil Aide tapped.
        /// </summary>
        StepEnd SellReplaced(TaskContext ctx, RunState st, ForgedItemInfo swapped, out TaskOutcome failure)
        {
            failure = null;
            string replaced = swapped.New != null && !string.IsNullOrEmpty(swapped.New.Name) ? swapped.New.Name : "item";
            string worn = swapped.Equipped != null && !string.IsNullOrEmpty(swapped.Equipped.Name) ? swapped.Equipped.Name : "the new item";
            string stop = null;
            if (!ctx.Input.IsGuardEnabled(DecisionGuard)) stop = "the '" + DecisionGuard + "' safety guard is off";
            else if (!ctx.Continue) stop = StopReason;
            if (stop != null)
            {
                st.LeftText = replaced + " (it was replaced, but " + stop + ", so it was not sold)";
                st.LeftForUser = "the replaced " + replaced + ": " + stop;
                ctx.Info("The replaced " + replaced + " stays on the popup for you: " + stop + ".");
                return StepEnd.Left;
            }
            InputResult tap = ctx.Input.Tap(Catalog.ForgedItem.Sell, ScreenId.ForgedItem, st.Owner ?? Id);
            if (!tap.Ok)
            {
                st.LeftText = replaced + " (" + tap.Reason + ")";
                st.LeftForUser = "the replaced " + replaced + ": " + Trim(tap.Reason);
                failure = TaskOutcome.Refused(tap, Summary(st, "Sell of the replaced item was not tapped: " + tap.Reason + "."));
                return StepEnd.Failed;
            }
            if (!tap.Sent)
            {
                st.DryRun = true;
                st.LeftText = replaced + " (dry run: would have sold the replaced item)";
                return StepEnd.DryRun;
            }
            BattleGear.RecordReplacedSale(ctx, swapped, "sold: sold the replaced " + replaced + " after equipping " + worn);
            BattleGear.ClearPendingSwap(ctx);
            BattleGear.ClearWaiting(ctx);
            st.Sold++;
            ctx.Info("Sold the replaced " + replaced + ".");
            return AfterSellTap(ctx, st, swapped, replaced, out failure);
        }

        /// <summary>
        /// After a Sell tap: Home ends the step; the next queued popup (different items from the one just sold) is a new item and comes back as
        /// <see cref="StepEnd.Next"/>. The popup just sold, still fading out, is waited out.
        /// </summary>
        StepEnd AfterSellTap(TaskContext ctx, RunState st, ForgedItemInfo sold, string itemName, out TaskOutcome failure)
        {
            failure = null;
            Classification last = null;
            Frame lastFrame = null;
            DateTime end = ctx.Clock.UtcNow + DecisionTimeout;
            while (true)
            {
                Frame f = null;
                Classification c = null;
                try { c = BattleSupport.Look(ctx, out f); } catch (DeviceException) { }
                if (c != null)
                {
                    last = c; lastFrame = f;
                    if (BattleSupport.Trusted(c, ScreenId.Home) || BattleSupport.Trusted(c, ScreenId.AutoRunning)) { if (c.Id == ScreenId.Home) st.Home = f; return StepEnd.Sold; }
                    if (BattleSupport.Trusted(c, ScreenId.ForgedItem))
                    {
                        ForgedItemInfo next = ItemReader(f, ctx.Ocr);
                        if (BattleGear.Readable(next) && next.Confidence >= 1 && !BattleGear.SamePopup(sold, next)) { st.NextPopup = f; return StepEnd.Next; }
                    }
                }
                if (ctx.Clock.UtcNow >= end) break;
                ctx.Sleep(PopupPollMs);
            }
            failure = NotAfterTap(ctx, st, itemName, "Sell", last, lastFrame, "Home");
            return StepEnd.Failed;
        }

        /// <summary>The tap was sent but the game never showed what it should: the outcome to stop with (the popup stays for the user when it is still there).</summary>
        TaskOutcome NotAfterTap(TaskContext ctx, RunState st, string itemName, string what, Classification last, Frame lastFrame, string expected)
        {
            if (BattleSupport.Trusted(last, ScreenId.ForgedItem))
            {
                st.LeftForUser = itemName + ": the popup stayed on screen after the " + what + " tap";
                return Stopped(st, TaskStatus.Blocked, "The same popup stayed on screen after the tap; stopped.", null);
            }
            if (BattleSupport.IsUnknown(last))
                return Prefixed(st, BattleSupport.NeedsCapture(ctx, "result of Equip or Sell", lastFrame, ctx.Clock.UtcNow.AddHours(1)));
            return Stopped(st, TaskStatus.Blocked, "After the tap the game showed " + last.Id + " instead of " + expected + "; stopped.", BattleSupport.SaveFrame(ctx, lastFrame, "forge-after-decision-" + last.Id));
        }

        // A complete read can still contain e.g. Critical Damage -4%. Accept a correction only on two
        // fresh, matching reads of the same pair, with the same stat rows. Never infer a missing number.
        ForgedItemInfo ConfirmRollCorrection(TaskContext ctx, ref Frame popup, ForgedItemInfo original)
        {
            string first = null;
            for (int i = 0; i < 2 && ctx.Continue; i++)
            {
                ctx.Sleep(PopupPollMs);
                Frame frame;
                if (!BattleSupport.Trusted(BattleSupport.Look(ctx, out frame), ScreenId.ForgedItem)) break;
                var next = ItemReader(frame, ctx.Ocr);
                if (!BattleGear.Readable(next) || !(next.Confidence >= 1) || BattleGear.LooksSwapped(next)
                    || !SameRollCard(original.New, next.New) || !SameRollCard(original.Equipped, next.Equipped)) break;
                string key = BattleGear.Signature(next, null);
                if (i == 1 && key == first)
                {
                    popup = frame;
                    ctx.Info("Two fresh readings agreed after an impossible gear stat. Checking the corrected card.");
                    return next;
                }
                first = key;
            }
            return original;
        }

        static bool SameRollCard(ItemCard before, ItemCard after)
        {
            return before.Name == after.Name && before.Age == after.Age && before.Level == after.Level
                && before.Weapon == after.Weapon && before.GameArrow == after.GameArrow && before.IsNew == after.IsNew
                && before.PrimaryStat == after.PrimaryStat && before.PrimaryValue == after.PrimaryValue
                && before.Stats != null && after.Stats != null && before.Stats.Count == after.Stats.Count
                && before.Stats.Keys.All(after.Stats.ContainsKey) && !GearPolicy.ImpossibleRoll(after);
        }

        /// <summary>Reads the popup, giving the pop-in animation a moment to settle.</summary>
        ForgedItemInfo ReadPopup(TaskContext ctx, ref Frame popup)
        {
            ForgedItemInfo info = null;
            for (int i = 0; i < 3; i++)
            {
                info = ItemReader(popup, ctx.Ocr);
                if (BattleGear.Readable(info) && info.Confidence >= 1)
                {
                    if (!BattleGear.LooksSwapped(info) && (GearPolicy.ImpossibleRoll(info.Equipped) || GearPolicy.ImpossibleRoll(info.New)))
                        return ConfirmRollCorrection(ctx, ref popup, info);
                    break;
                }
                if (i == 2) break;
                ctx.Sleep(PopupPollMs);
                Frame again;
                Classification c = BattleSupport.Look(ctx, out again);
                if (!BattleSupport.Trusted(c, ScreenId.ForgedItem)) break;
                popup = again;
            }
            return info;
        }

        /// <summary>
        /// After the anvil tap: waits for the forged-item popup. Brief Unknown frames (the animation) and Home itself are waited out; any
        /// other known screen stops the run. Returns null when the popup is on screen.
        /// </summary>
        TaskOutcome WaitForPopup(TaskContext ctx, RunState st, out Frame popup)
        {
            popup = null;
            Classification last = null;
            Frame lastFrame = null;
            for (int poll = 0; poll < PopupPolls; poll++)
            {
                if (BattleSupport.IsCancelled(ctx)) return Stopped(st, TaskStatus.Blocked, "Stopped on request.", null);
                Frame f;
                Classification c = BattleSupport.Look(ctx, out f);
                last = c; lastFrame = f;
                if (BattleSupport.Trusted(c, ScreenId.ForgedItem)) { popup = f; return null; }
                if (!BattleSupport.IsUnknown(c) && c.Id != ScreenId.Home)
                    return Stopped(st, TaskStatus.Blocked, "After the anvil tap the game showed " + c.Id + " instead of a forged item; stopped.", BattleSupport.SaveFrame(ctx, f, "forge-unexpected-" + c.Id), c.ToString());
                ctx.Sleep(PopupPollMs);
            }
            if (BattleSupport.IsUnknown(last)) return Prefixed(st, BattleSupport.NeedsCapture(ctx, "result of the anvil tap", lastFrame, ctx.Clock.UtcNow.AddHours(1)));
            return Stopped(st, TaskStatus.Blocked, "The anvil was tapped but no forged item appeared (the game stayed on Home); stopped.", BattleSupport.SaveFrame(ctx, lastFrame, "forge-no-popup"));
        }

        // ================================================================ hammers and the own card

        /// <summary>Reads the hammer count from a Home frame, trying a few fresh captures when the first read fails.</summary>
        double? ReadHammers(TaskContext ctx, Frame home)
        {
            Frame f = home;
            for (int i = 0; i < 3; i++)
            {
                HammerInfo h = HammerReader(f, ctx.Ocr);
                if (h != null && h.Count.HasValue) return Lowest(h);
                if (i == 2) break;
                ctx.Sleep(PopupPollMs);
                f = ctx.Input.Capture();
            }
            return null;
        }

        /// <summary>
        /// After a sale: believes the count on Home when it is not higher than the estimate (a lower count means the game spent more, and the reserve
        /// must hold); a higher or unreadable count keeps the estimate (one hammer per item).
        /// </summary>
        void RefreshRemaining(TaskContext ctx, RunState st)
        {
            if (st.Home == null || !st.Remaining.HasValue) return;
            HammerInfo h = HammerReader(st.Home, ctx.Ocr);
            if (h != null && h.Count.HasValue && Lowest(h) <= st.Remaining.Value) st.Remaining = Lowest(h);
        }

        /// <summary>The count to compare with the reserve: a count printed with a k/m suffix is only exact to its printed unit, so one unit less is taken (as for the crowns).</summary>
        static double Lowest(HammerInfo h)
        {
            return h.CountLow.HasValue ? Math.Min(h.CountLow.Value, h.Count.Value) : h.Count.Value;
        }

        /// <summary>Why the own card cannot be decided on, or null. It must be complete, recent and a real read (not the estimate an Equip leaves).</summary>
        internal static string OwnCardNeeded(TaskContext ctx, bool acceptEstimate = false)
        {
            StatCard own = ctx.Knowledge.OwnCard;
            // Gear decisions are made on a card at most one refresh interval (and an hour of slack) old, not twice as old as PvP tolerates.
            if (own != null)
            {
                int hours = ctx.Settings != null && ctx.Settings.OwnCard != null ? Math.Max(1, ctx.Settings.OwnCard.RefreshHours) : 6;
                DateTime at = own.CapturedUtc;
                if (at.Kind != DateTimeKind.Utc) at = DateTime.SpecifyKind(at, DateTimeKind.Utc);
                if (at == DateTime.MinValue || ctx.Clock.UtcNow - at > TimeSpan.FromHours(hours + 1)) return "the own stat card is older than " + (hours + 1) + " hours";
            }
            string problem = BattlePvp.OwnCardProblem(own, ctx.Clock.UtcNow, ctx.Settings);
            if (problem != null) return problem;
            // Right after an Equip of this run (the queued popups that follow at once) the estimate that Equip left is the best card there is.
            if (acceptEstimate && string.Equals(own.Source, "hypothetical", StringComparison.OrdinalIgnoreCase)) return null;
            if (string.Equals(own.Source, "hypothetical", StringComparison.OrdinalIgnoreCase)) return "the own stat card is only an estimate since the last Equip";
            if (!own.Complete) return "the own stat card was not read completely";
            // The engine saw the power on Home change (new gear since My stats read the card): the card's totals say nothing about the gear now worn.
            if (ctx.Knowledge.OwnCardStaleSinceUtc != null) return PowerChangedText;
            return null;
        }

        /// <summary>
        /// The name plate behind the popup shows the power of the gear worn now. When it differs from the own card's power, the gear changed since
        /// My stats read the card (the owner forged and equipped by hand) and the card's totals make the comparison meaningless. Null when it matches
        /// or cannot be read.
        /// </summary>
        string PowerChanged(TaskContext ctx, Frame popup)
        {
            StatCard own = ctx.Knowledge.OwnCard;
            if (own == null || !(own.Power > 0) || PowerReader == null) return null;
            double? plate = PowerReader(popup, ctx.Ocr);
            if (!plate.HasValue || !PowerDiffers(plate.Value, own.Power)) return null;
            // one more look before giving up: a slipped digit on a single frame (the popup is animating) must not stop a run
            ctx.Sleep(PopupPollMs);
            Frame again;
            Classification c = BattleSupport.Look(ctx, out again);
            if (BattleSupport.Trusted(c, ScreenId.ForgedItem))
            {
                double? second = PowerReader(again, ctx.Ocr);
                if (second.HasValue && !PowerDiffers(second.Value, own.Power)) return null;
            }
            return PowerChangedText;
        }

        const string PowerChangedText = "your power changed since My stats was read";

        static bool PowerDiffers(double plate, double ownPower) { return Math.Abs(plate - ownPower) / ownPower > PowerTolerance; }

        TaskOutcome NeedsStats(TaskContext ctx, RunState st, string problem)
        {
            bool myStatsOn = ctx.Settings.OwnCard != null && ctx.Settings.OwnCard.Enabled;
            string text = "Auto forge gear needs my stats: " + problem + "." + (myStatsOn ? " It waits for the next My stats read." : " Turn on 'Read my stats' so it can read them.");
            var wait = TaskOutcome.Nothing(Summary(st, text), ctx.Clock.UtcNow + (myStatsOn ? NeedsStatsRecheck : NeedsStatsOffRecheck));
            wait.WaitForCard = myStatsOn;
            return wait;
        }

        // ================================================================ results

        TaskOutcome Finish(TaskContext ctx, ForgeOptions opt, RunState st, StepEnd end)
        {
            DateTime now = ctx.Clock.UtcNow;
            string tail;
            DateTime next;
            if (st.Waiting)
                return TaskOutcome.Nothing("Still waiting for you: " + (st.LeftText ?? "the forged item") + ".", now.AddMinutes(Math.Min(10, opt.EveryMinutes)));
            switch (end)
            {
                case StepEnd.Equipped:
                    tail = "Stopped after the Equip: My stats reads the new gear before the next run.";
                    next = now + AfterEquipRecheck;
                    break;
                case StepEnd.Left:
                    tail = "The popup stays on screen for you; nothing more was forged.";
                    next = now.AddMinutes(Math.Min(10, opt.EveryMinutes));
                    break;
                case StepEnd.DryRun:
                    tail = "Dry run: the tap was not sent, so the run stops here.";
                    next = now.AddMinutes(opt.EveryMinutes);
                    break;
                default:
                    if (st.Remaining.HasValue && st.Remaining.Value - opt.ReserveHammers <= 0)
                    {
                        tail = "Reached the reserve of " + opt.ReserveHammers.ToString("N0", CultureInfo.InvariantCulture) + " hammers.";
                        next = now + Longer(opt, BelowReserveRecheck);
                    }
                    else
                    {
                        tail = st.Used >= opt.HammersPerRun ? "Reached the limit of " + opt.HammersPerRun.ToString("N0", CultureInfo.InvariantCulture) + (opt.HammersPerRun == 1 ? " hammer" : " hammers") + " for this run." : "";
                        next = now.AddMinutes(opt.EveryMinutes);
                    }
                    break;
            }
            return TaskOutcome.Done(Summary(st, tail), next);
        }

        static TimeSpan Longer(ForgeOptions opt, TimeSpan floor)
        {
            TimeSpan every = TimeSpan.FromMinutes(opt.EveryMinutes);
            return every > floor ? every : floor;
        }

        /// <summary>"Forged 37: equipped Plasma Bow (+6% damage, +9% survivability), sold 36; 1,234 hammers left. tail"</summary>
        static string Summary(RunState st, string tail)
        {
            var parts = new List<string>();
            if (st.EquippedText != null) parts.Add("equipped " + st.EquippedText);
            if (st.Sold > 0 || (st.EquippedText == null && st.LeftText == null)) parts.Add("sold " + st.Sold);
            if (st.LeftText != null) parts.Add("left " + st.LeftText + " for you");
            string text = "";
            if (st.Handled == 0 && st.Used > 0)
                text = "Tapped the anvil" + (st.Used == 1 ? "" : " " + st.Used + " times") + " but no item was decided" + (st.Remaining.HasValue ? "; " + Math.Max(0, st.Remaining.Value).ToString("N0", CultureInfo.InvariantCulture) + " hammers left" : "") + ".";
            else if (st.Handled > 0 || st.Used > 0)
            {
                text = "Forged " + Math.Max(st.Handled, st.Used) + ": " + string.Join(", ", parts)
                    + (st.Remaining.HasValue ? "; " + Math.Max(0, st.Remaining.Value).ToString("N0", CultureInfo.InvariantCulture) + " hammers left" : "") + ".";
            }
            if (!string.IsNullOrEmpty(tail)) text = (text.Length > 0 ? text + " " : "") + tail;
            return text;
        }

        /// <summary>A stop with the progress so far in front of the reason.</summary>
        TaskOutcome Stopped(RunState st, TaskStatus status, string reason, string diagnosticFile, string detail = null)
        {
            return new TaskOutcome { Status = status, Summary = Summary(st, reason), DiagnosticFile = diagnosticFile, Detail = detail };
        }

        static TaskOutcome Prefixed(RunState st, TaskOutcome o)
        {
            string progress = Summary(st, "");
            if (progress.Length > 0) o.Summary = progress + " " + o.Summary;
            return o;
        }

        static string ItemName(ForgedItemInfo info)
        {
            return info != null && info.New != null && !string.IsNullOrEmpty(info.New.Name) ? info.New.Name : "the new item";
        }

        static string Trim(string s) { return (s ?? "").Trim().TrimEnd('.'); }

        static string Signed(double v) { return (v >= 0 ? "+" : "-") + Math.Abs(v).ToString("0", CultureInfo.InvariantCulture) + "%"; }
    }
}
