using AssetsTools.NET;
using AssetsTools.NET.Extra;

// UnityProbe: read-only diagnostics for a Unity player build, opened the way the s&box Unity mount opens it.
//
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> summary
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> mesh <name> [name...]   (exact m_Name, case-insensitive)
//   dotnet run --project tools/UnityProbe -- <Game_Data dir> find <substring>        (list mesh names containing it; * = all)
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
	.Append( "globalgamemanagers" ).Distinct().ToList();
var files = new List<AssetsFileInstance>();
foreach ( var n in names )
	files.Add( am.LoadAssetsFile( File.OpenRead( Path.Combine( dataDir, n ) ), n, false ) );
am.LoadClassDatabaseFromPackage( files[0].file.Metadata.UnityVersion );
Console.WriteLine( $"Unity {files[0].file.Metadata.UnityVersion}; files: {string.Join( ", ", names )}" );

string MeshName( AssetsFileInstance f, AssetFileInfo i ) => AssetHelper.GetAssetNameFast( f.file, am.ClassDatabase, i );

switch ( mode )
{
	case "summary": Summary(); break;
	case "find": Find( args[2] ); break;
	case "mesh": Meshes( args.Skip( 2 ).ToArray() ); break;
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
