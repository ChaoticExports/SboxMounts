---
name: engine-unity
description: Engine sub-skill for mounting Unity games (Mono or IL2CPP) in s&box. Used by mount-new-game when the install has UnityPlayer.dll and a *_Data folder.
---

# Unity games

## Fingerprint
`UnityPlayer.dll`, `<Game>_Data\`, `globalgamemanagers`, `level0..N`, `sharedassetsN.assets`, `resources.assets`, `.resS`/`.resource` side files. `Managed\` = Mono (easy). `GameAssembly.dll` + `il2cpp_data\` = IL2CPP (MonoBehaviour fields need Il2CppDumper output; built-in types still fine). Unity version: printable string near the start of `globalgamemanagers`. Addressables/AssetBundles: `StreamingAssets\aa\` or `*.bundle`.

## Library
Vendor **AssetsTools.NET** (MIT) source into the mount (only the reader parts + `classdata.tpk` as an embedded resource). AssetRipper is GPL: reference only.

## Asset mapping
| Unity | s&box | Notes |
|---|---|---|
| Texture2D | `Texture.Create(...).WithData` | Data in `.resS` via `m_StreamData`. BC1/3/4/5/7 pass through; ETC/ASTC (mobile) need CPU decode; RGBA32 direct. Crunched textures need a crunch decoder. |
| Mesh | `Model.Builder` + `Mesh` | Unpack `m_VertexData` channels/streams; handle 16/32-bit indices, submeshes = material slots. Convert Y-up LH metres → Z-up inches: (x, y, z) → (z, -x, y) × 39.37, swap winding (Unity front faces are clockwise, s&box counter-clockwise). **No V flip**: texture bytes and UVs both pass through. Verify against one known prop. |
| Material | stock complex shader | `_MainTex`/`_BaseMap`, `_Color`, `_BumpMap`, `_MetallicGlossMap`, `_Metallic`, `_Glossiness`/`_Smoothness`, `_EmissionMap`. Custom shaders: approximate. |
| SkinnedMeshRenderer + bones | bones via `AddBone`, skin weights on mesh | Bind poses from `m_BindPose`. |
| AudioClip | `SoundFile`/`SoundStream` | `.resource` holds FSB5 (usually Vorbis). Decode to PCM. |
| AnimationClip | `AnimationBuilder` | Generic: sample curves per frame. Humanoid muscle clips: defer (tier C). |
| Scene (`levelN`) | `SceneLoader<T>` (`engines/Unity/UnityLevelLoader.cs`) | Built: active MeshRenderers → ModelRenderer (per-renderer child model `renderers/<file>/<id>.vmdl`), LOD0 only (LODGroup), static-batch slices of "Combined Mesh", realtime+mixed lights (skip baked-only), `*spawn*` → SpawnPoint. Collision comes from Unity's own Box/Sphere/Capsule/MeshColliders (many sit on renderer-less objects), not from renderers. Rotation q → (-z, x, -y, w). `OnLevelBuilt` lets a game mount add gameplay components. |

## Vertical slice
1. Open `sharedassets0.assets` read-only, list Texture2D and Mesh objects with names → console command `<ident>_list`.
2. Load one texture, then one mesh with its material → spawn.
3. Register every Mesh as `models/<name>.vmdl`, every Texture2D as `textures/<name>.vtex`.

## Pitfalls
- Class database: use the AssetRipper/Tpk nightly `lz4.tpk` (see `vendor/Tpk/README.md`); UABEA's bundled tpk is too old for Unity 6000.6+. Re-download when a game's Unity version is newer than the tpk covers.
- `Mount` can't be `async` (MountContext is a ref struct). Index synchronously; it took <1 s for 5.8k meshes.
- Shared helpers can't call `Log` directly (protected on the mount): use the mount's `Warning(...)` forwarder.
- `Material.Create` / `Material.Load` / mesh buffers must run on the main thread: `if ( !ThreadSafe.IsMainThread ) await GameTask.MainThread();`.
- DXT5nm normal maps (X in alpha) need repacking before `g_tNormal`.
- Mip chains are largest-first in Unity; s&box wants smallest-first (reverse them, as the engine's DDS loader does). Passing them through renders atlases as grey mush.
- Synty materials use `_Albedo_Map`/`_Normal_Map`; Sidekick uses `_ColorMap`. Sidekick parts use quad topology (2).
- Static batching: renderers point at a world-space "Combined Mesh" slice (`m_StaticBatchInfo`). Decode the combined mesh once and slice it.
- A mount assembly's exposed components and console commands enter the game's type library (`Directory.AddTypeAssembly`), so gameplay code can ship in the mount.
- Resolve PPtrs only against files the mount opened; AssetsTools' `GetDependency` probes the real disk.
- Names collide across files: prefix with the source file or path id.
- Stripped type trees in player builds are normal; `classdata.tpk` must match the Unity version family.
- Unity 6 adds new mesh/texture fields: check AssetsTools.NET version supports 6000.x.
- Unset complex.shader slots render a 2x2 black/white checker (AO, metalness, tint mask, self-illum): bind neutral textures (white/black, flat normal 128,128,255) to every slot you don't map.
- Built-in primitives (Cube, Sphere, Cylinder...) live in `Resources/unity default resources` (and `unity_builtin_extra`); levels use thousands of them. Index those files last so game assets keep their plain paths.
- LODGroups: render LOD0 only, or every LOD draws at once and z-fights.
- Colliders: build them from Unity's collider components; collider-only objects (no renderer) are common (e.g. ring segments). Skip triggers and disabled ones.
- s&box sphere/capsule colliders ignore the object's scale for positions and scale radius by x only: bake scale in (signed for offsets, abs + Unity's max-of-other-axes rule for the radius) and leave the collider object at scale 1.
- Transparency: URP/Synty `_Surface == 1` or custom queue 3000-4999 → `material.SetFeature("F_TRANSLUCENT", 1)` with `g_flOpacityScale` = tint alpha; `_AlphaClip` → `F_ALPHA_TEST` + `g_flAlphaTestReference`. Don't trust `_Mode` outside the built-in Standard shader.
- Hide giant meshes (HoloChunk, Combined Mesh, >2 MB inline) from the spawn menu: thumbnail baking them froze the game.
