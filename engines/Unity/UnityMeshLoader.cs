using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Sandbox;
using Sandbox.Mounting;

namespace SboxMounts.Unity;

/// <summary>
/// Unity Mesh -> s&box Model. Static (bind pose) meshes only for now; skinning comes with assembled characters.
/// Unity is Y-up, left-handed, metres; s&box is Z-up, right-handed, inches.
/// </summary>
public class UnityMeshLoader : ResourceLoader<UnityGameMount>
{
	public const float MetresToInches = 39.3701f;

	readonly string _file;
	readonly long _pathId;
	readonly string? _collisionFile;
	readonly long _collisionPathId;
	readonly bool _staticCollision;
	readonly List<AssetPPtr>? _materials;
	readonly int _firstSubMesh;
	readonly int _subMeshCount;

	/// <param name="collisionFile">File of the game's own collision mesh for this one (e.g. *_Convex), or null.</param>
	/// <param name="staticCollision">Collide with the exact render triangles (buildings) rather than a convex hull.</param>
	public UnityMeshLoader( string file, long pathId, string? collisionFile = null, long collisionPathId = 0, bool staticCollision = false )
	{
		_file = file;
		_pathId = pathId;
		_collisionFile = collisionFile;
		_collisionPathId = collisionPathId;
		_staticCollision = staticCollision;
		_subMeshCount = -1;
	}

	/// <summary>
	/// A mesh as one level renderer draws it: that renderer's materials, and for static-batched renderers only its
	/// slice of the combined mesh (submeshes firstSubMesh..firstSubMesh+subMeshCount, material slot = index - first).
	/// Always static mesh collision.
	/// </summary>
	public UnityMeshLoader( string file, long pathId, List<AssetPPtr> materials, int firstSubMesh = 0, int subMeshCount = -1 )
		: this( file, pathId, staticCollision: true )
	{
		_materials = materials;
		_firstSubMesh = firstSubMesh;
		_subMeshCount = subMeshCount;
	}

	/// <summary>
	/// Unity (x right, y up, z forward) -> s&box (x forward, y left, z up). A relabelling that keeps the physical shape
	/// (Unity right = s&box -Y = right). Winding still needs swapping: Unity front faces are clockwise on screen, s&box's are
	/// counter-clockwise (measured in the tw3 mount). Don't "fix" the swap away.
	/// </summary>
	public static Vector3 ConvertDirection( float x, float y, float z ) => new( z, -x, y );

	protected override async Task<object> LoadAsync()
	{
		UnityMeshData data;
		List<UnityMeshData.SubMesh> subMeshes;
		UnityMeshData? collisionData = null;
		List<AssetPPtr> materialPtrs;
		lock ( Host.Gate )
		{
			var inst = Host.File( _file );
			if ( _subMeshCount >= 0 )
			{
				// Static-batch slices share one big Combined Mesh: decode it once per mount, not once per slice.
				// The cached data is shared, so the slice is taken into a local list and the cache never changes.
				var key = (_file.ToLowerInvariant(), _pathId);
				if ( !Host.CombinedMeshCache.TryGetValue( key, out var cached ) )
					Host.CombinedMeshCache[key] = cached = UnityMeshData.Read( Host, Host.Assets.GetBaseField( inst, _pathId ) );
				data = cached;
				subMeshes = data.SubMeshes
					.Where( sm => sm.Index >= _firstSubMesh && sm.Index < _firstSubMesh + _subMeshCount )
					.Select( sm => sm with { Index = sm.Index - _firstSubMesh } )
					.ToList();
				if ( subMeshes.Count == 0 )
					throw new InvalidDataException( $"{Path}: static batch slice {_firstSubMesh}+{_subMeshCount} has no submeshes" );
			}
			else
			{
				data = UnityMeshData.Read( Host, Host.Assets.GetBaseField( inst, _pathId ) );
				subMeshes = data.SubMeshes;
			}
			materialPtrs = _materials ?? Host.MaterialsFor( inst, _pathId );

			if ( _collisionFile is not null && _collisionPathId != 0 )
			{
				try { collisionData = UnityMeshData.Read( Host, Host.Assets.GetBaseField( Host.File( _collisionFile ), _collisionPathId ) ); }
				catch ( Exception e ) { Host.Warning( $"{Path}: collision mesh skipped: {e.Message}" ); }
			}
		}

		var builder = Model.Builder.WithName( Path );
		var collisionVerts = new List<Vector3>();
		var collisionIdx = new List<int>();

		for ( var s = 0; s < subMeshes.Count; s++ )
		{
			var sub = subMeshes[s];
			Material? material = null;
			try
			{
				material = sub.Index < materialPtrs.Count ? await UnityMaterials.LoadAsync( Host, materialPtrs[sub.Index] ) : null;
			}
			catch ( Exception e )
			{
				Host.Warning( $"{Path}: material for submesh {sub.Index} skipped: {e.Message}" );
			}

			// Material.Load / new Mesh / buffer creation: main thread.
			if ( !ThreadSafe.IsMainThread )
				await GameTask.MainThread();
			material ??= Material.Load( "materials/default.vmat" );

			// Re-index the submesh's vertex range so each engine mesh only carries the vertices it uses.
			var remap = new Dictionary<int, int>();
			var vertices = new List<Vertex>();
			var indices = new int[sub.Indices.Length];
			var min = new Vector3( float.MaxValue );
			var max = new Vector3( float.MinValue );
			for ( var i = 0; i < sub.Indices.Length; i++ )
			{
				var src = sub.Indices[i];
				if ( (uint)src >= (uint)data.VertexCount )
					throw new InvalidDataException( $"{Path}: index {src} out of range ({data.VertexCount} vertices)" );

				if ( !remap.TryGetValue( src, out var dst ) )
				{
					dst = vertices.Count;
					remap[src] = dst;
					var v = data.Vertex( src );
					vertices.Add( v );
					min = Vector3.Min( min, v.Position );
					max = Vector3.Max( max, v.Position );
				}
				indices[i] = dst;
			}

			// Swap winding: Unity front faces are clockwise, s&box's counter-clockwise (see ConvertDirection).
			for ( var t = 0; t + 2 < indices.Length; t += 3 )
				(indices[t + 1], indices[t + 2]) = (indices[t + 2], indices[t + 1]);

			if ( vertices.Count == 0 ) continue;

			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( vertices.Count, vertices.ToArray().AsSpan() );
			mesh.CreateIndexBuffer( indices.Length, indices.AsSpan() );
			// CreateVertexBuffer doesn't compute bounds; without this the mesh is culled as a point (learned in the tw3 mount).
			mesh.Bounds = new BBox( min, max );
			builder.AddMesh( mesh );

			var baseIndex = collisionVerts.Count;
			collisionVerts.AddRange( vertices.Select( v => v.Position ) );
			collisionIdx.AddRange( indices.Select( i => i + baseIndex ) );
		}

		// Physics so the prop can be spawned and picked up in Sandbox.
		// AddCollision* only records shapes; the native hull is cooked inside builder.Create(), so a degenerate
		// (flat) hull can't be caught here. Guard with the thinnest dimension and use a thin box instead.
		if ( !ThreadSafe.IsMainThread )
			await GameTask.MainThread();
		const float MinHullThickness = 0.05f; // inches
		var staticMesh = false;

		void HullOrBox( List<Vector3> points )
		{
			// Hull cooking is O(n log n) but huge inputs (100k+ points) stall the main thread: subsample.
			const int MaxHullPoints = 4096;
			if ( points.Count > MaxHullPoints )
			{
				var step = (points.Count + MaxHullPoints - 1) / MaxHullPoints;
				points = points.Where( ( _, i ) => i % step == 0 ).ToList();
			}

			var bounds = BBox.FromPoints( points );
			var size = bounds.Size;
			if ( Math.Min( size.x, Math.Min( size.y, size.z ) ) > MinHullThickness )
				builder.AddCollisionHull( points );
			else
				builder.AddCollisionBox( Vector3.Max( size * 0.5f, new Vector3( MinHullThickness ) ), bounds.Center );
		}

		if ( collisionData is not null && collisionData.Positions.Length >= 4 )
		{
			// The game's own collision mesh (Synty ships *_Convex hulls for weapons and many props).
			HullOrBox( collisionData.Positions.ToList() );
		}
		else if ( _staticCollision && collisionIdx.Count >= 3 )
		{
			// Buildings and terrain pieces: exact triangles so doors and interiors are walkable.
			// Mesh collision can't be simulated, so these are static (no mass).
			builder.AddCollisionMesh( collisionVerts, collisionIdx );
			staticMesh = true;
		}
		else if ( collisionVerts.Count >= 4 )
		{
			// Everything else: convex hull of the render vertices, or a thin box for flat meshes.
			HullOrBox( collisionVerts );
		}

		if ( !staticMesh )
			builder.WithMass( 20 );
		var model = builder.Create();
		// Only report models that should have physics but don't (diagnosing "no collision" reports).
		if ( (model.Physics?.Parts?.Count ?? 0) == 0 && (collisionData is not null || staticMesh || collisionVerts.Count >= 4) )
			Host.Warning( $"{Path}: collision was added but the model has no physics parts (bounds {model.Bounds.Size})" );
		return model;
	}
}

/// <summary>Decoded Unity mesh: vertex channels + per-submesh index lists.</summary>
public sealed class UnityMeshData
{
	public int VertexCount;
	public Vector3[] Positions = [];
	public Vector3[]? Normals;
	public Vector4[]? Tangents;
	public Vector2[]? Uv0;
	public Vector2[]? Uv1;
	public Color32[]? Colors;
	public List<SubMesh> SubMeshes = new();

	/// <summary>Index = the submesh's position in Unity's list, which is also its material slot.</summary>
	public record SubMesh( int Index, int[] Indices );

	public Vertex Vertex( int i )
	{
		var uv0 = Uv0 is null ? default : Uv0[i];
		var uv1 = Uv1 is null ? default : Uv1[i];
		return new Vertex
		{
			Position = Positions[i],
			Normal = Normals is null ? Vector3.Up : Normals[i],
			Tangent = Tangents is null ? new Vector4( 1, 0, 0, 1 ) : Tangents[i],
			TexCoord0 = new Vector4( uv0.x, uv0.y, 0, 0 ),
			TexCoord1 = new Vector4( uv1.x, uv1.y, 0, 0 ),
			Color = Colors is null ? Color32.White : Colors[i],
		};
	}

	// Unity 2019+ vertex channel order.
	const int ChPosition = 0, ChNormal = 1, ChTangent = 2, ChColor = 3, ChUv0 = 4, ChUv1 = 5;

	public static UnityMeshData Read( UnityGameMount host, AssetTypeValueField mesh )
	{
		var name = mesh["m_Name"].AsString;
		var compression = mesh["m_MeshCompression"];
		if ( !compression.IsDummy && compression.AsInt != 0 )
			throw new NotSupportedException( $"{name}: compressed meshes (m_MeshCompression={compression.AsInt}) aren't supported yet" );

		var vd = mesh["m_VertexData"];
		var rawVertexCount = vd["m_VertexCount"].AsUInt;
		if ( rawVertexCount > 16_000_000 ) throw new InvalidDataException( $"{name}: implausible vertex count {rawVertexCount}" );
		var vertexCount = (int)rawVertexCount;

		// Vertex bytes are inline (m_DataSize) or streamed into the .resS side file (m_StreamData).
		byte[] vbytes = vd["m_DataSize"].AsByteArray;
		var streamData = mesh["m_StreamData"];
		if ( (vbytes is null || vbytes.Length == 0) && !streamData.IsDummy && !string.IsNullOrEmpty( streamData["path"].AsString ) )
			vbytes = host.ReadStreamed( streamData["path"].AsString, (long)streamData["offset"].AsULong, streamData["size"].AsUInt );
		vbytes ??= [];

		// Channels: stream, offset, format, dimension
		var channels = new List<(int Stream, int Offset, int Format, int Dim)>();
		foreach ( var c in vd["m_Channels.Array"].Children )
			channels.Add( (c["stream"].AsInt, c["offset"].AsInt, c["format"].AsInt, c["dimension"].AsInt & 0xF) );

		// Per-stream stride and start offset (streams are packed back to back, 16-byte aligned).
		var streamCount = channels.Count == 0 ? 0 : channels.Max( c => c.Stream ) + 1;
		var strides = new int[streamCount];
		var starts = new int[streamCount];
		foreach ( var c in channels.Where( c => c.Dim > 0 ) )
			strides[c.Stream] += c.Dim * FormatSize( c.Format );
		long offset = 0;
		for ( var s = 0; s < streamCount; s++ )
		{
			if ( offset > vbytes.Length ) throw new InvalidDataException( $"{name}: vertex stream {s} starts past the data" );
			starts[s] = (int)offset;
			offset += (long)vertexCount * strides[s];
			offset = (offset + 15) & ~15L;
		}
		// The last stream isn't padded, so compare without the final alignment.
		if ( streamCount > 0 && (long)starts[streamCount - 1] + (long)vertexCount * strides[streamCount - 1] > vbytes.Length )
			throw new InvalidDataException( $"{name}: vertex data is {vbytes.Length} bytes, layout needs more" );

		float[]? Read( int channel, int minDim )
		{
			if ( channel >= channels.Count ) return null;
			var c = channels[channel];
			if ( c.Dim == 0 ) return null;
			if ( c.Dim < minDim ) throw new InvalidDataException( $"{name}: channel {channel} has {c.Dim} components, need {minDim}" );
			var size = FormatSize( c.Format );
			var result = new float[vertexCount * c.Dim];
			for ( var v = 0; v < vertexCount; v++ )
			{
				var basePos = starts[c.Stream] + v * strides[c.Stream] + c.Offset;
				for ( var d = 0; d < c.Dim; d++ )
				{
					var p = basePos + d * size;
					if ( p + size > vbytes.Length ) throw new InvalidDataException( $"{name}: vertex data too short" );
					result[v * c.Dim + d] = ReadComponent( vbytes, p, c.Format );
				}
			}
			return result;
		}

		var data = new UnityMeshData { VertexCount = vertexCount };

		var pos = Read( ChPosition, 3 ) ?? throw new InvalidDataException( $"{name}: no positions" );
		var pDim = channels[ChPosition].Dim;
		data.Positions = new Vector3[vertexCount];
		for ( var i = 0; i < vertexCount; i++ )
			data.Positions[i] = ConvertPosition( pos[i * pDim], pos[i * pDim + 1], pos[i * pDim + 2] );

		if ( Read( ChNormal, 3 ) is { } nrm )
		{
			var d = channels[ChNormal].Dim;
			data.Normals = new Vector3[vertexCount];
			for ( var i = 0; i < vertexCount; i++ )
				data.Normals[i] = UnityMeshLoader.ConvertDirection( nrm[i * d], nrm[i * d + 1], nrm[i * d + 2] ).Normal;
		}

		if ( Read( ChTangent, 3 ) is { } tan )
		{
			var d = channels[ChTangent].Dim;
			data.Tangents = new Vector4[vertexCount];
			for ( var i = 0; i < vertexCount; i++ )
			{
				var t = UnityMeshLoader.ConvertDirection( tan[i * d], tan[i * d + 1], tan[i * d + 2] ).Normal;
				// Bitangent sign: the winding swap flips handedness once (no V flip), so negate. Verify visually on a normal-mapped prop.
				var w = -(d > 3 ? tan[i * d + 3] : 1f);
				data.Tangents[i] = new Vector4( t, w );
			}
		}

		data.Uv0 = ReadUv( Read( ChUv0, 2 ), ChUv0 );
		data.Uv1 = ReadUv( Read( ChUv1, 2 ), ChUv1 );

		if ( Read( ChColor, 3 ) is { } col )
		{
			var d = channels[ChColor].Dim;
			data.Colors = new Color32[vertexCount];
			for ( var i = 0; i < vertexCount; i++ )
				data.Colors[i] = (Color32)new Color( col[i * d], col[i * d + 1], col[i * d + 2], d > 3 ? col[i * d + 3] : 1 );
		}

		Vector2[]? ReadUv( float[]? uv, int channel )
		{
			if ( uv is null ) return null;
			var d = channels[channel].Dim;
			var result = new Vector2[vertexCount];
			// No V flip: texture bytes are uploaded unflipped, and Unity and s&box both sample v=0 at the first row in memory.
			for ( var i = 0; i < vertexCount; i++ )
				result[i] = new Vector2( uv[i * d], uv[i * d + 1] );
			return result;
		}

		// Indices
		var indexBytes = mesh["m_IndexBuffer.Array"].AsByteArray ?? [];
		var use32 = mesh["m_IndexFormat"].AsInt == 1;
		var indexSize = use32 ? 4 : 2;
		var subIndex = -1;
		foreach ( var sm in mesh["m_SubMeshes.Array"].Children )
		{
			subIndex++;
			var firstByte = (long)sm["firstByte"].AsUInt;
			var rawCount = (long)sm["indexCount"].AsUInt;
			var topology = sm["topology"].AsInt;
			var baseVertex = (long)sm["baseVertex"].AsUInt;
			if ( topology is not (0 or 2) )
			{
				// 1 = triangle strip (rare), 3 = lines, 4 = line strip, 5 = points. Not drawn.
				host.Warning( $"{name}: submesh {subIndex} topology {topology} skipped" );
				continue;
			}
			if ( firstByte + rawCount * indexSize > indexBytes.Length ) throw new InvalidDataException( $"{name}: index buffer too short" );
			var count = (int)rawCount;

			var idx = new int[count];
			for ( var i = 0; i < count; i++ )
			{
				var p = firstByte + i * indexSize;
				var value = (use32 ? (long)BitConverter.ToUInt32( indexBytes, (int)p ) : BitConverter.ToUInt16( indexBytes, (int)p )) + baseVertex;
				idx[i] = value < int.MaxValue ? (int)value : int.MaxValue; // out of range is rejected in the loader
			}
			if ( topology == 2 )
			{
				// Quads (a, b, c, d) -> triangles (a, b, c) and (a, c, d), same winding as Unity's triangles.
				// Sidekick character parts use quads for their main surface.
				if ( count % 4 != 0 )
				{
					host.Warning( $"{name}: quad submesh {subIndex} has {count} indices (not a multiple of 4), skipped" );
					continue;
				}
				var tris = new int[count / 4 * 6];
				for ( int q = 0, t = 0; q < count; q += 4, t += 6 )
				{
					tris[t] = idx[q]; tris[t + 1] = idx[q + 1]; tris[t + 2] = idx[q + 2];
					tris[t + 3] = idx[q]; tris[t + 4] = idx[q + 2]; tris[t + 5] = idx[q + 3];
				}
				idx = tris;
			}
			data.SubMeshes.Add( new SubMesh( subIndex, idx ) );
		}

		return data;
	}

	static Vector3 ConvertPosition( float x, float y, float z ) => UnityMeshLoader.ConvertDirection( x, y, z ) * UnityMeshLoader.MetresToInches;

	/// <summary>Unity 2019+ VertexFormat sizes.</summary>
	static int FormatSize( int format ) => format switch
	{
		0 => 4, // Float32
		1 => 2, // Float16
		2 or 3 => 1, // UNorm8, SNorm8
		4 or 5 => 2, // UNorm16, SNorm16
		6 or 7 => 1, // UInt8, SInt8
		8 or 9 => 2, // UInt16, SInt16
		10 or 11 => 4, // UInt32, SInt32
		_ => throw new NotSupportedException( $"vertex format {format}" )
	};

	static float ReadComponent( byte[] b, int p, int format ) => format switch
	{
		0 => BitConverter.ToSingle( b, p ),
		1 => (float)BitConverter.ToHalf( b, p ),
		2 => b[p] / 255f,
		3 => Math.Max( (sbyte)b[p] / 127f, -1f ),
		4 => BitConverter.ToUInt16( b, p ) / 65535f,
		5 => Math.Max( BitConverter.ToInt16( b, p ) / 32767f, -1f ),
		6 => b[p],
		7 => (sbyte)b[p],
		8 => BitConverter.ToUInt16( b, p ),
		9 => BitConverter.ToInt16( b, p ),
		10 => BitConverter.ToUInt32( b, p ),
		11 => BitConverter.ToInt32( b, p ),
		_ => throw new NotSupportedException( $"vertex format {format}" )
	};
}
