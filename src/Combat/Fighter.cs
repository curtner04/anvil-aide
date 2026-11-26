using System;
using System.Collections.Generic;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    /// <summary>How the PvP HP multiplier is applied (research\r-combat_review.md A2: the combination rule is the uncertain part).</summary>
    public enum HpMode
    {
        /// <summary>M = max(m1, m2) lands on both players (the 1vcian/fm reading of PvpCombatScene.Init).</summary>
        SharedMax,
        /// <summary>Each player gets their own m (what the game would do if the rule were per player).</summary>
        PerPlayer,
        /// <summary>No multiplier at all (m = 1): the lower bound of the uncertainty.</summary>
        None
    }

    /// <summary>Modelling assumptions for one fight. Defaults are the central estimate; the sensitivity band varies them.</summary>
    public sealed class FightAssumptions
    {
        /// <summary>Weapon windup in seconds for both fighters; null = the median of that fighter's weapon kind (<see cref="GameData"/>).</summary>
        public double? WindupSeconds { get; set; }
        /// <summary>Quantile of the weapon windup distribution used when <see cref="WindupSeconds"/> is null (0.5 = median).</summary>
        public double WindupQuantile { get; set; } = 0.5;
        public HpMode HpMode { get; set; } = HpMode.SharedMax;
        /// <summary>Weapon kind to use for a card that does not say and has no Ranged/Melee Damage line to infer it from.</summary>
        public WeaponKind UnknownWeaponAs { get; set; } = WeaponKind.Ranged;
        /// <summary>Forces the weapon kind of player 1 / player 2 (null = from the card).</summary>
        public WeaponKind? Player1Weapon { get; set; }
        public WeaponKind? Player2Weapon { get; set; }
        public double ProjectileSpeed { get; set; } = GameData.DefaultProjectileSpeed;
        /// <summary>Apply Lora's and Mira's fight effects from <see cref="StatCard.Fairy"/> (Tira is already in the card's Damage line).</summary>
        public bool UseFairies { get; set; } = true;

        public FightAssumptions Clone() => (FightAssumptions)MemberwiseClone();
    }

    /// <summary>One combatant as the simulator runs it: stats in the units the engine uses (fractions, not percents).</summary>
    public sealed class FighterSpec
    {
        public string Name;
        public double Damage;
        /// <summary>Total Health from the card (before the PvP multiplier).</summary>
        public double BaseHealth;
        public double CritChance;
        /// <summary>Damage factor of a critical hit: 1.2 + Critical Damage / 100.</summary>
        public double CritMultiplier = GameData.BaseCritMultiplier;
        public double BlockChance;
        /// <summary>Health regeneration per second as a fraction of <see cref="BaseHealth"/>.</summary>
        public double Regen;
        public double LifeSteal;
        public double DoubleChance;
        public double AttackSpeedMultiplier = 1;
        public bool Ranged;
        public double AttackRange;
        public double WindupSeconds;
        /// <summary>Lora: extra damage fraction of every Nth attack (1.1 = +110%), 0 when none.</summary>
        public double NthExtra;
        public int NthInterval;
        /// <summary>Mira: fraction of critical damage this fighter takes less (0..0.7).</summary>
        public double CritReduction;
        public double ProjectileSpeed;
        /// <summary>1 + 0.5 pets + 0.5 skills + 2 mount (PvpHp multipliers).</summary>
        public double HpMultiplier = 1;
        public WeaponKind ResolvedWeapon;

        internal long IncRaw, WindupMicro, DurationMicro;
        internal long CritMicro, BlockMicro, DoubleMicro, ZeroMicro;
        internal double RegenPerTick;

        internal void Prepare()
        {
            IncRaw = AttackTiming.IncRaw(AttackSpeedMultiplier);
            WindupMicro = AttackTiming.Micro(WindupSeconds);
            DurationMicro = AttackTiming.DurationMicro;
            CritMicro = RandomPcg.Micro(CritChance);
            BlockMicro = RandomPcg.Micro(BlockChance);
            DoubleMicro = RandomPcg.Micro(DoubleChance);
            ZeroMicro = 0;
            RegenPerTick = Regen * BaseHealth * AttackTiming.Dt / GameData.SecondsToFullyRegenerate;
        }
    }

    /// <summary>Turns a <see cref="StatCard"/> into a <see cref="FighterSpec"/> and says what had to be assumed.</summary>
    public static class FighterBuilder
    {
        /// <summary>
        /// The weapon kind of a card: its own field, else Ranged/Melee Damage lines (only one of them present means that kind),
        /// else <see cref="WeaponKind.Unknown"/>.
        /// </summary>
        public static WeaponKind InferWeapon(StatCard card)
        {
            if (card == null) return WeaponKind.Unknown;
            if (card.Weapon != WeaponKind.Unknown) return card.Weapon;
            bool ranged = card.Stat("Ranged Damage") > 0, melee = card.Stat("Melee Damage") > 0;
            if (ranged && !melee) return WeaponKind.Ranged;
            if (melee && !ranged) return WeaponKind.Melee;
            return WeaponKind.Unknown;
        }

        /// <summary>1 + 0.5 per equipped pet + 0.5 per equipped skill + 2 for a mount.</summary>
        public static double HpMultiplier(StatCard card)
        {
            if (card == null) return 1;
            return GameData.PvpHpBaseMultiplier + GameData.PvpHpPetMultiplier * Clamp(card.Pets, 0, 3)
                + GameData.PvpHpSkillMultiplier * Clamp(card.Skills, 0, 3) + (card.Mount ? GameData.PvpHpMountMultiplier : 0);
        }

        static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        /// <summary>Problems that make a card unusable (empty list = usable).</summary>
        public static List<string> Problems(StatCard card, string who)
        {
            var list = new List<string>();
            if (card == null) { list.Add(who + " card is missing."); return list; }
            if (!(card.TotalDamage > 0)) list.Add(who + " card has no Total Damage.");
            if (!(card.TotalHealth > 0)) list.Add(who + " card has no Total Health.");
            return list;
        }

        /// <summary>Card-specific caveats (an incomplete read, a guessed weapon kind, an unknown fairy).</summary>
        public static List<string> CardWarnings(StatCard card, string who, FightAssumptions a, bool isPlayer1)
        {
            var list = new List<string>();
            if (card == null) return list;
            if (!card.Complete) list.Add(who + " card is incomplete (some values were defaulted or guessed), so the odds are less certain.");
            WeaponKind forced = (isPlayer1 ? a.Player1Weapon : a.Player2Weapon) ?? WeaponKind.Unknown;
            if (forced == WeaponKind.Unknown && InferWeapon(card) == WeaponKind.Unknown)
                list.Add(who + " weapon kind (ranged or melee) is unknown; assuming " + a.UnknownWeaponAs.ToString().ToLowerInvariant() + ".");
            if (card.Stats == null || card.Stats.Count == 0) list.Add(who + " card has no stat lines (crit, double, speed and so on count as zero).");
            if (card.Fairy != null && FairyRules.Classify(card.Fairy) == FairyKind.Unknown) list.Add(who + " fairy rule is not recognised and was ignored.");
            return list;
        }

        public static FighterSpec Build(StatCard card, FightAssumptions a, bool isPlayer1)
        {
            a = a ?? new FightAssumptions();
            WeaponKind kind = (isPlayer1 ? a.Player1Weapon : a.Player2Weapon) ?? InferWeapon(card);
            if (kind == WeaponKind.Unknown) kind = a.UnknownWeaponAs == WeaponKind.Unknown ? WeaponKind.Ranged : a.UnknownWeaponAs;
            var s = new FighterSpec
            {
                Name = card.Name,
                Damage = card.TotalDamage,
                BaseHealth = card.TotalHealth,
                CritChance = Clamp01(card.Stat("Critical Chance") / 100.0),
                CritMultiplier = GameData.BaseCritMultiplier + Math.Max(0, card.Stat("Critical Damage")) / 100.0,
                BlockChance = Clamp01(card.Stat("Block Chance") / 100.0),
                Regen = Math.Max(0, card.Stat("Health Regen") / 100.0),
                LifeSteal = Math.Max(0, card.Stat("Lifesteal") / 100.0),
                DoubleChance = Clamp01(card.Stat("Double Chance") / 100.0),
                AttackSpeedMultiplier = 1 + Math.Max(0, card.Stat("Attack Speed")) / 100.0,
                Ranged = kind == WeaponKind.Ranged,
                ResolvedWeapon = kind,
                HpMultiplier = HpMultiplier(card),
                ProjectileSpeed = a.ProjectileSpeed > 0 ? a.ProjectileSpeed : GameData.DefaultProjectileSpeed
            };
            s.AttackRange = kind == WeaponKind.Ranged ? GameData.RangedAttackRange : GameData.MeleeAttackRange;
            s.WindupSeconds = a.WindupSeconds ?? GameData.WindupQuantile(kind, a.WindupQuantile);
            if (a.UseFairies && card.Fairy != null)
            {
                FairyRules.NthAttack(card.Fairy, out s.NthExtra, out s.NthInterval);
                s.CritReduction = FairyRules.CritReduction(card.Fairy, card);
            }
            s.Prepare();
            return s;
        }

        static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    }
}
