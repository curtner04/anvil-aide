using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Tasks;

// The war clutch (the owner, 2026-12-02: "check the war tab, see how many points we're losing by (if we're losing, that is) and determine if me
// summoning/merging mounts/pets/skill would get us over the hump, and if so, do it all in the last few minutes of the war"). The arithmetic and the
// timing; nothing here touches the emulator.
public static partial class Tests
{
    [TestGroup("WarClutchPlan")]
    static void WarClutchPlanTests()
    {
        // ---- the options
        var fresh = new AutomationSettings(); fresh.Normalize();
        Check(!fresh.WarClutch.Enabled && fresh.WarClutch.MinutesBefore == 10 && fresh.WarClutch.MarginPercent == 10, "WarClutchOptions: off by default, 10 minutes before the end, 10% margin");
        Check(fresh.Mounts.WarClutchSummon && fresh.Mounts.WarClutchMerge && fresh.Pets.WarClutchMerge && fresh.WarClutch.SkillSummon && fresh.WarClutch.SkillUpgrade,
            "WarClutchOptions: each category's clutch choice is on, so the one switch turns the clutch on");
        var odd = new WarClutchOptions { MinutesBefore = 0, MarginPercent = double.NaN, KeepSkillTickets = -5 };
        odd.Normalize();
        Check(odd.MinutesBefore == 3 && odd.MarginPercent == 10 && odd.KeepSkillTickets == 0, "WarClutchOptions: out-of-range values are repaired");
        var old = Json.Deserialize<AutomationSettings>("{\"Mounts\":{\"AutoLock\":true}}");
        old.Normalize();
        Check(old.WarClutch != null && !old.WarClutch.Enabled && old.Mounts.WarClutchMerge && old.Mounts.AutoLock, "WarClutchOptions: a settings file from before 0.6.8 loads with the clutch off");

        // ---- which objectives are quick actions
        Check(ClutchKinds.Of("Summon Mount") == ClutchKinds.MountSummon && ClutchKinds.Of("Summon Mythic Mount") == ClutchKinds.MountSummon, "ClutchKinds: Summon (rarity) Mount");
        Check(ClutchKinds.Of("Merge Mount") == ClutchKinds.MountMerge && ClutchKinds.Of("Merge Common Mount") == ClutchKinds.MountMerge, "ClutchKinds: Merge (rarity) Mount");
        Check(ClutchKinds.Of("Merge PetlEgg") == ClutchKinds.PetMerge && ClutchKinds.Of("Merge Epic Pet") == ClutchKinds.PetMerge, "ClutchKinds: Merge Pet, as read live ('Merge PetlEgg')");
        Check(ClutchKinds.Of("Summon Skill") == ClutchKinds.SkillSummon && ClutchKinds.Of("Upgrade Skill") == ClutchKinds.SkillUpgrade, "ClutchKinds: Summon Skill, Upgrade Skill");
        Check(new[] { "Hatch Mythic Egg", "Finish Tech Tree V Upgrade", "Forge Divine Equipment", "Use Ghost Town Dungeon Key", "Spend 1 Gem on Forge", "Spend 1,000 Coins on Forge", "Win the all-out Brawl", "" }
            .All(n => ClutchKinds.Of(n) == null), "ClutchKinds: eggs, research, forging, keys, gems, coins and the brawl are not quick actions");

        // ---- what the day offers
        Func<string, long, ClanWarAction> row = (n, p) => new ClanWarAction { Name = n, Points = p, Gem = ClanWarAction.IsGemAction(n) };
        var day2 = new List<ClanWarAction> { row("Spend 1,000 Coins on Forge", 27), row("Spend 1 Gem on Forge", 50), row("Finish Tech Tree V Upgrade", 90700), row("Summon Mount", 600), row("Merge Mount", 600) };
        var all = new[] { ClutchKinds.MountSummon, ClutchKinds.MountMerge, ClutchKinds.PetMerge, ClutchKinds.SkillSummon, ClutchKinds.SkillUpgrade };
        Dictionary<string, long> offered = WarClutchPlan.Offered(day2, all);
        Check(offered.Count == 2 && offered[ClutchKinds.MountSummon] == 600 && offered[ClutchKinds.MountMerge] == 600, "WarClutchPlan: day 2 offers mount summons and merges at +600");
        Check(WarClutchPlan.Offered(day2, new[] { ClutchKinds.MountSummon }).Keys.SequenceEqual(new[] { ClutchKinds.MountSummon }), "WarClutchPlan: a kind that is switched off is not offered");
        var rarities = new List<ClanWarAction> { row("Summon Common Mount", 600), row("Summon Rare Mount", 900), row("Summon Epic Mount", 1200) };
        Check(WarClutchPlan.Offered(rarities, all)[ClutchKinds.MountSummon] == 600, "WarClutchPlan: rows by rarity count the lowest (the rarity of a summon is not known before)");

        // ---- deciding
        var stock = new Dictionary<string, int> { { ClutchKinds.MountSummon, 14 }, { ClutchKinds.MountMerge, 20 } };
        ClutchDecision lead = WarClutchPlan.Decide(800000, 700000, offered, stock, 10);
        Check(!lead.Act && lead.Gap == -100000 && lead.Reason.Contains("lead"), "WarClutchPlan: leading, nothing to do (" + lead.Reason + ")");
        ClutchDecision close = WarClutchPlan.Decide(700000, 703000, offered, stock, 10);
        // 3,000 gap + 1 + 300 margin = 3,301: six actions of +600 (3,600). Merges first: they spend nothing.
        Check(close.Act && close.Needed == 3301 && close.Planned == 3600, "WarClutchPlan: 3,000 behind needs 3,301 with the margin; six actions do it (" + close.Reason + ")");
        ClutchStep merge = close.Steps.First(s => s.Kind == ClutchKinds.MountMerge), summon = close.Steps.First(s => s.Kind == ClutchKinds.MountSummon);
        Check(merge.Use == 6 && summon.Use == 0, "WarClutchPlan: equal points, merges (nothing spent) before summons (keys)");
        var fewMerges = new Dictionary<string, int> { { ClutchKinds.MountSummon, 14 }, { ClutchKinds.MountMerge, 2 } };
        ClutchDecision mixed = WarClutchPlan.Decide(700000, 703000, offered, fewMerges, 10);
        Check(mixed.Act && mixed.Steps.First(s => s.Kind == ClutchKinds.MountMerge).Use == 2 && mixed.Steps.First(s => s.Kind == ClutchKinds.MountSummon).Use == 4, "WarClutchPlan: 2 merges, then 4 summons (" + mixed.StepsText() + ")");
        ClutchDecision far = WarClutchPlan.Decide(500000, 705209, offered, stock, 10);
        Check(!far.Act && far.Possible == 34 * 600 && far.Reason.Contains("nothing is spent"), "WarClutchPlan: 205,209 behind cannot be closed with 34 actions: nothing is spent (" + far.Reason + ")");
        ClutchDecision unknown = WarClutchPlan.Decide(700000, 701000, offered, new Dictionary<string, int> { { ClutchKinds.MountSummon, 1 } }, 0);
        Check(!unknown.Act && unknown.Reason.Contains("not counted") && unknown.Reason.Contains("mount merges"), "WarClutchPlan: a stock that is not known counts as none and is named (" + unknown.Reason + ")");
        ClutchDecision tie = WarClutchPlan.Decide(5000, 5000, offered, stock, 10);
        Check(tie.Act && tie.Needed == 1 && tie.Planned == 600, "WarClutchPlan: a tie is not a win: one action passes them");
        ClutchDecision none = WarClutchPlan.Decide(1000, 2000, WarClutchPlan.Offered(new[] { row("Hatch Epic Egg", 3200) }, all), stock, 10);
        Check(!none.Act && none.Reason.Contains("none of the quick actions"), "WarClutchPlan: an egg day offers nothing to the clutch");
        var skills = WarClutchPlan.Offered(new[] { row("Summon Skill", 125), row("Upgrade Skill", 125), row("Use Ghost Town Dungeon Key", 3000) }, all);
        ClutchDecision sk = WarClutchPlan.Decide(10000, 10400, skills, new Dictionary<string, int> { { ClutchKinds.SkillSummon, 50 }, { ClutchKinds.SkillUpgrade, 2 } }, 0);
        Check(sk.Act && sk.Steps.First(s => s.Kind == ClutchKinds.SkillUpgrade).Use == 2 && sk.Steps.First(s => s.Kind == ClutchKinds.SkillSummon).Use == 2, "WarClutchPlan: skill upgrades the tickets already pay for, then summons (" + sk.StepsText() + ")");

        // ---- securing a narrow lead (0.6.14; the owner, 2026-12-04: "we are barely winning, let's secure it")
        Check(fresh.WarClutch.SecureLeadPercent == 10 && old.WarClutch.SecureLeadPercent == 10, "WarClutchOptions: the cushion is 10%, also for settings saved before 0.6.14");
        var oddSecure = new WarClutchOptions { SecureLeadPercent = double.NaN }; oddSecure.Normalize();
        var bigSecure = new WarClutchOptions { SecureLeadPercent = 500 }; bigSecure.Normalize();
        var negSecure = new WarClutchOptions { SecureLeadPercent = -3 }; negSecure.Normalize();
        Check(oddSecure.SecureLeadPercent == 10 && bigSecure.SecureLeadPercent == 200 && negSecure.SecureLeadPercent == 0, "WarClutchOptions: the cushion is kept within 0..200");
        // 703,000 to 700,000: 3,000 ahead, under 10% (770,000). Target 770,001: 67,001 needed; 34 actions of +600 make 20,400, all of it is used
        ClutchDecision partial = WarClutchPlan.Decide(703000, 700000, offered, stock, 10, 10);
        Check(partial.Act && partial.Needed == 67001 && partial.Planned == 34 * 600 && partial.Steps.All(s => s.Use == s.Available)
            && partial.Reason.Contains("We lead by 3,000, under the 10% cushion") && partial.Reason.Contains("770,001") && partial.Reason.Contains("all in stock"),
            "WarClutchPlan: a lead under the cushion uses everything in stock even when it falls short (" + partial.Reason + ")");
        // 101,000 to 100,000 with a 2% cushion: target 102,001, 1,001 needed: two merges (+1,200), merges before summons
        ClutchDecision full = WarClutchPlan.Decide(101000, 100000, offered, stock, 10, 2);
        Check(full.Act && full.Needed == 1001 && full.Planned == 1200 && full.Steps.First(s => s.Kind == ClutchKinds.MountMerge).Use == 2
            && full.Steps.First(s => s.Kind == ClutchKinds.MountSummon).Use == 0 && full.Reason.Contains("to reach 102,001"),
            "WarClutchPlan: a lead under the cushion that the stock can cover takes only what it needs (" + full.Reason + ")");
        ClutchDecision safe = WarClutchPlan.Decide(800000, 700000, offered, stock, 10, 10);
        Check(!safe.Act && safe.Reason == "We lead by 100,000: safe.", "WarClutchPlan: a lead over the cushion does nothing (" + safe.Reason + ")");
        ClutchDecision edge = WarClutchPlan.Decide(770000, 700000, offered, stock, 10, 10);
        Check(!edge.Act, "WarClutchPlan: a lead of exactly the cushion is safe");
        ClutchDecision off = WarClutchPlan.Decide(703000, 700000, offered, stock, 10, 0);
        Check(!off.Act && off.Reason.Contains("nothing to do"), "WarClutchPlan: a cushion of 0 is off, as before 0.6.14 (" + off.Reason + ")");
        ClutchDecision tieOff = WarClutchPlan.Decide(5000, 5000, offered, stock, 10, 0);
        Check(tieOff.Act && tieOff.Needed == 1, "WarClutchPlan: with the cushion off a tie still needs one point");
        ClutchDecision empty = WarClutchPlan.Decide(703000, 700000, offered, new Dictionary<string, int> { { ClutchKinds.MountSummon, 0 }, { ClutchKinds.MountMerge, 0 } }, 10, 10);
        Check(!empty.Act && empty.Reason.Contains("nothing in stock"), "WarClutchPlan: under the cushion with nothing in stock, nothing is done (" + empty.Reason + ")");
        ClutchDecision behind = WarClutchPlan.Decide(500000, 705209, offered, stock, 10, 10);
        Check(!behind.Act && behind.Reason.Contains("nothing is spent"), "WarClutchPlan: the cushion does not change a losing day: a gap the stock cannot close spends nothing");

        // ---- timing: the reading of day 2, which ends at 23:59:29 UTC
        DateTime read = new DateTime(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
        DateTime end = new DateTime(2026, 12, 2, 23, 59, 29, DateTimeKind.Utc);
        var war = new ClanWarSnapshot { InWar = true, Day = 2, ReadUtc = read, DayEndsUtc = end, TodayActions = day2 };
        war.Days.Add(new ClanWarDay { Day = 3, Actions = new List<ClanWarAction> { row("Hatch Epic Egg", 3200), row("Merge PetlEgg", 1250) } });
        war.Days.Add(new ClanWarDay { Day = 4, Actions = new List<ClanWarAction> { row("Use Ghost Town Dungeon Key", 3000), row("Summon Mount", 600) } });
        war.Days.Add(new ClanWarDay { Day = 5, Actions = new List<ClanWarAction> { row("Hatch Epic Egg", 3200), row("Finish Tech Tree V Upgrade", 90700) } });
        var mountsOnly = new[] { ClutchKinds.MountSummon, ClutchKinds.MountMerge };
        Check(WarClutchPlan.NextCheck(war, read, 10, all) == end.AddMinutes(-10), "WarClutchPlan: day 2 is checked 10 minutes before it ends");
        Check(WarClutchPlan.NextCheck(war, end.AddMinutes(-5), 10, all) == end.AddMinutes(-5), "WarClutchPlan: inside the window it is due at once");
        Check(WarClutchPlan.NextCheck(war, end.AddSeconds(-30), 10, all) == end.AddDays(1).AddMinutes(-10), "WarClutchPlan: under a minute left, the next day's window");
        Check(WarClutchPlan.NextCheck(war, end.AddSeconds(-30), 10, mountsOnly) == end.AddDays(2).AddMinutes(-10), "WarClutchPlan: mounts only: day 3 (eggs, pet merges) is skipped, day 4 is next");
        Check(WarClutchPlan.NextCheck(war, end.AddDays(2), 10, mountsOnly) == end.AddDays(4).AddMinutes(-10), "WarClutchPlan: day 5 scores no mounts; day 6 was not read, so it is looked at");
        Check(WarClutchPlan.NextCheck(war, end.AddDays(5), 10, all) == null, "WarClutchPlan: after day 6 nothing is due");
        Check(WarClutchPlan.NextCheck(new ClanWarSnapshot { InWar = true, Ended = true, Day = 6, DayEndsUtc = end }, read, 10, all) == null
            && WarClutchPlan.NextCheck(null, read, 10, all) == null, "WarClutchPlan: no running war, nothing is due");
    }
}
