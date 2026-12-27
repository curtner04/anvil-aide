# Screen catalog (game 2.11.1, BlueStacks portrait, reference frame 1080×1920)

All coordinates are in the 1080×1920 reference frame. Captures live in `research\captures\`
(this PC, 2026-11-04) and `research\old-fm-fixtures\` (older FM fixtures, same mapping).
"FORBIDDEN" regions must be registered in `SafeInput` for that screen. Verified = seen on a live capture.

Frame facts: `wm size` reports `1920x1080` (landscape physical), but `screencap` returns a portrait
1080×1920 frame while the game runs. A landscape frame means the BlueStacks launcher or the Google
Play page, not the game. Android 9 (`input` supports tap/swipe/draganddrop/keyevent/text only).

## Global
| Element | Position | Notes |
|---|---|---|
| Bottom nav: PvP league (skull+sword) | (108,1810) | becomes a red round X when its panel is open |
| Bottom nav: Dungeons (door) | (322,1810) | same |
| Bottom nav: Skills/Pets/Tech | (540,1810) | same; red X region ≈ (470..610,1745..1890) |
| Bottom nav: Clan (banner) | (757,1810) | same: the red X (a red circle, about 6400 red px, with a white cross) while the clan page is open |
| Bottom nav: Shop | (970,1810) | **FORBIDDEN destination** — never navigate to the Shop (only an approved taught routine's `open-shop` step may tap it; see Shop below) |
| Red notification dots | top-right of nav icons, e.g. (175,1785),(607,1785) | pulse; mask in comparisons |
| Popup close (red round X, white ✕) | varies per popup (listed below) | template `close-x` |

## Home (01/02/03/04/05-home*.png) — verified
| Element | Position | Notes |
|---|---|---|
| Player name / power | name (155..380,45..70), power "339m" (200..290,75..105) | white/orange outlined text |
| Crowns balance | (740..830,60..90) | e.g. "396k" |
| Gem balance + "+" | icon (880,75), value (975,75) | **FORBIDDEN**: gem icon/plus (840..1040,40..110) |
| Stage | "Hard 2-1" (540,178) | |
| Offline-reward hammer (with zZ) | (70,990) | opens Offline Reward popup |
| AUTO OFF skill toggle | (660,1008) | **FORBIDDEN** (do not change) |
| Equipped skill buttons | (760,997),(872,997),(983,997) | do not tap |
| Event fairy / timer "53d 13h" | (995,400) | do not tap |
| Equipment grid | rows y=1185,1350; x=210,375,540,705,870; mount tile (787,1350) | the mount tile (635..938, 1281..1416) opens the Mounts popup |
| Own stats "i" | (160,1458) | opens own profile popup |
| Anvil (forge one item, costs 1 hammer) | (540,1530); hammer count text (560,1600) | e.g. "20696" |
| Forge Level button | (748,1545) "Forge Level 19" (button x 662..833, y 1500..1597); timer (748,1615) "22h 16m" (y 1607..1627) | opens Probability Information (free). A finished upgrade shows no timer and a red dot (≈827,1503) on the button (`fm-forge-home-complete13.png`) |
| Auto (forge) | (903,1545) | opens Auto Forge popup |
| Item waiting on the anvil | one card x 468..611, y 1466..1608; a stack's front card further left (x 399..541 with about a dozen); tap (500,1535) | replaces the anvil and its hammer count, see "Home: item waiting on the anvil" below |
| Chat strip | y 1645..1735 | **FORBIDDEN** |

### Home: item waiting on the anvil (live 2026-11-11 08:08, `research\live-w11\anvil-waiting`) — verified, `Classification.ItemWaiting`
A Home variant, not a screen (`ScreenId.Home`, trusted, `Classification.ItemWaiting` = true). The game crashed to the BlueStacks launcher four minutes into a
long Auto Forge run (`w11-anvilwait-0726-game-closed-mid-run.png`, a 1920x1080 launcher frame = `Landscape`); Anvil Aide reopened it, the run did not resume,
and the item the run had kept (a target) was left **waiting on the anvil**: an item card sits where the anvil and its hammer count normally are
(`w11-anvilwait-home-item-waiting.png`, and under the "You Died! Returning to Hard 2-1" overlay `w11-anvilwait-home-item-waiting-you-died.png`):
- a black-outlined square (outline x 468..611, y 1466..1608) filled with the item's rarity colour (blue for Quantum, a saturated colour all along its two sides), the
  item art in the middle, a star under it, a purple glow around it;
- a **red dot** at its top-right (about 600,1477);
- no anvil, no hammer count: `Readers.Hammers` reads nothing, so Auto forge gear used to skip every round until the card was tapped by hand.
The blue Auto button and the Forge Level button are as usual (a running forge shows the spinner instead: the stack of item cards that flies over the anvil
DURING a run, `w11-anvilwait-long-run-0821.png`, `autorun2` `f0168`, is `AutoRunning` and never an item waiting).
`ScreenClassifier.ItemWaitingOnAnvil` needs all of: the card's black outline (both sides, top and bottom), saturated sides, at least 150 strong-red pixels
in the dot's box, and under a fifth of the card in the anvil's brown. A card of the plainest, uncoloured rarity is not recognised (the safe answer). The
sweep over every PNG under `research` flags exactly the two frames above and the stack below.

**A stack of kept items (live 2026-11-19, `research\live-w19\anvil-stack\w19-anvil-stack-home.png`).** The game's Auto Forge with "Continue forging when target
equipment is found" ticked keeps every target it forges and stacks them on the anvil; when the stack is full the game ends the run. The front card is a normal
waiting card (outline, rarity fill, red dot on its top-right corner at about 530,1476) with about a dozen cards stacked behind it to its right (out to x ~680).
The game centres the whole stack, so the front card moves left as the stack grows: x 399..541 here. `ScreenClassifier.WaitingCardLeft` therefore looks for the
front card's left outline anywhere from x 380 to 475 (the first x where every mark above fits; one card is found at 469, this stack at 399). A tap on the
front card opens the first kept item. After that item is decided (Sell), the game shows the stack for a moment and then opens the NEXT item by itself, with
no tap (live 2026-11-19 14:19, `w19-stack-next-popup-1.png` / `-2.png`). The card's tap point (500,1535) lies inside that popup's Sell button, so the stack is
tapped only after it has stayed popup-free for `AutoForgeRun.StackSettleLooks` looks, and a popup the game opened is decided where it is (0.4.5).
A larger stack moves the front card further left: about 18 kept items put it at x 370..512 (live 2026-11-26, `research\live-w27\w27-anvil-stack-18-home.png`),
which 0.5.5 did not look for, so the hammer count stayed hidden for 16 hours. Since 0.5.6 the front card is looked for from x 330 to 475.
**`Home.WaitingItem` (500,1535)** (no guard, it spends nothing; verified by the same card test plus the tap landing on the front card, 20 px or more inside its
left outline and left of its dot, `ScreenClassifier.WaitingCardTapProblem`) is the tap; **`Home.WaitingStack` (440,1535)**, verified the same way for its own
point, replaces it only when the x 500 tap is refused and the x 440 one is not (`Catalog.Home.WaitingCardFor`, a front card left of about x 388). It opens the usual forged-item popup
(`w11-anvilwait-popup-after-card-tap.png`: Equipped [Interstellar] Adamantium Lv.85, 5.48m Health, +35.7% Attack Speed, +14.3% Ranged Damage; NEW [Quantum]
Orbiter Suit Lv.29, 50.2m Health, +3.54% Health Regen, +3.74% Health), which the existing logic decides. `Home.Anvil` is refused while the card is there.
The game does not forge while its stack of kept items is full: Start in the Auto Forge popup then leaves it on Home with the stack showing
(`research\live-w27\w27-start-refused-stack.png`, 2026-11-27 18:02: front card at x 365, "You Died!" over the battle, 75.2k crowns). 0.5.7 sorts the stack and taps Start again.

## Fairy popup (94-fairy-screen.png) — verified; opened from the home fairy (995,395)
Panel (143..937,478..1392). Fairy name "Tira" (358,550), level "Lv. 9" (241,645), effect text
"Gain +9.5% (+0.5%) Damage for every +10% Health you have equipped." (333..815,585..690),
"Current Fairy Bonus: +47.5% Damage" (333..655,730..800). Crown balance (300,1123); **Upgrade**
button (540,1128) costing crowns "465k" (red = unaffordable). **Never press Upgrade** (the owner, Nov 5).
Blue icon (312,1183) toggles the Upgrade price currency between crowns (465k) and green skill
tickets (4k) — harmless (99b). Blue icon (895,518) opens **"Change your Fairy!"** (97/98a/98b):
"You may change your fairy as many times as you like! All upgrades will transfer over", expiry
"53d 12h", left/right arrows (315,700)/(765,700), page dots (540,1217), "Choose <name>" button
(540,1360; grey for the equipped one), close X (540,1592). Season fairies seen 2026-11-05 at Lv. 9:
**Mira** "Reduce incoming Damage from Critical Hits by 8.5% for every -4% Skill Cooldown you have
equipped. Your total Incoming Critical Damage Reduction is capped at 70%." · **Tira** "Gain +9.5%
Damage for every +10% Health you have equipped." (equipped) · **Lora** "Every 5th attack deals
+110% more Damage." Switching is free; AA may recommend a fairy but must not change it unless the owner
enables that. "Fairy expires in: 53d 12h" (540,1275). Close X (540,1397).
The fairy bonus is already included in the profile card (the owner's "+47.5% Damage" stat is this bonus:
floor(57.3% Health / 10) × 9.5%).

## Progress Pass popup (95-scroll-icon-screen.png) — verified; opened from (990,565)
Free (left) and Premium (right, purchase — **FORBIDDEN**) reward tracks by stage milestone
("Hard 1-1", "Hard 1-10", "Hard 2-1", "Hard 2-15"…); green ✓ = claimed. Close X (540,1657).
Claimable free rewards not yet seen.

## Offline Reward popup (00-launch.png, 01-home.png) — verified
Title "Offline Reward" (540,503); "Collection time: 21m 18s" (540,562); rates "1.12/s" (441,750),
"1.09/m" (646,750); totals (540,1075). **Collect** button (540,1245): blue when collectable, grey
after collecting (popup stays open). Red badge on Collect (693,1178). Close X (540,1487).
Appears by itself after the game starts; also opened from the home hammer icon.
At its cap the time line reads "Collection time: 11h 40m (max)" (live 2026-11-18): the "(max)" mark means full, so
"only when full" collects it at once. OCR may give "(max" or "(rnax)", and "11h" as "Ilh"; the read area is 150..930 wide.

## Own profile popup (10/11/12-self-stats*.png) — verified
Name "Corvo58" (370,341); power (395,377); right column: "Lv. 19 Forge" (780,370),
"14.2m Total Damage" (765,395), "83.5m Total Health" (772,421). Battle preview (190..890,485..730).
Equipment rows y=835 / 970 (x=275,408,540,672,803; mount tile 737,970).
Skills/pets/mount row y≈1105: skills (260,342,425), pets (505,588,670), mount/fairy (825,1105).
Stat lines list (255..900, 1180..1415), ~36 px pitch, 7 lines visible; scroll by dragging INSIDE it
(e.g. 540,1400 → 540,1190 over 1200 ms). Close X (540,1640).
OCR (Windows) reads header and stat lines cleanly (see research spike).

## Opponent profile popup (52-opp-profile-top.png) — verified
Same layout as own profile: name (440,341), clan tag "[ZRNB]" (395,380), power (395,420), right
column Lv/Total Damage/Total Health at the same places. Opponent had no skills or mount: pets at
(505,588,670)/y 1110. Stat list region and scroll identical. Close X (540,1640).

## PvP league (50-skull-menu.png) — verified
"Gold League", "Season ends in: 3d 19h" (565,316). List rows (rank, avatar, name, power, stars,
server) at y≈448+144k; own row pinned at (540,1483). **Challenge** (540,1630) opens Choose an Opponent.
Back arrow (65,1665).

**Season ended** (live 2026-11-15/16, `research\live-w16\w16-pvp-*.png`; `Classification.SeasonEnded`). From the reset that starts Monday (19:00 EST on
Sunday) until the next one, the same page says "New Season in: 13h 1m" where "Season ends in" stands, a gift icon sits beside it (not opened yet), and
the grey (175) band under the pinned own row holds black **"Season has ended!"** (about 330..750 x 1605..1650) in place of the blue Challenge button.
Classifier: the dark league page + a bare grey band (no blue at all) with black text in its middle. The PvP task reads the league and when the new
season starts, goes home and waits until then (plus 5 minutes). Targets: the nav X. Challenge is refused on this page.

## Choose an Opponent (51-choose-opponent.png) — verified
Tickets "4/5" (557,516). Five rows centred y = 712, 900, 1090, 1278, 1467. Per row: avatar (240,y)
— tap to open the opponent profile (free); name (300..640, y-30), power (y+15, coloured);
stars "+5..+1" (765,y-50); **Challenge** button (768,y+20) — spends 1 ticket and starts the fight.
Close X (540,1660). Tickets replenish at 19:00 local = 00:00 UTC.

## PvP battle + result (54..57-battle*.png) — verified
Battle: names/powers (left/right, y≈1090..1140), timer bar "55s" (540,1422), sync icon (540,1545),
**Leave** (540,1705) — never needed. 60 s limit. Result popup: "Result" (540,723), winner tile with
"Win" (420,920), stars "+5" (540,1100), close X (540,1262). Fight lasted < 15 s.

## Skills/Pets/Tech panel
Tabs at y=1668: Skills (218), Pets (540), Tech Tree (860). Selected tab is bright blue. Close = nav X (540,1810).

### Skills (20-spt-menu.png) — verified
Ticket balance "16.3k" (160,70). Header "Skills 18/18", "+1.55m Base Damage +12.4m Base Health".
**Upgrade All** (408,1282) (red dot when available), Quick Equip (670,1282), **Summon x5 / 182**
(540,1487) paid with green skill tickets, multiplier toggle "x5" (325,1537), level info (790,1490).

### Pets (21-pets.png) — verified
Eggshell balance "674" (160,70); gem balance (980,70) **FORBIDDEN**. Pet grid (150..930,160..900).
Equipped bar (y≈968). **Summon x1 / 100** (540,1130) paid with eggshells. Egg slots: left
(412,1440) with label (412,1532), right (593,1440) with label (593,1532). Labels: timer "39m 9s",
"Ready!" (green), "Empty" (white). **Slot +1 / 200 gems (700..850,1385..1510) FORBIDDEN.**
Three slots (live 2026-12-07, research\live-w49\eggs3\p01-three-empty.png): slots at x 322, 503, 684 (labels y 1522..1546),
181 px apart and centred on 502.5 like the two-slot row; **Slot +1 / 400 gems (grey 810..918,1402..1494) FORBIDDEN**; the old
Slot +1 place now holds the third slot. The layout is told by the lamps over the slots: their dark shades cross y 1300 at
x 297..346, 478..527, 660..708 (two slots: 388..436, 569..617).
Egg cycle — verified live 2026-11-05 00:27 (captures 23..29f):
1. Slot label shows a timer ("53s"), then green "Ready!" (24-pets-both-ready.png).
2. Tap the slot → **ready-egg popup** (25-egg-ready-popup.png, panel 140..940,795..1405): title
   "[Epic] Egg" (440,857), "2h 21m to hatch for a random Epic pet!", "Hatching in progress..." with a
   full blue bar labelled "Complete" (540,1090) — a progress bar, NOT a button — and the blue
   **Hatch** button (540,1235). Info i (880,857), close X (540,1410).
3. Tap Hatch → **pet reveal** (26-reveal-*.png, 29c): near-black screen (≈RGB 14,17,27), one pet
   tile ~80 px at (540,960) with a star; already stable 0.8 s after the tap (identical frames).
   One tap at (540,960) dismisses it → Pets page, slot label "Empty" (27/29d).
4. Tap the empty slot → **empty-slot popup** (28/29e): next egg from inventory ("[Epic] Egg",
   "2h 21m to hatch…") with the same **Hatch** button (540,1235) and no progress bar. Tap Hatch →
   slot label becomes the timer "2h 21m" (29f). Distinguish 2 vs 4 by the "Hatching in progress"
   text / bar at y≈1035..1120.
No eggs left in inventory (live 2026-11-27 and 2026-11-30, `diagnostics\20261130-161103-783-eggs-*.png`): tapping the empty
slot opens **nothing**. The Pets tab stays as it was, and the Pets list shows no egg at its top. The Egg task confirms this with
the list (no egg cell from top to end) and records "No eggs"; the other slot's Ready! egg is still hatched.

### Pets grid and pet info popup (live 2026-11-19, `research\live-w19`) — verified, `ScreenId.Pets` / `ScreenId.PetInfo`
- **Grid**: five columns at x 157, 322, 486, 651, 816, with 106 px tiles on a 165 px row pitch. The viewport is y 165..897 on a white page.
  Every owned pet is a tile, including the equipped ones (dimmed, "Equipped" label) and locked ones (dimmed, "Locked" label). Unhatched **eggs**
  sit in the grid too: they are not tiles. Since 0.6.1 an egg may be tapped (`Catalog.Pets.Egg`, verified on `Readers.EggCells`) to open its
  egg popup; see "Eggs in the Pets list" below. A tile is a 98..112 px run down the column's probe line that is at least 95 px wide
  across its top band, middle or bottom band row (`Readers.PetTiles`; a pet's art can be white in the middle, p09).
- **Scrolling**: drag the white margin left of the grid (`Catalog.Pets.Grid`). (80,860)->(80,530) in 900 ms flings the grid 460..506 px;
  0.5.3's (100,860)->(100,660) in 1200 ms moves it 261..271 px (research\live-w25\pets). The move is measured by registration, never assumed:
  `Readers.PetGridShifts` gives every row alias that lines up (rows of identical eggs can leave it unsure), and no move (`PetGridStill`) is the end
  of the list. Pets come first, then rows of eggs (green, blue, brown) with a row of locked pets between the green and blue eggs (2026-11-25).
  With Legendary eggs owned (2026-11-28, research\live-w28\eggs) the list is grouped by rarity, rarest first, each rarity's eggs after its
  pets: Legendary eggs on the first page, the one Common egg last.
- **Power toast**: after an Equip or Remove, a "power" toast covers part of the grid for a moment (r04). `Readers.PetGridCovered` holds every
  tile tap until it is gone.
- **Pet info popup** (tap a tile; p03/p04, pg*.png): close X at y 1404, white panel from y 780. "[Epic] Tiger" in the rarity colour (Common .. Ultimate, and the Ascension 3+ Heroic, Infinite and Eternal, not yet captured live), "1.3m Damage",
  "3.42m Health", two substats ("+14.3% Melee Damage"; Skill Cooldown shown negative). Bottom row: **Upgrade** (blue, x 220..517, y 1130..1270)
  **FORBIDDEN** (spends upgrade material), and **Equip** (blue) or **Remove** (red) at x 562..859, y 1130..1270. Equip and Remove need the `pets`
  guard and are verified by colour and word.
- **Padlock** (pet and mount popups, top right, x 884..930, y 798..836): unlocked is a white open padlock on a blue square (mi02..mi15, p04);
  locked is a black closed padlock on the white panel (mi01, mi16, p03, p11). `Readers.PopupLocked` reads it. `PetInfo.Lock` / `MountInfo.Lock`
  press it only while it shows unlocked (guards `pet-lock` / `mount-lock`, Auto lock), so a press can only lock.

### Eggs in the Pets list (live 2026-11-28, `research\live-w28\eggs`) — verified, `ScreenId.Pets` / `ScreenId.PetReady`
- **Egg cell**: a white cell in a grid column, 128..140 px down the column's centre line with its label, never wider than 100 px of ink in any row
  (a pet tile fills its 106 px), its top-left corner white. Cells cut by the top or the bottom of the viewport are not counted (`Readers.EggCells`).
- **Order**: rarest first. The first egg of the list is the rarest (Legendary on the first page, e01), the last one the lowest (the Common egg at
  the end, s14). Scrolling as for the pet scan, with the 900 ms fling (100,860)->(100,530) both ways; no move is the top or the end.
- **Egg popup from the list** (tap the cell, `Catalog.Pets.Egg`): the same popup the slots open (`ScreenId.PetReady`, close X at y 1404): "[Legendary]
  Egg", "4h 12m to hatch ..." (e03). With a free slot its blue **Hatch** starts that egg; with both slots busy the words "slots full" stand where the
  button would be (345..905, 1095..1165) and there is nothing to press (`EggInfo.SlotsFull`, read as Kind Unknown). Never tap anything else in it.
- **Egg colours** (0.6.5, every egg of e01..s20; `Readers.EggRarity`, strongly coloured pixels of the cell's top 95 px): Legendary orange and red
  with about 22% yellow (hue 45..80); Epic all green (100..160, dark scales); Rare 95% light blue (170..220) with brown spots; Common brown (0..40),
  no yellow. The rarities above Legendary have not been seen yet and read as unknown.
- Not yet seen live: which free slot a list egg goes into (the Egg task watches which empty slot starts hatching).

### Mounts popup and mount info popup (live 2026-11-25, `research\live-w25`, read only) — verified, `ScreenId.Mounts` / `ScreenId.MountInfo`
- **Way in**: Home's mount tile (x 635..938, y 1281..1416, `Catalog.Home.Mount`) opens the Mounts popup over the dimmed Home page (Dim1).
- **Mounts popup**: red X at y 1552. White panel with the dark "Mounts" title (430..650, 405..455), the mount-key balance and its **plus**
  (430..650, 465..535) **FORBIDDEN**, the grid, and the Summon row (132..947, 1255..1455): the **x1 toggle**, the blue **Summon x1** (spends mount keys)
  and the summon level's **"i"** are all **FORBIDDEN**, except the middle of Summon x1 for the war clutch (0.6.8, see below). Recognised by the white margins left and right of the grid, the title and the Summon button's top band, blue or grey (163,163,163, too few keys: live 2026-11-25, `research\live-w25\g04-mounts-grey-summon.png`).
- **Grid**: five columns at x 184, 336, 487, 639, 791, with 105 px tiles on a 152 px pitch both ways; viewport y 533..1251. Every owned mount is a
  tile (grey Common, blue Rare; "Equipped" / "Locked" labels). The panel is pure white (255) and a Common tile is filled with a pale grey (236), so
  `Readers.MountTiles` counts only > 245 as white. Only whole tiles are tapped.
- **Scrolling**: drag the white margin left of the grid (`Catalog.Mounts.Grid`, x 158). From 0.5.1 a page is (158,1150)->(158,950) in 1200 ms: the
  0.5.0 drag, (158,1150)->(158,820) in 900 ms, flung the grid on by 327..498 px, close to the 613 px that can still be measured. The move is measured
  by registration (`Readers.MountGridShifts`, best shift first with its row aliases, 152 px apart) and no move (`MountGridStill`) is the end of the
  list. Rows of look-alike tiles leave several shifts lining up; the task then opens one tile whose mount differs between them. The live list
  (121 mounts) took eight 0.5.0 drags, 3073 px; a ninth did not move.
- **Mount info popup** (tap a tile; mi01..mi16): drawn exactly like a pet's popup (close X at y 1404, panel from y 780, Upgrade **FORBIDDEN**, Equip blue
  or Remove red at x 562..859, y 1130..1270), but over the Mounts popup, so the backdrop is dimmed twice (Dim2). Equip and Remove need the `mounts` guard.
  The equipped mount's "Lv. N" is hidden under its "Equipped" label; the level is not read. OCR can read the cyan "[Rare] Crab" as "Grab": a one-letter
  slip in a known mount name (Lily Pad, Brown Horse, Dino, Crab, Turtle) is corrected (`Readers.KnownMountName`).

### Mount summons, merge pickers and the Skills tab (live 2026-12-02, `research\live-w49\clutch`) — verified for the war clutch (0.6.8)
- **Home's mount slot** (`Catalog.Home.Mount`, `ScreenClassifier.MountSlotProblem`): the tile's left and top edges are lines darker than both sides.
  The stage's purple glow tints the lower outline to about (31,23,76) (42, 43: refused every hour by the old fixed-black test). With no mount equipped
  the slot is a dashed grey (87,87,87) outline with a grey horseshoe (01); a tap on it opens the Mounts popup too.
- **Summon row** (02): key balance pill (~500..628, 476..520, white digits, `Readers.MountKeysBox`); **Summon x1** (x 388..692, y 1270..1420) reads
  "Summon x1" over the key price (47, white on blue; `MountSummonCostBox` 528..638, 1342..1390); toggle (258..334, 1380..1418) cycles x1 -> x15 (705)
  -> x50 (2.35k) -> x1 (12..14). Too few keys: the button turns grey and the price red (11). `Readers.MountSummon` reads all of it.
  `Catalog.Mounts.Summon` (guard `mount-summon`, war clutch only) presses the middle of the button, only at x1, blue, with the price and keys read and
  no pink gem near; the toggle, the "i", the button's edges and the key balance stay **FORBIDDEN**.
- **Summon result** (03..10): after a black frame, the egg reveal's very screen (`ScreenId.PetReveal`, dark 16,18,28) with one or two mount tiles in the
  middle; no text, no button. A x1 summon gave 1, 2 and 2 mounts; the summon progress counts mounts (16/20 -> 17 -> 19 -> 21 = level 24). One tap
  anywhere returns to the Mounts popup at once (05); `Catalog.PetReveal.DismissTop` taps the empty top (540,300). Keys 146 -> 99 -> 52 -> 5.
- **Merge picker** (mount popup -> Upgrade, 16..24; pet popup -> Upgrade, 30..34): header card with the item, xp bar ("0/310 xp"), "Select mounts to
  merge with" and a header **Upgrade** (~802,580) that is grey until something is picked. Quick-select buttons (~712): mounts a grey (Common) and a
  blue (Rare) horseshoe, pets four paws, one per rarity; one tap picks every item of that rarity ("134 Selected"), a second clears it. A tile tap
  picks one (green check, "1 Selected", Upgrade blue); again unpicks. Equipped and Locked items are faded; pets' eggs are in the grid too. Red X at
  y 1710. The **pet** picker is `ScreenId.PetMerge` (below); the **mount** picker is `ScreenId.MountMerge` since 0.6.9 (below).
- **Skills tab** (37): tickets 12.8k (top left, FORBIDDEN with its plus), **Upgrade All** (~404,1282), Quick Equip (~672,1282), **Summon x5 / 182 tickets**
  (~540,1485), x5 toggle (~325,1535), "Lv. 15" 75/80.

### Upgrade All and the mount merge picker (live 2026-12-02, `research\live-w49\clutch3`) — verified for the war clutch (0.6.9)
- **Skills tab cards** (02): "Skills 8/18"; five columns of skill cards (bars centred at x 206, 370, 534, 698, 862), rows 186 px apart from the first
  bars at y ~342..368. Under each card its **copies bar** ("4/7"): white or dark while filling, **full green** (about 30,230,30) with a green up arrow
  on the card when the skill has the copies for its next level ("4/4", "3/3"). `Readers.SkillsReady` counts the green bars.
- **Upgrade All** (x ~296..516, y ~1240..1325, blue, white "Upgrade All"; no red dot that time although two skills were ready): one press (03) levels
  every ready skill **at once, with no confirmation and no result screen**: a grey "+12.3k" power toast over the cards for about two seconds
  (03-01..06), the bars back to "0/4" and "0/3", Lv.11 -> 12 and Lv.7 -> 8, base stats +97.2k -> +97.4k damage. Tickets **13.8k before and after**:
  it spends the copies, not tickets. `Catalog.Skills.UpgradeAll` (guard `skill-upgrade`, war clutch only) needs the button blue and read, no pink
  gem on its row and at least one full bar.
- **War tab, day 3** (05, 06): "Day 3 Actions": the forge tiers (+1..+3), **Summon Skill +125**, **Upgrade Skill +125**, the egg hatches (+400 ..
  +25,600). Score 215,286 vs 386,188.
- **Mount merge picker** (`ScreenId.MountMerge`, the first capture's 16..24): the pet picker's black backdrop, white panel, margin, grey header
  (183) and header Upgrade (grey 163 / blue 0,93,255 at the same place), with two **horseshoes** (grey 186 at x 496, 220 while its quick-select is on;
  blue 28,175,255 at x 582) and nothing at x 410 / 668. Anvil Aide merges by these buttons, one quality at a time, under the `mount-merge` guard; the
  grid tiles are **FORBIDDEN**. With three qualities (live 2026-12-23, research\live-w52\mount-merge) the buttons are 86 px apart: grey 453, blue 539,
  green (Epic) 625. A quick-select leaves Locked mounts out, and selections add up. The task still checks the count and the Locked tiles itself. Tiles 104 px on a 144 px pitch (columns x 252, 396, 540, 684, 828), rows 180 px
  apart; the visible grid ends at y ~1628, where a lower row shows only its top (`Layout.MountMergeGrid`). Order (before any Common was locked): Rare, Locked Rare,
  Common; Common tiles are the pets' Common grey (224). The mount merge itself: see the 0.6.9 changelog entry.

### Skill summon and pet merge (live 2026-12-02, `research\live-w49\clutch2`) — verified for the war clutch (0.6.8)
- **Summon x5** (01): blue x 393..688, y 1420..1543, "Summon x5" (y 1435..1480) over the ticket icon and **182** (x 530..610, y 1488..1528), red dot at
  its top right; the **x5** pill x 278..372, y 1510..1552; tickets "12.8k" in the pill at x 85..210, y 50..92. `Readers.SkillSummon` reads it;
  `Catalog.Skills.Summon` (guard `skill-summon`) presses the middle, only at x5, blue, read, no gem. `Layout.SkillsSummonRow` (the toggle, the "i", the
  level, the button's edges) is **FORBIDDEN**.
- **Skill summon result** (02): the same dark reveal screen with five skill circles in a row; one tap at its top (540,300) returns to the Skills tab at
  once (03): tickets 12.6k, summon level Lv.16 0/100 (75/80 + 5 skills).
- **Equipped pet's popup** (05): Upgrade (blue, x 220..517) and red **Remove**. `Catalog.PetInfo.Upgrade` (guard `pet-merge`) presses Upgrade's middle
  only on such a popup (Remove shown); it opens the picker and spends nothing.
- **Pet merge picker** (`ScreenId.PetMerge`; 06..09, 15..17): white panel x 140..940, y 213..1706 on black; grey (183) header card; xp bar; "Select pets
  to merge with" / "1 Selected"; header **Upgrade** x 718..887, y 539..614, grey (163) or blue (0,93,255). Paws: grey (186) x 410, blue x 496, green
  x 582, yellow x 668 at y ~712 (**FORBIDDEN**: each picks a whole rarity). Grid order: Legendary, Epic (green), ..., **Common (grey 224,224,224)**, then
  the Common **eggs**. Columns x 243, 392, 540, 689, 837; tiles ~106 px. A drag in the left margin (x ~164) scrolls it (16, 17; flings far; the end
  when a drag changes nothing, 17-7 -> 17-8). Picking one Common: "100/151500 xp", "1 Selected", Upgrade blue (08). The header Upgrade **merges at once:
  no confirmation, no result screen** (09: the pet leaves the grid, Upgrade grey again). Red X (540,1710) back to the popup.
- **War tab, day 2** (40): "Summon Mount +600" and "Merge Mount +600" among the Day 2 Actions.

### Tech Tree root (30-tech-root.png) — verified
Potion balance "823" (170,70), green vial "45" (175,160), gems (980,70) **FORBIDDEN**.
Cards: Forge (335,405) text "50.9% (1d 17h)" at (335,512); Power (745,405) "28.4%" (745,512);
Skills, Pets & Tech (335,760) "33.9%" (335,866). A 4th card ("Sigma") can appear at (745,760).
The active research's remaining time appears in green brackets on its tree card → no deep
navigation is needed to know whether research is running. Back (70,1525).

### Tech tree page (31/32-tech-power*.png, research\scroll\*.png) — verified
Title "Power" (540,68) + "28.4%" (540,126); info i (1012,247); back (70,1525).
Scroll viewport y 190..1585. Nodes: circles ~120 px with dark outline; brown fill = tier I style,
white fill + star = higher tier style. Level label 80 px below centre: "0/5".."5/5", "Max".
Power tree columns x = 375 / 540 / 705, row pitch ≈ 206 px. Other trees use other columns
(Forge ≈ 340/540/740) — detect, don't assume.
Windows OCR misreads labels ("0/5" → "015") → read labels with glyph templates instead.
Forge tree (`w3-forge-tree-*.png`): columns x = 375 / 540 / 705 like Power. A researching node shows a dark
pill with a green timer ("1d 15h", ≈295..455 × 1247..1273) under its level label. Locked nodes have a
white/grey ring ("zzz" icons belong to the offline-earnings techs, not to the locked state). The tree reopens at the last viewed position (here: the bottom,
whose last row sits at y≈1390).
Scrolling: drag along the empty corridor x≈930. Measured on this PC: a 400 px drag over 2000 ms
moves content 473–496 px; over 600 ms 685–712 px (inertia). Never assume a swipe distance; measure
it by frame registration (see DESIGN.md §Tree navigation).

### Tech node panel (33-tech-node-panel-locked.png; old fixtures tech-belt-level.png, tech-research-timer.png) — verified
White panel (130..950,640..1280). Icon (218,725), level "0/5" (218,802), title "Belt Level Up III"
(440,697), effect "Belt Max Level +0 (+2)" (485,747). Status line (540,1017) e.g. red
"Another technology is already being researched!". Research button (540,1110): clock + duration
"17h 55m", potion + cost "746"; blue = startable, grey = blocked. Close X (540,1285). Plain OCR can read nothing on a short white
time over the blue ("7h 1m", live-w25 rp01); the verifier also reads it as white text on dark (0.5.2). A short cost alone ("1k",
`research\live-w27\w27-research-cost-1k.png`) reads empty in every attempt, and a wider box reads the potion as a 6 ("61k"); since 0.5.9
`Readers.CostAfterTime` reads the whole button (white ink 2x/3x/4x, white on dark 3x/2x: "20h 32m 1k") and keeps the last word only when the
words before it give exactly the time already read, with two agreeing readings.
While THIS node researches (`w3-tech-panel-researching.png`, verified 2026-11-05): title "Forge Timer IV"
(430,697), level "4/5" (218,802), "Research in progress...." (540,882), blue/dark progress bar with
"1d 15h" (195..885, 925..982), **Skip ◇325 FORBIDDEN** (grey when gems are short; 228..522 × 1040..1182)
and red **Cancel FORBIDDEN** (557..852 × 1040..1182; outer edges measured on the pixels: Skip x 226..523, Cancel x 556..853, y 1038..1184,
a 32 px gap at x 524..555), close X (540,1285). `Catalog` forbids both buttons as full rectangles while the red Cancel is on screen
(`Zone.When`); the idle Research button (x 392..688) shares that space, so those zones must not apply to it.

**A finished research, live 2026-11-11 09:21** (`research\live-w11\research-complete\w11-research-complete-panel.png`, "Forge Timer V" 1/5): the panel keeps
"Research in progress...." (540,882), but the bar (195..885 × 925..982) is **full blue and reads "Complete"** (no time), and there is **ONE centred blue
button reading "Complete"** (about 393..687 × 1040..1182, centre 540,1110): no gem icon, no time, no Skip/Cancel pair (plain white panel left and right of
it), close X (540,1285). `Catalog.TechPanel.Claim` accepts exactly that: one blue button (most of its box blue), white panel beside it, the bar full blue
at both ends, no pink gem pixels on the button or in the bar, no time on the button or in the bar, no Skip/Cancel word, the button reading Complete (or
the older guesses Claim / Collect) and the bar reading Complete. SafeInput's gem check still applies. Anything else (the researching panel, a Research
button, an edited copy) is refused and stays an Attention. After the tap the panel stays open and shows the next level
(`w11-research-after-complete-next-level-grey.png`: "2/5", the new effect, the next level's grey Research button; the tree header 51.3% to 51.7%); that
is the proof the claim worked (the level went up, or a Research button replaced Complete; if the panel closed instead, the node must have lost its
Complete badge). In the tree (`w11-research-tree-node-complete.png`) a finished node has a red dot at its top right and a green "Complete" label on a
grey pill under its level; both are read by `NodeDetector` (`Badge`, `PillKind.Complete`) and lead the Research task to this claim.
Tapping a root card that says "(Complete)" opens the tree already scrolled to that finished node (the owner, 2026-11-17), not at the top.

## Dungeons (40-dungeons.png, 41-dungeon-modal-hammer.png, live-w14\dungeons) — verified
Header text "Dungeon keys are replenished every day at 19:00…". Cards with key counts and **Open**:
Hammer Thief (828,418) keys (850,350); Ghost Town (828,680) keys (850,610); Invasion (828,940)
keys (850,872); Zombie Rush (828,1200) keys (850,1133). Back (65,1665).
Modal: title (540,530), difficulty "18-9" (540,872) with left arrow (340,850) / right arrow (≈740,850)
when available, "Reward: 267 hammers, 24.1k crowns" (540,976), keys "0/2" (570,1090),
**Sweep Last** (365,1232), **Enter** (715,1232) (grey when no keys), close X (540,1437).
The picture above the white panel is the dungeon's own: Hammer Thief a bright day, **Ghost Town a dark night**
(`research\live-w14\dungeons\w14-dungeon-ghost-town-window.png`, live 2026-11-14: 17-8, "Reward: 571" beside a green
ticket, keys 2/2, both buttons blue). The classifier goes by the layout every dungeon shares: the white panel starts at
y 780 under the picture, the reward sits on a grey (154,154,154) bar (x 248..831, y 941..1012), the two buttons and the
white panel under them, the X at 1429. Invasion and Zombie Rush windows are not captured yet.
Sweeping works live (2026-11-14: Hammer Thief swept twice, the key count dropped each time), but no frame of what the
game shows right after Sweep Last was kept.
Result popups over the battle ("Difficulty 18 - 9", "Leaving does not consume keys", Leave), both `ScreenId.DungeonResult`, panel x 295..785,
y 686..1233, one blue button (396,1048)-(684,1176), no close X: **Defeat** (`research\live-w17\w17-dungeon-defeat.png`, red "Defeat", "Improve your
power and try again!", **Okay**; the key is kept) and **Complete** (`research\live-w19\w19-dungeon-complete.png`, live 2026-11-19 19:06: "Hammer Thief",
"Complete", hammer 267 and crown 24.1k icons, **Collect**). Only that one button is tapped (`Catalog.DungeonResult.For`).
Not yet captured: the battle itself, the screen after Collect, sweep result.

## Forge level panel (80-forge-level-panel.png; FM frames `fm-forge-*.png`) — in progress verified live, the other states from FM frames
Opened from Home **Forge Level N** (navigation only, free). "Probability Information / Forging probabilities", balances
(crowns 430,382; gems 680,382 **FORBIDDEN**, with their plus buttons), "Level 19 ▶ Level 20", the ten-row civilisation table
(Primitive … Divine), the upgrade section, close X. The classifier recognises the panel by the table's first five row colours
(grey, blue, green, yellow, red), not by a fixed close button: the panel's height follows its content, so the close button's y
is measured on every frame (1715 in progress on BlueStacks, 1765 on the FM progress frame; 1600..1800 accepted).
The upgrade section has four states:
1. **Tier Up** (`fm-forge-tier14.png` with the owner's red arrows, clean crop `research\fm-forge-crops\tier3.png`): "Upgrade your forge
   level in order to forge equipment from higher civilizations", a bar of tier blocks (white = empty, blue = bought; 5 at levels
   13–14, 3 on an older crop) and a blue **Tier Up 👑144k**. One press buys one block with crowns.
2. **Start Upgrade** (`fm-forge-start14.png`): every block blue; a blue **Start Upgrade** starts the timer (free).
3. **In progress** (`80-forge-level-panel.png`, `fm-forge-progress14.png`): "Upgrade in progress...." and a bar with the timer
   ("22h 11m", 540,1373); **Skip ◇184 FORBIDDEN** (gems) where the action button sits (measured x 375..705, y 1450..1612).
   Skip is grey while the gems are short and **blue** when they are not (`research\fm-forge-crops\skip-blue.png`).
4. **Complete** (`fm-forge-complete13.png`): the header still says "Upgrade in progress...." but the bar reads **Complete**
   and a blue **Upgrade** claims the next level (free).
A red notification dot can sit at the action button's top right corner.
**Screens:** a blue button whose words read Tier Up, Start Upgrade or Upgrade, with no pink gem anywhere in the upgrade section,
makes the screen `ForgeUpgrade` (targets: the located action, guard `forge-upgrade`, and Close). Everything else (Skip in either
colour, a grey button, unreadable words, no OCR) is `ForgePanel`, where only Close is tappable; its Skip zone is
340..740 × 1380..1640 (down to 1690 on a taller panel).
Not seen in BlueStacks yet: the Tier Up, Start Upgrade and Complete states, any dialog after a press, and the panel after a claim.
The Tier Up button's own words usually include its price ("Tier Up 144k"); AA requires them to agree with the price it reads.
**First live upgrade, 2026-11-05 22:04** (`w5-forge-tierup-grey.png`): Anvil Aide claimed Level 20 and bought 3 tier blocks with
crowns (about 396k down to 99.6k). From Level 20 the bar has **10 blocks**. The 4th block costs 131k: with too few crowns the
Tier Up button turns **grey (163,163,163)** with the price in **red**. That is darker than the grey Skip (175,175,175); both
are disabled-button greys, read as `Disabled` (Tier Up) or `InProgress` (Skip) and never tappable.
Home's timer text is small: live on 2026-11-05 Windows OCR read "5h 50m" as "sh 50m" (`research\live-w5\w5-home-forge-timer-5h50m.png`).

## Forged item popup (81-forge-item.png, w3-forged-item.png) — verified
"Equipped" item card (name, "1.22m Damage (ranged)", substats) vs new item card (name, level,
"226k Damage (ranged)" with green ▲ / red ▼, substats, "NEW!"). **Sell** (365,1545), **Equip** (715,1545).
Only ranged weapons say "(ranged)": melee weapons show a plain "21.4m Damage" (live 2026-11-19, Black Spear under a ranged Black Bow,
`live-w19\anvil-stack\w19-melee-spear-vs-ranged-bow.png`) and so do gloves ("1.78m Damage", `w3-forged-item.png`). Both cards are
the same slot, so an unlabelled Damage card next to a "(ranged)" one is read as melee (0.4.7). One anvil tap on Home forges one
item (one hammer) and shows this popup; Sell returns to Home (`82-after-sell.png`). Auto forge gear leaves the popup alone
when the game's own ▲/▼ arrow disagrees with the numbers read, or when only one card has substat lines.
**Live 2026-11-11 (`research\live-w11`): Equip does not close the popup, it swaps.** The new item becomes "Equipped" (still marked
NEW!), the replaced item moves to the lower card with Sell / Equip, and a power banner shows the game's own change ("+138m",
"-11.3m"). Selling the replaced item is a second tap on Sell (the owner: "it should just be equipped. and the old item sold."). Target items
from the game's Auto Forge queue up: after each Sell/Equip the next one's popup follows until Home shows. The game's power banner can
disagree with AA's estimate (an item AA rated +5% damage, +8% survivability showed "-11.3m").
AA's handling (0.3.6): after its own Equip tap it waits for the **swapped popup** and recognises it by shape (the upper, "Equipped" card
carries the red NEW! under its icon, read with the Orange ink pass at (160,1084,230,60); the lower card does not) and by items (the
upper card's primary stat, value, weapon kind and substats equal the new item read before the tap, the lower card's equal the worn item;
names and levels are not compared). Then it taps **Sell (365,1545)** once for the replaced item and never the lower card's Equip. A
swapped-shaped popup that does not match an Equip AA tapped (the owner equipped by hand, a misread) is left alone and passive watch skips it.
After a Sell the next queued popup is a new item (decided on its own); Home ends the queue. Name lines (first line of each card,
(380,950,520,45) equipped and (380,1206,520,45) new) are read on their own crop with the Orange (saturated-colour) ink pass first:
"[Quantum] Void Necklace" is blue on white and plain OCR returns nothing for it. A card whose name is unreadable is decided without
it ("your equipped item" / "the new item").

## Auto Forge popup (83-auto-forge.png) — verified
Keep ages checkboxes, Filter toggle and substat checkboxes, "Number of hammers used at once 18",
"Continue forging when target equipment is found" checkbox, **Start** (540,1580), close X (540,1765).
Live 2026-11-11 at forge level 21 (`w11-auto-forge-*.png`): Keep rows Space 81.7%, Interstellar 16%, Multiverse 2%, Quantum 0.25%
(the four highest ages the forge makes, with their drop odds); substats in the filter list (scrolls): Critical Chance, Critical Damage,
Block Chance, Health Regen, Lifesteal, Double Chance, Damage, Melee Damage, Ranged Damage, Attack Speed, Skill Damage, Skill Cooldown,
Health; the hammers dropdown offers 18, 13, 9, 6, 4, 3, 2, 1. The owner's own setting: Keep Quantum, Filter on (Critical Chance, Attack
Speed, Health), 18 at once, Continue checked.
**Running:** after Start the popup closes, the anvil glows and the blue Auto button becomes a bare spinning-arrows icon (about
903,1550); hammers drop by the batch size; every item that is not a target is sold at once (crown popups "+117".."+120" at level 21;
3.52k → 14.2k crowns and about 140 hammers in 12 s). **Tapping the spinning icon stops the run** and the blue Auto button returns.
Kept targets wait as forged-item popups (one after another) when the run stops.

## Auto Forge running (`w11-auto-forge-running.png`, `w11-auto-forge-running-coins.png`, `w11-auto-forge-stopped.png`) — verified
`ScreenId.AutoRunning`. Home with the equipment panel, the blue Forge Level button (about 40% blue in (700,1515,100,60)) and the navigation
bar as usual, but **no blue Auto button**: where it was (870,1515,70,60) the grey panel (231,231,231) carries a bare black spinning-arrows
icon (about 12-30% dark ink; `Layout.HomeAutoSpinner`). The anvil glows (it washes over the lower left of the panel, so the classifier
judges the left edge only above y 1380), hammers fall by the batch, "+117" crown coins cover the anvil's hammer count at times (they never
cover the top bar's crowns). **Home.AutoForgeStop (903,1550)** is the only target here: tapping the icon stops the run and the blue Auto
button returns (`w11-auto-forge-stopped.png`: Home, crowns 14.2k). Nothing else of Home is tappable while it runs (the anvil, Auto, Forge
Level, the navigation bar). The top bar's crown balance (white digits on a dark pill, x 722..837, y 52..98) is read with
`Readers.HomeCrowns`: 3.52k running, 13k in the coin frame (low end 12k), 14.2k stopped. Live 2026-11-27 (`research\live-w27`): Windows OCR read the
outlined "77.1k" as "11.1k" in some attempts. Since 0.5.6 `ReadShownAmount` measures the printed glyphs (`ShownGlyphs`: neutral ink at 3/4 of the brightest, split
at empty columns) and leaves out every reading whose 1s and 7s contradict them before the vote (`SevensAndOnesContradicted`: a 1 has a column nearly the digit
height, a 7 is wide with no such column). A reading whose characters do not pair up with the glyphs one to one is not judged.
`w27-home-crowns-766.png` (18:36): the five usual attempts gave three empty readings, "76.6k" and "16.6k" (left out by its 1), so nothing won; since
0.5.7 six more attempts (white ink 2x/3x/4x, soft white 4x, plain 4x, inverted 3x) are read and voted with the first five.

**Live run of 2026-11-11 06:46** (`research\live-w11\autorun2`, frames `f0155`..`f0176`, 1.4 s apart; every one is a fixture of
`AutoForgeRunLive`). Frames `f0159`..`f0172` are all `AutoRunning`, including the ones the first classifier called Unknown: item cards flying
over the anvil tint the panel (teal `f0163`, `f0170`; purple `f0165`, `f0168`) and a "+121" popup can sit over the icon, so the spinning icon is
judged as dark ink on the grey panel or any light, softly tinted base (a fifth of `Layout.HomeAutoSpinner`), never blue, never pink.
**"You Died! Returning to Hard 2-1"** (`f0155` on plain Home, `f0163` and `f0171` during the run): the top half (y 0..1060) turns black with
red/white text for a few seconds, the bottom half is live. The classifier ignores the stage, so these frames are Home and AutoRunning; a black
top half over any other bottom (a popup backdrop, the Dungeons page, no Auto button or icon) is not.
The anvil's hammer count is whole on `f0155`..`f0157` (14,977), `f0159` (14,962), `f0162` (14,931), `f0172` and `f0176` (14,836) and hidden
or cut on the rest (a purple flash, flying cards, "+118".."+121" popups over the digits, "Free!" over the 9 of 14,945 on `f0160`): during a run
only `Readers.HammersWhileForging` reads it, and it answers "unreadable" for a covered count (the plain reader read "45", "12", "119851" there).

**The game closes during a run** (live 2026-11-11 07:26, `research\live-w11\anvil-waiting\w11-anvilwait-0726-game-closed-mid-run.png`): the frame is BlueStacks'
launcher (1920x1080, dimmed, rotating) = `Landscape`. The run ended with the game: `AutoForgeRun` confirms the launcher on three more looks (about 2 s; a passing wide
frame is not a closed game), then reports "The game closed during the Auto Forge run (about N hammers used); the run ended with it." (Blocked, no Attention, no tap) and
leaves the reopening to the engine ("The game closed: BlueStacks shows its home screen. Opening Forge Master again."). The game did not resume the run; it kept the
target as an item waiting on the anvil (see Home). Every other unexpected screen during a run is still an Attention.

## Clan (60-clan-entry.png; live 2026-11-05 `w5-clan-*.png`) — verified
Not in a clan: "Join a Clan" popup with search, "You've recently left a clan. Please wait 14h 54m…",
Create a Clan (costs gems — **FORBIDDEN**), close X (540,1630).

**Clan page** (the owner joined **EmberHold [HOLD]** on 2026-11-05; `w5-clan-members.png`, `w5-clan-members-2.png`,
`w5-clan-missions.png`). The clan banner opens it, on the Members tab (or presumably the last tab used). The red X replaces
the banner in the bottom bar (757,1810) and closes the page (`w5-clan-closed-home.png`).
- Header, dark navy (14,17,27): emblem, "EmberHold [HOLD]", "Tier-E", "Total Power: 1.94b", "Members: 2/50" (OCR sometimes
  reads the slash as 1: "2150"), a blue settings gear (1016,157) **never tap**. The classifier checks the navy at x 760..930,
  y 100..185, below the name line, so a long clan name does not matter.
- Announcement, orange (255,190,118), y 215..455: "Welcome to the HOLD!", a pencil (980,452) and a card button (1038,452),
  **never tap**.
- Member cards: x 33..1047, about 125 px tall, a 142 px pitch from y 490, grey (206), the own row blue (0,93,255); the list area
  is white, y 470..1584. A row shows the name (white outlined, from x 158, top line), the power (orange after crossed swords),
  the last-active line (green "Online", dark grey (41,41,41) "2m ago"; none on the own row) and the role right-aligned in
  black ("Leader", "Commander"). A row opens a member popup that can hold Promote / Demote / Remove: **never tap rows**.
  Windows OCR reads "Corvo58" as "Corv058".
- Red back button (70,1525).
- Tab bar (grey band, y about 1632..1712, pill x 52..1020): **Members** (178,1668), **Missions** (420,1668), a locked tab
  (660,1668), **War** (900,1668). The selected tab is blue (0,93,255), the others near-black.
- Missions tab: "Energy is replenished every day at 19:00" (3/3), mission cards with suggested power, rewards and blue
  **Rally** buttons (only a person's tap from the phone, 0.6.30; no task presses them), the gem balance top right (**FORBIDDEN**), sub-tabs Missions / Rallies.
  Live 2026-12-25 (`research\live-w52\missions`): a finished mission's card opens with "Success!" and a blue **Collect Rewards** (face about
  758..932 x 674..755; it moves with the card), and Rally is grey meanwhile. Only a person's tap from the phone may press it (0.6.27).

**Screens:** `ClanMembers` = the clan page with Members selected; `ClanOtherTab` = any other tab selected (the nav X in the
clan slot, the page's grey band and exactly one selected tab; anything dimmed stays Unknown). FORBIDDEN on both: everything
above the tab bar. Targets: the X on both, and from another tab the Members tab (an idle strip that OCR reads "members").
**Live 2026-11-06 05:09** (`w6-clan-members-5-dot.png`): 5/50 members, Total Power 7.27b. Below the Leader and Commander rows, a
rank section: **"R3 3/7"** (black text, an underline across the list) in a wider gap, then the R3 members (QuickArrow52741, Pella,
Marblehorni). OCR cannot read the short "R3" on a card but reads the header ("R3 317"). Ages: "41m ago", "34m ago", "7h ago",
"1h ago" (OCR: "lh ago"). A **red notification dot** sits on the Missions tab's top edge (about 513,1636) and pulses: the Missions
strip measured 92% black and 5% red, which broke the old 95%-black tab check. The owner: "To get out of the clan page you can just click
any of the menu buttons on the bottom. The red X will take you back to the game's home screen."
A clan page whose tab bar or list cannot be read is `ClanOtherTab` (0.8): only the verified X (and an idle Members tab) can be
tapped, and it is never read as the member list.
**Live 2026-11-15** (`research\live-w15`, with the owner's OK): **11/50** members, Total Power 17.1b. Leader KRV9, Commander Corvo58 (own
row), "R3 7/7" (QuickArrow52741, Pella, Brenna, HeyYou, Marblehorni, PlumtArte, windcarver), "R4 2" (Halcyon512, Vessia). A page
shows about 7 cards. **The header and the announcement stay put; only the list scrolls**, in its viewport y 470..1584. Cards
slide under the announcement, so the top card of a scrolled page is cut off. A 1.5 s drag from (640,1450) up to (640,1050) moved
the list about 515 px. Three drags reached the end (white below Vessia), a fourth moved nothing, and no member popup opened. Drag
corridor `ClanMembers.List`: x 600..680, y 1040..1460 (the plain grey middle of the cards). The age line is dark grey (41,41,41),
and OCR slips on it: "Bh ago" (8h), "4b ago" (4h), "zd ago" (2d), "Sh ago" (5h), "gh ago" (8h or 9h), "ago" (11h ago). Card text,
measured from the card's top: name 4..52, power and swords 40..82, age 86..106.
**Live 2026-11-17** (`research\live-w17`, with the owner's OK): **13/50**, sections "R3 7/7", "R4 2" and **"R5 2"** (otter482, RedHeron40271).
Windows OCR reads nothing for the "R5 2" header and "RS" for a card's "R5" (in a tight dark-ink box): an S after the R is a 5. With 13
members the last card sits flush above the tab bar: no white strip shows, and the drag after it moves nothing. "Corvo58" always reads
"Corv058" (o and 0 alike); "PlumtArte" mostly reads "plumtArte".
Not captured yet: offline texts in days beyond "2d ago", R1 / R2 sections.

## Clan war (live 2026-11-11, `research\live-w11\war`; EmberHold [HOLD] on war day 2) — verified, read only
The clan page's **War** tab (905,1670) opens on the last tab used. Screens: `ClanWar`, `WarResults`, `WarDay`, `WarRewards`.

**War page** (`w11-war-w01-clan.png`, `war-list-00..08`, `-end`). Header: "War Progress", "Day 2", a blue half (41,105,157) for our clan on the left and a red half (170,35,35)
on the right; a blue score bar (539,175 / 0) at y 190..245; the names ("[HOLD] EmberHold", "Cinders [ASHEN]"), "Tier-E" and "Server 12 / Server 1" below it; our MVP chip
(avatar, "Marblehorni", orange "MVP") at 18..290 x 376..462; the page ends at y 480. Below: "Day 2 Actions" with the day's time left in green ("15h 11m"), then the list: grey rows
(214) x 26..1054, 62 px tall, 80.7 px pitch from y 628, name left (black), points right (white, "+27", "+9,000", "+90,700"); the list clips at y 1416 and scrolls by a drag. "Spend 1 Gem on
Forge" is only a row. Day 2 has **19** rows (Spend 1,000 Coins on Forge +27, Spend 1 Gem on Forge +50, Finish Tech Tree I..V +920 / +9,000 / +26,000 / +47,800 / +90,700, Summon Common..Mythic
Mount +600 x6, Merge Common..Mythic Mount +600 x6; the capture README says 14). Under the list: the red back arrow (70,1522) **never tap**, **Rewards** (655,1509, x 566..744) and **Days & Results**
(862,1509, x 774..950), both y 1462..1558; the tab bar and the clan X (757,1810) as on every clan page. Classifier: tab 4 selected + the two header halves (x 300..530 / 560..860, y 400..460)
+ the blue strips of both buttons. A War tab without those is `ClanOtherTab`. Targets: Rewards, Days & Results, the Members tab, the X. FORBIDDEN: everything else above the tab bar.
Scrolling: a slow vertical drag through the middle of the rows, `ClanWar.List` (x 540, from y 1350 to 950, 1.5 s or longer; the corridor is x 500..580, y 940..1360). The drag must start on a row: drags in the side margins do not move the list (live 2026-11-11). The rows are text, never tapped.

**War day 6** (live 2026-11-14/15, `research\live-w15\w15-war-day6-*.png`). The same page, but **both scores start again at "0"**: a lone white "0" at about x 192..212
and 866..890 that OCR does not read at all. There is no MVP chip yet. "Rival Clan Bonus" and an info i at the top right (never tap). "Day 6 Actions" with the time left,
one row "Defeat rival clan members" (dash), and a blue **Attack** button (452..628 x 778..870: it starts a fight, **never tap**; it is inside the forbidden zone, clear of
the drag corridor). Then a dashed divider at y 985, "Win the all-out Brawl +1,000", and "All-out Brawl / Starts in: 11h 52m". The whole list is on one page, so it is not
dragged. Day 6's War Results: **9 : 0** in war points (day 1 worth 1, days 2-5 worth 2), days 1-5 won by [HOLD], day 6 worth 4. Result lines: day 3 "[HOLD] 1,330,568
vs 0 [ASHEN]" (blue x 320..573, red x 626..758; OCR drops the blue number), day 5 "[HOLD] 983,681 vs 0 [ASHEN]".

**War Results** (`w11-war-w03-days-results.png`, close X 1571 measured / 1578 drawn). A white popup x 160..920 with a blue/red header ("War Results", "Points earned this week", both
clan banners, "1 : 0", names, tier and server) and a table: Day / Winning Points / Winner / MVP; rows grey (214), x 175..905, 84 px tall, 98 px pitch from y 888: "Day N" underlined at x 240
(**the link**, y 928 / 1027 / 1125 / 1222 / 1320 / 1418), points at x 449 (1, 2, 2, 2, 2, 4), the winner tag at x 630 ("[HOLD]" for Day 1), an MVP avatar at x 814. Targets: the day links and the X.

**Day N Actions** (`day1-00..06`, `day2-*` ... `day6-*`, over War Results, so the backdrop is darkened twice; X 1488 measured / 1495 drawn). A white panel x 145..935, y 429..1491: title,
a list of grey rows x 173..907, 75 px pitch from y 564 (name x 198, points right-aligned at x 887), clipped at y 1268, and for a finished day under it "Result" and "[HOLD] 461,959 vs 0 [ASHEN]"
(blue and red text). A row whose points depend on the result shows a dash: Day 6 "Defeat rival clan members -", "Win the all-out Brawl +1,000". Day 1 has 26 rows, Day 3 ends with Hatch <rarity> Egg
up to +25,600 and Merge <rarity> Pet +1,250. Targets: the X. The list scrolls by a drag in the panel's white margins (x 150..168 or 913..931).

**War Rewards** (`rewards-0..6`, `-left-end`; X 1530 measured / 1537 drawn). A white panel with a blue banner "Tier-E War Rewards" (y 415..495), "Total points earned: 44,164", a horizontal
milestone track (10,000 ... 350,000; bubbles with rewards and green ticks; scrolls sideways, not read), and a dark panel (14,17,27) from y 955: "Your clan is currently winning! Collect the
following Tier-E rewards when the war ends:", six amounts in 3 columns x 2 rows (hammers 265, tickets 260, eggshells 170, potions 200, keys 125, vials 12; cells x 228 / 442 / 658, y 1168 / 1220),
a grey **Collect in: 4d 15h** button (420..660 x 1325..1420, disabled until the war ends: **never tap**; blue afterwards, see the Final Result), an info "i" (725,1343) **never tap**. Targets: the X,
and after the war only, a verified blue Collect (0.3.14).

**Final Result** (live 2026-11-16, `research\live-w16\w16-war-final*.png`; `ClanWar` with `Classification.WarEnded`). From the end of day 6 (the reset that starts Monday) until the next war
begins a day later, the War tab shows the result instead of a day: "War Progress", "Final Result" where "Day N" stood; the winner's half of the header keeps its colour and the loser's half
is **navy (14,17,27)** (we won: blue + navy; a lost war is assumed to be navy + red, not seen live yet). Orange "WIN!" on the winner's side (about 180..290 x 190..235 for us), the final
war points "13 : 0" in white (475..590 x 180..225), no score bar; names, tiers, servers and the MVP chip as during the war. The white area: "War has ended!" (y 553), green "+5 Tier
Points" (y 590), "Make sure to collect all your rewards!", "Next War begins in:" (y 960) and a green timer (y 997) that drops a zero unit ("13h 57s" was 13h 0m 57s). Rewards and
Days & Results stand where they do during the war; there is no action list. The Rewards popup says "Your clan won this week's War! Collect the following Tier-E rewards:" and, once taken,
white **"Rewards collected!"** (y about 1403) where the Collect button stands. Targets as on the war page. The Clan war task reads the result, every day's Result line and the rewards,
and comes back when the next war begins (plus 5 minutes).

**War Rewards after the war, Collect** (0.3.14, the owner 2026-11-16: "Yes"). Before the rewards are taken the button is expected to be blue and read "Collect". Not seen live yet: on 2026-11-16
The owner had collected by hand, so the tests paint it on the Monday capture. `Catalog.WarRewards.Collect` (540,1372) is pressed once, only when `Readers.WarCollectProblem` finds all of:
- a trusted War Rewards popup whose text says the war was **won or lost** ("Your clan won this week's War!"), never "currently winning ... when the war ends";
- the button **blue** (at least 45 % of 440..640 x 1335..1395), its label reading **Collect** with no time, no number, no "Collect in" and no "collected";
- **no pink gem** pixel on or around the button (the button plus 30 px);
- the dark panel **plain** on both sides (165..410 and 765..915 x 1320..1420): no second button, no price.

Anywhere else on the popup, and on the button whenever any of these fails, a tap stays refused (zone `WarRewardsCollect`). After the press "Rewards collected!" must follow. A button
that stays blue is left for an hour and pressed at most twice per war; any other screen is saved to diagnostics and nothing more is pressed on it. Settings > Clan > "Collect the war
rewards" switches it off.

## Rallies (live 2026-12-03 12:51..12:53, `research\live-w49\rally`) — verified, `ScreenId.ClanRallies`
Opened by the **rally icon** on Home: a grey trio of people, a white figure in front, an orange lightning bolt at its bottom left, a red dot at its top right
(dot x 110..132, y 517..538) and a countdown under it ("37s", x 56..107, y 615..632); centre about (82,571), right under the tech-race icon (x 40..110,
y 360..440). Tap about (80,560). It is gone from Home once nothing waits (`06-home-after.png`).

The Rallies list is the clan page's **Missions** tab with the **Missions | Rallies** switch (x 293..794, y 1448..1530) on Rallies (right half blue,
x 536..790), the red back arrow (x 37..102, y 1499..1543), the clan X in the bottom bar, a white page and the title "Rallies" at the top. No currency bar.
| Element | Position | Notes |
|---|---|---|
| Collect All | face x 853..1056, y 45..89, red dot (1050..1071, 31..51) | only while rewards wait; collects with no popup (`03-after-collect-all.png`) |
| Reward row | grey card x 130..950, y 136..312; Collect face x 766..930, y 211..280 | "PlumtArte completed a Level 26 Mission / Support: Corvo58", hammer x2 |
| Rally card | header (dark) with "[Level 26] The Law comes knocking" and a blue info "i" (x 887..927); green band "Suggested power" and "Rallying... 17s" (right aligned, ink y 256..292 for a top card); leader + 3 slots | |
| Card button | face x 760..930, 80 px tall: y 412..492 for a top card, 590..670 under a reward row | blue **Join** (open), red **Leave** (joined: never pressed), blue **Dismiss** under a green "Success!" and a small replay icon (finished) |
Join joins at once with no dialog (`05-after-join.png`: the button turns red Leave, the avatar fills a slot). Dismiss removes the card (`04-after-dismiss-1.png`,
an empty list). Leave by the clan X (756,1810).

## Shop (70/71/72-shop*.png) — verified, FORBIDDEN except one carve-out
Daily Deals and gem packs, real money only. Nothing in Anvil Aide opens it, with one exception (the owner, 2026-11-28: "approve carve
out"): an approved taught routine (DESIGN §32) may open it with the nav icon (step carve `open-shop`), scroll it with slow vertical
swipes (`shop-scroll`: |dy| ≥ 200 px, ≥ 400 ms, |dx| ≤ |dy|/4) and tap the **free event-token button** at the bottom (`shop-token`).
That button must read Free or Collect, with no price or currency sign on or near it, no buying or spending word, and no pink
gem mark within 60 px. The token rotates on an unknown schedule. Every other tap in the Shop stays refused (`ShopBody`), and the
routine leaves by the Shop's red X (`Nav.CloseShop`).

## Closing and reopening the BlueStacks instance — verified live 2026-11-05 00:43–00:46
- Identify the player by window title: `HD-Player.exe` whose `MainWindowTitle` equals the
  instance `display_name` ("Forge Masters"; Galaxy Defense's player has its own title). WMI
  command lines are empty on this PC.
- `CloseMainWindow()` does NOT exit: BlueStacks opens a second top-level Qt window of the same
  process, class `Qt672QWindowIcon`, title **"BlueStacks Exit Window"** (390×379,
  `90-bluestacks-exit-window.png`): "Close Forge Masters — Would you like to try these popular
  games…" (ads — never click them) with **Cancel** (≈107,331) and orange-red **Close** (≈270,331) in
  window coordinates. Posting WM_MOUSEMOVE/WM_LBUTTONDOWN/WM_LBUTTONUP at the Close button's
  client point closes the instance within ~1 s without moving the user's mouse. Verify the dialog's
  title contains the instance display name and locate the Close button by its colour
  (≈RGB 235,87,64) before clicking; otherwise fall back to `taskkill /PID <pid>` (no /F), then /F.
  The dialog may be off-screen (it was at −21,−901 on a second monitor) — PrintWindow still works.
- **Second dialog variant** (seen live 2026-11-05 03:53, `w3-close-dialog-confirm.png`): title **"Close Forge Masters"**
  (= "Close " + display name), class `Qt672QWindow`, 525×252 with the dark panel in its top-left part: "Would you like to
  exit Forge Masters?", white **Cancel** and orange-red **Close** (≈283,121 in the capture). It IGNORES posted mouse
  messages. It exposes UI Automation buttons "Close" and "Cancel" with the Invoke pattern; invoking "Close" exits in ~3–4 s.
  Anvil Aide presses the dialog's single "Close" button through UI Automation first (both variants), then the colour click,
  then taskkill. Start HD-Player with shell execute so it inherits no handles.
- Reopen: `HD-Player.exe --instance Pie64_2 --cmd launchApp --package com.hariwn.legendofcivilizations`
  → Android `sys.boot_completed=1` after 13 s, game in focus after 16 s, Offline Reward popup by
  ~31 s (`91-after-reopen.png`). Then collect and close as usual.

## Server maintenance, live 2026-11-05 09:59–12:58 (`w4-*.png`) — verified
1. **Dark "Servers under maintenance!"** (`w4-servers-maintenance.png`).
   - The screen reads "Servers under maintenance!" in red (540,684), then "Please come back later." (540,778),
     "Tap to reconnect" (540,1100) and a blue Support button (540,1795).
   - It is classified as ConnectionLost with `ServerMaintenance` set, because only the reconnect tap leaves it and the
     text never changes while the servers are down.
   - Anvil Aide taps "Tap to reconnect" at most once every 10 minutes. Between taps the status is a quiet
     "Servers under maintenance". It is not an error and does not count as a failed round.
2. **After the reconnect, the Offline Reward popup over a BLACK screen** (`w4-offline-reward-black*.png`).
   - Home is not drawn behind it yet, so the navigation bar reads twice dimmed (Dim2).
   - The popup's own anchors decide, at the same layout as usual: close X y 1480, Collect (540,1245). It stayed up for
     hours before this was recognised.
3. **A queue of "Notice" popups** (white panel, title "Notice", ONE blue Okay, no close X).
   - `w4-maintenance-notice.png`: "We will be taking down the servers in a few minutes for some maintenance. A few
     servers will be merged." Okay spans 1008..1150.
   - `w4-maintenance-notice-merged.png`: "The following servers have been merged: Server 5 into Server 1 ...". Okay
     spans 1078..1222.
   - The button moves with the text, so it is located: one solid blue blob about 290×140, centred, white panel on both
     sides, plain white below it to the panel edge, no red. The panel edges are found on the text-free margin columns
     x 196 and 884.
   - Acknowledged ONLY when all of these hold:
     - the button reads "Okay";
     - the panel shows no pink gem;
     - the words are a maintenance announcement: "maintenance", or "servers"/"server" with "merged" or "down";
     - no denied word appears, matched as whole words: account, session, login, logged, update, version, store, shop, buy,
       purchase, spend, cost, price, pay, gem(s), diamond(s), delete, reset, restart, refresh, offer, sale, reconnect,
       elsewhere, device, download, install, "new version", "Google Play", "App Store".
   - A white notice saying the account is logged in on another device is the signed-in-elsewhere hold, with no tap.
   - Anything else is Unknown, so no tap.
   - Each different notice (by layout) is acknowledged once, up to 5 per trip. If the same one stays up, it is the
     Maintenance blocker (back off 30 min). In dry run it is only recorded.

## Game announcement (live 2026-11-11 04:39-06:36, `research\live-w11\announce`) — verified, `ScreenId.Announcement`
A white info popup the game shows from time to time, here "Skin Giveaway!" (a Discord giveaway text, ONE blue Okay). It sits over whatever is on screen (Home, the forged-item
popup, the You Died overlay) with the backdrop dimmed to about 35-45 %. Frames: `w11-announce-0439-round-failed.png` (over the forged-item popup), `w11-announce-skin-giveaway-you-died.png`,
`w11-announce-skin-giveaway.png`, and `w11-announce-after-okay.png` (the popup gone, the forged-item popup unchanged).
- Geometry (1080x1920): white panel x 173..907, y 691..1228 with a black outline; title centred at y about 748 (white with a black outline); body y 800..980; one blue button
  x 393..687, y 1024..1170 labelled Okay (centre (540,1095)); no close X, no second button, no price or gem icon. The classifier locates the button (`FindNoticeButton`, its rows
  must all be mostly blue) because the panel's height follows its text; it measured [396,1028 288x128] here.
- Classified as `Announcement` only when ALL hold: a popup without a round close button; the located single blue button reads Okay or OK; the panel is centred with a dark
  outline; no coloured pixel (outside the button) and no pink gem pixel in the panel; no solid blob besides the button; both top corners plain white; the title and body (OCR) say
  nothing about buying or spending (buy, purchase, spend, cost, price, pay, gem(s), diamond(s), confirm, sure, offer, shop, store, a currency sign, a number next to a currency
  word, and the denied words of the maintenance notice above). A maintenance notice is still `Maintenance` (checked first).
- Live 2026-12-24, "Holiday Giveaway - Round 2!" between a tree and a gift emoji: panel about x 175..904, y 552..1369, title line about x 216..865, y 577..629, Okay about x 393..687,
  y 1166..1310. Two parts of the rule above are wider for it: a coloured mark of 20..64 px width at either END of the title line belongs to the title when that line is centred on the
  screen, has no hole over 40 px and stays 30 px clear of the panel's sides (a close X in a corner breaks this; a pink gem pixel still refuses), and "Account > Settings" in the text is
  directions, not a word about the account. Coloured marks anywhere else in the panel still leave it Unknown.
- Anything that has the shape but reads wrong is Unknown with `AnnouncementRefusal` (never tapped; the round fails with the reason and a saved picture). Anything that lacks a part
  of the shape is plain Unknown.
- Tap: `Catalog.Announcement.OkayAt(button)` only (blue face and the word re-checked on the fresh frame). Everything else on the panel is not a target. One tap per round; if the
  panel stays, the round stops on it and the next round tries once more. Settings > Safety "Close the game's announcements" switches it off.
- Each close is logged at INFO with the title, its frame is saved as `...-announce-<title>.png` in diagnostics, and the last five titles are in `Knowledge.Announcements`.

## Update required (live 2026-11-16 05:17, `research\live-w16\w16-update-required.png`) — verified, `ScreenId.UpdateRequired`, NO TAP
The game's forced update page. Before 0.3.13 every round failed on it as "an unknown screen".
- Geometry (1080x1920): a near-black full screen (RGB about 8,7,6), no panel.
  - White title "Update required!" at x 352..728, y 665..706.
  - Body "Please update your game to continue playing." at y 765..793.
  - ONE wide blue button (RGB 0,93,255) at x 378..704, y 860..960, labelled Update (label y 890..929). Under it, two
    small lines (y 1007..1051): "Can't see the update? Try restarting your app store and checking again."
  - A small blue Support button at x 462..618, y 1764..1826, the same button as on the dark "Servers under maintenance!"
    screen.
- Classified as `UpdateRequired` only when ALL hold (`ScreenClassifier.UpdateRequired`, reached from `TextBlockers`
  when at least 80 % of the frame is dark):
  - one solid blue box in (120,600)-(960,1400), 280..380 wide, 80..140 high, centred within 25 px, at least 70 % blue
    (82 % live);
  - one solid blue box below y 1500, 110..230 wide, 40..95 high, centred, at least 55 % blue (67 % live: its label
    fills much of it);
  - near-black on both sides of the Update button;
  - no other blue pixel, no red (more than 10 sampled pixels) and no pink gem pixel anywhere on the frame;
  - OCR: the buttons read exactly "Update" and "Support" (one slip allowed), and the text above Update reads
    "update required".
- Without OCR, or with anything else on the page (another button, a gem, a red X, another title or label), it stays Unknown.
  Unknown is a no-tap screen too.
- No target: `Catalog.NoTapScreen` refuses every tap, manual tap and swipe on it. Update would open the store and Support a
  help page; neither is ever pressed. The game is updated by hand in BlueStacks.
- The navigator stops on it as `Blocker.UpdateRequired`. A task that meets it stops the round with the same blocker.
- Engine (DESIGN.md section 25): the round pauses quietly with "The game needs an update. Update Forge Master in
  BlueStacks, then press Resume.". It is not a failed round and not an error. The phone is told once per episode, and the
  frame is saved as `...-update-required.png`. Rounds look again every 30 minutes, and Resume looks at once. Reaching Home
  again clears it.

## Other blocking screens (old fixtures, verified there)
Maintenance announcement ("Maintenance! … In about 5 minutes", Okay ≈ (540,1040)); servers under
maintenance / connection lost (dark, "Tap to reconnect" ≈ (540,1125)); Google Play page and
BlueStacks launcher are landscape frames. "Logged in on another device": not yet captured.

**BlueStacks home screen after the game closed** (live 2026-11-05 20:45-20:58, `w5-bluestacks-launcher.png`, 1920x1080):
"Search for games & apps", the installed apps (We Are Warriors, Forge Master, Forge Master Companion) and "POPULAR GAMES TO
PLAY". `dumpsys window` names the focus `com.uncube.launcher3/com.bluestacks.launcher.activity.HomeActivity`. The screen is
`Landscape`. The owner: "If this ever happens just click Forge Master to reopen": Anvil Aide opens the game with its launch intent
(the same as tapping its icon). It came back on the Offline Reward popup after about 30 s (`w5-offline-after-relaunch.png`).
We Are Warriors is installed in the same instance, so a landscape frame alone does not mean the game closed: only BlueStacks'
launcher in front does. After a force-stop (live 22:26) the same home screen came in **portrait** through Anvil Aide's own raw
screencap (`w5-bluestacks-launcher-portrait.png`: Store, System apps, We Are Warriors, Forge Master, Forge Master Companion,
"POPULAR GAMES TO PLAY"); the classifier calls it Unknown. So the app in front (`dumpsys window`) decides, never the frame's shape.
