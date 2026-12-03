---
name: mount-new-game
description: Take a Steam game Dylan owns and get it mounted in s&box (props, textures, sounds, then maps, characters, animations). Use when starting or continuing a mount for any game in SboxMounts.
---

# Mount a new game

Follows `knowledge/recipe.md`. Read these first: `CLAUDE.md`, `knowledge/sbox-mount-api.md`, `knowledge/feasibility.md`, and the game's `knowledge/games/<game>.md` if it exists.

## 0. Pre-checks
- Installed in Steam? On Dylan's PC (device folder access to `D:\SteamLibrary\steamapps` / `C:\Program Files (x86)\Steam\steamapps`): `appmanifest_<appid>.acf` exists and `SizeOnDisk` looks complete. If not installed, stop and ask Dylan to install it (account/disk action).
- Shipped mount already covers it? (list in `sbox-mount-api.md`) → done, tell Dylan.
- Community mount exists? → evaluate it before writing our own.
- Legal row in `knowledge/legal.md`. Missing → file a knowledge request; continue (local use is fine), but don't plan public use.

## 1. Identify the engine
Use the fingerprints in `knowledge/recipe.md` §1. Then load the matching sub-skill:
- Unity → `.claude/skills/engine-unity/`
- Glacier 2 (`*.rpkg`) → `.claude/skills/engine-glacier2/`
- Unreal (`*.pak`, `*.utoc`) → `.claude/skills/engine-unreal/`
- Anything else → write a new `engine-<name>/SKILL.md` using the same sections as the others (Fingerprint, Containers, Libraries, Asset mapping, Pitfalls), PR it, then continue.

## 2. Create the mount project
- Branch `mount/<ident>-<step>`. Never a worktree.
- Copy `templates/mount-template/` to `mounts/<GameName>/` and rename everything: in the .cs `Ident`, `Title`, `AppId`, class names, namespace; in the csproj `AssemblyName` (`package.local.<ident>`), `RootNamespace`, `MountFolderName` (= `<GameName>`), the `Ident` AssemblyMetadata (`local.<ident>`), and the csproj file name.
- Exit check: after build, the DLL is in `<sbox>\mounts\<GameName>\` (not `mounts\Template\`) and the s&box log shows the mount's ident. A mount that builds but never appears almost always lacks the `Ident` metadata.
- Build on Dylan's PC (Remote Control session in `D:\CursorProjectsD\SBoxMounter`, which holds the repo checkout): `dotnet build mounts/<GameName> -p:SboxDir="D:\SteamLibrary\steamapps\common\sbox"`. Needs .NET 10 SDK; if missing, install it (free) and note it in the retro.

- Cloud sessions can't compile mounts (no .NET SDK download, no s&box DLLs). Write code in the cloud, then build on Dylan's PC with a Remote Control session in `D:\CursorProjectsD\SBoxMounter` (checkout at `SboxMounts\`). Expect a compile-fix round-trip.

## 3. Vertical slice (one spawnable textured prop)
Follow the sub-skill's slice steps. Exit check: Dylan's s&box shows the mount in the mounts list, the prop appears in the Sandbox spawn menu / asset browser under `mount://<ident>/`, and a screenshot of it spawned is saved under `D:\CursorProjectsD\SBoxMounter\screenshots\` (local only).

## 4. Widen in this order
props + textures → materials quality → sounds → characters (bind pose + ragdoll) → maps → animations. One PR per step. Each step ends with a test spawn.

## Diagnose from data
When Dylan reports something missing or wrong in game, probe the game files before guessing: extend the probe tool (`tools/unity-probe` branch for Unity) with a mode that dumps the objects, components, materials or colliders involved, run it on his PC, then fix. Every Paradox playtest bug was found this way.

## Gameplay in a mount
A mount can carry more than content: its components and ConCmds join the game's type library, and a level loader hook (`OnLevelBuilt` for Unity) can add them to the map. The game's own scripts don't come across; rebuild the systems Dylan cares about as s&box components from his source (only for games he owns the code of, like Paradox).
- Components built with plain dotnet must implement `Sandbox.Internal.IUpdateSubscriber` (or the fixed-update/pre-render ones), or OnUpdate silently never runs.
- Don't bind F1, F2, F6 (video record), F11, or the editor's F2/F3/F7/F8/F9. F4 and F10 are free.
- Log through a named `Sandbox.Diagnostics.Logger` at every state change, so a playtest can be read from `<sbox>\logs\` instead of asking Dylan.
- Use the engine's gameplay APIs instead of faking: `BaseCombatWeapon.IHolder` + `BaseInventoryComponent` let a non-player body hold and fire real weapons; `BaseCombatWeapon.IEvents` reports a player's shots; Sandbox-spawned props are root objects tagged `removable` with a `Prop`.
- Keep each playtest to a short checklist of what to try, and fix everything reported in one build.

## 5. After each attempt
Run the `retro` skill. Update the status artifact page for Dylan only if he needs to see or decide something.

## Testing in s&box
- Close s&box before deploy. Deploy target `<sbox>\mounts\<GameName>\`.
- Launch s&box → enable the mount in the mounts menu → start Sandbox → spawn menu → mounts tab.
- Logs: `<sbox>\logs\` (mount logger is named after `Ident`).
