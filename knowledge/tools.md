# Tools and libraries

License matters because a mount is one DLL with vendored source. Permissive (MIT/Apache/BSD) can be vendored. "All rights reserved" or GPL: use as a reference/offline tool only, don't copy code in.

| Tool | For | Language | License | Notes |
|---|---|---|---|---|
| Facepunch/sbox-public | s&box engine source | C# | MIT | Mount API in `engine/Sandbox.Mounting/` |
| nesrak1/AssetsTools.NET | Unity serialized files, bundles | C# | MIT | Reads `.assets`/`.resS`; built-in types via `classdata.tpk`. Best fit for a Unity mount. |
| AssetRipper/Tpk | Unity type-tree database (`classdata.tpk`) | C# | MIT | Nightly `lz4.tpk` from the `type_tree_tpk` workflow (nightly.link/AssetRipper/Tpk/workflows/type_tree_tpk/master/lz4_file.zip; cloud can't download it, Dylan's PC can). The 2026-11-29 build covers 6000.6.0a2..b5 and 6000.7.0a1..a3 and works for 6000.6.0f1 by closest-version match. Details: `vendor/Tpk/README.md`. |
| nesrak1/UABEA | Unity asset bundle editor (GUI) | C# | MIT | Its bundled `classdata.tpk` (v8, 2024-11-03) is too old for Unity 6000.6: use AssetRipper/Tpk. |
| Perfare/Il2CppDumper | Type info from IL2CPP Unity builds | C# | MIT | Needed for IL2CPP games (Rust, possibly others); not used yet |
| UnityProbe (ours) | Unity build inspection: modes mesh/level/go/lods/colliders/mats/tiling | C# | ours | Branch `tools/unity-probe` (not on main). Runs on Dylan's PC. |
| AssetRipper | Unity full export | C# | GPL-3.0 | Reference / offline inspection only |
| AssetStudio (forks) | Unity viewing/export | C# | MIT | Handy GUI for poking at a build |
| dafitius/rpkg-rs | Glacier 2 RPKG read, partitions, patches, XTEA package defs | Rust | Apache-2.0 | Clean reference for a C# RPKG reader: entry XOR `dc 45 a6 9c d3 72 4c ab` + LZ4 |
| glacier-modding/RPKG-Tool | Glacier 2 GUI: extract, PRIM→glTF, TEXT→TGA | C++/C# | All rights reserved | Use as offline tool only |
| glacier-modding/io_scene_glacier | Blender: PRIM, weighted/linked PRIM, BORG import; ALOC/PRIM export | Python | All rights reserved | Has an unfinished MJBA reader + MRTR format in source (docs say unsupported) |
| pawREP/GlacierFormats | Glacier 2 format library | C++/Python | MIT | Format reference for PRIM/TEXT/MATI |
| pawREP/Glacier-Prim-IO | PRIM import/export | — | check | Reference |
| atampy25/quickentity-rs (QuickEntity) | Glacier 2 entity (TEMP/TBLU) to/from JSON | Rust | LGPL-3.0 | Reference / offline tool only (a mount is one DLL, so LGPL code can't stay a separate library) |
| atampy25/glacierkit (GlacierKit) | Glacier 2 entity editor | Rust/TS | LGPL-3.0 | Reference / offline tool only |
| glaciermodding.org | Glacier 2 format docs + hash lists | docs | — | Resource-type table at /docs/glacier2/fileformats/ |
| FModel / CUE4Parse | Unreal 4/5 paks, IoStore | C# | Apache-2.0 | For any future Unreal game |
| vgmstream | Wwise/FMOD audio decode | C | ISC-ish | Reference for `.wem`/FSB5 decoding |
| K4os.Compression.LZ4 | LZ4 | C# | MIT | Vendor source into a mount |
| s&box ShaderCompiler.exe | Compiles `.shader` to `.shader_c` | C# | MIT (source in sbox-public `engine/Tools/ShaderCompiler`) | Ships in `<sbox>\bin\managed\`. Installed version: `-f <files>`, only under its own root. sbox-public @ dbff264: `-slang -assets <folder>`. See `sbox-mount-api.md` "Custom shaders in a mount". |
| tools/compile-shaders.ps1 (ours) | Compiles mount shaders through a stand-in s&box root and copies them to a mount's `Assets\shaders` | PowerShell | ours | On main since PR #15 |

Last verified: 2026-12-03 (licenses read from each repo; Tpk from vendor/Tpk/README.md; ShaderCompiler from sbox-public @ dbff264)
