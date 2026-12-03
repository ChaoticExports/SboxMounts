---
target: knowledge/sbox-gameplay-in-mounts.md
kind: add
from: paradox thread (echo v3/v4, PRs #13, #14)
evidence: engine source sbox-public dbff264 (BaseCombatWeapon.WorldModel.cs CreateWorldModel, SkinnedModelRenderer.Bones.cs, BaseInventoryComponent.Actions.cs Remove); Sandbox gamemode source on Dylan's PC (Player.cs, PlayerCarry.cs, Physgun.cs, UndoSystem.cs, ProjectileEntity scorch); builds 0 errors 16:56 and 17:05
---

- A non-player weapon holder's body renderer needs `CreateBoneObjects = true`; `CreateWorldModel` parents the world model to `GetBoneObject(HoldBone)` and falls back to the weapon's own object (the holder's feet).
- Show a tool without creating it: `GameObject.GetPrefab(path)` → the prefab's `BaseCombatWeapon.WorldModelPrefab` + `HoldBone`, cloned onto the bone. Sandbox tools (Physgun/Toolgun/Camera, ScreenWeapon subclasses) assume a Player owner.
- Sandbox-package state a mount can only reach by reflection (type and member names): `Player.Health/Armour/MaxHealth` ([Sync] floats), `Physgun._state` (GrabState: Active, GameObject, EndPoint), `PlayerCarry.Held` (GameObject). Their events (IPhysgunEvent, ICarryEvent, ISpawnEvents, IUndoEvents) can't be implemented by a mount.
- Undo destroys the spawned GameObjects (UndoSystem Entry.Run), so "spawn became invalid" is a usable despawn signal.
- Leftovers to clear on a world reset: `Decal` components (scorch prefab parents to the hit object), roots tagged `effect`/`debris` (gibs), `ragdoll`, `projectile`. `BaseInventoryComponent.Remove` destroys the item.
- A tape-driven body: CapsuleCollider on a Rigidbody with `MotionEnabled = false`, moved by transform, pushes props; implement `Component.IDamageable` to take bullet damage; `ModelPhysics { Renderer, Model }` added at death ragdolls the current pose.
- Hitman planning note: the Paradox port worked because the game's source described the mechanics. For games without source (Hitman), gameplay (targets, detection, trespass) must be designed fresh; run a feasibility step on level data (TEMP/TBLU zones and routes, AIRG navmesh, MJBA animation) before code. The engine's BaseNpc/NpcAwareness/Disposition/Factions are the base to build on.

Outcome: edited — engine/Sandbox claims checked in sbox-public @ dbff264 (CreateWorldModel, Remove, UndoSystem Entry.Run, scorch parent, tags) and PRs #13/#14; camera tool corrected to CameraWeapon : BaseSandboxWeapon; "Rigidbody body pushes props" dropped as superseded by the echo-v5 request (PR #16 playtest); Hitman planning note moved to games/hitman-woa.md.
