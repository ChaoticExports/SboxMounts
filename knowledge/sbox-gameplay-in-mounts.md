# Gameplay code in a mount

A mount DLL can carry gameplay, not just assets. Learned on the Paradox echo loop (PRs #6-#10, retro `retros/2026-12-03-paradoxproject-playable-level.md`). Engine facts checked in sbox-public main @ dbff264 (2026-12-03).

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

## Sandbox gamemode spawns

- Sandbox spawns props as root `GameObject`s tagged `removable` with a `Prop` component, plus a `BoxCollider` + `Rigidbody` when the model has no physics (`game/addons/sandbox/Code/Spawner/PropSpawner.cs`, `MountSpawner.cs`).
- Its `ISpawnEvents` and `IUndoEvents` are defined in the sandbox package, not the engine, so a mount can't reference them. Watch the scene for new `removable` objects instead.

## Re-creating objects

- `GameObject.Deserialize(JsonObject)` **is public** in sbox-public main (`GameObject.Serialize.cs` line 335). It has no XML doc comment, which is probably why it was missing from the installed `Sandbox.Engine.xml` (26.12.01) and was first reported as not public (guess).
- The Paradox echo loop keeps disabled clones instead: `go.Clone(new CloneConfig { StartEnabled = false })`, then enables a fresh clone to reset an object.

## Logging for playtests

- `new Sandbox.Diagnostics.Logger("ParadoxEcho")` writes to the app log in `D:\SteamLibrary\steamapps\common\sbox\logs\` (`Logging.cs`: `logs/<app>.log`, e.g. `sbox.log`), each line tagged with the logger's name. Reading that file after a playtest replaced asking Dylan what happened.

Last verified: 2026-12-03 (sbox-public main @ dbff264 (2026-12-03); Paradox playtests on Dylan's PC)
