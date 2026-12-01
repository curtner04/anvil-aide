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

        // ---------------------------------------------------------------- 0.6.3: the stock kept for the egg days

        /// <summary>
        /// The egg days the stock is kept for at <paramref name="now"/>: every one of <paramref name="days"/> that has not started yet and starts within a
        /// week of the start of the war day running now, soonest first (on day 1 with days 3 and 5: both; while day 3 runs: day 5 only, since next week's day 3 is a week away). The day
        /// running now is not in it: its share of the stock is hatched. Null when the war's calendar is not known.
        /// </summary>
        public static List<KeyValuePair<int, DateTime>> ReserveDays(ClanWarSnapshot w, IList<int> days, DateTime now)
        {
            DateTime first; int firstDay;
            if (!NextWarDay(w, days, now, out first, out firstDay)) return null;
            // A week from the start of the war day running now, so that while day 3 runs next week's day 3 is not counted yet.
            DateTime s0 = WarStart(w).Value;
            DateTime today = s0 + TimeSpan.FromDays(Math.Floor((now - s0).TotalDays));
            var list = new List<KeyValuePair<int, DateTime>>();
            DateTime from = now;
            for (int i = 0; i < 14; i++)
            {
                DateTime start; int day;
                if (!NextWarDay(w, days, from, out start, out day)) break;
                if (start >= today + Week) break;
                if (start > now && !list.Any(kv => kv.Value == start)) list.Add(new KeyValuePair<int, DateTime>(day, start));
                from = start + Day;   // past this day: the next one
            }
            return list;
        }

        /// <summary>The hatching the eggs of <paramref name="counts"/> hold together, by each rarity's estimate (<see cref="HatchEstimate"/>).</summary>
        public static TimeSpan StockTime(IDictionary<string, int> counts, IDictionary<string, double> seen)
        {
            double minutes = 0;
            if (counts != null)
                foreach (KeyValuePair<string, int> kv in counts)
                    if (kv.Value > 0) minutes += kv.Value * HatchEstimate(kv.Key, seen).TotalMinutes;
            return TimeSpan.FromMinutes(minutes);
        }

        /// <summary>Whether starting an egg of <paramref name="egg"/> leaves at least <paramref name="reserve"/> of hatching in the stock.</summary>
        public static bool ReserveAllows(TimeSpan stock, TimeSpan egg, TimeSpan reserve)
        {
            return stock - egg >= reserve;
        }

        /// <summary>
        /// The rarities of the eggs in list order, with an unknown one (null) given the rarity of the next known egg after it: the list is sorted rarest
        /// first, so that is the least it can be. Unknown eggs with no known egg after them count as Common. <paramref name="unknown"/> is how many there were.
        /// </summary>
        public static Dictionary<string, int> CountByRarity(IList<string> inListOrder, out int unknown)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            unknown = 0;
            string after = Rarities[0];
            for (int i = (inListOrder == null ? 0 : inListOrder.Count) - 1; i >= 0; i--)
            {
                string r = inListOrder[i];
                if (r == null) { unknown++; r = after; } else after = r;
                int n; counts.TryGetValue(r, out n); counts[r] = n + 1;
            }
            return counts;
        }

        /// <summary>"3", "3 and 5", "2, 3 and 5".</summary>
        public static string DayList(IEnumerable<int> days)
        {
            List<string> d = days.Select(x => x.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
            if (d.Count <= 1) return d.Count == 0 ? "" : d[0];
            return string.Join(", ", d.Take(d.Count - 1)) + " and " + d[d.Count - 1];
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
