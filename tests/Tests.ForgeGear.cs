using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// Auto forge gear (src\Tasks: GearPolicy, ForgeTask). The policy is pure and tested with synthetic comparisons and with the real combat model; the loop
// (anvil -> forged-item popup -> Sell/Equip -> Home) runs against scripted games built from the real captures (BattSim) with the reader seams, and once
// with the real readers. Nothing here touches an emulator.
public static partial class Tests
{
    // ================================================================================================ GearPolicy

    /// <summary>A comparison whose band is exactly its central estimate (what an item with no unknowns would give); <paramref name="band"/> widens it.</summary>
    static ItemDeltaResult FgDelta(double dps, double surv, double band = 0)
    {
        return new ItemDeltaResult
        {
            Hypothetical = new StatCard(), DpsChangePercent = dps, SurvivabilityChangePercent = surv,
            DpsChangeLow = dps - band, DpsChangeHigh = dps + band, SurvivabilityChangeLow = surv - band, SurvivabilityChangeHigh = surv + band
        };
    }

    static ItemCard FgItem(string stat = "Damage", WeaponKind kind = WeaponKind.Ranged, double primary = 1e6, params string[] substats)
    {
        var c = new ItemCard { Name = "Test", Age = "Space", Level = 50, PrimaryStat = stat, PrimaryValue = primary, Weapon = kind };
        foreach (string s in substats.Length == 0 ? new[] { "Critical Damage" } : substats) c.Stats[s] = s == "Skill Cooldown" ? -5 : 10;   // possible rolls (Skill Cooldown is shown negative)
        return c;
    }

    static GearDecision FgDecide(double dps, double surv, Action<ForgeOptions> tweak = null, ItemCard eq = null, ItemCard nw = null)
    {
        var opt = new ForgeOptions();
        if (tweak != null) tweak(opt);
        return GearPolicy.Decide(FgDelta(dps, surv), eq ?? FgItem(), nw ?? FgItem(), opt);
    }

    [TestGroup("ForgeGearPolicy")]
    static void ForgeGearPolicyTests()
    {
        var def = new ForgeOptions();
        Check(def.MinGainPercent == 1 && def.MaxLossPercent == 10 && def.WeaponKindChange == "sell" && !def.AutoForgeGear && def.HammersPerRun == 100 && def.EveryMinutes == 30, "The defaults: equip from +1% stronger, never lose more than 10%, other weapon kind is sold, off");

        // ---- better
        GearDecision d = FgDecide(6, 9);
        Check(d.Action == GearAction.Equip && Math.Abs(d.GainPercent - 15.54) < 0.01, "Better on both counts (+6% damage, +9% survivability) is equipped; combined gain (1.06 x 1.09 - 1) = " + d.GainPercent.ToString("0.00") + "%");
        Check(d.Reason.Contains("+6") && d.Reason.Contains("+9") && !d.SkillHeavy, "...the reason names the numbers (" + d.Reason + ")");
        Check(FgDecide(30, -9).Action == GearAction.Equip, "+30% damage for -9% survivability is within the 10% loss limit: equipped");
        Check(FgDecide(0, 2).Action == GearAction.Equip, "One stat up and the other unchanged: equipped");

        // ---- worse
        d = FgDecide(-5, -4);
        Check(d.Action == GearAction.Sell && d.Reason.Contains("weaker overall"), "Worse on both counts is sold (" + d.Reason + ")");
        Check(FgDecide(0.4, 0.4).Action == GearAction.Sell && FgDecide(0.4, 0.4).Reason.Contains("less than 1%"), "Together +0.8% is under the 1% threshold: sold");
        Check(FgDecide(0, 0).Action == GearAction.Sell, "No change at all is sold");
        Check(FgDecide(3, -1, o => o.MinGainPercent = 5).Action == GearAction.Sell && FgDecide(8, -1, o => o.MinGainPercent = 5).Action == GearAction.Equip, "The minimum gain follows the setting for a mixed item (5%: +1.9% sold, +6.9% equipped); a green item is equipped whatever the minimum is");

        // ---- mixed beyond the maximum loss
        d = FgDecide(20, -15);
        Check(d.Action == GearAction.Sell && d.Reason.Contains("survivability drops by more than 10%") && d.GainPercent > 1, "+20% damage but -15% survivability: stronger overall (" + d.GainPercent.ToString("0.0") + "%) yet sold, survivability loss beyond 10%");
        d = FgDecide(-12, 40);
        Check(d.Action == GearAction.Sell && d.Reason.Contains("damage drops by more than 10%"), "-12% damage for +40% survivability: sold, damage loss beyond 10% (" + d.Reason + ")");
        Check(FgDecide(20, -15, o => o.MaxLossPercent = 20).Action == GearAction.Equip, "The maximum loss follows the setting (20%: the same item is equipped)");
        Check(FgDecide(10, -1, o => o.MaxLossPercent = 0).Action == GearAction.Sell, "A maximum loss of 0 sells anything that loses even a little");

        // ---- separate damage and survivability settings (0.3.18, the owner 2026-11-17)
        Check(def.EquipFocus == EquipFocusIds.Combined && def.MinDpsGainPercent == 1 && def.MinSurvivabilityGainPercent == 1 && def.DpsLossLimit() == 10 && def.SurvivabilityLossLimit() == 10, "New defaults: both combined, +1% each, both loss limits 10% (from the old single limit)");
        d = FgDecide(20, -15, o => o.MaxSurvivabilityLossPercent = 20);
        Check(d.Action == GearAction.Equip && d.Reason.Contains("survivability no more than 20%"), "The survivability loss limit alone can be raised: +20% damage for -15% survivability is equipped (" + d.Reason + ")");
        Check(FgDecide(-15, 20, o => o.MaxSurvivabilityLossPercent = 20).Action == GearAction.Sell, "...and raising it does not loosen the damage limit (-15% damage still sold)");
        Check(FgDecide(-15, 20, o => o.MaxDpsLossPercent = 20).Action == GearAction.Equip, "The damage loss limit alone: -15% damage for +20% survivability is equipped at 20%");
        d = FgDecide(4, -3, o => o.EquipFocus = EquipFocusIds.Dps);
        Check(d.Action == GearAction.Equip && d.Reason.Contains("damage per second up at least 1%"), "Damage per second focus: +4% damage, -3% survivability is equipped (" + d.Reason + ")");
        Check(FgDecide(4, -3, o => { o.EquipFocus = EquipFocusIds.Dps; o.MinDpsGainPercent = 5; }).Action == GearAction.Sell, "...below its own minimum (5%) it is sold");
        d = FgDecide(-3, 30, o => o.EquipFocus = EquipFocusIds.Dps);
        Check(d.Action == GearAction.Sell && d.Reason.Contains("less damage per second"), "...a damage loss is sold however much survivability it adds (" + d.Reason + ")");
        Check(FgDecide(-3, 4, o => o.EquipFocus = EquipFocusIds.Survivability).Action == GearAction.Equip && FgDecide(5, -1, o => o.EquipFocus = EquipFocusIds.Survivability).Action == GearAction.Sell, "Survivability focus: +4% survivability for -3% damage is equipped; +5% damage for -1% survivability is sold");
        Check(FgDecide(-3, 4, o => { o.EquipFocus = EquipFocusIds.Survivability; o.MinSurvivabilityGainPercent = 6; }).Action == GearAction.Sell, "...below the survivability minimum (6%) it is sold");
        Check(FgDecide(-12, 30, o => o.EquipFocus = EquipFocusIds.Survivability).Action == GearAction.Sell, "...the damage loss limit (10%) still holds");
        Func<Action<ForgeOptions>> either = () => o => { o.EquipFocus = EquipFocusIds.Either; o.MinDpsGainPercent = 5; o.MinSurvivabilityGainPercent = 3; };
        Check(FgDecide(6, -2, either()).Action == GearAction.Equip && FgDecide(-2, 3.5, either()).Action == GearAction.Equip, "Either one: +6% damage (min 5%) or +3.5% survivability (min 3%) is enough");
        d = FgDecide(4, -1, either());
        Check(d.Action == GearAction.Sell && d.Reason.Contains("neither is enough"), "...+4% damage and -1% survivability reaches neither minimum: sold (" + d.Reason + ")");
        var band = new ForgeOptions { EquipFocus = EquipFocusIds.Dps };
        Check(GearPolicy.Decide(FgDelta(3, -2, 4), FgItem(), FgItem(), band).Action == GearAction.Leave, "Damage focus: when the pessimistic end of the band loses damage, the item is left");
        var old = Json.Deserialize<ForgeOptions>("{\"MinGainPercent\":2,\"MaxLossPercent\":15}");
        old.Normalize();
        Check(old.EquipFocus == EquipFocusIds.Combined && old.MaxDpsLossPercent == 15 && old.MaxSurvivabilityLossPercent == 15 && old.MinGainPercent == 2, "Settings from 0.3.17 carry over: the single 15% loss limit becomes both limits, combined stays the rule");
        var junk = new ForgeOptions { EquipFocus = "nonsense", MinDpsGainPercent = double.NaN, MaxSurvivabilityLossPercent = 400 };
        junk.Normalize();
        Check(junk.EquipFocus == EquipFocusIds.Combined && junk.MinDpsGainPercent == 1 && junk.MaxSurvivabilityLossPercent == 100, "An unknown focus is combined; a NaN minimum is 1%; a limit above 100% is 100%");

        // ---- weapon kind change
        ItemCard ranged = FgItem(kind: WeaponKind.Ranged), melee = FgItem(kind: WeaponKind.Melee), plain = FgItem(kind: WeaponKind.Unknown);
        d = FgDecide(50, 50, null, ranged, melee);
        Check(d.Action == GearAction.Sell && d.Reason.Contains("melee weapon instead of ranged"), "A melee weapon for a ranged one is sold by default, even at +50%/+50% (" + d.Reason + ")");
        d = FgDecide(50, 50, o => o.WeaponKindChange = "leave", ranged, melee);
        Check(d.Action == GearAction.Leave && d.Reason.Contains("melee"), "...and left for the owner when the setting says leave (" + d.Reason + ")");
        Check(FgDecide(50, 50, null, melee, ranged).Action == GearAction.Sell, "A ranged weapon for a melee one is the same question");
        Check(FgDecide(50, 50, null, ranged, ranged).Action == GearAction.Equip, "The same kind is compared on the numbers");
        Check(FgDecide(50, 50, null, plain, plain).Action == GearAction.Equip, "Gloves (a plain 'Damage' line, no kind) are no weapon question: compared on the numbers");
        Check(FgDecide(50, 50, null, ranged, plain).Action == GearAction.Leave, "A weapon whose kind was read on one card only is never equipped blind");
        Check(FgDecide(-50, -50, null, ranged, plain).Action == GearAction.Sell && FgDecide(-50, -50, o => o.WeaponKindChange = "leave", ranged, plain).Action == GearAction.Leave, "...a worse one is sold with 'sell' and left with 'leave'");

        // ---- invalid or unknown comparisons, incomplete cards
        var opt = new ForgeOptions();
        Check(GearPolicy.Decide(null, FgItem(), FgItem(), opt).Action == GearAction.Leave, "No comparison at all: left for the owner");
        Check(GearPolicy.Decide(new ItemDeltaResult { Explanation = "Cannot compare: your card has no Total Damage." }, FgItem(), FgItem(), opt).Action == GearAction.Leave, "A comparison without a hypothetical card (invalid) is left, never sold");
        Check(GearPolicy.Decide(FgDelta(double.NaN, 5), FgItem(), FgItem(), opt).Action == GearAction.Leave && GearPolicy.Decide(FgDelta(5, double.PositiveInfinity), FgItem(), FgItem(), opt).Action == GearAction.Leave, "A NaN or infinite change is left");
        Check(GearPolicy.Decide(FgDelta(-100, 5), FgItem(), FgItem(), opt).Action == GearAction.Leave, "-100% damage (a model failure) is left");
        Check(GearPolicy.Decide(FgDelta(5, 5), FgItem(primary: 0), FgItem(), opt).Action == GearAction.Leave, "An equipped card without a primary value (not read completely) is left");
        Check(GearPolicy.Decide(FgDelta(-5, -5), FgItem(), FgItem(stat: null), opt).Action == GearAction.Leave, "A new card without a primary stat is left, even when the numbers say sell");
        Check(GearPolicy.Decide(FgDelta(5, 5), null, FgItem(), opt).Action == GearAction.Leave && GearPolicy.Decide(FgDelta(5, 5), FgItem(), null, opt).Action == GearAction.Leave, "A missing card is left");
        Check(GearPolicy.Decide(FgDelta(5, 5), FgItem("Damage"), FgItem("Health"), opt).Action == GearAction.Leave, "A weapon against an armour piece (one misread) is left");
        Check(GearPolicy.Decide(FgDelta(5, 5), FgItem(), FgItem(), null).Action == GearAction.Equip, "No options means the defaults");

        // ---- readings that disagree with the popup itself are never acted on (review fixes)
        ItemCard greenButSmaller = FgItem(primary: 5e5), redButBigger = FgItem(primary: 2e6);
        greenButSmaller.GameArrow = 1; redButBigger.GameArrow = -1;
        Check(GearPolicy.Decide(FgDelta(30, 30), FgItem(primary: 2e6), greenButSmaller, opt).Action == GearAction.Leave, "The game's green arrow on a new main stat that was read as smaller: one number was misread, so even a 30%/30% gain is left");
        Check(GearPolicy.Decide(FgDelta(-30, -30), FgItem(primary: 5e5), redButBigger, opt).Action == GearAction.Leave, "...and a red arrow on a new main stat that was read as bigger is left too (it would have been sold)");
        Check(GearPolicy.Decide(FgDelta(30, 30), greenButSmaller, FgItem(primary: 2e6), opt).Action == GearAction.Leave, "...the same check holds for the arrow on the equipped card");
        ItemCard eqA = FgItem(primary: 2e6), nwA = FgItem(primary: 5e5);
        eqA.GameArrow = 1; nwA.GameArrow = -1;
        Check(GearPolicy.Decide(FgDelta(-30, -30), eqA, nwA, opt).Action == GearAction.Sell, "Arrows that agree with the numbers change nothing");
        eqA.GameArrow = 0; nwA.GameArrow = 0;
        Check(GearPolicy.Decide(FgDelta(-30, -30), eqA, nwA, opt).Action == GearAction.Sell, "No arrow read: the numbers decide");
        ItemCard noSubs = FgItem(); noSubs.Stats.Clear();
        Check(GearPolicy.Decide(FgDelta(-30, -30), FgItem(), noSubs, opt).Action == GearAction.Leave, "A new item whose substat lines were all missed is left, not sold on a blind comparison");
        Check(GearPolicy.Decide(FgDelta(30, 30), noSubs, FgItem(), opt).Action == GearAction.Leave, "...and an equipped item whose lines were missed is not a reason to equip");
        ItemCard noSubs2 = FgItem(); noSubs2.Stats.Clear();
        Check(GearPolicy.Decide(FgDelta(30, 30), noSubs, noSubs2, opt).Action == GearAction.Equip, "Both without substats is a plain comparison of the main stat");

        // ---- skill-heavy items
        ItemCard skills = FgItem(substats: new[] { "Skill Damage", "Skill Cooldown", "Critical Damage" });
        d = FgDecide(-2, -1, null, FgItem(), skills);
        Check(d.SkillHeavy && d.Action == GearAction.Sell && d.Reason.IndexOf("skill", StringComparison.OrdinalIgnoreCase) >= 0 && d.Reason.Contains("does not count"), "A skill-heavy item that is no stronger without its skill stats is sold, and the reason says skills are not counted (" + d.Reason + ")");
        d = FgDecide(8, 3, null, FgItem(), skills);
        Check(d.SkillHeavy && d.Action == GearAction.Equip && d.Reason.Contains("does not count"), "...a skill-heavy item that is stronger on the counted stats is equipped, with the same note");
        Check(!GearPolicy.SkillHeavy(FgItem(substats: new[] { "Skill Damage", "Critical Damage", "Health" })) && !FgDecide(8, 3).SkillHeavy && !FgDecide(8, 3).Reason.Contains("skill"), "One skill line among three is not 'mostly skill'; plain items never mention skills");

        // ---- the real combat model
        BattleGear.OddsSeeds = 100;
        StatCard own = BattOwnerCard(new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc));
        ForgedItemInfo better = BattForgedInfo(3e6, 40), worse = BattForgedInfo(226e3, 14.2);
        d = GearPolicy.Decide(ItemDelta.Compute(own, better.Equipped, better.New), better.Equipped, better.New, new ForgeOptions());
        Check(d.Action == GearAction.Equip, "Real ItemDelta: a 3m damage weapon replacing the 1.22m bow is equipped (" + d.Reason + ")");
        d = GearPolicy.Decide(ItemDelta.Compute(own, worse.Equipped, worse.New), worse.Equipped, worse.New, new ForgeOptions());
        Check(d.Action == GearAction.Sell, "Real ItemDelta: a 226k damage pistol replacing the 1.22m bow is sold (" + d.Reason + ")");
        ItemDeltaResult invalid = ItemDelta.Compute(new StatCard(), better.Equipped, better.New);
        Check(GearPolicy.Decide(invalid, better.Equipped, better.New, new ForgeOptions()).Action == GearAction.Leave, "Real ItemDelta against an empty card is invalid: left");
    }

    // ================================================================================================ the loop

    sealed class FgGame
    {
        public BattEnv Env;
        public ForgeTask Task;
        public int Anvils { get { return Env.Sim.Taps.Count(t => t == "Home.Anvil"); } }
        public int Count(string name) { return Env.Names.Count(n => n == name); }
    }

    static ForgedItemInfo FgWorse() { return BattForgedInfo(226e3, 14.2); }
    static ForgedItemInfo FgBetter() { return BattForgedInfo(3e6, 40); }

    /// <summary>
    /// A scripted game on Home with the real readers replaced by seams: item(i) is the popup of the i-th anvil tap; the hammer count falls by
    /// <paramref name="spentPerForge"/> per anvil tap (or is unreadable when <paramref name="readHammers"/> is false).
    /// </summary>
    static FgGame FgNew(Func<int, ForgedItemInfo> item, double hammers, Action<AutomationSettings> tweak = null, string[] guards = null, BattSim sim = null, int spentPerForge = 1, bool readHammers = true)
    {
        sim = sim ?? new BattSim(BHome).Standard();
        var env = BattNewEnv(sim, s => { s.Forge.Compare = true; s.Forge.AutoForgeGear = true; s.Forge.ReserveHammers = 100; if (tweak != null) tweak(s); }, guards ?? new[] { "forge", "forge-decision" });
        env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
        var g = new FgGame { Env = env };
        g.Task = new ForgeTask
        {
            HammerReader = (f, o) => readHammers ? new HammerInfo { Count = hammers - spentPerForge * g.Anvils, Confidence = 1 } : new HammerInfo(),
            ItemReader = (f, o) => item(Math.Max(0, g.Anvils - 1))
        };
        return g;
    }

    static string[] FgRepeat(string a, string b, int n) { return Enumerable.Range(0, n).SelectMany(i => new[] { a, b }).ToArray(); }

    [TestGroup("ForgeGearLoop")]
    static void ForgeGearLoopTests()
    {
        if (BattNeedOcr("Auto forge gear loop")) return;
        BattleGear.OddsSeeds = 100;

        // ---- anvil -> popup -> Sell -> Home, repeated, up to the per-run cap
        {
            FgGame g = FgNew(i => FgWorse(), 5000, s => s.Forge.HammersPerRun = 5);
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(FgRepeat("Home.Anvil", "ForgedItem.Sell", 5)), "Five anvil taps, each followed by Sell, then the per-run cap stops it [" + g.Env.Taken + "]");
            Check(o.Status == TaskStatus.Done && o.Summary.StartsWith("Forged 5: sold 5; 4,995 hammers left", StringComparison.Ordinal) && o.Summary.Contains("limit of 5 hammers for this run"), "Summary: " + o.Summary);
            Check(o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - g.Env.Clock.Now).TotalMinutes - 30) < 0.1, "Next run in 30 minutes (EveryMinutes) while hammers remain above the reserve (" + (o.NextDueUtc.HasValue ? (o.NextDueUtc.Value - g.Env.Clock.Now).TotalMinutes.ToString("0.0") : "none") + ")");
            Check(g.Env.History.Count("gear") == 5 && g.Env.History.Read<GearRecord>("gear", 5).All(r => r.Decision == "sold" && !r.Passive && r.Reason != null && r.Reason.StartsWith("sold", StringComparison.Ordinal)), "Every item is in the 'gear' history with its decision and reason");
            Check(g.Env.Ctx.Knowledge.Gear != null && g.Env.Ctx.Knowledge.Gear.Decision == "sold" && g.Env.Ctx.Knowledge.Gear.Delta != null && g.Env.Sim.Current == BAfterSell, "Knowledge.Gear holds the last item (sold) and the game is back on Home");
            BattAssertSafeForge("Forge loop", g.Env);
        }

        // ---- the hammer reserve
        {
            FgGame g = FgNew(i => FgWorse(), 103);
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Count("Home.Anvil") == 3 && g.Count("ForgedItem.Sell") == 3, "103 hammers with a reserve of 100: exactly three items [" + g.Env.Taken + "]");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("100 hammers left") && o.Summary.Contains("reserve") && o.NextDueUtc.Value - g.Env.Clock.Now >= TimeSpan.FromHours(2) - TimeSpan.FromSeconds(1), "...then it waits for hours, not minutes (" + o.Summary + ")");

            g = FgNew(i => FgWorse(), 100);
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo && o.Summary.Contains("reserve"), "Hammers at the reserve: not a single tap (" + o.Summary + ")");

            g = FgNew(i => FgWorse(), 101);
            g.Task.Run(g.Env.Ctx);
            Check(g.Count("Home.Anvil") == 1, "One hammer above the reserve: one item");

            g = FgNew(i => FgWorse(), 120, spentPerForge: 5);
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Count("Home.Anvil") == 4 && o.Summary.Contains("100 hammers left"), "A game that spends 5 hammers per item (the count on Home is believed): 120 -> 100 in four items, never below the reserve (anvil taps " + g.Count("Home.Anvil") + ")");

            g = FgNew(i => FgWorse(), 5000, readHammers: false);
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo && o.Summary.Contains("hammer count could not be read"), "An unreadable hammer count means no forging at all (" + o.Summary + ")");
        }

        // ---- Equip stops the run; the next run waits for a fresh read of My stats
        {
            FgGame g = FgNew(i => i == 2 ? FgBetter() : FgWorse(), 5000, s => s.Forge.HammersPerRun = 5);
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "Home.Anvil", "ForgedItem.Sell", "Home.Anvil", "ForgedItem.Sell", "Home.Anvil", "ForgedItem.Equip" }), "Two sold, the third item is better: Equip, and the run stops there [" + g.Env.Taken + "]");
            Check(o.Status == TaskStatus.Done && o.Summary.StartsWith("Forged 3: equipped Space Pistol (+", StringComparison.Ordinal) && o.Summary.Contains("damage") && o.Summary.Contains("sold 2") && o.Summary.Contains("hammers left"), "Summary: " + o.Summary);
            Check(Math.Abs((o.NextDueUtc.Value - g.Env.Clock.Now).TotalMinutes - 5) < 0.1, "The next run is a few minutes later, after My stats had its chance (5 minutes)");
            StatCard est = g.Env.Ctx.Knowledge.OwnCard;
            Check(est.Source == "hypothetical" && !est.Complete && g.Env.History.Count("gear") == 3 && g.Env.Ctx.Knowledge.Gear.Decision == "equipped", "The own card is now an estimate; the gear history has all three");

            g.Env.Clock.Now = g.Env.Clock.Now.AddMinutes(6);
            int taps = g.Env.Input.Intended.Count;
            TaskOutcome again = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Input.Intended.Count == taps && again.Status == TaskStatus.NothingToDo && again.Summary.Contains("needs my stats") && again.Summary.Contains("estimate"), "The next run does not decide with the estimate: it needs my stats, no tap (" + again.Summary + ")");
            Check(again.NextDueUtc.Value - g.Env.Clock.Now <= TimeSpan.FromMinutes(11), "...and looks again soon");

            g.Env.Ctx.Knowledge.OwnCard = BattOwnerCard(g.Env.Clock.Now);   // My stats has read the new gear
            g.Env.Sim.Jump(BHome);
            TaskOutcome resumed = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Input.Intended.Count > taps && resumed.Status == TaskStatus.Done, "With a freshly read own card it forges again (" + resumed.Summary + ")");
        }

        // ---- no usable own card, no hammer spent
        {
            Func<Action<StatCard>, FgGame> make = prep =>
            {
                FgGame x = FgNew(i => FgWorse(), 5000, s => s.Forge.HammersPerRun = 1);
                StatCard c = BattOwnerCard(x.Env.Clock.Now);
                prep(c);
                x.Env.Ctx.Knowledge.OwnCard = c;
                return x;
            };
            FgGame none = FgNew(i => FgWorse(), 5000);
            none.Env.Ctx.Knowledge.OwnCard = null;
            TaskOutcome o = none.Task.Run(none.Env.Ctx);
            Check(none.Env.Input.Intended.Count == 0 && o.Status == TaskStatus.NothingToDo && o.Summary.Contains("needs my stats"), "No own card: needs my stats, no tap (" + o.Summary + ")");
            Check(o.NextDueUtc.Value - none.Env.Clock.Now == ForgeTask.NeedsStatsRecheck, "...and a short recheck (10 minutes)");
            FgGame off = FgNew(i => FgWorse(), 5000, s => s.OwnCard.Enabled = false);
            off.Env.Ctx.Knowledge.OwnCard = null;
            o = off.Task.Run(off.Env.Ctx);
            Check(o.Summary.Contains("Read my stats") && o.NextDueUtc.Value - off.Env.Clock.Now == ForgeTask.NeedsStatsOffRecheck, "With My stats switched off it says what to turn on and does not ask again for an hour (" + o.Summary + ")");
            FgGame old = make(c => c.CapturedUtc = c.CapturedUtc.AddHours(-30));
            o = old.Task.Run(old.Env.Ctx);
            Check(old.Env.Input.Intended.Count == 0 && o.Summary.Contains("older than 7 hours"), "A card older than the refresh interval plus an hour: no tap (" + o.Summary + ")");
            FgGame elevenOld = make(c => c.CapturedUtc = c.CapturedUtc.AddHours(-10));   // 11 hours old: inside PvP's 2 x refresh, outside the gear cap
            o = elevenOld.Task.Run(elevenOld.Env.Ctx);
            Check(elevenOld.Env.Input.Intended.Count == 0 && o.Summary.Contains("older than 7 hours"), "A card 11 hours old (inside PvP's twice the refresh) is too old for a gear decision (review): no tap (" + o.Summary + ")");
            FgGame stale = make(c => { });
            stale.Env.Ctx.Knowledge.OwnCardStaleSinceUtc = stale.Env.Clock.Now.AddMinutes(-3);
            o = stale.Task.Run(stale.Env.Ctx);
            Check(stale.Env.Input.Intended.Count == 0 && o.Summary.Contains("power changed since My stats was read"), "The engine saw the power change (OwnCardStaleSinceUtc): the card is not decided on, no tap (" + o.Summary + ")");
            FgGame partial = make(c => c.Complete = false);
            o = partial.Task.Run(partial.Env.Ctx);
            Check(partial.Env.Input.Intended.Count == 0 && o.Summary.Contains("not read completely"), "An incomplete card: no tap (" + o.Summary + ")");
            FgGame fresh = make(c => c.CapturedUtc = c.CapturedUtc.AddHours(-5));
            fresh.Task.Run(fresh.Env.Ctx);
            Check(fresh.Count("Home.Anvil") > 0, "A card 6 hours old (inside the 6 hour refresh plus an hour) is still good");
        }

        // ---- an unknown screen stops without tapping anything more
        {
            var unk = new Frame(1080, 1920);
            FgGame g = FgNew(i => FgWorse(), 5000, null, null, new BattSim(BHome).Standard().Register("blank", unk).Link(BHome, "Home.Anvil", "blank"));
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "Home.Anvil" }) && o.Status == TaskStatus.Attention && g.Env.Ctx.Knowledge.Gear == null, "After the anvil tap the game shows an unknown screen: nothing more is tapped, a capture is asked for [" + g.Env.Taken + "] (" + o.Summary + ")");

            g = FgNew(i => FgWorse(), 5000, null, null, new BattSim(BHome).Standard().Link(BHome, "Home.Anvil", BDungeons));
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "Home.Anvil" }) && o.Status == TaskStatus.Blocked && o.Summary.Contains("Dungeons"), "Another known screen after the anvil stops the run too [" + g.Env.Taken + "] (" + o.Summary + ")");

            g = FgNew(i => FgWorse(), 5000, null, null, new BattSim(BHome).Standard().Link(BHome, "Home.Anvil", BHome));
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "Home.Anvil" }) && o.Status == TaskStatus.Blocked && o.Summary.Contains("no forged item appeared"), "An anvil tap that shows no popup is not repeated [" + g.Env.Taken + "] (" + o.Summary + ")");

            // a few unknown frames while the item pops in are waited out
            var sim = new BattSim(BHome).Standard().Register("anim", new Frame(1080, 1920)).Register("anim2", new Frame(1080, 1920)).Sequence("anim", "anim2", BForged).Link(BHome, "Home.Anvil", "anim");
            g = FgNew(i => FgWorse(), 5000, s => s.Forge.HammersPerRun = 1, null, sim);
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "Home.Anvil", "ForgedItem.Sell" }) && o.Status == TaskStatus.Done, "Brief unknown frames while the popup comes in are waited out [" + g.Env.Taken + "] (" + o.Summary + ")");

            // after Sell the game never gets back to Home
            g = FgNew(i => FgWorse(), 5000, null, null, new BattSim(BHome).Standard().Link(BForged, "ForgedItem.Sell", BDungeons));
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Count("ForgedItem.Sell") == 1 && g.Count("Home.Anvil") == 1 && o.Status == TaskStatus.Blocked, "A game that does not come back to Home after Sell stops the run (" + o.Summary + ")");
        }

        // ---- a popup that cannot be read or decided stops the run and stays on screen
        {
            FgGame g = FgNew(i => i == 1 ? new ForgedItemInfo { Confidence = 0 } : FgWorse(), 5000);
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "Home.Anvil", "ForgedItem.Sell", "Home.Anvil" }) && g.Env.Sim.Current == BForged && o.Status == TaskStatus.Done && o.Summary.Contains("left") && o.Summary.Contains("sold 1"), "An unreadable second popup is left on screen; the run stops [" + g.Env.Taken + "] (" + o.Summary + ")");
            Check(g.Env.Ctx.Knowledge.Gear.Decision == "left for the owner" && g.Env.History.Count("gear") == 2, "...and recorded as left for the owner");

            Func<ForgedItemInfo> melee = () => { ForgedItemInfo m = BattForgedInfo(3e6, 40); m.New.Weapon = WeaponKind.Melee; return m; };
            g = FgNew(i => melee(), 5000, s => s.Forge.HammersPerRun = 1);
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "Home.Anvil", "ForgedItem.Sell" }) && g.Env.Ctx.Knowledge.Gear.Decision == "sold" && o.Summary.Contains("sold"), "A better melee weapon for a ranged build is sold (WeaponKindChange sell) [" + g.Env.Taken + "]");
            g = FgNew(i => melee(), 5000, s => s.Forge.WeaponKindChange = "leave");
            o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "Home.Anvil" }) && g.Env.Sim.Current == BForged && g.Env.Ctx.Knowledge.Gear.Decision == "left for the owner", "...and left on screen with WeaponKindChange leave [" + g.Env.Taken + "] (" + o.Summary + ")");
        }

        // ---- guards off: no anvil tap
        {
            foreach (string[] guards in new[] { new string[0], new[] { "forge" }, new[] { "forge-decision" }, new[] { "auto-forge", "pvp-fight" } })
            {
                FgGame g = FgNew(i => FgWorse(), 5000, null, guards);
                TaskOutcome o = g.Task.Run(g.Env.Ctx);
                Check(g.Env.Input.Intended.Count == 0 && g.Env.Sim.Taps.Count == 0 && o.Status == TaskStatus.NothingToDo && o.Summary.Contains("guard"), "Guards [" + string.Join(",", guards) + "]: no anvil tap, no tap at all (" + o.Summary + ")");
            }
            FgGame off = FgNew(i => FgWorse(), 5000, s => s.Forge.AutoForgeGear = false);
            TaskOutcome oo = off.Task.Run(off.Env.Ctx);
            Check(off.Env.Input.Intended.Count == 0 && oo.Status == TaskStatus.NothingToDo, "Auto forge gear switched off: nothing");
        }

        // ---- dry run: stops after the first recorded tap
        {
            FgGame g = FgNew(i => FgWorse(), 5000);
            g.Env.Input.DryRun = true;
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Names.SequenceEqual(new[] { "Home.Anvil" }) && g.Env.Sim.Device.Inputs.Count == 0 && o.Status == TaskStatus.Done && o.Summary.Contains("Dry run") && g.Env.History.Count("gear") == 0, "Dry run: one intended anvil tap, nothing sent, nothing recorded as forged [" + g.Env.Taken + "] (" + o.Summary + ")");
        }

        // ---- cancelling stops between items
        {
            FgGame g = FgNew(i => FgWorse(), 5000);
            var cts = new System.Threading.CancellationTokenSource();
            g.Env.Ctx.Cancel = cts.Token;
            int sells = 0;
            var inner = g.Task.ItemReader;
            g.Task.ItemReader = (f, o) => { if (++sells == 3) cts.Cancel(); return inner(f, o); };
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            // the third popup is read after Stop: it is not sold (a Sell cannot be undone), it stays for the user
            Check(g.Count("Home.Anvil") == 3 && g.Count("ForgedItem.Sell") == 2 && o.Summary.Contains("Forged 3"), "A stop request ends the run: the item in hand is left, not sold, with the progress in the summary [" + g.Env.Taken + "] (" + o.Summary + ")");
            Check(o.LeftForUser != null && o.LeftForUser.StartsWith("Space Pistol: ", StringComparison.Ordinal) && o.StopRound, "...and says so (LeftForUser '" + o.LeftForUser + "')");
        }
        {
            // cancelled between two items, with the popup sold: the next anvil is not tapped
            FgGame g = FgNew(i => FgWorse(), 5000);
            var cts = new System.Threading.CancellationTokenSource();
            g.Env.Ctx.Cancel = cts.Token;
            var inner = g.Task.HammerReader;
            int reads = 0;
            g.Task.HammerReader = (f, x) => { HammerInfo h = inner(f, x); if (++reads == 3) cts.Cancel(); return h; };   // read after the second sale
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Count("Home.Anvil") == 2 && g.Count("ForgedItem.Sell") == 2 && o.Status == TaskStatus.Blocked && o.Summary.Contains("Forged 2") && o.Summary.Contains("Stop was pressed") && o.LeftForUser == null,
                "A stop request between two items ends the run before the next anvil tap, nothing is left [" + g.Env.Taken + "] (" + o.Summary + ")");
        }

        // ---- the real readers: two forged-item popups from the real captures
        {
            int n = 0;
            var sim = new BattSim(BHome).Standard().Register("w3", GameFrame("w3-forged-item.png")).Link("w3", "ForgedItem.Sell", BAfterSell).Link("w3", "ForgedItem.Equip", BAfterSell);
            Func<string> next = () => (n++ % 2 == 0) ? BForged : "w3";
            sim.Link(BHome, "Home.Anvil", next).Link(BAfterSell, "Home.Anvil", next);
            var env = BattNewEnv(sim, s => { s.Forge.AutoForgeGear = true; s.Forge.ReserveHammers = 100; s.Forge.HammersPerRun = 2; }, new[] { "forge", "forge-decision" });
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            TaskOutcome o = new ForgeTask().Run(env.Ctx);
            GearRecord[] recs = env.History.Read<GearRecord>("gear", 5).ToArray();
            Check(recs.Length == 2 && recs[0].New.Name == "Space Pistol" && recs[1].New != null && Math.Abs(recs[1].New.PrimaryValue - 53800) < 200, "Real readers on 81-forge-item.png and w3-forged-item.png: both popups were read and recorded (" + string.Join(" / ", recs.Select(r => r.New == null ? "?" : r.New.Name + " " + r.Decision)) + ")");
            Check(recs.All(r => r.Decision == "sold") && env.Names.SequenceEqual(FgRepeat("Home.Anvil", "ForgedItem.Sell", 2)), "Both are far weaker than the equipped items: sold [" + env.Taken + "] (" + o.Summary + ")");
            BattAssertSafeForge("Forge real readers", env);
        }
    }

    // ================================================================================================ through the engine

    [TestGroup("ForgeGearEngine")]
    static void ForgeGearEngineTests()
    {
        if (BattNeedOcr("Auto forge gear in the engine")) return;
        BattleGear.OddsSeeds = 100;
        Frame home = GameFrame("02-home.png"), popup = GameFrame(BForged), afterSell = GameFrame(BAfterSell);
        foreach (bool on in new[] { false, true })
        {
            using (var rig = new EnRig(s => { s.Automation.PassiveWatch = false; s.Automation.Rewards.CollectOffline = false; s.Automation.Forge.AutoForgeGear = on; s.Automation.Forge.HammersPerRun = 3; s.Automation.Forge.ReserveHammers = 100; }, screen: home))
            {
                string state = "home";
                rig.Device.OnInput = line =>
                {
                    if (!line.StartsWith("tap ", StringComparison.Ordinal)) return;
                    string[] p = line.Split(' ');
                    int x = int.Parse(p[1]), y = int.Parse(p[2]);
                    if (state == "home" && x == Catalog.Home.AutoForge.TapX && y == Catalog.Home.AutoForge.TapY) { state = "auto"; rig.Device.SetFrame(GameFrame(BAutoForge)); }
                    else if (state == "auto" && x == Catalog.AutoForge.Close.TapX && y == Catalog.AutoForge.Close.TapY) { state = "home"; rig.Device.SetFrame(home); }
                    else if (state == "home" && x == Catalog.Home.Anvil.TapX && y == Catalog.Home.Anvil.TapY) { state = "popup"; rig.Device.SetFrame(popup); }
                    else if (state == "popup" && x == Catalog.ForgedItem.Sell.TapX && y == Catalog.ForgedItem.Sell.TapY) { state = "home"; rig.Device.SetFrame(afterSell); }
                };
                rig.Add("ownCard", c => { StatCard card = BattOwnerCard(c.Clock.UtcNow); card.Power = 339e6; c.Knowledge.OwnCard = card; return TaskOutcome.Done("read", c.Clock.UtcNow.AddHours(6)); });
                var forge = new ForgeTask();
                rig.Add("forge", c => forge.Run(c));
                var host = rig.Create();
                EnExec(rig, "start");
                rig.Pump();
                int[][] taps = rig.Device.Taps().ToArray();
                if (!on)
                {
                    Check(taps.Length == 0 && host.GetStatus().Tasks.First(t => t.Id == "forge").Enabled == false, "Engine, Auto forge gear off: the forge task is off and nothing is tapped");
                    Check(!rig.Link.Input.IsGuardEnabled("forge") && !rig.Link.Input.IsGuardEnabled("forge-decision"), "...and neither the 'forge' nor the 'forge-decision' guard is on");
                    continue;
                }
                Check(rig.Link.Input.IsGuardEnabled("forge") && rig.Link.Input.IsGuardEnabled("auto-forge") && rig.Link.Input.IsGuardEnabled("forge-decision") && !rig.Link.Input.IsGuardEnabled("forge-upgrade"), "Engine, Auto forge gear on: the 'forge', 'auto-forge' and 'forge-decision' guards follow the option (and not the forge upgrade's)");
                Check(rig.Order.IndexOf("ownCard") >= 0 && rig.Order.IndexOf("ownCard") < rig.Order.IndexOf("forge"), "My stats runs before Auto forge gear in the round (" + string.Join(",", rig.Order) + ")");
                // the game's Auto Forge is tried first: its popup shows 18 hammers at once, more than the 3 a run may use, so it is closed unchanged and the anvil is used
                bool pattern = taps.Length == 8 && taps[0][0] == Catalog.Home.AutoForge.TapX && taps[0][1] == Catalog.Home.AutoForge.TapY && taps[1][0] == Catalog.AutoForge.Close.TapX && taps[1][1] == Catalog.AutoForge.Close.TapY;
                for (int i = 2; pattern && i < 8; i += 2)
                    pattern = taps[i][0] == Catalog.Home.Anvil.TapX && taps[i][1] == Catalog.Home.Anvil.TapY && taps[i + 1][0] == Catalog.ForgedItem.Sell.TapX && taps[i + 1][1] == Catalog.ForgedItem.Sell.TapY;
                Check(pattern, "Three hammers per run: Auto and its popup's Close (18 at once is too many), then anvil, Sell, anvil, Sell, anvil, Sell and nothing else (" + taps.Length + " taps)");
                TaskView view = host.Scheduler.Views(host.GetSettings().Automation, null, rig.Clock.UtcNow).First(t => t.Id == "forge");
                Check(view.LastOk == true && view.LastSummary != null && view.LastSummary.StartsWith("Forged 3: sold 3", StringComparison.Ordinal), "The dashboard row says what happened (" + view.LastSummary + ")");
                Check(view.NextDue.HasValue && Math.Abs((view.NextDue.Value - rig.Clock.UtcNow).TotalMinutes - 30) < 3, "The next run is about 30 minutes away (" + (view.NextDue.HasValue ? (view.NextDue.Value - rig.Clock.UtcNow).TotalMinutes.ToString("0") : "none") + ")");
                Check(host.Knowledge.Gear != null && host.Knowledge.Gear.Decision == "sold", "Knowledge.Gear holds the last sold item");
                state = "home"; rig.Device.SetFrame(home);
                rig.Advance(TimeSpan.FromMinutes(31));
                rig.Pump();
                Check(rig.Device.Taps().Count == 16, "Half an hour later it forges three more (" + rig.Device.Taps().Count + " taps)");
            }
        }
    }

    [TestGroup("ForgeGearEngineLeftoverPopup")]
    static void ForgeGearEngineLeftoverPopupTests()
    {
        if (BattNeedOcr("Auto forge gear leftover popup")) return;
        // A forged-item popup stays on screen (the owner forged by hand). With Auto forge gear on, every round that finds it hands it to the Forge task,
        // not only the rounds in which the forge is due (the old Decide for me switch no longer exists).
        foreach (bool on in new[] { true, false })
        {
            using (var rig = new EnRig(s => { s.Automation.PassiveWatch = false; s.Automation.Rewards.CollectOffline = false; s.Automation.Forge.AutoForgeGear = on; }, screen: GameFrame(BForged)))
            {
                int forgeRuns = 0;
                rig.Add("forge", c => { forgeRuns++; return TaskOutcome.Done("looked", c.Clock.UtcNow.AddHours(6)); });
                rig.Add("eggs", c => TaskOutcome.Done("checked", c.Clock.UtcNow.AddMinutes(3)));
                rig.Create();
                EnExec(rig, "start");
                rig.Pump();
                int first = forgeRuns;
                rig.Advance(TimeSpan.FromMinutes(5));
                rig.Pump();
                if (on) Check(first == 1 && forgeRuns == 2, "Auto forge gear on: a leftover popup reaches the Forge task in the next round although the forge is not due (runs " + first + " then " + forgeRuns + ")");
                else Check(forgeRuns == 0, "Auto forge gear off: the Forge task is never run for a leftover popup (" + forgeRuns + ")");
                Check(rig.Device.Taps().Count == 0, "...and nothing is tapped by the engine itself");
            }
        }
    }

    [TestGroup("ForgeGearEngineStatsAfterEquip")]
    static void ForgeGearEngineStatsAfterEquipTests()
    {
        // After an Equip the own card is only the estimate, and Auto forge gear waits for a real read. The engine must ask My stats for one at
        // once (forced), not only when the power on Home changes by more than 0.2% or when My stats' own six hours are up.
        foreach (bool equip in new[] { true, false })
        {
            using (var rig = new EnRig(s => { s.Automation.PassiveWatch = false; s.Automation.Rewards.CollectOffline = false; s.Automation.Forge.AutoForgeGear = true; }))
            {
                int ownRuns = 0; bool lastForced = false;
                rig.Add("ownCard", c =>
                {
                    ownRuns++; lastForced = c.Forced;
                    StatCard card = BattOwnerCard(c.Clock.UtcNow); card.Power = 339e6; c.Knowledge.OwnCard = card;
                    return TaskOutcome.Done("read", c.Clock.UtcNow.AddHours(6));
                });
                rig.Add("forge", c =>
                {
                    if (!equip) return TaskOutcome.Done("Forged 3: sold 3", c.Clock.UtcNow.AddMinutes(30));
                    // what BattleGear.AfterEquip leaves: the estimate, with the last read power (so the Home plate shows no change)
                    StatCard h = c.Knowledge.OwnCard.Clone(); h.Source = "hypothetical"; h.Complete = false; c.Knowledge.OwnCard = h;
                    return TaskOutcome.Done("Forged 1: equipped Plasma Bow", c.Clock.UtcNow.AddMinutes(5));
                });
                rig.Create();
                EnExec(rig, "start");
                rig.Pump();
                if (equip)
                {
                    Check(ownRuns == 2 && lastForced, "After an Equip My stats reads the new gear in the next round, forced (runs " + ownRuns + ", forced " + lastForced + ")");
                    Check(rig.Host.Knowledge.OwnCard != null && rig.Host.Knowledge.OwnCard.Source != "hypothetical", "...so the own card is a real read again before the next forging run");
                }
                else Check(ownRuns == 1, "Without an Equip My stats is not read again (runs " + ownRuns + ")");
            }
        }
    }

    // ================================================================================================ source safety

    [TestGroup("ForgeGearSafety")]
    static void ForgeGearSafetyTests()
    {
        foreach (string f in new[] { "ForgeTask.cs", "GearPolicy.cs" })
        {
            string src = System.IO.File.ReadAllText(System.IO.Path.Combine(project, "src", "Tasks", f));
            string code = string.Join("\n", src.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal) && !l.TrimStart().StartsWith("///", StringComparison.Ordinal)));
            var bad = new[] { "IDevice", "AdbDevice", "AdbClient", "TapManual", "EnableGuard", "DisableGuard", "Process.Start", ".Swipe(", "DragCorridor", "Catalog.Shop", "Skip", "SlotPlus", "Gem" }.Where(w => code.Contains(w)).ToList();
            Check(bad.Count == 0, f + " taps only through SafeInput, never changes a guard, names no skip, shop or gem target" + (bad.Count == 0 ? "" : " (found " + string.Join(", ", bad) + ")"));
        }
        // the only targets ForgeTask taps
        string task = System.IO.File.ReadAllText(System.IO.Path.Combine(project, "src", "Tasks", "ForgeTask.cs"));
        var tapped = System.Text.RegularExpressions.Regex.Matches(task, @"Catalog\.(\w+\.\w+)").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x).ToArray();
        Check(tapped.SequenceEqual(new[] { "ForgedItem.Equip", "ForgedItem.Sell", "Home.Anvil", "Home.WaitingCardFor", "Home.WaitingItem" }), "ForgeTask refers to exactly four catalog targets: the anvil, the item waiting on it, Sell and Equip, plus WaitingCardFor, which picks Home.WaitingItem or Home.WaitingStack for the card (" + string.Join(", ", tapped) + ")");
        Check(Catalog.Find("Home.WaitingStack").Guard == null && Catalog.Find("Home.WaitingStack").Screens.SequenceEqual(new[] { ScreenId.Home }), "...Home.WaitingStack, the large stack's tap, is a Home-only card tap like Home.WaitingItem");
        Check(Catalog.Find("Home.Anvil").Guard == "forge" && Catalog.Find("ForgedItem.Sell").Guard == "forge-decision" && Catalog.Find("ForgedItem.Equip").Guard == "forge-decision", "...each behind its guard");
        Check(!Catalog.Find("Home.Anvil").Name.Contains("Gem") && Catalog.Find("Home.Anvil").Screens.All(sc => !Catalog.Forbidden(sc).Any(z => z.Rect.Contains(Catalog.Find("Home.Anvil").TapX, Catalog.Find("Home.Anvil").TapY))), "The anvil target is clear of every forbidden zone of Home");
    }
}
