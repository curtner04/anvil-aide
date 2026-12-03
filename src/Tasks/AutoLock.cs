using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Auto lock (0.5.5, the owner 2026-11-25: "automatically lock any mount that has a stat that's in the top X% of its roll potential? Same for Pets"). While a
    /// pet's or a mount's popup is open in a scan, its padlock is pressed when one of its substats rolled within the top share of that stat's range
    /// (<see cref="StatRanges.TopPercent"/>). It only ever locks: the target is refused unless the padlock shows unlocked, and nothing ever unlocks.
    /// </summary>
    internal sealed class AutoLock
    {
        readonly Target target;
        readonly ScreenId screen;
        readonly string taskId, noun;
        readonly double topPercent;
        readonly List<string> locked = new List<string>();
        readonly List<string> failed = new List<string>();

        public AutoLock(Target target, ScreenId screen, string taskId, string noun, double topPercent)
        {
            this.target = target; this.screen = screen; this.taskId = taskId; this.noun = noun; this.topPercent = topPercent;
        }

        /// <summary>"+77.2% Critical Damage (top 3.5%)" for the card's best-placed roll in the top share, or null.</summary>
        public static string Why(PetCard card, double topPercent)
        {
            if (card == null) return null;
            double top;
            string stat = StatRanges.BestRoll(card.Stats, topPercent, out top);
            if (stat == null) return null;
            double v = card.Stat(stat);
            return (v >= 0 ? "+" : "") + v.ToString("0.##", CultureInfo.InvariantCulture) + "% " + stat + " (top " + top.ToString("0.#", CultureInfo.InvariantCulture) + "%)";
        }

        /// <summary>True when a scan with Auto lock at <paramref name="topPercent"/> should run although the last one is fresh.</summary>
        public static bool ScanDue(PetInventory known, bool autoLock, double topPercent)
        {
            if (!autoLock || known == null) return false;
            return !known.LockTopPercent.HasValue || topPercent > known.LockTopPercent.Value + 1e-9;
        }

        /// <summary>
        /// Locks the card whose popup is open when it qualifies. Returns a stop only for a dry run; a refusal or an unconfirmed lock is noted and the scan goes on
        /// (the popup is closed by its X as usual, or by the navigator when something else opened).
        /// </summary>
        public TaskOutcome Apply(TaskContext ctx, PetCard card)
        {
            string why = Why(card, topPercent);
            if (why == null || card.Locked == true) return null;
            string label = card.Label() + " " + why;
            if (card.Locked == null) { failed.Add(label + ": the padlock was not clear"); return null; }
            if (!ctx.Input.IsGuardEnabled(target.Guard)) { failed.Add(label + ": the '" + target.Guard + "' guard is off"); return null; }

            InputResult tap = ctx.Input.Tap(target, screen, taskId);
            if (!tap.Ok) { failed.Add(label + ": " + tap.Reason); ctx.Warn("Auto lock: refused to lock " + label + ": " + tap.Reason); return null; }
            if (!tap.Sent) return TaskHelpers.DryRun("lock " + card.Label());

            Frame f = null;
            for (int i = 0; i < 8; i++)
            {
                TaskHelpers.Pause(ctx, 300);
                f = ctx.Input.Capture();
                if (Readers.PopupLocked(f) == true)
                {
                    card.Locked = true;
                    locked.Add(label);
                    ctx.Info("Auto lock: locked " + label + ".");
                    return null;
                }
            }
            string file = null;
            try { if (f != null) file = ctx.Input.SaveFrame(f, "lock-unconfirmed"); } catch (Exception) { }
            failed.Add(label + ": the padlock did not show locked afterwards");
            ctx.Warn("Auto lock: pressed the padlock of " + label + " but it did not show locked" + (file == null ? "" : " [picture: " + System.IO.Path.GetFileName(file) + "]") + "; it is not pressed again.");
            return null;
        }

        /// <summary>Writes the scan's lock note and share into the inventory; returns a short count for the summary (null when nothing happened).</summary>
        public string Finish(PetInventory inv)
        {
            inv.LockTopPercent = topPercent;
            inv.LockFailed = failed.Count == 0 ? null : new List<string>(failed);
            if (locked.Count == 0 && failed.Count == 0) { inv.LockNote = null; return null; }
            var parts = new List<string>();
            if (locked.Count > 0) parts.Add("Locked " + locked.Count + " " + noun + (locked.Count == 1 ? "" : "s") + ": " + string.Join("; ", locked) + ".");
            if (failed.Count > 0) parts.Add("Not locked: " + string.Join("; ", failed.Take(5)) + (failed.Count > 5 ? " (and " + (failed.Count - 5) + " more)" : "") + ".");
            inv.LockNote = string.Join(" ", parts);
            // 0.6.11: the run's summary (the Dashboard card and the log) gets the counts only; the names are on the Pets or Mounts tab behind "Show locked"
            var brief = new List<string>();
            if (locked.Count > 0) brief.Add("Locked " + locked.Count + " " + noun + (locked.Count == 1 ? "" : "s") + ".");
            if (failed.Count > 0) brief.Add(failed.Count + " could not be locked.");
            return string.Join(" ", brief);
        }
    }
}
