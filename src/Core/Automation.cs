using System;
using System.Collections.Generic;
using System.Linq;

namespace AnvilAide.Core
{
    /// <summary>
    /// What Anvil Aide automates and how. Lives in settings.json as <see cref="Settings.Automation"/>. Shared contract
    /// between Tasks (read it), Engine (schedules from it, enables SafeInput guards from it) and the App/phone UI (edit
    /// it). Add fields with safe defaults; never rename or remove one (older settings files must keep loading).
    /// Every option that spends anything other than free time (tickets, hammers, keys on a fight) defaults to OFF.
    /// There is deliberately no option of any kind that spends pink gems.
    /// </summary>
    public sealed class AutomationSettings
    {
        /// <summary>Log every intended tap/swipe instead of sending it (SafeInput.DryRun).</summary>
        public bool DryRun;
        /// <summary>When idle with the instance open, read (never tap) the current screen every few seconds: a forged item
        /// on screen gets compared with the equipped piece, an opponent profile gets PvP odds.</summary>
        public bool PassiveWatch = true;
        /// <summary>
        /// Close the game's info announcements (live 2026-11-11 "Skin Giveaway!": one blue Okay button, nothing to buy, no close X) with a single verified tap on
        /// Okay. Off: such a popup is left on screen and the round pauses as for any unknown dialog. Old settings files load with it on.
        /// </summary>
        public bool CloseAnnouncements = true;
        /// <summary>
        /// Run each round's due tasks in a shuffled order instead of the fixed priority order (the owner, 2026-11-19: "Randomize task order",
        /// off by default). <see cref="Engine.TaskOrder"/> keeps every order a task depends on (My stats before the tasks that read the stat
        /// card); the "I'm playing" pause, Stop and the spending guards work exactly as without it.
        /// </summary>
        public bool RandomizeTaskOrder;

        public EggOptions Eggs = new EggOptions();
        public ResearchOptions Research = new ResearchOptions();
        public RewardOptions Rewards = new RewardOptions();
        public DungeonOptions Dungeons = new DungeonOptions();
        public PvpOptions Pvp = new PvpOptions();
        public OwnCardOptions OwnCard = new OwnCardOptions();
        public ForgeOptions Forge = new ForgeOptions();
        /// <summary>Keep the forge's own level upgrading (the owner, 2026-11-05: "the forge toggle was meant to upgrade the forge itself").</summary>
        public ForgeUpgradeOptions ForgeUpgrade = new ForgeUpgradeOptions();
        public ClanOptions Clan = new ClanOptions();
        /// <summary>Read the clan war (read only): the day's actions, Days &amp; Results and the rewards. Off by default.</summary>
        public ClanWarOptions ClanWar = new ClanWarOptions();
        public RoundOptions Rounds = new RoundOptions();
        public NotifyOptions Notify = new NotifyOptions();
        /// <summary>Scan the owned pets and recommend (optionally equip) the best three (the owner, 2026-11-19).</summary>
        public PetOptions Pets = new PetOptions();
        /// <summary>Scan the owned mounts and recommend (optionally equip) the best one (the owner, 2026-11-25).</summary>
        public MountOptions Mounts = new MountOptions();
        /// <summary>
        /// The war clutch (the owner, 2026-12-02): near the end of a war day that we are losing, work out whether quick actions (summon or merge mounts, merge
        /// pets, summon or upgrade skills) would win the day, and do them in the last minutes only if they would. Off by default; each category says what it may use.
        /// </summary>
        public WarClutchOptions WarClutch = new WarClutchOptions();
        /// <summary>
        /// Clan rallies (the owner, 2026-12-03: "Can we have AA auto help with rallies, too?"): when the rally icon shows on Home, collect the rewards, dismiss
        /// finished rallies and join the open rally with the least time left. On by default: it spends nothing.
        /// </summary>
        public RallyOptions Rallies = new RallyOptions();
        /// <summary>The player's ordered stat goals, used by the pet recommendation and by Auto forge gear's Equip / Sell (the owner, 2026-11-19).</summary>
        public GoalOptions Goals = new GoalOptions();

        public AutomationSettings Clone() { return Json.Deserialize<AutomationSettings>(Json.Serialize(this)) ?? new AutomationSettings(); }

        /// <summary>Repairs nulls and out-of-range values. Never throws.</summary>
        public void Normalize()
        {
            if (Eggs == null) Eggs = new EggOptions();
            if (Research == null) Research = new ResearchOptions();
            if (Rewards == null) Rewards = new RewardOptions();
            if (Dungeons == null) Dungeons = new DungeonOptions();
            if (Pvp == null) Pvp = new PvpOptions();
            if (OwnCard == null) OwnCard = new OwnCardOptions();
            if (Forge == null) Forge = new ForgeOptions();
            if (ForgeUpgrade == null) ForgeUpgrade = new ForgeUpgradeOptions();
            if (Clan == null) Clan = new ClanOptions();
            if (ClanWar == null) ClanWar = new ClanWarOptions();
            if (Rounds == null) Rounds = new RoundOptions();
            if (Notify == null) Notify = new NotifyOptions();
            if (Pets == null) Pets = new PetOptions();
            if (Mounts == null) Mounts = new MountOptions();
            if (Goals == null) Goals = new GoalOptions();
            if (WarClutch == null) WarClutch = new WarClutchOptions();
            if (Rallies == null) Rallies = new RallyOptions();
            WarClutch.Normalize();
            Eggs.Normalize(); Pets.Normalize(); Mounts.Normalize(); Goals.Normalize();
            Research.Normalize(); Dungeons.Normalize(); Pvp.Normalize(); OwnCard.Normalize(); Forge.Normalize(); ForgeUpgrade.Normalize();
            Clan.Normalize(); ClanWar.Normalize(); Rounds.Normalize(); Notify.Normalize();
        }
    }

    public sealed class EggOptions
    {
        /// <summary>Hatch ready eggs and start a new egg in every empty slot. Never touches Slot +1.</summary>
        public bool Enabled = true;
        /// <summary>
        /// Which egg an empty slot gets (0.6.1, the owner 2026-11-28: "hatch lowest quality eggs first, which would be nice for war days when eggs are an
        /// objective"): <see cref="EggOrders.Game"/> takes the egg the slot's own popup offers (as before); Lowest and Rarest pick the egg from the
        /// Pets list, which the game sorts rarest first (live 2026-11-28, research\live-w28\eggs).
        /// </summary>
        public string Order = EggOrders.Game;
        /// <summary>Use <see cref="Order"/> only during the war days in <see cref="WarDays"/>; on other days the slot's own offer is taken.</summary>
        public bool OrderOnWarDaysOnly;
        /// <summary>
        /// Line up the rarest egg on hand so it is ready when one of <see cref="WarDays"/> starts, keep it unhatched until then, and hatch it as the
        /// day begins (the owner, 2026-11-28). Needs the clan war reading for the war's calendar.
        /// </summary>
        public bool LineUpForWar;
        /// <summary>The clan war days that have an egg objective (Day 3 and Day 5 in 2026-11; "subject to change"). 1..6.</summary>
        public List<int> WarDays = new List<int> { 3 };
        /// <summary>
        /// Keep a stock of unstarted eggs for the war's egg days (the owner, 2026-12-01: "make sure there are always 24hrs worth of eggs for each day of the
        /// war, so if that means holding off on cracking eggs until that is accumulated then I'm okay with that"). A war day scores an egg when it is
        /// collected, so an empty slot is only given an egg from the stock above <see cref="ReserveHours"/> of hatching for every egg day in
        /// <see cref="WarDays"/> still to come this week. The day running now is not reserved for: its share is hatched.
        /// </summary>
        public bool ReserveForWar;
        /// <summary>Hours of hatching kept in stock for each coming egg day (the sum of the eggs' hatch times). 1..96.</summary>
        public double ReserveHours = 24;

        public void Normalize()
        {
            if (double.IsNaN(ReserveHours) || ReserveHours < 1) ReserveHours = 1;
            if (ReserveHours > 96) ReserveHours = 96;
            if (!EggOrders.All.Contains(Order ?? "")) Order = EggOrders.Game;
            WarDays = (WarDays ?? new List<int>()).Where(d => d >= 1 && d <= 6).Distinct().OrderBy(d => d).ToList();
            if (WarDays.Count == 0) WarDays.Add(3);
        }

        /// <summary>"3" or "3, 5": the war days as typed on the Eggs card.</summary>
        public string WarDaysText()
        {
            return string.Join(", ", (WarDays ?? new List<int>()).Select(d => d.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        /// <summary>Reads "3, 5" (any separators); anything that is not a day 1..6 is left out. Nothing usable keeps Day 3.</summary>
        public static List<int> ParseWarDays(string text)
        {
            var days = new List<int>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text ?? "", @"\d+"))
            {
                int d;
                if (int.TryParse(m.Value, out d) && d >= 1 && d <= 6 && !days.Contains(d)) days.Add(d);
            }
            days.Sort();
            if (days.Count == 0) days.Add(3);
            return days;
        }
    }

    /// <summary>The egg orders of <see cref="EggOptions.Order"/>.</summary>
    public static class EggOrders
    {
        public const string Game = "game", Lowest = "lowest", Rarest = "rarest";
        public static readonly string[] All = { Game, Lowest, Rarest };
    }

    /// <summary>Research tree ids (as shown on the Tech Tree root cards).</summary>
    public static class TreeIds
    {
        public const string Forge = "forge", Power = "power", Spt = "spt", Sigma = "sigma";
        public static readonly string[] All = { Forge, Power, Spt, Sigma };
        public static string DisplayName(string id)
        {
            switch ((id ?? "").ToLowerInvariant())
            {
                case Forge: return "Forge";
                case Power: return "Power";
                case Spt: return "Skills, Pets & Tech";
                case Sigma: return "Sigma";
                default: return id ?? "";
            }
        }
    }

    /// <summary>Research modes (the owner's three): see Tree.ResearchPlanner.</summary>
    public static class ResearchModes
    {
        /// <summary>Drive one chosen node until it is maxed.</summary>
        public const string Focus = "focus";
        /// <summary>Bring every node of the tree to 1/x, then 2/x, and so on (first unlearned in tree order).</summary>
        public const string Sweep = "sweep";
        /// <summary>Upgrade the first available node of the tree.</summary>
        public const string First = "first";
        public static readonly string[] All = { Focus, Sweep, First };
    }

    public sealed class ResearchGoal
    {
        public string Tree = TreeIds.Forge;
        public string Mode = ResearchModes.First;
        /// <summary>TreeMap node id for <see cref="ResearchModes.Focus"/>; ignored otherwise.</summary>
        public string FocusNode;
    }

    public sealed class ResearchOptions
    {
        /// <summary>Claim finished research and start the next one whenever the research slot is idle.</summary>
        public bool Enabled = true;
        /// <summary>Tried in order: the first goal that yields a startable node wins (a maxed focus node falls through to the next goal).</summary>
        public List<ResearchGoal> Goals = new List<ResearchGoal> { new ResearchGoal() };
        /// <summary>
        /// Line research up for the war days that score finished research (the owner, 2026-11-30: "Research should have an option to line research for the start
        /// of a war day where that gives points (days 2 and 5 right now)"): a research that finishes shortly before such a day is kept unclaimed and claimed as
        /// the day begins. Needs the clan war reading for the war's calendar.
        /// </summary>
        public bool LineUpForWar;
        /// <summary>
        /// With <see cref="LineUpForWar"/>: reserve the highest-tier research of the goals' trees for those days (the owner, 2026-12-01: "line up a heavy
        /// research (like rank 5) so it's ready at the start of the war day where tech research is rewarded"); shorter research runs before it only
        /// while it ends in time (ResearchWarPlan.Decide). Off: only the finished research is kept (the hold).
        /// </summary>
        public bool ReserveForWar = true;
        /// <summary>
        /// The clan war days that score finished research ("Finish Tech Tree I..V Upgrade"; Day 2 and Day 5 in 2026-11). 1..6. Used for the days whose
        /// objectives the clan war reading has not read; a day it has read counts only when its objectives include finishing research.
        /// </summary>
        public List<int> WarDays = new List<int> { 2, 5 };

        public void Normalize()
        {
            WarDays = (WarDays ?? new List<int>()).Where(d => d >= 1 && d <= 6).Distinct().OrderBy(d => d).ToList();
            if (WarDays.Count == 0) WarDays.AddRange(new[] { 2, 5 });
            if (Goals == null) Goals = new List<ResearchGoal>();
            Goals = Goals.Where(g => g != null).ToList();
            foreach (var g in Goals)
            {
                g.Tree = TreeIds.All.Contains((g.Tree ?? "").ToLowerInvariant()) ? g.Tree.ToLowerInvariant() : TreeIds.Forge;
                g.Mode = ResearchModes.All.Contains((g.Mode ?? "").ToLowerInvariant()) ? g.Mode.ToLowerInvariant() : ResearchModes.First;
                if (g.Mode != ResearchModes.Focus) g.FocusNode = null;
            }
            if (Goals.Count == 0) Goals.Add(new ResearchGoal());
        }

        /// <summary>"2, 5": the war days as typed on the Research card.</summary>
        public string WarDaysText()
        {
            return string.Join(", ", (WarDays ?? new List<int>()).Select(d => d.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        /// <summary>Reads "2, 5" (any separators); anything that is not a day 1..6 is left out. Nothing usable keeps days 2 and 5.</summary>
        public static List<int> ParseWarDays(string text)
        {
            List<int> days = EggOptions.ParseWarDays(text);
            bool typedAny = System.Text.RegularExpressions.Regex.Matches(text ?? "", @"\d+").Cast<System.Text.RegularExpressions.Match>()
                .Any(m => { int d; return int.TryParse(m.Value, out d) && d >= 1 && d <= 6; });
            return typedAny ? days : new List<int> { 2, 5 };
        }
    }

    public sealed class RewardOptions
    {
        /// <summary>Collect the Offline Reward popup (free) whenever it shows.</summary>
        public bool CollectOffline = true;
        /// <summary>
        /// Collect only once the popup is full: its collection time has reached the cap and stopped counting (0.3.16; the owner, 2026-11-16, for the
        /// achievements that count full offline rewards). Until then the popup is opened, read and closed with its X, never collected on the way.
        /// Off (the default): collect whenever it shows.
        /// </summary>
        public bool OnlyWhenFull;

        /// <summary>Whether a walk past the popup (the game's start-up popup on the way to Home) may press Collect: only when collecting is on and not only-when-full.</summary>
        public static bool CollectsOnTheWay(AutomationSettings a)
        {
            return a == null || a.Rewards == null || (a.Rewards.CollectOffline && !a.Rewards.OnlyWhenFull);
        }
    }

    /// <summary>Dungeon ids, top to bottom on the Dungeons page.</summary>
    public static class DungeonIds
    {
        public const string HammerThief = "hammerThief", GhostTown = "ghostTown", Invasion = "invasion", ZombieRush = "zombieRush";
        public static readonly string[] All = { HammerThief, GhostTown, Invasion, ZombieRush };
        public static string DisplayName(string id)
        {
            switch (id)
            {
                case HammerThief: return "Hammer Thief";
                case GhostTown: return "Ghost Town";
                case Invasion: return "Invasion";
                case ZombieRush: return "Zombie Rush";
                default: return id ?? "";
            }
        }
    }

    public static class DungeonModes
    {
        public const string Off = "off";
        /// <summary>Spend the day's keys on Sweep Last (repeat the last cleared stage, no fight).</summary>
        public const string Sweep = "sweep";
        /// <summary>Try the next stage (Enter → fight); a loss keeps the key and falls back to Sweep Last.</summary>
        public const string Progress = "progress";
        public static readonly string[] All = { Off, Sweep, Progress };
    }

    public sealed class DungeonOptions
    {
        public bool Enabled;
        /// <summary>Dungeon id → <see cref="DungeonModes"/>.</summary>
        public Dictionary<string, string> Modes = DungeonIds.All.ToDictionary(id => id, id => DungeonModes.Sweep);
        /// <summary>Progress mode: failed fights allowed per dungeon per day before falling back to Sweep Last.</summary>
        public int MaxFailedPerDay = 1;

        public string ModeOf(string dungeon)
        {
            string m;
            return Modes != null && dungeon != null && Modes.TryGetValue(dungeon, out m) && DungeonModes.All.Contains(m) ? m : DungeonModes.Off;
        }

        public void Normalize()
        {
            var fixedModes = new Dictionary<string, string>();
            foreach (var id in DungeonIds.All)
            {
                string m;
                fixedModes[id] = Modes != null && Modes.TryGetValue(id, out m) && DungeonModes.All.Contains(m) ? m : DungeonModes.Sweep;
            }
            Modes = fixedModes;
            MaxFailedPerDay = Math.Max(0, Math.Min(5, MaxFailedPerDay));
        }
    }

    public sealed class PvpOptions
    {
        /// <summary>Open the 5 offered opponents' profiles (free) and compute odds for each.</summary>
        public bool ScanEnabled = true;
        /// <summary>Fight the recommended opponent with spare tickets (SafeInput guard "pvp-fight"). Off by default.</summary>
        public bool AutoFight;
        /// <summary>Auto-fight only when P(win) is at least this.</summary>
        public double MinWinProbability = 0.8;
        /// <summary>Tickets to leave unspent.</summary>
        public int KeepTickets;
        /// <summary>Re-scan when the last scan is older than this.</summary>
        public int RescanHours = 6;

        public void Normalize()
        {
            if (double.IsNaN(MinWinProbability)) MinWinProbability = 0.8;
            MinWinProbability = Math.Max(0.5, Math.Min(1, MinWinProbability));
            KeepTickets = Math.Max(0, Math.Min(5, KeepTickets));
            RescanHours = Math.Max(1, Math.Min(48, RescanHours));
        }
    }

    /// <summary>
    /// The Pets task (the owner, 2026-11-19: "scan currently owned pets and find a combination of three that would be the best picks"): open every pet on the
    /// Pets page, read its popup, close it, and work out the best three for <see cref="GoalOptions"/> and the combat model. Reading only taps a pet and the
    /// popup's close X. Equipping (Remove, then Equip, both verified) is a separate switch and off by default. Upgrade, Slot +1 and every egg are never tapped.
    /// </summary>
    public sealed class PetOptions
    {
        /// <summary>Scan the pets on a schedule (read only). On by default: it taps only pet tiles and close buttons.</summary>
        public bool Enabled = true;
        /// <summary>Hours between scans (a new pet from an egg is seen at the next scan).</summary>
        public int RefreshHours = 24;
        /// <summary>Equip the recommended set after a scan (SafeInput guard "pets"). Off by default; the Pets page also has an "Equip these pets" button.</summary>
        public bool AutoEquip;
        /// <summary>A new set is equipped automatically only when it beats the equipped one by at least this many points.</summary>
        public double MinImprovementPoints = 1;
        /// <summary>
        /// Lock a pet with a substat in the top <see cref="LockTopPercent"/>% of its roll range during each scan (0.5.5, the owner 2026-11-25; SafeInput guard
        /// "pet-lock"). Only ever locks: an unlocked padlock is pressed, a locked one never is. Off by default.
        /// </summary>
        public bool AutoLock;
        /// <summary>A substat counts when its roll is within this top share of its range (10: a Critical Damage of 72.1% or more, range 1..80).</summary>
        public double LockTopPercent = 10;
        /// <summary>
        /// War clutch (see <see cref="WarClutchOptions"/>): merge pets when that wins the war day. Any unlocked pet that is not equipped may be used, so it only
        /// ever runs with <see cref="AutoLock"/> on (the owner, 2026-12-02). On by default, but nothing happens unless the War clutch switch is on.
        /// </summary>
        public bool WarClutchMerge = true;

        public void Normalize()
        {
            RefreshHours = Math.Max(1, Math.Min(168, RefreshHours));
            MinImprovementPoints = double.IsNaN(MinImprovementPoints) || double.IsInfinity(MinImprovementPoints) ? 1 : Math.Max(0, Math.Min(100, MinImprovementPoints));
            LockTopPercent = LockShare(LockTopPercent);
        }

        internal static double LockShare(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? 10 : Math.Max(0.1, Math.Min(50, v)); }
    }

    /// <summary>
    /// The Mounts task (the owner, 2026-11-25: "a 'mount finder' ... that will find the best mount for my current build"): open the Mounts popup from Home, open
    /// every mount tile's popup, read it, close it, and work out the best single mount for <see cref="GoalOptions"/> and the combat model, exactly as pets are
    /// valued. Reading only taps the Home mount tile, mount tiles and close buttons. Equipping (Remove, then Equip, both verified) is a separate switch and off by
    /// default. Summon (it spends mount keys), the x1 toggle, the key plus and Upgrade are never tapped; the padlock only to lock, with AutoLock on.
    /// </summary>
    public sealed class MountOptions
    {
        /// <summary>Scan the mounts on a schedule (read only). On by default: it taps only the mount tile, mount tiles and close buttons.</summary>
        public bool Enabled = true;
        /// <summary>Hours between scans (a newly summoned mount is seen at the next scan).</summary>
        public int RefreshHours = 24;
        /// <summary>Equip the recommended mount after a scan (SafeInput guard "mounts"). Off by default; the Mounts page also has an "Equip this mount" button.</summary>
        public bool AutoEquip;
        /// <summary>A new mount is equipped automatically only when it beats the equipped one by at least this many points.</summary>
        public double MinImprovementPoints = 1;
        /// <summary>Lock a mount with a substat in the top <see cref="LockTopPercent"/>% of its roll range (0.5.5; guard "mount-lock"). Only ever locks. Off by default.</summary>
        public bool AutoLock;
        /// <summary>See <see cref="PetOptions.LockTopPercent"/>.</summary>
        public double LockTopPercent = 10;
        /// <summary>War clutch: summon mounts (spends mount keys) when that wins the war day. Nothing happens unless the War clutch switch is on.</summary>
        public bool WarClutchSummon = true;
        /// <summary>War clutch: merge mounts when that wins the war day. Uses any unlocked mount that is not equipped, so only with <see cref="AutoLock"/> on.</summary>
        public bool WarClutchMerge = true;
        /// <summary>The war clutch never summons below this many mount keys.</summary>
        public int KeepKeys;

        public void Normalize()
        {
            RefreshHours = Math.Max(1, Math.Min(168, RefreshHours));
            MinImprovementPoints = double.IsNaN(MinImprovementPoints) || double.IsInfinity(MinImprovementPoints) ? 1 : Math.Max(0, Math.Min(100, MinImprovementPoints));
            LockTopPercent = PetOptions.LockShare(LockTopPercent);
            KeepKeys = Math.Max(0, Math.Min(1000000, KeepKeys));
        }
    }

    /// <summary>
    /// The ordered stat goals (the owner, 2026-11-19). Each goal is worth up to 100 points times its weight; the first goal weighs 1, each next one
    /// <see cref="Step"/> times the one before. A goal counts its stat only up to the target, so a pet or an item is valued by how far it moves each goal,
    /// and strength from the combat model is added as <see cref="StrengthWeight"/> x <see cref="AnvilAide.Combat.GoalScore.StrengthPoints"/> (about a point per percent, capped at doubling): a small step towards the first goal does not beat a
    /// big step towards the second ("I wouldn't want it to sacrifice a 20% double item for a 3% crit item just to satisfy crit").
    /// </summary>
    public sealed class GoalOptions
    {
        /// <summary>The goals, most important first. Empty: pets are chosen for strength alone and gear decisions are unchanged.</summary>
        public List<StatGoal> Goals = new List<StatGoal>();
        /// <summary>How much each next goal counts compared with the one before it (0.6: the second counts 60%, the third 36%).</summary>
        public double Step = 0.6;
        /// <summary>How much strength counts (1: +1% strength is worth about as much as 1% of the first goal's target; see GoalScore.StrengthPoints).</summary>
        public double StrengthWeight = 1;
        /// <summary>Auto forge gear checks forged items against the goals too (an item that sets the goals back more than it adds strength is sold; one that moves them is kept).</summary>
        public bool UseForGear = true;
        /// <summary>Gear: a forged item that the combat model alone would sell is equipped when goals and strength together gain at least this many points.</summary>
        public double GearMinPoints = 2;
        /// <summary>
        /// The build the goals and stat weights are worked out for (the owner, 2026-11-19: "choose to be ranged or melee so weights for melee dmg or ranged dmg
        /// can be calculated properly"): <see cref="WeaponAuto"/> follows the weapon My stats read, <see cref="WeaponRanged"/> / <see cref="WeaponMelee"/>
        /// count Ranged Damage or Melee Damage only.
        /// </summary>
        public string Weapon = WeaponAuto;

        public const int MaxGoals = 8;
        public const string WeaponAuto = "auto", WeaponRanged = "ranged", WeaponMelee = "melee";

        /// <summary>The chosen build, or null on "auto" (the weapon on the card decides).</summary>
        public WeaponKind? ChosenWeapon()
        {
            if (string.Equals(Weapon, WeaponRanged, StringComparison.OrdinalIgnoreCase)) return WeaponKind.Ranged;
            if (string.Equals(Weapon, WeaponMelee, StringComparison.OrdinalIgnoreCase)) return WeaponKind.Melee;
            return null;
        }

        /// <summary>
        /// The card the goals, pet plan, stat weights and gear comparisons judge: a copy with the chosen weapon kind, or the card itself on "auto"
        /// (or when it already has that kind). Never changes <paramref name="card"/>.
        /// </summary>
        public StatCard CardFor(StatCard card)
        {
            WeaponKind? kind = ChosenWeapon();
            if (card == null || !kind.HasValue || card.Weapon == kind.Value) return card;
            StatCard c = card.Clone();
            c.Weapon = kind.Value;
            return c;
        }

        /// <summary>The damage stat that does nothing for <paramref name="kind"/>: Melee Damage for ranged, Ranged Damage for melee.</summary>
        public static string OtherDamageStat(WeaponKind kind)
        {
            return kind == WeaponKind.Ranged ? "Melee Damage" : kind == WeaponKind.Melee ? "Ranged Damage" : null;
        }

        public void Normalize()
        {
            if (Goals == null) Goals = new List<StatGoal>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var clean = new List<StatGoal>();
            foreach (StatGoal g in Goals)
            {
                if (g == null || string.IsNullOrWhiteSpace(g.Stat)) continue;
                string stat = AnvilAide.Vision.Parse.MatchStat(g.Stat);
                if (stat == null || !seen.Add(stat)) continue;
                double t = Math.Abs(g.Target);
                if (double.IsNaN(t) || double.IsInfinity(t) || t <= 0) continue;
                clean.Add(new StatGoal { Stat = stat, Target = Math.Min(100000, t) });
                if (clean.Count == MaxGoals) break;
            }
            Goals = clean;
            Step = Fix(Step, 0.6, 0.05, 1);
            StrengthWeight = Fix(StrengthWeight, 1, 0, 10);
            GearMinPoints = Fix(GearMinPoints, 2, 0, 100);
            string w = (Weapon ?? "").Trim().ToLowerInvariant();
            Weapon = w == WeaponRanged || w == WeaponMelee ? w : WeaponAuto;
        }

        static double Fix(double v, double fallback, double min, double max) { return double.IsNaN(v) || double.IsInfinity(v) ? fallback : Math.Max(min, Math.Min(max, v)); }
    }

    public sealed class OwnCardOptions
    {
        /// <summary>Read the own profile (home "i") and the fairy popup (read only; never Upgrade).</summary>
        public bool Enabled = true;
        public int RefreshHours = 6;
        public void Normalize() { RefreshHours = Math.Max(1, Math.Min(72, RefreshHours)); }
    }

    public sealed class ForgeOptions
    {
        /// <summary>Compare any forged item on screen with the equipped piece (read only).</summary>
        public bool Compare = true;
        /// <summary>Start the game's own Auto Forge with spare hammers (SafeInput guard "auto-forge"). Off by default.</summary>
        public bool AutoForge;
        /// <summary>Hammers to keep unspent when auto-forging.</summary>
        public int ReserveHammers = 100;
        /// <summary>Tap Equip when DPS and survivability both improve, otherwise Sell (guard "forge-decision"). Off by default:
        /// with it off a forged item is compared and left on screen for the owner.</summary>
        public bool AutoDecide;

        /// <summary>
        /// Auto forge gear that keeps you strong (the owner, 2026-11-05): forge one item per anvil tap (one hammer each) with the hammers above
        /// <see cref="ReserveHammers"/>, and for every item decide with the combat model: Equip when you get stronger, otherwise Sell.
        /// SafeInput guards "forge" (the anvil) and "forge-decision" (Sell/Equip). Off by default.
        /// </summary>
        public bool AutoForgeGear;
        /// <summary>Hammers one auto-forge run may use.</summary>
        public int HammersPerRun = 100;
        /// <summary>Minutes between auto-forge runs while there are hammers above the reserve.</summary>
        public int EveryMinutes = 30;
        /// <summary>
        /// What a forged item must improve to be equipped (the owner, 2026-11-17: "choose dps or survivability and tweak those numbers separate"):
        /// <see cref="EquipFocusIds"/> "combined" (damage x survivability, the default), "dps", "survivability" or "either".
        /// </summary>
        public string EquipFocus = EquipFocusIds.Combined;
        /// <summary>"combined": equip only when combined strength (damage per second x survivability) improves by at least this percent.</summary>
        public double MinGainPercent = 1;
        /// <summary>"dps" and "either": equip when damage per second improves by at least this percent.</summary>
        public double MinDpsGainPercent = 1;
        /// <summary>"survivability" and "either": equip when survivability improves by at least this percent.</summary>
        public double MinSurvivabilityGainPercent = 1;
        /// <summary>Equip only when damage per second drops by no more than this percent. Below 0: not set yet, <see cref="MaxLossPercent"/> applies.</summary>
        public double MaxDpsLossPercent = -1;
        /// <summary>Equip only when survivability drops by no more than this percent. Below 0: not set yet, <see cref="MaxLossPercent"/> applies.</summary>
        public double MaxSurvivabilityLossPercent = -1;
        /// <summary>The single loss limit of 0.3.17 and before (both numbers). Kept so older settings carry over into the two limits above.</summary>
        public double MaxLossPercent = 10;
        /// <summary>A forged weapon of the other kind (ranged vs melee): "sell" (keeps the build, default) or "leave" (left for the owner).</summary>
        public string WeaponKindChange = "sell";
        /// <summary>
        /// A better item that gives up a skill stat the worn one has (Skill Damage, Skill Cooldown; the combat model does not simulate skills): "ignore" (judged on damage and
        /// survivability alone, the owner's choice 2026-12-11, default) or "leave" (left on screen for the owner, as before 0.6.20).
        /// </summary>
        public string SkillStatLoss = "ignore";

        /// <summary>The damage per second loss limit in effect (percent). A method, so the settings file does not store it.</summary>
        public double DpsLossLimit() { return MaxDpsLossPercent >= 0 ? MaxDpsLossPercent : Finite(MaxLossPercent) ? MaxLossPercent : 10; }
        /// <summary>The survivability loss limit in effect (percent).</summary>
        public double SurvivabilityLossLimit() { return MaxSurvivabilityLossPercent >= 0 ? MaxSurvivabilityLossPercent : Finite(MaxLossPercent) ? MaxLossPercent : 10; }

        static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        public void Normalize()
        {
            ReserveHammers = Math.Max(0, ReserveHammers);
            HammersPerRun = Math.Max(1, Math.Min(1000000, HammersPerRun));
            EveryMinutes = Math.Max(5, Math.Min(720, EveryMinutes));
            EquipFocus = EquipFocusIds.Normalize(EquipFocus);
            MinGainPercent = Percent(MinGainPercent, 1);
            MinDpsGainPercent = Percent(MinDpsGainPercent, 1);
            MinSurvivabilityGainPercent = Percent(MinSurvivabilityGainPercent, 1);
            MaxLossPercent = Percent(MaxLossPercent, 10);
            // 0.3.17 and before had one loss limit for both numbers: it becomes each limit that was never set.
            MaxDpsLossPercent = Percent(MaxDpsLossPercent < 0 ? MaxLossPercent : MaxDpsLossPercent, 10);
            MaxSurvivabilityLossPercent = Percent(MaxSurvivabilityLossPercent < 0 ? MaxLossPercent : MaxSurvivabilityLossPercent, 10);
            WeaponKindChange = WeaponKindChange == "leave" ? "leave" : "sell";
            SkillStatLoss = SkillStatLoss == "leave" ? "leave" : "ignore";
        }

        static double Percent(double v, double fallback) { return Finite(v) ? Math.Max(0, Math.Min(100, v)) : fallback; }
    }

    /// <summary>What a forged item must improve to be equipped (<see cref="ForgeOptions.EquipFocus"/>).</summary>
    public static class EquipFocusIds
    {
        /// <summary>Damage per second and survivability together: (1 + dps%) x (1 + survivability%) - 1 must reach <see cref="ForgeOptions.MinGainPercent"/>.</summary>
        public const string Combined = "combined";
        /// <summary>Damage per second must rise by <see cref="ForgeOptions.MinDpsGainPercent"/>.</summary>
        public const string Dps = "dps";
        /// <summary>Survivability must rise by <see cref="ForgeOptions.MinSurvivabilityGainPercent"/>.</summary>
        public const string Survivability = "survivability";
        /// <summary>Either one reaching its own minimum is enough.</summary>
        public const string Either = "either";
        public static readonly string[] All = { Combined, Dps, Survivability, Either };

        public static string Normalize(string id)
        {
            string t = (id ?? "").Trim().ToLowerInvariant();
            return All.Contains(t) ? t : Combined;
        }
    }

    /// <summary>
    /// The forge's own level ("Forge Level 19" on Home, the Probability Information panel): Tier Up blocks (crowns), Start Upgrade, and
    /// Upgrade to claim the level when the timer ends. Skip (gems) is never pressed. SafeInput guard "forge-upgrade". Off by default
    /// because Tier Up spends crowns.
    /// </summary>
    public sealed class ForgeUpgradeOptions
    {
        public bool Enabled;
        /// <summary>Crowns to keep: a Tier Up is pressed only when the balance minus its price stays at or above this.</summary>
        public long KeepCrowns;
        /// <summary>
        /// When the next Tier Up block cannot be paid, forge gear with the game's Auto Forge until the crowns cover the price (plus <see cref="KeepCrowns"/>), buy
        /// the block, and stop forging once the upgrade has started (the owner, 2026-11-11). Hammers above <see cref="ReserveHammers"/> only; the kept items of those
        /// runs are decided like Auto forge gear does. On by default; it only acts while "Upgrade the forge automatically" is on.
        /// </summary>
        public bool ForgeForCrowns = true;
        /// <summary>
        /// Hammers the forge upgrade keeps unspent when it forges for crowns (0.5.7). The owner 2026-11-27: "If forge upgrade follows the hammer limits then those
        /// options should be there, too", then "I don't want auto forge to follow the same hammer rules. Progressing the forge should always take priority."
        /// So it is its own setting, 0 by default (every hammer may go to the forge's progress), never copied from Auto forge gear's
        /// <see cref="ForgeOptions.ReserveHammers"/>, which the forge upgrade used until 0.5.6.
        /// </summary>
        public int ReserveHammers;
        /// <summary>The most hammers one forge-for-crowns run spends before it waits for the next look (0 = no limit, the default).</summary>
        public int HammersPerRun;

        /// <summary>The reserve in force.</summary>
        public int Reserve() { return Math.Max(0, ReserveHammers); }
        /// <summary>The hammer limit of one run (int.MaxValue for no limit).</summary>
        public int RunLimit() { return HammersPerRun > 0 ? HammersPerRun : int.MaxValue; }

        public void Normalize()
        {
            KeepCrowns = Math.Max(0, KeepCrowns);
            ReserveHammers = Math.Max(0, Math.Min(1000000, ReserveHammers));
            HammersPerRun = Math.Max(0, Math.Min(1000000, HammersPerRun));
        }
    }

    public sealed class ClanOptions
    {
        /// <summary>Scan the clan member list (read only) and track last-active times.</summary>
        public bool Enabled;
        public double InactiveDays = 3;
        public int ScanEveryHours = 12;
        /// <summary>
        /// Post a daily clan activity report (the Clan tab's member table as text) to a Discord channel (0.3.11, the owner 2026-11-15). Needs
        /// <see cref="Enabled"/> (the scan) and <see cref="ReportWebhook"/>.
        /// </summary>
        public bool DailyReport;
        /// <summary>
        /// The webhook of the Discord channel that gets the clan report: a secret, never logged. Separate from
        /// <see cref="NotifyOptions.DiscordWebhook"/>, which gets Anvil Aide's own notifications (a clan channel must not get those).
        /// </summary>
        public string ReportWebhook = "";
        /// <summary>The local hour (0-23) at which the daily report is posted. The clan is scanned first, so the report is fresh.</summary>
        public int ReportHour = 9;

        public void Normalize()
        {
            if (double.IsNaN(InactiveDays)) InactiveDays = 3;
            InactiveDays = Math.Max(0.5, Math.Min(60, InactiveDays));
            ScanEveryHours = Math.Max(1, Math.Min(72, ScanEveryHours));
            ReportWebhook = (ReportWebhook ?? "").Trim();
            ReportHour = Math.Max(0, Math.Min(23, ReportHour));
        }
    }

    /// <summary>
    /// The clan war reader: opens the clan page's War tab, reads today's actions, Days &amp; Results (with each day's objectives) and the Rewards popup, and goes back
    /// to Home. Nothing on those screens is ever pressed except the tab, the two buttons that open the popups, their X buttons, the clan X and, after a war,
    /// the verified blue Collect button of the Rewards popup (<see cref="CollectRewards"/>).
    /// </summary>
    public sealed class ClanWarOptions
    {
        public bool Enabled;
        /// <summary>How often the war is read (hours); it is also read after the daily reset, when a new day starts.</summary>
        public int EveryHours = 3;
        /// <summary>
        /// After a war, press the Rewards popup's blue Collect button (free) once it is verified (0.3.14; the owner, 2026-11-16: "Yes"). Off: the rewards are only
        /// read and left for you to collect in the game. Old settings files load with it on.
        /// </summary>
        public bool CollectRewards = true;

        public void Normalize() { EveryHours = Math.Max(1, Math.Min(24, EveryHours)); }
    }

    /// <summary>
    /// The war clutch (the owner, 2026-12-02: "check the war tab, see how many points we're losing by (if we're losing, that is) and determine if me
    /// summoning/merging mounts/pets/skill would get us over the hump, and if so, do it all in the last few minutes of the war"). In the last
    /// <see cref="MinutesBefore"/> minutes of a war day the War tab is read; when we are behind, <see cref="Tasks.WarClutchPlan"/> adds up what the quick
    /// actions of the day are worth with what is in stock, and only when that beats the gap with <see cref="MarginPercent"/> to spare are they done. Slow
    /// actions (eggs, research, the forge) are never part of it. What each category may use is on its own card: Mounts (summon, merge), Pets (merge), and the
    /// skills here. Pink gems are never spent.
    /// </summary>
    public sealed class WarClutchOptions
    {
        /// <summary>The switch. Off by default: it spends mount keys and skill tickets and merges unlocked mounts and pets.</summary>
        public bool Enabled;
        /// <summary>How many minutes before the war day ends the war is checked and the actions are done.</summary>
        public int MinutesBefore = 10;
        /// <summary>Extra points on top of the gap, because the rival clan scores in the last minutes too (10: a gap of 5,000 needs 5,500).</summary>
        public double MarginPercent = 10;
        /// <summary>
        /// 0.6.14 (the owner, 2026-12-04: "some sort of 'we are barely winning, let's secure it' option"): when we lead by less than this percent of their
        /// score, the clutch adds points until we lead by that much, with whatever is in stock even when it cannot get all the way. 0 is off.
        /// </summary>
        public double SecureLeadPercent = 10;
        /// <summary>Summon skills (spends skill tickets) when the day scores "Summon Skill".</summary>
        public bool SkillSummon = true;
        /// <summary>Press Upgrade All on the skills when the day scores "Upgrade Skill".</summary>
        public bool SkillUpgrade = true;
        /// <summary>The war clutch never summons skills below this many skill tickets.</summary>
        public int KeepSkillTickets;
        /// <summary>Only report what would win the day (and send a notification), without doing it.</summary>
        public bool ReportOnly;

        public void Normalize()
        {
            MinutesBefore = Math.Max(3, Math.Min(60, MinutesBefore));
            MarginPercent = double.IsNaN(MarginPercent) || double.IsInfinity(MarginPercent) ? 10 : Math.Max(0, Math.Min(200, MarginPercent));
            SecureLeadPercent = double.IsNaN(SecureLeadPercent) || double.IsInfinity(SecureLeadPercent) ? 10 : Math.Max(0, Math.Min(200, SecureLeadPercent));
            KeepSkillTickets = Math.Max(0, Math.Min(100000000, KeepSkillTickets));
        }
    }

    /// <summary>
    /// Clan rallies (0.6.13; the owner, 2026-12-03). A rally is open for a few minutes, so the rally icon on Home is watched between tasks and while idle, and the
    /// Rallies list is opened at once when it shows. Only one rally can be joined at a time: the open one with the least time left.
    /// </summary>
    public sealed class RallyOptions
    {
        /// <summary>The switch. On by default: collecting, dismissing and joining spend nothing.</summary>
        public bool Enabled = true;
        /// <summary>Join an open rally (otherwise only collect the rewards and dismiss finished rallies).</summary>
        public bool Join = true;
    }

    public sealed class RoundOptions
    {
        /// <summary>Close this BlueStacks instance (only this one) after a round when the next deadline is far enough away.</summary>
        public bool CloseBetweenRounds;
        /// <summary>Reopen the instance automatically when the next deadline comes due (otherwise notify and wait).</summary>
        public bool ReopenAutomatically = true;
        /// <summary>Only close when the next deadline is at least this many minutes away.</summary>
        public int MinCloseGapMinutes = 10;
        /// <summary>Default length of the "I'm playing" pause.</summary>
        public int PauseMinutes = 60;
        /// <summary>Recheck interval for tasks that report no deadline.</summary>
        public int RecheckMinutes = 30;
        /// <summary>
        /// A random wait after a timer ends (an egg, research, the forge upgrade, a chore's next run, the daily reset) before the task
        /// runs, so it does not happen at the same second every time (the owner, 2026-11-05: "If a timer ends at noon, can we randomize the time
        /// between it finishing and progressing the next task? Could be a setting any user can tweak."). Drawn uniformly between the two
        /// values, once per deadline (saved with it). 0 and 0 = act at once. Run now, failure back-offs and the engine's own immediate
        /// rounds are never delayed.
        /// </summary>
        public int RandomDelayMinMinutes;
        public int RandomDelayMaxMinutes;
        public const int RandomDelayLimitMinutes = 120;

        public void Normalize()
        {
            MinCloseGapMinutes = Math.Max(5, Math.Min(240, MinCloseGapMinutes));
            PauseMinutes = Math.Max(5, Math.Min(720, PauseMinutes));
            RecheckMinutes = Math.Max(5, Math.Min(360, RecheckMinutes));
            RandomDelayMinMinutes = Math.Max(0, Math.Min(RandomDelayLimitMinutes, RandomDelayMinMinutes));
            RandomDelayMaxMinutes = Math.Max(0, Math.Min(RandomDelayLimitMinutes, RandomDelayMaxMinutes));
            if (RandomDelayMaxMinutes < RandomDelayMinMinutes) RandomDelayMaxMinutes = RandomDelayMinMinutes;
        }
    }

    public sealed class NotifyOptions
    {
        /// <summary>ntfy server (https://ntfy.sh or self-hosted) and topic. Empty topic = off.</summary>
        public string NtfyServer = "https://ntfy.sh";
        public string NtfyTopic = "";
        /// <summary>Discord webhook URL (a secret: never log it). Empty = off.</summary>
        public string DiscordWebhook = "";
        public bool OnAttention = true;
        public bool OnGemRisk = true;
        public bool OnResearchStarted = true;
        public bool OnEggsStarted;
        public bool OnRoundDone;
        public bool OnDailyReset;
        public bool OnInactiveMembers;

        public void Normalize()
        {
            if (string.IsNullOrWhiteSpace(NtfyServer)) NtfyServer = "https://ntfy.sh";
            NtfyServer = NtfyServer.Trim().TrimEnd('/');
            NtfyTopic = (NtfyTopic ?? "").Trim();
            DiscordWebhook = (DiscordWebhook ?? "").Trim();
        }
    }
}
