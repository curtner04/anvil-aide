using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using AnvilAide.Teach;
using AnvilAide.Vision;

namespace AnvilAide.Engine
{
    /// <summary>
    /// Teach (0.6.0): recording the owner's own touches, drafting, rehearsing and approving routines, running approved ones by hand, and teaching
    /// a screen's close button. Recording only watches (getevent and screenshots); every taught tap goes through SafeInput.TapTaught / DragTaught /
    /// TapTaughtClose. While a recording runs, no round starts and no passive watch runs, so nothing Anvil Aide sends ends up in the recording.
    /// </summary>
    public sealed partial class EngineHost
    {
        TeachStore teachStoreField;
        readonly object teachGate = new object();
        volatile TeachRecorder recorder;
        string lastTeachMessage = "";

        TeachStore TeachData
        {
            get
            {
                lock (teachGate)
                {
                    if (teachStoreField == null) teachStoreField = svc.TeachStore ?? new TeachStore();
                    return teachStoreField;
                }
            }
        }

        /// <summary>True while a Teach recording is running (rounds and the passive watch wait).</summary>
        bool Recording { get { return recorder != null; } }

        TaughtTask TaughtTaskInstance { get { return scheduler.Find(TaskIds.Taught) as TaughtTask; } }

        /// <summary>Gives the task and SafeInput the taught store and screens (constructor and after every change).</summary>
        void WireTeach()
        {
            TaughtTask t = TaughtTaskInstance;
            if (t != null && t.Store == null) t.Store = TeachData;
            SafeInput input = link.Input;
            if (input == null) return;
            try { input.TaughtScreens = TeachData.Screens(); }
            catch (Exception ex) { Log.Warn("Teach: the taught screens could not be read: " + ex.Message); }
        }

        string TeachRefusal()
        {
            if (Recording) return "A Teach recording is running. Stop it first.";
            string play = PlayRefusal(true);
            if (play != null) return play;
            if (roundActive || manualActive) return "A task is running. Try again when it is done.";
            return null;
        }

        public CommandResult StartTeachRecording(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return CommandResult.Fail("Give the routine a name first.");
            string refusal = TeachRefusal();
            if (refusal != null) return CommandResult.Fail(refusal);
            var touchLink = link as ITouchLink;
            if (touchLink == null) return CommandResult.Fail("This connection cannot watch touches.");
            CommandResult result = OnEngine(() =>
            {
                string again = TeachRefusal();
                if (again != null) return CommandResult.Fail(again);
                try
                {
                    string problem;
                    if (!link.Connected && !SafeConnect(out problem)) return CommandResult.Fail("Cannot reach BlueStacks: " + problem);
                    SafeInput input = link.Input;
                    if (input == null) return CommandResult.Fail("The game is not connected.");
                    ITouchSource source = touchLink.OpenTouchSource();
                    string failure;
                    TeachRecorder r = TeachRecorder.Start(name, source, input.CaptureFunc, TeachData, clock, out failure);
                    if (r == null) return CommandResult.Fail(failure ?? "The recording could not start.");
                    recorder = r;
                    lastTeachMessage = "Recording '" + r.Name + "'. Play the steps in BlueStacks, then press Stop.";
                    return CommandResult.Success(lastTeachMessage);
                }
                catch (Exception ex) { Log.Error("Teach: the recording could not start", ex); return CommandResult.Fail("The recording could not start: " + ex.Message); }
                finally { PublishSnapshot(); }
            }, 15000);
            return result ?? CommandResult.Fail("The engine is busy; try again in a moment.");
        }

        public CommandResult StopTeachRecording()
        {
            TeachRecorder r = recorder;
            if (r == null) return CommandResult.Fail("No recording is running.");
            try
            {
                TeachRecording rec = r.Stop();
                recorder = null;
                if (rec == null || rec.Touches.Count == 0)
                {
                    lastTeachMessage = "The recording '" + r.Name + "' caught no touches" + (string.IsNullOrEmpty(r.Problem) ? "." : ": " + r.Problem);
                    return CommandResult.Fail(lastTeachMessage);
                }
                TaughtRoutine routine = new Drafter(TeachData, link.Ocr, clock).Draft(rec);
                TeachData.Save(routine);
                lastTeachMessage = "Drafted '" + routine.Name + "': " + routine.Steps.Count + " step(s) kept, " + routine.Removed.Count + " left out. Rehearse it next.";
                Log.Info("Teach: " + lastTeachMessage);
                return CommandResult.Success(lastTeachMessage);
            }
            catch (Exception ex)
            {
                recorder = null;
                Log.Error("Teach: the recording could not be drafted", ex);
                return CommandResult.Fail("The recording could not be drafted: " + ex.Message);
            }
            finally { Wake(); PublishSnapshot(); }
        }

        public TeachStatus GetTeachStatus()
        {
            TeachRecorder r = recorder;
            TaughtTask t = TaughtTaskInstance;
            return new TeachStatus
            {
                Recording = r != null,
                RecordingName = r == null ? "" : r.Name,
                Touches = r == null ? 0 : r.TouchCount,
                Problem = r == null ? "" : (r.Problem ?? ""),
                Running = currentTask == TaskIds.Taught,
                Queued = t == null ? new List<string>() : t.Queued.ToList(),
                Message = lastTeachMessage ?? "",
            };
        }

        public CommandResult RehearseTaught(string slug)
        {
            try
            {
                TaughtRoutine routine = TeachData.Load(slug);
                if (routine == null) return CommandResult.Fail("That routine no longer exists.");
                if (link.Ocr == null) { string p; if (!link.Connected) SafeConnect(out p); }
                string problem = RoutineCheck.Rehearse(routine, TeachData, link.Ocr, clock.UtcNow);
                TeachData.Save(routine);
                return problem == null ? CommandResult.Success("Rehearsed '" + routine.Name + "': every step passed its checks. Approve it to run it.")
                                       : CommandResult.Fail("Rehearsal stopped: " + problem);
            }
            catch (Exception ex) { return CommandResult.Fail("The rehearsal failed: " + ex.Message); }
            finally { RaiseChanged(); }
        }

        public CommandResult ApproveTaught(string slug)
        {
            try
            {
                TaughtRoutine routine = TeachData.Load(slug);
                if (routine == null) return CommandResult.Fail("That routine no longer exists.");
                string problem = RoutineCheck.Approve(routine, clock.UtcNow);
                if (problem != null) return CommandResult.Fail(problem);
                TeachData.Save(routine);
                Log.Info("Teach: approved '" + routine.Name + "'.");
                return CommandResult.Success("Approved '" + routine.Name + "'. It runs only when you press Run.");
            }
            catch (Exception ex) { return CommandResult.Fail("Approving failed: " + ex.Message); }
            finally { RaiseChanged(); }
        }

        public CommandResult RunTaught(IList<string> slugs)
        {
            if (slugs == null || slugs.Count == 0) return CommandResult.Fail("Choose a routine to run.");
            if (Recording) return CommandResult.Fail("A Teach recording is running. Stop it first.");
            TaughtTask t = TaughtTaskInstance;
            if (t == null) return CommandResult.Fail("Taught routines are not available.");
            var ready = new List<string>();
            var skipped = new List<string>();
            foreach (string slug in slugs)
            {
                TaughtRoutine r = TeachData.Load(slug);
                if (r != null && r.Approved && r.EnabledSteps > 0) ready.Add(slug);
                else skipped.Add(r == null ? slug : r.Name);
            }
            if (ready.Count == 0) return CommandResult.Fail("None of these routines is approved yet. Rehearse and approve them first.");
            string refusal = PlayRefusal(true);
            if (refusal != null) return CommandResult.Fail(refusal);
            WireTeach();
            t.Enqueue(ready);
            CommandResult result = RunNow(TaskIds.Taught, false);
            if (!result.Ok) { t.ClearQueue(); return result; }
            return CommandResult.Success("Queued " + ready.Count + " routine(s)" + (skipped.Count == 0 ? "." : "; not approved, skipped: " + string.Join(", ", skipped) + "."));
        }

        public CommandResult TeachScreen(string framePath, int x, int y, string name)
        {
            try
            {
                if (link.Ocr == null) { string p; if (!link.Connected) SafeConnect(out p); }
                var teacher = new ScreenTeacher(TeachData, link.Ocr, clock);
                TeachScreenResult r = teacher.Teach(framePath, x, y, name, ScreenTeacher.KnownSamples(Paths.Diagnostics));
                if (!r.Ok) return CommandResult.Fail(r.Problem);
                WireTeach();
                Log.Info("Teach: taught the screen '" + r.Screen.Name + "' (close at " + r.Screen.CloseX + "," + r.Screen.CloseY + ").");
                return CommandResult.Success(r.Message);
            }
            catch (Exception ex) { return CommandResult.Fail("Teaching the screen failed: " + ex.Message); }
            finally { RaiseChanged(); }
        }

        public CommandResult ForgetTaughtScreen(string slug)
        {
            try
            {
                if (!TeachData.ForgetScreen(slug)) return CommandResult.Fail("That taught screen no longer exists.");
                WireTeach();
                return CommandResult.Success("Forgot the taught screen.");
            }
            catch (Exception ex) { return CommandResult.Fail("Forgetting failed: " + ex.Message); }
            finally { RaiseChanged(); }
        }

        /// <summary>Called after the UI edited routines or screens directly in the store: re-reads the taught screens into SafeInput.</summary>
        public void TeachChanged()
        {
            WireTeach();
            RaiseChanged();
        }

        void StopRecordingOnExit()
        {
            TeachRecorder r = recorder;
            if (r == null) return;
            try { r.Stop(); } catch (Exception) { }
            recorder = null;
        }
    }
}
