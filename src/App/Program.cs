using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Remote;
using AppShared;

namespace AnvilAide.App
{
    public static class Program
    {
        /// <summary>Environment variable that marks a demo run and names its scratch data folder. A restart inherits it, so a demo never relaunches as the real app.</summary>
        public const string DemoVariable = "AA_DEMO";

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int state);
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int processId);
        [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int handle);
        [DllImport("kernel32.dll")] static extern bool SetStdHandle(int handle, IntPtr value);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [STAThread]
        public static int Main(string[] args)
        {
            // The phone helper never touches WPF, the launcher or the game; it lives in its own method so it loads as little as possible.
            if (args.Length > 0 && args[0] == Standby.Flag) return Standby.Run();
            return RunApp(args);
        }

        static int RunApp(string[] args)
        {
            bool helperAfterExit = false;
            using var readiness = LaunchReadiness.Open(AppIdentity.Code);
            try
            {
                if (args.Length > 0 && args[0] == "--version") { WriteOut(Release.Version); return 0; }
                if (args.Length > 0 && args[0] == "--changelog") { WriteOut(History()); return 0; }
                if (args.Contains("--self-test-ui")) return SelfTest.Run(WriteOut);
                if (args.Contains("--demo-shots")) return RunShots(args);
                if (args.Length == 3 && args[0] == AppRestart.Argument) AppRestart.WaitForParent(args[1], args[2]);

                bool demo = args.Contains("--demo") || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(DemoVariable));
                // The phone helper steps aside first: it holds the phone port, and the launcher may need to replace this exe.
                if (!demo) Standby.StopRunning();
                if (!demo && args.Length == 0 && LaunchReadiness.TryOpenLauncher("Anvil Aide")) return 0;
                if (demo) UseDemoData();

                using (var mutex = new Mutex(false, demo ? @"Local\AnvilAide.App.Demo" : @"Local\AnvilAide.App"))
                {
                    bool owns = SingleInstance.TryAcquire(mutex, 5000);
                    if (!owns) { FocusExisting(demo); return 0; }
                    try
                    {
                        if (!demo && SingleInstance.TransferWindowOpen()) throw new IOException("Finish and close Configuration Transfer before opening Anvil Aide.");
                        Log.Configure(Paths.Logs);
                        Log.Info("Anvil Aide " + Release.Version + (demo ? " starting (demo)" : " starting"));
                        var app = new Application();
                        app.DispatcherUnhandledException += (s, e) =>
                        {
                            Log.Error("Unhandled UI error", e.Exception);
                            e.Handled = true;
                            if (readiness.Waiting) app.Shutdown(1);
                            else MessageBox.Show(e.Exception.Message, "Anvil Aide");
                        };

                        // The engine is built before the window; if it cannot start, the window explains why instead of the app disappearing.
                        IDesktopHost host = null;
                        string engineError = null;
                        try
                        {
                            EngineFactory.Version = Release.Version;
                            host = demo
                                ? new DemoDesktopHost(args.Contains("--demo-first-run"), args.Contains("--demo-attention") ? "A screen Anvil Aide has never seen is open (demo). It paused and will not tap. Look at the game, then press Resume." : null)
                                : EngineFactory.Create(Settings.Load(Paths.SettingsFile, message => Log.Warn(message)));
                        }
                        catch (Exception ex)
                        {
                            Log.Error("The engine could not start", ex);
                            if (readiness.Waiting) return 1;
                            engineError = ex.Message + Environment.NewLine + Environment.NewLine + ex;
                        }

                        EventWaitHandle showRequest = null;
                        RegisteredWaitHandle showWait = null;
                        try
                        {
                            var window = new AppWindow(host, engineError, demo);
                            if (readiness.Waiting) window.Window.ContentRendered += (s, e) => readiness.Ready();
                            app.SessionEnding += (s, e) => { Standby.SessionEnding = true; window.AllowCloseForSessionEnd(); };
                            // A second launch sets this event: the running instance comes forward even when it is hidden in the tray.
                            try
                            {
                                showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName(demo));
                                showWait = ThreadPool.RegisterWaitForSingleObject(showRequest, (state, timedOut) => window.ShowFromTray(), null, Timeout.Infinite, false);
                            }
                            catch (Exception ex) { Log.Warn("Single-instance signal unavailable: " + ex.Message); }
                            if (!demo && host != null)
                            {
                                Standby.SyncStartup(RemoteOptions.Load());
                                helperAfterExit = true;
                                if (args.Contains(Standby.StartGameFlag))
                                {
                                    // Same as Open on the phone's Controls tab: refused while the "I'm playing" pause is on.
                                    CommandResult opened = host.Execute(RemoteCommands.OpenInstance, new Dictionary<string, object>());
                                    if (opened == null || !opened.Ok) Log.Warn("The phone asked for the game, but it was not opened: " + (opened == null ? "no answer" : opened.Message));
                                }
                            }
                            return app.Run(window.Window);
                        }
                        finally
                        {
                            if (showWait != null) showWait.Unregister(null);
                            if (showRequest != null) showRequest.Dispose();
                            if (host != null)
                            {
                                try { host.Dispose(); } catch (Exception ex) { Log.Error("Stopping the engine failed", ex); }
                            }
                        }
                    }
                    finally { mutex.ReleaseMutex(); }
                }
            }
            catch (Exception ex)
            {
                Log.Error("Could not start", ex);
                if (!readiness.Waiting) MessageBox.Show(ex.Message, "Anvil Aide could not start");
                return 1;
            }
            // After the app's mutex is gone, so the helper does not mistake this copy for a running app.
            finally { if (helperAfterExit) Standby.AfterAppExit(); }
        }

        /// <summary>Demo runs keep all their files in a scratch folder so the owner's real settings, state and pairing are never touched.</summary>
        static void UseDemoData()
        {
            string root = Environment.GetEnvironmentVariable(DemoVariable);
            if (string.IsNullOrEmpty(root) || root == "1") root = Path.Combine(Path.GetTempPath(), "AnvilAide-demo");
            Directory.CreateDirectory(root);
            Environment.SetEnvironmentVariable(DemoVariable, root);
            Paths.UseRoot(root);
        }

        static int RunShots(string[] args)
        {
            int at = Array.IndexOf(args, "--demo-shots");
            string folder = at + 1 < args.Length ? args[at + 1] : Path.Combine(Path.GetTempPath(), "AnvilAide-shots-out");
            int width = 980, height = 720;
            string theme = "dark";
            foreach (string a in args)
            {
                int x = a.IndexOf('x');
                int w, h;
                if (x > 0 && int.TryParse(a.Substring(0, x), out w) && int.TryParse(a.Substring(x + 1), out h)) { width = w; height = h; }
                if (a == "light" || a == "dark") theme = a;
            }
            return SelfTest.Shots(folder, width, height, theme, args.Contains("--demo-first-run"), args.Contains("--demo-attention"), WriteOut);
        }

        public static string History()
        {
            return ReleaseNotes.Read();
        }

        static string ShowEventName(bool demo) { return demo ? @"Local\AnvilAide.App.Demo.Show" : @"Local\AnvilAide.App.Show"; }

        static void FocusExisting(bool demo)
        {
            // The running instance may be hidden in the tray (no window handle to find): ask it to show itself first.
            try
            {
                using (var request = EventWaitHandle.OpenExisting(ShowEventName(demo)))
                {
                    request.Set();
                    return;
                }
            }
            catch (Exception) { /* older instance without the event: fall back to finding its window */ }
            foreach (var p in Process.GetProcessesByName("Anvil Aide"))
                using (p)
                    if (p.MainWindowHandle != IntPtr.Zero) { ShowWindow(p.MainWindowHandle, 9); SetForegroundWindow(p.MainWindowHandle); break; }
        }

        /// <summary>
        /// This is a GUI-subsystem exe, so --version and --changelog attach to the parent terminal's console
        /// (unless the output is already redirected to a file or pipe) to print where the user can see it.
        /// </summary>
        static void WriteOut(string text)
        {
            IntPtr handle = GetStdHandle(-11);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                if (AttachConsole(-1))
                {
                    // GENERIC_WRITE, FILE_SHARE_WRITE, OPEN_EXISTING
                    IntPtr console = CreateFile("CONOUT$", 0x40000000, 2, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    if (console != new IntPtr(-1)) SetStdHandle(-11, console);
                }
            }
            Console.Out.WriteLine(text);
            Console.Out.Flush();
        }
    }
}
