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
| Material | own shaders in `engines/Unity/Shaders` (lit, unlit, Synty triplanar, Synty foliage), complex.shader fallback | Pick by the material's shader name (`UnityMaterials.cs`). `_MainTex`/`_BaseMap`, `_Color`, `_BumpMap`, `_MetallicGlossMap`, `_Metallic`, `_Glossiness`/`_Smoothness`, `_EmissionMap`. Compiled by `tools/compile-shaders.ps1` into `mounts/<Name>/Assets/shaders` on deploy. A game's screen-space look (URP renderer features in `Settings/*_Renderer.asset`) is a `BasePostProcess` on the camera, not a material shader. |
| SkinnedMeshRenderer + bones | bones via `AddBone`, skin weights on mesh | Bind poses from `m_BindPose`. |
| AudioClip | `SoundFile`/`SoundStream` | `.resource` holds FSB5 (usually Vorbis). Decode to PCM. |
| AnimationClip | `AnimationBuilder` | Generic: sample curves per frame. Humanoid muscle clips: defer (tier C). |
| Scene (`levelN`) | `SceneLoader<T>` (`engines/Unity/UnityLevelLoader.cs`) | Built: active MeshRenderers → ModelRenderer (per-renderer child model `renderers/<file>/<id>.vmdl`), LOD0 only (LODGroup), static-batch slices of "Combined Mesh", realtime+mixed lights (skip baked-only), `*spawn*` → SpawnPoint. Collision comes from Unity's own Box/Sphere/Capsule/MeshColliders (many sit on renderer-less objects), not from renderers. Rotation q → (-z, x, -y, w). Built-in primitives come from `unity default resources`. `OnLevelBuilt` lets a game mount add gameplay components. |

## Vertical slice
1. Open `sharedassets0.assets` read-only, list Texture2D and Mesh objects with names → console command `<ident>_list`.
2. Load one texture, then one mesh with its material → spawn.
3. Register every Mesh as `models/<name>.vmdl`, every Texture2D as `textures/<name>.vtex`.

## Pitfalls
- Class database: use the AssetRipper/Tpk nightly `lz4.tpk` (see `vendor/Tpk/README.md`); UABEA's bundled tpk is too old for Unity 6000.6+. Re-download when a game's Unity version is newer than the tpk covers.
- `Mount` can't be `async` (MountContext is a ref struct). Index synchronously; it took <1 s for 5.8k meshes.
- Shared helpers can't call `Log` directly (protected on the mount): use the mount's `Warning(...)` forwarder.
- A screen pass (`BasePostProcess`) only renders on the camera's GameObject: add it from a level component that implements `Sandbox.Internal.IUpdateSubscriber` (see `mount-new-game/SKILL.md`, Gameplay in a mount). Both were missed on the Paradox cel pass.
- `Material.Create` / `Material.Load` / mesh buffers must run on the main thread: `if ( !ThreadSafe.IsMainThread ) await GameTask.MainThread();`.
- DXT5nm normal maps (X in alpha): decode in our own shaders (x = r * a, y = g); complex.shader can't, so the fallback skips them.
- Mip chains are largest-first in Unity; s&box wants smallest-first (reverse them, as the engine's DDS loader does). Passing them through renders atlases as grey mush.
- Synty materials use `_Albedo_Map`/`_Normal_Map`; Sidekick uses `_ColorMap`. Sidekick parts use quad topology (2).
- Static batching: renderers point at a world-space "Combined Mesh" slice (`m_StaticBatchInfo`). Decode the combined mesh once and slice it.
- A mount assembly's exposed components and console commands enter the game's type library (`Directory.AddTypeAssembly`), so gameplay code can ship in the mount.
- Resolve PPtrs only against files the mount opened; AssetsTools' `GetDependency` probes the real disk.
- Names collide across files: prefix with the source file or path id.
- Stripped type trees in player builds are normal; `classdata.tpk` must match the Unity version family.
- Unity 6 adds new mesh/texture fields: check AssetsTools.NET version supports 6000.x.
Level and material pitfalls below; details in `knowledge/engines/unity.md`.
- Bind a neutral texture to every complex.shader slot you don't map, or it renders a black/white checker.
- Index `Resources/unity default resources` (+ `unity_builtin_extra`) last: levels use its built-in primitives.
- Render LOD0 only.
- Build collision from Unity's collider components; collider-only objects are common.
- Bake object scale into sphere/capsule colliders (s&box doesn't scale their positions, and scales the radius by x only).
- Map URP/Synty transparency and alpha clip to `SetFeature("F_TRANSLUCENT" / "F_ALPHA_TEST")`.
- Before porting a game's look, check its render pipeline asset's renderer features (`m_RendererFeatures` in `Settings/*_Renderer.asset`): a cel/outline look there is a full-screen pass, and material shaders alone won't reproduce it.
- Custom shaders: a missing `.shader_c` still gives a non-null `Shader`/`Material`, and `FileSystem.Mounted` doesn't see mount Assets: check the mount folder (`MountFileExists`) before using one.
- Hide giant meshes (e.g. baked chunks, Combined Mesh, >2 MB inline) from the spawn menu; thumbnailing them freezes the game.
