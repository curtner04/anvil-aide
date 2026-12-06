using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Pets (0.4.0, the owner 2026-11-19: "scan currently owned pets and find a combination of three that would be the best picks"). Opens the Pets page,
    /// scrolls its grid to the top, opens every pet tile's info popup and reads it (rarity, name, flat damage and health, substats, equipped), closes it,
    /// and scrolls on by measured steps until the list ends (0.5.3: as the mount scan does, <see cref="GridWalk"/>: a step the frames cannot measure because
    /// the rows look alike is told by opening one tile whose pet differs between the possible steps). <see cref="PetPlanner"/> then picks the best three for
    /// The owner's stat goals and real strength.
    /// It changes the equipped pets only when Settings &gt; Pets &gt; Auto equip is on or the owner pressed "Equip these pets", and only with the "pets" guard:
    /// Remove first, then Equip. It never taps Upgrade, Slot +1, eggs or anything else on the page.
    /// </summary>
    public sealed class PetTask : CoreTask
    {
        /// <summary>
        /// The upward drag that pages the grid and the downward one that goes back to the top, on the white margin left of the tiles. Live a 330 px drag in
        /// 900 ms flung the grid on by 465..490 px (2026-11-19), close to the 626 px that can still be measured, so 0.5.3 pages with a shorter, slower drag.
        /// </summary>
        const int DragX = 100, PageFromY = 860, PageToY = 660, PageMs = 1200, TopFromY = 300, TopToY = 880, DragMs = 900;
        const int MaxPages = 80, MaxTopDrags = 15, MaxPets = 400, MaxProbes = 3;
        /// <summary>How long the Equips after a Remove may go on after a stop request (0.6.8, see <see cref="TaskHelpers.Finishing"/>).</summary>
        internal static readonly TimeSpan FinishLimit = TimeSpan.FromMinutes(30);   // 0.6.10: bounded by the grid walk itself (90 s / 120 s ran out walking 218 mounts on 2026-12-02)

        /// <summary>0.6.10: set when a Remove was not followed by its Equip; the task then asks for the Equip again at once (the next round), see Execute.</summary>
        bool equipPending;

        public override string Id { get { return TaskIds.Pets; } }
        public override bool IsEnabled(AutomationSettings settings) { return settings != null && settings.Pets != null && settings.Pets.Enabled; }

        protected override TaskOutcome Execute(TaskContext ctx)
        {
            DateTime now = TaskHelpers.Now(ctx);
            PetOptions opt = ctx.Settings.Pets;
            TimeSpan refresh = TimeSpan.FromHours(Math.Max(1, opt.RefreshHours));
            bool equipAsked = ctx.Knowledge.PetEquipRequestedUtc.HasValue;

            PetInventory known = ctx.Knowledge.Pets;
            bool lockDue = AutoLock.ScanDue(known, opt.AutoLock, opt.LockTopPercent);
            if (!ctx.Forced && !equipAsked && !lockDue && known != null && known.Complete && now - known.ScannedUtc < refresh && known.ScannedUtc <= now)
                return TaskOutcome.Nothing("Pets are fresh (scanned " + TaskHelpers.Duration(now - known.ScannedUtc) + " ago).", known.ScannedUtc + refresh);

            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Pets);
            if (!nav.Arrived) return TaskHelpers.NavFailure(ctx, nav, "the Pets page");

            locker = opt.AutoLock ? new AutoLock(Catalog.PetInfo.Lock, ScreenId.PetInfo, Id, "pet", opt.LockTopPercent) : null;
            TaskOutcome stop;
            PetInventory inv = Scan(ctx, now, out stop);
            string lockNote = locker == null ? null : locker.Finish(inv);
            locker = null;
            if (stop != null) { TaskHelpers.GoHome(ctx, Id); return stop; }
            if (TaskHelpers.IsCancelled(ctx)) return TaskHelpers.Cancelled();

            StatCard card = ctx.Knowledge.OwnCard;
            inv.Plan = PetPlanner.Plan(card, inv, ctx.Settings.Goals, now);
            ctx.Knowledge.Pets = inv;
            try { if (ctx.History != null) ctx.History.Append("pets", inv); }
            catch (Exception ex) { ctx.Warn("Could not write the pets history: " + ex.Message); }

            string equipNote = null;
            if (equipAsked || opt.AutoEquip) equipNote = MaybeEquip(ctx, inv, card, equipAsked, now);
            if (equipAsked) ctx.Knowledge.PetEquipRequestedUtc = null;
            // 0.6.10: a Remove whose Equip did not happen is finished first thing in the next round (the request makes the task due and opens its guard).
            bool pending = equipPending; equipPending = false;
            if (pending) ctx.Knowledge.PetEquipRequestedUtc = now;
            TaskHelpers.GoHome(ctx, Id);

            string summary = "Read " + inv.Pets.Count + " pets" + (inv.Unread > 0 ? " (" + inv.Unread + " could not be read)" : "") + (inv.Complete ? "" : " (the end of the list was not confirmed)")
                + ". " + (inv.Plan == null ? "" : inv.Plan.Summary);
            if (!string.IsNullOrEmpty(equipNote)) summary += " " + equipNote;
            if (!string.IsNullOrEmpty(lockNote)) summary += " " + lockNote;
            DateTime next = now + (inv.Complete ? refresh : TimeSpan.FromHours(1));
            if (pending) { summary += " The Equip is finished at the next round."; next = now; }
            return TaskOutcome.Done(summary.Trim(), next);
        }

        // ================================================================ scanning

        /// <summary>Reads a pet's popup. A seam for the scroll tests, which stand in for the popups' text.</summary>
        internal Func<TaskContext, Frame, PetInfoInfo> ReadPopup = (ctx, f) => Readers.PetInfo(f, ctx.Ocr);

        /// <summary>The grid as the shared walker pages it (<see cref="GridWalk"/>).</summary>
        GridSpec Spec()
        {
            return new GridSpec
            {
                Noun = "pet", TaskId = Id, Screen = ScreenId.Pets, Grid = Catalog.Pets.Grid,
                DragX = DragX, PageFromY = PageFromY, PageToY = PageToY, PageMs = PageMs,
                ColumnX = Layout.PetColumnX, GridTop = Layout.PetGridTop, Pitch = Layout.PetPitch,
                Tiles = Readers.PetTiles, Shifts = Readers.PetGridShifts, Uncovered = Uncovered, Open = Open, MaxProbes = MaxProbes
            };
        }

        /// <summary>Reads every pet on the grid. <paramref name="stop"/> is set when a refusal or a dry run ends the task.</summary>
        PetInventory Scan(TaskContext ctx, DateTime now, out TaskOutcome stop)
        {
            var inv = new PetInventory { ScannedUtc = now };
            stop = ToTop(ctx);
            if (stop != null) return inv;

            var walk = new GridWalk(Spec());
            for (int page = 0; page < MaxPages && inv.Pets.Count < MaxPets; page++)
            {
                if (TaskHelpers.IsCancelled(ctx)) return inv;
                foreach (Rect tile in Readers.PetTiles(Uncovered(ctx)))
                {
                    if (TaskHelpers.IsCancelled(ctx)) return inv;
                    string key = walk.Key(tile);
                    if (walk.Cards.ContainsKey(key)) continue;
                    PetCard pet;
                    stop = Open(ctx, tile, out pet);
                    if (stop != null) return inv;
                    walk.Cards[key] = pet;
                    Keep(inv, pet);
                }

                GridStep step = walk.Page(ctx);
                foreach (PetCard p in step.Probed) Keep(inv, p);   // a new place opened to measure the move is read already
                if (step.Stop != null) { stop = step.Stop; return inv; }
                if (step.End) { inv.Complete = true; break; }
                if (step.Problem != null) { inv.Note = step.Problem; break; }
            }
            if (!inv.Complete && inv.Note == null) inv.Note = "the scan stopped at its limit of " + MaxPages + " pages or " + MaxPets + " pets";
            return inv;
        }

        static void Keep(PetInventory inv, PetCard pet)
        {
            if (pet == null) { inv.Unread++; return; }
            pet.Index = inv.Pets.Count;
            inv.Pets.Add(pet);
        }

        /// <summary>Drags the grid down until it no longer moves (the top of the list).</summary>
        internal static TaskOutcome ToTop(TaskContext ctx, string taskId = TaskIds.Pets)
        {
            Frame prev = Uncovered(ctx);
            for (int i = 0; i < MaxTopDrags; i++)
            {
                if (TaskHelpers.IsCancelled(ctx)) return null;
                InputResult drag = ctx.Input.Swipe(Catalog.Pets.Grid, DragX, TopFromY, DragX, TopToY, DragMs, ScreenId.Pets, taskId);
                if (!drag.Ok) return TaskOutcome.Refused(drag, "Refused to scroll the pet grid: " + drag.Reason);
                if (!drag.Sent) return TaskHelpers.DryRun("scroll the pet grid to the top");
                TaskHelpers.Pause(ctx, 700);
                Frame cur = TaskHelpers.WaitStable(ctx, 2500, 250);
                if (Readers.PetGridStill(prev, cur)) return null;
                prev = cur;
            }
            return null;
        }

        /// <summary>A frame of the Pets page with nothing over the grid (the power toast fades in a few seconds).</summary>
        internal static Frame Uncovered(TaskContext ctx)
        {
            Frame f = TaskHelpers.WaitStable(ctx, 1500, 250);
            for (int i = 0; i < 12 && Readers.PetGridCovered(f); i++)
            {
                if (TaskHelpers.IsCancelled(ctx)) break;
                TaskHelpers.Pause(ctx, 500);
                f = ctx.Input.Capture();
            }
            return f;
        }

        /// <summary>Opens a tile, reads the popup and closes it. <paramref name="pet"/> is null when it could not be read.</summary>
        TaskOutcome Open(TaskContext ctx, Rect tile, out PetCard pet)
        {
            pet = null;
            InputResult tap = ctx.Input.Tap(Catalog.Pets.Tile(tile), ScreenId.Pets, Id);
            if (!tap.Ok) return tap.Refusal == Refusal.VerifierFailed ? null : TaskOutcome.Refused(tap, "Refused to open a pet: " + tap.Reason);
            if (!tap.Sent) return TaskHelpers.DryRun("open a pet");
            WaitResult w = TaskHelpers.WaitFor(ctx, 3, ScreenId.PetInfo);
            if (!w.Matched) return CloseAny(ctx);
            Frame frame;
            PetInfoInfo info = TaskHelpers.ReadUntil(ctx, f => ReadPopup(ctx, f), Good, out frame, 3, 350);
            if (Good(info)) pet = info.Pet;
            if (pet != null && locker != null)
            {
                TaskOutcome stop = locker.Apply(ctx, pet);
                if (stop != null) return stop;
            }
            return Close(ctx);
        }

        /// <summary>Auto lock for the scan under way (null when it is off).</summary>
        AutoLock locker;

        static bool Good(PetInfoInfo i)
        {
            return i != null && i.Pet != null && i.Pet.Rarity != null && i.Pet.Damage > 0 && i.Pet.Health > 0 && i.Pet.Stats.Count > 0;
        }

        TaskOutcome Close(TaskContext ctx)
        {
            InputResult x = ctx.Input.Tap(Catalog.PetInfo.Close, ScreenId.PetInfo, Id);
            if (!x.Ok) return CloseAny(ctx);
            if (!x.Sent) return TaskHelpers.DryRun("close the pet popup");
            WaitResult back = TaskHelpers.WaitFor(ctx, 3, ScreenId.Pets);
            return back.Matched ? null : CloseAny(ctx);
        }

        /// <summary>Whatever opened instead (an egg popup, a toast), back to the Pets page by the navigator (its verified close buttons only).</summary>
        TaskOutcome CloseAny(TaskContext ctx)
        {
            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Pets);
            return nav.Arrived ? null : TaskHelpers.NavFailure(ctx, nav, "the Pets page");
        }

        // ================================================================ equipping

        /// <summary>
        /// Changes the equipped pets to the plan's best set when that is allowed and worth it. Returns a short note for the summary (null when nothing was asked).
        /// Never equips on a card that is stale or a scan that did not reach the end of the list.
        /// </summary>
        string MaybeEquip(TaskContext ctx, PetInventory inv, StatCard card, bool asked, DateTime now)
        {
            PetPlan plan = inv.Plan;
            string why = null;
            if (!ctx.Input.IsGuardEnabled("pets")) why = "the pets guard is off";
            else if (plan == null || plan.Best == null) why = "there is no recommendation";
            else if (plan.AlreadyBest) why = null;
            else if (!inv.Complete) why = "the scan did not reach the end of the pet list";
            else if (card == null || ctx.Knowledge.OwnCardStaleSinceUtc.HasValue) why = "your stat card is missing or out of date (My stats reads it again)";
            else if (!asked && plan.Current != null && plan.Best.Score - plan.Current.Score < ctx.Settings.Pets.MinImprovementPoints)
                why = "the gain is below the Auto equip threshold";
            if (plan != null && plan.AlreadyBest) { inv.EquipProblem = null; inv.EquipNote = "Already wearing the best pets."; ctx.Knowledge.Pets = inv; return asked ? inv.EquipNote : null; }
            if (why != null)
            {
                inv.EquipNote = "Pets not changed: " + why + ".";
                ctx.Knowledge.Pets = inv;
                return asked || ctx.Settings.Pets.AutoEquip ? inv.EquipNote : null;
            }

            var target = plan.Best.Indexes.Select(i => inv.Pets[i]).ToList();
            var wear = inv.EquippedPets();
            List<PetCard> remove, add;
            Diff(wear, target, out remove, out add);
            int removed = 0, added = 0;
            string problem = null;
            foreach (PetCard p in remove)
            {
                if (!ctx.Continue) { problem = "cancelled"; break; }
                problem = Change(ctx, p, true);
                if (problem != null) break;
                p.Equipped = false; removed++;
            }
            // 0.6.8: once a pet came off, the Equips are finished even when a stop request arrives meanwhile, within FinishLimit (as the mounts: a stop
            // between Remove and Equip left the owner with an empty slot, live 2026-12-02).
            bool finishing = removed > 0 && (problem == null || problem == "cancelled");
            bool stopAsked = !ctx.Continue || problem == "cancelled";
            TaskContext addCtx = finishing ? TaskHelpers.Finishing(ctx, FinishLimit) : ctx;
            if (finishing) problem = null;
            if (problem == null)
                foreach (PetCard p in add)
                {
                    problem = Change(addCtx, p, false);
                    if (problem != null) break;
                    p.Equipped = true; added++;
                }
            inv.EquippedUtc = now;
            equipPending = removed > added && problem != null;
            inv.EquipProblem = problem;
            inv.EquipNote = problem == null
                ? "Equipped " + string.Join(", ", target.Select(p => p.Label())) + " (" + removed + " removed, " + added + " equipped)." + (finishing && stopAsked ? " The Equip was finished after a stop request, so no slot was left empty." : "")
                : "Changed " + (removed + added) + " of " + (remove.Count + add.Count) + " pets, then stopped: " + problem + ".";
            inv.Plan = PetPlanner.Plan(card, inv, ctx.Settings.Goals, now);
            ctx.Knowledge.Pets = inv;
            return inv.EquipNote;
        }

        /// <summary>Which worn pets come off and which new ones go on (by what they are, so two identical pets are interchangeable).</summary>
        internal static void Diff(List<PetCard> wear, List<PetCard> target, out List<PetCard> remove, out List<PetCard> add)
        {
            var left = target.ToList();
            remove = new List<PetCard>();
            foreach (PetCard w in wear)
            {
                PetCard same = left.FirstOrDefault(t => t.Signature() == w.Signature());
                if (same != null) left.Remove(same); else remove.Add(w);
            }
            add = left.Where(t => !t.Equipped).ToList();
        }

        /// <summary>
        /// Finds the pet on the grid (walking it from the top: the game re-sorts the grid after every change) and presses Remove or Equip on its popup.
        /// Returns null when done, else why not.
        /// </summary>
        string Change(TaskContext ctx, PetCard want, bool removing)
        {
            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Pets);
            if (!nav.Arrived) return "the Pets page could not be reached";
            if (ToTop(ctx) != null) return "the pet grid could not be scrolled";
            string sig = want.Signature();
            var walk = new GridWalk(Spec());
            var looked = new HashSet<string>();   // places whose popup this walk opened here (a place the move's check opened is looked at again)
            for (int page = 0; page < MaxPages; page++)
            {
                if (!ctx.Continue) return "cancelled";
                foreach (Rect tile in Readers.PetTiles(Uncovered(ctx)))
                {
                    string key = walk.Key(tile);
                    if (!looked.Add(key)) continue;
                    InputResult tap = ctx.Input.Tap(Catalog.Pets.Tile(tile), ScreenId.Pets, Id);
                    if (!tap.Ok || !tap.Sent) continue;
                    if (!TaskHelpers.WaitFor(ctx, 3, ScreenId.PetInfo).Matched) { if (CloseAny(ctx) != null) return "a popup could not be closed"; continue; }
                    Frame frame;
                    PetInfoInfo info = TaskHelpers.ReadUntil(ctx, f => ReadPopup(ctx, f), Good, out frame, 3, 350);
                    if (Good(info)) walk.Cards[key] = info.Pet;
                    else if (!walk.Cards.ContainsKey(key)) walk.Cards[key] = null;
                    if (Good(info) && info.Pet.Signature() == sig && info.RemoveButton == removing)
                    {
                        InputResult press = ctx.Input.Tap(removing ? Catalog.PetInfo.Remove : Catalog.PetInfo.Equip, ScreenId.PetInfo, Id);
                        if (!press.Ok) { Close(ctx); return (removing ? "Remove" : "Equip") + " was refused (" + press.Reason + ")"; }
                        if (!press.Sent) { Close(ctx); return "dry run"; }
                        TaskHelpers.Pause(ctx, 900);
                        WaitResult after = TaskHelpers.WaitFor(ctx, 4, ScreenId.Pets, ScreenId.PetInfo);
                        if (after.Matched && after.Last != null && after.Last.Id == ScreenId.PetInfo && Close(ctx) != null) return "the popup did not close";
                        Uncovered(ctx);
                        return null;
                    }
                    if (Close(ctx) != null) return "a pet popup could not be closed";
                }
                GridStep step = walk.Page(ctx);
                if (step.Stop != null) return step.Stop.Summary;
                if (step.End || step.Problem != null) break;
            }
            return want.Label() + " was not found on the grid";
        }
    }
}
