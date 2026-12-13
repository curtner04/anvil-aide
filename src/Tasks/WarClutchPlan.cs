using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Core;

namespace AnvilAide.Tasks
{
    /// <summary>The quick war actions the war clutch can do (the owner, 2026-12-02: "summoning/merging mounts/pets/skill").</summary>
    public static class ClutchKinds
    {
        public const string MountSummon = "mountSummon", MountMerge = "mountMerge", PetMerge = "petMerge", SkillSummon = "skillSummon", SkillUpgrade = "skillUpgrade";

        /// <summary>
        /// The order used when two kinds score the same per action: what costs nothing first (unlocked pets and mounts that would only sit there, skill levels
        /// the tickets already pay for), then what spends a currency (mount keys, skill tickets).
        /// </summary>
        public static readonly string[] Preference = { PetMerge, MountMerge, SkillUpgrade, MountSummon, SkillSummon };

        public static string Describe(string kind, int count)
        {
            bool one = count == 1;
            switch (kind)
            {
                case MountSummon: return count + " mount summon" + (one ? "" : "s");
                case MountMerge: return count + " mount merge" + (one ? "" : "s");
                case PetMerge: return count + " pet merge" + (one ? "" : "s");
                case SkillSummon: return count + " skill summon" + (one ? "" : "s");
                case SkillUpgrade: return count + " skill upgrade" + (one ? "" : "s");
                default: return count + " " + kind;
            }
        }

        static readonly Regex SummonMount = new Regex(@"\bsummon\b.*\bmount", RegexOptions.IgnoreCase);
        static readonly Regex MergeMount = new Regex(@"\bmerge\b.*\bmount", RegexOptions.IgnoreCase);
        // "Merge Common Pet", and the OCR's "Merge PetlEgg" for the day 3 row (live 2026-11-24)
        static readonly Regex MergePet = new Regex(@"\bmerge\b.*\bpet", RegexOptions.IgnoreCase);
        static readonly Regex SummonSkill = new Regex(@"\bsummon\b.*\bskill", RegexOptions.IgnoreCase);
        static readonly Regex UpgradeSkill = new Regex(@"\bupgrade\b.*\bskill", RegexOptions.IgnoreCase);

        /// <summary>The kind a war objective ("Summon Mount", "Merge Epic Pet", "Upgrade Skill") is about; null for anything that is not a quick action.</summary>
        public static string Of(string objective)
        {
            if (string.IsNullOrWhiteSpace(objective) || ClanWarAction.IsGemAction(objective)) return null;
            if (SummonMount.IsMatch(objective)) return MountSummon;
            if (MergeMount.IsMatch(objective)) return MountMerge;
            if (MergePet.IsMatch(objective)) return PetMerge;
            if (SummonSkill.IsMatch(objective)) return SkillSummon;
            if (UpgradeSkill.IsMatch(objective)) return SkillUpgrade;
            return null;
        }
    }

    /// <summary>One kind of action in a clutch decision: what one is worth, how many the stock allows and how many to do.</summary>
    public sealed class ClutchStep
    {
        public string Kind;
        /// <summary>Points for one action (the lowest of the day's rows for this kind: a summon's rarity is not known before it happens).</summary>
        public long PointsEach;
        /// <summary>How many the stock allows; -1 when it is not known (then none are counted).</summary>
        public int Available;
        public int Use;
        public long Points { get { return PointsEach * Use; } }
        public override string ToString() { return ClutchKinds.Describe(Kind, Use) + " (+" + Points + ")"; }
    }

    /// <summary>What the war clutch decided, and why.</summary>
    public sealed class ClutchDecision
    {
        /// <summary>Do the <see cref="Steps"/> (they win the day with the margin to spare).</summary>
        public bool Act;
        public string Reason = "";
        public long Ours, Theirs;
        /// <summary>Their score less ours (negative when we lead).</summary>
        public long Gap;
        /// <summary>What has to be scored: the gap, one point to pass them, and the margin.</summary>
        public long Needed;
        /// <summary>What everything in stock is worth today.</summary>
        public long Possible;
        /// <summary>Every kind the day scores that is switched on, with what to do of each (Use 0 for those not needed).</summary>
        public List<ClutchStep> Steps = new List<ClutchStep>();
        public long Planned { get { return Steps.Sum(s => s.Points); } }
        public string StepsText() { var d = Steps.Where(s => s.Use > 0).Select(s => s.ToString()).ToList(); return d.Count == 0 ? "nothing" : string.Join(", ", d); }
    }

    /// <summary>
    /// The arithmetic of the war clutch (see <see cref="WarClutchOptions"/>). No input, no screen: <see cref="WarClutchTask"/> asks, tests check.
    /// </summary>
    public static class WarClutchPlan
    {
        /// <summary>The last moment before the day ends that the clutch still starts something: a summon or a merge takes a few seconds, the walk there longer.</summary>
        public static readonly TimeSpan LastStart = TimeSpan.FromMinutes(1);

        /// <summary>
        /// The quick actions <paramref name="objectives"/> score that <paramref name="enabled"/> allows, each with its points (the lowest row of the kind).
        /// </summary>
        public static Dictionary<string, long> Offered(IEnumerable<ClanWarAction> objectives, ICollection<string> enabled)
        {
            var points = new Dictionary<string, long>();
            if (objectives == null) return points;
            foreach (ClanWarAction a in objectives)
            {
                if (a == null || a.Variable || a.Gem || a.Points <= 0) continue;
                string kind = ClutchKinds.Of(a.Name);
                if (kind == null || (enabled != null && !enabled.Contains(kind))) continue;
                long known;
                points[kind] = points.TryGetValue(kind, out known) ? Math.Min(known, a.Points) : a.Points;
            }
            return points;
        }

        /// <summary>
        /// Decides. <paramref name="stock"/> is how many of each kind can be done (a kind that is missing, or -1, is not known and counts as none).
        /// It acts only when the stock can beat <see cref="ClutchDecision.Needed"/>: the gap, one point, and <paramref name="marginPercent"/>% of the gap.
        /// The steps take the kinds worth most per action first (ties by <see cref="ClutchKinds.Preference"/>) and stop as soon as the need is met.
        /// 0.6.14: when we are level or ahead by less than <paramref name="securePercent"/>% of their score (0 is off), the need is that cushion and one
        /// point more, and the steps use whatever is in stock even when it falls short.
        /// </summary>
        public static ClutchDecision Decide(long ours, long theirs, IDictionary<string, long> offered, IDictionary<string, int> stock, double marginPercent, double securePercent = 0)
        {
            var d = new ClutchDecision { Ours = ours, Theirs = theirs, Gap = theirs - ours };
            double secure = double.IsNaN(securePercent) || double.IsInfinity(securePercent) || securePercent < 0 ? 0 : securePercent;
            // 0.6.14: a lead under the cushion is topped up (the owner, 2026-12-04: "we are barely winning, let's secure it")
            bool securing = secure > 0 && ours >= theirs && UnderCushion(ours, theirs, secure);
            string leadText = ours == theirs ? "We are level" : "We lead by " + Num(-d.Gap);
            if (d.Gap < 0 && !securing) { d.Reason = leadText + (secure > 0 ? ": safe." : ": nothing to do."); return d; }
            double margin = double.IsNaN(marginPercent) || marginPercent < 0 ? 0 : marginPercent;
            long target = 0;
            if (securing)
            {
                target = theirs + (long)Math.Ceiling(theirs * secure / 100.0) + 1;
                d.Needed = target - ours;
            }
            else d.Needed = d.Gap + 1 + (long)Math.Ceiling(d.Gap * margin / 100.0);
            string cushion = leadText + ", under the " + Pct(secure) + "% cushion";
            if (offered == null || offered.Count == 0)
            {
                d.Reason = (securing ? cushion : "We are behind by " + Num(d.Gap)) + ", but today scores none of the quick actions the war clutch may do.";
                return d;
            }

            foreach (var kv in offered.OrderByDescending(k => k.Value).ThenBy(k => Rank(k.Key)))
            {
                int have;
                if (stock == null || !stock.TryGetValue(kv.Key, out have)) have = -1;
                d.Steps.Add(new ClutchStep { Kind = kv.Key, PointsEach = kv.Value, Available = have });
            }
            d.Possible = d.Steps.Where(s => s.Available > 0).Sum(s => s.PointsEach * (long)s.Available);
            var unknown = d.Steps.Where(s => s.Available < 0).Select(s => ClutchKinds.Describe(s.Kind, 2).Substring(2)).ToList();
            string unknownNote = unknown.Count == 0 ? "" : " (not counted, the stock is not known: " + string.Join(", ", unknown) + ")";
            if (securing)
            {
                // unlike a losing day, every point helps: what is in stock is used even when it cannot reach the whole cushion
                if (d.Possible <= 0) { d.Reason = cushion + ", but nothing in stock scores today" + unknownNote + "."; return d; }
                Plan(d);
                d.Act = true;
                d.Reason = cushion + "; doing " + d.StepsText() + (d.Planned >= d.Needed ? " to reach " : " toward ") + Num(target) + (d.Planned >= d.Needed ? "" : " (all in stock)") + ".";
                return d;
            }
            if (d.Possible < d.Needed)
            {
                d.Reason = "We are behind by " + Num(d.Gap) + " and need " + Num(d.Needed) + " with the margin; everything in stock is worth " + Num(d.Possible) + unknownNote + ", so nothing is spent.";
                return d;
            }

            Plan(d);
            d.Act = true;
            d.Reason = "We are behind by " + Num(d.Gap) + "; " + d.StepsText() + " score " + Num(d.Planned) + ", " + Num(d.Needed) + " needed with the margin.";
            return d;
        }

        /// <summary>Whether a lead of <paramref name="ours"/> to <paramref name="theirs"/> is under <paramref name="securePercent"/>% of their score.</summary>
        public static bool UnderCushion(long ours, long theirs, double securePercent)
        {
            if (double.IsNaN(securePercent) || securePercent <= 0) return false;
            return ours < theirs + theirs * securePercent / 100.0;
        }

        /// <summary>Takes the steps in order, each up to what is in stock, until <see cref="ClutchDecision.Needed"/> is met.</summary>
        static void Plan(ClutchDecision d)
        {
            long left = d.Needed;
            foreach (ClutchStep s in d.Steps)
            {
                if (left <= 0 || s.Available <= 0) continue;
                long want = (left + s.PointsEach - 1) / s.PointsEach;
                s.Use = (int)Math.Min(s.Available, want);
                left -= s.Points;
            }
        }

        static string Pct(double p) { return p.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture); }

        static int Rank(string kind) { int i = Array.IndexOf(ClutchKinds.Preference, kind); return i < 0 ? 99 : i; }

        /// <summary>
        /// When the clutch should look at the war next: <paramref name="minutesBefore"/> minutes before the end of the next war day (from the reading's
        /// <see cref="ClanWarSnapshot.DayEndsUtc"/>, a day at a time) that scores one of <paramref name="kinds"/> or whose objectives were not read. Null when
        /// there is no running war in the reading. A day whose window has begun and that has more than <see cref="LastStart"/> left is due now.
        /// </summary>
        public static DateTime? NextCheck(ClanWarSnapshot war, DateTime now, int minutesBefore, ICollection<string> kinds)
        {
            if (war == null || !war.InWar || war.Ended || !war.DayEndsUtc.HasValue || war.Day < 1 || war.Day > 6) return null;
            TimeSpan window = TimeSpan.FromMinutes(Math.Max(1, minutesBefore));
            DateTime end = war.DayEndsUtc.Value;
            int day = war.Day;
            // the reading may be days old: walk to the day running now
            while (end - LastStart <= now && day < 6) { end = end.AddDays(1); day++; }
            for (; day <= 6; day++, end = end.AddDays(1))
            {
                if (end - LastStart <= now) continue;
                if (!Scores(war, day, kinds)) continue;
                DateTime at = end - window;
                return at < now ? now : at;
            }
            return null;
        }

        /// <summary>Whether war day <paramref name="day"/> scores one of <paramref name="kinds"/>; a day whose objectives were never read counts (the clutch looks).</summary>
        public static bool Scores(ClanWarSnapshot war, int day, ICollection<string> kinds)
        {
            List<ClanWarAction> list = null;
            if (war.Day == day && war.TodayActions != null && war.TodayActions.Count > 0) list = war.TodayActions;
            else if (war.Days != null)
            {
                ClanWarDay d = war.Days.FirstOrDefault(x => x != null && x.Day == day && x.Actions != null && x.Actions.Count > 0);
                if (d != null) list = d.Actions;
            }
            if (list == null) return true;
            return Offered(list, kinds).Count > 0;
        }

        static string Num(long v) { return v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture); }
    }
}
