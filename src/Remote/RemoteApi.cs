using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using AnvilAide.Core;

namespace AnvilAide.Remote
{
    /// <summary>
    /// The JSON API behind /api/. Every route except POST /api/pair needs a token (cookie "aa_token" or Authorization: Bearer).
    /// Arguments are validated here, so hosts only ever see known commands with well-typed arguments.
    /// </summary>
    public sealed class RemoteApi
    {
        public const string CookieName = "aa_token";
        public const int CookieDays = 180;

        /// <summary>Every route the phone app may call; a test checks that app.js uses only these.</summary>
        public static readonly string[] Routes =
        {
            "/api/pair", "/api/session", "/api/unpair", "/api/devices", "/api/devices/revoke", "/api/status", "/api/command",
            "/api/tap", "/api/frame", "/api/pvp", "/api/gear", "/api/stats", "/api/clan", "/api/log", StandbyApi.StartRoute
        };

        readonly IRemoteHost host;
        readonly PairingService pairing;
        readonly TokenStore tokens;
        readonly RemoteOptions options;
        readonly IClock clock;
        readonly object commandGate = new object();
        DateTime lastTap = DateTime.MinValue;

        public RemoteApi(IRemoteHost host, PairingService pairing, TokenStore tokens, RemoteOptions options, IClock clock = null)
        {
            this.host = host; this.pairing = pairing; this.tokens = tokens; this.options = options;
            this.clock = clock ?? SystemClock.Instance;
        }

        static readonly DeviceInfo LocalDevice = new DeviceInfo { Id = "local", Name = "This PC" };

        public HttpResponse Handle(HttpRequest req)
        {
            HttpResponse r;
            try { r = Route(req); }
            catch (ApiError e) { r = Error(e.Status, e.Code, e.Message); }
            catch (Exception ex)
            {
                Log.Error("Phone API failed for " + req.Method + " " + req.Path, ex);
                r = Error(500, "host-error", "The app could not complete that request.");
            }
            r.Header("Cache-Control", "no-store");
            return r;
        }

        sealed class ApiError : Exception
        {
            public readonly int Status; public readonly string Code;
            public ApiError(int status, string code, string message) : base(message) { Status = status; Code = code; }
        }

        HttpResponse Route(HttpRequest req)
        {
            string path = req.Path.Length > 1 ? req.Path.TrimEnd('/') : req.Path;
            if (req.Method == "OPTIONS") return HttpResponse.Empty(204).Header("Allow", "GET, HEAD, POST, OPTIONS");   // no CORS: cross-site pages get nothing

            // A page on another site may not drive the API from the phone's browser.
            string origin = req.Header("Origin");
            if (origin != null && !string.Equals(origin, "http://" + req.Header("Host"), StringComparison.OrdinalIgnoreCase))
                return Error(403, "bad-origin", "Cross-site requests are not allowed.");

            bool post = req.Method == "POST";
            if (path == "/api/pair")
            {
                if (!post) return Error(405, "method", "Use POST.");
                return Pair(req);
            }
            if (!Routes.Contains(path)) return Authenticate(req) == null ? Error(401, "unauthorized", "Pair this phone first.") : Error(404, "not-found", "No such API.");

            DeviceInfo who = Authenticate(req);
            if (who == null) return Error(401, "unauthorized", "Pair this phone first.");

            bool get = req.Method == "GET" || req.Method == "HEAD";
            switch (path)
            {
                case "/api/session":
                    return Need(get) ?? Ok(new { paired = true, device = who, version = host.GetStatus().Version, serverNowMs = Epoch.Ms(clock.UtcNow), local = who.Id == "local" });
                case "/api/status":
                    return Need(get) ?? Ok(Stamp(host.GetStatus()));
                case "/api/pvp": return Need(get) ?? Ok(host.GetPvp());
                case "/api/gear": return Need(get) ?? Ok(host.GetGearCompare());
                case "/api/stats": return Need(get) ?? Ok(host.GetStatRanges());
                case "/api/clan": return Need(get) ?? Ok(host.GetClan());
                case "/api/log": return Need(get) ?? Log_(req);
                case "/api/frame": return Need(get) ?? Frame(req);
                case "/api/devices": return Need(get) ?? Ok(new { devices = tokens.List(), current = who.Id });
                case "/api/command": return Need(post) ?? Command(req);
                case StandbyApi.StartRoute:
                    {
                        // The phone asked the standby helper to start the app, and the app is already here (the page was stale).
                        // Asking for the game as well is the same as Open on the Controls tab, "I'm playing" pause included.
                        if (!post) return Need(false);
                        var body = JsonBody(req);
                        if (!GetBool(body, "game", false)) return Ok(new { ok = true, message = "Anvil Aide is running." });
                        CommandResult opened;
                        lock (commandGate) opened = host.Execute(RemoteCommands.OpenInstance, new Dictionary<string, object>());
                        return Ok(new { ok = opened != null && opened.Ok, message = opened == null ? "" : opened.Message });
                    }
                case "/api/tap": return Need(post) ?? Tap(req);
                case "/api/unpair":
                    if (!post) return Error(405, "method", "Use POST.");
                    JsonBody(req);
                    if (who.Id != "local") tokens.Revoke(who.Id);
                    return Ok(new { ok = true }).Header("Set-Cookie", CookieName + "=; Path=/; Max-Age=0; HttpOnly; SameSite=Strict");
                case "/api/devices/revoke":
                    {
                        if (!post) return Error(405, "method", "Use POST.");
                        var body = JsonBody(req);
                        if (GetBool(body, "all", false)) return Ok(new { ok = true, revoked = tokens.RevokeAll() });
                        string id = GetString(body, "id", 40, true);
                        return Ok(new { ok = tokens.Revoke(id), revoked = 1 });
                    }
            }
            return Error(404, "not-found", "No such API.");
        }

        static HttpResponse Need(bool ok) { return ok ? null : Error(405, "method", "Wrong method for this address."); }

        RemoteStatus Stamp(RemoteStatus s)
        {
            if (s == null) s = new RemoteStatus { State = "error", StateText = "No status" };
            s.ServerNowMs = Epoch.Ms(clock.UtcNow);
            return s;
        }

        // ---- authentication -------------------------------------------------------------------

        DeviceInfo Authenticate(HttpRequest req)
        {
            string token = null;
            string auth = req.Header("Authorization");
            if (auth != null && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = auth.Substring(7).Trim();
            if (token == null) token = req.Cookie(CookieName);
            if (token != null)
            {
                DeviceInfo d = tokens.Validate(token, req.RemoteAddress == null ? null : req.RemoteAddress.ToString());
                if (d != null) return d;
            }
            // The exemption is for a browser on this PC addressed as localhost / 127.0.0.1. A page on another site that
            // re-points its own name at 127.0.0.1 (DNS rebinding) still sends its own name in Host, so it never qualifies.
            if (options.LoopbackExempt && req.IsLoopback && HostIsLocal(req.Header("Host"))) return LocalDevice;
            return null;
        }

        public static bool HostIsLocal(string hostHeader)
        {
            string h = (hostHeader ?? "").Trim();
            if (h.Length == 0) return false;
            if (h[0] == '[') { int close = h.IndexOf(']'); if (close < 0) return false; h = h.Substring(1, close - 1); }
            else { int colon = h.LastIndexOf(':'); if (colon >= 0 && h.IndexOf(':') == colon) h = h.Substring(0, colon); }
            if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
            System.Net.IPAddress ip;
            return System.Net.IPAddress.TryParse(h, out ip) && System.Net.IPAddress.IsLoopback(ip);
        }

        HttpResponse Pair(HttpRequest req)
        {
            var body = JsonBody(req);
            string pin = GetString(body, "pin", 12, false) ?? "";
            string name = GetString(body, "name", 60, false) ?? "Phone";
            string address = req.RemoteAddress == null ? "?" : req.RemoteAddress.ToString();
            PairResult r = pairing.TryPair(pin.Trim(), name, address);
            switch (r.Status)
            {
                case PairStatus.Ok:
                    string cookie = CookieName + "=" + r.Token + "; Path=/; Max-Age=" + (CookieDays * 86400) + "; HttpOnly; SameSite=Strict";
                    return Ok(new { ok = true, token = r.Token, device = r.Device }).Header("Set-Cookie", cookie);
                case PairStatus.LockedOut:
                    return Error(429, "locked-out", "Too many wrong PINs. Try again in " + Math.Max(1, (r.RetryAfterSeconds + 59) / 60) + " minute(s).",
                        new { retryAfterSeconds = r.RetryAfterSeconds }).Header("Retry-After", r.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture));
                case PairStatus.Expired: return Error(403, "pin-expired", "That PIN expired. Show a new PIN on the PC.");
                case PairStatus.NoPin: return Error(403, "no-pin", "No PIN is showing on the PC. Open Phone access in Anvil Aide and show one.");
                case PairStatus.Invalid: return Error(403, "bad-pin", "Enter the 6-digit PIN shown on the PC.", new { attemptsLeft = r.AttemptsLeft });
                default: return Error(403, "bad-pin", r.AttemptsLeft > 0 ? "Wrong PIN." : "Wrong PIN. Show a new PIN on the PC.", new { attemptsLeft = r.AttemptsLeft });
            }
        }

        // ---- endpoints ------------------------------------------------------------------------

        HttpResponse Log_(HttpRequest req)
        {
            long since = 0;
            string s;
            if (req.Query.TryGetValue("since", out s) && !long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out since)) since = 0;
            LogPage page = host.GetLog(since) ?? new LogPage();
            if (page.Entries != null && page.Entries.Count > 500) page.Entries = page.Entries.Skip(page.Entries.Count - 500).ToList();
            return Ok(page);
        }

        HttpResponse Frame(HttpRequest req)
        {
            byte[] png = host.GetLatestFramePng();
            if (png == null || png.Length == 0) return Error(404, "no-frame", "No screen capture yet.");
            int width = 0;
            string w;
            if (req.Query.TryGetValue("w", out w) && int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out width)) width = Math.Max(120, Math.Min(1080, width));
            string fmt;
            bool wantJpeg = req.Query.TryGetValue("fmt", out fmt) && (fmt == "jpg" || fmt == "jpeg");
            string etag = FrameEncoder.Etag(png, width, wantJpeg);
            if (req.Header("If-None-Match") == etag) return HttpResponse.Empty(304).Header("ETag", etag);
            bool isJpeg;
            byte[] bytes = FrameEncoder.Encode(png, width, wantJpeg, out isJpeg);
            return HttpResponse.Bytes(200, FrameEncoder.ContentType(isJpeg), bytes).Header("ETag", etag).Header("X-Frame-Reference", "1080x1920");
        }

        HttpResponse Tap(HttpRequest req)
        {
            var body = JsonBody(req);
            int x = GetInt(body, "x", 0, 1079), y = GetInt(body, "y", 0, 1919);
            lock (commandGate)
            {
                DateTime now = clock.UtcNow;
                if ((now - lastTap).TotalMilliseconds < 200) throw new ApiError(429, "too-fast", "Wait a moment between taps.");
                lastTap = now;
            }
            // "I'm playing" means the owner is on the game from their phone: no input may reach BlueStacks until Resume.
            RemoteStatus st = host.GetStatus();
            if (st != null && st.PausedUntilMs.HasValue && st.PausedUntilMs.Value > Epoch.Ms(clock.UtcNow))
                return Ok(CommandResult.Fail("You are playing, so taps are off. Press Resume first."));
            return Ok(host.ManualTap(x, y) ?? CommandResult.Fail("The app gave no answer."));
        }

        HttpResponse Command(HttpRequest req)
        {
            var body = JsonBody(req);
            string command = GetString(body, "command", 40, true);
            var raw = body.ContainsKey("args") ? body["args"] as Dictionary<string, object> : null;
            if (raw == null) raw = new Dictionary<string, object>();
            var args = new Dictionary<string, object>();
            switch (command)
            {
                case RemoteCommands.Start: case RemoteCommands.Stop: case RemoteCommands.Resume:
                case RemoteCommands.OpenInstance: case RemoteCommands.CloseInstance: case RemoteCommands.ScanPvp:
                    break;
                case RemoteCommands.RunNow:
                    args["task"] = GetId(raw, "task");
                    break;
                case RemoteCommands.Pause:
                    args["minutes"] = GetInt(raw, "minutes", 1, RemoteCommands.MaxPauseMinutes);
                    break;
                case RemoteCommands.SetTaskEnabled:
                    args["task"] = GetId(raw, "task");
                    if (!raw.ContainsKey("enabled") || !(raw["enabled"] is bool)) throw new ApiError(400, "bad-args", "\"enabled\" must be true or false.");
                    args["enabled"] = (bool)raw["enabled"];
                    break;
                case RemoteCommands.SetResearchMode:
                    args["tree"] = GetId(raw, "tree");
                    string mode = GetString(raw, "mode", 20, true);
                    if (!RemoteCommands.Modes.Contains(mode)) throw new ApiError(400, "bad-args", "Unknown research mode.");
                    args["mode"] = mode;
                    string node = GetString(raw, "focusNode", 80, false);
                    if (mode == RemoteCommands.ModeFocus && string.IsNullOrWhiteSpace(node)) throw new ApiError(400, "bad-args", "Pick the node to focus on.");
                    args["focusNode"] = string.IsNullOrWhiteSpace(node) ? null : node;
                    break;
                default:
                    throw new ApiError(400, "unknown-command", "Unknown command.");
            }
            CommandResult result;
            lock (commandGate) { result = host.Execute(command, args) ?? CommandResult.Fail("The app gave no answer."); }
            Log.Info("Phone command: " + command + (args.Count == 0 ? "" : " " + string.Join(", ", args.Select(kv => kv.Key + "=" + kv.Value))) + " -> " + (result.Ok ? "ok" : "refused"));
            return Ok(result);
        }

        // ---- helpers --------------------------------------------------------------------------

        static HttpResponse Ok(object value)
        {
            return HttpResponse.JsonText(200, ApiJson.Write(value));
        }

        static HttpResponse Error(int status, string code, string message, object extra = null)
        {
            var d = new Dictionary<string, object> { { "error", code }, { "message", message } };
            if (extra != null)
                foreach (var p in extra.GetType().GetProperties()) d[p.Name] = p.GetValue(extra, null);
            return HttpResponse.JsonText(status, ApiJson.Write(d));
        }

        /// <summary>POST bodies must be JSON objects sent as application/json (a cross-site form cannot do that without a CORS preflight).</summary>
        static Dictionary<string, object> JsonBody(HttpRequest req)
        {
            string type = req.Header("Content-Type") ?? "";
            if (!type.StartsWith("application/json", StringComparison.OrdinalIgnoreCase)) throw new ApiError(415, "bad-content-type", "Send application/json.");
            if (req.Body.Length == 0) return new Dictionary<string, object>();
            Dictionary<string, object> body;
            if (!Json.TryDeserialize(Encoding.UTF8.GetString(req.Body), out body)) throw new ApiError(400, "bad-json", "The request body is not a JSON object.");
            return body;
        }

        static string GetString(Dictionary<string, object> d, string key, int max, bool required)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null)
            {
                if (required) throw new ApiError(400, "bad-args", "\"" + key + "\" is required.");
                return null;
            }
            string s = v as string;
            if (s == null || s.Length > max || s.Any(char.IsControl)) throw new ApiError(400, "bad-args", "\"" + key + "\" is not valid.");
            if (required && s.Length == 0) throw new ApiError(400, "bad-args", "\"" + key + "\" is required.");
            return s;
        }

        static string GetId(Dictionary<string, object> d, string key)
        {
            string s = GetString(d, key, 40, true);
            if (!s.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')) throw new ApiError(400, "bad-args", "\"" + key + "\" is not valid.");
            return s;
        }

        static bool GetBool(Dictionary<string, object> d, string key, bool fallback)
        {
            object v;
            return d.TryGetValue(key, out v) && v is bool ? (bool)v : fallback;
        }

        static int GetInt(Dictionary<string, object> d, string key, int min, int max)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) throw new ApiError(400, "bad-args", "\"" + key + "\" is required.");
            double n;
            if (v is int) n = (int)v;
            else if (v is long) n = (long)v;
            else if (v is double) n = (double)v;
            else if (v is decimal) n = (double)(decimal)v;
            else throw new ApiError(400, "bad-args", "\"" + key + "\" must be a number.");
            if (double.IsNaN(n) || n != Math.Floor(n) || n < min || n > max) throw new ApiError(400, "bad-args", "\"" + key + "\" must be a whole number from " + min + " to " + max + ".");
            return (int)n;
        }
    }
}
