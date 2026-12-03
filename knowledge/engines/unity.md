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
- POLYGON materials (shaders `Synty/Generic_Basic`, `Synty/Generic_Standard`, ...) use `_Albedo_Map`, `_Normal_Map` (DXT5nm: needs repacking before `g_tNormal`), `_Emission_Map`, `_Metallic_Smoothness_Map`.
- Sidekick character parts (shader `Shader Graphs/Sidekick_ShaderGraph`) use `_ColorMap`, a 32x32 RGB24 palette the UVs index into.
- Sidekick part meshes (`SK_<FACTION>_...`) have their main submesh in topology 2 (quads). Split each quad (a,b,c,d) into (a,b,c)+(a,c,d), same winding (`UnityMeshLoader.cs`). Before this, sbox.log showed "submesh 0 topology 2 skipped" on ~25 SK_* meshes.
- Synty ships collision meshes named `<Mesh>_Convex` (e.g. `SM_Wep_Pistol_01_Convex`); use them as the render mesh's collision when present.
- Some SkinnedMeshRenderers carry an untextured URP `Lit` placeholder material.
- Mesh name prefixes: `SM_Prop`, `SM_Bld`, `SM_Env`, `SM_Veh`, `SM_Wep`, `SM_Chr` (static), `SK_*` (Sidekick parts). The Unity base uses them for spawn-menu categories (`UnityCategories.cs`).

Last verified: 2026-12-03 (engines/Unity on main @ eb3aeef; sbox-public main @ dbff264 (2026-12-03); UnityProbe on Dylan's PC)
