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
    /// Mounts (0.5.0, the owner 2026-11-25: "a 'mount finder' so to speak like we have the 'Pets' option that will find the best mount for my current build").
    /// Opens the Mounts popup from the equipped mount's tile on Home, scrolls its grid to the top, opens every mount tile's popup and reads it (rarity, name,
    /// flat damage and health, substats, equipped), closes it, and scrolls on by measured steps until the list ends (0.5.1: a step the frames cannot
    /// measure because the rows look alike is told by opening one tile whose mount differs between the possible steps). <see cref="PetPlanner.PlanMount"/> then
    /// picks the best single mount for the owner's stat goals and real strength, valued exactly as pets are. It changes the equipped mount only when
    /// Settings &gt; Mounts &gt; Auto equip is on or the owner pressed "Equip this mount", and only with the "mounts" guard: Remove first, then Equip. It never taps
    /// Summon (it spends mount keys), the x1 toggle, the "i", the key plus or Upgrade. With Auto lock on (0.5.5) it presses the open padlock of a mount
    /// with a top roll, guard "mount-lock"; it never unlocks.
    /// </summary>
    public sealed class MountTask : CoreTask
    {
        /// <summary>
        /// The upward drag that pages the grid and the downward one that goes back to the top, on the white margin left of the tiles, both inside
        /// <see cref="Catalog.Mounts.Grid"/>. Live (2026-11-25) a 330 px drag in 900 ms flung the grid on by 327..498 px, close to the 613 px that can still
        /// be measured, so a page is a shorter, slower 200 px drag in 1200 ms (less fling).
        /// </summary>
        const int DragX = 158, PageFromY = 1150, PageToY = 950, PageMs = 1200, TopFromY = 600, TopToY = 1200, DragMs = 900;
        const int MaxPages = 120, MaxTopDrags = 15, MaxMounts = 600, MaxProbes = 3;
        /// <summary>How long the Equip after a Remove may go on after a stop request (0.6.8, see <see cref="TaskHelpers.Finishing"/>).</summary>
        internal static readonly TimeSpan FinishLimit = TimeSpan.FromMinutes(30);   // 0.6.10: bounded by the grid walk itself (90 s / 120 s ran out walking 218 mounts on 2026-12-02)

        /// <summary>0.6.10: set when a Remove was not followed by its Equip; the task then asks for the Equip again at once (the next round), see Execute.</summary>
        bool equipPending;

        public override string Id { get { return TaskIds.Mounts; } }
        public override bool IsEnabled(AutomationSettings settings) { return settings != null && settings.Mounts != null && settings.Mounts.Enabled; }

        protected override TaskOutcome Execute(TaskContext ctx)
        {
            DateTime now = TaskHelpers.Now(ctx);
            MountOptions opt = ctx.Settings.Mounts;
            TimeSpan refresh = TimeSpan.FromHours(Math.Max(1, opt.RefreshHours));
            bool equipAsked = ctx.Knowledge.MountEquipRequestedUtc.HasValue;

            PetInventory known = ctx.Knowledge.Mounts;
            bool lockDue = AutoLock.ScanDue(known, opt.AutoLock, opt.LockTopPercent);
            if (!ctx.Forced && !equipAsked && !lockDue && known != null && known.Complete && now - known.ScannedUtc < refresh && known.ScannedUtc <= now)
                return TaskOutcome.Nothing("Mounts are fresh (scanned " + TaskHelpers.Duration(now - known.ScannedUtc) + " ago).", known.ScannedUtc + refresh);

            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Mounts);
            if (!nav.Arrived) return TaskHelpers.NavFailure(ctx, nav, "the Mounts popup");

            locker = opt.AutoLock ? new AutoLock(Catalog.MountInfo.Lock, ScreenId.MountInfo, Id, "mount", opt.LockTopPercent) : null;
            TaskOutcome stop;
            PetInventory inv = Scan(ctx, now, out stop);
            string lockNote = locker == null ? null : locker.Finish(inv);
            locker = null;
            if (stop != null) { TaskHelpers.GoHome(ctx, Id); return stop; }
            if (TaskHelpers.IsCancelled(ctx)) return TaskHelpers.Cancelled();

            StatCard card = ctx.Knowledge.OwnCard;
            inv.Plan = PetPlanner.PlanMount(card, inv, ctx.Settings.Goals, now);
            ctx.Knowledge.Mounts = inv;
            try { if (ctx.History != null) ctx.History.Append("mounts", inv); }
            catch (Exception ex) { ctx.Warn("Could not write the mounts history: " + ex.Message); }

            string equipNote = null;
            if (equipAsked || opt.AutoEquip) equipNote = MaybeEquip(ctx, inv, card, equipAsked, now);
            if (equipAsked) ctx.Knowledge.MountEquipRequestedUtc = null;
            // 0.6.10: a Remove whose Equip did not happen is finished first thing in the next round (the request makes the task due and opens its guard).
            bool pending = equipPending; equipPending = false;
            if (pending) ctx.Knowledge.MountEquipRequestedUtc = now;
            TaskHelpers.GoHome(ctx, Id);

            string summary = "Read " + inv.Pets.Count + " mount" + (inv.Pets.Count == 1 ? "" : "s") + (inv.Unread > 0 ? " (" + inv.Unread + " could not be read)" : "")
                + (inv.Complete ? "" : " (the end of the list was not confirmed)") + ". " + (inv.Plan == null ? "" : inv.Plan.Summary);
            if (!string.IsNullOrEmpty(equipNote)) summary += " " + equipNote;
            if (!string.IsNullOrEmpty(lockNote)) summary += " " + lockNote;
            DateTime next = now + (inv.Complete ? refresh : TimeSpan.FromHours(1));
            if (pending) { summary += " The Equip is finished at the next round."; next = now; }
            return TaskOutcome.Done(summary.Trim(), next);
        }

        // ================================================================ scanning

        /// <summary>Reads a mount's popup. A seam for the scroll tests, which stand in for the popups' text.</summary>
        internal Func<TaskContext, Frame, PetInfoInfo> ReadPopup = (ctx, f) => Readers.MountInfo(f, ctx.Ocr);

        /// <summary>The grid as the shared walker pages it (<see cref="GridWalk"/>).</summary>
        GridSpec Spec()
        {
            return new GridSpec
            {
                Noun = "mount", TaskId = Id, Screen = ScreenId.Mounts, Grid = Catalog.Mounts.Grid,
                DragX = DragX, PageFromY = PageFromY, PageToY = PageToY, PageMs = PageMs,
                ColumnX = Layout.MountColumnX, GridTop = Layout.MountGridTop, Pitch = Layout.MountPitch,
                Tiles = Readers.MountTiles, Shifts = Readers.MountGridShifts, Uncovered = Uncovered, Open = Open, MaxProbes = MaxProbes
            };
        }

        /// <summary>Reads every mount on the grid. <paramref name="stop"/> is set when a refusal or a dry run ends the task.</summary>
        PetInventory Scan(TaskContext ctx, DateTime now, out TaskOutcome stop)
        {
            var inv = new PetInventory { ScannedUtc = now };
            stop = ToTop(ctx);
            if (stop != null) return inv;

            var walk = new GridWalk(Spec());
            for (int page = 0; page < MaxPages && inv.Pets.Count < MaxMounts; page++)
            {
                if (TaskHelpers.IsCancelled(ctx)) return inv;
                foreach (Rect tile in Readers.MountTiles(Uncovered(ctx)))
                {
                    if (TaskHelpers.IsCancelled(ctx)) return inv;
                    string key = walk.Key(tile);
                    if (walk.Cards.ContainsKey(key)) continue;
                    PetCard mount;
                    stop = Open(ctx, tile, out mount);
                    if (stop != null) return inv;
                    walk.Cards[key] = mount;
                    Keep(inv, mount);
                }

                GridStep step = walk.Page(ctx);
                foreach (PetCard m in step.Probed) Keep(inv, m);   // a new place opened to measure the move is read already
                if (step.Stop != null) { stop = step.Stop; return inv; }
                if (step.End) { inv.Complete = true; break; }
                if (step.Problem != null) { inv.Note = step.Problem; break; }
            }
            if (!inv.Complete && inv.Note == null) inv.Note = "the scan stopped at its limit of " + MaxPages + " pages or " + MaxMounts + " mounts";
            return inv;
        }

        static void Keep(PetInventory inv, PetCard mount)
        {
            if (mount == null) { inv.Unread++; return; }
            mount.Index = inv.Pets.Count;
            inv.Pets.Add(mount);
        }

        /// <summary>Drags the grid down until it no longer moves (the top of the list). Also the war clutch's mount merges (0.6.9).</summary>
        internal static TaskOutcome ToTop(TaskContext ctx, string taskId = TaskIds.Mounts)
        {
            Frame prev = Uncovered(ctx);
            for (int i = 0; i < MaxTopDrags; i++)
            {
                if (TaskHelpers.IsCancelled(ctx)) return null;
                InputResult drag = ctx.Input.Swipe(Catalog.Mounts.Grid, DragX, TopFromY, DragX, TopToY, DragMs, ScreenId.Mounts, taskId);
                if (!drag.Ok) return TaskOutcome.Refused(drag, "Refused to scroll the mount grid: " + drag.Reason);
                if (!drag.Sent) return TaskHelpers.DryRun("scroll the mount grid to the top");
                TaskHelpers.Pause(ctx, 700);
                Frame cur = TaskHelpers.WaitStable(ctx, 2500, 250);
                if (Readers.MountGridStill(prev, cur)) return null;
                prev = cur;
            }
            return null;
        }

        /// <summary>A frame of the Mounts popup with nothing over the grid (a toast fades in a few seconds).</summary>
        internal static Frame Uncovered(TaskContext ctx)
        {
            Frame f = TaskHelpers.WaitStable(ctx, 1500, 250);
            for (int i = 0; i < 12 && Readers.MountGridCovered(f); i++)
            {
                if (TaskHelpers.IsCancelled(ctx)) break;
                TaskHelpers.Pause(ctx, 500);
                f = ctx.Input.Capture();
            }
            return f;
        }

        /// <summary>Opens a tile, reads the popup and closes it. <paramref name="mount"/> is null when it could not be read.</summary>
        TaskOutcome Open(TaskContext ctx, Rect tile, out PetCard mount)
        {
            mount = null;
            InputResult tap = ctx.Input.Tap(Catalog.Mounts.Tile(tile), ScreenId.Mounts, Id);
            if (!tap.Ok) return tap.Refusal == Refusal.VerifierFailed ? null : TaskOutcome.Refused(tap, "Refused to open a mount: " + tap.Reason);
            if (!tap.Sent) return TaskHelpers.DryRun("open a mount");
            WaitResult w = TaskHelpers.WaitFor(ctx, 3, ScreenId.MountInfo);
            if (!w.Matched) return CloseAny(ctx);
            Frame frame;
            PetInfoInfo info = TaskHelpers.ReadUntil(ctx, f => ReadPopup(ctx, f), Good, out frame, 3, 350);
            if (Good(info)) mount = info.Pet;
            if (mount != null && locker != null)
            {
                TaskOutcome stop = locker.Apply(ctx, mount);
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
            InputResult x = ctx.Input.Tap(Catalog.MountInfo.Close, ScreenId.MountInfo, Id);
            if (!x.Ok) return CloseAny(ctx);
            if (!x.Sent) return TaskHelpers.DryRun("close the mount popup");
            WaitResult back = TaskHelpers.WaitFor(ctx, 3, ScreenId.Mounts);
            return back.Matched ? null : CloseAny(ctx);
        }

        /// <summary>Whatever opened instead (a toast, another popup), back to the Mounts popup by the navigator (its verified close buttons only).</summary>
        TaskOutcome CloseAny(TaskContext ctx)
        {
            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Mounts);
            return nav.Arrived ? null : TaskHelpers.NavFailure(ctx, nav, "the Mounts popup");
        }

        // ================================================================ equipping

        /// <summary>
        /// Changes the equipped mount to the plan's best one when that is allowed and worth it. Returns a short note for the summary (null when nothing was
        /// asked). Never equips on a card that is stale or a scan that did not reach the end of the list.
        /// </summary>
        string MaybeEquip(TaskContext ctx, PetInventory inv, StatCard card, bool asked, DateTime now)
        {
            PetPlan plan = inv.Plan;
            string why = null;
            if (!ctx.Input.IsGuardEnabled("mounts")) why = "the mounts guard is off";
            else if (plan == null || plan.Best == null) why = "there is no recommendation";
            else if (plan.AlreadyBest) why = null;
            else if (!inv.Complete) why = "the scan did not reach the end of the mount list";
            else if (card == null || ctx.Knowledge.OwnCardStaleSinceUtc.HasValue) why = "your stat card is missing or out of date (My stats reads it again)";
            else if (!asked && plan.Current != null && plan.Best.Score - plan.Current.Score < ctx.Settings.Mounts.MinImprovementPoints)
                why = "the gain is below the Auto equip threshold";
            if (plan != null && plan.AlreadyBest) { inv.EquipProblem = null; inv.EquipNote = "Already riding the best mount."; ctx.Knowledge.Mounts = inv; return asked ? inv.EquipNote : null; }
            if (why != null)
            {
                inv.EquipNote = "Mount not changed: " + why + ".";
                ctx.Knowledge.Mounts = inv;
                return asked || ctx.Settings.Mounts.AutoEquip ? inv.EquipNote : null;
            }

            var target = plan.Best.Indexes.Select(i => inv.Pets[i]).ToList();
            var ride = inv.EquippedPets();
            List<PetCard> remove, add;
            PetTask.Diff(ride, target, out remove, out add);
            int removed = 0, added = 0;
            string problem = null;
            foreach (PetCard m in remove)
            {
                if (!ctx.Continue) { problem = "cancelled"; break; }
                problem = Change(ctx, m, true);
                if (problem != null) break;
                m.Equipped = false; removed++;
            }
            // 0.6.8: once a mount came off, the Equip is finished even when a stop request ("I'm playing", Stop) arrives meanwhile, within
            // FinishLimit (live 2026-12-02 15:33 the owner was left with no mount: "stopped after 1 of 2 steps: cancelled").
            bool finishing = removed > 0 && (problem == null || problem == "cancelled");
            bool stopAsked = !ctx.Continue || problem == "cancelled";
            TaskContext addCtx = finishing ? TaskHelpers.Finishing(ctx, FinishLimit) : ctx;
            if (finishing) problem = null;
            if (problem == null)
                foreach (PetCard m in add)
                {
                    problem = Change(addCtx, m, false);
                    if (problem != null) break;
                    m.Equipped = true; added++;
                }
            inv.EquippedUtc = now;
            equipPending = removed > added && problem != null;
            inv.EquipProblem = problem;
            inv.EquipNote = problem == null
                ? "Equipped " + string.Join(", ", target.Select(m => m.Label())) + " as your mount." + (finishing && stopAsked ? " (The Equip was finished after a stop request, so you are not left without a mount.)" : "")
                : "The mount change stopped after " + (removed + added) + " of " + (remove.Count + add.Count) + " steps: " + problem + ".";
            inv.Plan = PetPlanner.PlanMount(card, inv, ctx.Settings.Goals, now);
            ctx.Knowledge.Mounts = inv;
            return inv.EquipNote;
        }

        /// <summary>
        /// Finds the mount on the grid (walking it from the top: the game may re-sort the grid after a change) and presses Remove or Equip on its popup.
        /// Returns null when done, else why not.
        /// </summary>
        string Change(TaskContext ctx, PetCard want, bool removing)
        {
            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Mounts);
            if (!nav.Arrived) return "the Mounts popup could not be reached";
            if (ToTop(ctx) != null) return "the mount grid could not be scrolled";
            string sig = want.Signature();
            var walk = new GridWalk(Spec());
            var looked = new HashSet<string>();   // places whose popup this walk opened here (a place the move's check opened is looked at again)
            for (int page = 0; page < MaxPages; page++)
            {
                if (!ctx.Continue) return "cancelled";
                foreach (Rect tile in Readers.MountTiles(Uncovered(ctx)))
                {
                    string key = walk.Key(tile);
                    if (!looked.Add(key)) continue;
                    InputResult tap = ctx.Input.Tap(Catalog.Mounts.Tile(tile), ScreenId.Mounts, Id);
                    if (!tap.Ok || !tap.Sent) continue;
                    if (!TaskHelpers.WaitFor(ctx, 3, ScreenId.MountInfo).Matched) { if (CloseAny(ctx) != null) return "a popup could not be closed"; continue; }
                    Frame frame;
                    PetInfoInfo info = TaskHelpers.ReadUntil(ctx, f => ReadPopup(ctx, f), Good, out frame, 3, 350);
                    if (Good(info)) walk.Cards[key] = info.Pet;
                    else if (!walk.Cards.ContainsKey(key)) walk.Cards[key] = null;
                    if (Good(info) && info.Pet.Signature() == sig && info.RemoveButton == removing)
                    {
                        InputResult press = ctx.Input.Tap(removing ? Catalog.MountInfo.Remove : Catalog.MountInfo.Equip, ScreenId.MountInfo, Id);
                        if (!press.Ok) { Close(ctx); return (removing ? "Remove" : "Equip") + " was refused (" + press.Reason + ")"; }
                        if (!press.Sent) { Close(ctx); return "dry run"; }
                        TaskHelpers.Pause(ctx, 900);
                        WaitResult after = TaskHelpers.WaitFor(ctx, 4, ScreenId.Mounts, ScreenId.MountInfo);
                        if (after.Matched && after.Last != null && after.Last.Id == ScreenId.MountInfo && Close(ctx) != null) return "the popup did not close";
                        Uncovered(ctx);
                        return null;
                    }
                    if (Close(ctx) != null) return "a mount popup could not be closed";
                }
                GridStep step = walk.Page(ctx);
                if (step.Stop != null) return step.Stop.Summary;
                if (step.End || step.Problem != null) break;
            }
            return want.Label() + " was not found on the grid";
        }
    }
}
