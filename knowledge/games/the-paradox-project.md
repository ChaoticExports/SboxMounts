# The Paradox Project (Unity)

- Steam app id **5008600**. Publisher **Chaotic Exports LLC** (from `app.info`) = Dylan's own game.
- Install: `D:\SteamLibrary\steamapps\common\The Paradox Project\` (4.5 GB). Unity **6000.6.0f1**, **Mono** scripting (`TheParadoxProject_Data\Managed\Assembly-CSharp.dll`), D3D12, DirectStorage DLLs present.
- Data: `globalgamemanagers(.assets)`, `level0` (+`.resS`), `resources.assets` (+`.resS`, `.resource`), `sharedassets0.assets` (+`.resS`, `.resource`), `StreamingAssets\`. Uses AllIn13DShader (third-party asset).
- Dylan likely has the Unity source project (`D:\CursorProjectsD\ParadoxProject`, `E:\ParadoxProject`), which gives ground truth for checking the mount's output.

## Mount approach
- Vendor AssetsTools.NET (MIT) source; open the serialized files read-only from the Steam install. Built-in types (Texture2D, Mesh, Material, AudioClip, AnimationClip, GameObject, Transform, MeshRenderer, SkinnedMeshRenderer) via `classdata.tpk`.
- Texture2D: pixel data in `.resS` (StreamingInfo offset/size); BC1/BC3/BC7 → `Texture.Create` directly.
- Mesh: unpack vertex channels/streams + index buffer; Unity is Y-up, left-handed, metres → s&box Z-up, inches (×39.37).
- Materials: map `_MainTex`/`_BaseMap`, `_BumpMap`, `_Metallic`/`_Glossiness` onto stock shader. AllIn1 shader effects approximated.
- AudioClip: `.resource` holds FSB5 (usually Vorbis) → decode to PCM.
- Scenes: `level0` hierarchy → s&box `Scene`.
- Animations: Generic clips decodable; Humanoid (muscle space) is hard.

Last verified: 2026-12-03
