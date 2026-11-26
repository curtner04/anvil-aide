# Anvil Aide — rules for anyone changing this app

Anvil Aide (AA) is a Windows companion for the mobile game Forge Master running in BlueStacks 5.
`C:\dev\AGENTS.md` (the owner's app standards) applies in full. `DESIGN.md` is the architecture contract
and `SCREENS.md` is the screen catalog; keep both current when behaviour changes.

## Public repository: fictional names only

This repository (`curtner04/anvil-aide`) is public. Everything committed uses fictional player, clan and
server names, and "the owner" instead of the owner's name.

- Never commit a real in-game name, the owner's name, an email address or a path inside a Windows user profile.
- The live game captures under `research\` show the real names. They stay local and are never committed
  (`.gitignore`). `research\private-names.json` maps each real name to its fictional one; when you write a test
  from a new capture, use the fictional name and add the new pair to that map (same length and same kind of
  character in each position, and a letter of the same kind for the clan reader's capital rule: c o s v w x z).
- The tests translate what OCR reads from the captures through that map (`tests\PrivateNames.cs`, through
  `WindowsOcr.LineFilter`, which the app never sets). Without the captures, the test groups that load them fail.
- The git hooks block a commit or push with a mapped name, a denied word, `research\` files, an identity other
  than `curtner04 <curtner04@users.noreply.github.com>`, or any commit of the archived private history
  (`refs/archive/private/*`, never pushed). Install them with `tools\Install-GitHooks.ps1`; check the whole tree
  with `python -I tools\check_private_names.py --tree`.

## Permanent rule: never spend pink gems (diamonds)

The owner's rule, carried over from the retired FM app (Oct 15, 2026) and restated Nov 4, 2026: Anvil
Aide must never spend the pink gem / diamond premium currency, in any mode, ever. There is no
setting, budget, override or "advanced" switch for it, and none may be added.

- Every automated tap/swipe goes through `Game.SafeInput`. Nothing else may call the device's
  input methods.
- Never tap: any **Skip** button (the forge level's Skip is grey or **blue**, depending on the gem balance), the pets **Slot +1** (200 gems), anything in the **Shop**, research
  **Cancel**, any button showing a pink gem icon, generic **Yes / Confirm / Buy** dialogs, unknown
  dialogs, the AUTO OFF skill toggle, chat.
- An unknown screen or an unverifiable target means "do not tap". Pause the task, save the frame
  to diagnostics, and retry later. Never guess with a blind fallback tap.
- The one narrow exception to "unknown dialogs": a game **info announcement** (live 2026-11-11, "Skin Giveaway!") may be closed with ONE verified tap on its
  **Okay**. It must be a centred white panel with a title, a body text and exactly one blue Okay or OK button; no close X, no second button, no price, currency or pink gem mark,
  and no words about buying or spending in its text. It is `ScreenId.Announcement`, closed only by `Catalog.Announcement.OkayAt`, never twice in a round, and Settings > Safety can
  switch it off. Any other dialog stays untouched, including every popup with a Yes / Confirm / Buy button, a price or a gem.
- The second narrow exception: a **red X** leaves an unknown screen (the owner, 2026-11-18: "pressing the red X will leave any screen where a red X is
  available"). Only `SafeInput.TapCloseX` may do it, only inside a navigator walk (`NavOptions.LeaveUnknownByRedX`), and only while the fresh frame is
  still Unknown. The target must be the round red close button under a panel with its white cross, or the red X that replaced a bottom-navigation icon,
  with no pink gem mark near it. One tap per screen: if the same X is still there afterwards the walk stops, and the frame is saved to diagnostics.
  Nothing else on an unknown screen is ever tapped.
- Gem-risk refusals are tested offline with fixtures. Never test them with a live purchase.

## Live game etiquette

- Only touch the BlueStacks instance selected in settings. Never stop, close or send input to any
  other instance (on the owner's PC: `Pie64` "The Tower", `Pie64_1` "Galaxy Defense").
- The owner also plays on his iPhone. Opening the game in BlueStacks can sign the phone out, so respect
  the "I'm playing" pause and never fight a "logged in elsewhere" state.

## Code constraints

- C# compiled by Roslyn (`C:\dev\Toolchains\VS2022\MSBuild\Current\Bin\Roslyn\csc.exe`,
  `-langversion:latest`) against .NET Framework 4.8 (inbox on every Windows 10/11 PC). Only use
  APIs that exist in .NET Framework 4.8: no `Span<T>`, no `System.Text.Json`, no `HttpClient`
  factory features, no `Index`/`Range` without polyfills. Records/`init` need the
  `IsExternalInit` polyfill in `src\Core\Polyfills.cs`.
- WPF UI loaded at runtime from embedded XAML (no compiled XAML). JSON via
  `System.Web.Script.Serialization.JavaScriptSerializer`.
- Windows OCR (`Windows.Media.Ocr`) through the WinRT projection; compile against the Windows SDK
  union `Windows.winmd` (build-time only).
- No third-party binaries. Code ported from `1vcian/fm` (MIT) keeps its attribution in `NOTICE.md`.
- Tests never touch the live emulator. They use fixtures and `FakeDevice`.
- Never build installers during development. The 4:00 AM queue does that.
