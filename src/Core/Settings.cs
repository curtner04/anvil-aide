using System;
using System.IO;

namespace AnvilAide.Core
{
    /// <summary>
    /// User settings, stored as settings.json. Add new fields with sensible defaults: files written by
    /// older versions simply keep the default for fields they do not contain. Bump <see cref="CurrentSchema"/>
    /// only for changes that need a migration in <see cref="Normalize"/>.
    /// </summary>
    public sealed class Settings
    {
        public const int CurrentSchema = 1;
        public const int DefaultAdbServerPort = 5038;

        public int Schema = CurrentSchema;

        /// <summary>BlueStacks instance id (for example "Pie64_2"). Empty = not chosen yet.</summary>
        public string InstanceId = "";

        /// <summary>Full path of an adb.exe / HD-Adb.exe to use instead of the one next to BlueStacks. Empty = auto-detect.</summary>
        public string AdbPath = "";

        /// <summary>ADB port of the instance. 0 = read it from bluestacks.conf.</summary>
        public int PortOverride;

        /// <summary>Port of Anvil Aide's own private adb server, so it never fights other adb users (default 5038).</summary>
        public int AdbServerPort = DefaultAdbServerPort;

        /// <summary>
        /// The NVIDIA GPU every BlueStacks instance is pinned to before it starts: a text matched against the GPUs' full names
        /// (case-insensitive, "RTX 3070"), or "off" to leave the GPU alone.
        /// </summary>
        public string BlueStacksGpu = "RTX 3070";

        public double WindowWidth = 980;
        public double WindowHeight = 720;

        /// <summary>What to automate (see <see cref="AutomationSettings"/>).</summary>
        public AutomationSettings Automation = new AutomationSettings();

        /// <summary>Repairs out-of-range values after loading. Never throws.</summary>
        public void Normalize()
        {
            if (InstanceId == null) InstanceId = "";
            if (AdbPath == null) AdbPath = "";
            // Only a missing value (a file from an older version) gets the default; "" and "off" both mean Off.
            if (BlueStacksGpu == null) BlueStacksGpu = "RTX 3070";
            BlueStacksGpu = BlueStacksGpu.Trim();
            if (BlueStacksGpu.Length == 0 || BlueStacksGpu.StartsWith("off - ", StringComparison.OrdinalIgnoreCase)) BlueStacksGpu = "off";
            if (PortOverride < 0 || PortOverride > 65535) PortOverride = 0;
            // 5037 is the default adb server that other tools (and BlueStacks itself) use: Anvil Aide must never share or restart it.
            if (AdbServerPort < 1024 || AdbServerPort > 65535 || AdbServerPort == 5037) AdbServerPort = DefaultAdbServerPort;
            if (double.IsNaN(WindowWidth) || double.IsInfinity(WindowWidth)) WindowWidth = 980;
            if (double.IsNaN(WindowHeight) || double.IsInfinity(WindowHeight)) WindowHeight = 720;
            WindowWidth = Math.Max(760, Math.Min(3000, WindowWidth));
            WindowHeight = Math.Max(560, Math.Min(2000, WindowHeight));
            if (Automation == null) Automation = new AutomationSettings();
            Automation.Normalize();
            Schema = CurrentSchema;
        }

        public static Settings Load()
        {
            return Load(Paths.SettingsFile, null);
        }

        /// <summary>
        /// Loads settings. A missing file gives defaults. A corrupt file falls back to settings.json.previous;
        /// if that is unusable too, the corrupt file is preserved as settings.json.corrupt-&lt;time&gt; and defaults are returned.
        /// <paramref name="warning"/> (optional) receives a human-readable note when anything was repaired.
        /// </summary>
        public static Settings Load(string path, Action<string> warning)
        {
            string text = AtomicFile.ReadAllTextOrNull(path);
            if (text == null) return Defaults();
            Settings loaded;
            if (TryParse(text, out loaded)) return loaded;

            string previous = AtomicFile.ReadAllTextOrNull(AtomicFile.PreviousPath(path));
            if (previous != null && TryParse(previous, out loaded))
            {
                if (warning != null) warning("settings.json was unreadable; restored the previous copy.");
                return loaded;
            }

            string kept = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            try { File.Copy(path, kept, true); } catch (IOException) { kept = null; }
            if (warning != null) warning("settings.json was unreadable; defaults were loaded" + (kept == null ? "." : " and the damaged file was kept as " + Path.GetFileName(kept) + "."));
            return Defaults();
        }

        static Settings Defaults()
        {
            var s = new Settings();
            s.Normalize();
            return s;
        }

        static bool TryParse(string text, out Settings settings)
        {
            if (!Json.TryDeserialize(text, out settings) || settings.Schema > CurrentSchema)
            {
                settings = null;
                return false;
            }
            settings.Normalize();
            return true;
        }

        public void Save()
        {
            Save(Paths.SettingsFile);
        }

        public void Save(string path)
        {
            Normalize();
            AtomicFile.WriteAllText(path, Json.SerializeIndented(this));
        }
    }
}
