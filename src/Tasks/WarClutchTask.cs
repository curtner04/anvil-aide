using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// One kind of quick war action the clutch can do (<see cref="ClutchKinds"/>): how many the stock allows, and doing them. Every tap goes through
    /// <see cref="SafeInput"/> under the actor's own guard.
    /// </summary>
    public interface IClutchActor
    {
        string Kind { get; }
        /// <summary>How many can be done now; -1 when it could not be told (then none are counted). <paramref name="note"/> says why, or what was read.</summary>
        int Stock(TaskContext ctx, out string note);
        /// <summary>Does up to <paramref name="count"/>; returns how many were done. <paramref name="note"/> says what happened or why it stopped.</summary>
        int Do(TaskContext ctx, int count, out string note);
    }

    /// <summary>
    /// The war clutch (0.6.8, the owner 2026-12-02; see <see cref="WarClutchOptions"/>). It is due <see cref="WarClutchOptions.MinutesBefore"/> minutes before a
    /// war day ends (from the clan war reading's calendar, <see cref="WarClutchPlan.NextCheck"/>). Then it reads the War tab's header and today's actions
    /// (<see cref="ClanWarTask.Quick"/>), asks each switched-on actor what its stock allows, and lets <see cref="WarClutchPlan.Decide"/> say whether that
    /// beats the gap with the margin. Only then are the steps done, and the War tab is read once more to report the score.
    /// </summary>
    public sealed class WarClutchTask : CoreTask
    {
        /// <summary>How soon a failed read inside the window is tried again.</summary>
        public static readonly TimeSpan Retry = TimeSpan.FromMinutes(2);

        public override string Id { get { return TaskIds.WarClutch; } }

        public override bool IsEnabled(AutomationSettings s)
        {
            return s != null && s.WarClutch != null && s.WarClutch.Enabled && Kinds(s).Count > 0;
        }

        /// <summary>The kinds the settings allow. Merges need the category's "Lock ... with a top roll" (the owner: merging may use anything unlocked).</summary>
        public static List<string> Kinds(AutomationSettings s)
        {
            var k = new List<string>();
            if (s == null) return k;
            if (s.Mounts != null && s.Mounts.WarClutchSummon) k.Add(ClutchKinds.MountSummon);
            if (s.Mounts != null && s.Mounts.WarClutchMerge && s.Mounts.AutoLock) k.Add(ClutchKinds.MountMerge);
            if (s.Pets != null && s.Pets.WarClutchMerge && s.Pets.AutoLock) k.Add(ClutchKinds.PetMerge);
            if (s.WarClutch != null && s.WarClutch.SkillSummon) k.Add(ClutchKinds.SkillSummon);
            if (s.WarClutch != null && s.WarClutch.SkillUpgrade) k.Add(ClutchKinds.SkillUpgrade);
            return k;
        }

        /// <summary>Reads the war page (header and today's actions). A seam for the tests.</summary>
        internal Func<TaskContext, TaskOutcome> ReadWar = ctx => new ClanWarTask { Quick = true }.Run(ctx);

        /// <summary>The actors by kind. A kind without an actor has no stock (it is named in the decision as not known).</summary>
        internal Dictionary<string, IClutchActor> Actors = ClutchActors.All().ToDictionary(a => a.Kind);

        protected override TaskOutcome Execute(TaskContext ctx)
        {
            DateTime now = TaskHelpers.Now(ctx);
            WarClutchOptions opt = ctx.Settings.WarClutch;
            List<string> kinds = Kinds(ctx.Settings);
            ClanWarSnapshot war = ctx.Knowledge.ClanWar;
            if (war == null || !war.InWar || war.Ended)
                return TaskOutcome.Nothing("No running war in the clan war reading: the War clutch needs Clan war on to know when a war day ends.", now.AddHours(3));
            DateTime? at = WarClutchPlan.NextCheck(war, now, opt.MinutesBefore, kinds);
            if (at == null)
                return TaskOutcome.Nothing("No war day left this week scores the quick actions you allowed.", war.NextWarUtc.HasValue && war.NextWarUtc.Value > now ? war.NextWarUtc.Value.AddMinutes(30) : now.AddHours(12));
            if (!ctx.Forced && at.Value > now)
                return TaskOutcome.Nothing("Next look " + opt.MinutesBefore + " minutes before the war day ends.", at.Value);

            // ---- the war as it is now
            TaskOutcome read = ReadWar(ctx);
            war = ctx.Knowledge.ClanWar;
            if (read == null || !read.Ok || war == null || war.ReadUtc < now || !war.InWar || war.Ended)
            {
                string why = read == null ? "no result" : read.Summary;
                return Again(ctx, war, now, opt, kinds, TaskOutcome.Fail("War clutch: the War tab could not be read (" + why + ")."));
            }
            if (war.DayEndsUtc.HasValue && war.DayEndsUtc.Value - now > TimeSpan.FromMinutes(opt.MinutesBefore + 2) && !ctx.Forced)
                return TaskOutcome.Nothing("Day " + war.Day + " has " + TaskHelpers.Duration(war.DayEndsUtc.Value - now) + " left: too early for the clutch.", war.DayEndsUtc.Value.AddMinutes(-opt.MinutesBefore));

            Dictionary<string, long> offered = WarClutchPlan.Offered(war.TodayActions, kinds);
            long ours = (long)Math.Round(war.Ours.Score), theirs = (long)Math.Round(war.Theirs.Score);
            if (!Wants(ours, theirs, opt) || offered.Count == 0)
            {
                string lead = theirs <= ours ? "we lead " + Num(ours) + " to " + Num(theirs) : "behind by " + Num(theirs - ours) + ", but today scores none of the quick actions you allowed";
                return Finish(war, now, opt, kinds, TaskOutcome.Nothing("Day " + war.Day + ": " + lead + "."));
            }

            // 0.6.14: the rival keeps scoring, so after a pass that still leaves us behind or under the cushion, another one while time and stock last
            ClanWarSnapshot first = war;
            string start = theirs > ours ? "behind by " + Num(theirs - ours) : "ahead by " + Num(ours - theirs);
            var done = new List<string>();
            string after = "";
            for (int pass = 1; pass <= MaxPasses; pass++)
            {
                var stock = new Dictionary<string, int>();
                var notes = new List<string>();
                foreach (string kind in offered.Keys)
                {
                    IClutchActor actor;
                    if (!Actors.TryGetValue(kind, out actor) || actor == null) continue;
                    string note;
                    int n = actor.Stock(ctx, out note);
                    stock[kind] = n;
                    if (!string.IsNullOrEmpty(note)) notes.Add(note);
                    if (!ctx.Continue) return done.Count > 0 ? Finish(first, now, opt, kinds, Summary(first, start, done, after)) : TaskHelpers.Cancelled();
                }
                ClutchDecision d = WarClutchPlan.Decide(ours, theirs, offered, stock, opt.MarginPercent, opt.SecureLeadPercent);
                ctx.Info("War clutch, day " + war.Day + (pass > 1 ? ", pass " + pass : "") + ": " + d.Reason + (notes.Count > 0 ? " (" + string.Join("; ", notes) + ")" : ""));
                if (!d.Act)
                {
                    if (pass == 1) return Finish(first, now, opt, kinds, TaskOutcome.Done("Day " + war.Day + ": " + d.Reason));
                    break;
                }
                if (opt.ReportOnly)
                    return Finish(first, now, opt, kinds, TaskOutcome.NeedsOwner("War clutch (report only), day " + war.Day + ": " + d.Reason));

                int did = 0;
                bool over = false;
                foreach (ClutchStep step in d.Steps.Where(x => x.Use > 0))
                {
                    if (!ctx.Continue) break;
                    if (war.DayEndsUtc.HasValue && TaskHelpers.Now(ctx) > war.DayEndsUtc.Value - WarClutchPlan.LastStart) { done.Add("the day was over before " + ClutchKinds.Describe(step.Kind, step.Use)); over = true; break; }
                    string note;
                    int n = Actors[step.Kind].Do(ctx, step.Use, out note);
                    did += n;
                    done.Add(ClutchKinds.Describe(step.Kind, n) + (n < step.Use ? " of " + step.Use + (string.IsNullOrEmpty(note) ? "" : " (" + note + ")") : ""));
                }
                TaskHelpers.GoHome(ctx, Id);
                TaskOutcome again = ReadWar(ctx);
                ClanWarSnapshot w2 = ctx.Knowledge.ClanWar;
                if (again == null || !again.Ok || w2 == null || !w2.InWar || w2.Ended || w2.Day != first.Day) break;
                after = " Now " + Num(w2.Ours.Score) + " to " + Num(w2.Theirs.Score) + ".";
                war = w2;
                ours = (long)Math.Round(w2.Ours.Score); theirs = (long)Math.Round(w2.Theirs.Score);
                if (w2.TodayActions != null && w2.TodayActions.Count > 0) offered = WarClutchPlan.Offered(w2.TodayActions, kinds);
                bool timeLeft = !w2.DayEndsUtc.HasValue || w2.DayEndsUtc.Value - TaskHelpers.Now(ctx) > WarClutchPlan.LastStart;
                if (over || did == 0 || !ctx.Continue || !timeLeft || !Wants(ours, theirs, opt) || offered.Count == 0) break;
            }
            return Finish(first, now, opt, kinds, Summary(first, start, done, after));
        }

        /// <summary>How many times one look at the war may act and read the score again (0.6.14).</summary>
        public const int MaxPasses = 3;

        /// <summary>Whether the score calls for the clutch: behind, or ahead by less than the cushion.</summary>
        static bool Wants(long ours, long theirs, WarClutchOptions opt)
        {
            return theirs > ours || (opt.SecureLeadPercent > 0 && WarClutchPlan.UnderCushion(ours, theirs, opt.SecureLeadPercent));
        }

        static TaskOutcome Summary(ClanWarSnapshot war, string start, List<string> done, string after)
        {
            return TaskOutcome.Done("Day " + war.Day + ": " + start + "; did " + (done.Count == 0 ? "nothing" : string.Join(", ", done)) + "." + after);
        }

        /// <summary>The outcome, due again at the next day's window.</summary>
        static TaskOutcome Finish(ClanWarSnapshot war, DateTime now, WarClutchOptions opt, List<string> kinds, TaskOutcome o)
        {
            DateTime after = war.DayEndsUtc.HasValue && war.DayEndsUtc.Value > now ? war.DayEndsUtc.Value : now;
            DateTime? next = WarClutchPlan.NextCheck(war, after.AddMinutes(1), opt.MinutesBefore, kinds);
            o.NextDueUtc = next ?? now.AddHours(12);
            return o;
        }

        /// <summary>A failed read: tried again in <see cref="Retry"/> while the window lasts.</summary>
        static TaskOutcome Again(TaskContext ctx, ClanWarSnapshot war, DateTime now, WarClutchOptions opt, List<string> kinds, TaskOutcome o)
        {
            if (war != null && war.DayEndsUtc.HasValue && now + Retry < war.DayEndsUtc.Value - WarClutchPlan.LastStart) o.NextDueUtc = now + Retry;
            else if (war != null) return Finish(war, now, opt, kinds, o);
            return o;
        }

        static string Num(double v) { return ((long)Math.Round(v)).ToString("N0", System.Globalization.CultureInfo.InvariantCulture); }
    }

    /// <summary>
    /// The actors the clutch has (from the live captures of 2026-12-02 and 2026-12-02, research\live-w49\clutch, clutch2 and clutch3): mount and skill
    /// summons, pet and mount merges (0.6.9: mounts) and skill upgrades (0.6.9).
    /// </summary>
    public static class ClutchActors
    {
        public static IEnumerable<IClutchActor> All()
        {
            yield return new MountSummonActor();
            yield return new MountMergeActor();
            yield return new PetMergeActor();
            yield return new SkillSummonActor();
            yield return new SkillUpgradeActor();
        }
    }
}
