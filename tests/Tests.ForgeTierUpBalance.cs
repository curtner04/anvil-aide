using System;
using AnvilAide.Game;
using AnvilAide.Vision;

// The forge level panel at level 27 (live 2026-12-06 18:12, research\live-w49\forge\w49-forge-tierup-726k.png): ten empty tier blocks and a blue
// Tier Up for 185k crowns, with the balance 726k shown in the panel under "Forging probabilities". 0.6.16 did not read that balance and stopped with
// "the crown balance in the panel was not read, so a Tier Up cannot be checked against your crowns".
public static partial class Tests
{
    const string W49ForgeTierUp = "W49F:w49-forge-tierup-726k.png";

    [TestGroup("ForgeTierUpBalance")]
    static void ForgeTierUpBalanceTests()
    {
        Frame frame = GameFrame(W49ForgeTierUp);
        // The pill sits on the white panel: only the light ink ON the dark pill is glyphs, so "726k" is four glyphs and a "126k" reading is contradicted.
        var box = new Rect(372, 317, 131, 111);
        var glyphs = Readers.ShownGlyphs(frame, box);
        Check(glyphs != null && glyphs.Count == 4, "the panel balance '726k' is four glyphs, not the white panel around the pill (" + (glyphs == null ? "none" : string.Join(" | ", glyphs)) + ")");
        Check(Readers.SevensAndOnesContradicted("126k", glyphs) != null, "a '126k' reading is contradicted by the printed 7");
        Check(Readers.SevensAndOnesContradicted("726k", glyphs) == null, "the '726k' reading agrees with the glyphs");
        var vote = Readers.VoteShownAmount(new[] { "126k", "726k", "726k", "726k", "126k" });
        Check(!vote.Read, "without the glyph check, two '126k' readings still contest the balance (the vote is not loosened)");

        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: the rest is skipped)"); return; }
        Classification c = new ScreenClassifier(GameOcr()).Classify(frame);
        Check(c.Id == ScreenId.ForgeUpgrade && c.Confidence >= ScreenClassifier.Trusted, "the live capture is ForgeUpgrade (" + c + ")");
        ForgePanelInfo info = Readers.ForgePanel(frame, GameOcr());
        string notes = string.Join("; ", info.Notes);
        Check(info.State == ForgePanelState.TierUp, "the panel reads Tier Up (" + info.State + "; " + notes + ")");
        Check(info.ActionKind == ForgeLabelKind.TierUp && info.Actionable, "the blue Tier Up button is actionable (" + info.ActionKind + ")");
        Check(info.CrownIcon && info.Price == 185000, "the price reads 185k crowns (" + info.Price + ", icon " + info.CrownIcon + ")");
        Check(info.Crowns == 726000 && info.CrownsUnitRead, "the panel's crown balance reads 726k (" + info.Crowns + "; " + notes + ")");
        Check(info.CrownsLow.HasValue && info.CrownsLow.Value >= 725000 && info.CrownsLow.Value <= 726000, "the balance's low end is 725k..726k (" + info.CrownsLow + ")");
        Check(info.TierFilled == 0 && info.TierTotal == 10, "the tier blocks read 0/10 (" + info.TierFilled + "/" + info.TierTotal + ")");
        Check(info.Level == 27, "the level reads 27 (" + info.Level + ")");
    }
}
