using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Clan rallies (0.6.13; the owner, 2026-12-03: "Can we have AA auto help with rallies, too? If it detects the icon ... it can click it ... I have to hit
    /// Dismiss before I can join the other rally ... When the rally is finished it should dismiss it", "it can hit the collect all button if it's present,
    /// too", "I can only join one rally at a time. So prefer ones with lower timers"). From Home, the rally icon (its red dot) opens the clan page's Rallies
    /// list. There, in this order and re-reading the list after every tap: Collect All (or each Collect), each Dismiss, then the Join of the open rally with
    /// the least time left, unless a red Leave shows (already in a rally). The list is left by the clan X. After a Join, the task comes back as the joined
    /// rally's timer runs out, so the finished rally is dismissed at once and the next one can be joined. Spends nothing.
    /// <para>
    /// The engine brings the task forward the moment the icon shows: from the passive watch while idle, at the start of a round and between the tasks of a
    /// round (never in the middle of a task, so a mount or pet swap is never interrupted): EngineHost.CheckHomeRally.
    /// </para>
    /// </summary>
    public sealed class RallyTask : CoreTask
    {
        /// <summary>With no rally joined, look again after this long (the engine's watch on Home brings it forward when the icon shows).</summary>
        public static readonly TimeSpan Recheck = TimeSpan.FromMinutes(30);
        /// <summary>Joined: come back this long after the joined rally's timer ends (it shows Success! and Dismiss a few seconds later).</summary>
        public static readonly TimeSpan AfterEnd = TimeSpan.FromSeconds(2);
        /// <summary>Joined, but its timer could not be read: look again after this long.</summary>
        public static readonly TimeSpan JoinedUnread = TimeSpan.FromSeconds(60);
        /// <summary>At most this many taps on the list in one run (Collect All, a few Collects and Dismisses, one Join).</summary>
        public const int MaxTaps = 12;
        /// <summary>The joined rally ended but its icon did not show yet: look again after this long, for <see cref="EndGrace"/> after the end.</summary>
        public static readonly TimeSpan EndRetry = TimeSpan.FromSeconds(5);
        public static readonly TimeSpan EndGrace = TimeSpan.FromMinutes(2);

        /// <summary>When the rally this task joined (or found joined) ends, as last read; null when not in one.</summary>
        DateTime? joinedEndsUtc;

        public override string Id { get { return TaskIds.Rallies; } }
        public override bool IsEnabled(AutomationSettings settings) { return settings != null && settings.Rallies != null && settings.Rallies.Enabled; }

        protected override TaskOutcome Execute(TaskContext ctx)
        {
            DateTime now = TaskHelpers.Now(ctx);
            bool join = ctx.Settings.Rallies.Join;

            // ---- reach the Rallies list: from Home by the rally icon (or it is already open)
            Frame frame;
            Classification c = ctx.Input.Look(out frame);
            if (!(c.Id == ScreenId.ClanRallies && c.Confidence >= ScreenClassifier.Trusted))
            {
                if (!(c.Id == ScreenId.Home && c.Confidence >= ScreenClassifier.Trusted))
                {
                    NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Home);
                    if (!nav.Arrived) return TaskHelpers.NavFailure(ctx, nav, "the home screen");
                    c = ctx.Input.Look(out frame);
                }
                RallyIconInfo icon = Readers.HomeRallyIcon(frame);
                if (!icon.Found)
                {
                    // The joined rally just ended: its Success! and Dismiss can take a few seconds to light the icon's dot, so look again shortly.
                    bool justEnded = joinedEndsUtc.HasValue && now >= joinedEndsUtc.Value - AfterEnd && now <= joinedEndsUtc.Value + EndGrace;
                    if (!justEnded) joinedEndsUtc = null;
                    TaskOutcome none = Quiet(TaskOutcome.Nothing("No rally waiting: the rally icon is not on Home.", now + (justEnded ? EndRetry : Recheck)));
                    none.WatchOnly = !justEnded;   // the 30-minute look never reopens BlueStacks (the watch on Home brings the task forward)
                    return none;
                }
                InputResult tap;
                TaskOutcome stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.Home.RallyIcon(icon), ScreenId.Home, "the rally icon", out tap);
                if (stop != null) return stop;
                WaitResult opened = TaskHelpers.WaitFor(ctx, 5, ScreenId.ClanRallies);
                if (!opened.Matched)
                {
                    Frame seen = ctx.Input.Capture();
                    TaskHelpers.GoHome(ctx, Id);
                    return TaskHelpers.FailWithFrame(ctx, Id, seen, "The rally icon did not open the Rallies list (" + (opened.Last == null ? "nothing read" : opened.Last.ToString()) + ").");
                }
            }

            // ---- collect, dismiss, join: one tap at a time, the list re-read after each (it closes up)
            int collectedAll = 0, collected = 0, dismissed = 0, taps = 0;
            bool joinedNow = false;
            string refused = null;
            RalliesInfo info = Read(ctx, out frame);
            RallyButton last = null;
            while (taps < MaxTaps && !TaskHelpers.IsCancelled(ctx))
            {
                RallyButton pick = info.CollectAll ?? info.Of(RallyButtonKind.Collect).FirstOrDefault() ?? info.Of(RallyButtonKind.Dismiss).FirstOrDefault()
                    ?? (join && !info.Joined && !joinedNow ? info.BestJoin : null);
                if (pick == null) break;
                // The same button still in the same place after its tap: the tap did nothing (a slow game, a full rally). Never press it twice.
                if (last != null && last.Kind == pick.Kind && Math.Abs(last.Rect.Y - pick.Rect.Y) <= 14) { refused = pick.Kind + ": still there after it was pressed"; break; }
                last = pick;
                InputResult r = ctx.Input.Tap(Catalog.ClanRallies.Button(pick), ScreenId.ClanRallies, Id);
                if (!r.Ok) { refused = pick.Kind + ": " + r.Reason; break; }
                if (!r.Sent) { TaskHelpers.GoHome(ctx, Id); return TaskHelpers.DryRun("press " + pick.Kind + " on the Rallies list"); }
                taps++;
                switch (pick.Kind)
                {
                    case RallyButtonKind.CollectAll: collectedAll++; break;
                    case RallyButtonKind.Collect: collected++; break;
                    case RallyButtonKind.Dismiss: dismissed++; break;
                    case RallyButtonKind.Join: joinedNow = true; break;
                }
                TaskHelpers.Pause(ctx, 600);
                info = Read(ctx, out frame);
            }

            // ---- the joined rally's timer decides when to come back
            RallyButton mine = info.Of(RallyButtonKind.Leave).FirstOrDefault();
            bool waitingFor = mine != null;
            int unknown = info.Of(RallyButtonKind.Unknown).Count();
            string unknownNote = "";
            if (unknown > 0 && taps == 0)
            {
                string file = TaskHelpers.SaveDiagnostic(ctx, frame, Id, "rally-unread");
                unknownNote = " " + unknown + " button(s) on the list could not be read, so they were left alone." + (file == null ? "" : " [picture: " + System.IO.Path.GetFileName(file) + "]");
            }
            TaskHelpers.GoHome(ctx, Id);
            DateTime after = TaskHelpers.Now(ctx);

            var did = new List<string>();
            if (collectedAll > 0) did.Add("pressed Collect All");
            if (collected > 0) did.Add("collected " + collected + " reward" + (collected == 1 ? "" : "s"));
            if (dismissed > 0) did.Add("dismissed " + dismissed + " finished rall" + (dismissed == 1 ? "y" : "ies"));
            if (joinedNow) did.Add(waitingFor ? "joined a rally" : "pressed Join, but the list shows no rally joined");
            string what = did.Count == 0 ? "" : Capital(string.Join(", ", did)) + ".";

            DateTime next;
            string state;
            joinedEndsUtc = null;
            if (waitingFor)
            {
                if (mine.Timer.HasValue)
                {
                    joinedEndsUtc = after + mine.Timer.Value;
                    next = after + mine.Timer.Value + AfterEnd;
                    state = " In a rally: " + TaskHelpers.Duration(mine.Timer.Value) + " left; it is dismissed when it ends.";
                }
                else { next = after + JoinedUnread; joinedEndsUtc = after + JoinedUnread; state = " In a rally (its timer could not be read)."; }
            }
            else
            {
                next = after + Recheck;
                int open = info.Of(RallyButtonKind.Join).Count();
                state = open > 0 && !join ? " " + open + " open rall" + (open == 1 ? "y" : "ies") + " not joined (joining is off)." : "";
            }
            if (refused != null) state += " A tap was refused (" + refused + ").";

            string summary = (what + state + unknownNote).Trim();
            if (taps == 0 && summary.Length == 0) summary = "Nothing to collect, dismiss or join on the Rallies list.";
            var outcome = taps > 0 ? TaskOutcome.Done(summary, next) : TaskOutcome.Nothing(summary, next);
            outcome.WatchOnly = !waitingFor;   // nothing joined: a look while open anyway, never a reason to reopen BlueStacks
            return Quiet(outcome);
        }

        /// <summary>The task's own short watch: no random wait on top (a rally lasts minutes).</summary>
        static TaskOutcome Quiet(TaskOutcome o) { o.NoRandomWait = true; return o; }

        /// <summary>Reads the list until every button's word reads (at most three looks, the list may still be closing up).</summary>
        static RalliesInfo Read(TaskContext ctx, out Frame frame)
        {
            RalliesInfo info = TaskHelpers.ReadUntil(ctx, f => Readers.Rallies(f, ctx.Ocr), r => r != null && r.Buttons.All(b => b.Kind != RallyButtonKind.Unknown), out frame, 3, 400);
            return info ?? new RalliesInfo();
        }

        static string Capital(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }
    }
}
