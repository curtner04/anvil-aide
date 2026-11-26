using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Remote;
using AnvilAide.Tasks;

// 0.3.11: the daily clan activity report to Discord. The owner, 2026-11-15: "Can we have a daily report of this screen sent to a Discord channel I already
// have setup? I have a webhook created, just need a spot in the app to enter it." / "I don't want that screen specifically, but rather an easy to read
// activity report in this format." Nothing here reaches the network: the engine's transport is the test's fake.
public static partial class Tests
{
    // Fake webhook links are split in two so no source line has a real webhook's shape (the Weekly Source Backup's secret check would hold the repository).
    const string CrHook = "https://discord.com/api/webhooks/" + "123456789012345678/SECRETclanTOKENsecretCLANtokenSECRETclanTOKEN";

    /// <summary>The clan of the owner's 2026-11-15 screenshot, as the engine's report gives it.</summary>
    static ClanReport CrOwnerClan(DateTime now)
    {
        var r = new ClanReport { Available = true, ClanName = "EmberHold [HOLD]", ScannedMs = Epoch.Ms(now.AddMinutes(-4)), InactiveThresholdDays = 1 };
        Action<string, string, double, string, double?> add = (name, role, power, age, days) => r.Members.Add(new ClanMemberRow
        {
            Name = name, Role = role, Power = power, LastActiveText = age, InactiveDays = days, Inactive = days.HasValue && days.Value >= 1,
            LastActiveMs = days.HasValue ? Epoch.Ms(now.AddDays(-days.Value)) : (long?)null
        });
        add("Brenna", "R3", 1.72e9, "2d ago", 2.1); add("HeyYou", "R3", 1.58e9, "11h ago", 0.46); add("Pella", "R3", 1.83e9, "10h ago", 0.42);
        add("Marblehorni", "R3", 1.54e9, "10h ago", 0.42); add("Vessia", "R4", 1.11e9, "8h ago", 0.33); add("windcarver", "R3", 727e6, "8h ago", 0.33);
        add("KRV9", "Leader", 1.93e9, "6h ago", 0.25); add("plumtArte", "R3", 1.06e9, "5h ago", 0.21); add("QuickArrow52741", "R3", 2.07e9, "4h ago", 0.17);
        add("Halcyon512", "R4", 2.34e9, "22m ago", 0.02); add("Corv058", "Commander", 1.14e9, "self", 0);
        return r;
    }

    /// <summary>The lines of the table in a message (between the code fence and its end).</summary>
    static List<string> CrTable(string message)
    {
        int open = message.IndexOf("```diff\n", StringComparison.Ordinal), close = message.LastIndexOf("```", StringComparison.Ordinal);
        if (open < 0 || close <= open) return new List<string>();
        return message.Substring(open + 8, close - open - 8).Split('\n').Where(l => l.Length > 0).ToList();
    }

    [TestGroup("ClanReportFormat")]
    static void ClanReportFormatTests()
    {
        DateTime now = new DateTime(2026, 11, 15, 12, 1, 0, DateTimeKind.Utc);

        // ---- the owner's clan: one message, the Clan tab's columns and order, inactive red and active green
        List<string> msgs = ClanDiscordReport.Messages(CrOwnerClan(now), now, TimeZoneInfo.Utc);
        Check(msgs.Count == 1 && msgs[0].Length <= ClanDiscordReport.MaxMessage, "Eleven members fit one message (" + msgs.Count + ", " + msgs[0].Length + " characters)");
        string m = msgs[0];
        Check(m.StartsWith("**EmberHold \\[HOLD\\]** · clan activity · Sunday 15 November\n", StringComparison.Ordinal), "The title: the clan, 'clan activity' and the date: " + m.Split('\n')[0]);
        Check(m.Contains("11 members · **1 inactive** (no activity for 1 day or more) · scanned 11:57"), "The summary: members, inactive, the threshold and the scan time: " + m.Split('\n')[1]);
        List<string> table = CrTable(m);
        Check(table.Count == 12 && table[0].StartsWith("  Member", StringComparison.Ordinal) && table[0].Contains("Role") && table[0].Contains("Power") && table[0].Contains("Active") && !table[0].Contains("Status"),
            "The table has the Clan tab's columns and a row per member (" + table.Count + " lines)");
        Check(table[1].StartsWith("- Brenna ", StringComparison.Ordinal) && table[1].Contains("1.72b") && table[1].EndsWith("2d ago", StringComparison.Ordinal), "Brenna is first, red (-), 2d ago: " + table[1]);
        Check(table.Skip(2).All(l => l.StartsWith("+ ", StringComparison.Ordinal)), "Everyone else is green (+)");
        Check(table[2].StartsWith("+ HeyYou", StringComparison.Ordinal) && table.Last().StartsWith("+ Corv058", StringComparison.Ordinal) && table.Last().Contains("at scan") && table.Last().Contains("Commander"),
            "Longest away first; the own row says 'at scan', not 'self'");
        int lastActive = table[0].IndexOf("Active", StringComparison.Ordinal), role = table[0].IndexOf("Role", StringComparison.Ordinal);
        Check(table.Skip(1).All(l => l.Length > lastActive && l[lastActive - 1] == ' ' && l[lastActive] != ' ' && l[role - 1] == ' ' && l[role] != ' '), "The columns line up under their headings");
        Check(table.Any(l => l.Contains("QuickArrow52741") && l.Contains("2.07b") && l.Contains("4h ago")) && table.Any(l => l.Contains("windcarver") && l.Contains("727m")), "Powers as the game shows them (2.07b, 727m)");
        Check(m.TrimEnd().EndsWith("Sent by Anvil Aide.", StringComparison.Ordinal) && m.Contains("\n-# "), "A small footer explains the columns");
        Check(table.Max(l => l.Length) <= 48, "The table stays narrow enough for Discord not to wrap it (" + table.Max(l => l.Length) + " characters; the Status column of 0.3.17 wrapped at about 52)");

        // the webhook body: the text, every mention switched off
        var body = Json.Deserialize<Dictionary<string, object>>(ClanDiscordReport.Body(m));
        Check((string)body["content"] == m && body.ContainsKey("allowed_mentions") && ((System.Collections.ArrayList)((Dictionary<string, object>)body["allowed_mentions"])["parse"]).Count == 0, "The body is the text with mentions off");

        // ---- an unknown member, an earlier scan's estimate, a partial and an old scan
        {
            ClanReport r = CrOwnerClan(now);
            r.Members.Add(new ClanMemberRow { Name = "Newbie", Role = "R1", Power = 0, LastActiveText = null, LastActiveMs = Epoch.Ms(now.AddHours(-14)), InactiveDays = null });
            r.Note = "partial: the member list was not read to its end";
            r.ScannedMs = Epoch.Ms(now.AddHours(-14));
            string t = ClanDiscordReport.Messages(r, now, TimeZoneInfo.Utc)[0];
            string row = CrTable(t).Single(l => l.Contains("Newbie"));
            Check(row.StartsWith("  Newbie", StringComparison.Ordinal) && row.EndsWith("~14h ago", StringComparison.Ordinal) && row.Contains(" ? "), "An unknown member: no colour, '~14h ago' from an earlier scan, power '?': " + row);
            Check(t.Contains("did not read the whole member list") && t.Contains("could not scan the clan again") && t.Contains("scanned 14h ago"), "A partial scan and an old scan are said so");
        }

        // ---- names that could break the layout or the markdown
        {
            var r = new ClanReport { ClanName = "Bad*Name [X_Y]", InactiveThresholdDays = 3, ScannedMs = Epoch.Ms(now) };
            r.Members.Add(new ClanMemberRow { Name = "a`b```c", Role = "R3", Power = 1e9, LastActiveText = "1h ago", InactiveDays = 0.04 });
            r.Members.Add(new ClanMemberRow { Name = "AVeryVeryLongPlayerName123", Role = "R2", Power = 2e9, LastActiveText = "Online", InactiveDays = 0 });
            r.Members.Add(new ClanMemberRow { Name = "@everyone", Role = "R1", Power = 3e9, LastActiveText = "5m ago", InactiveDays = 0 });
            string t = ClanDiscordReport.Messages(r, now, TimeZoneInfo.Utc)[0];
            Check(t.StartsWith("**Bad\\*Name \\[X\\_Y\\]**", StringComparison.Ordinal) && t.Contains("(no activity for 3 days or more)"), "The clan name's markdown is escaped; the threshold in days");
            Check(t.Count(c => c == '`') == 6 && CrTable(t).Any(l => l.Contains("a'b'''c")), "A backtick in a name can never close the code block");
            Check(CrTable(t).Any(l => l.Contains("AVeryVeryLongPl…")) && !t.Contains("AVeryVeryLongPlayerName123"), "A long name is shortened to 16 characters");
            Check(CrTable(t).Max(l => l.Length) <= 48, "...so even the longest names keep a row within 48 characters (" + CrTable(t).Max(l => l.Length) + ")");
            Check(CrTable(t).Any(l => l.Contains("@everyone")), "A name like @everyone is only text: mentions are off in the body");
        }

        // ---- a big clan: several messages, each under the limit with its own table, every member once, the footer once
        {
            var r = new ClanReport { ClanName = "Big [BIG]", InactiveThresholdDays = 3, ScannedMs = Epoch.Ms(now) };
            for (int i = 0; i < 50; i++) r.Members.Add(new ClanMemberRow { Name = "Member" + i.ToString("00") + "LongerName", Role = "R" + (1 + i % 5), Power = 1e9 + i * 1e7, LastActiveText = (i % 23) + "h ago", InactiveDays = i * 0.1, Inactive = i * 0.1 >= 3 });
            List<string> parts = ClanDiscordReport.Messages(r, now, TimeZoneInfo.Utc);
            Check(parts.Count >= 2 && parts.All(p => p.Length <= ClanDiscordReport.MaxMessage) && parts.Where(p => p.Contains("```")).All(p => p.Contains("```diff\n  Member") && p.TrimEnd().Contains("```")),
                "Fifty members: " + parts.Count + " messages, each under 2000 characters, each with its own table and heading row");
            Check(parts.SelectMany(CrTable).Count(l => l.Contains("LongerN")) == 50 && parts.Count(p => p.Contains("Sent by Anvil Aide.")) == 1, "...every member once, the footer once");
        }

        // ---- the webhook link
        Check(ClanDiscordReport.IsDiscordWebhook(CrHook) && ClanDiscordReport.IsDiscordWebhook("https://discordapp.com/api/webhooks/" + "123456789012345678/abcdefghijklmnopqrstuvwxyzABCDEF-_12")
            && ClanDiscordReport.IsDiscordWebhook("https://ptb.discord.com/api/v10/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyz0123") && ClanDiscordReport.IsDiscordWebhook("  " + CrHook + "/ "),
            "Discord webhook links are accepted (discord.com, discordapp.com, ptb, an API version, spaces around)");
        Check(!ClanDiscordReport.IsDiscordWebhook("http://discord.com/api/webhooks/" + "123456789012345678/abcdefghijklmnopqrstuvwxyz0123") && !ClanDiscordReport.IsDiscordWebhook("https://evil.example/api/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyz0123")
            && !ClanDiscordReport.IsDiscordWebhook("https://discord.com.evil.example/api/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyz0123") && !ClanDiscordReport.IsDiscordWebhook("https://discord.com/channels/123/456")
            && !ClanDiscordReport.IsDiscordWebhook("https://discord.com/api/webhooks/123456789012345678") && !ClanDiscordReport.IsDiscordWebhook(""), "Anything else is refused: http, another host, a channel link, a link without its token, nothing");

        // ---- the report time in local time, through clock changes
        Check(ClanDiscordReport.DueUtc(new DateTime(2026, 11, 15, 5, 0, 0, DateTimeKind.Utc), 9, TimeZoneInfo.Utc) == new DateTime(2026, 11, 15, 9, 0, 0, DateTimeKind.Utc), "09:00 UTC");
        TimeZoneInfo eastern = null;
        try { eastern = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"); } catch (TimeZoneNotFoundException) { }
        if (eastern != null)
        {
            Check(ClanDiscordReport.DueUtc(new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc), 9, eastern) == new DateTime(2026, 11, 15, 14, 0, 0, DateTimeKind.Utc), "09:00 Eastern in November is 14:00 UTC");
            Check(ClanDiscordReport.DueUtc(new DateTime(2026, 7, 15, 12, 0, 0, DateTimeKind.Utc), 9, eastern) == new DateTime(2026, 7, 15, 13, 0, 0, DateTimeKind.Utc), "09:00 Eastern in July is 13:00 UTC");
            Check(ClanDiscordReport.DueUtc(new DateTime(2027, 3, 14, 12, 0, 0, DateTimeKind.Utc), 2, eastern) == new DateTime(2027, 3, 14, 7, 0, 0, DateTimeKind.Utc), "02:00 on the night the clocks go forward (it does not exist) is 03:00 EDT");
            Check(ClanDiscordReport.DueUtc(new DateTime(2026, 11, 16, 3, 0, 0, DateTimeKind.Utc), 9, eastern) == new DateTime(2026, 11, 15, 14, 0, 0, DateTimeKind.Utc), "At 22:00 Eastern the report time is still today's (local date)");
        }
    }

    static ClanSnapshot CrSnapshot(DateTime scanned)
    {
        var s = new ClanSnapshot { ScannedUtc = scanned, ClanName = "EmberHold [HOLD]" };
        s.Members.Add(new ClanMember { Name = "Brenna", Role = "R3", Power = 1.72e9, LastActiveText = "2d ago", LastSeenUtc = scanned.AddDays(-2) });
        s.Members.Add(new ClanMember { Name = "Halcyon512", Role = "R4", Power = 2.34e9, LastActiveText = "22m ago", LastSeenUtc = scanned.AddMinutes(-22) });
        s.Members.Add(new ClanMember { Name = "Corvo58", Role = "Commander", Power = 1.14e9, LastActiveText = "self", LastSeenUtc = scanned });
        return s;
    }

    [TestGroup("ClanReportEngine")]
    static void ClanReportEngineTests()
    {
        const string notifyHook = "https://discord.com/api/webhooks/" + "987654321098765432/NOTIFYtokenNOTIFYtokenNOTIFYtoken";
        Action<Settings> daily = s =>
        {
            s.Automation.Clan.Enabled = true; s.Automation.Clan.DailyReport = true; s.Automation.Clan.ReportWebhook = CrHook; s.Automation.Clan.ReportHour = 13; s.Automation.Clan.InactiveDays = 1;
            s.Automation.Notify.DiscordWebhook = notifyHook;   // Anvil Aide's own notifications: never the clan channel, and the report never goes there
        };
        Func<EnRig, List<EnTransport.Posted>> reports = rig => rig.Transport.Posts.Where(p => p.Url == CrHook).ToList();

        // ---- a scan from the hour before is used as it is: one post at 13:00, none before, none twice; again the next day
        using (var rig = new EnRig(daily))
        {
            EnTask clan = rig.Add(TaskIds.Clan, ctx => { ctx.Knowledge.Clan = CrSnapshot(ctx.Clock.UtcNow); return TaskOutcome.Done("Scanned 3 clan member(s)", ctx.Clock.UtcNow.AddHours(12)); });
            EngineHost host = rig.Create();
            host.ReportZone = TimeZoneInfo.Utc;
            EnExec(rig, RemoteCommands.Start);
            rig.Pump();
            Check(clan.Runs.Count == 1 && reports(rig).Count == 0, "At 12:00 the clan is scanned; the report waits for 13:00");
            rig.Advance(TimeSpan.FromMinutes(59)); rig.Pump();
            Check(reports(rig).Count == 0, "...nothing at 12:59");
            rig.Advance(TimeSpan.FromMinutes(1)); rig.Pump();
            Check(reports(rig).Count == 1 && clan.Runs.Count == 1, "At 13:00 the 12:00 scan is posted, without another scan");
            var post = reports(rig)[0];
            string content = (string)Json.Deserialize<Dictionary<string, object>>(post.Body)["content"];
            Check(post.ContentType == "application/json" && content.Contains("EmberHold") && CrTable(content).Any(l => l.StartsWith("- Brenna", StringComparison.Ordinal)) && content.Contains("scanned 12:00"), "The post is the report: " + content.Split('\n')[1]);
            Check(!rig.Transport.Posts.Any(p => p.Url == notifyHook && p.Body.Contains("clan activity")), "The report never goes to the notification webhook");
            rig.Advance(TimeSpan.FromMinutes(30)); rig.Pump();
            Check(reports(rig).Count == 1, "Not posted twice the same day");
            Check(host.GetClan().ReportStatus == "Daily Discord report at 13:00. Last posted today 13:00." && host.GetClan().ReportReady, "The Clan tab says when it posts and when it last did: " + host.GetClan().ReportStatus);
            rig.Advance(TimeSpan.FromHours(23)); rig.Pump();
            Check(reports(rig).Count == 1 && clan.Runs.Count == 2, "Next day 12:30: the clan was scanned again, no report yet (" + clan.Runs.Count + " scans)");
            rig.Advance(TimeSpan.FromMinutes(30)); rig.Pump();
            Check(reports(rig).Count == 2, "Next day 13:00: the second report");
        }

        // ---- an old scan: the clan is scanned first (through the scheduler), then the report goes out
        using (var rig = new EnRig(daily))
        {
            EnTask clan = rig.Add(TaskIds.Clan, ctx => { ctx.Knowledge.Clan = CrSnapshot(ctx.Clock.UtcNow); return TaskOutcome.Done("Scanned", ctx.Clock.UtcNow.AddHours(48)); });
            EngineHost host = rig.Create();
            host.ReportZone = TimeZoneInfo.Utc;
            EnExec(rig, RemoteCommands.Start);
            rig.Pump();
            rig.Advance(TimeSpan.FromHours(25)); rig.Pump(); rig.Pump();
            Check(clan.Runs.Count == 2 && reports(rig).Count == 1, "Next day 13:00 the scan was 25 hours old: the clan is scanned again, then reported (" + clan.Runs.Count + " scans, " + reports(rig).Count + " posts)");
            string content = (string)Json.Deserialize<Dictionary<string, object>>(reports(rig)[0].Body)["content"];
            Check(content.Contains("scanned 13:00") && !content.Contains("could not scan"), "...with the fresh scan");
        }

        // ---- the engine is stopped: the report waits three hours for a scan, then posts the last one and says it is old; a scan over 2 days old is never posted
        using (var rig = new EnRig(daily))
        {
            rig.Add(TaskIds.Clan, ctx => TaskOutcome.Done("Scanned"));
            EngineHost host = rig.Create();
            host.ReportZone = TimeZoneInfo.Utc;
            host.Knowledge.Clan = CrSnapshot(EnStart.AddHours(-9));   // 03:00
            rig.Advance(TimeSpan.FromHours(1)); rig.Pump();
            Check(reports(rig).Count == 0, "13:00: the engine is stopped, the scan is 10 hours old: the report waits for a scan");
            rig.Advance(TimeSpan.FromHours(2) + TimeSpan.FromMinutes(59)); rig.Pump();
            Check(reports(rig).Count == 0, "...still at 15:59");
            rig.Advance(TimeSpan.FromMinutes(1)); rig.Pump();
            Check(reports(rig).Count == 1, "16:00: the last scan is posted");
            string content = (string)Json.Deserialize<Dictionary<string, object>>(reports(rig)[0].Body)["content"];
            Check(content.Contains("scanned 13h ago") && content.Contains("could not scan the clan again"), "...saying how old it is");
            rig.Advance(TimeSpan.FromHours(23)); rig.Pump();
            Check(reports(rig).Count == 1, "The next day at 15:00 (still stopped) a scan is asked for again");
            rig.Advance(TimeSpan.FromHours(2) + TimeSpan.FromMinutes(59)); rig.Pump();
            Check(reports(rig).Count == 1, "...and the report waits 3 hours from that ask (17:59: nothing)");
            rig.Advance(TimeSpan.FromMinutes(1)); rig.Pump();
            string again = (string)Json.Deserialize<Dictionary<string, object>>(reports(rig).Last().Body)["content"];
            Check(reports(rig).Count == 2 && again.Contains("scanned 39h ago") && again.Contains("could not scan the clan again"), "At 18:00 the 39-hour-old scan is posted again, saying so (" + reports(rig).Count + ")");
        }
        using (var rig = new EnRig(daily))
        {
            var logged = new List<string>();
            Action<LogEntry> sink = e => { lock (logged) logged.Add(e.Message); };
            Log.Written += sink;
            try
            {
                EngineHost host = rig.Create();
                host.ReportZone = TimeZoneInfo.Utc;
                host.Knowledge.Clan = CrSnapshot(EnStart.AddDays(-3));
                rig.Advance(TimeSpan.FromHours(4)); rig.Pump();
                Check(reports(rig).Count == 0 && !logged.Any(l => l.Contains("Daily clan report skipped")), "16:00: a scan is asked for first");
                rig.Advance(TimeSpan.FromHours(3)); rig.Pump();
                Check(reports(rig).Count == 0 && logged.Any(l => l.Contains("Daily clan report skipped")) && host.GetClan().ReportStatus.Contains("skipped"), "19:00: a scan 3 days old is never posted; the log and the Clan tab say so");
            }
            finally { Log.Written -= sink; }
        }

        // ---- a failing post: tried again every 15 minutes, four times a day, never logging the webhook
        using (var rig = new EnRig(daily))
        {
            var logged = new List<string>();
            Action<LogEntry> sink = e => { lock (logged) logged.Add(e.Message); };
            Log.Written += sink;
            try
            {
                EngineHost host = rig.Create();
                host.ReportZone = TimeZoneInfo.Utc;
                host.Knowledge.Clan = CrSnapshot(EnStart.AddMinutes(30));
                rig.Transport.Fail = true;
                rig.Transport.FailMessage = "The remote server returned an error: (404) Not Found for " + CrHook;
                Func<int> failures = () => logged.Count(l => l.Contains("Clan report to Discord failed"));
                rig.Advance(TimeSpan.FromHours(1)); rig.Pump();
                Check(failures() == 1 && logged.Any(l => l.Contains("Trying again in 15 minutes")), "The first post fails and is tried again in 15 minutes");
                rig.Advance(TimeSpan.FromMinutes(10)); rig.Pump();
                Check(failures() == 1, "...not sooner");
                for (int i = 0; i < 3; i++) { rig.Advance(TimeSpan.FromMinutes(15)); rig.Pump(); }
                Check(failures() == 4 && logged.Any(l => l.Contains("No more tries today")), "Four tries, then no more that day (" + failures() + ")");
                rig.Advance(TimeSpan.FromMinutes(30)); rig.Pump();
                Check(failures() == 4, "...really none");
                Check(!logged.Any(l => l.Contains("SECRETclanTOKEN") || l.Contains("123456789012345678")) && !host.GetClan().ReportStatus.Contains("SECRET"), "The webhook (a secret) is never logged or shown");
                Check(host.GetClan().ReportStatus.Contains("the last post failed"), "The Clan tab says the last post failed: " + host.GetClan().ReportStatus);
                Check(!Json.Serialize(host.GetClan()).Contains("SECRETclan") && !Json.Serialize(host.GetClan()).Contains("webhooks"), "The clan report the phone can read never carries the webhook");
                rig.Transport.Fail = false;
                host.Knowledge.Clan = CrSnapshot(EnStart.AddDays(1).AddMinutes(30));
                rig.Advance(TimeSpan.FromHours(23)); rig.Pump();
                Check(reports(rig).Count == 1 && !host.GetClan().ReportStatus.Contains("failed"), "The next day it posts again, and the failure note is gone");
            }
            finally { Log.Written -= sink; }
        }

        // ---- review 0.3.11: the app starts long after the report time with yesterday's scan: it scans first, it does not post the old scan at once
        using (var rig = new EnRig(daily))
        {
            EnTask clan = rig.Add(TaskIds.Clan, ctx => { ctx.Knowledge.Clan = CrSnapshot(ctx.Clock.UtcNow); return TaskOutcome.Done("Scanned", ctx.Clock.UtcNow.AddHours(48)); });
            rig.Advance(TimeSpan.FromHours(6));   // 18:00, five hours after the report time
            EngineHost host = rig.Create();
            host.ReportZone = TimeZoneInfo.Utc;
            host.Knowledge.Clan = CrSnapshot(EnStart.AddHours(-20));
            rig.Pump();
            Check(reports(rig).Count == 0 && clan.Runs.Count == 0, "18:00, engine not started yet: the old scan is not posted, a scan is asked for");
            EnExec(rig, RemoteCommands.Start);
            rig.Pump(); rig.Pump();
            string content = reports(rig).Count == 1 ? (string)Json.Deserialize<Dictionary<string, object>>(reports(rig)[0].Body)["content"] : "";
            Check(clan.Runs.Count == 1 && reports(rig).Count == 1 && content.Contains("scanned 18:00") && !content.Contains("could not scan"), "Once started, the clan is scanned and the fresh scan is posted (" + clan.Runs.Count + " scans, " + reports(rig).Count + " posts)");
        }

        // ---- review 0.3.11: a report of several messages that fails part of the way: the next try sends only the rest
        using (var rig = new EnRig(daily))
        {
            EngineHost host = rig.Create();
            host.ReportZone = TimeZoneInfo.Utc;
            var big = new ClanSnapshot { ScannedUtc = EnStart.AddMinutes(30), ClanName = "Big [BIG]" };
            for (int i = 0; i < 40; i++) big.Members.Add(new ClanMember { Name = "Member" + i.ToString("00") + "LongName", Role = "R3", Power = 1e9 + i * 1e7, LastActiveText = (i % 20) + "h ago", LastSeenUtc = EnStart.AddHours(-(i % 20)) });
            host.Knowledge.Clan = big;
            int expected = ClanDiscordReport.Messages(host.GetClan(), EnStart.AddHours(1), TimeZoneInfo.Utc).Count;
            rig.Transport.FailWhen = (url, before) => url == CrHook && before == 1 && rig.Transport.FailMessage != "done";
            rig.Advance(TimeSpan.FromHours(1)); rig.Pump();
            Check(expected >= 2 && reports(rig).Count == 1, "40 members make " + expected + " messages; the first went out, the second failed (" + reports(rig).Count + ")");
            rig.Transport.FailMessage = "done";
            rig.Advance(TimeSpan.FromMinutes(15)); rig.Pump();
            var bodies = reports(rig).Select(p => (string)Json.Deserialize<Dictionary<string, object>>(p.Body)["content"]).ToList();
            Check(reports(rig).Count == expected && bodies.Count(b => b.Contains("clan activity")) == 1 && bodies.SelectMany(CrTable).Count(l => l.Contains("LongName")) == 40,
                "15 minutes later only the rest went out: " + reports(rig).Count + " messages in all, the title once, every member once");
            rig.Advance(TimeSpan.FromHours(1)); rig.Pump();
            Check(reports(rig).Count == expected, "...and the day is done");
        }

        // ---- review 0.3.11: "Post to Discord" while the daily report waits for its next try leaves that try alone
        using (var rig = new EnRig(daily))
        {
            EngineHost host = rig.Create();
            host.ReportZone = TimeZoneInfo.Utc;
            host.Knowledge.Clan = CrSnapshot(EnStart.AddMinutes(30));
            rig.Transport.Fail = true;
            rig.Advance(TimeSpan.FromHours(1)); rig.Pump();
            rig.Transport.Fail = false;
            rig.Advance(TimeSpan.FromMinutes(5));
            Check(host.PostClanReport().Ok && reports(rig).Count == 1, "13:05: the daily post failed at 13:00; Post to Discord works");
            rig.Pump();
            Check(reports(rig).Count == 1 && host.GetClan().ReportStatus.Contains("the last post failed"), "13:05: the daily report still waits for its try at 13:15, and its failure still shows");
            rig.Advance(TimeSpan.FromMinutes(10)); rig.Pump();
            Check(reports(rig).Count == 2 && !host.GetClan().ReportStatus.Contains("failed"), "13:15: the daily report goes out");
        }

        // ---- "Post to Discord": refused without a webhook, with another link, without a scan; at most once a minute; not the daily report
        using (var rig = new EnRig(s => { s.Automation.Clan.Enabled = true; s.Automation.Clan.ReportHour = 13; }))
        {
            EngineHost host = rig.Create();
            host.ReportZone = TimeZoneInfo.Utc;
            CommandResult r = host.PostClanReport();
            Check(!r.Ok && r.Message.Contains("Dashboard's Clan card") && !host.GetClan().ReportReady, "No webhook: refused, pointing to the Dashboard's Clan card (" + r.Message + ")");
            Settings s = host.GetSettings(); s.Automation.Clan.ReportWebhook = "https://example.com/hook/123"; host.SaveSettings(s);
            r = host.PostClanReport();
            Check(!r.Ok && r.Message.Contains("not a Discord webhook"), "Another link: refused (" + r.Message + ")");
            s = host.GetSettings(); s.Automation.Clan.ReportWebhook = CrHook; host.SaveSettings(s);
            r = host.PostClanReport();
            Check(!r.Ok && r.Message.Contains("not been scanned"), "No scan yet: refused (" + r.Message + ")");
            host.Knowledge.Clan = CrSnapshot(EnStart);
            r = host.PostClanReport();
            Check(r.Ok && reports(rig).Count == 1 && host.GetClan().ReportReady, "With a scan: posted at once (" + r.Message + ")");
            r = host.PostClanReport();
            Check(!r.Ok && reports(rig).Count == 1 && r.Message.Contains("less than a minute"), "Again at once: refused");
            rig.Advance(TimeSpan.FromMinutes(1));
            Check(host.PostClanReport().Ok && reports(rig).Count == 2, "A minute later: posted");
            Check(host.GetClan().ReportStatus == "Last posted today 12:01.", "With the daily report off, the Clan tab says only when it last posted: " + host.GetClan().ReportStatus);
            rig.Advance(TimeSpan.FromHours(2)); rig.Pump();
            Check(reports(rig).Count == 2, "The daily report is off: nothing at 14:01");
        }
    }
}
