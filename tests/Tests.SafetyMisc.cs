using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// Wave 4 safety audit: structure of who may act on the emulator or on a process, secrets in logs, diagnostics caps, unknown screens.
public static partial class Tests
{
    [TestGroup("SafetyStructure")]
    static void SafetyStructureTests()
    {
        string src = Path.Combine(project, "src");
        // code only: comment lines (// and ///) are left out, they may name taskkill or PostMessage without calling anything
        var files = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories).ToDictionary(f => Path.GetFileName(f),
            f => string.Join("\n", File.ReadAllLines(f).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal))), StringComparer.OrdinalIgnoreCase);
        Func<string, List<string>> filesWith = pattern => files.Where(kv => Regex.IsMatch(kv.Value, pattern)).Select(kv => kv.Key).OrderBy(n => n, StringComparer.Ordinal).ToList();

        // ---- acting on processes and windows: a closed list of files, so a new path has to be reviewed on purpose
        Equal("Win32WindowOps.cs", string.Join(",", filesWith(@"\bPostMessage\b|\bSendMessage\b|\bSendInput\b|\bmouse_event\b|\bkeybd_event\b|\bSetCursorPos\b|SendKeys")),
            "Only Win32WindowOps.cs posts window messages; nothing moves the real mouse or sends keystrokes");
        Equal("Win32WindowOps.cs", string.Join(",", filesWith(@"taskkill\.exe|\.Kill\(\)|CloseMainWindow\(")).Replace("AdbClient.cs,", "").Replace("Touches.cs,", ""),
            "Only Win32WindowOps.cs closes or kills a BlueStacks process (AdbClient only kills its own adb child on a timeout; Teach's Touches.cs only its own adb getevent child)");
        Equal("AdbClient.cs,BlueStacksInstance.cs,Standby.cs,Win32WindowOps.cs", string.Join(",", filesWith(@"Process\.Start\(")),
            "Only AdbClient, BlueStacksInstance, Standby and Win32WindowOps start processes (adb, the chosen player, Anvil Aide itself, taskkill)");
        // the phone helper may start only this app's own exe, and never reaches the game or the device
        string standby = files["Standby.cs"];
        Equal(2, Regex.Matches(standby, @"Process\.Start\(").Count, "Standby starts a process in two places");
        Check(standby.Contains("string exe = ExePath;") && standby.Contains("Process.Start(new ProcessStartInfo(exe, arguments)") && standby.Contains("Process.Start(new ProcessStartInfo(ExePath, Flag)") && standby.Contains("ExePath { get { return Process.GetCurrentProcess().MainModule.FileName; } }"),
            "Standby starts only Anvil Aide's own exe");
        Check(!Regex.IsMatch(standby, @"BlueStacks|Adb|SafeInput|EngineFactory|AnvilAide\.(Device|Engine|Game)"), "Standby never touches BlueStacks, adb or the game");
        Equal("BlueStacksInstance.cs,Program.cs", string.Join(",", filesWith(@"Process\.GetProcesses|Process\.GetProcessById")).Replace("Win32WindowOps.cs,", "").Replace(",Win32WindowOps.cs", ""),
            "Only BlueStacksInstance (title-matched players), Win32WindowOps (re-checks the same pid and start time) and Program (its own name) look at other processes");
        Check(!files["AdbClient.cs"].Contains("\"shell\"") && files["AdbDevice.cs"].Contains("\"shell\""), "Only AdbDevice builds adb shell calls");
        Check(!files["SafeInput.cs"].Contains("device.Key(") && !files["SafeInput.cs"].Contains("device.Shell("), "SafeInput never sends key events or shell commands, only tap, swipe and the game launch");
        Check(!files.Where(kv => kv.Key != "SafeInput.cs" && kv.Key != "EngineHost.Loop.cs" && kv.Key != "AdbDevice.cs" && kv.Key != "FakeDevice.cs" && kv.Key != "IDevice.cs").Any(kv => kv.Value.Contains(".LaunchGame(")),
            "The game is started only by SafeInput.LaunchGame (called by the engine's round start), never by other code");

        // ---- task code can only tap what the catalog names: nothing outside Catalog.cs builds a Target, a Corridor or a moved copy of one
        Equal("", string.Join(",", filesWith(@"new\s+Target\s*\(|new\s+Corridor\s*\(|\.At\s*\(\s*""").Where(n => n != "Catalog.cs" && n != "Target.cs")),
            "Only Catalog.cs builds taps and drags (no Target, Corridor or Target.At anywhere else)");

        // ---- a recording device sees only tap, swipe and launch from every SafeInput entry point
        {
            var device = new FakeDevice(Capture("02-home.png"));
            SafeInput input = NewSafeInput(device, dryRun: false);
            input.Tap(Catalog.Home.OwnStats, ScreenId.Home, "t");
            input.TapManual(700, 330);
            device.SetFrame(Capture("10-self-stats-top.png"));
            input.DragCorridor(Catalog.Profile.StatList, -190, 1200, ScreenId.OwnProfile, "t");
            device.SetFrame(new Frame(1920, 1080)); device.GameForeground = false;
            input.LaunchGame("t");
            Check(device.Inputs.Count > 0 && device.Inputs.All(i => i.StartsWith("tap ") || i.StartsWith("swipe ") || i == "launch" || i.StartsWith("shell dumpsys window")),
                "Every SafeInput entry point reaches the device only as tap, swipe, launch or a read-only dumpsys (" + string.Join(" | ", device.Inputs) + ")");
        }

        // ---- observation commands cannot mutate (extra shapes on top of the Device tests)
        foreach (string bad in new[] { "dumpsys window | tee /sdcard/x", "getprop; am force-stop x", "pidof x && input tap 1 1", "dumpsys window $(id)", "dumpsys activity activities | sh", "getprop\ninput tap 1 1", "pidof -s x | xargs kill" })
            Check(!AdbDevice.IsObservationCommand(bad), "Not an observation command: " + bad.Replace("\n", "\\n"));
    }

    // ================================================================================================ instance identity

    [TestGroup("SafetyInstanceIdentity")]
    static void SafetyInstanceIdentityTests()
    {
        var forge = new BlueStacksInstanceInfo { Id = "Pie64_2", DisplayName = "Forge Masters" };
        Check(BlueStacksInstance.Belongs("Forge Masters", 10, forge, 0), "A player titled with the instance's display name belongs to it");
        Check(!BlueStacksInstance.Belongs("The Tower", 11, forge, 0) && !BlueStacksInstance.Belongs("Galaxy Defense", 12, forge, 0), "The Tower and Galaxy Defense never belong to Forge Masters");
        Check(!BlueStacksInstance.Belongs("forge masters", 13, forge, 0) && !BlueStacksInstance.Belongs("Forge Masters 2", 14, forge, 0) && !BlueStacksInstance.Belongs("", 15, forge, 0), "Title matching is exact: other case, a longer title or an empty title never match");
        Check(!BlueStacksInstance.Belongs("Anything", 16, new BlueStacksInstanceInfo { Id = "Pie64", DisplayName = "" }, 0), "An instance without a display name matches no title at all");
        Check(BlueStacksInstance.Belongs("", 17, forge, 17) && !BlueStacksInstance.Belongs("", 18, forge, 17), "A player this app started matches by its own pid only");

        // The adb port decides which emulator receives input: a port that belongs to ANOTHER instance must never be used for this one.
        // (bluestacks.conf of the owner's PC: three instances with their own adb ports.)
        const string conf = "bst.enable_adb_access=\"1\"\n" +
            "bst.instance.Pie64.display_name=\"The Tower\"\nbst.instance.Pie64.status.adb_port=\"5555\"\nbst.instance.Pie64.adb_port=\"5555\"\n" +
            "bst.instance.Pie64_1.display_name=\"Galaxy Defense\"\nbst.instance.Pie64_1.status.adb_port=\"5565\"\nbst.instance.Pie64_1.adb_port=\"5565\"\n" +
            "bst.instance.Pie64_2.display_name=\"Forge Masters\"\nbst.instance.Pie64_2.status.adb_port=\"5575\"\nbst.instance.Pie64_2.adb_port=\"5575\"\n";
        BlueStacksConfig config = BlueStacksConfig.Parse(conf);
        Equal(3, config.Instances.Count, "The sample configuration has three instances");
        Equal(5575, config.Find("Pie64_2").AdbPort, "Forge Masters has its own adb port");
        // The engine's port choice (AdbGameLink.Connect) is s.PortOverride > 0 ? s.PortOverride : info.AdbPort. A manual override that equals
        // another instance's port would send the taps and the game launch to that instance.
        Check(PortChoiceRefusedForOtherInstance(config, "Pie64_2", 5555), "A port override equal to The Tower's adb port is refused for Forge Masters");
        Check(PortChoiceRefusedForOtherInstance(config, "Pie64_2", 5565), "A port override equal to Galaxy Defense's adb port is refused for Forge Masters");
        Check(!PortChoiceRefusedForOtherInstance(config, "Pie64_2", 5575) && !PortChoiceRefusedForOtherInstance(config, "Pie64_2", 5599), "Its own port, or a port no instance owns, is fine");
    }

    /// <summary>Asks the production code whether a port override may be used for an instance (see BlueStacksConfig.PortBelongsToAnotherInstance).</summary>
    static bool PortChoiceRefusedForOtherInstance(BlueStacksConfig config, string instanceId, int port)
    {
        var method = typeof(BlueStacksConfig).GetMethod("PortBelongsToAnotherInstance", new[] { typeof(string), typeof(int) });
        if (method == null) return false;   // the guard does not exist yet
        return (bool)method.Invoke(config, new object[] { instanceId, port });
    }

    // ================================================================================================ secrets

    [TestGroup("SafetySecrets")]
    static void SafetySecretsTests()
    {
        const string hook = "https://discord.com/api/webhooks/123456789012345678/SECRETtokenSECRETtokenSECRET";
        const string topic = "theOwner-forge-9f3a7c21b4";
        var logged = new List<string>();
        Action<LogEntry> sink = e => { lock (logged) logged.Add(e.Message); };
        Log.Written += sink;
        try
        {
            // a transport whose failure text carries the request URL (some proxies and TLS errors do)
            var transport = new EnTransport { Fail = true, FailMessage = "The request to https://ntfy.sh/" + topic + " and to " + hook + " failed" };
            var o = new NotifyOptions { NtfyTopic = topic, DiscordWebhook = hook, OnAttention = true };
            var clock = new TestClock();
            var n = new Notifier(() => o, transport, clock, startWorker: false);
            n.Notify(NotifyKinds.Attention, "needs you", "body", 4);
            n.Flush();
            Check(logged.Any(m => m.Contains("notification failed")), "The failed notifications are logged");
            Check(!logged.Any(m => m.Contains("SECRETtoken") || m.Contains("123456789012345678")), "The Discord webhook never reaches the log");
            Check(!logged.Any(m => m.Contains(topic)), "The ntfy topic (anyone who knows it can read the messages) never reaches the log");
        }
        finally { Log.Written -= sink; }

        // no log call anywhere in the source names a secret option, a token or a PIN
        string src = Path.Combine(project, "src");
        var offenders = new List<string>();
        foreach (string file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
            foreach (string line in File.ReadAllLines(file))
                if (Regex.IsMatch(line, @"Log\.(Info|Warn|Error|Write)\(.*(DiscordWebhook|ReportWebhook|NtfyTopic|\.Token\b|\.Pin\b|\.Hash\b)")) offenders.Add(Path.GetFileName(file) + ": " + line.Trim());
        Check(offenders.Count == 0, "No log call mentions the webhook, the ntfy topic, a token, a PIN or a hash (" + string.Join(" | ", offenders) + ")");

        // the phone API never carries the PIN, a token or a hash in any read-only answer (engine status and log included)
        using (var rig = new EnRig(r => { r.Automation.Notify.DiscordWebhook = hook; r.Automation.Notify.NtfyTopic = topic; }))
        {
            rig.Add("eggs");
            EngineHost host = rig.Create();
            RemoteStatusText(host, out string statusText);
            Check(!statusText.Contains("SECRETtoken") && !statusText.Contains(topic) && !statusText.Contains("webhooks"), "The status the phone sees carries neither the webhook nor the ntfy topic");
            LogPageText(host, out string logText);
            Check(!logText.Contains("SECRETtoken") && !logText.Contains(topic), "The log page the phone sees carries neither the webhook nor the ntfy topic");
        }
    }

    static void RemoteStatusText(EngineHost host, out string text)
    {
        text = AnvilAide.Remote.ApiJson.Write(host.GetStatus());
    }

    static void LogPageText(EngineHost host, out string text)
    {
        text = AnvilAide.Remote.ApiJson.Write(host.GetLog(0));
    }

    // ================================================================================================ diagnostics

    [TestGroup("SafetyDiagnostics")]
    static void SafetyDiagnosticsTests()
    {
        // ---- the folder is capped by count (200) and by size, so Export / import stays small (the transfer helper allows 1 GB in total)
        {
            var device = new FakeDevice(Capture("21-pets.png"));
            SafeInput input = NewSafeInput(device);
            Directory.CreateDirectory(input.DiagnosticsFolder);
            var big = new byte[4 * 1024 * 1024];
            for (int i = 0; i < 40; i++) File.WriteAllBytes(Path.Combine(input.DiagnosticsFolder, "19990101-000000-" + i.ToString("D3") + "-old.png"), big);   // 160 MB of old pictures
            input.Tap(Catalog.Home.OwnStats, ScreenId.Home);   // one refusal saves one more
            long total = Directory.GetFiles(input.DiagnosticsFolder).Sum(f => new FileInfo(f).Length);
            Check(total <= 100L * 1024 * 1024, "Diagnostics are capped by total size, not only by file count (" + total / (1024 * 1024) + " MB after one refusal; cap 100 MB)");
        }

        // ---- a real refusal picture is a normal-sized PNG (the 200-file cap then means well under 200 MB)
        {
            var device = new FakeDevice(Capture("21-pets.png"));
            SafeInput input = NewSafeInput(device);
            InputResult r = input.Tap(Catalog.Home.OwnStats, ScreenId.Home);
            long size = r.DiagnosticFile == null ? 0 : new FileInfo(r.DiagnosticFile).Length;
            Check(size > 20000 && size < 2 * 1024 * 1024, "A saved refusal picture is a normal PNG (" + size / 1024 + " KB)");
        }

        // ---- an unknown screen at the start of a round: nothing is tapped and the frame is saved (AGENTS.md: "save the frame to diagnostics")
        using (var rig = new EnRig(screen: new Frame(1080, 1920)))
        {
            rig.Add("eggs");
            EngineHost host = rig.Create();
            EnExec(rig, "start");
            int rounds = rig.Pump();
            Check(rounds >= 1 && host.GetStatus().Tasks.All(t => t.LastRunMs == null), "A round was tried on the unknown screen and no task ran (" + rounds + " rounds)");
            Check(rig.Device.Taps().Count == 0, "An unknown screen at the round start sends no tap");
            string folder = rig.Link.Input.DiagnosticsFolder;
            int saved = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.png").Length : 0;
            Check(saved >= 1, "An unknown screen at the round start is saved to diagnostics (" + saved + " pictures)");
        }
    }
}
