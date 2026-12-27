using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using AnvilAide.Vision;

namespace AnvilAide.Engine
{
    public sealed partial class EngineHost
    {
        // ================================================================ snapshot

        /// <summary>Everything the status page shows, built once and never changed (readers share it).</summary>
        sealed class Snapshot
        {
            public string State, StateText, Activity, Attention, InstanceName, Key;
            public bool Running;
            public bool? InstanceOpen;
            public DateTime? PausedUntil, NextRound;
            public DateTime FrameUtc;
            public List<TaskView> Tasks;
        }

        sealed class WorkItem
        {
            public Func<CommandResult> Run;
            public CommandResult Result;
            public int State;                                       // 0 waiting, 1 running, 2 done, 3 abandoned by the caller
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
        }

        sealed class RoundPlan
        {
            public List<ITask> Due;
            /// <summary>A person asked (Start): the round happens even when nothing is due.</summary>
            public bool Forced;
            /// <summary>The engine was started: scheduled tasks may run. False for a one-shot "run now" while stopped.</summary>
            public bool Scheduled;
        }

        enum HomeResult { Ok, Held, Maintenance, Failed, NeedsDecision, DryRun, ServerMaintenance, UpdateRequired }

        /// <summary>This round's walk to Home collected the offline reward popup; the Rewards task reports it (then this is cleared).</summary>
        bool homeCollectedReward;
        // "My stats" refresh when the home screen's power differs from the card (the owner equipped new gear), and after every Start (from the caller's thread).
        volatile bool ownCardRefreshWanted;
        // The forge upgrade's last run stopped for a forged item left on screen; once it is dealt with (or My stats has read the card it waited for), the
        // forge upgrade is brought forward. Engine thread only.
        bool forgeUpgradeWaitsOnItem;
        DateTime lastPowerCheck = DateTime.MinValue;
        // The power value that last asked for a refresh, and when: the same value never asks again within PowerRefreshCooldown, so an
        // OCR misread (or a card whose power the game shows differently) cannot make My stats run over and over.
        double lastTriggerPower = -1;
        DateTime lastPowerTrigger = DateTime.MinValue;
        static readonly TimeSpan PowerRefreshCooldown = TimeSpan.FromHours(6);
        // Server maintenance (the dark "Servers under maintenance ... Tap to reconnect" screen): when the last reconnect tap was sent,
        // and whether the episode was already logged. Engine thread only.
        DateTime lastMaintenanceReconnect = DateTime.MinValue;
        bool serverMaintenanceNoted;
        // The forced "Update required!" page (0.3.13): whether this episode was already told (the phone hears of it once), and the retry time it set. Engine thread only.
        bool updateRequiredNoted;
        DateTime updateRetryAt = DateTime.MinValue;
        // A forged-item popup was left for the user during this round (a task's LeftForUser, or the game stuck on the popup). Engine thread only.
        bool roundPopupLeft;
        // The popup was left only because the own card was not a fresh read (TaskOutcome.LeftForStats): the round ends with a game restart (0.6.18). Engine thread only.
        string roundStatsRestart;
        bool forgeWaitsOnCard;
        int manualGearRefresh;
        DateTime lastStatsRestartUtc = DateTime.MinValue;
        bool roundPowerChanged;                                  // the Home frame at the start of this round showed a power the card does not have
        int roundStopSerial;                                     // stopSerial when the round began: a later Stop makes ctx.Continue false
        readonly object guardGate = new object();                // ApplyGuards runs on the engine thread and on whoever saves settings
        const string ForgedPopupKey = "forgedPopup";
        bool knowledgeDirty;
        DateTime lastKnowledgeSave = DateTime.MinValue;
        DateTime lastPassive = DateTime.MinValue, passiveRetryAt = DateTime.MinValue, nextConnectTry = DateTime.MinValue;
        string lastPassiveSummary = "";
        DateTime lastPassiveWarn = DateTime.MinValue;

        // The game closed and BlueStacks shows its own home screen (WatchForClosedGame).
        /// <summary>The launcher must be seen this long (two passive looks at least) before the game is reopened: a passing frame is not a closed game.</summary>
        public static readonly TimeSpan LauncherConfirm = TimeSpan.FromSeconds(10);
        /// <summary>At most one automatic reopen per this long.</summary>
        public static readonly TimeSpan GameReopenGap = TimeSpan.FromMinutes(5);
        /// <summary>This many automatic reopens within <see cref="GameReopenWindow"/> mean the game keeps closing: Anvil Aide stops and asks.</summary>
        public const int MaxGameReopens = 3;
        public static readonly TimeSpan GameReopenWindow = TimeSpan.FromHours(1);
        public const string GameClosedKey = "game-keeps-closing";
        DateTime? launcherSinceUtc;
        DateTime nextGameReopenAt = DateTime.MinValue, firstGameReopenUtc = DateTime.MinValue;
        int gameReopens;
        bool gameClosedAttention;
        /// <summary>PrepareGame: the other app it found in front (not opened over), for the round's problem text.</summary>
        string otherAppInFront;
        /// <summary>PrepareGame: seconds between two reads of the app in front while the game or another app stays in front.</summary>
        const int FocusReadGapSeconds = 8;
        string lastOtherAppNote;
        // The watch's own request for a round. Not forceRound: a Stop, a pause or a hold must be able to cancel it without touching a person's Start,
        // and it goes stale (ReopenAskTtl) instead of surviving an "I'm playing" pause. Under gate.
        bool reopenRound;
        DateTime reopenAskedUtc;
        static readonly TimeSpan ReopenAskTtl = TimeSpan.FromSeconds(30);
        bool roundIsReopen, reopenAborted;                       // this round was asked for by the watch / it ended quietly because BlueStacks no longer shows the launcher. Engine thread only.
        SafeInput wiredInput;
        string lastKey = "";
        long lastPublishTicks;
        /// <summary>True when the last <see cref="Iterate"/> ran a round (tests).</summary>
        internal bool LastIterationRanRound;
        internal int RoundsRun;

        bool OnEngineThread { get { return Thread.CurrentThread.ManagedThreadId == engineThreadId; } }

        void Wake() { try { wake.Set(); } catch (ObjectDisposedException) { } }

        Snapshot PublishSnapshot()
        {
            DateTime now = clock.UtcNow;
            Settings s = settings;
            string setup = null;
            try { setup = instance.SetupProblem; } catch (Exception) { }
            bool isRunning, busy = IsBusy;
            string holdText, act, err, current;
            DateTime? until;
            var extras = new List<string>();
            lock (gate)
            {
                isRunning = running; holdText = hold; act = activity; err = lastError; current = currentTask;
                until = pausedUntil.HasValue && pausedUntil.Value > now ? pausedUntil : null;
                extras.AddRange(extraAttention.Values);
            }
            if (OnEngineThread) { var input = link.Input; if (input != null) { DateTime f = input.LastFrameUtc; if (f > frameUtc) frameUtc = f; } }

            List<TaskView> views = scheduler.Views(s.Automation, current, now);
            var attention = new List<string>();
            if (setup != null) attention.Add(setup);
            if (holdText != null) attention.Add("The game is signed in on another device. Anvil Aide is paused and will not reconnect. Press Resume when you are done there.");
            attention.AddRange(extras);
            attention.AddRange(scheduler.AttentionTexts(now));

            var snap = new Snapshot { Running = isRunning, Tasks = views, PausedUntil = until, FrameUtc = frameUtc, InstanceName = null };
            try { snap.InstanceName = instance.Name; } catch (Exception) { }
            snap.InstanceOpen = setup != null ? (bool?)null : instanceOpen;
            snap.Attention = attention.Count == 0 ? null : string.Join(" | ", attention);

            if (setup != null) { snap.State = "attention"; snap.StateText = "Setup needed"; }
            else if (until.HasValue) { snap.State = "paused"; snap.StateText = "Paused: you are playing (until " + until.Value.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) + ")"; }
            else if (busy) { snap.State = "working"; snap.StateText = "Working"; }
            else if (!isRunning) { snap.State = "stopped"; snap.StateText = "Stopped"; }
            else if (holdText != null) { snap.State = "attention"; snap.StateText = "Paused: signed in on another device"; }
            else if (attention.Count > 0) { snap.State = "attention"; snap.StateText = "Needs your attention"; }
            else if (err != null) { snap.State = "error"; snap.StateText = "Problem: " + err; }
            else { snap.State = "idle"; snap.StateText = "Idle until the next timer"; }

            if (busy) snap.Activity = string.IsNullOrEmpty(act) ? "Working" : act;
            else if (isRunning && until == null && holdText == null && setup == null)
                snap.Activity = string.IsNullOrEmpty(act) ? (instanceOpen == false ? "BlueStacks is closed; waiting for the next timer" : "Waiting for the next timer") : act;
            else snap.Activity = string.IsNullOrEmpty(act) ? null : act;

            if (isRunning && setup == null && holdText == null)
            {
                DateTime? next = scheduler.NextDeadline(now, s.Automation);
                if (forceRound || reopenRound || scheduler.AnyForced()) snap.NextRound = now;
                else if (next.HasValue)
                {
                    DateTime t = next.Value + (instanceOpen == false ? TimeSpan.FromSeconds(30) : TimeSpan.Zero);
                    if (until.HasValue && until.Value > t) t = until.Value;
                    snap.NextRound = t;
                }
            }

            snap.Key = string.Join("|", new[] { snap.State, snap.StateText, snap.Activity, snap.Attention, snap.Running.ToString(), snap.InstanceOpen.HasValue ? snap.InstanceOpen.ToString() : "?",
                snap.PausedUntil.HasValue ? snap.PausedUntil.Value.Ticks.ToString() : "", snap.NextRound.HasValue ? snap.NextRound.Value.Ticks.ToString() : "", frameUtc.Ticks.ToString() }
                .Concat(views.Select(v => v.Id + ":" + v.Enabled + ":" + v.Running + ":" + (v.NextDue.HasValue ? v.NextDue.Value.Ticks : 0) + ":" + (v.LastRunUtc.HasValue ? v.LastRunUtc.Value.Ticks : 0) + ":" + v.LastSummary + ":" + v.ParkReason)));
            snapshot = snap;
            if (snap.Key != lastKey) { lastKey = snap.Key; RaiseChanged(); }
            lastPublishTicks = Stopwatch.GetTimestamp();
            return snap;
        }

        /// <summary>Publishes at most every 400 ms (task log lines can be frequent).</summary>
        void PublishSoon()
        {
            if ((Stopwatch.GetTimestamp() - lastPublishTicks) * 1000 / Stopwatch.Frequency >= 400) PublishSnapshot();
        }

        void SetActivity(string text)
        {
            lock (gate) activity = text ?? "";
            PublishSoon();
        }

        // ================================================================ the engine thread

        void ThreadMain()
        {
            while (!disposed)
            {
                TimeSpan wait;
                try { wait = Iterate(); }
                catch (Exception ex)
                {
                    Log.Error("The engine loop failed", ex);
                    lock (gate) lastError = "Internal error: " + ex.Message;
                    roundActive = false; manualActive = false;
                    wait = TimeSpan.FromSeconds(5);
                }
                if (disposed) break;
                if (wait < TimeSpan.FromMilliseconds(20)) wait = TimeSpan.FromMilliseconds(20);
                try { wake.WaitOne(wait); } catch (ObjectDisposedException) { break; }
            }
        }

        /// <summary>
        /// One pass of the engine loop (the thread calls it in a loop; tests with no thread call it themselves): runs queued work, applies
        /// settings, expires the pause, and runs at most one round or one passive look. Returns how long to wait before the next pass.
        /// </summary>
        internal TimeSpan Iterate()
        {
            engineThreadId = Thread.CurrentThread.ManagedThreadId;
            LastIterationRanRound = false;
            DateTime now = clock.UtcNow;
            DrainWork();
            if (disposed) return TimeSpan.FromSeconds(1);
            ApplySettingsChange();
            if (Interlocked.Exchange(ref manualGearRefresh, 0) != 0) RequestForgeCard();
            SyncInput();
            ExpirePause(now);
            string setup = null;
            try { setup = instance.SetupProblem; } catch (Exception) { }
            if (setup == null)
            {
                RefreshInstanceOpen(now);
                if (scheduler.ApplyDailyReset(now, settings.Automation)) OnDailyReset();
                HandleInstanceRequests();
                RoundPlan plan = PlanRound(now);
                if (plan != null)
                {
                    RunRound(plan);
                    LastIterationRanRound = true;
                    RoundsRun++;
                    return TimeSpan.Zero;
                }
                PassiveTick(now);
            }
            // the daily clan report to Discord (it needs no game: when it waits for a scan, the scan comes through the scheduler like any task)
            try { MaybeClanReport(now); }
            catch (Exception ex) { Log.Error("The daily clan report failed", ex); }
            SaveIfDue(now);
            PublishSnapshot();
            return ComputeWait(now, setup == null);
        }

        TimeSpan ComputeWait(DateTime now, bool configured)
        {
            TimeSpan wait = TimeSpan.FromSeconds(5);
            DateTime? until; bool run, held;
            lock (gate) { until = pausedUntil; run = running; held = hold != null; }
            if (until.HasValue && until.Value > now) wait = Min(wait, until.Value - now);
            if (configured && run && !held && !(until.HasValue && until.Value > now))
            {
                DateTime? next = scheduler.NextDeadline(now, settings.Automation);
                if (next.HasValue) wait = Min(wait, next.Value + (instanceOpen == false ? TimeSpan.FromSeconds(30) : TimeSpan.Zero) - now);
                if (settings.Automation.PassiveWatch && instanceOpen == true) wait = Min(wait, TimeSpan.FromSeconds(3));
            }
            return wait < TimeSpan.FromMilliseconds(100) ? TimeSpan.FromMilliseconds(100) : wait;
        }

        static TimeSpan Min(TimeSpan a, TimeSpan b) { return a < b ? a : b; }

        // ---- queued work (things that must run on the engine thread)

        void DrainWork()
        {
            WorkItem item;
            while (work.TryDequeue(out item))
            {
                if (Interlocked.CompareExchange(ref item.State, 1, 0) != 0) continue;   // abandoned by a caller that gave up
                try { item.Result = item.Run(); }
                catch (Exception ex) { Log.Error("Queued work failed", ex); item.Result = CommandResult.Fail(ex.Message); }
                item.State = 2;
                item.Done.Set();
            }
        }

        /// <summary>Runs a function on the engine thread and waits for it (null when it did not run in time). With no engine thread (tests) it runs inline.</summary>
        CommandResult OnEngine(Func<CommandResult> run, int timeoutMs)
        {
            if (!threadMode || OnEngineThread) return run();
            var item = new WorkItem { Run = run };
            work.Enqueue(item);
            Wake();
            if (item.Done.Wait(timeoutMs)) return item.Result;
            if (Interlocked.CompareExchange(ref item.State, 3, 0) == 0) return null;       // never started: it will be skipped
            item.Done.Wait(2000);                                                          // already running: take its answer
            return item.State == 2 ? item.Result : null;
        }

        // ---- settings, guards, input events

        void ApplySettingsChange()
        {
            bool dirty;
            lock (gate) { dirty = settingsDirty; settingsDirty = false; }
            if (!dirty) return;
            Settings now = settings, before = appliedSettings;
            appliedSettings = now;
            if (!string.Equals(now.InstanceId, before.InstanceId, StringComparison.OrdinalIgnoreCase) || now.AdbPath != before.AdbPath ||
                now.PortOverride != before.PortOverride || now.AdbServerPort != before.AdbServerPort)
            {
                Log.Info("The instance or adb settings changed; reconnecting.");
                link.Disconnect();
                instanceOpen = null; lastOpenPoll = DateTime.MinValue;
            }
            if (link.Input != null) ApplyGuards(link.Input);
            // A chore switched on in Settings is due at once (like the phone's switch does), not at an old deadline.
            DateTime at = clock.UtcNow;
            foreach (ITask task in scheduler.Tasks)
            {
                if (EnabledIn(task, before.Automation) || !EnabledIn(task, now.Automation)) continue;
                scheduler.MakeDue(task.Id, at);
                if (task.Id == TaskIds.OwnCard) scheduler.MakeDue(TaskIds.Pvp, at);   // PvP odds were waiting for the own card
            }
        }

        static bool EnabledIn(ITask task, AutomationSettings a)
        {
            try { return task.IsEnabled(a); } catch (Exception) { return false; }
        }

        static readonly string[] ManagedGuards = { "pvp-fight", "auto-forge", "forge-decision", "dungeon-fight", "forge", "forge-upgrade", "pets", "mounts", "pet-lock", "mount-lock", MountSummonActor.Guard, SkillSummonActor.Guard, PetMergeActor.Guard, MountMergeActor.Guard, SkillUpgradeActor.Guard };

        /// <summary>
        /// The SafeInput guards the options call for. Spending guards are enabled only by an option the user turned on; "fairy-change" and
        /// "skills" are never enabled, and there is no gem guard at all.
        /// </summary>
        public static HashSet<string> DeriveGuards(AutomationSettings a)
        {
            var guards = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (a == null) return guards;
            if (a.Pvp.AutoFight) guards.Add("pvp-fight");
            // "auto-forge" (Start in the game's own Auto Forge window) is derived by Auto forge gear and by the forge upgrade's "forge gear for crowns";
            // "forge-decision" (Sell/Equip of the kept items) by both; "forge" (the anvil, the fallback when the Auto button cannot be used) only by Auto forge
            // gear. The legacy Forge.AutoForge / AutoDecide options open nothing any more.
            if (a.Forge.AutoForgeGear) { guards.Add("forge"); guards.Add("auto-forge"); guards.Add("forge-decision"); }
            if (a.ForgeUpgrade != null && a.ForgeUpgrade.Enabled && a.ForgeUpgrade.ForgeForCrowns) { guards.Add("auto-forge"); guards.Add("forge-decision"); }
            if (a.ForgeUpgrade != null && a.ForgeUpgrade.Enabled) guards.Add("forge-upgrade");
            if (a.Dungeons.Enabled && DungeonIds.All.Any(id => a.Dungeons.ModeOf(id) == DungeonModes.Progress)) guards.Add("dungeon-fight");
            // Equip / Remove on a pet's popup (0.4.0): only with Auto equip on (a press of "Equip these pets" opens it for one run, see ApplyGuards).
            if (a.Pets != null && a.Pets.Enabled && a.Pets.AutoEquip) guards.Add("pets");
            // Equip / Remove on a mount's popup (0.5.0): the same rule, with "Equip this mount" for one run.
            if (a.Mounts != null && a.Mounts.Enabled && a.Mounts.AutoEquip) guards.Add("mounts");
            // The padlock of a pet's or a mount's popup (0.5.5): only with Auto lock on. Its target can only lock (it needs the open padlock on blue).
            if (a.Pets != null && a.Pets.Enabled && a.Pets.AutoLock) guards.Add("pet-lock");
            if (a.Mounts != null && a.Mounts.Enabled && a.Mounts.AutoLock) guards.Add("mount-lock");
            // Summon x1 on the Mounts popup (0.6.8): only for the war clutch, with its switch and the Mounts card's "Summon mounts when that wins the war day".
            if (a.WarClutch != null && a.WarClutch.Enabled && a.Mounts != null && a.Mounts.WarClutchSummon) guards.Add(MountSummonActor.Guard);
            // Summon x5 on the Skills tab (0.6.8): only for the war clutch, with its "Summon skills" choice.
            if (a.WarClutch != null && a.WarClutch.Enabled && a.WarClutch.SkillSummon) guards.Add(SkillSummonActor.Guard);
            // Pet merges (0.6.8): only for the war clutch, with the Pets card's merge choice and its Auto lock (the clutch's own rule for merges).
            if (a.WarClutch != null && a.WarClutch.Enabled && a.Pets != null && a.Pets.WarClutchMerge && a.Pets.AutoLock) guards.Add(PetMergeActor.Guard);
            // Mount merges (0.6.9): the same rule with the Mounts card's merge choice and its Auto lock.
            if (a.WarClutch != null && a.WarClutch.Enabled && a.Mounts != null && a.Mounts.WarClutchMerge && a.Mounts.AutoLock) guards.Add(MountMergeActor.Guard);
            // Upgrade All on the Skills tab (0.6.9): only for the war clutch, with its "Upgrade skills" choice.
            if (a.WarClutch != null && a.WarClutch.Enabled && a.WarClutch.SkillUpgrade) guards.Add(SkillUpgradeActor.Guard);
            return guards;
        }

        void ApplyGuards(SafeInput input, bool midRun = false)
        {
            if (input == null) return;
            lock (guardGate)
            {
                // Read under the lock: two callers can never apply an older settings object after a newer one.
                AutomationSettings a = settings.Automation;
                HashSet<string> wanted = DeriveGuards(a);
                if (a.Pets != null && a.Pets.Enabled && knowledge != null && knowledge.PetEquipRequestedUtc.HasValue) wanted.Add("pets");
                if (a.Mounts != null && a.Mounts.Enabled && knowledge != null && knowledge.MountEquipRequestedUtc.HasValue) wanted.Add("mounts");
                foreach (string g in ManagedGuards)
                {
                    if (wanted.Contains(g)) input.EnableGuard(g); else input.DisableGuard(g);
                }
                // Mid-run (a settings save while a task is under way) a dry run can only be switched ON: leaving it takes effect at the next task or round.
                input.DryRun = midRun ? (input.DryRun || a.DryRun) : a.DryRun;
            }
        }

        /// <summary>
        /// Called right after the settings object was swapped (the window, the phone): the guards follow the options now, not at the top of the next
        /// pass, so a forge run that is under way meets "guard off" at its next anvil or Sell/Equip tap. SafeInput's lock is held while the engine
        /// captures and taps, so with an engine thread this waits briefly at most and finishes in the background.
        /// </summary>
        void ReapplyGuards()
        {
            SafeInput input = link.Input;
            if (input == null) return;
            if (!threadMode || OnEngineThread) { ApplyGuards(input, true); return; }
            try { System.Threading.Tasks.Task.Run(() => ApplyGuards(input, true)).Wait(300); } catch (Exception) { }
        }

        void WireInput()
        {
            SafeInput input = link.Input;
            if (input == null) return;
            if (!ReferenceEquals(input, wiredInput))
            {
                input.TaskDisabled += OnTaskDisabled;
                input.Refused += OnRefused;
                wiredInput = input;
                WireTeach();
            }
            ApplyGuards(input);
        }

        void OnTaskDisabled(string task, string why)
        {
            string text = "Switched off after repeated gem-risk refusals (" + why + "). Press Resume to try again.";
            lock (gate) disabledByInput.Add(task);
            if (!scheduler.Park(task, text, null))
                lock (gate) extraAttention["disabled:" + task] = "'" + task + "' " + text;
            notifier.Notify(NotifyKinds.Attention, "Anvil Aide switched a task off", (task ?? "?") + ": " + text, 5, "warning");
            PublishSnapshot();
        }

        void OnRefused(InputResult r)
        {
            if (r != null && r.IsGemRisk) notifier.Notify(NotifyKinds.GemRisk, "Gem-risk refusal", "Refused a tap near a gem mark: " + r.Reason, 4, "no_entry");
        }

        /// <summary>Makes SafeInput's switched-off tasks match the schedule: after Resume (or a park that expired) nothing stays disabled in SafeInput.</summary>
        void SyncInput()
        {
            SafeInput input = link.Input;
            if (input == null) return;
            bool all; string[] some;
            lock (gate) { all = resumeInputAll; resumeInputAll = false; some = resumeInputTasks.ToArray(); resumeInputTasks.Clear(); }
            if (all)
            {
                foreach (ITask t in scheduler.Tasks) input.Resume(t.Id);
                input.Resume("round");
            }
            foreach (string id in some) input.Resume(id);
        }

        bool SafeConnect(out string problem)
        {
            try
            {
                bool ok = link.Connect(out problem);
                WireInput();
                return ok;
            }
            catch (Exception ex)
            {
                problem = ex.Message;
                return false;
            }
        }

        // ---- pause, instance state

        void ExpirePause(DateTime now)
        {
            bool ended = false;
            lock (gate) { if (pausedUntil.HasValue && pausedUntil.Value <= now) { pausedUntil = null; ended = true; } }
            if (ended) { PersistControl(); Log.Info("The \"I'm playing\" pause ended."); }
        }

        void RefreshInstanceOpen(DateTime now)
        {
            lastOpenPoll = now;
            bool open;
            try { open = instance.IsOpen(); } catch (Exception) { return; }
            if (instanceOpen == true && !open) { link.Disconnect(); Log.Info("BlueStacks is no longer open."); }
            instanceOpen = open;
        }

        void HandleInstanceRequests()
        {
            bool open, close;
            lock (gate) { open = openRequested; close = closeRequested; openRequested = closeRequested = false; }
            if (open && PlayRefusal(false) == null && !(instanceOpen == true)) OpenInstance("requested");
            if (close && instanceOpen != false) CloseInstance("requested");
        }

        bool OpenInstance(string why)
        {
            roundActive = true;
            try
            {
                SetActivity("Opening BlueStacks");
                Log.Info("Opening the instance (" + why + ")");
                try { instance.Open(); }
                catch (Exception ex) { Log.Warn("Could not open BlueStacks: " + ex.Message); return false; }
                link.Disconnect();
                instanceOpen = true; lastOpenPoll = clock.UtcNow;
                return true;
            }
            finally { roundActive = false; SetActivity(""); PublishSnapshot(); }
        }

        bool CloseInstance(string why)
        {
            roundActive = true;
            try
            {
                SetActivity("Closing BlueStacks");
                Log.Info("Closing the instance (" + why + ")");
                bool gone;
                try { gone = instance.Close(); }
                catch (Exception ex) { Log.Warn("Could not close BlueStacks: " + ex.Message); gone = false; }
                link.Disconnect();
                instanceOpen = !gone; lastOpenPoll = clock.UtcNow;
                return gone;
            }
            finally { roundActive = false; SetActivity(""); PublishSnapshot(); }
        }

        // ================================================================ planning

        RoundPlan PlanRound(DateTime now)
        {
            AutomationSettings a = settings.Automation;
            bool run, forced;
            lock (gate)
            {
                if ((pausedUntil.HasValue && pausedUntil.Value > now) || hold != null || Recording) return null;
                bool staleReopen = reopenRound && now - reopenAskedUtc > ReopenAskTtl;
                if (staleReopen) { reopenRound = false; GiveBackReopen(now); }
                run = running; forced = forceRound || (reopenRound && run);   // stopped: the watch's request is void
            }
            bool anyForced = scheduler.AnyForced();
            if (!run && !forced && !anyForced) return null;
            bool open = instanceOpen == true;
            List<ITask> due = scheduler.DueTasks(now, a, run, open ? TimeSpan.Zero : TimeSpan.FromSeconds(30), open);
            if (due.Count == 0 && !forced) return null;
            bool asked = forced || anyForced;
            if (!asked && now < roundRetryAt) return null;
            if (!open && !asked && !a.Rounds.ReopenAutomatically)
            {
                // The instance is closed and may not be reopened by itself: say that a round is due, once per due time.
                DateTime? next = scheduler.NextDeadline(now, a);
                string key = next.HasValue ? Scheduler.Iso(next.Value) : "?";
                if (notifiedDueFor != key)
                {
                    notifiedDueFor = key;
                    notifier.Notify(NotifyKinds.RoundDue, "A round is due", "Open BlueStacks to run the next round (" + string.Join(", ", due.Select(t => t.Name)) + ").", 3, "alarm_clock");
                    Log.Info("A round is due but the instance is closed and automatic reopening is off.");
                }
                return null;
            }
            return new RoundPlan { Due = due, Forced = forced, Scheduled = run };
        }

        // ================================================================ a round

        bool Wait(int ms, CancellationToken token)
        {
            if (token.IsCancellationRequested) return false;
            if (testSleep != null) { testSleep(ms); return !token.IsCancellationRequested; }
            return !token.WaitHandle.WaitOne(ms);
        }

        const int ForgedPopupRetryMinutes = 2;
        /// <summary>While the servers are under maintenance: minutes between "Tap to reconnect" taps (each round in between ends quietly).</summary>
        public const int ServerMaintenanceRetryMinutes = 10;
        /// <summary>While the game shows its forced "Update required!" page: minutes until the next round looks again (Resume looks at once).</summary>
        public const int UpdateRequiredRetryMinutes = 30;
        /// <summary>The attention key and text of the forced update page.</summary>
        public const string UpdateRequiredKey = "game-needs-update";
        public const string UpdateRequiredText = "The game needs an update. Update Forge Master in BlueStacks, then press Resume.";

        void RunRound(RoundPlan plan)
        {
            Settings s = settings;
            AutomationSettings a = s.Automation;
            var cts = new CancellationTokenSource();
            lock (gate)
            {
                roundIsReopen = reopenRound && !forceRound; reopenAborted = false;   // a person's Start is never limited by the watch's checks
                roundCts = cts; forceRound = false; reopenRound = false; currentTask = null; homeCollectedReward = false;
                roundStopSerial = stopSerial; roundPopupLeft = false; roundPowerChanged = false; roundStatsRestart = null;
                // A pause or a hold that arrived between planning and starting must still stop this round (Pause only cancels a round that is registered).
                if (disposed || hold != null || (pausedUntil.HasValue && pausedUntil.Value > clock.UtcNow)) cts.Cancel();
            }
            roundActive = true;
            try { if (link.Nav != null) link.Nav.NewRound(); } catch (Exception) { }   // an announcement whose Okay did nothing last round gets one more try
            CancellationToken token = cts.Token;
            var lines = new List<string>();
            int ran = 0, okCount = 0;
            var attempted = new HashSet<string>();
            bool completed = false, closeAllowed = false;
            string endActivity = "";
            try
            {
                SetActivity("Starting a round");
                string problem;
                do
                {
                    if (!PrepareGame(s, plan, token, out problem)) { if (!token.IsCancellationRequested) RoundFailed(problem); break; }
                    HomeResult home = GoHome(s, token, out problem);
                    if (home == HomeResult.Failed) { if (!token.IsCancellationRequested) RoundFailed(problem); break; }
                    if (home == HomeResult.NeedsDecision)
                    {
                        // A forged-item popup is on screen (the owner forged by hand, or an earlier round left it). The Forge task is the one that reads,
                        // compares and (only with Auto forge gear on, and only when it is sure) answers it; then Home is tried once more.
                        // The Forge task handles that popup only (ctx.PopupOnly): the anvil loop is the scheduled run's business, so it neither
                        // runs outside its schedule nor while the Forge slot is parked, and its outcome does not book the schedule.
                        ITask forge = scheduler.Find(TaskIds.Forge);
                        AutomationSettings cur = settings.Automation;
                        TaskSlot forgeSlot = scheduler.Peek(TaskIds.Forge);
                        bool forgeParked = forgeSlot != null && forgeSlot.IsParked(clock.UtcNow);
                        bool forgeTakes = forge != null && !forgeParked && forge.IsEnabled(cur) && !attempted.Contains(forge.Id) && (plan.Due.Contains(forge) || cur.Forge.AutoForgeGear);
                        if (!forgeTakes)
                        {
                            // With Auto forge gear off, the forge upgrade decides the popup when it forges gear for crowns (the owner 2026-11-19, "Forge upgrade decides
                            // it"): the popups of its own Auto Forge stack open by themselves, and one left over must not block the upgrade for good.
                            ITask upgrade = scheduler.Find(TaskIds.ForgeUpgrade);
                            TaskSlot upSlot = scheduler.Peek(TaskIds.ForgeUpgrade);
                            bool upParked = upSlot != null && upSlot.IsParked(clock.UtcNow);
                            if (upgrade != null && !upParked && upgrade.IsEnabled(cur) && cur.ForgeUpgrade != null && cur.ForgeUpgrade.ForgeForCrowns && !attempted.Contains(upgrade.Id)) forge = upgrade;
                            else forge = null;
                        }
                        if (forge != null)
                        {
                            ran++;
                            if (link.Input != null) ApplyGuards(link.Input);
                            TaskOutcome fo = RunTask(forge, cur, token, true);
                            lines.Add(forge.Name + " (forged item): " + (fo.Summary ?? fo.Status.ToString()));
                            if (fo.Ok) okCount++;
                            if (token.IsCancellationRequested && !fo.Ok) break;
                            bool stop = AfterPopupOnly(forge, fo, token);
                            if (!string.IsNullOrEmpty(fo.LeftForUser)) { home = HomeResult.NeedsDecision; }
                            else
                            {
                                if (stop) break;
                                home = GoHome(s, token, out problem);
                                if (home == HomeResult.Failed) { if (!token.IsCancellationRequested) RoundFailed(problem); break; }
                            }
                        }
                        if (home == HomeResult.NeedsDecision)
                        {
                            // Left for the user: a soft hold, not a failure (no back-off, no error, no "cannot start the game" push).
                            roundPopupLeft = true;
                            lock (gate) { lastError = null; roundFailures = 0; roundRetryAt = clock.UtcNow.AddMinutes(ForgedPopupRetryMinutes); }
                            endActivity = "A forged item waits for your decision";
                            Log.Info("A forged item waits for a decision; nothing is tapped. Trying again in " + ForgedPopupRetryMinutes + " minutes.");
                            break;
                        }
                    }
                    if (home == HomeResult.DryRun)
                    {
                        lock (gate) { lastError = null; roundFailures = 0; roundRetryAt = clock.UtcNow.AddMinutes(5); }
                        endActivity = "Dry run: the screen cannot change, so the round stopped on the way home";
                        Log.Info("Dry run: the way home needs taps that are not sent; the round stops here.");
                        break;
                    }
                    if (home == HomeResult.Maintenance) endActivity = "Maintenance: trying again in 30 minutes";
                    if (home == HomeResult.ServerMaintenance)
                    {
                        // Not a failure: no back-off ladder, no error state, no "cannot start the game" push. Look again at the next tap time.
                        DateTime next = lastMaintenanceReconnect + TimeSpan.FromMinutes(ServerMaintenanceRetryMinutes);
                        if (next < clock.UtcNow.AddMinutes(1)) next = clock.UtcNow.AddMinutes(1);
                        lock (gate) { lastError = null; roundFailures = 0; roundRetryAt = next; }
                        endActivity = "Servers under maintenance: checking again at " + next.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
                        break;
                    }
                    if (home == HomeResult.UpdateRequired)
                    {
                        // Not a failure: no back-off ladder, no error state. The attention banner asks for the update; the next round looks again later.
                        NoteUpdateRequired("on the way home");
                        endActivity = "The game needs an update: looking again at " + updateRetryAt.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
                        break;
                    }
                    if (home == HomeResult.Ok && serverMaintenanceNoted)
                    {
                        serverMaintenanceNoted = false;
                        Log.Info("The game is back after the server maintenance.");
                    }
                    if (home == HomeResult.Ok) ClearUpdateRequired("the round reached the home screen");
                    if (home != HomeResult.Ok) break;   // signed in elsewhere, or maintenance: nothing more to do this round
                    lock (gate) { lastError = null; roundFailures = 0; roundRetryAt = DateTime.MinValue; }
                    ClearLeftForUser();
                    // New gear since the last stats read? Then My stats runs in this round (first, with "Randomize task
                    // order" too), reading afresh.
                    try
                    {
                        Frame homeFrame; Classification hc = link.Input.Look(out homeFrame);
                        if (CheckHomePower(homeFrame, hc, clock.UtcNow, true) | roundPowerChanged)
                        {
                            ITask own = scheduler.Find(TaskIds.OwnCard);
                            if (own != null && !plan.Due.Contains(own)) TaskOrder.Insert(plan.Due, own, settings.Automation.RandomizeTaskOrder, scheduler.OrderRandom);
                        }
                        // No timer under Forge Level while an upgrade was thought to be running: the forge upgrade runs in this round.
                        if (CheckHomeForge(homeFrame, hc, clock.UtcNow, true))
                        {
                            ITask up = scheduler.Find(TaskIds.ForgeUpgrade);
                            if (up != null && !plan.Due.Contains(up)) TaskOrder.Insert(plan.Due, up, settings.Automation.RandomizeTaskOrder, scheduler.OrderRandom);
                        }
                        // The rally icon with its red dot (0.6.13): the rally task runs next, right after My stats when that is due, because a rally is open for a few minutes only.
                        if (CheckHomeRally(homeFrame, hc, clock.UtcNow, true))
                        {
                            ITask rally = scheduler.Find(TaskIds.Rallies);
                            if (rally != null) { plan.Due.Remove(rally); plan.Due.Insert(plan.Due.Count > 0 && plan.Due[0].Id == TaskOrder.AlwaysFirst ? 1 : 0, rally); }
                        }
                    }
                    catch (DeviceException) { }

                    for (int taskIndex = 0; taskIndex < plan.Due.Count; taskIndex++)
                    {
                        ITask task = plan.Due[taskIndex];
                        if (token.IsCancellationRequested) break;
                        if (attempted.Contains(task.Id)) continue;   // already handled (the Forge task answered a popup before Home)
                        bool stillRunning; lock (gate) stillRunning = running;
                        TaskSlot slot = scheduler.Peek(task.Id);
                        if (plan.Scheduled && !stillRunning && !(slot != null && slot.ForceDue)) break;   // Stop: finish the current task, start no more
                        // Settings may change while a round runs (the window, the phone): a task switched off meanwhile does not start, and the
                        // spending guards follow the options as they are now, not as they were when the round began.
                        a = settings.Automation;
                        if (!task.IsEnabled(a)) continue;
                        if (link.Input != null) ApplyGuards(link.Input);
                        ran++;
                        attempted.Add(task.Id);
                        TaskOutcome outcome = RunTask(task, a, token);
                        lines.Add(task.Name + ": " + (outcome.Summary ?? outcome.Status.ToString()));
                        if (outcome.Ok) okCount++;
                        if (token.IsCancellationRequested && !outcome.Ok)
                        {
                            scheduler.Apply(task.Id, outcome, clock.UtcNow, a, true);   // interrupted (a pause): the task simply stays due
                            break;
                        }
                        if (AfterTask(task, outcome, token)) break;
                        // Between two tasks (never inside one, so a mount or pet swap is never interrupted): a rally icon on Home brings the rally task next.
                        if (taskIndex + 1 < plan.Due.Count && task.Id != TaskIds.Rallies) RallyBetweenTasks(plan.Due, taskIndex + 1, attempted);
                    }
                    // a task met the forced update page (this round had reached Home, so the flag is this round's)
                    if (updateRequiredNoted) endActivity = "The game needs an update: looking again at " + updateRetryAt.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
                    completed = !token.IsCancellationRequested;
                    closeAllowed = completed && !roundPopupLeft;   // never close BlueStacks under a forged-item popup that waits for the user
                } while (false);
                if (roundStatsRestart != null)
                {
                    string restarted = null;
                    try { if (!token.IsCancellationRequested) restarted = RestartGameForStats(); }
                    finally
                    {
                        if (restarted == null) ShowForgedItemAttention(roundStatsRestart);
                        else { ClearLeftForUser(); endActivity = restarted; }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Log.Error("The round failed", ex);
                RoundFailed("Internal error: " + ex.Message);
            }
            finally
            {
                lock (gate) { roundCts = null; currentTask = null; }
                cts.Dispose();
                scheduler.ClearForced(plan.Due.Where(t => !attempted.Contains(t.Id)));   // "run now" is a one-shot request: a round that never reached the task (game unreachable, maintenance, pause) must not retry it in a loop
                lastRoundUtc = clock.UtcNow;
                scheduler.Persist();
                SaveKnowledgeNow();
                if (completed)
                {
                    Log.Info("Round done: " + (lines.Count == 0 ? "nothing was due" : string.Join("; ", lines)));
                    notifier.Notify(NotifyKinds.RoundDone, "Round done", lines.Count == 0 ? "Nothing was due." : string.Join("\n", lines), 2, "white_check_mark");
                }
                roundActive = false;
            }
            if (endActivity.Length == 0 && roundPopupLeft) endActivity = "A forged item waits for your decision";
            SetActivity(endActivity);
            if (closeAllowed) MaybeCloseAfterRound(a);
            PublishSnapshot();
        }

        void RoundFailed(string problem)
        {
            DateTime now = clock.UtcNow;
            if (reopenAborted)
            {
                // The round only existed to reopen the game from BlueStacks' home screen, and that is no longer what BlueStacks shows
                // (another app came to the front, the instance closed): nothing failed, nothing to back off from.
                reopenAborted = false;
                GiveBackReopen(now);
                return;
            }
            int n;
            lock (gate)
            {
                roundFailures++; n = roundFailures;
                lastError = problem;
                roundRetryAt = now.AddMinutes(Scheduler.BackoffMinutes[Math.Min(n - 1, Scheduler.BackoffMinutes.Length - 1)]);
            }
            // AGENTS.md: an unknown (or otherwise unusable) screen means "pause, save the frame to diagnostics, retry later".
            string saved = null;
            try
            {
                SafeInput input = link.Input;
                if (input != null && input.LastFrame != null && now - input.LastFrameUtc < TimeSpan.FromMinutes(3)) saved = input.SaveFrame(input.LastFrame, "round-failed");
            }
            catch (Exception ex) { Log.Warn("Could not save the frame of the failed round: " + ex.Message); }
            Log.Warn("The round could not start: " + problem + (saved == null ? "" : " [picture: " + System.IO.Path.GetFileName(saved) + "]") + " (retry at " + roundRetryAt.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) + ")");
            // a popup left alone because it is about buying is for the user at once, not after three failed rounds
            if (n == 3 || (n == 1 && problem != null && problem.IndexOf(" alone", StringComparison.Ordinal) >= 0)) notifier.Notify(NotifyKinds.Attention, "Anvil Aide cannot start the game", problem, 4, "warning");
        }

        // ---- getting the game up

        bool PrepareGame(Settings s, RoundPlan plan, CancellationToken token, out string problem)
        {
            problem = null;
            bool opened = false;
            bool open;
            try { open = instance.IsOpen(); } catch (Exception) { open = false; }
            if (!open && roundIsReopen)
            {
                // The instance closed between the watch's look and this round: reopening the game is not worth starting BlueStacks.
                Log.Info("BlueStacks closed before the game could be opened again; it is not started for that.");
                reopenAborted = true;
                return false;
            }
            if (!open)
            {
                SetActivity("Opening " + instance.Name);
                Log.Info("Opening BlueStacks for the round");
                try { instance.Open(); }
                catch (Exception ex) { problem = "Could not open BlueStacks: " + ex.Message; return false; }
                opened = true; instanceOpen = true; lastOpenPoll = clock.UtcNow;
                link.Disconnect();
            }
            else instanceOpen = true;

            // ADB
            SetActivity(opened ? "Waiting for BlueStacks to start" : "Connecting");
            DateTime until = clock.UtcNow + TimeSpan.FromSeconds(opened ? 180 : 45);
            string connectProblem = null;
            while (true)
            {
                if (token.IsCancellationRequested) { problem = "cancelled"; return false; }
                if (SafeConnect(out connectProblem)) break;
                if (clock.UtcNow >= until) { problem = "Cannot reach BlueStacks over ADB: " + connectProblem; link.Disconnect(); return false; }
                if (!Wait(3000, token)) { problem = "cancelled"; return false; }
            }

            // Android
            until = clock.UtcNow + TimeSpan.FromSeconds(120);
            while (!link.BootCompleted())
            {
                if (token.IsCancellationRequested) { problem = "cancelled"; return false; }
                if (clock.UtcNow >= until) { problem = "Android did not finish starting."; return false; }
                if (!Wait(2000, token)) { problem = "cancelled"; return false; }
            }

            // The game
            SetActivity("Waiting for the game");
            until = clock.UtcNow + TimeSpan.FromSeconds(opened ? 180 : 60);
            DateTime started = clock.UtcNow, lastLaunch = DateTime.MinValue, nextFocusRead = DateTime.MinValue;
            otherAppInFront = null;   // each start-up says what IT found in front, not what an earlier one did
            while (true)
            {
                if (token.IsCancellationRequested) { problem = "cancelled"; return false; }
                Classification c = null;
                Frame lookFrame = null;
                try { c = link.Input.Look(out lookFrame); }
                catch (DeviceException ex) { link.Disconnect(); if (clock.UtcNow >= until) { problem = "Lost the connection to BlueStacks: " + ex.Message; return false; } }
                if (c != null)
                {
                    bool inGame = c.Id != ScreenId.Unknown && c.Id != ScreenId.Landscape && c.Id != ScreenId.Loading && c.Id != ScreenId.Ad && c.Confidence >= ScreenClassifier.Trusted;
                    if (inGame)
                    {
                        // A Home frame seen at the start of the round: new gear since My stats read the card is noticed before anything decides on it.
                        if (c.Id == ScreenId.Home) { try { if (CheckHomePower(lookFrame, c, clock.UtcNow, true)) roundPowerChanged = true; } catch (DeviceException) { } }
                        return true;
                    }
                    // What is in front decides, not the frame's shape: BlueStacks shows its home screen in landscape or in portrait (live
                    // 2026-11-05: landscape after the game closed by itself at 20:45, portrait after a force-stop at 22:26), and another game
                    // is installed in the same instance (We Are Warriors), which must never be covered by Forge Master.
                    bool candidate = c.Id == ScreenId.Landscape || c.Id == ScreenId.Unknown;
                    if (candidate && (clock.UtcNow - lastLaunch).TotalSeconds >= 20 && clock.UtcNow >= nextFocusRead)
                    {
                        string app = link.Input.ForegroundApp();
                        bool launcherInFront = SafeInput.IsLauncherApp(app), gameInFront = app == AdbDevice.GamePackage;
                        bool otherInFront = !string.IsNullOrEmpty(app) && !launcherInFront && !gameInFront;
                        // The game (loading, a battle, an ad) or another app stays in front for a while: ask again in a few seconds, not on every
                        // 2-second look. The launcher (launch now) and an unreadable focus (the old rule) are acted on at once.
                        if (gameInFront && c.Id == ScreenId.Unknown && ShowsRedX(lookFrame))
                        {
                            // The game is up and shows a screen Anvil Aide does not know but that has a red X (the owner, 2026-11-25: the Mounts popup left
                            // open made the round wait for "the game"). The way home leaves it by that X (Navigator, LeaveUnknownByRedX), one verified tap.
                            Log.Info("The game is in front on a screen Anvil Aide does not know, with a red X: going home by it.");
                            return true;
                        }
                        if (gameInFront || otherInFront) nextFocusRead = clock.UtcNow.AddSeconds(FocusReadGapSeconds);
                        else if (!launcherInFront && c.Id == ScreenId.Unknown)
                        {
                            // The focus cannot be read and the frame is unknown: the old rule launches after 45 s, so ask again then, not on every
                            // 2-second look (a dumpsys storm for 45 s). A wide Landscape frame is launched at once, which has its own 20 s gap.
                            DateTime again = clock.UtcNow.AddSeconds(FocusReadGapSeconds), rule = started.AddSeconds(45);
                            nextFocusRead = rule > clock.UtcNow && rule < again ? rule : again;
                        }
                        if (otherInFront || (roundIsReopen && !launcherInFront && !gameInFront))
                        {
                            if (roundIsReopen)
                            {
                                // a round that only reopens the game: since the watch's look a person may have started another app
                                Log.Info("BlueStacks no longer shows its home screen" + (string.IsNullOrEmpty(app) ? "" : " (" + app + " is in front)") + ": Forge Master is not opened over it.");
                                reopenAborted = true;
                                return false;
                            }
                            if (otherAppInFront != app) { otherAppInFront = app; Log.Info("BlueStacks shows another app (" + app + "): Forge Master is not opened over it."); }
                        }
                        else if (launcherInFront || (!gameInFront && (c.Id == ScreenId.Landscape || (clock.UtcNow - started).TotalSeconds >= 45)))
                        {
                            // BlueStacks' home screen is in front; or the focus could not be read and the frame is the wide launcher or has been
                            // unknown for 45 s (the rule before 0.3.2). A pause, a stop or a hold that arrived while the focus was read wins.
                            if (token.IsCancellationRequested) { problem = "cancelled"; return false; }
                            lastLaunch = clock.UtcNow;
                            InputResult r = link.Input.LaunchGame("round");
                            Log.Info("Starting the game: " + r);
                        }
                        // the game itself is in front: it is starting, or shows a screen Anvil Aide does not know; wait
                    }
                }
                if (clock.UtcNow >= until)
                {
                    problem = otherAppInFront != null
                        ? "BlueStacks shows another app (" + otherAppInFront + "): Forge Master was not opened over it."
                        : (c != null && c.AnnouncementRefusal != null ? "The game shows an announcement that Anvil Aide leaves alone (" + c.AnnouncementRefusal + "): close it yourself." : "The game did not start (the screen shows " + (c == null ? "nothing" : c.Id.ToString()) + ").");
                    otherAppInFront = null;
                    return false;
                }
                if (!Wait(2000, token)) { problem = "cancelled"; return false; }
            }
        }

        /// <summary>A red X the navigator's walk home may leave a screen by (<see cref="Navigator"/>, LeaveUnknownByRedX): a panel's close button or the X in a
        /// navigation slot. Only the place is looked at here; the tap itself is verified again by SafeInput.TapCloseX.</summary>
        internal static bool ShowsRedX(Frame frame)
        {
            if (frame == null) return false;
            try
            {
                var facts = new FrameFacts(frame, null);
                return facts.CloseButtonY >= 0 || facts.NavCloseSlot >= 0;
            }
            catch (Exception) { return false; }
        }

        HomeResult GoHome(Settings s, CancellationToken token, out string problem)
        {
            problem = null;
            var options = new NavOptions { CollectOfflineReward = RewardOptions.CollectsOnTheWay(s.Automation), CloseAnnouncements = s.Automation.CloseAnnouncements, Task = "round" };
            NavResult nav = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (token.IsCancellationRequested) { problem = "cancelled"; return HomeResult.Failed; }
                SetActivity("Going to the home screen");
                nav = link.Nav.GoTo(ScreenId.Home, options);
                if (nav.OfflineRewardCollected) homeCollectedReward = true;
                knowledge.NoteAnnouncements(nav.ClosedAnnouncements);
                foreach (string words in nav.Announcements)
                    Log.Info("Acknowledged a game notice (Okay): " + (words.Length > 160 ? words.Substring(0, 160) + "..." : words).Replace("\r", " ").Replace("\n", " "));
                if (nav.Arrived) return HomeResult.Ok;
                // Dry run records the taps but the screen can never change: "stuck" after taps is the expected end, not a failure.
                if (link.Input != null && link.Input.DryRun && nav.Blocker == Blocker.Stuck && nav.Taps > 0) return HomeResult.DryRun;
                switch (nav.Blocker)
                {
                    case Blocker.LoggedInElsewhere:
                        EnterHold("The game is signed in on another device.");
                        return HomeResult.Held;
                    case Blocker.Maintenance:
                        scheduler.BackoffAll(clock.UtcNow + Scheduler.MaintenanceBackoff);
                        Log.Info("The game is under maintenance; trying again in 30 minutes.");
                        return HomeResult.Maintenance;
                    case Blocker.NeedsDecision:
                        return HomeResult.NeedsDecision;   // a forged item waits for a decision: the Forge task handles it (RunRound), or it stays for the owner
                    case Blocker.UpdateRequired:
                        return HomeResult.UpdateRequired;  // the forced update page: nothing is tapped, the round pauses (RunRound)
                    case Blocker.ConnectionLost:
                        if (nav.ServerMaintenance)
                        {
                            // The screen stays until "Tap to reconnect" is tapped: one tap now, then one every ServerMaintenanceRetryMinutes.
                            if (!serverMaintenanceNoted)
                            {
                                serverMaintenanceNoted = true;
                                Log.Info("The servers are under maintenance. Anvil Aide taps 'Tap to reconnect' every " + ServerMaintenanceRetryMinutes + " minutes until the game is back.");
                            }
                            if (clock.UtcNow - lastMaintenanceReconnect >= TimeSpan.FromMinutes(ServerMaintenanceRetryMinutes))
                            {
                                lastMaintenanceReconnect = clock.UtcNow;
                                SetActivity("Servers under maintenance: tapping 'Tap to reconnect'");
                                InputResult r = link.Nav.Reconnect("round");
                                Log.Info("Reconnect (servers under maintenance): " + r);
                                if (!Wait(20000, token)) { problem = "cancelled"; return HomeResult.Failed; }
                                continue;
                            }
                            return HomeResult.ServerMaintenance;
                        }
                        if (attempt > 0) break;
                        ReconnectAfterLoss(token);
                        continue;
                    case Blocker.Landscape:
                        string frontApp = link.Input.ForegroundApp();
                        if (roundIsReopen && !SafeInput.IsLauncherApp(frontApp))
                        {
                            Log.Info("BlueStacks no longer shows its home screen: Forge Master is not opened over what is in front.");
                            reopenAborted = true;
                            problem = null;
                            return HomeResult.Failed;
                        }
                        if (!string.IsNullOrEmpty(frontApp) && !SafeInput.IsLauncherApp(frontApp) && frontApp != AdbDevice.GamePackage)
                        {
                            // A wide frame of another app (a second game in the same instance) is not BlueStacks' home screen: never covered by Forge
                            // Master, the same rule PrepareGame follows. A focus that cannot be read launches, as before.
                            problem = "BlueStacks shows another app (" + frontApp + "): Forge Master was not opened over it.";
                            Log.Info(problem);
                            return HomeResult.Failed;
                        }
                        if (token.IsCancellationRequested) { problem = "cancelled"; return HomeResult.Failed; }   // a pause that arrived during the read wins
                        link.Input.LaunchGame("round");
                        if (!Wait(10000, token)) { problem = "cancelled"; return HomeResult.Failed; }
                        continue;
                    case Blocker.BattleInProgress:
                    case Blocker.Stuck:
                    case Blocker.Unknown:
                        if (!Wait(5000, token)) { problem = "cancelled"; return HomeResult.Failed; }
                        continue;
                }
                break;
            }
            problem = "Could not reach the home screen: " + (nav == null ? "?" : nav.ToString());
            return HomeResult.Failed;
        }

        /// <summary>The game said the connection was lost: wait a minute, then tap "Tap to reconnect" once (never for "signed in elsewhere").</summary>
        void ReconnectAfterLoss(CancellationToken token)
        {
            SetActivity("Connection lost: reconnecting in 60 seconds");
            Log.Warn("The game lost its connection; reconnecting in 60 seconds.");
            if (!Wait(60000, token)) return;
            InputResult r = link.Nav.Reconnect("round");
            Log.Info("Reconnect: " + r);
            Wait(15000, token);
        }

        /// <summary>
        /// The game shows its forced "Update required!" page (0.3.13, live 2026-11-16): nothing on it is ever tapped. The round ends without counting as a failure
        /// (no back-off ladder, no error state, no "cannot start the game" push), the attention banner says what to do, the phone is told once per episode (with
        /// a saved picture), and the next round looks again in <see cref="UpdateRequiredRetryMinutes"/>. Resume looks at once. BlueStacks is not closed meanwhile.
        /// </summary>
        void NoteUpdateRequired(string where)
        {
            DateTime now = clock.UtcNow;
            bool first = !updateRequiredNoted;
            updateRequiredNoted = true;
            updateRetryAt = now.AddMinutes(UpdateRequiredRetryMinutes);
            lock (gate) { lastError = null; roundFailures = 0; roundRetryAt = updateRetryAt; extraAttention[UpdateRequiredKey] = UpdateRequiredText; }
            string at = updateRetryAt.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
            if (!first) { Log.Info("The game still needs an update (" + where + "); nothing was tapped. Looking again at " + at + "."); return; }
            string saved = null;
            try
            {
                SafeInput input = link.Input;
                if (input != null && input.LastFrame != null && now - input.LastFrameUtc < TimeSpan.FromMinutes(3)) saved = input.SaveFrame(input.LastFrame, "update-required");
            }
            catch (Exception ex) { Log.Warn("Could not save the picture of the update page: " + ex.Message); }
            Log.Warn("The game shows \"Update required!\" (" + where + "). Nothing is tapped: neither Update nor Support. " + UpdateRequiredText + " Looking again at " + at + "."
                + (saved == null ? "" : " [picture: " + System.IO.Path.GetFileName(saved) + "]"));
            notifier.Notify(NotifyKinds.Attention, "Forge Master needs an update", UpdateRequiredText, 4, "warning");
        }

        /// <summary>The game is past the update page (a round reached Home, or the passive watch saw Home): the banner goes and rounds run on their timers again.</summary>
        void ClearUpdateRequired(string why)
        {
            if (!updateRequiredNoted) return;
            updateRequiredNoted = false;
            lock (gate)
            {
                extraAttention.Remove(UpdateRequiredKey);
                if (roundRetryAt == updateRetryAt) roundRetryAt = DateTime.MinValue;
            }
            updateRetryAt = DateTime.MinValue;
            Log.Info("The game was updated (" + why + "): rounds run again.");
        }

        void EnterHold(string text)
        {
            bool first;
            lock (gate) { first = hold == null; hold = "loggedInElsewhere"; }
            PersistControl();
            Log.Warn(text + " Anvil Aide is paused and will not reconnect.");
            if (first) notifier.Notify(NotifyKinds.Attention, "Signed in on another device", "Anvil Aide paused itself and will not reconnect. Press Resume when you are done on the other device.", 5, "iphone");
        }

        // ---- running one task

        TaskContext BuildContext(ITask task, AutomationSettings a, CancellationToken token, string label)
        {
            string prefix = label ?? (task == null ? "" : task.Name);
            int serial = roundStopSerial;
            return new TaskContext
            {
                // Long runs (Auto forge gear) ask before every spending tap: Stop, shutdown, or switching the chore off ends them at once.
                // Short chores do not poll it, so "Stop finishes the current task" still holds for them.
                ShouldContinue = () => task == null || (stopSerial == serial && !disposed && EnabledIn(task, settings.Automation)),
                Input = link.Input, Nav = link.Nav, Ocr = link.Ocr, Clock = clock, OfflineRewardCollectedOnStart = homeCollectedReward && task != null && task.Id == TaskIds.Rewards, Settings = a.Clone(), Knowledge = knowledge, History = history, Cancel = token,
                DataFolder = System.IO.Path.Combine(Paths.Data, "tasks"),
                Sleep = ms => Wait(ms, token),
                SleepIgnoringCancel = ms => { if (testSleep != null) testSleep(ms); else Thread.Sleep(ms); },
                Log = (level, message) =>
                {
                    string line = prefix + ": " + message;
                    if (level == "error") Log.Error(line); else if (level == "warn") Log.Warn(line); else { Log.Info(line); SetActivity(line); }
                }
            };
        }

        /// <param name="popupOnly">The run only deals with the forged-item popup on screen (ctx.PopupOnly): no forging, and it does not book the schedule.</param>
        TaskOutcome RunTask(ITask task, AutomationSettings a, CancellationToken token, bool popupOnly = false)
        {
            lock (gate) currentTask = task.Id;
            SetActivity(task.Name);
            PublishSnapshot();
            TaskOutcome outcome;
            TaskSlot slot = scheduler.Peek(task.Id);
            bool forced = !popupOnly && ((slot != null && slot.ForceDue) || (task.Id == TaskIds.OwnCard && ownCardRefreshWanted));
            StatCard cardBefore = knowledge.OwnCard;
            try
            {
                TaskContext ctx = BuildContext(task, a, token, null);
                ctx.Forced = forced;
                ctx.PopupOnly = popupOnly;
                outcome = task.Run(ctx) ?? TaskOutcome.Fail("The task returned no result.");
                if (task.Id == TaskIds.OwnCard && outcome.Status == TaskStatus.Done)
                {
                    ownCardRefreshWanted = false;
                    if (forgeWaitsOnCard) { forgeWaitsOnCard = false; scheduler.Expedite(TaskIds.Forge, clock.UtcNow); }
                    knowledge.OwnCardStaleSinceUtc = null;   // the card was read again: decisions on it are allowed
                    // the forge upgrade stopped for a forged item that waited only for this read: it goes on now, not at its booked look
                    if (forgeUpgradeWaitsOnItem) { forgeUpgradeWaitsOnItem = false; scheduler.Expedite(TaskIds.ForgeUpgrade, clock.UtcNow); }
                }
                if (task.Id == TaskIds.ForgeUpgrade) forgeUpgradeWaitsOnItem = outcome.WaitForCard || !string.IsNullOrWhiteSpace(outcome.LeftForUser);
                if (task.Id == TaskIds.Forge) forgeWaitsOnCard = outcome.WaitForCard;
                if (outcome.WaitForCard) RequestForgeCard();
            }
            catch (OperationCanceledException) { outcome = TaskOutcome.Fail("Cancelled"); }
            catch (DeviceException ex)
            {
                link.Disconnect();
                outcome = TaskOutcome.Fail("Lost the connection to BlueStacks: " + ex.Message, ex.ToString());
                outcome.StopRound = true;   // the next task would only hit the same dead connection; the next round reconnects
                outcome.ConnectionLost = true;
                Log.Warn(task.Name + ": " + outcome.Summary);
            }
            catch (Exception ex)
            {
                Log.Error("Task " + task.Id + " crashed", ex);
                outcome = TaskOutcome.Fail("The task crashed: " + ex.Message, ex.ToString());
            }
            lock (gate) currentTask = null;
            if (task.Id == TaskIds.Rewards) homeCollectedReward = false;
            if (task.Id == TaskIds.Forge || task.Id == TaskIds.ForgeUpgrade) AskForStatsAfterEquip(cardBefore);
            return outcome;
        }

        /// <summary>
        /// After Auto forge gear equipped an item the own card is only an estimate ("hypothetical") and the next forging run waits for a real
        /// read. My stats is made due now and reads afresh (forced), so that wait does not depend on a power change big enough for
        /// <see cref="CheckHomePower"/> to notice, or on My stats' own schedule (up to its refresh time).
        /// </summary>
        void AskForStatsAfterEquip(StatCard cardBefore)
        {
            StatCard card = knowledge.OwnCard;
            // Only when THIS run made the card hypothetical (it published a new card): a card that stays hypothetical through later runs, because
            // My stats keeps failing, must not be expedited again and again (that would defeat My stats' own failure back-off).
            if (card == null || ReferenceEquals(card, cardBefore) || !string.Equals(card.Source, "hypothetical", StringComparison.OrdinalIgnoreCase)) return;
            ITask own = scheduler.Find(TaskIds.OwnCard);
            if (own == null || !own.IsEnabled(settings.Automation)) return;
            if (!ownCardRefreshWanted) Log.Info("New gear was equipped: My stats will be read again now.");
            ownCardRefreshWanted = true;
            scheduler.Expedite(TaskIds.OwnCard, clock.UtcNow);
        }

        /// <summary>Books a finished task, reacts to blockers, pushes notifications. Returns true when the round must stop.</summary>
        bool AfterTask(ITask task, TaskOutcome outcome, CancellationToken token)
        {
            DateTime now = clock.UtcNow;
            AutomationSettings a = settings.Automation;
            string parked = scheduler.Apply(task.Id, outcome, now, a, false);
            Log.Info("Task " + task.Id + ": " + outcome.Status + (string.IsNullOrEmpty(outcome.Summary) ? "" : " - " + outcome.Summary));
            scheduler.Persist();

            if (outcome.ConnectionLost) link.Disconnect();
            if (parked != null) notifier.Notify(NotifyKinds.Attention, task.Name + " needs you", parked, 4, "warning");
            if (outcome.Status == TaskStatus.Done)
            {
                if (task.Id == TaskIds.Research) notifier.Notify(NotifyKinds.ResearchStarted, "Research started", outcome.Summary, 3, "microscope");
                else if (task.Id == TaskIds.Eggs) notifier.Notify(NotifyKinds.EggsStarted, "Eggs", outcome.Summary, 3, "egg");
            }
            if (task.Id == TaskIds.Clan && outcome.Ok) NotifyInactive(a, now);

            return ReactToOutcome(task, outcome, token, now);
        }

        /// <summary>
        /// The Forge task's answer to a forged-item popup that was on screen when the round began (ctx.PopupOnly). It is not a run of the
        /// chore, so the schedule is not booked (the scheduled run still forges when it is due); blockers and a popup left for the user are
        /// handled as after any task. Returns true when the round must stop.
        /// </summary>
        bool AfterPopupOnly(ITask task, TaskOutcome outcome, CancellationToken token)
        {
            Log.Info("Task " + task.Id + " (forged item on screen): " + outcome.Status + (string.IsNullOrEmpty(outcome.Summary) ? "" : " - " + outcome.Summary));
            if (outcome.ConnectionLost) link.Disconnect();
            return ReactToOutcome(task, outcome, token, clock.UtcNow);
        }

        /// <summary>Blockers and a forged item left for the user. Returns true when the round must stop.</summary>
        bool ReactToOutcome(ITask task, TaskOutcome outcome, CancellationToken token, DateTime now)
        {
            bool left = NoteLeftForUser(outcome);
            if (left)
            {
                // The game cannot reach Home until the user taps Sell or Equip: look again in a couple of minutes (a soft hold).
                lock (gate) roundRetryAt = clock.UtcNow.AddMinutes(ForgedPopupRetryMinutes);
                SetActivity(outcome.LeftForStats ? "Checking whether My stats can refresh for the waiting item" : "A forged item waits for your decision");
            }
            switch (outcome.Blocker)
            {
                case Blocker.LoggedInElsewhere:
                    EnterHold("The game is signed in on another device (" + task.Name + ").");
                    return true;
                case Blocker.Maintenance:
                    scheduler.BackoffAll(now + Scheduler.MaintenanceBackoff);
                    Log.Info("The game is under maintenance; trying again in 30 minutes.");
                    return true;
                case Blocker.UpdateRequired:
                    NoteUpdateRequired("during " + task.Name);   // RunRound's end says it in the activity line
                    return true;
                case Blocker.ConnectionLost:
                    ReconnectAfterLoss(token);
                    scheduler.Delay(task.Id, clock.UtcNow.AddMinutes(2));
                    return true;
                case Blocker.NeedsDecision:
                    // A forged item popup came up under this task: nothing more can be navigated. The next round's GoHome hands it to the Forge task.
                    roundPopupLeft = true;
                    lock (gate) roundRetryAt = clock.UtcNow.AddMinutes(ForgedPopupRetryMinutes);
                    SetActivity(outcome.LeftForStats ? "Checking whether My stats can refresh for the waiting item" : "A forged item waits for your decision");
                    return true;
            }
            return outcome.StopRound || left;
        }

        /// <summary>
        /// A task left a forged-item popup on screen for the user (outcome.LeftForUser): the attention banner says so, the phone is told once per
        /// distinct item (not at every retry), and the round ends without closing BlueStacks. Returns true when something was left.
        /// </summary>
        bool NoteLeftForUser(TaskOutcome outcome)
        {
            string what = outcome == null ? null : outcome.LeftForUser;
            if (string.IsNullOrWhiteSpace(what)) return false;
            roundPopupLeft = true;
            if (outcome.LeftForStats) roundStatsRestart = what;
            else ShowForgedItemAttention(what);
            return true;
        }

        // One request per outstanding refresh. A failed read keeps its own retry back-off.
        void RequestForgeCard()
        {
            ITask own = scheduler.Find(TaskIds.OwnCard);
            if (ownCardRefreshWanted || own == null || !own.IsEnabled(settings.Automation)) return;
            ownCardRefreshWanted = true;
            scheduler.Expedite(TaskIds.OwnCard, clock.UtcNow);
            Log.Info("Gear decisions need a fresh card. My stats is due now.");
        }

        void ShowForgedItemAttention(string what)
        {
            bool isNew;
            lock (gate)
            {
                isNew = !string.Equals(leftForUser, what, StringComparison.Ordinal);
                leftForUser = what;
                extraAttention[ForgedPopupKey] = "A forged item waits for you: " + what;
            }
            if (isNew)
            {
                Log.Info("A forged item waits for you: " + what);
                // The item is part of the title: the notifier drops a repeated kind+title for ten minutes, and a different item must get through.
                int colon = what.IndexOf(':');
                string name = (colon > 0 ? what.Substring(0, colon) : what).Trim();
                if (name.Length > 60) name = name.Substring(0, 60);
                notifier.Notify(NotifyKinds.Attention, "A forged item waits for you: " + name, what, 4, "warning");
            }
            PublishSnapshot();
        }

        /// <summary>The game is past the popup (Home was reached again): the banner goes, and the next item is pushed afresh.</summary>
        void ClearLeftForUser()
        {
            bool had;
            lock (gate)
            {
                had = leftForUser != null || extraAttention.ContainsKey(ForgedPopupKey);
                leftForUser = null;
                extraAttention.Remove(ForgedPopupKey);
            }
            if (had) { Log.Info("The forged item was dealt with."); PublishSnapshot(); }
            // the forge upgrade stopped for that item: it goes on now (live 2026-12-11, it waited 10 to 20 minutes for its booked look). Not while My stats
            // still has to read the card: the item would only be left again, so My stats' own end brings it forward then.
            if (forgeUpgradeWaitsOnItem && !ownCardRefreshWanted) { forgeUpgradeWaitsOnItem = false; scheduler.Expedite(TaskIds.ForgeUpgrade, clock.UtcNow); }
        }

        /// <summary>At most one game restart for My stats in this many hours: a restart that did not help (the popup came back, My stats failed) is not repeated in a loop.</summary>
        internal const int StatsRestartGapHours = 3;

        /// <summary>
        /// A forged item waits only because the own card is not a fresh read (the estimate an Equip left, older than the refresh interval, the power changed):
        /// My stats cannot run under the popup, and before 0.6.18 nothing ever read it again, so the item waited for the owner for hours (live 2026-12-07: a Void
        /// Necklace from 23:03 until the morning, "the own stat card is older than 7 hours"). The game is closed and started again (SafeInput.RestartGame, only
        /// under the popup, no tap): it keeps the undecided item waiting on the anvil, the next round reaches Home, My stats (expedited) reads the card, and the
        /// forge task opens the waiting item and decides it on the fresh card. Not with My stats off, paused, on hold, or within StatsRestartGapHours of the last
        /// restart. Returns the activity line, or null when nothing was done.
        /// </summary>
        string RestartGameForStats()
        {
            DateTime now = clock.UtcNow;
            ITask own = scheduler.Find(TaskIds.OwnCard);
            if (own == null || !own.IsEnabled(settings.Automation)) return null;
            if (lastStatsRestartUtc != DateTime.MinValue && now - lastStatsRestartUtc < TimeSpan.FromHours(StatsRestartGapHours)) return null;
            lock (gate) { if (hold != null || (pausedUntil.HasValue && pausedUntil.Value > now)) return null; }
            SafeInput input = link.Input;
            if (input == null) return null;
            lastStatsRestartUtc = now;
            InputResult r = input.RestartGame("forged item");
            if (!r.Sent)
            {
                Log.Info("The forged item waits for a fresh My stats read, but the game was not restarted: " + r);
                return null;
            }
            Log.Info("A forged item waits only for a fresh My stats read: restarted the game, so the item waits on the anvil while My stats reads the card; then it is decided.");
            ownCardRefreshWanted = true;
            scheduler.Expedite(TaskIds.OwnCard, now);
            return "Restarted the game to read My stats for the waiting forged item";
        }

        void NotifyInactive(AutomationSettings a, DateTime now)
        {
            ClanSnapshot clan = knowledge.Clan;
            List<string> names = EngineReports.InactiveNames(clan, a.Clan.InactiveDays, now);
            if (names.Count == 0) return;
            string list = string.Join(", ", names.Take(15)) + (names.Count > 15 ? " and " + (names.Count - 15) + " more" : "");
            notifier.Notify(NotifyKinds.InactiveMembers, names.Count + " clan member" + (names.Count == 1 ? " is" : "s are") + " inactive",
                "Away " + a.Clan.InactiveDays.ToString("0.#", CultureInfo.InvariantCulture) + " days or more: " + list, 3, "zzz");
        }

        void OnDailyReset()
        {
            Log.Info("Daily reset (00:00 UTC): dungeon keys and PvP tickets are back.");
            bool run; lock (gate) run = running;
            if (run) notifier.Notify(NotifyKinds.DailyReset, "Daily reset", "Dungeon keys and PvP tickets were refilled.", 2, "sunrise");
        }

        // ---- closing between rounds

        void MaybeCloseAfterRound(AutomationSettings a)
        {
            DateTime now = clock.UtcNow;
            DateTime? next;
            if (!ShouldClose(now, a, out next)) return;
            if (ForgedPopupOnScreen()) return;
            if (!CloseInstance("between rounds")) return;
            string when = next.HasValue ? next.Value.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) : "?";
            SetActivity(a.Rounds.ReopenAutomatically ? "BlueStacks closed until " + when : "BlueStacks closed; open it when you want the next round (due " + when + ")");
        }

        /// <summary>
        /// True when the screen shows a forged-item popup (one capture, no tap) or cannot be looked at: closing BlueStacks under a popup would
        /// throw the decision away. A dead connection counts as "do not close now"; the next round tries again.
        /// </summary>
        bool ForgedPopupOnScreen()
        {
            SafeInput input = link.Input;
            if (input == null) return false;
            try
            {
                Frame frame;
                return input.Look(out frame).Id == ScreenId.ForgedItem;
            }
            catch (Exception) { return true; }
        }

        /// <summary>Close only when asked to, running, not paused, nothing needs attention and the next deadline is far enough away.</summary>
        bool ShouldClose(DateTime now, AutomationSettings a, out DateTime? next)
        {
            next = scheduler.NextDeadline(now, a);
            if (!a.Rounds.CloseBetweenRounds || instanceOpen != true) return false;
            lock (gate)
            {
                if (!running || hold != null || (pausedUntil.HasValue && pausedUntil.Value > now) || lastError != null || extraAttention.Count > 0 || leftForUser != null || forceRound || reopenRound) return false;
            }
            if (scheduler.AnyParked(now) || scheduler.AnyForced()) return false;
            if (!next.HasValue) return false;
            return next.Value - now >= TimeSpan.FromMinutes(a.Rounds.MinCloseGapMinutes);
        }

        // ================================================================ passive watch

        void PassiveTick(DateTime now)
        {
            Settings s = settings;
            bool run;
            lock (gate) { run = running; if (hold != null) return; }
            if (Recording) return;
            if (!run || !s.Automation.PassiveWatch || instanceOpen != true) return;
            if ((now - lastPassive).TotalSeconds < 3 || now < passiveRetryAt) return;
            lastPassive = now;
            try
            {
                string problem;
                if (!link.Connected)
                {
                    if (now < nextConnectTry) return;
                    if (!SafeConnect(out problem)) { nextConnectTry = now.AddSeconds(15); return; }
                }
                WireInput();
                Frame frame;
                Classification c = link.Input.Look(out frame);
                if (c != null && c.Id == ScreenId.LoggedInElsewhere && c.Confidence >= ScreenClassifier.Trusted)
                {
                    // The phone took the account: hold now (as a round would), so nothing can open the game again on top of it later.
                    EnterHold("The game is signed in on another device.");
                    launcherSinceUtc = null;
                    return;
                }
                if (WatchForClosedGame(c, now)) return;
                if (c != null && c.Id == ScreenId.Home && c.Confidence >= ScreenClassifier.Trusted)
                {
                    ClearLeftForUser();   // the user dealt with the popup
                    ClearUpdateRequired("the passive watch sees the home screen");
                }
                var ctx = BuildContext(null, s.Automation, CancellationToken.None, "Passive watch");
                PassiveResult r = PassiveWatch.Inspect(ctx, frame, c);
                CheckHomePower(frame, c, now, false);
                CheckHomeForge(frame, c, now, false);
                CheckHomeRally(frame, c, now, false);
                if (r != null && r.Handled && !string.IsNullOrEmpty(r.Summary) && r.Summary != lastPassiveSummary)
                {
                    lastPassiveSummary = r.Summary;
                    Log.Info("Passive watch: " + r.Summary);
                }
                if (OnEngineThread) { var input = link.Input; if (input != null) frameUtc = input.LastFrameUtc; }
            }
            catch (DeviceException ex)
            {
                link.Disconnect();
                passiveRetryAt = now.AddSeconds(15);
                if ((now - lastPassiveWarn).TotalMinutes >= 5) { lastPassiveWarn = now; Log.Warn("Passive watch lost the connection: " + ex.Message); }
            }
            catch (Exception ex)
            {
                passiveRetryAt = now.AddSeconds(30);
                if ((now - lastPassiveWarn).TotalMinutes >= 5) { lastPassiveWarn = now; Log.Error("Passive watch failed", ex); }
            }
        }

        /// <summary>
        /// The game closed and BlueStacks shows its own home screen (the owner, 2026-11-05: "If this ever happens just click Forge Master to
        /// reopen"). When the launcher is seen for <see cref="LauncherConfirm"/> and BlueStacks' launcher really has the focus (not
        /// another app such as a second game in the same instance, and not the Play Store), the engine starts a round now: PrepareGame
        /// opens Forge Master exactly as tapping its icon does, waits for it and the round collects the offline reward. Never during
        /// "I'm playing" or a "signed in elsewhere" hold: opening the game here can sign the phone out. One reopen per
        /// <see cref="GameReopenGap"/>; after <see cref="MaxGameReopens"/> within <see cref="GameReopenWindow"/> the game keeps
        /// closing, so Anvil Aide stops reopening it and asks for attention (Resume clears it). Returns true when a round was asked for.
        /// </summary>
        bool WatchForClosedGame(Classification c, DateTime now)
        {
            // BlueStacks' home screen is a wide frame (Landscape) or, after a force-stop, a portrait frame the classifier calls Unknown: both
            // are candidates, and the app in front decides (an unknown screen of the game itself is not a closed game).
            bool candidate = c != null && ((c.Id == ScreenId.Landscape && c.Confidence >= ScreenClassifier.Trusted) || c.Id == ScreenId.Unknown);
            if (!candidate)
            {
                launcherSinceUtc = null;
                // The game is up again: a later close starts a fresh count once the window has passed.
                if (c != null && c.Confidence >= ScreenClassifier.Trusted && c.Id != ScreenId.Unknown && c.Id != ScreenId.Loading && gameReopens > 0 && now - firstGameReopenUtc >= GameReopenWindow) gameReopens = 0;
                return false;
            }
            lock (gate)
            {
                if (hold != null || (pausedUntil.HasValue && pausedUntil.Value > now) || forceRound || reopenRound) return false;
                if (extraAttention.ContainsKey(GameClosedKey)) return false;   // it kept closing: wait for the user (Resume)
            }
            if (gameClosedAttention) { gameClosedAttention = false; gameReopens = 0; }   // Resume cleared the attention: a fresh count
            if (!launcherSinceUtc.HasValue) { launcherSinceUtc = now; return false; }
            if (now - launcherSinceUtc.Value < LauncherConfirm || now < nextGameReopenAt) return false;

            string app = link.Input.ForegroundApp();
            if (!SafeInput.IsLauncherApp(app))
            {
                // The game itself (a screen Anvil Aide does not know) is normal and silent; another app is said once.
                if (app != AdbDevice.GamePackage && lastOtherAppNote != (app ?? "")) { lastOtherAppNote = app ?? ""; Log.Info("BlueStacks shows " + (app == null ? "something that is not the game" : "another app (" + app + ")") + ": Forge Master is not reopened over it."); }
                nextGameReopenAt = now.AddMinutes(1);   // look again in a minute (read only)
                return false;
            }
            lastOtherAppNote = null;
            if (link.Input.DryRun)
            {
                // Nothing would be sent, so the game would never come back: a "keeps closing" alarm would be false. Say what would happen.
                Log.Info("Dry run: the game closed and BlueStacks shows its home screen; Forge Master would be opened again (nothing is sent).");
                nextGameReopenAt = now + GameReopenGap;
                launcherSinceUtc = null;
                return false;
            }
            if (gameReopens == 0 || now - firstGameReopenUtc >= GameReopenWindow) { gameReopens = 0; firstGameReopenUtc = now; }
            if (gameReopens >= MaxGameReopens)
            {
                string text = "Forge Master keeps closing in BlueStacks (" + gameReopens + " times within an hour). Anvil Aide stopped reopening it: look at BlueStacks, then press Resume.";
                lock (gate) extraAttention[GameClosedKey] = text;
                gameClosedAttention = true;
                Log.Warn(text);
                notifier.Notify(NotifyKinds.Attention, "Forge Master keeps closing", text, 4, "warning");
                return false;
            }
            gameReopens++;
            nextGameReopenAt = now + GameReopenGap;
            launcherSinceUtc = null;
            Log.Info("The game closed: BlueStacks shows its home screen. Opening Forge Master again.");
            lock (gate) { reopenRound = true; reopenAskedUtc = now; }
            return true;
        }

        /// <summary>A reopen the watch asked for did not happen (BlueStacks showed something else by then, or the request went stale): it does not count towards "keeps closing".</summary>
        void GiveBackReopen(DateTime now)
        {
            if (gameReopens > 0) gameReopens--;
            nextGameReopenAt = now.AddMinutes(1);
        }

        /// <summary>
        /// Compares the power on Home's name plate with the stats card. A different value means the gear changed: My stats is made due
        /// (now in a round, in 3 minutes from the passive watch, so a person still playing is not interrupted at once) and reads afresh.
        /// Returns true when a refresh was asked for. Read-only: no tap.
        /// </summary>
        bool CheckHomePower(Frame frame, Classification c, DateTime now, bool inRound)
        {
            if (frame == null || c == null || c.Id != ScreenId.Home || c.Confidence < ScreenClassifier.Trusted) return false;
            if (!inRound && (now - lastPowerCheck).TotalSeconds < 60) return false;
            lastPowerCheck = now;
            ITask own = scheduler.Find(TaskIds.OwnCard);
            if (own == null || !own.IsEnabled(settings.Automation))
            {
                knowledge.OwnCardStaleSinceUtc = null;   // My stats is off: nothing will ever read the card again, so a stale mark would block for good
                return false;
            }
            StatCard card = knowledge.OwnCard;
            if (card == null || card.Power <= 0) return false;
            double? power = Readers.HomePower(frame, link.Ocr);
            if (!power.HasValue || Math.Abs(power.Value - card.Power) <= card.Power * 0.002) return false;
            bool sameAsLastTrigger = lastTriggerPower > 0 && Math.Abs(power.Value - lastTriggerPower) <= lastTriggerPower * 0.002;
            if (sameAsLastTrigger && now - lastPowerTrigger < PowerRefreshCooldown) return false;
            lastTriggerPower = power.Value; lastPowerTrigger = now;
            if (!ownCardRefreshWanted)
                Log.Info("Your power changed (" + BattleSupport.Amount(card.Power) + " to " + BattleSupport.Amount(power.Value) + "): My stats will be read again" + (inRound ? " now." : " in a few minutes."));
            ownCardRefreshWanted = true;
            // The card no longer matches the gear: nothing may decide on it (Auto forge gear leaves a forged item for the user) until My stats
            // has read it again; RunTask clears the mark when it has.
            if (knowledge.OwnCardStaleSinceUtc == null) knowledge.OwnCardStaleSinceUtc = now;
            scheduler.Expedite(TaskIds.OwnCard, inRound ? now : now.AddMinutes(3));
            return true;
        }

        /// <summary>The rally task is not brought forward again within this long after it ran (it found nothing, or a rally it cannot join).</summary>
        public static readonly TimeSpan RallyRetrigger = TimeSpan.FromSeconds(60);
        /// <summary>The rally task comes back by itself within this long (a joined rally ending, a back-off): the icon does not bring it forward then.</summary>
        public static readonly TimeSpan RallyHeld = TimeSpan.FromMinutes(10);
        DateTime lastRallyLog = DateTime.MinValue;

        /// <summary>
        /// The rally icon with its red dot on Home (0.6.13; the owner, 2026-12-03): a rally is open for a few minutes only, so the rally task is brought forward at once:
        /// from the passive watch to now (the next pass starts a round), in a round the caller puts it next. Not when the rally task is off, ran in the last
        /// <see cref="RallyTriggerAllowed"/> minute, or comes back by itself soon (a joined rally). Read-only: no tap. Returns true when it asked.
        /// </summary>
        bool CheckHomeRally(Frame frame, Classification c, DateTime now, bool inRound)
        {
            if (frame == null || c == null || c.Id != ScreenId.Home || c.Confidence < ScreenClassifier.Trusted) return false;
            ITask task = scheduler.Find(TaskIds.Rallies);
            if (task == null || !task.IsEnabled(settings.Automation)) return false;
            if (!RallyTriggerAllowed(scheduler.Peek(TaskIds.Rallies), now)) return false;
            RallyIconInfo icon = Readers.HomeRallyIcon(frame);
            if (!icon.Found) return false;
            if ((now - lastRallyLog).TotalSeconds >= 60)
            {
                lastRallyLog = now;
                Log.Info("The rally icon shows on Home: the rally task runs " + (inRound ? "next." : "now."));
            }
            if (!inRound) scheduler.Expedite(TaskIds.Rallies, now);
            return true;
        }

        /// <summary>
        /// Whether the rally icon may bring the rally task forward: not within <see cref="RallyRetrigger"/> of its last run, not while parked, and not when
        /// it comes back by itself within <see cref="RallyHeld"/> for a joined rally's end anyway (it is already due: yes). The 30-minute look with no rally
        /// joined (<see cref="TaskSlot.WatchOnly"/>) never holds it back (0.6.15: the owner, 2026-12-04, a rally missed for minutes because that look was 3 minutes away).
        /// </summary>
        public static bool RallyTriggerAllowed(TaskSlot slot, DateTime now)
        {
            if (slot == null) return true;
            if (slot.IsParked(now)) return false;
            if (slot.LastRunUtc.HasValue && now - slot.LastRunUtc.Value < RallyRetrigger) return false;
            if (!slot.NextDue.HasValue || slot.NextDue.Value <= now || slot.WatchOnly) return true;
            return slot.NextDue.Value - now > RallyHeld;
        }

        /// <summary>After a task of a round: one look at Home, and when the rally icon shows, the rally task goes to <paramref name="at"/> (moved there, or run again).</summary>
        void RallyBetweenTasks(List<ITask> due, int at, HashSet<string> attempted)
        {
            try
            {
                ITask rally = scheduler.Find(TaskIds.Rallies);
                if (rally == null || !rally.IsEnabled(settings.Automation) || link.Input == null) return;
                Frame frame; Classification c = link.Input.Look(out frame);
                if (!CheckHomeRally(frame, c, clock.UtcNow, true)) return;
                // A later place in the list moves up; one that already ran stays where it is (removing it would shift the round's index) and runs again here.
                int i = due.IndexOf(rally, at);
                if (i >= 0) due.RemoveAt(i);
                due.Insert(Math.Min(at, due.Count), rally);
                attempted.Remove(TaskIds.Rallies);
            }
            catch (DeviceException) { }
        }

        /// <summary>How often a missing forge timer on Home may bring the forge upgrade forward (its own failures must not make it run in a loop).</summary>
        public static readonly TimeSpan ForgeHomeCooldown = TimeSpan.FromMinutes(30);
        DateTime lastForgeHomeRead = DateTime.MinValue, lastForgeHomeTrigger = DateTime.MinValue;

        /// <summary>
        /// Home's "Forge Level N" button with no timer under it means no forge upgrade is running (the owner, 2026-11-18: "Can see a forge upgrade isn't in
        /// progress by the lack of a timer. Should indicate we need to upgrade."). When the forge upgrade is on and last thought an upgrade was running
        /// (or did not know), this says so and brings the task forward: in a round to now, from the passive watch to 3 minutes from now. While the
        /// forge upgrade waits for crowns there is no timer either, so that state is left alone. Read-only: no tap. Returns true when it asked.
        /// </summary>
        bool CheckHomeForge(Frame frame, Classification c, DateTime now, bool inRound)
        {
            if (frame == null || c == null || c.Id != ScreenId.Home || c.Confidence < ScreenClassifier.Trusted) return false;
            if (!inRound && (now - lastForgeHomeRead).TotalSeconds < 60) return false;
            if (now - lastForgeHomeTrigger < ForgeHomeCooldown) return false;
            ITask task = scheduler.Find(TaskIds.ForgeUpgrade);
            if (task == null || !task.IsEnabled(settings.Automation)) return false;
            if (!ForgeTimerExpected(knowledge.ForgeUpgrade)) return false;
            lastForgeHomeRead = now;
            HomeForgeInfo home = Readers.HomeForge(frame, link.Ocr);
            if (!NoForgeTimer(home)) return false;
            lastForgeHomeTrigger = now;
            string note = "No upgrade is running: Home shows Forge Level " + home.Level.Value + " with no timer under it, so the forge needs upgrading.";
            knowledge.ForgeUpgrade = new ForgeUpgradeStatus { ObservedUtc = now, Level = home.Level.Value, State = "needed", Note = note };
            Log.Info(note + " The forge upgrade " + (inRound ? "runs in this round." : "runs in a few minutes."));
            scheduler.Expedite(TaskIds.ForgeUpgrade, inRound ? now : now.AddMinutes(3));
            return true;
        }

        /// <summary>
        /// The forge upgrade last saw a running upgrade, or has no status yet: a missing timer is news. (After an unknown panel the task keeps its own
        /// two-hour recheck, so a panel it cannot read is not opened every half hour.)
        /// </summary>
        public static bool ForgeTimerExpected(ForgeUpgradeStatus status)
        {
            return status == null || status.State == "inProgress";
        }

        /// <summary>The forge level was read and nothing at all is printed under the button (an unreadable timer is not "no timer").</summary>
        public static bool NoForgeTimer(HomeForgeInfo home)
        {
            return home != null && home.Level.HasValue && !home.Timer.HasValue && !home.TimerUnreadable;
        }

        // ================================================================ persistence

        void SaveIfDue(DateTime now)
        {
            scheduler.Persist();
            if (knowledgeDirty && (now - lastKnowledgeSave).TotalSeconds >= 30) SaveKnowledgeNow();
        }

        void SaveKnowledgeNow()
        {
            knowledgeDirty = false;
            lastKnowledgeSave = clock.UtcNow;
            knowledgeStore.Save(knowledge);
        }
    }
}
