using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using AnvilAide.Core;
using AnvilAide.Remote;

namespace AnvilAide.Engine
{
    /// <summary>
    /// The daily clan activity report for a Discord channel (0.3.11). The owner, 2026-11-15: "a daily report of this screen sent to a Discord channel I
    /// already have setup ... an easy to read activity report in this format" (the Clan tab: member, role, power, last active, status). The report
    /// is plain text: a title, a summary line, and the member table in a monospaced "diff" code block, so the columns line up and Discord colours
    /// inactive members red ("-") and active ones green ("+"). Mentions are switched off, so a member's name can never ping anyone.
    /// </summary>
    public static class ClanDiscordReport
    {
        /// <summary>Discord takes 2000 characters per message; a long clan is split over several messages, each with its own table.</summary>
        public const int MaxMessage = 1900;
        /// <summary>Names longer than this are shortened with "…" so a row stays within about 48 characters, which Discord shows unwrapped.</summary>
        public const int MaxName = 16;
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        // https://discord.com/api/webhooks/<id>/<token> (also discordapp.com, the ptb and canary hosts, and a /v10/ API version)
        static readonly Regex Hook = new Regex(@"^https://(?:(?:ptb|canary)\.)?discord(?:app)?\.com/api(?:/v\d{1,2})?/webhooks/\d{5,30}/[A-Za-z0-9_\-]{20,140}/?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>True for a Discord webhook link. Anything else is refused, so the clan's data never goes to a mistyped or foreign address.</summary>
        public static bool IsDiscordWebhook(string url)
        {
            return !string.IsNullOrWhiteSpace(url) && Hook.IsMatch(url.Trim());
        }

        /// <summary>Today's report time (<paramref name="hour"/> o'clock in <paramref name="zone"/>) as UTC. An hour skipped by a clock change moves on an hour.</summary>
        public static DateTime DueUtc(DateTime nowUtc, int hour, TimeZoneInfo zone)
        {
            zone = zone ?? TimeZoneInfo.Utc;
            DateTime local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone);
            DateTime at = DateTime.SpecifyKind(local.Date.AddHours(Math.Max(0, Math.Min(23, hour))), DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(at)) at = at.AddHours(1);
            return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(at, zone), DateTimeKind.Utc);
        }

        /// <summary>The webhook body of one message: its text, with every kind of mention switched off.</summary>
        public static string Body(string content)
        {
            return Json.Serialize(new Dictionary<string, object> { { "content", content ?? "" }, { "allowed_mentions", new Dictionary<string, object> { { "parse", new object[0] } } } });
        }

        /// <summary>
        /// The report as Discord messages (one for a clan of up to about 25 members). Members in the Clan tab's order: inactive first, then the
        /// longest away; unknown last. <paramref name="nowUtc"/> dates the title and ages an earlier scan's estimate.
        /// </summary>
        public static List<string> Messages(ClanReport report, DateTime nowUtc, TimeZoneInfo zone)
        {
            zone = zone ?? TimeZoneInfo.Utc;
            ClanReport r = report ?? new ClanReport();
            List<ClanMemberRow> members = (r.Members ?? new List<ClanMemberRow>()).Where(m => m != null)
                .OrderByDescending(m => m.Inactive).ThenByDescending(m => m.InactiveDays ?? -1).ThenBy(m => m.Name ?? "", StringComparer.OrdinalIgnoreCase).ToList();

            // ---- the title and the summary
            DateTime localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone);
            int inactive = members.Count(m => m.Inactive);
            var top = new StringBuilder();
            top.Append("**").Append(Escape(string.IsNullOrWhiteSpace(r.ClanName) ? "Clan" : r.ClanName.Trim())).Append("** · clan activity · ").Append(localNow.ToString("dddd d MMMM", C)).Append('\n');
            top.Append(members.Count).Append(members.Count == 1 ? " member · " : " members · ")
               .Append(inactive == 0 ? "nobody inactive" : "**" + inactive + " inactive**").Append(" (no activity for ").Append(Days(r.InactiveThresholdDays)).Append(" or more)");
            if (r.ScannedMs.HasValue)
            {
                DateTime scanned = Epoch.ToUtc(r.ScannedMs.Value);
                TimeSpan age = nowUtc - scanned;
                top.Append(" · scanned ").Append(age < TimeSpan.FromHours(3) ? TimeZoneInfo.ConvertTimeFromUtc(scanned, zone).ToString("HH:mm", C) : Ago(age));
            }
            top.Append('\n');
            if (r.Note != null && r.Note.StartsWith("partial", StringComparison.OrdinalIgnoreCase))
                top.Append("⚠️ The last scan did not read the whole member list, so someone may be missing.\n");
            if (r.ScannedMs.HasValue && nowUtc - Epoch.ToUtc(r.ScannedMs.Value) >= TimeSpan.FromHours(3))
                top.Append("⚠️ Anvil Aide could not scan the clan again before this report, so these are the times of the last scan.\n");

            // ---- the table: columns as wide as their longest cell. No Status column (0.3.18): Discord wrapped it onto a line of its own (the owner's
            // screenshot, 2026-11-17), and the row's colour already says it (red "-" inactive, green "+" active, plain unknown).
            string[] head = { "Member", "Role", "Power", "Active" };
            List<string[]> cells = members.Select(m => new[] { Cell(m.Name, MaxName), Cell(string.IsNullOrWhiteSpace(m.Role) ? "-" : m.Role, 12), Amount(m.Power), LastActive(m, nowUtc) }).ToList();
            int[] w = Enumerable.Range(0, head.Length).Select(i => Math.Max(head[i].Length, cells.Count == 0 ? 0 : cells.Max(c => c[i].Length))).ToArray();
            Func<string[], string> line = c => (c[0].PadRight(w[0]) + "  " + c[1].PadRight(w[1]) + "  " + c[2].PadLeft(w[2]) + "  " + c[3]).TrimEnd();
            string open = "```diff\n  " + line(head) + "\n", close = "```";
            var rows = new List<string>();
            for (int i = 0; i < members.Count; i++)
                rows.Add((members[i].Inactive ? "- " : members[i].InactiveDays.HasValue ? "+ " : "  ") + line(cells[i]));
            if (rows.Count == 0) rows.Add("  (no member could be read)");

            // ---- split into messages, each with its own table
            var messages = new List<string>();
            var sb = new StringBuilder(top.ToString()).Append(open);
            int inBlock = 0;
            foreach (string row in rows)
            {
                if (inBlock > 0 && sb.Length + row.Length + 1 + close.Length > MaxMessage)
                {
                    sb.Append(close);
                    messages.Add(sb.ToString());
                    sb.Clear().Append(open);
                    inBlock = 0;
                }
                sb.Append(row).Append('\n');
                inBlock++;
            }
            sb.Append(close);
            string foot = "\n-# Red: inactive, green: active. \"Active\" is the game's last-active time at the scan; ~ is an estimate from an earlier scan. Sent by Anvil Aide.";
            if (sb.Length + foot.Length <= MaxMessage) sb.Append(foot);
            else { messages.Add(sb.ToString()); sb.Clear().Append(foot.TrimStart('\n')); }
            messages.Add(sb.ToString());
            return messages;
        }

        /// <summary>What the game showed ("2h ago", "Online"); the own row ("self", no line in the game) is "at scan"; an earlier scan's estimate is "~14h ago".</summary>
        static string LastActive(ClanMemberRow m, DateTime nowUtc)
        {
            if (!string.IsNullOrWhiteSpace(m.LastActiveText))
                return string.Equals(m.LastActiveText, "self", StringComparison.OrdinalIgnoreCase) ? "at scan" : Cell(m.LastActiveText, 14);
            if (m.LastActiveMs.HasValue) return "~" + Ago(nowUtc - Epoch.ToUtc(m.LastActiveMs.Value));
            return "?";
        }

        static string Ago(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            if (t.TotalMinutes < 60) return (int)t.TotalMinutes + "m ago";
            if (t.TotalHours < 48) return (int)t.TotalHours + "h ago";
            return (int)t.TotalDays + "d ago";
        }

        static string Days(double days)
        {
            return days == 1 ? "1 day" : days.ToString("0.#", C) + " days";
        }

        /// <summary>Power the way the game shows it (1.72b, 727m); "?" when it was not read.</summary>
        static string Amount(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v) || v <= 0) return "?";
            Func<double, string> trim = x => x >= 100 ? Math.Round(x).ToString("0", C) : x >= 10 ? x.ToString("0.#", C) : x.ToString("0.##", C);
            if (v >= 1e12) return trim(v / 1e12) + "t";
            if (v >= 1e9) return trim(v / 1e9) + "b";
            if (v >= 1e6) return trim(v / 1e6) + "m";
            if (v >= 1e3) return trim(v / 1e3) + "k";
            return Math.Round(v).ToString(C);
        }

        /// <summary>A table cell: one line, no backtick (it could close the code block), at most <paramref name="max"/> characters.</summary>
        static string Cell(string text, int max)
        {
            string t = Regex.Replace(text ?? "?", @"[\p{C}]", " ").Replace('`', '\'').Trim();
            if (t.Length == 0) t = "?";
            return t.Length > max ? t.Substring(0, max - 1) + "…" : t;
        }

        /// <summary>Discord markdown outside the code block: the clan name's brackets and stars are shown as they are.</summary>
        static string Escape(string text)
        {
            return Regex.Replace(Regex.Replace(text, @"[\p{C}]", " "), @"([\\*_~`|>\[\]#])", @"\$1");
        }
    }

    /// <summary>
    /// Posts the clan report's messages to its webhook one after another, off the engine thread (the engine never waits on the network). One post at a
    /// time; a failure is reported with the webhook removed from the message, because the webhook is a secret.
    /// </summary>
    public sealed class ClanReportSender
    {
        readonly INotifyTransport transport;
        readonly Action<int> pause;
        int busy;

        public ClanReportSender(INotifyTransport transport, Action<int> pause = null)
        {
            this.transport = transport;
            this.pause = pause;
        }

        public bool Busy { get { return Volatile.Read(ref busy) != 0; } }

        /// <summary>
        /// Starts posting <paramref name="messages"/> in order. Returns false (and does nothing) while an earlier post is still running.
        /// <paramref name="done"/> gets null on success, or the reason it failed, and how many messages went out before that. The sender counts as busy
        /// until <paramref name="done"/> has returned, so its result is recorded before another post can start. <paramref name="background"/> false runs
        /// it on the calling thread (tests).
        /// </summary>
        public bool Post(string webhook, IList<string> messages, Action<string, int> done, bool background)
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return false;
            Action work = () =>
            {
                string error = null;
                int delivered = 0;
                try
                {
                    for (int i = 0; i < messages.Count; i++)
                    {
                        if (i > 0 && pause != null) pause(800);   // a webhook takes about five posts per two seconds
                        transport.Post(webhook.Trim(), new Dictionary<string, string>(), "application/json", new UTF8Encoding(false).GetBytes(ClanDiscordReport.Body(messages[i])));
                        delivered++;
                    }
                }
                catch (Exception ex) { error = Notifier.Scrub(ex.Message, new NotifyOptions { DiscordWebhook = webhook }); if (string.IsNullOrWhiteSpace(error)) error = ex.GetType().Name; }
                try { if (done != null) done(error, delivered); }
                catch (Exception ex) { Log.Error("The clan report's follow-up failed", ex); }
                finally { Volatile.Write(ref busy, 0); }
            };
            if (background) ThreadPool.QueueUserWorkItem(_ => work()); else work();
            return true;
        }
    }
}
