using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    public enum ItemVerdict
    {
        /// <summary>Both damage and survivability improve (or one improves and the other is unchanged).</summary>
        Equip,
        /// <summary>Both get worse (or one gets worse and the other is unchanged).</summary>
        Keep,
        /// <summary>One improves and the other gets worse: depends on the build.</summary>
        Mixed,
        /// <summary>Within half a percent either way.</summary>
        Same
    }

    public sealed class ItemDeltaOptions
    {
        /// <summary>
        /// The share of the card's base (pre-multiplier) damage or health that the equipped item supplies. Unknown from the card, so
        /// the default is a documented assumption: a weapon (the item that carries a ranged or melee label) is 0.45 of base damage (the rest is
        /// skills, pets, mount and the player's own base), one armour piece 0.08 of base health, and any other item with a plain "Damage"
        /// primary (gloves) 0.25 of base damage. The band uses 0.25 to 0.75 (weapon), 0.10 to 0.45 (plain Damage item) and 0.04 to 0.15 (armour).
        /// </summary>
        public double? EquippedShareOfBase { get; set; }
        /// <summary>
        /// With <see cref="EquippedShareOfBase"/>: the band is that share x (1 - ShareBand) to x (1 + ShareBand). Null: the old x 0.6 to x 1.5. A share that comes
        /// from a base measured on Anvil Aide's own Equips (<see cref="ItemDelta.LearnBase"/>) is known to a few percent, so its band is narrow.
        /// </summary>
        public double? ShareBand { get; set; }
        /// <summary>The share was measured (a learned base), not assumed: the texts say so.</summary>
        public bool ShareMeasured { get; set; }
        /// <summary>Percent of Damage / Health from sources the card does not list (tech tree). They share the additive Damage / Health pool.</summary>
        public double TechDamagePool { get; set; }
        public double TechHealthPool { get; set; }
        public FightAssumptions Assumptions { get; set; } = new FightAssumptions();
        /// <summary>Opponents (for example the last scanned five) to report the change in win chance against.</summary>
        public IList<StatCard> Opponents { get; set; }
        public int OddsSeeds { get; set; } = 300;
    }

    public sealed class ItemDeltaResult
    {
        /// <summary>Always true: the card only shows totals, so the effect of the swap is reconstructed.</summary>
        public bool Estimate { get; set; } = true;
        public StatCard Hypothetical { get; set; }
        public double DpsBefore { get; set; }
        public double DpsAfter { get; set; }
        /// <summary>Change in damage per second against the reference target, percent.</summary>
        public double DpsChangePercent { get; set; }
        public double DpsChangeLow { get; set; }
        public double DpsChangeHigh { get; set; }
        public double SecondsToDieBefore { get; set; }
        public double SecondsToDieAfter { get; set; }
        /// <summary>Change in time to die against the reference attacker, percent.</summary>
        public double SurvivabilityChangePercent { get; set; }
        public double SurvivabilityChangeLow { get; set; }
        public double SurvivabilityChangeHigh { get; set; }
        public double TotalDamageBefore { get; set; }
        public double TotalDamageAfter { get; set; }
        public double TotalHealthBefore { get; set; }
        public double TotalHealthAfter { get; set; }
        /// <summary>The share of base damage / health assumed for the equipped item.</summary>
        public double AssumedShare { get; set; }
        /// <summary>The share came from a base measured on Anvil Aide's own Equips, not from the default assumption.</summary>
        public bool ShareMeasured { get; set; }
        /// <summary>Total Damage divided by the estimated base damage: the "multiplier chain" of the card.</summary>
        public double EstimatedMultiplierChain { get; set; }
        /// <summary>Damage-per-Health fairy bonus (Tira) in percent before and after the swap; 0 when the card has no such fairy.</summary>
        public double FairyBonusBefore { get; set; }
        public double FairyBonusAfter { get; set; }
        /// <summary>Win chance against <see cref="ItemDeltaOptions.Opponents"/> (average) before and after, when opponents were given.</summary>
        public double? WinProbabilityBefore { get; set; }
        public double? WinProbabilityAfter { get; set; }
        public ItemVerdict Verdict { get; set; }
        /// <summary>The "equip when DPS and survivability both improve" rule.</summary>
        public bool BothImprove { get; set; }
        /// <summary>A few short lines (separated by line breaks): the verdict, what moves survivability, what moves damage per second, totals.</summary>
        public string Explanation { get; set; }
        /// <summary>One plain sentence with the verdict and the two changes, for places that need a single line (the phone).</summary>
        public string Summary { get; set; }
        /// <summary>One plain sentence about what is assumed and what range follows from it.</summary>
        public string EstimateNote { get; set; }
        /// <summary>What each changed line of the item does on its own (primary first, then every substat that differs). They do not add up exactly.</summary>
        public List<StatEffect> Effects { get; set; } = new List<StatEffect>();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>The effect of ONE changed line of the new item, measured by applying only that change to the equipped item.</summary>
    public sealed class StatEffect
    {
        /// <summary>The stat name; for the primary line the primary stat ("Damage" or "Health").</summary>
        public string Stat { get; set; }
        public bool IsPrimary { get; set; }
        /// <summary>The equipped item's value (an amount for the primary line, a percent for substats; 0 = the item has no such line).</summary>
        public double Before { get; set; }
        public double After { get; set; }
        public double DpsChangePercent { get; set; }
        public double SurvivabilityChangePercent { get; set; }
        /// <summary>Why the line has no (or a limited) effect, when known: for example a Ranged line on a melee weapon, or a skill stat.</summary>
        public string Note { get; set; }
        /// <summary>For a primary line that changes only the weapon's kind (same amount): "ranged to melee". Null otherwise.</summary>
        public string Detail { get; set; }
        public bool HasEffect { get { return Math.Abs(DpsChangePercent) >= 0.05 || Math.Abs(SurvivabilityChangePercent) >= 0.05; } }
    }

    /// <summary>Plain-word formatting shared by the card text, the Gear page and the phone.</summary>
    public static class ItemDeltaText
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        /// <summary>"+4.6%" / "-1.8%" / "0%"; from 1000% up no decimals and thousands separators: "+5,721%".</summary>
        public static string Signed(double percent, int decimals = 1)
        {
            if (double.IsNaN(percent) || double.IsInfinity(percent)) return "?";
            double a = Math.Abs(percent);
            if (a < 1000 && Math.Round(a, decimals) >= 1000) a = 1000;   // 999.97 would otherwise print as "+1000.0%"
            if (a >= 1000) return (percent > 0 ? "+" : "-") + Math.Round(a).ToString("N0", C) + "%";
            if (Math.Round(percent, decimals) == 0) return "0%";
            return (percent > 0 ? "+" : "-") + a.ToString("0." + new string('0', decimals), C) + "%";
        }

        /// <summary>Fewer decimals for the sentences: one decimal below 10%, none from 10% up.</summary>
        public static string Brief(double percent) { return Signed(percent, Math.Abs(percent) >= 10 ? 0 : 1); }

        /// <summary>"58x" / "2.5x": the change as a multiple, for changes of +100% and more.</summary>
        public static string Multiple(double percent)
        {
            double x = 1 + percent / 100.0;
            if (double.IsNaN(x) || double.IsInfinity(x) || x > 1e12) return "a huge multiple";
            return (x >= 100 ? x.ToString("N0", C) : x >= 10 ? x.ToString("0", C) : x.ToString("0.#", C)) + "x";
        }
    }

    /// <summary>
    /// What swapping the equipped item for a newly forged one does to a card (DESIGN.md section 9a). The profile only shows
    /// totals, so the swap is reconstructed:
    /// <list type="number">
    /// <item>The new item's substats replace the equipped item's substats line by line (percent substats are linear).</item>
    /// <item>The fairy bonus is recomputed from the new Health (Tira: floor(Health / 10) x 9.5 Damage) and replaces the old one in the Damage line.</item>
    /// <item>Total Damage / Health change through the multiplier chain:
    /// <c>Total' = Total x (base' / base) x (1 + pool') / (1 + pool) x (1 + kind') / (1 + kind)</c>
    /// where base is the damage (weapon) or health (armour) before every percent bonus and is estimated from the item's own primary value
    /// as <c>primary / share</c> (the rest comes from skills, pets, mount and the player's base: see <see cref="ItemDeltaOptions.EquippedShareOfBase"/>),
    /// "pool" is the Damage (or Health) percent, "kind" is Ranged or Melee Damage percent, and the tech tree is assumed to be a separate factor
    /// (or an additive amount given in the options).</item>
    /// <item>The old and new card are compared by damage per second against a fixed reference target and by time to die against a
    /// fixed reference attacker (<see cref="ReferenceModel"/>).</item>
    /// </list>
    /// The result is always flagged as an estimate and carries a band for the unknown share.
    /// </summary>
    public static class ItemDelta
    {
        public static ItemDeltaResult Compute(StatCard myCard, ItemCard equipped, ItemCard candidate, ItemDeltaOptions options = null)
        {
            options = options ?? new ItemDeltaOptions();
            var result = new ItemDeltaResult();
            if (myCard == null || equipped == null || candidate == null)
            {
                result.Warnings.Add("The card, the equipped item or the new item is missing.");
                result.Explanation = result.Summary = "Cannot compare: " + result.Warnings[0];
                return result;
            }
            if (!(myCard.TotalDamage > 0) || !(myCard.TotalHealth > 0))
            {
                result.Warnings.Add("Your card has no Total Damage or Total Health.");
                result.Explanation = result.Summary = "Cannot compare: " + result.Warnings[0];
                return result;
            }
            if (!myCard.Complete) result.Warnings.Add("Your card is incomplete (some values were defaulted or guessed).");
            if (myCard.Fairy == null) result.Warnings.Add("Your fairy is unknown: if it is a Damage-per-Health fairy (Tira), its bonus will not follow the change in Health.");

            // Damage primary: a weapon or gloves. Only the weapon carries a kind label (ranged / melee); gloves show a plain "Damage" line, and a bow
            // plus gloves already exceed the base damage a 0.45 share for each would imply, so gloves get their own (smaller, wider) share.
            bool damagePrimary = string.Equals(equipped.PrimaryStat, "Damage", StringComparison.OrdinalIgnoreCase);
            bool weaponSlot = damagePrimary && equipped.Weapon != WeaponKind.Unknown;
            if (!string.IsNullOrEmpty(candidate.PrimaryStat) && !string.IsNullOrEmpty(equipped.PrimaryStat)
                && !string.Equals(candidate.PrimaryStat, equipped.PrimaryStat, StringComparison.OrdinalIgnoreCase))
                result.Warnings.Add("The new item's primary stat (" + candidate.PrimaryStat + ") differs from the equipped item's (" + equipped.PrimaryStat + "): they are for different slots, so only the substats are compared.");
            double defaultShare = weaponSlot ? 0.45 : damagePrimary ? 0.25 : 0.08;
            double lowShare = weaponSlot ? 0.25 : damagePrimary ? 0.10 : 0.04, highShare = weaponSlot ? 0.75 : damagePrimary ? 0.45 : 0.15;
            double share = defaultShare;
            if (options.EquippedShareOfBase.HasValue)
            {
                share = Math.Max(0.01, Math.Min(1, options.EquippedShareOfBase.Value));
                double band = options.ShareBand.HasValue ? Math.Max(0, Math.Min(0.9, options.ShareBand.Value)) : -1;
                lowShare = band >= 0 ? Math.Max(0.01, share * (1 - band)) : Math.Max(0.01, share * 0.6);
                highShare = band >= 0 ? Math.Min(1, share * (1 + band)) : Math.Min(1, share * 1.5);
            }

            var assumptions = options.Assumptions ?? new FightAssumptions();
            ReferenceModel reference = ReferenceModel.For(myCard);
            CardAnalysis before = CardAnalysis.Analyze(myCard, assumptions, reference);

            var warnings = new List<string>();
            StatCard central = Build(myCard, equipped, candidate, share, options, warnings, result);
            CardAnalysis after = CardAnalysis.Analyze(central, assumptions, reference);
            result.Hypothetical = central;
            result.AssumedShare = share;
            result.ShareMeasured = options.EquippedShareOfBase.HasValue && options.ShareMeasured;
            result.Warnings.AddRange(warnings);

            double dps = CardAnalysis.PercentChange(before.Dps, after.Dps);
            double surv = CardAnalysis.PercentChange(before.SecondsToDie, after.SecondsToDie);
            result.DpsBefore = before.Dps;
            result.DpsAfter = after.Dps;
            result.DpsChangePercent = dps;
            result.SecondsToDieBefore = before.SecondsToDie;
            result.SecondsToDieAfter = after.SecondsToDie;
            result.SurvivabilityChangePercent = surv;
            result.TotalDamageBefore = myCard.TotalDamage;
            result.TotalDamageAfter = central.TotalDamage;
            result.TotalHealthBefore = myCard.TotalHealth;
            result.TotalHealthAfter = central.TotalHealth;
            double eqPrimary = Primary(equipped, damagePrimary ? "Damage" : "Health");
            result.EstimatedMultiplierChain = eqPrimary > 0 ? (damagePrimary ? myCard.TotalDamage : myCard.TotalHealth) / (eqPrimary / share) : 0;

            // Band over the unknown share of base damage / health the equipped item supplies.
            double dpsLow = dps, dpsHigh = dps, survLow = surv, survHigh = surv;
            foreach (double s in new[] { lowShare, highShare })
            {
                StatCard c = Build(myCard, equipped, candidate, s, options, null, null);
                CardAnalysis a = CardAnalysis.Analyze(c, assumptions, reference);
                double d = CardAnalysis.PercentChange(before.Dps, a.Dps), v = CardAnalysis.PercentChange(before.SecondsToDie, a.SecondsToDie);
                dpsLow = Math.Min(dpsLow, d); dpsHigh = Math.Max(dpsHigh, d);
                survLow = Math.Min(survLow, v); survHigh = Math.Max(survHigh, v);
            }
            result.DpsChangeLow = dpsLow; result.DpsChangeHigh = dpsHigh;
            result.SurvivabilityChangeLow = survLow; result.SurvivabilityChangeHigh = survHigh;

            if (options.Opponents != null && options.Opponents.Count > 0)
            {
                var o = new OddsOptions { Seeds = Math.Max(50, options.OddsSeeds), Sensitivity = false, Assumptions = assumptions };
                var valid = options.Opponents.Where(x => x != null && x.TotalDamage > 0 && x.TotalHealth > 0).ToList();
                if (valid.Count > 0)
                {
                    result.WinProbabilityBefore = valid.Average(x => Odds.Estimate(myCard, x, o).WinOrHalfDraw);
                    result.WinProbabilityAfter = valid.Average(x => Odds.Estimate(central, x, o).WinOrHalfDraw);
                }
            }

            result.Verdict = Judge(dps, surv);
            result.BothImprove = result.Verdict == ItemVerdict.Equip;
            // The per-line effects only explain the decision; they must never be able to break it.
            try { result.Effects = ComputeEffects(myCard, equipped, candidate, central, share, options, assumptions, reference, before); }
            catch (Exception) { result.Effects = new List<StatEffect>(); }
            result.Summary = Summarize(result.Verdict, dps, surv);
            result.Explanation = Explain(myCard, equipped, candidate, central, result, damagePrimary);
            result.EstimateNote = EstimateSentence(result, damagePrimary);
            return result;
        }

        // ---------------------------------------------------------------------------------------- learning the base

        /// <summary>How far the measured totals may miss the best fitting share before a measurement is refused (fraction of the total).</summary>
        public const double LearnFit = 0.015;
        /// <summary>How far the OTHER total (health after a damage item) may miss the prediction: more means something else changed between the reads.</summary>
        public const double LearnOtherFit = 0.03;

        /// <summary>
        /// Measures the base (before every percent bonus) damage or health from one swap Anvil Aide made: the card read before the Equip, the card read after it,
        /// and the two items. The model (<see cref="Build"/>) is run over every share of base the worn item could supply; the share whose predicted total matches
        /// the card read after the Equip gives the base (worn primary / share). Returns the base AFTER the swap (the new item in place), or null with
        /// <paramref name="why"/> when the swap cannot tell it (the primary barely changed, the totals moved more than the swap explains, a weapon kind change).
        /// </summary>
        public static double? LearnBase(StatCard before, StatCard after, ItemCard equipped, ItemCard candidate, out string why)
        {
            why = null;
            if (before == null || after == null || equipped == null || candidate == null) { why = "a card or an item is missing"; return null; }
            if (!(before.TotalDamage > 0) || !(before.TotalHealth > 0) || !(after.TotalDamage > 0) || !(after.TotalHealth > 0)) { why = "a card has no totals"; return null; }
            bool dmg = string.Equals(equipped.PrimaryStat, "Damage", StringComparison.OrdinalIgnoreCase);
            bool hp = string.Equals(equipped.PrimaryStat, "Health", StringComparison.OrdinalIgnoreCase);
            if (!dmg && !hp || !string.Equals(equipped.PrimaryStat, candidate.PrimaryStat, StringComparison.OrdinalIgnoreCase)) { why = "the two items do not share a Damage or Health primary"; return null; }
            if (equipped.Weapon != WeaponKind.Unknown && candidate.Weapon != WeaponKind.Unknown && equipped.Weapon != candidate.Weapon) { why = "the weapon kind changed"; return null; }
            string stat = dmg ? "Damage" : "Health";
            double eqP = Primary(equipped, stat), nwP = Primary(candidate, stat);
            if (eqP <= 0 || nwP <= 0) { why = "a primary value is missing"; return null; }
            if (Math.Abs(nwP - eqP) < 0.03 * eqP) { why = "the primary changed too little to measure"; return null; }

            var options = new ItemDeltaOptions();
            double target = dmg ? after.TotalDamage : after.TotalHealth;
            double best = -1, bestErr = double.MaxValue;
            for (double s = 0.005; s <= 1.0000001; s += 0.0025)
            {
                StatCard c = Build(before, equipped, candidate, s, options, null, null);
                double v = dmg ? c.TotalDamage : c.TotalHealth;
                double err = Math.Abs(v - target) / target;
                if (err < bestErr) { bestErr = err; best = s; }
            }
            if (best < 0 || bestErr > LearnFit) { why = "the " + stat.ToLowerInvariant() + " total moved by more than the swap explains (best fit off by " + (bestErr * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%)"; return null; }
            if (best <= 0.0051 || best >= 0.9999) { why = "the fit ends at the edge of what a share can be"; return null; }
            StatCard fit = Build(before, equipped, candidate, best, options, null, null);
            double otherPred = dmg ? fit.TotalHealth : fit.TotalDamage, otherNow = dmg ? after.TotalHealth : after.TotalDamage;
            if (Math.Abs(otherPred - otherNow) / otherNow > LearnOtherFit) { why = "the other total changed by more than the swap explains, so something else changed between the reads"; return null; }
            double baseBefore = eqP / best;
            return baseBefore - eqP + nwP;
        }

        // ---------------------------------------------------------------------------------------- per-line effects

        /// <summary>
        /// Each changed line applied ALONE to the equipped item, through the same Build / CardAnalysis path and the same assumed share,
        /// compared with the current card. They do not add up exactly (the multipliers compound, and the fairy moves in steps).
        /// </summary>
        static List<StatEffect> ComputeEffects(StatCard card, ItemCard eq, ItemCard nw, StatCard central, double share, ItemDeltaOptions options,
            FightAssumptions assumptions, ReferenceModel reference, CardAnalysis before)
        {
            var list = new List<StatEffect>();
            string primaryStat = !string.IsNullOrEmpty(nw.PrimaryStat) ? nw.PrimaryStat : eq.PrimaryStat;
            bool primaryDiffers = Math.Abs(eq.PrimaryValue - nw.PrimaryValue) > 1e-9 || (nw.Weapon != WeaponKind.Unknown && nw.Weapon != eq.Weapon);
            if (primaryDiffers && !string.IsNullOrEmpty(primaryStat))
            {
                ItemCard only = CloneItem(eq);
                only.PrimaryStat = primaryStat; only.PrimaryValue = nw.PrimaryValue;
                if (nw.Weapon != WeaponKind.Unknown) only.Weapon = nw.Weapon;
                var e = Measure(card, eq, only, share, options, assumptions, reference, before);
                e.Stat = primaryStat; e.IsPrimary = true; e.Before = eq.PrimaryValue; e.After = nw.PrimaryValue;
                if (Math.Abs(eq.PrimaryValue - nw.PrimaryValue) <= 1e-9) e.Detail = KindWord(eq.Weapon) + " to " + KindWord(nw.Weapon);
                list.Add(e);
            }
            var names = new List<string>();
            foreach (string k in (eq.Stats ?? new Dictionary<string, double>()).Keys) names.Add(k);
            foreach (string k in (nw.Stats ?? new Dictionary<string, double>()).Keys) if (!names.Contains(k, StringComparer.OrdinalIgnoreCase)) names.Add(k);
            WeaponKind kind = FighterBuilder.InferWeapon(central);
            foreach (string n in names)
            {
                double a = Lookup(eq.Stats, n), b = Lookup(nw.Stats, n);
                if (Math.Abs(a - b) < 1e-12) continue;
                ItemCard only = CloneItem(eq);
                if (Math.Abs(b) < 1e-12) { foreach (string key in only.Stats.Keys.Where(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)).ToList()) only.Stats.Remove(key); }
                else only.Stats[n] = b;
                var e = Measure(card, eq, only, share, options, assumptions, reference, before);
                e.Stat = n; e.Before = a; e.After = b;
                if (!e.HasEffect)
                {
                    if (n.Equals("Ranged Damage", StringComparison.OrdinalIgnoreCase) && kind == WeaponKind.Melee) e.Note = "it does not match your melee weapon";
                    else if (n.Equals("Melee Damage", StringComparison.OrdinalIgnoreCase) && kind == WeaponKind.Ranged) e.Note = "it does not match your ranged weapon";
                    else if (n.StartsWith("Skill", StringComparison.OrdinalIgnoreCase)) e.Note = "skills are not simulated";
                    else if (n.Equals("Attack Speed", StringComparison.OrdinalIgnoreCase)) e.Note = "the change is too small to alter how often you attack";
                }
                list.Add(e);
            }
            return list;
        }

        static string KindWord(WeaponKind k) { return k == WeaponKind.Unknown ? "not read" : k.ToString().ToLowerInvariant(); }

        static StatEffect Measure(StatCard card, ItemCard eq, ItemCard only, double share, ItemDeltaOptions options, FightAssumptions assumptions, ReferenceModel reference, CardAnalysis before)
        {
            StatCard h = Build(card, eq, only, share, options, null, null);
            CardAnalysis a = CardAnalysis.Analyze(h, assumptions, reference);
            return new StatEffect { DpsChangePercent = CardAnalysis.PercentChange(before.Dps, a.Dps), SurvivabilityChangePercent = CardAnalysis.PercentChange(before.SecondsToDie, a.SecondsToDie) };
        }

        static ItemCard CloneItem(ItemCard i)
        {
            var c = new ItemCard { Name = i.Name, Age = i.Age, Level = i.Level, PrimaryStat = i.PrimaryStat, PrimaryValue = i.PrimaryValue, Weapon = i.Weapon, GameArrow = i.GameArrow, IsNew = i.IsNew };
            foreach (var kv in i.Stats ?? new Dictionary<string, double>()) c.Stats[kv.Key] = kv.Value;
            return c;
        }

        static double Lookup(Dictionary<string, double> stats, string name)
        {
            if (stats == null) return 0;
            foreach (var kv in stats) if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return 0;
        }

        static StatCard Build(StatCard card, ItemCard equipped, ItemCard candidate, double share, ItemDeltaOptions options, List<string> warnings, ItemDeltaResult result)
        {
            var deltas = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in equipped.Stats ?? new Dictionary<string, double>()) deltas[kv.Key] = (deltas.TryGetValue(kv.Key, out double d0) ? d0 : 0) - kv.Value;
            foreach (var kv in candidate.Stats ?? new Dictionary<string, double>()) deltas[kv.Key] = (deltas.TryGetValue(kv.Key, out double d1) ? d1 : 0) + kv.Value;
            foreach (string k in deltas.Where(kv => Math.Abs(kv.Value) < 1e-12).Select(kv => kv.Key).ToList()) deltas.Remove(k);

            var o = new CardMath.Options { TechDamagePool = options.TechDamagePool, TechHealthPool = options.TechHealthPool };
            double eqDmg = Primary(equipped, "Damage"), nwDmg = Primary(candidate, "Damage");
            double eqHp = Primary(equipped, "Health"), nwHp = Primary(candidate, "Health");
            o.DamageBaseRatio = BaseRatio(eqDmg, nwDmg, share, warnings, "damage");
            o.HealthBaseRatio = BaseRatio(eqHp, nwHp, share, warnings, "health");
            if (eqDmg > 0 && candidate.Weapon != WeaponKind.Unknown) o.NewWeapon = candidate.Weapon;
            if (warnings != null && eqDmg > 0 && candidate.Weapon != WeaponKind.Unknown && equipped.Weapon != WeaponKind.Unknown && candidate.Weapon != equipped.Weapon)
                warnings.Add("The new weapon is " + candidate.Weapon.ToString().ToLowerInvariant() + " but the equipped one is " + equipped.Weapon.ToString().ToLowerInvariant()
                    + ": range, melee/ranged damage lines and the melee base multiplier change, so this estimate is rougher.");
            if (warnings != null && eqDmg > 0 && candidate.Weapon == WeaponKind.Unknown) warnings.Add("The new weapon's kind (ranged or melee) was not read; the card's kind is kept.");
            if (warnings != null && candidate.Stats != null && candidate.Stats.Count == 0 && equipped.Stats != null && equipped.Stats.Count > 0)
                warnings.Add("The new item shows no substats; if it has some they were not read.");

            StatCard h = CardMath.Hypothetical(card, deltas, o, warnings);
            if (result != null)
            {
                result.FairyBonusBefore = CardMath.StatRuleBonus(card);
                result.FairyBonusAfter = CardMath.StatRuleBonus(h);
            }
            return h;
        }

        static double Primary(ItemCard item, string stat) =>
            string.Equals(item.PrimaryStat, stat, StringComparison.OrdinalIgnoreCase) ? Math.Max(0, item.PrimaryValue) : 0;

        static double BaseRatio(double equipped, double candidate, double share, List<string> warnings, string what)
        {
            if (equipped <= 0)
            {
                if (candidate > 0 && warnings != null) warnings.Add("The equipped item has no primary " + what + ", so the new item's primary " + what + " cannot be scaled; it is ignored.");
                return 1;
            }
            double other = equipped * (1 - share) / share;
            return (candidate + other) / (equipped + other);
        }

        static ItemVerdict Judge(double dps, double surv)
        {
            const double eps = 0.5;
            bool dUp = dps > eps, dDown = dps < -eps, sUp = surv > eps, sDown = surv < -eps;
            if (!dUp && !dDown && !sUp && !sDown) return ItemVerdict.Same;
            if ((dUp || sUp) && !dDown && !sDown) return ItemVerdict.Equip;
            if ((dDown || sDown) && !dUp && !sUp) return ItemVerdict.Keep;
            return ItemVerdict.Mixed;
        }

        // ---------------------------------------------------------------------------------------- text

        /// <summary>The verdict in one plain sentence: "A trade-off: you last about 58x longer, but deal about 9% less damage per second."</summary>
        static string Summarize(ItemVerdict verdict, double dps, double surv)
        {
            const double eps = 0.5;
            string d = null, s = null;
            bool dUp = dps > eps, dDown = dps < -eps, sUp = surv > eps, sDown = surv < -eps;
            if (dUp) d = dps >= 100 ? "deal about " + ItemDeltaText.Multiple(dps) + " the damage per second" : "deal about " + Rounded(dps) + "% more damage per second";
            else if (dDown) d = "deal about " + Rounded(-dps) + "% less damage per second";
            if (sUp) s = surv >= 100 ? "last about " + ItemDeltaText.Multiple(surv) + " longer" : "last about " + Rounded(surv) + "% longer";
            else if (sDown) s = "last about " + Rounded(-surv) + "% less time";
            if (d == null && s == null) return "Almost no difference: your damage per second and survivability barely move.";
            if (d != null && s != null)
            {
                bool mixed = (dUp && sDown) || (dDown && sUp);
                if (mixed)
                {
                    string good = dUp ? d : s, bad = dUp ? s : d;
                    return "A trade-off: you " + good + ", but " + bad + ".";
                }
                return (dUp ? "Better: you " : "Worse: you ") + s + " and " + d + ".";
            }
            string one = d ?? s;
            string other = d == null ? "damage per second" : "survivability";
            return ((dUp || sUp) ? "Better: you " : "Worse: you ") + one + ", with about the same " + other + ".";
        }

        static string Rounded(double v) { if (double.IsNaN(v) || double.IsInfinity(v) || Math.Abs(v) > 1e12) return "a huge amount"; return Math.Abs(v) >= 1000 ? Math.Round(v).ToString("N0", CultureInfo.InvariantCulture) : Math.Round(v).ToString("0", CultureInfo.InvariantCulture); }

        static string Explain(StatCard card, ItemCard eq, ItemCard nw, StatCard hyp, ItemDeltaResult r, bool damagePrimary)
        {
            var lines = new List<string>();
            lines.Add(r.Summary);
            lines.Add("Equipping " + ItemName(nw) + " instead of " + ItemName(eq) + ".");
            var effects = r.Effects ?? new List<StatEffect>();
            lines.Add("Survivability " + ItemDeltaText.Brief(r.SurvivabilityChangePercent) + (r.SurvivabilityChangePercent >= 100 ? " (about " + ItemDeltaText.Multiple(r.SurvivabilityChangePercent) + " the time to defeat)" : "")
                + ": " + Drivers(effects, e => e.SurvivabilityChangePercent, "nothing you can see changes it"));
            lines.Add("Damage per second " + ItemDeltaText.Brief(r.DpsChangePercent) + (r.DpsChangePercent >= 100 ? " (about " + ItemDeltaText.Multiple(r.DpsChangePercent) + " the damage)" : "")
                + ": " + Drivers(effects, e => e.DpsChangePercent, "nothing you can see changes it"));
            var silent = effects.Where(e => !e.HasEffect && e.Note != null).ToList();
            if (silent.Count > 0)
                lines.Add("No effect: " + string.Join(", ", silent.Select(e => Describe(e, card) + " (" + e.Note + ")")) + ".");
            int shown = effects.Count(e => e.HasEffect);
            var tail = new System.Text.StringBuilder();
            tail.Append("Total Damage ").Append(Amount(r.TotalDamageBefore)).Append(" to ").Append(Amount(r.TotalDamageAfter)).Append(", Total Health ")
                .Append(Amount(r.TotalHealthBefore)).Append(" to ").Append(Amount(r.TotalHealthAfter)).Append(".");
            if (card.Fairy != null && Math.Abs(r.FairyBonusAfter - r.FairyBonusBefore) > 1e-9)
                tail.Append(" Your ").Append(card.Fairy.Name ?? "fairy").Append(" bonus moves from +").Append(Num(r.FairyBonusBefore)).Append("% to +").Append(Num(r.FairyBonusAfter)).Append("% ").Append(card.Fairy.GainStat).Append(".");
            if (r.WinProbabilityBefore.HasValue && r.WinProbabilityAfter.HasValue)
                tail.Append(" Against the opponents given, your average chance to win goes from ").Append(Num(r.WinProbabilityBefore.Value * 100)).Append("% to ").Append(Num(r.WinProbabilityAfter.Value * 100)).Append("%.");
            lines.Add(tail.ToString());
            if (shown > 1) lines.Add("Each change is measured on its own, so the effects do not add up exactly.");
            lines.Add(r.ShareMeasured
                ? "This is an estimate: the item's share of your base " + (damagePrimary ? "damage" : "health") + " (about " + Num(r.AssumedShare * 100) + "%) comes from your base measured on earlier Equips."
                : "This is an estimate: the card shows totals only, so the item's share of your base " + (damagePrimary ? "damage" : "health") + " is assumed (about " + Num(r.AssumedShare * 100) + "%).");
            return string.Join("\n", lines);
        }

        /// <summary>"Primary health 56k to 40.1m (+5,300%), Attack Speed 31.8% to 18.8% (-12%)": the biggest effects first.</summary>
        static string Drivers(List<StatEffect> effects, Func<StatEffect, double> pick, string none)
        {
            var top = effects.Where(e => Math.Abs(pick(e)) >= 0.05).OrderByDescending(e => Math.Abs(pick(e))).Take(4).ToList();
            if (top.Count == 0) return none + ".";
            return string.Join(", ", top.Select(e => Describe(e, null) + " (" + ItemDeltaText.Brief(pick(e)) + ")")) + ".";
        }

        static string Describe(StatEffect e, StatCard card)
        {
            if (e.IsPrimary && e.Detail != null) return "Weapon kind " + e.Detail;
            if (e.IsPrimary)
                return "Primary " + (e.Stat ?? "stat").ToLowerInvariant() + " " + Amount(e.Before) + " to " + Amount(e.After);
            return e.Stat + " " + Side(e.Before) + " to " + Side(e.After);
        }

        static string Side(double percent) { return Math.Abs(percent) < 1e-12 ? "none" : Num(percent) + "%"; }

        static string EstimateSentence(ItemDeltaResult r, bool damagePrimary)
        {
            string what = damagePrimary ? "damage" : "health";
            var clauses = new List<string>();
            if (Math.Abs(r.DpsChangeHigh - r.DpsChangeLow) > 0.05)
                clauses.Add("damage per second could be anywhere from " + ItemDeltaText.Signed(r.DpsChangeLow) + " to " + ItemDeltaText.Signed(r.DpsChangeHigh));
            if (Math.Abs(r.SurvivabilityChangeHigh - r.SurvivabilityChangeLow) > 0.05)
                clauses.Add("survivability could be anywhere from " + ItemDeltaText.Signed(r.SurvivabilityChangeLow) + " to " + ItemDeltaText.Signed(r.SurvivabilityChangeHigh));
            string range = clauses.Count == 0 ? "the result would hardly change" : string.Join(" and ", clauses);
            if (r.ShareMeasured)
                return "Estimate: the item you wear now gives about " + Num(r.AssumedShare * 100) + "% of your base " + what + " (measured on earlier Equips); if it gives a little more or less, "
                    + range + ". Skills are not simulated.";
            return "Estimate: your profile shows totals only, so the item you wear now is assumed to give about " + Num(r.AssumedShare * 100) + "% of your base " + what
                + "; if it gives more or less, " + range + ". Skills are not simulated.";
        }

        static string ItemName(ItemCard i)
        {
            string name = i.Name ?? "the item";
            if (!string.IsNullOrEmpty(i.Age) && !name.StartsWith("[", StringComparison.Ordinal)) name = "[" + i.Age + "] " + name;
            return i.Level > 0 ? name + " Lv." + i.Level : name;
        }

        internal static string Pct(double v) => (v >= 0 ? "+" : "-") + Math.Abs(v).ToString("0", CultureInfo.InvariantCulture) + "%";
        internal static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>Compact game-style amount: 226k, 1.22m, 83.5m.</summary>
        internal static string Amount(double v)
        {
            double a = Math.Abs(v);
            string[] suffix = { "", "k", "m", "b", "t", "q" };
            int i = 0;
            while (a >= 1000 && i < suffix.Length - 1) { a /= 1000; i++; }
            string s = a >= 100 ? a.ToString("0", CultureInfo.InvariantCulture) : a >= 10 ? a.ToString("0.#", CultureInfo.InvariantCulture) : a.ToString("0.##", CultureInfo.InvariantCulture);
            return (v < 0 ? "-" : "") + s + suffix[i];
        }
    }
}
