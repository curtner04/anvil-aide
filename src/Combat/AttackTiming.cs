using System;

namespace AnvilAide.Combat
{
    /// <summary>
    /// The 10 Hz attack-timing model reverse-engineered by 1vcian/fm (docs/attack-timing.md). One continuous timer per unit
    /// advances by <c>inc = floor(dt_raw * round(mult * 1e6) / 2^32)</c> per tick, where dt is a hair under 0.1 s
    /// (<c>floor(2^32 / 10) / 2^32</c>); that truncation is why 0% attack speed is 1.7 s, not 1.6 s.
    /// A single cycle is <c>ceil(1.5 s / inc) + 1</c> ticks (windup independent); a double strike re-seeds the timer to 75% of the
    /// windup and costs <c>ceil(W / inc) + ceil((1.5 s - floor(0.75 W)) / inc) + 1</c> ticks.
    /// </summary>
    public static class AttackTiming
    {
        public const long DtRaw = 429496729L;
        /// <summary>The real tick length in seconds (just under 0.1).</summary>
        public const double Dt = 429496729.0 / 4294967296.0;
        public const long DurationMicro = 1500000;

        /// <summary>Timer increment per tick in micro-units for an attack-speed multiplier (1.0 = no bonus).</summary>
        public static long IncRaw(double multiplier)
        {
            long m = (long)Math.Floor(multiplier * 1e6 + 0.5);
            long inc = (DtRaw * m) >> 32;
            return inc > 0 ? inc : 1;
        }

        /// <summary>Seconds to the game's fixed-point micro-units (a floor, as the game converts weapon config values).</summary>
        public static long Micro(double seconds)
        {
            long raw = (long)Math.Floor(seconds * 4294967296.0 + 0.5);
            return (raw * 1000000L) >> 32;
        }

        /// <summary>Ticks to climb <paramref name="micro"/> at <paramref name="inc"/> per tick; a phase always costs at least one tick.</summary>
        public static int Climb(long micro, long inc)
        {
            if (micro <= 0) return 1;
            long t = (micro + inc - 1) / inc;
            return t < 1 ? 1 : (int)t;
        }

        /// <summary>Ticks between two single attacks (includes the idle re-acquire tick).</summary>
        public static int SingleCycleTicks(double multiplier) => Climb(DurationMicro, IncRaw(multiplier)) + 1;

        /// <summary>Ticks for a double cycle (both strikes) for a weapon windup in seconds.</summary>
        public static int DoubleCycleTicks(double multiplier, double windupSeconds)
        {
            long inc = IncRaw(multiplier);
            long w = Micro(windupSeconds);
            long seed = (w * 3) / 4;
            return Climb(w, inc) + Climb(DurationMicro - seed, inc) + 1;
        }

        /// <summary>Single-attack interval in seconds for an attack-speed bonus in percent as the card shows it (137 = +137%).</summary>
        public static double SingleIntervalSeconds(double attackSpeedBonusPercent) =>
            SingleCycleTicks(1 + attackSpeedBonusPercent / 100.0) * 0.1;

        /// <summary>Single-attack interval in ticks for an attack-speed bonus in percent.</summary>
        public static int SingleTicks(double attackSpeedBonusPercent) => SingleCycleTicks(1 + attackSpeedBonusPercent / 100.0);

        /// <summary>Steady-state weapon hits per second: (1 + d) hits per ((1 - d) single + d double) cycle.</summary>
        public static double HitsPerSecond(double multiplier, double windupSeconds, double doubleChance)
        {
            double d = Math.Min(Math.Max(doubleChance, 0), 1);
            double single = SingleCycleTicks(multiplier) * 0.1;
            double dbl = DoubleCycleTicks(multiplier, windupSeconds) * 0.1;
            return (1 + d) / ((1 - d) * single + d * dbl);
        }
    }
}
