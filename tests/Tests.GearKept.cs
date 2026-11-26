using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Tasks;

// 0.4.1: the owner 2026-11-19, "When Gear is comparing two pieces of gear I should be able to pick (in AA) which item I kept and have it automatically
// recalculate my stats so I don't have to re-run my stats each time I get a new piece of gear", and "The egg scanner and recommender should be its own
// toggle separate from simply hatching eggs". Nothing here touches an emulator.
public static partial class Tests
{
    static readonly DateTime KeptRead = new DateTime(2026, 11, 19, 8, 0, 0, DateTimeKind.Utc);

    static StatCard KeptOwnCard()
    {
        StatCard c = OwnerCard();
        c.CapturedUtc = KeptRead;
        return c;
    }

    /// <summary>A comparison as passive watch makes it: the old pistol equipped, the bow forged, both judged against <paramref name="own"/>.</summary>
    static GearCompare KeptCompare(StatCard own, DateTime seen, ItemCard equipped = null, ItemCard forged = null)
    {
        equipped = equipped ?? SpacePistol();
        forged = forged ?? VirtualBow();
        equipped.IsNew = false; forged.IsNew = true;
        var g = new GearCompare { CapturedUtc = seen, Equipped = equipped, New = forged, Passive = true, Decision = "left for the owner" };
        g.Delta = ItemDelta.Compute(own, equipped, forged);
        g.Verdict = BattleGear.VerdictOf(g.Delta);
        return g;
    }

    [TestGroup("GearKept")]
    static void GearKeptTests()
    {
        string message;
        var k = new Knowledge();
        Check(BattleGear.MarkKept(k, true, KeptRead, out message) != null, "no comparison: nothing to answer");

        StatCard own = KeptOwnCard();
        k.OwnCard = own;
        GearCompare g = KeptCompare(own, KeptRead.AddMinutes(30));
        Check(g.Delta != null && g.Delta.Hypothetical != null, "the fixture compares (" + (g.Delta == null ? "no delta" : g.Delta.Explanation) + ")");

        foreach (string decided in new[] { "equipped", "sold" })
        {
            var auto = KeptCompare(own, KeptRead.AddMinutes(30));
            auto.Decision = decided; auto.Passive = false;
            k.Gear = auto;
            Check(BattleGear.KeepProblem(auto) != null && BattleGear.MarkKept(k, true, KeptRead, out message) != null && ReferenceEquals(k.OwnCard, own),
                "an item Auto forge gear " + decided + " cannot be answered, and the card is untouched");
        }

        // Keeping the new item: the comparison's card becomes the own card, marked as an estimate.
        k.Gear = g;
        var changed = new List<string>();
        k.Changed += name => changed.Add(name);
        DateTime now = KeptRead.AddMinutes(31);
        string error = BattleGear.MarkKept(k, true, now, out message);
        StatCard h = k.OwnCard;
        Check(error == null && message != null && message.Contains("include"), "keeping the new item is accepted: " + (error ?? message));
        Check(h != null && !ReferenceEquals(h, own) && h.Source == "hypothetical" && !h.Complete && h.CapturedUtc == own.CapturedUtc && h.Power == own.Power && h.Name == own.Name,
            "the own card is the estimate, with the old read time, power and name (" + (h == null ? "null" : h.Source) + ")");
        Check(Math.Abs(h.TotalDamage - g.Delta.TotalDamageAfter) < 1 && Math.Abs(h.TotalHealth - g.Delta.TotalHealthAfter) < 1 && Math.Abs(h.TotalDamage - own.TotalDamage) > 1,
            "the new totals are the comparison's 'after' totals (" + h.TotalDamage + " vs " + own.TotalDamage + ")");
        GearCompare after = k.Gear;
        Check(!ReferenceEquals(after, g) && after.Kept == BattleGear.KeptNew && after.KeptUtc == now && after.OwnCardBeforeKept != null && after.OwnCardBeforeKept.TotalDamage == own.TotalDamage,
            "the comparison records the answer, its time and the card from before");
        Check(g.Kept == null, "the published comparison is replaced, not changed under a reader");
        Check(changed.Contains("ownCard") && changed.Contains("gear"), "the change is announced (" + string.Join(", ", changed) + ")");
        Check(BattleGear.DecisionLine(after).StartsWith("You kept the new item"), "the Gear page says so: " + BattleGear.DecisionLine(after));

        Check(BattleGear.MarkKept(k, true, now, out message) == null && message.StartsWith("Already") && ReferenceEquals(k.OwnCard, h), "the same answer twice changes nothing");

        // Changing the answer back restores the card from before.
        Check(BattleGear.MarkKept(k, false, now.AddMinutes(1), out message) == null && k.Gear.Kept == BattleGear.KeptOld, "switching to 'I kept my old item': " + message);
        Check(k.OwnCard.Source == "own" && k.OwnCard.Complete && k.OwnCard.TotalDamage == own.TotalDamage && k.OwnCard.TotalHealth == own.TotalHealth && k.Gear.OwnCardBeforeKept == null,
            "...restores the card that was read");
        Check(BattleGear.DecisionLine(k.Gear).StartsWith("You kept your old item"), "...and says so");
        Check(BattleGear.MarkKept(k, true, now.AddMinutes(2), out message) == null && k.OwnCard.Source == "hypothetical" && Math.Abs(k.OwnCard.TotalDamage - g.Delta.TotalDamageAfter) < 1,
            "and back to the new item again");

        // A second item compared against the old card (seen before the answer) is worked out again from the card held now.
        StatCard afterFirst = k.OwnCard;
        var belt = SpacePistol(); belt.Name = "Space Pistol II"; belt.PrimaryValue = 300e3; belt.Stats["Critical Chance"] = 6;
        GearCompare second = KeptCompare(own, KeptRead.AddMinutes(40), VirtualBow(), belt);
        k.Gear = second;
        Check(BattleGear.MarkKept(k, true, KeptRead.AddMinutes(41), out message) == null, "a second item kept: " + message);
        ItemDeltaResult expected = ItemDelta.Compute(afterFirst, second.Equipped, second.New);
        Check(expected.Hypothetical != null && Math.Abs(k.OwnCard.TotalDamage - expected.Hypothetical.TotalDamage) < 1 && Math.Abs(k.OwnCard.TotalDamage - second.Delta.TotalDamageAfter) > 1,
            "...is recalculated from the first item's estimate, not the stale comparison (" + k.OwnCard.TotalDamage + ")");
        Check(k.Gear.OwnCardBeforeKept != null && Math.Abs(k.Gear.OwnCardBeforeKept.TotalDamage - afterFirst.TotalDamage) < 1, "...and remembers the first estimate for an undo");

        // My stats read the card after the item was seen: it already shows the gear worn, so it is left alone.
        StatCard fresh = KeptOwnCard();
        fresh.CapturedUtc = KeptRead.AddHours(2);
        k.OwnCard = fresh;
        k.Gear = KeptCompare(own, KeptRead.AddHours(1));
        Check(BattleGear.MarkKept(k, true, KeptRead.AddHours(3), out message) == null && ReferenceEquals(k.OwnCard, fresh) && k.Gear.Kept == BattleGear.KeptNew && message.Contains("already"),
            "a card read after the item was seen is kept as read: " + message);

        // No card yet: nothing to recalculate.
        var bare = new Knowledge { Gear = KeptCompare(own, KeptRead) };
        Check(BattleGear.MarkKept(bare, true, KeptRead, out message) != null && bare.OwnCard == null && bare.Gear.Kept == null, "without My stats the new item cannot be applied");
        Check(BattleGear.MarkKept(bare, false, KeptRead, out message) == null && bare.Gear.Kept == BattleGear.KeptOld, "...but keeping the old one is noted");

        // The answer and the card from before survive a restart.
        k.OwnCard = own;
        k.Gear = KeptCompare(own, KeptRead.AddMinutes(30));
        BattleGear.MarkKept(k, true, now, out message);
        string kpath = Path.Combine(scratch, "gear-kept-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
        Check(new KnowledgeStore(kpath).Save(k), "the knowledge with an answer is saved");
        var loaded = new Knowledge();
        var store = new KnowledgeStore(kpath);
        Check(store.Load(loaded) && store.Warnings.Count == 0 && loaded.Gear != null && loaded.Gear.Kept == BattleGear.KeptNew && loaded.Gear.KeptUtc.HasValue
            && loaded.Gear.OwnCardBeforeKept != null && loaded.Gear.OwnCardBeforeKept.Stat("critical damage") == own.Stat("Critical Damage"),
            "...and loads with the answer and the card from before (any stat case)");
        Check(BattleGear.MarkKept(loaded, false, now.AddMinutes(5), out message) == null && loaded.OwnCard.Source == "own" && Math.Abs(loaded.OwnCard.TotalDamage - own.TotalDamage) < 1,
            "after a restart the answer can still be switched back: " + message);
    }

    [TestGroup("PetsEggsSplit")]
    static void PetsEggsSplitTests()
    {
        var a = new AutomationSettings();
        a.Normalize();
        var eggs = new EggTask();
        var pets = new PetTask();
        Check(eggs.IsEnabled(a) && pets.IsEnabled(a), "defaults: both on");
        a.Pets.Enabled = false;
        Check(eggs.IsEnabled(a) && !pets.IsEnabled(a), "the pet scan switches off without the eggs");
        a.Pets.Enabled = true; a.Eggs.Enabled = false;
        Check(!eggs.IsEnabled(a) && pets.IsEnabled(a), "the eggs switch off without the pet scan");

        string spath = Path.Combine(scratch, "split-settings-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
        var s = new Settings();
        s.Automation.Eggs.Enabled = true;
        s.Automation.Pets.Enabled = false;
        s.Automation.Pets.RefreshHours = 500;
        s.Save(spath);
        Settings back = Settings.Load(spath, w => { });
        Check(back.Automation.Eggs.Enabled && !back.Automation.Pets.Enabled && back.Automation.Pets.RefreshHours == 168, "the two switches are saved apart, the scan interval is capped at a week");
    }

    // 0.4.1: the owner 2026-11-19, "Stat Goals should also have a spot where you can choose to be ranged or melee so weights for melee dmg or ranged dmg can
    // be calculated properly".
    [TestGroup("GoalBuild")]
    static void GoalBuildTests()
    {
        var g = new GoalOptions();
        Check(g.Weapon == GoalOptions.WeaponAuto && g.ChosenWeapon() == null, "the build follows the weapon by default");
        g.Weapon = " MELEE "; g.Normalize();
        Check(g.Weapon == GoalOptions.WeaponMelee && g.ChosenWeapon() == WeaponKind.Melee, "a melee build is read in any case");
        g.Weapon = "sword"; g.Normalize();
        Check(g.Weapon == GoalOptions.WeaponAuto, "an unknown build falls back to following the weapon");
        g.Weapon = null; g.Normalize();
        Check(g.Weapon == GoalOptions.WeaponAuto, "a settings file without the build follows the weapon");

        StatCard ranged = OwnerCard();
        Check(ReferenceEquals(new GoalOptions().CardFor(ranged), ranged), "auto: the card as read");
        var melee = new GoalOptions { Weapon = GoalOptions.WeaponMelee };
        StatCard judged = melee.CardFor(ranged);
        Check(!ReferenceEquals(judged, ranged) && judged.Weapon == WeaponKind.Melee && ranged.Weapon == WeaponKind.Ranged && judged.TotalDamage == ranged.TotalDamage,
            "melee: a copy with a melee weapon, the card itself unchanged");
        Check(ReferenceEquals(new GoalOptions { Weapon = GoalOptions.WeaponRanged }.CardFor(ranged), ranged), "ranged on a ranged card: the card as read");
        Check(GoalOptions.OtherDamageStat(WeaponKind.Ranged) == "Melee Damage" && GoalOptions.OtherDamageStat(WeaponKind.Melee) == "Ranged Damage", "the damage stat each build ignores");

        // Stat weights: the chosen build decides which damage line is weighed.
        List<StatWeight> wr = StatWeights.Compute(ranged), wm = StatWeights.Compute(judged);
        StatWeight rr = wr.First(w => w.Stat == "Ranged Damage"), rm = wr.First(w => w.Stat == "Melee Damage");
        StatWeight mr = wm.First(w => w.Stat == "Ranged Damage"), mm = wm.First(w => w.Stat == "Melee Damage");
        Check(rr.Simulated && rr.DpsGainPercent > 0 && !rm.Simulated, "ranged build: Ranged Damage counts, Melee Damage does not");
        Check(mm.Simulated && mm.DpsGainPercent > 0 && !mr.Simulated && mr.Note.Contains("melee"), "melee build: Melee Damage counts, Ranged Damage does not (" + mr.Note + ")");

        // Pets: three Melee Damage pets lose for a ranged build and win for a melee one.
        DateTime now = new DateTime(2026, 11, 19, 7, 0, 0, DateTimeKind.Utc);
        Func<PetInventory> inv = () => TestInventory(TestPet("Melee A", false, "Melee Damage", 40), TestPet("Melee B", false, "Melee Damage", 40), TestPet("Melee C", false, "Melee Damage", 40),
            TestPet("Ranged A", false, "Ranged Damage", 8), TestPet("Ranged B", false, "Ranged Damage", 8), TestPet("Ranged C", false, "Ranged Damage", 8));
        StatCard petCard = PetCardFor(pets: 0);
        PetPlan asRanged = PetPlanner.Plan(petCard, inv(), new GoalOptions(), now);
        PetPlan asMelee = PetPlanner.Plan(petCard, inv(), new GoalOptions { Weapon = GoalOptions.WeaponMelee }, now);
        Check(Names(asRanged.Best).Contains("Ranged") && !Names(asRanged.Best).Contains("Melee"), "following a ranged weapon, Ranged Damage pets are picked (" + Names(asRanged.Best) + ")");
        Check(Names(asMelee.Best).Contains("Melee") && !Names(asMelee.Best).Contains("Ranged"), "with a melee build, Melee Damage pets are picked (" + Names(asMelee.Best) + ")");
        Check(asMelee.Warnings.Any(w => w.Contains("melee") && w.Contains("ranged weapon")), "...and the plan says the card shows a ranged weapon (" + string.Join(" | ", asMelee.Warnings) + ")");
        Check(petCard.Weapon == WeaponKind.Ranged, "the planner does not change the card it was given");

        // Keeping a new non-weapon item: the published estimate keeps the weapon that was read, not the build it was judged as.
        var k = new Knowledge();
        StatCard own = KeptOwnCard();
        k.OwnCard = own;
        var ring = new ItemCard { Name = "Ring", Age = "Space", Level = 100, PrimaryStat = "Health", PrimaryValue = 2e6 };
        ring.Stats["Melee Damage"] = 20;
        var ring2 = new ItemCard { Name = "Ring II", Age = "Space", Level = 101, PrimaryStat = "Health", PrimaryValue = 2.4e6 };
        ring2.Stats["Melee Damage"] = 30;
        GearCompare cmp = KeptCompare(melee.CardFor(own), KeptRead.AddMinutes(30), ring, ring2);
        k.Gear = cmp;
        string message;
        Check(cmp.Delta.Hypothetical != null && BattleGear.MarkKept(k, true, KeptRead.AddMinutes(31), out message, melee) == null, "keeping the ring judged as a melee build: " + (cmp.Delta.Explanation ?? ""));
        Check(k.OwnCard.Source == "hypothetical" && k.OwnCard.Weapon == WeaponKind.Ranged && k.OwnCard.TotalDamage > own.TotalDamage,
            "the estimate counts the extra Melee Damage but keeps the ranged weapon that was read (" + k.OwnCard.Weapon + ", " + k.OwnCard.TotalDamage + " vs " + own.TotalDamage + ")");

        // The choice is saved.
        string spath = Path.Combine(scratch, "build-settings-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
        var st = new Settings();
        st.Automation.Goals.Weapon = GoalOptions.WeaponMelee;
        st.Save(spath);
        Check(Settings.Load(spath, w => { }).Automation.Goals.Weapon == GoalOptions.WeaponMelee, "the build is saved and loaded");
    }

    // 0.4.1: the owner 2026-11-19, of the Gear tab's "Last forged item" paragraph: "This is a large block of text that needs to be easier to read".
    [TestGroup("GearLayout")]
    static void GearLayoutTests()
    {
        StatCard own = OwnerCard();
        GearCompare g = KeptCompare(own, KeptRead);
        ItemDeltaResult d = g.Delta;
        string head = GearLayout.Headline(d);
        Check(head == "A trade-off: about 3.2x the damage but 5% less tough." && head.IndexOf((char)10) < 0 && head.Length < 90,
            "one short verdict line: " + head);

        List<GearLayoutRow> rows = GearLayout.Rows(d, g.Equipped, g.New);
        var stats = rows.Select(r => r.Stat.Split(' ')[0] == "Damage" && r.IsPrimary ? "primary" : r.Stat).ToList();
        Check(stats.Distinct(StringComparer.OrdinalIgnoreCase).Count() == stats.Count, "each stat appears once (" + string.Join(", ", stats) + ")");
        Check(rows.Count(r => r.IsPrimary) == 1 && rows.Any(r => r.Stat == "Health") && rows.Any(r => r.Stat == "Critical Damage") && rows.Any(r => r.Stat == "Skill Damage"),
            "the primary stat and every substat of both items are listed");
        int Order(string grp) { return grp == GearLayout.DpsGroup ? 0 : grp == GearLayout.SurvGroup ? 1 : 2; }
        bool ordered = true;
        for (int i = 1; i < rows.Count; i++) if (Order(rows[i].Group) < Order(rows[i - 1].Group)) ordered = false;
        Check(ordered && rows[0].Group == GearLayout.DpsGroup, "grouped: damage per second, then survivability, then no effect (" + string.Join(" | ", rows.Select(r => r.Group + ":" + r.Stat)) + ")");
        var dpsRows = rows.Where(r => r.Group == GearLayout.DpsGroup).ToList();
        bool biggestFirst = true;
        for (int i = 1; i < dpsRows.Count; i++) if (Math.Abs(dpsRows[i].Effect) > Math.Abs(dpsRows[i - 1].Effect) + 1e-9) biggestFirst = false;
        Check(biggestFirst && dpsRows[0].IsPrimary && dpsRows[0].Effect > 100, "the biggest effect leads its group (" + dpsRows[0].Stat + " " + dpsRows[0].EffectText + ")");
        GearLayoutRow health = rows.First(r => r.Stat == "Health");
        Check(health.Now == "7.38%" && health.With == "-" && health.Effect < 0 && health.Also != null && health.Also.Contains("survivability"),
            "Health 7.38% to none: its larger effect leads, the other one is noted (" + health.Group + " " + health.EffectText + ", " + health.Also + ")");
        GearLayoutRow skill = rows.First(r => r.Stat == "Skill Damage");
        Check(skill.Group == GearLayout.NoEffectGroup && skill.EffectText.Contains("not simulated"), "Skill Damage does nothing, and says why: " + skill.EffectText);

        string totals = GearLayout.Totals(d, "Tira");
        Check(totals.StartsWith("Damage 14.2m → 44m", StringComparison.Ordinal) && totals.Contains("Health 83.5m → 79.6m") && totals.Contains("Tira bonus +47.5% → +38%") && !totals.Contains(". "),
            "one totals line: " + totals);

        string foot = GearLayout.Footnote(d);
        int Count(string text, string part) { int n = 0, i = 0; while ((i = text.IndexOf(part, i, StringComparison.OrdinalIgnoreCase)) >= 0) { n++; i += part.Length; } return n; }
        Check(foot != null && Count(foot, "estimate") == 1 && Count(foot, "not simulated") == 1 && Count(foot, "add up exactly") == 1, "every caveat once: " + foot);
        var dupe = new ItemDeltaResult { Estimate = true, EstimateNote = "Estimate: one.", Warnings = new List<string> { "Estimate: one", "The new weapon's kind was not read." } };
        Check(GearLayout.Footnote(dupe) == "Estimate: one. The new weapon's kind was not read.", "a caveat said twice is kept once: " + GearLayout.Footnote(dupe));

        var collar46 = new ItemCard { Name = "Higgs Collar", Level = 46 };
        var collar73 = new ItemCard { Name = "Higgs Collar", Level = 73 };
        Check(GearLayout.Swap(collar46, collar73) == "Lv.46 → Lv.73", "the same item at a new level: " + GearLayout.Swap(collar46, collar73));
        Check(GearLayout.Swap(SpacePistol(), VirtualBow()).StartsWith("Replaces Space Pistol Lv.115", StringComparison.Ordinal), "another item: " + GearLayout.Swap(SpacePistol(), VirtualBow()));
        var bow61 = VirtualBow(); bow61.Level = 61; var quantum61 = new ItemCard { Name = "Quantum Bow", Level = 61 };
        Check(GearLayout.Swap(quantum61, bow61) == "Replaces Quantum Bow Lv.61", "the same level is not repeated: " + GearLayout.Swap(quantum61, bow61));
        Check(GearLayout.Swap(null, VirtualBow()) == null && GearLayout.Rows(null, null, null).Count == 0 && GearLayout.Totals(null, null) == null && GearLayout.Footnote(null) == null, "nothing to lay out");

        var worse = new ItemDeltaResult { Hypothetical = own, DpsChangePercent = -3.2, SurvivabilityChangePercent = -1 };
        var mixed = new ItemDeltaResult { Hypothetical = own, DpsChangePercent = 6, SurvivabilityChangePercent = -2.6 };
        var same = new ItemDeltaResult { Hypothetical = own, DpsChangePercent = 0.2, SurvivabilityChangePercent = -0.1 };
        Check(GearLayout.Headline(worse) == "Keep yours: about 1% less tough and 3% less damage.", GearLayout.Headline(worse));
        Check(GearLayout.Headline(mixed) == "A trade-off: about 6% more damage but 3% less tough.", GearLayout.Headline(mixed));
        Check(GearLayout.Headline(same).StartsWith("Almost no difference", StringComparison.Ordinal), GearLayout.Headline(same));
    }
}
