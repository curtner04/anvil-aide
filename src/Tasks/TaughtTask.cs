using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Teach;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Runs taught routines (0.6.0), by hand only for now (the owner, 2026-11-28: "By hand for now is fine until we can confirm they're working"): the Teach
    /// tab's Run or Run all fills the queue and starts this task at once. Only approved routines run. Each step waits for the screen it was taught on
    /// (at least 20 s, or three times the owner's own pause before it), is tapped or swiped only through <see cref="SafeInput.RunTaught"/>, and a taught
    /// popup that gets in the way is closed by its taught close button. A step whose screen does not come, or that is refused, stops the run and
    /// clears the queue. The game is left on Home afterwards (which leaves the Shop by its red X).
    /// </summary>
    public sealed class TaughtTask : ITask
    {
        public const int MinWaitMs = 20000, MaxWaitMs = 120000, AfterInputMs = 1200, PollMs = 500, MaxPopupCloses = 3;

        readonly object gate = new object();
        readonly List<string> queue = new List<string>();

        public string Id { get { return TaskIds.Taught; } }
        public string Name { get { return "Taught routines"; } }

        /// <summary>The store to read routines from (null: data\taught of the task's data folder).</summary>
        public TeachStore Store;

        /// <summary>Due only while routines are queued: nothing taught ever runs on a schedule.</summary>
        public bool IsEnabled(AutomationSettings settings) { lock (gate) return queue.Count > 0; }

        public void Enqueue(IEnumerable<string> slugs) { lock (gate) foreach (string s in slugs ?? new string[0]) if (!string.IsNullOrEmpty(s)) queue.Add(s); }
        public void ClearQueue() { lock (gate) queue.Clear(); }
        public IList<string> Queued { get { lock (gate) return queue.ToList(); } }

        string Next() { lock (gate) { if (queue.Count == 0) return null; string s = queue[0]; queue.RemoveAt(0); return s; } }

        TeachStore StoreFor(TaskContext ctx)
        {
            if (Store != null) return Store;
            return string.IsNullOrEmpty(ctx.DataFolder) ? new TeachStore() : new TeachStore(Path.Combine(ctx.DataFolder, "taught"));
        }

        public TaskOutcome Run(TaskContext ctx)
        {
            TeachStore store = StoreFor(ctx);
            var ran = new List<string>();
            string failure = null, diagnostic = null;
            try
            {
                string slug;
                while ((slug = Next()) != null)
                {
                    if (TaskHelpers.IsCancelled(ctx)) { ClearQueue(); return TaskHelpers.Cancelled(); }
                    TaughtRoutine r = store.Load(slug);
                    if (r == null) { ctx.Warn("taught routine '" + slug + "' no longer exists; skipped"); continue; }
                    if (!r.Approved) { ctx.Warn("'" + r.Name + "' is not approved (it is " + r.Status + "); rehearse and approve it on the Teach tab first. Skipped."); continue; }
                    ctx.Info("running the taught routine '" + r.Name + "' (" + r.EnabledSteps + " steps)");
                    string why = RunRoutine(ctx, r, store, out diagnostic);
                    r.LastRun = TeachStore.Now(TaskHelpers.Now(ctx));
                    r.LastResult = why == null ? "Ran " + r.LastRun + ": every step done" : "Stopped " + r.LastRun + ": " + why;
                    try { store.Save(r); } catch (Exception ex) { ctx.Warn("the routine's result could not be saved: " + ex.Message); }
                    if (why == null) { ran.Add(r.Name); continue; }
                    failure = "'" + r.Name + "' stopped: " + why;
                    ClearQueue();
                    break;
                }
            }
            finally
            {
                if (!TaskHelpers.IsCancelled(ctx)) TaskHelpers.GoHome(ctx, Id);
            }
            if (failure != null) return new TaskOutcome { Status = TaskStatus.Failed, Summary = failure, DiagnosticFile = diagnostic, Detail = ran.Count == 0 ? null : "finished first: " + string.Join(", ", ran) };
            if (ran.Count == 0) return TaskOutcome.Nothing("No approved taught routine was queued.");
            return TaskOutcome.Done("Ran " + string.Join(", ", ran.Select(n => "'" + n + "'")) + ".");
        }

        /// <summary>True when the fresh frame shows the screen the step was taught on.</summary>
        internal static bool Shows(TaughtStep step, Classification c, Frame frame)
        {
            ScreenId expected = step.ScreenIdValue;
            if (expected != ScreenId.Unknown) return c.Id == expected && c.Confidence >= ScreenClassifier.Trusted;
            if (c.Id != ScreenId.Unknown || frame == null) return false;
            Frame f;
            return frame.TryNormalise(out f) && Pictures.MatchAll(f, step.Anchors) == null;
        }

        string RunRoutine(TaskContext ctx, TaughtRoutine r, TeachStore store, out string diagnostic)
        {
            diagnostic = null;
            int i = 0, closes = 0;
            foreach (TaughtStep step in r.Steps)
            {
                i++;
                if (!step.Enabled) continue;
                int waitMs = (int)Math.Max(MinWaitMs, Math.Min(MaxWaitMs, 3L * Math.Max(0, step.GapMs)));
                DateTime start = TaskHelpers.Now(ctx);
                while (true)
                {
                    if (TaskHelpers.IsCancelled(ctx)) return "stopped on request";
                    Frame frame;
                    Classification c;
                    try { c = ctx.Input.Look(out frame); }
                    catch (DeviceException ex) { return "step " + i + ": the game picture could not be captured (" + ex.Message + ")"; }
                    if (Shows(step, c, frame)) break;
                    if (c.Taught != null && closes < MaxPopupCloses)
                    {
                        InputResult x = ctx.Input.TapTaughtClose(c.Taught, Id);
                        if (x.Ok)
                        {
                            closes++;
                            ctx.Info("closed the taught screen '" + c.Taught.Name + "'");
                            try { store.NoteClosed(c.Taught.Slug, TaskHelpers.Now(ctx)); } catch (Exception) { }
                            TaskHelpers.Pause(ctx, AfterInputMs);
                            continue;
                        }
                    }
                    if ((TaskHelpers.Now(ctx) - start).TotalMilliseconds >= waitMs)
                    {
                        diagnostic = frame == null ? null : ctx.Input.SaveFrame(frame, "taught-wait");
                        return "step " + i + " (" + step.Summary + "): its screen did not appear within " + (waitMs / 1000) + " s (the screen is " + c.Id + ")";
                    }
                    TaskHelpers.Pause(ctx, PollMs);
                }
                InputResult res = ctx.Input.RunTaught(step, Id);
                if (!res.Ok) { diagnostic = res.DiagnosticFile; return "step " + i + " (" + step.Summary + ") was refused: " + res.Reason; }
                ctx.Info("step " + i + ": " + step.Summary + (res.Sent ? "" : " (dry run, not sent)"));
                TaskHelpers.Pause(ctx, AfterInputMs);
            }
            return null;
        }
    }
}
