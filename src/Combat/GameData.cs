using System;
using System.Collections.Generic;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    /// <summary>
    /// Game data the combat model needs, embedded as C# tables (Build.ps1 compiles every src folder, so no resource plumbing
    /// is needed). Values come from the parsed game configs published by 1vcian/fm under
    /// <c>public/parsed_configs/2026_10_27_09_45</c> (game data belongs to the game's owners; see NOTICE.md).
    /// Re-check every table when the game updates: <see cref="DataVersion"/> says what it was last checked against.
    /// </summary>
    public static class GameData
    {
        /// <summary>The config snapshot every table below was read from.</summary>
        public const string DataVersion = "2026_10_27_09_45";

        // PvpBaseConfig.json
        public const double PvpHpBaseMultiplier = 1.0;
        public const double PvpHpPetMultiplier = 0.5;
        public const double PvpHpSkillMultiplier = 0.5;
        public const double PvpHpMountMultiplier = 2.0;
        public const double PvpMatchTimerSeconds = 60;
        public const int DailyArenaTickets = 5;

        // BaseConfig.json / ItemBalancingConfig.json
        public const int NthAttackInterval = 5;
        /// <summary>Critical hit multiplier = this + the "Critical Damage" percent / 100 (1.0 default + PlayerBaseCritDamage 0.2).</summary>
        public const double BaseCritMultiplier = 1.2;
        public const double PlayerMeleeDamageMultiplier = 1.6;
        public const double SecondsToFullyRegenerate = 1.0;

        // WeaponLibrary.json: AttackDuration is 1.5 s for every weapon; ranges are world units.
        public const double AttackDurationSeconds = 1.5;
        public const double MeleeAttackRange = 0.3;
        public const double RangedAttackRange = 7.0;

        // Engine constants (src/engine/types.ts, modes.ts): collider radius, walking speed, spawn positions.
        public const double UnitRadius = 0.35;
        public const double MoveSpeed = 2.0;
        public const double SpawnPlayer1 = 0;
        public const double SpawnPlayer2 = 18;

        // ProjectilesLibrary.json: speeds run 15..30 (20 is the most common); collision radius 0.11..0.4.
        public const double DefaultProjectileSpeed = 20;
        public const double ProjectileRadius = 0.2;

        /// <summary>
        /// WindUpTime (seconds) of every player weapon (ages 0-9) in WeaponLibrary.json, sorted. The card does not show the
        /// weapon, so the simulator treats the windup as unknown and uses these distributions (median as the default,
        /// 10th/90th percentile as the sensitivity band). It only matters for the double-strike cycle.
        /// </summary>
        static readonly double[] RangedWindups =
        {
            0.3333, 0.4667, 0.5, 0.5, 0.5667, 0.6667, 0.6667, 0.6667, 0.6833, 0.6833, 0.7167, 0.7167, 0.8167, 0.8333,
            0.8333, 0.8333, 0.8333, 0.8333, 0.8333, 0.9167, 0.95, 0.9667, 1.0, 1.0, 1.0833, 1.0833, 1.0833
        };

        static readonly double[] MeleeWindups =
        {
            0.3167, 0.3833, 0.5667, 0.5667, 0.5667, 0.5833, 0.6, 0.65, 0.6667, 0.6667, 0.6667, 0.6667, 0.7, 0.7, 0.7,
            0.7167, 0.7333, 0.7333, 0.7333, 0.75, 0.75, 0.7667, 0.7667, 0.7667, 0.7833, 0.7833, 0.7833, 0.7833,
            0.8167, 0.8833, 0.9, 0.9, 0.9, 0.9333, 1.1
        };

        static readonly double[] AllWindups = MergeSorted();

        static double[] MergeSorted()
        {
            var all = new List<double>(RangedWindups);
            all.AddRange(MeleeWindups);
            all.Sort();
            return all.ToArray();
        }

        /// <summary>The p-th quantile (0..1) of the player weapons' windup for a weapon kind (Unknown = all weapons).</summary>
        public static double WindupQuantile(WeaponKind kind, double p)
        {
            double[] a = kind == WeaponKind.Ranged ? RangedWindups : kind == WeaponKind.Melee ? MeleeWindups : AllWindups;
            p = Math.Max(0, Math.Min(1, p));
            return a[(int)Math.Min(a.Length - 1, Math.Floor(p * a.Length))];
        }

        public const double WindupMin = 0.3167;
        public const double WindupMax = 1.1;
    }
}
