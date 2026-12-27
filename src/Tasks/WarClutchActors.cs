using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// A summon for the war clutch (0.6.8; live 2026-12-02, research\live-w49\clutch and clutch2): on its screen, read the balance and the Summon button's
    /// price, press it under the actor's own guard, wait for the dark reveal screen with what was summoned, dismiss it with one tap on its empty top
    /// (<see cref="Catalog.PetReveal.DismissTop"/>), and check that the balance dropped. One press counts as one war action: a mount press gave one or two
    /// mounts live and a skill press five skills, so counting presses never counts more than happened. It stops at the first thing that is not as
    /// expected (a refusal, a screen it does not know, a balance that did not drop) and never changes the summon amount toggle.
    /// </summary>
    public abstract class SummonActor<TInfo> : IClutchActor where TInfo : SummonRowInfo, new()
    {
        const string Task = TaskIds.WarClutch;
        const int MaxDismissTaps = 3;

        public abstract string Kind { get; }
        /// <summary>The screen with the Summon row (the Mounts popup, the Skills tab).</summary>
        protected abstract ScreenId Screen { get; }
        protected abstract Target Button { get; }
        /// <summary>"Mounts popup", "Skills tab".</summary>
        protected abstract string ScreenName { get; }
        /// <summary>"mount", "skill": names the summons in notes and diagnostics.</summary>
        protected abstract string What { get; }
        /// <summary>"mount keys", "skill tickets".</summary>
        protected abstract string BalanceName { get; }
        /// <summary>"Summon x1", "Summon x5".</summary>
        protected abstract string ButtonName { get; }
        protected abstract double Keep(TaskContext ctx);
        /// <summary>True when the balance after a press shows the price taken (exact numbers), or any drop (a rounded "12.6k").</summary>
        protected abstract bool Dropped(TInfo before, TInfo after);

        /// <summary>Reads the Summon row. A seam for the tests (the captures' text needs the OCR engine).</summary>
        internal Func<TaskContext, Frame, TInfo> Read;

        public int Stock(TaskContext ctx, out string note)
        {
            NavResult nav = TaskHelpers.GoTo(ctx, Task, Screen);
            if (!nav.Arrived) { note = What + " summons not known: the " + ScreenName + " could not be reached (" + nav.Why + ")"; return -1; }
            Frame f;
            TInfo s = ReadRow(ctx, out f);
            double keep = Keep(ctx);
            int n = s.Presses(keep);
            if (n < 0)
            {
                note = What + " summons not known: " + (s.Problem(keep) ?? "the Summon row could not be read") + " (" + s + ")";
                TaskHelpers.SaveDiagnostic(ctx, f, Task, What + "-summon-row");
                return -1;
            }
            note = BalanceName + " " + Num(s.Balance) + " (keep " + Num(keep) + "), " + ButtonName + " costs " + Num(s.Cost) + ": " + n + " summon" + (n == 1 ? "" : "s");
            return n;
        }

        public int Do(TaskContext ctx, int count, out string note)
        {
            note = null;
            double keep = Keep(ctx);
            int done = 0;
            while (done < count)
            {
                if (!ctx.Continue) { note = "stopped on request"; break; }
                NavResult nav = TaskHelpers.GoTo(ctx, Task, Screen);
                if (!nav.Arrived) { note = "the " + ScreenName + " could not be reached (" + nav.Why + ")"; break; }
                Frame before;
                TInfo s = ReadRow(ctx, out before);
                string problem = s.Problem(keep);
                if (problem != null) { note = problem; break; }

                InputResult tap = ctx.Input.Tap(Button, Screen, Task);
                if (!tap.Ok) { note = ButtonName + " was refused (" + tap.Reason + ")"; break; }
                if (!tap.Sent) { note = "dry run"; break; }

                // a black frame, then the dark reveal screen (live: about a second)
                TaskHelpers.Pause(ctx, 900);
                // Only the reveal is waited for: right after the tap the summon screen is still shown for a moment (live 03-summon1-01).
                WaitResult shown = TaskHelpers.WaitFor(ctx, 6, ScreenId.PetReveal);
                bool revealed = shown.Matched;
                bool onScreen = !revealed && shown.Last != null && shown.Last.Id == Screen && shown.Last.Confidence >= ScreenClassifier.Trusted;
                if (!revealed && !onScreen)
                {
                    TaskHelpers.SaveDiagnostic(ctx, shown.Frame, Task, "after-" + What + "-summon");
                    note = "after " + ButtonName + " the screen was not recognised (" + (shown.Last == null ? "no frame" : shown.Last.Why) + "); nothing more was tapped";
                    done++;   // the press was sent: count it, the balance is most likely spent
                    break;
                }
                if (revealed)
                {
                    string why = Dismiss(ctx);
                    if (why != null) { note = why; done++; break; }
                }
                Frame after;
                TInfo a = ReadRow(ctx, out after);
                bool dropped = Dropped(s, a);
                if (!dropped && !revealed)
                {
                    TaskHelpers.SaveDiagnostic(ctx, after, Task, What + "-summon-no-change");
                    note = ButtonName + " showed no result and the " + BalanceName + " did not drop (" + Num(s.Balance) + " before, " + Num(a.Balance) + " after)";
                    break;
                }
                done++;
                if (!dropped)
                {
                    TaskHelpers.SaveDiagnostic(ctx, after, Task, What + "-summon-balance");
                    note = "the " + BalanceName + " did not read " + Num(s.Cost) + " lower after a summon (" + Num(s.Balance) + " before, " + Num(a.Balance) + " after), so it stopped";
                    break;
                }
            }
            return done;
        }

        /// <summary>Dismisses the reveal screen and waits for the summon screen. Null when it is back; else why not.</summary>
        string Dismiss(TaskContext ctx)
        {
            // let the summoned tiles settle before the tap
            TaskHelpers.WaitStable(ctx, 2500, 300);
            for (int i = 0; i < MaxDismissTaps; i++)
            {
                InputResult tap = ctx.Input.Tap(Catalog.PetReveal.DismissTop, ScreenId.PetReveal, Task);
                if (!tap.Ok) return "the summon result could not be dismissed (" + tap.Reason + ")";
                if (!tap.Sent) return "dry run";
                TaskHelpers.Pause(ctx, 500);
                WaitResult back = TaskHelpers.WaitFor(ctx, 5, Screen, ScreenId.PetReveal);
                if (back.Matched && back.Last.Id == Screen) return null;
                if (!back.Matched)
                {
                    TaskHelpers.SaveDiagnostic(ctx, back.Frame, Task, "after-summon-dismiss");
                    return "after the summon result the screen was not recognised (" + (back.Last == null ? "no frame" : back.Last.Why) + ")";
                }
            }
            return "the summon result stayed after " + MaxDismissTaps + " taps";
        }

        TInfo ReadRow(TaskContext ctx, out Frame frame)
        {
            return TaskHelpers.ReadUntil(ctx, f => Read(ctx, f) ?? new TInfo(), s => s.Toggle != null && s.Balance.HasValue && (s.Cost.HasValue || !s.Blue), out frame, 3, 400);
        }

        protected static string Num(double? v) { return v.HasValue ? ((long)Math.Round(v.Value)).ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "?"; }
    }

    /// <summary>Mount summons (Summon x1 on the Mounts popup, guard "mount-summon"; live 2026-12-02, research\live-w49\clutch): 47 keys a press.</summary>
    public sealed class MountSummonActor : SummonActor<MountSummonInfo>
    {
        public const string Guard = "mount-summon";
        public MountSummonActor() { Read = (ctx, f) => Readers.MountSummon(f, ctx.Ocr); }
        public override string Kind { get { return ClutchKinds.MountSummon; } }
        protected override ScreenId Screen { get { return ScreenId.Mounts; } }
        protected override Target Button { get { return Catalog.Mounts.Summon; } }
        protected override string ScreenName { get { return "Mounts popup"; } }
        protected override string What { get { return "mount"; } }
        protected override string BalanceName { get { return "mount keys"; } }
        protected override string ButtonName { get { return "Summon x1"; } }
        protected override double Keep(TaskContext ctx) { return ctx.Settings.Mounts.KeepKeys; }
        // the keys are exact numbers (146, 99, 52, 5): the price must be gone
        protected override bool Dropped(MountSummonInfo b, MountSummonInfo a) { return a.Keys.HasValue && b.Keys.HasValue && b.Cost.HasValue && b.Keys.Value - a.Keys.Value >= b.Cost.Value - 0.5; }
    }

    /// <summary>
    /// Skill summons (Summon x5 on the Skills tab, guard "skill-summon"; live 2026-12-02, research\live-w49\clutch2): 182 tickets a press for five skills.
    /// Counted per press like mount summons. The tickets show rounded ("12.8k" -> "12.6k"), so any drop of the reading counts as the price taken.
    /// </summary>
    public sealed class SkillSummonActor : SummonActor<SkillSummonInfo>
    {
        public const string Guard = "skill-summon";
        public SkillSummonActor() { Read = (ctx, f) => Readers.SkillSummon(f, ctx.Ocr); }
        public override string Kind { get { return ClutchKinds.SkillSummon; } }
        protected override ScreenId Screen { get { return ScreenId.Skills; } }
        protected override Target Button { get { return Catalog.Skills.Summon; } }
        protected override string ScreenName { get { return "Skills tab"; } }
        protected override string What { get { return "skill"; } }
        protected override string BalanceName { get { return "skill tickets"; } }
        protected override string ButtonName { get { return "Summon x5"; } }
        protected override double Keep(TaskContext ctx) { return ctx.Settings.WarClutch.KeepSkillTickets; }
        protected override bool Dropped(SkillSummonInfo b, SkillSummonInfo a)
        {
            if (!a.Tickets.HasValue || !b.Tickets.HasValue || !b.Cost.HasValue) return false;
            double drop = b.Tickets.Value - a.Tickets.Value;
            return drop > 0 && drop <= b.Cost.Value + Math.Max(1, b.Tickets.Value * 0.01);   // a rounded balance moves by about the price, never by much more
        }
    }

    /// <summary>
    /// The war clutch's merges (0.6.8 pets, 0.6.9 mounts): open the first item of the list (an equipped one: the grid starts with them) and its Upgrade
    /// (only the equipped item's) to reach the merge picker, drag its grid to the end where the Common items are, pick ONE free Common item (never an egg,
    /// a Locked or an Equipped one, never the quick-select paws or horseshoes) and press the header Upgrade (only with "1 Selected"), which merges at once.
    /// One press with one item counts as one war "Merge ..." action. The stock is the free Common items seen on the list's last page: a lower bound.
    /// 0.6.9 (the owner 2026-12-02): a merge also needs the category's last scan to be complete, to have run with Auto lock on (at least the share set now),
    /// with no lock that failed, and to be less than <see cref="ScanMaxAge"/> old, so the items with a top roll are locked before anything is merged.
    /// </summary>
    public abstract class MergeActor : IClutchActor
    {
        protected const string Task = TaskIds.WarClutch;
        const int MaxEndDrags = 25, DragX = 164, DragFromY = 1500, DragToY = 900, DragMs = 900;
        /// <summary>Below this share of changed grid pixels a drag has not moved the list (live 17: 38..51% while it moves, 0% at the end).</summary>
        const double Still = 0.03;
        /// <summary>How old the category's last lock scan may be for a merge.</summary>
        public static readonly TimeSpan ScanMaxAge = TimeSpan.FromHours(24);

        public abstract string Kind { get; }
        /// <summary>"pet" or "mount".</summary>
        protected abstract string Noun { get; }
        protected abstract ScreenId ListScreen { get; }
        protected abstract ScreenId InfoScreen { get; }
        protected abstract ScreenId MergeScreen { get; }
        protected abstract Target InfoUpgrade { get; }
        protected abstract Target MergeUpgrade { get; }
        protected abstract Corridor MergeGrid { get; }
        protected abstract Target Fodder(Rect tile);
        protected abstract List<Rect> FodderTiles(Frame f);
        /// <summary>Scrolls the list to its top; null when done, else the stop.</summary>
        protected abstract TaskOutcome ListToTop(TaskContext ctx);
        protected abstract Frame ListUncovered(TaskContext ctx);
        protected abstract List<Rect> ListTiles(Frame f);
        protected abstract Target ListTile(Rect tile);
        protected abstract PetInventory Known(TaskContext ctx);
        protected abstract bool AutoLock(TaskContext ctx);
        protected abstract double LockShare(TaskContext ctx);
        string Plural { get { return Noun + "s"; } }

        /// <summary>Why the last scan does not allow a merge now; null when it does. Static for the tests.</summary>
        public static string ScanProblem(PetInventory known, bool autoLock, double share, DateTime now, string noun)
        {
            string need = "needs a " + noun + " scan with Lock " + noun + "s on";
            if (!autoLock) return need + " (Lock " + noun + "s with a top roll is off)";
            if (known == null) return need + " (there has been no " + noun + " scan)";
            if (!known.Complete) return need + " (the last " + noun + " scan did not reach the end of the list)";
            if (!known.LockTopPercent.HasValue) return need + " (the last " + noun + " scan ran with Lock " + noun + "s off)";
            if (known.LockTopPercent.Value + 1e-9 < share) return need + " (the last scan locked the top " + known.LockTopPercent.Value + "%, the setting is now " + share + "%)";
            if (!string.IsNullOrEmpty(known.LockNote) && known.LockNote.IndexOf("Not locked", StringComparison.OrdinalIgnoreCase) >= 0)
                return need + " (the last scan could not lock every " + noun + " with a top roll)";
            if (known.ScannedUtc > now) return need + " (the last scan's time is in the future)";
            if (now - known.ScannedUtc >= ScanMaxAge) return need + " (the last one was " + TaskHelpers.Duration(now - known.ScannedUtc) + " ago, more than 24 hours)";
            return null;
        }

        protected string ScanProblem(TaskContext ctx) { return ScanProblem(Known(ctx), AutoLock(ctx), LockShare(ctx), TaskHelpers.Now(ctx), Noun); }

        public virtual int Stock(TaskContext ctx, out string note)
        {
            string why = ScanProblem(ctx);
            if (why != null) { note = Noun + " merges not counted: " + why; return -1; }
            why = OpenPicker(ctx);
            Frame end = null;
            if (why == null) why = ToEnd(ctx, out end);
            if (why != null)
            {
                note = Noun + " merges not known: " + why;
                TaskHelpers.GoTo(ctx, Task, ListScreen);
                return -1;
            }
            int n = FodderTiles(end).Count;
            TaskHelpers.GoTo(ctx, Task, ListScreen);
            note = n + " free Common " + (n == 1 ? Noun : Plural) + " on the merge list's last page";
            return n;
        }

        public virtual int Do(TaskContext ctx, int count, out string note)
        {
            note = null;
            int done = 0;
            string why = ScanProblem(ctx);
            if (why != null) { note = why; return 0; }
            why = OpenPicker(ctx);
            if (why != null) { note = why; TaskHelpers.GoTo(ctx, Task, ListScreen); return 0; }
            while (done < count)
            {
                if (!ctx.Continue) { note = "stopped on request"; break; }
                Frame end;
                why = ToEnd(ctx, out end);
                if (why != null) { note = why; break; }
                List<Rect> tiles = FodderTiles(end);
                if (tiles.Count == 0) { note = "no free Common " + Noun + " is left at the end of the merge list"; break; }

                InputResult pick = ctx.Input.Tap(Fodder(tiles[tiles.Count - 1]), MergeScreen, Task);
                if (!pick.Ok) { note = "picking a Common " + Noun + " was refused (" + pick.Reason + ")"; break; }
                if (!pick.Sent) { note = "dry run"; break; }
                TaskHelpers.Pause(ctx, 500);
                Frame picked = TaskHelpers.WaitStable(ctx, 2000, 250);
                if (!Readers.MergeUpgradeBlue(picked))
                {
                    TaskHelpers.SaveDiagnostic(ctx, picked, Task, Noun + "-merge-pick");
                    note = "after picking a " + Noun + " the header Upgrade did not turn blue";
                    break;
                }

                InputResult merge = ctx.Input.Tap(MergeUpgrade, MergeScreen, Task);
                if (!merge.Ok) { note = "the merge's Upgrade was refused (" + merge.Reason + ")"; break; }   // closing the picker drops the pick
                if (!merge.Sent) { note = "dry run"; break; }
                done++;   // the press was sent: the live merge happened at once (pets 09)
                TaskHelpers.Pause(ctx, 600);
                WaitResult after = TaskHelpers.WaitFor(ctx, 4, MergeScreen);
                if (!after.Matched)
                {
                    TaskHelpers.SaveDiagnostic(ctx, after.Frame, Task, "after-" + Noun + "-merge");
                    note = "after the merge's Upgrade the screen was not recognised (" + (after.Last == null ? "no frame" : after.Last.Why) + "); nothing more was tapped";
                    return done;
                }
                Frame settled = TaskHelpers.WaitStable(ctx, 2000, 250);
                if (!Readers.MergeUpgradeGrey(settled))
                {
                    TaskHelpers.SaveDiagnostic(ctx, settled, Task, Noun + "-merge-not-cleared");
                    note = "after the merge's Upgrade the header did not go back to grey, so it stopped";
                    break;
                }
            }
            TaskHelpers.GoTo(ctx, Task, ListScreen);
            return done;
        }

        /// <summary>From anywhere to the equipped item's merge picker. Null when it is shown; else why not.</summary>
        protected string OpenPicker(TaskContext ctx)
        {
            NavResult nav = TaskHelpers.GoTo(ctx, Task, ListScreen);
            if (!nav.Arrived) return "the " + Plural + " list could not be reached (" + nav.Why + ")";
            TaskOutcome top = ListToTop(ctx);
            if (top != null) return "the " + Noun + " grid could not be scrolled to its top (" + top.Summary + ")";
            Frame grid = ListUncovered(ctx);
            List<Rect> tiles = ListTiles(grid);
            if (tiles.Count == 0) return "no " + Noun + " tile was seen";
            Rect first = tiles.OrderBy(t => t.Y).ThenBy(t => t.X).First();
            InputResult open = ctx.Input.Tap(ListTile(first), ListScreen, Task);
            if (!open.Ok) return "opening the first " + Noun + " was refused (" + open.Reason + ")";
            if (!open.Sent) return "dry run";
            WaitResult popup = TaskHelpers.WaitFor(ctx, 3, InfoScreen);
            if (!popup.Matched) return "the first " + Noun + "'s popup did not open";
            TaskHelpers.WaitStable(ctx, 1500, 250);
            InputResult up = ctx.Input.Tap(InfoUpgrade, InfoScreen, Task);
            if (!up.Ok) return "Upgrade on the first " + Noun + "'s popup was refused (" + up.Reason + ")";
            if (!up.Sent) return "dry run";
            WaitResult picker = TaskHelpers.WaitFor(ctx, 4, MergeScreen);
            if (!picker.Matched)
            {
                TaskHelpers.SaveDiagnostic(ctx, picker.Frame, Task, Noun + "-merge-open");
                return "the merge picker did not open (" + (picker.Last == null ? "no frame" : picker.Last.Why) + ")";
            }
            return null;
        }

        /// <summary>Drags the picker's grid until it no longer moves (the end, where the Common items are). Null at the end; else why not.</summary>
        protected string ToEnd(TaskContext ctx, out Frame end, Action<Frame> page = null)
        {
            end = null;
            Frame prev = TaskHelpers.WaitStable(ctx, 1500, 250);
            if (page != null) page(prev);
            for (int i = 0; i < MaxEndDrags; i++)
            {
                if (!ctx.Continue) return "stopped on request";
                InputResult drag = ctx.Input.Swipe(MergeGrid, DragX, DragFromY, DragX, DragToY, DragMs, MergeScreen, Task);
                if (!drag.Ok) return "the merge list could not be scrolled (" + drag.Reason + ")";
                if (!drag.Sent) return "dry run";
                TaskHelpers.Pause(ctx, 700);
                Frame cur = TaskHelpers.WaitStable(ctx, 2500, 250);
                if (page != null) page(cur);
                if (Readers.MergeGridChange(prev, cur) < Still) { end = cur; return null; }
                prev = cur;
            }
            return "the end of the merge list was not reached in " + MaxEndDrags + " drags";
        }
    }

    /// <summary>
    /// Pet merges for the war clutch (0.6.8; live 2026-12-02, research\live-w49\clutch2): the equipped pet's merge picker, one free Common pet a press.
    /// Guard "pet-merge", on only with the War clutch, the Pets card's merge choice and Auto lock.
    /// </summary>
    public sealed class PetMergeActor : MergeActor
    {
        public const string Guard = "pet-merge";
        public override string Kind { get { return ClutchKinds.PetMerge; } }
        protected override string Noun { get { return "pet"; } }
        protected override ScreenId ListScreen { get { return ScreenId.Pets; } }
        protected override ScreenId InfoScreen { get { return ScreenId.PetInfo; } }
        protected override ScreenId MergeScreen { get { return ScreenId.PetMerge; } }
        protected override Target InfoUpgrade { get { return Catalog.PetInfo.Upgrade; } }
        protected override Target MergeUpgrade { get { return Catalog.PetMerge.Upgrade; } }
        protected override Corridor MergeGrid { get { return Catalog.PetMerge.Grid; } }
        protected override Target Fodder(Rect tile) { return Catalog.PetMerge.Fodder(tile); }
        protected override List<Rect> FodderTiles(Frame f) { return Readers.MergeFodderTiles(f); }
        protected override TaskOutcome ListToTop(TaskContext ctx) { return PetTask.ToTop(ctx, Task); }
        protected override Frame ListUncovered(TaskContext ctx) { return PetTask.Uncovered(ctx); }
        protected override List<Rect> ListTiles(Frame f) { return Readers.PetTiles(f); }
        protected override Target ListTile(Rect tile) { return Catalog.Pets.Tile(tile); }
        protected override PetInventory Known(TaskContext ctx) { return ctx.Knowledge.Pets; }
        protected override bool AutoLock(TaskContext ctx) { return ctx.Settings.Pets != null && ctx.Settings.Pets.AutoLock; }
        protected override double LockShare(TaskContext ctx) { return ctx.Settings.Pets == null ? 0 : ctx.Settings.Pets.LockTopPercent; }
    }

    /// <summary>
    /// Mount merges for the war clutch (0.6.9, the owner 2026-12-02: "Are the mounts and skill upgrades going to be added for the clutch win?"): the pet merge on
    /// the Mounts popup. The first mount of the list must be the equipped one (its popup's red Remove; else nothing is opened further), its Upgrade opens the
    /// mount merge picker (research\live-w49\clutch 16..24). Guard "mount-merge", on only with the War clutch, the Mounts card's merge choice and Auto lock.
    /// Since the owner's 2026-12-23 "it can scrap any of them regardless of quality", once a lock scan ran: a press merges every free mount of one quality, picked
    /// with its quick-select, lowest quality first. What was picked is checked before the merge (<see cref="PickProblem"/>), so nothing depends on the game
    /// leaving locked mounts out (it does: live 2026-12-23, research\live-w52\mount-merge). The war scores every mount merged, not the press (the owner 2026-12-23:
    /// "The war counts bull merge as points per mount merged"), so stock and result are mounts; a whole quality goes at once, also when fewer are needed.
    /// </summary>
    public sealed class MountMergeActor : MergeActor
    {
        public const string Guard = "mount-merge";
        public override string Kind { get { return ClutchKinds.MountMerge; } }
        protected override string Noun { get { return "mount"; } }
        protected override ScreenId ListScreen { get { return ScreenId.Mounts; } }
        protected override ScreenId InfoScreen { get { return ScreenId.MountInfo; } }
        protected override ScreenId MergeScreen { get { return ScreenId.MountMerge; } }
        protected override Target InfoUpgrade { get { return Catalog.MountInfo.Upgrade; } }
        // the one-at-a-time merge of the base class is not used for mounts: these two are never tapped
        protected override Target MergeUpgrade { get { throw new NotSupportedException("mounts merge by quality"); } }
        protected override Corridor MergeGrid { get { return Catalog.MountMerge.Grid; } }
        protected override Target Fodder(Rect tile) { throw new NotSupportedException("mounts merge by quality"); }
        protected override List<Rect> FodderTiles(Frame f) { return Readers.MountMergeFodderTiles(f); }
        protected override TaskOutcome ListToTop(TaskContext ctx) { return MountTask.ToTop(ctx, Task); }
        protected override Frame ListUncovered(TaskContext ctx) { return MountTask.Uncovered(ctx); }
        protected override List<Rect> ListTiles(Frame f) { return Readers.MountTiles(f); }
        protected override Target ListTile(Rect tile) { return Catalog.Mounts.Tile(tile); }
        protected override PetInventory Known(TaskContext ctx) { return ctx.Knowledge.Mounts; }
        protected override bool AutoLock(TaskContext ctx) { return ctx.Settings.Mounts != null && ctx.Settings.Mounts.AutoLock; }
        protected override double LockShare(TaskContext ctx) { return ctx.Settings.Mounts == null ? 0 : ctx.Settings.Mounts.LockTopPercent; }

        static bool Is(PetCard m, string quality) { return m != null && string.Equals(m.Rarity, quality, StringComparison.OrdinalIgnoreCase); }

        /// <summary>The mounts of a quality the last scan saw unlocked and not equipped. An unread lock counts as locked.</summary>
        public static int FreeInScan(PetInventory scan, string quality)
        {
            return scan == null || scan.Pets == null ? 0 : scan.Pets.Count(m => Is(m, quality) && !m.Equipped && m.Locked == false);
        }

        /// <summary>
        /// Why the picked mounts may not be merged; null when they may. <paramref name="selected"/> is the header's count, <paramref name="pages"/> what every
        /// page of the grid showed from top to end. More picks than the scan saw free means locked mounts were picked or new ones were never checked for a top roll.
        /// </summary>
        public static string PickProblem(PetInventory scan, string quality, int? selected, IList<MergeMarks> pages)
        {
            if (!selected.HasValue || selected.Value <= 0) return "the number of selected mounts could not be read";
            int free = FreeInScan(scan, quality);
            if (selected.Value > free) return selected.Value + " " + quality + " mounts were selected but the last scan saw " + free + " free: new or locked ones are among them, so mounts need a new scan";
            if (pages == null) return null;
            if (pages.Any(p => p.PickedLocked > 0)) return "a locked mount was selected";
            if (pages.Sum(p => p.Picked) == 0) return "no selected mount was seen in the list";
            if (scan.Pets.Any(m => m != null && !m.Equipped && m.Locked == true) && pages.Sum(p => p.Locked) == 0) return "the locked mounts were not seen in the list";
            return null;
        }

        /// <summary>The free mounts in the scan of every quality that has a quick-select.</summary>
        public override int Stock(TaskContext ctx, out string note)
        {
            string why = ScanProblem(ctx);
            if (why != null) { note = "mount merges not counted: " + why; return -1; }
            why = OpenPicker(ctx);
            List<MountShoe> shoes = why == null ? Readers.MountShoes(TaskHelpers.WaitStable(ctx, 1500, 250)) : null;
            TaskHelpers.GoTo(ctx, Task, ListScreen);
            if (why == null && shoes.Count == 0) why = "the quality buttons were not seen";
            if (why != null) { note = "mount merges not known: " + why; return -1; }
            var have = shoes.Where(s => FreeInScan(Known(ctx), s.Quality) > 0).ToList();
            note = have.Count == 0 ? "no free mount to merge" : "free mounts to merge: " + string.Join(", ", have.Select(s => FreeInScan(Known(ctx), s.Quality) + " " + s.Quality));
            return have.Sum(s => FreeInScan(Known(ctx), s.Quality));
        }

        public override int Do(TaskContext ctx, int count, out string note)
        {
            note = null;
            int done = 0;
            var tried = new HashSet<string>();
            var skipped = new List<string>();
            while (done < count)
            {
                if (!ctx.Continue) { skipped.Add("stopped on request"); break; }
                string why = ScanProblem(ctx) ?? OpenPicker(ctx);   // opened anew for each quality: the list then starts at its top
                if (why != null) { skipped.Add(why); break; }
                MountShoe shoe = Readers.MountShoes(TaskHelpers.WaitStable(ctx, 1500, 250)).FirstOrDefault(s => !tried.Contains(s.Quality) && FreeInScan(Known(ctx), s.Quality) > 0);
                if (shoe == null) { skipped.Add("no other quality has free mounts"); break; }
                tried.Add(shoe.Quality);
                bool stop;
                int merged;
                why = MergeQuality(ctx, shoe, out stop, out merged);
                done += merged;
                if (why == null) continue;
                skipped.Add(shoe.Quality + ": " + why);
                if (stop) { note = string.Join("; ", skipped); return done; }
                TaskHelpers.GoTo(ctx, Task, ListScreen);   // closing the picker drops the picks
            }
            TaskHelpers.GoTo(ctx, Task, ListScreen);
            if (skipped.Count > 0) note = string.Join("; ", skipped);
            return done;
        }

        /// <summary>Picks a quality, checks the picks and merges them. Null when merged; <paramref name="stop"/> when nothing more may be tapped, <paramref name="merged"/> the mounts sent.</summary>
        string MergeQuality(TaskContext ctx, MountShoe shoe, out bool stop, out int merged)
        {
            stop = false; merged = 0;
            InputResult pick = ctx.Input.Tap(Catalog.MountMerge.QuickSelect(shoe), MergeScreen, Task);
            if (!pick.Ok) return "its quick-select was refused (" + pick.Reason + ")";
            if (!pick.Sent) return "dry run";
            TaskHelpers.Pause(ctx, 500);
            Frame picked = TaskHelpers.WaitStable(ctx, 2000, 250);
            if (!Readers.MergeUpgradeBlue(picked)) { TaskHelpers.SaveDiagnostic(ctx, picked, Task, "mount-merge-pick"); return "nothing was selected"; }
            int? n = Readers.MergeSelectedCount(picked, ctx.Ocr);
            string why = PickProblem(Known(ctx), shoe.Quality, n, null);
            var pages = new List<MergeMarks>();
            if (why == null)
            {
                Frame end;
                why = ToEnd(ctx, out end, p => pages.Add(Readers.MountMergeMarks(p))) ?? PickProblem(Known(ctx), shoe.Quality, n, pages);
            }
            if (why != null) { TaskHelpers.SaveDiagnostic(ctx, TaskHelpers.WaitStable(ctx, 1000, 250), Task, "mount-merge-check"); return why; }
            if (!ctx.Continue) return "stopped on request";

            InputResult merge = ctx.Input.Tap(Catalog.MountMerge.UpgradeWith(n.Value), MergeScreen, Task);
            if (!merge.Ok) return "the merge's Upgrade was refused (" + merge.Reason + ")";
            if (!merge.Sent) return "dry run";
            merged = n.Value;
            // those mounts are gone: a later count must not take new ones for them
            Known(ctx).Pets.RemoveAll(m => Is(m, shoe.Quality) && !m.Equipped && m.Locked == false);
            ctx.Info("War clutch: merged " + n.Value + " " + shoe.Quality + " mounts into the equipped one with one press.");
            TaskHelpers.Pause(ctx, 600);
            WaitResult after = TaskHelpers.WaitFor(ctx, 4, MergeScreen);
            if (after.Matched) return null;
            TaskHelpers.SaveDiagnostic(ctx, after.Frame, Task, "after-mount-merge");
            stop = true;
            return "after the merge's Upgrade the screen was not recognised (" + (after.Last == null ? "no frame" : after.Last.Why) + "); nothing more was tapped";
        }
    }

    /// <summary>
    /// Skill upgrades for the war clutch (0.6.9; live 2026-12-02, research\live-w49\clutch3): Upgrade All on the Skills tab levels, at once and without a
    /// confirmation, every skill whose copies bar is full and green. It spends those copies, not tickets (13.8k before and after) and never gems, so
    /// <see cref="WarClutchOptions.KeepSkillTickets"/> is not touched; should the ticket balance ever drop after a press, it stops and says so. The stock
    /// is the number of full green bars (each is at least one level: the war's "Upgrade Skill" row counts a level); one press per call, and the levels it
    /// made are the full bars that are gone afterwards. Guard "skill-upgrade", on only with the War clutch and its "Upgrade skills" choice.
    /// </summary>
    public sealed class SkillUpgradeActor : IClutchActor
    {
        public const string Guard = "skill-upgrade";
        const string Task = TaskIds.WarClutch;
        public string Kind { get { return ClutchKinds.SkillUpgrade; } }

        /// <summary>Reads the ticket balance (null when it was not read). A seam for the tests.</summary>
        internal Func<TaskContext, Frame, double?> Tickets = (ctx, f) => Readers.SkillSummon(f, ctx.Ocr).Tickets;

        public int Stock(TaskContext ctx, out string note)
        {
            NavResult nav = TaskHelpers.GoTo(ctx, Task, ScreenId.Skills);
            if (!nav.Arrived) { note = "skill upgrades not known: the Skills tab could not be reached (" + nav.Why + ")"; return -1; }
            int n = Readers.SkillsReady(TaskHelpers.WaitStable(ctx, 1500, 250)).Count;
            note = n + " skill" + (n == 1 ? " has" : "s have") + " the copies for the next level";
            return n;
        }

        public int Do(TaskContext ctx, int count, out string note)
        {
            note = null;
            if (count <= 0) return 0;
            if (!ctx.Continue) { note = "stopped on request"; return 0; }
            NavResult nav = TaskHelpers.GoTo(ctx, Task, ScreenId.Skills);
            if (!nav.Arrived) { note = "the Skills tab could not be reached (" + nav.Why + ")"; return 0; }
            Frame before = TaskHelpers.WaitStable(ctx, 1500, 250);
            int ready = Readers.SkillsReady(before).Count;
            if (ready == 0) { note = "no skill has the copies for its next level"; return 0; }
            double? ticketsBefore = Tickets(ctx, before);

            InputResult tap = ctx.Input.Tap(Catalog.Skills.UpgradeAll, ScreenId.Skills, Task);
            if (!tap.Ok) { note = "Upgrade All was refused (" + tap.Reason + ")"; return 0; }
            if (!tap.Sent) { note = "dry run"; return 0; }
            TaskHelpers.Pause(ctx, 900);
            WaitResult back = TaskHelpers.WaitFor(ctx, 4, ScreenId.Skills);
            if (!back.Matched)
            {
                TaskHelpers.SaveDiagnostic(ctx, back.Frame, Task, "after-skill-upgrade");
                note = "after Upgrade All the screen was not recognised (" + (back.Last == null ? "no frame" : back.Last.Why) + "); nothing more was tapped";
                return 0;
            }
            Frame after = TaskHelpers.WaitStable(ctx, 2500, 300);
            int left = Readers.SkillsReady(after).Count;
            int done = Math.Max(0, ready - left);
            double? ticketsAfter = Tickets(ctx, after);
            if (ticketsBefore.HasValue && ticketsAfter.HasValue && ticketsAfter.Value < ticketsBefore.Value - Math.Max(1, ticketsBefore.Value * 0.01))
            {
                TaskHelpers.SaveDiagnostic(ctx, after, Task, "skill-upgrade-tickets");
                ctx.Warn("War clutch: the skill tickets dropped after Upgrade All (" + ticketsBefore.Value + " -> " + ticketsAfter.Value + "); it is not pressed again.");
                note = "the skill tickets dropped after Upgrade All; it is not pressed again";
                return done;
            }
            if (done == 0)
            {
                TaskHelpers.SaveDiagnostic(ctx, after, Task, "skill-upgrade-unchanged");
                note = "after Upgrade All the " + ready + " full bar" + (ready == 1 ? " was" : "s were") + " still full";
                return 0;
            }
            note = done + " skill" + (done == 1 ? "" : "s") + " levelled" + (left > 0 ? " (" + left + " still full)" : "");
            return done;
        }
    }

    /// <summary>
    /// A quick action the war clutch knows of but cannot do: its stock is "not known" (-1), so the decision never counts on it, and it never taps.
    /// 0.6.9: no kind uses it any more (mount merges and skill upgrades got their actors); kept for a kind seen in the war but not built yet.
    /// </summary>
    public sealed class NotYetActor : IClutchActor
    {
        readonly string kind, why;
        public NotYetActor(string kind, string why) { this.kind = kind; this.why = why; }
        public string Kind { get { return kind; } }
        public int Stock(TaskContext ctx, out string note) { note = ClutchKinds.Describe(kind, 2).Substring(2) + " not counted: " + why; return -1; }
        public int Do(TaskContext ctx, int count, out string note) { note = why; return 0; }
    }
}
