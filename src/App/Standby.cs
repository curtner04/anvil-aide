using System;
using System.Diagnostics;
using System.Net.Sockets;
using System.Threading;
using AnvilAide.Core;
using AnvilAide.Remote;
using Microsoft.Win32;

namespace AnvilAide.App
{
    /// <summary>
    /// The phone helper: this same exe started with <c>--standby</c>, with no window and no WPF. It runs only while Anvil Aide is
    /// closed and phone access is on. It holds the phone port so the phone page still opens, and when a paired phone asks, it
    /// starts Anvil Aide (with <see cref="StartGameFlag"/> to open the game too) and exits. It never touches BlueStacks itself. It also exits as soon as Anvil Aide starts
    /// by any other way, so it never holds the exe or the port while the app runs. Windows starts it at sign-in (a Run key value
    /// kept in step with the settings), and the app starts it when it quits.
    /// Running from the app's own exe keeps the Windows Firewall rule the user already allowed for Anvil Aide.
    /// </summary>
    public static class Standby
    {
        public const string Flag = "--standby";
        /// <summary>The phone started the app: skip the launcher.</summary>
        public const string StartFlag = "--from-phone";
        /// <summary>The phone started the app and asked for the game too.</summary>
        public const string StartGameFlag = "--from-phone-game";
        const string MutexName = @"Local\AnvilAide.Standby";
        const string QuitName = @"Local\AnvilAide.Standby.Quit";
        const string AppMutexName = @"Local\AnvilAide.App";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValue = "Anvil Aide phone helper";

        /// <summary>Set when Windows is signing out or shutting down: the app does not start the helper then (sign-in will).</summary>
        public static volatile bool SessionEnding;

        static string ExePath { get { return Process.GetCurrentProcess().MainModule.FileName; } }

        public static bool Wanted(RemoteOptions o) { return o != null && o.Enabled && o.PhoneStartsApp; }

        // ---- the helper process ----------------------------------------------------------------

        public static int Run()
        {
            bool created;
            using (var mutex = new Mutex(true, MutexName, out created))
            {
                if (!created) return 0;
                try { return Serve(); }
                finally { mutex.ReleaseMutex(); }
            }
        }

        static int Serve()
        {
            Log.Configure(Paths.Logs);
            using (var quit = new EventWaitHandle(false, EventResetMode.ManualReset, QuitName))
            using (var launch = new ManualResetEvent(false))
            {
                RemoteOptions options = RemoteOptions.Load();
                if (!Wanted(options)) { Log.Info("Standby: phone start is off, so the helper is not needed"); return 0; }
                // A moment's grace: the app may be restarting, and its new copy takes the port.
                if (quit.WaitOne(2000) || AppRunning()) return 0;

                bool game = false;
                var api = new StandbyApi(() => new TokenStore(TokenStore.DefaultPath), () => options, WebAssets.ForApp(options.WebRoot), Release.Version);
                api.StartRequested = g => { game = g; launch.Set(); };
                HttpServer server = null;
                bool waitingLogged = false;
                try
                {
                    while (true)
                    {
                        if (AppRunning()) { Log.Info("Standby: Anvil Aide started, so the helper steps aside"); return 0; }
                        if (server == null)
                        {
                            try
                            {
                                var s = new HttpServer(api.Handle, new HttpServerOptions { BindAddress = options.BindAddress, Port = options.Port });
                                s.Start();
                                server = s;
                                Log.Info("Standby: waiting for the phone on port " + s.Port + " while Anvil Aide is closed");
                            }
                            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
                            {
                                if (!waitingLogged) Log.Warn("Standby: port " + options.Port + " is in use; retrying");
                                waitingLogged = true;
                            }
                        }
                        int which = WaitHandle.WaitAny(new WaitHandle[] { quit, launch }, server == null ? 5000 : 1000);
                        if (which == 0) { Log.Info("Standby: asked to quit"); return 0; }
                        if (which == 1)
                        {
                            Thread.Sleep(300);   // let the phone's answer go out first
                            if (server != null) { server.Stop(); server = null; }
                            StartApp(game ? StartGameFlag : StartFlag);
                            return 0;
                        }
                    }
                }
                finally { if (server != null) server.Stop(); }
            }
        }

        static bool AppRunning()
        {
            Mutex m;
            if (!Mutex.TryOpenExisting(AppMutexName, out m)) return false;
            m.Dispose();
            return true;
        }

        static void StartApp(string arguments)
        {
            try
            {
                string exe = ExePath;
                Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exe) });
                Log.Info("Standby: started Anvil Aide (" + arguments + ")");
            }
            catch (Exception ex) { Log.Error("Standby: could not start Anvil Aide", ex); }
        }

        // ---- called by the app -----------------------------------------------------------------

        /// <summary>Asks a running helper to quit and waits for it, so the app (or its launcher's update) gets the exe and the port.</summary>
        public static void StopRunning(int timeoutMs = 3000)
        {
            Mutex m;
            if (!Mutex.TryOpenExisting(MutexName, out m)) return;
            m.Dispose();
            try { using (var quit = EventWaitHandle.OpenExisting(QuitName)) quit.Set(); }
            catch (Exception) { }
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < timeoutMs)
            {
                if (!Mutex.TryOpenExisting(MutexName, out m)) return;
                m.Dispose();
                Thread.Sleep(50);
            }
        }

        /// <summary>Adds or removes the sign-in entry so it matches the settings.</summary>
        public static void SyncStartup(RemoteOptions o)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (key == null) return;
                    string wanted = "\"" + ExePath + "\" " + Flag;
                    string current = key.GetValue(RunValue) as string;
                    if (Wanted(o))
                    {
                        if (current != wanted) { key.SetValue(RunValue, wanted); Log.Info("Phone helper will start with Windows"); }
                    }
                    else if (current != null) { key.DeleteValue(RunValue, false); Log.Info("Phone helper no longer starts with Windows"); }
                }
            }
            catch (Exception ex) { Log.Warn("Could not update the phone helper's sign-in entry: " + ex.Message); }
        }

        /// <summary>When the app quits: keep the sign-in entry in step and leave the helper waiting for the phone.</summary>
        public static void AfterAppExit()
        {
            try
            {
                RemoteOptions o = RemoteOptions.Load();
                SyncStartup(o);
                if (!Wanted(o) || SessionEnding) return;
                Process.Start(new ProcessStartInfo(ExePath, Flag) { UseShellExecute = true });
                Log.Info("Phone helper started: the phone page can start Anvil Aide again");
            }
            catch (Exception ex) { Log.Warn("Could not start the phone helper: " + ex.Message); }
        }
    }
}
