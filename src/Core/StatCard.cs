using System;
using System.Collections.Generic;

namespace AnvilAide.Core
{
    /// <summary>Whether a fighter's weapon attacks from range or in melee.</summary>
    public enum WeaponKind { Unknown, Ranged, Melee }

    /// <summary>
    /// A player's combat card as read from a profile popup (own "i" or an opponent), or from an
    /// uploaded screenshot. This is the shared shape between the screen readers (Game) and the
    /// simulator (Combat). Percentages are stored as written in the game (278 means +278%).
    /// </summary>
    public sealed class StatCard
    {
        public string Name { get; set; }
        public string ClanTag { get; set; }
        /// <summary>Displayed power ("339m" → 339e6). A label and an OCR sanity check, not a combat input.</summary>
        public double Power { get; set; }
        public int ForgeLevel { get; set; }
        /// <summary>"Total Damage" from the card header (already includes every bonus, the fairy included).</summary>
        public double TotalDamage { get; set; }
        /// <summary>"Total Health" from the card header.</summary>
        public double TotalHealth { get; set; }
        /// <summary>Canonical stat name (see <c>Vision.Parse.StatNames</c>) → percent as shown, e.g. "Critical Damage" → 278.</summary>
        public Dictionary<string, double> Stats { get; set; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Equipped active skills (0–3), pets (0–3) and whether a mount is equipped; used by the PvP HP multiplier.</summary>
        public int Skills { get; set; }
        public int Pets { get; set; }
        public bool Mount { get; set; }
        public WeaponKind Weapon { get; set; }
        /// <summary>The equipped fairy, when known (own card). Its bonus is already inside the stats above.</summary>
        public FairyEffect Fairy { get; set; }
        public DateTime CapturedUtc { get; set; }
        /// <summary>"own", "opponent", "screenshot" or "hypothetical".</summary>
        public string Source { get; set; }
        /// <summary>True when every value was read with confidence; false when anything was defaulted or guessed.</summary>
        public bool Complete { get; set; }

        public double Stat(string name) => Stats != null && Stats.TryGetValue(name, out double v) ? v : 0;

        public StatCard Clone()
        {
            var c = (StatCard)MemberwiseClone();
            c.Stats = new Dictionary<string, double>(Stats ?? new Dictionary<string, double>(), StringComparer.OrdinalIgnoreCase);
            c.Fairy = Fairy?.Clone();
            return c;
        }
    }

    /// <summary>
    /// A fairy's rule, e.g. Tira Lv. 9: "+9.5% Damage for every +10% Health you have equipped"
    /// → Gain "Damage" 9.5 per 10 of "Health". Lets a hypothetical card (a forged item swapped in)
    /// recompute the fairy's part of the stats.
    /// </summary>
    public sealed class FairyEffect
    {
        public string Name { get; set; }
        public int Level { get; set; }
        /// <summary>Stat the fairy grants ("Damage").</summary>
        public string GainStat { get; set; }
        /// <summary>Percent granted per step (9.5).</summary>
        public double GainPerStep { get; set; }
        /// <summary>Stat the steps are counted from ("Health"); null for a flat bonus.</summary>
        public string PerStat { get; set; }
        /// <summary>Percent of <see cref="PerStat"/> per step (10).</summary>
        public double StepSize { get; set; }
        /// <summary>The bonus the game showed ("Current Fairy Bonus: +47.5% Damage").</summary>
        public double ShownBonus { get; set; }
        public string RawText { get; set; }

        /// <summary>The bonus for a given value of <see cref="PerStat"/> (whole steps only, as the game counts).</summary>
        public double BonusFor(double perStatValue) =>
            PerStat == null || StepSize <= 0 ? GainPerStep : Math.Floor(perStatValue / StepSize + 1e-9) * GainPerStep;

        public FairyEffect Clone() => (FairyEffect)MemberwiseClone();
    }

    /// <summary>One equipment card from the forged-item popup (equipped or new).</summary>
    public sealed class ItemCard
    {
        public string Name { get; set; }
        /// <summary>Age in brackets, e.g. "Multiverse", "Space".</summary>
        public string Age { get; set; }
        public int Level { get; set; }
        /// <summary>Primary value: "1.22m Damage (ranged)" → PrimaryStat "Damage", 1.22e6, Weapon Ranged; armour gives "Health".</summary>
        public string PrimaryStat { get; set; }
        public double PrimaryValue { get; set; }
        public WeaponKind Weapon { get; set; }
        /// <summary>Substat lines, canonical name → percent.</summary>
        public Dictionary<string, double> Stats { get; set; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The game's own up/down arrow next to the primary value: +1 better, -1 worse, 0 none/unknown.</summary>
        public int GameArrow { get; set; }
        public bool IsNew { get; set; }
    }
}
