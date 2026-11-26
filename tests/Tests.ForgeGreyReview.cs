using System;
using System.Linq;
using AnvilAide.Game;
using AnvilAide.Vision;

// Review of the widened disabled-button grey (ForgeGeometry.Grey: neutral greys 150..190, was 175 +-8). The widening can only ever ADD grey
// candidates for the bottom button, and only a BLUE located button is tappable, so these tests pin the three ways it could have gone wrong:
// (1) the grey Skip must stay a never-tap InProgress button at every face the range accepts, (2) a grey that is not a button (a decoy blob,
// a face just outside the range, a coloured grey) must never turn a panel into ForgeUpgrade or shift the blue button's box, (3) the edges of
// the range are what the notes say (150 and 190 in, 149 and 191 out, and the face must be neutral).
public static partial class Tests
{
    /// <summary>Neutral grey pixels (any value in lo..hi) inside the button's area turned into one grey value.</summary>
    static Frame ForgeGreyFace(Frame f, int lo, int hi, int to, int dr = 0, int dg = 0, int db = 0)
    {
        return Edited(f, c =>
        {
            byte[] p = c.Bgra;
            for (int y = 1380; y < 1640; y++)
                for (int x = 330; x < 760; x++)
                {
                    int i = (y * c.Width + x) * 4;
                    int r = p[i + 2], g = p[i + 1], b = p[i];
                    if (r >= lo && r <= hi && Math.Abs(r - g) <= 6 && Math.Abs(g - b) <= 6)
                    {
                        p[i + 2] = (byte)Math.Max(0, Math.Min(255, to + dr)); p[i + 1] = (byte)Math.Max(0, Math.Min(255, to + dg)); p[i] = (byte)Math.Max(0, Math.Min(255, to + db));
                    }
                }
        });
    }

    [TestGroup("ForgeGreyReview")]
    static void ForgeGreyReviewTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the forge grey review tests are skipped"); return; }
        var classifier = new ScreenClassifier(ocr);
        Frame live = Capture("w5-forge-tierup-grey.png");      // grey Tier Up (163), red price
        Frame skip = Capture("80-forge-level-panel.png");      // grey Skip (175) with a gem price

        // ---- (1) the grey Skip is InProgress / Skip / gem / never actionable at every face the range accepts, and the classifier never calls it ForgeUpgrade
        foreach (int face in new[] { 150, 163, 175, 190 })
        {
            Frame f = ForgeGreyFace(skip, 165, 185, face);
            ForgePanelInfo i = Readers.ForgePanel(f, ocr);
            Check(i.State == ForgePanelState.InProgress && i.ActionKind == ForgeLabelKind.Skip && i.Gem && i.ActionGrey && !i.ActionBlue && !i.Actionable,
                "A gem-priced Skip with a grey " + face + " face is InProgress / Skip / gem, never actionable (" + i.State + ", " + i.ActionKind + ")");
            Classification c = classifier.Classify(f);
            Check(c.Id == ScreenId.ForgePanel && c.Button.IsEmpty, "...and its screen is ForgePanel with no located button (" + c + ")");
        }

        // ---- (3) the range's edges: 149 and 191 are not found (the panel stays Unknown, nothing is tapped), and a coloured grey is not a neutral one
        foreach (int face in new[] { 149, 191 })
        {
            ForgePanelInfo i = Readers.ForgePanel(ForgeGreyFace(live, 160, 166, face), ocr);
            Check(i.State == ForgePanelState.Unknown && !i.Actionable && !i.ActionGrey && i.Action.IsEmpty, "A Tier Up face of " + face + " is outside the grey range: no button, Unknown (" + i.State + ")");
        }
        foreach (int face in new[] { 150, 190 })
        {
            ForgePanelInfo i = Readers.ForgePanel(ForgeGreyFace(live, 160, 166, face), ocr);
            Check(i.State == ForgePanelState.Disabled && i.ActionKind == ForgeLabelKind.TierUp && !i.Actionable, "A Tier Up face of " + face + " is inside the grey range: Disabled, not actionable (" + i.State + ")");
        }
        {
            // a warm / cool grey (10 apart) is not neutral: not a button face
            ForgePanelInfo warm = Readers.ForgePanel(ForgeGreyFace(live, 160, 166, 170, 10, 0, -10), ocr);
            Check(warm.State == ForgePanelState.Unknown && warm.Action.IsEmpty, "A coloured grey face (170,170,160 tint) is not a button face (" + warm.State + ")");
        }

        // ---- (2) a grey blob that is not the button never makes a ForgeUpgrade screen and never moves the blue button's box
        Frame tier = FgTier(1);
        Classification plain = classifier.Classify(tier);
        Check(plain.Id == ScreenId.ForgeUpgrade && !plain.Button.IsEmpty, "The blue Tier Up without a decoy is ForgeUpgrade (" + plain + ")");
        // A grey blob bigger than the blue button's own area (only possible by covering the button: there is no room beside it) wins the
        // "bigger blob" rule and the panel fails closed (ForgePanel, nothing located); the widened range does not change that either way.
        {
            Frame over = Edited(tier, f => f.Fill(new Rect(380, 1500, 320, 136), 163, 163, 163));
            Classification cb = classifier.Classify(over);
            ForgePanelInfo io = Readers.ForgePanel(over, ocr);
            Check(cb.Id == ScreenId.ForgePanel && cb.Button.IsEmpty && !io.Actionable && !io.ActionBlue, "A grey blob bigger than what is left of the blue button fails closed (" + cb.Id + " " + cb.Button + ", " + io.State + ")");
        }
        // a grey sheet over the blue button leaves no blue button: never ForgeUpgrade, never actionable, no located button
        foreach (int grey in new[] { 150, 163, 175, 190 })
        {
            Frame sheet = Edited(tier, f => f.Fill(new Rect(360, 1430, 360, 200), (byte)grey, (byte)grey, (byte)grey));
            Classification cs = classifier.Classify(sheet);
            ForgePanelInfo isheet = Readers.ForgePanel(sheet, ocr);
            Check(cs.Id != ScreenId.ForgeUpgrade && cs.Button.IsEmpty && !isheet.Actionable && !isheet.ActionBlue, "A grey " + grey + " sheet over the blue Tier Up is never ForgeUpgrade or actionable (" + cs.Id + ", " + isheet.State + ")");
        }
        // the grey Tier Up with a gem painted on its price: Skip-like, never Disabled-as-crowns-only, never actionable
        {
            Frame gem = FgGem(live, 520, 1555, 20);
            ForgePanelInfo ig = Readers.ForgePanel(gem, ocr);
            Classification cg = classifier.Classify(gem);
            Check(!ig.Actionable && ig.Gem && ig.State != ForgePanelState.Disabled && cg.Id == ScreenId.ForgePanel, "A gem on the grey Tier Up is not the crown-only Disabled state (" + ig.State + ", gem " + ig.Gem + ")");
        }
    }
}
