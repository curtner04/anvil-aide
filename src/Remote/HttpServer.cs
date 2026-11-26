using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using AnvilAide.Core;

namespace AnvilAide.Remote
{
    public sealed class HttpRequest
    {
        public string Method;
        public string Path;
        public string RawTarget;
        public Dictionary<string, string> Query = new Dictionary<string, string>(StringComparer.Ordinal);
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public byte[] Body = new byte[0];
        public IPAddress RemoteAddress;

        public string Header(string name) { string v; return Headers.TryGetValue(name, out v) ? v : null; }

        public string Cookie(string name)
        {
            string raw = Header("Cookie");
            if (raw == null) return null;
            foreach (string part in raw.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                if (string.Equals(part.Substring(0, eq).Trim(), name, StringComparison.Ordinal)) return part.Substring(eq + 1).Trim();
            }
            return null;
        }

        public bool IsLoopback { get { return RemoteAddress != null && IPAddress.IsLoopback(RemoteAddress); } }
    }

    public sealed class HttpResponse
    {
        public int Status = 200;
        public string ContentType = "text/plain; charset=utf-8";
        public byte[] Body = new byte[0];
        public List<KeyValuePair<string, string>> Headers = new List<KeyValuePair<string, string>>();

        public HttpResponse Header(string name, string value) { Headers.Add(new KeyValuePair<string, string>(name, value)); return this; }

        public static HttpResponse Bytes(int status, string contentType, byte[] body)
        {
            return new HttpResponse { Status = status, ContentType = contentType, Body = body ?? new byte[0] };
        }

        public static HttpResponse Text(int status, string text)
        {
            return Bytes(status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text ?? ""));
        }

        public static HttpResponse JsonText(int status, string json)
        {
            return Bytes(status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json ?? "null"));
        }

        public static HttpResponse Empty(int status) { return new HttpResponse { Status = status }; }
    }

    public sealed class HttpServerOptions
    {
        public string BindAddress = "0.0.0.0";
        public int Port = 8765;
        public int MaxHeaderBytes = 16 * 1024;
        public int MaxBodyBytes = 64 * 1024;
        public int MaxTargetChars = 2048;
        public int HeaderTimeoutMs = 10000;
        public int BodyTimeoutMs = 10000;
        public int IdleTimeoutMs = 8000;
        public int WriteTimeoutMs = 15000;
        public int MaxConnections = 32;
        public int MaxRequestsPerConnection = 100;
        public bool KeepAlive = true;
    }

    /// <summary>
    /// A small HTTP/1.1 server on a raw TcpListener (no HttpListener, no URL ACL, no admin rights). GET, HEAD, POST and
    /// OPTIONS, Content-Length bodies only, size limits, header/body/idle timeouts, a bounded number of connections and
    /// optional keep-alive. A bad request never throws out of the server: it gets an error response or the connection closes.
    /// </summary>
    public sealed class HttpServer : IDisposable
    {
        sealed class HttpError : Exception
        {
            public readonly int Status;
            public HttpError(int status, string message) : base(message) { Status = status; }
        }

        readonly Func<HttpRequest, HttpResponse> handler;
        readonly HttpServerOptions options;
        readonly object gate = new object();
        readonly ConcurrentDictionary<TcpClient, byte> open = new ConcurrentDictionary<TcpClient, byte>();
        TcpListener listener;
        Thread acceptThread;
        volatile bool stopping;
        int active;
        long served, rejected;

        public HttpServer(Func<HttpRequest, HttpResponse> handler, HttpServerOptions options = null)
        {
            if (handler == null) throw new ArgumentNullException("handler");
            this.handler = handler;
            this.options = options ?? new HttpServerOptions();
        }

        public bool IsRunning { get { lock (gate) { return listener != null; } } }
        /// <summary>The port actually bound (useful when the configured port is 0).</summary>
        public int Port { get; private set; }
        public int ActiveConnections { get { return Volatile.Read(ref active); } }
        public long RequestsServed { get { return Interlocked.Read(ref served); } }
        public long ConnectionsRejected { get { return Interlocked.Read(ref rejected); } }

        /// <summary>Binds and starts accepting. Throws SocketException when the port is taken.</summary>
        public void Start()
        {
            lock (gate)
            {
                if (listener != null) throw new InvalidOperationException("The server is already running.");
                IPAddress address = ParseBindAddress(options.BindAddress);
                // Not inheritable: a restart or an adb child must never carry the listening socket along.
                var l = SocketGuard.CreateListener(address, Math.Max(0, Math.Min(65535, options.Port)));
                listener = l;
                Port = ((IPEndPoint)l.LocalEndpoint).Port;
                stopping = false;
                var t = new Thread(() => AcceptLoop(l)) { IsBackground = true, Name = "AA http accept" };
                acceptThread = t;
                t.Start();
            }
        }

        /// <summary>
        /// "" and "*" mean every interface; "localhost" means loopback only. Anything else must be an IP address: a typo must never
        /// silently widen the listener to the whole network, so it is an error instead.
        /// </summary>
        public static IPAddress ParseBindAddress(string text)
        {
            string s = (text ?? "").Trim();
            if (s.Length == 0 || s == "*") return IPAddress.Any;
            if (s.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return IPAddress.Loopback;
            IPAddress address;
            if (!IPAddress.TryParse(s, out address)) throw new ArgumentException("\"" + s + "\" is not an IP address to listen on.");
            return address;
        }

        bool IsCurrent(TcpListener l) { lock (gate) { return ReferenceEquals(listener, l); } }

        public void Stop()
        {
            TcpListener l; Thread t;
            lock (gate)
            {
                l = listener; t = acceptThread;
                listener = null; acceptThread = null;
                stopping = true;
            }
            if (l == null) return;
            try { l.Stop(); } catch (Exception) { }
            foreach (var c in open.Keys) { try { c.Close(); } catch (Exception) { } }
            if (t != null && t != Thread.CurrentThread) t.Join(2000);
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (Volatile.Read(ref active) > 0 && DateTime.UtcNow < deadline) Thread.Sleep(10);
        }

        public void Dispose() { Stop(); }

        void AcceptLoop(TcpListener l)
        {
            while (!stopping && IsCurrent(l))
            {
                TcpClient client;
                try { client = l.AcceptTcpClient(); }
                catch (Exception)
                {
                    // A stopped listener (even one restarted quickly by Start) must end this thread, not spin on it.
                    if (stopping || !IsCurrent(l)) return;
                    Thread.Sleep(50);   // transient accept failure (for example a reset connection): keep serving
                    continue;
                }
                SocketGuard.MakeNonInheritable(client.Client);
                try
                {
                    if (Interlocked.Increment(ref active) > options.MaxConnections)
                    {
                        Interlocked.Decrement(ref active);
                        Interlocked.Increment(ref rejected);
                        RejectBusy(client);
                        continue;
                    }
                    var c = client;
                    var worker = new Thread(() =>
                    {
                        try { Serve(c); }
                        catch (Exception ex) { Log.Warn("Phone server: connection error: " + ex.GetType().Name + ": " + ex.Message); }
                        finally { Interlocked.Decrement(ref active); open.TryRemove(c, out byte _); try { c.Close(); } catch (Exception) { } }
                    }) { IsBackground = true, Name = "AA http conn" };
                    open[c] = 0;
                    worker.Start();
                }
                catch (Exception ex)
                {
                    Log.Warn("Phone server: could not start a connection: " + ex.Message);
                    try { client.Close(); } catch (Exception) { }
                }
            }
        }

        static void RejectBusy(TcpClient client)
        {
            // Answered off the accept thread: the client's request is drained briefly so the close is not a reset that would hide the 503.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    client.SendTimeout = 500;
                    NetworkStream stream = client.GetStream();
                    byte[] bytes = Encoding.ASCII.GetBytes("HTTP/1.1 503 Service Unavailable\r\nRetry-After: 2\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    stream.Write(bytes, 0, bytes.Length);
                    client.Client.Shutdown(SocketShutdown.Send);
                    stream.ReadTimeout = 300;
                    var sink = new byte[2048];
                    var until = DateTime.UtcNow.AddMilliseconds(300);
                    while (DateTime.UtcNow < until && stream.Read(sink, 0, sink.Length) > 0) { }
                }
                catch (Exception) { }
                try { client.Close(); } catch (Exception) { }
            });
        }

        // ---- one connection -------------------------------------------------------------------

        sealed class ConnReader
        {
            readonly NetworkStream stream;
            readonly byte[] buffer = new byte[8192];
            int start, end;
            public ConnReader(NetworkStream s) { stream = s; }
            public bool HasBuffered { get { return end > start; } }

            /// <summary>Reads at least one byte before the deadline. Returns 0 on EOF; throws TimeoutException on timeout.</summary>
            int Fill(DateTime deadline)
            {
                if (end > start) return end - start;
                int remaining = (int)Math.Max(1, (deadline - DateTime.UtcNow).TotalMilliseconds);
                if (DateTime.UtcNow >= deadline) throw new TimeoutException();
                stream.ReadTimeout = remaining;
                try
                {
                    int n = stream.Read(buffer, 0, buffer.Length);
                    start = 0; end = n;
                    return n;
                }
                catch (IOException ex)
                {
                    var se = ex.InnerException as SocketException;
                    if (se != null && se.SocketErrorCode == SocketError.TimedOut) throw new TimeoutException();
                    throw;
                }
            }

            /// <summary>Waits for the first byte of a request without consuming it.</summary>
            public bool WaitForData(DateTime deadline) { return Fill(deadline) > 0; }

            public int ReadByte(DateTime deadline)
            {
                if (Fill(deadline) == 0) return -1;
                return buffer[start++];
            }

            public int Read(byte[] target, int offset, int count, DateTime deadline)
            {
                if (Fill(deadline) == 0) return 0;
                int n = Math.Min(count, end - start);
                Buffer.BlockCopy(buffer, start, target, offset, n);
                start += n;
                return n;
            }
        }

        void Serve(TcpClient client)
        {
            client.NoDelay = true;
            client.SendTimeout = options.WriteTimeoutMs;
            NetworkStream stream = client.GetStream();
            var reader = new ConnReader(stream);
            IPAddress remote = null;
            try { remote = ((IPEndPoint)client.Client.RemoteEndPoint).Address; } catch (Exception) { }

            for (int n = 0; n < options.MaxRequestsPerConnection && !stopping; n++)
            {
                HttpRequest request = null;
                HttpResponse response;
                bool keep = false;
                try
                {
                    // Waiting for the first byte: the idle timeout between requests, the header timeout for the first one.
                    int wait = n == 0 ? options.HeaderTimeoutMs : options.IdleTimeoutMs;
                    if (!reader.WaitForData(DateTime.UtcNow.AddMilliseconds(wait))) return;
                    bool wantsContinue;
                    request = ReadRequest(reader, remote, out wantsContinue);
                    if (wantsContinue) WriteRaw(stream, "HTTP/1.1 100 Continue\r\n\r\n");
                    ReadBody(reader, request);
                    try { response = handler(request); }
                    catch (Exception ex)
                    {
                        Log.Error("Phone server: handler failed for " + request.Method + " " + request.Path, ex);
                        response = HttpResponse.JsonText(500, "{\"error\":\"internal\",\"message\":\"The app could not handle that request.\"}");
                    }
                    if (response == null) response = HttpResponse.JsonText(500, "{\"error\":\"internal\"}");
                    string connection = request.Header("Connection") ?? "";
                    bool http10 = request.Header(":version") == "HTTP/1.0";
                    keep = options.KeepAlive && !stopping && n + 1 < options.MaxRequestsPerConnection &&
                           (http10 ? connection.IndexOf("keep-alive", StringComparison.OrdinalIgnoreCase) >= 0
                                  : connection.IndexOf("close", StringComparison.OrdinalIgnoreCase) < 0);
                }
                catch (HttpError e)
                {
                    response = HttpResponse.JsonText(e.Status, "{\"error\":\"bad-request\",\"message\":" + Quote(e.Message) + "}");
                }
                catch (TimeoutException)
                {
                    if (n == 0 || reader.HasBuffered) response = HttpResponse.JsonText(408, "{\"error\":\"timeout\"}");
                    else return;
                }
                catch (IOException) { return; }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { return; }

                try
                {
                    Write(stream, response, request != null && request.Method == "HEAD", keep);
                    Interlocked.Increment(ref served);
                }
                catch (Exception) { return; }
                if (!keep) return;
            }
        }

        HttpRequest ReadRequest(ConnReader reader, IPAddress remote, out bool wantsContinue)
        {
            wantsContinue = false;
            var deadline = DateTime.UtcNow.AddMilliseconds(options.HeaderTimeoutMs);
            var head = new MemoryStream();
            int state = 0;   // matching \r\n\r\n
            while (state < 4)
            {
                int b = reader.ReadByte(deadline);
                if (b < 0) { if (head.Length == 0) throw new IOException("closed"); throw new HttpError(400, "The request ended early."); }
                head.WriteByte((byte)b);
                if (head.Length > options.MaxHeaderBytes) throw new HttpError(431, "The request headers are too large.");
                if (b == '\r' && (state == 0 || state == 2)) state++;
                else if (b == '\n' && (state == 1 || state == 3)) state++;
                else state = b == '\r' ? 1 : 0;
            }
            string text = Encoding.GetEncoding(28591).GetString(head.ToArray(), 0, (int)head.Length - 4);
            string[] lines = text.Split(new[] { "\r\n" }, StringSplitOptions.None);
            string[] parts = lines[0].Split(' ');
            if (parts.Length != 3) throw new HttpError(400, "Malformed request line.");
            var request = new HttpRequest { Method = parts[0], RawTarget = parts[1], RemoteAddress = remote };
            if (parts[2] != "HTTP/1.1" && parts[2] != "HTTP/1.0") throw new HttpError(505, "Only HTTP/1.0 and HTTP/1.1 are supported.");
            request.Headers[":version"] = parts[2];
            if (request.Method != "GET" && request.Method != "HEAD" && request.Method != "POST" && request.Method != "OPTIONS")
                throw new HttpError(405, "Method not allowed.");
            if (request.RawTarget.Length > options.MaxTargetChars) throw new HttpError(414, "The address is too long.");
            ParseTarget(request);

            if (lines.Length - 1 > 64) throw new HttpError(431, "Too many headers.");
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                int colon = line.IndexOf(':');
                if (colon <= 0 || line[0] == ' ' || line[0] == '\t') throw new HttpError(400, "Malformed header.");
                string name = line.Substring(0, colon);
                foreach (char ch in name) if (ch <= ' ' || ch >= 127 || ch == ':') throw new HttpError(400, "Malformed header name.");
                string value = line.Substring(colon + 1).Trim();
                if (request.Headers.ContainsKey(name) && string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase))
                    throw new HttpError(400, "Duplicate Content-Length.");
                request.Headers[name] = value;
            }
            if (request.Headers.ContainsKey("Transfer-Encoding")) throw new HttpError(501, "Chunked bodies are not supported.");
            string expect = request.Header("Expect");
            wantsContinue = expect != null && expect.Equals("100-continue", StringComparison.OrdinalIgnoreCase) && request.Header("Content-Length") != null;
            return request;
        }

        static void ParseTarget(HttpRequest request)
        {
            string target = request.RawTarget;
            if (target.Length == 0 || target[0] != '/') throw new HttpError(400, "The address must start with /.");
            int q = target.IndexOf('?');
            string rawPath = q < 0 ? target : target.Substring(0, q);
            string rawQuery = q < 0 ? "" : target.Substring(q + 1);
            for (int i = 0; i < target.Length; i++)
                if (target[i] == '%' && (i + 2 >= target.Length || !Uri.IsHexDigit(target[i + 1]) || !Uri.IsHexDigit(target[i + 2])))
                    throw new HttpError(400, "Bad escape in the address.");
            try
            {
                string path = Uri.UnescapeDataString(rawPath);
                if (path.IndexOf('\0') >= 0 || path.IndexOf('\\') >= 0) throw new HttpError(400, "Bad characters in the address.");
                foreach (string seg in path.Split('/')) if (seg == ".." || seg == ".") throw new HttpError(400, "Bad path.");
                request.Path = path;
                int count = 0;
                foreach (string pair in rawQuery.Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (++count > 32) throw new HttpError(400, "Too many query parameters.");
                    int eq = pair.IndexOf('=');
                    string k = Uri.UnescapeDataString((eq < 0 ? pair : pair.Substring(0, eq)).Replace('+', ' '));
                    string v = eq < 0 ? "" : Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
                    request.Query[k] = v;
                }
            }
            catch (UriFormatException) { throw new HttpError(400, "Bad escape in the address."); }
        }

        void ReadBody(ConnReader reader, HttpRequest request)
        {
            string cl = request.Header("Content-Length");
            if (cl == null)
            {
                if (request.Method == "POST") throw new HttpError(411, "POST needs a Content-Length.");
                return;
            }
            long length = 0;
            if (cl.Length == 0 || cl.Length > 10) throw new HttpError(400, "Bad Content-Length.");
            foreach (char ch in cl) { if (ch < '0' || ch > '9') throw new HttpError(400, "Bad Content-Length."); length = length * 10 + (ch - '0'); }
            if (length > options.MaxBodyBytes) throw new HttpError(413, "The request body is too large.");
            var body = new byte[length];
            var deadline = DateTime.UtcNow.AddMilliseconds(options.BodyTimeoutMs);
            int got = 0;
            while (got < length)
            {
                int n = reader.Read(body, got, (int)length - got, deadline);
                if (n == 0) throw new HttpError(400, "The request body ended early.");
                got += n;
            }
            request.Body = body;
        }

        static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32) sb.Append(' ');
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        static string Reason(int status)
        {
            switch (status)
            {
                case 100: return "Continue"; case 200: return "OK"; case 204: return "No Content"; case 304: return "Not Modified";
                case 400: return "Bad Request"; case 401: return "Unauthorized"; case 403: return "Forbidden"; case 404: return "Not Found";
                case 405: return "Method Not Allowed"; case 408: return "Request Timeout"; case 411: return "Length Required";
                case 413: return "Payload Too Large"; case 414: return "URI Too Long"; case 415: return "Unsupported Media Type";
                case 429: return "Too Many Requests"; case 431: return "Request Header Fields Too Large";
                case 500: return "Internal Server Error"; case 501: return "Not Implemented"; case 502: return "Bad Gateway";
                case 503: return "Service Unavailable"; case 505: return "HTTP Version Not Supported";
                default: return "Status";
            }
        }

        static void WriteRaw(NetworkStream stream, string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }

        static void Write(NetworkStream stream, HttpResponse r, bool headOnly, bool keep)
        {
            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(r.Status).Append(' ').Append(Reason(r.Status)).Append("\r\n");
            bool noBody = r.Status == 204 || r.Status == 304 || (r.Status >= 100 && r.Status < 200);
            if (!noBody && r.ContentType != null) sb.Append("Content-Type: ").Append(r.ContentType).Append("\r\n");
            sb.Append("Content-Length: ").Append(noBody ? 0 : r.Body.Length).Append("\r\n");
            sb.Append("Connection: ").Append(keep ? "keep-alive" : "close").Append("\r\n");
            sb.Append("X-Content-Type-Options: nosniff\r\nServer: Anvil Aide\r\n");
            foreach (var h in r.Headers)
            {
                // Header values never carry line breaks (response splitting).
                string name = (h.Key ?? "").Replace("\r", "").Replace("\n", "");
                string value = (h.Value ?? "").Replace("\r", " ").Replace("\n", " ");
                if (name.Length > 0) sb.Append(name).Append(": ").Append(value).Append("\r\n");
            }
            sb.Append("\r\n");
            byte[] head = Encoding.GetEncoding(28591).GetBytes(sb.ToString());
            stream.Write(head, 0, head.Length);
            if (!headOnly && !noBody && r.Body.Length > 0) stream.Write(r.Body, 0, r.Body.Length);
            stream.Flush();
        }
    }
}
