using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// Auto lock (0.5.5, the owner 2026-11-25: "lock any mount that has a stat that's in the top X% of its roll potential? Same for Pets"; "Locking just requires
// pressing the lock icon at the top right of a mount/pet popup"). The padlock is read on the live popups, pressed only while it shows unlocked, and only
// for a card with a substat in the top share of its range.
static partial class Tests
{
    static readonly string[] LockedPopups = { "W25:mi01.png", "W25:mi16.png", "W19:p03.png", "W19:p11.png" };
    static readonly string[] UnlockedPopups = { "W25:mi02.png", "W25:mi09.png", "W25:mi15.png", "W19:p04.png" };

    [TestGroup("AutoLockReading")]
    static void AutoLockReadingTests()
    {
        foreach (string p in LockedPopups) Check(Readers.PopupLocked(GameFrame(p)) == true, p + ": the black closed padlock reads as locked");
        foreach (string p in UnlockedPopups) Check(Readers.PopupLocked(GameFrame(p)) == false, p + ": the open padlock on blue reads as unlocked");
        foreach (string p in new[] { "W25:g00-mounts.png", "W19:p06.png", W25Home }) Check(Readers.PopupLocked(GameFrame(p)) == null, p + ": no popup, no padlock");
        Check(Readers.PopupLocked(null) == null, "no frame, no padlock");
        var ocr = GameOcr();
        if (ocr != null)
        {
            PetInfoInfo m = Readers.MountInfo(GameFrame("W25:mi16.png"), ocr), q = Readers.MountInfo(GameFrame("W25:mi02.png"), ocr);
            Check(m.Locked == true && m.Pet != null && m.Pet.Locked == true && q.Locked == false && q.Pet != null && q.Pet.Locked == false, "the mount reader carries the padlock onto the card");
            PetInfoInfo p = Readers.PetInfo(GameFrame("W19:p03.png"), ocr);
            Check(p.Locked == true && p.Pet != null && p.Pet.Locked == true, "the pet reader carries the padlock onto the card");
        }

        // the share of the range: 0 at the maximum, 100 at the minimum; Skill Cooldown is a reduction
        Check(Math.Abs(StatRanges.TopPercent("Critical Damage", 77.2).Value - 3.544) < 0.01, "+77.2% Critical Damage is in the top 3.5% (range 1..80)");
        Check(StatRanges.TopPercent("Critical Damage", 80).Value == 0 && StatRanges.TopPercent("Critical Damage", 1).Value == 100, "the maximum is the top 0%, the minimum the top 100%");
        Check(StatRanges.TopPercent("Skill Cooldown", -7).Value == 0 && Math.Abs(StatRanges.TopPercent("Skill Cooldown", -6.41).Value - 9.83) < 0.01, "a Skill Cooldown of -6.41% is in the top 9.8% (a reduction, range 1..7)");
        Check(StatRanges.TopPercent("Critical Damage", 85).Value == 0 && StatRanges.TopPercent("Nonsense", 5) == null, "a reading past the maximum counts as the maximum; an unknown stat has no share");
        double top;
        var stats = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { { "Double Chance", 15.9 }, { "Critical Damage", 77.2 } };
        Check(StatRanges.BestRoll(stats, 10, out top) == "Critical Damage" && Math.Abs(top - 3.544) < 0.01, "the best-placed roll counts (Critical Damage, not Double Chance at the top 21.6%)");
        Check(StatRanges.BestRoll(stats, 3, out top) == null, "with a 3% share neither roll counts");
        Check(StatRanges.BestRoll(new Dictionary<string, double> { { "Attack Speed", 36.1 } }, 10, out top) == "Attack Speed", "the edge of the share counts (36.1% Attack Speed is exactly the top 10%)");
        var card = new PetCard { Rarity = "Common", Name = "Lily Pad", Stats = stats };
        Check(AutoLock.Why(card, 10) == "+77.2% Critical Damage (top 3.5%)", "the reason names the roll and its share (" + AutoLock.Why(card, 10) + ")");
        Check(AutoLock.Why(card, 3) == null && AutoLock.Why(null, 10) == null, "nothing to lock below the share");

        // settings: off by default, a 10% share, kept between 0.1 and 50
        var a = new AutomationSettings();
        Check(!a.Pets.AutoLock && !a.Mounts.AutoLock && a.Pets.LockTopPercent == 10 && a.Mounts.LockTopPercent == 10, "Auto lock is off by default, with a 10% share");
        a.Pets.LockTopPercent = 0; a.Mounts.LockTopPercent = 90; a.Normalize();
        Check(a.Pets.LockTopPercent == 0.1 && a.Mounts.LockTopPercent == 50, "the share is kept between 0.1 and 50 (" + a.Pets.LockTopPercent + ", " + a.Mounts.LockTopPercent + ")");
        Check(!EngineHost.DeriveGuards(new AutomationSettings()).Overlaps(new[] { "pet-lock", "mount-lock" }), "no lock guard without Auto lock");
        a.Pets.AutoLock = true;
        Check(EngineHost.DeriveGuards(a).Contains("pet-lock") && !EngineHost.DeriveGuards(a).Contains("mount-lock"), "Auto lock for pets opens only the 'pet-lock' guard");
        a.Pets.Enabled = false;
        Check(!EngineHost.DeriveGuards(a).Contains("pet-lock"), "...and only while the pet scan is on");

        // when a fresh scan runs again for Auto lock: on, or widened past the share the last scan locked with
        var inv = new PetInventory();
        Check(!AutoLock.ScanDue(inv, false, 10) && AutoLock.ScanDue(inv, true, 10), "turning Auto lock on makes the next round scan");
        inv.LockTopPercent = 10;
        Check(!AutoLock.ScanDue(inv, true, 10) && !AutoLock.ScanDue(inv, true, 5) && AutoLock.ScanDue(inv, true, 15), "the same or a narrower share does not scan again, a wider one does");
    }

    [TestGroup("AutoLockTargets")]
    static void AutoLockTargetsTests()
    {
        Check(Catalog.PetInfo.Lock.Guard == "pet-lock" && Catalog.MountInfo.Lock.Guard == "mount-lock", "the padlocks need their own guards");
        Check(Catalog.PetInfo.Lock.Rect.X >= 882 && Catalog.PetInfo.Lock.Rect.Right <= 926 && Catalog.PetInfo.Lock.Rect.Y >= 800 && Catalog.PetInfo.Lock.Rect.Bottom <= 832, "the padlock is tapped inside its blue square (" + Catalog.PetInfo.Lock.Rect + ")");
        foreach (ScreenId s in new[] { ScreenId.PetInfo, ScreenId.MountInfo })
        {
            var zones = Catalog.Forbidden(s).ToList();
            Target lk = s == ScreenId.PetInfo ? Catalog.PetInfo.Lock : Catalog.MountInfo.Lock;
            Check(!zones.Any(z => z.Rect.Contains(lk.TapX, lk.TapY)), s + ": the padlock is not in a forbidden zone");
            // (0.6.8 pets, 0.6.9 mounts: the middle of Upgrade is open for the war clutch's PetInfo / MountInfo.Upgrade only; its edge stays forbidden)
            Check(zones.Any(z => z.Rect.Contains(240, 1140)) && zones.Any(z => z.Rect.Contains(540, 900)) && zones.Any(z => z.Rect.Contains(lk.TapX - 40, lk.TapY)) && zones.Any(z => z.Rect.Contains(lk.TapX, lk.TapY + 40)),
                s + ": Upgrade, the panel and the points around the padlock stay forbidden");
        }

        // a mount: refused without the guard, accepted unlocked, refused locked (pressing it would unlock)
        var d2 = new FakeDevice(GameFrame("W25:mi02.png"));
        SafeInput i2 = NewSafeInput(d2);
        Check(i2.Tap(Catalog.MountInfo.Lock, ScreenId.MountInfo, "mounts").Refusal == Refusal.GuardOff, "mi02: the padlock is refused while 'mount-lock' is off");
        i2.EnableGuard("mounts"); i2.EnableGuard("pet-lock");
        Check(i2.Tap(Catalog.MountInfo.Lock, ScreenId.MountInfo, "mounts").Refusal == Refusal.GuardOff, "...and neither 'mounts' nor 'pet-lock' opens it");
        i2.EnableGuard("mount-lock");
        Check(i2.Tap(Catalog.MountInfo.Lock, ScreenId.MountInfo, "mounts").Ok, "...accepted with 'mount-lock' on while it shows unlocked");
        Check(i2.Tap(Catalog.PetInfo.Lock, ScreenId.PetInfo, "pets").Refusal != Refusal.None, "a mount popup is not a pet popup");
        foreach (string p in new[] { "W25:mi01.png", "W25:mi16.png" })
        {
            SafeInput i1 = NewSafeInput(new FakeDevice(GameFrame(p)));
            i1.EnableGuard("mount-lock");
            Check(i1.Tap(Catalog.MountInfo.Lock, ScreenId.MountInfo, "mounts").Refusal == Refusal.VerifierFailed, p + ": a locked mount's padlock is never pressed (it would unlock)");
        }

        // a pet: the same on the pet popups
        SafeInput p4 = NewSafeInput(new FakeDevice(GameFrame("W19:p04.png")));
        Check(p4.Tap(Catalog.PetInfo.Lock, ScreenId.PetInfo, "pets").Refusal == Refusal.GuardOff, "p04: the padlock is refused while 'pet-lock' is off");
        p4.EnableGuard("pet-lock");
        Check(p4.Tap(Catalog.PetInfo.Lock, ScreenId.PetInfo, "pets").Ok, "...accepted with 'pet-lock' on while it shows unlocked");
        SafeInput p3 = NewSafeInput(new FakeDevice(GameFrame("W19:p03.png")));
        p3.EnableGuard("pet-lock");
        Check(p3.Tap(Catalog.PetInfo.Lock, ScreenId.PetInfo, "pets").Refusal == Refusal.VerifierFailed, "p03: a locked pet's padlock is never pressed");
        Check(d2.Inputs.Count == 0, "the catalog checks send nothing (dry run)");
    }

    [TestGroup("AutoLockTask")]
    static void AutoLockTaskTests()
    {
        var ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the Auto lock runs are skipped"); return; }
        const double Share = 40;   // wide (the most is 50), so several of the captured mounts qualify
        Func<string, bool> qualifies = popup => { PetInfoInfo r = Readers.MountInfo(GameFrame(popup), ocr); return r.Pet != null && AutoLock.Why(r.Pet, Share) != null; };
        var unlockedQualifying = W25Popups().Where(p => Readers.PopupLocked(GameFrame(p)) == false && qualifies(p)).ToList();
        Check(unlockedQualifying.Count >= 2, "several unlocked captured mounts have a roll in the top " + Share + "% (" + string.Join(", ", unlockedQualifying) + ")");

        // on, with the guard: every unlocked mount with a top roll is locked once (its popup then shows a locked padlock), nothing else is pressed
        {
            MountWorld w = NewMountWorld(s => { s.Mounts.AutoLock = true; s.Mounts.LockTopPercent = Share; });
            foreach (string p in W25Popups().Where(p => Readers.PopupLocked(GameFrame(p)) == false))
                w.Env.Sim.Link(p, Catalog.MountInfo.Lock, "W25:mi16.png");   // the padlock closes (mi16 is a locked popup; its X goes back to the grid)
            w.Env.Input.EnableGuard("mount-lock");
            TaskOutcome o = new MountTask().Run(w.Env.Ctx);
            PetInventory inv = w.Env.Ctx.Knowledge.Mounts;
            int expected = w.Opened.Values.Count(p => unlockedQualifying.Contains(p));
            int taps = w.Env.Taps.Count(t => t.StartsWith("MountInfo.Lock", StringComparison.Ordinal));
            Check(o.Status == TaskStatus.Done && inv != null && inv.Complete, "Mounts with Auto lock: the scan completes (" + o.Status + ": " + o.Summary + ")");
            Check(taps == expected && expected > 0, "...the padlock is pressed once per unlocked mount with a top roll (" + taps + " of " + expected + ")");
            Check(inv != null && inv.Pets.Where(m => AutoLock.Why(m, Share) != null).All(m => m.Locked == true), "...every mount with a top roll is locked afterwards");
            Check(inv != null && inv.Pets.Where(m => AutoLock.Why(m, Share) == null).All(m => m.Locked != true || W25Popups().Any(p => Readers.PopupLocked(GameFrame(p)) == true)), "...and mounts without one are left as they were");
            Check(inv != null && inv.LockTopPercent == Share && inv.LockNote != null && inv.LockNote.StartsWith("Locked " + expected + " mount", StringComparison.Ordinal) && o.Summary.Contains("Locked "), "...noted on the scan and in the summary (" + (inv == null ? "" : inv.LockNote) + ")");
            Check(o.Summary.Contains("Locked " + expected + " mount") && !o.Summary.Contains("(top "), "...and the summary gives the count, not the list (0.6.11): " + o.Summary);
            Check(!w.Env.Taps.Any(t => t.StartsWith("MountInfo.Equip", StringComparison.Ordinal) || t.StartsWith("MountInfo.Remove", StringComparison.Ordinal)), "...and nothing is equipped");
            TasksSafe("Mounts with Auto lock", w.Env);

            int before = w.Env.Input.Intended.Count;
            Check(new MountTask().Run(w.Env.Ctx).Status == TaskStatus.NothingToDo && w.Env.Input.Intended.Count == before, "a fresh scan with the same share is not repeated");
            w.Env.Ctx.Settings.Mounts.LockTopPercent = Share + 5;
            TaskOutcome wider = new MountTask().Run(w.Env.Ctx);
            Check(wider.Status == TaskStatus.Done && w.Env.Input.Intended.Count > before, "a wider share scans again at once (" + wider.Status + ": " + wider.Summary + ")");
        }

        // on, but the guard is off: nothing is pressed, and the scan says why
        {
            MountWorld w = NewMountWorld(s => { s.Mounts.AutoLock = true; s.Mounts.LockTopPercent = Share; });
            TaskOutcome o = new MountTask().Run(w.Env.Ctx);
            PetInventory inv = w.Env.Ctx.Knowledge.Mounts;
            Check(!w.Env.Taps.Any(t => t.StartsWith("MountInfo.Lock", StringComparison.Ordinal)) && inv != null && inv.LockNote != null && inv.LockNote.Contains("guard is off"),
                "Auto lock without the 'mount-lock' guard presses nothing and says so (" + (inv == null ? "" : inv.LockNote) + ")");
            TasksSafe("Mounts Auto lock without guard", w.Env);
        }

        // off: the scan is exactly as before
        {
            MountWorld w = NewMountWorld();
            w.Env.Input.EnableGuard("mount-lock");
            new MountTask().Run(w.Env.Ctx);
            Check(!w.Env.Taps.Any(t => t.StartsWith("MountInfo.Lock", StringComparison.Ordinal)) && w.Env.Ctx.Knowledge.Mounts.LockNote == null && w.Env.Ctx.Knowledge.Mounts.LockTopPercent == null,
                "with Auto lock off nothing is locked, even with the guard open");
        }
    }
}
