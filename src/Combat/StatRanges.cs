using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    /// <summary>The roll range of one substat on one item, in percent as the item card shows it.</summary>
    public sealed class StatRange
    {
        /// <summary>Canonical card stat name ("Critical Damage"), as in <c>Vision.Parse.StatNames</c>.</summary>
        public string Stat { get; set; }
        /// <summary>Key in SecondaryStatLibrary.json ("CriticalMulti").</summary>
        public string ConfigKey { get; set; }
        public double Min { get; set; }
        public double Max { get; set; }
        /// <summary>The middle of the range: what one "typical" roll of the stat is worth.</summary>
        public double Typical { get; set; }
        /// <summary>True when a roll of this stat was seen on a real item card inside this range (a consistency check, not a proof of the maximum).</summary>
        public bool SeenInGame { get; set; }
        public string Note { get; set; }
    }

    /// <summary>
    /// Per-substat roll ranges from SecondaryStatLibrary.json (1vcian/fm public/parsed_configs, <see cref="DataVersion"/>).
    /// Re-check after each game update. The 1vcian guide page lists different caps for Critical Damage (100%) and Double Chance
    /// (40%); the config is used here, and a roll above the config range would show up as a mismatch against these numbers.
    /// The "Sub stats and Builds" guide the owner shared on 2026-11-05 lists the same 13 maximums as this table.
    /// </summary>
    public static class StatRanges
    {
        public const string DataVersion = GameData.DataVersion;

        static readonly StatRange[] Table =
        {
            R("Critical Chance", "CriticalChance", 1, 12, false, null),
            R("Critical Damage", "CriticalMulti", 1, 80, true, "Seen +17.4% on a Multiverse bow. The config and the Sub stats and Builds guide say 80% (an older guide page said 100%)."),
            R("Double Chance", "DoubleDamageChance", 1, 20, false, "The config and the Sub stats and Builds guide say 20% (an older guide page said 40%)."),
            R("Damage", "DamageMulti", 1, 15, false, null),
            R("Melee Damage", "MeleeDamageMulti", 1, 50, false, null),
            R("Ranged Damage", "RangedDamageMulti", 1, 15, true, "Seen +14.2% on a Multiverse bow."),
            R("Attack Speed", "AttackSpeed", 1, 40, false, null),
            R("Health", "HealthMulti", 1, 15, true, "Seen +7.38% on a Space pistol."),
            R("Health Regen", "HealthRegen", 1, 4, false, null),
            R("Lifesteal", "LifeSteal", 1, 20, false, null),
            R("Block Chance", "BlockChance", 1, 5, false, null),
            R("Skill Damage", "SkillDamageMulti", 1, 30, true, "Seen +28% on a Space pistol."),
            R("Skill Cooldown", "SkillCooldownMulti", 1, 7, false, "A reduction: the card shows it as a negative percent.")
        };

        static StatRange R(string stat, string key, double min, double max, bool seen, string note) =>
            new StatRange { Stat = stat, ConfigKey = key, Min = min, Max = max, Typical = Math.Round((min + max) / 2, 1), SeenInGame = seen, Note = note };

        public static IReadOnlyList<StatRange> All => Table;

        public static bool TryGet(string stat, out StatRange range)
        {
            string canonical = AnvilAide.Vision.Parse.MatchStat(stat) ?? stat;
            range = Table.FirstOrDefault(r => string.Equals(r.Stat, canonical, StringComparison.OrdinalIgnoreCase));
            return range != null;
        }

        /// <summary>The range of a stat, or null when the stat has no roll range here.</summary>
        public static StatRange Get(string stat)
        {
            StatRange r;
            return TryGet(stat, out r) ? r : null;
        }

        /// <summary>True when a value is a possible single roll of the stat (inside its range, allowing display rounding).</summary>
        public static bool IsPossibleRoll(string stat, double percent)
        {
            StatRange r = Get(stat);
            if (r == null) return false;
            double v = Math.Abs(percent);
            return v >= r.Min - 0.5 && v <= r.Max + 0.5;
        }

        /// <summary>
        /// How close a roll came to its stat's maximum, as the top share of the range it falls in (0.5.5): 0 = the maximum itself, 100 = the minimum. A
        /// +77.2% Critical Damage (range 1..80) is in the top 3.5%. Pets and mounts roll in the same ranges as gear (the owner's pet and mount history to
        /// 2026-11-25: every stat's best roll is at most its gear maximum, Critical Damage 79.1 of 80, and a Common mount rolled 77.2%, so rarity does not
        /// change the range). Null for a stat with no range here.
        /// </summary>
        public static double? TopPercent(string stat, double percent)
        {
            StatRange r = Get(stat);
            if (r == null || r.Max <= r.Min) return null;
            double v = Math.Abs(percent);   // Skill Cooldown is shown as a reduction (negative)
            double top = (r.Max - v) / (r.Max - r.Min) * 100;
            return Math.Max(0, Math.Min(100, top));
        }

        /// <summary>
        /// The substat of a pet or mount whose roll is best placed in its range, when it is within the top <paramref name="topPercent"/>% (0.5.5, the owner
        /// 2026-11-25: "lock any mount that has a stat that's in the top X% of its roll potential"); null when none is. <paramref name="top"/> is its share.
        /// </summary>
        public static string BestRoll(IDictionary<string, double> stats, double topPercent, out double top)
        {
            top = 100;
            string best = null;
            if (stats == null) return null;
            foreach (var kv in stats)
            {
                double? t = TopPercent(kv.Key, kv.Value);
                if (t.HasValue && t.Value <= topPercent + 1e-9 && (best == null || t.Value < top)) { best = kv.Key; top = t.Value; }
            }
            return best;
        }

        /// <summary>
        /// The table as JSON for the desktop UI and the phone page:
        /// <c>{"dataVersion":"2026_10_27_09_45","stats":[{"stat":"Critical Damage","min":1,"max":80,"typical":40.5,...}]}</c>.
        /// </summary>
        public static string ToJson()
        {
            var payload = new Dictionary<string, object>
            {
                { "dataVersion", DataVersion },
                { "source", "1vcian/fm public/parsed_configs SecondaryStatLibrary.json" },
                { "stats", Table.Select(r => new Dictionary<string, object>
                    {
                        { "stat", r.Stat }, { "key", r.ConfigKey }, { "min", r.Min }, { "max", r.Max }, { "typical", r.Typical },
                        { "seenInGame", r.SeenInGame }, { "note", r.Note ?? "" }
                    }).ToList() }
            };
            return Json.Serialize(payload);
        }
    }
}
