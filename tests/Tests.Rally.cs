using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 0.6.13 (the owner, 2026-12-03): "Can we have AA auto help with rallies, too?", "it can hit the collect all button if it's present, too", "I can only join one
// rally at a time. So prefer ones with lower timers". The captures are the live run of 2026-12-03 12:51..12:53 on Pie64_2 (research\live-w49\rally): the
// rally icon on Home, the Rallies list with an open rally (Join, 17 s left), the same rally joined (red Leave, 7 s left), finished (Success!, Dismiss, a
// reward row with Collect and Collect All), after Collect All, after Dismiss (empty), and Home again. Nothing here touches an emulator.
public static partial class Tests
{
    const string RallyHome = "RALLY:01-home-rally.png", RallyOpen = "RALLY:02-rallies.png", RallyJoined = "RALLY:05-after-join.png", RallyFinished = "RALLY:07-finish-1.png",
        RallyCollected = "RALLY:03-after-collect-all.png", RallyEmpty = "RALLY:04-after-dismiss-1.png", RallyHomeAfter = "RALLY:06-home-after.png", RallyHomeBefore = "RALLY:periodic/1245.png";

    /// <summary>
    /// A text recogniser for the rally captures: each frame (by reference) says its words at points, as Windows OCR reads the white button labels and the
    /// "Rallying..." line. Any other frame reads nothing.
    /// </summary>
    sealed class RallyOcr : IOcr
    {
        readonly List<Tuple<Frame, int, int, string>> words = new List<Tuple<Frame, int, int, string>>();
        public RallyOcr Say(Frame f, int x, int y, string text) { words.Add(Tuple.Create(f, x, y, text)); return this; }
        public OcrLine[] Read(Frame f, Rect r, int upscale = 2) { return Read(f, r, upscale, OcrPreprocess.None); }
        public OcrLine[] Read(Frame f, Rect r, int upscale, OcrPreprocess preprocess)
        {
            return words.Where(w => ReferenceEquals(w.Item1, f) && r.Contains(w.Item2, w.Item3))
                .Select(w => new OcrLine(w.Item4, new Rect(w.Item2 - 30, w.Item3 - 12, 60, 24), new OcrWord[0])).ToArray();
        }
    }

    /// <summary>The rally frames with what OCR reads on them (button words at their faces, timers on the cards' green bands).</summary>
    sealed class RallyWorld
    {
        public readonly Frame Home = GameFrame(RallyHome), Open = GameFrame(RallyOpen), Joined = GameFrame(RallyJoined), Finished = GameFrame(RallyFinished),
            Collected = GameFrame(RallyCollected), Empty = GameFrame(RallyEmpty), HomeAfter = GameFrame(RallyHomeAfter);
        public readonly RallyOcr Ocr = new RallyOcr();
        public RallyWorld()
        {
            Ocr.Say(Open, 845, 452, "Join").Say(Open, 830, 274, "Rallying... 17s");
            Ocr.Say(Joined, 845, 452, "Leave").Say(Joined, 830, 274, "Rallying... 7s");
            Ocr.Say(Finished, 954, 67, "Collect All").Say(Finished, 848, 245, "Collect").Say(Finished, 845, 630, "Dismiss");
            Ocr.Say(Collected, 845, 452, "Dismiss");
        }
    }

    [TestGroup("Rally")]
    static void RallyScreenTests()
    {
        var cls = new ScreenClassifier();
        Func<string, Classification> classify = n => cls.Classify(GameFrame(n));

        // ---- the screens
        foreach (string n in new[] { RallyHome, RallyHomeAfter, RallyHomeBefore })
        {
            Classification c = classify(n);
            Check(c.Id == ScreenId.Home && c.Confidence >= ScreenClassifier.Trusted, n + " is Home (" + c + ")");
        }
        foreach (string n in new[] { RallyOpen, RallyJoined, RallyFinished, RallyCollected, RallyEmpty })
        {
            Classification c = classify(n);
            Check(c.Id == ScreenId.ClanRallies && c.Confidence >= ScreenClassifier.Trusted, n + " is the Rallies list (" + c + ")");
        }
        Check(Catalog.CloseTargetOf(ScreenId.ClanRallies) == Catalog.ClanRallies.Close && Catalog.ClanOtherTab.MembersTab.BelongsTo(ScreenId.ClanRallies)
            && Catalog.ClanOtherTab.WarTab.BelongsTo(ScreenId.ClanRallies), "The Rallies list is left by the clan X, and its Members and War tabs work as on any clan page");
        {
            // the Missions half of the switch selected (its other sub-page) is not the Rallies list
            Frame missions = GameFrame(RallyOpen);
            missions.Fill(Layout.RalliesSwitchOn, 20, 22, 30);
            missions.Fill(Layout.RalliesSwitchOff, 0, 93, 255);
            Classification c = cls.Classify(missions);
            Check(c.Id == ScreenId.ClanOtherTab, "The Missions sub-page (left half of the switch blue) stays a ClanOtherTab (" + c + ")");
        }

        // ---- the rally icon on Home
        RallyIconInfo icon = Readers.HomeRallyIcon(GameFrame(RallyHome));
        Check(icon.Found && Math.Abs(icon.TapX - 81) <= 12 && Math.Abs(icon.TapY - 572) <= 15, "The rally icon is found by its red dot and the people under it (" + icon + ")");
        foreach (string n in new[] { RallyHomeAfter, RallyHomeBefore, "W49C:07-home.png", "W49C:04-home.png" })
        {
            RallyIconInfo none = Readers.HomeRallyIcon(GameFrame(n));
            Check(!none.Found, n + ": no rally icon (the offline hammer's red dot is not one) (" + none + ")");
        }
        {
            // the icon lower in the column (another event icon above it moved it down): still found, the tap follows it
            Frame moved = GameFrame(RallyHomeAfter);
            Frame src = GameFrame(RallyHome);
            for (int y = 505; y < 650; y++)
                for (int x = 20; x < 150; x++)
                {
                    var p = src.Px(x, y);
                    moved.SetPx(x, y + 150, p.r, p.g, p.b);
                }
            RallyIconInfo low = Readers.HomeRallyIcon(moved);
            Check(low.Found && Math.Abs(low.TapY - (icon.TapY + 150)) <= 3, "The icon is found wherever it sits in the column (" + low + ")");
        }

        // ---- the buttons (pixels only)
        Func<string, List<RallyButton>> faces = n => Readers.RallyButtonFaces(GameFrame(n));
        var open = faces(RallyOpen);
        Check(open.Count == 1 && !open[0].Red && Math.Abs(open[0].Rect.Y - 412) <= 4 && Math.Abs(open[0].Rect.X - 760) <= 4 && open[0].Rect.Width >= 160,
            "The open rally has one blue button (" + string.Join(", ", open) + ")");
        var joined = faces(RallyJoined);
        Check(joined.Count == 1 && joined[0].Red && joined[0].Kind == RallyButtonKind.Leave, "The joined rally shows one red button: Leave (" + string.Join(", ", joined) + ")");
        var finished = faces(RallyFinished);
        Check(finished.Count == 2 && finished.All(b => !b.Red) && Math.Abs(finished[0].Rect.Y - 211) <= 4 && Math.Abs(finished[1].Rect.Y - 590) <= 4,
            "The finished rally: the reward row's Collect and the card's Dismiss (" + string.Join(", ", finished) + ") - not the info i or the replay icon");
        Check(faces(RallyEmpty).Count == 0 && faces(RallyHome).Count == 0, "No buttons on the empty list, or on Home");
        Check(Readers.RallyCollectAllFace(GameFrame(RallyFinished)).HasValue && !Readers.RallyCollectAllFace(GameFrame(RallyOpen)).HasValue && !Readers.RallyCollectAllFace(GameFrame(RallyCollected)).HasValue,
            "Collect All is seen only while rewards wait");

        // ---- words and timers (a recogniser that answers like Windows OCR on these frames)
        var w = new RallyWorld();
        RalliesInfo ri = Readers.Rallies(w.Open, w.Ocr);
        Check(ri.Buttons.Count == 1 && ri.BestJoin != null && ri.BestJoin.Timer == TimeSpan.FromSeconds(17) && !ri.Joined, "Open: one Join with 17 s left (" + ri + ")");
        ri = Readers.Rallies(w.Joined, w.Ocr);
        Check(ri.Joined && ri.BestJoin == null && ri.Of(RallyButtonKind.Leave).First().Timer == TimeSpan.FromSeconds(7), "Joined: a Leave with 7 s left, nothing to join (" + ri + ")");
        ri = Readers.Rallies(w.Finished, w.Ocr);
        Check(ri.CollectAll != null && ri.Of(RallyButtonKind.Collect).Count() == 1 && ri.Of(RallyButtonKind.Dismiss).Count() == 1, "Finished: Collect All, a Collect and a Dismiss (" + ri + ")");
        ri = Readers.Rallies(w.Finished, null);
        Check(ri.Buttons.All(b => b.Kind == RallyButtonKind.Unknown) && ri.Buttons.Count == 3, "Without OCR every blue button stays unknown, so nothing is pressed (" + ri + ")");
        Check(Readers.RallyKindOf("join") == RallyButtonKind.Join && Readers.RallyKindOf("dismis") == RallyButtonKind.Dismiss && Readers.RallyKindOf("colect") == RallyButtonKind.Collect
            && Readers.RallyKindOf("leave") == RallyButtonKind.Unknown && Readers.RallyKindOf("buy") == RallyButtonKind.Unknown && Readers.RallyKindOf("joinnow") == RallyButtonKind.Unknown
            && Readers.RallyKindOf("coin") == RallyButtonKind.Unknown && Readers.ReadsCollectAll("collectall") && !Readers.ReadsCollectAll("collect"),
            "Words: Join, Dismiss and Collect (one slip in the long ones); anything else is not pressed");
        {
            // the lowest timer first, unread timers last
            var many = new RalliesInfo();
            many.Buttons.Add(new RallyButton { Kind = RallyButtonKind.Join, Rect = new Rect(760, 400, 170, 80), Timer = TimeSpan.FromMinutes(2) });
            many.Buttons.Add(new RallyButton { Kind = RallyButtonKind.Join, Rect = new Rect(760, 700, 170, 80) });
            many.Buttons.Add(new RallyButton { Kind = RallyButtonKind.Join, Rect = new Rect(760, 1000, 170, 80), Timer = TimeSpan.FromSeconds(40) });
            Check(many.BestJoin.Rect.Y == 1000, "Of three open rallies the one with the least time left is joined (" + many.BestJoin + ")");
        }

        // ---- taps (dry run)
        {
            var input = new SafeInput(new FakeDevice(w.Open), w.Ocr) { DryRun = true };
            RallyButton join = Readers.Rallies(w.Open, w.Ocr).BestJoin;
            InputResult r = input.Tap(Catalog.ClanRallies.Button(join), ScreenId.ClanRallies, "rallies");
            Check(r.Ok, "Join is accepted on the open rally (" + r.Reason + ")");
            Check(!input.Tap(Catalog.ClanRallies.Button(new RallyButton { Kind = RallyButtonKind.Dismiss, Rect = join.Rect }), ScreenId.ClanRallies, "rallies").Ok,
                "A Dismiss target on the Join button is refused (the word must match)");
            Check(!input.Tap(Catalog.ClanRallies.Button(join), ScreenId.ClanOtherTab, "rallies").Ok, "A rally button is refused when another screen is expected");
            Check(input.Tap(Catalog.ClanRallies.Close, ScreenId.ClanRallies, "rallies").Ok, "The clan X is accepted on the Rallies list");
            Check(!input.TapManual(300, 450).Ok && !input.TapManual(540, 70).Ok && !input.TapManual(68, 1524).Ok && !input.TapManual(420, 1488).Ok && !input.TapManual(655, 1488).Ok,
                "The card, the title, the back arrow and the Missions | Rallies switch are never pressed");
        }
        {
            var input = new SafeInput(new FakeDevice(w.Joined), w.Ocr) { DryRun = true };
            RallyButton leave = Readers.Rallies(w.Joined, w.Ocr).Of(RallyButtonKind.Leave).First();
            Check(!input.Tap(Catalog.ClanRallies.Button(leave), ScreenId.ClanRallies, "rallies").Ok, "Leave is never pressed");
            Check(!input.Tap(Catalog.ClanRallies.Button(new RallyButton { Kind = RallyButtonKind.Join, Rect = leave.Rect }), ScreenId.ClanRallies, "rallies").Ok,
                "A Join target is refused once the button turned red (Leave)");
        }
        {
            var input = new SafeInput(new FakeDevice(w.Finished), w.Ocr) { DryRun = true };
            RalliesInfo fin = Readers.Rallies(w.Finished, w.Ocr);
            InputResult all = input.Tap(Catalog.ClanRallies.Button(fin.CollectAll), ScreenId.ClanRallies, "rallies");
            InputResult col = input.Tap(Catalog.ClanRallies.Button(fin.Of(RallyButtonKind.Collect).First()), ScreenId.ClanRallies, "rallies");
            InputResult dis = input.Tap(Catalog.ClanRallies.Button(fin.Of(RallyButtonKind.Dismiss).First()), ScreenId.ClanRallies, "rallies");
            Check(all.Ok && col.Ok && dis.Ok, "Collect All, Collect and Dismiss are accepted (" + all.Reason + " / " + col.Reason + " / " + dis.Reason + ")");
            Check(!Catalog.Forbidden(ScreenId.ClanRallies).Any(z => z.Name == "GemBalance") && Catalog.Forbidden(ScreenId.ClanMembers).Any(z => z.Name == "GemBalance"),
                "Only the Rallies list (no currency bar) drops the gem balance zone, for Collect All");
        }
        {
            var noOcr = new SafeInput(new FakeDevice(w.Open), null) { DryRun = true };
            Check(!noOcr.Tap(Catalog.ClanRallies.Button(new RallyButton { Kind = RallyButtonKind.Join, Rect = open[0].Rect }), ScreenId.ClanRallies, "rallies").Ok,
                "Without text recognition no rally button is pressed");
        }
        {
            var input = new SafeInput(new FakeDevice(w.Home), null) { DryRun = true };
            Check(input.Tap(Catalog.Home.RallyIcon(icon), ScreenId.Home, "rallies").Ok, "The rally icon is accepted on Home");
            var after = new SafeInput(new FakeDevice(w.HomeAfter), null) { DryRun = true };
            Check(!after.Tap(Catalog.Home.RallyIcon(icon), ScreenId.Home, "rallies").Ok, "...and refused once the icon is gone");
            Check(!after.Tap(Catalog.Home.RallyIcon(new RallyIconInfo()), ScreenId.Home, "rallies").Ok, "A target with no icon found refuses");
        }
    }

    /// <summary>A device that moves between the rally captures as the live game did when the tapped point lands on a button.</summary>
    sealed class RallySim
    {
        public readonly FakeDevice Device = new FakeDevice();
        public readonly List<string> Taps = new List<string>();
        public readonly RallyWorld W;
        public Frame Current;
        public RallySim(RallyWorld w, Frame start)
        {
            W = w; Show(start);
            Device.OnInput = line =>
            {
                if (!line.StartsWith("tap ", StringComparison.Ordinal)) return;
                string[] p = line.Split(' ');
                int x = int.Parse(p[1]), y = int.Parse(p[2]);
                Func<int, int, int, int, bool> at = (x0, y0, x1, y1) => x >= x0 && x < x1 && y >= y0 && y < y1;
                string name = "?" + x + "," + y;
                if (Current == W.Home && at(40, 520, 130, 620)) { name = "icon"; Show(W.Open); }
                else if (Current == W.Open && at(760, 412, 930, 492)) { name = "join"; Show(W.Joined); }
                else if (Current == W.Finished && at(853, 45, 1056, 89)) { name = "collectAll"; Show(W.Collected); }
                else if (Current == W.Finished && at(766, 211, 930, 280)) { name = "collect"; }
                else if (Current == W.Collected && at(760, 412, 930, 492)) { name = "dismiss"; Show(W.Empty); }
                else if ((Current == W.Open || Current == W.Joined || Current == W.Empty || Current == W.Finished || Current == W.Collected) && at(706, 1765, 806, 1855)) { name = "x"; Show(W.HomeAfter); }
                Taps.Add(name);
            };
        }
        public void Show(Frame f) { Current = f; Device.SetFrame(f); }
    }

    static TaskContext RallyContext(RallySim sim, TestClock clock, Action<AutomationSettings> tweak = null)
    {
        var input = new SafeInput(sim.Device, sim.W.Ocr, clock, ms => { clock.Now = clock.Now.AddMilliseconds(ms); })
        {
            DiagnosticsFolder = Path.Combine(scratch, "diagnostics-rally-" + Guid.NewGuid().ToString("N").Substring(0, 6)),
        };
        var settings = new AutomationSettings();
        if (tweak != null) tweak(settings);
        settings.Normalize();
        return new TaskContext
        {
            Input = input, Nav = new Navigator(input), Ocr = sim.W.Ocr, Clock = clock, Settings = settings, Knowledge = new Knowledge(), History = new BattMemoryHistory(),
            Sleep = ms => { clock.Now = clock.Now.AddMilliseconds(ms); }, DataFolder = Path.Combine(scratch, "tasks-rally"),
        };
    }

    [TestGroup("Rally")]
    static void RallyTaskTests()
    {
        var w = new RallyWorld();
        var task = new RallyTask();
        Check(task.IsEnabled(new AutomationSettings()) && new AutomationSettings().Rallies.Join, "Rallies are on by default (they spend nothing), joining too");
        Check(TaskIds.Priority[1] == TaskIds.Rallies && TaskRegistry.CreateAll().Any(t => t.Id == TaskIds.Rallies) && TaskInfo.For(TaskIds.Rallies).Length > 0,
            "The rally task is registered right after the war clutch, with its info sentence");

        // ---- an open rally: icon, Join (17 s left), the list shows Leave (7 s), the clan X
        {
            var clock = new TestClock();
            var sim = new RallySim(w, w.Home);
            TaskOutcome o = task.Run(RallyContext(sim, clock));
            Check(o.Status == TaskStatus.Done && sim.Taps.SequenceEqual(new[] { "icon", "join", "x" }) && sim.Current == w.HomeAfter,
                "Open rally: the icon, Join, then the clan X back to Home (" + string.Join(" ", sim.Taps) + ": " + o.Summary + ")");
            Check(o.NoRandomWait && !o.WatchOnly && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - clock.Now).TotalSeconds - (7 + RallyTask.AfterEnd.TotalSeconds)) <= 2,
                "...and it comes back as the joined rally ends, with no random wait (" + o.NextDueUtc + " vs " + clock.Now + ")");
            Check(o.Summary.IndexOf("joined a rally", StringComparison.OrdinalIgnoreCase) >= 0 && o.Summary.Contains("7s left"), "...saying so (" + o.Summary + ")");
        }
        // ---- the rally finished: Collect All, Dismiss, empty list, the clan X
        {
            var clock = new TestClock();
            var sim = new RallySim(w, w.Finished);
            TaskOutcome o = task.Run(RallyContext(sim, clock));
            Check(o.Status == TaskStatus.Done && sim.Taps.SequenceEqual(new[] { "collectAll", "dismiss", "x" }) && sim.Current == w.HomeAfter,
                "Finished rally (list already open): Collect All, Dismiss, then the X (" + string.Join(" ", sim.Taps) + ": " + o.Summary + ")");
            Check(o.WatchOnly && o.NextDueUtc.HasValue && o.NextDueUtc.Value - clock.Now >= RallyTask.Recheck - TimeSpan.FromMinutes(1), "...and with nothing joined it waits for the icon (" + o.NextDueUtc + ")");
        }
        // ---- joining off: the open rally is left alone
        {
            var clock = new TestClock();
            var sim = new RallySim(w, w.Home);
            TaskOutcome o = task.Run(RallyContext(sim, clock, a => a.Rallies.Join = false));
            Check(o.Status == TaskStatus.NothingToDo && sim.Taps.SequenceEqual(new[] { "icon", "x" }) && o.Summary.Contains("joining is off"),
                "Joining off: the list is opened and closed, nothing joined (" + string.Join(" ", sim.Taps) + ": " + o.Summary + ")");
        }
        // ---- already in a rally: Join is never pressed
        {
            var clock = new TestClock();
            var sim = new RallySim(w, w.Joined);
            TaskOutcome o = task.Run(RallyContext(sim, clock));
            Check(sim.Taps.SequenceEqual(new[] { "x" }) && o.NextDueUtc.HasValue && (o.NextDueUtc.Value - clock.Now).TotalSeconds < 30, "In a rally already: only the X, and back when it ends (" + string.Join(" ", sim.Taps) + ": " + o.Summary + ")");
        }
        // ---- no icon on Home: nothing is tapped
        {
            var clock = new TestClock();
            var sim = new RallySim(w, w.HomeAfter);
            TaskOutcome o = task.Run(RallyContext(sim, clock));
            Check(o.Status == TaskStatus.NothingToDo && sim.Taps.Count == 0 && o.NoRandomWait, "No rally icon: nothing tapped (" + o.Summary + ")");
        }
        // ---- without OCR nothing on the list is pressed
        {
            var clock = new TestClock();
            var sim = new RallySim(w, w.Open);
            TaskContext ctx = RallyContext(sim, clock);
            ctx.Ocr = null;
            ctx.Input = new SafeInput(sim.Device, null, clock, ms => { clock.Now = clock.Now.AddMilliseconds(ms); }) { DiagnosticsFolder = Path.Combine(scratch, "diagnostics-rally-noocr") };
            ctx.Nav = new Navigator(ctx.Input);
            TaskOutcome o = task.Run(ctx);
            Check(sim.Taps.SequenceEqual(new[] { "x" }) && o.Summary.Contains("could not be read"), "No OCR: the Join is left alone and the list closed (" + string.Join(" ", sim.Taps) + ": " + o.Summary + ")");
        }

        // ---- the engine's trigger rule
        DateTime now = new DateTime(2026, 12, 3, 18, 0, 0, DateTimeKind.Utc);
        Func<DateTime?, DateTime?, bool> allowed = (last, next) => EngineHost.RallyTriggerAllowed(new TaskSlot(task) { LastRunUtc = last, NextDue = next }, now);
        Check(allowed(null, null) && allowed(now.AddHours(-1), now.AddMinutes(20)) && allowed(now.AddMinutes(-5), now.AddMinutes(-1)),
            "The icon brings the task forward when it last ran long ago, or is due anyway");
        Check(!allowed(now.AddSeconds(-30), now.AddMinutes(20)), "...not within a minute of its last run");
        Check(!allowed(now.AddMinutes(-2), now.AddMinutes(2)), "...and not while it comes back by itself soon (a joined rally ending)");
        Check(EngineHost.RallyTriggerAllowed(new TaskSlot(task) { LastRunUtc = now.AddMinutes(-27), NextDue = now.AddMinutes(3), WatchOnly = true }, now),
            "...but the 30-minute look with no rally joined never holds it back (the owner, 2026-12-04: a rally missed while that look was 3 minutes away)");
        Check(!EngineHost.RallyTriggerAllowed(new TaskSlot(task) { ParkReason = "x" }, now), "...nor while parked");

        // ---- no random wait on the task's own short watch
        {
            string statePath = Path.Combine(scratch, "rally-sched-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
            var s = new Scheduler(new TestClock { Now = now }, new StateStore(statePath));
            s.SetTasks(new List<ITask> { task });
            s.NextRandom = () => 0.5;
            var a = new AutomationSettings();
            a.Rounds.RandomDelayMinMinutes = 2; a.Rounds.RandomDelayMaxMinutes = 10;
            var quiet = TaskOutcome.Done("joined", now.AddSeconds(11)); quiet.NoRandomWait = true;
            s.Apply(TaskIds.Rallies, quiet, now, a, false);
            Check(s.Peek(TaskIds.Rallies).NextDue == now.AddSeconds(11), "The scheduler adds no random wait to a NoRandomWait deadline (" + s.Peek(TaskIds.Rallies).NextDue + ")");
            var retry = TaskOutcome.Nothing("no icon yet", now + RallyTask.EndRetry); retry.NoRandomWait = true;
            s.Apply(TaskIds.Rallies, retry, now, a, false);
            Check(s.Peek(TaskIds.Rallies).NextDue == now + RallyTask.EndRetry, "...and keeps the short retry after a rally ends as it is (" + s.Peek(TaskIds.Rallies).NextDue + ")");
            // the 30-minute look with nothing joined never reopens BlueStacks nor keeps it open (0.6.13: the owner's phone sign-outs)
            var look = TaskOutcome.Nothing("no rally", now + RallyTask.Recheck); look.NoRandomWait = true; look.WatchOnly = true;
            s.Apply(TaskIds.Rallies, look, now, a, false);
            Check(s.NextDeadline(now, a) == null, "A watch-only rally look is not a deadline to reopen BlueStacks for (" + s.NextDeadline(now, a) + ")");
            Check(s.Peek(TaskIds.Rallies).WatchOnly, "...and the engine sees it as watch-only");
            s.Persist();
            var again = new Scheduler(new TestClock { Now = now }, new StateStore(statePath));
            again.SetTasks(new List<ITask> { task });
            Check(again.Peek(TaskIds.Rallies).WatchOnly && again.NextDeadline(now, a) == null, "...and it stays watch-only after a restart");
            DateTime later = now + RallyTask.Recheck + TimeSpan.FromMinutes(1);
            Check(s.DueTasks(later, a, true, TimeSpan.Zero, false).Count == 0 && s.DueTasks(later, a, true, TimeSpan.Zero, true).Count == 1,
                "...it is due only while BlueStacks is open");
            var joined = TaskOutcome.Done("joined", now + TimeSpan.FromMinutes(20)); joined.NoRandomWait = true;
            s.Apply(TaskIds.Rallies, joined, now, a, false);
            Check(s.NextDeadline(now, a) == now + TimeSpan.FromMinutes(20), "...but a joined rally's end is a real deadline (" + s.NextDeadline(now, a) + ")");
        }
    }
}
