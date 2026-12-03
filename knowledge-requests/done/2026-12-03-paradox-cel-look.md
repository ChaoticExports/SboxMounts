---
target: knowledge/games/the-paradox-project.md
kind: add
from: shader thread (PR #15, #18; split from 2026-12-03-custom-shaders-in-mounts.md)
evidence: Dylan's Unity project: Settings/PC_Renderer.asset, Assets/Paradox/Art/CellShading/CellShadeTrial.shader and CellShadeTrial_B material; Dylan's in-game feedback 2026-12-03 (cel look a bit weak, thin outlines)
---

The game's cel look is a URP Full Screen Pass renderer feature ("Cell Shade Trial" on `Settings/PC_Renderer.asset`, `Assets/Paradox/Art/CellShading/CellShadeTrial.shader`, material CellShadeTrial_B): log2 luminance bands, depth/normal ink lines, rim. Ported as `mounts/ParadoxProject/Shaders/paradox_cellshade.shader`; Dylan found B's values weaker in s&box than in the game, so the defaults lean towards variant C.

Outcome: accepted — Unity-project paths and Dylan's feedback are Dylan-PC only, backed by ParadoxCellShade.cs doc comments, PR #15/#18 and the shaders retro; added a "Cel look" section to games/the-paradox-project.md.
