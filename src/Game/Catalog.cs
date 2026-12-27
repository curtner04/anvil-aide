using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>Verifier building blocks. Each verifier returns null when the target is really there, otherwise the reason.</summary>
    public static class V
    {
        public static Func<FrameFacts, string> Colour(Rect rect, PxTest test, double min, string what)
        {
            return f => f.Has(rect, test, min) ? null : what + " not seen in " + rect;
        }

        public static Func<FrameFacts, string> Any(string what, params Func<FrameFacts, string>[] options)
        {
            return f =>
            {
                string last = null;
                foreach (var o in options) { last = o(f); if (last == null) return null; }
                return what + " (" + last + ")";
            };
        }

        public static Func<FrameFacts, string> All(params Func<FrameFacts, string>[] checks)
        {
            return f =>
            {
                foreach (var c in checks) { string r = c(f); if (r != null) return r; }
                return null;
            };
        }

        /// <summary>The red round close button of a popup, centred at <paramref name="cy"/>.</summary>
        public static Func<FrameFacts, string> CloseButton(int cy)
        {
            Rect r = new Rect(Layout.CloseX - 55, cy - Layout.CloseHalfHeight, 110, 2 * Layout.CloseHalfHeight);
            return f => Px.Count(f.Frame, r, Px.StrongRed) >= 3000 ? null : "the red close button is not at y " + cy;
        }

        /// <summary>A bottom-navigation icon that is showing its normal (not X) face.</summary>
        public static Func<FrameFacts, string> NavIcon(int slot)
        {
            return f => f.NavLum(slot) >= 100 && f.NavCloseSlot != slot ? null : "navigation slot " + slot + " is not an idle icon";
        }

        /// <summary>A bottom-navigation slot that shows the red X (its panel is open).</summary>
        public static Func<FrameFacts, string> NavX(int slot)
        {
            return f => f.NavCloseSlot == slot ? null : "navigation slot " + slot + " does not show the red X";
        }

        /// <summary>
        /// A bottom-navigation slot showing the red round X WITH its white cross (not a red dot or the shop awning): at least 4500 red pixels in the
        /// slot (the X is about 6400) and at least 150 white pixels in its middle (about 410 on the clan page).
        /// </summary>
        public static Func<FrameFacts, string> NavCloseCircle(int slot)
        {
            Rect cross = new Rect(Layout.NavX[slot] - 35, 1780, 70, 60);
            return f =>
            {
                if (f.NavCloseSlot != slot) return "navigation slot " + slot + " does not show the red X";
                return Px.Count(f.Frame, cross, Px.BrightWhite) >= 150 ? null : "the red circle of slot " + slot + " has no white X";
            };
        }

        /// <summary>The OCR text of a crop contains a word (OCR slips tolerated). Fails when there is no OCR engine.</summary>
        public static Func<FrameFacts, string> Text(Rect rect, string word, int upscale = 2, OcrPreprocess pre = OcrPreprocess.None)
        {
            return f =>
            {
                if (f.Ocr == null) return "no text recognition available to read '" + word + "'";
                return f.TextHas(rect, word, upscale, pre) ? null : "'" + word + "' not read in " + rect + " (read '" + f.Text(rect, upscale, pre) + "')";
            };
        }
    }

    /// <summary>
    /// Everything the app is allowed to touch, by name: <see cref="Target"/>s per screen, <see cref="Zone"/>s that are never to be
    /// tapped (SCREENS.md "FORBIDDEN", AGENTS.md rules), and <see cref="Corridor"/>s for drags. Nothing outside this catalog can be tapped by task code.
    /// </summary>
    public static class Catalog
    {
        static ScreenId[] S(params ScreenId[] s) { return s; }

        static readonly ScreenId[] NavScreens = { ScreenId.Home, ScreenId.Skills, ScreenId.Pets, ScreenId.TechRoot, ScreenId.TechTree, ScreenId.Dungeons, ScreenId.PvpLeague };
        static readonly ScreenId[] PanelScreens = { ScreenId.Skills, ScreenId.Pets, ScreenId.TechRoot, ScreenId.TechTree };

        static Rect Around(int x, int y, int halfW, int halfH) { return new Rect(x - halfW, y - halfH, 2 * halfW, 2 * halfH); }

        /// <summary>The close button target of a popup.</summary>
        static Target CloseOf(string name, ScreenId screen, int cy)
        {
            return new Target(name, S(screen), Around(Layout.CloseX, cy, 50, 44), V.CloseButton(cy), null, "Round red X below the panel.");
        }

        // PxTests for verifiers
        static bool TabFaceTest(byte r, byte g, byte b) { return Px.BrightBlue(r, g, b) || (r < 40 && g < 45 && b < 70); }

        // ================================================================ bottom navigation
        public static class Nav
        {
            public static readonly Target Pvp = new Target("Nav.Pvp", NavScreens, Layout.NavSlot(Layout.PvpSlot), V.NavIcon(Layout.PvpSlot), null, "Skull and sword: the PvP league.");
            public static readonly Target Dungeons = new Target("Nav.Dungeons", NavScreens, Layout.NavSlot(Layout.DungeonsSlot), V.NavIcon(Layout.DungeonsSlot), null, "The dungeon door.");
            public static readonly Target Panel = new Target("Nav.Panel", NavScreens, Layout.NavSlot(Layout.PanelSlot), V.NavIcon(Layout.PanelSlot), null, "Opens Skills / Pets / Tech Tree (the last tab used).");
            public static readonly Target Clan = new Target("Nav.Clan", NavScreens, Layout.NavSlot(Layout.ClanSlot), V.NavIcon(Layout.ClanSlot), null, "The clan banner.");
            public static readonly Target ClosePvp = new Target("Nav.ClosePvp", S(ScreenId.PvpLeague), Layout.NavSlot(Layout.PvpSlot), V.NavX(Layout.PvpSlot), null, "The red X that replaced the PvP icon.");
            public static readonly Target CloseDungeons = new Target("Nav.CloseDungeons", S(ScreenId.Dungeons), Layout.NavSlot(Layout.DungeonsSlot), V.NavX(Layout.DungeonsSlot), null, "The red X that replaced the dungeon icon.");
            public static readonly Target ClosePanel = new Target("Nav.ClosePanel", PanelScreens, Layout.NavSlot(Layout.PanelSlot), V.NavX(Layout.PanelSlot), null, "The red X that replaced the Skills/Pets/Tech icon.");
            /// <summary>The only way out of the shop: its own red X. Every other point of the shop is forbidden.</summary>
            public static readonly Target CloseShop = new Target("Nav.CloseShop", S(ScreenId.Shop), Layout.NavSlot(Layout.ShopSlot), V.NavX(Layout.ShopSlot), null, "The red X that replaced the shop icon (leaves the shop, buys nothing).");
        }

        // ================================================================ Skills / Pets / Tech tabs
        public static class Tabs
        {
            static Func<FrameFacts, string> Face(Rect r) { return V.Colour(r, TabFaceTest, 0.5, "tab"); }
            public static readonly Target Skills = new Target("Tabs.Skills", PanelScreens, new Rect(120, 1645, 200, 46), Face(new Rect(120, 1650, 200, 36)));
            public static readonly Target Pets = new Target("Tabs.Pets", PanelScreens, new Rect(450, 1645, 180, 46), Face(new Rect(450, 1650, 180, 36)));
            public static readonly Target Tech = new Target("Tabs.Tech", PanelScreens, new Rect(760, 1645, 200, 46), Face(new Rect(760, 1650, 200, 36)));
        }

        // ================================================================ Home
        public static class Home
        {
            public static readonly Target OwnStats = new Target("Home.OwnStats", S(ScreenId.Home), Around(160, 1458, 24, 24), V.Colour(new Rect(150, 1448, 20, 20), A.Dark, 0.35, "the round info button"), null, "The small 'i' under the equipment grid: opens the own profile.");
            public static readonly Target OfflineHammer = new Target("Home.OfflineHammer", S(ScreenId.Home), Around(70, 990, 45, 40), V.Colour(new Rect(30, 950, 80, 80), A.Saturated, 0.1, "the offline-reward hammer"), null, "Opens the Offline Reward popup.");
            public static readonly Target Fairy = new Target("Home.Fairy", S(ScreenId.Home), Around(995, 395, 45, 50), V.Colour(new Rect(950, 345, 90, 100), A.Saturated, 0.08, "the season fairy"), null, "Opens the fairy popup (the owner: pressing fairy buttons is fine, Upgrade is not).");
            public static readonly Target ProgressPass = new Target("Home.ProgressPass", S(ScreenId.Home), Around(990, 565, 40, 40), V.Colour(new Rect(950, 525, 80, 80), A.Saturated, 0.08, "the progress pass icon"), null, "Opens the Progress Pass popup.");
            public static readonly Target ForgeLevel = new Target("Home.ForgeLevel", S(ScreenId.Home), Around(748, 1545, 52, 30), V.Colour(Layout.HomeForgeLevelButton, Px.BrightBlue, 0.3, "the Forge Level button"), null, "Opens Probability Information.");
            public static readonly Target AutoForge = new Target("Home.AutoForge", S(ScreenId.Home), Around(903, 1545, 38, 30), V.Colour(Layout.HomeAutoButton, Px.BrightBlue, 0.4, "the Auto button"), null, "Opens the Auto Forge popup.");
            /// <summary>The spinning-arrows icon of a running Auto Forge: tapping it stops the run (the tap itself spends nothing).</summary>
            public static readonly Target AutoForgeStop = new Target("Home.AutoForgeStop", S(ScreenId.AutoRunning), Around(903, 1550, 38, 32), f => ScreenClassifier.AutoSpinnerShown(f) ? null : "the spinning Auto icon is not seen in " + Layout.HomeAutoSpinner, null, "Stops the game's own Auto Forge run (the icon where the Auto button was).");
            public static readonly Target Anvil = new Target("Home.Anvil", S(ScreenId.Home), Around(540, 1525, 70, 45),
                V.All(V.Colour(new Rect(440, 1490, 200, 90), A.AnvilBrown, 0.08, "the anvil"), f => ScreenClassifier.ItemWaitingOnAnvil(f) ? "an item card waits where the anvil belongs" : null), "forge", "Forges one item for one hammer.");
            /// <summary>
            /// The item card that waits where the anvil and its hammer count belong: the item an interrupted Auto Forge run kept (live 2026-11-11), or the front card of the
            /// stack of kept targets an Auto Forge run with "Continue forging when target equipment is found" leaves (live 2026-11-19). Tapping it opens the usual
            /// forged-item popup, which is then decided as any other. Verified by the card itself (black outline, rarity-coloured sides, the red dot, no anvil) and by the
            /// tap landing on the front card. Spends nothing (no guard); the popup's Sell / Equip have their own guard.
            /// </summary>
            public static readonly Target WaitingItem = new Target("Home.WaitingItem", S(ScreenId.Home), Layout.HomeWaitingCardTap, f => ScreenClassifier.WaitingCardTapProblem(f, Layout.HomeWaitingCardTap.CenterX), null,
                "Opens the forged item that waits on the anvil (one kept item after the game closed during a run, or the front card of the stack of kept items an Auto Forge run leaves).", true);
            /// <summary>
            /// The same card when the stack is so large that its front card has moved left of <see cref="WaitingItem"/>'s reach (0.5.6; about 18 kept items put it at
            /// x 370, live 2026-11-26). Verified exactly like <see cref="WaitingItem"/>, for its own tap point.
            /// </summary>
            public static readonly Target WaitingStack = new Target("Home.WaitingStack", S(ScreenId.Home), Layout.HomeWaitingStackTap, f => ScreenClassifier.WaitingCardTapProblem(f, Layout.HomeWaitingStackTap.CenterX), null,
                "Opens the front card of a large stack of kept items on the anvil, whose front card sits left of Home.WaitingItem's tap.", true);

            /// <summary>
            /// The same card for a still larger stack (live 2026-12-02: front card at about x 324, out of reach of both taps above). Verified exactly like
            /// <see cref="WaitingItem"/>, each for its own tap point: x 360 (front cards x 248..340) and x 280 (x 168..260).
            /// </summary>
            public static readonly Target WaitingStackLarge = new Target("Home.WaitingStackLarge", S(ScreenId.Home), Layout.HomeWaitingLargeStackTap, f => ScreenClassifier.WaitingCardTapProblem(f, Layout.HomeWaitingLargeStackTap.CenterX), null,
                "Opens the front card of a very large stack of kept items on the anvil, whose front card sits left of Home.WaitingStack's tap.", true);
            public static readonly Target WaitingStackHuge = new Target("Home.WaitingStackHuge", S(ScreenId.Home), Layout.HomeWaitingHugeStackTap, f => ScreenClassifier.WaitingCardTapProblem(f, Layout.HomeWaitingHugeStackTap.CenterX), null,
                "Opens the front card of the largest stacks of kept items on the anvil, whose front card sits left of Home.WaitingStackLarge's tap.", true);

            /// <summary>The waiting-card target whose tap lands on the front card of this frame: <see cref="WaitingItem"/>, or for ever larger stacks
            /// <see cref="WaitingStack"/>, <see cref="WaitingStackLarge"/>, <see cref="WaitingStackHuge"/>. No frame, or no tap that fits: <see cref="WaitingItem"/> (whose own check then refuses).</summary>
            public static Target WaitingCardFor(FrameFacts f)
            {
                if (f == null || ScreenClassifier.WaitingCardTapProblem(f, Layout.HomeWaitingCardTap.CenterX) == null) return WaitingItem;
                foreach (Target t in new[] { WaitingStack, WaitingStackLarge, WaitingStackHuge })
                    if (ScreenClassifier.WaitingCardTapProblem(f, t.Rect.CenterX) == null) return t;
                return WaitingItem;
            }
            /// <summary>
            /// The equipped mount's wide tile on Home (live 2026-11-25): opens the Mounts popup. Verified by the tile's outline on its left and top edges
            /// (<see cref="ScreenClassifier.MountSlotProblem"/>): the solid black outline of a mount's tile, also when the purple glow of the stage behind it
            /// tints its lower part (live 2026-12-02 08:56..14:17, every Mounts run refused), or the grey dashes of the empty slot (no mount equipped).
            /// </summary>
            public static readonly Target Mount = new Target("Home.Mount", S(ScreenId.Home), Around(787, 1350, 60, 40), ScreenClassifier.MountSlotProblem,
                null, "Opens the Mounts popup (the equipped mount's tile, or the empty mount slot).");

            /// <summary>
            /// The rally icon in Home's left column (0.6.13; live 2026-12-03): built from <see cref="Readers.HomeRallyIcon"/> on the frame that found it, because
            /// the column's icons move. Verified on the fresh frame by finding the icon again (its red dot and the people under it) within 20 px. Opens the clan
            /// page's Rallies list; spends nothing.
            /// </summary>
            public static Target RallyIcon(RallyIconInfo icon)
            {
                int x = icon == null ? 0 : icon.TapX, y = icon == null ? 0 : icon.TapY;
                return new Target("Home.RallyIcon", S(ScreenId.Home), Around(x, y, 30, 30), f =>
                {
                    if (icon == null || !icon.Found) return "no rally icon was found";
                    RallyIconInfo now = Readers.HomeRallyIcon(f.Frame);
                    if (!now.Found) return "the rally icon with its red dot is not on Home";
                    return Math.Abs(now.TapX - x) <= 20 && Math.Abs(now.TapY - y) <= 20 ? null : "the rally icon moved to " + now.TapX + "," + now.TapY;
                }, null, "Opens the clan's Rallies list (the rally icon with its red dot in Home's left column).");
            }
        }

        // ================================================================ popups of Home
        public static class OfflineReward
        {
            public static readonly Target Collect = new Target("OfflineReward.Collect", S(ScreenId.OfflineReward), Around(540, 1245, 100, 28), V.Colour(new Rect(440, 1215, 200, 60), Px.BrightBlue, 0.3, "the blue Collect button (grey means already collected)"), null, "Collects the offline reward.");
            public static readonly Target Close = CloseOf("OfflineReward.Close", ScreenId.OfflineReward, Layout.OfflineCloseY);
        }

        public static class Profile
        {
            public static readonly Target CloseOwn = CloseOf("Profile.CloseOwn", ScreenId.OwnProfile, Layout.ProfileCloseY);
            public static readonly Target CloseOpponent = CloseOf("Profile.CloseOpponent", ScreenId.OpponentProfile, Layout.ProfileCloseY);
            /// <summary>The stat list: drag inside it to scroll (start and end both inside).</summary>
            public static readonly Corridor StatList = new Corridor("Profile.StatList", S(ScreenId.OwnProfile, ScreenId.OpponentProfile), new Rect(255, 1180, 650, 235), "Scroll the stat lines.");
        }

        public static class Fairy
        {
            public static readonly Target Close = CloseOf("Fairy.Close", ScreenId.FairyPopup, Layout.FairyCloseY);
            /// <summary>The blue icon at the top right of the fairy popup opens "Change your Fairy!" (only looks).</summary>
            public static readonly Target OpenChooser = new Target("Fairy.OpenChooser", S(ScreenId.FairyPopup), Around(895, 518, 30, 30), V.Colour(new Rect(870, 495, 50, 45), Px.BrightBlue, 0.3, "the change-fairy icon"), null, "Opens the fairy chooser.");
            public static readonly Target ChooserClose = CloseOf("Fairy.ChooserClose", ScreenId.FairyChooser, Layout.FairyChooserCloseY);
            public static readonly Target ChooserLeft = new Target("Fairy.ChooserLeft", S(ScreenId.FairyChooser), Around(315, 700, 30, 30), V.Colour(new Rect(290, 675, 50, 50), Px.BrightBlue, 0.3, "the left arrow"), null, "Shows the previous fairy (changes nothing).");
            public static readonly Target ChooserRight = new Target("Fairy.ChooserRight", S(ScreenId.FairyChooser), Around(765, 700, 30, 30), V.Colour(new Rect(740, 675, 50, 50), Px.BrightBlue, 0.3, "the right arrow"), null, "Shows the next fairy (changes nothing).");
            /// <summary>Switches the equipped fairy. Free in the game but the owner wants it off unless he enables it.</summary>
            public static readonly Target Choose = new Target("Fairy.Choose", S(ScreenId.FairyChooser), Around(540, 1360, 100, 25), V.Colour(new Rect(440, 1335, 200, 50), Px.BrightBlue, 0.3, "the blue Choose button (grey means already equipped)"), "fairy-change", "Equips the shown fairy.");
        }

        public static class ProgressPass
        {
            public static readonly Target Close = CloseOf("ProgressPass.Close", ScreenId.ProgressPass, Layout.ProgressPassCloseY);
        }

        // ================================================================ Skills
        public static class Skills
        {
            /// <summary>
            /// Upgrade All (0.6.9, the war clutch only; live 2026-12-02, research\live-w49\clutch3 02..03): levels every skill whose copies bar is full, at once,
            /// with no confirmation; it spends the skills' copies, not tickets (13.8k before and after) and never gems. Guard "skill-upgrade", enabled only with
            /// the War clutch and its "Upgrade skills" choice. Refused unless the fresh frame shows the button blue reading "Upgrade All", no pink gem mark on
            /// the Upgrade All / Quick Equip row, and at least one full green copies bar (so a press has something to level).
            /// </summary>
            public static readonly Target UpgradeAll = new Target("Skills.UpgradeAll", S(ScreenId.Skills), Around(408, 1282, 80, 28), f =>
            {
                if (!f.Has(new Rect(330, 1255, 160, 55), Px.BrightBlue, 0.3)) return "the Upgrade All button is not blue";
                if (Px.Count(f.Frame, Layout.SkillsUpgradeRow, Px.PinkGem) > SafeInput.GemPixelLimit) return "a pink gem mark is on the Upgrade All row";
                if (Readers.SkillsReady(f.Frame).Count == 0) return "no skill has the copies for its next level (no full green bar)";
                if (f.Ocr == null) return "no text recognition available to read 'Upgrade All'";
                Rect word = new Rect(300, 1245, 220, 75);
                return f.TextHas(word, "upgrade", 2, OcrPreprocess.WhiteTextOnDark) || f.TextHas(word, "upgrade", 3, OcrPreprocess.WhiteTextOnDark) || f.TextHas(word, "upgrade")
                    ? null : "'Upgrade All' not read on the button";
            }, "skill-upgrade", "Upgrade All: levels the skills that have their copies (never tickets or gems).");

            /// <summary>
            /// Summon x5 (0.6.8, the war clutch only; live 2026-12-02, research\live-w49\clutch2): spends one price of skill tickets (182), never gems. Guard
            /// "skill-summon", enabled only with the War clutch and its "Summon skills" choice. Refused unless the fresh frame shows the toggle on x5 (Anvil
            /// Aide never presses the toggle), the button blue, the ticket balance and the price read, and no pink gem mark on the Summon row. The rest of the
            /// Summon row (the toggle, the "i") stays forbidden.
            /// </summary>
            public static readonly Target Summon = new Target("Skills.Summon", S(ScreenId.Skills), Around(540, 1482, 90, 28), f =>
            {
                SkillSummonInfo s = Readers.SkillSummon(f.Frame, f.Ocr);
                return s.Problem(0);
            }, "skill-summon", "Summon x5: spends skill tickets (never gems), only at x5 with a blue button.");
        }

        // ================================================================ Pets
        public static class Pets
        {
            static Func<FrameFacts, string> SlotReady(Rect label)
            {
                // "Ready!" is green; "Empty" is white text read by OCR. A timer label means the egg is still hatching: never tap it.
                return f =>
                {
                    if (f.Has(label, Px.BrightGreen, 0.04)) return null;
                    if (f.Ocr != null && f.TextHas(label, "empty")) return null;
                    return "the slot label reads neither Ready! nor Empty";
                };
            }

            /// <summary>The slot row must show this many slots on the fresh frame (0.6.19): a slot of one layout is never tapped on the other.</summary>
            static Func<FrameFacts, string> SlotLayout(int count)
            {
                return f =>
                {
                    int n = Readers.EggSlotCount(f.Frame);
                    return n == count ? null : "the Pets tab shows " + (n == 0 ? "an egg slot row AA does not know" : n + " egg slots") + ", not " + count;
                };
            }

            static Target MakeSlot(int index, int count)
            {
                string name = count == 2 ? (index == 0 ? "Pets.LeftSlot" : "Pets.RightSlot") : "Pets.Slot" + (index + 1) + "of" + count;
                string label = PetsInfo.SlotName(index, count);
                return new Target(name, S(ScreenId.Pets), Around(Layout.PetSlotCentreX(index, count), 1440, 62, 70),
                    V.All(SlotLayout(count), SlotReady(Layout.PetSlotLabel(index, count))), null,
                    char.ToUpperInvariant(label[0]) + label.Substring(1) + " egg slot of " + count + ": only when its label says Ready! or Empty.");
            }

            public static readonly Target LeftSlot = MakeSlot(0, 2);
            public static readonly Target RightSlot = MakeSlot(1, 2);
            public static readonly Target Slot1of3 = MakeSlot(0, 3), Slot2of3 = MakeSlot(1, 3), Slot3of3 = MakeSlot(2, 3);

            /// <summary>The egg slot <paramref name="index"/> (0 = left) of a row of <paramref name="count"/> slots (2 or 3).</summary>
            public static Target Slot(int index, int count)
            {
                if (count == 2) return index == 0 ? LeftSlot : RightSlot;
                if (count == 3 && index >= 0 && index < 3) return index == 0 ? Slot1of3 : index == 1 ? Slot2of3 : Slot3of3;
                throw new ArgumentOutOfRangeException("count", "no egg slot " + index + " of " + count);
            }

            /// <summary>
            /// The slow drag that scrolls the pet grid: the white margin left of the tiles (x 60..140), where nothing is drawn. An upward drag of 330 px over
            /// 900 ms moves the grid about 480 px (live 2026-11-19). DRAG only, never a tap.
            /// </summary>
            public static readonly Corridor Grid = new Corridor("Pets.Grid", S(ScreenId.Pets), new Rect(60, 170, 80, 720), "Drag the white margin left of the pet grid to scroll it; measure the move with Readers.PetGridShifts.", 600);

            /// <summary>
            /// A pet tile found by <see cref="Readers.PetTiles"/>. Opening a pet's info popup is free; the tap is refused unless a pet tile is drawn at this very place
            /// on the fresh frame (an egg, a half-scrolled tile or a grid covered by the power toast is not tapped).
            /// </summary>
            public static Target Tile(Rect tile)
            {
                return new Target("Pets.Tile@" + tile.CenterX + "," + tile.CenterY, S(ScreenId.Pets), Around(tile.CenterX, tile.CenterY, 30, 30), f =>
                {
                    if (Readers.PetGridCovered(f.Frame)) return "something covers the pet grid (the power toast)";
                    foreach (Rect t in Readers.PetTiles(f.Frame))
                        if (Math.Abs(t.X - tile.X) <= 4 && Math.Abs(t.Y - tile.Y) <= 8) return null;
                    return "no pet tile at " + tile;
                }, null, "Opens the pet's info popup.");
            }

            /// <summary>
            /// An unhatched egg in the Pets list (<see cref="Readers.EggCells"/>, 0.6.1). The tap opens that egg's popup (the same egg popup as an empty
            /// slot's: name, hatch time, Hatch and its X; live 2026-11-28 e03) and spends nothing; only the popup's verified blue Hatch starts the egg. Refused
            /// unless an egg is drawn at this very place on the fresh frame (a pet tile, a half-scrolled egg or a covered grid is not tapped).
            /// </summary>
            public static Target Egg(Rect cell)
            {
                return new Target("Pets.Egg@" + cell.CenterX + "," + cell.Y, S(ScreenId.Pets), Around(cell.CenterX, cell.Y + 50, 25, 25), f =>
                {
                    if (Readers.PetGridCovered(f.Frame)) return "something covers the pet grid (the power toast)";
                    foreach (Rect e in Readers.EggCells(f.Frame))
                        if (Math.Abs(e.X - cell.X) <= 4 && Math.Abs(e.Y - cell.Y) <= 8) return null;
                    return "no egg at " + cell;
                }, null, "Opens that egg's popup.");
            }
        }

        /// <summary>
        /// A pet's info popup (live 2026-11-19). Its Upgrade button (x 220..517, y 1130..1270) spends pet upgrade material and is FORBIDDEN: the zone covers
        /// the whole screen except the close X and the Equip / Remove button. Equip and Remove change the equipped pets and need the "pets" guard.
        /// </summary>
        public static class PetInfo
        {
            static Func<FrameFacts, string> Action(PxTest colour, string colourName, string word)
            {
                return f =>
                {
                    bool remove;
                    if (!ScreenClassifier.PetInfoShown(f, out remove)) return "the pet info popup is not shown";
                    if (!f.Has(Layout.PetInfoAction, colour, 0.8)) return "the right button is not " + colourName;
                    if (f.Ocr == null) return "no text recognition available to read '" + word + "'";
                    return f.TextHas(new Rect(580, 1150, 260, 100), word) ? null : "'" + word + "' not read on the right button";
                };
            }

            public static readonly Target Equip = new Target("PetInfo.Equip", S(ScreenId.PetInfo), Around(711, 1200, 130, 55), Action(Px.BrightBlue, "blue", "equip"), "pets", "Equips this pet (the blue button right of Upgrade).");
            public static readonly Target Remove = new Target("PetInfo.Remove", S(ScreenId.PetInfo), Around(711, 1200, 130, 55), Action(Px.StrongRed, "red", "remove"), "pets", "Unequips this pet (the red button right of Upgrade).");
            public static readonly Target Close = CloseOf("PetInfo.Close", ScreenId.PetInfo, Layout.PetInfoCloseY);

            /// <summary>
            /// Upgrade on an EQUIPPED pet's popup (0.6.8, the war clutch's pet merges only; live 2026-12-02, research\live-w49\clutch2 05): it only opens the
            /// merge picker (<see cref="ScreenId.PetMerge"/>), which spends nothing until its own Upgrade. Guard "pet-merge". Refused unless the popup shows
            /// the red Remove (the pet is equipped, so it is the one that gains), the blue left button reads "Upgrade", and no pink gem mark is on the popup.
            /// </summary>
            public static readonly Target Upgrade = new Target("PetInfo.Upgrade", S(ScreenId.PetInfo), Around(368, 1200, 90, 40), f =>
            {
                bool remove;
                if (!ScreenClassifier.PetInfoShown(f, out remove)) return "the pet info popup is not shown";
                if (!remove) return "the pet is not equipped (only an equipped pet is upgraded)";
                if (Px.Count(f.Frame, new Rect(140, 760, 800, 560), Px.PinkGem) > SafeInput.GemPixelLimit) return "a pink gem mark is on the popup";
                if (f.Ocr == null) return "no text recognition available to read 'Upgrade'";
                return f.TextHas(new Rect(240, 1150, 260, 100), "upgrade") ? null : "'Upgrade' not read on the left button";
            }, "pet-merge", "Opens the merge picker of the equipped pet (spends nothing by itself).");

            /// <summary>Where the padlock is tapped: inside its blue square (x 882..926, y 800..832). Declared before <see cref="Lock"/>, which uses it.</summary>
            internal static readonly Rect LockTap = Around(906, 816, 14, 11);

            /// <summary>
            /// The padlock at the popup's top right (0.5.5, the owner 2026-11-25: "Locking just requires pressing the lock icon"). Only ever LOCKS: refused unless the
            /// fresh frame shows the open padlock on its blue square, so a locked pet is never unlocked. Guard "pet-lock" (Auto lock).
            /// </summary>
            public static readonly Target Lock = new Target("PetInfo.Lock", S(ScreenId.PetInfo), LockTap, f =>
            {
                bool remove;
                if (!ScreenClassifier.PetInfoShown(f, out remove)) return "the pet info popup is not shown";
                return LockVerifier(f);
            }, "pet-lock", "Locks this pet (the open padlock on blue at the top right). Never unlocks.");

            /// <summary>The padlock may be pressed only while it shows unlocked (an open padlock on a blue square).</summary>
            internal static string LockVerifier(FrameFacts f)
            {
                bool? locked = Readers.PopupLocked(f.Frame);
                if (locked == true) return "it is locked already (pressing it would unlock it)";
                if (locked == null) return "the padlock is not clear";
                return null;
            }
        }

        // ================================================================ the pet merge picker (0.6.8, the war clutch; live 2026-12-02, research\live-w49\clutch2)
        /// <summary>
        /// The merge picker of the equipped pet (<see cref="ScreenId.PetMerge"/>). The war clutch picks ONE free Common pet (never an egg, a Locked or an
        /// Equipped one, never with the rarity paws) and presses the header Upgrade, which merges at once (no confirmation, live 09). Everything else on the
        /// screen is forbidden: the paws, the header card and the panel's edges.
        /// </summary>
        public static class PetMerge
        {
            public static readonly Target Close = CloseOf("PetMerge.Close", ScreenId.PetMerge, Layout.PetMergeCloseY);

            /// <summary>The slow drag that scrolls the grid: the white margin left of the tiles (live 16, 17: x 164 scrolls it). DRAG only, never a tap.</summary>
            public static readonly Corridor Grid = new Corridor("PetMerge.Grid", S(ScreenId.PetMerge), Layout.PetMergeMargin, "Drag the white margin left of the merge grid to scroll it.", 600);

            /// <summary>
            /// A free Common pet found by <see cref="Readers.MergeFodderTiles"/>: picking it spends nothing. Guard "pet-merge". Refused unless the fresh frame
            /// is the picker with nothing picked yet (the header Upgrade grey) and a Common tile is drawn at this very place.
            /// </summary>
            public static Target Fodder(Rect tile)
            {
                return new Target("PetMerge.Fodder@" + tile.CenterX + "," + tile.CenterY, S(ScreenId.PetMerge), Around(tile.CenterX, tile.CenterY, 25, 25), f =>
                {
                    if (!ScreenClassifier.PetMergeShown(f)) return "the pet merge picker is not shown";
                    if (!Readers.MergeUpgradeGrey(f.Frame)) return "a pet is picked already (the header Upgrade is not grey)";
                    foreach (Rect t in Readers.MergeFodderTiles(f.Frame))
                        if (Math.Abs(t.X - tile.X) <= 4 && Math.Abs(t.Y - tile.Y) <= 10) return null;
                    return "no free Common pet at " + tile;
                }, "pet-merge", "Picks one free Common pet as merge material.");
            }

            /// <summary>
            /// The header's Upgrade: merges the picked pets into the equipped pet at once. Guard "pet-merge". Refused unless the fresh frame is the picker, the
            /// button is blue, the header reads exactly "1 Selected", and no pink gem mark is anywhere on the screen.
            /// </summary>
            public static readonly Target Upgrade = new Target("PetMerge.Upgrade", S(ScreenId.PetMerge), Around(Layout.PetMergeUpgrade.CenterX, Layout.PetMergeUpgrade.CenterY, 55, 22), f =>
            {
                if (!ScreenClassifier.PetMergeShown(f)) return "the pet merge picker is not shown";
                if (Px.Count(f.Frame, new Rect(0, 0, 1080, 1920), Px.PinkGem) > SafeInput.GemPixelLimit) return "a pink gem mark is on the screen";
                if (!Readers.MergeUpgradeBlue(f.Frame)) return "the header Upgrade is not blue (nothing is picked)";
                if (f.Ocr == null) return "no text recognition available to read '1 Selected'";
                return Readers.MergeOneSelected(f.Frame, f.Ocr) ? null : "the header does not read '1 Selected'";
            }, "pet-merge", "Merges the one picked pet into the equipped pet.");
        }

        // ================================================================ Mounts (live 2026-11-25, research\live-w25)
        /// <summary>
        /// The Mounts popup over Home. Summon x1 spends mount keys and is FORBIDDEN with the rest of the Summon row and the key balance; only mount tiles, the
        /// grid's margin (a drag) and the X are used.
        /// </summary>
        public static class Mounts
        {
            /// <summary>
            /// The slow drag that scrolls the mount grid: the white panel margin left of the tiles (x 140..180). An upward drag of 330 px over 900 ms scrolls it
            /// (live 2026-11-25). DRAG only, never a tap.
            /// </summary>
            public static readonly Corridor Grid = new Corridor("Mounts.Grid", S(ScreenId.Mounts), new Rect(140, 545, 40, 690), "Drag the white margin left of the mount grid to scroll it; measure the move with Readers.MountGridShifts.", 600);

            /// <summary>A mount tile found by <see cref="Readers.MountTiles"/>; opening its info popup is free. Refused unless a tile is drawn at this very place on the fresh frame.</summary>
            public static Target Tile(Rect tile)
            {
                return new Target("Mounts.Tile@" + tile.CenterX + "," + tile.CenterY, S(ScreenId.Mounts), Around(tile.CenterX, tile.CenterY, 30, 30), f =>
                {
                    if (Readers.MountGridCovered(f.Frame)) return "something covers the mount grid";
                    foreach (Rect t in Readers.MountTiles(f.Frame))
                        if (Math.Abs(t.X - tile.X) <= 4 && Math.Abs(t.Y - tile.Y) <= 8) return null;
                    return "no mount tile at " + tile;
                }, null, "Opens the mount's info popup.");
            }

            public static readonly Target Close = CloseOf("Mounts.Close", ScreenId.Mounts, Layout.MountsCloseY);

            /// <summary>
            /// Summon x1 (0.6.8, the war clutch only; live 2026-12-02, research\live-w49\clutch): spends one price of mount keys (47), never gems. Guard
            /// "mount-summon", enabled only with the War clutch and Settings &gt; Mounts &gt; "Summon mounts when that wins the war day". Refused unless the fresh
            /// frame shows the Mounts popup with the toggle on x1 (Anvil Aide never presses the toggle), the button blue, the key balance and the price read, and
            /// no pink gem mark anywhere on the Summon row. The rest of the Summon row (the toggle, the "i") stays forbidden.
            /// </summary>
            public static readonly Target Summon = new Target("Mounts.Summon", S(ScreenId.Mounts), Around(540, 1330, 90, 28), f =>
            {
                if (!ScreenClassifier.MountsShown(f)) return "the Mounts popup is not shown";
                MountSummonInfo s = Readers.MountSummon(f.Frame, f.Ocr);
                return s.Problem(0);
            }, "mount-summon", "Summon x1: spends mount keys (never gems), only at x1 with a blue button.");
        }

        /// <summary>
        /// A mount's info popup: the pet popup's layout. Upgrade spends upgrade material and is FORBIDDEN (the zone covers everything except the X and the
        /// Equip / Remove button, so the lock at the top right is never touched either). Equip and Remove need the "mounts" guard.
        /// </summary>
        public static class MountInfo
        {
            static Func<FrameFacts, string> Action(PxTest colour, string colourName, string word)
            {
                return f =>
                {
                    bool remove;
                    if (!ScreenClassifier.MountInfoShown(f, out remove)) return "the mount info popup is not shown";
                    if (!f.Has(Layout.PetInfoAction, colour, 0.8)) return "the right button is not " + colourName;
                    if (f.Ocr == null) return "no text recognition available to read '" + word + "'";
                    return f.TextHas(new Rect(580, 1150, 260, 100), word) ? null : "'" + word + "' not read on the right button";
                };
            }

            public static readonly Target Equip = new Target("MountInfo.Equip", S(ScreenId.MountInfo), Around(711, 1200, 130, 55), Action(Px.BrightBlue, "blue", "equip"), "mounts", "Equips this mount (the blue button right of Upgrade).");
            public static readonly Target Remove = new Target("MountInfo.Remove", S(ScreenId.MountInfo), Around(711, 1200, 130, 55), Action(Px.StrongRed, "red", "remove"), "mounts", "Unequips this mount (the red button right of Upgrade).");
            public static readonly Target Close = CloseOf("MountInfo.Close", ScreenId.MountInfo, Layout.PetInfoCloseY);

            /// <summary>The padlock at the top right, as <see cref="PetInfo.Lock"/>: only ever locks. Guard "mount-lock" (Auto lock).</summary>
            public static readonly Target Lock = new Target("MountInfo.Lock", S(ScreenId.MountInfo), PetInfo.LockTap, f =>
            {
                bool remove;
                if (!ScreenClassifier.MountInfoShown(f, out remove)) return "the mount info popup is not shown";
                return PetInfo.LockVerifier(f);
            }, "mount-lock", "Locks this mount (the open padlock on blue at the top right). Never unlocks.");

            /// <summary>
            /// Upgrade on the EQUIPPED mount's popup (0.6.9, the war clutch's mount merges only): it only opens the merge picker (<see cref="ScreenId.MountMerge"/>,
            /// live research\live-w49\clutch 15..16), which spends nothing until its own Upgrade. Guard "mount-merge". Refused unless the popup shows the red
            /// Remove (the mount is equipped, so it is the one that gains), the blue left button reads "Upgrade", and no pink gem mark is on the popup.
            /// </summary>
            public static readonly Target Upgrade = new Target("MountInfo.Upgrade", S(ScreenId.MountInfo), Around(368, 1200, 90, 40), f =>
            {
                bool remove;
                if (!ScreenClassifier.MountInfoShown(f, out remove)) return "the mount info popup is not shown";
                if (!remove) return "the mount is not equipped (only the equipped mount is upgraded)";
                if (Px.Count(f.Frame, new Rect(140, 760, 800, 560), Px.PinkGem) > SafeInput.GemPixelLimit) return "a pink gem mark is on the popup";
                if (f.Ocr == null) return "no text recognition available to read 'Upgrade'";
                return f.TextHas(new Rect(240, 1150, 260, 100), "upgrade") ? null : "'Upgrade' not read on the left button";
            }, "mount-merge", "Opens the merge picker of the equipped mount (spends nothing by itself).");
        }

        // ================================================================ the mount merge picker (0.6.9, the war clutch)
        /// <summary>
        /// The merge picker of the equipped mount (<see cref="ScreenId.MountMerge"/>). One quick-select horseshoe picks every free mount of a quality, the actor
        /// checks what it picked, then the header Upgrade merges them. Everything else is forbidden: the tiles, the header card and the panel's edges.
        /// </summary>
        public static class MountMerge
        {
            public static readonly Target Close = CloseOf("MountMerge.Close", ScreenId.MountMerge, Layout.PetMergeCloseY);

            /// <summary>The slow drag that scrolls the grid: the white margin left of the tiles (live clutch 19..22). DRAG only, never a tap.</summary>
            public static readonly Corridor Grid = new Corridor("MountMerge.Grid", S(ScreenId.MountMerge), Layout.PetMergeMargin, "Drag the white margin left of the mount merge grid to scroll it.", 600);

            /// <summary>
            /// The quick-select of one quality: picks all its free mounts, spends nothing. Guard "mount-merge". Refused unless the fresh frame is the picker with
            /// nothing picked yet (the header Upgrade grey) and that quality's horseshoe is at this very place.
            /// </summary>
            public static Target QuickSelect(MountShoe shoe) { return Shoe(shoe, false); }

            /// <summary>The same horseshoe again: drops the picks. Refused unless something is picked.</summary>
            public static Target QuickClear(MountShoe shoe) { return Shoe(shoe, true); }

            static Target Shoe(MountShoe shoe, bool clear)
            {
                return new Target("MountMerge." + (clear ? "QuickClear" : "QuickSelect") + "@" + shoe.Quality, S(ScreenId.MountMerge), Around(shoe.X, 710, 14, 12), f =>
                {
                    if (!ScreenClassifier.MountMergeShown(f)) return "the mount merge picker is not shown";
                    if (Px.Count(f.Frame, new Rect(0, 0, 1080, 1920), Px.PinkGem) > SafeInput.GemPixelLimit) return "a pink gem mark is on the screen";
                    if (!clear && !Readers.MergeUpgradeGrey(f.Frame)) return "a mount is picked already (the header Upgrade is not grey)";
                    if (clear && !Readers.MergeUpgradeBlue(f.Frame)) return "nothing is picked (the header Upgrade is not blue)";
                    foreach (MountShoe s in Readers.MountShoes(f.Frame))
                        if (s.X == shoe.X && s.Quality == shoe.Quality) return null;
                    return "no " + shoe.Quality + " quick-select at x " + shoe.X;
                }, "mount-merge", clear ? "Drops the picked mounts." : "Picks every free " + shoe.Quality + " mount as merge material.");
            }

            /// <summary>
            /// The header's Upgrade: merges the picked mounts into the equipped mount. Guard "mount-merge". Refused unless the fresh frame is the picker, the button
            /// is blue, the header reads exactly "<paramref name="selected"/> Selected" (the number the actor checked), and no pink gem mark is on the screen.
            /// </summary>
            public static Target UpgradeWith(int selected)
            {
                return new Target("MountMerge.Upgrade", S(ScreenId.MountMerge), UpgradeRect, f =>
                {
                    if (!ScreenClassifier.MountMergeShown(f)) return "the mount merge picker is not shown";
                    if (Px.Count(f.Frame, new Rect(0, 0, 1080, 1920), Px.PinkGem) > SafeInput.GemPixelLimit) return "a pink gem mark is on the screen";
                    if (!Readers.MergeUpgradeBlue(f.Frame)) return "the header Upgrade is not blue (nothing is picked)";
                    if (f.Ocr == null) return "no text recognition available to read the number selected";
                    int? n = Readers.MergeSelectedCount(f.Frame, f.Ocr);
                    return selected > 0 && n == selected ? null : "the header does not read '" + selected + " Selected' (" + (n.HasValue ? n.Value.ToString() : "not read") + ")";
                }, "mount-merge", "Merges the picked mounts into the equipped mount.");
            }

            internal static readonly Rect UpgradeRect = Around(Layout.PetMergeUpgrade.CenterX, Layout.PetMergeUpgrade.CenterY, 55, 22);
            /// <summary>The places a quick-select may be (its verifier says whether one is there).</summary>
            internal static readonly Rect[] ShoeRects = Layout.MountMergeShoeX.SelectMany(xs => xs).Select(x => Around(x, 710, 14, 12)).ToArray();
        }

        public static class EggPopup
        {
            public static readonly Target Hatch = new Target("EggPopup.Hatch", S(ScreenId.PetReady), Around(540, 1235, 100, 35),
                V.All(V.Colour(new Rect(440, 1215, 200, 40), Px.BrightBlue, 0.4, "the blue Hatch button"), V.Text(new Rect(440, 1195, 200, 80), "hatch")), null, "Starts or collects the egg.");
            public static readonly Target Close = CloseOf("EggPopup.Close", ScreenId.PetReady, Layout.EggCloseY);
        }

        public static class PetReveal
        {
            /// <summary>One tap anywhere dismisses the reveal screen; the pet tile in the middle is as good as any point.</summary>
            public static readonly Target Dismiss = new Target("PetReveal.Dismiss", S(ScreenId.PetReveal), Around(540, 960, 60, 60), null, null, "Dismisses the hatched-pet screen.");

            /// <summary>
            /// The same screen after a Summon x1 of mounts (0.6.8; live 2026-12-02: the summon result is the egg reveal's dark (16,18,28) screen with one or two
            /// mount tiles in the middle, and one tap anywhere returns to the Mounts popup). Tapped on the empty top of the screen, where the capture tapped,
            /// and only while that point shows nothing but the dark background.
            /// </summary>
            public static readonly Target DismissTop = new Target("PetReveal.DismissTop", S(ScreenId.PetReveal), Around(540, 300, 60, 60),
                f => Px.Fraction(f.Frame, new Rect(470, 230, 140, 140), Px.PetRevealBackground) >= 0.98 ? null : "something is drawn at the top of the reveal screen",
                null, "Dismisses the summon / hatch reveal screen with a tap on its empty top.");
        }

        // ================================================================ Tech tree
        public static class TechRoot
        {
            static Func<FrameFacts, string> CardAt(int cx, int top)
            {
                return V.Colour(new Rect(cx - 150, top, 300, 55), A.Dark, 0.5, "the dark card header");
            }

            public static readonly Target Forge = new Target("TechRoot.Forge", S(ScreenId.TechRoot), Around(335, 405, 120, 90), CardAt(335, 260), null, "Card 1 (top left).");
            public static readonly Target Power = new Target("TechRoot.Power", S(ScreenId.TechRoot), Around(745, 405, 120, 90), CardAt(745, 260), null, "Card 2 (top right).");
            public static readonly Target SkillsPetsTech = new Target("TechRoot.SkillsPetsTech", S(ScreenId.TechRoot), Around(335, 760, 120, 90), CardAt(335, 612), null, "Card 3 (bottom left).");
            public static readonly Target Sigma = new Target("TechRoot.Sigma", S(ScreenId.TechRoot), Around(745, 760, 120, 90), CardAt(745, 612), null, "Card 4 (bottom right), when present.");
            public static readonly Target Back = new Target("TechRoot.Back", S(ScreenId.TechRoot, ScreenId.TechTree), Around(70, 1525, 35, 30), V.Colour(new Rect(40, 1495, 60, 60), Px.StrongRed, 0.2, "the red back arrow"), null, "Back (to the cards from a tree).");
        }

        public static class TechTree
        {
            /// <summary>The empty margin right of the nodes. A 400 px drag over 2000 ms moves the content about 485 px.</summary>
            public static readonly Corridor Scroll = new Corridor("TechTree.Scroll", S(ScreenId.TechTree), new Rect(900, 250, 60, 1300), "Drag here to scroll the tree; measure the move with Registration.");

            /// <summary>A node at a screen position found by the tree reader. Opening a panel is free.</summary>
            public static Target Node(int x, int y)
            {
                return new Target("TechTree.Node@" + x + "," + y, S(ScreenId.TechTree), Around(x, y, 55, 55),
                    V.Colour(Around(x, y, 60, 60), A.Dark, 0.04, "a node outline"), null, "Opens the node's panel.");
            }
        }

        public static class TechPanel
        {
            public static readonly Target Close = CloseOf("TechPanel.Close", ScreenId.TechPanel, Layout.TechPanelCloseY);

            /// <summary>
            /// The blue research button with a clock (duration) and a potion (cost). While a node researches, a Skip button (gems)
            /// and a Cancel button replace it: those never pass this verifier (no duration/cost text, pink gem) and are forbidden zones anyway.
            /// </summary>
            public static readonly Target Research = new Target("TechPanel.Research", S(ScreenId.TechPanel), Around(540, 1110, 100, 40),
                f =>
                {
                    string blue = V.Colour(new Rect(440, 1075, 200, 70), Px.BrightBlue, 0.35, "the blue Research button")(f);
                    if (blue != null) return blue;
                    if (f.Ocr == null) return "no text recognition available to read the research time";
                    TimeSpan t;
                    // 0.5.2: plain OCR read nothing on the white "7h 1m" over the blue (live 2026-11-25, research\live-w25\rp01); the white-on-dark pass reads it.
                    var timeRect = new Rect(430, 1040, 230, 55);
                    string text = f.Text(timeRect, 2);
                    if (TextUtil.TryFindDuration(text, out t)) return null;
                    string white = f.Text(timeRect, 2, OcrPreprocess.WhiteTextOnDark);
                    return TextUtil.TryFindDuration(white, out t) ? null : "no research time read on the button ('" + (text + " " + white).Trim() + "')";
                }, null, "Starts researching this node.");

            /// <summary>
            /// The claim button of a finished research. Live 2026-11-11 09:21 (research\live-w11\research-complete): the panel keeps its
            /// "Research in progress...." line, the bar above the buttons is FULL blue and reads "Complete" (it shows a time while the node still
            /// researches), and ONE centred blue button reads "Complete" (older guesses, still accepted: "Claim", "Collect"). There is no Skip/Cancel
            /// pair (the panel is plain white left and right of the button), no gem mark, no time and no price. All of that must hold, and
            /// SafeInput's gem check still applies. Anything else (the researching panel, a Research button, an unknown button) is not tapped.
            /// </summary>
            public static readonly Target Claim = new Target("TechPanel.Claim", S(ScreenId.TechPanel), Around(540, 1110, 100, 40),
                ClaimVerifier, null, "Claims a finished research (the full blue Complete bar and one blue Complete button).");

            /// <summary>The Complete bar of a finished research (full width, inside the panel).</summary>
            public static readonly Rect ClaimBar = new Rect(200, 930, 680, 50);
            /// <summary>The one centred claim button (about 393..687 x 1040..1182).</summary>
            public static readonly Rect ClaimButton = new Rect(400, 1048, 280, 126);

            static string ClaimVerifier(FrameFacts f)
            {
                // the button: one blue block, centred, most of its box blue (the label is white)
                if (f.Frac(ClaimButton, Px.BrightBlue) < 0.5) return "the blue claim button is not seen in " + ClaimButton;
                // not the Skip/Cancel pair: the panel left and right of the button is plain white (no grey Skip, no red Cancel)
                Rect left = new Rect(150, 1048, 230, 126), right = new Rect(700, 1048, 230, 126);
                if (f.Frac(left, Px.BrightWhite) < 0.97 || f.Frac(right, Px.BrightWhite) < 0.97) return "there is another button beside the blue one (the Skip / Cancel pair of a running research)";
                // the bar: full blue at both ends (a running research shows a short fill on a dark bar)
                Rect barLeft = new Rect(ClaimBar.X + 10, ClaimBar.Y + 6, 200, ClaimBar.Height - 12), barRight = new Rect(ClaimBar.Right - 210, ClaimBar.Y + 6, 200, ClaimBar.Height - 12);
                if (f.Frac(barLeft, Px.BrightBlue) < 0.95 || f.Frac(barRight, Px.BrightBlue) < 0.95) return "the progress bar is not full blue";
                // no gem or diamond mark on the button or in the bar
                if (Px.Count(f.Frame, new Rect(385, 1035, 310, 155), Px.PinkGem) > SafeInput.GemPixelLimit || Px.Count(f.Frame, ClaimBar, Px.PinkGem) > SafeInput.GemPixelLimit) return "a gem mark is on the button or in the bar";
                if (f.Ocr == null) return "no text recognition available to read the claim button";
                Rect label = new Rect(430, 1040, 230, 120);
                string text = f.Text(label, 2) + " " + f.Text(label, 2, OcrPreprocess.WhiteTextOnDark);
                string bar = f.Text(ClaimBar, 2) + " " + f.Text(ClaimBar, 2, OcrPreprocess.WhiteTextOnDark);
                TimeSpan t;
                if (TextUtil.TryFindDuration(text, out t)) return "the button shows a time: it is the Research button, not a claim button ('" + text + "')";
                if (TextUtil.TryFindDuration(bar, out t)) return "the bar shows a time: the research is still running ('" + bar + "')";
                if (Fuzzy.Contains(text, "skip") || Fuzzy.Contains(text, "cancel") || Fuzzy.Contains(bar, "skip") || Fuzzy.Contains(bar, "cancel")) return "the panel shows Skip or Cancel ('" + text + "' / '" + bar + "')";
                if (!Fuzzy.Contains(text, "complete") && !Fuzzy.Contains(text, "claim") && !Fuzzy.Contains(text, "collect")) return "the button does not read Complete, Claim or Collect ('" + text + "')";
                if (!Fuzzy.Contains(bar, "complete")) return "the bar does not read Complete ('" + bar + "')";
                return null;
            }
        }

        // ================================================================ Dungeons
        public static class Dungeons
        {
            static readonly int[] RowY = { 410, 679, 942, 1204 };
            public static Target Open(int index)
            {
                int y = RowY[index];
                return new Target("Dungeons.Open" + index, S(ScreenId.Dungeons), Around(830, y, 45, 24), V.Colour(new Rect(790, y - 15, 80, 30), Px.BrightBlue, 0.15, "the blue Open button"), null, "Opens the dungeon's modal.");
            }
            public static readonly Target Open0 = Open(0), Open1 = Open(1), Open2 = Open(2), Open3 = Open(3);
        }

        public static class DungeonModal
        {
            public static readonly Target SweepLast = new Target("DungeonModal.SweepLast", S(ScreenId.DungeonModal), Around(365, 1232, 120, 28), V.Colour(new Rect(240, 1205, 250, 55), Px.BrightBlue, 0.3, "the blue Sweep Last button (grey means no keys)"), null, "Sweeps the last cleared difficulty with a key.");
            public static readonly Target Enter = new Target("DungeonModal.Enter", S(ScreenId.DungeonModal), Around(715, 1232, 120, 28), V.Colour(new Rect(580, 1205, 270, 55), Px.BrightBlue, 0.3, "the blue Enter button (grey means no keys)"), "dungeon-fight", "Fights the shown difficulty with a key.");
            public static readonly Target ArrowLeft = new Target("DungeonModal.ArrowLeft", S(ScreenId.DungeonModal), Around(340, 850, 30, 30), V.Colour(new Rect(315, 825, 50, 50), Px.BrightBlue, 0.3, "the left difficulty arrow"), null, "Previous difficulty.");
            public static readonly Target ArrowRight = new Target("DungeonModal.ArrowRight", S(ScreenId.DungeonModal), Around(740, 850, 30, 30), V.Colour(new Rect(715, 825, 50, 50), Px.BrightBlue, 0.3, "the right difficulty arrow"), null, "Next difficulty.");
            public static readonly Target Close = CloseOf("DungeonModal.Close", ScreenId.DungeonModal, Layout.DungeonModalCloseY);
        }

        // ================================================================ PvP
        public static class PvpLeague
        {
            public static readonly Target Challenge = new Target("PvpLeague.Challenge", S(ScreenId.PvpLeague), Around(540, 1630, 100, 30), V.Colour(new Rect(440, 1600, 200, 60), Px.BrightBlue, 0.3, "the blue Challenge button"), null, "Opens Choose an Opponent (free).");
        }

        public static class ChooseOpponent
        {
            public static Target Avatar(int row)
            {
                int y = Layout.OpponentRowY[row];
                return new Target("ChooseOpponent.Avatar" + row, S(ScreenId.ChooseOpponent), Around(240, y, 50, 45),
                    V.Any("the opponent avatar", V.Colour(Around(240, y, 50, 45), A.Saturated, 0.1, "colour"), V.Colour(Around(240, y, 50, 45), A.Dark, 0.1, "silhouette")), null, "Opens the opponent's profile (free).", true);
            }

            /// <summary>Starts a fight and spends one ticket.</summary>
            public static Target Challenge(int row)
            {
                int y = Layout.OpponentRowY[row];
                return new Target("ChooseOpponent.Challenge" + row, S(ScreenId.ChooseOpponent), Around(768, y + 20, 68, 20), V.Colour(new Rect(700, y, 140, 40), Px.BrightBlue, 0.35, "the blue Challenge button"), "pvp-fight", "Spends one PvP ticket.");
            }

            public static readonly Target Close = CloseOf("ChooseOpponent.Close", ScreenId.ChooseOpponent, Layout.ChooseOpponentCloseY);
        }

        public static class PvpResult
        {
            public static readonly Target Close = CloseOf("PvpResult.Close", ScreenId.PvpResult, Layout.PvpResultCloseY);
        }

        // ================================================================ Forge
        public static class ForgePanel
        {
            public static readonly Target Close = CloseOf("ForgePanel.Close", ScreenId.ForgePanel, Layout.ForgePanelCloseY);

            /// <summary>The close button where the classifier measured it on this frame (the panel's height follows its content).</summary>
            public static Target CloseAt(int cy) { return CloseOf("ForgePanel.Close", ScreenId.ForgePanel, cy); }
        }

        /// <summary>
        /// The Probability Information panel while its bottom shows a blue, gem-free action (Tier Up, Start Upgrade, Upgrade). The action
        /// target is built from the button the classifier or reader LOCATED; it is tappable only while a fresh frame shows that very button,
        /// blue, with no pink gem on or around it, reading the expected words. Skip (gems) is a different screen (ForgePanel) with no target.
        /// </summary>
        public static class ForgeUpgrade
        {
            public static readonly Target Close = CloseOf("ForgeUpgrade.Close", ScreenId.ForgeUpgrade, Layout.ForgePanelCloseY);

            public static Target CloseAt(int cy) { return CloseOf("ForgeUpgrade.Close", ScreenId.ForgeUpgrade, cy); }

            /// <summary>Margin around the button searched for pink gem pixels (SafeInput checks 12 px around the tap area as well).</summary>
            public const int GemMargin = 24;

            /// <param name="button">The located button box.</param>
            /// <param name="expected">The words the button must read ("tier up", "start upgrade" or "upgrade"); null accepts any of the three.</param>
            public static Target ActionAt(Rect button, string expected = null)
            {
                ForgeLabelKind want = expected == null ? ForgeLabelKind.None : ForgeLabel.Kind(expected);
                string name = want == ForgeLabelKind.TierUp ? "ForgeUpgrade.TierUp" : want == ForgeLabelKind.StartUpgrade ? "ForgeUpgrade.StartUpgrade"
                    : want == ForgeLabelKind.Upgrade ? "ForgeUpgrade.Claim" : "ForgeUpgrade.Action";
                // The tap lands in the middle of the face, clear of the corner's notification dot and the rounded edges.
                Rect tap = Rect.FromEdges(button.X + button.Width / 5, button.Y + button.Height / 6, button.Right - button.Width / 5, button.Bottom - button.Height / 4);
                return new Target(name, S(ScreenId.ForgeUpgrade), tap, ActionVerifier(button, want), "forge-upgrade",
                    "The forge level's own Tier Up (crowns), Start Upgrade or Upgrade (claim). Never Skip (gems).");
            }

            static Func<FrameFacts, string> ActionVerifier(Rect button, ForgeLabelKind want)
            {
                return f =>
                {
                    if (f.Ocr == null) return "no text recognition available to read the forge button";
                    int cy = f.CloseButtonY;
                    ForgeGeometry g = cy < 0 ? null : AnvilAide.Game.ForgeGeometry.Find(f.Frame, cy);
                    if (g == null || !g.HasAction) return "the forge button is not on this frame";
                    if (!g.ActionBlue) return "the forge button is not the active blue";
                    if (Math.Abs(g.Action.CenterX - button.CenterX) > 14 || Math.Abs(g.Action.CenterY - button.CenterY) > 14)
                        return "the forge button is not where it was located (" + g.Action + " instead of " + button + ")";
                    if (g.GemPixelsInSection(f.Frame) > SafeInput.GemPixelLimit || g.GemPixels(f.Frame, GemMargin) > SafeInput.GemPixelLimit)
                        return "a pink gem mark is on or around the forge button";
                    string text;
                    ForgeLabelKind kind = ForgeLabel.Read(f, g.Action, out text);
                    if (kind != ForgeLabelKind.TierUp && kind != ForgeLabelKind.StartUpgrade && kind != ForgeLabelKind.Upgrade)
                        return "the forge button does not read Tier Up, Start Upgrade or Upgrade ('" + text.Trim() + "')";
                    if (want != ForgeLabelKind.None && kind != want) return "the forge button reads " + kind + ", not " + want + " ('" + text.Trim() + "')";
                    return null;
                };
            }
        }

        public static class ForgedItem
        {
            public static readonly Target Sell = new Target("ForgedItem.Sell", S(ScreenId.ForgedItem), Around(365, 1545, 140, 25), V.Colour(new Rect(220, 1520, 100, 50), Px.StrongRed, 0.5, "the red Sell button"), "forge-decision", "Sells the new item.");
            public static readonly Target Equip = new Target("ForgedItem.Equip", S(ScreenId.ForgedItem), Around(715, 1545, 140, 25), V.Colour(new Rect(570, 1520, 80, 50), Px.BrightBlue, 0.5, "the blue Equip button"), "forge-decision", "Equips the new item.");
        }

        public static class AutoForge
        {
            public static readonly Target Start = new Target("AutoForge.Start", S(ScreenId.AutoForge), Around(540, 1580, 100, 30), V.Colour(new Rect(440, 1550, 200, 60), Px.BrightBlue, 0.3, "the blue Start button"), "auto-forge", "Starts the game's own Auto Forge (hammers, never gems).");
            public static readonly Target Close = CloseOf("AutoForge.Close", ScreenId.AutoForge, Layout.AutoForgeCloseY);
        }

        // ================================================================ Clan and blockers
        public static class ClanJoin
        {
            public static readonly Target Close = CloseOf("ClanJoin.Close", ScreenId.ClanJoin, Layout.ClanJoinCloseY);
        }

        /// <summary>The clan page with the Members tab selected. The red X in the clan slot is the ONLY thing to tap: the rows open member popups.</summary>
        public static class ClanMembers
        {
            public static readonly Target Close = new Target("ClanMembers.Close", S(ScreenId.ClanMembers), Layout.NavSlot(Layout.ClanSlot), V.NavCloseCircle(Layout.ClanSlot), null,
                "The red X that replaced the clan banner (leaves the clan page, buys nothing).");
            /// <summary>
            /// The member list scrolls under a fixed header and announcement (live 2026-11-15, research\live-w15, with the owner's OK): a 1.5 s drag from x 640,
            /// y 1450 up to 1050 moved it about 515 px, and three drags reached the end of 11 members. The strip at x 600..680 is the plain grey middle of
            /// every card, between the power and the rank. A row opens a member popup when it is TAPPED, so only a slow drag (at least 1500 ms and 400 px)
            /// may start here; the live drags opened nothing.
            /// </summary>
            public static readonly Corridor List = new Corridor("ClanMembers.List", S(ScreenId.ClanMembers), new Rect(600, 1040, 80, 420),
                "A slow vertical drag through the plain middle of the member cards scrolls the list (DRAG only; a card is never tapped).", 1500);
        }

        /// <summary>The clan page with another tab selected (Missions with Rally buttons, War...). Only the tab bar and the X are tappable.</summary>
        public static class ClanOtherTab
        {
            public static readonly Target Close = new Target("ClanOtherTab.Close", S(ScreenId.ClanOtherTab), Layout.NavSlot(Layout.ClanSlot), V.NavCloseCircle(Layout.ClanSlot), null,
                "The red X that replaced the clan banner (leaves the clan page, buys nothing).");

            /// <summary>The Members tab: an idle (near-black) tab whose label reads "Members". Selecting a tab starts nothing and spends nothing.</summary>
            public static readonly Target MembersTab = new Target("ClanOtherTab.MembersTab", S(ScreenId.ClanOtherTab, ScreenId.ClanWar, ScreenId.ClanRallies), Layout.ClanMembersTab,
                // 0.75, not 0.95: a red notification dot can cover part of the strip (live 2026-11-06 on the Missions tab); the word must still read
                V.All(V.Colour(Layout.ClanTabBands[Layout.ClanMembersTabIndex], Px.NearBlack, 0.75, "the idle Members tab"),
                    V.Any("the word Members", V.Text(Layout.ClanMembersTabWord, "members", 2, OcrPreprocess.WhiteTextOnDark), V.Text(Layout.ClanMembersTabWord, "members", 2, OcrPreprocess.Invert),
                        V.Text(Layout.ClanMembersTabWord, "members", 3, OcrPreprocess.WhiteTextOnDark))),
                null, "Switches the clan page back to its Members tab.");

            /// <summary>The War tab: an idle (near-black) tab whose label reads "War". Selecting a tab starts nothing and spends nothing.</summary>
            public static readonly Target WarTab = new Target("ClanOtherTab.WarTab", S(ScreenId.ClanMembers, ScreenId.ClanOtherTab, ScreenId.ClanRallies), Layout.ClanWarTab,
                V.All(V.Colour(Layout.ClanTabBands[Layout.ClanWarTabIndex], Px.NearBlack, 0.75, "the idle War tab"),
                    V.Any("the word War", V.Text(Layout.ClanWarTabWord, "war", 2, OcrPreprocess.WhiteTextOnDark), V.Text(Layout.ClanWarTabWord, "war", 3, OcrPreprocess.WhiteTextOnDark),
                        V.Text(Layout.ClanWarTabWord, "war", 2, OcrPreprocess.Invert), V.Text(Layout.ClanWarTabWord, "war", 2))),
                null, "Switches the clan page to its War tab (read only).");
        }

        /// <summary>
        /// The Rallies list (0.6.13; live 2026-12-03, research\live-w49\rally): the clan X, Collect All and the blue Collect, Dismiss and Join buttons, each
        /// built from the button found on the frame and verified again on the fresh one (its blue face within 14 px and its word). The red Leave, the info "i",
        /// the replay icon, the back arrow, the Missions switch and everything else on the page are never pressed.
        /// </summary>
        public static class ClanRallies
        {
            public static readonly Target Close = new Target("ClanRallies.Close", S(ScreenId.ClanRallies), Layout.NavSlot(Layout.ClanSlot), V.NavCloseCircle(Layout.ClanSlot), null,
                "The red X that replaced the clan banner (leaves the Rallies list, buys nothing).");

            /// <summary>The button <paramref name="b"/> read on a frame: Collect All, Collect, Dismiss or Join. Any other kind gives a target that always refuses.</summary>
            public static Target Button(RallyButton b)
            {
                RallyButtonKind kind = b == null ? RallyButtonKind.Unknown : b.Kind;
                Rect face = b == null ? new Rect(0, 0, 0, 0) : b.Rect;
                Rect tap = face.IsEmpty ? face : Rect.FromEdges(face.X + 30, face.Y + 12, face.Right - 30, face.Bottom - 12);
                return new Target("ClanRallies." + kind, S(ScreenId.ClanRallies), tap, f => Readers.RallyButtonProblem(f, face, kind), null,
                    kind == RallyButtonKind.Join ? "Joins a clan mate's rally (only one at a time)." : kind == RallyButtonKind.Dismiss ? "Removes a finished rally from the list."
                    : "Collects a rally reward (free).");
            }
        }

        // ================================================================ the clan war (live 2026-11-11, research\live-w11\war)
        /// <summary>
        /// The clan page's War tab over a running war. Tappable: the tab bar's Members tab, the clan X, Rewards and Days &amp; Results. The action rows are
        /// plain text; the list scrolls by a slow vertical drag through the middle of the rows (the side margins do not scroll it).
        /// </summary>
        public static class ClanWar
        {
            public static readonly Target Close = new Target("ClanWar.Close", S(ScreenId.ClanWar), Layout.NavSlot(Layout.ClanSlot), V.NavCloseCircle(Layout.ClanSlot), null,
                "The red X that replaced the clan banner (leaves the clan page, buys nothing).");
            public static readonly Target Rewards = new Target("ClanWar.Rewards", S(ScreenId.ClanWar), Layout.WarRewardsButton,
                V.All(V.Colour(new Rect(600, 1468, 100, 8), Px.BrightBlue, 0.8, "the blue Rewards button"), WordIn(new Rect(585, 1482, 140, 42), "rewards")), null, "Opens the war Rewards popup (read only).");
            public static readonly Target DaysResults = new Target("ClanWar.DaysResults", S(ScreenId.ClanWar), Layout.WarDaysButton,
                V.All(V.Colour(new Rect(792, 1470, 10, 50), Px.BrightBlue, 0.8, "the blue Days & Results button"), WordIn(new Rect(800, 1500, 125, 38), "results")), null, "Opens the War Results popup (read only).");
            /// <summary>
            /// The list scrolls only when the drag starts INSIDE it (live 2026-11-11: drags in the side margins moved nothing; a 1.5 s drag from x 540, y 1350 to 950 scrolled it
            /// nine times). The rows are plain text, so a slow vertical drag through their middle is safe; it is never a tap (at least 1500 ms and 400 px). Rows y 628..1415.
            /// </summary>
            public static readonly Corridor List = new Corridor("ClanWar.List", S(ScreenId.ClanWar), new Rect(500, 940, 80, 420), "A slow vertical drag through the middle of the action rows scrolls the list (DRAG only; the rows are never tapped).", 1500);
        }

        /// <summary>The "War Results" popup. Tappable: each day's link (it opens that day's actions) and the X.</summary>
        public static class WarResults
        {
            public static readonly Target Close = CloseOf("WarResults.Close", ScreenId.WarResults, Layout.WarResultsCloseY);
            static Target DayLink(int day)
            {
                int y = Layout.WarDayLinkY[day - 1];
                return new Target("WarResults.Day" + day, S(ScreenId.WarResults), Around(Layout.WarDayLinkX, y, 55, 24),
                    V.All(V.Colour(new Rect(176, y - 30, 8, 60), A.RowGrey, 0.8, "the grey row of Day " + day), WordIn(new Rect(190, y - 24, 100, 48), "day")), null, "Opens the actions of day " + day + " (read only).");
            }
            public static readonly Target Day1 = DayLink(1), Day2 = DayLink(2), Day3 = DayLink(3), Day4 = DayLink(4), Day5 = DayLink(5), Day6 = DayLink(6);
            /// <summary>The link of day 1..6 (null outside that range).</summary>
            public static Target Day(int day) { return day < 1 || day > 6 ? null : new[] { Day1, Day2, Day3, Day4, Day5, Day6 }[day - 1]; }
        }

        /// <summary>The "Day N Actions" popup. Tappable: the X only; its list scrolls by a drag in the white margins of the panel.</summary>
        public static class WarDay
        {
            public static readonly Target Close = CloseOf("WarDay.Close", ScreenId.WarDay, Layout.WarDayCloseY);
            public static readonly Corridor ListLeft = new Corridor("WarDay.ListLeft", S(ScreenId.WarDay), new Rect(150, 570, 18, 690), "Drag in the white margin left of the rows.");
            public static readonly Corridor ListRight = new Corridor("WarDay.ListRight", S(ScreenId.WarDay), new Rect(913, 570, 18, 690), "The same list, dragged in the margin right of the rows.");
        }

        /// <summary>
        /// The "War Rewards" popup. Tappable: the X, and (0.3.14) the blue Collect button after the war, only when <see cref="Readers.WarCollectProblem"/> finds
        /// nothing against it. The grey "Collect in" button, "Rewards collected!", the info i and the milestone track are never pressed.
        /// </summary>
        public static class WarRewards
        {
            public static readonly Target Close = CloseOf("WarRewards.Close", ScreenId.WarRewards, Layout.WarRewardsCloseY);
            /// <summary>
            /// Collects the rewards of a war that is over (the owner, 2026-11-16: "Yes"). Spends nothing. The middle of the button only (its info i stands at about 725),
            /// and only when the popup says the war was won or lost, the button is blue and reads Collect with no time, number or gem mark, and nothing stands
            /// beside it. The Clan war task presses it at most once a round and twice a war, and the Clan war card on the Dashboard can switch it off.
            /// </summary>
            public static readonly Target Collect = new Target("WarRewards.Collect", S(ScreenId.WarRewards), Around(540, 1372, 90, 30),
                f => Readers.WarCollectProblem(f.Frame, f.Ocr), null, "Collects the rewards of a war that is over (free; never while the button is grey or shows a time).");
        }

        /// <summary>The Collect button is pressable on this frame: blue first (cheap), then everything <see cref="Readers.WarCollectProblem"/> checks.</summary>
        static bool WarCollectAllowed(FrameFacts f)
        {
            return f != null && f.Frac(new Rect(440, 1335, 200, 60), Px.BrightBlue) >= 0.45 && Readers.WarCollectProblem(f.Frame, f.Ocr) == null;
        }

        /// <summary>Some of these words must read in the crop (white text with a dark outline: several preparations are tried).</summary>
        static Func<FrameFacts, string> WordIn(Rect rect, string word)
        {
            return V.Any("the word " + word, V.Text(rect, word, 2, OcrPreprocess.WhiteTextOnDark), V.Text(rect, word, 3, OcrPreprocess.WhiteTextOnDark), V.Text(rect, word, 2, OcrPreprocess.Invert),
                V.Text(rect, word, 2), V.Text(rect, word, 3));
        }

        /// <summary>
        /// Forbids <paramref name="whole"/> except the <paramref name="holes"/> (the few places that may be tapped or dragged): a set of zones that tile
        /// the rest. Used where a page is nothing but text and two or three safe spots.
        /// </summary>
        static Zone[] Carve(string name, string why, Rect whole, params Rect[] holes)
        {
            var ys = new SortedSet<int> { whole.Y, whole.Bottom };
            var clipped = new List<Rect>();
            foreach (Rect h in holes)
            {
                Rect c = h.Intersect(whole);
                if (c.IsEmpty) continue;
                clipped.Add(c); ys.Add(c.Y); ys.Add(c.Bottom);
            }
            var bands = ys.ToList();
            var zones = new List<Zone>();
            for (int i = 0; i + 1 < bands.Count; i++)
            {
                int y0 = bands[i], y1 = bands[i + 1];
                var cuts = clipped.Where(c => c.Y <= y0 && c.Bottom >= y1).OrderBy(c => c.X).ToList();
                int x = whole.X;
                foreach (Rect cut in cuts)
                {
                    if (cut.X > x) zones.Add(new Zone(name + "#" + zones.Count, Rect.FromEdges(x, y0, cut.X, y1), why));
                    x = Math.Max(x, cut.Right);
                }
                if (x < whole.Right) zones.Add(new Zone(name + "#" + zones.Count, Rect.FromEdges(x, y0, whole.Right, y1), why));
            }
            return zones.ToArray();
        }

        public static class Maintenance
        {
            // Both known layouts put the button over (540,1040): 972..1112 (old) and 1008..1150 (2026-11-05). It must be blue AND read "Okay".
            public static readonly Target Okay = new Target("Maintenance.Okay", S(ScreenId.Maintenance), Around(540, 1040, 100, 25),
                V.All(V.Colour(new Rect(440, 1020, 200, 40), Px.BrightBlue, 0.4, "the blue Okay button"), V.Text(new Rect(400, 990, 280, 130), "okay")), null, "Dismisses the announcement.");

            /// <summary>The Okay of an announcement whose button the classifier located (notices differ in height). Blue and reading Okay.</summary>
            public static Target OkayAt(Rect button)
            {
                var inner = Rect.FromEdges(button.X + 40, button.Y + 12, button.Right - 40, button.Bottom - 12);
                return new Target("Maintenance.Okay", S(ScreenId.Maintenance), inner,
                    V.All(V.Colour(Rect.FromEdges(button.X + 20, button.Y + 8, button.Right - 20, button.Y + 40), Px.BrightBlue, 0.4, "the blue Okay button"), V.Text(button, "okay")), null, "Dismisses the announcement (located button).");
            }
        }

        /// <summary>
        /// The dungeon "Defeat" popup (live 2026-11-17): the one blue Okay button the classifier located. Only ever built from a classification of
        /// <see cref="ScreenId.DungeonResult"/>; the verifier needs the blue face AND the label Okay or OK on the fresh frame. A lost fight keeps its key.
        /// </summary>
        public static class DungeonResult
        {
            public static Target OkayAt(Rect button)
            {
                var inner = Rect.FromEdges(button.X + 40, button.Y + 12, button.Right - 40, button.Bottom - 12);
                return new Target("DungeonResult.Okay", S(ScreenId.DungeonResult), inner,
                    V.All(V.Colour(Rect.FromEdges(button.X + 20, button.Y + 8, button.Right - 20, button.Y + 40), Px.BrightBlue, 0.4, "the blue Okay button"),
                        f => ScreenClassifier.ReadsOkay(f, button) ? null : "the button does not read Okay in " + button),
                    null, "Closes the dungeon Defeat popup (a single Okay, nothing to buy).");
            }

            /// <summary>
            /// The dungeon "Complete" popup of a won fight (live 2026-11-19): its one blue Collect button. The verifier needs the blue face AND the label
            /// Collect on the fresh frame. The reward is already won; Collect takes it and closes the popup.
            /// </summary>
            public static Target CollectAt(Rect button)
            {
                var inner = Rect.FromEdges(button.X + 40, button.Y + 12, button.Right - 40, button.Bottom - 12);
                return new Target("DungeonResult.Collect", S(ScreenId.DungeonResult), inner,
                    V.All(V.Colour(Rect.FromEdges(button.X + 20, button.Y + 8, button.Right - 20, button.Y + 40), Px.BrightBlue, 0.4, "the blue Collect button"),
                        f => ScreenClassifier.ReadsCollect(f, button) ? null : "the button does not read Collect in " + button),
                    null, "Collects the reward of a won dungeon fight (a single Collect, nothing to buy).");
            }

            /// <summary>The one button of the popup the classifier saw: Collect on "Complete", otherwise Okay.</summary>
            public static Target For(Classification c)
            {
                return c != null && c.Title == "Complete" ? CollectAt(c.Button) : OkayAt(c == null ? default(Rect) : c.Button);
            }
        }

        /// <summary>
        /// The game's info announcements (live 2026-11-11 "Skin Giveaway!"): the one blue Okay button the classifier located. Only ever built from a
        /// classification of <see cref="ScreenId.Announcement"/>; the verifier needs the blue face AND the label Okay or OK on the fresh frame.
        /// </summary>
        public static class Announcement
        {
            public static Target OkayAt(Rect button)
            {
                var inner = Rect.FromEdges(button.X + 40, button.Y + 12, button.Right - 40, button.Bottom - 12);
                return new Target("Announcement.Okay", S(ScreenId.Announcement), inner,
                    V.All(V.Colour(Rect.FromEdges(button.X + 20, button.Y + 8, button.Right - 20, button.Y + 40), Px.BrightBlue, 0.4, "the blue Okay button"),
                        f => ScreenClassifier.ReadsOkay(f, button) ? null : "the button does not read Okay in " + button),
                    null, "Closes the game's info announcement (a single Okay, nothing to buy).");
            }
        }

        public static class ConnectionLost
        {
            public static readonly Target Reconnect = new Target("ConnectionLost.Reconnect", S(ScreenId.ConnectionLost), Around(540, 1125, 250, 40), V.Text(new Rect(60, 1060, 960, 130), "reconnect"), null, "Tap to reconnect (after waiting).");
        }

        // ================================================================ lookup
        static List<Target> all;

        /// <summary>Every static target of the catalog (not the dynamic ones such as tree nodes).</summary>
        public static IReadOnlyList<Target> All
        {
            get
            {
                if (all != null) return all;
                var list = new List<Target>();
                foreach (Type nested in typeof(Catalog).GetNestedTypes(BindingFlags.Public | BindingFlags.Static))
                    foreach (FieldInfo field in nested.GetFields(BindingFlags.Public | BindingFlags.Static))
                        if (field.FieldType == typeof(Target)) list.Add((Target)field.GetValue(null));
                for (int i = 0; i < 5; i++) { list.Add(ChooseOpponent.Avatar(i)); list.Add(ChooseOpponent.Challenge(i)); }
                all = list;
                return all;
            }
        }

        public static Target Find(string name)
        {
            foreach (Target t in All) if (t.Name == name) return t;
            return null;
        }

        /// <summary>The close-button target of a popup screen, or null if the screen has none.</summary>
        public static Target CloseTargetOf(ScreenId screen)
        {
            switch (screen)
            {
                case ScreenId.OfflineReward: return OfflineReward.Close;
                case ScreenId.OwnProfile: return Profile.CloseOwn;
                case ScreenId.OpponentProfile: return Profile.CloseOpponent;
                case ScreenId.PetReady: return EggPopup.Close;
                case ScreenId.PetInfo: return PetInfo.Close;
                case ScreenId.Mounts: return Mounts.Close;
                case ScreenId.MountInfo: return MountInfo.Close;
                case ScreenId.PetMerge: return PetMerge.Close;
                case ScreenId.MountMerge: return MountMerge.Close;
                case ScreenId.TechPanel: return TechPanel.Close;
                case ScreenId.DungeonModal: return DungeonModal.Close;
                case ScreenId.ChooseOpponent: return ChooseOpponent.Close;
                case ScreenId.PvpResult: return PvpResult.Close;
                case ScreenId.ClanJoin: return ClanJoin.Close;
                case ScreenId.ClanMembers: return ClanMembers.Close;
                case ScreenId.ClanOtherTab: return ClanOtherTab.Close;
                case ScreenId.ClanRallies: return ClanRallies.Close;
                case ScreenId.ClanWar: return ClanWar.Close;
                case ScreenId.WarResults: return WarResults.Close;
                case ScreenId.WarDay: return WarDay.Close;
                case ScreenId.WarRewards: return WarRewards.Close;
                case ScreenId.ForgePanel: return ForgePanel.Close;
                case ScreenId.ForgeUpgrade: return ForgeUpgrade.Close;
                case ScreenId.AutoForge: return AutoForge.Close;
                case ScreenId.FairyPopup: return Fairy.Close;
                case ScreenId.FairyChooser: return Fairy.ChooserClose;
                case ScreenId.ProgressPass: return ProgressPass.Close;
            }
            return null;
        }

        // ================================================================ forbidden zones
        // The top-right currency bar: the crown balance with its "+" (x 650..835) and the pink gem balance with its "+" (x 848..1040) on every screen.
        static readonly Zone GemBalance = new Zone("GemBalance", new Rect(640, 25, 410, 100), "crown and pink gem balances with their plus buttons (buy things with gems)");
        /// <summary>The balance with a plus button at the top left of the Skills/Pets/Tech panel (tickets, eggshells, potions).</summary>
        static readonly Zone PanelBalance = new Zone("PanelBalance", new Rect(0, 25, 230, 100), "ticket, eggshell or potion balance with its plus button");
        internal static readonly Zone ShopNav = new Zone("ShopNav", new Rect(915, 1745, 140, 145), "the Shop button: never open the shop");

        static readonly Zone[] HomeZones = {
            new Zone("AutoToggle+Skills", new Rect(610, 955, 430, 110), "AUTO OFF toggle and the equipped skill buttons: do not change"),
            new Zone("Chat", new Rect(0, 1640, 1080, 105), "chat strip") };

        static readonly Dictionary<ScreenId, Zone[]> zones = new Dictionary<ScreenId, Zone[]>
        {
            { ScreenId.Home, HomeZones },
            { ScreenId.AutoRunning, HomeZones },
            // 0.6.8: the Summon row (the x5 toggle, the odds "i", the summon level, the button's edges) is forbidden; only the middle of Summon x5 is carved out
            // for the verified Skills.Summon (war clutch, guard "skill-summon", x5 and blue only).
            { ScreenId.Skills, new[] { PanelBalance }.Concat(Carve("SkillsSummonRow", "the x5 toggle, the summon odds and the edges of Summon x5 (only the verified Skills.Summon is pressed)",
                Layout.SkillsSummonRow, Skills.Summon.Rect)).ToArray() },
            { ScreenId.TechRoot, new[] { PanelBalance } },
            { ScreenId.TechTree, new[] { PanelBalance } },
            // Slot +1 sits one pitch right of the last egg slot (0.6.19): with two slots at x 690..860 (200 gems), where the third slot's own place is once
            // it is unlocked, so that zone applies unless the row shows three slots; with three slots at x 810..918 (400 gems), a zone that always applies.
            { ScreenId.Pets, new[] { PanelBalance,
                new Zone("SlotPlus", Layout.PetSlotPlus, "Slot +1 costs gems (200 for the third slot)", f => Readers.EggSlotCount(f.Frame) != 3),
                new Zone("SlotPlus3", Layout.PetSlotPlus3, "Slot +1 costs gems (400 for the fourth slot)") } },
            { ScreenId.TechPanel, new[] {
                PanelBalance,
                new Zone("SkipLeft", new Rect(140, 1040, 295, 230), "Skip research (gems)"),
                new Zone("CancelRight", new Rect(645, 1040, 295, 230), "Cancel research"),
                // The full buttons of a node that researches itself (w3-tech-panel-researching.png: Skip x 226..523, Cancel x 556..853, y 1038..1184,
                // a 32 px gap between them). They apply only while the red Cancel button is on screen, because the idle Research button
                // (x 392..688) shares this space and must stay tappable.
                new Zone("ResearchingSkip", Rect.FromEdges(224, 1036, 526, 1188), "Skip research (gems)", ResearchInProgress),
                new Zone("ResearchingCancel", Rect.FromEdges(554, 1036, 856, 1188), "Cancel research", ResearchInProgress) } },
            { ScreenId.ForgePanel, new[] {
                // The measured Skip button is x 375..705, y 1450..1612. The zone is wider and taller because the bottom layout moves with the
                // panel's state (it stops above the close button, which starts at about y 1670).
                new Zone("Skip", new Rect(340, 1380, 400, 260), "Skip the forge upgrade (gems)"),
                // A taller panel (its close button lower than the measured 1715, such as the FM progress frame's 1765) carries Skip lower too.
                // From a close button at 1740 down the zone reaches to just above the close button's own tap box.
                new Zone("SkipLow", new Rect(340, 1380, 400, 310), "Skip the forge upgrade (gems), on a taller panel", f => f.CloseButtonY >= 1740),
                new Zone("BalancesInPanel", new Rect(300, 345, 470, 80), "crown and gem balances with their plus buttons") } },
            { ScreenId.ForgeUpgrade, new[] {
                // No Skip here (a Skip button makes the screen ForgePanel), but the balances' plus buttons buy things with real money or gems.
                new Zone("BalancesInPanel", new Rect(250, 250, 600, 190), "crown and gem balances with their plus buttons (buy things with gems)") } },
            // A pet's info popup: only its X, the Equip / Remove button and (0.5.5, Auto lock) the padlock; Upgrade (it spends) and everything else is never pressed.
            // 0.6.8: and the middle of Upgrade for the verified PetInfo.Upgrade (war clutch, guard "pet-merge", an equipped pet's popup only; it opens the merge picker).
            { ScreenId.PetInfo, Carve("PetInfoContent", "a pet's info popup: only the X, Equip / Remove, the padlock and (war clutch) an equipped pet's Upgrade are pressed", new Rect(0, 0, 1080, 1920), PetInfo.Close.Rect, PetInfo.Equip.Rect, PetInfo.Lock.Rect, PetInfo.Upgrade.Rect) },
            // The pet merge picker (0.6.8): only its X, the header Upgrade (one pick, blue, verified), the grid (verified Common tiles only) and the grid's margin (a drag).
            // The rarity paws (they pick every pet of a rarity), the header card and the panel's edges are never pressed.
            { ScreenId.PetMerge, Carve("PetMergeContent", "the merge picker: the rarity paws, the header card and the edges are never pressed", new Rect(0, 0, 1080, 1920),
                PetMerge.Close.Rect, PetMerge.Upgrade.Rect, Layout.PetMergeGrid, Layout.PetMergeMargin) },
            // The Mounts popup (live 2026-11-25): Summon x1 spends mount keys; the x1 toggle, the summon odds "i" and the key balance's plus are never pressed either.
            // 0.6.8: the middle of the Summon button is carved out for Mounts.Summon (war clutch, guard "mount-summon", x1 and blue only); its edges, the toggle,
            // the odds "i" and the summon level stay forbidden.
            { ScreenId.Mounts, Carve("MountsSummonRow", "the x1 toggle, the summon odds and the edges of Summon x1 (only the verified Mounts.Summon is pressed)", Layout.MountsSummonRow, Mounts.Summon.Rect)
                .Concat(new[] { new Zone("MountKeyBalance", Layout.MountsKeyBalance, "the mount-key balance and its plus (buys keys)") }).ToArray() },
            // A mount's info popup: only its X, the Equip / Remove button and (0.5.5, Auto lock, only while unlocked) the padlock; Upgrade spends.
            // 0.6.9: and the middle of Upgrade for the verified MountInfo.Upgrade (war clutch, guard "mount-merge", the equipped mount only; it opens the picker).
            { ScreenId.MountInfo, Carve("MountInfoContent", "a mount's info popup: only the X, Equip / Remove, the padlock and (war clutch) the equipped mount's Upgrade are pressed", new Rect(0, 0, 1080, 1920), MountInfo.Close.Rect, MountInfo.Equip.Rect, MountInfo.Lock.Rect, MountInfo.Upgrade.Rect) },
            // The mount merge picker: only the X, the header Upgrade's middle, the horseshoes' middles (each behind its verifier) and the scroll margin are open.
            { ScreenId.MountMerge, Carve("MountMergeContent", "the mount merge picker: the tiles, the header card and the edges are never pressed", new Rect(0, 0, 1080, 1920),
                new[] { MountMerge.Close.Rect, MountMerge.UpgradeRect, Layout.PetMergeMargin }.Concat(MountMerge.ShoeRects).ToArray()) },
            { ScreenId.PetReady, new[] { new Zone("PossibleSkip", new Rect(160, 1000, 760, 80), "any progress/skip control while an egg is still hatching") } },
            { ScreenId.ClanJoin, new[] { new Zone("CreateClan", new Rect(360, 1365, 360, 195), "Create a Clan costs gems") } },
            // The clan page (live 2026-11-05). Members tab: the header with the settings gear (about 950..1080 x 110..205), the announcement with its pencil and
            // card buttons (about 940..1080 x 415..490) and every member row (a row opens a member popup that can hold Promote / Demote / Remove for a Commander)
            // are all forbidden, so nothing above the tab bar is tappable. The chat strip zone of Home is NOT used here: this y range holds the tab bar.
            { ScreenId.ClanMembers, new[] {
                new Zone("ClanHeader", new Rect(0, 0, 1080, 215), "clan header with the settings gear"),
                new Zone("ClanAnnouncement", new Rect(0, 215, 1080, 255), "announcement with its pencil and card buttons"),
            }.Concat(Carve("MemberRows", "member rows open member popups (Promote / Demote / Remove)", new Rect(0, Layout.ClanListTop, 1080, Layout.ClanTabBarTop - Layout.ClanListTop), ClanMembers.List.Rect))
             .Concat(new[] { new Zone("MemberRowsDrag", ClanMembers.List.Rect, "member rows open member popups: a tap here is refused, only ClanMembers.List's slow drag may start here", null, ClanMembers.List.Name) }).ToArray() },
            // Another tab (Missions: Rally buttons, info buttons, sub-tabs and the gem balance; War): EVERYTHING above the tab bar is forbidden.
            { ScreenId.ClanOtherTab, new[] {
                new Zone("ClanPageContent", new Rect(0, 0, 1080, Layout.ClanTabBarTop), "Rally buttons, info buttons, sub-tabs and the gem balance of the clan page") } },
            // The Rallies list (0.6.13): everything above the tab bar is forbidden except the column of card and reward buttons (each tap there is checked for a
            // blue Collect, Dismiss or Join on the very frame) and Collect All. The Missions | Rallies switch, the back arrow, the cards, the info "i" and the
            // red Leave are never pressed. The page has no currency bar, so the top right holds only Collect All (see Forbidden: no GemBalance zone here).
            { ScreenId.ClanRallies, Carve("RalliesPage", "the Rallies page: only Collect All and the blue Collect, Dismiss and Join buttons are pressed", new Rect(0, 0, 1080, Layout.ClanTabBarTop),
                Readers.RallyButtonColumn, Readers.RallyCollectAllArea) },
            // The clan war (live 2026-11-11): everything above the tab bar is forbidden except Rewards, Days & Results and the strip through the middle of the rows that a slow drag scrolls the list with (a drag corridor, never a tap). The
            // rows, the header's clan names and MVP, the red back arrow and every other point are text or buttons that must never be pressed.
            { ScreenId.ClanWar, Carve("WarPage", "the war page's header, rows and back arrow are read, never tapped", new Rect(0, 0, 1080, Layout.ClanTabBarTop),
                ClanWar.Rewards.Rect, ClanWar.DaysResults.Rect, ClanWar.List.Rect)
                .Concat(new[] { new Zone("WarRows", ClanWar.List.Rect, "action rows are text: a tap here is refused, only ClanWar.List's slow drag may start here", null, ClanWar.List.Name) }).ToArray() },
            // War popups: the whole screen is forbidden except the popup's X (and the day links, and the margins that scroll a list). The rewards popup's info i,
            // milestone bubbles and rows are never pressed; its Collect button only when WarCollectAllowed holds for the very frame (0.3.14).
            { ScreenId.WarResults, Carve("WarResultsContent", "War Results rows and header are read, only a day link and the X are pressed", new Rect(0, 0, 1080, 1920),
                WarResults.Close.Rect, WarResults.Day1.Rect, WarResults.Day2.Rect, WarResults.Day3.Rect, WarResults.Day4.Rect, WarResults.Day5.Rect, WarResults.Day6.Rect) },
            { ScreenId.WarDay, Carve("WarDayContent", "Day N Actions rows are read, only the X is pressed", new Rect(0, 0, 1080, 1920), WarDay.Close.Rect, WarDay.ListLeft.Rect, WarDay.ListRight.Rect) },
            { ScreenId.WarRewards, Carve("WarRewardsContent", "the info i, the rewards and the milestone track are never pressed, only the X and a verified Collect", new Rect(0, 0, 1080, 1920), WarRewards.Close.Rect, WarRewards.Collect.Rect)
                .Concat(new[] { new Zone("WarRewardsCollect", WarRewards.Collect.Rect, "the Collect button is pressed only after the war, blue, reading Collect, with no time, number or gem mark", f => !WarCollectAllowed(f)) }).ToArray() },
            { ScreenId.ProgressPass, new[] { new Zone("PremiumTrack", new Rect(540, 600, 410, 1000), "premium track (purchase)") } },
            { ScreenId.FairyPopup, new[] { new Zone("Upgrade", new Rect(370, 1035, 340, 195), "fairy Upgrade (the owner: never press it)") } },
            { ScreenId.Shop, new[] {
                new Zone("ShopBody", new Rect(0, 0, 1080, 1745), "the shop sells things for real money"),
                new Zone("ShopNavLeft", new Rect(0, 1745, 915, 175), "navigation inside the shop") } },
        };

        /// <summary>True while the tech panel shows the red Cancel button (the node researches itself): Skip (gems) sits next to it.</summary>
        static bool ResearchInProgress(FrameFacts f) { return f.Has(new Rect(590, 1070, 230, 70), Px.StrongRed, 0.4); }

        /// <summary>The zones where no tap is ever allowed on this screen whatever the frame shows (the global ones included).</summary>
        public static IReadOnlyList<Zone> Forbidden(ScreenId screen)
        {
            var list = new List<Zone>();
            if (screen != ScreenId.Shop) list.Add(ShopNav);
            // The Rallies list (0.6.13) shows no crown or gem balance: its top right is the Collect All button. Its own zones forbid the rest of that strip.
            if (screen != ScreenId.ClanRallies) list.Add(GemBalance);
            Zone[] own;
            if (zones.TryGetValue(screen, out own)) list.AddRange(own.Where(z => z.When == null));
            return list;
        }

        /// <summary>The zones that apply to this very frame: <see cref="Forbidden(ScreenId)"/> plus the zones that depend on the state the frame shows.</summary>
        public static IReadOnlyList<Zone> Forbidden(ScreenId screen, FrameFacts facts)
        {
            var list = new List<Zone>(Forbidden(screen));
            Zone[] own;
            if (facts != null && zones.TryGetValue(screen, out own))
                foreach (Zone z in own)
                    if (z.When != null && z.When(facts)) list.Add(z);
            return list;
        }

        /// <summary>Screens where nothing may be tapped at all (unrecognised, or not the game).</summary>
        public static bool NoTapScreen(ScreenId screen)
        {
            switch (screen)
            {
                case ScreenId.Unknown:
                case ScreenId.Landscape:
                case ScreenId.Loading:
                case ScreenId.Ad:
                case ScreenId.LoggedInElsewhere:
                case ScreenId.DungeonBattle:
                case ScreenId.PvpBattle:
                // the forced update page (0.3.13): Update opens the store and Support opens a help page; the game is updated by hand in BlueStacks
                case ScreenId.UpdateRequired:
                    return true;
            }
            return false;
        }
    }
}
