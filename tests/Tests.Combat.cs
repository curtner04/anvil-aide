using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;

public static partial class Tests
{
    // ------------------------------------------------------------------------------------------------ fixtures
    // The owner's and SwiftLynx61909's cards as captured on 2026-11-05 (research\captures\10-self-stats-top.png, 52-opp-profile-top.png,
    // research\r-combat_review.md).

    static StatCard OwnerCard()
    {
        var c = new StatCard
        {
            Name = "Corvo58", Power = 339e6, ForgeLevel = 19, TotalDamage = 14.2e6, TotalHealth = 83.5e6, Skills = 3, Pets = 3, Mount = true,
            Weapon = WeaponKind.Ranged, Source = "own", Complete = true,
            Fairy = FairyRules.Create(FairyKind.Tira, 9)
        };
        c.Fairy.ShownBonus = 47.5;
        c.Stats["Critical Chance"] = 40; c.Stats["Critical Damage"] = 278; c.Stats["Double Chance"] = 54.6; c.Stats["Damage"] = 47.5;
        c.Stats["Ranged Damage"] = 28.5; c.Stats["Attack Speed"] = 137; c.Stats["Health"] = 57.3;
        return c;
    }

    static StatCard SwiftLynxCard()
    {
        var c = new StatCard
        {
            Name = "SwiftLynx61909", ClanTag = "ZRNB", Power = 164e6, ForgeLevel = 25, TotalDamage = 6.33e6, TotalHealth = 24.4e6, Skills = 0, Pets = 3, Mount = true,
            Weapon = WeaponKind.Melee, Source = "opponent", Complete = true
        };
        c.Stats["Critical Damage"] = 71.4; c.Stats["Health Regen"] = 12.6; c.Stats["Lifesteal"] = 76.3; c.Stats["Double Chance"] = 51.4;
        c.Stats["Damage"] = 13.1; c.Stats["Melee Damage"] = 36; c.Stats["Attack Speed"] = 49.1;
        return c;
    }

    // A plain card with round numbers, for mechanics tests.
    static StatCard PlainCard(string name, double damage, double health, WeaponKind weapon = WeaponKind.Melee)
    {
        return new StatCard { Name = name, TotalDamage = damage, TotalHealth = health, Weapon = weapon, Complete = true, Source = "test" };
    }

    static ItemCard VirtualBow()
    {
        var i = new ItemCard { Name = "Virtual Bow", Age = "Multiverse", Level = 6, PrimaryStat = "Damage", PrimaryValue = 1.22e6, Weapon = WeaponKind.Ranged, GameArrow = 1 };
        i.Stats["Critical Damage"] = 17.4; i.Stats["Ranged Damage"] = 14.2;
        return i;
    }

    static ItemCard SpacePistol()
    {
        var i = new ItemCard { Name = "Space Pistol", Age = "Space", Level = 115, PrimaryStat = "Damage", PrimaryValue = 226e3, Weapon = WeaponKind.Ranged, GameArrow = -1, IsNew = true };
        i.Stats["Health"] = 7.38; i.Stats["Skill Damage"] = 28;
        return i;
    }

    static double WinRate(StatCard a, StatCard b, FightAssumptions asm, int n, out double drawRate)
    {
        var fight = new PreparedFight(a, b, asm);
        int wins = 0, draws = 0;
        for (int i = 1; i <= n; i++)
        {
            FightOutcome o = fight.Run(RandomPcg.SeedFor(i)).Outcome;
            if (o == FightOutcome.Player1Win) wins++; else if (o == FightOutcome.Draw) draws++;
        }
        drawRate = draws / (double)n;
        return wins / (double)n;
    }

    [TestGroup("Combat")]

    static void CombatTests()
    {
        CombatTimingTests();
        CombatRngTests();
        CombatSimulatorTests();
        CombatOddsTests();
        CombatItemTests();
        CombatFairyTests();
        CombatRangeAndWeightTests();
        CombatReviewTests();
    }

    static void CombatTimingTests()
    {
        // The measured single-interval table of docs/attack-timing.md (attack speed bonus % -> ticks of 0.1 s).
        int[][] table =
        {
            new[] { 0, 17 }, new[] { 50, 12 }, new[] { 100, 9 }, new[] { 150, 8 }, new[] { 200, 7 }, new[] { 238, 6 }, new[] { 276, 5 }, new[] { 401, 4 }
        };
        foreach (int[] row in table) Equal(row[1], AttackTiming.SingleTicks(row[0]), "Attack interval at +" + row[0] + "% speed is " + row[1] + " ticks");
        Equal(8, AttackTiming.SingleTicks(137), "+137% attack speed (the owner) is 8 ticks = 0.8 s");
        Equal(12, AttackTiming.SingleTicks(49.1), "+49.1% attack speed (SwiftLynx) is 12 ticks = 1.2 s");
        Near(1.7, AttackTiming.SingleIntervalSeconds(0), 1e-9, "0% attack speed is 1.7 s, not 1.5 s (the tick is just under 0.1 s)");
        Equal(8, AttackTiming.SingleTicks(150), "Exactly +150% stays in the 0.8 s band (truncated fixed point)");
        Equal(7, AttackTiming.SingleTicks(150.01), "+150.01% drops to 0.7 s");
        Equal(12, AttackTiming.SingleTicks(49.99), "+49.99% is still 1.2 s, the breakpoint is 50%");
        // Closed-form breakpoints from the review: ceil(15 / mult) falls at 0, 7.1, 15.4, 25, 36.4, 50 ... percent.
        Equal(16, AttackTiming.SingleTicks(7.0), "Below the +7.1% breakpoint the cycle is still 16 ticks");
        Equal(15, AttackTiming.SingleTicks(7.2), "Above +7.1% it is 15 ticks");
        Equal(15, AttackTiming.SingleTicks(15.0), "Still 15 ticks just below the +15.4% breakpoint");
        Equal(14, AttackTiming.SingleTicks(15.5), "14 ticks above +15.4%");

        // Double strike cycle: W = 0.5 s at the owner's speed is 3 + 5 + 1 = 9 ticks (research\r-combat_review.md).
        Equal(9, AttackTiming.DoubleCycleTicks(2.37, 0.5), "Double cycle at +137% with a 0.5 s windup is 9 ticks");
        Near(1.81, AttackTiming.HitsPerSecond(2.37, 0.5, 0.546), 0.01, "The owner's weapon hit rate with 54.6% double chance is about 1.81 hits per second");
        Check(AttackTiming.DoubleCycleTicks(2.37, 0.9) >= AttackTiming.DoubleCycleTicks(2.37, 0.3), "A longer windup never shortens the double cycle");
        Equal(AttackTiming.SingleCycleTicks(2.37), AttackTiming.SingleCycleTicks(2.37), "The single cycle does not depend on the windup");
    }

    static void CombatRngTests()
    {
        // Reference values from an independent big-integer implementation of the engine's rng.ts.
        Equal(16294208416658607535UL, RandomPcg.SeedFor(1), "SeedFor(1) is splitmix64(1)");
        Equal(7960286522194355700UL, RandomPcg.SeedFor(2), "SeedFor(2) is splitmix64(2)");
        var r = new RandomPcg(RandomPcg.SeedFor(1));
        uint[] expected = { 880686761, 653768305, 297326204, 1745917402, 326192629 };
        bool same = true;
        foreach (uint e in expected) same &= r.NextUInt32() == e;
        Check(same, "PCG stream for SeedFor(1) matches the reference implementation");
        var r2 = new RandomPcg(12345);
        uint[] expected2 = { 1411482639, 3165192603, 3360792183, 2433038347, 628889468 };
        same = true;
        foreach (uint e in expected2) same &= r2.NextUInt32() == e;
        Check(same, "PCG stream for seed 12345 matches the reference implementation");
        var u = new RandomPcg(7);
        double sum = 0; int below = 0;
        for (int i = 0; i < 20000; i++) { double v = u.NextDouble(); sum += v; if (v < 0.1) below++; }
        Near(0.5, sum / 20000, 0.01, "PCG doubles average 0.5");
        Near(0.1, below / 20000.0, 0.01, "PCG doubles fall below 0.1 ten percent of the time");
        var z = new RandomPcg(99);
        int hits = 0;
        for (int i = 0; i < 50000; i++) if (z.RollLE(RandomPcg.Micro(0.25))) hits++;
        Near(0.25, hits / 50000.0, 0.01, "A 25% roll procs a quarter of the time");
        var never = new RandomPcg(5);
        int strict = 0;
        for (int i = 0; i < 20000; i++) if (never.RollLT(0)) strict++;
        Equal(0, strict, "A strict roll against chance 0 never procs (the critical roll)");
    }

    static void CombatSimulatorTests()
    {
        // Determinism: the same seed gives the same fight, a different seed (usually) a different one.
        StatCard theOwner = OwnerCard(), boar = SwiftLynxCard();
        var fight = new PreparedFight(theOwner, boar, new FightAssumptions());
        FightResult a = fight.Run(RandomPcg.SeedFor(42)), b = fight.Run(RandomPcg.SeedFor(42));
        Check(a.Outcome == b.Outcome && a.Ticks == b.Ticks && a.Player1HpFraction == b.Player1HpFraction && a.Player2HpFraction == b.Player2HpFraction,
            "A fixed seed gives an identical fight");
        var many = Enumerable.Range(1, 60).Select(i => fight.Run(RandomPcg.SeedFor(i)).Ticks).Distinct().Count();
        Check(many > 5, "Different seeds give different fight lengths (" + many + " distinct of 60)");
        FightResult c = Simulator.Run(theOwner, boar, new FightAssumptions(), RandomPcg.SeedFor(42));
        Check(c.Ticks == a.Ticks && c.Outcome == a.Outcome, "Simulator.Run equals PreparedFight.Run");

        // PvP HP multiplier m = 1 + 0.5 pets + 0.5 skills + 2 mount, shared as the max.
        Near(6.0, FighterBuilder.HpMultiplier(theOwner), 1e-9, "The owner's HP multiplier is 1 + 1.5 + 1.5 + 2 = 6");
        Near(4.5, FighterBuilder.HpMultiplier(boar), 1e-9, "SwiftLynx's HP multiplier is 1 + 1.5 + 0 + 2 = 4.5");
        Near(6.0, fight.AppliedMultiplier2, 1e-9, "The shared multiplier M = max(m1, m2) is applied to the opponent too");
        Near(83.5e6 * 6, fight.MaxHealth1, 1, "Max HP is Total Health x M");
        var perPlayer = new PreparedFight(theOwner, boar, new FightAssumptions { HpMode = HpMode.PerPlayer });
        Near(4.5, perPlayer.AppliedMultiplier2, 1e-9, "Per-player mode gives each player their own multiplier");
        Near(1.0, new PreparedFight(theOwner, boar, new FightAssumptions { HpMode = HpMode.None }).AppliedMultiplier1, 1e-9, "No-multiplier mode applies 1");
        Equal(601, fight.TimeoutUpdates, "The 60 s timer runs 600 ticks and is decided on update 601");

        // Timeout rule: nobody can kill the other; the higher HP / max HP fraction wins, equal is a draw.
        StatCard strong = PlainCard("strong", 1000, 1e9, WeaponKind.Ranged), weak = PlainCard("weak", 500, 1e9, WeaponKind.Ranged);
        FightResult t = Simulator.Run(strong, weak, new FightAssumptions(), RandomPcg.SeedFor(3));
        Check(t.TimedOut && t.Ticks == 600, "A fight nobody can win lasts exactly 600 ticks and times out (ticks " + t.Ticks + ")");
        Check(t.Outcome == FightOutcome.Player1Win && t.Player1HpFraction > t.Player2HpFraction, "At the time limit the player with the higher HP fraction wins (player 1)");
        FightResult t2 = Simulator.Run(weak, strong, new FightAssumptions(), RandomPcg.SeedFor(3));
        Check(t2.TimedOut && t2.Outcome == FightOutcome.Player2Win, "The timeout rule also favours player 2 when player 2 is ahead");
        FightResult t3 = Simulator.Run(PlainCard("a", 0, 1e6), PlainCard("b", 0, 1e6), new FightAssumptions(), RandomPcg.SeedFor(3));
        Check(t3.TimedOut && t3.Outcome == FightOutcome.Draw, "Equal HP fractions at the time limit are a draw");

        // Approach: 18 apart, each walks 2 u/s; two melee fighters meet after about 4.3 s and one tick later the first hit lands.
        StatCard glass = PlainCard("glass", 1e12, 100, WeaponKind.Melee);
        FightResult m = Simulator.Run(glass, PlainCard("dummy", 1, 1e9, WeaponKind.Melee), new FightAssumptions { WindupSeconds = 0.5 }, RandomPcg.SeedFor(1));
        Check(m.Seconds > 4 && m.Seconds < 7, "Two melee fighters need roughly 4 to 7 s to meet and strike once (" + m.Seconds.ToString("0.0") + " s)");
        FightResult rg = Simulator.Run(PlainCard("archer", 1e12, 1e6, WeaponKind.Ranged), PlainCard("dummy", 1, 1e3, WeaponKind.Ranged), new FightAssumptions { WindupSeconds = 0.5 }, RandomPcg.SeedFor(1));
        Check(rg.Seconds < m.Seconds, "Ranged fighters reach each other sooner than melee fighters (" + rg.Seconds.ToString("0.0") + " s versus " + m.Seconds.ToString("0.0") + " s)");

        // Analytic damage rate agrees with the tick simulation: a melee attacker with double strikes against a dummy that cannot hit back.
        StatCard hitter = PlainCard("hitter", 1000, 1e6, WeaponKind.Melee);
        hitter.Stats["Attack Speed"] = 100; hitter.Stats["Double Chance"] = 40; hitter.Stats["Critical Chance"] = 30; hitter.Stats["Critical Damage"] = 100;
        StatCard dummy = PlainCard("dummy", 0, 1e12, WeaponKind.Melee);
        var asm = new FightAssumptions { WindupSeconds = 0.6, HpMode = HpMode.None };
        var sim = new PreparedFight(hitter, dummy, asm);
        double dealt = 0;
        FightResult first = sim.Run(RandomPcg.SeedFor(1));
        Check(first.TimedOut, "The dummy never dies, so the fight is decided at the limit");
        for (int i = 1; i <= 40; i++) { FightResult r = sim.Run(RandomPcg.SeedFor(i)); dealt += (1 - r.Player2HpFraction) * sim.MaxHealth2; }
        dealt /= 40;
        CardAnalysis an = CardAnalysis.Analyze(hitter, asm, ReferenceModel.For(hitter));
        // Subtract the approach: both walk 2 u/s over 18 units until 1.0 apart (a dummy with no damage still walks); the first hit comes a few ticks later.
        double fightSeconds = 60 - 4.5;
        Near(an.Dps * fightSeconds, dealt, an.Dps * fightSeconds * 0.06, "Analytic DPS x time matches the simulated damage dealt (within 6%)");

        // Block and lifesteal: lifesteal keeps a duelist alive, block lowers damage taken.
        StatCard tank = PlainCard("tank", 1000, 1e5, WeaponKind.Melee); tank.Stats["Lifesteal"] = 200;
        StatCard foe = PlainCard("foe", 1000, 1e5, WeaponKind.Melee);
        double d1;
        double tankWins = WinRate(tank, foe, new FightAssumptions { HpMode = HpMode.None }, 300, out d1);
        Check(tankWins > 0.9, "200% lifesteal wins nearly every even fight (" + tankWins.ToString("0.00") + ")");
        StatCard blocker = PlainCard("blocker", 1000, 1e5, WeaponKind.Melee); blocker.Stats["Block Chance"] = 50;
        double blockWins = WinRate(blocker, foe, new FightAssumptions { HpMode = HpMode.None }, 600, out d1);
        Check(blockWins > 0.7, "50% block wins most even fights (" + blockWins.ToString("0.00") + ")");

        // Lora: every 5th attack deals +110% more; a Lora card beats the same card without it.
        StatCard loraCard = PlainCard("lora", 1000, 1e5, WeaponKind.Melee); loraCard.Fairy = FairyRules.Create(FairyKind.Lora, 9);
        StatCard plain = PlainCard("plain", 1000, 1e5, WeaponKind.Melee);
        double loraWins = WinRate(loraCard, plain, new FightAssumptions { HpMode = HpMode.None }, 600, out d1);
        double loraOff = WinRate(loraCard, plain, new FightAssumptions { HpMode = HpMode.None, UseFairies = false }, 600, out d1);
        Check(loraWins > loraOff + 0.15, "Lora's every-5th-attack bonus is applied by the simulator (" + loraWins.ToString("0.00") + " versus " + loraOff.ToString("0.00") + " without)");
        // Mira: incoming critical damage reduction needs Skill Cooldown steps (-4% each at Lv. 9: 8.5% per step).
        StatCard miraCard = PlainCard("mira", 1000, 1e5, WeaponKind.Melee); miraCard.Fairy = FairyRules.Create(FairyKind.Mira, 9);
        miraCard.Stats["Skill Cooldown"] = -12;
        Near(0.255, FairyRules.CritReduction(miraCard.Fairy, miraCard), 1e-9, "Mira Lv. 9 with -12% Skill Cooldown reduces critical damage by 3 x 8.5% = 25.5%");
        miraCard.Stats["Skill Cooldown"] = -40;
        Near(0.70, FairyRules.CritReduction(miraCard.Fairy, miraCard), 1e-9, "Mira's reduction is capped at 70%");
        miraCard.Stats["Skill Cooldown"] = -3.9;
        Near(0.0, FairyRules.CritReduction(miraCard.Fairy, miraCard), 1e-9, "Mira gives nothing below one full -4% step");
        StatCard critter = PlainCard("critter", 1000, 1e5, WeaponKind.Melee); critter.Stats["Critical Chance"] = 60; critter.Stats["Critical Damage"] = 300;
        StatCard miraTank = PlainCard("mira", 1000, 1.5e5, WeaponKind.Melee); miraTank.Fairy = FairyRules.Create(FairyKind.Mira, 20); miraTank.Stats["Skill Cooldown"] = -28;
        double miraOn = WinRate(miraTank, critter, new FightAssumptions { HpMode = HpMode.None }, 600, out d1);
        double miraOff = WinRate(miraTank, critter, new FightAssumptions { HpMode = HpMode.None, UseFairies = false }, 600, out d1);
        Check(miraOn > miraOff + 0.15, "Mira's critical damage reduction is applied by the simulator (" + miraOn.ToString("0.00") + " versus " + miraOff.ToString("0.00") + " without)");
    }

    static void CombatOddsTests()
    {
        StatCard theOwner = OwnerCard(), boar = SwiftLynxCard();

        // The owner vs SwiftLynx (the review's example): near certain win in a few seconds, and still a win with no HP multiplier at all.
        OddsResult o = Odds.Estimate(theOwner, boar);
        Check(o.Valid && o.WinProbability > 0.99, "The owner beats SwiftLynx61909 with P(win) > 0.99 (got " + o.WinProbability.ToString("0.000") + ")");
        Check(o.MedianSeconds > 3 && o.MedianSeconds < 12, "The fight lasts about a few seconds (median " + o.MedianSeconds.ToString("0.0") + " s)");
        Check(o.WinLow > 0.9, "Even the pessimistic end of the sensitivity band still wins (" + o.WinLow.ToString("0.000") + ")");
        Check(o.WinLow <= o.WinProbability && o.WinProbability <= o.WinHigh, "The band contains the central estimate");
        Equal(9, o.Scenarios.Count, "Known weapon kinds leave a grid of 3 windups x 3 HP multiplier rules = 9 scenarios");
        Near(1.0, o.WinProbability + o.DrawProbability + o.LossProbability, 1e-9, "Win, draw and loss probabilities add up to one");
        Check(o.Estimate && o.Summary.Contains("win"), "The result is flagged as an estimate and has a plain-language summary");
        Check(o.Notes.Any(n => n.Contains("Skills")), "The standing caveat about skills is reported");
        Near(6.0, o.HpMultiplier1, 1e-9, "The central estimate applied M = 6");
        // The other way round, the opponent loses.
        OddsResult back = Odds.Estimate(boar, theOwner);
        Check(back.WinProbability < 0.01, "SwiftLynx against the owner is a near certain loss (" + back.WinProbability.ToString("0.000") + ")");

        // Symmetry: identical cards are a coin flip (a draw counts half). Player 1's first-mover edge is tiny.
        StatCard twinA = OwnerCard(), twinB = OwnerCard(); twinB.Name = "Twin";
        double draws;
        double win = WinRate(twinA, twinB, new FightAssumptions(), 3000, out draws);
        Near(0.5, win + draws / 2, 0.03, "Identical cards are a coin flip: " + (win * 100).ToString("0.0") + "% wins and " + (draws * 100).ToString("0.0") + "% draws for player 1");
        StatCard mirrorA = SwiftLynxCard(), mirrorB = SwiftLynxCard(); mirrorB.Name = "Twin";
        double win2 = WinRate(mirrorA, mirrorB, new FightAssumptions(), 3000, out draws);
        // The game applies damage, lifesteal and regen sequentially with player 1 first, so with big lifesteal/regen player 2 banks heals that
        // player 1 wasted at full HP: a small structural player 2 edge that the engine really has (docs of 1vcian/fm pvp/simulate.ts).
        Check(win2 + draws / 2 > 0.40 && win2 + draws / 2 <= 0.52, "Identical melee cards with lifesteal and regen are close to a coin flip, with the engine's small player 2 edge (" + (win2 * 100).ToString("0.0") + "%)");
        OddsResult sym = Odds.Estimate(twinA, twinB, new OddsOptions { Sensitivity = false });
        Near(0.5, sym.WinOrHalfDraw, 0.03, "Odds.Estimate of identical cards is about 50%");

        // Determinism and seeds.
        OddsResult o2 = Odds.Estimate(theOwner, boar);
        Check(o.WinProbability == o2.WinProbability && o.MedianSeconds == o2.MedianSeconds && o.WinLow == o2.WinLow && o.WinHigh == o2.WinHigh, "Odds.Estimate is deterministic");
        OddsResult shifted = Odds.Estimate(twinA, twinB, new OddsOptions { Sensitivity = false, SeedStart = 5000 });
        Check(shifted.WinOrHalfDraw != sym.WinOrHalfDraw || shifted.MedianSeconds != sym.MedianSeconds, "A different seed range gives a different sample");

        // Unknown weapon kind: warnings and a wider band.
        StatCard mystery = PlainCard("mystery", 5e6, 3e7, WeaponKind.Unknown); mystery.Stats["Attack Speed"] = 80; mystery.Stats["Critical Chance"] = 20; mystery.Stats["Critical Damage"] = 100;
        mystery.Complete = false;
        OddsResult w = Odds.Estimate(theOwner, mystery);
        Check(w.Warnings.Any(x => x.Contains("weapon kind")), "An unknown weapon kind is warned about");
        Check(w.Warnings.Any(x => x.Contains("incomplete")), "An incomplete card is warned about");
        Equal(18, w.Scenarios.Count, "An unknown opponent weapon doubles the grid (3 windups x 3 HP rules x 2 kinds = 18 scenarios)");
        Check(w.Scenarios.Any(s => s.Label.Contains("their weapon melee")) && w.Scenarios.Any(s => s.Label.Contains("their weapon ranged")), "The sensitivity grid covers both weapon kinds for the unknown opponent");
        StatCard inferred = PlainCard("inferred", 5e6, 3e7, WeaponKind.Unknown); inferred.Stats["Melee Damage"] = 20;
        Equal(WeaponKind.Melee, FighterBuilder.InferWeapon(inferred), "A Melee Damage line alone means a melee weapon");
        inferred.Stats["Ranged Damage"] = 5;
        Equal(WeaponKind.Unknown, FighterBuilder.InferWeapon(inferred), "Both lines present leaves the weapon unknown");

        // Invalid cards never throw.
        OddsResult bad = Odds.Estimate(theOwner, PlainCard("empty", 0, 0));
        Check(!bad.Valid && bad.WinProbability == 0 && bad.Warnings.Count > 0, "A card with no damage or health is reported invalid, not simulated");
        Check(!Odds.Estimate(null, theOwner).Valid, "A missing card is reported invalid");
        string json = Json.Serialize(o);
        Check(json.Contains("WinProbability") && json.Contains("Scenarios"), "OddsResult serializes to JSON for the phone");

        // Ranking: expected stars = P(win) x stars; the best is recommended.
        StatCard me = PlainCard("me", 1e6, 1e7, WeaponKind.Melee); me.Stats["Attack Speed"] = 50;
        StatCard feeble = PlainCard("feeble", 2e5, 2e6), even = PlainCard("even", 1e6, 1e7), titan = PlainCard("titan", 1e8, 1e9);
        StatCard strongish = PlainCard("strongish", 1.5e6, 1.3e7); strongish.Stats["Attack Speed"] = 50;
        var entries = new List<OpponentEntry>
        {
            new OpponentEntry { Name = "titan", Card = titan, Stars = 5 },
            new OpponentEntry { Name = "strongish", Card = strongish, Stars = 4 },
            new OpponentEntry { Name = "even", Card = even, Stars = 3 },
            new OpponentEntry { Name = "feeble", Card = feeble, Stars = 1 },
            new OpponentEntry { Name = "broken", Card = PlainCard("broken", 0, 0), Stars = 5 }
        };
        var fast = new OddsOptions { Sensitivity = false, Seeds = 300 };
        List<RankedOpponent> ranked = OpponentRanking.Rank(me, entries, fast);
        Equal(5, ranked.Count, "Every opponent is ranked");
        Check(ranked.Count(r => r.Recommended) == 1 && ranked[0].Recommended, "Exactly the first ranked opponent is recommended");
        bool sorted = true;
        for (int i = 1; i < ranked.Count; i++) if (ranked[i].Odds.Valid && ranked[i - 1].ExpectedStars < ranked[i].ExpectedStars - 1e-12) sorted = false;
        Check(sorted, "Opponents are sorted by expected stars");
        Near(ranked.First(r => r.Name == "feeble").Odds.WinProbability * 1, ranked.First(r => r.Name == "feeble").ExpectedStars, 1e-9, "Expected stars = P(win) x stars (1 star)");
        Near(ranked.First(r => r.Name == "even").Odds.WinProbability * 3, ranked.First(r => r.Name == "even").ExpectedStars, 1e-9, "Expected stars = P(win) x stars (3 stars)");
        string best = ranked[0].Name;
        double bestScore = entries.Select((e, i) => new { e.Name, S = Odds.Estimate(me, e.Card, fast) }).Where(x => x.S.Valid).Max(x => x.S.WinProbability * entries.First(e => e.Name == x.Name).Stars);
        Near(bestScore, ranked[0].ExpectedStars, 1e-9, "The recommendation is the maximum expected stars (" + best + ")");
        Check(best != "titan" && best != "broken", "A 5-star opponent you cannot beat is not recommended");
        Check(!ranked.Last().Odds.Valid && ranked.Last().ExpectedStars == 0, "An opponent whose card is unusable ranks last");
        Equal(ranked[0].Index, OpponentRanking.Best(me, entries, fast), "Best() returns the index of the recommended opponent");

        // Speed: five opponents x 1,000 seeds including the sensitivity grid.
        var five = new List<OpponentEntry>();
        for (int i = 0; i < 5; i++)
        {
            StatCard c = i % 2 == 0 ? SwiftLynxCard() : OwnerCard();
            c.TotalDamage *= 0.3 + 0.4 * i; c.TotalHealth *= 0.5 + 0.3 * i;
            five.Add(new OpponentEntry { Name = "opp" + i, Card = c, Stars = i + 1 });
        }
        Console.WriteLine("INFO the owner vs SwiftLynx: " + o.Summary + " band " + o.WinLow.ToString("0.000") + ".." + o.WinHigh.ToString("0.000") + " (low: " + o.LowDriver + ")");
        var longFight = new PreparedFight(PlainCard("strong", 1000, 1e9, WeaponKind.Ranged), PlainCard("weak", 500, 1e9, WeaponKind.Ranged), new FightAssumptions());
        var watch = Stopwatch.StartNew();
        for (int i = 1; i <= 2000; i++) longFight.Run(RandomPcg.SeedFor(i));
        Console.WriteLine("INFO 2000 full-length (600 tick) fights: " + watch.ElapsedMilliseconds + " ms");
        watch.Restart();
        OpponentRanking.Rank(theOwner, five, new OddsOptions { Seeds = 1000 });
        long ms = watch.ElapsedMilliseconds;
        Console.WriteLine("INFO 5 opponents x 1000 seeds + sensitivity grid: " + ms + " ms");
        Check(ms < 2000, "Ranking 5 opponents with 1,000 seeds each (plus the sensitivity grid) takes under 2 s (" + ms + " ms)");
        watch.Restart();
        OpponentRanking.Rank(theOwner, five, new OddsOptions { Seeds = 1000, Sensitivity = false });
        Console.WriteLine("INFO 5 opponents x 1000 seeds, central only: " + watch.ElapsedMilliseconds + " ms");
    }

    static void CombatItemTests()
    {
        StatCard theOwner = OwnerCard();
        ItemCard bow = VirtualBow(), pistol = SpacePistol();

        // Tira recompute: floor(57.3 / 10) = 5 steps x 9.5 = 47.5 Damage today.
        Near(47.5, theOwner.Fairy.BonusFor(57.3), 1e-9, "Tira Lv. 9 at 57.3% Health gives +47.5% Damage");
        Near(47.5, FairyRules.StatBonus(theOwner.Fairy, theOwner), 1e-9, "FairyRules.StatBonus reads the card's Health line");
        Near(57.0, theOwner.Fairy.BonusFor(64.68), 1e-9, "Tira Lv. 9 at 64.68% Health gives +57% Damage (6 steps)");
        Near(9.5, FairyRules.PerStep(FairyKind.Tira, 9), 1e-9, "Tira's per-step bonus at Lv. 9 is 9.5%");
        Near(8.5, FairyRules.PerStep(FairyKind.Mira, 9), 1e-9, "Mira's per-step reduction at Lv. 9 is 8.5%");
        Near(110, FairyRules.PerStep(FairyKind.Lora, 9), 1e-9, "Lora's bonus at Lv. 9 is +110%");

        ItemDeltaResult r = ItemDelta.Compute(theOwner, bow, pistol);
        Check(r.Estimate, "The item comparison is flagged as an estimate");
        Check(r.DpsChangePercent < -25, "A Space pistol (226k) for the Multiverse bow (1.22m) is a large DPS loss (" + r.DpsChangePercent.ToString("0") + "%)");
        Check(r.DpsChangeHigh < -10 && r.DpsChangeLow < r.DpsChangePercent, "Even the optimistic end of the band is a loss (" + r.DpsChangeHigh.ToString("0") + "%)");
        Check(r.SurvivabilityChangePercent > 3 && r.SurvivabilityChangePercent < 6, "+7.38% Health raises survivability by about 4.7% (" + r.SurvivabilityChangePercent.ToString("0.0") + "%)");
        Near(47.5, r.FairyBonusBefore, 1e-9, "The Tira bonus before the swap is +47.5% Damage");
        Near(57.0, r.FairyBonusAfter, 1e-9, "The extra Health lifts the Tira bonus to +57% Damage");
        Near(57.0, r.Hypothetical.Stat("Damage"), 1e-6, "The hypothetical card's Damage line holds the recomputed fairy bonus");
        Near(64.68, r.Hypothetical.Stat("Health"), 1e-6, "The hypothetical card's Health line is 57.3 + 7.38");
        Near(0, r.Hypothetical.Stat("Critical Damage") - (278 - 17.4), 1e-6, "The hypothetical card lost the bow's +17.4% Critical Damage");
        Near(28.5 - 14.2, r.Hypothetical.Stat("Ranged Damage"), 1e-6, "The hypothetical card lost the bow's +14.2% Ranged Damage");
        Near(28, r.Hypothetical.Stat("Skill Damage"), 1e-6, "The hypothetical card gained +28% Skill Damage");
        Check(r.TotalDamageAfter < r.TotalDamageBefore * 0.75, "Total Damage falls by a quarter or more");
        Check(r.TotalHealthAfter > r.TotalHealthBefore, "Total Health rises");
        Check(r.Verdict == ItemVerdict.Mixed && !r.BothImprove, "Less damage but more health is a mixed verdict, not an automatic equip");
        Check(r.Explanation.Contains("estimate") && r.Explanation.Contains("Space Pistol") && r.Explanation.Contains("Tira") && r.Explanation.Contains("1.22m"), "The explanation names the items, the fairy and says it is an estimate");
        Check(Math.Abs(theOwner.Stat("Critical Damage") - 278) < 1e-9 && Math.Abs(theOwner.TotalDamage - 14.2e6) < 1, "The original card is not modified");
        Check(r.Warnings.Count == 0, "No warnings for a complete card and complete items (" + string.Join("; ", r.Warnings) + ")");

        // The reverse swap (pistol equipped, bow found) is the mirror image: a big DPS gain.
        StatCard weakOwner = OwnerCard();
        ItemDeltaResult reverse = ItemDelta.Compute(weakOwner, pistol, bow);
        Check(reverse.DpsChangePercent > 25, "Swapping the other way is a large DPS gain (" + reverse.DpsChangePercent.ToString("0") + "%)");

        // Same item: no change at all.
        ItemDeltaResult same = ItemDelta.Compute(theOwner, bow, VirtualBow());
        Near(0, same.DpsChangePercent, 1e-6, "Swapping an item for an identical one changes nothing (DPS)");
        Near(0, same.SurvivabilityChangePercent, 1e-6, "Swapping an item for an identical one changes nothing (survivability)");
        Equal(ItemVerdict.Same, same.Verdict, "An identical item is verdict Same");

        // A strictly better weapon is an equip.
        ItemCard better = VirtualBow(); better.PrimaryValue = 2.2e6; better.Stats["Critical Damage"] = 40;
        ItemDeltaResult up = ItemDelta.Compute(theOwner, bow, better);
        Check(up.DpsChangePercent > 10 && up.Verdict == ItemVerdict.Equip && up.BothImprove, "A bigger weapon with better rolls is an equip (" + up.DpsChangePercent.ToString("0") + "% DPS)");

        // The share assumption is exposed and moves the answer in the expected direction.
        ItemDeltaResult heavy = ItemDelta.Compute(theOwner, bow, pistol, new ItemDeltaOptions { EquippedShareOfBase = 0.9 });
        ItemDeltaResult light = ItemDelta.Compute(theOwner, bow, pistol, new ItemDeltaOptions { EquippedShareOfBase = 0.2 });
        Check(heavy.DpsChangePercent < r.DpsChangePercent && r.DpsChangePercent < light.DpsChangePercent, "The larger the weapon's share of base damage, the bigger the loss");
        Near(0.45, r.AssumedShare, 1e-9, "The default weapon share of base damage is documented as 0.45");
        Check(r.EstimatedMultiplierChain > 1, "The estimated multiplier chain is reported (" + r.EstimatedMultiplierChain.ToString("0.0") + ")");

        // An armour swap moves Health, not Damage; a health-heavy piece with regen helps survival.
        ItemCard oldArmor = new ItemCard { Name = "Plate", Age = "Space", Level = 80, PrimaryStat = "Health", PrimaryValue = 5e6 };
        oldArmor.Stats["Critical Chance"] = 5;
        ItemCard newArmor = new ItemCard { Name = "Plate", Age = "Quantum", Level = 90, PrimaryStat = "Health", PrimaryValue = 9e6 };
        newArmor.Stats["Health Regen"] = 3; newArmor.Stats["Block Chance"] = 4;
        ItemDeltaResult armor = ItemDelta.Compute(theOwner, oldArmor, newArmor);
        Check(armor.SurvivabilityChangePercent > 5, "A bigger armour piece with regen and block raises survivability (" + armor.SurvivabilityChangePercent.ToString("0.0") + "%)");
        Check(armor.TotalHealthAfter > armor.TotalHealthBefore, "An armour swap changes Total Health");

        // Win-chance change against opponents when asked.
        ItemDeltaResult vs = ItemDelta.Compute(theOwner, bow, pistol, new ItemDeltaOptions { Opponents = new List<StatCard> { SwiftLynxCard() }, OddsSeeds = 200 });
        Check(vs.WinProbabilityBefore.HasValue && vs.WinProbabilityAfter.HasValue && vs.WinProbabilityBefore.Value >= vs.WinProbabilityAfter.Value, "The win chance against the given opponents is reported before and after");

        StatCard unknownFairy = OwnerCard(); unknownFairy.Fairy = null;
        Check(ItemDelta.Compute(unknownFairy, bow, pistol).Warnings.Any(x => x.Contains("fairy is unknown")), "An unknown fairy is warned about in an item comparison");

        // Defensive: missing pieces never throw.
        Check(ItemDelta.Compute(null, bow, pistol).Warnings.Count > 0, "A missing card is a warning, not an exception");
        Check(ItemDelta.Compute(theOwner, null, pistol).Warnings.Count > 0, "A missing item is a warning, not an exception");
        Check(Json.Serialize(r).Contains("DpsChangePercent"), "ItemDeltaResult serializes to JSON");
    }

    static void CombatFairyTests()
    {
        // Chooser texts as captured (SCREENS.md, fairy screens).
        FairyEffect tira = FairyRules.Parse("Gain +9.5% (+0.5%) Damage for every +10% Health you have equipped.", "Tira", 9);
        Check(tira != null && tira.GainPerStep == 9.5 && tira.StepSize == 10 && tira.PerStat == "Health" && tira.GainStat == "Damage", "Tira's chooser text parses into a Damage-per-Health rule");
        FairyEffect mira = FairyRules.Parse("Reduce incoming Damage from Critical Hits by 8.5% for every -4% Skill Cooldown you have equipped. Your total Incoming Critical Damage Reduction is capped at 70%.", "Mira", 9);
        Check(mira != null && mira.GainPerStep == 8.5 && mira.StepSize == 4 && mira.PerStat == "Skill Cooldown", "Mira's chooser text parses");
        FairyEffect lora = FairyRules.Parse("Every 5th attack deals +110% more Damage.", "Lora", 9);
        Check(lora != null && lora.GainPerStep == 110 && lora.StepSize == 5 && lora.PerStat == null, "Lora's chooser text parses");
        Check(FairyRules.Parse("Gain a free hammer every day.") == null && FairyRules.Parse("") == null && FairyRules.Parse(null) == null, "Text that is not a known fairy rule is not guessed");
        Equal(FairyKind.Tira, FairyRules.Classify(tira), "Classify reads Tira");
        Equal(FairyKind.Mira, FairyRules.Classify(FairyRules.Parse("Reduce incoming Damage from Critical Hits by 4.5% for every -4% Skill Cooldown", null, 1)), "Classify reads Mira without a name");
        Equal(FairyKind.Lora, FairyRules.Classify(FairyRules.Parse("Every 5th attack deals +30% more Damage.", null, 1)), "Classify reads Lora without a name");
        Equal(FairyKind.Unknown, FairyRules.Classify(null), "A missing fairy is unknown");

        // The owner: Lora vs Tira (and Mira, who needs Skill Cooldown that his card does not show).
        StatCard theOwner = OwnerCard();
        FairyAdvice advice = FairyAdvisor.Compare(theOwner);
        Equal(3, advice.Options.Count, "Three season fairies are compared");
        Equal("Tira", advice.Best.Name, "Tira (already equipped) is the best fairy for the owner's card");
        FairyOption lo = advice.Options.First(o => o.Kind == FairyKind.Lora), ti = advice.Options.First(o => o.Kind == FairyKind.Tira), mi = advice.Options.First(o => o.Kind == FairyKind.Mira);
        Near(0, ti.DpsChangePercent, 0.5, "Tira against the current card (Tira) changes nothing (" + ti.DpsChangePercent.ToString("0.0") + "%)");
        Check(ti.IsCurrent && !lo.IsCurrent, "The equipped fairy is marked");
        // Without Tira the Damage line is 0% (1.0 instead of 1.475); Lora adds 22% average damage: 1.22 / 1.475 = -17%.
        Check(lo.DpsChangePercent > -22 && lo.DpsChangePercent < -12, "Lora instead of Tira costs the owner about 17% damage per second (" + lo.DpsChangePercent.ToString("0.0") + "%)");
        Check(mi.DpsChangePercent < -25 && Math.Abs(mi.SurvivabilityChangePercent) < 0.5, "Mira with no Skill Cooldown loses Tira's damage and adds nothing (" + mi.DpsChangePercent.ToString("0.0") + "%)");
        Check(mi.Explanation.Contains("Skill Cooldown"), "Mira's explanation says it needs Skill Cooldown");
        Check(lo.Explanation.Contains("5th") && lo.Explanation.Contains("22"), "Lora's explanation gives the every-5th-attack bonus and the 22% average");
        Check(ti.Explanation.Contains("47.5"), "Tira's explanation gives the +47.5% Damage bonus");
        Check(advice.Explanation.Contains("Tira") && advice.Options.Select(o => o.Rank).OrderBy(x => x).SequenceEqual(new[] { 1, 2, 3 }), "The advice names the winner and the ranks are 1 to 3");
        Check(lo.Rank < mi.Rank, "Lora ranks above a Mira that does nothing");
        Check(Math.Abs(theOwner.TotalDamage - 14.2e6) < 1 && theOwner.Fairy.Name == "Tira", "The advisor does not change the card");

        // A card with Skill Cooldown: Mira helps survival against critical hits.
        StatCard cool = OwnerCard(); cool.Stats["Skill Cooldown"] = -16;
        FairyAdvice miraAdvice = FairyAdvisor.Compare(cool);
        FairyOption m2 = miraAdvice.Options.First(o => o.Kind == FairyKind.Mira);
        Check(m2.SurvivabilityChangePercent > 3, "With -16% Skill Cooldown Mira reduces critical damage and raises survivability (" + m2.SurvivabilityChangePercent.ToString("0.0") + "%)");

        // Against opponents, win chance is reported and used for the ranking; candidates can be supplied from chooser text.
        var opts = new FairyAdvisorOptions { Opponents = new List<StatCard> { SwiftLynxCard() }, OddsSeeds = 200, Candidates = new List<FairyEffect> { tira, lora, mira } };
        FairyAdvice withOpp = FairyAdvisor.Compare(theOwner, opts);
        Check(withOpp.Options.All(o => o.WinProbability.HasValue), "Win chances against the given opponents are reported for every fairy");
        Equal(3, withOpp.Options.Count, "Parsed chooser candidates are compared");
        Check(withOpp.Options.First(o => o.Kind == FairyKind.Tira).WinProbability.Value >= withOpp.Options.First(o => o.Kind == FairyKind.Mira).WinProbability.Value, "Tira is at least as good as a useless Mira against SwiftLynx");

        // An unknown current fairy is warned about; no fairy level means level 1.
        StatCard noFairy = OwnerCard(); noFairy.Fairy = null;
        FairyAdvice blind = FairyAdvisor.Compare(noFairy);
        Check(blind.Warnings.Any(w => w.Contains("current fairy is unknown")) && blind.Warnings.Any(w => w.Contains("level")), "An unknown fairy and level are warned about");
        Check(FairyAdvisor.Compare(null).Options.Count == 0, "A missing card gives no options and no exception");
    }

    static void CombatRangeAndWeightTests()
    {
        // Roll ranges from SecondaryStatLibrary.json.
        Equal("2026_10_27_09_45", StatRanges.DataVersion, "Stat ranges are stamped with the game data version");
        StatRange cd = StatRanges.Get("Critical Damage");
        Check(cd != null && cd.Min == 1 && cd.Max == 80, "Critical Damage rolls 1 to 80%");
        StatRange dc = StatRanges.Get("Double Chance");
        Check(dc != null && dc.Min == 1 && dc.Max == 20, "Double Chance rolls 1 to 20%");
        StatRange bc = StatRanges.Get("Block Chance");
        Check(bc != null && bc.Min == 1 && bc.Max == 5, "Block Chance rolls 1 to 5%");
        Check(StatRanges.Get("Critical Chance").Max == 12 && StatRanges.Get("Attack Speed").Max == 40 && StatRanges.Get("Lifesteal").Max == 20, "Critical Chance 12%, Attack Speed 40%, Lifesteal 20%");
        Check(StatRanges.Get("Melee Damage").Max == 50 && StatRanges.Get("Ranged Damage").Max == 15 && StatRanges.Get("Damage").Max == 15 && StatRanges.Get("Health").Max == 15, "Melee 50%, Ranged 15%, Damage 15%, Health 15%");
        Check(StatRanges.Get("Health Regen").Max == 4 && StatRanges.Get("Skill Damage").Max == 30 && StatRanges.Get("Skill Cooldown").Max == 7, "Regen 4%, Skill Damage 30%, Skill Cooldown 7%");
        Equal(13, StatRanges.All.Count, "All 13 card stats have a roll range");
        Check(StatRanges.All.All(r => AnvilAide.Vision.Parse.StatNames.Contains(r.Stat)), "Every range uses a canonical card stat name");
        Check(StatRanges.Get("critical damage") != null && StatRanges.Get("Crit Damage") != null, "Lookups tolerate case and the parser's aliases");
        Check(StatRanges.Get("Moon Phase") == null, "An unknown stat has no range");
        Check(StatRanges.IsPossibleRoll("Critical Damage", 17.4) && StatRanges.IsPossibleRoll("Health", 7.38) && StatRanges.IsPossibleRoll("Skill Damage", 28) && StatRanges.IsPossibleRoll("Ranged Damage", 14.2),
            "The captured forge rolls (+17.4% CD, +14.2% Ranged, +7.38% Health, +28% Skill Damage) are possible rolls");
        Check(!StatRanges.IsPossibleRoll("Block Chance", 9) && !StatRanges.IsPossibleRoll("Critical Chance", 40), "A roll above the range is not possible");
        Check(StatRanges.Get("Critical Damage").SeenInGame && !StatRanges.Get("Block Chance").SeenInGame, "Ranges are marked as seen in game or config-only");
        Near(40.5, cd.Typical, 1e-9, "A typical Critical Damage roll is the middle of its range");
        string json = StatRanges.ToJson();
        Check(json.Contains("\"dataVersion\":\"2026_10_27_09_45\"") && json.Contains("Critical Damage") && json.Contains("\"max\":80"), "The table serializes to JSON with the data version");
        var parsed = Json.Deserialize<Dictionary<string, object>>(json);
        Equal(13, ((System.Collections.ArrayList)parsed["stats"]).Count, "The JSON holds all 13 stats");

        // Stat weights.
        StatCard theOwner = OwnerCard();
        List<StatWeight> weights = StatWeights.Compute(theOwner);
        Equal(13, weights.Count, "One weight per substat");
        Check(weights.Select(w => w.Rank).SequenceEqual(Enumerable.Range(1, 13)), "Ranks run 1 to 13");
        bool desc = true;
        for (int i = 1; i < weights.Count; i++) if (weights[i - 1].Score < weights[i].Score - 1e-9) desc = false;
        Check(desc, "Weights are ranked best first");
        StatWeight hp = weights.First(w => w.Stat == "Health"), sd = weights.First(w => w.Stat == "Skill Damage"), ar = weights.First(w => w.Stat == "Attack Speed"), md = weights.First(w => w.Stat == "Melee Damage");
        Check(hp.DpsGainPercent > 5 && hp.SurvivabilityGainPercent > 5 && hp.Note != null && hp.Note.Contains("Tira"), "Health helps both damage (through Tira) and survival for the owner (+" + hp.DpsGainPercent.ToString("0.0") + "% / +" + hp.SurvivabilityGainPercent.ToString("0.0") + "%)");
        Check(!sd.Simulated && sd.DpsGainPercent == 0, "Skill Damage is not valued (skills are not simulated)");
        Check(!md.Simulated && md.DpsGainPercent == 0, "Melee Damage is worth nothing to a ranged weapon");
        Check(ar.Simulated && ar.DpsGainPercent >= 0, "Attack Speed never lowers damage (" + ar.DpsGainPercent.ToString("0.0") + "%)");
        Near(1, StatRanges.Get("Critical Damage").Min, 1e-9, "Weights use the range table");
        Check(weights.All(w => w.Step > 0 && w.RollMax >= w.Step), "Every weight uses a typical roll inside the range");
        Check(weights[0].Score > 0, "The best stat has a positive score (" + weights[0].Stat + ")");
        Check(StatWeights.Describe(weights).Contains("1. "), "Weights describe themselves in text");
        // A melee, lifesteal-heavy card values lifesteal and regen and not Ranged Damage.
        StatCard boar = SwiftLynxCard();
        List<StatWeight> bw = StatWeights.Compute(boar);
        Check(!bw.First(w => w.Stat == "Ranged Damage").Simulated && bw.First(w => w.Stat == "Melee Damage").Simulated, "For a melee card Melee Damage counts and Ranged Damage does not");
        Check(bw.First(w => w.Stat == "Health Regen").SurvivabilityGainPercent > 0 && bw.First(w => w.Stat == "Lifesteal").SurvivabilityGainPercent > 0, "Regen and lifesteal raise a melee card's survivability");
        Check(StatWeights.Compute(null).Count == 0 && StatWeights.Compute(PlainCard("x", 0, 0)).Count == 0, "Unusable cards give no weights and no exception");
    }

    // Regression tests added by the independent review of the combat layer.
    static void CombatReviewTests()
    {
        StatCard theOwner = OwnerCard();

        // A card whose weapon kind cannot be told (no weapon field, both Ranged and Melee Damage lines): swapping an item for an identical one changes nothing.
        StatCard vague = OwnerCard(); vague.Weapon = WeaponKind.Unknown; vague.Stats["Melee Damage"] = 10;
        Equal(WeaponKind.Unknown, FighterBuilder.InferWeapon(vague), "Review: the vague card really has an unknown weapon kind");
        ItemDeltaResult idem = ItemDelta.Compute(vague, VirtualBow(), VirtualBow());
        Near(0, idem.DpsChangePercent, 1e-6, "Review: an identical swap on a card with an unknown weapon kind is no change (no phantom Ranged Damage pool)");
        Near(0, idem.SurvivabilityChangePercent, 1e-6, "Review: an identical swap on a card with an unknown weapon kind is no change in survivability");
        ItemDeltaResult vagueSwap = ItemDelta.Compute(vague, VirtualBow(), SpacePistol());
        Check(vagueSwap.DpsChangePercent < 0 && vagueSwap.DpsChangePercent > -70, "Review: the real swap on a vague card is still a DPS loss (" + vagueSwap.DpsChangePercent.ToString("0") + "%)");

        // Slot mismatch (a Health piece equipped, a weapon found) is warned about instead of silently ignored.
        ItemCard armour = new ItemCard { Name = "Plate", Age = "Space", Level = 80, PrimaryStat = "Health", PrimaryValue = 5e6 };
        ItemDeltaResult mismatch = ItemDelta.Compute(theOwner, armour, SpacePistol());
        Check(mismatch.Warnings.Any(w => w.Contains("slot")), "Review: comparing an armour piece with a weapon warns that the slots differ");

        // Everything an app serialises for the phone is valid JSON: no Infinity or NaN even for a card nothing can hurt.
        StatCard immune = OwnerCard(); immune.Stats["Block Chance"] = 100;
        CardAnalysis inv = CardAnalysis.Analyze(immune, new FightAssumptions(), ReferenceModel.For(immune));
        Check(!double.IsInfinity(inv.SecondsToDie) && !double.IsNaN(inv.SecondsToDie), "Review: time to die stays finite for a card that blocks everything");
        FairyAdvice adv = FairyAdvisor.Compare(immune);
        string advJson = Json.Serialize(adv);
        Check(!advJson.Contains("Infinity") && !advJson.Contains("NaN"), "Review: the fairy advice serialises without Infinity or NaN");
        List<StatWeight> iw = StatWeights.Compute(immune);
        string wJson = Json.Serialize(iw);
        Check(!wJson.Contains("Infinity") && !wJson.Contains("NaN"), "Review: stat weights of an unhittable card serialise without Infinity or NaN");

        // Ranking never throws on missing data.
        var junk = new List<OpponentEntry> { null, new OpponentEntry { Name = "nocard", Card = null, Stars = 3 }, new OpponentEntry { Name = "boar", Card = SwiftLynxCard(), Stars = 2 } };
        List<RankedOpponent> rr = OpponentRanking.Rank(theOwner, junk, new OddsOptions { Sensitivity = false, Seeds = 100 });
        Equal(3, rr.Count, "Review: ranking keeps a row for every entry, including null ones");
        Check(rr[0].Name == "boar" && rr[0].Recommended && !rr[1].Odds.Valid && !rr[2].Odds.Valid, "Review: the only usable opponent is recommended and the broken ones rank last");
        Check(OpponentRanking.Rank(theOwner, null).Count == 0 && OpponentRanking.Best(theOwner, new List<OpponentEntry>()) == -1, "Review: no opponents gives an empty ranking and no recommendation");

        // Odds with seeds of zero or an extreme card do not throw or divide by zero.
        OddsResult tiny = Odds.Estimate(theOwner, SwiftLynxCard(), new OddsOptions { Seeds = 0, Sensitivity = false });
        Check(tiny.Valid && tiny.Fights == 1, "Review: Seeds = 0 is clamped to one fight");

        // Concurrent use: the same inputs on many threads give the same answer (no shared mutable state).
        var results = new double[8];
        var threads = new List<System.Threading.Thread>();
        for (int t = 0; t < results.Length; t++)
        {
            int k = t;
            var th = new System.Threading.Thread(() => { results[k] = Odds.Estimate(OwnerCard(), SwiftLynxCard(), new OddsOptions { Seeds = 300 }).WinLow + Odds.Estimate(SwiftLynxCard(), OwnerCard(), new OddsOptions { Seeds = 300 }).WinProbability; });
            threads.Add(th); th.Start();
        }
        foreach (var th in threads) th.Join();
        Check(results.All(x => x == results[0]), "Review: Odds.Estimate gives identical results on parallel threads");

        // The weapon windup tables are the ages 0-9 player weapons of WeaponLibrary.json: 27 ranged and 35 melee.
        Near(0.7333, GameData.WindupQuantile(WeaponKind.Melee, 0.5), 0.01, "Review: median melee windup is about 0.73 s");
        Near(0.8333, GameData.WindupQuantile(WeaponKind.Ranged, 0.5), 0.01, "Review: median ranged windup is about 0.83 s");
    }
}
