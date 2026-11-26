using System;
using System.Linq;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// Live 2026-11-05 22:04, the first real forge upgrade: Level 20 was claimed and 3 of 10 tier blocks were bought with crowns; the 4th
// ("Tier Up 131k" in red) is unaffordable with 99.6k, so the button turned GREY - a darker grey (163,163,163) than the grey Skip
// (175,175,175). The reader did not find that button, read the panel as unknown, and the run ended in Attention although the third
// press had worked (research\captures\w5-forge-tierup-grey.png is the frame AA saved). Every later visit would have raised the same
// Attention instead of waiting for crowns.
public static partial class Tests
{
    [TestGroup("ForgeLiveGrey")]
    static void ForgeLiveGreyTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the live grey Tier Up tests are skipped"); return; }
        Frame grey = Capture("w5-forge-tierup-grey.png");

        // ---- the reader
        ForgePanelInfo info = Readers.ForgePanel(grey, ocr);
        Check(info.State == ForgePanelState.Disabled, "Live grey Tier Up: the panel reads Disabled (not enough crowns), not unknown (" + info.State + "; " + string.Join("; ", info.Notes) + ")");
        Check(info.Level == 20 && info.NextLevel == 21, "...Level 20 > Level 21 (" + info.Level + " > " + info.NextLevel + ")");
        Check(info.TierFilled == 3 && info.TierTotal == 10, "...3 of 10 tier blocks (" + info.TierFilled + "/" + info.TierTotal + ")");
        Check(info.Crowns == 99600, "...99.6k crowns (" + info.Crowns + ")");
        Check(info.ActionGrey && !info.ActionBlue && info.ActionKind == ForgeLabelKind.TierUp && !info.Actionable && !info.Gem, "...a grey Tier Up button, nothing actionable, no gem");
        Check(!info.Price.HasValue || info.Price.Value == 131000, "...the red price, when it is read, is 131k (" + info.Price + ")");
        var c = new ScreenClassifier(ocr).Classify(grey);
        Check(c.Id == ScreenId.ForgePanel, "...and the screen is ForgePanel (Close only), never ForgeUpgrade (" + c + ")");

        // the grey Skip still reads as before
        ForgePanelInfo skip = Readers.ForgePanel(Capture("80-forge-level-panel.png"), ocr);
        Check(skip.State == ForgePanelState.InProgress && skip.ActionKind == ForgeLabelKind.Skip && skip.Gem, "The grey Skip (175) still reads InProgress / Skip / gem (" + skip.State + ")");

        // ---- the task on that panel: nothing pressed, wait for crowns
        {
            ForgeWorld w = ForgeRun("home", "liveGrey", sim => { sim.Frame("liveGrey", grey); sim.Link("liveGrey", FgClose, "home"); });
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            DateTime now = w.Sim.Clock.Now;
            Check(o.Status == TaskStatus.NothingToDo && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - (now + ForgeUpgradeTask.BlockedRecheck)).TotalMinutes) < 2,
                "Not enough crowns: nothing to do, a look again in 2 h, no Attention (" + o.Status + ": " + o.Summary + ")");
            Check(o.Summary.Contains("Forge level 20"), "...the note names the level (" + o.Summary + ")");
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close" && w.Sim.State == "home", "...only the Forge Level button and the verified close X were tapped, the game is on Home (" + Join(ForgeTaps(w)) + ")");
            ForgeUpgradeStatus k = w.Env.Ctx.Knowledge.ForgeUpgrade;
            Check(k != null && k.State == "waiting" && k.Level == 20 && k.TierFilled == 3 && k.TierTotal == 10, "...knowledge: waiting at level 20 with 3/10 blocks (" + (k == null ? "null" : k.State + " " + k.Level + " " + k.TierFilled + "/" + k.TierTotal) + ")");
            ForgeNeverSkips("live grey Tier Up", w);
        }
    }
}
