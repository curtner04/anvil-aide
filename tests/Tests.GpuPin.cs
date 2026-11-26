using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AnvilAide.Core;
using AnvilAide.Device;

public static partial class Tests
{
    sealed class FakeNvidia : INvidiaDriver
    {
        public bool IsAvailable = true;
        public List<NvidiaGpu> List = new List<NvidiaGpu>();
        public string OpenGl;
        public int Writes;
        public bool WriteFails;
        public string LastPlayer;
        public bool Available { get { return IsAvailable; } }
        public string Problem { get { return IsAvailable ? "" : "No NVIDIA driver (nvapi64.dll) on this PC."; } }
        public List<NvidiaGpu> Gpus() { return List; }
        public string ReadOpenGlGpu(string playerPath) { LastPlayer = playerPath; return OpenGl; }
        public void WriteOpenGlGpu(string playerPath, string value)
        {
            if (WriteFails) throw new InvalidOperationException("driver refused");
            LastPlayer = playerPath; OpenGl = value; Writes++;
        }
    }

    sealed class FakePinEnv : IGpuPinEnvironment
    {
        public FakeNvidia Driver = new FakeNvidia();
        public string Player = @"C:\Program Files\BlueStacks_nxt\HD-Player.exe";
        public string GlCheck = @"C:\Program Files\BlueStacks_nxt\HD-GLCheck.exe";
        public Dictionary<string, string> Registry = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public byte[] Conf;
        public int ConfWrites, RegistryWrites;
        public bool Running;
        public INvidiaDriver Nvidia { get { return Driver; } }
        public string PlayerPath { get { return Player; } }
        public string GlCheckPath { get { return GlCheck; } }
        public string ReadGpuPreference(string exePath) { string v; return Registry.TryGetValue(exePath, out v) ? v : null; }
        public void WriteGpuPreference(string exePath, string value) { Registry[exePath] = value; RegistryWrites++; }
        public string ConfPath { get { return "fake.conf"; } }
        public byte[] ReadConf() { return Conf; }
        public void WriteConf(byte[] bytes) { Conf = bytes; ConfWrites++; }
        public bool PlayerRunning() { return Running; }
    }

    static NvidiaGpu Gpu3070() { return new NvidiaGpu { Name = "NVIDIA GeForce RTX 3070", DeviceId = 0x248410DE, SubSystemId = 0x146B10DE, Bus = 3, Slot = 0, ArchitectureId = 368, ImplementationId = 4, RevisionId = 161, FrameBufferKb = 8388096 }; }
    static NvidiaGpu Gpu5090() { return new NvidiaGpu { Name = "NVIDIA GeForce RTX 5090", DeviceId = 0x2B8510DE, SubSystemId = 0x416F1458, Bus = 1, Slot = 0, ArchitectureId = 432, ImplementationId = 2, RevisionId = 161, FrameBufferKb = 33389120 }; }

    const string Pin3070Id = "id,2.0:248410DE,00000300,GF - (368,4,161,8192) @ (0)";
    const string PinWindows3070 = "SpecificAdapter=10DE&2484&146B10DE;GpuPreference=1073741824;";

    static FakePinEnv NewPinEnv(string conf = "bst.version=\"5.21\"\nbst.prefer_dedicated_gpu=\"1\"\nbst.other=\"x\"\n")
    {
        var env = new FakePinEnv { Conf = Encoding.UTF8.GetBytes(conf) };
        env.Driver.List.Add(Gpu5090());
        env.Driver.List.Add(Gpu3070());
        return env;
    }

    [TestGroup("BlueStacks GPU pin")]
    static void GpuPinTests()
    {
        // The NVIDIA id string and the Windows value come out exactly as the driver and Windows Settings write them.
        Equal(Pin3070Id, BlueStacksGpuPin.BuildOpenGlGpuId(Gpu3070()), "RTX 3070 OpenGL id string");
        Equal("id,2.0:2B8510DE,00000100,GF - (432,2,161,32607) @ (0)", BlueStacksGpuPin.BuildOpenGlGpuId(Gpu5090()), "RTX 5090 OpenGL id string (VRAM rounds up)");
        var quadro = Gpu3070(); quadro.Name = "NVIDIA RTX A4000"; quadro.Bus = 5; quadro.Slot = 2;
        Equal("id,2.0:248410DE,00000510,NVS - (368,4,161,8192) @ (0)", BlueStacksGpuPin.BuildOpenGlGpuId(quadro), "A non-GeForce card is NVS; bus and slot are packed as bus<<8 | slot<<3");
        Equal("10DE&2484&146B10DE", BlueStacksGpuPin.BuildSpecificAdapter(Gpu3070()), "SpecificAdapter is vendor&device&subsystem");
        Equal(PinWindows3070, BlueStacksGpuPin.BuildWindowsValue(Gpu3070()), "The Windows 'Specific GPU' value");

        // Merge keeps the other pairs and replaces GpuPreference=2 (High performance).
        string merged = BlueStacksGpuPin.MergeWindowsValue("AutoHDREnable=1;GpuPreference=2;", Gpu3070());
        Check(merged.Contains("AutoHDREnable=1;") && merged.Contains("GpuPreference=1073741824;") && merged.Contains("SpecificAdapter=10DE&2484&146B10DE;") && !merged.Contains("GpuPreference=2"), "Merge keeps AutoHDREnable=1, replaces GpuPreference=2, adds SpecificAdapter (" + merged + ")");
        Equal(PinWindows3070, BlueStacksGpuPin.MergeWindowsValue(null, Gpu3070()), "Merging into nothing gives the plain value");
        Check(BlueStacksGpuPin.WindowsValueMatches("AutoHDREnable=1;SpecificAdapter=10de&2484&146b10de;GpuPreference=1073741824;", Gpu3070()), "A matching value is recognised whatever the pair order, case or extra pairs");
        Check(!BlueStacksGpuPin.WindowsValueMatches("GpuPreference=2;", Gpu3070()) && !BlueStacksGpuPin.WindowsValueMatches(null, Gpu3070()), "GpuPreference=2 and a missing value do not match");

        // The conf flag edit changes only that value and keeps line endings and BOM.
        ConfState0();

        // GPU matching
        var ti = Gpu3070(); ti.Name = "NVIDIA GeForce RTX 3070 Ti";
        Equal("NVIDIA GeForce RTX 3070", BlueStacksGpuPin.Match(new[] { ti, Gpu5090(), Gpu3070() }, "rtx 3070").Name, "Matching is case-insensitive and prefers the shortest name");
        Check(BlueStacksGpuPin.Match(new[] { Gpu5090() }, "RTX 3070") == null && BlueStacksGpuPin.Match(new[] { Gpu5090() }, "") == null, "No match gives null");

        // Everything already pinned (the owner's PC): a run changes nothing.
        FakePinEnv env = NewPinEnv();
        env.Registry[env.Player] = PinWindows3070;
        env.Registry[env.GlCheck] = PinWindows3070;
        env.Driver.OpenGl = Pin3070Id;
        GpuPinReport r = BlueStacksGpuPin.Apply("RTX 3070", env, true);
        Check(r.Managed && r.WindowsPinned && r.OpenGlPinned && r.ConfOk && r.Changes.Count == 0 && r.Problems.Count == 0, "Already pinned: nothing to change");
        Check(env.RegistryWrites == 0 && env.Driver.Writes == 0 && env.ConfWrites == 0, "Already pinned: nothing is written");
        Equal("BlueStacks GPU: NVIDIA GeForce RTX 3070 (Windows + OpenGL pinned)", r.Summary, "Pinned status text");
        Equal(env.Player, env.Driver.LastPlayer, "The driver profile is looked up with the full HD-Player.exe path");

        // Nothing pinned yet (and HD-ForceGPU left GpuPreference=2): everything is set, other pairs survive.
        env = NewPinEnv("bst.prefer_dedicated_gpu=\"0\"\r\nbst.keep=\"1\"\r\n");
        env.Registry[env.Player] = "AutoHDREnable=1;GpuPreference=2;";
        r = BlueStacksGpuPin.Apply("RTX 3070", env, true);
        Check(r.WindowsPinned && r.OpenGlPinned && r.ConfOk && r.Problems.Count == 0, "Unpinned: all three parts get pinned");
        Check(BlueStacksGpuPin.WindowsValueMatches(env.Registry[env.Player], Gpu3070()) && env.Registry[env.Player].Contains("AutoHDREnable=1;"), "The player's Windows value is merged");
        Check(env.Registry.ContainsKey(env.GlCheck) && BlueStacksGpuPin.WindowsValueMatches(env.Registry[env.GlCheck], Gpu3070()), "HD-GLCheck.exe is pinned too");
        Equal(Pin3070Id, env.Driver.OpenGl, "The NVIDIA profile is set");
        Equal("bst.prefer_dedicated_gpu=\"1\"\r\nbst.keep=\"1\"\r\n", Encoding.UTF8.GetString(env.Conf), "The conf flag is fixed and the rest is untouched (CRLF kept)");

        // Conf with 0 while BlueStacks runs: reported, not edited. Other parts still pin.
        env = NewPinEnv("bst.prefer_dedicated_gpu=\"0\"\n");
        env.Running = true;
        r = BlueStacksGpuPin.Apply("RTX 3070", env, true);
        Check(!r.ConfOk && env.ConfWrites == 0 && r.WindowsPinned && r.OpenGlPinned, "A running player blocks the conf edit only");
        Check(r.Summary.Contains("WARNING") && r.Summary.Contains("bluestacks.conf"), "The warning names the conf part (" + r.Summary + ")");

        // Read-only status check writes nothing.
        env = NewPinEnv("bst.prefer_dedicated_gpu=\"0\"\n");
        env.Registry[env.Player] = "GpuPreference=2;";
        r = BlueStacksGpuPin.Apply("RTX 3070", env, false);
        Check(!r.WindowsPinned && !r.OpenGlPinned && !r.ConfOk && env.RegistryWrites == 0 && env.Driver.Writes == 0 && env.ConfWrites == 0, "A status check reports the gaps and writes nothing");
        Check(r.Summary.Contains("Windows not pinned") && r.Summary.Contains("OpenGL not pinned"), "The status names each part that is not pinned");

        // Target GPU not found: nothing changes.
        env = NewPinEnv();
        env.Driver.List.Remove(env.Driver.List.First(g => g.Name.Contains("3070")));
        r = BlueStacksGpuPin.Apply("RTX 3070", env, true);
        Check(r.Gpu == null && r.Problems.Count > 0 && env.RegistryWrites == 0 && env.Driver.Writes == 0 && env.ConfWrites == 0, "Target GPU absent: nothing is changed");
        Check(r.Summary.Contains("nothing changed") && r.Summary.Contains("RTX 3070"), "The not-found status says so (" + r.Summary + ")");

        // No NVIDIA driver at all: same, no exception.
        env = NewPinEnv();
        env.Driver.IsAvailable = false;
        r = BlueStacksGpuPin.Apply("RTX 3070", env, true);
        Check(r.Gpu == null && env.RegistryWrites == 0 && env.ConfWrites == 0 && r.Problems.Any(p => p.Contains("nvapi64")), "No NVIDIA driver: nothing changes and the reason is reported");

        // Off: nothing is read or written.
        env = NewPinEnv("bst.prefer_dedicated_gpu=\"0\"\n");
        r = BlueStacksGpuPin.Apply("off", env, true);
        Check(!r.Managed && env.RegistryWrites == 0 && env.Driver.Writes == 0 && env.ConfWrites == 0 && env.Driver.LastPlayer == null, "Off: the pin does nothing");
        Check(BlueStacksGpuPin.IsOff("") && BlueStacksGpuPin.IsOff("Off") && BlueStacksGpuPin.IsOff(BlueStacksGpuPin.OffLabel) && !BlueStacksGpuPin.IsOff("RTX 3070"), "Off choices are recognised");
        Check(!BlueStacksGpuPin.BeforeLaunch("OFF", env).Managed && env.RegistryWrites == 0, "BeforeLaunch with Off does nothing");

        // A failing driver write never throws; the other parts still pin and the warning names OpenGL.
        env = NewPinEnv();
        env.Driver.WriteFails = true;
        r = BlueStacksGpuPin.BeforeLaunch("RTX 3070", env);
        Check(r.WindowsPinned && !r.OpenGlPinned && r.Summary.Contains("OpenGL not pinned") && r.Summary.Contains("driver refused"), "A driver error is a warning, not a failure (" + r.Summary + ")");

        // BlueStacks missing: no exception either.
        env = NewPinEnv();
        env.Player = null;
        r = BlueStacksGpuPin.BeforeLaunch("RTX 3070", env);
        Check(r.Gpu == null && r.Summary.Contains("not found"), "Without BlueStacks nothing happens");

        // Settings: default, Off, old files, normalization, and export (settings.json is the exported file).
        Equal("RTX 3070", new Settings().BlueStacksGpu, "BlueStacks GPU defaults to RTX 3070");
        var old = Json.Deserialize<Settings>("{\"Schema\":1,\"InstanceId\":\"Pie64_2\"}");
        old.Normalize();
        Equal("RTX 3070", old.BlueStacksGpu, "A settings file from an older version gets the default");
        var off = new Settings { BlueStacksGpu = "  " }; off.Normalize();
        Equal("off", off.BlueStacksGpu, "An empty choice is Off");
        var offLabel = new Settings { BlueStacksGpu = BlueStacksGpuPin.OffLabel }; offLabel.Normalize();
        Equal("off", offLabel.BlueStacksGpu, "The Off label is stored as off");
        string path = Path.Combine(scratch, "gpu-settings.json");
        new Settings { BlueStacksGpu = "RTX 4090" }.Save(path);
        Equal("RTX 4090", Settings.Load(path, null).BlueStacksGpu, "The setting round-trips through settings.json, which configuration export/import carries");
    }

    static void ConfState0()
    {
        BlueStacksGpuPin.ConfState state; string current;
        string text = "\uFEFFa=\"1\"\r\nbst.prefer_dedicated_gpu=\"0\"\r\nbst.instance.X.prefer_dedicated_gpu=\"0\"\r\nz=\"2\"";
        string fixedText = BlueStacksGpuPin.SetPreferDedicatedGpu(text, out state, out current);
        Check(state == BlueStacksGpuPin.ConfState.Fixed && current == "0", "A 0 flag is detected");
        Equal("\uFEFFa=\"1\"\r\nbst.prefer_dedicated_gpu=\"1\"\r\nbst.instance.X.prefer_dedicated_gpu=\"0\"\r\nz=\"2\"", fixedText, "Only the global flag changes (no other line, BOM and CRLF kept)");
        BlueStacksGpuPin.SetPreferDedicatedGpu("bst.prefer_dedicated_gpu=\"1\"\n", out state, out current);
        Check(state == BlueStacksGpuPin.ConfState.Ok, "A 1 flag is fine");
        string same = BlueStacksGpuPin.SetPreferDedicatedGpu("x=\"1\"\n", out state, out current);
        Check(state == BlueStacksGpuPin.ConfState.Missing && same == "x=\"1\"\n", "A missing flag is reported, never added");
    }
}
