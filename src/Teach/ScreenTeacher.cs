using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Teach
{
    /// <summary>The outcome of <see cref="ScreenTeacher.Teach"/>.</summary>
    public sealed class TeachScreenResult
    {
        public bool Ok { get { return Screen != null; } }
        public TaughtScreen Screen;
        public string Problem;
        public string Message;
    }

    /// <summary>
    /// "Teach this screen" (0.6.0): the owner picks the close button of a popup Anvil Aide stopped at (a saved picture from the diagnostics folder) and names
    /// it. It is learned as a close-only screen: two or three busy pictures that name it, and a picture of the close button. Refused when the picture
    /// is not a game screen, the screen is already known, the point is in a forbidden zone, a pink gem is near it, a price or currency sign is on the
    /// screen, buying or risky words are near the point, there are too few pictures to recognise it, or the new pictures would also match a saved
    /// picture of a known screen.
    /// </summary>
    public sealed class ScreenTeacher
    {
        public const int MinAnchors = 2;
        readonly TeachStore store;
        readonly IOcr ocr;
        readonly IClock clock;

        public ScreenTeacher(TeachStore store, IOcr ocr, IClock clock = null)
        {
            this.store = store;
            this.ocr = ocr;
            this.clock = clock ?? SystemClock.Instance;
        }

        /// <summary>Saved pictures of screens Anvil Aide did not know, newest first (diagnostics files named ...-Unknown.png).</summary>
        public static List<string> UnknownFrames(string folder, int max = 40)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return new List<string>();
            return Directory.GetFiles(folder, "*.png").Where(p => ScreenOfFile(p) == ScreenId.Unknown && Path.GetFileName(p).IndexOf("-Unknown", StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderByDescending(p => Path.GetFileName(p), StringComparer.Ordinal).Take(max).ToList();
        }

        /// <summary>The screen a diagnostics file name ends with (yyyyMMdd-HHmmss-fff-Refusal-ScreenId.png); null when the name says none.</summary>
        public static ScreenId? ScreenOfFile(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path ?? "");
            int dash = name.LastIndexOf('-');
            if (dash < 0) return null;
            ScreenId id;
            return Enum.TryParse(name.Substring(dash + 1), false, out id) && Enum.IsDefined(typeof(ScreenId), id) ? id : (ScreenId?)null;
        }

        /// <summary>Teaches the screen on <paramref name="framePath"/> with its close button at (x, y) in 1080x1920 pixels.</summary>
        public TeachScreenResult Teach(string framePath, int x, int y, string name, IEnumerable<string> knownSamples = null)
        {
            var result = new TeachScreenResult();
            Func<string, TeachScreenResult> fail = p => { result.Problem = p; return result; };
            if (string.IsNullOrWhiteSpace(name)) return fail("Give the screen a name first.");
            Frame raw;
            try { raw = Frame.FromPng(framePath); }
            catch (Exception ex) { return fail("The picture could not be read: " + ex.Message); }
            Frame f;
            if (!raw.TryNormalise(out f)) return fail("The picture is not a game screen (" + raw.Width + "x" + raw.Height + ").");
            if (x < 0 || y < 0 || x >= Frame.RefWidth || y >= Frame.RefHeight) return fail("The point is outside the screen.");
            if (ocr == null) return fail("Text recognition is not available, so the words on the screen cannot be checked.");

            var classifier = new ScreenClassifier(ocr) { Taught = store.Screens() };
            FrameFacts facts;
            Classification c = classifier.Classify(f, out facts);
            if (c.Id != ScreenId.Unknown) return fail("Anvil Aide already knows this screen as " + c.Id + ", so it is closed by its own button.");
            if (c.Taught != null) return fail("This screen is already taught as '" + c.Taught.Name + "'.");

            Rect button = Pictures.ButtonRect(x, y);
            foreach (Zone z in Catalog.Forbidden(ScreenId.Unknown, facts))
                if (z.Rect.Intersects(button) || z.Rect.Contains(x, y)) return fail("The point is in the forbidden zone " + z.Name + " (" + z.Why + ").");
            if (Px.Count(f, button.Inflate(SafeInput.GemMargin), Px.PinkGem) > SafeInput.GemPixelLimit) return fail("A pink gem mark is on or near the point.");

            string whole, near;
            try
            {
                whole = string.Join(" ", Enumerable.Range(0, 4).Select(b => TeachWords.Read(ocr, f, new Rect(0, b * 480, Frame.RefWidth, 480))));
                near = TeachWords.Read(ocr, f, new Rect(x - SafeInput.TaughtWordsWidth / 2, y - SafeInput.TaughtWordsHeight / 2, SafeInput.TaughtWordsWidth, SafeInput.TaughtWordsHeight));
            }
            catch (Exception ex) { return fail("The words on the screen could not be read: " + ex.Message); }
            if (TeachWords.HasPrice(whole)) return fail("The screen shows a price or a currency sign, so it is never taught.");
            string words = TeachWords.Refusal(near);
            if (words != null) return fail("The button is near " + words + ", so it is never taught.");

            List<Rect> anchors = Pictures.PickAnchors(f, null, new List<int[]> { new[] { x, y } });
            if (anchors.Count < MinAnchors) return fail("The screen has too few distinct pictures to recognise it by (found " + anchors.Count + ", need " + MinAnchors + ").");

            var screen = new TaughtScreen
            {
                Name = name.Trim(),
                Slug = TeachStore.Slugify(name, store.Screens().Select(s => s.Slug)),
                Created = TeachStore.Now(clock.UtcNow),
                Anchors = anchors.Select(r => Pictures.Cut(f, r, Pictures.AnchorSlack)).ToList(),
                Close = Pictures.Cut(f, button, Pictures.ButtonSlack),
                CloseX = x, CloseY = y,
            };
            string self = screen.Mismatch(f);
            if (self != null) return fail("The new pictures do not match their own screen (" + self + ").");

            // The new screen must never match a saved picture of a screen Anvil Aide knows.
            foreach (string sample in knownSamples ?? new string[0])
            {
                Frame s;
                try { s = Frame.FromPng(sample); } catch (Exception) { continue; }
                Frame sn;
                if (!s.TryNormalise(out sn)) continue;
                if (screen.Mismatch(sn) == null) return fail("The new pictures would also match " + Path.GetFileName(sample) + " (" + ScreenOfFile(sample) + "), so they are not specific enough.");
            }

            // A dry-run tap on the very frame must pass every live check.
            var input = new SafeInput(new FakeDevice(f), ocr) { DryRun = true, SaveDiagnostics = false };
            input.TaughtScreens = new[] { screen };
            InputResult trial = input.TapTaughtClose(screen, RoutineCheck.RehearsalTask);
            if (!trial.Ok) return fail("A trial tap was refused: " + trial.Reason);

            store.AddScreen(screen, f);
            result.Screen = screen;
            result.Message = "Learned '" + screen.Name + "': Anvil Aide will tap its close button (" + x + "," + y + ") when it shows, and nothing else on it.";
            Log.Info("Teach: " + result.Message);
            return result;
        }

        /// <summary>Saved pictures of KNOWN screens to replay a new taught screen against (diagnostics files whose name ends with a known screen).</summary>
        public static List<string> KnownSamples(string folder, int max = 200)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return new List<string>();
            return Directory.GetFiles(folder, "*.png").Where(p => { ScreenId? id = ScreenOfFile(p); return id.HasValue && id.Value != ScreenId.Unknown && id.Value != ScreenId.Landscape; })
                .OrderByDescending(p => Path.GetFileName(p), StringComparer.Ordinal).Take(max).ToList();
        }
    }
}
