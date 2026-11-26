using System;
using System.Drawing;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Vision;

// The dungeon "Defeat" popup (live 2026-11-17 19:13, research\live-w17\w17-dungeon-defeat.png): a lost dungeon fight ("Difficulty 18 - 9") shows a
// white panel with a red "Defeat", "Improve your power and try again!" and one blue Okay, over the battle's "Leaving does not consume keys" and Leave.
// 0.3.20 did not know it: the Dungeons task stopped on it and every later round failed as "the game did not start". 0.3.21 recognises it
// (ScreenId.DungeonResult) and closes it with one verified Okay. Nothing here touches an emulator.
public static partial class Tests
{
    const string W17Defeat = "W17:w17-dungeon-defeat.png";

    static Frame DefDraw(Action<Graphics> draw)
    {
        using (Bitmap bmp = GameFrame(W17Defeat).ToBitmap())
        using (Graphics g = Graphics.FromImage(bmp))
        {
            draw(g);
            return Frame.FromBitmap(bmp);
        }
    }

    static bool DefTapOnOkay(int x, int y) { return x >= 392 && x <= 688 && y >= 1044 && y <= 1190; }

    [TestGroup("DungeonDefeat")]
    static void DungeonDefeatTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        var cls = new ScreenClassifier(GameOcr());
        Frame defeat = GameFrame(W17Defeat);
        Classification c = cls.Classify(defeat);
        Check(c.Id == ScreenId.DungeonResult && c.Confidence >= ScreenClassifier.Trusted, "the live capture of 2026-11-17 19:13 is DungeonResult (" + c + ")");
        Check(c.Button.X >= 380 && c.Button.Right <= 700 && c.Button.Y >= 1030 && c.Button.Bottom <= 1200, "its Okay button is located (" + c.Button + ")");

        Check(new ScreenClassifier(null).Classify(defeat).Id != ScreenId.DungeonResult, "without OCR it is not DungeonResult");
        Check(cls.Classify(DefDraw(g => g.FillEllipse(new SolidBrush(Color.FromArgb(255, 60, 200)), 360, 880, 40, 40))).Id != ScreenId.DungeonResult, "a pink gem on the panel: not DungeonResult");
        Check(cls.Classify(DefDraw(g => g.FillRectangle(Brushes.Red, 700, 700, 70, 70))).Id != ScreenId.DungeonResult, "a red X in the panel's corner: not DungeonResult");
        Check(cls.Classify(DefDraw(g => g.FillRectangle(Brushes.White, 200, 1500, 680, 160))).Id != ScreenId.DungeonResult, "without the dungeon's \"consume keys\" line: not DungeonResult");
        Check(cls.Classify(DefDraw(g => g.FillRectangle(Brushes.White, 310, 740, 460, 120))).Id != ScreenId.DungeonResult, "without the word Defeat: not DungeonResult");
        Check(cls.Classify(DefDraw(g => g.FillRectangle(new SolidBrush(Color.FromArgb(0, 100, 255)), 320, 960, 440, 60))).Id != ScreenId.DungeonResult, "a second blue button: not DungeonResult");
        Check(cls.Classify(AnnFrame(AnnFresh)).Id == ScreenId.Announcement, "the Skin Giveaway announcement is still an Announcement");

        // the navigator closes it with one Okay, then carries on
        Frame home = GameFrame(W16Home);
        {
            var sd = new ScriptedDevice(defeat);
            sd.OnTap = (x, y, d) => { if (DefTapOnOkay(x, y)) d.Script = n => home; };
            NavResult nav = new Navigator(AnnInput(sd)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(nav.Arrived && sd.Taps.Count == 1, "over the Defeat popup: one Okay tap, then Home (" + nav + "; taps " + string.Join(" ", sd.Taps) + ")");
        }
        {
            var sd = new ScriptedDevice(defeat);
            NavResult nav = new Navigator(AnnInput(sd)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(!nav.Arrived && nav.Blocker == Blocker.Stuck && sd.Taps.Count == 1, "a Defeat popup that stays: Okay is tapped once only (" + nav + "; taps " + sd.Taps.Count + ")");
        }
        {
            var sd = new ScriptedDevice(defeat);
            var input = AnnInput(sd); input.DryRun = true;
            new Navigator(input).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(sd.Taps.Count == 0, "dry run: nothing is sent");
        }
    }
}
