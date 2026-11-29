using System;
using System.Collections.Generic;
using AnvilAide.Core;

namespace AnvilAide.Remote
{
    /// <summary>Epoch-millisecond helpers: every timestamp on the phone API is UTC milliseconds since 1970 (JSON-friendly, easy countdowns).</summary>
    public static class Epoch
    {
        static readonly DateTime Origin = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public static long Ms(DateTime utc) { return (long)(utc.ToUniversalTime() - Origin).TotalMilliseconds; }
        public static long? Ms(DateTime? utc) { return utc.HasValue ? Ms(utc.Value) : (long?)null; }
        public static DateTime ToUtc(long ms) { return Origin.AddMilliseconds(ms); }
    }

    /// <summary>The command names accepted by <see cref="IRemoteHost.Execute"/>.</summary>
    public static class RemoteCommands
    {
        public const string Start = "start", Stop = "stop", RunNow = "runNow", Pause = "pause", Resume = "resume",
            OpenInstance = "openInstance", CloseInstance = "closeInstance", SetTaskEnabled = "setTaskEnabled",
            SetResearchMode = "setResearchMode", ScanPvp = "scanPvp";

        public static readonly string[] All =
        {
            Start, Stop, RunNow, Pause, Resume, OpenInstance, CloseInstance, SetTaskEnabled, SetResearchMode, ScanPvp
        };

        /// <summary>Research modes (DESIGN section 1): drive one node, level sweep, or first available.</summary>
        public const string ModeFocus = "focus", ModeSweep = "sweep", ModeFirst = "first";
        public static readonly string[] Modes = { ModeFocus, ModeSweep, ModeFirst };
        public const int MaxPauseMinutes = 720;
    }

    public sealed class CommandResult
    {
        public bool Ok { get; set; }
        public string Message { get; set; }
        public static CommandResult Success(string message = null) { return new CommandResult { Ok = true, Message = message }; }
        public static CommandResult Fail(string message) { return new CommandResult { Ok = false, Message = message }; }
    }

    /// <summary>One scheduled task (eggs, research, dungeons, PvP...) with its deadline and last result.</summary>
    public sealed class RemoteTask
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public bool Enabled { get; set; }
        public bool Running { get; set; }
        public long? NextDueMs { get; set; }
        public long? LastRunMs { get; set; }
        public string LastResult { get; set; }
        public bool? LastOk { get; set; }
        public string Detail { get; set; }
    }

    public sealed class RemoteTree
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Mode { get; set; }
        public string FocusNode { get; set; }
        public List<string> Nodes { get; set; } = new List<string>();
        public string Progress { get; set; }
    }

    public sealed class RemoteResearch
    {
        /// <summary>The tree being researched now (null when none).</summary>
        public string Tree { get; set; }
        public string Mode { get; set; }
        public string Target { get; set; }
        public string Summary { get; set; }
        public List<RemoteTree> Trees { get; set; } = new List<RemoteTree>();
    }

    public sealed class RemoteStatus
    {
        public string Version { get; set; }
        public long ServerNowMs { get; set; }
        /// <summary>idle, working, paused, stopped, attention, error.</summary>
        public string State { get; set; }
        public string StateText { get; set; }
        public bool Running { get; set; }
        public string Activity { get; set; }
        public string Attention { get; set; }
        public bool? InstanceOpen { get; set; }
        public string InstanceName { get; set; }
        public long? PausedUntilMs { get; set; }
        public long? NextRoundMs { get; set; }
        public long? FrameMs { get; set; }
        public List<RemoteTask> Tasks { get; set; } = new List<RemoteTask>();
        public RemoteResearch Research { get; set; } = new RemoteResearch();
    }

    public sealed class StatLine
    {
        public string Name { get; set; }
        public double Value { get; set; }
    }

    /// <summary>A StatCard flattened for the phone (no dictionaries, no DateTime).</summary>
    public sealed class CardSummary
    {
        public string Name { get; set; }
        public double Power { get; set; }
        public int ForgeLevel { get; set; }
        public double TotalDamage { get; set; }
        public double TotalHealth { get; set; }
        public int Skills { get; set; }
        public int Pets { get; set; }
        public bool Mount { get; set; }
        public string Weapon { get; set; }
        public string Fairy { get; set; }
        public long? CapturedMs { get; set; }
        public string Source { get; set; }
        public bool Complete { get; set; }
        public List<StatLine> Stats { get; set; } = new List<StatLine>();

        public static CardSummary From(StatCard card)
        {
            if (card == null) return null;
            var c = new CardSummary
            {
                Name = card.Name, Power = card.Power, ForgeLevel = card.ForgeLevel, TotalDamage = card.TotalDamage,
                TotalHealth = card.TotalHealth, Skills = card.Skills, Pets = card.Pets, Mount = card.Mount,
                Weapon = card.Weapon.ToString(), Source = card.Source, Complete = card.Complete,
                CapturedMs = card.CapturedUtc == default(DateTime) ? (long?)null : Epoch.Ms(card.CapturedUtc),
                Fairy = card.Fairy == null ? null : (card.Fairy.Name + (card.Fairy.Level > 0 ? " Lv. " + card.Fairy.Level : ""))
            };
            if (card.Stats != null) foreach (var kv in card.Stats) c.Stats.Add(new StatLine { Name = kv.Key, Value = kv.Value });
            return c;
        }
    }

    public sealed class PvpRow
    {
        public string Name { get; set; }
        public double Power { get; set; }
        /// <summary>Estimated win probability 0..1 (the simulator's estimate, not a promise).</summary>
        public double WinProbability { get; set; }
        public double? WinLow { get; set; }
        public double? WinHigh { get; set; }
        public int Stars { get; set; }
        /// <summary>Expected stars = P(win) x stars.</summary>
        public double ExpectedStars { get; set; }
        public bool Recommended { get; set; }
    }

    public sealed class PvpReport
    {
        public bool HasScan { get; set; }
        public bool Scanning { get; set; }
        public long? ScannedMs { get; set; }
        public CardSummary Own { get; set; }
        public List<PvpRow> Opponents { get; set; } = new List<PvpRow>();
        public string Recommendation { get; set; }
        public string Note { get; set; }
    }

    public sealed class GearChange
    {
        public string Stat { get; set; }
        public double Old { get; set; }
        public double New { get; set; }
    }

    /// <summary>The last forged item compared with the equipped one (estimates; see DESIGN section 9a).</summary>
    public sealed class GearReport
    {
        public bool HasItem { get; set; }
        public long? CapturedMs { get; set; }
        public string ItemName { get; set; }
        public string Age { get; set; }
        public int Level { get; set; }
        public string PrimaryText { get; set; }
        public double? DpsChangePercent { get; set; }
        public double? SurvivabilityChangePercent { get; set; }
        public double? WinChangePercent { get; set; }
        /// <summary>equip, keep, mixed or unknown.</summary>
        public string Verdict { get; set; }
        public bool Estimate { get; set; } = true;
        public List<GearChange> Changes { get; set; } = new List<GearChange>();
        public string Note { get; set; }
    }

    public sealed class StatRangeRow
    {
        public string Stat { get; set; }
        public double Min { get; set; }
        public double Max { get; set; }
        public string Unit { get; set; }
        public bool Confirmed { get; set; }
        public string Note { get; set; }
    }

    public sealed class StatRangeTable
    {
        public string GameDataVersion { get; set; }
        public string Source { get; set; }
        public List<StatRangeRow> Rows { get; set; } = new List<StatRangeRow>();
    }

    public sealed class ClanMemberRow
    {
        public string Name { get; set; }
        public string Role { get; set; }
        public double Power { get; set; }
        public long? LastActiveMs { get; set; }
        public string LastActiveText { get; set; }
        public double? InactiveDays { get; set; }
        public bool Inactive { get; set; }
    }

    public sealed class ClanReport
    {
        public bool Available { get; set; }
        public string ClanName { get; set; }
        public long? ScannedMs { get; set; }
        public double InactiveThresholdDays { get; set; } = 3;
        public List<ClanMemberRow> Members { get; set; } = new List<ClanMemberRow>();
        public string Note { get; set; }
        /// <summary>The daily Discord report (0.3.11): when it is posted and how the last post went; null when it is off. Never holds the webhook.</summary>
        public string ReportStatus { get; set; }
        /// <summary>A clan report webhook is set, so "Post to Discord" can be used.</summary>
        public bool ReportReady { get; set; }
    }

    public sealed class LogLine
    {
        public long Id { get; set; }
        public long TimeMs { get; set; }
        public string Level { get; set; }
        public string Message { get; set; }
        /// <summary>What the line is about (<see cref="AnvilAide.Tasks.LogTopics"/>): a task id, "rounds", "watch", "app" or "other". Null from an engine before 0.5.7.</summary>
        public string Topic { get; set; }
    }

    public sealed class LogPage
    {
        public long LastId { get; set; }
        public List<LogLine> Entries { get; set; } = new List<LogLine>();
    }

    /// <summary>
    /// What the phone layer needs from the app. Implemented by the app shell over the engine's immutable status
    /// snapshot and command queue; <see cref="FakeRemoteHost"/> is the test/demo implementation. Called from many
    /// threads at once: implementations must be thread-safe and must not block for long. Nothing here may reach the
    /// device directly: <see cref="ManualTap"/> must go through SafeInput's forbidden-zone checks.
    /// </summary>
    public interface IRemoteHost
    {
        RemoteStatus GetStatus();
        /// <summary>
        /// Runs one of <see cref="RemoteCommands"/>. Arguments are already validated by the API (see RemoteApi). runNow, scanPvp, start
        /// and openInstance must respect the "I'm playing" pause, and closeInstance may only ever touch the instance chosen in settings.
        /// </summary>
        CommandResult Execute(string command, Dictionary<string, object> args);
        /// <summary>The newest captured frame (1080x1920 PNG), or null when there is none yet.</summary>
        byte[] GetLatestFramePng();
        /// <summary>
        /// A tap at 1080x1920 reference coordinates. The host MUST route it through Game.SafeInput (forbidden zones: Skip, pets
        /// Slot +1, Shop, research Cancel, gem buttons, unknown screens), serialised with the engine's own SafeInput use so a
        /// manual tap can never land between an automated verify and its tap, and must return Fail(reason) when SafeInput refuses.
        /// The API already refuses taps while "I'm playing" is active; the host must also refuse them while the engine is mid-task.
        /// </summary>
        CommandResult ManualTap(int x, int y);
        PvpReport GetPvp();
        GearReport GetGearCompare();
        StatRangeTable GetStatRanges();
        ClanReport GetClan();
        LogPage GetLog(long sinceId);
    }
}
