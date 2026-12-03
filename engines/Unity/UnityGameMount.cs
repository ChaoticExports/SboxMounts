using System.Reflection;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Sandbox;
using Sandbox.Mounting;

namespace SboxMounts.Unity;

/// <summary>
/// Shared base for mounting a Unity player build (Mono or IL2CPP, uncompressed serialized files).
/// Reads the player's own Steam install in place through the read-only file system; nothing is copied.
/// A game mount only supplies Ident/Title/AppId and the name of its *_Data folder.
/// </summary>
public abstract class UnityGameMount : BaseGameMount
{
	/// <summary>Steam app id of the game.</summary>
	protected abstract long AppId { get; }

	/// <summary>The player's data folder inside the install, e.g. "TheParadoxProject_Data".</summary>
	protected abstract string DataFolder { get; }

	public override long? SteamAppId => AppId;

	BaseFileSystem? _fs;
	AssetsManager? _am;
	readonly List<Stream> _streams = new();
	readonly Dictionary<string, Stream> _resourceStreams = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// AssetsTools.NET readers share file streams and are not thread-safe: every read goes through this lock.
	/// </summary>
	internal readonly object Gate = new();

	internal AssetsManager Assets => _am ?? throw new InvalidOperationException( $"{Title} is not mounted" );

	/// <summary>Lets loaders and helpers log through this mount's own (protected) logger.</summary>
	internal void Warning( string message ) => Log.Warning( message );
	internal void Info( string message ) => Log.Info( message );
	/// <summary>
	/// True if the folder this mount was loaded from (<c>&lt;sbox&gt;\mounts\&lt;Mount&gt;</c>) holds the file. BaseGameMount's
	/// ProjectFileSystem isn't public, so read it by reflection; failing that, find the folder that holds this mount's
	/// DLL (<c>package.local.&lt;ident&gt;.dll</c>) under the s&box install.
	/// </summary>
	internal bool MountFileExists( string path )
	{
		try
		{
			var prop = typeof( BaseGameMount ).GetProperty( "ProjectFileSystem",
				System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic );
			if ( prop?.GetValue( this ) is BaseFileSystem fs && fs.FileExists( path ) ) return true;
		}
		catch ( Exception ) { }

		try
		{
			var root = Path.GetDirectoryName( Environment.ProcessPath );
			var mounts = root is null ? null : Path.Combine( root, "mounts" );
			if ( mounts is null || !System.IO.Directory.Exists( mounts ) ) return false;
			foreach ( var dir in System.IO.Directory.GetDirectories( mounts ) )
				if ( System.IO.File.Exists( Path.Combine( dir, $"package.local.{Ident}.dll" ) ) && System.IO.File.Exists( Path.Combine( dir, path ) ) )
					return true;
		}
		catch ( Exception ) { }
		return false;
	}

	/// <summary>Per-mount caches, cleared in Shutdown. Textures: guarded by Gate. Materials: main thread only.</summary>
	internal readonly Dictionary<(string File, long PathId), Texture?> TextureCache = new();
	internal readonly Dictionary<(string File, long PathId), Material> MaterialCache = new();
	/// <summary>Unity m_TextureFormat of each decoded Texture2D (12 = DXT5, DXT5nm for normal maps). Guarded by Gate.</summary>
	internal readonly Dictionary<(string File, long PathId), int> TextureFormats = new();
	/// <summary>Decoded static-batch "Combined Mesh" data, shared by all its slices. Guarded by Gate.</summary>
	internal readonly Dictionary<(string File, long PathId), UnityMeshData> CombinedMeshCache = new();

	/// <summary>Mesh (file, path id) to the material lists of every renderer that draws it. Built on first use.</summary>
	Dictionary<(string File, long PathId), List<List<AssetPPtr>>>? _meshMaterials;

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
		{
			Log.Info( $"{Title} (app {AppId}) is not installed in Steam; mount disabled" );
			return;
		}

		_fs = context.GetFileSystem( AppId );
		IsInstalled = _fs is not null && _fs.DirectoryExists( DataFolder );
	}

	protected override Task Mount( MountContext context )
	{
		var started = System.Diagnostics.Stopwatch.StartNew();
		var fs = _fs!;

		// Index only: open every serialized file read-only and read its object table. Object data is read on demand.
		var am = new AssetsManager();
		using ( var tpk = OpenClassPackage() )
		{
			if ( tpk is null )
			{
				Log.Error( "classdata.tpk is missing from the mount assembly; can't read stripped Unity type trees" );
				return Task.CompletedTask;
			}
			am.LoadClassPackage( tpk );
		}

		var files = new List<string>();
		files.AddRange( fs.FindFile( DataFolder, "*.assets" ) );
		files.AddRange( fs.FindFile( DataFolder, "level*" ).Where( f => !f.Contains( '.' ) ) );
		files.Add( "globalgamemanagers" );
		// Unity's built-ins: Cube/Cylinder/Sphere/Quad/Plane meshes and default materials. Scenes reference them as
		// "Library/unity default resources" and "Resources/unity_builtin_extra"; PPtrs resolve by file name.

		var loaded = new List<AssetsFileInstance>();
		// Sorted so resource paths (and their _<pathId> collision suffixes) are stable between runs.
		// Built-ins go last so the game's own assets keep their plain resource paths (a game "Cube" stays models/.../cube).
		var ordered = files.Distinct( StringComparer.OrdinalIgnoreCase ).Order( StringComparer.OrdinalIgnoreCase )
			.Concat( ["Resources/unity default resources", "Resources/unity_builtin_extra"] );
		foreach ( var relative in ordered )
		{
			var path = $"{DataFolder}/{relative}";
			var name = relative.Contains( '/' ) ? relative[(relative.LastIndexOf( '/' ) + 1)..] : relative;
			Stream? stream = null;
			try
			{
				if ( !fs.FileExists( path ) ) continue;
				stream = fs.OpenRead( path );
				loaded.Add( am.LoadAssetsFile( stream, name, false ) );
				_streams.Add( stream );
			}
			catch ( Exception e )
			{
				stream?.Dispose();
				Log.Warning( $"{Title}: skipped {name}: {e.Message}" );
			}
		}

		if ( loaded.Count == 0 )
		{
			Log.Error( $"No Unity serialized files found under {DataFolder}" );
			return Task.CompletedTask;
		}

		am.LoadClassDatabaseFromPackage( loaded[0].file.Metadata.UnityVersion );
		_am = am;

		// Pass 1: mesh names, so render meshes can find the game's own collision meshes (e.g. SM_Wep_Pistol_01_Convex).
		var meshInfos = new List<(AssetsFileInstance Inst, long PathId, string Name, long Bytes)>();
		foreach ( var inst in loaded )
		{
			try
			{
				foreach ( var info in inst.file.GetAssetsOfType( AssetClassID.Mesh ) )
					meshInfos.Add( (inst, info.PathId, AssetHelper.GetAssetNameFast( inst.file, am.ClassDatabase, info ) ?? "", info.ByteSize) );
			}
			catch ( Exception e )
			{
				Log.Warning( $"{Title}: indexing meshes in {inst.name} stopped early: {e.Message}" );
			}
		}

		var collisionMeshes = new Dictionary<string, (string File, long PathId)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var m in meshInfos )
			if ( UnityCategories.CollisionBaseName( m.Name ) is { } baseName )
				collisionMeshes.TryAdd( baseName, (m.Inst.name, m.PathId) );

		int meshes = 0, hidden = 0, textures = 0;
		var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var m in meshInfos )
		{
			var category = UnityCategories.ForMesh( m.Name, m.Bytes );
			var path = UniquePath( used, $"models/{category.Folder}/{Clean( m.Name )}", ".vmdl", m.PathId );
			collisionMeshes.TryGetValue( m.Name, out var collision );
			var loader = new UnityMeshLoader( m.Inst.name, m.PathId, collision.File, collision.PathId, category.StaticCollision );
			if ( category.Hidden )
			{
				// Still loadable by path (and shown in the asset browser), just not listed in the spawn menu.
				loader.Flags |= ResourceFlags.DeveloperOnly;
				hidden++;
			}
			context.Add( ResourceType.Model, path, loader );
			meshes++;
		}

		foreach ( var inst in loaded )
		{
			try
			{
				foreach ( var info in inst.file.GetAssetsOfType( AssetClassID.Texture2D ) )
				{
					var name = AssetHelper.GetAssetNameFast( inst.file, am.ClassDatabase, info );
					var path = UniquePath( used, $"textures/{Clean( name )}", ".vtex", info.PathId );
					context.Add( ResourceType.Texture, path, new UnityTextureLoader( inst.name, info.PathId ) );
					textures++;
				}
			}
			catch ( Exception e )
			{
				Log.Warning( $"{Title}: indexing textures in {inst.name} stopped early: {e.Message}" );
			}
		}

		// Each scene in the build (level0, level1, ...) becomes a map, rebuilt from its GameObjects on load.
		var sceneNames = BuildSceneNames( am, loaded );
		var levels = 0;
		foreach ( var inst in loaded.Where( f => f.name.StartsWith( "level", StringComparison.OrdinalIgnoreCase ) ) )
		{
			if ( !int.TryParse( inst.name.AsSpan( 5 ), out var index ) ) continue;
			var sceneName = index < sceneNames.Count ? sceneNames[index] : inst.name;
			context.Add( ResourceType.Scene, UniquePath( used, $"scenes/{Clean( sceneName )}", ".scene", index ), new UnityLevelLoader( inst.name, $"{Title}: {sceneName}" ) );
			levels++;
		}

		IsMounted = true;
		Log.Info( $"{Title}: {loaded.Count} files, {meshes} meshes ({hidden} hidden from the spawn menu), {textures} textures, {levels} levels indexed in {started.ElapsedMilliseconds} ms" );
		return Task.CompletedTask;
	}

	/// <summary>
	/// Called after a Unity level is rebuilt as an s&box scene, inside the scene's build scope. A game mount can add its
	/// own gameplay components here (they ship in the mount assembly and are exposed to the game's type library).
	/// </summary>
	protected internal virtual void OnLevelBuilt( GameObject root, string levelFile ) { }

	/// <summary>Scene names from BuildSettings (globalgamemanagers), in build order; "Assets/Scenes/Lobby.unity" -> "Lobby".</summary>
	List<string> BuildSceneNames( AssetsManager am, List<AssetsFileInstance> loaded )
	{
		var names = new List<string>();
		try
		{
			var ggm = loaded.FirstOrDefault( f => f.name.Equals( "globalgamemanagers", StringComparison.OrdinalIgnoreCase ) );
			var info = ggm?.file.GetAssetsOfType( AssetClassID.BuildSettings ).FirstOrDefault();
			if ( ggm is null || info is null ) return names;
			foreach ( var scene in am.GetBaseField( ggm, info )["scenes.Array"].Children )
				names.Add( System.IO.Path.GetFileNameWithoutExtension( scene.AsString ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Title}: couldn't read scene names: {e.Message}" );
		}
		return names;
	}

	protected override void Shutdown()
	{
		lock ( Gate )
		{
			_am?.UnloadAll( true );
			_am = null;
			foreach ( var s in _streams ) s.Dispose();
			_streams.Clear();
			foreach ( var s in _resourceStreams.Values ) s.Dispose();
			_resourceStreams.Clear();
			_meshMaterials = null;
			TextureCache.Clear();
			TextureFormats.Clear();
			CombinedMeshCache.Clear();
		}
		MaterialCache.Clear();
		UnityMaterials.Reset();
	}

	/// <summary>Decode a Texture2D once per mount and share it between materials and direct spawns. Caller holds Gate.</summary>
	internal Texture? GetTexture( AssetsFileInstance inst, long pathId )
	{
		var key = (inst.name.ToLowerInvariant(), pathId);
		if ( TextureCache.TryGetValue( key, out var cached ) ) return cached;
		Texture? texture = null;
		try
		{
			var field = Assets.GetBaseField( inst, pathId );
			TextureFormats[key] = field["m_TextureFormat"].AsInt;
			texture = UnityTextures.Create( this, field, $"{Ident}/{inst.name}/{pathId}" );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Title}: texture {inst.name}:{pathId} skipped: {e.Message}" );
		}
		TextureCache[key] = texture;
		return texture;
	}

	/// <summary>
	/// Resolve a PPtr (fileId, pathId) read in <paramref name="from"/> to a loaded file. Only files this mount opened
	/// are considered, so nothing outside the mount's read-only file system is ever touched. Caller holds Gate.
	/// </summary>
	internal AssetsFileInstance? Resolve( AssetsFileInstance from, int fileId )
	{
		if ( fileId == 0 ) return from;
		var externals = from.file.Metadata.Externals;
		if ( fileId < 1 || fileId > externals.Count ) return null;
		var dep = externals[fileId - 1].PathName;
		var name = dep.Contains( '/' ) ? dep[(dep.LastIndexOf( '/' ) + 1)..] : dep;
		return Assets.Files.FirstOrDefault( f => string.Equals( f.name, name, StringComparison.OrdinalIgnoreCase ) );
	}

	internal AssetsFileInstance File( string name ) =>
		Assets.Files.FirstOrDefault( f => string.Equals( f.name, name, StringComparison.OrdinalIgnoreCase ) )
		?? throw new FileNotFoundException( name );

	/// <summary>
	/// Read a byte range of a .resS / .resource side file (streamed texture pixels, mesh vertices, audio).
	/// Caller holds <see cref="Gate"/>.
	/// </summary>
	internal byte[] ReadStreamed( string streamPath, long offset, long size )
	{
		// "archive:/CAB-xxx/CAB-xxx.resS" in bundles, plain "sharedassets0.assets.resS" in player builds.
		var fileName = streamPath.Contains( '/' ) ? streamPath[(streamPath.LastIndexOf( '/' ) + 1)..] : streamPath;
		if ( !_resourceStreams.TryGetValue( fileName, out var stream ) )
		{
			stream = _fs!.OpenRead( $"{DataFolder}/{fileName}" );
			_resourceStreams[fileName] = stream;
		}

		if ( offset < 0 || size < 0 || offset + size > stream.Length )
			throw new InvalidDataException( $"{fileName}: range {offset}+{size} is outside the file ({stream.Length})" );

		var buffer = new byte[size];
		stream.Position = offset;
		stream.ReadExactly( buffer );
		return buffer;
	}

	/// <summary>
	/// Materials for a mesh: from every MeshRenderer (via its MeshFilter) and SkinnedMeshRenderer that draws it,
	/// MeshRenderers first, preferring the first renderer whose first material has any texture (runtime-replaced
	/// placeholders such as an untextured URP "Lit" come last). Caller holds <see cref="Gate"/>.
	/// </summary>
	internal List<AssetPPtr> MaterialsFor( AssetsFileInstance meshFile, long meshPathId )
	{
		_meshMaterials ??= BuildMeshMaterialIndex();
		if ( !_meshMaterials.TryGetValue( (meshFile.name.ToLowerInvariant(), meshPathId), out var candidates ) || candidates.Count == 0 )
			return new List<AssetPPtr>();
		foreach ( var mats in candidates )
			if ( mats.Count > 0 && HasTextures( mats[0] ) ) return mats;
		return candidates[0];
	}

	bool HasTextures( AssetPPtr material )
	{
		try
		{
			var inst = Assets.Files.FirstOrDefault( f => string.Equals( f.name, material.FilePath, StringComparison.OrdinalIgnoreCase ) );
			if ( inst is null || material.PathId == 0 ) return false;
			var mat = Assets.GetBaseField( inst, material.PathId );
			return mat["m_SavedProperties"]["m_TexEnvs.Array"].Children.Any( p => p["second"]["m_Texture"]["m_PathID"].AsLong != 0 );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Title}: material {material.FilePath}:{material.PathId} unreadable: {e.Message}" );
			return false;
		}
	}

	Dictionary<(string, long), List<List<AssetPPtr>>> BuildMeshMaterialIndex()
	{
		var meshRenderers = new Dictionary<(string, long), List<List<AssetPPtr>>>();
		var skinned = new Dictionary<(string, long), List<List<AssetPPtr>>>();
		var am = Assets;

		void Add( Dictionary<(string, long), List<List<AssetPPtr>>> into, AssetsFileInstance inst, AssetPPtr meshPtr, List<AssetPPtr> mats )
		{
			var meshFile = Resolve( inst, meshPtr.FileId );
			if ( meshFile is null || meshPtr.PathId == 0 ) return;
			var key = (meshFile.name.ToLowerInvariant(), meshPtr.PathId);
			if ( !into.TryGetValue( key, out var list ) ) into[key] = list = new();
			// Store material pointers by target file name so they resolve from anywhere.
			list.Add( mats.Select( p => new AssetPPtr( Resolve( inst, p.FileId )?.name ?? "", 0, p.PathId ) ).ToList() );
		}

		static List<AssetPPtr> Materials( AssetTypeValueField renderer ) =>
			renderer["m_Materials.Array"].Children.Select( AssetPPtr.FromField ).ToList();

		foreach ( var inst in am.Files.ToArray() )
		{
			try
			{
				// GameObject path id -> MeshRenderer materials, from this file
				var renderers = new Dictionary<long, List<AssetPPtr>>();
				foreach ( var info in inst.file.GetAssetsOfType( AssetClassID.MeshRenderer ) )
				{
					var r = am.GetBaseField( inst, info );
					renderers[r["m_GameObject.m_PathID"].AsLong] = Materials( r );
				}

				foreach ( var info in inst.file.GetAssetsOfType( AssetClassID.MeshFilter ) )
				{
					var f = am.GetBaseField( inst, info );
					if ( renderers.TryGetValue( f["m_GameObject.m_PathID"].AsLong, out var mats ) )
						Add( meshRenderers, inst, AssetPPtr.FromField( f["m_Mesh"] ), mats );
				}

				foreach ( var info in inst.file.GetAssetsOfType( AssetClassID.SkinnedMeshRenderer ) )
				{
					var r = am.GetBaseField( inst, info );
					Add( skinned, inst, AssetPPtr.FromField( r["m_Mesh"] ), Materials( r ) );
				}
			}
			catch ( Exception e )
			{
				Log.Warning( $"{Title}: renderer index for {inst.name} stopped early: {e.Message}" );
			}
		}

		foreach ( var (key, list) in skinned )
		{
			if ( !meshRenderers.TryGetValue( key, out var existing ) ) meshRenderers[key] = existing = new();
			existing.AddRange( list );
		}
		return meshRenderers;
	}

	static Stream? OpenClassPackage()
	{
		var asm = Assembly.GetExecutingAssembly();
		var name = asm.GetManifestResourceNames().FirstOrDefault( n => n.EndsWith( "classdata.tpk", StringComparison.OrdinalIgnoreCase ) );
		return name is null ? null : asm.GetManifestResourceStream( name );
	}

	static string Clean( string? name )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) return "unnamed";
		var chars = name.Trim().ToLowerInvariant().Select( c => char.IsLetterOrDigit( c ) || c is '_' or '-' or '.' ? c : '_' ).ToArray();
		return new string( chars );
	}

	static string UniquePath( HashSet<string> used, string stem, string ext, long pathId )
	{
		var path = stem + ext;
		if ( used.Add( path ) ) return path;
		path = $"{stem}_{pathId}{ext}";
		used.Add( path );
		return path;
	}
}
