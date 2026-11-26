using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Remote;
using AnvilAide.Tasks;

namespace AnvilAide.Engine
{
    /// <summary>
    /// The daily clan activity report to Discord (0.3.11; <see cref="ClanDiscordReport"/> builds it). Once a day at the Clan card's hour (local time):
    /// <list type="bullet">
    /// <item>a clan scan from within the hour before is used as it is; otherwise the clan scan is made due, through the normal scheduler (so the
    /// "I'm playing" pause, a stopped engine and a closed game are respected), and the report waits for it;</item>
    /// <item>if no scan comes within three hours, the report goes out with the last scan, saying how old it is; a scan older than two days is not
    /// posted (the log says so);</item>
    /// <item>a post that fails is tried again every 15 minutes, at most four times a day. Nothing ever logs the webhook.</item>
    /// </list>
    /// "Post to Discord" on the Clan tab posts the current table at once (not more than once a minute) and does not count as the daily report.
    /// </summary>
    public sealed partial class EngineHost
    {
        /// <summary>State keys: the report time whose report is settled (posted, skipped or given up), the report time a scan was asked for, the last post.</summary>
        public const string KeyReportSettled = "clanReport.settled", KeyReportAsked = "clanReport.asked", KeyReportPosted = "clanReport.posted";

        public static readonly TimeSpan ReportFresh = TimeSpan.FromHours(1), ReportWaitForScan = TimeSpan.FromHours(3), ReportTooOld = TimeSpan.FromHours(48),
            ReportRetry = TimeSpan.FromMinutes(15), ManualReportGap = TimeSpan.FromMinutes(1);
        public const int ReportTries = 4;

        /// <summary>The time zone of the report hour (the PC's own; tests set another).</summary>
        internal TimeZoneInfo ReportZone = TimeZoneInfo.Local;

        /// <summary>The HTTP transport the notifier uses too (tests give a fake one, so nothing reaches the network).</summary>
        INotifyTransport reportTransport;
        ClanReportSender clanReporter;
        DateTime reportRetryAt = DateTime.MinValue, lastManualReport = DateTime.MinValue, reportFailuresDue = DateTime.MinValue;
        int reportFailures;
        string reportProblem;
        /// <summary>The messages of a daily report that did not go out yet (a post failed part of the way), and the report time they belong to.</summary>
        List<string> reportPending;
        DateTime reportPendingDue = DateTime.MinValue;

        ClanReportSender ClanReporter
        {
            get
            {
                if (clanReporter == null)
                    clanReporter = new ClanReportSender(reportTransport, ms => { if (testSleep != null) testSleep(ms); else System.Threading.Thread.Sleep(ms); });
                return clanReporter;
            }
        }

        /// <summary>Called on every pass of the engine loop: posts the day's report when it is due and its data is ready.</summary>
        void MaybeClanReport(DateTime now)
        {
            ClanOptions c = settings.Automation.Clan;
            if (c == null || !c.Enabled || !c.DailyReport || string.IsNullOrWhiteSpace(c.ReportWebhook)) return;
            lock (gate) if (now < reportRetryAt) return;
            if (ClanReporter.Busy) return;
            DateTime due = ClanDiscordReport.DueUtc(now, c.ReportHour, ReportZone);
            if (now < due) return;
            DateTime? settled = state.GetDeadline(KeyReportSettled);
            if (settled.HasValue && settled.Value >= due) return;
            if (!ClanDiscordReport.IsDiscordWebhook(c.ReportWebhook))
            {
                SetReportProblem("the clan report webhook is not a Discord webhook link");
                Log.Warn("Daily clan report not posted: the clan report webhook on the Dashboard's Clan card is not a Discord webhook link (https://discord.com/api/webhooks/...).");
                state.SetDeadline(KeyReportSettled, due);
                return;
            }
            // a post that failed part of the way goes on with the messages that did not go out (the ones that did are not posted twice)
            List<string> pending;
            lock (gate) { pending = reportPendingDue == due ? reportPending : null; if (reportPendingDue != due) reportPending = null; }
            if (pending != null && pending.Count > 0) { StartReport(now, due, pending); return; }
            ClanSnapshot snap = knowledge.Clan;
            bool any = snap != null && snap.Members != null && snap.Members.Count > 0;
            bool fresh = any && snap.ScannedUtc >= due - ReportFresh;
            if (!fresh)
            {
                // The clan is scanned first: the scan is made due, and the report waits up to 3 hours from that moment (not from the report time:
                // after a late start the old scan would otherwise go out at once, before the new one could run).
                DateTime? asked = state.GetDeadline(KeyReportAsked);
                if (!asked.HasValue || asked.Value < due)
                {
                    state.SetDeadline(KeyReportAsked, now);
                    scheduler.MakeDue(TaskIds.Clan, now);
                    Log.Info("Daily clan report: scanning the clan first.");
                    Wake();
                    return;
                }
                if (now < asked.Value + ReportWaitForScan) return;
                if (!any || now - snap.ScannedUtc > ReportTooOld)
                {
                    SetReportProblem("skipped: no clan scan in the last 2 days");
                    Log.Warn("Daily clan report skipped: there is no clan scan from the last 2 days.");
                    state.SetDeadline(KeyReportSettled, due);
                    return;
                }
            }
            StartReport(now, due);
        }

        /// <summary>"Post to Discord" on the Clan tab: the current table, now. It does not replace the daily report.</summary>
        public CommandResult PostClanReport()
        {
            ClanOptions c = settings.Automation.Clan;
            DateTime now = clock.UtcNow;
            if (c == null || string.IsNullOrWhiteSpace(c.ReportWebhook)) return CommandResult.Fail("Enter the clan report webhook on the Dashboard's Clan card first.");
            if (!ClanDiscordReport.IsDiscordWebhook(c.ReportWebhook)) return CommandResult.Fail("The clan report webhook is not a Discord webhook link. It starts with https://discord.com/api/webhooks/.");
            ClanSnapshot snap = knowledge.Clan;
            if (snap == null || snap.Members == null || snap.Members.Count == 0) return CommandResult.Fail("The clan has not been scanned yet. Press Scan now first.");
            if (ClanReporter.Busy) return CommandResult.Fail("A report is being posted right now.");
            lock (gate)
            {
                if (now - lastManualReport < ManualReportGap) return CommandResult.Fail("A report was posted less than a minute ago.");
                lastManualReport = now;
            }
            StartReport(now, null);
            return CommandResult.Success("Posting the clan report to Discord.");
        }

        /// <summary>
        /// Builds the report from the current clan data (or takes <paramref name="resume"/>, the rest of a daily report that failed part of the way) and posts
        /// it. <paramref name="due"/>: the daily report time it settles (null for a manual post, which never touches the daily report's retries).
        /// </summary>
        void StartReport(DateTime now, DateTime? due, List<string> resume = null)
        {
            string hook = settings.Automation.Clan.ReportWebhook;
            List<string> messages = resume;
            int members = -1;
            if (messages == null)
            {
                ClanReport report = EngineReports.Clan(knowledge, settings.Automation, now);
                messages = ClanDiscordReport.Messages(report, now, ReportZone);
                members = report.Members.Count;
            }
            string what = (due.HasValue ? "Daily clan report" : "Clan report") + (resume != null ? " (the rest)" : "");
            // The sender stays busy until this has run, so no second pass of the engine can start the same report while its result is recorded.
            bool started = ClanReporter.Post(hook, messages, (error, delivered) =>
            {
                DateTime at = clock.UtcNow;
                if (error == null)
                {
                    lock (gate)
                    {
                        if (due.HasValue) { reportFailures = 0; reportRetryAt = DateTime.MinValue; reportPending = null; reportProblem = null; }
                        else if (reportRetryAt == DateTime.MinValue && reportPending == null) reportProblem = null;   // a manual post leaves a daily retry alone
                    }
                    state.SetDeadline(KeyReportPosted, at);
                    if (due.HasValue) state.SetDeadline(KeyReportSettled, due.Value);
                    Log.Info(what + " posted to Discord (" + (members >= 0 ? members + " members, " : "") + messages.Count + " message" + (messages.Count == 1 ? "" : "s") + ").");
                }
                else
                {
                    bool giveUp = false;
                    lock (gate)
                    {
                        reportProblem = "the last post failed: " + error;
                        if (due.HasValue)
                        {
                            if (reportFailuresDue != due.Value) { reportFailuresDue = due.Value; reportFailures = 0; }   // the tries are counted per day
                            reportFailures++;
                            giveUp = reportFailures >= ReportTries;
                            reportRetryAt = giveUp ? DateTime.MinValue : at + ReportRetry;
                            if (giveUp) reportPending = null;
                            else if (delivered > 0) reportPending = messages.Skip(delivered).ToList();   // the next try sends only the rest
                            // (nothing went out: the next try sends the same again, the rest of an earlier try or a newly built report)
                            reportPendingDue = due.Value;
                        }
                    }
                    if (giveUp) state.SetDeadline(KeyReportSettled, due.Value);
                    Log.Warn("Clan report to Discord failed" + (delivered > 0 ? " after " + delivered + " of " + messages.Count + " messages" : "") + ": " + error
                        + (due.HasValue ? (giveUp ? ". No more tries today." : ". Trying again in 15 minutes.") : "."));
                }
                PublishSnapshot();
            }, svc.StartThread);
            if (!started) Log.Info("Clan report: a post is still running.");
        }

        void SetReportProblem(string text) { lock (gate) reportProblem = text; }

        /// <summary>The Clan tab's line about the report: "Daily Discord report at 09:00. Last posted today 09:03." Null when the report is off and no webhook is set.</summary>
        string ClanReportStatus(DateTime now)
        {
            ClanOptions c = settings.Automation.Clan;
            if (c == null || string.IsNullOrWhiteSpace(c.ReportWebhook)) return c != null && c.DailyReport ? "Daily Discord report: enter the clan report webhook on the Dashboard's Clan card." : null;
            var parts = new List<string>();
            if (c.DailyReport && c.Enabled) parts.Add("Daily Discord report at " + c.ReportHour.ToString("00", CultureInfo.InvariantCulture) + ":00.");
            else if (c.DailyReport) parts.Add("Daily Discord report: turn on Track clan activity.");
            DateTime? posted = state.GetDeadline(KeyReportPosted);
            if (posted.HasValue)
            {
                DateTime local = TimeZoneInfo.ConvertTimeFromUtc(posted.Value, ReportZone), today = TimeZoneInfo.ConvertTimeFromUtc(now, ReportZone).Date;
                parts.Add("Last posted " + (local.Date == today ? "today" : local.Date == today.AddDays(-1) ? "yesterday" : local.ToString("d MMM", CultureInfo.InvariantCulture)) + " " + local.ToString("HH:mm", CultureInfo.InvariantCulture) + ".");
            }
            string problem; lock (gate) problem = reportProblem;
            if (problem != null) parts.Add("Report: " + problem + ".");
            return parts.Count == 0 ? null : string.Join(" ", parts);
        }
    }
}
