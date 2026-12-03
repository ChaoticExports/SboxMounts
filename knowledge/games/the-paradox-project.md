# The Paradox Project (Unity)

- Steam app id **5008600**. Publisher **Chaotic Exports LLC** (from `app.info`) = Dylan's own game.
- Install: `D:\SteamLibrary\steamapps\common\The Paradox Project\` (4.5 GB). Unity **6000.6.0f1**, **Mono** scripting (`TheParadoxProject_Data\Managed\Assembly-CSharp.dll`), D3D12, DirectStorage DLLs present.
- Data: `globalgamemanagers(.assets)`, `level0` (+`.resS`), `resources.assets` (+`.resS`, `.resource`), `sharedassets0.assets` (+`.resS`, `.resource`), `StreamingAssets\`. Uses AllIn13DShader (third-party asset).
- Dylan likely has the Unity source project (`D:\CursorProjectsD\ParadoxProject`, `E:\ParadoxProject`), which gives ground truth for checking the mount's output.

## Status (2026-12-03)

- Mount at `mounts/ParadoxProject/` on the shared Unity base (`engines/Unity/`). Builds and deploys to `D:\SteamLibrary\steamapps\common\sbox\mounts\ParadoxProject\` (DLL 614 KB on the first build). No `config/mounts.json` entry needed.
- Index at s&box startup (first build, sbox.log): `The Paradox Project: 5 files, 5772 meshes, 2624 textures indexed in 946 ms`.
- level0 plays in Sandbox as a map with the echo loop (retro `retros/2026-12-03-paradoxproject-playable-level.md`). Echo v3-v6 merged 2026-12-03 (PRs #13, #14, #16, #17), each one fixing what Dylan's playtest of the one before found; no playtest of v6 is recorded in the repo yet.
- Materials use the Unity base's own shaders (lit, unlit, triplanar, foliage) and the cel look is ported as a screen pass (PRs #15, #18; retro `retros/2026-12-03-paradoxproject-shaders.md`).

## Build contents (UnityProbe on Dylan's PC, 2026-12-03)

- Only build scene: level0 = `Assets/Paradox/Scenes/FacilityDraft3.unity`. 15,848 active renderers (314 static-batched), 277 active lights (96 baked-only), a `PlayerSpawn` marker.
- Meshes: 5,772 in all; 2,952 are drawn only by SkinnedMeshRenderers. 2,889 are Sidekick parts (`SK_<FACTION>_...`) with quad main submeshes. Name prefixes: SM_Prop 1,470, SM_Bld 418, SM_Env 330, SM_Veh 202, SM_Wep 93, SM_Chr 51, SK_* ~2,900. Synty material details: `../engines/unity.md`.
- Materials: 823; only 3 use non-default tiling (Generic_Water, x100), so tiling was not the cause of rough-looking textures.
- Echo system source in the Unity project: `Assets/Paradox/Runtime/{Timeline,Echo,Performance}`; cycle length 300 s.

## Cel look

- In the game the cel look is not a material shader. It is a URP Full Screen Pass renderer feature, "Cell Shade Trial" on `Settings/PC_Renderer.asset`, shader `Assets/Paradox/Art/CellShading/CellShadeTrial.shader`, material `CellShadeTrial_B` (read in Dylan's Unity project, 2026-12-03). It bands luminance in log2 steps, inks depth and normal edges, and adds a rim, before transparents.
- Ported as `mounts/ParadoxProject/Shaders/paradox_cellshade.shader`, drawn by `ParadoxCellShade` (a `BasePostProcess`, see `../sbox-mount-api.md` "Post-processing from a mount").
- Dylan found B's values weaker in s&box than in the game, with thin outlines (in-game feedback 2026-12-03). So the runtime defaults in `ParadoxCellShade.cs` (main @ 1aae562) push bands and ink strength, and the rim, towards variant `CellShadeTrial_C`. For example, BandStrength and EdgeStrength are 1 (B: 0.6) and EdgeInk is 0.08 (B: 0.15). The `Default()`s in the `.shader` are still B's.
- Ink width is fractional since PR #20. Before that, EdgePixels snapped to whole pixels: Dylan saw no difference between 1, 1.1 and 1.2. The shader now blends the edges at the two whole-pixel widths around the value and fades the one-pixel edge below 1. The width scales with viewport height / 1080. EdgePixels defaults to 1, Dylan's pick after trying fractional widths in game: 1 reads best, 2 and up look blurry (PR #22).
- Live tuning: `paradox_cellshade_set <name> <value>` (values are clamped) and `paradox_cellshade_set reset`. `paradox_cellshade 0` turns the pass off. Final values await Dylan's tuning.

## Mount approach
- Vendor AssetsTools.NET (MIT) source; open the serialized files read-only from the Steam install. Built-in types (Texture2D, Mesh, Material, AudioClip, AnimationClip, GameObject, Transform, MeshRenderer, SkinnedMeshRenderer) via `classdata.tpk` (AssetRipper/Tpk nightly; see `../engines/unity.md`).
- Texture2D: pixel data in `.resS` (StreamingInfo offset/size); BC1/BC3/BC7 → `Texture.Create` directly.
- Mesh: unpack vertex channels/streams + index buffer; Unity is Y-up, left-handed, metres → s&box Z-up, inches (×39.37).
- Materials: our own shaders per Unity shader family (`../engines/unity.md`), complex.shader as fallback when a compiled shader isn't deployed. AllIn13D effects (e.g. the interactable outline) not ported yet.
- AudioClip: `.resource` holds FSB5 (usually Vorbis) → decode to PCM.
- Scenes: `level0` hierarchy → s&box map via `SceneLoader` (`engines/Unity/UnityLevelLoader.cs`); collision from Unity colliders, LOD0 only.
- Animations: Generic clips decodable; Humanoid (muscle space) is hard.

Last verified: 2026-12-03 (Dylan's install, sbox.log, UnityProbe, retros of 2026-12-03, PRs #13-#22; ParadoxCellShade.cs and paradox_cellshade.shader at main @ 1aae562)
