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
When Dylan reports something missing or wrong in game, probe before guessing: add a mode to the probe tool (`tools/unity-probe` branch for Unity) that dumps the objects, components, materials or colliders involved, run it on his PC, then fix. Most Paradox playtest bugs were found this way; the rest came from the mount's own log.
Exit check: the probe output names the object or field behind the bug before any fix is written.

## Gameplay in a mount
A mount can ship gameplay components and ConCmds; the game's own scripts don't come across, so rebuild the systems Dylan cares about from his source (only for games whose code he owns). Details: `knowledge/sbox-gameplay-in-mounts.md`.
- Implement `Sandbox.Internal.IUpdateSubscriber` on any component that needs OnUpdate.
- Pick keys that s&box and the editor don't already use (see `knowledge/sbox-gameplay-in-mounts.md`).
- Log every state change through a named `Sandbox.Diagnostics.Logger`, so a playtest can be read from `<sbox>\logs\`.
- Use the engine's weapon, inventory and prop APIs instead of faking them (see `knowledge/sbox-gameplay-in-mounts.md`).
- Give Dylan a short checklist per playtest, and fix everything reported in one build.
Exit check: the s&box log shows the component's first-update line, and each playtest item has a log line that proves it ran.

## 5. After each attempt
Run the `retro` skill. Update the status artifact page for Dylan only if he needs to see or decide something.

## Testing in s&box
- Close s&box before deploy. Deploy target `<sbox>\mounts\<GameName>\`.
- Launch s&box → enable the mount in the mounts menu → start Sandbox → spawn menu → mounts tab.
- Logs: `<sbox>\logs\` (mount logger is named after `Ident`).
