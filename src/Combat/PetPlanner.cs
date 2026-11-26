using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    /// <summary>
    /// Picks the best three pets (the owner, 2026-11-19) from a <see cref="PetInventory"/> for the player's <see cref="GoalOptions"/> and the combat model.
    /// <para>
    /// The own stat card already holds the equipped pets: their substats are inside its stat lines and their flat damage and health inside its totals. A set
    /// is valued as a change from the equipped set: its substats minus the equipped ones go through <see cref="CardMath.Hypothetical"/> (the multiplier
    /// chain, the weapon kind's pool, a Tira-style fairy), and its flat values change the base of the totals. The base is estimated from the card
    /// (Total Damage / ((1 + Damage%) x (1 + Ranged or Melee Damage%)), Total Health / (1 + Health%)); tech-tree percentages the card does not list
    /// make that base a little too large, so flat values count a little less than they really do (the plan says so).
    /// </para>
    /// <para>
    /// Score = goal points (<see cref="GoalScore"/>) + <see cref="GoalOptions.StrengthWeight"/> x <see cref="GoalScore.StrengthPoints"/> (about one point per percent of combined strength, capped at doubling).
    /// Every set of three is tried (identical pets count once per copy, at most three copies); with more than
    /// <see cref="MaxCandidates"/> different pets, the ones that score best on their own, the best few for each goal and the equipped ones are kept.
    /// </para>
    /// </summary>
    public static class PetPlanner
    {
        /// <summary>A set must beat the equipped one by this many points to be recommended as a change.</summary>
        public const double MinImprovement = 0.5;
        /// <summary>Pets tried in the full search (C(40, 3) = 9880 sets).</summary>
        public const int MaxCandidates = 40;
        public const int SetSize = 3;

        /// <summary>
        /// The best single mount (0.5.0, the owner 2026-11-25: "a mount finder ... that will find the best mount for my current build"). A mount's popup shows
        /// the same flat damage, flat health and two substats as a pet's, so it is valued exactly as a pet is: <see cref="Plan"/> with one slot.
        /// </summary>
        public static PetPlan PlanMount(StatCard card, PetInventory mounts, GoalOptions goals, DateTime nowUtc)
        {
            return Plan(card, mounts, goals, nowUtc, PlanKind.Mount);
        }

        public static PetPlan Plan(StatCard card, PetInventory inventory, GoalOptions goals, DateTime nowUtc, PlanKind kind = null)
        {
            kind = kind ?? PlanKind.Pets;
            int setSize = kind.Slots;
            goals = goals ?? new GoalOptions();
            var plan = new PetPlan { ComputedUtc = nowUtc, GoalsUsed = (goals.Goals ?? new List<StatGoal>()).Select(g => g.Clone()).ToList() };
            List<PetCard> pets = (inventory == null || inventory.Pets == null ? new List<PetCard>() : inventory.Pets.Where(p => p != null).ToList());
            if (pets.Count == 0) { plan.Summary = "No " + kind.Many + " were read, so there is nothing to choose from."; return plan; }
            if (card == null || !(card.TotalDamage > 0) || !(card.TotalHealth > 0))
            {
                plan.Summary = "Your stats (My stats) are needed to value the " + kind.Many + "; they have not been read yet.";
                return plan;
            }

            var model = new Model(card, pets.Where(p => p.Equipped).Take(setSize).ToList(), goals, plan.Warnings, kind);
            if (pets.Count(p => p.Equipped) > setSize)
                plan.Warnings.Add(setSize == 1 ? "More than one mount was read as equipped; only the first was counted as equipped."
                    : "More than three pets were read as equipped; only the first three were counted as equipped.");
            if (kind == PlanKind.Pets && card.Pets > 0 && card.Pets != model.Equipped.Count)
                plan.Warnings.Add("Your stat card counts " + card.Pets + " equipped pet" + (card.Pets == 1 ? "" : "s") + " but the scan found " + model.Equipped.Count + "; the card may be out of date.");
            if (inventory != null && !inventory.Complete) plan.Warnings.Add("The scan did not reach every " + kind.One + (string.IsNullOrEmpty(inventory.Note) ? "" : " (" + inventory.Note + ")") + "; the plan only knows the " + kind.Many + " that were read.");

            List<PetCard> candidates = Candidates(pets, model, setSize);
            int size = Math.Min(setSize, candidates.Count);
            var scored = new List<Tuple<PetCard[], PetPlanOption>>();
            foreach (PetCard[] set in Sets(candidates, size))
                scored.Add(Tuple.Create(set, model.Evaluate(set)));

            PetPlanOption current = model.Evaluate(model.Equipped.ToArray());
            string currentKey = Key(model.Equipped);
            var ordered = scored.OrderByDescending(t => Math.Round(t.Item2.Score, 6))
                .ThenByDescending(t => t.Item1.Count(p => p.Equipped))
                .ThenBy(t => t.Item1.Sum(p => p.Index)).ToList();
            if (ordered.Count == 0) { plan.Summary = "No " + kind.Choice + " of " + kind.Many + " could be valued."; return plan; }

            PetPlanOption best = ordered[0].Item2;
            string bestKey = Key(ordered[0].Item1);
            // The same pets (by what they show) as the equipped set, or a set that is not clearly better, keeps what is equipped.
            if (bestKey == currentKey || best.Score - current.Score < MinImprovement)
            {
                plan.AlreadyBest = true;
                if (model.Equipped.Count == size) { best = current; bestKey = currentKey; }
            }
            plan.Best = best;
            plan.Current = current;
            var keys = new HashSet<string> { bestKey };
            foreach (var t in ordered)
            {
                if (plan.Alternatives.Count >= 3) break;
                if (keys.Add(Key(t.Item1))) plan.Alternatives.Add(t.Item2);
            }
            Explain(plan, model, kind);
            return plan;
        }

        /// <summary>
        /// The pets worth trying: at most one copy per slot of identical pets, and at most <see cref="MaxCandidates"/> in all. A single slot (a mount)
        /// tries every one: that is only one evaluation each.
        /// </summary>
        static List<PetCard> Candidates(List<PetCard> pets, Model model, int setSize)
        {
            var list = new List<PetCard>();
            foreach (var group in pets.OrderByDescending(p => p.Equipped).ThenBy(p => p.Index).GroupBy(p => p.Signature()))
                list.AddRange(group.Take(setSize));
            if (list.Count <= MaxCandidates || setSize == 1) return list;

            var keep = new List<PetCard>(list.Where(p => p.Equipped));
            Action<IEnumerable<PetCard>> add = more => { foreach (PetCard p in more) if (!keep.Contains(p) && keep.Count < MaxCandidates + 12) keep.Add(p); };
            foreach (StatGoal g in model.Goals) add(list.OrderByDescending(p => Math.Abs(p.Stat(g.Stat))).Take(3));
            add(list.OrderByDescending(p => p.Damage).Take(2));
            add(list.OrderByDescending(p => p.Health).Take(2));
            var alone = list.Where(p => !keep.Contains(p)).Select(p => Tuple.Create(p, model.Evaluate(new[] { p }).Score)).OrderByDescending(t => t.Item2);
            foreach (var t in alone) { if (keep.Count >= MaxCandidates) break; keep.Add(t.Item1); }
            return keep.OrderBy(p => p.Index).ToList();
        }

        static IEnumerable<PetCard[]> Sets(List<PetCard> c, int size)
        {
            int n = c.Count;
            if (size <= 0) yield break;
            if (size == 1) { for (int i = 0; i < n; i++) yield return new[] { c[i] }; yield break; }
            if (size == 2) { for (int i = 0; i < n; i++) for (int j = i + 1; j < n; j++) yield return new[] { c[i], c[j] }; yield break; }
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    for (int k = j + 1; k < n; k++)
                        yield return new[] { c[i], c[j], c[k] };
        }

        /// <summary>The multiset of signatures: two sets with the same key are the same pets as far as any number can tell.</summary>
        static string Key(IEnumerable<PetCard> set) { return string.Join(" + ", set.Select(p => p.Signature()).OrderBy(s => s, StringComparer.Ordinal)); }

        static void Explain(PetPlan plan, Model model, PlanKind kind)
        {
            var inv = CultureInfo.InvariantCulture;
            PetPlanOption b = plan.Best, c = plan.Current;
            if (b == null) return;
            if (plan.AlreadyBest)
                plan.Summary = model.Equipped.Count == kind.Slots
                    ? (kind.Slots == 1 ? "The mount you have equipped is already the best one" : "The pets you have equipped are already the best set")
                        + (model.Goals.Count > 0 ? " for your goals" : "") + "."
                    : "Equip " + string.Join(", ", b.Pets.Select(Name)) + (kind.Slots == 1 ? " (no mount is equipped now)." : " (fill the empty pet slots).");
            else
                plan.Summary = "Equip " + string.Join(", ", b.Pets.Select(Name)) + ": "
                    + (model.Goals.Count > 0 ? "goals " + Signed(b.GoalPoints - c.GoalPoints, "0.#") + " points, " : "")
                    + "strength " + Signed(b.StrengthPercent, "0.#") + "% (damage " + Signed(b.DpsPercent, "0.#") + "%, survival " + Signed(b.SurvivabilityPercent, "0.#") + "%).";

            foreach (GoalProgress g in b.Goals)
            {
                string line = g.Stat + ": " + g.Before.ToString("0.##", inv) + "% now, " + g.After.ToString("0.##", inv) + "% with this " + kind.Choice + " (goal " + g.Target.ToString("0.##", inv) + "%"
                    + (g.After >= g.Target ? ", reached" : "") + ").";
                plan.Reasons.Add(line);
            }
            plan.Reasons.Add("Strength " + Signed(b.StrengthPercent, "0.##") + "% against the " + kind.Worn + " (damage per second " + Signed(b.DpsPercent, "0.##") + "%, survival " + Signed(b.SurvivabilityPercent, "0.##") + "%).");
            if (model.Goals.Count == 0) plan.Reasons.Add("No goals are set, so the " + kind.Choice + " was chosen for strength alone.");
        }

        static string KindWord(WeaponKind k) { return k.ToString().ToLowerInvariant(); }

        static string Name(string described) { int colon = described.IndexOf(':'); return colon > 0 ? described.Substring(0, colon) : described; }

        static string Signed(double v, string format) { return (v >= 0 ? "+" : "-") + Math.Abs(v).ToString(format, CultureInfo.InvariantCulture); }

        /// <summary>The fixed part of every evaluation: the card, the equipped set, the estimated base and the reference model.</summary>
        sealed class Model
        {
            public readonly StatCard Card;
            public readonly List<PetCard> Equipped;
            public readonly List<StatGoal> Goals;
            readonly double step, strengthWeight, baseDamage, baseHealth, equippedDamage, equippedHealth;
            readonly Dictionary<string, double> equippedStats = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            readonly FightAssumptions assumptions = new FightAssumptions();
            readonly ReferenceModel reference;
            readonly CardAnalysis before;

            public Model(StatCard card, List<PetCard> equipped, GoalOptions goals, List<string> warnings, PlanKind plan)
            {
                Card = card.Clone();
                WeaponKind read = FighterBuilder.InferWeapon(Card);
                WeaponKind? chosen = goals.ChosenWeapon();
                WeaponKind kind = chosen ?? read;
                if (kind == WeaponKind.Unknown)
                {
                    kind = WeaponKind.Ranged;
                    warnings.Add("Your weapon kind is not known; it is taken as ranged, so Melee Damage on a " + plan.One + " counts for nothing (Settings, Stat goals, My build sets it).");
                }
                else if (chosen.HasValue && read != WeaponKind.Unknown && read != chosen.Value)
                    warnings.Add("Settings say you play " + KindWord(chosen.Value) + " but your stat card shows a " + KindWord(read) + " weapon; the pick is worked out for " + KindWord(chosen.Value) + ".");
                Card.Weapon = kind;
                Equipped = equipped;
                Goals = (goals.Goals ?? new List<StatGoal>()).Where(g => g != null && g.Target > 0 && !string.IsNullOrEmpty(g.Stat)).ToList();
                step = goals.Step;
                strengthWeight = goals.StrengthWeight;
                foreach (PetCard p in equipped)
                    foreach (var kv in p.Stats ?? new Dictionary<string, double>())
                    {
                        double v; equippedStats.TryGetValue(kv.Key, out v); equippedStats[kv.Key] = v + kv.Value;
                    }
                foreach (var kv in equippedStats)
                {
                    double have = Card.Stat(kv.Key);
                    if (Math.Abs(have) + 0.05 < Math.Abs(kv.Value))
                        warnings.Add("Your stat card shows less " + kv.Key + " (" + have.ToString("0.##", CultureInfo.InvariantCulture) + "%) than the " + plan.Worn + (plan.Slots == 1 ? " gives (" : " give (") + kv.Value.ToString("0.##", CultureInfo.InvariantCulture) + "%); the card is probably out of date.");
                }
                equippedDamage = equipped.Sum(p => p.Damage);
                equippedHealth = equipped.Sum(p => p.Health);
                double kindPool = kind == WeaponKind.Melee ? Card.Stat("Melee Damage") : Card.Stat("Ranged Damage");
                baseDamage = Card.TotalDamage / ((1 + Card.Stat("Damage") / 100.0) * (1 + kindPool / 100.0));
                baseHealth = Card.TotalHealth / (1 + Card.Stat("Health") / 100.0);
                if (baseDamage <= equippedDamage || baseHealth <= equippedHealth)
                    warnings.Add("The " + plan.Worn + (plan.Slots == 1 ? "'s" : "'") + " damage or health is larger than the base worked out from your stat card; the card is probably out of date.");
                warnings.Add(plan.Title + " damage and health are weighed against a base estimated from your stat card (tech-tree bonuses it does not list make flat values count a little less than they really do).");
                reference = ReferenceModel.For(Card);
                before = CardAnalysis.Analyze(Card, assumptions, reference);
            }

            public PetPlanOption Evaluate(PetCard[] set)
            {
                var deltas = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in equippedStats) deltas[kv.Key] = -kv.Value;
                double dmg = 0, hp = 0;
                foreach (PetCard p in set)
                {
                    dmg += p.Damage; hp += p.Health;
                    foreach (var kv in p.Stats ?? new Dictionary<string, double>())
                    {
                        double v; deltas.TryGetValue(kv.Key, out v); deltas[kv.Key] = v + kv.Value;
                    }
                }
                var o = new CardMath.Options
                {
                    DamageBaseRatio = baseDamage > 0 ? Math.Max(0.01, (baseDamage - equippedDamage + dmg) / baseDamage) : 1,
                    HealthBaseRatio = baseHealth > 0 ? Math.Max(0.01, (baseHealth - equippedHealth + hp) / baseHealth) : 1
                };
                StatCard h = CardMath.Hypothetical(Card, deltas, o, null);
                CardAnalysis after = CardAnalysis.Analyze(h, assumptions, reference);
                double dps = CardAnalysis.PercentChange(before.Dps, after.Dps), surv = CardAnalysis.PercentChange(before.SecondsToDie, after.SecondsToDie);
                Func<string, double> now = s => Card.Stat(s);
                Func<string, double> with = s => { double d; return Card.Stat(s) + (deltas.TryGetValue(s, out d) ? d : 0); };
                List<GoalProgress> progress = GoalScore.Progress(Goals, step, now, with);
                double points = progress.Sum(g => g.PointsAfter);
                double strength = GoalScore.Strength(dps, surv);
                var option = new PetPlanOption
                {
                    GoalPoints = points, StrengthPercent = strength, DpsPercent = dps, SurvivabilityPercent = surv,
                    Score = points + strengthWeight * GoalScore.StrengthPoints(dps, surv), Goals = progress
                };
                foreach (PetCard p in set) { option.Indexes.Add(p.Index); option.Pets.Add(p.Describe()); }
                return option;
            }
        }
    }

    /// <summary>What a plan picks: three pets, or one mount. Only the slot count and the words differ; the valuation is the same.</summary>
    public sealed class PlanKind
    {
        public static readonly PlanKind Pets = new PlanKind(PetPlanner.SetSize, "pet", "pets", "Pet", "pets equipped now", "set");
        public static readonly PlanKind Mount = new PlanKind(1, "mount", "mounts", "Mount", "mount equipped now", "mount");

        PlanKind(int slots, string one, string many, string title, string worn, string choice)
        {
            Slots = slots; One = one; Many = many; Title = title; Worn = worn; Choice = choice;
        }

        public int Slots { get; private set; }
        public string One { get; private set; }
        public string Many { get; private set; }
        public string Title { get; private set; }
        /// <summary>"pets equipped now" / "mount equipped now".</summary>
        public string Worn { get; private set; }
        /// <summary>"set" / "mount": what "with this ..." refers to.</summary>
        public string Choice { get; private set; }
    }
}
