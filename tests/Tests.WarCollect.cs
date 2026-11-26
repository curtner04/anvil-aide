using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 0.3.14 (the owner, 2026-11-16: "Yes"): after a war, Anvil Aide presses the blue Collect on the War Rewards popup, once, verified. The blue button after a war
// has not been seen live yet (the owner collected by hand on Monday 2026-11-16), so the "ready" popup here is that Monday capture (w16-war-rewards-ended.png,
// "Rewards collected!") with the white line cleared and a blue Collect painted where the button stands on the running war's popup. Everything that is not
// exactly that stays untouchable. Nothing here touches an emulator.
public static partial class Tests
{
    static readonly Color WcBlue = Color.FromArgb(0, 93, 255), WcPanel = Color.FromArgb(14, 17, 27);

    /// <summary>
    /// A War Rewards popup with the "Rewards collected!" line cleared (to the panel's own dark) and, unless <paramref name="label"/> is null, a button painted
    /// where Collect stands (428..652 x 1328..1416) with a white label. <paramref name="more"/> draws anything else on top.
    /// </summary>
    static Frame WcButton(string file, string label, Color? fill = null, float size = 40f, Action<Graphics> more = null)
    {
        return AnnDraw(GameFrame(file), g =>
        {
            g.FillRectangle(new SolidBrush(WcPanel), 330, 1370, 420, 64);
            if (label != null)
            {
                g.FillRectangle(new SolidBrush(fill ?? WcBlue), 428, 1328, 224, 88);
                using (var font = new Font("Arial", size, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(label, font, Brushes.White, new RectangleF(428, 1328, 224, 88), fmt);
            }
            if (more != null) more(g);
        });
    }

    /// <summary>The popup after a won war with its rewards still waiting: one blue Collect.</summary>
    static Frame WcReady() { return WcButton(W16Rewards, "Collect"); }

    /// <summary>A screen Anvil Aide does not know (what a Collect tap might open: a big reward reveal, a dialog never seen).</summary>
    static Frame WcStrange()
    {
        var bgra = new byte[1080 * 1920 * 4];
        for (int i = 0; i < bgra.Length; i += 4) { bgra[i] = 120; bgra[i + 1] = 40; bgra[i + 2] = 90; bgra[i + 3] = 255; }
        return AnnDraw(new Frame(1080, 1920, bgra), g =>
        {
            g.FillRectangle(Brushes.White, 140, 760, 800, 420);
            using (var font = new Font("Arial", 48f, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("You received!", font, Brushes.Black, 300, 820);
        });
    }

    [TestGroup("WarCollect")]
    static void WarCollectTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the war Collect checks are skipped"); return; }

        // ---- the one button that may be pressed
        Frame ready = WcReady();
        string why = Readers.WarCollectProblem(ready, ocr);
        Check(why == null, "The blue Collect after a won war passes every check (" + why + ")");
        WarRewardsInfo r = Readers.ReadWarRewards(ready, ocr);
        Check(r.Outlook == "won" && r.CollectReady && !r.Collected && !r.CollectIn.HasValue && r.Rewards.Count == 6,
            "...and reads as ready to collect, won, with the six rewards (" + r.Outlook + ", " + r.CollectReady + ", " + r.Collected + ", " + r.Rewards.Count + ")");
        {
            var input = new SafeInput(new FakeDevice(ready), ocr) { DryRun = true };
            InputResult t = input.Tap(Catalog.WarRewards.Collect, ScreenId.WarRewards, "clanWar");
            Check(t.Ok, "Collect is accepted on it (" + t.Reason + ")");
            Check(input.Tap(Catalog.WarRewards.Close, ScreenId.WarRewards, "clanWar").Ok, "...as is the X");
            Check(input.TapManual(540, 1372).Ok, "...and a manual tap on the verified button");
            Check(!input.TapManual(725, 1343).Ok && !input.TapManual(540, 1190).Ok && !input.TapManual(540, 700).Ok && !input.TapManual(300, 1372).Ok && !input.TapManual(820, 1372).Ok,
                "The info i, the rewards, the track and the panel beside the button stay untouchable");
            Check(!input.Tap(Catalog.WarRewards.Collect, ScreenId.WarResults, "clanWar").Ok, "Collect is refused when another screen is expected");
        }
        {
            var noOcr = new SafeInput(new FakeDevice(ready), null) { DryRun = true };
            Check(Readers.WarCollectProblem(ready, null) != null && !noOcr.Tap(Catalog.WarRewards.Collect, ScreenId.WarRewards, "clanWar").Ok && !noOcr.TapManual(540, 1372).Ok,
                "Without text recognition the button cannot be read, so it is never pressed");
        }

        // ---- everything else: never pressed
        Action<string, Frame, string> refused = (label, frame, word) =>
        {
            string reason = Readers.WarCollectProblem(frame, ocr);
            var input = new SafeInput(new FakeDevice(frame), ocr) { DryRun = true };
            InputResult t = input.Tap(Catalog.WarRewards.Collect, ScreenId.WarRewards, "clanWar");
            // a manual tap there is only the Collect button's business on the popup itself (on Home the same spot is Home's own)
            bool manual = new ScreenClassifier(ocr).Classify(frame).Id == ScreenId.WarRewards && input.TapManual(540, 1372).Ok;
            Check(reason != null && (word == null || reason.Contains(word)) && !t.Ok && !manual,
                label + ": Collect is refused (" + (reason ?? "no reason") + "; tap " + (t.Ok ? "accepted" : t.Reason) + (manual ? "; a manual tap was accepted" : "") + ")");
        };
        refused("The running war's grey 'Collect in' button", GameFrame(WarRewardsPng), "not blue");
        refused("The Monday popup, 'Rewards collected!'", GameFrame(W16Rewards), "not blue");
        refused("A blue Collect on the running war's popup ('currently winning')", WcButton(WarRewardsPng, "Collect"), "still running");
        refused("A blue 'Collect in: 4d 15h'", WcButton(W16Rewards, "Collect in: 4d 15h", size: 26f), "time");
        refused("A blue 'Collect 50'", WcButton(W16Rewards, "Collect 50"), null);
        refused("A blue 'Collected'", WcButton(W16Rewards, "Collected"), "collected");
        refused("A blue 'Buy'", WcButton(W16Rewards, "Buy"), "does not read Collect");
        refused("A blue button without a label", WcButton(W16Rewards, ""), "does not read Collect");
        refused("A pink gem on the button", WcButton(W16Rewards, "Collect", more: g => g.FillEllipse(new SolidBrush(Color.FromArgb(235, 60, 150)), 600, 1345, 34, 34)), "pink gem");
        refused("A pink gem beside the button", WcButton(W16Rewards, "Collect", more: g => g.FillEllipse(new SolidBrush(Color.FromArgb(235, 60, 150)), 395, 1355, 24, 24)), "pink gem");
        refused("A second button beside it", WcButton(W16Rewards, "Collect", more: g => g.FillRectangle(new SolidBrush(Color.FromArgb(40, 190, 60)), 780, 1335, 120, 80)), "beside");
        refused("A green Collect", WcButton(W16Rewards, "Collect", Color.FromArgb(40, 190, 60)), "not blue");
        refused("Home", GameFrame("02-home.png"), "not the War Rewards popup");
        refused("A screen Anvil Aide does not know", WcStrange(), "not the War Rewards popup");
    }

    /// <summary>The Monday war (live-w16): the Final Result, Days &amp; Results, Day 6's Result, and the rewards popup as <paramref name="rewards"/>.</summary>
    static WarEnv WcMonday(Frame rewards, Action<AutomationSettings> tweak = null, ClanWarSnapshot known = null, Action<WarSim> setup = null)
    {
        WarSim sim = null;
        sim = new WarSim { PageStart = W16WarFinal };
        sim.Override = st => st == "results" ? W16Results : st == "day" && sim.DayNo == 6 ? W16Day6 : null;
        sim.StateFrames["rewards"] = rewards;
        if (setup != null) setup(sim);
        return WarNewEnv(sim, tweak, known);
    }

    [TestGroup("WarCollectTask")]
    static void WarCollectTaskTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: the war Collect task checks are skipped"); return; }
        Frame ready = WcReady();

        // ---- on (the default): one Collect, "Rewards collected!" follows, the summary names what was collected
        {
            WarEnv e = WcMonday(ready);
            DateTime start = e.Clock.Now;
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            ClanWarSnapshot s = e.Ctx.Knowledge.ClanWar;
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("[HOLD] won 13 : 0") && o.Summary.Contains("Anvil Aide collected the rewards: 265 hammers, 260 tickets, 170 eggshells, 200 potions, 125 keys, 12 vials."),
                "On: the rewards are collected and the summary says what they were (" + o.Status + ": " + o.Summary + ")");
            Check(s != null && s.RewardsCollected && s.CollectedByUs && s.CollectPresses == 1 && s.CollectedUtc.HasValue && s.CollectedUtc.Value >= start && !s.CollectReady && string.IsNullOrEmpty(s.CollectProblem),
                "On: Knowledge says Anvil Aide collected them, with one press and the time");
            string[] taps = WarTapNames(e);
            int at = Array.IndexOf(taps, "WarRewards.Collect");
            Check(taps.Count(n => n == "WarRewards.Collect") == 1 && at > 0 && taps[at - 1] == "ClanWar.Rewards" && at + 1 < taps.Length && taps[at + 1] == "WarRewards.Close",
                "On: Rewards, then one Collect, then the popup's X [" + string.Join(", ", taps) + "]");
            Check(o.NextDueUtc.HasValue && s.NextWarUtc.HasValue && Math.Abs((o.NextDueUtc.Value - s.NextWarUtc.Value - TimeSpan.FromMinutes(5)).TotalSeconds) < 1,
                "On: the next read is five minutes after the next war begins (" + o.NextDueUtc + ")");
            WarAssertOnlySafe("War Collect, on", e, "home", true);

            // the next read of the same war: the popup says "Rewards collected!", nothing is pressed, Anvil Aide is still named as the one who collected
            WarEnv again = WcMonday(GameFrame(W16Rewards), null, s);
            again.Clock.Now = start.AddMinutes(30);
            TaskOutcome o2 = new ClanWarTask().Run(again.Ctx);
            ClanWarSnapshot s2 = again.Ctx.Knowledge.ClanWar;
            Check(o2.Status == TaskStatus.Done && o2.Summary.Contains("Anvil Aide collected the rewards.") && s2.CollectedByUs && s2.CollectPresses == 1 && !WarTapNames(again).Contains("WarRewards.Collect"),
                "The next read: no Collect, and Anvil Aide is still the one who collected (" + o2.Summary + ")");
            WarAssertOnlySafe("War Collect, read again", again);
        }

        // ---- off on the Clan war card: never pressed, the summary says why the rewards wait
        {
            WarEnv e = WcMonday(ready, st => st.ClanWar.CollectRewards = false);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            ClanWarSnapshot s = e.Ctx.Knowledge.ClanWar;
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("The rewards wait to be collected: collecting is off on the Clan war card.") && s.CollectReady && !s.RewardsCollected && s.CollectPresses == 0,
                "Off: no Collect, and the summary says it is off (" + o.Summary + ")");
            Check(o.NextDueUtc.HasValue && s.NextWarUtc.HasValue && o.NextDueUtc.Value > e.Clock.Now.AddHours(2), "Off: no hourly retry (" + o.NextDueUtc + ")");
            WarAssertOnlySafe("War Collect, off", e);
        }

        // ---- the tap does not take (the button stays blue): one press a round, attention, a retry in an hour, never more than two presses for the war
        {
            WarEnv e = WcMonday(ready, null, null, sim => sim.AfterCollect = "rewards");
            DateTime start = e.Clock.Now;
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            ClanWarSnapshot s = e.Ctx.Knowledge.ClanWar;
            Check(o.Status == TaskStatus.Attention && o.Summary.Contains("Collect was pressed, but the button is still blue") && s.CollectPresses == 1 && !s.RewardsCollected && s.CollectReady,
                "Still blue: attention, with what happened (" + o.Status + ": " + o.Summary + ")");
            Check(WarTapNames(e).Count(n => n == "WarRewards.Collect") == 1, "Still blue: one press only");
            Check(o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - (start + ClanWarTask.CollectRetry)).TotalSeconds) < 1, "Still blue: the war is read again in an hour (" + o.NextDueUtc + ")");
            WarAssertOnlySafe("War Collect, still blue", e, "home", true);

            WarEnv e2 = WcMonday(ready, null, s, sim => sim.AfterCollect = "rewards");
            e2.Clock.Now = o.NextDueUtc.Value;
            TaskOutcome o2 = new ClanWarTask().Run(e2.Ctx);
            ClanWarSnapshot s2 = e2.Ctx.Knowledge.ClanWar;
            Check(o2.Status == TaskStatus.Attention && s2.CollectPresses == 2 && WarTapNames(e2).Count(n => n == "WarRewards.Collect") == 1, "Still blue an hour later: the second and last press (" + s2.CollectPresses + ")");
            WarAssertOnlySafe("War Collect, the second press", e2, "home", true);

            WarEnv e3 = WcMonday(ready, null, s2, sim => sim.AfterCollect = "rewards");
            e3.Clock.Now = e2.Clock.Now.AddHours(1);
            TaskOutcome o3 = new ClanWarTask().Run(e3.Ctx);
            ClanWarSnapshot s3 = e3.Ctx.Knowledge.ClanWar;
            Check(!WarTapNames(e3).Contains("WarRewards.Collect") && s3.CollectPresses == 2 && o3.Summary.Contains("Collect was pressed 2 times for this war"),
                "After two presses: never again for this war, and the summary says so (" + o3.Summary + ")");
            Check(o3.NextDueUtc.HasValue && o3.NextDueUtc.Value > e3.Clock.Now.AddHours(2), "After two presses: no more hourly retries (" + o3.NextDueUtc + ")");
            WarAssertOnlySafe("War Collect, no third press", e3);
        }

        // ---- a screen Anvil Aide does not know after the tap: nothing more is pressed, the frame is kept, attention
        {
            WarEnv e = WcMonday(ready, null, null, sim => { sim.AfterCollect = "strange"; sim.StateFrames["strange"] = WcStrange(); });
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            ClanWarSnapshot s = e.Ctx.Knowledge.ClanWar;
            string[] taps = WarTapNames(e);
            Check(taps.Length > 0 && taps[taps.Length - 1] == "WarRewards.Collect", "Unknown after Collect: nothing is tapped after it [" + string.Join(", ", taps) + "]");
            Check(!e.Input.Intended.SkipWhile(i => i.Name != "WarRewards.Collect").Skip(1).Any(), "Unknown after Collect: no input of any kind after it");
            Check(o.Status == TaskStatus.Attention && s.CollectPresses == 1 && !s.RewardsCollected && (s.CollectProblem ?? "").Contains("nothing more was pressed on it"),
                "Unknown after Collect: attention, with what was seen (" + o.Status + ": " + o.Summary + ")");
            WarAssertOnlySafe("War Collect, unknown after", e, "strange", true);
        }

        // ---- a running war never presses Collect, even if the button looks blue
        {
            var sim = new WarSim();
            sim.StateFrames["rewards"] = WcButton(WarRewardsPng, "Collect");
            WarEnv e = WarNewEnv(sim);
            TaskOutcome o = new ClanWarTask().Run(e.Ctx);
            Check(!WarTapNames(e).Contains("WarRewards.Collect") && WarTapNames(e).Contains("ClanWar.Rewards"), "A running war: the rewards are read, Collect is never pressed (" + o.Status + ": " + o.Summary + ")");
            WarAssertOnlySafe("War Collect, a running war", e);
        }
    }
}
