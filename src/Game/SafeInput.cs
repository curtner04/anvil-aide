using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>Why a request was not carried out.</summary>
    public enum Refusal
    {
        None,
        /// <summary>The task was switched off after repeated gem-risk refusals; the user must press Resume.</summary>
        TaskDisabled,
        /// <summary>The target spends something (a ticket, a hammer, a fairy change) and its guard is not enabled.</summary>
        GuardOff,
        /// <summary>The target or corridor does not belong to the screen the caller expected.</summary>
        WrongTarget,
        DeviceError,
        /// <summary>The frame is unrecognised, a landscape frame, a battle... nothing may be tapped.</summary>
        NoTapScreen,
        /// <summary>The fresh frame is a different (known) screen than expected.</summary>
        WrongScreen,
        LowConfidence,
        /// <summary>The target's own verifier (text, template or colour) failed on the fresh frame.</summary>
        VerifierFailed,
        /// <summary>The tap would land in a forbidden zone of the screen.</summary>
        ForbiddenZone,
        /// <summary>A pink gem mark is on or beside the target.</summary>
        GemRisk,
        OutsideCorridor,
        /// <summary>Starting the game was refused because it is already in the foreground.</summary>
        NotNeeded
    }

    /// <summary>The outcome of one request to <see cref="SafeInput"/>.</summary>
    public sealed class InputResult
    {
        public bool Ok { get { return Refusal == Refusal.None; } }
        /// <summary>True when the input really reached the device (false for a refusal or in dry-run mode).</summary>
        public bool Sent { get; internal set; }
        public Refusal Refusal { get; internal set; }
        public string Reason { get; internal set; }
        /// <summary>What was (or would have been) done, for logs: "tap Pets.LeftSlot @412,1440".</summary>
        public string Action { get; internal set; }
        public Classification Classification { get; internal set; }
        public ScreenId Screen { get { return Classification == null ? ScreenId.Unknown : Classification.Id; } }
        /// <summary>The fresh frame the decision was based on.</summary>
        public Frame Frame { get; internal set; }
        /// <summary>The saved diagnostics picture of a refusal, when one was written.</summary>
        public string DiagnosticFile { get; internal set; }
        public bool IsGemRisk { get { return Refusal == Refusal.GemRisk; } }

        public override string ToString()
        {
            return Ok ? (Sent ? "sent: " : "dry run: ") + Action : "refused (" + Refusal + "): " + Reason;
        }
    }

    /// <summary>An input recorded in dry-run mode (or sent), with the screen it was aimed at.</summary>
    public sealed class IntendedInput
    {
        public string Kind { get; internal set; }
        public string Name { get; internal set; }
        public ScreenId Screen { get; internal set; }
        public int X1, Y1, X2, Y2, Ms;
        public string Task { get; internal set; }
        public override string ToString() { return Kind + " " + Name + " on " + Screen + " " + X1 + "," + Y1 + (Kind == "swipe" ? " -> " + X2 + "," + Y2 : ""); }
    }

    /// <summary>The outcome of <see cref="SafeInput.WaitFor"/>.</summary>
    public sealed class WaitResult
    {
        public bool Matched { get; internal set; }
        public bool TimedOut { get { return !Matched; } }
        public Classification Last { get; internal set; }
        public Frame Frame { get; internal set; }
        public TimeSpan Elapsed { get; internal set; }
        public int Polls { get; internal set; }
        public string Error { get; internal set; }
    }

    /// <summary>
    /// The only code that can make the emulator do anything (DESIGN.md section 4, AGENTS.md "never spend pink gems"). Task code asks for a
    /// named <see cref="Target"/> on an expected screen; SafeInput takes a FRESH frame, classifies it and taps only if:
    /// the screen is the expected one with enough confidence, the target's verifier passes, the target is outside the screen's forbidden
    /// zones, and no pink gem mark is on the target or within 12 px of it. Everything else is a <see cref="Refusal"/> with a saved
    /// diagnostics picture. Three gem-risk refusals in a row switch the asking task off until <see cref="Resume"/>.
    /// This class is the one place that may build an input-enabled device (see <see cref="ForAdb"/>).
    /// </summary>
    public sealed partial class SafeInput
    {
        /// <summary>The margin around a target that is searched for pink gem pixels.</summary>
        public const int GemMargin = 12;
        /// <summary>More than this many pink gem pixels in the margin rectangle is a gem risk (a gem icon has hundreds).</summary>
        public const int GemPixelLimit = 6;
        /// <summary>Artwork targets (avatars) tolerate more stray pink before a refusal.</summary>
        public const int GemPixelLimitArtwork = 150;
        public const int EscalateAfter = 3;
        public const int MaxDiagnosticFiles = 200;
        /// <summary>The diagnostics folder never holds more than this many bytes (it travels with Export / import).</summary>
        public const long MaxDiagnosticBytes = 64L * 1024 * 1024;
        public const int PollMs = 300;
        /// <summary>The shortest drag SafeInput sends; anything shorter would act as a tap or a long press.</summary>
        public const int MinSwipePixels = 12;

        readonly object gate = new object();
        readonly IDevice device;
        readonly ScreenClassifier classifier;
        readonly IOcr ocr;
        readonly IClock clock;
        readonly Action<int> sleep;
        readonly HashSet<string> guards = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, int> gemStreak = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<IntendedInput> intended = new List<IntendedInput>();
        readonly List<Action> pendingEvents = new List<Action>();
        string diagnosticsFolder;

        /// <param name="device">The device. For the real emulator use <see cref="ForAdb"/>; tests pass a FakeDevice.</param>
        /// <param name="ocr">Text recognition for verifiers (null: text verifiers refuse).</param>
        public SafeInput(IDevice device, IOcr ocr, IClock clock = null, Action<int> sleep = null)
        {
            if (device == null) throw new ArgumentNullException("device");
            this.device = device;
            this.ocr = ocr;
            this.clock = clock ?? SystemClock.Instance;
            this.sleep = sleep ?? (ms => Thread.Sleep(ms));
            classifier = new ScreenClassifier(ocr);
        }

        /// <summary>
        /// Creates a SafeInput over a real adb connection. This is the ONLY place in the application that constructs an
        /// input-enabled <see cref="AdbDevice"/>; a test keeps it that way.
        /// </summary>
        public static SafeInput ForAdb(AdbClient client, IOcr ocr, IClock clock = null)
        {
            return new SafeInput(new AdbDevice(client, allowInput: true), ocr, clock);
        }

        // ================================================================ configuration

        /// <summary>When true nothing is sent: every accepted request is recorded in <see cref="Intended"/> instead.</summary>
        public bool DryRun { get; set; }

        /// <summary>Folder for diagnostics pictures; defaults to <c>Paths.Diagnostics</c>. Null disables saving.</summary>
        public string DiagnosticsFolder
        {
            get { return diagnosticsFolder ?? Paths.Diagnostics; }
            set { diagnosticsFolder = value; }
        }

        public bool SaveDiagnostics { get; set; } = true;

        /// <summary>Raised when a task is switched off: (task, reason). Called on the requesting thread, after SafeInput's own lock is released.</summary>
        public event Action<string, string> TaskDisabled;

        /// <summary>Raised for every refusal (for the activity log).</summary>
        public event Action<InputResult> Refused;

        public IReadOnlyList<IntendedInput> Intended { get { lock (gate) return intended.ToList(); } }
        public void ClearIntended() { lock (gate) intended.Clear(); }

        /// <summary>Enables a guard such as "pvp-fight" or "forge". Guards only exist for things that cost tickets or hammers, never gems.</summary>
        public void EnableGuard(string guard) { lock (gate) guards.Add(guard); }
        public void DisableGuard(string guard) { lock (gate) guards.Remove(guard); }
        public bool IsGuardEnabled(string guard) { lock (gate) return guards.Contains(guard); }

        public bool IsDisabled(string task) { lock (gate) return task != null && disabled.Contains(task); }
        public int GemRefusalStreak(string task) { lock (gate) { int n; return task != null && gemStreak.TryGetValue(task, out n) ? n : 0; } }

        /// <summary>Re-enables a task that was switched off by repeated gem-risk refusals (the user's one click).</summary>
        public void Resume(string task)
        {
            lock (gate) { disabled.Remove(task); gemStreak.Remove(task); }
        }

        // ================================================================ read-only access

        Frame lastFrame;
        DateTime lastFrameUtc;

        /// <summary>Every capture goes through here so the newest frame is kept for the phone view and diagnostics. Call under <c>gate</c>.</summary>
        Frame Grab()
        {
            var f = device.Capture();
            if (f != null) { lastFrame = f; lastFrameUtc = clock.UtcNow; }
            return f;
        }

        /// <summary>The newest frame SafeInput captured (any caller), or null. Frames are never mutated after capture.</summary>
        public Frame LastFrame { get { lock (gate) return lastFrame; } }

        /// <summary>When <see cref="LastFrame"/> was captured (UTC); DateTime.MinValue when there is none.</summary>
        public DateTime LastFrameUtc { get { lock (gate) return lastFrame == null ? DateTime.MinValue : lastFrameUtc; } }

        /// <summary>A fresh capture. This (and <see cref="WaitFor"/>) is all the read access task code gets.</summary>
        public Frame Capture()
        {
            lock (gate) return Grab();
        }

        /// <summary>The capture function to hand to readers.</summary>
        public Func<Frame> CaptureFunc { get { return Capture; } }

        /// <summary>Classifies a fresh capture.</summary>
        public Classification Look(out Frame frame)
        {
            lock (gate)
            {
                frame = Grab();
                return classifier.Classify(frame);
            }
        }

        /// <summary>Polls (every ~300 ms) until one of the screens is on display with trusted confidence, or the timeout passes.</summary>
        public WaitResult WaitFor(IEnumerable<ScreenId> screens, TimeSpan timeout, int pollMs = PollMs)
        {
            var wanted = new HashSet<ScreenId>(screens);
            var result = new WaitResult();
            DateTime start = clock.UtcNow;
            while (true)
            {
                try
                {
                    Frame frame;
                    Classification c = Look(out frame);
                    result.Last = c; result.Frame = frame; result.Polls++;
                    if (wanted.Contains(c.Id) && c.Confidence >= ScreenClassifier.Trusted) { result.Matched = true; break; }
                }
                catch (DeviceException ex) { result.Error = ex.Message; }
                if (clock.UtcNow - start >= timeout) break;
                sleep(pollMs);
            }
            result.Elapsed = clock.UtcNow - start;
            return result;
        }

        public WaitResult WaitFor(ScreenId screen, TimeSpan timeout) { return WaitFor(new[] { screen }, timeout); }

        // ================================================================ taps

        /// <summary>Taps a catalog target if it is really there, on the expected screen, and safe. See the class remarks.</summary>
        public InputResult Tap(Target target, ScreenId expected, string task = null)
        {
            if (target == null) throw new ArgumentNullException("target");
            InputResult result;
            lock (gate) result = TapLocked(target, expected, task);
            RaiseEvents();
            return result;
        }

        InputResult TapLocked(Target target, ScreenId expected, string task)
        {
            {
                string action = "tap " + target.Name + " @" + target.TapX + "," + target.TapY;
                InputResult r = Begin(action, task);
                if (r != null) return r;
                if (!target.BelongsTo(expected)) return Refuse(null, null, Refusal.WrongTarget, target.Name + " does not belong to " + expected, action, task, false);
                if (target.Guard != null && !guards.Contains(target.Guard)) return Refuse(null, null, Refusal.GuardOff, target.Name + " needs the '" + target.Guard + "' guard, which is off", action, task, false);

                Frame frame; FrameFacts facts;
                Classification c;
                try { frame = Grab(); c = classifier.Classify(frame, out facts); }
                catch (DeviceException ex) { return Refuse(null, null, Refusal.DeviceError, ex.Message, action, task, false); }

                string screenProblem = CheckScreen(c, expected, facts);
                if (screenProblem != null) return Refuse(frame, c, ScreenRefusal(c, expected), screenProblem, action, task, true);

                if (target.Verifier != null)
                {
                    string why;
                    try { why = target.Verifier(facts); }
                    catch (Exception ex) { why = "verifier failed: " + ex.Message; }
                    if (why != null) return Refuse(frame, c, Refusal.VerifierFailed, target.Name + ": " + why, action, task, true);
                }

                Rect tapRect = target.Rect;
                string zone = ZoneHit(c.Id, tapRect, target.TapX, target.TapY, facts);
                if (zone != null) return Refuse(frame, c, Refusal.ForbiddenZone, target.Name + " overlaps the forbidden zone " + zone, action, task, true);

                int pink = Px.Count(frame, tapRect.Inflate(GemMargin), Px.PinkGem);
                int limit = target.Artwork ? GemPixelLimitArtwork : GemPixelLimit;
                if (pink > limit) return Refuse(frame, c, Refusal.GemRisk, target.Name + " has a pink gem mark on or near it (" + pink + " pixels)", action, task, true);

                return Perform(frame, c, "tap", target.Name, target.TapX, target.TapY, 0, 0, 0, action, task);
            }
        }

        /// <summary>
        /// A tap that a person asked for (the phone's screen view). It still refuses unrecognised screens, forbidden zones, the shop
        /// and anything with a pink gem mark under the finger, but needs no catalog target.
        /// </summary>
        public InputResult TapManual(int x, int y, string source = "manual")
        {
            InputResult result;
            lock (gate) result = TapManualLocked(x, y, source);
            RaiseEvents();
            return result;
        }

        InputResult TapManualLocked(int x, int y, string source)
        {
            {
                string action = "manual tap @" + x + "," + y;
                InputResult r = Begin(action, null);
                if (r != null) return r;
                if (x < 0 || y < 0 || x >= Frame.RefWidth || y >= Frame.RefHeight) return Refuse(null, null, Refusal.OutsideCorridor, "the point is outside the screen", action, null, false);
                Frame frame; FrameFacts facts; Classification c;
                try { frame = Grab(); c = classifier.Classify(frame, out facts); }
                catch (DeviceException ex) { return Refuse(null, null, Refusal.DeviceError, ex.Message, action, null, false); }
                if (Catalog.NoTapScreen(c.Id) || c.Confidence < ScreenClassifier.Trusted)
                    return Refuse(frame, c, Refusal.NoTapScreen, "the screen is " + c.Id + " (" + c.Why + "): nothing may be tapped", action, null, true);
                string zone = ZoneHit(c.Id, new Rect(x - 20, y - 20, 40, 40), x, y, facts);
                // The only spots of the Missions tab a person may press, verified on this frame: a finished mission's blue Collect Rewards (0.6.27, the owner, 2026-12-25)
                // and a mission's blue Rally (0.6.30, the owner, 2026-12-27)
                if (zone != null && !(c.Id == ScreenId.ClanOtherTab && Readers.MissionTapProblem(facts, x, y) == null))
                    return Refuse(frame, c, Refusal.ForbiddenZone, "the point is in the forbidden zone " + zone, action, null, true);
                if (Px.Count(frame, new Rect(x - 24, y - 24, 48, 48).Inflate(GemMargin), Px.PinkGem) > GemPixelLimit)
                    return Refuse(frame, c, Refusal.GemRisk, "a pink gem mark is under the finger", action, null, true);
                return Perform(frame, c, "tap", source, x, y, 0, 0, 0, action, null);
            }
        }

        /// <summary>
        /// The one tap allowed on a screen Anvil Aide does not recognise: its red round X (the owner, 2026-11-18: "pressing the red X will leave any screen
        /// where a red X is available"). The X only closes; it never buys or spends. On the fresh frame the screen must still be Unknown (a known screen
        /// is closed by its own catalog target), and the X must be really there: the round red close button at <paramref name="closeY"/> below a panel
        /// (<see cref="FrameFacts.CloseButtonY"/>, a 80..110 px red circle in the centre column) with a white cross in its middle, or, with
        /// <paramref name="navSlot"/> of 0 or more, the red X that replaced a bottom-navigation icon (with its white cross). No pink gem mark may be near it.
        /// </summary>
        public InputResult TapCloseX(int closeY, int navSlot, string task = null)
        {
            InputResult result;
            lock (gate) result = TapCloseXLocked(closeY, navSlot, task);
            RaiseEvents();
            return result;
        }

        /// <summary>The white pixels the cross inside the round close button must have (300 on the forge panel's X, 415 on the dungeon window's).</summary>
        public const int CloseCrossWhite = 150;

        InputResult TapCloseXLocked(int closeY, int navSlot, string task)
        {
            bool nav = navSlot >= 0;
            if (nav && navSlot >= Layout.NavX.Length) navSlot = -1;
            Rect rect = nav ? Layout.NavSlot(navSlot) : new Rect(Layout.CloseX - 50, closeY - 44, 100, 88);
            string name = nav ? "Unknown.NavCloseX" : "Unknown.CloseX";
            string action = "tap " + name + " @" + rect.CenterX + "," + rect.CenterY;
            InputResult r = Begin(action, task);
            if (r != null) return r;
            if (!nav && (closeY < 1000 || closeY > 1870)) return Refuse(null, null, Refusal.OutsideCorridor, "no close button height given", action, task, false);

            Frame frame; FrameFacts facts; Classification c;
            try { frame = Grab(); c = classifier.Classify(frame, out facts); }
            catch (DeviceException ex) { return Refuse(null, null, Refusal.DeviceError, ex.Message, action, task, false); }
            if (c.Id != ScreenId.Unknown) return Refuse(frame, c, c.Id == ScreenId.Landscape || Catalog.NoTapScreen(c.Id) ? Refusal.NoTapScreen : Refusal.WrongScreen,
                "the red X of an unknown screen is only tapped while the screen is Unknown; it is now " + c.Id + " (" + c.Why + ")", action, task, c.Id != ScreenId.Landscape);
            string why;
            if (nav) why = V.NavCloseCircle(navSlot)(facts);
            else
            {
                why = facts.CloseButtonAt(closeY) ? V.CloseButton(closeY)(facts) : "the round red close button is not at y " + closeY;
                if (why == null && Px.Count(frame, new Rect(Layout.CloseX - 28, closeY - 28, 56, 56), Px.BrightWhite) < CloseCrossWhite) why = "the red circle at y " + closeY + " has no white cross";
            }
            if (why != null) return Refuse(frame, c, Refusal.VerifierFailed, name + ": " + why, action, task, true);
            int pink = Px.Count(frame, rect.Inflate(GemMargin), Px.PinkGem);
            if (pink > GemPixelLimit) return Refuse(frame, c, Refusal.GemRisk, name + " has a pink gem mark on or near it (" + pink + " pixels)", action, task, true);
            return Perform(frame, c, "tap", name, rect.CenterX, rect.CenterY, 0, 0, 0, action, task);
        }

        // ================================================================ swipes

        /// <summary>
        /// Drags inside a corridor (the empty margin of a list or tree). Both ends must lie inside the corridor rectangle, which is
        /// declared safe, so no gem mark can be under the finger.
        /// </summary>
        public InputResult Swipe(Corridor corridor, int x1, int y1, int x2, int y2, int ms, ScreenId expected, string task = null)
        {
            if (corridor == null) throw new ArgumentNullException("corridor");
            InputResult result;
            lock (gate) result = SwipeLocked(corridor, x1, y1, x2, y2, ms, expected, task);
            RaiseEvents();
            return result;
        }

        InputResult SwipeLocked(Corridor corridor, int x1, int y1, int x2, int y2, int ms, ScreenId expected, string task)
        {
            {
                string action = "swipe " + corridor.Name + " " + x1 + "," + y1 + " -> " + x2 + "," + y2 + " " + ms + "ms";
                InputResult r = Begin(action, task);
                if (r != null) return r;
                if (!corridor.BelongsTo(expected)) return Refuse(null, null, Refusal.WrongTarget, corridor.Name + " does not belong to " + expected, action, task, false);
                if (!corridor.Rect.Contains(x1, y1) || !corridor.Rect.Contains(x2, y2))
                    return Refuse(null, null, Refusal.OutsideCorridor, "the drag leaves the corridor " + corridor.Rect, action, task, false);
                if (ms < corridor.MinDragMs)
                    return Refuse(null, null, Refusal.OutsideCorridor, "the drag over " + corridor.Name + " must take at least " + corridor.MinDragMs + " ms (this one takes " + ms + ")", action, task, false);
                // A "swipe" that does not move is a tap at that point; only real taps on verified targets are allowed.
                if (Math.Abs(x2 - x1) + Math.Abs(y2 - y1) < MinSwipePixels)
                    return Refuse(null, null, Refusal.OutsideCorridor, "the drag is shorter than " + MinSwipePixels + " px (a swipe that does not move would be a tap)", action, task, false);

                Frame frame; FrameFacts facts; Classification c;
                try { frame = Grab(); c = classifier.Classify(frame, out facts); }
                catch (DeviceException ex) { return Refuse(null, null, Refusal.DeviceError, ex.Message, action, task, false); }
                string screenProblem = CheckScreen(c, expected, facts);
                if (screenProblem != null) return Refuse(frame, c, ScreenRefusal(c, expected), screenProblem, action, task, true);
                string zone = ZoneHit(c.Id, corridor.Rect, x1, y1, facts, corridor.Name);
                if (zone != null) return Refuse(frame, c, Refusal.ForbiddenZone, corridor.Name + " overlaps the forbidden zone " + zone, action, task, true);
                return Perform(frame, c, "swipe", corridor.Name, x1, y1, x2, y2, ms, action, task);
            }
        }

        /// <summary>
        /// A vertical drag along the corridor's centre line: the finger moves by <paramref name="dy"/> pixels (negative = up, which
        /// scrolls the content forward). The drag starts at <paramref name="startY"/> (default: near the bottom for an upward drag,
        /// near the top for a downward one) and is clamped to stay inside the corridor.
        /// </summary>
        public InputResult DragCorridor(Corridor corridor, int dy, int ms, ScreenId expected, string task = null, int? startY = null)
        {
            if (corridor == null) throw new ArgumentNullException("corridor");
            Rect rect = corridor.Rect;
            int x = rect.CenterX;
            int y1 = startY ?? (dy < 0 ? rect.Bottom - 20 : rect.Y + 20);
            y1 = Math.Max(rect.Y + 2, Math.Min(rect.Bottom - 3, y1));
            int y2 = y1 + dy;
            y2 = Math.Max(rect.Y + 2, Math.Min(rect.Bottom - 3, y2));
            return Swipe(corridor, x, y1, x, y2, ms, expected, task);
        }

        // ================================================================ starting the game

        /// <summary>
        /// The Android package that has input focus: the game (<c>com.hariwn.legendofcivilizations</c>), BlueStacks' home screen
        /// (<c>com.uncube.launcher3</c> on the owner's BlueStacks 5), another app, or null when it cannot be told. Read only: one
        /// <c>dumpsys window</c>, no input.
        /// </summary>
        public string ForegroundApp()
        {
            lock (gate)
            {
                try { return device.ForegroundPackage(); }
                catch (DeviceException) { return null; }
            }
        }

        /// <summary>True for an Android home screen (launcher) package, such as BlueStacks' <c>com.uncube.launcher3</c>.</summary>
        public static bool IsLauncherApp(string package)
        {
            // Known home screens, or a package whose LAST part is a launcher ("...launcher", "...launcher3"). A third-party app that merely has
            // "launcher" in its name ("com.gamelauncher.app") is another app, never covered by Forge Master (0.3.2 review).
            if (string.IsNullOrEmpty(package)) return false;
            if (Array.IndexOf(KnownLaunchers, package.ToLowerInvariant()) >= 0) return true;
            int dot = package.LastIndexOf('.');
            string last = (dot >= 0 ? package.Substring(dot + 1) : package).ToLowerInvariant();
            return last == "launcher" || last == "launcher2" || last == "launcher3";
        }

        /// <summary>Home screen packages: BlueStacks 5 (com.uncube.launcher3, seen live on 2026-11-05), older BlueStacks, AOSP and Pixel.</summary>
        static readonly string[] KnownLaunchers = { "com.uncube.launcher3", "com.bluestacks.launcher", "com.android.launcher3", "com.android.launcher", "com.google.android.apps.nexuslauncher" };

        /// <summary>
        /// Starts the game, but only when the screen shows the launcher or something that is not the game and the game is not in
        /// the foreground already. The caller (Navigator) uses this for the Landscape blocker.
        /// </summary>
        public InputResult LaunchGame(string task = null)
        {
            InputResult result;
            lock (gate) result = LaunchGameLocked(task);
            RaiseEvents();
            return result;
        }

        InputResult LaunchGameLocked(string task)
        {
            {
                const string action = "launch game";
                InputResult r = Begin(action, task);
                if (r != null) return r;
                Frame frame; Classification c;
                try
                {
                    frame = Grab();
                    c = classifier.Classify(frame);
                    if (device.IsGameForeground() && c.Id != ScreenId.Landscape)
                        return Refuse(frame, c, Refusal.NotNeeded, "the game is already in the foreground", action, task, false);
                }
                catch (DeviceException ex) { return Refuse(null, null, Refusal.DeviceError, ex.Message, action, task, false); }
                if (!DryRun) device.LaunchGame();
                var result = new InputResult { Action = action, Sent = !DryRun, Classification = c, Frame = frame };
                Record("launch", "game", c.Id, 0, 0, 0, 0, 0, task);
                return result;
            }
        }

        /// <summary>
        /// Closes the game and starts it again, ONLY while it is in the foreground under a forged-item popup (0.6.18). No tap: the popup's
        /// Sell and Equip are never pressed. The game keeps an undecided item waiting on the anvil when it closes (live 2026-11-11, a crash
        /// mid Auto Forge run), so this lets My stats read the own card while an item waits for it. Anything else on screen is refused.
        /// </summary>
        public InputResult RestartGame(string task = null)
        {
            InputResult result;
            lock (gate) result = RestartGameLocked(task);
            RaiseEvents();
            return result;
        }

        InputResult RestartGameLocked(string task)
        {
            const string action = "restart game";
            InputResult r = Begin(action, task);
            if (r != null) return r;
            Frame frame; Classification c;
            try
            {
                frame = Grab();
                c = classifier.Classify(frame);
                if (c.Id != ScreenId.ForgedItem) return Refuse(frame, c, Refusal.WrongScreen, "the game is restarted only under a forged-item popup (the screen shows " + c.Id + ")", action, task, false);
                if (c.Confidence < ScreenClassifier.Trusted) return Refuse(frame, c, Refusal.LowConfidence, "the forged-item popup is not recognised with confidence", action, task, false);
                if (!device.IsGameForeground()) return Refuse(frame, c, Refusal.WrongScreen, "the game is not in the foreground", action, task, false);
            }
            catch (DeviceException ex) { return Refuse(null, null, Refusal.DeviceError, ex.Message, action, task, false); }
            try
            {
                if (!DryRun) { device.StopGame(); device.LaunchGame(); }
            }
            catch (DeviceException ex) { return Refuse(frame, c, Refusal.DeviceError, ex.Message, action, task, false); }
            Record("restart", "game", c.Id, 0, 0, 0, 0, 0, task);
            return new InputResult { Action = action, Sent = !DryRun, Classification = c, Frame = frame };
        }

        // ================================================================ internals

        InputResult Begin(string action, string task)
        {
            if (task != null && disabled.Contains(task))
                return Refuse(null, null, Refusal.TaskDisabled, "task '" + task + "' is switched off after repeated gem-risk refusals until Resume", action, task, false);
            return null;
        }

        /// <summary>Null when the classification allows the action, otherwise the reason.</summary>
        static string CheckScreen(Classification c, ScreenId expected, FrameFacts facts)
        {
            if (Catalog.NoTapScreen(c.Id)) return "the screen is " + c.Id + " (" + c.Why + "): nothing may be tapped";
            if (c.Id != expected) return "expected " + expected + " but the screen is " + c.Id + " (" + c.Why + ")";
            if (c.Confidence < ScreenClassifier.Trusted) return "the screen looks like " + c.Id + " but only with confidence " + c.Confidence.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            if (facts == null) return "no measurements for the frame";
            return null;
        }

        static Refusal ScreenRefusal(Classification c, ScreenId expected)
        {
            if (Catalog.NoTapScreen(c.Id)) return Refusal.NoTapScreen;
            if (c.Id != expected) return Refusal.WrongScreen;
            return Refusal.LowConfidence;
        }

        /// <summary>The name of the forbidden zone hit by the target rectangle or its tap point, or null.</summary>
        static string ZoneHit(ScreenId screen, Rect rect, int tapX, int tapY, FrameFacts facts, string dragCorridor = null)
        {
            foreach (Zone z in Catalog.Forbidden(screen, facts))
            {
                if (dragCorridor != null && z.DragCorridor == dragCorridor) continue;   // text rows that a slow drag may start on; a tap there is still refused
                if (z.Rect.Intersects(rect) || z.Rect.Contains(tapX, tapY)) return z.Name + " (" + z.Why + ")";
            }
            return null;
        }

        InputResult Perform(Frame frame, Classification c, string kind, string name, int x1, int y1, int x2, int y2, int ms, string action, string task)
        {
            var result = new InputResult { Action = action, Classification = c, Frame = frame };
            try
            {
                if (!DryRun)
                {
                    if (kind == "tap") device.Tap(x1, y1); else device.Swipe(x1, y1, x2, y2, ms);
                    result.Sent = true;
                }
            }
            catch (DeviceException ex) { return Refuse(frame, c, Refusal.DeviceError, ex.Message, action, task, false); }
            Record(kind, name, c.Id, x1, y1, x2, y2, ms, task);
            if (task != null) gemStreak[task] = 0;   // a safe action ends a run of gem-risk refusals
            return result;
        }

        void Record(string kind, string name, ScreenId screen, int x1, int y1, int x2, int y2, int ms, string task)
        {
            intended.Add(new IntendedInput { Kind = kind, Name = name, Screen = screen, X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Ms = ms, Task = task });
            if (intended.Count > 2000) intended.RemoveRange(0, 1000);
        }

        InputResult Refuse(Frame frame, Classification c, Refusal kind, string reason, string action, string task, bool saveFrame)
        {
            var result = new InputResult { Refusal = kind, Reason = reason, Action = action, Classification = c, Frame = frame };
            if (saveFrame && frame != null && SaveDiagnostics) result.DiagnosticFile = SaveDiagnostic(frame, kind, c);
            Log.Warn("SafeInput refused " + action + ": " + kind + ": " + reason);
            if (kind == Refusal.GemRisk && task != null)
            {
                int n;
                gemStreak.TryGetValue(task, out n);
                n++;
                gemStreak[task] = n;
                if (n >= EscalateAfter && disabled.Add(task))
                {
                    string why = n + " gem-risk refusals in a row (" + reason + ")";
                    Log.Error("Task '" + task + "' switched off: " + why);
                    Action<string, string> handler = TaskDisabled;
                    if (handler != null) pendingEvents.Add(() => handler(task, why));
                }
            }
            Action<InputResult> refused = Refused;
            if (refused != null) pendingEvents.Add(() => refused(result));
            return result;
        }

        /// <summary>
        /// Events are raised after the gate is released: a handler that blocks on the UI thread (Dispatcher.Invoke) while the UI thread
        /// waits for the gate (a phone-view tap) would otherwise deadlock.
        /// </summary>
        void RaiseEvents()
        {
            Action[] run;
            lock (gate)
            {
                if (pendingEvents.Count == 0) return;
                run = pendingEvents.ToArray();
                pendingEvents.Clear();
            }
            foreach (Action a in run) { try { a(); } catch (Exception) { } }
        }

        string SaveDiagnostic(Frame frame, Refusal kind, Classification c)
        {
            string folder = DiagnosticsFolder;
            if (folder == null) return null;
            try
            {
                Directory.CreateDirectory(folder);
                string name = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + kind + "-" + (c == null ? "none" : c.Id.ToString()) + ".png";
                string path = Path.Combine(folder, name);
                frame.SavePng(path);
                TrimDiagnostics(folder, path);
                return path;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Runtime.InteropServices.ExternalException)
            {
                Log.Warn("Could not save a diagnostics picture: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Saves a picture of what the app sees (a round that could not start, for example) next to the refusal pictures, under the same caps.
        /// Returns the path, or null when saving is off or failed.
        /// </summary>
        public string SaveFrame(Frame frame, string tag)
        {
            if (frame == null || !SaveDiagnostics) return null;
            string folder = DiagnosticsFolder;
            if (folder == null) return null;
            try
            {
                Directory.CreateDirectory(folder);
                string safe = new string((tag ?? "frame").Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray());
                if (safe.Length > 40) safe = safe.Substring(0, 40);
                string path = Path.Combine(folder, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + safe + ".png");
                frame.SavePng(path);
                TrimDiagnostics(folder, path);
                return path;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Runtime.InteropServices.ExternalException)
            {
                Log.Warn("Could not save a diagnostics picture: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Keeps the diagnostics folder small: at most <see cref="MaxDiagnosticFiles"/> pictures and <see cref="MaxDiagnosticBytes"/> in total
        /// (the folder is part of the exported data, and the transfer helper has size limits). The oldest pictures (by name, which starts with
        /// the time) go first; <paramref name="keep"/>, the picture just saved, never does.
        /// </summary>
        public static void TrimDiagnostics(string folder, string keep)
        {
            try
            {
                var files = new DirectoryInfo(folder).GetFiles("*.png").OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
                long total = files.Sum(f => f.Length);
                int count = files.Count;
                foreach (FileInfo f in files)
                {
                    if (count <= MaxDiagnosticFiles && total <= MaxDiagnosticBytes) break;
                    if (keep != null && string.Equals(f.FullName, Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase)) continue;
                    try { long length = f.Length; f.Delete(); total -= length; count--; } catch (IOException) { }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Log.Warn("Could not trim the diagnostics folder: " + ex.Message); }
        }
    }
}
