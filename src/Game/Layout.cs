using System;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>
    /// Coordinates shared by the classifier, the catalog and the readers (1080x1920 reference frame; see SCREENS.md).
    /// Everything here was measured on the captures in research\captures.
    /// </summary>
    public static class Layout
    {
        // ---- bottom navigation (y 1765..1855): PvP league, Dungeons, Skills/Pets/Tech, Clan, Shop.
        public static readonly int[] NavX = { 108, 322, 540, 757, 970 };
        public const int NavY = 1810;
        public const int PvpSlot = 0, DungeonsSlot = 1, PanelSlot = 2, ClanSlot = 3, ShopSlot = 4;
        public static Rect NavSlot(int slot) { return new Rect(NavX[slot] - 50, 1765, 100, 90); }

        // ---- the round red close button that every popup has below its panel (110 px wide, 96 px tall).
        public const int CloseX = 540;
        public const int CloseHalfHeight = 48;

        // The close button's centre y on each popup (measured on the captures, +-2 px).
        public const int OfflineCloseY = 1480, ProfileCloseY = 1632, EggCloseY = 1404, TechPanelCloseY = 1277, DungeonModalCloseY = 1429,
            ChooseOpponentCloseY = 1653, PvpResultCloseY = 1255, ClanJoinCloseY = 1625, ForgePanelCloseY = 1715, AutoForgeCloseY = 1760,
            FairyCloseY = 1390, FairyChooserCloseY = 1585, ProgressPassCloseY = 1649, NavCloseY = 1805;

        // ---- Skills / Pets / Tech tab bar (y 1668)
        public static readonly Rect TabSkills = new Rect(120, 1650, 200, 36);
        public static readonly Rect TabPets = new Rect(450, 1650, 180, 36);
        public static readonly Rect TabTech = new Rect(760, 1650, 200, 36);
        public const int TabY = 1668;
        public static readonly int[] TabX = { 218, 540, 860 };

        // ---- the clan page (live 2026-11-05, research\live-w5): a full-screen page with the red X in the clan slot of the bottom bar and its own
        // tab bar at y 1668: Members (178), Missions (420), a locked tab (660), War (900). The selected tab is blue and a little taller.
        // The bands are thin strips inside the tab pill (above the words and the lock icon): blue when that tab is selected, near black otherwise.
        public static readonly Rect[] ClanTabBands = { new Rect(70, 1643, 215, 7), new Rect(322, 1643, 200, 7), new Rect(565, 1643, 190, 7), new Rect(810, 1643, 190, 7) };
        public const int ClanMembersTabIndex = 0;
        /// <summary>The Missions tab (its Rallies list holds the clan's rallies, 0.6.13).</summary>
        public const int ClanMissionsTabIndex = 1;
        // ---- the Rallies list (live 2026-12-03, research\live-w49\rally): the Missions | Rallies switch above the clan tab bar, its red back arrow, the title.
        public static readonly Rect RalliesSwitchOn = new Rect(550, 1460, 225, 45);
        public static readonly Rect RalliesSwitchOff = new Rect(305, 1460, 215, 45);
        public static readonly Rect RalliesBackArrow = new Rect(30, 1490, 85, 62);
        public static readonly Rect RalliesTitle = new Rect(440, 30, 200, 80);
        /// <summary>The top of the tab bar (a selected tab reaches up to y 1632): everything above it on a clan page is page content.</summary>
        public const int ClanTabBarTop = 1632;
        /// <summary>Where the Members tab sits (its tap box) and the words of its label.</summary>
        public static readonly Rect ClanMembersTab = new Rect(70, 1645, 215, 50);
        public static readonly Rect ClanMembersTabWord = new Rect(105, 1652, 150, 34);
        /// <summary>The member list's viewport on the Members tab: white between y 470 and the grey band at about 1586.</summary>
        public const int ClanListTop = 470, ClanListBottom = 1584;

        // ---- the clan war (live 2026-11-11, research\live-w11\war). The War tab is the fourth tab of the clan page's tab bar.
        public const int ClanWarTabIndex = 3;
        public static readonly Rect ClanWarTab = new Rect(805, 1645, 200, 50);
        public static readonly Rect ClanWarTabWord = new Rect(850, 1652, 110, 34);
        /// <summary>The two blue buttons under the day's action list (Rewards x 566..744, Days &amp; Results x 774..950, both y 1462..1558).</summary>
        public static readonly Rect WarRewardsButton = new Rect(570, 1466, 170, 86);
        public static readonly Rect WarDaysButton = new Rect(778, 1466, 168, 86);
        /// <summary>The action list's viewport on the War page: rows start at y 628 (80.7 px pitch) and the page clips them at about y 1416.</summary>
        public const int WarListTop = 620, WarListBottom = 1416;
        /// <summary>The red X of each war popup: centre y of the red disc as FrameFacts.CloseButtonY measures it (the drawn button with its shadow reads about 7 px lower).</summary>
        public const int WarResultsCloseY = 1571, WarDayCloseY = 1488, WarRewardsCloseY = 1530;
        /// <summary>The War Results rows: the day link (underlined "Day N") of each row sits at x 240 and these y.</summary>
        public static readonly int[] WarDayLinkY = { 928, 1027, 1125, 1222, 1320, 1418 };
        public const int WarDayLinkX = 240;
        /// <summary>The Day N Actions popup's list: rows x 175..905, first row at y 564, the Result block under the list from y 1270.</summary>
        public const int WarDayListTop = 560, WarDayListBottom = 1268;

        // ---- Home
        public static readonly Rect HomeForgeLevelButton = new Rect(700, 1515, 100, 60);
        public static readonly Rect HomeAutoButton = new Rect(870, 1515, 70, 60);
        /// <summary>Where the spinning-arrows icon of a running Auto Forge sits (it replaces the blue Auto button, on the bare grey panel).</summary>
        public static readonly Rect HomeAutoSpinner = new Rect(868, 1512, 74, 66);
        public static readonly Rect HomeInfoButton = new Rect(130, 1430, 60, 60);

        // ---- an item waiting on the anvil (live 2026-11-11, research\live-w11\anvil-waiting): an item card (black outline x 468..611, y 1466..1608, rarity-coloured
        // fill, the item art, a star under it, a red dot at its top-right) sits where the anvil and its hammer count normally are.
        /// <summary>The whole card with its outline (where the anvil sits).</summary>
        public static readonly Rect HomeWaitingCard = new Rect(468, 1466, 144, 143);
        /// <summary>The tap box on the front card (tap at 500,1535): on the card and clear of its red dot both for one card (x 468..611) and for a stack of kept items,
        /// whose front card moves left as the stack grows (x 399..541 with about a dozen, live 2026-11-19, research\live-w19\anvil-stack).</summary>
        public static readonly Rect HomeWaitingCardTap = new Rect(470, 1480, 60, 110);
        /// <summary>The tap box on the front card of a large stack (tap at 440,1535, 0.5.6): with about 18 kept items the front card is at x 370..512 (live 2026-11-26),
        /// left of the x 500 tap's reach. It covers front cards from x 328 to 420; the x 500 box covers 388 to 480.</summary>
        public static readonly Rect HomeWaitingStackTap = new Rect(410, 1480, 60, 110);
        /// <summary>The tap boxes on the front card of a still larger stack (live 2026-12-02 10:49: the front card at about x 324, left of the x 440 tap's reach, so the
        /// stack was not even recognised and the forge upgrade said "the hammer count could not be read"). Tap at 360,1535 covers front cards from x 248 to 340;
        /// tap at 280,1535 covers 168 to 260.</summary>
        public static readonly Rect HomeWaitingLargeStackTap = new Rect(330, 1480, 60, 110);
        public static readonly Rect HomeWaitingHugeStackTap = new Rect(250, 1480, 60, 110);

        // ---- Pets
        public static readonly Rect PetSlotLeft = new Rect(350, 1380, 125, 150);
        public static readonly Rect PetSlotRight = new Rect(531, 1380, 125, 150);
        public static readonly Rect PetLabelLeft = new Rect(330, 1500, 165, 60);
        public static readonly Rect PetLabelRight = new Rect(511, 1500, 165, 60);
        /// <summary>
        /// The egg slots sit in one row centred on x 502.5, 181 px apart (0.6.19, live 2026-12-07 research\live-w49\eggs3): two slots at 412 and 593, three at
        /// 322, 503 and 684 once the third is unlocked; Slot +1 sits one pitch right of the last slot. Over each slot hangs a lamp whose dark shade crosses
        /// y 1300 about 25 px left and right of the slot's centre, whatever the slot shows: that is how the layout is told.
        /// </summary>
        public const int PetSlotPitch = 181, PetLampY = 1300;
        public const double PetSlotRowCentre = 502.5;
        /// <summary>The egg slot layouts AA knows (measured live); any other count is read as "unknown" and nothing on the row is tapped.</summary>
        public static readonly int[] PetSlotCounts = { 2, 3 };
        public static int PetSlotCentreX(int index, int count) { return (int)Math.Round(PetSlotRowCentre + (index - (count - 1) / 2.0) * PetSlotPitch); }
        /// <summary>The label under a slot ("Empty", "Ready!", "2h 20m"): 165 x 60 centred under the slot; the two-slot rects are <see cref="PetLabelLeft"/> and <see cref="PetLabelRight"/>.</summary>
        public static Rect PetSlotLabel(int index, int count) { return new Rect(PetSlotCentreX(index, count) - 82, 1500, 165, 60); }
        /// <summary>"Slot +1 / 400 gems" with three slots (grey button x 810..918, y 1402..1494, its title above): FORBIDDEN.</summary>
        public static readonly Rect PetSlotPlus3 = new Rect(780, 1370, 180, 150);
        // ---- the pet grid on the Pets page (live 2026-11-19, research\live-w19): five columns of 106 px tiles, a 165 px pitch, scrolling between y 165 and 897
        /// <summary>Left edge of each column's tiles.</summary>
        public static readonly int[] PetColumnX = { 157, 322, 486, 651, 816 };
        public const int PetTileSize = 106, PetPitch = 165, PetGridTop = 165, PetGridBottom = 897;
        /// <summary>The scrolling grid (registration viewport): the five columns between the top bar and the equipped strip.</summary>
        public static readonly Rect PetGrid = new Rect(150, 165, 790, 732);
        /// <summary>The white margin left of the tiles; nothing is drawn there unless something covers the grid (the "+468m" power toast after an Equip).</summary>
        public static readonly Rect PetGridMargin = new Rect(70, 170, 70, 720);

        // ---- a pet's info popup
        /// <summary>The close X: the egg popup's place.</summary>
        public const int PetInfoCloseY = EggCloseY;
        /// <summary>The blue Upgrade button (FORBIDDEN: it spends pet upgrade material).</summary>
        public static readonly Rect PetInfoUpgrade = new Rect(240, 1135, 250, 30);
        /// <summary>The sampled middle of the Equip (blue) / Remove (red) button (the whole button: x 562..859, y 1130..1270).</summary>
        public static readonly Rect PetInfoAction = new Rect(585, 1135, 250, 30);
        /// <summary>The popup's text: rarity and name, flat damage and health, the substat lines.</summary>
        public static readonly Rect PetInfoText = new Rect(330, 820, 610, 240);
        /// <summary>
        /// The lock at the popup's top right, the same place on a pet's and a mount's popup (live 2026-11-19 and 2026-11-25): unlocked it is a white open
        /// padlock on a blue square (x 882..926, y 800..832), locked a black closed padlock on the white panel. <see cref="PetInfoLockIcon"/> holds the
        /// square, <see cref="PetInfoPadlock"/> the closed padlock's body.
        /// </summary>
        public static readonly Rect PetInfoLockIcon = new Rect(884, 798, 46, 38);
        public static readonly Rect PetInfoPadlock = new Rect(892, 800, 28, 36);
        /// <summary>The icon tile with "Lv. N" or "Equipped" under the pet.</summary>
        public static readonly Rect PetInfoIconLabel = new Rect(160, 830, 170, 150);

        /// <summary>"Slot +1 / 200 gems": FORBIDDEN.</summary>
        public static readonly Rect PetSlotPlus = new Rect(690, 1380, 170, 140);

        // ---- Mounts (live 2026-11-25, research\live-w25): a popup over Home, opened from the equipped mount's tile
        /// <summary>The equipped mount's wide tile on Home (second equipment row, x 635..938, y 1281..1416); its black outline is checked before a tap.</summary>
        public static readonly Rect HomeMountTile = new Rect(635, 1281, 303, 135);
        /// <summary>The Mounts popup's own red X (the round button under its panel).</summary>
        public const int MountsCloseY = 1552;
        /// <summary>Left edge of each column's tiles: five columns of 105 px tiles, a 152 px pitch both ways.</summary>
        public static readonly int[] MountColumnX = { 184, 336, 487, 639, 791 };
        public const int MountTileSize = 105, MountPitch = 152, MountGridTop = 533, MountGridBottom = 1251;
        /// <summary>The scrolling grid (registration viewport): the five columns between the key balance and the Summon row.</summary>
        public static readonly Rect MountGrid = new Rect(180, 533, 720, 718);
        /// <summary>The white panel margin left of the tiles (x 132..183); nothing is drawn there unless something covers the grid.</summary>
        public static readonly Rect MountGridMargin = new Rect(140, 540, 40, 700);
        /// <summary>The "Mounts" title, white panel around it (dark letters on white).</summary>
        public static readonly Rect MountsTitle = new Rect(430, 405, 220, 50);
        /// <summary>Summon x1 (FORBIDDEN: it spends mount keys), the x1 toggle, the summon level and its "i", the key balance and its plus.</summary>
        public static readonly Rect MountsSummonRow = new Rect(132, 1255, 815, 200);
        public static readonly Rect MountsKeyBalance = new Rect(430, 465, 220, 70);
        /// <summary>The Skills tab's Summon row (0.6.8; live 2026-12-02 clutch2): the x5 toggle (x 278..372), Summon x5 (x 393..688, y 1420..1555) with its red
        /// dot, and the odds "i" with the summon level (x ~760..860). Above it Upgrade All / Quick Equip end at about y 1310; below it the tab bar starts at 1645.</summary>
        public static readonly Rect SkillsSummonRow = new Rect(132, 1395, 815, 190);

        // ---- the pet merge picker (0.6.8; live 2026-12-02 clutch2): white panel x 140..940, y 213..1706 on black; red X at y 1710
        public const int PetMergeCloseY = 1710;
        /// <summary>The header card's plain grey (183,183,183) right of the pet's icon, above its name.</summary>
        public static readonly Rect PetMergeHeader = new Rect(460, 240, 160, 14);
        /// <summary>The header's Upgrade button (x 718..887, y 539..614): grey (163) with nothing picked, blue (0,93,255) with a pick.</summary>
        public static readonly Rect PetMergeUpgrade = new Rect(722, 543, 160, 66);
        /// <summary>The Upgrade button's top band above its word (the letters start at y 564).</summary>
        public static readonly Rect PetMergeUpgradeTop = new Rect(728, 543, 148, 10);
        /// <summary>"Select pets to merge with" or "1 Selected", left of the Upgrade button.</summary>
        public static readonly Rect PetMergeSelected = new Rect(170, 545, 300, 66);
        /// <summary>The four rarity paws (pick every pet of a rarity: NEVER pressed): grey, blue, green and yellow at x 410, 496, 582, 668, y ~712.</summary>
        public static readonly Rect PetMergePaws = new Rect(360, 665, 360, 95);
        /// <summary>The grid's visible part, below the five dashes (y ~801) and down to the panel's bottom edge.</summary>
        public static readonly Rect PetMergeGrid = new Rect(185, 815, 710, 885);
        /// <summary>The white margin left of the tiles (x 144..186): the slow drag that scrolls the grid starts and ends here.</summary>
        public static readonly Rect PetMergeMargin = new Rect(148, 830, 32, 860);
        /// <summary>The five tile columns' centres.</summary>
        public static readonly int[] PetMergeColumnX = { 243, 392, 540, 689, 837 };

        // ---- the mount merge picker (0.6.9; live 2026-12-02 clutch 16..24, 2026-12-02 clutch3): the pet picker's panel, header, Upgrade, grid and margin, with
        // two horseshoes instead of the four paws and narrower columns (106 px tiles on a 144 px pitch, rows 180 px apart).
        /// <summary>The row of quick-select horseshoes, one per quality owned (each picks every free mount of its quality): 86 px apart, centred on x 539, y ~712.</summary>
        public static readonly Rect MountMergeHorseshoes = new Rect(360, 665, 360, 95);
        /// <summary>The horseshoes' centres for 2 and 3 qualities. Two were seen live (496 grey, 582 blue); three too (453 grey, 539 blue, 625 green, 2026-12-23;
        /// the same pitch and middle). Four would look like the pet picker, so that screen is not taken for the mount one.</summary>
        public static readonly int[][] MountMergeShoeX = { new[] { 496, 582 }, new[] { 453, 539, 625 } };
        /// <summary>The mount grid's visible part: the pet picker's, but it is cut at y ~1628 (a lower row shows only its top there; live clutch 22).</summary>
        public static readonly Rect MountMergeGrid = new Rect(185, 815, 710, 810);
        /// <summary>The five tile columns' centres of the mount merge grid.</summary>
        public static readonly int[] MountMergeColumnX = { 252, 396, 540, 684, 828 };

        // ---- the Skills tab's skill cards (0.6.9; live 2026-12-02 clutch3): five columns, up to four rows; under each card its copies bar, which is
        // green (about 30,230,30) only when the skill has the copies for its next level, and then Upgrade All levels it.
        public static readonly int[] SkillCardColumnX = { 206, 370, 534, 698, 862 };
        /// <summary>The middle of the first row's copies bars (y ~342..368) and the rows' pitch.</summary>
        public const int SkillBarFirstY = 355, SkillBarPitch = 186, SkillBarRows = 4;
        /// <summary>Upgrade All and Quick Equip (x ~295..790, y ~1240..1330): no pink gem may be drawn there.</summary>
        public static readonly Rect SkillsUpgradeRow = new Rect(280, 1220, 540, 120);

        // ---- Choose an Opponent rows
        public static readonly int[] OpponentRowY = { 712, 900, 1090, 1278, 1467 };
    }
}
