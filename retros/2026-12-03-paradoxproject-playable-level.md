# Retro: The Paradox Project: textures, level as a map, echo loop

Date: 2026-12-03 / Model: Claude Opus 5.5 (code; builds and probes ran through a Remote Control session on Dylan's PC) / Outcome: success. The level plays in Sandbox, the echo loop works, and props, glass and collision look right. Echo weapons, spawns and world reset (PR #10) are awaiting a playtest.

## What we tried
- Fixed the props first: materials, texture mips, collision and spawn-menu categories (PRs #3, #4).
- Dylan then changed the goal: play the game's world in s&box with the echo loop, not every prop.
- Built level0 as a mounted scene (`UnityLevelLoader`, PR #5).
- Rebuilt the echo system as s&box components in the mount (PR #6).
- Ran three playtests with Dylan, with a fix round after each (PRs #7, #8, #9).

## What worked
- The mount can ship gameplay: components and ConCmds in a mount DLL enter the game's type library, and `OnLevelBuilt` can drop a director into the level.
- Reading Unity's own colliders gave the right collision, including collider-only objects such as the engine ring segments.
- Remote Control on Dylan's PC as the build/probe/deploy loop: about 1 minute per build, with a hash check on the deployed DLL.
- A probe tool (`tools/unity-probe`, modes mesh/level/go/lods/colliders/mats/tiling) answered every "why is X missing or wrong" question from data.
- The engine has NPC-grade weapon APIs (`BaseCombatWeapon.IHolder`, `IEvents`, `FirePrimary(GameObject)`, `BaseInventoryComponent`), so echoes can fire real weapons.

## What broke (with cause)
1. Synty textures were grey and black/white. Unity mips are stored largest-first and s&box wants smallest-first, so the chain must be reversed.
2. The spawn menu froze in "other": thumbnail baking of huge HoloChunk/Combined Mesh models. These are now hidden, along with anything over 2 MB.
3. Black/white checker on everything: `Material.Create` on complex.shader leaves unset slots (AO, metalness, tint mask, self-illum) on a 2x2 checker. Bind neutral textures to every slot.
4. Built-in shapes were missing (2,616 renderers): Cube/Sphere/Cylinder live in `Resources/unity default resources`. Index it, last, so game assets keep their plain paths.
5. LOD z-fighting: every LOD level rendered at once. Render LOD0 only.
6. Fell through the engine rings: collision came from renderers, but the rings' colliders sit on renderer-less objects. Build collision from Unity colliders.
7. Sphere/capsule colliders were wrong on scaled objects: s&box doesn't scale their positions and scales radius by x only. Bake the scale (signed for offsets, abs for the radius).
8. No echoes: `OnUpdate` never ran. A dotnet-built mount must implement `Sandbox.Internal.IUpdateSubscriber` itself, because the s&box codegen that normally adds it doesn't run.
9. F6 did nothing visible: it's s&box's video-record key. Used F4/F10 instead (F1/F2/F11 are taken in game; F3/F7/F8/F9 in the editor).
10. Glass was opaque: the transparency flags weren't mapped. Now `_Surface == 1` or queue 3000+ maps to `SetFeature("F_TRANSLUCENT")` with opacity from the tint alpha.
11. Echoes held the last weapon at their feet: copying "every skinned renderer under the body" also copied the weapon world model. Copy only bone-merged clothing, and skip anything under a `BaseCombatWeapon`.

## Time sinks
- Each playtest is a round trip through Dylan (minutes to an hour). Logging (`ParadoxEcho` logger) let us read what happened from his log instead of asking.
- Several bugs only showed in game: the checker, OnUpdate, the F6 key. An in-game self-test would catch these sooner. Dylan's approval for Claude to launch s&box itself is still pending.

## Facts learned (→ knowledge requests)
Already filed this session:
- `2026-12-03-unity-synty-sidekick-facts.md`
- `2026-12-03-unity-levels-and-mount-components.md`
- `2026-12-03-mount-components-and-material-slots.md`
- `2026-12-03-unity-transparency-and-shader-features.md`

New:
- `2026-12-03-sbox-gameplay-apis-for-mounts.md`: IUpdateSubscriber, reserved keys, weapon holder/events, the Sandbox "removable" tag, no public Deserialize.

## Skill changes
- **engine-unity:**
  - scene row: colliders from Unity colliders, LOD0 only, built-ins file;
  - new pitfalls: checker slots, built-ins file, collider-only objects, sphere/capsule scale, transparency mapping, LODs.
- **mount-new-game:**
  - a "Gameplay in a mount" section: what a mount can and can't carry, the update marker, keys to avoid, the playtest loop with logging, using the engine's weapon/inventory APIs;
  - a "Diagnose from data" step: build a probe before guessing.

## Next step
- Playtest PR #10:
  - spawn a prop;
  - shoot;
  - switch weapons;
  - end the cycle.
  The echo should redo all of it, and the prop should reset.
- After that:
  - physgun carries and throws;
  - fumbles when a taped item is gone;
  - nametags;
  - port the game's own machines (MachineRing etc.) one at a time.
