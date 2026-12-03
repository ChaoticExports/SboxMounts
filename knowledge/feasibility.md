# Feasibility tiers: Dylan's Steam games (checked 2026-12-03)

Tiers: **A** = easy, well-trodden tools, a few sessions. **B** = doable, real reverse-engineering/porting work. **C** = large or partly unknown formats. **D** = blocked on unsolved formats. **Shipped** = official s&box mount exists.

## Installed now

| Game | Engine | Size | Static props | Maps | Characters | Animations | Sounds | Overall |
|---|---|---|---|---|---|---|---|---|
| The Paradox Project (own game) | Unity 6, Mono | 4.5 GB | A | A/B | A | B (Generic) / C (Humanoid) | B | **A — first target** |
| HITMAN World of Assassination | Glacier 2 | 88.5 GB | B | C | B | D | B | **B** (props/characters), deep-dive in `games/hitman-woa.md` |
| Balatro | LÖVE 2D | 67 MB | 2D sprites only | — | — | — | A | Low value for 3D Sandbox |
| Wallpaper Engine | — | — | — | — | — | — | — | Not a game, skip |

## In the library folders but not installed (folders are leftovers)

Install any of these in Steam to try them.

| Game | Engine | Tier guess | Note |
|---|---|---|---|
| Garry's Mod | Source | **Shipped** | Official SourceEngine mount covers `gmod` |
| Risk of Rain 2, Escape from Duckov, Over The Top WW1, Vampire Survivors | Unity | A (same Unity mount) | Reuse the Paradox Unity mount. IL2CPP builds need type trees from Il2CppDumper. |
| Palworld, S.T.A.L.K.E.R. 2, The Outlast Trials | Unreal 4/5 | B/C | CUE4Parse (C#, Apache-2.0); AES keys and Oodle needed; animations C |
| Enshrouded | Holistic (Keen, proprietary) | C | Little public tooling |
| Ravenbound | Apex (Avalanche) | C | Some community Apex tools |
| Wardogs, Zombies-Arent-Real | unknown | ? | Check engine when installed |
| Space Engineers | VRAGE | B | `.mwm` models documented |
| Arma 3 | Real Virtuality | C | PBO/P3D/ODOL, binarized |
| Civilization VI | Firaxis LORE | C | Granny animations |
| Rust | Unity (IL2CPP) | B | |
| Stardew Valley, Slay the Spire, Balatro | 2D | Low value | |

Last verified: 2026-12-03
