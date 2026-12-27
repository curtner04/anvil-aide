# Anvil Aide changelog

## 0.6.29 - 2026-12-27

- **New: start clan missions from your phone.** On the phone's Screen page you can now press a mission's blue **Rally** on the clan's Missions
  tab. Anvil Aide finds the button and reads its word before each tap. The info buttons, the gem balance and the rest of that tab stay blocked,
  and Anvil Aide never presses Rally by itself.

## 0.6.28 - 2026-12-27

- **Changed: the PvP scan stops at a sure 5-star win.** When the opponent worth 5 stars gives you a 90% or better chance to win, Anvil Aide
  picks that one and no longer opens the other opponents. With Auto fight on it fights that opponent right away. If your minimum chance to
  win is set above 90%, that minimum counts instead.

## 0.6.27 - 2026-12-25

- **New: collect mission rewards from your phone.** On the phone's Screen page you can now press a finished mission's blue **Collect Rewards**
  on the clan's Missions tab. Anvil Aide finds the button and reads its words before each tap. Everything else on that tab, such as Rally, the
  info buttons and the gem balance, stays blocked, and Anvil Aide never presses Collect Rewards by itself.
- **Fixed:** a refused tap no longer says "Refused:" twice.

## 0.6.26 - 2026-12-25

- **Fixed: The Holiday Giveaway popup stopped every round.** Anvil Aide now closes giveaway notices that have emojis in the title, with one
  press on Okay. "Account > Settings", "make sure", "Round 2" and "prize" in such a notice no longer count as account or buying words.
  Popups with a close X, a price, a gem or buying words are still left alone.

## 0.6.25 - 2026-12-23

- **Changed: the phone's Screen page taps at once.** Touching the picture sends the tap without asking you to confirm it. Anvil Aide on the
  PC still checks every tap first and refuses blocked spots, screens it does not know and anything near a pink gem.

## 0.6.24 - 2026-12-23

- **Changed: war clutch mount merges use the quality buttons.** When merging mounts wins the war day, Anvil Aide now picks every free mount
  of one quality with one press on "Select mounts to merge with", lowest quality first, instead of one mount at a time. Any quality may be
  used, but only after a complete mount lock scan from the last 24 hours, with the mount lock switch on and a mount equipped. A whole
  quality is merged even when fewer mounts would do, and every merged mount counts for the war score.
- **Your good mounts stay.** Before it presses Upgrade, Anvil Aide reads how many mounts are selected and looks through the list. More than
  the scan's free mounts, or a Locked mount among them, and nothing is merged. Mounts you got after the last scan stop that quality until
  the next scan.
- **Fixed: mount merges with three qualities.** Since you own Epic mounts the merge screen shows three quality buttons, and Anvil Aide only
  knew the screen with two, so it could not merge mounts there.

## 0.6.23 - 2026-12-23

- **Changed: opening Anvil Aide no longer starts anything.** It waits until you press Start. The **Start automatically** option is gone;
  Restart still carries on if it was running.
- **Changed: My stats always runs first**, also with **Randomize task order** on and ahead of the War clutch and rallies, and pressing Start
  always reads it afresh.

## 0.6.22 - 2026-12-23

- **New: start Anvil Aide from your phone.** When Anvil Aide is closed on the PC, the phone page now opens and shows two buttons,
  **Start Anvil Aide and the game** and **Start Anvil Aide only**. Nothing starts until you press one. A small helper with no
  window waits while Anvil Aide is closed, and starts with Windows. It works for paired phones only, while phone access is on and
  you are signed in to the PC. **Let my phone start Anvil Aide when it's closed** on the Phone page switches it off.
- **Phone addresses:** the Phone page lists the Tailscale address first, because it works at home and away, then the home network.
  Addresses a phone cannot reach (WSL, Hyper-V) are no longer listed.

## 0.6.21 - 2026-12-21

- **Auto forge gear and Forge upgrade** request My stats before spending hammers on an outdated card. Sorting an existing stack and equipping gear before the first Start also waits for a refresh. An eligible automatic recovery gets a chance before a red alert.
- **Item checks** retry an impossible stat on two fresh frames. Both must agree. A changing level alone no longer repeats a blocked comparison, and a safety hold stays a hold when stats age.
- **Desktop Log** now searches recent messages by text alongside task and warning filters. Esc clears Find. Reset filters brings back all recent lines. Counts show when only the newest matches fit.
- **Fixed** old matches lingering after they expired and missing early messages when the engine log counter reset. Copy log and phone link copying now report a busy clipboard.

## 0.6.20 - 2026-12-11

- **Fixed: The forge upgrade stopped early.** After the game refused to forge past its full stack of kept items and the stack was sorted,
  the hammer count on Home was taken as read, so slips like "12,512" (it rose) or "2,313" (a lost leading 1) were believed and the report
  said thousands of hammers were used. That count is now checked like the one after a run: one that rose, or fell faster than the game
  forges, is read again, and if it stays wrong the last believed count is kept and forging goes on. A count that could not be read at all
  is looked at again at once instead of 20 minutes later, and the forge upgrade goes on as soon as a forged item it stopped for is dealt
  with (or My stats has read the card that item waited for).
- **New: forged items are judged on your real base damage and health.** Your profile shows totals only, so a comparison had to guess how
  much of your base the worn item supplies, and an item far from the worn one came out as "may be stronger, the estimate cannot tell"
  (for example -29% to +213%). Every Equip Anvil Aide makes is now a measurement: My stats before and after it tells the base damage or
  health, and later comparisons use it, so "cannot tell" becomes rare. A measurement is used for 21 days.
- **Changed: skill stats are ignored by default.** Skill damage and skill cooldown are not simulated, and an item that looked better but
  would lose one was left on screen for you. It is now judged on damage and survivability alone. A new choice on the Auto forge gear
  card, "A better item that loses a skill stat", brings the old behaviour back ("Leave it on screen for me").

## 0.6.19 - 2026-12-07

- **New: the third egg slot.** Once the third slot is unlocked the Pets tab shows three slots, and Anvil Aide now reads, hatches and
  refills all three (left, middle and right). It tells the layout from the lamps over the slots, so two slots still work as before, and
  a row it does not recognise is not tapped at all. The Dashboard shows every slot.
- **Safety: Slot +1 moved, and so did its guard.** With three slots Slot +1 (400 gems) sits further right; that place is now forbidden,
  and the old Slot +1 place is forbidden whenever the row does not show three slots. A slot of one layout is never tapped on the other.
- An egg lined up for a war day before the third slot was unlocked is still kept for its day: its slot is found again by its rarity.

## 0.6.18 - 2026-12-07

- **Fixed: A forged item could wait for you for hours with "the own stat card is older than 7 hours".** When a forged item could not be
  decided because your stats needed reading again (after an Equip, or once the card was old), My stats could not run while the item's
  popup was on screen, so the card never got fresher and the item waited all night. Anvil Aide now closes and restarts the game once (no
  tap; the game keeps the item waiting on the anvil), reads My stats, and then decides the item on the fresh card. If the item is still
  left for you after that, it is not restarted again for 3 hours.

## 0.6.17 - 2026-12-06

- **Fixed: The forge upgrade could stop with "the crown balance in the panel was not read".** The crown balance in the forge level panel
  sits on the white panel, and its 7 was sometimes read as a 1 ("726k" as "126k"). The check that tells a printed 7 from a 1 mistook the
  white around the balance for its digits and could not run, so the two readings disagreed and nothing was pressed. It now looks only at
  the digits on the dark balance pill, drops the misread, and the Tier Up is checked against your crowns again.

## 0.6.16 - 2026-12-04

- **New: Close game and Exit buttons in the header.** Next to Changelog, Export / import and Restart, **Close game** closes the game's
  BlueStacks instance (only the one chosen in Settings, after the same question as the Dashboard's Close) and **Exit** closes Anvil Aide.
  Both let a running task finish first; Exit leaves the game running.

## 0.6.15 - 2026-12-04

- **Fixed: Rallies could be missed for up to 10 minutes.** When the rally task's half-hourly look was less than 10 minutes away, the watch on
  Home ignored the rally icon and waited for that look. Now the icon brings the task forward at once, whenever it shows.

## 0.6.14 - 2026-12-03

- **New: the War clutch secures a narrow lead.** The War clutch card has **Secure a lead under** (10% by default, 0 turns it off). When we
  are ahead by less than that in the last minutes of a war day, the clutch adds points (merges and skill upgrades first, then summons) until
  we are that far ahead, using what you have even if it can't get all the way there. A bigger lead is left alone.
- **Changed:** after acting, the clutch reads the score again and, if we are still behind or under the cushion and time and stock remain,
  goes once more (three passes at most), because the other clan keeps scoring too.

## 0.6.13 - 2026-12-03

- **New: Rallies.** When the rally icon (the people with the lightning bolt and a red dot) shows in Home's left column, Anvil Aide opens the
  clan's Rallies, presses **Collect All** (or each **Collect**), **Dismisses** finished rallies, then **Joins** the open rally with the least
  time left. Only one rally can be joined at a time, so nothing is joined while you are in one. It watches for the icon every few seconds
  while idle and between the tasks of a round (never in the middle of one, so a mount or pet swap is not interrupted), and it comes back the
  moment your joined rally ends to dismiss it, so you are free for the next one. It has its own card on the Dashboard (on by default; it
  spends nothing), with a switch to only collect and dismiss.
  With "close between rounds" on, looking for rallies never reopens BlueStacks by itself; it checks in the rounds that happen anyway.

## 0.6.12 - 2026-12-03

- **Changed: the War clutch card has every war clutch setting.** Under the timing it now has a **MOUNTS** part (summon mounts, mount
  keys to keep, merge mounts, and "Lock mounts with a top roll", which merging needs) and a **PETS** part (merge pets and "Lock pets
  with a top roll"), above SKILLS. They are the same settings as on the Mounts and Eggs cards: changing one in either place changes
  both, and a card you are still editing picks up the new value of every setting you have not touched, so neither card saves an old
  value over the other.

## 0.6.11 - 2026-12-03

- **Changed: the Best mount and Best pets cards are easy to skim.** The line at the top now just says when the list was read, how many
  there are and how many are locked ("Scanned 13h ago · 218 mounts · 40 locked"). The locked ones are behind **Show locked mounts**
  (or pets). A swap that stopped part way is a short warning for a day, and only while the best one is still not worn. The Dashboard's
  result for a scan gives the number locked instead of listing every one.

## 0.6.10 - 2026-12-02

- **Fixed: a mount or pet swap could still leave a slot empty.** 0.6.8 finished the Equip after a stop request for at most 90 seconds
  (mounts) or 2 minutes (pets). With 218 mounts, finding the new mount took longer, so on 2026-12-02 at 20:12 your mount came off and
  the new one was never put on. Once something comes off, the Equip now always finishes, however long the walk takes. If the Equip
  still cannot happen, Anvil Aide asks for it again at once: the next round finishes it, and the task summary says so.

## 0.6.9 - 2026-12-02

- **New: the War clutch upgrades skills.** When today scores Upgrade Skill, the War clutch can press **Upgrade All** on the Skills tab.
  Tried live: one press levelled every skill whose copies bar was full and green (two skills), at once and with no confirmation. It
  spends those copies, not skill tickets (13.8k before and after), and never gems. The stock is the number of full green bars; the
  levels made are the bars that are no longer full. It is never pressed when no bar is full or a pink gem mark is near the button.
- **New: the War clutch merges mounts.** As with pets: one free Common mount at a time (never a locked mount, never the equipped one,
  never the horseshoe buttons that pick a whole rarity) merged into your equipped mount. If no mount is equipped, nothing is merged.
- **New rule for mount and pet merges:** they only run after a complete scan of that category made with "Lock ... with a top roll" on,
  at least at today's share, with every lock done, in the last 24 hours. Otherwise the War clutch says "needs a mount scan with Lock
  mounts on" (or pets) and does not count or press them, so your best rolls are always locked before anything unlocked is merged.

## 0.6.8 - 2026-12-02

- **New: War clutch.** A new **War clutch** card (off by default). In the last minutes of a war day (10 by default) it reads the War
  tab. When we are behind, it adds up what today's quick actions are worth with what you have: mount summons (mount keys), mount and pet
  merges (only with that category's "Lock ... with a top roll" ticked, because any unlocked, unequipped one may be used), and skill
  summons and upgrades. Only when that beats the gap with **Points to spare** (10%) does it do them; otherwise nothing is spent. Eggs,
  research and forging are never part of it. Each category says what it may use: the Mounts card (summon, merge, mount keys to keep),
  the Eggs card's PETS part (merge, next to "Lock pets with a top roll"), and the War clutch card itself (skills). **Only tell me, don't
  do it** sends a notification instead. It needs Clan war on for the war's calendar; turning the War clutch on turns Clan war on too.
  Done in this version: **mount summons** (Summon x1 on the Mounts popup, only at x1 with a blue button), **skill summons** (Summon x5
  on the Skills tab, only at x5 with a blue button), each one press at a time, never below the keys or tickets to keep, the summon result
  closed with one tap; and **pet merges**: one free Common pet at a time merged into your first equipped pet (never an egg, a locked or
  an equipped pet; the rarity buttons that pick a whole rarity are never pressed). Mount merges and skill upgrades are listed in the
  decision as "not known" and never counted or pressed yet: a mount merge was not tried live, and what one Upgrade All makes is unknown.
- **Fixed: Mounts could not open the Mounts popup.** The purple glow behind Home's mount tile made its outline look not black, so every
  Mounts run was refused ("the mount tile's left outline not seen"). The tile is now told by its outline being darker than both sides,
  and the empty slot (no mount equipped) is recognised too.
- **Fixed: a stop between Remove and Equip left you without a mount.** Pressing "I'm playing" (or Stop) while Anvil Aide swapped your
  mount or pets could stop it right after the Remove. Once something came off, the Equip is now always finished (within a minute or
  two), and only then does it stop.

## 0.6.7 - 2026-12-02

- **Fixed: Forge Upgrade left its last forged gear on the anvil.** When Anvil Aide stopped the game's Auto Forge itself (the crowns for
  the next tier were reached), it looked at the anvil before the game had put the kept items there, saw it empty and moved on. The
  last stack then stayed on the anvil while the upgrade ran. Now it watches the anvil for a few seconds after each run, and Forge
  Upgrade sorts any gear still waiting there before it finishes.

## 0.6.6 - 2026-12-02

- **Fixed: Forge Upgrade skipped forging behind a very large stack of gear.** A stack of kept items bigger than about 20 moved its front
  card past where Anvil Aide looked, so the stack was not recognised, the hammer count stayed hidden and forging for crowns was
  skipped ("the hammer count could not be read"). Stacks up to about twice that size are recognised now, sold or equipped item by
  item, and the forging goes on.

## 0.6.5 - 2026-12-02

- **New: keep a stock of eggs for the war's egg days.** On the Eggs card, **Keep a stock of eggs for the war's egg days** holds back
  **Hours of hatching to keep for each egg day** (24 by default) for every egg day still to come this week. A war egg day scores an egg
  when it is collected that day, so an empty slot only gets an egg from the stock above that, and slots stay empty until the stock is
  built up. The egg day running now is not kept for: its share is hatched. Anvil Aide counts the eggs in your Pets list by colour (it
  only scrolls the list) every 6 hours. The Dashboard's Eggs line shows the hours of hatching in stock, what is kept back for which war
  days, and why; the task's result says so too. It needs the clan war reading for the war's calendar; without it every egg day counts.

## 0.6.4 - 2026-12-02

- **Fixed: Forge Upgrade stopped at a stack of forged gear.** When the game's Auto Forge filled its stack of kept items and your stat
  card was more than 7 hours old, the forge upgrade stopped ("it cannot be decided yet") and moved on, leaving the gear unsold. Each
  round now starts with My stats, then the forge upgrade, so the card is fresh when the stack is sorted. With **Randomize task order**
  on, My stats still always runs before the forge upgrade.

## 0.6.3 - 2026-12-01

- **New: reserve a heavy research for the war's research days.** With the line-up on, **Reserve the highest-tier research for those
  days** (on by default) looks up to 3 days ahead and reserves the highest-tier node of your goals' trees (a tier V node scores
  +90,700 on day 2, a tier I node +920) that can be ready as the day begins. Research before it only starts when it ends in time;
  the reserved one is started by its latest start and kept unclaimed until the day begins. During the day the highest tier that
  ends before the day does goes next. A node's research time is read once from its panel (open and close only). The Dashboard and
  the Research page say what is reserved, for which day, what it scores and when it starts.
- Research times are now taken from the tree card's timer right after the start when the panel's time reads shorter (the panel's
  "18h 40m" was once read as "40m").

## 0.6.2 - 2026-11-30

- **Fixed: Eggs stalled once the last eggs were used.** With no egg left, the game opens nothing when an empty slot is tapped, and
  Anvil Aide reported "Egg flow stalled" every run. Worse, the stall stopped the run before the other slot's finished egg was
  hatched. Now Anvil Aide checks the Pets list: no egg there means "No eggs left to start" (looked at again in 6 hours), and the
  Ready! egg in the other slot is hatched as usual. A dead tap while the list still has an egg stays a stall.
- **New: line up research for the war's research days.** On the Research card, **Line up research for the war's research days** keeps
  a research that finishes shortly before a war day that scores finished research (days 2 and 5 today) unclaimed, and claims it as the
  day begins. It only waits when the next research would not be done before the day starts anyway, and never for more than a day.
  The days come from the clan war reading once it has read the days' objectives; until then, from **War days with research as an
  objective** (2, 5 by default). It needs the clan war reading for the war's calendar.
- The Research line on the Dashboard says which war day a finished research is kept for.
- **Fixed: Record caught no touches.** Every click in BlueStacks was ignored while recording, so each recording ended with "caught
  no touches". Anvil Aide reads the touch screen alone, and in that mode the touch reader leaves the device name off each line;
  those lines were skipped. They are read now, and so are touch screens that report each finger in every update (multi-touch
  protocol A). When a recording stops, the log says how many lines the touch reader sent and how many touches they made.

## 0.6.1 - 2026-11-28

- **New: choose which egg an empty slot gets.** On the Eggs card, under WHICH EGG: the egg the game offers (as before), the lowest
  egg first, or the rarest egg first. Anvil Aide picks the egg from the Pets list, which the game sorts rarest first, opens its popup
  and presses its Hatch. Lowest first suits war days when hatching eggs is an objective. **Only on the war egg days** keeps that
  order to those days and gives the slot the game's offer on the others.
- **New: line up the rarest egg for a war day.** With **Line up the rarest egg for the war's egg day** on, Anvil Aide starts your
  rarest egg early enough to be ready when the chosen war day starts. It keeps the egg unhatched until then, and hatches it as the
  day begins. Choose the days under **War days with eggs as an objective** (3 by default; "3, 5" for both of today's egg days). It
  needs the clan war reading to know the war's calendar; without it the Dashboard says so and nothing changes.
- The Eggs line on the Dashboard says which egg is being kept and for which war day.
- Safety is unchanged: the only new tap opens an egg's popup from the Pets list. Hatch is still pressed only when it reads Hatch,
  a popup that says the slots are full is closed with its X, and Skip and Slot +1 stay untouchable.

## 0.6.0 - 2026-11-28

- **New: the Teach tab, so you can show Anvil Aide what to do.** Name a routine and press **Record**, then play the steps in the
  game yourself. Anvil Aide only watches: it reads your touches and saves a picture from just before each one, and sends nothing.
  Press **Stop** and it drafts the routine. Each tap or slow swipe becomes a step with a picture of the button you touched and
  pictures of the screen you were on. Long presses, taps on buttons that spend, and screens it cannot recognise are left out, and
  it says why.
- **Rehearse, approve, then run.** **Rehearse** tries every step against its recorded picture with all the safety checks, and
  sends nothing. Only a rehearsed routine can be **Approved**, and changing anything afterwards (a step switched off, steps
  dragged into a new order) sends it back to draft. Taught routines run only when you press **Run** or **Run all**, never on a
  schedule. Each step waits for its own screen and checks its button's picture, the forbidden zones, pink gem marks and nearby
  words before every tap. A refused step stops the run, and the result is shown on its card.
- **Drag to order.** Drag the steps of a routine into the order you want, and drag the routines themselves: **Run all** runs
  the approved ones from top to bottom.
- **The free event tokens in the Shop (the one Shop exception, approved today).** A taught routine may open the Shop with its
  icon, scroll it slowly and tap the free event-token button at the bottom. That button must say Free or Collect and show no
  price and no pink gem. It then leaves by the Shop's red X. Nothing else in the Shop is ever tapped, and nothing else in Anvil
  Aide opens the Shop.
- **New: Teach this screen.** When Anvil Aide stops at a popup it does not know, the banner offers **Teach**. Pick the popup's
  close button on its saved picture and name it. Next time it closes that popup with that one tap, and touches nothing else on it.
  A popup with a price, a pink gem, or words such as Buy, Yes or Confirm near the button is never taught.
- Pink gems are still never spent: every taught tap goes through the same safety layer as everything else. Skip, pets
  Slot +1, research Cancel, AUTO OFF, chat, and Yes / Confirm / Buy are refused even if you tapped them while recording.
- Your routines and taught screens are saved in the data folder, so Export / import configuration carries them.

## 0.5.9 - 2026-11-27

- **Fixed: research stopped with "The Research button ... could not be verified (time read, cost not read)".** A short cost
  such as "1k" potions under the time on the blue Research button was not recognised on its own, so the research task asked for
  your attention instead of starting Forge Upgrade Cost III. When the cost alone cannot be read, Anvil Aide now reads the whole
  button ("20h 32m 1k") and takes the amount after the time, only when two readings agree and the time matches the one it read.

## 0.5.8 - 2026-11-27

- **Fixed: forging for crowns stopped after its third full stack.** The game fills its stack of kept items after about every
  run, and 0.5.7 sorts it and starts again. But it counted every full stack of the whole pass, so after three it stopped with
  "the game still did not forge after its stack of kept items was sorted 2 times", although each sort had worked. Now only
  refusals in a row count: a stack that is sorted and then forged again starts the count over.

## 0.5.7 - 2026-11-27

- **Fixed: the forge upgrade gave up when the stack of kept items was full.** The game ends its Auto Forge once that stack is full,
  and it will not forge again until the stack is sorted. If Anvil Aide tapped Start before it saw the stack, it reported "Start was
  tapped but the game did not show a running Auto Forge" and stopped. It now checks again, sorts the stack as usual and taps Start
  again (at most twice, then it says why it stopped).
- **Fixed: the crown balance in the top bar still could not be read at times** (76.6k at 18:08 and 18:14 today), so the forge
  upgrade skipped forging gear for crowns. When the usual readings do not agree, Anvil Aide now reads the balance a few more ways
  and votes again; a reading whose 1s and 7s do not match the printed digits still does not count.
- **Changed: progressing the forge comes first.** The forge upgrade no longer follows Auto forge gear's "Hammers to keep". It has
  its own "Hammers to keep" and "Hammers per run" settings, both 0 by default, so it may spend every hammer on crowns for the forge.
  Set them on its card if you ever want a reserve or a limit. When a pass of forging for crowns reaches its 15-minute limit with
  hammers left, it carries on in the next round instead of waiting 20 minutes. The result says which limit stopped a run.
- **New: filter the log by task.** The Log page has a **Show** list (Everything, each task, Rounds, Passive watch, App and
  device, Other) and a **Warnings and errors only** switch. Copy log copies only the lines shown. The log keeps 2,000 recent
  lines instead of 500, so a filter has more to show.

## 0.5.6 - 2026-11-27

- **Fixed: the crown balance read 77.1k as 11.1k.** Text recognition sometimes took the outlined 7s in the top bar for 1s, so the
  forge upgrade said "the crown balance in the top bar could not be read" (or reported 11.1k) and skipped forging gear for crowns.
  Anvil Aide now checks the shape of each printed 1 and 7 and ignores readings that do not match it.
- **Fixed: a big stack of kept items on the anvil was not recognised.** With about 18 kept items the stack's front card sits further
  left than before, so Anvil Aide did not see it, could not read the hammer count and skipped forging for crowns for hours. It now
  finds such a stack, opens it with a tap on its front card, sorts the items as usual, and then forges for the forge upgrade.

## 0.5.5 - 2026-11-25

- **New: Auto lock for mounts and pets.** Switch on "Lock mounts with a top roll" on the Dashboard's **Mounts** card, or
  "Lock pets with a top roll" on the **Eggs** card, and choose how high a roll must be: "in the top 10%" of its range by
  default, anything from 0.1% to 50%. During the scan, a mount or pet with a substat that high (for example +77.2%
  Critical Damage, the top 3.5% of 1..80%) is locked by pressing the padlock at the top right of its popup. Anvil Aide
  only ever locks: it presses the padlock only while it shows open, checks that it closed, and never unlocks anything.
- The scan's result lists what was locked and why ("Locked 2 mounts: [Rare] Dino +18.5% Lifesteal (top 7.9%) ..."),
  and the Mounts and Pets tables mark locked rows. Turning Auto lock on, or widening the share, scans again at once.

## 0.5.4 - 2026-11-25

- **Fixed: the Mounts popup is recognized when you cannot afford a summon.** With too few mount keys the Summon button turns
  grey, and Anvil Aide only knew the popup with a blue Summon. It waited for "the game" when you had left the popup open,
  and the mount scan gave up on the popup it had opened itself. Summon is still never pressed.
- When a round finds the game on a screen Anvil Aide does not know but that has a red X, it goes home by that X at once
  instead of waiting for the game to start.

## 0.5.3 - 2026-11-25

- **Fixed: the pet scan reads every pet once.** Scans read anywhere from 10 to 168 pets of the same list (168 counted rows twice,
  and the 24 of the last scan stopped early but looked complete). Rows of look-alike pets made a page's move look one row
  shorter or longer. The pet scan now measures its pages the way the mount scan does: when the rows look alike, it opens one
  pet that tells the possible moves apart. It also pages with a shorter, slower drag. A live capture of your whole pet list
  (71 pets, then the eggs) is read in full, with the end of the list confirmed, both with the new drag and with the old one.
- Changing your pets with Equip these pets walks the grid the same way, so it no longer misses a pet further down the list.

## 0.5.2 - 2026-11-25

- **Fixed: Research starts again.** The white time on the blue Research button ("7h 1m") was not read, so Anvil Aide refused
  to press Research on Hammer Offline Reward II every round. The button's time is now also read as white text on blue.
- **Fixed: the mount scan no longer drops a row of look-alike mounts.** A live capture of the whole grid (121 mounts) showed
  one page where identical Lv. 1 mounts could be one row apart: the scan settled on the wrong row and read 116. Only a
  different mount now rules a move out, and look-alike duplicates leave the decision to the drag's usual distance.

## 0.5.1 - 2026-11-25

- **Fixed: the mount scan reads every mount.** On a long mount list the scan stopped after about 65 mounts: rows of
  look-alike mounts made it think the list had not moved, or that it had reached the end. It now drags a shorter step,
  opens a tile to tell look-alike rows apart, and only stops once the list really stops moving.
- **Each task's settings are on its Dashboard card.** Click a task's name or its arrow to open the card and change that
  task's options right there, with **Save** and **Revert** on the card. Settings keeps the stat goals, notifications,
  rounds, safety and connection. Cards you leave open stay open next time, and Restart or Exit saves unsaved card edits.
- **The pet scan is part of the Eggs card.** Pets no longer has a card of its own: the Eggs card holds the pet scan
  switch, how often it runs, auto equip, the last scan's result and a **Scan pets now** button.
- **Long check box hints wrap** instead of running off the edge of the window.

## 0.5.0 - 2026-11-25

- **New: a Mounts tab finds the best mount for your build.** Like the Pets tab, it weighs every mount you own against
  your stat goals, your build (ranged or melee) and real strength, and shows the best one with its reasons, the next best
  choices and every mount read. The new **Mounts** task (once a day, or **Scan mounts now**) opens the Mounts popup from the
  home screen's mount tile and reads each mount's info popup. It never presses Summon (it spends mount keys), the x1
  toggle, the "i", the key +, Upgrade or the lock.
- **Equip this mount** swaps your mount in the game: the one you ride comes off, the recommended one goes on. It runs only
  when you press it, or after each scan if you switch on "Equip the best mount by itself after each scan" in the new
  **Settings > Mounts** section, which also switches the scan off or sets how often it runs.

## 0.4.9 - 2026-11-24

- **Pets of the new Ascension 3+ rarities are read.** A pet's popup that says Heroic, Infinite or Eternal used to count
  as unread, so the Pets task skipped that pet when it compared and equipped pets. Those three rarities are now
  recognised like Common to Ultimate, and a pet's level reads up to the new Lv. 150 cap.

## 0.4.8 - 2026-11-19

- **Fixed: a won dungeon fight no longer stops every round.** After a won fight the game shows the dungeon's name,
  "Complete", the reward and one blue Collect. Anvil Aide did not know this popup: the Dungeons task stopped on it and every
  later round failed with "the game did not start (the screen shows Unknown)". It now recognises it and takes the reward
  with one verified Collect, in the Dungeons task and at the start of any round that finds it on screen. Like the Defeat
  popup, it is only tapped when it has exactly one button, no close X, no pink gem and no words about buying or spending.

## 0.4.7 - 2026-11-19

- **Fixed: a melee weapon is recognised as melee.** The game labels only ranged weapons ("12.3m Damage (ranged)"); a melee
  weapon shows a plain "21.4m Damage". Anvil Aide expected a "(melee)" label, so a melee spear against your ranged bow was
  left for you with "the weapon type (ranged or melee) was not read on both items". An unlabelled weapon next to a ranged one
  is now read as melee, and your "another weapon kind" setting decides it (sell, or leave it for you). The "(ranged)" label is
  also looked for in every reading of the line, so a label cut off in one reading does not turn a bow into a melee weapon.

## 0.4.6 - 2026-11-19

- **Changed: the forge upgrade decides a forged-item popup that is already open.** With Auto forge gear switched off, a popup
  on screen at the start of a round used to be left for you, and it blocked the forge upgrade until you tapped it. When the
  forge upgrade's "forge gear for crowns" is on, it now decides that popup by the usual rules (equip or sell, or leave it for
  you when unsure). It does the same for each popup the game opens right after it, then the round goes on. With forging for
  crowns off, the popup is still left for you.

## 0.4.5 - 2026-11-19

- **Fixed: sorting the stack of kept gear no longer stops after the first piece.** After a piece is sold, the game opens the
  next one by itself. 0.4.4 expected the stack to come back first, so it stopped with "the game is not on Home (ForgedItem)" and
  waited two hours. Each popup the game opens is now decided where it is (equip or sell, as usual), and then the forge upgrade
  goes on to the Auto Forge run. The stack is tapped only after it has stayed on screen without a popup for a moment, so a tap
  meant for the stack never lands on the next popup's Sell button. A popup already open when the forge upgrade starts is decided
  first too. After Anvil Aide equips a piece, the rest of the stack is judged on that estimate instead of waiting for My stats.

## 0.4.4 - 2026-11-19

- **Fixed: the stack of kept gear on the anvil is sorted through.** With "Continue forging when target equipment is found" on, the
  game's Auto Forge stacks the gear it keeps on the anvil and stops when the stack is full. Anvil Aide did not recognise the stack, so
  the forge upgrade said "the hammer count could not be read" and stopped forging for crowns. It now taps the stack, decides each piece
  of gear as usual (equip or sell), reads the hammers again and carries on forging until the upgrade can start. It does this before an
  Auto Forge run and after every run, for both the forge upgrade and Auto forge gear.

## 0.4.3 - 2026-11-19

- **New: Randomize task order.** Settings > Safety has a new switch, off by default. When it is on, each round runs its due tasks
  in a new random order instead of the same order every time. My stats still runs before the tasks that need your stats (PvP, Pets,
  Auto forge gear and Clan), and the I'm playing pause, Stop and the random waits work as before.

## 0.4.2 - 2026-11-19

- **Fixed: the forge upgrade reads a grey Tier Up's red price.** "157k" in red on the grey button was missed, so Anvil Aide said
  the price was not read. It now reads red prices by their colour.
- **The forge upgrade forges for every empty tier block.** At 6 of 10 blocks with a 157k price it now aims for 157k x 4 (plus the
  crowns you keep) in one forging session, and still buys what the crowns cover if the hammer reserve stops it early.
- **Fixed: wrong hammer counts during Auto Forge.** Crown popups ("+120") and coins over the count under the anvil were read as
  numbers like 4, 39 or 12039. A count is now believed only when it is whole and in its usual place; a covered one is read again.

## 0.4.1 - 2026-11-19

- **Egg hatching and the pet scan are separate switches.** Settings has a new Pets and eggs section with "Hatch eggs" and "Scan my pets
  and recommend the best three": either one works without the other.
- **Stat goals moved to Settings.** They have their own Stat goals section, saved with the rest of your settings. The Pets tab shows the
  saved goals and its Edit goals button opens that section.
- **Ranged or melee.** Stat goals has a My build choice: Ranged, Melee, or Follow my weapon. It decides whether Ranged Damage or Melee
  Damage counts in the pet pick, the Gear tab's stat weights and gear comparisons.
- **The last forged item is easier to read.** The Gear tab's long paragraph is now one verdict line ("Equip it: about 10% tougher and 4%
  more damage"), the level change, a table of the stat changes grouped under Damage per second and Survivability (each stat once, gains in
  green and losses in red), one line of totals, and one short note that says each caveat once.
- **Which item did you keep?** When the Gear tab compares a forged item, press "I kept the new item" and your stats are recalculated with
  it at once, so the next item is compared with what you now wear without running My stats again. "I kept my old item" changes nothing,
  and pressing it afterwards puts your previous stats back.

## 0.4.0 - 2026-11-19

- **New Pets page: the best three of your pets.** Anvil Aide reads every pet you own, equipped and locked ones included (eggs are skipped), from each
  pet's info popup, and picks the three that suit you best.
- **Stat goals, in order.** List the stats you want with a target each, for example Critical Chance 100%, then Double Chance 100%, then Attack Speed
  400%. Earlier goals count more, nothing past a target counts, and real damage and survival count too, so a 20% Double Chance pet is not dropped for
  a 3% Critical Chance one. The page shows each goal before and after, and the next best sets.
- **Equip these pets.** One button removes the pets that are not in the best set and equips the new ones. It never presses Upgrade or Slot +1, and it
  only changes your pets when you press it, or after each scan if you switch on "Equip the best pets by itself after each scan".
- **Gear checks your goals.** Auto forge gear can keep a slightly weaker item that moves your goals, and sells a stronger one that would throw a goal
  stat away (switch: "Also use my goals when Auto forge gear decides to equip or sell").
- **Fixed:** pet tiles whose art is white in the middle are no longer missed on the Pets page.

## 0.3.23 - 2026-11-18

- **A full offline reward is collected.** With "only collect when full" on, the popup's "Collection time: 11h 40m
  (max)" wasn't read, because the "(max)" was taken for the time, so the reward was never collected. The time reads
  again, and "(max)" counts as full: the reward is collected at once and 11h 40m is remembered as the cap.
- **The forge panel stays recognised.** The table's new animated rows (Multiverse, Divine, Eternal) made the panel
  flicker between known and unknown, so the finished upgrade wasn't claimed and its X wasn't pressed. Each row is now
  read over a patch, not one pixel, so the panel is recognised every time.
- **Home's forge button shows when an upgrade is needed.** When Home shows "Forge Level 22" with no timer under it, no
  upgrade is running. Anvil Aide now sees that and runs the forge upgrade soon, at most once every 30 minutes. This
  reading taps nothing.
- **A red X leaves a screen Anvil Aide doesn't know.** On an unknown screen that shows the round red X (or a red X in
  the bottom bar), Anvil Aide presses that X once to get away. It checks first that the X is real and that no gem is
  near it. If the same X is still there afterwards, it stops and saves a picture. Nothing else on an unknown screen is
  ever pressed.
- The dungeon window is recognised while reward icons fly over it after a sweep, so it closes again.

## 0.3.22 - 2026-11-18

- **The forge panel is recognised again after the game's update.** The forging table now has thirteen tiers (Heroic,
  Infinite and Eternal are new) and scrolls, so its first rows are out of view. Anvil Aide looked for the old first rows,
  didn't find the panel, and stopped with "the forge panel did not open". It now finds the table wherever it is scrolled.
  A finished forge upgrade ("Complete") is claimed with its blue Upgrade button again. The gem checks are unchanged:
  Skip and anything with a gem are still never pressed.

## 0.3.21 - 2026-11-18

- **A lost dungeon fight no longer stops Anvil Aide.** When a dungeon fight was lost, the game showed a "Defeat" popup
  with one Okay button that Anvil Aide didn't recognise. It stopped there, and every round after that failed with "the
  game did not start" (from 19:44 on 2026-11-17). Anvil Aide now recognises that popup and closes it with one checked
  tap on Okay, both during the dungeon fight and when it finds the popup at the start of a round. A lost fight keeps
  its key. Nothing else on that screen is ever tapped.

## 0.3.20 - 2026-11-17

- **The clan war is read again.** Since Monday's new war (against Loki'sSea) Anvil Aide didn't recognise the War page,
  because the opponent's MVP badge covered part of the red half it checks. Every war check since Monday 05:54 said
  "No war is showing". The page is recognised again, and the war score, both clan tags and the time left read.
- Two-letter clan tags such as [QX] read correctly (they were read as "QXI"), and the opponent's score (1,401,618) reads,
  which the screen reader had missed.

## 0.3.19 - 2026-11-17

- **Clan ranks R5 are read.** The clan now has an R5 section (otter482 and RedHeron40271). The screen reader saw
  nothing in its "R5 2" heading and read the cards' "R5" as "RS", so those members had no rank in the Clan tab and the
  Discord report. Both now read as R5.
- **Names keep their capitals.** "PlumtArte" was mostly read as "plumtArte". When any reading of a name shows a
  capital letter with its own shape (like M), the name keeps it.
- Checked against the game on 2026-11-17: all 13 members, powers and last-active times read correctly.
  QuickArrow52741's 1.11b is the game's real number, and "ADOIIY" came only from older partial scans. Your own row
  still reads as "Corv058" from the member list, because this font's o and 0 look alike to the screen reader.

## 0.3.18 - 2026-11-17

- **Auto forge gear: choose damage per second or survivability.** Settings > Auto forge gear has a new "Equip for"
  choice: Both combined (as before), Damage per second, Survivability, or Either one. Each has its own minimum gain,
  and the most it may lose is now set separately for damage per second and for survivability. Your old single
  "Never lose more than" value carries over into both. An item that is better on both sides is still always equipped.
- **Tech tree nodes have names.** The Research page's node picker, the tree map and the research messages show each
  node's real name (for example "Forge Upgrade Cost II (forge:7:2)") from the game's tree layout, before Anvil Aide has
  ever opened that node. A name read from the node's own panel still wins.
- **Clan scans read the whole list again.** When the last member card sits flush on the tab bar the list just stops
  moving; Anvil Aide took that for a misread and marked every scan "the list was not read to its end", so the report
  kept old misread names. That stop now counts as the end of the list (the member count is still checked).
- **Discord clan report fits a phone.** The Status column is gone (red and green already say it), names are cut to 16
  characters, and the footer explains the colours.
- **Settings order.** The sections now run: AFK rewards, my stats, eggs (renamed from "Eggs, rewards and my stats");
  Forge upgrade; Auto forge gear; PvP; Dungeons; Clan; Notifications; This window; Rounds; Safety; Advanced connection;
  BlueStacks GPU.

## 0.3.17 - 2026-11-17

- **A finished research is claimed where the game shows it.** Tapping a tree card that says Complete opens the tree
  already scrolled to the finished node. Anvil Aide now claims that node right there, without scrolling. Before, it
  scrolled to the top of the tree first, fought the game's jump and could get stuck scrolling through the whole tree.
  It taps the node only when exactly one node on screen shows the green Complete label and it has stopped moving, and
  it still presses Complete only on a verified finished-research panel. Otherwise it searches the tree as before.

## 0.3.16 - 2026-11-16

- **New: collect the offline reward only when it is full** (for the achievements that count full offline rewards).
  Settings > Eggs, rewards and my stats has a new switch, "Only collect the offline reward when it is full" (off).
  With it on:
  - nothing collects the popup on the way any more; when the game shows it, it is closed with its X;
  - the Rewards task reads the collection time. Below the maximum (at least 4 hours, more with research) it closes the
    popup and comes back when it should be full;
  - at the maximum it watches the popup for about a minute. When the time stands still, the reward is full and Collect
    is pressed. Anvil Aide remembers that maximum, so the next time it comes back right when the reward is full;
  - when the time is still counting (research raised the maximum), it waits and looks again in 30 minutes.
- **Settings sections open and close.** Every section of the Settings page is now a heading you click to open or close
  it, with the number of settings inside. All sections start closed; "Open all" and "Close all" sit above them, and the
  sections you leave open stay open next time. A closed section with unsaved edits says "Unsaved changes", and Save
  opens any section that holds an invalid value.
- The offline reward's collection time at a whole hour ("4h 0m") now reads even when the screen reader sees the zero
  as the letter O.

## 0.3.15 - 2026-11-16

- The launcher checks for signed updates on a fresh start and activates a build after it starts successfully. Restart still relaunches the current build.

## 0.3.14 - 2026-11-16

- **New: Anvil Aide collects the clan war rewards.** After the war (on Mondays), when the War Rewards popup shows a blue
  Collect button, the Clan war task presses it once. Collecting is free. It presses only when all of this is true:
  - the popup says your clan won or lost the war (never "currently winning ... when the war ends");
  - the button is blue and reads just "Collect": no time, no number, no "Collect in";
  - there is no pink gem on or near it, and no second button or price beside it.
- Then the popup must say "Rewards collected!". If the button stays blue, Anvil Aide tries again an hour later, and stops
  after two presses for the war. If anything else shows up, it saves the screenshot to diagnostics, presses nothing more,
  and asks you to look.
- The summary and the War tab say what was collected ("Anvil Aide collected the rewards: 265 hammers, 260 tickets, ...")
  or why the rewards still wait.
- Settings > Clan has a new switch, "Collect the war rewards" (on). The grey "Collect in" button during the war is never
  pressed.
- The blue button after a war has not been seen live yet (the rewards were collected by hand this Monday). The first
  chance to see it is when the next war ends.

## 0.3.13 - 2026-11-16

- **Fixed: the game's "Update required!" page.** When Forge Master needs a new version, it shows a dark page with an
  Update button and a Support button. Anvil Aide did not know that page, so every round failed as "an unknown screen".
  Now it knows the page and taps nothing on it, neither Update nor Support:
  - the round pauses with "The game needs an update. Update Forge Master in BlueStacks, then press Resume.";
  - your phone gets that message once, and a picture of the page is saved to diagnostics;
  - it looks again every 30 minutes without counting failed rounds, and Resume looks at once;
  - once the game shows its home screen again, the message goes away and the rounds run as before.

## 0.3.12 - 2026-11-16

- **New on the War tab: the actions of every day.** The actions card now has arrows and a button for each day, so you can
  step through the days and plan ahead. It opens on today, and today's button is filled and says "today". Each day shows
  a tag (today, tomorrow, in 3 days, won, lost or over) and a line with its time left, when it starts, or who won it. This
  card replaces the old "Coming days" list.
- **Fixed: Mondays, after the war's last day.** From the reset on Sunday evening until the next war begins, the game shows
  the war's Final Result. Anvil Aide did not know that page and said "No war is showing". Now it reads it:
  - who won, the final war points ("13 : 0"), the tier points (+5) and when the next war begins;
  - the result of every day, and whether the rewards were collected.
  - The War tab shows "The war is over · your clan won · +5 tier points · next war in 13h 00m", and the war is read again
    when the next one begins. Anvil Aide still never presses Collect.
- **Fixed: Mondays, after the PvP season.** When the season has ended, the league page says "Season has ended!" where the
  Challenge button was. Anvil Aide did not know that page, so every PvP round failed overnight. Now it reads the league,
  goes back home and waits until the new season starts ("The PvP season has ended (Platinum League, rank 17, 77 stars), so
  there is no one to challenge.").

## 0.3.11 - 2026-11-15

- **New: a daily clan activity report in Discord.** Settings > Clan has three new fields:
  - "Post a daily activity report to Discord" switches it on;
  - "Clan report webhook" is the channel's webhook link (in Discord: channel settings > Integrations > Webhooks > Copy Webhook URL);
  - "Post the report at" is the hour, in your local time.
- Once a day at that hour, Anvil Aide scans the clan, then posts the Clan tab's table as text: member, role, power, last active
  and status. Inactive members come first and show in red, everyone else in green, and a line on top says how many members and
  how many are inactive.
  - When it can't scan in time (you're playing, Anvil Aide is stopped, or the game is closed), it waits up to three hours, then
    posts the last scan and says how old it is. A scan more than two days old is never posted.
  - A failed post is tried again every 15 minutes, up to four times a day.
- **"Post to Discord"** on the Clan tab sends the report at once. The Clan tab also shows when the daily report goes out and
  when it last did.
- The report goes only to that webhook. It is separate from the notification webhook, so your own alerts never reach the clan
  channel. The webhook is kept secret: it never appears in the log or on the phone page, and it is carried in your
  password-protected exports. Only a Discord webhook link is accepted, and the report can't ping anyone.

## 0.3.10 - 2026-11-15

- **Fixed: the War tab showed day 5 as today on day 6.** On the war's last day both scores start again at "0 : 0", and
  Anvil Aide could not read a lone "0". Every read of the War page failed from midnight UTC on, so the tab kept the day 5
  reading as if it were today.
  - The scores are now read side by side, and a lone number is read on its own.
  - When a read fails, the tab keeps the last reading but works out the day from the clock. It says "Day 5 ended ... by the
    clock it is day 6 now", and why the last try failed. A day that ended since then shows "over, not read yet" instead of
    a blank winner.
  - The tab now shows the war points as the game's War Results does ("war points 9 : 0"), next to the days won.
  - Day 6's page (two actions and an Attack button) is read without dragging it. The Attack button is never pressed.
- **Fixed: day 3's result stayed blank.** The game's "[HOLD] 1,330,568 vs 0" was not read: the text reader dropped that
  number. Each side's score is now read in its own colour, and a long number group by group between its commas.
- **Fixed: the clan scan read only 7 of 11 members.** It never scrolled the member list. It now drags the list slowly
  through the plain middle of the cards until it reaches the end. A drag is never a tap, so no member window opens. It then
  puts the pages together, so each member counts once, and members below the screen keep their rank (for example "R4").
  A scan that may have skipped someone, or read someone twice, is kept as partial, so nobody is ever shown as having left
  because of it.
- **Fixed: "unknown" last-active times.** The small grey "8h ago" read as "Bh ago", "4h" as "4b", "5h" as "Sh", and
  "11h ago" as just "ago". These slips are now repaired, and the line is also read as clean black-on-white text. When one
  scan still can't read someone's time, the Clan tab shows the last time an earlier scan saw them ("about 14h ago, earlier
  scan") instead of "unknown".

## 0.3.9 - 2026-11-14

- **Fixed: Dungeons stopped at the Ghost Town window.** After sweeping Hammer Thief, Anvil Aide opened Ghost Town, said it needed
  a capture of that window, and stopped. Its check for the dungeon window wanted a colourful picture, and Ghost Town's is a dark
  night sky. It now recognises the window by the layout every dungeon shares: where the white panel starts, the grey Reward bar,
  and the Sweep Last and Enter buttons. The picture can be any colour, so this should also cover Invasion and Zombie Rush, which
  haven't been captured yet. Ghost Town's reward (one amount beside a green ticket) is read too.
- **Fixed: Forge upgrade waited instead of forging gear for crowns.** At forge level 22 the Tier Up button was grey (too few
  crowns), but Anvil Aide couldn't read the red price on it. It only waited two hours at a time ("the upgrade button is grey (not
  enough crowns?)"). Now, when a grey Tier Up (or Start Upgrade) has the gold crown icon beside it, Anvil Aide forges gear even
  without the price:
  - it runs the game's Auto Forge for 3 minutes, then looks at the panel again;
  - when the button turns blue, it buys the block (or starts the upgrade) as before;
  - it stops at your "Hammers to keep", or after 6 runs in a row, then looks again in 20 minutes.
  - A grey button without a crown icon is never a reason to forge. The note says why, and a picture of the panel is saved.
- **Task notes on the Dashboard can be read in full.** Click a task's note to unfold it over as many lines as it needs (click
  again to fold it). The hover tooltip now wraps instead of running off the screen.

## 0.3.8 - 2026-11-11

- **Fixed: a finished research was not claimed.** In the game the claim button of a finished research reads "Complete" (not
  "Claim"), so Anvil Aide asked you to claim it by hand.
  - It now presses that button only when the panel shows a finished research: one blue "Complete" button in the middle, a full bar
    that reads "Complete", and no gem, price or time anywhere on them.
  - A research that is still running shows a time with Skip and Cancel; those are never pressed.
  - After the press it checks that the level went up, then starts the next research it can afford, in the same run.
- **A forged item left waiting on the anvil is opened.** When the game closed in the middle of an Auto Forge run, the kept item
  stayed on the anvil after the game reopened, and Auto forge gear skipped every round. Anvil Aide now opens it with one tap and
  decides it like any forged item (when Auto forge gear or Forge upgrade's "forge gear for crowns" is on).
- **A game that closes during an Auto Forge run ends the run quietly.** It used to raise an alert saying the forge might still be
  running. Now the log says the game closed and the run ended with it, and Anvil Aide reopens the game as usual. If its own
  interrupted run shows up again, it stops it.

## 0.3.7 - 2026-11-11

- **The game's info announcements are closed.** On 2026-11-11 a "Skin Giveaway!" popup with a single Okay button stopped every
  round for two hours, because Anvil Aide never taps a dialog it does not know.
  - It now recognises this kind of popup narrowly: a white panel with one blue Okay button, no X, no second button, no gem or
    currency icon, and no words about buying or spending. It taps Okay once and carries on.
  - Anything else stays untouched, and the round stops with an alert as before.
  - Each close is logged with the popup's title, and its picture is saved in diagnostics. The last few titles show on the Dashboard.
  - You can turn it off: Settings > Safety, "Close the game's announcements" (on by default).
- **Auto Forge runs no longer stop after about 150 hammers.** During a run the anvil's hammer count is often hidden by flashes,
  flying items and crown numbers. Anvil Aide now works out a safe estimate between readings, so the run continues. It still stops
  well before your "Hammers to keep" and your "Hammers per run".
  - Stopping is sturdier: Anvil Aide keeps trying the stop icon for up to a minute, and only says the run stopped when it saw the
    blue Auto button again. If it never does, it alerts you and does nothing else that round.
  - "Hammers per run" now goes up to 1,000,000.
- **The War tab reads all of today's actions.** The War page's list now scrolls with a slow drag through its rows (the rows are
  text, so nothing is pressed). Before, only the first 10 actions were read.
- **Phone access survives Restart.** A restart used to hand the old window's network port to the new one, so phone access stayed
  off until the app was closed and opened again. Anvil Aide now frees that port when it starts, and keeps retrying while the port
  is busy. The Phone page shows "Waiting for port ... (in use)" meanwhile.
- Building into a folder where Anvil Aide is running no longer fails on files that did not change.

## 0.3.6 - 2026-11-11

- **New: War tab** (after Clan). It summarises the clan war: both clans and the score, the day and its time left, today's
  actions with their points, Days & Results with each day's objectives, and what a win or a loss pays now.
  - It is filled by the new read-only task **Clan war** (off by default; switch it on on the Dashboard or in Settings > Clan).
    It opens the clan page's War tab, reads it, and always closes the page again through its X buttons. It never presses
    Collect, a member, chat or anything that spends gems.
  - It reads every 3 hours (Settings > Clan, "Read the war every") and again after the daily reset. A day already read is not
    read again while the opponent stays the same.
- **Auto forge gear uses the game's own Auto button.** Anvil Aide starts the game's Auto Forge with the popup's own settings
  (which it never changes), lets the game sell what you did not keep, and stops the run with the spinning icon when it reaches
  your hammer reserve or "Hammers per run". Kept items are decided as before. If the Auto button cannot be verified, it
  forges one hammer at a time as before.
- **Forge upgrade forges gear for crowns** (Settings > Forge upgrade, "Forge gear for crowns when an upgrade needs them", on by
  default). When a Tier Up costs more crowns than you have, it runs Auto Forge with the hammers above your reserve until you
  can pay, buys the block, starts the upgrade, and stops forging. Auto forge gear keeps its own schedule.
- **A clear upgrade is equipped, and the old item is sold.** A forged item that is better for survival or damage and worse at
  neither (the green verdict) is equipped even when the estimate's band is wide. After the Equip, the game swaps the cards;
  Anvil Aide checks that the swap matches and taps Sell on the replaced item. Queued forged items are each decided in turn.
  - Safety checks still come first: an unreadable card, a different primary stat, a lost skill line and similar doubts leave
    the item for you, and the card says why.
  - The game's power number is not used: Anvil Aide judges gear by its own combat estimate.
- **Fixed: a Quantum item's name was not read** (blue text on the white card), so the popup counted as not read completely
  and the item was left for you ("Not enough information"). Names are read on their own now, and a card is decided even
  without a name.
- **Easier gear card.** The last forged item now says in short lines what each stat change does to survivability and to damage
  per second, which stats have no effect and why, and the total. The compare table has DPS and Survival columns.
- **New: "i" info dots** on every Dashboard task. Click one for a one-sentence description of what the task does.
- **Switches respond to the keyboard and to accessibility tools.** Dashboard switches and the check boxes in Settings,
  Research and Phone react to any change, not only a mouse click.
- The app's own copy is `Anvil Aide.exe` in the project folder, and every build keeps it the latest version.

## 0.3.5 - 2026-11-06

- **New: BlueStacks runs on the NVIDIA GPU you choose** (Settings > BlueStacks GPU, default "RTX 3070", or Off). Running on
  a stronger primary card interfered with Knell crash testing, so every BlueStacks instance is pinned to one card.
  - Before each BlueStacks start, Anvil Aide sets Windows' per-app GPU choice for HD-Player.exe and HD-GLCheck.exe, the NVIDIA
    driver's "Preferred OpenGL GPU" for BlueStacks (NVIDIA OpenGL ignores the Windows choice), and keeps
    `bst.prefer_dedicated_gpu="1"` in bluestacks.conf (only while no BlueStacks is running).
  - It writes only what differs, never blocks a start (a problem is logged as a warning), and never stops, restarts or touches a
    running instance: it takes effect at that instance's next start. If no NVIDIA GPU matches, nothing is changed.
  - Settings shows the pin status, for example "NVIDIA GeForce RTX 3070 (Windows + OpenGL pinned)", or the part that is not pinned.
  - The setting is part of Export / import configuration (settings.json).

## 0.3.4 - 2026-11-06

- Clan activity reads ranks more carefully.
  - A rank section header it cannot read, or one that is not a rank, no longer gives its members the rank of the
    section above.
  - Headers OCR reads as "R2117" or "RI 217" are understood as R2 and R1.
- Clan activity no longer takes stray letters such as "Ih" for an age. Only a line that says "ago" is repaired.

## 0.3.3 - 2026-11-06

- **Fixed: Clan activity left the clan page open, and every chore stopped.** At 05:09 your clan had grown to 5 members and a
  red notification dot sat on the Missions tab. Anvil Aide did not recognise the page with the dot, refused to tap its red X, and
  every round failed on it for three hours.
  - The page is recognised with notification dots on its tabs.
  - A clan page Anvil Aide cannot fully read is still one it can always leave with the red X. It is never read as the
    member list.
- Clan activity reads rank sections ("R3 3/7"): members under a section get its rank. It also reads ages that OCR misreads
  ("lh ago" is 1h ago).

## 0.3.2 - 2026-11-05

- **New: a random wait after a timer ends** (Settings > Rounds). When an egg, research, the forge upgrade or a chore's next
  run comes due, Anvil Aide waits a random time between the two values you set (for example 1 to 5 minutes) before it acts,
  so it does not act at the same second every time. The daily reset gets the wait too. Off (0 and 0) unless you set it.
  Run now is never delayed, and neither are retries after a failure.
- **Forge Master closed? Anvil Aide opens it again.** If the game closes and BlueStacks shows its own home screen, Anvil Aide
  reopens Forge Master within about 15 seconds, as tapping its icon does. Before, the game stayed closed until the next timer.
  - It only does this when BlueStacks' home screen is in front, never over another app (such as another game in the same
    instance or the Play Store).
  - Never while "I'm playing" is on or the game is signed in on another device.
  - At most once every 5 minutes. If the game closes a fourth time within an hour, Anvil Aide stops reopening it and asks
    you to look (Resume clears it).
  - Right before it opens the game it checks again which app is in front, and it stands down if that changed. Stop cancels
    a pending reopen.
  - If you sit on BlueStacks' home screen for more than 10 seconds (for example to pick another game), it opens Forge Master.
    Use "I'm playing" for that.
  - It looks at which app is in front, not at the screen's shape: BlueStacks shows its home screen wide or upright.
- A round no longer opens Forge Master over another app in the same BlueStacks (such as We Are Warriors). Before, it did after
  45 seconds of a screen it did not know.
- **Fixed: Forge upgrade stopped with "no new block filled" after buying the last block it could afford.** On its first real
  run (22:04) it claimed Level 20 and bought 3 of the 10 new tier blocks. Then the next block's Tier Up button turned a darker
  grey than expected (too few crowns), and Anvil Aide did not recognise it. It now reads that button as "not enough crowns",
  confirms the block it just bought, and looks again in 2 hours without raising an alert.
- A "signed in on another device" screen is now also noticed between rounds: Anvil Aide pauses itself at once and never
  reconnects, as it already did during a round.

## 0.3.1 - 2026-11-05

- **Clan activity works now.** Anvil Aide opens your clan's Members tab, reads each member's name, rank, power and last
  active time ("Online", "2m ago", ...), and closes the clan page again with its X. Your own row always counts as active.
  - It only looks: it never taps a member (that opens Promote and Remove), the clan settings, the announcement, Rally or
    anything on the other tabs.
  - A list longer than one screen is read one screen only for now, and the scan says "first page only". Nobody is marked as
    gone from such a scan.
  - Clan activity is off until you switch it on (Settings > Clan).

## 0.3.0 - 2026-11-05

- **New: Forge upgrade** keeps the forge's own level going up (Settings > Forge upgrade; off by default). The dashboard's forge
  switch was meant for this, and it now has its own row.
  - When the upgrade timer ends, it claims the new level.
  - It buys the tier blocks with crowns, one block at a time, while your crowns stay at or above the amount you keep.
    A block is bought only when its price and your crown balance were read the same way at least twice and match the
    price printed on the button. The price counts one printed unit high (144k counts as 145k).
  - It starts the next upgrade and comes back when its timer ends.
  - It never presses Skip: Skip costs pink gems (and the button turns blue when you have enough of them, so its colour is
    never trusted). Anything it does not recognise gets no tap: it closes the panel and tells you.
  - If the game shows something unexpected after a press, it stops, keeps a picture and tells you. It never presses again
    on a guess.
- **New: Auto forge gear** forges with your spare hammers and keeps you strong (Settings > Auto forge gear; off by default).
  The old "Forge" row is now this one.
  - Every item is compared with the piece you wear: damage per second and survivability, from your last My stats read.
  - It equips an item only when you get at least 1% stronger overall and neither damage nor survivability drops more than
    10% (both adjustable). Everything else is sold.
  - It equips only when the item is stronger even at the cautious end of the estimate. A possible upgrade it cannot be sure
    of is left on screen for you.
  - Gloves and other damage items that are not the weapon count as a smaller share of your damage than the weapon.
  - It never equips an item that would lose a Skill Damage or Skill Cooldown line, because the estimate does not count them.
  - A weapon of the other type (melee for a ranged build, or the other way round) is sold, or left for you if you prefer.
  - When a card cannot be read, the game's own green/red arrow disagrees with what was read, or the comparison fails, it
    leaves the item on screen for you and stops. Every substat line is read several times; a line that does not read the
    same way, or a value outside the game's roll range, also leaves the item for you.
  - It decides only with a My stats read that matches the power shown in the game and is no older than My stats' refresh
    time plus one hour.
  - While an item waits for you, the banner says so, you get one notification per item, and BlueStacks is not closed.
  - Stop, I'm playing, or switching it off ends a forging run after the current item.
  - It keeps 100 hammers, uses at most 100 per run and runs every 30 minutes (all adjustable).
  - After it equips something, My stats reads your new gear before it forges again.
  - The game's own Auto Forge is no longer started by Anvil Aide. Comparing an item you forged yourself still works as before.
- Rounds now run in this order: rewards, research, eggs, forge upgrade, my stats, dungeons, PvP, auto forge gear, clan.
- Settings: number boxes accept 500,000, 500 000, 500k and 1.5m. An unclear entry such as 500.000 is refused with a message
  (before, "500,000" was saved as 500). A chore switched on in Settings now runs at once.
- Fixed: the forge timer on the home screen could be misread (Windows OCR read the 5 of "5h 50m" as an s, so the timer
  looked like 50 minutes).
- Stat roll ranges: the "Sub stats and Builds" guide lists the same 13 maximums as Anvil Aide's table.

## 0.2.2 - 2026-11-05

- **Fixed: Run now on My stats reads your stats again.** Before, it answered "fresh, read 4h ago" when the last read was under 6 hours old. Run now (desktop or phone) now always reads afresh.
- **My stats notices new gear by itself.** When the power under your name on the home screen differs from the last stats read, My stats is read again: at once at the start of a round, or a few minutes after the change during passive watching, so a person still playing is not interrupted. One power value asks only once, so a misread cannot make it repeat.

## 0.2.1 - 2026-11-05

- **Fixed: Anvil Aide no longer gets stuck after a server maintenance.**
  - After the reconnect, the game shows the Offline Reward popup over a black screen. Anvil Aide did not recognise it and
    stopped tapping for hours. It now collects and closes the popup.
  - The game's maintenance "Notice" popups are now acknowledged: "taking down the servers for maintenance", "the
    following servers have been merged". Until now they blocked every round.
    - The single Okay button is located and read before it is tapped.
    - Only maintenance wording counts. Notices about the account, updates, the shop, spending or gems are never tapped.
    - A notice saying the account is logged in on another device pauses Anvil Aide instead.
- **Calmer during server maintenance.** While the game shows "Servers under maintenance! Please come back later",
  Anvil Aide taps "Tap to reconnect" once every 10 minutes. The status shows "Servers under maintenance" instead of a
  growing list of failed rounds.

## 0.2.0 - 2026-11-05

- First automated build: Anvil Aide now plays the routine parts of Forge Master in BlueStacks through one safety gate that never spends pink gems.
- Chores:
  - **Eggs:** hatch ready eggs and start the next egg in both slots.
  - **Research:** claim finished research, then start the next node in one of three modes per tree. Focus drives one node to max; Sweep brings every node to 1/x, then 2/x; First available takes the first startable node. Tree scrolling is measured frame by frame, so it cannot drift.
  - **Offline rewards:** collected whenever the popup shows.
  - **My stats:** reads the home "i" profile and the fairy.
  - **PvP scan:** win chance for each of the five opponents, with expected stars and a recommendation. Optional auto-fight (off by default) spends spare tickets on safe fights only.
  - **Forge:** compares a forged item with the equipped one (DPS and survivability change, an estimate).
  - **Dungeons:** Sweep Last or progress per dungeon (off by default).
  - **Clan activity:** tracking (needs a captured member list).
- Scheduler and rounds: timers are remembered across restarts. The daily reset is 19:00 Eastern. Failed tasks back off. An "I'm playing" pause is available, and the app pauses itself when the game is signed in on another device.
- Close BlueStacks between rounds (optional): only the chosen instance is closed, through BlueStacks' own exit dialog. It is reopened automatically when the next timer is due.
- Phone access (optional, home Wi-Fi): PIN pairing, status and timers, Run now, I'm playing, task switches, PvP odds, gear comparison, stat roll ranges, clan report, the live screen and the log.
- Desktop window:
  - Dashboard, Research, PvP, Gear (with stat weights, fairy advisor and roll ranges), Clan (CSV export), Phone, Settings (first-run instance picker and connection check) and Log pages.
  - Tray icon, light and dark themes.
  - The standard Restart, Changelog and Export / import buttons.
- Notifications (optional) through ntfy or a Discord webhook.
- Validated live in the game:
  - eggs, research reading, offline rewards, stats, the PvP scan and auto-fight (3 wins), the item comparison, the tree survey (50 nodes, no unread labels), closing and reopening the instance, and the phone API.
  - Fixed during that run: egg timers over an hour lost their hour; collecting a reward could stop on the coin animation; PvP stopped after the first fight; and BlueStacks' second exit dialog was not recognised.

## 0.1.0 - 2026-11-05

- Foundation preview, not released: this build has no installer and no automation yet.
- Project skeleton: Roslyn build against .NET Framework 4.8, a minimal window with a visible Restart button, Export / import configuration, this changelog, single-instance launch, `--version` and `--changelog`.
- Device layer: reads BlueStacks' `bluestacks.conf` (instances, ports, ADB switch), talks to the instance through BlueStacks' own adb on a private adb server, and takes screenshots (raw `screencap`, PNG fallback). Read-only: the window's **Check connection** button takes one screenshot and sends no taps.
- Vision layer: 1080x1920 frame normalisation, colour predicates, template matching, Windows OCR, number/timer/stat parsing and vertical frame registration for accurate scrolling.
- Offline tests against real captures (no emulator input).
