using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using AnvilAide.Core;

namespace AnvilAide.Remote
{
    /// <summary>
    /// Phone access as one object for the app shell: the HTTP server, the API, pairing and the token store.
    /// The shell creates it with the engine-backed <see cref="IRemoteHost"/> (or <see cref="FakeRemoteHost"/> for demo mode),
    /// calls <see cref="Start"/> when <see cref="RemoteOptions.Enabled"/> is true, and shows <see cref="CreatePin"/> and
    /// <see cref="LanUrls"/> in its Phone access panel.
    /// </summary>
    public sealed class RemoteService : IDisposable
    {
        readonly RemoteOptions options;
        readonly WebAssets assets;
        readonly RemoteApi api;
        HttpServer server;

        public RemoteService(IRemoteHost host, RemoteOptions options = null, IClock clock = null, WebAssets assets = null, TokenStore tokens = null)
        {
            this.options = options ?? new RemoteOptions();
            this.options.Normalize();
            Tokens = tokens ?? new TokenStore(TokenStore.DefaultPath, clock);
            Pairing = new PairingService(Tokens, clock);
            this.assets = assets ?? WebAssets.ForApp(this.options.WebRoot);
            api = new RemoteApi(host, Pairing, Tokens, this.options, clock);
        }

        public TokenStore Tokens { get; private set; }
        public PairingService Pairing { get; private set; }
        public bool IsRunning { get { return server != null && server.IsRunning; } }
        public int Port { get { return server == null ? 0 : server.Port; } }
        public string LastError { get; private set; }
        public HttpServer Server { get { return server; } }

        /// <summary>
        /// Sets the port the next <see cref="Start"/> listens on (the Phone page saved a new one while access was off). A running server keeps its
        /// port until it is restarted.
        /// </summary>
        public void SetPort(int port)
        {
            if (port < 0 || port > 65535) return;
            lock (startGate)
            {
                if (waiting && options.Port != port) { CancelRetry(); LastError = null; Log.Info("Phone access stopped waiting for port " + options.Port + ": the port changed"); }
                options.Port = port;
            }
        }

        // ---- starting, with retries while the port is busy ----------------------------------------

        readonly object startGate = new object();
        System.Threading.Timer retryTimer;
        int retryAttempts;
        int retryGeneration;
        bool waiting;

        /// <summary>The wait before retry number <paramref name="attempt"/> (1 = the first retry) when the port is in use: every 5 seconds for 2 minutes, then every 5 minutes. Tests replace it.</summary>
        public Func<int, TimeSpan> RetryDelay = attempt => attempt <= 24 ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(5);

        /// <summary>Before the first bind, closes a listening socket on the phone port inherited from the previous Anvil Aide (tests turn it off).</summary>
        public bool CloseInheritedSockets = true;

        /// <summary>True while the port is in use and the service is retrying. Phone access is not running then.</summary>
        public bool IsWaiting { get { lock (startGate) { return waiting; } } }

        /// <summary>The line the Phone page shows while <see cref="IsWaiting"/>.</summary>
        public string WaitingText { get { return "Waiting for port " + options.Port + " (in use)..."; } }

        /// <summary>
        /// Starts listening now. Returns false (with <see cref="LastError"/>) instead of throwing. When the port is in use it keeps
        /// retrying in the background (<see cref="RetryDelay"/>) until it binds, <see cref="Stop"/> is called or the port changes.
        /// </summary>
        public bool Start()
        {
            lock (startGate)
            {
                CancelRetry();
                return TryStart(false);
            }
        }

        bool TryStart(bool isRetry)
        {
            if (IsRunning) { waiting = false; return true; }
            if (CloseInheritedSockets) SocketGuard.CloseInheritedListenersOnce(options.Port);
            try
            {
                var s = new HttpServer(Handle, new HttpServerOptions { BindAddress = options.BindAddress, Port = options.Port });
                s.Start();
                server = s;
                LastError = null;
                if (isRetry || retryAttempts > 0) Log.Info("Phone access listening on " + options.BindAddress + ":" + s.Port + " (port freed after " + retryAttempts + " retr" + (retryAttempts == 1 ? "y" : "ies") + ")");
                else Log.Info("Phone access listening on " + options.BindAddress + ":" + s.Port);
                waiting = false;
                retryAttempts = 0;
                return true;
            }
            catch (Exception ex)
            {
                bool inUse = ex is SocketException && ((SocketException)ex).SocketErrorCode == SocketError.AddressAlreadyInUse;
                LastError = inUse
                    ? "Port " + options.Port + " is already in use. Pick another port for phone access."
                    : "Phone access could not start: " + ex.Message;
                if (inUse)
                {
                    if (!waiting) Log.Warn(LastError + " Retrying in the background.");
                    waiting = true;
                    ScheduleRetry();
                }
                else
                {
                    waiting = false;
                    Log.Warn(LastError);
                }
                return false;
            }
        }

        void ScheduleRetry()
        {
            retryAttempts++;
            int generation = retryGeneration;
            TimeSpan delay;
            try { delay = RetryDelay(retryAttempts); } catch (Exception) { delay = TimeSpan.FromMinutes(5); }
            if (delay < TimeSpan.FromMilliseconds(1)) delay = TimeSpan.FromMilliseconds(1);
            retryTimer = new System.Threading.Timer(_ =>
            {
                lock (startGate)
                {
                    if (generation != retryGeneration || !waiting) return;   // stopped, turned off or the port changed meanwhile
                    try { retryTimer.Dispose(); } catch (Exception) { }
                    retryTimer = null;
                    TryStart(true);
                }
            }, null, delay, System.Threading.Timeout.InfiniteTimeSpan);
        }

        void CancelRetry()
        {
            retryGeneration++;
            waiting = false;
            retryAttempts = 0;
            var t = retryTimer;
            retryTimer = null;
            if (t != null) { try { t.Dispose(); } catch (Exception) { } }
        }

        public void Stop()
        {
            HttpServer s;
            lock (startGate)
            {
                bool wasWaiting = waiting;
                CancelRetry();
                if (wasWaiting) { LastError = null; Log.Info("Phone access stopped waiting for its port"); }
                s = server;
                server = null;
            }
            if (s == null) return;
            s.Stop();
            Log.Info("Phone access stopped");
        }

        public void Dispose() { Stop(); }

        /// <summary>A new PIN for the desktop to show (valid 5 minutes, single use).</summary>
        public PinInfo CreatePin() { return Pairing.CreatePin(); }

        /// <summary>
        /// Addresses a phone can open, best first: the Tailscale name and number (they work at home and away), then the home network.
        /// Addresses of virtual adapters (WSL, Hyper-V, VPN tunnels) are left out, because a phone cannot reach them.
        /// </summary>
        public List<PhoneUrl> LanUrls()
        {
            var found = new List<NetAddress>();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var props = nic.GetIPProperties();
                    bool gateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                    foreach (var ua in props.UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                            found.Add(new NetAddress { Adapter = nic.Name + " " + nic.Description, DnsSuffix = props.DnsSuffix, HasGateway = gateway, Address = ua.Address });
                }
            }
            catch (Exception ex) { Log.Warn("Could not list this PC's network addresses: " + ex.Message); }
            return PhoneUrls(found, Environment.MachineName, Port == 0 ? options.Port : Port);
        }

        /// <summary>One IPv4 address of this PC, as <see cref="PhoneUrls"/> needs it.</summary>
        public sealed class NetAddress
        {
            public string Adapter, DnsSuffix;
            public bool HasGateway;
            public IPAddress Address;
        }

        /// <summary>Picks and orders the addresses to show (see <see cref="LanUrls"/>). If nothing looks reachable, it shows them all.</summary>
        public static List<PhoneUrl> PhoneUrls(IEnumerable<NetAddress> addresses, string machineName, int port)
        {
            var usable = addresses.Where(a => { byte[] b = a.Address.GetAddressBytes(); return !(b[0] == 169 && b[1] == 254); }).ToList();   // not link-local
            Func<string, string> url = name => "http://" + name + ":" + port + "/";
            var list = new List<PhoneUrl>();
            var tailscale = usable.Where(a => (a.Adapter ?? "").IndexOf("Tailscale", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            foreach (NetAddress a in tailscale)
            {
                string suffix = (a.DnsSuffix ?? "").Trim('.');
                if (suffix.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(machineName))
                    list.Add(new PhoneUrl(url(machineName.ToLowerInvariant() + "." + suffix), "Tailscale: works at home and away"));
            }
            foreach (NetAddress a in tailscale) list.Add(new PhoneUrl(url(a.Address.ToString()), list.Count == 0 ? "Tailscale: works at home and away" : "Tailscale, if the name above does not open"));
            foreach (NetAddress a in usable.Where(x => x.HasGateway && !tailscale.Contains(x))) list.Add(new PhoneUrl(url(a.Address.ToString()), "Home network only"));
            if (list.Count == 0) list.AddRange(usable.Select(a => new PhoneUrl(url(a.Address.ToString()), "")));
            return list.GroupBy(u => u.Url).Select(g => g.First()).ToList();
        }

        /// <summary>The single request entry point: /api/ goes to the API, everything else is a static file of the web app.</summary>
        public HttpResponse Handle(HttpRequest req)
        {
            string path = req.Path ?? "/";
            if (path == "/api" || path.StartsWith("/api/", StringComparison.Ordinal)) return api.Handle(req);
            return StaticFile(assets, req);
        }

        /// <summary>A file of the phone app, with its caching and security headers. The standby helper serves the same files.</summary>
        public static HttpResponse StaticFile(WebAssets assets, HttpRequest req)
        {
            if (req.Method == "OPTIONS") return HttpResponse.Empty(204).Header("Allow", "GET, HEAD, OPTIONS");
            if (req.Method != "GET" && req.Method != "HEAD") return HttpResponse.Text(405, "Method not allowed").Header("Allow", "GET, HEAD, OPTIONS");
            WebAsset a = assets.Get(req.Path);
            if (a == null) return HttpResponse.Text(404, "Not found");
            string inm = req.Header("If-None-Match");
            var headers = new Func<HttpResponse, HttpResponse>(r =>
            {
                r.Header("ETag", a.ETag);
                r.Header("Cache-Control", a.ContentType.StartsWith("image/") ? "public, max-age=86400" : "no-cache");
                if (a.ContentType.StartsWith("text/html"))
                {
                    r.Header("Content-Security-Policy", "default-src 'self'; img-src 'self' blob: data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'");
                    r.Header("Referrer-Policy", "no-referrer");
                }
                return r;
            });
            if (inm == a.ETag) return headers(HttpResponse.Empty(304));
            return headers(HttpResponse.Bytes(200, a.ContentType, a.Bytes));
        }
    }

    /// <summary>An address to open on the phone, with a short note on where it works.</summary>
    public sealed class PhoneUrl
    {
        public readonly string Url, Note;
        public PhoneUrl(string url, string note) { Url = url; Note = note; }
    }
}
