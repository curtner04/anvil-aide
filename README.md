# Anvil Aide

Anvil Aide (AA) is a Windows companion for the mobile game **Forge Master** running in **BlueStacks 5**. It reads the
game's screen and takes care of the routine work:

- keeps both **pet eggs** hatching (hatch, reveal, start the next egg);
- keeps **tech research** running, in one of three modes per tree:
  - **Focus:** drive one chosen node until it is maxed.
  - **Sweep:** bring every node to 1/x, then 2/x, and so on.
  - **First available:** upgrade the first node that can be researched.
- collects the free **offline reward**, or, with **Only collect the offline reward when it is full** on the Dashboard's
  AFK rewards card, only once it is full (for the achievements that count full offline rewards);
- reads **your stats** (home "i" and the fairy);
- scans the five **PvP** opponents and estimates your **chance to win** against each one, stopping
  early at a 5-star opponent you should beat at least 90% of the time. It can also fight the best
  safe opponent with spare tickets; this is off by default.
- keeps the **forge level** upgrading: claims the new level when the timer ends, fills the tier blocks with crowns
  (keeping the crown reserve you choose) and starts the next upgrade. It never presses Skip (gems). Off by default;
- compares every **forged item** with the equipped one (DPS and survivability change) and shows the **roll range** of
  every substat;
- **auto forge gear** with your spare hammers: it equips an item only when it makes you stronger and sells the rest.
  Off by default;
- runs **dungeons**, either Sweep Last or progress to the next stage; off by default;
- tracks **clan members' last activity** so leaders can spot inactive players;
- reads the **clan war** (each day's actions, results and rewards) for the War tab, and after the war presses the free
  blue **Collect** on the war rewards once; the Clan war card can switch that off. Off by default;
- optionally **closes the BlueStacks instance** between rounds and reopens it when the next timer is due;
- works from your **phone** on the same Wi-Fi: status, timers, Run now, "I'm playing", and the live screen.

## Read this first: the game's terms ban bots

Forge Master's Terms of Service do not allow bots or automation. Anvil Aide automates the game through the emulator.
**Use it at your own risk**: the game's publisher could act against an account that uses it. The safety rules built
into the app limit what it does; they do not remove that risk.

## The rule that never changes: no pink gems

Anvil Aide never spends pink gems (diamonds). There is no setting, budget or override for it.

- Every tap goes through one safety gate. The gate checks a fresh screenshot and knows the forbidden areas of every
  screen: Skip buttons, the pets Slot +1, the Shop, research Cancel, gem balances, the fairy Upgrade, Create a Clan,
  the premium pass, chat and the AUTO OFF toggle.
- It refuses any target that shows a pink gem.
- **An unknown screen means "do not tap"**: Anvil Aide stops, saves the screenshot to `diagnostics` and tells you.
- Anything that spends tickets, hammers or crowns (PvP auto-fight, dungeon fights, Auto forge gear, Forge upgrade) is
  off until you switch it on on the Dashboard.

## Setup

1. Install **BlueStacks 5** and pick the instance that has Forge Master. Set it to a **portrait 9:16** resolution
   (1080 x 1920 or 720 x 1280).
2. In BlueStacks open **Settings > Advanced** and switch **Android Debug Bridge (ADB)** on. Anvil Aide uses BlueStacks'
   own adb on a private adb server (port 5038), so it does not interfere with other adb tools.
3. Start Anvil Aide. On first run, **Settings** opens with the instance picker. Choose your instance and press
   **Check connection**: it takes one screenshot and sends no input.
4. Choose what to automate on the **Dashboard** and **Research** pages, then press **Start** (or **Run now** on a single
   task). Opening Anvil Aide never starts anything by itself. Click a task's name or its arrow on the Dashboard to open its card with that task's settings, change them, and
   press the card's **Save**.

BlueStacks GPU: on a PC with several NVIDIA cards, **Settings > BlueStacks GPU** (default "RTX 3070", or Off) pins every
BlueStacks instance to that card each time Anvil Aide starts one (Windows' per-app GPU choice, the NVIDIA OpenGL choice and
`prefer_dedicated_gpu` in bluestacks.conf). A running instance is never touched; the pin applies at its next start, and a
problem is only a warning in the log.

Requirements: Windows 10/11 (includes .NET Framework 4.8) and the English OCR language pack
(Settings > Time & language > Language & region > English (United States)).

### Rounds, timers and closing BlueStacks

The engine runs a **round** when a timer comes due (an egg, the research, the 19:00 Eastern daily reset) or when you
press Run now. A round:

1. reaches the home screen (collecting the offline reward);
2. runs the due tasks in this order: my stats, war clutch, rallies, forge upgrade, rewards, research, eggs, pets, mounts,
   dungeons, PvP, auto forge gear, clan, clan war (with **Randomize task order** on, my stats first and the rest shuffled);
3. remembers every timer.

**Random wait after a timer** (Settings > Rounds): Anvil Aide can wait a random time, for example 1 to 5 minutes, after a
timer ends before it acts, so it does not act at the same second every time. It is off (0 and 0) unless you set it. Run now
is never delayed.

With **Close BlueStacks between rounds** on, it closes only your chosen instance after a round and, with **Reopen
automatically** on, reopens it at the next timer. Other BlueStacks instances are never touched.

**I'm playing** (30, 60 or 120 minutes, from the desktop or the phone) pauses everything. If the game says it is
signed in on another device, Anvil Aide pauses itself and never reconnects; press **Resume** when you are done on
your phone.

### Pets and stat goals

The **Pets** page picks the best three of your pets. The **Pets** task (once a day, or **Scan pets now**) opens every
pet's info popup on the Pets page and reads its rarity, damage, health and two substats. Opening a popup is free. It
presses only the pet tiles, the popup's X and the page's scroll, never **Upgrade** and never **Slot +1**. With
"Lock pets with a top roll" on, it also presses the open padlock of a pet with a substat in the top share of its range
(10% by default); it only ever locks.
The Dashboard's **Eggs** card holds both: its switch hatches eggs, and inside it **Scan my pets and recommend the best
three** switches the pet scan; either one works without the other. The card also shows the last pet scan and has
**Scan pets now**.

Under **Settings > Stat goals** (the Pets page's **Edit goals** button opens it), **My build** chooses **Ranged**, **Melee** or
**Follow my weapon** (the weapon My stats read). It decides whether Ranged Damage or Melee Damage counts in the pet pick, the Gear
page's stat weights and gear comparisons; the other one counts for nothing, and a goal for it is refused. Then list the stats you want, most important first, each with a target: for example Critical Chance
100%, then Double Chance 100%, then Attack Speed 400%. Each goal counts a bit less than the one above it ("Each goal
counts 0.6 of the one above"). A stat stops counting once it reaches its target. Real strength (damage and survival,
from the combat model) always counts as well. So +20% Double Chance beats +3% Critical Chance even with crit first,
and a crit that is already at 98% of a 100% goal is not chased. The recommendation follows the saved goals, and it lists
each goal's before and after, the strength change and the next best sets.

**Equip these pets** changes your pets in the game: it removes the pets that are not in the best set, then equips the
new ones. It runs only when you press it, or after each scan if you switch on "Equip the best pets by itself after each scan".
**Also use my goals when Auto forge gear decides** keeps a slightly weaker forged item that moves your goals (within
the same loss limits as any equip). It also sells a stronger item that would throw away a stat you aim for.

### Mounts

The **Mounts** page finds the best mount for your build, the same way the Pets page finds the best pets: it uses the
same stat goals and **My build**, plus real strength. The **Mounts** task (once a day, or **Scan mounts now**) opens the
Mounts popup from the home screen's mount tile, opens every mount's info popup and reads its rarity, damage, health
and two substats. It presses only the mount tiles, the popups' X and the grid's scroll: never **Summon** (it spends
mount keys), the x1 toggle, the "i", the key **+** or **Upgrade**. The padlock is pressed only with "Lock mounts with a
top roll" on, and only to lock a mount with a substat in the top share of its range (10% by default); it never unlocks.

**Equip this mount** removes the mount you ride and equips the recommended one. It runs only when you press it, or
after each scan if you switch on "Equip the best mount by itself after each scan" on the Dashboard's **Mounts** card, where
the scan itself can be switched off or set to repeat every 1 to 168 hours.

### The last forged item

The **Gear** page's **Last forged item** card opens with one verdict line (for example "Equip it: about 10% tougher and 4%
more damage") and the level change. Under it, a table lists every stat line of both items once, grouped under **Damage per
second** and **Survivability** by its bigger effect (the smaller one is noted underneath), with the stats that change nothing
last and why. One line gives the totals (damage, health, fairy bonus, PvP win chance) and one short note holds the caveats.

### Which item did you keep?

When the **Gear** page compares a forged item you opened yourself, it asks **Which did you keep?** Press **I kept the
new item** after equipping it in the game: your stats are recalculated with the new item at once, so the next forged
item is compared with what you now wear, without waiting for My stats. The new stats are an estimate until My stats
reads your profile again, and Auto forge gear still waits for that real read before it decides. **I kept my old item**
changes nothing, and pressing it after the other button puts your previous stats back. Items that Auto forge gear
equipped or sold itself are not asked about.

### Phone access

On the **Phone** page, switch phone access on, press **Create PIN**, open the shown address on your phone (same
Wi-Fi) and enter the PIN. In Safari, *Share > Add to Home Screen* installs it like an app.

- Windows Firewall asks once to allow Anvil Aide on private networks.
- The connection is plain HTTP on your home network, so do not turn it on over public Wi-Fi.
- For access away from home, use a private network tool such as Tailscale.
- If the port is busy, the Phone page says "Waiting for port 8765 (in use)..." and Anvil Aide keeps trying (every 5 seconds
  for 2 minutes, then every 5 minutes) until it is free. Turning phone access off or changing the port stops the waiting.

- The page lists the Tailscale address first when this PC has one: it works at home and away while Tailscale is on on the
  phone. Each address pairs separately, so keep using the same one.
- **Start from your phone:** while phone access is on, a small helper (`Anvil Aide.exe --standby`, no window) starts with
  Windows and whenever Anvil Aide quits. It holds the phone address only while Anvil Aide is closed. The phone page then shows
  **Start Anvil Aide and the game** and **Start Anvil Aide only**; nothing starts until you press one. Only paired phones can
  do this, and the PC must be on and signed in. Turn off **Let my phone start Anvil Aide when it's closed** to stop it and
  remove its sign-in entry.

You can revoke paired phones on the same page.

### Notifications (optional)

Settings > Notifications can send alerts to an **ntfy** topic or a **Discord webhook** when a task needs you, a gem
risk was refused, research started, or a round finished.

### Daily clan report in Discord (optional)

The Dashboard's **Clan** card can post a **daily clan activity report** to a Discord channel. Paste that channel's webhook link into
"Clan report webhook" (in Discord: channel settings > Integrations > Webhooks > Copy Webhook URL), then choose the hour.
The report is the Clan tab's table as text: member, role, power, last active and status, with inactive members first.
Anvil Aide scans the clan just before posting. **Post to Discord** on the Clan tab sends it at once. This webhook is
separate from the notification webhook, so your own alerts never go to the clan channel.

## When a forged item needs you

Keep **Read my stats** on for Auto forge gear and Forge upgrade. When stats are outdated the app requests a new read before forging.
If an open item blocks that read, the existing guarded game restart can move it back to the anvil at most once in three hours.
If a red alert remains, check the reason in **Gear** and decide the item in the game. Record which item you kept in Gear.
A positive combined estimate can still exceed your allowed loss in damage or survivability. Those limits stay in effect.

## Finding a problem in the desktop Log

Choose a task under **Show**, enter part of a message such as **hammer** in **Find**, and optionally check **Warnings and errors only**.
Turn off **Follow newest** to read at your own pace. **Copy log** copies the displayed rows, up to the newest 1,500 matches
from 6,000 recent lines. Press **Esc** in Find to remove just the search or **Reset filters** to see all topics again.
**Clear view** discards the whole in-memory history, including hidden rows. The files on disk stay intact.

## Export / import

**Export / import** moves your settings, timers, tree maps, history and paired phones to another PC. It does not
move BlueStacks, the game or your game sign-in: set those up on the new PC first.

## Build and test (developers)

Build tools (needed only to compile):
- the Roslyn compiler at `C:\dev\Toolchains\VS2022\MSBuild\Current\Bin\Roslyn\csc.exe` (override with
  `AA_ROSLYN_CSC`);
- the Windows 10/11 SDK (for `Windows.winmd`).

The app's own copy is **`C:\dev\Anvil Aide\Anvil Aide.exe`** (the project root). It is always the latest version: a release is
built there, and Stream Deck buttons and shortcuts point there (the owner's rule for every app, 2026-11-11). Builds into another folder are
staging builds for tests only. A build copies the payload files (assets, README, changelog) only where they differ, so building into
a folder where the app is running works; a changed file that the running app holds open is an error.

```powershell
# Build the app into the project root (its Restart button relaunches the same file)
powershell -NoProfile -ExecutionPolicy Bypass -File Build.ps1

# Build into build\next with the test runner (build\AnvilAide.Tests.exe); the project root is rebuilt too, so it stays the latest
powershell -NoProfile -ExecutionPolicy Bypass -File Build.ps1 -OutputDirectory build\next -Test

# Build, then run every test (about 12 minutes; they never touch an emulator). AA_TEST_GROUP=<name> runs matching groups.
powershell -NoProfile -ExecutionPolicy Bypass -File tests\Run-Tests.ps1

# Headless check of the desktop window, and a demo with sample data (never connects to BlueStacks)
"build\next\Anvil Aide.exe" --self-test-ui
"build\next\Anvil Aide.exe" --demo

"Anvil Aide.exe" --version
"Anvil Aide.exe" --changelog
```

Launch the app for real use from Explorer, Stream Deck or a shortcut. A copy started by an automation tool running inside another
app's MSIX package (such as the Claude desktop app) gets that package's private copy of `%LOCALAPPDATA%`, not your settings.

Installers are never built during development. The Daily App Installer Queue produces them.

## Where things are

- `AGENTS.md`: rules for anyone changing the app.
- `DESIGN.md`: architecture and contracts.
- `SCREENS.md`: screen coordinates and forbidden zones.
- `research\`: captures and notes.
- `src\`, one folder per layer:
  - `Core`, `Device`, `Vision`: the foundation.
  - `Game`: screen classifier, catalog, safety gate, navigator and readers.
  - `Tree`: tech tree scrolling and planning.
  - `Combat`: PvP odds, item comparison and stat ranges.
  - `Tasks`: the chores.
  - `Engine`: scheduler, rounds and the BlueStacks instance.
  - `Remote`: the phone server and web app (`web\`).
  - `App`: the WPF window.
- Your data is in `%LOCALAPPDATA%\Anvil Aide\data`:
  - `settings.json`, `state.json` (timers), `knowledge.json` (latest readings);
  - `history\` (PvP fights, stat cards, forged items, clan snapshots);
  - `diagnostics\` (screens Anvil Aide refused to tap);
  - `logs\`.
- `NOTICE.md`: the combat model is ported from the MIT-licensed `1vcian/fm` project. Game data belongs to the
  game's owners.

## Launcher

Open the app from App Management or your usual shortcut to check for signed updates at startup. The launcher stages new binaries separately and switches versions after the new app starts. Running sessions are left open. Restart inside the app relaunches the current build. The 4 AM installer queue publishes the signed update alongside the installer.

## About this public copy

This repository is a public copy of Anvil Aide's source, refreshed from the author's private repository about once a
week; its history starts on 2026-11-26. The live game captures that the tests use as fixtures (`research\`) are not
included, so the test groups that load them fail here; the other tests run. Player, clan and server names in the
code, tests and docs are fictional. `Build.ps1` also needs the shared
build helpers (`Build.Common.ps1`) from the author's private maintenance kit, which are not included.
