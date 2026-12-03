---
name: engine-unreal
description: Engine sub-skill for mounting Unreal Engine 4/5 games in s&box. Used by mount-new-game when the install has Content\Paks with .pak/.utoc/.ucas.
---

# Unreal Engine 4/5 (stub, not yet tried)

## Fingerprint
`<Game>\Content\Paks\*.pak` (+ `.utoc`/`.ucas` IoStore on UE4.26+/UE5), `Engine\` folder, `<Game>-Win64-Shipping.exe`.

## Library
**CUE4Parse** (C#, Apache-2.0): pak + IoStore readers, UAsset parsing, textures, static/skeletal meshes, animations. Needs: the game's AES key (community-published per game; ask nothing of Dylan), Oodle decompression (oo2core DLL from the game's own install), and sometimes a `.usmap` mappings file for UE5 unversioned properties.

## Asset mapping
UTexture2D → Texture; UStaticMesh → Model; USkeletalMesh + USkeleton → Model with bones; UAnimSequence → AnimationBuilder (ACL-compressed clips need ACL decoder); UMaterialInstance → stock shader; USoundWave/Wwise → SoundFile; UWorld/levels → Scene (hard).

## Pitfalls
- One DLL rule: CUE4Parse is big; vendor only needed parts, and native Oodle must be loaded from the game folder.
- Anti-cheat/encrypted games: stop and record in legal.md if access requires bypassing protection.

Fill this in properly on the first Unreal attempt (retro).
