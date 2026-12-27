using System;
using System.Collections.Generic;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>Base of every reader result: a confidence (0..1) and notes about anything that was repaired, guessed or not readable.</summary>
    public abstract class ReadResult
    {
        /// <summary>1 when every field was read cleanly; lower when something was repaired or missing; 0 when the screen was not readable at all.</summary>
        public double Confidence { get; set; }
        public List<string> Notes { get; private set; } = new List<string>();
        public bool Ok { get { return Confidence >= 0.5; } }
        internal void Note(string text) { Notes.Add(text); }
    }

    public enum CollectState { Unknown, Collectable, Collected }

    /// <summary>The Offline Reward popup.</summary>
    public sealed class OfflineRewardInfo : ReadResult
    {
        public TimeSpan? CollectionTime { get; set; }
        /// <summary>The game marks the collection time "(max)" (live 2026-11-18: "11h 40m (max)"): the reward is full and stopped counting.</summary>
        public bool AtMax { get; set; }
        /// <summary>Crowns per second ("1.12/s").</summary>
        public double? CrownsPerSecond { get; set; }
        /// <summary>Hammers per minute ("1.09/m").</summary>
        public double? HammersPerMinute { get; set; }
        /// <summary>The crowns waiting to be collected ("1.43k").</summary>
        public double? Crowns { get; set; }
        /// <summary>The hammers waiting to be collected ("23.83").</summary>
        public double? Hammers { get; set; }
        /// <summary>Blue button = collectable; grey = already collected (the popup stays open).</summary>
        public CollectState Collect { get; set; }
        public bool Collectable { get { return Collect == CollectState.Collectable; } }
    }

    /// <summary>One stat line seen on a profile page.</summary>
    public sealed class StatLine
    {
        public string Stat { get; set; }
        public double Percent { get; set; }
        public string Text { get; set; }
        /// <summary>False when the line touches the top or bottom edge of the list (cut off), so its value may be misread.</summary>
        public bool FullyVisible { get; set; }
        public Rect Rect { get; set; }
    }

    /// <summary>A profile popup (own "i" or an opponent), one page or merged over a scroll.</summary>
    public sealed class ProfileRead : ReadResult
    {
        /// <summary>The combat card. Its <c>Complete</c> flag is true only when every part was read confidently.</summary>
        public StatCard Card { get; set; }
        /// <summary>The stat lines of this read, in list order.</summary>
        public List<StatLine> Lines { get; private set; } = new List<StatLine>();
        public bool HeaderOk { get; set; }
        /// <summary>The fairy icon is in the pets row (own card only).</summary>
        public bool FairyIcon { get; set; }
        /// <summary>For a scrolled read: the number of pages read and whether the end of the list was reached.</summary>
        public int Pages { get; set; }
        public bool ReachedEnd { get; set; }
        /// <summary>Lines at the edge of the list on the last page: values that were cut off and could not be confirmed elsewhere.</summary>
        public List<string> UnconfirmedPartialLines { get; private set; } = new List<string>();
    }

    public enum SlotState { Unknown, Timer, Ready, Empty }

    public sealed class EggSlot
    {
        public SlotState State { get; set; }
        /// <summary>Time left when the state is Timer.</summary>
        public TimeSpan? Remaining { get; set; }
        /// <summary>The label text as read.</summary>
        public string Text { get; set; }
        public override string ToString() { return State + (Remaining.HasValue ? " " + Remaining.Value : "") + " '" + Text + "'"; }
    }

    /// <summary>The Pets tab's egg slots, left to right: two, or three once the third is unlocked (0.6.19). Empty when the slot row's layout was not recognised.</summary>
    public sealed class PetsInfo : ReadResult
    {
        public List<EggSlot> Slots { get; private set; } = new List<EggSlot>();
        public int Count { get { return Slots.Count; } }
        /// <summary>The leftmost slot (null when the row was not read).</summary>
        public EggSlot Left { get { return Slots.Count > 0 ? Slots[0] : null; } }
        /// <summary>The rightmost slot (null when the row was not read).</summary>
        public EggSlot Right { get { return Slots.Count > 0 ? Slots[Slots.Count - 1] : null; } }
        /// <summary>Every slot's label was read.</summary>
        public bool AllKnown { get { return Slots.Count > 0 && Slots.TrueForAll(s => s.State != SlotState.Unknown); } }

        /// <summary>"left" / "right" with two slots, "left" / "middle" / "right" with three, "slot N" otherwise.</summary>
        public static string SlotName(int index, int count)
        {
            if (index == 0) return "left";
            if (index == count - 1) return "right";
            if (count == 3 && index == 1) return "middle";
            return "slot " + (index + 1);
        }
    }

    public enum EggPopupKind { Unknown, ReadyEgg, HatchingEgg, EmptySlot }

    /// <summary>The egg popup: the egg that is ready, or the next egg offered for an empty slot.</summary>
    public sealed class EggInfo : ReadResult
    {
        public EggPopupKind Kind { get; set; }
        /// <summary>"[Epic] Egg".</summary>
        public string Name { get; set; }
        /// <summary>"Epic".</summary>
        public string Rarity { get; set; }
        /// <summary>The time the egg needs to hatch ("2h 21m to hatch for a random Epic pet!").</summary>
        public TimeSpan? HatchTime { get; set; }
        public bool HatchButton { get; set; }
        /// <summary>
        /// The red "Hatching Slots full!" over a grey Hatch (an egg opened from the Pets list while both slots are busy, live 2026-11-28 e03). Nothing on
        /// such a popup is pressed but its X.
        /// </summary>
        public bool SlotsFull { get; set; }
    }

    /// <summary>A pet's info popup on the Pets page (<see cref="Readers.PetInfo"/>).</summary>
    public sealed class PetInfoInfo : ReadResult
    {
        /// <summary>What was read: rarity, name, level, flat damage and health, substats; Equipped when the button is Remove.</summary>
        public PetCard Pet { get; set; }
        /// <summary>The blue Equip button is shown (the pet is not equipped).</summary>
        public bool EquipButton { get; set; }
        /// <summary>The red Remove button is shown (the pet is equipped).</summary>
        public bool RemoveButton { get; set; }
        /// <summary>The lock at the top right (0.5.5): true locked, false unlocked, null not clear (<see cref="Readers.PopupLocked"/>).</summary>
        public bool? Locked { get; set; }
    }

    /// <summary>One card of the Tech Tree root.</summary>
    public sealed class TechCard
    {
        public int Index { get; set; }
        public bool Present { get; set; }
        public string Name { get; set; }
        public double? Percent { get; set; }
        /// <summary>The time left of the research running in this tree (the green bracket on the card).</summary>
        public TimeSpan? Remaining { get; set; }
        /// <summary>"(Complete)": a research finished and waits to be claimed.</summary>
        public bool Complete { get; set; }
        public bool Researching { get { return Remaining.HasValue; } }
        public string Text { get; set; }
        public override string ToString() { return Index + ":" + Name + " " + Percent + "%" + (Remaining.HasValue ? " (" + Remaining.Value + ")" : "") + (Complete ? " (Complete)" : ""); }
    }

    public sealed class TechRootInfo : ReadResult
    {
        public List<TechCard> Cards { get; private set; } = new List<TechCard>();
        public double? Potions { get; set; }
    }

    public enum ResearchButton { None, Startable, Blocked, Other }

    /// <summary>A tech node's panel.</summary>
    public sealed class TechPanelInfo : ReadResult
    {
        public string Title { get; set; }
        public string Effect { get; set; }
        /// <summary>The red/other status line ("Another technology is already being researched!"); empty when none.</summary>
        public string Status { get; set; }
        public bool AnotherResearchRunning { get; set; }
        /// <summary>Unknown (null) unless a glyph label reader is plugged in: Windows OCR misreads "0/5" style labels.</summary>
        public int? Level { get; set; }
        public int? MaxLevel { get; set; }
        /// <summary>The raw OCR text of the level label, for diagnostics.</summary>
        public string LevelText { get; set; }
        public ResearchButton Button { get; set; }
        public TimeSpan? Duration { get; set; }
        public double? PotionCost { get; set; }
        /// <summary>A pink gem mark is in or near the button: it must not be tapped.</summary>
        public bool GemIcon { get; set; }
    }

    public sealed class DungeonRow
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public int? Keys { get; set; }
        public int? MaxKeys { get; set; }
        public bool OpenButton { get; set; }
        public string KeysText { get; set; }
        public override string ToString() { return Index + ":" + Name + " " + Keys + "/" + MaxKeys; }
    }

    public sealed class DungeonsInfo : ReadResult
    {
        public List<DungeonRow> Rows { get; private set; } = new List<DungeonRow>();
    }

    public sealed class DungeonModalInfo : ReadResult
    {
        public string Name { get; set; }
        /// <summary>"18-9" -> World 18, Stage 9 (shown as the game writes it).</summary>
        public string Difficulty { get; set; }
        public int? DifficultyMajor { get; set; }
        public int? DifficultyMinor { get; set; }
        public bool ArrowLeft { get; set; }
        public bool ArrowRight { get; set; }
        public double? RewardHammers { get; set; }
        public double? RewardCrowns { get; set; }
        /// <summary>A reward of one amount whose kind is shown only by its icon (Ghost Town: 571 beside a green ticket).</summary>
        public double? RewardAmount { get; set; }
        public int? Keys { get; set; }
        public int? MaxKeys { get; set; }
        public bool SweepEnabled { get; set; }
        public bool EnterEnabled { get; set; }
    }

    public sealed class PvpLeagueInfo : ReadResult
    {
        public string League { get; set; }
        /// <summary>Time left in the running season ("Season ends in"). Null between seasons: see <see cref="NewSeasonIn"/>.</summary>
        public TimeSpan? SeasonEnds { get; set; }
        /// <summary>
        /// The season is over (live 2026-11-15/16, the Monday break): "Season has ended!" where the Challenge button belongs and "New Season in: 13h 1m" under the
        /// league name. No fight is possible until the new season starts.
        /// </summary>
        public bool SeasonEnded { get; set; }
        /// <summary>Time until the next season starts, read from "New Season in: 13h 1m" (only while <see cref="SeasonEnded"/>).</summary>
        public TimeSpan? NewSeasonIn { get; set; }
        public int? OwnRank { get; set; }
        public int? OwnStars { get; set; }
        public string OwnName { get; set; }
    }

    public sealed class OpponentRow
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public double? Power { get; set; }
        /// <summary>The "+5" stars the win is worth.</summary>
        public int? Stars { get; set; }
        public bool ChallengeButton { get; set; }
        public override string ToString() { return Index + ":" + Name + " " + Power + " +" + Stars; }
    }

    public sealed class OpponentsInfo : ReadResult
    {
        public int? Tickets { get; set; }
        public int? MaxTickets { get; set; }
        public List<OpponentRow> Rows { get; private set; } = new List<OpponentRow>();
    }

    public enum FightOutcome { Unknown, Win, Lose }

    public sealed class PvpResultInfo : ReadResult
    {
        public FightOutcome Outcome { get; set; }
        /// <summary>The stars gained (positive) or lost (negative), as shown.</summary>
        public int? Stars { get; set; }
        public string OwnName { get; set; }
        public string OpponentName { get; set; }
    }

    public sealed class ForgedItemInfo : ReadResult
    {
        public ItemCard Equipped { get; set; }
        public ItemCard New { get; set; }
    }

    public sealed class FairyInfo : ReadResult
    {
        public string Name { get; set; }
        public int? Level { get; set; }
        public FairyEffect Effect { get; set; }
        /// <summary>"Current Fairy Bonus: +47.5% Damage" -> 47.5.</summary>
        public double? CurrentBonus { get; set; }
        public string BonusStat { get; set; }
        /// <summary>The Upgrade button is red (not affordable) or normal: informational only; Upgrade is never pressed.</summary>
        public string UpgradeCost { get; set; }
    }

    public sealed class FairyChooserInfo : ReadResult
    {
        public string Name { get; set; }
        public FairyEffect Effect { get; set; }
        /// <summary>The Choose button is grey: this fairy is the equipped one.</summary>
        public bool IsEquipped { get; set; }
        public TimeSpan? Expires { get; set; }
        public bool ArrowLeft { get; set; }
        public bool ArrowRight { get; set; }
    }
}
