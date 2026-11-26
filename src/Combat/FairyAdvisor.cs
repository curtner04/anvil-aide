using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    public sealed class FairyAdvisorOptions
    {
        /// <summary>Fairies to compare (for example parsed from the "Change your Fairy!" chooser). Null = the three season fairies.</summary>
        public IList<FairyEffect> Candidates { get; set; }
        /// <summary>Fairy level to evaluate at; null = the card's fairy level. Switching fairies keeps the level.</summary>
        public int? Level { get; set; }
        /// <summary>Opponents to also compare win chances against (average of P(win) with a draw as half).</summary>
        public IList<StatCard> Opponents { get; set; }
        public int OddsSeeds { get; set; } = 300;
        public FightAssumptions Assumptions { get; set; } = new FightAssumptions();
    }

    public sealed class FairyOption
    {
        public int Rank { get; set; }
        public string Name { get; set; }
        public FairyKind Kind { get; set; }
        public int Level { get; set; }
        public bool IsCurrent { get; set; }
        public FairyEffect Effect { get; set; }
        public string Description { get; set; }
        public double Dps { get; set; }
        /// <summary>Damage per second change versus the card as it is now, percent.</summary>
        public double DpsChangePercent { get; set; }
        public double SecondsToDie { get; set; }
        public double SurvivabilityChangePercent { get; set; }
        /// <summary>Geometric mean of the two changes, percent.</summary>
        public double Score { get; set; }
        /// <summary>Average chance to win against the opponents given (draw counts half), when any were given.</summary>
        public double? WinProbability { get; set; }
        public string Explanation { get; set; }
        public StatCard Card { get; set; }
    }

    public sealed class FairyAdvice
    {
        public bool Estimate { get; set; } = true;
        public List<FairyOption> Options { get; set; } = new List<FairyOption>();
        public FairyOption Best { get; set; }
        public FairyOption Current { get; set; }
        public string Explanation { get; set; }
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// Compares the season's fairies for one card: the current fairy's effect is taken out of the card (Tira's bonus lives in the
    /// Damage line and in Total Damage), each candidate is put in at the same level, and the cards are compared by damage per second,
    /// time to die and, with opponents, win chance. Lora and Mira work through the fight simulator (every 5th attack, crit reduction).
    /// </summary>
    public static class FairyAdvisor
    {
        public static FairyAdvice Compare(StatCard card, FairyAdvisorOptions options = null)
        {
            options = options ?? new FairyAdvisorOptions();
            var advice = new FairyAdvice();
            if (card == null || !(card.TotalDamage > 0) || !(card.TotalHealth > 0))
            {
                advice.Warnings.Add("The card has no Total Damage or Total Health.");
                advice.Explanation = "Cannot compare fairies: " + advice.Warnings[0];
                return advice;
            }
            var assumptions = options.Assumptions ?? new FightAssumptions();
            FairyKind currentKind = FairyRules.Classify(card.Fairy);
            int level = options.Level ?? (card.Fairy != null && card.Fairy.Level > 0 ? card.Fairy.Level : 0);
            if (level <= 0)
            {
                level = 1;
                advice.Warnings.Add("The fairy level is unknown, so level 1 is used for every fairy.");
            }
            if (card.Fairy == null)
                advice.Warnings.Add("The card's current fairy is unknown. If it already has a Damage-per-Health fairy (Tira) its bonus is inside the card and is counted twice for that fairy.");
            else if (currentKind == FairyKind.Unknown)
                advice.Warnings.Add("The card's current fairy rule is not recognised and was not taken out of the card.");
            if (!card.Complete) advice.Warnings.Add("The card is incomplete (some values were defaulted or guessed).");

            StatCard baseCard = RemoveFairy(card, currentKind);
            ReferenceModel reference = ReferenceModel.For(card);
            CardAnalysis now = CardAnalysis.Analyze(card, assumptions, reference);

            IList<FairyEffect> candidates = options.Candidates;
            if (candidates == null || candidates.Count == 0)
                candidates = new[] { FairyKind.Tira, FairyKind.Lora, FairyKind.Mira }.Select(k => FairyRules.Create(k, level)).ToList();

            var oppOptions = new OddsOptions { Seeds = Math.Max(50, options.OddsSeeds), Sensitivity = false, Assumptions = assumptions };
            var valid = options.Opponents == null ? new List<StatCard>() : options.Opponents.Where(x => x != null && x.TotalDamage > 0 && x.TotalHealth > 0).ToList();

            foreach (FairyEffect raw in candidates)
            {
                FairyKind kind = FairyRules.Classify(raw);
                if (kind == FairyKind.Unknown) { advice.Warnings.Add("A candidate fairy rule was not recognised and was skipped: " + (raw?.RawText ?? raw?.Name ?? "?")); continue; }
                FairyEffect effect = raw.Clone();
                if (effect.Level <= 0) effect.Level = level;
                if (effect.GainPerStep <= 0) effect.GainPerStep = FairyRules.PerStep(kind, effect.Level);
                StatCard c = Apply(baseCard, effect);
                CardAnalysis a = CardAnalysis.Analyze(c, assumptions, reference);
                double dps = CardAnalysis.PercentChange(now.Dps, a.Dps), surv = CardAnalysis.PercentChange(now.SecondsToDie, a.SecondsToDie);
                var o = new FairyOption
                {
                    Name = string.IsNullOrEmpty(effect.Name) ? kind.ToString() : effect.Name, Kind = kind, Level = effect.Level, Effect = effect,
                    IsCurrent = kind == currentKind, Description = FairyRules.Describe(effect), Dps = a.Dps, DpsChangePercent = dps,
                    SecondsToDie = a.SecondsToDie, SurvivabilityChangePercent = surv, Card = c,
                    Score = (Math.Sqrt(Math.Max(0, 1 + dps / 100.0) * Math.Max(0, 1 + surv / 100.0)) - 1) * 100.0
                };
                if (valid.Count > 0) o.WinProbability = valid.Average(x => Odds.Estimate(c, x, oppOptions).WinOrHalfDraw);
                o.Explanation = Explain(o, c, baseCard);
                advice.Options.Add(o);
            }

            advice.Options = advice.Options.OrderByDescending(o => (o.WinProbability ?? 0) * 1000 + o.Score * 0.01 + o.Score * (o.WinProbability.HasValue ? 0 : 1)).ToList();
            for (int i = 0; i < advice.Options.Count; i++) advice.Options[i].Rank = i + 1;
            advice.Best = advice.Options.FirstOrDefault();
            advice.Current = advice.Options.FirstOrDefault(o => o.IsCurrent);
            advice.Explanation = Summarize(advice, level);
            return advice;
        }

        /// <summary>The card with its fairy's effect taken out (the base for trying other fairies).</summary>
        static StatCard RemoveFairy(StatCard card, FairyKind kind)
        {
            FairyEffect fe = card.Fairy;
            if (fe == null || kind == FairyKind.Unknown) return card.Clone();
            if (CardMath.IsStatRule(fe))
            {
                double bonus = fe.ShownBonus > 0 ? fe.ShownBonus : CardMath.StatRuleBonus(card);
                var deltas = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { { fe.GainStat, -bonus } };
                StatCard h = CardMath.Hypothetical(card, deltas, new CardMath.Options(), null);
                h.Fairy = null;
                return h;
            }
            StatCard c = card.Clone();
            c.Fairy = null;
            return c;
        }

        /// <summary>Puts a fairy into a card that has none.</summary>
        static StatCard Apply(StatCard baseCard, FairyEffect effect)
        {
            StatCard c = baseCard.Clone();
            c.Fairy = effect;
            c.Source = "hypothetical";
            if (!CardMath.IsStatRule(effect)) return c;
            double bonus = effect.BonusFor(Math.Round(c.Stat(effect.PerStat), 2, MidpointRounding.AwayFromZero));
            var deltas = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { { effect.GainStat, bonus } };
            StatCard h = CardMath.Hypothetical(c, deltas, new CardMath.Options(), null);
            h.Fairy = effect;
            return h;
        }

        static string Explain(FairyOption o, StatCard c, StatCard baseCard)
        {
            switch (o.Kind)
            {
                case FairyKind.Tira:
                    {
                        double bonus = CardMath.StatRuleBonus(c);
                        return "+" + ItemDelta.Num(bonus) + "% Damage from " + ItemDelta.Num(Math.Floor(baseCard.Stat("Health") / Math.Max(1, o.Effect.StepSize > 0 ? o.Effect.StepSize : 10)))
                            + " steps of Health (each " + ItemDelta.Num(o.Effect.GainPerStep) + "%); damage per second " + ItemDelta.Pct(o.DpsChangePercent) + " versus now.";
                    }
                case FairyKind.Lora:
                    {
                        double extra; int interval;
                        FairyRules.NthAttack(o.Effect, out extra, out interval);
                        double average = interval >= 1 ? extra / interval * 100 : 0;
                        return "+" + ItemDelta.Num(extra * 100) + "% damage on every " + interval + "th attack, about +" + ItemDelta.Num(average) + "% average damage; damage per second "
                            + ItemDelta.Pct(o.DpsChangePercent) + " versus now.";
                    }
                case FairyKind.Mira:
                    {
                        double reduction = FairyRules.CritReduction(o.Effect, c) * 100;
                        string have = ItemDelta.Num(Math.Abs(c.Stat("Skill Cooldown")));
                        return reduction > 0
                            ? "Takes " + ItemDelta.Num(reduction) + "% less damage from critical hits (from " + have + "% Skill Cooldown); survivability " + ItemDelta.Pct(o.SurvivabilityChangePercent) + " versus now."
                            : "Needs Skill Cooldown to do anything (you have " + have + "%), so it adds nothing for this card.";
                    }
                default: return "";
            }
        }

        static string Summarize(FairyAdvice advice, int level)
        {
            if (advice.Best == null) return "No fairy could be compared.";
            string s = "Best fairy for this card at level " + level + ": " + advice.Best.Name + " (" + advice.Best.Explanation + ")";
            if (advice.Current != null && advice.Best != advice.Current) s += " Your current " + advice.Current.Name + " ranks " + advice.Current.Rank + " of " + advice.Options.Count + ".";
            else if (advice.Current != null) s += " That is the fairy you already have.";
            return s + " Estimate: fairy changes are free, and the game keeps the level when you switch.";
        }
    }
}
