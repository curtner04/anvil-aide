using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Base of the battle / gear / clan tasks: one try/catch so a task never throws for game-state or device reasons, and the
    /// shared outcome helpers. Subclasses implement <see cref="RunCore"/>.
    /// </summary>
    public abstract class BattleTaskBase : ITask
    {
        public abstract string Id { get; }
        public abstract string Name { get; }
        public abstract bool IsEnabled(AutomationSettings settings);

        public TaskOutcome Run(TaskContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException("ctx");
            try
            {
                if (BattleSupport.IsCancelled(ctx)) return BattleSupport.Cancelled();
                return RunCore(ctx) ?? TaskOutcome.Fail(Name + " produced no result.");
            }
            catch (DeviceException ex)
            {
                ctx.Warn(Name + ": the emulator did not answer: " + ex.Message);
                TaskOutcome lost = TaskOutcome.Fail("The emulator did not answer: " + ex.Message, ex.Message);
                lost.StopRound = true;        // the next task would only hit the same dead connection; the engine drops the link, the next round reconnects
                lost.ConnectionLost = true;
                return lost;
            }
            catch (OperationCanceledException)
            {
                return BattleSupport.Cancelled();
            }
            catch (Exception ex)
            {
                Log.Error(Name + " failed", ex);
                ctx.Warn(Name + " failed: " + ex.GetType().Name + ": " + ex.Message);
                return TaskOutcome.Fail(Name + " hit an unexpected error: " + ex.Message, ex.ToString());
            }
        }

        protected abstract TaskOutcome RunCore(TaskContext ctx);
    }

    /// <summary>Helpers shared by the battle / gear / clan tasks (and PassiveWatch).</summary>
    public static class BattleSupport
    {
        /// <summary>The daily reset (dungeon keys, PvP tickets) is at 00:00 UTC; a task that waits for it runs this long after.</summary>
        public static readonly TimeSpan ResetGrace = TimeSpan.FromMinutes(2);

        /// <summary>Time to wait for a popup or page to open after a tap.</summary>
        public static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(5);

        /// <summary>The most recent 00:00 UTC at or before <paramref name="nowUtc"/>.</summary>
        public static DateTime LastResetUtc(DateTime nowUtc)
        {
            return new DateTime(nowUtc.Year, nowUtc.Month, nowUtc.Day, 0, 0, 0, DateTimeKind.Utc);
        }

        /// <summary>The next 00:00 UTC strictly after <paramref name="nowUtc"/>, plus <see cref="ResetGrace"/>.</summary>
        public static DateTime NextResetUtc(DateTime nowUtc)
        {
            return LastResetUtc(nowUtc).AddDays(1) + ResetGrace;
        }

        public static bool IsCancelled(TaskContext ctx)
        {
            return ctx.Cancel.IsCancellationRequested;
        }

        public static TaskOutcome Cancelled()
        {
            return new TaskOutcome { Status = TaskStatus.Blocked, Summary = "Stopped on request before it finished." };
        }

        public static TaskOutcome BlockedOutcome(string summary, string detail = null, string diagnosticFile = null, DateTime? nextDue = null)
        {
            return new TaskOutcome { Status = TaskStatus.Blocked, Summary = summary ?? "", Detail = detail, DiagnosticFile = diagnosticFile, NextDueUtc = nextDue };
        }

        /// <summary>Moves to a screen with the task's name and the reward setting; returns the navigator's verdict.</summary>
        public static NavResult Go(TaskContext ctx, string taskId, ScreenId target)
        {
            var options = new NavOptions { Task = taskId, CollectOfflineReward = RewardOptions.CollectsOnTheWay(ctx.Settings), CloseAnnouncements = ctx.Settings == null || ctx.Settings.CloseAnnouncements };
            NavResult walked = ctx.Nav.GoTo(target, options);
            if (ctx.Knowledge != null) ctx.Knowledge.NoteAnnouncements(walked.ClosedAnnouncements);
            return walked;
        }

        /// <summary>Leaves the game on Home when it can; never throws and never reports (the task's own outcome stands).</summary>
        public static void TryHome(TaskContext ctx, string taskId)
        {
            try
            {
                if (ctx.Nav == null || IsCancelled(ctx)) return;
                Go(ctx, taskId, ScreenId.Home);
            }
            catch (Exception ex) { ctx.Warn("Could not return to Home: " + ex.Message); }
        }

        public static Classification Look(TaskContext ctx, out Frame frame)
        {
            return ctx.Input.Look(out frame);
        }

        public static bool Trusted(Classification c, ScreenId id)
        {
            return c != null && c.Id == id && c.Confidence >= ScreenClassifier.Trusted;
        }

        /// <summary>True for a frame that is not any screen Anvil Aide knows (so nothing may be tapped on it).</summary>
        public static bool IsUnknown(Classification c)
        {
            return c == null || c.Id == ScreenId.Unknown || c.Confidence < ScreenClassifier.Trusted;
        }

        /// <summary>Saves a frame under the diagnostics folder (capped like SafeInput's) and returns its path, or null.</summary>
        public static string SaveFrame(TaskContext ctx, Frame frame, string tag)
        {
            if (frame == null || ctx.Input == null || !ctx.Input.SaveDiagnostics) return null;
            try
            {
                string folder = ctx.Input.DiagnosticsFolder;
                if (folder == null) return null;
                Directory.CreateDirectory(folder);
                string safe = new string((tag ?? "frame").Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
                string path = Path.Combine(folder, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + safe + ".png");
                frame.SavePng(path);
                SafeInput.TrimDiagnostics(folder, path);
                return path;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Runtime.InteropServices.ExternalException)
            {
                ctx.Warn("Could not save a diagnostics picture: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// The screen is one Anvil Aide has never seen: stop, tap nothing more, keep the frame, and tell the owner which capture is needed.
        /// </summary>
        public static TaskOutcome NeedsCapture(TaskContext ctx, string what, Frame frame, DateTime? nextDue, string detail = null)
        {
            string file = SaveFrame(ctx, frame, "needs-capture-" + what);
            string text = "Anvil Aide needs a capture of the " + what + " screen: it does not recognise it, so it stopped and tapped nothing more.";
            ctx.Warn(text + (file == null ? "" : " Saved " + file));
            return new TaskOutcome { Status = TaskStatus.Attention, Summary = text, Attention = text, NextDueUtc = nextDue, Detail = detail, DiagnosticFile = file };
        }

        /// <summary>Whether two names read from the screen are the same player/dungeon, allowing OCR slips.</summary>
        public static bool SameName(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            int slips = Math.Max(1, Math.Min(a.Length, b.Length) / 6);
            return Fuzzy.Whole(a.Trim(), b.Trim()) <= slips;
        }

        public static string Pct(double p)
        {
            return (p * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
        }

        public static string Amount(double v)
        {
            double a = Math.Abs(v);
            string[] suffix = { "", "k", "m", "b", "t", "q" };
            int i = 0;
            while (a >= 1000 && i < suffix.Length - 1) { a /= 1000; i++; }
            string s = a >= 100 ? a.ToString("0", System.Globalization.CultureInfo.InvariantCulture) : a >= 10 ? a.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) : a.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            return (v < 0 ? "-" : "") + s + suffix[i];
        }

        /// <summary>Appends to the history, never throwing (a full disk must not fail a chore that already did its work).</summary>
        public static void TryAppend(TaskContext ctx, string name, object record)
        {
            try { if (ctx.History != null) ctx.History.Append(name, record); }
            catch (Exception ex) { ctx.Warn("Could not write history '" + name + "': " + ex.Message); }
        }
    }
}
