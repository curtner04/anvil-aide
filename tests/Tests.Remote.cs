using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using AnvilAide.Core;
using AnvilAide.Remote;

// Phone access (src\Remote, web\): loopback server + FakeRemoteHost. Helpers are prefixed Rm so other areas' partials never collide.
public static partial class Tests
{
    sealed class RmResult
    {
        public int Status;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public byte[] Body = new byte[0];
        public string Text { get { return Encoding.UTF8.GetString(Body); } }
        public Dictionary<string, object> Json { get { return Core_Json(Text); } }
        public string H(string name) { string v; return Headers.TryGetValue(name, out v) ? v : null; }
    }

    static Dictionary<string, object> Core_Json(string text)
    {
        Dictionary<string, object> d;
        return AnvilAide.Core.Json.TryDeserialize(text, out d) ? d : null;
    }

    static List<object> RmList(object o) { return ((IEnumerable)o).Cast<object>().ToList(); }
    static Dictionary<string, object> RmObj(object o) { return (Dictionary<string, object>)o; }

    sealed class RmFixture : IDisposable
    {
        public readonly FakeRemoteHost Host;
        public readonly ManualClock Clock = new ManualClock(new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc));
        public readonly RemoteOptions Options = new RemoteOptions { BindAddress = "127.0.0.1", Port = 0 };
        public readonly TokenStore Tokens;
        public readonly RemoteService Service;
        public readonly string TokenFile;
        public string Base { get { return "http://127.0.0.1:" + Service.Port; } }

        public RmFixture(bool loopbackExempt = false)
        {
            Options.LoopbackExempt = loopbackExempt;
            Host = new FakeRemoteHost(Clock);
            TokenFile = Path.Combine(scratch, "remote-" + Guid.NewGuid().ToString("N").Substring(0, 8), "tokens.json");
            Tokens = new TokenStore(TokenFile, Clock);
            Service = new RemoteService(Host, Options, Clock, new WebAssets(null, Path.Combine(project, "web")), Tokens);
            if (!Service.Start()) throw new InvalidOperationException("The test server did not start: " + Service.LastError);
        }

        public RmResult Call(string method, string path, object body = null, string token = null, Dictionary<string, string> headers = null, string contentType = "application/json", string rawBody = null)
        {
            return RmHttp(Base, method, path, rawBody ?? (body == null ? null : AnvilAide.Core.Json.Serialize(body)), token, headers, contentType);
        }

        public string Pair(string name = "Test phone")
        {
            string pin = Service.CreatePin().Pin;
            RmResult r = Call("POST", "/api/pair", new Dictionary<string, object> { { "pin", pin }, { "name", name } });
            return r.Status == 200 ? (string)r.Json["token"] : null;
        }

        public void Dispose() { Service.Stop(); }
    }

    static RmResult RmHttp(string baseUrl, string method, string path, string body, string token, Dictionary<string, string> headers, string contentType)
    {
        var req = (HttpWebRequest)WebRequest.Create(baseUrl + path);
        req.Method = method; req.Proxy = null; req.KeepAlive = false; req.AllowAutoRedirect = false; req.Timeout = 15000; req.ReadWriteTimeout = 15000;
        if (token != null) req.Headers["Authorization"] = "Bearer " + token;
        if (headers != null) foreach (var kv in headers) { if (kv.Key == "Cookie") req.Headers[HttpRequestHeader.Cookie] = kv.Value; else req.Headers[kv.Key] = kv.Value; }
        if (method == "POST")
        {
            byte[] bytes = Encoding.UTF8.GetBytes(body ?? "");
            if (contentType != null) req.ContentType = contentType;
            req.ContentLength = bytes.Length;
            using (Stream s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
        }
        HttpWebResponse resp;
        try { resp = (HttpWebResponse)req.GetResponse(); }
        catch (WebException ex) when (ex.Response != null) { resp = (HttpWebResponse)ex.Response; }
        using (resp)
        {
            var r = new RmResult { Status = (int)resp.StatusCode };
            foreach (string k in resp.Headers.AllKeys) r.Headers[k] = resp.Headers[k];
            using (var ms = new MemoryStream()) { resp.GetResponseStream().CopyTo(ms); r.Body = ms.ToArray(); }
            return r;
        }
    }

    // ---- raw sockets (malformed requests that HttpWebRequest would never send) ----

    static void RmSend(NetworkStream s, string text) { byte[] b = Encoding.GetEncoding(28591).GetBytes(text); s.Write(b, 0, b.Length); s.Flush(); }

    /// <summary>Reads one response: status, body text, or status -1 when the server closed without answering.</summary>
    static int RmReadStatus(NetworkStream s, out string body, out string head)
    {
        body = ""; head = "";
        var buf = new List<byte>();
        var one = new byte[1];
        s.ReadTimeout = 5000;
        try
        {
            while (true)
            {
                int n = s.Read(one, 0, 1);
                if (n == 0) { if (buf.Count == 0) return -1; break; }
                buf.Add(one[0]);
                int c = buf.Count;
                if (c >= 4 && buf[c - 4] == '\r' && buf[c - 3] == '\n' && buf[c - 2] == '\r' && buf[c - 1] == '\n') break;
            }
        }
        catch (IOException) { return -2; }
        head = Encoding.GetEncoding(28591).GetString(buf.ToArray());
        var m = Regex.Match(head, @"Content-Length: (\d+)", RegexOptions.IgnoreCase);
        int len = m.Success ? int.Parse(m.Groups[1].Value) : 0;
        var bodyBytes = new byte[len];
        int got = 0;
        try { while (got < len) { int n = s.Read(bodyBytes, got, len - got); if (n == 0) break; got += n; } } catch (IOException) { }
        body = Encoding.UTF8.GetString(bodyBytes, 0, got);
        return int.Parse(head.Substring(9, 3));
    }

    static int RmRaw(int port, string request, out string body)
    {
        using (var c = new TcpClient("127.0.0.1", port))
        {
            NetworkStream s = c.GetStream();
            RmSend(s, request);
            string head;
            return RmReadStatus(s, out body, out head);
        }
    }

    static int RmRaw(int port, string request) { string b; return RmRaw(port, request, out b); }

    [TestGroup("RemoteHttp")]
    static void RemoteHttpTests()
    {
        ServicePointManager.DefaultConnectionLimit = 64;
        ServicePointManager.Expect100Continue = false;

        // ---- the server on its own ----
        Func<HttpRequest, HttpResponse> echo = r => HttpResponse.Text(200, r.Method + " " + r.Path + " q=" + string.Join(",", r.Query.Select(kv => kv.Key + ":" + kv.Value)) + " body=" + Encoding.UTF8.GetString(r.Body));
        using (var server = new HttpServer(echo, new HttpServerOptions { BindAddress = "127.0.0.1", Port = 0 }))
        {
            server.Start();
            string b = "http://127.0.0.1:" + server.Port;
            Check(server.IsRunning && server.Port > 0, "HttpServer binds an ephemeral port");
            RmResult r = RmHttp(b, "GET", "/a%20b/c?x=1&y=two+words&z=%41", null, null, null, null);
            Equal("GET /a b/c q=x:1,y:two words,z:A body=", r.Text, "HttpServer decodes the path and query");
            r = RmHttp(b, "POST", "/p", "hello", null, null, "text/plain");
            Equal("POST /p q= body=hello", r.Text, "HttpServer reads a Content-Length body");
            r = RmHttp(b, "HEAD", "/head", null, null, null, null);
            Check(r.Status == 200 && r.Body.Length == 0 && r.H("Content-Length") != "0", "HEAD returns the headers and no body");
            r = RmHttp(b, "OPTIONS", "/x", null, null, null, null);
            Check(r.Status == 200 || r.Status == 204, "OPTIONS is answered");
            Check(r.H("X-Content-Type-Options") == "nosniff", "Responses carry X-Content-Type-Options");

            // keep-alive: two requests on one connection
            using (var c = new TcpClient("127.0.0.1", server.Port))
            {
                NetworkStream s = c.GetStream();
                string body, head;
                RmSend(s, "GET /one HTTP/1.1\r\nHost: x\r\n\r\n");
                Equal(200, RmReadStatus(s, out body, out head), "Keep-alive: first response");
                RmSend(s, "GET /two HTTP/1.1\r\nHost: x\r\n\r\nGET /three HTTP/1.1\r\nHost: x\r\nConnection: close\r\n\r\n");
                Equal(200, RmReadStatus(s, out body, out head), "Keep-alive: second response on the same connection");
                Check(body.StartsWith("GET /two"), "Keep-alive: answers are in order");
                Equal(200, RmReadStatus(s, out body, out head), "Keep-alive: a pipelined request is answered");
                Check(head.Contains("Connection: close"), "Connection: close is honoured");
                Equal(-1, RmReadStatus(s, out body, out head), "The server closes after Connection: close");
            }

            // malformed and oversized requests never crash the server
            Equal(400, RmRaw(server.Port, "garbage\r\n\r\n"), "A malformed request line gets 400");
            Equal(400, RmRaw(server.Port, "GET / HTTP/1.1 extra\r\n\r\n"), "A request line with extra parts gets 400");
            Equal(505, RmRaw(server.Port, "GET / HTTP/2.0\r\n\r\n"), "An unsupported HTTP version gets 505");
            Equal(405, RmRaw(server.Port, "DELETE / HTTP/1.1\r\nHost: x\r\n\r\n"), "An unsupported method gets 405");
            Equal(400, RmRaw(server.Port, "GET /../secret HTTP/1.1\r\nHost: x\r\n\r\n"), "Path traversal gets 400");
            Equal(400, RmRaw(server.Port, "GET /%2e%2e/secret HTTP/1.1\r\nHost: x\r\n\r\n"), "Escaped path traversal gets 400");
            Equal(400, RmRaw(server.Port, "GET /%zz HTTP/1.1\r\nHost: x\r\n\r\n"), "A bad percent escape gets 400");
            Equal(400, RmRaw(server.Port, "GET http://evil/ HTTP/1.1\r\nHost: x\r\n\r\n"), "An absolute-form target gets 400");
            Equal(414, RmRaw(server.Port, "GET /" + new string('a', 3000) + " HTTP/1.1\r\nHost: x\r\n\r\n"), "An overlong address gets 414");
            Equal(431, RmRaw(server.Port, "GET / HTTP/1.1\r\nX-Big: " + new string('a', 20000) + "\r\n\r\n"), "Oversized headers get 431");
            Equal(431, RmRaw(server.Port, "GET / HTTP/1.1\r\n" + string.Concat(Enumerable.Range(0, 100).Select(i => "X-" + i + ": 1\r\n")) + "\r\n"), "Too many headers get 431");
            Equal(413, RmRaw(server.Port, "POST / HTTP/1.1\r\nHost: x\r\nContent-Length: 100000\r\n\r\n"), "An oversized body gets 413 before it is read");
            Equal(411, RmRaw(server.Port, "POST / HTTP/1.1\r\nHost: x\r\n\r\n"), "A POST without Content-Length gets 411");
            Equal(400, RmRaw(server.Port, "POST / HTTP/1.1\r\nHost: x\r\nContent-Length: abc\r\n\r\n"), "A non-numeric Content-Length gets 400");
            Equal(400, RmRaw(server.Port, "POST / HTTP/1.1\r\nHost: x\r\nContent-Length: 1\r\nContent-Length: 2\r\n\r\nab"), "Duplicate Content-Length gets 400");
            Equal(501, RmRaw(server.Port, "POST / HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n"), "Chunked bodies get 501");
            Equal(400, RmRaw(server.Port, "GET / HTTP/1.1\r\nBad Header: x\r\n\r\n"), "A malformed header name gets 400");
            using (var c = new TcpClient("127.0.0.1", server.Port))
            {
                NetworkStream s = c.GetStream();
                RmSend(s, "POST / HTTP/1.1\r\nHost: x\r\nContent-Length: 10\r\n\r\nabc");
                c.Client.Shutdown(SocketShutdown.Send);   // the body ends early
                string body, head;
                Equal(400, RmReadStatus(s, out body, out head), "A truncated body gets 400");
            }
            using (var c = new TcpClient("127.0.0.1", server.Port)) { c.GetStream().Write(new byte[] { 0, 1, 2, 255, 254 }, 0, 5); }   // binary junk then hang up
            Equal(200, RmHttp(b, "GET", "/still-alive", null, null, null, null).Status, "The server still answers after all of that");
            Equal(200, RmRaw(server.Port, "POST / HTTP/1.1\r\nHost: x\r\nContent-Length: 3\r\nExpect: 100-continue\r\nConnection: close\r\n\r\nabc") is int code && (code == 100 || code == 200) ? 200 : 0, "Expect: 100-continue is tolerated");
        }

        // the handler throwing becomes a 500, not a crash
        using (var server = new HttpServer(r => { if (r.Path == "/boom") throw new InvalidOperationException("boom"); return HttpResponse.Text(200, "fine"); }, new HttpServerOptions { BindAddress = "127.0.0.1", Port = 0 }))
        {
            server.Start();
            string b = "http://127.0.0.1:" + server.Port;
            Equal(500, RmHttp(b, "GET", "/boom", null, null, null, null).Status, "A throwing handler gives 500");
            Equal(200, RmHttp(b, "GET", "/ok", null, null, null, null).Status, "The server survives a throwing handler");
        }

        // timeouts
        using (var server = new HttpServer(echo, new HttpServerOptions { BindAddress = "127.0.0.1", Port = 0, HeaderTimeoutMs = 400, BodyTimeoutMs = 400, IdleTimeoutMs = 400 }))
        {
            server.Start();
            string body, head;
            using (var c = new TcpClient("127.0.0.1", server.Port))
            {
                RmSend(c.GetStream(), "GET / HT");   // a slow client that never finishes its headers
                Equal(408, RmReadStatus(c.GetStream(), out body, out head), "A stalled header gets 408");
            }
            using (var c = new TcpClient("127.0.0.1", server.Port))
            {
                RmSend(c.GetStream(), "POST / HTTP/1.1\r\nHost: x\r\nContent-Length: 10\r\n\r\nabc");
                Equal(408, RmReadStatus(c.GetStream(), out body, out head), "A stalled body gets 408");
            }
            using (var c = new TcpClient("127.0.0.1", server.Port))
            {
                NetworkStream s = c.GetStream();
                RmSend(s, "GET / HTTP/1.1\r\nHost: x\r\n\r\n");
                Equal(200, RmReadStatus(s, out body, out head), "Idle test: the request is answered");
                var w = System.Diagnostics.Stopwatch.StartNew();
                Equal(-1, RmReadStatus(s, out body, out head), "An idle keep-alive connection is closed");
                Check(w.ElapsedMilliseconds < 3000, "The idle connection closes quickly");
            }
            Equal(200, RmHttp("http://127.0.0.1:" + server.Port, "GET", "/after", null, null, null, null).Status, "The server is fine after the timeouts");
        }

        // bounded concurrency: the third connection is told to go away while two handlers are busy
        var release = new ManualResetEvent(false);
        using (var server = new HttpServer(r => { release.WaitOne(5000); return HttpResponse.Text(200, "done"); }, new HttpServerOptions { BindAddress = "127.0.0.1", Port = 0, MaxConnections = 2 }))
        {
            server.Start();
            var held = new List<TcpClient>();
            for (int i = 0; i < 2; i++) { var c = new TcpClient("127.0.0.1", server.Port); RmSend(c.GetStream(), "GET / HTTP/1.1\r\nHost: x\r\n\r\n"); held.Add(c); }
            for (int i = 0; i < 100 && server.ActiveConnections < 2; i++) Thread.Sleep(20);
            Equal(2, server.ActiveConnections, "Two busy connections are counted");
            Equal(503, RmRaw(server.Port, "GET / HTTP/1.1\r\nHost: x\r\n\r\n"), "A connection over the limit gets 503");
            Check(server.ConnectionsRejected >= 1, "The rejection is counted");
            release.Set();
            string body, head;
            foreach (var c in held) { Equal(200, RmReadStatus(c.GetStream(), out body, out head), "A held request completes once released"); c.Close(); }
            for (int i = 0; i < 100 && server.ActiveConnections > 0; i++) Thread.Sleep(20);
            Equal(200, RmRaw(server.Port, "GET / HTTP/1.1\r\nHost: x\r\nConnection: close\r\n\r\n"), "Capacity returns after the busy connections finish");
        }

        // Stop and Start; a second server on the same port reports a clear error
        var stopHost = new FakeRemoteHost();
        using (var f = new RmFixture())
        {
            string token = f.Pair();
            int port = f.Service.Port;
            Equal(200, f.Call("GET", "/api/status", token: token).Status, "Stop/start: the API works before stopping");
            f.Service.Stop();
            Check(!f.Service.IsRunning, "Stop: the service reports it is stopped");
            bool refused = false;
            try { using (var c = new TcpClient("127.0.0.1", port)) { } } catch (SocketException) { refused = true; }
            Check(refused, "Stop: the port no longer accepts connections");
            f.Service.Stop();
            Check(true, "Stop twice is harmless");
            f.Options.Port = port;
            bool restarted = false;
            for (int i = 0; i < 10 && !restarted; i++) { restarted = f.Service.Start(); if (!restarted) Thread.Sleep(200); }
            Check(restarted && f.Service.Port == port, "Start again works on the same port");
            Equal(200, f.Call("GET", "/api/status", token: token).Status, "Stop/start: a paired phone stays paired");
            Check(f.Service.Start(), "Start while running is harmless");

            var second = new RemoteService(stopHost, new RemoteOptions { BindAddress = "127.0.0.1", Port = port }, f.Clock, new WebAssets(null, Path.Combine(project, "web")), new TokenStore(null, f.Clock));
            Check(!second.Start(), "A second server on a busy port does not start");
            Check(second.LastError != null && second.LastError.Contains("already in use"), "The busy-port error is readable: " + second.LastError);
        }
    }

    [TestGroup("RemoteApi")]
    static void RemoteApiTests()
    {
        ServicePointManager.DefaultConnectionLimit = 64;
        ServicePointManager.Expect100Continue = false;

        using (var f = new RmFixture())
        {
            // ---- static files need no token ----
            RmResult r = f.Call("GET", "/");
            Check(r.Status == 200 && r.H("Content-Type").StartsWith("text/html") && r.Text.Contains("Anvil Aide"), "GET / serves index.html without a token");
            Check(r.H("Content-Security-Policy") != null && r.H("Content-Security-Policy").Contains("default-src 'self'"), "index.html carries a content security policy");
            Equal(r.Text, f.Call("GET", "/index.html").Text, "/index.html is the same page");
            r = f.Call("GET", "/app.js");
            Check(r.Status == 200 && r.H("Content-Type").StartsWith("text/javascript"), "app.js has the JavaScript content type");
            string etag = r.H("ETag");
            Check(etag != null && f.Call("GET", "/app.js", headers: new Dictionary<string, string> { { "If-None-Match", etag } }).Status == 304, "A matching If-None-Match gets 304");
            Check(f.Call("GET", "/app.css").H("Content-Type").StartsWith("text/css"), "app.css has the CSS content type");
            Check(f.Call("GET", "/manifest.webmanifest").H("Content-Type").StartsWith("application/manifest+json"), "The manifest has its content type");
            r = f.Call("GET", "/icon-180.png");
            Check(r.Status == 200 && r.H("Content-Type") == "image/png" && r.Body.Length > 8 && r.Body[1] == 'P' && r.Body[2] == 'N', "The touch icon is a PNG");
            Equal(404, f.Call("GET", "/nope.html").Status, "An unknown file is 404");
            Equal(404, f.Call("GET", "/src/Remote/RemoteApi.cs").Status, "Source files are not served");
            Equal(404, f.Call("GET", "/Anvil%20Aide.exe.config").Status, "Files outside web are not served");
            Equal(405, f.Call("POST", "/app.js", rawBody: "{}").Status, "POST to a static file is 405");
            Check(f.Call("OPTIONS", "/api/status").H("Access-Control-Allow-Origin") == null, "OPTIONS grants no cross-origin access");

            // ---- every API needs a token ----
            var methods = new Dictionary<string, string>();
            foreach (string route in RemoteApi.Routes.Where(x => x != "/api/pair"))
            {
                RmResult g = f.Call("GET", route), p = f.Call("POST", route, rawBody: "{}");
                Check(g.Status == 401 && p.Status == 401, "No token: " + route + " is 401 (GET " + g.Status + ", POST " + p.Status + ")");
            }
            Equal(401, f.Call("GET", "/api/zzz").Status, "No token: an unknown API address is 401, not a hint");
            Equal(401, f.Call("GET", "/api/status", token: "00000000000000000000000000000000").Status, "A made-up token is rejected");
            Equal(401, f.Call("GET", "/api/status", token: "not-hex").Status, "A malformed token is rejected");
            Equal(401, f.Call("GET", "/api/status", headers: new Dictionary<string, string> { { "Cookie", "aa_token=ffffffffffffffffffffffffffffffff" } }).Status, "A made-up cookie is rejected");

            // ---- pairing ----
            Dictionary<string, object> pairBody(string pin) { return new Dictionary<string, object> { { "pin", pin }, { "name", "The owner's iPhone" } }; }
            r = f.Call("POST", "/api/pair", pairBody("123456"));
            Check(r.Status == 403 && (string)r.Json["error"] == "no-pin", "Pairing without a PIN showing is refused (no-pin)");
            PinInfo pin = f.Service.CreatePin();
            Check(pin.Pin.Length == 6 && pin.Pin.All(char.IsDigit), "A PIN is 6 digits");
            Check(pin.ExpiresUtc == f.Clock.UtcNow.AddMinutes(5), "A PIN is valid for 5 minutes");
            string wrong = pin.Pin == "000000" ? "111111" : "000000";
            r = f.Call("POST", "/api/pair", pairBody(wrong));
            Check(r.Status == 403 && (string)r.Json["error"] == "bad-pin" && Convert.ToInt32(r.Json["attemptsLeft"]) is int left && left > 0 && left < 5, "A wrong PIN is refused and the attempts left are reported");
            r = f.Call("POST", "/api/pair", pairBody("12ab56"));
            Equal("bad-pin", (string)r.Json["error"], "A non-numeric PIN is refused");
            r = f.Call("POST", "/api/pair", pairBody(pin.Pin));
            Equal(200, r.Status, "The right PIN pairs");
            string token = (string)r.Json["token"];
            Check(token.Length == 32 && token.All(Uri.IsHexDigit), "The token is 128 bits as 32 hex characters");
            string cookie = r.H("Set-Cookie") ?? "";
            Check(cookie.StartsWith("aa_token=" + token) && cookie.Contains("HttpOnly") && cookie.Contains("SameSite=Strict") && cookie.Contains("Path=/"), "The token is also set as a strict HttpOnly cookie");
            Equal("The owner's iPhone", (string)RmObj(r.Json["device"])["name"], "The device keeps its name");
            string stored = File.ReadAllText(f.TokenFile);
            Check(!stored.Contains(token) && stored.Contains(TokenStore.Hash(token)), "The token file holds only the SHA-256, never the token");
            Check(f.Call("POST", "/api/pair", pairBody(pin.Pin)).Status == 403, "A PIN works once");
            Check(f.Tokens.Validate(token) != null, "The token validates");

            // both ways of sending the token
            Equal(200, f.Call("GET", "/api/status", token: token).Status, "Authorization: Bearer works");
            Equal(200, f.Call("GET", "/api/status", headers: new Dictionary<string, string> { { "Cookie", "theme=x; aa_token=" + token + "; other=1" } }).Status, "The cookie works");

            // expiry
            pin = f.Service.CreatePin();
            f.Clock.Advance(TimeSpan.FromMinutes(5).Add(TimeSpan.FromSeconds(1)));
            r = f.Call("POST", "/api/pair", pairBody(pin.Pin));
            Check(r.Status == 403 && (string)r.Json["error"] == "pin-expired", "A PIN expires after 5 minutes");
            Check(f.Service.Pairing.Current == null, "An expired PIN is no longer shown");

            // lockout (per phone address) and burning (per PIN)
            pin = f.Service.CreatePin();
            RmResult last = null;
            for (int i = 0; i < 5; i++) last = f.Call("POST", "/api/pair", pairBody(wrong == pin.Pin ? "222222" : wrong));
            Check(last.Status == 429 && (string)last.Json["error"] == "locked-out" && last.H("Retry-After") != null, "Repeated wrong PINs lock the phone out (429 with Retry-After)");
            Equal(429, f.Call("POST", "/api/pair", pairBody(pin.Pin)).Status, "While locked out even the right PIN is refused");
            f.Clock.Advance(TimeSpan.FromMinutes(6));
            r = f.Call("POST", "/api/pair", pairBody(pin.Pin));
            Check(r.Status == 403 && (string)r.Json["error"] != "locked-out", "After the lockout the old PIN no longer works (it expired)");
            Equal(200, f.Call("POST", "/api/pair", pairBody(f.Service.CreatePin().Pin)).Status, "A fresh PIN pairs after the lockout");

            // ---- the JSON endpoints ----
            token = f.Pair("Phone A");
            var status = f.Call("GET", "/api/status", token: token);
            Check(status.Status == 200 && status.H("Content-Type").StartsWith("application/json") && status.H("Cache-Control") == "no-store", "/api/status is uncached JSON");
            var sj = status.Json;
            Check((string)sj["state"] == "idle" && (string)sj["version"] == "0.1.0" && sj.ContainsKey("serverNowMs"), "Status: state, version and server time");
            Equal(12, RmList(sj["tasks"]).Count, "Status: twelve tasks (0.3.6 added Clan war, 0.5.1 the pet and mount scans)");
            var t0 = RmObj(RmList(sj["tasks"])[0]);
            Check(t0.ContainsKey("nextDueMs") && t0.ContainsKey("lastResult") && t0.ContainsKey("enabled"), "Status: a task has its deadline, last result and switch");
            Equal(3, RmList(RmObj(sj["research"])["trees"]).Count, "Status: research trees");
            Check((bool)sj["instanceOpen"] && (string)sj["instanceName"] == "Pie64_2" && sj["pausedUntilMs"] == null, "Status: instance open, not paused");
            var session = f.Call("GET", "/api/session", token: token).Json;
            Check((bool)session["paired"] && (string)RmObj(session["device"])["name"] == "Phone A", "/api/session names the device");

            var pvp = f.Call("GET", "/api/pvp", token: token).Json;
            var opps = RmList(pvp["opponents"]).Select(RmObj).ToList();
            Check(opps.Count == 5 && opps.Count(o => (bool)o["recommended"]) == 1 && (string)pvp["recommendation"] == "Valkyrie", "PvP: five opponents, exactly one recommended (best expected stars)");
            Check(opps.All(o => Convert.ToDouble(o["winProbability"]) >= 0 && Convert.ToDouble(o["winProbability"]) <= 1), "PvP: probabilities are 0..1");
            Check((string)RmObj(pvp["own"])["name"] == "Owner" && RmList(RmObj(pvp["own"])["stats"]).Count == 6, "PvP: own card summary with stat lines");
            var gear = f.Call("GET", "/api/gear", token: token).Json;
            Check((bool)gear["hasItem"] && Convert.ToDouble(gear["dpsChangePercent"]) > 0 && Convert.ToDouble(gear["survivabilityChangePercent"]) < 0 && (bool)gear["estimate"], "Gear: DPS and survivability change, marked as an estimate");
            var stats = f.Call("GET", "/api/stats", token: token).Json;
            Check(RmList(stats["rows"]).Count == 5 && (string)stats["gameDataVersion"] == "2026_10_27_09_45", "Stats: roll ranges with the game data version");
            var clan = f.Call("GET", "/api/clan", token: token).Json;
            var members = RmList(clan["members"]).Select(RmObj).ToList();
            Check(members.Count == 6 && members.Count(m => (bool)m["inactive"]) == 2 && members.Any(m => (string)m["name"] == "<b>Tag</b> Bob"), "Clan: members, inactive flags, names passed through verbatim");
            Check(f.Call("GET", "/api/clan", token: token).Text.IndexOf("<b>", StringComparison.Ordinal) < 0, "Clan: '<' is escaped in the JSON text");
            var log = f.Call("GET", "/api/log?since=0", token: token).Json;
            Check(RmList(log["entries"]).Count >= 2 && Convert.ToInt64(log["lastId"]) >= 2, "Log: entries with ids");
            long lastId = Convert.ToInt64(log["lastId"]);
            Equal(0, RmList(f.Call("GET", "/api/log?since=" + lastId, token: token).Json["entries"]).Count, "Log: since the last id gives nothing new");
            Equal(200, f.Call("GET", "/api/log?since=junk", token: token).Status, "Log: a junk since value is tolerated");
            var devices = f.Call("GET", "/api/devices", token: token).Json;
            Check(RmList(devices["devices"]).Count >= 1 && !f.Call("GET", "/api/devices", token: token).Text.Contains("hash"), "Devices: listed without hashes");

            // frame
            r = f.Call("GET", "/api/frame", token: token);
            Check(r.Status == 200 && r.H("Content-Type") == "image/png" && r.Body[1] == 'P', "Frame: the full PNG");
            var small = f.Call("GET", "/api/frame?w=540&fmt=jpg", token: token);
            Check(small.Status == 200 && small.H("Content-Type") == "image/jpeg" && small.Body[0] == 0xFF && small.Body[1] == 0xD8 && small.Body.Length < r.Body.Length, "Frame: a scaled JPEG is smaller");
            Check(f.Call("GET", "/api/frame?w=540&fmt=jpg", token: token, headers: new Dictionary<string, string> { { "If-None-Match", small.H("ETag") } }).Status == 304, "Frame: unchanged frames get 304");
            f.Host.HasFrame = false;
            Equal(404, f.Call("GET", "/api/frame", token: token).Status, "Frame: none yet is 404");
            f.Host.HasFrame = true;

            // ---- commands ----
            Func<string, Dictionary<string, object>, RmResult> cmd = (name, args) => f.Call("POST", "/api/command", new Dictionary<string, object> { { "command", name }, { "args", args ?? new Dictionary<string, object>() } }, token);
            foreach (string simple in new[] { "start", "stop", "resume", "openInstance", "closeInstance", "scanPvp" })
            {
                r = cmd(simple, null);
                Check(r.Status == 200 && (bool)r.Json["ok"], "Command " + simple + " runs");
            }
            cmd("start", null);
            r = cmd("pause", new Dictionary<string, object> { { "minutes", 60 } });
            Check(r.Status == 200 && (bool)r.Json["ok"], "Command pause runs");
            Check(f.Call("GET", "/api/status", token: token).Json["pausedUntilMs"] != null && (string)f.Call("GET", "/api/status", token: token).Json["state"] == "paused", "Pause shows in the status");
            cmd("resume", null);
            Check(cmd("runNow", new Dictionary<string, object> { { "task", "eggs" } }).Status == 200, "Command runNow runs");
            Check(cmd("setTaskEnabled", new Dictionary<string, object> { { "task", "dungeons" }, { "enabled", true } }).Status == 200, "Command setTaskEnabled runs");
            Check(RmList(f.Call("GET", "/api/status", token: token).Json["tasks"]).Select(RmObj).First(t => (string)t["id"] == "dungeons")["enabled"].Equals(true), "setTaskEnabled changes the task");
            Check(cmd("setResearchMode", new Dictionary<string, object> { { "tree", "belt" }, { "mode", "focus" }, { "focusNode", "Belt Level Up II" } }).Status == 200, "Command setResearchMode runs");
            var research = RmObj(f.Call("GET", "/api/status", token: token).Json["research"]);
            Check((string)research["tree"] == "belt" && (string)research["mode"] == "focus" && (string)research["target"] == "Belt Level Up II", "Research mode and target show in the status");
            Check(f.Host.Commands.Contains("pause minutes=60") && f.Host.Commands.Contains("runNow task=eggs") && f.Host.Commands.Contains("setResearchMode tree=belt mode=focus focusNode=Belt Level Up II"), "The host received each command with its arguments");
            int before = f.Host.Commands.Count;
            Func<RmResult, bool> rejected = x => x.Status == 400 || x.Status == 415;
            Check(rejected(cmd("format-c", null)) && rejected(cmd("", null)), "Unknown commands are rejected");
            Check(rejected(cmd("pause", new Dictionary<string, object> { { "minutes", 0 } })) && rejected(cmd("pause", new Dictionary<string, object> { { "minutes", 100000 } })) &&
                  rejected(cmd("pause", new Dictionary<string, object> { { "minutes", 1.5 } })) && rejected(cmd("pause", new Dictionary<string, object> { { "minutes", "60" } })) && rejected(cmd("pause", null)), "Bad pause lengths are rejected");
            Check(rejected(cmd("runNow", null)) && rejected(cmd("runNow", new Dictionary<string, object> { { "task", "a b;rm" } })) && rejected(cmd("runNow", new Dictionary<string, object> { { "task", 5 } })), "runNow needs a clean task id");
            Check(rejected(cmd("setTaskEnabled", new Dictionary<string, object> { { "task", "eggs" }, { "enabled", "yes" } })), "setTaskEnabled needs a real boolean");
            Check(rejected(cmd("setResearchMode", new Dictionary<string, object> { { "tree", "belt" }, { "mode", "yolo" } })) && rejected(cmd("setResearchMode", new Dictionary<string, object> { { "tree", "belt" }, { "mode", "focus" } })), "Research mode must be known and focus needs a node");
            Equal(before, f.Host.Commands.Count, "Rejected commands never reach the host");
            Check((bool)cmd("runNow", new Dictionary<string, object> { { "task", "ghost" } }).Json["ok"] == false, "A host refusal comes back as ok=false");
            Equal(415, f.Call("POST", "/api/command", token: token, rawBody: "{\"command\":\"start\"}", contentType: "text/plain").Status, "A non-JSON content type is refused (415)");
            Equal(415, f.Call("POST", "/api/command", token: token, rawBody: "command=start", contentType: "application/x-www-form-urlencoded").Status, "A form post is refused (415)");
            Equal(400, f.Call("POST", "/api/command", token: token, rawBody: "{nope").Status, "Invalid JSON is 400");
            Equal(400, f.Call("POST", "/api/command", token: token, rawBody: "[1,2]").Status, "A JSON array body is 400");
            Equal(405, f.Call("GET", "/api/command", token: token).Status, "GET on a command route is 405");
            Equal(405, f.Call("POST", "/api/status", token: token, rawBody: "{}").Status, "POST on a read route is 405");
            Equal(403, f.Call("POST", "/api/command", new Dictionary<string, object> { { "command", "stop" } }, token, new Dictionary<string, string> { { "Origin", "http://evil.example" } }).Status, "A cross-site Origin is refused");
            Equal(200, f.Call("POST", "/api/command", new Dictionary<string, object> { { "command", "start" } }, token, new Dictionary<string, string> { { "Origin", "http://127.0.0.1:" + f.Service.Port } }).Status, "The same-site Origin is accepted");

            // ---- taps ----
            f.Clock.Advance(TimeSpan.FromSeconds(5));
            r = f.Call("POST", "/api/tap", new Dictionary<string, object> { { "x", 540 }, { "y", 960 } }, token);
            Check(r.Status == 200 && (bool)r.Json["ok"] && f.Host.Taps.Count == 1 && f.Host.Taps[0][0] == 540, "A tap reaches the host");
            Equal(429, f.Call("POST", "/api/tap", new Dictionary<string, object> { { "x", 10 }, { "y", 10 } }, token).Status, "Taps are rate limited");
            f.Clock.Advance(TimeSpan.FromSeconds(1));
            r = f.Call("POST", "/api/tap", new Dictionary<string, object> { { "x", 50 }, { "y", 1800 } }, token);
            Check(r.Status == 200 && !(bool)r.Json["ok"] && ((string)r.Json["message"]).Contains("Shop") && f.Host.Taps.Count == 1, "The host refuses a forbidden-zone tap and the phone is told why");
            f.Clock.Advance(TimeSpan.FromSeconds(1));
            Check(f.Call("POST", "/api/tap", new Dictionary<string, object> { { "x", 1080 }, { "y", 5 } }, token).Status == 400 && f.Call("POST", "/api/tap", new Dictionary<string, object> { { "x", -1 }, { "y", 5 } }, token).Status == 400 &&
                  f.Call("POST", "/api/tap", new Dictionary<string, object> { { "x", 5 }, { "y", 1920 } }, token).Status == 400 && f.Call("POST", "/api/tap", new Dictionary<string, object> { { "x", "5" }, { "y", 5 } }, token).Status == 400, "Out-of-range and non-numeric taps are 400");

            // ---- a failing host ----
            f.Host.ThrowOnCalls = true;
            r = f.Call("GET", "/api/status", token: token);
            Check(r.Status == 500 && (string)r.Json["error"] == "host-error" && !r.Text.Contains("fake host failure"), "A throwing host gives a generic 500");
            Equal(500, cmd("start", null).Status, "A throwing host on a command gives 500");
            f.Host.ThrowOnCalls = false;
            Equal(200, f.Call("GET", "/api/status", token: token).Status, "The server recovers once the host does");

            // ---- revoke ----
            string tokenB = f.Pair("Phone B"), tokenC = f.Pair("Phone C");
            string idB = (string)RmObj(f.Call("GET", "/api/session", token: tokenB).Json["device"])["id"];
            r = f.Call("POST", "/api/devices/revoke", new Dictionary<string, object> { { "id", idB } }, token);
            Check(r.Status == 200 && (bool)r.Json["ok"], "Revoking a device works");
            Check(f.Call("GET", "/api/status", token: tokenB).Status == 401 && f.Call("GET", "/api/status", token: tokenC).Status == 200 && f.Call("GET", "/api/status", token: token).Status == 200, "Only the revoked token stops working");
            Equal(200, f.Call("POST", "/api/unpair", new Dictionary<string, object>(), tokenC).Status, "A phone can sign itself out");
            Equal(401, f.Call("GET", "/api/status", token: tokenC).Status, "A signed-out token is dead");
            f.Call("POST", "/api/devices/revoke", new Dictionary<string, object> { { "all", true } }, token);
            Equal(401, f.Call("GET", "/api/status", token: token).Status, "Revoke all kills every token");
            Equal(0, f.Tokens.List().Count, "Revoke all empties the store");
        }

        // ---- loopback exemption is opt-in ----
        using (var f = new RmFixture(loopbackExempt: true))
        {
            Check(f.Call("GET", "/api/status").Status == 200, "With the loopback exemption on, this PC needs no token");
            Equal("This PC", (string)RmObj(f.Call("GET", "/api/session").Json["device"])["name"], "The exempt caller is shown as This PC");
        }

        // ---- concurrent clients ----
        using (var f = new RmFixture())
        {
            string token = f.Pair();
            int ok = 0, bad = 0;
            var threads = Enumerable.Range(0, 24).Select(i => new Thread(() =>
            {
                for (int k = 0; k < 5; k++)
                {
                    try
                    {
                        var res = i % 3 == 0 ? f.Call("GET", "/api/pvp", token: token) : i % 3 == 1 ? f.Call("GET", "/api/status", token: token) : f.Call("GET", "/app.js");
                        if (res.Status == 200) Interlocked.Increment(ref ok); else Interlocked.Increment(ref bad);
                    }
                    catch (Exception) { Interlocked.Increment(ref bad); }
                }
            })).ToList();
            foreach (var t in threads) t.Start();
            foreach (var t in threads) t.Join(60000);
            Check(ok == 120 && bad == 0, "24 concurrent clients all get answers (" + ok + " ok, " + bad + " failed)");
        }

        // ---- units: pairing, token store, JSON, options ----
        {
            var clock = new ManualClock(new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc));
            var store = new TokenStore(null, clock);
            var pairing = new PairingService(store, clock) { MaxFailuresPerAddress = 100 };
            PinInfo p = pairing.CreatePin();
            for (int i = 0; i < 5; i++) pairing.TryPair(p.Pin == "000000" ? "999999" : "000000", "x", "10.0.0." + i);
            Equal(PairStatus.NoPin, pairing.TryPair(p.Pin, "x", "10.0.0.99").Status, "Five wrong guesses from different phones burn the PIN");
            p = pairing.CreatePin();
            Equal(PairStatus.Invalid, pairing.TryPair("12345", "x", "a").Status, "A short PIN is invalid");
            Equal(PairStatus.Ok, pairing.TryPair(p.Pin, "  \u0001Phone with a very long name that goes on and on and on  ", "a").Status, "The PIN still works after invalid guesses");
            Check(store.List()[0].Name.Length <= 40 && store.List()[0].Name.All(c => !char.IsControl(c)), "Device names are cleaned and capped");
            var pins = new HashSet<string>(Enumerable.Range(0, 200).Select(i => pairing.CreatePin().Pin));
            Check(pins.Count > 150 && pins.All(x => x.Length == 6), "PINs vary and are always 6 characters");

            DeviceInfo info;
            string tok = store.Issue("A", "1.2.3.4", out info);
            Check(store.Validate(tok) != null, "A fresh token validates");
            clock.Advance(TimeSpan.FromDays(181));
            Check(store.Validate(tok) == null, "A token unused for 180 days expires");
            for (int i = 0; i < 30; i++) store.Issue("Phone " + i, null, out info);
            Equal(TokenStore.MaxDevices, store.List().Count, "The device list is capped");

            string file = Path.Combine(scratch, "tokens-persist", "t.json");
            var s1 = new TokenStore(file, clock);
            string tk = s1.Issue("Persist", null, out info);
            var s2 = new TokenStore(file, clock);
            Check(s2.Validate(tk) != null, "Tokens survive a restart");
            Check(s2.Revoke(info.Id) && new TokenStore(file, clock).Validate(tk) == null, "A revocation survives a restart");
            File.WriteAllText(file, "{ this is not json");
            Equal(0, new TokenStore(file, clock).List().Count, "A corrupt token file means no devices, not a crash");

            Equal("null", ApiJson.Write(null), "ApiJson: null");
            Equal("{\"a\":null,\"b\":null}", ApiJson.Write(new { A = double.NaN, B = double.PositiveInfinity }), "ApiJson: NaN and Infinity become null, names become camelCase");
            Equal("\"\\u003c/script>\\n\"", ApiJson.Write("</script>\n"), "ApiJson: '<' and newlines are escaped");
            Equal("[1,2.5,true]", ApiJson.Write(new object[] { 1, 2.5, true }), "ApiJson: arrays and numbers use the invariant culture");

            string optFile = Path.Combine(scratch, "remote-options.json");
            Check(!RemoteOptions.Load(optFile).Enabled && RemoteOptions.Load(optFile).Port == 8765 && RemoteOptions.Load(optFile).BindAddress == "0.0.0.0" && !RemoteOptions.Load(optFile).LoopbackExempt, "Defaults: off, 0.0.0.0:8765, loopback not exempt");
            new RemoteOptions { Enabled = true, Port = 9001 }.Save(optFile);
            Check(RemoteOptions.Load(optFile).Enabled && RemoteOptions.Load(optFile).Port == 9001, "Options round-trip");
            File.WriteAllText(optFile, "garbage");
            Check(RemoteOptions.Load(optFile).Port == 8765, "A corrupt options file falls back to defaults");
        }
    }

    [TestGroup("RemoteWeb")]
    static void RemoteWebTests()
    {
        string web = Path.Combine(project, "web");
        Check(Directory.Exists(web), "web folder exists");
        var assets = new WebAssets(null, web);
        var names = new HashSet<string>(assets.Names(), StringComparer.Ordinal);
        foreach (string need in new[] { "index.html", "app.js", "app.css", "manifest.webmanifest", "icon-180.png", "icon-192.png", "icon-512.png" })
            Check(names.Contains(need), "web\\" + need + " exists");

        string html = File.ReadAllText(Path.Combine(web, "index.html")), js = File.ReadAllText(Path.Combine(web, "app.js")), css = File.ReadAllText(Path.Combine(web, "app.css")), manifest = File.ReadAllText(Path.Combine(web, "manifest.webmanifest"));

        // every local reference exists; nothing external
        var refs = Regex.Matches(html, @"(?:src|href)\s*=\s*""([^""]+)""").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
        Check(refs.Count >= 5, "index.html references its files (" + refs.Count + ")");
        foreach (string r in refs) Check(names.Contains(r), "index.html reference '" + r + "' exists in web\\");
        foreach (Match m in Regex.Matches(css, @"url\(\s*['""]?([^)'""]+)")) Check(m.Groups[1].Value.StartsWith("data:") || names.Contains(m.Groups[1].Value), "app.css url(" + m.Groups[1].Value + ") exists");
        foreach (Match m in Regex.Matches(js, @"['""]([A-Za-z0-9_\-]+\.(?:png|js|css|webmanifest|html|svg|ico))['""]")) Check(names.Contains(m.Groups[1].Value), "app.js file reference '" + m.Groups[1].Value + "' exists");
        Check(!Regex.IsMatch(html + js + css + manifest, @"https?://", RegexOptions.IgnoreCase), "No external http(s) addresses anywhere (works offline on the LAN)");
        Check(!Regex.IsMatch(html, @"<script(?![^>]*\bsrc=)[^>]*>"), "index.html has no inline scripts (the content security policy forbids them)");
        Check(!Regex.IsMatch(html, @"\sstyle\s*=|\son[a-z]+\s*="), "index.html has no inline styles or handlers");

        // installable on the iPhone home screen
        foreach (string needle in new[] { "apple-mobile-web-app-capable", "apple-touch-icon", "name=\"theme-color\"", "rel=\"manifest\"", "name=\"viewport\"", "viewport-fit=cover", "prefers-color-scheme" })
            Check(html.Contains(needle) || css.Contains(needle), "index.html/app.css has " + needle);
        Check(css.Contains("@media (prefers-color-scheme: dark)"), "app.css has a dark scheme");
        var mf = Core_Json(manifest);
        Check(mf != null && (string)mf["display"] == "standalone" && (string)mf["name"] == "Anvil Aide", "The manifest is valid JSON, standalone");
        foreach (object icon in RmList(mf["icons"]))
        {
            string src = (string)RmObj(icon)["src"];
            Check(names.Contains(src), "Manifest icon " + src + " exists");
            byte[] png = File.ReadAllBytes(Path.Combine(web, src));
            int width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
            Check(RmObj(icon)["sizes"].ToString() == width + "x" + width, "Manifest icon " + src + " is really " + width + "x" + width);
        }
        Equal(180, (int)((File.ReadAllBytes(Path.Combine(web, "icon-180.png"))[18] << 8) | File.ReadAllBytes(Path.Combine(web, "icon-180.png"))[19]), "The apple-touch-icon is 180 px");

        // the script calls only API routes that exist, and never inserts HTML
        var used = new HashSet<string>(Regex.Matches(js, @"['""](/api/[A-Za-z/]*)").Cast<Match>().Select(m => m.Groups[1].Value));
        Check(used.Count >= 10, "app.js uses the API (" + used.Count + " routes)");
        foreach (string route in used) Check(RemoteApi.Routes.Contains(route), "app.js route " + route + " exists in RemoteApi");
        foreach (string route in RemoteApi.Routes.Where(x => x != "/api/unpair")) Check(used.Contains(route), "RemoteApi route " + route + " is used by the phone app");
        foreach (string bad in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "XMLHttpRequest" })
            Check(js.IndexOf(bad, StringComparison.Ordinal) < 0, "app.js does not use " + bad + " (names from the game are always text)");
        Check(!Regex.IsMatch(js, @"\?\.|\?\?|=>|\bconst\b|\blet\b|`"), "app.js sticks to syntax every iPhone Safari understands");
        Check(js.Contains("data-due") && js.Contains("setTimeout(loop") && js.Contains("visibilitychange"), "app.js has live countdowns and polling that pauses in the background");
        foreach (string cmdName in RemoteCommands.All) Check(js.Contains("'" + cmdName + "'"), "app.js can send the " + cmdName + " command");
        foreach (string screen in new[] { "Status", "Controls", "PvP", "Gear", "Stat roll ranges", "Clan activity", "Screen", "Log", "Pair this phone" }) Check(js.Contains(screen) || html.Contains(screen), "The '" + screen + "' screen exists");
        Check(js.Contains("window.confirm"), "Risky commands have a confirm step");
        // 0.6.25 (the owner, 2026-12-23: "When using the screen feature I shouldn't be asked to confirm the press"): the PC's own checks guard the tap
        Check(!js.Contains("Send tap") && Regex.IsMatch(js, @"render\(true\);\s*sendTap\(\);") && js.Contains("if (S.tap || !S.frameUrl"), "A touch on the Screen picture is sent at once, one at a time");

        // content types are right for everything that ships
        foreach (string n in names)
        {
            string ct = WebAssets.ContentTypeFor(n);
            Check(ct != "application/octet-stream", "web\\" + n + " has a real content type (" + ct + ")");
        }

        // balanced braces: a cheap syntax guard for app.js when no JavaScript engine is available
        string stripped = Regex.Replace(Regex.Replace(js, @"//[^\n]*", ""), @"/\*.*?\*/", "", RegexOptions.Singleline);
        stripped = Regex.Replace(stripped, @"'(?:\\.|[^'\\\n])*'|""(?:\\.|[^""\\\n])*""", "''");
        Check(stripped.Count(c => c == '{') == stripped.Count(c => c == '}') && stripped.Count(c => c == '(') == stripped.Count(c => c == ')') && stripped.Count(c => c == '[') == stripped.Count(c => c == ']'), "app.js has balanced brackets");

        // the real exe embeds the same files under the names the server expects (Build.ps1 embeds web\ as web/<path>)
        string exe = Path.Combine(project, "build", "next", "Anvil Aide.exe");   // what tests\Run-Tests.ps1 has just built
        if (File.Exists(exe))
        {
            Assembly asm = Assembly.LoadFrom(exe);
            var embeddedAssets = new WebAssets(asm, null);
            Check(embeddedAssets.UsesEmbedded, "The built exe embeds the web files");
            foreach (string n in names)
            {
                WebAsset fromExe = embeddedAssets.Get("/" + n);
                Check(fromExe != null && fromExe.Bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(web, n.Replace('/', '\\')))), "The exe's embedded " + n + " matches web\\" + n);
            }
            Check(embeddedAssets.Get("/") != null && embeddedAssets.Get("/../Build.ps1") == null && embeddedAssets.Get("/MainWindow.xaml") == null, "Embedded lookup serves index for / and nothing outside web/");
        }
        else Check(true, "build\\out\\Anvil Aide.exe not built here: embedded-resource check skipped");

        Check(assets.Get("/..\\Build.ps1") == null && assets.Get("/../Build.ps1") == null && assets.Get("/C:/Windows/win.ini") == null && assets.Get("/app.js\0.png") == null, "WebAssets never leaves the web folder");
    }

    // Review additions: bind addresses, lockout decay, DNS-rebinding guard, taps while "I'm playing", input-path structure, odd JSON.
    [TestGroup("RemoteReview")]
    static void RemoteReviewTests()
    {
        ServicePointManager.DefaultConnectionLimit = 64;
        ServicePointManager.Expect100Continue = false;

        // ---- bind addresses: a typo never widens the listener ----
        Check(HttpServer.ParseBindAddress("").Equals(IPAddress.Any) && HttpServer.ParseBindAddress(" * ").Equals(IPAddress.Any) && HttpServer.ParseBindAddress("0.0.0.0").Equals(IPAddress.Any), "Bind: empty, * and 0.0.0.0 mean every interface");
        Check(HttpServer.ParseBindAddress("localhost").Equals(IPAddress.Loopback) && HttpServer.ParseBindAddress("LocalHost").Equals(IPAddress.Loopback), "Bind: localhost means loopback only");
        Check(HttpServer.ParseBindAddress("192.168.1.20").ToString() == "192.168.1.20", "Bind: an IP address is used as given");
        bool threw = false;
        try { HttpServer.ParseBindAddress("my-pc"); } catch (ArgumentException) { threw = true; }
        Check(threw, "Bind: a name that is not an IP address is an error, not 'all interfaces'");
        var bogus = new RemoteService(new FakeRemoteHost(), new RemoteOptions { BindAddress = "my-pc", Port = 0 }, null, new WebAssets(null, Path.Combine(project, "web")), new TokenStore(null));
        Check(!bogus.Start() && bogus.LastError != null && bogus.LastError.Contains("not an IP address"), "Bind: the service reports a readable error instead of listening on everything: " + bogus.LastError);
        var local = new RemoteService(new FakeRemoteHost(), new RemoteOptions { BindAddress = "localhost", Port = 0 }, null, new WebAssets(null, Path.Combine(project, "web")), new TokenStore(null));
        try
        {
            Check(local.Start(), "Bind: localhost starts");
            Equal(200, RmRaw(local.Port, "GET / HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n"), "Bind: localhost serves on loopback");
        }
        finally { local.Stop(); }

        // ---- restart straight away on the same port, with no retry, and the paired phone stays paired ----
        using (var f = new RmFixture())
        {
            string token = f.Pair();
            int port = f.Service.Port;
            Equal(200, f.Call("GET", "/api/status", token: token).Status, "Restart: works before");
            f.Service.Stop();
            f.Options.Port = port;
            Check(f.Service.Start() && f.Service.Port == port, "Restart: Stop then Start on the same port works the first time");
            Equal(200, f.Call("GET", "/api/status", token: token).Status, "Restart: serves again");
            for (int i = 0; i < 5; i++) { f.Service.Stop(); f.Options.Port = port; if (!f.Service.Start()) { Check(false, "Restart: cycle " + i + " failed: " + f.Service.LastError); break; } }
            Equal(200, f.Call("GET", "/api/status", token: token).Status, "Restart: still serving after five quick cycles");
        }

        // ---- lockout forgives old typos ----
        {
            var clock = new ManualClock(new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc));
            var pairing = new PairingService(new TokenStore(null, clock), clock);
            for (int i = 0; i < 4; i++) pairing.TryPair("abc", "x", "10.0.0.7");
            clock.Advance(TimeSpan.FromMinutes(6));
            for (int i = 0; i < 4; i++) Check(pairing.TryPair("abc", "x", "10.0.0.7").Status != PairStatus.LockedOut, "Lockout: typo " + (i + 1) + " after a quiet spell does not lock out");
            PairResult fifth = pairing.TryPair("abc", "x", "10.0.0.7");
            Equal(PairStatus.LockedOut, fifth.Status, "Lockout: five failures close together still lock out");
            Check(pairing.TryPair("123456", "x", "10.0.0.8").Status != PairStatus.LockedOut, "Lockout: other addresses are unaffected");
        }

        // ---- loopback exemption cannot be used through DNS rebinding ----
        foreach (string good in new[] { "127.0.0.1", "127.0.0.1:8765", "localhost", "LOCALHOST:80", "[::1]:8765", "::1", "127.5.5.5" })
            Check(RemoteApi.HostIsLocal(good), "HostIsLocal accepts '" + good + "'");
        foreach (string bad in new[] { "", "evil.example", "evil.example:8765", "127.0.0.1.evil.example", "localhost.evil.example", "192.168.1.20:8765", "[::1", "0.0.0.0", "10.0.0.1" })
            Check(!RemoteApi.HostIsLocal(bad), "HostIsLocal refuses '" + bad + "'");
        using (var f = new RmFixture(loopbackExempt: true))
        {
            Equal(200, RmRaw(f.Service.Port, "GET /api/status HTTP/1.1\r\nHost: localhost:" + f.Service.Port + "\r\nConnection: close\r\n\r\n"), "Rebinding: a request addressed to localhost is exempt");
            Equal(401, RmRaw(f.Service.Port, "GET /api/status HTTP/1.1\r\nHost: evil.example:" + f.Service.Port + "\r\nConnection: close\r\n\r\n"), "Rebinding: a request addressed to another name from this PC is not exempt");
            Equal(401, RmRaw(f.Service.Port, "GET /api/status HTTP/1.1\r\nConnection: close\r\n\r\n"), "Rebinding: no Host header is not exempt");
            Equal(401, RmRaw(f.Service.Port, "POST /api/command HTTP/1.1\r\nHost: evil.example\r\nContent-Type: application/json\r\nContent-Length: 19\r\nConnection: close\r\n\r\n{\"command\":\"start\"}"), "Rebinding: commands are refused too");
            Check(f.Host.Commands.Count == 0, "Rebinding: no command reached the host");
        }

        // ---- taps are off while "I'm playing" ----
        using (var f = new RmFixture())
        {
            string token = f.Pair();
            f.Clock.Advance(TimeSpan.FromSeconds(5));
            Func<string, Dictionary<string, object>, RmResult> cmd = (name, args) => f.Call("POST", "/api/command", new Dictionary<string, object> { { "command", name }, { "args", args ?? new Dictionary<string, object>() } }, token);
            Equal(200, cmd("pause", new Dictionary<string, object> { { "minutes", 30 } }).Status, "Playing: pause is accepted");
            f.Clock.Advance(TimeSpan.FromSeconds(1));
            RmResult r = f.Call("POST", "/api/tap", new Dictionary<string, object> { { "x", 540 }, { "y", 960 } }, token);
            Check(r.Status == 200 && !(bool)r.Json["ok"] && ((string)r.Json["message"]).Contains("playing") && f.Host.Taps.Count == 0, "Playing: a tap is refused and never reaches the host");
            f.Clock.Advance(TimeSpan.FromMinutes(31));
            r = f.Call("POST", "/api/tap", new Dictionary<string, object> { { "x", 540 }, { "y", 960 } }, token);
            Check(r.Status == 200 && (bool)r.Json["ok"] && f.Host.Taps.Count == 1, "Playing: taps work again once the pause is over");
            Equal(200, cmd("pause", new Dictionary<string, object> { { "minutes", 60 } }).Status, "Playing: pause again");
            Equal(200, cmd("resume", null).Status, "Playing: resume");
            f.Clock.Advance(TimeSpan.FromSeconds(1));
            Check((bool)f.Call("POST", "/api/tap", new Dictionary<string, object> { { "x", 600 }, { "y", 900 } }, token).Json["ok"] && f.Host.Taps.Count == 2, "Playing: Resume re-enables taps");
        }

        // ---- the only way to input is /api/tap -> IRemoteHost.ManualTap; nothing in the phone layer touches a device ----
        {
            string remoteDir = Path.Combine(project, "src", "Remote");
            foreach (string file in Directory.GetFiles(remoteDir, "*.cs"))
            {
                string text = File.ReadAllText(file);
                Check(!Regex.IsMatch(text, @"\bIDevice\b|\bAdbDevice\b|\bAdbClient\b|AnvilAide\.Device|\bFakeDevice\b|Process\.Start|\.Shell\s*\("), Path.GetFileName(file) + " has no device, adb or process access");
                Check(!Regex.IsMatch(text, @"\.\s*(Tap|Swipe|Key)\s*\("), Path.GetFileName(file) + " never calls Tap/Swipe/Key on anything");
            }
            var commandNames = RemoteCommands.All.OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Equal("closeInstance,openInstance,pause,resume,runNow,scanPvp,setResearchMode,setTaskEnabled,start,stop", string.Join(",", commandNames), "The command set is exactly the documented one (no tap, key or shell command)");
            string api = File.ReadAllText(Path.Combine(remoteDir, "RemoteApi.cs"));
            Equal(1, Regex.Matches(api, @"host\.ManualTap\(").Count, "RemoteApi calls ManualTap from exactly one place");
        }

        // ---- odd JSON never produces a 500 or takes the server down ----
        using (var f = new RmFixture())
        {
            string token = f.Pair();
            f.Clock.Advance(TimeSpan.FromSeconds(5));
            string deep = new string('[', 500) + new string(']', 500);
            string[] bodies =
            {
                deep, "{\"x\":" + deep + ",\"y\":1}", "{\"x\":1e999,\"y\":1}", "{\"x\":99999999999999999999999,\"y\":1}", "{\"x\":540.5,\"y\":1}",
                "{\"x\":null,\"y\":1}", "{\"x\":true,\"y\":1}", "{\"x\":{},\"y\":[]}", "\u0000\u0001", "{\"x\":\"\\u0000\",\"y\":1}", "null", "\"str\""
            };
            foreach (string body in bodies)
            {
                f.Clock.Advance(TimeSpan.FromSeconds(1));
                int status = f.Call("POST", "/api/tap", token: token, rawBody: body).Status;
                Check(status == 400, "Odd tap body is a clean 400 (got " + status + "): " + (body.Length > 30 ? body.Substring(0, 30) : body));
            }
            foreach (string body in bodies)
            {
                int status = f.Call("POST", "/api/command", token: token, rawBody: body).Status;
                Check(status == 400, "Odd command body is a clean 400 (got " + status + "): " + (body.Length > 30 ? body.Substring(0, 30) : body));
                status = f.Call("POST", "/api/pair", token: null, rawBody: body).Status;
                Check(status == 400 || status == 403 || status == 429, "Odd pair body is refused cleanly (got " + status + ")");
            }
            Equal(0, f.Host.Taps.Count, "No odd tap body reached the host");
            Equal(200, f.Call("GET", "/api/status", token: token).Status, "The server is fine after the odd bodies");
            Equal(400, f.Call("POST", "/api/command", new Dictionary<string, object> { { "command", "runNow" }, { "args", new Dictionary<string, object> { { "task", new string('a', 41) } } } }, token).Status, "An over-long task id is refused");
        }

        // ---- cookie authentication and malformed tokens ----
        using (var f = new RmFixture())
        {
            string token = f.Pair();
            Equal(200, f.Call("GET", "/api/status", headers: new Dictionary<string, string> { { "Cookie", "other=1; aa_token=" + token } }).Status, "A cookie token authenticates");
            Equal(401, f.Call("GET", "/api/status", headers: new Dictionary<string, string> { { "Cookie", "aa_token=" + token.Replace('a', 'g').Replace('b', 'g') + "g" } }).Status, "A mangled cookie token does not");
            Equal(401, f.Call("GET", "/api/status", token: "0123456789abcdef0123456789abcdef").Status, "An unknown well-formed token is 401");
            Equal(401, f.Call("GET", "/api/status", token: token + "0").Status, "A token with extra characters is 401");
        }
    }
}
