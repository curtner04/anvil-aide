using System;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The first Ghost Town window AA met in the real game (live 2026-11-14 19:55, research\live-w14\dungeons): a dark night picture, difficulty 17-8,
// "Reward: 571" beside a green ticket, keys 2/2, blue Sweep Last and Enter. AA 0.3.8 swept Hammer Thief x2, then called this window unknown (its
// rule wanted a strongly coloured picture, and the night sky is barely coloured) and stopped with "needs a capture". The window is now told by its
// layout (the picture ending where the white panel starts, the grey reward bar, the two buttons), whatever the picture looks like.
// Nothing here touches an emulator.
public static partial class Tests
{
    const string GtFile = "w14-dungeon-ghost-town-window.png", GtModal = "modal-ghost-town";

    static Frame GtLive() { return Frame.FromPng(Path.Combine(project, "research", "live-w14", "dungeons", GtFile)); }

    [TestGroup("DungeonGhostTown")]
    static void DungeonGhostTownTests()
    {
        Frame live = GtLive();

        // ---- the classifier: the live window, with and without OCR; the Hammer Thief windows still pass
        Check(new ScreenClassifier(null).Classify(live).Id == ScreenId.DungeonModal, "GhostTown: the live Ghost Town window is the dungeon window (no OCR)");
        if (GameOcr() != null) Check(new ScreenClassifier(GameOcr()).Classify(live).Id == ScreenId.DungeonModal, "GhostTown: the live Ghost Town window is the dungeon window (with OCR)");
        foreach (string file in new[] { "41-dungeon-modal-hammer.png", "41b-check.png" })
            Check(new ScreenClassifier(null).Classify(GameFrame(file)).Id == ScreenId.DungeonModal, "GhostTown: " + file + " is still the dungeon window");
        Check(new ScreenClassifier(null).Classify(BattBlueModal()).Id == ScreenId.DungeonModal, "GhostTown: the blue-button test window is still the dungeon window");

        // ---- edited copies that are not the window's layout are not the dungeon window
        {
            Frame noBar = BattCopy(live); noBar.Fill(new Rect(248, 941, 584, 72), 255, 255, 255);
            Check(new ScreenClassifier(null).Classify(noBar).Id != ScreenId.DungeonModal, "GhostTown: without the grey reward bar it is not the dungeon window");
            Frame whitePicture = BattCopy(live); whitePicture.Fill(new Rect(170, 490, 740, 290), 255, 255, 255);
            Check(new ScreenClassifier(null).Classify(whitePicture).Id != ScreenId.DungeonModal, "GhostTown: with a white panel where the picture is it is not the dungeon window");
            Frame higherPanel = BattCopy(live); higherPanel.Fill(new Rect(170, 740, 740, 40), 255, 255, 255);
            Check(new ScreenClassifier(null).Classify(higherPanel).Id != ScreenId.DungeonModal, "GhostTown: a white panel that starts higher than y 780 is not the dungeon window");
            Frame barOnly = BattCopy(live); barOnly.Fill(new Rect(240, 1205, 600, 55), 255, 255, 255);
            Check(new ScreenClassifier(null).Classify(barOnly).Id != ScreenId.DungeonModal, "GhostTown: without the Sweep Last and Enter buttons it is not the dungeon window");
        }

        // ---- no other research capture became a dungeon window
        foreach (var e in ExpectedScreens.Where(x => x.id != ScreenId.DungeonModal))
        {
            Frame f = GameFrame(e.file);
            Check(new ScreenClassifier(null).Classify(f).Id != ScreenId.DungeonModal, "GhostTown: " + e.file + " is not a dungeon window");
        }

        // ---- the reader
        IOcr ocr = GameOcr();
        if (ocr != null)
        {
            DungeonModalInfo m = Readers.DungeonModal(live, ocr);
            Check(m.Name == "Ghost Town" && m.Difficulty == "17-8" && m.Keys == 2 && m.MaxKeys == 2 && m.SweepEnabled && m.EnterEnabled && m.ArrowLeft && !m.ArrowRight
                    && m.RewardAmount == 571 && !m.RewardHammers.HasValue && m.Confidence == 1,
                "GhostTown: the reader sees Ghost Town 17-8, reward 571, keys 2/2, blue Sweep Last and Enter, left arrow only (read " + Describe(m) + ")");
            DungeonModalInfo hammer = Readers.DungeonModal(GameFrame("41-dungeon-modal-hammer.png"), ocr);
            Check(hammer.RewardHammers == 267 && hammer.RewardCrowns == 24100 && !hammer.RewardAmount.HasValue, "GhostTown: Hammer Thief's two-amount reward is still read as hammers and crowns (read " + Describe(hammer) + ")");
        }
        else Check(true, "No OCR engine: the Ghost Town reader checks skipped");

        // ---- SafeInput on the live window: Sweep Last passes, Enter needs the dungeon-fight guard, the close X passes
        {
            SafeInput input = NewSafeInput(new FakeDevice(live));
            input.SaveDiagnostics = false;
            InputResult sweep = input.Tap(Catalog.DungeonModal.SweepLast, ScreenId.DungeonModal, "dungeons");
            Check(sweep.Ok, "GhostTown: Sweep Last on the live window passes SafeInput (" + sweep + ")");
            InputResult enter = input.Tap(Catalog.DungeonModal.Enter, ScreenId.DungeonModal, "dungeons");
            Check(!enter.Ok && enter.Refusal == Refusal.GuardOff, "GhostTown: Enter is refused while the dungeon-fight guard is off (" + enter + ")");
            InputResult close = input.Tap(Catalog.DungeonModal.Close, ScreenId.DungeonModal, "dungeons");
            Check(close.Ok, "GhostTown: the close X on the live window passes SafeInput (" + close + ")");
        }

        // ---- the task: Hammer Thief then the live Ghost Town window, both swept (0.3.8 stopped at Ghost Town with "needs a capture")
        {
            var d = new BattDungeons { Keys = new[] { 2, 2, 0, 0 } };
            var sim = new BattSim(BHome).Register(BModal, BattBlueModal()).Register(GtModal, live).Standard();
            sim.Link(BDungeons, "Dungeons.Open0", () => { d.Opened = 0; return BModal; });
            sim.Link(BDungeons, "Dungeons.Open1", () => { d.Opened = 1; return GtModal; });
            foreach (string modal in new[] { BModal, GtModal })
            {
                string here = modal;
                sim.Link(here, "DungeonModal.SweepLast", () => { d.Keys[d.Opened]--; return here; });
                sim.Link(here, "DungeonModal.Close", BDungeons);
            }
            var env = BattNewEnv(sim, BattDungeonSettings());
            TaskOutcome o = BattDungeonTask(d).Run(env.Ctx);
            string[] expected = { "Nav.Dungeons", "Dungeons.Open0", "DungeonModal.SweepLast", "DungeonModal.SweepLast", "DungeonModal.Close",
                "Dungeons.Open1", "DungeonModal.SweepLast", "DungeonModal.SweepLast", "DungeonModal.Close", "Nav.CloseDungeons" };
            Check(env.Names.SequenceEqual(expected), "GhostTown: the task sweeps Hammer Thief, then the live Ghost Town window twice, and goes home [" + env.Taken + "]");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("Hammer Thief x2") && o.Summary.Contains("Ghost Town x2"), "GhostTown: the outcome names both sweeps (" + o.Summary + ")");
            Check(env.Sim.Current == BHome, "GhostTown: the game is left on Home");
            BattAssertSafe("Ghost Town sweep", env, "dungeons");
        }
    }
}
