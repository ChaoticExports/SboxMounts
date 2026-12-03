---
target: knowledge/engines/unity.md
kind: add
from: shader thread (PR #15, #18; split from 2026-12-03-custom-shaders-in-mounts.md)
evidence: Synty POLYGON shader graph wiring in Dylan's Paradox project (Assets/ShaderGraphs, Generic_Basic/Standard, PolygonShader, Foliage); ported in engines/Unity/Shaders/*.shader, PR #15
---

Add: Synty POLYGON graphs (Generic_Basic/Standard, PolygonShader, Foliage) property meanings, read from the graph wiring: Generic emission is gated by `_Enable_Emission` and the normal map by `_Normal_Amount` (graph default 0, materials set 1); Generic_Standard lerps to `_Skin_Color`/`_Hair_Color` by `_Skin_Mask`/`_Hair_Mask`; PolygonShader triplanar tilings are multiplied by 0.01 per metre, fade remaps 0..1 to 0.1..50 and top-to-side 0..1 to 0.25..4; Foliage picks leaf where vertex colour blue > 0.5, else trunk.

Outcome: edited — graph wiring is Dylan-PC only, backed by engines/Unity/UnityMaterials.cs and Shaders/*.shader (PR #15); "0.01 per metre" reworded to "x 0.01 (repeats every 100 m at tiling 1)" as the code comment says; added to engines/unity.md.
