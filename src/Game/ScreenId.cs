using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>
    /// Every screen Anvil Aide can name. The enum extends the DESIGN.md list with the screens captured on 2026-11-05
    /// (fairy popup and chooser, progress pass). Names that have no capture yet (DungeonBattle, DungeonResult,
    /// ClanMemberPopup, Loading, Ad, LoggedInElsewhere, ConnectionLost) are never reported by pixels alone:
    /// the classifier answers Unknown for them, and only the text fallbacks may report ConnectionLost / LoggedInElsewhere.
    /// </summary>
    public enum ScreenId
    {
        Unknown = 0,
        /// <summary>A frame that is not the 1080x1920 portrait game frame: the BlueStacks launcher or the Google Play page.</summary>
        Landscape,
        Loading,
        Home,
        /// <summary>The "Offline Reward" popup (shown on every game start, or from the home hammer).</summary>
        OfflineReward,
        /// <summary>The "i" popup of the player's own card (opened from Home).</summary>
        OwnProfile,
        /// <summary>An opponent's card (opened from Choose an Opponent).</summary>
        OpponentProfile,
        PvpLeague,
        ChooseOpponent,
        PvpBattle,
        /// <summary>The "Result" popup after a PvP fight.</summary>
        PvpResult,
        Skills,
        Pets,
        /// <summary>
        /// The egg popup opened from a pet slot: both the "ready" egg (progress bar full, Hatch) and the empty-slot popup
        /// (next egg from the inventory, Hatch). <see cref="Readers.EggPopup"/> tells them apart.
        /// </summary>
        PetReady,
        /// <summary>
        /// A pet's info popup on the Pets page (live 2026-11-19, research\live-w19): rarity and name, flat damage and health, two substat lines, an Upgrade
        /// button (FORBIDDEN, it spends) and Equip (blue) or Remove (red) beside it; the close X sits where the egg popup's does. <see cref="Readers.PetInfo"/> reads it.
        /// </summary>
        PetInfo,
        /// <summary>The near-black screen that shows a hatched pet; one tap dismisses it.</summary>
        PetReveal,
        /// <summary>The Tech Tree tab: the cards (Forge, Power, Skills Pets &amp; Tech, Sigma).</summary>
        TechRoot,
        /// <summary>One tree's scrolling page (Power, Forge, ...).</summary>
        TechTree,
        /// <summary>The panel of one tech node.</summary>
        TechPanel,
        Dungeons,
        DungeonModal,
        DungeonBattle,
        DungeonResult,
        /// <summary>The "Probability Information" panel of the Forge Level button.</summary>
        ForgePanel,
        /// <summary>The equipped-versus-new item popup after forging one item.</summary>
        ForgedItem,
        AutoForge,
        ClanJoin,
        /// <summary>
        /// The clan page with the Members tab selected (live 2026-11-05, <c>w5-clan-members.png</c>): the clan header, the announcement, the
        /// member rows and the tab bar (Members / Missions / locked / War), with the red X in the clan slot of the bottom bar. The X is the way out.
        /// </summary>
        ClanMembers,
        ClanMemberPopup,
        /// <summary>The shop. FORBIDDEN: recognised only so that nothing is ever tapped there.</summary>
        Shop,
        /// <summary>The "Maintenance!" announcement popup.</summary>
        Maintenance,
        /// <summary>Servers unavailable / connection lost ("Tap to reconnect").</summary>
        ConnectionLost,
        LoggedInElsewhere,
        Ad,
        /// <summary>The season fairy popup (name, level, effect, Upgrade).</summary>
        FairyPopup,
        /// <summary>"Change your Fairy!" with left/right arrows and a Choose button.</summary>
        FairyChooser,
        /// <summary>The Progress Pass popup (free and premium reward tracks).</summary>
        ProgressPass,
        /// <summary>
        /// The Probability Information panel when its bottom shows a blue, gem-free ACTION button that reads Tier Up, Start Upgrade or
        /// Upgrade (the finished upgrade's claim). The action sits where Skip (gems) sits in <see cref="ForgePanel"/>, so a panel with Skip,
        /// "Upgrade in progress", a grey button or anything unrecognised stays <see cref="ForgePanel"/>, where only Close is tappable.
        /// </summary>
        ForgeUpgrade,
        /// <summary>
        /// The clan page with a tab other than Members selected (Missions with its Rally buttons, War, ...). Appended at the end of the enum
        /// (2026-11-05) so every stored value keeps its number. Only the tab bar and the red X of the clan slot may be tapped here.
        /// </summary>
        ClanOtherTab,
        /// <summary>
        /// Home while the game's own Auto Forge is running (live 2026-11-11, <c>w11-auto-forge-running.png</c>): the equipment panel, the Forge Level
        /// button and the navigation bar as on Home, but the blue Auto button is replaced by a bare spinning-arrows icon on the grey panel. Only that
        /// icon (which stops the run) may be tapped; nothing else is, because the run is spending hammers and selling items by itself.
        /// Appended at the end of the enum so every stored value keeps its number.
        /// </summary>
        AutoRunning,
        /// <summary>
        /// The clan page with the War tab selected and a war running (live 2026-11-11, <c>research\live-w11\war</c>): "War Progress", the day, both
        /// clans' scores, the day's action rows and the Rewards / Days &amp; Results buttons. Appended at the end of the enum so every stored value
        /// keeps its number. Only the tab bar, the clan X, Rewards and Days &amp; Results may be tapped; the rows are text.
        /// </summary>
        ClanWar,
        /// <summary>The "War Results" popup (Days &amp; Results): days won, one row per day with a link to that day's actions.</summary>
        WarResults,
        /// <summary>The "Day N Actions" popup opened from a row of <see cref="WarResults"/> (a popup over a popup).</summary>
        WarDay,
        /// <summary>The "Tier-E War Rewards" popup: total points, the milestone track and the rewards for a win or a loss now.</summary>
        WarRewards,
        /// <summary>
        /// A game announcement (live 2026-11-11, "Skin Giveaway!"): a centred white panel with a dark outline over a dimmed backdrop, a title, a body text and
        /// exactly ONE blue Okay button; no close X, no second button, no price or gem icon, no words about buying or spending. Only then may the navigator
        /// close it with one verified tap on Okay. Appended at the end of the enum so every stored value keeps its number.
        /// </summary>
        Announcement,
        /// <summary>
        /// The game's forced update page (live 2026-11-16 05:17, <c>research\live-w16\w16-update-required.png</c>): a near-black full screen with the white title
        /// "Update required!", "Please update your game to continue playing.", ONE wide blue Update button in the middle, "Can't see the update? Try restarting your
        /// app store and checking again." under it and a small blue Support button at the bottom. A NO-TAP screen: Update (it opens the store) and Support are never
        /// pressed, nothing is. The round pauses until the owner has updated the game. Appended at the end of the enum so every stored value keeps its number.
        /// </summary>
        UpdateRequired,
        /// <summary>
        /// The Mounts popup over Home (live 2026-11-25, research\live-w25), opened from the equipped mount's tile on Home: a white panel titled "Mounts" with the
        /// mount-key balance, a scrolling five-column grid of owned mounts, Summon x1 (FORBIDDEN, it spends mount keys), the x1 toggle and the summon odds "i".
        /// Its own red X sits at y 1552.
        /// </summary>
        Mounts,
        /// <summary>
        /// A mount's info popup over the Mounts popup (live 2026-11-25): the pet popup's very layout ("[Rare] Crab", flat damage and health, two substats,
        /// Upgrade FORBIDDEN, Equip blue or Remove red, the X at y 1404), drawn over the twice-dimmed screen. <see cref="Readers.MountInfo"/> reads it.
        /// </summary>
        MountInfo,
        /// <summary>
        /// The pet merge picker (0.6.8, the war clutch; live 2026-12-02, research\live-w49\clutch2), opened by Upgrade on an equipped pet's popup: a grey header
        /// card with the pet, its xp bar and the header Upgrade (grey until a pet is picked, then blue; it merges at once, no confirmation), four rarity
        /// paws (never pressed), and a scrolling grid of the other pets and eggs; its red X at y 1710 over a black backdrop. Only the X, the header Upgrade
        /// with exactly one picked pet, and a free Common pet tile are ever pressed. Appended at the end of the enum so every stored value keeps its number.
        /// </summary>
        PetMerge,
        /// <summary>
        /// The mount merge picker (0.6.9, the war clutch; live 2026-12-02 research\live-w49\clutch 16..24 and 2026-12-02 clutch3), opened by Upgrade on the
        /// equipped mount's popup: the pet picker's layout with two quick-select horseshoes (never pressed) instead of the paws. Only the X, the header
        /// Upgrade with exactly one picked mount, and a free Common mount tile are ever pressed. Appended so every stored value keeps its number.
        /// </summary>
        MountMerge,
        /// <summary>
        /// The clan page's Rallies list (0.6.13; live 2026-12-03, research\live-w49\rally), opened by the rally icon in Home's left column: the clan tab bar
        /// with Missions selected, the Missions | Rallies switch above it with Rallies selected, the white "Rallies" page with a Collect All button
        /// (only while rewards wait), grey reward rows with Collect, and one card per rally with a Join, Leave (red, already joined) or Dismiss (finished)
        /// button. Only the clan X, Collect All, and a verified blue Collect, Dismiss or Join are pressed. Appended so every stored value keeps its number.
        /// </summary>
        ClanRallies
    }

    /// <summary>The answer of <see cref="ScreenClassifier.Classify"/>.</summary>
    public sealed class Classification
    {
        public Classification(ScreenId id, double confidence, string why)
        {
            Id = id; Confidence = confidence; Why = why ?? "";
        }

        public ScreenId Id { get; private set; }
        /// <summary>0..1. Only values at or above <see cref="ScreenClassifier.Trusted"/> may be acted on.</summary>
        public double Confidence { get; private set; }
        /// <summary>Short explanation for logs and diagnostics (which anchors decided).</summary>
        public string Why { get; private set; }

        public bool IsKnown { get { return Id != ScreenId.Unknown; } }

        /// <summary>
        /// For <see cref="ScreenId.Home"/> (0.3.8): a forged item waits on the anvil (live 2026-11-11, after the game crashed in the middle of an Auto Forge run): an item card
        /// with a red dot sits where the anvil and its hammer count belong, so the hammer count cannot be read. One verified tap on the card (<c>Catalog.Home.WaitingItem</c>)
        /// opens the usual forged-item popup. A Home variant, not a screen: everything else on Home works as before.
        /// </summary>
        public bool ItemWaiting { get; internal set; }

        /// <summary>
        /// For <see cref="ScreenId.PvpLeague"/> (0.3.12): the season is over (live 2026-11-15 19:06 to 2026-11-16 19:00 ET, the Monday break): the league page shows
        /// black "Season has ended!" text on its grey band where the blue Challenge button belongs, and "New Season in: 13h 1m" under the league name. Nothing can be
        /// fought until the new season starts; the page can still be read and left with the nav X.
        /// </summary>
        public bool SeasonEnded { get; internal set; }

        /// <summary>
        /// For <see cref="ScreenId.ClanWar"/> (0.3.12): the war is over (live 2026-11-16, the Monday break): "Final Result" where "Day N" was, "WIN!" and the final score
        /// "13 : 0", "War has ended!", "+5 Tier Points" and "Next War begins in: 13h 57s". The loser's half of the header turns navy (seen: the winner's half stays,
        /// ours blue). The Rewards and Days &amp; Results buttons work as during the war.
        /// </summary>
        public bool WarEnded { get; internal set; }

        /// <summary>
        /// The dark "Servers under maintenance! Please come back later. / Tap to reconnect" screen (live 2026-11-05 09:59-10:54).
        /// It is classified as <see cref="ScreenId.ConnectionLost"/> because only "Tap to reconnect" leaves it, but the caller should
        /// wait minutes, not seconds, between reconnect taps while it shows.
        /// </summary>
        public bool ServerMaintenance { get; internal set; }

        /// <summary>
        /// The white maintenance announcement with an Okay button ("Maintenance! ... In about 5 minutes", or the 2026-11-05 "Notice: We
        /// will be taking down the servers in a few minutes for some maintenance"). Acknowledging it is safe and the game may keep showing
        /// it until it is acknowledged, so the navigator dismisses it once (see <see cref="NavOptions.DismissAnnouncement"/>).
        /// </summary>
        public bool Announcement { get; internal set; }

        /// <summary>For an <see cref="Announcement"/>: the located Okay button (notices differ in height, so it moves) and the words read
        /// on the panel (used to tell one notice of a queue from the next).</summary>
        public Rect Button { get; internal set; }
        public string Text { get; internal set; }
        /// <summary>For an <see cref="Announcement"/>: the top edge of its white panel (with <see cref="Button"/>, the notice's layout).</summary>
        public int PanelTop { get; internal set; }

        /// <summary>For <see cref="ScreenId.Announcement"/>: the title line read on the panel (may be empty when the text could not be read).</summary>
        public string Title { get; internal set; }

        /// <summary>
        /// Set (with <see cref="Title"/> and <see cref="Text"/>) on an Unknown answer for a panel that has the shape of an announcement but whose
        /// words mention buying or spending: why it is left alone. Nothing is tapped; the round fails with a saved picture as for any unknown dialog.
        /// </summary>
        public string AnnouncementRefusal { get; internal set; }

        /// <summary>
        /// Set on an Unknown answer (0.6.0) when the frame matches a screen the owner taught with "Teach this screen". The answer stays Unknown, so nothing
        /// may be tapped on it except that screen's one taught close button, through <see cref="SafeInput.TapTaughtClose"/>.
        /// </summary>
        public AnvilAide.Teach.TaughtScreen Taught { get; internal set; }

        /// <summary>
        /// For <see cref="ScreenId.ForgePanel"/> and <see cref="ScreenId.ForgeUpgrade"/>: the centre y of the panel's red close button as
        /// measured on this frame (the panel's height follows its content, so it is not a constant). 0 when unknown.
        /// </summary>
        public int CloseY { get; internal set; }

        /// <summary>For <see cref="ScreenId.ForgeUpgrade"/>: the located action button (<see cref="Button"/> is set too).</summary>
        public Rect Action { get { return Button; } }

        public override string ToString()
        {
            return Id + " (" + Confidence.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + ") " + Why;
        }
    }
}
