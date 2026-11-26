using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    public sealed class StatWeight
    {
        public int Rank { get; set; }
        public string Stat { get; set; }
        /// <summary>The "typical roll" that was added: the middle of the substat's roll range, in percent.</summary>
        public double Step { get; set; }
        public double RollMin { get; set; }
        public double RollMax { get; set; }
        /// <summary>Change in damage per second from one typical roll, percent.</summary>
        public double DpsGainPercent { get; set; }
        /// <summary>Change in time to die from one typical roll, percent.</summary>
        public double SurvivabilityGainPercent { get; set; }
        /// <summary>Geometric mean of the two gains, percent: the ranking key.</summary>
        public double Score { get; set; }
        /// <summary>False for stats the model cannot value (skill stats, the wrong weapon kind).</summary>
        public bool Simulated { get; set; }
        public string Note { get; set; }
    }

    /// <summary>
    /// "What to keep" ranking: how much one typical roll of each substat is worth to this card, by the same yardstick as
    /// <see cref="ItemDelta"/> (damage per second against a reference target, time to die against a reference attacker). The
    /// multiplier chain is exact for a percent line: Damage, Health, Ranged/Melee Damage scale the totals by (1 + new) / (1 + old).
    /// </summary>
    public static class StatWeights
    {
        public static List<StatWeight> Compute(StatCard card, FightAssumptions assumptions = null)
        {
            var list = new List<StatWeight>();
            if (card == null || !(card.TotalDamage > 0) || !(card.TotalHealth > 0)) return list;
            var a = assumptions ?? new FightAssumptions();
            StatCard baseCard = card.Clone();
            WeaponKind kind = FighterBuilder.InferWeapon(baseCard);
            if (kind == WeaponKind.Unknown) kind = a.UnknownWeaponAs == WeaponKind.Unknown ? WeaponKind.Ranged : a.UnknownWeaponAs;
            baseCard.Weapon = kind;
            ReferenceModel reference = ReferenceModel.For(baseCard);
            CardAnalysis before = CardAnalysis.Analyze(baseCard, a, reference);

            foreach (StatRange range in StatRanges.All)
            {
                double step = range.Typical;
                double signed = range.Stat == "Skill Cooldown" ? -step : step;
                var deltas = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { { range.Stat, signed } };
                StatCard hyp = CardMath.Hypothetical(baseCard, deltas, new CardMath.Options(), null);
                CardAnalysis after = CardAnalysis.Analyze(hyp, a, reference);
                double dps = CardAnalysis.PercentChange(before.Dps, after.Dps);
                double surv = CardAnalysis.PercentChange(before.SecondsToDie, after.SecondsToDie);
                var w = new StatWeight
                {
                    Stat = range.Stat, Step = step, RollMin = range.Min, RollMax = range.Max, DpsGainPercent = dps, SurvivabilityGainPercent = surv,
                    Score = (Math.Sqrt(Math.Max(0, 1 + dps / 100.0) * Math.Max(0, 1 + surv / 100.0)) - 1) * 100.0, Simulated = true
                };
                if ((range.Stat == "Ranged Damage" && kind == WeaponKind.Melee) || (range.Stat == "Melee Damage" && kind == WeaponKind.Ranged))
                {
                    w.Simulated = false;
                    w.Note = "No effect with a " + kind.ToString().ToLowerInvariant() + " weapon.";
                }
                else if (range.Stat == "Skill Damage")
                {
                    w.Simulated = false;
                    w.Note = "Skills are not simulated; worth more if your build leans on skills.";
                }
                else if (range.Stat == "Skill Cooldown")
                {
                    bool mira = FairyRules.Classify(baseCard.Fairy) == FairyKind.Mira;
                    w.Simulated = mira;
                    w.Note = mira ? "Only counts through your Mira fairy (incoming critical damage reduction)." : "Skills are not simulated; it only matters with skills or a Mira fairy.";
                }
                else if (range.Stat == "Health" && CardMath.IsStatRule(baseCard.Fairy))
                {
                    w.Note = "Includes the " + baseCard.Fairy.Name + " fairy bonus that rises with Health.";
                }
                list.Add(w);
            }
            list = list.OrderByDescending(w => w.Score).ThenByDescending(w => w.Simulated).ToList();
            for (int i = 0; i < list.Count; i++) list[i].Rank = i + 1;
            return list;
        }

        /// <summary>One line per stat, best first, for the UI and the phone.</summary>
        public static string Describe(IList<StatWeight> weights)
        {
            return string.Join("\n", weights.Select(w => w.Rank + ". " + w.Stat + " (+" + w.Step.ToString("0.#", CultureInfo.InvariantCulture) + "%): damage "
                + ItemDelta.Pct(w.DpsGainPercent) + ", survival " + ItemDelta.Pct(w.SurvivabilityGainPercent) + (w.Note != null ? " (" + w.Note + ")" : "")));
        }
    }
}
