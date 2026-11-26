using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    public sealed class OddsOptions
    {
        /// <summary>Fights for the central estimate.</summary>
        public int Seeds { get; set; } = 1000;
        /// <summary>Fights per sensitivity scenario (the same seeds in every scenario, so differences come from the parameters).</summary>
        public int SensitivitySeeds { get; set; } = 300;
        public bool Sensitivity { get; set; } = true;
        /// <summary>First seed index; the i-th fight uses <see cref="RandomPcg.SeedFor"/>(SeedStart + i).</summary>
        public int SeedStart { get; set; } = 1;
        public FightAssumptions Assumptions { get; set; } = new FightAssumptions();
    }

    /// <summary>One scenario of the sensitivity grid.</summary>
    public sealed class OddsScenario
    {
        public string Label { get; set; }
        public double WinProbability { get; set; }
    }

    public sealed class OddsResult
    {
        /// <summary>False when a card cannot be simulated at all (no damage or health); the probabilities are then zero.</summary>
        public bool Valid { get; set; }
        public int Fights { get; set; }
        public double WinProbability { get; set; }
        public double DrawProbability { get; set; }
        public double LossProbability { get; set; }
        /// <summary>Share of fights decided by the 60 s limit.</summary>
        public double TimeoutProbability { get; set; }
        public double MedianSeconds { get; set; }
        /// <summary>Lowest / highest P(win) over the sensitivity grid (windup, HP multiplier rule, unknown weapon kinds), including the central estimate.</summary>
        public double WinLow { get; set; }
        public double WinHigh { get; set; }
        /// <summary>Scenario with the lowest and highest P(win), in words.</summary>
        public string LowDriver { get; set; }
        public string HighDriver { get; set; }
        /// <summary>The shared HP multiplier of the central estimate (player 1's, player 2's applied value).</summary>
        public double HpMultiplier1 { get; set; }
        public double HpMultiplier2 { get; set; }
        public bool Estimate { get; set; } = true;
        /// <summary>Problems with the cards that make the numbers less certain.</summary>
        public List<string> Warnings { get; set; } = new List<string>();
        /// <summary>Standing caveats of the model (skills are not simulated and so on).</summary>
        public List<string> Notes { get; set; } = new List<string>();
        public List<OddsScenario> Scenarios { get; set; } = new List<OddsScenario>();
        public string Summary { get; set; }

        /// <summary>Win probability counting a draw as half a win: the figure to compare with 50%.</summary>
        public double WinOrHalfDraw => WinProbability + DrawProbability / 2;
        /// <summary>The band is wider than 10 points: the answer depends on things the card does not show.</summary>
        public bool Uncertain => WinHigh - WinLow > 0.10;
    }

    /// <summary>PvP win-odds estimation (DESIGN.md section 9).</summary>
    public static class Odds
    {
        public static readonly string[] StandingNotes =
        {
            "Skills are not simulated (they were off in the model's first version); a build that leans on skill damage is under-rated.",
            "Movement is simplified: units walk toward each other and stop in range; nothing kites.",
            "The card's Total Damage is treated as damage per hit. The weapon's windup (it only matters for double strikes) is not shown, so it comes from the weapon list.",
            "Calibrate against real fights (the PvP log) before trusting close calls; a clear mismatch means the model needs a change."
        };

        public static OddsResult Estimate(StatCard me, StatCard opponent, OddsOptions options = null)
        {
            options = options ?? new OddsOptions();
            FightAssumptions central = options.Assumptions ?? new FightAssumptions();
            var result = new OddsResult();
            result.Notes.AddRange(StandingNotes);
            var problems = FighterBuilder.Problems(me, "Your").Concat(FighterBuilder.Problems(opponent, "The opponent's")).ToList();
            if (problems.Count > 0)
            {
                result.Warnings.AddRange(problems);
                result.Summary = "Cannot estimate: " + string.Join(" ", problems);
                return result;
            }
            result.Valid = true;
            result.Warnings.AddRange(FighterBuilder.CardWarnings(me, "Your", central, true));
            result.Warnings.AddRange(FighterBuilder.CardWarnings(opponent, "The opponent's", central, false));

            var fight = new PreparedFight(me, opponent, central);
            int n = Math.Max(1, options.Seeds);
            int wins = 0, draws = 0, losses = 0, timeouts = 0;
            var ticks = new int[n];
            for (int i = 0; i < n; i++)
            {
                FightResult r = fight.Run(RandomPcg.SeedFor(options.SeedStart + i));
                ticks[i] = r.Ticks;
                if (r.Outcome == FightOutcome.Player1Win) wins++;
                else if (r.Outcome == FightOutcome.Player2Win) losses++;
                else draws++;
                if (r.TimedOut) timeouts++;
            }
            Array.Sort(ticks);
            result.Fights = n;
            result.WinProbability = wins / (double)n;
            result.DrawProbability = draws / (double)n;
            result.LossProbability = losses / (double)n;
            result.TimeoutProbability = timeouts / (double)n;
            result.MedianSeconds = (n % 2 == 1 ? ticks[n / 2] : (ticks[n / 2 - 1] + ticks[n / 2]) / 2.0) * 0.1;
            result.HpMultiplier1 = fight.AppliedMultiplier1;
            result.HpMultiplier2 = fight.AppliedMultiplier2;

            result.WinLow = result.WinHigh = result.WinProbability;
            result.LowDriver = result.HighDriver = "central estimate";
            if (options.Sensitivity) RunSensitivity(me, opponent, central, options, result);
            result.Summary = Summarize(result);
            return result;
        }

        static void RunSensitivity(StatCard me, StatCard opponent, FightAssumptions central, OddsOptions options, OddsResult result)
        {
            WeaponKind myKind = central.Player1Weapon ?? FighterBuilder.InferWeapon(me), oppKind = central.Player2Weapon ?? FighterBuilder.InferWeapon(opponent);
            var myKinds = myKind == WeaponKind.Unknown ? new[] { WeaponKind.Ranged, WeaponKind.Melee } : new[] { myKind };
            var oppKinds = oppKind == WeaponKind.Unknown ? new[] { WeaponKind.Ranged, WeaponKind.Melee } : new[] { oppKind };
            double[] windupQ = { 0.1, 0.5, 0.9 };
            string[] windupName = { "short weapon windups", "typical weapon windups", "long weapon windups" };
            HpMode[] modes = { HpMode.SharedMax, HpMode.PerPlayer, HpMode.None };
            string[] modeName = { "shared HP multiplier", "each player's own HP multiplier", "no HP multiplier" };
            int n = Math.Max(1, options.SensitivitySeeds);
            double lo = result.WinProbability, hi = result.WinProbability;
            foreach (WeaponKind mk in myKinds)
                foreach (WeaponKind ok in oppKinds)
                    for (int w = 0; w < windupQ.Length; w++)
                        for (int m = 0; m < modes.Length; m++)
                        {
                            var a = central.Clone();
                            a.WindupSeconds = central.WindupSeconds;
                            a.WindupQuantile = windupQ[w];
                            a.HpMode = modes[m];
                            if (myKind == WeaponKind.Unknown) a.Player1Weapon = mk;
                            if (oppKind == WeaponKind.Unknown) a.Player2Weapon = ok;
                            var fight = new PreparedFight(me, opponent, a);
                            int wins = 0;
                            for (int i = 0; i < n; i++)
                                if (fight.Run(RandomPcg.SeedFor(options.SeedStart + i)).Outcome == FightOutcome.Player1Win) wins++;
                            double p = wins / (double)n;
                            var parts = new List<string> { windupName[w], modeName[m] };
                            if (myKind == WeaponKind.Unknown) parts.Add("your weapon " + mk.ToString().ToLowerInvariant());
                            if (oppKind == WeaponKind.Unknown) parts.Add("their weapon " + ok.ToString().ToLowerInvariant());
                            string label = string.Join(", ", parts);
                            result.Scenarios.Add(new OddsScenario { Label = label, WinProbability = p });
                            if (p < lo) { lo = p; result.LowDriver = label; }
                            if (p > hi) { hi = p; result.HighDriver = label; }
                        }
            result.WinLow = lo;
            result.WinHigh = hi;
        }

        static string Summarize(OddsResult r)
        {
            string P(double v) => (v * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
            string s = "About " + P(r.WinProbability) + " to win, " + P(r.LossProbability) + " to lose" + (r.DrawProbability >= 0.005 ? ", " + P(r.DrawProbability) + " draw" : "")
                + "; a typical fight lasts " + r.MedianSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s.";
            if (r.WinHigh - r.WinLow > 0.02) s += " Depending on what the cards do not show, the chance to win ranges from " + P(r.WinLow) + " to " + P(r.WinHigh) + ".";
            if (r.Warnings.Count > 0) s += " " + r.Warnings.Count + " warning(s).";
            return s;
        }
    }

    public sealed class OpponentEntry
    {
        public string Name { get; set; }
        public StatCard Card { get; set; }
        /// <summary>Stars a win is worth (+1..+5 on the Choose an Opponent screen).</summary>
        public int Stars { get; set; }
    }

    public sealed class RankedOpponent
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public int Stars { get; set; }
        public OddsResult Odds { get; set; }
        /// <summary>P(win) x stars (a draw earns nothing; a loss is not subtracted).</summary>
        public double ExpectedStars { get; set; }
        /// <summary>Expected stars at the low end of the sensitivity band: what you can count on.</summary>
        public double ExpectedStarsLow { get; set; }
        public bool Recommended { get; set; }
    }

    /// <summary>Expected-stars ranking of the five Choose an Opponent rows.</summary>
    public static class OpponentRanking
    {
        /// <summary>
        /// Scores every opponent (P(win) x stars) and returns them best first with the best marked as recommended. Ties go to the
        /// higher chance to win, then to the higher low-end of the band. Opponents whose card cannot be simulated rank last.
        /// </summary>
        public static List<RankedOpponent> Rank(StatCard me, IList<OpponentEntry> opponents, OddsOptions options = null)
        {
            var ranked = new List<RankedOpponent>();
            if (opponents == null) return ranked;
            for (int i = 0; i < opponents.Count; i++)
            {
                OpponentEntry entry = opponents[i];
                OddsResult odds = Odds.Estimate(me, entry?.Card, options);
                int stars = entry?.Stars ?? 0;
                ranked.Add(new RankedOpponent
                {
                    Index = i, Name = entry?.Name, Stars = stars, Odds = odds,
                    ExpectedStars = odds.Valid ? odds.WinProbability * stars : 0,
                    ExpectedStarsLow = odds.Valid ? odds.WinLow * stars : 0
                });
            }
            ranked = ranked.OrderByDescending(r => r.Odds.Valid).ThenByDescending(r => r.ExpectedStars).ThenByDescending(r => r.Odds.WinProbability)
                .ThenByDescending(r => r.ExpectedStarsLow).ThenBy(r => r.Index).ToList();
            if (ranked.Count > 0 && ranked[0].Odds.Valid) ranked[0].Recommended = true;
            return ranked;
        }

        /// <summary>The recommended opponent (index into the original list), or -1 when none can be simulated.</summary>
        public static int Best(StatCard me, IList<OpponentEntry> opponents, OddsOptions options = null)
        {
            var ranked = Rank(me, opponents, options);
            return ranked.Count > 0 && ranked[0].Recommended ? ranked[0].Index : -1;
        }
    }
}
