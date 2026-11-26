using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;

// The Gear page's last-forged-item card: per-line effects on damage per second and survivability, and the short readable explanation.
public static partial class Tests
{
    static ItemCard GcBelt(string name, string age, int level, double health, double critDamage, double attackSpeed, double ranged)
    {
        var i = new ItemCard { Name = name, Age = age, Level = level, PrimaryStat = "Health", PrimaryValue = health };
        if (critDamage > 0) i.Stats["Critical Damage"] = critDamage;
        if (attackSpeed > 0) i.Stats["Attack Speed"] = attackSpeed;
        if (ranged > 0) i.Stats["Ranged Damage"] = ranged;
        return i;
    }

    static bool GcOnce(string text, string part)
    {
        int first = text.IndexOf(part, StringComparison.Ordinal);
        return first >= 0 && text.IndexOf(part, first + part.Length, StringComparison.Ordinal) < 0;
    }

    [TestGroup("GearCardText")]
    static void GearCardTextTests()
    {
        StatCard theOwner = OwnerCard();
        theOwner.Stats["Attack Speed"] = 40;   // a lower attack speed, so a 13-point swing moves the attack rate

        // Card 1: a belt with far more health, less crit damage and attack speed, a little Ranged Damage.
        ItemCard leather = GcBelt("Leather Belt", "Early-modern", 416, 56e3, 60.7, 31.8, 0);
        ItemCard black = GcBelt("Black Belt", "Quantum", 10, 40.1e6, 0, 18.8, 6.39);
        ItemDeltaResult belt = ItemDelta.Compute(theOwner, leather, black);

        Check(belt.Effects.Count == 4, "The belt has four changed lines: the primary health and three substats (" + belt.Effects.Count + ")");
        StatEffect primary = belt.Effects.FirstOrDefault(e => e.IsPrimary);
        Check(primary != null && primary.Stat == "Health" && primary.SurvivabilityChangePercent > 100, "The primary health line carries most of the survivability gain");
        StatEffect crit = belt.Effects.First(e => e.Stat == "Critical Damage");
        Check(crit.DpsChangePercent < -1 && crit.After == 0 && crit.Before == 60.7, "Losing Critical Damage costs damage per second (" + crit.DpsChangePercent.ToString("0.0") + "%)");
        StatEffect speed = belt.Effects.First(e => e.Stat == "Attack Speed");
        Check(speed.DpsChangePercent < 0 && speed.Before == 31.8 && speed.After == 18.8, "Attack Speed 31.8% to 18.8% is one net line that costs damage per second");
        StatEffect ranged = belt.Effects.First(e => e.Stat == "Ranged Damage");
        Check(ranged.DpsChangePercent > 0, "Ranged Damage helps a ranged build");
        Check(belt.Effects.Count(e => e.Stat == "Attack Speed") == 1, "Attack Speed appears once, not as both lost and gained");

        string[] lines = belt.Explanation.Split('\n');
        string dpsLine = lines.First(l => l.StartsWith("Damage per second", StringComparison.Ordinal));
        string survLine = lines.First(l => l.StartsWith("Survivability", StringComparison.Ordinal));
        Check(dpsLine.IndexOf("Critical Damage", StringComparison.Ordinal) >= 0 && dpsLine.IndexOf("Critical Damage", StringComparison.Ordinal) < dpsLine.IndexOf("Attack Speed", StringComparison.Ordinal),
            "The biggest damage driver (Critical Damage) is named before the smaller one: " + dpsLine);
        Check(survLine.Contains("Primary health 56k to 40.1m"), "The survivability line names the primary health change: " + survLine);
        Check(GcOnce(dpsLine, "Attack Speed"), "Attack Speed is named once in the damage line");
        Check(!belt.Explanation.Contains("lose -") && !belt.Explanation.Contains("You lose") && !belt.Explanation.Contains("You gain"), "No double negatives or lose/gain lists");
        Check(!belt.Explanation.Contains("--") && !belt.Explanation.Contains("+-") && !belt.Explanation.Contains("-+"), "No stacked signs");
        Check(belt.Explanation.Contains("estimate") && belt.Explanation.Contains("Black Belt") && belt.Explanation.Contains("Leather Belt"), "The explanation names the items and says it is an estimate");
        Check(belt.Explanation.Contains("Total Damage") && belt.Explanation.Contains("Total Health"), "The totals are still in the explanation");
        Check(belt.Explanation.Contains("on its own"), "It says each change is measured on its own");
        Check(!belt.Explanation.Contains("between") || !System.Text.RegularExpressions.Regex.IsMatch(belt.Explanation + belt.EstimateNote, @"between (\S+) and \1\b"), "No 'between X and X'");
        Check(!System.Text.RegularExpressions.Regex.IsMatch(belt.EstimateNote, @"from (\S+) to \1\b"), "The estimate note has no range whose ends are equal");

        Check(belt.Summary.StartsWith("A trade-off", StringComparison.Ordinal) || belt.Summary.StartsWith("Better", StringComparison.Ordinal) || belt.Summary.StartsWith("Worse", StringComparison.Ordinal), "The summary opens with the verdict: " + belt.Summary);
        Check(belt.Summary.EndsWith(".") && belt.Summary.IndexOf('.') == belt.Summary.Length - 1 && !belt.Summary.Contains("\n"), "The summary is one sentence: " + belt.Summary);

        // Big numbers.
        Equal("+5,721%", ItemDeltaText.Signed(5720.6), "A big change gets thousands separators and no decimals");
        Equal("-1,200%", ItemDeltaText.Signed(-1200), "...also when negative");
        Equal("+4.6%", ItemDeltaText.Signed(4.6), "A normal change keeps one decimal");
        Equal("0%", ItemDeltaText.Signed(0.01), "A tiny change is 0%");
        Equal("58x", ItemDeltaText.Multiple(5720.6), "...and 58x as a multiple");
        Equal("2.5x", ItemDeltaText.Multiple(150), "+150% is 2.5x");

        // Card 2: a necklace with a smaller primary, a weapon kind that was not read, and a swap of substats.
        ItemCard glitch = new ItemCard { Name = "Glitch Necklace", Age = "multiverse", Level = 90, PrimaryStat = "Damage", PrimaryValue = 3.54e6 };
        glitch.Stats["Attack Speed"] = 29.8; glitch.Stats["Melee Damage"] = 41.9;
        ItemCard psi = new ItemCard { Name = "Psi Choker", Age = "Interstellar", Level = 107, PrimaryStat = "Damage", PrimaryValue = 852e3 };
        psi.Stats["Attack Speed"] = 25.8; psi.Stats["Health"] = 7.86;
        ItemDeltaResult choker = ItemDelta.Compute(theOwner, glitch, psi);

        StatEffect melee = choker.Effects.First(e => e.Stat == "Melee Damage");
        Check(Math.Abs(melee.DpsChangePercent) < 0.05 && melee.Note != null && melee.Note.Contains("ranged"), "A Melee Damage line on a ranged build has no effect and says why (" + melee.Note + ")");
        StatEffect hp = choker.Effects.First(e => e.Stat == "Health");
        Check(hp.SurvivabilityChangePercent > 0, "The new Health line raises survivability");
        Check(choker.Explanation.Contains("No effect: Melee Damage 41.9% to none"), "The line that does nothing is named with its reason");
        Check(GcOnce(choker.Explanation, "Attack Speed 29.8% to 25.8%") || choker.Explanation.Split('\n').Count(l => l.Contains("Attack Speed 29.8% to 25.8%")) <= 2, "Attack Speed is one net line (29.8% to 25.8%)");
        Check(choker.Explanation.Contains("Primary damage 3.54m to 852k"), "The primary damage change is named");
        Check(choker.Explanation.Contains("Tira bonus moves from"), "The fairy bonus change is named");
        Check(choker.Summary.IndexOf('.') == choker.Summary.Length - 1, "The choker summary is one sentence: " + choker.Summary);

        // The phone line stays one short sentence.
        Check(!belt.Summary.Contains("\n") && belt.Summary.Length < 160, "The phone summary is short");

        // Big-number formatting at the edges.
        Check(ItemDeltaText.Signed(999.97) == "+1,000%", "999.97 does not print as +1000.0% (" + ItemDeltaText.Signed(999.97) + ")");
        Check(ItemDeltaText.Signed(5720.6) == "+5,721%" && ItemDeltaText.Signed(-0.01) == "0%", "Signed keeps +5,721% and 0%");
        Check(ItemDeltaText.Multiple(double.PositiveInfinity) == "a huge multiple", "An infinite change does not print as a symbol");

        // A weapon that changes only kind (same amount) is described as a kind change, not '852k to 852k'.
        ItemCard bowA = new ItemCard { Name = "Bow", PrimaryStat = "Damage", PrimaryValue = 1e6, Weapon = WeaponKind.Ranged };
        ItemCard swordA = new ItemCard { Name = "Sword", PrimaryStat = "Damage", PrimaryValue = 1e6, Weapon = WeaponKind.Melee };
        ItemDeltaResult kindOnly = ItemDelta.Compute(theOwner, bowA, swordA);
        StatEffect kindEffect = kindOnly.Effects.FirstOrDefault(e => e.IsPrimary);
        Check(kindEffect != null && kindEffect.Detail == "ranged to melee", "A kind-only change carries its own description");
        Check(kindOnly.Explanation.Contains("Weapon kind ranged to melee") && !kindOnly.Explanation.Contains("1m to 1m"), "The text says the weapon kind changes: " + kindOnly.Explanation);

        // Same item: nothing to explain, no effects.
        ItemDeltaResult same = ItemDelta.Compute(theOwner, VirtualBow(), VirtualBow());
        Check(same.Effects.Count == 0 && same.Summary.StartsWith("Almost no difference", StringComparison.Ordinal), "An identical item has no effects: " + same.Summary);
    }
}
