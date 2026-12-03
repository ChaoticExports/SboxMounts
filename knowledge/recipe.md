# General recipe: mounting a new game

The `mount-new-game` skill runs this. Each step has an exit check; stop and write a retro if a step fails twice.

## 0. Pre-checks (10 min)
- Is the game already covered by a shipped mount (see `sbox-mount-api.md`)? If so, it just needs installing.
- Is there a community mount? Check `community-mounts.md`, GitHub search `sbox mount <game>`, sbox.game.
- Steam app id, install folder, size. Confirm it's actually installed (an `appmanifest_<id>.acf` exists).
- Legal note in `legal.md` for the publisher.

## 1. Identify engine and containers
- Look at the install root: `UnityPlayer.dll` + `*_Data/` = Unity (`Managed/` = Mono, `il2cpp_data/` = IL2CPP). `*.pak`/`*.utoc`/`*.ucas` + `Engine/` = Unreal. `*.rpkg` = Glacier 2. `*.vpk` = Source (already mounted). `*.bundle`/`*.w2*` = REDengine. `*.ba2`/`*.bsa` = Creation Engine.
- Record archive formats, compression (zlib/LZ4/Oodle/zstd), encryption (AES keys for Unreal, XTEA for Glacier package defs).
- Exit check: the engine sub-skill exists, or write one from `templates/` first.

## 2. Find tools and format docs
- Prefer a maintained **C# library** (can be vendored into the mount). Otherwise port from a reference implementation (Rust/C++/Python), keeping the license.
- Record each tool in `tools.md` with language + license via a knowledge request.

## 3. Archive reader (in place)
- Implement index parsing + single-entry read over `InitializeContext.GetFileSystem(appId)`. Never extract the whole archive.
- Exit check: a console command lists N entries and reads one entry's bytes, with timing.

## 4. Vertical slice: one textured static prop
- Texture decoder → `Texture`. Mesh decoder → `Model.Builder` (positions, normals, tangents, UVs, indices; fix axis + units: s&box is Z-up, 1 unit = 1 inch). Material → stock complex shader with color/normal/roughness.
- Register under a readable path. Exit check: spawn it in Sandbox and screenshot.

## 5. Breadth: all props, textures, materials, sounds
- Name resolution (hash → path lists), categories/folders, thumbnails.
- Sounds: decode to PCM (Wwise `.wem` Vorbis/Opus, FMOD FSB5, Unreal `.ubulk`...).

## 6. Characters
- Skinned mesh + skeleton (bind pose) → model with bones. Spawnable as ragdoll if physics bodies can be made (capsules per bone is fine).

## 7. Maps
- Walk the level/entity data, place models with transforms, collision from render mesh or game collision. Lighting: s&box lights + baked-in look approximations.

## 8. Animations (hardest)
- Decode clips to per-frame local bone transforms → `AnimationBuilder`. Proprietary/compressed (Morpheme, ACL, Havok) formats may be blocked. Retargeting to Citizen rig is a later stretch.

## 9. Deploy, test, retro
- Build on Dylan's PC, deploy to `<sbox>\mounts\<Name>\`, start Sandbox, spawn, screenshot. Then run the `retro` skill.

Last verified: 2026-12-03
