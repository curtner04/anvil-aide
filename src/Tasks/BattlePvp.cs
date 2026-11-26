using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Game;

namespace AnvilAide.Tasks
{
    /// <summary>One opponent of a scan as stored in the "pvp-scans" history.</summary>
    public sealed class PvpCandidateRecord
    {
        public int Row, Stars;
        public string Name;
        public double Power, TotalDamage, TotalHealth;
        public bool Valid, Complete, Recommended;
        public double WinProbability, WinLow, WinHigh, ExpectedStars;
        public StatCard Card;
    }

    /// <summary>A scan as appended to the "pvp-scans" history.</summary>
    public sealed class PvpScanRecord
    {
        public DateTime Utc;
        public bool Passive;
        public int Tickets = -1, Rank = -1;
        public string Own, Note;
        public double OwnPower, OwnDamage, OwnHealth;
        public List<PvpCandidateRecord> Candidates = new List<PvpCandidateRecord>();
    }

    /// <summary>A fight as appended to the "pvp-fights" history: both cards, the odds we gave, and the result.</summary>
    public sealed class PvpFightRecord
    {
        public DateTime Utc;
        public bool Passive;
        public int Row = -1;
        public string Opponent, Outcome;
        public int Stars;
        public double? PredictedWin, PredictedLow, PredictedHigh;
        public StatCard Own, OpponentCard;
        public string Note;
    }

    /// <summary>PvP odds shared by <see cref="PvpTask"/> and <see cref="PassiveWatch"/>.</summary>
    public static class BattlePvp
    {
        public const string ScansHistory = "pvp-scans", FightsHistory = "pvp-fights";

        /// <summary>Why the own card cannot be used for odds, or null when it can. A card older than twice the refresh interval is too stale.</summary>
        public static string OwnCardProblem(StatCard own, DateTime nowUtc, AutomationSettings settings)
        {
            if (own == null) return "no own stat card yet";
            if (!(own.TotalDamage > 0) || !(own.TotalHealth > 0)) return "the own stat card has no Total Damage / Total Health";
            int hours = settings != null && settings.OwnCard != null ? Math.Max(1, settings.OwnCard.RefreshHours) : 6;
            DateTime at = own.CapturedUtc;
            if (at.Kind != DateTimeKind.Utc) at = DateTime.SpecifyKind(at, DateTimeKind.Utc);
            if (at == DateTime.MinValue || nowUtc - at > TimeSpan.FromHours(2 * hours))
                return "the own stat card is older than " + (2 * hours) + " hours";
            return null;
        }

        /// <summary>Whether the own card is past its refresh time (usable, but worth saying so).</summary>
        public static bool OwnCardAging(StatCard own, DateTime nowUtc, AutomationSettings settings)
        {
            int hours = settings != null && settings.OwnCard != null ? Math.Max(1, settings.OwnCard.RefreshHours) : 6;
            return own != null && nowUtc - own.CapturedUtc > TimeSpan.FromHours(hours);
        }

        public static string Describe(PvpCandidate c)
        {
            string name = c.Card != null && !string.IsNullOrEmpty(c.Card.Name) ? c.Card.Name : "row " + (c.Row + 1);
            return name + " (+" + c.Stars + "): " + BattleSupport.Pct(c.WinProbability) + " to win, " + c.ExpectedStars.ToString("0.0", CultureInfo.InvariantCulture) + " expected stars";
        }

        /// <summary>The recommended candidate of a scan, or null.</summary>
        public static PvpCandidate Best(PvpScan scan)
        {
            return scan == null || scan.Candidates == null ? null : scan.Candidates.FirstOrDefault(c => c.Recommended);
        }

        /// <summary>
        /// Odds and ranking for a set of opponents: one entry per row (a null card means the profile could not be read; it ranks last).
        /// Candidates come back in row order with the best one marked.
        /// </summary>
        public static List<PvpCandidate> Rank(StatCard own, IList<int> rows, IList<StatCard> cards, IList<int> stars, OddsOptions odds)
        {
            var entries = new List<OpponentEntry>();
            for (int i = 0; i < rows.Count; i++)
                entries.Add(new OpponentEntry { Name = cards[i] == null ? null : cards[i].Name, Card = cards[i], Stars = stars[i] });
            List<RankedOpponent> ranked = OpponentRanking.Rank(own, entries, odds);
            var list = new List<PvpCandidate>();
            foreach (RankedOpponent r in ranked.OrderBy(x => x.Index))
            {
                list.Add(new PvpCandidate
                {
                    Row = rows[r.Index], Card = cards[r.Index], Stars = r.Stars, Odds = r.Odds,
                    WinProbability = r.Odds.Valid ? r.Odds.WinProbability : 0, WinLow = r.Odds.Valid ? r.Odds.WinLow : 0, WinHigh = r.Odds.Valid ? r.Odds.WinHigh : 0,
                    ExpectedStars = r.ExpectedStars, Recommended = r.Recommended
                });
            }
            return list;
        }

        public static string Recommendation(IList<PvpCandidate> candidates)
        {
            PvpCandidate best = candidates == null ? null : candidates.FirstOrDefault(c => c.Recommended);
            return best == null ? "No opponent could be simulated." : "Best: " + Describe(best) + ".";
        }

        /// <summary>Publishes the scan and appends the "pvp-scans" history.</summary>
        public static void Record(TaskContext ctx, PvpScan scan)
        {
            ctx.Knowledge.Pvp = scan;
            bool passive = scan.Note != null && scan.Note.StartsWith("Passive", StringComparison.Ordinal);
            var r = new PvpScanRecord
            {
                Utc = scan.ScannedUtc, Passive = passive, Tickets = scan.Tickets, Rank = scan.Rank, Note = scan.Note,
                Own = scan.Own == null ? null : scan.Own.Name, OwnPower = scan.Own == null ? 0 : scan.Own.Power,
                OwnDamage = scan.Own == null ? 0 : scan.Own.TotalDamage, OwnHealth = scan.Own == null ? 0 : scan.Own.TotalHealth
            };
            foreach (PvpCandidate c in scan.Candidates)
                r.Candidates.Add(new PvpCandidateRecord
                {
                    Row = c.Row, Stars = c.Stars, Name = c.Card == null ? null : c.Card.Name, Power = c.Card == null ? 0 : c.Card.Power,
                    TotalDamage = c.Card == null ? 0 : c.Card.TotalDamage, TotalHealth = c.Card == null ? 0 : c.Card.TotalHealth,
                    Valid = c.Odds != null && c.Odds.Valid, Complete = c.Card != null && c.Card.Complete, Recommended = c.Recommended,
                    WinProbability = c.WinProbability, WinLow = c.WinLow, WinHigh = c.WinHigh, ExpectedStars = c.ExpectedStars, Card = c.Card
                });
            BattleSupport.TryAppend(ctx, ScansHistory, r);
        }

        /// <summary>Appends a fight (our own or one the owner fought) to the "pvp-fights" history.</summary>
        public static void RecordFight(TaskContext ctx, PvpFightRecord fight)
        {
            BattleSupport.TryAppend(ctx, FightsHistory, fight);
        }
    }
}
