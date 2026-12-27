using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;

namespace AnvilAide.Tasks
{
    public enum GearAction
    {
        /// <summary>Tap Equip: the item makes the build stronger.</summary>
        Equip,
        /// <summary>Tap Sell: the item is not worth keeping.</summary>
        Sell,
        /// <summary>Tap nothing: the popup stays on screen for the owner (the comparison cannot be trusted).</summary>
        Leave
    }

    /// <summary>What <see cref="GearPolicy"/> decided and why (one sentence for the log and the "gear" history).</summary>
    public sealed class GearDecision
    {
        public GearAction Action;
        public string Reason = "";
        /// <summary>Combined change in strength, percent: (1 + damage per second %) x (1 + survivability %) - 1. 0 when there was no valid comparison.</summary>
        public double GainPercent;
        /// <summary>Most of the new item's substats are skill stats, which the combat model does not simulate.</summary>
        public bool SkillHeavy;

        public override string ToString() { return Action + ": " + Reason; }
    }

    /// <summary>
    /// "Auto forge gear that keeps you strong" (the owner, 2026-11-05): the pure decision for one forged item, from the combat model's
    /// <see cref="ItemDeltaResult"/> and the user's <see cref="ForgeOptions"/>. No input, no state.
    /// <list type="bullet">
    /// <item>A GREEN verdict (the Gear page's green pill: in the middle estimate neither damage per second nor survivability gets worse by more
    /// than half a percent and at least one improves) is equipped, whatever the band or the minimum gain say. Only the safety rules below stop
    /// it, and then the reason says why a green item was not equipped.</item>
    /// <item>Any other item: Equip only when it improves what <see cref="ForgeOptions.EquipFocus"/> asks for (combined damage x survivability by
    /// <see cref="ForgeOptions.MinGainPercent"/>; damage per second by <see cref="ForgeOptions.MinDpsGainPercent"/>; survivability by
    /// <see cref="ForgeOptions.MinSurvivabilityGainPercent"/>; or either one by its own minimum), AND damage per second drops by no more than
    /// <see cref="ForgeOptions.DpsLossLimit"/> and survivability by no more than <see cref="ForgeOptions.SurvivabilityLossLimit"/>, AND the same holds
    /// at the pessimistic end of the estimate's band (<see cref="ItemDeltaResult.DpsChangeLow"/> / <see cref="ItemDeltaResult.SurvivabilityChangeLow"/>:
    /// no loss in what was asked for, no loss beyond either maximum), AND the item does not give up a skill stat the worn one has (skill stats are not simulated).
    /// A central estimate that passes while the pessimistic end fails is <see cref="GearAction.Leave"/> ("may be stronger, the estimate cannot tell").
    /// Sell has no band rule: near-neutral items are sold.</item>
    /// <item>A substat outside what the game can roll (above the stat's maximum x 1.05, negative for any stat but Skill Cooldown) is a misread
    /// number: <see cref="GearAction.Leave"/>.</item>
    /// <item>A weapon of the other kind (ranged vs melee) follows <see cref="ForgeOptions.WeaponKindChange"/> ("sell" or "leave"); it is never
    /// equipped, whatever the numbers say (the estimate is much rougher across kinds and it changes the build). Only weapons carry a kind
    /// (gloves show a plain "Damage" line): a kind read on one card but not the other is a missed label, so such an item is never equipped.</item>
    /// <item>An invalid or unknown comparison, or a card that was not read completely, is <see cref="GearAction.Leave"/>: never sell or
    /// equip blind.</item>
    /// <item>Everything else is sold.</item>
    /// </list>
    /// The combat model ignores skill damage and skill cooldown, so those stats never count; the reason says so when an item's value is
    /// mostly skill stats.
    /// </summary>
    public static class GearPolicy
    {
        public static GearDecision Decide(ItemDeltaResult d, ItemCard equipped, ItemCard candidate, ForgeOptions opt)
        {
            if (opt == null) opt = new ForgeOptions();
            var inv = CultureInfo.InvariantCulture;

            // A green verdict (neither number gets worse, one improves: the Gear page's green pill) is equipped. When a safety rule stops that,
            // the reason says so, so the Gear page can explain why a green item was left.
            bool validDelta = d != null && d.Hypothetical != null && Finite(d.DpsChangePercent) && Finite(d.SurvivabilityChangePercent)
                && d.DpsChangePercent > -100 && d.SurvivabilityChangePercent > -100;
            bool green = validDelta && IsGreen(d.DpsChangePercent, d.SurvivabilityChangePercent);
            string greenNote = green ? "it looks better (damage " + Signed(d.DpsChangePercent) + ", survivability " + Signed(d.SurvivabilityChangePercent) + ") but is not equipped because " : "";

            string unreadable = CardProblem(equipped, "equipped item") ?? CardProblem(candidate, "new item");
            if (unreadable != null) return Leave(greenNote + unreadable + ".");
            if (!string.Equals(equipped.PrimaryStat, candidate.PrimaryStat, StringComparison.OrdinalIgnoreCase))
                return Leave(greenNote + "the two items show different primary stats (" + equipped.PrimaryStat + " and " + candidate.PrimaryStat + "), so one was probably misread.");

            string misread = MisreadSuspicion(equipped, candidate);
            if (misread != null) return Leave(greenNote + misread + ".");
            string impossible = ImpossibleRoll(equipped, "equipped item") ?? ImpossibleRoll(candidate, "new item");
            if (impossible != null) return Leave(greenNote + impossible + ".");

            if (d == null || d.Hypothetical == null || !Finite(d.DpsChangePercent) || !Finite(d.SurvivabilityChangePercent)
                || d.DpsChangePercent <= -100 || d.SurvivabilityChangePercent <= -100)
                return Leave((d != null && !string.IsNullOrEmpty(d.Explanation) ? d.Explanation : "the combat model could not compare the two items").TrimEnd('.') + ".");

            double dps = d.DpsChangePercent, surv = d.SurvivabilityChangePercent;
            double gain = ((1 + dps / 100.0) * (1 + surv / 100.0) - 1) * 100.0;
            bool skillHeavy = SkillHeavy(candidate);
            string numbers = "damage " + Signed(dps) + ", survivability " + Signed(surv) + ", together " + Signed(gain);
            string skillNote = skillHeavy ? " Most of its value is skill damage or cooldown, which the combat model does not count." : "";

            // Only ranged weapons say "(ranged)"; melee weapons and gloves show a plain "Damage" line. The popup reader turns an unlabelled Damage card
            // next to a ranged one into melee (Readers.InferWeaponKinds), so both without a kind is no weapon question, and one kind against an
            // unknown is left (a card built elsewhere, or a label the reader could not place).
            bool kindKnown = (candidate.Weapon != WeaponKind.Unknown) == (equipped.Weapon != WeaponKind.Unknown);
            bool kindChange = candidate.Weapon != WeaponKind.Unknown && equipped.Weapon != WeaponKind.Unknown && candidate.Weapon != equipped.Weapon;
            bool leaveKindChange = string.Equals(opt.WeaponKindChange, "leave", StringComparison.OrdinalIgnoreCase);

            if (kindChange)
            {
                string what = candidate.Weapon.ToString().ToLowerInvariant() + " weapon instead of " + equipped.Weapon.ToString().ToLowerInvariant();
                string greenKind = green ? ", although the estimate says it is better" : "";
                if (leaveKindChange) return Result(GearAction.Leave, "a " + what + " is not equipped automatically" + greenKind + " (" + numbers + ").", gain, skillHeavy);
                return Result(GearAction.Sell, "a " + what + " is not equipped automatically" + greenKind + " (" + numbers + ")." + skillNote, gain, skillHeavy);
            }

            if (green)
            {
                // Green: the middle estimate gets worse in neither number and better in at least one. That is equipped, whatever the band says
                // (the pessimistic end of the band no longer stops it) and whatever the minimum gain is. Only a reading doubt or a lost skill line stops it.
                if (!kindKnown)
                    return Result(GearAction.Leave, "it looks better but is not equipped because the weapon type (ranged or melee) was not read on both items (" + numbers + ").", gain, skillHeavy);
                string lostSkill = LostSkillStat(equipped, candidate, opt);
                if (lostSkill != null)
                    return Result(GearAction.Leave, "it looks better but is not equipped because " + lostSkill + " (" + numbers + ").", gain, skillHeavy);
                return Result(GearAction.Equip, numbers + " (better: neither gets worse and one improves)." + skillNote, gain, skillHeavy);
            }

            string focus = EquipFocusIds.Normalize(opt.EquipFocus);
            double minAll = Limit(opt.MinGainPercent, 1), minDps = Limit(opt.MinDpsGainPercent, 1), minSurv = Limit(opt.MinSurvivabilityGainPercent, 1);
            double maxDps = Limit(opt.DpsLossLimit(), 10), maxSurv = Limit(opt.SurvivabilityLossLimit(), 10);
            bool dpsEnough = dps >= minDps, survEnough = surv >= minSurv;
            bool enough = focus == EquipFocusIds.Dps ? dpsEnough
                : focus == EquipFocusIds.Survivability ? survEnough
                : focus == EquipFocusIds.Either ? dpsEnough || survEnough
                : gain >= minAll;
            bool lossOk = dps >= -maxDps && surv >= -maxSurv;
            if (enough && lossOk)
            {
                if (!kindKnown)
                    return Result(GearAction.Leave, "the weapon type (ranged or melee) was not read on both items, so it is not equipped blind (" + numbers + ").", gain, skillHeavy);

                // The estimate is a band (the item's share of the base is unknown). An Equip replaces the worn item, so it needs the pessimistic end
                // of the band to hold up too: no loss in what the setting asks for (combined, damage, survivability, or either one that qualified) and
                // no loss beyond either maximum. Sell has no such rule (near-neutral items are sold).
                double dpsLow = Math.Min(Finite(d.DpsChangeLow) ? d.DpsChangeLow : dps, dps), dpsHigh = Math.Max(Finite(d.DpsChangeHigh) ? d.DpsChangeHigh : dps, dps);
                double survLow = Math.Min(Finite(d.SurvivabilityChangeLow) ? d.SurvivabilityChangeLow : surv, surv), survHigh = Math.Max(Finite(d.SurvivabilityChangeHigh) ? d.SurvivabilityChangeHigh : surv, surv);
                double gainLow = ((1 + dpsLow / 100.0) * (1 + survLow / 100.0) - 1) * 100.0, gainHigh = ((1 + dpsHigh / 100.0) * (1 + survHigh / 100.0) - 1) * 100.0;
                bool targetLow = focus == EquipFocusIds.Dps ? dpsLow < 0
                    : focus == EquipFocusIds.Survivability ? survLow < 0
                    : focus == EquipFocusIds.Either ? !((dpsEnough && dpsLow >= 0) || (survEnough && survLow >= 0))
                    : gainLow < 0;
                if (targetLow || dpsLow < -maxDps || survLow < -maxSurv)
                    return Result(GearAction.Leave, "may be stronger, the estimate cannot tell: " + Signed(gainLow) + " to " + Signed(gainHigh) + " together depending on how much of your base the worn item supplies (damage "
                        + Signed(dpsLow) + " to " + Signed(dpsHigh) + ", survivability " + Signed(survLow) + " to " + Signed(survHigh) + "; middle estimate " + numbers + ").", gain, skillHeavy);

                // The combat model counts no skill stats: an Equip that gives up a skill line the worn item has is not judged on the numbers alone.
                string lost = LostSkillStat(equipped, candidate, opt);
                if (lost != null)
                    return Result(GearAction.Leave, lost + " (" + numbers + ").", gain, skillHeavy);
                string target = focus == EquipFocusIds.Dps ? "damage per second up at least " + Pct(minDps)
                    : focus == EquipFocusIds.Survivability ? "survivability up at least " + Pct(minSurv)
                    : focus == EquipFocusIds.Either ? (dpsEnough ? "damage per second up at least " + Pct(minDps) : "survivability up at least " + Pct(minSurv))
                    : "at least " + Pct(minAll) + " stronger";
                string limits = maxDps == maxSurv ? "nothing lost beyond " + Pct(maxDps) : "damage lost no more than " + Pct(maxDps) + ", survivability no more than " + Pct(maxSurv);
                return Result(GearAction.Equip, numbers + " (" + target + ", " + limits + ")." + skillNote, gain, skillHeavy);
            }

            if (!kindKnown && leaveKindChange)
                return Result(GearAction.Leave, "the weapon type (ranged or melee) was not read on both items (" + numbers + ").", gain, skillHeavy);

            string why;
            if (!enough)
            {
                string dpsShort = dps < 0 ? "less damage per second" : "damage per second rises by less than " + Pct(minDps);
                string survShort = surv < 0 ? "less survivability" : "survivability rises by less than " + Pct(minSurv);
                why = focus == EquipFocusIds.Dps ? dpsShort
                    : focus == EquipFocusIds.Survivability ? survShort
                    : focus == EquipFocusIds.Either ? "neither is enough: " + dpsShort + ", " + survShort
                    : gain < 0 ? "weaker overall" : "stronger by less than " + Pct(minAll) + " together";
            }
            else why = dps < -maxDps ? "damage drops by more than " + Pct(maxDps) : "survivability drops by more than " + Pct(maxSurv);
            return Result(GearAction.Sell, why + " (" + numbers + ")." + skillNote, gain, skillHeavy);
        }

        /// <summary>
        /// <see cref="Decide(ItemDeltaResult, ItemCard, ItemCard, ForgeOptions)"/>, then checked against the player's ordered stat goals (the owner, 2026-11-19:
        /// "Deciding what gear to keep could always check against this, too"). Goal points come from <see cref="GoalScore.ItemSwapPoints"/>; strength is the
        /// combat model's change as <see cref="GoalScore.StrengthPoints"/> x <see cref="GoalOptions.StrengthWeight"/>.
        /// <list type="bullet">
        /// <item>An Equip whose goal loss is larger than its strength gain (goal points + weighted strength below 0) is sold instead, and the reason names the goals it set back.</item>
        /// <item>A Sell whose goal gain plus weighted strength reaches <see cref="GoalOptions.GearMinPoints"/> is equipped instead, but only with every safety rule an Equip
        /// needs: the same weapon kind read on both items, no skill stat lost, damage and survivability losses within the Auto forge gear limits at the middle and the
        /// pessimistic end of the estimate.</item>
        /// <item>A Leave stays a Leave. No goals, no own card or <see cref="GoalOptions.UseForGear"/> off: the plain decision.</item>
        /// </list>
        /// </summary>
        public static GearDecision Decide(ItemDeltaResult d, ItemCard equipped, ItemCard candidate, ForgeOptions opt, GoalOptions goals, StatCard card)
        {
            GearDecision basic = Decide(d, equipped, candidate, opt);
            if (goals == null || !goals.UseForGear || goals.Goals == null || goals.Goals.Count == 0 || card == null || basic.Action == GearAction.Leave) return basic;
            if (d == null || !Finite(d.DpsChangePercent) || !Finite(d.SurvivabilityChangePercent)) return basic;
            if (opt == null) opt = new ForgeOptions();
            List<GoalProgress> progress;
            double points = GoalScore.ItemSwapPoints(goals, card, equipped, candidate, out progress);
            if (Math.Abs(points) < 0.01) return basic;
            double dps = d.DpsChangePercent, surv = d.SurvivabilityChangePercent;
            double strength = GoalScore.Strength(dps, surv);
            double total = points + goals.StrengthWeight * GoalScore.StrengthPoints(dps, surv);
            string moved = GoalScore.DescribeChanges(progress);
            string tally = "goals " + SignedPoints(points) + ", strength " + Signed(strength) + ", together " + SignedPoints(total);

            if (basic.Action == GearAction.Equip && points < 0 && total < 0)
                return Result(GearAction.Sell, "stronger on its own (" + basic.Reason.TrimEnd('.') + ") but it sets your goals back more than it adds: " + moved + " (" + tally + ").", basic.GainPercent, basic.SkillHeavy);

            if (basic.Action == GearAction.Sell && points > 0 && total >= goals.GearMinPoints)
            {
                bool kindKnown = (candidate.Weapon != WeaponKind.Unknown) == (equipped.Weapon != WeaponKind.Unknown);
                bool kindChange = candidate.Weapon != WeaponKind.Unknown && equipped.Weapon != WeaponKind.Unknown && candidate.Weapon != equipped.Weapon;
                if (!kindKnown || kindChange) return basic;
                if (LostSkillStat(equipped, candidate, opt) != null) return basic;
                double maxDps = Limit(opt.DpsLossLimit(), 10), maxSurv = Limit(opt.SurvivabilityLossLimit(), 10);
                double dpsLow = Math.Min(Finite(d.DpsChangeLow) ? d.DpsChangeLow : dps, dps), survLow = Math.Min(Finite(d.SurvivabilityChangeLow) ? d.SurvivabilityChangeLow : surv, surv);
                if (dps < -maxDps || surv < -maxSurv || dpsLow < -maxDps || survLow < -maxSurv) return basic;
                string limits = maxDps == maxSurv ? "nothing lost beyond " + Pct(maxDps) : "damage lost no more than " + Pct(maxDps) + ", survivability no more than " + Pct(maxSurv);
                return Result(GearAction.Equip, "it moves your goals: " + moved + " (" + tally + "; damage " + Signed(dps) + ", survivability " + Signed(surv) + ", " + limits + ").",
                    ((1 + dps / 100.0) * (1 + surv / 100.0) - 1) * 100.0, basic.SkillHeavy);
            }
            return basic;
        }

        static string SignedPoints(double v) { return (v >= 0 ? "+" : "-") + Math.Abs(v).ToString("0.#", CultureInfo.InvariantCulture) + " points"; }

        static double Limit(double v, double fallback) { return Finite(v) ? v : fallback; }

        static string Pct(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture) + "%"; }

        /// <summary>
        /// The Gear page's green pill (ItemDelta's ItemVerdict.Equip): neither damage per second nor survivability is worse than half a percent
        /// and at least one is better than half a percent.
        /// </summary>
        public static bool IsGreen(double dpsPercent, double survPercent)
        {
            const double eps = 0.5;
            bool up = dpsPercent > eps || survPercent > eps, down = dpsPercent < -eps || survPercent < -eps;
            return up && !down;
        }

        /// <summary>Why a card cannot be decided on, or null when it holds a name, a primary stat and a value.</summary>
        static string CardProblem(ItemCard c, string which)
        {
            if (c == null) return "the " + which + " was not read";
            if (string.IsNullOrEmpty(c.PrimaryStat) || !(c.PrimaryValue > 0) || double.IsInfinity(c.PrimaryValue)) return "the " + which + "'s primary stat was not read completely";
            return null;
        }

        /// <summary>
        /// Cross-checks the two readings against what the popup itself shows, so a garbled OCR line never decides a sale or an equip:
        /// the game's own up/down arrow beside each primary value must agree with the values that were read, and a card with substat lines
        /// next to a card with none means one side's lines were missed (the model would then see every substat lost or gained).
        /// Returns why the reading cannot be trusted, or null.
        /// </summary>
        static string MisreadSuspicion(ItemCard equipped, ItemCard candidate)
        {
            double e = equipped.PrimaryValue, n = candidate.PrimaryValue;
            if ((candidate.GameArrow > 0 && !(n > e)) || (candidate.GameArrow < 0 && !(n < e))
                || (equipped.GameArrow > 0 && !(e > n)) || (equipped.GameArrow < 0 && !(e < n)))
                return "the game's own arrow beside the main stat disagrees with the numbers that were read (" + e.ToString("R", CultureInfo.InvariantCulture) + " and " + n.ToString("R", CultureInfo.InvariantCulture) + "), so one was misread";
            int eq = equipped.Stats == null ? 0 : equipped.Stats.Count, nw = candidate.Stats == null ? 0 : candidate.Stats.Count;
            if ((eq == 0) != (nw == 0))
                return "the substats of only one of the two items were read (" + eq + " and " + nw + " lines), so the comparison would be blind";
            return null;
        }

        /// <summary>Roll ranges may be exceeded by this much (display rounding, a range from an older game version) before a value counts as a misread.</summary>
        const double RangeTolerance = 1.05;

        /// <summary>
        /// A substat value outside what the game can roll (above the stat's maximum x 1.05, or negative for any stat but Skill Cooldown) is a misread
        /// number (a dropped decimal point, a lost sign): the item is not decided on. Null when every line is a possible roll.
        /// </summary>
        internal static bool ImpossibleRoll(ItemCard c) { return ImpossibleRoll(c, "") != null; }

        static string ImpossibleRoll(ItemCard c, string which)
        {
            if (c == null || c.Stats == null) return null;
            foreach (var kv in c.Stats)
            {
                StatRange r = StatRanges.Get(kv.Key);
                if (r == null) continue;
                double v = kv.Value;
                bool cooldown = string.Equals(r.Stat, "Skill Cooldown", StringComparison.OrdinalIgnoreCase);
                if (Finite(v) && !(v < 0 && !cooldown) && Math.Abs(v) <= r.Max * RangeTolerance) continue;
                return "the " + which + "'s " + r.Stat + " line (" + (Finite(v) ? Signed(v) : "?") + ") is not a value the game can roll (up to " + r.Max.ToString("0.##", CultureInfo.InvariantCulture) + "%), so a number was misread";
            }
            return null;
        }

        /// <summary>
        /// The skill stat (Skill Damage, Skill Cooldown) the worn item has and the candidate lacks or has less of, as a sentence, or null. The combat
        /// model does not count skill stats, so an Equip must not silently give one up.
        /// </summary>
        static string LostSkillStat(ItemCard equipped, ItemCard candidate, ForgeOptions opt)
        {
            // "ignore" (the default since 0.6.20): skill stats are not simulated, so the item is judged on damage and survivability alone
            if (opt == null || !string.Equals(opt.SkillStatLoss, "leave", StringComparison.OrdinalIgnoreCase)) return null;
            if (equipped == null || equipped.Stats == null) return null;
            foreach (var kv in equipped.Stats)
            {
                if (kv.Key == null || kv.Key.IndexOf("skill", StringComparison.OrdinalIgnoreCase) < 0 || !(Math.Abs(kv.Value) > 0)) continue;
                double have;
                if (candidate == null || candidate.Stats == null || !candidate.Stats.TryGetValue(kv.Key, out have)) have = 0;
                if (Math.Abs(have) + 1e-9 >= Math.Abs(kv.Value)) continue;
                double lost = Math.Abs(kv.Value) - Math.Abs(have);
                return "it would lose " + kv.Key + " " + Signed(kv.Value < 0 ? -lost : lost) + ", which the estimate does not count";
            }
            return null;
        }

        /// <summary>More than half of the item's substat lines are skill stats (skill damage, skill cooldown).</summary>
        public static bool SkillHeavy(ItemCard c)
        {
            if (c == null || c.Stats == null || c.Stats.Count == 0) return false;
            int skill = c.Stats.Count(kv => kv.Key != null && kv.Key.IndexOf("skill", StringComparison.OrdinalIgnoreCase) >= 0 && Math.Abs(kv.Value) > 0);
            return skill > 0 && skill * 2 > c.Stats.Count;
        }

        static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        static string Signed(double v) { return (v >= 0 ? "+" : "-") + Math.Abs(v).ToString("0.#", CultureInfo.InvariantCulture) + "%"; }

        static GearDecision Leave(string reason) { return new GearDecision { Action = GearAction.Leave, Reason = reason }; }

        static GearDecision Result(GearAction action, string reason, double gain, bool skillHeavy)
        {
            return new GearDecision { Action = action, Reason = reason, GainPercent = gain, SkillHeavy = skillHeavy };
        }
    }
}
