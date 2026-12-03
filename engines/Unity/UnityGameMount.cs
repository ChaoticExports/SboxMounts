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

	/// <summary>Per-mount caches, cleared in Shutdown. Textures: guarded by Gate. Materials: main thread only.</summary>
	internal readonly Dictionary<(string File, long PathId), Texture?> TextureCache = new();
	internal readonly Dictionary<(string File, long PathId), Material> MaterialCache = new();

	/// <summary>Mesh path id (per file) to the materials of the first MeshRenderer that draws it. Built on first use.</summary>
	Dictionary<(string File, long PathId), List<AssetPPtr>>? _meshMaterials;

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

		var loaded = new List<AssetsFileInstance>();
		// Sorted so resource paths (and their _<pathId> collision suffixes) are stable between runs.
		foreach ( var name in files.Distinct( StringComparer.OrdinalIgnoreCase ).Order( StringComparer.OrdinalIgnoreCase ) )
		{
			var path = $"{DataFolder}/{name}";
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

		int meshes = 0, textures = 0;
		var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var inst in loaded )
		{
			try
			{
				foreach ( var info in inst.file.GetAssetsOfType( AssetClassID.Mesh ) )
				{
					var name = AssetHelper.GetAssetNameFast( inst.file, am.ClassDatabase, info );
					var path = UniquePath( used, $"models/{Clean( name )}", ".vmdl", info.PathId );
					context.Add( ResourceType.Model, path, new UnityMeshLoader( inst.name, info.PathId ) );
					meshes++;
				}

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
				Log.Warning( $"{Title}: indexing {inst.name} stopped early: {e.Message}" );
			}
		}

		IsMounted = true;
		Log.Info( $"{Title}: {loaded.Count} files, {meshes} meshes, {textures} textures indexed in {started.ElapsedMilliseconds} ms" );
		return Task.CompletedTask;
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
		}
		MaterialCache.Clear();
	}

	/// <summary>Decode a Texture2D once per mount and share it between materials and direct spawns. Caller holds Gate.</summary>
	internal Texture? GetTexture( AssetsFileInstance inst, long pathId, bool normalMap = false )
	{
		var key = (inst.name.ToLowerInvariant(), pathId);
		if ( TextureCache.TryGetValue( key, out var cached ) ) return cached;
		Texture? texture = null;
		try
		{
			var field = Assets.GetBaseField( inst, pathId );
			texture = UnityTextures.Create( this, field, $"{Ident}/{inst.name}/{pathId}", normalMap );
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

	/// <summary>Materials of the first MeshRenderer whose MeshFilter uses this mesh. Caller holds <see cref="Gate"/>.</summary>
	internal List<AssetPPtr> MaterialsFor( AssetsFileInstance meshFile, long meshPathId )
	{
		_meshMaterials ??= BuildMeshMaterialIndex();
		return _meshMaterials.TryGetValue( (meshFile.name.ToLowerInvariant(), meshPathId), out var list ) ? list : new List<AssetPPtr>();
	}

	Dictionary<(string, long), List<AssetPPtr>> BuildMeshMaterialIndex()
	{
		var result = new Dictionary<(string, long), List<AssetPPtr>>();
		var am = Assets;
		foreach ( var inst in am.Files.ToArray() )
		{
			// GameObject path id -> renderer materials, from this file
			var renderers = new Dictionary<long, List<AssetPPtr>>();
			foreach ( var info in inst.file.GetAssetsOfType( AssetClassID.MeshRenderer ) )
			{
				var r = am.GetBaseField( inst, info );
				var mats = new List<AssetPPtr>();
				foreach ( var m in r["m_Materials.Array"].Children )
					mats.Add( AssetPPtr.FromField( m ) );
				renderers[r["m_GameObject.m_PathID"].AsLong] = mats;
			}

			foreach ( var info in inst.file.GetAssetsOfType( AssetClassID.MeshFilter ) )
			{
				var f = am.GetBaseField( inst, info );
				if ( !renderers.TryGetValue( f["m_GameObject.m_PathID"].AsLong, out var mats ) ) continue;
				var meshPtr = AssetPPtr.FromField( f["m_Mesh"] );
				var meshFile = Resolve( inst, meshPtr.FileId );
				if ( meshFile is null || meshPtr.PathId == 0 ) continue;
				var key = (meshFile.name.ToLowerInvariant(), meshPtr.PathId);
				// Store material pointers by target file name so they resolve from anywhere.
				result.TryAdd( key, mats.Select( p => new AssetPPtr( Resolve( inst, p.FileId )?.name ?? "", 0, p.PathId ) ).ToList() );
			}
		}
		return result;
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
