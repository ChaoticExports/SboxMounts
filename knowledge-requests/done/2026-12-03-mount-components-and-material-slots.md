---
target: knowledge/sbox-mount-api.md
kind: add
from: Paradox playtest 2 diagnosis (thread making Paradox playable)
evidence: Dylan's s&box log 15:33 (director OnStart logged, no OnUpdate); TypeLibraryScriptResolver.GetMarkerInterfaces; compiled complex.shader_c slot list; Source1 mount material fallback (materials/dev/reflectivity_30.vmat)
---
- Components shipped in a mount DLL (built with plain dotnet) must implement `Sandbox.Internal.IUpdateSubscriber` (or IFixedUpdateSubscriber / IPreRenderSubscriber) themselves, or OnUpdate/OnFixedUpdate/OnPreRender never run. s&box's C# component generator adds these markers to game code; OnStart and IPressable work without them.
- `Material.Create(name, "shaders/complex.shader")` leaves unset texture slots on the engine's 2x2 checker. Slots: g_tColor, g_tNormal, g_tAmbientOcclusion, g_tMetalness, g_tTintMask, g_tSelfIllumMask, g_tHeight, g_tDetail, g_tDetailMask, g_tNormalDetail, g_tBentNormal, g_tAnisoGloss, g_tTransmissiveColor (no roughness texture). Bind neutral textures (AO/metalness/tint white, self-illum black, flat normal) or copy a compiled vmat.
- s&box default binds: F1 game info, F2 console, F6 video record, F11 devtools; editor F9 = scene.compile.

Outcome: edited — markers checked in TypeLibraryScriptResolver/Scene.ObjectIndex; slots taken as reported from the compiled shader; merged with the gameplay request into sbox-gameplay-in-mounts.md and the complex.shader section of sbox-mount-api.md.
