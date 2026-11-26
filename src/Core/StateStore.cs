using System;
using System.Collections.Generic;
using System.IO;

namespace AnvilAide.Core
{
    /// <summary>
    /// Runtime state that must survive a restart (deadlines, tree maps, counters). Skeleton for now:
    /// later waves add typed sections. Dates are stored as ISO-8601 UTC strings so JSON stays portable.
    /// </summary>
    public sealed class AppState
    {
        public int Schema = 1;

        /// <summary>Named deadlines (task name to ISO-8601 UTC time), for example "eggLeft".</summary>
        public Dictionary<string, string> Deadlines = new Dictionary<string, string>();

        /// <summary>Last successful read-only connection check, ISO-8601 UTC. Empty = never.</summary>
        public string LastConnectionCheckUtc = "";
    }

    /// <summary>Loads and saves <see cref="AppState"/> atomically. All access is serialised by a lock.</summary>
    public sealed class StateStore
    {
        readonly string path;
        readonly object gate = new object();
        AppState state;

        public StateStore() : this(Paths.StateFile) { }

        public StateStore(string path)
        {
            this.path = path;
        }

        /// <summary>Reads the file (or the .previous copy, or an empty state) and returns the live object.</summary>
        public AppState Load()
        {
            lock (gate)
            {
                AppState loaded;
                string text = AtomicFile.ReadAllTextOrNull(path);
                if (text != null && Json.TryDeserialize(text, out loaded)) { state = loaded; }
                else
                {
                    string previous = AtomicFile.ReadAllTextOrNull(AtomicFile.PreviousPath(path));
                    state = previous != null && Json.TryDeserialize(previous, out loaded) ? loaded : new AppState();
                }
                if (state.Deadlines == null) state.Deadlines = new Dictionary<string, string>();
                return state;
            }
        }

        /// <summary>Applies a change and saves it in one step so readers never see a half-updated state.</summary>
        public void Update(Action<AppState> change)
        {
            lock (gate)
            {
                if (state == null) Load();
                change(state);
                AtomicFile.WriteAllText(path, Json.SerializeIndented(state));
            }
        }

        public DateTime? GetDeadline(string name)
        {
            lock (gate)
            {
                if (state == null) Load();
                string text;
                DateTime value;
                if (state.Deadlines.TryGetValue(name, out text) &&
                    DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out value))
                    return value;
                return null;
            }
        }

        public void SetDeadline(string name, DateTime utc)
        {
            Update(s => s.Deadlines[name] = utc.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
