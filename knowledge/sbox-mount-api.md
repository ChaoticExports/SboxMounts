# s&box mount API

Source: `Facepunch/sbox-public` (engine is open source), `engine/Sandbox.Mounting/`. The public docs at sbox.game/dev/doc/game-mounts/ render client-side and couldn't be fetched as text; this file is from the code.

## Classes

- **`Sandbox.Mounting.BaseGameMount`** (abstract) — one per game.
  - `Ident` (short lowercase id, e.g. `"hitman3"`) → resources live at `mount://<ident>/<path>`.
  - `Title`, optional `SteamAppId` (also gives store art via Steam CDN).
  - `Initialize(InitializeContext ctx)` — runs at startup in parallel. Set `IsInstalled = ctx.IsAppInstalled(appId)`.
  - `Mount(MountContext ctx)` — register every resource with `ctx.Add(ResourceType, path, loader)`, then set `IsMounted = true`. Registration only allowed during `Mount`.
  - `Shutdown()` — close file handles.
  - `GetByPath`, `GetAll(ResourceType)`, `RootFolder` — used by the asset browser / spawn menu.
- **`InitializeContext`**
  - `IsAppInstalled(appid)`, `IsDlcInstalled(appid)` — via Steam. **Only Steam installs are detected.** Dedicated servers instead use a `Path` from `config/mounts.json`.
  - `GetFileSystem(appid)` → a **read-only virtual filesystem rooted at the install dir**. Mount code never needs a real path.
- **`ResourceLoader` / `ResourceLoader<TMount>`** — one per asset. Override `Load()` or `LoadAsync()` to return the engine object (`Model`, `Texture`, `Material`, `SoundEvent`, `Scene`, `PrefabFile`, `Surface`, a `GameResource`...). Result is cached. Override `ResolveChild(name, out type)` for lazily derived resources (e.g. `model.vmdl/anim/walk`), so huge games don't need every path registered up front.

## Read in place, not copied

Nothing in the API copies game files. Loaders read bytes from the read-only filesystem on demand and build engine objects in memory. Community mounts (Witcher 3, Halo MCC) store nothing on disk except optional caches (compiled shaders, asset-browser thumbnails under `Mounts/<ident>/thumbs/`). Extra disk use for a mount is the DLL plus caches: megabytes, not gigabytes.

## Packaging and deploy (local mounts)

Observed in Dylan's install (`D:\SteamLibrary\steamapps\common\sbox\mounts\`) and community repos:

```
<sbox>\mounts\<Name>\
    package.local.<ident>.dll     # the mount assembly
    Assets\shaders\*.shader_c     # optional compiled custom shaders
    Mounts\<ident>\thumbs\        # generated thumbnails
```

- Build a .NET 10 class library named `package.local.<ident>` that references `Sandbox.Engine`, `Sandbox.System`, `Sandbox.Filesystem`, `Sandbox.Mounting` from `<sbox>\bin\managed\` with `Private=false`.
- **Only the one DLL is loaded** — no side-by-side dependency DLLs. Vendor dependencies as source.
- Close s&box and the editor before deploying (DLL is locked).
- Per-mount settings: `<sbox>\config\mounts.json` (empty `{}` on Dylan's PC today).
- Mount code has broad access (TW3 mount uses `unsafe` and loads `dxcompiler.dll`).

## Shipped mounts on Dylan's PC (2026-12-03)

Doom, GoldSrc (hl1, cstrike, svencoop, ...), IdTech3 (quake3, rtcw, wolfet), NaturalSelection2, Overgrowth, Quake, SeriousEngine3, SourceEngine (hl2, ep1/2, gmod, portal 1/2, tf2, css, csgo, l4d 1/2, bms, ...). Any of those games just need installing in Steam.

Last verified: 2026-12-03 (sbox-public main, Dylan's sbox install)

## Engine builders a loader uses (from sbox-public)

- Textures: `Texture.Create(w, h, format).WithData(bytes).WithMips(...).Finish()` (BC/DXT compressed formats accepted, so DDS-style data needs no CPU decode).
- Models: `Model.Builder` (`ModelBuilder`): `AddMesh(Mesh, lod)`, `AddBone(name, pos, rot, parent)`, `AddAttachment`, `AddCollisionMesh/Hull/Box`, `WithSurface`, plus an `AnimationBuilder` (`WithName`, `WithFrameRate`, `WithLooping`, per-frame bone transforms) for clips. Morphs and pose constraints are supported.
- Sound: `SoundFile` / `SoundStream` (feed decoded PCM), wrapped in a `SoundEvent`.
- Scenes: return a `Scene`/`PrefabFile` built from GameObjects with `ModelRenderer`/`ModelCollider`.
