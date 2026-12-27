using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tree;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    // =====================================================================================================
    // Wave 3 contract (2026-11-05). Shared by Tasks (implements), Engine (schedules and publishes) and App
    // (displays). Keep these names and signatures stable; ADD members freely, never rename or remove one.
    // =====================================================================================================

    /// <summary>Task ids, in the round's priority order (DESIGN §8).</summary>
    public static class TaskIds
    {
        public const string Rewards = "rewards", Research = "research", Eggs = "eggs", Dungeons = "dungeons",
            Pvp = "pvp", OwnCard = "ownCard", Forge = "forge", Clan = "clan", ForgeUpgrade = "forgeUpgrade", ClanWar = "clanWar", Pets = "pets", Mounts = "mounts",
            // Taught routines (0.6.0): last, and due only while the owner has queued routines on the Teach tab (never on a schedule).
            Taught = "taught",
            // The war clutch (0.6.8): right after My stats, because it only has the last minutes of a war day.
            WarClutch = "warClutch",
            // Clan rallies (0.6.13): right after the war clutch, because a rally is open for a few minutes only.
            Rallies = "rallies";
        // The own stat card comes before everything that needs it (PvP odds, the forge upgrade's and Auto forge gear's Equip/Sell, the pet and mount picks), so
        // the first round has it. The owner (2026-12-23): "I want my stats to always be the number one priority", so it also goes before the war clutch and the
        // rallies (it takes about a minute). Then, of the tasks without a clock, the forge upgrade (2026-12-02: "My Stats > Forge Upgrade").
        public static readonly string[] Priority = { OwnCard, WarClutch, Rallies, ForgeUpgrade, Rewards, Research, Eggs, Pets, Mounts, Dungeons, Pvp, Forge, Clan, ClanWar, Taught };

        public static string DisplayName(string id)
        {
            switch (id)
            {
                case Rewards: return "Offline rewards";
                case Research: return "Research";
                case Eggs: return "Eggs";
                case Dungeons: return "Dungeons";
                case Pvp: return "PvP scan";
                case OwnCard: return "My stats";
                case Forge: return "Auto forge gear";
                case ForgeUpgrade: return "Forge upgrade";
                case Clan: return "Clan activity";
                case ClanWar: return "Clan war";
                case Pets: return "Pets";
                case Mounts: return "Mounts";
                case Taught: return "Taught routines";
                case WarClutch: return "War clutch";
                case Rallies: return "Rallies";
                default: return id ?? "";
            }
        }
    }

    public enum TaskStatus
    {
        /// <summary>Did its work (started an egg, started research, swept keys, scanned...).</summary>
        Done,
        /// <summary>Looked and there was nothing to do (eggs still hatching, no keys...).</summary>
        NothingToDo,
        /// <summary>A known blocker stopped it (Navigator blocker, maintenance, battle running). Retry later.</summary>
        Blocked,
        /// <summary>SafeInput refused an input (unknown screen, failed verifier, forbidden zone, gem risk). Retry with backoff.</summary>
        Refused,
        /// <summary>Something unexpected went wrong (exception, reader could not read). Retry with backoff.</summary>
        Failed,
        /// <summary>the owner must act (no eggs left, a screen AA has never seen, a maxed focus node...). Shown as a red banner.</summary>
        Attention
    }

    /// <summary>What a task run produced. Use the factory helpers.</summary>
    public sealed class TaskOutcome
    {
        public TaskStatus Status;
        /// <summary>One line for the dashboard and log ("Started Belt Level Up III (17h 55m)").</summary>
        public string Summary = "";
        /// <summary>When this task wants to run again (an egg timer, research end, next 00:00 UTC). Null = the scheduler's
        /// recheck/backoff interval.</summary>
        public DateTime? NextDueUtc;
        /// <summary>Text for the attention banner (Status == Attention, or anything the owner should know).</summary>
        public string Attention;
        /// <summary>The navigator blocker, when one stopped the task.</summary>
        public Blocker Blocker;
        /// <summary>Abort the rest of the round (logged in elsewhere, maintenance, connection lost, game not running).</summary>
        public bool StopRound;
        /// <summary>The refusal or failure detail (InputResult.ToString(), exception message), for the log.</summary>
        public string Detail;
        /// <summary>Saved diagnostic frame, when one was written.</summary>
        public string DiagnosticFile;
        /// <summary>The emulator connection died during the run (a DeviceException). The engine drops the link so the next round reconnects. Added in wave 4.</summary>
        public bool ConnectionLost;
        /// <summary>
        /// A forged-item popup was left on screen for the user to decide ("Plasma Bow: the estimate cannot tell whether it is stronger").
        /// The game cannot reach Home until the user taps Sell or Equip, so the engine shows this in the attention banner, pushes it once
        /// per item, keeps BlueStacks open and does not re-decide an unchanged popup. Null when nothing was left. Added in the 0.3.0 review.
        /// </summary>
        public string LeftForUser;
        /// <summary>
        /// The popup in <see cref="LeftForUser"/> was left while the own stat card was not a fresh, complete read (only the estimate an Equip
        /// left, older than the refresh interval, or the power changed since): a fresh My stats read may decide it. My stats cannot run under the
        /// popup, so the engine restarts the game (the game keeps the item waiting on the anvil), reads My stats, and the item is decided then
        /// (live 2026-12-07: a Void Necklace waited from 23:03 to the morning, "the own stat card is older than 7 hours"). Added in 0.6.18.
        /// </summary>
        public bool LeftForStats;
        /// <summary>No popup is blocking Home. Read My stats before trying to forge again.</summary>
        public bool WaitForCard;
        /// <summary>
        /// The <see cref="NextDueUtc"/> is the task's own short watch (0.6.13: the rally task's look when the joined rally ends), not a game timer the player
        /// waits for: the scheduler adds no random wait to it, and lets it come as soon as 5 s after the run (not 60). Added in 0.6.13.
        /// </summary>
        public bool NoRandomWait;
        /// <summary>
        /// The <see cref="NextDueUtc"/> is only a look while the game is open anyway (0.6.13: the rally task's recheck with no rally joined): it never
        /// reopens BlueStacks, never keeps it open between rounds, and is not the next round's deadline (<see cref="Engine.Scheduler.NextDeadline"/>).
        /// The task still runs in the next round that happens. Reopening BlueStacks can sign the owner out of the game on his phone.
        /// </summary>
        public bool WatchOnly;

        public bool Ok { get { return Status == TaskStatus.Done || Status == TaskStatus.NothingToDo; } }

        public static TaskOutcome Done(string summary, DateTime? nextDueUtc = null) { return new TaskOutcome { Status = TaskStatus.Done, Summary = summary ?? "", NextDueUtc = nextDueUtc }; }
        public static TaskOutcome Nothing(string summary, DateTime? nextDueUtc = null) { return new TaskOutcome { Status = TaskStatus.NothingToDo, Summary = summary ?? "", NextDueUtc = nextDueUtc }; }
        public static TaskOutcome Fail(string summary, string detail = null) { return new TaskOutcome { Status = TaskStatus.Failed, Summary = summary ?? "", Detail = detail }; }
        public static TaskOutcome NeedsOwner(string attention, DateTime? nextDueUtc = null) { return new TaskOutcome { Status = TaskStatus.Attention, Summary = attention ?? "", Attention = attention, NextDueUtc = nextDueUtc }; }

        public static TaskOutcome Refused(InputResult r, string summary = null)
        {
            return new TaskOutcome
            {
                Status = TaskStatus.Refused, Summary = summary ?? ("Refused: " + (r == null ? "?" : r.Reason)),
                Detail = r == null ? null : r.ToString(), DiagnosticFile = r == null ? null : r.DiagnosticFile
            };
        }

        public static TaskOutcome FromNav(NavResult nav, string summary = null)
        {
            bool stop = nav != null && (nav.Blocker == Blocker.LoggedInElsewhere || nav.Blocker == Blocker.Maintenance ||
                nav.Blocker == Blocker.ConnectionLost || nav.Blocker == Blocker.Landscape || nav.Blocker == Blocker.UpdateRequired);
            var o = new TaskOutcome
            {
                Status = nav != null && nav.Refusal != null ? TaskStatus.Refused : TaskStatus.Blocked,
                Summary = summary ?? ("Could not reach the screen: " + (nav == null ? "?" : nav.ToString())),
                Blocker = nav == null ? Blocker.None : nav.Blocker, StopRound = stop,
                Detail = nav == null ? null : nav.ToString(),
                DiagnosticFile = nav != null && nav.Refusal != null ? nav.Refusal.DiagnosticFile : null
            };
            if (o.Blocker == Blocker.LoggedInElsewhere)
            {
                o.Status = TaskStatus.Attention;
                o.Attention = "The game is signed in on another device. Anvil Aide paused and will not reconnect.";
            }
            return o;
        }
    }

    /// <summary>One automated chore. Implementations are stateless between runs except through <see cref="TaskContext.Knowledge"/>.</summary>
    public interface ITask
    {
        /// <summary>One of <see cref="TaskIds"/>.</summary>
        string Id { get; }
        string Name { get; }
        /// <summary>Whether the user turned this task on.</summary>
        bool IsEnabled(AutomationSettings settings);
        /// <summary>
        /// Runs once on the engine thread. May tap only through <see cref="TaskContext.Input"/> / <see cref="TaskContext.Nav"/>,
        /// passing <see cref="Id"/> as the task name. Must honour <see cref="TaskContext.Cancel"/> between steps, must never
        /// throw for game-state reasons (return an outcome instead), and must leave the game on a known screen when it can
        /// (ideally Home).
        /// </summary>
        TaskOutcome Run(TaskContext ctx);
    }

    /// <summary>Append-only history files under Paths.Data\history (pvp-fights.jsonl, own-card.jsonl, gear.jsonl, clan\...).</summary>
    public interface IHistory
    {
        /// <summary>Appends one JSON line to history\&lt;name&gt;.jsonl (name may contain a sub-folder, e.g. "clan/2026-11").</summary>
        void Append(string name, object record);
        /// <summary>Reads back the newest <paramref name="max"/> records of a file (oldest first).</summary>
        IList<T> Read<T>(string name, int max);
    }

    /// <summary>Everything a task may use. Built by the engine for each run.</summary>
    public sealed class TaskContext
    {
        /// <summary>The ONLY input path. Task name = the task's Id.</summary>
        public SafeInput Input;
        public Navigator Nav;
        public IOcr Ocr;
        public IClock Clock = SystemClock.Instance;
        /// <summary>A snapshot of the settings for this run (do not mutate).</summary>
        public AutomationSettings Settings = new AutomationSettings();
        /// <summary>Shared results the dashboard/phone show; tasks publish into it.</summary>
        public Knowledge Knowledge = new Knowledge();
        public IHistory History;
        public CancellationToken Cancel = CancellationToken.None;
        /// <summary>The engine's walk to Home at the start of the round already collected the offline reward popup (so the Rewards task reports it). Added in wave 4.</summary>
        public bool OfflineRewardCollectedOnStart;
        /// <summary>
        /// A fresh run was asked for: "Run now" on the desktop or the phone, or the engine saw the home screen's power change (new gear).
        /// Tasks skip their "still fresh" shortcuts when this is set (the owner, 2026-11-05: Run now on My stats after equipping new gear
        /// answered "fresh, read 4h 10m ago" instead of reading the new stats).
        /// </summary>
        public bool Forced;
        /// <summary>
        /// Asked by long runs before every spending tap (Auto forge gear's anvil and Sell/Equip): false when the user pressed Stop,
        /// switched the chore off, or the engine wants the round to end. Null means "carry on". Set by the engine; tests may set it.
        /// (0.3.0 review: a forge run of up to HammersPerRun items kept going after Stop or switching Auto forge gear off.)
        /// </summary>
        public Func<bool> ShouldContinue;
        /// <summary>
        /// The engine found a forged-item popup on screen at the start of a round (Blocker.NeedsDecision) and hands it to the Forge task:
        /// deal with that popup only and return, without starting the anvil loop (the regular, scheduled run does the forging).
        /// </summary>
        public bool PopupOnly;
        /// <summary>(level "info"/"warn"/"error", message). Never null when the engine builds the context.</summary>
        public Action<string, string> Log = (level, message) => { };
        /// <summary>Folder for task-owned files (tree maps, scroll calibration): Paths.Data\tasks.</summary>
        public string DataFolder;
        /// <summary>Waits <c>ms</c> milliseconds (tests pass a no-op or a fake clock advance).</summary>
        public Action<int> Sleep = ms => Thread.Sleep(ms);
        /// <summary>
        /// Waits even after a stop request (<see cref="Sleep"/> returns at once then). Only <see cref="TaskHelpers.Finishing"/> uses it, for the one step that
        /// must not be left half done (0.6.8: the Equip after a Remove). Null: <see cref="Thread.Sleep(int)"/>; tests pass their no-op.
        /// </summary>
        public Action<int> SleepIgnoringCancel;

        public void Info(string message) { if (Log != null) Log("info", message); }
        public void Warn(string message) { if (Log != null) Log("warn", message); }

        /// <summary>False once the run should stop: cancelled (pause, shutdown) or <see cref="ShouldContinue"/> says no.</summary>
        public bool Continue { get { return !Cancel.IsCancellationRequested && (ShouldContinue == null || ShouldContinue()); } }
    }

    // ================================================================ shared results ("knowledge")

    public sealed class EggSlotState
    {
        /// <summary>"hatching", "ready", "empty", "locked" or "unknown".</summary>
        public string State = "unknown";
        public DateTime? ReadyUtc;
        public string Label = "";
    }

    public sealed class EggStatus
    {
        public DateTime ObservedUtc;
        /// <summary>The leftmost and the rightmost slot (kept for older readers of the saved knowledge; <see cref="Slots"/> has every slot).</summary>
        public EggSlotState Left = new EggSlotState();
        public EggSlotState Right = new EggSlotState();
        /// <summary>Every egg slot, left to right (0.6.19: two, or three once the third is unlocked); null in knowledge saved before 0.6.19.</summary>
        public List<EggSlotState> Slots;

        /// <summary>Every slot known: <see cref="Slots"/>, or Left and Right from knowledge saved before 0.6.19.</summary>
        public List<EggSlotState> AllSlots() { return Slots != null && Slots.Count > 0 ? Slots : new List<EggSlotState> { Left, Right }; }
        /// <summary>The empty-slot popup offered no egg.</summary>
        public bool NoEggs;
        /// <summary>When an empty slot last offered no egg (added by tasks-core): the answer stands for a few hours before AA asks again.</summary>
        public DateTime? NoEggsCheckedUtc;
        public int HatchedToday;

        // ---- 0.6.1: the egg lined up for a war day (EggOptions.LineUpForWar). The egg in this slot is kept unhatched until the day starts.
        /// <summary>The slot, counted from 0 at the left; -1 when no egg is lined up or the slot was not seen.</summary>
        public int LinedUpSide = -1;
        /// <summary>How many slots the row had when <see cref="LinedUpSide"/> was noted (0.6.19; 0 in knowledge saved before it, which had two).</summary>
        public int LinedUpSlotCount;
        /// <summary>"Legendary".</summary>
        public string LinedUpRarity;
        /// <summary>When the war day it waits for starts.</summary>
        public DateTime? LinedUpForUtc;
        /// <summary>That war day (1..6).</summary>
        public int LinedUpDay;
        /// <summary>The hatch time each rarity's egg popup last showed, in minutes ("Legendary" -> 252): the line-up's estimate of how long the rarest egg takes.</summary>
        public Dictionary<string, double> HatchMinutes = new Dictionary<string, double>();
        /// <summary>The rarest and the lowest egg the Pets list last offered ("Legendary", "Common"); null when not looked at.</summary>
        public string RarestSeen, LowestSeen;
        /// <summary>When the rarest egg's popup was last read (the line-up looks again after a day).</summary>
        public DateTime? RarestSeenUtc;
        /// <summary>One line on the plan for the Dashboard ("Holding the Legendary egg for war day 3, which starts in 5h."); "" when there is none.</summary>
        public string Plan = "";

        // ---- 0.6.5: the egg stock kept for the war's egg days (EggOptions.ReserveForWar).
        /// <summary>When the Pets list's eggs were last counted; null when never.</summary>
        public DateTime? StockCountedUtc;
        /// <summary>The unstarted eggs in the Pets list by rarity ("Epic" -> 20), as counted and less the eggs started since.</summary>
        public Dictionary<string, int> StockCounts = new Dictionary<string, int>();
        /// <summary>Eggs whose colour was not one AA knows: counted at the rarity of the next known egg after them in the list (the list is rarest first).</summary>
        public int StockUnknown;
        /// <summary>False when the count stopped before the end of the list: the stock is then at least what was counted.</summary>
        public bool StockComplete;
        /// <summary>The hatching the stock holds, in minutes (every egg's hatch time added up).</summary>
        public double StockMinutes;
        /// <summary>The hatching kept back for the coming egg days, in minutes; 0 when the reserve is off.</summary>
        public double ReserveMinutes;
        /// <summary>The Dashboard's line on the stock and what is kept back and why; "" when the reserve is off.</summary>
        public string Reserve = "";
    }

    public sealed class ResearchStatus
    {
        public DateTime ObservedUtc;
        /// <summary>A research is running (a tree card shows a green timer).</summary>
        public bool Active;
        /// <summary>Tree id of the running research, when known.</summary>
        public string Tree;
        /// <summary>Panel title of the running/last started node ("Belt Level Up III"), when known.</summary>
        public string Node;
        public DateTime? DoneUtc;
        /// <summary>Tree id → completion percent from the root cards.</summary>
        public Dictionary<string, double> TreePercent = new Dictionary<string, double>();
        /// <summary>What the planner wants next and why ("Sweep 2/5: Belt Level Up III").</summary>
        public string Plan;
        public string Note;

        // ---- the research lined up for a war day (ResearchOptions.LineUpForWar). The finished research is kept unclaimed until the day starts.
        /// <summary>When the war day a finished research waits for starts; null when none waits.</summary>
        public DateTime? HeldForUtc;
        /// <summary>That war day (1..6).</summary>
        public int HeldDay;
        /// <summary>How long the last research Anvil Aide started takes, in minutes (its Research button's time); 0 when not seen. The line-up's estimate of the next one.</summary>
        public double LastLengthMinutes;
        /// <summary>The heavy research reserved for the next war day that scores finished research; null when none is (ResearchWarPlan.Decide).</summary>
        public ResearchLineUp LineUp;
    }

    /// <summary>
    /// The research Anvil Aide reserves for a war day that scores finished research (the owner, 2026-12-01: "line up a heavy research (like rank 5) so it's
    /// ready at the start of the war day where tech research is rewarded"). The highest tier that fits is chosen, because the day scores a finished tier
    /// V node far above a tier I one; shorter research runs first only while it ends before <see cref="StartByUtc"/>.
    /// </summary>
    public sealed class ResearchLineUp
    {
        /// <summary>The war day (1..6) and when it starts and ends (UTC).</summary>
        public int Day;
        public DateTime DayStartUtc;
        /// <summary>The reserved node: tree id, map id, name and tier (0 = "I" .. 5 = "VI").</summary>
        public string Tree;
        public string NodeId;
        public string Name;
        public int Tier;
        /// <summary>What finishing it scores on that day ("Finish Tech Tree V Upgrade"), from the clan war reading; 0 when not read.</summary>
        public double Points;
        /// <summary>Its research time in minutes, as seen on its panel.</summary>
        public double LengthMinutes;
        /// <summary>The latest start that still has it finished as the day begins; research started before it must end by then.</summary>
        public DateTime StartByUtc;
        /// <summary>It was started (it runs, or it finished and waits for the day).</summary>
        public bool Started;
        /// <summary>When it was started (UTC), when <see cref="Started"/>.</summary>
        public DateTime? StartedUtc;
    }

    public sealed class PvpCandidate
    {
        public int Row;
        public StatCard Card;
        public int Stars;
        public OddsResult Odds;
        public double WinProbability;
        public double WinLow, WinHigh;
        public double ExpectedStars;
        public bool Recommended;
    }

    public sealed class PvpScan
    {
        public DateTime ScannedUtc;
        public StatCard Own;
        public List<PvpCandidate> Candidates = new List<PvpCandidate>();
        public int Tickets = -1;
        public int Rank = -1;
        public string Note;
    }

    public sealed class GearCompare
    {
        public DateTime CapturedUtc;
        public ItemCard Equipped;
        public ItemCard New;
        public ItemDeltaResult Delta;
        /// <summary>"better", "worse", "mixed" or "unknown".</summary>
        public string Verdict = "unknown";
        /// <summary>"left for the owner", "equipped", "sold".</summary>
        public string Decision = "left for the owner";
        /// <summary>Why Auto forge gear decided as it did (GearPolicy's reason, or why it left the popup). Null when nothing was decided (passive watch).</summary>
        public string Reason;
        /// <summary>True when the owner opened it himself (passive watch).</summary>
        public bool Passive;
        /// <summary>
        /// What the owner said he kept on the Gear page (0.4.1): "new" (he equipped the forged item; My stats is then estimated from the comparison) or
        /// "equipped" (he kept his old item; nothing changes). Null until he answers.
        /// </summary>
        public string Kept;
        public DateTime? KeptUtc;
        /// <summary>The own card before "new" was chosen, so switching the answer back restores it.</summary>
        public StatCard OwnCardBeforeKept;
    }

    public sealed class ClanMember
    {
        public string Name;
        public string Role;
        public double Power;
        /// <summary>As shown ("Online", "15m ago", "2d ago").</summary>
        public string LastActiveText;
        /// <summary>Best estimate of the last time the member was active (scan time minus age; min over snapshots).</summary>
        public DateTime? LastSeenUtc;
    }

    public sealed class ClanSnapshot
    {
        public DateTime ScannedUtc;
        public string ClanName;
        public List<ClanMember> Members = new List<ClanMember>();
        public string Note;
    }

    // ================================================================ the clan war (0.3.6): what the "Clan war" task read from the clan page's War tab

    /// <summary>One row of a war action list ("Finish Tech Tree II Upgrade", +9,000).</summary>
    public sealed class ClanWarAction
    {
        public string Name;
        /// <summary>The points ("+9,000"); 0 when <see cref="Variable"/> (the row shows a dash) or not read.</summary>
        public long Points;
        /// <summary>The row shows a dash: the points depend on the result (a clan fight).</summary>
        public bool Variable;
        /// <summary>The row asks for gems ("Spend 1 Gem on Forge"). Anvil Aide never does it.</summary>
        public bool Gem;

        /// <summary>True for an objective that is about spending gems.</summary>
        public static bool IsGemAction(string name)
        {
            return !string.IsNullOrEmpty(name) && System.Text.RegularExpressions.Regex.IsMatch(name, @"\b(gems?|diamonds?)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
    }

    /// <summary>One day of the war: its worth, who won it and its objectives.</summary>
    public sealed class ClanWarDay
    {
        public int Day;
        /// <summary>What the day is worth in war points ("Winning Points"); -1 when not read.</summary>
        public long WinningPoints = -1;
        /// <summary>The winner's clan tag as the table shows it; empty while the day has no winner.</summary>
        public string Winner = "";
        public bool WonByUs;
        public bool HasMvp;
        /// <summary>The day's Result line ("[HOLD] 461,959 vs 0 [ASHEN]") was read: the day is over.</summary>
        public bool HasResult;
        public double ResultOurPoints, ResultTheirPoints;
        /// <summary>The objectives of the day, in the game's order. Empty when they were not read yet.</summary>
        public List<ClanWarAction> Actions = new List<ClanWarAction>();
        /// <summary>The list is complete: the end of the scrolling list was seen.</summary>
        public bool ActionsComplete;
        /// <summary>When the objectives were read (they do not change, so a day read once is not read again until the war is over).</summary>
        public DateTime? ActionsReadUtc;
    }

    public sealed class ClanWarReward
    {
        /// <summary>"hammers", "tickets", "eggshells", "potions", "keys", "vials" (by icon order), or "reward N".</summary>
        public string Name;
        public double Amount;
    }

    public sealed class ClanWarClan
    {
        public string Tag = "", Name = "", Tier = "";
        public int Server;
        public double Score;
    }

    /// <summary>Everything the Clan war task read in one visit to the War tab. Published whole; never changed after it is set.</summary>
    public sealed class ClanWarSnapshot
    {
        public DateTime ReadUtc;
        /// <summary>
        /// A war page was on screen (a running war, or its Final Result: see <see cref="Ended"/>). False: no war page (or not in a clan); the other fields are
        /// what was known before.
        /// </summary>
        public bool InWar;
        public string Note;
        public int Day;
        public ClanWarClan Ours = new ClanWarClan(), Theirs = new ClanWarClan();
        public string Mvp = "";
        /// <summary>When the current day ends (the read time plus the time left shown on the page); null when not read.</summary>
        public DateTime? DayEndsUtc;
        /// <summary>The current day's objectives with their points (read from the page's own list).</summary>
        public List<ClanWarAction> TodayActions = new List<ClanWarAction>();
        public bool TodayComplete;
        public List<ClanWarDay> Days = new List<ClanWarDay>();
        /// <summary>Days won so far, counted from the Winner column of Days &amp; Results.</summary>
        public int OurDaysWon, TheirDaysWon;
        public double RewardsTotalPoints = -1;
        /// <summary>"winning", "losing" (during the war), "won", "lost" (after it) or "" (not read).</summary>
        public string Outlook = "";
        /// <summary>What the rewards popup pays if the war ended now (after the war: what it paid).</summary>
        public List<ClanWarReward> Rewards = new List<ClanWarReward>();
        /// <summary>When the rewards can be collected (read time plus "Collect in"); null when no timer was shown.</summary>
        public DateTime? CollectUtc;
        public bool CollectReady;
        /// <summary>
        /// The last time the task tried to read the war, and why that try failed (null when it worked). A failed try keeps everything above as it
        /// was read at <see cref="ReadUtc"/>, so the War tab can say the reading is old instead of showing a past day as today (0.3.10).
        /// </summary>
        public DateTime? LastTryUtc;
        public string LastProblem;

        // ---- after the war (0.3.12, live 2026-11-16): the War tab shows the Final Result from the end of the last day until the next war begins

        /// <summary>The war is over: the page showed its Final Result. <see cref="InWar"/> stays true (a war page was read); <see cref="Day"/> is the last day.</summary>
        public bool Ended;
        /// <summary>Who won (only when <see cref="Ended"/>): true for us, false for them, null when not read.</summary>
        public bool? WonByUs;
        /// <summary>The final war points ("13 : 0"); -1 when not read.</summary>
        public int FinalOurs = -1, FinalTheirs = -1;
        /// <summary>The tier points the result earned ("+5 Tier Points"); null when not read.</summary>
        public int? TierPoints;
        /// <summary>When the next war begins (read time plus "Next War begins in"); null when not read.</summary>
        public DateTime? NextWarUtc;
        /// <summary>The rewards popup said "Rewards collected!" (this war's rewards have been taken).</summary>
        public bool RewardsCollected;

        // ---- collecting the rewards (0.3.14)

        /// <summary>Anvil Aide pressed Collect and then saw "Rewards collected!" (at <see cref="CollectedUtc"/>).</summary>
        public bool CollectedByUs;
        public DateTime? CollectedUtc;
        /// <summary>How often Collect was pressed for this war (at most <c>ClanWarTask.MaxCollectPresses</c>); carried from one reading of the same war to the next.</summary>
        public int CollectPresses;
        /// <summary>Why the blue Collect button was not pressed, or why pressing it did not collect; null when nothing went wrong.</summary>
        public string CollectProblem;
    }

    /// <summary>One info announcement of the game that Anvil Aide closed (its title, when, and the picture saved to diagnostics).</summary>
    public sealed class AnnouncementEntry
    {
        public DateTime WhenUtc;
        public string Title;
        /// <summary>Path of the saved picture (a diagnostics file named ...announce-...png), or null.</summary>
        public string File;
    }

    /// <summary>
    /// The Offline Reward popup as the Rewards task last saw it (0.3.16). <see cref="CapMinutes"/> is the collection time the popup was seen standing
    /// still at (the most it can hold); research can raise it, so a later look that sees the time still counting past it forgets it.
    /// </summary>
    public sealed class OfflineRewardStatus
    {
        public DateTime ReadUtc;
        /// <summary>The collection time on the popup, in minutes (null: not read).</summary>
        public double? CollectionMinutes;
        /// <summary>The learned cap in minutes (null: not seen full yet).</summary>
        public double? CapMinutes;
        /// <summary>When the popup is expected to be full (only-when-full mode), or null.</summary>
        public DateTime? FullAtUtc;
        public DateTime? CollectedUtc;
        /// <summary>The last collection was a full one.</summary>
        public bool CollectedFull;
    }

    /// <summary>The last few announcements closed, for the dashboard ("Closed the game's announcement ...").</summary>
    public sealed class AnnouncementLog
    {
        public const int Keep = 5;
        public List<AnnouncementEntry> Recent = new List<AnnouncementEntry>();
    }

    public sealed class DungeonStatus
    {
        public DateTime ObservedUtc;
        /// <summary>Dungeon id → keys left (-1 unknown).</summary>
        public Dictionary<string, int> Keys = new Dictionary<string, int>();
        /// <summary>Dungeon id → difficulty text ("18-9").</summary>
        public Dictionary<string, string> Stage = new Dictionary<string, string>();
        public Dictionary<string, int> FailedToday = new Dictionary<string, int>();
        public string Note;
    }

    /// <summary>What the forge level's own upgrade ("Forge Level N") is doing, for the dashboard (published by the Forge upgrade task).</summary>
    public sealed class ForgeUpgradeStatus
    {
        public DateTime ObservedUtc;
        /// <summary>The forge level (0 = not read).</summary>
        public int Level;
        /// <summary>"inProgress" (timer running), "complete" (claimed or waiting to be), "tierUp", "startUpgrade", "waiting" (can not go on yet: crowns or a grey button), "needed" (Home shows no timer under Forge Level: the task looks soon) or "unknown".</summary>
        public string State = "unknown";
        /// <summary>When the running upgrade finishes (InProgress and just started).</summary>
        public DateTime? DoneUtc;
        /// <summary>Tier blocks filled and in all (-1 when not shown).</summary>
        public int TierFilled = -1, TierTotal = -1;
        /// <summary>One line: what was done or why nothing was.</summary>
        public string Note;
    }

    /// <summary>
    /// Thread-safe holder of everything tasks learned. Tasks publish whole new objects (never mutate one after setting
    /// it); readers (engine snapshot, UI, phone) get the published reference and must treat it as immutable.
    /// <see cref="Changed"/> fires after every set (outside the lock). Persisted by the engine with Save/Load.
    /// </summary>
    public sealed partial class Knowledge
    {
        readonly object gate = new object();
        EggStatus eggs; ResearchStatus research; StatCard ownCard; PvpScan pvp; GearCompare gear; ClanSnapshot clan; ClanWarSnapshot clanWar; DungeonStatus dungeons; ForgeUpgradeStatus forgeUpgrade; AnnouncementLog announcements; OfflineRewardStatus offlineReward; PetInventory pets; PetInventory mounts;
        readonly Dictionary<string, TreeMap> treeMaps = new Dictionary<string, TreeMap>(StringComparer.OrdinalIgnoreCase);
        ScrollCalibration calibration;

        public event Action<string> Changed;

        T Get<T>(ref T field) { lock (gate) return field; }
        void Set<T>(ref T field, T value, string name) { lock (gate) field = value; var h = Changed; if (h != null) h(name); }

        public EggStatus Eggs { get { return Get(ref eggs); } set { Set(ref eggs, value, "eggs"); } }
        public ResearchStatus Research { get { return Get(ref research); } set { Set(ref research, value, "research"); } }
        public StatCard OwnCard { get { return Get(ref ownCard); } set { Set(ref ownCard, value, "ownCard"); } }
        public PvpScan Pvp { get { return Get(ref pvp); } set { Set(ref pvp, value, "pvp"); } }
        public GearCompare Gear { get { return Get(ref gear); } set { Set(ref gear, value, "gear"); } }
        public ClanSnapshot Clan { get { return Get(ref clan); } set { Set(ref clan, value, "clan"); } }
        /// <summary>What the Clan war task read from the War tab (0.3.6); null until it has run.</summary>
        public ClanWarSnapshot ClanWar { get { return Get(ref clanWar); } set { Set(ref clanWar, value, "clanWar"); } }
        public DungeonStatus Dungeons { get { return Get(ref dungeons); } set { Set(ref dungeons, value, "dungeons"); } }
        public ForgeUpgradeStatus ForgeUpgrade { get { return Get(ref forgeUpgrade); } set { Set(ref forgeUpgrade, value, "forgeUpgrade"); } }
        public ScrollCalibration Calibration { get { return Get(ref calibration); } set { Set(ref calibration, value, "calibration"); } }
        /// <summary>The info announcements the game showed and Anvil Aide closed (0.3.7), newest last; null until one was closed.</summary>
        public AnnouncementLog Announcements { get { return Get(ref announcements); } set { Set(ref announcements, value, "announcements"); } }
        /// <summary>What the Rewards task last saw on the Offline Reward popup and the cap it learned (0.3.16); null until it has looked.</summary>
        public OfflineRewardStatus OfflineReward { get { return Get(ref offlineReward); } set { Set(ref offlineReward, value, "offlineReward"); } }
        /// <summary>The pets the Pets task read and its best-three plan (0.4.0); null until it has run.</summary>
        public PetInventory Pets { get { return Get(ref pets); } set { Set(ref pets, value, "pets"); } }

        DateTime? petEquipRequestedUtc;
        /// <summary>
        /// Set when the owner pressed "Equip these pets" (0.4.0): the next Pets run may change the equipped pets once even with Auto equip off, and the engine
        /// enables the "pets" guard until that run clears it. Runtime only, not saved.
        /// </summary>
        public DateTime? PetEquipRequestedUtc { get { lock (gate) return petEquipRequestedUtc; } set { lock (gate) petEquipRequestedUtc = value; var h = Changed; if (h != null) h("petEquip"); } }

        /// <summary>The mounts the Mounts task read and its best-mount plan (0.5.0; the same shape as pets, with one slot); null until it has run.</summary>
        public PetInventory Mounts { get { return Get(ref mounts); } set { Set(ref mounts, value, "mounts"); } }

        DateTime? mountEquipRequestedUtc;
        /// <summary>
        /// Set when the owner pressed "Equip this mount" (0.5.0): the next Mounts run may change the equipped mount once even with Auto equip off, and the engine
        /// enables the "mounts" guard until that run clears it. Runtime only, not saved.
        /// </summary>
        public DateTime? MountEquipRequestedUtc { get { lock (gate) return mountEquipRequestedUtc; } set { lock (gate) mountEquipRequestedUtc = value; var h = Changed; if (h != null) h("mountEquip"); } }

        /// <summary>Adds announcements the navigator closed to <see cref="Announcements"/> (the last <see cref="AnnouncementLog.Keep"/> are kept). Nothing happens for an empty list.</summary>
        public void NoteAnnouncements(IEnumerable<AnvilAide.Game.AnnouncementClosure> closed)
        {
            if (closed == null) return;
            var fresh = closed.Where(c => c != null).ToList();
            if (fresh.Count == 0) return;
            AnnouncementLog log;
            lock (gate)
            {
                log = announcements ?? new AnnouncementLog();
                foreach (var c in fresh) log.Recent.Add(new AnnouncementEntry { WhenUtc = c.WhenUtc, Title = c.Title ?? "", File = c.File });
                while (log.Recent.Count > AnnouncementLog.Keep) log.Recent.RemoveAt(0);
            }
            Announcements = log;
        }

        DateTime? ownCardStaleSinceUtc;
        /// <summary>
        /// Set by the engine when the power on Home no longer matches <see cref="OwnCard"/> (new gear since My stats read it), cleared when
        /// My stats reads the card again. While set, nothing may decide on the card (Auto forge gear leaves a forged item for the user).
        /// Runtime only, not saved. Added in the 0.3.0 review.
        /// </summary>
        public DateTime? OwnCardStaleSinceUtc { get { lock (gate) return ownCardStaleSinceUtc; } set { lock (gate) ownCardStaleSinceUtc = value; } }

        DateTime? autoForgeInterruptedUtc;
        /// <summary>
        /// Set when the game closed in the middle of an Auto Forge run that Anvil Aide started (the launcher showed up): that run died with the game. If the spinner shows
        /// again after the game is back, it is Anvil Aide's own interrupted run and the verified stop ends it; Home with the blue Auto button clears it (the run did not
        /// resume). Runtime only, not saved (a run that Anvil Aide did not start in this session is never touched).
        /// </summary>
        public DateTime? AutoForgeInterruptedUtc { get { lock (gate) return autoForgeInterruptedUtc; } set { lock (gate) autoForgeInterruptedUtc = value; } }

        public TreeMap GetTreeMap(string tree) { lock (gate) { TreeMap m; return tree != null && treeMaps.TryGetValue(tree, out m) ? m : null; } }
        public void SetTreeMap(string tree, TreeMap map)
        {
            lock (gate) { if (map == null) treeMaps.Remove(tree); else treeMaps[tree] = map; }
            var h = Changed; if (h != null) h("treeMaps");
        }
        public Dictionary<string, TreeMap> TreeMaps { get { lock (gate) return new Dictionary<string, TreeMap>(treeMaps, StringComparer.OrdinalIgnoreCase); } }

        // Persistence (save/load to Paths.Data) belongs to the Engine (Engine.KnowledgeStore).
    }
}
