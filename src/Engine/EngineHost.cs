using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using AnvilAide.Tree;
using AnvilAide.Vision;

namespace AnvilAide.Engine
{
    /// <summary>
    /// The engine (DESIGN sections 3, 4, 8): one engine thread owns the game connection and runs rounds; the UI and the phone only change a
    /// little control state under a lock (and wake the engine) and read immutable snapshots. Nothing on the public surface blocks for long.
    /// This file is the public surface; <c>EngineHost.Loop.cs</c> is the thread, the rounds and the passive watch.
    /// </summary>
    public sealed partial class EngineHost : IDesktopHost
    {
        public const int LogRingSize = 2000;   // 0.5.7: 2000 (was 500), so a task filter on the Log page has more than the last few minutes to show
        public const int ChangedIntervalMs = 250;

        readonly EngineServices svc;
        readonly IClock clock;
        readonly IInstanceController instance;
        readonly IGameLink link;
        readonly Scheduler scheduler;
        readonly StateStore state;
        readonly KnowledgeStore knowledgeStore;
        readonly FileHistory history;
        readonly Notifier notifier;
        readonly Knowledge knowledge = new Knowledge();
        readonly RemoteService remote;
        readonly Action<int> testSleep;

        readonly object gate = new object();           // control state below
        readonly object settingsGate = new object();
        volatile Settings settings;
        Settings appliedSettings;                       // what the engine thread last applied (guards, reconnect)

        // ---- control state (under gate)
        bool running;
        bool forceRound;
        DateTime? pausedUntil;
        string hold;                                    // "loggedInElsewhere" while the game is signed in on another device
        bool openRequested, closeRequested, settingsDirty, resumeInputAll;
        readonly HashSet<string> resumeInputTasks = new HashSet<string>();
        CancellationTokenSource roundCts;
        int stopSerial;                                 // bumped by every Stop (and by Dispose): a running task that polls ctx.Continue ends early
        string leftForUser;                             // the forged item a task left on screen for the user ("Plasma Bow: ..."), null when none
        string currentTask;                             // id of the task running now
        string activity = "";
        string lastError;                               // engine-level problem (cannot reach the game...)
        readonly Dictionary<string, string> extraAttention = new Dictionary<string, string>();   // attention not tied to a scheduled task
        readonly HashSet<string> disabledByInput = new HashSet<string>();                       // tasks SafeInput switched off (gem-risk refusals)
        DateTime? lastRoundUtc;
        DateTime roundRetryAt = DateTime.MinValue;
        int roundFailures;
        string notifiedDueFor = "";

        volatile bool roundActive, manualActive, disposed, threadMode;
        bool? instanceOpen;
        DateTime lastOpenPoll = DateTime.MinValue;
        DateTime frameUtc = DateTime.MinValue;
        volatile Snapshot snapshot;
        int engineThreadId;

        // ---- work queue (for things that must run on the engine thread)
        readonly ConcurrentQueue<WorkItem> work = new ConcurrentQueue<WorkItem>();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        Thread thread;

        // ---- log ring
        readonly object ringGate = new object();
        readonly List<LogLine> ring = new List<LogLine>();
        long nextLogId = 1;

        // ---- change event
        readonly object changedGate = new object();
        readonly Timer changedTimer;
        long lastChangedTicks;
        bool changedScheduled;
        public event Action Changed;

        // ---- frame cache
        readonly object frameGate = new object();
        Frame cachedFrame;
        byte[] cachedPng;

        public EngineHost(Settings initial, EngineServices services = null)
        {
            svc = services ?? new EngineServices();
            clock = svc.Clock ?? SystemClock.Instance;
            testSleep = svc.Sleep;
            settings = Copy(initial ?? new Settings());
            appliedSettings = settings;

            state = svc.State ?? new StateStore();
            instance = svc.Instance ?? new BlueStacksInstanceController(() => settings);
            link = svc.Link ?? new AdbGameLink(() => settings, clock);
            knowledgeStore = svc.KnowledgeStore ?? new KnowledgeStore();
            history = svc.History ?? new FileHistory();
            scheduler = new Scheduler(clock, state);
            scheduler.SetTasks(svc.Tasks ?? TaskRegistry.CreateAll());
            WireTeach();
            reportTransport = svc.NotifyTransport ?? new HttpNotifyTransport();
            notifier = new Notifier(() => settings.Automation.Notify, reportTransport, clock, svc.StartThread);

            knowledgeStore.Load(knowledge);
            knowledge.Changed += name => { knowledgeDirty = true; RaiseChanged(); };

            RestoreControlState();
            changedTimer = new Timer(FireChanged, null, Timeout.Infinite, Timeout.Infinite);
            lastChangedTicks = Stopwatch.GetTimestamp();
            Log.Written += OnLog;

            RemoteOptions remoteOptions = svc.RemoteOptions ?? RemoteOptions.Load();
            remote = new RemoteService(this, remoteOptions, clock);
            if (svc.StartRemote && remoteOptions.Enabled) remote.Start();

            ApplyGuards(null);
            PublishSnapshot();
            if (svc.StartThread)
            {
                threadMode = true;
                thread = new Thread(ThreadMain) { IsBackground = true, Name = "Anvil Aide engine" };
                thread.Start();
            }
        }

        static Settings Copy(Settings s)
        {
            Settings copy = Json.Deserialize<Settings>(Json.Serialize(s)) ?? new Settings();
            copy.Normalize();
            return copy;
        }

        void RestoreControlState()
        {
            DateTime now = clock.UtcNow;
            DateTime? until = state.GetDeadline(Scheduler.KeyPausedUntil);
            if (until.HasValue && until.Value > now) pausedUntil = until;
            AppState s = state.Load();
            string h;
            if (s.Deadlines.TryGetValue(Scheduler.KeyHold, out h) && !string.IsNullOrEmpty(h)) hold = h;
        }

        /// <summary>Starts the engine again after a Restart that stopped it: a soft start (due timers run as usual, no forced round).</summary>
        public void ResumeAfterRestart()
        {
            if (instance.IsConfigured) StartEngine(false);
        }

        public RemoteService Remote { get { return remote; } }
        public Knowledge Knowledge { get { return knowledge; } }
        public bool IsBusy { get { return roundActive || manualActive; } }

        /// <summary>The scheduler (for tests and diagnostics).</summary>
        internal Scheduler Scheduler { get { return scheduler; } }
        internal Notifier Notifier { get { return notifier; } }
        internal FileHistory History { get { return history; } }
        internal KnowledgeStore KnowledgeStore { get { return knowledgeStore; } }

        public string Version
        {
            get
            {
                if (!string.IsNullOrEmpty(svc.Version)) return svc.Version;
                try
                {
                    Assembly entry = Assembly.GetEntryAssembly();
                    if (entry != null)
                    {
                        var info = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(entry, typeof(AssemblyInformationalVersionAttribute));
                        if (info != null && !string.IsNullOrEmpty(info.InformationalVersion)) return info.InformationalVersion;
                        return entry.GetName().Version.ToString(3);
                    }
                }
                catch (Exception) { }
                return "0.0.0";
            }
        }

        // ================================================================ settings

        public Settings GetSettings() { return Copy(settings); }

        public CommandResult SaveSettings(Settings updated)
        {
            if (updated == null) return CommandResult.Fail("No settings were given.");
            try
            {
                Settings copy = Copy(updated);
                lock (settingsGate)
                {
                    copy.Save();
                    settings = copy;
                }
                lock (gate) settingsDirty = true;
                ReapplyGuards();
                Wake();
                RaiseChanged();
                return CommandResult.Success("Settings saved");
            }
            catch (Exception ex)
            {
                Log.Error("Could not save settings", ex);
                return CommandResult.Fail("Could not save the settings: " + ex.Message);
            }
        }

        /// <summary>Read-modify-write of the settings under one lock (phone commands must not lose a concurrent edit).</summary>
        CommandResult UpdateSettings(Action<Settings> change)
        {
            try
            {
                lock (settingsGate)
                {
                    Settings copy = Copy(settings);
                    change(copy);
                    copy.Normalize();
                    copy.Save();
                    settings = copy;
                }
                lock (gate) settingsDirty = true;
                ReapplyGuards();
                Wake();
                RaiseChanged();
                return null;
            }
            catch (Exception ex)
            {
                Log.Error("Could not save settings", ex);
                return CommandResult.Fail("Could not save the settings: " + ex.Message);
            }
        }

        // ================================================================ commands

        public CommandResult Execute(string command, Dictionary<string, object> args)
        {
            args = args ?? new Dictionary<string, object>();
            try
            {
                CommandResult result;
                switch (command)
                {
                    case RemoteCommands.Start:
                        {
                            string refusal = PlayRefusal(true);
                            if (refusal != null) return CommandResult.Fail(refusal);
                            AskForStats();   // before the engine runs, so the first round already has it
                            StartEngine(true);
                            result = CommandResult.Success("Started");
                            break;
                        }
                    case RemoteCommands.Stop:
                        lock (gate) { running = false; forceRound = false; reopenRound = false; Interlocked.Increment(ref stopSerial); }
                        result = CommandResult.Success(roundActive ? "Stopping after the current task" : "Stopped");
                        break;
                    case RemoteCommands.RunNow: result = RunNow(Str(args, "task"), false); break;
                    case RemoteCommands.ScanPvp: result = RunNow(TaskIds.Pvp, true); break;
                    case RemoteCommands.Pause: result = Pause(args); break;
                    case RemoteCommands.Resume: result = Resume(args); break;
                    case RemoteCommands.OpenInstance:
                        {
                            string refusal = PlayRefusal(true);
                            if (refusal != null) return CommandResult.Fail(refusal);
                            lock (gate) openRequested = true;
                            result = CommandResult.Success("Opening BlueStacks");
                            break;
                        }
                    case RemoteCommands.CloseInstance:
                        {
                            string setup = instance.SetupProblem;
                            if (setup != null) return CommandResult.Fail(setup);
                            lock (gate) closeRequested = true;
                            result = CommandResult.Success(roundActive ? "Will close BlueStacks when the current round ends" : "Closing BlueStacks");
                            break;
                        }
                    case RemoteCommands.SetTaskEnabled: result = SetTaskEnabled(Str(args, "task"), args.ContainsKey("enabled") && args["enabled"] is bool && (bool)args["enabled"]); break;
                    case RemoteCommands.SetResearchMode: result = SetResearchMode(Str(args, "tree"), Str(args, "mode"), Str(args, "focusNode")); break;
                    default: return CommandResult.Fail("Unknown command");
                }
                Log.Info("Command " + command + ": " + (result.Ok ? "ok" : "refused (" + result.Message + ")"));
                Wake();
                PublishSnapshot();
                return result;
            }
            catch (Exception ex)
            {
                Log.Error("Command " + command + " failed", ex);
                return CommandResult.Fail("The command failed: " + ex.Message);
            }
        }

        static string Str(Dictionary<string, object> args, string key)
        {
            object v;
            return args.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
        }

        /// <summary>Why the engine may not start work that touches the game now (an "I'm playing" pause, signed in elsewhere, not set up); null when it may.</summary>
        string PlayRefusal(bool needsSetup)
        {
            DateTime now = clock.UtcNow;
            lock (gate)
            {
                if (pausedUntil.HasValue && pausedUntil.Value > now) return "You are playing, so Anvil Aide is paused until " + pausedUntil.Value.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) + ". Press Resume first.";
                if (hold != null) return "The game is signed in on another device. Press Resume when you are done there.";
            }
            if (Recording) return "A Teach recording is running. Stop it on the Teach tab first.";
            if (needsSetup) { string setup = instance.SetupProblem; if (setup != null) return setup; }
            return null;
        }

        /// <summary>
        /// Start reads My stats afresh before anything else, however new the last card is (the owner, 2026-12-23): he may have played and changed gear
        /// meanwhile. The request lasts until a read succeeds, so a first round that never reached the game does not lose it.
        /// </summary>
        void AskForStats()
        {
            ITask own = scheduler.Find(TaskIds.OwnCard);
            if (own == null || !own.IsEnabled(settings.Automation)) return;
            ownCardRefreshWanted = true;
            scheduler.Expedite(TaskIds.OwnCard, clock.UtcNow);
        }

        void StartEngine(bool force)
        {
            lock (gate) { running = true; if (force) forceRound = true; }
            Wake();
        }

        public CommandResult EquipPets()
        {
            try
            {
                PetInventory inv = knowledge.Pets;
                if (inv == null || inv.Pets == null || inv.Pets.Count == 0) return CommandResult.Fail("There is no pet scan yet. Scan your pets first.");
                PetPlan plan = PetPlanner.Plan(knowledge.OwnCard, inv, settings.Automation.Goals, clock.UtcNow);
                if (plan.Best == null) return CommandResult.Fail(string.IsNullOrEmpty(plan.Summary) ? "There is no pet recommendation." : plan.Summary);
                if (plan.AlreadyBest) return CommandResult.Fail("You already wear the recommended pets.");
                knowledge.PetEquipRequestedUtc = clock.UtcNow;
                CommandResult r = RunNow(TaskIds.Pets, false);
                if (!r.Ok) { knowledge.PetEquipRequestedUtc = null; return r; }
                ReapplyGuards();
                Log.Info("Command equipPets: queued");
                Wake();
                PublishSnapshot();
                return CommandResult.Success("Queued: the next Pets run equips the recommended pets.");
            }
            catch (Exception ex)
            {
                Log.Error("Command equipPets failed", ex);
                return CommandResult.Fail("The command failed: " + ex.Message);
            }
        }

        public CommandResult EquipMount()
        {
            try
            {
                PetInventory inv = knowledge.Mounts;
                if (inv == null || inv.Pets == null || inv.Pets.Count == 0) return CommandResult.Fail("There is no mount scan yet. Scan your mounts first.");
                PetPlan plan = PetPlanner.PlanMount(knowledge.OwnCard, inv, settings.Automation.Goals, clock.UtcNow);
                if (plan.Best == null) return CommandResult.Fail(string.IsNullOrEmpty(plan.Summary) ? "There is no mount recommendation." : plan.Summary);
                if (plan.AlreadyBest) return CommandResult.Fail("You already ride the recommended mount.");
                knowledge.MountEquipRequestedUtc = clock.UtcNow;
                CommandResult r = RunNow(TaskIds.Mounts, false);
                if (!r.Ok) { knowledge.MountEquipRequestedUtc = null; return r; }
                ReapplyGuards();
                Log.Info("Command equipMount: queued");
                Wake();
                PublishSnapshot();
                return CommandResult.Success("Queued: the next Mounts run equips the recommended mount.");
            }
            catch (Exception ex)
            {
                Log.Error("Command equipMount failed", ex);
                return CommandResult.Fail("The command failed: " + ex.Message);
            }
        }

        public CommandResult MarkGearKept(bool keptNew)
        {
            try
            {
                string message;
                string error = BattleGear.MarkKept(knowledge, keptNew, clock.UtcNow, out message, settings.Automation.Goals);
                if (error != null) return CommandResult.Fail(error);
                if (string.Equals(knowledge.OwnCard?.Source, "hypothetical", StringComparison.OrdinalIgnoreCase)) { Interlocked.Exchange(ref manualGearRefresh, 1); Wake(); }
                Log.Info("Command markGearKept: " + (keptNew ? "the new item" : "the old item") + ". " + message);
                PublishSnapshot();
                return CommandResult.Success(message);
            }
            catch (Exception ex)
            {
                Log.Error("Command markGearKept failed", ex);
                return CommandResult.Fail("The command failed: " + ex.Message);
            }
        }

        CommandResult RunNow(string id, bool pvpScan)
        {
            if (string.IsNullOrEmpty(id) || !scheduler.Has(id)) return CommandResult.Fail("Unknown task");
            ITask task = scheduler.Find(id);
            Settings s = settings;
            if (!task.IsEnabled(s.Automation)) return CommandResult.Fail(task.Name + " is switched off. Turn it on first.");
            string refusal = PlayRefusal(true);
            if (refusal != null) return CommandResult.Fail(refusal);
            lock (gate)
            {
                if (disabledByInput.Contains(id)) return CommandResult.Fail(task.Name + " was switched off after repeated gem-risk refusals. Press Resume first.");
            }
            scheduler.RunNow(id, clock.UtcNow);
            return CommandResult.Success(pvpScan ? "PvP scan queued" : "Queued " + task.Name);
        }

        CommandResult Pause(Dictionary<string, object> args)
        {
            int minutes = settings.Automation.Rounds.PauseMinutes;
            object m;
            if (args.TryGetValue("minutes", out m) && m != null)
            {
                try { minutes = Convert.ToInt32(m, CultureInfo.InvariantCulture); }
                catch (Exception) { return CommandResult.Fail("\"minutes\" must be a number."); }
            }
            minutes = Math.Max(1, Math.Min(RemoteCommands.MaxPauseMinutes, minutes));
            DateTime until = clock.UtcNow.AddMinutes(minutes);
            lock (gate)
            {
                pausedUntil = until;
                var cts = roundCts;
                if (cts != null) { try { cts.Cancel(); } catch (ObjectDisposedException) { } }   // the running task stops at its next step
            }
            PersistControl();
            return CommandResult.Success("Paused for " + minutes + " minutes");
        }

        CommandResult Resume(Dictionary<string, object> args)
        {
            string only = Str(args, "task");
            DateTime now = clock.UtcNow;
            lock (gate)
            {
                pausedUntil = null; hold = null;
                if (only == null) { resumeInputAll = true; extraAttention.Clear(); disabledByInput.Clear(); }
                else { resumeInputTasks.Add(only); extraAttention.Remove("disabled:" + only); disabledByInput.Remove(only); }
                lastError = null; roundFailures = 0; roundRetryAt = DateTime.MinValue;
            }
            scheduler.Unpark(only, now);
            PersistControl();
            return CommandResult.Success("Resumed");
        }

        static bool SetTaskOption(AutomationSettings a, string id, bool on)
        {
            switch (id)
            {
                case TaskIds.Eggs: a.Eggs.Enabled = on; return true;
                case TaskIds.Research: a.Research.Enabled = on; return true;
                case TaskIds.Rewards: a.Rewards.CollectOffline = on; return true;
                case TaskIds.Dungeons: a.Dungeons.Enabled = on; return true;
                case TaskIds.Pvp: a.Pvp.ScanEnabled = on; if (!on) a.Pvp.AutoFight = false; return true;
                case TaskIds.OwnCard: a.OwnCard.Enabled = on; return true;
                case TaskIds.Pets: a.Pets.Enabled = on; return true;
                case TaskIds.Mounts: a.Mounts.Enabled = on; return true;
                case TaskIds.Forge: a.Forge.AutoForgeGear = on; if (!on) { a.Forge.AutoForge = false; a.Forge.AutoDecide = false; } return true;
                case TaskIds.ForgeUpgrade: a.ForgeUpgrade.Enabled = on; return true;
                case TaskIds.Clan: a.Clan.Enabled = on; return true;
                case TaskIds.ClanWar: a.ClanWar.Enabled = on; return true;
                case TaskIds.WarClutch: a.WarClutch.Enabled = on; if (on) a.ClanWar.Enabled = true; return true;
                case TaskIds.Rallies: a.Rallies.Enabled = on; return true;
                default: return false;
            }
        }

        CommandResult SetTaskEnabled(string id, bool enabled)
        {
            if (string.IsNullOrEmpty(id) || !scheduler.Has(id)) return CommandResult.Fail("Unknown task");
            bool known = true;
            CommandResult failed = UpdateSettings(s => { known = SetTaskOption(s.Automation, id, enabled); });
            if (failed != null) return failed;
            if (!known) return CommandResult.Fail("This task cannot be switched from here.");
            ITask task = scheduler.Find(id);
            if (enabled && !task.IsEnabled(settings.Automation))
                return CommandResult.Fail(id == TaskIds.Dungeons ? "Choose a mode for at least one dungeon on the Dungeons card first." : task.Name + " could not be switched on from here. Check its settings.");
            if (enabled)
            {
                scheduler.MakeDue(id, clock.UtcNow);
                if (id == TaskIds.OwnCard) scheduler.MakeDue(TaskIds.Pvp, clock.UtcNow);   // PvP odds were waiting for the own card
            }
            return CommandResult.Success(task.Name + (enabled ? " on" : " off"));
        }

        CommandResult SetResearchMode(string tree, string mode, string focusNode)
        {
            tree = (tree ?? "").Trim().ToLowerInvariant();
            mode = (mode ?? "").Trim().ToLowerInvariant();
            if (!TreeIds.All.Contains(tree)) return CommandResult.Fail("Unknown tree");
            if (!ResearchModes.All.Contains(mode)) return CommandResult.Fail("Unknown research mode");
            string node = null;
            if (mode == ResearchModes.Focus)
            {
                TreeMap map = knowledge.GetTreeMap(tree);
                node = EngineReports.ResolveNode(map, focusNode);
                if (node == null)
                {
                    bool mapEmpty = map == null || map.Nodes.Count == 0;
                    if (mapEmpty && !string.IsNullOrWhiteSpace(focusNode) && System.Text.RegularExpressions.Regex.IsMatch(focusNode.Trim(), @"^[a-z]+:\d+:\d+$")) node = focusNode.Trim();
                    else return CommandResult.Fail(mapEmpty ? "The nodes of this tree are not known yet; let research run once first." : "Unknown node");
                }
            }
            CommandResult failed = UpdateSettings(s =>
            {
                var goals = s.Automation.Research.Goals;
                goals.RemoveAll(g => string.Equals(g.Tree, tree, StringComparison.OrdinalIgnoreCase));
                goals.Insert(0, new ResearchGoal { Tree = tree, Mode = mode, FocusNode = node });   // the newest choice leads; older trees stay as fallbacks
            });
            if (failed != null) return failed;
            return CommandResult.Success("Research set: " + TreeIds.DisplayName(tree) + ", " + EngineReports.ModeName(mode));
        }

        /// <summary>Sends a test message to the configured ntfy topic and/or Discord webhook (for the settings page). Returns what happened.</summary>
        public CommandResult SendTestNotification()
        {
            NotifyOptions o = settings.Automation.Notify;
            if (string.IsNullOrWhiteSpace(o.NtfyTopic) && string.IsNullOrWhiteSpace(o.DiscordWebhook)) return CommandResult.Fail("Set an ntfy topic or a Discord webhook first.");
            notifier.Notify(NotifyKinds.Test, "Anvil Aide test " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture), "If you can read this, notifications work.", 3, "white_check_mark");
            return CommandResult.Success("Test message sent");
        }

        void PersistControl()
        {
            DateTime? until; string h;
            lock (gate) { until = pausedUntil; h = hold; }
            try
            {
                state.Update(s =>
                {
                    if (until.HasValue) s.Deadlines[Scheduler.KeyPausedUntil] = Scheduler.Iso(until.Value); else s.Deadlines.Remove(Scheduler.KeyPausedUntil);
                    if (h != null) s.Deadlines[Scheduler.KeyHold] = h; else s.Deadlines.Remove(Scheduler.KeyHold);
                });
            }
            catch (Exception ex) { Log.Warn("Could not save the engine state: " + ex.Message); }
        }

        // ================================================================ reports (IRemoteHost)

        public RemoteStatus GetStatus()
        {
            Snapshot s = snapshot ?? PublishSnapshot();
            DateTime now = clock.UtcNow;
            var status = new RemoteStatus
            {
                Version = Version, ServerNowMs = Epoch.Ms(now), State = s.State, StateText = s.StateText, Running = s.Running, Activity = s.Activity,
                Attention = s.Attention, InstanceOpen = s.InstanceOpen, InstanceName = s.InstanceName,
                PausedUntilMs = s.PausedUntil.HasValue && s.PausedUntil.Value > now ? Epoch.Ms(s.PausedUntil) : null,
                NextRoundMs = Epoch.Ms(s.NextRound), FrameMs = s.FrameUtc > DateTime.MinValue ? Epoch.Ms(s.FrameUtc) : (long?)null,
                Tasks = EngineReports.Tasks(s.Tasks), Research = EngineReports.Research(knowledge, settings.Automation)
            };
            return status;
        }

        public PvpReport GetPvp()
        {
            return EngineReports.Pvp(knowledge, scheduler.Peek(TaskIds.Pvp) != null && (currentTask == TaskIds.Pvp || scheduler.Peek(TaskIds.Pvp).ForceDue));
        }

        public GearReport GetGearCompare() { return EngineReports.Gear(knowledge); }
        public StatRangeTable GetStatRanges() { return EngineReports.StatRanges(); }
        public ClanReport GetClan()
        {
            DateTime now = clock.UtcNow;
            ClanReport r = EngineReports.Clan(knowledge, settings.Automation, now);
            r.ReportReady = settings.Automation.Clan != null && !string.IsNullOrWhiteSpace(settings.Automation.Clan.ReportWebhook);
            r.ReportStatus = ClanReportStatus(now);
            return r;
        }

        public LogPage GetLog(long sinceId)
        {
            lock (ringGate)
                return new LogPage { LastId = nextLogId - 1, Entries = ring.Where(l => l.Id > sinceId).ToList() };
        }

        void OnLog(LogEntry e)
        {
            lock (ringGate)
            {
                ring.Add(new LogLine { Id = nextLogId++, TimeMs = Epoch.Ms(e.Time.ToUniversalTime()), Level = e.Level.ToString(), Message = e.Message, Topic = LogTopics.Of(e.Message, currentTask) });   // currentTask is read without the gate: a reference read is atomic, and a line on the edge of a task may go either way
                if (ring.Count > LogRingSize) ring.RemoveRange(0, ring.Count - LogRingSize);
            }
            RaiseChanged();
        }

        /// <summary>The newest frame as a 1080x1920 PNG (encoded once per frame), or null when there is none yet.</summary>
        public byte[] GetLatestFramePng()
        {
            SafeInput input = link.Input;
            if (input == null) return null;
            // SafeInput's lock is held while the engine captures and taps; never make an HTTP thread wait for long on it.
            Frame frame = null;
            var read = Task.Run(() => input.LastFrame);
            if (read.Wait(400)) frame = read.Result;
            lock (frameGate)
            {
                if (frame == null) return cachedPng;
                if (!ReferenceEquals(frame, cachedFrame))
                {
                    using (var bitmap = frame.ToBitmap())
                    using (var ms = new MemoryStream())
                    {
                        bitmap.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                        cachedPng = ms.ToArray();
                    }
                    cachedFrame = frame;
                }
                return cachedPng;
            }
        }

        // ================================================================ manual taps

        /// <summary>Why a tap from the phone must be refused right now (null = allowed).</summary>
        string ManualRefusal()
        {
            DateTime now = clock.UtcNow;
            lock (gate)
            {
                if (pausedUntil.HasValue && pausedUntil.Value > now) return "You are playing, so taps from the phone are off. Press Resume first.";
                if (hold != null) return "The game is signed in on another device; taps are off until you press Resume.";
            }
            string setup = instance.SetupProblem;
            if (setup != null) return setup;
            if (roundActive) return "A task is running; taps are refused while it runs. Try again when it is done.";
            if (instanceOpen == false) return "BlueStacks is not open.";
            return null;
        }

        public CommandResult ManualTap(int x, int y)
        {
            string refusal = ManualRefusal();
            if (refusal != null) return CommandResult.Fail(refusal);
            CommandResult result = OnEngine(() =>
            {
                // The engine thread is the only one that touches the game, so this tap cannot land between a task's verify and its tap.
                string again = ManualRefusal();
                if (again != null) return CommandResult.Fail(again);
                manualActive = true;
                try
                {
                    string problem;
                    if (!link.Connected && !SafeConnect(out problem)) return CommandResult.Fail("Cannot reach BlueStacks: " + problem);
                    WireInput();
                    InputResult r = link.Input.TapManual(x, y);
                    if (!r.Ok) return CommandResult.Fail("Refused: " + r.Reason);
                    Log.Info("Phone tap at " + x + "," + y + (r.Sent ? "" : " (dry run: nothing was sent)"));
                    return CommandResult.Success((r.Sent ? "Tapped " : "Dry run: would tap ") + x + "," + y);
                }
                catch (DeviceException ex) { link.Disconnect(); return CommandResult.Fail(ex.Message); }
                catch (Exception ex) { Log.Error("Manual tap failed", ex); return CommandResult.Fail("The tap failed: " + ex.Message); }
                finally { manualActive = false; PublishSnapshot(); }
            }, 8000);
            return result ?? CommandResult.Fail("The engine is busy; try again in a moment.");
        }

        // ================================================================ idle guard, connection, instances

        public bool StopAndWait(TimeSpan wait)
        {
            lock (gate) { running = false; forceRound = false; reopenRound = false; Interlocked.Increment(ref stopSerial); }
            Wake();
            var until = DateTime.UtcNow + wait;
            while (IsBusy && DateTime.UtcNow < until) Thread.Sleep(25);
            return !IsBusy;
        }

        public ConnectionReport CheckConnection()
        {
            return link.Check();
        }

        public IList<InstanceChoice> ListInstances()
        {
            var list = new List<InstanceChoice>();
            try
            {
                BlueStacksConfig config = BlueStacksConfig.Load();
                foreach (var i in config.Instances)
                {
                    bool open = false;
                    try { open = BlueStacksInstance.IsRunning(i); } catch (Exception) { }
                    list.Add(new InstanceChoice { Id = i.Id, DisplayName = i.Label, AdbPort = i.AdbPort, AdbEnabled = config.AdbEnabled, Running = open, HasGame = null });
                }
            }
            catch (Exception ex) { Log.Warn("Could not list the BlueStacks instances: " + ex.Message); }
            return list;
        }

        // ================================================================ change event

        void RaiseChanged()
        {
            if (disposed) return;
            lock (changedGate)
            {
                if (changedScheduled) return;
                long sinceMs = (Stopwatch.GetTimestamp() - lastChangedTicks) * 1000 / Stopwatch.Frequency;
                int dueIn = (int)Math.Max(0, ChangedIntervalMs - sinceMs);
                changedScheduled = true;
                try { changedTimer.Change(dueIn, Timeout.Infinite); } catch (ObjectDisposedException) { }
            }
        }

        void FireChanged(object _)
        {
            lock (changedGate) { changedScheduled = false; lastChangedTicks = Stopwatch.GetTimestamp(); }
            Action handler = Changed;
            if (handler == null || disposed) return;
            try { handler(); } catch (Exception ex) { Log.Warn("A Changed handler failed: " + ex.Message); }
        }

        // ================================================================ dispose

        public void Dispose()
        {
            if (disposed) return;
            lock (gate)
            {
                disposed = true; running = false; Interlocked.Increment(ref stopSerial);
                var cts = roundCts;
                if (cts != null) { try { cts.Cancel(); } catch (ObjectDisposedException) { } }
            }
            StopRecordingOnExit();
            Wake();
            Log.Written -= OnLog;
            var t = thread;
            if (t != null && t != Thread.CurrentThread && !t.Join(8000)) Log.Warn("The engine thread did not stop within 8 seconds.");
            try { scheduler.Persist(); } catch (Exception) { }
            try { PersistControl(); } catch (Exception) { }
            try { knowledgeStore.Save(knowledge); } catch (Exception) { }
            try { remote.Dispose(); } catch (Exception) { }
            try { notifier.Dispose(); } catch (Exception) { }
            try { link.Dispose(); } catch (Exception) { }
            try { changedTimer.Dispose(); } catch (Exception) { }
        }
    }
}
