using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using AnvilAide.Tree;
using AnvilAide.Vision;

// Engine (src\Engine, src\Device\InstanceCloser): scheduler, rounds, close/reopen, notifier, knowledge store, history, status mapping.
// Everything runs on fakes: a FakeDevice-backed game link, a recording instance controller, a fake notify transport, a fake window layer.
// Helpers are prefixed En so other areas' partials never collide.
public static partial class Tests
{
    static readonly DateTime EnStart = new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc);

    // ================================================================================================ fakes

    sealed class EnTask : ITask
    {
        public EnTask(string id, Func<TaskContext, TaskOutcome> behavior = null, List<string> order = null)
        {
            Id = id; Name = TaskIds.DisplayName(id); this.behavior = behavior; this.order = order;
        }
        readonly Func<TaskContext, TaskOutcome> behavior;
        readonly List<string> order;
        public string Id { get; private set; }
        public string Name { get; private set; }
        public readonly List<DateTime> Runs = new List<DateTime>();
        public TaskContext LastContext;
        /// <summary>Reads the real option so setTaskEnabled is visible through the task.</summary>
        public bool IsEnabled(AutomationSettings a)
        {
            switch (Id)
            {
                case TaskIds.Eggs: return a.Eggs.Enabled;
                case TaskIds.Research: return a.Research.Enabled;
                case TaskIds.Rewards: return a.Rewards.CollectOffline;
                case TaskIds.Dungeons: return a.Dungeons.Enabled;
                case TaskIds.Pvp: return a.Pvp.ScanEnabled;
                case TaskIds.OwnCard: return a.OwnCard.Enabled;
                case TaskIds.Forge: return a.Forge.AutoForgeGear || a.Forge.AutoForge || a.Forge.AutoDecide;
                case TaskIds.ForgeUpgrade: return a.ForgeUpgrade.Enabled;
                case TaskIds.Clan: return a.Clan.Enabled;
            }
            return true;
        }
        public TaskOutcome Run(TaskContext ctx)
        {
            Runs.Add(ctx.Clock.UtcNow);
            LastContext = ctx;
            if (order != null) order.Add(Id);
            return behavior == null ? TaskOutcome.Done("did " + Id) : behavior(ctx);
        }
    }

    sealed class EnController : IInstanceController
    {
        public bool Configured = true, IsOpenNow;
        public readonly List<string> Calls = new List<string>();
        public bool CloseSucceeds = true;
        public Action OnOpen;
        public bool IsConfigured { get { return Configured; } }
        public string SetupProblem { get { return Configured ? null : "Choose the BlueStacks instance that runs Forge Master in Settings."; } }
        public string Name { get { return Configured ? "Forge Masters" : null; } }
        public bool IsOpen() { return IsOpenNow; }
        public void Open() { Calls.Add("open"); IsOpenNow = true; if (OnOpen != null) OnOpen(); }
        public bool Close() { Calls.Add("close"); if (CloseSucceeds) IsOpenNow = false; return CloseSucceeds; }
    }

    sealed class EnLink : IGameLink
    {
        public readonly FakeDevice Device;
        public SafeInput Input { get; private set; }
        public Navigator Nav { get; private set; }
        public IOcr Ocr { get { return GameOcr(); } }
        public bool Connected { get; private set; }
        public bool ConnectOk = true, Booted = true;
        public int ConnectCalls, Disconnects, ConnectFailures, BootFailures;
        public ConnectionReport Report = new ConnectionReport { Ok = true, Message = "Connected (fake)." };
        public EnLink(FakeDevice device, IClock clock, Action<int> sleep)
        {
            Device = device;
            Input = new SafeInput(device, GameOcr(), clock, sleep);
            Input.DiagnosticsFolder = Path.Combine(scratch, "diagnostics-en-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Nav = new Navigator(Input);
        }
        public bool Connect(out string problem)
        {
            ConnectCalls++;
            bool ok = ConnectOk && ConnectFailures <= 0;
            if (ConnectFailures > 0) ConnectFailures--;
            Connected = ok; problem = ok ? null : "adb offline";
            return ok;
        }
        public bool BootCompleted() { if (BootFailures > 0) { BootFailures--; return false; } return Booted; }
        public void Disconnect() { Disconnects++; Connected = false; }
        public ConnectionReport Check() { return Report; }
        public void Dispose() { }
    }

    sealed class EnTransport : INotifyTransport
    {
        public sealed class Posted { public string Url, ContentType, Body; public Dictionary<string, string> Headers; }
        public readonly List<Posted> Posts = new List<Posted>();
        public bool Fail;
        public string FailMessage = "boom";
        /// <summary>Fails one post when this returns true for (url, posts that already went to that url).</summary>
        public Func<string, int, bool> FailWhen;
        void INotifyTransport.Post(string url, IDictionary<string, string> headers, string contentType, byte[] body)
        {
            if (Fail || (FailWhen != null && FailWhen(url, Posts.Count(p => p.Url == url)))) throw new System.IO.IOException(FailMessage);
            Posts.Add(new Posted { Url = url, ContentType = contentType, Headers = new Dictionary<string, string>(headers), Body = System.Text.Encoding.UTF8.GetString(body) });
        }
    }

    /// <summary>A whole engine on fakes: manual clock, fake instance, a device showing the home screen, recording notifier. No thread.</summary>
    sealed class EnRig : IDisposable
    {
        public readonly ManualClock Clock = new ManualClock(EnStart);
        public readonly EnController Controller = new EnController();
        public readonly FakeDevice Device;
        public readonly EnLink Link;
        public readonly EnTransport Transport = new EnTransport();
        public readonly List<EnTask> Tasks = new List<EnTask>();
        public readonly List<string> Order = new List<string>();
        public readonly Settings Settings = new Settings { InstanceId = "Pie64_2" };
        public readonly string DataRoot;
        public EngineHost Host;
        readonly string oldData;
        readonly Action<int> sleep;
        public bool Remote;
        public RemoteOptions RemoteOptions;

        public EnRig(Action<Settings> tweak = null, Frame screen = null, bool open = true)
        {
            oldData = Paths.Data;
            DataRoot = Path.Combine(scratch, "engine-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Paths.UseRoot(DataRoot);
            Settings.Automation.Notify.NtfyTopic = "aa-test";
            Settings.Automation.Notify.OnRoundDone = true;
            Settings.Automation.Notify.OnEggsStarted = true;
            Settings.Automation.Notify.OnDailyReset = true;
            Settings.Automation.Notify.OnInactiveMembers = true;
            if (tweak != null) tweak(Settings);
            Controller.IsOpenNow = open;
            sleep = ms => Clock.Advance(TimeSpan.FromMilliseconds(ms));
            Device = new FakeDevice(screen ?? Capture("02-home.png"));
            Link = new EnLink(Device, Clock, sleep);
        }

        public EnTask Add(string id, Func<TaskContext, TaskOutcome> behavior = null)
        {
            var t = new EnTask(id, behavior, Order);
            Tasks.Add(t);
            return t;
        }

        public EngineHost Create()
        {
            Host = new EngineHost(Settings, new EngineServices
            {
                Clock = Clock, Instance = Controller, Link = Link, Tasks = Tasks.Cast<ITask>().ToList(), NotifyTransport = Transport, Sleep = sleep,
                StartThread = false, StartRemote = Remote, RemoteOptions = RemoteOptions ?? new RemoteOptions { Enabled = false }, Version = "9.9.9"
            });
            return Host;
        }

        /// <summary>Runs engine passes until one runs no round (or the cap), returning how many rounds ran.</summary>
        public int Pump(int cap = 10)
        {
            int rounds = 0;
            for (int i = 0; i < cap; i++)
            {
                Host.Iterate();
                Host.Notifier.Flush();
                if (!Host.LastIterationRanRound) break;
                rounds++;
            }
            return rounds;
        }

        public void Advance(TimeSpan by) { Clock.Advance(by); }

        public void Dispose()
        {
            if (Host != null) Host.Dispose();
            Paths.UseRoot(oldData);
        }
    }

    static CommandResult EnExec(EnRig rig, string command, params object[] kv)
    {
        var args = new Dictionary<string, object>();
        for (int i = 0; i + 1 < kv.Length; i += 2) args[(string)kv[i]] = kv[i + 1];
        return rig.Host.Execute(command, args);
    }

    // ================================================================================================ closing the instance

    sealed class EnWindowOps : IWindowOps
    {
        public readonly List<PlayerProcess> Processes = new List<PlayerProcess>();
        public readonly HashSet<int> Exited = new HashSet<int>();
        public readonly List<string> Calls = new List<string>();
        public readonly Dictionary<int, List<TopLevelWindow>> Dialogs = new Dictionary<int, List<TopLevelWindow>>();
        public readonly HashSet<int> Shown = new HashSet<int>();
        public Frame DialogFrame;
        public bool ExitOnClick = true, ExitOnSoftKill, ExitOnForceKill = true, ShowDialogOnClose = true;

        public IList<PlayerProcess> FindPlayers(BlueStacksInstanceInfo instance)
        {
            // Like the real thing: only processes whose window title is the display name (or that we started) belong to the instance.
            return Processes.Where(p => !Exited.Contains(p.Pid) && p.Title == instance.DisplayName).ToList();
        }
        public bool RequestClose(int pid) { Calls.Add("close " + pid); if (ShowDialogOnClose && Dialogs.ContainsKey(pid)) Shown.Add(pid); return true; }
        public IList<TopLevelWindow> WindowsOf(int pid) { return Shown.Contains(pid) ? Dialogs[pid] : new List<TopLevelWindow>(); }
        public Frame CaptureClient(IntPtr window) { Calls.Add("capture"); return DialogFrame; }
        public bool PostClick(IntPtr window, int x, int y)
        {
            Calls.Add("click " + x + "," + y);
            if (ExitOnClick) foreach (int pid in Dialogs.Where(d => d.Value.Any(w => w.Handle == window)).Select(d => d.Key)) Exited.Add(pid);
            return true;
        }
        public bool HasExited(int pid) { return Exited.Contains(pid); }
        public bool Kill(int pid, bool force)
        {
            Calls.Add("kill " + pid + (force ? " /F" : ""));
            if ((force && ExitOnForceKill) || (!force && ExitOnSoftKill)) Exited.Add(pid);
            return true;
        }
    }

    static TopLevelWindow EnExitWindow(int pid, string title = ExitDialog.Title, int w = 390, int h = 379)
    {
        return new TopLevelWindow { Handle = (IntPtr)(1000 + pid), Pid = pid, Title = title, ClassName = "Qt672QWindowIcon", Width = w, Height = h, Visible = true };
    }

    static Frame EnPlainDialog()
    {
        var f = new Frame(390, 379);
        f.Fill(new Rect(0, 0, 390, 379), 44, 44, 82);
        f.Fill(new Rect(40, 316, 135, 30), 255, 255, 255);   // a white Cancel button
        return f;
    }

    [TestGroup("EngineClose")]
    static void EngineCloseTests()
    {
        // ---- the Close button is found by colour on the real capture of BlueStacks' exit dialog
        Frame real = Capture("90-bluestacks-exit-window.png");
        Check(real.Width == 390 && real.Height == 379, "The exit dialog capture is 390x379");
        int x, y;
        Check(ExitDialog.TryFindCloseButton(real, out x, out y) && Math.Abs(x - 271) <= 8 && Math.Abs(y - 331) <= 8, "The orange-red Close button is found on the real exit dialog at " + x + "," + y + " (expected about 271,331)");
        Check(!ExitDialog.TryFindCloseButton(EnPlainDialog(), out x, out y), "A dialog without the orange-red button gives no click point");
        var adsOnly = EnPlainDialog();
        adsOnly.Fill(new Rect(50, 110, 140, 40), 235, 87, 64);   // an orange-red blob in the ad rows, high up
        Check(!ExitDialog.TryFindCloseButton(adsOnly, out x, out y), "An orange-red blob in the ad area is never taken for the button");
        var speck = EnPlainDialog();
        speck.Fill(new Rect(280, 330, 6, 6), 235, 87, 64);
        Check(!ExitDialog.TryFindCloseButton(speck, out x, out y), "A speck of the right colour is not a button");
        var square = EnPlainDialog();
        square.Fill(new Rect(250, 300, 50, 50), 235, 87, 64);
        Check(!ExitDialog.TryFindCloseButton(square, out x, out y), "A small square of the right colour is not the wide Close button");
        Check(!ExitDialog.TryFindCloseButton(null, out x, out y) && !ExitDialog.TryFindCloseButton(new Frame(20, 20), out x, out y), "A missing or tiny capture gives no click point");

        // ---- which window counts as the exit dialog
        var own = new List<int> { 100 };
        Check(ExitDialog.Find(new[] { EnExitWindow(100) }, own, new[] { "The Tower", "Galaxy Defense" }) != null, "The exit dialog of our own player is accepted");
        Check(ExitDialog.Find(new[] { EnExitWindow(555) }, own, new string[0]) == null, "An exit dialog owned by another process is refused");
        Check(ExitDialog.Find(new[] { EnExitWindow(100, ExitDialog.Title + " - The Tower") }, own, new[] { "The Tower", "Galaxy Defense" }) == null, "A dialog whose title names another instance is refused");
        Check(ExitDialog.Find(new[] { EnExitWindow(100, "Something else") }, own, new string[0]) == null, "A window with another title is not the exit dialog");
        Check(ExitDialog.Find(new[] { EnExitWindow(100, w: 1200, h: 800) }, own, new string[0]) == null, "A window of the wrong size is not the exit dialog");
        var wrongClass = EnExitWindow(100); wrongClass.ClassName = "Chrome_WidgetWin_1";
        Check(ExitDialog.Find(new[] { wrongClass }, own, new string[0]) == null, "A window of another class is not the exit dialog");

        var forge = new BlueStacksInstanceInfo { Id = "Pie64_2", DisplayName = "Forge Masters" };
        var others = new[] { "The Tower", "Galaxy Defense" };
        Func<EnWindowOps> ops = () =>
        {
            var o = new EnWindowOps { DialogFrame = real };
            o.Processes.Add(new PlayerProcess { Pid = 100, Title = "Forge Masters" });
            o.Processes.Add(new PlayerProcess { Pid = 200, Title = "The Tower" });
            o.Processes.Add(new PlayerProcess { Pid = 300, Title = "Galaxy Defense" });
            o.Dialogs[100] = new List<TopLevelWindow> { EnExitWindow(100) };
            return o;
        };
        Func<EnWindowOps, CloseResult> run = o =>
        {
            var clock = new ManualClock(EnStart);
            return new InstanceCloser(o, clock, ms => clock.Advance(TimeSpan.FromMilliseconds(ms))).Close(forge, others, TimeSpan.FromSeconds(60));
        };

        // ---- the normal path: close, find the dialog, click Close by colour, exit
        {
            var o = ops();
            CloseResult r = run(o);
            Check(r.Closed && r.Method == "exit-dialog" && r.Clicks == 1, "The normal close ends through the exit dialog: " + r);
            Check(o.Calls[0] == "close 100", "The window close request comes first");
            Check(o.Calls.Count(c => c.StartsWith("click ")) == 1 && o.Calls.Any(c => c.StartsWith("click 27") || c.StartsWith("click 26")), "One posted click landed on the Close button (" + string.Join(" | ", o.Calls) + ")");
            Check(!o.Calls.Any(c => c.StartsWith("kill")), "Nothing was killed when the dialog worked");
            Check(!o.Calls.Any(c => c.Contains(" 200") || c.Contains(" 300")), "The other instances' players (The Tower, Galaxy Defense) were never touched");
        }
        // ---- a player that exits on the close request alone needs no dialog
        {
            var o = ops(); o.ShowDialogOnClose = false; o.Dialogs.Clear();
            var exitOnClose = o;
            CloseResult r = run(exitOnClose);   // nothing exits by itself here: it falls back to taskkill (below); this checks no click without a dialog
            Check(!o.Calls.Any(c => c.StartsWith("click")), "With no exit dialog there is nothing to click");
            Check(r.Closed && r.Method == "taskkill-force", "With no dialog and no exit, the force kill comes last: " + r);
        }
        // ---- a dialog that names another instance is never clicked; taskkill without /F first, /F only after 60 s
        {
            var o = ops();
            o.Dialogs[100] = new List<TopLevelWindow> { EnExitWindow(100, ExitDialog.Title + " - Galaxy Defense") };
            o.ExitOnSoftKill = false;
            CloseResult r = run(o);
            Check(!o.Calls.Any(c => c.StartsWith("click")), "A dialog that names another instance is never clicked");
            int soft = o.Calls.IndexOf("kill 100"), force = o.Calls.IndexOf("kill 100 /F");
            Check(soft >= 0 && force > soft, "taskkill without /F comes before /F: " + string.Join(" | ", o.Calls));
            Check(r.Closed && r.Method == "taskkill-force", "The instance is finally gone through the forced kill: " + r);
            Check(!o.Calls.Any(c => c.EndsWith(" 200") || c.EndsWith(" 300") || c.EndsWith("200 /F") || c.EndsWith("300 /F")), "Only our own player was killed");
        }
        // ---- the plain kill is enough when it works, and /F is not used
        {
            var o = ops();
            o.Dialogs.Clear(); o.ExitOnSoftKill = true;
            CloseResult r = run(o);
            Check(r.Closed && r.Method == "taskkill" && !o.Calls.Contains("kill 100 /F"), "A plain taskkill that works is not followed by /F: " + r);
        }
        // ---- never clicks without the colour match
        {
            var o = ops(); o.DialogFrame = EnPlainDialog();
            CloseResult r = run(o);
            Check(!o.Calls.Any(c => c.StartsWith("click")), "No orange-red button means no click, however often it looks");
            Check(o.Calls.Count(c => c == "capture") >= 2 && r.Method == "taskkill-force", "It keeps looking, then falls back to taskkill: " + r);
        }
        // ---- a failed capture (null) never clicks either
        {
            var o = ops(); o.DialogFrame = null;
            run(o);
            Check(!o.Calls.Any(c => c.StartsWith("click")), "A dialog that cannot be captured is not clicked");
        }
        // ---- already closed
        {
            var o = ops(); o.Exited.Add(100);
            CloseResult r = run(o);
            Check(r.Closed && r.Method == "already-closed" && o.Calls.Count == 0, "An instance that is not running is reported closed without touching anything");
        }
        // ---- the click is retried a limited number of times
        {
            var o = ops(); o.ExitOnClick = false; o.ExitOnSoftKill = true;
            CloseResult r = run(o);
            Check(o.Calls.Count(c => c.StartsWith("click")) <= InstanceCloser.MaxClicks && r.Closed, "A dialog that ignores the click is clicked at most " + InstanceCloser.MaxClicks + " times, then taskkill takes over: " + r);
        }
    }

    // ================================================================================================ scheduler

    static Scheduler EnScheduler(ManualClock clock, string name, params ITask[] tasks)
    {
        var s = new Scheduler(clock, new StateStore(Path.Combine(scratch, name + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json")));
        s.SetTasks(tasks);
        return s;
    }

    [TestGroup("EngineScheduler")]
    static void EngineSchedulerTests()
    {
        var clock = new ManualClock(EnStart);
        var settings = new AutomationSettings();
        var order = new List<string>();
        var tasks = new ITask[] { new EnTask("clan"), new EnTask("eggs"), new EnTask("custom"), new EnTask("research"), new EnTask("rewards") };
        var sched = EnScheduler(clock, "sched", tasks);
        settings.Clan.Enabled = true;

        Equal("rewards,research,eggs,clan,custom", string.Join(",", sched.Tasks.Select(t => t.Id)), "Tasks are kept in the round's priority order, unknown tasks last");
        Equal("rewards,research,eggs,clan,custom", string.Join(",", sched.DueTasks(clock.Now, settings, true, TimeSpan.Zero).Select(t => t.Id)), "Tasks that never ran are all due, in priority order");
        Check(!sched.DueTasks(clock.Now, settings, false, TimeSpan.Zero).Any(), "Without scheduled tasks nothing is due unless forced");

        // Done: next due as the task asked; at least a minute out
        string done = sched.Apply("eggs", TaskOutcome.Done("ok", clock.Now.AddHours(2)), clock.Now, settings, false);
        Check(done == null && sched.Peek("eggs").NextDue == clock.Now.AddHours(2) && sched.Peek("eggs").Failures == 0, "A finished task is due again when it said");
        sched.Apply("rewards", TaskOutcome.Done("ok", clock.Now.AddSeconds(5)), clock.Now, settings, false);
        Equal(clock.Now.AddSeconds(60), sched.Peek("rewards").NextDue.Value, "A task never reruns within a minute, even if it asks to");
        sched.Apply("research", TaskOutcome.Nothing("nothing"), clock.Now, settings, false);
        Equal(clock.Now.AddMinutes(30), sched.Peek("research").NextDue.Value, "A task with no deadline is rechecked after the configured interval");
        Check(!sched.DueTasks(clock.Now, settings, true, TimeSpan.Zero).Any(t => t.Id == "eggs" || t.Id == "research"), "Tasks that are not due do not run");
        Check(sched.DueTasks(clock.Now.AddHours(2), settings, true, TimeSpan.Zero).Any(t => t.Id == "eggs"), "A task becomes due at its time");
        Check(!sched.DueTasks(clock.Now.AddHours(2), settings, true, TimeSpan.FromSeconds(30)).Any(t => t.Id == "eggs"), "With the closed-instance slack, a task is due 30 s after its time");

        // Backoff ladder 5, 15, 30, 60, 60 and reset on success
        var now = clock.Now;
        int[] expected = { 5, 15, 30, 60, 60, 60 };
        for (int i = 0; i < expected.Length; i++)
        {
            sched.Apply("clan", TaskOutcome.Fail("nope"), now, settings, false);
            Equal(now.AddMinutes(expected[i]), sched.Peek("clan").NextDue.Value, "Failure " + (i + 1) + " backs off " + expected[i] + " minutes");
            now = now.AddMinutes(expected[i]);
        }
        sched.Apply("clan", TaskOutcome.Refused(null, "refused"), now, settings, false);
        Equal(now.AddMinutes(60), sched.Peek("clan").NextDue.Value, "A refusal backs off like a failure (capped at 60)");
        sched.Apply("clan", TaskOutcome.Done("fine"), now, settings, false);
        Check(sched.Peek("clan").Failures == 0, "A success resets the backoff");
        sched.Apply("clan", TaskOutcome.Fail("again"), now, settings, false);
        Equal(now.AddMinutes(5), sched.Peek("clan").NextDue.Value, "After a success the ladder starts at 5 minutes again");
        sched.Apply("custom", new TaskOutcome { Status = TaskStatus.Blocked, Summary = "blocked" }, now, settings, false);
        Equal(now.AddMinutes(5), sched.Peek("custom").NextDue.Value, "A blocked task backs off too");

        // Maintenance pushes the retry out to 30 minutes
        sched.Apply("custom", new TaskOutcome { Status = TaskStatus.Blocked, Blocker = Blocker.Maintenance }, now, settings, false);
        Check(sched.Peek("custom").NextDue.Value >= now.AddMinutes(30), "A maintenance blocker waits at least 30 minutes");

        // A run that was interrupted by a pause is not a failure
        sched.Apply("custom", TaskOutcome.Fail("cancelled"), now, settings, true);
        Check(sched.Peek("custom").LastOk == null, "An interrupted run records no result");

        // Attention parks the task
        string parkedText = sched.Apply("eggs", TaskOutcome.NeedsOwner("No eggs left"), now, settings, false);
        Equal("No eggs left", parkedText, "Attention returns the banner text");
        Check(sched.Peek("eggs").IsParked(now) && !sched.DueTasks(now.AddDays(3), settings, true, TimeSpan.Zero).Any(t => t.Id == "eggs"), "An attention task stays parked for days");
        Check(sched.AttentionTexts(now).Any(t => t.Contains("No eggs left")), "The banner lists the parked task");
        Check(sched.Unpark(null, now) >= 1 && !sched.Peek("eggs").IsParked(now), "Resume clears the park");
        Check(sched.DueTasks(now, settings, true, TimeSpan.Zero).Any(t => t.Id == "eggs"), "...and the task is due again at once");
        sched.Apply("eggs", TaskOutcome.NeedsOwner("Wait for it", now.AddHours(1)), now, settings, false);
        Check(sched.Peek("eggs").IsParked(now.AddMinutes(30)) && !sched.Peek("eggs").IsParked(now.AddHours(1)), "A park with a next-due time lifts by itself then");
        Check(sched.DueTasks(now.AddHours(1), settings, true, TimeSpan.Zero).Any(t => t.Id == "eggs"), "...and the task runs then");

        // Disabled tasks never run, forced or not
        settings.Eggs.Enabled = false;
        sched.RunNow("eggs", now);
        Check(!sched.DueTasks(now.AddDays(1), settings, true, TimeSpan.Zero).Any(t => t.Id == "eggs"), "A disabled task never runs, even when forced");
        Check(!sched.AnyForced(), "...and a force that cannot be honoured is dropped, so it cannot keep the engine from closing the instance");
        settings.Eggs.Enabled = true;

        // Run now
        var s2 = EnScheduler(clock, "sched2", new EnTask("eggs"), new EnTask("research"));
        s2.Apply("eggs", TaskOutcome.Done("x", clock.Now.AddHours(5)), clock.Now, settings, false);
        s2.Apply("research", TaskOutcome.Done("x", clock.Now.AddHours(5)), clock.Now, settings, false);
        Check(s2.RunNow("eggs", clock.Now) && s2.AnyForced(), "Run now forces a task due");
        Equal("eggs", string.Join(",", s2.DueTasks(clock.Now, settings, false, TimeSpan.Zero).Select(t => t.Id)), "Only the forced task is due when scheduled tasks are off");
        s2.Apply("eggs", TaskOutcome.Done("x", clock.Now.AddHours(5)), clock.Now, settings, false);
        Check(!s2.AnyForced(), "Running clears the force");

        // Next deadline, daily reset
        var s3 = EnScheduler(clock, "sched3", new EnTask("eggs"), new EnTask("dungeons"));
        settings.Dungeons.Enabled = true;
        s3.Apply("eggs", TaskOutcome.Done("x", clock.Now.AddHours(3)), clock.Now, settings, false);
        s3.Apply("dungeons", TaskOutcome.Done("x", clock.Now.AddDays(1)), clock.Now, settings, false);
        Equal(clock.Now.AddHours(3), s3.NextDeadline(clock.Now, settings).Value, "The next deadline is the earliest task time");
        s3.Apply("eggs", TaskOutcome.Done("x", clock.Now.AddDays(3)), clock.Now, settings, false);
        Equal(new DateTime(2026, 11, 6, 0, 0, 0, DateTimeKind.Utc), s3.NextDeadline(clock.Now, settings).Value, "With dungeons on, the next 00:00 UTC reset is a deadline");
        Check(!s3.ApplyDailyReset(clock.Now), "The first reset check only remembers today");
        Check(!s3.ApplyDailyReset(clock.Now.AddHours(3)), "No reset within the same UTC day");
        var after = new DateTime(2026, 11, 6, 0, 0, 5, DateTimeKind.Utc);
        Check(s3.ApplyDailyReset(after), "Crossing 00:00 UTC is a daily reset");
        Check(!s3.DueTasks(after, settings, true, TimeSpan.Zero).Any(t => t.Id == "dungeons"), "Five seconds after the reset dungeons are not due yet: the game needs its grace period to refill the keys");
        DateTime afterGrace = after.Add(BattleSupport.ResetGrace);
        Check(s3.DueTasks(afterGrace, settings, true, TimeSpan.Zero).Any(t => t.Id == "dungeons") && !s3.DueTasks(afterGrace, settings, true, TimeSpan.Zero).Any(t => t.Id == "eggs"), "After the grace period the reset makes dungeons due, and only the reset tasks");
        Check(!s3.ApplyDailyReset(after.AddMinutes(1)), "A reset is applied once");

        // Persistence across a restart
        string path = Path.Combine(scratch, "sched-persist-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
        var store = new StateStore(path);
        var p1 = new Scheduler(clock, store);
        p1.SetTasks(new ITask[] { new EnTask("eggs"), new EnTask("research"), new EnTask("clan") });
        p1.Apply("eggs", TaskOutcome.Done("hatched one", clock.Now.AddHours(2)), clock.Now, settings, false);
        p1.Apply("research", TaskOutcome.Fail("could not read"), clock.Now, settings, false);
        p1.Apply("clan", TaskOutcome.NeedsOwner("Not in a clan"), clock.Now, settings, false);
        p1.Persist();
        var p2 = new Scheduler(clock, new StateStore(path));
        p2.SetTasks(new ITask[] { new EnTask("eggs"), new EnTask("research"), new EnTask("clan") });
        Equal(clock.Now.AddHours(2), p2.Peek("eggs").NextDue.Value, "A saved deadline is restored (state.json Deadlines)");
        Check(p2.Peek("research").Failures == 1 && p2.Peek("research").NextDue == clock.Now.AddMinutes(5), "The backoff survives a restart");
        Check(p2.Peek("clan").IsParked(clock.Now) && p2.Peek("clan").ParkReason == "Not in a clan", "A parked task stays parked after a restart");
        Check(p2.Peek("eggs").LastSummary == "hatched one" && p2.Peek("eggs").LastOk == true, "The last result is restored");
        Check(new StateStore(path).GetDeadline("task.eggs") == clock.Now.AddHours(2), "The next due time lives in state.json under task.<id>");
    }

    // ================================================================================================ notifier

    [TestGroup("EngineNotifier")]
    static void EngineNotifierTests()
    {
        var clock = new ManualClock(EnStart);
        var transport = new EnTransport();
        var options = new NotifyOptions { NtfyTopic = "my topic", DiscordWebhook = "" };
        var n = new Notifier(() => options, transport, clock, false);

        Check(n.Notify(NotifyKinds.Attention, "Needs you", "Eggs: no eggs left", 4, "warning"), "A switched-on kind is queued");
        n.Flush();
        Equal(1, transport.Posts.Count, "One ntfy post");
        var p = transport.Posts[0];
        Equal("https://ntfy.sh/my%20topic", p.Url, "ntfy posts to {server}/{topic} (topic escaped)");
        Equal("Needs you", p.Headers["Title"], "ntfy Title header");
        Equal("4", p.Headers["Priority"], "ntfy Priority header");
        Equal("warning", p.Headers["Tags"], "ntfy Tags header");
        Equal("Eggs: no eggs left", p.Body, "ntfy body is the text");
        Check(p.ContentType.StartsWith("text/plain"), "ntfy sends plain text");

        // a self-hosted server and a header with unicode
        options.NtfyServer = "https://ntfy.example.org/";
        n.Notify(NotifyKinds.GemRisk, "Refus\u00e9 \u2014 gem\r\nrisk", "x", 9);
        n.Flush();
        Equal("https://ntfy.example.org/my%20topic", transport.Posts[1].Url, "A self-hosted server works and a trailing slash is ignored");
        Check(transport.Posts[1].Headers["Title"].All(c => c >= 32 && c < 127), "Non-ASCII and line breaks never reach a header: '" + transport.Posts[1].Headers["Title"] + "'");
        Equal("5", transport.Posts[1].Headers["Priority"], "Priority is clamped to 1..5");

        // kinds that are switched off, no topic
        Check(!n.Notify(NotifyKinds.RoundDone, "Round done", "x"), "A kind that is off is not queued");
        options.OnRoundDone = true;
        Check(n.Notify(NotifyKinds.RoundDone, "Round done", "x"), "...until it is switched on");
        n.Flush();
        options.NtfyTopic = "";
        Check(!n.WouldSend(NotifyKinds.Attention), "Without a topic or webhook nothing is sent");
        options.NtfyTopic = "t";

        // Discord
        options.NtfyTopic = ""; options.DiscordWebhook = "https://discord.com/api/webhooks/123456789/SECRETtokenSECRET";
        int before = transport.Posts.Count;
        n.Notify(NotifyKinds.DailyReset, "Daily reset", "keys back", 2);   // OnDailyReset is off by default
        options.OnDailyReset = true;
        n.Notify(NotifyKinds.DailyReset, "Daily reset", "keys back", 2);
        n.Flush();
        Equal(before + 1, transport.Posts.Count, "Discord gets one post");
        var d = transport.Posts.Last();
        Equal(options.DiscordWebhook, d.Url, "Discord posts to the webhook URL");
        Check(d.ContentType == "application/json", "Discord gets JSON");
        var body = Json.Deserialize<Dictionary<string, object>>(d.Body);
        Check(((string)body["content"]).Contains("Daily reset") && ((string)body["content"]).Contains("keys back"), "The Discord content carries title and text");
        Check(body.ContainsKey("allowed_mentions"), "Discord mentions are switched off so a clan member's name cannot ping anyone");
        string longText = Notifier.DiscordBody("T", new string('x', 5000));
        Check(((string)Json.Deserialize<Dictionary<string, object>>(longText)["content"]).Length <= 2000, "Long text is cut to Discord's 2000-character limit");

        // rate limit and dedupe
        var clock2 = new ManualClock(EnStart);
        var t2 = new EnTransport();
        var o2 = new NotifyOptions { NtfyTopic = "t" };
        var limited = new Notifier(() => o2, t2, clock2, false);
        int accepted = 0;
        for (int i = 0; i < 10; i++) if (limited.Notify(NotifyKinds.Attention, "Message " + i, "x")) accepted++;
        limited.Flush();
        Equal(Notifier.MaxPerWindow, accepted, "At most " + Notifier.MaxPerWindow + " messages per minute are accepted");
        Equal(10 - Notifier.MaxPerWindow, limited.Dropped, "The rest are counted as dropped");
        Equal(Notifier.MaxPerWindow, t2.Posts.Count, "Only the accepted ones reach the transport");
        clock2.Advance(TimeSpan.FromMinutes(1));
        Check(limited.Notify(NotifyKinds.Attention, "Later", "x"), "After the window passes, messages flow again");
        Check(!limited.Notify(NotifyKinds.Attention, "Later", "x"), "The same message is not repeated within ten minutes");
        clock2.Advance(TimeSpan.FromMinutes(11));
        Check(limited.Notify(NotifyKinds.Attention, "Later", "x"), "...but is allowed after that");
        limited.Flush();

        // a failing transport never throws and never logs the webhook
        var logged = new List<string>();
        Action<LogEntry> sink = e => { lock (logged) logged.Add(e.Message); };
        Log.Written += sink;
        try
        {
            var bad = new EnTransport { Fail = true, FailMessage = "The remote server returned an error for https://discord.com/api/webhooks/123456789/SECRETtokenSECRET" };
            var o3 = new NotifyOptions { DiscordWebhook = "https://discord.com/api/webhooks/123456789/SECRETtokenSECRET", NtfyTopic = "t" };
            var failing = new Notifier(() => o3, bad, new ManualClock(EnStart), false);
            failing.Notify(NotifyKinds.Attention, "Hello", "x");
            failing.Flush();
            Equal(2, failing.Failed, "Both channels failed without throwing");
            Check(logged.Any(m => m.Contains("Discord notification failed")), "The failure is logged");
            Check(!logged.Any(m => m.Contains("SECRETtoken") || m.Contains("123456789")), "The webhook (a secret) never appears in the log");
        }
        finally { Log.Written -= sink; }

        // worker thread: delivers in the background
        var t4 = new EnTransport();
        var o4 = new NotifyOptions { NtfyTopic = "t" };
        using (var threaded = new Notifier(() => o4, t4, null, true))
        {
            threaded.Notify(NotifyKinds.Attention, "Background", "x");
            for (int i = 0; i < 100 && t4.Posts.Count == 0; i++) Thread.Sleep(50);
            Check(t4.Posts.Count == 1, "The background worker delivers the queue");
        }
    }

    // ================================================================================================ knowledge and history

    static void EnFillKnowledge(Knowledge k)
    {
        DateTime t = new DateTime(2026, 11, 5, 11, 30, 0, DateTimeKind.Utc);
        k.Eggs = new EggStatus { ObservedUtc = t, Left = new EggSlotState { State = "hatching", ReadyUtc = t.AddHours(2), Label = "2h 21m" }, Right = new EggSlotState { State = "ready", Label = "Ready!" }, NoEggs = false, HatchedToday = 3 };
        k.Research = new ResearchStatus { ObservedUtc = t, Active = true, Tree = "forge", Node = "Belt Level Up III", DoneUtc = t.AddHours(17), Plan = "Sweep 2/5: Belt Level Up III", Note = "ok", TreePercent = new Dictionary<string, double> { { "forge", 50.9 }, { "power", 28.4 } } };
        var own = new StatCard { Name = "Corvo58", Power = 339e6, ForgeLevel = 19, TotalDamage = 14.2e6, TotalHealth = 83.5e6, Skills = 3, Pets = 2, Mount = true, Weapon = WeaponKind.Ranged, CapturedUtc = t, Source = "own", Complete = true,
            Fairy = new FairyEffect { Name = "Tira", Level = 9, GainStat = "Damage", GainPerStep = 9.5, PerStat = "Health", StepSize = 10, ShownBonus = 47.5, RawText = "Gain +9.5% Damage" } };
        own.Stats["Critical Damage"] = 278; own.Stats["Double Chance"] = 31.5; own.Stats["Health Regen"] = 12;
        k.OwnCard = own;
        var opp = new StatCard { Name = "Valkyrie", Power = 301e6, TotalDamage = 10e6, TotalHealth = 60e6, Weapon = WeaponKind.Melee, CapturedUtc = t, Source = "opponent" };
        opp.Stats["Attack Speed"] = 40;
        k.Pvp = new PvpScan
        {
            ScannedUtc = t, Own = own, Tickets = 4, Rank = 12, Note = "five opponents",
            Candidates = new List<PvpCandidate>
            {
                new PvpCandidate { Row = 0, Card = opp, Stars = 3, WinProbability = 0.62, WinLow = 0.5, WinHigh = 0.71, ExpectedStars = 1.86, Recommended = true,
                    Odds = new OddsResult { Valid = true, Fights = 1000, WinProbability = 0.62, DrawProbability = 0.01, LossProbability = 0.37, MedianSeconds = 12.5, WinLow = 0.5, WinHigh = 0.71, LowDriver = "windup 0.9", Warnings = new List<string> { "w" } } }
            }
        };
        var item = new ItemCard { Name = "Plasma Blade", Age = "Multiverse", Level = 61, PrimaryStat = "Damage", PrimaryValue = 1.22e6, Weapon = WeaponKind.Ranged, GameArrow = 1, IsNew = true };
        item.Stats["Critical Damage"] = 17.4;
        var equipped = new ItemCard { Name = "Old Blade", PrimaryStat = "Damage", PrimaryValue = 0.9e6 };
        equipped.Stats["Attack Speed"] = 12;
        var hypo = own.Clone(); hypo.Source = "hypothetical";
        k.Gear = new GearCompare
        {
            CapturedUtc = t, Equipped = equipped, New = item, Verdict = "mixed", Decision = "left for the owner", Passive = true,
            Delta = new ItemDeltaResult { Hypothetical = hypo, DpsChangePercent = 4.6, SurvivabilityChangePercent = -1.8, Verdict = ItemVerdict.Mixed, WinProbabilityBefore = 0.5, WinProbabilityAfter = 0.52, Explanation = "estimate", Warnings = new List<string> { "careful" } }
        };
        k.Clan = new ClanSnapshot
        {
            ScannedUtc = t, ClanName = "Anvil Crew", Note = "n",
            Members = new List<ClanMember>
            {
                new ClanMember { Name = "Valk", Role = "Commander", Power = 301e6, LastActiveText = "2h ago", LastSeenUtc = t.AddHours(-2) },
                new ClanMember { Name = "Ghost", Role = "Member", Power = 90e6, LastActiveText = "9d ago", LastSeenUtc = t.AddDays(-9) },
                new ClanMember { Name = "Mystery", Role = "Member", Power = 1e6, LastActiveText = "?", LastSeenUtc = null }
            }
        };
        k.Dungeons = new DungeonStatus { ObservedUtc = t, Keys = new Dictionary<string, int> { { "hammerThief", 2 }, { "ghostTown", 0 } }, Stage = new Dictionary<string, string> { { "hammerThief", "18-9" } }, FailedToday = new Dictionary<string, int> { { "hammerThief", 1 } }, Note = "ok" };
        k.Calibration = new ScrollCalibration { Scale = 1.04, Ratios = new List<double> { 1.0, 1.04, 1.08 } };
        var map = new TreeMap { Tree = "forge", MaxOffset = 12400, SurveyedUtc = t, CalibrationScale = 1.04 };
        map.Nodes.Add(new TreeNode { Id = "forge:0:1", Row = 0, Col = 1, X = 540, Y = 284, Level = 3, Max = 5, Name = "Belt Level Up I", SeenUtc = t });
        map.Nodes.Add(new TreeNode { Id = "forge:1:0", Row = 1, Col = 0, X = 340, Y = 490, Level = -1, Max = 0, Locked = true, LockNote = "Another technology is already being researched!" });
        k.SetTreeMap("forge", map);
    }

    [TestGroup("EngineKnowledge")]
    static void EngineKnowledgeTests()
    {
        string path = Path.Combine(scratch, "knowledge-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
        var store = new KnowledgeStore(path);
        var original = new Knowledge();
        EnFillKnowledge(original);
        Check(store.Save(original) && File.Exists(path), "Knowledge saves to a file");

        var loaded = new Knowledge();
        Check(store.Load(loaded) && store.Warnings.Count == 0, "...and loads again without warnings");
        Equal(Json.Serialize(original.Eggs), Json.Serialize(loaded.Eggs), "Eggs round-trip");
        Equal(Json.Serialize(original.Research), Json.Serialize(loaded.Research), "Research round-trips (with the percent dictionary)");
        Equal(Json.Serialize(original.OwnCard), Json.Serialize(loaded.OwnCard), "The own StatCard round-trips (stats, fairy, dates)");
        Equal(Json.Serialize(original.Pvp), Json.Serialize(loaded.Pvp), "A PvP scan round-trips, OddsResult included");
        Equal(Json.Serialize(original.Gear), Json.Serialize(loaded.Gear), "A gear comparison round-trips, ItemDeltaResult included");
        Equal(Json.Serialize(original.Clan), Json.Serialize(loaded.Clan), "A clan snapshot round-trips");
        Equal(Json.Serialize(original.Dungeons), Json.Serialize(loaded.Dungeons), "Dungeon status round-trips");
        Equal(Json.Serialize(original.Calibration), Json.Serialize(loaded.Calibration), "The scroll calibration round-trips");
        Equal(original.GetTreeMap("forge").ToJson(), loaded.GetTreeMap("forge").ToJson(), "A tree map round-trips through its own JSON");
        Check(Math.Abs(loaded.Pvp.Candidates[0].Odds.WinProbability - 0.62) < 1e-12 && loaded.Pvp.Candidates[0].Recommended, "Nested values are exact");
        Check(loaded.OwnCard.Stat("critical damage") == 278 && loaded.OwnCard.CapturedUtc == original.OwnCard.CapturedUtc && loaded.OwnCard.CapturedUtc.Kind == DateTimeKind.Utc, "A loaded card looks stats up case-insensitively and keeps its UTC time");
        Check(loaded.Pvp.Candidates[0].Card.Stat("attack speed") == 40 && loaded.Gear.New.Stats.ContainsKey("critical damage"), "Cards nested in scans and gear are repaired the same way");
        Check(loaded.Clan.Members[2].LastSeenUtc == null && loaded.Clan.Members[1].LastSeenUtc == original.Clan.Members[1].LastSeenUtc, "Nullable dates round-trip");

        // saving twice keeps a previous copy; an unreadable file is an empty knowledge object plus a warning, never an exception
        store.Save(original);
        Check(File.Exists(AtomicFile.PreviousPath(path)), "The previous copy is kept");
        File.WriteAllText(path, "{ not json at all");
        var fromPrevious = new Knowledge();
        Check(store.Load(fromPrevious) && fromPrevious.Eggs != null && store.Warnings.Any(w => w.Contains("previous")), "A corrupt file falls back to the previous copy with a warning");
        File.WriteAllText(AtomicFile.PreviousPath(path), "garbage");
        var empty = new Knowledge();
        bool threw = false, ok = true;
        try { ok = store.Load(empty); } catch (Exception) { threw = true; }
        Check(!threw && !ok && empty.Eggs == null && empty.OwnCard == null && store.Warnings.Count > 0, "Corrupt file and previous copy: empty knowledge and a warning, no exception");
        Check(Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + ".corrupt-*").Length >= 1, "The damaged file is kept for diagnosis");
        Check(!new KnowledgeStore(Path.Combine(scratch, "does-not-exist.json")).Load(new Knowledge()), "A missing file is simply nothing to load");

        // one bad section only loses itself
        store.Save(original);
        string text = File.ReadAllText(path);
        var parts = KnowledgeStore.SplitTopLevel(text);
        Check(parts != null && parts.ContainsKey("clan") && parts.ContainsKey("treeMaps"), "The file has one section per part");
        File.WriteAllText(path, text.Replace(parts["clan"], "{ \"Members\": 12 }"));
        var partial = new Knowledge();
        Check(store.Load(partial) && partial.Clan == null && partial.Eggs != null && partial.OwnCard != null && partial.GetTreeMap("forge") != null && store.Warnings.Any(w => w.Contains("clan")),
            "A bad clan section is dropped with a warning; everything else loads");

        // NaN and infinity must not make the file unreadable
        var nan = new Knowledge();
        nan.OwnCard = new StatCard { Name = "N", Power = double.NaN, TotalDamage = double.PositiveInfinity };
        nan.Eggs = new EggStatus { HatchedToday = 2 };
        store.Save(nan);
        var nanBack = new Knowledge();
        Check(store.Load(nanBack) && nanBack.Eggs != null && nanBack.Eggs.HatchedToday == 2 && nanBack.OwnCard != null && nanBack.OwnCard.Name == "N", "A NaN or infinite number is written as 0 and the file still loads");

        // the splitter
        var split = KnowledgeStore.SplitTopLevel("{\"a\": {\"b\": [1, 2, {\"c\": \"}\"}]}, \"d\": \"x,y\", \"e\": null}");
        Check(split != null && split.Count == 3 && split["d"] == "\"x,y\"" && split["e"] == "null" && split["a"].StartsWith("{\"b\"") , "The top-level splitter respects nesting and strings");
        Check(KnowledgeStore.SplitTopLevel("[1,2]") == null && KnowledgeStore.SplitTopLevel("{\"a\": ") == null && KnowledgeStore.SplitTopLevel(null) == null, "The splitter rejects what is not an object");
    }

    sealed class EnRecord { public int N { get; set; } public string Text { get; set; } public DateTime At { get; set; } }

    [TestGroup("EngineHistory")]
    static void EngineHistoryTests()
    {
        string root = Path.Combine(scratch, "history-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        var h = new FileHistory(root);
        for (int i = 0; i < 12; i++) h.Append("pvp-fights", new EnRecord { N = i, Text = "fight " + i, At = EnStart.AddMinutes(i) });
        IList<EnRecord> last = h.Read<EnRecord>("pvp-fights", 5);
        Check(last.Count == 5 && last[0].N == 7 && last[4].N == 11, "Read returns the newest records, oldest first");
        Check(h.Read<EnRecord>("pvp-fights", 100).Count == 12 && last[4].At == EnStart.AddMinutes(11), "...and every record with its date");
        Check(File.Exists(Path.Combine(root, "pvp-fights.jsonl")), "Records are one JSON line each in <name>.jsonl");
        Check(File.ReadAllLines(Path.Combine(root, "pvp-fights.jsonl")).Length == 12, "One line per record");
        Check(h.Read<EnRecord>("nothing-here", 5).Count == 0 && h.Read<EnRecord>("pvp-fights", 0).Count == 0, "A missing file or max 0 reads nothing");

        h.Append("clan/2026-11", new EnRecord { N = 1 });
        Check(File.Exists(Path.Combine(root, "clan", "2026-11.jsonl")) && h.Read<EnRecord>("clan/2026-11", 3).Count == 1, "A name may carry a sub-folder");

        // names cannot escape the history folder
        foreach (string evil in new[] { "..\\..\\evil", "../../evil", "C:\\Windows\\evil", "a/../../b", "..", "", null })
        {
            string p = Path.GetFullPath(h.PathFor(evil));
            Check(p.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && p.EndsWith(".jsonl"), "The name '" + evil + "' stays under the history folder: " + p.Substring(Math.Min(p.Length, Path.GetFullPath(root).Length)));
        }
        h.Append("bad name?*", new EnRecord { N = 5 });
        Check(h.Read<EnRecord>("bad name?*", 1).Count == 1, "Odd characters in a name are replaced, not rejected");

        // a corrupt line is skipped
        File.AppendAllText(Path.Combine(root, "pvp-fights.jsonl"), "this is not json\n");
        h.Append("pvp-fights", new EnRecord { N = 99 });
        IList<EnRecord> tail = h.Read<EnRecord>("pvp-fights", 3);
        Check(tail.Count == 3 && tail[2].N == 99 && tail[1].N == 11, "A damaged line is skipped");

        // rotation keeps the size bounded and reading spans the rotated file
        var big = new FileHistory(Path.Combine(root, "big"));
        string chunk = new string('x', 1000);
        int total = (int)(FileHistory.MaxBytes / 1000) + 300;
        for (int i = 0; i < total; i++) big.Append("log", new EnRecord { N = i, Text = chunk });
        string current = Path.Combine(root, "big", "log.jsonl"), rotated = Path.Combine(root, "big", "log.1.jsonl");
        Check(File.Exists(rotated) && new FileInfo(current).Length < FileHistory.MaxBytes, "A full history file is rotated to .1.jsonl and the current one stays small");
        IList<EnRecord> span = big.Read<EnRecord>("log", total);
        Check(span.Count > 300 && span.Last().N == total - 1, "Reading spans the rotated file and ends with the newest record");
        IList<EnRecord> few = big.Read<EnRecord>("log", 10);
        Check(few.Count == 10 && few[9].N == total - 1 && few[0].N == total - 10, "The newest ten come in order");

        // never throws
        string brokenRoot = scratch + "\\history-nul-" + (char)0;   // Path.Combine would reject the NUL itself
        Check(new FileHistory(brokenRoot).Read<EnRecord>("x", 1).Count == 0, "A broken root reads nothing instead of throwing");
        new FileHistory(brokenRoot).Append("x", new EnRecord());
        Check(true, "A broken root does not throw on append either");
    }

    // ================================================================================================ the host: rounds and scheduling

    static int EnCount(EnRig rig, string id) { return rig.Tasks.First(t => t.Id == id).Runs.Count; }
    static TaskSlot EnSlot(EnRig rig, string id) { return rig.Host.Scheduler.Peek(id); }
    static string EnTime(DateTime utc) { return utc.ToString("HH:mm:ss"); }

    [TestGroup("EngineHostRound")]
    static void EngineHostRoundTests()
    {
        // ---- creating the host is inert; a host with nothing set up never errors
        using (var rig = new EnRig(open: false))
        {
            rig.Add("eggs");
            rig.Controller.Configured = false;
            rig.Settings.InstanceId = "";
            var host = rig.Create();
            Check(rig.Controller.Calls.Count == 0 && rig.Device.Inputs.Count == 0 && rig.Device.Captures == 0 && rig.Link.ConnectCalls == 0, "Creating the host sends no input, takes no screenshot and opens nothing");
            RemoteStatus s = host.GetStatus();
            Check(s.State == "attention" && s.StateText == "Setup needed" && s.Attention != null && s.Attention.Contains("Choose") && !s.Running && s.InstanceOpen == null, "With no instance chosen the host reports 'setup needed' (" + s.State + ", " + s.Attention + ")");
            CommandResult start = EnExec(rig, "start");
            Check(!start.Ok && start.Message.Contains("Choose"), "Start explains what is missing instead of failing: " + start.Message);
            rig.Pump();
            host.Iterate();
            Check(rig.Controller.Calls.Count == 0 && rig.Device.Captures == 0 && EnCount(rig, "eggs") == 0, "Without an instance nothing runs and nothing is touched");
            Check(host.GetStatus().State != "error" && !host.ManualTap(10, 10).Ok, "Setup-needed is never an error, and a tap is refused");
            Check(host.CheckConnection().Ok && host.ListInstances() != null, "Connection check and instance list work in setup mode");
        }

        // ---- Start: open the instance, bring the game up, run the due tasks in priority order
        using (var rig = new EnRig(open: false))
        {
            rig.Settings.Automation.Clan.Enabled = true;
            rig.Add("clan"); rig.Add("eggs", c => TaskOutcome.Done("started an egg", c.Clock.UtcNow.AddHours(2))); rig.Add("rewards");
            rig.Add("research", c => TaskOutcome.Done("started Belt Level Up III", c.Clock.UtcNow.AddHours(17)));
            // a slow start: adb refuses twice, Android is not ready twice, then the launcher shows before the game
            rig.Controller.OnOpen = () => { rig.Link.ConnectFailures = 2; rig.Link.BootFailures = 2; rig.Device.SetFrame(new Frame(1920, 1080)); };
            rig.Device.OnInput = line => { if (line == "launch") rig.Device.SetFrame(Capture("02-home.png")); };
            var host = rig.Create();
            Check(!host.GetStatus().Running && host.GetStatus().State == "stopped", "A new host is stopped");
            Check(EnExec(rig, "start").Ok, "Start is accepted");
            Check(host.GetStatus().Running && host.GetStatus().NextRoundMs.HasValue, "The status shows it running with a round pending");
            DateTime before = rig.Clock.Now;
            Equal(1, rig.Pump(), "One round runs");
            Equal("rewards,research,eggs,clan", string.Join(",", rig.Order), "Tasks run in the round's priority order");
            Check(rig.Controller.Calls.SequenceEqual(new[] { "open" }), "The closed instance was opened once: " + string.Join(",", rig.Controller.Calls));
            Check(rig.Link.ConnectCalls >= 3 && rig.Device.Inputs.Contains("launch"), "It waited for adb and Android and launched the game from the launcher (" + rig.Link.ConnectCalls + " connects)");
            Check((rig.Clock.Now - before).TotalSeconds >= 6, "The waits advanced the clock instead of busy-looping");
            Check(rig.Device.Taps().Count == 0, "A round that only reads sends no taps");
            RemoteStatus s = host.GetStatus();
            Check(s.State == "idle" && s.Running && s.InstanceOpen == true && s.InstanceName == "Forge Masters" && s.Version == "9.9.9", "After the round the host is idle and the instance open (" + s.State + ")");
            RemoteTask egg = s.Tasks.First(t => t.Id == "eggs");
            Check(egg.Enabled && egg.LastOk == true && egg.LastResult == "started an egg" && egg.NextDueMs.HasValue && egg.LastRunMs.HasValue, "The task rows carry result, last run and next due");
            Check(s.Tasks.Select(t => t.Id).SequenceEqual(new[] { "rewards", "research", "eggs", "clan" }), "The rows follow priority order");
            Equal(0, rig.Pump(), "Nothing else is due, so no second round");

            // the context a task gets
            TaskContext ctx = rig.Tasks.First(t => t.Id == "eggs").LastContext;
            Check(ReferenceEquals(ctx.Input, rig.Link.Input) && ReferenceEquals(ctx.Nav, rig.Link.Nav) && ReferenceEquals(ctx.Knowledge, host.Knowledge) && ctx.History != null && ctx.Log != null && ctx.Sleep != null, "The task context carries SafeInput, the navigator, knowledge, history, log and sleep");
            Check(ctx.DataFolder == Path.Combine(Paths.Data, "tasks") && !ReferenceEquals(ctx.Settings, host.GetSettings().Automation) && ctx.Clock == rig.Clock, "The context has the task data folder, its own settings copy and the engine clock");
            Check(ctx.Cancel.CanBeCanceled, "The context has a real cancel token");
            DateTime eggDue = EnSlot(rig, "eggs").NextDue.Value;

            // deadlines are saved and restored by a new host
            rig.Host.Dispose();
            Check(new StateStore().GetDeadline("task.eggs") == eggDue && new StateStore().GetDeadline("task.research").HasValue, "The deadlines are in state.json");
            var again = rig.Create();
            Check(rig.Controller.Calls.Count == 1 && rig.Device.Inputs.Count == 1, "Restarting the host opens nothing and taps nothing");
            Equal(eggDue, EnSlot(rig, "eggs").NextDue.Value, "A restarted host knows when the eggs are due");
            Check(!again.GetStatus().Running && EnSlot(rig, "research").NextDue.Value > rig.Clock.Now.AddHours(16), "...and stays stopped until Start");
        }

        // ---- the schedule: nothing runs before its time; a task that says nothing is rechecked
        using (var rig = new EnRig())
        {
            rig.Add("eggs", c => TaskOutcome.Nothing("eggs are hatching", c.Clock.UtcNow.AddHours(1)));
            rig.Add("research");
            var host = rig.Create();
            EnExec(rig, "start");
            Equal(1, rig.Pump(), "First round");
            Check(EnCount(rig, "eggs") == 1 && EnCount(rig, "research") == 1, "Each task ran once");
            rig.Advance(TimeSpan.FromMinutes(20));
            Equal(0, rig.Pump(), "20 minutes later nothing is due");
            rig.Advance(TimeSpan.FromMinutes(11));
            Equal(1, rig.Pump(), "After the recheck interval (30 min) the task with no deadline runs again");
            Check(EnCount(rig, "research") == 2 && EnCount(rig, "eggs") == 1, "...and only that one: the eggs said they would be ready in an hour");
            rig.Advance(TimeSpan.FromMinutes(30));
            Equal(1, rig.Pump(), "At the egg deadline the eggs run");
            Check(EnCount(rig, "eggs") == 2, "Eggs ran at their deadline");
        }

        // ---- backoff and recovery
        using (var rig = new EnRig())
        {
            int calls = 0;
            rig.Add("eggs", c => ++calls <= 5 ? TaskOutcome.Fail("could not read the pets page") : TaskOutcome.Done("hatched", c.Clock.UtcNow.AddHours(1)));
            var host = rig.Create();
            EnExec(rig, "start");
            int[] ladder = { 5, 15, 30, 60, 60 };
            for (int i = 0; i < ladder.Length; i++)
            {
                Equal(1, rig.Pump(), "Failed run " + (i + 1));
                TaskSlot slot = EnSlot(rig, "eggs");
                Check(slot.Failures == i + 1 && slot.NextDue.Value - rig.Clock.Now >= TimeSpan.FromMinutes(ladder[i]) - TimeSpan.FromSeconds(60) && slot.NextDue.Value - rig.Clock.Now <= TimeSpan.FromMinutes(ladder[i]), "Failure " + (i + 1) + " retries in " + ladder[i] + " minutes (" + (slot.NextDue.Value - rig.Clock.Now).TotalMinutes.ToString("0.0") + ")");
                rig.Advance(TimeSpan.FromMinutes(ladder[i] - 1));
                Equal(0, rig.Pump(), "Not retried a minute early");
                rig.Advance(TimeSpan.FromMinutes(1.2));
            }
            Equal(1, rig.Pump(), "The sixth run succeeds");
            Check(EnSlot(rig, "eggs").Failures == 0 && host.GetStatus().Tasks[0].LastOk == true, "A success resets the backoff");
        }

        // ---- attention parks a task until Resume; the banner shows; the phone is told
        using (var rig = new EnRig())
        {
            rig.Add("research", c => TaskOutcome.Done("started", c.Clock.UtcNow.AddHours(5)));
            int eggCalls = 0;
            rig.Add("eggs", c => ++eggCalls == 1 ? TaskOutcome.NeedsOwner("No eggs left to hatch") : TaskOutcome.Done("hatched", c.Clock.UtcNow.AddHours(1)));
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            RemoteStatus s = host.GetStatus();
            Check(s.State == "attention" && s.Attention != null && s.Attention.Contains("No eggs left to hatch") && s.Attention.Contains("Eggs"), "The banner names the task and the problem: " + s.Attention);
            Check(s.Tasks.First(t => t.Id == "eggs").Detail == "No eggs left to hatch" && s.Tasks.First(t => t.Id == "eggs").LastOk == false, "The task row carries the reason");
            Check(rig.Transport.Posts.Any(p => p.Headers["Title"].Contains("Eggs needs you") && p.Body.Contains("No eggs left")), "Attention is pushed to the phone");
            rig.Advance(TimeSpan.FromHours(6));
            rig.Pump();
            Check(eggCalls == 1 && EnCount(rig, "research") == 2, "A parked task stays parked for hours while others keep running");
            Check(EnExec(rig, "resume").Ok, "Resume is accepted");
            Check(host.GetStatus().Attention == null && host.GetStatus().State == "idle", "Resume clears the banner");
            rig.Pump();
            Check(eggCalls == 2 && EnSlot(rig, "eggs").LastOk == true, "...and the task runs at the next round");
        }

        // ---- the "I'm playing" pause
        using (var rig = new EnRig())
        {
            rig.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddMinutes(20)));
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(EnExec(rig, "pause", "minutes", 45).Ok, "Pause is accepted");
            RemoteStatus s = host.GetStatus();
            Check(s.State == "paused" && s.PausedUntilMs == Epoch.Ms(rig.Clock.Now.AddMinutes(45)), "The status shows the pause and when it ends");
            rig.Advance(TimeSpan.FromMinutes(30));
            Equal(0, rig.Pump(), "While paused no round runs even though a task is due");
            Check(!EnExec(rig, "start").Ok && !EnExec(rig, "runNow", "task", "eggs").Ok && !EnExec(rig, "openInstance").Ok, "Start, run now and open instance respect the pause");
            Check(!host.ManualTap(540, 700).Ok && rig.Device.Taps().Count == 0, "A tap from the phone is refused while paused");
            rig.Advance(TimeSpan.FromMinutes(16));
            Equal(1, rig.Pump(), "When the pause ends the due task runs");
            Check(host.GetStatus().PausedUntilMs == null, "The pause is gone");

            // a pause survives a restart; Resume ends it early; the default length comes from the settings
            EnExec(rig, "pause");
            Equal(Epoch.Ms(rig.Clock.Now.AddMinutes(60)), host.GetStatus().PausedUntilMs.Value, "Pause without minutes uses the configured default (60)");
            var restarted = RestartRig(rig);
            Check(restarted.GetStatus().State == "paused" && restarted.GetStatus().PausedUntilMs.HasValue, "A restarted host is still paused");
            Check(EnExec(rig, "resume").Ok && rig.Host.GetStatus().PausedUntilMs == null && rig.Host.GetStatus().State != "paused", "Resume ends the pause at once");
            Check(!EnExec(rig, "pause", "minutes", "nonsense").Ok, "A pause length that is not a number is refused");
        }

        // ---- pausing in the middle of a task cancels it; the task is not blamed
        using (var rig = new EnRig())
        {
            bool sawCancel = false, first = true;
            rig.Add("research", c =>
            {
                if (!first) return TaskOutcome.Done("ok");
                first = false;
                EnExec(rig, "pause", "minutes", 30);
                sawCancel = c.Cancel.IsCancellationRequested;
                return TaskOutcome.Fail("cancelled by the pause");
            });
            rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(sawCancel, "The running task's cancel token is signalled by the pause");
            Check(EnCount(rig, "eggs") == 0, "No further task starts after a pause");
            TaskSlot slot = EnSlot(rig, "research");
            Check(slot.Failures == 0 && slot.LastOk == null, "An interrupted task is not counted as a failure");
            EnExec(rig, "resume");
            rig.Pump();
            Check(EnCount(rig, "research") == 2 && EnCount(rig, "eggs") == 1, "After Resume the interrupted task and the rest run");
        }

        // ---- Stop finishes the current task and starts no more
        using (var rig = new EnRig())
        {
            rig.Add("research", c => { EnExec(rig, "stop"); return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(1)); });
            rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(EnCount(rig, "research") == 1 && EnCount(rig, "eggs") == 0, "Stop lets the running task finish and skips the rest");
            Check(host.GetStatus().State == "stopped" && !host.GetStatus().Running, "The status is stopped");
            rig.Advance(TimeSpan.FromHours(3));
            Equal(0, rig.Pump(), "A stopped engine starts no rounds");
        }

        // ---- the status while a task runs
        using (var rig = new EnRig())
        {
            RemoteStatus during = null; bool busy = false; bool blockedTap = false;
            rig.Add("eggs", c => { during = rig.Host.GetStatus(); busy = rig.Host.IsBusy; blockedTap = !rig.Host.ManualTap(540, 700).Ok; return TaskOutcome.Done("ok"); });
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(during != null && during.State == "working" && during.Activity != null && during.Activity.Contains("Eggs") && during.Tasks.First(t => t.Id == "eggs").Running, "While a task runs the state is working and the row is running (" + (during == null ? "?" : during.State) + ")");
            Check(busy && !host.IsBusy, "IsBusy is true during a task and false after");
            Check(blockedTap, "A phone tap is refused while a task runs");
        }

        // ---- daily reset at 00:00 UTC makes dungeons due and tells the phone
        using (var rig = new EnRig(s => s.Automation.Dungeons.Enabled = true))
        {
            rig.Add("dungeons", c => TaskOutcome.Done("swept", c.Clock.UtcNow.AddDays(1)));
            rig.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddDays(1)));
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            rig.Advance(TimeSpan.FromHours(11));
            Equal(0, rig.Pump(), "Before midnight UTC nothing is due");
            rig.Advance(TimeSpan.FromMinutes(61));
            Equal(0, rig.Pump(), "Just after 00:00 UTC the reset is applied but the grace period is still running");
            rig.Advance(BattleSupport.ResetGrace);
            Equal(1, rig.Pump(), "After 00:00 UTC plus the grace period a round runs");
            Check(EnCount(rig, "dungeons") == 2 && EnCount(rig, "eggs") == 1, "Only the reset tasks ran");
            Check(rig.Transport.Posts.Any(p => p.Headers["Title"] == "Daily reset"), "The daily reset is pushed to the phone");
        }

        // ---- a task that throws becomes a failure, and the next tasks still run
        using (var rig = new EnRig())
        {
            rig.Add("research", c => { throw new InvalidOperationException("kaboom"); });
            rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(EnCount(rig, "eggs") == 1 && EnSlot(rig, "research").Failures == 1 && EnSlot(rig, "research").LastSummary.Contains("kaboom"), "A crashing task is a failed task; the round goes on");
            Check(host.GetStatus().Tasks.First(t => t.Id == "research").LastOk == false, "...and the row says so");
        }

        // ---- an empty task set works
        using (var rig = new EnRig())
        {
            var host = rig.Create();
            EnExec(rig, "start");
            Equal(1, rig.Pump(), "A round with no tasks still runs");
            Check(host.GetStatus().State == "idle" && host.GetStatus().Tasks.Count == 0, "...and the host is idle with an empty task list");
        }
    }

    static EngineHost RestartRig(EnRig rig)
    {
        rig.Host.Dispose();
        return rig.Create();
    }

    // ================================================================================================ the host: blockers, closing, guards, manual taps

    [TestGroup("EngineHostBlockers")]
    static void EngineHostBlockerTests()
    {
        // ---- logged in elsewhere: automatic indefinite pause, attention, notification, never a reconnect
        using (var rig = new EnRig())
        {
            rig.Add("research");
            rig.Add("eggs", c => new TaskOutcome { Status = TaskStatus.Attention, Blocker = Blocker.LoggedInElsewhere, Attention = "The game is signed in on another device.", Summary = "signed in elsewhere", StopRound = true });
            rig.Add("clan");
            rig.Settings.Automation.Clan.Enabled = true;
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(rig.Order.SequenceEqual(new[] { "research", "eggs" }), "The round stops at the blocker; the clan task never ran (" + string.Join(",", rig.Order) + ")");
            RemoteStatus s = host.GetStatus();
            Check(s.State == "attention" && s.Attention.Contains("another device") && s.StateText.Contains("another device"), "The status shows the pause and why (" + s.State + ", " + s.StateText + ")");
            Check(rig.Transport.Posts.Any(p => p.Headers["Title"] == "Signed in on another device" && p.Headers["Priority"] == "5"), "An urgent push goes out");
            Check(rig.Device.Taps().Count == 0 && !rig.Device.Inputs.Any(i => i.StartsWith("tap")), "Nothing is tapped, in particular no reconnect");
            rig.Advance(TimeSpan.FromHours(4));
            Equal(0, rig.Pump(), "The pause is indefinite: hours later still no round");
            Check(!EnExec(rig, "start").Ok && !EnExec(rig, "runNow", "task", "clan").Ok && !EnExec(rig, "openInstance").Ok && !host.ManualTap(540, 700).Ok, "Start, run now, open instance and phone taps are refused while signed in elsewhere");
            Check(host.GetStatus().PausedUntilMs == null, "It is not a timed pause");
            var restarted = RestartRig(rig);
            Check(restarted.GetStatus().Attention != null && restarted.GetStatus().Attention.Contains("another device") && !EnExec(rig, "start").Ok, "The pause survives a restart: the banner is back and Start is still refused");
            Check(EnExec(rig, "resume").Ok, "Resume ends it");
            Check(EnExec(rig, "start").Ok, "...and Start works again");
        }
        if (GameOcr() != null)
        {
            // the same thing seen on the screen while getting to the home screen
            using (var rig = new EnRig(screen: DarkDialog("You are logged in on", "another device.")))
            {
                rig.Add("eggs");
                var host = rig.Create();
                EnExec(rig, "start");
                rig.Pump();
                Check(EnCount(rig, "eggs") == 0 && host.GetStatus().State == "attention" && host.GetStatus().Attention.Contains("another device") && rig.Device.Taps().Count == 0, "A 'logged in on another device' screen pauses the engine without a tap");
            }
        }
        else Console.WriteLine("SKIP screen-based logged-in-elsewhere check: no OCR engine");

        // ---- maintenance: back off 30 minutes, no failure, no attention
        using (var rig = new EnRig(screen: Frame.FromPng(Path.Combine(oldFixtures, "maintenance-announcement-before.png"))))
        {
            rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            Equal(1, rig.Pump(), "A round starts");
            Check(EnCount(rig, "eggs") == 0, "Nothing runs during maintenance");
            Check(EnSlot(rig, "eggs").NextDue.Value >= rig.Clock.Now.AddMinutes(29), "The task is pushed back 30 minutes");
            RemoteStatus s = host.GetStatus();
            Check(s.State == "idle" && s.Attention == null && rig.Device.Taps().Count == (GameOcr() != null ? 1 : 0), "Maintenance is not an error and not an attention item; the announcement got one Okay (" + s.State + ", " + rig.Device.Taps().Count + " taps)");
            rig.Advance(TimeSpan.FromMinutes(20));
            Equal(0, rig.Pump(), "No retry before 30 minutes");
            rig.Advance(TimeSpan.FromMinutes(11));
            Equal(1, rig.Pump(), "Retry after 30 minutes");
        }
        using (var rig = new EnRig())
        {
            rig.Add("eggs", c => new TaskOutcome { Status = TaskStatus.Blocked, Blocker = Blocker.Maintenance, Summary = "maintenance", StopRound = true });
            rig.Add("clan"); rig.Settings.Automation.Clan.Enabled = true;
            rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(EnCount(rig, "clan") == 0 && EnSlot(rig, "clan").NextDue.Value >= rig.Clock.Now.AddMinutes(29) && EnSlot(rig, "eggs").NextDue.Value >= rig.Clock.Now.AddMinutes(29), "A maintenance blocker from a task pushes every task back 30 minutes");
        }

        // ---- connection lost: wait 60 seconds, then the navigator's reconnect (refused on any other screen); the task retries in a couple of minutes
        using (var rig = new EnRig())
        {
            rig.Add("research", c => new TaskOutcome { Status = TaskStatus.Blocked, Blocker = Blocker.ConnectionLost, Summary = "connection lost", StopRound = true });
            rig.Add("eggs");
            rig.Create();
            EnExec(rig, "start");
            DateTime before = rig.Clock.Now;
            rig.Host.Iterate();
            Check((rig.Clock.Now - before).TotalSeconds >= 60, "It waited a full minute before reconnecting");
            Check(EnCount(rig, "eggs") == 0 && !rig.Device.Inputs.Any(i => i.StartsWith("tap")), "The round ended, and the reconnect tap was refused because the screen is not 'connection lost' (order " + string.Join(",", rig.Order) + "; inputs " + string.Join(" | ", rig.Device.Inputs) + ")");
            Check(EnSlot(rig, "research").NextDue.Value >= rig.Clock.Now.AddMinutes(1) && EnSlot(rig, "research").NextDue.Value <= rig.Clock.Now.AddMinutes(6), "The task retries within a few minutes (the backoff)");
        }

        // ---- the round cannot start: error state, backoff, an alert after the third failure
        using (var rig = new EnRig())
        {
            rig.Add("eggs");
            rig.Link.ConnectOk = false;
            var host = rig.Create();
            EnExec(rig, "start");
            DateTime before = rig.Clock.Now;
            Equal(1, rig.Pump(), "A round is attempted");
            Check((rig.Clock.Now - before).TotalSeconds >= 40, "It tried for about 45 seconds");
            RemoteStatus s = host.GetStatus();
            Check(s.State == "error" && s.StateText.Contains("adb offline") && EnCount(rig, "eggs") == 0, "The status shows the problem (" + s.StateText + ")");
            rig.Advance(TimeSpan.FromMinutes(3));
            Equal(0, rig.Pump(), "No retry within 5 minutes");
            rig.Advance(TimeSpan.FromMinutes(3));
            Equal(1, rig.Pump(), "Retry after 5 minutes");
            rig.Advance(TimeSpan.FromMinutes(16));
            Equal(1, rig.Pump(), "Retry after 15 minutes");
            Check(rig.Transport.Posts.Any(p => p.Headers["Title"].Contains("cannot start the game")), "After the third failure the phone is told");
            rig.Link.ConnectOk = true;
            rig.Advance(TimeSpan.FromMinutes(31));
            Equal(1, rig.Pump(), "Once adb is back the round works");
            Check(EnCount(rig, "eggs") == 1 && host.GetStatus().State == "idle", "...and the error clears");
        }

        // ---- the game is not on screen: it is launched from the launcher once, then waited for
        using (var rig = new EnRig(screen: new Frame(1920, 1080)))
        {
            rig.Add("eggs");
            rig.Device.OnInput = line => { if (line == "launch") rig.Device.SetFrame(Capture("02-home.png")); };
            rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(rig.Device.Inputs.Count(i => i == "launch") == 1 && EnCount(rig, "eggs") == 1, "A launcher screen leads to one game launch and then the round");
        }
        using (var rig = new EnRig(screen: new Frame(1080, 1920)))
        {
            rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            DateTime before = rig.Clock.Now;
            rig.Pump();
            Check(EnCount(rig, "eggs") == 0 && host.GetStatus().State == "error" && !rig.Device.Inputs.Any(i => i.StartsWith("tap")), "A screen that never becomes the game fails the round without a single tap");
        }

        // ---- closing between rounds
        using (var rig = new EnRig(s => s.Automation.Rounds.CloseBetweenRounds = true))
        {
            rig.Add("eggs", c => TaskOutcome.Done("started", c.Clock.UtcNow.AddHours(2)));
            var host = rig.Create();
            EnExec(rig, "start");
            DateTime start = rig.Clock.Now;
            rig.Pump();
            Check(rig.Controller.Calls.SequenceEqual(new[] { "close" }) && host.GetStatus().InstanceOpen == false, "After the round the instance is closed (" + string.Join(",", rig.Controller.Calls) + ")");
            Check(host.GetStatus().Activity.Contains("closed"), "The status says it is closed: " + host.GetStatus().Activity);
            Check(host.GetStatus().State == "idle" && host.GetStatus().NextRoundMs.HasValue, "...and still waiting for the next round");
            rig.Advance(TimeSpan.FromHours(1));
            Equal(0, rig.Pump(), "An hour later it stays closed");
            rig.Advance(TimeSpan.FromHours(1).Add(TimeSpan.FromSeconds(10)));
            Equal(0, rig.Pump(), "At the deadline itself it still waits (30 s buffer)");
            rig.Advance(TimeSpan.FromSeconds(45));
            Equal(1, rig.Pump(), "30 seconds after the deadline it reopens and runs the round (now " + EnTime(rig.Clock.Now) + ", due " + EnTime(EnSlot(rig, "eggs").NextDue.Value) + ", calls " + string.Join(",", rig.Controller.Calls) + ", status " + host.GetStatus().State + "/" + host.GetStatus().StateText + ")");
            Check(rig.Controller.Calls.SequenceEqual(new[] { "close", "open", "close" }) && EnCount(rig, "eggs") == 2, "Close, reopen, run, close again: " + string.Join(",", rig.Controller.Calls));
        }
        // not closing: next deadline too close, attention, option off, engine stopped, paused mid-round
        Action<string, Action<EnRig>, Func<EnRig, ITask>, Action<Settings>> noClose = (name, drive, add, tweak) =>
        {
            using (var rig = new EnRig(s => { s.Automation.Rounds.CloseBetweenRounds = true; if (tweak != null) tweak(s); }))
            {
                add(rig);
                rig.Create();
                drive(rig);
                Check(!rig.Controller.Calls.Contains("close"), "The instance stays open: " + name);
            }
        };
        noClose("the next deadline is under the minimum gap", r => { EnExec(r, "start"); r.Pump(); }, r => r.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddMinutes(6))), null);
        noClose("a task needs attention", r => { EnExec(r, "start"); r.Pump(); }, r => { r.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(3))); return r.Add("research", c => TaskOutcome.NeedsOwner("check this")); }, null);
        noClose("the option is off", r => { EnExec(r, "start"); r.Pump(); }, r => r.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(3))), s => s.Automation.Rounds.CloseBetweenRounds = false);
        noClose("a one-shot run while the engine is stopped", r => { EnExec(r, "runNow", "task", "eggs"); r.Pump(); }, r => r.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(3))), null);
        noClose("the round was interrupted by a pause", r => { EnExec(r, "start"); r.Pump(); }, r => r.Add("eggs", c => { EnExec(r, "pause", "minutes", 20); return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(3)); }), null);
        noClose("a task is due again soon (the recheck is 30 minutes, the gap 60)", r => { EnExec(r, "start"); r.Pump(); }, r => r.Add("eggs", c => TaskOutcome.Done("ok")), s => s.Automation.Rounds.MinCloseGapMinutes = 60);
        using (var rig = new EnRig(s => s.Automation.Rounds.CloseBetweenRounds = true))
        {
            // a close that fails leaves things as they were and does not loop
            rig.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(2)));
            rig.Controller.CloseSucceeds = false;
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(rig.Controller.Calls.Count(c => c == "close") == 1 && host.GetStatus().InstanceOpen == true, "A close that fails is tried once and the instance is reported open");
        }

        // ---- reopening by hand when automatic reopening is off
        using (var rig = new EnRig(s => { s.Automation.Rounds.CloseBetweenRounds = true; s.Automation.Rounds.ReopenAutomatically = false; s.Automation.Notify.OnAttention = true; }))
        {
            rig.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(2)));
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(rig.Controller.Calls.SequenceEqual(new[] { "close" }), "Closed after the round");
            rig.Advance(TimeSpan.FromHours(2).Add(TimeSpan.FromMinutes(5)));
            Equal(0, rig.Pump(), "At the deadline it does not reopen by itself");
            Check(rig.Transport.Posts.Count(p => p.Headers["Title"] == "A round is due") == 1, "...it tells the phone a round is due, once");
            rig.Advance(TimeSpan.FromMinutes(5));
            rig.Pump();
            Check(rig.Transport.Posts.Count(p => p.Headers["Title"] == "A round is due") == 1 && rig.Controller.Calls.Count(c => c == "open") == 0, "...and does not nag");
            Check(EnExec(rig, "openInstance").Ok, "Open instance is accepted");
            rig.Pump();
            Check(rig.Controller.Calls.Contains("open") && EnCount(rig, "eggs") == 2, "Opening it by hand lets the due round run");
        }

        // ---- close and open on request
        using (var rig = new EnRig())
        {
            var host = rig.Create();
            host.Iterate();
            Check(host.GetStatus().InstanceOpen == true, "The status shows the instance open");
            Check(EnExec(rig, "closeInstance").Ok, "Close instance is accepted");
            host.Iterate();
            Check(rig.Controller.Calls.SequenceEqual(new[] { "close" }) && host.GetStatus().InstanceOpen == false, "It closes only through the controller (the chosen instance)");
            Check(EnExec(rig, "openInstance").Ok, "Open instance is accepted");
            host.Iterate();
            Check(rig.Controller.Calls.SequenceEqual(new[] { "close", "open" }) && host.GetStatus().InstanceOpen == true && !host.GetStatus().Running, "It opens without starting the engine");
            rig.Controller.Configured = false;
            Check(!EnExec(rig, "closeInstance").Ok, "Without an instance chosen, close is refused");
        }
        using (var rig = new EnRig())
        {
            // closing asked for mid-round waits for the round to end
            rig.Add("eggs", c => { EnExec(rig, "closeInstance"); return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(1)); });
            rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(rig.Controller.Calls.SequenceEqual(new[] { "close" }), "A close requested during a round happens after it: " + string.Join(",", rig.Controller.Calls));
        }
    }

    [TestGroup("EngineHostGuards")]
    static void EngineHostGuardTests()
    {
        var a = new AutomationSettings();
        Equal(0, EngineHost.DeriveGuards(a).Count, "No option on, no guard");
        a.Pvp.AutoFight = true;
        Equal("pvp-fight", string.Join(",", EngineHost.DeriveGuards(a)), "Pvp.AutoFight gives pvp-fight");
        a.Forge.AutoForge = true; a.Forge.AutoDecide = true;
        Equal("pvp-fight", string.Join(",", EngineHost.DeriveGuards(a).OrderBy(x => x, StringComparer.Ordinal)), "The legacy Forge.AutoForge and AutoDecide open nothing: auto-forge and forge-decision need Auto forge gear (or the forge upgrade's forge-for-crowns option)");
        a.Forge.AutoForge = false; a.Forge.AutoDecide = false; a.Forge.AutoForgeGear = true;
        Equal("auto-forge,forge,forge-decision,pvp-fight", string.Join(",", EngineHost.DeriveGuards(a).OrderBy(x => x, StringComparer.Ordinal)), "Auto forge gear gives auto-forge (Start of the game's Auto Forge), forge (the anvil fallback) and forge-decision");
        a.Forge.AutoForgeGear = false;
        a.Dungeons.Modes[DungeonIds.Invasion] = DungeonModes.Progress;
        Check(!EngineHost.DeriveGuards(a).Contains("dungeon-fight"), "A progress dungeon without the dungeon task switched on gives no guard");
        a.Dungeons.Enabled = true;
        Check(EngineHost.DeriveGuards(a).Contains("dungeon-fight"), "Any dungeon in progress mode (task on) gives dungeon-fight");
        a.Dungeons.Modes[DungeonIds.Invasion] = DungeonModes.Sweep;
        Check(!EngineHost.DeriveGuards(a).Contains("dungeon-fight"), "Sweep only: no dungeon-fight");
        a.Dungeons.Modes[DungeonIds.Invasion] = DungeonModes.Progress;
        var all = EngineHost.DeriveGuards(a);
        Check(!all.Contains("fairy-change") && !all.Contains("skills") && !all.Contains("forge") && !all.Contains("auto-forge") && all.Count == 2, "fairy-change and skills are never enabled, and auto-forge and forge only come with Auto forge gear: " + string.Join(",", all));
        Check(!EngineHost.DeriveGuards(null).Any(), "No settings, no guards");

        using (var rig = new EnRig())
        {
            rig.Add("eggs");
            var host = rig.Create();
            host.Iterate();
            SafeInput input = rig.Link.Input;
            Check(!input.IsGuardEnabled("pvp-fight") && !input.IsGuardEnabled("auto-forge") && !input.DryRun, "By default every guard is off");
            Settings s = host.GetSettings();
            s.Automation.Pvp.AutoFight = true; s.Automation.Forge.AutoForge = true; s.Automation.Dungeons.Enabled = true;
            s.Automation.Dungeons.Modes[DungeonIds.HammerThief] = DungeonModes.Progress; s.Automation.DryRun = true;
            Check(host.SaveSettings(s).Ok, "Settings save");
            host.Iterate();
            Check(input.IsGuardEnabled("pvp-fight") && input.IsGuardEnabled("dungeon-fight") && !input.IsGuardEnabled("auto-forge") && !input.IsGuardEnabled("forge-decision"), "The guards follow the saved options (the legacy Forge.AutoForge opens nothing)");
            Check(!input.IsGuardEnabled("fairy-change") && !input.IsGuardEnabled("skills") && !input.IsGuardEnabled("forge"), "...and nothing else is ever enabled");
            Check(input.DryRun, "Dry run is passed to SafeInput");
            s.Automation.Pvp.AutoFight = false; s.Automation.DryRun = false;
            host.SaveSettings(s);
            host.Iterate();
            Check(!input.IsGuardEnabled("pvp-fight") && !input.DryRun && !input.IsGuardEnabled("auto-forge"), "Turning an option off turns its guard off again");
            Check(Settings.Load().Automation.Forge.AutoForge && host.GetSettings().Automation.Forge.AutoForge, "The settings are on disk and readable back");
        }

        // ---- SafeInput switching a task off (three gem-risk refusals) parks it, tells the phone, and Resume undoes it
        using (var rig = new EnRig())
        {
            rig.Add("pvp"); rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            var onDisabled = typeof(EngineHost).GetMethod("OnTaskDisabled", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            onDisabled.Invoke(host, new object[] { "pvp", "3 gem-risk refusals in a row (x)" });
            RemoteStatus s = host.GetStatus();
            Check(s.State == "attention" && s.Attention.Contains("gem-risk") && s.Tasks.First(t => t.Id == "pvp").Detail.Contains("Resume"), "A task SafeInput switched off shows as attention");
            host.Notifier.Flush();
            Check(rig.Transport.Posts.Any(p => p.Headers["Priority"] == "5" && p.Body.Contains("pvp")), "...and is pushed to the phone");
            Check(!EnExec(rig, "runNow", "task", "pvp").Ok, "Run now refuses it until Resume");
            rig.Advance(TimeSpan.FromHours(2));
            rig.Pump();
            Check(EnCount(rig, "pvp") == 1, "A parked task is not run again");
            onDisabled.Invoke(host, new object[] { "round", "navigation" });
            Check(host.GetStatus().Attention.Contains("'round'"), "A disabled name that is not a scheduled task still shows up");
            Check(EnExec(rig, "resume").Ok && host.GetStatus().Attention == null, "Resume clears both");
            rig.Pump();
            Check(EnCount(rig, "pvp") == 2, "...and the task runs again");
        }
        // gem-risk refusals are pushed
        using (var rig = new EnRig())
        {
            rig.Create();
            rig.Host.Iterate();
            var gem = new InputResult { Refusal = Refusal.GemRisk, Reason = "Test.Target has a pink gem mark on or near it" };
            typeof(EngineHost).GetMethod("OnRefused", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(rig.Host, new object[] { gem });
            rig.Host.Notifier.Flush();
            Check(rig.Transport.Posts.Any(p => p.Headers["Title"] == "Gem-risk refusal" && p.Body.Contains("pink gem")), "A gem-risk refusal is pushed");
        }
    }

    [TestGroup("EngineHostManualTap")]
    static void EngineHostManualTapTests()
    {
        using (var rig = new EnRig())
        {
            var host = rig.Create();
            host.Iterate();
            CommandResult ok = host.ManualTap(540, 700);
            Check(ok.Ok && rig.Device.Taps().Any(t => t[0] == 540 && t[1] == 700), "A tap on a safe spot of the home screen goes through SafeInput: " + ok.Message);
            int taps = rig.Device.Taps().Count;
            CommandResult shop = host.ManualTap(970, 1810);
            Check(!shop.Ok && shop.Message.Contains("Refused") && rig.Device.Taps().Count == taps, "A tap on the Shop button is refused by SafeInput's forbidden zone: " + shop.Message);
            Check(!host.ManualTap(-5, 10).Ok && !host.ManualTap(5000, 10).Ok, "A tap outside the screen is refused");
            Check(!host.ManualTap(960, 80).Ok, "The gem balance is refused too");

            EnExec(rig, "pause", "minutes", 10);
            CommandResult paused = host.ManualTap(540, 700);
            Check(!paused.Ok && paused.Message.Contains("playing") && rig.Device.Taps().Count == taps, "While paused ('I'm playing') the tap is refused: " + paused.Message);
            EnExec(rig, "resume");
            Check(host.ManualTap(540, 700).Ok, "After Resume taps work again");

            rig.Controller.IsOpenNow = false;
            host.Iterate();
            Check(!host.ManualTap(540, 700).Ok, "A tap while BlueStacks is closed is refused");
            rig.Controller.IsOpenNow = true;
            host.Iterate();

            // dry run records, sends nothing
            Settings s = host.GetSettings(); s.Automation.DryRun = true; host.SaveSettings(s); host.Iterate();
            int before = rig.Device.Taps().Count;
            CommandResult dry = host.ManualTap(540, 700);
            Check(dry.Ok && dry.Message.Contains("Dry run") && rig.Device.Taps().Count == before, "In dry-run mode the tap is only recorded: " + dry.Message);

            // a connection that cannot be made is a refusal, not an exception
            s.Automation.DryRun = false; host.SaveSettings(s); host.Iterate();
            rig.Link.Disconnect(); rig.Link.ConnectOk = false;
            CommandResult noLink = host.ManualTap(540, 700);
            Check(!noLink.Ok && noLink.Message.Contains("adb offline"), "A tap with no connection explains why: " + noLink.Message);
        }
        using (var rig = new EnRig(screen: Capture("54-battle-1.png")))
        {
            var host = rig.Create();
            host.Iterate();
            Check(!host.ManualTap(540, 700).Ok && rig.Device.Taps().Count == 0, "An unknown or battle screen allows no tap at all");
        }
    }

    [TestGroup("EngineHostPassive")]
    static void EngineHostPassiveTests()
    {
        // The passive watch itself is Tasks.PassiveWatch (a stub here); the engine's part is when and how often it looks, and that it only reads.
        using (var rig = new EnRig())
        {
            var host = rig.Create();
            host.Iterate();
            int captures = rig.Device.Captures;
            Equal(0, captures, "A stopped engine does not look at the screen");
            EnExec(rig, "start");
            rig.Pump();
            captures = rig.Device.Captures;
            host.Iterate();
            Equal(captures, rig.Device.Captures, "Looks are at least 3 seconds apart");
            rig.Advance(TimeSpan.FromSeconds(3.5));
            host.Iterate();
            Check(rig.Device.Captures > captures, "Idle with the instance open: a read-only look every ~3 s");
            Check(rig.Device.Inputs.Count == 0 && host.GetStatus().FrameMs.HasValue, "...which sends no input and updates the phone's frame");

            // off when the option is off, when the instance is closed, and when signed in elsewhere
            Settings s = host.GetSettings(); s.Automation.PassiveWatch = false; host.SaveSettings(s);
            rig.Advance(TimeSpan.FromSeconds(10)); captures = rig.Device.Captures; host.Iterate();
            Equal(captures, rig.Device.Captures, "PassiveWatch off: no looks");
            s.Automation.PassiveWatch = true; host.SaveSettings(s);
            rig.Controller.IsOpenNow = false; rig.Advance(TimeSpan.FromSeconds(10)); host.Iterate(); captures = rig.Device.Captures;
            rig.Advance(TimeSpan.FromSeconds(10)); host.Iterate();
            Equal(captures, rig.Device.Captures, "Instance closed: no looks");
            rig.Controller.IsOpenNow = true;
            // still looking while "I'm playing" (that is when a hand-forged item is worth reading)
            EnExec(rig, "pause", "minutes", 30);
            rig.Advance(TimeSpan.FromSeconds(10)); host.Iterate(); captures = rig.Device.Captures;
            rig.Advance(TimeSpan.FromSeconds(10)); host.Iterate();
            Check(rig.Device.Captures > captures, "Paused for 'I'm playing': the watch keeps reading");
        }
        using (var rig = new EnRig())
        {
            rig.Add("eggs", c => new TaskOutcome { Status = TaskStatus.Attention, Blocker = Blocker.LoggedInElsewhere, Attention = "signed in elsewhere" });
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            int captures = rig.Device.Captures;
            rig.Advance(TimeSpan.FromSeconds(20));
            host.Iterate();
            Equal(captures, rig.Device.Captures, "Signed in elsewhere: no looks at all");
        }
        // a device that fails is backed off, not hammered
        using (var rig = new EnRig())
        {
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            rig.Device.SetFrame(Capture("02-home.png"));
            rig.Link.ConnectOk = false; rig.Link.Disconnect();
            rig.Advance(TimeSpan.FromSeconds(4)); host.Iterate();
            int connects = rig.Link.ConnectCalls;
            rig.Advance(TimeSpan.FromSeconds(4)); host.Iterate();
            Equal(connects, rig.Link.ConnectCalls, "A failed connection is retried at most every 15 seconds");
            Check(host.GetStatus().State != "error", "A passive look that cannot connect is not an engine error");
        }
    }

    // ================================================================================================ commands

    [TestGroup("EngineHostCommands")]
    static void EngineHostCommandTests()
    {
        using (var rig = new EnRig())
        {
            rig.Add("rewards"); rig.Add("research"); rig.Add("eggs"); rig.Add("pvp"); rig.Add("clan");
            var host = rig.Create();
            Check(!EnExec(rig, "frobnicate").Ok && !EnExec(rig, "runNow", "task", "nope").Ok && !EnExec(rig, "runNow").Ok, "Unknown commands and tasks are refused");

            // Run now works with the engine stopped: only that task runs, once
            Check(EnExec(rig, "runNow", "task", "eggs").Ok, "Run now is accepted while stopped");
            Check(host.GetStatus().NextRoundMs.HasValue == false || host.GetStatus().Running == false, "A stopped engine shows no scheduled round");
            Equal(1, rig.Pump(), "A one-shot round runs");
            Equal("eggs", string.Join(",", rig.Order), "Only the asked-for task ran");
            Equal(0, rig.Pump(), "...and nothing else follows");
            Check(!host.GetStatus().Running, "The engine is still stopped");

            // scanPvp is run now for the pvp task
            rig.Order.Clear();
            Check(EnExec(rig, "scanPvp").Ok, "scanPvp is accepted");
            rig.Pump();
            Equal("pvp", string.Join(",", rig.Order), "scanPvp runs the PvP task");

            // run now ignores the schedule when started, too
            EnExec(rig, "start");
            rig.Pump();
            rig.Order.Clear();
            Check(EnExec(rig, "runNow", "task", "research").Ok, "Run now while running");
            rig.Pump();
            Equal("research", string.Join(",", rig.Order), "A task that is not due runs when asked");

            // a disabled task is never run, even by hand
            Check(EnExec(rig, "setTaskEnabled", "task", "eggs", "enabled", false).Ok, "A task can be switched off");
            Check(!host.GetSettings().Automation.Eggs.Enabled && Settings.Load().Automation.Eggs.Enabled == false, "...in the settings, and saved");
            RemoteTask row = host.GetStatus().Tasks.First(t => t.Id == "eggs");
            Check(!row.Enabled && row.NextDueMs == null, "The row shows it off and without a timer");
            Check(!EnExec(rig, "runNow", "task", "eggs").Ok, "A switched-off task cannot be run");
            rig.Order.Clear();
            rig.Advance(TimeSpan.FromHours(3));
            rig.Pump();
            Check(!rig.Order.Contains("eggs"), "...and is not scheduled");
            Check(EnExec(rig, "setTaskEnabled", "task", "eggs", "enabled", true).Ok && host.GetSettings().Automation.Eggs.Enabled, "It can be switched on again");
            rig.Pump();
            Check(rig.Order.Contains("eggs"), "...and runs at the next round");
            Check(!EnExec(rig, "setTaskEnabled", "task", "nope", "enabled", true).Ok, "An unknown task cannot be switched");

            // switching a spending feature's task off switches its spending options off too
            Settings s = host.GetSettings();
            s.Automation.Pvp.AutoFight = true; s.Automation.Forge.AutoForge = true; s.Automation.Forge.AutoDecide = true;
            host.SaveSettings(s);
            EnExec(rig, "setTaskEnabled", "task", "pvp", "enabled", false);
            Check(!host.GetSettings().Automation.Pvp.AutoFight && !host.GetSettings().Automation.Pvp.ScanEnabled, "Switching PvP off also stops auto-fight");
            Check(host.GetSettings().Automation.Forge.AutoForge, "Other options are not touched");

            // start / stop
            Check(EnExec(rig, "stop").Ok && !host.GetStatus().Running, "Stop stops");
            Check(EnExec(rig, "start").Ok && host.GetStatus().Running, "Start starts");
        }

        // ---- research mode: edits the goals and saves
        using (var rig = new EnRig())
        {
            rig.Add("research");
            var host = rig.Create();
            var power = new TreeMap { Tree = "power" };
            power.Nodes.Add(new TreeNode { Id = "power:0:1", Row = 0, Col = 1, Level = 2, Max = 5, Name = "Critical Damage I" });
            power.Nodes.Add(new TreeNode { Id = "power:1:1", Row = 1, Col = 1, Level = 0, Max = 5, Name = "Critical Damage II" });
            power.Nodes.Add(new TreeNode { Id = "power:2:1", Row = 2, Col = 1, Level = 0, Max = 5, Name = "" });
            host.Knowledge.SetTreeMap("power", power);

            Check(EnExec(rig, "setResearchMode", "tree", "power", "mode", "sweep").Ok, "Level sweep is set");
            var goals = host.GetSettings().Automation.Research.Goals;
            Check(goals[0].Tree == "power" && goals[0].Mode == "sweep" && goals[0].FocusNode == null, "The goal is first in the list and has no focus node");
            Check(Settings.Load().Automation.Research.Goals[0].Mode == "sweep", "...and is saved to settings.json");
            Check(EnExec(rig, "setResearchMode", "tree", "power", "mode", "focus", "focusNode", "Critical Damage II").Ok, "A focus node is set by its name");
            goals = host.GetSettings().Automation.Research.Goals;
            Check(goals[0].Mode == "focus" && goals[0].FocusNode == "power:1:1" && goals.Count(g => g.Tree == "power") == 1, "The name becomes the map's node id and the old goal for the tree is replaced");
            Check(EnExec(rig, "setResearchMode", "tree", "power", "mode", "focus", "focusNode", "power:2:1").Ok && host.GetSettings().Automation.Research.Goals[0].FocusNode == "power:2:1", "A node id works too");
            Check(!EnExec(rig, "setResearchMode", "tree", "power", "mode", "focus", "focusNode", "Nope").Ok, "An unknown node is refused");
            Check(!EnExec(rig, "setResearchMode", "tree", "power", "mode", "focus").Ok, "Focus needs a node");
            Check(!EnExec(rig, "setResearchMode", "tree", "belt", "mode", "sweep").Ok && !EnExec(rig, "setResearchMode", "tree", "power", "mode", "random").Ok, "An unknown tree or mode is refused");
            Check(EnExec(rig, "setResearchMode", "tree", "forge", "mode", "first").Ok, "Another tree can lead");
            goals = host.GetSettings().Automation.Research.Goals;
            Equal("forge,power", string.Join(",", goals.Select(g => g.Tree)), "The newest choice leads and the older tree stays as a fallback");
            Check(EnExec(rig, "setResearchMode", "tree", "sigma", "mode", "focus", "focusNode", "sigma:2:1").Ok, "With no map known yet, a well-formed node id is accepted");
            Check(!EnExec(rig, "setResearchMode", "tree", "spt", "mode", "focus", "focusNode", "Belt").Ok, "...but a name is not");

            RemoteResearch r = host.GetStatus().Research;
            Equal("sigma,forge,power,spt", string.Join(",", r.Trees.Select(t => t.Id)), "The phone lists the goal trees first, in goal order, then the rest");
            RemoteTree pt = r.Trees.First(t => t.Id == "power");
            Check(pt.Mode == "focus" && pt.FocusNode == "power:2:1", "A tree reports its mode and focus node");
            Equal("Critical Damage I,Critical Damage II,power:2:1", string.Join(",", pt.Nodes), "Nodes are listed by name (the id when the name is not known)");
            Check(r.Trees.First(t => t.Id == "spt").Mode == null && r.Trees.First(t => t.Id == "spt").Nodes.Count == 0, "A tree without a goal or a map has no mode and no nodes");
        }

        // ---- settings: validated, saved, applied
        using (var rig = new EnRig())
        {
            var host = rig.Create();
            Check(!host.SaveSettings(null).Ok, "Null settings are refused");
            Settings s = host.GetSettings();
            Check(!ReferenceEquals(s, host.GetSettings()), "GetSettings returns a copy each time");
            s.AdbServerPort = 5037; s.Automation.Rounds.PauseMinutes = 9999; s.WindowWidth = 1;
            Check(host.SaveSettings(s).Ok, "Settings with odd values are accepted and repaired");
            Settings back = host.GetSettings();
            Check(back.AdbServerPort != 5037 && back.Automation.Rounds.PauseMinutes <= 720 && back.WindowWidth >= 760, "Normalize ran (never port 5037)");
            s.InstanceId = "Pie64_9";
            host.SaveSettings(s);
            int disconnects = rig.Link.Disconnects;
            host.Iterate();
            Check(rig.Link.Disconnects > disconnects, "Changing the instance makes the engine reconnect");
        }
    }

    // ================================================================================================ reports

    [TestGroup("EngineHostReports")]
    static void EngineHostReportTests()
    {
        using (var rig = new EnRig())
        {
            rig.Add("eggs"); rig.Add("research");
            var host = rig.Create();
            Check(!host.GetPvp().HasScan && host.GetPvp().Note != null && !host.GetGearCompare().HasItem && !host.GetClan().Available, "With nothing learned yet the reports are empty, not errors");
            Check(host.GetLatestFramePng() == null, "There is no frame before the first look");
            EnFillKnowledge(host.Knowledge);

            // PvP
            PvpReport pvp = host.GetPvp();
            Check(pvp.HasScan && pvp.Opponents.Count == 1 && pvp.Opponents[0].Name == "Valkyrie" && pvp.Opponents[0].Recommended && pvp.Recommendation == "Valkyrie", "The PvP report lists the opponents and the recommendation");
            Check(Math.Abs(pvp.Opponents[0].WinProbability - 0.62) < 1e-9 && pvp.Opponents[0].WinLow == 0.5 && pvp.Opponents[0].WinHigh == 0.71 && pvp.Opponents[0].Stars == 3 && Math.Abs(pvp.Opponents[0].ExpectedStars - 1.86) < 1e-9, "...with the odds band and expected stars");
            Check(pvp.Own != null && pvp.Own.Name == "Corvo58" && pvp.Own.Stats.Any(x => x.Name == "Critical Damage" && x.Value == 278) && pvp.Own.Fairy == "Tira Lv. 9" && pvp.ScannedMs.HasValue, "...and your own card");

            // gear
            GearReport gear = host.GetGearCompare();
            Check(gear.HasItem && gear.ItemName == "Plasma Blade" && gear.Age == "Multiverse" && gear.Level == 61 && gear.PrimaryText == "1.22m Damage (ranged)", "The gear report names the item (" + gear.PrimaryText + ")");
            Check(gear.DpsChangePercent == 4.6 && gear.SurvivabilityChangePercent == -1.8 && Math.Abs(gear.WinChangePercent.Value - 2.0) < 1e-9 && gear.Verdict == "mixed" && gear.Estimate, "...with the estimated changes and a verdict");
            Check(gear.Changes.Any(c => c.Stat == "Critical Damage" && c.Old == 0 && c.New == 17.4) && gear.Changes.Any(c => c.Stat == "Attack Speed" && c.Old == 12 && c.New == 0), "...and the substat changes");
            Check(gear.Note.Contains("left for you") && !gear.Note.Contains("the owner") && gear.Note.Contains("yourself"), "...and what was decided and who forged it: " + gear.Note);

            // clan: inactive per the setting
            ClanReport clan = host.GetClan();
            Check(clan.Available && clan.ClanName == "Anvil Crew" && clan.Members.Count == 3 && clan.InactiveThresholdDays == 3, "The clan report lists the members");
            Check(clan.Members[0].Name == "Ghost" && clan.Members[0].Inactive && clan.Members[0].InactiveDays > 8.9, "The inactive member is first and marked");
            Check(clan.Members.First(m => m.Name == "Valk").Inactive == false && clan.Members.First(m => m.Name == "Mystery").InactiveDays == null && !clan.Members.First(m => m.Name == "Mystery").Inactive, "An active member and one with an unknown time are not marked");
            Settings s = host.GetSettings(); s.Automation.Clan.InactiveDays = 20; host.SaveSettings(s);
            Check(!host.GetClan().Members.Any(m => m.Inactive) && host.GetClan().InactiveThresholdDays == 20, "The threshold comes from the settings");

            // stat ranges
            StatRangeTable ranges = host.GetStatRanges();
            Check(ranges.GameDataVersion == StatRanges.DataVersion && ranges.Rows.Count == StatRanges.All.Count && ranges.Rows.Any(r => r.Stat == "Critical Damage" && r.Max == 80 && r.Unit == "%" && r.Confirmed), "The stat range table comes from Combat.StatRanges");

            // research on the status page
            RemoteResearch research = host.GetStatus().Research;
            Check(research.Tree == "forge" && research.Summary.Contains("Belt Level Up III") && research.Summary.Contains("Forge"), "The research summary says what runs: " + research.Summary);
            RemoteTree forge = research.Trees.First(t => t.Id == "forge");
            Check(forge.Progress == "50.9% - 3 of 5 levels" && forge.Nodes.SequenceEqual(new[] { "Belt Level Up I", "forge:1:0" }), "A tree shows progress from the root card and the map (" + forge.Progress + ")");
            Check(research.Trees.First(t => t.Id == "power").Progress == "28.4%", "A tree without a map shows only the percent");

            // formatting helpers
            Equal("1.22m", EngineReports.Abbreviate(1.22e6), "1.22m");
            Equal("226k", EngineReports.Abbreviate(226000), "226k");
            Equal("83.5m", EngineReports.Abbreviate(83.5e6), "83.5m");
            Equal("42", EngineReports.Abbreviate(42), "42");
            Equal("1.5b", EngineReports.Abbreviate(1.5e9), "1.5b");
        }

        // ---- frame, log ring, change events, phone service
        using (var rig = new EnRig())
        {
            rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            byte[] png = host.GetLatestFramePng();
            Check(png != null && png.Length > 1000 && png[0] == 0x89 && png[1] == (byte)'P' && png[2] == (byte)'N' && png[3] == (byte)'G', "The newest frame is available as a PNG");
            Frame decoded = Frame.FromPngBytes(png);
            Check(decoded.IsReference, "...at 1080x1920");
            Check(ReferenceEquals(png, host.GetLatestFramePng()), "A frame is encoded once, however often the phone asks");

            Log.Info("engine-test-marker-1");
            LogPage page = host.GetLog(0);
            Check(page.Entries.Any(e => e.Message == "engine-test-marker-1" && e.Level == "Info" && e.Id > 0 && e.TimeMs > 0) && page.LastId == page.Entries.Last().Id, "The log page carries the log lines with ids");
            long last = page.LastId;
            Log.Warn("engine-test-marker-2");
            LogPage next = host.GetLog(last);
            Check(next.Entries.Count == 1 && next.Entries[0].Message == "engine-test-marker-2" && next.Entries[0].Level == "Warn", "Asking since an id returns only newer lines");
            for (int i = 0; i < EngineHost.LogRingSize + 200; i++) Log.Info("engine-test-bulk " + i);
            LogPage bulk = host.GetLog(0);
            Check(bulk.Entries.Count == EngineHost.LogRingSize && bulk.Entries.Last().Message == "engine-test-bulk " + (EngineHost.LogRingSize + 199), "The log ring keeps the newest " + EngineHost.LogRingSize + " lines");
        }

        using (var rig = new EnRig())
        {
            var host = rig.Create();
            var stamps = new List<long>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            host.Changed += () => { lock (stamps) stamps.Add(watch.ElapsedMilliseconds); };
            for (int i = 0; i < 300; i++) host.Knowledge.Eggs = new EggStatus { HatchedToday = i };
            Thread.Sleep(600);
            int afterBurst; lock (stamps) afterBurst = stamps.Count;
            Check(afterBurst >= 1 && afterBurst <= 2, "A burst of 300 changes gives at most two events (" + afterBurst + ")");
            for (int i = 0; i < 120; i++) { host.Knowledge.Eggs = new EggStatus { HatchedToday = i }; Thread.Sleep(5); }
            Thread.Sleep(400);
            List<long> copy; lock (stamps) copy = stamps.ToList();
            int inSecond = copy.Count(t => t >= 600 && t < 1600);
            Check(copy.Count >= 3 && inSecond <= 5, "Over a second of constant changes the event fires at most ~4 times (" + inSecond + ")");
            long minGap = long.MaxValue;
            for (int i = 1; i < copy.Count; i++) minGap = Math.Min(minGap, copy[i] - copy[i - 1]);
            Check(minGap >= 200, "Events are at least 250 ms apart (smallest gap " + minGap + " ms)");
        }

        // ---- the phone service over real HTTP, backed by the engine host
        using (var rig = new EnRig())
        {
            rig.Remote = true;
            rig.RemoteOptions = new RemoteOptions { Enabled = true, BindAddress = "127.0.0.1", Port = 0 };
            rig.Add("eggs", c => TaskOutcome.Done("hatched", c.Clock.UtcNow.AddHours(1)));
            var host = rig.Create();
            Check(host.Remote != null && host.Remote.IsRunning && host.Remote.Port > 0, "The phone server starts when its options say so");
            string baseUrl = "http://127.0.0.1:" + host.Remote.Port;
            string pin = host.Remote.CreatePin().Pin;
            RmResult paired = RmHttp(baseUrl, "POST", "/api/pair", Json.Serialize(new Dictionary<string, object> { { "pin", pin }, { "name", "Test phone" } }), null, null, "application/json");
            Check(paired.Status == 200, "A phone can pair with the engine host");
            string token = (string)paired.Json["token"];
            EnExec(rig, "start");
            rig.Pump();
            RmResult status = RmHttp(baseUrl, "GET", "/api/status", null, token, null, "application/json");
            var st = status.Json;
            Check(status.Status == 200 && (string)st["version"] == "9.9.9" && (bool)st["running"] && RmList(st["tasks"]).Count == 1 && (string)RmObj(RmList(st["tasks"])[0])["id"] == "eggs", "/api/status shows the engine's status");
            rig.Clock.Advance(TimeSpan.FromSeconds(1));
            RmResult tap = RmHttp(baseUrl, "POST", "/api/tap", "{\"x\":540,\"y\":700}", token, null, "application/json");
            Check(tap.Status == 200 && (bool)tap.Json["ok"] && rig.Device.Taps().Any(t => t[0] == 540 && t[1] == 700), "A tap from the phone reaches SafeInput and the device");
            rig.Clock.Advance(TimeSpan.FromSeconds(1));
            RmResult shop = RmHttp(baseUrl, "POST", "/api/tap", "{\"x\":970,\"y\":1810}", token, null, "application/json");
            Check(shop.Status == 200 && !(bool)shop.Json["ok"] && rig.Device.Taps().Count == 1, "A tap on the Shop button from the phone is refused");
            RmResult frame = RmHttp(baseUrl, "GET", "/api/frame", null, token, null, "application/json");
            Check(frame.Status == 200 && frame.Body.Length > 1000, "/api/frame serves the latest screen");
            RmResult cmd = RmHttp(baseUrl, "POST", "/api/command", "{\"command\":\"pause\",\"args\":{\"minutes\":15}}", token, null, "application/json");
            Check(cmd.Status == 200 && (bool)cmd.Json["ok"] && host.GetStatus().State == "paused", "A pause command from the phone pauses the engine");
            host.Dispose();
            Check(!host.Remote.IsRunning, "Disposing the host stops the phone server");
        }
    }

    // ================================================================================================ the real thread

    [TestGroup("EngineHostThread")]
    static void EngineHostThreadTests()
    {
        string oldData = Paths.Data;
        string dataRoot = Path.Combine(scratch, "engine-thread-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Paths.UseRoot(dataRoot);
        EngineHost host = null;
        try
        {
            var controller = new EnController { IsOpenNow = true };
            var device = new FakeDevice(Capture("02-home.png"));
            var link = new EnLink(device, SystemClock.Instance, null);
            var transport = new EnTransport();
            var order = new List<string>();
            var started = new ManualResetEventSlim(false);
            var release = new ManualResetEventSlim(false);
            var eggs = new EnTask("eggs", c => { lock (order) order.Add("eggs"); return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(1)); }, null);
            var research = new EnTask("research", c =>
            {
                started.Set();
                // a long task that honours its cancel token
                bool cancelled = c.Cancel.WaitHandle.WaitOne(8000);
                lock (order) order.Add(cancelled ? "research-cancelled" : "research-finished");
                return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(1));
            }, null);
            var settings = new Settings { InstanceId = "Pie64_2" };
            var services = new EngineServices { Instance = controller, Link = link, Tasks = new List<ITask> { research, eggs }, NotifyTransport = transport, StartRemote = false, Version = "9.9.9" };
            host = new EngineHost(settings, services);
            int changes = 0;
            host.Changed += () => Interlocked.Increment(ref changes);
            Check(host.GetStatus().State == "stopped" && !host.IsBusy, "A threaded host starts stopped and idle");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Check(EnExec(host, "start").Ok, "Start is accepted");
            Check(started.Wait(10000), "The engine thread starts the round and the first task");
            Check(host.IsBusy && host.GetStatus().State == "working", "The status says working while the task runs (from another thread)");
            long t0 = watch.ElapsedMilliseconds;
            CommandResult tap = host.ManualTap(540, 700);
            Check(!tap.Ok && tap.Message.Contains("task is running") && watch.ElapsedMilliseconds - t0 < 1500, "A phone tap during a task is refused at once");
            long t1 = watch.ElapsedMilliseconds;
            CommandResult pause = EnExec(host, "pause", "minutes", 10);
            Check(pause.Ok && watch.ElapsedMilliseconds - t1 < 1500, "Pause answers at once even though a task is running (" + (watch.ElapsedMilliseconds - t1) + " ms)");
            Check(host.GetStatus().State == "paused", "...and the status shows it immediately");
            for (int i = 0; i < 100 && host.IsBusy; i++) Thread.Sleep(50);
            Check(!host.IsBusy, "The cancelled task ends and the round with it");
            lock (order) Check(order.SequenceEqual(new[] { "research-cancelled" }), "The task saw its cancel token and the other task never started: " + string.Join(",", order));
            for (int i = 0; i < 40 && changes == 0; i++) Thread.Sleep(50);
            Check(changes >= 1, "The Changed event fired");

            // resume -> the interrupted task is retried... let it finish this time by making the wait short: release via cancel is not possible, so stop here
            Check(EnExec(host, "resume").Ok, "Resume is accepted");
            Check(EnExec(host, "stop").Ok, "Stop is accepted");
            Check(host.StopAndWait(TimeSpan.FromSeconds(10)), "StopAndWait returns once idle");
            CommandResult manual = host.ManualTap(540, 700);
            Check(manual.Ok && device.Taps().Any(t => t[0] == 540 && t[1] == 700), "With the engine idle a phone tap runs on the engine thread: " + manual.Message);
            var settings2 = host.GetSettings(); settings2.Automation.PassiveWatch = false; host.SaveSettings(settings2);
            Check(host.ListInstances() != null && host.CheckConnection().Ok, "Instance list and connection check work off the engine thread");
        }
        finally
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            if (host != null) host.Dispose();
            Check(watch.ElapsedMilliseconds < 8000, "Dispose stops the thread promptly (" + watch.ElapsedMilliseconds + " ms)");
            Paths.UseRoot(oldData);
        }
    }

    [TestGroup("EngineFactory")]
    static void EngineFactoryTests()
    {
        string oldData = Paths.Data;
        Paths.UseRoot(Path.Combine(scratch, "engine-factory-" + Guid.NewGuid().ToString("N").Substring(0, 8)));
        IDesktopHost host = null;
        try
        {
            EngineFactory.Version = "7.7.7";
            host = EngineFactory.Create(new Settings());   // the real services; no instance chosen, so nothing can be touched
            RemoteStatus s = host.GetStatus();
            Check(s.State == "attention" && s.StateText == "Setup needed" && !s.Running && s.Version == "7.7.7", "The real host starts in 'setup needed' with the app's version (" + s.State + ", " + s.Version + ")");
            Check(host.Remote != null && !host.Remote.IsRunning && !host.IsBusy && host.Knowledge != null, "It has a phone service (off until enabled), is idle and has knowledge");
            Check(!host.Execute("start", new Dictionary<string, object>()).Ok, "Start without an instance is refused politely");
            Check(host.GetSettings().AdbServerPort == Settings.DefaultAdbServerPort, "Settings come back with the private adb server port");
            Check(host.StopAndWait(TimeSpan.FromSeconds(2)), "StopAndWait returns at once when idle");

            // a settings file from before 0.6.23 with "Start automatically when Anvil Aide opens" on still loads, and starts nothing (the owner, 2026-12-23)
            host.Dispose();
            var auto = Json.Deserialize<Settings>("{\"Automation\":{\"Rounds\":{\"AutoStart\":true,\"PauseMinutes\":45}}}");
            Check(auto != null && auto.Automation.Rounds.PauseMinutes == 45, "An older settings file with AutoStart loads");
            host = EngineFactory.Create(auto);
            Check(!host.GetStatus().Running, "Opening Anvil Aide never starts the engine by itself");
        }
        finally
        {
            EngineFactory.Version = null;
            if (host != null) host.Dispose();
            Paths.UseRoot(oldData);
        }

        // the default version comes from the entry assembly
        using (var rig = new EnRig())
        {
            var h = new EngineHost(rig.Settings, new EngineServices { Clock = rig.Clock, Instance = rig.Controller, Link = rig.Link, Tasks = new List<ITask>(), NotifyTransport = rig.Transport, StartThread = false, StartRemote = false, RemoteOptions = new RemoteOptions() });
            Check(!string.IsNullOrEmpty(h.Version) && h.GetStatus().Version == h.Version, "Without a given version the status reports the assembly version (" + h.Version + ")");
            Check(h.SendTestNotification().Ok, "A test notification is queued when a topic is set");
            h.Notifier.Flush();
            Check(rig.Transport.Posts.Count == 1 && rig.Transport.Posts[0].Headers["Title"].StartsWith("Anvil Aide test"), "...and delivered");
            var s = h.GetSettings(); s.Automation.Notify.NtfyTopic = ""; h.SaveSettings(s);
            Check(!h.SendTestNotification().Ok, "Without a topic or webhook the test is refused with a hint");
            h.Dispose();
        }
    }

    static CommandResult EnExec(EngineHost host, string command, params object[] kv)
    {
        var args = new Dictionary<string, object>();
        for (int i = 0; i + 1 < kv.Length; i += 2) args[(string)kv[i]] = kv[i + 1];
        return host.Execute(command, args);
    }

    // ================================================================================================ review regressions

    [TestGroup("EngineHostReview")]
    static void EngineHostReviewTests()
    {
        // ---- "run now" is a one-shot: an unreachable game must not make the engine retry it round after round
        using (var rig = new EnRig())
        {
            rig.Add("eggs");
            rig.Link.ConnectOk = false;
            var host = rig.Create();
            Check(EnExec(rig, "runNow", "task", "eggs").Ok, "Run now is accepted");
            int rounds = rig.Pump(6);
            Equal(1, rounds, "An unreachable game gives one round for a run-now request, not a retry loop");
            Check(!EnSlot(rig, "eggs").ForceDue && EnCount(rig, "eggs") == 0, "The request is dropped, the task never ran");
            Equal(0, rig.Pump(), "...and nothing starts again by itself");
            Check(host.GetStatus().State != "working", "The host is not stuck busy");
        }
        // ---- the same during maintenance
        using (var rig = new EnRig(screen: Frame.FromPng(Path.Combine(oldFixtures, "maintenance-announcement-before.png"))))
        {
            rig.Add("eggs");
            rig.Create();
            EnExec(rig, "runNow", "task", "eggs");
            Equal(1, rig.Pump(6), "Maintenance with a run-now request gives one round, not a loop");
            Check(EnCount(rig, "eggs") == 0 && rig.Device.Taps().Count == (GameOcr() != null ? 1 : 0), "Nothing ran; only the announcement's Okay was tapped (" + rig.Device.Taps().Count + " taps)");
        }

        // ---- a task that finished just as a pause arrived keeps its result (it is not rerun after the pause)
        using (var rig = new EnRig())
        {
            EngineHost[] holder = new EngineHost[1];
            rig.Add("eggs", c =>
            {
                holder[0].Execute("pause", new Dictionary<string, object> { { "minutes", 30 } });
                return TaskOutcome.Done("started an egg", c.Clock.UtcNow.AddHours(2));
            });
            rig.Add("clan"); rig.Settings.Automation.Clan.Enabled = true;
            holder[0] = rig.Create();
            EnExec(rig, "start");
            rig.Pump(3);
            Equal(1, EnCount(rig, "eggs"), "The task ran once");
            Check(EnSlot(rig, "eggs").NextDue >= rig.Clock.Now.AddHours(1) && EnSlot(rig, "eggs").LastOk == true, "Its finished result was kept (next due in about 2 hours)");
            Equal(0, EnCount(rig, "clan"), "The pause stopped the rest of the round");
        }

        // ---- a run-now request made during a round for a task that already ran is not thrown away at the end of that round
        using (var rig = new EnRig())
        {
            EngineHost[] holder = new EngineHost[1];
            bool asked = false;
            rig.Add("research");
            rig.Add("eggs", c =>
            {
                if (!asked) { asked = true; holder[0].Execute("runNow", new Dictionary<string, object> { { "task", "research" } }); }
                return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(2));
            });
            holder[0] = rig.Create();
            EnExec(rig, "start");
            rig.Host.Iterate();
            Equal(1, EnCount(rig, "research"), "Research ran once in the first round");
            Check(EnSlot(rig, "research").ForceDue, "The run-now request made later in the round is still waiting");
            rig.Host.Iterate();
            Equal(2, EnCount(rig, "research"), "...and is served by the next round");
        }

        // ---- a lost connection ends the round instead of failing every remaining task
        using (var rig = new EnRig())
        {
            rig.Add("rewards", c => { throw new DeviceException("adb offline"); });
            rig.Add("eggs");
            rig.Create();
            EnExec(rig, "start");
            rig.Pump(1);
            Equal(0, EnCount(rig, "eggs"), "After a lost connection the next task is not started");
            Check(EnSlot(rig, "eggs").Failures == 0, "...and it is not charged a failure it did not cause");
            Check(rig.Link.Disconnects > 0, "The connection is dropped so the next round reconnects");
        }

        // ---- the instance controller never acts on the previously chosen instance
        {
            BlueStacksConfig config = BlueStacksConfig.Load();
            if (config.Instances.Count >= 2)
            {
                var chosen = new Settings { InstanceId = config.Instances[0].Id };
                var controller = new BlueStacksInstanceController(() => chosen);
                string first = controller.Name;
                chosen.InstanceId = config.Instances[1].Id;
                Equal(config.Instances[1].Label, controller.Name, "Choosing another instance takes effect at once, not after a cache expiry (was " + first + ")");
                chosen.InstanceId = "";
                Check(controller.SetupProblem != null && controller.Name == null, "Clearing the choice means setup needed at once");
            }
            else Console.WriteLine("SKIP instance controller cache check: fewer than two BlueStacks instances configured");
        }
    }
}
