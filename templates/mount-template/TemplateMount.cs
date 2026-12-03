using Sandbox;
using Sandbox.Mounting;

namespace Sandbox.Mounting.Template;

/// <summary>
/// Template mount. Reads the player's own Steam install in place; nothing is copied or redistributed.
/// Rename Ident/Title/AppId, then replace the example loader.
/// </summary>
public class TemplateMount : BaseGameMount
{
	public override string Ident => "template";      // lowercase, unique: mount://template/...
	public override string Title => "Template Game";

	const long AppId = 0;                             // Steam app id
	public override long? SteamAppId => AppId;

	BaseFileSystem? _fs;

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
		{
			Log.Info( $"{Title} (app {AppId}) is not installed in Steam; mount disabled" );
			return;
		}
		_fs = context.GetFileSystem( AppId );         // read-only view of the install folder
		IsInstalled = _fs is not null;
	}

	// Not async: MountContext is a ref struct. Register synchronously.
	protected override Task Mount( MountContext context )
	{
		// Read archive indexes only. Never extract. Register one loader per asset path.
		// context.Add( ResourceType.Texture, "textures/example.vtex", new ExampleTextureLoader( "path/in/archive" ) );

		IsMounted = true;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		// Close any open archive streams here.
		_fs = null;
	}

	internal BaseFileSystem Files => _fs ?? throw new InvalidOperationException( "Not mounted" );
}

/// <summary>
/// Example: turns one small raw RGBA8 file into a texture. Replace with the real decoder.
/// ReadAllBytes loads the whole file into memory: fine for small loose files only.
/// Archives must use Host.Files.OpenRead( path ) and seek to the entry.
/// </summary>
public class ExampleTextureLoader : ResourceLoader<TemplateMount>
{
	readonly string _source;
	public ExampleTextureLoader( string source ) => _source = source;

	protected override object Load()
	{
		var bytes = Host.Files.ReadAllBytes( _source ).ToArray();
		const int w = 256, h = 256;                   // from the real header
		return Texture.Create( w, h ).WithData( bytes ).Finish();
	}
}
