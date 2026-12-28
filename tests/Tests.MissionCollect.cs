using System;
using System.Drawing;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Vision;

// 0.6.27 (the owner, 2026-12-25: "Can I be able to click here to claim my daily rally rewards"): a person's tap may press a finished mission's blue Collect
// Rewards on the clan's Missions tab, and nothing else there. The capture is the frame Anvil Aide refused that day. Nothing here touches an emulator.
public static partial class Tests
{
    /// <summary>The capture with the Collect Rewards button moved to <paramref name="top"/> or relabelled.</summary>
    static Frame McButton(string label, int top, Color fill, bool gem = false)
    {
        return AnnDraw(GameFrame("W52M:w52-missions-collect-rewards.png"), g =>
        {
            g.FillRectangle(Brushes.White, 750, 664, 190, 112);
            g.FillRectangle(new SolidBrush(fill), 758, top, 174, 82);
            using (var font = new Font("Arial", 30f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(label, font, Brushes.White, new RectangleF(758, top, 174, 82), fmt);
            if (gem) g.FillRectangle(new SolidBrush(Color.FromArgb(226, 38, 92)), 835, top + 4, 26, 26);
        });
    }

    // 0.6.30 (the owner, 2026-12-27: "I need to be able to start missions from here, too"): a person's tap may also press a mission's blue Rally.
    [TestGroup("MissionRally")]
    static void MissionRallyTests()
    {
        Check(Readers.ReadsRally("rally") && Readers.ReadsRally("raly") && !Readers.ReadsRally("rallies") && !Readers.ReadsRally("daily") && !Readers.ReadsRally("join")
            && !Readers.ReadsRally("buy") && !Readers.ReadsRally("skip") && !Readers.ReadsRally("collectrewards") && !Readers.ReadsRally(""), "Only Rally reads as Rally");
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the mission Rally checks are skipped"); return; }

        Frame live = GameFrame("W52M:w52-missions-rally.png");   // the frame Anvil Aide refused on 2026-12-27: levels 28, 29, 30 and a cut-off 32
        Classification c = new ScreenClassifier(ocr).Classify(live);
        Check(c.Id == ScreenId.ClanOtherTab && c.Confidence >= ScreenClassifier.Trusted, "The Missions list is a ClanOtherTab (" + c + ")");
        var faces = Readers.RallyButtonFaces(live).Where(b => !b.Red).ToList();
        Check(faces.Count == 3, "The three whole Rally buttons are found (" + string.Join(", ", faces) + ")");
        var device = new FakeDevice(live);
        var input = new SafeInput(device, ocr) { DryRun = true };
        foreach (RallyButton b in faces)
            foreach (var p in new[] { new Point(b.Rect.CenterX, b.Rect.CenterY), new Point(b.Rect.X + 12, b.Rect.Y + 12), new Point(b.Rect.Right - 12, b.Rect.Bottom - 12) })
            {
                InputResult t = input.TapManual(p.X, p.Y);
                Check(t.Ok, "Rally is pressed at " + p.X + "," + p.Y + " (" + t.Reason + ")");
            }
        foreach (RallyButton b in faces)
            foreach (var p in new[] { new Point(b.Rect.CenterX, b.Rect.Y - 40), new Point(b.Rect.CenterX, b.Rect.Bottom + 40), new Point(b.Rect.X - 60, b.Rect.CenterY), new Point(906, b.Rect.Y - 117) })
                Check(!input.TapManual(p.X, p.Y).Ok, "Beside Rally (the card, its info button) stays refused at " + p.X + "," + p.Y);
        foreach (var p in new[] { new Point(880, 72), new Point(960, 72), new Point(130, 72), new Point(416, 1488), new Point(662, 1488), new Point(70, 1524) })
            Check(!input.TapManual(p.X, p.Y).Ok, "The balances, the switch and the back arrow stay refused at " + p.X + "," + p.Y);

        Color blue = Color.FromArgb(0, 93, 255);
        InputResult drawn = new SafeInput(new FakeDevice(McButton("Rally", 674, blue)), ocr) { DryRun = true }.TapManual(845, 715);
        Check(drawn.Ok, "A blue Rally on another card is pressed (" + drawn.Reason + ")");
        Check(!new SafeInput(new FakeDevice(McButton("Rally", 674, Color.FromArgb(160, 160, 160))), ocr) { DryRun = true }.TapManual(845, 715).Ok, "A grey Rally is refused");
        Check(!new SafeInput(new FakeDevice(McButton("Rally", 674, blue, true)), ocr) { DryRun = true }.TapManual(845, 690).Ok, "A Rally with a pink gem mark is refused");
        Rect r0 = faces[0].Rect;
        foreach (var e in new[]
        {
            Tuple.Create("the Missions tab not selected", Layout.ClanTabBands[Layout.ClanMissionsTabIndex]),
            Tuple.Create("the switch not on Missions", Layout.RalliesSwitchOff),
            Tuple.Create("the button partly covered", new Rect(r0.X, r0.Bottom - 20, r0.Width, 20))
        })
        {
            Frame changed = GameFrame("W52M:w52-missions-rally.png");
            changed.Fill(e.Item2, 20, 22, 30);
            Check(!new SafeInput(new FakeDevice(changed), ocr) { DryRun = true }.TapManual(r0.CenterX, r0.Y + 30).Ok, "Rally is refused with " + e.Item1);
        }
        Check(!new SafeInput(new FakeDevice(live), null) { DryRun = true }.TapManual(faces[0].Rect.CenterX, faces[0].Rect.CenterY).Ok, "Without text recognition Rally is refused");
    }

    [TestGroup("MissionCollect")]
    static void MissionCollectTests()
    {
        Check(Readers.ReadsCollectRewards("collectrewards") && Readers.ReadsCollectRewards("collectreward") && !Readers.ReadsCollectRewards("rally") && !Readers.ReadsCollectRewards("collect")
            && !Readers.ReadsCollectRewards("collectall") && !Readers.ReadsCollectRewards(""), "Only Collect Rewards reads as Collect Rewards");
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the mission Collect checks are skipped"); return; }

        Frame live = GameFrame("W52M:w52-missions-collect-rewards.png");
        var input = new SafeInput(new FakeDevice(live), ocr) { DryRun = true };
        foreach (var p in new[] { new Point(873, 725), new Point(891, 720), new Point(845, 702) })   // where the owner pressed on 2026-12-25
        {
            InputResult t = input.TapManual(p.X, p.Y);
            Check(t.Ok, "Collect Rewards is pressed at " + p.X + "," + p.Y + " (" + t.Reason + ")");
        }
        foreach (var p in new[] { new Point(837, 1018), new Point(837, 1332), new Point(906, 330), new Point(906, 860), new Point(848, 574), new Point(960, 70), new Point(880, 85),
            new Point(662, 1488), new Point(416, 1488), new Point(70, 1524), new Point(300, 620), new Point(845, 800), new Point(845, 640) })
            Check(!input.TapManual(p.X, p.Y).Ok, "The rest of the Missions tab stays refused at " + p.X + "," + p.Y);

        Color blue = Color.FromArgb(0, 93, 255);
        Frame moved = McButton("Collect\nRewards", 1300, blue);
        var second = new SafeInput(new FakeDevice(moved), ocr) { DryRun = true };
        InputResult m = second.TapManual(845, 1340);
        Check(m.Ok, "The button is found where another card puts it (" + m.Reason + ")");
        Check(!second.TapManual(845, 715).Ok, "...and its old place is refused");
        foreach (string word in new[] { "Buy", "Leave", "Cancel", "Collect", "Skip" })
            Check(!new SafeInput(new FakeDevice(McButton(word, 674, blue)), ocr) { DryRun = true }.TapManual(845, 715).Ok, "A blue " + word + " there is refused");
        Check(!new SafeInput(new FakeDevice(McButton("Collect\nRewards", 674, Color.FromArgb(160, 160, 160))), ocr) { DryRun = true }.TapManual(845, 715).Ok, "A grey one is refused");
        Check(!new SafeInput(new FakeDevice(McButton("Collect\nRewards", 674, blue, true)), ocr) { DryRun = true }.TapManual(845, 690).Ok, "A pink gem mark on it is refused");
        Check(!new SafeInput(new FakeDevice(live), null) { DryRun = true }.TapManual(873, 725).Ok, "Without text recognition it is refused");
    }
}
