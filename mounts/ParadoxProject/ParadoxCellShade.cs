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
	/// Shader settings. Started from the game's CellShadeTrial_B (BandStrength 0.6, EdgeStrength 0.6, EdgeInk 0.15,
	/// EdgePixels 1, EdgeDepth 0.03, EdgeNormal 0.45, RimStrength 0.08, Saturation 1.1, BandSoftness 0.16); Dylan found
	/// that weaker than the game with thin outlines (playtest 2026-12-03), so bands, ink and rim are pushed towards
	/// CellShadeTrial_C. Distances are Unity metres (converted to inches when set).
	/// </summary>
	static readonly Dictionary<string, float> Defaults = new()
	{
		["BandStops"] = 0.6f,
		["BandSoftness"] = 0.12f,
		["BandStrength"] = 1f,
		["EmissiveCutoff"] = 1.1f,
		["Saturation"] = 1.15f,
		["EdgeStrength"] = 1f,
		["EdgeInk"] = 0.08f,
		["EdgePixels"] = 1.6f,
		["EdgeDepth"] = 0.025f,
		["EdgeNormal"] = 0.3f,
		["EdgeFadeStart"] = 18f,
		["EdgeFadeEnd"] = 45f,
		["RimStrength"] = 0.15f,
		["RimPower"] = 4f,
		["RimDistance"] = 10f,
	};

	static readonly Dictionary<string, float> Settings = new( Defaults );

	/// <summary>Allowed range per setting, so a typo can't blank the screen (BandStops 0 divides by zero).</summary>
	static (float Min, float Max) Range( string key ) => key switch
	{
		"BandStops" => (0.1f, 3f),
		"BandSoftness" => (0.01f, 0.5f),
		"EmissiveCutoff" => (0.1f, 20f),
		"Saturation" => (0f, 3f),
		"EdgePixels" => (0.5f, 6f),
		"EdgeDepth" => (0.001f, 1f),
		"EdgeNormal" => (0.01f, 2f),
		"EdgeFadeStart" or "EdgeFadeEnd" or "RimDistance" => (0f, 1000f),
		"RimPower" => (0.5f, 16f),
		_ => (0f, 1f), // strengths and ink darkness
	};

	[ConCmd( "paradox_cellshade_set", Help = "Paradox Project: set a cel shading value, e.g. paradox_cellshade_set EdgePixels 2; no arguments lists them; 'reset' restores the defaults" )]
	public static void Set( string name = "", float value = 0 )
	{
		if ( name.Equals( "reset", StringComparison.OrdinalIgnoreCase ) )
		{
			foreach ( var (k, v) in Defaults ) Settings[k] = v;
			CelLog.Info( "Paradox cel shading: defaults restored" );
			return;
		}
		var key = Settings.Keys.FirstOrDefault( k => k.Equals( name, StringComparison.OrdinalIgnoreCase ) );
		if ( key is null )
		{
			CelLog.Info( "Paradox cel shading: " + string.Join( ", ", Settings.Select( kv => $"{kv.Key} {kv.Value:0.###}" ) ) );
			return;
		}
		if ( !float.IsFinite( value ) ) { CelLog.Warning( $"Paradox cel shading: {key} needs a number" ); return; }
		var (min, max) = Range( key );
		value = Math.Clamp( value, min, max );
		Settings[key] = value;
		// The ink fade needs start below end.
		if ( key == "EdgeFadeStart" && Settings["EdgeFadeEnd"] <= value ) Settings["EdgeFadeEnd"] = value + 1;
		if ( key == "EdgeFadeEnd" && Settings["EdgeFadeStart"] >= value ) Settings["EdgeFadeStart"] = Math.Max( 0, value - 1 );
		CelLog.Info( $"Paradox cel shading: {key} = {value:0.###}" + (value == min || value == max ? $" (allowed {min}..{max})" : "") );
	}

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

		foreach ( var (name, value) in Settings )
			Attributes.Set( name, name is "EdgeFadeStart" or "EdgeFadeEnd" or "RimDistance" ? value * Metre : value );

		Blit( BlitMode.WithBackbuffer( _material, Stage.AfterOpaque, 100, false ), "ParadoxCellShade" );
	}
}

/// <summary>
/// Keeps a <see cref="ParadoxCellShade"/> on the scene's main camera (other cameras get none) while the level
/// exists, and removes the one it added when the level goes, in case the camera outlives it.
/// </summary>
// IUpdateSubscriber: s&box only calls OnUpdate on components carrying this marker, which its code generator adds and
// a dotnet-built mount doesn't get (see EchoDirector). Without it OnStart ran but the pass never reached the camera.
public sealed class ParadoxCellShadeAttach : Component, Sandbox.Internal.IUpdateSubscriber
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
