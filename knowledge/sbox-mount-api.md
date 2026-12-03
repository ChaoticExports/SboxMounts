# s&box mount API

Source: `Facepunch/sbox-public` (engine is open source), `engine/Sandbox.Mounting/`. The public docs at sbox.game/dev/doc/game-mounts/ render client-side and couldn't be fetched as text; this file is from the code.

## Classes

- **`Sandbox.Mounting.BaseGameMount`** (abstract) — one per game.
  - `Ident` (short lowercase id, e.g. `"hitman3"`) → resources live at `mount://<ident>/<path>`.
  - `Title`, optional `SteamAppId` (also gives store art via Steam CDN).
  - `Initialize(InitializeContext ctx)` — runs at startup in parallel. Set `IsInstalled = ctx.IsAppInstalled(appId)`.
  - `Mount(MountContext ctx)` — register every resource with `ctx.Add(ResourceType, path, loader)`, then set `IsMounted = true`. Registration only allowed during `Mount`.
  - `Shutdown()` — close file handles.
  - `MountContext` (and `InitializeContext`) is a `ref struct` (`engine/Sandbox.Mounting/MountedGame/MountContext.cs`), so `protected override Task Mount( MountContext context )` **can't be `async`** (CS4012). Register everything synchronously and return `Task.CompletedTask`. (Seen on the first Paradox build, commit 984bfbd.)
  - `Log` is a `protected Logger` on `BaseGameMount` (`BaseGameMount.cs` line 98); mount code has no global `Log`, so helper classes need a forwarder on the mount.
  - `GetByPath`, `GetAll(ResourceType)`, `RootFolder` — used by the asset browser / spawn menu.
- **`InitializeContext`**
  - `IsAppInstalled(appid)`, `IsDlcInstalled(appid)` — via Steam. **Only Steam installs are detected.** Dedicated servers instead use a `Path` from `config/mounts.json`.
  - `GetFileSystem(appid)` → a **read-only virtual filesystem rooted at the install dir** (`BaseFileSystem`). Use `OpenRead(path)` + seek for archives; `ReadAllBytes` loads the whole file into memory. `GetFullPath("")` returns null on this read-only wrapper; tw3 (`Witcher3Mount.cs` ~162-180) falls back to `FileStream.Name` from an opened stream when it needs a real path (e.g. memory-mapping).
- **`ResourceLoader` / `ResourceLoader<TMount>`** — one per asset. Override `Load()` or `LoadAsync()` to return the engine object (`Model`, `Texture`, `Material`, `SoundEvent`, `Scene`, `PrefabFile`, `Surface`, a `GameResource`...). Result is cached. Override `ResolveChild(name, out type)` for lazily derived resources (e.g. `model.vmdl/anim/walk`), so huge games don't need every path registered up front. A child is published at exactly `<parent path>/<name>` (`ResolveChildInternal`); it may be called from any thread and raced, so return a new loader each time.
  - `ResourceLoader.Flags |= ResourceFlags.DeveloperOnly` hides a resource from the Sandbox spawn menu's mounts tab (`MountContent.razor` filters it out) but keeps it loadable by path. It also hides mounted **scenes** from the map picker (`game/addons/menu/Code/Platform/MapsPage.razor` line 165, `MountMaps`), so never flag a level served through `SceneLoader` with it.
- **`SceneLoader<T>`** (`engine/Sandbox.Engine/Game/Mount/SceneLoader.cs`) — a `ResourceLoader` for a mounted scene: override `BuildScene()` and create GameObjects in code. Override `Title` for the name shown in map pickers. The Unity engine base uses it to serve each build scene as an s&box map (`engines/Unity/UnityLevelLoader.cs`).

## Loading rules

- `Model.Load(path)` asserts the main thread (`Model.Load.cs`); for a mount path it goes through `Directory.TryLoad`, which runs the loader with `SyncContext.RunBlocking` (`Directory.cs` ~442). `Material.Create`/`Material.Load` also assert the main thread: from async loaders hop with `await GameTask.MainThread()` (tw3 does the same).
- Exposed types in a mount assembly (components, `[Library]` types, console commands) are added to the menu and game type libraries (`Directory.AddTypeAssembly`), so a mount can ship gameplay code. See `sbox-gameplay-in-mounts.md`.

## Spawn menu (Sandbox gamemode)

- The mounts tab tree is built from resource paths, so `models/<category>/<name>.vmdl` gives spawn-menu folders.
- The tab bakes a preview of every listed model. On Paradox this left 1,604 models "still alive" at shutdown (sbox.log on Dylan's PC, 2026-12-03), so hide parts, LODs and collision meshes with `DeveloperOnly` to save memory.
- Sandbox's `MountSpawner` (`game/addons/sandbox/Code/Spawner/MountSpawner.cs`) adds a `BoxCollider` + `Rigidbody` when a spawned model has no physics parts.

## Read in place, not copied

Nothing in the API copies game files. Loaders read bytes from the read-only filesystem on demand and build engine objects in memory. Community mounts (Witcher 3, Halo MCC) store nothing on disk except optional caches (compiled shaders, asset-browser thumbnails under `Mounts/<ident>/thumbs/`). Extra disk use for a mount is the DLL plus caches: megabytes, not gigabytes.

## Packaging and deploy (local mounts)

Observed in Dylan's install (`D:\SteamLibrary\steamapps\common\sbox\mounts\`) and community repos:

```
<sbox>\mounts\<Name>\
    package.local.<ident>.dll     # the mount assembly (any *.dll with Ident metadata)
    Assets\shaders\*.shader_c     # optional compiled custom shaders
    Mounts\<ident>\thumbs\        # generated thumbnails
```

- **Required:** the assembly must carry `[assembly: AssemblyMetadata("Ident", "local.<ident>")]` (csproj: `<AssemblyMetadata Include="Ident" Value="local.<ident>" />`). `Directory.LoadAssemblies` skips any DLL in `mounts\<Folder>\` without it, silently. tw3 uses `local.witcher3`, blam `halo_blam_mount`.
- Build a .NET 10 class library (convention: named `package.local.<ident>`; the loader doesn't enforce the name, blam ships `blam.dll`) that references `Sandbox.Engine`, `Sandbox.System`, `Sandbox.Filesystem`, `Sandbox.Mounting` from `<sbox>\bin\managed\` with `Private=false`.
- **Only the one DLL is loaded** — no side-by-side dependency DLLs. Vendor dependencies as source.
- Close s&box and the editor before deploying (DLL is locked).
- Per-mount settings: `<sbox>\config\mounts.json` (empty `{}` on Dylan's PC today).
- Mount code has broad access (TW3 mount uses `unsafe` and loads `dxcompiler.dll`).

## Shipped mounts on Dylan's PC (2026-12-03)

Doom, GoldSrc (hl1, cstrike, svencoop, ...), IdTech3 (quake3, rtcw, wolfet), NaturalSelection2, Overgrowth, Quake, SeriousEngine3, SourceEngine (hl2, ep1/2, gmod, portal 1/2, tf2, css, csgo, l4d 1/2, bms, ...). Any of those games just need installing in Steam.

## Engine builders a loader uses (from sbox-public)

- Textures: `Texture.Create(w, h, format).WithData(bytes).WithMips(...).WithStaticUsage().Finish()` (BC/DXT compressed formats accepted, so DDS-style data needs no CPU decode). **Mip data must be smallest mip first**: the engine's own DDS loader reverses the DDS largest-first chain (`TextureLoader.DDS.cs`, `GetMipData`). Unity data is largest-first too; passing it unreversed gave grey or black/white Synty textures (retro 2026-12-03-paradoxproject-playable-level).
- Models: `Model.Builder` (`ModelBuilder`): `AddMesh(Mesh, lod)`, `AddBone(name, pos, rot, parent)`, `AddAttachment`, `AddCollisionMesh/Hull/Box`, `WithSurface`, plus an `AnimationBuilder` (`WithName`, `WithFrameRate`, `WithLooping`, per-frame bone transforms) for clips. Morphs and pose constraints are supported.
  - `AddCollisionHull`/`AddCollisionMesh` only record shapes; hulls are cooked in `Create()`, so a try/catch around `AddCollisionHull` can't catch a degenerate hull. `AddCollisionMesh` "cannot be physically simulated" (`ModelBuilder.Collision.cs`): don't give mesh-collision models mass.
- Sound: `SoundFile` / `SoundStream` (feed decoded PCM), wrapped in a `SoundEvent`.
- Scenes: return a `Scene`/`PrefabFile` built from GameObjects with `ModelRenderer`/`ModelCollider`, or use `SceneLoader<T>` (above).

## Runtime materials on complex.shader

`complex.shader` ships compiled only (`core/shaders/complex.shader_c`); `glass.shader` ships as source (`game/core/shaders/glass.shader` in sbox-public). Slot and feature names below are from the compiled shader's strings and `Sandbox.Engine.xml` on Dylan's PC (2026-12-03), and are used by `engines/Unity/UnityMaterials.cs`.

- `Material.Create(name, "shaders/complex.shader")` leaves every unset texture slot on the engine's 2x2 checker (black/white checker on everything in Paradox playtest 2). Texture slots: `g_tColor`, `g_tNormal`, `g_tAmbientOcclusion`, `g_tMetalness`, `g_tTintMask`, `g_tSelfIllumMask`, `g_tHeight`, `g_tDetail`, `g_tDetailMask`, `g_tNormalDetail`, `g_tBentNormal`, `g_tAnisoGloss`, `g_tTransmissiveColor`. There is no roughness texture (use `g_flRoughnessScaleFactor`). Bind neutral textures: AO, metalness and tint mask white, self-illum black, a flat normal. Or copy a compiled vmat (the Source1 mount falls back to `materials/dev/reflectivity_30.vmat`).
- Shader features at runtime: `Material.SetFeature( "F_TRANSLUCENT" | "F_ALPHA_TEST" | "F_DO_NOT_CAST_SHADOWS" | "F_RENDER_BACKFACES", 1 )` (tw3-sbox-mount's `MeshLoader.cs` does the same).
- Opacity = colour alpha x `g_flOpacityScale`. Alpha test threshold: `g_flAlphaTestReference`. Tiling: `g_vTexCoordScale`, `g_vTexCoordOffset`.

## Custom shaders in a mount

Which sbox-public commit matches Dylan's install (26.12.01, from its `Sandbox.Engine.xml`) is **not established**. PR #12 and this file verify engine facts against sbox-public main @ dbff264 (2026-12-03), and the Librarian runs have treated that checkout as matching the install, but no commit is known to correspond to 26.12.01. The shader tooling conflicts with that assumption: the install's `ShaderCompiler.exe -f <files>` worked (PR #15), while dbff264's has no `-f` (see "Version gap" below). Inference, not established: the install is an older build than dbff264. Until this is settled, treat dbff264-only facts as unconfirmed on the install unless a playtest or a run on Dylan's PC backs them. To settle it, compare the install's build id or `ShaderCompiler.exe` usage text with sbox-public history. The recipe here is the one that works on the install; it is in `tools/compile-shaders.ps1` and was used for PR #15.

- Shipped mounts ship compiled shaders as `mounts\<Name>\Assets\shaders\*.shader_c` and create materials with `Material.Create( name, "shaders/<file>.shader" )` (Doom's `package.local.doom.dll` contains the string `shaders/doom.shader`; GoldSrc likewise; strings read on Dylan's PC 2026-12-03). The engine adds `mounts/<Folder>/Assets` as an asset path at startup (`Directory.LoadAssemblies`, `EngineFileSystem.AddAssetPath`).
- **Compiling (installed version):** `bin\managed\ShaderCompiler.exe -f <files>` only compiles files under the s&box root it runs from; the install's copy run on a file elsewhere prints "Finished in 0 seconds" and compiles nothing. Build a stand-in root: junctions `bin` and `core` to the install, an empty `addons\<name>\Assets` for every addon (or it throws DirectoryNotFoundException), sources under `mounts\<Mount>\Assets\shaders`. Set `FACEPUNCH_ENGINE` to the stand-in root and run the compiler through the junction (`<root>\bin\managed\ShaderCompiler.exe`). Remove the junctions with `rmdir`, never a recursive delete (it would follow them into the install). All of this is in `tools/compile-shaders.ps1` (commits 583f7c0, 50cbc25, 3e31e3c; run on Dylan's PC 2026-12-03).
- Texture variables need a texture-processing annotation (`CreateInputTexture2D` + `Channel(...)`/`OutputFormat(...)`) or a `Source()`/`Attribute()`, or the compile fails with "Missing output texture format" (compile on Dylan's PC, retro `retros/2026-12-03-paradoxproject-shaders.md`). Runtime `Material.Set( "g_tX", texture )` still binds them.
- Lit shader shape that compiles on the install: `engines/Unity/Shaders/unity_lit.shader` (`Material::Init( i )`, then `ShadingModelStandard::Shade( i, m )`). `F_ALPHA_TEST`/`F_TRANSLUCENT` aren't in `common/features.hlsl`: declare them and their `StaticCombo`s before `#include "common/pixel.hlsl"` (the pixel states read `S_TRANSLUCENT`). `Shade` already calls `AdjustAlphaToCoverage` (`sbox/shading_model.slangh` at dbff264).
- **Detecting a missing compiled shader:** `Shader.Load( path )` and `Material.FromShader( path )` return non-null for a missing path (`Shader.Static.cs` `Find` makes a `Shader` for any path; null only on a dedicated server). `FileSystem.Mounted.FileExists` did NOT see a mount's own Assets folder (playtest 2026-12-03: all four shaders reported missing while deployed). Check the mount's own folder instead: `BaseGameMount.ProjectFileSystem` (`internal`, a `LocalFileSystem` rooted at `mounts/<Folder>`, read by reflection) or `<s&box>/mounts/<Name>/Assets/<path>_c` on disk (`UnityGameMount.MountFileExists`). Confirmed in game: log line "using shaders/unity_lit.shader (mount folder True, mounted fs False)" (after commit 4fd9b2f).
- **Version gap (sbox-public main @ dbff264, not yet tried on an install):** `ShaderCompiler` there has no `-f`; its usage is `-slang [-rebuild] [-only names] [-assets <folder>]`, and `-slang -assets <folder>` compiles a mount's or addon's own `.shader` files beside themselves (`engine/Tools/ShaderCompiler/Program.cs`), which would make the stand-in root unnecessary. Engine and Sandbox shaders there are Slang (`import sbox.surface.v1` in `core/shaders/foliage.shader` and `addons/sandbox/Assets/shaders/vertex_tint.shader`; `import sbox.post.v1` in `comicprint.shader`). The old include names (`common/pixel.hlsl`, `common/classes/Depth.hlsl`, ...) are kept as one-line forwarders to `sbox/*.slangh` under `core/shaders/legacy/`, and `water.shader` still uses `Material::Init`. Guess: our legacy-style `.shader` files keep compiling after an s&box update, but `compile-shaders.ps1` will need the new command line. Re-check after the next s&box update.

## Post-processing from a mount

Verified in game 2026-12-03 (Paradox cel pass, PRs #15 and #18; `mounts/ParadoxProject/ParadoxCellShade.cs`, `Shaders/paradox_cellshade.shader`).

- A full-screen effect is a `BasePostProcess<T>` component whose `Render()` sets `Attributes` and calls `Blit( BlitMode.WithBackbuffer( material, Stage.AfterOpaque, order, false ), name )` (`engine/Sandbox.Engine/Scene/Components/PostProcessing/BasePostProcess.cs`). `WithBackbuffer` grabs the scene into `ColorBuffer`; in a legacy `.shader` read it as `Texture2D SceneColor < Attribute( "ColorBuffer" ); SrgbRead( true ); >;` (the Slang equivalent is `[Attribute( "ColorBuffer" ), Srgb] Texture2D` in `addons/sandbox/Assets/postprocess/comicprint/comicprint.shader` at dbff264). `Stage.AfterOpaque` (2000) runs before `AfterTransparent` (4000) and `Tonemapping` (6500), so it sees the linear HDR image without transparents.
- Depth and normals in a post shader: `#include "common/classes/Depth.hlsl"` / `"common/classes/Normals.hlsl"`. `Depth::GetLinear( pixel )` is view depth in world units (inches), `Depth::GetWorldPosition( pixel )`, `Normals::Sample( int2 pixel )` the world normal, rebuilt from depth when there is no normals G-buffer (`Normals::SampleFromDepth`). All take pixel coordinates, not UVs. Sky: linear depth near `g_flFarPlane`. (At dbff264 these live in `core/shaders/sbox/classes/depth.slangh` and `normals.slangh`.)
- The effect must be on the camera's GameObject or inside a `PostProcessVolume`: `PostProcessSystem` only collects effects from those (`BuildScratch.AddEffects`). One sitting loose in a level never rendered (playtest 17:52). Add it to `Scene.Camera.GameObject` at runtime from a level component, and remove what you added in that component's `OnDestroy` so it doesn't outlive the level (`ParadoxCellShadeAttach`).
- That level component needs `Sandbox.Internal.IUpdateSubscriber` for `OnUpdate` to run (see `sbox-gameplay-in-mounts.md`, "Update markers"): without it `OnStart` ran and `OnUpdate` silently never did (playtests 18:10, 18:19; fixed in PR #18, cfeb7fe).
- Gate the effect on the compiled shader file (above): a missing shader still gives a material, and the blit would cover the screen with it.

Last verified: 2026-12-03 (sbox-public main @ dbff264 (2026-12-03), Dylan's sbox install (26.12.01; matching sbox-public commit not established, see "Custom shaders in a mount"), Paradox playtests, PRs #15 and #18)
