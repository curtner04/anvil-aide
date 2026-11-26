using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using AnvilAide.Core;

namespace AnvilAide.Remote
{
    /// <summary>
    /// An in-memory <see cref="IRemoteHost"/> with believable data. Used by the tests and as the phone-app demo mode
    /// (no BlueStacks needed). Commands change its state the way the real engine would, so the web app can be exercised end to end.
    /// </summary>
    public sealed class FakeRemoteHost : IRemoteHost
    {
        readonly object gate = new object();
        readonly IClock clock;
        readonly List<RemoteTask> tasks;
        readonly List<RemoteTree> trees;
        readonly List<LogLine> log = new List<LogLine>();
        readonly List<string> commands = new List<string>();
        readonly List<int[]> taps = new List<int[]>();
        byte[] frame;
        bool running = true, instanceOpen = true, scanning;
        DateTime? pausedUntil;
        long nextLogId = 1;
        string activeTree = "forge";
        DateTime pvpScanned, nextRound;

        /// <summary>When true every call throws (tests that a failing host never takes the server down).</summary>
        public bool ThrowOnCalls;
        /// <summary>When false there is no frame yet (GetLatestFramePng returns null).</summary>
        public bool HasFrame = true;

        public FakeRemoteHost(IClock clock = null)
        {
            this.clock = clock ?? SystemClock.Instance;
            DateTime now = this.clock.UtcNow;
            pvpScanned = now.AddMinutes(-42);
            nextRound = now.AddMinutes(25);
            tasks = new List<RemoteTask>
            {
                new RemoteTask { Id = "eggs", Name = "Pet eggs", Enabled = true, NextDueMs = Epoch.Ms(now.AddMinutes(73)), LastRunMs = Epoch.Ms(now.AddMinutes(-20)), LastResult = "Left egg hatching, right egg started", LastOk = true },
                new RemoteTask { Id = "research", Name = "Tech research", Enabled = true, NextDueMs = Epoch.Ms(now.AddHours(5).AddMinutes(12)), LastRunMs = Epoch.Ms(now.AddMinutes(-20)), LastResult = "Started Forge: Hammer Power 3/5", LastOk = true },
                new RemoteTask { Id = "rewards", Name = "Offline rewards", Enabled = true, NextDueMs = Epoch.Ms(now.AddHours(2)), LastRunMs = Epoch.Ms(now.AddMinutes(-21)), LastResult = "Collected 8h 40m", LastOk = true },
                new RemoteTask { Id = "pets", Name = "Pets", Enabled = true, NextDueMs = Epoch.Ms(now.AddHours(9)), LastRunMs = Epoch.Ms(now.AddHours(-3)), LastResult = "Read 24 pets; the best three are worn", LastOk = true },
                new RemoteTask { Id = "mounts", Name = "Mounts", Enabled = true, NextDueMs = Epoch.Ms(now.AddHours(20)), LastRunMs = Epoch.Ms(now.AddHours(-4)), LastResult = "Read 128 mounts; the best one is worn", LastOk = true },
                new RemoteTask { Id = "dungeons", Name = "Dungeons", Enabled = false, NextDueMs = null, LastResult = "Off", LastOk = null },
                new RemoteTask { Id = "forgeUpgrade", Name = "Forge upgrade", Enabled = false, NextDueMs = null, LastResult = "Off", LastOk = null },
                new RemoteTask { Id = "ownCard", Name = "My stats", Enabled = true, NextDueMs = Epoch.Ms(now.AddHours(4)), LastRunMs = Epoch.Ms(now.AddHours(-2)), LastResult = "Read my stats: power 339m", LastOk = true },
                new RemoteTask { Id = "forge", Name = "Auto forge gear", Enabled = false, NextDueMs = null, LastResult = "Off", LastOk = null },
                new RemoteTask { Id = "pvp", Name = "PvP", Enabled = true, NextDueMs = Epoch.Ms(now.AddMinutes(25)), LastRunMs = Epoch.Ms(pvpScanned), LastResult = "Scanned 5 opponents", LastOk = true },
                new RemoteTask { Id = "clan", Name = "Clan scan", Enabled = true, NextDueMs = Epoch.Ms(now.AddHours(6)), LastRunMs = Epoch.Ms(now.AddHours(-3)), LastResult = "Read 28 members", LastOk = true },
                new RemoteTask { Id = "clanWar", Name = "Clan war", Enabled = true, NextDueMs = Epoch.Ms(now.AddHours(2).AddMinutes(25)), LastRunMs = Epoch.Ms(now.AddMinutes(-35)), LastResult = "War day 2: 539,175 vs 0", LastOk = true }
            };
            trees = new List<RemoteTree>
            {
                new RemoteTree { Id = "forge", Name = "Forge", Mode = RemoteCommands.ModeSweep, Nodes = new List<string> { "Forge Timer", "Hammer Power", "Auto Forge Speed", "Item Quality" }, Progress = "11 of 20 levels" },
                new RemoteTree { Id = "power", Name = "Power", Mode = RemoteCommands.ModeFocus, FocusNode = "Critical Damage", Nodes = new List<string> { "Damage", "Health", "Critical Damage", "Double Chance" }, Progress = "7 of 20 levels" },
                new RemoteTree { Id = "belt", Name = "Belt", Mode = RemoteCommands.ModeFirst, Nodes = new List<string> { "Belt Level Up I", "Belt Level Up II", "Belt Level Up III" }, Progress = "4 of 15 levels" }
            };
            AddLog("Info", "Phone demo started");
            AddLog("Info", "Round finished: eggs ok, research started");
        }

        /// <summary>Every command received, as "name key=value ...".</summary>
        public List<string> Commands { get { lock (gate) { return commands.ToList(); } } }
        public List<int[]> Taps { get { lock (gate) { return taps.ToList(); } } }

        void MaybeThrow() { if (ThrowOnCalls) throw new InvalidOperationException("fake host failure"); }

        void AddLog(string level, string message)
        {
            log.Add(new LogLine { Id = nextLogId++, TimeMs = Epoch.Ms(clock.UtcNow), Level = level, Message = message });
            if (log.Count > 500) log.RemoveAt(0);
        }

        public RemoteStatus GetStatus()
        {
            MaybeThrow();
            lock (gate)
            {
                DateTime now = clock.UtcNow;
                bool paused = pausedUntil.HasValue && pausedUntil.Value > now;
                var s = new RemoteStatus
                {
                    Version = "0.1.0", ServerNowMs = Epoch.Ms(now), Running = running, InstanceOpen = instanceOpen, InstanceName = "Pie64_2",
                    PausedUntilMs = paused ? Epoch.Ms(pausedUntil) : null, NextRoundMs = Epoch.Ms(nextRound),
                    FrameMs = HasFrame ? Epoch.Ms(now.AddSeconds(-4)) : (long?)null,
                    Activity = scanning ? "Scanning PvP opponents" : (running && !paused ? "Waiting for the next timer" : null)
                };
                s.State = !running ? "stopped" : paused ? "paused" : scanning ? "working" : "idle";
                s.StateText = !running ? "Stopped" : paused ? "Paused: you are playing" : scanning ? "Working" : "Idle until the next timer";
                s.Tasks = tasks.Select(t => new RemoteTask
                {
                    Id = t.Id, Name = t.Name, Enabled = t.Enabled, Running = false, NextDueMs = t.Enabled ? t.NextDueMs : null,
                    LastRunMs = t.LastRunMs, LastResult = t.LastResult, LastOk = t.LastOk, Detail = t.Detail
                }).ToList();
                RemoteTree active = trees.First(t => t.Id == activeTree);
                s.Research = new RemoteResearch
                {
                    Tree = active.Id, Mode = active.Mode, Target = active.FocusNode, Summary = active.Name + " tree, " + ModeName(active.Mode) + (active.FocusNode == null ? "" : ": " + active.FocusNode),
                    Trees = trees.Select(t => new RemoteTree { Id = t.Id, Name = t.Name, Mode = t.Mode, FocusNode = t.FocusNode, Nodes = t.Nodes.ToList(), Progress = t.Progress }).ToList()
                };
                return s;
            }
        }

        static string ModeName(string mode)
        {
            return mode == RemoteCommands.ModeFocus ? "focus node" : mode == RemoteCommands.ModeSweep ? "level sweep" : "first available";
        }

        public CommandResult Execute(string command, Dictionary<string, object> args)
        {
            MaybeThrow();
            lock (gate)
            {
                commands.Add(command + (args == null || args.Count == 0 ? "" : " " + string.Join(" ", args.Select(kv => kv.Key + "=" + kv.Value))));
                AddLog("Info", "Phone: " + command);
                switch (command)
                {
                    case RemoteCommands.Start: running = true; return CommandResult.Success("Started");
                    case RemoteCommands.Stop: running = false; return CommandResult.Success("Stopped");
                    case RemoteCommands.Resume: pausedUntil = null; return CommandResult.Success("Resumed");
                    case RemoteCommands.Pause:
                        pausedUntil = clock.UtcNow.AddMinutes(Convert.ToInt32(args["minutes"]));
                        return CommandResult.Success("Paused for " + args["minutes"] + " minutes");
                    case RemoteCommands.OpenInstance: instanceOpen = true; return CommandResult.Success("Opening the instance");
                    case RemoteCommands.CloseInstance: instanceOpen = false; return CommandResult.Success("Closing the instance");
                    case RemoteCommands.RunNow:
                        {
                            RemoteTask t = tasks.FirstOrDefault(x => x.Id == (string)args["task"]);
                            if (t == null) return CommandResult.Fail("Unknown task");
                            t.LastRunMs = Epoch.Ms(clock.UtcNow); t.LastResult = "Run now (demo)"; t.LastOk = true;
                            return CommandResult.Success("Queued " + t.Name);
                        }
                    case RemoteCommands.SetTaskEnabled:
                        {
                            RemoteTask t = tasks.FirstOrDefault(x => x.Id == (string)args["task"]);
                            if (t == null) return CommandResult.Fail("Unknown task");
                            t.Enabled = (bool)args["enabled"];
                            if (t.Enabled && t.NextDueMs == null) t.NextDueMs = Epoch.Ms(clock.UtcNow.AddMinutes(10));
                            return CommandResult.Success(t.Name + (t.Enabled ? " on" : " off"));
                        }
                    case RemoteCommands.SetResearchMode:
                        {
                            RemoteTree t = trees.FirstOrDefault(x => x.Id == (string)args["tree"]);
                            if (t == null) return CommandResult.Fail("Unknown tree");
                            string node = args.ContainsKey("focusNode") ? args["focusNode"] as string : null;
                            if (node != null && !t.Nodes.Contains(node)) return CommandResult.Fail("Unknown node");
                            t.Mode = (string)args["mode"]; t.FocusNode = t.Mode == RemoteCommands.ModeFocus ? node : null;
                            activeTree = t.Id;
                            return CommandResult.Success("Research set");
                        }
                    case RemoteCommands.ScanPvp:
                        scanning = true; pvpScanned = clock.UtcNow;
                        return CommandResult.Success("Scan queued");
                    default:
                        return CommandResult.Fail("Unknown command");
                }
            }
        }

        public byte[] GetLatestFramePng()
        {
            MaybeThrow();
            if (!HasFrame) return null;
            lock (gate)
            {
                if (frame == null) frame = MakeFrame();
                return frame;
            }
        }

        /// <summary>A synthetic 1080x1920 "game" frame (a Shop button in the bottom-left that taps must never reach).</summary>
        static byte[] MakeFrame()
        {
            using (var bmp = new Bitmap(1080, 1920, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            {
                using (var brush = new LinearGradientBrush(new Rectangle(0, 0, 1080, 1920), Color.FromArgb(40, 52, 80), Color.FromArgb(20, 20, 30), 90f)) g.FillRectangle(brush, 0, 0, 1080, 1920);
                using (var font = new Font("Segoe UI", 54, FontStyle.Bold))
                using (var white = new SolidBrush(Color.White))
                {
                    g.DrawString("Anvil Aide demo frame", font, white, 120, 300);
                    g.FillRectangle(new SolidBrush(Color.FromArgb(200, 120, 40)), 340, 800, 400, 160);
                    g.DrawString("Forge", font, white, 400, 830);
                    g.FillRectangle(new SolidBrush(Color.FromArgb(150, 40, 160)), 0, 1720, 200, 200);
                    g.DrawString("Shop", font, white, 10, 1780);
                }
                using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }
            }
        }

        public CommandResult ManualTap(int x, int y)
        {
            MaybeThrow();
            lock (gate)
            {
                if (x < 200 && y >= 1720) return CommandResult.Fail("Refused: that spot is the Shop. Anvil Aide never taps there.");
                taps.Add(new[] { x, y });
                AddLog("Info", "Phone tap at " + x + "," + y);
                return CommandResult.Success("Tapped " + x + "," + y);
            }
        }

        public PvpReport GetPvp()
        {
            MaybeThrow();
            lock (gate)
            {
                if (scanning) scanning = false;   // the demo "scan" finishes on the next read
                var own = new StatCard
                {
                    Name = "Owner", Power = 339e6, ForgeLevel = 28, TotalDamage = 4.1e6, TotalHealth = 38e6, Skills = 3, Pets = 2, Mount = true, Weapon = WeaponKind.Ranged,
                    CapturedUtc = clock.UtcNow.AddHours(-2), Source = "own", Complete = true,
                    Fairy = new FairyEffect { Name = "Tira", Level = 9 },
                    Stats = { { "Critical Chance", 42 }, { "Critical Damage", 278 }, { "Double Chance", 31 }, { "Attack Speed", 64 }, { "Health Regen", 12 }, { "Lifesteal", 9 } }
                };
                var report = new PvpReport { HasScan = true, ScannedMs = Epoch.Ms(pvpScanned), Own = CardSummary.From(own), Note = "Estimates from a simulation; skills are not simulated." };
                var rows = new[]
                {
                    new PvpRow { Name = "Valkyrie", Power = 301e6, WinProbability = 0.78, WinLow = 0.66, WinHigh = 0.88, Stars = 2 },
                    new PvpRow { Name = "Ironjaw", Power = 352e6, WinProbability = 0.41, WinLow = 0.30, WinHigh = 0.55, Stars = 3 },
                    new PvpRow { Name = "Mira", Power = 280e6, WinProbability = 0.93, WinLow = 0.85, WinHigh = 0.98, Stars = 1 },
                    new PvpRow { Name = "Titan_X", Power = 410e6, WinProbability = 0.12, WinLow = 0.05, WinHigh = 0.24, Stars = 3 },
                    new PvpRow { Name = "Pixel", Power = 330e6, WinProbability = 0.57, WinLow = 0.44, WinHigh = 0.70, Stars = 2 }
                };
                foreach (var r in rows) r.ExpectedStars = Math.Round(r.WinProbability * r.Stars, 2);
                PvpRow best = rows.OrderByDescending(r => r.ExpectedStars).First();
                best.Recommended = true;
                report.Opponents = rows.ToList();
                report.Recommendation = best.Name;
                return report;
            }
        }

        public GearReport GetGearCompare()
        {
            MaybeThrow();
            return new GearReport
            {
                HasItem = true, CapturedMs = Epoch.Ms(clock.UtcNow.AddMinutes(-9)), ItemName = "Plasma Blade", Age = "Multiverse", Level = 61,
                PrimaryText = "1.22m Damage (ranged)", DpsChangePercent = 4.6, SurvivabilityChangePercent = -1.8, WinChangePercent = 1.2, Verdict = "mixed",
                Changes = new List<GearChange>
                {
                    new GearChange { Stat = "Critical Damage", Old = 38, New = 52 },
                    new GearChange { Stat = "Attack Speed", Old = 22, New = 9 },
                    new GearChange { Stat = "Health Regen", Old = 0, New = 6 }
                },
                Note = "Based on the current card; the game's own arrow shows better."
            };
        }

        public StatRangeTable GetStatRanges()
        {
            MaybeThrow();
            return new StatRangeTable
            {
                GameDataVersion = "2026_10_27_09_45", Source = "1vcian/fm parsed configs (game data)",
                Rows = new List<StatRangeRow>
                {
                    new StatRangeRow { Stat = "Critical Chance", Min = 1, Max = 12, Unit = "%", Confirmed = true },
                    new StatRangeRow { Stat = "Critical Damage", Min = 1, Max = 80, Unit = "%", Confirmed = true },
                    new StatRangeRow { Stat = "Double Chance", Min = 1, Max = 20, Unit = "%", Confirmed = true },
                    new StatRangeRow { Stat = "Attack Speed", Min = 1, Max = 40, Unit = "%", Confirmed = true },
                    new StatRangeRow { Stat = "Block Chance", Min = 1, Max = 5, Unit = "%", Confirmed = false, Note = "Not confirmed in-game yet" }
                }
            };
        }

        public ClanReport GetClan()
        {
            MaybeThrow();
            DateTime now = clock.UtcNow;
            Func<string, string, double, double?, ClanMemberRow> member = (name, role, power, hours) => new ClanMemberRow
            {
                Name = name, Role = role, Power = power,
                LastActiveMs = hours.HasValue ? Epoch.Ms(now.AddHours(-hours.Value)) : (long?)null,
                LastActiveText = hours == null ? "unknown" : hours < 0.25 ? "Online" : hours < 24 ? Math.Round(hours.Value) + "h ago" : Math.Round(hours.Value / 24) + "d ago",
                InactiveDays = hours.HasValue ? Math.Round(hours.Value / 24, 2) : (double?)null,
                Inactive = hours.HasValue && hours.Value / 24 >= 3
            };
            return new ClanReport
            {
                Available = true, ClanName = "Anvil Crew", ScannedMs = Epoch.Ms(now.AddHours(-3)), InactiveThresholdDays = 3,
                Members = new List<ClanMemberRow>
                {
                    member("Owner", "Leader", 339e6, 0.05), member("Valk", "Commander", 301e6, 2), member("Mira", "Member", 280e6, 30),
                    member("Sleepy", "Member", 150e6, 24 * 5), member("Ghost", "Member", 90e6, 24 * 9), member("<b>Tag</b> Bob", "Member", 120e6, 6)
                }
            };
        }

        public LogPage GetLog(long sinceId)
        {
            MaybeThrow();
            lock (gate)
            {
                var page = new LogPage { LastId = nextLogId - 1 };
                page.Entries = log.Where(l => l.Id > sinceId).ToList();
                return page;
            }
        }
    }
}
