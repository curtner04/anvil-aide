using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Tasks;

// 0.3.6: a green verdict (the Gear page's green pill) is equipped by Auto forge gear, whatever the band says. Safety rules still stop it and say why.
public static partial class Tests
{
    /// <summary>A comparison whose middle estimate is (dps, surv) with explicit low and high ends of the band.</summary>
    static ItemDeltaResult GreenDelta(double dps, double surv, double dpsLow, double dpsHigh, double survLow, double survHigh)
    {
        return new ItemDeltaResult
        {
            Hypothetical = new StatCard(), DpsChangePercent = dps, SurvivabilityChangePercent = surv,
            DpsChangeLow = dpsLow, DpsChangeHigh = dpsHigh, SurvivabilityChangeLow = survLow, SurvivabilityChangeHigh = survHigh
        };
    }

    [TestGroup("GreenEquips")]
    static void GreenEquipsTests()
    {
        var opt = new ForgeOptions();
        ItemCard a = FgItem(), b = FgItem();

        // ---- the Psi Choker: +4.6% damage, +5.6% survivability, a band reaching -15% (together -10.2% .. +26%)
        ItemDeltaResult psi = GreenDelta(4.6, 5.6, -15, 19.3, -12, 22);
        GearDecision g = GearPolicy.Decide(psi, a, b, opt);
        Check(g.Action == GearAction.Equip, "A Psi Choker-like green item (+4.6% / +5.6%, band -15%..+19.3%) is equipped (" + g.Reason + ")");
        Check(GearPolicy.IsGreen(4.6, 5.6) && GearPolicy.IsGreen(10, 0) && GearPolicy.IsGreen(0, 0.6) && GearPolicy.IsGreen(0.6, -0.4), "IsGreen: both up, one up and one flat, a tiny dip inside half a percent");
        Check(!GearPolicy.IsGreen(0.4, 0.4) && !GearPolicy.IsGreen(5, -0.6) && !GearPolicy.IsGreen(-3, -3), "...not when nothing moves by half a percent, or one side drops by more than half a percent");
        g = GearPolicy.Decide(GreenDelta(10, 0, -30, 40, -5, 5), a, b, opt);
        Check(g.Action == GearAction.Equip, "A Gamma Collar-like item (+10% damage, +0% survivability) whose band starts negative is equipped (" + g.Reason + ")");
        g = GearPolicy.Decide(GreenDelta(0.8, 0, -30, 40, -5, 5), a, b, opt);
        Check(g.Action == GearAction.Equip, "A green item under the 1% minimum gain is still equipped: it follows the pill (" + g.Reason + ")");

        // ---- a green item that a safety rule stops says why
        var unread = new ItemCard { Name = "Test", PrimaryStat = "Damage", PrimaryValue = 0 };
        g = GearPolicy.Decide(psi, a, unread, opt);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("it looks better") && g.Reason.Contains("not equipped because") && g.Reason.Contains("not read completely"), "A green item on an unreadable card is left and says why (" + g.Reason + ")");

        ItemCard arrowWrong = FgItem(); arrowWrong.GameArrow = 1;   // the game says "up" but the numbers are equal
        g = GearPolicy.Decide(psi, a, arrowWrong, opt);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("it looks better") && g.Reason.Contains("arrow"), "A green item whose arrow disagrees with the numbers is left and says why (" + g.Reason + ")");

        ItemCard melee = FgItem(kind: WeaponKind.Melee);
        g = GearPolicy.Decide(psi, a, melee, opt);
        Check(g.Action == GearAction.Sell && g.Reason.Contains("not equipped automatically") && g.Reason.Contains("although the estimate says it is better"), "A green item of the other weapon kind is not equipped (sold by default) and says why (" + g.Reason + ")");
        opt.WeaponKindChange = "leave";
        g = GearPolicy.Decide(psi, a, melee, opt);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("although the estimate says it is better"), "...and left when the setting says leave (" + g.Reason + ")");
        opt.WeaponKindChange = "sell";

        ItemCard noKind = FgItem(kind: WeaponKind.Unknown);
        g = GearPolicy.Decide(psi, a, noKind, opt);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("it looks better") && g.Reason.Contains("weapon type"), "A green item whose weapon kind was read on one card only is left and says why (" + g.Reason + ")");

        ItemCard worn = FgItem(substats: new[] { "Critical Damage", "Skill Damage" });
        ItemCard noSkill = FgItem(substats: new[] { "Critical Damage" });
        g = GearPolicy.Decide(psi, worn, noSkill, new ForgeOptions { SkillStatLoss = "leave" });
        Check(g.Action == GearAction.Leave && g.Reason.Contains("it looks better") && g.Reason.Contains("it would lose Skill Damage"), "With 'leave', a green item that gives up a skill line is left and says why (" + g.Reason + ")");
        g = GearPolicy.Decide(psi, worn, noSkill, opt);
        Check(g.Action == GearAction.Equip, "By default (ignore skill stats) the same green item is equipped (" + g.Reason + ")");

        g = GearPolicy.Decide(psi, a, FgItem(stat: "Health"), opt);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("it looks better") && g.Reason.Contains("different primary stats"), "A green item with a different primary stat is left and says why (" + g.Reason + ")");

        ItemCard impossible = FgItem(); impossible.Stats["Critical Damage"] = 900;
        g = GearPolicy.Decide(psi, a, impossible, opt);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("it looks better") && g.Reason.Contains("can roll"), "A green item with an impossible roll is left and says why (" + g.Reason + ")");

        ItemCard emptyStats = FgItem(); emptyStats.Stats.Clear();
        g = GearPolicy.Decide(psi, a, emptyStats, opt);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("it looks better") && g.Reason.Contains("substats"), "A green item with substat lines on one card only is left and says why (" + g.Reason + ")");

        Check(GearPolicy.Decide(new ItemDeltaResult { Explanation = "no comparison" }, a, b, opt).Action == GearAction.Leave, "An invalid comparison is still left");

        // ---- an amber item keeps the old behaviour
        g = GearPolicy.Decide(GreenDelta(20, -3, 10, 30, -5, 4), a, b, opt);
        Check(g.Action == GearAction.Equip, "Amber (+20% / -3%) whose band holds up is equipped as before (" + g.Reason + ")");
        g = GearPolicy.Decide(GreenDelta(20, -3, 10, 30, -14, 4), a, b, opt);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("may be stronger, the estimate cannot tell"), "Amber whose band reaches beyond the maximum loss is still left (" + g.Reason + ")");
        g = GearPolicy.Decide(GreenDelta(12, -12, 10, 14, -14, -10), a, b, opt);
        Check(g.Action == GearAction.Sell, "Amber losing more than the maximum is still sold (" + g.Reason + ")");

        // ---- a red item is sold
        g = GearPolicy.Decide(GreenDelta(-5, -4, -8, -2, -7, -1), a, b, opt);
        Check(g.Action == GearAction.Sell && g.Reason.Contains("weaker overall"), "A red item is sold (" + g.Reason + ")");
        g = GearPolicy.Decide(GreenDelta(-2, 0, -4, 0, -1, 1), a, b, opt);
        Check(g.Action == GearAction.Sell, "...even when the band reaches zero (" + g.Reason + ")");

        // ---- the Gear page's Decision line
        var greenLeft = new GearCompare { Verdict = "better", Decision = "left for the owner", Reason = "left for the owner: it looks better (damage +4.6%, survivability +5.6%) but is not equipped because the arrow disagrees." };
        string line = BattleGear.DecisionLine(greenLeft);
        Check(line.StartsWith("Decision: left for you: it looks better") && line.EndsWith("arrow disagrees.") && !line.Contains("the owner"), "A green item that was left shows why on the Gear page (" + line + ")");
        var greenEquipped = new GearCompare { Verdict = "better", Decision = "equipped", Reason = "equipped: +4.6%" };
        Check(BattleGear.DecisionLine(greenEquipped) == "Decision: equipped.", "A green item that was equipped keeps the short line (" + BattleGear.DecisionLine(greenEquipped) + ")");
        var greenSold = new GearCompare { Verdict = "better", Decision = "sold", Reason = "sold: a melee weapon instead of ranged is not equipped automatically, although the estimate says it is better (damage +5%)." };
        Check(BattleGear.DecisionLine(greenSold) == "Decision: sold: a melee weapon instead of ranged is not equipped automatically, although the estimate says it is better (damage +5%).", "A green item that was sold shows why (" + BattleGear.DecisionLine(greenSold) + ")");
        Check(BattleGear.DecisionLine(null) == "" && BattleGear.DecisionLine(new GearCompare { Verdict = "better", Decision = "" }) == "", "No decision gives no line");
        Check(BattleGear.DecisionLine(new GearCompare { Verdict = "better", Decision = "left for the owner" }) == "Decision: left for you.", "A green item left without a reason keeps the short line");
        string gearPage = System.IO.File.ReadAllText(System.IO.Path.Combine(project, "src", "App", "Pages", "GearPage.cs"));
        Check(System.Text.RegularExpressions.Regex.IsMatch(gearPage, "x:Name=\"Decision\"[^>]*TextWrapping=\"Wrap\""), "The Decision line wraps, so a long reason is not cut off at small widths");
        var mixedLeft = new GearCompare { Verdict = "mixed", Decision = "left for the owner", Reason = "left for the owner: may be stronger" };
        Check(BattleGear.DecisionLine(mixedLeft) == "Decision: left for you.", "A non-green item keeps the short line (" + BattleGear.DecisionLine(mixedLeft) + ")");
    }
}
