using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// The arithmetic behind the egg options of 0.6.1 (the owner, 2026-11-28): the clan war's calendar, which war day is next, whether it is time to line the
    /// rarest egg up for it, and hatch-time estimates. No input, no screen: <see cref="EggTask"/> asks, tests check.
    /// </summary>
    public static class EggPlan
    {
        /// <summary>A war day lasts a day; a war is six of them plus a day's pause, so the next war starts a week after this one (research r-systems).</summary>
        public static readonly TimeSpan Day = TimeSpan.FromDays(1), Week = TimeSpan.FromDays(7);
        /// <summary>How far past the last reading of the war the weekly calendar is trusted.</summary>
        public static readonly TimeSpan CalendarTrust = TimeSpan.FromDays(15);
        /// <summary>A lined-up egg must be ready at least this long before its day ends, or lining it up is pointless.</summary>
        public static readonly TimeSpan ReadyBeforeDayEnds = TimeSpan.FromHours(2);

        /// <summary>Lowest to rarest. Heroic, Infinite and Eternal are the Ascension 3+ rarities of the 2026-11 update.</summary>
        public static readonly string[] Rarities = { "Common", "Rare", "Epic", "Legendary", "Ultimate", "Mythic", "Heroic", "Infinite", "Eternal" };
        /// <summary>The game's base hatch times in minutes (fan data, research r-systems); the tech tree's hatch speed shortens them.</summary>
        static readonly double[] BaseMinutes = { 30, 120, 240, 480, 960, 1920, 3840, 7680, 15360 };

        /// <summary>0 for Common .. 8 for Eternal; -1 when unknown.</summary>
        public static int Rank(string rarity)
        {
            for (int i = 0; i < Rarities.Length; i++) if (string.Equals(Rarities[i], (rarity ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>
        /// How long an egg of this rarity takes: the time its popup last showed, else the base time scaled by the hatch speed seen on any other rarity,
        /// else the base time (an overestimate: the egg is then ready early and simply waits).
        /// </summary>
        public static TimeSpan HatchEstimate(string rarity, IDictionary<string, double> seen)
        {
            double minutes;
            if (seen != null && rarity != null && seen.TryGetValue(rarity, out minutes) && minutes > 0) return TimeSpan.FromMinutes(minutes);
            int rank = Rank(rarity);
            double baseMinutes = rank >= 0 ? BaseMinutes[rank] : BaseMinutes[3];
            if (seen != null)
                foreach (KeyValuePair<string, double> kv in seen)
                {
                    int r = Rank(kv.Key);
                    if (r >= 0 && kv.Value > 0) return TimeSpan.FromMinutes(baseMinutes * kv.Value / BaseMinutes[r]);
                }
            return TimeSpan.FromMinutes(baseMinutes);
        }

        /// <summary>
        /// When day 1 of the war the reading describes starts: from the day that was running and when it ended, or (after a war) from "Next War begins in".
        /// Null when the reading has neither.
        /// </summary>
        public static DateTime? WarStart(ClanWarSnapshot w)
        {
            if (w == null) return null;
            if (w.InWar && !w.Ended && w.Day >= 1 && w.Day <= 6 && w.DayEndsUtc.HasValue) return w.DayEndsUtc.Value - TimeSpan.FromDays(w.Day);
            if (w.NextWarUtc.HasValue) return w.NextWarUtc.Value;
            return null;
        }

        /// <summary>
        /// The start of the next of <paramref name="days"/> that has not ended at <paramref name="now"/> (the one running now counts), on the weekly
        /// calendar of the last war reading. False when there is no usable reading, or it is too old to extrapolate.
        /// </summary>
        public static bool NextWarDay(ClanWarSnapshot w, IList<int> days, DateTime now, out DateTime start, out int day)
        {
            start = DateTime.MinValue; day = 0;
            DateTime? s0 = WarStart(w);
            if (!s0.HasValue || days == null || days.Count == 0) return false;
            DateTime read = w.ReadUtc == default(DateTime) ? s0.Value : w.ReadUtc;
            if (now - read > CalendarTrust) return false;
            long weeks = (long)Math.Floor((now - s0.Value).TotalDays / 7.0);
            bool found = false;
            for (long k = weeks - 1; k <= weeks + 2; k++)
                foreach (int d in days)
                {
                    if (d < 1 || d > 6) continue;
                    DateTime t = s0.Value + TimeSpan.FromDays(7 * k + (d - 1));
                    if (t + Day <= now) continue;
                    if (!found || t < start) { start = t; day = d; found = true; }
                }
            return found;
        }

        /// <summary>True while one of <paramref name="days"/> is running; null when the war's calendar is not known.</summary>
        public static bool? InWarDay(ClanWarSnapshot w, IList<int> days, DateTime now)
        {
            DateTime start; int day;
            if (!NextWarDay(w, days, now, out start, out day)) return null;
            return start <= now;
        }

        /// <summary>
        /// Whether an empty slot should get the rarest egg now: the day has not started, and starting the usual egg first (<paramref name="usual"/>) and the
        /// rarest after it (<paramref name="rarest"/>) would finish after the day starts, while the rarest started now is still ready well before the day ends.
        /// </summary>
        public static bool TimeToLineUp(DateTime now, DateTime dayStart, TimeSpan usual, TimeSpan rarest)
        {
            if (now >= dayStart) return false;
            if (now + rarest > dayStart + Day - ReadyBeforeDayEnds) return false;
            return now + usual + rarest > dayStart;
        }

        /// <summary>"[Legendary] Egg" -> "Legendary"; the rarity as read when it is not bracketed.</summary>
        public static string RarityOf(string rarityOrName)
        {
            string s = (rarityOrName ?? "").Trim();
            foreach (string r in Rarities) if (s.IndexOf(r, StringComparison.OrdinalIgnoreCase) >= 0) return r;
            return s.Length == 0 ? null : s;
        }
    }
}
