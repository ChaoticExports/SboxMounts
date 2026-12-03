# Gameplay code in a mount

A mount DLL can carry gameplay, not just assets. Learned on the Paradox echo loop (PRs #6-#10, #13-#17, retro `retros/2026-12-03-paradoxproject-playable-level.md`). Engine facts checked in sbox-public main @ dbff264 (2026-12-03). Caveat: dbff264 may differ from the installed build (26.12.01; see `sbox-mount-api.md`, "Custom shaders in a mount"), so items without a playtest cite are unverified on the install.

## Components and commands

- Exposed types in a mount assembly (components, console commands, `[Library]` types) are added to the game's type library (`engine/Sandbox.Engine/Game/Mount/Directory.cs`, `AddTypeAssembly`). The Unity base drops a director into a level through `UnityGameMount.OnLevelBuilt`.
- **Update markers.** s&box only calls `OnUpdate` on components that implement `Sandbox.Internal.IUpdateSubscriber` (`Scene.ObjectIndex.cs`, `Component.cs`). Likewise `IFixedUpdateSubscriber` for `OnFixedUpdate` and `IPreRenderSubscriber` for `OnPreRender`. s&box's C# component generator adds these to game code (`TypeLibraryScriptResolver.GetMarkerInterfaces`); a mount built with plain `dotnet` doesn't get them, so **declare them yourself**: `class EchoDirector : Component, Sandbox.Internal.IUpdateSubscriber`. Without it Dylan's log showed `OnStart` but never `OnUpdate`. `OnStart` and `IPressable` work without a marker.
- `[Expose]` is `internal` (`Sandbox.Reflection/Attributes/ExposeAttribute.cs`); mount code can't use it.

## Keys already bound

Observed in playtests on Dylan's PC (2026-12-03):
- In game: F1 game info, F2 console, F6 video record, F11 devtools.
- In the editor: F2, F3, F7, F8, F9 (F9 = `scene.compile`); F6 is also the editor's `editor.video` shortcut (`EditorMainWindow.cs`).
- F4 and F10 were free; the Paradox echo loop uses them.

## Weapons for non-player bodies

All in `engine/Sandbox.Engine/Scene/Components/Game/`:
- Implement `BaseCombatWeapon.IHolder` (`GameObject`, `SkinnedModelRenderer Renderer`, `Ray CalculateAimRay(BaseCombatWeapon)`) on an object above the weapon, and add a `BaseInventoryComponent`.
- Inventory: `Pickup(prefabPath)`, `Switch(item)`. Fire with `BaseCombatWeapon.FirePrimary(GameObject attacker)`.
- A weapon posts `BaseCombatWeapon.IEvents.OnWeaponEvent(weapon, name)` to components on its GameObject and its ancestors; names are in `WeaponEvents` (`attack`, `deploy`, `holster`, `reload`, `reload_cancel`). Use it to record what a player's weapon did.
- **Hand bone.** The holder's body renderer needs `CreateBoneObjects = true`: `CreateWorldModel` (`Weapon/BaseCombatWeapon.WorldModel.cs`) parents the world model to `HolderRenderer.GetBoneObject(HoldBone)` (default `hold_r`) and falls back to the weapon's own GameObject, which showed the gun at the echo's feet (PR #14).
- **Body pose.** The engine drives the holder's body for a weapon (`holdtype`, `holdtype_handedness`, `b_attack`/`b_reload`/`b_deploy` gestures) only when the holder is a `PlayerController` (`BaseCombatWeapon.Hud.cs` `OnUpdate` calls `UpdateBodyAnimations` only for a player). A custom `IHolder` must set those parameters itself. The `HoldType` to citizen-option mapping (`CitizenHoldTypes`) is `internal`; the Paradox echo carries a copy (PR #16).
- **Show a tool without creating it:** `GameObject.GetPrefab(path)`, read the prefab's `BaseCombatWeapon.WorldModelPrefab` and `HoldBone`, clone the world model onto that bone. Sandbox's tools assume a `Player` owner (Physgun and Toolgun are `ScreenWeapon` subclasses, the camera is `CameraWeapon : BaseSandboxWeapon`), so don't give them to a non-player body (PR #14).
- `BaseInventoryComponent.Remove(item)` destroys the item's GameObject (`Inventory/BaseInventoryComponent.Actions.cs`).

## Scripted bodies and physics

- **To push props, use a non-static Collider and NO Rigidbody.** A collider without a Rigidbody gets a keyframed body that each physics step moves to the transform with velocity (`Collider.Keyframe.cs` `UpdateKeyframeTransform`), so it shoves props. A Rigidbody, even with `MotionEnabled = false`, is teleported on every transform change (`Rigidbody.cs` `OnLocalTransformChanged`): zero velocity, props are only depenetrated. Echo v4 used a kinematic Rigidbody and Dylan's playtest showed it walking through a beach ball; v5 (PR #16) dropped it.
- Implement `Component.IDamageable` to take bullet damage. Adding `ModelPhysics { Renderer, Model }` at death ragdolls the current pose (echo v4, PR #14).

## Sandbox gamemode spawns

- Sandbox spawns props as root `GameObject`s tagged `removable` with a `Prop` component, plus a `BoxCollider` + `Rigidbody` when the model has no physics (`game/addons/sandbox/Code/Spawner/PropSpawner.cs`, `MountSpawner.cs`).
- Sandbox's events (`ISpawnEvents`, `IUndoEvents`, `IPhysgunEvent`, `ICarryEvent`) are defined in the sandbox package, not the engine, so a mount can't reference or implement them. Watch the scene for new `removable` objects instead.
- Sandbox state a mount can only reach by reflection (public in the sandbox package's source, but that assembly isn't referenceable from a mount): `Player.Health`/`Armour`/`MaxHealth` (`[Sync]` floats), `Physgun._state` (`GrabState`: `Active`, `GameObject`, `EndPoint`, ...), `PlayerCarry.Held` (GameObject). Used by the echo loop in PR #13; on other gamemodes it degrades to a no-op.
- **NPCs** come from the entity spawner (`Spawner/EntitySpawner.cs` `SpawnPrefab`) as root objects tagged `removable` with a `BaseNpc` (namespace `Sandbox.Npcs`) and no `Prop`. NPC corpses come from `BaseNpc.CreateRagdoll` (engine; tag `ragdoll`, a `Prop`) and Sandbox adds `removable` (`GameLoop/GameManager.Npcs.cs`). So a "removable + Prop" filter catches corpses but not live NPCs (PR #16).
- **Undo** destroys the spawned GameObjects (`Player/UndoSystem/UndoSystem.cs`, `Entry.Run`), so "a taped spawn became invalid" is a usable despawn signal (PR #13).
- **Leftovers to clear on a world reset:** `Decal` components (the projectile scorch, `/prefabs/engine/scorch.prefab`, is parented to the hit object: `game/addons/sandbox/Code/Game/Weapon/ProjectileEntity.cs`), and root objects tagged `effect` (player gibs), `debris`, `ragdoll` or `projectile` (PR #13).

## Re-creating objects

- `GameObject.Deserialize(JsonObject)` **is public** in sbox-public main (`GameObject.Serialize.cs` line 335). It has no XML doc comment, which is probably why it was missing from the installed `Sandbox.Engine.xml` (26.12.01) and was first reported as not public (guess).
- The Paradox echo loop keeps disabled clones instead: `go.Clone(new CloneConfig { StartEnabled = false })`, then enables a fresh clone to reset an object.

## Logging for playtests

- `new Sandbox.Diagnostics.Logger("ParadoxEcho")` writes to the app log in `D:\SteamLibrary\steamapps\common\sbox\logs\` (`Logging.cs`: `logs/<app>.log`, e.g. `sbox.log`), each line tagged with the logger's name. Reading that file after a playtest replaced asking Dylan what happened.

Last verified: 2026-12-03 (sbox-public main @ dbff264 (2026-12-03), incl. game/addons/sandbox; Paradox playtests on Dylan's PC; PRs #13, #14, #16. Source facts without a playtest cite are unverified on the installed 26.12.01)
