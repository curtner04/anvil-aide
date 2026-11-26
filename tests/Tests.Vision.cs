using System;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using AnvilAide.Vision;

public static partial class Tests
{
    static Frame Capture(string name)
    {
        return Frame.FromPng(Path.Combine(captures, name));
    }

    /// <summary>A frame with a recognisable layout: red top-left quadrant, green top-right, blue bottom-left, white bottom-right.</summary>
    static Frame Quadrants(int w, int h)
    {
        var f = new Frame(w, h);
        f.Fill(new Rect(0, 0, w / 2, h / 2), 255, 0, 0);
        f.Fill(new Rect(w / 2, 0, w - w / 2, h / 2), 0, 255, 0);
        f.Fill(new Rect(0, h / 2, w / 2, h - h / 2), 0, 0, 255);
        f.Fill(new Rect(w / 2, h / 2, w - w / 2, h - h / 2), 255, 255, 255);
        return f;
    }

    static bool IsColour(Frame f, int x, int y, byte r, byte g, byte b, int tolerance = 3)
    {
        var p = f.Px(x, y);
        return Math.Abs(p.r - r) <= tolerance && Math.Abs(p.g - g) <= tolerance && Math.Abs(p.b - b) <= tolerance;
    }

    // ------------------------------------------------------------------------------------------ frames

    static byte[] MakeRaw(int w, int h, int format, int headerLength, Func<int, int, byte[]> rgbaAt)
    {
        var raw = new byte[headerLength + w * h * 4];
        BitConverter.GetBytes(w).CopyTo(raw, 0);
        BitConverter.GetBytes(h).CopyTo(raw, 4);
        BitConverter.GetBytes(format).CopyTo(raw, 8);
        if (headerLength == 16) BitConverter.GetBytes(0).CopyTo(raw, 12);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                rgbaAt(x, y).CopyTo(raw, headerLength + (y * w + x) * 4);
        return raw;
    }

    [TestGroup("Frame")]

    static void FrameTests()
    {
        // Normalise: 720x1280 (9:16) scales to the 1080x1920 reference with content in the same places.
        Frame small = Quadrants(720, 1280);
        Frame big = small.Normalise();
        Check(big.Width == 1080 && big.Height == 1920 && big.IsReference, "720x1280 normalises to 1080x1920");
        Check(IsColour(big, 270, 480, 255, 0, 0) && IsColour(big, 810, 480, 0, 255, 0) && IsColour(big, 270, 1440, 0, 0, 255) && IsColour(big, 810, 1440, 255, 255, 255), "Normalising keeps each quadrant where it was");
        Frame same = Quadrants(1080, 1920);
        Check(ReferenceEquals(same.Normalise(), same), "A frame that is already 1080x1920 is returned as is");
        Frame huge = Quadrants(2160, 3840).Normalise();
        Check(huge.IsReference && IsColour(huge, 270, 480, 255, 0, 0) && IsColour(huge, 810, 1440, 255, 255, 255), "2160x3840 shrinks to 1080x1920");
        Frame fine = Quadrants(540, 960).Normalise();
        Check(fine.IsReference, "540x960 enlarges to 1080x1920");

        // Other shapes are rejected with an explanation.
        var landscape = new Frame(1920, 1080);
        Frame none;
        Check(!landscape.TryNormalise(out none) && none == null && !landscape.IsReference && !landscape.IsPortrait916, "A 1920x1080 landscape frame is not normalised");
        Throws<UnsupportedFrameException>(() => landscape.Normalise(), "Normalise throws UnsupportedFrameException for landscape");
        try { landscape.Normalise(); } catch (UnsupportedFrameException ex) { Check(ex.Message.Contains("landscape") && ex.Message.Contains("launcher"), "The landscape message mentions the launcher"); }
        Throws<UnsupportedFrameException>(() => new Frame(1000, 1000).Normalise(), "A square frame is rejected");
        Throws<UnsupportedFrameException>(() => new Frame(1080, 1800).Normalise(), "A 3:5 portrait frame is rejected");
        Check(new Frame(1080, 1920).IsPortrait916 && new Frame(720, 1280).IsPortrait916 && new Frame(1081, 1921).IsPortrait916, "9:16 detection tolerates a pixel of rounding");

        // Crop / Scale / Px
        Frame crop = big.Crop(new Rect(900, 1700, 500, 500));
        Check(crop.Width == 180 && crop.Height == 220, "Crop clips to the frame");
        Throws<ArgumentOutOfRangeException>(() => big.Crop(new Rect(2000, 2000, 10, 10)), "Crop of a region outside the frame throws");
        Check(big.Crop(new Rect(0, 0, 10, 10)).Scale(3).Width == 30 && big.Crop(new Rect(0, 0, 10, 10)).Scale(1).Width == 10, "Scale enlarges by a whole factor");
        Check(big.Px(-1, 5).r == 0 && big.Px(5, 99999).b == 0, "Px outside the frame reads black instead of throwing");
        byte r, g, b;
        (r, g, b) = big.Px(100, 100);
        Check(r == 255 && g == 0 && b == 0, "Px returns an (r, g, b) tuple");
        GreyImage grey = new Frame(4, 4).ToGrey();
        Check(grey.Width == 4 && grey.Data.All(v => v == 0), "ToGrey of black is zero");
        var white = new Frame(2, 2); white.Fill(new Rect(0, 0, 2, 2), 255, 255, 255);
        Check(white.ToGrey().Data.All(v => v >= 254), "ToGrey of white is about 255");

        // PNG round trip through disk
        string png = Path.Combine(scratch, "round.png");
        small.SavePng(png);
        Frame loaded = Frame.FromPng(png);
        Check(loaded.Width == 720 && loaded.Height == 1280 && loaded.Bgra.SequenceEqual(small.Bgra), "SavePng and FromPng round-trip exactly");
        Throws<UnsupportedFrameException>(() => Frame.FromPngBytes(new byte[] { 1, 2, 3, 4 }), "FromPngBytes rejects bytes that are not an image");

        // Real captures load at the reference size
        Frame real = Capture("10-self-stats-top.png");
        Check(real.IsReference && real.Normalise() == real, "A real capture is 1080x1920");

        // Raw screencap parsing
        Func<int, int, byte[]> pattern = (x, y) => new byte[] { (byte)(x * 10), (byte)(y * 10), 30, 77 };
        Frame raw12 = Frame.FromRaw(MakeRaw(16, 24, 1, 12, pattern));
        Check(raw12.Width == 16 && raw12.Height == 24, "FromRaw reads the size from a 12-byte header (Android 9)");
        var px = raw12.Px(3, 7);
        Check(px.r == 30 && px.g == 70 && px.b == 30 && raw12.Bgra[3] == 255, "FromRaw converts RGBA to BGRA and forces opaque alpha");
        Frame raw16 = Frame.FromRaw(MakeRaw(16, 24, 2, 16, pattern));
        Check(raw16.Width == 16 && raw16.Bgra.SequenceEqual(raw12.Bgra), "FromRaw reads a 16-byte header (Android 10+, RGBX) with the same pixels");
        Frame rawBgra = Frame.FromRaw(MakeRaw(16, 24, 5, 12, (x, y) => new byte[] { 1, 2, 3, 4 }));
        Check(rawBgra.Bgra[0] == 1 && rawBgra.Bgra[2] == 3 && rawBgra.Bgra[3] == 255, "FromRaw reads BGRA_8888 without swapping");
        int w, h, fmt, header; string error;
        Check(Frame.TryParseRawHeader(MakeRaw(16, 24, 1, 12, pattern), out w, out h, out fmt, out header, out error) && w == 16 && h == 24 && fmt == 1 && header == 12, "TryParseRawHeader reports size, format and header length");
        byte[] truncated = MakeRaw(16, 24, 1, 12, pattern); Array.Resize(ref truncated, truncated.Length - 50);
        Check(!Frame.TryParseRawHeader(truncated, out w, out h, out fmt, out header, out error) && error.Contains("does not match"), "A truncated capture is rejected");
        Throws<UnsupportedFrameException>(() => Frame.FromRaw(new byte[5]), "A tiny buffer is rejected");
        Throws<UnsupportedFrameException>(() => Frame.FromRaw(MakeRaw(16, 24, 99, 12, pattern)), "An unknown pixel format is rejected");
        byte[] zero = new byte[64]; BitConverter.GetBytes(0).CopyTo(zero, 0);
        Throws<UnsupportedFrameException>(() => Frame.FromRaw(zero), "A zero-size header is rejected");
        byte[] extra = new byte[12 + 16 * 24 * 4 + 7]; BitConverter.GetBytes(16).CopyTo(extra, 0); BitConverter.GetBytes(24).CopyTo(extra, 4); BitConverter.GetBytes(1).CopyTo(extra, 8);
        Throws<UnsupportedFrameException>(() => Frame.FromRaw(extra), "Trailing bytes that fit no header size are rejected");

        // A real capture survives a trip through the raw format
        var rgba = new byte[real.Width * real.Height * 4];
        for (int i = 0; i < rgba.Length; i += 4) { rgba[i] = real.Bgra[i + 2]; rgba[i + 1] = real.Bgra[i + 1]; rgba[i + 2] = real.Bgra[i]; rgba[i + 3] = 255; }
        var rawReal = new byte[12 + rgba.Length];
        BitConverter.GetBytes(real.Width).CopyTo(rawReal, 0); BitConverter.GetBytes(real.Height).CopyTo(rawReal, 4); BitConverter.GetBytes(1).CopyTo(rawReal, 8);
        rgba.CopyTo(rawReal, 12);
        var watch = Stopwatch.StartNew();
        Frame viaRaw = Frame.FromRaw(rawReal);
        long ms = watch.ElapsedMilliseconds;
        Check(viaRaw.Bgra.SequenceEqual(real.Bgra), "A 1080x1920 capture round-trips through the raw screencap format (" + ms + " ms to parse)");
    }

    // ------------------------------------------------------------------------------------------ pixels, templates

    [TestGroup("Px and template matching")]

    static void PixelTests()
    {
        Check(Px.BrightBlue(30, 120, 220) && !Px.BrightBlue(30, 120, 160) && !Px.BrightBlue(200, 120, 220), "BrightBlue thresholds");
        Check(Px.StrongRed(220, 30, 30) && !Px.StrongRed(220, 90, 30), "StrongRed thresholds");
        Check(Px.BrightGreen(40, 200, 40) && !Px.BrightGreen(120, 200, 40), "BrightGreen thresholds");
        Check(Px.NearBlack(10, 10, 20) && !Px.NearBlack(40, 10, 20), "NearBlack thresholds");
        Check(Px.BrightWhite(240, 240, 240) && !Px.BrightWhite(240, 240, 200), "BrightWhite thresholds");
        Check(Px.PinkGem(230, 60, 120), "PinkGem accepts a pink pixel");
        Check(!Px.PinkGem(220, 30, 30) && !Px.PinkGem(40, 200, 40) && !Px.PinkGem(30, 120, 220) && !Px.PinkGem(255, 255, 255) && !Px.PinkGem(0, 0, 0), "PinkGem rejects red, green, blue, white and black");
        Check(Px.PetRevealBackground(14, 17, 27) && !Px.PetRevealBackground(30, 17, 27), "Pet reveal background colour");

        Frame opponents = Capture("51-choose-opponent.png");
        Check(Px.Fraction(opponents, new Rect(670, 700, 200, 60), Px.BrightBlue) > 0.3, "The Challenge button on Choose an Opponent is bright blue");
        Check(Px.Count(opponents, new Rect(480, 1600, 120, 120), Px.StrongRed) > 1500, "The close X on Choose an Opponent is strong red");
        Frame pets = Capture("21-pets.png");
        Check(Px.Count(pets, new Rect(725, 1455, 40, 36), Px.PinkGem) > 30, "The 200-gem Slot +1 button shows pink gem pixels");
        Check(Px.Count(pets, new Rect(850, 40, 70, 70), Px.PinkGem) > 100, "The gem balance icon at the top shows pink gem pixels");
        Check(Px.Count(Capture("12-self-stats-scrolled2.png"), new Rect(300, 1190, 500, 200), Px.PinkGem) == 0, "The stat list has no pink gem pixels");
        Frame reveal = Frame.FromPng(Path.Combine(project, "research", "old-fm-fixtures", "pet-reveal-purple.png")).Normalise();
        Check(Px.Fraction(reveal, reveal.Bounds, Px.PetRevealBackground) > 0.8, "The pet reveal fixture is mostly the near-black reveal background");
        Check(Px.Count(opponents, new Rect(-50, -50, 40, 40), Px.NearBlack) == 0 && Px.Fraction(opponents, new Rect(5000, 5000, 5, 5), Px.NearBlack) == 0, "Counting outside the frame is safe");

        // Template matching: the red back arrow appears at the same place on two different screens.
        GreyImage tech = Capture("30-tech-root.png").ToGrey();
        GreyImage petsGrey = pets.ToGrey();
        var arrow = Capture("30-tech-root.png").Crop(new Rect(42, 1504, 56, 44)).ToGrey();   // inside the red back button, clear of the page behind it
        TemplateMatch exact = TemplateMatcher.Find(tech, arrow, new Rect(0, 1400, 300, 250));
        Check(exact.Valid && exact.X == 42 && exact.Y == 1504 && exact.Score > 0.999, "A template is found exactly where it was cut from");
        TemplateMatch other = TemplateMatcher.Find(petsGrey, arrow, new Rect(0, 1400, 300, 250));
        Check(other.Valid && Math.Abs(other.X - 42) <= 2 && Math.Abs(other.Y - 1504) <= 2 && other.Score > 0.9, "The back arrow is found on a different screen (score " + other.Score.ToString("F3") + ")");
        TemplateMatch coarse = TemplateMatcher.Find(petsGrey, arrow, new Rect(0, 1400, 300, 250), 4);
        Check(coarse.Valid && coarse.X == other.X && coarse.Y == other.Y, "A coarse-to-fine search (step 4) finds the same position");
        TemplateMatch elsewhere = TemplateMatcher.Find(petsGrey, arrow, new Rect(300, 100, 600, 400));
        Check(elsewhere.Valid && elsewhere.Score < 0.6, "Searching where the template is not gives a low score (" + elsewhere.Score.ToString("F2") + ")");

        // NCC ignores brightness and contrast changes.
        var dimmed = new GreyImage(tech.Width, tech.Height);
        for (int i = 0; i < dimmed.Data.Length; i++) dimmed.Data[i] = (byte)(tech.Data[i] * 6 / 10 + 20);
        TemplateMatch dim = TemplateMatcher.Find(dimmed, arrow, new Rect(0, 1400, 300, 250));
        Check(dim.Valid && dim.X == 42 && dim.Y == 1504 && dim.Score > 0.99, "Matching survives a dimmed, lower-contrast screen");

        var flat = new GreyImage(20, 20, Enumerable.Repeat((byte)128, 400).ToArray());
        Check(!TemplateMatcher.Find(tech, flat, new Rect(0, 0, 400, 400)).Valid, "A flat template has no contrast and is rejected");
        Check(!TemplateMatcher.Find(tech, arrow, new Rect(0, 0, 40, 40)).Valid, "A template larger than the search window is rejected");
    }

    // ------------------------------------------------------------------------------------------ registration

    static readonly Rect TreeViewport = new Rect(150, 190, 780, 1390);

    static void ExpectShift(string from, string to, int predicted, int window, int expected)
    {
        Frame a = Frame.FromPng(Path.Combine(scroll, from + ".png")), b = Frame.FromPng(Path.Combine(scroll, to + ".png"));
        var watch = Stopwatch.StartNew();
        ShiftResult r = Registration.VerticalShift(a, b, TreeViewport, predicted, window);
        long ms = watch.ElapsedMilliseconds;
        Check(Math.Abs(r.Shift - expected) <= 4 && r.Confident,
            from + " -> " + to + ": shift " + r.Shift + " (expected " + expected + " +/- 4), error " + r.Error.ToString("F2") + ", margin " + r.Margin.ToString("F1") + ", " + ms + " ms");
    }

    [TestGroup("Registration")]

    static void RegistrationTests()
    {
        // Measured on the owner's PC: 400 px / 2000 ms drags move the content 473-496 px, 400 px / 600 ms drags 685-712 px.
        ExpectShift("s00", "s01", 485, 95, 473);
        ExpectShift("s01", "s02", 485, 95, 484);
        ExpectShift("s02", "s03", 485, 95, 482);
        ExpectShift("s03", "s04", 485, 95, 496);
        ExpectShift("s04", "s05", 700, 95, 688);
        ExpectShift("s05", "s06", 700, 95, 685);
        ExpectShift("s06", "s07", 700, 95, 712);

        // The same pairs in reverse order (scrolling back towards the top) measure the same distances with a negative sign.
        ExpectShift("s01", "s00", -485, 95, -473);
        ExpectShift("s02", "s01", -485, 95, -484);
        ExpectShift("s03", "s02", -485, 95, -482);
        ExpectShift("s04", "s03", -485, 95, -496);
        ExpectShift("s05", "s04", -700, 95, -688);
        ExpectShift("s06", "s05", -700, 95, -685);
        ExpectShift("s07", "s06", -700, 95, -712);
        // A prediction with the wrong sign is refused rather than accepted.
        Frame r01 = Frame.FromPng(Path.Combine(scroll, "s00.png")), r02 = Frame.FromPng(Path.Combine(scroll, "s01.png"));
        Check(!Registration.VerticalShift(r02, r01, TreeViewport, 485, 95).Confident, "A forward prediction for a backward scroll is reported as not confident");

        // The s02 -> s03 pair is the aliasing case: node rows repeat every ~206 px. The window keeps the search on the right row.
        Frame s02 = Frame.FromPng(Path.Combine(scroll, "s02.png")), s03 = Frame.FromPng(Path.Combine(scroll, "s03.png"));
        ShiftResult tie = Registration.VerticalShift(s02, s03, TreeViewport, 485, 95);
        Check(tie.Shift >= 478 && tie.Shift <= 486 && tie.Confident && tie.Margin > 8, "s02 -> s03 resolves to the right row inside the +/-95 window (margin " + tie.Margin.ToString("F1") + ")");
        double right = Registration.ErrorAt(s02, s03, TreeViewport, tie.Shift);
        double rowUp = Registration.ErrorAt(s02, s03, TreeViewport, tie.Shift - 206), rowDown = Registration.ErrorAt(s02, s03, TreeViewport, tie.Shift + 206);
        Check(right < 4 && rowUp > right + 8 && rowDown > right + 8, "One node row off (" + rowUp.ToString("F1") + " / " + rowDown.ToString("F1") + ") fits far worse than the true shift (" + right.ToString("F1") + ")");
        ShiftResult wide = Registration.VerticalShift(s02, s03, TreeViewport, 485, 700);
        Check(wide.Shift == tie.Shift, "Even an unconstrained +/-700 search lands on the same shift for s02 -> s03");

        // A wrong prediction must be refused, not accepted: aligned one row off the match is poor and not confident.
        ShiftResult wrongRow = Registration.VerticalShift(s02, s03, TreeViewport, 688, 60);
        Check(!wrongRow.Confident && wrongRow.Error > Registration.MaxConfidentError, "A window that excludes the true shift (aliased row) is reported as not confident");
        ShiftResult wrongSpeed = Registration.VerticalShift(Frame.FromPng(Path.Combine(scroll, "s03.png")), Frame.FromPng(Path.Combine(scroll, "s04.png")), TreeViewport, 690, 95);
        Check(!wrongSpeed.Confident, "Predicting the fast-drag shift for a slow-drag pair is reported as not confident");

        // Anchoring at the top: identical frames measure zero.
        ShiftResult still = Registration.VerticalShift(s02, s02, TreeViewport, 0, 8);
        Check(still.Shift == 0 && still.Error < 0.01 && still.Confident, "Identical frames measure a shift of 0 (the 'at the top' test)");
        Frame nearly = Frame.FromPng(Path.Combine(scroll, "s02.png"));
        nearly.Fill(new Rect(0, 0, 1080, 190), 0, 0, 0);   // the title bar changing outside the viewport must not matter
        Check(Registration.VerticalShift(s02, nearly, TreeViewport, 0, 8).Shift == 0, "Changes outside the viewport are ignored");

        // Synthetic content: sign convention and a texture-less guard.
        var tall = new Frame(1080, 3600);
        var rng = new Random(12345);
        for (int y = 0; y < tall.Height; y++)
        {
            byte shade = (byte)rng.Next(30, 230);
            for (int x = 0; x < tall.Width; x++) tall.SetPx(x, y, (byte)(shade ^ (x * 7 & 0x3F)), shade, (byte)(255 - shade));
        }
        Frame top = tall.Crop(new Rect(0, 0, 1080, 1920)), down137 = tall.Crop(new Rect(0, 137, 1080, 1920));
        ShiftResult forward = Registration.VerticalShift(top, down137, TreeViewport, 100, 95);
        Check(forward.Shift == 137 && forward.Confident, "Content that moved up by 137 px measures +137 (scrolled forward)");
        ShiftResult backward = Registration.VerticalShift(down137, top, TreeViewport, -100, 95);
        Check(backward.Shift == -137 && backward.Confident, "Content that moved down by 137 px measures -137 (scrolled back)");
        var blank = new Frame(1080, 1920);
        blank.Fill(blank.Bounds, 90, 90, 90);
        Check(!Registration.VerticalShift(blank, blank, TreeViewport, 100, 95).Confident, "A texture-less viewport is never confident");
        Throws<ArgumentException>(() => Registration.VerticalShift(new Frame(100, 100), new Frame(200, 200), new Rect(0, 0, 100, 100), 0, 5), "Frames of different sizes are refused");
    }

    // ------------------------------------------------------------------------------------------ OCR

    static OcrLine[] ReadLines(WindowsOcr ocr, string capture, Rect region, int upscale = 2, OcrPreprocess pre = OcrPreprocess.None)
    {
        return ocr.Read(Capture(capture), region, upscale, pre).OrderBy(l => l.Rect.Y).ToArray();
    }

    /// <summary>The recognised lines that parse as stat lines, as "Name=value" (invariant culture).</summary>
    static string[] StatLines(OcrLine[] lines)
    {
        var result = new System.Collections.Generic.List<string>();
        foreach (OcrLine line in lines)
        {
            string stat; double pct;
            if (Parse.TryStatLine(line.Text, out stat, out pct)) result.Add(stat + "=" + pct.ToString(CultureInfo.InvariantCulture));
        }
        return result.ToArray();
    }

    [TestGroup("OCR")]

    static void OcrTests()
    {
        // Pixel preparation does not need the OCR engine.
        var sample = new Frame(2, 1);
        sample.SetPx(0, 0, 255, 255, 255); sample.SetPx(1, 0, 10, 20, 30);
        Frame inverted = OcrImage.Preprocess(sample, OcrPreprocess.Invert);
        Check(inverted.Px(0, 0).r == 0 && inverted.Px(1, 0).b == 225, "Invert flips every channel");
        Frame ink = OcrImage.Preprocess(sample, OcrPreprocess.WhiteTextOnDark);
        Check(ink.Px(0, 0).r == 0 && ink.Px(1, 0).r == 255, "WhiteTextOnDark makes white text black and dark pixels white");
        Check(ReferenceEquals(OcrImage.Preprocess(sample, OcrPreprocess.None), sample), "No preprocessing returns the frame unchanged");
        Frame padded = OcrImage.Pad(sample, 3);
        Check(padded.Width == 8 && padded.Height == 7 && padded.Px(0, 0).r == 255 && padded.Px(7, 6).b == 30, "Pad repeats the edge pixels");

        WindowsOcr ocr; string problem;
        if (!WindowsOcr.TryCreate(out ocr, out problem))
        {
            Console.WriteLine("SKIP OCR tests: " + problem);
            Check(true, "OCR engine unavailable on this PC; OCR tests skipped (" + problem + ")");
            return;
        }

        // Own stats: the stat list parses to exact values.
        OcrLine[] list12 = ReadLines(ocr, "12-self-stats-scrolled2.png", new Rect(255, 1150, 650, 300));
        string[] parsed12 = StatLines(list12);
        string[] expected12 = { "Critical Damage=278", "Double Chance=54.6", "Damage=47.5", "Ranged Damage=28.5", "Attack Speed=137", "Health=57.3" };
        Check(parsed12.SequenceEqual(expected12), "12-self-stats-scrolled2: six stat lines parse to exact values [" + string.Join("; ", parsed12) + "]");
        Check(list12.Length > 0 && Math.Abs(list12[0].Rect.X - 260) <= 8 && Math.Abs(list12[0].Rect.Y - 1194) <= 8, "OCR line rectangles are in frame coordinates (first line at " + list12[0].Rect + ")");

        OcrLine[] list10 = ReadLines(ocr, "10-self-stats-top.png", new Rect(255, 1150, 650, 280));
        string[] parsed10 = StatLines(list10);
        Check(parsed10.Length >= 6 && parsed10[0] == "Critical Chance=40" && parsed10[1] == "Critical Damage=278", "10-self-stats-top: the first lines parse (Critical Chance +40%, Critical Damage +278%): " + parsed10.Length + " stats");

        // Own header: level, damage and health.
        OcrLine[] header = ReadLines(ocr, "10-self-stats-top.png", new Rect(600, 345, 300, 95));
        Check(header.Any(l => l.Text == "14.2m Total Damage") && header.Any(l => l.Text == "83.5m Total Health") && header.Any(l => l.Text.StartsWith("Lv. 19 Forge")),
            "10-self-stats-top header reads '14.2m Total Damage', '83.5m Total Health', 'Lv. 19 Forge' [" + string.Join(" | ", header.Select(l => l.Text)) + "]");
        double damage = 0, health = 0;
        OcrLine dl = header.FirstOrDefault(l => l.Text.EndsWith("Total Damage")), hl = header.FirstOrDefault(l => l.Text.EndsWith("Total Health"));
        Check(dl != null && hl != null && Parse.TryAmount(dl.Text.Split(' ')[0], out damage) && Parse.TryAmount(hl.Text.Split(' ')[0], out health) && damage == 14200000 && health == 83500000, "Total Damage and Total Health parse to 14,200,000 and 83,500,000");

        // Egg timers on the Pets screen (white text with a dark outline on a dark panel).
        OcrLine[] eggs = ReadLines(ocr, "21-pets.png", new Rect(285, 1490, 450, 60));
        TimeSpan t1 = TimeSpan.Zero, t2 = TimeSpan.Zero;
        Check(eggs.Length == 2 && Parse.TryDuration(eggs[0].Text, out t1) && Parse.TryDuration(eggs[1].Text, out t2) && t1 == D(0, 0, 39, 9) && t2 == D(0, 0, 39, 9), "21-pets: both egg timers read '39m 9s' [" + string.Join(" | ", eggs.Select(l => l.Text)) + "]");
        Check(eggs.Length == 2 && eggs[0].Rect.CenterX < 480 && eggs[1].Rect.CenterX > 480, "The left and right egg timers are told apart by their rectangles");
        OcrLine[] eggsInk = ReadLines(ocr, "21-pets.png", new Rect(285, 1490, 450, 60), 2, OcrPreprocess.WhiteTextOnDark);
        Check(eggsInk.Length == 2 && eggsInk.All(l => l.Text == "39m 9s"), "The white-text preprocessing also reads both egg timers");

        // Research root card: "50.9% (1d 17h)" is the Forge tree's running research.
        TimeSpan forge;
        OcrLine[] card3 = ReadLines(ocr, "30-tech-root.png", new Rect(160, 490, 350, 50), 3);
        OcrLine[] card2 = ReadLines(ocr, "30-tech-root.png", new Rect(160, 490, 350, 50), 2);
        Check(card3.Length == 1 && Parse.TryDuration(card3[0].Text, out forge) && forge == D(1, 17, 0, 0), "30-tech-root: the Forge card reads 1d 17h at 3x ['" + (card3.Length > 0 ? card3[0].Text : "") + "']");
        Check(card2.Length == 1 && Parse.TryDuration(card2[0].Text, out forge) && forge == D(1, 17, 0, 0), "30-tech-root: the Forge card also parses at 2x ['" + (card2.Length > 0 ? card2[0].Text : "") + "']");
        OcrLine[] power = ReadLines(ocr, "30-tech-root.png", new Rect(600, 490, 300, 50), 2);
        Check(power.Length == 1 && !Parse.TryDuration(power[0].Text, out forge), "30-tech-root: the Power card has no timer ['" + (power.Length > 0 ? power[0].Text : "") + "']");

        // Choose an Opponent: names, in row order.
        string[] names = { "SwiftLynx61909", "BrixT", "Kelda", "bayrel", "quillmarshes" };
        int[] centres = { 712, 900, 1090, 1278, 1467 };
        for (int i = 0; i < names.Length; i++)
        {
            OcrLine[] row = ReadLines(ocr, "51-choose-opponent.png", new Rect(295, centres[i] - 45, 340, 90));
            Check(row.Length > 0 && string.Equals(row[0].Text, names[i], StringComparison.OrdinalIgnoreCase), "51-choose-opponent row " + (i + 1) + " name reads '" + names[i] + "' ['" + (row.Length > 0 ? row[0].Text : "") + "']");
        }

        // Tickets "4/5": plain OCR reads the slash as a digit; the white-text mode gets it right. Parse refuses the bad read.
        int a, b;
        OcrLine[] plain = ReadLines(ocr, "51-choose-opponent.png", new Rect(520, 492, 100, 48));
        OcrLine[] tickets = ReadLines(ocr, "51-choose-opponent.png", new Rect(520, 492, 100, 48), 2, OcrPreprocess.WhiteTextOnDark);
        Check(plain.Length == 1 && !Parse.TryFraction(plain[0].Text, out a, out b), "Plain OCR misreads the tickets slash ('" + (plain.Length > 0 ? plain[0].Text : "") + "') and TryFraction refuses it");
        Check(tickets.Length == 1 && Parse.TryFraction(tickets[0].Text, out a, out b) && a == 4 && b == 5, "White-text OCR reads the tickets as 4/5 ['" + (tickets.Length > 0 ? tickets[0].Text : "") + "']");

        // Speed (informational) and bounds.
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 5; i++) ocr.Read(Capture("21-pets.png"), new Rect(285, 1490, 450, 60), 2);
        long perCall = watch.ElapsedMilliseconds / 5;
        Check(perCall < 400, "OCR of a small crop takes about " + perCall + " ms");
        Throws<ArgumentOutOfRangeException>(() => ocr.Read(Capture("21-pets.png"), new Rect(5000, 5000, 10, 10)), "OCR of a region outside the frame throws");
    }
}
