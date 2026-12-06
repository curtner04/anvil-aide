using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The Mounts finder (0.5.0, the owner 2026-11-25): the Mounts popup over Home, its grid, the mount popups, the planner with one slot and the task, all against
// the live captures in research\live-w25 (read only: nothing was equipped, upgraded or summoned while they were taken).
static partial class Tests
{
    const string W25Home = "W25:h01-home.png";

    static string[] W25Popups()
    {
        return Directory.GetFiles(Path.Combine(project, "research", "live-w25"), "mi*.png").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).Select(n => "W25:" + n).ToArray();
    }

    static readonly string[] W25Grids = { "W25:g00-mounts.png", "W25:g01-mounts.png", "W25:g02-mounts.png", "W25:g03-mounts-from-home.png", "W25:s10-back-at-top.png",
        "W25:g04-mounts-grey-summon.png" };   // 0.5.4: the Summon button grey (13 keys, Summon costs 47; live 2026-11-25 14:31)
    /// <summary>The grid at the top, then after each upward drag; s08 is the end of the list and s09 the same again.</summary>
    static readonly string[] W25Scrolls = { "W25:g00-mounts.png", "W25:s01-scroll.png", "W25:s02-scroll.png", "W25:s03-scroll.png", "W25:s04-scroll.png", "W25:s05-scroll.png",
        "W25:s06-scroll.png", "W25:s07-scroll.png", "W25:s08-scroll.png", "W25:s09-scroll.png" };
    /// <summary>
    /// The same 121 mounts scrolled with 0.5.1's page drag, (158,1150)->(158,950) in 1200 ms (live 2026-11-25 11:05, research\live-w25\scan2): the top,
    /// then each drag; s12 is the end of the list (one tile in the last row) and s13 the same again.
    /// </summary>
    static readonly string[] W25Scan2 = new[] { "W25:scan2/g01-before-scroll.png" }.Concat(Enumerable.Range(1, 13).Select(i => "W25:scan2/s" + i.ToString("D2") + ".png")).ToArray();

    [TestGroup("MountsScreens")]
    static void MountsScreenTests()
    {
        var cls = new ScreenClassifier();
        Check(cls.Classify(GameFrame(W25Home)).Id == ScreenId.Home, "h01 is Home (" + cls.Classify(GameFrame(W25Home)) + ")");
        foreach (string g in W25Grids.Concat(W25Scrolls.Skip(1)))
            Check(cls.Classify(GameFrame(g)).Id == ScreenId.Mounts, g + " is Mounts (" + cls.Classify(GameFrame(g)) + ")");
        foreach (string p in W25Popups())
            Check(cls.Classify(GameFrame(p)).Id == ScreenId.MountInfo, p + " is MountInfo (" + cls.Classify(GameFrame(p)) + ")");
        // the pet screens stay what they were
        foreach (string p in new[] { "W19:p03.png", "W19:p04.png", "W19:p11.png" })
            Check(cls.Classify(GameFrame(p)).Id == ScreenId.PetInfo, p + " is still PetInfo (" + cls.Classify(GameFrame(p)) + ")");
        foreach (string p in new[] { "W19:p06.png", "W19:p10.png" })
            Check(cls.Classify(GameFrame(p)).Id == ScreenId.Pets, p + " is still Pets (" + cls.Classify(GameFrame(p)) + ")");
        ScreenId egg = cls.Classify(GameFrame("25-egg-ready-popup.png")).Id;
        Check(egg != ScreenId.MountInfo && egg != ScreenId.Mounts, "the egg popup is neither mount screen (" + egg + ")");

        bool remove;
        Check(ScreenClassifier.MountInfoShown(new FrameFacts(GameFrame("W25:mi01.png"), null), out remove) && remove, "mi01: the red Remove button (the equipped Lily Pad)");
        Check(ScreenClassifier.MountInfoShown(new FrameFacts(GameFrame("W25:mi02.png"), null), out remove) && !remove, "mi02: the blue Equip button");
        Check(ScreenClassifier.MountInfoShown(new FrameFacts(GameFrame("W25:mi16.png"), null), out remove) && !remove, "mi16: a locked mount still shows Equip");
        Check(!ScreenClassifier.MountInfoShown(new FrameFacts(GameFrame("W19:p03.png"), null), out remove), "a pet popup (over the Pets page) is not a mount popup");
        Check(!ScreenClassifier.MountsShown(new FrameFacts(GameFrame("W19:p06.png"), null)) && !ScreenClassifier.MountsShown(new FrameFacts(GameFrame(W25Home), null)), "neither the pet grid nor Home is the Mounts popup");
        // 0.5.4: a round that finds the game on a screen it does not know but with a red X goes home by that X instead of waiting for "the game"
        Check(EngineHost.ShowsRedX(GameFrame("W25:g04-mounts-grey-summon.png")), "g04: the Mounts popup's red X is seen");
        Check(!EngineHost.ShowsRedX(GameFrame(W25Home)) && !EngineHost.ShowsRedX(null), "Home (and no frame) shows no red X");

        // the grid: whole tiles only, on the five columns
        List<Rect> top = Readers.MountTiles(GameFrame("W25:g00-mounts.png"));
        Check(top.Count >= 15, "g00: at least the first three rows of tiles are found (" + top.Count + ": " + string.Join(" ", top.Select(t => t.X + "," + t.Y)) + ")");
        Check(top.All(t => Layout.MountColumnX.Contains(t.X)), "g00: every tile sits on a column");
        Check(top.Count >= 5 && top.Take(5).All(t => Math.Abs(t.Y - top[0].Y) <= 4) && top[0].X == Layout.MountColumnX[0] && top[4].X == Layout.MountColumnX[4], "g00: the first row has five tiles, left to right");
        foreach (string s in W25Scrolls)
        {
            List<Rect> t = Readers.MountTiles(GameFrame(s));
            Check(t.Count >= 5, s + ": tiles are found (" + t.Count + ": " + string.Join(" ", t.Select(r => r.X + "," + r.Y)) + ")");
        }
        Check(Readers.MountTiles(GameFrame(W25Home)).Count == 0 || cls.Classify(GameFrame(W25Home)).Id != ScreenId.Mounts, "Home is not read as a mount grid");
        foreach (string g in W25Grids) Check(!Readers.MountGridCovered(GameFrame(g)), g + ": the grid is clear");
        Check(Readers.MountGridCovered(GameFrame("W25:mi02.png")), "mi02: a popup covers the grid");

        // scrolling: every drag moved the grid forward until s08, the end of the list
        int total = 0;
        for (int i = 0; i + 1 < W25Scrolls.Length; i++)
        {
            Frame a = GameFrame(W25Scrolls[i]), b = GameFrame(W25Scrolls[i + 1]);
            GridShift s = Readers.MountGridShifts(a, b);
            bool still = Readers.MountGridStill(a, b);
            string what = W25Scrolls[i] + " -> " + W25Scrolls[i + 1] + " (" + (s != null ? s.ToString() : "none") + (still ? ", still" : "") + ")";
            if (W25Scrolls[i + 1] == "W25:s09-scroll.png") Check(still && s != null && s.Clear && s.Best <= 2, what + ": the end of the list reads as no move");
            else
            {
                Check(!still && s != null && s.Clear && s.Best > 2, what + ": a clear forward shift");
                if (s != null) total += s.Best;
            }
        }
        // the live drags moved 463, 327, 402, 462, 498, 461, 358 and 102 px (measured offline); 3073 px in all
        Check(Math.Abs(total - 3073) <= 8, "the scroll steps add up to " + total + " px (3073 measured offline)");
        // every row alias of a move is a candidate only while it still lines the frames up, and a covered or unrelated frame lines up with nothing
        Check(Readers.MountGridShifts(GameFrame("W25:g00-mounts.png"), GameFrame("W25:mi02.png")) == null || !Readers.MountGridShifts(GameFrame("W25:g00-mounts.png"), GameFrame("W25:mi02.png")).Clear,
            "a popup over the grid is not read as a clear move");
        Check(Readers.MountGridStill(GameFrame("W25:g00-mounts.png"), GameFrame("W25:s10-back-at-top.png")), "s10 is back at the top: the same grid as g00");

        // 0.5.1's shorter drag on the live grid: every page moves about 263 px (the drag carries on past its 200 px), the last one less, then no move.
        // A step over look-alike rows may be unsure, but the true move is always one of its candidates; the steps add up to the same 3073 px.
        int total2 = 0;
        for (int i = 0; i + 1 < W25Scan2.Length; i++)
        {
            Frame a = GameFrame(W25Scan2[i]), b = GameFrame(W25Scan2[i + 1]);
            GridShift s = Readers.MountGridShifts(a, b);
            bool still = Readers.MountGridStill(a, b);
            string what = W25Scan2[i] + " -> " + W25Scan2[i + 1] + " (" + (s != null ? s.ToString() : "none") + (still ? ", still" : "") + ")";
            if (i + 1 == W25Scan2.Length - 1) Check(still && s != null && s.Best <= 2, what + ": the end of the list reads as no move");
            else if (i + 1 == W25Scan2.Length - 2) { Check(!still && s != null && s.Best > 100 && s.Best < 200, what + ": the last page moves less"); if (s != null) total2 += s.Best; }
            else { Check(!still && s != null && s.Best >= 250 && s.Best <= 280, what + ": a forward page of about 263 px"); if (s != null) total2 += s.Best; }
        }
        Check(Math.Abs(total2 - 3073) <= 8, "0.5.1 drag: the steps add up to " + total2 + " px, the same list as the first capture");
    }

    [TestGroup("MountsReader")]
    static void MountsReaderTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the popup reads are skipped"); return; }
        PetInfoInfo r = Readers.MountInfo(GameFrame("W25:mi01.png"), ocr);
        PetCard lily = r.Pet;
        Check(lily != null && r.Confidence >= 0.99 && r.RemoveButton && lily.Equipped && lily.Rarity == "Common" && lily.Name == "Lily Pad" && Math.Abs(lily.Damage - 22.9e3) < 1 && Math.Abs(lily.Health - 180e3) < 1
            && Math.Abs(lily.Stat("Health") - 14.1) < 0.01 && Math.Abs(lily.Stat("Attack Speed") - 33.4) < 0.01 && lily.Stats.Count == 2,
            "mi01 reads [Common] Lily Pad 22.9k / 180k, +14.1% Health, +33.4% Attack Speed, equipped (" + (lily == null ? "null" : lily.Describe()) + ")");
        // The level is not needed by the planner: the equipped mount's "Lv. 50" is under its "Equipped" label, and a free one's outlined "Lv.1" is not
        // read reliably, so it is left unset rather than guessed.
        Check(Readers.KnownMountName("Grab") == "Crab" && Readers.KnownMountName("Dlno") == "Dino" && Readers.KnownMountName("Unicorn") == "Unicorn" && Readers.KnownMountName("Crab") == "Crab",
            "a one-letter OCR slip in a known mount name is corrected; an unknown name is kept");
        PetCard crab = Readers.MountInfo(GameFrame("W25:mi02.png"), ocr).Pet;
        Check(crab != null && crab.Rarity == "Rare" && crab.Name == "Crab" && !crab.Equipped && Math.Abs(crab.Damage - 570e3) < 1 && Math.Abs(crab.Health - 4.48e6) < 1
            && Math.Abs(crab.Stat("Double Chance") - 6.63) < 0.01 && Math.Abs(crab.Stat("Skill Damage") - 9.03) < 0.01,
            "mi02 reads [Rare] Crab 570k / 4.48m, +6.63% Double Chance, +9.03% Skill Damage (" + (crab == null ? "null" : crab.Describe()) + ")");
        PetCard locked = Readers.MountInfo(GameFrame("W25:mi16.png"), ocr).Pet;
        Check(locked != null && locked.Name == "Lily Pad" && !locked.Equipped && Math.Abs(locked.Stat("Double Chance") - 15.9) < 0.01 && Math.Abs(locked.Stat("Critical Damage") - 77.2) < 0.01,
            "mi16 reads the locked Lily Pad, +15.9% Double Chance, +77.2% Critical Damage (" + (locked == null ? "null" : locked.Describe()) + ")");

        int clean = 0, worn = 0, negative = 0;
        var notes = new List<string>();
        var names = new SortedSet<string>(StringComparer.Ordinal);
        string[] popups = W25Popups();
        foreach (string p in popups)
        {
            PetInfoInfo x = Readers.MountInfo(GameFrame(p), ocr);
            if (x.Pet != null && x.Confidence >= 0.99 && x.Pet.Damage > 0 && x.Pet.Health > 0 && x.Pet.Stats.Count == 2 && x.Pet.Rarity != null && !string.IsNullOrEmpty(x.Pet.Name)) clean++;
            else notes.Add(p + ": " + (x.Pet == null ? "null" : x.Pet.Describe()));
            if (x.Pet != null) names.Add(x.Pet.Rarity + " " + x.Pet.Name);
            if (x.Pet != null && x.Pet.Equipped) worn++;
            if (x.Pet != null && x.Pet.Stats.Values.Any(v => v < 0)) negative++;
        }
        Check(clean == popups.Length, "every live mount popup reads cleanly (" + clean + "/" + popups.Length + ") " + string.Join("; ", notes));
        Check(names.All(n => !n.Contains("Grab")), "mount names read: " + string.Join(", ", names));
        Check(worn == 1, "exactly one of them is the equipped mount (" + worn + ")");
        Check(negative >= 1, "the Brown Horse's Skill Cooldown is read negative, as shown (" + negative + " popups with a negative substat)");
        Check(Readers.MountInfo(GameFrame("W25:g00-mounts.png"), ocr).Confidence == 0, "the grid itself is not read as a mount popup");
        Check(Readers.MountInfo(GameFrame("W19:p03.png"), ocr).Confidence == 0, "a pet popup is not read as a mount popup");
    }

    [TestGroup("MountsCatalog")]
    static void MountsCatalogTests()
    {
        // Home's mount tile: verified by its outline; it is the way in
        var home = new FakeDevice(GameFrame(W25Home));
        InputResult open = NewSafeInput(home).Tap(Catalog.Home.Mount, ScreenId.Home, "mounts");
        Check(open.Ok, "h01: the Home mount tile is accepted (" + open.Refusal + " " + open.Reason + ")");
        Check(!NewSafeInput(new FakeDevice(GameFrame("W19:p06.png"))).Tap(Catalog.Home.Mount, ScreenId.Home, "mounts").Ok, "the mount tile is not tapped off Home");

        // Summon, the x1 toggle, the "i", the key balance and its plus: forbidden; so is everything on a mount popup but the X and Equip / Remove
        var zones = Catalog.Forbidden(ScreenId.Mounts).ToList();
        // 0.6.8: the middle of Summon x1 is open for the war clutch's verified Mounts.Summon only (guard "mount-summon"); its edges stay forbidden
        foreach (var p in new[] { Tuple.Create(420, 1300, "Summon x1's edge"), Tuple.Create(250, 1330, "the x1 toggle"), Tuple.Create(830, 1330, "the summon level's i"), Tuple.Create(600, 500, "the key balance's plus") })
            Check(zones.Any(z => z.Rect.Contains(p.Item1, p.Item2)), "Mounts: " + p.Item3 + " (" + p.Item1 + "," + p.Item2 + ") is forbidden");
        Check(Catalog.All.Where(t => t.Screens.Contains(ScreenId.Mounts) && t.Name.IndexOf("Summon", StringComparison.OrdinalIgnoreCase) >= 0).Select(t => t.Name + "/" + t.Guard).SequenceEqual(new[] { "Mounts.Summon/mount-summon" }),
            "the one Summon target is the war clutch's Mounts.Summon, under its own guard");
        var info = Catalog.Forbidden(ScreenId.MountInfo).ToList();
        Check(info.Any(z => z.Rect.Contains(240, 1140)) && info.Any(z => z.Rect.Contains(540, 900)), "MountInfo: Upgrade's edge and the panel are forbidden (0.6.9: its middle is open for MountInfo.Upgrade only)");
        Check(!info.Any(z => z.Rect.Contains(Catalog.MountInfo.Equip.TapX, Catalog.MountInfo.Equip.TapY)) && !info.Any(z => z.Rect.Contains(Catalog.MountInfo.Close.TapX, Catalog.MountInfo.Close.TapY)), "...but not Equip / Remove or the X");
        Check(Catalog.MountInfo.Equip.Guard == "mounts" && Catalog.MountInfo.Remove.Guard == "mounts", "Equip and Remove need the 'mounts' guard");

        // tiles: only whole tiles on a clear grid
        Frame grid = GameFrame("W25:g00-mounts.png");
        List<Rect> tiles = Readers.MountTiles(grid);
        Rect first = tiles.FirstOrDefault();
        Check(first.Width > 0 && NewSafeInput(new FakeDevice(grid)).Tap(Catalog.Mounts.Tile(first), ScreenId.Mounts, "mounts").Ok, "g00: a tile the reader found is accepted");
        Check(NewSafeInput(new FakeDevice(grid)).Tap(Catalog.Mounts.Tile(new Rect(first.X, first.Y + 70, first.Width, first.Height)), ScreenId.Mounts, "mounts").Refusal == Refusal.VerifierFailed, "g00: a tile that is not there is refused");
        Check(Catalog.Mounts.Grid.Rect.Right <= Layout.MountColumnX[0], "the grid is dragged by the white margin left of the tiles");

        // Equip / Remove need the "mounts" guard and the right colour
        var device = new FakeDevice(GameFrame("W25:mi02.png"));
        SafeInput input = NewSafeInput(device);
        Check(input.Tap(Catalog.MountInfo.Equip, ScreenId.MountInfo, "mounts").Refusal == Refusal.GuardOff, "mi02: Equip is refused while the 'mounts' guard is off");
        input.EnableGuard("pets");
        Check(input.Tap(Catalog.MountInfo.Equip, ScreenId.MountInfo, "mounts").Refusal == Refusal.GuardOff, "...and the 'pets' guard does not open it");
        input.EnableGuard("mounts");
        Check(input.Tap(Catalog.MountInfo.Equip, ScreenId.MountInfo, "mounts").Ok, "...accepted with the 'mounts' guard on (blue Equip)");
        Check(input.Tap(Catalog.MountInfo.Remove, ScreenId.MountInfo, "mounts").Refusal == Refusal.VerifierFailed, "mi02: Remove is refused where the button is the blue Equip");
        Check(input.Tap(Catalog.MountInfo.Close, ScreenId.MountInfo, "mounts").Ok, "mi02: the X is accepted");
        var device1 = new FakeDevice(GameFrame("W25:mi01.png"));
        SafeInput input1 = NewSafeInput(device1);
        input1.EnableGuard("mounts");
        Check(input1.Tap(Catalog.MountInfo.Remove, ScreenId.MountInfo, "mounts").Ok && input1.Tap(Catalog.MountInfo.Equip, ScreenId.MountInfo, "mounts").Refusal == Refusal.VerifierFailed, "mi01: Remove accepted, Equip refused (the red Remove)");
        Check(device.Inputs.Count == 0 && device1.Inputs.Count == 0 && home.Inputs.Count == 0, "the catalog checks send nothing (dry run)");
        Check(NewSafeInput(new FakeDevice(grid)).Tap(Catalog.Mounts.Close, ScreenId.Mounts, "mounts").Ok, "the Mounts popup's red X is verified");
        Check(Catalog.CloseTargetOf(ScreenId.Mounts) == Catalog.Mounts.Close && Catalog.CloseTargetOf(ScreenId.MountInfo) == Catalog.MountInfo.Close, "both mount screens close by their own X");
    }

    [TestGroup("MountsPlanner")]
    static void MountsPlannerTests()
    {
        StatCard card = PetCardFor();
        DateTime now = card.CapturedUtc;
        Func<string, string, double, double, bool, object[], PetCard> m = (rar, name, dmg, hp, eq, stats) =>
        {
            PetCard c = TestPet(name, eq, stats);
            c.Rarity = rar; c.Damage = dmg; c.Health = hp;
            return c;
        };
        // The equipped Common mount and a spare Common one have small substats; both Rare mounts beat them on everything.
        PetInventory inv = TestInventory(
            m("Common", "Lily Pad", 22.9e3, 180e3, true, new object[] { "Health", 3, "Attack Speed", 3 }),
            m("Rare", "Crab", 570e3, 4.48e6, false, new object[] { "Double Chance", 6.63, "Skill Damage", 9.03 }),
            m("Rare", "Dino", 570e3, 4.48e6, false, new object[] { "Critical Chance", 8.2, "Attack Speed", 11.5 }),
            m("Common", "Lily Pad", 22.9e3, 180e3, false, new object[] { "Double Chance", 4, "Critical Damage", 5 }));

        PetPlan plan = PetPlanner.PlanMount(card, inv, new GoalOptions(), now);
        Check(plan.Best != null && plan.Best.Pets.Count == 1, "one mount is picked (" + Names(plan.Best) + ")");
        Check(!plan.AlreadyBest && plan.Best != null && inv.Pets[plan.Best.Indexes[0]].Rarity == "Rare", "a Rare mount beats the weak Common one equipped (" + plan.Summary + ")");
        Check(plan.Summary.StartsWith("Equip ", StringComparison.Ordinal) && plan.Summary.Contains("strength"), "the summary says what to equip and the strength gain (" + plan.Summary + ")");
        Check(plan.Reasons.Any(x => x.Contains("mount equipped now")) && !plan.Reasons.Any(x => x.Contains("pets")), "the reasons talk about the mount, not pets (" + string.Join(" | ", plan.Reasons) + ")");
        Check(!plan.Warnings.Any(w => w.Contains("equipped pet")) && plan.Warnings.Any(w => w.StartsWith("Mount damage", StringComparison.Ordinal)), "no pet-count warning for a mount, the flat-value note in mount words (" + string.Join(" | ", plan.Warnings) + ")");
        Check(plan.Alternatives.Count >= 1 && plan.Alternatives.All(o => o.Pets.Count == 1), "the alternatives are single mounts");

        // already riding the best one
        PetInventory best = TestInventory(
            m("Rare", "Dino", 570e3, 4.48e6, true, new object[] { "Critical Chance", 8.2, "Attack Speed", 11.5 }),
            m("Common", "Lily Pad", 22.9e3, 180e3, false, new object[] { "Health", 3, "Attack Speed", 3 }));
        PetPlan stay = PetPlanner.PlanMount(card, best, new GoalOptions(), now);
        Check(stay.AlreadyBest && stay.Summary.Contains("already the best one"), "riding the best mount: nothing to change (" + stay.Summary + ")");

        // a goal decides between two Rare mounts with the same flat values
        PetPlan dc = PetPlanner.PlanMount(card, inv, TestGoals("Double Chance", 100), now);
        Check(dc.Best != null && inv.Pets[dc.Best.Indexes[0]].Name == "Crab", "with a Double Chance goal the Rare Crab wins (" + dc.Summary + ")");
        PetPlan cc = PetPlanner.PlanMount(card, inv, TestGoals("Critical Chance", 100), now);
        Check(cc.Best != null && inv.Pets[cc.Best.Indexes[0]].Name == "Dino", "with a Critical Chance goal the Rare Dino wins (" + cc.Summary + ")");

        // no mount equipped
        PetPlan fill = PetPlanner.PlanMount(card, TestInventory(m("Rare", "Crab", 570e3, 4.48e6, false, new object[] { "Double Chance", 6.63, "Skill Damage", 9.03 })), new GoalOptions(), now);
        Check(fill.Best != null && fill.Summary.StartsWith("Equip [Rare] Crab", StringComparison.Ordinal), "with no mount equipped the best one is recommended (" + fill.Summary + ")");

        // an incomplete scan, a missing card, nothing read
        PetInventory part = TestInventory(inv.Pets.ToArray());
        part.Complete = false; part.Note = "a scroll could not be measured";
        Check(PetPlanner.PlanMount(card, part, new GoalOptions(), now).Warnings.Any(w => w.Contains("every mount")), "an incomplete scan is warned about in mount words");
        Check(PetPlanner.PlanMount(null, inv, new GoalOptions(), now).Best == null, "no card, no pick");
        Check(PetPlanner.PlanMount(card, new PetInventory(), new GoalOptions(), now).Summary.Contains("No mounts"), "no mounts read: says so");

        // more mounts than the pets' candidate cap: every one is still tried
        var many = new List<PetCard>();
        for (int i = 0; i < 60; i++) many.Add(m("Rare", "M" + i, 570e3, 4.48e6, i == 0, new object[] { "Attack Speed", 5 + i * 0.1, "Health", 3 }));
        many.Add(m("Rare", "Best", 900e3, 6e6, false, new object[] { "Attack Speed", 20, "Critical Chance", 10 }));
        PetInventory big = TestInventory(many.ToArray());
        PetPlan bp = PetPlanner.PlanMount(card, big, new GoalOptions(), now);
        Check(bp.Best != null && big.Pets[bp.Best.Indexes[0]].Name == "Best", "61 mounts: the best one at the end of the list is found (" + bp.Summary + ")");

        // the pets plan is unchanged: three slots, pet words
        PetPlan pp = PetPlanner.Plan(card, TestInventory(TestPet("A", true, "Attack Speed", 5), TestPet("B", true, "Attack Speed", 6), TestPet("C", true, "Health", 3), TestPet("D", false, "Double Chance", 20)), new GoalOptions(), now);
        Check(pp.Best != null && pp.Best.Pets.Count == 3 && pp.Reasons.Any(x => x.Contains("pets equipped now")), "the pets plan still picks three with pet words (" + pp.Summary + ")");
    }

    [TestGroup("MountsStore")]
    static void MountsStoreTests()
    {
        var a = new AutomationSettings();
        a.Normalize();
        Check(a.Mounts != null && a.Mounts.Enabled && !a.Mounts.AutoEquip && a.Mounts.RefreshHours == 24, "defaults: Mounts scan on, Auto equip off, every 24 h");
        Check(!EngineHost.DeriveGuards(a).Contains("mounts"), "no 'mounts' guard by default");
        a.Mounts.AutoEquip = true;
        Check(EngineHost.DeriveGuards(a).Contains("mounts") && !EngineHost.DeriveGuards(a).Contains("pets"), "Auto equip opens the 'mounts' guard and only that");
        a.Mounts.Enabled = false;
        Check(!EngineHost.DeriveGuards(a).Contains("mounts"), "...but not with the Mounts task off");
        a.Mounts.RefreshHours = 900; a.Mounts.MinImprovementPoints = double.NaN;
        a.Normalize();
        Check(a.Mounts.RefreshHours == 168 && a.Mounts.MinImprovementPoints == 1, "Normalize caps the interval at a week and repairs the threshold");
        var old = Json.Deserialize<AutomationSettings>("{\"Pets\":{\"Enabled\":false}}");
        old.Normalize();
        Check(old.Mounts != null && old.Mounts.Enabled && !old.Pets.Enabled, "settings saved before 0.5.0 get the Mounts defaults");

        Check(TaskIds.Priority.Contains(TaskIds.Mounts) && TaskIds.DisplayName(TaskIds.Mounts) == "Mounts", "the Mounts task id is in the round");
        Check(TaskRegistry.CreateAll().Any(t => t.Id == TaskIds.Mounts), "the registry creates the Mounts task");
        Check(TaskOrder.Precedes(TaskIds.OwnCard, TaskIds.Mounts), "My stats runs before Mounts in a round");
        Check(!string.IsNullOrEmpty(TaskInfo.For(TaskIds.Mounts)) && TaskInfo.For(TaskIds.Mounts).Contains("Summon"), "the Mounts task says it never presses Summon");

        // settings and the scan survive a restart
        string spath = Path.Combine(scratch, "mounts-settings-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
        var s = new Settings();
        s.Automation.Mounts.AutoEquip = true; s.Automation.Mounts.RefreshHours = 12;
        s.Save(spath);
        Settings back = Settings.Load(spath, w => { });
        Check(back.Automation.Mounts.AutoEquip && back.Automation.Mounts.RefreshHours == 12, "the mount options are saved");

        string kpath = Path.Combine(scratch, "mounts-knowledge-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
        PetInventory inv = TestInventory(TestPet("Lily Pad", true, "Health", 14.1, "Attack Speed", 33.4), TestPet("Brown Horse", false, "Skill Cooldown", -5.18, "Health", 3));
        inv.Plan = PetPlanner.PlanMount(PetCardFor(), inv, new GoalOptions(), inv.ScannedUtc);
        Check(new KnowledgeStore(kpath).Save(new Knowledge { Mounts = inv }), "Knowledge.Mounts is saved");
        var k = new Knowledge();
        var store = new KnowledgeStore(kpath);
        Check(store.Load(k) && store.Warnings.Count == 0 && k.Mounts != null && k.Mounts.Pets.Count == 2 && k.Mounts.Pets[1].Stat("skill cooldown") == -5.18 && k.Mounts.Pets[0].Equipped && k.Mounts.Plan != null,
            "...and loads with the mounts, their substats (any case), the equipped flag and the plan");
        Check(k.Pets == null, "the mounts are not mixed into the pets");
    }

    // ================================================================ the task on the live captures

    sealed class MountWorld
    {
        /// <summary>Called after each Remove / Equip press (0.6.8: a test stops the run there).</summary>
        public Action OnPress;
        public CoreEnv Env;
        public string Page;
        public readonly Dictionary<string, string> Opened = new Dictionary<string, string>();
        public readonly List<string> Pressed = new List<string>();
        public int Places;
    }

    /// <summary>
    /// The Mounts popup as it scrolled live (g00 at the top .. s08 the end, s09 the same). Each place in the grid opens one popup: the top-left place is the
    /// equipped Lily Pad (mi01), the next ones the captured popups in order, and every place past the captures a Rare Crab again (mi02). The place of a tile is
    /// its column and its row counted with the measured shifts, as the task counts it. The X, Remove and Equip go back to the grid.
    /// </summary>
    static MountWorld NewMountWorld(Action<AutomationSettings> tweak = null, string[] scrolls = null)
    {
        string[] W25Scrolls = scrolls ?? Tests.W25Scrolls;   // 0.5.1: or the capture made with the new drag (W25Scan2)
        var w = new MountWorld { Page = W25Scrolls[0] };
        string[] popups = W25Popups();
        var offsets = new int[W25Scrolls.Length];
        for (int i = 1; i < W25Scrolls.Length; i++)
        {
            GridShift s = Readers.MountGridShifts(GameFrame(W25Scrolls[i - 1]), GameFrame(W25Scrolls[i]));
            offsets[i] = offsets[i - 1] + (s != null && s.Best > 2 ? s.Best : 0);
        }
        Func<Rect, int, int> place = (t, page) => (int)Math.Round((t.Y + offsets[page] - Layout.MountGridTop) / (double)Layout.MountPitch) * 5 + Array.IndexOf(Layout.MountColumnX, t.X);
        var places = new SortedSet<int>();
        for (int i = 0; i < W25Scrolls.Length; i++)
            foreach (Rect t in Readers.MountTiles(GameFrame(W25Scrolls[i]))) places.Add(place(t, i));
        List<int> order = places.ToList();
        w.Places = order.Count;
        var sim = new CoreSim(W25Home);
        for (int i = 0; i < W25Scrolls.Length; i++)
        {
            int index = i;
            string page = W25Scrolls[i];
            sim.LinkAt(page, Layout.MountGrid, (x, y) =>
            {
                Rect t = Readers.MountTiles(GameFrame(page)).FirstOrDefault(r => r.Contains(x, y));
                if (t.Width == 0) return null;
                int k = order.IndexOf(place(t, index));
                if (k < 0) return null;
                string popup = k < popups.Length ? popups[k] : "W25:mi02.png";
                w.Page = page;
                w.Opened[order[k].ToString()] = popup;
                return popup;
            });
            sim.OnSwipe(page, (x1, y1, x2, y2, ms) => y1 > y2 ? W25Scrolls[Math.Min(index + 1, W25Scrolls.Length - 1)] : W25Scrolls[0]);
            sim.Link(page, Catalog.Mounts.Close, W25Home);
        }
        foreach (string p in popups)
        {
            string popup = p;
            sim.Link(popup, Catalog.MountInfo.Close, () => w.Page);
            sim.Link(popup, Catalog.MountInfo.Remove, () => { w.Pressed.Add(popup); if (w.OnPress != null) w.OnPress(); return w.Page; });   // Equip and Remove share the button
        }
        sim.Link(W25Home, Catalog.Home.Mount, W25Scrolls[0]);
        w.Env = NewCore(sim, false, tweak);
        w.Env.Ctx.Knowledge.OwnCard = PetCardFor();
        return w;
    }

    [TestGroup("MountsTask")]
    static void MountsTaskTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: the Mounts task runs are skipped"); return; }

        // a full scan: every mount once, the end of the list seen, a plan, and nothing but the mount tile, tiles, X and scrolls pressed
        {
            MountWorld w = NewMountWorld();
            TaskOutcome o = new MountTask().Run(w.Env.Ctx);
            PetInventory inv = w.Env.Ctx.Knowledge.Mounts;
            Check(o.Status == TaskStatus.Done && inv != null && inv.Pets.Count == w.Places && inv.Unread == 0 && inv.Complete,
                "Mounts: the whole grid is read once, " + w.Places + " mounts, end confirmed (" + o.Status + ": " + o.Summary + "; " + (inv == null ? "none" : inv.Pets.Count + " mounts, unread " + inv.Unread + ", complete " + inv.Complete + ", " + inv.Note) + ")");
            Check(w.Opened.Count == w.Places && w.Env.Taps.Count(t => t.StartsWith("Mounts.Tile@", StringComparison.Ordinal)) == w.Places, "...each tile's popup opened exactly once (" + w.Opened.Count + " of " + w.Places + ")");
            Check(inv != null && inv.EquippedPets().Count == 1 && inv.EquippedPets()[0].Name == "Lily Pad", "...the equipped Lily Pad is known");
            // on the live captures the equipped Lily Pad (+33.4% Attack Speed, +14.1% Health) is the best for strength alone
            Check(inv != null && inv.Plan != null && inv.Plan.Best != null && inv.Plan.Best.Pets.Count == 1 && inv.Plan.AlreadyBest, "...and the plan keeps the equipped Lily Pad (" + (inv == null || inv.Plan == null ? "no plan" : inv.Plan.Summary) + ")");
            string[] kinds = w.Env.Input.Intended.Select(i => i.Kind == "swipe" ? "swipe" : i.Name.StartsWith("Mounts.Tile@", StringComparison.Ordinal) ? "tile" : i.Name).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Check(string.Join(",", kinds) == "Home.Mount,MountInfo.Close,Mounts.Close,swipe,tile", "...pressing only the Home mount tile, tiles, the popup's X, scrolls and the way out (" + string.Join(",", kinds) + ")");
            Check(w.Pressed.Count == 0 && !w.Env.Taps.Any(t => t.StartsWith("MountInfo.Equip", StringComparison.Ordinal) || t.StartsWith("MountInfo.Remove", StringComparison.Ordinal)), "...and no mount is equipped or removed unless asked");
            Check(w.Env.Sim.State == W25Home, "...and the game is left on Home (" + w.Env.Sim.State + ")");
            Check(w.Env.History.Records.Any(r => r.Key == "mounts"), "the scan goes into the history");
            Check(o.NextDueUtc.HasValue && (o.NextDueUtc.Value - w.Env.Sim.Clock.Now).TotalHours > 20, "next scan in about a day (" + o.NextDueUtc + ")");
            TasksSafe("Mounts scan", w.Env);

            int before = w.Env.Input.Intended.Count;
            TaskOutcome again = new MountTask().Run(w.Env.Ctx);
            Check(again.Status == TaskStatus.NothingToDo && w.Env.Input.Intended.Count == before, "a fresh scan is not repeated (" + again.Status + ": " + again.Summary + ")");

            // asked to equip, but without the 'mounts' guard: refused with a note, nothing changed
            w.Env.Ctx.Knowledge.MountEquipRequestedUtc = w.Env.Sim.Clock.Now;
            TaskOutcome noGuard = new MountTask().Run(w.Env.Ctx);
            Check(!w.Env.Taps.Any(t => t == "MountInfo.Equip" || t == "MountInfo.Remove") && !string.IsNullOrEmpty(w.Env.Ctx.Knowledge.Mounts.EquipNote) && w.Env.Ctx.Knowledge.MountEquipRequestedUtc == null,
                "equip asked without the 'mounts' guard: no Equip / Remove, a note, and the request cleared (" + noGuard.Status + "; " + w.Env.Ctx.Knowledge.Mounts.EquipNote + ")");
            TasksSafe("Mounts equip without guard", w.Env);
        }

        // 0.5.1: the live grid scrolled with the new drag: all 121 mounts (24 full rows and one), each read once, the end confirmed
        {
            MountWorld w = NewMountWorld(null, W25Scan2);
            TaskOutcome o = new MountTask().Run(w.Env.Ctx);
            PetInventory inv = w.Env.Ctx.Knowledge.Mounts;
            Check(w.Places == 121, "the second live capture shows 121 mount places (" + w.Places + ")");
            Check(o.Status == TaskStatus.Done && inv != null && inv.Pets.Count == 121 && inv.Unread == 0 && inv.Complete,
                "Mounts with the 0.5.1 drag: all 121 mounts read once, end confirmed (" + o.Status + ": " + o.Summary + "; " + (inv == null ? "none" : inv.Pets.Count + " mounts, unread " + inv.Unread + ", complete " + inv.Complete + ", " + inv.Note) + ")");
            Check(w.Opened.Count == 121, "...each place opened once (" + w.Opened.Count + ")");
            Check(w.Env.Sim.State == W25Home, "...and the game is left on Home (" + w.Env.Sim.State + ")");
            TasksSafe("Mounts scan, 0.5.1 drag", w.Env);
        }

        // the pets guard alone does not change the mount
        {
            MountWorld w = NewMountWorld();
            w.Env.Input.EnableGuard("pets");
            w.Env.Ctx.Knowledge.MountEquipRequestedUtc = w.Env.Sim.Clock.Now;
            new MountTask().Run(w.Env.Ctx);
            Check(!w.Env.Taps.Any(t => t == "MountInfo.Equip" || t == "MountInfo.Remove") && w.Pressed.Count == 0, "the 'pets' guard does not let the Mounts task equip");
        }

        // asked to equip with the guard on and a Double Chance goal (so the equipped Lily Pad is no longer the pick): it comes off, then the best one goes on
        {
            MountWorld w = NewMountWorld();
            w.Env.Ctx.Settings.Goals = TestGoals("Double Chance", 100);
            w.Env.Input.EnableGuard("mounts");
            w.Env.Ctx.Knowledge.MountEquipRequestedUtc = w.Env.Sim.Clock.Now;
            TaskOutcome o = new MountTask().Run(w.Env.Ctx);
            PetInventory inv = w.Env.Ctx.Knowledge.Mounts;
            int removes = w.Env.Taps.Count(t => t == "MountInfo.Remove"), equips = w.Env.Taps.Count(t => t == "MountInfo.Equip");
            int firstEquip = Array.IndexOf(w.Env.Taps, "MountInfo.Equip"), lastRemove = Array.LastIndexOf(w.Env.Taps, "MountInfo.Remove");
            Check(inv != null && removes == 1 && equips == 1 && lastRemove < firstEquip && w.Pressed.Count == 2 && w.Pressed[0] == "W25:mi01.png",
                "equip: the Lily Pad is removed first, then one mount equipped (" + removes + " removes, " + equips + " equips, pressed " + string.Join(",", w.Pressed) + "; " + o.Status + ": " + o.Summary + "; " + (inv == null ? "" : inv.EquipNote) + ")");
            Check(w.Env.Ctx.Knowledge.MountEquipRequestedUtc == null && inv != null && inv.EquippedUtc.HasValue && inv.EquippedPets().Count == 1 && inv.EquippedPets()[0].Stat("Double Chance") > 0,
                "...the request is cleared, the time noted, and a Double Chance mount is now the equipped one (" + (inv == null ? "" : string.Join(", ", inv.EquippedPets().Select(p => p.Describe()))) + ")");
            Check(w.Env.Sim.State == W25Home, "...and the game is left on Home (" + w.Env.Sim.State + ")");
            TasksSafe("Mounts equip", w.Env);
        }

        // 0.6.8: a stop request ("I'm playing") right after the Remove: the Equip is still finished, so the owner is not left without a mount
        // (live 2026-12-02 15:33: "The mount change stopped after 1 of 2 steps: cancelled")
        {
            MountWorld w = NewMountWorld();
            w.Env.Ctx.Settings.Goals = TestGoals("Double Chance", 100);
            w.Env.Input.EnableGuard("mounts");
            w.Env.Ctx.Knowledge.MountEquipRequestedUtc = w.Env.Sim.Clock.Now;
            var cts = new System.Threading.CancellationTokenSource();
            w.Env.Ctx.Cancel = cts.Token;
            w.Env.Ctx.SleepIgnoringCancel = w.Env.Ctx.Sleep;
            w.OnPress = () => { if (w.Pressed.Count == 1) cts.Cancel(); };
            new MountTask().Run(w.Env.Ctx);
            PetInventory inv = w.Env.Ctx.Knowledge.Mounts;
            int removes = w.Env.Taps.Count(t => t == "MountInfo.Remove"), equips = w.Env.Taps.Count(t => t == "MountInfo.Equip");
            Check(cts.IsCancellationRequested && removes == 1 && equips == 1 && w.Pressed.Count == 2 && inv != null && inv.EquippedPets().Count == 1 && (inv.EquipNote ?? "").Contains("stop request"),
                "stop after the Remove: the Equip is finished anyway (" + removes + " removes, " + equips + " equips; " + (inv == null ? "" : inv.EquipNote) + ")");
            TasksSafe("Mounts equip finished after a stop", w.Env);
        }

        // 0.6.10: the walk to the Equip may take long (2026-12-02 20:12: 218 mounts, the 90 s limit ran out and left the slot empty): no fixed cap
        {
            MountWorld w = NewMountWorld();
            w.Env.Ctx.Settings.Goals = TestGoals("Double Chance", 100);
            w.Env.Input.EnableGuard("mounts");
            w.Env.Ctx.Knowledge.MountEquipRequestedUtc = w.Env.Sim.Clock.Now;
            var cts = new System.Threading.CancellationTokenSource();
            w.Env.Ctx.Cancel = cts.Token;
            w.Env.Ctx.SleepIgnoringCancel = w.Env.Ctx.Sleep;
            w.OnPress = () => { if (w.Pressed.Count == 1) { cts.Cancel(); w.Env.Sim.Clock.Now = w.Env.Sim.Clock.Now.AddMinutes(10); } };
            new MountTask().Run(w.Env.Ctx);
            PetInventory inv = w.Env.Ctx.Knowledge.Mounts;
            Check(w.Env.Taps.Count(t => t == "MountInfo.Equip") == 1 && inv != null && inv.EquippedPets().Count == 1, "a stop and a walk of ten minutes after the Remove: the Equip is still finished (" + (inv == null ? "" : inv.EquipNote) + ")");
        }
        // 0.6.10: an Equip that cannot be done after a Remove is asked for again at once, so the next round finishes it
        {
            MountWorld w = NewMountWorld();
            w.Env.Ctx.Settings.Goals = TestGoals("Double Chance", 100);
            w.Env.Input.EnableGuard("mounts");
            w.Env.Ctx.Knowledge.MountEquipRequestedUtc = w.Env.Sim.Clock.Now;
            w.OnPress = () => { if (w.Pressed.Count == 1) w.Env.Input.DisableGuard("mounts"); };
            TaskOutcome o = new MountTask().Run(w.Env.Ctx);
            Check(w.Env.Taps.Count(t => t == "MountInfo.Equip") == 0 && w.Env.Ctx.Knowledge.MountEquipRequestedUtc.HasValue && o.NextDueUtc <= w.Env.Sim.Clock.Now && o.Summary.Contains("next round"),
                "a Remove without its Equip: the Equip is requested again and the task is due at once (" + o.Summary + ")");
        }

        // a dry run sends nothing
        {
            MountWorld w = NewMountWorld();
            w.Env.Input.DryRun = true;
            TaskOutcome o = new MountTask().Run(w.Env.Ctx);
            Check(w.Env.Sim.Inputs.Count == 0, "a dry run sends no input (" + o.Status + ": " + o.Summary + ")");
        }
    }
}

// The Best mount / Best pets card header (0.6.11, the owner 2026-12-03 about a 40-mount lock list in the status line: "This is a huge wall of text that 0% of
// people are going to read"): one short status line, warnings only while they matter, the locked list behind a toggle.
static partial class Tests
{
    [TestGroup("ScanCard")]
    static void ScanCardTests()
    {
        DateTime now = new DateTime(2026, 12, 3, 14, 0, 0, DateTimeKind.Utc);
        var inv = new PetInventory { ScannedUtc = now.AddHours(-13).AddMinutes(-25), Complete = true };
        for (int i = 0; i < 218; i++)
            inv.Pets.Add(new PetCard { Rarity = i % 3 == 0 ? "Rare" : "Common", Name = i % 2 == 0 ? "Dino" : "Lily Leaf", Index = i, Locked = i < 40,
                Stats = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { { "Lifesteal", 18.5 }, { "Skill Cooldown", -6.77 } } });
        // the note 0.6.8 put in the status line for the owner's 2026-12-03 screenshot
        inv.EquippedUtc = inv.ScannedUtc;
        inv.EquipNote = "The mount change stopped after 1 of 2 steps: cancelled.";
        inv.LockNote = "Locked 40 mounts: " + string.Join("; ", Enumerable.Repeat("[Rare] Dino +18.5% Lifesteal (top 7.9%)", 40)) + ".";

        string line = ScanCard.StatusLine(inv, "mount", now);
        Check(line == "Scanned 13h ago  ·  218 mounts  ·  40 locked", "ScanCard: one short status line (" + line + ")");
        Check(ScanCard.StatusLine(null, "mount", now) == null && ScanCard.Ago(now.AddSeconds(-20), now) == "just now" && ScanCard.Ago(now.AddMinutes(-12), now) == "12m ago"
            && ScanCard.Ago(now.AddDays(-3), now) == "3d ago", "ScanCard: the short ages");
        var odd = new PetInventory { ScannedUtc = now.AddMinutes(-5), Complete = false, Unread = 2, Note = "the scan stopped at its limit of 40 pages or 400 mounts" };
        odd.Pets.Add(new PetCard { Rarity = "Epic", Name = "Tiger" });
        Check(ScanCard.StatusLine(odd, "pet", now) == "Scanned 5m ago  ·  1 pet  ·  2 unreadable  ·  list not finished", "ScanCard: unreadable and unfinished scans say so briefly (" + ScanCard.StatusLine(odd, "pet", now) + ")");

        // a swap that stopped: a short warning while it is recent and the best is still not ridden; none once it is, or after a day
        List<string> w = ScanCard.Warnings(inv, "mount", false, now);
        Check(w.Count == 1 && w[0] == "The last mount change stopped 13h ago (cancelled).", "ScanCard: a recent stopped swap is one short warning, read from a 0.6.8 note (" + string.Join(" | ", w) + ")");
        Check(ScanCard.Warnings(inv, "mount", true, now).Count == 0, "ScanCard: no swap warning once the best mount is ridden");
        Check(ScanCard.Warnings(inv, "mount", false, now.AddHours(11)).Count == 0, "ScanCard: no swap warning a day after it stopped");
        var done = new PetInventory { ScannedUtc = now, Complete = true, EquippedUtc = now.AddHours(-1), EquipNote = "Equipped [Common] Lily Leaf as your mount." };
        Check(ScanCard.Warnings(done, "mount", false, now).Count == 0 && ScanCard.EquipProblem(done) == null, "ScanCard: a finished swap is no warning");
        var stopped = new PetInventory { ScannedUtc = now, Complete = true, EquippedUtc = now.AddHours(-2), EquipNote = "Changed 1 of 4 pets, then stopped: the popup did not open.", EquipProblem = "the popup did not open" };
        w = ScanCard.Warnings(stopped, "pet", false, now);
        Check(w.Count == 1 && w[0] == "The last pet change stopped 2h ago (the popup did not open).", "ScanCard: the stored problem is used for pets (" + string.Join(" | ", w) + ")");

        // an unfinished scan and lock failures are short too
        w = ScanCard.Warnings(odd, "pet", false, now);
        Check(w.Count == 1 && w[0].StartsWith("The last scan stopped before the end of the list: the scan stopped", StringComparison.Ordinal), "ScanCard: an unfinished scan is one warning (" + string.Join(" | ", w) + ")");
        var fails = new PetInventory { ScannedUtc = now, Complete = true, LockFailed = new List<string> { "[Rare] Crab +45.6% Melee Damage (top 9%): the padlock was not clear", "x", "y" } };
        w = ScanCard.Warnings(fails, "mount", false, now);
        Check(w.Count == 1 && w[0] == "3 mounts could not be locked (see Show locked mounts).", "ScanCard: lock failures are counted, not listed (" + string.Join(" | ", w) + ")");
        var oldFails = new PetInventory { ScannedUtc = now, Complete = true, LockNote = "Locked 1 mount: a. Not locked: b: the padlock was not clear." };
        w = ScanCard.Warnings(oldFails, "mount", false, now);
        Check(w.Count == 1 && w[0].StartsWith("Some mounts could not be locked", StringComparison.Ordinal), "ScanCard: a 0.6.8 lock note with failures still warns (" + string.Join(" | ", w) + ")");

        // the locked list: one line per locked card, best rarity first
        List<string> locked = ScanCard.LockedLines(inv);
        Check(locked.Count == 40 && locked[0].StartsWith("[Rare] Dino  +18.5% Lifesteal, -6.77% Skill Cooldown", StringComparison.Ordinal) && locked.Last().StartsWith("[Common]", StringComparison.Ordinal),
            "ScanCard: the 40 locked mounts, rare first (" + (locked.Count == 0 ? "" : locked[0]) + ")");
        Check(ScanCard.LockedLines(null).Count == 0 && ScanCard.LockedCount(null) == 0, "ScanCard: no scan, no locked list");

        // the JSON written by 0.6.8 loads; the new fields are saved
        var ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        PetInventory back = ser.Deserialize<PetInventory>(ser.Serialize(new PetInventory { EquipProblem = "cancelled", LockFailed = new List<string> { "a" } }));
        Check(back.EquipProblem == "cancelled" && back.LockFailed != null && back.LockFailed.Count == 1, "ScanCard: EquipProblem and LockFailed are saved");
        PetInventory older = ser.Deserialize<PetInventory>("{\"Complete\":true,\"EquipNote\":\"Equipped x.\"}");
        Check(older.EquipProblem == null && older.LockFailed == null, "ScanCard: a 0.6.8 inventory loads without the new fields");
    }
}
