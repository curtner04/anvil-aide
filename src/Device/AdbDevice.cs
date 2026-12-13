using System;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Device
{
    /// <summary>How the last screenshot was taken, for diagnostics and the connection check.</summary>
    public sealed class CaptureInfo
    {
        /// <summary>Size of the image the device returned, before any scaling.</summary>
        public int RawWidth, RawHeight;
        /// <summary>"raw" (screencap header + RGBA, the fast path) or "png" (screencap -p fallback).</summary>
        public string Method = "";
        public long Milliseconds;
        /// <summary>True when the capture was a portrait 9:16 frame and was normalised to 1080x1920.</summary>
        public bool Normalised;
    }

    /// <summary>
    /// <see cref="IDevice"/> over adb. Created read-only by default: Capture, Shell (observation commands only)
    /// and IsGameForeground work, while Tap, Swipe, Key, LaunchGame and any other shell command throw. Only the
    /// future input gate passes <c>allowInput: true</c>.
    /// </summary>
    public sealed class AdbDevice : IDevice
    {
        public const string GamePackage = "com.hariwn.legendofcivilizations";

        readonly AdbClient client;
        readonly bool allowInput;
        double scale = 1.0;          // device pixels per reference pixel
        bool scaleKnown;             // a screenshot has been taken, so `scale` is real
        bool preferPng;              // raw screencap failed recently: use -p for a while
        int pngCaptures;

        public AdbDevice(AdbClient client, bool allowInput = false)
        {
            this.client = client;
            this.allowInput = allowInput;
        }

        public AdbClient Client { get { return client; } }
        public bool AllowInput { get { return allowInput; } }
        public CaptureInfo LastCapture { get; private set; }

        // ---------------------------------------------------------------- capture

        public Frame Capture()
        {
            var watch = Stopwatch.StartNew();
            Frame frame = null;
            string method = "raw";
            string failure = "";
            bool triedRaw = !preferPng;

            if (triedRaw)
            {
                AdbResult r = client.ExecOut("screencap");
                if (r.Ok)
                {
                    try { frame = Frame.FromRaw(r.Output); }
                    catch (UnsupportedFrameException ex) { failure = ex.Message; }
                }
                else failure = Describe(r);
            }
            if (frame == null)
            {
                method = "png";
                AdbResult r = client.ExecOut("screencap -p");
                if (!r.Ok) throw new DeviceException("Could not take a screenshot: " + Describe(r) + (failure.Length > 0 ? " (raw capture: " + failure + ")" : ""));
                try { frame = Frame.FromPngBytes(r.Output); }
                catch (UnsupportedFrameException ex) { throw new DeviceException("Could not read the screenshot: " + ex.Message); }
                if (triedRaw)
                {
                    // The fast path failed: stay on PNG for a while, then try raw again.
                    preferPng = true; pngCaptures = 0;
                    Log.Warn("Raw screencap failed (" + failure + "); using PNG captures for a while.");
                }
                else if (++pngCaptures >= 20) preferPng = false;
            }

            var info = new CaptureInfo { RawWidth = frame.Width, RawHeight = frame.Height, Method = method };
            Frame normalised;
            if (frame.TryNormalise(out normalised))
            {
                scale = frame.Width / (double)Frame.RefWidth;
                info.Normalised = true;
                frame = normalised;
            }
            else scale = 1.0;
            scaleKnown = true;
            info.Milliseconds = watch.ElapsedMilliseconds;
            LastCapture = info;
            return frame;
        }

        static string Describe(AdbResult r)
        {
            if (r.TimedOut) return "adb timed out.";
            string text = r.Error.Length > 0 ? r.Error : r.Text;
            return text.Length > 0 ? text : "adb exited with code " + r.ExitCode.ToString(CultureInfo.InvariantCulture) + ".";
        }

        // ---------------------------------------------------------------- input

        void RequireInput(string what)
        {
            if (!allowInput) throw new InvalidOperationException("This device connection is read-only; " + what + " is not allowed.");
        }

        int Dev(int v)
        {
            // Coordinates are reference pixels (1080x1920); until a screenshot has been taken the device size, and so the scale, is unknown.
            if (!scaleKnown) throw new InvalidOperationException("Take a screenshot before sending input: the screen size is not known yet.");
            return (int)Math.Round(v * scale);
        }

        public void Tap(int x, int y)
        {
            RequireInput("tap");
            Input("input tap " + Dev(x) + " " + Dev(y));
        }

        public void Swipe(int x1, int y1, int x2, int y2, int ms)
        {
            RequireInput("swipe");
            if (ms < 1) ms = 1;
            Input("input swipe " + Dev(x1) + " " + Dev(y1) + " " + Dev(x2) + " " + Dev(y2) + " " + ms);
        }

        public void Key(int code)
        {
            RequireInput("key press");
            Input("input keyevent " + code);
        }

        void Input(string command)
        {
            AdbResult r = client.Run(new[] { "shell", command }, AdbClient.QuickTimeoutMs + 4000);
            if (!r.Ok) throw new DeviceException("Input failed: " + Describe(r));
        }

        public string Shell(string cmd)
        {
            if (!IsObservationCommand(cmd)) RequireInput("shell command \"" + cmd + "\"");
            AdbResult r = client.Run(new[] { "shell", cmd }, AdbClient.QuickTimeoutMs);
            if (!r.Ok) throw new DeviceException("Shell command failed: " + Describe(r));
            return r.Text;
        }

        // Commands that only read state. "wm size" and "wm density" are exact because "wm size 480x800" changes the screen.
        static readonly string[] ObservationStarts = { "dumpsys window", "dumpsys activity activities", "dumpsys activity top", "getprop", "pidof" };
        static readonly string[] ObservationExact = { "wm size", "wm density" };
        static readonly string[] ObservationFilters = { "grep", "head", "tail" };

        /// <summary>
        /// True for commands that only read state: dumpsys window/activity, getprop, pidof, wm size/density,
        /// optionally piped through grep/head/tail, with no redirection, chaining or substitution.
        /// Read-only connections may run these and nothing else.
        /// </summary>
        public static bool IsObservationCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return false;
            if (cmd.IndexOfAny(new[] { ';', '&', '`', '$', '>', '<', '\n', '\r', '(' }) >= 0) return false;
            string[] parts = cmd.Split('|');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                string[] starts = i == 0 ? ObservationStarts : ObservationFilters;
                bool ok = false;
                foreach (string allowed in starts)
                    if (p == allowed || p.StartsWith(allowed + " ", StringComparison.Ordinal)) { ok = true; break; }
                if (!ok && i == 0) ok = Array.IndexOf(ObservationExact, p) >= 0;
                if (!ok) return false;
            }
            return true;
        }

        // ---------------------------------------------------------------- game state

        static readonly Regex FocusPattern = new Regex(@"mCurrentFocus=Window\{[0-9a-fA-F]+ \S+ ([\w.]+)(?:/([\w.$]+))?\}", RegexOptions.CultureInvariant);

        /// <summary>Reads the focused package and activity from `dumpsys window` output. Returns false when no focus line is present.</summary>
        public static bool TryParseFocus(string dump, out string package, out string activity)
        {
            package = activity = null;
            if (dump == null) return false;
            Match m = FocusPattern.Match(dump);
            if (!m.Success) return false;
            package = m.Groups[1].Value;
            activity = m.Groups[2].Success ? m.Groups[2].Value : "";
            return true;
        }

        public bool IsGameForeground() { return ForegroundPackage() == GamePackage; }

        /// <summary>The focused package from one read-only <c>dumpsys window</c> (on the observation allowlist), or null.</summary>
        public string ForegroundPackage()
        {
            string package, activity;
            return TryParseFocus(Shell("dumpsys window | grep mCurrentFocus"), out package, out activity) ? package : null;
        }

        public void LaunchGame()
        {
            RequireInput("launching the game");
            Input("monkey -p " + GamePackage + " -c android.intent.category.LAUNCHER 1");
        }

        public void StopGame()
        {
            RequireInput("closing the game");
            Input("am force-stop " + GamePackage);
        }
    }
}
