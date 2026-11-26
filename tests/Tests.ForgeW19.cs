using System;
using System.IO;
using System.Linq;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// Live 2026-11-19 (research\live-w19\forge-hammers). The forge upgrade said "the next tier block (7/10)'s button is grey and its crown price was not
// read" and "the hammers (4) are not more than the reserve": the grey Tier Up's red "157k" was read by one attempt only, and the Home hammer reader
// took a covered count ("4" for 15,146). The owner: the 4 empty blocks cost 157k x 4, so forging for crowns aims at that total.
public static partial class Tests
{
    static Frame W19(string name) { return Frame.FromPng(Path.Combine(project, "research", "live-w19", "forge-hammers", name + ".png")); }

    [TestGroup("ForgeW19")]
    static void ForgeW19Tests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the live-w19 forge tests are skipped"); return; }

        // ---- the grey Tier Up's red price
        ForgePanelInfo info = Readers.ForgePanel(W19("w19-forge-grey-157k"), ocr);
        Check(info.State == ForgePanelState.Disabled && info.ActionGrey && info.ActionKind == ForgeLabelKind.TierUp && !info.Actionable && !info.Gem,
            "Live w19: a grey Tier Up, nothing actionable, no gem (" + info.State + ", " + info.ActionKind + ")");
        Check(info.Price == 157000 && info.PriceUnitRead, "...the red price is read: 157k (" + info.Price + "; " + string.Join("; ", info.Notes) + ")");
        Check(info.Level == 23 && info.TierFilled == 6 && info.TierTotal == 10 && info.Crowns == 39800, "...level 23, 6/10 blocks, 39.8k crowns (" + info.Level + ", " + info.TierFilled + "/" + info.TierTotal + ", " + info.Crowns + ")");
        Check(ForgeUpgradeTask.EmptyBlocks(info) == 4, "...4 empty blocks are left to buy at that price (" + ForgeUpgradeTask.EmptyBlocks(info) + ")");
        Check(ForgeUpgradeTask.EmptyBlocks(new ForgePanelInfo { ActionKind = ForgeLabelKind.StartUpgrade, TierFilled = 10, TierTotal = 10 }) == 1
            && ForgeUpgradeTask.EmptyBlocks(new ForgePanelInfo { ActionKind = ForgeLabelKind.TierUp }) == 1,
            "A Start Upgrade, or a bar that was not read, counts one block");

        // ---- the hammer count during the game's Auto Forge: a whole count or nothing, never a covered one
        var truth = new[] { ("b02", 14071), ("b04", 14071), ("b13", 14056), ("b25", 14039) };
        foreach (var t in truth)
        {
            HammerInfo h = Readers.Hammers(W19("w19-autoforge-" + t.Item1), ocr);
            Check(h.Count == t.Item2, "Live w19 " + t.Item1 + ": the clean count reads " + t.Item2 + " (" + h.Count + ")");
        }
        foreach (string id in new[] { "b05", "b09", "b10", "b19", "b21", "b26", "b27", "b28", "b29", "b30", "now" })
        {
            HammerInfo h = Readers.Hammers(W19("w19-autoforge-" + id), ocr);
            HammerInfo s = Readers.HammersWhileForging(W19("w19-autoforge-" + id), ocr);
            Check(!h.Count.HasValue && !s.Count.HasValue, "Live w19 " + id + ": a covered count is unreadable, not a number (Home " + h.Count + ", strict " + s.Count + ")");
        }
    }
}
