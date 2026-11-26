using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using AnvilAide.Core;

namespace AnvilAide.Device
{
    /// <summary>
    /// Detects, starts and closes ONE BlueStacks instance. Every operation targets only the given instance:
    /// an HD-Player process is attributed to an instance when its window title equals the instance's display
    /// name, or when this app started it. Other instances (the owner's "The Tower" and "Galaxy Defense") are never touched.
    /// BlueStacks does not expose its player command lines, so the window title is the reliable identity.
    /// </summary>
    public static class BlueStacksInstance
    {
        const string PlayerProcessName = "HD-Player";

        // Processes this app started, by instance id (pid and start time). Lets us find an instance whose window has no
        // title yet. The start time guards against pid reuse: once our process is gone, a new process that happens to get
        // the same pid (possibly another instance's player) must never be attributed to this instance.
        static readonly Dictionary<string, KeyValuePair<int, DateTime>> Started = new Dictionary<string, KeyValuePair<int, DateTime>>(StringComparer.OrdinalIgnoreCase);
        static readonly object Gate = new object();

        /// <summary>
        /// Decides whether a player process belongs to an instance. Pure function, so it is unit-tested.
        /// </summary>
        public static bool Belongs(string windowTitle, int processId, BlueStacksInstanceInfo instance, int startedProcessId)
        {
            if (startedProcessId != 0 && processId == startedProcessId) return true;
            return !string.IsNullOrEmpty(instance.DisplayName) && string.Equals(windowTitle, instance.DisplayName, StringComparison.Ordinal);
        }

        /// <summary>The player processes that belong to this instance. The caller owns (and must dispose) the returned objects.</summary>
        public static List<Process> FindPlayers(BlueStacksInstanceInfo instance)
        {
            KeyValuePair<int, DateTime> started;
            lock (Gate) { if (!Started.TryGetValue(instance.Id, out started)) started = new KeyValuePair<int, DateTime>(0, DateTime.MinValue); }
            var matches = new List<Process>();
            foreach (Process p in Process.GetProcessesByName(PlayerProcessName))
            {
                bool keep = false;
                try
                {
                    // The remembered pid only counts for the very process we started (same start time).
                    int startedPid = started.Key != 0 && p.Id == started.Key && p.StartTime.ToUniversalTime() == started.Value ? started.Key : 0;
                    keep = Belongs(p.MainWindowTitle, p.Id, instance, startedPid);
                }
                catch (InvalidOperationException) { }   // exited while we looked
                catch (System.ComponentModel.Win32Exception) { }
                if (keep) matches.Add(p); else p.Dispose();
            }
            return matches;
        }

        /// <summary>True when any HD-Player process runs (any instance). Read-only; used to keep bluestacks.conf from being edited under a running BlueStacks.</summary>
        public static bool AnyPlayerRunning()
        {
            Process[] players = Process.GetProcessesByName(PlayerProcessName);
            try { return players.Length > 0; }
            finally { foreach (Process p in players) p.Dispose(); }
        }

        public static bool IsRunning(BlueStacksInstanceInfo instance)
        {
            var players = FindPlayers(instance);
            try { return players.Count > 0; }
            finally { foreach (var p in players) p.Dispose(); }
        }

        /// <summary>
        /// Starts the instance (HD-Player.exe --instance &lt;id&gt;) unless it already runs. Returns immediately;
        /// the game still needs time to boot, so callers wait for ADB and the game screen.
        /// </summary>
        public static void Start(BlueStacksInstanceInfo instance)
        {
            Start(instance, false);
        }

        /// <summary>
        /// Starts the instance unless it already runs. With <paramref name="launchGame"/> the player is also told to start the
        /// game once Android is up (<c>--cmd launchApp --package ...</c>, verified live: game in focus ~16 s after the start).
        /// </summary>
        public static void Start(BlueStacksInstanceInfo instance, bool launchGame)
        {
            string gpu = BlueStacksGpuPin.DefaultTarget;
            try { gpu = Settings.Load().BlueStacksGpu; } catch (Exception) { }
            Start(instance, launchGame, gpu);
        }

        /// <summary>
        /// Starts the instance. <paramref name="gpuTarget"/> is the "BlueStacks GPU" setting: right before HD-Player.exe is started the GPU
        /// pin is applied (it never blocks the start and touches no running instance). This is the only place that starts HD-Player.exe.
        /// </summary>
        public static void Start(BlueStacksInstanceInfo instance, bool launchGame, string gpuTarget)
        {
            if (IsRunning(instance)) return;
            string player = BlueStacksConfig.FindPlayer();
            if (player == null) throw new InvalidOperationException("BlueStacks is not installed (HD-Player.exe not found).");
            BlueStacksGpuPin.BeforeLaunch(gpuTarget);
            Log.Info("Starting BlueStacks instance " + instance.Id + " (" + instance.DisplayName + ")" + (launchGame ? " and the game" : ""));
            string arguments = "--instance " + instance.Id + (launchGame ? " --cmd launchApp --package " + AdbDevice.GamePackage : "");
            // Shell execute: the player must not inherit Anvil Aide's handles (live 2026-11-05: with UseShellExecute=false it kept the
            // parent's console pipes open, and it would keep any inheritable handle alive after Anvil Aide exits).
            var process = Process.Start(new ProcessStartInfo(player, arguments)
            {
                UseShellExecute = true,
                WorkingDirectory = System.IO.Path.GetDirectoryName(player)
            });
            if (process == null) return;
            DateTime startTime;
            try { startTime = process.StartTime.ToUniversalTime(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { return; }   // already gone: nothing to remember
            lock (Gate) { Started[instance.Id] = new KeyValuePair<int, DateTime>(process.Id, startTime); }
        }

        /// <summary>
        /// Politely closes the instance (see <see cref="InstanceCloser"/>): window close, BlueStacks' own exit dialog (its Close button
        /// is clicked by posted messages, never with the real mouse), then taskkill without /F, and /F only after
        /// <paramref name="forceAfter"/>. Only processes attributed to this instance are touched. Returns true when the instance is gone.
        /// </summary>
        public static bool Close(BlueStacksInstanceInfo instance, TimeSpan forceAfter)
        {
            var others = new List<string>();
            try
            {
                foreach (var other in BlueStacksConfig.Load().Instances)
                    if (!string.Equals(other.Id, instance.Id, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(other.DisplayName)) others.Add(other.DisplayName);
            }
            catch (Exception) { }
            Log.Info("Closing BlueStacks instance " + instance.Id + " (" + instance.DisplayName + ")");
            CloseResult result = new InstanceCloser(new Win32WindowOps(), SystemClock.Instance, ms => Thread.Sleep(ms)).Close(instance, others, forceAfter);
            if (result.Closed) Log.Info("BlueStacks instance " + instance.Id + " closed: " + result);
            else Log.Warn("BlueStacks instance " + instance.Id + " did not close: " + result);
            return result.Closed;
        }
    }
}
