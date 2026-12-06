using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 0.4.0 Pets: the owner 2026-11-19, "scan currently owned pets and find a combination of three that would be the best picks", with an ordered goal list
// ("100% crit, then 100% double, then 400% attack speed") that must not "sacrifice a 20% double item for a 3% crit item just to satisfy crit", also used for gear.
// The captures are AA's own of that morning (research\live-w19): p00..p12 the walk into the Pets page and down its grid, pg*-*.png 76 pet popups, r01..r04 the
// Equip / Remove round trip with the power toast over the grid. Nothing here touches an emulator.
public static partial class Tests
{
    static readonly string[] W19Pages = { "W19:p05.png", "W19:p06.png", "W19:p07.png", "W19:p08.png", "W19:p09.png", "W19:p10.png" };
    /// <summary>How far each page of <see cref="W19Pages"/> is scrolled from the top (the measured shifts of the live swipes).</summary>
    static readonly int[] W19Offsets = { 0, 465, 941, 1422, 1901, 2391 };

    static string[] W19Popups()
    {
        return Directory.GetFiles(Path.Combine(project, "research", "live-w19"), "pg*.png").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).Select(n => "W19:" + n).ToArray();
    }

    [TestGroup("PetsScreens")]
    static void PetsScreenTests()
    {
        var cls = new ScreenClassifier();
        string[] popups = W19Popups();
        Check(popups.Length == 76, "76 live pet popups (" + popups.Length + ")");
        int petInfo = 0;
        foreach (string p in popups) if (cls.Classify(GameFrame(p)).Id == ScreenId.PetInfo) petInfo++;
        Check(petInfo == popups.Length, "every live pet popup is PetInfo (" + petInfo + "/" + popups.Length + ")");
        foreach (string p in new[] { "W19:p03.png", "W19:p04.png", "W19:p11.png", "W19:r01.png", "W19:r02.png" })
            Check(cls.Classify(GameFrame(p)).Id == ScreenId.PetInfo, p + " is PetInfo");
        foreach (string p in new[] { "W19:p02.png", "W19:p06.png", "W19:p09.png", "W19:p10.png", "W19:r04.png" })
            Check(cls.Classify(GameFrame(p)).Id == ScreenId.Pets, p + " is Pets");
        // the egg popups share the close button at y 1404: they stay PetReady
        foreach (string p in new[] { "25-egg-ready-popup.png", "28-empty-slot-popup.png", "29b-right-ready-popup.png", "29e-right-empty-popup.png" })
            Check(cls.Classify(GameFrame(p)).Id == ScreenId.PetReady, p + " stays PetReady (" + cls.Classify(GameFrame(p)) + ")");
        bool remove;
        Check(ScreenClassifier.PetInfoShown(new FrameFacts(GameFrame("W19:p03.png"), null), out remove) && remove, "p03: the red Remove button (equipped)");
        Check(ScreenClassifier.PetInfoShown(new FrameFacts(GameFrame("W19:p04.png"), null), out remove) && !remove, "p04: the blue Equip button");
        Check(!ScreenClassifier.PetInfoShown(new FrameFacts(GameFrame("25-egg-ready-popup.png"), null), out remove), "the egg popup is not a pet popup");

        // the grid: whole tiles only, in rows, with the art's white middle (p09) no obstacle
        foreach (var c in new[] { ("W19:p02.png", 16), ("W19:p06.png", 20), ("W19:p07.png", 20), ("W19:p08.png", 20), ("W19:p09.png", 20), ("W19:p10.png", 10) })
        {
            List<Rect> tiles = Readers.PetTiles(GameFrame(c.Item1));
            bool aligned = tiles.All(t => Layout.PetColumnX.Contains(t.X) && t.Width == Layout.PetTileSize && t.Height >= 98 && t.Height <= 112 && t.Y > Layout.PetGridTop && t.Bottom < Layout.PetGridBottom);
            Check(tiles.Count == c.Item2 && aligned, c.Item1 + ": " + c.Item2 + " whole tiles on the columns (" + tiles.Count + ": " + string.Join(" ", tiles.Select(t => t.X + "," + t.Y)) + ")");
        }
        Check(Readers.PetTiles(GameFrame("02-home.png")).Count == 0 || cls.Classify(GameFrame("02-home.png")).Id != ScreenId.Pets, "Home is not read as a pet grid");
        Check(Readers.PetGridCovered(GameFrame("W19:r04.png")), "r04: the power toast covers the grid");
        Check(!Readers.PetGridCovered(GameFrame("W19:p06.png")) && !Readers.PetGridCovered(GameFrame("W19:p10.png")), "p06 and p10: the grid is clear");

        // the scroll is measured, not assumed
        for (int i = 0; i + 1 < W19Pages.Length; i++)
        {
            GridShift s = Readers.PetGridShifts(GameFrame(W19Pages[i]), GameFrame(W19Pages[i + 1]));
            int want = W19Offsets[i + 1] - W19Offsets[i];
            Check(s != null && Math.Abs(s.Best - want) <= 3, W19Pages[i] + " -> " + W19Pages[i + 1] + ": the best shift is about " + want + " (" + (s == null ? "none" : s.ToString()) + ")");
        }
        Check(Readers.PetGridStill(GameFrame("W19:p10.png"), GameFrame("W19:p10.png")), "the same page twice: the grid did not move (end of the list)");
        Check(!Readers.PetGridStill(GameFrame("W19:p09.png"), GameFrame("W19:p10.png")), "p09 -> p10 moved");
        // 0.5.3: the new drag moves the grid about 265 px a page live; over rows of identical eggs the frames may be unsure, but the true move stays a candidate
        for (int i = 0; i + 1 < W25PetPages.Length; i++)
        {
            GridShift s = Readers.PetGridShifts(GameFrame(W25PetPages[i]), GameFrame(W25PetPages[i + 1]));
            bool still = Readers.PetGridStill(GameFrame(W25PetPages[i]), GameFrame(W25PetPages[i + 1]));
            string what = W25PetPages[i] + " -> " + W25PetPages[i + 1] + " (" + (s == null ? "none" : s.ToString()) + (still ? ", still" : "") + ")";
            if (i + 1 >= 14) Check(still && s != null && s.Best <= 2, what + ": the end of the list reads as no move");
            else if (i + 1 == 13) Check(!still && s != null && s.Best > 150 && s.Best < 220, what + ": the last page moves less");
            else Check(!still && s != null && s.Candidates.Any(c => c.Shift >= 255 && c.Shift <= 275) && (s.Clear || i + 1 == 11) && (!s.Clear || s.Best >= 255 && s.Best <= 275), what + ": about 265 px");
        }

        // the popup reader
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the popup reads are skipped"); return; }
        PetInfoInfo r = Readers.PetInfo(GameFrame("W19:p03.png"), ocr);
        PetCard p3 = r.Pet;
        Check(r.Confidence >= 0.99 && r.RemoveButton && !r.EquipButton && p3.Equipped && p3.Rarity == "Rare" && p3.Name == "Scorpion" && Math.Abs(p3.Damage - 86.3e3) < 1 && Math.Abs(p3.Health - 226e3) < 1
            && Math.Abs(p3.Stat("Critical Damage") - 77.4) < 0.01 && Math.Abs(p3.Stat("Health") - 7.17) < 0.01 && p3.Stats.Count == 2, "p03 reads [Rare] Scorpion 86.3k / 226k, +77.4% Critical Damage, +7.17% Health, equipped (" + p3.Describe() + ")");
        PetCard p4 = Readers.PetInfo(GameFrame("W19:p04.png"), ocr).Pet;
        Check(p4.Rarity == "Epic" && p4.Name == "Tiger" && !p4.Equipped && Math.Abs(p4.Damage - 1.3e6) < 1 && Math.Abs(p4.Health - 3.42e6) < 1 && Math.Abs(p4.Stat("Melee Damage") - 14.3) < 0.01 && Math.Abs(p4.Stat("Skill Damage") - 15.6) < 0.01,
            "p04 reads [Epic] Tiger 1.3m / 3.42m, Melee Damage 14.3, Skill Damage 15.6, not equipped (" + p4.Describe() + ")");
        PetCard serpent = Readers.PetInfo(GameFrame("W19:p11.png"), ocr).Pet;
        Check(serpent.Rarity == "Legendary" && serpent.Name == "Serpent" && Math.Abs(serpent.Damage - 13e6) < 1 && Math.Abs(serpent.Health - 34.2e6) < 1 && Math.Abs(serpent.Stat("Attack Speed") - 25.1) < 0.01, "p11 reads the Legendary Serpent 13m / 34.2m (" + serpent.Describe() + ")");
        PetCard cd = Readers.PetInfo(GameFrame("W19:pg1-14.png"), ocr).Pet;
        Check(Math.Abs(cd.Stat("Skill Cooldown") + 5.27) < 0.01, "pg1-14: Skill Cooldown is read negative, as shown (" + cd.Describe() + ")");
        int clean = 0, worn = 0;
        foreach (string p in popups)
        {
            PetInfoInfo x = Readers.PetInfo(GameFrame(p), ocr);
            if (x.Confidence >= 0.99 && x.Pet.Damage > 0 && x.Pet.Health > 0 && x.Pet.Stats.Count == 2 && x.Pet.Rarity != null && !string.IsNullOrEmpty(x.Pet.Name)) clean++;
            if (x.Pet != null && x.Pet.Equipped) worn++;
        }
        Check(clean == popups.Length, "every live popup reads cleanly: rarity, name, damage, health and two substats (" + clean + "/" + popups.Length + ")");
        Check(worn == 3, "three of them are the equipped pets (Remove button) (" + worn + ")");
        PetInfoInfo notPopup = Readers.PetInfo(GameFrame("W19:p06.png"), ocr);
        Check(notPopup.Confidence == 0 && !notPopup.Ok, "the grid itself is not read as a pet popup");

        // The Ascension 3+ rarities (Heroic, Infinite, Eternal) and the Lv. 150 cap: no live capture yet, so the popup's text is scripted on a real popup frame.
        foreach (string rarity in new[] { "Heroic", "Infinite", "Eternal" })
        {
            var lines = new LinesOcr();
            lines.Answers[Layout.PetInfoText] = new[] { "[" + rarity + "] Phoenix", "52.4m Damage", "137m Health", "+31.2% Attack Speed", "+18.6% Critical Chance" };
            lines.Answers[Layout.PetInfoIconLabel] = new[] { "Lv. 150" };
            PetInfoInfo a3 = Readers.PetInfo(GameFrame("W19:p11.png"), lines);
            Check(a3.Confidence >= 0.99 && a3.Pet.Rarity == rarity && a3.Pet.Name == "Phoenix" && a3.Pet.Level == 150 && a3.Pet.Stats.Count == 2,
                "a [" + rarity + "] pet at Lv. 150 reads completely (" + a3.Pet.Describe() + ", level " + a3.Pet.Level + ")");
        }
    }

    /// <summary>An OCR that answers whole lines for exact regions and nothing anywhere else.</summary>
    sealed class LinesOcr : IOcr
    {
        public readonly Dictionary<Rect, string[]> Answers = new Dictionary<Rect, string[]>();
        public OcrLine[] Read(Frame f, Rect r, int upscale = 2) { return Read(f, r, upscale, OcrPreprocess.None); }
        public OcrLine[] Read(Frame f, Rect r, int upscale, OcrPreprocess preprocess)
        {
            foreach (var kv in Answers)
            {
                Rect want = kv.Key.Intersect(f.Bounds);
                if (want.X != r.X || want.Y != r.Y || want.Width != r.Width || want.Height != r.Height) continue;
                int i = 0;
                return kv.Value.Select(t => new OcrLine(t, new Rect(r.X, r.Y + 40 * i++, r.Width, 36), new OcrWord[0])).ToArray();
            }
            return new OcrLine[0];
        }
    }

    [TestGroup("PetsCatalog")]
    static void PetsCatalogTests()
    {
        // The panel and Upgrade's edges are forbidden; the X and Equip / Remove are pressed, and (0.6.8) the middle of Upgrade only by the war clutch's
        // verified PetInfo.Upgrade (an equipped pet's popup, guard "pet-merge"), which opens the merge picker
        var zones = Catalog.Forbidden(ScreenId.PetInfo).ToList();
        Check(zones.Count > 0 && zones.Any(z => z.Rect.Contains(240, 1140)) && zones.Any(z => z.Rect.Contains(500, 1260)) && zones.Any(z => z.Rect.Contains(540, 900)), "PetInfo: Upgrade's edges and the panel are forbidden");
        Check(!zones.Any(z => z.Rect.Contains(Catalog.PetInfo.Equip.TapX, Catalog.PetInfo.Equip.TapY)) && !zones.Any(z => z.Rect.Contains(Catalog.PetInfo.Close.TapX, Catalog.PetInfo.Close.TapY)), "...but not Equip / Remove or the X");
        Check(Catalog.All.Where(t => t.Screens.Contains(ScreenId.PetInfo) && t.Name.IndexOf("Upgrade", StringComparison.OrdinalIgnoreCase) >= 0).Select(t => t.Name + "/" + t.Guard).SequenceEqual(new[] { "PetInfo.Upgrade/pet-merge" }),
            "the one Upgrade target on the pet popup is the war clutch's, under the 'pet-merge' guard");
        Check(Catalog.PetInfo.Equip.Guard == "pets" && Catalog.PetInfo.Remove.Guard == "pets", "Equip and Remove need the 'pets' guard");

        var device = new FakeDevice(GameFrame("W19:p04.png"));
        SafeInput input = NewSafeInput(device);
        Check(input.Tap(Catalog.PetInfo.Equip, ScreenId.PetInfo, "pets").Refusal == Refusal.GuardOff, "p04: Equip is refused while the 'pets' guard is off");
        input.EnableGuard("pets");
        Check(input.Tap(Catalog.PetInfo.Equip, ScreenId.PetInfo, "pets").Ok, "...and accepted with it on (blue Equip)");
        Check(input.Tap(Catalog.PetInfo.Remove, ScreenId.PetInfo, "pets").Refusal == Refusal.VerifierFailed, "p04: Remove is refused where the button is the blue Equip");
        Check(input.Tap(Catalog.PetInfo.Close, ScreenId.PetInfo, "pets").Ok, "p04: the X is accepted");
        var device3 = new FakeDevice(GameFrame("W19:p03.png"));
        SafeInput input3 = NewSafeInput(device3);
        input3.EnableGuard("pets");
        Check(input3.Tap(Catalog.PetInfo.Remove, ScreenId.PetInfo, "pets").Ok && input3.Tap(Catalog.PetInfo.Equip, ScreenId.PetInfo, "pets").Refusal == Refusal.VerifierFailed, "p03: Remove accepted, Equip refused (the red Remove)");
        Check(device.Inputs.Count == 0 && device3.Inputs.Count == 0, "the catalog checks send nothing (dry run)");

        Frame grid = GameFrame("W19:p06.png");
        Rect tile = Readers.PetTiles(grid)[7];
        var gridDevice = new FakeDevice(grid);
        Check(NewSafeInput(gridDevice).Tap(Catalog.Pets.Tile(tile), ScreenId.Pets, "pets").Ok, "p06: a tile the reader found is accepted");
        Check(NewSafeInput(gridDevice).Tap(Catalog.Pets.Tile(new Rect(tile.X, tile.Y + 80, tile.Width, tile.Height)), ScreenId.Pets, "pets").Refusal == Refusal.VerifierFailed, "p06: a tile that is not there is refused");
        Check(NewSafeInput(new FakeDevice(GameFrame("W19:r04.png"))).Tap(Catalog.Pets.Tile(new Rect(157, 660, 106, 105)), ScreenId.Pets, "pets").Refusal == Refusal.VerifierFailed, "r04: no tile is tapped while the power toast covers the grid");
        Check(Catalog.Pets.Grid.Rect.Right < Layout.PetColumnX[0], "the grid is dragged by the white margin left of the tiles");
    }

    // ------------------------------------------------------------------ planner

    static StatCard PetCardFor(double crit = 40, double dbl = 30, double speed = 50, int pets = 3)
    {
        var c = new StatCard { Name = "Test", TotalDamage = 20e6, TotalHealth = 150e6, Weapon = WeaponKind.Ranged, Complete = true, Source = "test", Pets = pets, CapturedUtc = new DateTime(2026, 11, 19, 6, 0, 0, DateTimeKind.Utc) };
        c.Stats["Critical Chance"] = crit; c.Stats["Double Chance"] = dbl; c.Stats["Attack Speed"] = speed; c.Stats["Critical Damage"] = 120; c.Stats["Damage"] = 50; c.Stats["Health"] = 40;
        return c;
    }

    static PetCard TestPet(string name, bool equipped, params object[] stats)
    {
        var p = new PetCard { Rarity = "Epic", Name = name, Damage = 435e3, Health = 10.2e6, Equipped = equipped };
        for (int i = 0; i + 1 < stats.Length; i += 2) p.Stats[(string)stats[i]] = Convert.ToDouble(stats[i + 1]);
        return p;
    }

    static PetInventory TestInventory(params PetCard[] pets)
    {
        var inv = new PetInventory { ScannedUtc = new DateTime(2026, 11, 19, 6, 0, 0, DateTimeKind.Utc), Complete = true };
        for (int i = 0; i < pets.Length; i++) { pets[i].Index = i; inv.Pets.Add(pets[i]); }
        return inv;
    }

    static GoalOptions TestGoals(params object[] goals)
    {
        var g = new GoalOptions();
        for (int i = 0; i + 1 < goals.Length; i += 2) g.Goals.Add(new StatGoal { Stat = (string)goals[i], Target = Convert.ToDouble(goals[i + 1]) });
        g.Normalize();
        return g;
    }

    static string Names(PetPlanOption o) { return o == null ? "none" : string.Join(", ", o.Pets.Select(p => p.Split(':')[0])); }

    [TestGroup("PetsPlanner")]
    static void PetsPlannerTests()
    {
        DateTime now = new DateTime(2026, 11, 19, 7, 0, 0, DateTimeKind.Utc);

        // goal points: the order weighs, the target caps
        Check(Math.Abs(GoalScore.Weight(0, 0.6) - 1) < 1e-9 && Math.Abs(GoalScore.Weight(1, 0.6) - 0.6) < 1e-9 && Math.Abs(GoalScore.Weight(2, 0.6) - 0.36) < 1e-9, "goal weights 1, 0.6, 0.36");
        var crit = new StatGoal { Stat = "Critical Chance", Target = 100 };
        Check(Math.Abs(GoalScore.Points(crit, 0, 0.6, 50) - 50) < 1e-9 && Math.Abs(GoalScore.Points(crit, 0, 0.6, 130) - 100) < 1e-9 && Math.Abs(GoalScore.Points(crit, 1, 0.6, 50) - 30) < 1e-9, "points grow to the target and stop there");
        Check(Math.Abs(GoalScore.Points(new StatGoal { Stat = "Skill Cooldown", Target = 20 }, 0, 0.6, -10) - 50) < 1e-9, "Skill Cooldown (shown negative) counts by its size");
        Check(Math.Abs(GoalScore.Strength(10, 0) - (Math.Sqrt(1.1) - 1) * 100) < 1e-9, "strength is the combined damage and survival change");
        Check(Math.Abs(GoalScore.StrengthPoints(1, 1) - 100 * Math.Log(1.01)) < 1e-9 && Math.Abs(GoalScore.StrengthPoints(2471, 28) - GoalScore.StrengthPoints(100, 28)) < 1e-9 && GoalScore.StrengthPoints(-10, 0) < 0,
            "strength points: about one per percent, nothing past doubling (the model's +2471% survival counts as +100%), losses negative");

        // The owner's example: crit first, but 3% crit must not beat 20% double
        StatCard card = PetCardFor(pets: 0);
        PetInventory inv = TestInventory(TestPet("Crit", false, "Critical Chance", 3, "Health Regen", 1), TestPet("Double A", false, "Double Chance", 20, "Health Regen", 1),
            TestPet("Double B", false, "Double Chance", 20, "Health Regen", 1), TestPet("Double C", false, "Double Chance", 20, "Health Regen", 1));
        GoalOptions theOwner = TestGoals("Critical Chance", 100, "Double Chance", 100, "Attack Speed", 400);
        PetPlan plan = PetPlanner.Plan(card, inv, theOwner, now);
        Check(plan.Best != null && plan.Best.Pets.Count == 3 && !Names(plan.Best).Contains("Crit"), "crit first, yet three 20% double pets beat a 3% crit pet (" + Names(plan.Best) + "; " + plan.Summary + ")");
        Check(plan.Reasons.Any(x => x.StartsWith("Double Chance: 30% now, 90% with this set", StringComparison.Ordinal)), "the reasons show Double Chance 30% -> 90% (" + string.Join(" | ", plan.Reasons) + ")");

        // ...and a big crit pet is taken over a small double one
        inv = TestInventory(TestPet("Crit", false, "Critical Chance", 15), TestPet("Double A", false, "Double Chance", 4), TestPet("Double B", false, "Double Chance", 20), TestPet("Double C", false, "Double Chance", 20));
        plan = PetPlanner.Plan(card, inv, theOwner, now);
        Check(Names(plan.Best).Contains("Crit") && !Names(plan.Best).Contains("Double A"), "15% crit beats 4% double (" + Names(plan.Best) + ")");

        // a goal that is reached stops counting: crit at 98% gains 2 points at most
        inv = TestInventory(TestPet("Crit", false, "Critical Chance", 12), TestPet("Speed A", false, "Attack Speed", 25), TestPet("Speed B", false, "Attack Speed", 25), TestPet("Speed C", false, "Attack Speed", 25));
        plan = PetPlanner.Plan(PetCardFor(crit: 98, pets: 0), inv, theOwner, now);
        Check(!Names(plan.Best).Contains("Crit") && plan.Reasons.Any(x => x.StartsWith("Critical Chance", StringComparison.Ordinal)), "crit at 98% of 100%: the crit pet loses to Attack Speed (" + Names(plan.Best) + ")");

        // the goals steer the pick: Lifesteal wanted beats raw damage; without goals, strength decides
        Func<PetInventory> mixed = () => TestInventory(TestPet("Life A", false, "Lifesteal", 20), TestPet("Life B", false, "Lifesteal", 20), TestPet("Life C", false, "Lifesteal", 20),
            TestPet("Dmg A", false, "Damage", 25), TestPet("Dmg B", false, "Damage", 25), TestPet("Dmg C", false, "Damage", 25));
        PetPlan life = PetPlanner.Plan(card, mixed(), TestGoals("Lifesteal", 100), now);
        PetPlan none = PetPlanner.Plan(card, mixed(), new GoalOptions(), now);
        Check(Names(life.Best) == "[Epic] Life A, [Epic] Life B, [Epic] Life C", "a Lifesteal goal picks the three lifesteal pets (" + Names(life.Best) + "; " + life.Summary + " | " + string.Join(" | ", life.Reasons) + " | alts " + string.Join(" / ", life.Alternatives.Select(x => Names(x) + " " + x.Score.ToString("0.0") + " g" + x.GoalPoints.ToString("0.0") + " s" + x.StrengthPercent.ToString("0.0"))) + " | best " + life.Best.Score.ToString("0.0") + " g" + life.Best.GoalPoints.ToString("0.0") + " s" + life.Best.StrengthPercent.ToString("0.0") + ")");
        Check(Names(none.Best).Contains("Dmg") && none.Reasons.Any(x => x.Contains("strength alone")), "no goals: strength decides (" + Names(none.Best) + "; " + string.Join(" | ", none.Reasons) + ")");
        Check(none.Best.StrengthPercent > 0 && none.Best.Score >= none.Alternatives.Select(a => a.Score).DefaultIfEmpty(0).Max(), "the best set scores at least as high as each alternative");

        // already wearing the best: nothing to do; a tiny gain is not worth the taps
        PetInventory wearing = TestInventory(TestPet("Double A", true, "Double Chance", 20), TestPet("Double B", true, "Double Chance", 20), TestPet("Double C", true, "Double Chance", 20), TestPet("Crit", false, "Critical Chance", 3));
        plan = PetPlanner.Plan(PetCardFor(dbl: 90), wearing, theOwner, now);
        Check(plan.AlreadyBest && plan.Summary.StartsWith("The pets you have equipped are already the best set", StringComparison.Ordinal), "wearing the best three: AlreadyBest (" + plan.Summary + ")");
        PetInventory almost = TestInventory(TestPet("Speed A", true, "Attack Speed", 20), TestPet("Speed B", true, "Attack Speed", 20), TestPet("Speed C", true, "Attack Speed", 20), TestPet("Speed D", false, "Attack Speed", 20.1));
        plan = PetPlanner.Plan(PetCardFor(speed: 110), almost, TestGoals("Attack Speed", 400), now);
        Check(plan.AlreadyBest, "a set better by a hair (0.1% Attack Speed) is not worth a swap (" + plan.Summary + ")");

        // missing data
        plan = PetPlanner.Plan(null, inv, theOwner, now);
        Check(plan.Best == null && plan.Summary.StartsWith("Your stats (My stats) are needed", StringComparison.Ordinal), "no stat card: no pick, and it says why (" + plan.Summary + ")");
        plan = PetPlanner.Plan(card, new PetInventory(), theOwner, now);
        Check(plan.Best == null && plan.Summary.StartsWith("No pets were read", StringComparison.Ordinal), "no pets: no pick (" + plan.Summary + ")");
        PetInventory partial = TestInventory(TestPet("Double A", false, "Double Chance", 20));
        partial.Complete = false; partial.Note = "the scroll could not be measured";
        plan = PetPlanner.Plan(card, partial, theOwner, now);
        Check(plan.Best != null && plan.Best.Pets.Count == 1 && plan.Warnings.Any(w => w.Contains("the scroll could not be measured")), "an incomplete scan still picks, with a warning (" + string.Join(" | ", plan.Warnings) + ")");
        plan = PetPlanner.Plan(PetCardFor(pets: 3), TestInventory(TestPet("Double A", true, "Double Chance", 20)), theOwner, now);
        Check(plan.Warnings.Count > 0, "the card's 3 pets against 1 equipped pet read is warned about (" + string.Join(" | ", plan.Warnings) + ")");

        // identical copies are kept apart (up to three) and the order of goals is the only thing that differs between these two plans
        PetPlan speedFirst = PetPlanner.Plan(card, mixed(), TestGoals("Damage", 100, "Lifesteal", 100), now), lifeFirst = PetPlanner.Plan(card, mixed(), TestGoals("Lifesteal", 100, "Damage", 100), now);
        Check(speedFirst.Best.Goals.Count == 2 && lifeFirst.Best.Goals.Count == 2 && lifeFirst.Best.Goals[0].Stat == "Lifesteal", "the goals are kept in their order (" + string.Join(",", lifeFirst.Best.Goals.Select(g => g.Stat)) + ")");

        // the goals' editor rules
        GoalOptions messy = new GoalOptions { Step = 7, StrengthWeight = -2 };
        messy.Goals.Add(new StatGoal { Stat = "critical chance", Target = 100 });
        messy.Goals.Add(new StatGoal { Stat = "Critical Chance", Target = 50 });
        messy.Goals.Add(new StatGoal { Stat = "Nonsense", Target = 10 });
        messy.Goals.Add(new StatGoal { Stat = "Double Chance", Target = 0 });
        messy.Goals.Add(new StatGoal { Stat = "Skill Cooldown", Target = -20 });
        for (int i = 0; i < 12; i++) messy.Goals.Add(new StatGoal { Stat = Parse.StatNames[i % Parse.StatNames.Length], Target = 10 });
        messy.Normalize();
        Check(messy.Goals[0].Stat == "Critical Chance" && messy.Goals[0].Target == 100 && messy.Goals[1].Stat == "Skill Cooldown" && messy.Goals[1].Target == 20, "goals: names matched, duplicates, unknown stats and zero targets dropped, sizes kept (" + string.Join(", ", messy.Goals) + ")");
        Check(messy.Goals.Count <= GoalOptions.MaxGoals && messy.Step == 1 && messy.StrengthWeight == 0, "at most 8 goals, step and weight clamped (" + messy.Goals.Count + ", " + messy.Step + ", " + messy.StrengthWeight + ")");

        // the swap the task makes
        PetCard a = TestPet("A", true, "Damage", 1), b = TestPet("B", true, "Damage", 2), c = TestPet("C", true, "Damage", 3), d = TestPet("D", false, "Damage", 4), e = TestPet("E", false, "Damage", 5);
        List<PetCard> remove, add;
        PetTask.Diff(new List<PetCard> { a, b, c }, new List<PetCard> { a, d, e }, out remove, out add);
        Check(string.Join(",", remove.Select(p => p.Name)) == "B,C" && string.Join(",", add.Select(p => p.Name)) == "D,E", "swap: remove B and C, equip D and E (A stays)");
        PetTask.Diff(new List<PetCard> { a, b }, new List<PetCard> { a, b, d }, out remove, out add);
        Check(remove.Count == 0 && add.Count == 1 && add[0].Name == "D", "an empty slot is filled without removing anything");

        // the live roster: 76 real pets, timed
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the live roster plan is skipped"); return; }
        PetInventory live = new PetInventory { ScannedUtc = now, Complete = true };
        foreach (string p in W19Popups()) { PetCard pc = Readers.PetInfo(GameFrame(p), ocr).Pet; pc.Index = live.Pets.Count; live.Pets.Add(pc); }
        StatCard liveCard = PetCardFor();
        liveCard.Weapon = WeaponKind.Melee;
        var watch = Stopwatch.StartNew();
        PetPlan lp = PetPlanner.Plan(liveCard, live, theOwner, now);
        watch.Stop();
        Check(lp.Best != null && lp.Best.Pets.Count == 3 && lp.Alternatives.Count > 0, "the live roster gives three pets and alternatives (" + Names(lp.Best) + "; " + lp.Summary + ")");
        Check(watch.ElapsedMilliseconds < 3000, "...in under 3 s (" + watch.ElapsedMilliseconds + " ms for " + live.Pets.Count + " pets)");
        Check(lp.Current != null && lp.Best.Score >= lp.Current.Score - 1e-6, "...scoring at least what is worn now (" + lp.Best.Score.ToString("0.0") + " vs " + lp.Current.Score.ToString("0.0") + ")");
    }

    [TestGroup("PetsGear")]
    static void PetsGearTests()
    {
        StatCard card = PetCardFor();
        var opt = new ForgeOptions();
        GoalOptions theOwner = TestGoals("Critical Chance", 100, "Double Chance", 100);
        // a slightly weaker item that brings 12% crit is kept (Sell -> Equip), within the loss limits
        ItemCard worn = FgItem("Damage", WeaponKind.Ranged, 1e6, "Critical Damage"), critItem = FgItem("Damage", WeaponKind.Ranged, 1e6, "Critical Damage");
        critItem.Stats.Clear(); critItem.Stats["Critical Chance"] = 12; critItem.Stats["Critical Damage"] = 10;
        GearDecision plain = GearPolicy.Decide(FgDelta(-0.4, 0), worn, critItem, opt);
        GearDecision goal = GearPolicy.Decide(FgDelta(-0.4, 0), worn, critItem, opt, theOwner, card);
        Check(plain.Action == GearAction.Sell && goal.Action == GearAction.Equip && goal.Reason.Contains("goals"), "12% crit on a near-equal item: sold without goals, equipped with them (" + plain.Action + " / " + goal.Action + ": " + goal.Reason + ")");
        // ...but never when it loses more than the limits allow
        GearDecision big = GearPolicy.Decide(FgDelta(-30, -30), worn, critItem, opt, theOwner, card);
        Check(big.Action != GearAction.Equip, "a big loss is never equipped for a goal (" + big.Action + ")");
        // a stronger item that throws away 20% double is sold when the goal loss outweighs its strength
        ItemCard dblWorn = FgItem("Damage", WeaponKind.Ranged, 1e6, "Critical Damage");
        dblWorn.Stats.Clear(); dblWorn.Stats["Double Chance"] = 20;
        ItemCard plainNew = FgItem("Damage", WeaponKind.Ranged, 1e6, "Critical Damage");
        GearDecision strong = GearPolicy.Decide(FgDelta(1, 0), dblWorn, plainNew, opt), steered = GearPolicy.Decide(FgDelta(1, 0), dblWorn, plainNew, opt, theOwner, card);
        Check(strong.Action == GearAction.Equip && steered.Action == GearAction.Sell, "1% stronger but -20% Double Chance: equipped without goals, sold with them (" + strong.Action + " / " + steered.Action + ": " + steered.Reason + ")");
        theOwner.UseForGear = false;
        Check(GearPolicy.Decide(FgDelta(1, 0), dblWorn, plainNew, opt, theOwner, card).Action == GearAction.Equip, "'use my goals for gear' off: the plain decision");
        Check(GearPolicy.Decide(FgDelta(1, 0), dblWorn, plainNew, opt, TestGoals("Double Chance", 100), null).Action == GearAction.Equip, "no stat card: the plain decision");
    }

    [TestGroup("PetsStore")]
    static void PetsStoreTests()
    {
        var a = new AutomationSettings();
        a.Normalize();
        Check(a.Pets != null && a.Pets.Enabled && !a.Pets.AutoEquip && a.Goals != null && a.Goals.Goals.Count == 0 && a.Goals.UseForGear, "defaults: Pets on, no auto-equip, no goals, goals used for gear");
        Check(!EngineHost.DeriveGuards(a).Contains("pets"), "no 'pets' guard by default");
        a.Pets.AutoEquip = true;
        Check(EngineHost.DeriveGuards(a).Contains("pets"), "auto-equip opens the 'pets' guard");
        a.Pets.Enabled = false;
        Check(!EngineHost.DeriveGuards(a).Contains("pets"), "...but not with the Pets task off");

        // settings survive a save
        string spath = Path.Combine(scratch, "pets-settings-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
        var s = new Settings();
        s.Automation.Goals = TestGoals("Critical Chance", 100, "Double Chance", 100, "Attack Speed", 400);
        s.Automation.Goals.Step = 0.5;
        s.Automation.Pets.AutoEquip = true;
        s.Save(spath);
        Settings back = Settings.Load(spath, w => { });
        Check(string.Join(", ", back.Automation.Goals.Goals) == "Critical Chance 100%, Double Chance 100%, Attack Speed 400%" && back.Automation.Goals.Step == 0.5 && back.Automation.Pets.AutoEquip, "the goals, their order and the pet options are saved (" + string.Join(", ", back.Automation.Goals.Goals) + ")");

        // the scan survives a restart
        string kpath = Path.Combine(scratch, "pets-knowledge-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
        PetInventory inv = TestInventory(TestPet("Double A", true, "Double Chance", 20), TestPet("Crit", false, "Critical Chance", 3, "Skill Cooldown", -4));
        inv.Plan = PetPlanner.Plan(PetCardFor(), inv, TestGoals("Double Chance", 100), inv.ScannedUtc);
        Check(new KnowledgeStore(kpath).Save(new Knowledge { Pets = inv }), "Knowledge.Pets is saved");
        var k = new Knowledge();
        var store = new KnowledgeStore(kpath);
        Check(store.Load(k) && store.Warnings.Count == 0 && k.Pets != null && k.Pets.Pets.Count == 2 && k.Pets.Pets[1].Stat("skill cooldown") == -4 && k.Pets.Pets[0].Equipped && k.Pets.Complete && k.Pets.Plan != null && k.Pets.Plan.Best != null,
            "...and loads with the pets, their substats (any case), the equipped flag and the plan");
        string json = File.ReadAllText(kpath);
        File.WriteAllText(kpath, json.Replace("\"index\"", "\"ignored\""));
        Check(new KnowledgeStore(kpath).Load(new Knowledge()), "a file whose pets lack their index still loads");
    }

    // ------------------------------------------------------------------ the task on the live captures

    sealed class PetWorld
    {
        /// <summary>Called after each Remove / Equip press (0.6.8: a test stops the run there).</summary>
        public Action OnPress;
        public CoreEnv Env;
        public string Page;
        public readonly Dictionary<string, string> Opened = new Dictionary<string, string>();
        public readonly List<string> Pressed = new List<string>();
    }

    static int W19Row(Rect tile, int page) { return (int)Math.Round((tile.Y + W19Offsets[page] - Layout.PetGridTop) / 165.0); }

    /// <summary>
    /// The Pets page as it scrolled live (p05 at the top .. p10 at the bottom). Each place in the grid opens one popup: the captures in order (the first row,
    /// three equipped pets and a locked Serpent, is the same in both), then a few again for the places the captures did not cover. The X, Remove and Equip go
    /// back to the page (the sim's popups do not change their button).
    /// </summary>
    static PetWorld NewPetWorld(Action<AutomationSettings> tweak = null)
    {
        var w = new PetWorld { Page = W19Pages[0] };
        string[] popups = W19Popups();
        var places = new SortedSet<int>();
        for (int i = 0; i < W19Pages.Length; i++)
            foreach (Rect t in Readers.PetTiles(GameFrame(W19Pages[i]))) places.Add(W19Row(t, i) * 5 + Array.IndexOf(Layout.PetColumnX, t.X));
        List<int> order = places.ToList();
        var sim = new CoreSim(W19Pages[0]);
        for (int i = 0; i < W19Pages.Length; i++)
        {
            int index = i;
            string page = W19Pages[i];
            sim.LinkAt(page, Layout.PetGrid, (x, y) =>
            {
                Rect t = Readers.PetTiles(GameFrame(page)).FirstOrDefault(r => r.Contains(x, y));
                if (t.Width == 0) return null;
                int k = order.IndexOf(W19Row(t, index) * 5 + Array.IndexOf(Layout.PetColumnX, t.X));
                if (k < 0) return null;
                string popup = k < popups.Length ? popups[k] : popups[4 + (k - popups.Length)];   // past the captures: unequipped pets again
                w.Page = page;
                w.Opened[order[k].ToString()] = popup;
                return popup;
            });
            sim.OnSwipe(page, (x1, y1, x2, y2, ms) => y1 > y2 ? W19Pages[Math.Min(index + 1, W19Pages.Length - 1)] : W19Pages[0]);
            sim.Link(page, Catalog.Nav.ClosePanel, HomeFrame);
        }
        foreach (string p in popups)
        {
            string popup = p;
            sim.Link(popup, Catalog.PetInfo.Close, () => w.Page);
            sim.Link(popup, Catalog.PetInfo.Remove, () => { w.Pressed.Add(popup); if (w.OnPress != null) w.OnPress(); return w.Page; });   // Equip and Remove share the button
        }
        sim.Link(HomeFrame, Catalog.Nav.Panel, W19Pages[0]);
        w.Env = NewCore(sim, false, tweak);
        w.Env.Ctx.Knowledge.OwnCard = PetCardFor();
        w.Env.Ctx.Knowledge.OwnCard.Weapon = WeaponKind.Melee;
        w.Env.Ctx.Settings.Goals = TestGoals("Critical Chance", 100, "Double Chance", 100, "Attack Speed", 400);
        return w;
    }

    /// <summary>
    /// 0.5.3: the owner's whole pet list live (2026-11-25, research\live-w25\pets): s00 at the top .. s13 the end with the 0.5.3 drag (s14 and s15 the same),
    /// and f00 .. f07 with the old fling (f08 and f09 the same). Pets come first, then rows of eggs (not tiles) and a row of locked pets between them.
    /// </summary>
    static readonly string[] W25PetPages = new[] { "W25:pets/s00-before-scroll.png" }.Concat(Enumerable.Range(1, 15).Select(i => "W25:pets/s" + i.ToString("D2") + ".png")).ToArray();
    static readonly string[] W25PetFlings = new[] { "W25:pets/f00-before-scroll.png" }.Concat(Enumerable.Range(1, 9).Select(i => "W25:pets/f" + i.ToString("D2") + ".png")).ToArray();

    /// <summary>How far each page is scrolled from the top: each move's best shift, or, when the frames are unsure, the candidate nearest the clear moves' average.</summary>
    static int[] PetOffsets(string[] pages)
    {
        var offsets = new int[pages.Length];
        var clear = new List<int>();
        for (int i = 1; i < pages.Length; i++)
        {
            GridShift s = Readers.PetGridShifts(GameFrame(pages[i - 1]), GameFrame(pages[i]));
            int m = 0;
            if (s != null && s.Candidates.Count > 0)
            {
                m = s.Clear || clear.Count == 0 ? s.Best : s.Candidates.OrderBy(c => Math.Abs(c.Shift - clear.Average())).First().Shift;
                if (s.Clear && m > 2) clear.Add(m);
            }
            offsets[i] = offsets[i - 1] + (m > 2 ? m : 0);
        }
        return offsets;
    }

    sealed class PetCaptureWorld
    {
        public CoreEnv Env;
        public string Page;
        public int Current = -1, Places;
        public readonly Dictionary<int, int> Opened = new Dictionary<int, int>();
    }

    /// <summary>
    /// A live capture of the pet list as a world: each page scrolls to the next, and each place opens one popup. The popup's text stands in through
    /// <see cref="PetTask.ReadPopup"/> (<see cref="CapturePetPopup"/>): every place a different pet, so a row read twice or skipped shows.
    /// </summary>
    static PetCaptureWorld NewPetCaptureWorld(string[] pages)
    {
        var w = new PetCaptureWorld { Page = pages[0] };
        int[] offsets = PetOffsets(pages);
        Func<Rect, int, int> place = (t, page) => (int)Math.Round((t.Y + offsets[page] - Layout.PetGridTop) / (double)Layout.PetPitch) * 5 + Array.IndexOf(Layout.PetColumnX, t.X);
        var places = new HashSet<int>();
        for (int i = 0; i < pages.Length; i++)
            foreach (Rect t in Readers.PetTiles(GameFrame(pages[i]))) places.Add(place(t, i));
        w.Places = places.Count;
        string popup = W19Popups()[0];
        var sim = new CoreSim(pages[0]);
        for (int i = 0; i < pages.Length; i++)
        {
            int index = i;
            string page = pages[i];
            sim.LinkAt(page, Layout.PetGrid, (x, y) =>
            {
                Rect t = Readers.PetTiles(GameFrame(page)).FirstOrDefault(r => r.Contains(x, y));
                if (t.Width == 0) return null;
                w.Current = place(t, index);
                w.Page = page;
                int n;
                w.Opened[w.Current] = w.Opened.TryGetValue(w.Current, out n) ? n + 1 : 1;
                return popup;
            });
            sim.OnSwipe(page, (x1, y1, x2, y2, ms) => y1 > y2 ? pages[Math.Min(index + 1, pages.Length - 1)] : pages[0]);
            sim.Link(page, Catalog.Nav.ClosePanel, HomeFrame);
        }
        sim.Link(popup, Catalog.PetInfo.Close, () => w.Page);
        sim.Link(HomeFrame, Catalog.Nav.Panel, pages[0]);
        w.Env = NewCore(sim, false);
        w.Env.Ctx.Knowledge.OwnCard = PetCardFor();
        return w;
    }

    static PetInfoInfo CapturePetPopup(PetCaptureWorld w)
    {
        var card = new PetCard { Rarity = "Rare", Name = "Ostrich", Damage = 30000, Health = 200000, Equipped = w.Current < 3 };
        card.Stats["Critical Chance"] = 1 + w.Current * 0.01;
        return new PetInfoInfo { Pet = card, RemoveButton = w.Current < 3, EquipButton = w.Current >= 3 };
    }

    [TestGroup("PetsTask")]
    static void PetsTaskTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: the Pets task runs are skipped"); return; }

        // a full scan: every pet once, the end of the list seen, a plan, and nothing but tiles, X and scrolls pressed
        {
            PetWorld w = NewPetWorld();
            TaskOutcome o = new PetTask().Run(w.Env.Ctx);
            PetInventory inv = w.Env.Ctx.Knowledge.Pets;
            Check(o.Status == TaskStatus.Done && inv != null && inv.Pets.Count == 81 && inv.Unread == 0 && inv.Complete, "Pets: the whole grid is read once, 81 pets (the eggs skipped), end confirmed (" + o.Status + ": " + o.Summary + "; " + (inv == null ? "none" : inv.Pets.Count + " pets, unread " + inv.Unread + ", complete " + inv.Complete + ", " + inv.Note) + ")");
            Check(w.Opened.Count == 81 && w.Env.Taps.Count(t => t.StartsWith("Pets.Tile@", StringComparison.Ordinal)) == 81, "...each tile's popup opened exactly once (" + w.Opened.Count + ")");
            Check(inv != null && inv.EquippedPets().Count == 3, "...the three equipped pets are known (" + (inv == null ? 0 : inv.EquippedPets().Count) + ")");
            Check(inv != null && inv.Plan != null && inv.Plan.Best != null && inv.Plan.Best.Pets.Count == 3, "...and the best three are worked out (" + (inv == null || inv.Plan == null ? "no plan" : inv.Plan.Summary) + ")");
            string[] kinds = w.Env.Input.Intended.Select(i => i.Kind == "swipe" ? "swipe" : i.Name.StartsWith("Pets.Tile@", StringComparison.Ordinal) ? "tile" : i.Name).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Check(string.Join(",", kinds) == "Nav.ClosePanel,PetInfo.Close,swipe,tile", "...pressing only tiles, the popup's X, scrolls and the way out (" + string.Join(",", kinds) + ")");
            Check(w.Pressed.Count == 0 && !w.Env.Taps.Any(t => t.StartsWith("PetInfo.Equip", StringComparison.Ordinal) || t.StartsWith("PetInfo.Remove", StringComparison.Ordinal)), "...and no pet is equipped or removed unless asked");
            Check(w.Env.History.Records.Any(r => r.Key == "pets"), "the scan goes into the history");
            Check(o.NextDueUtc.HasValue && (o.NextDueUtc.Value - w.Env.Sim.Clock.Now).TotalHours > 20, "next scan in about a day (" + o.NextDueUtc + ")");
            TasksSafe("Pets scan", w.Env);

            // a second run the same day does nothing
            int before = w.Env.Input.Intended.Count;
            TaskOutcome again = new PetTask().Run(w.Env.Ctx);
            Check(again.Status == TaskStatus.NothingToDo && w.Env.Input.Intended.Count == before, "a fresh scan is not repeated (" + again.Status + ": " + again.Summary + ")");

            // asked to equip, but without the 'pets' guard: refused with a note, nothing changed
            w.Env.Ctx.Knowledge.PetEquipRequestedUtc = w.Env.Sim.Clock.Now;
            TaskOutcome noGuard = new PetTask().Run(w.Env.Ctx);
            Check(!w.Env.Taps.Any(t => t == "PetInfo.Equip" || t == "PetInfo.Remove") && !string.IsNullOrEmpty(w.Env.Ctx.Knowledge.Pets.EquipNote) && w.Env.Ctx.Knowledge.PetEquipRequestedUtc == null,
                "equip asked without the 'pets' guard: no Equip / Remove, a note, and the request cleared (" + noGuard.Status + "; " + w.Env.Ctx.Knowledge.Pets.EquipNote + ")");
            TasksSafe("Pets equip without guard", w.Env);
        }

        // asked to equip with the guard on: the worn pets that are not in the best set are removed, then the new ones equipped
        {
            PetWorld w = NewPetWorld();
            w.Env.Input.EnableGuard("pets");
            w.Env.Ctx.Knowledge.PetEquipRequestedUtc = w.Env.Sim.Clock.Now;
            TaskOutcome o = new PetTask().Run(w.Env.Ctx);
            PetInventory inv = w.Env.Ctx.Knowledge.Pets;
            int removes = w.Env.Taps.Count(t => t == "PetInfo.Remove"), equips = w.Env.Taps.Count(t => t == "PetInfo.Equip");
            int firstEquip = Array.IndexOf(w.Env.Taps, "PetInfo.Equip"), lastRemove = Array.LastIndexOf(w.Env.Taps, "PetInfo.Remove");
            Check(inv != null && inv.Plan != null && equips >= 1 && equips <= 3 && removes == equips && (removes == 0 || lastRemove < firstEquip),
                "equip: removes first, then as many equips, at most three (" + removes + " removes, " + equips + " equips; " + o.Status + ": " + o.Summary + "; " + (inv == null ? "" : inv.EquipNote) + ")");
            Check(w.Env.Ctx.Knowledge.PetEquipRequestedUtc == null && inv.EquippedUtc.HasValue, "...the request is cleared and the time noted");
            TasksSafe("Pets equip", w.Env);
        }

        // 0.6.8: a stop request right after the first Remove: no more pets come off, but the Equips are finished so no slot is left empty
        {
            PetWorld w = NewPetWorld();
            w.Env.Input.EnableGuard("pets");
            w.Env.Ctx.Knowledge.PetEquipRequestedUtc = w.Env.Sim.Clock.Now;
            var cts = new System.Threading.CancellationTokenSource();
            w.Env.Ctx.Cancel = cts.Token;
            w.Env.Ctx.SleepIgnoringCancel = w.Env.Ctx.Sleep;
            w.OnPress = () => { if (w.Pressed.Count == 1) cts.Cancel(); };
            new PetTask().Run(w.Env.Ctx);
            PetInventory inv = w.Env.Ctx.Knowledge.Pets;
            int removes = w.Env.Taps.Count(t => t == "PetInfo.Remove"), equips = w.Env.Taps.Count(t => t == "PetInfo.Equip");
            Check(cts.IsCancellationRequested && removes == 1 && equips >= 1 && inv != null && (inv.EquipNote ?? "").Contains("stop request"),
                "pets: stop after the first Remove: no more come off, and the Equips are still made (" + removes + " removes, " + equips + " equips; " + (inv == null ? "" : inv.EquipNote) + ")");
            TasksSafe("Pets equip finished after a stop", w.Env);
        }

        // 0.5.3: the owner's whole live pet list, paged with the new drag and with the old fling: the same pets, each read once, the end confirmed
        int livePlaces = -1;
        foreach (var run in new[] { (name: "the 0.5.3 drag", pages: W25PetPages), (name: "the old fling", pages: W25PetFlings) })
        {
            PetCaptureWorld w = NewPetCaptureWorld(run.pages);
            if (livePlaces < 0) livePlaces = w.Places;
            else Check(w.Places == livePlaces, "both live captures show the same " + livePlaces + " pet places (" + w.Places + " with " + run.name + ")");
            var task = new PetTask();
            task.ReadPopup = (ctx, f) => CapturePetPopup(w);
            TaskOutcome o = task.Run(w.Env.Ctx);
            PetInventory inv = w.Env.Ctx.Knowledge.Pets;
            var read = inv == null ? new List<int>() : inv.Pets.Select(c => (int)Math.Round((c.Stat("Critical Chance") - 1) * 100)).ToList();
            Check(o.Status == TaskStatus.Done && inv != null && inv.Complete && inv.Unread == 0 && read.Count == w.Places && read.Distinct().Count() == w.Places,
                "live pets with " + run.name + ": all " + w.Places + " read once, end confirmed (" + o.Status + ": " + o.Summary + "; read " + read.Count + ", distinct " + read.Distinct().Count()
                + (inv == null ? "" : ", complete " + inv.Complete + ", " + inv.Note) + ")");
            Check(w.Opened.Count == w.Places && w.Opened.Values.Sum() - w.Places <= 3, "...each place opened, few extra popups (" + w.Opened.Count + " places, " + (w.Opened.Values.Sum() - w.Places) + " extra)");
            Check(w.Env.Sim.State == HomeFrame, "...and the game is left on Home");
            TasksSafe("Pets, live list, " + run.name, w.Env);
        }
    }
}
