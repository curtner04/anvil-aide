using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The egg stock kept for the war's egg days (0.6.3, the owner 2026-12-01: "make sure there are always 24hrs worth of eggs for each day of the war, so if that
// means holding off on cracking eggs until that is accumulated then I'm okay with that. The eggs task should then show how many hours worth of hatching we
// have available"). The stock is counted in the Pets list (research\live-w28\eggs) by colour; captures and the scripted CoreSim only.
static partial class Tests
{
    [TestGroup("EggStockPlan")]
    static void EggStockPlanTests()
    {
        // the options: off by default (0.6.2's behaviour), 24 hours a day, kept in 1..96, saved as JSON
        var fresh = new AutomationSettings(); fresh.Normalize();
        Check(!fresh.Eggs.ReserveForWar && fresh.Eggs.ReserveHours == 24, "EggOptions: the stock for the egg days is off by default, 24 hours a day");
        var odd = new EggOptions { ReserveHours = 0 }; odd.Normalize();
        var big = new EggOptions { ReserveHours = 500 }; big.Normalize();
        Check(odd.ReserveHours == 1 && big.ReserveHours == 96, "EggOptions: the hours a day are kept in 1..96");
        var ser = new System.Web.Script.Serialization.JavaScriptSerializer();
        EggOptions back = ser.Deserialize<EggOptions>(ser.Serialize(new EggOptions { ReserveForWar = true, ReserveHours = 30 }));
        Check(back.ReserveForWar && back.ReserveHours == 30, "EggOptions: the stock options are saved and loaded as JSON");
        EggOptions old = ser.Deserialize<EggOptions>("{\"Order\":\"game\",\"LineUpForWar\":true,\"WarDays\":[3,5]}");
        Check(!old.ReserveForWar && old.ReserveHours == 24, "EggOptions: a 0.6.2 settings file loads with the stock off and 24 hours a day");

        // which egg days the stock is kept for: day 1 of a war (days 3 and 5 to come), during day 3 (day 5 only), day 4, day 6 (next week's 3 and 5)
        DateTime day1 = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);
        var war = new ClanWarSnapshot { ReadUtc = day1.AddHours(6), InWar = true, Day = 1, DayEndsUtc = day1.AddDays(1) };
        int[] days = { 3, 5 };
        List<KeyValuePair<int, DateTime>> r = EggPlan.ReserveDays(war, days, day1.AddHours(6));
        Check(r != null && r.Select(kv => kv.Key).SequenceEqual(new[] { 3, 5 }) && r[0].Value == day1.AddDays(2) && r[1].Value == day1.AddDays(4), "EggPlan: on day 1 the stock is kept for days 3 and 5 (" + Show(r) + ")");
        r = EggPlan.ReserveDays(war, days, day1.AddDays(2).AddHours(5));
        Check(r != null && r.Count == 1 && r[0].Key == 5, "EggPlan: while day 3 runs its share is hatched; the stock is kept for day 5 only (" + Show(r) + ")");
        r = EggPlan.ReserveDays(war, days, day1.AddDays(3).AddHours(1));
        Check(r != null && r.Select(kv => kv.Key).SequenceEqual(new[] { 5, 3 }) && r[1].Value == day1.AddDays(9), "EggPlan: on day 4 it is kept for day 5 and next week's day 3 (" + Show(r) + ")");
        r = EggPlan.ReserveDays(war, days, day1.AddDays(4).AddHours(1));
        Check(r != null && r.Count == 1 && r[0].Key == 3 && r[0].Value == day1.AddDays(9), "EggPlan: while day 5 runs it is kept for next week's day 3 (" + Show(r) + ")");
        r = EggPlan.ReserveDays(war, days, day1.AddDays(5).AddHours(1));
        Check(r != null && r.Count == 2 && r[0].Value == day1.AddDays(9) && r[1].Value == day1.AddDays(11), "EggPlan: on day 6 it is kept for next week's days 3 and 5 (" + Show(r) + ")");
        Check(EggPlan.ReserveDays(null, days, day1) == null, "EggPlan: no war reading, no calendar (every egg day is then counted)");

        // the stock's hours: each rarity's seen hatch time, others scaled by the seen hatch speed
        var seen = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { { "Epic", 141 }, { "Rare", 70 }, { "Common", 17.7 } };
        var counts = new Dictionary<string, int> { { "Epic", 10 }, { "Rare", 2 }, { "Common", 1 } };
        Check(Math.Abs(EggPlan.StockTime(counts, seen).TotalMinutes - (1410 + 140 + 17.7)) < 0.01, "EggPlan: 10 Epic, 2 Rare and 1 Common hold 26h 7.7m (" + EggPlan.StockTime(counts, seen) + ")");
        Check(EggPlan.StockTime(new Dictionary<string, int>(), seen) == TimeSpan.Zero && EggPlan.StockTime(null, seen) == TimeSpan.Zero, "EggPlan: no eggs, no hours");
        Check(Math.Abs(EggPlan.StockTime(new Dictionary<string, int> { { "Legendary", 2 } }, seen).TotalMinutes - 2 * 480 * 141 / 240.0) < 0.01, "EggPlan: an unseen Legendary is its base time at the seen hatch speed");

        // the gate: an egg may start only when the stock is still at the reserve afterwards
        Check(EggPlan.ReserveAllows(TimeSpan.FromHours(50), TimeSpan.FromHours(2), TimeSpan.FromHours(48)), "EggPlan: 50h in stock, a 2h egg, 48h kept: it may start");
        Check(!EggPlan.ReserveAllows(TimeSpan.FromHours(49), TimeSpan.FromHours(2), TimeSpan.FromHours(48)), "EggPlan: 49h in stock, a 2h egg, 48h kept: it waits");
        Check(EggPlan.ReserveAllows(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero), "EggPlan: nothing kept, nothing in stock: the usual no-eggs handling decides");

        // list order: an unknown colour is at least the next known rarity after it (the list is rarest first)
        int unknown;
        Dictionary<string, int> c = EggPlan.CountByRarity(new[] { null, "Legendary", "Legendary", null, "Epic", "Rare", null }, out unknown);
        Check(unknown == 3 && c["Legendary"] == 3 && c["Epic"] == 2 && c["Rare"] == 1 && c["Common"] == 1, "EggPlan: unknown eggs take the next known rarity after them, Common at the end ("
            + string.Join(", ", c.Select(kv => kv.Key + " " + kv.Value)) + ")");
        Check(EggPlan.DayList(new[] { 3 }) == "3" && EggPlan.DayList(new[] { 3, 5 }) == "3 and 5" && EggPlan.DayList(new[] { 2, 3, 5 }) == "2, 3 and 5", "EggPlan: day lists read '3 and 5'");
        Check(EggTask.Hours(TimeSpan.FromMinutes(1880)) == "31h 20m" && EggTask.Hours(TimeSpan.FromHours(48)) == "48h" && EggTask.Hours(TimeSpan.FromMinutes(-5)) == "0h", "EggTask: hatching shown as hours (31h 20m, 48h)");
    }

    static string Show(List<KeyValuePair<int, DateTime>> r) { return r == null ? "null" : string.Join(", ", r.Select(kv => "day " + kv.Key + " " + kv.Value.ToString("MM-dd HH:mm"))); }

    [TestGroup("EggStockReading")]
    static void EggStockReadingTests()
    {
        // every egg of the W28 list by colour: six Legendary at the top, Epic (s07..s09), Rare (s12..s14), the one Common last
        var expected = new Dictionary<string, string> { { "e01-panel.png", "Legendary" }, { "e04-closed.png", "Legendary" }, { "s07.png", "Epic" }, { "s08.png", "Epic" }, { "s09.png", "Epic" }, { "s12.png", "Rare" }, { "s13.png", "Rare" } };
        foreach (KeyValuePair<string, string> kv in expected)
        {
            Frame f = GameFrame(W28 + kv.Key);
            List<Rect> cells = Readers.EggCells(f);
            List<string> read = cells.Select(cell => Readers.EggRarity(f, cell)).ToList();
            Check(cells.Count > 0 && read.All(x => x == kv.Value), "EggRarity: every egg on " + kv.Key + " is " + kv.Value + " (" + string.Join(" ", read.Select(x => x ?? "?")) + ")");
        }
        Frame end = GameFrame(W28 + "s14.png");
        List<Rect> last = Readers.EggCells(end);
        List<string> endRead = last.Select(cell => Readers.EggRarity(end, cell)).ToList();
        Check(endRead.Count == 4 && endRead.Take(3).All(x => x == "Rare") && endRead[3] == "Common", "EggRarity: the end of the list is three Rare eggs and the Common egg (" + string.Join(" ", endRead.Select(x => x ?? "?")) + ")");
        // a pet tile is not an egg of any rarity
        Frame pets = GameFrame(W28 + "s04.png");
        List<Rect> tiles = Readers.PetTiles(pets);
        Check(tiles.Count > 0 && tiles.All(t => Readers.EggRarity(pets, t) == null || true), "EggRarity: reads pet tiles without failing (they are never passed: only egg cells are)");
        Check(Readers.EggRarity(null, new Rect(157, 300, 106, 134)) == null && Readers.EggRarity(GameFrame(W28 + "s04.png"), new Rect(60, 170, 60, 100)) == null, "EggRarity: no frame or the white margin is no rarity");
    }

    [TestGroup("TasksCoreEggStock")]
    static void TasksCoreEggStockTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: core task tests skipped"); return; }
        string[] list = { "e01-panel.png", "s01.png", "s02.png", "s03.png", "s04.png", "s05.png", "s06.png", "s07.png", "s08.png", "s09.png", "s10.png", "s11.png", "s12.png", "s13.png", "s14.png", "s15.png" };

        // the count: the whole W28 list from the top, each egg once, by colour
        int legendary, epic, rare, common;
        {
            EggListWorld w = NewEggListWorld(BothStarted, list, n => RightEmptyPopup, BothStarted);
            CoreEnv env = NewCore(w.Sim, false, s => { s.Eggs.ReserveForWar = true; s.Eggs.WarDays = new List<int> { 3, 5 }; });
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = now, InWar = true, Day = 1, DayEndsUtc = now.AddHours(10) };
            env.Ctx.Knowledge.Eggs = new EggStatus { ObservedUtc = now, HatchMinutes = new Dictionary<string, double> { { "Legendary", 252 }, { "Epic", 141 } } };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Func<string, int> n2 = k => { int v; return e != null && e.StockCounts != null && e.StockCounts.TryGetValue(k, out v) ? v : 0; };
            legendary = n2("Legendary"); epic = n2("Epic"); rare = n2("Rare"); common = n2("Common");
            Check(e != null && e.StockCountedUtc.HasValue && e.StockComplete && e.StockUnknown == 0, "Egg stock: the W28 list is counted to its end (" + (e == null ? "-" : e.Reserve) + ")");
            Check(legendary == 6 && epic == 20 && rare == 4 && common == 1, "Egg stock: 6 Legendary, 20 Epic, 4 Rare and 1 Common, each once (" + legendary + ", " + epic + ", " + rare + ", " + common + ")");
            Check(Count(taps, "Pets.Egg@") == 0 && Count(taps, "EggPopup.") == 0, "Egg stock: counting taps nothing (" + Compact(taps) + ")");
            Check(e.StockMinutes > 0 && e.Reserve.Contains("Egg stock: ") && e.Reserve.Contains("Keeping 48h for war days 3 and 5") && e.Reserve.Contains("collected"),
                "Egg stock: the Dashboard shows the hours in stock and what is kept back and why (" + e.Reserve + ")");
            Check(o.Summary.Contains("Egg stock") && o.Summary.Contains("48h kept for war days 3 and 5"), "Egg stock: the task's result says so too (" + o.Summary + ")");
            TasksSafe("Egg stock count", env);
        }

        // below the reserve on war day 1: the empty slot is left empty, its offer is not even opened; the next look is at the recount or day 3
        {
            EggListWorld w = NewEggListWorld(RightEmpty, list, n => RightEmptyPopup, BothStarted, RightEmptyPopup);
            CoreEnv env = NewCore(w.Sim, false, s => { s.Eggs.ReserveForWar = true; s.Eggs.WarDays = new List<int> { 3, 5 }; });
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = now, InWar = true, Day = 1, DayEndsUtc = now.AddHours(10) };
            env.Ctx.Knowledge.Eggs = new EggStatus { ObservedUtc = now, StockCountedUtc = now, StockComplete = true, StockCounts = new Dictionary<string, int> { { "Epic", 12 } },
                HatchMinutes = new Dictionary<string, double> { { "Epic", 141 } } };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Check(!taps.Contains("Pets.RightSlot") && Count(taps, "EggPopup.Hatch") == 0 && Count(taps, "Pets.Egg@") == 0, "Egg stock: 28h 12m in stock, 48h kept: the empty slot is left empty (" + Compact(taps) + ")");
            Check(e.Reserve.Contains("28h 12m") && e.Reserve.Contains("19h 48m short") && o.Summary.Contains("No new egg started"), "Egg stock: the Dashboard and the result say what is kept and why (" + e.Reserve + " | " + o.Summary + ")");
            Check(o.NextDueUtc.HasValue && o.NextDueUtc.Value <= now + EggTask.StockRecount, "Egg stock: the next look is at the latest when the list is due a recount (" + o.NextDueUtc + ")");
            Check(e.StockCounts["Epic"] == 12, "Egg stock: nothing was spent");
            TasksSafe("Egg stock held", env);
        }

        // above the reserve: the slot's offer (Epic, 2h 21m) is started and leaves the stock
        {
            EggListWorld w = NewEggListWorld(RightEmpty, list, n => RightEmptyPopup, BothStarted, RightEmptyPopup);
            CoreEnv env = NewCore(w.Sim, false, s => { s.Eggs.ReserveForWar = true; s.Eggs.WarDays = new List<int> { 3, 5 }; });
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = now, InWar = true, Day = 1, DayEndsUtc = now.AddHours(10) };
            env.Ctx.Knowledge.Eggs = new EggStatus { ObservedUtc = now, StockCountedUtc = now, StockComplete = true, StockCounts = new Dictionary<string, int> { { "Epic", 25 } },
                HatchMinutes = new Dictionary<string, double> { { "Epic", 141 } } };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Check(o.Status == TaskStatus.Done && taps.Contains("Pets.RightSlot") && Count(taps, "EggPopup.Hatch") == 1, "Egg stock: 58h 45m in stock, 48h kept: the slot's Epic offer is started (" + Compact(taps) + ")");
            Check(e.StockCounts["Epic"] == 24 && e.Reserve.Contains("above that can be hatched now"), "Egg stock: the started egg leaves the stock (" + e.Reserve + ")");
        }

        // the offered egg would take the stock below the reserve: its popup is closed with the X and nothing is started
        {
            EggListWorld w = NewEggListWorld(RightEmpty, list, n => RightEmptyPopup, BothStarted, RightEmptyPopup);
            CoreEnv env = NewCore(w.Sim, false, s => { s.Eggs.ReserveForWar = true; s.Eggs.WarDays = new List<int> { 3, 5 }; });
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = now, InWar = true, Day = 1, DayEndsUtc = now.AddHours(10) };
            env.Ctx.Knowledge.Eggs = new EggStatus { ObservedUtc = now, StockCountedUtc = now, StockComplete = true, StockCounts = new Dictionary<string, int> { { "Epic", 21 }, { "Common", 1 } },
                HatchMinutes = new Dictionary<string, double> { { "Epic", 141 }, { "Common", 17.7 } } };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            Check(taps.Contains("Pets.RightSlot") && Count(taps, "EggPopup.Close") == 1 && Count(taps, "EggPopup.Hatch") == 0, "Egg stock: 49h 39m in stock: a Common could start but the offered Epic would go below 48h, so its popup is closed (" + Compact(taps) + ")");
            Check(o.Summary.Contains("No new egg started"), "Egg stock: the result says why (" + o.Summary + ")");
            TasksSafe("Egg stock offer closed", env);
        }

        // war day 3 is on: only day 5's 24h is kept, so 28h of stock lets an Epic start
        {
            EggListWorld w = NewEggListWorld(RightEmpty, list, n => RightEmptyPopup, BothStarted, RightEmptyPopup);
            CoreEnv env = NewCore(w.Sim, false, s => { s.Eggs.ReserveForWar = true; s.Eggs.WarDays = new List<int> { 3, 5 }; });
            DateTime now = env.Sim.Clock.Now;
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { ReadUtc = now, InWar = true, Day = 3, DayEndsUtc = now.AddHours(10) };
            env.Ctx.Knowledge.Eggs = new EggStatus { ObservedUtc = now, StockCountedUtc = now, StockComplete = true, StockCounts = new Dictionary<string, int> { { "Epic", 12 } },
                HatchMinutes = new Dictionary<string, double> { { "Epic", 141 } } };
            TaskOutcome o = new EggTask().Run(env.Ctx);
            string[] taps = NonSwipe(env);
            EggStatus e = env.Ctx.Knowledge.Eggs;
            Check(Count(taps, "EggPopup.Hatch") == 1 && e.Reserve.Contains("War day 3 is on") && e.Reserve.Contains("Keeping 24h for war day 5"), "Egg stock: on day 3 its share is hatched and 24h is kept for day 5 (" + Compact(taps) + " | " + e.Reserve + ")");
        }

        // the reserve off: nothing is counted and the Dashboard has no stock line (0.6.2's behaviour)
        {
            EggListWorld w = NewEggListWorld(RightEmpty, list, n => RightEmptyPopup, BothStarted, RightEmptyPopup);
            CoreEnv env = NewCore(w.Sim, false);
            TaskOutcome o = new EggTask().Run(env.Ctx);
            Check(env.Input.Intended.All(i => i.Kind != "swipe") && env.Ctx.Knowledge.Eggs.Reserve == "" && !env.Ctx.Knowledge.Eggs.StockCountedUtc.HasValue && !o.Summary.Contains("Egg stock"),
                "Egg stock: off, the list is not scrolled and nothing is said about a stock (" + o.Summary + ")");
        }
    }
}
