using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>
    /// Names the screen on a captured frame. Cheap pixel anchors decide almost everything (backdrop dimming from the
    /// navigation bar, the red close button's height, panel and button colours); Windows OCR runs only on one or two small crops and
    /// only where pixels cannot tell two screens apart or for the text-only blockers. Anything ambiguous or unrecognised is
    /// <see cref="ScreenId.Unknown"/> with confidence 0: the classifier never returns a wrong confident answer on purpose.
    /// </summary>
    public sealed class ScreenClassifier
    {
        /// <summary>Confidence at or above which an answer may be acted on.</summary>
        public const double Trusted = 0.7;

        readonly IOcr ocr;

        /// <param name="ocr">Optional. Without it the text-only blockers (connection lost, logged in elsewhere) stay Unknown.</param>
        public ScreenClassifier(IOcr ocr = null)
        {
            this.ocr = ocr;
        }

        /// <summary>The facts of the last classified frame (for callers that want to look further without measuring twice). The classifier is not thread-safe: use one per engine thread.</summary>
        public FrameFacts LastFacts { get; private set; }

        /// <summary>Like <see cref="Classify(Frame)"/>, also returning the measurements made (null for a non-game frame).</summary>
        public Classification Classify(Frame input, out FrameFacts facts)
        {
            Classification c = Classify(input);
            facts = LastFacts;
            return c;
        }

        public Classification Classify(Frame input)
        {
            if (input == null) throw new ArgumentNullException("input");
            LastFacts = null;
            Frame frame;
            if (!input.TryNormalise(out frame))
            {
                // Not a 9:16 portrait frame: the BlueStacks launcher or the Google Play page are wide, anything else is unknown.
                if (input.Width >= 480 && input.Width >= input.Height * 1.3)
                    return new Classification(ScreenId.Landscape, 0.95, "landscape " + input.Width + "x" + input.Height + ": the launcher or the Play page, not the game");
                return new Classification(ScreenId.Unknown, 0, "frame shape " + input.Width + "x" + input.Height + " is not a game screen");
            }

            var facts = new FrameFacts(frame, ocr);
            LastFacts = facts;
            Classification result = Decide(facts);
            if (result != null) return result;
            // A screen the owner taught (0.6.0) is looked for only when nothing known matched, so a taught screen can never take a known screen's place.
            IReadOnlyList<AnvilAide.Teach.TaughtScreen> taught = Taught;
            if (taught != null)
                foreach (AnvilAide.Teach.TaughtScreen t in taught)
                    if (t != null && t.Mismatch(frame) == null)
                        return new Classification(ScreenId.Unknown, 0, "the taught screen '" + t.Name + "' (only its taught close button may be tapped)") { Taught = t };
            return new Classification(ScreenId.Unknown, 0, "no screen matched (" + facts.Dimming + ", close button y " + facts.CloseButtonY + ", nav X " + facts.NavCloseSlot + ")");
        }

        /// <summary>The screens taught with "Teach this screen" (0.6.0); consulted only for frames that match no known screen. Null or empty: none.</summary>
        public IReadOnlyList<AnvilAide.Teach.TaughtScreen> Taught { get; set; }

        static Classification Yes(ScreenId id, double confidence, string why)
        {
            return new Classification(id, confidence, why);
        }

        Classification Decide(FrameFacts f)
        {
            Classification c = PetReveal(f);
            if (c != null) return c;
            if (PetMergeShown(f)) return Yes(ScreenId.PetMerge, 0.93, "white panel on black with the grey header card and the four rarity paws of the pet merge picker");
            if (MountMergeShown(f)) return Yes(ScreenId.MountMerge, 0.93, "white panel on black with the grey header card and the two horseshoes of the mount merge picker");
            switch (f.Dimming)
            {
                case Dimming.Bright: return Bright(f);
                case Dimming.Dim1: return Popup(f, false);
                case Dimming.Dim2: return Popup(f, true);
            }
            return TextBlockers(f);
        }

        // ================================================================ pet reveal

        static Classification PetReveal(FrameFacts f)
        {
            Frame fr = f.Frame;
            // A near-uniform (14,17,27) screen with one small tile in the middle.
            int total = 0, background = 0;
            for (int y = 40; y < fr.Height; y += 48)
                for (int x = 20; x < fr.Width; x += 48) { var p = fr.Px(x, y); total++; if (Px.PetRevealBackground(p.r, p.g, p.b)) background++; }
            if (background * 100 < total * 96) return null;
            int tile = 0;
            for (int y = 900; y < 1020; y += 2)
                for (int x = 480; x < 600; x += 2) { var p = fr.Px(x, y); if (!Px.PetRevealBackground(p.r, p.g, p.b)) tile++; }
            if (tile < 100) return null;
            return Yes(ScreenId.PetReveal, 0.95, "uniform (14,17,27) screen with a tile in the middle");
        }

        // ================================================================ full-screen pages (nav bar bright)

        Classification Bright(FrameFacts f)
        {
            int slot = f.NavCloseSlot;
            switch (slot)
            {
                case Layout.PanelSlot: return Tabs(f);
                case Layout.DungeonsSlot: return Dungeons(f);
                case Layout.PvpSlot: return PvpLeague(f);
                case Layout.ShopSlot: return Shop(f);
                case Layout.ClanSlot: return ClanPage(f);
            }
            return NoNavX(f);
        }

        static Classification Tabs(FrameFacts f)
        {
            bool skills = f.Has(Layout.TabSkills, Px.BrightBlue, 0.5);
            bool pets = f.Has(Layout.TabPets, Px.BrightBlue, 0.5);
            bool tech = f.Has(Layout.TabTech, Px.BrightBlue, 0.5);
            int selected = (skills ? 1 : 0) + (pets ? 1 : 0) + (tech ? 1 : 0);
            if (selected != 1) return null;
            // The grey band under the tab bar frames the page; at the screen edges the page is white (Skills, Tech) or the dark egg band (Pets).
            bool band = f.Has(new Rect(0, 1650, 40, 40), A.FooterGrey, 0.9) && f.Has(new Rect(1040, 1650, 40, 40), A.FooterGrey, 0.9);
            if (!band) return null;
            bool whiteEdges = f.Has(new Rect(0, 1000, 30, 480), Px.BrightWhite, 0.9) && f.Has(new Rect(1050, 1000, 30, 480), Px.BrightWhite, 0.9);
            if (skills && whiteEdges) return Yes(ScreenId.Skills, 0.92, "nav X in the middle slot, Skills tab selected");
            if (pets && f.Has(new Rect(0, 1350, 30, 240), A.EggNavy, 0.9) && f.Has(new Rect(1050, 1350, 30, 240), A.EggNavy, 0.9)) return Yes(ScreenId.Pets, 0.92, "nav X in the middle slot, Pets tab selected");
            if (!tech || !whiteEdges) return null;
            // Tech tab: the root has the cards; a tree page has the round info button at the top right.
            bool infoDark = f.Has(new Rect(995, 232, 36, 30), A.Dark, 0.3);
            bool infoWhite = f.Has(new Rect(995, 232, 36, 30), Px.BrightWhite, 0.8);
            bool back = f.Has(new Rect(40, 1495, 60, 60), Px.StrongRed, 0.1);
            if (infoDark && back) return Yes(ScreenId.TechTree, 0.9, "Tech tab selected, info button at the top right (a tree page)");
            if (infoWhite && back) return Yes(ScreenId.TechRoot, 0.9, "Tech tab selected, no info button (the tree cards)");
            return null;
        }

        /// <summary>
        /// The clan page (live 2026-11-05): the red X in the clan slot of the bottom bar, the grey band that frames the page's own tab bar at both
        /// edges, and the tab bar itself: four tabs (Members, Missions, a locked one, War), each a blue (selected) or near-black (idle) pill, with
        /// exactly ONE selected. The Members tab selected, over the clan header (dark navy) and white page margins, is
        /// <see cref="ScreenId.ClanMembers"/>; any other selected tab is <see cref="ScreenId.ClanOtherTab"/>. One pixel decides nothing: every
        /// strip must agree. The PvP, dungeon and Skills/Pets/Tech pages show their own X in another slot and never reach this method.
        /// </summary>
        static Classification ClanPage(FrameFacts f)
        {
            bool band = f.Has(new Rect(0, 1650, 40, 40), A.FooterGrey, 0.9) && f.Has(new Rect(1040, 1650, 40, 40), A.FooterGrey, 0.9);
            if (!band) return null;
            // A red notification dot can sit on a tab's top edge (live 2026-11-06: the Missions strip read 92% black, 5% red): a strip is
            // selected or idle by its main colour (at least 75%, with none of the other), so a dot covering part of it decides nothing.
            int blue = 0, selected = -1;
            bool readable = true;
            for (int i = 0; i < Layout.ClanTabBands.Length; i++)
            {
                Rect strip = Layout.ClanTabBands[i];
                double b = Px.Fraction(f.Frame, strip, Px.BrightBlue), k = Px.Fraction(f.Frame, strip, Px.NearBlack);
                if (b >= 0.75 && k <= 0.05) { blue++; selected = i; }
                else if (!(k >= 0.75 && b <= 0.05)) readable = false;
            }
            if (!readable || blue != 1)
            {
                // The red X in the clan slot over the page's grey band, but a tab bar that cannot be read (a new tab, an event banner): still a
                // clan page, so it can always be left. ClanOtherTab forbids everything above the tab bar; only the verified X (and a verified
                // Members tab) can be tapped. It is never read as the member list.
                return Yes(ScreenId.ClanOtherTab, 0.8, "nav X in the clan slot over the clan page's band, tab bar not read (" + blue + " selected)");
            }
            if (selected == Layout.ClanWarTabIndex)
            {
                // The War tab over a running war: the blue/red split header and the two blue buttons under the action list. A War tab that shows
                // anything else (no war running, an event page) stays a ClanOtherTab, where only the tab bar and the X are tappable.
                bool ended;
                if (WarPage(f, out ended))
                {
                    Classification war = Yes(ScreenId.ClanWar, 0.9, ended ? "nav X in the clan slot, War tab selected, the war's Final Result (one half of the header navy), Rewards and Days & Results buttons"
                        : "nav X in the clan slot, War tab selected, blue/red war header, Rewards and Days & Results buttons");
                    war.WarEnded = ended;
                    return war;
                }
                return Yes(ScreenId.ClanOtherTab, 0.9, "nav X in the clan slot, clan tab bar with the War tab selected but the war page is not as captured");
            }
            // The Missions tab with its Rallies list (0.6.13, live 2026-12-03): opened by the rally icon on Home. Anything else on the Missions tab stays a ClanOtherTab.
            if (selected == Layout.ClanMissionsTabIndex && RalliesPage(f))
                return Yes(ScreenId.ClanRallies, 0.9, "nav X in the clan slot, Missions tab selected, the Missions | Rallies switch on Rallies, the red back arrow and the white Rallies page");
            if (selected != Layout.ClanMembersTabIndex)
                return Yes(ScreenId.ClanOtherTab, 0.9, "nav X in the clan slot, clan tab bar with tab " + selected + " selected (not Members)");
            // Below the clan name (a long, user-chosen name runs far to the right on the first line; the stat lines under it are short) and left of the gear.
            bool header = f.Has(new Rect(760, 100, 170, 85), A.NavyBackground, 0.95);
            bool margins = f.Has(new Rect(0, Layout.ClanListTop, 30, Layout.ClanListBottom - Layout.ClanListTop), Px.BrightWhite, 0.95)
                && f.Has(new Rect(1050, Layout.ClanListTop, 30, Layout.ClanListBottom - Layout.ClanListTop), Px.BrightWhite, 0.95);
            if (header && margins) return Yes(ScreenId.ClanMembers, 0.92, "nav X in the clan slot, Members tab selected, clan header and white list margins");
            // The Members tab, but the page around the list does not look as captured: never read as the list, but it can be left (X only).
            return Yes(ScreenId.ClanOtherTab, 0.8, "nav X in the clan slot, Members tab selected but the clan header or list margins are not as captured");
        }

        /// <summary>
        /// The Rallies list on the clan page's Missions tab (live 2026-12-03, research\live-w49\rally): the Missions | Rallies switch above the tab bar with its right
        /// half blue (x 536..790, y 1452..1514) and its left half near black, the red back arrow at its left (x 37..102, y 1499..1543), white page margins down
        /// both edges, and the black outline of the white "Rallies" title at the top. Every part must agree.
        /// </summary>
        internal static bool RalliesPage(FrameFacts f)
        {
            bool rallies = f.Has(Layout.RalliesSwitchOn, Px.BrightBlue, 0.6);
            bool missions = f.Has(Layout.RalliesSwitchOff, Px.NearBlack, 0.6);
            bool back = Px.Count(f.Frame, Layout.RalliesBackArrow, Px.StrongRed) >= 800;
            bool margins = f.Has(new Rect(0, 140, 40, 1280), Px.BrightWhite, 0.97) && f.Has(new Rect(1040, 140, 40, 1280), Px.BrightWhite, 0.97);
            bool title = Px.Count(f.Frame, Layout.RalliesTitle, Px.NearBlack) >= 1200 && Px.Count(f.Frame, Layout.RalliesTitle, Px.BrightWhite) >= 3000;
            return rallies && missions && back && margins && title;
        }

        /// <summary>
        /// The War page's own anchors (live 2026-11-11): our blue half left, their red half right, and the Rewards and Days &amp; Results buttons. Once the war is
        /// over (live 2026-11-16, the Final Result page) the loser's half turns navy: blue and navy after a win (seen), navy and red after a loss (not seen yet,
        /// assumed the mirror). Both halves navy, or any other mix, is not a war page.
        /// </summary>
        static bool WarPage(FrameFacts f, out bool ended)
        {
            ended = false;
            bool buttons = f.Has(new Rect(600, 1468, 100, 8), Px.BrightBlue, 0.8) && f.Has(new Rect(792, 1470, 10, 50), Px.BrightBlue, 0.8)
                && f.Has(new Rect(150, 1460, 400, 60), Px.BrightWhite, 0.95);
            if (!buttons) return false;
            // Each half is checked between the middle and its MVP chip. The opponent's MVP chip (darker red, right-aligned from x 1061, about 790
            // for "Rimecap") covered a quarter of the old right box (560..860): from war day 1 of 2026-11-16 the War page was "not as captured"
            // and no war was read for two days (live 2026-11-17, research\live-w17). Our own chip runs from x 20 to about 290.
            Rect left = new Rect(330, 400, 200, 60), right = new Rect(560, 400, 190, 60);
            bool blue = f.Has(left, A.WarBlue, 0.9), red = f.Has(right, A.WarRed, 0.9);
            if (blue && red) return true;
            bool leftNavy = f.Has(left, A.NavyBackground, 0.9), rightNavy = f.Has(right, A.NavyBackground, 0.9);
            ended = (blue && rightNavy) || (leftNavy && red);
            return ended;
        }

        static Classification WarResults(FrameFacts f)
        {
            bool header = f.Has(new Rect(170, 355, 80, 30), A.WarBlue, 0.9) && f.Has(new Rect(850, 355, 60, 30), A.WarRed, 0.9);
            bool table = f.Has(new Rect(180, 1480, 290, 28), Px.BrightWhite, 0.95) && f.Has(new Rect(176, 905, 8, 50), A.RowGrey, 0.8);
            if (header && table) return Yes(ScreenId.WarResults, 0.92, "close button at 1578, blue/red War Results header, white table");
            return null;
        }

        static Classification WarDay(FrameFacts f)
        {
            bool panel = f.Has(new Rect(150, 435, 230, 95), Px.BrightWhite, 0.95) && f.Has(new Rect(700, 435, 230, 95), Px.BrightWhite, 0.95)
                && f.Has(new Rect(150, 1400, 320, 60), Px.BrightWhite, 0.95) && f.Has(new Rect(620, 1400, 290, 60), Px.BrightWhite, 0.95);
            if (panel) return Yes(ScreenId.WarDay, 0.9, "close button at 1495, white Day N Actions panel over a double-dimmed backdrop");
            return null;
        }

        static Classification WarRewards(FrameFacts f)
        {
            bool banner = f.Has(new Rect(200, 430, 100, 50), Px.BrightBlue, 0.9) && f.Has(new Rect(780, 430, 100, 50), Px.BrightBlue, 0.9);
            bool body = f.Has(new Rect(150, 980, 70, 500), A.PanelNavy, 0.9) && f.Has(new Rect(860, 980, 70, 500), A.PanelNavy, 0.9);
            if (banner && body) return Yes(ScreenId.WarRewards, 0.92, "close button at 1537, blue War Rewards banner, dark rewards panel");
            return null;
        }

        static Classification Dungeons(FrameFacts f)
        {
            int open = 0;
            foreach (int y in new[] { 395, 665, 926, 1188 })
                if (f.Has(new Rect(790, y, 80, 30), Px.BrightBlue, 0.15)) open++;
            bool back = f.Has(new Rect(40, 1635, 60, 60), Px.StrongRed, 0.2);
            if (open >= 2 && back) return Yes(ScreenId.Dungeons, 0.9, "nav X on the dungeon door, " + open + " Open buttons");
            return null;
        }

        static Classification PvpLeague(FrameFacts f)
        {
            bool background = f.Has(new Rect(0, 250, 70, 1100), A.NavyBackground, 0.6);
            bool challenge = f.Has(new Rect(440, 1600, 200, 60), Px.BrightBlue, 0.3);
            if (background && challenge) return Yes(ScreenId.PvpLeague, 0.9, "nav X on the PvP slot, dark league page, Challenge button");
            if (background && SeasonEndedBand(f.Frame))
            {
                Classification ended = Yes(ScreenId.PvpLeague, 0.9, "nav X on the PvP slot, dark league page, \"Season has ended!\" where the Challenge button belongs");
                ended.SeasonEnded = true;
                return ended;
            }
            return null;
        }

        /// <summary>
        /// The league page between two seasons (live 2026-11-15 19:06 to 2026-11-16, w16-pvp-league.png): the grey band under the pinned own row is bare where the
        /// blue Challenge button sits during a season (above and below the text), with no blue at all, and one line of black text ("Season has ended!") across the
        /// middle. The Challenge button's own frame covers the same rows in blue, so a page with the button never matches.
        /// </summary>
        internal static bool SeasonEndedBand(Frame fr)
        {
            bool bare = Px.Fraction(fr, new Rect(360, 1570, 360, 28), A.FooterGrey) >= 0.95 && Px.Fraction(fr, new Rect(360, 1665, 360, 35), A.FooterGrey) >= 0.95
                && Px.Fraction(fr, new Rect(100, 1580, 200, 120), A.FooterGrey) >= 0.95 && Px.Fraction(fr, new Rect(780, 1580, 200, 120), A.FooterGrey) >= 0.95;
            if (!bare) return false;
            double blue = Px.Fraction(fr, new Rect(330, 1560, 420, 150), Px.BrightBlue);
            double text = Px.Fraction(fr, new Rect(330, 1605, 420, 45), Px.NearBlack);
            return blue < 0.01 && text >= 0.12 && text <= 0.6;
        }

        static Classification Shop(FrameFacts f)
        {
            bool purple = f.Has(new Rect(0, 300, 30, 1000), A.ShopPurple, 0.5);
            if (purple) return Yes(ScreenId.Shop, 0.95, "nav X on the shop slot, purple shop background");
            return null;
        }

        static Classification NoNavX(FrameFacts f)
        {
            // Home and the forged-item popup show the grey equipment panel at both screen edges and the chat strip below it.
            bool homePage = f.Has(new Rect(0, 1150, 90, 470), A.HomePanel, 0.95) && f.Has(new Rect(990, 1150, 90, 470), A.HomePanel, 0.95) && f.Has(new Rect(1030, 1645, 50, 60), A.ChatGrey, 0.8);
            // While the game's Auto Forge runs, the anvil's glow washes over the lower left of the panel (live 2026-11-11, w11-auto-forge-running.png), so the left edge is
            // judged only above the glow, the right edge as before.
            bool runningPage = f.Has(new Rect(0, 1150, 90, 230), A.HomePanel, 0.95) && f.Has(new Rect(990, 1150, 90, 470), A.HomePanel, 0.9) && f.Has(new Rect(1030, 1645, 50, 60), A.ChatGrey, 0.8);
            bool forgeBtn = f.Has(Layout.HomeForgeLevelButton, Px.BrightBlue, 0.3);
            bool autoBtn = f.Has(Layout.HomeAutoButton, Px.BrightBlue, 0.4);
            bool sell = f.Has(new Rect(220, 1520, 100, 50), Px.StrongRed, 0.5);
            bool equip = f.Has(new Rect(570, 1520, 80, 50), Px.BrightBlue, 0.5);
            // the forged-item popup darkens the equipment panel (about 23,23,23) but not the stage above it or the navigation bar
            bool darkPanel = f.Has(new Rect(0, 1150, 90, 470), A.PanelFog, 0.95) && f.Has(new Rect(990, 1150, 90, 470), A.PanelFog, 0.95);
            if (darkPanel && sell && equip) return Yes(ScreenId.ForgedItem, 0.9, "Sell and Equip buttons over the darkened home page");
            bool leave = f.Has(new Rect(440, 1680, 200, 50), Px.StrongRed, 0.5) && f.Has(new Rect(0, 1760, 1080, 150), Px.BrightWhite, 0.9);
            if (leave) return Yes(ScreenId.PvpBattle, 0.9, "red Leave button and no navigation bar");
            if (homePage && forgeBtn && autoBtn)
            {
                // an item card where the anvil belongs (the blue Auto button is there, so no run is going): a forged item waits on the anvil
                bool waiting = ItemWaitingOnAnvil(f);
                Classification home = Yes(ScreenId.Home, 0.92, "Forge Level and Auto buttons on the equipment panel, navigation bar without X" + (waiting ? "; an item card waits on the anvil" : ""));
                home.ItemWaiting = waiting;
                return home;
            }
            // The game's own Auto Forge is running: the blue Auto button is gone and a bare spinning-arrows icon sits on the grey panel (live 2026-11-11).
            if (runningPage && forgeBtn && !autoBtn && AutoSpinnerShown(f)) return Yes(ScreenId.AutoRunning, 0.9, "Forge Level button, spinning Auto icon on the bare panel (the game's Auto Forge is running)");
            return null;
        }

        /// <summary>
        /// An item waiting on the anvil (live 2026-11-11, research\live-w11\anvil-waiting): after a crash mid-run the game keeps the item its Auto Forge kept (a target) as a
        /// card where the anvil and its hammer count normally are. The card is a black-outlined square (x 468..611, y 1466..1608) filled with the item's rarity colour (a
        /// saturated colour all along its two sides), has the item art in the middle, a star under it and a RED DOT at its top-right, and nothing of the anvil's brown is
        /// left. Only judged on Home with the blue Auto button (a running forge shows the spinner instead, and the stack of item cards that flies over the anvil during a
        /// run has no outline at this place and no dot). A card of the plainest rarity (not coloured) is not recognised: the answer is then "no", the safe one.
        /// </summary>
        internal static bool ItemWaitingOnAnvil(FrameFacts f)
        {
            return WaitingCardLeft(f) >= 0;
        }

        /// <summary>
        /// The x of the front waiting card's left outline, or -1 when no waiting card is seen. One card has its outline at x 469 (live 2026-11-11). Several kept items
        /// (live 2026-11-19, research\live-w19\anvil-stack: the game's Auto Forge with "Continue forging when target equipment is found" stacks every kept target on the
        /// anvil) show as a front card with the others stacked behind it to its right, and the game centres the whole stack, so the front card moves left as the stack
        /// grows (x 399 with about a dozen cards; x 370 with about 18, live 2026-11-26, research\live-w27). The front card is searched from x <see cref="WaitingCardMinX"/> to <see cref="WaitingCardMaxX"/>, the first place
        /// where every mark of a card is found: both side outlines 139 px apart, the top and bottom outlines, rarity-coloured sides, the red dot at its top-right, and
        /// none of the anvil's brown on the anvil's spot.
        /// </summary>
        internal static int WaitingCardLeft(FrameFacts f)
        {
            if (f.Frac(Layout.HomeWaitingCard, A.AnvilBrown) >= 0.2) return -1;
            for (int x = WaitingCardMinX; x <= WaitingCardMaxX; x++)
            {
                if (!f.Has(new Rect(x, 1485, 3, 105), A.CardOutline, 0.85) || !f.Has(new Rect(x + 139, 1485, 3, 105), A.CardOutline, 0.85)) continue;
                if (!f.Has(new Rect(x + 13, 1466, 100, 3), A.CardOutline, 0.8) || !f.Has(new Rect(x + 13, 1606, 100, 3), A.CardOutline, 0.55)) continue;
                if (!f.Has(new Rect(x + 5, 1490, 12, 95), A.Saturated, 0.85) || !f.Has(new Rect(x + 125, 1495, 12, 90), A.Saturated, 0.85)) continue;
                if (Px.Count(f.Frame, new Rect(x + 119, 1466, 26, 26), Px.StrongRed) < 150) continue;
                return x;
            }
            return -1;
        }

        /// <summary>
        /// The range searched for the front waiting card's left outline. 0.5.6: from x 330 (it was 380, and a stack of about 18 kept items, front card at x 370,
        /// was not seen, so the hammer count stayed hidden and forging for crowns was skipped for a day). Each further card moves the front card about 8 px left.
        /// Live 2026-12-02 10:49 (the owner's screenshot): a larger stack put the front card at about x 324, so it was missed again and the forge upgrade skipped forging
        /// ("the hammer count could not be read"). Now from x 170, about 18 more cards. Every front card in this range is under one of the four tap points
        /// (<see cref="Catalog.Home.WaitingItem"/> at x 500, <see cref="Catalog.Home.WaitingStack"/> at x 440, <see cref="Catalog.Home.WaitingStackLarge"/> at x 360,
        /// <see cref="Catalog.Home.WaitingStackHuge"/> at x 280).
        /// </summary>
        internal const int WaitingCardMinX = 170, WaitingCardMaxX = 475;

        /// <summary>
        /// Why the tap at <paramref name="tapX"/> would not land on the front waiting card clear of its red dot (at least 20 px inside its left outline and 7 px left of
        /// the dot's box), or null when it does. A stack so large that its front card leaves the tap point is recognised but never tapped.
        /// </summary>
        internal static string WaitingCardTapProblem(FrameFacts f, int tapX)
        {
            int left = WaitingCardLeft(f);
            if (left < 0) return "the item card is not seen on the anvil's spot " + Layout.HomeWaitingCard;
            if (tapX < left + 20 || tapX > left + 112) return "the front item card (left edge x " + left + ") is not under the tap at x " + tapX;
            return null;
        }

        /// <summary>
        /// The spinning-arrows icon of a running Auto Forge: dark ink on a light panel, no blue button face, no pink gem mark. The panel under the icon is the bare
        /// grey one, or (live 2026-11-11, research\live-w11\autorun2, four frames in a dozen) tinted by the glow of the item cards flying past (teal, purple) or
        /// partly covered by a crown popup, so the base is "panel grey or any light, softly tinted pixel" and only a fifth of the box has to be base.
        /// </summary>
        internal static bool AutoSpinnerShown(FrameFacts f)
        {
            Rect r = Layout.HomeAutoSpinner;
            return f.Frac(r, A.SpinnerBase) >= 0.2 && f.Frac(r, A.SpinnerInk) >= 0.12 && f.Frac(r, Px.BrightBlue) < 0.01 && f.Frac(r, Px.PinkGem) < 0.002;
        }

        // ================================================================ popups (backdrop dimmed)

        Classification Popup(FrameFacts f, bool dim2)
        {
            int cy = f.CloseButtonY;
            if (cy < 0)
            {
                Classification notice = Maintenance(f);
                if (notice != null) return notice;
                Classification defeat = DungeonDefeat(f);
                if (defeat != null) return defeat;
                // A white one-button info popup that is not about maintenance (live 2026-11-11: "Skin Giveaway!"). The dark-screen text blockers come first
                // for a panel that is only left alone (Unknown); an accepted announcement is final.
                Classification announcement = Announcement(f);
                if (announcement != null && announcement.Id == ScreenId.Announcement) return announcement;
                return TextBlockers(f) ?? announcement;
            }
            Classification c = null;
            if (!dim2)
            {
                // The forge panel's height follows its content, so its close button is not at one fixed y: it is recognised by its own
                // probability table and then split into ForgePanel (Close only) and ForgeUpgrade (a located, gem-free action button).
                Classification forge = ForgeFamily(f);
                if (forge != null) return forge;
                if (f.CloseButtonAt(Layout.OfflineCloseY)) c = Offline(f);
                else if (f.CloseButtonAt(Layout.ProfileCloseY)) c = Profile(f, false);
                else if (f.CloseButtonAt(Layout.EggCloseY)) c = PetInfo(f) ?? Egg(f);
                else if (f.CloseButtonAt(Layout.TechPanelCloseY)) c = TechPanel(f);
                else if (f.CloseButtonAt(Layout.DungeonModalCloseY)) c = DungeonModal(f);
                else if (f.CloseButtonAt(Layout.ChooseOpponentCloseY)) c = ChooseOpponent(f);
                else if (f.CloseButtonAt(Layout.PvpResultCloseY)) c = PvpResult(f);
                else if (f.CloseButtonAt(Layout.ClanJoinCloseY)) c = ClanJoin(f);
                else if (f.CloseButtonAt(Layout.ForgePanelCloseY)) c = ForgePanel(f);
                else if (f.CloseButtonAt(Layout.AutoForgeCloseY)) c = AutoForge(f);
                else if (f.CloseButtonAt(Layout.FairyCloseY)) c = FairyPopup(f);
                else if (f.CloseButtonAt(Layout.ProgressPassCloseY)) c = ProgressPass(f);
                else if (f.CloseButtonAt(Layout.WarResultsCloseY)) c = WarResults(f);
                else if (f.CloseButtonAt(Layout.WarRewardsCloseY)) c = WarRewards(f);
                else if (f.CloseButtonAt(Layout.WarDayCloseY)) c = WarDay(f);
                else if (f.CloseButtonAt(Layout.MountsCloseY)) c = Mounts(f);
            }
            else
            {
                if (f.CloseButtonAt(Layout.PetInfoCloseY)) c = MountInfo(f);
                else if (f.CloseButtonAt(Layout.WarDayCloseY)) c = WarDay(f);
                else if (f.CloseButtonAt(Layout.ProfileCloseY)) c = Profile(f, true);
                else if (f.CloseButtonAt(Layout.FairyChooserCloseY)) c = FairyChooser(f);
                // After a reconnect (live 2026-11-05 10:55, after the server maintenance) the game shows the Offline Reward popup over a
                // black screen: Home is not drawn behind it yet, so the backdrop reads as twice dimmed. The popup's own anchors decide.
                else if (f.CloseButtonAt(Layout.OfflineCloseY)) c = Offline(f);
            }
            return c;
        }

        static Classification Offline(FrameFacts f)
        {
            // The header band can be crossed by the coins and hammers that fly after Collect: then a clear band above it
            // (between the title and the rate icons) must be dark and the lower band still mostly dark.
            bool header = f.Has(new Rect(190, 780, 700, 90), Px.NearBlack, 0.9)
                || (f.Has(new Rect(190, 596, 700, 44), Px.NearBlack, 0.9) && f.Has(new Rect(190, 780, 700, 90), Px.NearBlack, 0.6));
            bool body = f.Has(new Rect(190, 1335, 700, 85), Px.BrightWhite, 0.9);
            bool button = f.Has(new Rect(440, 1225, 200, 40), A.ButtonBlueOrGrey, 0.4);
            if (header && body && button) return Yes(ScreenId.OfflineReward, 0.95, "close button at 1480, dark header, white body, Collect button");
            return null;
        }

        static Classification Profile(FrameFacts f, bool dim2)
        {
            bool panel = f.Has(new Rect(170, 1440, 740, 120), Px.BrightWhite, 0.95) && f.Has(new Rect(170, 440, 740, 30), Px.BrightWhite, 0.9);
            if (!panel) return null;
            // Opened from Home the backdrop is the dimmed Home page (its name plate shows); an opponent's card opens over the
            // Choose an Opponent popup, so the backdrop is darkened twice.
            if (f.TopLeftLum >= 12 && !dim2) return Yes(ScreenId.OwnProfile, 0.9, "profile card over the dimmed home page");
            if (dim2 || f.TopLeftLum <= 4) return Yes(ScreenId.OpponentProfile, 0.85, "profile card over a double-dimmed backdrop");
            return null;
        }

        /// <summary>
        /// A pet's info popup (live 2026-11-19, research\live-w19): its close X is where the egg popup's is, and its blue left button would pass the egg
        /// popup's Hatch test, so it is told apart first: the white panel starts at y 780 (the egg panel at 797), two buttons side by side (Upgrade, always
        /// blue, x 220..517; Equip blue or Remove red, x 562..859, y 1130..1270) with a white gap between them where the egg popup has its one wide button.
        /// </summary>
        public static bool PetInfoShown(FrameFacts f, out bool remove)
        {
            remove = false;
            bool panelTop = f.Has(new Rect(170, 782, 740, 12), Px.BrightWhite, 0.9);
            bool left = f.Has(Layout.PetInfoUpgrade, Px.BrightBlue, 0.8);
            bool gap = f.Has(new Rect(527, 1135, 26, 120), Px.BrightWhite, 0.9);
            bool blue = f.Has(Layout.PetInfoAction, Px.BrightBlue, 0.8);
            remove = f.Has(Layout.PetInfoAction, Px.StrongRed, 0.8);
            return panelTop && left && gap && (blue || remove);
        }

        static Classification PetInfo(FrameFacts f)
        {
            bool remove;
            if (!PetInfoShown(f, out remove)) return null;
            return Yes(ScreenId.PetInfo, 0.93, "close button at 1404, white panel from y 780, Upgrade and " + (remove ? "red Remove" : "blue Equip") + " buttons");
        }

        /// <summary>
        /// The Mounts popup over Home (live 2026-11-25, research\live-w25): its red X at y 1552, the white panel's margins left and right of the grid (x 140..180,
        /// 900..940, y 540..1240), the dark "Mounts" title on white above them, and the Summon x1 button's top band. That button is blue, or grey (163,163,163)
        /// when the mount keys do not cover its price (live 2026-11-25: 13 keys, Summon costs 47; the popup was not recognized and the round gave up on it).
        /// Summon itself is never pressed.
        /// </summary>
        public static bool MountsShown(FrameFacts f)
        {
            bool margins = f.Has(Layout.MountGridMargin, Px.BrightWhite, 0.97) && f.Has(new Rect(900, 540, 40, 700), Px.BrightWhite, 0.97);
            bool title = f.Has(Layout.MountsTitle, A.Dark, 0.08) && f.Has(Layout.MountsTitle, Px.BrightWhite, 0.4);
            bool summon = f.Has(new Rect(410, 1278, 270, 12), A.ButtonBlueOrGrey, 0.8);
            return margins && title && summon;
        }

        static Classification Mounts(FrameFacts f)
        {
            if (!MountsShown(f)) return null;
            return Yes(ScreenId.Mounts, 0.92, "close button at 1552, white panel margins around the grid, Mounts title, the blue Summon button");
        }

        /// <summary>
        /// A mount's info popup (live 2026-11-25): the pet popup's very panel and buttons (<see cref="PetInfoShown"/>), but over the Mounts popup, so the
        /// backdrop is dimmed twice (a pet's popup sits over the bright Pets page, dimmed once). The twice-dimmed Mounts panel shows on both sides of the popup.
        /// </summary>
        public static bool MountInfoShown(FrameFacts f, out bool remove)
        {
            if (!PetInfoShown(f, out remove)) return false;
            return f.Dimming == Dimming.Dim2;
        }

        /// <summary>
        /// Null when Home's mount slot (x 635..938, y 1281..1416) is drawn at its place; else why not (0.6.8). The slot's left and top edges must be lines
        /// clearly darker than the pixels on both sides of them along at least 35% of each edge: the solid outline of a mount's tile (all of it), or the grey
        /// dashes of the empty slot (no mount equipped, live 2026-12-02 01-home; about 45%). The comparison is relative because the stage's purple glow tints the
        /// lower part of the tile's outline to about (31,23,76) (live 2026-12-02 08:56..14:17), which the old fixed "black" test refused every hour.
        /// </summary>
        public static string MountSlotProblem(FrameFacts f)
        {
            if (f == null || f.Frame == null) return "no frame";
            Frame fr = f.Frame;
            int left = 0, leftN = 0, top = 0, topN = 0;
            for (int y = 1288; y <= 1414; y += 2, leftN++)
                if (EdgeLine(Lum(fr, 636, y), Lum(fr, 629, y), Lum(fr, 643, y))) left++;
            for (int x = 646; x <= 930; x += 2, topN++)
                if (EdgeLine(Lum(fr, x, 1282), Lum(fr, x, 1275), Lum(fr, x, 1289))) top++;
            double l = (double)left / leftN, t = (double)top / topN;
            if (l >= 0.35 && t >= 0.35) return null;   // a mount's tile (about 100%) or the dashed empty slot (about 45%)
            return "the mount slot's outline is not seen (left edge " + Math.Round(l * 100) + "%, top edge " + Math.Round(t * 100) + "% of a line at x 636 and y 1282)";
        }

        static int Lum(Frame f, int x, int y) { var p = f.Px(x, y); return (p.r + p.g + p.b) / 3; }

        /// <summary>A line pixel: much darker than the inside of the slot and clearly darker than the page outside it.</summary>
        static bool EdgeLine(int line, int outside, int inside) { return line + 60 <= inside && line + 35 <= outside; }

        /// <summary>
        /// The pet merge picker (0.6.8; live 2026-12-02, research\live-w49\clutch2 06..17): a white panel (x 140..940) on a black screen, the grey (183) header
        /// card (its xp bar fills as xp is added, so it is not used), and the four rarity paws in their own colours: grey (186) x 410, blue (28,175,255) x 496, green (48,204,46) x 582 and yellow
        /// (248,255,28) x 668. The mount merge picker has two horseshoe buttons at other places and is not this screen.
        /// </summary>
        public static bool PetMergeShown(FrameFacts f)
        {
            if (f == null || f.Frame == null) return false;
            bool backdrop = f.Has(new Rect(20, 300, 100, 1300), Px.NearBlack, 0.97) && f.Has(new Rect(960, 300, 100, 1300), Px.NearBlack, 0.97);
            bool margin = f.Has(Layout.PetMergeMargin, Px.BrightWhite, 0.97);
            bool header = f.Has(Layout.PetMergeHeader, (r, g, b) => Near(r, 183, 8) && Near(g, 183, 8) && Near(b, 183, 8), 0.85);
            bool paws = f.Has(PawAt(410), (r, g, b) => Near(r, 186, 6) && Near(g, 186, 6) && Near(b, 186, 6), 0.25)
                && f.Has(PawAt(496), (r, g, b) => b > 220 && r < 60 && g > 140 && g < 200, 0.25)
                && f.Has(PawAt(582), (r, g, b) => g > 170 && r < 90 && b < 90, 0.25)
                && f.Has(PawAt(668), (r, g, b) => r > 220 && g > 220 && b < 80, 0.25);
            return backdrop && margin && header && paws;
        }

        /// <summary>
        /// The mount merge picker (0.6.9; live research\live-w49\clutch 16..24, clutch3): the pet picker's black backdrop, white margin and grey header, with
        /// a grey (186, or 220 while on) horseshoe at x 496 and a blue (28,175,255) one at x 582, and nothing at x 410 and 668 where the pet picker has its grey and yellow paws.
        /// </summary>
        public static bool MountMergeShown(FrameFacts f)
        {
            if (f == null || f.Frame == null) return false;
            bool backdrop = f.Has(new Rect(20, 300, 100, 1300), Px.NearBlack, 0.97) && f.Has(new Rect(960, 300, 100, 1300), Px.NearBlack, 0.97);
            bool margin = f.Has(Layout.PetMergeMargin, Px.BrightWhite, 0.97);
            bool header = f.Has(Layout.PetMergeHeader, (r, g, b) => Near(r, 183, 8) && Near(g, 183, 8) && Near(b, 183, 8), 0.85);
            // the grey horseshoe is 186, or 220 while its quick-select is on (23)
            bool shoes = f.Has(PawAt(496), (r, g, b) => r >= 178 && r <= 228 && Math.Abs(r - g) <= 6 && Math.Abs(g - b) <= 6, 0.25)
                && f.Has(PawAt(582), (r, g, b) => b > 220 && r < 60 && g > 140 && g < 200, 0.25)
                && f.Has(PawAt(410), Px.BrightWhite, 0.9) && f.Has(PawAt(668), Px.BrightWhite, 0.9);
            return backdrop && margin && header && shoes;
        }

        static Rect PawAt(int x) { return new Rect(x - 30, 690, 60, 40); }
        static bool Near(byte v, int to, int tol) { return Math.Abs(v - to) <= tol; }

        static Classification MountInfo(FrameFacts f)
        {
            bool remove;
            if (!MountInfoShown(f, out remove)) return null;
            return Yes(ScreenId.MountInfo, 0.93, "close button at 1404 over a twice-dimmed backdrop, white panel from y 780, Upgrade and " + (remove ? "red Remove" : "blue Equip") + " buttons");
        }

        static Classification Egg(FrameFacts f)
        {
            bool hatch = f.Has(new Rect(440, 1215, 200, 40), Px.BrightBlue, 0.4);
            bool body = f.Has(new Rect(170, 1315, 740, 35), Px.BrightWhite, 0.9);
            if (hatch && body) return Yes(ScreenId.PetReady, 0.93, "close button at 1403, Hatch button");
            // The egg popup without a blue button (an empty slot with no egg left to offer): still the egg popup, so its verified close X can
            // be used. The Hatch target needs the blue button AND the word "Hatch", so nothing else becomes tappable.
            // Only with the egg panel's own geometry (its top edge at y 795, dim backdrop above it): other popups drawn a few pixels off also
            // have a close button near y 1403.
            bool panelTop = f.Has(new Rect(170, 808, 740, 14), Px.BrightWhite, 0.9) && !f.Has(new Rect(170, 765, 740, 20), Px.BrightWhite, 0.2);
            if (body && panelTop) return Yes(ScreenId.PetReady, 0.75, "close button at 1403, egg panel, no blue button");
            return null;
        }

        static Classification TechPanel(FrameFacts f)
        {
            bool top = f.Has(new Rect(170, 650, 740, 25), Px.BrightWhite, 0.9);
            bool body = f.Has(new Rect(170, 1190, 300, 60), Px.BrightWhite, 0.9);
            if (top && body) return Yes(ScreenId.TechPanel, 0.9, "close button at 1277, white panel");
            return null;
        }

        static Classification DungeonModal(FrameFacts f)
        {
            bool buttons = f.Has(new Rect(225, 1205, 275, 50), A.ButtonBlueOrGrey, 0.3) && f.Has(new Rect(570, 1205, 290, 50), A.ButtonBlueOrGrey, 0.3);
            // After a sweep the reward icons (potions, tickets) fly across the panel's foot for a while (live 2026-11-18 09:13 and 09:29): the white
            // strip under the buttons is then only partly white, and 0.3.22 left the window as Unknown and stopped the Dungeons task.
            bool body = f.Has(new Rect(250, 1318, 580, 45), Px.BrightWhite, 0.6);
            // The window's own layout, the same for every dungeon: a picture on top that ends where the white panel starts (y 780), and the
            // reward on a grey bar (154,154,154; x 248..831, y 941..1012). The picture's colours are the dungeon's own: Hammer Thief is a bright
            // day, Ghost Town a dark night that is barely coloured (live 2026-11-14, research\live-w14\dungeons), so the picture only has to be
            // something other than the white panel.
            bool edge = f.Has(new Rect(250, 784, 580, 8), Px.BrightWhite, 0.95) && !f.Has(new Rect(250, 764, 580, 10), Px.BrightWhite, 0.3);
            bool picture = !f.Has(new Rect(180, 520, 720, 240), Px.BrightWhite, 0.4);
            bool rewardBar = f.Has(new Rect(255, 950, 60, 50), A.RewardGrey, 0.9) && f.Has(new Rect(255, 945, 570, 60), A.RewardGrey, 0.45);
            if (buttons && body && edge && picture && rewardBar) return Yes(ScreenId.DungeonModal, 0.9, "close button at 1428, picture over the white panel, grey reward bar, Sweep Last and Enter buttons");
            return null;
        }

        static Classification ChooseOpponent(FrameFacts f)
        {
            int rows = 0;
            foreach (int y in Layout.OpponentRowY)
                if (f.Has(new Rect(700, y, 140, 36), A.ButtonBlueOrGrey, 0.4)) rows++;
            if (rows >= 3) return Yes(ScreenId.ChooseOpponent, 0.9, "close button at 1652, " + rows + " challenge buttons");
            return null;
        }

        static Classification PvpResult(FrameFacts f)
        {
            bool panel = f.Has(new Rect(300, 1140, 480, 60), Px.BrightWhite, 0.9);
            if (panel) return Yes(ScreenId.PvpResult, 0.85, "close button at 1254, small white panel");
            return null;
        }

        static Classification ClanJoin(FrameFacts f)
        {
            bool create = f.Has(new Rect(440, 1410, 200, 80), Px.BrightBlue, 0.3);
            bool list = f.Has(new Rect(230, 700, 620, 100), Px.BrightWhite, 0.85);
            if (create && list) return Yes(ScreenId.ClanJoin, 0.9, "close button at 1624, white list and Create a Clan button");
            return null;
        }

        static Classification ForgePanel(FrameFacts f)
        {
            bool body = f.Has(new Rect(230, 1615, 620, 45), Px.BrightWhite, 0.9);
            if (body) return Yes(ScreenId.ForgePanel, 0.85, "close button at 1714, tall white panel");
            return null;
        }

        /// <summary>
        /// The Probability Information panel (the forge level's own upgrade). It is <see cref="ScreenId.ForgeUpgrade"/> only when the bottom
        /// button is located, blue, free of any pink gem mark in or around it, and its words (read with OCR) are Tier Up, Start Upgrade or
        /// Upgrade. The panel with Skip, "Upgrade in progress", a grey button, unreadable words or no OCR engine is
        /// <see cref="ScreenId.ForgePanel"/>, where only the verified Close is tappable.
        /// </summary>
        Classification ForgeFamily(FrameFacts f)
        {
            int cy = f.CloseButtonY;
            if (cy < 1600 || cy > 1800) return null;
            ForgeGeometry g = ForgeGeometry.Find(f.Frame, cy);
            if (g == null) return null;
            if (ocr != null && g.HasAction && g.ActionBlue && g.GemPixelsInSection(f.Frame) <= SafeInput.GemPixelLimit)
            {
                string label;
                ForgeLabelKind kind = ForgeLabel.Read(f, g.Action, out label);
                if (kind == ForgeLabelKind.TierUp || kind == ForgeLabelKind.StartUpgrade || kind == ForgeLabelKind.Upgrade)
                {
                    var up = Yes(ScreenId.ForgeUpgrade, 0.85, "forge panel with a blue gem-free '" + kind + "' button, close button at " + cy);
                    up.CloseY = cy; up.Button = g.Action;
                    return up;
                }
            }
            var panel = Yes(ScreenId.ForgePanel, 0.85, "forge panel (probability table), close button at " + cy);
            panel.CloseY = cy;
            return panel;
        }

        static Classification AutoForge(FrameFacts f)
        {
            bool start = f.Has(new Rect(440, 1540, 200, 80), Px.BrightBlue, 0.3);
            if (start) return Yes(ScreenId.AutoForge, 0.9, "close button at 1760, Start button");
            return null;
        }

        static Classification FairyPopup(FrameFacts f)
        {
            bool body = f.Has(new Rect(160, 1300, 760, 40), Px.BrightWhite, 0.9);
            bool upgrade = f.Has(new Rect(440, 1100, 200, 60), A.ButtonBlueOrGrey, 0.3);
            if (body && upgrade) return Yes(ScreenId.FairyPopup, 0.9, "close button at 1389, Upgrade button");
            return null;
        }

        static Classification ProgressPass(FrameFacts f)
        {
            bool ribbon = f.Has(new Rect(190, 365, 170, 60), A.PassBlue, 0.8);
            bool tracks = f.Has(new Rect(190, 640, 110, 30), A.PassBlue, 0.8) && f.Has(new Rect(800, 640, 100, 30), A.PassOrange, 0.8);
            if (ribbon && tracks) return Yes(ScreenId.ProgressPass, 0.9, "close button at 1648, blue ribbon");
            return null;
        }

        static Classification FairyChooser(FrameFacts f)
        {
            bool choose = f.Has(new Rect(470, 1335, 140, 50), A.ButtonBlueOrGrey, 0.3);
            bool arrows = f.Has(new Rect(290, 675, 50, 50), Px.BrightBlue, 0.3) || f.Has(new Rect(740, 675, 50, 50), Px.BrightBlue, 0.3);
            if (choose && arrows) return Yes(ScreenId.FairyChooser, 0.9, "close button at 1585, Choose button and arrows");
            return null;
        }

        /// <summary>
        /// The game's white announcement popups with ONE blue Okay button and no close X: "Maintenance! Its time for Maintenance!" (old),
        /// and after the 2026-11-05 maintenance a queue of "Notice" popups ("We will be taking down the servers in a few minutes for some
        /// maintenance", "The following servers have been merged: ..."). They differ in height, so the button is located, not assumed.
        /// With text recognition the panel must say notice / maintenance / servers and the button must read Okay; without it only the
        /// old fixed-position rule applies and nothing can be tapped (the Okay target needs the word).
        /// </summary>
        Classification Maintenance(FrameFacts f)
        {
            if (ocr == null)
                return f.Has(new Rect(440, 1020, 200, 40), Px.BrightBlue, 0.4) ? Yes(ScreenId.Maintenance, 0.9, "announcement popup with an Okay button and no close button") : null;
            Rect button; int panelTop, panelBottom;
            if (!FindNoticeButton(f.Frame, out button, out panelTop, out panelBottom)) return null;
            if (!f.TextHas(button, "okay", 2)) return null;
            Rect body = Rect.FromEdges(200, panelTop + 4, 880, button.Y - 6);
            if (body.Height < 40) return null;
            if (Px.Count(f.Frame, Rect.FromEdges(170, panelTop, 910, panelBottom), Px.PinkGem) > SafeInput.GemPixelLimit) return null;   // never a gem dialog
            string words = (f.Text(body, 2) ?? "").Trim();
            // A white one-button "Notice" that says the account is open elsewhere: the signed-in-elsewhere hold, never an Okay tap.
            if (NoticeWords.SignedInElsewhere(words)) return Yes(ScreenId.LoggedInElsewhere, 0.8, "white notice: signed in on another device");
            // Only maintenance announcements are acknowledged. Anything about the account, updates, the shop or spending is not (Unknown: no tap).
            if (NoticeWords.Denied(words) || !NoticeWords.Maintenance(words)) return null;
            var c = Yes(ScreenId.Maintenance, 0.9, "maintenance announcement with one Okay button at y " + button.CenterY + " and no close button");
            c.Announcement = true; c.Button = button; c.Text = words; c.PanelTop = panelTop;
            return c;
        }

        /// <summary>
        /// The game's info announcements (live 2026-11-11 04:39, "Skin Giveaway!"): a centred white panel with a dark outline over a dimmed backdrop, a title,
        /// a body text and exactly ONE blue button that reads Okay or OK. Everything else makes it something else (null: Unknown, never tapped): a second
        /// button, a close X, a coloured icon, a price or gem mark, or a panel that is not centred. The title and body are read; a text that mentions buying
        /// or spending is left alone too (an Unknown answer that carries the reason, see <see cref="Classification.AnnouncementRefusal"/>). Needs text
        /// recognition: without it nothing is accepted (and the Okay target needs the words anyway).
        /// </summary>
        Classification Announcement(FrameFacts f)
        {
            if (ocr == null) return null;
            Rect button; int panelTop, panelBottom;
            if (!FindNoticeButton(f.Frame, out button, out panelTop, out panelBottom)) return null;
            int left, right;
            if (!AnnouncementPanelShape(f.Frame, button, panelTop, panelBottom, out left, out right)) return null;
            if (!ReadsOkay(f, button)) return null;

            Rect body = Rect.FromEdges(200, panelTop + 4, 880, button.Y - 6);
            if (body.Height < 40) return null;
            string title, words;
            ReadAnnouncementText(f, body, panelTop, out title, out words);
            if (words.Length == 0) return null;   // a panel with no readable words is never tapped

            string refusal = AnnouncementWords.Refusal(title, words);
            if (refusal != null)
            {
                var held = new Classification(ScreenId.Unknown, 0, "an announcement-shaped popup is left alone: " + refusal);
                held.AnnouncementRefusal = refusal; held.Title = title; held.Text = words; held.Button = button; held.PanelTop = panelTop;
                return held;
            }
            var c = Yes(ScreenId.Announcement, 0.9, "announcement popup \"" + title + "\" with one Okay button at y " + button.CenterY + ", no close button, nothing to buy");
            c.Title = title; c.Text = words; c.Button = button; c.PanelTop = panelTop;
            return c;
        }

        /// <summary>
        /// Reads the panel's words once: the whole text (title and body) and the title, the first line of the panel. The title is white with a black
        /// outline, so it is also tried with the white-text preparation when the plain read finds none.
        /// </summary>
        static void ReadAnnouncementText(FrameFacts f, Rect body, int panelTop, out string title, out string words)
        {
            words = (f.Text(body, 2) ?? "").Trim();
            title = "";
            try
            {
                OcrLine[] lines = f.Ocr.Read(f.Frame, body, 2, OcrPreprocess.None);
                OcrLine first = null;
                foreach (OcrLine l in lines) if (l.Rect.Y < panelTop + 115 && (first == null || l.Rect.Y < first.Rect.Y)) first = l;
                if (first != null) title = first.Text.Trim();
                if (title.Length == 0)
                {
                    Rect crop = Rect.FromEdges(200, panelTop + 4, 880, panelTop + 115);
                    string white = (f.Text(crop, 2, OcrPreprocess.WhiteTextOnDark) ?? "").Trim();
                    if (white.Length > 0) { title = white; if (words.IndexOf(white, StringComparison.OrdinalIgnoreCase) < 0) words = (white + " " + words).Trim(); }
                }
            }
            catch (Exception) { }
        }

        /// <summary>
        /// The panel is centred (outline found left and right of the margin columns), its interior holds no coloured mark and no pink gem pixel (a gem,
        /// a price tag, a red X or a second coloured button), no solid blob besides the Okay button (a grey button or X), and its two top corners are
        /// plain white (a close X sits there).
        /// </summary>
        static bool AnnouncementPanelShape(Frame fr, Rect button, int panelTop, int panelBottom, out int left, out int right)
        {
            left = -1; right = -1;
            int y = panelTop + 30;
            int x = 196;
            while (x > 100) { var p = fr.Px(x - 1, y); if (!Px.BrightWhite(p.r, p.g, p.b)) break; x--; }
            left = x;
            x = 884;
            while (x < 980) { var p = fr.Px(x, y); if (!Px.BrightWhite(p.r, p.g, p.b)) break; x++; }
            right = x;
            if (left < 120 || left > 200 || right < 880 || right > 960) return false;
            if (Math.Abs((left + right) / 2 - 540) > 14) return false;
            // the outline beyond the white is dark
            var lo = fr.Px(left - 3, y); var ro = fr.Px(right + 2, y);
            if (!A.Dark(lo.r, lo.g, lo.b) || !A.Dark(ro.r, ro.g, ro.b)) return false;

            // The top and bottom were found on two margin columns, where a mark (a close X in a corner) looks like the panel's edge and would leave itself
            // and the title outside the checked area. At the real edges the white ends across the whole width.
            foreach (int edge in new[] { panelTop - 3, panelBottom + 4 })
                if (Px.Fraction(fr, new Rect(left + 20, edge, right - left - 40, 1), Px.BrightWhite) > 0.05) return false;

            Rect panel = Rect.FromEdges(left + 6, panelTop + 6, right - 6, panelBottom - 4);
            Rect okay = button.Inflate(14);
            // an emoji at the start or end of the title line ("Holiday Giveaway - Round 2!" between a tree and a gift) is part of the title
            Rect titleLine; List<Rect> icons;
            bool titled = TitleLine(fr, left, right, panelTop, out titleLine, out icons);
            // coloured marks and gem pixels anywhere in the panel; the Okay button itself is blue and outlined, so it is skipped
            int coloured = 0, pink = 0;
            for (int yy = panel.Y; yy < panel.Bottom; yy++)
                for (int xx = panel.X; xx < panel.Right; xx++)
                {
                    var p = fr.Px(xx, yy);
                    if (Px.PinkGem(p.r, p.g, p.b)) pink++;
                    if (okay.Contains(xx, yy) || icons.Any(i => i.Contains(xx, yy))) continue;
                    if (A.Saturated(p.r, p.g, p.b)) coloured++;
                }
            if (pink > 0 || coloured > 12) return false;

            // the Okay button is ONE solid block: every row of its face is mostly blue (a second button above or below it, even with a thin gap, leaves
            // rows without blue inside the located area; the dark bottom edge of the button is skipped)
            for (int yy = button.Y + 8; yy < button.Bottom - 24; yy += 2)
                if (Px.Fraction(fr, new Rect(button.X + 6, yy, button.Width - 12, 1), Px.BrightBlue) < 0.3) return false;

            // solid blobs (buttons, X marks): cells that are almost entirely not white; text strokes are too thin to fill one
            const int cell = 20;
            for (int cy = panel.Y; cy + cell <= panel.Bottom; cy += cell)
                for (int cx = panel.X; cx + cell <= panel.Right; cx += cell)
                {
                    var r = new Rect(cx, cy, cell, cell);
                    if (r.Intersects(okay) || icons.Any(i => i.Intersects(r))) continue;
                    if (Px.Fraction(fr, r, (rr, gg, bb) => !Px.BrightWhite(rr, gg, bb)) >= 0.9) return false;
                }

            // the two top corners stay white: nothing like a close X. Only a centred title line may reach into them.
            foreach (Rect corner in new[] { Rect.FromEdges(right - 80, panelTop + 6, right - 8, panelTop + 80), Rect.FromEdges(left + 8, panelTop + 6, left + 80, panelTop + 80) })
            {
                int marks = 0;
                for (int yy = corner.Y; yy < corner.Bottom; yy++)
                    for (int xx = corner.X; xx < corner.Right; xx++)
                    {
                        if (titled && titleLine.Contains(xx, yy)) continue;
                        var p = fr.Px(xx, yy);
                        if (!Px.BrightWhite(p.r, p.g, p.b)) marks++;
                    }
                if (marks > corner.Width * corner.Height * 0.02) return false;
            }
            return true;
        }

        /// <summary>
        /// The panel's first line, when it is laid out like a title: one line with no wide hole in it, centred on the screen and clear of the panel's
        /// sides. A close X in a corner breaks that (a hole before it, or a line that is no longer centred), so it never counts as part of the title.
        /// <paramref name="icons"/> gets the coloured, emoji-sized marks at the two ends of the line (live 2026-12-24, "Holiday Giveaway - Round 2!").
        /// </summary>
        static bool TitleLine(Frame fr, int left, int right, int panelTop, out Rect line, out List<Rect> icons)
        {
            line = new Rect(0, 0, 0, 0); icons = new List<Rect>();
            int x0 = left + 8, x1 = right - 8;
            Func<int, bool> rowInk = y => { for (int x = x0; x < x1; x++) { var p = fr.Px(x, y); if (!Px.BrightWhite(p.r, p.g, p.b)) return true; } return false; };
            int top = panelTop + 6;
            while (top < panelTop + 60 && !rowInk(top)) top++;
            int bottom = top;
            while (bottom < top + 80 && rowInk(bottom)) bottom++;
            if (bottom - top < 20 || bottom - top >= 80) return false;

            // runs of inked columns (left, right), split where at least 4 columns are blank
            var runs = new List<int[]>();
            for (int x = x0; x < x1; x++)
            {
                bool ink = false;
                for (int y = top; y < bottom && !ink; y++) { var p = fr.Px(x, y); ink = !Px.BrightWhite(p.r, p.g, p.b); }
                if (!ink) continue;
                if (runs.Count > 0 && x - runs[runs.Count - 1][1] < 4) runs[runs.Count - 1][1] = x + 1;
                else runs.Add(new[] { x, x + 1 });
            }
            if (runs.Count == 0) return false;
            int first = runs[0][0], last = runs[runs.Count - 1][1];
            if (first - left < 30 || right - last < 30 || Math.Abs((first + last) / 2 - 540) > 14) return false;
            for (int i = 1; i < runs.Count; i++) if (runs[i][0] - runs[i - 1][1] > 40) return false;

            line = Rect.FromEdges(first, top, last, bottom);
            if (runs.Count < 2) return true;
            foreach (int[] run in new[] { runs[0], runs[runs.Count - 1] })
            {
                if (run[1] - run[0] < 20 || run[1] - run[0] > 64) continue;
                var box = Rect.FromEdges(run[0], top, run[1], bottom);
                if (Px.Count(fr, box, A.Saturated) > 12) icons.Add(box);
            }
            return true;
        }

        /// <summary>
        /// A lost dungeon fight (live 2026-11-17 19:13, <c>research\live-w17\w17-dungeon-defeat.png</c>): over the dimmed battle ("Difficulty 18 - 9") a centred
        /// white panel with the red title "Defeat", "Improve your [sword] power and try again!" and ONE blue Okay; under the panel the battle's own grey
        /// "Leaving does not consume keys" and Leave. The red title and the sword icon keep it from being an <see cref="ScreenId.Announcement"/>, so it has its
        /// own narrow test: the same one-button panel (no close X, no second button, no pink gem pixel), the label Okay, the word Defeat, no words about
        /// buying or spending, and the dungeon's "consume keys" line below the panel. Only Okay may be tapped (<c>Catalog.DungeonResult.OkayAt</c>).
        /// <para>
        /// A won fight (live 2026-11-19 19:06, <c>research\live-w19\w19-dungeon-complete.png</c>) shows the same panel with the dungeon's name, "Complete",
        /// the reward (hammer and crown icons with their amounts) and ONE blue Collect. It passes the same checks with the word Complete and the label
        /// Collect (Title "Complete"); only that Collect may be tapped (<c>Catalog.DungeonResult.CollectAt</c>).
        /// </para>
        /// </summary>
        Classification DungeonDefeat(FrameFacts f)
        {
            if (ocr == null) return null;
            Frame fr = f.Frame;
            // one solid blue button, centred
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, n = 0;
            for (int yy = 850; yy < 1500; yy += 2)
                for (int xx = 300; xx < 780; xx += 2)
                {
                    var p = fr.Px(xx, yy);
                    if (!Px.BrightBlue(p.r, p.g, p.b)) continue;
                    n++;
                    if (xx < minX) minX = xx; if (xx > maxX) maxX = xx; if (yy < minY) minY = yy; if (yy > maxY) maxY = yy;
                }
            if (n == 0) return null;
            var button = Rect.FromEdges(minX, minY, maxX + 2, maxY + 2);
            if (button.Width < 240 || button.Width > 340 || button.Height < 100 || button.Height > 175) return null;
            if (Math.Abs(button.CenterX - 540) > 30) return null;
            if (n * 4 < button.Width * button.Height * 0.70) return null;
            for (int yy = button.Y + 8; yy < button.Bottom - 24; yy += 2)
                if (Px.Fraction(fr, new Rect(button.X + 6, yy, button.Width - 12, 1), Px.BrightBlue) < 0.3) return null;
            // the white panel around it: its edges measured on the button's middle row, its top and bottom on a column just left of the button
            int mid = button.CenterY;
            int left = button.X - 6, right = button.Right + 6;
            if (!Px.BrightWhite(fr.Px(left, mid).r, fr.Px(left, mid).g, fr.Px(left, mid).b)) return null;
            while (left > 100) { var p = fr.Px(left - 1, mid); if (!Px.BrightWhite(p.r, p.g, p.b)) break; left--; }
            while (right < 980) { var p = fr.Px(right, mid); if (!Px.BrightWhite(p.r, p.g, p.b)) break; right++; }
            if (left < 120 || button.X - left < 40 || right - button.Right < 40 || Math.Abs((left + right) / 2 - 540) > 14) return null;
            int col = left + 10, panelTop = mid, panelBottom = mid;
            while (panelTop > 300) { var p = fr.Px(col, panelTop - 1); if (!Px.BrightWhite(p.r, p.g, p.b)) break; panelTop--; }
            while (panelBottom < 1750) { var p = fr.Px(col, panelBottom + 1); if (!Px.BrightWhite(p.r, p.g, p.b)) break; panelBottom++; }
            if (button.Y - panelTop < 200) return null;                                         // a title and words above the button
            if (panelBottom - button.Bottom < 20 || panelBottom - button.Bottom > 140) return null; // the button sits near the panel's bottom
            if (panelBottom - button.Bottom >= 40 && Px.Fraction(fr, Rect.FromEdges(left + 10, button.Bottom + 22, right - 10, panelBottom - 8), Px.BrightWhite) < 0.97) return null;
            // nothing beside the button (no second button, no red Cancel)
            if (Px.Fraction(fr, Rect.FromEdges(left + 8, mid - 20, button.X - 8, mid + 20), Px.BrightWhite) < 0.9) return null;
            if (Px.Fraction(fr, Rect.FromEdges(button.Right + 8, mid - 20, right - 8, mid + 20), Px.BrightWhite) < 0.9) return null;
            if (Px.Count(fr, Rect.FromEdges(left, button.Y, right, button.Bottom), Px.StrongRed) > 40) return null;
            bool okay = ReadsOkay(f, button), collect = !okay && ReadsCollect(f, button);
            if (!okay && !collect) return null;
            // plain white top corners (no close X), no pink gem pixel anywhere on the panel
            Rect panel = Rect.FromEdges(left + 6, panelTop + 6, right - 6, panelBottom - 4);
            if (Px.Count(fr, panel, Px.PinkGem) > 0) return null;
            if (Px.Fraction(fr, Rect.FromEdges(right - 80, panelTop + 6, right - 8, panelTop + 70), Px.BrightWhite) < 0.98) return null;
            if (Px.Fraction(fr, Rect.FromEdges(left + 8, panelTop + 6, left + 80, panelTop + 70), Px.BrightWhite) < 0.98) return null;

            Rect body = Rect.FromEdges(left + 10, panelTop + 4, right - 10, button.Y - 6);
            if (body.Height < 40) return null;
            string plain = f.Text(body, 2) ?? "", inverted = f.Text(body, 2, OcrPreprocess.WhiteTextOnDark) ?? "";
            string words = (plain + " " + inverted).Trim();
            string title = okay ? "Defeat" : "Complete";
            if (!Fuzzy.Contains(words, okay ? "defeat" : "complete")) return null;
            // Each reading is checked on its own: joined, the end of one ("24.1k") would sit next to the start of the other ("Hammer Thief") and
            // look like a price (live 2026-11-19). Either reading mentioning buying or spending still refuses.
            if (AnnouncementWords.Refusal(title, plain) != null || AnnouncementWords.Refusal(title, inverted) != null) return null;
            // the battle page under the panel: "Leaving does not consume keys"
            int below = Math.Min(panelBottom + 40, 1800);
            string under = f.Text(Rect.FromEdges(200, below, 880, Math.Min(below + 420, 1900)), 2) ?? "";
            if (!Fuzzy.Contains(under, "consume keys") && !Fuzzy.Contains(under, "not consume")) return null;

            var c = Yes(ScreenId.DungeonResult, 0.9, "dungeon " + title + " popup with one " + (okay ? "Okay" : "Collect") + " button at y " + button.CenterY + ", no close button, nothing to buy");
            c.Title = title; c.Text = words; c.Button = button; c.PanelTop = panelTop;
            return c;
        }

        /// <summary>The button's label is the word Collect (one OCR slip allowed) and nothing else.</summary>
        internal static bool ReadsCollect(FrameFacts f, Rect button)
        {
            if (f.Ocr == null) return false;
            foreach (OcrPreprocess pre in new[] { OcrPreprocess.None, OcrPreprocess.WhiteTextOnDark })
            {
                var sb = new System.Text.StringBuilder();
                foreach (char ch in f.Text(button, 2, pre) ?? "") if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
                string t = sb.ToString();
                if (t.Length < 6 || t.Length > 8) continue;
                if (Fuzzy.Whole(t, "collect") <= 1) return true;
            }
            return false;
        }

        /// <summary>The button's label is the word Okay or OK (a few OCR slips allowed) and nothing else.</summary>
        internal static bool ReadsOkay(FrameFacts f, Rect button)
        {
            if (f.Ocr == null) return false;
            foreach (OcrPreprocess pre in new[] { OcrPreprocess.None, OcrPreprocess.WhiteTextOnDark })
            {
                var sb = new System.Text.StringBuilder();
                foreach (char ch in f.Text(button, 2, pre) ?? "") if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
                string t = sb.ToString();
                if (t.Length == 0 || t.Length > 6) continue;
                if (t == "ok" || t == "0k" || Fuzzy.Whole(t, "okay") <= 1) return true;
            }
            return false;
        }

        /// <summary>
        /// One solid blue button (about 290x140) centred in the lower middle of a white panel: white on both sides, plain white below it
        /// to the panel's bottom edge (no second button), no red. The panel edges are found on a margin column text never reaches.
        /// </summary>
        static bool FindNoticeButton(Frame fr, out Rect button, out int panelTop, out int panelBottom)
        {
            button = new Rect(0, 0, 0, 0); panelTop = -1; panelBottom = -1;
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, n = 0;
            for (int y = 850; y < 1500; y += 2)
                for (int x = 300; x < 780; x += 2)
                {
                    var p = fr.Px(x, y);
                    if (!Px.BrightBlue(p.r, p.g, p.b)) continue;
                    n++;
                    if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y;
                }
            if (n == 0) return false;
            var b = Rect.FromEdges(minX, minY, maxX + 2, maxY + 2);
            if (b.Width < 240 || b.Width > 340 || b.Height < 100 || b.Height > 175) return false;     // one button, not two side by side
            if (Math.Abs(b.CenterX - 540) > 30) return false;
            if (n * 4 < b.Width * b.Height * 0.70) return false;                                          // solid (the white "Okay" inside is fine)
            int mid = b.CenterY;
            if (Px.Fraction(fr, Rect.FromEdges(215, mid - 20, 375, mid + 20), Px.BrightWhite) < 0.9) return false;
            if (Px.Fraction(fr, Rect.FromEdges(705, mid - 20, 865, mid + 20), Px.BrightWhite) < 0.9) return false;
            if (Px.Count(fr, Rect.FromEdges(180, b.Y, 900, b.Bottom), Px.StrongRed) > 40) return false;   // no red Cancel / close beside it
            // Panel edges on the margin columns x 196 and 884 (panels start at x 173..189, text at about 201: text never touches them).
            int top = mid;
            while (top > 300) { var p = fr.Px(196, top - 1); var q = fr.Px(884, top - 1); if (!Px.BrightWhite(p.r, p.g, p.b) || !Px.BrightWhite(q.r, q.g, q.b)) break; top--; }
            int bottom = mid;
            while (bottom < 1750) { var p = fr.Px(196, bottom + 1); var q = fr.Px(884, bottom + 1); if (!Px.BrightWhite(p.r, p.g, p.b) || !Px.BrightWhite(q.r, q.g, q.b)) break; bottom++; }
            if (b.Y - top < 100) return false;                                                            // a panel with words above the button
            if (bottom - b.Bottom < 20 || bottom - b.Bottom > 140) return false;                          // the button sits near the panel's bottom
            // nothing else below it (skip the button's own dark bottom edge, about 14 px)
            if (bottom - b.Bottom >= 40 && Px.Fraction(fr, Rect.FromEdges(215, b.Bottom + 22, 865, bottom - 8), Px.BrightWhite) < 0.97) return false;
            button = b; panelTop = top; panelBottom = bottom;
            return true;
        }

        // ================================================================ blockers known only by their words

        Classification TextBlockers(FrameFacts f)
        {
            if (ocr == null) return null;
            // Only dark frames can be one of these (a dark page or a dark dialog): count near-black pixels on a sparse grid first.
            int total = 0, dark = 0;
            for (int y = 24; y < f.Frame.Height; y += 48)
                for (int x = 24; x < f.Frame.Width; x += 48) { var p = f.Frame.Px(x, y); total++; if (p.r < 40 && p.g < 45 && p.b < 60) dark++; }
            if (dark * 100 < total * 45) return null;
            // The forced update page (live 2026-11-16): its own layout and words decide, before the word blockers below. Nothing on it is tapped.
            if (dark * 100 >= total * 80)
            {
                Classification update = UpdateRequired(f);
                if (update != null) return update;
            }
            string words = f.Text(new Rect(60, 640, 960, 700), 2) + " " + f.Text(new Rect(60, 640, 960, 700), 2, OcrPreprocess.WhiteTextOnDark);
            bool maintenance = Fuzzy.Contains(words, "under maintenance") || Fuzzy.Contains(words, "servers are down") || Fuzzy.Contains(words, "come back later");
            if (Fuzzy.Contains(words, "tap to reconnect") || Fuzzy.Contains(words, "reconnect"))
            {
                // "Servers under maintenance! ... Tap to reconnect": only the reconnect tap leaves it, so it stays ConnectionLost, flagged.
                var lost = Yes(ScreenId.ConnectionLost, 0.8, maintenance ? "dark screen: servers under maintenance, 'tap to reconnect'" : "dark screen that reads 'reconnect'");
                lost.ServerMaintenance = maintenance;
                return lost;
            }
            if (Fuzzy.Contains(words, "logged in on another device") || Fuzzy.Contains(words, "another device") || Fuzzy.Contains(words, "logged in elsewhere"))
                return Yes(ScreenId.LoggedInElsewhere, 0.8, "dark screen that reads 'another device'");
            if (Fuzzy.Contains(words, "under maintenance") || Fuzzy.Contains(words, "servers are down"))
                return Yes(ScreenId.Maintenance, 0.8, "dark screen that reads 'maintenance'");
            return null;
        }

        /// <summary>
        /// The game's forced update page (live 2026-11-16 05:17, research\live-w16\w16-update-required.png), known by its layout AND its words: a near-black full
        /// screen with ONE wide solid blue button centred in the middle that reads "Update", ONE small blue button centred near the bottom that reads "Support",
        /// no other blue, no red and no pink gem pixel anywhere, and a title above the big button that reads "Update required". A no-tap screen
        /// (<see cref="Catalog.NoTapScreen"/>): neither button is ever pressed. Needs text recognition; without it the page stays Unknown, which taps nothing either.
        /// </summary>
        Classification UpdateRequired(FrameFacts f)
        {
            if (ocr == null) return null;
            Rect update, support;
            if (!UpdateRequiredLayout(f.Frame, out update, out support)) return null;
            if (!ReadsWord(f, update, "update") || !ReadsWord(f, support, "support")) return null;
            Rect above = Rect.FromEdges(60, Math.Max(0, update.Y - 260), 1020, update.Y - 8);
            string words = ((f.Text(above, 2) ?? "") + " " + (f.Text(above, 2, OcrPreprocess.WhiteTextOnDark) ?? "")).Trim();
            if (!Fuzzy.Contains(words, "update required")) return null;
            var c = Yes(ScreenId.UpdateRequired, 0.9, "dark page \"Update required!\" with one blue Update button at y " + update.CenterY + " and a Support button: nothing is tapped");
            c.Text = words; c.Button = update;
            return c;
        }

        /// <summary>
        /// The update page's pixels: the screen is near-black; one solid blue button (about 330x100, x 377..702 x 860..958 live) centred between y 600 and 1400 with
        /// near-black on both sides; one small solid blue button (about 155x60, 462..617 x 1764..1825 live) centred below y 1500; no other blue pixel, no red
        /// and no pink gem mark anywhere on the frame.
        /// </summary>
        internal static bool UpdateRequiredLayout(Frame fr, out Rect update, out Rect support)
        {
            update = new Rect(0, 0, 0, 0); support = new Rect(0, 0, 0, 0);
            Rect big, small;
            // live: the Update face is 82% blue in its box, the small Support face 67% (its label fills much of it)
            if (!SolidBlueBox(fr, Rect.FromEdges(120, 600, 960, 1400), 0.70, out big)) return false;
            if (big.Width < 280 || big.Width > 380 || big.Height < 80 || big.Height > 140 || Math.Abs(big.CenterX - 540) > 25) return false;
            if (!SolidBlueBox(fr, Rect.FromEdges(120, 1500, 960, fr.Height), 0.55, out small)) return false;
            if (small.Width < 110 || small.Width > 230 || small.Height < 40 || small.Height > 95 || Math.Abs(small.CenterX - 540) > 25) return false;
            int mid = big.CenterY;
            if (Px.Fraction(fr, Rect.FromEdges(40, mid - 30, big.X - 20, mid + 30), Px.NearBlack) < 0.97) return false;
            if (Px.Fraction(fr, Rect.FromEdges(big.Right + 20, mid - 30, 1040, mid + 30), Px.NearBlack) < 0.97) return false;
            // nothing else coloured: no third blue element anywhere, no red (a close X, a Cancel), no gem mark
            int blueElsewhere = 0, red = 0, pink = 0;
            Rect bigZone = big.Inflate(6), smallZone = small.Inflate(6);
            for (int y = 0; y < fr.Height; y += 2)
                for (int x = 0; x < fr.Width; x += 2)
                {
                    var p = fr.Px(x, y);
                    if (Px.PinkGem(p.r, p.g, p.b)) pink++;
                    if (Px.StrongRed(p.r, p.g, p.b)) red++;
                    if (Px.BrightBlue(p.r, p.g, p.b) && !bigZone.Contains(x, y) && !smallZone.Contains(x, y)) blueElsewhere++;
                }
            if (pink > 0 || red > 10 || blueElsewhere > 10) return false;
            update = big; support = small;
            return true;
        }

        /// <summary>The bounding box of the bright blue pixels in <paramref name="area"/> (sampled every 2 px), when they form one solid block (at least <paramref name="minFill"/> of it blue).</summary>
        static bool SolidBlueBox(Frame fr, Rect area, double minFill, out Rect box)
        {
            box = new Rect(0, 0, 0, 0);
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, n = 0;
            for (int y = area.Y; y < area.Bottom; y += 2)
                for (int x = area.X; x < area.Right; x += 2)
                {
                    var p = fr.Px(x, y);
                    if (!Px.BrightBlue(p.r, p.g, p.b)) continue;
                    n++;
                    if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y;
                }
            if (n == 0) return false;
            box = Rect.FromEdges(minX, minY, maxX + 2, maxY + 2);
            return n * 4 >= box.Width * box.Height * minFill;
        }

        /// <summary>The label inside a button is exactly <paramref name="word"/> (one OCR slip allowed) and nothing else.</summary>
        internal static bool ReadsWord(FrameFacts f, Rect button, string word)
        {
            if (f.Ocr == null) return false;
            foreach (OcrPreprocess pre in new[] { OcrPreprocess.None, OcrPreprocess.WhiteTextOnDark })
            {
                var sb = new System.Text.StringBuilder();
                foreach (char ch in f.Text(button, 2, pre) ?? "") if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
                string t = sb.ToString();
                if (t.Length == 0 || t.Length > word.Length + 2) continue;
                if (Fuzzy.Whole(t, word) <= 1) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Word rules for the white one-button notices. Only maintenance announcements may be acknowledged; whole-word matching keeps short
    /// words from hiding inside longer ones ("gem" in "management").
    /// </summary>
    public static class NoticeWords
    {
        static readonly string[] DeniedWords = { "account", "session", "login", "logged", "signin", "update", "version", "store", "shop", "buy", "purchase",
            "spend", "spent", "cost", "costs", "price", "pay", "payment", "gem", "gems", "diamond", "diamonds", "delete", "reset", "restart", "refresh",
            "offer", "sale", "reconnect", "elsewhere", "device", "download", "install" };

        static List<string> Words(string text)
        {
            var list = new List<string>();
            var sb = new System.Text.StringBuilder();
            foreach (char ch in (text ?? "") + " ")
            {
                if (char.IsLetter(ch)) sb.Append(char.ToLowerInvariant(ch));
                else if (sb.Length > 0) { list.Add(sb.ToString()); sb.Clear(); }
            }
            return list;
        }

        /// <summary>"logged in on another device", "your account is open elsewhere": the signed-in-elsewhere state.</summary>
        public static bool SignedInElsewhere(string text)
        {
            return Fuzzy.Contains(text, "another device") || Fuzzy.Contains(text, "logged in elsewhere") || Fuzzy.Contains(text, "loggedinonanotherdevice")
                || (Words(text).Contains("elsewhere") && (Words(text).Contains("logged") || Words(text).Contains("account")));
        }

        /// <summary>Any word about the account, updates, the shop, spending, gems or reconnecting.</summary>
        public static bool Denied(string text)
        {
            var words = Words(text);
            foreach (string w in DeniedWords) if (words.Contains(w)) return true;
            return Fuzzy.Contains(text, "new version") || Fuzzy.Contains(text, "google play") || Fuzzy.Contains(text, "app store");
        }

        /// <summary>"... maintenance ..." or servers being taken down / merged.</summary>
        public static bool Maintenance(string text)
        {
            var words = Words(text);
            if (words.Any(w => w.Length >= 10 && Fuzzy.Whole(w, "maintenance") <= 1)) return true;
            bool servers = words.Contains("servers") || words.Contains("server");
            return servers && (words.Contains("merged") || words.Contains("down"));
        }
    }

    /// <summary>
    /// Word rules for the game's info announcements. The text is only ever used to REFUSE: anything about buying, spending, prices, gems or a
    /// confirmation, a currency sign, or a number next to a currency word leaves the popup alone.
    /// </summary>
    public static class AnnouncementWords
    {
        static readonly string[] Refused = { "buy", "buying", "bought", "purchase", "purchases", "purchased", "spend", "spending", "spent", "cost", "costs",
            "price", "prices", "priced", "pay", "paying", "paid", "payment", "gem", "gems", "diamond", "diamonds", "confirm", "confirmation", "sure",
            "subscribe", "subscription", "premium", "discount", "sale", "offer", "bundle", "store", "shop", "refund", "money", "cash", "usd" };
        static readonly string[] Currency = { "gem", "gems", "diamond", "diamonds", "crown", "crowns", "coin", "coins", "gold", "hammer", "hammers", "ticket", "tickets",
            "token", "tokens", "dollar", "dollars", "usd", "eur", "euro", "euros", "pound", "pounds", "cash", "credit", "credits", "money", "key", "keys" };

        static List<string> Tokens(string text)
        {
            var list = new List<string>();
            var sb = new System.Text.StringBuilder();
            foreach (char ch in (text ?? "") + " ")
            {
                if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
                else if (sb.Length > 0) { list.Add(sb.ToString()); sb.Clear(); }
            }
            return list;
        }

        static bool IsNumber(string t)
        {
            if (t.Length == 0 || !char.IsDigit(t[0])) return false;
            for (int i = 1; i < t.Length; i++) if (!char.IsDigit(t[i]) && t[i] != 'k' && t[i] != 'm' && t[i] != 'b') return false;
            return true;
        }

        static bool OneSubstitution(string a, string b)
        {
            int diff = 0;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i] && ++diff > 1) return false;
            return true;
        }

        // everyday words of these notices that are one letter away from a refused word ("Round 2!" is not pounds, a prize is not a price)
        static readonly string[] Everyday = { "round", "rounds", "prize", "prizes" };

        static bool IsWord(string token, string[] list)
        {
            if (Array.IndexOf(Everyday, token) >= 0) return false;
            // a letter pair that OCR reads as an m ("gerns") is tried too
            string alt = token.Replace("rn", "m");
            foreach (string w in list)
            {
                if (token == w || alt == w) return true;
                // OCR slips: one wrong letter in a word of five or more letters ("pr1ce"), one wrong, missing or extra letter from seven on ("purchas")
                if (w.Length >= 5 && (token.Length == w.Length && OneSubstitution(token, w) || alt.Length == w.Length && OneSubstitution(alt, w))) return true;
                if (w.Length >= 7 && (Fuzzy.Whole(token, w) <= 1 || Fuzzy.Whole(alt, w) <= 1)) return true;
            }
            return false;
        }

        /// <summary>Why the words are left alone (a short text naming the word), or null when nothing about buying or spending was found.</summary>
        public static string Refusal(string title, string body)
        {
            string all = (title ?? "") + " " + (body ?? "");
            if (all.IndexOfAny(new[] { '$', '€', '£', '¥' }) >= 0) return "it shows a currency sign";
            // "make sure to check back" is no "are you sure?"
            all = System.Text.RegularExpressions.Regex.Replace(all, @"\bmake\s+sure\b", "make certain",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            var tokens = Tokens(all);
            for (int i = 0; i < tokens.Count; i++)
            {
                if (IsWord(tokens[i], Refused)) return "its text mentions \"" + tokens[i] + "\"";
                bool currency = IsWord(tokens[i], Currency);
                if (currency && ((i > 0 && IsNumber(tokens[i - 1])) || (i + 1 < tokens.Count && IsNumber(tokens[i + 1])))) return "its text has a number next to \"" + tokens[i] + "\"";
            }
            // "How to join: Account > Settings > Join Discord" is directions through the game's own menu, not a word about the account
            string news = System.Text.RegularExpressions.Regex.Replace(all, @"\baccount\b\W*(?:\w{1,2}\W+)?settings\b", " settings ",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            if (NoticeWords.Denied(news)) return "its text is about the account, an update or the shop";
            return null;
        }
    }

    /// <summary>Named colour tests used by the anchors.</summary>
    static class A
    {
        /// <summary>The darkened equipment panel behind the forged-item popup (about 23,23,23).</summary>
        public static bool PanelFog(byte r, byte g, byte b) { return Math.Abs(r - 23) <= 5 && Math.Abs(g - 23) <= 5 && Math.Abs(b - 23) <= 5; }
        /// <summary>The light grey band that frames the tab bar (about 175,175,175).</summary>
        public static bool FooterGrey(byte r, byte g, byte b) { return Math.Abs(r - 175) <= 6 && Math.Abs(g - 175) <= 6 && Math.Abs(b - 175) <= 6; }
        /// <summary>The dark blue band behind the egg slots (about 25,33,60).</summary>
        public static bool EggNavy(byte r, byte g, byte b) { return Math.Abs(r - 25) <= 8 && Math.Abs(g - 33) <= 8 && Math.Abs(b - 60) <= 10; }
        /// <summary>The grey of Home's equipment panel (about 231,231,231).</summary>
        public static bool HomePanel(byte r, byte g, byte b) { return Math.Abs(r - 231) <= 5 && Math.Abs(g - 231) <= 5 && Math.Abs(b - 231) <= 5; }
        /// <summary>What lies under the spinning Auto icon: the panel grey, or a light pixel with at most a soft tint (the glow of flying item cards).</summary>
        public static bool SpinnerBase(byte r, byte g, byte b)
        {
            if (HomePanel(r, g, b)) return true;
            int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            return min >= 150 && max - min <= 80;
        }
        /// <summary>The black ink of the spinning Auto icon's arrows.</summary>
        public static bool SpinnerInk(byte r, byte g, byte b) { return r < 45 && g < 45 && b < 45; }
        /// <summary>The chat strip's grey (about 138,138,138).</summary>
        public static bool ChatGrey(byte r, byte g, byte b) { return Math.Abs(r - 138) <= 8 && Math.Abs(g - 138) <= 8 && Math.Abs(b - 138) <= 8; }
        /// <summary>The disabled grey of a big button (about 163,163,163).</summary>
        public static bool ButtonGrey(byte r, byte g, byte b) { return r > 110 && r < 215 && Math.Abs(r - g) < 14 && Math.Abs(g - b) < 14; }
        /// <summary>The winner's green half of the PvP result tile (about 57,171,54).</summary>
        public static bool TileGreen(byte r, byte g, byte b) { return g > 140 && r < 100 && b < 100 && g > r + 60; }
        /// <summary>A red half of the result tile.</summary>
        public static bool TileRed(byte r, byte g, byte b) { return r > 170 && g < 90 && b < 90; }
        /// <summary>The black outline of an item card.</summary>
        public static bool CardOutline(byte r, byte g, byte b) { return r < 30 && g < 30 && b < 30; }
        /// <summary>The anvil's reddish brown.</summary>
        public static bool AnvilBrown(byte r, byte g, byte b) { return r > 60 && r < 200 && g < 45 && b < 40 && r > g + 40; }
        public static bool PassBlue(byte r, byte g, byte b) { return r < 90 && g < 70 && b > 215; }
        public static bool PassOrange(byte r, byte g, byte b) { return r > 220 && g > 120 && g < 190 && b < 40; }
        /// <summary>Strongly coloured pixels (artwork, banners) rather than white, grey or black.</summary>
        public static bool Saturated(byte r, byte g, byte b) { return Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) > 50; }
        public static bool Dark(byte r, byte g, byte b) { return r < 90 && g < 90 && b < 90; }
        /// <summary>The war page's blue half (41,105,157) and red half (170,35,35); also the colours of the War Results header.</summary>
        public static bool WarBlue(byte r, byte g, byte b) { return Math.Abs(r - 41) <= 8 && Math.Abs(g - 105) <= 8 && Math.Abs(b - 157) <= 8; }
        public static bool WarRed(byte r, byte g, byte b) { return Math.Abs(r - 170) <= 8 && Math.Abs(g - 35) <= 8 && Math.Abs(b - 35) <= 8; }
        /// <summary>The grey of a list row in the war popups (214,214,214).</summary>
        public static bool RowGrey(byte r, byte g, byte b) { return Math.Abs(r - 214) <= 6 && Math.Abs(g - 214) <= 6 && Math.Abs(b - 214) <= 6; }
        /// <summary>The grey of the dungeon window's reward bar (154,154,154).</summary>
        public static bool RewardGrey(byte r, byte g, byte b) { return Math.Abs(r - 154) <= 8 && Math.Abs(g - 154) <= 8 && Math.Abs(b - 154) <= 8; }
        /// <summary>The dark navy of the rewards popup's lower panel (14,17,27).</summary>
        public static bool PanelNavy(byte r, byte g, byte b) { return Math.Abs(r - 14) <= 6 && Math.Abs(g - 17) <= 6 && Math.Abs(b - 27) <= 8; }
        public static bool NavyBackground(byte r, byte g, byte b) { return Math.Abs(r - 14) <= 4 && Math.Abs(g - 17) <= 4 && Math.Abs(b - 27) <= 4; }
        public static bool ShopPurple(byte r, byte g, byte b) { return Math.Abs(r - 32) <= 6 && g <= 8 && Math.Abs(b - 25) <= 6; }
        /// <summary>A big button's face: the active blue or the disabled grey.</summary>
        public static bool ButtonBlueOrGrey(byte r, byte g, byte b)
        {
            return Px.BrightBlue(r, g, b) || (r > 110 && r < 215 && Math.Abs(r - g) < 14 && Math.Abs(g - b) < 14);
        }
    }
}
