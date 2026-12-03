# The Paradox Project (Unity)

- Steam app id **5008600**. Publisher **Chaotic Exports LLC** (from `app.info`) = Dylan's own game.
- Install: `D:\SteamLibrary\steamapps\common\The Paradox Project\` (4.5 GB). Unity **6000.6.0f1**, **Mono** scripting (`TheParadoxProject_Data\Managed\Assembly-CSharp.dll`), D3D12, DirectStorage DLLs present.
- Data: `globalgamemanagers(.assets)`, `level0` (+`.resS`), `resources.assets` (+`.resS`, `.resource`), `sharedassets0.assets` (+`.resS`, `.resource`), `StreamingAssets\`. Uses AllIn13DShader (third-party asset).
- Dylan likely has the Unity source project (`D:\CursorProjectsD\ParadoxProject`, `E:\ParadoxProject`), which gives ground truth for checking the mount's output.

## Status (2026-12-03)

- Mount at `mounts/ParadoxProject/` on the shared Unity base (`engines/Unity/`). Builds and deploys to `D:\SteamLibrary\steamapps\common\sbox\mounts\ParadoxProject\` (DLL 614 KB on the first build). No `config/mounts.json` entry needed.
- Index at s&box startup (first build, sbox.log): `The Paradox Project: 5 files, 5772 meshes, 2624 textures indexed in 946 ms`.
- level0 plays in Sandbox as a map with the echo loop (retro `retros/2026-12-03-paradoxproject-playable-level.md`). Echo weapons, spawns and world reset (PR #10) await a playtest.

## Build contents (UnityProbe on Dylan's PC, 2026-12-03)

- Only build scene: level0 = `Assets/Paradox/Scenes/FacilityDraft3.unity`. 15,848 active renderers (314 static-batched), 277 active lights (96 baked-only), a `PlayerSpawn` marker.
- Meshes: 5,772 in all; 2,952 are drawn only by SkinnedMeshRenderers. 2,889 are Sidekick parts (`SK_<FACTION>_...`) with quad main submeshes. Name prefixes: SM_Prop 1,470, SM_Bld 418, SM_Env 330, SM_Veh 202, SM_Wep 93, SM_Chr 51, SK_* ~2,900. Synty material details: `../engines/unity.md`.
- Materials: 823; only 3 use non-default tiling (Generic_Water, x100), so tiling was not the cause of rough-looking textures.
- Echo system source in the Unity project: `Assets/Paradox/Runtime/{Timeline,Echo,Performance}`; cycle length 300 s.

## Mount approach
- Vendor AssetsTools.NET (MIT) source; open the serialized files read-only from the Steam install. Built-in types (Texture2D, Mesh, Material, AudioClip, AnimationClip, GameObject, Transform, MeshRenderer, SkinnedMeshRenderer) via `classdata.tpk` (AssetRipper/Tpk nightly; see `../engines/unity.md`).
- Texture2D: pixel data in `.resS` (StreamingInfo offset/size); BC1/BC3/BC7 → `Texture.Create` directly.
- Mesh: unpack vertex channels/streams + index buffer; Unity is Y-up, left-handed, metres → s&box Z-up, inches (×39.37).
- Materials: map `_MainTex`/`_BaseMap`, `_BumpMap`, `_Metallic`/`_Glossiness` onto stock shader. AllIn1 shader effects approximated.
- AudioClip: `.resource` holds FSB5 (usually Vorbis) → decode to PCM.
- Scenes: `level0` hierarchy → s&box map via `SceneLoader` (`engines/Unity/UnityLevelLoader.cs`); collision from Unity colliders, LOD0 only.
- Animations: Generic clips decodable; Humanoid (muscle space) is hard.

Last verified: 2026-12-03 (Dylan's install, sbox.log, UnityProbe, retros of 2026-12-03)
