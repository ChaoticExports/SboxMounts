using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Sandbox;
using Sandbox.Mounting;

namespace SboxMounts.Unity;

/// <summary>
/// A Unity scene file (level0, level1, ...) rebuilt as an s&box scene: every active MeshRenderer becomes a
/// GameObject with a ModelRenderer and a static ModelCollider, lights become s&box lights, and spawn markers
/// become SpawnPoints. Gameplay scripts don't come across; that's code to port separately.
///
/// Each renderer's model is a child resource of this scene ("renderers/{file}/{rendererPathId}.vmdl"), built with
/// that renderer's own materials and static mesh collision. Static-batched renderers point at a slice of a
/// "Combined Mesh" whose vertices are already in world space, so they're placed at the batch root (or the origin).
/// </summary>
public class UnityLevelLoader : SceneLoader<UnityGameMount>
{
	readonly string _file;
	readonly string _title;

	public UnityLevelLoader( string file, string title )
	{
		_file = file;
		_title = title;
	}

	public override string Title => _title;

	const string RendererPrefix = "renderers/";

	const string ColliderPrefix = "colliders/";

	sealed record Placement( string Name, string ModelChild, Transform World, bool Batched );

	/// <summary>A Unity collider. Kind: 0 mesh (MeshChild), 1 box, 2 sphere, 3 capsule (A..B, Radius). s&box space, local to World.</summary>
	sealed record ColliderInfo( string Name, int Kind, string? MeshChild, Vector3 Center, Vector3 Size, Vector3 A, Vector3 B, float Radius, Transform World );
	sealed record LightInfo( string Name, int Type, Color Color, float Range, float SpotAngle, float InnerSpotAngle, bool Shadows, Transform World );

	protected override void BuildScene()
	{
		List<Placement> placements;
		List<LightInfo> lights;
		List<(string Name, Transform World)> spawns;
		List<ColliderInfo> colliders;

		// Read everything under the lock first: Model.Load below runs our mesh loaders, which take the same lock.
		lock ( Host.Gate )
		{
			ReadLevel( out placements, out lights, out spawns, out colliders );
		}

		var root = new GameObject( true, _title );

		var models = new Dictionary<string, Model?>();
		foreach ( var p in placements )
		{
			if ( !models.TryGetValue( p.ModelChild, out var model ) )
			{
				try
				{
					model = Model.Load( $"{Path}/{p.ModelChild}" );
					if ( model is null || model.IsError ) model = null;
				}
				catch ( Exception e )
				{
					Host.Warning( $"{_title}: {p.Name} skipped: {e.Message}" );
					model = null;
				}
				models[p.ModelChild] = model;
			}
			if ( model is null ) continue;

			var go = Child( root, p.Name );
			go.WorldTransform = p.World;
			go.AddComponent<ModelRenderer>().Model = model;
		}

		// Collision comes from Unity's own colliders, wherever they sit (often on a parent or a separate object),
		// so decals, glass and trim stay walk-through and invisible blockers still block.
		var colliderModels = new Dictionary<string, Model?>();
		foreach ( var c in colliders )
		{
			try
			{
				var go = Child( root, $"{c.Name} (collider)" );
				go.WorldTransform = c.World;
				switch ( c.Kind )
				{
					case 0:
						if ( !colliderModels.TryGetValue( c.MeshChild!, out var cm ) )
						{
							cm = Model.Load( $"{Path}/{c.MeshChild}" );
							if ( cm is null || cm.IsError ) cm = null;
							colliderModels[c.MeshChild!] = cm;
						}
						if ( cm is null ) { go.Destroy(); continue; }
						var mc = go.AddComponent<ModelCollider>();
						mc.Model = cm;
						mc.Static = true;
						break;
					case 1:
						var box = go.AddComponent<BoxCollider>();
						box.Center = c.Center;
						box.Scale = c.Size;
						box.Static = true;
						break;
					case 2:
					case 3:
					{
						// s&box doesn't scale sphere/capsule positions and only scales the radius by x, so bake the
						// object's scale in (Unity rule: radius scales by the largest scale across the shape) and
						// leave the collider object unscaled. Offsets take the signed scale (a mirrored object mirrors them);
						// the radius takes the abs scale.
						var signed = c.World.Scale;
						var sc = new Vector3( Math.Abs( c.World.Scale.x ), Math.Abs( c.World.Scale.y ), Math.Abs( c.World.Scale.z ) );
						go.WorldTransform = new Transform( c.World.Position, c.World.Rotation );
						var a = c.A * signed;
						var b = c.B * signed;
						var axis = (c.B - c.A).Normal;
						float radiusScale = c.Kind == 2 || axis.Length < 0.5f
							? Math.Max( sc.x, Math.Max( sc.y, sc.z ) )
							: Math.Abs( axis.x ) > 0.5f ? Math.Max( sc.y, sc.z )
							: Math.Abs( axis.y ) > 0.5f ? Math.Max( sc.x, sc.z )
							: Math.Max( sc.x, sc.y );
						var radius = c.Radius * radiusScale;

						if ( c.Kind == 2 || a.Distance( b ) < 0.01f )
						{
							// Spheres, and capsules with no straight part.
							var sphere = go.AddComponent<SphereCollider>();
							sphere.Center = c.Kind == 2 ? c.Center * signed : (a + b) * 0.5f;
							sphere.Radius = radius;
							sphere.Static = true;
						}
						else
						{
							var capsule = go.AddComponent<CapsuleCollider>();
							capsule.Start = a;
							capsule.End = b;
							capsule.Radius = radius;
							capsule.Static = true;
						}
						break;
					}
				}
			}
			catch ( Exception e )
			{
				Host.Warning( $"{_title}: collider {c.Name} skipped: {e.Message}" );
			}
		}

		foreach ( var l in lights )
		{
			if ( l.Type is not (0 or 1 or 2) ) continue; // area/disc lights are baked-only in Unity
			var go = Child( root, l.Name );
			go.WorldTransform = l.World;
			switch ( l.Type )
			{
				case 1: // directional
					var sunLight = go.AddComponent<DirectionalLight>();
					sunLight.LightColor = l.Color;
					sunLight.Shadows = l.Shadows;
					break;
				case 0: // spot
					var spot = go.AddComponent<SpotLight>();
					spot.LightColor = l.Color;
					spot.Radius = l.Range * UnityMeshLoader.MetresToInches;
					spot.ConeOuter = l.SpotAngle * 0.5f;
					spot.ConeInner = Math.Min( l.InnerSpotAngle, l.SpotAngle ) * 0.5f;
					spot.Shadows = l.Shadows;
					break;
				case 2: // point
					var point = go.AddComponent<PointLight>();
					point.LightColor = l.Color;
					point.Radius = l.Range * UnityMeshLoader.MetresToInches;
					point.Shadows = l.Shadows;
					break;
			}
		}

		// Unity levels lean on baked lightmaps and URP sky lighting, which don't come across: add a sky and fill light.
		if ( !lights.Any( l => l.Type == 1 ) )
		{
			var sun = Child( root, "Sun (added)" );
			sun.WorldRotation = Rotation.From( 50, 30, 0 );
			sun.AddComponent<DirectionalLight>().LightColor = new Color( 1f, 0.96f, 0.9f ) * 2f;
		}
		var sky = Child( root, "Sky (added)" );
		sky.AddComponent<SkyBox2D>();
		sky.AddComponent<AmbientLight>().Color = new Color( 0.35f, 0.35f, 0.4f );

		foreach ( var (name, world) in spawns )
		{
			var go = Child( root, name );
			// Lift slightly so the player doesn't start inside the floor.
			go.WorldTransform = new Transform( world.Position + Vector3.Up * 8, world.Rotation );
			go.AddComponent<SpawnPoint>();
		}

		try { Host.OnLevelBuilt( root, _file ); }
		catch ( Exception e ) { Host.Warning( $"{_title}: game hook failed: {e.Message}" ); }

		Host.Info( $"{_title}: {placements.Count} renderers ({models.Count(m => m.Value is not null)} unique models), {lights.Count} lights, {colliders.Count} colliders, {spawns.Count} spawn points" );
	}

	/// <summary>
	/// "renderers/{file}/{rendererPathId}.vmdl" -> that renderer's model; "colliders/{file}/{meshPathId}.vmdl" -> a
	/// MeshCollider's mesh with static mesh collision (used for collision only, never drawn).
	/// </summary>
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Model;
		if ( name.StartsWith( ColliderPrefix ) && name.EndsWith( ".vmdl" ) )
		{
			var path = name[ColliderPrefix.Length..^".vmdl".Length];
			var cut = path.LastIndexOf( '/' );
			if ( cut <= 0 || !long.TryParse( path[(cut + 1)..], out var meshPathId ) ) return null!;
			return new UnityMeshLoader( path[..cut], meshPathId, new List<AssetPPtr>() );
		}
		if ( !name.StartsWith( RendererPrefix ) || !name.EndsWith( ".vmdl" ) ) return null!;
		var rest = name[RendererPrefix.Length..^".vmdl".Length];
		var slash = rest.LastIndexOf( '/' );
		if ( slash <= 0 || !long.TryParse( rest[(slash + 1)..], out var rendererPathId ) ) return null!;
		var file = rest[..slash];

		lock ( Host.Gate )
		{
			try
			{
				var inst = Host.File( file );
				var renderer = Host.Assets.GetBaseField( inst, rendererPathId );
				var mesh = MeshOf( inst, renderer["m_GameObject.m_PathID"].AsLong );
				if ( mesh is null ) return null!;

				var (first, count) = StaticBatch( renderer );
				return new UnityMeshLoader( mesh.Value.File, mesh.Value.PathId, Materials( inst, renderer ), first, count );
			}
			catch ( Exception e )
			{
				Host.Warning( $"{_title}: renderer {name} unreadable: {e.Message}" );
				return null!;
			}
		}
	}

	/// <summary>Caller holds Gate.</summary>
	void ReadLevel( out List<Placement> placements, out List<LightInfo> lights, out List<(string, Transform)> spawns, out List<ColliderInfo> colliders )
	{
		placements = new();
		lights = new();
		spawns = new();
		colliders = new();

		var am = Host.Assets;
		var inst = Host.File( _file );

		// GameObjects: name + active flag. Transforms: local TRS + parent, keyed by their GameObject.
		var gameObjects = new Dictionary<long, (string Name, bool Active)>();
		foreach ( var info in inst.file.GetAssetsOfType( AssetClassID.GameObject ) )
		{
			var go = am.GetBaseField( inst, info );
			gameObjects[info.PathId] = (go["m_Name"].AsString, go["m_IsActive"].AsBool);
		}

		var transforms = new Dictionary<long, (long GameObject, long Parent, Transform Local)>();
		var transformOfGo = new Dictionary<long, long>();
		foreach ( var classId in new[] { AssetClassID.Transform, AssetClassID.RectTransform } )
		{
			foreach ( var info in inst.file.GetAssetsOfType( classId ) )
			{
				var t = am.GetBaseField( inst, info );
				var goId = t["m_GameObject.m_PathID"].AsLong;
				var parent = t["m_Father"];
				// A parent in another file can't happen inside one scene; treat it as a root.
				var parentId = parent["m_FileID"].AsInt == 0 ? parent["m_PathID"].AsLong : 0;
				transforms[info.PathId] = (goId, parentId, LocalTransform( t ));
				transformOfGo[goId] = info.PathId;
			}
		}

		var worldCache = new Dictionary<long, (Transform World, bool Active)>();
		var inProgress = new HashSet<long>();
		(Transform World, bool Active) World( long transformId )
		{
			if ( worldCache.TryGetValue( transformId, out var cached ) ) return cached;
			// A corrupt parent loop would recurse forever: treat the repeat as a root.
			if ( !inProgress.Add( transformId ) ) return (Transform.Zero, false);
			if ( !transforms.TryGetValue( transformId, out var t ) ) return (Transform.Zero, false);
			var active = gameObjects.TryGetValue( t.GameObject, out var go ) && go.Active;
			var result = (t.Local, active);
			if ( t.Parent != 0 && t.Parent != transformId )
			{
				var parent = World( t.Parent );
				result = (Compose( parent.World, t.Local ), active && parent.Active);
			}
			worldCache[transformId] = result;
			inProgress.Remove( transformId );
			return result;
		}

		(Transform World, bool Active) WorldOfGo( long goId ) =>
			transformOfGo.TryGetValue( goId, out var tid ) ? World( tid ) : (Transform.Zero, false);

		string NameOf( long goId ) => gameObjects.TryGetValue( goId, out var g ) ? g.Name : $"object {goId}";

		// LODGroups: Unity shows one LOD at a time; we only place LOD0 (drawing all of them z-fights).
		var lowerLods = new HashSet<long>();
		var lod0 = new HashSet<long>();
		foreach ( var info in inst.file.GetAssetsOfType( AssetClassID.LODGroup ) )
		{
			try
			{
				var g = am.GetBaseField( inst, info );
				var level = 0;
				foreach ( var lod in g["m_LODs.Array"].Children )
				{
					foreach ( var r in lod["renderers.Array"].Children )
					{
						var ptr = r["renderer"];
						if ( ptr["m_FileID"].AsInt != 0 ) continue;
						(level == 0 ? lod0 : lowerLods).Add( ptr["m_PathID"].AsLong );
					}
					level++;
				}
			}
			catch ( Exception e )
			{
				Host.Warning( $"{_title}: LODGroup {info.PathId} skipped: {e.Message}" );
			}
		}
		lowerLods.ExceptWith( lod0 );
		Host.Info( $"{_title}: {lowerLods.Count} lower-LOD renderers skipped" );

		// Renderers, deduplicated by (mesh, materials, batch slice) so repeated props share one model.
		var childByKey = new Dictionary<string, string>();
		foreach ( var info in inst.file.GetAssetsOfType( AssetClassID.MeshRenderer ) )
		{
			try
			{
				if ( lowerLods.Contains( info.PathId ) ) continue;
				var r = am.GetBaseField( inst, info );
				if ( !r["m_Enabled"].AsBool ) continue;
				var goId = r["m_GameObject.m_PathID"].AsLong;
				var (world, active) = WorldOfGo( goId );
				if ( !active ) continue;

				var mesh = MeshOf( inst, goId );
				if ( mesh is null ) continue;

				var (first, count) = StaticBatch( r );
				if ( count >= 0 )
				{
					// Combined mesh vertices are in world space: place at the batch root, or the origin.
					var batchRoot = r["m_StaticBatchRoot"];
					world = !batchRoot.IsDummy && batchRoot["m_FileID"].AsInt == 0 && batchRoot["m_PathID"].AsLong != 0
						? World( batchRoot["m_PathID"].AsLong ).World
						: Transform.Zero;
				}

				var mats = Materials( inst, r );
				var key = $"{mesh.Value.File}|{mesh.Value.PathId}|{first}|{count}|{string.Join( ",", mats.Select( m => $"{m.FilePath}:{m.PathId}" ) )}";
				if ( !childByKey.TryGetValue( key, out var child ) )
				{
					child = $"{RendererPrefix}{_file}/{info.PathId}.vmdl";
					childByKey[key] = child;
				}
				placements.Add( new Placement( NameOf( goId ), child, world, count >= 0 ) );
			}
			catch ( Exception e )
			{
				Host.Warning( $"{_title}: renderer {info.PathId} skipped: {e.Message}" );
			}
		}

		foreach ( var classId in new[] { AssetClassID.MeshCollider, AssetClassID.BoxCollider, AssetClassID.SphereCollider, AssetClassID.CapsuleCollider } )
		{
			foreach ( var info in inst.file.GetAssetsOfType( classId ) )
			{
				try
				{
					var c = am.GetBaseField( inst, info );
					if ( !c["m_Enabled"].AsBool ) continue;
					if ( c["m_IsTrigger"].AsBool ) continue;
					var goId = c["m_GameObject.m_PathID"].AsLong;
					var (world, active) = WorldOfGo( goId );
					if ( !active ) continue;
					var name = NameOf( goId );

					if ( classId == AssetClassID.MeshCollider )
					{
						var mesh = AssetPPtr.FromField( c["m_Mesh"] );
						var meshFile = Host.Resolve( inst, mesh.FileId );
						if ( meshFile is null || mesh.PathId == 0 ) continue;
						colliders.Add( new ColliderInfo( name, 0, $"{ColliderPrefix}{meshFile.name}/{mesh.PathId}.vmdl", default, default, default, default, 0, world ) );
						continue;
					}

					var center = UnityVector( c["m_Center"] ) * UnityMeshLoader.MetresToInches;
					if ( classId == AssetClassID.BoxCollider )
					{
						var sz = c["m_Size"];
						var size = new Vector3( Math.Abs( sz["z"].AsFloat ), Math.Abs( sz["x"].AsFloat ), Math.Abs( sz["y"].AsFloat ) ) * UnityMeshLoader.MetresToInches;
						colliders.Add( new ColliderInfo( name, 1, null, center, size, default, default, 0, world ) );
					}
					else if ( classId == AssetClassID.SphereCollider )
					{
						colliders.Add( new ColliderInfo( name, 2, null, center, default, default, default, c["m_Radius"].AsFloat * UnityMeshLoader.MetresToInches, world ) );
					}
					else
					{
						var radius = c["m_Radius"].AsFloat;
						var half = Math.Max( 0f, c["m_Height"].AsFloat * 0.5f - radius );
						var axis = c["m_Direction"].AsInt switch
						{
							0 => UnityMeshLoader.ConvertDirection( 1, 0, 0 ),
							2 => UnityMeshLoader.ConvertDirection( 0, 0, 1 ),
							_ => UnityMeshLoader.ConvertDirection( 0, 1, 0 ),
						} * (half * UnityMeshLoader.MetresToInches);
						colliders.Add( new ColliderInfo( name, 3, null, center, default, center - axis, center + axis, radius * UnityMeshLoader.MetresToInches, world ) );
					}
				}
				catch ( Exception e )
				{
					Host.Warning( $"{_title}: collider {info.PathId} skipped: {e.Message}" );
				}
			}
		}

		foreach ( var info in inst.file.GetAssetsOfType( AssetClassID.Light ) )
		{
			try
			{
				var l = am.GetBaseField( inst, info );
				if ( !l["m_Enabled"].AsBool ) continue;
				// Baked-only lights (m_Lightmapping 2) only lit Unity's lightmaps; as realtime lights they'd over-light.
				var lightmapping = l["m_Lightmapping"];
				if ( !lightmapping.IsDummy && lightmapping.AsInt == 2 ) continue;
				var goId = l["m_GameObject.m_PathID"].AsLong;
				var (world, active) = WorldOfGo( goId );
				if ( !active ) continue;
				var c = l["m_Color"];
				var intensity = l["m_Intensity"].AsFloat;
				var color = new Color( c["r"].AsFloat, c["g"].AsFloat, c["b"].AsFloat ) * intensity;
				var inner = l["m_InnerSpotAngle"];
				var shadows = l["m_Shadows"];
				var castsShadows = !shadows.IsDummy && shadows["m_Type"].AsInt != 0;
				lights.Add( new LightInfo( NameOf( goId ), l["m_Type"].AsInt, color, l["m_Range"].AsFloat,
					l["m_SpotAngle"].AsFloat, inner.IsDummy ? l["m_SpotAngle"].AsFloat * 0.8f : inner.AsFloat, castsShadows, world ) );
			}
			catch ( Exception e )
			{
				Host.Warning( $"{_title}: light {info.PathId} skipped: {e.Message}" );
			}
		}

		// Spawn markers: active objects whose name says spawn (prefer player/start ones).
		var candidates = gameObjects
			.Where( g => g.Value.Active && g.Value.Name.Contains( "spawn", StringComparison.OrdinalIgnoreCase ) )
			.Select( g => (Id: g.Key, g.Value.Name, Score: g.Value.Name.Contains( "player", StringComparison.OrdinalIgnoreCase ) || g.Value.Name.Contains( "start", StringComparison.OrdinalIgnoreCase ) ? 1 : 0) )
			.OrderByDescending( c => c.Score )
			.ToList();
		var topScore = candidates.Count > 0 ? candidates[0].Score : 0;
		var best = candidates.Where( c => c.Score == topScore ).Take( 16 );
		foreach ( var c in best )
		{
			var (world, active) = WorldOfGo( c.Id );
			if ( active ) spawns.Add( (c.Name, world) );
		}
		if ( candidates.Count > 0 )
			Host.Info( $"{_title}: spawn candidates: {string.Join( ", ", candidates.Take( 20 ).Select( c => c.Name ) )}" );
		var placed = placements.Where( p => !p.Batched ).ToList();
		if ( spawns.Count == 0 && placed.Count > 0 )
		{
			// No marker: start above the middle of the level's objects (batched ones all sit at the origin, so skip them).
			var center = placed.Aggregate( Vector3.Zero, ( a, p ) => a + p.World.Position ) / placed.Count;
			spawns.Add( ("Spawn (added)", new Transform( center + Vector3.Up * 200 )) );
		}
	}

	/// <summary>The mesh on a GameObject's MeshFilter, as (file name, path id). Caller holds Gate.</summary>
	(string File, long PathId)? MeshOf( AssetsFileInstance inst, long goId )
	{
		var go = Host.Assets.GetBaseField( inst, goId );
		foreach ( var entry in go["m_Component.Array"].Children )
		{
			var ptr = entry["component"];
			if ( ptr["m_FileID"].AsInt != 0 ) continue;
			var info = inst.file.GetAssetInfo( ptr["m_PathID"].AsLong );
			if ( info is null || info.TypeId != (int)AssetClassID.MeshFilter ) continue;
			var mesh = AssetPPtr.FromField( Host.Assets.GetBaseField( inst, info )["m_Mesh"] );
			var meshFile = Host.Resolve( inst, mesh.FileId );
			if ( meshFile is null || mesh.PathId == 0 ) return null;
			return (meshFile.name, mesh.PathId);
		}
		return null;
	}

	/// <summary>Renderer materials as (target file name, path id) so they resolve from anywhere. Caller holds Gate.</summary>
	List<AssetPPtr> Materials( AssetsFileInstance inst, AssetTypeValueField renderer ) =>
		renderer["m_Materials.Array"].Children
			.Select( AssetPPtr.FromField )
			.Select( p => new AssetPPtr( Host.Resolve( inst, p.FileId )?.name ?? "", 0, p.PathId ) )
			.ToList();

	/// <summary>Static batch slice (first submesh, count), or (0, -1) when the renderer isn't batched.</summary>
	static (int First, int Count) StaticBatch( AssetTypeValueField renderer )
	{
		var info = renderer["m_StaticBatchInfo"];
		if ( info.IsDummy ) return (0, -1);
		var count = info["subMeshCount"].AsInt;
		return count > 0 ? (info["firstSubMesh"].AsInt, count) : (0, -1);
	}

	/// <summary>Unity local TRS -> s&box (same basis change as the mesh loader: (x,y,z) -> (z,-x,y), metres -> inches).</summary>
	static Transform LocalTransform( AssetTypeValueField t )
	{
		var p = t["m_LocalPosition"];
		var q = t["m_LocalRotation"];
		var s = t["m_LocalScale"];
		var position = UnityMeshLoader.ConvertDirection( p["x"].AsFloat, p["y"].AsFloat, p["z"].AsFloat ) * UnityMeshLoader.MetresToInches;
		// The basis change is a reflection: q (x,y,z,w) -> (-z, x, -y, w). Checked: Unity yaw +90 (forward -> right)
		// becomes a -90 turn about s&box Z (forward -> -Y, which is right).
		var rotation = new Rotation( -q["z"].AsFloat, q["x"].AsFloat, -q["y"].AsFloat, q["w"].AsFloat );
		var scale = new Vector3( s["z"].AsFloat, s["x"].AsFloat, s["y"].AsFloat );
		return new Transform( position, rotation, scale );
	}

	static Vector3 UnityVector( AssetTypeValueField v ) => UnityMeshLoader.ConvertDirection( v["x"].AsFloat, v["y"].AsFloat, v["z"].AsFloat );

	static GameObject Child( GameObject parent, string name )
	{
		var go = new GameObject( true, name );
		go.Parent = parent;
		return go;
	}

	static Transform Compose( Transform parent, Transform local ) => new(
		parent.Position + parent.Rotation * (parent.Scale * local.Position),
		parent.Rotation * local.Rotation,
		parent.Scale * local.Scale );
}
