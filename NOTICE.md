# Notices

## Combat model derived from 1vcian/fm (MIT)

The PvP odds simulator in `src\Combat` is a C# port of parts of the combat engine of the open-source project
**1vcian/fm** (https://github.com/1vcian/fm, MIT License). The port re-implements, in C# for .NET Framework 4.8:

- `src\Combat\Simulator.cs`: the 10 Hz PvP fight loop (from `src/engine/scene.ts`, `src/engine/modes.ts`, `src/pvp/simulate.ts`),
  simplified as documented in that file (skills off, no collision pushes, projectile flight as a delay).
- `src\Combat\Rng.cs`: the game's PCG random generator and the splitmix64 seed spreader (from `src/engine/rng.ts`).
- `src\Combat\AttackTiming.cs`: the attack-interval and double-strike formulas (from `docs/attack-timing.md` and `src/utils/constants.ts`).
- `src\Combat\FairyRules.cs`: the season fairy rules (from `src/utils/fairies.ts`).

The upstream licence text (the `LICENSE` file of 1vcian/fm) is reproduced here as the licence requires:

```
MIT License

Copyright (c) 2026 1vcian

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Game data

The numbers in `src\Combat\GameData.cs` and `src\Combat\StatRanges.cs` (PvP rules, weapon windups, substat roll ranges, fairy
tables) are game data. They belong to the game's owners (the publisher of Forge Master). They were read from the parsed game
configs that 1vcian/fm publishes (`public/parsed_configs/2026_10_27_09_45`: `PvpBaseConfig.json`, `WeaponLibrary.json`,
`SecondaryStatLibrary.json`, `ItemBalancingConfig.json`, `BaseConfig.json`, `ProjectilesLibrary.json`) and are used only so the
app can estimate fight odds for the player's own account. Re-check them after every game update. MIT covers the ported code, not
the game's data.

The tech tree layout and node names in `src\Tree\TechTreeNames.cs` (which node sits where in the Forge, Power and SPT trees) come
from `public/parsed_configs/2026_11_16_09_55/PlayerTechTreePositionLibrary.json` of the same project. They are used only to show the
nodes' names; nothing is tapped or verified by them.

## Other

Anvil Aide is not affiliated with the publisher of Forge Master or with BlueStacks. It contains no third-party binaries.
