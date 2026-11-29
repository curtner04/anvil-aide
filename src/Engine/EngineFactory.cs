using System;
using System.Collections.Generic;
using AnvilAide.Core;
using AnvilAide.Remote;
using AnvilAide.Tasks;

namespace AnvilAide.Engine
{
    /// <summary>
    /// Everything the engine plugs into. Every member has a real default (BlueStacks, adb, Windows OCR, the real task list, the network
    /// notifier); tests replace them with fakes. A null member means "use the real one".
    /// </summary>
    public sealed class EngineServices
    {
        public IClock Clock;
        public IInstanceController Instance;
        public IGameLink Link;
        /// <summary>The tasks to schedule. Null = <see cref="TaskRegistry.CreateAll"/>. Any set works, including an empty one.</summary>
        public IList<ITask> Tasks;
        public INotifyTransport NotifyTransport;
        public StateStore State;
        public KnowledgeStore KnowledgeStore;
        public FileHistory History;
        /// <summary>Taught routines and screens (0.6.0). Null = data\taught.</summary>
        public AnvilAide.Teach.TeachStore TeachStore;
        /// <summary>Waits inside a round (ms). Null = a real wait that Dispose and Pause can interrupt. Tests pass a fake-clock advance.</summary>
        public Action<int> Sleep;
        /// <summary>False in tests: no engine thread; the test calls <c>EngineHost.Iterate()</c> itself and manual taps run inline.</summary>
        public bool StartThread = true;
        /// <summary>Start the phone server when its options say so (tests leave it off unless they test that).</summary>
        public bool StartRemote = true;
        public RemoteOptions RemoteOptions;
        /// <summary>The app version for the status page. Null = the entry assembly's version.</summary>
        public string Version;
    }

    /// <summary>
    /// A one-shot "the engine was running when Restart was pressed" marker. Restart stops the engine (idle guard), so without it the relaunched
    /// app would sit stopped until someone pressed Start. The new process starts the engine again (a soft start) and deletes the marker.
    /// </summary>
    public static class RestartResume
    {
        static string FilePath { get { return System.IO.Path.Combine(Paths.Data, "resume-after-restart.flag"); } }

        /// <summary>Called by Restart just before the window closes.</summary>
        public static void Mark()
        {
            try { System.IO.Directory.CreateDirectory(Paths.Data); System.IO.File.WriteAllText(FilePath, DateTime.UtcNow.ToString("o")); }
            catch (Exception ex) { Log.Warn("Could not remember that the engine was running: " + ex.Message); }
        }

        /// <summary>True once when a Restart left the marker (and removes it). A marker older than 10 minutes is stale and ignored.</summary>
        public static bool Consume()
        {
            try
            {
                string p = FilePath;
                if (!System.IO.File.Exists(p)) return false;
                DateTime written = System.IO.File.GetLastWriteTimeUtc(p);
                System.IO.File.Delete(p);
                return DateTime.UtcNow - written < TimeSpan.FromMinutes(10);
            }
            catch (Exception) { return false; }
        }

        public static void Clear() { try { if (System.IO.File.Exists(FilePath)) System.IO.File.Delete(FilePath); } catch (Exception) { } }
    }

    /// <summary>Builds the real engine-backed host for the app.</summary>
    public static class EngineFactory
    {
        /// <summary>The app version shown on the phone's status page. The app may set it (Release.Version); when null the entry assembly's version is used.</summary>
        public static string Version;

        /// <summary>
        /// Creates the real host over BlueStacks/ADB/Windows OCR with the real tasks (Tasks.TaskRegistry.CreateAll()). Sends no input and
        /// starts no instance by itself: the engine only acts on Start/Run now, or on its own timers once started. When
        /// <c>Settings.Automation.Rounds.AutoStart</c> is on, the engine is started (soft: no forced round; due timers run as usual).
        /// </summary>
        public static IDesktopHost Create(Settings settings)
        {
            var host = new EngineHost(settings ?? Settings.Load(), new EngineServices { Version = Version });
            host.ApplyAutoStart();
            if (RestartResume.Consume() && !host.GetStatus().Running) host.ResumeAfterRestart();
            return host;
        }
    }
}
