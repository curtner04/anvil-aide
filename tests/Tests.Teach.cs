using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Teach;
using AnvilAide.Vision;

// Teach (0.6.0): routines and screens taught by showing (AGENTS.md, the third exception and the Shop carve-out). Everything here is offline: synthetic
// frames (seeded 24 px blocks with green at least red, so nothing is pink or red), a text recogniser that answers only for configured points, and
// FakeDevice. Gem-risk and Shop refusals are tested with these fixtures only, never with a live purchase.
public static partial class Tests
{
    /// <summary>A busy synthetic game frame (1080x1920) that no known screen matches; different seeds give unrelated frames.</summary>
    static Frame TeachFrame(int seed)
    {
        var f = new Frame(Frame.RefWidth, Frame.RefHeight);
        var rnd = new Random(seed);
        for (int y = 0; y < Frame.RefHeight; y += 24)
            for (int x = 0; x < Frame.RefWidth; x += 24)
            {
                int g = rnd.Next(40, 200);
                f.Fill(new Rect(x, y, 24, 24), (byte)rnd.Next(20, g + 1), (byte)g, (byte)rnd.Next(20, g + 1));
            }
        return f;
    }

    static Frame TeachCopy(Frame f, int dx = 0, int dy = 0)
    {
        var c = new Frame(f.Width, f.Height);
        for (int y = 0; y < f.Height; y++)
            for (int x = 0; x < f.Width; x++)
            {
                int sx = Math.Min(f.Width - 1, Math.Max(0, x - dx)), sy = Math.Min(f.Height - 1, Math.Max(0, y - dy));
                var p = f.Px(sx, sy);
                c.SetPx(x, y, p.r, p.g, p.b);
            }
        return c;
    }

    /// <summary>Answers a read only when the region holds one of the configured points (a word printed there); the inverted pass reads nothing.</summary>
    sealed class PointOcr : IOcr
    {
        public readonly List<Tuple<int, int, string>> Words = new List<Tuple<int, int, string>>();
        public PointOcr Say(int x, int y, string text) { Words.Add(Tuple.Create(x, y, text)); return this; }
        public OcrLine[] Read(Frame f, Rect r, int upscale = 2) { return Read(f, r, upscale, OcrPreprocess.None); }
        public OcrLine[] Read(Frame f, Rect r, int upscale, OcrPreprocess preprocess)
        {
            if (preprocess != OcrPreprocess.None) return new OcrLine[0];
            return Words.Where(w => r.Contains(w.Item1, w.Item2)).Select(w => new OcrLine(w.Item3, new Rect(w.Item1 - 30, w.Item2 - 12, 60, 24), new OcrWord[0])).ToArray();
        }
    }

    static TeachStore NewTeachStore() { return new TeachStore(Path.Combine(scratch, "taught-" + Guid.NewGuid().ToString("N").Substring(0, 6))); }

    static SafeInput TeachInput(FakeDevice device, IOcr ocr, TestClock clock = null, bool dryRun = false)
    {
        clock = clock ?? new TestClock();
        var c = clock;
        return new SafeInput(device, ocr, c, ms => { c.Now = c.Now.AddMilliseconds(ms); })
        {
            DryRun = dryRun,
            DiagnosticsFolder = Path.Combine(scratch, "diagnostics-teach-" + Guid.NewGuid().ToString("N").Substring(0, 6)),
        };
    }

    /// <summary>A recording of a tap at 540,900, a long press and a slow swipe on <paramref name="f"/>, saved in the store, drafted and returned.</summary>
    static TaughtRoutine TeachDraft(TeachStore store, Frame f, IOcr ocr, string slug = "tokens")
    {
        store.SaveFrame(slug, "001.png", f);
        store.SaveFrame(slug, "001-earlier.png", f);
        var rec = new TeachRecording { Name = "Tokens " + slug, Slug = slug, Started = TeachStore.Now(DateTime.UtcNow) };
        rec.Touches.Add(new RecordedTouch { Kind = "tap", X = 540, Y = 900, Ms = 80, GapMs = 1500, Frame = "001.png", Earlier = "001-earlier.png" });
        rec.Touches.Add(new RecordedTouch { Kind = "hold", X = 300, Y = 600, Ms = 1500, GapMs = 800, Frame = "001.png", Earlier = "001-earlier.png" });
        rec.Touches.Add(new RecordedTouch { Kind = "swipe", X = 540, Y = 1300, X2 = 540, Y2 = 800, Ms = 700, GapMs = 900, Frame = "001.png", Earlier = "001-earlier.png" });
        store.SaveRecording(rec);
        TaughtRoutine r = new Drafter(store, ocr, new TestClock()).Draft(rec);
        store.Save(r);
        return r;
    }

    [TestGroup("Teach")]
    static void TeachWordsTests()
    {
        Check(TeachWords.Refusal("Buy now") != null, "Buy refuses");
        Check(TeachWords.Refusal("SKIP") != null, "Skip refuses");
        Check(TeachWords.Refusal("Yes") != null && TeachWords.Refusal("Confirm") != null, "Yes and Confirm refuse");
        Check(TeachWords.Refusal("Speed up") != null && TeachWords.Refusal("Slot +1") != null && TeachWords.Refusal("Cancel") != null, "Speed up, Slot +1 and Cancel refuse");
        Check(TeachWords.Refusal("upgrode") != null, "one wrong letter in a long word still refuses");
        Check(TeachWords.Refusal("Free") == null && TeachWords.Refusal("Close") == null && TeachWords.Refusal("Okay") == null, "Free, Close and Okay are clean");
        Check(TeachWords.Refusal("4.99") != null && TeachWords.Refusal("$5") != null, "a price or a currency sign refuses");
        Check(TeachWords.Refusal("200 gems") != null && TeachWords.Refusal("30 tokens") != null && TeachWords.Refusal("Event tokens") == null, "a number next to a currency refuses; the word alone does not");
        Check(TeachWords.Refusal("Shop") != null && TeachWords.Refusal("Shop", "shop") == null && TeachWords.Refusal("Shop buy", "shop") != null, "only the named word is let through");
        Check(TeachWords.HasPrice("1,99") && TeachWords.HasPrice("€") && !TeachWords.HasPrice("Free x30"), "HasPrice");
        Check(TeachWords.SaysFree("FREE") && TeachWords.SaysFree("Collect") && !TeachWords.SaysFree("Claim") && !TeachWords.SaysFree("Open"), "SaysFree (only the approved words Free and Collect)");
        Check(TeachWords.SpendRefusal("Free 30 tokens") == null && TeachWords.SpendRefusal("200 gems") != null && TeachWords.SpendRefusal("Buy") != null, "SpendRefusal");
        Throws<OcrUnavailableException>(() => TeachWords.Read(null, TeachFrame(1), new Rect(0, 0, 100, 100)), "reading without text recognition throws");
    }

    [TestGroup("Teach")]
    static void TeachPicturesTests()
    {
        Frame f = TeachFrame(1), other = TeachFrame(2);
        TaughtPicture p = Pictures.Cut(f, Pictures.ButtonRect(540, 900), Pictures.ButtonSlack);
        Check(!p.IsColour, "a busy patch is a grey picture");
        PictureMatch m = Pictures.Match(f, p);
        Check(m.Found && m.Dx == 0 && m.Dy == 0, "the picture matches its own frame: " + m.Why);
        PictureMatch shifted = Pictures.Match(TeachCopy(f, 10, 6), p);
        Check(shifted.Found && shifted.Dx == 10 && shifted.Dy == 6, "a shifted frame matches with the shift: " + shifted.Found + " " + shifted.Dx + "," + shifted.Dy);
        Check(!Pictures.Match(other, p).Found, "another frame does not match");
        Check(!Pictures.Match(new Frame(540, 960), p).Found, "a frame of the wrong size does not match");

        List<Rect> anchors = Pictures.PickAnchors(f, f, new List<int[]> { new[] { 540, 900 } });
        Check(anchors.Count == 3, "three steady anchors are picked (" + anchors.Count + ")");
        Check(anchors.All(a => Math.Abs(a.X + a.Width / 2 - 540) + Math.Abs(a.Y + a.Height / 2 - 900) > 180 || Math.Sqrt(Math.Pow(a.X + a.Width / 2 - 540, 2) + Math.Pow(a.Y + a.Height / 2 - 900, 2)) >= 180), "no anchor next to the tap");
        Check(Pictures.PickAnchors(f, other, new List<int[]>()).Count == 0, "nothing is steady when the earlier frame is unrelated");
        var flat = new Frame(Frame.RefWidth, Frame.RefHeight);
        flat.Fill(flat.Bounds, 30, 60, 30);
        Check(Pictures.PickAnchors(flat, null, new List<int[]>()).Count == 0, "a flat frame has no anchors");
        TaughtPicture colour = Pictures.Cut(flat, Pictures.ButtonRect(540, 900), Pictures.ButtonSlack);
        Check(colour.IsColour && Pictures.Match(flat, colour).Found, "a flat patch is a colour picture that matches");
        var red = new Frame(Frame.RefWidth, Frame.RefHeight);
        red.Fill(red.Bounds, 200, 30, 30);
        Check(!Pictures.Match(red, colour).Found, "a different colour does not match");
        string all = Pictures.MatchAll(other, anchors.Select(a => Pictures.Cut(f, a, Pictures.AnchorSlack)).ToList());
        Check(all != null && all.StartsWith("taught picture 1 of 3"), "MatchAll names the first picture that is missing: " + all);
        Check(Pictures.MatchAll(f, new List<TaughtPicture>()) != null, "no pictures never match");
    }

    [TestGroup("Teach")]
    static void TeachClassifierSeesUnknown()
    {
        var ocr = new PointOcr();
        var c = new ScreenClassifier(ocr).Classify(TeachFrame(1));
        Check(c.Id == ScreenId.Unknown && c.Taught == null, "the synthetic frame is Unknown (" + c.Id + ": " + c.Why + ")");
    }

    [TestGroup("Teach")]
    static void TeachDrafterAndRehearsal()
    {
        TeachStore store = NewTeachStore();
        Frame f = TeachFrame(1);
        var ocr = new PointOcr();
        TaughtRoutine r = TeachDraft(store, f, ocr);
        Equal(2, r.Steps.Count, "the tap and the swipe are drafted (" + string.Join("; ", r.Removed) + ")");
        Equal(1, r.Removed.Count, "the long press is left out");
        Check(r.Removed.Count == 1 && r.Removed[0].Contains("long presses are never taught"), "and says why: " + string.Join("; ", r.Removed));
        Check(r.Status == TaughtRoutine.Draft && !r.Approved, "a new draft is not approved");
        if (r.Steps.Count < 2) return;
        TaughtStep tap = r.Steps[0], swipe = r.Steps[1];
        Check(tap.Kind == "tap" && tap.Screen == "Unknown" && tap.Verify != null && tap.Anchors.Count >= 2 && tap.Carve == "", "the tap has its picture and the screen's anchors");
        Check(swipe.Kind == "swipe" && swipe.Ms == 700 && swipe.Y2 == 800 && swipe.Anchors.Count >= 2, "the swipe keeps its path and pace");
        Check(r.Steps.All(s => s.GapMs > 0), "The owner's pauses are kept");

        Check(RoutineCheck.Approve(r, DateTime.UtcNow) != null && !r.Approved, "a draft cannot be approved");
        Check(RoutineCheck.Rehearse(r, store, ocr, DateTime.UtcNow) == null && r.Status == TaughtRoutine.Rehearsed, "the rehearsal passes: " + r.LastResult);
        Check(RoutineCheck.Approve(r, DateTime.UtcNow) == null && r.Approved, "a rehearsed routine can be approved");
        r.Changed();
        Check(!r.Approved && r.Status == TaughtRoutine.Draft, "any edit un-approves it");
        r.Steps.ForEach(s => s.Enabled = false);
        Check(RoutineCheck.Rehearse(r, store, ocr, DateTime.UtcNow) != null && r.Status == TaughtRoutine.Draft, "a routine with every step off does not pass");
        r.Steps.ForEach(s => s.Enabled = true);

        store.Save(r);
        TaughtRoutine back = store.Load(r.Slug);
        Check(back != null && back.Steps.Count == 2 && back.Steps[0].Verify != null && back.Steps[0].Verify.Grey == tap.Verify.Grey, "the routine round-trips through its file");

        // The rehearsal is a dry run on the recorded frame: a recording whose frame now has a pink gem by the button does not pass.
        Frame gem = TeachCopy(f);
        gem.Fill(new Rect(590, 896, 8, 8), 200, 60, 120);
        store.SaveFrame(r.Slug, "001.png", gem);
        Check(RoutineCheck.Rehearse(r, store, ocr, DateTime.UtcNow) != null, "a pink gem next to the button fails the rehearsal: " + r.LastResult);
    }

    [TestGroup("Teach")]
    static void TeachDrafterRefusesRiskyTouches()
    {
        TeachStore store = NewTeachStore();
        Frame f = TeachFrame(3);
        var ocr = new PointOcr().Say(540, 900, "Buy");
        TaughtRoutine r = TeachDraft(store, f, ocr, "risky");
        Check(r.Steps.All(s => s.Kind != "tap"), "a tap on Buy is never drafted (" + string.Join("; ", r.Removed) + ")");
        Check(r.Removed.Any(x => x.Contains("buy")), "and the reason names the word");

        TeachStore flatStore = NewTeachStore();
        var flat = new Frame(Frame.RefWidth, Frame.RefHeight);
        flat.Fill(flat.Bounds, 30, 60, 30);
        TaughtRoutine none = TeachDraft(flatStore, flat, new PointOcr(), "flat");
        Check(none.Steps.Count == 0 && none.Removed.Count == 3 && none.Removed.Any(x => x.Contains("fewer than two steady pictures")), "an unknown screen with nothing to recognise it by is never drafted");
    }

    [TestGroup("Teach")]
    static void TeachSafeInputLive()
    {
        TeachStore store = NewTeachStore();
        Frame f = TeachFrame(1);
        var ocr = new PointOcr();
        TaughtRoutine r = TeachDraft(store, f, ocr);
        if (r.Steps.Count < 2) { Check(false, "the draft has its two steps"); return; }
        TaughtStep tap = r.Steps[0], swipe = r.Steps[1];

        var dev = new FakeDevice(f);
        InputResult ok = TeachInput(dev, ocr).RunTaught(tap, "test");
        Check(ok.Ok && ok.Sent && dev.Inputs.SequenceEqual(new[] { "tap 540 900" }), "a taught tap on its own screen is sent: " + ok.Reason + " " + string.Join(",", dev.Inputs));

        var shiftedDev = new FakeDevice(TeachCopy(f, 8, -6));
        InputResult moved = TeachInput(shiftedDev, ocr).RunTaught(tap, "test");
        Check(moved.Ok && shiftedDev.Inputs.SequenceEqual(new[] { "tap 548 894" }), "a slightly moved button is tapped where it is now: " + moved.Reason + " " + string.Join(",", shiftedDev.Inputs));

        var swipeDev = new FakeDevice(f);
        InputResult swiped = TeachInput(swipeDev, ocr).RunTaught(swipe, "test");
        Check(swiped.Ok && swipeDev.Inputs.Count == 1 && swipeDev.Inputs[0].StartsWith("swipe 540 1300 540 800"), "a taught swipe is sent: " + swiped.Reason + " " + string.Join(",", swipeDev.Inputs));

        var dry = new FakeDevice(f);
        InputResult dryRun = TeachInput(dry, ocr, dryRun: true).RunTaught(tap, "test");
        Check(dryRun.Ok && !dryRun.Sent && dry.Inputs.Count == 0, "a dry run sends nothing");

        Func<FakeDevice, IOcr, TaughtStep, InputResult> refused = (d, o, s) => TeachInput(d, o).RunTaught(s, "test");

        var wordsDev = new FakeDevice(f);
        InputResult words = refused(wordsDev, new PointOcr().Say(560, 930, "Speed up"), tap);
        Check(!words.Ok && words.Refusal == Refusal.VerifierFailed && wordsDev.Inputs.Count == 0, "risky words near the tap refuse it: " + words.Reason);
        var priceDev = new FakeDevice(f);
        InputResult price = refused(priceDev, new PointOcr().Say(540, 950, "4.99"), tap);
        Check(!price.Ok && priceDev.Inputs.Count == 0, "a price near the tap refuses it: " + price.Reason);

        Frame gem = TeachCopy(f);
        gem.Fill(new Rect(590, 896, 8, 8), 200, 60, 120);
        var gemDev = new FakeDevice(gem);
        InputResult g = refused(gemDev, ocr, tap);
        Check(!g.Ok && g.Refusal == Refusal.GemRisk && gemDev.Inputs.Count == 0, "a pink gem mark next to the button refuses it: " + g.Refusal + " " + g.Reason);
        Frame gemStart = TeachCopy(f);
        gemStart.Fill(new Rect(540 + 28, 1300, 8, 8), 200, 60, 120);
        var gemSwipe = new FakeDevice(gemStart);
        InputResult gs = refused(gemSwipe, ocr, swipe);
        Check(!gs.Ok && gs.Refusal == Refusal.GemRisk && gemSwipe.Inputs.Count == 0, "a pink gem mark at the swipe's start refuses it: " + gs.Reason);

        var wrongDev = new FakeDevice(TeachFrame(2));
        InputResult wrong = refused(wrongDev, ocr, tap);
        Check(!wrong.Ok && wrong.Refusal == Refusal.WrongScreen && wrongDev.Inputs.Count == 0, "another screen refuses it: " + wrong.Reason);
        var wrongSwipe = new FakeDevice(TeachFrame(2));
        Check(!refused(wrongSwipe, ocr, swipe).Ok && wrongSwipe.Inputs.Count == 0, "and refuses the swipe");

        // The button itself changed (the screens' anchors still match): refused.
        Frame changed = TeachCopy(f);
        changed.Fill(Pictures.ButtonRect(540, 900), 20, 120, 20);
        var changedDev = new FakeDevice(changed);
        InputResult ch = refused(changedDev, ocr, tap);
        Check(!ch.Ok && changedDev.Inputs.Count == 0 && ch.Reason.Contains("not there"), "a changed button refuses it: " + ch.Reason);

        tap.Kind = "hold";
        var holdDev = new FakeDevice(f);
        InputResult hold = refused(holdDev, ocr, tap);
        Check(!hold.Ok && hold.Reason.Contains("long presses are never taught") && holdDev.Inputs.Count == 0, "a hold is never sent: " + hold.Reason);
        tap.Kind = "tap";
        TaughtPicture verify = tap.Verify;
        tap.Verify = null;
        Check(!refused(new FakeDevice(f), ocr, tap).Ok, "a tap without its picture is refused");
        tap.Verify = verify;

        var quick = new TaughtStep { Kind = "swipe", Screen = "Unknown", X = 540, Y = 1300, X2 = 540, Y2 = 800, Ms = 100, Anchors = swipe.Anchors };
        var quickDev = new FakeDevice(f);
        Check(!refused(quickDev, ocr, quick).Ok && quickDev.Inputs.Count == 0, "a flick is never taught");
        var off = new TaughtStep { Kind = "swipe", Screen = "Unknown", X = 540, Y = 1300, X2 = 540, Y2 = 2100, Ms = 800, Anchors = swipe.Anchors };
        Check(!refused(new FakeDevice(f), ocr, off).Ok, "a swipe off the screen is refused");

        // The navigation bar's Shop icon is a forbidden zone on every screen but the Shop: a taught tap there is refused unless it is the carve-out step.
        var shopIcon = new TaughtStep { Kind = "tap", Screen = "Unknown", X = 985, Y = 1817, Verify = Pictures.Cut(f, Pictures.ButtonRect(985, 1817), Pictures.ButtonSlack), Anchors = tap.Anchors };
        var iconDev = new FakeDevice(f);
        InputResult icon = refused(iconDev, ocr, shopIcon);
        Check(!icon.Ok && icon.Refusal == Refusal.ForbiddenZone && iconDev.Inputs.Count == 0, "the Shop icon is a forbidden zone for an ordinary step: " + icon.Reason);
    }

    [TestGroup("Teach")]
    static void TeachShopCarveOutStructure()
    {
        Frame f = TeachFrame(1);
        var ocr = new PointOcr().Say(540, 1500, "Free");
        TaughtPicture pic = Pictures.Cut(f, Pictures.ButtonRect(540, 900), Pictures.ButtonSlack);
        var cases = new List<Tuple<string, TaughtStep, string>>
        {
            Tuple.Create("a Shop tap that is not the token button", new TaughtStep { Kind = "tap", Screen = "Shop", X = 540, Y = 900, Verify = pic }, "only taught tap is the free event-token"),
            Tuple.Create("the token step off the Shop", new TaughtStep { Kind = "tap", Screen = "Unknown", Carve = SafeInput.CarveShopToken, X = 540, Y = 900, Verify = pic }, "belongs to the Shop"),
            Tuple.Create("the token step on Home", new TaughtStep { Kind = "tap", Screen = "Home", Carve = SafeInput.CarveShopToken, X = 540, Y = 900, Verify = pic }, "belongs to the Shop"),
            Tuple.Create("open-the-Shop away from the icon", new TaughtStep { Kind = "tap", Screen = "Home", Carve = SafeInput.CarveOpenShop, X = 540, Y = 900, Verify = pic }, "must be the Shop icon"),
            Tuple.Create("open-the-Shop inside the Shop", new TaughtStep { Kind = "tap", Screen = "Shop", Carve = SafeInput.CarveOpenShop, X = 985, Y = 1817, Verify = pic }, "only taught tap"),
            Tuple.Create("a Shop scroll as a tap", new TaughtStep { Kind = "tap", Screen = "Shop", Carve = SafeInput.CarveShopScroll, X = 540, Y = 900, Verify = pic }, "is a swipe"),
            Tuple.Create("a diagonal Shop scroll", new TaughtStep { Kind = "swipe", Screen = "Shop", Carve = SafeInput.CarveShopScroll, X = 300, Y = 1400, X2 = 700, Y2 = 1000, Ms = 800 }, "slow up or down scrolls"),
            Tuple.Create("a short Shop scroll", new TaughtStep { Kind = "swipe", Screen = "Shop", Carve = SafeInput.CarveShopScroll, X = 540, Y = 1200, X2 = 540, Y2 = 1100, Ms = 800 }, "slow up or down scrolls"),
            Tuple.Create("a quick Shop scroll", new TaughtStep { Kind = "swipe", Screen = "Shop", Carve = SafeInput.CarveShopScroll, X = 540, Y = 1400, X2 = 540, Y2 = 900, Ms = 300 }, "slow up or down scrolls"),
            Tuple.Create("a Shop swipe that is not the carve-out", new TaughtStep { Kind = "swipe", Screen = "Shop", X = 540, Y = 1400, X2 = 540, Y2 = 900, Ms = 800 }, "only taught swipe is a slow scroll"),
            Tuple.Create("a carve-out step as a swipe off the Shop", new TaughtStep { Kind = "swipe", Screen = "Home", Carve = SafeInput.CarveOpenShop, X = 540, Y = 1400, X2 = 540, Y2 = 900, Ms = 800 }, "is not a swipe"),
            Tuple.Create("a hold in the Shop", new TaughtStep { Kind = "hold", Screen = "Shop", Carve = SafeInput.CarveShopToken, X = 540, Y = 1500, Verify = pic }, "long presses"),
        };
        Target guarded = Catalog.All.FirstOrDefault(t => t.Guard != null);
        if (guarded != null)
            cases.Add(Tuple.Create("a catalog button that spends", new TaughtStep { Kind = "tap", Screen = "Home", Target = guarded.Name, X = 540, Y = 900 }, "never press buttons that spend"));
        cases.Add(Tuple.Create("a catalog button that no longer exists", new TaughtStep { Kind = "tap", Screen = "Home", Target = "No.Such.Button", X = 540, Y = 900 }, "has no button called"));
        foreach (var c in cases)
        {
            var dev = new FakeDevice(f);
            InputResult r = TeachInput(dev, ocr).RunTaught(c.Item2, "test");
            Check(!r.Ok && dev.Inputs.Count == 0 && (r.Reason ?? "").Contains(c.Item3), c.Item1 + " is refused: " + r.Refusal + " " + r.Reason);
        }
        Check(Catalog.Forbidden(ScreenId.Home).Any(z => z.Name == Catalog.ShopNav.Name) && !Catalog.Forbidden(ScreenId.Shop).Any(z => z.Name == Catalog.ShopNav.Name), "the Shop icon stays forbidden everywhere but the Shop");
    }

    [TestGroup("Teach")]
    static void TeachShopTokenButton()
    {
        Frame f = TeachFrame(1);
        Func<PointOcr, string> problem = o => SafeInput.ShopTokenProblem(o, f, 540, 1500);
        Check(problem(new PointOcr().Say(540, 1500, "Free")) == null, "Free passes");
        Check(problem(new PointOcr().Say(540, 1500, "COLLECT")) == null, "Collect passes");
        Check(problem(new PointOcr().Say(540, 1500, "Free").Say(540, 1440, "x30 tokens")) == null, "a token count near the button is fine");
        Check(problem(new PointOcr().Say(540, 1500, "Open")) != null, "a button that does not say Free refuses");
        Check(problem(new PointOcr()) != null, "a button with no words refuses");
        Check(problem(new PointOcr().Say(540, 1500, "Free 4.99")) != null, "a price on the button refuses");
        Check(problem(new PointOcr().Say(540, 1500, "Free").Say(540, 1570, "$")) != null, "a currency sign near the button refuses");
        Check(problem(new PointOcr().Say(540, 1500, "Free").Say(600, 1570, "200 gems")) != null, "gems near the button refuse");
        Check(problem(new PointOcr().Say(540, 1500, "Free").Say(480, 1430, "Buy")) != null, "a buy word near the button refuses");
        Check(SafeInput.ShopTokenProblem(null, f, 540, 1500) != null, "no text recognition refuses");
        Rect token = SafeInput.TokenButtonRect(1050, 1900);
        Check(token.X + token.Width <= Frame.RefWidth && token.Y + token.Height <= Frame.RefHeight, "the token label rectangle stays on the screen");
    }

    [TestGroup("Teach")]
    static void TeachShopTokenOnRealShop()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Console.WriteLine("  (skipped: no text recognition)"); return; }
        Frame shop = Capture("70-shop-top.png").Normalise();
        Check(new ScreenClassifier(ocr).Classify(shop).Id == ScreenId.Shop, "the fixture is the Shop");
        // Every priced pack and the gem balance must be refused as a token step, wherever it is tapped on the real Shop page.
        int sent = 0, tried = 0;
        for (int y = 300; y <= 1700; y += 140)
            for (int x = 140; x <= 940; x += 200)
            {
                var step = new TaughtStep { Kind = "tap", Screen = "Shop", Carve = SafeInput.CarveShopToken, X = x, Y = y, Verify = Pictures.Cut(shop, Pictures.ButtonRect(x, y), Pictures.ButtonSlack) };
                var dev = new FakeDevice(shop);
                InputResult r = TeachInput(dev, ocr).RunTaught(step, "test");
                tried++;
                if (r.Ok || dev.Inputs.Count > 0) { sent++; Console.WriteLine("  token step accepted at " + x + "," + y + " on the Shop fixture"); }
            }
        Equal(0, sent, "no point of the Shop page without a free token button is accepted (" + tried + " tried)");
    }

    [TestGroup("Teach")]
    static void TeachScreenAndClose()
    {
        TeachStore store = NewTeachStore();
        Frame popup = TeachFrame(5);
        string path = Path.Combine(scratch, "teach-popup-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".png");
        popup.SavePng(path);
        var ocr = new PointOcr().Say(540, 300, "Event!");
        var teacher = new ScreenTeacher(store, ocr, new TestClock());
        Check(!teacher.Teach(path, 540, 900, "  ").Ok, "a screen needs a name");
        Check(!teacher.Teach(path, 540, 2000, "Event").Ok, "the point must be on the screen");
        Check(!new ScreenTeacher(store, new PointOcr().Say(540, 300, "Event!").Say(560, 920, "Buy"), new TestClock()).Teach(path, 540, 900, "Event").Ok, "a point near Buy is never taught");
        Check(!new ScreenTeacher(store, new PointOcr().Say(200, 1500, "4.99"), new TestClock()).Teach(path, 540, 900, "Event").Ok, "a screen with a price is never taught");
        Check(!new ScreenTeacher(store, null, new TestClock()).Teach(path, 540, 900, "Event").Ok, "no text recognition, no teaching");
        Check(!teacher.Teach(path, 985, 1817, "Event").Ok, "the Shop icon is never a close button");
        string similar = Path.Combine(scratch, "teach-known-" + Guid.NewGuid().ToString("N").Substring(0, 6) + "-Home.png");
        popup.SavePng(similar);
        TeachScreenResult clash = teacher.Teach(path, 540, 900, "Event", new[] { similar });
        Check(!clash.Ok && clash.Problem.Contains("would also match"), "pictures that also match a known screen's sample are refused: " + clash.Problem);
        Frame gem = TeachCopy(popup);
        gem.Fill(new Rect(590, 896, 8, 8), 200, 60, 120);
        string gemPath = Path.Combine(scratch, "teach-gem-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".png");
        gem.SavePng(gemPath);
        Check(!teacher.Teach(gemPath, 540, 900, "Event").Ok, "a close button by a pink gem is never taught");
        Check(store.Screens().Count == 0, "nothing was saved by the refusals");

        TeachScreenResult res = teacher.Teach(path, 540, 900, "Event popup");
        Check(res.Ok, "the popup is taught: " + res.Problem);
        if (!res.Ok) return;
        Check(store.Screens().Count == 1 && store.Screens()[0].Slug == res.Screen.Slug, "and saved");
        Check(!teacher.Teach(path, 540, 900, "Again").Ok, "the same screen cannot be taught twice");

        var dev = new FakeDevice(popup);
        SafeInput input = TeachInput(dev, ocr);
        input.TaughtScreens = store.Screens();
        Frame seen;
        Classification c = input.Look(out seen);
        Check(c.Id == ScreenId.Unknown && c.Taught != null && c.Taught.Slug == res.Screen.Slug, "the classifier names the taught screen, still as Unknown: " + c.Why);
        InputResult closed = input.TapTaughtClose(c.Taught, "test");
        Check(closed.Ok && closed.Sent && dev.Inputs.SequenceEqual(new[] { "tap 540 900" }), "its close button is tapped: " + closed.Reason + " " + string.Join(",", dev.Inputs));

        var otherDev = new FakeDevice(TeachFrame(6));
        InputResult no = TeachInput(otherDev, ocr).TapTaughtClose(res.Screen, "test");
        Check(!no.Ok && otherDev.Inputs.Count == 0, "another screen is never tapped: " + no.Reason);
        Frame popupGem = TeachCopy(popup);
        popupGem.Fill(new Rect(590, 896, 8, 8), 200, 60, 120);
        var gemDev = new FakeDevice(popupGem);
        InputResult gemClose = TeachInput(gemDev, ocr).TapTaughtClose(res.Screen, "test");
        Check(!gemClose.Ok && gemDev.Inputs.Count == 0, "a pink gem by the close button refuses it: " + gemClose.Reason);
        var wordDev = new FakeDevice(popup);
        InputResult wordClose = TeachInput(wordDev, new PointOcr().Say(560, 920, "Confirm")).TapTaughtClose(res.Screen, "test");
        Check(!wordClose.Ok && wordDev.Inputs.Count == 0, "Confirm next to the close button refuses it: " + wordClose.Reason);

        // The navigator closes a taught popup once; if it is still there, it stops instead of tapping again.
        var navDev = new FakeDevice(popup);
        SafeInput navInput = TeachInput(navDev, ocr);
        navInput.TaughtScreens = store.Screens();
        NavResult nav = new Navigator(navInput).GoTo(ScreenId.Home, new NavOptions());
        Check(!nav.Arrived, "the walk does not reach Home");
        Equal(1, navDev.Inputs.Count(i => i == "tap 540 900"), "the taught close button is tapped once: " + string.Join(",", navDev.Inputs));
        Check(navDev.Inputs.All(i => !i.StartsWith("tap ") || i == "tap 540 900"), "and nothing else is tapped");

        Check(store.ForgetScreen(res.Screen.Slug) && store.Screens().Count == 0, "a taught screen can be forgotten");
    }

    [TestGroup("Teach")]
    static void TeachNeverOverridesKnownScreens()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Console.WriteLine("  (skipped: no text recognition)"); return; }
        Frame home = Capture("02-home.png").Normalise();
        var avoid = new List<int[]> { new[] { 540, 900 } };
        var t = new TaughtScreen
        {
            Name = "Home look-alike", Slug = "home-look-alike",
            Anchors = Pictures.PickAnchors(home, null, avoid).Select(r => Pictures.Cut(home, r, Pictures.AnchorSlack)).ToList(),
            Close = Pictures.Cut(home, Pictures.ButtonRect(540, 900), Pictures.ButtonSlack), CloseX = 540, CloseY = 900,
        };
        Check(t.Anchors.Count >= 2 && t.Mismatch(home) == null, "the taught pictures match the Home frame");
        Classification c = new ScreenClassifier(ocr) { Taught = new[] { t } }.Classify(home);
        Check(c.Id == ScreenId.Home && c.Taught == null, "Home stays Home: " + c.Id + " " + c.Why);
        var dev = new FakeDevice(home);
        SafeInput input = TeachInput(dev, ocr);
        input.TaughtScreens = new[] { t };
        InputResult r = input.TapTaughtClose(t, "test");
        Check(!r.Ok && dev.Inputs.Count == 0, "a taught close button is never tapped on a known screen: " + r.Reason);
    }

    [TestGroup("Teach")]
    static void TeachRecorderTests()
    {
        TeachStore store = NewTeachStore();
        var clock = new TestClock();
        string failure;
        Check(TeachRecorder.Start("  ", new ScriptedTouchSource(), () => null, store, clock, out failure, background: false) == null && failure != null, "a recording needs a name");
        Check(TeachRecorder.Start("Tokens", new ScriptedTouchSource { Problem = "no touch screen" }, () => null, store, clock, out failure, background: false) == null && failure == "no touch screen", "a touch screen that cannot be read stops it");
        Check(TeachRecorder.Start("Tokens", null, () => null, store, clock, out failure, background: false) == null, "no touch source, no recording");

        Frame a = TeachFrame(1), b = TeachCopy(a);
        int captures = 0;
        var touches = new ScriptedTouchSource();
        TeachRecorder rec = TeachRecorder.Start("Shop tokens", touches, () => { captures++; return captures == 1 ? a : b; }, store, clock, out failure, background: false);
        Check(rec != null, "the recording starts: " + failure);
        if (rec == null) return;
        DateTime t0 = clock.Now;
        rec.Tick();                                                  // frame a at t0
        clock.Now = t0.AddMilliseconds(1000); rec.Tick();            // frame b at t0 + 1 s
        touches.Add(new Touch { Kind = "tap", X = 540, Y = 900, DownUtc = t0.AddMilliseconds(1200), UpUtc = t0.AddMilliseconds(1280) });
        touches.Add(new Touch { Kind = "hold", X = 300, Y = 600, DownUtc = t0.AddMilliseconds(2000), UpUtc = t0.AddMilliseconds(3500) });
        clock.Now = t0.AddMilliseconds(1300); rec.Tick();            // the touches are drained with a frame from after the tap
        Equal(2, rec.TouchCount, "both touches are recorded");
        TeachRecording done = rec.Stop();
        Check(touches.Disposed, "the touch source is closed");
        Check(rec.Stop() == done, "stopping twice is safe");
        Check(done.Touches.Count == 2 && done.Touches[0].Frame == "001.png" && done.Touches[0].Earlier == "001-earlier.png", "the tap has the frame from before it and an earlier one");
        Check(done.Touches[0].GapMs == 1200 && done.Touches[1].GapMs == 720, "the pauses are measured from the last touch (" + done.Touches[0].GapMs + ", " + done.Touches[1].GapMs + ")");
        Check(store.LoadFrame(done.Slug, "001.png") != null && store.LoadRecording(done.Slug) != null && store.LoadRecording(done.Slug).Touches.Count == 2, "the frames and the recording are saved");
        TaughtRoutine r = new Drafter(store, new PointOcr(), clock).Draft(done);
        Check(r.Steps.Count == 1 && r.Removed.Count == 1, "the draft keeps the tap and leaves out the hold (" + string.Join("; ", r.Removed) + ")");
    }

    /// <summary>Feeds getevent lines one 10 ms apart; returns the finished touches.</summary>
    static List<Touch> FeedGetevent(GeteventParser parser, DateTime t0, params string[] lines)
    {
        var list = new List<Touch>();
        for (int i = 0; i < lines.Length; i++)
        {
            Touch t = parser.Feed(lines[i], t0.AddMilliseconds(10 * i));
            if (t != null) list.Add(t);
        }
        return list;
    }

    [TestGroup("Teach")]
    static void TeachGeteventTests()
    {
        // The owner's BlueStacks (aa.log, 2026-11-30): /dev/input/event4, 32767x32767 on 1920x1080, rotation 1. Raw 0x4400,0x4000 is (540, 900).
        TouchGeometry g = TouchGeometry.Parse(
            "add device 1: /dev/input/event4\n  name:     \"BlueStacks Virtual Touch\"\n  events:\n    ABS (0003): ABS_MT_POSITION_X     : value 0, min 0, max 32767, fuzz 0, flat 0, resolution 0\n" +
            "                ABS_MT_POSITION_Y     : value 0, min 0, max 32767, fuzz 0, flat 0, resolution 0\n",
            "Physical size: 1920x1080", "    SurfaceOrientation: 1");
        Check(g.Valid && g.Device == "/dev/input/event4" && g.MaxX == 32767 && g.Rotation == 1, "the touch geometry is read");
        int x, y;
        Check(g.ToReference(0x4400, 0x4000, out x, out y) && x == 540 && y == 900, "raw to reference (" + x + "," + y + ")");
        DateTime t0 = new DateTime(2026, 11, 30, 15, 23, 35, DateTimeKind.Utc);

        // getevent -lt with one device (what AdbTouchSource runs) prints no device before the events.
        List<Touch> b = FeedGetevent(new GeteventParser(g), t0,
            "[   51234.100000] EV_ABS       ABS_MT_TRACKING_ID   00000001",
            "[   51234.100000] EV_ABS       ABS_MT_POSITION_X    00004400",
            "[   51234.100000] EV_ABS       ABS_MT_POSITION_Y    00004000",
            "[   51234.100000] EV_KEY       BTN_TOUCH            DOWN",
            "[   51234.100000] EV_SYN       SYN_REPORT           00000000",
            "[   51234.180000] EV_ABS       ABS_MT_TRACKING_ID   ffffffff",
            "[   51234.180000] EV_KEY       BTN_TOUCH            UP",
            "[   51234.180000] EV_SYN       SYN_REPORT           00000000");
        Check(b.Count == 1 && b[0].Kind == "tap" && b[0].X == 540 && b[0].Y == 900, "a tap without a device name is read (" + string.Join("; ", b) + ")");

        // Every device (getevent -lt alone) prints the device: other devices are ignored, the touch screen is read.
        List<Touch> named = FeedGetevent(new GeteventParser(g), t0,
            "[   51234.100000] /dev/input/event2: EV_ABS       ABS_MT_TRACKING_ID   00000001",
            "[   51234.100000] /dev/input/event2: EV_SYN       SYN_REPORT           00000000",
            "[   51234.200000] /dev/input/event4: EV_ABS       ABS_MT_TRACKING_ID   00000002",
            "[   51234.200000] /dev/input/event4: EV_ABS       ABS_MT_POSITION_X    00004400",
            "[   51234.200000] /dev/input/event4: EV_ABS       ABS_MT_POSITION_Y    00004000",
            "[   51234.200000] /dev/input/event4: EV_SYN       SYN_REPORT           00000000",
            "[   51234.280000] /dev/input/event4: EV_ABS       ABS_MT_TRACKING_ID   ffffffff",
            "[   51234.280000] /dev/input/event4: EV_SYN       SYN_REPORT           00000000");
        Check(named.Count == 1 && named[0].X == 540 && named[0].Y == 900, "with device names only the touch screen counts (" + string.Join("; ", named) + ")");

        // Protocol A: each report resends the contact and ends it with SYN_MT_REPORT; an empty report is the lift. A drag is a swipe.
        List<Touch> a = FeedGetevent(new GeteventParser(g), t0,
            "[   51235.000000] EV_ABS       ABS_MT_POSITION_X    00004400",
            "[   51235.000000] EV_ABS       ABS_MT_POSITION_Y    00004000",
            "[   51235.000000] EV_SYN       SYN_MT_REPORT        00000000",
            "[   51235.000000] EV_SYN       SYN_REPORT           00000000",
            "[   51235.050000] EV_SYN       SYN_MT_REPORT        00000000",
            "[   51235.050000] EV_SYN       SYN_REPORT           00000000",
            "[   51235.100000] EV_SYN       SYN_REPORT           00000000",
            "[   51236.000000] EV_ABS       ABS_MT_POSITION_X    00004400",
            "[   51236.000000] EV_ABS       ABS_MT_POSITION_Y    00004000",
            "[   51236.000000] EV_SYN       SYN_MT_REPORT        00000000",
            "[   51236.000000] EV_SYN       SYN_REPORT           00000000",
            "[   51236.050000] EV_ABS       ABS_MT_POSITION_X    00002000",
            "[   51236.050000] EV_ABS       ABS_MT_POSITION_Y    00004000",
            "[   51236.050000] EV_SYN       SYN_MT_REPORT        00000000",
            "[   51236.050000] EV_SYN       SYN_REPORT           00000000",
            "[   51236.100000] EV_SYN       SYN_MT_REPORT        00000000",
            "[   51236.100000] EV_SYN       SYN_REPORT           00000000");
        Check(a.Count == 2 && a[0].Kind == "tap" && a[0].X == 540 && a[0].Y == 900 && a[1].Kind == "swipe" && a[1].X2 == 540 && a[1].Y2 == 1440,
            "protocol A taps and swipes are read (" + string.Join("; ", a) + ")");

        // A protocol B report that only changes the pressure is not a lift.
        List<Touch> still = FeedGetevent(new GeteventParser(g), t0,
            "[   51237.000000] EV_ABS       ABS_MT_TRACKING_ID   00000003",
            "[   51237.000000] EV_ABS       ABS_MT_POSITION_X    00004400",
            "[   51237.000000] EV_ABS       ABS_MT_POSITION_Y    00004000",
            "[   51237.000000] EV_SYN       SYN_REPORT           00000000",
            "[   51237.010000] EV_ABS       ABS_MT_PRESSURE      00000010",
            "[   51237.010000] EV_SYN       SYN_REPORT           00000000");
        Check(still.Count == 0, "a report without a position does not end a protocol B touch");
        Check(new GeteventParser(g).Feed("add device 1: /dev/input/event4", t0) == null && new GeteventParser(g).Feed("", t0) == null, "other lines are ignored");
    }

    [TestGroup("Teach")]
    static void TeachStoreTests()
    {
        TeachStore store = NewTeachStore();
        Check(TeachStore.Slugify("Shop tokens!", new string[0]) == "shop-tokens", "slug: " + TeachStore.Slugify("Shop tokens!", new string[0]));
        Check(TeachStore.Slugify("Shop tokens", new[] { "shop-tokens" }) != "shop-tokens", "slugs stay unique");
        Throws<ArgumentException>(() => store.Folder(".."), "a slug cannot leave the folder");
        Throws<ArgumentException>(() => store.Folder("screens"), "a routine cannot be called screens");
        store.Save(new TaughtRoutine { Name = "A", Slug = "a" });
        store.Save(new TaughtRoutine { Name = "B", Slug = "b" });
        store.SaveOrder(new[] { "b", "a" });
        Check(store.Routines().Select(x => x.Slug).SequenceEqual(new[] { "b", "a" }), "routines come in the order the owner dragged them: " + string.Join(",", store.Routines().Select(x => x.Slug)));
        store.Delete("b");
        Check(store.Routines().Select(x => x.Slug).SequenceEqual(new[] { "a" }), "a deleted routine is gone from the list");
    }

    static TaskContext TeachContext(SafeInput input, IOcr ocr, TestClock clock)
    {
        return new TaskContext
        {
            Input = input, Nav = new Navigator(input), Ocr = ocr, Clock = clock, Settings = new AutomationSettings(), Knowledge = new Knowledge(), History = new BattMemoryHistory(),
            Sleep = ms => { clock.Now = clock.Now.AddMilliseconds(ms); }, DataFolder = Path.Combine(scratch, "tasks-teach"),
        };
    }

    [TestGroup("Teach")]
    static void TeachTaskTests()
    {
        TeachStore store = NewTeachStore();
        Frame f = TeachFrame(1);
        var ocr = new PointOcr();
        TaughtRoutine draft = TeachDraft(store, f, ocr, "draft");
        TaughtRoutine approved = TeachDraft(store, f, ocr, "approved");
        Check(RoutineCheck.Rehearse(approved, store, ocr, DateTime.UtcNow) == null && RoutineCheck.Approve(approved, DateTime.UtcNow) == null, "the second routine is approved");
        store.Save(approved);

        var task = new TaughtTask { Store = store };
        Check(!task.IsEnabled(new AutomationSettings()), "nothing taught is due by itself");

        var clock = new TestClock();
        var dev = new FakeDevice(f);
        task.Enqueue(new[] { "draft" });
        Check(task.IsEnabled(new AutomationSettings()), "due once queued");
        TaskOutcome o = task.Run(TeachContext(TeachInput(dev, ocr, clock), ocr, clock));
        Check(o.Status == TaskStatus.NothingToDo && dev.Inputs.Count(i => i == "tap 540 900") == 0, "a draft never runs: " + o.Status + " " + o.Summary);

        clock = new TestClock();
        dev = new FakeDevice(f);
        task.Enqueue(new[] { "approved", "missing" });
        o = task.Run(TeachContext(TeachInput(dev, ocr, clock), ocr, clock));
        Check(o.Status == TaskStatus.Done, "the approved routine runs: " + o.Status + " " + o.Summary);
        Check(dev.Inputs.Count(i => i == "tap 540 900") == 1 && dev.Inputs.Count(i => i.StartsWith("swipe 540 1300 540 800")) == 1, "its tap and swipe are sent once each: " + string.Join(",", dev.Inputs));
        Check(dev.Inputs.Where(i => i.StartsWith("tap ") || i.StartsWith("swipe ")).All(i => i == "tap 540 900" || i.StartsWith("swipe 540 1300 540 800")), "nothing else is tapped");
        TaughtRoutine after = store.Load("approved");
        Check(after.LastRun.Length > 0 && after.LastResult.StartsWith("Ran"), "the result is saved: " + after.LastResult);
        Check(after.Approved, "running does not change the approval");

        // A step whose screen never comes stops the run after its wait and clears the queue.
        clock = new TestClock();
        dev = new FakeDevice(TeachFrame(2));
        task.Enqueue(new[] { "approved", "approved" });
        DateTime start = clock.Now;
        o = task.Run(TeachContext(TeachInput(dev, ocr, clock), ocr, clock));
        Check(o.Status == TaskStatus.Failed && o.Summary.Contains("did not appear"), "a missing screen stops the routine: " + o.Summary);
        Check((clock.Now - start).TotalSeconds >= TaughtTask.MinWaitMs / 1000, "after waiting at least " + TaughtTask.MinWaitMs / 1000 + " s");
        Check(task.Queued.Count == 0, "and clears the queue");
        Check(dev.Inputs.Count(i => i == "tap 540 900") == 0, "nothing was tapped on the wrong screen");
        Check(store.Load("approved").LastResult.StartsWith("Stopped"), "the stop is saved: " + store.Load("approved").LastResult);

        // A step that is refused on its own screen (a pink gem appeared by the button) stops the run.
        clock = new TestClock();
        Frame gem = TeachCopy(f);
        gem.Fill(new Rect(590, 896, 8, 8), 200, 60, 120);
        dev = new FakeDevice(gem);
        task.Enqueue(new[] { "approved" });
        o = task.Run(TeachContext(TeachInput(dev, ocr, clock), ocr, clock));
        Check(o.Status == TaskStatus.Failed && o.Summary.Contains("refused"), "a refused step stops the routine: " + o.Summary);
        Check(dev.Inputs.All(i => !i.StartsWith("tap 5") && !i.StartsWith("swipe")), "and nothing is sent: " + string.Join(",", dev.Inputs));
    }
}
