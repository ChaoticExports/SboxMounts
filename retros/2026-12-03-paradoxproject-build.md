# Retro: The Paradox Project — first build + index

Date: 2026-12-03 / Model: Claude Opus 5.5 (code), Claude on Dylan's PC (build) / Outcome: partial (builds, deploys, indexes; spawn test pending with Dylan)

## What we tried
Wrote a shared Unity engine base (`engines/Unity`) with vendored AssetsTools.NET, mesh/texture/material loaders, and a 15-line game mount. Wrote it in the cloud with no compiler; built on Dylan's PC through a Remote Control session.

## What worked
- s&box picked up the mount with no `config/mounts.json` entry. Log: `The Paradox Project: 5 files, 5772 meshes, 2624 textures indexed in 946 ms`.
- AssetsTools.NET (format v23, Unity 6000.6.0f1, stripped type trees) read every object name using a Tpk that has no exact 6000.6.0f1 entry (closest version used).
- Read-in-place design held: DLL 614 KB, no extraction.

## What broke (with error text)
1. `CS4012`: `MountContext` (a ref struct) can't be used in an `async` method → `Mount` must be non-async and return `Task.CompletedTask`; do async work elsewhere.
2. `CS0246`: `AssetsFileInstance` lives in `AssetsTools.NET.Extra`.
3. `CS0103`/`CS0122`: there is no global `Log` in mount code; `BaseGameMount.Log` is protected. Added an internal forwarder on the mount.

## Time sinks
- Cloud containers can't reach dotnet downloads or GitHub release/Actions assets; the build and the Tpk download had to happen on Dylan's PC.
- UABEA's bundled classdata.tpk (v8, 2024-11) predates Unity 6000.6. Use AssetRipper/Tpk nightly (`nightly.link/AssetRipper/Tpk/workflows/type_tree_tpk/master/lz4_file.zip`).

## Facts learned (→ knowledge requests)
- `knowledge-requests/inbox/2026-12-03-mountcontext-not-async.md`
- `knowledge-requests/inbox/2026-12-03-unity-tpk-source.md`
- `knowledge-requests/inbox/2026-12-03-paradox-index-stats.md`

## Skill changes
- engine-unity: Tpk source and version-coverage pitfall; first-build compile pitfalls.
- mount-new-game: code written in the cloud can't be compiled there; plan for a build round-trip on Dylan's PC via Remote Control.
- mount template: `Mount` must not be `async`; no global `Log`.

## Next step
Dylan spawns props in Sandbox (mounts tab → The Paradox Project). Fix loader bugs found there (axis/scale, texture orientation, tangent sign, material params), then skinned meshes.

## Review findings carried forward (PR #2)
- Not mapped yet: texture tiling/offset (`m_Scale`/`m_Offset`), alpha clip and transparency, smoothness from metallic/albedo alpha.
- DXT5nm normal maps are skipped until a BC3 decode + repack exists.
- Non-triangle submeshes (strips, quads) are skipped with a warning.
- One convex hull per model; large or concave props need better collision later. (Update, PR #3: game `*_Convex` meshes are used when present, buildings/environment get static mesh collision, flat meshes a thin box.)
- Lesson: `Material.Create`/`Material.Load` assert the main thread; hop with `await GameTask.MainThread()` (tw3 does the same).
- Lesson: Unity texture bytes + UVs pass straight through to s&box; only exporters that flip pixel rows need a V flip.

## Tuning guesses to revisit (PR #4)
- Hidden from the spawn menu with no opt-in: `HoloChunk_*`, `Combined Mesh*`, `COL_*`, and inline meshes over 2 MB (`UnityCategories.MaxListedMeshBytes`). Picked from one probe of the Paradox "other" folder; tune per game.
- Hull input is stride-subsampled to 4,096 points, which can shave extremes slightly.
