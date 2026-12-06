using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The war clutch's mount merges and skill upgrades (0.6.9), against the live captures: the mount merge picker of 2026-12-02 (research\live-w49\clutch
// 15..24, nothing merged) and the Upgrade All of 2026-12-02 (research\live-w49\clutch3: two skills levelled, tickets 13.8k before and after).
public static partial class Tests
{
    static readonly string[] W49MountPickers = { "W49:16-mount-upgrade.png", "W49:17-merge-select-one.png", "W49:18-merge-deselect.png", "W49:19-merge-scrolled.png",
        "W49:20-merge-scrolled2.png", "W49:21-merge-scrolled3.png", "W49:22-merge-scrolled4.png", "W49:23-merge-grey-horseshoe.png", "W49:24-merge-grey-horseshoe-again.png" };

    /// <summary>A complete scan an hour old, made with Auto lock at <paramref name="share"/>%.</summary>
    static PetInventory FreshLockScan(CoreEnv env, double share)
    {
        return new PetInventory { ScannedUtc = env.Sim.Clock.Now.AddHours(-1), Complete = true, LockTopPercent = share };
    }

    [TestGroup("WarClutchMountsSkills")]
    static void WarClutchMountsSkillsScreenTests()
    {
        var cls = new ScreenClassifier();
        Func<string, ScreenId> id = p => cls.Classify(GameFrame(p)).Id;
        foreach (string p in W49MountPickers) Check(id(p) == ScreenId.MountMerge, p + " is the mount merge picker (" + id(p) + ")");
        foreach (string p in W49BPickers) Check(id(p) == ScreenId.PetMerge && !ScreenClassifier.MountMergeShown(new FrameFacts(GameFrame(p), null)), p + " is the pet picker, not the mount one");
        foreach (string p in new[] { "W49:02-mounts-popup.png", "W49:15-mount-tile-popup.png", "W49B:12-home.png", "W49C:02-skills-tab.png" })
            Check(!ScreenClassifier.MountMergeShown(new FrameFacts(GameFrame(p), null)), p + " is not the mount merge picker");
        foreach (string p in new[] { "W49C:02-skills-tab.png", "W49C:03-upgrade-all-01.png", "W49C:03-upgrade-all-10.png" }) Check(id(p) == ScreenId.Skills, p + " is the Skills tab (" + id(p) + ")");
        Check(id("W49C:05-clan.png") == ScreenId.ClanWar, "05: the War tab (" + id("W49C:05-clan.png") + ")");
        Check(Catalog.CloseTargetOf(ScreenId.MountMerge) == Catalog.MountMerge.Close, "the mount merge picker is left by its red X");

        // ---- the skills Upgrade All levels: the full green copies bars
        var ready = new[] { new { File = "W49C:02-skills-tab.png", N = 2 }, new { File = "W49C:03-upgrade-all-01.png", N = 0 }, new { File = "W49C:03-upgrade-all-10.png", N = 0 },
            new { File = "W49B:01-pets-tab.png", N = 0 }, new { File = "W49B:03-skill-after-dismiss-04.png", N = 2 } };
        foreach (var e in ready)
        {
            List<Rect> bars = Readers.SkillsReady(GameFrame(e.File));
            Check(bars.Count == e.N, e.File + ": " + e.N + " skills ready to level (" + bars.Count + ": " + string.Join(" ", bars) + ")");
        }
        List<Rect> two = Readers.SkillsReady(GameFrame("W49C:02-skills-tab.png"));
        Check(two.Count == 2 && two[0].CenterX == 698 && two[0].Y < 400 && two[1].CenterX == 206 && two[1].Y > 500, "02: the Lv.11 (4/4) and the Lv.7 (3/3) skills (" + string.Join(" ", two) + ")");

        // ---- the mount picker's Common mounts (the same reading on the mount columns)
        var fodder = new[] { new { File = "W49:16-mount-upgrade.png", N = 0 }, new { File = "W49:17-merge-select-one.png", N = 0 }, new { File = "W49:22-merge-scrolled4.png", N = 20 },
            new { File = "W49:23-merge-grey-horseshoe.png", N = 0 } };
        foreach (var e in fodder)
        {
            List<Rect> tiles = Readers.MountMergeFodderTiles(GameFrame(e.File));
            Check(tiles.Count == e.N, e.File + ": " + e.N + " free Common mounts (" + tiles.Count + ": " + string.Join(" ", tiles) + ")");
        }
        foreach (Rect t in Readers.MountMergeFodderTiles(GameFrame("W49:22-merge-scrolled4.png")))
            Check(Layout.MountMergeColumnX.Contains(t.CenterX) && t.Y >= Layout.MountMergeGrid.Y && t.Bottom <= Layout.MountMergeGrid.Bottom, "a Common mount at " + t + " lies whole in the grid");
        Check(Readers.MergeUpgradeGrey(GameFrame("W49:16-mount-upgrade.png")) && Readers.MergeUpgradeBlue(GameFrame("W49:17-merge-select-one.png")), "the mount picker's Upgrade: grey with nothing, blue with one");

        // ---- zones
        IReadOnlyList<Zone> mz = Catalog.Forbidden(ScreenId.MountMerge);
        Func<int, int, bool> mergeForbidden = (x, y) => mz.Any(z => z.Rect.Contains(x, y));
        Check(mergeForbidden(496, 712) && mergeForbidden(582, 712) && mergeForbidden(240, 300) && mergeForbidden(540, 470) && mergeForbidden(920, 575),
            "MountMerge: the horseshoes, the header card and Upgrade's edges are forbidden");
        Check(!mergeForbidden(801, 575) && !mergeForbidden(540, 1200) && !mergeForbidden(164, 1200) && !mergeForbidden(540, 1710), "MountMerge: Upgrade's middle, the grid, its margin and the X are open");
        IReadOnlyList<Zone> iz = Catalog.Forbidden(ScreenId.MountInfo);
        Check(!iz.Any(z => z.Rect.Contains(368, 1195)) && iz.Any(z => z.Rect.Contains(240, 1140)), "MountInfo: the middle of Upgrade is open for MountInfo.Upgrade only, its edges stay forbidden");
        IReadOnlyList<Zone> sz = Catalog.Forbidden(ScreenId.Skills);
        Check(!sz.Any(z => z.Rect.Contains(408, 1282)), "Skills: Upgrade All is not in a zone (its verifier guards it)");
        Check(Catalog.MountInfo.Upgrade.Guard == MountMergeActor.Guard && Catalog.MountMerge.Upgrade.Guard == MountMergeActor.Guard
            && Catalog.MountMerge.Fodder(new Rect(199, 851, 106, 106)).Guard == MountMergeActor.Guard, "every mount merge tap needs the 'mount-merge' guard");
        Check(Catalog.Skills.UpgradeAll.Guard == SkillUpgradeActor.Guard, "Upgrade All needs the 'skill-upgrade' guard");

        // ---- the guards follow the War clutch switch, the choices and Auto lock
        var a = new AutomationSettings(); a.Normalize();
        Check(!EngineHost.DeriveGuards(a).Contains(MountMergeActor.Guard) && !EngineHost.DeriveGuards(a).Contains(SkillUpgradeActor.Guard), "mount-merge and skill-upgrade are off by default");
        a.WarClutch.Enabled = true; a.Mounts.AutoLock = false;
        Check(EngineHost.DeriveGuards(a).Contains(SkillUpgradeActor.Guard) && !EngineHost.DeriveGuards(a).Contains(MountMergeActor.Guard), "...with the War clutch: skill upgrades on; mount merges still off without the mounts' Auto lock");
        a.Mounts.AutoLock = true;
        Check(EngineHost.DeriveGuards(a).Contains(MountMergeActor.Guard), "...and mount merges on with Auto lock");
        a.Mounts.WarClutchMerge = false; a.WarClutch.SkillUpgrade = false;
        Check(!EngineHost.DeriveGuards(a).Contains(MountMergeActor.Guard) && !EngineHost.DeriveGuards(a).Contains(SkillUpgradeActor.Guard), "...and off again when their choices say no");

        // ---- the scan rule (the owner 2026-12-02): complete, with Auto lock on at the share set now, no failed lock, less than 24 hours old
        DateTime now = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        Func<PetInventory> good = () => new PetInventory { ScannedUtc = now.AddHours(-2), Complete = true, LockTopPercent = 10, LockNote = "Locked 40 mounts: ..." };
        Check(MergeActor.ScanProblem(good(), true, 10, now, "mount") == null, "a complete lock scan two hours old allows merges");
        var bad = new Dictionary<string, Func<string>>
        {
            { "Auto lock off", () => MergeActor.ScanProblem(good(), false, 10, now, "mount") },
            { "no scan", () => MergeActor.ScanProblem(null, true, 10, now, "mount") },
            { "incomplete", () => { var k = good(); k.Complete = false; return MergeActor.ScanProblem(k, true, 10, now, "mount"); } },
            { "scanned with Auto lock off", () => { var k = good(); k.LockTopPercent = null; return MergeActor.ScanProblem(k, true, 10, now, "mount"); } },
            { "a narrower share", () => MergeActor.ScanProblem(good(), true, 12, now, "mount") },
            { "a failed lock", () => { var k = good(); k.LockNote = "Locked 2 mounts: a; b. Not locked: c: the padlock was not clear."; return MergeActor.ScanProblem(k, true, 10, now, "mount"); } },
            { "24 hours old", () => { var k = good(); k.ScannedUtc = now.AddHours(-24); return MergeActor.ScanProblem(k, true, 10, now, "mount"); } },
            { "in the future", () => { var k = good(); k.ScannedUtc = now.AddMinutes(5); return MergeActor.ScanProblem(k, true, 10, now, "mount"); } },
        };
        foreach (var kv in bad)
        {
            string why = kv.Value();
            Check(why != null && why.StartsWith("needs a mount scan with Lock mounts on", StringComparison.Ordinal), "no merge after " + kv.Key + " (" + why + ")");
        }

        // ---- taps on the captures
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame("W49:22-merge-scrolled4.png")));
            input.EnableGuard(MountMergeActor.Guard);
            Rect t = Readers.MountMergeFodderTiles(GameFrame("W49:22-merge-scrolled4.png")).Last();
            Check(input.Tap(Catalog.MountMerge.Fodder(t), ScreenId.MountMerge, TaskIds.WarClutch).Ok, "a free Common mount may be picked (" + t + ")");
            input = NewSafeInput(new FakeDevice(GameFrame("W49:16-mount-upgrade.png")));
            input.EnableGuard(MountMergeActor.Guard);
            Check(!input.Tap(Catalog.MountMerge.Fodder(new Rect(199, 851, 106, 106)), ScreenId.MountMerge, TaskIds.WarClutch).Ok, "...never a Rare mount");
            input = NewSafeInput(new FakeDevice(GameFrame("W49:17-merge-select-one.png")));
            input.EnableGuard(MountMergeActor.Guard);
            Check(!input.Tap(Catalog.MountMerge.Fodder(t), ScreenId.MountMerge, TaskIds.WarClutch).Ok, "...never while one is picked");
            input = NewSafeInput(new FakeDevice(GameFrame("W49:22-merge-scrolled4.png")));
            Check(input.Tap(Catalog.MountMerge.Fodder(t), ScreenId.MountMerge, TaskIds.WarClutch).Refusal == Refusal.GuardOff, "...and nothing without the 'mount-merge' guard");
            input = NewSafeInput(new FakeDevice(GameFrame("W49:22-merge-scrolled4.png")));
            input.EnableGuard(PetMergeActor.Guard);
            Check(!input.Tap(Catalog.PetMerge.Fodder(t), ScreenId.PetMerge, TaskIds.WarClutch).Ok, "...and the pet targets never act on the mount picker");
        }
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame("W49:15-mount-tile-popup.png")));
            input.EnableGuard(MountMergeActor.Guard);
            InputResult r = input.Tap(Catalog.MountInfo.Upgrade, ScreenId.MountInfo, TaskIds.WarClutch);
            Check(!r.Ok, "MountInfo.Upgrade is refused on a mount that is not equipped (" + r + ")");
        }
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame("W49C:03-upgrade-all-10.png")));
            input.EnableGuard(SkillUpgradeActor.Guard);
            InputResult r = input.Tap(Catalog.Skills.UpgradeAll, ScreenId.Skills, TaskIds.WarClutch);
            Check(!r.Ok && r.Reason.Contains("copies"), "Upgrade All is refused when no skill is ready (" + r + ")");
            input = NewSafeInput(new FakeDevice(GameFrame("W49C:02-skills-tab.png")));
            Check(input.Tap(Catalog.Skills.UpgradeAll, ScreenId.Skills, TaskIds.WarClutch).Refusal == Refusal.GuardOff, "...and always without the 'skill-upgrade' guard");
        }

        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the Upgrade All and mount '1 Selected' readings are skipped"); return; }
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame("W49C:02-skills-tab.png")));
            input.EnableGuard(SkillUpgradeActor.Guard);
            InputResult r = input.Tap(Catalog.Skills.UpgradeAll, ScreenId.Skills, TaskIds.WarClutch);
            Check(r.Ok, "02: Upgrade All is accepted with two skills ready (" + r + ")");
        }
        Check(Readers.SkillSummon(GameFrame("W49C:02-skills-tab.png"), ocr).Tickets == 13800 && Readers.SkillSummon(GameFrame("W49C:03-upgrade-all-10.png"), ocr).Tickets == 13800,
            "Upgrade All took no tickets: 13.8k before and after");
        foreach (var c in new[] { new { File = "W49:17-merge-select-one.png", Ok = true }, new { File = "W49:16-mount-upgrade.png", Ok = false }, new { File = "W49:23-merge-grey-horseshoe.png", Ok = false },
            new { File = "W49B:08-pet-merge-select-common.png", Ok = false } })
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame(c.File)));
            input.EnableGuard(MountMergeActor.Guard);
            InputResult r = input.Tap(Catalog.MountMerge.Upgrade, ScreenId.MountMerge, TaskIds.WarClutch);
            Check(r.Ok == c.Ok, c.File + ": MountMerge.Upgrade is " + (c.Ok ? "accepted" : "refused") + " (" + r + ")");
        }
    }

    /// <summary>The live Upgrade All: the Skills tab with two full bars (02), one press, the settled tab with none (03-10); a second press shows 03-10 again.</summary>
    static CoreEnv NewSkillUpgradeWorld(string start = "W49C:02-skills-tab.png", string after = "W49C:03-upgrade-all-10.png")
    {
        var sim = new CoreSim(start);
        sim.Link("W49C:02-skills-tab.png", Catalog.Skills.UpgradeAll, after);
        CoreEnv env = NewCore(sim, false, s => { s.WarClutch.Enabled = true; });
        env.Input.EnableGuard(SkillUpgradeActor.Guard);
        return env;
    }

    /// <summary>The Mounts popup of the first capture (no mount equipped): its first tile opens a mount that is not equipped (15).</summary>
    static CoreEnv NewMountMergeWorld()
    {
        var sim = new CoreSim("W49:02-mounts-popup.png");
        sim.OnSwipe("W49:02-mounts-popup.png", (x1, y1, x2, y2, ms) => null);
        sim.LinkAt("W49:02-mounts-popup.png", new Rect(130, 530, 820, 720), (x, y) => "W49:15-mount-tile-popup.png");
        sim.Link("W49:15-mount-tile-popup.png", Catalog.MountInfo.Close, "W49:02-mounts-popup.png");
        CoreEnv env = NewCore(sim, false, s => { s.WarClutch.Enabled = true; s.Mounts.AutoLock = true; });
        env.Input.EnableGuard(MountMergeActor.Guard);
        env.Ctx.Knowledge.Mounts = FreshLockScan(env, 10);
        return env;
    }

    [TestGroup("WarClutchMountsSkillsActors")]
    static void WarClutchMountsSkillsActorTests()
    {
        // ---- mount merges: the scan rule first, then the equipped mount
        {
            CoreEnv env = NewMountMergeWorld();
            env.Ctx.Knowledge.Mounts = null;
            string note;
            Check(new MountMergeActor().Stock(env.Ctx, out note) == -1 && env.Sim.Inputs.Count == 0 && note.Contains("needs a mount scan with Lock mounts on"),
                "mounts: no lock scan, no stock and no tap (" + note + ")");
            Check(new MountMergeActor().Do(env.Ctx, 1, out note) == 0 && env.Sim.Inputs.Count == 0, "...and no merge (" + note + ")");
            env.Ctx.Knowledge.Mounts = FreshLockScan(env, 10);
            env.Ctx.Knowledge.Mounts.ScannedUtc = env.Sim.Clock.Now.AddHours(-25);
            Check(new MountMergeActor().Stock(env.Ctx, out note) == -1 && env.Sim.Inputs.Count == 0 && note.Contains("24 hours"), "...nor with a lock scan of yesterday (" + note + ")");
        }
        {
            CoreEnv env = NewMountMergeWorld();
            string note;
            int n = new MountMergeActor().Stock(env.Ctx, out note);
            Check(n == -1 && !env.Taps.Contains("MountInfo.Upgrade") && !env.Taps.Any(t => t.StartsWith("MountMerge")) && note.Contains("not equipped"),
                "the first mount is not equipped: no stock, its Upgrade is never pressed (" + n + ": " + note + "; " + string.Join(",", env.Taps) + ")");
            TasksSafe("War clutch: a mount merge with no mount equipped", env);
        }

        // ---- skill upgrades
        {
            CoreEnv env = NewSkillUpgradeWorld();
            string note;
            int n = new SkillUpgradeActor().Stock(env.Ctx, out note);
            Check(n == 2 && env.Sim.Inputs.Count == 0 && note.StartsWith("2 skills have"), "stock: two full bars, read without a tap (" + n + ": " + note + ")");
            env = NewSkillUpgradeWorld("W49C:03-upgrade-all-10.png");
            Check(new SkillUpgradeActor().Stock(env.Ctx, out note) == 0, "...none on the settled tab (" + note + ")");
            Check(new SkillUpgradeActor().Do(env.Ctx, 1, out note) == 0 && env.Sim.Inputs.Count == 0, "...and nothing is pressed there (" + note + ")");
        }
        {
            CoreEnv env = NewSkillUpgradeWorld();
            env.Input.DisableGuard(SkillUpgradeActor.Guard);
            string note;
            Check(new SkillUpgradeActor().Do(env.Ctx, 1, out note) == 0 && env.Sim.Inputs.Count == 0 && note.Contains("refused"), "without the 'skill-upgrade' guard nothing is pressed (" + note + ")");
        }
        {
            CoreEnv env = NewSkillUpgradeWorld();
            env.Ctx.ShouldContinue = () => false;
            string note;
            Check(new SkillUpgradeActor().Do(env.Ctx, 1, out note) == 0 && env.Sim.Inputs.Count == 0, "a stop request: nothing pressed (" + note + ")");
        }

        if (GameOcr() == null) { Check(true, "No OCR engine: the Upgrade All run is skipped"); return; }
        {
            CoreEnv env = NewSkillUpgradeWorld();
            string note;
            int done = new SkillUpgradeActor().Do(env.Ctx, 2, out note);
            Check(done == 2 && env.Taps.Count(t => t == "Skills.UpgradeAll") == 1 && env.Sim.State == "W49C:03-upgrade-all-10.png" && note.StartsWith("2 skills levelled"),
                "do: one Upgrade All levels both skills (" + done + ": " + note + "; " + string.Join(",", env.Taps) + ")");
            var bad = env.Input.Intended.Where(i => Catalog.Forbidden(i.Screen).Any(z => z.Rect.Contains(i.X1, i.Y1)) || (i.Name.Contains("Upgrade") && i.Name != "Skills.UpgradeAll")
                || i.Name.Contains("Summon") || i.Name.Contains("Skip") || i.Name.Contains("Shop")).ToList();
            Check(bad.Count == 0, "War clutch: Upgrade All: no input in a forbidden zone, no other Upgrade and no Summon (" + string.Join("; ", bad) + ")");
        }
        {
            // a press that changes nothing: counted as none, saved to diagnostics, not pressed again
            CoreEnv env = NewSkillUpgradeWorld("W49C:02-skills-tab.png", "W49C:02-skills-tab.png");
            string note;
            Check(new SkillUpgradeActor().Do(env.Ctx, 1, out note) == 0 && env.Taps.Count(t => t == "Skills.UpgradeAll") == 1 && note.Contains("still full"), "bars that stay full: none counted (" + note + ")");
        }
        {
            // tickets that drop: it says so and stops (a stand-in reading)
            CoreEnv env = NewSkillUpgradeWorld();
            var actor = new SkillUpgradeActor();
            int reads = 0;
            actor.Tickets = (ctx, f) => reads++ == 0 ? 13800 : 13000;
            string note;
            Check(actor.Do(env.Ctx, 1, out note) == 2 && note.Contains("tickets dropped") && env.Logs.Any(l => l.Contains("tickets dropped")), "tickets that drop are reported (" + note + ")");
        }
    }
}
