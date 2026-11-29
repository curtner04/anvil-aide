using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using AnvilAide.Tree;
using AnvilAide.Vision;

namespace AnvilAide.App
{
    /// <summary>
    /// The window's host for <c>--demo</c>: believable data, settings kept in memory, no BlueStacks, no adb, no input of any kind.
    /// The phone-facing half is a <see cref="FakeRemoteHost"/>; the rest (knowledge, settings, instances, connection check) is made up
    /// here. Used for development, screenshots and the UI self-test, always with <c>Paths.UseRoot</c> pointing at a scratch folder.
    /// </summary>
    public sealed class DemoDesktopHost : IDesktopHost
    {
        readonly FakeRemoteHost fake;
        readonly object gate = new object();
        Settings settings;
        DateTime busyUntil = DateTime.MinValue;
        string busyTask;
        string attention;

        public DemoDesktopHost(bool firstRun = false, string attention = null)
        {
            fake = new FakeRemoteHost();
            this.attention = attention;
            settings = new Settings { InstanceId = firstRun ? "" : "Pie64_2" };
            settings.Automation.Clan.Enabled = true;
            settings.Automation.ClanWar.Enabled = true;
            settings.Automation.Research.Goals = new List<ResearchGoal>
            {
                new ResearchGoal { Tree = TreeIds.Power, Mode = ResearchModes.Focus, FocusNode = "power:1:1" },
                new ResearchGoal { Tree = TreeIds.Forge, Mode = ResearchModes.Sweep },
                new ResearchGoal { Tree = TreeIds.Spt, Mode = ResearchModes.First }
            };
            settings.Normalize();

            Knowledge = BuildKnowledge();

            // Phone access: off by default, on a port that cannot collide with a real Anvil Aide running beside the demo.
            // Loopback only: the demo never listens on the LAN (and so never triggers a firewall prompt).
            var options = new RemoteOptions { Enabled = false, Port = 8799, BindAddress = "127.0.0.1" };
            options.Save();
            Remote = new RemoteService(this, options);
            if (Remote.Tokens.List().Count == 0)
            {
                DeviceInfo info;
                Remote.Tokens.Issue("The owner's iPhone", "192.168.1.40", out info);
            }
        }

        public event Action Changed;
        void RaiseChanged() { var h = Changed; if (h != null) h(); }

        public Knowledge Knowledge { get; private set; }
        public RemoteService Remote { get; private set; }
        public bool IsBusy { get { lock (gate) return DateTime.UtcNow < busyUntil; } }
        /// <summary>Text for the red banner (settable by the demo switches).</summary>
        public string Attention { get { return attention; } set { attention = value; RaiseChanged(); } }

        void BusyFor(string task, double seconds)
        {
            lock (gate) { busyUntil = DateTime.UtcNow.AddSeconds(seconds); busyTask = task; }
        }

        // ------------------------------------------------------------------ IDesktopHost

        public Settings GetSettings()
        {
            lock (gate) return Json.Deserialize<Settings>(Json.Serialize(settings));
        }

        public CommandResult SaveSettings(Settings value)
        {
            if (value == null) return CommandResult.Fail("No settings.");
            var copy = Json.Deserialize<Settings>(Json.Serialize(value));
            copy.Normalize();
            bool instanceChanged;
            lock (gate) { instanceChanged = !string.Equals(settings.InstanceId, copy.InstanceId, StringComparison.OrdinalIgnoreCase); settings = copy; }
            RaiseChanged();
            return CommandResult.Success(instanceChanged ? "Settings saved. Connecting to " + copy.InstanceId + " (demo)." : "Settings saved (demo: kept in memory only).");
        }

        public bool StopAndWait(TimeSpan wait)
        {
            fake.Execute(RemoteCommands.Stop, null);
            DateTime limit = DateTime.UtcNow + wait;
            while (IsBusy && DateTime.UtcNow < limit) Thread.Sleep(100);
            return !IsBusy;
        }

        /// <summary>Test hook for the self-test: replaces the made-up connection report (may return null to mimic a broken engine).</summary>
        public Func<ConnectionReport> CheckOverride;

        public ConnectionReport CheckConnection()
        {
            if (CheckOverride != null) return CheckOverride();
            Thread.Sleep(1400);   // the real check takes a few seconds
            var report = new ConnectionReport
            {
                Ok = true, Message = "Connected to Forge Master (demo). Read-only check: no input was sent.", BlueStacksFound = true, AdbEnabled = true,
                InstanceRunning = true, InstanceId = "Pie64_2", InstanceName = "Forge Master", Port = 5565, AdbPath = @"C:\Program Files\BlueStacks_nxt\HD-Adb.exe",
                RawWidth = 1080, RawHeight = 1920, CaptureMethod = "raw", CaptureMs = 212, Normalised = true
            };
            try { report.Frame = Frame.FromPngBytes(fake.GetLatestFramePng()); } catch (Exception) { }
            report.Notes.Add("Windows OCR language: en-US");
            report.Notes.Add("This is demo data. Nothing here touched BlueStacks.");
            return report;
        }

        public IList<InstanceChoice> ListInstances()
        {
            return new List<InstanceChoice>
            {
                new InstanceChoice { Id = "Pie64", DisplayName = "The Tower", AdbPort = 5555, AdbEnabled = true, Running = false, HasGame = false },
                new InstanceChoice { Id = "Pie64_1", DisplayName = "Galaxy Defense", AdbPort = 5575, AdbEnabled = true, Running = false, HasGame = false },
                new InstanceChoice { Id = "Pie64_2", DisplayName = "Forge Master", AdbPort = 5565, AdbEnabled = true, Running = true, HasGame = true },
                new InstanceChoice { Id = "Pie64_3", DisplayName = "Spare", AdbPort = 5585, AdbEnabled = false, Running = false, HasGame = null }
            };
        }

        public void Dispose()
        {
            try { Remote.Dispose(); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ IRemoteHost (over the fake)

        public RemoteStatus GetStatus()
        {
            RemoteStatus s = fake.GetStatus();   // FakeRemoteHost lists every task, the forge chores and My stats included
            s.Tasks = s.Tasks.OrderBy(t => Array.IndexOf(TaskIds.Priority, t.Id) < 0 ? 99 : Array.IndexOf(TaskIds.Priority, t.Id)).ToList();
            lock (gate)
            {
                if (DateTime.UtcNow < busyUntil)
                {
                    s.State = "working"; s.StateText = "Working"; s.Activity = "Running " + busyTask;
                    var t = s.Tasks.FirstOrDefault(x => x.Id == busyTask);
                    if (t != null) t.Running = true;
                }
                if (attention != null) { s.State = "attention"; s.StateText = "Needs you"; s.Attention = attention; }
            }
            return s;
        }

        public CommandResult Execute(string command, Dictionary<string, object> args)
        {
            CommandResult r = fake.Execute(command, args);
            if (r.Ok && command == RemoteCommands.RunNow) BusyFor((string)args["task"], 4);
            if (r.Ok && command == RemoteCommands.ScanPvp) BusyFor(TaskIds.Pvp, 4);
            if (r.Ok && command == RemoteCommands.Resume) attention = null;
            RaiseChanged();
            return r;
        }

        public byte[] GetLatestFramePng() { return fake.GetLatestFramePng(); }
        public CommandResult ManualTap(int x, int y) { return fake.ManualTap(x, y); }
        public PvpReport GetPvp() { return fake.GetPvp(); }
        public GearReport GetGearCompare() { return fake.GetGearCompare(); }
        public StatRangeTable GetStatRanges() { return fake.GetStatRanges(); }
        public ClanReport GetClan()
        {
            ClanReport r = fake.GetClan();
            r.ReportReady = true;
            r.ReportStatus = "Daily Discord report at 09:00. Last posted today 09:02.";
            return r;
        }

        public CommandResult PostClanReport() { return CommandResult.Success("Demo: the clan report would be posted to Discord."); }
        public CommandResult MarkGearKept(bool keptNew)
        {
            string message;
            string error = BattleGear.MarkKept(Knowledge, keptNew, DateTime.UtcNow, out message, GetSettings().Automation.Goals);
            RaiseChanged();
            return error != null ? CommandResult.Fail(error) : CommandResult.Success("Demo: " + message);
        }

        // Teach (0.6.0): the demo never records, rehearses or runs anything; it only shows the tab.
        public CommandResult StartTeachRecording(string name) { return CommandResult.Fail("Demo: recording needs BlueStacks."); }
        public CommandResult StopTeachRecording() { return CommandResult.Fail("Demo: no recording is running."); }
        public TeachStatus GetTeachStatus() { return new TeachStatus { RecordingName = "", Problem = "", Queued = new List<string>(), Message = "Demo: Teach is shown with sample routines only." }; }
        public CommandResult RehearseTaught(string slug) { return CommandResult.Fail("Demo: rehearsal needs the real app."); }
        public CommandResult ApproveTaught(string slug) { return CommandResult.Fail("Demo: approving needs the real app."); }
        public CommandResult RunTaught(IList<string> slugs) { return CommandResult.Fail("Demo: nothing is run."); }
        public CommandResult TeachScreen(string framePath, int x, int y, string name) { return CommandResult.Fail("Demo: teaching a screen needs the real app."); }
        public CommandResult ForgetTaughtScreen(string slug) { return CommandResult.Fail("Demo: nothing is forgotten."); }
        public void TeachChanged() { RaiseChanged(); }
        public CommandResult EquipPets() { BusyFor(TaskIds.Pets, 4); RaiseChanged(); return CommandResult.Success("Demo: the recommended pets would be equipped."); }
        public CommandResult EquipMount() { BusyFor(TaskIds.Mounts, 4); RaiseChanged(); return CommandResult.Success("Demo: the recommended mount would be equipped."); }
        public LogPage GetLog(long sinceId) { return fake.GetLog(sinceId); }

        // ------------------------------------------------------------------ demo knowledge

        static Knowledge BuildKnowledge()
        {
            DateTime now = DateTime.UtcNow;
            var k = new Knowledge();

            StatCard own = new StatCard
            {
                Name = "Owner", Power = 339e6, ForgeLevel = 28, TotalDamage = 4.1e6, TotalHealth = 38e6, Skills = 3, Pets = 2, Mount = true, Weapon = WeaponKind.Ranged,
                CapturedUtc = now.AddHours(-2), Source = "own", Complete = true,
                Fairy = new FairyEffect { Name = "Tira", Level = 9, GainStat = "Damage", GainPerStep = 9.5, PerStat = "Health", StepSize = 10, ShownBonus = 47.5 }
            };
            foreach (var kv in new Dictionary<string, double>
            {
                { "Critical Chance", 42 }, { "Critical Damage", 278 }, { "Double Chance", 31 }, { "Damage", 196 }, { "Ranged Damage", 64 }, { "Attack Speed", 64 },
                { "Health", 148 }, { "Health Regen", 12 }, { "Lifesteal", 9 }, { "Block Chance", 4 }
            }) own.Stats[kv.Key] = kv.Value;
            k.OwnCard = own;

            k.Eggs = new EggStatus
            {
                ObservedUtc = now.AddMinutes(-12), HatchedToday = 3,
                Left = new EggSlotState { State = "hatching", ReadyUtc = now.AddHours(1).AddMinutes(13), Label = "1h 13m" },
                Right = new EggSlotState { State = "ready", ReadyUtc = now.AddMinutes(-2), Label = "Ready!" }
            };

            k.Research = new ResearchStatus
            {
                ObservedUtc = now.AddMinutes(-20), Active = true, Tree = TreeIds.Power, Node = "Critical Damage II", DoneUtc = now.AddHours(5).AddMinutes(12),
                Plan = "Focus Critical Damage (2/5)", Note = "Sweep goal waits for the Power focus goal to finish.",
                TreePercent = new Dictionary<string, double> { { TreeIds.Forge, 55 }, { TreeIds.Power, 38 }, { TreeIds.Spt, 12 }, { TreeIds.Sigma, 0 } }
            };

            k.SetTreeMap(TreeIds.Forge, Tree(TreeIds.Forge, new[]
            {
                new[] { "Forge Timer:5:5", "Hammer Power:5:5" },
                new[] { "Auto Forge Speed:4:5", "Item Quality:3:5", "Sell Value:3:5" },
                new[] { "Forge Luck:2:5", "Anvil Heat:2:5" },
                new[] { "Bellows:1:5", "Quench:0:5!", "Mastery:0:1!" }
            }));
            k.SetTreeMap(TreeIds.Power, Tree(TreeIds.Power, new[]
            {
                new[] { "Damage:5:5", "Health:4:5", "Crit Chance:3:5" },
                new[] { "Crit Damage I:5:5", "Crit Damage II:2:5*", "Double Chance:2:5" },
                new[] { "Attack Speed:1:5", "Lifesteal:0:5", "Block:0:5!" },
                new[] { "Regen:0:5!", "Skill Power:0:5!" }
            }));
            k.SetTreeMap(TreeIds.Spt, Tree(TreeIds.Spt, new[]
            {
                new[] { "Skill Cooldown:2:5", "Pet Power:1:5" },
                new[] { "Egg Speed:1:5", "Mount Speed:0:5!" }
            }));
            // Sigma has not been surveyed yet: the Research page explains that the first run does it.

            var pvp = new PvpScan { ScannedUtc = now.AddMinutes(-42), Own = own, Tickets = 3, Rank = 412, Note = "Estimates from a simulation; skills are not simulated." };
            var rows = new[]
            {
                new { N = "Valkyrie", P = 301e6, W = 0.78, L = 0.66, H = 0.88, S = 2 },
                new { N = "Ironjaw", P = 352e6, W = 0.41, L = 0.30, H = 0.55, S = 3 },
                new { N = "Mira", P = 280e6, W = 0.93, L = 0.85, H = 0.98, S = 1 },
                new { N = "Titan_X", P = 410e6, W = 0.12, L = 0.05, H = 0.24, S = 3 },
                new { N = "Pixel", P = 330e6, W = 0.57, L = 0.44, H = 0.70, S = 2 }
            };
            int row = 0;
            foreach (var r in rows)
            {
                pvp.Candidates.Add(new PvpCandidate
                {
                    Row = row++, Stars = r.S, WinProbability = r.W, WinLow = r.L, WinHigh = r.H, ExpectedStars = Math.Round(r.W * r.S, 2),
                    Card = new StatCard { Name = r.N, Power = r.P, Source = "opponent", Complete = true, CapturedUtc = now.AddMinutes(-42) },
                    Odds = new OddsResult { Valid = true, Fights = 1000, WinProbability = r.W, WinLow = r.L, WinHigh = r.H }
                });
            }
            pvp.Candidates.OrderByDescending(c => c.ExpectedStars).First().Recommended = true;
            k.Pvp = pvp;

            var equipped = new ItemCard
            {
                Name = "Quantum Bow", Age = "Multiverse", Level = 61, PrimaryStat = "Damage", PrimaryValue = 1.05e6, Weapon = WeaponKind.Ranged,
                Stats = { { "Critical Damage", 38 }, { "Attack Speed", 22 }, { "Double Chance", 6 } }
            };
            var forged = new ItemCard
            {
                Name = "Plasma Bow", Age = "Multiverse", Level = 61, PrimaryStat = "Damage", PrimaryValue = 1.22e6, Weapon = WeaponKind.Ranged, IsNew = true, GameArrow = 1,
                Stats = { { "Critical Damage", 52 }, { "Attack Speed", 9 }, { "Health Regen", 3 } }
            };
            ItemDeltaResult delta;
            try { delta = ItemDelta.Compute(own, equipped, forged); }
            catch (Exception) { delta = null; }
            if (delta == null)
                delta = new ItemDeltaResult { DpsChangePercent = 4.6, SurvivabilityChangePercent = -1.8, Explanation = "Estimate: more damage, a little less survivability." };
            k.Gear = new GearCompare
            {
                CapturedUtc = now.AddMinutes(-9), Equipped = equipped, New = forged, Delta = delta, Passive = true,
                Verdict = delta.DpsChangePercent > 0 && delta.SurvivabilityChangePercent > 0 ? "better" : delta.DpsChangePercent < 0 && delta.SurvivabilityChangePercent < 0 ? "worse" : "mixed"
            };

            k.Dungeons = new DungeonStatus
            {
                ObservedUtc = now.AddHours(-1),
                Keys = new Dictionary<string, int> { { DungeonIds.HammerThief, 2 }, { DungeonIds.GhostTown, 0 }, { DungeonIds.Invasion, 1 }, { DungeonIds.ZombieRush, 0 } },
                Stage = new Dictionary<string, string> { { DungeonIds.HammerThief, "18-9" }, { DungeonIds.GhostTown, "12-3" } }
            };
            k.ClanWar = BuildWar(now);
            return k;
        }

        /// <summary>A war on day 2 (the numbers of the 2026-11-11 captures) for the War tab.</summary>
        static ClanWarSnapshot BuildWar(DateTime now)
        {
            Func<string, long, ClanWarAction> act = (name, points) => new ClanWarAction { Name = name, Points = points, Gem = ClanWarAction.IsGemAction(name) };
            var day2 = new List<ClanWarAction>
            {
                act("Spend 1,000 Coins on Forge", 27), act("Spend 1 Gem on Forge", 50), act("Finish Tech Tree I Upgrade", 920), act("Finish Tech Tree II Upgrade", 9000),
                act("Finish Tech Tree III Upgrade", 26000), act("Finish Tech Tree IV Upgrade", 47800), act("Finish Tech Tree V Upgrade", 90700), act("Summon Common Mount", 600), act("Merge Mythic Mount", 600)
            };
            var s = new ClanWarSnapshot
            {
                ReadUtc = now.AddMinutes(-35), InWar = true, Day = 2, Mvp = "Marblehorni", DayEndsUtc = now.AddHours(15).AddMinutes(11),
                Ours = new ClanWarClan { Tag = "HOLD", Name = "EmberHold", Tier = "Tier-E", Server = 12, Score = 539175 },
                Theirs = new ClanWarClan { Tag = "ASHEN", Name = "Cinders", Tier = "Tier-E", Server = 1, Score = 0 },
                TodayActions = day2, TodayComplete = true, OurDaysWon = 1, TheirDaysWon = 0,
                RewardsTotalPoints = 44164, Outlook = "winning", CollectUtc = now.AddDays(4).AddHours(15).AddMinutes(-35),
                Rewards = new List<ClanWarReward>
                {
                    new ClanWarReward { Name = "hammers", Amount = 265 }, new ClanWarReward { Name = "tickets", Amount = 260 }, new ClanWarReward { Name = "eggshells", Amount = 170 },
                    new ClanWarReward { Name = "potions", Amount = 200 }, new ClanWarReward { Name = "keys", Amount = 125 }, new ClanWarReward { Name = "vials", Amount = 12 }
                }
            };
            s.Days.Add(new ClanWarDay { Day = 1, WinningPoints = 1, Winner = "HOLD", WonByUs = true, HasMvp = true, HasResult = true, ResultOurPoints = 461959, ResultTheirPoints = 0, ActionsComplete = true, Actions = new List<ClanWarAction> { act("Forge Primitive Equipment", 1), act("Forge Medieval Equipment", 1) } });
            s.Days.Add(new ClanWarDay { Day = 2, WinningPoints = 2, ActionsComplete = true, Actions = day2 });
            s.Days.Add(new ClanWarDay { Day = 3, WinningPoints = 2, ActionsComplete = true, Actions = new List<ClanWarAction> { act("Hatch Common Egg", 400), act("Hatch Rare Egg", 1600), act("Merge Common Pet", 1250) } });
            s.Days.Add(new ClanWarDay { Day = 4, WinningPoints = 2, ActionsComplete = true, Actions = new List<ClanWarAction> { act("Use Hammer Thief Key", 3000), act("Summon Common Mount", 600) } });
            s.Days.Add(new ClanWarDay { Day = 5, WinningPoints = 2 });
            s.Days.Add(new ClanWarDay { Day = 6, WinningPoints = 4, ActionsComplete = true, Actions = new List<ClanWarAction> { new ClanWarAction { Name = "Defeat rival clan members", Variable = true }, act("Win the all-out Brawl", 1000) } });
            return s;
        }

        /// <summary>
        /// The same war after its last day, for the War tab's screenshots: the Final Result, tier points, rewards and day 6 result as read live on 2026-11-16;
        /// the results of days 1 to 5 are sample numbers.
        /// </summary>
        internal static ClanWarSnapshot BuildEndedWar(DateTime now)
        {
            ClanWarSnapshot running = BuildWar(now);
            var s = new ClanWarSnapshot
            {
                ReadUtc = now.AddMinutes(-4), InWar = true, Ended = true, Day = 6, Mvp = "Vessia", WonByUs = true, FinalOurs = 13, FinalTheirs = 0, TierPoints = 5,
                NextWarUtc = now.AddHours(13).AddMinutes(1), Ours = running.Ours, Theirs = running.Theirs, OurDaysWon = 6, TheirDaysWon = 0,
                RewardsTotalPoints = 226033, Outlook = "won", RewardsCollected = true, Rewards = running.Rewards
            };
            s.Ours.Score = 0;
            double[] results = { 461959, 539175, 412880, 377102, 298544, 1000 };
            foreach (ClanWarDay d in running.Days)
            {
                d.Winner = "HOLD"; d.WonByUs = true; d.HasMvp = true; d.HasResult = true; d.ResultOurPoints = results[d.Day - 1]; d.ResultTheirPoints = 0;
                s.Days.Add(d);
            }
            return s;
        }

        /// <summary>Rows of "Name:level:max" (suffix ! = locked, * = being researched). Positions follow the tree geometry (206 px row pitch).</summary>
        static TreeMap Tree(string tree, string[][] rows)
        {
            var map = new TreeMap { Tree = tree, SurveyedUtc = DateTime.UtcNow.AddHours(-3), MaxOffset = 640 };
            for (int r = 0; r < rows.Length; r++)
                for (int c = 0; c < rows[r].Length; c++)
                {
                    string spec = rows[r][c];
                    bool locked = spec.EndsWith("!"), researching = spec.EndsWith("*");
                    spec = spec.TrimEnd('!', '*');
                    string[] p = spec.Split(':');
                    int level = int.Parse(p[1]), max = int.Parse(p[2]);
                    map.Nodes.Add(new TreeNode
                    {
                        Id = TreeMap.MakeId(tree, r, c), Row = r, Col = c, X = 200 + c * 340, Y = 284 + r * 206, Name = p[0], Level = level, Max = max,
                        IsMax = level >= max, Locked = locked, Researching = researching, SeenUtc = DateTime.UtcNow.AddHours(-3)
                    });
                }
            return map;
        }
    }
}
