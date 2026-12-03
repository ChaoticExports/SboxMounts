---
name: engine-glacier2
description: Engine sub-skill for mounting IO Interactive Glacier 2 games (HITMAN 2016/2/3/World of Assassination) in s&box. Used by mount-new-game when the install has Runtime\*.rpkg.
---

# Glacier 2 (HITMAN WoA)

Facts: `knowledge/games/hitman-woa.md`. Never extract the whole game (83 GB of rpkg).

## Fingerprint
`Runtime\chunkN.rpkg`, `chunkNpatchM.rpkg`, `Runtime\packagedefinition.txt` (XTEA encrypted), `Retail\HITMAN3.exe`.

## Libraries / references
- **rpkg-rs** (Rust, Apache-2.0): port the RPKG v2 reader, partition manager and package-definition parser to C#. Entry read = optional XOR with `dc 45 a6 9c d3 72 4c ab`, then LZ4 block decompress (vendor K4os.Compression.LZ4 source, MIT).
- Hash list (resource id → path) from glacier-modding: download at runtime? No: ship a script that fetches it to the local cache on Dylan's PC; don't commit it if large.
- PRIM / BORG layouts: GlacierFormats (MIT) and io_scene_glacier (all rights reserved: read for understanding, write our own code).
- RPKG-Tool: offline debugging only (extract one resource to compare).

## Asset mapping
| Glacier | s&box | Notes |
|---|---|---|
| TEXT (+TEXD mips) | `Texture` | BC formats pass through. TEXD holds higher mips; use it when present. |
| PRIM (static) | `Model` | Quantized positions/UVs with scale+bias per mesh; multiple LODs; Z-up already (check handedness), metres → inches. |
| weighted/linked PRIM + BORG | `Model` with bones | BORG = bone names, parents, bind pose. Ragdoll: capsule per major bone. |
| MATI/MATT | stock shader | Map diffuse/normal/specular texture references (via resource references list). |
| WWEM/WWES | `SoundFile` | Wwise .wem (Vorbis): decode like TW3 mount / vgmstream. |
| TEMP/TBLU | `Scene` | Entity trees; transforms + ZRenderPrimitive refs. Large; do one location. |
| MJBA/MRTR | — | Morpheme animation; research item. |

## Vertical slice
1. Mount: read `packagedefinition.txt`, open every rpkg index (not data), build id → (package, offset, size, flags) map with patch overrides. Log count + time.
2. Console `hitman3_find <name>` via hash list.
3. Load one TEXT → texture; one small static PRIM (a prop) with its MATI → spawn in Sandbox.

## Pitfalls
- Index load must be lazy/fast: 146 files; read only headers + index tables.
- Patches delete resources: honour "unneeded" lists.
- Game updates change patches; never cache offsets across launches without checking file size/mtime.
