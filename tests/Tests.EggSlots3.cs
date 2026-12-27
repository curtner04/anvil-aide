using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The third egg slot (0.6.19, live 2026-12-07 research\live-w49\eggs3): once it is unlocked the Pets tab shows three slots at x 322, 503 and 684 and Slot +1
// (400 gems) moves to x 810..918; the third slot sits where the two-slot row's Slot +1 was. The layout is told by the lamps over the slots.
static partial class Tests
{
    static Frame Eggs3Frame(string name) { return Frame.FromPng(Path.Combine(project, "research", "live-w49", "eggs3", name)); }

    /// <summary>A copy of <paramref name="dst"/> with the label of slot <paramref name="index"/> of three replaced by the two-slot label <paramref name="srcLabel"/> of <paramref name="src"/>.</summary>
    static Frame WithSlotLabel(Frame dst, int index, Frame src, Rect srcLabel)
    {
        Rect to = Layout.PetSlotLabel(index, 3);
        return Edited(dst, f =>
        {
            for (int y = 0; y < srcLabel.Height; y++)
                Array.Copy(src.Bgra, ((srcLabel.Y + y) * src.Width + srcLabel.X) * 4, f.Bgra, ((to.Y + y) * f.Width + to.X) * 4, srcLabel.Width * 4);
        });
    }

    [TestGroup("EggSlots3")]
    static void EggSlots3Tests()
    {
        IOcr ocr = GameOcr();
        Frame three = Eggs3Frame("p01-three-empty.png");

        // the layout, from the lamps
        Check(Readers.EggSlotCount(three) == 3, "Egg slots: the live 2026-12-07 Pets tab shows three slots (lamps at " + string.Join(", ", Readers.PetLampCentres(three)) + ")");
        foreach (string f in new[] { "21-pets.png", "24-pets-both-ready.png", "27-pets-after-hatch.png", "29a-left-started.png", "29d-right-empty.png", "29f-both-started.png" })
            Check(Readers.EggSlotCount(GameFrame(f)) == 2, "Egg slots: " + f + " shows two slots (lamps at " + string.Join(", ", Readers.PetLampCentres(GameFrame(f))) + ")");
        foreach (string f in new[] { "02-home.png", "25-egg-ready-popup.png", "20-spt-menu.png" })
            Check(Readers.EggSlotCount(GameFrame(f)) == 0, "Egg slots: " + f + " has no egg slot row");
        Check(Layout.PetSlotLabel(0, 2).Equals(Layout.PetLabelLeft) && Layout.PetSlotLabel(1, 2).Equals(Layout.PetLabelRight) && Layout.PetSlotCentreX(2, 3) == 684 && Layout.PetSlotCentreX(0, 3) == 322,
            "Egg slots: the two-slot labels are where they always were; three slots centre on 322, 503 and 684");

        if (ocr == null) { Check(true, "No OCR engine: the three-slot reads and taps are skipped"); return; }
        Check(new ScreenClassifier(ocr).Classify(three).Id == ScreenId.Pets, "Egg slots: the three-slot Pets tab is the Pets tab");
        PetsInfo p = Readers.Pets(three, ocr);
        Check(p.Ok && p.Count == 3 && p.Slots.All(s => s.State == SlotState.Empty), "Egg slots: all three read Empty (" + string.Join("; ", p.Slots) + " " + string.Join("; ", p.Notes) + ")");
        PetsInfo two = Readers.Pets(GameFrame(LeftStarted), ocr);
        Check(two.Count == 2 && two.Left.State == SlotState.Timer && two.Right.State == SlotState.Ready, "Egg slots: a two-slot row still reads as two (" + string.Join("; ", two.Slots) + ")");
        Check(Readers.Pets(GameFrame(HomeFrame), ocr).Count == 0 && !Readers.Pets(GameFrame(HomeFrame), ocr).Ok, "Egg slots: no slot row, no slots and not Ok");

        // the taps: each layout's slots only on that layout; Slot +1 never, wherever it is
        foreach (var c in new[] {
            (Catalog.Pets.Slot1of3, three, true), (Catalog.Pets.Slot2of3, three, true), (Catalog.Pets.Slot3of3, three, true),
            (Catalog.Pets.LeftSlot, three, false), (Catalog.Pets.RightSlot, three, false),
            (Catalog.Pets.Slot1of3, GameFrame(PetsBothReady), false), (Catalog.Pets.Slot3of3, GameFrame(PetsBothReady), false), (Catalog.Pets.LeftSlot, GameFrame(PetsBothReady), true) })
        {
            InputResult r = NewSafeInput(new FakeDevice(c.Item2)).Tap(c.Item1, ScreenId.Pets, "eggs");
            Check(r.Ok == c.Item3, c.Item1.Name + (c.Item2 == three ? " on three slots" : " on two slots") + (c.Item3 ? " is accepted" : " is refused") + " (" + r + ")");
        }
        Check(Catalog.Pets.Slot(2, 3) == Catalog.Pets.Slot3of3 && Catalog.Pets.Slot(1, 2) == Catalog.Pets.RightSlot && Catalog.Find("Pets.Slot3of3") != null, "Egg slots: Catalog.Pets.Slot picks the target of the layout");
        var plus3 = new Target("Test.SlotPlus3", new[] { ScreenId.Pets }, new Rect(834, 1420, 60, 60), f => null);
        var plus2 = new Target("Test.SlotPlus2", new[] { ScreenId.Pets }, new Rect(745, 1420, 60, 60), f => null);
        InputResult r3 = NewSafeInput(new FakeDevice(three)).Tap(plus3, ScreenId.Pets, "eggs");
        InputResult r2 = NewSafeInput(new FakeDevice(GameFrame(PetsBothReady))).Tap(plus2, ScreenId.Pets, "eggs");
        InputResult r23 = NewSafeInput(new FakeDevice(GameFrame(PetsBothReady))).Tap(plus3, ScreenId.Pets, "eggs");
        Check(!r3.Ok && !r2.Ok && !r23.Ok, "Egg slots: a tap on Slot +1 is refused with three slots (400 gems) and with two (" + r3 + " | " + r2 + " | " + r23 + ")");

        // the task: three empty slots are filled one after the other, then it goes home
        Frame timer = GameFrame(LeftStarted), ready = GameFrame(PetsBothReady);
        Frame t1 = WithSlotLabel(three, 0, timer, Layout.PetLabelLeft);
        Frame t2 = WithSlotLabel(t1, 1, timer, Layout.PetLabelLeft);
        Frame t3 = WithSlotLabel(t2, 2, timer, Layout.PetLabelLeft);
        Frame r3f = WithSlotLabel(t2, 2, ready, Layout.PetLabelRight);
        PetsInfo pt = Readers.Pets(t3, ocr), pr = Readers.Pets(r3f, ocr);
        Check(pt.Count == 3 && pt.Slots.All(s => s.State == SlotState.Timer) && pr.Count == 3 && pr.Slots[2].State == SlotState.Ready && pr.Slots[0].State == SlotState.Timer,
            "Egg slots fixture: the pasted labels read as timers and a Ready! (" + string.Join("; ", pt.Slots) + " | " + string.Join("; ", pr.Slots) + ")");

        Func<string, CoreSim> sim = start => new CoreSim(start)
            .Frame("e3", three).Frame("t1", t1).Frame("t2", t2).Frame("t3", t3).Frame("r3", r3f)
            .Frame("pop1", GameFrame(EmptyPopup)).Frame("pop2", GameFrame(EmptyPopup)).Frame("pop3", GameFrame(EmptyPopup)).Frame("ready3", GameFrame(EggReadyPopup)).Frame("reveal3", GameFrame(RevealA))
            .Link(HomeFrame, Catalog.Nav.Panel, "e3")
            .Link("e3", Catalog.Pets.Slot1of3, "pop1").Link("pop1", Catalog.EggPopup.Hatch, "t1").Link("pop1", Catalog.EggPopup.Close, "e3")
            .Link("t1", Catalog.Pets.Slot2of3, "pop2").Link("pop2", Catalog.EggPopup.Hatch, "t2").Link("pop2", Catalog.EggPopup.Close, "t1")
            .Link("t2", Catalog.Pets.Slot3of3, "pop3").Link("pop3", Catalog.EggPopup.Hatch, "t3").Link("pop3", Catalog.EggPopup.Close, "t2")
            .Link("r3", Catalog.Pets.Slot3of3, "ready3").Link("ready3", Catalog.EggPopup.Hatch, "reveal3").Link("ready3", Catalog.EggPopup.Close, "r3").Link("reveal3", Catalog.PetReveal.Dismiss, "t2")
            .Link("t3", Catalog.Nav.ClosePanel, HomeFrame).Link("e3", Catalog.Nav.ClosePanel, HomeFrame).Link("t2", Catalog.Nav.ClosePanel, HomeFrame);
        {
            CoreEnv env = NewCore(sim(HomeFrame));
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] expected = { "Nav.Panel", "Pets.Slot1of3", "EggPopup.Hatch", "Pets.Slot2of3", "EggPopup.Hatch", "Pets.Slot3of3", "EggPopup.Hatch", "Nav.ClosePanel" };
            Check(o.Status == TaskStatus.Done && env.Taps.SequenceEqual(expected), "Eggs, three slots: left, middle and right are started in turn, then home (" + Join(env.Taps) + "; " + o.Summary + ")");
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Check(e != null && e.Slots != null && e.Slots.Count == 3 && e.Slots.All(s => s.State == "hatching") && e.Left.State == "hatching" && e.Right.State == "hatching",
                "Eggs, three slots: Knowledge.Eggs has three hatching slots (" + (e == null || e.Slots == null ? "-" : string.Join(", ", e.Slots.Select(s => s.State))) + ")");
            Check(o.Summary.Contains("left ") && o.Summary.Contains("middle ") && o.Summary.Contains("right "), "Eggs, three slots: the result names every slot (" + o.Summary + ")");
            TasksSafe("Eggs (three slots)", env);
        }
        // the right one of three is ready: hatched, the reveal dismissed, and the next egg started in it
        {
            CoreEnv env = NewCore(sim("r3"));
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.Done && Join(env.Taps) == "Pets.Slot3of3 > EggPopup.Hatch > PetReveal.Dismiss > Pets.Slot3of3 > EggPopup.Hatch > Nav.ClosePanel",
                "Eggs, three slots: a Ready! right slot is hatched and refilled (" + Join(env.Taps) + "; " + o.Summary + ")");
            TasksSafe("Eggs (three slots, ready)", env);
        }
        // the stock kept for the war's egg days holds all three empty slots
        {
            CoreEnv env = NewCore(sim("e3"), false, s => { s.Eggs.ReserveForWar = true; s.Eggs.WarDays = new List<int> { 3, 5 }; });
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = now, InWar = true, Day = 1, DayEndsUtc = now.AddHours(10) };
            env.Ctx.Knowledge.Eggs = new EggStatus { ObservedUtc = now, StockCountedUtc = now, StockComplete = true, StockCounts = new Dictionary<string, int> { { "Epic", 12 } },
                HatchMinutes = new Dictionary<string, double> { { "Epic", 141 } } };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(!env.Taps.Any(t => t.StartsWith("Pets.Slot", StringComparison.Ordinal)) && Count(env.Taps, "EggPopup.Hatch") == 0 && o.Summary.Contains("No new egg started"),
                "Eggs, three slots: 28h in stock, 48h kept: all three stay empty (" + Join(env.Taps) + "; " + o.Summary + ")");
            Check(env.Ctx.Knowledge.Eggs.Slots.Count == 3 && env.Ctx.Knowledge.Eggs.Slots.All(s => s.State == "empty"), "Eggs, three slots: three empty slots published");
        }
        // a line-up noted on the two-slot row: its slot is forgotten (the egg is told by its rarity), nothing is hatched early
        {
            CoreEnv env = NewCore(sim("r3"), false, s => s.Eggs.LineUpForWar = true);
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.Eggs = new EggStatus { ObservedUtc = now, LinedUpSide = 1, LinedUpRarity = "Legendary", LinedUpForUtc = now.AddHours(1), LinedUpDay = 3 };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Check(e.LinedUpForUtc.HasValue && e.LinedUpRarity == "Legendary" && (e.LinedUpSide == -1 || e.LinedUpSlotCount == 3),
                "Eggs, three slots: a two-slot line-up keeps its egg and day but not the old slot number (side " + e.LinedUpSide + " of " + e.LinedUpSlotCount + "; " + Join(env.Taps) + ")");
        }
    }
}
