---
target: knowledge/sbox-mount-api.md
kind: add
from: shader thread (PR #15, shaders/paradox-unity-shaders)
evidence: tools/compile-shaders.ps1 runs on Dylan's PC 2026-12-03; playtest log line "using shaders/unity_lit.shader (mount folder True, mounted fs False)" (2026-12-03 17:21, after 4fd9b2f); PR #15; strings in sbox\mounts\Doom\package.local.doom.dll and GoldSrc; core/shaders/*.shader sources in the s&box install
---

Add a "Custom shaders in a mount" section:

- Shipped mounts (Doom, GoldSrc, IdTech3) ship compiled shaders as `mounts\<Name>\Assets\shaders\*.shader_c` and create materials with `Material.Create( name, "shaders/<file>.shader" )` (e.g. Doom's DLL contains `shaders/doom.shader`).
- `bin\managed\ShaderCompiler.exe -f <files>` only compiles files under the s&box root it runs from: run the real install's copy on a file elsewhere and it prints "Finished in 0 seconds" and compiles nothing. Build a stand-in root (junctions `bin` and `core` to the install, an empty `addons\<name>\Assets` for every addon or it throws DirectoryNotFoundException, sources under `mounts\<Mount>\Assets\shaders`), set `FACEPUNCH_ENGINE` to it, and run the compiler through the junction (`<root>\bin\managed\ShaderCompiler.exe`). Remove the junctions with `rmdir`, never a recursive delete. Script: `tools/compile-shaders.ps1`.
- Texture variables need a texture-processing annotation (`CreateInputTexture2D` + `Channel(...)`/`OutputFormat(...)`) or a `Source()`/`Attribute()`, or the compile fails with "Missing output texture format"; runtime `Material.Set( "g_tX", texture )` still binds them.
- Templates for a modern lit shader: `addons\sandbox\Assets\shaders\vertex_tint.shader` (`Material::Init`, `ShadingModelStandard::Shade( i, m )`) and `core\shaders\foliage.shader` (alpha test, back faces). `F_ALPHA_TEST`/`F_TRANSLUCENT` aren't in `common/features.hlsl`: declare them and their `StaticCombo`s before `#include "common/pixel.hlsl"` (sbox_pixel.fxc reads `S_TRANSLUCENT`). `Shade` already calls `AdjustAlphaToCoverage`.
- Detecting a missing compiled shader: `Shader.Load( path )` and `Material.FromShader( path )` return non-null for a missing path, and `FileSystem.Mounted` does NOT list a mount's own Assets folder (playtest 2026-12-03: all four reported missing while deployed). Check the mount's own file system instead: `BaseGameMount.ProjectFileSystem` (non-public, read by reflection) or `<s&box>/mounts/<Name>/Assets/<path>_c` on disk (`UnityGameMount.MountFileExists`). Confirmed in game: "using shaders/unity_lit.shader (mount folder True, mounted fs False)".
- Unity DXT5nm normal maps can stay BC3 and be decoded in the shader the way Unity's UnpackNormalmapRGorAG does (x = r * a, y = g); that also handles RGB/BC5/BC7 normal maps (a = 1).

Outcome: edited — applied to sbox-mount-api.md ("Custom shaders in a mount"), the Unity DXT5nm point to engines/unity.md; Shader.Load/ProjectFileSystem checked in sbox-public @ dbff264, compiler recipe and in-game log accepted on tools/compile-shaders.ps1 + PR #15 commits (Dylan-PC only, not rerun); templates changed to our unity_lit.shader because at dbff264 vertex_tint/foliage are Slang surfaces and ShaderCompiler has no -f (added a version-gap note).
