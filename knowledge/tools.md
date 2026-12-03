# Tools and libraries

License matters because a mount is one DLL with vendored source. Permissive (MIT/Apache/BSD) can be vendored. "All rights reserved" or GPL: use as a reference/offline tool only, don't copy code in.

| Tool | For | Language | License | Notes |
|---|---|---|---|---|
| Facepunch/sbox-public | s&box engine source | C# | MIT | Mount API in `engine/Sandbox.Mounting/` |
| nesrak1/AssetsTools.NET | Unity serialized files, bundles | C# | MIT | Reads `.assets`/`.resS`; built-in types via `classdata.tpk`. Best fit for a Unity mount. |
| AssetRipper | Unity full export | C# | GPL-3.0 | Reference / offline inspection only |
| AssetStudio (forks) | Unity viewing/export | C# | MIT | Handy GUI for poking at a build |
| dafitius/rpkg-rs | Glacier 2 RPKG read, partitions, patches, XTEA package defs | Rust | Apache-2.0 | Clean reference for a C# RPKG reader: entry XOR `dc 45 a6 9c d3 72 4c ab` + LZ4 |
| glacier-modding/RPKG-Tool | Glacier 2 GUI: extract, PRIM→glTF, TEXT→TGA | C++/C# | All rights reserved | Use as offline tool only |
| glacier-modding/io_scene_glacier | Blender: PRIM, weighted/linked PRIM, BORG import; ALOC/PRIM export | Python | All rights reserved | Has an unfinished MJBA reader + MRTR format in source (docs say unsupported) |
| pawREP/GlacierFormats | Glacier 2 format library | C++/Python | MIT | Format reference for PRIM/TEXT/MATI |
| pawREP/Glacier-Prim-IO | PRIM import/export | — | check | Reference |
| glaciermodding.org | Glacier 2 format docs + hash lists | docs | — | Resource-type table at /docs/glacier2/fileformats/ |
| FModel / CUE4Parse | Unreal 4/5 paks, IoStore | C# | Apache-2.0 | For any future Unreal game |
| vgmstream | Wwise/FMOD audio decode | C | ISC-ish | Reference for `.wem`/FSB5 decoding |
| K4os.Compression.LZ4 | LZ4 | C# | MIT | Vendor source into a mount |

Last verified: 2026-12-03
