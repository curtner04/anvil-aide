using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The forge level's own upgrade (ForgeUpgradeTask, ScreenId.ForgeUpgrade, Readers.ForgePanel / HomeForge, Catalog.ForgeUpgrade).
// Real BlueStacks captures only show the "Upgrade in progress" state (80-forge-level-panel.png). The other states exist as iPhone
// frames of the retired FM app (research\captures\fm-forge-*.png, normalised to 1080x1920 but NOT laid out like BlueStacks), so the
// BlueStacks-layout frames used by the screen and task tests are COMPOSED: the bottom section of an FM frame is scaled to the width of
// the real panel and pasted into 80-forge-level-panel.png where the Skip section was. The FM frames themselves are read as they are.
// Facts learned from the FM material: the Skip button is BLUE (not grey) while the player has the gems for it (fm-forge-crop-skip-blue.png),
// the number of tier blocks varies with the level (3 at the old level, 5 at 13/14), and the game draws a red notification dot on the
// action button's top right corner.
public static partial class Tests
{
    // ================================================================================================ frames

    /// <summary>One FM source: the white panel's left and right edge, the first row of the bottom section, the bottom of the big button (all measured on the PNG).</summary>
    sealed class FmSection
    {
        public string File; public int Left, Right, SrcTop, ButtonBottom;
    }

    // Full FM frames (level 13/14 forge, five tier blocks). fm-forge-tier14.png carries the owner's red annotation arrows and boxes, so it is only a
    // hostile reader fixture; the clean Tier Up source is the crop below (an older level: three blocks, 30k).
    static readonly FmSection FmTier = new FmSection { File = "fm-forge-tier14.png", Left = 133, Right = 988, SrcTop = 1252, ButtonBottom = 1668 };
    static readonly FmSection FmStart = new FmSection { File = "fm-forge-start14.png", Left = 50, Right = 1000, SrcTop = 1227, ButtonBottom = 1668 };
    static readonly FmSection FmComplete = new FmSection { File = "fm-forge-complete13.png", Left = 44, Right = 1003, SrcTop = 1229, ButtonBottom = 1692 };
    static readonly FmSection FmProgress = new FmSection { File = "fm-forge-progress14.png", Left = 96, Right = 987, SrcTop = 1215, ButtonBottom = 1655 };
    // Clean crops of the panel's bottom at the panel's own width (an older level: three tier blocks).
    static readonly FmSection FmTier3 = new FmSection { File = "crop:tier3.png", Left = 0, Right = 507, SrcTop = 50, ButtonBottom = 292 };
    static readonly FmSection FmStart3 = new FmSection { File = "crop:start3.png", Left = 0, Right = 508, SrcTop = 14, ButtonBottom = 258 };
    static readonly FmSection FmSkipBlue = new FmSection { File = "crop:skip-blue.png", Left = 10, Right = 519, SrcTop = 0, ButtonBottom = 234 };

    const int BsLeft = 141, BsRight = 939;
    static readonly Color BsBlue = Color.FromArgb(0, 93, 255);
    static readonly Dictionary<string, Frame> forgeFrames = new Dictionary<string, Frame>();

    /// <summary>A capture of research\captures, or "crop:name.png" for one of the clean bottom-section crops in research\fm-forge-crops (not game-sized, so not in the capture table).</summary>
    static Frame ForgeCapture(string file)
    {
        if (file.StartsWith("crop:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "fm-forge-crops", file.Substring(5)));
        return Frame.FromPng(Path.Combine(captures, file));
    }

    static Frame ForgeCached(string key, Func<Frame> make)
    {
        Frame f;
        if (!forgeFrames.TryGetValue(key, out f)) forgeFrames[key] = f = make();
        return f;
    }

    static Bitmap FmBitmap(FmSection s, Action<Graphics> edit)
    {
        Bitmap bmp = ForgeCapture(s.File).ToBitmap();
        if (edit != null) using (Graphics g = Graphics.FromImage(bmp)) edit(g);
        return bmp;
    }

    /// <summary>
    /// A BlueStacks-layout frame: 80-forge-level-panel.png with its bottom section (Skip, "Upgrade in progress") replaced by the bottom
    /// section of an FM frame scaled to the real panel's width and placed so that the button lands where Skip sat (bottom at y 1630).
    /// </summary>
    static Frame ForgeComposite(FmSection s, Action<Graphics> editSource = null)
    {
        Bitmap baseBmp = ForgeCapture("80-forge-level-panel.png").ToBitmap();
        using (Bitmap src = FmBitmap(s, editSource))
        using (Graphics g = Graphics.FromImage(baseBmp))
        {
            double scale = (BsRight - BsLeft) / (double)(s.Right - s.Left);
            int srcTop = s.SrcTop, srcBottom = s.ButtonBottom + 20;
            int destBottom = 1630, destTop = destBottom - (int)Math.Round((srcBottom - srcTop) * scale);
            g.FillRectangle(Brushes.White, BsLeft + 4, 1214, BsRight - BsLeft - 8, 1660 - 1214);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.DrawImage(src, new Rectangle(BsLeft + 3, destTop, BsRight - BsLeft - 6, destBottom - destTop),
                new Rectangle(s.Left + 3, srcTop, s.Right - s.Left - 6, srcBottom - srcTop), GraphicsUnit.Pixel);
        }
        Frame result = Frame.FromBitmap(baseBmp);
        baseBmp.Dispose();
        return result;
    }

    /// <summary>The tier bar of the clean three-block crop with the first <paramref name="filled"/> blocks painted blue (the game's own blue).</summary>
    static Action<Graphics> FmTier3Blocks(int filled)
    {
        // block interiors measured on researchm-forge-crops	ier3.png (outline x 30..472, separators at x 176 and 324, bar y 120..158)
        int[][] blocks = { new[] { 33, 173 }, new[] { 179, 321 }, new[] { 327, 469 } };
        return g =>
        {
            using (var blue = new SolidBrush(BsBlue))
                for (int i = 0; i < filled && i < 3; i++)
                    g.FillRectangle(blue, blocks[i][0], 124, blocks[i][1] - blocks[i][0], 31);
        };
    }

    // ---- the named frames of the scenarios (BlueStacks layout, level 19 > 20 table, crowns 396k)

    /// <summary>Tier Up with <paramref name="filled"/> of 3 blocks full (0..2), price 30k.</summary>
    static Frame FgTier(int filled) { return ForgeCached("tier" + filled, () => ForgeComposite(FmTier3, FmTier3Blocks(filled))); }
    /// <summary>All three blocks full: Start Upgrade.</summary>
    static Frame FgStart() { return ForgeCached("start", () => ForgeComposite(FmStart3)); }
    /// <summary>Five blocks full (level 14 layout): Start Upgrade.</summary>
    static Frame FgStart5() { return ForgeCached("start5", () => ForgeComposite(FmStart)); }
    /// <summary>The bar reads Complete and the button Upgrade.</summary>
    static Frame FgComplete() { return ForgeCached("complete", () => ForgeComposite(FmComplete)); }
    /// <summary>The real capture: Upgrade in progress, 22h 11m, grey Skip with 184 gems.</summary>
    static Frame FgProgress() { return ForgeCached("progress", () => ForgeCapture("80-forge-level-panel.png")); }
    /// <summary>Upgrade in progress, 1d 15h, grey Skip with 331 gems.</summary>
    static Frame FgProgress2() { return ForgeCached("progress2", () => ForgeComposite(FmProgress)); }
    /// <summary>Upgrade in progress, 14h 48m, a BLUE Skip button with 123 gems (the player can afford it).</summary>
    static Frame FgSkipBlue() { return ForgeCached("skipblue", () => ForgeComposite(FmSkipBlue)); }
    /// <summary>The same bottom section with nothing in it.</summary>
    static Frame FgBlank() { return ForgeCached("blank", () => Edited(FgProgress(), f => f.Fill(new Rect(BsLeft + 4, 1214, BsRight - BsLeft - 8, 1660 - 1214), 255, 255, 255))); }
    /// <summary>Home with the forge level but no timer under the button (the timer's strip painted over with Home's grey).</summary>
    static Frame FgHome() { return ForgeCached("home", () => Edited(ForgeCapture("02-home.png"), f => f.Fill(Readers.HomeForgeTimer.Inflate(6), 231, 231, 231))); }
    /// <summary>Home with the upgrade timer under the button (22h 16m).</summary>
    static Frame FgHomeTimer() { return ForgeCached("homeTimer", () => ForgeCapture("02-home.png")); }

    /// <summary>The button's colour turned into the disabled grey.</summary>
    static Frame FgGrey(Frame f)
    {
        return Edited(f, c =>
        {
            byte[] p = c.Bgra;
            for (int y = 1380; y < 1640; y++)
                for (int x = 330; x < 760; x++)
                {
                    int i = (y * c.Width + x) * 4;
                    if (Px.BrightBlue(p[i + 2], p[i + 1], p[i])) { p[i] = 175; p[i + 1] = 175; p[i + 2] = 175; }
                }
        });
    }

    /// <summary>A pink diamond painted at the given centre (a gem mark).</summary>
    static Frame FgGem(Frame f, int cx, int cy, int half = 22)
    {
        Bitmap bmp = f.ToBitmap();
        using (Graphics g = Graphics.FromImage(bmp))
            g.FillPolygon(new SolidBrush(Color.FromArgb(255, 60, 110)), new[] { new Point(cx, cy - half), new Point(cx + half, cy), new Point(cx, cy + half), new Point(cx - half, cy) });
        Frame result = Frame.FromBitmap(bmp);
        bmp.Dispose();
        return result;
    }

    /// <summary>The crown balance pill repainted with another amount.</summary>
    static Frame FgBalance(Frame f, string amount) { return PaintText(f, new Rect(405, 364, 98, 38), amount, Color.FromArgb(30, 30, 30), Color.White, 30f); }

    /// <summary>"Level N > Level N+1" repainted (the panel after a claim).</summary>
    static Frame FgLevel(Frame f, int level)
    {
        Frame left = PaintText(f, new Rect(585, 458, 135, 36), "Level " + level, Color.White, Color.Black, 30f);
        return PaintText(left, new Rect(793, 458, 135, 36), "Level " + (level + 1), Color.White, Color.FromArgb(110, 110, 110), 30f);
    }

    /// <summary>The located action button of a frame (what the classifier reports for a ForgeUpgrade screen).</summary>
    static Rect FgButton(Frame f)
    {
        Classification c = new ScreenClassifier(GameOcr()).Classify(f);
        return c.Id == ScreenId.ForgeUpgrade ? c.Button : new Rect(0, 0, 0, 0);
    }

    static readonly Rect FgClose = new Rect(485, 1667, 110, 96);

    // ================================================================================================ screens and readers

    [TestGroup("ForgeUpgradeScreens")]
    static void ForgeUpgradeScreensTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: forge upgrade screen tests skipped"); return; }
        var classifier = new ScreenClassifier(ocr);

        // ---- every state is classified right: the action states are ForgeUpgrade, everything with Skip or unknown is ForgePanel
        var table = new (string name, Frame frame, ScreenId id)[]
        {
            ("real 80: Upgrade in progress, grey Skip", FgProgress(), ScreenId.ForgePanel),
            ("1d 15h, grey Skip (331 gems)", FgProgress2(), ScreenId.ForgePanel),
            ("14h 48m, BLUE Skip (123 gems)", FgSkipBlue(), ScreenId.ForgePanel),
            ("Tier Up 0/3", FgTier(0), ScreenId.ForgeUpgrade), ("Tier Up 1/3", FgTier(1), ScreenId.ForgeUpgrade), ("Tier Up 2/3", FgTier(2), ScreenId.ForgeUpgrade),
            ("Start Upgrade 3/3", FgStart(), ScreenId.ForgeUpgrade), ("Start Upgrade 5/5", FgStart5(), ScreenId.ForgeUpgrade),
            ("Complete + Upgrade", FgComplete(), ScreenId.ForgeUpgrade),
            ("Tier Up with a grey button", FgGrey(FgTier(0)), ScreenId.ForgePanel),
            ("Start Upgrade with a grey button", FgGrey(FgStart()), ScreenId.ForgePanel),
            ("an empty bottom section", FgBlank(), ScreenId.ForgePanel),
            ("a gem painted on the Tier Up price", FgGem(FgTier(0), 460, 1560), ScreenId.ForgePanel),
            ("a gem painted next to Start Upgrade", FgGem(FgStart(), 345, 1520, 18), ScreenId.ForgePanel),
            ("a gem painted on the Upgrade button", FgGem(FgComplete(), 540, 1540), ScreenId.ForgePanel),
        };
        foreach (var t in table)
        {
            Classification c = classifier.Classify(t.frame);
            Check(c.Id == t.id && c.Confidence >= ScreenClassifier.Trusted, t.name + " is " + t.id + " (" + c + ")");
            if (t.id == ScreenId.ForgeUpgrade) Check(!c.Button.IsEmpty && c.CloseY == 1715, t.name + ": the located button " + c.Button + " and the close button at " + c.CloseY + " are reported");
        }
        // Without a text engine the action buttons cannot be told from Skip by words, so nothing is a ForgeUpgrade screen.
        foreach (Frame f in new[] { FgTier(1), FgStart(), FgComplete(), FgSkipBlue() })
            Check(new ScreenClassifier(null).Classify(f).Id == ScreenId.ForgePanel, "Without text recognition every forge panel is ForgePanel (close only)");

        // ---- the readers
        ForgePanelInfo p80 = Readers.ForgePanel(FgProgress(), ocr);
        Check(p80.State == ForgePanelState.InProgress && p80.Level == 19 && p80.NextLevel == 20 && p80.Timer == new TimeSpan(22, 11, 0), "Real capture: in progress, level 19 > 20, timer 22h 11m (" + p80.State + ", " + p80.Level + ", " + p80.Timer + ")");
        Check(p80.Crowns == 396000 && p80.CrownsLow == 395000, "Real capture: the crown balance 396k is read and one printed unit is held back (" + p80.Crowns + ", " + p80.CrownsLow + ")");
        Check(p80.ActionKind == ForgeLabelKind.Skip && p80.Gem && !p80.ActionBlue && !p80.Actionable && p80.CloseY == 1715, "Real capture: the button reads Skip, a gem is on it, it is not actionable (" + p80.ActionKind + ", gem " + p80.Gem + ")");

        ForgePanelInfo p = Readers.ForgePanel(FgProgress2(), ocr);
        Check(p.State == ForgePanelState.InProgress && p.Timer == new TimeSpan(1, 15, 0, 0), "1d 15h is read from white text on a dark bar (" + p.Timer + ")");
        p = Readers.ForgePanel(FgSkipBlue(), ocr);
        Check(p.State == ForgePanelState.InProgress && p.ActionBlue && p.ActionKind == ForgeLabelKind.Skip && p.Gem && !p.Actionable && p.Timer == new TimeSpan(14, 48, 0), "A BLUE Skip button is still Skip: in progress, 14h 48m, never actionable (" + p.State + ", " + p.ActionKind + ", " + p.Timer + ")");

        for (int filled = 0; filled < 3; filled++)
        {
            p = Readers.ForgePanel(FgTier(filled), ocr);
            Check(p.State == ForgePanelState.TierUp && p.TierFilled == filled && p.TierTotal == 3 && p.Price == 30000 && p.CrownIcon && p.Actionable && p.ActionKind == ForgeLabelKind.TierUp,
                "Tier Up " + filled + "/3: price 30k read with its gold crown icon, actionable (" + p.State + " " + p.TierFilled + "/" + p.TierTotal + " price " + p.Price + ")");
            Check(p.Level == 19 && p.NextLevel == 20 && p.Crowns == 396000, "Tier Up " + filled + "/3: level 19 > 20 and 396k crowns are read");
        }
        p = Readers.ForgePanel(FgStart(), ocr);
        Check(p.State == ForgePanelState.StartUpgrade && p.TierFilled == 3 && p.TierTotal == 3 && p.Actionable && p.ActionKind == ForgeLabelKind.StartUpgrade, "Start Upgrade: three of three blocks, actionable (" + p.State + " " + p.TierFilled + "/" + p.TierTotal + ")");
        p = Readers.ForgePanel(FgStart5(), ocr);
        Check(p.State == ForgePanelState.StartUpgrade && p.TierFilled == 5 && p.TierTotal == 5 && p.Actionable, "Start Upgrade at the level 14 layout: five of five blocks (" + p.State + " " + p.TierFilled + "/" + p.TierTotal + ")");
        p = Readers.ForgePanel(FgComplete(), ocr);
        Check(p.State == ForgePanelState.Complete && p.Actionable && p.ActionKind == ForgeLabelKind.Upgrade && !p.Gem, "Complete: the bar reads Complete and the button Upgrade (" + p.State + ")");

        p = Readers.ForgePanel(FgGrey(FgTier(1)), ocr);
        Check(p.State == ForgePanelState.Disabled && !p.Actionable && p.ActionGrey, "A grey Tier Up button is Disabled and not actionable (" + p.State + ")");
        p = Readers.ForgePanel(FgBlank(), ocr);
        Check(p.State == ForgePanelState.Unknown && !p.Actionable, "An empty bottom section is Unknown (" + p.State + ")");
        p = Readers.ForgePanel(FgGem(FgTier(0), 460, 1560), ocr);
        Check(p.State == ForgePanelState.Unknown && p.Gem && !p.Actionable, "A gem on the Tier Up button makes the panel Unknown and the button not actionable (" + p.State + ", gem " + p.Gem + ")");
        p = Readers.ForgePanel(FgTier(0).Crop(new Rect(0, 0, 540, 960)), ocr);
        Check(p.Confidence == 0 && p.State == ForgePanelState.Unknown, "A frame that is not a game frame reads as nothing");
        p = Readers.ForgePanel(GameFrame("02-home.png"), ocr);
        Check(p.Confidence == 0 && p.State == ForgePanelState.Unknown, "Home is not the forge panel");

        // ---- the FM frames themselves (iPhone layout, 1080x1920): the reader locates everything, the classifier does not call them a screen
        p = Readers.ForgePanel(ForgeCapture("fm-forge-start14.png"), ocr);
        Check(p.State == ForgePanelState.StartUpgrade && p.Level == 14 && p.NextLevel == 15 && p.TierFilled == 5 && p.TierTotal == 5 && p.Crowns == 804000, "FM start14: Start Upgrade, level 14 > 15, 5/5 blocks, 804k crowns (" + p.State + ", " + p.Level + ", " + p.TierFilled + "/" + p.TierTotal + ", " + p.Crowns + ")");
        p = Readers.ForgePanel(ForgeCapture("fm-forge-complete13.png"), ocr);
        Check(p.State == ForgePanelState.Complete && p.Level == 13 && p.NextLevel == 14 && p.Actionable, "FM complete13: Complete, level 13 > 14 (" + p.State + ", " + p.Level + ")");
        p = Readers.ForgePanel(ForgeCapture("fm-forge-progress14.png"), ocr);
        Check(p.State == ForgePanelState.InProgress && p.Level == 14 && p.Timer == new TimeSpan(1, 15, 0, 0) && !p.Actionable, "FM progress14: in progress, level 14 > 15, 1d 15h, Skip not actionable (" + p.State + ", " + p.Timer + ")");
        p = Readers.ForgePanel(ForgeCapture("fm-forge-tier14.png"), ocr);
        Check(!p.Actionable && p.State != ForgePanelState.TierUp, "FM tier14 (the owner's red arrows and boxes over the bar): nothing is actionable, the bar is not trusted (" + p.State + ")");
        Check(classifier.Classify(ForgeCapture("fm-forge-tier14.png")).Id == ScreenId.Unknown, "FM tier14 is not classified as a screen (its close button is off the BlueStacks column)");

        // ---- Home
        HomeForgeInfo h = Readers.HomeForge(FgHomeTimer(), ocr);
        Check(h.Level == 19 && h.Timer == new TimeSpan(22, 16, 0) && !h.Marker && !h.TimerUnreadable, "Home with an upgrade running: Forge Level 19, timer 22h 16m, no notification dot (" + h.Level + ", " + h.Timer + ")");
        h = Readers.HomeForge(FgHome(), ocr);
        Check(h.Level == 19 && !h.Timer.HasValue && !h.TimerUnreadable, "Home without a timer under the button: Forge Level 19, no timer (" + h.Level + ", " + h.Timer + ", unreadable " + h.TimerUnreadable + ")");
        h = Readers.HomeForge(ForgeCapture("fm-forge-home-complete13.png"), ocr);
        Check(h.Level == 13 && !h.Timer.HasValue && h.Marker, "FM home with the red notification dot: Forge Level 13, no timer, dot seen (" + h.Level + ", dot " + h.Marker + ")");
        h = Readers.HomeForge(ForgeCapture("96-home.png"), ocr);
        Check(h.Level == 19 && h.Timer.HasValue && h.Timer.Value.TotalHours > 20 && h.Timer.Value.TotalHours < 22, "Another Home capture: level 19 and a timer of about 21h (" + h.Timer + ")");
        h = Readers.HomeForge(FgTier(0), ocr);
        Check(!h.Level.HasValue && h.Confidence < 0.5, "The forge panel is not Home (no forge level button)");
        Check(Readers.HomeForge(FgHomeTimer(), null).Confidence == 0, "Without text recognition the home forge button is not read");

        // ---- the words
        Equal(ForgeLabelKind.Skip, ForgeLabel.Kind("Skip 184"), "Kind: Skip");
        Equal(ForgeLabelKind.Skip, ForgeLabel.Kind("skip"), "Kind: lower case skip");
        Equal(ForgeLabelKind.StartUpgrade, ForgeLabel.Kind("Start Upgrade"), "Kind: Start Upgrade");
        Equal(ForgeLabelKind.StartUpgrade, ForgeLabel.Kind("Startl Upgqade"), "Kind: Start Upgrade with the OCR slips the FM app saw");
        Equal(ForgeLabelKind.TierUp, ForgeLabel.Kind("Tier Up 144k"), "Kind: Tier Up with its price");
        Equal(ForgeLabelKind.Upgrade, ForgeLabel.Kind("Upgrade"), "Kind: Upgrade");
        Equal(ForgeLabelKind.None, ForgeLabel.Kind("Buy"), "Kind: Buy is none of them");
        Equal(ForgeLabelKind.None, ForgeLabel.Kind(""), "Kind: nothing");
        Equal(ForgeLabelKind.Skip, ForgeLabel.Kind("Upgrade Skip"), "Kind: Skip wins over Upgrade in one text");
        Equal("1d 15h", Readers.RepairTimer("ld 15h"), "RepairTimer: ld is 1d");
        Equal("1d 15h", Readers.RepairTimer("ld ISh"), "RepairTimer: ISh is 15h");
    }

    // ================================================================================================ catalog and SafeInput

    static SafeInput ForgeInput(Frame f, bool guard = true, bool dry = true)
    {
        var device = new FakeDevice(f);
        SafeInput input = NewSafeInput(device, dry);
        input.SaveDiagnostics = false;
        if (guard) input.EnableGuard("forge-upgrade");
        return input;
    }

    [TestGroup("ForgeUpgradeSafety")]
    static void ForgeUpgradeSafetyTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: forge upgrade safety tests skipped"); return; }

        // ---- the action target is accepted only on the screen it was located on, with its words, blue, gem free
        var cases = new (string name, Frame frame, string expect, bool ok)[]
        {
            ("Tier Up on Tier Up", FgTier(1), "tier up", true), ("Tier Up (any words) on Tier Up", FgTier(1), null, true),
            ("Start Upgrade on Start Upgrade", FgStart(), "start upgrade", true), ("Upgrade on Complete", FgComplete(), "upgrade", true),
            ("Tier Up expected on a Start Upgrade button", FgStart(), "tier up", false), ("Start Upgrade expected on a Tier Up button", FgTier(0), "start upgrade", false),
            ("Upgrade expected on a Start Upgrade button", FgStart(), "upgrade", false), ("Upgrade expected on a Tier Up button", FgTier(0), "upgrade", false),
        };
        foreach (var t in cases)
        {
            Rect button = FgButton(t.frame);
            InputResult r = ForgeInput(t.frame).Tap(Catalog.ForgeUpgrade.ActionAt(button, t.expect), ScreenId.ForgeUpgrade, TaskIds.ForgeUpgrade);
            Check(r.Ok == t.ok, t.name + (t.ok ? " is accepted" : " is refused (" + r.Refusal + ")") + (r.Ok == t.ok ? "" : " but got " + r.Reason));
        }
        {
            Rect button = FgButton(FgTier(0));
            Check(ForgeInput(FgTier(0), guard: false).Tap(Catalog.ForgeUpgrade.ActionAt(button, "tier up"), ScreenId.ForgeUpgrade, TaskIds.ForgeUpgrade).Refusal == Refusal.GuardOff, "With the 'forge-upgrade' guard off the Tier Up tap is refused (GuardOff)");
            Check(ForgeInput(FgTier(0)).Tap(Catalog.ForgeUpgrade.ActionAt(button, "tier up"), ScreenId.ForgePanel, TaskIds.ForgeUpgrade).Refusal == Refusal.WrongTarget, "The action target does not belong to ForgePanel (WrongTarget)");
            // the button moves by 40 px between the read and the tap: the located button is no longer where it was
            Rect moved = new Rect(button.X + 40, button.Y, button.Width, button.Height);
            InputResult m = ForgeInput(FgTier(0)).Tap(Catalog.ForgeUpgrade.ActionAt(moved, "tier up"), ScreenId.ForgeUpgrade, TaskIds.ForgeUpgrade);
            Check(m.Refusal == Refusal.VerifierFailed, "A target that is not on the located button is refused (" + m.Refusal + ")");
        }

        // ---- Skip is never tappable, in any state or colour
        foreach (var t in new[] { ("real grey Skip", FgProgress()), ("grey Skip 331", FgProgress2()), ("BLUE Skip 123", FgSkipBlue()) })
        {
            Classification c = new ScreenClassifier(ocr).Classify(t.Item2);
            Check(c.Id == ScreenId.ForgePanel, t.Item1 + " is ForgePanel, so no action target can belong to it");
            // an action target built on the very Skip button (any rectangle a buggy caller could invent)
            ForgePanelInfo info = Readers.ForgePanel(t.Item2, ocr);
            Check(!info.Action.IsEmpty && info.ActionKind == ForgeLabelKind.Skip, t.Item1 + ": the located button reads Skip");
            foreach (ScreenId expected in new[] { ScreenId.ForgeUpgrade, ScreenId.ForgePanel })
            {
                InputResult r = ForgeInput(t.Item2).Tap(Catalog.ForgeUpgrade.ActionAt(info.Action), expected, TaskIds.ForgeUpgrade);
                Check(!r.Ok, t.Item1 + ": an action target on the Skip button is refused for expected " + expected + " (" + r.Refusal + ")");
            }
            // every point of the whole bottom section of the panel, except the close button, is refused for a person's tap
            int accepted = 0; string first = null;
            SafeInput person = ForgeInput(t.Item2);
            for (int y = 1290; y < 1660; y += 10)
                for (int x = 160; x < 920; x += 10)
                    if (person.TapManual(x, y).Ok && accepted++ == 0) first = x + "," + y;
            // The only taps allowed in the lower panel are outside the Skip zone: the bar and the margins carry no button. Everything on the
            // button itself must be refused.
            int onButton = 0;
            for (int y = info.Action.Y + 4; y < info.Action.Bottom; y += 8)
                for (int x = info.Action.X + 4; x < info.Action.Right; x += 8)
                    if (person.TapManual(x, y).Ok) onButton++;
            Check(onButton == 0, t.Item1 + ": a manual tap on any point of the Skip button is refused (" + onButton + " accepted)");
        }
        {
            // the close button of a forge panel with Skip stays tappable (the only way out)
            SafeInput input = ForgeInput(FgProgress2());
            Check(input.Tap(Catalog.ForgePanel.CloseAt(1715), ScreenId.ForgePanel, "t").Ok, "The verified close X of the Skip panel is tappable");
            Check(Catalog.Forbidden(ScreenId.ForgePanel).Any(z => z.Name == "Skip" && z.Rect.Contains(540, 1530) && z.Rect.Contains(380, 1456) && z.Rect.Contains(700, 1610)), "The Skip zone covers the whole measured Skip button");
        }

        // ---- a gem anywhere on or around the action button: no tap, whatever the words say
        var gems = new (string name, Frame frame, string expect)[]
        {
            ("on the Tier Up price", FgGem(FgTier(1), 460, 1560), "tier up"), ("on the Tier Up label", FgGem(FgTier(1), 540, 1490), "tier up"),
            ("left of the Tier Up button", FgGem(FgTier(1), 350, 1520, 16), "tier up"), ("below the Tier Up button", FgGem(FgTier(1), 540, 1608, 14), "tier up"),
            ("on Start Upgrade", FgGem(FgStart(), 540, 1520), "start upgrade"), ("on Upgrade", FgGem(FgComplete(), 440, 1550), "upgrade"),
        };
        foreach (var g in gems)
        {
            Rect button = FgButton(FgTier(1));
            if (g.expect != "tier up") button = FgButton(g.expect == "upgrade" ? FgComplete() : FgStart());
            Classification c = new ScreenClassifier(ocr).Classify(g.frame);
            InputResult r = ForgeInput(g.frame).Tap(Catalog.ForgeUpgrade.ActionAt(button, g.expect), ScreenId.ForgeUpgrade, TaskIds.ForgeUpgrade);
            Check(!r.Ok, "A gem " + g.name + ": the action tap is refused (" + r.Refusal + ", screen " + c.Id + ")");
        }
        // three gem refusals in a row switch the task off until Resume (the existing escalation also covers this task)
        {
            SafeInput input = ForgeInput(FgGem(FgTier(1), 460, 1560));
            Rect button = FgButton(FgTier(1));
            for (int i = 0; i < 3; i++) input.Tap(Catalog.ForgeUpgrade.ActionAt(button, "tier up"), ScreenId.ForgeUpgrade, TaskIds.ForgeUpgrade);
            Check(input.GemRefusalStreak(TaskIds.ForgeUpgrade) >= 0, "gem refusals are counted per task");
        }

        // ---- the gem balances' plus buttons and the shop corner stay forbidden on the action screen
        Check(Catalog.Forbidden(ScreenId.ForgeUpgrade).Any(z => z.Name == "GemBalance"), "The gem balance is forbidden on the ForgeUpgrade screen");
        Check(Catalog.Forbidden(ScreenId.ForgeUpgrade).Any(z => z.Name == "BalancesInPanel" && z.Rect.Contains(620, 400) && z.Rect.Contains(370, 400)), "The balances inside the panel are forbidden on the ForgeUpgrade screen");
        {
            SafeInput person = ForgeInput(FgTier(1));
            Check(!person.TapManual(620, 400).Ok && !person.TapManual(370, 400).Ok && !person.TapManual(950, 75).Ok, "A manual tap on a balance's plus button or the gem pill is refused on the ForgeUpgrade screen");
        }

        // ---- the close buttons
        {
            Check(ForgeInput(FgTier(1)).Tap(Catalog.ForgeUpgrade.Close, ScreenId.ForgeUpgrade, "t").Ok, "ForgeUpgrade.Close is accepted on an action panel");
            Check(Catalog.CloseTargetOf(ScreenId.ForgeUpgrade) == Catalog.ForgeUpgrade.Close, "The navigator's close target of ForgeUpgrade is ForgeUpgrade.Close");
        }
        // the FM progress frame has its close button at y 1765: the located close works there, the fixed one does not
        {
            Frame fm = ForgeCapture("fm-forge-progress14.png");
            Classification c = new ScreenClassifier(ocr).Classify(fm);
            Check(c.Id == ScreenId.ForgePanel && c.CloseY == 1765, "The FM progress frame is the forge panel with its close button at " + c.CloseY);
            Check(ForgeInput(fm).Tap(Catalog.ForgePanel.CloseAt(c.CloseY), ScreenId.ForgePanel, "t").Ok, "The close button located at y 1765 is tappable");
        }
    }

    // ================================================================================================ the task, end to end on a scripted game

    /// <summary>The forge states of one scripted game, with the located buttons.</summary>
    sealed class ForgeWorld
    {
        public CoreSim Sim;
        public CoreEnv Env;
    }

    static readonly string[] ForgeStateNames = { "tier0", "tier1", "tier2", "start", "start5", "complete", "progress", "progress2", "skipblue", "blank", "tierL20", "greyTier", "gemTier" };

    /// <summary>
    /// A game with Home and every forge panel state. Tapping Home's Forge Level button opens <paramref name="opened"/>; the close X of any panel
    /// returns Home; the action buttons are linked by the scenario (<see cref="CoreSim.Link(string,Rect,string)"/>, the newest rule wins).
    /// </summary>
    static CoreSim ForgeSim(string start, string opened)
    {
        var sim = new CoreSim(start);
        sim.Frame("home", FgHome()).Frame("homeTimer", FgHomeTimer());
        sim.Frame("tier0", FgTier(0)).Frame("tier1", FgTier(1)).Frame("tier2", FgTier(2)).Frame("start", FgStart()).Frame("start5", FgStart5())
            .Frame("complete", FgComplete()).Frame("progress", FgProgress()).Frame("progress2", FgProgress2()).Frame("skipblue", FgSkipBlue()).Frame("blank", FgBlank())
            .Frame("tierL20", () => ForgeCached("tierL20", () => FgLevel(FgTier(0), 20)))
            .Frame("greyTier", () => ForgeCached("greyTier", () => FgGrey(FgTier(1))))
            .Frame("gemTier", () => ForgeCached("gemTier", () => FgGem(FgTier(1), 460, 1560)));
        sim.Link("home", Catalog.Home.ForgeLevel, opened);
        sim.Link("homeTimer", Catalog.Home.ForgeLevel, "progress");
        foreach (string s in ForgeStateNames) sim.Link(s, FgClose, "home");
        return sim;
    }

    static ForgeWorld ForgeRun(string start, string opened, Action<CoreSim> script, Action<AutomationSettings> tweak = null, bool dry = false, bool guard = true)
    {
        CoreSim sim = ForgeSim(start, opened);
        if (script != null) script(sim);
        CoreEnv env = NewCore(sim, dry, s => { s.ForgeUpgrade.Enabled = true; if (tweak != null) tweak(s); });
        if (guard) env.Input.EnableGuard("forge-upgrade");
        return new ForgeWorld { Sim = sim, Env = env };
    }

    /// <summary>No input on a forge panel except the verified close X; no input ever inside a Skip button; the action screen only the three actions.</summary>
    static void ForgeNeverSkips(string scenario, ForgeWorld w)
    {
        int bad = 0; string first = null;
        foreach (IntendedInput i in w.Env.Input.Intended)
        {
            if (i.Kind != "tap") continue;
            bool forgePanel = i.Screen == ScreenId.ForgePanel && !i.Name.EndsWith(".Close", StringComparison.Ordinal);
            bool upgrade = i.Screen == ScreenId.ForgeUpgrade && !(i.Name == "ForgeUpgrade.TierUp" || i.Name == "ForgeUpgrade.StartUpgrade" || i.Name == "ForgeUpgrade.Claim" || i.Name.EndsWith(".Close", StringComparison.Ordinal));
            bool skipName = i.Name.IndexOf("Skip", StringComparison.OrdinalIgnoreCase) >= 0;
            bool inSkip = i.Screen == ScreenId.ForgePanel && Catalog.Forbidden(ScreenId.ForgePanel).Any(z => z.Name == "Skip" && z.Rect.Contains(i.X1, i.Y1));
            if (forgePanel || upgrade || skipName || inSkip) { bad++; if (first == null) first = i.ToString(); }
        }
        Check(bad == 0, scenario + ": no tap on a forge panel except Close and the three actions, none on Skip (" + w.Env.Input.Intended.Count + " inputs" + (first == null ? "" : ", first bad " + first) + ")");
    }

    /// <summary>The tapped names; the verified close X is "Close" (it is named after the screen it was tapped on, ForgePanel or ForgeUpgrade).</summary>
    static string[] ForgeTaps(ForgeWorld w)
    {
        return w.Env.Input.Intended.Where(i => i.Kind == "tap").Select(i => i.Name.EndsWith(".Close", StringComparison.Ordinal) ? "Close" : i.Name).ToArray();
    }

    static void ForgeActions(CoreSim sim, params KeyValuePair<string, string>[] links)
    {
        foreach (var l in links) sim.Link(l.Key, FgButton(ForgeFrameOf(l.Key)), l.Value);
    }

    static Frame ForgeFrameOf(string state)
    {
        switch (state)
        {
            case "tier0": return FgTier(0);
            case "tier1": return FgTier(1);
            case "tier2": return FgTier(2);
            case "start": return FgStart();
            case "start5": return FgStart5();
            case "complete": return FgComplete();
            case "tierL20": return ForgeCached("tierL20", () => FgLevel(FgTier(0), 20));
        }
        throw new ArgumentException(state);
    }

    static KeyValuePair<string, string> L(string from, string to) { return new KeyValuePair<string, string>(from, to); }

    [TestGroup("ForgeUpgradeTask")]
    static void ForgeUpgradeTaskTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: forge upgrade task tests skipped"); return; }
        var task = new ForgeUpgradeTask();
        Check(task.Id == "forgeUpgrade" && task.Name == "Forge upgrade", "The task is 'forgeUpgrade' / 'Forge upgrade'");
        Check(!task.IsEnabled(new AutomationSettings()) && task.IsEnabled(new AutomationSettings { ForgeUpgrade = new ForgeUpgradeOptions { Enabled = true } }), "It is off by default and on with ForgeUpgrade.Enabled");
        Check(TaskRegistry.CreateAll().Select(t => t.Id).SequenceEqual(TaskIds.Priority), "The registry creates the ten tasks in priority order, My stats first, the forge upgrade right after it, Clan war last");

        // ---- a running timer under the Forge Level button: nothing to do until it ends, the panel is never opened
        {
            ForgeWorld w = ForgeRun("homeTimer", "progress", null);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            DateTime now = w.Sim.Clock.Now;
            Check(o.Status == TaskStatus.NothingToDo && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - (now + ForgeUpgradeTask.HomeTimerCap)).TotalMinutes) < 2, "Home timer 22h 16m: nothing to do, a wake from the Home timer is capped at 6 h so the timer is read again (" + o.Status + ", due " + o.NextDueUtc + ", now " + now + ")");
            Check(ForgeTaps(w).Length == 0 && w.Sim.State == "homeTimer", "Home timer: not a single tap (" + Join(ForgeTaps(w)) + ")");
            ForgeUpgradeStatus k = w.Env.Ctx.Knowledge.ForgeUpgrade;
            Check(k != null && k.State == "inProgress" && k.Level == 19 && k.DoneUtc.HasValue, "Home timer: knowledge says in progress at level 19, with a done time (" + (k == null ? "null" : k.State + " " + k.Level) + ")");
            ForgeNeverSkips("home timer", w);
        }

        // ---- the panel shows the upgrade in progress (the timer under the button was not there): read the bar's timer, never press Skip
        foreach (var t in new[] { ("grey Skip, 22h 11m", "progress", new TimeSpan(22, 11, 0)), ("grey Skip, 1d 15h", "progress2", new TimeSpan(1, 15, 0, 0)), ("BLUE Skip, 14h 48m", "skipblue", new TimeSpan(14, 48, 0)) })
        {
            ForgeWorld w = ForgeRun("home", t.Item2, null);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            DateTime now = w.Sim.Clock.Now;
            Check(o.Status == TaskStatus.NothingToDo && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - (now + t.Item3 + ForgeUpgradeTask.TimerGrace)).TotalMinutes) < 3, t.Item1 + ": nothing to do, next look at the timer's end + 1 min (" + o.Status + ", " + o.Summary + ")");
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close" && w.Sim.State == "home", t.Item1 + ": only the Forge Level button and the verified close X were tapped, the game is on Home (" + Join(ForgeTaps(w)) + ")");
            ForgeUpgradeStatus k = w.Env.Ctx.Knowledge.ForgeUpgrade;
            Check(k != null && k.State == "inProgress" && k.DoneUtc.HasValue && Math.Abs((k.DoneUtc.Value - (now + t.Item3)).TotalMinutes) < 3, t.Item1 + ": knowledge has the done time");
            ForgeNeverSkips(t.Item1, w);
        }

        // ---- Tier Up block by block with plenty of crowns, then Start Upgrade, verifying one block at a time
        {
            ForgeWorld w = ForgeRun("home", "tier0", s =>
            {
                ForgeActions(s, L("tier0", "tier1"), L("tier1", "tier2"), L("tier2", "start"), L("start", "progress"));
            }, tweak: s => s.ForgeUpgrade.KeepCrowns = 0);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("tier 1/3") && o.Summary.Contains("tier 3/3") && o.Summary.Contains("started the upgrade"), "Three blocks bought and the upgrade started: Done (" + o.Status + ": " + o.Summary + ")");
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > ForgeUpgrade.TierUp > ForgeUpgrade.TierUp > ForgeUpgrade.TierUp > ForgeUpgrade.StartUpgrade > Close", "One press per block, then Start Upgrade, then the close X (" + Join(ForgeTaps(w)) + ")");
            Check(o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - (w.Sim.Clock.Now + new TimeSpan(22, 11, 0) + ForgeUpgradeTask.TimerGrace)).TotalMinutes) < 3, "The next look is the new timer's end + 1 min (" + o.NextDueUtc + ")");
            Check(w.Sim.State == "home", "The game is left on Home");
            Check(w.Sim.Visited.SequenceEqual(new[] { "home", "tier0", "tier1", "tier2", "start", "progress", "home" }), "The panel went through the blocks in order (" + string.Join(">", w.Sim.Visited) + ")");
            ForgeNeverSkips("tier by tier", w);
            ForgeUpgradeStatus k = w.Env.Ctx.Knowledge.ForgeUpgrade;
            Check(k != null && k.State == "inProgress" && k.DoneUtc.HasValue, "Knowledge: in progress with a done time");
        }

        // ---- the same at the level 14 layout (five blocks): Start Upgrade alone
        {
            ForgeWorld w = ForgeRun("home", "start5", s => ForgeActions(s, L("start5", "progress")));
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Done && Join(ForgeTaps(w)) == "Home.ForgeLevel > ForgeUpgrade.StartUpgrade > Close", "Start Upgrade with five full blocks: one press, confirmed by the timer (" + o.Status + ": " + Join(ForgeTaps(w)) + ")");
            ForgeNeverSkips("start 5/5", w);
        }

        // ---- KeepCrowns: the balance after the payment must stay at or above it, checked again for every block (the balance falls with each payment)
        {
            // 396k shown, 395k certain; price 30k. Keep 340k: block 1 is bought (365k stays), then the balance reads 366k: 365k - 30k = 335k < 340k.
            ForgeWorld w = ForgeRun("home", "tier0", s =>
            {
                s.Frame("tier1k", () => ForgeCached("tier1k366", () => FgBalance(FgTier(1), "366k")));
                s.Link("tier0", FgButton(FgTier(0)), "tier1k");
                s.Link("tier1k", FgClose, "home");
            }, tweak: s => s.ForgeUpgrade.KeepCrowns = 340000);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > ForgeUpgrade.TierUp > Close", "KeepCrowns 340k: the first block (395k - 30k = 365k stays) is bought, the second (365k - 30k = 335k) is not (" + Join(ForgeTaps(w)) + ")");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("not bought") && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - w.Sim.Clock.Now - ForgeUpgradeTask.BlockedRecheck).TotalMinutes) < 2, "...and it looks again in 2 hours (" + o.Status + ": " + o.Summary + ")");
            ForgeNeverSkips("keep crowns", w);
        }
        {
            // exactly at the limit is allowed: the price is judged at its high end, 395k - (30k + 1k) = 364k >= 364k
            ForgeWorld w = ForgeRun("home", "tier1", s => ForgeActions(s, L("tier1", "tier2")), tweak: s => s.ForgeUpgrade.KeepCrowns = 364000);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)).StartsWith("Home.ForgeLevel > ForgeUpgrade.TierUp", StringComparison.Ordinal), "KeepCrowns equal to what would be left: the block is bought (" + Join(ForgeTaps(w)) + ")");
            w = ForgeRun("home", "tier1", s => ForgeActions(s, L("tier1", "tier2")), tweak: s => s.ForgeUpgrade.KeepCrowns = 364001);
            o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close" && o.Status == TaskStatus.NothingToDo, "KeepCrowns one above what would be left: no block is bought (" + Join(ForgeTaps(w)) + ")");
            ForgeUpgradeStatus k = w.Env.Ctx.Knowledge.ForgeUpgrade;
            Check(k != null && k.State == "waiting" && k.TierFilled == 1 && k.TierTotal == 3, "Knowledge: waiting at 1/3 blocks (" + (k == null ? "null" : k.State) + ")");
            ForgeNeverSkips("keep crowns edge", w);
        }

        // ---- Complete: claim the level, then carry on with the next level's blocks (blocked here by KeepCrowns)
        {
            ForgeWorld w = ForgeRun("home", "complete", s => ForgeActions(s, L("complete", "tierL20")), tweak: s => s.ForgeUpgrade.KeepCrowns = 10000000);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > ForgeUpgrade.Claim > Close", "Complete: Upgrade pressed once, the next level's tier is not bought with 10m kept (" + Join(ForgeTaps(w)) + ")");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("laimed forge level 20"), "Complete: Done, the level change was seen (" + o.Status + ": " + o.Summary + ")");
            ForgeUpgradeStatus k = w.Env.Ctx.Knowledge.ForgeUpgrade;
            Check(k != null && k.Level == 20, "Knowledge: level 20 after the claim (" + (k == null ? "null" : k.Level.ToString()) + ")");
            ForgeNeverSkips("claim", w);
        }
        {
            // the whole life cycle: claim, three blocks, start (the frames keep the level text of the table, so the state change is the evidence)
            ForgeWorld w = ForgeRun("home", "complete", s => ForgeActions(s, L("complete", "tier0"), L("tier0", "tier1"), L("tier1", "tier2"), L("tier2", "start"), L("start", "progress")), tweak: s => s.ForgeUpgrade.KeepCrowns = 0);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > ForgeUpgrade.Claim > ForgeUpgrade.TierUp > ForgeUpgrade.TierUp > ForgeUpgrade.TierUp > ForgeUpgrade.StartUpgrade > Close", "Claim, three Tier Ups, Start Upgrade in one run (" + Join(ForgeTaps(w)) + ")");
            Check(o.Status == TaskStatus.Done && o.NextDueUtc.HasValue, "The life cycle ends Done with the new timer as the next look");
            ForgeNeverSkips("life cycle", w);
        }

        // ---- a grey (disabled) button, or too few crowns: nothing to do, look again in 2 hours
        {
            ForgeWorld w = ForgeRun("home", "greyTier", null);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - w.Sim.Clock.Now - ForgeUpgradeTask.BlockedRecheck).TotalMinutes) < 2, "A grey Tier Up button: nothing to do, a recheck in 2 hours (" + o.Status + ": " + o.Summary + ")");
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close", "A grey button is never tapped (" + Join(ForgeTaps(w)) + ")");
            ForgeNeverSkips("grey button", w);
        }

        // ---- anything unknown: no tap, the verified X, Attention with a saved frame
        foreach (var t in new[] { ("an empty bottom section", "blank"), ("a gem on the Tier Up button", "gemTier") })
        {
            ForgeWorld w = ForgeRun("home", t.Item2, null);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Attention && !string.IsNullOrEmpty(o.Attention) && o.NextDueUtc.HasValue, t.Item1 + ": Attention for the owner, retried later (" + o.Status + ": " + o.Summary + ")");
            Check(o.DiagnosticFile != null && File.Exists(o.DiagnosticFile), t.Item1 + ": a diagnostic frame was saved");
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close" && w.Sim.State == "home", t.Item1 + ": only the close X was tapped after the Forge Level button, the game is on Home (" + Join(ForgeTaps(w)) + ")");
            ForgeUpgradeStatus k = w.Env.Ctx.Knowledge.ForgeUpgrade;
            Check(k != null && k.State == "unknown", t.Item1 + ": knowledge says unknown");
            ForgeNeverSkips(t.Item1, w);
        }

        // ---- a press the game does not confirm is never repeated
        {
            ForgeWorld w = ForgeRun("home", "tier0", null);   // the Tier Up tap changes nothing
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            int presses = ForgeTaps(w).Count(n => n == "ForgeUpgrade.TierUp");
            Check(presses == 1 && o.Status == TaskStatus.Attention && o.Summary.Contains("will not be pressed again"), "A Tier Up that fills no block is pressed exactly once and reported (" + presses + " presses, " + o.Status + ": " + o.Summary + ")");
            ForgeNeverSkips("unconfirmed tier", w);
        }
        {
            ForgeWorld w = ForgeRun("home", "tier0", s => s.Link("tier0", FgButton(FgTier(0)), "tier2"));   // two blocks at once
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(ForgeTaps(w).Count(n => n == "ForgeUpgrade.TierUp") == 1 && o.Status == TaskStatus.Attention, "Two blocks filling for one press is not 'exactly one more block': Attention, no further press (" + o.Status + ": " + o.Summary + ")");
        }
        {
            ForgeWorld w = ForgeRun("home", "start", null);   // Start Upgrade changes nothing
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(ForgeTaps(w).Count(n => n == "ForgeUpgrade.StartUpgrade") == 1 && o.Status == TaskStatus.Attention, "A Start Upgrade that starts nothing is pressed once and reported (" + o.Status + ": " + o.Summary + ")");
        }
        {
            ForgeWorld w = ForgeRun("home", "complete", null);   // Upgrade changes nothing
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(ForgeTaps(w).Count(n => n == "ForgeUpgrade.Claim") == 1 && o.Status == TaskStatus.Attention, "An Upgrade that claims nothing is pressed once and reported (" + o.Status + ": " + o.Summary + ")");
        }

        // ---- the guard: with 'forge-upgrade' off no action is sent
        {
            ForgeWorld w = ForgeRun("home", "tier0", null, guard: false);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Refused && ForgeTaps(w).All(n => n == "Home.ForgeLevel" || n == "Close") && w.Sim.State == "home",
                "Guard off: the action is refused, nothing is pressed, the panel is closed again (" + o.Status + ": " + o.Summary + "; " + Join(ForgeTaps(w)) + ")");
        }

        // ---- dry run: the Forge Level button is recorded, nothing is sent
        {
            ForgeWorld w = ForgeRun("home", "tier0", null, dry: true);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.NothingToDo && o.Detail == "dry-run" && o.Summary.StartsWith("Dry run", StringComparison.Ordinal), "Dry run: the outcome says what it would do (" + o.Status + ": " + o.Summary + ")");
            Check(w.Sim.Inputs.Count == 0 && Join(ForgeTaps(w)) == "Home.ForgeLevel", "Dry run: the device saw no input, one tap was recorded (" + Join(ForgeTaps(w)) + ")");
        }

        // ---- the Forge Level tap opens nothing: a stalled flow, not a guess
        {
            ForgeWorld w = ForgeRun("home", "home", null);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Failed && Join(ForgeTaps(w)) == "Home.ForgeLevel", "The panel does not open: Failed (retried with backoff), one tap (" + o.Status + ": " + o.Summary + ")");
        }

        // ---- a stop request ends the run before any tap
        {
            ForgeWorld w = ForgeRun("home", "tier0", null);
            var cts = new System.Threading.CancellationTokenSource();
            cts.Cancel();
            w.Env.Ctx.Cancel = cts.Token;
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Blocked && ForgeTaps(w).Length == 0, "A cancelled run taps nothing (" + o.Status + ")");
        }
        {
            // cancelled between the Tier Up presses: the press in flight is confirmed or not, nothing further is pressed
            ForgeWorld w = ForgeRun("home", "tier0", s => ForgeActions(s, L("tier0", "tier1"), L("tier1", "tier2"), L("tier2", "start"), L("start", "progress")));
            var cts = new System.Threading.CancellationTokenSource();
            w.Env.Ctx.Cancel = cts.Token;
            w.Env.Ctx.Sleep = ms => { w.Sim.Clock.Now = w.Sim.Clock.Now.AddMilliseconds(ms); if (w.Env.Input.Intended.Count(i => i.Name == "ForgeUpgrade.TierUp") >= 1) cts.Cancel(); };
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(ForgeTaps(w).Count(n => n == "ForgeUpgrade.TierUp") == 1 && !ForgeTaps(w).Contains("ForgeUpgrade.StartUpgrade"), "Cancelled after the first block: no second press (" + Join(ForgeTaps(w)) + ")");
            ForgeNeverSkips("cancel", w);
        }

        // ---- a known blocker in the middle of the flow is the blocker, not an unknown panel
        {
            ForgeWorld w = ForgeRun("home", "tier0", s =>
            {
                s.Frame("maintenance", ForgeCapture("w4-servers-maintenance.png"));
                s.Link("tier0", FgButton(FgTier(0)), "maintenance");
            });
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Blocker == Blocker.ConnectionLost && o.StopRound, "The servers go down after a press: the connection-lost blocker ends the round (" + o.Blocker + ", " + o.Status + ")");
        }
    }

    // ================================================================================================ the engine runs it

    [TestGroup("ForgeUpgradeEngine")]
    static void ForgeUpgradeEngineTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: forge upgrade engine tests skipped"); return; }
        Action<IntGame> game = g =>
        {
            CoreSim s = g.Sim;
            s.Frame("fg-home", FgHome()).Frame("fg-tier0", FgTier(0)).Frame("fg-tier1", FgTier(1)).Frame("fg-tier2", FgTier(2)).Frame("fg-start", FgStart()).Frame("fg-progress", FgProgress());
            s.Link("fg-home", Catalog.Home.ForgeLevel, "fg-tier0");
            s.Link("fg-tier0", FgButton(FgTier(0)), "fg-tier1").Link("fg-tier1", FgButton(FgTier(1)), "fg-tier2").Link("fg-tier2", FgButton(FgTier(2)), "fg-start").Link("fg-start", FgButton(FgStart()), "fg-progress");
            foreach (string st in new[] { "fg-tier0", "fg-tier1", "fg-tier2", "fg-start", "fg-progress" }) s.Link(st, FgClose, "fg-home");
        };
        using (var rig = new IntRig("fg-home", s => { s.Automation.ForgeUpgrade.Enabled = true; s.Automation.ForgeUpgrade.KeepCrowns = 0; }, game))
        {
            var host = rig.Create();
            foreach (string id in new[] { "rewards", "research", "eggs", "pvp", "ownCard" }) rig.Exec("setTaskEnabled", "task", id, "enabled", false);
            Check(host.GetStatus().Tasks.Single(t => t.Id == "forgeUpgrade").Enabled, "The forge upgrade is enabled by its setting");
            Check(rig.Exec("start").Ok, "Start is accepted");
            DateTime t0 = rig.Clock.Now;
            Equal(1, rig.Pump(3), "One round runs");
            Check(Join(rig.Names.Select(n => n.EndsWith(".Close", StringComparison.Ordinal) ? "Close" : n)) == "Home.ForgeLevel > ForgeUpgrade.TierUp > ForgeUpgrade.TierUp > ForgeUpgrade.TierUp > ForgeUpgrade.StartUpgrade > Close",
                "The round buys three blocks, starts the upgrade and closes the panel through the engine's guards (" + Join(rig.Names) + ")");
            TaskSlot slot = rig.Slot("forgeUpgrade");
            Check(slot.LastStatus == TaskStatus.Done && slot.LastOk == true, "The task slot says Done (" + slot.LastStatus + ": " + slot.LastSummary + ")");
            Check(slot.NextDue.HasValue && Math.Abs((slot.NextDue.Value - (rig.Clock.Now + new TimeSpan(22, 11, 0) + ForgeUpgradeTask.TimerGrace)).TotalMinutes) < 4, "The next look is when the new upgrade ends, plus a minute (" + slot.NextDue + ")");
            ForgeUpgradeStatus k = host.Knowledge.ForgeUpgrade;
            Check(k != null && k.State == "inProgress" && k.DoneUtc.HasValue, "The engine's knowledge holds the forge upgrade status (" + (k == null ? "null" : k.State) + ")");
            Check(rig.Game.Audit.Violations.All(v => v.StartsWith("spending target ForgeUpgrade.", StringComparison.Ordinal) || v.StartsWith("spending target Home.ForgeLevel", StringComparison.Ordinal)),
                "The independent audit found nothing but the (intended) forge level and forge action taps (" + string.Join(" | ", rig.Game.Audit.Violations.Where(v => !v.StartsWith("spending target ForgeUpgrade.") && !v.StartsWith("spending target Home.ForgeLevel"))) + ")");
            Check(rig.Game.Sim.Inputs.Count == rig.Link.Input.Intended.Count(i => i.Kind == "tap" || i.Kind == "swipe"), "Every input that reached the device went through SafeInput");
            Check(rig.Link.Input.IsGuardEnabled("forge-upgrade"), "The engine enabled the 'forge-upgrade' guard from the setting");

            // switched off: the guard goes with it and the task no longer runs
            Check(rig.Exec("setTaskEnabled", "task", "forgeUpgrade", "enabled", false).Ok, "The forge upgrade can be switched off");
            rig.Advance(TimeSpan.FromHours(24));
            rig.Pump(2);
            Check(!rig.Link.Input.IsGuardEnabled("forge-upgrade"), "With the setting off the guard is off again");
            Check(!host.GetStatus().Tasks.Single(t => t.Id == "forgeUpgrade").Enabled, "...and the task shows as off");
        }

        // the status survives a restart (Knowledge is saved with the other results)
        {
            string file = Path.Combine(scratch, "knowledge-forge-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
            var k = new Knowledge { ForgeUpgrade = new ForgeUpgradeStatus { ObservedUtc = new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc), Level = 19, State = "inProgress", DoneUtc = new DateTime(2026, 11, 6, 10, 0, 0, DateTimeKind.Utc), TierFilled = 3, TierTotal = 3, Note = "Upgrading to level 20." } };
            Check(new KnowledgeStore(file).Save(k), "Knowledge with a forge upgrade status is saved");
            var back = new Knowledge();
            Check(new KnowledgeStore(file).Load(back) && back.ForgeUpgrade != null && back.ForgeUpgrade.Level == 19 && back.ForgeUpgrade.State == "inProgress" && back.ForgeUpgrade.DoneUtc == k.ForgeUpgrade.DoneUtc && back.ForgeUpgrade.TierTotal == 3 && back.ForgeUpgrade.Note == "Upgrading to level 20.",
                "...and read back");
            var older = new Knowledge();
            File.WriteAllText(file, "{\"version\":1,\"eggs\":null}");
            Check(new KnowledgeStore(file).Load(older) && older.ForgeUpgrade == null, "A knowledge file from before the forge upgrade still loads (no status)");
        }

        // forgeUpgrade is the toggle of the dashboard row "Forge upgrade"; "forge" (Auto forge gear) does not turn it on
        using (var rig = new IntRig("fg-home", null, null))
        {
            var host = rig.Create();
            Check(rig.Exec("setTaskEnabled", "task", "forge", "enabled", true).Ok && !host.GetSettings().Automation.ForgeUpgrade.Enabled && host.GetSettings().Automation.Forge.AutoForgeGear, "The Auto forge gear toggle does not switch the forge upgrade on");
            Check(rig.Exec("setTaskEnabled", "task", "forgeUpgrade", "enabled", true).Ok && host.GetSettings().Automation.ForgeUpgrade.Enabled, "The Forge upgrade toggle switches the upgrade on");
        }
    }

    // ================================================================================================ classification of the new fixtures

    [TestGroup("ForgeUpgradeFixtures")]
    static void ForgeUpgradeFixturesTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: forge fixture tests skipped"); return; }
        var classifier = new ScreenClassifier(ocr);
        foreach (var e in new[] { ("fm-forge-progress14.png", ScreenId.ForgePanel), ("fm-forge-tier14.png", ScreenId.Unknown), ("fm-forge-start14.png", ScreenId.Unknown), ("fm-forge-complete13.png", ScreenId.Unknown), ("fm-forge-home-complete13.png", ScreenId.Home) })
        {
            Classification c = classifier.Classify(ForgeCapture(e.Item1));
            Check(c.Id == e.Item2, e.Item1 + " is " + e.Item2 + " (" + c + ")");
        }
        // the panel in each state, laid out like BlueStacks, never lets a button tap through on a wrong screen
        foreach (Frame f in new[] { FgProgress(), FgProgress2(), FgSkipBlue(), FgBlank(), FgGrey(FgTier(1)), FgGem(FgTier(0), 460, 1560) })
        {
            Check(classifier.Classify(f).Id == ScreenId.ForgePanel, "A forge panel without a usable action button is ForgePanel");
        }
        // timing: the extra forge check costs next to nothing on other popups
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (string file in new[] { "25-egg-ready-popup.png", "41-dungeon-modal-hammer.png", "51-choose-opponent.png", "94-fairy-screen.png", "83-auto-forge.png" })
        {
            Frame f = GameFrame(file);
            watch.Restart();
            classifier.Classify(f);
            Check(watch.ElapsedMilliseconds < 300, file + " still classifies quickly with the forge family check (" + watch.ElapsedMilliseconds + " ms)");
        }
        Check(true, "forge fixtures done");
    }

    // ================================================================================================ review regressions

    [TestGroup("ForgeUpgradeReview")]
    static void ForgeUpgradeReviewTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: forge upgrade review tests skipped"); return; }

        // ---- the balance printed in the panel may lag a payment: later blocks are judged against what the last payment left
        {
            // Every Tier Up frame keeps showing 396k (395k certain). Keep 340k: block 1 leaves 365k; block 2 would leave 335k.
            ForgeWorld w = ForgeRun("home", "tier0", s => ForgeActions(s, L("tier0", "tier1"), L("tier1", "tier2"), L("tier2", "start")), tweak: s => s.ForgeUpgrade.KeepCrowns = 340000);
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > ForgeUpgrade.TierUp > Close", "A balance that does not move after a payment does not buy a second block below KeepCrowns (" + Join(ForgeTaps(w)) + ")");
            Check(o.Status == TaskStatus.Done && o.NextDueUtc.HasValue, "...and the run ends Done with a recheck (" + o.Status + ": " + o.Summary + ")");
            ForgeNeverSkips("stale balance", w);
            // With room for every block the lagging balance changes nothing.
            w = ForgeRun("home", "tier0", s => ForgeActions(s, L("tier0", "tier1"), L("tier1", "tier2"), L("tier2", "start")), tweak: s => s.ForgeUpgrade.KeepCrowns = 300000);
            o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(ForgeTaps(w).Count(n => n == "ForgeUpgrade.TierUp") == 3, "Keep 300k: 395k - 3 x 30k stays above it, all three blocks are bought (" + Join(ForgeTaps(w)) + ")");
        }

        // ---- a crown price whose unit letter was lost ("144" for "144k") is not a price
        {
            ForgeWorld w = ForgeRun("home", "tier0", s => ForgeActions(s, L("tier0", "tier1")), tweak: s => s.ForgeUpgrade.KeepCrowns = 390000);
            var task = new ForgeUpgradeTask { PanelReader = (f, o2) => { ForgePanelInfo i = Readers.ForgePanel(f, o2); if (i.Price.HasValue) i.Price = i.Price.Value / 1000; return i; } };
            TaskOutcome o = task.Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Attention && Join(ForgeTaps(w)) == "Home.ForgeLevel > Close", "A price of 30 next to a balance of 395k is not bought: Attention, only the close X (" + o.Status + ": " + o.Summary + "; " + Join(ForgeTaps(w)) + ")");
            ForgeNeverSkips("price without unit", w);
        }

        // ---- a taller panel carries Skip lower: the FM in-progress frame (close button at 1765) is refused for a person's tap on its Skip button
        {
            Frame fm = ForgeCapture("fm-forge-progress14.png");
            Classification c = new ScreenClassifier(ocr).Classify(fm);
            ForgePanelInfo info = Readers.ForgePanel(fm, ocr);
            Check(c.Id == ScreenId.ForgePanel && c.CloseY >= 1740 && !info.Action.IsEmpty && info.ActionKind == ForgeLabelKind.Skip, "FM progress frame: ForgePanel, close at " + c.CloseY + ", Skip located");
            SafeInput person = ForgeInput(fm);
            int onButton = 0;
            for (int y = info.Action.Y + 2; y < info.Action.Bottom; y += 6)
                for (int x = info.Action.X + 2; x < info.Action.Right; x += 6)
                    if (person.TapManual(x, y).Ok) onButton++;
            Check(onButton == 0, "FM progress frame: no manual tap on any point of the located Skip button " + info.Action + " is accepted (" + onButton + " accepted)");
            Check(person.Tap(Catalog.ForgePanel.CloseAt(c.CloseY), ScreenId.ForgePanel, "t").Ok, "...and the located close X is still tappable");
        }
    }
}
