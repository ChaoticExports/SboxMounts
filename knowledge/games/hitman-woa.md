# HITMAN World of Assassination (Glacier 2)

- Steam app id **1659040**. Install: `D:\SteamLibrary\steamapps\common\HITMAN 3\` (88.5 GB).
- `Runtime\` holds **146 `.rpkg` files, 83 GB**: `chunkN.rpkg` base packages plus `chunkNpatch1..4.rpkg`. Largest: chunk0 14.5 GB, chunk1 5.4 GB. `Runtime\packagedefinition.txt` is XTEA-encrypted (rpkg-rs decrypts it) and defines partitions (base game, DLC, per-location chunks).
- `Retail\HITMAN3.exe`, D3D12, PhysX 3.

## Does a mount copy the game? No.
A mount opens the `.rpkg` files read-only through `InitializeContext.GetFileSystem(1659040)`, reads the package indexes (offset/size per resource), and seeks to single resources when a model is spawned. Extra disk: the mount DLL and optional thumbnail/shader caches (MBs). Extra RAM: the index of a few hundred thousand entries plus whatever is spawned.
The alternative people often use (RPKG-Tool "extract all" then import into an editor) **would** copy tens of GB. We don't do that. A one-off extraction of a handful of files for debugging is fine; delete afterwards.

## Containers
- RPKG v2: header, resource index (64-bit runtime resource id = hashed path), per-resource offset, compressed size, XOR-scramble flag; references list per resource. Data is LZ4 block-compressed and optionally XOR-scrambled with key `dc 45 a6 9c d3 72 4c ab` (from rpkg-rs `resource_package.rs`).
- Patches override base entries and carry "unneeded resource" (deletion) lists. Resolve newest patch first.
- Paths are hashes. Readable names come from the community hash list (glacier-modding). Without it, resources still load; they're just named by hash.

## Formats (glaciermodding.org resource table)
| Asset | Type | Public reader | Feasibility |
|---|---|---|---|
| Static mesh | PRIM | yes (io_scene_glacier, GlacierFormats, RPKG-Tool→glTF) | **Good** |
| Textures | TEXT + TEXD (mips) | yes (RPKG-Tool→TGA, GlacierFormats) | **Good**: BC formats map straight to s&box textures |
| Materials | MATI/MATT/MATB (+MATE class) | partial | **Medium**: map known params (diffuse, normal, specular) onto stock shader |
| Skinned mesh | weighted/linked PRIM | yes (Blender import) | **Good** |
| Skeleton | BORG | yes (Blender import) | **Good** → bones + ragdoll pose |
| Collision | ALOC (PhysX) | export only | Medium: use render mesh / hulls instead |
| Animation | MJBA (Morpheme) + MRTR rig | unfinished reader in io_scene_glacier source | **Hard**, research item |
| Audio | WWEM/WWES (.wem), WBNK, WWEV | via Wwise tools (vgmstream) | Medium (TW3 mount proves Wwise works in s&box) |
| Maps | TEMP/TBLU entity trees, bricks | entity parsing by community tools (QuickEntity, GlacierKit) | **Hard but possible**: large graphs of templated entities |

## Plan (after the Unity shakedown)
1. C# RPKG reader (port from rpkg-rs, Apache-2.0) + partition/patch resolution + hash list. Exit: list/read any resource.
2. TEXT/TEXD → `Texture`. PRIM → `Model`. Basic MATI mapping. Exit: spawn a static prop (e.g. a briefcase or rubber duck) in Sandbox.
3. All props + sounds.
4. Characters as posed models with BORG skeleton (47 in suit, NPCs) as ragdolls.
5. One location map (TEMP/TBLU walk).
6. MJBA animation research.

## Gameplay (planning note, not yet tried)
- The Paradox echo port worked because the game's own source described each mechanic (PRs #13-#17 read SafeRoomZone, WorkerAgent, EchoActor on Dylan's PC). HITMAN has no source, so its gameplay (targets, detection, trespassing) has to be designed fresh.
- Before writing gameplay code, run a feasibility step on level data: TEMP/TBLU zones and NPC routes, AIRG navmesh, MJBA animation (AIRG is not in the Formats table yet: unresearched).
- Build NPCs on the engine's `BaseNpc` with `NpcAwareness`, `Disposition` and `Factions` (`engine/Sandbox.Engine/Scene/Components/Game/Npc/` in sbox-public @ dbff264) rather than from scratch.

Legal: see `../legal.md` (EULA review pending).

Last verified: 2026-12-03 (Dylan's install; rpkg-rs main; glaciermodding.org; sbox-public @ dbff264 Npc folder)
