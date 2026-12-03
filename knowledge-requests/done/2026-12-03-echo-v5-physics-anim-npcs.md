---
target: knowledge/sbox-gameplay-in-mounts.md
kind: add
from: Paradox echo v5 thread (PR #16)
evidence: sbox-public dbff264 Collider.Keyframe.cs UpdateKeyframeTransform, Rigidbody.cs OnLocalTransformChanged, BaseCombatWeapon.cs UpdateBodyAnimations, BaseCombatWeapon.Hud.cs OnUpdate, game/addons/sandbox Spawner/EntitySpawner.cs, BaseNpc.cs ragdoll tag; Dylan playtest 2026-12-03 (echo walked through a beach ball, guns at its side, NPCs not reset)
---

Add to the gameplay-in-mounts notes:
- A scripted body that should push physics props: give it a non-static Collider and NO Rigidbody. The collider's keyframed body is moved to the transform with velocity each physics step, so it shoves props. A Rigidbody (even MotionEnabled=false) is teleported on every transform change: zero velocity, props only get depenetrated.
- The engine poses a body for a held weapon (holdtype, holdtype_handedness, b_attack) only when the holder is a PlayerController (BaseCombatWeapon.OnUpdate). A custom IHolder must set those parameters itself; the HoldType to citizen-option mapping (CitizenHoldTypes) is internal.
- Sandbox NPCs come from the entity spawner as root objects tagged "removable" with a BaseNpc (Sandbox.Npcs) and no Prop. NPC death corpses are tagged "removable" and "ragdoll" and carry a Prop, so a "removable Prop" filter catches corpses but not NPCs.

Outcome: accepted — UpdateKeyframeTransform, Rigidbody.OnLocalTransformChanged, BaseCombatWeapon.Hud OnUpdate (player only), CitizenHoldTypes internal, EntitySpawner/BaseNpc/GameManager.Npcs tags all match sbox-public @ dbff264; the beach-ball playtest is Dylan-PC only, backed by PR #16.
