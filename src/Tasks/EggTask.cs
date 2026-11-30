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
    /// 0.6.1 (the owner, 2026-11-28): an empty slot can instead get the lowest or the rarest egg, picked from the Pets list (the game sorts it rarest first;
    /// an egg's own popup starts it, live 2026-11-28 research\live-w28\eggs), and the rarest egg can be lined up to be ready when a chosen war day starts,
    /// kept unhatched until then, and hatched as the day begins (DESIGN §7).
    /// </summary>
    public sealed class EggTask : CoreTask
    {
        /// <summary>How long to leave empty slots alone after the popup offered no egg.</summary>
        public static readonly TimeSpan NoEggsRecheck = TimeSpan.FromHours(6);
        /// <summary>How long the rarest egg's rarity and hatch time, read from its popup, are trusted before the line-up looks again.</summary>
        public static readonly TimeSpan RarestRecheck = TimeSpan.FromHours(24);
        /// <summary>The line-up looks at the rarest egg only when the war day is this close.</summary>
        public static readonly TimeSpan LineUpHorizon = TimeSpan.FromDays(3);

        const int MaxRounds = 8;
        const int DragX = 100, FlingFromY = 860, FlingToY = 530, FlingMs = 900, MaxPages = 40;

        public override string Id { get { return TaskIds.Eggs; } }
        public override bool IsEnabled(AutomationSettings settings) { return settings != null && settings.Eggs != null && settings.Eggs.Enabled; }

        sealed class RunState
        {
            public int Hatched, Started;
            public bool NoEggs;
            public DateTime? NoEggsCheckedUtc;
            public readonly int[] Actions = new int[2];
            public readonly List<string> Notes = new List<string>();

            // 0.6.1
            public EggOptions Options;
            public int LinedUpSide = -1, LinedUpDay;
            public string LinedUpRarity;
            public DateTime? LinedUpForUtc;
            public Dictionary<string, double> HatchMinutes = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            public string RarestSeen, LowestSeen;
            public DateTime? RarestSeenUtc;
            /// <summary>The next chosen war day (the one running now counts), when the war's calendar is known.</summary>
            public bool CalendarKnown;
            public DateTime DayStart;
            public int Day;
            /// <summary>The next chosen war day that has not started yet: the one an egg is lined up for (day 5 while day 3 runs).</summary>
            public DateTime LineStart;
            public int LineDay;
            /// <summary>A slot whose ready egg was kept for the war day this run.</summary>
            public int Held = -1;

            /// <summary>Line-up is on, the next chosen day has not started, and no egg is lined up for it yet.</summary>
            public bool LineUpPending(DateTime now)
            {
                return Options.LineUpForWar && CalendarKnown && now < LineStart && !(LinedUpForUtc.HasValue && LinedUpForUtc.Value == LineStart);
            }

            /// <summary>The egg in this slot waits for its war day.</summary>
            public bool Holds(int side, DateTime now)
            {
                return LinedUpForUtc.HasValue && now < LinedUpForUtc.Value && (LinedUpSide == side);
            }

            public void ClearLineUp() { LinedUpSide = -1; LinedUpRarity = null; LinedUpForUtc = null; LinedUpDay = 0; }
        }

        protected override TaskOutcome Execute(TaskContext ctx)
        {
            DateTime now = TaskHelpers.Now(ctx);
            EggStatus previous = ctx.Knowledge.Eggs;
            var run = new RunState { Options = ctx.Settings.Eggs ?? new EggOptions() };
            // An earlier "no eggs" answer stands for a few hours.
            bool noEggsKnown = previous != null && previous.NoEggs && previous.NoEggsCheckedUtc.HasValue && now - previous.NoEggsCheckedUtc.Value < NoEggsRecheck;
            run.NoEggs = noEggsKnown;
            run.NoEggsCheckedUtc = noEggsKnown ? previous.NoEggsCheckedUtc : null;
            Carry(previous, run, now);
            run.CalendarKnown = EggPlan.NextWarDay(ctx.Knowledge.ClanWar, run.Options.WarDays, now, out run.DayStart, out run.Day);
            run.LineStart = run.DayStart; run.LineDay = run.Day;
            if (run.CalendarKnown && run.DayStart <= now)
            {
                // A chosen day is running: the line-up is for the next one, which can be the next day (3 and 4) or next week's.
                DateTime next; int nextDay;
                if (EggPlan.NextWarDay(ctx.Knowledge.ClanWar, run.Options.WarDays, run.DayStart + EggPlan.Day, out next, out nextDay)) { run.LineStart = next; run.LineDay = nextDay; }
            }

            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Pets);
            if (!nav.Arrived) return TaskHelpers.NavFailure(ctx, nav, "the Pets tab");

            TaskOutcome problem = null;
            // The line-up needs the rarest egg's rarity and hatch time: read from its popup in the Pets list (free; closed again with its X).
            if (run.Options.LineUpForWar && run.CalendarKnown && run.LineUpPending(now) && run.LineStart - now < LineUpHorizon
                && (run.RarestSeen == null || !run.RarestSeenUtc.HasValue || now - run.RarestSeenUtc.Value > RarestRecheck))
            {
                EggInfo peek;
                problem = FromList(ctx, true, false, run, out peek);
            }

            for (int round = 0; round < MaxRounds && problem == null; round++)
            {
                if (TaskHelpers.IsCancelled(ctx)) { problem = TaskHelpers.Cancelled(); break; }
                Frame frame;
                PetsInfo pets = TaskHelpers.ReadUntil(ctx, f => Readers.Pets(f, ctx.Ocr), p => p.Left.State != SlotState.Unknown && p.Right.State != SlotState.Unknown, out frame);
                if (pets == null || !pets.Ok) { problem = TaskHelpers.FailWithFrame(ctx, Id, frame, "Could not read the egg slots", pets == null ? null : string.Join("; ", pets.Notes)); break; }

                now = TaskHelpers.Now(ctx);
                EggSlot[] slots = { pets.Left, pets.Right };
                CheckLineUp(run, slots, now);

                int pick = -1; bool hatch = false;
                for (int i = 0; i < 2 && pick < 0; i++)
                {
                    if (run.Actions[i] >= 2) continue;
                    if (slots[i].State == SlotState.Ready)
                    {
                        if (run.Holds(i, now)) { run.Held = i; continue; }   // kept for the war day
                        pick = i; hatch = true;
                    }
                    else if (slots[i].State == SlotState.Empty && !run.NoEggs) { pick = i; hatch = false; }
                }
                if (pick < 0) break;
                run.Actions[pick]++;
                SlotState before = slots[pick].State; int done = run.Hatched + run.Started;
                int emptyBefore = slots.Count(s => s.State == SlotState.Empty);
                bool fromList;
                problem = hatch ? HatchReady(ctx, pick, run) : StartNext(ctx, pick, slots, run, out fromList);
                if (problem != null) break;
                if (run.Hatched + run.Started > done) SettleSlot(ctx, pick, before, emptyBefore);   // only when a button was really pressed
            }

            // The final picture (even after a problem, so the dashboard shows what the slots look like now).
            EggStatus status = ReadStatus(ctx, previous, run);
            if (status != null) ctx.Knowledge.Eggs = status;

            if (problem != null) return problem;
            TaskHelpers.GoHome(ctx, Id);
            return Conclude(ctx, TaskHelpers.Now(ctx), status, run);
        }

        /// <summary>The line-up and what the list showed, from the last run.</summary>
        static void Carry(EggStatus previous, RunState run, DateTime now)
        {
            if (previous == null) return;
            if (previous.HatchMinutes != null) foreach (KeyValuePair<string, double> kv in previous.HatchMinutes) if (kv.Key != null && kv.Value > 0) run.HatchMinutes[kv.Key] = kv.Value;
            run.RarestSeen = previous.RarestSeen; run.LowestSeen = previous.LowestSeen; run.RarestSeenUtc = previous.RarestSeenUtc;
            if (previous.LinedUpForUtc.HasValue && now < previous.LinedUpForUtc.Value + EggPlan.Day)
            {
                run.LinedUpSide = previous.LinedUpSide; run.LinedUpRarity = previous.LinedUpRarity;
                run.LinedUpForUtc = previous.LinedUpForUtc; run.LinedUpDay = previous.LinedUpDay;
            }
        }

        /// <summary>A lined-up slot that is empty now was hatched (by hand, or the egg is gone): the line-up is over.</summary>
        void CheckLineUp(RunState run, EggSlot[] slots, DateTime now)
        {
            if (!run.LinedUpForUtc.HasValue) return;
            if (now >= run.LinedUpForUtc.Value + EggPlan.Day) { run.ClearLineUp(); return; }
            if (run.LinedUpSide >= 0 && slots[run.LinedUpSide].State == SlotState.Empty)
            {
                run.Notes.Add("the lined-up " + (run.LinedUpRarity ?? "") + " egg is no longer in its slot");
                run.ClearLineUp();
            }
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

            // The lined-up egg, when the slot it went into was not seen: its rarity says so. Keep it for the war day.
            DateTime now = TaskHelpers.Now(ctx);
            string rarity = EggPlan.RarityOf(egg.Rarity);
            if (run.LinedUpForUtc.HasValue && now < run.LinedUpForUtc.Value && run.LinedUpSide < 0 && rarity != null
                && string.Equals(rarity, run.LinedUpRarity, StringComparison.OrdinalIgnoreCase))
            {
                run.LinedUpSide = side; run.Held = side;
                return ClosePopup(ctx, frame, "the " + rarity + " egg waits for war day " + run.LinedUpDay);
            }

            InputResult tap;
            stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.EggPopup.Hatch, ScreenId.PetReady, "Hatch (" + name + " egg)", out tap);
            if (stop != null) return stop;
            run.Hatched++;
            if (run.LinedUpForUtc.HasValue && run.LinedUpSide == side)
            {
                run.Notes.Add("hatched the lined-up " + (run.LinedUpRarity ?? "") + " egg on war day " + run.LinedUpDay);
                run.ClearLineUp();
            }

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

        /// <summary>Which egg an empty slot gets: the line-up's rarest egg, the lowest or the rarest from the list, or the slot's own offer.</summary>
        TaskOutcome StartNext(TaskContext ctx, int side, EggSlot[] slots, RunState run, out bool fromList)
        {
            fromList = false;
            DateTime now = TaskHelpers.Now(ctx);
            string order = Order(run, now);
            EggInfo started;
            if (run.LineUpPending(now))
            {
                TimeSpan rarest = EggPlan.HatchEstimate(run.RarestSeen ?? "Legendary", run.HatchMinutes);
                TimeSpan? usual = order == EggOrders.Rarest ? rarest : order == EggOrders.Lowest ? EggPlan.HatchEstimate(run.LowestSeen ?? "Common", run.HatchMinutes) : (TimeSpan?)null;
                if (usual.HasValue && EggPlan.TimeToLineUp(now, run.LineStart, usual.Value, rarest))
                {
                    fromList = true;
                    return LineUp(ctx, side, slots, run);
                }
            }
            if (order == EggOrders.Lowest || order == EggOrders.Rarest)
            {
                fromList = true;
                return FromList(ctx, order == EggOrders.Rarest, true, run, out started);
            }
            return StartEmpty(ctx, side, slots, run);
        }

        /// <summary>The order in force now: the chosen one, or the slot's own offer outside the war days when it is only for them.</summary>
        static string Order(RunState run, DateTime now)
        {
            string order = run.Options.Order ?? EggOrders.Game;
            if (order != EggOrders.Game && run.Options.OrderOnWarDaysOnly)
            {
                bool inDay = run.CalendarKnown && run.DayStart <= now;
                if (!inDay) return EggOrders.Game;
            }
            return order;
        }

        /// <summary>Starts the rarest egg for the war day and notes which slot it went into.</summary>
        TaskOutcome LineUp(TaskContext ctx, int side, EggSlot[] slots, RunState run)
        {
            EggInfo egg;
            TaskOutcome stop = FromList(ctx, true, true, run, out egg);
            if (stop != null || egg == null) return stop;
            run.LinedUpForUtc = run.LineStart; run.LinedUpDay = run.LineDay; run.LinedUpRarity = EggPlan.RarityOf(egg.Rarity);
            run.LinedUpSide = WhichSlotStarted(ctx, side, slots);
            DateTime now = TaskHelpers.Now(ctx);
            run.Notes.Add("lined up a " + run.LinedUpRarity + " egg for war day " + run.LineDay + " (ready in " + TaskHelpers.Duration(egg.HatchTime ?? TimeSpan.Zero)
                + ", the day starts in " + TaskHelpers.Duration(run.LineStart - now) + ")");
            return null;
        }

        /// <summary>The slot that was empty before and is hatching now (the game puts a list egg into a free slot of its choosing); -1 when not seen.</summary>
        int WhichSlotStarted(TaskContext ctx, int side, EggSlot[] before)
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (TaskHelpers.IsCancelled(ctx)) break;
                try
                {
                    PetsInfo now = Readers.Pets(ctx.Input.Capture(), ctx.Ocr);
                    EggSlot[] after = { now.Left, now.Right };
                    foreach (int i in new[] { side, 1 - side })
                        if (before[i].State == SlotState.Empty && after[i].State == SlotState.Timer) return i;
                }
                catch (AnvilAide.Device.DeviceException) { break; }
                TaskHelpers.Pause(ctx, 300);
            }
            return -1;
        }

        TaskOutcome StartEmpty(TaskContext ctx, int side, EggSlot[] slots, RunState run)
        {
            string name = side == 0 ? "left" : "right";
            Target slot = side == 0 ? Catalog.Pets.LeftSlot : Catalog.Pets.RightSlot;
            TaskOutcome stop = TaskHelpers.TapOrStop(ctx, Id, slot, ScreenId.Pets, "the empty " + name + " egg slot");
            if (stop != null) return stop;

            WaitResult opened = TaskHelpers.WaitFor(ctx, 4, ScreenId.PetReady);
            if (!opened.Matched)
            {
                // Live 2026-11-27 and 2026-11-30: with no egg left, tapping an empty slot opens nothing and the Pets tab stays as it was.
                // When the Pets list confirms there is no egg, that is "no eggs" (the 6-hour recheck), not a stall, and the other slot's
                // Ready! egg is still hatched this run. An egg in the list means the popup really should have opened: that stays a stall.
                if (StillOnPets(opened))
                {
                    TaskOutcome looked;
                    Rect? anyEgg = FirstEgg(ctx, out looked);
                    if (looked != null) return looked;
                    if (!anyEgg.HasValue)
                    {
                        run.NoEggs = true;
                        run.NoEggsCheckedUtc = TaskHelpers.Now(ctx);
                        run.Notes.Add("no egg to start in the " + name + " slot (the slot opened nothing and the Pets list has no egg)");
                        return null;
                    }
                }
                return Unexpected(ctx, opened, "the egg popup did not open after tapping the empty " + name + " slot");
            }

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
            Remember(run, egg);

            // The offered egg would keep this slot busy past the moment the rarest egg must start for the war day: start the rarest instead.
            DateTime now = TaskHelpers.Now(ctx);
            if (run.LineUpPending(now) && egg.HatchTime.HasValue
                && EggPlan.TimeToLineUp(now, run.LineStart, egg.HatchTime.Value, EggPlan.HatchEstimate(run.RarestSeen ?? "Legendary", run.HatchMinutes)))
            {
                stop = ClosePopup(ctx, frame, "the rarest egg goes into this slot for war day " + run.LineDay);
                if (stop != null) return stop;
                return LineUp(ctx, side, slots, run);
            }

            InputResult tap;
            stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.EggPopup.Hatch, ScreenId.PetReady, "Hatch (start the next egg in the " + name + " slot)", out tap);
            if (stop != null) return stop;
            run.Started++;
            WaitResult back = TaskHelpers.WaitFor(ctx, 5, ScreenId.Pets);
            if (!back.Matched) return Unexpected(ctx, back, "the screen after starting an egg was not the Pets tab");
            return null;
        }

        // ================================================================ an egg from the Pets list

        /// <summary>
        /// Opens the rarest (the first in the list) or the lowest (the last) egg's popup from the Pets list and, when <paramref name="start"/>, presses its
        /// verified Hatch, which puts it into a free slot; otherwise only reads its rarity and hatch time and closes it. <paramref name="egg"/> is the popup
        /// as read when the egg was started (or looked at), null when nothing was.
        /// </summary>
        TaskOutcome FromList(TaskContext ctx, bool rarest, bool start, RunState run, out EggInfo egg)
        {
            egg = null;
            string which = rarest ? "rarest" : "lowest";
            TaskOutcome stop;
            Rect? cell = rarest ? FirstEgg(ctx, out stop) : LastEgg(ctx, out stop);
            if (stop != null) return stop;
            if (!cell.HasValue)
            {
                if (start)
                {
                    run.NoEggs = true;
                    run.NoEggsCheckedUtc = TaskHelpers.Now(ctx);
                    run.Notes.Add("the Pets list has no egg to start");
                }
                return null;
            }

            stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.Pets.Egg(cell.Value), ScreenId.Pets, "the " + which + " egg in the Pets list");
            if (stop != null) return stop;
            WaitResult opened = TaskHelpers.WaitFor(ctx, 4, ScreenId.PetReady);
            if (!opened.Matched) return Unexpected(ctx, opened, "the egg popup did not open after tapping the " + which + " egg in the Pets list");

            Frame frame;
            EggInfo read = TaskHelpers.ReadUntil(ctx, f => Readers.EggPopup(f, ctx.Ocr), e => e.Rarity != null && e.HatchTime.HasValue && (e.Kind != EggPopupKind.Unknown || e.SlotsFull), out frame);
            string rarity = EggPlan.RarityOf(read.Rarity);
            if (rarity != null && read.HatchTime.HasValue && read.Kind != EggPopupKind.ReadyEgg && read.Kind != EggPopupKind.HatchingEgg)
            {
                Remember(run, read);
                if (rarest) { run.RarestSeen = rarity; run.RarestSeenUtc = TaskHelpers.Now(ctx); } else run.LowestSeen = rarity;
            }
            if (!start)
            {
                egg = read;
                return ClosePopup(ctx, frame, "the " + which + " egg was only looked at");
            }
            if (read.SlotsFull)
            {
                run.Notes.Add("both slots were busy when the " + which + " egg was opened");
                return ClosePopup(ctx, frame, "both slots are busy");
            }
            if (read.Kind != EggPopupKind.EmptySlot || !read.HatchButton || rarity == null)
            {
                TaskOutcome closed = ClosePopup(ctx, frame, "the " + which + " egg's popup could not be read");
                return closed ?? TaskHelpers.FailWithFrame(ctx, Id, frame, "The " + which + " egg's popup from the Pets list could not be read", string.Join("; ", read.Notes));
            }

            stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.EggPopup.Hatch, ScreenId.PetReady, "Hatch (start the " + which + " egg, " + rarity + ")");
            if (stop != null) return stop;
            run.Started++;
            egg = read;
            WaitResult back = TaskHelpers.WaitFor(ctx, 5, ScreenId.Pets);
            if (!back.Matched) return Unexpected(ctx, back, "the screen after starting the " + which + " egg was not the Pets tab");
            return null;
        }

        static void Remember(RunState run, EggInfo egg)
        {
            string rarity = EggPlan.RarityOf(egg.Rarity);
            if (rarity != null && egg.HatchTime.HasValue && egg.HatchTime.Value > TimeSpan.Zero) run.HatchMinutes[rarity] = Math.Round(egg.HatchTime.Value.TotalMinutes, 1);
        }

        /// <summary>The first egg of the list (the rarest): to the top, then down until an egg shows. Null when the list has none.</summary>
        Rect? FirstEgg(TaskContext ctx, out TaskOutcome stop)
        {
            stop = Scroll(ctx, false, true);
            if (stop != null) return null;
            Frame prev = Uncovered(ctx);
            for (int page = 0; page < MaxPages; page++)
            {
                if (TaskHelpers.IsCancelled(ctx)) { stop = TaskHelpers.Cancelled(); return null; }
                List<Rect> cells = Readers.EggCells(prev);
                if (cells.Count > 0) return cells[0];
                stop = Drag(ctx, true);
                if (stop != null) return null;
                Frame cur = Uncovered(ctx);
                if (Readers.PetGridStill(prev, cur)) return null;   // the end of the list
                prev = cur;
            }
            return null;
        }

        /// <summary>The last egg of the list (the lowest): to the end, then back up until an egg shows. Null when the list has none.</summary>
        Rect? LastEgg(TaskContext ctx, out TaskOutcome stop)
        {
            stop = Scroll(ctx, true, true);
            if (stop != null) return null;
            Frame prev = Uncovered(ctx);
            for (int page = 0; page < MaxPages; page++)
            {
                if (TaskHelpers.IsCancelled(ctx)) { stop = TaskHelpers.Cancelled(); return null; }
                List<Rect> cells = Readers.EggCells(prev);
                if (cells.Count > 0) return cells[cells.Count - 1];
                stop = Drag(ctx, false);
                if (stop != null) return null;
                Frame cur = Uncovered(ctx);
                if (Readers.PetGridStill(prev, cur)) return null;   // the top of the list
                prev = cur;
            }
            return null;
        }

        /// <summary>Drags the list to its end (<paramref name="down"/>) or its top, until it no longer moves.</summary>
        TaskOutcome Scroll(TaskContext ctx, bool down, bool toEnd)
        {
            Frame prev = Uncovered(ctx);
            for (int i = 0; i < MaxPages; i++)
            {
                if (TaskHelpers.IsCancelled(ctx)) return TaskHelpers.Cancelled();
                TaskOutcome stop = Drag(ctx, down);
                if (stop != null) return stop;
                Frame cur = Uncovered(ctx);
                if (Readers.PetGridStill(prev, cur)) return null;
                prev = cur;
            }
            return null;
        }

        /// <summary>One fling of the list in its white left margin: about 480 px, less than a viewport, so no egg is passed unseen.</summary>
        TaskOutcome Drag(TaskContext ctx, bool down)
        {
            InputResult drag = down
                ? ctx.Input.Swipe(Catalog.Pets.Grid, DragX, FlingFromY, DragX, FlingToY, FlingMs, ScreenId.Pets, Id)
                : ctx.Input.Swipe(Catalog.Pets.Grid, DragX, FlingToY, DragX, FlingFromY, FlingMs, ScreenId.Pets, Id);
            if (!drag.Ok) return TaskOutcome.Refused(drag, "Refused to scroll the Pets list: " + drag.Reason);
            if (!drag.Sent) return TaskHelpers.DryRun("scroll the Pets list");
            TaskHelpers.Pause(ctx, 700);
            return null;
        }

        /// <summary>A frame of the Pets page with nothing over the grid (the power toast fades in a few seconds).</summary>
        static Frame Uncovered(TaskContext ctx)
        {
            Frame f = TaskHelpers.WaitStable(ctx, 2500, 250);
            for (int i = 0; i < 12 && Readers.PetGridCovered(f); i++)
            {
                if (TaskHelpers.IsCancelled(ctx)) break;
                TaskHelpers.Pause(ctx, 500);
                f = ctx.Input.Capture();
            }
            return f;
        }

        /// <summary>
        /// After an action on a slot, waits (briefly, polling) until its label no longer says what it said before, or (an egg from the list, which goes into
        /// a slot of the game's choosing) until fewer slots are empty, so the next read does not act on a label that has not caught up with the game yet.
        /// A slot that never changes is left to the per-slot action limit.
        /// </summary>
        static void SettleSlot(TaskContext ctx, int side, SlotState before, int emptyBefore)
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
                    if (before == SlotState.Empty && pets.Left.State != SlotState.Unknown && pets.Right.State != SlotState.Unknown
                        && (pets.Left.State == SlotState.Empty ? 1 : 0) + (pets.Right.State == SlotState.Empty ? 1 : 0) < emptyBefore) return;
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

        /// <summary>The wait ended on a trusted Pets tab with no popup over it: the tap changed nothing.</summary>
        static bool StillOnPets(WaitResult w)
        {
            return w != null && w.Error == null && w.Last != null && w.Last.Id == ScreenId.Pets && w.Last.Confidence >= ScreenClassifier.Trusted;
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
            var status = new EggStatus
            {
                ObservedUtc = now,
                Left = ToState(pets.Left, now),
                Right = ToState(pets.Right, now),
                NoEggs = run.NoEggs && (pets.Left.State == SlotState.Empty || pets.Right.State == SlotState.Empty),
                NoEggsCheckedUtc = run.NoEggs ? run.NoEggsCheckedUtc : null,
                HatchedToday = (sameDay ? previous.HatchedToday : 0) + run.Hatched,
                LinedUpSide = run.LinedUpSide, LinedUpRarity = run.LinedUpRarity, LinedUpForUtc = run.LinedUpForUtc, LinedUpDay = run.LinedUpDay,
                HatchMinutes = new Dictionary<string, double>(run.HatchMinutes),
                RarestSeen = run.RarestSeen, LowestSeen = run.LowestSeen, RarestSeenUtc = run.RarestSeenUtc
            };
            status.Plan = PlanLine(run, status, now);
            return status;
        }

        /// <summary>The Dashboard's line on the war-day plan.</summary>
        static string PlanLine(RunState run, EggStatus status, DateTime now)
        {
            if (!run.Options.LineUpForWar) return "";
            if (run.LinedUpForUtc.HasValue && now < run.LinedUpForUtc.Value)
            {
                string where = run.LinedUpSide == 0 ? " in the left slot" : run.LinedUpSide == 1 ? " in the right slot" : "";
                return "A " + (run.LinedUpRarity ?? "rare") + " egg" + where + " waits for war day " + run.LinedUpDay + ", which starts in " + TaskHelpers.Duration(run.LinedUpForUtc.Value - now) + ".";
            }
            if (!run.CalendarKnown) return "Lining up an egg for the war needs the war's calendar: switch on the clan war reading.";
            string running = run.DayStart <= now ? "War day " + run.Day + " is on. " : "";
            if (run.LineStart > now)
                return running + "The rarest egg" + (run.RarestSeen != null ? " (" + run.RarestSeen + ")" : "") + " will be lined up for war day " + run.LineDay + ", which starts in " + TaskHelpers.Duration(run.LineStart - now) + ".";
            return "War day " + run.Day + " is on.";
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
            // A kept egg is hatched as its war day starts.
            if (run.LinedUpForUtc.HasValue && run.LinedUpForUtc.Value > now && (!next.HasValue || run.LinedUpForUtc.Value < next.Value)) next = run.LinedUpForUtc.Value;
            // A slot that is ready but could not be hatched, or one that could not be read, is retried by the scheduler's normal recheck.
            string did = parts.Count > 0 ? char.ToUpperInvariant(parts[0][0]) + string.Join(", ", parts).Substring(1) + ". " : "";
            string summary = did + (noEggs ? "No eggs left to start. " : "") + (slots.Length > 0 ? "Eggs: " + slots + "." : "Eggs checked.");
            if (noEggs && parts.Count == 0) summary = "No eggs. " + (slots.Length > 0 ? "Slots: " + slots + "." : "");
            string notes = string.Join("; ", run.Notes.Where(n => n.StartsWith("lined up", StringComparison.Ordinal) || n.StartsWith("hatched the lined-up", StringComparison.Ordinal)));
            if (notes.Length > 0) summary += " " + char.ToUpperInvariant(notes[0]) + notes.Substring(1) + ".";
            else if (run.Held >= 0 && status != null && !string.IsNullOrEmpty(status.Plan)) summary += " " + status.Plan;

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
