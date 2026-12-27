using System;
using System.Collections.Generic;
using System.Text;
using AnvilAide.Core;

namespace AnvilAide.Remote
{
    /// <summary>
    /// What the phone sees while Anvil Aide is closed and the standby helper holds the phone port: the same phone app files,
    /// <c>/api/session</c> saying the app is on standby, and <c>/api/standby/start</c>, which asks the helper to start Anvil Aide
    /// (and the game). Every other API route answers 503 "standby", so a phone page that was open when the app quit can tell.
    /// Pairing is not possible here: it needs a PIN shown by the app on the PC.
    /// </summary>
    public sealed class StandbyApi
    {
        public const string StartRoute = "/api/standby/start";

        readonly Func<TokenStore> tokens;
        readonly Func<RemoteOptions> options;
        readonly WebAssets assets;
        readonly string version;
        readonly object gate = new object();
        bool requested;

        /// <param name="tokens">Read afresh for each request: the app may have paired or removed phones since the helper started.</param>
        public StandbyApi(Func<TokenStore> tokens, Func<RemoteOptions> options, WebAssets assets, string version)
        {
            this.tokens = tokens; this.options = options ?? (() => new RemoteOptions()); this.assets = assets; this.version = version ?? "";
        }

        /// <summary>Called once, with true to open the game as well, after the first accepted start request.</summary>
        public Action<bool> StartRequested;

        /// <summary>True once a phone has asked for the app.</summary>
        public bool Requested { get { lock (gate) { return requested; } } }

        bool PhoneOn()
        {
            try { RemoteOptions o = options(); return o != null && o.Enabled; }
            catch (Exception) { return false; }
        }

        public HttpResponse Handle(HttpRequest req)
        {
            HttpResponse r;
            try { r = Route(req); }
            catch (Exception ex)
            {
                Log.Error("Standby request failed for " + req.Method + " " + req.Path, ex);
                r = Error(500, "host-error", "The helper could not complete that request.");
            }
            return r;
        }

        HttpResponse Route(HttpRequest req)
        {
            string path = req.Path ?? "/";
            bool isApi = path == "/api" || path.StartsWith("/api/", StringComparison.Ordinal);
            if (!req.IsLoopback && !PhoneOn())
                return isApi ? Error(403, "phone-off", "Phone access is switched off on the PC.") : HttpResponse.Text(403, "Phone access is switched off on the PC.");
            if (!isApi) return RemoteService.StaticFile(assets, req);

            HttpResponse api;
            if (req.Method == "OPTIONS") api = HttpResponse.Empty(204).Header("Allow", "GET, HEAD, POST, OPTIONS");
            else
            {
                string origin = req.Header("Origin");
                if (origin != null && !string.Equals(origin, "http://" + req.Header("Host"), StringComparison.OrdinalIgnoreCase))
                    api = Error(403, "bad-origin", "Cross-site requests are not allowed.");
                else api = Api(req, path.Length > 1 ? path.TrimEnd('/') : path);
            }
            api.Header("Cache-Control", "no-store");
            return api;
        }

        HttpResponse Api(HttpRequest req, string path)
        {
            bool get = req.Method == "GET" || req.Method == "HEAD", post = req.Method == "POST";
            if (path == "/api/session")
            {
                if (!get) return Error(405, "method", "Wrong method for this address.");
                DeviceInfo who = Authenticate(req);
                if (who == null) return Error(401, "standby-unpaired", "Anvil Aide is closed on the PC. Pair this phone the next time it is open.");
                return Ok(new { paired = true, standby = true, device = who, version = version, serverNowMs = Epoch.Ms(DateTime.UtcNow) });
            }
            if (path == StartRoute)
            {
                if (!post) return Error(405, "method", "Use POST.");
                if (Authenticate(req) == null) return Error(401, "standby-unpaired", "Pair this phone first.");
                bool game = ReadGame(req);
                bool first;
                lock (gate) { first = !requested; requested = true; }
                if (first)
                {
                    Log.Info("Standby: the phone asked to start Anvil Aide" + (game ? " and the game" : ""));
                    var start = StartRequested;
                    if (start != null) start(game);
                }
                return Ok(new { ok = true, message = game ? "Starting Anvil Aide and the game on the PC..." : "Starting Anvil Aide on the PC..." });
            }
            if (path == "/api/pair") return Error(503, "standby", "Anvil Aide is closed on the PC. Start it, then pair this phone.");
            return Error(503, "standby", "Anvil Aide is closed on the PC.");
        }

        static bool ReadGame(HttpRequest req)
        {
            string type = req.Header("Content-Type") ?? "";
            if (!type.StartsWith("application/json", StringComparison.OrdinalIgnoreCase)) return false;
            if (req.Body == null || req.Body.Length == 0) return false;
            Dictionary<string, object> body;
            if (!Json.TryDeserialize(Encoding.UTF8.GetString(req.Body), out body) || body == null) return false;
            object v;
            return body.TryGetValue("game", out v) && v is bool && (bool)v;
        }

        DeviceInfo Authenticate(HttpRequest req)
        {
            string token = null;
            string auth = req.Header("Authorization");
            if (auth != null && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = auth.Substring(7).Trim();
            if (token == null) token = req.Cookie(RemoteApi.CookieName);
            if (token == null) return null;
            TokenStore store = tokens == null ? null : tokens();
            return store == null ? null : store.Validate(token, req.RemoteAddress == null ? null : req.RemoteAddress.ToString());
        }

        static HttpResponse Ok(object value) { return HttpResponse.JsonText(200, ApiJson.Write(value)); }

        static HttpResponse Error(int status, string code, string message)
        {
            return HttpResponse.JsonText(status, ApiJson.Write(new Dictionary<string, object> { { "error", code }, { "message", message } }));
        }
    }
}
