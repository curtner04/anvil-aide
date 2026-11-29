using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Teach;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    // Teach (0.6.0): the third narrow exception of AGENTS.md. Taught steps and taught screens are tapped only through these methods, only after the owner
    // rehearsed and approved the routine (the runner checks that), and every tap or swipe first passes, on a FRESH frame: the screen it was taught on
    // (a known screen with trusted confidence, or an unrecognised screen whose taught pictures all match), the target's own picture, the forbidden
    // zones, the pink gem check and the word check (no buying or spending words or prices nearby). Long presses are never taught. The Shop carve-out
    // (the owner, 2026-11-28: "approve carve out") is the only way into the Shop: an approved routine may open it, scroll it slowly up or down, tap the
    // free event-token button (it must say Free or Collect, with no price and no pink gem near it) and leave by the Shop's red X.
    public sealed partial class SafeInput
    {
        /// <summary>The region read for words around a taught tap (centred on the finger).</summary>
        public const int TaughtWordsWidth = 360, TaughtWordsHeight = 170;
        /// <summary>A taught swipe outside the Shop: at least this long and this slow (a quick flick is not taught).</summary>
        public const int MinTaughtSwipePx = 40, MinTaughtSwipeMs = 250;
        /// <summary>The only drag allowed in the Shop: a slow up or down scroll of at least this many pixels and milliseconds.</summary>
        public const int ShopScrollMinPx = 200, ShopScrollMinMs = 400;
        /// <summary>The free event-token button may have no pink gem pixels within this wider margin.</summary>
        public const int ShopTokenGemMargin = 60;

        public const string CarveOpenShop = "open-shop", CarveShopScroll = "shop-scroll", CarveShopToken = "shop-token";

        /// <summary>The screens taught with "Teach this screen". Set by the engine after loading or teaching; null clears them.</summary>
        public IReadOnlyList<TaughtScreen> TaughtScreens
        {
            get { lock (gate) return classifier.Taught; }
            set { lock (gate) classifier.Taught = value == null ? null : value.ToList(); }
        }

        /// <summary>Taps or swipes one taught step (see <see cref="TapTaught"/> and <see cref="DragTaught"/>).</summary>
        public InputResult RunTaught(TaughtStep step, string task = null)
        {
            if (step == null) throw new ArgumentNullException("step");
            return step.Kind == "swipe" ? DragTaught(step, task) : TapTaught(step, task);
        }

        /// <summary>One taught tap. A tap on a catalog button goes through <see cref="Tap"/> with the catalog's own checks.</summary>
        public InputResult TapTaught(TaughtStep step, string task = null)
        {
            if (step == null) throw new ArgumentNullException("step");
            InputResult result;
            lock (gate) result = TapTaughtLocked(step, task);
            RaiseEvents();
            return result;
        }

        /// <summary>One taught swipe.</summary>
        public InputResult DragTaught(TaughtStep step, string task = null)
        {
            if (step == null) throw new ArgumentNullException("step");
            InputResult result;
            lock (gate) result = DragTaughtLocked(step, task);
            RaiseEvents();
            return result;
        }

        /// <summary>The one tap a taught screen allows: the close button the owner picked, while the fresh frame is still unrecognised and is that screen.</summary>
        public InputResult TapTaughtClose(TaughtScreen screen, string task = null)
        {
            if (screen == null) throw new ArgumentNullException("screen");
            InputResult result;
            lock (gate) result = TapTaughtCloseLocked(screen, task);
            RaiseEvents();
            return result;
        }

        /// <summary>Null when the fresh frame shows the screen the step was taught on, else why not (with the refusal to use).</summary>
        static string TaughtScreenProblem(TaughtStep step, Classification c, Frame frame, FrameFacts facts, out Refusal kind)
        {
            ScreenId expected = step.ScreenIdValue;
            kind = Refusal.WrongScreen;
            if (expected == ScreenId.Unknown)
            {
                if (c.Id != ScreenId.Unknown)
                {
                    if (Catalog.NoTapScreen(c.Id)) kind = Refusal.NoTapScreen;
                    return "the step was taught on a screen Anvil Aide does not know, but the screen is now " + c.Id + " (" + c.Why + ")";
                }
                if (facts == null) { kind = Refusal.NoTapScreen; return "the frame is not a game screen (" + c.Why + ")"; }
                string why = Pictures.MatchAll(frame, step.Anchors);
                return why == null ? null : "this is not the screen the step was taught on: " + why;
            }
            string problem = CheckScreen(c, expected, facts);
            if (problem != null) kind = ScreenRefusal(c, expected);
            return problem;
        }

        static Rect WordsRect(int x, int y)
        {
            return new Rect(x - TaughtWordsWidth / 2, y - TaughtWordsHeight / 2, TaughtWordsWidth, TaughtWordsHeight).Intersect(new Rect(0, 0, Frame.RefWidth, Frame.RefHeight));
        }

        /// <summary>The rectangle read for the free event-token button's own label.</summary>
        internal static Rect TokenButtonRect(int x, int y)
        {
            return new Rect(x - 130, y - 55, 260, 110).Intersect(new Rect(0, 0, Frame.RefWidth, Frame.RefHeight));
        }

        /// <summary>The name of the forbidden zone hit, or null; <paramref name="except"/> names the one zone a carve-out may cross.</summary>
        static string ZoneHitExcept(ScreenId screen, Rect rect, int x, int y, FrameFacts facts, string except)
        {
            foreach (Zone z in Catalog.Forbidden(screen, facts))
            {
                if (except != null && z.Name == except) continue;
                if (z.Rect.Intersects(rect) || z.Rect.Contains(x, y)) return z.Name + " (" + z.Why + ")";
            }
            return null;
        }

        /// <summary>
        /// The Shop carve-out's free event-token check on one frame: null when the button says Free or Collect, there is no price or currency sign on or
        /// near it, and no buying or spending word; else why not. The pink gem check is made separately (over a wider margin).
        /// </summary>
        internal static string ShopTokenProblem(IOcr ocr, Frame frame, int x, int y)
        {
            if (ocr == null) return "text recognition is needed to read the free event-token button";
            string button, around;
            try
            {
                button = TeachWords.Read(ocr, frame, TokenButtonRect(x, y));
                around = TeachWords.Read(ocr, frame, WordsRect(x, y));
            }
            catch (Exception ex) { return "the words near the button could not be read: " + ex.Message; }
            if (!TeachWords.SaysFree(button)) return "the button does not say Free or Collect (it reads \"" + button.Trim() + "\")";
            string all = button + " " + around;
            if (TeachWords.HasPrice(all)) return "there is a price or a currency sign on or near the button";
            string spend = TeachWords.SpendRefusal(all);
            return spend == null ? null : "the button shows " + spend;
        }

        InputResult TapTaughtLocked(TaughtStep step, string task)
        {
            string label = !string.IsNullOrEmpty(step.Target) ? step.Target : step.Screen + (string.IsNullOrEmpty(step.Carve) ? "" : " (" + step.Carve + ")");
            string action = "taught tap " + label + " @" + step.X + "," + step.Y;
            InputResult r = Begin(action, task);
            if (r != null) return r;
            if (step.Kind != "tap") return Refuse(null, null, Refusal.WrongTarget, "the step is a " + step.Kind + ", not a tap (long presses are never taught)", action, task, false);
            ScreenId expected = step.ScreenIdValue;

            if (!string.IsNullOrEmpty(step.Target))
            {
                Target t = Catalog.All.FirstOrDefault(x => x.Name == step.Target);
                if (t == null) return Refuse(null, null, Refusal.WrongTarget, "Anvil Aide has no button called " + step.Target + " any more", action, task, false);
                if (t.Guard != null) return Refuse(null, null, Refusal.GuardOff, "taught steps never press buttons that spend tickets or hammers (" + t.Name + ")", action, task, false);
                return TapLocked(t, expected, task);
            }
            if (step.Carve == CarveShopScroll) return Refuse(null, null, Refusal.WrongTarget, "a Shop scroll is a swipe, not a tap", action, task, false);
            if (expected == ScreenId.Shop && step.Carve != CarveShopToken)
                return Refuse(null, null, Refusal.ForbiddenZone, "inside the Shop the only taught tap is the free event-token button", action, task, false);
            if (step.Carve == CarveShopToken && expected != ScreenId.Shop)
                return Refuse(null, null, Refusal.WrongTarget, "the free event-token step belongs to the Shop", action, task, false);
            if (step.Carve == CarveOpenShop && (expected == ScreenId.Shop || !Catalog.ShopNav.Rect.Contains(step.X, step.Y)))
                return Refuse(null, null, Refusal.WrongTarget, "the open-the-Shop step must be the Shop icon of the navigation bar", action, task, false);
            if (step.Verify == null) return Refuse(null, null, Refusal.VerifierFailed, "the step has no picture of its button", action, task, false);

            Frame frame; FrameFacts facts; Classification c;
            try { frame = Grab(); c = classifier.Classify(frame, out facts); }
            catch (DeviceException ex) { return Refuse(null, null, Refusal.DeviceError, ex.Message, action, task, false); }
            if (facts != null) frame = facts.Frame;

            Refusal kind;
            string problem = TaughtScreenProblem(step, c, frame, facts, out kind);
            if (problem != null) return Refuse(frame, c, kind, problem, action, task, true);

            PictureMatch m = Pictures.Match(frame, step.Verify);
            if (!m.Found) return Refuse(frame, c, Refusal.VerifierFailed, "the button the owner tapped is not there: " + m.Why, action, task, true);
            int x = step.X + m.Dx, y = step.Y + m.Dy;
            Rect rect = Pictures.ButtonRect(x, y);

            string except = step.Carve == CarveOpenShop ? Catalog.ShopNav.Name : step.Carve == CarveShopToken ? "ShopBody" : null;
            string zone = ZoneHitExcept(c.Id, rect, x, y, facts, except);
            if (zone != null) return Refuse(frame, c, Refusal.ForbiddenZone, "the taught tap overlaps the forbidden zone " + zone, action, task, true);

            int margin = step.Carve == CarveShopToken ? ShopTokenGemMargin : GemMargin;
            int pink = Px.Count(frame, rect.Inflate(margin), Px.PinkGem);
            if (pink > GemPixelLimit) return Refuse(frame, c, Refusal.GemRisk, "a pink gem mark is on or near the taught tap (" + pink + " pixels)", action, task, true);

            if (step.Carve == CarveShopToken)
            {
                string token = ShopTokenProblem(ocr, frame, x, y);
                if (token != null) return Refuse(frame, c, Refusal.VerifierFailed, "not the free event-token button: " + token, action, task, true);
            }
            else
            {
                string words = WordProblem(frame, x, y, step.Carve == CarveOpenShop ? new[] { "shop" } : new string[0]);
                if (words != null) return Refuse(frame, c, Refusal.VerifierFailed, words, action, task, true);
            }
            return Perform(frame, c, "tap", "taught:" + label, x, y, 0, 0, 0, action, task);
        }

        /// <summary>Null when no buying or spending words or prices are near the point, else why.</summary>
        string WordProblem(Frame frame, int x, int y, string[] allowed)
        {
            if (ocr == null) return "text recognition is needed to check the words near a taught tap";
            string text;
            try { text = TeachWords.Read(ocr, frame, WordsRect(x, y)); }
            catch (Exception ex) { return "the words near the taught tap could not be read: " + ex.Message; }
            string why = TeachWords.Refusal(text, allowed);
            return why == null ? null : "buying, spending or risky words near the taught tap: " + why;
        }

        InputResult DragTaughtLocked(TaughtStep step, string task)
        {
            string action = "taught swipe " + step.Screen + " " + step.X + "," + step.Y + " -> " + step.X2 + "," + step.Y2 + " " + step.Ms + "ms";
            InputResult r = Begin(action, task);
            if (r != null) return r;
            if (step.Kind != "swipe") return Refuse(null, null, Refusal.WrongTarget, "the step is a " + step.Kind + ", not a swipe", action, task, false);
            var screen = new Rect(0, 0, Frame.RefWidth, Frame.RefHeight);
            if (!screen.Contains(step.X, step.Y) || !screen.Contains(step.X2, step.Y2))
                return Refuse(null, null, Refusal.OutsideCorridor, "the swipe leaves the screen", action, task, false);
            int dx = step.X2 - step.X, dy = step.Y2 - step.Y;
            if (Math.Abs(dx) + Math.Abs(dy) < MinTaughtSwipePx) return Refuse(null, null, Refusal.OutsideCorridor, "the swipe is shorter than " + MinTaughtSwipePx + " px", action, task, false);
            if (step.Ms < MinTaughtSwipeMs) return Refuse(null, null, Refusal.OutsideCorridor, "the swipe is quicker than " + MinTaughtSwipeMs + " ms", action, task, false);
            ScreenId expected = step.ScreenIdValue;
            bool shop = expected == ScreenId.Shop;
            if (shop)
            {
                if (step.Carve != CarveShopScroll) return Refuse(null, null, Refusal.ForbiddenZone, "inside the Shop the only taught swipe is a slow scroll", action, task, false);
                if (Math.Abs(dx) * 4 > Math.Abs(dy) || Math.Abs(dy) < ShopScrollMinPx || step.Ms < ShopScrollMinMs)
                    return Refuse(null, null, Refusal.OutsideCorridor, "inside the Shop only slow up or down scrolls of at least " + ShopScrollMinPx + " px and " + ShopScrollMinMs + " ms are allowed", action, task, false);
            }
            else if (!string.IsNullOrEmpty(step.Carve)) return Refuse(null, null, Refusal.WrongTarget, "a " + step.Carve + " step is not a swipe", action, task, false);

            Frame frame; FrameFacts facts; Classification c;
            try { frame = Grab(); c = classifier.Classify(frame, out facts); }
            catch (DeviceException ex) { return Refuse(null, null, Refusal.DeviceError, ex.Message, action, task, false); }
            if (facts != null) frame = facts.Frame;
            Refusal kind;
            string problem = TaughtScreenProblem(step, c, frame, facts, out kind);
            if (problem != null) return Refuse(frame, c, kind, problem, action, task, true);

            string except = shop ? "ShopBody" : null;
            string zone = ZoneHitExcept(c.Id, new Rect(step.X - 20, step.Y - 20, 40, 40), step.X, step.Y, facts, except)
                ?? ZoneHitExcept(c.Id, new Rect(step.X2 - 20, step.Y2 - 20, 40, 40), step.X2, step.Y2, facts, except);
            if (zone != null) return Refuse(frame, c, Refusal.ForbiddenZone, "the taught swipe starts or ends in the forbidden zone " + zone, action, task, true);
            int pink = Px.Count(frame, new Rect(step.X - 24, step.Y - 24, 48, 48).Inflate(GemMargin), Px.PinkGem);
            if (pink > GemPixelLimit) return Refuse(frame, c, Refusal.GemRisk, "a pink gem mark is where the taught swipe starts (" + pink + " pixels)", action, task, true);
            if (!shop)
            {
                string words = WordProblem(frame, step.X, step.Y, new string[0]);
                if (words != null) return Refuse(frame, c, Refusal.VerifierFailed, words, action, task, true);
            }
            return Perform(frame, c, "swipe", "taught:" + step.Screen, step.X, step.Y, step.X2, step.Y2, step.Ms, action, task);
        }

        InputResult TapTaughtCloseLocked(TaughtScreen screen, string task)
        {
            string action = "taught close '" + screen.Name + "' @" + screen.CloseX + "," + screen.CloseY;
            InputResult r = Begin(action, task);
            if (r != null) return r;
            Frame frame; FrameFacts facts; Classification c;
            try { frame = Grab(); c = classifier.Classify(frame, out facts); }
            catch (DeviceException ex) { return Refuse(null, null, Refusal.DeviceError, ex.Message, action, task, false); }
            if (facts != null) frame = facts.Frame;
            if (c.Id != ScreenId.Unknown || facts == null)
                return Refuse(frame, c, Catalog.NoTapScreen(c.Id) && c.Id != ScreenId.Unknown ? Refusal.NoTapScreen : Refusal.WrongScreen,
                    "the screen is now " + c.Id + " (" + c.Why + "): a taught close button is tapped only on its own unrecognised screen", action, task, c.Id == ScreenId.Unknown);
            string why = screen.Mismatch(frame);
            if (why != null) return Refuse(frame, c, Refusal.WrongScreen, "this is not the taught screen '" + screen.Name + "': " + why, action, task, true);
            PictureMatch m = Pictures.Match(frame, screen.Close);
            int x = screen.CloseX + m.Dx, y = screen.CloseY + m.Dy;
            Rect rect = Pictures.ButtonRect(x, y);
            string zone = ZoneHitExcept(c.Id, rect, x, y, facts, null);
            if (zone != null) return Refuse(frame, c, Refusal.ForbiddenZone, "the taught close button overlaps the forbidden zone " + zone, action, task, true);
            int pink = Px.Count(frame, rect.Inflate(GemMargin), Px.PinkGem);
            if (pink > GemPixelLimit) return Refuse(frame, c, Refusal.GemRisk, "a pink gem mark is on or near the taught close button (" + pink + " pixels)", action, task, true);
            string words = WordProblem(frame, x, y, new string[0]);
            if (words != null) return Refuse(frame, c, Refusal.VerifierFailed, words, action, task, true);
            return Perform(frame, c, "tap", "taught-close:" + screen.Slug, x, y, 0, 0, 0, action, task);
        }
    }
}
