# Community mounts and how they were built

| Mount | Game / engine | Repo | Approach |
|---|---|---|---|
| tw3-sbox-mount | The Witcher 3 (REDengine 3) | github.com/Claw256/tw3-sbox-mount | Clean-room pure C#. Bundle reader → CR2W typed reader → textures, meshes, skinned meshes, rigs, `.w2anims` as native s&box `AnimationClip`s, Wwise audio, terrain, foliage, nav. Translates the game's DXIL shaders into s&box shaders at runtime. Stores nothing but a shader cache. Built largely with Claude (repo has CLAUDE.md, plans/, NEXT_SESSION_PROMPT.md). |
| sbox-blam-mount | Halo CE / 2 / 3 via MCC (Blam) | github.com/smilefordiscord/sbox-blam-mount | C# tag readers for MCC map files; full maps with collision, fog, sky; skinned models, animations, ragdolls; Sandbox spawn-menu weapons with Halo rules. `build.bat` builds, compiles shaders with s&box's `ShaderCompiler.exe`, deploys to `<sbox>\mounts\blam\`. |
| cmg-divined/sbox-mounts | various | github.com/cmg-divined/sbox-mounts | Collection of mounts/emulators (README only checked). |
| Skyrim | Creation Engine | not located yet | Request: Librarian to find source. |

## Common pattern

1. Archive reader (index + per-entry read with decompression/decryption) over the read-only FS.
2. Format decoders → engine objects in memory (`Texture.Create...`, `Model.Builder`, `SoundStream`/`SoundFile`).
3. Material mapping: either approximate onto stock s&box shaders, or generate custom `.shader` files.
4. Scenes: walk the game's level/entity data, place models as GameObjects, add collision.
5. Animation last: skeleton first (bind pose), then clips; retarget only if the rig differs.
6. Optional: gameplay prefabs tagged so the Sandbox spawn menu lists them.

Last verified: 2026-12-03
