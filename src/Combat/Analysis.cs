using System;
using System.Collections.Generic;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    /// <summary>
    /// The fixed yardstick used to compare two versions of one card (an item swap, a stat roll, a fairy): damage per second
    /// against a target with no block and no crit reduction, and time to die against an attacker whose damage is fixed
    /// (so "more health" and "more regen" are measured against the same threat). Not a fight: no PvP multiplier, no approach.
    /// </summary>
    public sealed class ReferenceModel
    {
        /// <summary>Damage per second of the reference attacker, before its critical hits.</summary>
        public double AttackerDps { get; set; }
        /// <summary>The reference attacker crits like a typical mid-game build: 25% chance, x2.2 damage.</summary>
        public double AttackerCritChance { get; set; } = 0.25;
        public double AttackerCritMultiplier { get; set; } = 2.2;
        /// <summary>Seconds the baseline card survives with no block, regen or lifesteal (sets the attacker's strength).</summary>
        public double BaselineSecondsToDie { get; set; } = 10;
        /// <summary>The floor of net incoming damage as a fraction of incoming damage: sustain can nearly, never fully, cancel a hit stream.</summary>
        public double NetDamageFloor { get; set; } = 0.05;

        /// <summary>
        /// A reference attacker sized so that <paramref name="baseline"/> (no sustain, no block) lasts <see cref="BaselineSecondsToDie"/>.
        /// Health counts with the card's own PvP HP multiplier (pets, skills, mount), because that multiplier lifts the health pool
        /// but not regeneration (which scales on base health), so it decides how much regen is worth.
        /// </summary>
        public static ReferenceModel For(StatCard baseline)
        {
            var r = new ReferenceModel();
            double critFactor = 1 + r.AttackerCritChance * (r.AttackerCritMultiplier - 1);
            r.AttackerDps = baseline.TotalHealth * FighterBuilder.HpMultiplier(baseline) / (r.BaselineSecondsToDie * critFactor);
            return r;
        }

        public ReferenceModel Clone() => (ReferenceModel)MemberwiseClone();
    }

    /// <summary>Numbers about one card against the <see cref="ReferenceModel"/>.</summary>
    public sealed class CardAnalysis
    {
        public double HitsPerSecond { get; set; }
        /// <summary>Average damage per weapon hit including critical hits and Lora's every-Nth bonus.</summary>
        public double DamagePerHit { get; set; }
        public double Dps { get; set; }
        /// <summary>Health pool: Total Health x the card's own PvP HP multiplier.</summary>
        public double Health { get; set; }
        /// <summary>Incoming damage per second after block and crit reduction.</summary>
        public double IncomingDps { get; set; }
        /// <summary>Health regeneration plus lifesteal healing per second.</summary>
        public double HealPerSecond { get; set; }
        public double SecondsToDie { get; set; }

        /// <summary>Upper bound of <see cref="SecondsToDie"/> (about 31 years): "effectively never".</summary>
        public const double MaxSecondsToDie = 1e9;

        public static CardAnalysis Analyze(StatCard card, FightAssumptions assumptions, ReferenceModel reference)
        {
            var a = assumptions ?? new FightAssumptions();
            FighterSpec s = FighterBuilder.Build(card, a, true);
            var r = new CardAnalysis();
            r.HitsPerSecond = AttackTiming.HitsPerSecond(s.AttackSpeedMultiplier, s.WindupSeconds, s.DoubleChance);
            double crit = 1 + s.CritChance * (s.CritMultiplier - 1);
            double nth = s.NthInterval >= 1 ? 1 + s.NthExtra / s.NthInterval : 1;
            r.DamagePerHit = s.Damage * crit * nth;
            r.Dps = r.DamagePerHit * r.HitsPerSecond;
            r.Health = s.BaseHealth * s.HpMultiplier;
            double refCrit = 1 + reference.AttackerCritChance * (reference.AttackerCritMultiplier - 1) * (1 - Math.Min(1, Math.Max(0, s.CritReduction)));
            r.IncomingDps = reference.AttackerDps * refCrit * (1 - s.BlockChance);
            r.HealPerSecond = s.Regen * s.BaseHealth + s.LifeSteal * r.Dps;
            double net = Math.Max(r.IncomingDps - r.HealPerSecond, reference.NetDamageFloor * r.IncomingDps);
            // A card nothing can hurt (100% block) would be infinite, which is not valid JSON for the phone and breaks percent changes: cap it.
            r.SecondsToDie = net > 0 ? Math.Min(r.Health / net, MaxSecondsToDie) : MaxSecondsToDie;
            return r;
        }

        public static double PercentChange(double before, double after)
        {
            if (!(before > 0)) return 0;
            return (after / before - 1) * 100.0;
        }
    }

    /// <summary>
    /// Builds a hypothetical version of a card: stat lines added or removed, totals rescaled through the multiplier chain
    /// (documented per call site), the Tira-style fairy bonus recomputed from the new Health.
    /// </summary>
    static class CardMath
    {
        public sealed class Options
        {
            /// <summary>Ratio of base (pre-multiplier) damage after / before: 1 = unchanged.</summary>
            public double DamageBaseRatio = 1;
            public double HealthBaseRatio = 1;
            /// <summary>Percent of Damage / Health from sources the card does not list (tech tree); they share the additive pool.</summary>
            public double TechDamagePool;
            public double TechHealthPool;
            public WeaponKind? NewWeapon;
        }

        public static StatCard Hypothetical(StatCard card, IDictionary<string, double> deltas, Options o, List<string> warnings)
        {
            StatCard h = card.Clone();
            h.Source = "hypothetical";
            h.CapturedUtc = card.CapturedUtc;
            WeaponKind kindBefore = FighterBuilder.InferWeapon(card);
            if (deltas != null)
            {
                foreach (var kv in deltas)
                {
                    double before = h.Stat(kv.Key);
                    double after = before + kv.Value;
                    // A stat cannot go below zero (Skill Cooldown is stored negative: it cannot go above zero).
                    if (before >= 0 && after < 0 || before < 0 && after > 0)
                    {
                        if (Math.Abs(after) > 0.05 && warnings != null) warnings.Add("The card has less " + kv.Key + " (" + Fmt(before) + "%) than the item being removed (" + Fmt(-kv.Value) + "%); the card is probably out of date.");
                        after = 0;
                    }
                    if (after == 0 && !h.Stats.ContainsKey(kv.Key)) continue;
                    h.Stats[kv.Key] = Math.Round(after, 6);
                }
            }
            // A card whose own weapon kind is unknown keeps it unknown: switching only the "after" side would count a Ranged/Melee Damage pool that the "before" side never had.
            if (o.NewWeapon.HasValue && o.NewWeapon.Value != WeaponKind.Unknown && kindBefore != WeaponKind.Unknown) h.Weapon = o.NewWeapon.Value;
            else if (h.Weapon == WeaponKind.Unknown && kindBefore != WeaponKind.Unknown) h.Weapon = kindBefore;
            WeaponKind kindAfter = FighterBuilder.InferWeapon(h);

            // Fairy rule that is a Damage-per-Health style line of the card (Tira): recompute from the new value of the counted stat.
            double fairyBefore = 0, fairyAfter = 0;
            FairyEffect fe = card.Fairy;
            if (fe != null && IsStatRule(fe))
            {
                fairyBefore = fe.BonusFor(Display(card.Stat(fe.PerStat)));
                fairyAfter = fe.BonusFor(Display(h.Stat(fe.PerStat)));
                double delta = fairyAfter - fairyBefore;
                if (Math.Abs(delta) > 1e-9) h.Stats[fe.GainStat] = Math.Max(0, h.Stat(fe.GainStat) + delta);
            }

            double d0 = card.Stat("Damage") + o.TechDamagePool, d1 = h.Stat("Damage") + o.TechDamagePool;
            double hp0 = card.Stat("Health") + o.TechHealthPool, hp1 = h.Stat("Health") + o.TechHealthPool;
            double poolBefore = KindPool(card, kindBefore), poolAfter = KindPool(h, kindAfter);
            h.TotalDamage = card.TotalDamage * o.DamageBaseRatio * (1 + d1 / 100.0) / (1 + d0 / 100.0) * (1 + poolAfter / 100.0) / (1 + poolBefore / 100.0);
            h.TotalHealth = card.TotalHealth * o.HealthBaseRatio * (1 + hp1 / 100.0) / (1 + hp0 / 100.0);
            h.Power = 0;   // a label for the real card only
            if (fe != null && IsStatRule(fe)) h.Fairy = fe.Clone();
            return h;
        }

        /// <summary>The percent bonus a Damage-per-Health style fairy gives at the card's Health (0 for other fairies).</summary>
        public static double StatRuleBonus(StatCard card)
        {
            FairyEffect fe = card.Fairy;
            return fe != null && IsStatRule(fe) ? fe.BonusFor(Display(card.Stat(fe.PerStat))) : 0;
        }

        public static bool IsStatRule(FairyEffect fe) =>
            fe != null && !string.IsNullOrEmpty(fe.PerStat) && !string.IsNullOrEmpty(fe.GainStat) && fe.StepSize > 0
            && Array.IndexOf(AnvilAide.Vision.Parse.StatNames, fe.GainStat) >= 0 && Array.IndexOf(AnvilAide.Vision.Parse.StatNames, fe.PerStat) >= 0;

        static double KindPool(StatCard c, WeaponKind kind) =>
            kind == WeaponKind.Ranged ? c.Stat("Ranged Damage") : kind == WeaponKind.Melee ? c.Stat("Melee Damage") : 0;

        static double Display(double v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        static string Fmt(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }
}
