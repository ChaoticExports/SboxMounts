using AssetsTools.NET;
using AssetsTools.NET.Extra;

// UnityProbe: read-only diagnostics for a Unity player build, opened the way the s&box Unity mount opens it.
//
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> summary
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> mesh <name> [name...]   (exact m_Name, case-insensitive)
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> find <substring>        (list mesh names containing it; * = all)
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> level [level0]
//       Build scene list, renderer/static-batch counts, lights by type and "spawn" GameObjects of one scene file.
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> go <regex> [level0]
//       GameObjects whose name matches: active-in-hierarchy, path, components, and for renderers enabled state,
//       static batching, LODGroup slot and materials (shader, texture properties, formats). Children to depth 3
//       (PROBE_DEPTH), PROBE_MAX top-level matches (25), PROBE_UNDER=<pathId> subtree only, PROBE_LIST=1 paths only.
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> colliders [level0]
//       Collider counts per type: active+enabled, triggers, and solid ones with / without a MeshRenderer on the same GameObject.
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> mats <regex> [level0]
//       Distinct materials on renderers whose GameObject or material name matches: shader, render queue, tags,
//       surface/blend/alpha floats, base colour with alpha, main texture scale/offset. PROBE_MAX limits (15).
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> tiling
//       How many materials have a texture env with m_Scale != (1,1) or m_Offset != (0,0), with examples.
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> lods [level0]
//       LODGroup count, and how many renderers sit in LOD0 vs LOD1+ slots (active+enabled).
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> mipcheck <file> <pathId> <outDir>
//       Reverses a Texture2D's mip chain the way UnityTextures.Create does (largest-first -> smallest-first), reads every
//       mip back at smallest-first offsets and compares it to the original, then writes <outDir>/<name>.dds (standard
//       largest-first) and, for DXT1/DXT5, PNGs of mips 0 and 4 decoded from the reversed buffer. outDir must be outside the repo.
//
// Never writes anything. Game data stays where it is.

if ( args.Length < 2 )
{
	Console.WriteLine( "usage: UnityProbe <Game_Data dir> summary | mesh <name>... | find <substring>" );
	return 1;
}

var dataDir = args[0];
var mode = args[1];
var tpk = Path.Combine( AppContext.BaseDirectory, "..", "..", "..", "..", "..", "vendor", "Tpk", "classdata.tpk" );
if ( !File.Exists( tpk ) ) tpk = Path.GetFullPath( Path.Combine( Directory.GetCurrentDirectory(), "vendor", "Tpk", "classdata.tpk" ) );

var am = new AssetsManager();
am.LoadClassPackage( tpk );

// Same file set as UnityGameMount: *.assets, levelN (no extension), globalgamemanagers.
var names = Directory.GetFiles( dataDir, "*.assets" ).Select( Path.GetFileName )
	.Concat( Directory.GetFiles( dataDir, "level*" ).Select( Path.GetFileName ).Where( n => !n.Contains( '.' ) ) )
	.Append( "globalgamemanagers" )
	// Unity built-ins (Cube/Cylinder/Sphere/Quad/Plane, default materials), as the mount loads them: by file name.
	.Append( "Resources/unity default resources" ).Append( "Resources/unity_builtin_extra" )
	.Distinct().ToList();
var files = new List<AssetsFileInstance>();
foreach ( var n in names )
{
	var full = Path.Combine( dataDir, n );
	if ( !File.Exists( full ) ) continue;
	files.Add( am.LoadAssetsFile( File.OpenRead( full ), Path.GetFileName( n ), false ) );
}
am.LoadClassDatabaseFromPackage( files[0].file.Metadata.UnityVersion );
Console.WriteLine( $"Unity {files[0].file.Metadata.UnityVersion}; files: {string.Join( ", ", names )}" );

string MeshName( AssetsFileInstance f, AssetFileInfo i ) => AssetHelper.GetAssetNameFast( f.file, am.ClassDatabase, i );

switch ( mode )
{
	case "summary": Summary(); break;
	case "find": Find( args[2] ); break;
	case "mesh": Meshes( args.Skip( 2 ).ToArray() ); break;
	case "level": Level( args.Length > 2 ? args[2] : "level0" ); break;
	case "mipcheck": MipCheck( args[2], long.Parse( args[3] ), args[4] ); break;
	case "go": GameObjects( args.Length > 3 ? args[3] : "level0", args[2] ); break;
	case "lods": Lods( args.Length > 2 ? args[2] : "level0" ); break;
	case "colliders": Colliders( args.Length > 2 ? args[2] : "level0" ); break;
	case "mats": Mats( args[2], args.Length > 3 ? args[3] : "level0" ); break;
	case "tiling": Tiling(); break;
	default: Console.WriteLine( $"unknown mode {mode}" ); return 1;
}
return 0;

void Summary()
{
	foreach ( var f in files )
		Console.WriteLine( $"{f.name}: " + string.Join( ", ", f.file.AssetInfos.GroupBy( i => i.TypeId ).OrderByDescending( g => g.Count() ).Take( 12 ).Select( g => $"{(AssetClassID)g.Key}={g.Count()}" ) ) );

	var fromFilter = new HashSet<(string, long)>();
	var fromSkinned = new HashSet<(string, long)>();
	foreach ( var f in files )
	{
		foreach ( var i in f.file.GetAssetsOfType( AssetClassID.MeshFilter ) )
		{
			var e = am.GetExtAsset( f, am.GetBaseField( f, i )["m_Mesh"], true );
			if ( e.info != null ) fromFilter.Add( (e.file.name, e.info.PathId) );
		}
		foreach ( var i in f.file.GetAssetsOfType( AssetClassID.SkinnedMeshRenderer ) )
		{
			var e = am.GetExtAsset( f, am.GetBaseField( f, i )["m_Mesh"], true );
			if ( e.info != null ) fromSkinned.Add( (e.file.name, e.info.PathId) );
		}
	}
	var total = files.Sum( f => f.file.GetAssetsOfType( AssetClassID.Mesh ).Count );
	Console.WriteLine( $"Meshes: {total} total; used by MeshFilter: {fromFilter.Count}; by SkinnedMeshRenderer: {fromSkinned.Count}; both: {fromFilter.Intersect( fromSkinned ).Count()}; neither: {total - fromFilter.Union( fromSkinned ).Count()}" );

	var topo = new Dictionary<int, int>();
	foreach ( var f in files )
		foreach ( var i in f.file.GetAssetsOfType( AssetClassID.Mesh ) )
			foreach ( var sm in am.GetBaseField( f, i )["m_SubMeshes.Array"].Children )
				topo[sm["topology"].AsInt] = topo.GetValueOrDefault( sm["topology"].AsInt ) + 1;
	Console.WriteLine( "Submesh topology counts: " + string.Join( ", ", topo.OrderBy( p => p.Key ).Select( p => $"{p.Key}={p.Value}" ) ) );

	var fmts = new Dictionary<int, int>();
	foreach ( var f in files )
		foreach ( var i in f.file.GetAssetsOfType( AssetClassID.Texture2D ) )
		{
			var k = am.GetBaseField( f, i )["m_TextureFormat"].AsInt;
			fmts[k] = fmts.GetValueOrDefault( k ) + 1;
		}
	Console.WriteLine( "Texture2D formats: " + string.Join( ", ", fmts.OrderByDescending( p => p.Value ).Select( p => $"{p.Key}={p.Value}" ) ) );
}

void Find( string sub )
{
	foreach ( var f in files )
		foreach ( var i in f.file.GetAssetsOfType( AssetClassID.Mesh ) )
		{
			var n = MeshName( f, i );
			if ( sub == "*" || n.Contains( sub, StringComparison.OrdinalIgnoreCase ) ) Console.WriteLine( $"{f.name}:{i.PathId} {n}" );
		}
}

void Meshes( string[] wanted )
{
	// Index renderers once: mesh -> (renderer kind, material pptrs, owning file)
	var users = new Dictionary<(string, long), List<(string Kind, AssetsFileInstance File, List<AssetTypeValueField> Mats)>>();
	void AddUser( AssetsFileInstance f, AssetTypeValueField meshPtr, string kind, AssetTypeValueField renderer )
	{
		var e = am.GetExtAsset( f, meshPtr, true );
		if ( e.info == null ) return;
		var key = (e.file.name, e.info.PathId);
		if ( !users.TryGetValue( key, out var list ) ) users[key] = list = new();
		list.Add( (kind, f, renderer["m_Materials.Array"].Children) );
	}
	foreach ( var f in files )
	{
		var meshRenderers = new Dictionary<long, AssetTypeValueField>();
		foreach ( var i in f.file.GetAssetsOfType( AssetClassID.MeshRenderer ) )
		{
			var r = am.GetBaseField( f, i );
			meshRenderers[r["m_GameObject.m_PathID"].AsLong] = r;
		}
		foreach ( var i in f.file.GetAssetsOfType( AssetClassID.MeshFilter ) )
		{
			var mf = am.GetBaseField( f, i );
			if ( meshRenderers.TryGetValue( mf["m_GameObject.m_PathID"].AsLong, out var r ) ) AddUser( f, mf["m_Mesh"], "MeshRenderer", r );
		}
		foreach ( var i in f.file.GetAssetsOfType( AssetClassID.SkinnedMeshRenderer ) )
		{
			var r = am.GetBaseField( f, i );
			AddUser( f, r["m_Mesh"], "SkinnedMeshRenderer", r );
		}
	}

	foreach ( var f in files )
		foreach ( var i in f.file.GetAssetsOfType( AssetClassID.Mesh ) )
		{
			var name = MeshName( f, i );
			if ( !wanted.Any( w => string.Equals( w, name, StringComparison.OrdinalIgnoreCase ) ) ) continue;
			var m = am.GetBaseField( f, i );
			Console.WriteLine();
			Console.WriteLine( $"=== Mesh {name}  ({f.name}:{i.PathId})" );
			var vd = m["m_VertexData"];
			var vcount = (int)vd["m_VertexCount"].AsUInt;
			var inline = vd["m_DataSize"].AsByteArray ?? [];
			var sd = m["m_StreamData"];
			Console.WriteLine( $"  vertexCount={vcount} m_DataSize={inline.Length} m_StreamData={sd["path"].AsString}@{sd["offset"].AsULong}+{sd["size"].AsUInt}" );
			Console.WriteLine( $"  m_MeshCompression={m["m_MeshCompression"].AsInt} m_IndexFormat={m["m_IndexFormat"].AsInt} indexBytes={m["m_IndexBuffer.Array"].AsByteArray?.Length} boneNameHashes={m["m_BoneNameHashes.Array"].Children.Count} bindPoses={m["m_BindPose.Array"].Children.Count} blendShapes={m["m_Shapes"]["shapes.Array"].Children.Count} blendChannels={m["m_Shapes"]["channels.Array"].Children.Count}" );
			var channels = vd["m_Channels.Array"].Children.Select( c => (Stream: c["stream"].AsInt, Offset: c["offset"].AsInt, Format: c["format"].AsInt, Dim: c["dimension"].AsInt) ).ToList();
			for ( var c = 0; c < channels.Count; c++ )
				if ( channels[c].Dim != 0 ) Console.WriteLine( $"  channel {c,2} ({ChannelName( c )}): stream={channels[c].Stream} offset={channels[c].Offset} format={channels[c].Format} dim={channels[c].Dim}" );
			var sIdx = 0;
			foreach ( var s in m["m_SubMeshes.Array"].Children )
				Console.WriteLine( $"  submesh {sIdx++}: firstByte={s["firstByte"].AsUInt} indexCount={s["indexCount"].AsUInt} topology={s["topology"].AsInt} baseVertex={s["baseVertex"].AsUInt} firstVertex={s["firstVertex"].AsUInt} vertexCount={s["vertexCount"].AsUInt}" );

			// Decode first 3 positions and normals the same way the mount does (16-byte aligned streams).
			var bytes = inline.Length > 0 ? inline : ReadSide( sd["path"].AsString, (long)sd["offset"].AsULong, (int)sd["size"].AsUInt );
			var streamCount = channels.Where( c => c.Dim != 0 ).Select( c => c.Stream ).DefaultIfEmpty( -1 ).Max() + 1;
			var strides = new int[streamCount];
			foreach ( var c in channels.Where( c => c.Dim != 0 ) ) strides[c.Stream] += (c.Dim & 0xF) * FormatSize( c.Format );
			var starts = new int[streamCount];
			long off = 0;
			for ( var s = 0; s < streamCount; s++ ) { starts[s] = (int)off; off += (long)vcount * strides[s]; off = (off + 15) & ~15L; }
			Console.WriteLine( $"  streams: strides=[{string.Join( ",", strides )}] starts=[{string.Join( ",", starts )}] layoutEnd={off} vertexBytes={bytes.Length}" );
			foreach ( var (ch, label) in new[] { (0, "pos"), (1, "nrm") } )
			{
				var c = channels[ch];
				if ( c.Dim == 0 ) { Console.WriteLine( $"  {label}: none" ); continue; }
				for ( var v = 0; v < Math.Min( 3, vcount ); v++ )
				{
					var p = starts[c.Stream] + v * strides[c.Stream] + c.Offset;
					var comps = Enumerable.Range( 0, c.Dim & 0xF ).Select( d => Component( bytes, p + d * FormatSize( c.Format ), c.Format ).ToString( "F4" ) );
					Console.WriteLine( $"  {label}[{v}] = ({string.Join( ", ", comps )})" );
				}
			}

			var key = (f.name, i.PathId);
			if ( !users.TryGetValue( key, out var us ) ) { Console.WriteLine( "  renderer: none references this mesh" ); continue; }
			Console.WriteLine( $"  renderers: {string.Join( ", ", us.GroupBy( u => u.Kind ).Select( g => $"{g.Key} x{g.Count()}" ) )}" );
			// The mount (UnityGameMount.MaterialsFor) takes MeshRenderers first, then the first renderer whose first material has any texture.
			var ordered = us.OrderBy( u => u.Kind == "MeshRenderer" ? 0 : 1 ).ToList();
			var pick = ordered.FindIndex( u => u.Mats.Count > 0 && HasAnyTexture( u.File, u.Mats[0] ) );
			if ( pick < 0 ) pick = 0;
			for ( var r = 0; r < Math.Min( ordered.Count, 4 ); r++ )
			{
				var u = ordered[r];
				Console.WriteLine( $"  [{r}] {u.Kind} in {u.File.name}{(r == pick ? "   <- mount picks this one" : "")}" );
				foreach ( var mp in u.Mats ) DescribeMaterial( u.File, mp, "    " );
			}
		}
}

bool HasAnyTexture( AssetsFileInstance from, AssetTypeValueField matPtr )
{
	var me = am.GetExtAsset( from, matPtr );
	return me.baseField != null && me.baseField["m_SavedProperties"]["m_TexEnvs.Array"].Children.Any( t => t["second"]["m_Texture"]["m_PathID"].AsLong != 0 );
}

string ExternalName( AssetsFileInstance from, int fileId )
{
	if ( fileId == 0 ) return $"{from.name} (self)";
	var ex = from.file.Metadata.Externals;
	return fileId >= 1 && fileId <= ex.Count ? $"externals[{fileId - 1}] = '{ex[fileId - 1].PathName}'" : $"fileId {fileId} out of range ({ex.Count} externals)";
}

void DescribeMaterial( AssetsFileInstance from, AssetTypeValueField mp, string ind )
{
	var fid = mp["m_FileID"].AsInt; var pid = mp["m_PathID"].AsLong;
	var me = am.GetExtAsset( from, mp );
	if ( me.baseField == null ) { Console.WriteLine( $"{ind}material PPtr(fileId={fid}, pathId={pid}) -> {ExternalName( from, fid )} -> UNRESOLVED" ); return; }
	var mat = me.baseField;
	var sh = am.GetExtAsset( me.file, mat["m_Shader"] );
	var shaderName = sh.baseField == null ? "?" : !sh.baseField["m_ParsedForm"].IsDummy ? sh.baseField["m_ParsedForm"]["m_Name"].AsString : sh.baseField["m_Name"].AsString;
	Console.WriteLine( $"{ind}material '{mat["m_Name"].AsString}' PPtr(fileId={fid}, pathId={pid}) -> {ExternalName( from, fid )} -> {me.file.name}:{me.info.PathId}  shader='{shaderName}'" );
	foreach ( var t in mat["m_SavedProperties"]["m_TexEnvs.Array"].Children )
	{
		var tp = t["second"]["m_Texture"];
		var tfid = tp["m_FileID"].AsInt; var tpid = tp["m_PathID"].AsLong;
		var propName = t["first"].AsString;
		if ( tpid == 0 ) continue;
		var te = am.GetExtAsset( me.file, tp );
		var head = $"{ind}  {propName}: PPtr(fileId={tfid}, pathId={tpid}) -> {ExternalName( me.file, tfid )}";
		if ( te.baseField == null ) { Console.WriteLine( head + " -> UNRESOLVED" ); continue; }
		var kind = (AssetClassID)te.info.TypeId;
		if ( kind != AssetClassID.Texture2D ) { Console.WriteLine( $"{head} -> {te.file.name}:{te.info.PathId} is {kind}" ); continue; }
		var tex = te.baseField;
		int w = tex["m_Width"].AsInt, h = tex["m_Height"].AsInt, fmt = tex["m_TextureFormat"].AsInt, mips = Math.Max( 1, tex["m_MipCount"].AsInt );
		var img = tex["image data"].AsByteArray?.Length ?? 0;
		var ts = tex["m_StreamData"];
		long dataLen = img > 0 ? img : ts["size"].AsUInt;
		var where = img > 0 ? $"inline {img} B" : $"m_StreamData path='{ts["path"].AsString}' offset={ts["offset"].AsULong} size={ts["size"].AsUInt}";
		Console.WriteLine( $"{head} -> {te.file.name}:{te.info.PathId} Texture2D '{tex["m_Name"].AsString}' fmt={fmt} {w}x{h} mips={mips} colorSpace={tex["m_ColorSpace"].AsInt} {where}" );
		Console.WriteLine( $"{ind}      mount would: {MountVerdict( fmt, w, h, mips, dataLen, propName )}" );
	}
}

// Mirrors UnityTextures.Create's decisions (format table, mip-chain size) without touching s&box.
static string MountVerdict( int fmt, int w, int h, int mips, long len, string prop )
{
	var block = fmt switch { 10 or 26 => 8, 12 or 24 or 25 or 27 => 16, _ => 0 };
	var supported = fmt is 10 or 12 or 24 or 25 or 26 or 27 or 4 or 14 or 5 or 3 or 1;
	if ( !supported ) return $"THROW unsupported format {fmt}";
	if ( len == 0 || w <= 0 || h <= 0 ) return "return null (no data) -> material gets Texture.White";
	long Chain( int n ) { long t = 0; for ( var m = 0; m < n; m++ ) { long mw = Math.Max( 1, w >> m ), mh = Math.Max( 1, h >> m ); t += block > 0 ? ((mw + 3) / 4) * ((mh + 3) / 4) * block : mw * mh * (fmt == 3 ? 3 : fmt == 1 ? 1 : 4); } return t; }
	var full = Chain( mips ); var top = Chain( 1 );
	var note = fmt == 12 && prop.Contains( "Normal", StringComparison.OrdinalIgnoreCase ) ? " (normal map in DXT5 -> skipped as DXT5nm)" : "";
	return len >= full ? $"upload {mips} mips ({full} B of {len}){note}" : len >= top ? $"upload mip 0 only (chain {full} > data {len}){note}" : $"THROW data {len} < one mip {top}";
}

void MipCheck( string fileName, long pathId, string outDir )
{
	var inst = files.First( f => string.Equals( f.name, fileName, StringComparison.OrdinalIgnoreCase ) );
	var tex = am.GetBaseField( inst, pathId );
	string name = tex["m_Name"].AsString;
	int w = tex["m_Width"].AsInt, h = tex["m_Height"].AsInt, fmt = tex["m_TextureFormat"].AsInt, mips = Math.Max( 1, tex["m_MipCount"].AsInt );
	var data = tex["image data"].AsByteArray ?? [];
	var sd = tex["m_StreamData"];
	if ( data.Length == 0 ) data = ReadSide( sd["path"].AsString, (long)sd["offset"].AsULong, (int)sd["size"].AsUInt );
	int block = fmt switch { 10 or 26 => 8, 12 or 24 or 25 or 27 => 16, _ => throw new NotSupportedException( $"format {fmt}: only block formats" ) };
	int MipSize( int m ) => ((Math.Max( 1, w >> m ) + 3) / 4) * ((Math.Max( 1, h >> m ) + 3) / 4) * block;
	var total = Enumerable.Range( 0, mips ).Sum( MipSize );
	Console.WriteLine( $"{name}: fmt {fmt} {w}x{h} mips {mips}, data {data.Length} B, chain {total} B" );

	// Same algorithm as UnityTextures.ReverseMips.
	var reversed = new byte[total];
	for ( int m = 0, src = 0; m < mips; m++ ) { var size = MipSize( m ); Buffer.BlockCopy( data, src, reversed, total - (src + size), size ); src += size; }

	// Read back smallest-first: smallest mip at offset 0, mip 0 last.
	var ok = true;
	var srcOffsets = new long[mips]; for ( int m = 1; m < mips; m++ ) srcOffsets[m] = srcOffsets[m - 1] + MipSize( m - 1 );
	long off = 0;
	var smallFirstOffsets = new long[mips];
	for ( int m = mips - 1; m >= 0; m-- ) { smallFirstOffsets[m] = off; off += MipSize( m ); }
	for ( int m = 0; m < mips; m++ )
	{
		var a = data.AsSpan( (int)srcOffsets[m], MipSize( m ) );
		var b = reversed.AsSpan( (int)smallFirstOffsets[m], MipSize( m ) );
		if ( !a.SequenceEqual( b ) ) { ok = false; Console.WriteLine( $"  mip {m}: MISMATCH" ); }
	}
	Console.WriteLine( $"  round trip: {(ok ? "all " + mips + " mips identical at smallest-first offsets" : "FAILED")}; mip0 sits at offset {smallFirstOffsets[0]} (= total - {MipSize( 0 )})" );

	var full = Path.GetFullPath( outDir );
	if ( full.StartsWith( Path.GetFullPath( Directory.GetCurrentDirectory() ), StringComparison.OrdinalIgnoreCase ) ) throw new InvalidOperationException( "outDir must be outside the repo" );
	Directory.CreateDirectory( full );
	var safe = string.Concat( name.Select( c => char.IsLetterOrDigit( c ) || c is '_' or '-' ? c : '_' ) );
	var dds = Path.Combine( full, safe + ".dds" );
	File.WriteAllBytes( dds, Dds( w, h, mips, fmt, data.AsSpan( 0, total ).ToArray() ) );
	Console.WriteLine( $"  wrote {dds}" );
	if ( fmt is 10 or 12 )
		foreach ( var m in new[] { 0, Math.Min( 4, mips - 1 ) } )
		{
			int mw = Math.Max( 1, w >> m ), mh = Math.Max( 1, h >> m );
			var rgba = DecodeDxt( reversed.AsSpan( (int)smallFirstOffsets[m], MipSize( m ) ), mw, mh, fmt == 12 );
			var png = Path.Combine( full, $"{safe}_mip{m}_from_reversed.png" );
			File.WriteAllBytes( png, Png( mw, mh, rgba, flipRows: true ) );
			double sat = 0; for ( int i = 0; i < rgba.Length; i += 4 ) { var mx = Math.Max( rgba[i], Math.Max( rgba[i + 1], rgba[i + 2] ) ); var mn = Math.Min( rgba[i], Math.Min( rgba[i + 1], rgba[i + 2] ) ); sat += mx == 0 ? 0 : (mx - mn) / (double)mx; }
			Console.WriteLine( $"  wrote {png} ({mw}x{mh}, mean saturation {sat / (rgba.Length / 4):F2}; rows flipped so it views upright)" );
		}
}

static byte[] Dds( int w, int h, int mips, int unityFmt, byte[] chain )
{
	using var ms = new MemoryStream();
	using var bw = new BinaryWriter( ms );
	bool dx10 = unityFmt is 24 or 25;
	bw.Write( 0x20534444 ); bw.Write( 124 ); bw.Write( 0x1 | 0x2 | 0x4 | 0x1000 | 0x20000 | 0x80000 ); bw.Write( h ); bw.Write( w );
	bw.Write( chain.Length / mips ); bw.Write( 0 ); bw.Write( mips ); for ( int i = 0; i < 11; i++ ) bw.Write( 0 );
	bw.Write( 32 ); bw.Write( 0x4 );
	bw.Write( dx10 ? 0x30315844 : unityFmt switch { 10 => 0x31545844, 12 => 0x35545844, 26 => 0x31495441, 27 => 0x32495441, _ => 0 } );
	for ( int i = 0; i < 5; i++ ) bw.Write( 0 );
	bw.Write( 0x1000 | 0x400000 | 0x8 ); bw.Write( 0 ); bw.Write( 0 ); bw.Write( 0 ); bw.Write( 0 );
	if ( dx10 ) { bw.Write( unityFmt == 25 ? 99 /* BC7_UNORM_SRGB */ : 95 /* BC6H_UF16 */ ); bw.Write( 3 ); bw.Write( 0 ); bw.Write( 1 ); bw.Write( 0 ); }
	bw.Write( chain );
	return ms.ToArray();
}

static byte[] DecodeDxt( ReadOnlySpan<byte> src, int w, int h, bool dxt5 )
{
	var outp = new byte[w * h * 4];
	int bs = dxt5 ? 16 : 8, bw = (w + 3) / 4, bh = (h + 3) / 4;
	for ( int by = 0; by < bh; by++ )
		for ( int bx = 0; bx < bw; bx++ )
		{
			var b = src.Slice( (by * bw + bx) * bs + (dxt5 ? 8 : 0), 8 );
			int c0 = b[0] | b[1] << 8, c1 = b[2] | b[3] << 8; uint bits = (uint)(b[4] | b[5] << 8 | b[6] << 16 | b[7] << 24);
			(int r, int g, int bl) Rgb( int c ) => (((c >> 11) & 31) * 255 / 31, ((c >> 5) & 63) * 255 / 63, (c & 31) * 255 / 31);
			var p0 = Rgb( c0 ); var p1 = Rgb( c1 );
			(int r, int g, int bl)[] pal = c0 > c1 || dxt5
				? new[] { p0, p1, ((2 * p0.r + p1.r) / 3, (2 * p0.g + p1.g) / 3, (2 * p0.bl + p1.bl) / 3), ((p0.r + 2 * p1.r) / 3, (p0.g + 2 * p1.g) / 3, (p0.bl + 2 * p1.bl) / 3) }
				: new[] { p0, p1, ((p0.r + p1.r) / 2, (p0.g + p1.g) / 2, (p0.bl + p1.bl) / 2), (r: 0, g: 0, bl: 0) };
			for ( int y = 0; y < 4; y++ )
				for ( int x = 0; x < 4; x++ )
				{
					int px = bx * 4 + x, py = by * 4 + y; if ( px >= w || py >= h ) continue;
					var c = pal[(bits >> (2 * (y * 4 + x))) & 3]; var o = (py * w + px) * 4;
					outp[o] = (byte)c.r; outp[o + 1] = (byte)c.g; outp[o + 2] = (byte)c.bl; outp[o + 3] = 255;
				}
		}
	return outp;
}

static byte[] Png( int w, int h, byte[] rgba, bool flipRows )
{
	var raw = new byte[h * (w * 4 + 1)];
	for ( int y = 0; y < h; y++ ) { var sy = flipRows ? h - 1 - y : y; raw[y * (w * 4 + 1)] = 0; Buffer.BlockCopy( rgba, sy * w * 4, raw, y * (w * 4 + 1) + 1, w * 4 ); }
	using var z = new MemoryStream();
	using ( var zs = new System.IO.Compression.ZLibStream( z, System.IO.Compression.CompressionLevel.Fastest, true ) ) zs.Write( raw );
	using var ms = new MemoryStream();
	void Chunk( string type, byte[] body )
	{
		var len = BitConverter.GetBytes( body.Length ); Array.Reverse( len ); ms.Write( len );
		var t = System.Text.Encoding.ASCII.GetBytes( type ); ms.Write( t ); ms.Write( body );
		var crc = BitConverter.GetBytes( Crc( t.Concat( body ).ToArray() ) ); Array.Reverse( crc ); ms.Write( crc );
	}
	ms.Write( new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 } );
	var ihdr = new byte[13]; void Be( int v, int at ) { ihdr[at] = (byte)(v >> 24); ihdr[at + 1] = (byte)(v >> 16); ihdr[at + 2] = (byte)(v >> 8); ihdr[at + 3] = (byte)v; }
	Be( w, 0 ); Be( h, 4 ); ihdr[8] = 8; ihdr[9] = 6;
	Chunk( "IHDR", ihdr ); Chunk( "IDAT", z.ToArray() ); Chunk( "IEND", [] );
	return ms.ToArray();
}

static uint Crc( byte[] d )
{
	uint c = 0xFFFFFFFF;
	foreach ( var b in d ) { c ^= b; for ( int k = 0; k < 8; k++ ) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
	return c ^ 0xFFFFFFFF;
}

void Level( string levelName )
{
	var ggm = files.First( f => f.name == "globalgamemanagers" );
	foreach ( var i in ggm.file.GetAssetsOfType( AssetClassID.BuildSettings ) )
	{
		var b = am.GetBaseField( ggm, i );
		var scenes = b["scenes.Array"].Children.Select( c => c.AsString ).ToList();
		Console.WriteLine( $"BuildSettings scenes ({scenes.Count}):" );
		for ( var n = 0; n < scenes.Count; n++ ) Console.WriteLine( $"  level{n} = {scenes[n]}" );
	}

	var lvl = files.First( f => f.name == levelName );
	// GameObject active flags and Transform parents, for active-in-hierarchy.
	var goActive = new Dictionary<long, bool>();
	var goName = new Dictionary<long, string>();
	foreach ( var i in lvl.file.GetAssetsOfType( AssetClassID.GameObject ) )
	{
		var g = am.GetBaseField( lvl, i );
		goActive[i.PathId] = g["m_IsActive"].AsBool;
		goName[i.PathId] = g["m_Name"].AsString;
	}
	var parentOfTransform = new Dictionary<long, long>();
	var goOfTransform = new Dictionary<long, long>();
	var transformOfGo = new Dictionary<long, long>();
	foreach ( var type in new[] { AssetClassID.Transform, AssetClassID.RectTransform } )
		foreach ( var i in lvl.file.GetAssetsOfType( type ) )
		{
			var t = am.GetBaseField( lvl, i );
			parentOfTransform[i.PathId] = t["m_Father.m_PathID"].AsLong;
			var go = t["m_GameObject.m_PathID"].AsLong;
			goOfTransform[i.PathId] = go;
			transformOfGo[go] = i.PathId;
		}
	var activeCache = new Dictionary<long, bool>();
	bool ActiveInHierarchy( long go )
	{
		if ( activeCache.TryGetValue( go, out var a ) ) return a;
		var self = goActive.GetValueOrDefault( go, false );
		if ( self && transformOfGo.TryGetValue( go, out var tr ) && parentOfTransform.TryGetValue( tr, out var parent ) && parent != 0 && goOfTransform.TryGetValue( parent, out var pgo ) )
			self = ActiveInHierarchy( pgo );
		return activeCache[go] = self;
	}

	int mr = 0, mrActiveEnabled = 0, batched = 0, batchedActive = 0;
	foreach ( var i in lvl.file.GetAssetsOfType( AssetClassID.MeshRenderer ) )
	{
		mr++;
		var r = am.GetBaseField( lvl, i );
		var on = r["m_Enabled"].AsBool && ActiveInHierarchy( r["m_GameObject.m_PathID"].AsLong );
		var sb = r["m_StaticBatchInfo"]["subMeshCount"].AsUInt > 0;
		if ( on ) mrActiveEnabled++;
		if ( sb ) batched++;
		if ( sb && on ) batchedActive++;
	}
	Console.WriteLine( $"{levelName}: MeshRenderers {mr}, active+enabled {mrActiveEnabled}; static-batched (m_StaticBatchInfo.subMeshCount>0) {batched}, of which active+enabled {batchedActive}" );
	int smr = lvl.file.GetAssetsOfType( AssetClassID.SkinnedMeshRenderer ).Count;
	Console.WriteLine( $"{levelName}: SkinnedMeshRenderers {smr}" );

	var lightTypes = new Dictionary<string, (int All, int On)>();
	foreach ( var i in lvl.file.GetAssetsOfType( AssetClassID.Light ) )
	{
		var l = am.GetBaseField( lvl, i );
		var t = l["m_Type"].AsInt switch { 0 => "Spot", 1 => "Directional", 2 => "Point", 3 => "Rectangle(area)", 4 => "Disc(area)", var x => $"type{x}" };
		var bake = l["m_Lightmapping"].IsDummy ? "" : l["m_Lightmapping"].AsInt switch { 1 => "/mixed", 2 => "/baked", 4 => "/realtime", var x => $"/lm{x}" };
		var key = t + bake;
		var on = l["m_Enabled"].AsBool && ActiveInHierarchy( l["m_GameObject.m_PathID"].AsLong );
		var cur = lightTypes.GetValueOrDefault( key );
		lightTypes[key] = (cur.All + 1, cur.On + (on ? 1 : 0));
	}
	Console.WriteLine( $"{levelName}: Lights by type (total / active+enabled): " + string.Join( ", ", lightTypes.OrderByDescending( p => p.Value.All ).Select( p => $"{p.Key} {p.Value.All}/{p.Value.On}" ) ) );

	var spawns = goName.Where( p => p.Value.Contains( "spawn", StringComparison.OrdinalIgnoreCase ) ).ToList();
	var activeSpawns = spawns.Where( p => ActiveInHierarchy( p.Key ) ).ToList();
	Console.WriteLine( $"{levelName}: GameObjects named *spawn*: {spawns.Count}, active in hierarchy {activeSpawns.Count}" );
	foreach ( var g in activeSpawns.GroupBy( p => p.Value ).OrderByDescending( g => g.Count() ).Take( 40 ) )
		Console.WriteLine( $"  {g.Count(),4} x {g.Key}" );
}

SceneGraph BuildGraph( AssetsFileInstance lvl )
{
	var sg = new SceneGraph();
	foreach ( var i in lvl.file.GetAssetsOfType( AssetClassID.GameObject ) )
	{
		var g = am.GetBaseField( lvl, i );
		sg.Name[i.PathId] = g["m_Name"].AsString;
		sg.Active[i.PathId] = g["m_IsActive"].AsBool;
		sg.Components[i.PathId] = g["m_Component.Array"].Children.Select( c => c["component.m_PathID"].AsLong ).ToList();
	}
	var goOfTransform = new Dictionary<long, long>();
	var fatherOf = new Dictionary<long, long>();
	foreach ( var type in new[] { AssetClassID.Transform, AssetClassID.RectTransform } )
		foreach ( var i in lvl.file.GetAssetsOfType( type ) )
		{
			var t = am.GetBaseField( lvl, i );
			goOfTransform[i.PathId] = t["m_GameObject.m_PathID"].AsLong;
			fatherOf[i.PathId] = t["m_Father.m_PathID"].AsLong;
		}
	foreach ( var (tr, go) in goOfTransform )
	{
		var f = fatherOf[tr];
		var pgo = f != 0 && goOfTransform.TryGetValue( f, out var x ) ? x : 0;
		sg.ParentGo[go] = pgo;
		if ( pgo != 0 )
		{
			if ( !sg.ChildGos.TryGetValue( pgo, out var l ) ) sg.ChildGos[pgo] = l = new();
			l.Add( go );
		}
	}
	return sg;
}

// renderer pathId -> (LODGroup GameObject, LOD index)
Dictionary<long, (long Group, int Lod)> LodSlots( AssetsFileInstance lvl )
{
	var slots = new Dictionary<long, (long, int)>();
	foreach ( var i in lvl.file.GetAssetsOfType( AssetClassID.LODGroup ) )
	{
		var g = am.GetBaseField( lvl, i );
		var lods = g["m_LODs.Array"].Children;
		for ( var n = 0; n < lods.Count; n++ )
			foreach ( var r in lods[n]["renderers.Array"].Children )
			{
				var pid = r["renderer.m_PathID"].AsLong;
				if ( pid != 0 && !slots.ContainsKey( pid ) ) slots[pid] = (g["m_GameObject.m_PathID"].AsLong, n);
			}
	}
	return slots;
}

void Lods( string levelName )
{
	var lvl = files.First( f => f.name == levelName );
	var sg = BuildGraph( lvl );
	var slots = LodSlots( lvl );
	var groups = lvl.file.GetAssetsOfType( AssetClassID.LODGroup );
	int groupsOn = groups.Count( i => sg.ActiveInHierarchy( am.GetBaseField( lvl, i )["m_GameObject.m_PathID"].AsLong ) );
	var perLod = new SortedDictionary<int, (int All, int On, int Batched)>();
	foreach ( var type in new[] { AssetClassID.MeshRenderer, AssetClassID.SkinnedMeshRenderer } )
		foreach ( var i in lvl.file.GetAssetsOfType( type ) )
		{
			if ( !slots.TryGetValue( i.PathId, out var s ) ) continue;
			var r = am.GetBaseField( lvl, i );
			var on = r["m_Enabled"].AsBool && sg.ActiveInHierarchy( r["m_GameObject.m_PathID"].AsLong );
			var sb = type == AssetClassID.MeshRenderer && r["m_StaticBatchInfo"]["subMeshCount"].AsUInt > 0;
			var cur = perLod.GetValueOrDefault( s.Lod );
			perLod[s.Lod] = (cur.All + 1, cur.On + (on ? 1 : 0), cur.Batched + (sb ? 1 : 0));
		}
	var exts = lvl.file.Metadata.Externals;
	Console.WriteLine( $"{levelName}: externals: " + string.Join( ", ", exts.Select( ( e, n ) => $"[{n + 1}] '{e.PathName}'" ) ) + "; loaded: " + string.Join( ", ", files.Select( f => $"'{f.name}'" ) ) );
	Console.WriteLine( $"{levelName}: LODGroups {groups.Count} (active in hierarchy {groupsOn}); renderers referenced by a LOD slot: {slots.Count}" );
	foreach ( var (lod, c) in perLod ) Console.WriteLine( $"  LOD{lod}: renderers {c.All}, active+enabled {c.On}, static-batched {c.Batched}" );

	// MeshFilters whose mesh lives in another file that is not loaded (e.g. Unity's built-in primitives).
	var ext = new Dictionary<string, int>();
	foreach ( var i in lvl.file.GetAssetsOfType( AssetClassID.MeshFilter ) )
	{
		var mf = am.GetBaseField( lvl, i );
		var fid = mf["m_Mesh.m_FileID"].AsInt;
		if ( fid == 0 || !sg.ActiveInHierarchy( mf["m_GameObject.m_PathID"].AsLong ) ) continue;
		if ( am.GetExtAsset( lvl, mf["m_Mesh"], true ).info != null ) continue;
		var k = $"{ExternalName( lvl, fid )} pathId={mf["m_Mesh.m_PathID"].AsLong}";
		ext[k] = ext.GetValueOrDefault( k ) + 1;
	}
	Console.WriteLine( $"{levelName}: active MeshFilters with an unresolved external mesh: {ext.Values.Sum()}" );
	foreach ( var (k, n) in ext.OrderByDescending( p => p.Value ) ) Console.WriteLine( $"  {n,5} x {k}" );
}

// Collider census: per type, active+enabled, trigger or solid, and whether the same GameObject has a MeshRenderer.
void Colliders( string levelName )
{
	var lvl = files.First( f => f.name == levelName );
	var sg = BuildGraph( lvl );
	var withRenderer = new HashSet<long>( lvl.file.GetAssetsOfType( AssetClassID.MeshRenderer ).Select( i => am.GetBaseField( lvl, i )["m_GameObject.m_PathID"].AsLong ) );
	foreach ( var type in new[] { AssetClassID.MeshCollider, AssetClassID.BoxCollider, AssetClassID.SphereCollider, AssetClassID.CapsuleCollider } )
	{
		int all = 0, on = 0, trig = 0, solidWithR = 0, solidNoR = 0;
		foreach ( var i in lvl.file.GetAssetsOfType( type ) )
		{
			all++;
			var c = am.GetBaseField( lvl, i );
			var go = c["m_GameObject.m_PathID"].AsLong;
			if ( !c["m_Enabled"].AsBool || !sg.ActiveInHierarchy( go ) ) continue;
			on++;
			if ( c["m_IsTrigger"].AsBool ) { trig++; continue; }
			if ( withRenderer.Contains( go ) ) solidWithR++; else solidNoR++;
		}
		Console.WriteLine( $"{levelName}: {type}: {all} total, {on} active+enabled: {trig} triggers, solid {solidWithR} on a MeshRenderer GameObject, solid {solidNoR} on a GameObject without one" );
	}
}

string ShaderName( AssetsFileInstance file, AssetTypeValueField mat )
{
	var sh = am.GetExtAsset( file, mat["m_Shader"] );
	return sh.baseField == null ? "?" : !sh.baseField["m_ParsedForm"].IsDummy ? sh.baseField["m_ParsedForm"]["m_Name"].AsString : sh.baseField["m_Name"].AsString;
}

void Mats( string pattern, string levelName )
{
	var lvl = files.First( f => f.name == levelName );
	var sg = BuildGraph( lvl );
	var rx = new System.Text.RegularExpressions.Regex( pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase );
	var max = int.TryParse( Environment.GetEnvironmentVariable( "PROBE_MAX" ), out var m ) ? m : 15;
	var seen = new Dictionary<(string, long), (AssetsFileInstance File, AssetTypeValueField Mat, List<string> Users)>();
	foreach ( var type in new[] { AssetClassID.MeshRenderer, AssetClassID.SkinnedMeshRenderer } )
		foreach ( var i in lvl.file.GetAssetsOfType( type ) )
		{
			var r = am.GetBaseField( lvl, i );
			var go = r["m_GameObject.m_PathID"].AsLong;
			if ( !r["m_Enabled"].AsBool || !sg.ActiveInHierarchy( go ) ) continue;
			foreach ( var mp in r["m_Materials.Array"].Children )
			{
				var me = am.GetExtAsset( lvl, mp );
				if ( me.baseField == null ) continue;
				var mname = me.baseField["m_Name"].AsString;
				var gname = sg.Name.GetValueOrDefault( go, "" );
				if ( !rx.IsMatch( mname ) && !rx.IsMatch( gname ) ) continue;
				var key = (me.file.name, me.info.PathId);
				if ( !seen.TryGetValue( key, out var s ) ) seen[key] = s = (me.file, me.baseField, new());
				s.Users.Add( gname );
			}
		}
	Console.WriteLine( $"{levelName}: {seen.Count} distinct materials on active renderers matching /{pattern}/ (showing {Math.Min( max, seen.Count )})" );
	foreach ( var (key, s) in seen.OrderByDescending( p => p.Value.Users.Count ).Take( max ) )
	{
		var mat = s.Mat;
		var props = mat["m_SavedProperties"];
		var floats = props["m_Floats.Array"].Children.ToDictionary( c => c["first"].AsString, c => c["second"].AsFloat );
		var colors = props["m_Colors.Array"].Children.ToDictionary( c => c["first"].AsString, c => c["second"] );
		string F( string n ) => floats.TryGetValue( n, out var v ) ? $"{n}={v:0.###}" : null;
		string C( string n ) => colors.TryGetValue( n, out var c ) ? $"{n}=({c["r"].AsFloat:0.##},{c["g"].AsFloat:0.##},{c["b"].AsFloat:0.##},a {c["a"].AsFloat:0.##})" : null;
		var tags = mat["m_StringTagMap.Array"].IsDummy ? "" : string.Join( ", ", mat["m_StringTagMap.Array"].Children.Select( c => $"{c["first"].AsString}={c["second"].AsString}" ) );
		Console.WriteLine( $"- '{mat["m_Name"].AsString}' ({key.Item1}:{key.Item2}) shader='{ShaderName( s.File, mat )}' queue={mat["m_CustomRenderQueue"].AsInt} tags=[{tags}] used by {s.Users.Count} (e.g. {string.Join( ", ", s.Users.Distinct().Take( 3 ) )})" );
		Console.WriteLine( "    " + string.Join( "  ", new[] { "_Surface", "_Blend", "_Mode", "_AlphaClip", "_Cutoff", "_Smoothness", "_Glossiness", "_Metallic", "_SrcBlend", "_DstBlend", "_ZWrite" }.Select( F ).Where( x => x != null ) ) );
		Console.WriteLine( "    " + string.Join( "  ", new[] { "_BaseColor", "_Color" }.Select( C ).Where( x => x != null ) ) );
		foreach ( var tex in props["m_TexEnvs.Array"].Children )
		{
			var tp = tex["second"]["m_Texture"];
			if ( tp["m_PathID"].AsLong == 0 ) continue;
			var te = am.GetExtAsset( s.File, tp );
			var sc = tex["second"]["m_Scale"]; var of = tex["second"]["m_Offset"];
			Console.WriteLine( $"    {tex["first"].AsString}: '{te.baseField?["m_Name"].AsString ?? "?"}' scale=({sc["x"].AsFloat:0.###},{sc["y"].AsFloat:0.###}) offset=({of["x"].AsFloat:0.###},{of["y"].AsFloat:0.###})" );
		}
	}
}

void Tiling()
{
	int mats = 0, tiled = 0;
	var examples = new List<string>();
	var byProp = new Dictionary<string, int>();
	foreach ( var f in files )
		foreach ( var i in f.file.GetAssetsOfType( AssetClassID.Material ) )
		{
			mats++;
			var mat = am.GetBaseField( f, i );
			var any = false;
			foreach ( var tex in mat["m_SavedProperties"]["m_TexEnvs.Array"].Children )
			{
				var sc = tex["second"]["m_Scale"]; var of = tex["second"]["m_Offset"];
				var hasTex = tex["second"]["m_Texture.m_PathID"].AsLong != 0;
				if ( sc["x"].AsFloat == 1 && sc["y"].AsFloat == 1 && of["x"].AsFloat == 0 && of["y"].AsFloat == 0 ) continue;
				if ( !hasTex ) continue;
				any = true;
				var p = tex["first"].AsString;
				byProp[p] = byProp.GetValueOrDefault( p ) + 1;
				if ( examples.Count < 5 && !examples.Any( e => e.StartsWith( mat["m_Name"].AsString + " " ) ) )
					examples.Add( $"{mat["m_Name"].AsString} {p} scale=({sc["x"].AsFloat:0.###},{sc["y"].AsFloat:0.###}) offset=({of["x"].AsFloat:0.###},{of["y"].AsFloat:0.###}) shader='{ShaderName( f, mat )}'" );
			}
			if ( any ) tiled++;
		}
	Console.WriteLine( $"Materials: {mats}; with a textured env whose m_Scale != (1,1) or m_Offset != (0,0): {tiled}" );
	Console.WriteLine( "  by property: " + string.Join( ", ", byProp.OrderByDescending( p => p.Value ).Take( 12 ).Select( p => $"{p.Key}={p.Value}" ) ) );
	foreach ( var e in examples ) Console.WriteLine( "  e.g. " + e );
}

void GameObjects( string levelName, string pattern )
{
	var lvl = files.First( f => f.name == levelName );
	var sg = BuildGraph( lvl );
	var slots = LodSlots( lvl );
	var rx = new System.Text.RegularExpressions.Regex( pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase );
	// PROBE_UNDER=<GameObject pathId>: only matches inside that subtree (itself included).
	var under = long.TryParse( Environment.GetEnvironmentVariable( "PROBE_UNDER" ), out var u ) ? u : 0;
	bool Inside( long g ) { if ( under == 0 ) return true; for ( var p = g; p != 0; p = sg.ParentGo.GetValueOrDefault( p ) ) if ( p == under ) return true; return false; }
	var hits = sg.Name.Where( p => rx.IsMatch( p.Value ) && Inside( p.Key ) ).Select( p => p.Key ).ToList();
	// Skip matches whose ancestor also matched; they print as children.
	var hitSet = hits.ToHashSet();
	bool AncestorHit( long g ) { for ( var p = sg.ParentGo.GetValueOrDefault( g ); p != 0; p = sg.ParentGo.GetValueOrDefault( p ) ) if ( hitSet.Contains( p ) ) return true; return false; }
	var roots = hits.Where( h => !AncestorHit( h ) ).ToList();
	Console.WriteLine( $"{levelName}: {hits.Count} GameObjects match /{pattern}/, {roots.Count} top-level" );
	var printed = 0;
	// PROBE_LIST=1: one line per top-level match (path, active), no detail. PROBE_MAX: how many to detail (25).
	if ( Environment.GetEnvironmentVariable( "PROBE_LIST" ) == "1" )
	{
		foreach ( var r in roots.OrderBy( sg.PathOf ) ) Console.WriteLine( $"{(sg.ActiveInHierarchy( r ) ? "on " : "OFF")} {sg.PathOf( r )}  [go {r}]" );
		return;
	}
	var max = int.TryParse( Environment.GetEnvironmentVariable( "PROBE_MAX" ), out var m ) ? m : 25;
	foreach ( var r in roots.Take( max ) ) PrintGo( r, 0 );

	void PrintGo( long go, int depth )
	{
		if ( printed++ > 400 ) return;
		var ind = new string( ' ', depth * 2 );
		Console.WriteLine( $"{ind}- {(depth == 0 ? sg.PathOf( go ) : sg.Name[go])}  [go {go}, self {(sg.Active[go] ? "on" : "OFF")}, inHierarchy {(sg.ActiveInHierarchy( go ) ? "on" : "OFF")}]" );
		foreach ( var cpid in sg.Components.GetValueOrDefault( go, new() ) )
		{
			var info = lvl.file.GetAssetInfo( cpid );
			if ( info == null ) continue;
			var kind = (AssetClassID)info.TypeId;
			if ( kind is AssetClassID.Transform or AssetClassID.RectTransform ) continue;
			if ( kind == AssetClassID.MonoBehaviour )
			{
				var mb = am.GetBaseField( lvl, info );
				var sc = am.GetExtAsset( lvl, mb["m_Script"] );
				var cls = sc.baseField == null ? "?" : sc.baseField["m_ClassName"].AsString;
				Console.WriteLine( $"{ind}    MonoBehaviour {cls}{(mb["m_Enabled"].AsBool ? "" : " (disabled)")}" );
				continue;
			}
			var c = am.GetBaseField( lvl, info );
			var line = $"{ind}    {kind}";
			if ( !c["m_Enabled"].IsDummy ) line += c["m_Enabled"].AsBool ? " enabled" : " DISABLED";
			if ( kind == AssetClassID.MeshFilter )
			{
				var me = am.GetExtAsset( lvl, c["m_Mesh"], true );
				line += me.info == null ? $" mesh=UNRESOLVED(fileId={c["m_Mesh.m_FileID"].AsInt} -> {ExternalName( lvl, c["m_Mesh.m_FileID"].AsInt )}, pathId={c["m_Mesh.m_PathID"].AsLong})" : $" mesh='{AssetHelper.GetAssetNameFast( me.file.file, am.ClassDatabase, me.info )}' ({me.file.name}:{me.info.PathId})";
			}
			if ( kind == AssetClassID.SkinnedMeshRenderer )
			{
				var me = am.GetExtAsset( lvl, c["m_Mesh"], true );
				line += me.info == null ? " mesh=none" : $" mesh='{AssetHelper.GetAssetNameFast( me.file.file, am.ClassDatabase, me.info )}'";
			}
			if ( kind == AssetClassID.MeshRenderer ) line += c["m_StaticBatchInfo"]["subMeshCount"].AsUInt > 0 ? $" staticBatch(first={c["m_StaticBatchInfo"]["firstSubMesh"].AsUInt}, n={c["m_StaticBatchInfo"]["subMeshCount"].AsUInt})" : "";
			if ( slots.TryGetValue( cpid, out var s ) ) line += $" LOD{s.Lod} of group on '{sg.Name.GetValueOrDefault( s.Group )}'";
			Console.WriteLine( line );
			if ( !c["m_Materials.Array"].IsDummy )
				foreach ( var mp in c["m_Materials.Array"].Children ) DescribeMaterial( lvl, mp, ind + "      " );
		}
		if ( depth < (int.TryParse( Environment.GetEnvironmentVariable( "PROBE_DEPTH" ), out var md ) ? md : 3) )
			foreach ( var ch in sg.ChildGos.GetValueOrDefault( go, new() ) ) PrintGo( ch, depth + 1 );
		else if ( sg.ChildGos.TryGetValue( go, out var more ) && more.Count > 0 )
			Console.WriteLine( $"{ind}  ({more.Count} more children)" );
	}
}

byte[] ReadSide( string path, long offset, int size )
{
	if ( string.IsNullOrEmpty( path ) ) return [];
	var file = path.Contains( '/' ) ? path[(path.LastIndexOf( '/' ) + 1)..] : path;
	using var s = File.OpenRead( Path.Combine( dataDir, file ) );
	s.Position = offset;
	var b = new byte[size];
	s.ReadExactly( b );
	return b;
}

static string ChannelName( int c ) => c switch
{
	0 => "Position", 1 => "Normal", 2 => "Tangent", 3 => "Color", >= 4 and <= 11 => $"TexCoord{c - 4}", 12 => "BlendWeight", 13 => "BlendIndices", _ => "?"
};

static int FormatSize( int f ) => f switch { 0 => 4, 1 => 2, 2 or 3 or 6 or 7 => 1, 4 or 5 or 8 or 9 => 2, 10 or 11 => 4, _ => 4 };

static float Component( byte[] b, int p, int f )
{
	if ( p < 0 || p + FormatSize( f ) > b.Length ) return float.NaN;
	return f switch
	{
		0 => BitConverter.ToSingle( b, p ),
		1 => (float)BitConverter.ToHalf( b, p ),
		2 => b[p] / 255f,
		3 => Math.Max( (sbyte)b[p] / 127f, -1f ),
		4 => BitConverter.ToUInt16( b, p ) / 65535f,
		5 => Math.Max( BitConverter.ToInt16( b, p ) / 32767f, -1f ),
		6 => b[p], 7 => (sbyte)b[p], 8 => BitConverter.ToUInt16( b, p ), 9 => BitConverter.ToInt16( b, p ),
		10 => BitConverter.ToUInt32( b, p ), 11 => BitConverter.ToInt32( b, p ),
		_ => float.NaN
	};
}

// Scene graph of one level file: names, active flags, parents, children, components. Built once per call.
sealed class SceneGraph
{
	public Dictionary<long, string> Name = new();
	public Dictionary<long, bool> Active = new();
	public Dictionary<long, List<long>> Components = new();
	public Dictionary<long, long> ParentGo = new();
	public Dictionary<long, List<long>> ChildGos = new();
	public Dictionary<long, bool> ActiveCache = new();

	public bool ActiveInHierarchy( long go )
	{
		if ( ActiveCache.TryGetValue( go, out var a ) ) return a;
		var self = Active.GetValueOrDefault( go, false );
		if ( self && ParentGo.TryGetValue( go, out var p ) && p != 0 ) self = ActiveInHierarchy( p );
		return ActiveCache[go] = self;
	}

	public string PathOf( long go )
	{
		var parts = new List<string>();
		for ( var g = go; g != 0 && parts.Count < 12; g = ParentGo.GetValueOrDefault( g ) ) parts.Add( Name.GetValueOrDefault( g, "?" ) );
		parts.Reverse();
		return string.Join( "/", parts );
	}
}
