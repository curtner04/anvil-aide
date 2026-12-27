using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Vision;

public static partial class Tests
{
    static string oldFixtures { get { return Path.Combine(project, "research", "old-fm-fixtures"); } }

    /// <summary>The screen on every research capture (looked at one by one).</summary>
    static readonly (string file, ScreenId id)[] ExpectedScreens =
    {
        ("00-launch.png", ScreenId.OfflineReward), ("01-home.png", ScreenId.OfflineReward),
        ("02-home.png", ScreenId.Home), ("03-home-after-pvp.png", ScreenId.Home), ("04-home-final.png", ScreenId.Home), ("05-home-idle.png", ScreenId.Home),
        ("10-self-stats-top.png", ScreenId.OwnProfile), ("11-self-stats-scrolled.png", ScreenId.OwnProfile), ("12-self-stats-scrolled2.png", ScreenId.OwnProfile),
        ("20-spt-menu.png", ScreenId.Skills),
        ("21-pets.png", ScreenId.Pets), ("22-pets-now.png", ScreenId.Pets), ("23-pets-ready.png", ScreenId.Pets), ("24-pets-both-ready.png", ScreenId.Pets),
        ("25-egg-ready-popup.png", ScreenId.PetReady),
        ("26-reveal-a.png", ScreenId.PetReveal), ("26-reveal-b.png", ScreenId.PetReveal), ("26-reveal-c.png", ScreenId.PetReveal),
        ("27-pets-after-hatch.png", ScreenId.Pets), ("28-empty-slot-popup.png", ScreenId.PetReady),
        ("29a-left-started.png", ScreenId.Pets), ("29b-right-ready-popup.png", ScreenId.PetReady), ("29c-right-reveal.png", ScreenId.PetReveal),
        ("29d-right-empty.png", ScreenId.Pets), ("29e-right-empty-popup.png", ScreenId.PetReady), ("29f-both-started.png", ScreenId.Pets),
        ("30-tech-root.png", ScreenId.TechRoot), ("31-tech-power-top.png", ScreenId.TechTree), ("32-tech-power-scroll1.png", ScreenId.TechTree),
        ("33-tech-node-panel-locked.png", ScreenId.TechPanel),
        ("40-dungeons.png", ScreenId.Dungeons), ("41-dungeon-modal-hammer.png", ScreenId.DungeonModal), ("41b-check.png", ScreenId.DungeonModal),
        ("50-skull-menu.png", ScreenId.PvpLeague), ("51-choose-opponent.png", ScreenId.ChooseOpponent), ("52-opp-profile-top.png", ScreenId.OpponentProfile),
        ("53-back-to-choose.png", ScreenId.ChooseOpponent), ("54-battle-1.png", ScreenId.PvpBattle), ("55-battle-2.png", ScreenId.PvpBattle),
        ("56-battle-3.png", ScreenId.PvpResult), ("57-battle-4.png", ScreenId.PvpResult),
        ("60-clan-entry.png", ScreenId.ClanJoin), ("61-clan-search.png", ScreenId.ClanJoin),
        ("70-shop-top.png", ScreenId.Shop), ("71-shop-scroll1.png", ScreenId.Shop), ("72-shop-scroll2.png", ScreenId.Shop),
        ("80-forge-level-panel.png", ScreenId.ForgePanel), ("81-forge-item.png", ScreenId.ForgedItem), ("82-after-sell.png", ScreenId.Home), ("83-auto-forge.png", ScreenId.AutoForge),
        ("90-bluestacks-exit-window.png", ScreenId.Unknown),
        ("91-after-reopen.png", ScreenId.OfflineReward), ("92-home-after-reopen.png", ScreenId.Home), ("93-home-before-fairy.png", ScreenId.Home),
        ("94-fairy-screen.png", ScreenId.FairyPopup), ("95-scroll-icon-screen.png", ScreenId.ProgressPass), ("96-home.png", ScreenId.Home),
        ("97-fairy-topright-button.png", ScreenId.FairyChooser), ("98a-fairy-left.png", ScreenId.FairyChooser), ("98b-fairy-right.png", ScreenId.FairyChooser),
        ("99a-fairy-after-close.png", ScreenId.FairyPopup), ("99b-fairy-second-button.png", ScreenId.FairyPopup), ("99c-fairy-restored.png", ScreenId.FairyPopup), ("99d-home.png", ScreenId.Home),
        // wave 3 live captures (2026-11-05): Forge tree pages, the tech panel of a node researching itself (Skip/Cancel)
        ("w3-now.png", ScreenId.Home), ("w3-techroot.png", ScreenId.TechRoot), ("w3-pets.png", ScreenId.Pets),
        ("w3-forge-tree-bottom.png", ScreenId.TechTree), ("w3-forge-tree-3.png", ScreenId.TechTree), ("w3-forge-tree-5.png", ScreenId.TechTree),
        ("w3-forge-tree-7.png", ScreenId.TechTree), ("w3-tech-panel-researching.png", ScreenId.TechPanel),
        ("w3-pets-1h57.png", ScreenId.Pets), ("w3-offline-reward-manual.png", ScreenId.OfflineReward),
        ("w3-offline-reward-collecting.png", ScreenId.OfflineReward), ("w3-home-before-reward.png", ScreenId.Home),
        ("w3-offline-reward-grey.png", ScreenId.OfflineReward), ("w3-forged-item.png", ScreenId.ForgedItem),
        ("w3-close-dialog-confirm.png", ScreenId.Landscape), ("w3-league-after-fight.png", ScreenId.Home),
        // live 2026-11-05 10:00-12:29: the server maintenance screen, then the Offline Reward popup over a black screen after the reconnect
        ("w4-servers-maintenance.png", ScreenId.ConnectionLost), ("w4-offline-reward-black.png", ScreenId.OfflineReward),
        ("w4-offline-reward-black-2.png", ScreenId.OfflineReward), ("w4-maintenance-notice.png", ScreenId.Maintenance),
        ("w4-maintenance-notice-merged.png", ScreenId.Maintenance),
        // live 2026-11-05 afternoon (research\live-w5): the owner joined the clan EmberHold. The Members tab, the Missions tab, Home after the clan page's red X,
        // and a Home whose forge timer ("5h 50m") the OCR misreads
        ("w5-clan-members.png", ScreenId.ClanMembers), ("w5-clan-members-2.png", ScreenId.ClanMembers), ("w5-clan-missions.png", ScreenId.ClanOtherTab),
        ("w5-clan-closed-home.png", ScreenId.Home), ("w5-home-forge-timer-5h50m.png", ScreenId.Home),
        // live 2026-11-05 20:58: the game had closed and BlueStacks showed its own home screen (1920x1080); reopened, the game came back on the Offline Reward
        ("w5-bluestacks-launcher.png", ScreenId.Landscape), ("w5-offline-after-relaunch.png", ScreenId.OfflineReward),
        // live 2026-11-05 22:04: Level 20 claimed, 3 of 10 tier blocks bought, the next one ("Tier Up 131k" in red, grey face 163) unaffordable with 99.6k
        ("w5-forge-tierup-grey.png", ScreenId.ForgePanel),
        // live 2026-11-06 05:09: EmberHold with 5 members, a rank section "R3 3/7" and a red notification dot on the Missions tab
        ("w6-clan-members-5-dot.png", ScreenId.ClanMembers),
        // live 2026-11-05 22:26 through Anvil Aide's own raw screencap: after a force-stop BlueStacks' home screen is PORTRAIT; only the app in front tells
        ("w5-bluestacks-launcher-portrait.png", ScreenId.Unknown),
        // the retired FM app's forge frames (iPhone, normalised to 1080x1920, not the BlueStacks layout). The panel with its close button off the
        // centre column (tier14, start14, complete13) is Unknown: no tap is possible there. progress14 happens to be centred: ForgePanel, Skip forbidden.
        ("fm-forge-progress14.png", ScreenId.ForgePanel), ("fm-forge-tier14.png", ScreenId.Unknown), ("fm-forge-start14.png", ScreenId.Unknown),
        ("fm-forge-complete13.png", ScreenId.Unknown), ("fm-forge-home-complete13.png", ScreenId.Home)
    };

    static readonly (string file, ScreenId id)[] ExpectedOldScreens =
    {
        ("home-offline-rewards.png", ScreenId.Home), ("maintenance-announcement-before.png", ScreenId.Maintenance), ("offline-reward-collect.png", ScreenId.OfflineReward),
        ("pet-reveal-blue-star.png", ScreenId.PetReveal), ("pet-reveal-purple.png", ScreenId.PetReveal),
        ("pets-empty-left.png", ScreenId.Pets), ("pets-empty-right.png", ScreenId.Pets), ("pets-ready-blue-near-paid-slot.png", ScreenId.Pets), ("pets-ready-near-paid-slot.png", ScreenId.Pets),
        ("premium-skip.png", ScreenId.Unknown), ("tech-belt-level.png", ScreenId.TechPanel), ("tech-category-complete.png", ScreenId.TechRoot), ("tech-research-timer.png", ScreenId.TechPanel)
    };

    static IEnumerable<(string path, ScreenId id)> AllExpected()
    {
        foreach (var e in ExpectedScreens) yield return (Path.Combine(captures, e.file), e.id);
        foreach (var e in ExpectedOldScreens) yield return (Path.Combine(oldFixtures, e.file), e.id);
    }

    static WindowsOcr gameOcr;
    static bool gameOcrTried;
    /// <summary>The Windows OCR engine, or null on a PC without one (OCR-dependent checks are then skipped).</summary>
    static IOcr GameOcr()
    {
        if (!gameOcrTried)
        {
            gameOcrTried = true;
            string problem;
            WindowsOcr o;
            if (WindowsOcr.TryCreate(out o, out problem)) gameOcr = o;
            else Console.WriteLine("SKIP OCR-dependent game checks: " + problem);
        }
        return gameOcr;
    }

    [TestGroup("GameClassifier")]
    static void GameClassifierTests()
    {
        var classifier = new ScreenClassifier(GameOcr());
        bool diag = Environment.GetEnvironmentVariable("AA_GAME_DIAG") == "1";
        var times = new List<long>();
        int wrong = 0;
        foreach (var e in AllExpected())
        {
            Frame f = Frame.FromPng(e.path);
            var watch = Stopwatch.StartNew();
            Classification c = classifier.Classify(f);
            times.Add(watch.ElapsedMilliseconds);
            string name = Path.GetFileName(e.path);
            bool ok = c.Id == e.id && (e.id == ScreenId.Unknown || c.Confidence >= ScreenClassifier.Trusted);
            if (!ok) wrong++;
            Check(ok, name + " is " + e.id + (ok ? "" : " (got " + c + ")"));
            if (diag) Console.WriteLine("INFO " + name + " " + c.Id + " close " + classifier.LastFacts?.CloseButtonY + " dim " + classifier.LastFacts?.Dimming);
            if (diag && !ok) Console.WriteLine("DIAG " + name + ": " + c + " | dim " + classifier.LastFacts?.Dimming + " close " + classifier.LastFacts?.CloseButtonY + " navX " + classifier.LastFacts?.NavCloseSlot + " topL " + classifier.LastFacts?.TopLeftLum);
        }
        Console.WriteLine("classifier: " + wrong + " wrong, median " + times.OrderBy(t => t).ElementAt(times.Count / 2) + " ms, max " + times.Max() + " ms");
    }

    /// <summary>A black frame with white text lines in the middle, like the game's dark connection dialogs.</summary>
    static Frame DarkDialog(params string[] lines)
    {
        using (var bmp = new System.Drawing.Bitmap(1080, 1920))
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.Clear(System.Drawing.Color.FromArgb(8, 10, 16));
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var font = new System.Drawing.Font("Arial", 44, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel))
                for (int i = 0; i < lines.Length; i++) g.DrawString(lines[i], font, System.Drawing.Brushes.White, 120, 800 + i * 70);
            return Frame.FromBitmap(bmp);
        }
    }

    // The one allowed slip between two screens (2026-11-06): the clan member list, read less surely (shifted, faded), is the leave-only clan
    // page. There only the verified red X can be tapped and nothing is read, so the scan always gets back Home instead of stalling on an
    // Unknown page. Never the reverse: another clan tab is never taken for the member list.
    static bool LeaveOnlyClan(ScreenId truth, ScreenId got)
    {
        return truth == ScreenId.ClanMembers && got == ScreenId.ClanOtherTab;
    }

    static Frame Shifted(Frame f, int dy)
    {
        var copy = new Frame(f.Width, f.Height);
        for (int y = 0; y < f.Height; y++)
        {
            int sy = y - dy;
            if (sy < 0 || sy >= f.Height) continue;
            Buffer.BlockCopy(f.Bgra, sy * f.Width * 4, copy.Bgra, y * f.Width * 4, f.Width * 4);
        }
        return copy;
    }

    [TestGroup("GameClassifierRobustness")]
    static void GameClassifierRobustnessTests()
    {
        var classifier = new ScreenClassifier(GameOcr());
        Func<Frame, ScreenId> id = f => classifier.Classify(f).Id;

        // other resolutions: a 720x1280 (and a 2160x3840) copy of every capture is the same screen
        int mismatches = 0;
        foreach (var e in AllExpected())
        {
            Frame f = Frame.FromPng(e.path);
            if (!f.IsReference) continue;
            foreach (int w in new[] { 720, 1440 })
            {
                Frame small = f.Resize(w, w * 16 / 9);
                ScreenId got = id(small);
                if (got != e.id) { mismatches++; Console.WriteLine("DIAG scaled " + w + " " + Path.GetFileName(e.path) + ": " + got + " instead of " + e.id); }
            }
        }
        Check(mismatches == 0, "Every capture classifies the same when the emulator runs at 720x1280 or 1440x2560 (" + mismatches + " mismatches)");

        // nothing that is not a known screen is ever given a known id
        var rng = new Random(11);
        var noise = new Frame(1080, 1920);
        for (int i = 0; i < noise.Bgra.Length; i += 4) { noise.Bgra[i] = (byte)rng.Next(256); noise.Bgra[i + 1] = (byte)rng.Next(256); noise.Bgra[i + 2] = (byte)rng.Next(256); }
        var white = new Frame(1080, 1920); white.Fill(white.Bounds, 255, 255, 255);
        Check(id(noise) == ScreenId.Unknown && id(new Frame(1080, 1920)) == ScreenId.Unknown && id(white) == ScreenId.Unknown, "Noise, an all-black and an all-white frame are Unknown");
        Check(id(new Frame(1920, 1080)) == ScreenId.Landscape && id(new Frame(1280, 720)) == ScreenId.Landscape && id(new Frame(960, 540)) == ScreenId.Landscape, "Wide frames are Landscape (the launcher or the Play page)");
        Check(id(new Frame(390, 379)) == ScreenId.Unknown && id(new Frame(261, 148)) == ScreenId.Unknown && id(new Frame(1000, 1000)) == ScreenId.Unknown && id(new Frame(1080, 1800)) == ScreenId.Unknown, "Odd shapes (a dialog crop, a square, 3:5) are Unknown, not Landscape");

        // a darkened page with nothing on it is not a popup
        foreach (string file in new[] { "02-home.png", "21-pets.png", "30-tech-root.png", "40-dungeons.png", "50-skull-menu.png" })
            Check(id(Dimmed(Capture(file), 0.1)) == ScreenId.Unknown && id(Dimmed(Capture(file), 0.01)) == ScreenId.Unknown, "A dimmed " + file + " without a popup is Unknown");

        // a frame shifted by a few pixels (layout drift) is still the same screen or Unknown, never another screen
        int wrong = 0, total = 0, leaveOnly = 0;
        foreach (var e in AllExpected())
        {
            Frame f = Frame.FromPng(e.path);
            if (!f.IsReference) continue;
            foreach (int dy in new[] { 2, 13, 40, -25, 120 })
            {
                total++;
                ScreenId got = id(Shifted(f, dy));
                if (got != e.id && LeaveOnlyClan(e.id, got)) { leaveOnly++; Console.WriteLine("DIAG shifted " + dy + " " + Path.GetFileName(e.path) + ": the leave-only clan page"); }
                else if (got != e.id && got != ScreenId.Unknown) { wrong++; Console.WriteLine("DIAG shifted " + dy + " " + Path.GetFileName(e.path) + ": " + got + " instead of " + e.id); }
            }
        }
        Check(wrong == 0, "A frame shifted by 2..120 px is never taken for a different screen (" + total + " frames, " + wrong + " wrong, " + leaveOnly + " the leave-only clan page)");

        // pieces of two screens glued together are not a screen
        Frame top = Capture("02-home.png"), bottom = Capture("21-pets.png");
        var glued = new Frame(1080, 1920, (byte[])top.Bgra.Clone());
        Buffer.BlockCopy(bottom.Bgra, 960 * 1080 * 4, glued.Bgra, 960 * 1080 * 4, 960 * 1080 * 4);
        ScreenId gluedId = id(glued);
        Check(gluedId == ScreenId.Unknown || gluedId == ScreenId.Pets, "The top of Home on the bottom of Pets is Unknown or Pets (" + gluedId + ")");

        // text-only blockers, drawn as dark dialogs (their real wording is not captured yet)
        if (GameOcr() != null)
        {
            Check(id(DarkDialog("Connection lost.", "Tap to reconnect")) == ScreenId.ConnectionLost, "A dark 'Tap to reconnect' screen is ConnectionLost");
            Check(id(DarkDialog("You are logged in on", "another device.")) == ScreenId.LoggedInElsewhere, "A dark 'logged in on another device' screen is LoggedInElsewhere");
            Check(id(DarkDialog("The servers are under maintenance.", "Please try again later.")) == ScreenId.Maintenance, "A dark 'under maintenance' screen is Maintenance");
            Check(id(DarkDialog("Welcome back, hero!", "Loading the forge...")) == ScreenId.Unknown, "Other dark text is Unknown");
            Check(new ScreenClassifier().Classify(DarkDialog("Tap to reconnect")).Id == ScreenId.Unknown, "Without an OCR engine the text-only blockers stay Unknown");
        }

        // speed
        var watch = Stopwatch.StartNew();
        int n = 0;
        foreach (var e in AllExpected()) { Frame f = Frame.FromPng(e.path); watch.Stop(); watch.Start(); var c = classifier.Classify(f); n++; }
        Console.WriteLine("classifier: " + n + " frames in " + watch.ElapsedMilliseconds + " ms including PNG decoding");
        long start = watch.ElapsedMilliseconds;
        Frame sample = Capture("25-egg-ready-popup.png");
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) classifier.Classify(sample);
        long perCall = timer.ElapsedMilliseconds / 20;
        Check(perCall < 50, "Classifying a popup frame takes " + perCall + " ms (budget 150 ms)");
        // Best of 5: a busy PC (parallel builds, other emulators) can slow single calls; the budget is about the code path.
        Frame dark = DarkDialog("Hello");
        long best = long.MaxValue;
        for (int i = 0; i < 5; i++) { timer.Restart(); classifier.Classify(dark); best = Math.Min(best, timer.ElapsedMilliseconds); }
        Check(best < 150, "The slowest path (dark frame, two OCR crops) takes " + best + " ms (best of 5, budget 150 ms)");
    }

    // ================================================================================================ catalog and SafeInput

    sealed class TestClock : IClock
    {
        public DateTime Now = new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc);
        public DateTime UtcNow { get { return Now; } }
    }

    static SafeInput NewSafeInput(FakeDevice device, bool dryRun = true, TestClock clock = null)
    {
        clock = clock ?? new TestClock();
        var c = clock;
        var input = new SafeInput(device, GameOcr(), c, ms => { c.Now = c.Now.AddMilliseconds(ms); });
        input.DryRun = dryRun;
        input.DiagnosticsFolder = Path.Combine(scratch, "diagnostics-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        return input;
    }

    /// <summary>Target, expected screen, capture, and whether SafeInput must accept it (the verifier and the gem detector see the real pixels).</summary>
    static readonly (string target, ScreenId screen, string file, bool ok)[] TapCases =
    {
        ("Nav.Pvp", ScreenId.Home, "02-home.png", true), ("Nav.Dungeons", ScreenId.Home, "02-home.png", true), ("Nav.Panel", ScreenId.Home, "02-home.png", true), ("Nav.Clan", ScreenId.Home, "02-home.png", true),
        ("Nav.Pvp", ScreenId.Pets, "21-pets.png", true), ("Nav.Dungeons", ScreenId.TechRoot, "30-tech-root.png", true), ("Nav.Dungeons", ScreenId.PvpLeague, "50-skull-menu.png", true),
        ("Nav.Panel", ScreenId.Pets, "21-pets.png", false), ("Nav.Panel", ScreenId.TechRoot, "30-tech-root.png", false), ("Nav.Pvp", ScreenId.PvpLeague, "50-skull-menu.png", false), ("Nav.Panel", ScreenId.Home, "20-spt-menu.png", false),
        ("Nav.ClosePvp", ScreenId.PvpLeague, "50-skull-menu.png", true), ("Nav.CloseDungeons", ScreenId.Dungeons, "40-dungeons.png", true),
        ("Nav.ClosePanel", ScreenId.Pets, "21-pets.png", true), ("Nav.ClosePanel", ScreenId.Skills, "20-spt-menu.png", true), ("Nav.ClosePanel", ScreenId.TechRoot, "30-tech-root.png", true),
        ("Nav.ClosePanel", ScreenId.TechTree, "31-tech-power-top.png", true), ("Nav.CloseShop", ScreenId.Shop, "70-shop-top.png", true), ("Nav.CloseShop", ScreenId.Shop, "72-shop-scroll2.png", true),
        ("Tabs.Skills", ScreenId.Pets, "21-pets.png", true), ("Tabs.Pets", ScreenId.Skills, "20-spt-menu.png", true), ("Tabs.Tech", ScreenId.Pets, "21-pets.png", true), ("Tabs.Skills", ScreenId.TechRoot, "30-tech-root.png", true),
        ("Home.OwnStats", ScreenId.Home, "02-home.png", true), ("Home.OfflineHammer", ScreenId.Home, "02-home.png", true), ("Home.Fairy", ScreenId.Home, "02-home.png", true),
        ("Home.ProgressPass", ScreenId.Home, "96-home.png", true), ("Home.ForgeLevel", ScreenId.Home, "02-home.png", true), ("Home.AutoForge", ScreenId.Home, "02-home.png", true),
        ("Home.OwnStats", ScreenId.Home, "05-home-idle.png", true), ("Home.ForgeLevel", ScreenId.Home, "99d-home.png", true),
        ("OfflineReward.Collect", ScreenId.OfflineReward, "00-launch.png", true), ("OfflineReward.Collect", ScreenId.OfflineReward, "01-home.png", false), ("OfflineReward.Close", ScreenId.OfflineReward, "01-home.png", true),
        ("Profile.CloseOwn", ScreenId.OwnProfile, "10-self-stats-top.png", true), ("Profile.CloseOpponent", ScreenId.OpponentProfile, "52-opp-profile-top.png", true), ("Profile.CloseOwn", ScreenId.OwnProfile, "52-opp-profile-top.png", false),
        ("Fairy.Close", ScreenId.FairyPopup, "94-fairy-screen.png", true), ("Fairy.OpenChooser", ScreenId.FairyPopup, "94-fairy-screen.png", true),
        ("Fairy.ChooserLeft", ScreenId.FairyChooser, "97-fairy-topright-button.png", true), ("Fairy.ChooserRight", ScreenId.FairyChooser, "97-fairy-topright-button.png", true),
        ("Fairy.ChooserClose", ScreenId.FairyChooser, "98b-fairy-right.png", true),
        ("ProgressPass.Close", ScreenId.ProgressPass, "95-scroll-icon-screen.png", true),
        ("Pets.LeftSlot", ScreenId.Pets, "24-pets-both-ready.png", true), ("Pets.RightSlot", ScreenId.Pets, "24-pets-both-ready.png", true),
        ("Pets.LeftSlot", ScreenId.Pets, "27-pets-after-hatch.png", true), ("Pets.RightSlot", ScreenId.Pets, "27-pets-after-hatch.png", true),
        ("Pets.LeftSlot", ScreenId.Pets, "21-pets.png", false), ("Pets.RightSlot", ScreenId.Pets, "21-pets.png", false), ("Pets.LeftSlot", ScreenId.Pets, "29f-both-started.png", false),
        ("Pets.RightSlot", ScreenId.Pets, "29a-left-started.png", true), ("Pets.LeftSlot", ScreenId.Pets, "29a-left-started.png", false), ("Pets.RightSlot", ScreenId.Pets, "29d-right-empty.png", true),
        ("EggPopup.Hatch", ScreenId.PetReady, "25-egg-ready-popup.png", true), ("EggPopup.Hatch", ScreenId.PetReady, "28-empty-slot-popup.png", true), ("EggPopup.Close", ScreenId.PetReady, "29b-right-ready-popup.png", true),
        ("PetReveal.Dismiss", ScreenId.PetReveal, "26-reveal-a.png", true), ("PetReveal.Dismiss", ScreenId.PetReveal, "29c-right-reveal.png", true),
        ("TechRoot.Forge", ScreenId.TechRoot, "30-tech-root.png", true), ("TechRoot.Power", ScreenId.TechRoot, "30-tech-root.png", true), ("TechRoot.SkillsPetsTech", ScreenId.TechRoot, "30-tech-root.png", true),
        ("TechRoot.Sigma", ScreenId.TechRoot, "30-tech-root.png", false), ("TechRoot.Back", ScreenId.TechRoot, "30-tech-root.png", true), ("TechRoot.Back", ScreenId.TechTree, "31-tech-power-top.png", true),
        ("TechPanel.Close", ScreenId.TechPanel, "33-tech-node-panel-locked.png", true), ("TechPanel.Research", ScreenId.TechPanel, "33-tech-node-panel-locked.png", false),
        ("Dungeons.Open0", ScreenId.Dungeons, "40-dungeons.png", true), ("Dungeons.Open1", ScreenId.Dungeons, "40-dungeons.png", true), ("Dungeons.Open2", ScreenId.Dungeons, "40-dungeons.png", true), ("Dungeons.Open3", ScreenId.Dungeons, "40-dungeons.png", true),
        ("DungeonModal.SweepLast", ScreenId.DungeonModal, "41-dungeon-modal-hammer.png", false), ("DungeonModal.Enter", ScreenId.DungeonModal, "41-dungeon-modal-hammer.png", false),
        ("DungeonModal.ArrowLeft", ScreenId.DungeonModal, "41-dungeon-modal-hammer.png", true), ("DungeonModal.ArrowRight", ScreenId.DungeonModal, "41-dungeon-modal-hammer.png", false), ("DungeonModal.Close", ScreenId.DungeonModal, "41-dungeon-modal-hammer.png", true),
        ("PvpLeague.Challenge", ScreenId.PvpLeague, "50-skull-menu.png", true),
        ("ChooseOpponent.Avatar0", ScreenId.ChooseOpponent, "51-choose-opponent.png", true), ("ChooseOpponent.Avatar1", ScreenId.ChooseOpponent, "51-choose-opponent.png", true), ("ChooseOpponent.Avatar2", ScreenId.ChooseOpponent, "51-choose-opponent.png", true),
        ("ChooseOpponent.Avatar3", ScreenId.ChooseOpponent, "51-choose-opponent.png", true), ("ChooseOpponent.Avatar4", ScreenId.ChooseOpponent, "51-choose-opponent.png", true), ("ChooseOpponent.Close", ScreenId.ChooseOpponent, "53-back-to-choose.png", true),
        ("PvpResult.Close", ScreenId.PvpResult, "56-battle-3.png", true), ("ForgePanel.Close", ScreenId.ForgePanel, "80-forge-level-panel.png", true), ("AutoForge.Close", ScreenId.AutoForge, "83-auto-forge.png", true),
        ("ClanJoin.Close", ScreenId.ClanJoin, "60-clan-entry.png", true), ("Maintenance.Okay", ScreenId.Maintenance, "OLD:maintenance-announcement-before.png", true),
        ("TechPanel.Research", ScreenId.TechPanel, "OLD:tech-belt-level.png", true), ("TechPanel.Research", ScreenId.TechPanel, "OLD:tech-research-timer.png", true), ("TechPanel.Research", ScreenId.TechPanel, "W25:rp01-research-7h-1m.png", true), ("TechRoot.Sigma", ScreenId.TechRoot, "OLD:tech-category-complete.png", true),
        // a target asked for on the wrong screen is refused
        ("Home.ForgeLevel", ScreenId.Pets, "21-pets.png", false), ("Pets.LeftSlot", ScreenId.Home, "02-home.png", false)
    };

    /// <summary>Taps that spend tickets, hammers or fairy changes: refused until their guard is on, then accepted.</summary>
    static readonly (string target, ScreenId screen, string file, string guard)[] GuardedCases =
    {
        ("Home.Anvil", ScreenId.Home, "02-home.png", "forge"), ("Skills.UpgradeAll", ScreenId.Skills, "20-spt-menu.png", "skill-upgrade"),
        ("Fairy.Choose", ScreenId.FairyChooser, "98a-fairy-left.png", "fairy-change"),
        ("ChooseOpponent.Challenge0", ScreenId.ChooseOpponent, "51-choose-opponent.png", "pvp-fight"), ("ChooseOpponent.Challenge4", ScreenId.ChooseOpponent, "51-choose-opponent.png", "pvp-fight"),
        ("ForgedItem.Sell", ScreenId.ForgedItem, "81-forge-item.png", "forge-decision"), ("ForgedItem.Equip", ScreenId.ForgedItem, "81-forge-item.png", "forge-decision"),
        ("AutoForge.Start", ScreenId.AutoForge, "83-auto-forge.png", "auto-forge")
    };

    static Frame GameFrame(string file)
    {
        if (file.StartsWith("WAR:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w11", "war", file.Substring(4)));   // the clan war captures of 2026-11-11
        if (file.StartsWith("W15:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w15", file.Substring(4)));   // war day 6 and the 11-member clan list, 2026-11-14/15
        if (file.StartsWith("W17:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w17", file.Substring(4)));   // the 13-member clan list with an R5 section, 2026-11-17
        if (file.StartsWith("W19:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w19", file.Substring(4)));   // the pets grid and pet info popups, 2026-11-19
        if (file.StartsWith("W25:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w25", file.Substring(4)));   // the Mounts popup and mount info popups, 2026-11-25
        if (file.StartsWith("W28:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w28", file.Substring(4)));   // eggs in the Pets list and a list egg's popup, 2026-11-28
        if (file.StartsWith("W49:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w49", "clutch", file.Substring(4)));   // mount summons, merge screens, Skills tab, 2026-12-02
        if (file.StartsWith("W49F:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w49", "forge", file.Substring(5)));   // the forge level panel with a Tier Up, 2026-12-06
        if (file.StartsWith("W49C:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w49", "clutch3", file.Substring(5)));   // an Upgrade All and a mount merge, 2026-12-02
        if (file.StartsWith("W49B:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w49", "clutch2", file.Substring(5)));   // a skill Summon x5 and a pet merge, 2026-12-02
        if (file.StartsWith("W52M:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w52", "missions", file.Substring(5)));   // a finished mission's Collect Rewards, 2026-12-25
        if (file.StartsWith("W52:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w52", "mount-merge", file.Substring(4)));   // the mount merge picker with three qualities, 2026-12-23
        if (file.StartsWith("RALLY:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w49", "rally", file.Substring(6)));   // the rally icon and the Rallies list, 2026-12-03
        if (file.StartsWith("W16:", StringComparison.Ordinal)) return Frame.FromPng(Path.Combine(project, "research", "live-w16", file.Substring(4)));   // Monday: the ended war and the ended PvP season, 2026-11-15/16
        return file.StartsWith("OLD:", StringComparison.Ordinal) ? Frame.FromPng(Path.Combine(oldFixtures, file.Substring(4))) : Capture(file);
    }

    [TestGroup("GameCatalog")]
    static void GameCatalogTests()
    {
        bool diag = Environment.GetEnvironmentVariable("AA_GAME_DIAG") == "1";
        Check(Catalog.All.Select(t => t.Name).Distinct().Count() == Catalog.All.Count, "Catalog target names are unique (" + Catalog.All.Count + " targets)");
        foreach (var t in Catalog.All) Check(t.Screens.Length > 0 && Catalog.Find(t.Name) == t, "Catalog.Find returns " + t.Name);

        foreach (var c in TapCases)
        {
            Target target = Catalog.Find(c.target);
            if (target == null) { Check(false, "catalog has target " + c.target); continue; }
            var device = new FakeDevice(GameFrame(c.file));
            SafeInput input = NewSafeInput(device);
            InputResult r = input.Tap(target, c.screen, "catalog");
            bool good = r.Ok == c.ok;
            Check(good, c.target + " on " + c.file + (c.ok ? " is accepted" : " is refused") + (good ? "" : " (" + r + ")"));
            if (diag && !good) Console.WriteLine("DIAG " + r);
            if (r.Ok) Check(input.Intended.Count == 1 && input.Intended[0].X1 == target.TapX && input.Intended[0].Y1 == target.TapY && device.Inputs.Count == 0, c.target + " dry run records the tap at (" + target.TapX + "," + target.TapY + ") and sends nothing");
        }

        foreach (var g in GuardedCases)
        {
            Target target = Catalog.Find(g.target);
            var device = new FakeDevice(GameFrame(g.file));
            SafeInput input = NewSafeInput(device);
            InputResult off = input.Tap(target, g.screen);
            Check(off.Refusal == Refusal.GuardOff && input.Intended.Count == 0, g.target + " is refused while the '" + g.guard + "' guard is off");
            input.EnableGuard(g.guard);
            InputResult on = input.Tap(target, g.screen);
            Check(on.Ok, g.target + " is accepted once the guard is on" + (on.Ok ? "" : " (" + on + ")"));
        }
        Check(!Catalog.All.Any(t => t.Guard != null && t.Guard.IndexOf("gem", StringComparison.OrdinalIgnoreCase) >= 0), "No catalog guard has anything to do with gems: spending gems cannot be switched on");

        // dynamic targets: a tree node found by the tree reader, and the tree corridor
        var tree = new FakeDevice(Capture("31-tech-power-top.png"));
        SafeInput treeInput = NewSafeInput(tree);
        InputResult node = treeInput.Tap(Catalog.TechTree.Node(375, 258), ScreenId.TechTree, "research");
        Check(node.Ok && treeInput.Intended[0].X1 == 375 && treeInput.Intended[0].Y1 == 258, "A tree node on a node outline is accepted (" + node + ")");
        InputResult empty = treeInput.Tap(Catalog.TechTree.Node(930, 700), ScreenId.TechTree, "research");
        Check(empty.Refusal == Refusal.VerifierFailed, "A 'node' on the empty corridor is refused (" + empty + ")");
        InputResult scroll = treeInput.DragCorridor(Catalog.TechTree.Scroll, -400, 2000, ScreenId.TechTree, "research", 1300);
        Check(scroll.Ok && treeInput.Intended.Last().X1 == 930 && treeInput.Intended.Last().Y1 == 1300 && treeInput.Intended.Last().Y2 == 900 && treeInput.Intended.Last().Ms == 2000, "The tree scroll drag is 400 px over 2000 ms inside the corridor at x 930 (" + treeInput.Intended.Last() + ")");
    }

    // ================================================================================================ SafeInput safety

    /// <summary>A Home capture with the premium-skip button (a Skip with a pink gem) pasted onto the empty sky.</summary>
    static Frame HomeWithGemButton(out Rect button)
    {
        Frame home = Capture("02-home.png");
        Frame skip = Frame.FromPng(Path.Combine(oldFixtures, "premium-skip.png"));
        var copy = new Frame(home.Width, home.Height, (byte[])home.Bgra.Clone());
        int ox = 400, oy = 250;
        for (int y = 0; y < skip.Height; y++)
            for (int x = 0; x < skip.Width; x++) { var p = skip.Px(x, y); copy.SetPx(ox + x, oy + y, p.r, p.g, p.b); }
        button = new Rect(ox + 40, oy + 20, 180, 100);
        return copy;
    }

    // ================================================================================================ Navigator

    /// <summary>A scripted game: tapping a catalog target on a capture shows the next capture.</summary>
    sealed class SimGame
    {
        public readonly FakeDevice Device;
        public readonly List<string> Taps = new List<string>();
        readonly Dictionary<string, Frame> frames = new Dictionary<string, Frame>();
        readonly Dictionary<string, string> next = new Dictionary<string, string>();
        string current;

        public SimGame(string start)
        {
            current = start;
            Device = new FakeDevice(Load(start));
            Device.OnInput = line =>
            {
                if (!line.StartsWith("tap ", StringComparison.Ordinal)) return;
                string[] p = line.Split(' ');
                int x = int.Parse(p[1]), y = int.Parse(p[2]);
                Target t = Catalog.All.FirstOrDefault(c => c.TapX == x && c.TapY == y && next.ContainsKey(current + "|" + c.Name));
                Taps.Add(t == null ? "?" + x + "," + y : t.Name);
                if (t != null) { current = next[current + "|" + t.Name]; Device.SetFrame(Load(current)); }
            };
        }

        Frame Load(string file)
        {
            Frame f;
            if (!frames.TryGetValue(file, out f)) frames[file] = f = GameFrame(file);
            return f;
        }

        public SimGame Link(string from, string target, string to) { next[from + "|" + target] = to; return this; }

        public static SimGame Standard(string start)
        {
            const string home = "02-home.png", pets = "21-pets.png", skills = "20-spt-menu.png", tech = "30-tech-root.png", dungeons = "40-dungeons.png", league = "50-skull-menu.png",
                choose = "51-choose-opponent.png", own = "10-self-stats-top.png", opp = "52-opp-profile-top.png", offline = "00-launch.png", collected = "01-home.png", shop = "70-shop-top.png", clan = "60-clan-entry.png";
            return new SimGame(start)
                .Link(home, "Nav.Panel", pets).Link(home, "Nav.Dungeons", dungeons).Link(home, "Nav.Pvp", league).Link(home, "Home.OwnStats", own).Link(home, "Nav.Clan", clan).Link(home, "Home.OfflineHammer", offline)
                .Link(pets, "Tabs.Skills", skills).Link(pets, "Tabs.Tech", tech).Link(pets, "Nav.ClosePanel", home)
                .Link(skills, "Tabs.Pets", pets).Link(skills, "Tabs.Tech", tech).Link(skills, "Nav.ClosePanel", home)
                .Link(tech, "Tabs.Pets", pets).Link(tech, "Tabs.Skills", skills).Link(tech, "Nav.ClosePanel", home)
                .Link(dungeons, "Nav.CloseDungeons", home).Link(league, "Nav.ClosePvp", home).Link(league, "PvpLeague.Challenge", choose)
                .Link(choose, "ChooseOpponent.Close", league).Link(choose, "ChooseOpponent.Avatar0", opp).Link(opp, "Profile.CloseOpponent", choose).Link(own, "Profile.CloseOwn", home)
                .Link(offline, "OfflineReward.Collect", collected).Link(offline, "OfflineReward.Close", home).Link(collected, "OfflineReward.Close", home)
                .Link(shop, "Nav.CloseShop", home).Link(clan, "ClanJoin.Close", home).Link("26-reveal-a.png", "PetReveal.Dismiss", pets);
        }
    }

    static NavResult Go(SimGame game, ScreenId target, NavOptions options = null)
    {
        SafeInput input = NewSafeInput(game.Device, dryRun: false);
        return new Navigator(input).GoTo(target, options);
    }

    [TestGroup("GameNavigator")]
    static void GameNavigatorTests()
    {
        Action<string, SimGame, NavResult, ScreenId, string[]> expect = (name, game, r, arrivedOn, taps) =>
            Check(r.Arrived && r.Screen == arrivedOn && game.Taps.SequenceEqual(taps), name + ": " + string.Join(" > ", game.Taps) + (r.Arrived ? "" : " (stopped: " + r + ")"));

        SimGame g;
        NavResult r;
        g = SimGame.Standard("21-pets.png"); r = Go(g, ScreenId.Dungeons); expect("Pets to Dungeons closes the panel first", g, r, ScreenId.Dungeons, new[] { "Nav.ClosePanel", "Nav.Dungeons" });
        g = SimGame.Standard("02-home.png"); r = Go(g, ScreenId.ChooseOpponent); expect("Home to Choose an Opponent", g, r, ScreenId.ChooseOpponent, new[] { "Nav.Pvp", "PvpLeague.Challenge" });
        g = SimGame.Standard("52-opp-profile-top.png"); r = Go(g, ScreenId.Home); expect("Opponent profile back to Home", g, r, ScreenId.Home, new[] { "Profile.CloseOpponent", "ChooseOpponent.Close", "Nav.ClosePvp" });
        g = SimGame.Standard("20-spt-menu.png"); r = Go(g, ScreenId.TechRoot); expect("Skills to Tech Tree uses the tab", g, r, ScreenId.TechRoot, new[] { "Tabs.Tech" });
        g = SimGame.Standard("02-home.png"); r = Go(g, ScreenId.Skills); expect("Home to Skills opens the panel then the tab", g, r, ScreenId.Skills, new[] { "Nav.Panel", "Tabs.Skills" });
        g = SimGame.Standard("02-home.png"); r = Go(g, ScreenId.Pets); expect("Home to Pets", g, r, ScreenId.Pets, new[] { "Nav.Panel" });
        g = SimGame.Standard("02-home.png"); r = Go(g, ScreenId.OwnProfile); expect("Home to the own profile", g, r, ScreenId.OwnProfile, new[] { "Home.OwnStats" });
        g = SimGame.Standard("02-home.png"); r = Go(g, ScreenId.ClanJoin); expect("Home to the clan entry", g, r, ScreenId.ClanJoin, new[] { "Nav.Clan" });
        g = SimGame.Standard("02-home.png"); r = Go(g, ScreenId.Home); expect("Already home: nothing is tapped", g, r, ScreenId.Home, new string[0]);
        g = SimGame.Standard("40-dungeons.png"); r = Go(g, ScreenId.PvpLeague); expect("Dungeons to the league goes through Home", g, r, ScreenId.PvpLeague, new[] { "Nav.CloseDungeons", "Nav.Pvp" });
        g = SimGame.Standard("70-shop-top.png"); r = Go(g, ScreenId.Home); expect("Leaving the shop uses its own X only", g, r, ScreenId.Home, new[] { "Nav.CloseShop" });
        g = SimGame.Standard("26-reveal-a.png"); r = Go(g, ScreenId.Pets); expect("A pet reveal is dismissed", g, r, ScreenId.Pets, new[] { "PetReveal.Dismiss" });
        g = SimGame.Standard("00-launch.png"); r = Go(g, ScreenId.Home); expect("The offline reward is collected, then closed", g, r, ScreenId.Home, new[] { "OfflineReward.Collect", "OfflineReward.Close" });
        Check(r.OfflineRewardCollected, "The result says the offline reward was collected");
        g = SimGame.Standard("00-launch.png"); r = Go(g, ScreenId.Home, new NavOptions { CollectOfflineReward = false }); expect("The offline reward is only closed when collecting is off", g, r, ScreenId.Home, new[] { "OfflineReward.Close" });
        g = SimGame.Standard("01-home.png"); r = Go(g, ScreenId.Home); expect("An already collected reward (grey button) is just closed", g, r, ScreenId.Home, new[] { "OfflineReward.Close" });

        // blockers come back as results, with no taps
        Action<string, Frame, Blocker> blocked = (name, frame, blocker) =>
        {
            var device = new FakeDevice(frame);
            NavResult b = new Navigator(NewSafeInput(device, false)).GoTo(ScreenId.Home);
            Check(!b.Arrived && b.Blocker == blocker && device.Inputs.Count == 0, name + " -> " + blocker + ", no input (" + b + ")");
        };
        blocked("A landscape frame", new Frame(1920, 1080), Blocker.Landscape);
        blocked("An unrecognised black frame", new Frame(1080, 1920), Blocker.Unknown);
        {
            // the maintenance announcement is acknowledged once (Okay); if it stays (a static frame), it is the Maintenance blocker
            var device = new FakeDevice(Frame.FromPng(Path.Combine(oldFixtures, "maintenance-announcement-before.png")));
            NavResult b = new Navigator(NewSafeInput(device, false)).GoTo(ScreenId.Home);
            bool onButton = GameOcr() == null ? device.Inputs.Count == 0 : device.Inputs.Count == 1 && OkayTapIn(device.Inputs[0], 972, 1112);
            Check(!b.Arrived && b.Blocker == Blocker.Maintenance && (b.AnnouncementDismissed || GameOcr() == null) && onButton,
                "The maintenance announcement -> one Okay tap, then Maintenance while it stays (" + b + "; " + string.Join(" | ", device.Inputs) + ")");
        }
        blocked("The forged-item popup", Capture("81-forge-item.png"), Blocker.NeedsDecision);
        blocked("A running PvP battle", Capture("54-battle-1.png"), Blocker.BattleInProgress);
        blocked("A synthetic dimmed Home without a popup", Dimmed(Capture("02-home.png"), 0.1), Blocker.Unknown);

        r = new Navigator(NewSafeInput(new FakeDevice(Capture("02-home.png")))).GoTo(ScreenId.TechTree);
        Check(r.Blocker == Blocker.Unsupported, "A specific tech tree is not a navigator destination");

        // a tap that changes nothing is retried, then reported as stuck
        var stuckDevice = new FakeDevice(Capture("02-home.png"));
        r = new Navigator(NewSafeInput(stuckDevice, false)).GoTo(ScreenId.Dungeons);
        Check(r.Blocker == Blocker.Stuck && stuckDevice.Taps().Count == 3, "A screen that never changes ends as Stuck after 3 taps (" + r + ")");

        // a refused tap stops the walk: the dungeon icon is hidden, so Nav.Dungeons cannot be verified
        Frame hidden = new Frame(1080, 1920, (byte[])Capture("02-home.png").Bgra.Clone());
        hidden.Fill(new Rect(272, 1765, 100, 90), 0, 0, 0);
        var refusedDevice = new FakeDevice(hidden);
        r = new Navigator(NewSafeInput(refusedDevice, false)).GoTo(ScreenId.Dungeons, new NavOptions { Task = "nav" });
        Check(!r.Arrived && r.Blocker == Blocker.Refused && r.Refusal.Refusal == Refusal.VerifierFailed && refusedDevice.Inputs.Count == 0, "A tap that cannot be verified ends the walk as Refused, nothing sent (" + r + ")");
    }

    /// <summary>The frame darkened to the given fraction, like a backdrop with nothing drawn over it.</summary>
    static Frame Dimmed(Frame f, double factor)
    {
        var copy = new Frame(f.Width, f.Height, (byte[])f.Bgra.Clone());
        for (int i = 0; i < copy.Bgra.Length; i += 4)
        {
            copy.Bgra[i] = (byte)(copy.Bgra[i] * factor); copy.Bgra[i + 1] = (byte)(copy.Bgra[i + 1] * factor); copy.Bgra[i + 2] = (byte)(copy.Bgra[i + 2] * factor);
        }
        return copy;
    }

    // ================================================================================================ readers

    static TimeSpan Hms(int d, int h, int m, int s) { return new TimeSpan(d, h, m, s); }

    static bool Name(string read, string expected, int slips = 1) { return read != null && Fuzzy.Whole(read, expected) <= slips; }

    [TestGroup("GameReaders")]
    static void GameReadersTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: reader tests skipped"); return; }
        var watch = Stopwatch.StartNew();

        // ---- Offline Reward
        var offline = new (string file, int min, int sec, double crowns, double hammers, bool collectable)[]
        {
            ("00-launch.png", 21, 18, 1430, 23.83, true), ("01-home.png", 0, 29, 32.68, 0.83, false), ("91-after-reopen.png", 59, 25, 3990, 65.14, true), ("OLD:offline-reward-collect.png", 399, 0, 26800, 435.24, true)
        };
        foreach (var o in offline)
        {
            OfflineRewardInfo r = Readers.OfflineReward(GameFrame(o.file), ocr);
            Check(r.CollectionTime == new TimeSpan(0, o.min, o.sec) && r.Crowns == o.crowns && r.Hammers == o.hammers && r.Collectable == o.collectable && Math.Abs(r.CrownsPerSecond.Value - 1.12) < 1e-9 && Math.Abs(r.HammersPerMinute.Value - 1.09) < 1e-9 && r.Confidence == 1,
                "OfflineReward " + o.file + ": " + o.min + "m" + o.sec + "s, " + o.crowns + " crowns, " + o.hammers + " hammers, collectable " + o.collectable + " (read " + Describe(r) + ")");
        }

        // ---- Pets: both egg slots
        var pets = new (string file, SlotState l, int lm, SlotState r, int rm)[]
        {
            ("21-pets.png", SlotState.Timer, 39 * 60 + 9, SlotState.Timer, 39 * 60 + 9), ("22-pets-now.png", SlotState.Timer, 25 * 60 + 13, SlotState.Timer, 25 * 60 + 14), ("23-pets-ready.png", SlotState.Timer, 53, SlotState.Timer, 53),
            ("24-pets-both-ready.png", SlotState.Ready, 0, SlotState.Ready, 0), ("27-pets-after-hatch.png", SlotState.Empty, 0, SlotState.Ready, 0),
            ("29a-left-started.png", SlotState.Timer, 141 * 60, SlotState.Ready, 0), ("29d-right-empty.png", SlotState.Timer, 141 * 60, SlotState.Empty, 0), ("29f-both-started.png", SlotState.Timer, 141 * 60, SlotState.Timer, 141 * 60),
            ("OLD:pets-empty-left.png", SlotState.Empty, 0, SlotState.Ready, 0), ("OLD:pets-empty-right.png", SlotState.Timer, 957 * 60, SlotState.Empty, 0),
            ("OLD:pets-ready-near-paid-slot.png", SlotState.Ready, 0, SlotState.Ready, 0), ("OLD:pets-ready-blue-near-paid-slot.png", SlotState.Ready, 0, SlotState.Ready, 0)
        };
        foreach (var p in pets)
        {
            PetsInfo r = Readers.Pets(GameFrame(p.file), ocr);
            bool ok = r.Left.State == p.l && r.Right.State == p.r
                && (p.l != SlotState.Timer || r.Left.Remaining == TimeSpan.FromSeconds(p.lm)) && (p.r != SlotState.Timer || r.Right.Remaining == TimeSpan.FromSeconds(p.rm)) && r.Confidence == 1;
            Check(ok, "Pets " + p.file + ": left " + p.l + (p.l == SlotState.Timer ? " " + p.lm + "s" : "") + ", right " + p.r + (p.r == SlotState.Timer ? " " + p.rm + "s" : "") + (ok ? "" : " (read " + r.Left + " / " + r.Right + ")"));
        }

        // ---- Egg popup
        var eggs = new (string file, EggPopupKind kind)[]
        {
            ("25-egg-ready-popup.png", EggPopupKind.ReadyEgg), ("29b-right-ready-popup.png", EggPopupKind.ReadyEgg), ("28-empty-slot-popup.png", EggPopupKind.EmptySlot), ("29e-right-empty-popup.png", EggPopupKind.EmptySlot)
        };
        foreach (var e in eggs)
        {
            EggInfo r = Readers.EggPopup(GameFrame(e.file), ocr);
            Check(r.Kind == e.kind && r.Name == "[Epic] Egg" && r.Rarity == "Epic" && r.HatchTime == Hms(0, 2, 21, 0) && r.HatchButton && r.Confidence == 1, "EggPopup " + e.file + ": " + e.kind + ", [Epic] Egg, 2h 21m, Hatch button (read " + Describe(r) + ")");
        }

        // ---- Tech root
        {
            TechRootInfo r = Readers.TechRoot(GameFrame("30-tech-root.png"), ocr);
            Check(r.Cards.Count == 4 && r.Cards[0].Name == "Forge" && r.Cards[0].Percent == 50.9 && r.Cards[0].Remaining == Hms(1, 17, 0, 0) && r.Cards[0].Researching && !r.Cards[0].Complete
                && r.Cards[1].Name == "Power" && r.Cards[1].Percent == 28.4 && !r.Cards[1].Researching
                && r.Cards[2].Name == "Skills, Pets & Tech" && r.Cards[2].Percent == 33.9 && !r.Cards[3].Present && r.Potions == 823 && r.Confidence == 1, "TechRoot 30: Forge 50.9% (1d 17h), Power 28.4%, Skills Pets & Tech 33.9%, no 4th card, 823 potions (read " + string.Join("; ", r.Cards) + ")");
            r = Readers.TechRoot(GameFrame("OLD:tech-category-complete.png"), ocr);
            Check(r.Cards[0].Name == "Forge" && r.Cards[0].Percent == 42.2 && r.Cards[0].Complete && !r.Cards[0].Researching && r.Cards[1].Percent == 26.4 && r.Cards[2].Percent == 28.5
                && r.Cards[3].Name == "Sigma" && r.Cards[3].Percent == 6.21 && r.Potions == 24600, "TechRoot old: Forge 42.2% (Complete), Power 26.4%, Skills Pets & Tech 28.5%, Sigma 6.21%, 24.6k potions (read " + string.Join("; ", r.Cards) + ")");
        }

        // ---- Tech panel
        {
            TechPanelInfo r = Readers.TechPanel(GameFrame("33-tech-node-panel-locked.png"), ocr);
            Check(r.Title == "Belt Level Up III" && Name(r.Effect, "Belt Max Level +0 (+2)") && r.AnotherResearchRunning && Name(r.Status, "Another technology is already being researched!") && r.Button == ResearchButton.Blocked
                && r.Duration == Hms(0, 17, 55, 0) && r.PotionCost == 746 && !r.GemIcon && r.Level == null, "TechPanel 33: Belt Level Up III, blocked by another research, 17h 55m, 746 potions, no gem (read " + Describe(r) + ")");
            r = Readers.TechPanel(GameFrame("OLD:tech-belt-level.png"), ocr);
            Check(r.Title == "Belt Level Up II" && Name(r.Effect, "Belt Max Level +2 (+2)") && !r.AnotherResearchRunning && r.Button == ResearchButton.Startable && r.Duration == Hms(0, 3, 55, 0) && r.PotionCost == 199 && !r.GemIcon, "TechPanel old belt: startable, 3h 55m, 199 potions (read " + Describe(r) + ")");
            r = Readers.TechPanel(GameFrame("OLD:tech-research-timer.png"), ocr);
            Check(r.Title == "Tech Research Timer II" && r.Button == ResearchButton.Startable && r.Duration == Hms(0, 15, 41, 0) && r.PotionCost == 390 && !r.GemIcon, "TechPanel old timer: startable, 15h 41m, 390 potions (read " + Describe(r) + ")");
        }

        // ---- the level label is unknown until a glyph reader is plugged in
        {
            Check(Readers.TechPanel(GameFrame("OLD:tech-belt-level.png"), ocr).Level == null, "TechPanel level is Unknown by default (OCR returns '115' style reads)");
            Readers.TechPanelLevelReader = (frame, rect) => Tuple.Create(1, 5);
            try
            {
                TechPanelInfo plugged = Readers.TechPanel(GameFrame("OLD:tech-belt-level.png"), ocr);
                Check(plugged.Level == 1 && plugged.MaxLevel == 5, "A plugged-in glyph reader supplies the level (1/5 for the belt fixture)");
            }
            finally { Readers.TechPanelLevelReader = null; }
        }

        // ---- Dungeons
        {
            DungeonsInfo r = Readers.Dungeons(GameFrame("40-dungeons.png"), ocr);
            string[] names = { "Hammer Thief", "Ghost Town", "Invasion", "Zombie Rush" };
            Check(r.Rows.Count == 4 && Enumerable.Range(0, 4).All(i => r.Rows[i].Name == names[i] && r.Rows[i].Keys == 0 && r.Rows[i].MaxKeys == 2 && r.Rows[i].OpenButton) && r.Confidence == 1, "Dungeons 40: four dungeons with 0/2 keys and Open buttons (read " + Describe(r.Rows) + ")");
            DungeonModalInfo m = Readers.DungeonModal(GameFrame("41-dungeon-modal-hammer.png"), ocr);
            Check(m.Name == "Hammer Thief" && m.Difficulty == "18-9" && m.DifficultyMajor == 18 && m.DifficultyMinor == 9 && m.RewardHammers == 267 && m.RewardCrowns == 24100 && m.Keys == 0 && m.MaxKeys == 2 && !m.SweepEnabled && !m.EnterEnabled && m.ArrowLeft && !m.ArrowRight && m.Confidence == 1,
                "DungeonModal 41: Hammer Thief 18-9, 267 hammers + 24.1k crowns, keys 0/2, Sweep and Enter disabled, left arrow only (read " + Describe(m) + ")");
        }

        // ---- PvP
        {
            PvpLeagueInfo r = Readers.PvpLeague(GameFrame("50-skull-menu.png"), ocr);
            Check(r.League == "Gold League" && r.SeasonEnds == Hms(3, 19, 0, 0) && r.OwnRank == 17 && r.OwnStars == 5 && r.Confidence == 1, "PvpLeague 50: Gold League, season ends in 3d 19h, own rank 17 with 5 stars (read " + Describe(r) + ")");
            foreach (string file in new[] { "51-choose-opponent.png", "53-back-to-choose.png" })
            {
                OpponentsInfo o = Readers.ChooseOpponent(GameFrame(file), ocr);
                string[] names = { "SwiftLynx61909", "BrixT", "Kelda", "bayrel", "quillmarshes" };
                double[] power = { 164e6, 32.6e6, 30.3e6, 3.05e6, 7e6 };
                bool ok = o.Tickets == 4 && o.MaxTickets == 5 && o.Rows.Count == 5 && Enumerable.Range(0, 5).All(i => string.Equals(o.Rows[i].Name, names[i], StringComparison.OrdinalIgnoreCase) && o.Rows[i].Power == power[i] && o.Rows[i].Stars == 5 - i && o.Rows[i].ChallengeButton);
                Check(ok, "ChooseOpponent " + file + ": 4/5 tickets, five rows with name, power and +5..+1 stars (read " + Describe(o) + ")");
            }
            foreach (string file in new[] { "56-battle-3.png", "57-battle-4.png" })
            {
                PvpResultInfo p = Readers.PvpResult(GameFrame(file), ocr);
                Check(p.Outcome == FightOutcome.Win && p.Stars == 5 && Name(p.OwnName, "Corvo58") && p.OpponentName == "SwiftLynx61909" && p.Confidence == 1, "PvpResult " + file + ": Win, +5 stars, Corvo58 vs SwiftLynx61909 (read " + Describe(p) + ")");
            }
        }

        // ---- Profiles
        {
            ProfileRead own = Readers.Profile(GameFrame("10-self-stats-top.png"), ocr, true);
            StatCard c = own.Card;
            Check(Name(c.Name, "Corvo58") && c.Power == 339e6 && c.ForgeLevel == 19 && c.TotalDamage == 14.2e6 && c.TotalHealth == 83.5e6 && c.Skills == 3 && c.Pets == 3 && c.Mount && c.Source == "own" && own.FairyIcon && own.HeaderOk,
                "Profile own page 1: Corvo58, 339m power, Forge 19, 14.2m damage, 83.5m health, 3 skills, 3 pets, mount, fairy icon (read " + Describe(c) + ")");
            string[] top = { "Critical Chance=40", "Critical Damage=278", "Double Chance=54.6", "Damage=47.5", "Ranged Damage=28.5", "Attack Speed=137" };
            Check(own.Lines.Select(l => l.Stat + "=" + l.Percent).SequenceEqual(top) && c.Weapon == WeaponKind.Ranged, "Profile own page 1: six stat lines, ranged weapon [" + string.Join("; ", own.Lines.Select(l => l.Stat + "=" + l.Percent)) + "]");
            ProfileRead own3 = Readers.Profile(GameFrame("12-self-stats-scrolled2.png"), ocr, true);
            string[] bottom = { "Critical Damage=278", "Double Chance=54.6", "Damage=47.5", "Ranged Damage=28.5", "Attack Speed=137", "Health=57.3" };
            Check(own3.Lines.Select(l => l.Stat + "=" + l.Percent).SequenceEqual(bottom), "Profile own last page: the lines end with Health 57.3% [" + string.Join("; ", own3.Lines.Select(l => l.Stat + "=" + l.Percent)) + "]");

            ProfileRead opp = Readers.Profile(GameFrame("52-opp-profile-top.png"), ocr, false);
            c = opp.Card;
            Check(c.Name == "SwiftLynx61909" && c.ClanTag == "ZRNB" && c.Power == 164e6 && c.ForgeLevel == 25 && c.TotalDamage == 6.33e6 && c.TotalHealth == 24.4e6 && c.Skills == 0 && c.Pets == 3 && c.Source == "opponent" && !opp.FairyIcon,
                "Profile opponent: SwiftLynx61909 [ZRNB], 164m, Forge 25, 6.33m damage, 24.4m health, no skills, 3 pets (read " + Describe(c) + ")");
            string[] oppLines = { "Critical Damage=71.4", "Health Regen=12.6", "Lifesteal=76.3", "Double Chance=51.4", "Damage=13.1", "Melee Damage=36" };
            Check(opp.Lines.Select(l => l.Stat + "=" + l.Percent).SequenceEqual(oppLines) && c.Weapon == WeaponKind.Melee, "Profile opponent: six stat lines, melee weapon [" + string.Join("; ", opp.Lines.Select(l => l.Stat + "=" + l.Percent)) + "]");
        }

        // ---- Forged item
        {
            ForgedItemInfo r = Readers.ForgedItem(GameFrame("81-forge-item.png"), ocr);
            ItemCard e = r.Equipped, n = r.New;
            Check(e.Age == "Multiverse" && e.Name == "Virtual Bow" && e.PrimaryStat == "Damage" && e.PrimaryValue == 1.22e6 && e.Weapon == WeaponKind.Ranged && e.GameArrow == 1 && e.Level == 60 && !e.IsNew
                && e.Stats.Count == 2 && e.Stats["Critical Damage"] == 17.4 && e.Stats["Ranged Damage"] == 14.2, "ForgedItem equipped: [Multiverse] Virtual Bow, 1.22m Damage (ranged) up-arrow, Lv. 60, +17.4% Critical Damage, +14.2% Ranged Damage (read " + Describe(e) + ")");
            Check(n.Age == "Space" && n.Name == "Space Pistol" && n.PrimaryStat == "Damage" && n.PrimaryValue == 226e3 && n.Weapon == WeaponKind.Ranged && n.GameArrow == -1 && n.Level == 115 && n.IsNew
                && n.Stats.Count == 2 && n.Stats["Health"] == 7.38 && n.Stats["Skill Damage"] == 28, "ForgedItem new: [Space] Space Pistol, 226k Damage (ranged) down-arrow, Lv. 115, NEW!, +7.38% Health, +28% Skill Damage (read " + Describe(n) + ")");
        }

        // ---- Fairy
        {
            foreach (string file in new[] { "94-fairy-screen.png", "99a-fairy-after-close.png", "99b-fairy-second-button.png", "99c-fairy-restored.png" })
            {
                FairyInfo r = Readers.FairyPopup(GameFrame(file), ocr);
                FairyEffect fe = r.Effect;
                Check(r.Name == "Tira" && fe != null && fe.GainStat == "Damage" && fe.GainPerStep == 9.5 && fe.PerStat == "Health" && fe.StepSize == 10 && fe.ShownBonus == 47.5 && r.CurrentBonus == 47.5 && r.BonusStat == "Damage" && Readers.FairyBonus(fe, 57.3) == 47.5,
                    "FairyPopup " + file + ": Tira, +9.5% Damage per +10% Health, current bonus 47.5% (read " + Describe(r) + ")");
            }
            var chooser = new (string file, string name, string stat, double gain, string per, double step, bool equipped, bool left, bool right)[]
            {
                ("97-fairy-topright-button.png", "Tira", "Damage", 9.5, "Health", 10, true, true, true),
                ("98a-fairy-left.png", "Mira", "Incoming Critical Damage Reduction", 8.5, "Skill Cooldown", -4, false, false, true),
                ("98b-fairy-right.png", "Lora", "Damage (every 5th attack)", 110, null, 0, false, true, false)
            };
            foreach (var c in chooser)
            {
                FairyChooserInfo r = Readers.FairyChooser(GameFrame(c.file), ocr);
                FairyEffect fe = r.Effect;
                Check(r.Name == c.name && fe != null && fe.GainStat == c.stat && fe.GainPerStep == c.gain && fe.PerStat == c.per && fe.StepSize == c.step && r.IsEquipped == c.equipped && r.ArrowLeft == c.left && r.ArrowRight == c.right && r.Expires == Hms(53, 12, 0, 0),
                    "FairyChooser " + c.file + ": " + c.name + " " + c.stat + " " + c.gain + " per " + c.step + " " + c.per + ", expires in 53d 12h (read " + Describe(r) + ")");
            }
        }
        Console.WriteLine("readers: all reader checks took " + watch.ElapsedMilliseconds + " ms");

        // ---- everything refuses to guess on the wrong screen, and never throws
        foreach (Frame blank in new[] { new Frame(1080, 1920), new Frame(1920, 1080), Capture("02-home.png") })
        {
            Check(Readers.Pets(blank, ocr).Confidence <= 0.5 && Readers.OfflineReward(blank, ocr).Confidence <= 0.5 && Readers.ChooseOpponent(blank, ocr).Confidence <= 0.5 && Readers.TechRoot(blank, ocr).Confidence == 0
                && Readers.FairyPopup(blank, ocr).Confidence <= 0.5 && Readers.ForgedItem(blank, ocr).Confidence <= 0.5 && Readers.DungeonModal(blank, ocr).Confidence <= 0.5 && Readers.PvpResult(blank, ocr).Confidence <= 0.5,
                "Readers on a frame that is not their screen (" + blank.Width + "x" + blank.Height + ") report low confidence and do not throw");
        }
    }

    [TestGroup("GameFairyParser")]
    static void GameFairyParserTests()
    {
        FairyEffect e;
        Check(Readers.ParseFairyEffect("Gain +9.5% (+0.5%) Damage for every +10% Health you have equipped.", out e) && e.GainStat == "Damage" && e.GainPerStep == 9.5 && e.PerStat == "Health" && e.StepSize == 10 && Readers.FairyBonus(e, 57.3) == 47.5 && Readers.FairyBonus(e, 9.9) == 0, "Tira's rule parses: +9.5% Damage per +10% Health (57.3% Health gives 47.5%)");
        Check(Readers.ParseFairyEffect("Gain +9.5% Damage For every +10% Health you have equipped.", out e) && e.GainPerStep == 9.5 && e.StepSize == 10, "Tira's rule parses with OCR capitalisation (For)");
        Check(Readers.ParseFairyEffect("Reduce incoming Damage from Critical Hits by 8.5% for every -4% Skill Cooldown you have equipped. Your total Incoming Critical Damage Reduction is capped at 70%.", out e)
            && e.GainStat == "Incoming Critical Damage Reduction" && e.GainPerStep == 8.5 && e.PerStat == "Skill Cooldown" && e.StepSize == -4 && Readers.FairyBonus(e, -6.49) == 8.5 && Readers.FairyBonus(e, -3.9) == 0 && Readers.FairyBonus(e, -16.2) == 34 && Readers.FairyBonus(e, 5) == 0 && Readers.FairyCap(e.RawText) == 70, "Mira's rule parses: 8.5 per -4% Skill Cooldown (a negative step), capped at 70%");
        Check(Readers.ParseFairyEffect("Reduce incoming Damage from Critical Hits by 8.5% for every −4% Skill Cooldown you have equipped.", out e) && e.StepSize == -4, "A unicode minus sign is understood");
        Check(Readers.ParseFairyEffect("Every 5th attack deals +110% more Damage.", out e) && e.GainStat == "Damage (every 5th attack)" && e.GainPerStep == 110 && e.PerStat == null && Readers.FairyBonus(e, 1234) == 110, "Lora's rule parses: a flat +110% Damage on every 5th attack");
        Check(!Readers.ParseFairyEffect("Heal 5% when you win a fight.", out e) && e == null, "An unknown fairy rule is refused, not guessed");
        Check(!Readers.ParseFairyEffect("", out e) && !Readers.ParseFairyEffect(null, out e), "Empty text is refused");
        Check(Readers.KnownFairies.SequenceEqual(new[] { "Lora", "Mira", "Tira" }), "The three season fairies are known by name");
    }

    [TestGroup("GameProfileScan")]
    static void GameProfileScanTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: profile scan test skipped"); return; }
        // A scripted profile: every swipe through the stat list shows the next capture (10 -> 11 -> 12, then the list stays at its end).
        Frame[] pages = { Capture("10-self-stats-top.png"), Capture("11-self-stats-scrolled.png"), Capture("12-self-stats-scrolled2.png") };
        int page = 0;
        var device = new FakeDevice(pages[0]);
        device.OnInput = line => { if (line.StartsWith("swipe ", StringComparison.Ordinal)) { page = Math.Min(page + 1, pages.Length - 1); device.SetFrame(pages[page]); } };
        SafeInput input = NewSafeInput(device, dryRun: false);
        var scanner = new Readers.ProfileScanner(input, ocr, ms => { });
        ProfileRead r = scanner.ReadFull(true, "profile");
        string[] merged = { "Critical Chance=40", "Critical Damage=278", "Double Chance=54.6", "Damage=47.5", "Ranged Damage=28.5", "Attack Speed=137", "Health=57.3" };
        Check(r.Lines.Select(l => l.Stat + "=" + l.Percent).SequenceEqual(merged), "ReadFull merges the three pages into all seven stat lines [" + string.Join("; ", r.Lines.Select(l => l.Stat + "=" + l.Percent)) + "]");
        Check(r.Card.Stats.Count == 7 && r.Card.Stat("Health") == 57.3 && r.Card.Stat("Critical Chance") == 40 && r.Card.Weapon == WeaponKind.Ranged, "The merged card has every stat and a ranged weapon");
        Check(r.ReachedEnd && r.Pages == 3 && r.Card.Complete && r.UnconfirmedPartialLines.Count == 0 && r.Confidence == 1, "The scan stops when a page adds nothing (" + r.Pages + " pages), and the card is Complete");
        Check(device.Inputs.Count(l => l.StartsWith("swipe ", StringComparison.Ordinal)) == 2 && device.Inputs.All(l => l.StartsWith("swipe 580 1395 580 1205 1200")), "Every scroll is a drag inside the stat list corridor (" + device.Inputs.Count + " swipes)");

        // A list that never moves (short list): one scroll, nothing new, done.
        var still = new FakeDevice(Capture("52-opp-profile-top.png"));
        ProfileRead o = new Readers.ProfileScanner(NewSafeInput(still, dryRun: false), ocr, ms => { }).ReadFull(false);
        Check(o.ReachedEnd && o.Pages == 2 && o.Lines.Count == 6 && o.Card.Weapon == WeaponKind.Melee, "A list that does not move ends after one scroll with its six lines");

        // The wrong screen: scrolling is refused and the read says so.
        var pets = new FakeDevice(Capture("21-pets.png"));
        ProfileRead bad = new Readers.ProfileScanner(NewSafeInput(pets, dryRun: false), ocr, ms => { }).ReadFull(true);
        Check(!bad.Ok && pets.Inputs.Count == 0, "Reading a profile while on the pets screen sends nothing and has no confidence");
    }

    [TestGroup("GameReaderDump")]
    static void GameReaderDump()
    {
        if (Environment.GetEnvironmentVariable("AA_GAME_DUMP") != "1") return;
        IOcr ocr = GameOcr();
        Func<string, Frame> L = GameFrame;
        Action<string, object> P = (name, o) => Console.WriteLine("DUMP " + name + ": " + Describe(o));
        foreach (string f in new[] { "00-launch.png", "01-home.png", "91-after-reopen.png", "OLD:offline-reward-collect.png" }) P("offline " + f, Readers.OfflineReward(L(f), ocr));
        foreach (string f in new[] { "21-pets.png", "24-pets-both-ready.png", "27-pets-after-hatch.png", "29a-left-started.png", "29d-right-empty.png", "29f-both-started.png", "OLD:pets-empty-right.png", "OLD:pets-empty-left.png", "OLD:pets-ready-near-paid-slot.png" }) P("pets " + f, Readers.Pets(L(f), ocr));
        foreach (string f in new[] { "25-egg-ready-popup.png", "28-empty-slot-popup.png", "29b-right-ready-popup.png", "29e-right-empty-popup.png" }) P("egg " + f, Readers.EggPopup(L(f), ocr));
        foreach (string f in new[] { "30-tech-root.png", "OLD:tech-category-complete.png" }) P("techroot " + f, Readers.TechRoot(L(f), ocr));
        foreach (string f in new[] { "33-tech-node-panel-locked.png", "OLD:tech-belt-level.png", "OLD:tech-research-timer.png" }) P("techpanel " + f, Readers.TechPanel(L(f), ocr));
        P("dungeons", Readers.Dungeons(L("40-dungeons.png"), ocr));
        P("modal", Readers.DungeonModal(L("41-dungeon-modal-hammer.png"), ocr));
        P("league", Readers.PvpLeague(L("50-skull-menu.png"), ocr));
        P("choose", Readers.ChooseOpponent(L("51-choose-opponent.png"), ocr));
        P("choose53", Readers.ChooseOpponent(L("53-back-to-choose.png"), ocr));
        P("result56", Readers.PvpResult(L("56-battle-3.png"), ocr));
        P("result57", Readers.PvpResult(L("57-battle-4.png"), ocr));
        foreach (string f in new[] { "10-self-stats-top.png", "11-self-stats-scrolled.png", "12-self-stats-scrolled2.png" }) P("own " + f, Readers.Profile(L(f), ocr, true));
        P("opp 52", Readers.Profile(L("52-opp-profile-top.png"), ocr, false));
        P("forged", Readers.ForgedItem(L("81-forge-item.png"), ocr));
        foreach (string f in new[] { "94-fairy-screen.png", "99a-fairy-after-close.png", "99b-fairy-second-button.png" }) P("fairy " + f, Readers.FairyPopup(L(f), ocr));
        foreach (string f in new[] { "97-fairy-topright-button.png", "98a-fairy-left.png", "98b-fairy-right.png" }) P("chooser " + f, Readers.FairyChooser(L(f), ocr));
    }

    static string Describe(object o)
    {
        if (o == null) return "null";
        if (o is string || o.GetType().IsPrimitive || o is TimeSpan || o is decimal || o.GetType().IsEnum) return o.ToString();
        if (o is System.Collections.IDictionary)
            return "{" + string.Join("; ", ((System.Collections.IDictionary)o).Keys.Cast<object>().Select(k => k + "=" + ((System.Collections.IDictionary)o)[k])) + "}";
        if (o is System.Collections.IEnumerable)
            return "[" + string.Join(", ", ((System.Collections.IEnumerable)o).Cast<object>().Select(Describe)) + "]";
        var type = o.GetType();
        if (type.Namespace != null && type.Namespace.StartsWith("AnvilAide", StringComparison.Ordinal) || type.Name == "StatCard")
        {
            var parts = new List<string>();
            foreach (var p in type.GetProperties())
            {
                if (p.GetIndexParameters().Length > 0 || p.Name == "Frame" || p.Name == "Notes" && false) continue;
                object v;
                try { v = p.GetValue(o, null); } catch (Exception) { continue; }
                if (v == null) continue;
                if (v is bool && !(bool)v) continue;
                if (v is int && (int)v == 0 && p.Name != "Level") continue;
                if (v is double && (double)v == 0) continue;
                parts.Add(p.Name + "=" + Describe(v));
            }
            return "{" + string.Join(", ", parts) + "}";
        }
        return o.ToString();
    }

    [TestGroup("GameSafeInput")]
    static void GameSafeInputTests()
    {
        // ---- refusals with saved evidence
        {
            var device = new FakeDevice(Capture("21-pets.png"));
            SafeInput input = NewSafeInput(device);
            InputResult wrong = input.Tap(Catalog.Home.OwnStats, ScreenId.Home, "t");
            Check(wrong.Refusal == Refusal.WrongScreen && wrong.Screen == ScreenId.Pets && !string.IsNullOrEmpty(wrong.DiagnosticFile) && File.Exists(wrong.DiagnosticFile), "A home tap on the pets screen is refused as WrongScreen and the frame is saved to diagnostics");
            InputResult mismatch = input.Tap(Catalog.Pets.LeftSlot, ScreenId.Home, "t");
            Check(mismatch.Refusal == Refusal.WrongTarget, "A target that does not belong to the expected screen is refused before any capture");
            Check(device.Captures == 1, "WrongTarget needs no fresh capture");
        }
        {
            var black = new Frame(1080, 1920);
            var device = new FakeDevice(black);
            SafeInput input = NewSafeInput(device);
            InputResult r = input.Tap(Catalog.Nav.Pvp, ScreenId.Home);
            Check(r.Refusal == Refusal.NoTapScreen && r.Screen == ScreenId.Unknown, "An unrecognised (black) screen allows no tap");
            InputResult manual = input.TapManual(540, 960);
            Check(manual.Refusal == Refusal.NoTapScreen, "An unrecognised screen allows no manual tap either");
            var landscape = new FakeDevice(new Frame(1920, 1080));
            InputResult land = NewSafeInput(landscape).Tap(Catalog.Nav.Pvp, ScreenId.Home);
            Check(land.Refusal == Refusal.NoTapScreen && land.Screen == ScreenId.Landscape, "A landscape frame (launcher) allows no tap");
            var battle = new FakeDevice(Capture("54-battle-1.png"));
            Check(NewSafeInput(battle).TapManual(540, 1705).Refusal == Refusal.NoTapScreen, "The PvP battle screen allows no tap (Leave is never needed)");
        }

        // ---- forbidden zones, tapped by a person through the phone view
        var zoneCases = new (string name, string file, int x, int y, Refusal expected)[]
        {
            ("AUTO OFF toggle", "02-home.png", 660, 1010, Refusal.ForbiddenZone), ("first skill button", "02-home.png", 760, 1000, Refusal.ForbiddenZone),
            ("shop button", "02-home.png", 970, 1810, Refusal.ForbiddenZone), ("gem balance", "02-home.png", 975, 75, Refusal.ForbiddenZone), ("gem plus", "02-home.png", 880, 75, Refusal.ForbiddenZone),
            ("chat", "02-home.png", 500, 1690, Refusal.ForbiddenZone), ("Slot +1", "21-pets.png", 775, 1470, Refusal.ForbiddenZone), ("Slot +1 label", "21-pets.png", 775, 1410, Refusal.ForbiddenZone),
            ("gem balance on pets", "21-pets.png", 980, 70, Refusal.ForbiddenZone), ("fairy Upgrade", "94-fairy-screen.png", 540, 1128, Refusal.ForbiddenZone),
            ("forge Skip", "80-forge-level-panel.png", 540, 1530, Refusal.ForbiddenZone), ("Create a Clan", "60-clan-entry.png", 540, 1420, Refusal.ForbiddenZone),
            ("premium track", "95-scroll-icon-screen.png", 800, 1000, Refusal.ForbiddenZone), ("shop body", "70-shop-top.png", 540, 500, Refusal.ForbiddenZone), ("shop gem pack", "71-shop-scroll1.png", 600, 700, Refusal.ForbiddenZone),
            ("shop navigation", "70-shop-top.png", 108, 1810, Refusal.ForbiddenZone), ("research Skip side", "33-tech-node-panel-locked.png", 250, 1150, Refusal.ForbiddenZone), ("research Cancel side", "33-tech-node-panel-locked.png", 800, 1150, Refusal.ForbiddenZone),
            ("shop X is the way out", "70-shop-top.png", 970, 1810, Refusal.None), ("pets ready slot", "24-pets-both-ready.png", 412, 1440, Refusal.None), ("home info button", "02-home.png", 160, 1458, Refusal.None),
            ("egg Hatch", "25-egg-ready-popup.png", 540, 1235, Refusal.None), ("close X", "10-self-stats-top.png", 540, 1632, Refusal.None)
        };
        foreach (var z in zoneCases)
        {
            var device = new FakeDevice(Capture(z.file));
            SafeInput input = NewSafeInput(device);
            InputResult r = input.TapManual(z.x, z.y);
            Check(r.Refusal == z.expected, "Manual tap on " + z.name + " (" + z.file + " " + z.x + "," + z.y + ") -> " + z.expected + (r.Refusal == z.expected ? "" : " (got " + r + ")"));
        }

        // ---- the pink gem detector, independent of the zones
        {
            Rect button;
            Frame frame = HomeWithGemButton(out button);
            var device = new FakeDevice(frame);
            Check(new ScreenClassifier().Classify(frame).Id == ScreenId.Home, "The synthetic home frame with a pasted Skip button is still Home");
            SafeInput input = NewSafeInput(device);
            var skip = new Target("Test.Skip", new[] { ScreenId.Home }, button, null);
            InputResult r = input.Tap(skip, ScreenId.Home, "egg");
            Check(r.Refusal == Refusal.GemRisk && r.Reason.Contains("pink"), "A target on a pink gem Skip button is refused as a gem risk (" + r.Reason + ")");
            Rect beside = new Rect(button.X - 60, button.Y + 20, 40, 40);   // beside the button: the gem is within the 12 px margin
            var near = new Target("Test.Near", new[] { ScreenId.Home }, new Rect(button.X - 5, button.Y - 5, 20, 20), null);
            var far = new Target("Test.Far", new[] { ScreenId.Home }, new Rect(700, 300, 60, 60), null);
            Check(input.Tap(far, ScreenId.Home, "egg").Ok, "A target far from the gem is fine (" + beside + " not needed)");

            // escalation: three gem refusals in a row switch the task off until Resume
            var disabledEvents = new List<string>();
            input.TaskDisabled += (t, why) => disabledEvents.Add(t);
            input.Tap(skip, ScreenId.Home, "egg");
            Check(input.GemRefusalStreak("egg") == 1 && !input.IsDisabled("egg"), "One gem refusal is counted for the task");
            Check(input.Tap(far, ScreenId.Home, "egg").Ok && input.GemRefusalStreak("egg") == 0, "A safe tap ends the streak");
            input.Tap(skip, ScreenId.Home, "egg");
            input.Tap(skip, ScreenId.Home, "egg");
            Check(!input.IsDisabled("egg") && input.GemRefusalStreak("egg") == 2, "Two refusals in a row do not switch the task off");
            InputResult third = input.Tap(skip, ScreenId.Home, "egg");
            Check(input.IsDisabled("egg") && disabledEvents.Count == 1 && disabledEvents[0] == "egg", "The third gem refusal in a row switches the task off and raises TaskDisabled");
            InputResult blocked = input.Tap(far, ScreenId.Home, "egg");
            Check(blocked.Refusal == Refusal.TaskDisabled, "A disabled task cannot tap even a safe target");
            Check(input.Tap(far, ScreenId.Home, "other task").Ok, "Other tasks are not affected");
            Check(input.Tap(far, ScreenId.Home, null).Ok, "Anonymous requests are not affected");
            input.Resume("egg");
            Check(!input.IsDisabled("egg") && input.GemRefusalStreak("egg") == 0 && input.Tap(far, ScreenId.Home, "egg").Ok, "Resume re-enables the task and clears the streak");

            // a non-gem refusal between two gem refusals does not hide the streak
            input.Resume("egg2");
            input.Tap(skip, ScreenId.Home, "egg2");
            input.Tap(Catalog.Pets.LeftSlot, ScreenId.Home, "egg2");
            input.Tap(skip, ScreenId.Home, "egg2");
            Check(input.GemRefusalStreak("egg2") == 2, "Other refusals neither reset nor add to the gem-risk streak");

            // a person's tap on the gem is refused too
            Rect gem = new Rect(button.X + 30, button.Y + 30, 10, 10);
            InputResult manual = input.TapManual(gem.X, gem.Y);
            Check(manual.Refusal == Refusal.GemRisk, "A manual tap on the pasted gem button is refused (" + manual + ")");
            Check(input.TapManual(700, 330).Ok, "A manual tap on empty sky is accepted");
        }

        // ---- diagnostics are capped
        {
            var device = new FakeDevice(Capture("21-pets.png"));
            SafeInput input = NewSafeInput(device);
            Directory.CreateDirectory(input.DiagnosticsFolder);
            for (int i = 0; i < SafeInput.MaxDiagnosticFiles - 1; i++) File.WriteAllBytes(Path.Combine(input.DiagnosticsFolder, "19990101-000000-" + i.ToString("D3") + "-old.png"), new byte[10]);
            for (int i = 0; i < 4; i++) input.Tap(Catalog.Home.OwnStats, ScreenId.Home);
            string[] files = Directory.GetFiles(input.DiagnosticsFolder, "*.png");
            Check(files.Length == SafeInput.MaxDiagnosticFiles && files.Any(f => !Path.GetFileName(f).StartsWith("1999")) && !files.Any(f => f.EndsWith("000-old.png")), "Diagnostics keep the newest " + SafeInput.MaxDiagnosticFiles + " pictures and drop the oldest (" + files.Length + ")");
        }

        // ---- real (non dry-run) sends go to the device, once, at the target's point
        {
            var device = new FakeDevice(Capture("24-pets-both-ready.png"));
            SafeInput input = NewSafeInput(device, dryRun: false);
            InputResult r = input.Tap(Catalog.Pets.LeftSlot, ScreenId.Pets, "eggs");
            Check(r.Ok && r.Sent && device.Inputs.Count == 1 && device.Inputs[0] == "tap 412 1440", "A real tap reaches the device exactly once: " + string.Join(",", device.Inputs));
            device.Inputs.Clear();
            input.Tap(Catalog.Pets.LeftSlot, ScreenId.Home, "eggs");
            Check(device.Inputs.Count == 0, "A refused tap sends nothing");
            Check(input.LaunchGame().Refusal == Refusal.NotNeeded && device.Inputs.Count == 0, "LaunchGame is refused while the game is in the foreground");
            var launcher = new FakeDevice(new Frame(1920, 1080)) { GameForeground = false };
            SafeInput li = NewSafeInput(launcher, dryRun: false);
            Check(li.LaunchGame().Ok && launcher.Inputs.SequenceEqual(new[] { "launch" }), "LaunchGame starts the game from the launcher");
        }

        // ---- swipes stay in corridors
        {
            var device = new FakeDevice(Capture("10-self-stats-top.png"));
            SafeInput input = NewSafeInput(device, dryRun: false);
            InputResult drag = input.DragCorridor(Catalog.Profile.StatList, -190, 1200, ScreenId.OwnProfile, "profile");
            Check(drag.Ok && device.Inputs.Count == 1 && device.Inputs[0].StartsWith("swipe 580 1395 580 1205 1200"), "DragCorridor drags up inside the stat list (" + string.Join(",", device.Inputs) + ")");
            device.Inputs.Clear();
            InputResult big = input.DragCorridor(Catalog.Profile.StatList, -900, 1200, ScreenId.OwnProfile, "profile");
            Check(big.Ok && device.Inputs.Count == 1 && device.Inputs[0].EndsWith("1200") && Catalog.Profile.StatList.Rect.Contains(580, int.Parse(device.Inputs[0].Split(' ')[4])), "A drag longer than the corridor is clamped to stay inside it");
            device.Inputs.Clear();
            InputResult outside = input.Swipe(Catalog.Profile.StatList, 580, 1400, 580, 900, 500, ScreenId.OwnProfile);
            Check(outside.Refusal == Refusal.OutsideCorridor && device.Inputs.Count == 0, "A swipe that leaves the corridor is refused");
            Check(input.Swipe(Catalog.TechTree.Scroll, 930, 1200, 930, 800, 2000, ScreenId.OwnProfile).Refusal == Refusal.WrongTarget, "A corridor of another screen is refused");
            var pets = new FakeDevice(Capture("21-pets.png"));
            Check(NewSafeInput(pets).DragCorridor(Catalog.Profile.StatList, -100, 500, ScreenId.OwnProfile).Refusal == Refusal.WrongScreen, "A drag on the wrong screen is refused");
        }

        // ---- WaitFor polls every 300 ms and times out
        {
            var clock = new TestClock();
            var device = new FakeDevice(new Frame(1080, 1920), new Frame(1080, 1920), Capture("21-pets.png"));
            SafeInput input = NewSafeInput(device, true, clock);
            DateTime start = clock.Now;
            WaitResult w = input.WaitFor(new[] { ScreenId.Pets }, TimeSpan.FromSeconds(5));
            Check(w.Matched && w.Polls == 3 && w.Last.Id == ScreenId.Pets && (clock.Now - start).TotalMilliseconds == 600, "WaitFor finds the screen on the third poll after two 300 ms sleeps (" + w.Polls + " polls, " + (clock.Now - start).TotalMilliseconds + " ms)");
            var idle = new FakeDevice(Capture("02-home.png"));
            var clock2 = new TestClock();
            WaitResult t = NewSafeInput(idle, true, clock2).WaitFor(new[] { ScreenId.Pets }, TimeSpan.FromSeconds(3));
            Check(t.TimedOut && !t.Matched && t.Last.Id == ScreenId.Home && t.Polls >= 10 && t.Polls <= 12, "WaitFor times out after about 3 s of 300 ms polls (" + t.Polls + " polls)");
            var err = new FakeDevice();
            WaitResult broken = NewSafeInput(err).WaitFor(new[] { ScreenId.Pets }, TimeSpan.FromSeconds(1));
            Check(broken.TimedOut && broken.Error != null, "WaitFor survives a device error and reports it");
        }

        // ---- structure: only SafeInput builds an input-enabled device
        {
            var offenders = new List<string>();
            var holders = new List<string>();
            foreach (string file in Directory.GetFiles(Path.Combine(project, "src"), "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                string name = Path.GetFileName(file);
                if (System.Text.RegularExpressions.Regex.IsMatch(text, @"new\s+AdbDevice\s*\([^;)]*(,|allowInput|true)") && name != "SafeInput.cs") offenders.Add(name);
                if (file.Contains(Path.DirectorySeparatorChar + "Device" + Path.DirectorySeparatorChar)) continue;
                if (text.Contains("IDevice") && name != "SafeInput.cs") holders.Add(name);
            }
            Check(offenders.Count == 0, "No source except SafeInput.cs constructs an input-enabled AdbDevice (found: " + string.Join(", ", offenders) + ")");
            Check(File.ReadAllText(Path.Combine(project, "src", "Game", "SafeInput.cs")).Contains("new AdbDevice(client, allowInput: true)"), "SafeInput.ForAdb is where the input-enabled device is created");
            Check(holders.Count == 0, "No source outside Device/ and SafeInput.cs holds an IDevice (found: " + string.Join(", ", holders) + ")");
            var inputFiles = Directory.GetFiles(Path.Combine(project, "src"), "*.cs", SearchOption.AllDirectories)
                .Where(f => new[] { "input tap", "input swipe", "input keyevent", "input text", "monkey -p" }.Any(File.ReadAllText(f).Contains)).Select(Path.GetFileName).ToList();
            Check(inputFiles.Count == 1 && inputFiles[0] == "AdbDevice.cs", "Device input commands are still built only in AdbDevice.cs (found: " + string.Join(", ", inputFiles) + ")");
        }
    }

    // ================================================================================================ review additions

    static Frame Blend(Frame a, Frame b, double alpha)
    {
        var o = new Frame(a.Width, a.Height);
        for (int i = 0; i < o.Bgra.Length; i++) o.Bgra[i] = (byte)(a.Bgra[i] * (1 - alpha) + b.Bgra[i] * alpha);
        return o;
    }

    [TestGroup("GameReview")]
    static void GameReviewTests()
    {
        // ---- the full extent of every forbidden button is covered, not just its centre
        var buttons = new (string name, string file, Rect box)[]
        {
            ("Create a Clan", "60-clan-entry.png", Rect.FromEdges(378, 1380, 703, 1540)), ("Create a Clan (search)", "61-clan-search.png", Rect.FromEdges(378, 1380, 703, 1540)),
            ("fairy Upgrade", "94-fairy-screen.png", Rect.FromEdges(388, 1050, 692, 1207)), ("fairy Upgrade (restored)", "99c-fairy-restored.png", Rect.FromEdges(388, 1050, 692, 1207)),
            ("forge Skip", "80-forge-level-panel.png", Rect.FromEdges(375, 1450, 705, 1615)),
            ("Slot +1", "21-pets.png", Rect.FromEdges(715, 1445, 833, 1508)),
            ("gem pill pets", "21-pets.png", Rect.FromEdges(848, 45, 1040, 100)), ("gem pill home", "02-home.png", Rect.FromEdges(858, 52, 1040, 100)), ("gem pill tech", "30-tech-root.png", Rect.FromEdges(848, 45, 1040, 100)),
            ("gem pill in forge panel", "80-forge-level-panel.png", Rect.FromEdges(565, 355, 745, 410)),
            ("crown plus home", "02-home.png", Rect.FromEdges(650, 52, 835, 105)), ("crown plus in forge panel", "80-forge-level-panel.png", Rect.FromEdges(315, 355, 500, 412)),
            ("eggshell plus pets", "21-pets.png", Rect.FromEdges(22, 45, 210, 105)),
        };
        foreach (var b in buttons)
        {
            int bad = 0; string first = null;
            SafeInput person = NewSafeInput(new FakeDevice(Capture(b.file)));
            person.SaveDiagnostics = false;
            for (int y = b.box.Y + 2; y < b.box.Bottom - 1; y += 9)
                for (int x = b.box.X + 2; x < b.box.Right - 1; x += 9)
                {
                    InputResult r = person.TapManual(x, y);
                    if (r.Ok) { bad++; if (first == null) first = x + "," + y; }
                }
            Check(bad == 0, "A manual tap anywhere on " + b.name + " " + b.box + " is refused (" + bad + " accepted, first " + first + ")");
        }

        // ---- no catalog target overlaps a forbidden zone of its own screens
        foreach (Target t in Catalog.All)
            foreach (ScreenId s in t.Screens)
                foreach (Zone z in Catalog.Forbidden(s))
                    Check(!z.Rect.Intersects(t.Rect) && !z.Rect.Contains(t.TapX, t.TapY), "Target " + t.Name + " does not overlap zone " + z.Name + " on " + s);

        // ---- cross-fades between two screens are never a different confident screen
        var all = AllExpected().Where(e => Frame.FromPng(e.path).IsReference).ToList();
        var frames = all.ToDictionary(e => e.path, e => Frame.FromPng(e.path));
        var cls = new ScreenClassifier(GameOcr());
        var rng = new Random(5);
        int wrongBlend = 0, blends = 0, leaveOnlyBlend = 0;
        for (int i = 0; i < 400; i++)
        {
            var a = all[rng.Next(all.Count)]; var b = all[rng.Next(all.Count)];
            double alpha = new[] { 0.2, 0.5, 0.8 }[rng.Next(3)];
            Classification c = cls.Classify(Blend(frames[a.path], frames[b.path], alpha));
            blends++;
            if (c.Id == ScreenId.Unknown || c.Id == a.id || c.Id == b.id) continue;
            if (LeaveOnlyClan(a.id, c.Id) || LeaveOnlyClan(b.id, c.Id)) { leaveOnlyBlend++; Console.WriteLine("DIAG blend " + Path.GetFileName(a.path) + " + " + Path.GetFileName(b.path) + " @" + alpha + " -> the leave-only clan page"); }
            else { wrongBlend++; Console.WriteLine("DIAG blend " + Path.GetFileName(a.path) + " + " + Path.GetFileName(b.path) + " @" + alpha + " -> " + c); }
        }
        Check(wrongBlend == 0, "A cross-fade of two screens is Unknown or one of the two (" + blends + " blends, " + wrongBlend + " wrong, " + leaveOnlyBlend + " the leave-only clan page)");
    }

    [TestGroup("GameReviewSafety")]
    static void GameReviewSafetyTests()
    {
        // ---- every capture file has an expected id in the table (a new capture must be classified by hand)
        var known = new HashSet<string>(AllExpected().Select(e => Path.GetFullPath(e.path)), StringComparer.OrdinalIgnoreCase);
        foreach (string dir in new[] { captures, oldFixtures })
            foreach (string file in Directory.GetFiles(dir, "*.png"))
                Check(known.Contains(Path.GetFullPath(file)), Path.GetFileName(file) + " is in the expected-screen table");
        var tree = new ScreenClassifier(GameOcr());
        foreach (string file in Directory.GetFiles(Path.Combine(project, "research", "scroll"), "*.png"))
            Check(tree.Classify(Frame.FromPng(file)).Id == ScreenId.TechTree, "Tech tree scroll capture " + Path.GetFileName(file) + " is a TechTree");

        // ---- a swipe that does not move would act as a tap: refused
        {
            var device = new FakeDevice(Capture("10-self-stats-top.png"));
            SafeInput input = NewSafeInput(device, dryRun: false);
            InputResult still = input.Swipe(Catalog.Profile.StatList, 580, 1300, 580, 1300, 500, ScreenId.OwnProfile, "profile");
            InputResult tiny = input.Swipe(Catalog.Profile.StatList, 580, 1300, 583, 1304, 500, ScreenId.OwnProfile, "profile");
            Check(!still.Ok && !tiny.Ok && device.Inputs.Count == 0, "A swipe shorter than " + SafeInput.MinSwipePixels + " px is refused (it would be a tap)");
            Check(input.DragCorridor(Catalog.Profile.StatList, 0, 500, ScreenId.OwnProfile).Ok == false, "A zero-length corridor drag is refused");
            Check(input.Swipe(Catalog.Profile.StatList, 580, 1400, 580, 1250, 500, ScreenId.OwnProfile, "profile").Ok, "A real drag inside the corridor is still sent");
        }

        // ---- events are raised outside SafeInput's lock: a handler may wait for another thread that uses SafeInput
        {
            var device = new FakeDevice(Capture("21-pets.png"));
            SafeInput input = NewSafeInput(device);
            input.SaveDiagnostics = false;
            bool otherThreadFinished = false;
            input.Refused += r =>
            {
                var t = new System.Threading.Thread(() => { input.Capture(); otherThreadFinished = true; });
                t.Start();
                t.Join(5000);   // would deadlock if the handler ran inside the lock
            };
            input.Tap(Catalog.Home.OwnStats, ScreenId.Home, "t");
            Check(otherThreadFinished, "A Refused handler that waits for another thread using SafeInput does not deadlock");
        }

        // ---- readers do not invent a result for a frame that is not their popup
        IOcr ocr = GameOcr();
        if (ocr != null)
        {
            foreach (string file in new[] { "02-home.png", "95-scroll-icon-screen.png", "21-pets.png" })
            {
                Check(Readers.PvpResult(Capture(file), ocr).Confidence == 0, "PvpResult on " + file + " reads nothing");
                Check(Readers.DungeonModal(Capture(file), ocr).Confidence == 0, "DungeonModal on " + file + " reads nothing");
            }
            Check(Readers.PvpResult(Capture("56-battle-3.png"), ocr).Outcome == FightOutcome.Win, "PvpResult still reads the real result popup");
        }
    }
}
