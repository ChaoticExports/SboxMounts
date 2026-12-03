using Sandbox;

namespace SboxMounts.ParadoxProject.Echo;

/// <summary>
/// The Paradox echo loop, rebuilt for s&box from the game's TimelineInstance / PerformanceRecorder / EchoActor:
/// a cycle runs for <see cref="CycleSeconds"/> while the local player is taped. When it ends (timer, F4, or
/// paradox_endcycle) the tape joins the catalog, the player goes back to where the timeline started, and every
/// earlier run replays as an echo from clock 0, all at once. Collapse (F10, or paradox_collapse) wipes the catalog
/// and returns to Cycle 1.
///
/// Single player, movement only for now: taped interactions (pickups, buttons, shooting) and world reset come next.
/// Added to every Paradox level by the mount; paradox_echo adds it to any other map.
/// </summary>
// IUpdateSubscriber: s&box only calls OnUpdate on components carrying this marker. Its code generator adds it to
// game code; a mount DLL built with plain dotnet has to declare it itself.
public sealed class EchoDirector : Component, Sandbox.Internal.IUpdateSubscriber
{
	/// <summary>Cycle length; the shipped game uses 300 s.</summary>
	[Property] public float CycleSeconds { get; set; } = 300f;

	/// <summary>Taping rate. 20 Hz is plenty for interpolated replay.</summary>
	[Property] public float SamplesPerSecond { get; set; } = 20f;

	/// <summary>Oldest echoes drop off past this many, to keep the replay cheap.</summary>
	[Property] public int MaxEchoes { get; set; } = 16;

	public int Cycle { get; private set; } = 1;
	public float Clock { get; private set; }
	public IReadOnlyList<EchoTape> Catalog => _catalog;

	readonly List<EchoTape> _catalog = new();
	readonly List<EchoGhost> _echoes = new();
	EchoTape _recording;
	float _nextSample;
	Transform? _timelineStart;
	Angles _startLook;

	/// <summary>
	/// Keys free in game and in the editor: F6 is s&box's video-record key, F9 is the editor's scene.compile shortcut
	/// (F1/F2/F11 are bound too, F7/F8/F3 are editor shortcuts), so the loop uses F4 / F10.
	/// </summary>
	public const string EndCycleKey = "F4", CollapseKey = "F10";

	internal static readonly Sandbox.Diagnostics.Logger EchoLog = new( "ParadoxEcho" );
	bool _loggedFirstUpdate, _loggedNoCamera;
	PlayerController? _lastPlayer;

	protected override void OnStart() => EchoLog.Info( $"Echo director started in '{Scene?.Name}' (proxy={IsProxy})" );

	protected override void OnUpdate()
	{
		if ( !_loggedFirstUpdate )
		{
			_loggedFirstUpdate = true;
			EchoLog.Info( $"Echo director first update: proxy={IsProxy}, camera={(Scene.Camera.IsValid() ? Scene.Camera.GameObject.Name : "none")}, controllers={Scene.GetAllComponents<PlayerController>().Count()}" );
		}
		if ( IsProxy ) return;

		var player = FindPlayer();
		if ( player != _lastPlayer )
		{
			_lastPlayer = player;
			EchoLog.Info( player is null ? "Echo director: no local player" : $"Echo director: taping player '{player.GameObject.Name}'" );
		}
		if ( player is null )
		{
			DrawHud( "Waiting for a player..." );
			return;
		}

		if ( _timelineStart is null )
		{
			_timelineStart = player.WorldTransform;
			_startLook = player.EyeAngles;
			BeginCycle();
		}

		if ( Input.Keyboard.Pressed( EndCycleKey ) ) EndCycle();
		else if ( Input.Keyboard.Pressed( CollapseKey ) ) Collapse();
		else Tick( player );

		// Every frame, cycle change or not: the HUD command list is rebuilt each frame.
		DrawHud( null );
	}

	void Tick( PlayerController player )
	{
		// Sample before advancing so every tape starts at t = 0.
		if ( Clock >= _nextSample )
		{
			// The controller root stays unrotated; facing lives in the eye angles (and the body renderer).
			_recording.Samples.Add( new EchoTape.Sample(
				Clock, player.WorldPosition, player.EyeAngles.yaw, player.EyeAngles,
				player.Velocity, player.IsOnGround, player.IsDucking ) );
			_nextSample = Clock + 1f / Math.Max( SamplesPerSecond, 1f );
		}

		Clock += Time.Delta;

		foreach ( var echo in _echoes )
			echo.Apply( Clock );

		if ( Clock >= CycleSeconds )
			EndCycle();
	}

	/// <summary>Finish this cycle: keep the tape, reset to the timeline start, replay every run so far.</summary>
	public void EndCycle()
	{
		EchoLog.Info( $"End Cycle {Cycle}: {_recording?.Samples.Count ?? 0} samples, {_catalog.Count} echoes in catalog" );
		if ( _recording is not null && _recording.Samples.Count > 1 )
		{
			_catalog.Add( _recording );
			while ( _catalog.Count > MaxEchoes ) _catalog.RemoveAt( 0 );
		}
		Cycle++;
		BeginCycle();
	}

	/// <summary>Collapse the timeline: forget every echo and start over at Cycle 1.</summary>
	public void Collapse()
	{
		EchoLog.Info( "Collapse Timeline" );
		_catalog.Clear();
		Cycle = 1;
		BeginCycle();
	}

	void BeginCycle()
	{
		Clock = 0;
		_nextSample = 0;
		_recording = new EchoTape { Cycle = Cycle };

		var player = FindPlayer();
		if ( player is not null && _timelineStart is { } start )
		{
			// Teleport the body and kill its momentum; facing is the eye angles (the root stays unrotated).
			player.WorldPosition = start.Position;
			if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
			player.IsDucking = false;
			player.EyeAngles = _startLook;
		}

		foreach ( var echo in _echoes )
			if ( echo.IsValid() ) echo.GameObject.Destroy();
		_echoes.Clear();

		if ( _catalog.Count == 0 ) return;

		var (body, clothing) = Appearance( player );
		foreach ( var tape in _catalog )
		{
			// Created in the director's own scene and parented to it, so they go away with it.
			var go = Scene.CreateObject( true );
			go.Name = $"Echo (cycle {tape.Cycle})";
			go.Parent = GameObject;
			var echo = go.AddComponent<EchoGhost>();
			echo.Tape = tape;
			echo.Setup( body, clothing );
			echo.Apply( 0 );
			_echoes.Add( echo );
		}
	}

	protected override void OnDestroy()
	{
		foreach ( var echo in _echoes )
			if ( echo.IsValid() ) echo.GameObject.Destroy();
		_echoes.Clear();
	}

	/// <summary>Echoes wear the player's own body and clothing; the citizen if there's no body to copy.</summary>
	static (Model Body, List<Model> Clothing) Appearance( PlayerController player )
	{
		var renderer = player?.Renderer;
		var body = renderer?.Model ?? Model.Load( "models/citizen/citizen.vmdl" );
		var clothing = new List<Model>();
		if ( renderer.IsValid() )
		{
			foreach ( var r in renderer.GameObject.Components.GetAll<SkinnedModelRenderer>( FindMode.InDescendants ) )
				if ( r != renderer && r.Model is not null ) clothing.Add( r.Model );
		}
		return (body, clothing);
	}

	PlayerController FindPlayer() =>
		Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => p.IsValid() && !p.IsProxy && p.Enabled );

	void DrawHud( string? message )
	{
		var camera = Scene.Camera;
		if ( !camera.IsValid() )
		{
			if ( !_loggedNoCamera ) { _loggedNoCamera = true; EchoLog.Warning( "Echo director: no scene camera to draw the HUD on" ); }
			return;
		}
		var hud = camera.Hud;
		var center = new Vector2( Screen.Width * 0.5f, 24 );

		if ( message is not null )
		{
			hud.DrawText( message, 22, Color.White, center, TextFlag.CenterTop );
			return;
		}

		var left = Math.Max( 0, CycleSeconds - Clock );
		var urgent = left <= 30;
		var time = $"{(int)left / 60}:{(int)left % 60:00}";
		var color = urgent ? new Color( 1f, 0.35f, 0.3f ) : Color.White;
		hud.DrawText( $"CYCLE {Cycle}    {time}    ECHOES {_echoes.Count}", 30, color, center, TextFlag.CenterTop );
		hud.DrawText( $"{EndCycleKey}  End Cycle      {CollapseKey}  Collapse Timeline", 16, Color.White.WithAlpha( 0.7f ), center + new Vector2( 0, 40 ), TextFlag.CenterTop );
	}

	[ConCmd( "paradox_echo", Help = "Start the Paradox echo loop on the current map" )]
	public static void StartOnThisMap()
	{
		var scene = Game.ActiveScene;
		if ( scene is null ) return;
		if ( scene.GetAllComponents<EchoDirector>().Any() ) { EchoLog.Info( "The echo loop is already running here." ); return; }
		var go = scene.CreateObject( true );
		go.Name = "Echo Director";
		go.AddComponent<EchoDirector>();
	}

	[ConCmd( "paradox_endcycle", Help = "End the current cycle; your run becomes an echo" )]
	public static void EndCycleCommand() => Game.ActiveScene?.GetAllComponents<EchoDirector>().FirstOrDefault()?.EndCycle();

	[ConCmd( "paradox_collapse", Help = "Collapse the timeline: clear all echoes and return to Cycle 1" )]
	public static void CollapseCommand() => Game.ActiveScene?.GetAllComponents<EchoDirector>().FirstOrDefault()?.Collapse();
}
