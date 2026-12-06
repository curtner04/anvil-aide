using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Shared plumbing of the core chores (rewards, eggs, research, own card): navigation with the task's name, taps that turn
    /// refusals and dry runs into task outcomes, waits that poll instead of sleeping blind, reads with retries and diagnostics frames.
    /// Every helper is exception-safe for game-state reasons: it returns a result, it does not throw.
    /// </summary>
    public static class TaskHelpers
    {
        // ================================================================ cancellation and outcomes

        public static bool IsCancelled(TaskContext ctx)
        {
            return ctx != null && ctx.Cancel.IsCancellationRequested;
        }

        public static TaskOutcome Cancelled()
        {
            // Blocked, not NothingToDo: a stopped run is not a success, and the engine leaves an interrupted task due (Scheduler.Apply cancelled).
            return new TaskOutcome { Status = TaskStatus.Blocked, Summary = "Stopped on request before it finished." };
        }

        /// <summary>
        /// A copy of the context that ignores a stop request for at most <paramref name="limit"/> (0.6.8). It is for the one step that must not be left half done:
        /// the Equip that follows a Remove in the pet and mount swaps (live 2026-12-02 15:33: "I'm playing" arrived between the two and left the owner with no
        /// mount). <see cref="TaskContext.Continue"/> turns false when the time is up; everything else (input, navigator, settings, knowledge) is shared.
        /// </summary>
        public static TaskContext Finishing(TaskContext ctx, TimeSpan limit)
        {
            DateTime until = Now(ctx) + limit;
            IClock clock = ctx.Clock;
            Action<int> sleep = ctx.SleepIgnoringCancel ?? (ms => Thread.Sleep(ms));
            return new TaskContext
            {
                Input = ctx.Input, Nav = ctx.Nav, Ocr = ctx.Ocr, Clock = clock, Settings = ctx.Settings, Knowledge = ctx.Knowledge, History = ctx.History,
                Cancel = CancellationToken.None, Forced = ctx.Forced, Log = ctx.Log, DataFolder = ctx.DataFolder,
                Sleep = sleep, SleepIgnoringCancel = ctx.SleepIgnoringCancel,
                ShouldContinue = () => (clock == null ? DateTime.UtcNow : clock.UtcNow) < until
            };
        }

        /// <summary>The outcome for an input that SafeInput accepted but did not send (dry run): the screen cannot change, so the flow ends here.</summary>
        public static TaskOutcome DryRun(string what)
        {
            return new TaskOutcome { Status = TaskStatus.NothingToDo, Summary = "Dry run: would " + what + ".", Detail = "dry-run" };
        }

        /// <summary>True when the result is an accepted input that was only recorded (SafeInput.DryRun).</summary>
        public static bool IsDryRun(InputResult r)
        {
            return r != null && r.Ok && !r.Sent;
        }

        public static TaskOutcome FromException(string task, Exception ex, Action<string, string> log = null)
        {
            if (ex is OperationCanceledException) return Cancelled();
            if (log != null) log("error", task + " failed: " + ex.GetType().Name + ": " + ex.Message);
            Log.Error("Task '" + task + "' failed", ex);
            var o = TaskOutcome.Fail(ex is DeviceException ? "Lost contact with the emulator: " + ex.Message : "Unexpected error: " + ex.Message, ex.GetType().Name + ": " + ex.Message);
            if (ex is DeviceException) { o.StopRound = true; o.ConnectionLost = true; }
            return o;
        }

        // ================================================================ time

        public static DateTime Now(TaskContext ctx) { return ctx.Clock == null ? DateTime.UtcNow : ctx.Clock.UtcNow; }

        /// <summary>"2h 21m", "39m 9s", "53s" (the game's own style).</summary>
        public static string Duration(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            if (t.TotalDays >= 1) return (int)t.TotalDays + "d " + t.Hours + "h";
            if (t.TotalHours >= 1) return (int)t.TotalHours + "h " + t.Minutes + "m";
            if (t.TotalMinutes >= 1) return t.Minutes + "m " + t.Seconds + "s";
            return t.Seconds + "s";
        }

        public static void Pause(TaskContext ctx, int ms)
        {
            if (ctx.Sleep != null) ctx.Sleep(ms);
        }

        // ================================================================ navigation

        public static NavOptions NavOptionsFor(TaskContext ctx, string task)
        {
            return new NavOptions { Task = task, CollectOfflineReward = RewardOptions.CollectsOnTheWay(ctx.Settings), CloseAnnouncements = ctx.Settings == null || ctx.Settings.CloseAnnouncements };
        }

        /// <param name="collectOffline">Overrides the "collect the offline reward" option for this walk (null: the setting).</param>
        public static NavResult GoTo(TaskContext ctx, string task, ScreenId target, bool? collectOffline = null)
        {
            NavOptions options = NavOptionsFor(ctx, task);
            if (collectOffline.HasValue) options.CollectOfflineReward = collectOffline.Value;
            NavResult walked = ctx.Nav.GoTo(target, options);
            if (ctx.Knowledge != null) ctx.Knowledge.NoteAnnouncements(walked.ClosedAnnouncements);
            return walked;
        }

        /// <summary>
        /// The outcome for a navigation that did not arrive. A dry run whose first tap did nothing ends as a dry-run outcome, anything else
        /// maps through <see cref="TaskOutcome.FromNav"/> (blocker, refusal, stop-the-round).
        /// </summary>
        public static TaskOutcome NavFailure(TaskContext ctx, NavResult nav, string what)
        {
            if (ctx.Input != null && ctx.Input.DryRun && nav != null && !nav.Arrived && nav.Blocker == Blocker.Stuck && nav.Taps > 0)
                return DryRun("navigate to " + what);
            TaskOutcome o = TaskOutcome.FromNav(nav, "Could not reach " + what + ": " + (nav == null ? "?" : nav.Why));
            if (o.Status != TaskStatus.Attention && (nav != null && nav.Blocker == Blocker.Unknown)) o.Status = TaskStatus.Blocked;
            return o;
        }

        /// <summary>Best effort: leave the game on Home. Never throws and never reports; a blocker simply leaves the screen as it is.</summary>
        public static void GoHome(TaskContext ctx, string task)
        {
            try { if (!IsCancelled(ctx)) GoTo(ctx, task, ScreenId.Home); }
            catch (Exception ex) { if (ctx.Log != null) ctx.Log("warn", "could not return to Home: " + ex.Message); }
        }

        // ================================================================ taps

        /// <summary>
        /// Taps a catalog target through SafeInput. Returns null when the tap was sent; otherwise the outcome that ends the task
        /// (a refusal, or a dry run). Nothing else in the tasks taps.
        /// </summary>
        public static TaskOutcome TapOrStop(TaskContext ctx, string task, Target target, ScreenId expected, string what, out InputResult result)
        {
            result = ctx.Input.Tap(target, expected, task);
            if (!result.Ok) return TaskOutcome.Refused(result, "Refused to tap " + what + ": " + result.Reason);
            if (!result.Sent) return DryRun("tap " + what);
            return null;
        }

        public static TaskOutcome TapOrStop(TaskContext ctx, string task, Target target, ScreenId expected, string what)
        {
            InputResult r;
            return TapOrStop(ctx, task, target, expected, what, out r);
        }

        // ================================================================ waiting and reading

        /// <summary>Waits until one of the screens is on display (trusted), polling, up to <paramref name="seconds"/>.</summary>
        public static WaitResult WaitFor(TaskContext ctx, double seconds, params ScreenId[] screens)
        {
            return ctx.Input.WaitFor(screens, TimeSpan.FromSeconds(seconds));
        }

        /// <summary>The fraction (0..1) of sampled pixels that differ between two frames.</summary>
        public static double Difference(Frame a, Frame b)
        {
            if (a == null || b == null || a.Width != b.Width || a.Height != b.Height) return 1;
            int total = 0, diff = 0;
            byte[] p = a.Bgra, q = b.Bgra;
            for (int y = 8; y < a.Height; y += 24)
                for (int x = 8; x < a.Width; x += 24)
                {
                    int i = (y * a.Width + x) * 4;
                    total++;
                    if (Math.Abs(p[i] - q[i]) + Math.Abs(p[i + 1] - q[i + 1]) + Math.Abs(p[i + 2] - q[i + 2]) > 24) diff++;
                }
            return total == 0 ? 0 : (double)diff / total;
        }

        /// <summary>Captures until two consecutive frames match (an animation stopped), at most about <paramref name="maxMs"/> ms.</summary>
        public static Frame WaitStable(TaskContext ctx, int maxMs = 3000, int pollMs = 300)
        {
            Frame prev = ctx.Input.Capture();
            for (int waited = 0; waited < maxMs; waited += pollMs)
            {
                if (IsCancelled(ctx)) break;
                Pause(ctx, pollMs);
                Frame cur = ctx.Input.Capture();
                if (Difference(prev, cur) < 0.005) return cur;
                prev = cur;
            }
            return prev;
        }

        /// <summary>Reads a screen up to <paramref name="tries"/> times (fresh frame each time) until the result is acceptable; returns the last one.</summary>
        public static T ReadUntil<T>(TaskContext ctx, Func<Frame, T> read, Func<T, bool> good, out Frame frame, int tries = 3, int pauseMs = 500)
        {
            T result = default(T);
            frame = null;
            for (int i = 0; i < tries; i++)
            {
                if (IsCancelled(ctx)) break;
                frame = ctx.Input.Capture();
                result = read(frame);
                if (good(result)) return result;
                if (i + 1 < tries) Pause(ctx, pauseMs);
            }
            return result;
        }

        // ================================================================ diagnostics

        /// <summary>Saves a frame next to SafeInput's refusal pictures (newest 200 kept). Returns the path, or null when saving is off or failed.</summary>
        public static string SaveDiagnostic(TaskContext ctx, Frame frame, string task, string why)
        {
            try
            {
                if (frame == null || ctx.Input == null || !ctx.Input.SaveDiagnostics) return null;
                string folder = ctx.Input.DiagnosticsFolder;
                if (folder == null) return null;
                Directory.CreateDirectory(folder);
                string slug = new string((why ?? "").ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
                if (slug.Length > 40) slug = slug.Substring(0, 40);
                string name = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + task + "-" + slug + ".png";
                string path = Path.Combine(folder, name);
                frame.SavePng(path);
                SafeInput.TrimDiagnostics(folder, path);
                return path;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Runtime.InteropServices.ExternalException)
            {
                Log.Warn("Could not save a diagnostics picture: " + ex.Message);
                return null;
            }
        }

        /// <summary>An Attention outcome that carries a saved picture of what was on screen.</summary>
        public static TaskOutcome AttentionWithFrame(TaskContext ctx, string task, Frame frame, string why, DateTime? nextDueUtc = null)
        {
            string file = SaveDiagnostic(ctx, frame, task, why);
            TaskOutcome o = TaskOutcome.NeedsOwner(why, nextDueUtc);
            o.DiagnosticFile = file;
            return o;
        }

        /// <summary>
        /// A known blocker screen (signed in on another device, maintenance, connection lost, the forced update page) that shows up in the middle of a flow, after a tap
        /// rather than during navigation, is the same blocker the navigator would have reported: the engine enters the hold or backs off instead
        /// of parking the task for good. Null when the classification is not one of those screens (or not trusted).
        /// </summary>
        public static TaskOutcome KnownBlocker(TaskContext ctx, string task, Classification seen, Frame frame, string what)
        {
            if (seen == null || seen.Confidence < ScreenClassifier.Trusted) return null;
            Blocker blocker;
            switch (seen.Id)
            {
                case ScreenId.LoggedInElsewhere: blocker = Blocker.LoggedInElsewhere; break;
                case ScreenId.Maintenance: blocker = Blocker.Maintenance; break;
                case ScreenId.ConnectionLost: blocker = Blocker.ConnectionLost; break;
                case ScreenId.UpdateRequired: blocker = Blocker.UpdateRequired; break;
                default: return null;
            }
            var o = new TaskOutcome
            {
                Status = TaskStatus.Blocked, Blocker = blocker, StopRound = true,
                Summary = "The game showed " + seen.Id + " (" + what + "). Nothing was tapped.", Detail = seen.ToString(),
                DiagnosticFile = SaveDiagnostic(ctx, frame, task, "blocker-" + seen.Id)
            };
            if (blocker == Blocker.LoggedInElsewhere)
            {
                o.Summary = "The game is signed in on another device (" + what + "). Nothing was tapped.";
                o.Status = TaskStatus.Attention;
                o.Attention = "The game is signed in on another device. Anvil Aide paused and will not reconnect.";
            }
            return o;
        }

        public static TaskOutcome FailWithFrame(TaskContext ctx, string task, Frame frame, string why, string detail = null)
        {
            TaskOutcome o = TaskOutcome.Fail(why, detail);
            o.DiagnosticFile = SaveDiagnostic(ctx, frame, task, why);
            return o;
        }
    }

    /// <summary>
    /// Base of the core chores: wraps <see cref="Execute"/> so that nothing escapes as an exception (a DeviceException stops the round,
    /// anything unexpected is a Failed outcome), and checks the context once.
    /// </summary>
    public abstract class CoreTask : ITask
    {
        public abstract string Id { get; }
        public virtual string Name { get { return TaskIds.DisplayName(Id); } }
        public abstract bool IsEnabled(AutomationSettings settings);

        public TaskOutcome Run(TaskContext ctx)
        {
            if (ctx == null || ctx.Input == null || ctx.Nav == null) return TaskOutcome.Fail("The task context has no input or navigator.");
            try
            {
                if (TaskHelpers.IsCancelled(ctx)) return TaskHelpers.Cancelled();
                // The settings snapshot may come from an older file: repair nulls (never throws) so no task trips over a missing section.
                if (ctx.Settings == null) ctx.Settings = new AutomationSettings();
                ctx.Settings.Normalize();
                return Execute(ctx) ?? TaskOutcome.Fail("The task returned no result.");
            }
            catch (Exception ex)
            {
                return TaskHelpers.FromException(Id, ex, ctx.Log);
            }
        }

        protected abstract TaskOutcome Execute(TaskContext ctx);
    }
}
