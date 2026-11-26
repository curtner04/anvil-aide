using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Keeps both pet egg slots hatching (DESIGN §7, SCREENS "Egg cycle", verified live 2026-11-05):
    /// Ready! -> tap the slot -> ready-egg popup -> Hatch (only when the popup reads complete) -> pet reveal (wait until it stops moving,
    /// one tap) -> the slot says Empty -> tap it -> empty-slot popup -> Hatch starts the next egg. No egg to offer means "No eggs" and a
    /// long recheck. Never taps Slot +1, never anything but a Hatch button that read "Hatch", never a Skip.
    /// </summary>
    public sealed class EggTask : CoreTask
    {
        /// <summary>How long to leave empty slots alone after the popup offered no egg.</summary>
        public static readonly TimeSpan NoEggsRecheck = TimeSpan.FromHours(6);

        const int MaxRounds = 8;

        public override string Id { get { return TaskIds.Eggs; } }
        public override bool IsEnabled(AutomationSettings settings) { return settings != null && settings.Eggs != null && settings.Eggs.Enabled; }

        sealed class RunState
        {
            public int Hatched, Started;
            public bool NoEggs;
            public DateTime? NoEggsCheckedUtc;
            public readonly int[] Actions = new int[2];
            public readonly List<string> Notes = new List<string>();
        }

        protected override TaskOutcome Execute(TaskContext ctx)
        {
            DateTime now = TaskHelpers.Now(ctx);
            EggStatus previous = ctx.Knowledge.Eggs;
            var run = new RunState();
            // An earlier "no eggs" answer stands for a few hours.
            bool noEggsKnown = previous != null && previous.NoEggs && previous.NoEggsCheckedUtc.HasValue && now - previous.NoEggsCheckedUtc.Value < NoEggsRecheck;
            run.NoEggs = noEggsKnown;
            run.NoEggsCheckedUtc = noEggsKnown ? previous.NoEggsCheckedUtc : null;

            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Pets);
            if (!nav.Arrived) return TaskHelpers.NavFailure(ctx, nav, "the Pets tab");

            TaskOutcome problem = null;
            for (int round = 0; round < MaxRounds; round++)
            {
                if (TaskHelpers.IsCancelled(ctx)) { problem = TaskHelpers.Cancelled(); break; }
                Frame frame;
                PetsInfo pets = TaskHelpers.ReadUntil(ctx, f => Readers.Pets(f, ctx.Ocr), p => p.Left.State != SlotState.Unknown && p.Right.State != SlotState.Unknown, out frame);
                if (pets == null || !pets.Ok) { problem = TaskHelpers.FailWithFrame(ctx, Id, frame, "Could not read the egg slots", pets == null ? null : string.Join("; ", pets.Notes)); break; }

                int pick = -1; bool hatch = false;
                EggSlot[] slots = { pets.Left, pets.Right };
                for (int i = 0; i < 2 && pick < 0; i++)
                {
                    if (run.Actions[i] >= 2) continue;
                    if (slots[i].State == SlotState.Ready) { pick = i; hatch = true; }
                    else if (slots[i].State == SlotState.Empty && !run.NoEggs) { pick = i; hatch = false; }
                }
                if (pick < 0) break;
                run.Actions[pick]++;
                SlotState before = slots[pick].State; int done = run.Hatched + run.Started;
                problem = hatch ? HatchReady(ctx, pick, run) : StartEmpty(ctx, pick, run);
                if (problem != null) break;
                if (run.Hatched + run.Started > done) SettleSlot(ctx, pick, before);   // only when a button was really pressed
            }

            // The final picture (even after a problem, so the dashboard shows what the slots look like now).
            EggStatus status = ReadStatus(ctx, previous, run);
            if (status != null) ctx.Knowledge.Eggs = status;

            if (problem != null) return problem;
            TaskHelpers.GoHome(ctx, Id);
            return Conclude(ctx, TaskHelpers.Now(ctx), status, run);
        }

        // ================================================================ a ready egg: hatch it, dismiss the reveal

        TaskOutcome HatchReady(TaskContext ctx, int side, RunState run)
        {
            string name = side == 0 ? "left" : "right";
            Target slot = side == 0 ? Catalog.Pets.LeftSlot : Catalog.Pets.RightSlot;
            TaskOutcome stop = TaskHelpers.TapOrStop(ctx, Id, slot, ScreenId.Pets, "the " + name + " egg slot (Ready!)");
            if (stop != null) return stop;

            WaitResult opened = TaskHelpers.WaitFor(ctx, 4, ScreenId.PetReady);
            if (!opened.Matched) return Unexpected(ctx, opened, "the egg popup did not open after tapping the " + name + " slot");

            Frame frame;
            EggInfo egg = TaskHelpers.ReadUntil(ctx, f => Readers.EggPopup(f, ctx.Ocr), e => e.Kind != EggPopupKind.Unknown, out frame);
            if (egg.Kind == EggPopupKind.HatchingEgg)
            {
                // The label said Ready! but the popup says the egg is still hatching: never press anything here (a Skip costs gems).
                run.Notes.Add(name + " egg is not complete yet");
                return ClosePopup(ctx, frame, name + " egg popup shows an egg that is still hatching");
            }
            if (egg.Kind != EggPopupKind.ReadyEgg || !egg.HatchButton)
            {
                TaskOutcome closed = ClosePopup(ctx, frame, "the " + name + " egg popup could not be read");
                return closed ?? TaskHelpers.FailWithFrame(ctx, Id, frame, "The " + name + " egg popup could not be read", string.Join("; ", egg.Notes));
            }

            InputResult tap;
            stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.EggPopup.Hatch, ScreenId.PetReady, "Hatch (" + name + " egg)", out tap);
            if (stop != null) return stop;
            run.Hatched++;

            // The reveal (or, if the game skips it, straight back to the Pets page).
            WaitResult next = TaskHelpers.WaitFor(ctx, 6, ScreenId.PetReveal, ScreenId.Pets);
            if (!next.Matched) return Unexpected(ctx, next, "the screen after Hatch was not the pet reveal");
            for (int attempt = 0; attempt < 3 && next.Last.Id == ScreenId.PetReveal; attempt++)
            {
                if (TaskHelpers.IsCancelled(ctx)) return TaskHelpers.Cancelled();
                TaskHelpers.WaitStable(ctx);   // the reveal animation must have stopped
                stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.PetReveal.Dismiss, ScreenId.PetReveal, "the pet reveal");
                if (stop != null) return stop;
                // Only the Pets page ends the reveal. Waiting for "Pets or PetReveal" would match the reveal that is still fading out
                // on the very first poll, and the next loop turn would tap a Pets page that SafeInput (rightly) refuses.
                next = TaskHelpers.WaitFor(ctx, 4, ScreenId.Pets);
                if (!next.Matched)
                {
                    if (next.Last != null && next.Last.Id == ScreenId.PetReveal && next.Last.Confidence >= ScreenClassifier.Trusted) continue;   // still showing: one more tap
                    return Unexpected(ctx, next, "the screen after dismissing the pet reveal");
                }
            }
            if (next.Last.Id != ScreenId.Pets) return TaskHelpers.FailWithFrame(ctx, Id, next.Frame, "The pet reveal did not go away", "still " + next.Last.Id);
            return null;
        }

        // ================================================================ an empty slot: start the next egg

        TaskOutcome StartEmpty(TaskContext ctx, int side, RunState run)
        {
            string name = side == 0 ? "left" : "right";
            Target slot = side == 0 ? Catalog.Pets.LeftSlot : Catalog.Pets.RightSlot;
            TaskOutcome stop = TaskHelpers.TapOrStop(ctx, Id, slot, ScreenId.Pets, "the empty " + name + " egg slot");
            if (stop != null) return stop;

            WaitResult opened = TaskHelpers.WaitFor(ctx, 4, ScreenId.PetReady);
            if (!opened.Matched) return Unexpected(ctx, opened, "the egg popup did not open after tapping the empty " + name + " slot");

            Frame frame;
            EggInfo egg = TaskHelpers.ReadUntil(ctx, f => Readers.EggPopup(f, ctx.Ocr), e => e.Kind != EggPopupKind.Unknown, out frame);
            if (egg.Kind == EggPopupKind.HatchingEgg)
            {
                // The slot label lagged behind: the egg we started a moment ago is already hatching. Nothing to press; close the popup.
                run.Notes.Add("the " + name + " slot is already hatching an egg");
                return ClosePopup(ctx, frame, "the " + name + " slot is already hatching");
            }
            if (egg.Kind == EggPopupKind.ReadyEgg)
            {
                // An empty slot cannot show a complete egg: something is not what we think. Look, do not press.
                string why = "the empty " + name + " slot opened an egg that is complete";
                TaskOutcome closed = ClosePopup(ctx, frame, why);
                return closed ?? TaskHelpers.AttentionWithFrame(ctx, Id, frame, "Unexpected egg popup: " + why);
            }
            if (egg.Kind != EggPopupKind.EmptySlot || !egg.HatchButton)
            {
                // Nothing to offer (no Hatch button): close the popup with its verified X.
                run.NoEggs = true;
                run.NoEggsCheckedUtc = TaskHelpers.Now(ctx);
                run.Notes.Add("no egg to start in the " + name + " slot");
                TaskHelpers.SaveDiagnostic(ctx, frame, Id, "no-eggs-popup");
                return ClosePopup(ctx, frame, "no egg left for the " + name + " slot");
            }

            InputResult tap;
            stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.EggPopup.Hatch, ScreenId.PetReady, "Hatch (start the next egg in the " + name + " slot)", out tap);
            if (stop != null) return stop;
            run.Started++;
            WaitResult back = TaskHelpers.WaitFor(ctx, 5, ScreenId.Pets);
            if (!back.Matched) return Unexpected(ctx, back, "the screen after starting an egg was not the Pets tab");
            return null;
        }

        /// <summary>
        /// After an action on a slot, waits (briefly, polling) until its label no longer says what it said before, so the next read does not
        /// act on a label that has not caught up with the game yet. A slot that never changes is left to the per-slot action limit.
        /// </summary>
        static void SettleSlot(TaskContext ctx, int side, SlotState before)
        {
            for (int i = 0; i < 8; i++)
            {
                if (TaskHelpers.IsCancelled(ctx)) return;
                try
                {
                    Frame frame = ctx.Input.Capture();
                    PetsInfo pets = Readers.Pets(frame, ctx.Ocr);
                    SlotState now = side == 0 ? pets.Left.State : pets.Right.State;
                    if (now != before && now != SlotState.Unknown) return;
                }
                catch (AnvilAide.Device.DeviceException) { return; }
                TaskHelpers.Pause(ctx, 300);
            }
        }

        /// <summary>Closes the egg popup with its verified X. Returns null when it is closed again, otherwise the outcome that ends the task.</summary>
        TaskOutcome ClosePopup(TaskContext ctx, Frame frame, string why)
        {
            TaskOutcome stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.EggPopup.Close, ScreenId.PetReady, "the egg popup's close button");
            if (stop != null) return stop;
            WaitResult w = TaskHelpers.WaitFor(ctx, 4, ScreenId.Pets);
            if (!w.Matched) return Unexpected(ctx, w, "the egg popup did not close (" + why + ")");
            return null;
        }

        /// <summary>The screen is not one we know how to continue from: do not tap, keep a picture, ask the owner.</summary>
        TaskOutcome Unexpected(TaskContext ctx, WaitResult w, string what)
        {
            Frame frame = w.Frame ?? ctx.Input.LastFrame;
            ScreenId seen = w.Last == null ? ScreenId.Unknown : w.Last.Id;
            TaskOutcome blocker = TaskHelpers.KnownBlocker(ctx, Id, w.Last, frame, what);
            if (blocker != null) return blocker;
            if (seen == ScreenId.Pets || seen == ScreenId.PetReady || seen == ScreenId.PetReveal)
                return TaskHelpers.FailWithFrame(ctx, Id, frame, "Egg flow stalled: " + what, "the screen is still " + seen);
            return TaskHelpers.AttentionWithFrame(ctx, Id, frame, "Unexpected screen in the egg flow: " + what + " (the screen reads " + seen + "). Nothing was tapped.");
        }

        // ================================================================ the result

        EggStatus ReadStatus(TaskContext ctx, EggStatus previous, RunState run)
        {
            Frame frame;
            DateTime now;
            PetsInfo pets;
            try
            {
                Classification c = ctx.Input.Look(out frame);
                if (c.Id != ScreenId.Pets || c.Confidence < ScreenClassifier.Trusted) return null;
                pets = TaskHelpers.ReadUntil(ctx, f => Readers.Pets(f, ctx.Ocr), p => p.Left.State != SlotState.Unknown && p.Right.State != SlotState.Unknown, out frame);
            }
            catch (Exception ex) when (ex is AnvilAide.Device.DeviceException) { return null; }
            if (pets == null || !pets.Ok) return null;
            now = TaskHelpers.Now(ctx);
            bool sameDay = previous != null && previous.ObservedUtc.Date == now.Date;
            return new EggStatus
            {
                ObservedUtc = now,
                Left = ToState(pets.Left, now),
                Right = ToState(pets.Right, now),
                NoEggs = run.NoEggs && (pets.Left.State == SlotState.Empty || pets.Right.State == SlotState.Empty),
                NoEggsCheckedUtc = run.NoEggs ? run.NoEggsCheckedUtc : null,
                HatchedToday = (sameDay ? previous.HatchedToday : 0) + run.Hatched
            };
        }

        static EggSlotState ToState(EggSlot s, DateTime now)
        {
            var state = new EggSlotState { Label = s.Text ?? "" };
            switch (s.State)
            {
                case SlotState.Timer: state.State = "hatching"; state.ReadyUtc = now + s.Remaining.GetValueOrDefault(); break;
                case SlotState.Ready: state.State = "ready"; break;
                case SlotState.Empty: state.State = "empty"; break;
                default: state.State = "unknown"; break;
            }
            return state;
        }

        TaskOutcome Conclude(TaskContext ctx, DateTime now, EggStatus status, RunState run)
        {
            var parts = new List<string>();
            if (run.Hatched > 0) parts.Add("hatched " + run.Hatched);
            if (run.Started > 0) parts.Add("started " + run.Started);

            DateTime? earliest = null;
            string slots = "";
            if (status != null)
            {
                foreach (EggSlotState s in new[] { status.Left, status.Right })
                    if (s.ReadyUtc.HasValue && (!earliest.HasValue || s.ReadyUtc.Value < earliest.Value)) earliest = s.ReadyUtc;
                slots = "left " + Describe(status.Left, now) + ", right " + Describe(status.Right, now);
            }

            bool noEggs = status != null && status.NoEggs;
            DateTime? next = earliest;
            if (noEggs)
            {
                DateTime recheck = (status.NoEggsCheckedUtc ?? now) + NoEggsRecheck;
                if (!next.HasValue || recheck < next.Value) next = recheck;
            }
            // A slot that is ready but could not be hatched, or one that could not be read, is retried by the scheduler's normal recheck.
            string did = parts.Count > 0 ? char.ToUpperInvariant(parts[0][0]) + string.Join(", ", parts).Substring(1) + ". " : "";
            string summary = did + (noEggs ? "No eggs left to start. " : "") + (slots.Length > 0 ? "Eggs: " + slots + "." : "Eggs checked.");
            if (noEggs && parts.Count == 0) summary = "No eggs. " + (slots.Length > 0 ? "Slots: " + slots + "." : "");

            if (parts.Count > 0) return TaskOutcome.Done(summary.Trim(), next);
            return TaskOutcome.Nothing(summary.Trim(), next);
        }

        static string Describe(EggSlotState s, DateTime now)
        {
            switch (s.State)
            {
                case "hatching": return s.ReadyUtc.HasValue ? TaskHelpers.Duration(s.ReadyUtc.Value - now) : "hatching";
                case "ready": return "ready";
                case "empty": return "empty";
                default: return "unknown";
            }
        }
    }
}
