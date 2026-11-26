using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Vision;

public static partial class Tests
{
    const string SyntheticConf = @"bst.version=""5.21.0.0000""
bst.enable_adb_access=""1""
bst.enable_adb_remote_access=""0""
bst.installed_images=""Pie64""
bst.instance.Pie64.display_name=""The Tower""
bst.instance.Pie64.adb_port=""5555""
bst.instance.Pie64.fb_width=""1920""
bst.instance.Pie64.fb_height=""1080""
bst.instance.Pie64.dpi=""240""
bst.instance.Pie64_1.display_name=""Galaxy Defense""
bst.instance.Pie64_1.adb_port=""5565""
bst.instance.Pie64_2.display_name=""Forge Masters""
bst.instance.Pie64_2.adb_port=""5575""
bst.instance.Pie64_2.status.adb_port=""5581""
bst.instance.Pie64_2.fb_width=""1080""
bst.instance.Pie64_2.fb_height=""1920""
bst.instance.Pie64_2.dpi=""320""
bst.instance.Ghost.something_else=""1""
not a key value line
=novalue
";

    [TestGroup("BlueStacks config")]

    static void ConfigTests()
    {
        BlueStacksConfig conf = BlueStacksConfig.Parse(SyntheticConf);
        Check(conf.AdbEnabled, "The ADB switch is read from bst.enable_adb_access");
        Equal(3, conf.Instances.Count, "Three real instances are listed (the key-only 'Ghost' entry is dropped)");
        BlueStacksInstanceInfo tower = conf.Find("Pie64"), forge = conf.Find("pie64_2");
        Check(tower != null && tower.DisplayName == "The Tower" && tower.AdbPort == 5555 && tower.Width == 1920 && tower.Height == 1080 && tower.Dpi == 240, "Instance fields: display name, configured port, size, dpi");
        Check(forge != null && forge.DisplayName == "Forge Masters" && forge.ConfiguredAdbPort == 5575 && forge.StatusAdbPort == 5581 && forge.AdbPort == 5581, "The live status.adb_port wins over the configured adb_port");
        Check(forge.Label == "Forge Masters" && conf.Find("Pie64_1").AdbPort == 5565 && conf.Find("nope") == null && conf.Find("") == null, "Find is case-insensitive and null-safe");
        Check(conf.Instances.Select(i => i.Id).SequenceEqual(new[] { "Pie64", "Pie64_1", "Pie64_2" }), "Instances keep the order of the file");
        Check(!BlueStacksConfig.Parse("bst.enable_adb_access=\"0\"").AdbEnabled && BlueStacksConfig.Parse(null).Instances.Count == 0 && BlueStacksConfig.Parse("").Instances.Count == 0, "A disabled switch, null text and empty text parse without errors");
        Check(BlueStacksConfig.Parse("bst.instance.X.adb_port=\"abc\"\nbst.instance.X.display_name=\"X\"").Find("X").AdbPort == 0, "A malformed port reads as 0");
        BlueStacksConfig missing = BlueStacksConfig.Load(Path.Combine(scratch, "no-such-folder", "bluestacks.conf"));
        Check(!missing.Found && missing.Instances.Count == 0 && !missing.AdbEnabled, "A missing conf file gives an empty result, not an exception");
        string temp = Path.Combine(scratch, "bluestacks.conf");
        File.WriteAllText(temp, SyntheticConf);
        Check(BlueStacksConfig.Load(temp).Found && BlueStacksConfig.Load(temp).Instances.Count == 3, "Load reads a conf file from disk");

        // Which player process belongs to which instance (pure logic: no process is touched).
        Check(BlueStacksInstance.Belongs("Forge Masters", 100, forge, 0), "A player window titled with the display name belongs to the instance");
        Check(!BlueStacksInstance.Belongs("Galaxy Defense", 101, forge, 0) && !BlueStacksInstance.Belongs("The Tower", 102, forge, 0), "Other instances' player windows never belong to it");
        Check(BlueStacksInstance.Belongs("", 555, forge, 555) && !BlueStacksInstance.Belongs("", 556, forge, 555), "A player we started is recognised by its process id even before it has a title");
        Check(!BlueStacksInstance.Belongs("forge masters", 1, forge, 0) && !BlueStacksInstance.Belongs("", 1, forge, 0), "The title match is exact (case-sensitive) and an empty title matches nothing");

        // Picking the instance for a connection check
        var report = new ConnectionReport();
        Check(ConnectionCheck.Choose(conf, "Pie64", report).Id == "Pie64", "A saved instance id is honoured");
        Check(ConnectionCheck.Choose(conf, "", report).Id == "Pie64_2", "With no saved id, the only instance named like Forge Master is chosen");
        BlueStacksConfig two = BlueStacksConfig.Parse("bst.instance.A.display_name=\"A\"\nbst.instance.B.display_name=\"B\"");
        Check(ConnectionCheck.Choose(two, "", new ConnectionReport()) == null, "Two unrelated instances need the user to choose");
        BlueStacksConfig one = BlueStacksConfig.Parse("bst.instance.Solo.display_name=\"Solo\"");
        Check(ConnectionCheck.Choose(one, "", new ConnectionReport()).Id == "Solo", "A single instance is chosen automatically");
        BlueStacksConfig dup = BlueStacksConfig.Parse("bst.instance.A.display_name=\"Forge 1\"\nbst.instance.B.display_name=\"Forge 2\"");
        Check(ConnectionCheck.Choose(dup, "", new ConnectionReport()) == null, "Two Forge instances are ambiguous");

        // The owner's real configuration (read-only). Skipped on other PCs.
        BlueStacksConfig real = BlueStacksConfig.Load();
        BlueStacksInstanceInfo theOwner = real.Find("Pie64_2");
        if (!real.Found || theOwner == null) Check(true, "Real bluestacks.conf not present here; real-conf checks skipped");
        else
        {
            Check(theOwner.DisplayName == "Forge Masters" && theOwner.AdbPort >= 1024 && theOwner.AdbPort <= 65535, "Real conf: Pie64_2 is 'Forge Masters' with a valid adb port, which BlueStacks may reassign (got '" + theOwner.DisplayName + "' " + theOwner.AdbPort + ")");
            Check(real.AdbEnabled, "Real conf: ADB access is enabled");
            Check(real.Instances.Count >= 1 && real.Find("Pie64") != null, "Real conf: other instances are listed too (" + string.Join(", ", real.Instances.Select(i => i.DisplayName)) + ")");
            string adb = BlueStacksConfig.FindAdb(), player = BlueStacksConfig.FindPlayer();
            Check(adb != null && adb.EndsWith("HD-Adb.exe") && player != null && player.EndsWith("HD-Player.exe"), "Real install: HD-Adb.exe and HD-Player.exe are found (" + adb + ")");
            // Reads the process list only; never starts or closes anything.
            bool running = BlueStacksInstance.IsRunning(theOwner);
            Console.WriteLine("INFO Pie64_2 running: " + running);
            Check(true, "IsRunning completed without touching any instance (running = " + running + ")");
        }
    }

    // ------------------------------------------------------------------------------------------ adb and devices

    static void ExerciseDevice(IDevice device)
    {
        device.Tap(540, 960);
        device.Swipe(930, 1200, 930, 800, 2000);
        device.Key(4);
        device.Shell("dumpsys window");
        device.LaunchGame();
    }

    [TestGroup("ADB and devices")]

    static void DeviceTests()
    {
        // adb text helpers
        string package, activity;
        Check(AdbDevice.TryParseFocus("  mCurrentFocus=Window{4f3a2b1 u0 com.hariwn.legendofcivilizations/com.unity3d.player.UnityPlayerActivity}", out package, out activity)
            && package == AdbDevice.GamePackage && activity == "com.unity3d.player.UnityPlayerActivity", "The focused game activity is parsed from dumpsys");
        Check(AdbDevice.TryParseFocus("mCurrentFocus=Window{abc u0 com.android.launcher3/com.android.launcher3.Launcher}", out package, out activity) && package == "com.android.launcher3", "A different focused package is parsed");
        Check(AdbDevice.TryParseFocus("mCurrentFocus=Window{9c4 u0 Waiting for Display}", out package, out activity) == false || package != AdbDevice.GamePackage, "A transitional focus line is never mistaken for the game");
        Check(!AdbDevice.TryParseFocus("mCurrentFocus=null", out package, out activity) && !AdbDevice.TryParseFocus("", out package, out activity) && !AdbDevice.TryParseFocus(null, out package, out activity), "No focus line means no package");

        string[] reads = { "dumpsys window | grep mCurrentFocus", "dumpsys window", "getprop ro.build.version.release", "getprop", "wm size", "wm density", "pidof com.hariwn.legendofcivilizations",
            "dumpsys activity activities | grep mResumedActivity | head -n 3" };
        string[] writes = { "input tap 1 2", "input swipe 1 2 3 4 100", "input keyevent 4", "monkey -p x 1", "am start -n x/y", "am force-stop x", "rm -rf /sdcard",
            "dumpsys window; input tap 1 1", "dumpsys window && input tap 1 1", "dumpsys window > /sdcard/x", "dumpsys window | input tap 1 1", "dumpsys window $(input tap 1 1)", "dumpsys window `reboot`",
            "dumpsys battery set level 5", "dumpsys", "", "   ", "wm size 480x800", "wm density 100", "setprop a b", "grep x", "input" };
        foreach (string r in reads) Check(AdbDevice.IsObservationCommand(r), "Read-only connections allow '" + r + "'");
        foreach (string w in writes) Check(!AdbDevice.IsObservationCommand(w), "Read-only connections refuse shell command '" + w + "'");

        Equal("-P 5038 shell \"dumpsys window | grep x\"", AdbClient.JoinArguments(new[] { "-P", "5038", "shell", "dumpsys window | grep x" }), "adb arguments with spaces are quoted");
        Equal("a \"b\\\"c\"", AdbClient.JoinArguments(new[] { "a", "b\"c" }), "adb arguments with quotes are escaped");

        // A read-only AdbDevice refuses input before it ever starts a process (the "adb" here is just any existing file).
        string anyFile = System.Reflection.Assembly.GetExecutingAssembly().Location;
        var client = new AdbClient(anyFile, 5575);
        Equal("127.0.0.1:5575", client.Serial, "The device serial is host:port");
        Check(client.ServerPort == 5038, "Anvil Aide's private adb server port defaults to 5038");
        var readOnly = new AdbDevice(client);
        Check(!readOnly.AllowInput, "AdbDevice is read-only by default");
        Throws<InvalidOperationException>(() => readOnly.Tap(1, 1), "A read-only device refuses Tap");
        Throws<InvalidOperationException>(() => readOnly.Swipe(1, 1, 2, 2, 100), "A read-only device refuses Swipe");
        Throws<InvalidOperationException>(() => readOnly.Key(4), "A read-only device refuses Key");
        Throws<InvalidOperationException>(() => readOnly.LaunchGame(), "A read-only device refuses LaunchGame");
        Throws<InvalidOperationException>(() => readOnly.Shell("input tap 1 1"), "A read-only device refuses an input shell command");
        Throws<InvalidOperationException>(() => readOnly.Shell("am start -n a/b"), "A read-only device refuses to start activities");
        Throws<FileNotFoundException>(() => new AdbClient(Path.Combine(scratch, "missing-adb.exe"), 5575), "AdbClient refuses an adb that does not exist");
        Throws<ArgumentOutOfRangeException>(() => new AdbClient(anyFile, 0), "AdbClient refuses port 0");

        // FakeDevice
        Frame first = Capture("10-self-stats-top.png"), second = Capture("21-pets.png");
        var fake = new FakeDevice(first, second);
        IDevice device = fake;
        Check(ReferenceEquals(device.Capture(), first) && ReferenceEquals(device.Capture(), second) && ReferenceEquals(device.Capture(), second), "FakeDevice returns scripted frames in order and repeats the last");
        Equal(3, fake.Captures, "FakeDevice counts captures");
        ExerciseDevice(device);
        Check(fake.Inputs.SequenceEqual(new[] { "tap 540 960", "swipe 930 1200 930 800 2000", "key 4", "shell dumpsys window", "launch" }), "FakeDevice records every input in order, sending nothing");
        Check(fake.Taps().Count == 1 && fake.Taps()[0][0] == 540 && fake.Taps()[0][1] == 960, "FakeDevice.Taps lists the recorded taps");

        var reactive = new FakeDevice(first);
        reactive.OnInput = line => { if (line.StartsWith("tap ")) reactive.SetFrame(second); };
        Check(ReferenceEquals(reactive.Capture(), first), "A reactive FakeDevice starts on its first frame");
        reactive.Tap(10, 10);
        Check(ReferenceEquals(reactive.Capture(), second), "OnInput can switch the screen after a tap (scripted transitions)");

        var empty = new FakeDevice();
        Throws<DeviceException>(() => empty.Capture(), "A FakeDevice with no frames fails loudly");
        empty.GameForeground = false;
        empty.ShellReplies["getprop x"] = "y";
        Check(!empty.IsGameForeground() && empty.Shell("getprop x") == "y" && empty.Shell("unknown") == "", "FakeDevice foreground flag and shell replies are scriptable");

        FakeDevice fromFiles = FakeDevice.FromFiles(Path.Combine(captures, "30-tech-root.png"), Path.Combine(captures, "40-dungeons.png"));
        Check(fromFiles.Capture().IsReference && fromFiles.Capture().IsReference && fromFiles.Captures == 2, "FakeDevice.FromFiles serves fixture PNGs");

        // A landscape (launcher) frame is passed through unnormalised so the game layer can recognise it.
        var launcher = new FakeDevice(new Frame(1920, 1080));
        Frame seen = launcher.Capture();
        Check(!seen.IsReference && seen.Width == 1920, "Non-portrait frames reach the caller as captured");

        // Structural guard: the only source that builds input commands is AdbDevice (which the future SafeInput will own).
        var inputFiles = new System.Collections.Generic.List<string>();
        foreach (string file in Directory.GetFiles(Path.Combine(project, "src"), "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            if (new[] { "input tap", "input swipe", "input keyevent", "input text", "monkey -p" }.Any(text.Contains)) inputFiles.Add(Path.GetFileName(file));
        }
        Check(inputFiles.Count == 1 && inputFiles[0] == "AdbDevice.cs", "Only AdbDevice.cs builds device input commands (found: " + string.Join(", ", inputFiles) + ")");

        FakeAdbTests();
    }

    /// <summary>Runs AdbClient and AdbDevice against a stand-in adb (this exe) over real processes and pipes.</summary>
    static void FakeAdbTests()
    {
        string fakeAdb = System.Reflection.Assembly.GetExecutingAssembly().Location;
        string log = Path.Combine(scratch, "fake-adb.log");
        Environment.SetEnvironmentVariable("AA_FAKE_ADB_LOG", log);
        Func<string[]> calls = () => File.Exists(log) ? File.ReadAllLines(log) : new string[0];
        try
        {
            var client = new AdbClient(fakeAdb, 5575, 5999);

            // Binary stdout arrives byte for byte (no CRLF translation, no truncation at 0x1A, no NUL trouble).
            AdbResult binary = client.ExecOut("fake-binary");
            var expected = new byte[1024 * 1024];
            for (int i = 0; i < expected.Length; i++) expected[i] = (byte)(i % 256);
            Check(binary.Ok && binary.Output.Length == expected.Length && binary.Output.SequenceEqual(expected), "adb exec-out output is binary-safe (1 MB with CR LF, NUL and 0x1A intact, got " + binary.Output.Length + " bytes)");
            Check(calls().Any(l => l == "-P 5999 -s 127.0.0.1:5575 exec-out fake-binary"), "adb is run on Anvil Aide's own server port with the device serial");

            // Failure: the exit code and stderr are reported.
            AdbResult failed = client.ExecOut("fake-fail");
            Check(!failed.Ok && failed.ExitCode == 3 && failed.Error.Contains("device offline") && !failed.TimedOut, "A failing adb call reports its exit code and error text");

            // Timeout: a hung adb is killed and reported, not waited for.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            AdbResult hung = client.Run(new[] { "exec-out", "fake-sleep" }, 1200);
            Check(hung.TimedOut && !hung.Ok && watch.ElapsedMilliseconds < 8000, "A hung adb call is killed at its timeout (" + watch.ElapsedMilliseconds + " ms)");

            Equal("device", client.GetState(), "get-state is parsed ('device' with the CR LF removed)");

            // Screenshots over the raw path: a 540x960 device is normalised to 1080x1920 and input is scaled back.
            string rawFile = Path.Combine(scratch, "fake.raw"), pngFile = Path.Combine(scratch, "fake.png");
            File.WriteAllBytes(rawFile, MakeRaw(540, 960, 1, 12, (x, y) => new byte[] { (byte)(x / 3), (byte)(y / 6), 90, 255 }));
            Environment.SetEnvironmentVariable("AA_FAKE_ADB_RAW", rawFile);
            var device = new AdbDevice(client, true);
            Throws<InvalidOperationException>(() => device.Tap(540, 960), "Input before the first screenshot is refused (the screen size is unknown)");
            Frame shot = device.Capture();
            Check(shot.IsReference && device.LastCapture.Method == "raw" && device.LastCapture.RawWidth == 540 && device.LastCapture.Normalised, "A raw 540x960 capture is read and normalised to 1080x1920");
            Check(IsColour(shot, 540, 960, 90, 80, 90, 4), "The centre of the normalised frame shows the centre pixel of the device screen");
            File.Delete(log);
            device.Tap(540, 960);
            device.Swipe(930, 1200, 930, 800, 2000);
            device.Key(4);
            string[] sent = calls();
            Check(sent.Length == 3 && sent[0].EndsWith("shell input tap 270 480") && sent[1].EndsWith("shell input swipe 465 600 465 400 2000") && sent[2].EndsWith("shell input keyevent 4"),
                "Input coordinates are scaled to the real screen: " + string.Join(" | ", sent));

            // A read-only device on the same fake sends nothing at all.
            File.Delete(log);
            var readOnlyDevice = new AdbDevice(client);
            readOnlyDevice.Capture();
            File.Delete(log);
            Throws<InvalidOperationException>(() => readOnlyDevice.Tap(1, 1), "A read-only device refuses a tap even after a screenshot");
            Throws<InvalidOperationException>(() => readOnlyDevice.Shell("input tap 1 1"), "A read-only device refuses an input shell command");
            Check(calls().Length == 0, "Refused input never starts an adb process");
            Check(readOnlyDevice.IsGameForeground() == false && calls().Any(l => l.EndsWith("shell dumpsys window | grep mCurrentFocus")), "Observation commands are allowed on a read-only device");

            // PNG fallback when the raw capture is unusable.
            new Frame(720, 1280).SavePng(pngFile);
            File.WriteAllBytes(rawFile, new byte[100]);
            Environment.SetEnvironmentVariable("AA_FAKE_ADB_PNG", pngFile);
            var fallback = new AdbDevice(client);
            Frame viaPng = fallback.Capture();
            Check(viaPng.IsReference && fallback.LastCapture.Method == "png" && fallback.LastCapture.RawWidth == 720, "A broken raw capture falls back to a PNG capture");

            // The shared default adb server (5037) is never stopped or restarted, even if a client is pointed at it.
            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int devicePort = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
                Environment.SetEnvironmentVariable("AA_FAKE_ADB_STATE", "offline");
                File.Delete(log);
                AdbConnectResult shared = new AdbClient(fakeAdb, devicePort, 5037).EnsureConnected();
                Check(!shared.Connected && !calls().Any(l => l.Contains("kill-server") || l.Contains("start-server")), "A client on adb server 5037 never kills or starts that server");
                File.Delete(log);
                AdbConnectResult own = new AdbClient(fakeAdb, devicePort, 5999).EnsureConnected();
                Check(!own.Connected && calls().Any(l => l.StartsWith("-P 5999 ") && l.EndsWith("kill-server")), "A client on Anvil Aide's own server may restart it as the last resort");
                Check(calls().All(l => l.StartsWith("-P 5999 ")), "Every call used Anvil Aide's own server port");
            }
            finally { listener.Stop(); }
        }
        finally
        {
            foreach (string name in new[] { "AA_FAKE_ADB_LOG", "AA_FAKE_ADB_RAW", "AA_FAKE_ADB_PNG", "AA_FAKE_ADB_STATE" }) Environment.SetEnvironmentVariable(name, null);
        }
    }
}
