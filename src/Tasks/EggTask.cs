using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Keeps every pet egg slot hatching (two, or three once the third is unlocked: 0.6.19, live 2026-12-07) (DESIGN §7, SCREENS "Egg cycle", verified live 2026-11-05):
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
        /// <summary>How long a count of the eggs in the Pets list stands (less the eggs AA started since) before the list is counted again for new eggs.</summary>
        public static readonly TimeSpan StockRecount = TimeSpan.FromHours(6);

        const int MaxRounds = 12;
        const int DragX = 100, FlingFromY = 860, FlingToY = 530, FlingMs = 900, MaxPages = 40;
        // The stock count pages the list like the pet scan (PetTask): shorter, slower drags whose move the frames can measure.
        const int CountFromY = 860, CountToY = 660, CountMs = 1200, MaxCountPages = 80;

        public override string Id { get { return TaskIds.Eggs; } }
        public override bool IsEnabled(AutomationSettings settings) { return settings != null && settings.Eggs != null && settings.Eggs.Enabled; }

        sealed class RunState
        {
            public int Hatched, Started;
            public bool NoEggs;
            public DateTime? NoEggsCheckedUtc;
            public readonly int[] Actions = new int[4];
            /// <summary>How many egg slots the row shows (0.6.19: 2 or 3), from the first read of this run.</summary>
            public int SlotCount = 2;
            public string Name(int side) { return PetsInfo.SlotName(side, SlotCount); }
            public readonly List<string> Notes = new List<string>();

            // 0.6.1
            public EggOptions Options;
            public int LinedUpSide = -1, LinedUpDay, LinedUpSlotCount;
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

            // 0.6.5: the stock kept for the egg days (EggOptions.ReserveForWar)
            public Dictionary<string, int> StockCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public int StockUnknown;
            public bool StockComplete;
            public DateTime? StockCountedUtc;
            /// <summary>The egg days the stock is kept for, soonest first; null when the war's calendar is not known (then every egg day counts).</summary>
            public List<KeyValuePair<int, DateTime>> ReserveDays;
            public TimeSpan Reserve;
            /// <summary>Empty slots left empty this run to keep the stock; once one is, the others are left too.</summary>
            public int HeldForStock;

            /// <summary>The hatching the unstarted eggs hold.</summary>
            public TimeSpan Stock { get { return EggPlan.StockTime(StockCounts, HatchMinutes); } }

            /// <summary>The quickest egg in the stock, which is the least a start would take from it; zero when the stock is empty.</summary>
            public TimeSpan Quickest
            {
                get
                {
                    string low = StockCounts.Where(kv => kv.Value > 0).Select(kv => kv.Key).OrderBy(EggPlan.Rank).FirstOrDefault();
                    return low == null ? TimeSpan.Zero : EggPlan.HatchEstimate(low, HatchMinutes);
                }
            }

            /// <summary>An egg was started: it is no longer in the stock.</summary>
            public void Spent(string rarity)
            {
                int n;
                if (rarity != null && StockCounts.TryGetValue(rarity, out n) && n > 0) StockCounts[rarity] = n - 1;
            }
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
            if (run.Options.ReserveForWar)
            {
                run.ReserveDays = EggPlan.ReserveDays(ctx.Knowledge.ClanWar, run.Options.WarDays, now);
                int days = run.ReserveDays != null ? run.ReserveDays.Count : (run.Options.WarDays ?? new List<int>()).Count;
                run.Reserve = TimeSpan.FromHours(run.Options.ReserveHours * days);
            }

            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Pets);
            if (!nav.Arrived) return TaskHelpers.NavFailure(ctx, nav, "the Pets tab");

            TaskOutcome problem = null;
            // The reserve needs to know how much hatching the unstarted eggs hold: they are counted in the Pets list now and then (read only, drags only).
            if (run.Options.ReserveForWar)
            {
                if (noEggsKnown) { run.StockCounts.Clear(); run.StockUnknown = 0; run.StockComplete = true; run.StockCountedUtc = previous.NoEggsCheckedUtc; }
                else if (!run.StockCountedUtc.HasValue || now - run.StockCountedUtc.Value >= StockRecount) problem = CountStock(ctx, run);
            }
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
                PetsInfo pets = TaskHelpers.ReadUntil(ctx, f => Readers.Pets(f, ctx.Ocr), p => p.AllKnown, out frame);
                if (pets == null || !pets.Ok || pets.Count == 0) { problem = TaskHelpers.FailWithFrame(ctx, Id, frame, "Could not read the egg slots", pets == null ? null : string.Join("; ", pets.Notes)); break; }
                if (round > 0 && pets.Count != run.SlotCount) { problem = TaskHelpers.FailWithFrame(ctx, Id, frame, "The egg slot row changed from " + run.SlotCount + " to " + pets.Count + " slots during the run", null); break; }
                run.SlotCount = pets.Count;

                now = TaskHelpers.Now(ctx);
                EggSlot[] slots = pets.Slots.ToArray();
                CheckLineUp(run, slots, now);

                int pick = -1; bool hatch = false;
                for (int i = 0; i < slots.Length && pick < 0; i++)
                {
                    if (run.Actions[i] >= 2) continue;
                    if (slots[i].State == SlotState.Ready)
                    {
                        if (run.Holds(i, now)) { run.Held = i; continue; }   // kept for the war day
                        pick = i; hatch = true;
                    }
                    else if (slots[i].State == SlotState.Empty && !run.NoEggs && run.HeldForStock == 0) { pick = i; hatch = false; }
                }
                if (pick < 0) break;
                run.Actions[pick]++;
                SlotState before = slots[pick].State; int done = run.Hatched + run.Started;
                int emptyBefore = slots.Count(s => s.State == SlotState.Empty);
                bool fromList;
                problem = hatch ? HatchReady(ctx, pick, run) : StartNext(ctx, pick, slots, run, out fromList);
                if (problem != null) break;
                if (run.Hatched + run.Started > done) SettleSlot(ctx, pick, slots.Length, before, emptyBefore);   // only when a button was really pressed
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
            if (previous.StockCountedUtc.HasValue && previous.StockCounts != null)
            {
                foreach (KeyValuePair<string, int> kv in previous.StockCounts) if (kv.Key != null && kv.Value > 0) run.StockCounts[kv.Key] = kv.Value;
                run.StockUnknown = previous.StockUnknown; run.StockComplete = previous.StockComplete; run.StockCountedUtc = previous.StockCountedUtc;
            }
            if (previous.LinedUpForUtc.HasValue && now < previous.LinedUpForUtc.Value + EggPlan.Day)
            {
                run.LinedUpSide = previous.LinedUpSide; run.LinedUpRarity = previous.LinedUpRarity;
                run.LinedUpForUtc = previous.LinedUpForUtc; run.LinedUpDay = previous.LinedUpDay;
                run.LinedUpSlotCount = previous.LinedUpSlotCount > 0 ? previous.LinedUpSlotCount : 2;
            }
        }

        /// <summary>A lined-up slot that is empty now was hatched (by hand, or the egg is gone): the line-up is over.</summary>
        void CheckLineUp(RunState run, EggSlot[] slots, DateTime now)
        {
            if (!run.LinedUpForUtc.HasValue) return;
            if (now >= run.LinedUpForUtc.Value + EggPlan.Day) { run.ClearLineUp(); return; }
            // A slot noted on a row of another size (the third slot was unlocked since): which slot it is now is not known, so the egg is told by its
            // rarity when its popup is opened (HatchReady keeps it for the day).
            if (run.LinedUpSide >= 0 && (run.LinedUpSlotCount != slots.Length || run.LinedUpSide >= slots.Length)) { run.LinedUpSide = -1; run.LinedUpSlotCount = slots.Length; }
            if (run.LinedUpSide >= 0 && slots[run.LinedUpSide].State == SlotState.Empty)
            {
                run.Notes.Add("the lined-up " + (run.LinedUpRarity ?? "") + " egg is no longer in its slot");
                run.ClearLineUp();
            }
        }

        // ================================================================ a ready egg: hatch it, dismiss the reveal

        TaskOutcome HatchReady(TaskContext ctx, int side, RunState run)
        {
            string name = run.Name(side);
            Target slot = Catalog.Pets.Slot(side, run.SlotCount);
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
                run.LinedUpSide = side; run.LinedUpSlotCount = run.SlotCount; run.Held = side;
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
            // The stock for the coming egg days: not even the quickest egg can be spared, so nothing is opened.
            if (run.Options.ReserveForWar && !EggPlan.ReserveAllows(run.Stock, run.Quickest, run.Reserve))
            {
                HoldForStock(run, side, null);
                return null;
            }
            if (order == EggOrders.Lowest || order == EggOrders.Rarest)
            {
                fromList = true;
                return FromList(ctx, order == EggOrders.Rarest, true, run, out started);
            }
            return StartEmpty(ctx, side, slots, run);
        }

        /// <summary>An empty slot is left empty to keep the stock for the egg days (<paramref name="egg"/>: the egg its popup offered, when one was read).</summary>
        static void HoldForStock(RunState run, int side, EggInfo egg)
        {
            run.HeldForStock++;
            string what = egg != null && egg.HatchTime.HasValue ? "the " + (EggPlan.RarityOf(egg.Rarity) ?? "offered") + " egg (" + Hours(egg.HatchTime.Value) + ")" : "an egg";
            run.Notes.Add("kept " + what + " for the war's egg days instead of starting it in the " + (side >= 0 ? run.Name(side) : "empty") + " slot: the stock holds "
                + Hours(run.Stock) + " and " + Hours(run.Reserve) + " is kept");
        }

        /// <summary>The reserve is on and starting this egg would take the stock below it (the line-up's egg is for the egg day itself and is not checked).</summary>
        static bool StockSaysWait(RunState run, EggInfo egg)
        {
            if (!run.Options.ReserveForWar) return false;
            TimeSpan t = egg != null && egg.HatchTime.HasValue ? egg.HatchTime.Value : run.Quickest;
            return !EggPlan.ReserveAllows(run.Stock, t, run.Reserve);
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
            TaskOutcome stop = FromList(ctx, true, true, run, out egg, false);
            if (stop != null || egg == null) return stop;
            run.LinedUpForUtc = run.LineStart; run.LinedUpDay = run.LineDay; run.LinedUpRarity = EggPlan.RarityOf(egg.Rarity);
            run.LinedUpSide = WhichSlotStarted(ctx, side, slots); run.LinedUpSlotCount = run.SlotCount;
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
                    if (now.Count == before.Length)
                    {
                        // the slot that was tapped first, then the others left to right
                        foreach (int i in new[] { side }.Concat(Enumerable.Range(0, before.Length).Where(k => k != side)))
                            if (i >= 0 && before[i].State == SlotState.Empty && now.Slots[i].State == SlotState.Timer) return i;
                    }
                }
                catch (AnvilAide.Device.DeviceException) { break; }
                TaskHelpers.Pause(ctx, 300);
            }
            return -1;
        }

        TaskOutcome StartEmpty(TaskContext ctx, int side, EggSlot[] slots, RunState run)
        {
            string name = run.Name(side);
            Target slot = Catalog.Pets.Slot(side, run.SlotCount);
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

            if (StockSaysWait(run, egg))
            {
                HoldForStock(run, side, egg);
                return ClosePopup(ctx, frame, "the egg stock is kept for the war's egg days");
            }

            InputResult tap;
            stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.EggPopup.Hatch, ScreenId.PetReady, "Hatch (start the next egg in the " + name + " slot)", out tap);
            if (stop != null) return stop;
            run.Started++;
            run.Spent(EggPlan.RarityOf(egg.Rarity));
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
        TaskOutcome FromList(TaskContext ctx, bool rarest, bool start, RunState run, out EggInfo egg, bool keepStock = true)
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
                run.Notes.Add("every slot was busy when the " + which + " egg was opened");
                return ClosePopup(ctx, frame, "every slot is busy");
            }
            if (read.Kind != EggPopupKind.EmptySlot || !read.HatchButton || rarity == null)
            {
                TaskOutcome closed = ClosePopup(ctx, frame, "the " + which + " egg's popup could not be read");
                return closed ?? TaskHelpers.FailWithFrame(ctx, Id, frame, "The " + which + " egg's popup from the Pets list could not be read", string.Join("; ", read.Notes));
            }

            if (keepStock && StockSaysWait(run, read))
            {
                HoldForStock(run, -1, read);
                return ClosePopup(ctx, frame, "the egg stock is kept for the war's egg days");
            }
            stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.EggPopup.Hatch, ScreenId.PetReady, "Hatch (start the " + which + " egg, " + rarity + ")");
            if (stop != null) return stop;
            run.Started++;
            run.Spent(rarity);
            egg = read;
            WaitResult back = TaskHelpers.WaitFor(ctx, 5, ScreenId.Pets);
            if (!back.Matched) return Unexpected(ctx, back, "the screen after starting the " + which + " egg was not the Pets tab");
            return null;
        }

        // ================================================================ the stock: count the eggs in the Pets list

        /// <summary>The list paged like the pet scan; nothing is opened (eggs of one rarity look alike, so no popup could tell rows apart anyway).</summary>
        GridSpec CountSpec()
        {
            OpenTile none = (TaskContext c, Rect tile, out PetCard card) => { card = null; return null; };
            return new GridSpec
            {
                Noun = "pet", TaskId = Id, Screen = ScreenId.Pets, Grid = Catalog.Pets.Grid,
                DragX = DragX, PageFromY = CountFromY, PageToY = CountToY, PageMs = CountMs,
                ColumnX = Layout.PetColumnX, GridTop = Layout.PetGridTop, Pitch = Layout.PetPitch,
                Tiles = Readers.PetTiles, Shifts = Readers.PetGridShifts, Uncovered = Uncovered, Open = none, MaxProbes = 0
            };
        }

        /// <summary>
        /// Counts the unstarted eggs in the Pets list by rarity (0.6.5): from the top to the end, each egg cell is placed in the whole list by how far the list
        /// has moved (<see cref="GridWalk"/>), so an egg seen on two pages counts once, and its rarity is read from its colour (<see cref="Readers.EggRarity"/>).
        /// Read only: drags on the list's white margin, no taps. A move that cannot be measured ends the count early: the stock is then at least what was counted.
        /// </summary>
        TaskOutcome CountStock(TaskContext ctx, RunState run)
        {
            TaskOutcome stop = Scroll(ctx, false, true);
            if (stop != null) return stop;
            var walk = new GridWalk(CountSpec());
            var eggs = new Dictionary<string, string>();
            bool complete = false;
            string problem = null;
            for (int page = 0; page < MaxCountPages; page++)
            {
                if (TaskHelpers.IsCancelled(ctx)) return TaskHelpers.Cancelled();
                Frame f = Uncovered(ctx);
                foreach (Rect cell in Readers.EggCells(f))
                {
                    string key = walk.Key(cell);
                    if (!eggs.ContainsKey(key)) eggs[key] = Readers.EggRarity(f, cell);
                }
                GridStep step = walk.Page(ctx);
                if (step.Stop != null) return step.Stop;
                if (step.End) { complete = true; break; }
                if (step.Problem != null) { problem = step.Problem; break; }
            }
            if (!complete && problem == null) problem = "the count stopped at its limit of " + MaxCountPages + " pages";

            // list order: row by row, left to right ("col|row" keys)
            List<string> inOrder = eggs.Select(kv => { string[] cr = kv.Key.Split('|'); return new { Col = int.Parse(cr[0]), Row = int.Parse(cr[1]), Rarity = kv.Value }; })
                .OrderBy(e => e.Row).ThenBy(e => e.Col).Select(e => e.Rarity).ToList();
            int unknown;
            Dictionary<string, int> counts = EggPlan.CountByRarity(inOrder, out unknown);
            run.StockCounts = new Dictionary<string, int>(counts, StringComparer.OrdinalIgnoreCase);
            run.StockUnknown = unknown;
            run.StockComplete = complete;
            run.StockCountedUtc = TaskHelpers.Now(ctx);
            if (!complete) run.Notes.Add("the egg count stopped early (" + problem + "), so the stock is at least what was counted");
            ctx.Info("Egg stock: " + inOrder.Count + " eggs (" + StockList(run) + "), " + Hours(run.Stock) + " of hatching" + (complete ? "" : " at least: " + problem) + ".");
            return null;
        }

        /// <summary>"6 Legendary, 20 Epic, 3 Rare, 1 Common", rarest first.</summary>
        static string StockList(RunState run)
        {
            var parts = run.StockCounts.Where(kv => kv.Value > 0).OrderByDescending(kv => EggPlan.Rank(kv.Key)).Select(kv => kv.Value + " " + kv.Key).ToList();
            return parts.Count == 0 ? "no eggs" : string.Join(", ", parts);
        }

        /// <summary>Hatching time as hours: "31h 20m", "48h", "0h".</summary>
        public static string Hours(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            int h = (int)t.TotalHours, m = (int)Math.Round(t.TotalMinutes - h * 60.0);
            if (m == 60) { h++; m = 0; }
            return h + "h" + (m > 0 ? " " + m + "m" : "");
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
        static void SettleSlot(TaskContext ctx, int side, int count, SlotState before, int emptyBefore)
        {
            for (int i = 0; i < 8; i++)
            {
                if (TaskHelpers.IsCancelled(ctx)) return;
                try
                {
                    Frame frame = ctx.Input.Capture();
                    PetsInfo pets = Readers.Pets(frame, ctx.Ocr);
                    if (pets.Count == count)
                    {
                        SlotState now = pets.Slots[side].State;
                        if (now != before && now != SlotState.Unknown) return;
                        if (before == SlotState.Empty && pets.AllKnown && pets.Slots.Count(s => s.State == SlotState.Empty) < emptyBefore) return;
                    }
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
                pets = TaskHelpers.ReadUntil(ctx, f => Readers.Pets(f, ctx.Ocr), p => p.AllKnown, out frame);
            }
            catch (Exception ex) when (ex is AnvilAide.Device.DeviceException) { return null; }
            if (pets == null || !pets.Ok || pets.Count == 0) return null;
            now = TaskHelpers.Now(ctx);
            bool sameDay = previous != null && previous.ObservedUtc.Date == now.Date;
            var status = new EggStatus
            {
                ObservedUtc = now,
                Left = ToState(pets.Left, now),
                Right = ToState(pets.Right, now),
                Slots = pets.Slots.Select(s => ToState(s, now)).ToList(),
                NoEggs = run.NoEggs && pets.Slots.Any(s => s.State == SlotState.Empty),
                NoEggsCheckedUtc = run.NoEggs ? run.NoEggsCheckedUtc : null,
                HatchedToday = (sameDay ? previous.HatchedToday : 0) + run.Hatched,
                LinedUpSide = run.LinedUpSide, LinedUpSlotCount = run.LinedUpSide >= 0 ? (run.LinedUpSlotCount > 0 ? run.LinedUpSlotCount : run.SlotCount) : 0, LinedUpRarity = run.LinedUpRarity, LinedUpForUtc = run.LinedUpForUtc, LinedUpDay = run.LinedUpDay,
                HatchMinutes = new Dictionary<string, double>(run.HatchMinutes),
                RarestSeen = run.RarestSeen, LowestSeen = run.LowestSeen, RarestSeenUtc = run.RarestSeenUtc,
                StockCountedUtc = run.StockCountedUtc, StockCounts = new Dictionary<string, int>(run.StockCounts), StockUnknown = run.StockUnknown,
                StockComplete = run.StockComplete, StockMinutes = Math.Round(run.Stock.TotalMinutes, 1),
                ReserveMinutes = run.Options.ReserveForWar ? run.Reserve.TotalMinutes : 0
            };
            status.Plan = PlanLine(run, status, now);
            status.Reserve = ReserveLine(run, now);
            return status;
        }

        /// <summary>
        /// The Dashboard's line on the stock: how many hours of hatching the unstarted eggs hold, what is kept back for which war days and why, and whether
        /// empty slots wait for it ("Egg stock: 31h 20m of hatching (6 Legendary, 20 Epic). Keeping 48h for war days 3 and 5 ...").
        /// </summary>
        static string ReserveLine(RunState run, DateTime now)
        {
            if (!run.Options.ReserveForWar) return "";
            if (!run.StockCountedUtc.HasValue) return "Egg stock: not counted yet. " + Hours(run.Reserve) + " of hatching will be kept for the war's egg days.";
            string stock = "Egg stock: " + (run.StockComplete ? "" : "at least ") + Hours(run.Stock) + " of hatching (" + StockList(run)
                + (run.StockUnknown > 0 ? "; " + run.StockUnknown + " of an unknown colour counted as the next rarity below" : "") + ").";
            string per = Hours(TimeSpan.FromHours(run.Options.ReserveHours));
            string running = run.CalendarKnown && run.DayStart <= now ? "War day " + run.Day + " is on, so its share is being hatched. " : "";
            string kept;
            if (run.ReserveDays == null)
                kept = "Keeping " + Hours(run.Reserve) + " (" + per + " for each of war days " + EggPlan.DayList(run.Options.WarDays) + "; the war's calendar is not known, so every egg day counts)";
            else if (run.ReserveDays.Count == 0)
                return (stock + " " + running + "No war egg day starts within a week, so nothing is kept back.").Trim();
            else
            {
                KeyValuePair<int, DateTime> first = run.ReserveDays[0];
                kept = "Keeping " + Hours(run.Reserve) + " for war day" + (run.ReserveDays.Count > 1 ? "s " : " ") + EggPlan.DayList(run.ReserveDays.Select(kv => kv.Key)) + " (" + per
                    + (run.ReserveDays.Count > 1 ? " each" : "") + "; day " + first.Key + " starts in " + TaskHelpers.Duration(first.Value - now) + ")";
            }
            kept += ", because a war egg day scores an egg when it is collected that day.";
            TimeSpan stockNow = run.Stock;
            string state = stockNow >= run.Reserve
                ? (stockNow > run.Reserve ? " " + Hours(stockNow - run.Reserve) + " above that can be hatched now." : " Nothing above that, so empty slots wait.")
                : " Empty slots wait until the stock reaches that (" + Hours(run.Reserve - stockNow) + " short).";
            return (stock + " " + running + kept + state).Trim();
        }

        /// <summary>The Dashboard's line on the war-day plan.</summary>
        static string PlanLine(RunState run, EggStatus status, DateTime now)
        {
            if (!run.Options.LineUpForWar) return "";
            if (run.LinedUpForUtc.HasValue && now < run.LinedUpForUtc.Value)
            {
                string where = run.LinedUpSide >= 0 ? " in the " + PetsInfo.SlotName(run.LinedUpSide, run.LinedUpSlotCount > 0 ? run.LinedUpSlotCount : run.SlotCount) + " slot" : "";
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
                List<EggSlotState> all = status.AllSlots();
                foreach (EggSlotState s in all)
                    if (s.ReadyUtc.HasValue && (!earliest.HasValue || s.ReadyUtc.Value < earliest.Value)) earliest = s.ReadyUtc;
                slots = string.Join(", ", all.Select((s, i) => PetsInfo.SlotName(i, all.Count) + " " + Describe(s, now)));
            }

            bool noEggs = status != null && status.NoEggs;
            DateTime? next = earliest;
            if (noEggs)
            {
                DateTime recheck = (status.NoEggsCheckedUtc ?? now) + NoEggsRecheck;
                if (!next.HasValue || recheck < next.Value) next = recheck;
            }
            // Slots left empty for the stock: look again when an egg day starts (its share can be hatched then) or when the list is due a recount.
            if (run.HeldForStock > 0)
            {
                if (run.ReserveDays != null && run.ReserveDays.Count > 0 && (!next.HasValue || run.ReserveDays[0].Value < next.Value)) next = run.ReserveDays[0].Value;
                DateTime recount = (run.StockCountedUtc ?? now) + StockRecount;
                if (!next.HasValue || recount < next.Value) next = recount;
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
            if (run.Options.ReserveForWar && run.StockCountedUtc.HasValue)
            {
                string days = run.ReserveDays == null ? "war days " + EggPlan.DayList(run.Options.WarDays) : run.ReserveDays.Count == 0 ? null
                    : "war day" + (run.ReserveDays.Count > 1 ? "s " : " ") + EggPlan.DayList(run.ReserveDays.Select(kv => kv.Key));
                if (run.HeldForStock > 0)
                    summary += " No new egg started: the egg stock (" + Hours(run.Stock) + ") is kept for " + (days ?? "the war's egg days")
                        + ", which need " + Hours(run.Reserve) + " (eggs score when collected on those days).";
                else
                    summary += " Egg stock " + Hours(run.Stock) + (days != null ? ", " + Hours(run.Reserve) + " kept for " + days : "") + ".";
            }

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
