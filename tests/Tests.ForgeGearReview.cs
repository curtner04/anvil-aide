using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The 0.3.0 review of Auto forge gear (gear fixer): the estimate's band, the weapon-slot share, skill stats on an Equip, substat reading and voting,
// impossible rolls, the name-plate power and the own card's age, hammer counts with a suffix, Stop and PopupOnly, a popup that is left, and passive
// watch not comparing a popup Auto forge gear itself decided.
public static partial class Tests
{
    // ================================================================================================ the band, the share, skill stats, rolls

    /// <summary>The real own card with a ranged bow replaced by one whose primary is <paramref name="factor"/> times the equipped 1.22m and whose Ranged Damage line is gone.</summary>
    static ForgedItemInfo FgrBowWithoutRangedLine(double factor)
    {
        ForgedItemInfo bow = BattForgedInfo(1.22e6 * factor, 17.4);
        bow.New.Stats.Remove("Ranged Damage");
        return bow;
    }

    [TestGroup("ForgeGearReviewPolicy")]
    static void ForgeGearReviewPolicyTests()
    {
        var opt = new ForgeOptions();
        StatCard own = BattOwnerCard(new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc));

        // ---- 1: Equip needs the pessimistic end of the band too (real card numbers)
        ForgedItemInfo bow = FgrBowWithoutRangedLine(1.305);
        ItemDeltaResult d = ItemDelta.Compute(own, bow.Equipped, bow.New);
        Check(d.DpsChangePercent > 1 && d.DpsChangePercent < 1.3 && d.DpsChangeLow < -4 && d.DpsChangeLow > -4.5, "Real card, a bow with +30.5% primary that drops its Ranged Damage line: damage +1.2% in the middle, " + d.DpsChangeLow.ToString("0.0") + "% at the low end");
        GearDecision g = GearPolicy.Decide(d, bow.Equipped, bow.New, opt);
        Check(g.Action == GearAction.Equip, "...is green (nothing worse in the middle), so since 0.3.6 it is equipped although the low end is " + d.DpsChangeLow.ToString("0.0") + "% (" + g.Reason + ")");
        bow = FgrBowWithoutRangedLine(1.3);
        g = GearPolicy.Decide(ItemDelta.Compute(own, bow.Equipped, bow.New), bow.Equipped, bow.New, opt);
        Check(g.Action == GearAction.Equip, "...and the same bow at +30% (+1.0% in the middle) is green too: equipped (" + g.Reason + ")");
        bow = BattForgedInfo(3e6, 40);
        g = GearPolicy.Decide(ItemDelta.Compute(own, bow.Equipped, bow.New), bow.Equipped, bow.New, opt);
        Check(g.Action == GearAction.Equip, "A clear win (3m damage, +40% Critical Damage) holds up at the low end and is equipped (" + g.Reason + ")");

        ItemCard a = FgItem(), b = FgItem();
        Check(GearPolicy.Decide(FgDelta(5, 5, 3), a, b, opt).Action == GearAction.Equip, "Synthetic: +5%/+5% with a band of 3 points still gains at the low end: equipped");
        Check(GearPolicy.Decide(FgDelta(5, 0, 6), a, b, opt).Action == GearAction.Equip, "+5% damage with a band of 6 points is green: equipped although the low end is -1%");
        g = GearPolicy.Decide(FgDelta(5, -1, 6), a, b, opt);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("estimate cannot tell"), "Amber: +5% damage / -1% survivability with a band of 6 points reaches below zero at the low end: left (" + g.Reason + ")");
        g = GearPolicy.Decide(FgDelta(30, -1, 12), a, b, opt);
        Check(g.Action == GearAction.Leave, "+30% damage whose survivability reaches -12% at the low end (beyond the 10% maximum) although the combined low end is still positive (+3.8%): left (" + g.Reason + ")");
        g = GearPolicy.Decide(FgDelta(40, -1, 10), a, b, opt);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("survivability -11"), "...the same for -11% (" + g.Reason + ")");
        Check(GearPolicy.Decide(FgDelta(-0.5, 0, 10), a, b, opt).Action == GearAction.Sell && GearPolicy.Decide(FgDelta(0.5, 0, 10), a, b, opt).Action == GearAction.Sell, "A near-neutral item with a wide band is sold: the band only guards Equip");
        Check(GearPolicy.Decide(FgDelta(-5, -5, 20), a, b, opt).Action == GearAction.Sell, "...and so is a clearly worse one");
        Check(GearPolicy.Decide(new ItemDeltaResult { Hypothetical = new StatCard(), DpsChangePercent = 8, SurvivabilityChangePercent = 3 }, a, b, opt).Action == GearAction.Equip, "A comparison without band figures falls back on the middle estimate (they equal it)");

        // ---- 2: only the item that carries a weapon kind is the weapon slot
        var gloves = new ItemCard { Name = "Gloves", Age = "Space", Level = 50, PrimaryStat = "Damage", PrimaryValue = 1.78e6 };
        gloves.Stats["Critical Damage"] = 40;
        var nextGloves = new ItemCard { Name = "Gloves", Age = "Space", Level = 51, PrimaryStat = "Damage", PrimaryValue = 2.4e6 };
        nextGloves.Stats["Critical Damage"] = 20;
        ItemDeltaResult dg = ItemDelta.Compute(own, gloves, nextGloves);
        Check(Math.Abs(dg.AssumedShare - 0.25) < 1e-9, "Gloves (a plain 'Damage' line, no ranged/melee label) get the non-weapon share 0.25, not the weapon's 0.45 (" + dg.AssumedShare + ")");
        ItemDeltaResult dw = ItemDelta.Compute(own, FgItem(kind: WeaponKind.Ranged, primary: 1.78e6, substats: new[] { "Critical Damage" }), FgItem(kind: WeaponKind.Ranged, primary: 2.4e6, substats: new[] { "Critical Damage" }));
        Check(Math.Abs(dw.AssumedShare - 0.45) < 1e-9, "A weapon (kind read) keeps 0.45 (" + dw.AssumedShare + ")");
        Check((dg.DpsChangeHigh - dg.DpsChangeLow) > 0 && dg.DpsChangeLow < dg.DpsChangePercent && dg.DpsChangeHigh > dg.DpsChangePercent, "...and the gloves' band surrounds the middle estimate (" + dg.DpsChangeLow.ToString("0.0") + " .. " + dg.DpsChangePercent.ToString("0.0") + " .. " + dg.DpsChangeHigh.ToString("0.0") + ")");
        Check(Math.Abs(ItemDelta.Compute(own, new ItemCard { Name = "Helmet", PrimaryStat = "Health", PrimaryValue = 9e6 }, new ItemCard { Name = "Helmet", PrimaryStat = "Health", PrimaryValue = 10e6 }).AssumedShare - 0.08) < 1e-9, "An armour piece keeps 0.08");
        g = GearPolicy.Decide(dg, gloves, nextGloves, opt);
        Check(g.Action == GearAction.Equip == GearPolicy.IsGreen(dg.DpsChangePercent, dg.SurvivabilityChangePercent), "A gloves swap is equipped exactly when its middle estimate is green (" + g.Action + ": " + g.Reason + ")");

        // ---- 3: an Equip must not lose a skill line the worn item has
        ItemCard worn = FgItem(substats: new[] { "Critical Damage", "Skill Damage" });
        ItemCard noSkill = FgItem(substats: new[] { "Critical Damage" });
        g = FgDecide(20, 10, o => o.SkillStatLoss = "leave", worn, noSkill);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("it would lose Skill Damage +10%") && g.Reason.Contains("does not count"), "+20%/+10% but the worn item's Skill Damage line is gone: left (" + g.Reason + ")");
        ItemCard moreSkill = FgItem(substats: new[] { "Critical Damage", "Skill Damage" }); moreSkill.Stats["Skill Damage"] = 14;
        ItemCard lessSkill = FgItem(substats: new[] { "Critical Damage", "Skill Damage" }); lessSkill.Stats["Skill Damage"] = 4;
        Check(FgDecide(20, 10, o => o.SkillStatLoss = "leave", worn, moreSkill).Action == GearAction.Equip, "...a candidate with more Skill Damage is equipped");
        g = FgDecide(20, 10, o => o.SkillStatLoss = "leave", worn, lessSkill);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("lose Skill Damage +6%"), "...one with less is left, naming the difference (" + g.Reason + ")");
        ItemCard cooldown = FgItem(substats: new[] { "Critical Damage", "Skill Cooldown" }); cooldown.Stats["Skill Cooldown"] = -5;
        ItemCard lessCooldown = FgItem(substats: new[] { "Critical Damage", "Skill Cooldown" }); lessCooldown.Stats["Skill Cooldown"] = -3;
        g = FgDecide(20, 10, o => o.SkillStatLoss = "leave", cooldown, lessCooldown);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("Skill Cooldown"), "A smaller Skill Cooldown reduction (-5% to -3%) is a loss too (" + g.Reason + ")");
        // 0.6.20 default (the owner 2026-12-11: "Ignore skill stats"): the same swaps are judged on damage and survivability alone
        Check(new ForgeOptions().SkillStatLoss == "ignore" && FgDecide(20, 10, null, worn, noSkill).Action == GearAction.Equip && FgDecide(20, 10, null, worn, lessSkill).Action == GearAction.Equip
            && FgDecide(20, 10, null, cooldown, lessCooldown).Action == GearAction.Equip, "By default a lost skill line does not stop an Equip any more");
        var norm = new ForgeOptions { SkillStatLoss = "bogus" }; norm.Normalize();
        Check(norm.SkillStatLoss == "ignore", "...and an unknown value normalizes to ignore");
        Check(FgDecide(-5, -5, null, worn, noSkill).Action == GearAction.Sell && FgDecide(0, 0, null, cooldown, lessCooldown).Action == GearAction.Sell, "Sell is unchanged: a worse item that lacks the worn item's skill stat is sold (skill lines are common substats)");
        Check(FgDecide(20, 10, null, noSkill, worn).Action == GearAction.Equip, "Gaining a skill stat the worn item lacks does not stop an Equip");

        // ---- 4: a substat the game cannot roll is a misread number
        ItemCard sane = FgItem(), wild = FgItem(substats: new[] { "Critical Damage" }); wild.Stats["Critical Damage"] = 177.4;
        g = GearPolicy.Decide(FgDelta(-30, -30), sane, wild, opt);
        Check(g.Action == GearAction.Leave && g.Reason.Contains("not a value the game can roll"), "A new item with Critical Damage 177.4% (a dropped decimal point; the maximum is 80%) is left, not sold (" + g.Reason + ")");
        Check(GearPolicy.Decide(FgDelta(30, 30), wild, sane, opt).Action == GearAction.Leave, "...and on the equipped item too, whatever the numbers say");
        ItemCard edge = FgItem(); edge.Stats["Critical Damage"] = 84;
        ItemCard over = FgItem(); over.Stats["Critical Damage"] = 84.5;
        Check(GearPolicy.Decide(FgDelta(-30, -30), sane, edge, opt).Action == GearAction.Sell && GearPolicy.Decide(FgDelta(-30, -30), sane, over, opt).Action == GearAction.Leave, "The limit is the maximum x 1.05 (80 -> 84 passes, 84.5 does not)");
        ItemCard negative = FgItem(substats: new[] { "Health" }); negative.Stats["Health"] = -7.4;
        Check(GearPolicy.Decide(FgDelta(-30, -30), sane, negative, opt).Action == GearAction.Leave, "A negative Health line (a lost-sign misread) is left");
        ItemCard negCooldown = FgItem(substats: new[] { "Skill Cooldown" }); negCooldown.Stats["Skill Cooldown"] = -6.5;
        Check(GearPolicy.Decide(FgDelta(-30, -30), sane, negCooldown, opt).Action == GearAction.Sell, "...but a negative Skill Cooldown is how the game shows it");
        ItemCard regen = FgItem(substats: new[] { "Health Regen" }); regen.Stats["Health Regen"] = 12.6;
        Check(GearPolicy.Decide(FgDelta(-30, -30), sane, regen, opt).Action == GearAction.Leave, "Health Regen 12.6% (an opponent's value, the roll maximum is 4%) is left");
    }

    // ================================================================================================ reading the substat lines

    static OcrLine FgrLine(string text) { return new OcrLine(text, new Rect(0, 0, 100, 20), new OcrWord[0]); }
    static OcrLine[] FgrPass(params string[] lines) { return lines.Select(FgrLine).ToArray(); }

    [TestGroup("ForgeGearReviewReader")]
    static void ForgeGearReviewReaderTests()
    {
        Func<OcrLine[][], Dictionary<string, double>, string> merge = (passes, stats) => Readers.MergeSubstats(passes, stats);

        // ---- every pass reads both lines
        var stats = new Dictionary<string, double>();
        string problem = merge(new[] { FgrPass("+17.4% Critical Damage", "+14.2% Ranged Damage"), FgrPass("+17.4% Critical Damage", "+14.2% Ranged Damage"), FgrPass("+17.4% Critical Damage", "+14.2% Ranged Damage") }, stats);
        Check(problem == null && stats.Count == 2 && stats["Critical Damage"] == 17.4 && stats["Ranged Damage"] == 14.2, "All readings agree: both lines, no problem");

        // ---- a line one reading missed is filled in by the others
        stats = new Dictionary<string, double>();
        problem = merge(new[] { FgrPass("+17.4% Critical Damage"), FgrPass("+17.4% Critical Damage", "+14.2% Ranged Damage"), FgrPass("+17.4% Critical Damage", "+14.2% Ranged Damage"), FgrPass() }, stats);
        Check(problem == null && stats.Count == 2, "A line one reading missed is taken from the others (" + problem + ")");

        // ---- the review's case: a line with a percent sign that never parses (equipped gloves missing Critical Damage 77.7)
        stats = new Dictionary<string, double>();
        problem = merge(new[] { FgrPass("+7.38% Health", "+77.7% Crxtqzl Damaqe"), FgrPass("+7.38% Health", "+77.7% Crxtqzl Damaqe"), FgrPass("+7.38% Health") }, stats);
        Check(problem != null && stats.Count == 1 && problem.Contains("printed"), "Two readings show a second line with a percent sign that does not parse: the card is incomplete (" + problem + ")");
        stats = new Dictionary<string, double>();
        problem = merge(new[] { FgrPass("+7.38% Health", "+77.7% Crxtqzl Damaqe"), FgrPass("+7.38% Health") }, stats);
        Check(problem == null, "A line printed in only one of two readings is not counted (two readings must reach the count) [" + problem + "]");
        stats = new Dictionary<string, double>();
        problem = merge(new[] { FgrPass("+7.38% Health"), FgrPass("+7.38% Health"), FgrPass("+7.38% Health", "%") }, stats);
        Check(problem == null, "A stray percent sign seen by a single reading among several is noise, not a missing line (" + problem + ")");
        stats = new Dictionary<string, double>();
        problem = merge(new[] { FgrPass("+76.30/0 Lifesteal"), FgrPass("+76.30/0 Lifesteal") }, stats);
        Check(problem == null && stats.Count == 1 && Math.Abs(stats["Lifesteal"] - 76.3) < 1e-9, "The garbled percent sign '0/0' is repaired and counted once");

        // ---- values the readings disagree on are voted
        stats = new Dictionary<string, double>();
        problem = merge(new[] { FgrPass("+17.4% Critical Damage"), FgrPass("+17.4% Critical Damage"), FgrPass("+174% Critical Damage"), FgrPass("+17.4% Critical Damage") }, stats);
        Check(problem == null && stats["Critical Damage"] == 17.4, "17.4 three times and 174 once: 17.4 wins");
        stats = new Dictionary<string, double>();
        problem = merge(new[] { FgrPass("+17.4% Critical Damage"), FgrPass("+17.4% Critical Damage"), FgrPass("+11.4% Critical Damage"), FgrPass("+11.4% Critical Damage") }, stats);
        Check(problem != null && problem.Contains("Critical Damage"), "17.4 twice and 11.4 twice: no majority, incomplete (" + problem + ")");
        stats = new Dictionary<string, double>();
        problem = merge(new[] { FgrPass("+17.4% Critical Damage"), FgrPass("+174% Critical Damage") }, stats);
        Check(problem != null, "Two readings that differ: incomplete");
        stats = new Dictionary<string, double>();
        problem = merge(new[] { FgrPass("+17.4% Critical Damage"), FgrPass(), FgrPass() }, stats);
        Check(problem == null && stats["Critical Damage"] == 17.4, "A single reading of a line with no contradiction is kept (the first parse used to win)");
        stats = new Dictionary<string, double>();
        problem = merge(new[] { FgrPass("[Space] Space Pistol", "226k Damage (ranged)", "+7.38% Health"), FgrPass("[Space] Space Pistol", "226k Damage (ranged)", "+7.38% Health") }, stats);
        Check(problem == null && stats.Count == 1, "The name and primary lines are not substat lines");

        // ---- printed units of a hammer count
        Check(Readers.PrintedUnit("21421") == 0 && Readers.PrintedUnit("1,234") == 0 && Readers.PrintedUnit("21.4k") == 100 && Readers.PrintedUnit("5k") == 1000 && Readers.PrintedUnit("1.2m") == 100000 && Readers.PrintedUnit("1.25m") == 10000, "Printed unit: bare digits are exact (0), 21.4k is 100, 5k is 1000, 1.2m is 100000");

        // ---- the real captures still read completely
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: real popup readings skipped"); return; }
        foreach (string file in new[] { "81-forge-item.png", "w3-forged-item.png" })
        {
            ForgedItemInfo info = Readers.ForgedItem(GameFrame(file), ocr);
            Check(info.Confidence >= 1 && info.Equipped.Stats.Count > 0 && info.New.Stats.Count > 0, file + " reads completely (confidence " + info.Confidence + ", " + info.Equipped.Stats.Count + " + " + info.New.Stats.Count + " substats; " + string.Join("; ", info.Notes) + ")");
            double? plate = Readers.HomePower(GameFrame(file), ocr);
            Check(plate.HasValue && Math.Abs(plate.Value - 339e6) < 1e6, file + ": the name plate behind the popup reads " + (plate.HasValue ? plate.Value.ToString("0") : "nothing") + " (339m)");
        }
    }

    // ================================================================================================ the task

    static string FgrHistoryReasons(FgGame g) { return string.Join(" | ", g.Env.History.Read<GearRecord>("gear", 20).Select(r => r.Decision + ": " + r.Reason)); }

    [TestGroup("ForgeGearReviewTask")]
    static void ForgeGearReviewTaskTests()
    {
        if (BattNeedOcr("Auto forge gear review")) return;
        BattleGear.OddsSeeds = 100;

        // ---- 9: a popup that is left names itself and ends the round
        {
            Func<ForgedItemInfo> melee = () => { ForgedItemInfo m = BattForgedInfo(3e6, 40); m.New.Weapon = WeaponKind.Melee; return m; };
            FgGame g = FgNew(i => melee(), 5000, s => s.Forge.WeaponKindChange = "leave");
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "Home.Anvil" }) && o.LeftForUser != null && o.LeftForUser.StartsWith("Space Pistol: ", StringComparison.Ordinal) && o.LeftForUser.Contains("melee") && o.StopRound, "A left popup: LeftForUser names the item and the reason, StopRound is set [" + g.Env.Taken + "] ('" + o.LeftForUser + "')");
            int rows = g.Env.History.Count("gear");
            int taps = g.Env.Input.Intended.Count;
            TaskOutcome again = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Input.Intended.Count == taps && g.Env.History.Count("gear") == rows && again.Status == TaskStatus.NothingToDo && again.Summary.StartsWith("Still waiting for you: Space Pistol", StringComparison.Ordinal)
                && again.LeftForUser != null && again.LeftForUser.StartsWith("Space Pistol: ", StringComparison.Ordinal) && again.StopRound, "The same popup on screen with the same own card: 'Still waiting for you', no tap, no new history row, LeftForUser and StopRound again (" + again.Summary + ")");
            StatCard reread = BattOwnerCard(g.Env.Clock.Now);   // My stats read the card again
            reread.CapturedUtc = g.Env.Ctx.Knowledge.OwnCard.CapturedUtc.AddMinutes(5);
            g.Env.Ctx.Knowledge.OwnCard = reread;
            g.Task.Run(g.Env.Ctx);
            Check(g.Env.History.Count("gear") == rows + 1, "A re-read own card means the popup is decided afresh (one more history row)");
            rows = g.Env.History.Count("gear");
            g.Env.Sim.Jump(BHome);
            g.Env.Ctx.PopupOnly = true;
            g.Task.Run(g.Env.Ctx);   // the game is on Home: whatever was waiting is gone
            g.Env.Ctx.PopupOnly = false;
            g.Env.Sim.Jump(BForged);
            g.Task.Run(g.Env.Ctx);
            Check(g.Env.History.Count("gear") == rows + 1, "After Home was seen, an identical popup is a new item, decided again (not 'still waiting')");

            // checker: one unreadable frame (not a known screen) between two sightings of the left popup does not make it a new item
            {
                rows = g.Env.History.Count("gear");
                g.Env.Sim.Jump(BUnknown);
                g.Env.Ctx.PopupOnly = true;
                g.Task.Run(g.Env.Ctx);
                g.Env.Ctx.PopupOnly = false;
                g.Env.Sim.Jump(BForged);
                taps = g.Env.Input.Intended.Count;
                TaskOutcome back = g.Task.Run(g.Env.Ctx);
                Check(back.Summary.StartsWith("Still waiting for you", StringComparison.Ordinal) && g.Env.Input.Intended.Count == taps && g.Env.History.Count("gear") == rows,
                    "Checker: an unreadable frame in between does not forget the left popup: still waiting, no tap, no new row (" + back.Summary + ")");
            }

            // an unreadable popup is left with LeftForUser too
            g = FgNew(i => new ForgedItemInfo { Confidence = 0 }, 5000);
            o = g.Task.Run(g.Env.Ctx);
            Check(o.LeftForUser != null && o.LeftForUser.Contains("not read completely") && o.StopRound, "An unreadable popup is left for the user (LeftForUser '" + o.LeftForUser + "')");

            // guard off while a popup waits
            g = FgNew(i => FgWorse(), 5000, null, new[] { "forge" }, new BattSim(BForged).Standard());
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Input.Intended.Count == 0 && o.LeftForUser != null && o.LeftForUser.Contains("guard"), "A popup on screen with the 'forge-decision' guard off is left, named (" + o.LeftForUser + ")");
            int guardRows = g.Env.History.Count("gear");
            g.Task.Run(g.Env.Ctx);
            Check(g.Env.History.Count("gear") == guardRows + 1, "...a pause the user caused is not remembered as 'still waiting': the popup is decided again once the guard is on");

            // a nothing-to-do run leaves nothing
            g = FgNew(i => FgWorse(), 5000, s => s.Forge.HammersPerRun = 2);
            o = g.Task.Run(g.Env.Ctx);
            Check(o.LeftForUser == null && !o.StopRound, "A run that sold everything leaves nothing and does not stop the round");
        }

        // ---- 7: Stop or switching off, polled by the task
        {
            FgGame g = FgNew(i => FgWorse(), 5000, s => s.Forge.HammersPerRun = 3);
            bool go = true;
            g.Env.Ctx.ShouldContinue = () => go;
            var inner = g.Task.ItemReader;
            g.Task.ItemReader = (f, o) => { if (g.Anvils == 2) go = false; return inner(f, o); };   // the second popup is read after the switch-off
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "Home.Anvil", "ForgedItem.Sell", "Home.Anvil" }) && o.LeftForUser != null && o.LeftForUser.StartsWith("Space Pistol: ", StringComparison.Ordinal) && o.StopRound,
                "ShouldContinue turns false while the second popup is read: no Sell is tapped, the popup is left for the user [" + g.Env.Taken + "] ('" + o.LeftForUser + "')");
            Check(g.Env.Sim.Current == BForged && g.Env.Ctx.Knowledge.Gear.Decision == "left for the owner" && FgrHistoryReasons(g).Contains("Stop was pressed"), "...and recorded as left for the owner with that reason (" + FgrHistoryReasons(g) + ")");
            int rows = g.Env.History.Count("gear");
            go = true;
            TaskOutcome resumed = g.Task.Run(g.Env.Ctx);
            Check(g.Env.History.Count("gear") > rows && !resumed.Summary.StartsWith("Still waiting", StringComparison.Ordinal), "A popup left because of Stop is decided again at the next run (not 'still waiting') (" + resumed.Summary + ")");

            g = FgNew(i => FgWorse(), 5000, s => s.Forge.HammersPerRun = 3);
            go = true;
            g.Env.Ctx.ShouldContinue = () => go;
            var hammers = g.Task.HammerReader;
            int reads = 0;
            g.Task.HammerReader = (f, x) => { HammerInfo h = hammers(f, x); if (++reads == 3) go = false; return h; };   // after the second sale
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(FgRepeat("Home.Anvil", "ForgedItem.Sell", 2)) && o.Status == TaskStatus.Blocked && o.Summary.Contains("Stopped: Auto forge gear was switched off or Stop was pressed") && o.LeftForUser == null,
                "ShouldContinue turns false between two items: the third anvil is not tapped, nothing is left [" + g.Env.Taken + "] (" + o.Summary + ")");

            g = FgNew(i => FgWorse(), 5000);
            g.Env.Ctx.ShouldContinue = () => false;
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Input.Intended.Count == 0 && o.Status == TaskStatus.Blocked, "ShouldContinue false from the start: not a single tap (" + o.Summary + ")");
        }

        // ---- 8: PopupOnly deals with the popup on screen and returns
        {
            FgGame g = FgNew(i => FgWorse(), 5000, null, null, new BattSim(BForged).Standard());
            g.Env.Ctx.PopupOnly = true;
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "ForgedItem.Sell" }) && o.Status == TaskStatus.Done && o.LeftForUser == null, "PopupOnly with a worse item on screen: Sell is tapped and no anvil follows [" + g.Env.Taken + "] (" + o.Summary + ")");

            g = FgNew(i => FgBetter(), 5000, null, null, new BattSim(BForged).Standard());
            g.Env.Ctx.PopupOnly = true;
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "ForgedItem.Equip" }) && o.Status == TaskStatus.Done, "...a better one is equipped, and that is all [" + g.Env.Taken + "]");

            Func<ForgedItemInfo> melee = () => { ForgedItemInfo m = BattForgedInfo(3e6, 40); m.New.Weapon = WeaponKind.Melee; return m; };
            g = FgNew(i => melee(), 5000, s => s.Forge.WeaponKindChange = "leave", null, new BattSim(BForged).Standard());
            g.Env.Ctx.PopupOnly = true;
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Input.Intended.Count == 0 && o.LeftForUser != null && o.StopRound, "...a doubtful one is left and named");

            g = FgNew(i => FgWorse(), 5000);
            g.Env.Ctx.PopupOnly = true;
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo, "PopupOnly with the game on Home: nothing is tapped, the anvil loop never starts (" + o.Summary + ")");
        }

        // ---- 5: the name plate against the own card
        {
            Func<double?, int, FgGame> plate = (power, count) =>
            {
                FgGame x = FgNew(i => FgWorse(), 5000, s => s.Forge.HammersPerRun = 1);
                int n = 0;
                x.Task.PowerReader = (f, o) => ++n <= count ? power : (double?)339e6;
                return x;
            };
            FgGame g = plate(300e6, 99);
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "Home.Anvil" }) && o.LeftForUser != null && o.LeftForUser.Contains("power changed since My stats was read"), "A name plate of 300m against an own card of 339m: left, nothing sold [" + g.Env.Taken + "] ('" + o.LeftForUser + "')");
            Check(g.Env.Ctx.Knowledge.Gear.Verdict == "unknown" && g.Env.Ctx.Knowledge.Gear.Delta == null, "...and no comparison against the stale card is published");
            g = plate(339.5e6, 99);
            g.Task.Run(g.Env.Ctx);
            Check(g.Count("ForgedItem.Sell") == 1, "339.5m against 339m (0.15%) is the same power: sold");
            g = plate(null, 99);
            g.Task.Run(g.Env.Ctx);
            Check(g.Count("ForgedItem.Sell") == 1, "An unreadable plate adds no check");
            g = plate(300e6, 1);   // one slipped reading, the second look matches
            g.Task.Run(g.Env.Ctx);
            Check(g.Count("ForgedItem.Sell") == 1, "One slipped plate reading followed by a matching one does not stop a run");

            // the real readers, the real plate on the capture
            int calls = 0;
            var sim = new BattSim(BHome).Standard().Register("w3", GameFrame("w3-forged-item.png")).Link("w3", "ForgedItem.Sell", BAfterSell).Link(BHome, "Home.Anvil", "w3");
            var env = BattNewEnv(sim, s => { s.Forge.AutoForgeGear = true; s.Forge.ReserveHammers = 100; s.Forge.HammersPerRun = 1; }, new[] { "forge", "forge-decision" });
            StatCard stale = BattOwnerCard(env.Clock.Now); stale.Power = 300e6;
            env.Ctx.Knowledge.OwnCard = stale;
            var task = new ForgeTask { HammerReader = (f, x) => { calls++; return new HammerInfo { Count = 5000, Confidence = 1 }; } };
            o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "Home.Anvil" }) && o.LeftForUser != null && o.LeftForUser.Contains("power changed"), "Real plate reader on w3-forged-item.png (339m) against an own card of 300m: left [" + string.Join(", ", env.Names) + "] ('" + o.LeftForUser + "')");

            // 10: passive watch does not compare the popup Auto forge gear left
            int rows = env.History.Count("gear");
            PassiveResult pr;
            Frame popup = GameFrame("w3-forged-item.png");
            pr = PassiveWatch.Inspect(env.Ctx, popup, new ScreenClassifier(GameOcr()).Classify(popup));
            Check(env.History.Count("gear") == rows && env.History.Read<GearRecord>("gear", 10).All(r => !r.Passive) && pr.Handled, "Passive watch skips the popup Auto forge gear itself left: no duplicate 'You forged this one yourself' row (" + pr.Summary + ")");
            Check(env.Ctx.Knowledge.Gear != null && !env.Ctx.Knowledge.Gear.Passive, "...Knowledge.Gear stays the Auto forge gear record");
        }

        // ---- 6: hammer counts printed with a suffix
        {
            FgGame g = FgNew(i => FgWorse(), 5000, s => { s.Forge.ReserveHammers = 21350; s.Forge.HammersPerRun = 1; });
            g.Task.HammerReader = (f, o) => new HammerInfo { Count = 21400, CountLow = 21300, Confidence = 1 };   // "21.4k"
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo && o.Summary.Contains("reserve"), "'21.4k' hammers against a reserve of 21,350: it may be 21,400 or 21,499 but also as low as 21,300 after the printed rounding: below the reserve, no tap (" + o.Summary + ")");
            g = FgNew(i => FgWorse(), 5000, s => { s.Forge.ReserveHammers = 21350; s.Forge.HammersPerRun = 1; });
            g.Task.HammerReader = (f, o) => new HammerInfo { Count = 21400, Confidence = 1 };   // an exact bare count
            g.Task.Run(g.Env.Ctx);
            Check(g.Count("Home.Anvil") == 1, "The same 21,400 printed as bare digits is exact: one item");
        }
    }
}
