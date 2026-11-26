using System;
using AnvilAide.Game;
using AnvilAide.Vision;

// The forge panel after the game's 2026-11 update (live 2026-11-18 08:22, research\live-w17\w18-forge-complete-upgrade.png): the probability table has
// thirteen tiers (Heroic, Infinite and Eternal were added) and scrolls inside the panel, so its first rows (Primitive, Medieval) are out of view and
// Early-Modern is cut at the top. 0.3.21 looked for grey, blue, green, yellow, red as the first five rows, did not find the panel, and stopped with
// "the forge panel did not open". The panel shows "Upgrade in progress.... Complete" and the blue Upgrade (claim) button.
public static partial class Tests
{
    const string W18ForgeComplete = "W17:w18-forge-complete-upgrade.png";

    [TestGroup("ForgeThirteenTiers")]
    static void ForgeThirteenTiersTests()
    {
        Frame frame = GameFrame(W18ForgeComplete);
        var facts = new FrameFacts(frame, null);
        ForgeGeometry g = ForgeGeometry.Find(frame, facts.CloseButtonY);
        Check(g != null && g.TableRows >= 10, "the scrolled thirteen-tier table is found (" + (g == null ? "none" : g.TableRows + " rows, " + g.TableTop + ".." + g.TableBottom) + ")");
        if (g != null)
        {
            Check(g.TableTop >= 490 && g.TableTop <= 510, "the table's top is the scroll clip, the cut Early-Modern row (" + g.TableTop + ")");
            Check(g.TableBottom >= 1230 && g.TableBottom <= 1250, "the table ends under Eternal (" + g.TableBottom + ")");
            Check(g.HasAction && g.ActionBlue && g.Action.Y > 1400 && g.Action.Bottom < 1680, "the Upgrade button is located under the bar, not on a table row (" + g.Action + ")");
        }

        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: the rest is skipped)"); return; }
        Classification c = new ScreenClassifier(GameOcr()).Classify(frame);
        Check(c.Id == ScreenId.ForgeUpgrade && c.Confidence >= ScreenClassifier.Trusted, "the live capture is ForgeUpgrade (" + c + ")");
        ForgePanelInfo info = Readers.ForgePanel(frame, GameOcr());
        Check(info.State == ForgePanelState.Complete, "the panel reads Complete (" + info.State + ")");
        Check(info.Level == 22, "the level reads 22 (" + info.Level + ")");
    }
}
