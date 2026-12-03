# Unity (engine notes for mounts)

Facts for the shared Unity mount base (`engines/Unity/`). Game-specific numbers live in `../games/`. s&box material slots and features are in `../sbox-mount-api.md` ("Runtime materials on complex.shader").

## Class database

Player builds strip type trees, so AssetsTools.NET needs a `classdata.tpk`. Use the AssetRipper/Tpk nightly (see `../tools.md`); it covered Unity 6000.6.0f1 via closest-version match on 2026-12-03. UABEA's bundled tpk (v8, 2024-11) is too old for 6000.6. Source, run id and SHA-256 of the committed file: `vendor/Tpk/README.md`.

## Transparency, cutout, tiling

Detection rule that matched every glass material in The Paradox Project (unity-probe `mats` mode on level0, 2026-12-03); implemented in `engines/Unity/UnityMaterials.cs`:
- **Transparent** if URP/Synty `_Surface == 1`, or `m_CustomRenderQueue` is 3000-4999. Opacity comes from `_BaseColor.a` (the tint alpha). Map to `F_TRANSLUCENT` with the tint alpha in `g_flOpacityScale` (plus `F_DO_NOT_CAST_SHADOWS` for glass).
- **Cutout** if `_AlphaClip == 1`; threshold `_Cutoff` (default 0.5). Map to `F_ALPHA_TEST` + `g_flAlphaTestReference`.
- Don't use `_Mode` outside the built-in Standard shader: Synty `Generic_Glass_Opaque` has `_Mode` 3 but render queue 2000 and really is opaque.
- Tiling/offset: the main texture's `m_Scale`/`m_Offset` map to `g_vTexCoordScale`/`g_vTexCoordOffset`.

## Synty asset packs

From UnityProbe output on The Paradox Project (Dylan's PC, 2026-12-03, branch `tools/unity-probe`). Likely true for any game using these packs (guess).
- POLYGON materials (shaders `Synty/Generic_Basic`, `Synty/Generic_Standard`, ...) use `_Albedo_Map`, `_Normal_Map` (DXT5nm, see "Normal maps" below), `_Emission_Map`, `_Metallic_Smoothness_Map`.
- Sidekick character parts (shader `Shader Graphs/Sidekick_ShaderGraph`) use `_ColorMap`, a 32x32 RGB24 palette the UVs index into.
- Sidekick part meshes (`SK_<FACTION>_...`) have their main submesh in topology 2 (quads). Split each quad (a,b,c,d) into (a,b,c)+(a,c,d), same winding (`UnityMeshLoader.cs`). Before this, sbox.log showed "submesh 0 topology 2 skipped" on ~25 SK_* meshes.
- Synty ships collision meshes named `<Mesh>_Convex` (e.g. `SM_Wep_Pistol_01_Convex`); use them as the render mesh's collision when present.
- Some SkinnedMeshRenderers carry an untextured URP `Lit` placeholder material.
- Mesh name prefixes: `SM_Prop`, `SM_Bld`, `SM_Env`, `SM_Veh`, `SM_Wep`, `SM_Chr` (static), `SK_*` (Sidekick parts). The Unity base uses them for spawn-menu categories (`UnityCategories.cs`).

## Synty Shader Graph property meanings

Read from the graph wiring in Dylan's Paradox Unity project (`Assets/ShaderGraphs`: Generic_Basic/Standard, PolygonShader, Foliage) and ported in `engines/Unity/Shaders/*.shader` + `engines/Unity/UnityMaterials.cs` (PR #15). In game 2026-12-03 the materials render with these shaders.
- Generic_Basic/Standard: emission is gated by `_Enable_Emission`; the normal map strength is `_Normal_Amount` (graph default 0, materials set 1). Generic_Standard lerps the albedo to `_Skin_Color`/`_Hair_Color` by `_Skin_Mask`/`_Hair_Mask`.
- PolygonShader (world triplanar): the triplanar tilings are multiplied by 0.01 (at tiling 1 a texture repeats every 100 m); `_Triplanar_Fade` 0..1 is remapped to 0.1..50 and `_Triplanar_Top_To_Side_Difference` 0..1 to 0.25..4. Normalise the blend weights by the largest axis before the `pow`, or fade 50 underflows to black (commit 50cbc25).
- Foliage: leaf where vertex colour blue > 0.5, else trunk; each part has its own map, tiling/offset, normal map and smoothness/metallic. Wind isn't ported yet.

## Normal maps

Unity DXT5nm normal maps can stay BC3 and be decoded in the shader the way Unity's `UnpackNormalmapRGorAG` does: x = r * a, y = g (then z rebuilt). The same decode handles RGB, BC5 and BC7 normal maps, where a = 1 (`unity_lit.shader` `UnpackUnityNormal`; checked in the PR #15 review). On the complex.shader fallback, DXT5nm (Unity format 12) still can't be bound to `g_tNormal` as is: `UnityMaterials.cs` binds a flat normal there. Handedness against the game is not yet checked (`unity_normal_flip_y` toggles green live).

Last verified: 2026-12-03 (engines/Unity on main @ 1f5b88b; sbox-public main @ dbff264 (2026-12-03); UnityProbe on Dylan's PC)
