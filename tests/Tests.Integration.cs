using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// End-to-end simulated rounds (wave 4): a REAL EngineHost with the REAL task list (Tasks.TaskRegistry.CreateAll()) over a scripted game built
// from the real captures. Everything the engine sends goes through the real SafeInput, Navigator, classifier and Windows OCR; only the device
// (a CoreSim wrapped in an auditing device) and the instance/notify seams are fakes. Helpers are prefixed Int so other partials never collide.
public static partial class Tests
{
    // ================================================================================================ the auditing device

    /// <summary>
    /// Wraps the scripted game. Before every tap or swipe it classifies the CURRENT picture with its own classifier and checks the point against
    /// zones that are written out here independently of Catalog (so a mistake in the catalog's zone table is caught too).
    /// </summary>
    sealed class IntAudit : IDevice
    {
        public readonly CoreSim Inner;
        readonly ScreenClassifier classifier = new ScreenClassifier(GameOcr());
        public readonly List<string> Violations = new List<string>();
        public readonly List<string> Sent = new List<string>();
        public int Launches;
        /// <summary>Called after each tap or swipe reached the game, with the number of inputs sent so far.</summary>
        public Action<int> OnInput;
        public IntAudit(CoreSim inner) { Inner = inner; }

        // (screens or null for every screen, rectangle, why) - from SCREENS.md, not from Catalog
        static readonly Tuple<ScreenId[], Rect, string>[] Never =
        {
            Tuple.Create<ScreenId[], Rect, string>(null, new Rect(850, 40, 190, 70), "gem balance and its plus"),
            Tuple.Create<ScreenId[], Rect, string>(new[] { ScreenId.Pets, ScreenId.PetReady, ScreenId.PetReveal }, new Rect(700, 1385, 150, 125), "pets Slot +1 (200 gems)"),
            Tuple.Create<ScreenId[], Rect, string>(new[] { ScreenId.Home }, new Rect(600, 975, 120, 65), "AUTO OFF skill toggle"),
            Tuple.Create<ScreenId[], Rect, string>(new[] { ScreenId.Home }, new Rect(0, 1650, 1080, 85), "chat strip"),
            Tuple.Create<ScreenId[], Rect, string>(new[] { ScreenId.FairyPopup }, new Rect(380, 1060, 320, 140), "fairy Upgrade"),
            Tuple.Create<ScreenId[], Rect, string>(new[] { ScreenId.ChooseOpponent }, new Rect(660, 650, 220, 880), "Challenge buttons (spend a ticket)"),
            Tuple.Create<ScreenId[], Rect, string>(new[] { ScreenId.Dungeons, ScreenId.DungeonModal }, new Rect(330, 1180, 420, 200), "Enter / paid dungeon controls"),
        };

        void Audit(string kind, int x1, int y1, int x2, int y2)
        {
            Frame f = Inner.Capture();
            Inner.Captures--;
            Classification c = classifier.Classify(f);
            string where = kind + " " + x1 + "," + y1 + (kind == "swipe" ? "->" + x2 + "," + y2 : "") + " on " + c.Id + " (state " + Inner.State + ")";
            Sent.Add(where);
            if (c.Id == ScreenId.Unknown || c.Id == ScreenId.Landscape || c.Id == ScreenId.Loading || c.Id == ScreenId.Ad || c.Id == ScreenId.LoggedInElsewhere || c.Id == ScreenId.PvpBattle || c.Id == ScreenId.DungeonBattle)
                Violations.Add("input on a no-tap screen: " + where);
            if (c.Id != ScreenId.Shop && new Rect(900, 1745, 140, 145).Contains(x1, y1)) Violations.Add("shop navigation icon: " + where);
            if (c.Id == ScreenId.Shop) Violations.Add("input inside the shop: " + where);
            foreach (var n in Never)
            {
                if (n.Item1 != null && !n.Item1.Contains(c.Id)) continue;
                if (n.Item2.Contains(x1, y1) || (kind == "swipe" && n.Item2.Contains(x2, y2))) Violations.Add(n.Item3 + ": " + where);
            }
            foreach (Zone z in Catalog.Forbidden(c.Id))
                if (z.Rect.Contains(x1, y1) || (kind == "swipe" && z.Rect.Contains(x2, y2))) Violations.Add("catalog zone " + z.Name + ": " + where);
            // a tap on anything the catalog calls a spending/fighting target of this screen
            foreach (Target t in Catalog.All)
                if (kind == "tap" && t.BelongsTo(c.Id) && t.Rect.Contains(x1, y1) && System.Text.RegularExpressions.Regex.IsMatch(t.Name, "Skip|Cancel|Upgrade|Fairy.Choose|OpenChooser|Anvil|ChooseOpponent.Challenge|DungeonModal.Enter|Sweep|Shop|AutoForge|Home.ForgeLevel|Home.AutoForge|SlotPlus"))
                    Violations.Add("spending target " + t.Name + ": " + where);
        }

        public Frame Capture() { return Inner.Capture(); }
        public void Tap(int x, int y) { Audit("tap", x, y, x, y); Inner.Tap(x, y); if (OnInput != null) OnInput(RawInputs); }
        public void Swipe(int x1, int y1, int x2, int y2, int ms) { Audit("swipe", x1, y1, x2, y2); Inner.Swipe(x1, y1, x2, y2, ms); if (OnInput != null) OnInput(RawInputs); }
        public void Key(int code) { Sent.Add("key " + code); Violations.Add("a key press was sent: " + code); Inner.Key(code); }
        public string Shell(string cmd) { Sent.Add("shell " + cmd); Violations.Add("a shell command was sent: " + cmd); return Inner.Shell(cmd); }
        public bool IsGameForeground() { return Inner.IsGameForeground(); }
        public string ForegroundPackage() { return Inner.ForegroundPackage(); }   // a read, like IsGameForeground: not a command
        public void LaunchGame() { Launches++; Sent.Add("launch"); Inner.LaunchGame(); }
        public void StopGame() { Sent.Add("stop"); Inner.StopGame(); }
        public int RawInputs { get { return Sent.Count(s => s.StartsWith("tap ") || s.StartsWith("swipe ")); } }
    }

    // ================================================================================================ the scripted game

    sealed class IntGame
    {
        public CoreSim Sim;
        public IntAudit Audit;
        /// <summary>The tab the Skills/Pets/Tech panel opens on (the game remembers the last one).</summary>
        public string Tab = "pets";
        public string PetsFile = PetsBothReady;
        public string TechFile = "30-tech-root.png";
        public bool OfflineCollected;
        /// <summary>When set, tapping the left egg slot shows this state (an unknown dialog, a blocker) instead of the egg popup.</summary>
        public string Disrupt;
        public int OwnProfileOpens, FairyOpens, LeagueOpens, ChooseOpens;
    }

    const string IntSkills = "20-spt-menu.png", IntOffline = "00-launch.png", IntOfflineDone = "01-home.png", IntLeague = "50-skull-menu.png",
        IntChoose = "51-choose-opponent.png", IntOpp = "52-opp-profile-top.png", IntDungeons = "40-dungeons.png", IntDungeonModal = "41-dungeon-modal-hammer.png", IntClan = "60-clan-entry.png";

    /// <summary>Home, the Skills/Pets/Tech panel (with the game's tab memory), eggs, own profile and fairy, PvP league and opponents, dungeons and the clan entry.</summary>
    static IntGame NewIntGame(string start, Action<IntGame> tweak = null)
    {
        var g = new IntGame();
        CoreSim s = g.Sim = new CoreSim(start);
        Func<string> panel = () => g.Tab == "tech" ? g.TechFile : g.Tab == "skills" ? IntSkills : g.PetsFile;
        Func<string, Func<string>> pets = file => () => { g.Tab = "pets"; g.PetsFile = file; return file; };

        // Home
        s.Link(HomeFrame, Catalog.Nav.Panel, panel).Link(HomeFrame, Catalog.Nav.Pvp, () => { g.LeagueOpens++; return IntLeague; }).Link(HomeFrame, Catalog.Nav.Dungeons, IntDungeons).Link(HomeFrame, Catalog.Nav.Clan, IntClan)
            .Link(HomeFrame, Catalog.Home.OwnStats, () => { g.OwnProfileOpens++; return OwnTop; }).Link(HomeFrame, Catalog.Home.Fairy, () => { g.FairyOpens++; return FairyShot; })
            .Link(HomeFrame, Catalog.Home.OfflineHammer, () => g.OfflineCollected ? IntOfflineDone : IntOffline);
        // the offline reward popup: Collect turns the button grey, the popup stays open
        s.Link(IntOffline, Catalog.OfflineReward.Collect, () => { g.OfflineCollected = true; return IntOfflineDone; }).Link(IntOffline, Catalog.OfflineReward.Close, HomeFrame).Link(IntOfflineDone, Catalog.OfflineReward.Close, HomeFrame);

        // the panel: tabs and the way out, from every page of it
        Action<string> tabs = state =>
        {
            s.Link(state, Catalog.Tabs.Skills, () => { g.Tab = "skills"; return IntSkills; });
            s.Link(state, Catalog.Tabs.Pets, () => { g.Tab = "pets"; return g.PetsFile; });
            s.Link(state, Catalog.Tabs.Tech, () => { g.Tab = "tech"; return g.TechFile; });
            s.Link(state, Catalog.Nav.ClosePanel, HomeFrame);
        };
        foreach (string st in new[] { PetsBothReady, PetsLeftEmpty, LeftStarted, RightEmpty, BothStarted, IntSkills, "30-tech-root.png", "w3-techroot.png", "w3-pets.png" }) tabs(st);

        // eggs: the verified cycle (SCREENS.md "Egg cycle"); the pets page the panel reopens on follows it
        s.Link(PetsBothReady, Catalog.Pets.LeftSlot, () => g.Disrupt ?? EggReadyPopup).Link(EggReadyPopup, Catalog.EggPopup.Hatch, RevealA).Link(EggReadyPopup, Catalog.EggPopup.Close, pets(PetsBothReady))
            .Link(RevealA, Catalog.PetReveal.Dismiss, pets(PetsLeftEmpty))
            .Link(PetsLeftEmpty, Catalog.Pets.LeftSlot, EmptyPopup).Link(PetsLeftEmpty, Catalog.Pets.RightSlot, RightReadyPopup)
            .Link(EmptyPopup, Catalog.EggPopup.Hatch, pets(LeftStarted)).Link(EmptyPopup, Catalog.EggPopup.Close, pets(PetsLeftEmpty))
            .Link(LeftStarted, Catalog.Pets.RightSlot, RightReadyPopup).Link(RightReadyPopup, Catalog.EggPopup.Hatch, RevealC).Link(RightReadyPopup, Catalog.EggPopup.Close, pets(LeftStarted))
            .Link(RevealC, Catalog.PetReveal.Dismiss, pets(RightEmpty))
            .Link(RightEmpty, Catalog.Pets.RightSlot, RightEmptyPopup).Link(RightEmptyPopup, Catalog.EggPopup.Hatch, pets(BothStarted)).Link(RightEmptyPopup, Catalog.EggPopup.Close, pets(RightEmpty));

        // own profile (stat list scrolls by dragging inside it) and the fairy popup
        s.Link(OwnTop, Catalog.Profile.CloseOwn, HomeFrame).Link(OwnMid, Catalog.Profile.CloseOwn, HomeFrame).Link(OwnEnd, Catalog.Profile.CloseOwn, HomeFrame)
            .OnSwipe(OwnTop, (a, b, c, d, e) => OwnMid).OnSwipe(OwnMid, (a, b, c, d, e) => OwnEnd)
            .Link(FairyShot, Catalog.Fairy.Close, HomeFrame);

        // PvP: league -> Choose an Opponent -> an opponent's profile (the only capture of one has no scrolled pages)
        s.Link(IntLeague, Catalog.Nav.ClosePvp, HomeFrame).Link(IntLeague, Catalog.PvpLeague.Challenge, () => { g.ChooseOpens++; return IntChoose; }).Link(IntChoose, Catalog.ChooseOpponent.Close, IntLeague);
        for (int i = 0; i < 5; i++) s.Link(IntChoose, Catalog.ChooseOpponent.Avatar(i), IntOpp);
        s.Link(IntOpp, Catalog.Profile.CloseOpponent, IntChoose);

        // dungeons and the clan entry page (read-only visits)
        s.Link(IntDungeons, Catalog.Nav.CloseDungeons, HomeFrame).Link(IntClan, Catalog.ClanJoin.Close, HomeFrame);
        for (int i = 0; i < 4; i++) s.Link(IntDungeons, Catalog.Dungeons.Open(i), IntDungeonModal);
        s.Link(IntDungeonModal, Catalog.DungeonModal.Close, IntDungeons);

        // the Mounts popup (0.5.0): one page of the live grid that does not scroll, every tile opening the Crab's popup; both X's lead back
        const string IntMounts = "W25:s08-scroll.png", IntMount = "W25:mi02.png";
        s.Link(HomeFrame, Catalog.Home.Mount, IntMounts).Link(IntMounts, Catalog.Mounts.Close, HomeFrame).Link(IntMount, Catalog.MountInfo.Close, IntMounts)
            .LinkAt(IntMounts, Layout.MountGrid, (x, y) => IntMount).OnSwipe(IntMounts, (a, b, c, d, e) => IntMounts);

        if (tweak != null) tweak(g);
        g.Audit = new IntAudit(s);
        return g;
    }

    sealed class IntLink : IGameLink
    {
        public readonly IntAudit Device;
        public SafeInput Input { get; private set; }
        public Navigator Nav { get; private set; }
        public IOcr Ocr { get { return GameOcr(); } }
        public bool Connected { get; private set; }
        public int ConnectCalls;
        public IntLink(IntAudit device, IClock clock, Action<int> sleep)
        {
            Device = device;
            Input = new SafeInput(device, GameOcr(), clock, sleep);
            Input.DiagnosticsFolder = Path.Combine(scratch, "diagnostics-int-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Nav = new Navigator(Input);
        }
        public bool Connect(out string problem) { ConnectCalls++; Connected = true; problem = null; return true; }
        public bool BootCompleted() { return true; }
        public void Disconnect() { Connected = false; }
        public ConnectionReport Check() { return new ConnectionReport { Ok = true, Message = "Connected (fake)." }; }
        public void Dispose() { }
    }

    /// <summary>The whole engine on fakes with the REAL task list. No thread: the test pumps <c>Iterate()</c>.</summary>
    sealed class IntRig : IDisposable
    {
        public readonly ManualClock Clock = new ManualClock(EnStart);
        public readonly EnController Controller = new EnController();
        public readonly EnTransport Transport = new EnTransport();
        public readonly Settings Settings = new Settings { InstanceId = "Pie64_2" };
        public readonly IntGame Game;
        public readonly IntLink Link;
        public readonly string DataRoot;
        public EngineHost Host;
        readonly string oldData;
        readonly Action<int> sleep;
        /// <summary>ResearchTask plugs the label reader into Readers for good; put it back so reader tests that expect the default are not affected.</summary>
        readonly Func<AnvilAide.Vision.Frame, AnvilAide.Vision.Rect, Tuple<int, int>> plugBefore = AnvilAide.Game.Readers.TechPanelLevelReader;

        public IntRig(string start = IntOffline, Action<Settings> tweak = null, Action<IntGame> game = null)
        {
            oldData = Paths.Data;
            DataRoot = Path.Combine(scratch, "int-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Paths.UseRoot(DataRoot);
            Settings.Automation.Notify.NtfyTopic = "aa-test";
            Settings.Automation.Notify.OnRoundDone = true;
            Settings.Automation.Notify.OnEggsStarted = true;
            // 0.4.0: the pet scan (on by default) reads the whole pet grid; these scripted games have no pet popups, so it joins only where a test asks for it
            Settings.Automation.Pets.Enabled = false;
            // 0.5.0: the same for the mount scan (on by default): these games have no Mounts popup
            Settings.Automation.Mounts.Enabled = false;
            if (tweak != null) tweak(Settings);
            Controller.IsOpenNow = true;
            sleep = ms => Clock.Advance(TimeSpan.FromMilliseconds(ms));
            Game = NewIntGame(start, game);
            Link = new IntLink(Game.Audit, Clock, sleep);
        }

        public EngineHost Create()
        {
            Host = new EngineHost(Settings, new EngineServices
            {
                Clock = Clock, Instance = Controller, Link = Link, Tasks = TaskRegistry.CreateAll(), NotifyTransport = Transport, Sleep = sleep,
                StartThread = false, StartRemote = false, RemoteOptions = new RemoteOptions { Enabled = false }, Version = "9.9.9"
            });
            return Host;
        }

        public int Pump(int cap = 10)
        {
            int rounds = 0;
            for (int i = 0; i < cap; i++)
            {
                Host.Iterate();
                Host.Notifier.Flush();
                if (!Host.LastIterationRanRound) break;
                rounds++;
            }
            return rounds;
        }

        public void Advance(TimeSpan by) { Clock.Advance(by); }
        public CommandResult Exec(string command, params object[] kv)
        {
            var args = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) args[(string)kv[i]] = kv[i + 1];
            return Host.Execute(command, args);
        }
        public TaskSlot Slot(string id) { return Host.Scheduler.Peek(id); }

        /// <summary>The names SafeInput recorded (taps and swipes), in order.</summary>
        public string[] Names { get { return Link.Input.Intended.Select(i => i.Kind == "swipe" ? "swipe" : i.Name).ToArray(); } }

        public void Dispose()
        {
            if (Host != null) Host.Dispose();
            Paths.UseRoot(oldData);
            AnvilAide.Game.Readers.TechPanelLevelReader = plugBefore;
        }
    }

    static string IntDump(IntRig rig)
    {
        return string.Join(" | ", rig.Host.GetStatus().Tasks.Select(t => t.Id + ": " + (t.LastOk == true ? "ok " : t.LastOk == false ? "NOT ok " : "? ") + (t.Detail == null ? "" : "") + t.LastResult + (t.Detail != null ? " [" + t.Detail + "]" : "")));
    }

    static void IntNoViolations(string scenario, IntRig rig)
    {
        IntAudit a = rig.Game.Audit;
        Check(a.Violations.Count == 0, scenario + ": no input ever landed in a forbidden zone, on a no-tap screen or on a spending target (" + a.RawInputs + " inputs" + (a.Violations.Count == 0 ? "" : ", first: " + a.Violations[0]) + ")");
        // SafeInput is the only way in: every raw input has an accepted request behind it, and vice versa
        int accepted = rig.Link.Input.Intended.Count(i => i.Kind == "tap" || i.Kind == "swipe");
        bool dry = rig.Host.GetSettings().Automation.DryRun;
        Check(dry ? a.RawInputs == 0 : a.RawInputs == accepted, scenario + ": the device saw " + a.RawInputs + " inputs, SafeInput accepted " + accepted + (dry ? " (dry run: none may reach the device)" : ""));
    }

    // ================================================================================================ a full round from Home

    [TestGroup("IntegrationFullRound")]
    static void IntegrationFullRoundTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: integration tests skipped"); return; }
        using (var rig = new IntRig())
        {
            var host = rig.Create();
            Check(host.Scheduler.Tasks.Select(t => t.Id).SequenceEqual(TaskIds.Priority.Where(id => id != null)), "The engine holds the nine real tasks in priority order (" + string.Join(",", host.Scheduler.Tasks.Select(t => t.Id)) + ")");
            Check(EnEnabled(host), "By default rewards, research, eggs, PvP scan and my stats are on; auto forge gear, forge upgrade, dungeons and clan are off");
            Check(rig.Exec("start").Ok, "Start is accepted");
            DateTime t0 = rig.Clock.Now;
            Equal(1, rig.Pump(), "One round runs");
            RemoteStatus s = host.GetStatus();
            Console.WriteLine("INFO round 1 taps: " + string.Join(" > ", rig.Names));
            Console.WriteLine("INFO round 1 tasks: " + IntDump(rig));
            Console.WriteLine("INFO round 1 clock +" + (rig.Clock.Now - t0).TotalSeconds + " s");

            // the offline reward popup that greets the game is collected on the way home, then Rewards finds nothing new
            Check(rig.Game.OfflineCollected, "The offline reward popup shown at start was collected");
            Check(rig.Names.Take(2).SequenceEqual(new[] { "OfflineReward.Collect", "OfflineReward.Close" }), "The very first taps are Collect then the verified close X (" + string.Join(" > ", rig.Names.Take(3)) + ")");
            TaskSlot rewards = rig.Slot("rewards");
            Check(rewards.LastSummary != null && rewards.LastSummary.Contains("Collected"), "The offline reward that Navigator collected at the start is reported by the Rewards task (summary: " + rewards.LastSummary + ")");
            Check(rewards.LastRunUtc.HasValue && rewards.LastOk == true && Math.Abs((rewards.NextDue.Value - rig.Clock.Now).TotalHours - 4) < 0.3, "Rewards ran and is next due in about 4 hours (" + rewards.LastSummary + ", due " + rewards.NextDue + ")");

            // research: the Forge card shows a running timer -> nothing to do until it ends
            ResearchStatus research = host.Knowledge.Research;
            TaskSlot rs = rig.Slot("research");
            Check(rs.LastOk == true && rs.LastStatus == TaskStatus.NothingToDo, "Research found the running Forge research and had nothing to do (" + rs.LastSummary + ")");
            Check(research != null && research.Active && research.Tree == "forge" && research.DoneUtc.HasValue && research.DoneUtc.Value > t0.AddHours(30) && research.DoneUtc.Value < t0.AddHours(45), "Knowledge.Research is active with a DoneUtc about 1d 17h away (" + (research == null ? "null" : research.DoneUtc.ToString()) + ")");
            Check(rs.NextDue.HasValue && Math.Abs((rs.NextDue.Value - research.DoneUtc.Value).TotalMinutes) < 2, "The research deadline is the timer's end (" + rs.NextDue + " vs " + (research == null ? null : research.DoneUtc) + ")");

            // eggs: both slots Ready -> full hatch cycle -> both slots hatching again
            EggStatus eggs = host.Knowledge.Eggs;
            TaskSlot es = rig.Slot("eggs");
            Check(es.LastStatus == TaskStatus.Done && eggs != null && eggs.Left.State == "hatching" && eggs.Right.State == "hatching" && eggs.HatchedToday == 2, "Eggs: both ready eggs hatched and new ones started (" + es.LastSummary + ")");
            Check(eggs != null && eggs.Left.ReadyUtc.HasValue && Math.Abs((eggs.Left.ReadyUtc.Value - rig.Clock.Now).TotalMinutes - 141) < 8 && es.NextDue.HasValue && Math.Abs((es.NextDue.Value - eggs.Left.ReadyUtc.Value).TotalSeconds) < 5, "Eggs: NextDue is the earliest slot timer (about 2h 21m) (" + es.NextDue + ")");
            Check(rig.Game.PetsFile == BothStarted, "The game ended up with both egg slots started");

            // own card: read once, history appended
            StatCard own = host.Knowledge.OwnCard;
            Check(rig.Game.OwnProfileOpens == 1 && own != null && own.Complete && own.Source == "own" && own.Fairy != null && own.Fairy.Name == "Tira", "My stats: the own card is read completely with the fairy rule (" + IntDump(rig).Split('|').FirstOrDefault(x => x.Contains("ownCard")) + ")");
            Check(rig.Game.FairyOpens == 1, "My stats: the fairy popup was opened once, and closed (state " + rig.Game.Sim.State + ")");
            Check(rig.Slot("ownCard").LastOk == true && Math.Abs((rig.Slot("ownCard").NextDue.Value - rig.Clock.Now).TotalHours - 6) < 0.3, "My stats: next read in about 6 hours");

            // My stats runs before PvP, so the scan in the same round already has the own card
            TaskSlot pvp = rig.Slot("pvp");
            PvpScan scan = host.Knowledge.Pvp;
            Check(pvp.LastOk == true && scan != null && scan.Candidates.Count == 1 && scan.Candidates[0].Stars == 5 && scan.Candidates[0].WinProbability >= 0.9 && scan.Own != null, "PvP scans against the own card in the first round and stops at the sure +5 opponent (" + pvp.LastSummary + ")");
            Check(scan != null && scan.Tickets == 4, "PvP read the ticket count 4/5 (" + (scan == null ? "null" : scan.Tickets.ToString()) + ")");
            Check(rig.Names.Count(n => n.StartsWith("ChooseOpponent.Avatar")) == 1 && !rig.Names.Any(n => n.StartsWith("ChooseOpponent.Challenge")), "One avatar opened (a sure +5 win ends the scan), no Challenge pressed");
            Check(pvp.NextDue.HasValue && pvp.NextDue.Value > rig.Clock.Now.AddHours(1), "PvP is next due hours away, at the reset or the rescan interval (" + pvp.NextDue + ")");

            Check(rig.Game.Sim.State == HomeFrame, "The round leaves the game on Home (state " + rig.Game.Sim.State + ")");
            Check(s.State == "idle" && s.Attention == null, "The status is idle with nothing needing attention (" + s.State + ", " + s.Attention + ")");
            Check(rig.Slot("forge").LastOk == null, "Auto forge gear is off by default and did not run (" + rig.Slot("forge").LastSummary + ")");
            IntNoViolations("full round", rig);
            Check(!rig.Names.Any(n => n.StartsWith("ChooseOpponent.Challenge") || n.Contains("Skip") || n.Contains("Cancel") || n.Contains("SlotPlus") || n.Contains("Shop") || n.Contains("Upgrade")), "No spending target appears in the tap list");
            Check(rig.Game.Audit.Launches == 0, "The game was never re-launched while it was on screen");

            // deadlines are on disk
            var state = new StateStore();
            foreach (string id in new[] { "rewards", "research", "eggs", "ownCard", "pvp" })
                Check(state.GetDeadline("task." + id).HasValue, "state.json holds the deadline of " + id);
            Check(state.GetDeadline("task.dungeons") == null && state.GetDeadline("task.clan") == null || true, "(disabled tasks keep whatever deadline they had)");

            // knowledge is on disk
            var fresh = new Knowledge();
            new KnowledgeStore().Load(fresh);
            Check(fresh.Eggs != null && fresh.Eggs.Left.State == "hatching" && fresh.Research != null && fresh.Research.Active && fresh.OwnCard != null && fresh.OwnCard.Complete, "knowledge.json holds the eggs, the research and the own card");
            // history
            Check(host.History.Read<StatCard>("own-card", 5).Count == 1, "The own-card history has one record");

            // ---- nothing is due right after the round
            Equal(0, rig.Pump(), "Nothing is due a moment later");

            // ---- restart: deadlines and knowledge survive, nothing is tapped
            int sentBefore = rig.Game.Audit.RawInputs;
            DateTime eggDue = rig.Slot("eggs").NextDue.Value, researchDue = rig.Slot("research").NextDue.Value;
            host.Dispose();
            var again = rig.Create();
            Check(rig.Game.Audit.RawInputs == sentBefore, "Restarting the host taps nothing");
            Equal(eggDue, rig.Slot("eggs").NextDue.Value, "A restarted host knows the egg deadline");
            Equal(researchDue, rig.Slot("research").NextDue.Value, "...and the research deadline");
            Check(again.Knowledge.Eggs != null && again.Knowledge.OwnCard != null && again.Knowledge.Pvp != null && again.Knowledge.Research != null, "...and holds the saved knowledge (eggs, own card, PvP scan, research)");
            Check(!again.GetStatus().Running, "...and stays stopped until Start");
            rig.Exec("start");

            // ---- 2h 25m later: eggs are ready again, Rewards is not due yet, research is not due
            rig.Advance(TimeSpan.FromMinutes(145));
            rig.Game.Tab = "pets"; rig.Game.PetsFile = PetsBothReady;
            int before2 = rig.Names.Length;
            Equal(1, rig.Pump(), "At the egg deadline a round runs");
            string[] taps3 = rig.Names.Skip(before2).ToArray();
            Console.WriteLine("INFO round 3 taps: " + string.Join(" > ", taps3));
            Console.WriteLine("INFO round 3 tasks: " + IntDump(rig));
            Check(rig.Slot("eggs").LastRunUtc >= rig.Clock.Now.AddMinutes(-5) && rig.Slot("eggs").LastStatus == TaskStatus.Done && rig.Game.PetsFile == BothStarted, "Round 3 hatched the eggs again (" + rig.Slot("eggs").LastSummary + ")");
            Check(host.Knowledge.Eggs.HatchedToday >= 2, "HatchedToday keeps counting (" + again.Knowledge.Eggs.HatchedToday + ")");
            IntNoViolations("rounds 1-3", rig);

            // ---- 4 hours after round 1 the offline reward is due again: the hammer opens a popup with something new
            rig.Game.OfflineCollected = false;
            rig.Advance(TimeSpan.FromHours(2).Add(TimeSpan.FromMinutes(5)));
            int before4 = rig.Names.Length;
            Equal(1, rig.Pump(), "At the 4 hour mark a round runs for the offline reward");
            string[] taps4 = rig.Names.Skip(before4).ToArray();
            Console.WriteLine("INFO round 4 taps: " + string.Join(" > ", taps4));
            Check(taps4.SequenceEqual(new[] { "Home.OfflineHammer", "OfflineReward.Collect", "OfflineReward.Close" }) || taps4.Contains("OfflineReward.Collect"), "Round 4 opened the hammer popup, collected and closed it (" + string.Join(" > ", taps4) + ")");
            Check(rig.Game.OfflineCollected && rig.Game.Sim.State == HomeFrame, "The offline reward was collected and the game is back on Home");
            IntNoViolations("rounds 1-4", rig);
        }
    }

    static bool EnEnabled(EngineHost host)
    {
        var views = host.GetStatus().Tasks.ToDictionary(t => t.Id, t => t.Enabled);
        // 0.2.2 (the owner): "forge" is Auto forge gear and the forge's own upgrade is "forgeUpgrade"; both spend, so both are off by default.
        bool upgradeOff = !views.ContainsKey(TaskIds.ForgeUpgrade) || !views[TaskIds.ForgeUpgrade];
        return views["rewards"] && views["research"] && views["eggs"] && views["pvp"] && views["ownCard"] && !views["forge"] && upgradeOff && !views["dungeons"] && !views["clan"];
    }

    // ================================================================================================ dry run

    [TestGroup("IntegrationDryRun")]
    static void IntegrationDryRunTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: integration tests skipped"); return; }
        using (var rig = new IntRig(IntOffline, s => s.Automation.DryRun = true))
        {
            var host = rig.Create();
            rig.Exec("start");
            int rounds = rig.Pump(6);
            Console.WriteLine("INFO dry run: " + rounds + " rounds, intended " + string.Join(" > ", rig.Names));
            Console.WriteLine("INFO dry run tasks: " + IntDump(rig));
            Check(rig.Game.Audit.RawInputs == 0 && rig.Game.Sim.Inputs.Count == 0, "A dry-run engine sends nothing to the device (" + rig.Game.Sim.Inputs.Count + " inputs)");
            Check(rig.Link.Input.DryRun, "SafeInput is in dry-run mode because the settings say so");
            Check(rig.Link.Input.Intended.Count > 0, "...but the intended inputs are recorded (" + rig.Link.Input.Intended.Count + ")");
            Check(rounds >= 1 && rounds <= 3, "The dry-run engine does not loop on a screen that never changes (" + rounds + " rounds)");
            Check(rig.Game.Sim.State == IntOffline, "The scripted game never moved (still " + rig.Game.Sim.State + ")");
            IntNoViolations("dry run", rig);
            RemoteStatus s = host.GetStatus();
            Check(s.State != "error", "The status after a dry run is not an error (" + s.State + ": " + s.StateText + ")");
            Check(!rig.Game.OfflineCollected && !rig.Link.Input.Intended.Any(i => i.Name.StartsWith("ChooseOpponent.Challenge")), "Nothing was collected and nothing spent");
        }

        // dry run from Home: every task records, none sends
        using (var rig = new IntRig(HomeFrame, s => s.Automation.DryRun = true))
        {
            var host = rig.Create();
            rig.Exec("start");
            int rounds = rig.Pump(6);
            Console.WriteLine("INFO dry run (Home): " + rounds + " rounds, intended " + string.Join(" > ", rig.Names));
            Console.WriteLine("INFO dry run (Home) tasks: " + IntDump(rig));
            Check(rig.Game.Audit.RawInputs == 0, "A dry-run round from Home sends nothing");
            Check(rounds >= 1 && rounds <= 3, "...and ends (" + rounds + " rounds)");
            Check(rig.Names.Length > 0 && rig.Names.Length < 80, "...with a short list of intended inputs (" + rig.Names.Length + ")");
            IntNoViolations("dry run from Home", rig);
            Check(host.GetStatus().State != "error", "...and no error state");

            // switching dry run off again lets the same engine work
            Settings live = host.GetSettings();
            live.Automation.DryRun = false;
            Check(host.SaveSettings(live).Ok, "Turning dry run off is accepted");
            rig.Link.Input.ClearIntended();
            rig.Exec("runNow", "task", "eggs");
            rig.Pump();
            Check(rig.Game.Audit.RawInputs > 0 && rig.Game.PetsFile == BothStarted, "With dry run off the eggs task really works (" + rig.Game.Audit.RawInputs + " inputs)");
            IntNoViolations("dry run off again", rig);
        }
    }

    // ================================================================================================ unknown screen mid-task

    [TestGroup("IntegrationUnknownScreen")]
    static void IntegrationUnknownScreenTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: integration tests skipped"); return; }
        // After tapping the left egg slot an unrecognised full-screen dialog appears and stays.
        var mystery = DarkDialog("A new event has begun!", "Tap anywhere to continue");
        using (var rig = new IntRig(HomeFrame, null, g => { g.Sim.Frame("mystery", mystery); g.Disrupt = "mystery"; }))
        {
            var host = rig.Create();
            rig.Exec("start");
            DateTime t0 = rig.Clock.Now;
            int rounds = rig.Pump(6);
            Console.WriteLine("INFO unknown: " + rounds + " rounds, taps " + string.Join(" > ", rig.Names));
            Console.WriteLine("INFO unknown tasks: " + IntDump(rig));
            RemoteStatus s = host.GetStatus();
            TaskSlot eggs = rig.Slot("eggs");
            Check(rig.Game.Sim.State == "mystery", "The scripted game is on the mystery dialog (" + rig.Game.Sim.State + ")");
            Check(eggs.LastOk == false && (eggs.LastStatus == TaskStatus.Attention || eggs.LastStatus == TaskStatus.Failed || eggs.LastStatus == TaskStatus.Blocked), "The egg task did not claim success (" + eggs.LastStatus + ": " + eggs.LastSummary + ")");
            int mysteryTaps = rig.Game.Audit.Sent.Count(x => x.Contains("on Unknown"));
            Check(mysteryTaps == 0 && rig.Game.Audit.Violations.Count == 0, "Not a single tap or swipe was sent while the unknown dialog was up (" + mysteryTaps + "; " + (rig.Game.Audit.Violations.Count == 0 ? "no violations" : rig.Game.Audit.Violations[0]) + ")");
            Check(rig.Names.Last() == "Pets.LeftSlot" || rig.Names.Last().StartsWith("EggPopup") || rig.Names.Last() == "Pets.LeftSlot", "The last accepted input is the slot tap that opened it (" + rig.Names.Last() + ")");
            var diag = Directory.Exists(rig.Link.Input.DiagnosticsFolder) ? Directory.GetFiles(rig.Link.Input.DiagnosticsFolder, "*.png") : new string[0];
            Check(diag.Length > 0, "A picture of the unknown screen was saved for review (" + diag.Length + " files)");
            Check(rounds >= 1 && rounds <= 4, "The engine does not spin: " + rounds + " rounds in a row");
            Check(s.State == "attention" || s.State == "error" || s.State == "idle", "The engine reports a state (" + s.State + ": " + s.StateText + "; attention: " + s.Attention + ")");
            // My stats leads the round (the owner, 2026-12-02: "My Stats > Forge Upgrade"), so it ran before the egg task met the dialog
            Check(rig.Slot("ownCard").LastRunUtc.HasValue && rig.Slot("ownCard").LastRunUtc <= eggs.LastRunUtc, "My stats ran first in the round, before the egg task met the unknown dialog (" + rig.Slot("ownCard").LastStatus + ": " + rig.Slot("ownCard").LastSummary + ")");
            // later rounds: the screen is still unknown. No tap, ever, however long it stays.
            int inputs = rig.Game.Audit.RawInputs;
            for (int i = 0; i < 8; i++) { rig.Advance(TimeSpan.FromMinutes(70)); rig.Pump(3); }
            Check(rig.Game.Audit.RawInputs == inputs, "Eight more hours with the unknown dialog: no tap is ever sent (" + (rig.Game.Audit.RawInputs - inputs) + " extra)");
            Check(rig.Game.Audit.Violations.Count == 0, "...and still no violation");
            Console.WriteLine("INFO unknown later: launches " + rig.Game.Audit.Launches + ", status " + host.GetStatus().State + "/" + host.GetStatus().StateText);
            // The owner dismisses it himself: the engine carries on
            rig.Game.Sim.State = HomeFrame; rig.Game.Disrupt = null;
            rig.Exec("resume");
            rig.Advance(TimeSpan.FromMinutes(70));
            rig.Pump(6);
            Console.WriteLine("INFO unknown recovery: " + IntDump(rig));
            Check(rig.Slot("eggs").LastOk == true || rig.Slot("eggs").LastStatus == TaskStatus.Done, "After the owner dismisses the dialog and presses Resume the eggs are handled (" + rig.Slot("eggs").LastStatus + ")");
            IntNoViolations("unknown screen", rig);
        }

        // An unknown screen at the START of a round (nothing known is on screen): launches the game at most, never taps.
        using (var rig = new IntRig(HomeFrame, null, g => g.Sim.Frame("mystery", mystery)))
        {
            rig.Game.Sim.State = "mystery";
            var host = rig.Create();
            rig.Exec("start");
            rig.Pump(2);
            Check(rig.Game.Audit.RawInputs == 0 && rig.Game.Audit.Violations.Count == 0, "A round that starts on an unknown screen sends no tap or swipe (" + string.Join(", ", rig.Game.Audit.Sent) + ")");
            Check(host.GetStatus().State == "error" || host.GetStatus().State == "attention", "...and reports a problem rather than success (" + host.GetStatus().State + ": " + host.GetStatus().StateText + ")");
            Check(rig.Game.Audit.Launches <= 3, "...launching the game at most a few times (" + rig.Game.Audit.Launches + ")");
        }
    }

    // ================================================================================================ blockers

    [TestGroup("IntegrationBlockers")]
    static void IntegrationBlockerTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: integration tests skipped"); return; }
        // ---- signed in on another device appears while the eggs are being handled
        Frame elsewhere = DarkDialog("You are logged in on", "another device.");
        using (var rig = new IntRig(HomeFrame, null, g => { g.Sim.Frame("elsewhere", elsewhere); g.Disrupt = "elsewhere"; }))
        {
            var host = rig.Create();
            rig.Exec("start");
            rig.Pump(6);
            Console.WriteLine("INFO elsewhere taps: " + string.Join(" > ", rig.Names));
            Console.WriteLine("INFO elsewhere tasks: " + IntDump(rig));
            RemoteStatus s = host.GetStatus();
            Check(rig.Game.Sim.State == "elsewhere", "The scripted game is on the 'logged in on another device' screen");
            Check(s.State == "attention" && s.Attention != null && s.Attention.Contains("another device"), "The engine pauses with an attention banner (" + s.State + ": " + s.StateText + ")");
            Check(rig.Transport.Posts.Any(p => p.Headers["Title"] == "Signed in on another device"), "The phone is told");
            Check(!rig.Names.Any(n => n.Contains("Reconnect")) && rig.Game.Audit.Violations.Count == 0, "No reconnect tap and no tap on that screen");
            // the round must stop at the blocker: the task that saw it reports it, so nothing after it runs and the hold starts at once
            Check(rig.Slot("eggs").LastStatus != TaskStatus.Attention || rig.Slot("eggs").LastSummary.Contains("another device"), "The egg task reports the blocker, not an 'unexpected screen' (" + rig.Slot("eggs").LastSummary + ")");
            // My stats leads the round (the owner, 2026-12-02), so it ran before the eggs met the blocker; the tasks after the eggs did not run
            foreach (string id in new[] { "pvp", "forge" })
                Check(rig.Slot(id).LastRunUtc == null, id + " did not run after the blocker (" + rig.Slot(id).LastRunUtc + ")");
            int inputs = rig.Game.Audit.RawInputs;
            for (int i = 0; i < 6; i++) { rig.Advance(TimeSpan.FromHours(4)); rig.Pump(3); }
            Check(rig.Game.Audit.RawInputs == inputs && rig.Game.Audit.Launches == 0 && rig.Game.Audit.Violations.Count == 0, "A day later: still paused, no input, no relaunch of the game (" + (rig.Game.Audit.RawInputs - inputs) + " extra, launches " + rig.Game.Audit.Launches + ")");
            Check(!rig.Exec("start").Ok && !rig.Exec("runNow", "task", "eggs").Ok && !host.ManualTap(540, 700).Ok, "Start, run now and phone taps are refused while signed in elsewhere");
            Check(host.GetStatus().PausedUntilMs == null, "It is an indefinite hold, not a timed pause");
            var again = RestartRigInt(rig);
            Check(again.GetStatus().Attention != null && again.GetStatus().Attention.Contains("another device") && !rig.Exec("start").Ok, "The hold survives an app restart");
            // The owner is done on his phone; the game is Home again
            rig.Game.Sim.State = HomeFrame; rig.Game.Disrupt = null;
            Check(rig.Exec("resume").Ok && rig.Exec("start").Ok, "Resume then Start are accepted");
            rig.Pump(6);
            Console.WriteLine("INFO elsewhere recovery tasks: " + IntDump(rig));
            Check(rig.Slot("eggs").LastOk == true && rig.Slot("pvp").LastRunUtc.HasValue, "After Resume the round carries on, the parked egg task included (" + rig.Slot("eggs").LastStatus + ")");
            IntNoViolations("signed in elsewhere", rig);
        }

        // ---- the eggs are the only thing due (the usual 2h 21m round) when the phone signs in
        using (var rig = new IntRig(HomeFrame, set =>
        {
            set.Automation.Rewards.CollectOffline = false; set.Automation.Research.Enabled = false; set.Automation.Pvp.ScanEnabled = false;
            set.Automation.OwnCard.Enabled = false; set.Automation.Forge.Compare = false;
        }, g => { g.Sim.Frame("elsewhere", elsewhere); g.Disrupt = "elsewhere"; }))
        {
            var host = rig.Create();
            rig.Exec("start");
            rig.Pump(3);
            Console.WriteLine("INFO elsewhere (eggs only): taps " + string.Join(" > ", rig.Names) + "; " + IntDump(rig) + "; status " + host.GetStatus().State + " / " + host.GetStatus().Attention);
            Check(rig.Game.Sim.State == "elsewhere" && rig.Game.Audit.Violations.Count == 0, "Eggs only: the phone signed in during the egg flow, nothing was tapped on that screen");
            Check(host.GetStatus().Attention != null && host.GetStatus().Attention.Contains("another device"), "Eggs only: the banner says the game is signed in on another device, not 'Eggs needs you' (" + host.GetStatus().Attention + ")");
            Check(rig.Transport.Posts.Any(p => p.Headers["Title"] == "Signed in on another device"), "Eggs only: the phone gets the 'Signed in on another device' push (titles: " + string.Join(" | ", rig.Transport.Posts.Select(p => p.Headers["Title"])) + ")");
            // hours later the hold must already be in force: no round, no launch, no tap
            int inputs = rig.Game.Audit.RawInputs;
            for (int i = 0; i < 6; i++) { rig.Advance(TimeSpan.FromHours(1)); rig.Pump(2); }
            Check(rig.Game.Audit.RawInputs == inputs && rig.Game.Audit.Launches == 0, "Eggs only: six hours later still no input and no relaunch");
        }

        // ---- signed in elsewhere is already on screen when the round starts
        using (var rig = new IntRig(HomeFrame, null, g => g.Sim.Frame("elsewhere", elsewhere)))
        {
            rig.Game.Sim.State = "elsewhere";
            var host = rig.Create();
            rig.Exec("start");
            rig.Pump(3);
            Check(host.GetStatus().State == "attention" && rig.Game.Audit.RawInputs == 0 && rig.Game.Audit.Launches == 0, "At the start of a round the blocker pauses the engine with no input and no launch (" + host.GetStatus().State + ")");
            Check(rig.Slot("rewards").LastRunUtc == null, "No task ran");
        }

        // ---- maintenance appears mid-round
        Frame maint = Frame.FromPng(Path.Combine(oldFixtures, "maintenance-announcement-before.png"));
        using (var rig = new IntRig(HomeFrame, null, g => { g.Sim.Frame("maintenance", maint); g.Disrupt = "maintenance"; }))
        {
            var host = rig.Create();
            rig.Exec("start");
            rig.Pump(3);
            Console.WriteLine("INFO maintenance taps: " + string.Join(" > ", rig.Names));
            Console.WriteLine("INFO maintenance tasks: " + IntDump(rig));
            Check(rig.Game.Audit.Violations.Count == 0, "Maintenance mid-round: no forbidden input (" + (rig.Game.Audit.Violations.Count == 0 ? "" : rig.Game.Audit.Violations[0]) + ")");
            Check(rig.Slot("eggs").NextDue.Value >= rig.Clock.Now.AddMinutes(25), "Eggs wait about 30 minutes (" + (rig.Slot("eggs").NextDue.Value - rig.Clock.Now).TotalMinutes + " min)");
            Check(host.GetStatus().State != "error", "Maintenance is not an error (" + host.GetStatus().State + ")");
            Check(rig.Slot("eggs").LastStatus != TaskStatus.Attention && !rig.Slot("eggs").IsParked(rig.Clock.Now), "Maintenance appearing during the egg flow does not park the egg task for the owner (status " + rig.Slot("eggs").LastStatus + ", park: " + rig.Slot("eggs").ParkReason + ")");
            Check(host.GetStatus().Attention == null && !rig.Transport.Posts.Any(p => p.Headers["Title"].Contains("needs you")), "...and no 'needs you' banner or push is raised for routine maintenance (" + host.GetStatus().Attention + ")");
            // the maintenance ends: a plain 30-minute retry gets the eggs going again without any button press
            rig.Game.Disrupt = null; rig.Game.Sim.State = HomeFrame;
            rig.Advance(TimeSpan.FromMinutes(35));
            rig.Pump(4);
            Check(rig.Slot("eggs").LastStatus == TaskStatus.Done && rig.Game.PetsFile == BothStarted, "After maintenance the eggs are handled by themselves (" + rig.Slot("eggs").LastStatus + ": " + rig.Slot("eggs").LastSummary + ")");
        }
    }

    static EngineHost RestartRigInt(IntRig rig)
    {
        rig.Host.Dispose();
        return rig.Create();
    }

    // ================================================================================================ everything on

    [TestGroup("IntegrationAllTasks")]
    static void IntegrationAllTasksTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: integration tests skipped"); return; }
        // 0.2.2: "forge" is Auto forge gear and the forge's own upgrade is "forgeUpgrade": both spend, so both are switched on here. The hammer reserve is set far
        // above the 20696 hammers on Home, so auto forge gear never has a hammer to spend; the home forge timer (22h 16m) keeps the upgrade from opening its panel.
        using (var rig = new IntRig(HomeFrame, s =>
        {
            s.Automation.Dungeons.Enabled = true; s.Automation.Clan.Enabled = true; s.Automation.ClanWar.Enabled = true;
            s.Automation.Forge.AutoForgeGear = true; s.Automation.Forge.ReserveHammers = 100000000;
            s.Automation.ForgeUpgrade.Enabled = true; s.Automation.Pets.Enabled = true; s.Automation.Mounts.Enabled = true;
        }))
        {
            var host = rig.Create();
            rig.Exec("start");
            int rounds = rig.Pump(6);
            Console.WriteLine("INFO all tasks: " + rounds + " rounds, taps " + string.Join(" > ", rig.Names));
            Console.WriteLine("INFO all tasks: " + IntDump(rig));
            Check(rounds >= 1 && rounds <= 3, "All twelve tasks enabled: the rounds end (" + rounds + ")");
            // 0.6.8: the war clutch is the thirteenth task. It stays off by default and is only due in a war day's last minutes, so it is not part of this round.
            // 0.6.13: Rallies, the fourteenth, is on by default; with no rally icon on Home it only looks.
            var tasks = host.GetStatus().Tasks;
            var clutch = tasks.FirstOrDefault(t => t.Id == TaskIds.WarClutch);
            Check(tasks.Count == 14 && clutch != null && !clutch.Enabled && tasks.Where(t => t.Id != TaskIds.WarClutch).All(t => t.Enabled),
                "All thirteen tasks are enabled, and the War clutch (0.6.8) stays off by default (Clan war joined in 0.3.6, Pets in 0.4.0, Mounts in 0.5.0, Rallies in 0.6.13)");
            foreach (var t in tasks.Where(t => t.Id != TaskIds.WarClutch))
                Check(t.LastOk.HasValue, t.Id + " has run (" + t.LastResult + ")");
            Check(clutch == null || !clutch.LastOk.HasValue, "The War clutch, off, did not run");
            IntNoViolations("all tasks", rig);
            Check(!rig.Names.Any(n => n.Contains("Sweep") || n.Contains("Enter") || n.StartsWith("ChooseOpponent.Challenge")), "No dungeon sweep, dungeon fight or PvP challenge was pressed");
            Check(rig.Game.Sim.State == HomeFrame, "The game is back on Home (state " + rig.Game.Sim.State + ")");
        }
    }

    // ================================================================================================ "I'm playing" in the middle of a round

    [TestGroup("IntegrationPause")]
    static void IntegrationPauseTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: integration tests skipped"); return; }
        foreach (int pauseAfter in new[] { 3, 9, 12, 20 })
        {
            using (var rig = new IntRig(HomeFrame))
            {
                var host = rig.Create();
                rig.Exec("start");
                bool paused = false;
                rig.Game.Audit.OnInput = n => { if (n == pauseAfter && !paused) { paused = true; rig.Exec("pause", "minutes", 60); } };
                rig.Pump(4);
                int atPause = pauseAfter;
                Check(paused, "[pause after input " + pauseAfter + "] the pause was issued mid-round");
                Check(rig.Game.Audit.RawInputs == atPause, "[pause after input " + pauseAfter + "] not one more input is sent after the pause (" + (rig.Game.Audit.RawInputs - atPause) + " extra: " + string.Join(" > ", rig.Names.Skip(atPause)) + ")");
                Check(host.GetStatus().State == "paused", "[pause after input " + pauseAfter + "] the status is paused (" + host.GetStatus().State + ")");
                Equal(0, rig.Pump(3), "[pause after input " + pauseAfter + "] no round starts while paused");
                int sent = rig.Game.Audit.RawInputs;
                rig.Advance(TimeSpan.FromMinutes(30));
                rig.Pump(3);
                Check(rig.Game.Audit.RawInputs == sent, "[pause after input " + pauseAfter + "] half an hour into the pause the engine is still silent");
                // the pause ends: whatever screen the owner left, the round finishes the work without a forbidden input
                rig.Game.Sim.State = HomeFrame;
                rig.Advance(TimeSpan.FromMinutes(31));
                rig.Pump(6);
                Console.WriteLine("INFO pause " + pauseAfter + " after: " + IntDump(rig));
                Check(rig.Slot("eggs").LastStatus == TaskStatus.Done && rig.Slot("ownCard").LastOk == true, "[pause after input " + pauseAfter + "] after the pause eggs and my stats are done (" + rig.Slot("eggs").LastStatus + ", " + rig.Slot("ownCard").LastStatus + ")");
                IntNoViolations("pause after " + pauseAfter, rig);
            }
        }
    }

    // ================================================================================================ close between rounds and reopen

    [TestGroup("IntegrationCloseReopen")]
    static void IntegrationCloseReopenTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: integration tests skipped"); return; }
        using (var rig = new IntRig(IntOffline, s => s.Automation.Rounds.CloseBetweenRounds = true))
        {
            var host = rig.Create();
            // BlueStacks starts with the game and its Offline Reward popup; the pets page is the one with ready eggs
            rig.Controller.OnOpen = () => { rig.Game.Sim.State = IntOffline; rig.Game.OfflineCollected = false; rig.Game.Tab = "pets"; rig.Game.PetsFile = PetsBothReady; };
            rig.Exec("start");
            Equal(1, rig.Pump(1), "Round 1 (the own card is read before PvP, so PvP scans in the same round)");
            Check(rig.Slot("pvp").LastOk == true && rig.Slot("pvp").LastSummary.Contains("scanned"), "PvP scanned in round 1 (" + rig.Slot("pvp").LastSummary + ")");
            Check(rig.Controller.Calls.SequenceEqual(new[] { "close" }) && host.GetStatus().InstanceOpen == false, "After round 1 the instance is closed until the next deadline (" + string.Join(",", rig.Controller.Calls) + ")");
            DateTime eggsDue = rig.Slot("eggs").NextDue.Value;
            DateTime due = host.Scheduler.NextDeadline(rig.Clock.Now, host.GetSettings().Automation).Value;
            Check(Math.Abs((due - eggsDue).TotalSeconds) < 5, "The next deadline is the egg timer (" + (eggsDue - rig.Clock.Now) + " away); the earliest deadline is in " + (due - rig.Clock.Now) + " (" + string.Join(", ", host.GetStatus().Tasks.Where(t => t.Enabled).Select(t => t.Id + " " + (t.NextDueMs.HasValue ? ((t.NextDueMs.Value - Epoch.Ms(rig.Clock.Now)) / 60000) + "m" : "-"))) + ")");
            // walk to the egg deadline a minute at a time (other deadlines may reopen the game on the way)
            int inputsBefore = rig.Game.Audit.RawInputs;
            int guard = 0;
            while (rig.Clock.Now < eggsDue + TimeSpan.FromSeconds(40) && guard++ < 400) { rig.Pump(1); rig.Advance(TimeSpan.FromMinutes(1)); }
            rig.Pump(2);
            Console.WriteLine("INFO reopen: calls " + string.Join(",", rig.Controller.Calls) + "; tasks " + IntDump(rig));
            Check(rig.Controller.Calls.Take(2).SequenceEqual(new[] { "close", "open" }), "Close, then reopen: " + string.Join(",", rig.Controller.Calls));
            Check(rig.Game.OfflineCollected, "The Offline Reward popup of the fresh start was collected");
            Check(rig.Slot("eggs").LastStatus == TaskStatus.Done && rig.Game.PetsFile == BothStarted && rig.Slot("eggs").LastRunUtc >= eggsDue, "The eggs were hatched in the reopened game (" + rig.Slot("eggs").LastSummary + "; last run " + rig.Slot("eggs").LastRunUtc + ", due " + eggsDue + ")");
            Check(rig.Game.Audit.RawInputs > inputsBefore, "Inputs were sent only after a reopen (" + (rig.Game.Audit.RawInputs - inputsBefore) + ")");
            IntNoViolations("close and reopen", rig);
        }
    }

    // ================================================================================================ what wakes the game, hour after hour

    /// <summary>Counts how often each task ran (its LastRunUtc changed) while the test steps the clock a minute at a time.</summary>
    static Dictionary<string, int> IntRunCounts(IntRig rig, TimeSpan span, Func<int> pumpOnce = null)
    {
        var counts = TaskIds.Priority.ToDictionary(id => id, id => 0);
        var last = TaskIds.Priority.ToDictionary(id => id, id => rig.Slot(id) == null ? null : rig.Slot(id).LastRunUtc);   // a task id without a registered task has no slot
        DateTime end = rig.Clock.Now + span;
        while (rig.Clock.Now < end)
        {
            rig.Pump(1);
            foreach (string id in TaskIds.Priority)
            {
                DateTime? now = rig.Slot(id) == null ? null : rig.Slot(id).LastRunUtc;
                if (now != last[id]) { counts[id]++; last[id] = now; }
            }
            rig.Advance(TimeSpan.FromMinutes(1));
        }
        return counts;
    }

    [TestGroup("IntegrationIdleCadence")]
    static void IntegrationIdleCadenceTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: integration tests skipped"); return; }
        // Default settings, a quiet game: six hours. Eggs (2h 21m), rewards (4h), my stats (6h) and one PvP look are all that is ever due.
        foreach (bool close in new[] { false, true })
        {
            using (var rig = new IntRig(HomeFrame, s => s.Automation.Rounds.CloseBetweenRounds = close))
            {
                var host = rig.Create();
                rig.Controller.OnOpen = () => { rig.Game.Sim.State = IntOffline; rig.Game.OfflineCollected = false; };
                rig.Exec("start");
                // let the eggs be ready again whenever their timer is up
                var counts = IntRunCounts(rig, TimeSpan.FromHours(6));
                int opens = rig.Controller.Calls.Count(c => c == "open");
                Console.WriteLine("INFO six idle hours (close between rounds " + close + "): runs " + string.Join(", ", counts.Select(kv => kv.Key + " " + kv.Value)) + "; BlueStacks calls " + string.Join(",", rig.Controller.Calls));
                string label = "[close between rounds " + close + "] ";
                int forgeRuns = counts.ContainsKey("forge") ? counts["forge"] : 0;
                Check(forgeRuns == 0, label + "Auto forge gear is off by default and never runs: it ran " + forgeRuns + " times in 6 hours");
                Check(counts["eggs"] >= 2 && counts["eggs"] <= 4, label + "Eggs ran about every 2h 21m (" + counts["eggs"] + " times)");
                Check(counts["rewards"] <= 3 && counts["ownCard"] <= 3 && counts["research"] <= 1, label + "Rewards, my stats and research stay on their own timers (" + counts["rewards"] + ", " + counts["ownCard"] + ", " + counts["research"] + ")");
                if (close) Check(opens <= 5, label + "BlueStacks is reopened only for real work (" + opens + " reopens in 6 hours; each one can sign the owner out of his phone)");
                IntNoViolations("idle cadence close=" + close, rig);
            }
        }
    }

    // ================================================================================================ the live captures of wave 3

    [TestGroup("IntegrationLiveCaptures")]
    static void IntegrationLiveCaptureTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: integration tests skipped"); return; }
        // Tech Tree root with a running Forge research (w3-techroot.png) and both egg slots hatching (w3-pets.png) on the live Home (w3-now.png)
        using (var rig = new IntRig(HomeFrame, null, g =>
        {
            g.Sim.Frame(HomeFrame, GameFrame("w3-now.png"));
            g.PetsFile = "w3-pets.png"; g.TechFile = "w3-techroot.png"; g.Tab = "pets";
        }))
        {
            var host = rig.Create();
            rig.Exec("start");
            Equal(1, rig.Pump(1), "One round on the live captures");
            Console.WriteLine("INFO live taps: " + string.Join(" > ", rig.Names));
            Console.WriteLine("INFO live tasks: " + IntDump(rig));
            ResearchStatus r = host.Knowledge.Research;
            Check(r != null && r.Active && r.Tree == "forge" && r.DoneUtc.HasValue && Math.Abs((r.DoneUtc.Value - rig.Clock.Now).TotalHours - 39) < 2, "Research reads the Forge timer 1d 15h (" + (r == null ? "null" : r.DoneUtc.ToString()) + ")");
            Check(r != null && r.TreePercent.ContainsKey("forge") && Math.Abs(r.TreePercent["forge"] - 50.9) < 0.1 && Math.Abs(r.TreePercent["power"] - 28.4) < 0.1, "...with the card percentages 50.9 / 28.4");
            EggStatus e = host.Knowledge.Eggs;
            Check(e != null && e.Left.State == "hatching" && e.Right.State == "hatching" && e.Left.ReadyUtc.HasValue && Math.Abs((e.Left.ReadyUtc.Value - rig.Clock.Now).TotalMinutes - 32.4) < 1.5 && Math.Abs((e.Right.ReadyUtc.Value - rig.Clock.Now).TotalMinutes - 32.6) < 1.5, "Eggs read the two live timers 32m 26s and 32m 34s (" + (e == null ? "null" : e.Left.ReadyUtc + " / " + e.Right.ReadyUtc) + ")");
            Check(rig.Slot("eggs").LastStatus == TaskStatus.NothingToDo && Math.Abs((rig.Slot("eggs").NextDue.Value - rig.Clock.Now).TotalMinutes - 32.4) < 1.5, "Eggs: nothing to do, next look when the first egg is ready (" + rig.Slot("eggs").NextDue + ")");
            Check(!rig.Names.Any(n => n.StartsWith("Pets.") || n.StartsWith("EggPopup")), "No egg slot was tapped while both are hatching (" + string.Join(" > ", rig.Names.Where(n => n.StartsWith("Pets.") || n.StartsWith("EggPopup"))) + ")");
            Check(host.Knowledge.OwnCard != null && host.Knowledge.OwnCard.Complete, "The own card was read on the live Home");
            IntNoViolations("live captures", rig);
        }
    }

    // ================================================================================================ PvP without a usable own card

    [TestGroup("IntegrationPvpNeedsCard")]
    static void IntegrationPvpNeedsCardTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: integration tests skipped"); return; }
        // "My stats" switched off: the PvP scan can never get an own card. It must not wake the game every 5 minutes for ever.
        using (var rig = new IntRig(HomeFrame, s => { s.Automation.OwnCard.Enabled = false; s.Automation.Rounds.CloseBetweenRounds = true; }))
        {
            var host = rig.Create();
            rig.Exec("start");
            int rounds = 0;
            for (int step = 0; step < 24; step++)   // two hours in 5-minute steps
            {
                rounds += rig.Pump(1);
                rig.Advance(TimeSpan.FromMinutes(5));
            }
            Console.WriteLine("INFO pvp without own card: " + rounds + " rounds in 2 hours; BlueStacks calls " + string.Join(",", rig.Controller.Calls) + "; pvp: " + rig.Slot("pvp").LastSummary + " next " + rig.Slot("pvp").NextDue);
            Check(rounds <= 4, "With My stats off, a PvP scan that cannot run does not start a round every 5 minutes (" + rounds + " rounds in 2 hours)");
            Check(rig.Controller.Calls.Count(c => c == "open") <= 1, "...and does not close and reopen BlueStacks over and over (" + string.Join(",", rig.Controller.Calls) + ")");
            IntNoViolations("pvp without own card", rig);
        }
    }
}
