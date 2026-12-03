---
target: knowledge/games/the-paradox-project.md, knowledge/sbox-mount-api.md
kind: add
from: thread fixing Paradox textures/collision (PR #3), probe on branch tools/unity-probe (6c813ad)
evidence: UnityProbe output on Dylan's PC 2026-12-03; s&box sbox.log "submesh 0 topology 2 skipped" on ~25 SK_* meshes; engine ModelBuilder.Collision.cs
---
Paradox Project / Synty facts:
- Synty POLYGON materials (shaders "Synty/Generic_Basic", "Generic_Standard") use `_Albedo_Map`, `_Normal_Map` (DXT5nm), `_Emission_Map`, `_Metallic_Smoothness_Map`. Sidekick parts ("Shader Graphs/Sidekick_ShaderGraph") use `_ColorMap`, a 32x32 RGB24 palette.
- 2,889 Sidekick part meshes (SK_<FACTION>_...) have their main submesh in topology 2 (quads). Split (a,b,c,d) into (a,b,c)+(a,c,d).
- 2,952 of 5,772 meshes are drawn only by SkinnedMeshRenderer; some skinned renderers carry an untextured URP "Lit" placeholder.
- Synty ships collision meshes named `<Mesh>_Convex`.
- Mesh name prefixes in the build: SM_Prop 1470, SM_Bld 418, SM_Env 330, SM_Veh 202, SM_Wep 93, SM_Chr 51, SK_* ~2,900.

s&box facts:
- `ResourceLoader.Flags |= ResourceFlags.DeveloperOnly` hides a model from the Sandbox mounts tab (MountContent.razor filters it) but keeps it loadable.
- The mounts tab tree comes from resource paths, so `models/<category>/<name>.vmdl` gives spawn menu folders.
- `ModelBuilder.AddCollisionHull/Mesh` only record shapes; hulls are cooked in `Create()`, so a try/catch around AddCollisionHull can't catch degenerate hulls. `AddCollisionMesh` can't be simulated: don't give such models mass.
- The mounts tab preview bake loads every listed model (1,604 "still alive" at shutdown), so hiding parts matters for memory.

Outcome: edited — Synty/Sidekick facts went to the new knowledge/engines/unity.md (not one game), counts to the Paradox file, s&box facts to sbox-mount-api.md; DeveloperOnly filter and collision cooking checked in source.
