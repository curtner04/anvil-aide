using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The game's info announcements (live 2026-11-11 04:39-06:36, research\live-w11\announce): "Skin Giveaway!", one blue Okay, nothing to buy, no close X.
// AnvilAide 0.3.6 did not know the popup, so every round failed with "The game did not start (the screen shows Unknown)" for two hours. The classifier
// now knows the KIND, narrowly (ScreenId.Announcement), the navigator closes it with one verified tap, and anything that is not exactly that stays
// Unknown. Nothing here touches an emulator.
public static partial class Tests
{
    static string AnnDir { get { return Path.Combine(project, "research", "live-w11", "announce"); } }
    static Frame AnnFrame(string name) { return Frame.FromPng(Path.Combine(AnnDir, name + ".png")); }

    const string AnnOverForged = "w11-announce-0439-round-failed", AnnOverDied = "w11-announce-skin-giveaway-you-died", AnnFresh = "w11-announce-skin-giveaway", AnnAfter = "w11-announce-after-okay";

    /// <summary>The fresh announcement frame with something drawn on it (a button, an X, a gem, words).</summary>
    static Frame AnnDraw(Frame source, Action<Graphics> draw)
    {
        using (Bitmap bmp = source.ToBitmap())
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            draw(g);
            return Frame.FromBitmap(bmp);
        }
    }

    /// <summary>Home dimmed like a backdrop with the announcement's panel pasted over it (the popup over a normal Home).</summary>
    static Frame AnnOverHome()
    {
        Frame home = Dimmed(Capture("02-home.png"), 0.3);
        Frame real = AnnFrame(AnnFresh);
        ClPaste(real, new Rect(160, 680, 760, 560), home, 160, 680);
        return home;
    }

    static SafeInput AnnInput(IDevice device, TestClock clock = null)
    {
        clock = clock ?? new TestClock();
        var c = clock;
        var input = new SafeInput(device, GameOcr(), c, ms => { c.Now = c.Now.AddMilliseconds(ms); });
        input.DiagnosticsFolder = Path.Combine(scratch, "diagnostics-announce-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        return input;
    }

    static bool AnnTapOnOkay(string tap)
    {
        string[] p = tap.Split(',');
        int x, y;
        return p.Length == 2 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y) && x >= 393 && x <= 687 && y >= 1024 && y <= 1170;
    }

    [TestGroup("Announce")]
    static void AnnounceTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        var cls = new ScreenClassifier(GameOcr());
        Frame fresh = AnnFrame(AnnFresh);

        // ---------------------------------------------------------------- the real frames
        foreach (string n in new[] { AnnOverForged, AnnOverDied, AnnFresh })
        {
            Classification c = cls.Classify(AnnFrame(n));
            Check(c.Id == ScreenId.Announcement && c.Confidence >= ScreenClassifier.Trusted, n + " is an Announcement (" + c + ")");
            Check((c.Title ?? "").IndexOf("giveaway", StringComparison.OrdinalIgnoreCase) >= 0, n + ": the title reads Skin Giveaway! (read '" + c.Title + "')");
            Check(!c.Button.IsEmpty && c.Button.X >= 385 && c.Button.Right <= 695 && c.Button.Y >= 1015 && c.Button.Bottom <= 1180, n + ": its Okay button is located (" + c.Button + ")");
            Check((c.Text ?? "").IndexOf("discord", StringComparison.OrdinalIgnoreCase) >= 0, n + ": the body is read (" + c.Text + ")");
        }
        Classification after = cls.Classify(AnnFrame(AnnAfter));
        Check(after.Id != ScreenId.Announcement && after.Id == ScreenId.ForgedItem, "the frame after Okay is the forged-item popup again, not an Announcement (" + after + ")");
        Check((int)ScreenId.Announcement == (int)ScreenId.WarRewards + 1 && (int)ScreenId.UpdateRequired == (int)ScreenId.Announcement + 1, "Announcement keeps its number, appended after WarRewards (0.3.13 appended UpdateRequired after it)");

        // the announcement over a normal Home (the case of every round on 2026-11-11 before the forged-item popup came up)
        Classification overHome = cls.Classify(AnnOverHome());
        Check(overHome.Id == ScreenId.Announcement && overHome.Confidence >= ScreenClassifier.Trusted, "the announcement over a dimmed Home is an Announcement (" + overHome + ")");

        // without text recognition nothing is accepted
        Check(new ScreenClassifier(null).Classify(fresh).Id != ScreenId.Announcement, "without OCR the popup is never an Announcement");

        // ---------------------------------------------------------------- the Okay target is verified on the fresh frame
        Classification real = cls.Classify(fresh);
        var okay = Catalog.Announcement.OkayAt(real.Button);
        var device = new FakeDevice(fresh);
        InputResult tap = AnnInput(device).Tap(okay, ScreenId.Announcement, "round");
        Check(tap.Ok && device.Inputs.Count == 1 && AnnTapOnOkay(device.Inputs[0].Replace("tap ", "").Replace(' ', ',')), "the Okay target is accepted and tapped once on the button (" + tap + "; " + string.Join(" | ", device.Inputs) + ")");
        var wrong = new FakeDevice(AnnFrame(AnnAfter));
        Check(!AnnInput(wrong).Tap(okay, ScreenId.Announcement, "round").Ok && wrong.Inputs.Count == 0, "the Okay target is refused once the popup is gone");
        Check(!AnnInput(new FakeDevice(fresh)).Tap(okay, ScreenId.Maintenance, "round").Ok, "the Okay target belongs to the Announcement screen only");
    }

    /// <summary>The real announcement with its title line painted over: a title with marks before and after it, centred as one line like the game does.</summary>
    static Frame AnnTitled(string title, Action<Graphics, int, int> before, Action<Graphics, int, int> after)
    {
        return AnnDraw(AnnFrame(AnnFresh), g =>
        {
            g.FillRectangle(Brushes.White, 180, 700, 720, 90);
            using (var font = new Font("Arial", 40, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                int text = (int)g.MeasureString(title, font, 2000, StringFormat.GenericTypographic).Width;
                int width = text + (before != null ? 56 : 0) + (after != null ? 56 : 0), x = 540 - width / 2;
                if (before != null) { before(g, x, 724); x += 56; }
                g.DrawString(title, font, Brushes.Black, x, 726, StringFormat.GenericTypographic);
                if (after != null) after(g, x + text + 12, 724);
            }
        });
    }

    static void AnnTree(Graphics g, int x, int y)
    {
        g.FillPolygon(new SolidBrush(Color.FromArgb(40, 120, 60)), new[] { new Point(x + 22, y), new Point(x + 44, y + 38), new Point(x, y + 38) });
        g.FillRectangle(new SolidBrush(Color.FromArgb(130, 80, 40)), x + 17, y + 38, 10, 8);
    }

    static void AnnGift(Graphics g, int x, int y)
    {
        g.FillRectangle(new SolidBrush(Color.FromArgb(215, 60, 35)), x, y + 4, 44, 42);
        g.FillRectangle(new SolidBrush(Color.FromArgb(245, 185, 60)), x + 17, y + 4, 10, 42);
    }

    [TestGroup("Announce")]
    static void AnnounceEmojiTitleTests()
    {
        // the words of the live popup of 2026-12-24: the way to the Discord link names the Account menu
        const string holiday = "Our second festive skin giveaway is now live on our official Discord! Join our community for another chance to win a skin. How to join: Account {0} Settings {0} Join Discord This won't be the last giveaway until New Year's, so make sure to check back regularly! Good luck and Happie Holidays!";
        foreach (string arrow in new[] { "\u2192", "->", ">", "+", "", "Y" })
            Check(AnnouncementWords.Refusal("Holiday Giveaway - Round 2!", string.Format(holiday, arrow)) == null, "the Holiday Giveaway text passes with the arrow read as '" + arrow + "' (" + AnnouncementWords.Refusal("Holiday Giveaway - Round 2!", string.Format(holiday, arrow)) + ")");
        foreach (string bad in new[] { "Your account was changed.", "Account problem. Open Settings to fix it.", "Go to Account > Settings and reset your account.", "Account > Settings > Shop", "Account > Settings > Buy gems" })
            Check(AnnouncementWords.Refusal("Notice", bad) != null, "'" + bad + "' is still refused");
        Check(AnnouncementWords.Refusal("Hi", "Are you sure?") != null && AnnouncementWords.Refusal("Hi", "Make sure you buy one") != null, "'are you sure' and buying after 'make sure' are still refused");
        Check(AnnouncementWords.Refusal("Round 3", "Win 1 of 5 prizes!") == null, "a round number and prizes are no currency and no price");
        Check(AnnouncementWords.Refusal("Hi", "5 pounds") != null && AnnouncementWords.Refusal("Hi", "a low pr1ce") != null, "pounds and a misread price are still refused");

        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        var cls = new ScreenClassifier(GameOcr());
        Action<string, Frame, bool> expect = (what, f, yes) =>
        {
            Classification c = cls.Classify(f);
            Check((c.Id == ScreenId.Announcement) == yes, what + (yes ? " is" : " is not") + " an Announcement (" + c + ")");
        };
        expect("a title between two emojis", AnnTitled("Holiday Giveaway", AnnTree, AnnGift), true);
        expect("a title with one emoji after it", AnnTitled("Holiday Giveaway", null, AnnGift), true);
        expect("a title with one emoji before it", AnnTitled("Holiday Giveaway", AnnTree, null), true);
        Frame titled = AnnTitled("Holiday Giveaway", AnnTree, AnnGift);
        expect("an emoji title with a red X in the corner", AnnDraw(titled, g => { g.FillEllipse(Brushes.Red, 850, 724, 44, 44); g.DrawLine(new Pen(Color.White, 5), 860, 734, 884, 758); g.DrawLine(new Pen(Color.White, 5), 884, 734, 860, 758); }), false);
        expect("an emoji title with a coloured mark in the body", AnnDraw(titled, g => AnnGift(g, 520, 930)), false);
        expect("a pink gem at the end of the title", AnnTitled("Holiday Giveaway", AnnTree, (g, x, y) => g.FillEllipse(new SolidBrush(Color.FromArgb(235, 60, 150)), x, y, 44, 44)), false);
        expect("a red X beside a centred title", AnnDraw(AnnTitled("Holiday Giveaway", null, null), g => g.FillEllipse(Brushes.Red, 730, 724, 44, 44)), false);

        // the real frame, where the capture is there (research\ is not in every copy of the source)
        string live = Path.Combine(project, "research", "live-w52", "announce", "w52-announce-holiday-giveaway.png");
        if (!File.Exists(live)) { Console.WriteLine("  (no capture of the Holiday Giveaway: skipped)"); return; }
        Frame real = Frame.FromPng(live);
        Classification h = cls.Classify(real);
        Check(h.Id == ScreenId.Announcement && h.Confidence >= ScreenClassifier.Trusted, "the live Holiday Giveaway is an Announcement (" + h + "; " + h.AnnouncementRefusal + ")");
        var device = new FakeDevice(real);
        InputResult tap = AnnInput(device).Tap(Catalog.Announcement.OkayAt(h.Button), ScreenId.Announcement, "round");
        Check(tap.Ok && device.Inputs.Count == 1, "its Okay is accepted and tapped once (" + tap + ")");
    }

    [TestGroup("Announce")]
    static void AnnounceSweepTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        var cls = new ScreenClassifier(GameOcr());
        // every other capture under research\ (the fixtures of every earlier session) is something else: no false positive anywhere
        int total = 0, wrong = 0;
        string announceDir = Path.GetFullPath(AnnDir);
        foreach (string path in Directory.GetFiles(Path.Combine(project, "research"), "*.png", SearchOption.AllDirectories))
        {
            string dir = Path.GetFullPath(Path.GetDirectoryName(path));
            if (string.Equals(dir, announceDir, StringComparison.OrdinalIgnoreCase) && !Path.GetFileNameWithoutExtension(path).EndsWith("after-okay")) continue;
            if (Path.GetFileName(path).StartsWith("w52-announce-holiday", StringComparison.OrdinalIgnoreCase)) continue;
            total++;
            Frame f;
            try { f = Frame.FromPng(path); } catch (Exception) { continue; }
            Classification c = cls.Classify(f);
            if (c.Id == ScreenId.Announcement) { wrong++; Check(false, Path.GetFileName(path) + " is wrongly an Announcement (" + c + ")"); }
        }
        Check(total > 150, "the sweep covered the research captures (" + total + " pictures)");
        Check(wrong == 0, "no other capture is an Announcement (" + wrong + " of " + total + ")");
        // the maintenance notices stay maintenance notices
        foreach (string f in new[] { "w4-maintenance-notice.png", "w4-maintenance-notice-merged.png" })
        {
            Classification c = cls.Classify(Capture(f));
            Check(c.Id == ScreenId.Maintenance && c.Announcement, f + " is still the maintenance notice (" + c + ")");
        }
    }

    [TestGroup("Announce")]
    static void AnnounceRefusalTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        var cls = new ScreenClassifier(GameOcr());
        Frame fresh = AnnFrame(AnnFresh);
        Action<string, Frame> refused = (what, f) =>
        {
            Classification c = cls.Classify(f);
            Check(c.Id != ScreenId.Announcement, what + " is not an Announcement (" + c + ")");
            var d = new FakeDevice(f);
            NavResult nav = new Navigator(AnnInput(d)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(d.Inputs.Count == 0 && !nav.Arrived, what + ": nothing is tapped (" + nav + "; " + string.Join(" | ", d.Inputs) + ")");
        };

        // ---- structure: a second button, a close X, a gem, another label
        refused("a second blue button above Okay", AnnDraw(fresh, g => g.FillRectangle(new SolidBrush(Color.FromArgb(0, 102, 255)), 400, 985, 280, 30)));
        refused("a grey second button above Okay", AnnDraw(fresh, g => g.FillRectangle(new SolidBrush(Color.FromArgb(150, 150, 150)), 330, 985, 420, 32)));
        refused("a red close X in the corner", AnnDraw(fresh, g => { g.FillEllipse(Brushes.Red, 850, 700, 44, 44); g.DrawLine(new Pen(Color.White, 5), 860, 710, 884, 734); g.DrawLine(new Pen(Color.White, 5), 884, 710, 860, 734); }));
        refused("a black close X in the corner", AnnDraw(fresh, g => { g.DrawLine(new Pen(Color.Black, 9), 850, 703, 892, 745); g.DrawLine(new Pen(Color.Black, 9), 892, 703, 850, 745); }));
        refused("a pink gem icon beside the button", AnnDraw(fresh, g => g.FillEllipse(new SolidBrush(Color.FromArgb(235, 60, 150)), 735, 1090, 36, 36)));
        refused("a tiny pink gem pixel cluster in the panel", AnnDraw(fresh, g => g.FillRectangle(new SolidBrush(Color.FromArgb(235, 60, 150)), 250, 1190, 8, 8)));
        refused("a button that reads Confirm", AnnDraw(fresh, g =>
        {
            g.FillRectangle(new SolidBrush(Color.FromArgb(0, 102, 255)), 410, 1040, 260, 100);
            using (var font = new Font("Arial", 56, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("Confirm", font, Brushes.White, 428, 1062);
        }));
        refused("a panel that is not centred", AnnDraw(fresh, g => { g.FillRectangle(new SolidBrush(Color.FromArgb(20, 20, 20)), 160, 680, 40, 560); }));

        // ---- the words: buying and spending are never closed, whatever the rest says
        var bad = new[]
        {
            new[] { "Buy the new skin pack in the shop", "now!" },
            new[] { "Spend 500 gems to get the new", "skin set." },
            new[] { "Get the skin set for only $4.99." },
            new[] { "Purchase the Starter Pack today and", "save big." },
            new[] { "Are you sure you want to continue?" },
            new[] { "Win 300 diamonds in our event!" },
            new[] { "Claim 1000 coins before the event ends." },
            new[] { "This offer costs a few gerns." },
            new[] { "Please confirm to receive your reward." },
        };
        foreach (var lines in bad) refused("the words '" + string.Join(" ", lines) + "'", PaintNotice(fresh, lines));

        // ---- the words that pass: a plain news text, and its variations
        var good = new[]
        {
            new[] { "Join our official Discord to enter.", "Good luck!" },
            new[] { "New skins will arrive next week.", "Thank you for playing!" },
        };
        foreach (var lines in good)
        {
            Classification c = cls.Classify(PaintNotice(fresh, lines));
            Check(c.Id == ScreenId.Announcement, "'" + string.Join(" ", lines) + "' is an Announcement (" + c + ")");
        }
        // an OK label instead of Okay is accepted too
        Frame ok = AnnDraw(fresh, g =>
        {
            g.FillRectangle(new SolidBrush(Color.FromArgb(0, 102, 255)), 410, 1040, 260, 100);
            using (var font = new Font("Arial", 56, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("OK", font, Brushes.White, 478, 1062);
        });
        Classification okc = cls.Classify(ok);
        Check(okc.Id == ScreenId.Announcement, "a button that reads OK is accepted (" + okc + ")");

        // the refusal carries its reason for the log and the attention text
        Classification held = cls.Classify(PaintNotice(fresh, "Spend 500 gems to get the new", "skin set."));
        Check(held.Id == ScreenId.Unknown && !string.IsNullOrEmpty(held.AnnouncementRefusal) && !string.IsNullOrEmpty(held.Title), "a refused popup is Unknown with its reason and title (" + held.AnnouncementRefusal + " / " + held.Title + ")");

        // the word rules on their own
        Check(AnnouncementWords.Refusal("Skin Giveaway!", "We're giving away one complete set of each new Skin to celebrate our community's creativity!") == null, "the Skin Giveaway text passes");
        Check(AnnouncementWords.Refusal("Hi", "get 5 gems") != null && AnnouncementWords.Refusal("Hi", "gems 5") != null && AnnouncementWords.Refusal("Hi", "1.5k crowns") != null, "a number next to a currency word is refused (before or after)");
        Check(AnnouncementWords.Refusal("Management news", "The management thanks you.") == null, "short words are matched whole ('gem' is not found in 'management')");
    }

    [TestGroup("Announce")]
    static void AnnounceNavigatorTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        Frame home = Capture("02-home.png");
        Frame fresh = AnnFrame(AnnFresh);

        // ---- over a normal Home: one tap on Okay, then Home
        {
            Frame over = AnnOverHome();
            var sd = new ScriptedDevice(over);
            sd.OnTap = (x, y, d) => { if (AnnTapOnOkay(x + "," + y)) d.Script = n => home; };
            var input = AnnInput(sd);
            var knowledge = new Knowledge();
            NavResult nav = new Navigator(input).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(nav.Arrived && sd.Taps.Count == 1 && AnnTapOnOkay(sd.Taps[0]), "an announcement over Home: one tap on Okay, then Home (" + nav + "; taps " + string.Join(" ", sd.Taps) + ")");
            Check(nav.ClosedAnnouncements.Count == 1 && (nav.ClosedAnnouncements[0].Title ?? "").IndexOf("giveaway", StringComparison.OrdinalIgnoreCase) >= 0, "the closed announcement's title is kept (" + (nav.ClosedAnnouncements.Count == 1 ? nav.ClosedAnnouncements[0].Title : "none") + ")");
            string file = nav.ClosedAnnouncements.Count == 1 ? nav.ClosedAnnouncements[0].File : null;
            Check(file != null && File.Exists(file) && Path.GetFileName(file).Contains("announce-") && file.EndsWith(".png"), "its picture is saved to diagnostics as announce-*.png (" + file + ")");
            Check(!nav.AnnouncementDismissed, "it is not counted as a maintenance notice");
            knowledge.NoteAnnouncements(nav.ClosedAnnouncements);
            Check(knowledge.Announcements != null && knowledge.Announcements.Recent.Count == 1 && knowledge.Announcements.Recent[0].Title == nav.ClosedAnnouncements[0].Title, "Knowledge keeps the title for the Dashboard");
            for (int i = 0; i < 7; i++) knowledge.NoteAnnouncements(new[] { new AnnouncementClosure { WhenUtc = DateTime.UtcNow, Title = "T" + i } });
            Check(knowledge.Announcements.Recent.Count == AnnouncementLog.Keep && knowledge.Announcements.Recent.Last().Title == "T6", "only the last few titles are kept (" + knowledge.Announcements.Recent.Count + ")");
        }

        // ---- over the "You Died!" overlay
        {
            var sd = new ScriptedDevice(AnnFrame(AnnOverDied));
            sd.OnTap = (x, y, d) => { if (AnnTapOnOkay(x + "," + y)) d.Script = n => home; };
            NavResult nav = new Navigator(AnnInput(sd)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(nav.Arrived && sd.Taps.Count == 1, "over the You Died overlay: one Okay tap, then Home (" + nav + ")");
        }

        // ---- over the forged-item popup: closed, then the walk goes on and stops where it always did (the popup waits for the forge logic)
        {
            var sd = new ScriptedDevice(AnnFrame(AnnOverForged));
            sd.OnTap = (x, y, d) => { if (AnnTapOnOkay(x + "," + y)) d.Script = n => AnnFrame(AnnAfter); };
            NavResult nav = new Navigator(AnnInput(sd)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(!nav.Arrived && nav.Blocker == Blocker.NeedsDecision && nav.ClosedAnnouncements.Count == 1 && sd.Taps.Count == 1, "over the forged-item popup: only Okay is tapped, the popup is left for the forge logic (" + nav + "; taps " + string.Join(" ", sd.Taps) + ")");
        }

        // ---- when the walk is somewhere else already (Pets), the announcement is closed and the walk continues
        {
            Frame pets = Capture("21-pets.png");
            Frame petsOver = Dimmed(pets, 0.3);
            ClPaste(fresh, new Rect(160, 680, 760, 560), petsOver, 160, 680);
            var sd = new ScriptedDevice(petsOver);
            sd.OnTap = (x, y, d) => { if (AnnTapOnOkay(x + "," + y)) d.Script = n => pets; };
            NavResult nav = new Navigator(AnnInput(sd)).GoTo(ScreenId.Pets, new NavOptions { Task = "round" });
            Check(nav.Arrived && sd.Taps.Count == 1 && nav.ClosedAnnouncements.Count == 1, "an announcement over Pets while going to Pets: closed, then arrived (" + nav + ")");
        }

        // ---- the setting off: nothing is tapped and the walk stops on it
        {
            var sd = new ScriptedDevice(AnnOverHome());
            NavResult nav = new Navigator(AnnInput(sd)).GoTo(ScreenId.Home, new NavOptions { Task = "round", CloseAnnouncements = false });
            Check(!nav.Arrived && nav.Blocker == Blocker.Unknown && sd.Taps.Count == 0 && nav.ClosedAnnouncements.Count == 0, "with the setting off the announcement is left alone, nothing is tapped (" + nav + ")");
        }

        // ---- the popup does not go away: one tap in the round, none after, one more after NewRound
        {
            var sd = new ScriptedDevice(AnnOverHome());
            var nv = new Navigator(AnnInput(sd));
            NavResult first = nv.GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(!first.Arrived && first.Blocker == Blocker.Stuck && sd.Taps.Count == 1, "an announcement that stays after Okay stops the walk after one tap (" + first + ")");
            NavResult second = nv.GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(!second.Arrived && sd.Taps.Count == 1, "it is not tapped again in the same round (" + second + "; taps " + sd.Taps.Count + ")");
            nv.NewRound();
            NavResult third = nv.GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(sd.Taps.Count == 2 && !third.Arrived, "the next round tries Okay once more (taps " + sd.Taps.Count + ")");
        }

        // ---- a dry run records the tap and sends nothing
        {
            var sd = new ScriptedDevice(AnnOverHome());
            var input = AnnInput(sd);
            input.DryRun = true;
            NavResult nav = new Navigator(input).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(sd.Taps.Count == 0 && !nav.Arrived && nav.Taps == 1, "a dry run sends nothing (" + nav + ")");
        }

        // ---- a popup with buying words is never tapped, and the pictures show why
        {
            var sd = new ScriptedDevice(PaintNotice(fresh, "Buy the new skin pack for 99 gems."));
            NavResult nav = new Navigator(AnnInput(sd)).GoTo(ScreenId.Home, new NavOptions { Task = "round" });
            Check(!nav.Arrived && sd.Taps.Count == 0 && nav.Blocker == Blocker.Unknown, "a buying announcement is left alone (" + nav + ")");
        }

        // ---- the setting: default on, old files load with it on, a file that says off keeps off
        Check(new AutomationSettings().CloseAnnouncements, "Close the game's announcements is on by default");
        var old = Json.Deserialize<AutomationSettings>("{\"DryRun\":false,\"PassiveWatch\":true}");
        Check(old != null && old.CloseAnnouncements, "an old settings file without the field loads with it on");
        var off = Json.Deserialize<AutomationSettings>("{\"CloseAnnouncements\":false}");
        Check(off != null && !off.CloseAnnouncements && !off.Clone().CloseAnnouncements, "a file that says off keeps it off (also through Clone)");
        Check(TaskHelpers.NavOptionsFor(new TaskContext { Settings = new AutomationSettings { CloseAnnouncements = false } }, "x").CloseAnnouncements == false && TaskHelpers.NavOptionsFor(new TaskContext(), "x").CloseAnnouncements, "tasks hand the setting to the navigator");

        // ---- the knowledge file keeps the titles
        {
            var k = new Knowledge();
            k.NoteAnnouncements(new[] { new AnnouncementClosure { WhenUtc = new DateTime(2026, 11, 11, 11, 39, 0, DateTimeKind.Utc), Title = "Skin Giveaway!", File = "x.png" } });
            string path = Path.Combine(scratch, "knowledge-announce-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
            var store = new KnowledgeStore(path);
            store.Save(k);
            var back = new Knowledge();
            store.Load(back);
            Check(back.Announcements != null && back.Announcements.Recent.Count == 1 && back.Announcements.Recent[0].Title == "Skin Giveaway!", "the closed announcements survive a save and load of the knowledge file");
        }
    }

    [TestGroup("Announce")]
    static void AnnounceEngineTests()
    {
        if (GameOcr() == null) { Console.WriteLine("  (Windows OCR unavailable: skipped)"); return; }
        Frame home = Capture("02-home.png");
        // the round of 2026-11-11 04:39: the game shows the announcement; before 0.3.7 every round failed with "the screen shows Unknown"
        using (var rig = new EnRig(screen: AnnOverHome()))
        {
            rig.Add("eggs");
            rig.Device.OnInput = line => { string[] p = line.Split(' '); if (p.Length == 3 && p[0] == "tap" && AnnTapOnOkay(p[1] + "," + p[2])) rig.Device.SetFrame(home); };
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Host.Iterate();
            RemoteStatus st = host.GetStatus();
            Check(st.State != "error" && string.IsNullOrEmpty(st.Attention), "the round no longer fails on the announcement (" + st.State + ": " + st.StateText + " " + st.Attention + ")");
            Check(EnCount(rig, "eggs") == 1, "and the due task runs in the same round");
            Check(rig.Device.Inputs.Count(i => i.StartsWith("tap")) == 1 && rig.Device.Inputs.Any(i => { string[] p = i.Split(' '); return p.Length == 3 && AnnTapOnOkay(p[1] + "," + p[2]); }), "exactly one tap, on Okay (" + string.Join(" | ", rig.Device.Inputs) + ")");
            Check(host.Knowledge.Announcements != null && host.Knowledge.Announcements.Recent.Count == 1 && (host.Knowledge.Announcements.Recent[0].Title ?? "").IndexOf("giveaway", StringComparison.OrdinalIgnoreCase) >= 0, "Knowledge keeps the title for the Dashboard");
        }
        // a popup about buying: left alone, the round fails with the reason (and the saved picture), nothing is tapped
        using (var rig = new EnRig(screen: PaintNotice(AnnFrame(AnnFresh), "Buy the new skin pack for 99 gems.")))
        {
            rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Host.Iterate();
            RemoteStatus st = host.GetStatus();
            Check(rig.Device.Inputs.Count(i => i.StartsWith("tap")) == 0 && EnCount(rig, "eggs") == 0, "a buying announcement is never tapped and no task runs (" + string.Join(" | ", rig.Device.Inputs) + ")");
            Check((st.StateText ?? "").Contains("alone") || (st.Attention ?? "").Contains("alone") || (st.Activity ?? "").Contains("alone"), "the status says it was left alone (" + st.State + ": " + st.StateText + " / " + st.Attention + " / " + st.Activity + ")");
            rig.Host.Notifier.Flush();
            Check(rig.Transport.Posts.Any(m => (m.Body ?? "").Contains("alone")), "the phone is told at once (" + rig.Transport.Posts.Count + " messages)");
        }
        // the setting off: the round pauses as before and nothing is tapped
        using (var rig = new EnRig(tweak: s => s.Automation.CloseAnnouncements = false, screen: AnnOverHome()))
        {
            rig.Add("eggs");
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Host.Iterate();
            Check(rig.Device.Inputs.Count(i => i.StartsWith("tap")) == 0 && EnCount(rig, "eggs") == 0, "with the setting off nothing is tapped and no task runs (" + string.Join(" | ", rig.Device.Inputs) + ")");
        }
    }
}
