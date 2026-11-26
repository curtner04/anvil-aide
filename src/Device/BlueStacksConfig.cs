using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Win32;

namespace AnvilAide.Device
{
    /// <summary>One BlueStacks instance as described by bluestacks.conf.</summary>
    public sealed class BlueStacksInstanceInfo
    {
        /// <summary>The internal id, for example "Pie64_2".</summary>
        public string Id = "";
        /// <summary>The name shown in the BlueStacks window title and Multi-Instance Manager, for example "Forge Masters".</summary>
        public string DisplayName = "";
        /// <summary>bst.instance.&lt;id&gt;.status.adb_port: the live port while the instance runs (0 = absent).</summary>
        public int StatusAdbPort;
        /// <summary>bst.instance.&lt;id&gt;.adb_port: the configured port (0 = absent).</summary>
        public int ConfiguredAdbPort;
        /// <summary>Framebuffer size from the conf. Note: this is the physical (landscape) size, not the portrait screenshot size.</summary>
        public int Width, Height;
        public int Dpi;

        /// <summary>The port to connect to: the live status port when present, else the configured one (0 = unknown).</summary>
        public int AdbPort { get { return StatusAdbPort > 0 ? StatusAdbPort : ConfiguredAdbPort; } }

        /// <summary>The name to show in the UI: the display name, or the id when BlueStacks has none.</summary>
        public string Label { get { return string.IsNullOrEmpty(DisplayName) ? Id : DisplayName; } }

        public override string ToString() { return Label + " (" + Id + ", port " + AdbPort + ")"; }
    }

    /// <summary>
    /// Reads C:\ProgramData\BlueStacks_nxt\bluestacks.conf (flat key="value" lines) and finds the BlueStacks
    /// install folder. Everything is tolerant: a missing or odd file gives an empty result, never an exception.
    /// </summary>
    public sealed class BlueStacksConfig
    {
        const string InstancePrefix = "bst.instance.";

        public readonly List<BlueStacksInstanceInfo> Instances = new List<BlueStacksInstanceInfo>();

        /// <summary>bst.enable_adb_access: the "Android Debug Bridge" switch in BlueStacks Settings > Advanced.</summary>
        public bool AdbEnabled;

        /// <summary>True when a configuration file was found and read.</summary>
        public bool Found;

        /// <summary>The file that was read, or the default location when none exists.</summary>
        public string Path = "";

        public static string DefaultPath
        {
            get
            {
                string dataFolder = RegistryValue("UserDefinedDir");
                if (string.IsNullOrEmpty(dataFolder))
                    dataFolder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BlueStacks_nxt");
                return System.IO.Path.Combine(dataFolder, "bluestacks.conf");
            }
        }

        public static BlueStacksConfig Load()
        {
            return Load(DefaultPath);
        }

        public static BlueStacksConfig Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    // BlueStacks rewrites this file while it runs; share-read so we never block it.
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(stream))
                    {
                        var config = Parse(reader.ReadToEnd());
                        config.Path = path; config.Found = true;
                        return config;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return new BlueStacksConfig { Path = path };
        }

        /// <summary>Parses the text of a bluestacks.conf.</summary>
        public static BlueStacksConfig Parse(string text)
        {
            var config = new BlueStacksConfig { Found = true };
            var byId = new Dictionary<string, BlueStacksInstanceInfo>(StringComparer.OrdinalIgnoreCase);
            if (text == null) return config;
            foreach (string rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string value = line.Substring(eq + 1).Trim();
                if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"') value = value.Substring(1, value.Length - 2);

                if (key == "bst.enable_adb_access") { config.AdbEnabled = value == "1"; continue; }
                if (!key.StartsWith(InstancePrefix, StringComparison.Ordinal)) continue;

                string rest = key.Substring(InstancePrefix.Length);
                int dot = rest.IndexOf('.');
                if (dot <= 0) continue;
                string id = rest.Substring(0, dot), property = rest.Substring(dot + 1);

                BlueStacksInstanceInfo info;
                if (!byId.TryGetValue(id, out info))
                {
                    info = new BlueStacksInstanceInfo { Id = id };
                    byId[id] = info;
                    config.Instances.Add(info);
                }
                switch (property)
                {
                    case "display_name": info.DisplayName = value; break;
                    case "adb_port": info.ConfiguredAdbPort = ToInt(value); break;
                    case "status.adb_port": info.StatusAdbPort = ToInt(value); break;
                    case "fb_width": info.Width = ToInt(value); break;
                    case "fb_height": info.Height = ToInt(value); break;
                    case "dpi": info.Dpi = ToInt(value); break;
                }
            }
            // The conf also holds bookkeeping keys under bst.instance.* ids that are not instances; keep only real ones.
            config.Instances.RemoveAll(i => string.IsNullOrEmpty(i.DisplayName) && i.AdbPort == 0 && i.Width == 0);
            return config;
        }

        static int ToInt(string s)
        {
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        /// <summary>Finds an instance by id (case-insensitive); null when absent.</summary>
        public BlueStacksInstanceInfo Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            return Instances.Find(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// True when <paramref name="port"/> is the adb port (live or configured) of any instance other than <paramref name="instanceId"/>.
        /// The adb port decides which emulator receives the taps and the game launch, so a manual port override that names another
        /// instance's port (the owner's "The Tower" or "Galaxy Defense") must never be used.
        /// </summary>
        public bool PortBelongsToAnotherInstance(string instanceId, int port)
        {
            if (port <= 0) return false;
            foreach (BlueStacksInstanceInfo i in Instances)
            {
                if (!string.IsNullOrEmpty(instanceId) && string.Equals(i.Id, instanceId, StringComparison.OrdinalIgnoreCase)) continue;
                if (i.StatusAdbPort == port || i.ConfiguredAdbPort == port) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- install folder

        /// <summary>The BlueStacks program folder (registry InstallDir, else Program Files), or null when not installed.</summary>
        public static string InstallDirectory()
        {
            string fromRegistry = RegistryValue("InstallDir");
            if (!string.IsNullOrEmpty(fromRegistry) && Directory.Exists(fromRegistry)) return fromRegistry.TrimEnd('\\');
            string fallback = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BlueStacks_nxt");
            return Directory.Exists(fallback) ? fallback : null;
        }

        /// <summary>BlueStacks' bundled adb (HD-Adb.exe), or null when it cannot be found.</summary>
        public static string FindAdb()
        {
            string dir = InstallDirectory();
            if (dir == null) return null;
            string path = System.IO.Path.Combine(dir, "HD-Adb.exe");
            return File.Exists(path) ? path : null;
        }

        /// <summary>BlueStacks' player (HD-Player.exe), or null when it cannot be found.</summary>
        public static string FindPlayer()
        {
            string dir = InstallDirectory();
            if (dir == null) return null;
            string path = System.IO.Path.Combine(dir, "HD-Player.exe");
            return File.Exists(path) ? path : null;
        }

        static string RegistryValue(string name)
        {
            try
            {
                using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var key = hive.OpenSubKey(@"SOFTWARE\BlueStacks_nxt"))
                    return key == null ? null : key.GetValue(name) as string;
            }
            catch (Exception) { return null; }
        }
    }
}
