using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Vision;

public static partial class Tests
{
    static int checks;
    static readonly List<string> failures = new List<string>();
    static string project, captures, scroll, scratch;

    static void Check(bool ok, string message)
    {
        checks++;
        if (ok) Console.WriteLine("PASS " + message);
        else { failures.Add(message); Console.WriteLine("FAIL " + message); }
    }

    static void Equal<T>(T expected, T actual, string message)
    {
        bool ok = EqualityComparer<T>.Default.Equals(expected, actual);
        Check(ok, ok ? message : message + " (expected " + expected + ", got " + actual + ")");
    }

    static void Near(double expected, double actual, double tolerance, string message)
    {
        bool ok = Math.Abs(expected - actual) <= tolerance;
        Check(ok, ok ? message : message + " (expected " + expected + " +/- " + tolerance + ", got " + actual + ")");
    }

    static void Throws<T>(Action action, string message) where T : Exception
    {
        bool threw = false;
        try { action(); } catch (T) { threw = true; }
        Check(threw, message);
    }

    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].StartsWith("--probe", StringComparison.Ordinal)) return Probe(args);
        // AdbClient always starts with "-P <port>": the tests use this very exe as a stand-in for adb (see FakeAdb).
        if (args.Length > 2 && args[0] == "-P") return FakeAdb(args);
        // Tests run from build\ (AnvilAide.Tests.exe); the project root is its parent unless given.
        project = args.Length > 0 ? args[0] : Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
        captures = Path.Combine(project, "research", "captures");
        scroll = Path.Combine(project, "research", "scroll");
        scratch = Path.Combine(project, "build", "test-scratch-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(scratch);
        Paths.UseRoot(Path.Combine(scratch, "data"));
        Log.Configure(Paths.Logs);
        var watch = Stopwatch.StartNew();
        try
        {
            // Every method marked [TestGroup] in the partial class is a group, so a new area only adds a
            // tests\Tests.<Area>.cs file. Foundation groups keep their original order; the rest follow by name.
            string[] first = { "CoreTests", "ParseTests", "FrameTests", "PixelTests", "RegistrationTests", "OcrTests", "ConfigTests", "DeviceTests" };
            var groups = typeof(Tests).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                .Where(m => m.IsDefined(typeof(TestGroupAttribute), false) && m.GetParameters().Length == 0 && m.ReturnType == typeof(void))
                .OrderBy(m => Array.IndexOf(first, m.Name) is int i && i >= 0 ? i : first.Length)
                .ThenBy(m => m.Name, StringComparer.Ordinal).ToList();
            string only = Environment.GetEnvironmentVariable("AA_TEST_GROUP");
            foreach (var m in groups)
            {
                if (!string.IsNullOrEmpty(only) && m.Name.IndexOf(only, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var method = m;
                RunGroup(((TestGroupAttribute)m.GetCustomAttributes(typeof(TestGroupAttribute), false)[0]).Name ?? m.Name, () =>
                {
                    try { method.Invoke(null, null); }
                    catch (System.Reflection.TargetInvocationException tie) when (tie.InnerException != null)
                    { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(tie.InnerException).Throw(); }
                });
            }
        }
        finally
        {
            Log.Configure(null);
            try { Directory.Delete(scratch, true); } catch (IOException) { }
        }
        Console.WriteLine();
        Console.WriteLine(checks + " checks, " + failures.Count + " failed, " + watch.ElapsedMilliseconds + " ms.");
        foreach (string f in failures) Console.WriteLine("  FAILED: " + f);
        return failures.Count == 0 ? 0 : 1;
    }

    static void RunGroup(string name, Action group)
    {
        Console.WriteLine("== " + name);
        try { group(); }
        catch (Exception ex)
        {
            failures.Add(name + ": " + ex.GetType().Name + ": " + ex.Message);
            Console.WriteLine("FAIL " + name + " crashed: " + ex);
        }
    }

    /// <summary>
    /// A stand-in for adb.exe so AdbClient and AdbDevice can be tested with real processes and pipes, without an emulator.
    /// The last argument picks the behaviour; every call is appended to the file named by AA_FAKE_ADB_LOG.
    /// </summary>
    static int FakeAdb(string[] a)
    {
        string log = Environment.GetEnvironmentVariable("AA_FAKE_ADB_LOG");
        if (!string.IsNullOrEmpty(log)) File.AppendAllText(log, string.Join(" ", a) + "\n");
        string last = a[a.Length - 1];
        using (Stream stdout = Console.OpenStandardOutput())
        {
            Action<byte[]> write = bytes => { stdout.Write(bytes, 0, bytes.Length); stdout.Flush(); };
            if (a.Contains("get-state"))
            {
                write(System.Text.Encoding.ASCII.GetBytes((Environment.GetEnvironmentVariable("AA_FAKE_ADB_STATE") ?? "device") + "\r\n"));
                return 0;
            }
            switch (last)
            {
                case "fake-binary":
                    {
                        // Every byte value, including CR LF pairs, 0x1A and NUL, about 1 MB: it must arrive untouched.
                        var chunk = new byte[256 * 4];
                        for (int i = 0; i < chunk.Length; i++) chunk[i] = (byte)(i % 256);
                        for (int i = 0; i < 1024; i++) write(chunk);
                        return 0;
                    }
                case "fake-sleep": System.Threading.Thread.Sleep(60000); return 0;
                case "fake-fail": Console.Error.WriteLine("device offline"); return 3;
                case "screencap": write(File.ReadAllBytes(Environment.GetEnvironmentVariable("AA_FAKE_ADB_RAW"))); return 0;
                case "screencap -p": write(File.ReadAllBytes(Environment.GetEnvironmentVariable("AA_FAKE_ADB_PNG"))); return 0;
                default: return 0;
            }
        }
    }

    // Developer probes (not part of the test run):
    //   --probe-ocr <png> <x> <y> <w> <h> [upscale] [none|invert|white]
    //   --probe-shift <pngA> <pngB> <predicted> <window>
    static int Probe(string[] a)
    {
        if (a[0] == "--probe-ocr")
        {
            Frame f = Frame.FromPng(a[1]).Normalise();
            var rect = new Rect(int.Parse(a[2]), int.Parse(a[3]), int.Parse(a[4]), int.Parse(a[5]));
            int up = a.Length > 6 ? int.Parse(a[6]) : 2;
            OcrPreprocess pre = a.Length > 7 && a[7] == "invert" ? OcrPreprocess.Invert : a.Length > 7 && a[7] == "white" ? OcrPreprocess.WhiteTextOnDark : OcrPreprocess.None;
            var ocr = new WindowsOcr();
            var sw = Stopwatch.StartNew();
            OcrLine[] lines = ocr.Read(f, rect, up, pre);
            Console.WriteLine(sw.ElapsedMilliseconds + " ms, " + lines.Length + " lines");
            foreach (OcrLine l in lines) Console.WriteLine("  '" + l.Text + "' " + l.Rect);
            return 0;
        }
        if (a[0] == "--probe-shift")
        {
            Frame x = Frame.FromPng(a[1]), y = Frame.FromPng(a[2]);
            var view = new Rect(150, 190, 780, 1390);
            var sw = Stopwatch.StartNew();
            ShiftResult r = Registration.VerticalShift(x, y, view, int.Parse(a[3]), int.Parse(a[4]));
            Console.WriteLine(sw.ElapsedMilliseconds + " ms: shift " + r.Shift + " error " + r.Error.ToString("F2") + " margin " + r.Margin.ToString("F2") + " confident " + r.Confident);
            return 0;
        }
        if (a[0] == "--probe-mount-shifts" || a[0] == "--probe-pet-shifts")
        {
            // --probe-mount-shifts|--probe-pet-shifts <png> <png> ...: the grid's shift candidates between each frame and the next, and the tiles on each frame.
            bool pets = a[0] == "--probe-pet-shifts";
            Frame prev = null;
            for (int i = 1; i < a.Length; i++)
            {
                Frame f = Frame.FromPng(a[i]);
                string name = Path.GetFileName(a[i]);
                int tiles = (pets ? AnvilAide.Game.Readers.PetTiles(f) : AnvilAide.Game.Readers.MountTiles(f)).Count;
                if (prev == null) Console.WriteLine(name + ": " + tiles + " tiles");
                else
                {
                    AnvilAide.Game.GridShift s = pets ? AnvilAide.Game.Readers.PetGridShifts(prev, f) : AnvilAide.Game.Readers.MountGridShifts(prev, f);
                    bool still = pets ? AnvilAide.Game.Readers.PetGridStill(prev, f) : AnvilAide.Game.Readers.MountGridStill(prev, f);
                    Console.WriteLine(name + ": " + tiles + " tiles, still " + still + ", shift " + (s == null ? "none" : s.ToString()));
                }
                prev = f;
            }
            return 0;
        }
        if (a[0] == "--probe-classify")
        {
            // --probe-classify <png> ...: the screen each frame is classified as, the front waiting card's left edge, and the Home crown and hammer readings.
            var ocr = new WindowsOcr();
            var cls = new AnvilAide.Game.ScreenClassifier(ocr);
            for (int i = 1; i < a.Length; i++)
            {
                Frame f = Frame.FromPng(a[i]).Normalise();
                AnvilAide.Game.FrameFacts facts;
                AnvilAide.Game.Classification c = cls.Classify(f, out facts);
                AnvilAide.Game.CrownsInfo crowns = AnvilAide.Game.Readers.HomeCrowns(f, ocr);
                AnvilAide.Game.HammerInfo hammers = AnvilAide.Game.Readers.Hammers(f, ocr);
                Console.WriteLine(Path.GetFileName(a[i]) + ": " + c.Id + " (" + c.Confidence.ToString("F2") + ") waiting " + c.ItemWaiting + ", card left " + AnvilAide.Game.ScreenClassifier.WaitingCardLeft(facts)
                    + "; crowns " + crowns.Crowns + " (" + string.Join("; ", crowns.Notes) + "); hammers " + hammers.Count + " (" + string.Join("; ", hammers.Notes) + ")");
            }
            return 0;
        }
        if (a[0] == "--probe-dark")
        {
            // --probe-dark <png> <x> <y> <w> <h>: the dark-ink line readings (mask alone and behind a context word).
            Frame f = Frame.FromPng(a[1]).Normalise();
            var rect = new Rect(int.Parse(a[2]), int.Parse(a[3]), int.Parse(a[4]), int.Parse(a[5]));
            Console.WriteLine("header words: " + AnvilAide.Game.Readers.HeaderWords(f, rect));
            foreach (string t in AnvilAide.Game.WhiteNumbers.ReadLineReadings(new WindowsOcr(), f, rect, AnvilAide.Game.WhiteNumbers.DarkInk)) Console.WriteLine("  '" + t + "'");
            return 0;
        }
        if (a[0] == "--probe-clan")
        {
            // Reads clan member pages (pngs) with the real reader and prints each page and the merged list.
            var ocr = new WindowsOcr();
            var pages = new List<AnvilAide.Game.ClanMembersInfo>();
            for (int i = 1; i < a.Length; i++)
            {
                AnvilAide.Game.ClanMembersInfo p = AnvilAide.Game.Readers.ClanMembers(Frame.FromPng(a[i]).Normalise(), ocr);
                pages.Add(p);
                Console.WriteLine(Path.GetFileName(a[i]) + ": count " + p.MemberCount + " end " + p.ReachedEnd + " skipped " + p.SkippedRows + " conf " + p.Confidence.ToString("F2"));
                foreach (AnvilAide.Game.ClanMemberRow r in p.Rows) Console.WriteLine("  " + r.Name + " | " + r.Role + " | " + r.Power + " | " + r.LastActiveText + (r.HeaderAbove ? " | header above" : "") + " | y " + r.Rect.Y);
            }
            AnvilAide.Game.ClanMembersInfo m = AnvilAide.Game.Readers.MergeClanPages(pages);
            Console.WriteLine("merged: " + m.Rows.Count);
            foreach (AnvilAide.Game.ClanMemberRow r in m.Rows) Console.WriteLine("  " + r.Name + " | " + r.Role + " | " + r.Power + " | " + r.LastActiveText);
            return 0;
        }
        if (a[0] == "--probe-live")
        {
            // Read-only live check against one instance: connection check plus repeated screenshots. No input is ever sent.
            Log.Written += e => Console.WriteLine("  log: " + e);
            var settings = new Settings { InstanceId = a.Length > 1 ? a[1] : "" };
            settings.Normalize();
            ConnectionReport report = ConnectionCheck.Run(settings);
            Console.WriteLine("ok=" + report.Ok + " message=" + report.Message);
            Console.WriteLine("instance=" + report.InstanceName + " (" + report.InstanceId + ") running=" + report.InstanceRunning + " port=" + report.Port + " adb=" + report.AdbPath);
            Console.WriteLine("raw=" + report.RawWidth + "x" + report.RawHeight + " method=" + report.CaptureMethod + " normalised=" + report.Normalised + " first capture " + report.CaptureMs + " ms");
            foreach (string note in report.Notes) Console.WriteLine("note: " + note);
            if (report.Frame != null)
            {
                string dir = a.Length > 2 ? a[2] : Path.Combine(Path.GetTempPath(), "aa-live");
                Directory.CreateDirectory(dir);
                report.Frame.SavePng(Path.Combine(dir, "live-capture.png"));
                Console.WriteLine("saved " + Path.Combine(dir, "live-capture.png"));
                var client = new AdbClient(report.AdbPath, report.Port, settings.AdbServerPort);
                var device = new AdbDevice(client);   // read-only
                var times = new List<long>();
                for (int i = 0; i < 5; i++) { device.Capture(); times.Add(device.LastCapture.Milliseconds); }
                Console.WriteLine("5 more captures (ms): " + string.Join(", ", times) + "; foreground game = " + device.IsGameForeground());
                AdbClient.KillServer(report.AdbPath, settings.AdbServerPort);   // our private server only (-P 5038)
            }
            return report.Ok ? 0 : 1;
        }
        return 2;
    }
}

/// <summary>Marks a parameterless static test method of <see cref="Tests"/> as a top-level group run by Main.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TestGroupAttribute : Attribute
{
    public TestGroupAttribute(string name = null) { Name = name; }
    public string Name { get; }
}
