using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Spends the daily dungeon keys (DESIGN section 10). Per dungeon the user picks Off, Sweep (Sweep Last while keys remain, the key
    /// count must drop after each sweep) or Progress (fight the highest unlocked difficulty, a loss keeps the key and falls back to
    /// Sweep Last for the remaining keys; <see cref="AutomationSettings"/> Dungeons.MaxFailedPerDay bounds the losses).
    /// <para>
    /// The sweep result, battle and result screens have never been captured (the keys refill at 19:00 Eastern), so this task is
    /// deliberately conservative: after every tap it waits for a screen Anvil Aide knows. When the screen stays unknown it stops, taps
    /// nothing more, keeps the frame and reports Attention "needs a capture of the &lt;x&gt; screen".
    /// </para>
    /// </summary>
    public sealed class DungeonTask : BattleTaskBase
    {
        /// <summary>The SafeInput guard that lets Progress mode press Enter. The engine enables it from the settings.</summary>
        public const string FightGuard = "dungeon-fight";

        /// <summary>A task that sweeps once per key never needs more than this many sweeps per dungeon per run.</summary>
        public const int MaxSweepsPerDungeon = 6;

        const int KeyPolls = 20, KeyPollMs = 400, ArrowPolls = 8, MaxArrowTaps = 40, LeavePolls = 10;
        static readonly TimeSpan BattleTimeout = TimeSpan.FromSeconds(100);

        public override string Id { get { return TaskIds.Dungeons; } }
        public override string Name { get { return "Dungeons"; } }

        public override bool IsEnabled(AutomationSettings settings)
        {
            return settings != null && settings.Dungeons != null && settings.Dungeons.Enabled && DungeonIds.All.Any(id => settings.Dungeons.ModeOf(id) != DungeonModes.Off);
        }

        // Test seams: the real readers by default; tests script key counts (the captures only show 0/2 keys).
        public Func<Frame, IOcr, DungeonsInfo> PageReader = Readers.Dungeons;
        public Func<Frame, IOcr, DungeonModalInfo> ModalReader = Readers.DungeonModal;

        static readonly Target[] OpenTargets = { Catalog.Dungeons.Open0, Catalog.Dungeons.Open1, Catalog.Dungeons.Open2, Catalog.Dungeons.Open3 };

        sealed class Session
        {
            public TaskContext Ctx;
            public DateTime Now;
            public DungeonStatus Status;
            public readonly Dictionary<string, int> Swept = new Dictionary<string, int>();
            public readonly Dictionary<string, int> Fought = new Dictionary<string, int>();
            public readonly Dictionary<string, int> Won = new Dictionary<string, int>();
            public readonly List<string> Notes = new List<string>();
            public int[] RowOf = new int[4];

            public void Count(Dictionary<string, int> d, string id) { int n; d.TryGetValue(id, out n); d[id] = n + 1; }
        }

        sealed class Dung
        {
            public string Id, Display;
            public int Row;
            public DungeonModalInfo Modal;
            public int Keys = -1;
            public bool SweepInstead;
        }

        protected override TaskOutcome RunCore(TaskContext ctx)
        {
            DungeonOptions opt = ctx.Settings.Dungeons;
            DateTime now = ctx.Clock.UtcNow;
            string[] planned = DungeonIds.All.Where(id => opt.ModeOf(id) != DungeonModes.Off).ToArray();
            if (planned.Length == 0) return TaskOutcome.Nothing("Every dungeon is set to Off.");

            DateTime nextReset = BattleSupport.NextResetUtc(now);
            DungeonStatus known = ctx.Knowledge.Dungeons;
            bool seenToday = known != null && known.ObservedUtc >= BattleSupport.LastResetUtc(now);
            if (seenToday && planned.All(id => known.Keys != null && known.Keys.ContainsKey(id) && known.Keys[id] == 0))
                return TaskOutcome.Nothing("No dungeon keys left until the daily reset (00:00 UTC).", nextReset);

            NavResult nav = BattleSupport.Go(ctx, Id, ScreenId.Dungeons);
            if (!nav.Arrived) return TaskOutcome.FromNav(nav);

            Frame frame = ctx.Input.Capture();
            DungeonsInfo page = PageReader(frame, ctx.Ocr);
            if (page == null || page.Rows.Count == 0 || page.Confidence <= 0)
            {
                string file = BattleSupport.SaveFrame(ctx, frame, "dungeon-list-unreadable");
                return new TaskOutcome { Status = TaskStatus.Failed, Summary = "Could not read the dungeon list.", Detail = page == null ? null : string.Join("; ", page.Notes), DiagnosticFile = file };
            }

            var s = new Session { Ctx = ctx, Now = now };
            s.Status = new DungeonStatus { ObservedUtc = now };
            bool sameDay = known != null && known.ObservedUtc >= BattleSupport.LastResetUtc(now);
            if (known != null && known.Stage != null) foreach (var kv in known.Stage) s.Status.Stage[kv.Key] = kv.Value;
            if (sameDay && known.FailedToday != null) foreach (var kv in known.FailedToday) s.Status.FailedToday[kv.Key] = kv.Value;

            foreach (string id in DungeonIds.All)
            {
                int idx = Array.IndexOf(DungeonIds.All, id);
                int row = RowFor(page, id, idx);
                s.RowOf[idx] = row;
                DungeonRow r = page.Rows.FirstOrDefault(x => x.Index == row);
                s.Status.Keys[id] = r != null && r.Keys.HasValue ? r.Keys.Value : -1;
            }
            ctx.Knowledge.Dungeons = CloneStatus(s.Status);

            foreach (string id in planned)
            {
                if (BattleSupport.IsCancelled(ctx)) return Finish(s, planned, BattleSupport.Cancelled());
                int idx = Array.IndexOf(DungeonIds.All, id);
                int keys = s.Status.Keys[id];
                if (keys == 0) continue;
                DungeonRow r = page.Rows.FirstOrDefault(x => x.Index == s.RowOf[idx]);
                if (r != null && !r.OpenButton) { s.Notes.Add(DungeonIds.DisplayName(id) + ": no Open button"); continue; }
                TaskOutcome stop = ProcessDungeon(s, id, idx);
                if (stop != null) return Finish(s, planned, stop);
            }
            return Finish(s, planned, null);
        }

        // ================================================================ one dungeon

        TaskOutcome ProcessDungeon(Session s, string id, int idx)
        {
            TaskContext ctx = s.Ctx;
            var d = new Dung { Id = id, Display = DungeonIds.DisplayName(id), Row = s.RowOf[idx], Keys = s.Status.Keys[id] };
            TaskOutcome stop = OpenModal(s, d);
            if (stop != null) return stop;
            if (d.Modal == null) return null;   // not openable, noted

            string mode = ctx.Settings.Dungeons.ModeOf(id);
            if (mode == DungeonModes.Progress) { stop = RunProgress(s, d); if (stop != null) return stop; }
            if (d.Keys > 0 && (mode == DungeonModes.Sweep || d.SweepInstead)) { stop = RunSweep(s, d); if (stop != null) return stop; }
            return CloseModal(s, d);
        }

        /// <summary>Taps Open on the dungeon's card and reads its window. Leaves d.Modal null when it cannot be used (and says why in the notes).</summary>
        TaskOutcome OpenModal(Session s, Dung d)
        {
            TaskContext ctx = s.Ctx;
            d.Modal = null;
            InputResult open = ctx.Input.Tap(OpenTargets[d.Row], ScreenId.Dungeons, Id);
            if (!open.Ok) return TaskOutcome.Refused(open, "Could not open " + d.Display + ": " + open.Reason);
            WaitResult w = ctx.Input.WaitFor(ScreenId.DungeonModal, BattleSupport.OpenTimeout);
            if (!w.Matched) return StopForScreen(s, "dungeon window of " + d.Display, w.Last, w.Frame);

            DungeonModalInfo m = ModalReader(w.Frame, ctx.Ocr);
            if (m == null || m.Confidence < 0.5 || string.IsNullOrEmpty(m.Name))
            {
                string file = BattleSupport.SaveFrame(ctx, w.Frame, "dungeon-window-unreadable");
                TaskOutcome close = CloseModal(s, d);
                s.Notes.Add(d.Display + ": the window could not be read");
                if (close != null) return close;
                return new TaskOutcome { Status = TaskStatus.Failed, Summary = "Could not read the " + d.Display + " window.", DiagnosticFile = file };
            }
            if (!BattleSupport.SameName(m.Name, d.Display))
            {
                TaskOutcome close = CloseModal(s, d);
                s.Notes.Add(d.Display + ": the window said '" + m.Name + "'");
                return close ?? new TaskOutcome { Status = TaskStatus.Failed, Summary = "Opened '" + m.Name + "' instead of " + d.Display + "; stopped." };
            }
            d.Modal = m;
            if (m.Keys.HasValue) { d.Keys = m.Keys.Value; s.Status.Keys[d.Id] = m.Keys.Value; }
            if (!string.IsNullOrEmpty(m.Difficulty)) s.Status.Stage[d.Id] = m.Difficulty;
            return null;
        }

        TaskOutcome CloseModal(Session s, Dung d)
        {
            TaskContext ctx = s.Ctx;
            Frame f;
            Classification c = BattleSupport.Look(ctx, out f);
            if (BattleSupport.Trusted(c, ScreenId.Dungeons)) return null;
            if (!BattleSupport.Trusted(c, ScreenId.DungeonModal)) return StopForScreen(s, "dungeon window of " + d.Display, c, f);
            InputResult close = ctx.Input.Tap(Catalog.DungeonModal.Close, ScreenId.DungeonModal, Id);
            if (!close.Ok) return TaskOutcome.Refused(close, "Could not close the " + d.Display + " window: " + close.Reason);
            WaitResult w = ctx.Input.WaitFor(ScreenId.Dungeons, BattleSupport.OpenTimeout);
            return w.Matched ? null : StopForScreen(s, "dungeon list", w.Last, w.Frame);
        }

        // ================================================================ sweep

        TaskOutcome RunSweep(Session s, Dung d)
        {
            TaskContext ctx = s.Ctx;
            int sweeps = 0;
            bool spent = false;
            while (d.Keys > 0 && sweeps < MaxSweepsPerDungeon && !spent)
            {
                if (BattleSupport.IsCancelled(ctx)) return BattleSupport.Cancelled();
                if (d.Modal == null || !d.Modal.SweepEnabled)
                {
                    s.Notes.Add(d.Display + ": Sweep Last is not available");
                    break;
                }
                InputResult tap = ctx.Input.Tap(Catalog.DungeonModal.SweepLast, ScreenId.DungeonModal, Id);
                if (!tap.Ok) return TaskOutcome.Refused(tap, "Sweep Last refused for " + d.Display + ": " + tap.Reason);
                sweeps++;
                if (ctx.Input.DryRun)
                {
                    // Nothing was sent, so the key count can never drop: report the intent and stop instead of waiting it out.
                    s.Notes.Add(d.Display + ": dry run, Sweep Last was not sent");
                    break;
                }

                KeyWait kw = WaitForKeyDrop(s, d, d.Keys);
                switch (kw.Kind)
                {
                    case KeyWaitKind.Dropped:
                        s.Count(s.Swept, d.Id);
                        d.Keys = kw.Keys; s.Status.Keys[d.Id] = kw.Keys;
                        if (kw.OnList)
                        {
                            if (d.Keys > 0) { TaskOutcome again = OpenModal(s, d); if (again != null) return again; if (d.Modal == null) return null; }
                            else d.Modal = null;
                        }
                        else d.Modal = kw.Modal;
                        if (d.Keys <= 0) { d.Keys = 0; spent = true; }
                        break;
                    case KeyWaitKind.Same:
                        return new TaskOutcome { Status = TaskStatus.Failed, Summary = "Sweep Last did not use a key on " + d.Display + " (it still shows " + d.Keys + "); stopped.", DiagnosticFile = BattleSupport.SaveFrame(ctx, kw.Frame, "dungeon-sweep-no-drop") };
                    case KeyWaitKind.Unknown:
                        return BattleSupport.NeedsCapture(ctx, "dungeon sweep result", kw.Frame, ctx.Clock.UtcNow.AddHours(1), "after Sweep Last on " + d.Display);
                    default:
                        return BattleSupport.BlockedOutcome("After Sweep Last on " + d.Display + " the game shows " + (kw.Last == null ? "?" : kw.Last.Id.ToString()) + "; stopped.",
                            kw.Last == null ? null : kw.Last.ToString(), BattleSupport.SaveFrame(ctx, kw.Frame, "dungeon-sweep-other"));
                }
            }
            return null;
        }

        enum KeyWaitKind { Dropped, Same, Unknown, Other }

        sealed class KeyWait
        {
            public KeyWaitKind Kind;
            public int Keys;
            public DungeonModalInfo Modal;
            public bool OnList;
            public Frame Frame;
            public Classification Last;
        }

        /// <summary>
        /// After a tap that should use a key: polls until the dungeon window (or the list) shows fewer keys, or the screen turns out to be
        /// one that is not known (a result popup nobody has captured), or the keys stay the same.
        /// </summary>
        KeyWait WaitForKeyDrop(Session s, Dung d, int before)
        {
            TaskContext ctx = s.Ctx;
            Frame f = null; Classification c = null;
            for (int poll = 0; poll < KeyPolls; poll++)
            {
                c = BattleSupport.Look(ctx, out f);
                if (BattleSupport.Trusted(c, ScreenId.DungeonModal))
                {
                    DungeonModalInfo m = ModalReader(f, ctx.Ocr);
                    if (m != null && m.Keys.HasValue && m.Keys.Value < before) return new KeyWait { Kind = KeyWaitKind.Dropped, Keys = m.Keys.Value, Modal = m, Frame = f, Last = c };
                }
                else if (BattleSupport.Trusted(c, ScreenId.Dungeons))
                {
                    DungeonsInfo p = PageReader(f, ctx.Ocr);
                    DungeonRow row = p == null ? null : p.Rows.FirstOrDefault(x => x.Index == d.Row);
                    if (row != null && row.Keys.HasValue && row.Keys.Value < before) return new KeyWait { Kind = KeyWaitKind.Dropped, Keys = row.Keys.Value, OnList = true, Frame = f, Last = c };
                }
                else if (!BattleSupport.IsUnknown(c)) return new KeyWait { Kind = KeyWaitKind.Other, Frame = f, Last = c };
                ctx.Sleep(KeyPollMs);
            }
            if (BattleSupport.Trusted(c, ScreenId.DungeonModal) || BattleSupport.Trusted(c, ScreenId.Dungeons)) return new KeyWait { Kind = KeyWaitKind.Same, Frame = f, Last = c };
            return new KeyWait { Kind = KeyWaitKind.Unknown, Frame = f, Last = c };
        }

        // ================================================================ progress

        TaskOutcome RunProgress(Session s, Dung d)
        {
            TaskContext ctx = s.Ctx;
            if (!ctx.Input.IsGuardEnabled(FightGuard))
            {
                s.Notes.Add(d.Display + ": Progress needs the '" + FightGuard + "' safety guard, which is off; swept instead");
                d.SweepInstead = true;
                return null;
            }
            int max = ctx.Settings.Dungeons.MaxFailedPerDay;
            while (d.Keys > 0)
            {
                if (BattleSupport.IsCancelled(ctx)) return BattleSupport.Cancelled();
                int failed = FailedToday(s, d.Id);
                if (failed >= max) { s.Notes.Add(d.Display + ": " + failed + " failed fight(s) today (limit " + max + "); sweeping the rest"); break; }

                // 1. the highest unlocked difficulty: the right arrow is absent
                int arrows = 0;
                while (d.Modal.ArrowRight && arrows++ < MaxArrowTaps)
                {
                    string shown = d.Modal.Difficulty;
                    InputResult right = ctx.Input.Tap(Catalog.DungeonModal.ArrowRight, ScreenId.DungeonModal, Id);
                    if (!right.Ok) { s.Notes.Add(d.Display + ": could not step to a higher difficulty (" + right.Reason + ")"); d.SweepInstead = true; return null; }
                    DungeonModalInfo changed = null;
                    for (int poll = 0; poll < ArrowPolls; poll++)
                    {
                        Frame f;
                        Classification c = BattleSupport.Look(ctx, out f);
                        if (BattleSupport.Trusted(c, ScreenId.DungeonModal))
                        {
                            DungeonModalInfo m = ModalReader(f, ctx.Ocr);
                            if (m != null && !string.IsNullOrEmpty(m.Difficulty) && m.Difficulty != shown) { changed = m; break; }
                        }
                        else if (!BattleSupport.IsUnknown(c)) break;
                        ctx.Sleep(KeyPollMs);
                    }
                    if (changed == null) { s.Notes.Add(d.Display + ": the difficulty did not change after the right arrow"); d.SweepInstead = true; return null; }
                    d.Modal = changed;
                    if (!string.IsNullOrEmpty(changed.Difficulty)) s.Status.Stage[d.Id] = changed.Difficulty;
                }
                if (d.Modal.ArrowRight) { s.Notes.Add(d.Display + ": could not reach the highest difficulty"); d.SweepInstead = true; return null; }
                if (!d.Modal.EnterEnabled) { s.Notes.Add(d.Display + ": Enter is not available"); d.SweepInstead = true; return null; }

                // 2. fight
                int keysBefore = d.Keys;
                string stageBefore = d.Modal.Difficulty;
                InputResult enter = ctx.Input.Tap(Catalog.DungeonModal.Enter, ScreenId.DungeonModal, Id);
                if (!enter.Ok)
                {
                    if (enter.Refusal == Refusal.GuardOff) { s.Notes.Add(d.Display + ": the fight guard is off; swept instead"); d.SweepInstead = true; return null; }
                    return TaskOutcome.Refused(enter, "Enter refused for " + d.Display + ": " + enter.Reason);
                }
                if (ctx.Input.DryRun)
                {
                    // Nothing was sent, so the window can never change: do not wait for a battle that will not happen.
                    s.Notes.Add(d.Display + ": dry run, Enter was not sent");
                    return null;
                }

                // The first frames after the tap can still show the window (the game needs a moment to leave it). A result is only
                // believed after the window has been left, or when its key count already dropped.
                bool left = false, dropped = false;
                for (int poll = 0; poll < LeavePolls && !left && !dropped; poll++)
                {
                    Frame f;
                    Classification c = BattleSupport.Look(ctx, out f);
                    if (BattleSupport.Trusted(c, ScreenId.DungeonModal))
                    {
                        DungeonModalInfo m = ModalReader(f, ctx.Ocr);
                        if (m != null && m.Keys.HasValue && m.Keys.Value < keysBefore) dropped = true;
                    }
                    else if (BattleSupport.Trusted(c, ScreenId.Dungeons))
                    {
                        DungeonsInfo p = PageReader(f, ctx.Ocr);
                        DungeonRow row = p == null ? null : p.Rows.FirstOrDefault(x => x.Index == d.Row);
                        if (row != null && row.Keys.HasValue && row.Keys.Value < keysBefore) dropped = true;
                    }
                    else left = true;
                    if (!left && !dropped) ctx.Sleep(KeyPollMs);
                }
                if (!left && !dropped)
                {
                    s.Notes.Add(d.Display + ": Enter did not start a fight (the window stayed open); swept instead");
                    d.SweepInstead = true;
                    return null;
                }

                WaitResult w = ctx.Input.WaitFor(new[] { ScreenId.DungeonModal, ScreenId.Dungeons, ScreenId.DungeonResult }, BattleTimeout);
                if (w.Matched && w.Last.Id == ScreenId.DungeonResult)
                {
                    // A lost fight (live 2026-11-17): the Defeat popup with one Okay. A won fight (live 2026-11-19): "<name> Complete" with the reward and
                    // one Collect. Close it once, then the dungeon window or page comes back.
                    string title = w.Last.Title == "Complete" ? "Complete" : "Defeat", label = title == "Complete" ? "Collect" : "Okay";
                    InputResult okay = ctx.Input.Tap(Catalog.DungeonResult.For(w.Last), ScreenId.DungeonResult, Id);
                    if (!okay.Ok) return TaskOutcome.Refused(okay, "The " + title + " popup after " + d.Display + " was not closed: " + okay.Reason);
                    w = ctx.Input.WaitFor(new[] { ScreenId.DungeonModal, ScreenId.Dungeons }, TimeSpan.FromSeconds(15));
                    if (!w.Matched)
                        return BattleSupport.NeedsCapture(ctx, "dungeon screen after " + title, w.Frame, ctx.Clock.UtcNow.AddHours(1), "after " + label + " on the " + title + " popup of " + d.Display + " at " + stageBefore);
                }
                if (!w.Matched)
                    return BattleSupport.NeedsCapture(ctx, "dungeon battle or result", w.Frame, ctx.Clock.UtcNow.AddHours(1), "after Enter on " + d.Display + " at " + stageBefore);
                s.Count(s.Fought, d.Id);

                // 3. the result: a win uses the key and opens the next difficulty, a loss keeps the key
                int keysAfter;
                if (w.Last.Id == ScreenId.Dungeons)
                {
                    DungeonsInfo p = PageReader(w.Frame, ctx.Ocr);
                    DungeonRow row = p == null ? null : p.Rows.FirstOrDefault(x => x.Index == d.Row);
                    keysAfter = row != null && row.Keys.HasValue ? row.Keys.Value : -1;
                    if (keysAfter < 0) return new TaskOutcome { Status = TaskStatus.Failed, Summary = "Could not read the keys after the " + d.Display + " fight.", DiagnosticFile = BattleSupport.SaveFrame(ctx, w.Frame, "dungeon-after-fight") };
                    TaskOutcome again = OpenModal(s, d);
                    if (again != null) return again;
                    if (d.Modal == null) return null;
                }
                else
                {
                    DungeonModalInfo m = ModalReader(w.Frame, ctx.Ocr);
                    keysAfter = m != null && m.Keys.HasValue ? m.Keys.Value : -1;
                    if (keysAfter < 0) return new TaskOutcome { Status = TaskStatus.Failed, Summary = "Could not read the keys after the " + d.Display + " fight.", DiagnosticFile = BattleSupport.SaveFrame(ctx, w.Frame, "dungeon-after-fight") };
                    d.Modal = m;
                    if (!string.IsNullOrEmpty(m.Difficulty)) s.Status.Stage[d.Id] = m.Difficulty;
                }
                d.Keys = keysAfter; s.Status.Keys[d.Id] = keysAfter;
                if (keysAfter < keysBefore) s.Count(s.Won, d.Id);
                else { s.Status.FailedToday[d.Id] = FailedToday(s, d.Id) + 1; s.Notes.Add(d.Display + ": lost at " + stageBefore + " (key kept)"); }
            }
            if (d.Keys > 0) d.SweepInstead = true;
            return null;
        }

        static int FailedToday(Session s, string id)
        {
            int n;
            return s.Status.FailedToday.TryGetValue(id, out n) ? n : 0;
        }

        // ================================================================ helpers

        /// <summary>The row of the list that belongs to a dungeon: by name when the names read well, otherwise by its usual position.</summary>
        static int RowFor(DungeonsInfo page, string id, int usual)
        {
            string display = DungeonIds.DisplayName(id);
            DungeonRow named = page.Rows.FirstOrDefault(r => BattleSupport.SameName(r.Name, display));
            return named != null ? named.Index : usual;
        }

        static DungeonStatus CloneStatus(DungeonStatus st)
        {
            return new DungeonStatus
            {
                ObservedUtc = st.ObservedUtc, Note = st.Note,
                Keys = new Dictionary<string, int>(st.Keys), Stage = new Dictionary<string, string>(st.Stage), FailedToday = new Dictionary<string, int>(st.FailedToday)
            };
        }

        TaskOutcome StopForScreen(Session s, string what, Classification last, Frame frame)
        {
            TaskContext ctx = s.Ctx;
            if (BattleSupport.IsUnknown(last)) return BattleSupport.NeedsCapture(ctx, what, frame, ctx.Clock.UtcNow.AddHours(1));
            return BattleSupport.BlockedOutcome("Expected the " + what + " but the game shows " + last.Id + ".", last.ToString(), BattleSupport.SaveFrame(ctx, frame, "dungeon-unexpected-" + last.Id));
        }

        /// <summary>Publishes the final status, goes home, and builds the outcome (<paramref name="stop"/> is the failure that ended the run, if any).</summary>
        TaskOutcome Finish(Session s, string[] planned, TaskOutcome stop)
        {
            TaskContext ctx = s.Ctx;
            s.Status.ObservedUtc = ctx.Clock.UtcNow;
            string notes = string.Join("; ", s.Notes);
            s.Status.Note = notes.Length == 0 ? null : notes;
            ctx.Knowledge.Dungeons = CloneStatus(s.Status);

            var done = new List<string>();
            foreach (string id in DungeonIds.All)
            {
                int sweeps, fights, wins;
                s.Swept.TryGetValue(id, out sweeps); s.Fought.TryGetValue(id, out fights); s.Won.TryGetValue(id, out wins);
                if (fights > 0) done.Add("fought " + DungeonIds.DisplayName(id) + " x" + fights + " (" + wins + " won)");
                if (sweeps > 0) done.Add("swept " + DungeonIds.DisplayName(id) + " x" + sweeps);
            }
            string work = string.Join(", ", done);

            if (stop != null)
            {
                if (work.Length > 0 && !string.IsNullOrEmpty(stop.Summary)) stop.Summary = stop.Summary + " Earlier this run: " + work + ".";
                if (stop.Status != TaskStatus.Attention && !BattleSupport.IsCancelled(ctx)) BattleSupport.TryHome(ctx, Id);
                return stop;
            }
            BattleSupport.TryHome(ctx, Id);

            DateTime now = ctx.Clock.UtcNow;
            bool anyLeft = planned.Any(id => s.Status.Keys[id] != 0);
            bool unknown = planned.Any(id => s.Status.Keys[id] < 0);
            DateTime next = !anyLeft ? BattleSupport.NextResetUtc(now) : now.AddHours(unknown ? 1 : 2);
            string left = string.Join(", ", planned.Where(id => s.Status.Keys[id] > 0).Select(id => DungeonIds.DisplayName(id) + " " + s.Status.Keys[id]));
            if (work.Length > 0)
                return TaskOutcome.Done(Capital(work) + "." + (left.Length > 0 ? " Keys left: " + left + "." : "") + (notes.Length > 0 ? " " + notes + "." : ""), next);
            if (unknown && !planned.Any(id => s.Status.Keys[id] > 0))
                return TaskOutcome.Fail("Could not read the dungeon keys." + (notes.Length > 0 ? " " + notes + "." : ""));
            return TaskOutcome.Nothing(left.Length > 0 ? "Nothing swept. Keys left: " + left + "." + (notes.Length > 0 ? " " + notes + "." : "") : "No dungeon keys left until the daily reset (00:00 UTC).", next);
        }

        static string Capital(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }
    }
}
