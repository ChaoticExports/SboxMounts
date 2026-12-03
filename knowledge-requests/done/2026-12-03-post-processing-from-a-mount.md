---
target: knowledge/sbox-mount-api.md
kind: add
from: shader thread (PR #15, #18; split from 2026-12-03-custom-shaders-in-mounts.md)
evidence: PR #15 commits 08f65f4 (pass on the camera after the 17:52 playtest showed a loose pass never rendered) and PR #18 cfeb7fe (IUpdateSubscriber on the attacher); mounts/ParadoxProject/ParadoxCellShade.cs; mounts/ParadoxProject/Shaders/paradox_cellshade.shader compiles against the installed s&box core shaders (Normals::Sample(int2) comes from the install's common/classes/Normals.hlsl, not in the sbox-public tree at dbff264); Dylan confirmed the cel pass in game 2026-12-03
---

Add a "Post-processing from a mount" section (verified in game 2026-12-03):

- A full-screen effect is a `BasePostProcess<T>` component with `Render()` that sets `Attributes` and calls `Blit( BlitMode.WithBackbuffer( material, Stage.AfterOpaque, order, false ), name )`; the shader reads the scene as `Texture2D ... < Attribute( "ColorBuffer" ); SrgbRead( true ); >` (template: `addons/sandbox/Assets/postprocess/comicprint/comicprint.shader`). `Stage.AfterOpaque` gives the linear HDR image before transparents and tonemapping.
- Depth and normals in a post shader: `#include "common/classes/Depth.hlsl"` / `"common/classes/Normals.hlsl"`; `Depth::GetLinear( pixel )` is view depth in inches, `Depth::GetWorldPosition( pixel )`, `Normals::Sample( int2 pixel )` world normal (rebuilt from depth if there's no G-buffer). Sky: linear depth near `g_flFarPlane`. All take pixel coordinates, not UVs.
- The effect must live on the camera's GameObject (or in a `PostProcessVolume`): one sitting loose in a level never rendered. Add it to `Scene.Camera.GameObject` at runtime from a level component.
- That level component needs `Sandbox.Internal.IUpdateSubscriber` for `OnUpdate` to run (same as EchoDirector): without it `OnStart` ran and `OnUpdate` silently never did.

Outcome: edited — BasePostProcess/WithBackbuffer/Stage order/PostProcessSystem camera-or-volume rule checked in sbox-public @ dbff264; corrected the evidence: Normals::Sample(int2) IS at dbff264 (core/shaders/sbox/classes/normals.slangh via legacy/common/classes/Normals.hlsl); comicprint at dbff264 is Slang, so the legacy ColorBuffer syntax is cited from our shader; in-game confirmation backed by PRs #15 (08f65f4) and #18 (cfeb7fe).
