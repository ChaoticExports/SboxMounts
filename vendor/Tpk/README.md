# Unity class database (classdata.tpk)

Unity player builds strip type trees, so AssetsTools.NET needs a class database to read built-in types (Mesh, Texture2D, Material...). It's embedded into each Unity mount DLL at build time from `vendor/Tpk/classdata.tpk`.

Get it (on Dylan's PC, which has open internet) from either:
- the latest UABEA release zip (github.com/nesrak1/UABEA/releases): `classdata.tpk` at the zip root, or
- AssetRipper/Tpk (github.com/AssetRipper/Tpk): the `lz4.tpk` build output, renamed.

It must cover the game's Unity version (The Paradox Project: 6000.6.0f1). AssetsTools.NET picks the closest version it has, which is normally fine for Mesh/Texture2D/Material.

License: Tpk data is MIT (AssetRipper). Record the source + date here when committing it.

## Current file

- Source: AssetRipper/Tpk `type_tree_tpk` workflow, `lz4_file` artifact (`lz4.tpk`, renamed), run 46235940395 on master @ 5d93c1c, built 2026-11-29. Downloaded 2026-12-03 via https://nightly.link/AssetRipper/Tpk/workflows/type_tree_tpk/master/lz4_file.zip
- Built from AssetRipper/TypeTreeDumps InfoJson, which includes 6000.6.0a2..b5 and 6000.7.0a1..a3 (no 6000.6.0f1 exactly; closest match is used).
- Format: TPK* v2, LZ4. 344,820 bytes. SHA-256 1AA604E5608CD945BC55B40327C4D8958A2F8200AACBAE5E2E5B1956081AFCD2
- Not used: UABEA v8 (2024-11-03), whose classdata.tpk predates Unity 6000.6.
