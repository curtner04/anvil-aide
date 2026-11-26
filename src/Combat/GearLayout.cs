using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    /// <summary>One line of the Gear page's comparison table: a stat with what it is now, with the new item, and what that does.</summary>
    public sealed class GearLayoutRow
    {
        /// <summary><see cref="GearLayout.DpsGroup"/>, <see cref="GearLayout.SurvGroup"/> or <see cref="GearLayout.NoEffectGroup"/>.</summary>
        public string Group;
        public string Stat;
        public string Now;
        public string With;
        /// <summary>The effect that puts the row in its group, percent (0 in the no-effect group).</summary>
        public double Effect;
        /// <summary>"+3.8%" for the group's effect, or the reason a stat does nothing.</summary>
        public string EffectText;
        /// <summary>The smaller effect on the other measure, as "also +5.0% survivability"; null when it has none.</summary>
        public string Also;
        public bool IsPrimary;
    }

    /// <summary>
    /// The Gear page's "Last forged item" laid out to be read at a glance (the owner, 2026-11-19, of the old paragraph: "This is a large block of text that
    /// needs to be easier to read"): one verdict line, the level change, the stat changes grouped under Damage per second and Survivability (each
    /// stat once), one totals line and one footnote holding every caveat once. Pure text from an <see cref="ItemDeltaResult"/>; no UI types.
    /// </summary>
    public static class GearLayout
    {
        public const string DpsGroup = "Damage per second", SurvGroup = "Survivability", NoEffectGroup = "No effect";
        const double Eps = 0.5, EffectEps = 0.05;
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        /// <summary>"Equip it: about 10% tougher and 4% more damage." The verdict in one line.</summary>
        public static string Headline(ItemDeltaResult r)
        {
            if (r == null) return null;
            if (r.Hypothetical == null) return r.Summary;
            double dps = r.DpsChangePercent, surv = r.SurvivabilityChangePercent;
            bool dUp = dps > Eps, dDown = dps < -Eps, sUp = surv > Eps, sDown = surv < -Eps;
            if (!dUp && !dDown && !sUp && !sDown) return "Almost no difference: your damage and survivability barely move.";
            string s = sUp ? (surv >= 100 ? ItemDeltaText.Multiple(surv) + " as tough" : Rounded(surv) + "% tougher") : sDown ? Rounded(-surv) + "% less tough" : null;
            string d = dUp ? (dps >= 100 ? ItemDeltaText.Multiple(dps) + " the damage" : Rounded(dps) + "% more damage") : dDown ? Rounded(-dps) + "% less damage" : null;
            bool good = dUp || sUp, bad = dDown || sDown;
            string prefix = good && bad ? "A trade-off" : good ? "Equip it" : "Keep yours";
            if (s != null && d != null) return prefix + ": about " + (good && bad ? (dUp ? d + " but " + s : s + " but " + d) : s + " and " + d) + ".";
            return prefix + ": about " + (s ?? d) + ", with about the same " + (s == null ? "survivability" : "damage") + ".";
        }

        /// <summary>"Lv.46 → Lv.73" for the same item at a new level, else "Replaces Space Pistol Lv.115". Null without the equipped item.</summary>
        public static string Swap(ItemCard equipped, ItemCard candidate)
        {
            if (equipped == null || candidate == null) return null;
            bool sameName = !string.IsNullOrEmpty(equipped.Name) && string.Equals(equipped.Name, candidate.Name, StringComparison.OrdinalIgnoreCase);
            string eqLevel = equipped.Level > 0 ? "Lv." + equipped.Level : null, nwLevel = candidate.Level > 0 ? "Lv." + candidate.Level : null;
            if (sameName && eqLevel != null && nwLevel != null) return eqLevel + " → " + nwLevel;
            string name = string.IsNullOrEmpty(equipped.Name) ? "your equipped item" : equipped.Name;
            return "Replaces " + name + (eqLevel != null ? " " + eqLevel : "") + (nwLevel != null && eqLevel != null && nwLevel != eqLevel ? "  (" + eqLevel + " → " + nwLevel + ")" : "");
        }

        /// <summary>
        /// The stat lines, the primary stat first and then every substat on either item, each once: in the group of its larger effect, biggest effects
        /// first, and the stats that change nothing last with the reason.
        /// </summary>
        public static List<GearLayoutRow> Rows(ItemDeltaResult r, ItemCard equipped, ItemCard candidate)
        {
            var rows = new List<GearLayoutRow>();
            if (candidate == null) return rows;
            List<StatEffect> effects = r == null ? new List<StatEffect>() : (r.Effects ?? new List<StatEffect>());

            double eqP = equipped == null ? 0 : equipped.PrimaryValue, nwP = candidate.PrimaryValue;
            string pName = string.IsNullOrEmpty(candidate.PrimaryStat) ? "Primary" : candidate.PrimaryStat;
            StatEffect pe = effects.FirstOrDefault(e => e.IsPrimary);
            string pLabel = pName + (candidate.Weapon != WeaponKind.Unknown ? " (" + candidate.Weapon.ToString().ToLowerInvariant() + ")" : "");
            if (pe != null && pe.Detail != null) pLabel += ", " + pe.Detail;
            rows.Add(Make(pLabel, equipped == null ? "?" : ItemDelta.Amount(eqP), ItemDelta.Amount(nwP), pe, true, r != null));

            var names = new List<string>();
            if (equipped != null && equipped.Stats != null) names.AddRange(equipped.Stats.Keys);
            if (candidate.Stats != null) names.AddRange(candidate.Stats.Keys.Where(n => !names.Contains(n, StringComparer.OrdinalIgnoreCase)));
            foreach (string n in names)
            {
                double a = 0, b = 0;
                if (equipped != null && equipped.Stats != null) equipped.Stats.TryGetValue(n, out a);
                if (candidate.Stats != null) candidate.Stats.TryGetValue(n, out b);
                StatEffect e = effects.FirstOrDefault(x => !x.IsPrimary && string.Equals(x.Stat, n, StringComparison.OrdinalIgnoreCase));
                rows.Add(Make(n, Side(a), Side(b), e, false, r != null));
            }

            // Effects the model found on a stat neither item lists (Health through a fairy bonus, for example) still get their line.
            foreach (StatEffect e in effects.Where(x => !x.IsPrimary && x.HasEffect && !names.Contains(x.Stat, StringComparer.OrdinalIgnoreCase)))
                rows.Add(Make(e.Stat, Side(e.Before), Side(e.After), e, false, true));

            int Order(string g) { return g == DpsGroup ? 0 : g == SurvGroup ? 1 : 2; }
            return rows.Select((row, i) => new { row, i })
                .OrderBy(x => Order(x.row.Group)).ThenByDescending(x => x.row.Group == NoEffectGroup ? 0 : Math.Abs(x.row.Effect)).ThenBy(x => x.i)
                .Select(x => x.row).ToList();
        }

        static GearLayoutRow Make(string stat, string now, string with, StatEffect e, bool primary, bool compared)
        {
            var row = new GearLayoutRow { Stat = stat, Now = now, With = with, IsPrimary = primary };
            if (e == null || !e.HasEffect)
            {
                row.Group = NoEffectGroup;
                row.EffectText = e != null && e.Note != null ? e.Note : compared ? "no change" : "not compared";
                return row;
            }
            bool dpsMain = Math.Abs(e.DpsChangePercent) >= Math.Abs(e.SurvivabilityChangePercent);
            row.Group = dpsMain ? DpsGroup : SurvGroup;
            row.Effect = dpsMain ? e.DpsChangePercent : e.SurvivabilityChangePercent;
            row.EffectText = ItemDeltaText.Signed(row.Effect);
            double other = dpsMain ? e.SurvivabilityChangePercent : e.DpsChangePercent;
            if (Math.Abs(other) >= EffectEps) row.Also = "also " + ItemDeltaText.Signed(other) + (dpsMain ? " survivability" : " damage per second");
            return row;
        }

        /// <summary>"Damage 97.6m → 113m · Health 346m → 363m · Tira bonus +28.5% → +38% · PvP win chance 5.27% → 7.4%".</summary>
        public static string Totals(ItemDeltaResult r, string fairyName)
        {
            if (r == null || r.Hypothetical == null) return null;
            var parts = new List<string>
            {
                "Damage " + ItemDelta.Amount(r.TotalDamageBefore) + " → " + ItemDelta.Amount(r.TotalDamageAfter),
                "Health " + ItemDelta.Amount(r.TotalHealthBefore) + " → " + ItemDelta.Amount(r.TotalHealthAfter)
            };
            if (Math.Abs(r.FairyBonusAfter - r.FairyBonusBefore) > 1e-9)
                parts.Add((string.IsNullOrEmpty(fairyName) ? "Fairy" : fairyName) + " bonus +" + ItemDelta.Num(r.FairyBonusBefore) + "% → +" + ItemDelta.Num(r.FairyBonusAfter) + "%");
            if (r.WinProbabilityBefore.HasValue && r.WinProbabilityAfter.HasValue)
                parts.Add("PvP win chance " + ItemDelta.Num(r.WinProbabilityBefore.Value * 100) + "% → " + ItemDelta.Num(r.WinProbabilityAfter.Value * 100) + "%");
            return string.Join("  ·  ", parts);
        }

        /// <summary>
        /// Every caveat once: the estimate (assumed share and range, skills not simulated), the comparison's warnings, and that the changes are measured
        /// one at a time. Sentences said twice are dropped.
        /// </summary>
        public static string Footnote(ItemDeltaResult r)
        {
            if (r == null) return null;
            var sentences = new List<string>();
            if (r.Estimate && !string.IsNullOrEmpty(r.EstimateNote)) sentences.Add(r.EstimateNote.Trim());
            if (r.Warnings != null) sentences.AddRange(r.Warnings.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w.Trim()));
            if (r.Effects != null && r.Effects.Count(e => e.HasEffect) > 1) sentences.Add("Each change is measured on its own, so they do not add up exactly.");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var kept = sentences.Where(x => seen.Add(x.TrimEnd('.'))).Select(x => x.EndsWith(".", StringComparison.Ordinal) ? x : x + ".").ToList();
            return kept.Count == 0 ? null : string.Join(" ", kept);
        }

        static string Side(double percent) { return Math.Abs(percent) < 1e-12 ? "-" : ItemDelta.Num(Math.Round(percent, 2)) + "%"; }

        static string Rounded(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v) || Math.Abs(v) > 1e12) return "a huge";
            return Math.Abs(v) >= 1000 ? Math.Round(v).ToString("N0", C) : Math.Round(v).ToString("0", C);
        }
    }
}
