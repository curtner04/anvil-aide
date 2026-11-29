using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Teach
{
    /// <summary>
    /// Turns a recording into a draft routine (0.6.0). Each touch becomes one step: a tap on a button Anvil Aide already knows becomes that catalog
    /// button; a tap on a screen it does not know gets two or three steady pictures that name the screen; every tap gets a picture of what was under
    /// the finger. Then every step is tried, with the very checks of a live run, on the frame it was recorded on: a step that would be refused is left
    /// out with the reason listed (long presses, the gem balance, the Shop other than its free event-token button, buying words, pink gems, Skip...).
    /// </summary>
    public sealed class Drafter
    {
        readonly TeachStore store;
        readonly IOcr ocr;
        readonly IClock clock;

        public Drafter(TeachStore store, IOcr ocr, IClock clock = null)
        {
            this.store = store;
            this.ocr = ocr;
            this.clock = clock ?? SystemClock.Instance;
        }

        public TaughtRoutine Draft(TeachRecording rec)
        {
            var routine = new TaughtRoutine { Name = rec.Name, Slug = rec.Slug, Created = TeachStore.Now(clock.UtcNow), Status = TaughtRoutine.Draft };
            var classifier = new ScreenClassifier(ocr);
            int n = 0;
            foreach (RecordedTouch t in rec.Touches ?? new List<RecordedTouch>())
            {
                n++;
                string why;
                TaughtStep step = DraftOne(t, rec.Slug, classifier, out why);
                if (step == null) routine.Removed.Add("Touch " + n + " (" + Describe(t) + "): " + why);
                else routine.Steps.Add(step);
            }
            routine.LastResult = routine.Steps.Count + " step" + (routine.Steps.Count == 1 ? "" : "s") + " drafted, " + routine.Removed.Count + " left out";
            return routine;
        }

        static string Describe(RecordedTouch t)
        {
            return t.Kind == "swipe" ? "swipe " + t.X + "," + t.Y + " to " + t.X2 + "," + t.Y2 : t.Kind + " at " + t.X + "," + t.Y;
        }

        static Frame Normalised(Frame raw)
        {
            Frame f;
            return raw != null && raw.TryNormalise(out f) ? f : null;
        }

        TaughtStep DraftOne(RecordedTouch t, string slug, ScreenClassifier classifier, out string why)
        {
            why = null;
            if (t.Kind == "hold") { why = "a long press; long presses are never taught"; return null; }
            if (t.Kind != "tap" && t.Kind != "swipe") { why = "an unknown kind of touch (" + t.Kind + ")"; return null; }
            Frame f = Normalised(store.LoadFrame(slug, t.Frame));
            if (f == null) { why = "there is no game picture from just before it"; return null; }
            Frame earlier = Normalised(store.LoadFrame(slug, t.Earlier));

            FrameFacts facts;
            Classification c = classifier.Classify(f, out facts);
            ScreenId id = c.Id;
            if (id != ScreenId.Unknown && Catalog.NoTapScreen(id)) { why = "the screen was " + id + ", where nothing may be tapped"; return null; }
            if (id != ScreenId.Unknown && c.Confidence < ScreenClassifier.Trusted) { why = "the screen looked like " + id + " but not clearly enough"; return null; }

            var step = new TaughtStep { Kind = t.Kind, Screen = id.ToString(), X = t.X, Y = t.Y, X2 = t.X2, Y2 = t.Y2, Ms = t.Ms, GapMs = t.GapMs, Frame = t.Frame };
            if (id == ScreenId.Unknown)
            {
                if (c.Taught != null) { why = "the taught screen '" + c.Taught.Name + "', which Anvil Aide closes by itself with its taught close button"; return null; }
                var avoid = new List<int[]> { new[] { t.X, t.Y } };
                if (t.Kind == "swipe") avoid.Add(new[] { t.X2, t.Y2 });
                List<Rect> anchors = Pictures.PickAnchors(f, earlier, avoid);
                if (anchors.Count < 2) { why = "the screen is one Anvil Aide does not know, and it has fewer than two steady pictures to recognise it by"; return null; }
                step.Anchors = anchors.Select(r => Pictures.Cut(f, r, Pictures.AnchorSlack)).ToList();
            }

            if (t.Kind == "tap")
            {
                if (id != ScreenId.Unknown)
                {
                    Target target = Catalog.All.FirstOrDefault(x => x.BelongsTo(id) && x.Rect.Contains(t.X, t.Y) && VerifierPasses(x, facts));
                    if (target != null)
                    {
                        if (target.Guard != null) { why = "it is " + target.Name + ", which spends tickets or hammers; its own task does that"; return null; }
                        step.Target = target.Name;
                    }
                }
                if (step.Target.Length == 0)
                {
                    if (id == ScreenId.Shop) step.Carve = SafeInput.CarveShopToken;
                    else if (id != ScreenId.Unknown && Catalog.ShopNav.Rect.Contains(t.X, t.Y)) step.Carve = SafeInput.CarveOpenShop;
                    step.Verify = Pictures.Cut(f, Pictures.ButtonRect(t.X, t.Y), Pictures.ButtonSlack);
                }
            }
            else if (id == ScreenId.Shop) step.Carve = SafeInput.CarveShopScroll;

            step.Summary = Summary(step, id);
            string refused = RoutineCheck.Try(step, f, ocr);
            if (refused != null)
            {
                why = step.Carve == SafeInput.CarveShopToken ? "inside the Shop only the free event-token button may be taught: " + refused : refused;
                return null;
            }
            return step;
        }

        static bool VerifierPasses(Target t, FrameFacts facts)
        {
            if (t.Verifier == null) return true;
            try { return t.Verifier(facts) == null; }
            catch (Exception) { return false; }
        }

        static string Summary(TaughtStep s, ScreenId id)
        {
            string where = id == ScreenId.Unknown ? "a screen Anvil Aide does not know" : id.ToString();
            if (s.Carve == SafeInput.CarveOpenShop) return "Open the Shop (from " + where + ")";
            if (s.Carve == SafeInput.CarveShopToken) return "Collect the free event tokens in the Shop";
            if (s.Carve == SafeInput.CarveShopScroll) return "Scroll the Shop " + (s.Y2 < s.Y ? "down" : "up");
            if (s.Kind == "swipe") return "Swipe on " + where + " from " + s.X + "," + s.Y + " to " + s.X2 + "," + s.Y2;
            if (s.Target.Length > 0) return "Tap " + s.Target;
            return "Tap " + s.X + "," + s.Y + " on " + where;
        }
    }

    /// <summary>Rehearsal (0.6.0): every step tried with the live checks on the frame it was recorded on, with nothing sent.</summary>
    public static class RoutineCheck
    {
        public const string RehearsalTask = "teach-rehearsal";

        /// <summary>Null when the step passes every live check on the frame, else the refusal's reason.</summary>
        public static string Try(TaughtStep step, Frame frame, IOcr ocr)
        {
            if (step == null) return "no step";
            if (frame == null) return "its picture is missing";
            var input = new SafeInput(new FakeDevice(frame), ocr) { DryRun = true, SaveDiagnostics = false };
            InputResult r = input.RunTaught(step, RehearsalTask);
            return r.Ok ? null : r.Reason;
        }

        /// <summary>Rehearses every switched-on step; null and the status "rehearsed" when all pass, else the first failure (status stays draft).</summary>
        public static string Rehearse(TaughtRoutine routine, TeachStore store, IOcr ocr, DateTime utc)
        {
            routine.Changed();
            string result = null;
            if (routine.EnabledSteps == 0) result = "the routine has no steps switched on";
            int i = 0;
            foreach (TaughtStep s in routine.Steps)
            {
                i++;
                if (result != null) break;
                if (!s.Enabled) continue;
                Frame raw = store.LoadFrame(routine.Slug, s.Frame);
                Frame f;
                if (raw == null || !raw.TryNormalise(out f)) { result = "step " + i + " (" + s.Summary + "): its recorded picture is missing"; break; }
                string why = Try(s, f, ocr);
                if (why != null) result = "step " + i + " (" + s.Summary + "): " + why;
            }
            routine.Checked = TeachStore.Now(utc);
            if (result == null)
            {
                routine.Status = TaughtRoutine.Rehearsed;
                routine.LastResult = "Rehearsed " + TeachStore.Now(utc) + ": every step passed (nothing was sent)";
            }
            else routine.LastResult = "Rehearsal failed: " + result;
            return result;
        }

        /// <summary>Approves a rehearsed routine so it may run live; null when done, else why not.</summary>
        public static string Approve(TaughtRoutine routine, DateTime utc)
        {
            if (routine.Status != TaughtRoutine.Rehearsed) return "rehearse it first (and change nothing after the rehearsal)";
            routine.Status = TaughtRoutine.ApprovedStatus;
            routine.Checked = TeachStore.Now(utc);
            routine.LastResult = "Approved " + TeachStore.Now(utc);
            return null;
        }
    }
}
