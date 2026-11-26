using System;
using System.Drawing;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Vision;

// The dungeon "Complete" popup (live 2026-11-19 19:06, research\live-w19\w19-dungeon-complete.png): a won Hammer Thief fight ("Difficulty 18 - 9") shows
// the white panel with "Hammer Thief", "Complete", the reward (hammer 267, crown 24.1k) and one blue Collect, over the battle's "Leaving does not consume
// keys" and Leave. 0.4.7 did not know it: the Dungeons task stopped on it and every later round failed as "the game did not start". 0.4.8 recognises it
// (ScreenId.DungeonResult, Title "Complete") and takes the reward with one verified Collect. Nothing here touches an emulator.
public static partial class Tests
{
    const string W19Complete = "W19:w19-dungeon-complete.png";

    static Frame CompDraw(Action<Graphics> draw)
    {
        using (Bitmap bmp = GameFrame(W19Complete).ToBitmap())
        using (Graphics g = Graphics.FromImage(bmp))
        {
            draw(g);
            return Frame.FromBitmap(bmp);
        }
    }

    [TestGroup("DungeonComplete")]
    static void DungeonCompleteTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        var cls = new ScreenClassifier(GameOcr());
        Frame won = GameFrame(W19Complete);
        Classification c = cls.Classify(won);
        Check(c.Id == ScreenId.DungeonResult && c.Confidence >= ScreenClassifier.Trusted && c.Title == "Complete", "the live capture of 2026-11-19 19:06 is DungeonResult Complete (" + c + "; " + c.Title + ")");
        Check(c.Button.X >= 380 && c.Button.Right <= 700 && c.Button.Y >= 1030 && c.Button.Bottom <= 1200, "its Collect button is located (" + c.Button + ")");
        Rect btn = c.Button;
        Func<int, int, bool> onCollect = (x, y) => x >= btn.X && x <= btn.Right && y >= btn.Y && y <= btn.Bottom;

        Check(new ScreenClassifier(null).Classify(won).Id != ScreenId.DungeonResult, "without OCR it is not DungeonResult");
        Check(cls.Classify(CompDraw(g => g.FillEllipse(new SolidBrush(Color.FromArgb(255, 60, 200)), 360, 880, 40, 40))).Id != ScreenId.DungeonResult, "a pink gem on the panel: not DungeonResult");
        Check(cls.Classify(CompDraw(g => g.FillRectangle(Brushes.Red, 700, 700, 70, 70))).Id != ScreenId.DungeonResult, "a red X in the panel's corner: not DungeonResult");
        Check(cls.Classify(CompDraw(g => g.FillRectangle(Brushes.White, 200, 1500, 680, 160))).Id != ScreenId.DungeonResult, "without the dungeon's \"consume keys\" line: not DungeonResult");
        Check(cls.Classify(CompDraw(g => g.FillRectangle(Brushes.White, 310, 740, 460, 120))).Id != ScreenId.DungeonResult, "without the word Complete: not DungeonResult");
        Check(cls.Classify(CompDraw(g => g.FillRectangle(new SolidBrush(Color.FromArgb(0, 100, 255)), 320, 960, 440, 60))).Id != ScreenId.DungeonResult, "a second blue button: not DungeonResult");
        Check(cls.Classify(GameFrame(W17Defeat)).Title == "Defeat", "the Defeat capture is still Defeat");

        // the Okay target is refused on the Collect button, and the Collect target on the Defeat popup's Okay
        {
            var r = NewSafeInput(new FakeDevice(won)).Tap(Catalog.DungeonResult.OkayAt(c.Button), ScreenId.DungeonResult, "test");
            Check(!r.Ok, "Okay is refused on the Complete popup (" + r + ")");
            Classification def = cls.Classify(GameFrame(W17Defeat));
            var r2 = NewSafeInput(new FakeDevice(GameFrame(W17Defeat))).Tap(Catalog.DungeonResult.CollectAt(def.Button), ScreenId.DungeonResult, "test");
            Check(!r2.Ok, "Collect is refused on the Defeat popup (" + r2 + ")");
        }

        // the navigator takes the reward with one Collect, then carries on
        Frame home = GameFrame(W16Home);
        {
            var sd = new ScriptedDevice(won);
            sd.OnTap = (x, y, d) => { if (onCollect(x, y)) d.Script = n => home; };
            NavResult nav = new Navigator(AnnInput(sd)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(nav.Arrived && sd.Taps.Count == 1, "over the Complete popup: one Collect tap, then Home (" + nav + "; taps " + string.Join(" ", sd.Taps) + ")");
        }
        {
            var sd = new ScriptedDevice(won);
            NavResult nav = new Navigator(AnnInput(sd)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(!nav.Arrived && nav.Blocker == Blocker.Stuck && sd.Taps.Count == 1, "a Complete popup that stays: Collect is tapped once only (" + nav + "; taps " + sd.Taps.Count + ")");
        }
        {
            var sd = new ScriptedDevice(won);
            var input = AnnInput(sd); input.DryRun = true;
            new Navigator(input).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(sd.Taps.Count == 0, "dry run: nothing is sent");
        }
    }
}
