using System;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 2026-11-11 (research\live-w11): in this game version Equip does not close the forged-item popup. The new item becomes "Equipped" (still marked
// NEW!), the replaced item moves to the lower card with Sell / Equip, and target items can queue (the next popup follows a Sell at once). Auto forge
// gear has to sell the replaced item (the owner: "This is green so it should just be equipped. and the old item sold.") without deciding it again, and
// has to decide the queued items one by one. The equipped card "[Quantum] Void Necklace" (blue on white) was not read by any OCR attempt, which
// stopped the run: the name is read with its own crop and ink pass now, and it is not needed to decide.
public static partial class Tests
{
    static Frame W11(string name) { return Frame.FromPng(Path.Combine(project, "research", "live-w11", name + ".png")); }

    static string W11Card(ItemCard c)
    {
        return c == null ? "null" : c.Name + "|" + c.PrimaryStat + " " + c.PrimaryValue + "|new " + c.IsNew + "|" + string.Join(",", c.Stats.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value));
    }

    /// <summary>The live queue as a scripted game: popup 1 -> Equip -> swapped 1 -> Sell -> popup 2 -> Equip -> swapped 2 -> Sell -> popup 3 -> Sell -> Home.</summary>
    static BattSim W11Sim(string start, Frame q1 = null)
    {
        var sim = new BattSim(BHome).Standard();
        sim.Register("q1", q1 ?? W11("w11-forged-popup-queue-1")).Register("s1", W11("w11-after-equip-swap"))
           .Register("q2", W11("w11-forged-popup-queue-2")).Register("s2", W11("w11-after-equip-swap-power-down")).Register("q3", W11("w11-forged-popup-queue-3"));
        sim.Link("q1", "ForgedItem.Equip", "s1").Link("s1", "ForgedItem.Sell", "q2").Link("q2", "ForgedItem.Equip", "s2").Link("s2", "ForgedItem.Sell", "q3").Link("q3", "ForgedItem.Sell", BHome);
        sim.Link("q1", "ForgedItem.Sell", "q2").Link("q2", "ForgedItem.Sell", BHome).Link("s1", "ForgedItem.Equip", "q1").Link("s2", "ForgedItem.Equip", "q2");
        sim.Jump(start);
        return sim;
    }

    static BattEnv W11Env(BattSim sim, out ForgeTask task, Action<StatCard> own = null)
    {
        BattEnv env = BattNewEnv(sim, s => { s.Forge.Compare = true; s.Forge.AutoForgeGear = true; s.Forge.ReserveHammers = 100; }, new[] { "forge", "forge-decision" });
        env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
        if (own != null) own(env.Ctx.Knowledge.OwnCard);
        task = new ForgeTask { HammerReader = (f, o) => new HammerInfo { Count = 15000, Confidence = 1 }, PowerReader = (f, o) => null };
        return env;
    }

    [TestGroup("ForgeSwapLive11")]
    static void ForgeSwapLive11Tests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the live swap tests are skipped"); return; }

        // ---- the reader on the live captures
        ForgedItemInfo q1 = Readers.ForgedItem(W11("w11-forged-popup-queue-1"), ocr);
        Check(q1.Confidence >= 1 && q1.Equipped.PrimaryValue == 852000 && q1.New.PrimaryValue == 5.91e6 && q1.New.IsNew && !q1.Equipped.IsNew && !BattleGear.LooksSwapped(q1),
            "Popup 1 (Gamma Collar worn, Void Necklace new): read completely, the NEW mark is on the lower card (" + W11Card(q1.Equipped) + " / " + W11Card(q1.New) + "; " + string.Join("; ", q1.Notes) + ")");
        Check(q1.New.Name == "Void Necklace" && q1.New.Age == "Quantum" && q1.Equipped.Name == "Gamma Collar" && q1.Equipped.Age == "Interstellar", "...with both names from their own crops ('" + q1.Equipped.Name + "', '" + q1.New.Name + "')");

        ForgedItemInfo s1 = Readers.ForgedItem(W11("w11-after-equip-swap"), ocr);
        Check(s1.Confidence >= 1 && s1.Equipped.Name == "Void Necklace" && s1.Equipped.Age == "Quantum", "The swapped popup: the equipped card's blue Quantum name is read now (" + s1.Equipped.Age + " / " + s1.Equipped.Name + ", confidence " + s1.Confidence + ", " + string.Join("; ", s1.Notes) + ")");
        Check(s1.Equipped.PrimaryValue == 5.91e6 && s1.New.PrimaryValue == 852000 && s1.Equipped.IsNew && !s1.New.IsNew && BattleGear.LooksSwapped(s1), "...the new item is the equipped one (NEW!), the old one is on the lower card: it looks swapped");
        Check(BattleGear.SwapMismatch(q1, s1) == null, "...and it is the swap of popup 1 (" + BattleGear.SwapMismatch(q1, s1) + ")");

        ForgedItemInfo q2 = Readers.ForgedItem(W11("w11-forged-popup-queue-2"), ocr), s2 = Readers.ForgedItem(W11("w11-after-equip-swap-power-down"), ocr), q3 = Readers.ForgedItem(W11("w11-forged-popup-queue-3"), ocr);
        Check(BattleGear.SwapMismatch(q2, s2) == null && !BattleGear.LooksSwapped(q2) && !BattleGear.LooksSwapped(q3), "Popup 2 and its swap match too; the queued popups do not look swapped (" + BattleGear.SwapMismatch(q2, s2) + ")");
        Check(BattleGear.SwapMismatch(q1, s2) != null && BattleGear.SwapMismatch(q2, s1) != null && BattleGear.SwapMismatch(null, s1) != null, "A swap never matches another popup's items, or no popup at all");
        Check(!BattleGear.SamePopup(q1, q2) && BattleGear.SamePopup(q1, q1) && !BattleGear.SamePopup(q1, s1), "Popup 1, popup 2 and the swapped popup are told apart by their items");

        // ---- a card without a readable name is decided on its numbers
        {
            Frame wiped = W11("w11-after-equip-swap");
            wiped.Fill(new Rect(380, 950, 520, 45), 255, 255, 255);
            ForgedItemInfo n = Readers.ForgedItem(wiped, ocr);
            Check(n.Confidence >= 1 && n.Equipped.PrimaryStat == "Damage" && n.Equipped.PrimaryValue == 5.91e6 && n.Equipped.Stats.Count == 2 && BattleGear.Readable(n),
                "A card whose name line is gone is still complete: stat, value and both substats decide (confidence " + n.Confidence + ")");
            Check(n.Equipped.Name == Readers.UnnamedEquipped && n.Notes.Any(x => x.Contains("equipped item name not read")), "...it is called '" + Readers.UnnamedEquipped + "' and the note says so (" + n.Equipped.Name + "; " + string.Join("; ", n.Notes) + ")");
            Check(BattleGear.SwapMismatch(q1, n) == null, "...and the swap is still recognised from the numbers");
        }

        // ---- the live queue, item by item
        {
            BattSim sim = W11Sim("q1");
            ForgeTask task;
            BattEnv env = W11Env(sim, out task);
            TaskOutcome o = task.Run(env.Ctx);
            // popup 1 is better (Equip); popup 2 follows at once and is decided on its own (worse with this own card: Sell)
            Check(env.Names.SequenceEqual(new[] { "ForgedItem.Equip", "ForgedItem.Sell", "ForgedItem.Sell" }),
                "Queue: Equip popup 1, Sell the replaced Gamma Collar, then popup 2 is a new item and is decided on its own (worse: Sell) [" + env.Taken + "] (" + o.Summary + ")");
            Check(sim.Current == BHome && o.Status == TaskStatus.Done && o.LeftForUser == null, "...and the game ends on Home, nothing left for you (" + sim.Current + ", " + o.Status + ", '" + o.LeftForUser + "')");
            Check(o.Summary.StartsWith("Forged 2: equipped Void Necklace") && o.Summary.Contains("sold 2"), "...the summary says what happened (" + o.Summary + ")");
            Check(sim.Taps.SequenceEqual(env.Names), "...every tap was a catalog target (" + string.Join(", ", sim.Taps) + ")");
            var rows = env.History.Read<GearRecord>("gear", 20);
            Check(rows.Count(r => r.Reason != null && r.Reason.StartsWith("sold: sold the replaced Gamma Collar after equipping Void Necklace")) == 1 && rows.Count(r => r.Decision == "equipped") == 1 && rows.Count == 3,
                "The history has the Equip, 'sold the replaced Gamma Collar' and popup 2's own decision (" + string.Join(" | ", rows.Select(r => r.Decision + ": " + r.Reason)) + ")");
            Check(BattleGear.PendingSwap(env.Ctx) == null, "...and no swap is left pending");
            BattAssertSafeForge("Forge swap queue", env);
        }

        // ---- the queue with two Equips (a melee build gains from popup 2 as well): each swapped popup gets its own verified Sell
        {
            BattSim sim = W11Sim("q1");
            sim.Link("s2", "ForgedItem.Sell", BHome);
            ForgeTask task;
            BattEnv env = W11Env(sim, out task, c => c.Weapon = WeaponKind.Melee);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "ForgedItem.Equip", "ForgedItem.Sell", "ForgedItem.Equip", "ForgedItem.Sell" }) && sim.Current == BHome,
                "Two Equips in one queue: Equip, Sell the replaced one, Equip, Sell the replaced one [" + env.Taken + "] (" + o.Summary + ")");
            var rows = env.History.Read<GearRecord>("gear", 20);
            Check(rows.Count(r => r.Reason != null && r.Reason.StartsWith("sold: sold the replaced")) == 2 && o.Summary.StartsWith("Forged 2: equipped") && o.Summary.Contains("sold 2"), "...both replaced items are in the history (" + o.Summary + "; " + string.Join(" | ", rows.Select(r => r.Decision + ": " + r.Reason)) + ")");
        }

        // ---- a popup that queues while the own card is only an estimate is still not decided in a later run
        {
            BattSim sim = W11Sim("q1");
            sim.Link("s1", "ForgedItem.Sell", BHome);
            ForgeTask task;
            BattEnv env = W11Env(sim, out task);
            task.Run(env.Ctx);
            int taps = env.Names.Length;
            env.Clock.Now = env.Clock.Now.AddMinutes(6);
            sim.Jump("q2");
            TaskOutcome again = task.Run(env.Ctx);
            Check(env.Names.Length == taps && sim.Current == "q2" && again.Summary.Contains("estimate"), "A later run does not decide a popup on the estimate an Equip left (" + again.Summary + ")");
        }

        // ---- one item: Equip, the swap, Sell the replaced one, Home
        {
            BattSim sim = W11Sim("q1");
            sim.Link("s1", "ForgedItem.Sell", BHome);
            ForgeTask task;
            BattEnv env = W11Env(sim, out task);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "ForgedItem.Equip", "ForgedItem.Sell" }) && sim.Current == BHome, "Equip, then exactly one Sell on the swapped popup [" + env.Taken + "]");
            Check(o.Summary.Contains("equipped") && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - env.Clock.Now).TotalMinutes - 5) < 0.2, "...and the run stops after the Equip like before: My stats reads the new gear (" + o.Summary + ")");
        }

        // ---- the Void Necklace card without its name: the popup is still decided
        {
            Frame wiped = W11("w11-forged-popup-queue-1");
            wiped.Fill(new Rect(380, 1206, 520, 45), 255, 255, 255);
            BattSim sim = W11Sim("q1", wiped);
            sim.Link("s1", "ForgedItem.Sell", BHome);
            ForgeTask task;
            BattEnv env = W11Env(sim, out task);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "ForgedItem.Equip", "ForgedItem.Sell" }), "A new card without a readable name is decided and equipped, the replaced item sold [" + env.Taken + "] (" + o.Summary + ")");
        }

        // ---- a swapped popup Anvil Aide did not make is never touched
        {
            BattSim sim = W11Sim("s1");
            ForgeTask task;
            BattEnv env = W11Env(sim, out task);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.Length == 0 && sim.Current == "s1" && o.LeftForUser != null && o.LeftForUser.Contains("did not equip"), "A swapped popup with no Equip of ours behind it: nothing tapped, left for you (" + o.LeftForUser + ")");

            sim = W11Sim("s1");
            env = W11Env(sim, out task);
            BattleGear.SetPendingSwap(env.Ctx, q2);   // an Equip on a different item is pending
            o = task.Run(env.Ctx);
            Check(env.Names.Length == 0 && o.LeftForUser != null, "A swapped popup whose items are not the pending Equip's: nothing tapped (" + o.LeftForUser + ")");

            sim = W11Sim("s1");
            env = W11Env(sim, out task);
            BattleGear.SetPendingSwap(env.Ctx, q1);   // the Sell of a swap that was interrupted is finished on the next run
            sim.Link("s1", "ForgedItem.Sell", BHome);
            env.Ctx.PopupOnly = true;
            o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "ForgedItem.Sell" }) && sim.Current == BHome,"A pending swap whose Sell did not happen is finished: one Sell [" + env.Taken + "]");
        }

        // ---- the Sell on the swapped popup is refused when it cannot be verified, and the Equip button is never tapped there
        {
            BattSim sim = W11Sim("q1");
            sim.Link("s1", "ForgedItem.Sell", "s1");   // the popup stays: the run stops, no second tap
            ForgeTask task;
            BattEnv env = W11Env(sim, out task);
            TaskOutcome o = task.Run(env.Ctx);
            Check(env.Names.SequenceEqual(new[] { "ForgedItem.Equip", "ForgedItem.Sell" }) && o.Status == TaskStatus.Blocked && o.LeftForUser != null, "A Sell that leaves the same popup on screen is not repeated [" + env.Taken + "] (" + o.Summary + ")");
        }

        // ---- the passive watch does not compare a swapped popup
        {
            BattEnv env = BattNewEnv(new BattSim(BHome).Standard());
            env.Ctx.Knowledge.OwnCard = BattOwnerCard(env.Clock.Now);
            Frame f = W11("w11-after-equip-swap");
            PassiveResult pr = PassiveWatch.Inspect(env.Ctx, f, new ScreenClassifier(ocr).Classify(f));
            Check(pr.Summary != null && pr.Summary.Contains("just equipped") && env.Ctx.Knowledge.Gear == null, "Passive watch does not compare the swapped popup (" + pr.Summary + ")");
        }
    }
}
