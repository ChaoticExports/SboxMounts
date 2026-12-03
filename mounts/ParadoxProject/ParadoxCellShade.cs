using Sandbox;
using Sandbox.Rendering;
using SboxMounts.Unity;

namespace SboxMounts.ParadoxProject;

/// <summary>
/// The Paradox Project's cel look. In the game it isn't a material shader: it's a URP full-screen pass ("Cell Shade
/// Trial" on PC_Renderer, material CellShadeTrial_B) that bands the lit image, inks depth and normal edges and adds a
/// rim, before transparents. This draws the port of it (Shaders/paradox_cellshade.shader) after the opaque pass with
/// CellShadeTrial_B's settings. A post process only runs on a camera's GameObject or inside a volume (one sitting
/// loose in the level never rendered, playtest 2026-12-03), so the level gets an <see cref="ParadoxCellShadeAttach"/> that puts the
/// pass on the scene's main camera only, including a camera that appears later, and takes it off again
/// with the level. <c>paradox_cellshade 0</c> turns it off.
/// </summary>
public sealed class ParadoxCellShade : BasePostProcess<ParadoxCellShade>
{
	const string ShaderPath = "shaders/paradox_cellshade.shader";
	const float Metre = 39.37f;

	static readonly Sandbox.Diagnostics.Logger CelLog = new( "paradoxproject" );
	static bool _enabled = true;
	static bool _logged;
	static Material? _material;

	[ConCmd( "paradox_cellshade", Help = "Paradox Project: cel shading screen pass on (1) or off (0)" )]
	public static void Toggle( int on )
	{
		_enabled = on != 0;
		CelLog.Info( $"Paradox cel shading {(_enabled ? "on" : "off")}" );
		// Also nudge the level's attacher (if this is a Paradox level with the shader deployed).
		if ( _enabled )
			foreach ( var attach in Game.ActiveScene?.GetAllComponents<ParadoxCellShadeAttach>() ?? [] )
				attach.Ensure( "paradox_cellshade" );
	}

	internal static void Info( string message ) => CelLog.Info( message );

	/// <summary>
	/// Adds the pass to a built Paradox level, if the compiled shader is deployed in the mount's Assets\shaders.
	/// Without that check a missing shader would still give a material (Material.FromShader never returns null) and
	/// the blit would cover every camera with the error shader.
	/// </summary>
	public static void AddTo( GameObject root, UnityGameMount host )
	{
		_material = null;
		_logged = false;
		if ( !host.MountFileExists( $"Assets/{ShaderPath}_c" ) )
		{
			CelLog.Warning( $"The Paradox Project: {ShaderPath} isn't deployed (run tools/compile-shaders.ps1); no cel shading" );
			return;
		}

		var go = root.Scene.CreateObject( true );
		go.Name = "Cel Shading";
		go.Parent = root;
		go.AddComponent<ParadoxCellShadeAttach>();
		CelLog.Info( "The Paradox Project: cel shading attacher added to the level" );
	}

	public override void Render()
	{
		if ( !_enabled ) return;

		_material ??= Material.FromShader( ShaderPath );
		if ( _material is null ) return;
		if ( !_logged )
		{
			_logged = true;
			CelLog.Info( $"The Paradox Project: cel shading pass running ({ShaderPath})" );
		}

		// CellShadeTrial_B.mat. Distances are Unity metres converted to inches.
		Attributes.Set( "BandStops", 0.6f );
		Attributes.Set( "BandSoftness", 0.16f );
		Attributes.Set( "BandStrength", 0.6f );
		Attributes.Set( "EmissiveCutoff", 1.1f );
		Attributes.Set( "Saturation", 1.1f );
		Attributes.Set( "EdgeStrength", 0.6f );
		Attributes.Set( "EdgeInk", 0.15f );
		Attributes.Set( "EdgePixels", 1f );
		Attributes.Set( "EdgeDepth", 0.03f );
		Attributes.Set( "EdgeNormal", 0.45f );
		Attributes.Set( "EdgeFadeStart", 18f * Metre );
		Attributes.Set( "EdgeFadeEnd", 45f * Metre );
		Attributes.Set( "RimStrength", 0.08f );
		Attributes.Set( "RimPower", 4f );
		Attributes.Set( "RimDistance", 10f * Metre );

		Blit( BlitMode.WithBackbuffer( _material, Stage.AfterOpaque, 100, false ), "ParadoxCellShade" );
	}
}

/// <summary>
/// Keeps a <see cref="ParadoxCellShade"/> on the scene's main camera (other cameras get none) while the level
/// exists, and removes the one it added when the level goes, in case the camera outlives it.
/// </summary>
public sealed class ParadoxCellShadeAttach : Component
{
	ParadoxCellShade? _added;

	protected override void OnStart() => ParadoxCellShade.Info( $"The Paradox Project: cel shading attacher running in '{Scene?.Name}'" );

	bool _reported;

	protected override void OnUpdate() => Ensure( "level" );

	/// <summary>Puts a pass on the main camera if it has none. Logs once what it found when it can't.</summary>
	internal void Ensure( string by )
	{
		var camera = Scene.Camera;
		if ( !camera.IsValid() ) camera = Game.ActiveScene?.Camera;
		var existing = camera.IsValid() ? camera.GameObject.Components.Get<ParadoxCellShade>( true ) : null;
		if ( !camera.IsValid() || existing is not null )
		{
			if ( !_reported )
			{
				_reported = true;
				ParadoxCellShade.Info( $"The Paradox Project: cel shading not added ({by}): camera {(camera.IsValid() ? camera.GameObject.Name : "none")}, existing pass {(existing is null ? "none" : $"enabled {existing.Enabled}")}" );
			}
			return;
		}
		_added = camera.GameObject.Components.Create<ParadoxCellShade>();
		ParadoxCellShade.Info( $"The Paradox Project: cel shading added to camera '{camera.GameObject.Name}' ({by})" );
	}

	protected override void OnDestroy()
	{
		if ( _added.IsValid() ) _added.Destroy();
		_added = null;
	}
}
