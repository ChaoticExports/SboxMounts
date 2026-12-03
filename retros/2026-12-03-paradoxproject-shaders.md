# Retro: The Paradox Project: the game's own shaders and cel look

Date: 2026-12-03 / Model: Claude Opus 5.5 (code; builds, shader compiles and deploys on Dylan's PC) / Outcome: success. Unity material shaders and the cel-shading screen pass render in game (PR #15 merged). The fix so the cel pass attaches by itself and the tuning checks are in PR #18.

## What we tried
- A shader census of the build: renderer slots per shader. Synty Generic leads with about 10k slots, followed by Synty Foliage, URP Lit, Synty PolygonShader and URP Unlit.
- Wrote four s&box shaders in `engines/Unity/Shaders` to replace the complex.shader approximation: lit (URP Lit and Synty Generic), unlit, Synty triplanar and Synty foliage. Each material is mapped by its shader name.
- `tools/compile-shaders.ps1` compiles them into the mount's `Assets/shaders` at deploy.
- Dylan pointed out the world uses a cel shader. It turned out to be a URP full-screen pass, which we ported as a `BasePostProcess` (`ParadoxCellShade`) and tuned after his playtest.

## What worked
- Reading the Synty Shader Graph wiring gave exact property meanings: triplanar tiling × 0.01, fade and top-to-side remaps, and foliage leaf where vertex colour blue > 0.5.
- Decoding DXT5nm normals in the shader (x = r·a, y = g) instead of repacking textures.
- Committing through a temporary index and building from `git archive` of a merge tree. This left the shared checkout untouched while another thread used it.
- Logging every step of the cel pass. Dylan's log alone showed which step failed, three times.

## What broke (with cause)
1. Shader compile "Missing output texture format": texture variables need `CreateInputTexture2D` + `Channel/OutputFormat`.
2. `ShaderCompiler.exe -f` printed "Finished in 0 seconds" and compiled nothing. It only compiles files under the root it runs from, so the script builds a stand-in root with junctions and runs the exe through the junction.
3. PowerShell 5.1 leaves `$PSScriptRoot` empty in param defaults, so the default is resolved after `param()`.
4. Triplanar weights underflowed under `pow`. Normalise by the largest axis first.
5. The first playtest showed "isn't deployed" for all four shaders.
   - `Shader.Load` is always non-null.
   - The next check, `FileSystem.Mounted.FileExists`, doesn't see mount Assets.
   - Fixed by checking the mount folder (reflection on `ProjectFileSystem`, or the disk path).
6. The cel pass never drew (17:52). A `BasePostProcess` sitting loose in the level isn't rendered, so it has to sit on the camera.
7. It still never reached the camera (18:10, 18:19). The attacher's `OnUpdate` never ran, because it lacked `Sandbox.Internal.IUpdateSubscriber`. That same pitfall was already in the earlier retro for EchoDirector, and I didn't read that retro before writing a component.
8. Dylan's verdict: the cel pass looked weaker than in the game, with thinner outlines. Defaults moved from variant B towards C, and `paradox_cellshade_set` allows live tuning.

## Time sinks
- Two playtest rounds were lost to items 6 and 7, each a round trip through Dylan. Reading the earlier retro first would have saved one of them.
- Concurrent deploys with the echo thread meant a notice and a main merge before each deploy. The shared `%TEMP%` compile root may also have collided once (a single-file compile reported 0 seconds).

## Facts learned (→ knowledge requests)
- Updated `knowledge-requests/inbox/2026-12-03-custom-shaders-in-mounts.md`:
  - how to detect a missing shader, now verified in game;
  - a new "Post-processing from a mount" section (BlitMode, Depth/Normals helpers, camera ownership, IUpdateSubscriber);
  - where the Paradox cel look lives in the Unity project.

## Skill changes
- **engine-unity**:
  - Material row: our own shaders, the compile step, and that screen-space looks are post-processes.
  - DXT5nm pitfall: decode in the shader.
  - New pitfalls: check renderer features before porting a look; detect missing custom shaders through the mount folder.

## Next step
- Dylan tunes with `paradox_cellshade_set` and reports the values he likes, which then become the defaults.
- Then check normal-map handedness (`unity_normal_flip_y`) and emission brightness against the game.
- Not covered yet: TextMesh Pro, AllIn13D outline (the game's interactable outline), echolocation, water, sky.
