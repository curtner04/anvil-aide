using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The egg order and the war-day line-up (0.6.1, the owner 2026-11-28: "hatch lowest quality eggs first ... line up the heaviest egg we have so it hatches at
// the start of a war day that has eggs as an objective ... day 3 or 5"). Eggs are picked from the Pets list (rarest first, live research\live-w28\eggs);
// an egg's own popup starts it. Captures and the scripted CoreSim only: nothing here touches the emulator.
static partial class Tests
{
    const string W28 = "W28:eggs/";

    static Frame EggListFrame(string slots, string grid)
    {
        Frame g = GameFrame(W28 + grid);
        return Edited(GameFrame(slots), f => CopyRegion(f, g, new Rect(60, 150, 900, 760), 0, 0));
    }

    /// <summary>
    /// The Pets tab with the given slots over pages of the W28 list (index 0 the top). A downward drag moves one page on, an upward one back; any tap on the
    /// grid opens <paramref name="listPopup"/>, whose X goes back to the page and whose Hatch goes to <paramref name="started"/>. The slots' own taps open
    /// <paramref name="slotPopup"/> when given.
    /// </summary>
    sealed class EggListWorld
    {
        public CoreSim Sim;
        public int Page;
        public int ListTaps;
    }

    static EggListWorld NewEggListWorld(string slots, string[] pages, Func<int, string> listPopup, string started, string slotPopup = null)
    {
        var w = new EggListWorld();
        CoreSim sim = new CoreSim("L0");
        w.Sim = sim;
        for (int i = 0; i < pages.Length; i++)
        {
            int page = i;
            sim.Frame("L" + i, EggListFrame(slots, pages[i]));
            sim.OnSwipe("L" + i, (x1, y1, x2, y2, ms) => { w.Page = y2 < y1 ? Math.Min(page + 1, pages.Length - 1) : Math.Max(page - 1, 0); return "L" + w.Page; });
            sim.LinkAt("L" + i, Layout.PetGrid, (x, y) => { w.ListTaps++; return listPopup(w.ListTaps); });
            if (slotPopup != null) sim.Link("L" + i, Catalog.Pets.RightSlot, slotPopup);
            sim.Link("L" + i, Catalog.Nav.ClosePanel, HomeFrame);
        }
        foreach (string popup in new[] { RightEmptyPopup, W28 + "e03-egg-tapped.png" })
        {
            sim.Link(popup, Catalog.EggPopup.Close, () => "L" + w.Page);
            sim.Link(popup, Catalog.EggPopup.Hatch, started);
        }
        sim.Link(started, Catalog.Nav.ClosePanel, HomeFrame);
        return w;
    }

    static int Count(IEnumerable<string> taps, string prefix) { return taps.Count(t => t.StartsWith(prefix, StringComparison.Ordinal)); }

    static string EggTapName(Rect cell) { return Catalog.Pets.Egg(cell).Name; }

    [TestGroup("EggOrderReading")]
    static void EggOrderReadingTests()
    {
        IOcr ocr = GameOcr();
        var expected = new Dictionary<string, int> { { "e01-panel.png", 6 }, { "e04-closed.png", 6 }, { "s04.png", 0 }, { "s05.png", 0 }, { "s09.png", 9 }, { "s13.png", 3 }, { "s14.png", 4 }, { "s20.png", 4 } };
        foreach (KeyValuePair<string, int> kv in expected)
        {
            List<Rect> cells = Readers.EggCells(GameFrame(W28 + kv.Key));
            Check(cells.Count == kv.Value, "EggCells: " + kv.Key + " shows " + kv.Value + " eggs (" + cells.Count + ": " + string.Join(" ", cells.Select(c => c.X + "," + c.Y)) + ")");
        }
        List<Rect> e04 = Readers.EggCells(GameFrame(W28 + "e04-closed.png"));
        List<Rect> end = Readers.EggCells(GameFrame(W28 + "s14.png"));
        Check(end.Count == 4 && end[end.Count - 1].X == 651 && end[end.Count - 1].Y > 700, "EggCells: the last egg of the list (the Common egg at the end) is the last cell of the end page");
        Check(e04.Count == 6 && e04.All(c => Layout.PetColumnX.Contains(c.X) && c.Width == Layout.PetTileSize && c.Height >= 128 && c.Height <= 140), "EggCells: cells sit on the grid's columns, 106 px wide, 128..140 tall");
        Check(e04.Count == 6 && e04[0].Y < e04[e04.Count - 1].Y, "EggCells: in list order, the first row first");

        // the cut-off cell at the top of s13 (108 px) and the one at the top of s20 are not counted
        Check(!Readers.EggCells(GameFrame(W28 + "s13.png")).Any(c => c.X == 816), "EggCells: s13's egg cut by the top of the grid is not counted");

        // the target: an egg cell verifies; the same place on a page of pets is refused
        if (ocr != null && e04.Count > 0)
        {
            Target t = Catalog.Pets.Egg(e04[0]);
            Check(t.Verifier(new FrameFacts(GameFrame(W28 + "e04-closed.png"), ocr)) == null, "Pets.Egg: the egg cell on e04 verifies (" + t.Name + ")");
            string refusal = t.Verifier(new FrameFacts(GameFrame(W28 + "s04.png"), ocr));
            Check(refusal != null, "Pets.Egg: the same place on a page of pets is refused (" + refusal + ")");
            Check(e04.All(c => !Catalog.Forbidden(ScreenId.Pets).Any(z => z.Rect.Contains(c.CenterX, c.Y + 50))), "Pets.Egg: no egg's tap point is in a forbidden zone of the Pets tab");
            Check(t.Rect.Contains(e04[0].CenterX, e04[0].Y + 50) && e04[0].Contains(t.Rect.X, t.Rect.Y) && e04[0].Contains(t.Rect.Right - 1, t.Rect.Bottom - 1), "Pets.Egg: the tap area lies inside the egg's cell");
        }

        if (ocr == null) { Check(true, "No OCR engine: egg popup reading skipped"); return; }
        Frame e03 = GameFrame(W28 + "e03-egg-tapped.png");
        EggInfo info = Readers.EggPopup(e03, ocr);
        Check(EggPlan.RarityOf(info.Rarity) == "Legendary" && info.HatchTime == new TimeSpan(4, 12, 0), "EggPopup: the list egg's popup reads Legendary, 4h 12m (" + info.Rarity + ", " + info.HatchTime + ")");
        Check(info.SlotsFull && !info.HatchButton && info.Kind == EggPopupKind.Unknown, "EggPopup: with both slots busy it reads slots full, no Hatch button, so nothing can be started (" + info.Kind + ")");
        Check(new ScreenClassifier(ocr).Classify(e03).Id == ScreenId.PetReady, "Classifier: the list egg's popup is the egg popup (its X closes it)");
        Check(new ScreenClassifier(ocr).Classify(GameFrame(W28 + "e04-closed.png")).Id == ScreenId.Pets, "Classifier: the eggs at the end of the list are still the Pets tab");
        Check(Catalog.EggPopup.Close.Verifier(new FrameFacts(e03, ocr)) == null, "EggPopup.Close: the X verifies on the list egg's popup");
        Check(Catalog.EggPopup.Hatch.Verifier(new FrameFacts(e03, ocr)) != null, "EggPopup.Hatch: refused on the slots-full popup");
        EggInfo offer = Readers.EggPopup(GameFrame(RightEmptyPopup), ocr);
        Check(!offer.SlotsFull && offer.HatchButton && offer.Kind == EggPopupKind.EmptySlot, "EggPopup: an empty slot's offer is not read as slots full");
    }

    [TestGroup("EggPlan")]
    static void EggPlanTests()
    {
        // the options
        Check(EggOptions.ParseWarDays("3, 5").SequenceEqual(new[] { 3, 5 }) && EggOptions.ParseWarDays("5 3 3").SequenceEqual(new[] { 3, 5 }), "EggOptions: '3, 5' and '5 3 3' are days 3 and 5");
        Check(EggOptions.ParseWarDays("").SequenceEqual(new[] { 3 }) && EggOptions.ParseWarDays("9 0 day 2").SequenceEqual(new[] { 2 }), "EggOptions: nothing usable is day 3; days outside 1..6 are dropped");
        var opt = new EggOptions { Order = "sideways", WarDays = new List<int> { 7, 5, 5, 3 } };
        opt.Normalize();
        Check(opt.Order == EggOrders.Game && opt.WarDays.SequenceEqual(new[] { 3, 5 }) && opt.WarDaysText() == "3, 5", "EggOptions: an unknown order is the game's; days are cleaned up and shown as '3, 5'");
        var fresh = new AutomationSettings(); fresh.Normalize();
        Check(fresh.Eggs.Order == EggOrders.Game && !fresh.Eggs.LineUpForWar && !fresh.Eggs.OrderOnWarDaysOnly && fresh.Eggs.WarDays.SequenceEqual(new[] { 3 }), "EggOptions: defaults keep 0.6.0's behaviour (the game's offer, no line-up), war day 3");
        string json = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new EggOptions { Order = EggOrders.Lowest, LineUpForWar = true, WarDays = new List<int> { 3, 5 } });
        EggOptions back = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<EggOptions>(json);
        Check(back.Order == EggOrders.Lowest && back.LineUpForWar && back.WarDays.SequenceEqual(new[] { 3, 5 }), "EggOptions: saved and loaded as JSON");

        // the calendar: day 2 runs and ends in 3 hours, so day 3 starts then
        DateTime now = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
        var war = new ClanWarSnapshot { ReadUtc = now, InWar = true, Day = 2, DayEndsUtc = now.AddHours(3) };
        DateTime start; int day;
        Check(EggPlan.WarStart(war) == now.AddHours(3).AddDays(-2), "EggPlan: day 1 started two days before day 2 ends");
        Check(EggPlan.NextWarDay(war, new[] { 3, 5 }, now, out start, out day) && day == 3 && start == now.AddHours(3), "EggPlan: during day 2 the next egg day is day 3, in 3 hours");
        Check(EggPlan.InWarDay(war, new[] { 3 }, now) == false, "EggPlan: day 2 is not an egg day");
        Check(EggPlan.NextWarDay(war, new[] { 3, 5 }, now.AddHours(5), out start, out day) && day == 3 && start == now.AddHours(3) && EggPlan.InWarDay(war, new[] { 3, 5 }, now.AddHours(5)) == true, "EggPlan: two hours into day 3 it is the day running now");
        Check(EggPlan.NextWarDay(war, new[] { 3, 5 }, now.AddHours(28), out start, out day) && day == 5 && start == now.AddHours(3).AddDays(2), "EggPlan: once day 3 is over the next is day 5");
        Check(EggPlan.NextWarDay(war, new[] { 3 }, now.AddHours(28), out start, out day) && day == 3 && start == now.AddHours(3).AddDays(7), "EggPlan: with day 3 only, the next is day 3 of next week's war");
        var after = new ClanWarSnapshot { ReadUtc = now, InWar = true, Ended = true, NextWarUtc = now.AddHours(20) };
        Check(EggPlan.NextWarDay(after, new[] { 3 }, now, out start, out day) && start == now.AddHours(20).AddDays(2), "EggPlan: after a war, day 3 is two days after 'Next War begins in'");
        Check(!EggPlan.NextWarDay(war, new[] { 3 }, now.AddDays(16), out start, out day), "EggPlan: a reading older than 15 days is not extrapolated");
        Check(!EggPlan.NextWarDay(null, new[] { 3 }, now, out start, out day) && EggPlan.InWarDay(new ClanWarSnapshot(), new[] { 3 }, now) == null, "EggPlan: no reading, no calendar");

        // when to line up: the usual egg first would end too late, the rarest alone is ready in time
        TimeSpan usual = new TimeSpan(2, 21, 0), rarest = new TimeSpan(4, 12, 0);
        DateTime dayStart = now.AddHours(5);
        Check(EggPlan.TimeToLineUp(now, dayStart, usual, rarest), "EggPlan: 5h before the day, 2h21m + 4h12m would end after it starts: line up now");
        Check(!EggPlan.TimeToLineUp(now, now.AddHours(8), usual, rarest), "EggPlan: 8h before the day there is time for another usual egg first");
        Check(!EggPlan.TimeToLineUp(now, now.AddHours(-1), usual, rarest), "EggPlan: once the day has started there is nothing to line up");
        Check(!EggPlan.TimeToLineUp(now, now.AddHours(1), usual, TimeSpan.FromHours(30)), "EggPlan: an egg that would be ready only near the day's end is not lined up");

        // hatch-time estimates
        var seen = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { { "Legendary", 252 } };
        Check(EggPlan.HatchEstimate("Legendary", seen) == rarest, "EggPlan: a seen hatch time is used as it is");
        Check(EggPlan.HatchEstimate("Epic", seen) == TimeSpan.FromMinutes(126), "EggPlan: an unseen rarity is its base time scaled by the seen hatch speed (240 x 252/480)");
        Check(EggPlan.HatchEstimate("Mythic", null) == TimeSpan.FromMinutes(1920), "EggPlan: nothing seen: the base time");
        Check(EggPlan.RarityOf("[Legendary] Egg") == "Legendary" && EggPlan.Rank("Common") == 0 && EggPlan.Rank("Eternal") == 8, "EggPlan: rarity names and ranks");
    }

    [TestGroup("TasksCoreEggOrder")]
    static void TasksCoreEggOrderTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: core task tests skipped"); return; }
        string[] pages = { "e01-panel.png", "s04.png", "s10.png", "s14.png" };   // the top (Legendary eggs), Epic pets, Rare pets, the end (the Common egg last)
        string e03 = W28 + "e03-egg-tapped.png";
        Frame topWithSlot = EggListFrame(RightEmpty, pages[0]);
        Check(new ScreenClassifier(ocr).Classify(topWithSlot).Id == ScreenId.Pets && Readers.Pets(topWithSlot, ocr).Right.State == SlotState.Empty, "EggOrder fixture: the right slot empty over the W28 list is the Pets tab with an empty slot");
        Rect firstEgg = Readers.EggCells(EggListFrame(RightEmpty, "e01-panel.png"))[0];
        Rect lastEgg = Readers.EggCells(EggListFrame(RightEmpty, "s14.png")).Last();

        // rarest first: to the top, the first egg, its popup's Hatch; the game's own offer (the slot) is not opened
        {
            EggListWorld w = NewEggListWorld(RightEmpty, pages, n => RightEmptyPopup, BothStarted);
            CoreEnv env = NewCore(w.Sim, false, s => s.Eggs.Order = EggOrders.Rarest);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            Check(o.Status == TaskStatus.Done && Count(taps, "Pets.Egg@") == 1 && taps.Contains(EggTapName(firstEgg)) && Count(taps, "EggPopup.Hatch") == 1 && !taps.Contains("Pets.RightSlot"), "Eggs rarest: the first egg of the list is opened and started (" + Compact(taps) + "; " + o.Summary + ")");
            Check(env.Ctx.Knowledge.Eggs != null && env.Ctx.Knowledge.Eggs.Right.State == "hatching" && env.Ctx.Knowledge.Eggs.RarestSeen != null, "Eggs rarest: the slot is hatching and the rarest egg's rarity is remembered (" + (env.Ctx.Knowledge.Eggs == null ? "-" : env.Ctx.Knowledge.Eggs.RarestSeen) + ")");
            TasksSafe("Eggs rarest", env);
        }

        // lowest first: to the end of the list, the last egg
        {
            EggListWorld w = NewEggListWorld(RightEmpty, pages, n => RightEmptyPopup, BothStarted);
            CoreEnv env = NewCore(w.Sim, false, s => s.Eggs.Order = EggOrders.Lowest);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            Check(o.Status == TaskStatus.Done && Count(taps, "Pets.Egg@") == 1 && taps.Contains(EggTapName(lastEgg)) && Count(taps, "EggPopup.Hatch") == 1, "Eggs lowest: the last egg of the list is opened and started (" + Compact(taps) + "; " + o.Summary + ")");
            Check(env.Ctx.Knowledge.Eggs.LowestSeen != null && env.Ctx.Knowledge.Eggs.HatchMinutes.Count > 0, "Eggs lowest: the lowest egg's rarity and hatch time are remembered");
            TasksSafe("Eggs lowest", env);
        }

        // 'only on the war egg days': outside them the slot gets the game's offer
        {
            EggListWorld w = NewEggListWorld(RightEmpty, pages, n => RightEmptyPopup, BothStarted, RightEmptyPopup);
            CoreEnv env = NewCore(w.Sim, false, s => { s.Eggs.Order = EggOrders.Lowest; s.Eggs.OrderOnWarDaysOnly = true; });
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = env.Sim.Clock.Now, InWar = true, Day = 1, DayEndsUtc = env.Sim.Clock.Now.AddHours(10) };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            Check(o.Status == TaskStatus.Done && taps.Contains("Pets.RightSlot") && Count(taps, "Pets.Egg@") == 0, "Eggs war days only: on war day 1 the slot's own offer is started (" + Compact(taps) + ")");
        }
        {
            EggListWorld w = NewEggListWorld(RightEmpty, pages, n => RightEmptyPopup, BothStarted, RightEmptyPopup);
            CoreEnv env = NewCore(w.Sim, false, s => { s.Eggs.Order = EggOrders.Lowest; s.Eggs.OrderOnWarDaysOnly = true; });
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = env.Sim.Clock.Now, InWar = true, Day = 3, DayEndsUtc = env.Sim.Clock.Now.AddHours(10) };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            Check(o.Status == TaskStatus.Done && !taps.Contains("Pets.RightSlot") && taps.Contains(EggTapName(lastEgg)), "Eggs war days only: on war day 3 the lowest egg is started (" + Compact(taps) + ")");
        }

        // both slots busy: the list egg's popup says slots full; it is closed with its X and nothing is started
        {
            EggListWorld w = NewEggListWorld(RightEmpty, pages, n => e03, BothStarted);
            CoreEnv env = NewCore(w.Sim, false, s => s.Eggs.Order = EggOrders.Rarest);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            Check(Count(taps, "EggPopup.Hatch") == 0 && Count(taps, "EggPopup.Close") == Count(taps, "Pets.Egg@") && Count(taps, "Pets.Egg@") >= 1 && Count(taps, "Pets.Egg@") <= 2, "Eggs slots full: the popup is closed with its X, Hatch is never pressed (" + Compact(taps) + "; " + o.Status + ")");
            TasksSafe("Eggs slots full", env);
        }

        // no egg in the list: nothing to tap; the empty slot is left for 6 hours
        {
            EggListWorld w = NewEggListWorld(RightEmpty, new[] { "s04.png", "s05.png" }, n => RightEmptyPopup, BothStarted);
            CoreEnv env = NewCore(w.Sim, false, s => s.Eggs.Order = EggOrders.Lowest);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            Check(Count(taps, "Pets.Egg@") == 0 && Count(taps, "EggPopup.") == 0 && env.Ctx.Knowledge.Eggs.NoEggs && o.NextDueUtc.HasValue && o.NextDueUtc.Value <= env.Sim.Clock.Now + EggTask.NoEggsRecheck, "Eggs no list eggs: nothing opened, 'no eggs', a recheck within 6 hours (" + Compact(taps) + "; " + o.Summary + ")");
        }

        // live 2026-11-30: the last eggs are gone. The left slot is Empty and opens nothing when tapped, the right one says Ready!.
        // The Pets list has no egg: that is "no eggs" (no stall), and the right egg is still hatched in the same run
        {
            const string pets = "pets-left-empty", after = "pets-right-hatched";
            CoreSim sim = new CoreSim(pets).Frame(pets, EggListFrame(PetsLeftEmpty, "s04.png")).Frame(after, EggListFrame(RightEmpty, "s04.png"))
                .Link(pets, Catalog.Pets.RightSlot, RightReadyPopup).Link(RightReadyPopup, Catalog.EggPopup.Hatch, RevealC).Link(RightReadyPopup, Catalog.EggPopup.Close, pets)
                .Link(RevealC, Catalog.PetReveal.Dismiss, after)
                .Link(pets, Catalog.Nav.ClosePanel, HomeFrame).Link(after, Catalog.Nav.ClosePanel, HomeFrame);
            Check(Readers.Pets(sim.Capture(), ocr).Left.State == SlotState.Empty && Readers.EggCells(EggListFrame(PetsLeftEmpty, "s04.png")).Count == 0, "Eggs fixture: the left slot is Empty over a page of the list with no egg");
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            Check(o.Status == TaskStatus.Done && o.Attention == null && o.Summary.Contains("No eggs left to start") && Count(taps, "Pets.LeftSlot") == 1 && Count(taps, "EggPopup.Hatch") == 1 && Count(taps, "Pets.Egg@") == 0,
                "Eggs: an empty slot that opens nothing with no egg in the list is 'no eggs', not a stall, and the ready egg is hatched (" + Compact(taps) + "; " + o.Status + ": " + o.Summary + ")");
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Check(e != null && e.NoEggs && o.NextDueUtc.HasValue && o.NextDueUtc.Value <= env.Sim.Clock.Now + EggTask.NoEggsRecheck, "Eggs: no eggs is remembered and the next look is within 6 hours");
            TasksSafe("Eggs (empty slot opens nothing)", env);
        }

        // the same dead tap with an egg in the list: the popup should have opened, so it stays a stall and nothing is pressed
        {
            const string pets = "pets-left-empty-eggs";
            CoreSim sim = new CoreSim(pets).Frame(pets, EggListFrame(PetsLeftEmpty, "e01-panel.png")).Link(pets, Catalog.Nav.ClosePanel, HomeFrame);
            CoreEnv env = NewCore(sim);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            Check(o.Status == TaskStatus.Failed && o.Summary.Contains("Egg flow stalled") && Count(taps, "EggPopup.") == 0 && Count(taps, "Pets.Egg@") == 0 && (env.Ctx.Knowledge.Eggs == null || !env.Ctx.Knowledge.Eggs.NoEggs),
                "Eggs: an empty slot that opens nothing while the list has an egg is still a stall, nothing pressed (" + Compact(taps) + "; " + o.Status + ": " + o.Summary + ")");
        }

        // dry run: the first drag is recorded, nothing is sent
        {
            EggListWorld w = NewEggListWorld(RightEmpty, pages, n => RightEmptyPopup, BothStarted);
            CoreEnv env = NewCore(w.Sim, true, s => s.Eggs.Order = EggOrders.Rarest);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(env.Sim.Inputs.Count == 0 && o.Status != TaskStatus.Done && env.Input.Intended.Count >= 1, "Eggs order dry run: nothing sent (" + env.Input.Intended.Count + " recorded, " + o.Status + ")");
        }

        // the line-up: war day 3 starts in 3 hours. The slot's offer (2h 21m) and then the Legendary (4h 12m) would end after it starts,
        // so the rarest egg goes in now and is noted as lined up for day 3
        {
            EggListWorld w = NewEggListWorld(RightEmpty, pages, n => RightEmptyPopup, BothStarted, RightEmptyPopup);
            CoreEnv env = NewCore(w.Sim, false, s => { s.Eggs.LineUpForWar = true; s.Eggs.WarDays = new List<int> { 3, 5 }; });
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = now, InWar = true, Day = 2, DayEndsUtc = now.AddHours(3) };
            env.Ctx.Knowledge.Eggs = new EggStatus { ObservedUtc = now, RarestSeen = "Legendary", RarestSeenUtc = now, HatchMinutes = new Dictionary<string, double> { { "Legendary", 252 } } };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Check(o.Status == TaskStatus.Done && taps.Contains("Pets.RightSlot") && taps.Contains(EggTapName(firstEgg)) && Count(taps, "EggPopup.Hatch") == 1, "Eggs line-up: the slot's offer is closed and the rarest egg started instead (" + Compact(taps) + ")");
            Check(e.LinedUpForUtc == now.AddHours(3) && e.LinedUpDay == 3 && e.LinedUpSide == 1, "Eggs line-up: noted for war day 3 in the right slot (" + e.LinedUpForUtc + ", day " + e.LinedUpDay + ", side " + e.LinedUpSide + ")");
            Check(o.Summary.Contains("war day 3") && e.Plan.Contains("war day 3"), "Eggs line-up: the summary and the Dashboard say so (" + o.Summary + " | " + e.Plan + ")");
            TasksSafe("Eggs line-up", env);
        }

        // a chosen day is running: the line-up is for the next chosen day (day 3 runs for 3 more hours, day 4 follows)
        {
            EggListWorld w = NewEggListWorld(RightEmpty, pages, n => RightEmptyPopup, BothStarted, RightEmptyPopup);
            CoreEnv env = NewCore(w.Sim, false, s => { s.Eggs.LineUpForWar = true; s.Eggs.WarDays = new List<int> { 3, 4 }; });
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = now, InWar = true, Day = 3, DayEndsUtc = now.AddHours(3) };
            env.Ctx.Knowledge.Eggs = new EggStatus { ObservedUtc = now, RarestSeen = "Legendary", RarestSeenUtc = now, HatchMinutes = new Dictionary<string, double> { { "Legendary", 252 } } };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Check(e.LinedUpDay == 4 && e.LinedUpForUtc == now.AddHours(3) && e.LinedUpSide == 1, "Eggs line-up: while day 3 runs the rarest egg is lined up for day 4 (day " + e.LinedUpDay + ", " + e.LinedUpForUtc + "; " + Compact(NonSwipe(env)) + ")");
        }

        // too early for the line-up: the slot's offer is started as usual
        {
            EggListWorld w = NewEggListWorld(RightEmpty, pages, n => RightEmptyPopup, BothStarted, RightEmptyPopup);
            CoreEnv env = NewCore(w.Sim, false, s => s.Eggs.LineUpForWar = true);
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = now, InWar = true, Day = 2, DayEndsUtc = now.AddHours(12) };
            env.Ctx.Knowledge.Eggs = new EggStatus { ObservedUtc = now, RarestSeen = "Legendary", RarestSeenUtc = now, HatchMinutes = new Dictionary<string, double> { { "Legendary", 252 } } };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            Check(o.Status == TaskStatus.Done && taps.Contains("Pets.RightSlot") && Count(taps, "Pets.Egg@") == 0 && !env.Ctx.Knowledge.Eggs.LinedUpForUtc.HasValue, "Eggs line-up: 12 hours before the day the usual egg is started (" + Compact(taps) + ")");
        }

        // the rarest egg not looked at yet: its popup is opened from the list and closed again (both slots busy, nothing started)
        {
            EggListWorld w = NewEggListWorld(BothStarted, pages, n => e03, BothStarted);
            CoreEnv env = NewCore(w.Sim, false, s => s.Eggs.LineUpForWar = true);
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = now, InWar = true, Day = 1, DayEndsUtc = now.AddHours(20) };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Check(Count(taps, "Pets.Egg@") == 1 && Count(taps, "EggPopup.Close") == 1 && Count(taps, "EggPopup.Hatch") == 0 && e.RarestSeen == "Legendary" && e.HatchMinutes.ContainsKey("Legendary") && Math.Abs(e.HatchMinutes["Legendary"] - 252) < 0.5,
                "Eggs line-up: the rarest egg's popup is read (Legendary, 4h 12m) and closed, nothing started (" + Compact(taps) + ")");
            Check(e.Plan.Contains("Legendary") && e.Plan.Contains("war day 3"), "Eggs line-up: the Dashboard says the Legendary egg will be lined up for war day 3 (" + e.Plan + ")");
            TasksSafe("Eggs rarest peek", env);
        }

        // no war calendar: the line-up waits and says why
        {
            CoreEnv env = NewCore(EggSim(BothStarted), false, s => s.Eggs.LineUpForWar = true);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(Join(env.Taps) == "Nav.ClosePanel" && env.Ctx.Knowledge.Eggs.Plan.Contains("clan war"), "Eggs line-up: without the war's calendar nothing extra is tapped and the Dashboard says it needs the clan war reading (" + env.Ctx.Knowledge.Eggs.Plan + ")");
        }

        // a lined-up egg that is ready before its day is kept; the other slot is hatched as usual
        {
            CoreEnv env = NewCore(EggSim(PetsBothReady).Link(PetsBothReady, Catalog.Pets.RightSlot, RightReadyPopup).Link(RightReadyPopup, Catalog.EggPopup.Close, PetsBothReady), false, s => s.Eggs.LineUpForWar = true);
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.Eggs = new EggStatus { ObservedUtc = now, LinedUpSide = 0, LinedUpRarity = "Legendary", LinedUpForUtc = now.AddHours(1), LinedUpDay = 3 };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            Check(!taps.Contains("Pets.LeftSlot") && taps.Contains("Pets.RightSlot") && o.NextDueUtc.HasValue && o.NextDueUtc.Value <= now.AddHours(1).AddMinutes(1), "Eggs held: the lined-up left egg is not hatched before war day 3; the next look is when the day starts (" + Compact(taps) + "; " + o.NextDueUtc + ")");
            Check(env.Ctx.Knowledge.Eggs.LinedUpSide == 0 && env.Ctx.Knowledge.Eggs.LinedUpForUtc == now.AddHours(1), "Eggs held: the line-up is kept");
            TasksSafe("Eggs held", env);
        }

        // the day has started: the lined-up egg is hatched first and the line-up is over
        {
            CoreEnv env = NewCore(EggSim(HomeFrame), false, s => s.Eggs.LineUpForWar = true);
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.Eggs = new EggStatus { ObservedUtc = now, LinedUpSide = 0, LinedUpRarity = "Legendary", LinedUpForUtc = now.AddMinutes(-2), LinedUpDay = 3 };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            Check(o.Status == TaskStatus.Done && taps.Length > 2 && taps[1] == "Pets.LeftSlot" && taps[2] == "EggPopup.Hatch" && !env.Ctx.Knowledge.Eggs.LinedUpForUtc.HasValue && o.Summary.Contains("lined-up"), "Eggs held: once war day 3 starts the lined-up egg is hatched and the line-up ends (" + Compact(taps) + "; " + o.Summary + ")");
        }
    }
}
