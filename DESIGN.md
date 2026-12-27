# Anvil Aide — design

Status: v0.1 design, 2026-11-05. Owner: the owner (`curtner04`). Code AA. Replaces the retired FM app.
Read with `AGENTS.md` (rules) and `SCREENS.md` (coordinates). Research notes: `research\r-*.md`.

## 1. Goals (the owner's requests)
1. Keep both pet eggs hatching and tech research always running.
2. Research modes (per tree, chosen by the user):
   - **Focus node** – pick a node and drive it until maxed.
   - **Level sweep** – in a tree, research the first node at the tree's lowest level, so every node
     reaches 1/5 before any reaches 2/5, then 3/5, and so on.
   - **First available** – in a tree, upgrade the first node (top→bottom, left→right) that can
     still be upgraded.
   Accurate tree scrolling is the #1 pain point of the old app; see §6.
3. Optional **close BlueStacks between rounds**: once research is started and eggs are hatching,
   close the selected instance, remember every timer, and optionally reopen it when the earliest
   timer is due, collect, start the next round, close again.
4. **PvP odds**: compare own stats (home "i") with each opponent's profile (both need scrolling)
   and estimate the win probability; recommend the best opponent.
5. **Dungeons**: per dungeon choose Off / Sweep last / Progress (try the next difficulty, fall back
   to sweeping when an attempt fails).
6. **Clan activity**: record clan mates' last-active times so leadership can spot inactive players.
7. **Phone access** to the app's functions.
8. **Shareable** with clan mates (public download, works on their PCs and BlueStacks setups).
9. The owner's standards: Restart button, version + dated changelog, export/import configuration,
   installer through the 4 AM queue, App Management entry.

Extra features (proposed, all optional and off by default unless noted):
- Offline-reward collection (on by default) — the popup shows on every game start anyway.
- Daily-reset awareness (00:00 UTC = 19:00 Eastern): use dungeon keys / PvP tickets before they
  are wasted; reminders on the phone.
- PvP auto-pick: spend remaining tickets on the best expected-stars opponent before reset.
- Skills chore: Upgrade All, and summon skills with surplus green tickets above a reserve.
- Hammers: Auto forge gear (0.3.0, section 19) forges with the hammers above a reserve and keeps only real upgrades
  (the owner had 20,696 unspent; he may be saving them for clan-war forging day, hence the reserve and off by default).
- "I'm playing" pause from the phone so AA never kicks the owner's iPhone session.
- Stat history (power, damage, health) and a PvP fight log for odds calibration.
- Odds from screenshots: upload an iPhone/any profile screenshot to the phone page; OCR the stat
  text (layout-independent) and compute odds — usable by clan mates without BlueStacks.
- Diagnostics: every unknown screen is saved (capped) so failures are explainable.

Non-goals: spending gems (never), buying anything, chat, joining/leaving clans, kicking members.

## 2. Platform decisions
- C# (Roslyn 4.14, `-langversion:latest`) on .NET Framework 4.8, x64, single WPF exe
  `Anvil Aide.exe`. .NET 4.8 is inbox on Windows 10/11, so clan mates need nothing else.
- Device control over ADB using BlueStacks' bundled `HD-Adb.exe` (located from the registry /
  `C:\Program Files\BlueStacks_nxt`), on its own adb server port (`-P 5038`) so it never fights other
  adb users. Instance + port discovered from `C:\ProgramData\BlueStacks_nxt\bluestacks.conf`
  (`bst.instance.<id>.display_name`, `status.adb_port` preferred over `adb_port`,
  `bst.enable_adb_access`).
- Screen capture: `adb exec-out screencap` (raw, no `-p`): 12–16 byte header (w,h,format[,colorspace])
  then RGBA. Fall back to `-p` PNG if raw parsing fails. Normalise every frame to the 1080×1920
  reference (scale if the user's portrait resolution differs but is 9:16; refuse other aspect
  ratios with a clear setup message).
- Input: `input tap|swipe|keyevent` via a persistent `adb shell` (stdin) when possible.
- OCR: Windows.Media.Ocr (verified: 7–34 ms per crop, excellent on stat lines/timers/names).
  Tree level labels use glyph-template matching instead (OCR reads "0/5" as "015").
- Vision: pure C# (no OpenCV): pixel predicates, NCC/SAD template matching on grey crops,
  vertical frame registration.
- Persistence: `%LOCALAPPDATA%\Anvil Aide\data\` — `settings.json`, `state.json` (deadlines,
  tree maps, counters), `history\` (stats, pvp-fights.jsonl, clan snapshots), `diagnostics\`
  (capped 200 files). Atomic writes (write temp + `File.Replace`).
- Phone: built-in HTTP server (raw `TcpListener`, no admin URL ACL) serving an embedded mobile
  web app + JSON API on the LAN, paired by PIN. Away from home: Tailscale (documented). Push:
  optional ntfy.sh topic and/or Discord webhook.

## 3. Architecture
One process. One **Engine** thread owns the device and executes one action at a time.
UI (WPF dispatcher) and the web server never touch the device; they read an immutable
`StatusSnapshot` and post `Command`s to the engine's queue.

```
src/
  Core/      Polyfills, Json, AtomicFile, Log, Clock(IClock), Settings, StateStore, Paths
  Device/    BlueStacksConfig, BlueStacksInstance (start/detect/close), BlueStacksGpuPin + NvApi (GPU pin), AdbClient, IDevice,
             AdbDevice, FakeDevice (tests: scripted frames)
  Vision/    Frame (BGRA, crop, scale, normalise), Px predicates, TemplateMatcher, Ocr (IOcr,
             WindowsOcr), LabelReader (n/5, Max), Parse (numbers/timers/stats), Registration
  Game/      ScreenId + ScreenClassifier, Catalog (regions/targets/forbidden per screen),
             SafeInput, Navigator, Readers (Home, Profile, Pets, TechRoot, TechPanel, Dungeons,
             Pvp, Clan, Result), TreeMap + TreeNavigator
  Tasks/     ITask, EggTask, ResearchTask, RewardTask, DungeonTask, PvpTask, ClanTask,
             SkillsTask, ForgeTask
  Engine/    Engine (loop, command queue), Scheduler (deadlines, rounds, open/close instance),
             StatusSnapshot, Commands, Notifier (ntfy/Discord)
  Combat/    Fighter, Simulator (10 Hz), Odds (Monte Carlo + sensitivity), PvpLog
  Remote/    HttpServer, Api, Pairing, web/ (index.html, app.js, app.css, manifest) embedded
  App/       Program, AppIdentity, Release, MainWindow.xaml (embedded), Window*.cs (UI logic)
tests/       Tests.cs (+ partials per area), Run-Tests.ps1, fixtures → research\captures etc.
```
Namespaces `AnvilAide.<Folder>`. Shared code from `C:\dev\App Maintenance\shared\csharp`
(AppRestart, SingleInstance, ConfigurationTransfer, ReleaseNotes, ReleaseAttributes) is linked at
build time (see Storage Lens `Build.ps1`), with `AppShared.AppIdentity` defined in `src\App\AppIdentity.cs`.

### 3.1 Key contracts (keep these signatures stable)
```csharp
// Vision
sealed class Frame { int Width, Height; byte[] Bgra; // 1080x1920 after Normalise
  static Frame FromPng(string path); static Frame FromRaw(byte[] raw);
  Frame Crop(Rect r); Frame Scale(int factor); (byte r,byte g,byte b) Px(int x,int y);
  void SavePng(string path); }
interface IOcr { OcrLine[] Read(Frame f, Rect r, int upscale = 2); }   // lines with text + rect (frame coords)
static class Parse { bool TryAmount(string s, out double v); bool TryDuration(string s, out TimeSpan t);
  bool TryStatLine(string s, out string stat, out double pct); bool TryFraction(string s, out int a, out int b); }
static class Registration { ShiftResult VerticalShift(Frame before, Frame after, Rect viewport,
  int predicted, int window); }        // ShiftResult { int Shift; double Error; double Margin; bool Confident; }
// Device
interface IDevice { Frame Capture(); void Tap(int x,int y); void Swipe(int x1,int y1,int x2,int y2,int ms);
  void Key(int code); string Shell(string cmd); bool IsGameForeground(); void LaunchGame(); }
// Game
enum ScreenId { Unknown, Landscape, Loading, Home, OfflineReward, OwnProfile, OpponentProfile,
  PvpLeague, ChooseOpponent, PvpBattle, PvpResult, Skills, Pets, PetReady, PetReveal, TechRoot,
  TechTree, TechPanel, Dungeons, DungeonModal, DungeonBattle, DungeonResult, ForgePanel, ForgedItem,
  AutoForge, ClanJoin, ClanMembers, ClanMemberPopup, Shop, Maintenance, ConnectionLost,
  LoggedInElsewhere, Ad, FairyPopup, FairyChooser, ProgressPass, ForgeUpgrade, ClanOtherTab, AutoRunning,
  ClanWar, WarResults, WarDay, WarRewards, Announcement }   // new members only at the end
sealed class ScreenClassifier { Classification Classify(Frame f); } // { ScreenId Id; double Confidence; string Why; }
sealed class SafeInput { InputResult Tap(Target t, ScreenId expected); InputResult Swipe(Corridor c, ...); }
```

## 4. Safety model (gem-proof by construction)
- `SafeInput` is the only code holding an `IDevice` reference with input rights; tasks get
  `SafeInput` + a read-only capture function.
- A tap is requested as a named `Target` from `Catalog` (e.g. `Pets.LeftSlot`, `TechPanel.Research`,
  `Dungeon.SweepLast`), never raw coordinates from task logic. Each Target declares the screen it
  belongs to, its rect, and a verifier (text/template/colour) that must pass on a FRESH frame.
- Before every tap: capture → classify. Proceed only if `screen == expected` (confidence above
  threshold), the target verifier passes, the rect does not intersect that screen's FORBIDDEN zones,
  and the pink-gem detector finds no gem mark in the target rect + 12 px margin (except Targets
  explicitly declared gem-adjacent-safe because the gem mark is a balance counter far away — never
  the target itself).
- Forbidden screens (Shop, purchase/confirm dialogs, Unknown) allow no taps at all, except the
  verified close X of a known popup, and (0.3.23, the owner 2026-11-18) the red X of a screen that is still
  Unknown on the fresh frame: `SafeInput.TapCloseX`, used only by the navigator, once per screen (the
  same X still there stops the walk), the round red button with its white cross or the red X in a nav
  slot, no gem mark near it, the frame saved as `redx-exit`. A round's start-up (`PrepareGame`) that
  finds the game in front on an Unknown screen showing such an X (0.5.4) goes straight on to the walk
  home, which leaves it by that X, instead of waiting out the start-up timer.
- Screens whose one action button shares its place with a gem button are split in two. The forge
  level panel is `ForgeUpgrade` only when its LOCATED bottom button is blue, reads Tier Up, Start
  Upgrade or Upgrade (OCR) and the whole upgrade section is free of pink gem marks. Skip, which is
  grey or **blue** depending on the gem balance, always leaves it `ForgePanel` (Close only, Skip
  zone forbidden). The action target (`Catalog.ForgeUpgrade.ActionAt`, guard `forge-upgrade`)
  re-locates the button on the fresh frame and re-checks colour, words and gems before the tap.
- Masks: pulsing notification dots are masked; there is no two-frame pixel-identity requirement
  (that caused the old app's 56 false stops). After a tap, verify the expected transition within a
  timeout instead.
- Refusals are not latched forever: the task pauses with reason + saved frame and the scheduler
  retries with backoff; three consecutive gem-risk refusals disable that task until the user
  presses Resume (one click, desktop or phone).
- Dry-run mode logs intended taps without sending them (used by tests and "Test this task" button).

## 5. Navigation
`Navigator.GoTo(ScreenId)` from any known screen: close popups via verified close X, use the bottom
nav, then tabs. Recognised blockers:
- OfflineReward → collect (if enabled) then close. This also applies over a black backdrop after a reconnect.
  With "Only collect when full" (0.3.16) no walk collects it: the popup is only closed with its X, and the Rewards task
  alone decides. It reads the collection time; below the cap (the learned cap, never less than the base 4h) it closes
  the popup and comes back when it should be full. At or past the cap it watches the popup for 70 s (above one hour the
  popup shows only hours and minutes): a time that stood still (and totals that did not grow) is full, so Collect is
  pressed and the cap is learned (Knowledge.OfflineReward, saved in knowledge.json). A time still counting is not full;
  a learned cap it passed is forgotten (research raised it) and it is looked at again in 30 min.
  A time the game marks "(max)" (0.3.23) is full without the watch: Collect at once, and that time is the cap.
- Announcement (an info popup of the game, section 24) → one verified tap on its Okay, wherever it sits (over Home, the forged-item
  popup, any screen), then carry on. Never twice in a round; off by Settings > Safety.
- A maintenance announcement or "Notice" with one Okay → acknowledge it, each different one once. If it stays up, it is
  Maintenance → back off 30 min.
- ConnectionLost → "Tap to reconnect" after 60 s. When it is the dark "Servers under maintenance" screen, tap at most
  once every 10 min, with a quiet status and no failure count (see SCREENS "Server maintenance").
- LoggedInElsewhere → stop and pause
(do NOT reconnect: it would kick the phone); Landscape (launcher/Play) → launch game via
`monkey -p com.hariwn.legendofcivilizations -c android.intent.category.LAUNCHER 1`.
Between rounds (0.3.2): when the passive watch sees the launcher for 10 s and BlueStacks' launcher has the focus
(`SafeInput.ForegroundApp`, read only), the engine starts a round now and PrepareGame opens the game (the owner, 2026-11-05: "If
this ever happens just click Forge Master to reopen"). Not over another app (a second game in the same instance, the Play
Store), never during "I'm playing" or a "signed in elsewhere" hold, at most once per 5 minutes; a fourth close within an hour is
Attention ("keeps closing"), cleared by Resume. The watch sets its own `reopenRound` request (not `forceRound`): Stop clears it,
a stopped engine ignores it and it goes stale after 30 s. The round re-reads the foreground app (`IDevice.ForegroundPackage`, a
first-class read like `IsGameForeground`, so the audits that treat any shell command as a violation stay strict) right before the launch and ends quietly when the launcher is no
longer in front (the count is given back). Dry run only logs. The passive watch also turns a trusted LoggedInElsewhere frame
into the same hold a round would. Known trade-off: a person who sits on BlueStacks' home screen for 10 s gets Forge Master
opened; "I'm playing" is the way out. The home screen can be wide (Landscape) or portrait (Unknown), so both the watch and
PrepareGame let the app in front decide: the launcher in front opens the game at once; the game itself in front (an unknown
screen) is waited out; another app in front is never covered (a scheduled round ends with "BlueStacks shows another app");
only when the focus cannot be read does the old rule (Landscape, or Unknown for 45 s) apply. While the game or another app stays in
front, or the focus cannot be read, PrepareGame reads the focus every 8 s (and once more when the 45 s rule comes due), not on every
2-second look, and a pause or stop that arrives during the read wins over the launch. GoHome's Landscape blocker (the game went away
mid-round) follows the same rule. "A launcher" is a known home screen package (BlueStacks 5's `com.uncube.launcher3`,
`com.bluestacks.launcher`, AOSP, Pixel) or a package whose last part is `launcher`/`launcher2`/`launcher3`, never an app that merely
has the word in its name.
The forge level panel's height follows its content, so the Navigator closes `ForgePanel` and `ForgeUpgrade` with the close
button the classifier measured on that frame (`Classification.CloseY`), not with one fixed position.
Waits are condition-based (poll classify every 300 ms up to a timeout), never fixed sleeps alone.

## 6. Tech tree navigation (the hard part)
Facts (measured 2026-11-04): content moves 473–496 px for a 400 px / 2000 ms drag and 685–712 px for
400 px / 600 ms; node rows repeat every ≈206 px, so naive image matching can alias by one row.

Algorithm:
1. **Root check first.** On Tech Tree root, read each card's text. "x% (1d 17h)" in a card = that
   tree is researching with that remaining time → deadline; nothing else to do until then.
   "(Complete)" or a red badge = claim needed.
2. **Anchor at top.** Inside a tree, drag down (towards top) in the corridor x=930 until two
   consecutive registrations measure |shift| ≤ 2 px → scroll offset := 0.
3. **Measured steps.** Each step drags 400 px over 2000 ms in the corridor. Predict the shift from
   a per-device calibration (median of recent measured shifts, initial 485), then
   `Registration.VerticalShift(before, after, viewport, predicted, window=±95)` — window < half
   the row pitch kills aliasing. Accept only Confident results (Error low AND Margin over the
   runner-up). Otherwise re-anchor at the top and redo. Offset += shift. Bottom reached when the
   measured shift < 25% of predicted.
4. **Node detection.** Find node circles in the viewport (ring/outline template + fill colour),
   convert to content coordinates `(x, yScreen + offset)`, snap to rows/columns, read the level
   label (LabelReader: 0/5…5/5, 0/1, 1/1, Max, plus "complete"/badge state).
5. **TreeMap** per tree (persisted): nodes with id `tree:row:col`, content position, level, max,
   name (learned from the panel title the first time a node is opened; optional "Learn names" scan; until then
   `TechTreeNames` gives the game's own name from its tree layout, 0.3.18, display only),
   locked flag. Tree order = row then column.
6. **Go to node**: from the anchor, step until the node's content y is inside the safe band
   (y 300..1450 on screen), then tap its *measured* screen position, open the panel, and verify the
   panel title (and level) match before acting. Mismatch → re-anchor, rescan once, then pause.
7. **Mode selection**
   - Focus: target id; done when level == max (then hold with "Focus node maxed — pick another").
   - Level sweep: among non-locked nodes, L = min level; pick the first node in tree order with
     level == L (and < max).
   - First available: first node in tree order with level < max and not locked.
   A node is *locked* when its panel's research button is disabled and the status line does not
   say another research is running (store the status text for review).
8. **Start**: panel must show the blue research button with clock + red potion icon + readable
   cost ≤ balance and NO gem icon. After tapping, confirm via panel status or root card timer.
9. **Claim**: node with Complete state (red dot + green "Complete" label in the tree, or the root card) → open its panel → tap
   `TechPanel.Claim`, verified as the live finished panel (SCREENS.md "Tech node panel": full blue bar reading Complete, ONE centred blue
   button reading Complete / Claim / Collect, no gem, no time, no Skip/Cancel pair) → confirm: the panel's level went up (1/5 → 2/5), or a
   Research button replaced Complete, or the panel closed and the node lost its badge. A Skip/Cancel panel or an unreadable one afterwards is not
   confirmation (Attention). The run then goes on in the same pass: close the panel, re-read the root, choose and start the next research.
   Finding the node (0.3.17): the game opens a tree whose card says Complete already scrolled to the finished node, so `ClaimOnScreen` looks
   first, with no drag: exactly one node with the green Complete label inside the safe band, at the same place in two looks in a row, is tapped
   there. Otherwise (none, two, or still moving) the stored map's node is brought on screen, else the tree is surveyed.

## 7. Eggs
Pets tab: read every slot label (two slots, or three once the third is unlocked: 0.6.19 tells the layout from the lamps over
the slots, `Readers.EggSlotCount`, and taps `Catalog.Pets.Slot(i, n)` only on a row of that size; an unknown row is never
tapped). Timer → deadline (per slot). "Ready!" → tap slot → handle the
popup (choose Hatch, never anything gem-priced) → reveal screen (wait until stable, one tap at
(540,960)) → slot "Empty" → tap slot → start an egg (Hatch) if an egg is available; if no eggs,
record "No eggs" and set a long recheck. Never touch Slot +1. With no egg left the game opens no popup at all: when the tap
leaves a trusted Pets tab and the Pets list has no egg (`EggTask.FirstEgg` finds none), that is "No eggs", not a stall, and
the run goes on to hatch a Ready! egg in the other slot. With an egg in the list, a dead tap is still "Egg flow stalled".

Since 0.6.1 (§33) an empty slot can instead get the lowest or the rarest egg, picked from the Pets list, and the rarest egg can be
lined up for a chosen war day.

## 8. Scheduler & rounds (close/reopen BlueStacks)
Deadlines: eggL, eggR, research, offlineCap (collection age), dailyReset (00:00 UTC), clanScan,
pvp, skills, forge. Each deadline stores the observed timer, observation time and source.
**Start**: opening the app never starts the engine (the owner, 2026-12-23: he may be playing in BlueStacks; the "Start automatically" option is
gone and an old settings file's `AutoStart` is ignored). Only Start does, on the PC or the phone, or a Restart pressed while it was running
(`RestartResume`). Start also asks for a fresh read of My stats, however new the card is (`EngineHost.AskForStats`); the request stays until a
read succeeds.
A **round** starts when any enabled deadline is due (or Run now):
1. Ensure instance running (`HD-Player.exe --instance <id>`), ADB connected, game foreground; wait
   for Home (handle Offline Reward popup).
2. Run due tasks in priority (`TaskIds.Priority`): own stat card (My stats) → war clutch → rallies → forge upgrade → rewards →
   research claim/start → eggs → pets → mounts → dungeons (after reset, grace 2 min) → PvP → auto forge
   gear → clan scan. (Wave 4: My stats runs before PvP and Auto forge gear because both need a
   fresh own card. The owner, 2026-12-23: My stats is "always the number one priority", so it goes ahead of the war clutch and the rallies
   too; it takes about a minute. 2026-12-02: "My Stats > Forge Upgrade" lead the rest, because the forge upgrade's Auto Forge
   decides the game's stack of kept items on the card, and a card older than `OwnCard.RefreshHours` + 1 stopped it at the stack
   with the gear unsold, live 2026-12-02 08:39.) **Randomize task order** (0.4.3; Settings > Safety, `Automation.RandomizeTaskOrder`, off by default):
   `Scheduler.DueTasks` returns the due tasks shuffled afresh each round (`Engine.TaskOrder.Shuffle`, its own random source
   `Scheduler.OrderRandom`), always with My stats first (`TaskOrder.AlwaysFirst`; before 0.6.23 only ahead of the tasks that read the card). A task the round
   adds itself goes to a random place behind it, and My stats after a power change goes first (`TaskOrder.Insert`); off, it takes its priority place as before. The dashboard rows, the "I'm
   playing" pause, Stop and the random waits are unchanged. Settings are re-read before every task:
   a task switched off mid-round does not start and the spending guards follow the options as
   they are now. A forged-item popup found at round start (Blocker.NeedsDecision) is handed to the
   Forge task (compare, publish, Equip/Sell only with Auto forge gear on); a popup left for the owner is a
   soft hold (no error, no back-off, retry in 2 min), never "cannot start the game". The Forge
   task is off unless Auto forge gear is on; PvP waits an hour or more, not
   5 minutes, when it has no own card and My stats is off. After the 00:00 UTC reset the dungeon
   and PvP tasks become due at 00:02 (BattleSupport.ResetGrace), not at 00:00:00.
3. Re-read timers, persist deadlines. A deadline a task names (a game timer or its own recheck), and the daily reset, get
   the user's random wait (`Rounds.RandomDelayMinMinutes`..`RandomDelayMaxMinutes`, uniform, drawn once and saved with the
   deadline; 0 and 0 = off, the default). The owner, 2026-11-05: "If a timer ends at noon, can we randomize the time between it
   finishing and progressing the next task?" Run now, failure back-offs, the plain recheck and the engine's own immediate rounds
   (a power change, a closed game, a forged item at round start) are never delayed.
4. If *Close between rounds* is on and the next deadline is > 10 min away and nothing needs
   attention: close the instance (only this instance: the HD-Player process whose window title
   equals the instance display name / whose pid we started). Verified procedure (SCREENS.md
   "Closing and reopening"): WM_CLOSE → BlueStacks shows its own "BlueStacks Exit Window" in the
   same process → verify its title names the instance, locate the orange-red Close button by colour
   in a PrintWindow capture, post a click to it → exits in ~1 s. Fallback `taskkill /PID` (no /F),
   /F only after 60 s. Reopen with `HD-Player.exe --instance <id> --cmd launchApp --package
   com.hariwn.legendofcivilizations` (game focused after ~16 s, Offline Reward popup by ~31 s).
5. If *Reopen automatically* is on, sleep until the earliest deadline (+30 s buffer); else notify.
"I'm playing" pause (desktop/phone, default 60 min, extendable) suppresses rounds and closing.
The engine keeps running in the tray; optional "Start with Windows" (off by default).

## 9. PvP odds
- Own card: from Home → "i": header (power, forge level, total damage, total health), all stat
  lines (scroll the list), counts of equipped skills (0–3), pets (0–3) and mount (0/1), weapon type
  (Ranged/Melee from the stat lines or the weapon icon; user override). Cached with timestamp;
  refreshed when stale (> 6 h) or on demand.
- Opponent card: same reader on the opponent profile (tap avatar in Choose an Opponent; free).
- Simulator (`Combat`): port of the 1vcian/fm 10 Hz model as reviewed in
  `research\r-combat_review.md` (A1–A9): attack interval ticks `ceil(1.5/inc)+1`, double-strike
  cycle with windup W (default 0.6 s), crit multiplier `1.2 + CD`, lifesteal, regen of base HP,
  block, PvP HP multiplier `M = max(m1,m2)`, `m = 1 + 0.5·pets + 0.5·skills + 2·mount`, 60 s limit,
  timeout → higher HP fraction wins, approach/movement (ranged range 7.7, melee 1.0, speed 2 u/s,
  spawn gap 18). Skills off in v1 (documented bias). 1,000 seeds; report P(win/draw/loss), median
  duration, and a sensitivity band over W ∈ {0.3,0.6,0.9}, M ∈ {1,3,6}.
- Choose an Opponent scan: open each of the 5 profiles, compute P(win) and expected stars =
  P(win)·stars; recommend the max. The scan stops at an opponent worth the full 5 stars with P(win) ≥ 90%
  (the owner, 2026-12-27; with auto-fight on, at least the minimum chance set there), if its stars and whole
  profile were read: the remaining rows are not opened. Optional auto-fight of the recommendation with spare tickets.
- Log every fight seen (both cards + result) to `history\pvp-fights.jsonl` for calibration.
- Passive mode: when the owner opens an opponent profile himself in BlueStacks, AA (if idle) shows
  the odds without tapping anything.

## 9a. Gear, stats and builds (requested 2026-11-05)
- **Forged-item comparison.** Whenever the ForgedItem popup is on screen (an Auto forge gear run,
  or the owner tapping the anvil himself — passive, no taps), read both cards: name/age/level, primary
  "X Damage (ranged|melee)" or "X Health", and the substat lines. Build a hypothetical own card:
  swap the equipped item's primary and substats for the new item's (percent substats add/remove
  linearly; the primary's contribution to Total Damage/Health is scaled by the card's multiplier
  chain, estimated from the current card — label results "estimate"). Report:
  **DPS change %** (simulator damage per second against a fixed reference target) and
  **survivability change %** (time to die against a reference attacker, i.e. effective HP with
  regen/lifesteal), plus P(win) change against the last scanned opponents. Show it on the desktop,
  on the phone, and drive Auto forge gear's Sell/Equip decision (section 19; off by default).
  The card explains itself: `ItemDeltaResult.Effects` holds each changed line's own DPS and
  survivability effect (that one change applied alone to the equipped item, same model and assumed
  share; they do not add up exactly), `Explanation` is a few short lines (verdict, what drives
  survivability, what drives DPS, lines with no effect and why, totals, the fairy bonus), `Summary`
  is one sentence (used on the phone) and `EstimateNote` states the assumption and the range.
  The Gear table shows the per-line DPS and Survival columns.
- **Stat roll ranges.** A reference table of every substat's roll range per item, from the game's
  secondary stat config (e.g. Critical Chance 1–12%, Critical Damage 1–80%, Double Chance 1–20%,
  Attack Speed 1–40%, Block 1–5%…), stamped with the game data version. Values come from the
  parsed configs in 1vcian/fm (game data, not MIT code — cite the source) and must be re-checked
  each game update; mark any value not confirmed in-game.
- **Build advisor (later, best effort).** Stat weights: the simulator's marginal DPS /
  survivability gain from +1 roll-range step of each substat for the owner's current card, turned into a
  ranked "what to keep" list (directly usable for the Auto Forge filter). Season fairies: if a
  reliable fairy data source exists (1vcian `fairies.ts` / configs), include fairy bonuses in the
  card and suggest the best fairy for the build; otherwise omit rather than guess.

## 10. Dungeons
After daily reset (or when keys > 0): for each dungeon by its mode:
- Sweep last: Open → modal → Sweep Last while keys > 0 (verify key count drops).
- Progress: Open → ensure difficulty at the highest unlocked (right arrow absent) → Enter → battle →
  result. Win: key consumed, next difficulty. Loss: key kept → fall back to Sweep Last for the
  remaining keys. Max attempts per day configurable (default 1 failed attempt).
Battle/result screens still need capture (keys refill at 19:00).
The dungeon window (`DungeonModal`) is recognised by its layout, which is the same for every dungeon: the close X at y 1429, a picture
on top that ends where the white panel starts (y 780), the reward on a grey (154,154,154) bar, the Sweep Last and Enter buttons and the
white panel below them. The picture's colours are the dungeon's own and are not checked: 0.3.8 wanted a strongly coloured picture and
stopped at Ghost Town's dark night sky (live 2026-11-14, `research\live-w14\dungeons`) after sweeping Hammer Thief. Ghost Town's reward
is one amount beside a green ticket ("571"), read as `RewardAmount`; Hammer Thief's is hammers and crowns.

## 11. Clan activity
Clan → Members (0.3.1, from the live EmberHold captures of 2026-11-05): Home → clan banner → `ClanMembers` (the Join a
Clan window → `Blocker.NotInClan`, 12 h recheck; another tab → `ClanOtherTab.MembersTab`). Read the visible rows: name,
role, power, last active ("Online", "2m ago", "3h ago", "2d ago"; the own blue row is stored as "self", active at the scan;
a bare "Offline" has no time). Then ALWAYS close the page with its verified X back to Home. Snapshot →
`history\clan\<utc>.json`. Per member: lastSeenUtc = scanTime − age (best estimate, min over snapshots), power trend.
Report: inactive ≥ N days (default 3), sortable table, CSV export, optional Discord webhook post.
**Daily Discord report (0.3.11).** the owner, 2026-11-15: "a daily report of this screen sent to a Discord channel I already have setup ...
an easy to read activity report in this format".
- Settings > Clan: `ClanOptions.DailyReport`, `ReportWebhook` (a secret, separate from `Notify.DiscordWebhook`, so the clan channel
  never gets Anvil Aide's own alerts) and `ReportHour` (local, 0-23).
- `ClanDiscordReport.Messages` turns the Clan tab's report (`EngineReports.Clan`, same order) into plain Discord text:
  - a title (clan, "clan activity", the date) and a summary (members, inactive, the threshold, the scan time);
  - warnings for a partial scan or an old one;
  - the table in a code block tagged "diff" (columns Member, Role, Power, Active, as wide as their longest cell, names cut to 16
    characters so a row fits a phone, inactive rows "-" red, active "+" green, unknown plain; 0.3.18 dropped the Status column,
    the colour says it), and a small footer that explains the colours and "~";
  - a long clan is split into messages under 1900 characters, each with its own table.
- `allowed_mentions` is empty, so no name can ping anyone. Backticks in names become apostrophes, and the clan name's markdown is escaped.
- `IsDiscordWebhook` accepts only https://(ptb.|canary.)discord(app).com/api(/vN)/webhooks/<id>/<token>.
- `EngineHost.MaybeClanReport` runs on every loop pass, needs no game, and is settled once per local day (`state.json`
  `clanReport.settled`):
  - a scan from the hour before the report time is used as it is;
  - otherwise the clan task is made due (`Scheduler.MakeDue`, so the play pause, a stopped engine and a closed game are respected) and
    the report waits up to 3 h from that ask (`clanReport.asked` holds when it asked, so a late start never posts the old scan before
    the new one can run), then posts the last scan saying its age;
  - a scan older than 48 h is never posted;
  - `ClanReportSender` posts off the engine thread through the notifier's transport. It stays busy until its result is recorded, so no
    second pass can start the same report;
  - a failure is retried every 15 min, four times a day, and logged without the webhook (`Notifier.Scrub`). A report of several
    messages that failed part of the way sends only the rest on its next try;
  - a manual post never touches the daily report's retries (review 0.3.11).
- "Post to Discord" on the Clan tab (`IDesktopHost.PostClanReport`, desktop only: no phone command) posts at once, at most once a
  minute, and does not settle the day.
- `ClanReport.ReportStatus` ("Daily Discord report at 09:00. Last posted today 09:02.") is shown under the Clan tab's title and
  never holds the webhook. Tests: `tests\Tests.ClanReport.cs`.
Scrolling (0.3.10, live 2026-11-15, `research\live-w15`: 11 members, about 7 on a page; before that every scan was "first
page only"): the header and the announcement stay put and only the list moves. `ClanTask.ReadOtherPages` drags it with
`Catalog.ClanMembers.List` (x 640 from y 1450 up to 1050 in 1.5 s; the corridor x 600..680, y 1040..1460 is the plain grey middle of
every card, between the power and the rank). It stops when the end of the list shows, when it has read as many members as the
header counts, when a drag moves nothing, when a page cannot be read, or after 16 pages. A drag that moves nothing after the header
count was read is the list's end (0.3.18, live 2026-11-16/17: with 13 members the last card sits flush on the tab bar and no white
strip shows); the member count check still marks the scan partial when members are missing. `Readers.MergeClanPages` puts the pages together:
- a member is matched by its name ignoring case, or by a near name with the same power;
- the most frequent reading of a name (ties: more capitals) and of its age wins;
- a card cut off under the announcement is no section header (`GapTop`);
- a row with no header above it on its page continues the rank of the member before it (`ClanMemberRow.HeaderAbove`).
A scan that still misses members says so ("first page only", or "N pages, the list was not read to its end"), and nobody is
marked as gone from it. The whole page above the tab bar stays a forbidden zone (rows open a popup with Promote / Remove), carved
around the corridor. The zone over the corridor (`MemberRowsDrag`) lets only that corridor's slow drag through and refuses every
tap. The live drags opened no popup.
0.3.3 (live 2026-11-06): a tab is selected or idle by its main colour (75%, none of the other), so a notification dot on a tab
decides nothing; a clan page with the X in the clan slot whose tab bar or list cannot be read is `ClanOtherTab` (leave only),
never Unknown, so a scan can always get back to Home (it once stalled every round for three hours). Rows under a rank section
header ("R3 3/7") get its rank when their own short rank does not read; ages get the l/I/| for 1 and O for 0 repair.
0.3.4 (review): a gap with ink is a header that decides the section, its rank or none (another word, unreadable), so a rank
never carries over from the section above; a gap with no ink is only space. The header's rank digit may be followed by
anything but a letter ("R2117", "R2 117"), and RI/Rl/R| are R1. Letters stand for digits in an age only on a line that says "ago".
0.3.10 (live 2026-11-15): the grey age line (41,41,41 on 206) read "Bh ago", "4b ago", "zd ago", "Sh ago", and only "ago" for "11h
ago". B is 8, Z/z is 2, S/s is 5, and a b before "ago" is h. A g stays unread: it was seen for both 8 and 9. The line is also read
as a dark-ink mask, alone and behind an "88" context word (`WhiteNumbers.ReadLineReadings`), so a short first word is kept. When a
scan cannot read a member's line, the Clan tab shows the earlier scans' estimate ("about 14h ago (earlier scan)") instead of "unknown".

## 12. Phone access
HTTP server (default port 8765, LAN). Pairing: 6-digit PIN shown on the desktop → phone posts PIN →
receives a random 128-bit token (stored hashed; revocable). Mobile web app (installable to the iPhone
home screen): status, timers/countdowns, Start/Stop, Run now (per task), "I'm playing" pause,
open/close instance, task toggles and research mode, PvP odds (last scan, scan now), clan report,
live screen view (latest frame) with tap pass-through (still through SafeInput's forbidden zones),
activity log. Optional push via ntfy topic / Discord webhook: round done, eggs/research started,
needs attention, gem-risk refusal, daily reset reminder.

Standby helper: `Anvil Aide.exe --standby` (`src/App/Standby.cs`, `src/Remote/StandbyApi.cs`) holds the phone port only while the app is
closed, when `remote.json` has `Enabled` and `PhoneStartsApp`. It serves the same web files, `/api/session` with `standby: true`, and
`POST /api/standby/start` (paired phones only), which starts the app with `--from-phone` or `--from-phone-game`; every other API route
answers 503 `standby`. The page never starts anything by itself. The helper never touches BlueStacks: the app opens the game through
`openInstance`, so the "I'm playing" pause still refuses it. The app stops the helper before it takes its mutex, keeps the HKCU Run entry
in step, and starts the helper after its mutex is released on exit (not at sign-out).

Addresses: `RemoteService.PhoneUrls` orders them (Tailscale name, Tailscale number, then adapters with a gateway) and hides the rest.

Port and handles: every listening and accepted socket is made non-inheritable (`SocketGuard`, `SetHandleInformation`). The Restart
button and the adb children start processes with redirected output, and Windows then hands them every inheritable handle: a restarted
app used to inherit the old listening socket and could not bind its port. Before the first bind,
`SocketGuard.CloseInheritedListenersOnce` scans this process's inheritable handles and closes TCP sockets that listen on the phone port
(older builds leaked them), logging one INFO line. When the port is in use, `RemoteService` keeps retrying (every 5 s for 2 min, then
every 5 min); the Phone page shows "Waiting for port N (in use)..."; turning phone access off or changing the port ends the wait.

## 13. Sharing with clan mates
First-run setup: locate BlueStacks, list instances (display names), pick the one with the game,
check ADB enabled (explain the toggle), test capture, check 9:16 portrait frame, check OCR language.
Everything the owner-specific is a setting. Public downloads (GitHub `anvil-aide-downloads`), private
source (`anvil-aide`). README states plainly that the game's ToS bans bots; use at own risk.

## 14. Standards compliance
Restart (header, idle-guarded), Close game and Exit beside it in the header (Close game = the Dashboard's confirmed `closeInstance` for the instance
chosen in Settings, off while it is known closed; Exit = the same `RequestExit` as the tray's Exit, letting a running task finish), version in `src\App\Release.cs` + `CHANGELOG.md` (ISO dates),
`--version`, `--changelog`, single instance, Export/Import via the shared Configuration Transfer
helper (AA profile: `%LOCALAPPDATA%\Anvil Aide\data`, required `settings.json`, process guard
`Anvil Aide.exe`), queue enrollment (`projects.json`, `Build-Installers.ps1` recipe, Inno id,
`download-repositories.json` public), App Management catalog entry + `NativeRestart` id `Restart`.
No installer is built during development.

## 15. Build order
1. Foundation: build system, Core, Device, Vision (+ tests on captures).
2. Game layer: classifier, catalog, SafeInput, Navigator, readers; Combat; Remote.
3. Tasks + Scheduler + UI.
4. Live validation in the owner's game; reviews; infrastructure enrollment.

## 16. Foundation implementation notes (0.1.0, 2026-11-05)
Where the foundation code differs from, or settles, the text above:
- `IDevice.Capture()` returns a normalised 1080x1920 frame for any portrait 9:16 capture. Other shapes (the 1920x1080
  launcher or Google Play page) are returned as captured with `Frame.IsReference == false`, so the classifier can report
  `ScreenId.Landscape`; `Frame.Normalise()` itself still throws `UnsupportedFrameException` with a setup hint.
- `AdbDevice` is read-only unless constructed with `allowInput: true`. Read-only connections run observation commands
  only (`AdbDevice.IsObservationCommand`: dumpsys window/activity, getprop, pidof, exact `wm size`/`wm density`, piped
  through grep/head/tail). Only `Game.SafeInput` may create an input-enabled device.
- Input is one `adb shell input ...` call per action. A persistent shell (section 2) is a later optimisation.
- Anvil Aide's private adb server (`-P 5038`, setting `AdbServerPort`) takes ~5 s to start with BlueStacks' adb, so the
  window starts it in the background on open and stops it on close. The default server on 5037 is never started or killed.
- BlueStacks hides HD-Player command lines, so an instance's player process is recognised by its window title (the
  display name) or by the pid Anvil Aide started (`BlueStacksInstance.Belongs`).
- `Registration.VerticalShift` samples every 3rd column and 2nd row (~17 ms for the tree viewport). Positive `Shift` =
  content moved up (view scrolled forward): `after[y] == before[y + Shift]`. A result is `Confident` when the mean grey
  error is at most 8 (true matches measured 0.2-2.7, a match one node row off 18-27), the best competing shift is at
  least 2 worse, and the viewport has texture. The 7 measured scroll pairs resolve to 473, 484, 482, 496, 688, 685, 712.
- Windows OCR reads "0/5" style labels wrongly (`415` for `4/5`); `OcrPreprocess.WhiteTextOnDark` helps but is not
  reliable, so level labels still need the glyph-template reader (later wave). `Parse.TryFraction` refuses the bad read.
- The stat label list is `Parse.StatNames` (13 stats seen or documented so far); unknown labels are rejected, not guessed.

### 16.1 Review fixes (2026-11-05)
- The parsers never throw: duration numbers are limited to 9 digits (an overflow used to escape `TryDuration`), and a dot inside a
  timer is no longer "repaired" (`1.5m` is a decimal amount, not 15 minutes); only the comma seen on real captures is.
- `Settings.AdbServerPort` can never be 5037, and `AdbClient` never kills or restarts the 5037 server even if pointed at it.
- `AdbDevice` refuses input until a screenshot has been taken (the scale to the real screen is unknown before that). `AdbClient`
  has no public `Shell`; only `AdbDevice` builds input commands (a test scans `src` to keep it that way).
- `BlueStacksInstance` remembers the start time of the player it started, so a reused process id is never attributed to the instance.
- Tests now run `AdbClient` and `AdbDevice` against a stand-in adb (the test exe itself, `-P` mode) over real pipes: binary-safe output,
  timeouts, exit codes, raw and PNG capture, input scaling.
- Known limits for the game wave: `Registration` with a +/-95 window cannot measure a short last scroll at the bottom of a tree
  (the shift is outside the window, so it is reported not confident rather than wrong); detect the bottom with a second call
  around 0. `Close` cannot find an instance whose window title is not its display name (it then does nothing and reports gone).

## 17. Wave 2 results and wave 3 contracts (2026-11-05)
Wave 2 (Game, Tree, Combat, Remote) merged at 2,330 checks, 0 failed. Settled facts the rest of the
app relies on:
- **Game**: anchor-based classifier (~1 ms/frame; Unknown has confidence 0, no "closest screen").
  Own vs opponent profile by backdrop dimming. ForgedItem sits over a darkened equipment panel.
  Guards (off by default, enabled only from settings): `pvp-fight`, `forge`, `forge-decision`,
  `auto-forge`, `skills`, `dungeon-fight`, `fairy-change`, and `forge-upgrade` (0.3.0). No gem guard exists. Three gem-risk
  refusals disable a task until `SafeInput.Resume(task)`. `SafeInput.LastFrame` keeps the newest
  capture for the phone view. Use `Readers.FairyBonus` (handles Mira's negative step), not
  `FairyEffect.BonusFor`. Tech panel level comes from `Tree.LabelReader.ReadPanel` plugged into
  `Readers.TechPanelLevelReader`.
- **Tree**: real first row sits at y≈284; taps in the edge strips (y 260..300, 1450..1515) are
  allowed only for a node verified at the tree's real end. Tap immediately after `GoToNode`
  with the same target; otherwise re-run `GoToNode`. End rule: a shift under 25% of the
  prediction. Glyphs 6–9 and two-digit levels are not templated yet (unreadable → NeedsRescan).
  A full survey of a ~12,400 px tree takes 25+ 2-s drags; persist map + calibration.
- **Combat**: odds from 1,000 seeds + sensitivity band; item swap assumes the weapon supplies
  0.45 of base damage (armour 0.08) and is always labelled "estimate"; skills not simulated.
- **Remote**: LAN HTTP on 8765, PIN pairing, hashed tokens, `remote.json` opt-in, `/api/tap`
  refused while "I'm playing" is active. Windows Firewall prompts on first bind.

Wave 3 contracts (keep stable, add freely):
- `Core.AutomationSettings` (`Settings.Automation`): per-task options; every spending option
  defaults off; there is no gem option of any kind.
- `Tasks.Contracts`: `ITask { Id; Name; IsEnabled(settings); Run(TaskContext) }`, `TaskOutcome`
  (status, summary, NextDueUtc, attention, StopRound), `TaskContext` (SafeInput, Navigator, OCR,
  clock, settings snapshot, Knowledge, IHistory, cancel, log), `Knowledge` (thread-safe published
  results: eggs, research, own card, PvP scan, gear compare, clan, dungeons, tree maps,
  calibration).
- `Engine.IDesktopHost : IRemoteHost` — the WPF window is a richer client of the same host the
  phone uses (settings, knowledge, phone pairing, busy/idle guard, connection check, instances).

## 18. Integration review and live validation (0.2.0, 2026-11-05)
- **Integration review.** Four lenses found 30 candidate issues: engine↔tasks, engine↔app/phone, end-to-end
  safety, and simulated full rounds (`tests\Tests.Integration.cs`). Skeptics confirmed 21 of them, and they were fixed
  on `wave4/fixes`. Highlights:
  - A forged-item popup at round start is now a soft hold that the Forge task handles.
  - The own card is read before PvP (`TaskIds.Priority`).
  - An idle compare-only Forge task rechecks after 24 h.
  - A pause leaves the task due.
  - Settings changed mid-round apply to the next task.
  - The tree survey and the profile scan honour cancel.
  - The researching tech panel's Skip and Cancel are now fully forbidden (S1).
  - The ADB port override cannot point at another instance (S2).
  - Unknown round-start screens are saved to diagnostics.
- **Live validation** against the owner's game is in `research\r-live-validation.md`. It drove the real engine through
  `IDesktopHost` and found and fixed five live-only bugs:
  - an egg timer that lost its "1h";
  - the coin animation after Collect;
  - PvP returning to the league page;
  - the second BlueStacks exit dialog;
  - HD-Player inheriting handles.
- **Instance close (final):** press the dialog's own "Close" button through UI Automation (`IButtonInvoker`, exactly
  one button of that name, in a dialog of our instance's process). If that fails, use the colour click on the
  verified button, then taskkill. `UIAutomationClient`/`UIAutomationTypes` are referenced in `Build.ps1`.

## 19. Forge upgrade and Auto forge gear (0.3.0, 2026-11-05)
The owner: "The forge toggle was meant to be to upgrade the forge itself, not auto forge gear. But I want an option to auto forge gear
that keeps me strong." The dashboard's forge switch therefore became two chores, both off by default:
- **Forge upgrade** (`forgeUpgrade`, `ForgeUpgradeTask`, right after My stats in `TaskIds.Priority`; `Automation.ForgeUpgrade {Enabled,
  KeepCrowns}`; SafeInput guard `forge-upgrade`). From Home it reads the timer under the Forge Level button
  (`Readers.HomeForge`): a running timer is NothingToDo until the timer ends + 1 min. Otherwise it opens the panel (free) and reads
  it (`Readers.ForgePanel`: state, level pair, timer, tier blocks, crown price with its gold crown icon, crown balance, the located
  button):
  - Complete: Upgrade (claim), confirmed by the next level or by the panel moving on.
  - Tier Up: one block per press, only while the crowns left (balance minus one printed unit, and never more than the last
    payment left) minus the price stay at or above KeepCrowns; a price without its unit ("144" beside 396k) is refused.
    Exactly one more block must fill.
  - Start Upgrade: confirmed by "Upgrade in progress" with a readable timer; NextDue = timer end + 1 min.
  - A grey button or too few crowns: with "forge gear for crowns" off (or its guards off) NothingToDo, look again in 2 h; on (the default since 0.3.6) the game's Auto Forge earns the crowns first (see "Forge upgrade forges for crowns" below), also when the grey button's price was not read (0.3.9).
  - Anything else, or a press the game did not confirm: no further press, a saved picture, the verified X, Attention for 2 h.
  - Home with no timer under Forge Level (0.3.23, `EngineHost.CheckHomeForge`, read-only): when the task is on and last saw an
    upgrade running (or has no status), the engine marks it `needed` and brings it forward (into this round, or 3 min from the
    passive watch), at most once per 30 min. "waiting" (crowns, grey button) is left to the task's own 2 h recheck.
  - The panel's table rows are animated (Multiverse squares, Divine stars, Eternal leaves): each row's colour is a majority over a
    patch, not one pixel, and a white gap must be white 40 px to the left as well (0.3.23).
  The owner authorised crown Tier Up payments and Start Upgrade for the retired FM app on 2026-10-15 (FM `AGENTS.md`); Skip and gems
  stay forbidden (section 4). The status is published as `Knowledge.ForgeUpgrade` (level, state, done time, tier blocks, note) and
  saved in knowledge.json.
- **Auto forge gear** (`forge`, `ForgeTask`, now displayed "Auto forge gear"; `Automation.Forge {AutoForgeGear, ReserveHammers 100,
  HammersPerRun 100, EveryMinutes 30, EquipFocus combined, MinGainPercent 1, MinDpsGainPercent 1, MinSurvivabilityGainPercent 1,
  MaxDpsLossPercent 10, MaxSurvivabilityLossPercent 10, WeaponKindChange sell}`; guards `forge` (anvil) and
  `forge-decision` (Sell/Equip)). A run needs a complete own card, no older than twice My stats' refresh time and not the estimate
  an Equip leaves, and a readable hammer count above the reserve. Then: anvil (one hammer, one item) → forged-item popup → read
  both cards → `ItemDelta` against the own card → `GearPolicy.Decide` → Equip or Sell → Home, until HammersPerRun or the reserve.
  - **Equip swaps (0.3.6, live 2026-11-11).** In this game version Equip keeps the popup: the new item becomes "Equipped" (still NEW!)
    and the replaced item moves to the lower card. After an Equip the task remembers the popup it tapped on
    (`BattleGear.SetPendingSwap`), waits for the swapped popup (`LooksSwapped` plus `SwapMismatch`: the cards' primary stat, value,
    weapon kind and substats must be the Equip's items crossed over; names and levels are not compared) and taps Sell on the replaced
    item without deciding it again (`ForgeTask.SellReplaced`; the lower card's Equip is never tapped). The sale is appended to the
    gear history as "sold: sold the replaced X after equipping Y" (`BattleGear.RecordReplacedSale`; `Knowledge.Gear` keeps the Equip's
    comparison). A swapped-shaped popup with no matching pending Equip (the owner equipped by hand, or the items do not match) is left on
    screen and never decided on; passive watch does not compare it. A Home screen right after Equip (an older game) still ends the step.
  - **Queued popups.** After a Sell (or the replaced item's Sell) the next target item's popup may follow at once: a popup whose items
    differ from the one just sold is a new item (`StepEnd.Next`, `ForgeTask.Chain`, at most 25 in a row) and is decided on its own. After
    an Equip of this run the estimate card that Equip left is accepted for these queued popups (and the name-plate power check is
    skipped, it shows the new power); the run still ends as "equipped" afterwards and later runs wait for My stats as before.
  - **Names do not decide (0.3.6).** `Readers.ForgedItem` reads each card's first line on its own crop with the saturated-colour ink
    pass first (blue Quantum names on white were unreadable on the whole card), voting over four readings. The name no longer counts
    towards `Confidence`: the primary stat and value, the substats counted against the % lines, voting and the arrow cross-check
    decide. A card without a name is called "your equipped item" / "the new item" and the read result carries a note.
  `GearPolicy`:
  - **Green is equipped (0.3.6).** When the middle estimate says neither damage per second nor survivability gets worse (half a
    percent either way) and at least one improves (`GearPolicy.IsGreen`, the same rule as the Gear page's green pill, ItemDelta's
    `ItemVerdict.Equip`), Auto forge gear taps Equip, whatever the band or MinGainPercent say; the pessimistic end of the band no
    longer stops a green item. The game's Equip replaces the worn item, which moves to the lower card of the swapped popup and is sold
    by the next step (see "Equip swaps" below; live 2026-11-11 showed it is not sold automatically). Only the safety rules below stop
    a green item (a card not read completely, different primary stats, the game's arrow disagreeing, substat lines on one card only,
    an impossible roll, a weapon of the other kind, a weapon kind read on one card only, an Equip that gives up a skill line), and
    then the reason starts "it looks better ... but is not equipped because ...". The Gear page's Decision line shows that reason
    whenever a green item was left or sold (`BattleGear.DecisionLine`, from `GearCompare.Reason`).
  - Any item that is not green (amber/mixed or red): Equip when the gain the owner chose in "Equip for" (`EquipFocus`, 0.3.18) is big
    enough, damage per second drops no more than MaxDpsLossPercent and survivability no more than MaxSurvivabilityLossPercent, and
    the pessimistic end of the band holds (below). `combined`: the combined gain (1 + damage %)(1 + survivability %) − 1 is at least
    MinGainPercent; `dps`: damage per second rises by at least MinDpsGainPercent; `survivability`: survivability rises by at least
    MinSurvivabilityGainPercent; `either`: one of those two holds. The 0.3.17 single MaxLossPercent is carried over into both loss
    limits when a saved file has no separate ones (`ForgeOptions.DpsLossLimit()` / `SurvivabilityLossLimit()`).
  - A weapon of the other kind (ranged vs melee) is never equipped: it is sold or left (WeaponKindChange).
  - Leave (the popup stays for the owner, the run stops) on any doubt: a card not read completely, different primary stats, an invalid
    comparison, a weapon kind read on one card only, the game's own ▲/▼ arrow disagreeing with the numbers, substat lines on one
    card only.
  - Everything else is sold. Skill damage and skill cooldown are not simulated and do not count (the reason says so when an item
    is mostly skill stats).
  An Equip ends the run; the own card becomes the estimate (keeping the last read power) until My stats reads the new gear, which
  the engine asks for at once. Every item is published to `Knowledge.Gear` and appended to the "gear" history with the decision and
  its reason. The legacy keys `Forge.AutoForge` and `Forge.AutoDecide` stay in old settings files and open no guard. The
  passive comparison of a forged item on screen (`Forge.Compare`) is unchanged.
- **The game's own Auto Forge run (0.3.6, the owner 2026-11-11: "Auto forge gear should use the auto button").** `AutoForgeRun`
  (`src\Tasks\AutoForgeRun.cs`) is the one safe, bounded step shared by Auto forge gear and the forge upgrade. Live facts:
  `research\live-w11` (SCREENS.md "Auto Forge popup").
  - **Screen.** While the game's run goes, Home looks the same but the blue Auto button is a bare spinning-arrows icon on the grey
    panel: `ScreenId.AutoRunning` (appended to the enum; `ScreenClassifier.AutoSpinnerShown`: dark icon ink in
    `Layout.HomeAutoSpinner` over the grey panel OR any light, softly tinted base (`A.SpinnerBase`: item cards that fly past tint the
    panel teal or purple, a crown popup can cover part of the icon; live 2026-11-11 that was one frame in four), at least a fifth of the box;
    no blue, no gem mark; the left edge of the panel is judged above the anvil's glow). The classifier never looks at the stage above the
    panel, so the "You Died! Returning to Hard 2-1" overlay (the whole top half black for a few seconds, bottom half live) is Home on plain
    Home and AutoRunning during a run, and any other dark or popup frame is still not Home (the panel, the Auto button / icon, the chat strip
    and a bright navigation bar must all match). Only
    `Catalog.Home.AutoForgeStop` (903,1550, verified by the same icon test, no guard because the tap spends nothing) belongs to it.
    The anvil, the Auto button, the Forge Level button and the navigation bar do not, and the Home forbidden zones (chat, AUTO toggle
    and skills, shop) apply. `Navigator.GoTo` from it stops without a tap (`Blocker.Unsupported`: only the run stops it). A run that is
    already going when a task starts (yours, or one left behind) is never touched: Auto forge gear and the forge upgrade answer
    NothingToDo and look again in 10 minutes.
  - **Start.** Guard `auto-forge` must be on (`EngineHost.DeriveGuards`: Auto forge gear, or the forge upgrade's "forge for crowns"; the
    anvil guard `forge` stays Auto forge gear's fallback). From Home it reads the hammers (`Readers.Hammers`, three tries) and, for a crown
    goal, the crowns (`Readers.HomeCrowns`, the top-bar balance, voted like the panel's amounts), taps `Home.AutoForge` (verified blue;
    a verifier failure means the Auto button cannot be used: Auto forge gear then uses the anvil if its guard is on), waits for the
    popup, reads it (`Readers.AutoForge`: hammers used at once = the batch, 18 when unread) and presses `AutoForge.Start`. **The popup's own
    Keep rows, Filter, hammers dropdown and Continue box are the player's: they are not catalog targets and are never tapped.** It
    refuses to start (popup closed with its X) when the hammers are not more than the reserve plus two batches, and when
    `HammersPerRun` is below the batch (Auto forge gear then falls back to the anvil, one hammer a tap).
  - **Watch (0.3.7: a projection, not a blind limit).** About every 0.7 s: crowns and hammers are read from the frame. During a run the
    anvil's count is hidden for stretches (a purple flash, a stack of flying item cards, "Free!", "+118" crown popups; the first live runs
    ended after ~150 hammers on the old "unreadable for 12 s" rule). The hammer reader used DURING a run is `Readers.HammersWhileForging`:
    a count is read only when it is whole (the digits alone on the line, whole-digit widths, the hammer icon + digits group centred under
    the anvil, two preparations agreeing); a covered count is "unreadable", never a shorter or longer number. A reading is believed only
    when it is not above the last believed one and did not fall faster than 60 a second plus 150; a crown balance only when it did not fall.
    Crowns per hammer is NOT constant (77 on average, 118-121 per popup), so crowns never stand in for the count.
    **Projection:** `Projected = Believed - RateUpper x seconds since the last whole reading`, where `RateUpper` is an UPPER bound of the
    spending rate: the fastest rate seen between two readings at least 4 s apart (the start counts as one), padded x1.5 (observed 7.4/s at
    18 at once), never below one batch every 1.5 s (12/s at 18, the floor), never above 60/s. `StopMargin = batch + 6 s x RateUpper`
    (the game finishes a batch and keeps forging while the stop tap is on its way). The projection is judged on EVERY look, also on frames
    that cannot be read or classified (flying cards). **The reserve:** stop when `Projected - StopMargin <= ReserveHammers`; the true
    count can only be below the projection if the game spends faster than `RateUpper`, so the reserve is never crossed (tests: count hidden
    right up to the limit, fastest rate, a stop 4 s late). **The run's cap (`HammersPerRun`):** stop when `used_upper + StopMargin >=
    HammersPerRun`, where `used_upper = start - Projected` (a run therefore ends up to one margin early, about 90 hammers at 18 at once;
    negligible at the owner's 2,000 to 5,000). Also stopped: the crown goal seen on two CURRENT readings in a row (a single slipped high digit
    does not count; a run is not even started when the crowns already cover the goal); the time limit (Auto forge gear: 60 s + HammersPerRun
    s, at most 4 h; forge upgrade: 15 min); **no whole reading for 45 s** (`HammersBlindLimit`: about ten times the longest hidden stretch
    seen, 4-5 s; past it the rate the projection relies on is no longer checked against anything); Stop pressed or the task switched off.
    Hammers per run goes from 1 to 1,000,000 (Settings and `ForgeOptions.Normalize`).
  - **Stop (0.3.7: unconditional in intent).** Once AA decides to stop, `StopRun` keeps going until the blue Auto button is verified back
    (the screen reads Home) or 60 s have passed: it captures again and again, taps the verified icon `Home.AutoForgeStop` whenever a
    trusted AutoRunning frame shows it and the last tap had 3.5 s to work (SafeInput looks at a fresh frame and refuses on an unknown
    one; that refusal is waited out, never a tap), decides kept-target popups that come up, and waits through every frame it cannot tap
    (cards, the "You Died" overlay, a popup, an unknown screen). It never reports a stop it did not see (`AutoForgeResult.StopUnverified`:
    "meant to stop because ..., but the stop was not seen"). If Home never shows within 60 s: Attention "The game's Auto Forge may still be
    running: Anvil Aide could not stop it (...)" with a saved frame, `StopRound` (no other task runs on a running forge), and the usual
    Attention notification. A known unexpected screen during the watch (or no running screen after Start; the BlueStacks launcher is the exception, see "The game closed during a run") is the same Attention with `StopRound` and a saved frame (no tap): the forge may still be running.
  - **First live findings (2026-11-11 06:46).** The "refused stop" log line was one refusal on a frame that was Unknown (item cards tinting
    the panel; the overlay itself already read as Home / AutoRunning): the stop tap went out on a later frame and the run did stop. The
    classifier now reads those frames, and the retry loop above makes a refusal harmless. Frames `f0160` (a crown coin hides the 9 of
    14,945) and `f0169` (a crown stack cuts the digits of 14,866) cannot be read exactly by OCR: the reader returns unreadable for them.
  - **Kept targets.** A forged-item popup (the game kept a target) is decided by `ForgeTask.HandlePopups` (the same read / compare /
    `GearPolicy` / Equip-then-sell-the-replaced-item steps as above, taps under the calling task's name): during the run (then the watch goes
    on; Home or the running screen ends a popup step) and after the stop (Home must stay for 2 s with no popup before the run is over). A
    popup that is left for you ends the work (`TaskOutcome.LeftForUser`). A run the game ended by itself (Home during the watch, for
    example a target stopped it with "Continue forging" unchecked) is started again only while the goal is not reached, hammers are left
    and the limits hold (at most 3 restarts for Auto forge gear, 6 for the forge upgrade); the hammers used count over all runs.
  - **An item waiting on the anvil (live 2026-11-11 08:08, `research\live-w11\anvil-waiting`).** After the game crashed in the middle of a run the item the
    run had kept (a target) was left as a card where the anvil and its hammer count belong, so Auto forge gear skipped every round ("the hammer count could not be
    read") until the card was tapped by hand. It is a Home variant, not a new `ScreenId`: `Classification.ItemWaiting` on a trusted Home
    (`ScreenClassifier.ItemWaitingOnAnvil`: the card's black outline at x 468..611, y 1466..1608, rarity-coloured (saturated) sides, the red dot at its top-right, no
    anvil brown; a card of the plainest rarity is not recognised; only judged when the blue Auto button is there, so the stack of cards that flies over the anvil
    during a run, which shows the spinner, is never one; works under the "You Died!" overlay). `Catalog.Home.WaitingItem` (540,1535; Home only; no guard, it
    spends nothing; verified by the same card test) is the one tap: `ForgeTask.OpenWaitingItem` taps it, waits for the forged-item popup and hands it to the usual
    `Chain` (Equip, Sell, the replaced-item sale, queued popups, left for you). It is opened when Auto forge gear is on (`ForgeTask.HomeWithoutWaitingItem`, before
    the hammer count is read, only when the `forge-decision` guard is on and the own card is usable; an Equip ends the run as always) or when `AutoForgeRun` starts
    for the forge upgrade's crowns (same helper, taps under `forgeUpgrade`). With both options off the `auto-forge` guard is off and nothing is opened: passive watch
    only says "A forged item is waiting on the anvil ... left alone". `Home.Anvil` is refused while the card is there. The skip text, when something still
    stops the run, says "a forged item is waiting on the anvil" instead of "the hammer count could not be read".
  - **A stack of kept items (0.4.4, live 2026-11-19, `research\live-w19\anvil-stack`).** With "Continue forging when target equipment is found" ticked in the game's
    Auto Forge popup (the owner's setting, never changed by AA), the run keeps every target it forges and stacks them on the anvil, and the game ends the run when the
    stack is full (the owner: "when it finds up to X amount of pieces it will stop, at which time you can sort through them"). 0.4.3 did not recognise the stack (the
    game centres it, so its front card sits up to ~70 px left of a single card) and the forge upgrade said "the hammer count could not be read". Now
    `ScreenClassifier.WaitingCardLeft` finds the front card anywhere from x 380 to 475, the tap moved to (500,1535), which is on the front card for one card and
    for the stack (`WaitingCardTapProblem` refuses it otherwise), and `AutoForgeRun.SortWaitingItems` opens and decides every waiting item one after the other
    (`ForgeTask.OpenWaitingItem`, at most `ForgeTask.MaxWaitingItems` = 40 in one go) both before a run starts and after every run ends (the game ended it, or
    AA's verified stop), before the hammer count and crowns are read again; a run the game ended is then started again within the usual limits. 0.4.5 (live
    14:19 the same day): after a Sell the game opens the stack's next item by itself, so 0.4.4 met a popup instead of Home and gave up ("not on Home
    (ForgedItem)", a 2-hour wait). `SortWaitingItems` and `ForgeTask.HomeWithoutWaitingItem` now decide a forged-item popup where it is (`HandlePopups` /
    `Chain`, no tap), including one already open when the run starts, and tap the stack only after it has stayed popup-free for `StackSettleLooks` (4) looks,
    since the card's tap point is inside the popup's Sell button. After an Equip in the same go, `WaitingItemBlocked(ctx, st)` accepts the estimate that Equip
    left (as the queued popups do), so the rest of the stack is still sorted. 0.4.6 (the owner: "Forge upgrade decides it"): when the round starts on a
    forged-item popup and Auto forge gear does not take it (off), the engine hands it to the forge upgrade in popup-only mode, provided the forge upgrade is on,
    not parked, and forging for crowns is on. `ForgeUpgradeTask.DecideOpenPopup` decides it and each popup the game then opens by itself (`HandlePopups`, no
    tap on the stack, schedule not booked); otherwise the popup stays for the owner as before. After an item
    is opened the anvil counts as clear only when a second look 0.7 s later also shows no card (the next card of the stack may be on its way). Auto forge gear's
    own `HomeWithoutWaitingItem` does the same with the same limit. 0.5.6 (live 2026-11-26, `research\live-w27`): about 18 kept items put the front card at
    x 370, left of `WaitingCardMinX` (then 380), so the forge upgrade skipped forging for crowns for 16 hours ("the hammer count could not be read").
    `WaitingCardMinX` is 330 (room for about 25 cards), and `ForgeTask.OpenWaitingItem` taps `Catalog.Home.WaitingCardFor(frame)`: `Home.WaitingItem`
    (x 500), or `Home.WaitingStack` (x 440, same verification) when only that one lands on the front card.
    Live 2026-12-02 10:46 (0.6.6, `diagnostics\20261202-104627-113-VerifierFailed-Home.png`): a still larger stack (about 15 cards behind the front one) put
    the front card's left outline at x 322 and the forge upgrade skipped forging again ("the hammer count could not be read"). `WaitingCardMinX` is 170 now, and
    two more card taps with the same verification reach such front cards: `Home.WaitingStackLarge` (x 360, front cards x 248..340) and `Home.WaitingStackHuge`
    (x 280, x 168..260). `WaitingCardFor` takes the first of the four whose tap lands on the front card.
    Live 2026-12-02 13:11:54 (0.6.7): Anvil Aide stopped the last run on the crown goal, the first look after the stop showed the bare Home, the stack came a moment
    later, and it stayed on the anvil through the 4-day upgrade. After a run `SortWaitingItems` now watches the anvil for up to `AfterRunStackLooks` (5)
    looks, 0.7 s apart, before it counts as clear (it ends at once on a card or a popup). And `ForgeUpgradeTask.Close`, when the task forged for crowns
    and ends on Home with an outcome that is not an Attention, sorts any kept items still waiting there (`SortLeftovers`); its outcome says how many.
    0.5.7 (live 2026-11-27 18:02, `research\live-w27\w27-start-refused-stack.png`): the game ended a run because its stack was full, the look right after
    it did not see the stack yet, and Start left the game on Home with the stack showing. `StartRun` now treats "Home with a waiting card, twice 0.7 s apart"
    after Start as the game refusing to forge past a full stack (`Watch.StackRefused`; the run is not counted): `Go` sorts the stack (`SortWaitingItems`),
    reads the hammers and crowns again, checks the goal and the reserve, and taps Start again, at most `MaxStackRetries` (2) times; then it ends with a
    plain stop reason, not Blocked. 0.5.8: the count is of refusals in a row; a Start that runs resets it (the game fills its stack after about every run,
    live 2026-11-27 20:14). Any other Home or popup after Start is still "Start was tapped but the game did not show a running Auto Forge".
  - **The game closed during a run.** A `Landscape` frame (BlueStacks' launcher: the game crashed or was closed) during the watch or the stop is confirmed on
    three more looks (about 2 s; a passing wide frame is not a closed game). Then the run is over with the game: no stop tap (nothing to tap), no Attention
    (nothing spends hammers any more), `res.GameClosed`, the outcome Blocked with "The game closed during the Auto Forge run (about N hammers used); the run ended
    with it." (N from the last whole reading), `StopRound`, next due in 3 minutes, history stop reason "the game closed". The engine's own watch reopens the
    game ("The game closed: BlueStacks shows its home screen. Opening Forge Master again."); the next Auto forge gear round finds the kept item on the anvil
    and opens it (above), then starts a run from a readable count. `Knowledge.AutoForgeInterruptedUtc` (runtime only) remembers that Anvil Aide's own run was
    interrupted: if its spinner shows again after the game is back, the verified stop ends it (`AutoForgeRun.StopInterrupted`); Home with the blue Auto button
    clears the mark (the run did not resume), and a spinner with no such mark is any other run and is left alone as in 0.3.7. Every other known unexpected
    screen is still the Attention + `StopRound`.
  - **Report.** The summary and the "autoforge" history (`AutoForgeRecord`) hold the runs, hammers and crowns before and after, items the
    game forged and sold (derived: one per hammer used minus the kept ones, said so in the text; sales are not observed), kept items
    decided (equipped / sold) and why it stopped. When the count after the stop could not be read, the hammers used / left come from the
    projection and say "up to about" / "at least" (`AutoForgeResult.HammersEstimated`).
  - **Auto forge gear** (`ForgeTask.RunViaAuto`): after the usual checks (own card, hammers above the reserve, guards) it makes one run with
    `HammersPerRun` as its limit and then decides the kept items; an Equip still ends the run's round and My stats reads the new gear
    (next run in 5 min). The anvil loop above is the fallback when the Auto button is not verified or `HammersPerRun` is below the batch.
  - **Forge upgrade forges for crowns** (`Automation.ForgeUpgrade.ForgeForCrowns`, default on, Settings "Forge gear for crowns when an upgrade
    needs them"; needs `auto-forge` and `forge-decision`, which the engine derives with it). When the next Tier Up block cannot be paid
    (blue button but price plus one printed unit plus KeepCrowns is above the balance, or a grey Tier Up whose crown price is readable and
    plausible) the panel is closed with its verified X, `AutoForgeRun` runs with the crown goal "crowns >= price + one unit + KeepCrowns"
    (0.5.7: its own limits, `ForgeUpgrade.ReserveHammers` and `ForgeUpgrade.HammersPerRun`, Settings "Hammers to keep" and "Hammers per run" on its
    card; the owner 2026-11-27: "If forge upgrade follows the hammer limits then those options should be there, too", then "I don't want auto forge to
    follow the same hammer rules. Progressing the forge should always take priority."). Before 0.5.7 it used Auto forge gear's `Forge.ReserveHammers`;
    now both are 0 by default (no reserve, no run limit) and never copied from Auto forge gear. The reserve, the run limit, a 15 minute limit
    (`ForgeTime`) and at most 6 runs per task run bound it; a run that reached its hammer limit looks again in 20 min, one that ran out of time with
    hammers left goes on in the next round (`ForgeOnRecheck`, 1 min), and the panel is opened again so the
    existing verified Tier Up / Start Upgrade flow reads and presses. Once the upgrade has started nothing forges for crowns any more (Auto
    forge gear keeps its own schedule). Hammers at the reserve first: it says so and looks again in 2 h; time ran out first: the next round (0.5.7; was 20 min); no
    crown balance read: the Auto button is not tapped. Off, or a guard off: the block is not bought and it looks again in 2 h, as before.
    **A grey button whose price was not read (0.3.9).** Live 2026-11-14 at level 22 the grey Tier Up's red price was not read and 0.3.8 only
    waited ("the upgrade button is grey (not enough crowns?)") while the owner forged by hand. Now a grey Tier Up or grey Start Upgrade with the
    gold crown icon beside it (crowns are what is short) forges without a crown goal, in bursts of 3 min (`BurstTime`), and the panel is
    read again after each: a blue button is bought by the verified flow, a grey one gets another burst, up to the 6 runs of a task run
    (then it looks again in 20 min) or the hammer reserve (2 h). A grey button without a crown icon is never forged for: the note says why,
    and the panel's picture is kept (once per level) with the reader's notes. The panel's own crown balance is not needed when the price
    is read (the run watches the top bar's crowns). The reader reads the price beside a grey Start Upgrade too (not seen in the game yet).
- **Review hardening (0.3.0, same day).** A five-lens adversarial review (verified by skeptics) led to:
  - Forge upgrade amounts: the Tier Up price and the crown balance need 2 agreeing OCR attempts, a strict plurality and no rival
    value that 2 attempts also read (0.5.6: readings whose 1s and 7s contradict the printed glyphs are left out first, since OCR read
    "77.1k" as "11.1k"; see SCREENS.md, the top bar's crowns; 0.5.7: when the five usual attempts settle nothing, six more are read and the
    vote runs over all eleven, since "76.6k" came back empty three times, once right and once as "16.6k"); the price must agree with the amount in the button's own words; any price under 1000 or
    without its unit letter beside a balance printed with one is unread; the price is judged at price + one printed unit; a price
    never falls within one run at the same level. The amount regex is atomic ("144kl" is unread, not 14). An unknown screen after
    a press is Attention with that frame, and `Close()` keeps the Attention when the walk Home fails; an unknown claim publishes
    "claimed?"; a claim that returned Home rechecks in 5 min. Home's timer is voted (agreeing readings, else the shortest) and a
    wake from it is capped at 6 h; timer strips parse strictly (`Readers.TryTimerText`: the repaired whole text first, so "sh 50m"
    is 5h 50m).
  - Auto forge gear (since 0.3.6 for non-green items only; a green item is equipped regardless of the band): Equip also needs the pessimistic end of `ItemDelta`'s band (the chosen focus's gain >= 0, damage per
    second not below -MaxDpsLossPercent, survivability not below -MaxSurvivabilityLossPercent), else Leave; there is no Sell-side band rule. The weapon slot is the item with a ranged/melee label; plain
    "Damage" items (gloves) use share 0.25 (band 0.10..0.45). An Equip that loses a skill line is Left. Substats are voted across
    passes and counted against the percent lines seen (a mismatch makes the card incomplete); a value above its roll maximum x
    1.05 is Left. The popup's name plate power must match the own card (0.2%); `Knowledge.OwnCardStaleSinceUtc` (set by the
    engine's Home power check, cleared by a My stats read) blocks decisions; the card may be at most RefreshHours + 1 h old.
    Hammer counts printed with k/m count one printed unit low.
  - Engine: guards are re-applied the moment settings change; `TaskContext.ShouldContinue` (engine running, no Stop, task still
    enabled) is polled by the Forge task before every anvil and Sell/Equip tap, so Stop and switch-off end a run after the
    current item. A forged-item popup at round start goes to the Forge task with `PopupOnly` (no anvil loop, no schedule change,
    skipped while parked). `TaskOutcome.LeftForUser` puts "A forged item waits for you: ..." in the banner, pushes once per item,
    keeps BlueStacks open, and an unchanged left popup is not decided or recorded again; the banner clears when Home is reached.
    A popup left only because the own card is not a fresh read (estimate, too old, power changed: `TaskOutcome.LeftForStats`)
    ends the round with `SafeInput.RestartGame` (0.6.18): only under a trusted forged-item popup with the game in front, no tap,
    `am force-stop` then launch. The game keeps the undecided item waiting on the anvil, so the next round reaches Home, My stats
    (expedited) reads the card, and the forge task opens and decides the item. Not with My stats off, paused, on hold, in a dry
    run, or within 3 hours of the last such restart.
    In 0.6.21 a stats-only popup defers the alert until the guarded restart is refused or the popup returns.
    The original stats-only flag is cached with a held comparison. Its key ignores displayed level alone, which varied between
    12, 112 and 312. Full signatures still apply to OCR confirmation. A complete impossible roll on an unswapped pair
    gets two fresh trusted reads with matching identities, stat keys and values before ordinary policy checks.
    Both forging tasks flag WaitForCard when Home is reachable and stats are unusable. The engine expedites My stats
    once per outstanding request, including after a manual gear estimate, then wakes the waiting task on success.
    An Equip while sorting before the first Start also waits. A run already started keeps its shared hammer budget.
    My stats is expedited after an automatic Equip only when that run made the card an estimate. A chore switched on in Settings is made due.
    Settings number boxes accept grouping separators and k/m/b suffixes and refuse ambiguous input.

## 20. BlueStacks GPU pin (0.3.5)
Running BlueStacks on the primary RTX 5090 interfered with Knell crash testing, so every instance runs on one chosen NVIDIA GPU
(`Settings.BlueStacksGpu`, default `RTX 3070`, matched case-insensitively against the full GPU name; `off` disables it).
`HD-Player.exe` is one exe shared by all instances, so pinning it pins them all. `BlueStacksInstance.Start` (the only place that
starts the player) calls `BlueStacksGpuPin.BeforeLaunch` right before `Process.Start`; it never throws and never blocks the start.
Two independent mechanisms choose the GPU and both are set:
1. Windows per-app GPU preference, `HKCU\Software\Microsoft\DirectX\UserGpuPreferences`, a REG_SZ named with the exe's FULL path
   (HD-Player.exe and HD-GLCheck.exe): `SpecificAdapter=<ven>&<dev>&<subsys>;GpuPreference=1073741824;`. BlueStacks' HD-ForceGPU.exe
   can rewrite it to `GpuPreference=2;`, so it is re-asserted before each launch. Other pairs (AutoHDREnable) are kept, and nothing
   is written when the adapter and preference already match.
2. NVIDIA driver profile setting "Preferred OpenGL GPU" (0x20D0F3E6, string) through NVAPI DRS (`NvApi.cs`, no import library):
   `id,2.0:%08X,%08X,%s - (%d,%d,%d,%d) @ (0)` = PCI device id, bus<<8 | slot<<3, GF/NVS, arch/impl/revision, VRAM MiB. NVIDIA OpenGL
   ignores mechanism 1. The profile is found with `FindApplicationByName` on the FULL player path (the bare name finds the wrong
   "BlueStacks X" profile); if none covers it, the profile "BlueStacks HD-Player GPU" with `hd-player.exe` is created. Saved only if changed.
3. `bluestacks.conf` keeps `bst.prefer_dedicated_gpu="1"` (with 0, BlueStacks' Vulkan picker chose the integrated GPU). That one value
   is edited (other bytes unchanged) only while no HD-Player runs; otherwise it is reported.
A missing NVIDIA driver (`nvapi64.dll`) or a GPU that does not match changes nothing and logs a warning. The pin sends no input and never
stops or restarts an instance: it applies at the instance's next start. The status (read-only `CheckStatus`) is shown in Settings >
BlueStacks GPU. Tests (`tests\Tests.GpuPin.cs`) use `IGpuPinEnvironment` / `INvidiaDriver` fakes and never write the registry, the driver
profile or the conf. The setting lives in settings.json, so Export / import configuration carries it.

## 21. Task info dots (Dashboard)

Every Dashboard task row has a small round "i" button after the task name (the owner, 2026-11-11). Clicking it shows one sentence about what the task
does, under the button; clicking it again, pressing Escape or clicking elsewhere hides it. The same sentence is the button's tooltip and its
automation HelpText (name "What <task> does"); the button is keyboard focusable. The sentences live in one place, `TaskInfo` (`src\Tasks\TaskInfo.cs`),
one sentence each, at most 30 words, and are checked by `tests\Tests.TaskInfoDots.cs` and the UI self-test.

## 22. Switches and check boxes react to any change (0.3.6)

The Dashboard task switches and the check boxes on Settings, Research and Phone (and the view-only Clan, Log and "Show" boxes) listen to `Checked` / `Unchecked`, not `Click`. A change made with the
mouse, the keyboard or UI Automation Toggle (screen readers, automation tools) therefore sends the command or marks the setting touched. When a page
refreshes from the engine it sets the box under a guard (`loading`, or `syncingSwitch` on the Dashboard), so a refresh never sends anything. Checked by
the UI self-test, which toggles through `CheckBoxAutomationPeer` / `IToggleProvider`.

## 23. Clan war and the War tab (0.3.6)

The owner, 2026-11-11: the clan page has a War tab with the day's actions, Days & Results (each day's objectives and points) and Rewards (what a win or a
loss pays for the clan's rank); he asked for a summary of it in Anvil Aide, on a tab after Clan. The screens were captured live the same day
(`research\live-w11\war`, EmberHold [HOLD] on war day 2; the README there has the coordinates). Everything is read-only.

**Screens** (`ScreenId`, appended after `ClanOtherTab` and `AutoRunning`, so stored numbers keep their values): `ClanWar` (the War tab over a running war),
`WarResults` (Days & Results), `WarDay` ("Day N Actions", a popup over a popup) and `WarRewards`. Pixel anchors only: `ClanWar` is the clan page with the
fourth tab selected (the existing tab-bar bands) plus the blue/red split header (41,105,157 / 170,35,35) and the two blue buttons under the list (the header
halves are sampled at x 330..530 and 560..750, between the middle and each side's MVP chip: from 2026-11-16 the opponent's MVP chip covered a quarter of the
old right box and the page went unrecognised). Two-letter clan tags are repaired from "[QXI" / "[QXJ", and a score half that `ReadInt` misses is read from
its glyphs with `WhiteNumbers.ReadGroupedNumber`; a War tab
that shows anything else (no war running) stays `ClanOtherTab`, where only the tab bar and the X can be tapped. The popups are told apart by the close
button's height (FrameFacts measures the red disc, about 7 px above the drawn centre: 1571 / 1488 / 1530) and their own anchors (the header colours and white
table, the white panel over a double-dimmed backdrop, the blue banner over the dark panel).

**Targets and zones** (`Catalog.ClanWar`, `WarResults`, `WarDay`, `WarRewards`): the War tab (`ClanOtherTab.WarTab`, from the Members and the other tabs), on the War
page Rewards, Days & Results, the Members tab and the clan X; on War Results each day link (`WarResults.Day1..6`, x 240) and the X; on a day popup and on the rewards
popup the X only. Everything else is forbidden by `Catalog.Carve`, which tiles a screen minus its few holes into zones: the header, the rows (text), the red back
arrow, the MVP chip, the rewards popup's Collect button (0.3.14: open only for the verified blue Collect after a war, see below), its info "i" and the milestone track. Rewards and the day links verify their word by OCR (and the day link its
grey row), so a different button in the same place is refused. The War page's list scrolls only when a drag starts inside it (live 2026-11-11 06:43: drags in the side margins moved nothing, so
the first 10 of 19 rows were read; a hand-made 1.5 s drag from x 540, y 1350 to 950 scrolled it nine times with no other effect, the rows being plain text). So `ClanWar.List` is a
corridor through the middle of the rows (x 500..580, y 940..1360, inside the rows' viewport y 628..1415, clear of the header, Rewards, Days & Results, the back arrow and the tab bar).
The page keeps a forbidden zone `WarRows` over the corridor with `Zone.DragCorridor = "ClanWar.List"`: only that corridor's slow drag may pass through it (SafeInput skips it for that corridor alone), every tap, manual or not, is still refused there, and no other zone is opened. The corridor
carries `MinDragMs = 1500`: `SafeInput` refuses a faster drag (and any drag under 12 px), so it can never be taken for a tap. The task drags 400 px (y 1350 to 950) per page and
the old side margins are gone. A day popup's list is dragged in the panel margins (`WarDay.ListLeft/Right`, x 159 worked live) because the popup rows lie inside the panel.
After each drag the before and after frames must differ; a page that adds no new row is the end of the list; a drag that moves nothing on the first page ends the read with
"the list did not scroll" and the first page. The summary says "N of today's actions read, the list was complete" (or "may not be complete").

**Readers** (`Readers.War.cs`, every value read several ways and voted): the header (day, both scores, both clans' tag, name, tier and server, our MVP, the day's time
left), the fully visible rows of a list (a row shorter than 58 px is cut off and skipped), War Results (the day's worth, the winner's tag, the MVP avatar), a day popup (its rows
and, for a finished day, the Result line) and Rewards (total points, winning or losing, the six amounts by icon order, the Collect timer, a blue Collect button as "ready").
Findings from the captures: Windows OCR cannot read a lone digit or the opponent's lone "0", so numbers are read in context (the whole score bar; the whole table row) with
white-ink preparation (`InkKind.White`); it reads some capitals of this font as lower case (words get their capital back); the closing bracket of a clan tag comes back as I, l or J
(repaired); the green timer font reads "ISh 11m" (repaired to 15h 11m). The dash of a row whose points depend on the result ("Defeat rival clan members") is an outlined bar
that OCR does not read: a short, wide blob of dark pixels means "varies". The "1 : 0" days-won counter is not readable at all, so days won are counted from the Winner column. The
milestone track of the rewards popup scrolls sideways and is not read. The README counted 14 rows for day 2; the captures hold 19 (2 + 5 + 6 + 6).

**Task "Clan war"** (`ClanWarTask`, id `clanWar`, off by default): Home -> clan icon -> (the War tab if the page opened on another) -> header -> today's rows with slow drags until a page
shows nothing new -> Days & Results -> for each day that is new, or not over when last read, its popup (rows scrolled to the end, and the Result line) -> Rewards -> Home. Today's
objectives are the page's own list (no popup); a day read once is not read again while the opponent stays the same, because the objectives do not change during a war. The game is
always taken back to Home through the verified X buttons (`LeaveToHome`, also after a failure or a stop), the same leave-safety as Clan activity. A list is only called complete
when a later page showed nothing new: a page with no readable row, or a drag that jumped past rows, leaves it marked incomplete. The clan page opens on the tab used last, so Clan
activity (and its failure path) copes with opening on War. No War page (the tab shows no war; a page that is still loading is waited for 6 seconds first) is "NothingToDo" and keeps the earlier numbers marked `InWar = false`; not in a clan is the 12 hour recheck of Clan activity. It runs every `ClanWar.EveryHours` hours
(default 3) and the scheduler makes it due after the daily reset (the war's day changes at 00:00 UTC, with the usual grace). Result: `Knowledge.ClanWar` (`ClanWarSnapshot`), saved in
`knowledge.json` as the section `clanWar`. It is switched on from the Dashboard row (`setTaskEnabled`) or in Settings > Clan ("Read the clan war", "Read the war every N hours");
the demo host and `FakeRemoteHost` carry a sample war and task row, so the phone status now lists ten tasks.

**War tab** (`WarPage`, after Clan): a card with both clans, the score, "Day N of 6 . time left . war points . MVP" and Run now (0.3.10: the day and the time left by the clock when the reading is old);
"Actions by day" (0.3.12, the owner: "arrows so you can cycle between the days ... so you can plan ahead"): ◀ ▶ and a button per day step through every day's objectives with their points (a gem action
says "Anvil Aide never does this"). It opens on today (`WarPage.DefaultDay`: the day by the clock; after the war, the last day) and again whenever the tab is opened or a day ends. Today's
button is filled in the accent colour and says "Day N · today"; the day shown is outlined and bold; the title carries a tag (TODAY, TOMORROW, IN N DAYS, WON, LOST, OVER) and a line with
the time left, when the day starts, or who won it and its Result. The day that was read uses the page's own list (`TodayActions`), the others their Days & Results list (the lists do not
change during a war). This card replaced the 0.3.6 "Coming days" fold list. Then Days & Results; the rewards with the Collect timer; "Last read ... ago". The page never taps the
game: Run now only queues the task. The Dashboard row of the task has the info dot sentence in `TaskInfo`.

**0.3.10, war day 6** (live 2026-11-14/15, `research\live-w15`). The last day starts both scores again at "0 : 0". OCR returns nothing at all for a lone "0", even
in the context of the whole bar, so every read failed for 11 hours ("a score was not read") and the War tab kept showing day 5 as today. Now:
- `ReadWarScores` gives each number of the bar to the side its OCR word stands on (centre left or right of x 540), so a side that is not read is never filled with the
  other side's number. A side still missing is read on its half with `WhiteNumbers.ReadInt` (white glyphs behind an "88" context).
- `WarRowsRead.ListEnds`: nothing cut off or skipped, and more than a row's height of empty list under the last row. Then `ScrollRows` does not drag at all. Day 6 shows
  two rows and an **Attack** button (it starts a fight; it is inside the War page's forbidden zone, clear of the drag corridor).
- A failed try keeps the last reading and records `ClanWarSnapshot.LastTryUtc` / `LastProblem`. A navigation failure or an unreadable page does this; a stop or
  a dry run does not. A successful read sets `LastTryUtc` to its read time.
- The War tab works out the day from the clock: `WarPage.DayByClock` is the day read, plus one for each day end since (`DayEndsUtc` plus 24 h steps). One past the last
  day means the war should be over. When that day is later than the day read, or the last try failed, a note says so. The Days table marks the clock's day as today,
  and earlier open days "over, not read yet".
- War points as the game's War Results counts them (the Worth of each day won, "9 : 0"; `WarPage.WarPoints`) replace "days won" in the status line.
- The Result line of a finished day ("[HOLD] 1,330,568 vs 0 [ASHEN]") is read by ink colour. `WhiteNumbers.ReadGroupedNumber` with `BlueInk` keeps the blue glyphs after
  the widest gap (after the tag), and with `RedInk` the red glyphs before it. A whole reading counts only with one digit per digit glyph. Otherwise the number is read
  group by group between its commas: OCR returned nothing for "1,330,568" whole, but reads "1", "330" and "568". The line's text is the fallback for each score.
  `ReadDay` keeps the first page whose Result line was read in full.

**0.3.12, Mondays** (live 2026-11-15/16, `research\live-w16`). The week's war and PvP season end at the reset that starts Monday (00:00 UTC) and the next ones begin a
day later. 0.3.11 knew neither page: the war's Final Result was `ClanOtherTab` ("No war is showing") and the ended league was Unknown (the PvP task failed every round).
- `ScreenClassifier.WarPage` also accepts a header with one half navy (blue + navy: we won; navy + red: assumed for a lost war) and sets `Classification.WarEnded`;
  both halves navy is still another tab. `ReadWarHeader` then reads `ReadWarFinal`: the sides and MVP, who won (the navy half, agreeing with a "WIN" read on that side),
  the final war points ("13 : 0"), the tier points ("+5 Tier Points") and "Next War begins in" (the timer drops a zero unit: "13h 57s" is 13h 0m 57s).
- `ClanWarTask.ReadEndedWar` keeps `InWar` true and sets `Ended`, `WonByUs`, `FinalOurs`/`FinalTheirs` (counted from Days & Results when the header was not read),
  `TierPoints` and `NextWarUtc`; it reads Days & Results with every day over (so day 6's Result line too) and the Rewards popup ("Your clan won this week's War!",
  `RewardsCollected` from "Rewards collected!"). There is no action list. The next run is due when the next war begins plus 5 minutes (`AfterTheWar`); a missing or
  unlikely timer falls back to the usual interval. Summary: "The war is over: [HOLD] won 13 : 0 against [ASHEN] (+5 tier points), 6 : 0 in days. The rewards were
  collected. The next war begins in 13h 0m." 0.3.12 never pressed Collect (0.3.14 does, after the war, see below).
- The War tab shows "13 : 0", "The war is over · your clan won · +5 tier points · next war in 13h 00m · MVP Vessia", "Final war points" in Days & Results, "Your clan
  won the war, and each player got:" and "The rewards were collected."; once the next war has begun a note says the page shows the war that ended.
- PvP: `ScreenClassifier.SeasonEndedBand` (the pinned band bare grey, no blue, black text in its middle) makes the page `PvpLeague` with `Classification.SeasonEnded`; the
  league reader sets `PvpLeagueInfo.SeasonEnded` and `NewSeasonIn` ("New Season in: 13h 1m"). `PvpTask.SeasonOver` goes home and is due when the new season starts plus
  5 minutes (after the daily reset when the time was not read): "The PvP season has ended (Platinum League, rank 17, 77 stars), so there is no one to challenge."
- Not seen yet: a lost war, the new season and the next war's first day, the league's gift icon, and the "Update required!" dialog (still an unknown screen: no tap).
- Tests: `tests\Tests.Live16.cs` (groups `Live16Screens`, `Live16Readers`, `Live16PvpTask`, `Live16WarTask`).

**0.3.14, collecting the war rewards** (the owner, 2026-11-16: "Yes" to pressing Collect after a war; collecting costs nothing). The blue Collect after a war has not been
seen live (the owner collected by hand that Monday), so every rule below is strict and everything else stays refused.
- `Catalog.WarRewards.Collect` (540,1372; rect 450..630 x 1342..1402) with the verifier `Readers.WarCollectProblem` (null = may be pressed): a trusted `WarRewards`
  popup; the won or lost wording ("won this" / "lost this"), never "currently" or "when the war ends"; at least 45 % bright blue in 440..640 x 1335..1395; the label read
  four ways as "Collect" with no time, digit, "Collect in" or "collected"; no pink gem pixel (over `SafeInput.GemPixelLimit`) in the button plus 30 px; the dark panel
  at least 97 % near-black at 165..410 and 765..915 x 1320..1420. SafeInput's own gem check still applies.
- Zones: `WarRewardsContent` is carved around the X and the Collect rect; the Collect rect itself is a conditional zone `WarRewardsCollect` that applies unless
  `WarCollectAllowed(facts)` (the same verifier), so a manual tap there is refused just the same whenever the button is not the verified one.
- `ClanWarTask.TryCollect`, only from `ReadEndedWar` (`ReadRewards(..., afterWar: true)`), only when the reader saw a blue button and no "Rewards collected!":
  - nothing when `ClanWarOptions.CollectRewards` is off (Settings > Clan "Collect the war rewards", on by default; old settings files load with it on), or after
    `MaxCollectPresses` (2) presses for this war (`ClanWarSnapshot.CollectPresses`, carried over while it is the same war);
  - one tap, then up to `CollectReads` (8) reads `CollectPauseMs` (750 ms) apart for "Rewards collected!": `RewardsCollected`, `CollectedByUs`, `CollectedUtc`;
  - otherwise the round ends with attention: a popup still showing the blue button (or no "Rewards collected!") says so and the war is read again after
    `CollectRetry` (1 hour); any other screen is saved to diagnostics ("after war collect"), nothing more is pressed on it, and the navigator's usual rules apply.
  - `ClanWarSnapshot.CollectProblem` keeps why the rewards still wait; the summary says "Anvil Aide collected the rewards: 265 hammers, ..." or "The rewards wait
    to be collected: <why>.", and the War tab "Anvil Aide collected the rewards 20m ago." or "... did not collect them: <why>.".
- A running war never presses Collect (`afterWar` is false), even if the button looked blue.
- Tests: `tests\Tests.WarCollect.cs` (groups `WarCollect`, `WarCollectTask`): the painted ready popup passes and Collect, the X and a manual tap on it are accepted;
  the grey and collected popups, a blue button on the running war's popup, "Collect in: 4d 15h", "Collect 50", "Collected", "Buy", no label, a pink gem on or beside it,
  a second button, a green button, Home, an unknown screen and no OCR are all refused; the task collects once, says what it got, does nothing when it is off, presses at
  most once a round and twice a war, stops on an unknown screen after the tap, and never presses during a running war. `--self-test-ui` checks the War tab's lines.

**Tests**: `tests\Tests.ClanWar.cs` (groups `ClanWarScreens`, `ClanWarCatalog`, `ClanWarReader`, `ClanWarTask`, `ClanWarEngine`) on the real captures: classification of every captured frame,
the target and zone sweeps, exact reader values, the task on a scripted game that ends Home on every path (first read, second read, other tabs, no war, not in a clan, a list that does not
scroll, an unreadable header, a stop, a popup that does not open, a dry run), persistence and scheduling. The War tab is checked in `--self-test-ui`.
`tests\Tests.Live15.cs` (groups `Live15War`, `Live15WarTask`, `Live15Clan`, `Live15ClanTask`) covers 0.3.10 on the 2026-11-14/15 captures: day 6's header, rows and
Attack button; the Result lines of days 1, 3 and 5; a failed try that keeps the old reading; the member corridor; every page of the 11-member list; the merge; and
the scan that scrolls to the end.

## 24. The game's announcements (0.3.7)

Live 2026-11-11 04:39-06:36 the game showed an info popup, "Skin Giveaway!" (a Discord giveaway text and ONE blue Okay, no X, nothing to buy), over Home and the
forged-item popup. 0.3.6 did not know it, so every round failed with "The game did not start (the screen shows Unknown)" for two hours: correct by the rules (an
unknown dialog is never tapped), but wrong for a harmless notice. The game's publisher shows such announcements from time to time with other titles and texts, so the
KIND is recognised, narrowly (`ScreenId.Announcement`, appended at the end of the enum; evidence `research\live-w11\announce`, SCREENS.md "Game announcement").

- **Shape** (pixels, `ScreenClassifier.Announcement`, after the maintenance notice rule): a centred white panel with a dark outline over a dimmed backdrop (no red close X,
  so it is a popup with no round close button), found around ONE solid blue button (about 290x130, every row of its face mostly blue); no second button, no coloured pixel or
  pink gem pixel anywhere else in the panel, no solid blob besides the button, both top corners plain white. Anything extra or missing leaves it Unknown (never tapped).
  An emoji at either end of the title line is part of the title (`TitleLine`; live 2026-12-24, "Holiday Giveaway - Round 2!"): the line must be centred, without a hole over 40 px and
  clear of the panel's sides, which a close X in a corner never is. The panel's top and bottom edges must be edges across its whole width, so a mark on a margin column is not taken for one. The gem pixel test still covers the whole panel.
- **Words** (Windows OCR, `AnnouncementWords`): the button reads Okay or OK (a slip allowed, nothing else on it). The title is the first line, the body the rest. The words are used
  only to REFUSE: buy, purchase, spend, cost, price, pay, gem(s), diamond(s), confirm, sure, offer, shop, store and similar words, a currency sign ($ and others), a number next to a
  currency word (500 coins, gems 5), and the maintenance notice's denied words (account, update, login, ...; "Account > Settings" is allowed, it is the way to the game's Discord link). "Make sure to", "Round 2" (one letter from "pound") and "prize" (one letter from
  "price") are ordinary words here and do not refuse. A refused popup is an Unknown answer that carries the reason
  (`Classification.AnnouncementRefusal`, title and text); the round fails with "The game shows an announcement that Anvil Aide leaves alone (...): close it yourself.", the frame
  is saved (round-failed) and the phone is told at once. Without OCR nothing is accepted.
- **Closing** (`Navigator.GoTo`): at any step, a trusted Announcement is closed by ONE tap on `Catalog.Announcement.OkayAt(button)` (blue face and the word Okay/OK re-checked on the
  fresh frame, then the usual SafeInput checks: screen, forbidden zones, gem pixels). The walk waits for the panel to go; if it is still there, the walk stops (`Blocker.Stuck`) and
  the popup is not tapped again until `Navigator.NewRound()` (called when a round starts), so a stuck popup costs one tap per round. After the close the walk continues where it
  was (a forged-item popup under it is left for the forge logic as before). A dry run records the tap only.
- **Setting** Settings > Safety "Close the game's announcements" (`Automation.CloseAnnouncements`, default on; an old settings file without the field loads with it on). Off: the
  announcement is left on screen and the walk stops with `Blocker.Unknown`, as for any unknown dialog, and the phone is told.
- **Record**: each close is logged at INFO ("Closed the game's announcement "Skin Giveaway!" (Okay)."), its frame is saved to diagnostics before the tap (a file named
  `<time>-announce-<title>.png`) and the last five titles are kept in `Knowledge.Announcements` (`knowledge.json`, section `announcements`) for the Dashboard card "Game announcements".
- **Tests**: `tests\Tests.Announce.cs`, group `Announce`: the three real frames (over the forged-item popup, over You Died, fresh) are Announcements and the frame after Okay is not; a sweep
  of every other PNG under `research` finds none; synthetic edits of the real frame (a second button, a grey button, a red or black X, a gem, a Confirm label, an off-centre panel,
  buying words) are refused; the navigator and the engine on scripted devices tap only Okay, once, and reach Home; with the setting off nothing is tapped.

## 25. The forced update page (0.3.13)

Live 2026-11-16 05:17 the game showed its forced update page: a dark full screen, "Update required!", "Please update your game to continue playing.", one wide blue
Update button and a small blue Support button. 0.3.12 did not know it, so every round failed as "an unknown screen" and the back-off ladder ran. Nothing on that
page may be pressed: Update opens the store, Support opens a help page, and the game is updated by hand in BlueStacks. So the page is recognised only so that the
engine can wait calmly (`ScreenId.UpdateRequired`, appended at the end of the enum; evidence `research\live-w16\w16-update-required.png`, SCREENS.md "Update required").

- **Shape** (pixels, `ScreenClassifier.UpdateRequiredLayout`, tried in `TextBlockers` when at least 80 % of the frame is dark, before the word blockers):
  - one solid blue box, the Update button, centred between y 600 and 1400 (280..380 x 80..140, at least 70 % blue);
  - one small solid blue box, the Support button, centred below y 1500 (110..230 x 40..95, at least 55 % blue);
  - near-black on both sides of Update;
  - no other blue, no red and no pink gem pixel anywhere on the frame.
- **Words** (Windows OCR): the buttons read exactly "Update" and "Support" (`ScreenClassifier.ReadsWord`, one slip allowed), and the text above Update reads
  "update required". Without OCR, or with anything missing or extra, the page stays Unknown (also no tap).
- **No target**: `Catalog.NoTapScreen(UpdateRequired)` is true, so SafeInput refuses every catalog tap, manual tap and swipe with `Refusal.NoTapScreen`. The catalog has
  no target on it.
- **Blocker**: the navigator stops on it as `Blocker.UpdateRequired` (it is in `Look`'s list of blocker screens). A task that meets it after a tap
  (`TaskHelpers.KnownBlocker`) or through the navigator (`TaskOutcome.FromNav`) stops the round with the same blocker.
- **Engine** (`EngineHost.NoteUpdateRequired`, the same calm handling as the server maintenance):
  - The round ends quietly, on the way home (`HomeResult.UpdateRequired`) or after the task that met it. It does not count as a failed round: no error state, no
    back-off ladder, no "cannot start the game" message.
  - The attention banner says `EngineHost.UpdateRequiredText`: "The game needs an update. Update Forge Master in BlueStacks, then press Resume." The activity line says
    when it looks again.
  - The phone is told once per episode (attention kind, "Forge Master needs an update"). The first frame is saved to diagnostics as `<time>-update-required.png`.
  - The next round looks again after `UpdateRequiredRetryMinutes` (30), through `roundRetryAt`. Rounds in between do not run, so nothing spins. Resume clears the banner
    and looks at once; if the page is still there, the banner comes back without a second message.
  - A round that reaches Home, or the passive watch seeing Home, ends the episode (`ClearUpdateRequired`): the banner goes and the rounds run on their timers again.
  - BlueStacks is not closed between rounds while the banner is up (`ShouldClose` keeps it open while any attention is set).
- **Tests**: `tests\Tests.UpdateRequired.cs`, group `UpdateRequired`:
  - the capture is UpdateRequired and its title is read; without OCR it is not;
  - a sweep of every other PNG under `research` (287 pictures) finds none;
  - on a FakeDevice showing the page, a target of every screen, two targets placed on Update and Support, 39 manual taps (the button centres included) and two
    swipes are all refused, and nothing reaches the device;
  - edits of the real frame (a third or second blue button, a blue mark, a gem, a red X, another title, a Buy or Shop label, no Support button, Update moved to
    the side) are not the page, and the navigator taps nothing on them;
  - the engine rig: no tap, no task, one message, no round for 30 minutes, then one round and still one message; after the update the task runs and the banner
    goes; Resume looks at once; the page in the middle of a round stops it after that task.

## 26. Pets: the best three and stat goals (0.4.0)

The owner, 2026-11-19: "scan currently owned pets and find a combination of three that would be the best picks ... enter their goal stats in order".
He did not want it "to sacrifice a 20% double item for a 3% crit item just to satisfy crit", and gear decisions should check against the goals too.

- **Data**: `PetCard` (rarity, name, flat damage and health, substats, Equipped), `PetInventory` (`Knowledge.Pets`, persisted in knowledge.json),
  `GoalOptions` (`AutomationSettings.Goals`: ordered `StatGoal` list, at most 8, Step 0.6, StrengthWeight 1, UseForGear on) and `PetOptions`
  (`AutomationSettings.Pets`: Enabled, RefreshHours 24, AutoEquip off).
- **Scoring** (`Combat.GoalScore`): goal i weighs Step^i and is worth weight x 100 x min(total, target) / target. Strength is added as StrengthWeight x
  `StrengthPoints` = 50 x (ln(1 + damage change) + ln(1 + survival change)), each change capped at +100%: about one point per percent for everyday
  changes, while the combat model's runaway numbers cannot outweigh the goals (a Lifesteal set modelled +2471% survival in the tests).
- **Planner** (`Combat.PetPlanner.Plan`): every set of up to three pets is valued with the combat model (the card with the worn pets' substats swapped
  for the set's, flat damage and health scaled by the set against the worn pets). Large rosters are cut to the worn pets and the best per goal, per
  flat stat and alone. The best set must beat the worn set by a margin, or it is `AlreadyBest`. The plan carries a summary, a before/after line per
  goal, the strength line, warnings (incomplete scan, no card, missing pets) and the next best sets. A 76-pet roster plans in under 3 s.
- **Task** (`Tasks.PetTask`, after My stats): runs when the scan is older than RefreshHours, the last scan was incomplete, or an equip was asked. It
  goes to the top of the grid, waits out the power toast, opens each new tile (keyed by column and measured scroll offset), reads the popup and closes
  it with its X, then scrolls and measures the shift. No move ends the list; a shift it cannot measure stops the scan as incomplete.
  Since 0.5.3 the scan and the equip walk page with `Tasks.GridWalk`, shared with the mount scan (section 28): `Readers.PetGridShifts` gives every
  row alias (165 px apart) that lines the frames up, a page the frames cannot decide opens a tile whose pet differs between the aliases, and the drag's
  usual reach decides only when no popup can. The page drag is (100,860)->(100,660) in 1200 ms, about 265 px a page live. Before 0.5.3 a single
  confident shift over look-alike rows read 10, 24, 82, 84 and 168 pets of one list (live 2026-11-19..25); the capture in `research\live-w25\pets`
  holds 71 pets, read in full with both drags.
- **Equipping**: only with the `pets` guard, open while AutoEquip is on or while an Equip these pets request (`EngineHost.EquipPets`) is pending, and
  never on an incomplete scan. Worn pets not in the best set are removed first, then the new ones equipped, each found again by walking the grid and
  matching the popup's read. Upgrade (a forbidden zone), Slot +1 and the eggs are never pressed.
- **Gear** (`GearPolicy`): with UseForGear and a card, a Sell becomes an Equip when goal points plus weighted strength points reach GearMinPoints and
  every Equip safety rule holds; an Equip becomes a Sell when it sets the goals back more than its strength adds.
- **UI** (`PetsPage`): the best three with reasons, warnings and alternatives, replanned off the UI thread when the scan, the card or the saved goals
  change; the saved goals (read only, with Edit goals); Scan pets now; Equip these pets; and every pet read, equipped first. Since 0.4.1 the goals are
  edited in Settings > Stat goals (one form field for the ordered list, plus Step, Strength weight and UseForGear), saved and reverted with the rest of
  the settings (the owner, 2026-11-19: "Stat Goals should be either in gear ... or its own tab in settings"). Settings > Pets and eggs holds Hatch eggs
  (`Eggs.Enabled`) and the pet scan (`Pets.Enabled`, RefreshHours, AutoEquip) as separate switches ("The egg scanner and recommender should be its own
  toggle separate from simply hatching eggs").
- **Tests**: `tests\Tests.Pets.cs`: `PetsScreens`, `PetsCatalog`, `PetsPlanner`, `PetsGear`, `PetsStore` and `PetsTask` (the whole 81-pet live grid
  read once from the captures, no unasked equip, the guard, removes before equips; since 0.5.3 also the whole 71-pet live list of 2026-11-25 with
  the new drag and the old fling, each place opened once, the end confirmed).

## 27. Which item did you keep (0.4.1)

The owner, 2026-11-19: "When Gear is comparing two pieces of gear I should be able to pick (in AA) which item I kept and have it automatically recalculate my
stats so I don't have to re-run my stats each time I get a new piece of gear."

- **Data**: `GearCompare.Kept` ("new" / "equipped" / null), `KeptUtc` and `OwnCardBeforeKept`, persisted with `Knowledge.Gear`.
- **Logic** (`BattleGear.MarkKept`, through `IDesktopHost.MarkGearKept`; no device input): "new" publishes the comparison's hypothetical card as the
  own card, the same way as after Auto forge gear's own Equip (`AfterEquip`: Source "hypothetical", not Complete, the read time and power of the card
  before). When the own card is no longer the one compared (an earlier item was kept), the swap is computed again from the card held now, so keeps chain.
  When My stats read a real card after the item was seen, that card already shows the gear and is left alone. "equipped" changes nothing, except that
  it restores `OwnCardBeforeKept` while the estimate it replaced is still the own card. The popup's passive-watch signature is re-marked with the new
  card so a popup still on screen is not compared again against a card that already wears it. Items Auto forge gear equipped or sold are refused.
- **Safety**: the estimate is never decided on by Auto forge gear (`ForgeTask.OwnCardNeeded` refuses a hypothetical card); the old power stays on the
  card, so the engine's Home power check asks My stats to read the real card again.
- **UI** (`GearPage`): "Which did you keep?" with I kept the new item / I kept my old item under the comparison, the chosen one ticked and disabled.
- **Layout** (`GearLayout`, pure text, tested in `GearLayout`): the owner, 2026-11-19, of the old Explanation paragraph: "This is a large block of text
  that needs to be easier to read." The card shows `Headline` (one verdict line), `Swap` (Lv.46 -> Lv.73, or the item it replaces), `Rows` (Stat | Now |
  With this item | Effect: every stat once, in the Damage per second or Survivability group of its larger effect with the smaller one as "also ...",
  biggest first, the no-effect stats last with their reason), `Totals` (one line) and `Footnote` (EstimateNote, warnings and "measured on its own",
  each sentence once). `ItemDeltaResult.Explanation` is unchanged for the log, notifications and the phone.
- **Tests**: `tests\Tests.GearKept.cs` (`GearKept`, `PetsEggsSplit`, `GoalBuild`); the UI self-test presses both buttons on the demo comparison.

### My build: ranged or melee (0.4.1)

The owner, 2026-11-19: "Stat Goals should also have a spot where you can choose to be ranged or melee so weights for melee dmg or ranged dmg can be
calculated properly."

- **Data**: `GoalOptions.Weapon` ("auto" / "ranged" / "melee", default "auto"; anything else normalizes to "auto").
- **Logic**: `GoalOptions.CardFor(card)` returns a copy of the card with the chosen weapon kind ("auto": the card itself). It is the card judged by
  `PetPlanner` (which also warns when the choice differs from the weapon read), `StatWeights` on the Gear page, and `BattleGear.Compare` /
  `MarkKept` (so `ItemDelta`, Auto forge gear's decisions and the kept-item estimate use it). The published estimate (`AfterEquip`, `MarkKept`)
  keeps the weapon that was read unless the new item is a weapon whose kind was read. Odds and PvP keep the card's own weapon.
- **UI**: Settings > Stat goals > My build (Follow my weapon / Ranged / Melee), applied before the goal list, which refuses a goal on the other
  build's damage stat. The Pets page names the build above its goal weights.

### Startup and updates

A cold start enters the shared launcher when it is installed. The running app owns its existing single-instance mutex. A candidate signals readiness after the engine starts and the window renders. Demo, self-test and Restart continue through their existing app paths. The update store is separate from emulator and settings data.

## 28. Mounts: the best mount for the build (0.5.0)

The owner, 2026-11-25: "Can I get a 'mount finder' so to speak like we have the 'Pets' option that will find the best mount for my current build".
A mount is drawn and valued like a pet (rarity, name, flat damage and health, two substats), with one slot, so the Pets machinery is reused.

- **Screens** (SCREENS.md, "Mounts popup and mount info popup"): `ScreenId.Mounts` (a popup over Home, red X at y 1552) and `ScreenId.MountInfo`
  (the pet popup's panel over the Mounts popup, so Dim2). `Navigator` reaches Mounts from Home by the mount tile (`Catalog.Home.Mount`).
- **Data**: `Knowledge.Mounts` is a `PetInventory` (its list is still named `Pets`), persisted in knowledge.json under "mounts", apart from the pets.
  `MountOptions` (`AutomationSettings.Mounts`: Enabled on, RefreshHours 24 (1..168), AutoEquip off, MinImprovementPoints 1).
- **Planner** (`PetPlanner.PlanMount`): `Plan` with `PlanKind.Mount`: one slot, every mount a candidate (no roster cut), and the words "mount" instead
  of "pets" in the summary, reasons and warnings. Goals and the strength line work as for pets. On the live roster (121 mounts) the equipped Common
  Lily Pad (+33.4% Attack Speed, +14.1% Health) is the pick for strength alone: rarity's flat values are small next to the card's.
- **Task** (`Tasks.MountTask`, after My stats): `PetTask`'s scan on the Mounts grid (whole tiles only, keyed by column and measured scroll offset; a
  shift it cannot measure ends the scan as incomplete), then the plan. Equipping needs the `mounts` guard, open while AutoEquip is on or while an
  Equip this mount request (`EngineHost.EquipMount`) is pending; the worn mount is removed first, then the pick equipped, never on an incomplete scan.
  The `pets` guard does not open it. Summon x1, the x1 toggle, the "i", the key plus and Upgrade are forbidden zones and never pressed; the
  padlock only with Auto lock (section 30).
- **UI**: a Mounts tab after Pets (`MountsPage`: the best mount, reasons, warnings, alternatives, the goals line with Edit goals, Scan mounts now,
  Equip this mount, every mount read) and a Mounts section in Settings (scan on/off, refresh hours, Auto equip; on the Mounts card from 0.5.1, section 29).
- **Tests**: `tests\Tests.Mounts.cs`: `MountsScreens`, `MountsReader`, `MountsCatalog`, `MountsPlanner`, `MountsStore` and `MountsTask` (the 121-mount
  live grid read once from the captures, no unasked equip, the guard, remove before equip, dry run).

### The scan reads every mount (0.5.1)

The owner, 2026-11-25: "There are a lot more than 65 mounts in my mounts tab. Can you fix the mount scanner so it properly detect every single mount?"

- **Cause**: a row of look-alike tiles (grey Commons of the same mount) lines up at more than one shift, 152 px apart. The 0.5.0 drag (330 px in
  900 ms) flung the grid by up to 498 px, so the measured shift could be a row alias, or out of reach, and the scan stopped early or keyed mounts twice.
- **Shifts**: `Readers.MountGridShifts(before, after)` returns a `MountShift`: the best shift, the other shifts that still line up (its aliases) and
  `Clear` when the best plainly wins. `Registration.Profile` gives the grey difference at every shift, for callers that tell repeating rows apart.
- **Probe**: when the shift is not clear, `MountTask` opens up to `MaxProbes` (3) tiles whose mount differs between the candidate shifts, one at a time,
  until a popup leaves a single shift. From 0.5.2 only a known, different mount rules a shift out; a match proves a shift only for a mount seen once
  (the live list holds many identical Lv. 1 duplicates: research\live-w25\scan2, where the old rule kept the wrong alias and read 116 of 121). A new
  place opened this way is kept as read. Only when the
  frames and the popups both stay undecided does the drag's usual reach decide.
- **Drag**: a page is (158,1150)->(158,950) in 1200 ms (less fling). Limits: 120 pages, 600 mounts; reaching a limit leaves the scan incomplete with a note.
- **Tests**: `tests\Tests.MountsScroll.cs` (`MountsScroll`): synthetic grids of look-alike rows, flung drags and long lists, with `MountTask.ReadPopup`
  standing in for the popups.

## 29. Task settings on the Dashboard cards (0.5.1)

The owner, 2026-11-25: "can we make the tasks collapsible and move a lot of the settings to the respective category? The 'Pets' task can go under the
'Eggs' task, too, and it can just be a button to scan pets like how mounts scanning is setup."

- **Form**: `App\SettingsForm.cs` holds the field model (Load, Apply, Touched) and the controls (check, number, text, choice, secret, heading, note,
  warning) that Settings and the cards share. Only touched fields are applied, on a fresh `GetSettings()` copy, so a card save never writes back a
  value another card or the phone changed.
- **Cards**: `App\TaskSettings.Build(form, taskId)` adds one task's options to its card body. The card's switch still owns the task's Enabled flag
  (`RemoteCommands.SetTaskEnabled`). A card opens from its arrow or its name; the open cards are kept in `UiPrefs.OpenTaskCards`. Each card has
  its own Save and Revert; a refresh never reloads a card with unsaved edits, and Restart and Exit save them (`DashboardPage.SavePending`).
- **Pets under Eggs**: the pets task has no card (`DashboardPage.Hidden`); the Eggs card holds the pet scan options, the last scan's result and
  **Scan pets now** (`RemoteCommands.RunNow` with the pets task). `UiContext.OpenTaskCard(id)` opens the card that holds a task's settings.
- **Settings** keeps the stat goals, notifications, this window, rounds, safety, advanced connection and the GPU pin.
- **Tests**: `SelfTest` checks every card has a body and starts closed, opens and closes them, finds each card's options, and saves and reverts
  a card edit through the host.

## 30. Auto lock for mounts and pets (0.5.5)

The owner, 2026-11-25: "Can the Mounts task have an option to automatically lock any mount that has a stat that's in the top X% of its roll potential?
Same for Pets." and "Locking just requires pressing the lock icon at the top right of a mount/pet popup".

- **Settings**: `PetOptions` / `MountOptions` `AutoLock` (off) and `LockTopPercent` (10; kept within 0.1..50), on the Eggs and Mounts cards.
- **The share**: `StatRanges.TopPercent(stat, value)` = (max - |value|) / (max - min) x 100 on the SecondaryStatLibrary range (the same ranges as
  gear; Skill Cooldown is read by its size). `StatRanges.BestRoll` picks the best-placed substat within the share.
- **Reading**: `Readers.PopupLocked` on `Layout.PetInfoPadlock`: blue square = unlocked, black padlock on white = locked, anything else unknown.
  `PetInfo` / `MountInfo` copy it to `PetCard.Locked`.
- **Pressing**: `Catalog.PetInfo.Lock` / `Catalog.MountInfo.Lock` (tap inside the blue square; holes carved in the popups' content zones just for it).
  Their verifier refuses a locked or unclear padlock, so a press can only lock. Guards `pet-lock` / `mount-lock` are derived only while the scan and
  Auto lock are both on. `Tasks.AutoLock.Apply` runs on each popup the scan opens, after reading it: it presses once and polls the padlock
  (8 x 300 ms); an unconfirmed lock is saved to diagnostics ("lock-unconfirmed") and the scan goes on. A refusal is noted, never retried.
- **Results**: `PetInventory.LockNote`, `LockFailed` (0.6.11: the cards it could not lock) and `LockTopPercent` (the share of the scan that locked).
  The task's summary gets the counts only ("Locked 40 mounts."); the names are behind Show locked on the Pets and Mounts tabs (section 36). A fresh scan is repeated when Auto lock is on
  and no scan locked with it yet, or the share was widened (`AutoLock.ScanDue`).
- **Tests**: `tests\Tests.AutoLock.cs`: `AutoLockReading` (padlock on the live popups, the share maths, settings and guards), `AutoLockTargets`
  (guards, refusals on locked popups, forbidden zones) and `AutoLockTask` (the 121-mount grid with Auto lock: one press per unlocked mount with a
  top roll, none without the guard, none with Auto lock off).

## 31. The Log page's task filter (0.5.7)

The owner, 2026-11-27: "The log is kinda messy to look for anything. Can that have task-based filters?"

- **Topics**: `Tasks\LogTopics.Of(message, runningTask)` gives every line a topic when the engine takes it into its ring (`EngineHost.OnLog`,
  `LogLine.Topic`). "Task <id>: ..." and "<task name>: ..." lines belong to that task; "Round done:" and "The round ..." to Rounds; "Passive
  watch" to Passive watch; adb, capture, phone access, commands and "Anvil Aide <version> starting" to App and device (also during a task);
  any other line to the task that was running when it was written (a refused tap), else Other. The line text is unchanged, so the log files
  and the phone's log page are as before; an engine without topics (null) is classified by the page itself.
- **Page**: `App\Pages\LogView`: a **Show** list (Everything, every task in round order, Rounds, Passive watch, App and device, Other) and a
  **Warnings and errors only** switch. The page keeps up to 6,000 lines of every topic and shows the newest 1,500 that pass; changing the filter
  rebuilds the list from what it kept. Copy log copies the lines shown.
  Since 0.6.21 Find matches literal message text (ordinal, case-insensitive, trimmed). The match count includes hidden matches
  within the retained window. Expiring matches reduce that count and trim visible rows. A counter rollback clears the view
  and requests the new engine's ring from zero. Reset filters preserves follow mode and the buffer. See SelfTest.CheckLog. The engine's ring holds 2,000 lines (was 500).
- **Tests**: `tests\Tests.Live27.cs`: real lines of 2026-11-27 and the topic each gets, and the list of topics.

## 32. Teach: routines and screens taught by showing (0.6.0)

The owner, 2026-11-28: "Can we implement a "teach me" concept like what is in Bastion Aide?"; then "By hand for now is fine until we can
confirm they're working", "I want to be able to drag the tasks to perform in the order I arrange them in", the first routine "collecting
the event tokens from the bottom of the shop", and "1 yes. 2 approve carve out". The rules are AGENTS.md's third exception and the Shop
carve-out.

- **Files** (`Teach\TeachStore`, under `data\taught`, carried by Export / import with the data folder): one folder per routine
  (`routine.json`, `recording.json`, `frames\NNN.png` and `NNN-earlier.png`), `order.json` (the Run all order) and
  `screens\screens.json` with each taught screen's example frame. Deleted routines move to `_deleted`.
- **Recording** (`Teach\TeachRecorder`, `Teach\Touches`): `AdbTouchSource` runs `getevent -lt` on the selected instance and
  `GeteventParser` turns its lines into taps, swipes and holds in 1080x1920 reference coordinates (`TouchGeometry` from `getevent -lp`,
  `wm size` and `dumpsys input`). Given one device, getevent prints no device before each event, so the parser reads lines with or
  without it, and both multi-touch protocols (B: tracking ids; A: SYN_MT_REPORT, an empty report is the lift). Nothing is sent. A ring of captures keeps the frame finished at least 40 ms before each touch and one about
  0.9 s earlier. While recording, rounds and the passive watch are held (`EngineHost.Recording`) and Run now is refused.
- **Drafting** (`Teach\Drafter`): each touch is classified on its frame. Holds are dropped. Taps on catalog buttons become that Target
  (guarded Targets, those that spend tickets or hammers, are dropped). Other taps keep a 96 px picture of the button (`Verify`, ±30 px
  slack). A step on an Unknown screen needs at least two steady anchors (`Pictures.PickAnchors`: 64 px cells with luma std ≥ 28, NCC ≥ 0.97
  with the earlier frame, ≥ 180 px from the touch, ≥ 220 px apart). Shop steps get their carve (`open-shop`, `shop-scroll`, `shop-token`).
  Every drafted step must pass `RoutineCheck.Try` on its own frame, so a tap next to Buy, a price or a gem is never drafted.
- **Status**: draft → rehearsed (`RoutineCheck.Rehearse`: every switched-on step is a dry run on a `FakeDevice` of its recorded
  frame) → approved (`RoutineCheck.Approve`, only from rehearsed). `TaughtRoutine.Changed()` (a step switched or reordered) goes back to
  draft. Renaming does not.
- **Live taps** (`Game\SafeInput.Taught.cs`): `RunTaught`, `TapTaught`, `DragTaught`. Structure first (no frame needed): holds and the
  carve rules (in the Shop only `shop-token` taps and `shop-scroll` swipes; `open-shop` only inside `Catalog.ShopNav` on a non-Shop
  screen). Then on a fresh frame: the screen (a known one with trusted confidence, or Unknown with every anchor matching), the button
  picture (the tap follows its offset), forbidden zones (the carve may cross only `ShopNav` or `ShopBody`), pink gem pixels (12 px margin,
  60 px for `shop-token`), and the words near the point (`TeachWords.Refusal`, 360x170; `ShopTokenProblem` for the token: Free / Collect /
  Claim, no price, no spending word).
- **Taught screens** (`Teach\ScreenTeacher`): from a saved Unknown diagnostics frame, the owner picks the close button and names it. It is
  refused when the screen is known or already taught, the point is in a forbidden zone or by a gem, the screen shows a price, risky words
  are near the point, fewer than two anchors exist, the pictures also match a saved sample of a known screen, or a dry-run close fails. The
  classifier checks taught screens only after nothing known matched and still answers Unknown (`Classification.Taught`). Only
  `SafeInput.TapTaughtClose` taps it, on its own screen, once per screen in a navigator walk (the same taught screen again stops the walk)
  and up to three times in a taught run.
- **Running** (`Tasks\TaughtTask`, id `taught`, last in the round order, hidden from the Dashboard and the phone): due only while its queue
  holds routines, filled by the Teach tab's Run or Run all (approved routines only) and started at once. Each step waits for its screen
  (at least 20 s, or three times the owner's own pause, at most 2 min), closing taught popups on the way. A missing screen or a refusal stops the
  run, clears the queue and saves the frame. The game is left on Home.
- **Page**: `App\Pages\TeachPage` (the Teach tab): Record, the routine list (drag to order, Run all), the routine card (Rehearse,
  Approve, Run, the steps with switches and drag handles, what was left out, rename, delete), and Taught screens (pick a recent Unknown
  frame, click its close button, name it). The attention banner shows **Teach** when a round stopped at an unknown screen.
- **Tests**: `tests\Tests.Teach.cs`, offline: synthetic frames, a point-answering text recogniser and `FakeDevice`. It covers word lists,
  pictures, drafting, rehearsal and approval, live refusals (words, price, gem, wrong screen, changed button, holds, flicks, the Shop
  icon), every Shop carve-out rule, the token check, a sweep of the real Shop capture, taught screens and the navigator, the recorder,
  the store and the task.

## 33. Egg order and the war-day line-up (0.6.1)
The owner, 2026-11-28: "Eggs task options should include to hatch lowest quality eggs first, which would be nice for war days when eggs are an
objective. Also ... line up the heaviest egg we have so it hatches at the start of a war day that has eggs as an objective, and we could
specify if we want that on day 3 or 5". Heaviest = the rarest. Captures: `research\live-w28\eggs` (SCREENS "Eggs in the Pets list").
- **Options** (`EggOptions`, the Eggs card under WHICH EGG): `Order` = `game` (the slot's own offer, 0.6.0's behaviour and the default),
  `lowest` or `rarest`; `OrderOnWarDaysOnly` (the order applies only while one of the war days runs); `LineUpForWar`; `WarDays` (1..6,
  default 3, edited as "3, 5").
- **Picking from the list** (`EggTask.FromList`): rarest = drag to the top, then down until `Readers.EggCells` sees an egg, take the
  first; lowest = drag to the end, then up, take the last. Each drag is the 900 ms fling (about 480 px, less than the 732 px viewport, so
  no egg row is passed unseen); `PetGridStill` is the top or the end. Tap `Catalog.Pets.Egg(cell)` (the verifier needs an egg cell
  within 4/8 px and an uncovered grid), read the popup, press only the verified `EggPopup.Hatch`. Slots full or an unreadable popup:
  close with the X. No egg in the list: "no eggs" and the 6-hour recheck, as before.
- **Calendar** (`EggPlan`, no input): day 1 = the running day's end minus its number of days (or "Next War begins in" after a war);
  wars repeat weekly; a reading older than 15 days is not used. The calendar needs the clan war reading (ClanWar task, off by default);
  without it the line-up waits and the Dashboard says so.
- **Line-up**: for the next chosen day that has not started (while day 3 runs, day 4 or 5, or next week's day 3), an empty slot gets
  the rarest egg when the usual egg and then the rarest one would finish after the day starts, and the
  rarest started now is ready at least 2 hours before the day ends (`EggPlan.TimeToLineUp`). The game order checks this after reading
  the slot's own offer (the offer is closed with its X). The rarest egg's rarity and hatch time are read from its popup when the day is
  within 3 days and the last look is older than a day (a read-only open and close). Hatch times seen are kept per rarity; unseen ones
  are the base times scaled by the seen hatch speed. The slot it went into is the one that turned from Empty to a timer.
- **Holding**: a ready lined-up egg is not hatched before its day; the next run is due when the day starts, and then it is hatched first.
  An empty lined-up slot (hatched by hand) or a day that is over ends the line-up. `EggStatus` carries the line-up, the seen hatch
  times and `Plan`, the Dashboard's line.
- **Safety**: no new kind of tap beyond opening an egg's popup from the grid; Hatch stays word- and colour-verified, Skip and Slot +1
  stay forbidden, and the popup's X closes anything else.
- **Tests**: `tests\Tests.EggOrder.cs`: `EggOrderReading` (cells on the W28 captures, the slots-full popup, the target), `EggPlan` (options,
  calendar, line-up maths, estimates) and `TasksCoreEggOrder` (CoreSim: rarest, lowest, war days only, slots full, no eggs, dry run,
  line-up, too early, the peek, no calendar, holding, hatching on the day).

## 34. Research lined up for the war's research days (unreleased)
The owner, 2026-11-30: "Research should have an option to line research for the start of a war day where that gives points (days 2 and 5 right
now)". Those days score "Finish Tech Tree I..V Upgrade" (SCREENS, the Day 2 list), and a research counts when it is claimed.
- **Options** (`ResearchOptions`, the Research card under CLAN WAR): `LineUpForWar` (off by default); `WarDays` (1..6, default 2, 5, edited as "2, 5").
- **Which days** (`ResearchWarPlan.Days`): a day whose objectives the clan war reading has read (`ClanWarSnapshot.Days[].Actions`, or today's list)
  counts when one of them is about research ("Tech Tree" or "Research"); a day it has not read, or read only in part without a research row, falls
  back to `WarDays`. A change in the game's days is picked up by itself once the war is read.
- **Calendar**: `EggPlan.NextWarDay` (§33), so it needs the clan war reading too; without it the research is claimed as before.
- **Holding** (`ResearchWarPlan.ShouldHold`, checked before the claim in `ResearchTask.Run`): a finished research is kept unclaimed when the next
  research day starts within a day and the next research, taken to be as long as the last one Anvil Aide started (`ResearchStatus.LastLengthMinutes`;
  8 hours when none was seen), would not be finished before it starts. So the last research to finish before the day is the one kept, and the slot
  stands still for less than one research's length. The run is due 2 minutes into the day (`StartMargin`, for the countdown's rounding), and then
  the claim and the next start happen as usual. A research day that is already running never holds. `ResearchStatus.HeldForUtc` / `HeldDay` give
  the Dashboard line ("finished, kept for war day 2").
- **Reserving a heavy research** (the owner, 2026-12-01: "line up a heavy research (like rank 5) so it's ready at the start of the war day where
  tech research is rewarded ... look a couple days in advance and adjust timers as necessary"; `ResearchOptions.ReserveForWar`, on by default, used
  only with `LineUpForWar`). The day scores a finished node by its tier ("Finish Tech Tree I..VI Upgrade": +920 .. +90,700 for V), and the tier is the
  node's row tier (`TechTreeNames.Tier`; "Equipment Sell Price III" is tier III). When the slot is idle and a research day starts within 3 days
  (`PlanAhead`) or is running, `ResearchWarPlan.Decide` picks the heavy research: of each goal tree's open nodes (one per tier, the lowest level),
  the highest tier (an earlier goal's tree wins a tie) that, started now, ends at least an hour before the day ends. Its time comes from
  `TreeNode.LengthMinutes` / `LengthLevel` (the panel's time at that level, or the card's fresh timer after a start, which wins when longer: the
  panel lost "18h" of "18h 40m" live on 2026-11-30); an unknown one is read from its panel first (open, read, close: at most 2 per run). Then:
  during the day, or when it would not be ready before the day anyway, it starts now; otherwise research before it runs only when it ends by
  `dayStart - length` (a longer node is passed over, up to 3 per goal), and when nothing does the heavy research starts now if it then waits at most
  a day, else research goes on as usual (too early). A started reserved research is kept unclaimed until the day starts (`ShouldHoldLinedUp`,
  whatever the next research would take), then claimed as above. `ResearchStatus.LineUp` (`ResearchLineUp`) carries the node, tier, points, day,
  latest start and whether it started; the Dashboard and the Research page print `ResearchWarPlan.Describe` ("Reserved for war day 2 (starts Wed
  7:00 PM): Belt Bonus V (Tech Tree V, +90,700 war points, 20h 0m). It is started by Tue 11:00 PM ..."). A reserved node that cannot be started
  (potions) is dropped for that run and the goals go on.
- **Safety**: no new kind of tap. Holding only skips the claim; reading a reserved node's time opens its panel and closes it with the verified X;
  Skip and Cancel stay forbidden.
- **Tests**: `tests\Tests.ResearchWar.cs`: `ResearchWarLineUp` (option, tiers, points, candidates, every `Decide` branch, the hold, the status
  line) and `ResearchWarPlan` (options, days from the reading, the hold rule) and `ResearchWarRun` (CoreSim on the
  live finished-research frames: kept before day 2 and due as it begins, claimed once it has begun, claimed at once when the next research fits,
  with the option off, when the reading says day 2 has no research, when day 2 is not chosen, and without a reading).

## 35. An egg stock kept for the war's egg days (0.6.5)
The owner, 2026-12-01: "In Eggs, I want to make sure there are always 24hrs worth of eggs for each day of the war, so if that means holding off on
cracking eggs until that is accumulated then I'm okay with that. The eggs task should then show how many hours worth of hatching we have available ...
status messages should indicate what's being reserved and why." A war egg day scores an egg when it is collected (hatched from Ready!) that day.
- **Options** (`EggOptions`, the Eggs card under WHICH EGG): `ReserveForWar` (off by default) and `ReserveHours` (1..96, default 24): hours of
  hatching, the eggs' hatch times added up, kept for each coming egg day. The egg days are `WarDays` (§33).
- **Which days** (`EggPlan.ReserveDays`): every egg day that has not started and starts within a week of the start of the war day running now. On
  day 1 with days 3 and 5: both (48h). While day 3 runs: day 5 only (24h); the running day is not kept for, its share is hatched. Days 4 and 6:
  two again (day 5 and next week's day 3; next week's 3 and 5). Without the war's calendar every egg day counts.
- **The stock** (`EggTask.CountStock`): the Pets list is paged from the top to the end like the pet scan (`GridWalk`, the 1200 ms drag
  (100,860)->(100,660), no popups opened), so each egg cell gets one place in the whole list and an egg seen on two pages counts once. Its rarity is
  its shell's colour (`Readers.EggRarity`, SCREENS). An unknown colour takes the rarity of the next known egg after it (the list is rarest
  first), so the stock is never overstated. A move that cannot be measured ends the count early, and the count is then "at least". The count stands
  for 6 hours (`StockRecount`), less the eggs Anvil Aide starts; a "no eggs" answer is a stock of 0. Hours per rarity: `EggPlan.HatchEstimate` (§33).
- **The gate**: an empty slot gets an egg only when the stock less that egg is still at the reserve (`EggPlan.ReserveAllows`). When not even the
  quickest egg in the stock fits, nothing is opened and the other empty slot is left too. Otherwise the offered or picked egg's popup is read
  first, and an egg that does not fit is closed with the X. The war-day line-up's egg (§33) is for the day itself and is not checked. Ready! eggs
  are hatched as before. A run that left a slot empty is due again when the next egg day starts or the count is due, whichever is first.
- **What it says**: `EggStatus.StockCounts` / `StockMinutes` / `ReserveMinutes` and `Reserve`, the Dashboard's line ("Egg stock: 28h 12m of
  hatching (12 Epic). Keeping 48h for war days 3 and 5 (24h each; day 3 starts in 1d 10h), because a war egg day scores an egg when it is
  collected that day. Empty slots wait until the stock reaches that (19h 48m short)."). The task's result adds "Egg stock 58h 45m, 48h kept
  for war days 3 and 5." or "No new egg started: the egg stock ... is kept for ...".
- **Safety**: no new tap. Counting only drags the list's white margin; holding only skips a start or closes the popup with its X.
- **Tests**: `tests\Tests.EggStock.cs`: `EggStockPlan` (options, which days, hours, the gate, unknown colours), `EggStockReading` (every W28 egg's
  colour) and `TasksCoreEggStock` (CoreSim over the whole W28 list: the count, held below the reserve, started above it, an offer that does not
  fit, day 3's share, the option off).

## 36. The war clutch (0.6.8)
The owner, 2026-12-02: "check the war tab, see how many points we're losing by (if we're losing, that is) and determine if me summoning/merging
mounts/pets/skill would get us over the hump, and if so, do it all in the last few minutes of the war".
- **Options** (`WarClutchOptions`, the War clutch card; off by default): `MinutesBefore` (10), `MarginPercent` (10), `ReportOnly`, the skills'
  `SkillSummon` / `SkillUpgrade` / `KeepSkillTickets`. Each category says what it may use on its own card: Mounts `WarClutchSummon`, `KeepKeys`,
  `WarClutchMerge`; Pets (the Eggs card's PETS part) `WarClutchMerge`. Since 0.6.12 the War clutch card shows those too (MOUNTS: summon, keys,
  merge, `Mounts.AutoLock`; PETS: merge, `Pets.AutoLock`), bound to the same values; the Dashboard reloads every untouched field after a save,
  so the two copies never write a stale value. A merge kind is used only with that category's `AutoLock` on, because any
  unlocked, unequipped item may be merged. Turning the clutch on turns Clan war on (its calendar).
- **When** (`WarClutchPlan.NextCheck`): `MinutesBefore` minutes before the end of a war day that scores an allowed kind (or whose objectives were not
  read); nothing starts in the day's last minute (`LastStart`). `TaskIds.WarClutch` is second in the round's order, after My stats.
- **What** (`WarClutchTask`): `ClanWarTask { Quick = true }` reads the header and today's actions only. When we are behind, each offered kind's actor
  (`IClutchActor`) says its stock; `WarClutchPlan.Decide` acts only when the stock beats gap + 1 + margin, best points per action first (ties:
  `ClutchKinds.Preference`, free things first), stopping as soon as the need is met. Then the steps run, the game goes Home and the War tab is read again.
- **Securing a lead** (0.6.14; the owner, 2026-12-04: "some sort of 'we are barely winning, let's secure it' option"): `SecureLeadPercent` (10, 0 = off,
  0..200; card: "Secure a lead under"). When we are level or ahead by less than that percent of their score (`WarClutchPlan.UnderCushion`), `Decide`
  aims at `theirs + ceil(theirs * p / 100) + 1` and, unlike a losing day, acts with whatever the stock has even when it falls short (same step
  order). A lead at or over the cushion: "We lead by X: safe." The losing case is unchanged. After a pass, when the re-read still shows us behind or
  under the cushion, more than `LastStart` is left and the pass did something, the task takes stock and decides again, at most `MaxPasses` (3) times,
  because the rival keeps scoring.
- **Actors** (`ClutchActors.All`): mount and skill summons, pet and mount merges (0.6.9: mounts) and skill upgrades (0.6.9) all act.
  `NotYetActor` (stock -1, "not known", no tap) is kept for a kind that may be seen later but is no longer used.
  - **Summons** (`SummonActor<T>`: `MountSummonActor` on the Mounts popup, `SkillSummonActor` on the Skills tab). The row is read by
    `Readers.MountSummon` / `Readers.SkillSummon` (`SummonRowInfo`: balance, price, toggle, blue, red price, gem); stock = floor((balance - keep) /
    price), -1 when the row cannot be read or the toggle is not the required x1 / x5 (Anvil Aide never presses a toggle). Each press:
    `Catalog.Mounts.Summon` (guard `mount-summon`) or `Catalog.Skills.Summon` (guard `skill-summon`), wait for the reveal (`ScreenId.PetReveal`: both
    summon results are the egg reveal's screen), `PetReveal.DismissTop`, back on the screen, the balance must have dropped (keys exactly by the price;
    the rounded tickets "12.8k" -> "12.6k" by about the price). One press counts as one war action (a mount press gave 1 or 2 mounts, a skill press five
    skills), so the count never overstates. An unknown screen after a press ends it (the press counts, nothing else is tapped, the frame goes to diagnostics).
  - **Pet merges** (`PetMergeActor`, guard `pet-merge`, derived from the clutch switch, the Pets card's merge choice and its Auto lock): Pets tab to its
    top, the first tile (the equipped pets come first), `PetInfo.Upgrade` (only on a popup showing Remove, i.e. an equipped pet) opens the merge picker
    (`ScreenId.PetMerge`). Its grid is dragged in its left margin (`PetMerge.Grid`) until a drag changes under 3% of it (`Readers.MergeGridChange`): the
    end, where the Common pets are. `Readers.MergeFodderTiles` finds whole tiles of the Common grey (224): picked tiles are darker, Locked / Equipped ones
    faded, eggs have no tile. One is picked (`PetMerge.Fodder`, only while the header Upgrade is grey), then `PetMerge.Upgrade` (blue, "1 Selected", no gem
    anywhere) merges at once: no confirmation (live clutch2 09). One pet per press, so one press = one "Merge Pet" whichever way the war counts it.
    Stock = the free Common pets on the list's last page (a lower bound).
  - **Mount merges** (0.6.9, `MountMergeActor`, guard `mount-merge`, derived from the clutch switch, the Mounts card's merge choice and its Auto lock):
    the same walk, shared in `MergeActor`, on the Mounts popup (`MountTask.ToTop` / `Uncovered`, the first tile), `MountInfo.Upgrade` (only on the
    popup with the red Remove: the equipped mount) and the mount merge picker (`ScreenId.MountMerge`). With no mount equipped the first popup shows
    Equip, its Upgrade is refused and nothing is merged. Since the owner's 2026-12-23 "it can scrap any of them regardless of quality" a press merges every
    free mount of one quality, lowest first: `Readers.MountShoes` finds the quick-select horseshoes (one per quality owned; two and three seen live), `MountMerge.QuickSelect` picks, `MountMerge.UpgradeWith(n)` merges only while the header still reads the checked
    "n Selected". Between the two, `MountMergeActor.PickProblem` refuses unless n is at most the unlocked, unequipped mounts of that quality in the last
    scan (more means a locked or never-checked mount is among them), and a walk over the whole grid (`Readers.MountMergeMarks`) sees picks, sees the
    Locked tags the scan knows of, and sees no pick on a Locked tile. A refusal closes the picker, which drops the picks. The merged mounts leave
    `Knowledge.Mounts`. Stock and result are mounts, not presses: the war scores every mount merged (the owner 2026-12-23), and a whole quality goes at once
    even when fewer are needed. Live 2026-12-23 (research\live-w52\mount-merge) the quick-selects left Locked mounts out and the counts equalled the scan's. The tiles themselves are a forbidden zone.
  - **The scan rule for merges** (0.6.9, the owner 2026-12-02, `MergeActor.ScanProblem`, pets and mounts): a merge is counted and done only when that
    category's last scan is complete, ran with Auto lock on (`PetInventory.LockTopPercent` set) at least at today's share, had no failed lock ("Not
    locked" in its note), and is less than 24 hours old. Otherwise the stock is -1 with "needs a mount (pet) scan with Lock mounts (pets) on": the items
    with a top roll are locked before anything unlocked is merged.
  - **Skill upgrades** (0.6.9, `SkillUpgradeActor`, guard `skill-upgrade`, derived from the clutch switch and `SkillUpgrade`): live 2026-12-02
    (research\live-w49\clutch3) Upgrade All levelled at once, with no confirmation, every skill whose copies bar was full and green (4/4 and 3/3: two
    levels; a "+12.3k" power toast), spending those copies and no tickets (13.8k before and after). `Readers.SkillsReady` finds the full green bars
    (five columns, four rows of cards); stock = their count. `Do` presses `Skills.UpgradeAll` once (blue, "Upgrade All" read, no pink gem on its row,
    at least one full bar) and counts the bars that are no longer full. `KeepSkillTickets` is not touched by it; a ticket drop after a press is logged
    as a warning and it is not pressed again.
- **Safety**: only the middles of Summon x1, Summon x5, the pet and mount popups' Upgrade and the pickers' header Upgrade are carved out of forbidden
  zones, each for its one verified target under its own guard; toggles, odds "i", button edges, balances, the pet picker's paws, the mount picker's tiles
  and both header cards stay forbidden; the middles of the mount picker's horseshoes are open for the quality merge (Mount merges, above). The dismiss tap needs the dark background at the tap point. Upgrade All lies in no zone; its verifier and the `skill-upgrade` guard
  (only with the clutch) keep it.
- **Also in 0.6.8**: Home's mount slot is verified by relative edge contrast (`ScreenClassifier.MountSlotProblem`): the stage's purple glow made every
  Mounts run refuse on 2026-12-02, and the empty dashed slot is accepted. The pet and mount swaps finish their Equips after a Remove even when a stop
  request arrives (`TaskHelpers.Finishing`, a context that ignores the stop for at most 90 s / 120 s); 0.6.10: 30 min, so the walk itself is the bound, and a Remove left without its Equip sets the equip request again with the task due at once, so the next round finishes it).
- **Tests**: `tests\Tests.WarClutch.cs` (the plan and the timing), `tests\Tests.WarClutchLive.cs` (`WarClutchScreens` and `WarClutchActors`: the W49
  mount captures, the mount slot, the Summon row, the three live summons in a CoreSim; `WarClutchSkillsPets` and `WarClutchSkillsPetsActors`: the
  clutch2 skill summon and pet merge, zones, guards, the Common tiles, a skill summon and two pet merges in a CoreSim), the stop-after-Remove runs in
  `MountsTask` and `PetsTask`, and (0.6.9) `tests\Tests.WarClutchMounts.cs` (`WarClutchMountsSkills` and `WarClutchMountsSkillsActors`: the mount
  picker, its Common tiles and zones, the skill bars, the scan rule, Upgrade All on the clutch3 captures, and the actors in a CoreSim).

## 37. The Best pets and Best mount card headers (0.6.11)

The owner, 2026-12-03, about a status line that listed all 40 mounts Auto lock had locked plus a stopped swap from 13 hours before: "This is a huge
wall of text that 0% of people are going to read".

- **Status line** (`Core.ScanCard.StatusLine`): "Scanned 13h ago · 218 mounts · 40 locked", plus "2 unreadable" and "list not finished" when
  they apply. Nothing else goes in it.
- **Warnings** (`ScanCard.Warnings`, one short sentence each, in the Warn colour under the line): a scan that stopped early (its note clipped);
  a swap that stopped part way, only within 24 hours of it and only while the plan's best is still not worn (`PetInventory.EquipProblem`,
  0.6.11; older files fall back to the "stopped ...: reason" note); the count of cards Auto lock could not lock; a missing stat card. A finished
  swap, "Already riding the best", and "not changed" refusals are not shown here (the Equip button already reports them in the status bar).
- **Locked list**: a "Show locked mounts" / "Show locked pets" button (hidden when nothing is locked) opens one line per locked card, best rarity
  first (`ScanCard.LockedLines`), then the cards Auto lock could not lock. The Your mounts / Your pets tables still mark each locked card.
- **UI**: `App.ScanHeader`, shared by `PetsPage` and `MountsPage`.
- **Tests**: `tests\Tests.Mounts.cs` `ScanCard` (pure), and `AutoLockTask` checks the summary carries the count, not the list.

## 38. Clan rallies (0.6.13)

The owner, 2026-12-03: "Can we have AA auto help with rallies, too? If it detects the icon ... it can click it to bring up [the Rallies list]. ... I have
to hit Dismiss before I can join the other rally. When the rally is finished it should dismiss it", "it can hit the collect all button if it's present,
too", "I can only join one rally at a time. So prefer ones with lower timers", and "The time between clicking the rally icon from the home screen and
pressing join could be faster. And the time between it completing and clicking dismiss could be faster, too". Captured live with his OK on 2026-12-03
12:51..12:53 (`research\live-w49\rally`, README there): one rally joined, finished (Success!), collected and dismissed.

- **Home icon** (`Readers.HomeRallyIcon`): in Home's left column of event icons (live under the tech-race icon, centre about 82,571), found anywhere in
  x 0..300, y 250..940 by its red dot (a strong-red blob 15..34 px across) with the people under it (at least 500 white, 300 grey, 30 orange pixels in
  the 85x85 box below-left of the dot; the offline hammer's dot has about 32 white). The tap follows the icon (`Catalog.Home.RallyIcon`, re-found within 20 px).
  The icon without its dot is not acted on.
- **Screen** (`ScreenId.ClanRallies`, appended): the clan page with Missions selected, the Missions | Rallies switch on Rallies, the red back arrow,
  white margins and the title (`ScreenClassifier.RalliesPage`). The clan page now opens on it after a rally run, so the Members and War tabs and the
  clan X belong to it as to `ClanOtherTab`, and the navigator, Clan activity and Clan war treat it as a clan page.
- **Buttons** (`Readers.Rallies`): card and reward buttons are found in the column x 740..960 as blue (or red) faces 50..130 px tall and 130..210 wide,
  joined across their white word; Collect All by its solid blue top and bottom edges at the top right. Kinds come from OCR: Collect, Dismiss, Join
  (whole word, one slip in the long ones); red is Leave (this player is in that rally). A Join's or Leave's time left is read from its card's
  "Rallying... 2m 46s" line (156..120 px above the button). Without OCR every blue button is Unknown and nothing is pressed.
- **Task** (`Tasks.RallyTask`, id `rallies`, third in the priority order after My stats and the war clutch, on by default, "Join open rallies" on by default):
  from Home taps the icon and waits for the list, then one tap at a time, re-reading after each: Collect All, else each Collect, else each Dismiss, else
  (no Leave anywhere) the Join with the least time left (unread timers last). The same button still there after its tap is never pressed again. It leaves
  by the clan X. Joined: it comes back when the joined rally's timer ends plus 2 s (60 s when unread); when the icon has not lit yet then, it looks again
  every 5 s for 2 minutes. Not joined: 30 minutes. These deadlines carry `TaskOutcome.NoRandomWait` (no random wait, a 5 s floor instead of 60 s). The 30-minute look with nothing joined is also `TaskOutcome.WatchOnly`: it is not the next round's deadline, never reopens BlueStacks and never keeps it open between rounds (`Scheduler.NextDeadline`, `DueTasks(..., instanceOpen)`), because each reopen can sign the owner out on his phone; it runs in the next round that happens.
- **Watching for the icon** (`EngineHost.CheckHomeRally`): the passive watch (every 3 s while idle) makes the task due at once; a round checks Home
  at its start (the task goes first, or right after My stats when that is due) and after every task (`RallyBetweenTasks`: the task goes next, or runs again). Never inside a task, so a mount or
  pet swap is not interrupted. Not within 60 s of the task's last run, not while parked, and not when the task comes back by itself within 10 minutes
  (a joined rally ending) (`EngineHost.RallyTriggerAllowed`). The 30-minute watch-only look never holds it back (0.6.15: before, the icon was ignored
  for the last 10 minutes before that look, and the owner saw a rally sit unjoined). `TaskSlot.WatchOnly` is saved in state.json (`watch.<id>`).
- **Safety**: on `ClanRallies` everything above the clan tab bar is forbidden except the button column and the Collect All corner; every tap there needs
  the blue face on the fresh frame and its word. Leave, the info "i", the replay icon, the back arrow and the switch are never pressed. The page has no
  currency bar, so the global `GemBalance` zone (the top-right corner on every other screen) is not applied to it; the pink gem check still runs.
- **Tests**: `tests\Tests.Rally.cs` (`RallyScreenTests`: screens, icon, faces, words with a frame-keyed recogniser, taps and zones; `RallyTaskTests`:
  the task in a coordinate-driven sim over the six captures, the trigger rule and the scheduler's NoRandomWait).

## 39. Forge upgrade passes, the measured gear base and skill stats (0.6.20)

The owner, 2026-12-11: "Forge upgrade keeps failing to finish its job until the forge is being upgraded or it's out of hammers", then about an item left as
"may be stronger, the estimate cannot tell": "Figure out why it can't be judged... seems like that should've been an option", and on the skill stat card he
chose "Ignore skill stats".

- **Count after a stack sort** (`AutoForgeRun.ReadHammersNear`, `AutoForgeRun.Believable`): sorting spends no hammers, so the count read on Home after the
  game refused to forge past its full stack is believed only when it is not above the last believed reading (plus `CeilingSlack`) and has not fallen faster
  than `MaxRate`. Otherwise it is read again (`RecheckLooks`); a count that stays unbelievable keeps the last believed figure (a lower bound, so the
  reserve still holds). A count that cannot be read at all ends the pass with `AutoForgeResult.HammersUnread`, and `ForgeUpgradeTask` goes on at once
  (the panel is opened again while `MaxForgeRuns` allows, else `ForgeOnRecheck`) instead of `ForgeAgainRecheck`.
- **After a left item** (`EngineHost.forgeUpgradeWaitsOnItem`): when the forge upgrade's run ends with a forged item left on screen, the forge upgrade
  is expedited once the item is dealt with (`ClearLeftForUser`), or, when the item waited only for My stats, once My stats has read the card.
- **Measured base** (`Tasks.GearBase`, knowledge section `gearBase`): every Equip Anvil Aide makes with a real (not estimated) own card is noted
  (`GearBase.NoteEquip`); the next complete My stats read within 8 hours measures the base damage or health that explains the change
  (`ItemDelta.LearnBase`, `GearBase.Learn`). For 21 days a comparison uses the worn item's primary over that base as its share, with a band of
  x 0.85 to x 1.15 (`GearBase.Apply`, `ItemDeltaOptions.ShareBand` / `ShareMeasured`) instead of the guessed 25..75% (weapon), 10..45% (gloves) or
  4..15% (health) shares, so "may be stronger, the estimate cannot tell" becomes rare. A known base moves by the primary change of each Equip until it
  is measured again.
- **Skill stats** (`ForgeOptions.SkillStatLoss`, "ignore" by default, or "leave"; the Auto forge gear card's "A better item that loses a skill stat"):
  the combat model does not simulate skill damage or skill cooldown. With "ignore" `GearPolicy.LostSkillStat` no longer stops an Equip; with
  "leave" such an item is left on screen as before 0.6.20.
- **Tests**: `tests\Tests.HammerMisread.cs` (`HammerMisread`, `ForgeUpgradeAfterItem`), `tests\Tests.GearBase.cs` (`GearBase`), and the updated
  `ForgeGearReview` / `GreenEquips` groups.

## 40. Collect Rewards on the Missions tab, from the phone (0.6.27)

The owner, 2026-12-25, about the blue Collect Rewards on the clan's Missions tab: "Can I be able to click here to claim my daily rally rewards".

- `ClanOtherTab` still forbids everything above the tab bar. `SafeInput.TapManual` alone passes that zone, and only when
  `Readers.MissionTapProblem` finds nothing wrong: on the fresh frame the point is on a blue face in the rally button column whose words read
  "Collect Rewards" (one slip). A blue Rally was refused by its word until section 41; without OCR everything is refused. The pink gem check still runs.
- No catalog target exists for it, so no task can press it.
- **Tests**: `tests\Tests.MissionCollect.cs` (`MissionCollect`), on the live capture of 2026-12-25.

## 41. Rally on the Missions tab, from the phone (0.6.30)

The owner, 2026-12-27, about a refused tap on Rally: "I need to be able to start missions from here, too."

- `Readers.MissionTapProblem` (it replaces `MissionCollectProblem` of section 40) also accepts a blue face that reads "Rally" (one slip). The
  face, word and pink gem checks are the same, so a grey Rally, a cut-off button at the list's end and everything beside the button stay refused.
- Both buttons now also need `Readers.MissionsList` (the Missions tab selected, its switch on Missions) and a face at least 70 px tall, because
  `ClanOtherTab` also covers pages whose tab bar cannot be read, and a face can be half hidden under something drawn over the page.
- A person's tap only: there is no catalog target, so no task can start a mission.
- **Tests**: `tests\Tests.MissionCollect.cs` (`MissionRally`), on the live capture of 2026-12-27, and the sweeps in `ClanCatalog` and `ClanReviewScreens`.
