using System;
using System.Globalization;
using System.Text.RegularExpressions;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    public enum FairyKind { Unknown, Tira, Lora, Mira }

    /// <summary>
    /// Season fairies (1vcian/fm src/utils/fairies.ts, the SEASON_2026_11 table that went live 2026-11-03; the per-fairy rows
    /// arrive with the live event, so re-check every season):
    /// Tira +5.5% (+0.5% per level) Damage per +10% Health; Mira 4.5% (+0.5%) incoming critical damage reduction per -4% Skill
    /// Cooldown, capped at 70%; Lora +30% (+10%) Damage on every 5th attack (flat, no requirement). The level-9 values the game
    /// showed (9.5%, 8.5%, 110%) match base + growth x (level - 1). Switching fairies is free and keeps the level.
    /// <para>Tira's bonus is a Damage line inside the card (the profile already contains it). Lora and Mira are not: they
    /// change fight mechanics, so the simulator applies them from the card's <see cref="StatCard.Fairy"/>.</para>
    /// </summary>
    public static class FairyRules
    {
        public const double MiraCapPercent = 70;
        const double Tolerance = 0.001;   // FairyHelpers.MultipleTolerance

        public static FairyKind Classify(FairyEffect f)
        {
            if (f == null) return FairyKind.Unknown;
            string name = (f.Name ?? "").Trim();
            if (name.Equals("Tira", StringComparison.OrdinalIgnoreCase)) return FairyKind.Tira;
            if (name.Equals("Lora", StringComparison.OrdinalIgnoreCase)) return FairyKind.Lora;
            if (name.Equals("Mira", StringComparison.OrdinalIgnoreCase)) return FairyKind.Mira;
            string text = ((f.RawText ?? "") + " " + (f.GainStat ?? "") + " " + (f.PerStat ?? "")).ToLowerInvariant();
            if (text.Contains("critical") && (text.Contains("reduc") || text.Contains("incoming"))) return FairyKind.Mira;
            if ((text.Contains("5th") || text.Contains("nth") || text.Contains("every 5")) && text.Contains("attack")) return FairyKind.Lora;
            if (string.Equals(f.PerStat, "Health", StringComparison.OrdinalIgnoreCase)
                && string.Equals(f.GainStat, "Damage", StringComparison.OrdinalIgnoreCase)) return FairyKind.Tira;
            if (text.Contains("damage") && text.Contains("health") && text.Contains("for every")) return FairyKind.Tira;
            return FairyKind.Unknown;
        }

        /// <summary>Percent granted per step (per hit for Lora) at a fairy level: base + growth x (level - 1).</summary>
        public static double PerStep(FairyKind kind, int level)
        {
            int l = Math.Max(1, level);
            switch (kind)
            {
                case FairyKind.Tira: return 5.5 + 0.5 * (l - 1);
                case FairyKind.Mira: return 4.5 + 0.5 * (l - 1);
                case FairyKind.Lora: return 30 + 10 * (l - 1);
                default: return 0;
            }
        }

        /// <summary>The season's rule for a fairy at a level, shaped like the effect the game's fairy screen is parsed into.</summary>
        public static FairyEffect Create(FairyKind kind, int level)
        {
            int l = Math.Max(1, level);
            double step = PerStep(kind, l);
            switch (kind)
            {
                case FairyKind.Tira:
                    return new FairyEffect
                    {
                        Name = "Tira", Level = l, GainStat = "Damage", GainPerStep = step, PerStat = "Health", StepSize = 10,
                        RawText = "Gain +" + Num(step) + "% Damage for every +10% Health you have equipped."
                    };
                case FairyKind.Mira:
                    return new FairyEffect
                    {
                        Name = "Mira", Level = l, GainStat = "Incoming Critical Damage Reduction", GainPerStep = step, PerStat = "Skill Cooldown", StepSize = 4,
                        RawText = "Reduce incoming Damage from Critical Hits by " + Num(step) + "% for every -4% Skill Cooldown you have equipped. Your total Incoming Critical Damage Reduction is capped at 70%."
                    };
                case FairyKind.Lora:
                    return new FairyEffect
                    {
                        Name = "Lora", Level = l, GainStat = "Damage on every 5th attack", GainPerStep = step, PerStat = null, StepSize = GameData.NthAttackInterval,
                        RawText = "Every 5th attack deals +" + Num(step) + "% more Damage."
                    };
                default: return null;
            }
        }

        static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        static readonly Regex TiraText = new Regex(@"gain\s*\+?(?<g>\d+(?:\.\d+)?)%.*?damage.*?for every\s*\+?(?<s>\d+(?:\.\d+)?)%\s*health",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
        static readonly Regex MiraText = new Regex(@"reduce.*?critical.*?by\s*(?<g>\d+(?:\.\d+)?)%.*?for every\s*[-−]?(?<s>\d+(?:\.\d+)?)%\s*skill\s*cooldown",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
        static readonly Regex LoraText = new Regex(@"every\s*(?<n>\d+)\s*(?:st|nd|rd|th)?\s*attack.*?\+?(?<g>\d+(?:\.\d+)?)%",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);

        /// <summary>
        /// Reads a fairy effect text as the game's fairy screen or "Change your Fairy!" chooser shows it. Returns null for text
        /// that is not one of the three known rules (an unknown fairy is never guessed).
        /// </summary>
        public static FairyEffect Parse(string text, string name = null, int level = 0)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string t = text.Replace('\n', ' ').Replace('\r', ' ');
            Match m = TiraText.Match(t);
            if (m.Success)
            {
                return new FairyEffect
                {
                    Name = name ?? "Tira", Level = level, GainStat = "Damage", GainPerStep = D(m, "g"), PerStat = "Health", StepSize = D(m, "s"), RawText = text
                };
            }
            m = MiraText.Match(t);
            if (m.Success)
            {
                return new FairyEffect
                {
                    Name = name ?? "Mira", Level = level, GainStat = "Incoming Critical Damage Reduction", GainPerStep = D(m, "g"), PerStat = "Skill Cooldown",
                    StepSize = D(m, "s"), RawText = text
                };
            }
            m = LoraText.Match(t);
            if (m.Success)
            {
                return new FairyEffect
                {
                    Name = name ?? "Lora", Level = level, GainStat = "Damage on every 5th attack", GainPerStep = D(m, "g"), PerStat = null,
                    StepSize = D(m, "n"), RawText = text
                };
            }
            return null;
        }

        static double D(Match m, string group) => double.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);

        /// <summary>Tira-style Damage-per-Health rule that the Damage line of the card already contains, as a percent for a card.</summary>
        public static double StatBonus(FairyEffect f, StatCard card)
        {
            if (f == null || card == null || f.PerStat == null || f.StepSize <= 0) return 0;
            return f.BonusFor(Displayed(card.Stat(f.PerStat)));
        }

        /// <summary>The effect's per-step percent: the parsed value when present, otherwise the season table for its level.</summary>
        public static double EffectPerStep(FairyEffect f)
        {
            if (f == null) return 0;
            if (f.GainPerStep > 0) return f.GainPerStep;
            return PerStep(Classify(f), f.Level > 0 ? f.Level : 1);
        }

        /// <summary>Lora: extra damage (fraction) of every Nth attack and the interval N.</summary>
        public static void NthAttack(FairyEffect f, out double extraFraction, out int interval)
        {
            extraFraction = 0; interval = 0;
            if (Classify(f) != FairyKind.Lora) return;
            extraFraction = EffectPerStep(f) / 100.0;
            interval = f.StepSize >= 1 ? (int)Math.Round(f.StepSize) : GameData.NthAttackInterval;
        }

        /// <summary>Mira: incoming critical damage reduction (fraction, capped) for a card, from its Skill Cooldown line.</summary>
        public static double CritReduction(FairyEffect f, StatCard card)
        {
            if (Classify(f) != FairyKind.Mira || card == null) return 0;
            double divider = f.StepSize > 0 ? f.StepSize : 4;
            double cooldown = Math.Abs(card.Stat("Skill Cooldown"));
            if (cooldown <= 0) return 0;
            double steps = Math.Floor(Displayed(cooldown) / divider + Tolerance);
            double percent = Math.Min(steps * EffectPerStep(f), MiraCapPercent);
            return Math.Max(0, percent) / 100.0;
        }

        /// <summary>The game compares fairy steps against the displayed (rounded to two decimals) totals.</summary>
        static double Displayed(double v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        /// <summary>One-line description with numbers for the UI ("Tira Lv. 9: +9.5% Damage per +10% Health").</summary>
        public static string Describe(FairyEffect f)
        {
            FairyKind k = Classify(f);
            string who = (string.IsNullOrEmpty(f?.Name) ? k.ToString() : f.Name) + (f != null && f.Level > 0 ? " Lv. " + f.Level : "");
            double step = EffectPerStep(f);
            switch (k)
            {
                case FairyKind.Tira: return who + ": +" + Num(step) + "% Damage per +" + Num(f.StepSize > 0 ? f.StepSize : 10) + "% Health";
                case FairyKind.Mira: return who + ": -" + Num(step) + "% incoming critical damage per -" + Num(f.StepSize > 0 ? f.StepSize : 4) + "% Skill Cooldown (cap 70%)";
                case FairyKind.Lora: return who + ": +" + Num(step) + "% damage on every " + (f.StepSize >= 1 ? Num(f.StepSize) : "5") + "th attack";
                default: return who + ": unknown rule";
            }
        }
    }
}
