using System;
using System.IO;

namespace AnvilAide.Core
{
    /// <summary>
    /// Where Anvil Aide keeps its files: %LOCALAPPDATA%\Anvil Aide\data. This is the folder the
    /// Configuration Transfer helper exports and imports. Tests redirect it with <see cref="UseRoot"/>.
    /// </summary>
    public static class Paths
    {
        static string data = DefaultData();

        static string DefaultData()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Anvil Aide", "data");
        }

        /// <summary>The data folder (settings, state, logs, history, diagnostics).</summary>
        public static string Data { get { return data; } }
        public static string SettingsFile { get { return Path.Combine(data, "settings.json"); } }
        public static string StateFile { get { return Path.Combine(data, "state.json"); } }
        public static string Logs { get { return Path.Combine(data, "logs"); } }
        public static string History { get { return Path.Combine(data, "history"); } }
        public static string Diagnostics { get { return Path.Combine(data, "diagnostics"); } }

        /// <summary>Redirects every path under a different data folder (tests only).</summary>
        public static void UseRoot(string dataFolder)
        {
            data = Path.GetFullPath(dataFolder);
        }

        public static void ResetToDefault()
        {
            data = DefaultData();
        }
    }
}
