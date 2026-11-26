using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using AnvilAide.Core;

namespace AnvilAide.Engine
{
    /// <summary>The events that can be pushed to the phone (each switched by a flag of <see cref="NotifyOptions"/>).</summary>
    public static class NotifyKinds
    {
        public const string Attention = "attention", GemRisk = "gemRisk", ResearchStarted = "researchStarted", EggsStarted = "eggsStarted",
            RoundDone = "roundDone", DailyReset = "dailyReset", InactiveMembers = "inactiveMembers", RoundDue = "roundDue", Test = "test";

        /// <summary>Whether the user switched this kind on. <see cref="Test"/> always goes out.</summary>
        public static bool IsEnabled(string kind, NotifyOptions o)
        {
            switch (kind)
            {
                case Attention: case RoundDue: return o.OnAttention;
                case GemRisk: return o.OnGemRisk;
                case ResearchStarted: return o.OnResearchStarted;
                case EggsStarted: return o.OnEggsStarted;
                case RoundDone: return o.OnRoundDone;
                case DailyReset: return o.OnDailyReset;
                case InactiveMembers: return o.OnInactiveMembers;
                case Test: return true;
                default: return false;
            }
        }
    }

    /// <summary>One outgoing HTTP POST. Throws on any failure (the notifier logs it without the URL).</summary>
    public interface INotifyTransport
    {
        void Post(string url, IDictionary<string, string> headers, string contentType, byte[] body);
    }

    /// <summary>The real transport: HttpWebRequest over TLS 1.2, short timeouts, no redirects followed.</summary>
    public sealed class HttpNotifyTransport : INotifyTransport
    {
        public void Post(string url, IDictionary<string, string> headers, string contentType, byte[] body)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "POST";
            request.Timeout = 10000;
            request.ReadWriteTimeout = 10000;
            request.AllowAutoRedirect = false;
            request.UserAgent = "AnvilAide";
            request.ContentType = contentType;
            request.ContentLength = body.Length;
            foreach (var h in headers) request.Headers[h.Key] = h.Value;
            using (var stream = request.GetRequestStream()) stream.Write(body, 0, body.Length);
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if ((int)response.StatusCode < 200 || (int)response.StatusCode > 299) throw new IOException("HTTP " + (int)response.StatusCode);
            }
        }
    }

    /// <summary>
    /// Pushes events to ntfy and/or a Discord webhook from a background queue, so the engine never waits on the network. Rate limited
    /// (a burst cannot spam the phone) and de-duplicated. A failure is logged without the URL: the Discord webhook is a secret.
    /// </summary>
    public sealed class Notifier : IDisposable
    {
        /// <summary>At most this many messages per <see cref="Window"/>; the rest are dropped (and counted in the log).</summary>
        public const int MaxPerWindow = 6;
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
        /// <summary>The same kind and title is sent at most once per this long.</summary>
        public static readonly TimeSpan DedupeWindow = TimeSpan.FromMinutes(10);
        public const int QueueLimit = 50;

        sealed class Item { public string Kind, Title, Body, Tags; public int Priority; }

        readonly Func<NotifyOptions> options;
        readonly INotifyTransport transport;
        readonly IClock clock;
        readonly object gate = new object();
        readonly Queue<Item> queue = new Queue<Item>();
        readonly Queue<DateTime> sentTimes = new Queue<DateTime>();
        readonly Dictionary<string, DateTime> lastByKey = new Dictionary<string, DateTime>();
        Thread worker;
        readonly AutoResetEvent signal = new AutoResetEvent(false);
        volatile bool disposed;

        /// <summary>Messages dropped by the rate limit or the queue limit (for tests and the log).</summary>
        public int Dropped { get; private set; }
        /// <summary>Messages the transport accepted.</summary>
        public int Sent { get; private set; }
        public int Failed { get; private set; }

        /// <param name="startWorker">False in tests: call <see cref="Flush"/> to deliver the queue on the calling thread.</param>
        public Notifier(Func<NotifyOptions> options, INotifyTransport transport, IClock clock = null, bool startWorker = true)
        {
            this.options = options; this.transport = transport; this.clock = clock ?? SystemClock.Instance;
            if (startWorker)
            {
                worker = new Thread(Work) { IsBackground = true, Name = "Anvil Aide notifier" };
                worker.Start();
            }
        }

        /// <summary>True when a topic or webhook is set and the kind is switched on.</summary>
        public bool WouldSend(string kind)
        {
            NotifyOptions o = options();
            return (!string.IsNullOrWhiteSpace(o.NtfyTopic) || !string.IsNullOrWhiteSpace(o.DiscordWebhook)) && NotifyKinds.IsEnabled(kind, o);
        }

        /// <summary>Queues a message (returns at once). Priority 1 (min) to 5 (urgent), as ntfy numbers them.</summary>
        public bool Notify(string kind, string title, string body, int priority = 3, string tags = null)
        {
            if (!WouldSend(kind)) return false;
            DateTime now = clock.UtcNow;
            lock (gate)
            {
                string key = kind + "|" + title;
                DateTime last;
                if (lastByKey.TryGetValue(key, out last) && now - last < DedupeWindow) return false;
                while (sentTimes.Count > 0 && now - sentTimes.Peek() >= Window) sentTimes.Dequeue();
                if (sentTimes.Count >= MaxPerWindow || queue.Count >= QueueLimit)
                {
                    Dropped++;
                    Log.Warn("Notification dropped (rate limit): " + title);
                    return false;
                }
                sentTimes.Enqueue(now);
                lastByKey[key] = now;
                if (lastByKey.Count > 200) foreach (var old in lastByKey.Where(kv => now - kv.Value >= DedupeWindow).Select(kv => kv.Key).ToList()) lastByKey.Remove(old);
                queue.Enqueue(new Item { Kind = kind, Title = title ?? "", Body = body ?? "", Priority = Math.Max(1, Math.Min(5, priority)), Tags = tags });
            }
            signal.Set();
            return true;
        }

        void Work()
        {
            while (!disposed)
            {
                signal.WaitOne(2000);
                Flush();
            }
        }

        /// <summary>Delivers everything queued now, on the calling thread.</summary>
        public void Flush()
        {
            while (true)
            {
                Item item;
                lock (gate) { if (queue.Count == 0) return; item = queue.Dequeue(); }
                Deliver(item);
            }
        }

        void Deliver(Item item)
        {
            NotifyOptions o = options();
            if (!string.IsNullOrWhiteSpace(o.NtfyTopic)) Attempt("ntfy", o, () => SendNtfy(o, item));
            if (!string.IsNullOrWhiteSpace(o.DiscordWebhook)) Attempt("Discord", o, () => SendDiscord(o, item));
        }

        void Attempt(string channel, NotifyOptions o, Action send)
        {
            try { send(); lock (gate) Sent++; }
            catch (Exception ex)
            {
                lock (gate) Failed++;
                Log.Warn(channel + " notification failed: " + Scrub(ex.Message, o));
            }
        }

        // ---------------------------------------------------------------- formatting

        public static string NtfyUrl(NotifyOptions o)
        {
            string server = string.IsNullOrWhiteSpace(o.NtfyServer) ? "https://ntfy.sh" : o.NtfyServer.Trim().TrimEnd('/');
            return server + "/" + Uri.EscapeDataString(o.NtfyTopic.Trim());
        }

        void SendNtfy(NotifyOptions o, Item item)
        {
            var headers = new Dictionary<string, string>
            {
                { "Title", HeaderValue(item.Title) },
                { "Priority", item.Priority.ToString() }
            };
            if (!string.IsNullOrWhiteSpace(item.Tags)) headers["Tags"] = HeaderValue(item.Tags);
            transport.Post(NtfyUrl(o), headers, "text/plain; charset=utf-8", new UTF8Encoding(false).GetBytes(item.Body));
        }

        /// <summary>The Discord body: {"content": "..."} (max 2000 characters) with mentions disabled so a name can never ping a role.</summary>
        public static string DiscordBody(string title, string body)
        {
            string text = string.IsNullOrEmpty(title) ? body : "**" + title + "**" + (string.IsNullOrEmpty(body) ? "" : "\n" + body);
            if (text.Length > 1900) text = text.Substring(0, 1900) + "...";
            return Json.Serialize(new Dictionary<string, object> { { "content", text }, { "allowed_mentions", new Dictionary<string, object> { { "parse", new object[0] } } } });
        }

        void SendDiscord(NotifyOptions o, Item item)
        {
            transport.Post(o.DiscordWebhook.Trim(), new Dictionary<string, string>(), "application/json", new UTF8Encoding(false).GetBytes(DiscordBody(item.Title, item.Body)));
        }

        /// <summary>HTTP header values must be plain ASCII on one line.</summary>
        public static string HeaderValue(string text)
        {
            var sb = new StringBuilder();
            foreach (char c in text ?? "") sb.Append(c >= 32 && c < 127 ? c : (c == '\n' || c == '\r' || c == '\t' ? ' ' : '?'));
            string s = sb.ToString().Trim();
            return s.Length > 200 ? s.Substring(0, 200) : s;
        }

        /// <summary>Removes the secrets (webhook URL, token path) from an error message before it is logged.</summary>
        public static string Scrub(string message, NotifyOptions o)
        {
            string s = message ?? "";
            string hook = (o.DiscordWebhook ?? "").Trim();
            if (hook.Length > 0)
            {
                s = s.Replace(hook, "<webhook>");
                try
                {
                    var uri = new Uri(hook);
                    foreach (string part in uri.AbsolutePath.Split('/').Where(p => p.Length >= 8)) s = s.Replace(part, "<secret>");
                }
                catch (UriFormatException) { }
            }
            // The ntfy topic is a secret too (anyone who knows it can read the messages). Very short topics are left alone: they would garble the text.
            string topic = (o.NtfyTopic ?? "").Trim();
            if (topic.Length >= 6)
            {
                s = s.Replace(topic, "<topic>");
                string escaped = Uri.EscapeDataString(topic);
                if (escaped != topic) s = s.Replace(escaped, "<topic>");
            }
            return s.Length > 300 ? s.Substring(0, 300) : s;
        }

        public void Dispose()
        {
            disposed = true;
            signal.Set();
            var w = worker;
            if (w != null && w != Thread.CurrentThread) w.Join(3000);
        }
    }
}
