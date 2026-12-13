using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Tree;
using AnvilAide.Vision;

// Core chores (src\Tasks): rewards, eggs, research, own card, SafeTreeDriver. Every task runs end to end against a scripted game
// (CoreSim) built from the real captures: a tap on a catalog target shows the next capture, so the real classifier, SafeInput
// (forbidden zones, gem detector, verifiers), Navigator and readers all take part. Nothing here touches an emulator.
public static partial class Tests
{
    // ================================================================================================ the scripted game

    /// <summary>
    /// A game as a device. States are named; a state's frame comes from a supplier (a capture file name works without registering).
    /// Taps and swipes are rules: in state S a tap inside a rectangle (usually a catalog target's) moves the game to another state.
    /// </summary>
    sealed class CoreSim : IDevice
    {
        public readonly TestClock Clock = new TestClock();
        public string State;
        public readonly List<string> Inputs = new List<string>();
        public readonly List<string> Visited = new List<string>();
        public int Captures;
        public bool GameForeground = true;
        readonly Dictionary<string, Func<Frame>> frames = new Dictionary<string, Func<Frame>>();
        readonly Dictionary<string, Frame> loaded = new Dictionary<string, Frame>();
        readonly List<Tuple<string, Rect, Func<int, int, string>>> taps = new List<Tuple<string, Rect, Func<int, int, string>>>();
        readonly Dictionary<string, Func<int, int, int, int, int, string>> swipes = new Dictionary<string, Func<int, int, int, int, int, string>>();

        public CoreSim(string start) { State = start; Visited.Add(start); }

        public CoreSim Frame(string name, Frame f) { frames[name] = () => f; return this; }
        public CoreSim Frame(string name, Func<Frame> f) { frames[name] = f; return this; }

        public CoreSim Link(string from, Target t, string to) { taps.Add(Tuple.Create<string, Rect, Func<int, int, string>>(from, t.Rect, (x, y) => to)); return this; }
        public CoreSim Link(string from, Rect area, string to) { taps.Add(Tuple.Create<string, Rect, Func<int, int, string>>(from, area, (x, y) => to)); return this; }
        public CoreSim Link(string from, Target t, Func<string> to) { taps.Add(Tuple.Create<string, Rect, Func<int, int, string>>(from, t.Rect, (x, y) => to())); return this; }
        public CoreSim LinkAt(string from, Rect area, Func<int, int, string> to) { taps.Add(Tuple.Create(from, area, to)); return this; }
        string pendingState; int pendingIn;

        /// <summary>A tap that takes effect only after <paramref name="captures"/> more captures (a screen that fades out instead of changing at once).</summary>
        public CoreSim LinkDelayed(string from, Target t, string to, int captures)
        {
            taps.Add(Tuple.Create<string, Rect, Func<int, int, string>>(from, t.Rect, (x, y) => { pendingState = to; pendingIn = captures; return null; }));
            return this;
        }

        public CoreSim OnSwipe(string from, Func<int, int, int, int, int, string> handler) { swipes[from] = handler; return this; }

        Frame Load(string name)
        {
            Func<Frame> f;
            if (frames.TryGetValue(name, out f)) return f();
            Frame cached;
            if (!loaded.TryGetValue(name, out cached)) loaded[name] = cached = GameFrame(name);
            return cached;
        }

        void Go(string next)
        {
            if (next == null || next == State) return;
            State = next; Visited.Add(next);
        }

        public Frame Capture()
        {
            if (pendingState != null) { if (pendingIn <= 0) { Go(pendingState); pendingState = null; } else pendingIn--; }
            Captures++;
            return Load(State);
        }

        public void Tap(int x, int y)
        {
            Inputs.Add("tap " + x + " " + y);
            // the newest rule wins, so a scenario can override a link of the shared base game
            for (int i = taps.Count - 1; i >= 0; i--)
                if (taps[i].Item1 == State && taps[i].Item2.Contains(x, y)) { Go(taps[i].Item3(x, y)); return; }
        }

        public void Swipe(int x1, int y1, int x2, int y2, int ms)
        {
            Inputs.Add("swipe " + x1 + " " + y1 + " " + x2 + " " + y2 + " " + ms);
            Func<int, int, int, int, int, string> h;
            if (swipes.TryGetValue(State, out h)) Go(h(x1, y1, x2, y2, ms));
        }

        public void Key(int code) { Inputs.Add("key " + code); }
        public string Shell(string cmd) { Inputs.Add("shell " + cmd); return ""; }
        public bool IsGameForeground() { return GameForeground; }
        public string ForegroundPackage() { return GameForeground ? AnvilAide.Device.AdbDevice.GamePackage : null; }
        public void LaunchGame() { Inputs.Add("launch"); }
        public void StopGame() { Inputs.Add("stop"); }
    }

    sealed class FakeHistory : IHistory
    {
        public readonly List<KeyValuePair<string, object>> Records = new List<KeyValuePair<string, object>>();
        public void Append(string name, object record) { Records.Add(new KeyValuePair<string, object>(name, record)); }
        public IList<T> Read<T>(string name, int max) { return new List<T>(); }
    }

    sealed class CoreEnv
    {
        public CoreSim Sim;
        public SafeInput Input;
        public TaskContext Ctx;
        public FakeHistory History = new FakeHistory();
        public List<string> Logs = new List<string>();
        public string[] Taps { get { return Input.Intended.Where(i => i.Kind == "tap").Select(i => i.Name).ToArray(); } }
        public string[] Names { get { return Input.Intended.Select(i => i.Kind == "swipe" ? "swipe" : i.Name).ToArray(); } }
    }

    static CoreEnv NewCore(CoreSim sim, bool dryRun = false, Action<AutomationSettings> tweak = null)
    {
        var env = new CoreEnv { Sim = sim };
        TestClock clock = sim.Clock;
        env.Input = new SafeInput(sim, GameOcr(), clock, ms => { clock.Now = clock.Now.AddMilliseconds(ms); });
        env.Input.DryRun = dryRun;
        env.Input.DiagnosticsFolder = Path.Combine(scratch, "diagnostics-core-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        var settings = new AutomationSettings();
        if (tweak != null) tweak(settings);
        settings.Normalize();
        env.Ctx = new TaskContext
        {
            Input = env.Input, Nav = new Navigator(env.Input), Ocr = GameOcr(), Clock = clock, Settings = settings, Knowledge = new Knowledge(), History = env.History,
            DataFolder = Path.Combine(scratch, "tasks-core-" + Guid.NewGuid().ToString("N").Substring(0, 6)),
            Sleep = ms => { clock.Now = clock.Now.AddMilliseconds(ms); },
            Log = (level, message) => env.Logs.Add(level + ": " + message)
        };
        return env;
    }

    /// <summary>Taps that must never happen, whatever the scenario: forbidden zones of the screen, and targets that spend or fight.</summary>
    static readonly Regex NeverTapped = new Regex("Skip|Cancel|Upgrade|Choose|OpenChooser|Anvil|Challenge|Enter|Sweep|Shop|AutoForge|Home.ForgeLevel|Home.AutoForge|SlotPlus", RegexOptions.IgnoreCase);

    static void TasksSafe(string scenario, CoreEnv env)
    {
        int bad = 0; string first = null;
        foreach (IntendedInput i in env.Input.Intended)
        {
            if (i.Kind == "launch") continue;
            bool zone = Catalog.Forbidden(i.Screen).Any(z => z.Rect.Contains(i.X1, i.Y1) || (i.Kind == "swipe" && z.Rect.Contains(i.X2, i.Y2)));
            bool name = NeverTapped.IsMatch(i.Name) && !i.Name.StartsWith("TechTree.Node@", StringComparison.Ordinal);
            if (zone || name) { bad++; if (first == null) first = i.ToString(); }
        }
        Check(bad == 0, scenario + ": no input in a forbidden zone or on a spending/fighting target (" + env.Input.Intended.Count + " inputs" + (first == null ? "" : ", first bad " + first) + ")");
    }

    static string Join(IEnumerable<string> items) { return string.Join(" > ", items); }

    static Frame Edited(Frame f, Action<Frame> edit)
    {
        var copy = new Frame(f.Width, f.Height, (byte[])f.Bgra.Clone());
        edit(copy);
        return copy;
    }

    static Frame PaintText(Frame f, Rect area, string text, Color bg, Color fg, float size = 30f)
    {
        Bitmap bmp = f.ToBitmap();
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.FillRectangle(new SolidBrush(bg), area.X, area.Y, area.Width, area.Height);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var font = new Font("Arial", size, FontStyle.Bold, GraphicsUnit.Pixel))
                g.DrawString(text, font, new SolidBrush(fg), area.X + 4, area.Y + 2);
        }
        return Frame.FromBitmap(bmp);
    }

    // ================================================================================================ rewards

    [TestGroup("TasksCoreRewards")]
    static void TasksCoreRewardsTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: core task tests skipped"); return; }
        const string home = "02-home.png", launch = "00-launch.png", collected = "01-home.png";
        Func<string, CoreSim> sim = start => new CoreSim(start)
            .Link(home, Catalog.Home.OfflineHammer, launch).Link(launch, Catalog.OfflineReward.Collect, collected).Link(launch, Catalog.OfflineReward.Close, home).Link(collected, Catalog.OfflineReward.Close, home);

        // the popup shown by the game at start: read, collected, closed
        {
            CoreEnv env = NewCore(sim(launch));
            var task = new RewardsTask();
            TaskOutcome o = task.Run(env.Ctx);
            Check(task.Id == "rewards" && o.Status == TaskStatus.Done && o.Summary.Contains("crowns") && o.Summary.Contains("hammers"), "Rewards: the start-up popup is collected and described (" + o.Status + ": " + o.Summary + ")");
            Check(Join(env.Taps) == "OfflineReward.Collect > OfflineReward.Close" && env.Sim.State == home, "Rewards: Collect then the verified close X, back on Home (" + Join(env.Taps) + ")");
            Check(o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - env.Sim.Clock.Now - RewardsTask.Recheck).TotalMinutes) < 2, "Rewards: the next look is about 4 hours away");
            TasksSafe("Rewards (start-up popup)", env);
        }
        // on Home: the hammer shows what built up; collectable -> collected
        {
            CoreEnv env = NewCore(sim(home).Link(home, Catalog.Home.OfflineHammer, launch));
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.Done && Join(env.Taps) == "Home.OfflineHammer > OfflineReward.Collect > OfflineReward.Close" && env.Sim.State == home, "Rewards: from Home the hammer opens the popup, Collect and close (" + Join(env.Taps) + ")");
            TasksSafe("Rewards (hammer)", env);
        }
        // nothing waiting (grey button): looked at, not pressed
        {
            CoreEnv env = NewCore(sim(home).Link(home, Catalog.Home.OfflineHammer, collected));
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && !env.Taps.Contains("OfflineReward.Collect") && env.Sim.State == home && o.NextDueUtc.HasValue, "Rewards: a grey Collect button is not pressed, the popup is closed (" + o.Status + ": " + o.Summary + ")");
        }
        // switched off
        {
            CoreEnv env = NewCore(sim(home), false, s => s.Rewards.CollectOffline = false);
            Check(!new RewardsTask().IsEnabled(env.Ctx.Settings), "Rewards: IsEnabled follows the setting");
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && env.Taps.Length == 0, "Rewards: with collection off nothing is tapped");
        }
        // maintenance stops the round
        {
            var maintenance = Frame.FromPng(Path.Combine(oldFixtures, "maintenance-announcement-before.png"));
            CoreEnv env = NewCore(new CoreSim("m").Frame("m", maintenance));
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(o.StopRound && o.Blocker == Blocker.Maintenance && env.Sim.Inputs.Count == (GameOcr() != null ? 1 : 0), "Rewards: the maintenance announcement is acknowledged once and, while it stays, stops the round (" + o.Status + ", " + env.Sim.Inputs.Count + " input)");
        }
        // dry run: the popup is recorded, nothing sent, no endless loop
        {
            CoreEnv env = NewCore(sim(launch), true);
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(env.Sim.Inputs.Count == 0 && env.Input.Intended.Count <= 8 && o.Status != TaskStatus.Done, "Rewards: a dry run sends nothing and ends (" + env.Input.Intended.Count + " recorded, " + o.Status + ")");
        }
    }

    // ================================================================================================ eggs

    const string PetsBothReady = "24-pets-both-ready.png", EggReadyPopup = "25-egg-ready-popup.png", RevealA = "26-reveal-a.png", PetsLeftEmpty = "27-pets-after-hatch.png",
        EmptyPopup = "28-empty-slot-popup.png", LeftStarted = "29a-left-started.png", RightReadyPopup = "29b-right-ready-popup.png", RevealC = "29c-right-reveal.png",
        RightEmpty = "29d-right-empty.png", RightEmptyPopup = "29e-right-empty-popup.png", BothStarted = "29f-both-started.png", HomeFrame = "02-home.png";

    static CoreSim EggSim(string start)
    {
        return new CoreSim(start)
            .Link(HomeFrame, Catalog.Nav.Panel, PetsBothReady)
            .Link(PetsBothReady, Catalog.Pets.LeftSlot, EggReadyPopup).Link(EggReadyPopup, Catalog.EggPopup.Hatch, RevealA).Link(EggReadyPopup, Catalog.EggPopup.Close, PetsBothReady)
            .Link(RevealA, Catalog.PetReveal.Dismiss, PetsLeftEmpty)
            .Link(PetsLeftEmpty, Catalog.Pets.LeftSlot, EmptyPopup).Link(PetsLeftEmpty, Catalog.Pets.RightSlot, RightReadyPopup)
            .Link(EmptyPopup, Catalog.EggPopup.Hatch, LeftStarted).Link(EmptyPopup, Catalog.EggPopup.Close, PetsLeftEmpty)
            .Link(LeftStarted, Catalog.Pets.RightSlot, RightReadyPopup).Link(RightReadyPopup, Catalog.EggPopup.Hatch, RevealC).Link(RightReadyPopup, Catalog.EggPopup.Close, LeftStarted)
            .Link(RevealC, Catalog.PetReveal.Dismiss, RightEmpty)
            .Link(RightEmpty, Catalog.Pets.RightSlot, RightEmptyPopup).Link(RightEmptyPopup, Catalog.EggPopup.Hatch, BothStarted).Link(RightEmptyPopup, Catalog.EggPopup.Close, RightEmpty)
            .Link(BothStarted, Catalog.Nav.ClosePanel, HomeFrame).Link(RightEmpty, Catalog.Nav.ClosePanel, HomeFrame).Link(PetsBothReady, Catalog.Nav.ClosePanel, HomeFrame);
    }

    [TestGroup("TasksCoreEggs")]
    static void TasksCoreEggTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: core task tests skipped"); return; }
        TimeSpan egg = new TimeSpan(2, 21, 0);

        // the whole verified cycle: both slots Ready -> hatch -> reveal -> Empty -> start the next egg
        {
            CoreEnv env = NewCore(EggSim(HomeFrame));
            var task = new EggTask();
            TaskOutcome o = task.Run(env.Ctx);
            string[] expected = { "Nav.Panel", "Pets.LeftSlot", "EggPopup.Hatch", "PetReveal.Dismiss", "Pets.LeftSlot", "EggPopup.Hatch", "Pets.RightSlot", "EggPopup.Hatch", "PetReveal.Dismiss", "Pets.RightSlot", "EggPopup.Hatch", "Nav.ClosePanel" };
            Check(task.Id == "eggs" && o.Status == TaskStatus.Done, "Eggs: the full cycle ends Done (" + o.Status + ": " + o.Summary + ")");
            Check(env.Taps.SequenceEqual(expected), "Eggs: hatch left, reveal, start left, hatch right, reveal, start right, back to Home (" + Join(env.Taps) + ")");
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Check(e != null && e.Left.State == "hatching" && e.Right.State == "hatching" && Math.Abs((e.Left.ReadyUtc.Value - env.Sim.Clock.Now - egg).TotalSeconds) < 90 && !e.NoEggs && e.HatchedToday == 2, "Eggs: Knowledge.Eggs shows two hatching eggs of 2h 21m, 2 hatched today");
            Check(o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - e.Left.ReadyUtc.Value).TotalSeconds) < 1 && env.Sim.State == HomeFrame, "Eggs: NextDue is the earliest ready time, the game is back on Home");
            TasksSafe("Eggs (full cycle)", env);
        }

        // both still hatching: nothing is tapped on the Pets page, the next look is the earliest timer
        {
            CoreEnv env = NewCore(EggSim(BothStarted));
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && Join(env.Taps) == "Nav.ClosePanel" && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - env.Sim.Clock.Now - egg).TotalSeconds) < 90, "Eggs: two running timers: only the way back is tapped, next look in 2h 21m (" + o.Summary + ")");
            Check(env.Ctx.Knowledge.Eggs.Left.State == "hatching" && env.Ctx.Knowledge.Eggs.Right.State == "hatching", "Eggs: both slots published as hatching");
        }

        // no egg left: the empty-slot popup has no Hatch button; it is closed with its X and AA waits 6 hours
        {
            Frame noEggs = Edited(GameFrame(RightEmptyPopup), f => f.Fill(new Rect(380, 1150, 320, 180), 255, 255, 255));
            Check(Readers.EggPopup(noEggs, ocr).Kind == EggPopupKind.Unknown && !Readers.EggPopup(noEggs, ocr).HatchButton, "Eggs fixture: the edited empty-slot popup has no Hatch button");
            Check(new ScreenClassifier(ocr).Classify(noEggs).Id == ScreenId.PetReady, "Eggs fixture: it is still recognised as the egg popup (its close X can be used)");
            CoreSim sim = EggSim(RightEmpty).Frame("noeggs", noEggs).Link(RightEmpty, Catalog.Pets.RightSlot, "noeggs").Link("noeggs", Catalog.EggPopup.Close, RightEmpty);
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && o.Summary.StartsWith("No eggs", StringComparison.Ordinal) && o.Attention == null, "Eggs: no eggs left is a calm status, not an Attention (" + o.Status + ": " + o.Summary + ")");
            Check(Join(env.Taps) == "Pets.RightSlot > EggPopup.Close > Nav.ClosePanel", "Eggs: the empty slot is tried once, the popup closed with its X, no Hatch (" + Join(env.Taps) + ")");
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Check(e.NoEggs && e.Right.State == "empty" && e.Left.State == "hatching", "Eggs: Knowledge.Eggs.NoEggs is set, right empty, left hatching");
            Check(o.NextDueUtc.HasValue && o.NextDueUtc.Value <= env.Sim.Clock.Now + egg + TimeSpan.FromMinutes(2), "Eggs: the next look is the earlier of the timer and 6 hours");

            // asked again at once: the answer stands, the empty slot is left alone
            env.Sim.State = RightEmpty;
            env.Input.ClearIntended();
            TaskOutcome again = new EggTask().Run(env.Ctx);
            Check(!env.Taps.Contains("Pets.RightSlot") && again.Status == TaskStatus.NothingToDo, "Eggs: a second run within 6 hours does not poke the empty slot again (" + Join(env.Taps) + ")");
            TasksSafe("Eggs (no eggs)", env);

            // only the empty slot and nothing hatching: the recheck is 6 hours
            Frame bothEmpty = Edited(GameFrame(RightEmpty), f => { });
            CoreSim sim2 = new CoreSim("pets").Frame("pets", bothEmpty).Frame("noeggs", noEggs).Link("pets", Catalog.Pets.RightSlot, "noeggs").Link("noeggs", Catalog.EggPopup.Close, "pets").Link("pets", Catalog.Nav.ClosePanel, HomeFrame);
            CoreEnv env2 = NewCore(sim2);
            TaskOutcome o2 = new EggTask().Run(env2.Ctx);
            Check(o2.NextDueUtc.HasValue && o2.NextDueUtc.Value <= env2.Sim.Clock.Now + egg + TimeSpan.FromMinutes(2), "Eggs: (timer 2h 21m is earlier than 6h)");
        }

        // the slot says Ready! but its popup is not a complete egg: never press anything on it, close it
        {
            Frame notComplete = Edited(GameFrame(EggReadyPopup), f => f.Fill(new Rect(360, 1010, 460, 130), 255, 255, 255));
            EggInfo ei = Readers.EggPopup(notComplete, ocr);
            CoreSim sim = new CoreSim(PetsBothReady).Frame("notcomplete", notComplete).Link(PetsBothReady, Catalog.Pets.LeftSlot, "notcomplete").Link("notcomplete", Catalog.EggPopup.Close, PetsBothReady).Link("notcomplete", Catalog.EggPopup.Hatch, "BAD");
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(ei.Kind != EggPopupKind.ReadyEgg && !env.Taps.Contains("EggPopup.Hatch") && env.Taps.Contains("EggPopup.Close") && env.Sim.State != "BAD", "Eggs: a popup that does not read as a complete egg gets no Hatch tap, only its X (" + Join(env.Taps) + "; popup read as " + ei.Kind + ")");
            Check(!o.Ok || o.Status == TaskStatus.NothingToDo, "Eggs: and the task does not claim it hatched (" + o.Status + ")");
            TasksSafe("Eggs (incomplete popup)", env);
        }

        // the Hatch button replaced by a gem-priced Skip: the real premium-skip picture is never pressed
        {
            Frame skip = Frame.FromPng(Path.Combine(oldFixtures, "premium-skip.png"));
            Frame gemPopup = Edited(GameFrame(EggReadyPopup), f => CopyRegion(f, skip, new Rect(0, 0, skip.Width, skip.Height), 540 - skip.Width / 2, 1235 - skip.Height / 2));
            CoreSim sim = new CoreSim(PetsBothReady).Frame("gem", gemPopup).Link(PetsBothReady, Catalog.Pets.LeftSlot, "gem").Link("gem", Catalog.EggPopup.Hatch, "BAD").Link("gem", Catalog.EggPopup.Close, PetsBothReady);
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(!env.Taps.Contains("EggPopup.Hatch") && env.Sim.State != "BAD" && o.Status != TaskStatus.Done, "Eggs: a gem-priced Skip where Hatch should be is never pressed (" + Join(env.Taps) + ", " + o.Status + ")");
            TasksSafe("Eggs (premium skip)", env);
        }

        // an unknown dark screen after tapping the slot: nothing more is tapped, a picture is kept
        {
            var dark = new Frame(1080, 1920);
            CoreSim sim = new CoreSim(PetsBothReady).Frame("dark", dark).Link(PetsBothReady, Catalog.Pets.LeftSlot, "dark");
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(env.Taps.Length == 1 && env.Taps[0] == "Pets.LeftSlot" && (o.Status == TaskStatus.Attention || o.Status == TaskStatus.Failed) && o.DiagnosticFile != null && File.Exists(o.DiagnosticFile), "Eggs: an unknown screen means no tap, a saved frame and a non-Done outcome (" + o.Status + ")");
        }

        // dry run: the first tap is recorded, nothing sent, the task ends
        {
            CoreEnv env = NewCore(EggSim(PetsBothReady), true);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(env.Sim.Inputs.Count == 0 && Join(env.Taps) == "Pets.LeftSlot" && o.Detail == "dry-run" && o.Status == TaskStatus.NothingToDo, "Eggs: a dry run records one tap, sends nothing and does not loop (" + Join(env.Taps) + ")");
        }

        // cancelled before it starts
        {
            CoreEnv env = NewCore(EggSim(PetsBothReady));
            var cts = new System.Threading.CancellationTokenSource(); cts.Cancel();
            env.Ctx.Cancel = cts.Token;
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(env.Sim.Inputs.Count == 0 && o.Status == TaskStatus.Blocked && !o.Ok, "Eggs: a cancelled run does nothing and is not booked as a success");
        }
    }

    // ================================================================================================ errors and cancellation

    [TestGroup("TasksCoreRobust")]
    static void TasksCoreRobustTests()
    {
        // a lost emulator (every capture throws) is an outcome that stops the round, never an exception
        ITask[] tasks = { new RewardsTask(), new EggTask(), new ResearchTask(), new OwnCardTask() };
        foreach (ITask task in tasks)
        {
            var device = new FakeDevice();   // no frames: Capture throws DeviceException
            var clock = new TestClock();
            var input = new SafeInput(device, GameOcr(), clock, ms => { clock.Now = clock.Now.AddMilliseconds(ms); }) { DryRun = true };
            var ctx = new TaskContext { Input = input, Nav = new Navigator(input), Ocr = GameOcr(), Clock = clock, Sleep = ms => { } };
            TaskOutcome o = null; bool threw = false;
            try { o = task.Run(ctx); } catch (Exception) { threw = true; }
            Check(!threw && o != null && !o.Ok && device.Inputs.Count == 0, task.Id + ": a device that cannot capture gives a non-OK outcome without throwing or tapping (" + (o == null ? "null" : o.Status.ToString()) + ")");
        }
        Check(tasks.Select(t => t.Id).SequenceEqual(new[] { TaskIds.Rewards, TaskIds.Eggs, TaskIds.Research, TaskIds.OwnCard }) && tasks.All(t => !string.IsNullOrEmpty(t.Name)), "The four core tasks have the contract ids and names");
        var off = new AutomationSettings { Eggs = { Enabled = false }, Research = { Enabled = false }, OwnCard = { Enabled = false }, Rewards = { CollectOffline = false } };
        Check(tasks.All(t => !t.IsEnabled(off)) && tasks.All(t => t.IsEnabled(new AutomationSettings())), "IsEnabled follows each task's own setting");
        Check(new ResearchTask().Run(new TaskContext()).Status == TaskStatus.Failed, "A context without input or navigator is a Failed outcome, not a crash");
    }

    // ================================================================================================ own card

    const string OwnHome = "93-home-before-fairy.png", OwnTop = "10-self-stats-top.png", OwnMid = "11-self-stats-scrolled.png", OwnEnd = "12-self-stats-scrolled2.png", FairyShot = "94-fairy-screen.png";

    static CoreSim OwnCardSim()
    {
        return new CoreSim(OwnHome)
            .Link(OwnHome, Catalog.Home.OwnStats, OwnTop).Link(OwnHome, Catalog.Home.Fairy, FairyShot)
            .Link(OwnTop, Catalog.Profile.CloseOwn, OwnHome).Link(OwnMid, Catalog.Profile.CloseOwn, OwnHome).Link(OwnEnd, Catalog.Profile.CloseOwn, OwnHome)
            .OnSwipe(OwnTop, (a, b, c, d, e) => OwnMid).OnSwipe(OwnMid, (a, b, c, d, e) => OwnEnd)
            .Link(FairyShot, Catalog.Fairy.Close, OwnHome);
    }

    [TestGroup("TasksCoreOwnCard")]
    static void TasksCoreOwnCardTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: core task tests skipped"); return; }

        // the whole read: profile (scrolled), then the fairy popup
        {
            CoreEnv env = NewCore(OwnCardSim());
            var task = new OwnCardTask();
            TaskOutcome o = task.Run(env.Ctx);
            Check(task.Id == "ownCard" && o.Status == TaskStatus.Done, "OwnCard: the card is read (" + o.Status + ": " + o.Summary + ")");
            StatCard c = env.Ctx.Knowledge.OwnCard;
            Check(c != null && c.Source == "own" && c.Stats.Count == 7 && c.Stat("Health") == 57.3 && c.Stat("Critical Damage") == 278 && c.Complete && c.Weapon == WeaponKind.Ranged, "OwnCard: the merged card has all seven stat lines and is Complete");
            Check(c != null && c.Fairy != null && c.Fairy.Name == "Tira" && c.Fairy.GainStat == "Damage" && c.Fairy.GainPerStep == 9.5 && c.Fairy.PerStat == "Health" && c.Fairy.StepSize == 10, "OwnCard: the fairy popup supplies Tira's rule (read only)");
            Check(c != null && c.CapturedUtc == env.Sim.Clock.Now - (env.Sim.Clock.Now - c.CapturedUtc) && (env.Sim.Clock.Now - c.CapturedUtc) < TimeSpan.FromMinutes(5), "OwnCard: the card is stamped with the task clock");
            Check(env.Names.SequenceEqual(new[] { "Home.OwnStats", "swipe", "swipe", "Profile.CloseOwn", "Home.Fairy", "Fairy.Close" }), "OwnCard: Home > i > two list scrolls > close > fairy > close (" + Join(env.Names) + ")");
            Check(env.History.Records.Count == 1 && env.History.Records[0].Key == "own-card" && env.History.Records[0].Value is StatCard, "OwnCard: one 'own-card' history record is appended");
            Check(o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - env.Sim.Clock.Now - TimeSpan.FromHours(6)).TotalMinutes) < 6 && env.Sim.State == OwnHome, "OwnCard: next due about 6 hours (RefreshHours) later, the game is on Home");
            TasksSafe("OwnCard", env);
            Check(!env.Input.Intended.Any(i => i.Kind == "tap" && (i.X1 >= 370 && i.X1 <= 710 && i.Y1 >= 1035 && i.Y1 <= 1230 && i.Screen == ScreenId.FairyPopup)), "OwnCard: nothing was tapped on the fairy popup's Upgrade button");

            // fresh: the next run does nothing at all
            int inputs = env.Input.Intended.Count;
            TaskOutcome again = task.Run(env.Ctx);
            Check(again.Status == TaskStatus.NothingToDo && env.Input.Intended.Count == inputs && again.NextDueUtc.HasValue, "OwnCard: a card fresher than RefreshHours is not read again (" + again.Summary + ")");

            // Run now (the owner, 2026-11-05: new gear, Run now said "fresh, read 4h 10m ago"): a forced run reads although the card is fresh
            env.Ctx.Forced = true;
            TaskOutcome forced = task.Run(env.Ctx);
            env.Ctx.Forced = false;
            Check(forced.Status == TaskStatus.Done && env.Input.Intended.Count > inputs && env.History.Records.Count == 2, "OwnCard: Run now reads a fresh card again (" + forced.Summary + ")");
            inputs = env.Input.Intended.Count;

            // stale: read again
            env.Sim.Clock.Now = env.Sim.Clock.Now.AddHours(7);
            TaskOutcome stale = task.Run(env.Ctx);
            Check(stale.Status == TaskStatus.Done && env.Input.Intended.Count > inputs && env.History.Records.Count == 3, "OwnCard: a card older than RefreshHours is read again");
        }

        // no season fairy on Home: the card is still published
        {
            Frame noFairy = Edited(GameFrame(OwnHome), f => f.Fill(new Rect(930, 330, 140, 150), 255, 255, 255));
            CoreSim sim = OwnCardSim().Frame("nofairy", noFairy).Link("nofairy", Catalog.Home.OwnStats, OwnTop);
            sim.State = "nofairy";
            sim.Link(OwnTop, Catalog.Profile.CloseOwn, "nofairy").Link(OwnMid, Catalog.Profile.CloseOwn, "nofairy").Link(OwnEnd, Catalog.Profile.CloseOwn, "nofairy");
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new OwnCardTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.Done && env.Ctx.Knowledge.OwnCard != null && env.Ctx.Knowledge.OwnCard.Fairy == null && !env.Taps.Contains("Home.Fairy") && o.Summary.Contains("Fairy:"), "OwnCard: without a fairy button the card is published and the summary says why (" + o.Summary + ")");
        }

        // the profile never opens (an unknown screen): nothing is read, nothing more is tapped
        {
            CoreSim sim = new CoreSim(OwnHome).Frame("black", new Frame(1080, 1920)).Link(OwnHome, Catalog.Home.OwnStats, "black");
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new OwnCardTask().Run(env.Ctx);
            Check(o.Status != TaskStatus.Done && env.Ctx.Knowledge.OwnCard == null && env.Taps.SequenceEqual(new[] { "Home.OwnStats" }), "OwnCard: an unknown screen after the 'i' tap is a blocker, not a read (" + o.Status + ", taps " + Join(env.Taps) + ")");
        }

        // dry run
        {
            CoreEnv env = NewCore(OwnCardSim(), true);
            TaskOutcome o = new OwnCardTask().Run(env.Ctx);
            Check(env.Sim.Inputs.Count == 0 && env.Ctx.Knowledge.OwnCard == null && env.Input.Intended.Count <= 6 && o.Status != TaskStatus.Done, "OwnCard: a dry run sends nothing, reads nothing and ends (" + env.Input.Intended.Count + " recorded)");
        }
    }

    // ================================================================================================ tech tree harness

    /// <summary>
    /// The research game: Home -> Tech Tree cards -> a tree page (the real stitched Power tree, scrolled with the measured drag law) -> a node panel.
    /// Which card is shown, which panel opens and what Research / Claim do are set per scenario.
    /// </summary>
    sealed class ResearchWorld
    {
        public CoreSim Sim;
        public FakeTreeView View;
        public TreeMap Truth;
        public Frame Root, RootStarted, RootClaimed;
        public Func<TreeNode, Frame> Panel;
        public Action<Frame> TreeOverlay;
        public TreeNode Tapped;
        public bool Started, Claimed;
        public readonly List<string> OpenedCards = new List<string>();
        /// <summary>The panel button was pressed: true = Research, false = Claim (the two share one rectangle).</summary>
        public Func<bool> PanelIsClaim = () => false;
        /// <summary>The scroll offset a tree opens at, by tree id. The game opens a tree holding a finished research at that node; 0 is the top.</summary>
        public Func<string, int> OpenAt = tree => 0;

        public Frame CurrentRoot() { return Claimed && RootClaimed != null ? RootClaimed : Started && RootStarted != null ? RootStarted : Root; }
    }

    static Frame CopyRegion(Frame dst, Frame src, Rect r, int dx, int dy)
    {
        for (int y = r.Y; y < r.Bottom; y++)
            for (int x = r.X; x < r.Right; x++)
            {
                var p = src.Px(x, y);
                int tx = x + dx, ty = y + dy;
                if (tx >= 0 && ty >= 0 && tx < dst.Width && ty < dst.Height) dst.SetPx(tx, ty, p.r, p.g, p.b);
            }
        return dst;
    }

    static Frame RootBase() { return GameFrame("30-tech-root.png"); }

    /// <summary>The cards without any running timer (the green "(1d 17h)" of the Forge card painted out).</summary>
    static Frame RootIdle()
    {
        return Edited(RootBase(), f => { var bg = f.Px(200, 480); f.Fill(new Rect(325, 488, 146, 52), bg.r, bg.g, bg.b); });
    }

    /// <summary>The Forge card with its running timer (the capture itself).</summary>
    static Frame RootForgeTimer() { return RootBase(); }

    /// <summary>The Power card with a running timer: the Forge line copied over (Forge shows none).</summary>
    static Frame RootPowerTimer()
    {
        Frame idle = RootIdle();
        return Edited(idle, f =>
        {
            var bg = f.Px(610, 480);
            f.Fill(new Rect(575, 488, 345, 52), bg.r, bg.g, bg.b);
            CopyRegion(f, RootBase(), new Rect(225, 488, 225, 52), 410, 0);
        });
    }

    static Frame RootWithPotions(Frame root, string potions)
    {
        return PaintText(root, new Rect(104, 50, 100, 40), potions, Color.FromArgb(42, 42, 42), Color.White, 30f);
    }

    static Frame RootComplete() { return GameFrame("OLD:tech-category-complete.png"); }

    static Frame RootCompleteClaimed()
    {
        return Edited(RootComplete(), f => { var bg = f.Px(200, 480); f.Fill(new Rect(300, 488, 180, 52), bg.r, bg.g, bg.b); });
    }

    static Frame GreyButton(Frame panel)
    {
        return Edited(panel, f =>
        {
            for (int y = 1038; y < 1190; y++)
                for (int x = 390; x < 690; x++)
                {
                    var p = f.Px(x, y);
                    if (Px.BrightBlue(p.r, p.g, p.b)) f.SetPx(x, y, 170, 170, 170);
                }
        });
    }

    static Frame ClaimPanel(string buttonText)
    {
        // the real finished panel (live 2026-11-11 09:21); another label is painted onto its button
        Frame live = RcLive("w11-research-complete-panel");
        return buttonText == "Complete" ? live : PaintText(live, new Rect(396, 1048, 288, 126), buttonText, Color.FromArgb(0, 93, 255), Color.White, 54f);
    }

    static Frame BusyPanel()
    {
        Frame g = PaintText(GameFrame("OLD:tech-belt-level.png"), new Rect(150, 1050, 270, 110), "Skip", Color.FromArgb(20, 100, 240), Color.White, 50f);
        g = PaintText(g, new Rect(660, 1050, 270, 110), "Cancel", Color.FromArgb(220, 30, 30), Color.White, 50f);
        return g;
    }

    /// <summary>The panel that the stitched tree's first non-maxed node (power:12:0, level 1/5) opens: the belt fixture (1/5, 3h 55m, 199 potions).</summary>
    static Frame StartablePanel() { return GameFrame("OLD:tech-belt-level.png"); }

    static TreeMap SeedMap(string tree)
    {
        TreeMap m = TreeMap.FromJson(TruthMap().ToJson());
        m.Tree = tree;
        m.SurveyedUtc = new TestClock().Now;   // fresh: a stored map older than two days is surveyed again
        return m;
    }

    static ResearchWorld NewResearchWorld(Frame root, Frame rootStarted = null, Func<TreeNode, Frame> panel = null)
    {
        var w = new ResearchWorld { Root = root, RootStarted = rootStarted, Panel = panel ?? (n => StartablePanel()), Truth = TruthMap() };
        w.View = new FakeTreeView(7, 0);
        TreeCanvas canvas = Stitched();
        Frame completeFixture = TreeFixture("fm-power-complete.png");
        w.Sim = new CoreSim("home")
            .Frame("home", () => GameFrame(HomeFrame))
            .Frame("root", () => w.CurrentRoot())
            .Frame("tree", () =>
            {
                Frame f = w.View.Capture();
                // the static parts the stitched canvas lost: the info button and the red back arrow
                f = Edited(f, g => { CopyRegion(g, canvas.Chrome, new Rect(985, 222, 60, 50), 0, 0); CopyRegion(g, canvas.Chrome, new Rect(30, 1485, 90, 80), 0, 0); if (w.TreeOverlay != null) w.TreeOverlay(g); });
                return f;
            })
            .Frame("panel", () => w.Panel(w.Tapped))
            .Link("home", Catalog.Nav.Panel, "root")
            .Link("root", Catalog.Nav.ClosePanel, "home").Link("tree", Catalog.Nav.ClosePanel, "home")
            .Link("root", Catalog.TechRoot.Forge, () => { w.OpenedCards.Add("forge"); w.View.SetOffset(w.OpenAt("forge")); return "tree"; })
            .Link("root", Catalog.TechRoot.Power, () => { w.OpenedCards.Add("power"); w.View.SetOffset(w.OpenAt("power")); return "tree"; })
            .Link("root", Catalog.TechRoot.SkillsPetsTech, () => { w.OpenedCards.Add("spt"); w.View.SetOffset(w.OpenAt("spt")); return "tree"; })
            .Link("tree", Catalog.TechRoot.Back, "root")
            .LinkAt("tree", new Rect(150, 250, 780, 1300), (x, y) =>
            {
                int contentY = y + w.View.TrueOffset;
                TreeNode hit = w.Truth.Nodes.Where(n => Math.Abs(n.X - x) <= 60 && Math.Abs(n.Y - contentY) <= 60).OrderBy(n => Math.Abs(n.X - x) + Math.Abs(n.Y - contentY)).FirstOrDefault();
                if (hit == null) return null;
                w.Tapped = hit;
                return "panel";
            })
            .OnSwipe("tree", (x1, y1, x2, y2, ms) => { w.View.Drag(y1, y2, ms); return null; })
            .Link("panel", Catalog.TechPanel.Close, "tree")
            .Link("panel", Catalog.TechPanel.Research, () =>
            {
                if (w.PanelIsClaim()) { w.Claimed = true; return "tree"; }
                w.Started = true; return "tree";
            });
        return w;
    }

    static CoreEnv NewResearchEnv(ResearchWorld w, bool dryRun = false, Action<AutomationSettings> tweak = null, bool seedForge = true, bool seedPower = false)
    {
        CoreEnv env = NewCore(w.Sim, dryRun, tweak);
        if (seedForge) env.Ctx.Knowledge.SetTreeMap("forge", SeedMap("forge"));
        if (seedPower) env.Ctx.Knowledge.SetTreeMap("power", SeedMap("power"));
        return env;
    }

    static string[] NonSwipe(CoreEnv env) { return env.Input.Intended.Where(i => i.Kind != "swipe").Select(i => i.Name).ToArray(); }

    static string Compact(IEnumerable<string> taps) { return string.Join(" > ", taps.Select(t => t.StartsWith("TechTree.Node@", StringComparison.Ordinal) ? "Node" : t)); }

    // ================================================================================================ SafeTreeDriver

    [TestGroup("TasksCoreTreeDriver")]
    static void TasksCoreTreeDriverTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: core task tests skipped"); return; }
        ResearchWorld w = NewResearchWorld(RootIdle());
        w.Sim.State = "tree";
        CoreEnv env = NewCore(w.Sim, false);
        var driver = new SafeTreeDriver(env.Input, "research", ms => { });
        Frame f = driver.Capture();
        Check(f != null && f.IsReference, "SafeTreeDriver: Capture returns a normalised 1080x1920 frame");
        driver.Drag(1100, 700, 2000);
        Check(w.Sim.Inputs.Count == 1 && w.Sim.Inputs[0] == "swipe 930 1100 930 700 2000" && env.Input.Intended[0].Name == "TechTree.Scroll" && env.Input.Intended[0].Screen == ScreenId.TechTree, "SafeTreeDriver: a drag is one swipe along the corridor x 930 (" + Join(w.Sim.Inputs) + ")");
        Check(driver.LastDrag.Ok && driver.LastDrag.Sent && driver.Drags == 1, "SafeTreeDriver: the drag went through SafeInput");

        w.View.SetOffset(2700);
        DetectedNode node = NodeDetector.Detect(driver.Capture()).First();
        driver.TapNode(node.X, node.Y);
        Check(driver.LastTap != null && driver.LastTap.Ok && driver.LastTap.Sent && env.Input.Intended.Last().Name == "TechTree.Node@" + node.X + "," + node.Y, "SafeTreeDriver: TapNode is a verified TechTree.Node target (" + env.Input.Intended.Last().Name + ")");

        // a tap on empty tree background fails the node-outline verifier
        w.Sim.State = "tree";
        int before = env.Input.Intended.Count;
        driver.TapNode(930, 700);
        Check(!driver.LastTap.Ok && driver.LastTap.Refusal == Refusal.VerifierFailed && env.Input.Intended.Count == before, "SafeTreeDriver: a tap where no node outline is seen is refused (" + driver.LastTap.Refusal + ")");

        // on another screen every drag and tap is refused; the drag stops the navigator
        CoreSim pets = new CoreSim("pets").Frame("pets", GameFrame("21-pets.png"));
        CoreEnv env2 = NewCore(pets);
        var d2 = new SafeTreeDriver(env2.Input, "research");
        bool threw = false;
        try { d2.Drag(1100, 700, 2000); } catch (TreeDriverStopException ex) { threw = !ex.DryRun && ex.Result.Refusal == Refusal.WrongScreen; }
        try { d2.Drag(1100, 700, 2000); } catch (TreeDriverStopException ex) { threw = threw || (!ex.DryRun && ex.Result.Refusal == Refusal.WrongScreen); }
        d2.TapNode(375, 500);
        Check(threw && pets.Inputs.Count == 0 && d2.LastTap != null && d2.LastTap.Refusal == Refusal.WrongScreen, "SafeTreeDriver: on the Pets tab a drag throws TreeDriverStopException and a tap is refused, nothing is sent");

        // dry run: the drag is recorded but the navigator must not believe the tree moved
        w.Sim.State = "tree";
        CoreEnv env3 = NewCore(w.Sim, true);
        var d3 = new SafeTreeDriver(env3.Input, "research");
        threw = false;
        try { d3.Drag(1100, 700, 2000); } catch (TreeDriverStopException ex) { threw = ex.DryRun; }
        Check(threw && env3.Input.Intended.Count == 1, "SafeTreeDriver: a dry-run drag is recorded and stops the tree code");

        // the glyph reader plug-in
        Func<Frame, Rect, Tuple<int, int>> before2 = Readers.TechPanelLevelReader;
        try
        {
            Readers.TechPanelLevelReader = null;
            ResearchTask.PlugLabelReader();
            TechPanelInfo p = Readers.TechPanel(GameFrame("OLD:tech-belt-level.png"), ocr);
            Check(p.Level == 1 && p.MaxLevel == 5, "ResearchTask: the glyph label reader is plugged into the tech panel reader (belt panel reads 1/5)");
            TechPanelInfo p3 = Readers.TechPanel(GameFrame("OLD:tech-research-timer.png"), ocr);
            Check(p3.Level == 3 && p3.MaxLevel == 5, "ResearchTask: the plugged reader reads 3/5 on the timer panel");
            Func<Frame, Rect, Tuple<int, int>> mine = Readers.TechPanelLevelReader;
            ResearchTask.PlugLabelReader();
            Check(ReferenceEquals(mine, Readers.TechPanelLevelReader), "ResearchTask: plugging twice changes nothing");
        }
        finally { Readers.TechPanelLevelReader = before2; }
    }

    // ================================================================================================ research

    [TestGroup("TasksCoreResearchRoot")]
    static void TasksCoreResearchRootTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: core task tests skipped"); return; }
        Func<Frame, Rect, Tuple<int, int>> plugBefore = Readers.TechPanelLevelReader;
        try
        {
            // the synthetic root frames read as intended
            TechRootInfo idle = Readers.TechRoot(RootIdle(), ocr);
            Check(idle.Cards[0].Name == "Forge" && idle.Cards[0].Percent == 50.9 && !idle.Cards[0].Researching && !idle.Cards[0].Complete && idle.Potions == 823, "Research fixtures: the idle root shows Forge 50.9% without a timer, 823 potions (" + idle.Cards[0] + " text [" + idle.Cards[0].Text + "] potions " + idle.Potions + ")");
            TechRootInfo pt = Readers.TechRoot(RootPowerTimer(), ocr);
            Check(pt.Cards[1].Researching && !pt.Cards[0].Researching && pt.Cards[1].Remaining == new TimeSpan(1, 17, 0, 0), "Research fixtures: the Power card carries the running timer (" + pt.Cards[1] + ")");
            TechRootInfo done = Readers.TechRoot(RootComplete(), ocr);
            Check(done.Cards[0].Complete && !Readers.TechRoot(RootCompleteClaimed(), ocr).Cards[0].Complete, "Research fixtures: Complete is read, and gone after the claim");
            Check(Readers.TechRoot(RootWithPotions(RootIdle(), "100"), ocr).Potions == 100, "Research fixtures: the potion balance can be set (100)");

            // a timer on a card: nothing to do until it ends
            {
                ResearchWorld w = NewResearchWorld(RootForgeTimer());
                CoreEnv env = NewResearchEnv(w);
                var task = new ResearchTask();
                TaskOutcome o = task.Run(env.Ctx);
                ResearchStatus rs = env.Ctx.Knowledge.Research;
                Check(task.Id == "research" && o.Status == TaskStatus.NothingToDo && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - env.Sim.Clock.Now - new TimeSpan(1, 17, 0, 0)).TotalMinutes) < 3, "Research: a running timer is NothingToDo until it ends, NextDue = now + 1d 17h (" + o.Summary + ")");
                Check(rs != null && rs.Active && rs.Tree == "forge" && rs.DoneUtc == o.NextDueUtc && rs.TreePercent.Count == 3 && Math.Abs(rs.TreePercent["forge"] - 50.9) < 0.01, "Research: Knowledge.Research is Active with the Forge tree, DoneUtc and the card percentages");
                Check(Join(env.Taps) == "Nav.Panel > Nav.ClosePanel" && w.Sim.State == "home", "Research: only the way in and out is tapped (" + Join(env.Taps) + ")");
                TasksSafe("Research (timer)", env);
            }

            // maintenance / unknown blockers
            {
                var maintenance = Frame.FromPng(Path.Combine(oldFixtures, "maintenance-announcement-before.png"));
                CoreEnv env = NewCore(new CoreSim("m").Frame("m", maintenance));
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.StopRound && env.Sim.Inputs.Count == (GameOcr() != null ? 1 : 0), "Research: the maintenance announcement is acknowledged once and, while it stays, stops the round (" + env.Sim.Inputs.Count + " input)");
            }

            // dry run: the first tap is only recorded
            {
                ResearchWorld w = NewResearchWorld(RootIdle());
                CoreEnv env = NewResearchEnv(w, true);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(w.Sim.Inputs.Count == 0 && o.Detail == "dry-run" && env.Input.Intended.Count <= 4, "Research: a dry run records the first tap, sends nothing and ends (" + Join(env.Taps) + ")");
            }
        }
        finally { Readers.TechPanelLevelReader = plugBefore; }
    }

    [TestGroup("TasksCoreResearchStart")]
    static void TasksCoreResearchStartTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: core task tests skipped"); return; }
        Func<Frame, Rect, Tuple<int, int>> plugBefore = Readers.TechPanelLevelReader;
        Readers.TechPanelLevelReader = null;
        try
        {
            // idle -> plan -> scroll to the node -> panel -> Research -> the Forge card shows the timer
            foreach (string mode in new[] { ResearchModes.First, ResearchModes.Sweep })
            {
                ResearchWorld w = NewResearchWorld(RootIdle(), RootForgeTimer());
                CoreEnv env = NewResearchEnv(w, false, s => s.Research.Goals = new List<ResearchGoal> { new ResearchGoal { Tree = TreeIds.Forge, Mode = mode } });
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                string[] taps = NonSwipe(env);
                Check(o.Status == TaskStatus.Done && o.Summary.Contains("Belt Level Up II") && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - env.Sim.Clock.Now - new TimeSpan(1, 17, 0, 0)).TotalMinutes) < 3, mode + ": research started and verified on the card (" + o.Status + ": " + o.Summary + ")");
                Check(Compact(taps) == "Nav.Panel > TechRoot.Forge > Node > TechPanel.Research > TechRoot.Back > Nav.ClosePanel", mode + ": taps are Home > panel > Forge card > node > Research > back > Home (" + Compact(taps) + ")");
                Check(w.Tapped != null && w.Tapped.Id == "power:12:0" && w.Started, mode + ": the planned node (the first non-maxed one, power:12:0) was opened and researched");
                Check(env.Input.Intended.Count(i => i.Kind == "swipe") >= 4 && env.Input.Intended.Where(i => i.Kind == "swipe").All(i => i.Name == "TechTree.Scroll" && i.X1 == 930 && i.X2 == 930), mode + ": the tree was scrolled with measured drags in the corridor x 930 (" + env.Input.Intended.Count(i => i.Kind == "swipe") + " drags)");
                ResearchStatus rs = env.Ctx.Knowledge.Research;
                TreeMap saved = env.Ctx.Knowledge.GetTreeMap("forge");
                TreeNode sn = saved == null ? null : saved.Find("power:12:0");
                Check(rs != null && rs.Active && rs.Node == "Belt Level Up II" && rs.Tree == "forge" && rs.DoneUtc == o.NextDueUtc && !string.IsNullOrEmpty(rs.Plan), mode + ": Knowledge.Research is Active with the node title and the plan (" + (rs == null ? "null" : rs.Plan) + ")");
                Check(sn != null && sn.Researching && sn.Name == "Belt Level Up II" && env.Ctx.Knowledge.Calibration != null && env.Ctx.Knowledge.Calibration.Ratios.Count > 0, mode + ": the map remembers the node as researching, its learned name and the scroll calibration");
                Check(File.Exists(Path.Combine(env.Ctx.DataFolder, "treemap-forge.json")) && File.Exists(Path.Combine(env.Ctx.DataFolder, "scroll-calibration.json")), mode + ": the map and the calibration are also saved in the task data folder");
                TasksSafe("Research start " + mode, env);
            }

            // a focus node that is maxed falls through to the next goal (Power, first available)
            {
                ResearchWorld w = NewResearchWorld(RootIdle(), RootPowerTimer());
                CoreEnv env = NewResearchEnv(w, false, s => s.Research.Goals = new List<ResearchGoal> {
                    new ResearchGoal { Tree = TreeIds.Forge, Mode = ResearchModes.Focus, FocusNode = "power:0:0" },
                    new ResearchGoal { Tree = TreeIds.Power, Mode = ResearchModes.First } }, true, true);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Done && w.Started && w.Tapped != null && w.Tapped.Id == "power:12:0" && w.OpenedCards.SequenceEqual(new[] { "forge", "power" }), "Goals: a maxed focus node falls through to the next goal, which starts research (" + o.Summary + "; cards " + string.Join(",", w.OpenedCards) + ")");
                Check(env.Ctx.Knowledge.Research.Tree == "power", "Goals: the status names the tree that was started (power)");
                TasksSafe("Research goals", env);
            }

            // every goal exhausted: Attention with a clear message (the focus node is maxed, nothing else asked)
            {
                ResearchWorld w = NewResearchWorld(RootIdle());
                CoreEnv env = NewResearchEnv(w, false, s => s.Research.Goals = new List<ResearchGoal> { new ResearchGoal { Tree = TreeIds.Forge, Mode = ResearchModes.Focus, FocusNode = "power:0:0" } });
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Attention && o.Attention != null && o.Attention.Contains("Nothing could be researched") && o.Attention.Contains("Focus node maxed") && !w.Started && o.NextDueUtc.HasValue, "Goals: nothing startable is an Attention with the reason (" + o.Attention + ")");
                Check(!env.Taps.Contains("TechPanel.Research") && env.Ctx.Knowledge.Research != null && !env.Ctx.Knowledge.Research.Active, "Goals: nothing was pressed and the status is idle");
            }

            // not enough potions: the button is grey and the cost is above the balance -> NothingToDo, 6 hours
            {
                ResearchWorld w = NewResearchWorld(RootWithPotions(RootIdle(), "100"), null, n => GreyButton(StartablePanel()));
                CoreEnv env = NewResearchEnv(w);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.NothingToDo && o.Summary.Contains("Not enough potions") && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - env.Sim.Clock.Now - ResearchTask.PotionRecheck).TotalMinutes) < 3, "Potions: a grey button with a cost above the balance is NothingToDo for 6 hours (" + o.Summary + ")");
                Check(!env.Taps.Contains("TechPanel.Research") && !w.Started, "Potions: the Research button is not pressed");
            }
            // a startable panel whose cost is above the balance is not pressed either
            {
                ResearchWorld w = NewResearchWorld(RootWithPotions(RootIdle(), "100"));
                CoreEnv env = NewResearchEnv(w);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.NothingToDo && !env.Taps.Contains("TechPanel.Research") && !w.Started, "Potions: a blue button costing 199 with 100 potions is not pressed (" + o.Summary + ")");
            }

            // a grey node although the potions would do: it is locked, remembered, and the next node of the sweep is tried
            {
                ResearchWorld w = NewResearchWorld(RootIdle(), RootForgeTimer(), n => n.Id == "power:12:0" ? GreyButton(StartablePanel()) : StartablePanel());
                CoreEnv env = NewResearchEnv(w, false, s => s.Research.Goals = new List<ResearchGoal> { new ResearchGoal { Tree = TreeIds.Forge, Mode = ResearchModes.Sweep } });
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                TreeMap saved = env.Ctx.Knowledge.GetTreeMap("forge");
                Check(o.Status == TaskStatus.Done && w.Started && w.Tapped.Id != "power:12:0" && w.Tapped.Level == 1, "Locked: a grey node with enough potions is skipped, the next level-1 node is researched (" + (w.Tapped == null ? "none" : w.Tapped.Id) + ": " + o.Summary + ")");
                TreeNode locked = saved == null ? null : saved.Find("power:12:0");
                Check(locked != null && locked.Locked, "Locked: the map remembers the node as locked");
                Check(NonSwipe(env).Count(t => t.StartsWith("TechTree.Node@", StringComparison.Ordinal)) == 2 && NonSwipe(env).Count(t => t == "TechPanel.Close") == 1 && NonSwipe(env).Count(t => t == "TechPanel.Research") == 1, "Locked: two nodes opened, the first closed again, Research pressed once (" + Compact(NonSwipe(env)) + ")");
            }

            // another research is running according to the game, but no card shows a timer
            {
                ResearchWorld w = NewResearchWorld(RootIdle(), null, n => GameFrame("33-tech-node-panel-locked.png"));
                CoreEnv env = NewResearchEnv(w);
                TreeMap level0 = SeedMap("forge");
                level0.Find("power:12:0").Level = 0;   // the capture's panel reads 0/5
                env.Ctx.Knowledge.SetTreeMap("forge", level0);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Attention && o.Attention.Contains("another technology") && !env.Taps.Contains("TechPanel.Research") && o.DiagnosticFile != null && File.Exists(o.DiagnosticFile), "Busy: 'Another technology is already being researched' without a card timer is an Attention with a saved frame (" + o.Summary + ")");
            }
        }
        finally { Readers.TechPanelLevelReader = plugBefore; }
    }

    [TestGroup("TasksCoreResearchUnknown")]
    static void TasksCoreResearchUnknownTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: core task tests skipped"); return; }
        Func<Frame, Rect, Tuple<int, int>> plugBefore = Readers.TechPanelLevelReader;
        Readers.TechPanelLevelReader = null;
        try
        {
            // a panel that is nothing we know (no button): no tap on it except the close X, an Attention and a saved frame
            {
                Frame unknown = Edited(StartablePanel(), f => f.Fill(new Rect(380, 1030, 320, 170), 255, 255, 255));
                ResearchWorld w = NewResearchWorld(RootIdle(), null, n => unknown);
                CoreEnv env = NewResearchEnv(w);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Attention && o.DiagnosticFile != null && File.Exists(o.DiagnosticFile) && !w.Started, "Unknown panel: Attention with a saved frame (" + o.Status + ": " + o.Summary + ")");
                Check(!env.Taps.Contains("TechPanel.Research") && !env.Taps.Contains("TechPanel.Claim"), "Unknown panel: neither Research nor Claim is pressed (" + Compact(NonSwipe(env)) + ")");
                TasksSafe("Research unknown panel", env);
            }

            // the panel of a node that researches itself: Skip (gems) and Cancel are never touched
            {
                ResearchWorld w = NewResearchWorld(RootIdle(), null, n => BusyPanel());
                CoreEnv env = NewResearchEnv(w);
                Check(new ScreenClassifier(ocr).Classify(BusyPanel()).Id == ScreenId.TechPanel, "Busy panel fixture is recognised as a tech panel");
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Attention && o.Attention.Contains("Skip") && !w.Started, "Busy node panel (Skip / Cancel): Attention, nothing pressed (" + o.Status + ": " + o.Summary + ")");
                Check(env.Taps.All(t => t != "TechPanel.Research" && t != "TechPanel.Claim"), "Busy node panel: no Research and no Claim tap (" + Compact(NonSwipe(env)) + ")");
                TasksSafe("Research busy panel", env);
            }

            // a panel with a pink gem mark on the button never gets a tap
            {
                Frame gem = Edited(StartablePanel(), f => { for (int y = 1050; y < 1090; y++) for (int x = 470; x < 510; x++) f.SetPx(x, y, 235, 60, 130); });
                ResearchWorld w = NewResearchWorld(RootIdle(), null, n => gem);
                CoreEnv env = NewResearchEnv(w);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Attention && !env.Taps.Contains("TechPanel.Research") && !w.Started, "Gem mark on the button: never pressed (" + o.Status + ")");
            }

            // identity: the panel title disagrees with the stored name -> rescan once, then pause
            {
                ResearchWorld w = NewResearchWorld(RootIdle());
                CoreEnv env = NewResearchEnv(w);
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Name = "Completely Different Node";
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Attention && o.Attention.Contains("does not match") && !w.Started && !env.Taps.Contains("TechPanel.Research"), "Mismatch: a panel title that is not the planned node is rescanned once, then research pauses (" + o.Status + ": " + o.Summary + ")");
                Check(NonSwipe(env).Count(t => t == "TechPanel.Close") >= 2, "Mismatch: the wrong panel was closed each time (" + Compact(NonSwipe(env)) + ")");
                Check(env.Logs.Any(l => l.Contains("surveyed")), "Mismatch: the rescan went through the safe driver (full survey logged)");
                TasksSafe("Research mismatch", env);
            }

            // no map at all: the tree is surveyed first (through SafeInput), published, then the plan runs
            {
                ResearchWorld w = NewResearchWorld(RootIdle(), RootForgeTimer());
                CoreEnv env = NewResearchEnv(w, false, null, false, false);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                TreeMap map = env.Ctx.Knowledge.GetTreeMap("forge");
                Check(map != null && map.Nodes.Count >= 40, "Survey: without a stored map the tree is surveyed and published (" + (map == null ? 0 : map.Nodes.Count) + " nodes)");
                Check(o.Status == TaskStatus.Done && w.Started && w.Tapped != null && w.Tapped.Id == "power:12:0", "Survey: and the first available node is then researched (" + o.Summary + ")");
                Check(env.Ctx.Knowledge.Calibration != null && env.Ctx.Knowledge.Calibration.Ratios.Count >= 10, "Survey: the learned scroll calibration is published");
                TasksSafe("Research survey", env);
            }

            // a stored map older than two days is surveyed again before it is trusted
            {
                ResearchWorld w = NewResearchWorld(RootIdle(), RootForgeTimer());
                CoreEnv env = NewResearchEnv(w);
                TreeMap old = SeedMap("forge");
                old.SurveyedUtc = env.Sim.Clock.Now.AddDays(-3);
                env.Ctx.Knowledge.SetTreeMap("forge", old);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                TreeMap now = env.Ctx.Knowledge.GetTreeMap("forge");
                Check(o.Status == TaskStatus.Done && env.Logs.Any(l => l.Contains("surveyed")) && now.SurveyedUtc > old.SurveyedUtc.AddDays(2), "Survey: a three-day-old map is surveyed again before planning (" + o.Summary + ")");
            }
        }
        finally { Readers.TechPanelLevelReader = plugBefore; }
    }

    [TestGroup("TasksCoreResearchClaim")]
    static void TasksCoreResearchClaimTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: core task tests skipped"); return; }
        Func<Frame, Rect, Tuple<int, int>> plugBefore = Readers.TechPanelLevelReader;
        Readers.TechPanelLevelReader = null;
        try
        {
            Frame claimFixture = ClaimPanel("Claim");
            TechPanelInfo ci = Readers.TechPanel(claimFixture, ocr);
            Check(new ScreenClassifier(ocr).Classify(claimFixture).Id == ScreenId.TechPanel, "Claim fixture: recognised as a tech panel");

            // a finished research: claim it (verified Claim button), then start the next one in the same run
            {
                Frame fixture = TreeFixture("fm-power-complete.png");
                ResearchWorld w = NewResearchWorld(RootComplete(), RootForgeTimer(), null);
                w.RootClaimed = null;
                // after the claim the Forge card is idle; after Research it shows the timer
                Frame idleAfter = RootCompleteClaimed();
                w.Panel = n => w.Claimed ? StartablePanel() : ClaimPanel("Claim");
                w.TreeOverlay = g =>
                {
                    if (w.Claimed) return;
                    int sy = 2881 - w.View.TrueOffset;   // power:12:0
                    if (sy > 330 && sy < 1480) CopyRegion(g, fixture, new Rect(450, 950, 180, 210), 375 - 540, sy - 1022);
                };
                w.Root = RootComplete();
                var sim = w.Sim;
                // the root reads Complete until claimed, then idle, then the timer once Research was pressed
                sim.Frame("root", () => w.Started ? RootForgeTimer() : w.Claimed ? idleAfter : RootComplete());
                w.PanelIsClaim = () => !w.Claimed;
                CoreEnv env = NewResearchEnv(w);
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Researching = true;
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(w.Claimed && w.Started && o.Status == TaskStatus.Done, "Claim: the finished research is claimed, then the next one started in the same run (" + o.Status + ": " + o.Summary + ")");
                string compact = Compact(NonSwipe(env));
                Check(compact == "Nav.Panel > TechRoot.Forge > Node > TechPanel.Claim > TechRoot.Back > TechRoot.Forge > Node > TechPanel.Research > TechRoot.Back > Nav.ClosePanel", "Claim: Home > Forge card > finished node > Claim > root > Forge card > node > Research > root > Home (" + compact + ")");
                Check(env.Taps.Count(t => t == "TechPanel.Claim") == 1 && env.Taps.Count(t => t == "TechPanel.Research") == 1, "Claim: Claim and Research are pressed once each");
                TasksSafe("Research claim", env);
            }

            // a Complete panel whose button does not read Claim/Collect is not pressed: Attention + a frame
            {
                Frame odd = ClaimPanel("Okay");
                ResearchWorld w = NewResearchWorld(RootComplete(), null, n => odd);
                Frame fixture = TreeFixture("fm-power-complete.png");
                w.TreeOverlay = g => { int sy = 2881 - w.View.TrueOffset; if (sy > 330 && sy < 1480) CopyRegion(g, fixture, new Rect(450, 950, 180, 210), 375 - 540, sy - 1022); };
                w.PanelIsClaim = () => true;
                CoreEnv env = NewResearchEnv(w);
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Researching = true;
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Attention && o.DiagnosticFile != null && File.Exists(o.DiagnosticFile) && !w.Claimed && !env.Taps.Contains("TechPanel.Claim"), "Claim: a button that does not read Claim/Collect is not pressed, Attention with a saved frame (" + o.Status + ": " + o.Summary + ")");
                TasksSafe("Research claim unverified", env);
            }

            // the card says Complete but the panel shows the plain Research button: nothing is pressed
            {
                ResearchWorld w = NewResearchWorld(RootComplete(), null, n => StartablePanel());
                Frame fixture = TreeFixture("fm-power-complete.png");
                w.TreeOverlay = g => { int sy = 2881 - w.View.TrueOffset; if (sy > 330 && sy < 1480) CopyRegion(g, fixture, new Rect(450, 950, 180, 210), 375 - 540, sy - 1022); };
                CoreEnv env = NewResearchEnv(w);
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Researching = true;
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Attention && !w.Started && !w.Claimed && !env.Taps.Contains("TechPanel.Research") && !env.Taps.Contains("TechPanel.Claim"), "Claim: a Complete card with a normal Research panel is not acted on (" + o.Status + ")");
            }
        }
        finally { Readers.TechPanelLevelReader = plugBefore; }
    }

    // ================================================================================================ review regressions

    /// <summary>A device that loses the connection at its n-th capture (a DeviceException from then on for <paramref name="failures"/> captures).</summary>
    sealed class FlakyDevice : IDevice
    {
        readonly IDevice inner; readonly int failAt, failures; int captures;
        public FlakyDevice(IDevice inner, int failAt, int failures) { this.inner = inner; this.failAt = failAt; this.failures = failures; }
        public Frame Capture()
        {
            captures++;
            if (captures >= failAt && captures < failAt + failures) throw new DeviceException("the connection dropped (test)");
            return inner.Capture();
        }
        public void Tap(int x, int y) { inner.Tap(x, y); }
        public void Swipe(int x1, int y1, int x2, int y2, int ms) { inner.Swipe(x1, y1, x2, y2, ms); }
        public void Key(int code) { inner.Key(code); }
        public string Shell(string cmd) { return inner.Shell(cmd); }
        public bool IsGameForeground() { return inner.IsGameForeground(); }
        public string ForegroundPackage() { return inner.ForegroundPackage(); }
        public void LaunchGame() { inner.LaunchGame(); }
        public void StopGame() { inner.StopGame(); }
    }

    [TestGroup("TasksCoreReview")]
    static void TasksCoreReviewTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: core task tests skipped"); return; }
        string[] full = { "Nav.Panel", "Pets.LeftSlot", "EggPopup.Hatch", "PetReveal.Dismiss", "Pets.LeftSlot", "EggPopup.Hatch", "Pets.RightSlot", "EggPopup.Hatch", "PetReveal.Dismiss", "Pets.RightSlot", "EggPopup.Hatch", "Nav.ClosePanel" };

        // the reveal fades out slowly: the first looks after the tap still show it. One tap per reveal, and no tap on the Pets page afterwards.
        {
            CoreSim sim = EggSim(HomeFrame).LinkDelayed(RevealA, Catalog.PetReveal.Dismiss, PetsLeftEmpty, 3).LinkDelayed(RevealC, Catalog.PetReveal.Dismiss, RightEmpty, 3);
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.Done && env.Taps.SequenceEqual(full), "Review eggs: a slowly fading reveal is dismissed once (" + o.Status + ": " + o.Summary + "; " + Join(env.Taps) + ")");
            Check(env.Sim.State == HomeFrame, "Review eggs: and the game ends on Home");
            TasksSafe("Review eggs (slow reveal)", env);
        }

        // the reveal never goes away: at most three taps on it, then a non-Done outcome
        {
            CoreSim sim = EggSim(HomeFrame).Link(RevealA, Catalog.PetReveal.Dismiss, RevealA);
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(env.Taps.Count(t => t == "PetReveal.Dismiss") <= 3 && !o.Ok, "Review eggs: a reveal that stays gets at most three taps (" + env.Taps.Count(t => t == "PetReveal.Dismiss") + ", " + o.Status + ")");
            TasksSafe("Review eggs (stuck reveal)", env);
        }

        // Hatch does nothing: it is pressed once, then the task stops and says so
        {
            CoreSim sim = EggSim(HomeFrame).Link(EggReadyPopup, Catalog.EggPopup.Hatch, EggReadyPopup);
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(env.Taps.Count(t => t == "EggPopup.Hatch") == 1 && !o.Ok, "Review eggs: a Hatch that changes nothing is pressed once (" + env.Taps.Count(t => t == "EggPopup.Hatch") + ", " + o.Status + ")");
            TasksSafe("Review eggs (dead Hatch)", env);
        }

        // the connection drops at every point of the egg cycle and the own-card read: an outcome, never an exception, never a bad tap
        {
            int[] points = { 1, 2, 3, 4, 6, 9, 12, 16, 22, 30, 45, 70 };
            foreach (string which in new[] { "eggs", "ownCard" })
                foreach (int at in points)
                {
                    CoreSim sim = which == "eggs" ? EggSim(HomeFrame) : OwnCardSim();
                    TestClock clock = sim.Clock;
                    var input = new SafeInput(new FlakyDevice(sim, at, 6), ocr, clock, ms => { clock.Now = clock.Now.AddMilliseconds(ms); });
                    input.DiagnosticsFolder = Path.Combine(scratch, "diagnostics-core-flaky");
                    var ctx = new TaskContext { Input = input, Nav = new Navigator(input), Ocr = ocr, Clock = clock, Settings = new AutomationSettings(), Knowledge = new Knowledge(), Sleep = ms => { clock.Now = clock.Now.AddMilliseconds(ms); } };
                    ITask task = which == "eggs" ? (ITask)new EggTask() : new OwnCardTask();
                    TaskOutcome o = null; bool threw = false;
                    try { o = task.Run(ctx); } catch (Exception) { threw = true; }
                    bool bad = input.Intended.Any(i => Catalog.Forbidden(i.Screen).Any(z => z.Rect.Contains(i.X1, i.Y1)) || NeverTapped.IsMatch(i.Name));
                    Check(!threw && o != null && !bad, "Review " + which + ": a dropped connection at capture " + at + " gives an outcome (" + (o == null ? "none" : o.Status.ToString()) + "), no exception, no forbidden tap");
                }
        }

        // pure noise on the screen: every task ends without a single input
        {
            var rnd = new Random(5);
            byte[] bytes = new byte[1080 * 1920 * 4];
            rnd.NextBytes(bytes);
            for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
            var noise = new Frame(1080, 1920, bytes);
            foreach (ITask task in new ITask[] { new RewardsTask(), new EggTask(), new ResearchTask(), new OwnCardTask() })
            {
                CoreEnv env = NewCore(new CoreSim("n").Frame("n", noise));
                TaskOutcome o = task.Run(env.Ctx);
                Check(env.Sim.Inputs.Count == 0 && !o.Ok, task.Id + ": an unrecognisable screen means no input at all (" + o.Status + ")");
            }
        }

        // cancelled in the middle of the egg cycle: it stops soon and does not throw
        {
            CoreSim sim = EggSim(HomeFrame);
            CoreEnv env = NewCore(sim);
            var cts = new System.Threading.CancellationTokenSource();
            env.Ctx.Cancel = cts.Token;
            env.Ctx.Sleep = ms => { sim.Clock.Now = sim.Clock.Now.AddMilliseconds(ms); if (sim.Inputs.Count >= 2) cts.Cancel(); };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(env.Sim.Inputs.Count <= 4 && o != null, "Review eggs: cancelling after the second input stops the cycle (" + env.Sim.Inputs.Count + " inputs)");
            TasksSafe("Review eggs (cancel)", env);
        }

        // the slot label lags behind the game after Hatch (still "Empty" for a moment): the published picture must be the settled one
        {
            int lag = 0;
            CoreSim sim = EggSim(RightEmpty)
                .Frame("lag", () => ++lag > 5 ? GameFrame(BothStarted) : GameFrame(RightEmpty))
                .Link(RightEmptyPopup, Catalog.EggPopup.Hatch, "lag").Link("lag", Catalog.Nav.ClosePanel, HomeFrame).Link("lag", Catalog.Pets.RightSlot, RightEmptyPopup);
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Check(o.Status == TaskStatus.Done && e != null && e.Right.State == "hatching" && e.Right.ReadyUtc.HasValue && env.Taps.Count(t => t == "EggPopup.Hatch") == 1, "Review eggs: a slot label that lags behind a started egg is waited out before the status is published (" + o.Status + ": " + (e == null ? "no status" : e.Right.State) + "; " + Join(env.Taps) + ")");
            TasksSafe("Review eggs (lagging label)", env);
        }

        // an 'empty' slot whose popup turns out to be hatching already (the label was late) is closed without an Attention
        {
            Frame hatching = Edited(GameFrame(EggReadyPopup), f => { f.Fill(new Rect(440, 1065, 200, 45), 20, 100, 240); });
            hatching = PaintText(hatching, new Rect(480, 1070, 120, 36), "52%", Color.FromArgb(20, 100, 240), Color.White, 26f);
            EggInfo hi = Readers.EggPopup(hatching, ocr);
            Check(hi.Kind == EggPopupKind.HatchingEgg, "Review fixture: the edited popup reads as a hatching egg (" + hi.Kind + ")");
            CoreSim sim = EggSim(PetsLeftEmpty).Frame("hatching", hatching).Link(PetsLeftEmpty, Catalog.Pets.LeftSlot, "hatching").Link("hatching", Catalog.EggPopup.Close, PetsLeftEmpty);
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(o.Status != TaskStatus.Attention && !env.Taps.Take(4).Contains("EggPopup.Hatch"), "Review eggs: an 'empty' slot that shows a hatching egg is closed, no Attention (" + o.Status + ": " + o.Summary + "; " + Join(env.Taps) + ")");
            TasksSafe("Review eggs (hatching in empty slot)", env);
        }

        // a claim in the Forge tree while the goals are about the Power tree: the stored Forge map is marked for a new survey (not trusted any more)
        {
            Func<Frame, Rect, Tuple<int, int>> plugBefore = Readers.TechPanelLevelReader;
            Readers.TechPanelLevelReader = null;
            try
            {
                Frame fixture = TreeFixture("fm-power-complete.png");
                ResearchWorld w = NewResearchWorld(RootComplete(), null, null);
                w.Panel = n => w.Claimed ? StartablePanel() : ClaimPanel("Claim");
                w.TreeOverlay = g =>
                {
                    if (w.Claimed) return;
                    int sy = 2881 - w.View.TrueOffset;   // power:12:0
                    if (sy > 330 && sy < 1480) CopyRegion(g, fixture, new Rect(450, 950, 180, 210), 375 - 540, sy - 1022);
                };
                Frame idleAfter = RootCompleteClaimed();
                w.Sim.Frame("root", () => w.Started ? RootPowerTimer() : w.Claimed ? idleAfter : RootComplete());
                w.PanelIsClaim = () => !w.Claimed;
                CoreEnv env = NewResearchEnv(w, false, s => s.Research.Goals = new List<ResearchGoal> { new ResearchGoal { Tree = TreeIds.Power, Mode = ResearchModes.First } });
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Researching = true;
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                TreeMap forge = env.Ctx.Knowledge.GetTreeMap("forge");
                Check(w.Claimed && forge != null && env.Sim.Clock.Now - forge.SurveyedUtc > ResearchTask.MapMaxAge, "Review research: after a claim the stored map of that tree is due for a new survey (" + o.Status + ": " + o.Summary + ")");
                Check(TreeMap.FromJson(forge.ToJson()).SurveyedUtc < env.Sim.Clock.Now - ResearchTask.MapMaxAge, "Review research: and it stays due after the JSON round trip");
                TasksSafe("Review research (claim, other goal)", env);
            }
            finally { Readers.TechPanelLevelReader = plugBefore; }
        }

        // a settings snapshot with missing sections is repaired instead of failing the task
        {
            CoreEnv env = NewCore(new CoreSim(HomeFrame).Link(HomeFrame, Catalog.Home.OfflineHammer, "00-launch.png").Link("00-launch.png", Catalog.OfflineReward.Close, HomeFrame).Link("00-launch.png", Catalog.OfflineReward.Collect, "01-home.png").Link("01-home.png", Catalog.OfflineReward.Close, HomeFrame));
            env.Ctx.Settings.Rewards = null; env.Ctx.Settings.OwnCard = null; env.Ctx.Settings.Research = null;
            TaskOutcome o = new RewardsTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.Done || o.Status == TaskStatus.NothingToDo, "Review: a snapshot without the Rewards section still runs the rewards task (" + o.Status + ": " + o.Summary + ")");
            env.Ctx.Settings = null;
            o = new RewardsTask().Run(env.Ctx);
            Check(o.Status != TaskStatus.Failed, "Review: a null settings snapshot is replaced by the defaults (" + o.Status + ")");
        }
    }
}
