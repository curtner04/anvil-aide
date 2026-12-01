using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Vision;

namespace AnvilAide.Teach
{
    /// <summary>One finger touch you made while recording, in reference-frame pixels (1080x1920).</summary>
    public sealed class Touch
    {
        /// <summary>"tap", "swipe" or "hold" (a long press, which is never taught).</summary>
        public string Kind = "tap";
        public int X, Y, X2, Y2;
        public DateTime DownUtc, UpUtc;
        public int Ms { get { return (int)Math.Max(0, (UpUtc - DownUtc).TotalMilliseconds); } }
        public override string ToString() { return Kind + " " + X + "," + Y + (Kind == "swipe" ? " to " + X2 + "," + Y2 : "") + " (" + Ms + " ms)"; }
    }

    /// <summary>What a touch device reports, read once from <c>getevent -lp</c>, <c>wm size</c> and <c>dumpsys input</c>.</summary>
    public sealed class TouchGeometry
    {
        /// <summary>The touch device (for example /dev/input/event2).</summary>
        public string Device = "";
        public int MaxX, MaxY;
        /// <summary>The display's natural size (wm size).</summary>
        public int Width, Height;
        /// <summary>0, 1, 2 or 3: the display rotation in quarter turns (SurfaceOrientation).</summary>
        public int Rotation;

        public bool Valid { get { return Device.Length > 0 && MaxX > 0 && MaxY > 0 && Width > 0 && Height > 0; } }

        static readonly Regex AddDevice = new Regex(@"^add device \d+:\s*(\S+)", RegexOptions.Compiled);
        static readonly Regex Axis = new Regex(@"(ABS_MT_POSITION_X|ABS_MT_POSITION_Y)\s*:.*?max\s+(\d+)", RegexOptions.Compiled);

        /// <summary>Reads the first device that reports multi-touch positions.</summary>
        public static TouchGeometry Parse(string geteventLp, string wmSize, string dumpsysInput)
        {
            var g = new TouchGeometry();
            string device = null;
            int mx = 0, my = 0;
            foreach (string raw in (geteventLp ?? "").Split('\n'))
            {
                string line = raw.Trim();
                Match a = AddDevice.Match(line);
                if (a.Success)
                {
                    if (device != null && mx > 0 && my > 0) break;
                    device = a.Groups[1].Value; mx = my = 0;
                    continue;
                }
                Match m = Axis.Match(line);
                if (m.Success && device != null)
                {
                    int v = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    if (m.Groups[1].Value.EndsWith("X")) mx = v; else my = v;
                }
            }
            if (device != null && mx > 0 && my > 0) { g.Device = device; g.MaxX = mx; g.MaxY = my; }

            // "Physical size: 1080x1920", and an "Override size" wins when present.
            Match size = null;
            foreach (Match s in Regex.Matches(wmSize ?? "", @"(Physical|Override) size:\s*(\d+)x(\d+)"))
                if (size == null || s.Groups[1].Value == "Override") size = s;
            if (size != null)
            {
                g.Width = int.Parse(size.Groups[2].Value, CultureInfo.InvariantCulture);
                g.Height = int.Parse(size.Groups[3].Value, CultureInfo.InvariantCulture);
            }
            Match rot = Regex.Match(dumpsysInput ?? "", @"SurfaceOrientation:\s*(\d)");
            g.Rotation = rot.Success ? int.Parse(rot.Groups[1].Value, CultureInfo.InvariantCulture) % 4 : 0;
            return g;
        }

        /// <summary>
        /// A raw touch position in reference-frame pixels, rotated like Android's touch mapper. False when the screen is not
        /// portrait 9:16 (the BlueStacks launcher, a landscape app): such touches are not part of the game.
        /// </summary>
        public bool ToReference(int rawX, int rawY, out int x, out int y)
        {
            x = y = 0;
            if (!Valid) return false;
            double nx = rawX * (double)Width / (MaxX + 1), ny = rawY * (double)Height / (MaxY + 1);
            double sx, sy, w, h;
            switch (Rotation)
            {
                case 1: sx = ny; sy = Width - nx; w = Height; h = Width; break;
                case 2: sx = Width - nx; sy = Height - ny; w = Width; h = Height; break;
                case 3: sx = Height - ny; sy = nx; w = Height; h = Width; break;
                default: sx = nx; sy = ny; w = Width; h = Height; break;
            }
            if (h <= w || Math.Abs(w / h - 9.0 / 16.0) > 0.02) return false;
            x = (int)Math.Round(Math.Max(0, Math.Min(w - 1, sx)) * Frame.RefWidth / w);
            y = (int)Math.Round(Math.Max(0, Math.Min(h - 1, sy)) * Frame.RefHeight / h);
            return true;
        }
    }

    /// <summary>
    /// Turns <c>getevent -lt</c> lines into touches (the first finger only: the game has no two-finger gestures). A touch
    /// moving less than <see cref="TapSlop"/> is a tap, or a hold from <see cref="HoldMs"/>; more is a swipe.
    /// <para>
    /// getevent prints the device before each event (<c>/dev/input/event4: EV_ABS ...</c>) only when it watches every device; when it is
    /// given one device, as <see cref="AdbTouchSource"/> does, the lines have no device at all. Both forms are read (before 2026-11-30 the
    /// lines without a device were all ignored, so every recording "caught no touches"). Both multi-touch protocols are read: B (a
    /// tracking id, ffffffff on lift) and A (every contact is resent in each report, closed by SYN_MT_REPORT, and a report with no
    /// contact is the lift), which BlueStacks' virtual touch screen may use for mouse clicks.
    /// </para>
    /// </summary>
    public sealed class GeteventParser
    {
        public const int TapSlop = 30, HoldMs = 800;
        static readonly Regex Line = new Regex(@"^\[\s*[\d.]+\]\s*(?:(\S+):\s+)?(EV_\w+)\s+(\w+)\s+(\w+)", RegexOptions.Compiled);

        readonly TouchGeometry geometry;
        int rawX = -1, rawY = -1;
        bool down, wasDown, upPending;
        int startX, startY, lastX, lastY;
        bool startKnown;
        DateTime downUtc;
        // Protocol A: SYN_MT_REPORT has been seen, and whether this report carried a contact.
        bool protocolA, contactInReport;

        public GeteventParser(TouchGeometry geometry) { this.geometry = geometry; }

        /// <summary>Feeds one line read at <paramref name="arrivalUtc"/>; returns a finished touch or null.</summary>
        public Touch Feed(string line, DateTime arrivalUtc)
        {
            Match m = Line.Match((line ?? "").Trim());
            if (!m.Success) return null;
            string device = m.Groups[1].Success ? m.Groups[1].Value : "";
            if (device.Length > 0 && geometry.Device.Length > 0 && device != geometry.Device) return null;
            string type = m.Groups[2].Value, code = m.Groups[3].Value, value = m.Groups[4].Value;
            switch (type)
            {
                case "EV_ABS":
                    if (code == "ABS_MT_POSITION_X" || code == "ABS_X") { rawX = Hex(value); contactInReport = true; }
                    else if (code == "ABS_MT_POSITION_Y" || code == "ABS_Y") { rawY = Hex(value); contactInReport = true; }
                    else if (code == "ABS_MT_TRACKING_ID") { if (value == "ffffffff") upPending = true; else { down = true; contactInReport = true; } }
                    break;
                case "EV_KEY":
                    if (code == "BTN_TOUCH") { if (value == "DOWN") down = true; else if (value == "UP") upPending = true; }
                    break;
                case "EV_SYN":
                    if (code == "SYN_MT_REPORT") protocolA = true;
                    else if (code == "SYN_REPORT")
                    {
                        if (protocolA)
                        {
                            if (contactInReport) { if (!upPending) down = true; }
                            else if (wasDown || down) upPending = true;
                        }
                        contactInReport = false;
                        return Report(arrivalUtc);
                    }
                    break;
            }
            return null;
        }

        Touch Report(DateTime utc)
        {
            if (down && !wasDown && !upPending)
            {
                wasDown = true;
                downUtc = utc;
                startKnown = rawX >= 0 && rawY >= 0 && geometry.ToReference(rawX, rawY, out startX, out startY);
                lastX = startX; lastY = startY;
                return null;
            }
            if (wasDown && !upPending)
            {
                int x, y;
                if (rawX >= 0 && rawY >= 0 && geometry.ToReference(rawX, rawY, out x, out y))
                {
                    if (!startKnown) { startX = x; startY = y; startKnown = true; }
                    lastX = x; lastY = y;
                }
                return null;
            }
            if (upPending)
            {
                bool had = wasDown && startKnown;
                down = wasDown = upPending = false;
                if (!had) return null;
                var t = new Touch { X = startX, Y = startY, X2 = lastX, Y2 = lastY, DownUtc = downUtc, UpUtc = utc };
                double moved = Math.Sqrt((lastX - startX) * (double)(lastX - startX) + (lastY - startY) * (double)(lastY - startY));
                t.Kind = moved >= TapSlop ? "swipe" : t.Ms >= HoldMs ? "hold" : "tap";
                return t;
            }
            return null;
        }

        static int Hex(string v)
        {
            int n;
            return int.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n) ? n : -1;
        }
    }

    /// <summary>Where recorded touches come from (adb's getevent on the real instance, a script in tests).</summary>
    public interface ITouchSource : IDisposable
    {
        /// <summary>Starts reading; returns null when it works, else a sentence.</summary>
        string Start();
        /// <summary>The touches finished since the last call.</summary>
        List<Touch> Take();
    }

    /// <summary>
    /// Reads your touches with <c>adb exec-out getevent -lt</c> on its own adb process. It only reads: nothing is ever
    /// written to the device from here.
    /// </summary>
    public sealed class AdbTouchSource : ITouchSource
    {
        readonly AdbClient client;
        readonly IClock clock;
        readonly List<Touch> done = new List<Touch>();
        Process process;
        GeteventParser parser;
        int lines, touchCount;
        public TouchGeometry Geometry { get; private set; }

        public AdbTouchSource(AdbClient client, IClock clock = null)
        {
            this.client = client;
            this.clock = clock ?? SystemClock.Instance;
        }

        public string Start()
        {
            AdbResult lp = client.Run(new[] { "shell", "getevent -lp" }, AdbClient.QuickTimeoutMs);
            AdbResult wm = client.Run(new[] { "shell", "wm size" }, AdbClient.QuickTimeoutMs);
            AdbResult input = client.Run(new[] { "shell", "dumpsys input | grep SurfaceOrientation" }, AdbClient.QuickTimeoutMs);
            Geometry = TouchGeometry.Parse(lp.Text, wm.Text, input.Text);
            if (!Geometry.Valid) return "I could not find the touch screen in BlueStacks (getevent showed no touch device), so touches cannot be recorded.";
            parser = new GeteventParser(Geometry);
            var psi = new ProcessStartInfo(client.AdbPath, AdbClient.JoinArguments(new[] { "-P", client.ServerPort.ToString(CultureInfo.InvariantCulture), "-s", client.Serial, "exec-out", "getevent", "-lt", Geometry.Device }))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            process.OutputDataReceived += (s, e) =>
            {
                if (e.Data == null) return;
                Touch t;
                lock (done)
                {
                    lines++;
                    t = parser.Feed(e.Data, clock.UtcNow);
                    if (t != null) { done.Add(t); touchCount++; }
                }
            };
            process.ErrorDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Log.Warn("getevent: " + e.Data); };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            Log.Info("Recording touches from " + Geometry.Device + " (" + Geometry.MaxX + "x" + Geometry.MaxY + " on " + Geometry.Width + "x" + Geometry.Height + ", rotation " + Geometry.Rotation + ").");
            return null;
        }

        public List<Touch> Take()
        {
            lock (done)
            {
                var list = new List<Touch>(done);
                done.Clear();
                if (process != null && process.HasExited && list.Count == 0) Log.Warn("getevent stopped (exit " + process.ExitCode + ").");
                return list;
            }
        }

        public void Dispose()
        {
            Process p = Interlocked.Exchange(ref process, null);
            if (p == null) return;
            lock (done) Log.Info("getevent sent " + lines + " line" + (lines == 1 ? "" : "s") + ", read as " + touchCount + " touch" + (touchCount == 1 ? "" : "es") + ".");
            try { if (!p.HasExited) p.Kill(); } catch (Exception) { }
            try { p.Dispose(); } catch (Exception) { }
        }
    }

    /// <summary>Touches given by a test.</summary>
    public sealed class ScriptedTouchSource : ITouchSource
    {
        public readonly List<Touch> Pending = new List<Touch>();
        public string Problem;
        public bool Disposed;
        public string Start() { return Problem; }
        public List<Touch> Take() { lock (Pending) { var l = new List<Touch>(Pending); Pending.Clear(); return l; } }
        public void Add(Touch t) { lock (Pending) Pending.Add(t); }
        public void Dispose() { Disposed = true; }
    }
}
