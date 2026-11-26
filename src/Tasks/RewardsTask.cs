using System;
using System.Collections.Generic;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Collects the Offline Reward (free) and leaves the game on Home (DESIGN §8). The popup shows by itself when the game starts, so a
    /// first pass through the Navigator collects it; a second look opens it again through the home hammer to pick up what has built up since.
    /// The popup is read before Collect is pressed so the summary can say what was collected.
    /// </summary>
    public sealed class RewardsTask : CoreTask
    {
        /// <summary>Offline rewards keep building up: look again after this long.</summary>
        public static readonly TimeSpan Recheck = TimeSpan.FromHours(4);
        /// <summary>The least a full offline reward holds: the game's base cap. Research ("Max Offline Time") only raises it.</summary>
        public static readonly TimeSpan BaseCap = TimeSpan.FromHours(4);
        /// <summary>
        /// How long the popup is watched to tell a full reward (its collection time stands still) from one still counting. Over a minute, because from
        /// one hour on the popup shows only hours and minutes.
        /// </summary>
        public static readonly TimeSpan FullCheckWait = TimeSpan.FromSeconds(70);
        /// <summary>Only when full: a reward still counting at or past the expected cap, or one that could not be read, is looked at again after this long.</summary>
        public static readonly TimeSpan FullRecheck = TimeSpan.FromMinutes(30);

        public override string Id { get { return TaskIds.Rewards; } }
        public override bool IsEnabled(AutomationSettings settings) { return settings != null && settings.Rewards != null && settings.Rewards.CollectOffline; }

        protected override TaskOutcome Execute(TaskContext ctx)
        {
            bool collect = ctx.Settings.Rewards.CollectOffline;
            DateTime now = TaskHelpers.Now(ctx);
            if (collect && ctx.Settings.Rewards.OnlyWhenFull) return CollectWhenFull(ctx, now);
            var collected = new List<string>();
            OfflineRewardInfo first = null;

            // Pass 1: the popup that the game shows on start (read it before Navigator collects and closes it).
            Frame frame;
            Classification c = ctx.Input.Look(out frame);
            if (c.Id == ScreenId.OfflineReward && c.Confidence >= ScreenClassifier.Trusted) first = Readers.OfflineReward(frame, ctx.Ocr);

            NavResult nav = TaskHelpers.GoTo(ctx, Id, ScreenId.Home);
            if (!nav.Arrived) return TaskHelpers.NavFailure(ctx, nav, "the home screen");
            bool justCollected = nav.OfflineRewardCollected || ctx.OfflineRewardCollectedOnStart;
            if (nav.OfflineRewardCollected) collected.Add(Describe(first));
            else if (ctx.OfflineRewardCollectedOnStart) collected.Add("collected when the game started, amounts not read");
            if (TaskHelpers.IsCancelled(ctx)) return TaskHelpers.Cancelled();

            // Pass 2: what has built up since (only when we did not just collect it).
            string note = "";
            if (collect && !justCollected)
            {
                NavResult popup = TaskHelpers.GoTo(ctx, Id, ScreenId.OfflineReward);
                if (popup.Arrived)
                {
                    OfflineRewardInfo info = TaskHelpers.ReadUntil(ctx, f => Readers.OfflineReward(f, ctx.Ocr), r => r.Ok, out frame);
                    if (info != null && info.Collectable)
                    {
                        InputResult tap;
                        TaskOutcome stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.OfflineReward.Collect, ScreenId.OfflineReward, "Collect", out tap);
                        if (stop != null)
                        {
                            TaskHelpers.GoHome(ctx, Id);
                            return stop;
                        }
                        collected.Add(Describe(info));
                        // The button turns grey after collecting (the popup stays open).
                        TaskHelpers.WaitFor(ctx, 1.5, ScreenId.OfflineReward);
                    }
                    else note = info != null && info.Collect == CollectState.Collected ? "Nothing waiting yet." : "The offline reward could not be read.";
                    // Close it again (Navigator closes popups with the verified X).
                    NavResult back = TaskHelpers.GoTo(ctx, Id, ScreenId.Home, false);
                    if (!back.Arrived) return TaskHelpers.NavFailure(ctx, back, "the home screen");
                }
                else
                {
                    if (popup.Blocker == Blocker.Refused || popup.Blocker == Blocker.Stuck)
                    {
                        note = "The offline reward icon is not available right now.";
                        TaskHelpers.GoHome(ctx, Id);
                    }
                    else return TaskHelpers.NavFailure(ctx, popup, "the offline reward");
                }
            }

            DateTime next = now + Recheck;
            if (collected.Count > 0) return TaskOutcome.Done("Collected the offline reward (" + string.Join("; ", collected) + ").", next);
            if (!collect) return TaskOutcome.Nothing("Offline reward collection is off.", next);
            return TaskOutcome.Nothing(note.Length > 0 ? note : "No offline reward to collect.", next);
        }

        // ================================================================ only when full (0.3.16)

        /// <summary>
        /// "Only collect when full": open the popup (or use the one the game showed on start), read the collection time, and press Collect only when it
        /// stood still at the cap. Below the cap (the learned one, never less than <see cref="BaseCap"/>) it is closed with its X and looked at again when
        /// it should be full. At or past the cap the popup is watched for <see cref="FullCheckWait"/>: a time that did not move (and totals that did not
        /// grow) is full, and the cap is learned from it. A time still counting past a learned cap means research raised it: the cap is forgotten.
        /// </summary>
        TaskOutcome CollectWhenFull(TaskContext ctx, DateTime now)
        {
            OfflineRewardStatus known = ctx.Knowledge == null ? null : ctx.Knowledge.OfflineReward;
            double? cap = known == null ? null : known.CapMinutes;
            var status = new OfflineRewardStatus { ReadUtc = now, CapMinutes = cap, CollectedUtc = known == null ? null : known.CollectedUtc, CollectedFull = known != null && known.CollectedFull };

            NavResult popup = TaskHelpers.GoTo(ctx, Id, ScreenId.OfflineReward, false);
            if (!popup.Arrived)
            {
                if (popup.Blocker == Blocker.Refused || popup.Blocker == Blocker.Stuck)
                {
                    TaskHelpers.GoHome(ctx, Id);
                    return TaskOutcome.Nothing("The offline reward icon is not available right now.", now + FullRecheck);
                }
                return TaskHelpers.NavFailure(ctx, popup, "the offline reward");
            }

            Frame frame;
            Func<Frame, OfflineRewardInfo> read = f => Readers.OfflineReward(f, ctx.Ocr);
            Func<OfflineRewardInfo, bool> readable = r => r != null && (r.Collect == CollectState.Collected || (r.Collect == CollectState.Collectable && r.CollectionTime.HasValue));
            OfflineRewardInfo info = TaskHelpers.ReadUntil(ctx, read, readable, out frame);
            TimeSpan threshold = Threshold(cap);
            string summary; DateTime next; bool done = false;

            if (!readable(info))
            {
                summary = "The offline reward could not be read, so it was not collected (only when full).";
                next = now + FullRecheck;
            }
            else if (info.Collect == CollectState.Collected)
            {
                summary = "Nothing waiting yet (the reward was just collected). It is collected when full.";
                next = now + threshold;
                status.CollectionMinutes = 0;
                status.FullAtUtc = next;
            }
            else if (info.AtMax)
            {
                // The game itself says it is full ("11h 40m (max)", live 2026-11-18): no need to watch it stand still. Collect it and learn the cap.
                TimeSpan t = info.CollectionTime.Value;
                InputResult tap;
                TaskOutcome stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.OfflineReward.Collect, ScreenId.OfflineReward, "Collect", out tap);
                if (stop != null)
                {
                    Publish(ctx, status);
                    TaskHelpers.GoHome(ctx, Id);
                    return stop;
                }
                TaskHelpers.WaitFor(ctx, 1.5, ScreenId.OfflineReward);
                DateTime later = TaskHelpers.Now(ctx);
                status.CapMinutes = t.TotalMinutes;
                status.CollectionMinutes = 0;
                status.CollectedUtc = later;
                status.CollectedFull = true;
                next = later + Threshold(status.CapMinutes) + TimeSpan.FromMinutes(1);
                status.FullAtUtc = next;
                summary = "Collected the full offline reward (" + Describe(info) + ", marked max).";
                done = true;
            }
            else if (info.CollectionTime.Value < threshold - TimeSpan.FromMinutes(1))
            {
                TimeSpan t = info.CollectionTime.Value;
                status.CollectionMinutes = t.TotalMinutes;
                next = now + (threshold - t) + TimeSpan.FromMinutes(1);
                status.FullAtUtc = next;
                summary = "Not full yet: " + TaskHelpers.Duration(t) + " of " + (cap.HasValue ? "" : "at least ") + TaskHelpers.Duration(threshold) + ". It is collected when full.";
            }
            else
            {
                // At or past the cap: watch whether it stands still.
                TimeSpan t = info.CollectionTime.Value;
                status.CollectionMinutes = t.TotalMinutes;
                ctx.Info("offline reward at " + TaskHelpers.Duration(t) + ": watching it for " + (int)FullCheckWait.TotalSeconds + " s to see whether it is full");
                if (!Wait(ctx, FullCheckWait))
                {
                    Publish(ctx, status);
                    TaskHelpers.GoHome(ctx, Id);
                    return TaskHelpers.Cancelled();
                }
                DateTime later = TaskHelpers.Now(ctx);
                OfflineRewardInfo again = TaskHelpers.ReadUntil(ctx, read, r => readable(r) && r.Collect == CollectState.Collectable, out frame);
                if (again == null || again.Collect != CollectState.Collectable || !again.CollectionTime.HasValue)
                {
                    summary = "The offline reward could not be read a second time, so it was not collected (only when full).";
                    next = later + FullRecheck;
                }
                else if (again.CollectionTime.Value > t || Grew(info.Hammers, again.Hammers) || Grew(info.Crowns, again.Crowns))
                {
                    // Still counting: not full. A learned cap it has passed is out of date (research raised it).
                    if (cap.HasValue && t.TotalMinutes >= cap.Value) status.CapMinutes = null;
                    status.CollectionMinutes = again.CollectionTime.Value.TotalMinutes;
                    status.FullAtUtc = null;
                    next = later + FullRecheck;
                    summary = "Not full yet: still counting at " + TaskHelpers.Duration(again.CollectionTime.Value) + ". It is collected when full.";
                }
                else if (again.CollectionTime.Value < t)
                {
                    summary = "The collection time read differently twice (" + TaskHelpers.Duration(t) + ", then " + TaskHelpers.Duration(again.CollectionTime.Value) + "), so the offline reward was not collected.";
                    next = later + FullRecheck;
                }
                else
                {
                    // Full: the time stood still. Collect it and learn the cap.
                    InputResult tap;
                    TaskOutcome stop = TaskHelpers.TapOrStop(ctx, Id, Catalog.OfflineReward.Collect, ScreenId.OfflineReward, "Collect", out tap);
                    if (stop != null)
                    {
                        Publish(ctx, status);
                        TaskHelpers.GoHome(ctx, Id);
                        return stop;
                    }
                    TaskHelpers.WaitFor(ctx, 1.5, ScreenId.OfflineReward);
                    status.CapMinutes = t.TotalMinutes;
                    status.CollectionMinutes = 0;
                    status.CollectedUtc = later;
                    status.CollectedFull = true;
                    next = later + Threshold(status.CapMinutes) + TimeSpan.FromMinutes(1);
                    status.FullAtUtc = next;
                    summary = "Collected the full offline reward (" + Describe(again) + ").";
                    done = true;
                }
            }

            Publish(ctx, status);
            // Close it with the verified X, without collecting.
            NavResult back = TaskHelpers.GoTo(ctx, Id, ScreenId.Home, false);
            if (!back.Arrived) return TaskHelpers.NavFailure(ctx, back, "the home screen");
            return done ? TaskOutcome.Done(summary, next) : TaskOutcome.Nothing(summary, next);
        }

        /// <summary>The collection time from which the popup may be full: the learned cap, never less than the base cap.</summary>
        static TimeSpan Threshold(double? capMinutes)
        {
            return capMinutes.HasValue && capMinutes.Value > BaseCap.TotalMinutes ? TimeSpan.FromMinutes(capMinutes.Value) : BaseCap;
        }

        static bool Grew(double? before, double? after) { return before.HasValue && after.HasValue && after.Value > before.Value; }

        static void Publish(TaskContext ctx, OfflineRewardStatus status) { if (ctx.Knowledge != null) ctx.Knowledge.OfflineReward = status; }

        /// <summary>Waits in short steps so Stop and pause still answer quickly. False when the run was stopped.</summary>
        static bool Wait(TaskContext ctx, TimeSpan total)
        {
            int left = (int)total.TotalMilliseconds;
            while (left > 0)
            {
                if (!ctx.Continue) return false;
                int step = Math.Min(left, 2000);
                TaskHelpers.Pause(ctx, step);
                left -= step;
            }
            return ctx.Continue;
        }

        static string Describe(OfflineRewardInfo info)
        {
            if (info == null) return "amounts not read";
            var parts = new List<string>();
            if (info.Crowns.HasValue) parts.Add(Short(info.Crowns.Value) + " crowns");
            if (info.Hammers.HasValue) parts.Add(Short(info.Hammers.Value) + " hammers");
            string what = parts.Count > 0 ? string.Join(" and ", parts) : "amounts not read";
            if (info.CollectionTime.HasValue) what += " after " + TaskHelpers.Duration(info.CollectionTime.Value);
            return what;
        }

        static string Short(double v)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (v >= 1e9) return (v / 1e9).ToString("0.##", inv) + "b";
            if (v >= 1e6) return (v / 1e6).ToString("0.##", inv) + "m";
            if (v >= 1e3) return (v / 1e3).ToString("0.##", inv) + "k";
            return v.ToString("0.##", inv);
        }
    }
}
