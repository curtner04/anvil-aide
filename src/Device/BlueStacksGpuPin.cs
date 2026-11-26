using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AnvilAide.Core;

namespace AnvilAide.Device
{
    /// <summary>The PC side of the BlueStacks GPU pin (registry, driver profile, bluestacks.conf, processes). Tests use a fake.</summary>
    public interface IGpuPinEnvironment
    {
        INvidiaDriver Nvidia { get; }
        /// <summary>Full path of HD-Player.exe, or null when BlueStacks is not installed.</summary>
        string PlayerPath { get; }
        /// <summary>Full path of HD-GLCheck.exe, or null when it is not there.</summary>
        string GlCheckPath { get; }
        /// <summary>HKCU\Software\Microsoft\DirectX\UserGpuPreferences value named with the exe's full path, or null.</summary>
        string ReadGpuPreference(string exePath);
        void WriteGpuPreference(string exePath, string value);
        string ConfPath { get; }
        /// <summary>The raw bytes of bluestacks.conf, or null when it does not exist.</summary>
        byte[] ReadConf();
        void WriteConf(byte[] bytes);
        bool PlayerRunning();
    }

    /// <summary>What a pin check or pin run found and did.</summary>
    public sealed class GpuPinReport
    {
        /// <summary>False when the setting is Off.</summary>
        public bool Managed;
        public string Target = "";
        public NvidiaGpu Gpu;
        public bool WindowsPinned;
        public bool OpenGlPinned;
        public bool ConfOk;
        public readonly List<string> Changes = new List<string>();
        public readonly List<string> Problems = new List<string>();
        public string Summary = "";
    }

    /// <summary>
    /// Pins every BlueStacks instance to one NVIDIA GPU (default "RTX 3070") before each start of HD-Player.exe. Two independent mechanisms
    /// decide the GPU and both are set: the Windows per-app GPU preference (DXGI, D3D11, the Vulkan device order) and the NVIDIA driver profile
    /// "Preferred OpenGL GPU" (NVIDIA OpenGL ignores the Windows preference, and BlueStacks renders the game through a host OpenGL context).
    /// A third check keeps bluestacks.conf at bst.prefer_dedicated_gpu="1" (with "0" BlueStacks' Vulkan picker chose the integrated GPU).
    /// The pin never blocks a launch, never stops or touches a running instance, and sends no input: it takes effect at the next instance start.
    /// </summary>
    public static class BlueStacksGpuPin
    {
        public const string DefaultTarget = "RTX 3070";
        public const string OffValue = "off";
        public const string OffLabel = "Off - Don't manage the BlueStacks GPU";
        /// <summary>The Windows Settings value for "Specific GPU".</summary>
        public const string SpecificGpuPreference = "1073741824";

        public static bool IsOff(string target)
        {
            string t = (target ?? "").Trim();
            return t.Length == 0 || string.Equals(t, OffValue, StringComparison.OrdinalIgnoreCase) || t.StartsWith("off - ", StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------------------------ pure builders

        /// <summary>The NVIDIA "Preferred OpenGL GPU" string, for example <c>id,2.0:248410DE,00000300,GF - (368,4,161,8192) @ (0)</c>.</summary>
        public static string BuildOpenGlGpuId(NvidiaGpu gpu)
        {
            uint busSlot = (gpu.Bus << 8) | (gpu.Slot << 3);
            uint megabytes = (gpu.FrameBufferKb + 1023u) / 1024u;
            string kind = gpu.Name.IndexOf("GeForce", StringComparison.OrdinalIgnoreCase) >= 0 ? "GF" : "NVS";
            return string.Format(CultureInfo.InvariantCulture, "id,2.0:{0:X8},{1:X8},{2} - ({3},{4},{5},{6}) @ (0)",
                gpu.DeviceId, busSlot, kind, gpu.ArchitectureId, gpu.ImplementationId, gpu.RevisionId, megabytes);
        }

        /// <summary><c>SpecificAdapter=VVVV&amp;DDDD&amp;SSSSSSSS</c> from the NVAPI ids (the PCI DeviceId holds the vendor in its low 16 bits).</summary>
        public static string BuildSpecificAdapter(NvidiaGpu gpu)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:X4}&{1:X4}&{2:X8}", gpu.DeviceId & 0xFFFF, gpu.DeviceId >> 16, gpu.SubSystemId);
        }

        /// <summary>The value Windows Settings writes for "Specific GPU".</summary>
        public static string BuildWindowsValue(NvidiaGpu gpu)
        {
            return "SpecificAdapter=" + BuildSpecificAdapter(gpu) + ";GpuPreference=" + SpecificGpuPreference + ";";
        }

        static List<KeyValuePair<string, string>> ParsePairs(string value)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            foreach (string part in (value ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                pairs.Add(new KeyValuePair<string, string>(part.Substring(0, eq).Trim(), part.Substring(eq + 1).Trim()));
            }
            return pairs;
        }

        static string Get(List<KeyValuePair<string, string>> pairs, string key)
        {
            foreach (var p in pairs) if (string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) return p.Value;
            return null;
        }

        /// <summary>True when the existing value already selects exactly this adapter (other pairs such as AutoHDREnable are irrelevant).</summary>
        public static bool WindowsValueMatches(string existing, NvidiaGpu gpu)
        {
            var pairs = ParsePairs(existing);
            return string.Equals(Get(pairs, "SpecificAdapter"), BuildSpecificAdapter(gpu), StringComparison.OrdinalIgnoreCase)
                && string.Equals(Get(pairs, "GpuPreference"), SpecificGpuPreference, StringComparison.Ordinal);
        }

        /// <summary>
        /// Merges the pin into an existing value: SpecificAdapter and GpuPreference are set, every other "k=v;" pair (AutoHDREnable...) is kept.
        /// </summary>
        public static string MergeWindowsValue(string existing, NvidiaGpu gpu)
        {
            var pairs = ParsePairs(existing);
            var wanted = new[] {
                new KeyValuePair<string, string>("SpecificAdapter", BuildSpecificAdapter(gpu)),
                new KeyValuePair<string, string>("GpuPreference", SpecificGpuPreference) };
            var sb = new StringBuilder();
            foreach (var p in pairs)
            {
                string value = p.Value;
                foreach (var w in wanted) if (string.Equals(p.Key, w.Key, StringComparison.OrdinalIgnoreCase)) value = w.Value;
                sb.Append(p.Key).Append('=').Append(value).Append(';');
            }
            foreach (var w in wanted) if (Get(pairs, w.Key) == null) sb.Append(w.Key).Append('=').Append(w.Value).Append(';');
            return sb.ToString();
        }

        /// <summary>Finds the GPU whose full name contains the target text (case-insensitive); the shortest name wins ("RTX 3070" before "RTX 3070 Ti").</summary>
        public static NvidiaGpu Match(IEnumerable<NvidiaGpu> gpus, string target)
        {
            string t = (target ?? "").Trim();
            if (t.Length == 0 || gpus == null) return null;
            return gpus.Where(g => g.Name != null && g.Name.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(g => g.Name.Length).FirstOrDefault();
        }

        public enum ConfState { Ok, Fixed, Missing, FixNeedsPlayerStopped, Unreadable }

        static readonly Regex PreferDedicated = new Regex("^(bst\\.prefer_dedicated_gpu=\")([^\"\\r\\n]*)(\")", RegexOptions.Multiline | RegexOptions.CultureInvariant);

        /// <summary>
        /// Reads the flag from bluestacks.conf text. Returns the text with only that value changed from "0" to "1" (everything else, including
        /// line endings, byte for byte). The text must be a lossless one-byte-per-char decoding of the file.
        /// </summary>
        public static string SetPreferDedicatedGpu(string text, out ConfState state, out string current)
        {
            current = null;
            state = ConfState.Missing;
            Match m = PreferDedicated.Match(text ?? "");
            if (!m.Success) return text;
            current = m.Groups[2].Value;
            if (current == "1") { state = ConfState.Ok; return text; }
            if (current != "0") { state = ConfState.Unreadable; return text; }
            state = ConfState.Fixed;
            return text.Substring(0, m.Groups[2].Index) + "1" + text.Substring(m.Groups[2].Index + m.Groups[2].Length);
        }

        // ------------------------------------------------------------------------------------ the pin

        /// <summary>Applies the pin (when <paramref name="write"/>) or only checks it. Never throws.</summary>
        public static GpuPinReport Apply(string target, IGpuPinEnvironment env, bool write)
        {
            var report = new GpuPinReport { Target = (target ?? "").Trim() };
            try
            {
                if (IsOff(target))
                {
                    report.Summary = "BlueStacks GPU: not managed (Off).";
                    return report;
                }
                report.Managed = true;
                string player = env.PlayerPath;
                if (player == null)
                {
                    report.Problems.Add("BlueStacks is not installed (HD-Player.exe not found)");
                    report.Summary = "BlueStacks GPU: BlueStacks was not found; nothing changed.";
                    return report;
                }
                INvidiaDriver nvidia = env.Nvidia;
                List<NvidiaGpu> gpus = null;
                try { if (nvidia != null && nvidia.Available) gpus = nvidia.Gpus(); }
                catch (Exception ex) { report.Problems.Add("could not list the NVIDIA GPUs: " + ex.Message); }
                if (gpus == null && nvidia != null && !nvidia.Available && !string.IsNullOrEmpty(nvidia.Problem)) report.Problems.Add(nvidia.Problem);
                report.Gpu = Match(gpus, report.Target);
                if (report.Gpu == null)
                {
                    string have = gpus == null || gpus.Count == 0 ? "no NVIDIA GPU found" : "found " + string.Join(", ", gpus.Select(g => g.Name));
                    report.Problems.Add("no NVIDIA GPU matches \"" + report.Target + "\" (" + have + ")");
                    report.Summary = "BlueStacks GPU: no NVIDIA GPU matching \"" + report.Target + "\" was found; nothing changed.";
                    return report;
                }
                NvidiaGpu gpu = report.Gpu;

                // 1. Windows per-app GPU preference (re-asserted every launch: BlueStacks' HD-ForceGPU.exe can write "GpuPreference=2;").
                bool windowsOk = true;
                foreach (string exe in new[] { player, env.GlCheckPath })
                {
                    if (exe == null) continue;
                    try
                    {
                        string existing = env.ReadGpuPreference(exe);
                        if (WindowsValueMatches(existing, gpu)) continue;
                        if (write)
                        {
                            env.WriteGpuPreference(exe, MergeWindowsValue(existing, gpu));
                            report.Changes.Add("Windows GPU preference set for " + Path.GetFileName(exe));
                        }
                        else windowsOk = false;
                    }
                    catch (Exception ex) { windowsOk = false; report.Problems.Add("Windows GPU preference for " + Path.GetFileName(exe) + ": " + ex.Message); }
                }
                report.WindowsPinned = windowsOk;
                if (!windowsOk && !write) report.Problems.Add("the Windows GPU preference is not set to the " + gpu.Name);

                // 2. NVIDIA driver profile "Preferred OpenGL GPU".
                try
                {
                    string wanted = BuildOpenGlGpuId(gpu);
                    string existing = nvidia.ReadOpenGlGpu(player);
                    if (string.Equals(existing, wanted, StringComparison.Ordinal)) report.OpenGlPinned = true;
                    else if (write)
                    {
                        nvidia.WriteOpenGlGpu(player, wanted);
                        report.OpenGlPinned = true;
                        report.Changes.Add("NVIDIA Preferred OpenGL GPU set");
                    }
                    else report.Problems.Add("the NVIDIA OpenGL GPU preference is not set to the " + gpu.Name);
                }
                catch (Exception ex) { report.Problems.Add("NVIDIA OpenGL GPU preference: " + ex.Message); }

                // 3. bluestacks.conf keeps bst.prefer_dedicated_gpu="1".
                report.ConfOk = CheckConf(env, write, report);
            }
            catch (Exception ex)
            {
                report.Problems.Add("unexpected error: " + ex.Message);
            }
            report.Summary = BuildSummary(report);
            return report;
        }

        static bool CheckConf(IGpuPinEnvironment env, bool write, GpuPinReport report)
        {
            try
            {
                byte[] bytes = env.ReadConf();
                if (bytes == null) { report.Problems.Add("bluestacks.conf was not found"); return false; }
                // Latin-1 maps every byte to one char, so the file (UTF-8 text, BOM, line endings) survives a round trip unchanged.
                Encoding latin1 = Encoding.GetEncoding(28591);
                ConfState state; string current;
                string changed = SetPreferDedicatedGpu(latin1.GetString(bytes), out state, out current);
                switch (state)
                {
                    case ConfState.Ok: return true;
                    case ConfState.Missing: report.Problems.Add("bluestacks.conf has no bst.prefer_dedicated_gpu line"); return false;
                    case ConfState.Unreadable: report.Problems.Add("bst.prefer_dedicated_gpu is \"" + current + "\" (expected \"1\")"); return false;
                }
                if (!write) { report.Problems.Add("bst.prefer_dedicated_gpu is \"0\" (BlueStacks may use the integrated GPU)"); return false; }
                if (env.PlayerRunning())
                {
                    report.Problems.Add("bst.prefer_dedicated_gpu is \"0\" but BlueStacks is running; it is fixed at a start when no instance runs");
                    return false;
                }
                env.WriteConf(latin1.GetBytes(changed));
                report.Changes.Add("bluestacks.conf prefer_dedicated_gpu set to 1");
                return true;
            }
            catch (Exception ex) { report.Problems.Add("bluestacks.conf: " + ex.Message); return false; }
        }

        static string BuildSummary(GpuPinReport r)
        {
            string name = r.Gpu == null ? r.Target : r.Gpu.Name;
            var missing = new List<string>();
            if (!r.WindowsPinned) missing.Add("Windows not pinned");
            if (!r.OpenGlPinned) missing.Add("OpenGL not pinned");
            if (!r.ConfOk) missing.Add("bluestacks.conf prefer_dedicated_gpu not 1");
            if (missing.Count == 0) return "BlueStacks GPU: " + name + " (Windows + OpenGL pinned)";
            return "BlueStacks GPU: " + name + " - WARNING: " + string.Join(", ", missing) + (r.Problems.Count > 0 ? " (" + string.Join("; ", r.Problems) + ")" : "");
        }

        // ------------------------------------------------------------------------------------ real entry points

        /// <summary>
        /// Called right before HD-Player.exe is started. Never throws and never blocks the launch: errors become log warnings.
        /// </summary>
        public static GpuPinReport BeforeLaunch(string target)
        {
            return BeforeLaunch(target, new RealGpuPinEnvironment());
        }

        public static GpuPinReport BeforeLaunch(string target, IGpuPinEnvironment env)
        {
            try
            {
                GpuPinReport report = Apply(target, env, true);
                if (!report.Managed) return report;
                foreach (string change in report.Changes) Log.Info("BlueStacks GPU pin: " + change);
                if (report.Gpu == null || report.Problems.Count > 0) Log.Warn(report.Summary);
                else Log.Info(report.Summary);
                return report;
            }
            catch (Exception ex)
            {
                Log.Warn("BlueStacks GPU pin failed (the start continues): " + ex.Message);
                return new GpuPinReport { Summary = "BlueStacks GPU: the pin failed: " + ex.Message };
            }
        }

        /// <summary>The status for Settings: a read-only check, no writes.</summary>
        public static GpuPinReport CheckStatus(string target)
        {
            return Apply(target, new RealGpuPinEnvironment(), false);
        }

        /// <summary>Full names of the installed NVIDIA GPUs (empty when there is no NVIDIA driver). Never throws.</summary>
        public static List<string> DetectedGpuNames()
        {
            try
            {
                var driver = new NvApiDriver();
                return driver.Available ? driver.Gpus().Select(g => g.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList() : new List<string>();
            }
            catch (Exception) { return new List<string>(); }
        }
    }

    /// <summary>The real PC: registry, NVAPI, the BlueStacks folders and processes.</summary>
    public sealed class RealGpuPinEnvironment : IGpuPinEnvironment
    {
        const string PreferencesKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
        readonly NvApiDriver nvidia = new NvApiDriver();

        public INvidiaDriver Nvidia { get { return nvidia; } }
        public string PlayerPath { get { return BlueStacksConfig.FindPlayer(); } }

        public string GlCheckPath
        {
            get
            {
                string dir = BlueStacksConfig.InstallDirectory();
                string path = dir == null ? null : Path.Combine(dir, "HD-GLCheck.exe");
                return path != null && File.Exists(path) ? path : null;
            }
        }

        public string ReadGpuPreference(string exePath)
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(PreferencesKey))
                return key == null ? null : key.GetValue(exePath) as string;
        }

        public void WriteGpuPreference(string exePath, string value)
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(PreferencesKey))
                key.SetValue(exePath, value, Microsoft.Win32.RegistryValueKind.String);
        }

        public string ConfPath { get { return BlueStacksConfig.DefaultPath; } }

        public byte[] ReadConf()
        {
            string path = ConfPath;
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        public void WriteConf(byte[] bytes)
        {
            // Write a sibling temp file, then swap it in, so a crash or a concurrent reader never sees a truncated conf.
            // If the folder will not let us create a file (permissions), fall back to the small in-place rewrite.
            string path = ConfPath, temp = path + ".aa-tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                File.Replace(temp, path, null);
            }
            catch (Exception ex)
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
                Log.Warn("bluestacks.conf atomic replace failed (" + ex.Message + "); rewriting in place");
                File.WriteAllBytes(path, bytes);
            }
        }

        public bool PlayerRunning() { return BlueStacksInstance.AnyPlayerRunning(); }
    }
}
