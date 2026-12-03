---
target: knowledge/engines/unity.md
kind: add
from: paradox thread (glass transparency)
evidence: complex.shader_c strings and Sandbox.Engine.xml on Dylan's PC; unity-probe "mats"/"tiling" modes on Paradox level0; tw3-sbox-mount MeshLoader.cs uses Material.SetFeature
---

- Runtime materials on complex.shader can switch shader features with `Material.SetFeature( "F_TRANSLUCENT" | "F_ALPHA_TEST" | "F_DO_NOT_CAST_SHADOWS" | "F_RENDER_BACKFACES", 1 )`. Opacity = colour alpha x `g_flOpacityScale`; alpha test uses `g_flAlphaTestReference`. Tiling: `g_vTexCoordScale`, `g_vTexCoordOffset`. complex.shader ships compiled only (core/shaders/complex.shader_c); glass.shader ships as source.
- Unity transparency detection that matched every glass material in Paradox: URP/Synty `_Surface == 1`, or `m_CustomRenderQueue` in 3000-4999; opacity from `_BaseColor.a`. Cutout: `_AlphaClip == 1` with `_Cutoff`. Synty "Generic_Glass_Opaque" is really opaque (queue 2000) even though `_Mode` is 3, so don't use `_Mode` outside the built-in Standard shader.
- Paradox: only 3 of 823 materials use non-default tiling (Generic_Water x100), so tiling was not the cause of rough-looking textures.

Outcome: accepted — created knowledge/engines/unity.md; detection rule matches engines/Unity/UnityMaterials.cs; s&box shader facts placed in sbox-mount-api.md, glass.shader source confirmed in sbox-public.
