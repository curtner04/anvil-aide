using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Tasks;

namespace AnvilAide.Engine
{
    /// <summary>One task as the scheduler tracks it. Only <see cref="Scheduler"/> mutates it (under its lock); readers get <see cref="TaskView"/> copies.</summary>
    public sealed class TaskSlot
    {
        public TaskSlot(ITask task) { Task = task; }
        public readonly ITask Task;
        public string Id { get { return Task.Id; } }
        /// <summary>When the task wants to run again. Null = never run: due at once.</summary>
        public DateTime? NextDue;
        /// <summary>Consecutive Refused/Failed/Blocked runs (drives the backoff).</summary>
        public int Failures;
        /// <summary>Run now: due regardless of NextDue (still never when disabled or parked).</summary>
        public bool ForceDue;
        public DateTime? LastRunUtc;
        public string LastSummary;
        public bool? LastOk;
        public TaskStatus? LastStatus;
        public string LastDetail;
        /// <summary>The attention banner text while the task is parked (null = not parked).</summary>
        public string ParkReason;
        /// <summary>The random wait added to the current NextDue after its timer (0 when none). Not saved: the saved NextDue already holds it.</summary>
        public TimeSpan RandomWait;
        /// <summary>The park lifts by itself at this time (a task's own NextDue); null = until Resume.</summary>
        public DateTime? ParkUntil;
        /// <summary>The NextDue is a look while the game is open anyway (<see cref="TaskOutcome.WatchOnly"/>): not a reason to reopen or stay open (0.6.15: saved, so a restart keeps it).</summary>
        public bool WatchOnly;

        public bool IsParked(DateTime now) { return ParkReason != null && (ParkUntil == null || now < ParkUntil.Value); }
    }

    /// <summary>An immutable copy of a slot for status snapshots and the UI.</summary>
    public sealed class TaskView
    {
        public string Id, Name;
        public bool Enabled, Running, Parked;
        public DateTime? NextDue, LastRunUtc;
        public string LastSummary, LastDetail, ParkReason;
        public bool? LastOk;
        public TaskStatus? LastStatus;
        public int Failures;
    }

    /// <summary>
    /// Pure scheduling state (DESIGN section 8): per-task next-due times persisted in state.json, priority order, backoff, attention
    /// parking and the daily reset. Thread-safe: commands from the phone and the engine thread both use it. Persistence is explicit
    /// (<see cref="Persist"/>) so file writes never happen inside a status call.
    /// </summary>
    public sealed class Scheduler
    {
        /// <summary>Retry delays after consecutive Refused/Failed/Blocked runs; the last one is the cap.</summary>
        public static readonly int[] BackoffMinutes = { 5, 15, 30, 60 };
        /// <summary>A task never reruns sooner than this after a run, even if it asks for an earlier time.</summary>
        public static readonly TimeSpan MinRerun = TimeSpan.FromSeconds(60);
        /// <summary>The floor for a task's own short watch (<see cref="TaskOutcome.NoRandomWait"/>, 0.6.13: the rally task back as a joined rally ends).</summary>
        public static readonly TimeSpan MinRerunShort = TimeSpan.FromSeconds(5);
        public static readonly TimeSpan MaintenanceBackoff = TimeSpan.FromMinutes(30);

        public const string KeyTask = "task.", KeyFail = "fail.", KeyPark = "park.", KeyParkUntil = "parkUntil.", KeyLast = "last.", KeyWatch = "watch.";
        public const string KeyDailyReset = "engine.dailyReset", KeyPausedUntil = "engine.pausedUntil", KeyHold = "engine.hold";

        readonly object gate = new object();
        readonly IClock clock;
        readonly StateStore state;
        readonly List<TaskSlot> slots = new List<TaskSlot>();
        bool dirty;

        public Scheduler(IClock clock, StateStore state)
        {
            this.clock = clock ?? SystemClock.Instance;
            this.state = state;
        }

        // ================================================================ setup and persistence

        /// <summary>Takes the task set (any set; unknown ids go after the known ones) in priority order and restores their saved state.</summary>
        public void SetTasks(IEnumerable<ITask> tasks)
        {
            lock (gate)
            {
                slots.Clear();
                var list = (tasks ?? new ITask[0]).Where(t => t != null && !string.IsNullOrEmpty(t.Id)).ToList();
                foreach (var t in list.OrderBy(t => Rank(t.Id)).ThenBy(t => list.IndexOf(t))) slots.Add(new TaskSlot(t));
                AppState s = state.Load();
                foreach (var slot in slots) Restore(slot, s.Deadlines);
                dirty = false;
            }
        }

        static int Rank(string id)
        {
            int i = Array.IndexOf(TaskIds.Priority, id);
            return i < 0 ? TaskIds.Priority.Length : i;
        }

        void Restore(TaskSlot slot, Dictionary<string, string> d)
        {
            string id = slot.Id, text;
            DateTime when;
            if (d.TryGetValue(KeyTask + id, out text) && TryParse(text, out when)) slot.NextDue = when;
            int fails;
            if (d.TryGetValue(KeyFail + id, out text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out fails)) slot.Failures = Math.Min(fails, 1000);
            if (d.TryGetValue(KeyPark + id, out text) && !string.IsNullOrEmpty(text))
            {
                slot.ParkReason = text;
                if (d.TryGetValue(KeyParkUntil + id, out text) && TryParse(text, out when)) slot.ParkUntil = when;
            }
            if (d.TryGetValue(KeyWatch + id, out text) && text == "1") slot.WatchOnly = true;
            if (d.TryGetValue(KeyLast + id, out text))
            {
                // "<iso>|<1 or 0>|<summary>"
                string[] parts = text.Split(new[] { '|' }, 3);
                if (parts.Length == 3 && TryParse(parts[0], out when)) { slot.LastRunUtc = when; slot.LastOk = parts[1] == "1" ? true : parts[1] == "0" ? false : (bool?)null; slot.LastSummary = parts[2]; }
            }
        }

        /// <summary>Writes the changed per-task state to state.json (one atomic save). Cheap when nothing changed.</summary>
        public void Persist()
        {
            List<TaskSlot> copy;
            lock (gate)
            {
                if (!dirty) return;
                dirty = false;
                copy = slots.Select(Clone).ToList();
            }
            try
            {
                state.Update(s =>
                {
                    foreach (var slot in copy)
                    {
                        Put(s.Deadlines, KeyTask + slot.Id, slot.NextDue.HasValue ? Iso(slot.NextDue.Value) : null);
                        Put(s.Deadlines, KeyFail + slot.Id, slot.Failures > 0 ? slot.Failures.ToString(CultureInfo.InvariantCulture) : null);
                        Put(s.Deadlines, KeyPark + slot.Id, slot.ParkReason);
                        Put(s.Deadlines, KeyParkUntil + slot.Id, slot.ParkReason != null && slot.ParkUntil.HasValue ? Iso(slot.ParkUntil.Value) : null);
                        Put(s.Deadlines, KeyWatch + slot.Id, slot.WatchOnly ? "1" : null);
                        Put(s.Deadlines, KeyLast + slot.Id, slot.LastRunUtc.HasValue
                            ? Iso(slot.LastRunUtc.Value) + "|" + (slot.LastOk == true ? "1" : slot.LastOk == false ? "0" : "?") + "|" + (slot.LastSummary ?? "").Replace('\n', ' ') : null);
                    }
                });
            }
            catch (Exception ex)
            {
                lock (gate) dirty = true;
                Log.Warn("Could not save the schedule: " + ex.Message);
            }
        }

        static void Put(Dictionary<string, string> d, string key, string value)
        {
            if (value == null) d.Remove(key); else d[key] = value;
        }

        static TaskSlot Clone(TaskSlot s)
        {
            return new TaskSlot(s.Task)
            {
                NextDue = s.NextDue, Failures = s.Failures, ForceDue = s.ForceDue, LastRunUtc = s.LastRunUtc, LastSummary = s.LastSummary, LastOk = s.LastOk,
                LastStatus = s.LastStatus, LastDetail = s.LastDetail, ParkReason = s.ParkReason, ParkUntil = s.ParkUntil, RandomWait = s.RandomWait, WatchOnly = s.WatchOnly
            };
        }

        public static string Iso(DateTime utc) { return utc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture); }

        public static bool TryParse(string text, out DateTime utc)
        {
            return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc);
        }

        // ================================================================ queries

        public IList<ITask> Tasks { get { lock (gate) return slots.Select(s => s.Task).ToList(); } }

        public ITask Find(string id) { lock (gate) { var s = slots.FirstOrDefault(x => x.Id == id); return s == null ? null : s.Task; } }

        public bool Has(string id) { lock (gate) return slots.Any(x => x.Id == id); }

        /// <summary>A copy of one slot (for tests and diagnostics), or null.</summary>
        public TaskSlot Peek(string id) { lock (gate) { var s = slots.FirstOrDefault(x => x.Id == id); return s == null ? null : Clone(s); } }

        public List<TaskView> Views(AutomationSettings settings, string runningId, DateTime now)
        {
            lock (gate)
            {
                return slots.Select(s => new TaskView
                {
                    Id = s.Id, Name = s.Task.Name, Enabled = SafeEnabled(s.Task, settings), Running = s.Id == runningId, Parked = s.IsParked(now),
                    NextDue = s.NextDue, LastRunUtc = s.LastRunUtc, LastSummary = s.LastSummary, LastOk = s.LastOk, LastStatus = s.LastStatus,
                    LastDetail = s.LastDetail, ParkReason = s.IsParked(now) ? s.ParkReason : null, Failures = s.Failures
                }).ToList();
            }
        }

        static bool SafeEnabled(ITask t, AutomationSettings settings)
        {
            try { return t.IsEnabled(settings); }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The tasks to run in a round, in priority order: enabled, not parked, and either forced (run now) or, when
        /// <paramref name="includeScheduled"/>, due (NextDue + <paramref name="slack"/> has passed, or never run). With
        /// <see cref="AutomationSettings.RandomizeTaskOrder"/> on they come shuffled instead (<see cref="TaskOrder.Shuffle"/>, drawn from
        /// <see cref="OrderRandom"/>), keeping every order a task depends on.
        /// </summary>
        public List<ITask> DueTasks(DateTime now, AutomationSettings settings, bool includeScheduled, TimeSpan slack) { return DueTasks(now, settings, includeScheduled, slack, true); }

        /// <summary>As above; with <paramref name="instanceOpen"/> false a <see cref="TaskSlot.WatchOnly"/> deadline does not count (it never reopens BlueStacks).</summary>
        public List<ITask> DueTasks(DateTime now, AutomationSettings settings, bool includeScheduled, TimeSpan slack, bool instanceOpen)
        {
            lock (gate)
            {
                ExpireParks(now);
                var due = new List<ITask>();
                foreach (var s in slots)
                {
                    if (!SafeEnabled(s.Task, settings) || s.IsParked(now)) { if (s.ForceDue) { s.ForceDue = false; dirty = true; } continue; }   // a forced task that cannot run must not stay forced
                    if (s.ForceDue) { due.Add(s.Task); continue; }
                    if (!includeScheduled) continue;
                    if (s.WatchOnly && !instanceOpen) continue;
                    if (s.NextDue == null || s.NextDue.Value + slack <= now) due.Add(s.Task);
                }
                return settings != null && settings.RandomizeTaskOrder ? TaskOrder.Shuffle(due, OrderRandom) : due;
            }
        }

        /// <summary>The earliest time something wants to run: enabled tasks that are not parked (a parked one counts from its park end), plus the next daily reset when dungeons or PvP are on.</summary>
        public DateTime? NextDeadline(DateTime now, AutomationSettings settings)
        {
            lock (gate)
            {
                DateTime? best = null;
                Action<DateTime> consider = t => { if (best == null || t < best.Value) best = t; };
                bool resetTasks = false;
                foreach (var s in slots)
                {
                    if (!SafeEnabled(s.Task, settings)) continue;
                    if (s.Id == TaskIds.Dungeons || s.Id == TaskIds.Pvp || s.Id == TaskIds.ClanWar) resetTasks = true;
                    if (s.IsParked(now)) { if (s.ParkUntil.HasValue) consider(s.ParkUntil.Value); continue; }
                    if (s.WatchOnly && !s.ForceDue) continue;   // a look while open anyway (the rally recheck): never a reason to reopen or stay open
                    consider(s.ForceDue ? now : (s.NextDue ?? now));
                }
                if (resetTasks) consider(DateTime.SpecifyKind(now.Date, DateTimeKind.Utc).AddDays(1));
                return best;
            }
        }

        /// <summary>Banner lines for tasks that are parked now ("Eggs: no eggs left").</summary>
        public List<string> AttentionTexts(DateTime now)
        {
            lock (gate) return slots.Where(s => s.IsParked(now)).Select(s => s.Task.Name + ": " + s.ParkReason).ToList();
        }

        public bool AnyParked(DateTime now) { lock (gate) return slots.Any(s => s.IsParked(now)); }

        /// <summary>True when a task was asked to run now and has not run yet.</summary>
        public bool AnyForced() { lock (gate) return slots.Any(s => s.ForceDue); }

        // ================================================================ changes

        void ExpireParks(DateTime now)
        {
            foreach (var s in slots)
                if (s.ParkReason != null && s.ParkUntil.HasValue && now >= s.ParkUntil.Value) { s.ParkReason = null; s.ParkUntil = null; dirty = true; }
        }

        /// <summary>Records what a run did and decides when the task runs again. Returns the attention text when the task just got parked.</summary>
        public string Apply(string id, TaskOutcome outcome, DateTime now, AutomationSettings settings, bool cancelled)
        {
            lock (gate)
            {
                TaskSlot s = slots.FirstOrDefault(x => x.Id == id);
                if (s == null || outcome == null) return null;
                dirty = true;
                s.ForceDue = false;
                s.LastRunUtc = now; s.LastSummary = outcome.Summary; s.LastStatus = outcome.Status; s.LastOk = outcome.Ok;
                s.LastDetail = outcome.Attention ?? outcome.Detail;
                if (cancelled) { s.LastOk = null; return null; }   // interrupted by a pause or stop: it simply stays due

                int recheck = Math.Max(5, settings == null ? 30 : settings.Rounds.RecheckMinutes);
                string parked = null;
                switch (outcome.Status)
                {
                    case TaskStatus.Done:
                    case TaskStatus.NothingToDo:
                        s.Failures = 0; s.ParkReason = null; s.ParkUntil = null;
                        s.WatchOnly = outcome.WatchOnly && outcome.NextDueUtc.HasValue;
                        // A deadline the task named (a game timer or its own recheck) gets the user's random wait; the plain recheck does not.
                        s.RandomWait = outcome.NextDueUtc.HasValue && !outcome.NoRandomWait ? RandomWaitLocked(settings) : TimeSpan.Zero;
                        s.NextDue = AtLeast(outcome.NextDueUtc ?? now.AddMinutes(recheck), now, outcome.NoRandomWait && outcome.NextDueUtc.HasValue ? MinRerunShort : MinRerun) + s.RandomWait;
                        break;
                    case TaskStatus.Attention:
                        s.WatchOnly = false;
                        s.ParkReason = string.IsNullOrWhiteSpace(outcome.Attention) ? (string.IsNullOrWhiteSpace(outcome.Summary) ? "Needs your attention" : outcome.Summary) : outcome.Attention;
                        s.ParkUntil = outcome.NextDueUtc;
                        if (outcome.NextDueUtc.HasValue) s.NextDue = outcome.NextDueUtc;
                        parked = s.ParkReason;
                        break;
                    default:   // Blocked, Refused, Failed
                        s.WatchOnly = false;
                        s.Failures++;
                        s.NextDue = now.AddMinutes(BackoffMinutes[Math.Min(s.Failures - 1, BackoffMinutes.Length - 1)]);
                        break;
                }
                if (outcome.Blocker == AnvilAide.Game.Blocker.Maintenance && s.NextDue.HasValue && s.NextDue.Value < now + MaintenanceBackoff) s.NextDue = now + MaintenanceBackoff;
                return parked;
            }
        }

        /// <summary>Uniform in [0, 1); replaceable by tests. Called under the scheduler's lock.</summary>
        public Func<double> NextRandom = DefaultRandom();

        /// <summary>Uniform in [0, 1) for "Randomize task order" (a source of its own, so the random waits draw as before); replaceable by tests.</summary>
        public Func<double> OrderRandom = LockedRandom();

        /// <summary>The round also draws from <see cref="OrderRandom"/> outside the scheduler's lock (<see cref="TaskOrder.Insert"/>), so it locks itself.</summary>
        static Func<double> LockedRandom() { var rng = new Random(); return () => { lock (rng) return rng.NextDouble(); }; }

        static Func<double> DefaultRandom() { var rng = new Random(); return () => rng.NextDouble(); }

        /// <summary>The random wait after a timer, from <see cref="RoundOptions.RandomDelayMinMinutes"/>..<see cref="RoundOptions.RandomDelayMaxMinutes"/>.</summary>
        public TimeSpan RandomWait(AutomationSettings settings) { lock (gate) return RandomWaitLocked(settings); }

        TimeSpan RandomWaitLocked(AutomationSettings settings)
        {
            if (settings == null || settings.Rounds == null) return TimeSpan.Zero;
            int min = Math.Max(0, Math.Min(RoundOptions.RandomDelayLimitMinutes, settings.Rounds.RandomDelayMinMinutes));
            int max = Math.Max(min, Math.Min(RoundOptions.RandomDelayLimitMinutes, settings.Rounds.RandomDelayMaxMinutes));
            if (max <= 0) return TimeSpan.Zero;
            double r = NextRandom == null ? 0 : NextRandom();
            if (double.IsNaN(r) || r < 0) r = 0; else if (r >= 1) r = 0.999999;
            return TimeSpan.FromSeconds(Math.Round(min * 60 + r * (max - min) * 60));
        }

        static DateTime AtLeast(DateTime due, DateTime now) { return AtLeast(due, now, MinRerun); }

        static DateTime AtLeast(DateTime due, DateTime now, TimeSpan min)
        {
            DateTime floor = now + min;
            return due < floor ? floor : due;
        }

        /// <summary>Parks a task (SafeInput switched it off, or attention). Returns false when the task is unknown.</summary>
        public bool Park(string id, string reason, DateTime? until)
        {
            lock (gate)
            {
                TaskSlot s = slots.FirstOrDefault(x => x.Id == id);
                if (s == null) return false;
                s.ParkReason = reason; s.ParkUntil = until; s.ForceDue = false; dirty = true;
                return true;
            }
        }

        /// <summary>Resume: clears parks (one task or all) and makes those tasks due now with a clean failure count. Returns how many were parked.</summary>
        public int Unpark(string id, DateTime now)
        {
            lock (gate)
            {
                int n = 0;
                foreach (var s in slots)
                {
                    if (id != null && s.Id != id) continue;
                    if (s.ParkReason == null) continue;
                    s.ParkReason = null; s.ParkUntil = null; s.Failures = 0; s.NextDue = now; dirty = true; n++;
                }
                return n;
            }
        }

        /// <summary>Run now: forces the task due. The caller has already refused disabled tasks.</summary>
        public bool RunNow(string id, DateTime now)
        {
            lock (gate)
            {
                TaskSlot s = slots.FirstOrDefault(x => x.Id == id);
                if (s == null) return false;
                s.ParkReason = null; s.ParkUntil = null; s.ForceDue = true; dirty = true;
                return true;
            }
        }

        /// <summary>Drops the "run now" request of tasks that are still forced (the round ended before reaching them).</summary>
        public void ClearForced(IEnumerable<ITask> tasks)
        {
            if (tasks == null) return;
            lock (gate)
            {
                foreach (ITask t in tasks)
                {
                    TaskSlot s = slots.FirstOrDefault(x => x.Id == t.Id);
                    if (s != null && s.ForceDue) { s.ForceDue = false; dirty = true; }
                }
            }
        }

        /// <summary>Makes a task due at once (for example after it was switched on).</summary>
        public void MakeDue(string id, DateTime now)
        {
            lock (gate)
            {
                TaskSlot s = slots.FirstOrDefault(x => x.Id == id);
                if (s == null) return;
                if (s.NextDue == null || s.NextDue.Value > now) { s.NextDue = now; dirty = true; }
            }
        }

        /// <summary>Pushes every task that is due earlier than <paramref name="until"/> back to it (maintenance).</summary>
        public void BackoffAll(DateTime until)
        {
            lock (gate)
            {
                foreach (var s in slots)
                    if (s.NextDue == null || s.NextDue.Value < until) { s.NextDue = until; dirty = true; }
            }
        }

        /// <summary>Brings one task forward to <paramref name="at"/> when it is due later (never pushes it back).</summary>
        public void Expedite(string id, DateTime at)
        {
            lock (gate)
            {
                TaskSlot s = slots.FirstOrDefault(x => x.Id == id);
                if (s != null && (s.NextDue == null || s.NextDue.Value > at)) { s.NextDue = at; dirty = true; }
            }
        }

        /// <summary>Delays one task (a connection problem that is not the task's fault).</summary>
        public void Delay(string id, DateTime until)
        {
            lock (gate)
            {
                TaskSlot s = slots.FirstOrDefault(x => x.Id == id);
                if (s != null && (s.NextDue == null || s.NextDue.Value < until)) { s.NextDue = until; dirty = true; }
            }
        }

        /// <summary>
        /// The daily reset at 00:00 UTC refills dungeon keys and PvP tickets: makes those tasks due. The first call only remembers today.
        /// Returns true when a reset passed since the last call.
        /// </summary>
        public bool ApplyDailyReset(DateTime now, AutomationSettings settings = null)
        {
            DateTime reset = DateTime.SpecifyKind(now.Date, DateTimeKind.Utc);
            DateTime due = reset + AnvilAide.Tasks.BattleSupport.ResetGrace;   // the game needs a moment to refill keys and tickets (BattleSupport.NextResetUtc does the same)
            DateTime? last = state.GetDeadline(KeyDailyReset);
            if (last == null) { state.SetDeadline(KeyDailyReset, reset); return false; }
            if (last.Value >= reset) return false;
            lock (gate)
            {
                foreach (var s in slots)
                {
                    // the war's day changes at the same reset (new objectives, a new winner for the day that ended)
                    if (s.Id != TaskIds.Dungeons && s.Id != TaskIds.Pvp && s.Id != TaskIds.ClanWar) continue;
                    TimeSpan wait = RandomWaitLocked(settings);   // the reset is a timer too
                    if (s.NextDue == null || s.NextDue.Value > due + wait) { s.NextDue = due + wait; s.RandomWait = wait; }
                    s.Failures = 0; dirty = true;
                }
            }
            state.SetDeadline(KeyDailyReset, reset);
            return true;
        }
    }
}
