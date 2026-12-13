using System;
using System.Collections.Generic;
using AnvilAide.Vision;

namespace AnvilAide.Device
{
    /// <summary>
    /// A scripted device for tests and dry runs. Capture() returns frames from a queue (the last one repeats),
    /// and every input is recorded instead of being sent anywhere, so tests can assert exactly what the app
    /// would have tapped. <see cref="OnInput"/> lets a test change the screen in response to a tap.
    /// </summary>
    public sealed class FakeDevice : IDevice
    {
        readonly Queue<Frame> frames = new Queue<Frame>();
        Frame current;

        /// <summary>Every call that would reach the device, in order: "tap 540 960", "swipe 930 1200 930 800 2000", "key 4", "shell ...", "launch".</summary>
        public readonly List<string> Inputs = new List<string>();

        /// <summary>Number of Capture() calls.</summary>
        public int Captures;

        /// <summary>What IsGameForeground() reports.</summary>
        public bool GameForeground = true;

        /// <summary>Replies for Shell(): exact command to output. Unknown commands return "".</summary>
        public readonly Dictionary<string, string> ShellReplies = new Dictionary<string, string>();

        /// <summary>Called with each recorded input line after it is recorded.</summary>
        public Action<string> OnInput;

        public FakeDevice() { }

        public FakeDevice(params Frame[] script)
        {
            foreach (Frame f in script) Enqueue(f);
        }

        /// <summary>Builds a device from fixture PNG files.</summary>
        public static FakeDevice FromFiles(params string[] pngPaths)
        {
            var device = new FakeDevice();
            foreach (string path in pngPaths) device.Enqueue(Frame.FromPng(path));
            return device;
        }

        /// <summary>Adds a frame after the ones already queued.</summary>
        public void Enqueue(Frame frame)
        {
            frames.Enqueue(frame);
        }

        /// <summary>Replaces the screen immediately and drops any queued frames.</summary>
        public void SetFrame(Frame frame)
        {
            frames.Clear();
            current = frame;
        }

        public Frame Capture()
        {
            Captures++;
            if (frames.Count > 0) current = frames.Dequeue();
            if (current == null) throw new DeviceException("The fake device has no frames to return.");
            return current;
        }

        public void Tap(int x, int y) { Record("tap " + x + " " + y); }
        public void Swipe(int x1, int y1, int x2, int y2, int ms) { Record("swipe " + x1 + " " + y1 + " " + x2 + " " + y2 + " " + ms); }
        public void Key(int code) { Record("key " + code); }
        public void LaunchGame() { Record("launch"); }
        public void StopGame() { Record("stop"); }

        public string Shell(string cmd)
        {
            Record("shell " + cmd);
            string reply;
            return ShellReplies.TryGetValue(cmd, out reply) ? reply : "";
        }

        public bool IsGameForeground() { return GameForeground; }

        /// <summary>What ForegroundPackage() reports when set; otherwise a focus line in <see cref="ShellReplies"/> under the dumpsys command
        /// decides, else null (cannot be told). <see cref="GameForeground"/> is deliberately NOT used: older tests leave it true on a launcher frame.</summary>
        public string Foreground;
        /// <summary>ForegroundPackage() calls. A read, so it is NOT recorded in <see cref="Inputs"/>.</summary>
        public int ForegroundReads;

        /// <summary>The line <see cref="OnInput"/> gets for a <see cref="ForegroundPackage"/> read (it is not added to <see cref="Inputs"/>).</summary>
        public const string ForegroundReadLine = "read dumpsys window | grep mCurrentFocus";

        public string ForegroundPackage()
        {
            ForegroundReads++;
            if (OnInput != null) OnInput(ForegroundReadLine);   // tests may react to the read (or make it fail); it is not an input
            if (Foreground != null) return Foreground;
            string reply, package, activity;
            if (ShellReplies.TryGetValue("dumpsys window | grep mCurrentFocus", out reply)) return AdbDevice.TryParseFocus(reply, out package, out activity) ? package : null;
            return null;   // not told: "cannot be told", so code under test falls back to the screen (older tests never set a focus)
        }

        /// <summary>The recorded taps as (x, y) pairs, for assertions.</summary>
        public List<int[]> Taps()
        {
            var taps = new List<int[]>();
            foreach (string line in Inputs)
            {
                if (!line.StartsWith("tap ", StringComparison.Ordinal)) continue;
                string[] p = line.Split(' ');
                taps.Add(new[] { int.Parse(p[1]), int.Parse(p[2]) });
            }
            return taps;
        }

        void Record(string line)
        {
            Inputs.Add(line);
            var handler = OnInput;
            if (handler != null) handler(line);
        }
    }
}
