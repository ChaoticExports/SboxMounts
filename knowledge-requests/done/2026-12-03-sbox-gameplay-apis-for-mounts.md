---
target: knowledge/sbox-mount-api.md
kind: add
from: paradox thread (echo loop)
evidence: installed Sandbox.Engine.xml 26.12.01 on Dylan's PC; ParadoxEcho logs (no OnUpdate before the fix, 618-1971 samples per tape after); sbox addons/sandbox/Code/Spawner/PropSpawner.cs
---

Gameplay code in a mount:
- Components and ConCmds in a mount DLL load into the game's type library. Components built with plain dotnet must implement `Sandbox.Internal.IUpdateSubscriber` (or IFixedUpdateSubscriber / IPreRenderSubscriber) or OnUpdate never runs; s&box's codegen normally adds it. OnStart and IPressable work without it. `[Expose]` is internal.
- Keys already bound: F1 game info, F2 console, F6 video record, F11 devtools; editor F2/F3/F7/F8/F9. F4 and F10 were free.
- Weapons for non-player bodies: implement `BaseCombatWeapon.IHolder` (GameObject, Renderer, CalculateAimRay) above the weapon and add a `BaseInventoryComponent`; `Pickup(prefabPath)`, `Switch`, `FirePrimary(attacker)`. A player's weapon events (`attack`, `deploy`, `holster`, `reload`) reach components on its ancestors through `BaseCombatWeapon.IEvents`.
- Sandbox gamemode spawns props as root `GameObject`s tagged `removable` with a `Prop` (and a BoxCollider + Rigidbody when the model has no physics). Its ISpawnEvents/IUndoEvents live in the sandbox package, so a mount must watch the scene instead.
- No public `GameObject.Deserialize(JsonObject)`: keep disabled clones (`Clone(new CloneConfig { StartEnabled = false })`) to re-create objects later.
- Logging: a named `Sandbox.Diagnostics.Logger` writes to `<sbox>\logs\` under its name, which is how playtests were read without asking Dylan.

Outcome: edited — new file sbox-gameplay-in-mounts.md; corrected: GameObject.Deserialize(JsonObject) is public in sbox-public main (undocumented, so absent from the XML); Logger writes to logs/<app>.log tagged by name, not a per-logger file.
