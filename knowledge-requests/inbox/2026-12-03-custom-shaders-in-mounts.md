---
target: knowledge/sbox-mount-api.md
kind: add
from: shader thread (PR #15, shaders/paradox-unity-shaders)
evidence: tools/compile-shaders.ps1 runs on Dylan's PC 2026-12-03; strings in sbox\mounts\Doom\package.local.doom.dll and GoldSrc; core/shaders/*.shader sources in the s&box install
---

Add a "Custom shaders in a mount" section:

- Shipped mounts (Doom, GoldSrc, IdTech3) ship compiled shaders as `mounts\<Name>\Assets\shaders\*.shader_c` and create materials with `Material.Create( name, "shaders/<file>.shader" )` (e.g. Doom's DLL contains `shaders/doom.shader`).
- `bin\managed\ShaderCompiler.exe -f <files>` only compiles files under the s&box root it runs from: run the real install's copy on a file elsewhere and it prints "Finished in 0 seconds" and compiles nothing. Build a stand-in root (junctions `bin` and `core` to the install, an empty `addons\<name>\Assets` for every addon or it throws DirectoryNotFoundException, sources under `mounts\<Mount>\Assets\shaders`), set `FACEPUNCH_ENGINE` to it, and run the compiler through the junction (`<root>\bin\managed\ShaderCompiler.exe`). Remove the junctions with `rmdir`, never a recursive delete. Script: `tools/compile-shaders.ps1`.
- Texture variables need a texture-processing annotation (`CreateInputTexture2D` + `Channel(...)`/`OutputFormat(...)`) or a `Source()`/`Attribute()`, or the compile fails with "Missing output texture format"; runtime `Material.Set( "g_tX", texture )` still binds them.
- Templates for a modern lit shader: `addons\sandbox\Assets\shaders\vertex_tint.shader` (`Material::Init`, `ShadingModelStandard::Shade( i, m )`) and `core\shaders\foliage.shader` (alpha test, back faces). `F_ALPHA_TEST`/`F_TRANSLUCENT` aren't in `common/features.hlsl`: declare them and their `StaticCombo`s before `#include "common/pixel.hlsl"` (sbox_pixel.fxc reads `S_TRANSLUCENT`). `Shade` already calls `AdjustAlphaToCoverage`.
- `Shader.Load( path )` is reported (PR #15 review) to return non-null for a missing path; check `FileSystem.Mounted.FileExists( path + "_c" )` instead. Unverified in game as of this request.
- Unity DXT5nm normal maps can stay BC3 and be decoded in the shader the way Unity's UnpackNormalmapRGorAG does (x = r * a, y = g); that also handles RGB/BC5/BC7 normal maps (a = 1).

Also for `knowledge/engines/unity.md`: Synty POLYGON graphs (Generic_Basic/Standard, PolygonShader, Foliage) property meanings, read from the graph wiring: Generic emission is gated by `_Enable_Emission` and the normal map by `_Normal_Amount` (graph default 0, materials set 1); Generic_Standard lerps to `_Skin_Color`/`_Hair_Color` by `_Skin_Mask`/`_Hair_Mask`; PolygonShader triplanar tilings are multiplied by 0.01 per metre, fade remaps 0..1 to 0.1..50 and top-to-side 0..1 to 0.25..4; Foliage picks leaf where vertex colour blue > 0.5, else trunk.
