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

Last verified: 2026-12-03 (sbox-public main @ dbff264 (2026-12-03), Dylan's sbox install, Paradox playtests)
