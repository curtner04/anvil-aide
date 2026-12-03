using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AnvilAide.Core
{
    /// <summary>
    /// One owned pet as read from its info popup on the Pets page (live 2026-11-19, research\live-w19): "[Epic] Tiger", a flat damage and health
    /// value ("1.3m Damage", "3.42m Health") and two substat lines ("+14.3% melee Damage", "+15.6% Skill Damage"). The flat values are added to the
    /// fighter's base before the Damage and Health percentages multiply it; the substat lines add to the profile's stat lines.
    /// </summary>
    public sealed class PetCard
    {
        /// <summary>"Common", "Rare", "Epic", "Legendary", ... as the bracket says; null when not read.</summary>
        public string Rarity { get; set; }
        /// <summary>"Tiger", "Saber Tooth"; may carry an OCR slip ("Scoroior"). A label only: pets are told apart by <see cref="Signature"/>.</summary>
        public string Name { get; set; }
        /// <summary>The "Lv. N" under the icon; null for an equipped pet (its icon says "Equipped" instead) or when not read.</summary>
        public int? Level { get; set; }
        /// <summary>Flat damage ("1.3m Damage" = 1.3e6).</summary>
        public double Damage { get; set; }
        /// <summary>Flat health ("3.42m Health").</summary>
        public double Health { get; set; }
        /// <summary>The two substat lines, canonical name to percent (Skill Cooldown negative, as shown).</summary>
        public Dictionary<string, double> Stats { get; set; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The popup offered Remove (red): this pet is one of the three equipped now.</summary>
        public bool Equipped { get; set; }
        /// <summary>The popup's lock (0.5.5): true locked, false unlocked, null not read (older scans, or the icon was not clear).</summary>
        public bool? Locked { get; set; }
        /// <summary>Position in the scan, 0 = first tile of the grid (the game lists the equipped pets first).</summary>
        public int Index { get; set; }

        public double Stat(string name) { double v; return Stats != null && name != null && Stats.TryGetValue(name, out v) ? v : 0; }

        /// <summary>"[Epic] Tiger".</summary>
        public string Label() { return "[" + (Rarity ?? "?") + "] " + (string.IsNullOrWhiteSpace(Name) ? "pet" : Name.Trim()); }

        /// <summary>
        /// Everything the popup shows that matters for a choice: rarity, flat values and the substat lines (not the name, which OCR may spell
        /// differently, and not the level, which an equipped pet hides). Two pets with the same signature are interchangeable.
        /// </summary>
        public string Signature()
        {
            var inv = CultureInfo.InvariantCulture;
            string stats = string.Join(",", (Stats ?? new Dictionary<string, double>()).OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kv => kv.Key.ToLowerInvariant() + "=" + Math.Round(kv.Value, 2).ToString("0.##", inv)));
            return (Rarity ?? "").ToLowerInvariant() + "|" + Round3(Damage) + "|" + Round3(Health) + "|" + stats;
        }

        /// <summary>"[Epic] Tiger: 1.3m damage, 3.42m health, +14.3% Melee Damage, +15.6% Skill Damage".</summary>
        public string Describe()
        {
            var parts = new List<string> { Short(Damage) + " damage", Short(Health) + " health" };
            if (Stats != null) parts.AddRange(Stats.Select(kv => (kv.Value >= 0 ? "+" : "") + kv.Value.ToString("0.##", CultureInfo.InvariantCulture) + "% " + kv.Key));
            return Label() + ": " + string.Join(", ", parts);
        }

        public PetCard Clone()
        {
            var c = (PetCard)MemberwiseClone();
            c.Stats = new Dictionary<string, double>(Stats ?? new Dictionary<string, double>(), StringComparer.OrdinalIgnoreCase);
            return c;
        }

        static string Round3(double v) { return v.ToString("G3", CultureInfo.InvariantCulture); }

        /// <summary>1.3e6 as "1.3m", 435000 as "435k".</summary>
        public static string Short(double v)
        {
            var inv = CultureInfo.InvariantCulture;
            double a = Math.Abs(v);
            if (a >= 1e12) return (v / 1e12).ToString("0.##", inv) + "t";
            if (a >= 1e9) return (v / 1e9).ToString("0.##", inv) + "b";
            if (a >= 1e6) return (v / 1e6).ToString("0.##", inv) + "m";
            if (a >= 1e3) return (v / 1e3).ToString("0.#", inv) + "k";
            return v.ToString("0", inv);
        }
    }

    /// <summary>
    /// One entry of the player's ordered goal list (the owner, 2026-11-19: "target 100% crit, then 100% double, then 400% attack speed"): a stat and the
    /// total the player wants it to reach. The first goal counts most; see <c>Combat.GoalScore</c>.
    /// </summary>
    public sealed class StatGoal
    {
        /// <summary>Canonical stat name (<c>Vision.Parse.StatNames</c>).</summary>
        public string Stat { get; set; }
        /// <summary>The total wanted, in percent as the profile shows it (Skill Cooldown as a positive number: 20 means -20%).</summary>
        public double Target { get; set; }

        public StatGoal Clone() { return (StatGoal)MemberwiseClone(); }
        public override string ToString() { return (Stat ?? "?") + " " + Target.ToString("0.##", CultureInfo.InvariantCulture) + "%"; }
    }

    /// <summary>One goal before and after a change (a pet set, an item swap).</summary>
    public sealed class GoalProgress
    {
        public string Stat { get; set; }
        public double Target { get; set; }
        /// <summary>How much this goal counts: 1 for the first, then the goal step to the power of its place.</summary>
        public double Weight { get; set; }
        /// <summary>The total now (percent, Skill Cooldown as a positive number).</summary>
        public double Before { get; set; }
        public double After { get; set; }
        /// <summary>Goal points before and after: Weight x 100 x min(total, target) / target.</summary>
        public double PointsBefore { get; set; }
        public double PointsAfter { get; set; }
    }

    /// <summary>A set of up to three pets and what it does.</summary>
    public sealed class PetPlanOption
    {
        /// <summary><see cref="PetCard.Index"/> of each pet in the set.</summary>
        public List<int> Indexes { get; set; } = new List<int>();
        /// <summary><see cref="PetCard.Describe"/> of each pet.</summary>
        public List<string> Pets { get; set; } = new List<string>();
        /// <summary>Sum of the goal points (0 when there are no goals).</summary>
        public double GoalPoints { get; set; }
        /// <summary>Combined strength change against the pets equipped now, percent: sqrt((1 + damage per second %) x (1 + survivability %)) - 1.</summary>
        public double StrengthPercent { get; set; }
        public double DpsPercent { get; set; }
        public double SurvivabilityPercent { get; set; }
        /// <summary>The ranking key: goal points + strength weight x strength percent.</summary>
        public double Score { get; set; }
        /// <summary>Each goal with this set (the "before" side is always the pets equipped now).</summary>
        public List<GoalProgress> Goals { get; set; } = new List<GoalProgress>();
    }

    /// <summary>The pet recommendation: the best set of three, the set equipped now, and the runners-up.</summary>
    public sealed class PetPlan
    {
        public DateTime ComputedUtc { get; set; }
        public PetPlanOption Best { get; set; }
        public PetPlanOption Current { get; set; }
        public List<PetPlanOption> Alternatives { get; set; } = new List<PetPlanOption>();
        /// <summary>True when the pets equipped now are already the best set (or within <c>PetPlanner.MinImprovement</c> points of it).</summary>
        public bool AlreadyBest { get; set; }
        /// <summary>One sentence for the log and the Pets page.</summary>
        public string Summary { get; set; }
        /// <summary>Why the best set wins, one line per point.</summary>
        public List<string> Reasons { get; set; } = new List<string>();
        /// <summary>What the estimate could not account for (an out-of-date card, a pet that was not read, an estimated base).</summary>
        public List<string> Warnings { get; set; } = new List<string>();
        /// <summary>The goals the plan was made for, in order.</summary>
        public List<StatGoal> GoalsUsed { get; set; } = new List<StatGoal>();
    }

    /// <summary>What the Pets task read: every owned pet in grid order, and the plan made from them.</summary>
    public sealed class PetInventory
    {
        public DateTime ScannedUtc { get; set; }
        public List<PetCard> Pets { get; set; } = new List<PetCard>();
        /// <summary>True when the scan reached the end of the grid with every tile read; false when something stopped it (the plan then only knows these pets).</summary>
        public bool Complete { get; set; }
        /// <summary>Tiles that were not pets (eggs) and pets whose popup could not be read.</summary>
        public int Eggs { get; set; }
        public int Unread { get; set; }
        public string Note { get; set; }
        public PetPlan Plan { get; set; }
        /// <summary>When the last Equip of a recommended set finished and what it did (null when Anvil Aide never equipped pets).</summary>
        public DateTime? EquippedUtc { get; set; }
        public string EquipNote { get; set; }
        /// <summary>Why the last Equip stopped part way ("cancelled"), null when it finished or never ran (0.6.11; older files only have <see cref="EquipNote"/>).</summary>
        public string EquipProblem { get; set; }
        /// <summary>
        /// The Auto lock share this scan locked with (0.5.5; null when Auto lock was off). A scan that is otherwise fresh runs again when Auto lock is turned
        /// on or widened past it, so the pets or mounts already owned are locked without waiting a day.
        /// </summary>
        public double? LockTopPercent { get; set; }
        /// <summary>What Auto lock did in this scan ("Locked 2: ..."), null when it did nothing.</summary>
        public string LockNote { get; set; }
        /// <summary>The cards Auto lock tried to lock in this scan but could not, each with its reason (0.6.11; null when none).</summary>
        public List<string> LockFailed { get; set; }

        public List<PetCard> EquippedPets() { return (Pets ?? new List<PetCard>()).Where(p => p != null && p.Equipped).ToList(); }
    }
}
