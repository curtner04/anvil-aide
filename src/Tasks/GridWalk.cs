using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>Opens a tile, reads its popup and closes it. <paramref name="card"/> is null when it could not be read; the answer is a stop (refusal, dry run).</summary>
    internal delegate TaskOutcome OpenTile(TaskContext ctx, Rect tile, out PetCard card);

    /// <summary>How a task's tile grid is laid out, paged and read (the Pets page's grid and the Mounts popup's).</summary>
    internal sealed class GridSpec
    {
        /// <summary>"pet" or "mount", for messages and diagnostics.</summary>
        public string Noun;
        public string TaskId;
        public ScreenId Screen;
        public Corridor Grid;
        /// <summary>The upward drag that pages the grid on (on the white margin left of the tiles).</summary>
        public int DragX, PageFromY, PageToY, PageMs;
        public int[] ColumnX;
        public int GridTop, Pitch;
        public Func<Frame, List<Rect>> Tiles;
        public Func<Frame, Frame, GridShift> Shifts;
        /// <summary>A frame with nothing over the grid.</summary>
        public Func<TaskContext, Frame> Uncovered;
        public OpenTile Open;
        /// <summary>How many tiles one page may open to tell look-alike row aliases apart.</summary>
        public int MaxProbes = 3;

        /// <summary>A tile's place in the whole grid: its column and its row counted from the top of the list.</summary>
        public string Key(Rect tile, int offset)
        {
            int col = Array.IndexOf(ColumnX, tile.X);
            int row = (int)Math.Round((tile.Y + offset - GridTop) / (double)Pitch);
            return col + "|" + row;
        }
    }

    /// <summary>One forward page: the end of the list, a stop, why the move could not be measured, or the move and the new places its check opened.</summary>
    internal sealed class GridStep
    {
        public bool End;
        public TaskOutcome Stop;
        public string Problem;
        public readonly List<PetCard> Probed = new List<PetCard>();
    }

    /// <summary>
    /// A walk down a tile grid (0.5.1 for mounts, 0.5.3 shared with pets): how far it has scrolled from the top, the card found at each place (null:
    /// opened but not read), and the page moves the frames alone decided (the drag's usual reach, the last resort when look-alike rows leave both the
    /// frames and the popups undecided).
    /// </summary>
    internal sealed class GridWalk
    {
        readonly GridSpec spec;
        public int Offset;
        public readonly Dictionary<string, PetCard> Cards = new Dictionary<string, PetCard>();
        public readonly List<int> Clear = new List<int>();

        public GridWalk(GridSpec spec) { this.spec = spec; }

        public string Key(Rect tile, int extra = 0) { return spec.Key(tile, Offset + extra); }

        /// <summary>
        /// Drags the grid one page on and works out how far it moved. The frames decide when one shift lines them up plainly best. Rows of look-alike
        /// tiles leave several shifts a whole row apart: then a tile whose card differs between those shifts is opened, and its popup rules out the shifts
        /// that put a different card there. Only when no popup can tell (look-alike duplicates) does the drag's usual reach pick, and only a shift within 50 px of it.
        /// </summary>
        public GridStep Page(TaskContext ctx)
        {
            var step = new GridStep();
            Frame before = spec.Uncovered(ctx);
            InputResult drag = ctx.Input.Swipe(spec.Grid, spec.DragX, spec.PageFromY, spec.DragX, spec.PageToY, spec.PageMs, spec.Screen, spec.TaskId);
            if (!drag.Ok) { step.Stop = TaskOutcome.Refused(drag, "Refused to scroll the " + spec.Noun + " grid: " + drag.Reason); return step; }
            if (!drag.Sent) { step.Stop = TaskHelpers.DryRun("scroll the " + spec.Noun + " grid"); return step; }
            TaskHelpers.Pause(ctx, 700);
            TaskHelpers.WaitStable(ctx, 2500, 250);
            Frame after = spec.Uncovered(ctx);

            GridShift shift = spec.Shifts(before, after);
            if (shift == null || shift.Candidates.Count == 0)
            {
                Unmeasured(ctx, before, after);
                step.Problem = "a scroll of the " + spec.Noun + " grid could not be measured, so the scan stopped there";
                return step;
            }

            int moved;
            var probes = new List<KeyValuePair<Rect, PetCard>>();
            if (shift.Clear || shift.Candidates.Count == 1) moved = shift.Best;
            else
            {
                string how;
                TaskOutcome stop;
                int? pick = Resolve(ctx, after, shift, probes, out stop, out how);
                if (stop != null) { step.Stop = stop; return step; }
                if (!pick.HasValue)
                {
                    Unmeasured(ctx, before, after);
                    step.Problem = "a scroll of the " + spec.Noun + " grid could not be told apart from one row more or less (" + shift + "), so the scan stopped there";
                    return step;
                }
                moved = pick.Value;
                ctx.Info(char.ToUpperInvariant(spec.Noun[0]) + spec.Noun.Substring(1) + " grid: moved " + moved + " px of " + shift + ", " + how + ".");
            }

            foreach (var p in probes)
            {
                string key = Key(p.Key, moved);
                if (Cards.ContainsKey(key)) continue;
                Cards[key] = p.Value;
                step.Probed.Add(p.Value);
            }
            if (moved <= 2) { step.End = true; return step; }
            if (shift.Clear) Clear.Add(moved);
            Offset += moved;
            return step;
        }

        /// <summary>
        /// Opens up to <see cref="GridSpec.MaxProbes"/> tiles whose card differs between the candidate shifts, until one popup leaves a single shift. The
        /// tiles it opened and read go into <paramref name="probes"/>. Null when nothing decides.
        /// </summary>
        int? Resolve(TaskContext ctx, Frame after, GridShift shift, List<KeyValuePair<Rect, PetCard>> probes, out TaskOutcome stop, out string how)
        {
            stop = null;
            how = "told by a " + spec.Noun + "'s popup";
            List<int> left = shift.Candidates.Select(c => c.Shift).ToList();
            var tried = new HashSet<string>();
            Func<Rect, int, string> expect = (tile, s) => { PetCard c; return Cards.TryGetValue(Key(tile, s), out c) && c != null ? c.Signature() : null; };
            List<Rect> tiles = spec.Tiles(after);
            for (int n = 0; n < spec.MaxProbes && left.Count > 1; n++)
            {
                // the tile whose card is known under the most shifts, with different cards under them
                Rect pick = default(Rect);
                int bestScore = 0;
                foreach (Rect tile in tiles)
                {
                    if (tried.Contains(tile.X + "," + tile.Y)) continue;
                    var e = left.Select(s => expect(tile, s)).ToList();
                    int knownCount = e.Count(x => x != null);
                    int outcomes = e.Where(x => x != null).Distinct().Count() + (knownCount < e.Count ? 1 : 0);
                    if (knownCount == 0 || outcomes < 2) continue;
                    int score = knownCount * 10 + outcomes;
                    if (score > bestScore) { bestScore = score; pick = tile; }
                }
                if (bestScore == 0) break;
                tried.Add(pick.X + "," + pick.Y);
                PetCard card;
                stop = spec.Open(ctx, pick, out card);
                if (stop != null) return null;
                if (card == null) continue;
                probes.Add(new KeyValuePair<Rect, PetCard>(pick, card));
                string sig = card.Signature();
                // 0.5.2: only a known, different card rules a shift out. A place not read yet stays possible even when this card was seen elsewhere:
                // the live lists hold many look-alike duplicates (live 2026-11-25, research\live-w25\scan2), and ruling such a place out kept the wrong
                // row alias and lost a row. A match proves a shift only for a card seen exactly once.
                int seen = Cards.Values.Count(c => c != null && c.Signature() == sig);
                var fits = left.Where(s => { string x = expect(pick, s); return x == null || x == sig; }).ToList();
                var proven = seen == 1 ? fits.Where(s => expect(pick, s) == sig).ToList() : new List<int>();
                if (proven.Count == 1) left = proven;
                else if (fits.Count > 0) left = fits;   // a misread that fits nothing keeps every shift in play
            }
            if (left.Count == 1) return left[0];
            if (Clear.Count > 0)
            {
                double usual = Clear.Average();
                var near = left.Where(s => Math.Abs(s - usual) <= 50).ToList();
                if (near.Count == 1) { how = "the one nearest the drag's usual " + Math.Round(usual) + " px"; return near[0]; }
            }
            return null;
        }

        /// <summary>Keeps the two frames of a move that could not be measured, for a later fix.</summary>
        void Unmeasured(TaskContext ctx, Frame before, Frame after)
        {
            TaskHelpers.SaveDiagnostic(ctx, before, spec.TaskId, spec.Noun + "-scroll-before");
            TaskHelpers.SaveDiagnostic(ctx, after, spec.TaskId, spec.Noun + "-scroll-after");
        }
    }
}
