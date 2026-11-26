using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AnvilAide.Core;

public static partial class Tests
{
    sealed class Sample
    {
        public string Name = "";
        public int Count;
        public List<string> Items = new List<string>();
    }

    [TestGroup("Core")]

    static void CoreTests()
    {
        // Paths follow the redirected root (tests must never touch the real settings).
        Check(Paths.SettingsFile.StartsWith(scratch, StringComparison.OrdinalIgnoreCase), "Paths are redirected into the test scratch folder");
        Check(Paths.Logs.EndsWith("logs") && Paths.StateFile.EndsWith("state.json"), "Paths expose the logs folder and state file");

        // Json
        var sample = new Sample { Name = "a \"quoted\" {brace}", Count = 3, Items = { "x", "y" } };
        string compact = Json.Serialize(sample), pretty = Json.SerializeIndented(sample);
        Check(pretty.Contains("\n") && pretty.Contains("\"Name\": "), "SerializeIndented indents and spaces colons");
        Equal("a \"quoted\" {brace}", Json.Deserialize<Sample>(pretty).Name, "Indenting leaves string contents (quotes, braces) untouched");
        Equal(compact, Json.Serialize(Json.Deserialize<Sample>(compact)), "JSON round trip is stable");
        Sample bad;
        Check(!Json.TryDeserialize("{not json", out bad), "TryDeserialize reports invalid JSON as false");
        Check(Json.Indent("{}") == "{}" && Json.Indent("[]") == "[]", "Empty containers stay on one line");

        // AtomicFile keeps the previous version and leaves no temp files
        string file = Path.Combine(scratch, "atomic", "a.txt");
        AtomicFile.WriteAllText(file, "one");
        AtomicFile.WriteAllText(file, "two");
        Equal("two", File.ReadAllText(file), "AtomicFile writes the new content");
        Equal("one", File.ReadAllText(AtomicFile.PreviousPath(file)), "AtomicFile keeps the replaced content as .previous");
        Check(Directory.GetFiles(Path.GetDirectoryName(file), "*.tmp").Length == 0, "AtomicFile leaves no temp files");
        Check(AtomicFile.ReadAllTextOrNull(Path.Combine(scratch, "atomic", "missing.txt")) == null, "ReadAllTextOrNull returns null for a missing file");

        // Clock
        var clock = new ManualClock(new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc));
        clock.Advance(TimeSpan.FromMinutes(90));
        Equal(new DateTime(2026, 11, 5, 13, 30, 0, DateTimeKind.Utc), ((IClock)clock).UtcNow, "ManualClock advances");
        Check(Math.Abs((SystemClock.Instance.UtcNow - DateTime.UtcNow).TotalSeconds) < 2, "SystemClock reports the current UTC time");

        LogTests();
        SettingsTests();
        StateTests();
    }

    static void LogTests()
    {
        string logs = Path.Combine(scratch, "logtest");
        Log.Configure(logs);
        var seen = new List<LogEntry>();
        Action<LogEntry> handler = e => { lock (seen) seen.Add(e); };
        Log.Written += handler;
        try
        {
            Log.Info("hello"); Log.Warn("careful"); Log.Error("boom", new InvalidOperationException("bad"));
        }
        finally { Log.Written -= handler; }
        string text = File.ReadAllText(Log.CurrentFile);
        Check(text.Contains(" INFO  hello") && text.Contains(" WARN  careful") && text.Contains("ERROR boom: InvalidOperationException: bad"), "Log writes timestamped levelled lines");
        Check(seen.Count == 3 && seen[1].Level == LogLevel.Warn, "Log raises the Written event for each entry");

        // Thread safety: many writers, every line arrives intact.
        string threaded = Path.Combine(scratch, "logthreads");
        Log.Configure(threaded);
        Parallel.For(0, 8, t => { for (int i = 0; i < 200; i++) Log.Info("thread " + t + " line " + i); });
        string[] lines = File.ReadAllLines(Log.CurrentFile);
        Equal(1600, lines.Length, "Log keeps every line from 8 concurrent writers");
        Check(lines.All(l => l.Contains(" INFO  thread ")), "Concurrent log lines are not interleaved");

        // Rotation
        string rotating = Path.Combine(scratch, "logrotate");
        Log.Configure(rotating);
        string filler = new string('x', 900);
        for (int i = 0; i < 1300; i++) Log.Info(filler);
        Check(File.Exists(Path.Combine(rotating, "aa.1.log")), "Log rotates to aa.1.log after 1 MB");
        Check(new FileInfo(Log.CurrentFile).Length < Log.MaxBytes + 4096, "The current log file stays near the size limit");

        Log.Configure(Paths.Logs);
        Log.Configure(null);
        Log.Info("not written anywhere");   // must not throw without a folder
        Check(true, "Logging without a folder is a no-op, not an error");
        Log.Configure(Paths.Logs);
    }

    static void SettingsTests()
    {
        var shared = new Settings { AdbServerPort = 5037 };
        shared.Normalize();
        Check(shared.AdbServerPort == Settings.DefaultAdbServerPort, "The shared adb server port 5037 is never accepted as Anvil Aide's own");
        string path = Path.Combine(scratch, "settings", "settings.json");
        var warnings = new List<string>();
        Settings defaults = Settings.Load(path, warnings.Add);
        Check(defaults.Schema == Settings.CurrentSchema && defaults.AdbServerPort == 5038 && defaults.PortOverride == 0 && defaults.InstanceId == "", "Missing settings load as defaults");

        defaults.InstanceId = "Pie64_2"; defaults.PortOverride = 5575; defaults.AdbPath = @"C:\x\adb.exe";
        defaults.Save(path);
        Settings back = Settings.Load(path, warnings.Add);
        Check(back.InstanceId == "Pie64_2" && back.PortOverride == 5575 && back.AdbPath == @"C:\x\adb.exe", "Settings round-trip through settings.json");

        // Unknown fields from a newer minor version, and missing fields from an older one.
        File.WriteAllText(path, "{\"Schema\":1,\"InstanceId\":\"Pie64\",\"FutureField\":42}");
        back = Settings.Load(path, warnings.Add);
        Check(back.InstanceId == "Pie64" && back.AdbServerPort == 5038, "Unknown fields are ignored and missing fields keep defaults");

        // Out-of-range values are repaired.
        File.WriteAllText(path, "{\"Schema\":1,\"PortOverride\":70000,\"AdbServerPort\":3,\"WindowWidth\":5,\"InstanceId\":null}");
        back = Settings.Load(path, warnings.Add);
        Check(back.PortOverride == 0 && back.AdbServerPort == 5038 && back.WindowWidth >= 760 && back.InstanceId == "", "Out-of-range values are normalised");

        // Corrupt file: use the previous copy, else defaults while keeping the damaged file.
        defaults.InstanceId = "Good"; defaults.Save(path);   // writes .previous = last file
        defaults.InstanceId = "Newer"; defaults.Save(path);
        File.WriteAllText(path, "{ this is not json");
        warnings.Clear();
        back = Settings.Load(path, warnings.Add);
        Check(back.InstanceId == "Good" && warnings.Count == 1, "A corrupt settings.json falls back to the previous copy with a warning");

        File.WriteAllText(path, "garbage"); File.WriteAllText(AtomicFile.PreviousPath(path), "also garbage");
        warnings.Clear();
        back = Settings.Load(path, warnings.Add);
        Check(back.InstanceId == "" && warnings.Count == 1 && Directory.GetFiles(Path.GetDirectoryName(path), "settings.json.corrupt-*").Length == 1, "Unreadable settings load defaults and keep the damaged file");

        File.WriteAllText(path, "{\"Schema\":99,\"InstanceId\":\"future\"}");
        warnings.Clear();
        back = Settings.Load(path, warnings.Add);
        Check(back.InstanceId == "" && warnings.Count == 1, "Settings from a newer schema are not half-read");
    }

    static void StateTests()
    {
        string path = Path.Combine(scratch, "state", "state.json");
        var store = new StateStore(path);
        Check(store.Load().Deadlines.Count == 0, "A new state store is empty");
        DateTime due = new DateTime(2026, 11, 6, 3, 4, 5, DateTimeKind.Utc);
        store.SetDeadline("eggLeft", due);
        Equal(due, store.GetDeadline("eggLeft").Value, "A deadline reads back as the same UTC time");
        Check(store.GetDeadline("nothing") == null, "An unknown deadline is null");

        var second = new StateStore(path);
        Equal(due, second.GetDeadline("eggLeft").Value, "Deadlines survive a restart (new StateStore on the same file)");
        store.Update(s => s.LastConnectionCheckUtc = "2026-11-05T00:00:00Z");
        store.SetDeadline("research", due.AddHours(1));    // second write creates .previous
        File.WriteAllText(path, "{broken");
        Check(new StateStore(path).GetDeadline("research") == null && new StateStore(path).GetDeadline("eggLeft").HasValue, "A corrupt state file falls back to the previous copy");
    }
}
