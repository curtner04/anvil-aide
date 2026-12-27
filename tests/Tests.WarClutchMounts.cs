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
        Check(mergeForbidden(540, 1200) && mergeForbidden(240, 300) && mergeForbidden(540, 470) && mergeForbidden(920, 575) && mergeForbidden(410, 712) && mergeForbidden(668, 712),
            "MountMerge: the tiles, the header card, Upgrade's edges and the ends of the horseshoe row are forbidden");
        Check(!mergeForbidden(801, 575) && !mergeForbidden(496, 710) && !mergeForbidden(582, 710) && !mergeForbidden(164, 1200) && !mergeForbidden(540, 1710), "MountMerge: Upgrade's middle, the horseshoes' middles, the margin and the X are open");
        IReadOnlyList<Zone> iz = Catalog.Forbidden(ScreenId.MountInfo);
        Check(!iz.Any(z => z.Rect.Contains(368, 1195)) && iz.Any(z => z.Rect.Contains(240, 1140)), "MountInfo: the middle of Upgrade is open for MountInfo.Upgrade only, its edges stay forbidden");
        IReadOnlyList<Zone> sz = Catalog.Forbidden(ScreenId.Skills);
        Check(!sz.Any(z => z.Rect.Contains(408, 1282)), "Skills: Upgrade All is not in a zone (its verifier guards it)");
        Check(Catalog.MountInfo.Upgrade.Guard == MountMergeActor.Guard && Catalog.MountMerge.UpgradeWith(1).Guard == MountMergeActor.Guard
            && Catalog.MountMerge.QuickSelect(GreyShoe).Guard == MountMergeActor.Guard && Catalog.MountMerge.QuickClear(GreyShoe).Guard == MountMergeActor.Guard, "every mount merge tap needs the 'mount-merge' guard");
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
        foreach (var c in new[] { new { File = "W49:16-mount-upgrade.png", Select = true, Clear = false }, new { File = "W49:22-merge-scrolled4.png", Select = true, Clear = false },
            new { File = "W49:17-merge-select-one.png", Select = false, Clear = true }, new { File = "W49:23-merge-grey-horseshoe.png", Select = false, Clear = true } })
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame(c.File)));
            input.EnableGuard(MountMergeActor.Guard);
            foreach (MountShoe shoe in Readers.MountShoes(GameFrame(c.File)))
            {
                Check(input.Tap(Catalog.MountMerge.QuickSelect(shoe), ScreenId.MountMerge, TaskIds.WarClutch).Ok == c.Select, c.File + ": the " + shoe.Quality + " quick-select is " + (c.Select ? "accepted" : "refused (picked already)"));
                Check(input.Tap(Catalog.MountMerge.QuickClear(shoe), ScreenId.MountMerge, TaskIds.WarClutch).Ok == c.Clear, c.File + ": the " + shoe.Quality + " quick-clear is " + (c.Clear ? "accepted" : "refused"));
            }
        }
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame("W49:16-mount-upgrade.png")));
            Check(input.Tap(Catalog.MountMerge.QuickSelect(GreyShoe), ScreenId.MountMerge, TaskIds.WarClutch).Refusal == Refusal.GuardOff, "no quick-select without the 'mount-merge' guard");
            input.EnableGuard(MountMergeActor.Guard);
            Check(!input.Tap(Catalog.MountMerge.QuickSelect(new MountShoe { X = 496, Quality = "Rare" }), ScreenId.MountMerge, TaskIds.WarClutch).Ok, "...nor where another quality's horseshoe is");
            Check(!input.Tap(Catalog.MountMerge.QuickSelect(new MountShoe { X = 539, Quality = "Rare" }), ScreenId.MountMerge, TaskIds.WarClutch).Ok, "...nor between two horseshoes");
            input = NewSafeInput(new FakeDevice(GameFrame("W49B:06-pet-merge-screen.png")));
            input.EnableGuard(MountMergeActor.Guard);
            Check(!input.Tap(Catalog.MountMerge.QuickSelect(GreyShoe), ScreenId.MountMerge, TaskIds.WarClutch).Ok, "...nor on the pet picker");
        }
        QuickSelectReaderTests(cls);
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
        foreach (var c in new[] { new { File = "W49:17-merge-select-one.png", N = 1, Ok = true }, new { File = "W49:17-merge-select-one.png", N = 2, Ok = false }, new { File = "W49:16-mount-upgrade.png", N = 1, Ok = false },
            new { File = "W49:23-merge-grey-horseshoe.png", N = 134, Ok = true }, new { File = "W49:23-merge-grey-horseshoe.png", N = 133, Ok = false }, new { File = "W49:23-merge-grey-horseshoe.png", N = 1, Ok = false },
            new { File = "W49B:08-pet-merge-select-common.png", N = 1, Ok = false } })
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame(c.File)));
            input.EnableGuard(MountMergeActor.Guard);
            InputResult r = input.Tap(Catalog.MountMerge.UpgradeWith(c.N), ScreenId.MountMerge, TaskIds.WarClutch);
            Check(r.Ok == c.Ok, c.File + ": merging " + c.N + " is " + (c.Ok ? "accepted" : "refused") + " (" + r + ")");
        }
    }

    static readonly MountShoe GreyShoe = new MountShoe { X = 496, Quality = "Common" };

    static void QuickSelectReaderTests(ScreenClassifier cls)
    {
        Func<Frame, string> row = f => string.Join(" ", Readers.MountShoes(f).Select(s => s.Quality + "@" + s.X));
        foreach (string p in W49MountPickers) Check(row(GameFrame(p)) == "Common@496 Rare@582", p + ": the grey and the blue horseshoe (" + row(GameFrame(p)) + ")");
        foreach (string p in W49BPickers) Check(row(GameFrame(p)) == "", p + ": the pets' paws are not horseshoes (" + row(GameFrame(p)) + ")");
        foreach (string p in new[] { "03-picker", "04-common-on", "06-rare-on", "08-epic-on", "09-epic-and-rare-on", "12-all-on", "13-scroll-05", "13-scroll-10", "14-all-off-bottom" })
        {
            Frame three = GameFrame("W52:" + p + ".png");
            Check(row(three) == "Common@453 Rare@539 Epic@625" && cls.Classify(three).Id == ScreenId.MountMerge, "W52:" + p + ": three horseshoes (" + row(three) + ", " + cls.Classify(three) + ")");
        }

        // ---- the Locked tags and the checks
        var marks = new[] { new { File = "W49:16-mount-upgrade.png", Locked = 0, Picked = 0 }, new { File = "W49:17-merge-select-one.png", Locked = 0, Picked = 1 }, new { File = "W49:20-merge-scrolled2.png", Locked = 8, Picked = 0 },
            new { File = "W49:21-merge-scrolled3.png", Locked = 8, Picked = 0 }, new { File = "W49:22-merge-scrolled4.png", Locked = 0, Picked = 0 }, new { File = "W49:23-merge-grey-horseshoe.png", Locked = 0, Picked = 25 },
            new { File = "W52:03-picker.png", Locked = 0, Picked = 0 }, new { File = "W52:12-all-on.png", Locked = 0, Picked = 20 }, new { File = "W52:08-epic-on.png", Locked = 0, Picked = 10 },
            new { File = "W52:06-rare-on.png", Locked = 0, Picked = 10 }, new { File = "W52:14-all-off-bottom.png", Locked = 1, Picked = 0 } };
        foreach (var e in marks)
        {
            MergeMarks m = Readers.MountMergeMarks(GameFrame(e.File));
            Check(m.Locked == e.Locked && m.Picked == e.Picked && m.PickedLocked == 0, e.File + ": " + e.Locked + " locked, " + e.Picked + " picked (" + m + ")");
        }
        foreach (var e in new[] { new { P = "01", Locked = 0 }, new { P = "03", Locked = 1 }, new { P = "05", Locked = 1 }, new { P = "07", Locked = 3 }, new { P = "08", Locked = 1 }, new { P = "10", Locked = 1 } })
        {
            MergeMarks m = Readers.MountMergeMarks(GameFrame("W52:13-scroll-" + e.P + ".png"));
            Check(m.Locked == e.Locked && m.Picked >= 17 && m.PickedLocked == 0, "W52:13-scroll-" + e.P + ": everything picked but the " + e.Locked + " locked (" + m + ")");
        }
        // the live check of 23 pasted on a locked tile of 20: its middle is 54 px under the tile's top in both
        Frame both = ClCopy(GameFrame("W49:20-merge-scrolled2.png")), check = GameFrame("W49:23-merge-grey-horseshoe.png");
        for (int y = 840; y < 945; y++)
            for (int x = 199; x < 305; x++) { var p = check.Px(x, y); if (p.g > 200 && p.r < 80 && p.b < 80) both.Fill(new Rect(x + 288, y + 514, 1, 1), p.r, p.g, p.b); }
        MergeMarks mixed = Readers.MountMergeMarks(both);
        Check(mixed.PickedLocked == 1, "a check on a locked mount is seen (" + mixed + ")");

        IOcr ocr = GameOcr();
        if (ocr != null)
            foreach (var e in new[] { new { File = "W49:16-mount-upgrade.png", N = -1 }, new { File = "W49:17-merge-select-one.png", N = 1 }, new { File = "W49:23-merge-grey-horseshoe.png", N = 134 },
                new { File = "W52:03-picker.png", N = -1 }, new { File = "W52:04-common-on.png", N = 69 }, new { File = "W52:06-rare-on.png", N = 227 }, new { File = "W52:08-epic-on.png", N = 10 },
                new { File = "W52:09-epic-and-rare-on.png", N = 237 }, new { File = "W52:12-all-on.png", N = 306 } })
            {
                int? n = Readers.MergeSelectedCount(GameFrame(e.File), ocr);
                Check((n ?? -1) == e.N, e.File + ": the header's count (" + n + ")");
            }

        // ---- what may be merged
        PetInventory scan = MountsScan(134, 2);
        Func<int, int, int, MergeMarks[]> pages = (locked, picked, wrong) => new[] { new MergeMarks { Locked = locked }, new MergeMarks { Picked = picked, PickedLocked = wrong } };
        Check(MountMergeActor.FreeInScan(scan, "Common") == 134 && MountMergeActor.FreeInScan(scan, "Epic") == 0, "the scan's free mounts leave out locked, equipped and unread locks");
        Check(MountMergeActor.PickProblem(scan, "Common", 134, pages(2, 25, 0)) == null, "134 picked of 134 free, the locked ones not picked: merge");
        Check(MountMergeActor.PickProblem(scan, "Common", 135, null) != null, "one more than the scan saw free: no merge");
        Check(MountMergeActor.PickProblem(scan, "Common", null, null) != null && MountMergeActor.PickProblem(scan, "Rare", 1, null) != null, "no count, or a quality with nothing free: no merge");
        Check(MountMergeActor.PickProblem(scan, "Common", 134, pages(2, 25, 1)) != null, "a locked mount is picked: no merge");
        Check(MountMergeActor.PickProblem(scan, "Common", 134, pages(0, 25, 0)) != null && MountMergeActor.PickProblem(scan, "Common", 134, pages(2, 0, 0)) != null, "the locked or the picked mounts were not seen: no merge");
    }

    /// <summary>A fresh lock scan: an equipped Rare, <paramref name="free"/> free Commons, <paramref name="locked"/> locked ones and one whose lock was not read.</summary>
    static PetInventory MountsScan(int free, int locked, bool unread = true)
    {
        var inv = new PetInventory { ScannedUtc = DateTime.UtcNow, Complete = true, LockTopPercent = 10 };
        inv.Pets.Add(new PetCard { Rarity = "Rare", Equipped = true, Locked = false });
        for (int i = 0; i < free; i++) inv.Pets.Add(new PetCard { Rarity = "Common", Locked = false });
        for (int i = 0; i < locked; i++) inv.Pets.Add(new PetCard { Rarity = "Common", Locked = true });
        if (unread) inv.Pets.Add(new PetCard { Rarity = "Common", Locked = null });
        return inv;
    }

    /// <summary>Every input of a mount merge outside the forbidden zones, and only on the targets the merge needs.</summary>
    static void MountMergeSafe(string scenario, CoreEnv env)
    {
        var bad = env.Input.Intended.Where(i => Catalog.Forbidden(i.Screen).Any(z => z.Rect.Contains(i.X1, i.Y1) || (i.Kind == "swipe" && z.Rect.Contains(i.X2, i.Y2)))
            || (NeverTapped.IsMatch(i.Name) && i.Name != "MountInfo.Upgrade" && i.Name != "MountMerge.Upgrade")).ToList();
        Check(bad.Count == 0, scenario + ": no input in a forbidden zone, no Upgrade but the merge's own (" + env.Input.Intended.Count + " inputs, " + string.Join(", ", bad) + ")");
    }

    /// <summary>The merge world: the equipped mount's popup, the picker (16), all Common picked (23: its list does not move), and 16 again after the merge.</summary>
    static CoreEnv NewQualityMergeWorld(PetInventory scan, Func<Frame> picked = null)
    {
        CoreEnv env = NewMountMergeWorld();
        CoreSim sim = env.Sim;
        const string List = "W49:02-mounts-popup.png", Picker = "W49:16-mount-upgrade.png", All = "W49:23-merge-grey-horseshoe.png";
        sim.LinkAt(List, new Rect(130, 530, 820, 720), (x, y) => "W25:mi01.png");
        sim.Link("W25:mi01.png", Catalog.MountInfo.Close, List);
        sim.Link("W25:mi01.png", Catalog.MountInfo.Upgrade, Picker);
        sim.Link(Picker, Catalog.MountMerge.Close, "W25:mi01.png");
        sim.Link(Picker, Catalog.MountMerge.QuickSelect(GreyShoe), All);
        if (picked != null) sim.Frame(All, picked);
        sim.Link(All, Catalog.MountMerge.Close, "W25:mi01.png");
        sim.Link(All, Catalog.MountMerge.UpgradeWith(134), Picker);
        scan.ScannedUtc = sim.Clock.Now.AddHours(-1);
        env.Ctx.Knowledge.Mounts = scan;
        return env;
    }

    /// <summary>The live picker with three horseshoes (W52); a merge shows the picker again. The list does not move, so the scan has no locked mounts.</summary>
    static CoreEnv NewThreeQualityWorld(int common, int rare, int epic)
    {
        PetInventory scan = MountsScan(common, 0, false);
        for (int i = 0; i < rare; i++) scan.Pets.Add(new PetCard { Rarity = "Rare", Locked = false });
        for (int i = 0; i < epic; i++) scan.Pets.Add(new PetCard { Rarity = "Epic", Locked = false });
        CoreEnv env = NewMountMergeWorld();
        CoreSim sim = env.Sim;
        const string List = "W49:02-mounts-popup.png", Popup = "W52:02-equipped.png", Picker = "W52:03-picker.png";
        sim.LinkAt(List, new Rect(130, 530, 820, 720), (x, y) => Popup);
        sim.Link(Popup, Catalog.MountInfo.Close, List);
        sim.Link(Popup, Catalog.MountInfo.Upgrade, Picker);
        sim.Link(Picker, Catalog.MountMerge.Close, Popup);
        var picked = new[] { "W52:04-common-on.png", "W52:06-rare-on.png", "W52:08-epic-on.png" };
        var count = new[] { 69, 227, 10 };
        List<MountShoe> shoes = Readers.MountShoes(GameFrame(Picker));
        for (int i = 0; i < 3; i++)
        {
            sim.Link(Picker, Catalog.MountMerge.QuickSelect(shoes[i]), picked[i]);
            sim.Link(picked[i], Catalog.MountMerge.Close, Popup);
            sim.Link(picked[i], Catalog.MountMerge.UpgradeWith(count[i]), Picker);
        }
        scan.ScannedUtc = sim.Clock.Now.AddHours(-1);
        env.Ctx.Knowledge.Mounts = scan;
        return env;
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
        if (GameOcr() != null)
        {
            // every free Common at once; the war scores each of them (the owner 2026-12-23)
            CoreEnv env = NewQualityMergeWorld(MountsScan(134, 0));
            string note;
            int stock = new MountMergeActor().Stock(env.Ctx, out note);
            Check(stock == 134 && !env.Taps.Any(t => t.StartsWith("MountMerge.Quick") || t == "MountMerge.Upgrade"), "134 free Commons are 134 merges in stock, counted without picking any (" + stock + ": " + note + ")");
            int n = new MountMergeActor().Do(env.Ctx, 1, out note);
            Check(n == 134 && env.Taps.Count(t => t == "MountMerge.QuickSelect@Common") == 1 && env.Taps.Count(t => t == "MountMerge.Upgrade") == 1, "...picked and merged with one press (" + n + ": " + note + "; " + string.Join(",", env.Taps) + ")");
            Check(MountMergeActor.FreeInScan(env.Ctx.Knowledge.Mounts, "Common") == 0 && env.Ctx.Knowledge.Mounts.Pets.Any(m => m.Equipped), "...and they leave the known mounts, the equipped one stays");
            Check(new MountMergeActor().Do(env.Ctx, 1, out note) == 0 && env.Taps.Count(t => t == "MountMerge.Upgrade") == 1, "...so a second merge finds nothing (" + note + ")");
            MountMergeSafe("War clutch: a mount merge by quality", env);
        }
        if (GameOcr() != null)
        {
            // the live picker of 2026-12-23 with three qualities: only as many as needed, lowest first, each mount counted
            string note;
            CoreEnv env = NewThreeQualityWorld(0, 227, 10);
            int stock = new MountMergeActor().Stock(env.Ctx, out note);
            Check(stock == 237 && note.Contains("227 Rare") && note.Contains("10 Epic"), "stock: every free mount of every quality (" + stock + ": " + note + ")");
            int n = new MountMergeActor().Do(env.Ctx, 5, out note);
            Check(n == 227 && env.Taps.Count(t => t == "MountMerge.Upgrade") == 1 && !env.Taps.Contains("MountMerge.QuickSelect@Epic"), "5 needed: the Rares go in one press and count as 227, no Epic is touched (" + n + ": " + note + ")");
            MountMergeSafe("War clutch: Rares merged at once", env);
            env = NewThreeQualityWorld(0, 227, 10);
            n = new MountMergeActor().Do(env.Ctx, 230, out note);
            Check(n == 237 && string.Join(",", env.Taps.Where(t => t.StartsWith("MountMerge.QuickSelect"))) == "MountMerge.QuickSelect@Rare,MountMerge.QuickSelect@Epic", "230 needed: the Rares, then the Epics (" + n + ": " + note + "; " + string.Join(",", env.Taps) + ")");
            MountMergeSafe("War clutch: two qualities merged", env);
        }
        if (GameOcr() != null)
        {
            string note;
            CoreEnv env = NewQualityMergeWorld(MountsScan(133, 0));
            Check(new MountMergeActor().Do(env.Ctx, 1, out note) == 0 && !env.Taps.Contains("MountMerge.Upgrade") && note.Contains("new scan"), "one Common more than the scan saw: nothing is merged (" + note + ")");
            MountMergeSafe("War clutch: a mount merge with new mounts", env);
            env = NewQualityMergeWorld(MountsScan(134, 1));
            Check(new MountMergeActor().Do(env.Ctx, 1, out note) == 0 && !env.Taps.Contains("MountMerge.Upgrade") && note.Contains("locked"), "the scan's locked mount is not seen in the list: nothing is merged (" + note + ")");
            Frame wrong = ClCopy(GameFrame("W49:23-merge-grey-horseshoe.png")), locks = GameFrame("W49:20-merge-scrolled2.png");
            for (int y = 1380; y < 1424; y++)
                for (int x = 487; x < 593; x++) { var p = locks.Px(x, y); var q = wrong.Px(x, y - 514); if (!(q.g > 200 && q.r < 80)) wrong.Fill(new Rect(x, y - 514, 1, 1), p.r, p.g, p.b); }
            env = NewQualityMergeWorld(MountsScan(134, 1), () => wrong);
            Check(new MountMergeActor().Do(env.Ctx, 1, out note) == 0 && !env.Taps.Contains("MountMerge.Upgrade") && note.Contains("a locked mount was selected"), "the game picks a locked mount too: nothing is merged (" + note + ")");
            MountMergeSafe("War clutch: a mount merge that picked a locked one", env);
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
