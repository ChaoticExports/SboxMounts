---
target: knowledge/sbox-mount-api.md, knowledge/games/the-paradox-project.md
kind: add
from: thread making Paradox playable in s&box (PRs #4, #5)
evidence: engine/Sandbox.Engine/Game/Mount/SceneLoader.cs, Directory.cs (AddTypeAssembly), TextureLoader.DDS.cs (GetMipData reverses chains); UnityProbe level mode (tools/unity-probe c69c3eb)
---
s&box:
- `SceneLoader<T>` builds a mounted SceneFile in code (`BuildScene`); `Title` shows in map pickers. `ResolveChild` serves derived child resources at `<parent path>/<name>`.
- `Model.Load` on a mount path runs the loader via `SyncContext.RunBlocking`; it asserts the main thread.
- Texture data with mips must be smallest-mip-first (engine DDS loader reverses DDS order). Add `WithStaticUsage()`.
- Mount assemblies' exposed types (components, console commands) are added to the game type library, so a mount can ship gameplay components.
- Sandbox `MountSpawner` adds a BoxCollider + Rigidbody when a model has no physics parts.

Paradox Project: only build scene is level0 = Assets/Paradox/Scenes/FacilityDraft3.unity: 15,848 active renderers (314 static-batched), 277 active lights (96 baked-only), PlayerSpawn marker. Echo system source: Assets/Paradox/Runtime/{Timeline,Echo,Performance}; cycle 300 s.

Outcome: accepted — SceneLoader, ResolveChild, Model.Load main-thread/RunBlocking, DDS mip reversal, AddTypeAssembly and MountSpawner checked in sbox-public main; level stats taken from UnityProbe (c69c3eb).
