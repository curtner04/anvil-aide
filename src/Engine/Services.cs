using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Engine
{
    // =====================================================================================================
    // The two seams between the engine and the outside world. The real implementations talk to BlueStacks and
    // adb; tests plug in fakes (a FakeDevice-backed link and a recording instance controller).
    // =====================================================================================================

    /// <summary>Opens and closes the ONE BlueStacks instance chosen in settings. Never touches any other instance.</summary>
    public interface IInstanceController
    {
        /// <summary>True when an instance is chosen and exists in BlueStacks' configuration.</summary>
        bool IsConfigured { get; }
        /// <summary>Why the engine cannot run yet ("Choose the BlueStacks instance in Settings."), or null when it can.</summary>
        string SetupProblem { get; }
        /// <summary>The instance's display name ("Forge Masters"), or null.</summary>
        string Name { get; }
        bool IsOpen();
        /// <summary>Starts the instance together with the game (HD-Player.exe --instance &lt;id&gt; --cmd launchApp --package ...). Returns at once.</summary>
        void Open();
        /// <summary>Closes the instance politely (see Device.InstanceCloser). True when it is gone.</summary>
        bool Close();
    }

    /// <summary>The engine's connection to the running instance: adb, the input gate and the navigator.</summary>
    public interface IGameLink : IDisposable
    {
        /// <summary>The only input path. Null until <see cref="Connect"/> has succeeded once. May be replaced by a later Connect (new adb port).</summary>
        SafeInput Input { get; }
        Navigator Nav { get; }
        IOcr Ocr { get; }
        bool Connected { get; }
        /// <summary>Makes adb reach the instance (starting Anvil Aide's private adb server when needed). Never sends input.</summary>
        bool Connect(out string problem);
        /// <summary>Read-only: Android reports sys.boot_completed=1.</summary>
        bool BootCompleted();
        /// <summary>Forgets the connection (the instance closed or adb was lost). <see cref="Input"/> stays so guards and events survive.</summary>
        void Disconnect();
        /// <summary>The read-only connection check for the setup page.</summary>
        ConnectionReport Check();
    }

    /// <summary>The real instance controller over BlueStacks' configuration and player.</summary>
    public sealed class BlueStacksInstanceController : IInstanceController
    {
        readonly Func<Settings> settings;
        readonly object gate = new object();
        BlueStacksInstanceInfo cached;
        string cachedId;
        DateTime cachedAt = DateTime.MinValue;

        public BlueStacksInstanceController(Func<Settings> settings) { this.settings = settings; }

        BlueStacksInstanceInfo Info()
        {
            lock (gate)
            {
                string id = settings().InstanceId;
                // The cache is keyed by the chosen id: right after the user picks another instance nothing may still act on the old one.
                if (cached != null && string.Equals(cachedId, id, StringComparison.OrdinalIgnoreCase) && (DateTime.UtcNow - cachedAt).TotalSeconds < 5) return cached;
                cached = string.IsNullOrEmpty(id) ? null : BlueStacksConfig.Load().Find(id);
                cachedId = id;
                cachedAt = DateTime.UtcNow;
                return cached;
            }
        }

        public bool IsConfigured { get { return Info() != null; } }

        public string SetupProblem
        {
            get
            {
                if (string.IsNullOrEmpty(settings().InstanceId)) return "Choose the BlueStacks instance that runs Forge Master in Settings.";
                return Info() == null ? "The BlueStacks instance '" + settings().InstanceId + "' was not found. Choose the instance again in Settings." : null;
            }
        }

        public string Name { get { var i = Info(); return i == null ? null : i.Label; } }

        public bool IsOpen() { var i = Info(); return i != null && BlueStacksInstance.IsRunning(i); }

        public void Open()
        {
            var i = Info();
            if (i == null) throw new InvalidOperationException(SetupProblem ?? "No BlueStacks instance is chosen.");
            BlueStacksInstance.Start(i, true, settings().BlueStacksGpu);
        }

        public bool Close()
        {
            var i = Info();
            if (i == null) return true;
            return BlueStacksInstance.Close(i, TimeSpan.FromSeconds(60));
        }
    }

    /// <summary>
    /// The real game link: Anvil Aide's private adb server (never 5037), one read-only connection for observation and the
    /// input-enabled SafeInput (built only by <see cref="SafeInput.ForAdb"/>).
    /// </summary>
    /// <summary>A game link that can watch the owner's own touches for Teach (0.6.0). Read-only: getevent never sends input.</summary>
    public interface ITouchLink
    {
        /// <summary>A new touch source on the connected device, or null when not connected.</summary>
        AnvilAide.Teach.ITouchSource OpenTouchSource();
    }

    public sealed class AdbGameLink : IGameLink, ITouchLink
    {
        public AnvilAide.Teach.ITouchSource OpenTouchSource()
        {
            AdbClient c = client;
            return connected && c != null ? new AnvilAide.Teach.AdbTouchSource(c, clock) : null;
        }

        readonly Func<Settings> settings;
        readonly IClock clock;
        AdbClient client;
        AdbDevice observer;
        SafeInput input;
        Navigator nav;
        WindowsOcr ocr;
        bool connected;
        string adbPath = "";
        int serverPort;
        /// <summary>Every private adb server this link may have started ("path|port"): Connect and Check both bring one up (adb auto-starts it), and all of them are stopped on Dispose.</summary>
        readonly HashSet<string> startedServers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddServer(string key) { lock (startedServers) startedServers.Add(key); }
        void RemoveServer(string key) { lock (startedServers) startedServers.Remove(key); }

        static string ServerKey(string adb, int port) { return adb + "|" + port.ToString(System.Globalization.CultureInfo.InvariantCulture); }

        static string ResolveAdb(Settings s)
        {
            return !string.IsNullOrEmpty(s.AdbPath) && System.IO.File.Exists(s.AdbPath) ? s.AdbPath : BlueStacksConfig.FindAdb();
        }

        static void KillQuietly(string key)
        {
            int bar = key.LastIndexOf('|');
            int port;
            if (bar <= 0 || !int.TryParse(key.Substring(bar + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out port)) return;
            try { AdbClient.KillServer(key.Substring(0, bar), port); } catch (Exception) { }   // never the default 5037 (KillServer refuses it)
        }

        public AdbGameLink(Func<Settings> settings, IClock clock = null)
        {
            this.settings = settings;
            this.clock = clock ?? SystemClock.Instance;
        }

        public SafeInput Input { get { return input; } }
        public Navigator Nav { get { return nav; } }
        public IOcr Ocr { get { return ocr; } }
        public bool Connected { get { return connected; } }

        public bool Connect(out string problem)
        {
            problem = null;
            Settings s = settings();
            string adb = ResolveAdb(s);
            if (adb == null) { problem = "BlueStacks' adb (HD-Adb.exe) was not found. Install BlueStacks 5, or set the adb path in settings."; return false; }

            if (ocr == null)
            {
                string ocrProblem;
                WindowsOcr created;
                if (!WindowsOcr.TryCreate(out created, out ocrProblem)) { problem = ocrProblem; return false; }
                ocr = created;
            }

            BlueStacksConfig config = BlueStacksConfig.Load();
            BlueStacksInstanceInfo info = config.Find(s.InstanceId);
            int port = s.PortOverride > 0 ? s.PortOverride : (info == null ? 0 : info.AdbPort);
            if (s.PortOverride > 0 && config.PortBelongsToAnotherInstance(s.InstanceId, s.PortOverride))
            {
                problem = "The ADB port override " + s.PortOverride + " belongs to another BlueStacks instance. Anvil Aide only talks to the instance chosen in Settings: set the override to 0 or to this instance's own port.";
                return false;
            }
            if (port == 0) { problem = "No ADB port is known for the instance. Is ADB enabled in BlueStacks (Settings > Advanced) and the instance running?"; return false; }

            if (client == null || client.DevicePort != port || client.AdbPath != adb || client.ServerPort != s.AdbServerPort)
            {
                // The settings point at another adb or private server port: the server of the old connection would be left running.
                if (client != null && !string.IsNullOrEmpty(adbPath) && ServerKey(adbPath, serverPort) != ServerKey(adb, s.AdbServerPort))
                {
                    KillQuietly(ServerKey(adbPath, serverPort));
                    RemoveServer(ServerKey(adbPath, serverPort));
                }
                client = new AdbClient(adb, port, s.AdbServerPort);
                observer = new AdbDevice(client);
                input = SafeInput.ForAdb(client, ocr, clock);
                nav = new Navigator(input);
                adbPath = adb; serverPort = s.AdbServerPort;
                connected = false;
            }
            AddServer(ServerKey(adb, s.AdbServerPort));
            AdbConnectResult r = client.EnsureConnected();
            connected = r.Connected;
            if (!connected) problem = r.Failure;
            return connected;
        }

        public bool BootCompleted()
        {
            var o = observer;
            if (o == null) return false;
            try { return o.Shell("getprop sys.boot_completed").Trim() == "1"; }
            catch (Exception) { return false; }
        }

        public void Disconnect() { connected = false; }

        public ConnectionReport Check()
        {
            Settings s = settings();
            string adb = ResolveAdb(s);
            if (adb != null) AddServer(ServerKey(adb, s.AdbServerPort));   // the check starts the private server too, even if the engine never connects
            return ConnectionCheck.Run(s);
        }

        public void Dispose()
        {
            connected = false;
            // Our private adb server only (the default one on 5037 is never touched).
            if (client != null && !string.IsNullOrEmpty(adbPath)) AddServer(ServerKey(adbPath, serverPort));
            string[] keys;
            lock (startedServers) { keys = startedServers.ToArray(); startedServers.Clear(); }
            foreach (string key in keys) KillQuietly(key);
        }
    }
}
