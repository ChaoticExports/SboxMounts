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

	sealed record Placement( string Name, string ModelChild, Transform World, bool Collides, bool Batched );
	sealed record LightInfo( string Name, int Type, Color Color, float Range, float SpotAngle, float InnerSpotAngle, bool Shadows, Transform World );

	protected override void BuildScene()
	{
		List<Placement> placements;
		List<LightInfo> lights;
		List<(string Name, Transform World)> spawns;

		// Read everything under the lock first: Model.Load below runs our mesh loaders, which take the same lock.
		lock ( Host.Gate )
		{
			ReadLevel( out placements, out lights, out spawns );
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
			// Only objects that collided in Unity get a collider: decals, glass and trim stay walk-through.
			if ( p.Collides )
			{
				var collider = go.AddComponent<ModelCollider>();
				collider.Model = model;
				collider.Static = true;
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

		Host.Info( $"{_title}: {placements.Count} renderers ({models.Count(m => m.Value is not null)} unique models), {lights.Count} lights, {spawns.Count} spawn points" );
	}

	/// <summary>"renderers/{file}/{rendererPathId}.vmdl" -> that renderer's model.</summary>
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Model;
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
	void ReadLevel( out List<Placement> placements, out List<LightInfo> lights, out List<(string, Transform)> spawns )
	{
		placements = new();
		lights = new();
		spawns = new();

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
				var collides = HasCollider( inst, goId );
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
				placements.Add( new Placement( NameOf( goId ), child, world, collides, count >= 0 ) );
			}
			catch ( Exception e )
			{
				Host.Warning( $"{_title}: renderer {info.PathId} skipped: {e.Message}" );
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

	/// <summary>Whether a GameObject had a Unity collider (Box, Sphere, Capsule or Mesh). Caller holds Gate.</summary>
	bool HasCollider( AssetsFileInstance inst, long goId )
	{
		var go = Host.Assets.GetBaseField( inst, goId );
		foreach ( var entry in go["m_Component.Array"].Children )
		{
			var ptr = entry["component"];
			if ( ptr["m_FileID"].AsInt != 0 ) continue;
			var info = inst.file.GetAssetInfo( ptr["m_PathID"].AsLong );
			if ( info is null ) continue;
			if ( info.TypeId is (int)AssetClassID.MeshCollider or (int)AssetClassID.BoxCollider
				or (int)AssetClassID.SphereCollider or (int)AssetClassID.CapsuleCollider )
				return true;
		}
		return false;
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
