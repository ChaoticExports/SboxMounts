using Sandbox;

namespace SboxMounts.ParadoxProject.Echo;

/// <summary>
/// The Paradox echo loop, rebuilt for s&box from the game's TimelineInstance / PerformanceRecorder / EchoActor:
/// a cycle runs for <see cref="CycleSeconds"/> while the local player is taped. When it ends (timer, F4, or
/// paradox_endcycle) the tape joins the catalog, the player goes back to where the timeline started, and every
/// earlier run replays as an echo from clock 0, all at once. Collapse (F10, or paradox_collapse) wipes the catalog
/// and returns to Cycle 1.
///
/// Echoes redo the taped weapon switches and shots with real weapons, and the props the player spawned. Each cycle
/// the world goes back to how it was when the timeline started: props spawned since are removed, props that were
/// there are put back (re-created if destroyed). Single player.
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

	// World reset: the removable props present when the timeline started, with a disabled copy to re-create each.
	readonly List<(GameObject Live, Transform At, GameObject Template)> _worldSnapshot = new();
	// Props already accounted for (snapshot, or spawned by an echo), so they aren't taped as the player's spawns.
	readonly HashSet<GameObject> _knownProps = new();
	readonly Dictionary<EchoTape, int> _spawnCursor = new();
	float _nextPropScan;
	string? _lastWeapon;
	bool _hadWeapon;
	EchoWeaponHook? _hook;
	BaseInventoryComponent? _playerInventory;
	const string RemovableTag = "removable"; // what the Sandbox spawners tag player-spawned props with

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
			if ( player is not null )
			{
				_hook = player.GameObject.Components.GetOrCreate<EchoWeaponHook>();
				_hook.Director = this;
				_playerInventory = player.GameObject.Components.Get<BaseInventoryComponent>( FindMode.EverythingInSelfAndDescendants )
					?? player.GameObject.Root.Components.Get<BaseInventoryComponent>( FindMode.EverythingInSelfAndDescendants );
			}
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
			SnapshotWorld();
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

		TapeWeapon( player );
		if ( Clock >= _nextPropScan )
		{
			TapeSpawns();
			_nextPropScan = Clock + 0.1f;
		}

		Clock += Time.Delta;

		foreach ( var echo in _echoes )
			echo.Apply( Clock );
		ReplaySpawns();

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
			while ( _catalog.Count > MaxEchoes ) { _catalog[0].Dispose(); _catalog.RemoveAt( 0 ); }
		}
		else _recording?.Dispose();
		_recording = null;
		Cycle++;
		BeginCycle();
	}

	/// <summary>Collapse the timeline: forget every echo and start over at Cycle 1.</summary>
	public void Collapse()
	{
		EchoLog.Info( "Collapse Timeline" );
		foreach ( var tape in _catalog ) tape.Dispose();
		_catalog.Clear();
		_recording?.Dispose();
		_recording = null;
		Cycle = 1;
		BeginCycle();
	}

	void BeginCycle()
	{
		Clock = 0;
		_nextSample = 0;
		_recording = new EchoTape { Cycle = Cycle };
		_lastWeapon = null;
		_hadWeapon = false;
		_nextPropScan = 0;
		_spawnCursor.Clear();
		ResetWorld();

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

		foreach ( var tape in _catalog )
		{
			// Created in the director's own scene and parented to it, so they go away with it.
			var go = Scene.CreateObject( true );
			go.Name = $"Echo (cycle {tape.Cycle})";
			go.Parent = GameObject;
			var echo = go.AddComponent<EchoGhost>();
			echo.Tape = tape;
			echo.Setup( player?.Renderer );
			echo.Apply( 0 );
			_echoes.Add( echo );
		}
	}

	protected override void OnDestroy()
	{
		if ( _hook.IsValid() ) _hook!.Destroy();
		foreach ( var echo in _echoes )
			if ( echo.IsValid() ) echo.GameObject.Destroy();
		_echoes.Clear();
		foreach ( var tape in _catalog ) tape.Dispose();
		_recording?.Dispose();
		foreach ( var (_, _, template) in _worldSnapshot )
			if ( template.IsValid() ) template.Destroy();
	}

	// ---- Taping actions ----

	/// <summary>Called by <see cref="EchoWeaponHook"/> when the player's weapon fires.</summary>
	internal void TapeShot( bool secondary, Ray aim ) =>
		AddAction( new EchoTape.TapedAction( Clock, secondary ? EchoTape.ActionKind.Secondary : EchoTape.ActionKind.Primary, Aim: aim ) );

	void AddAction( EchoTape.TapedAction action )
	{
		if ( _recording is null ) return;
		// Keep the list in time order even if an event lands mid-frame.
		if ( _recording.Actions.Count > 0 && _recording.Actions[^1].Time > action.Time )
			action = action with { Time = _recording.Actions[^1].Time };
		_recording.Actions.Add( action );
	}

	/// <summary>Tape weapon switches by watching what the player holds (the first frame tapes what they start with).</summary>
	void TapeWeapon( PlayerController player )
	{
		var active = _playerInventory.IsValid() ? _playerInventory!.ActiveItem : null;
		// Tools count as empty hands: echoes don't carry them.
		var source = active.IsValid() && active is BaseCombatWeapon w && !EchoGhost.IsTool( w ) ? EchoGhost.SourceOf( active.GameObject ) : null;
		var holding = source is not null;

		if ( holding && source != _lastWeapon )
			AddAction( new EchoTape.TapedAction( Clock, EchoTape.ActionKind.Equip, Prefab: source ) );
		else if ( !holding && _hadWeapon )
			AddAction( new EchoTape.TapedAction( Clock, EchoTape.ActionKind.Holster ) );

		_lastWeapon = source;
		_hadWeapon = holding;
	}

	/// <summary>Removable props the Sandbox spawners make (root objects tagged "removable" with a Prop).</summary>
	IEnumerable<GameObject> RemovableProps() => Scene.GetAllComponents<Prop>()
		.Select( p => p.GameObject.Root )
		.Where( g => g.IsValid() && g != GameObject && g.Tags.Has( RemovableTag ) )
		.Distinct();

	/// <summary>Tape every new removable prop as the player's spawn, with a disabled copy to re-create it from.</summary>
	void TapeSpawns()
	{
		foreach ( var go in RemovableProps().ToList() )
		{
			if ( !_knownProps.Add( go ) ) continue;
			var template = Template( go );
			if ( template is null ) continue;
			AddAction( new EchoTape.TapedAction( Clock, EchoTape.ActionKind.Spawn, Template: template, At: go.WorldTransform ) );
			EchoLog.Info( $"Taped spawn of '{go.Name}' at {Clock:0.0}s" );
		}
	}

	/// <summary>Echoes spawn what their run spawned, at the same moment and place.</summary>
	void ReplaySpawns()
	{
		foreach ( var tape in _catalog )
		{
			_spawnCursor.TryGetValue( tape, out var i );
			for ( ; i < tape.Actions.Count && tape.Actions[i].Time <= Clock; i++ )
			{
				var a = tape.Actions[i];
				if ( a.Kind != EchoTape.ActionKind.Spawn || !a.Template.IsValid() ) continue;
				if ( Restore( a.Template!, a.At ) is { } go ) _knownProps.Add( go );
			}
			_spawnCursor[tape] = i;
		}
	}

	GameObject? Template( GameObject go )
	{
		try
		{
			var template = go.Clone( new CloneConfig { StartEnabled = false, Transform = go.WorldTransform, Parent = GameObject, Name = go.Name } );
			return template;
		}
		catch ( Exception e ) { EchoLog.Warning( $"Couldn't copy '{go.Name}': {e.Message}" ); return null; }
	}

	GameObject? Restore( GameObject template, Transform at )
	{
		try
		{
			var go = template.Clone( new CloneConfig { StartEnabled = false, Transform = at, Name = template.Name } );
			go.Parent = null;
			go.WorldTransform = at;
			go.Enabled = true;
			try { go.NetworkSpawn(); }
			catch ( Exception e ) { EchoLog.Trace( $"'{go.Name}' stays local (NetworkSpawn: {e.Message})" ); }
			return go;
		}
		catch ( Exception e ) { EchoLog.Warning( $"Couldn't re-create '{template.Name}': {e.Message}" ); return null; }
	}

	// ---- World reset ----

	/// <summary>Remember the removable props as the timeline starts.</summary>
	void SnapshotWorld()
	{
		foreach ( var (_, _, template) in _worldSnapshot )
			if ( template.IsValid() ) template.Destroy();
		_worldSnapshot.Clear();
		foreach ( var go in RemovableProps().ToList() )
			if ( Template( go ) is { } template ) _worldSnapshot.Add( (go, go.WorldTransform, template) );
		EchoLog.Info( $"Timeline start: {_worldSnapshot.Count} props in the world snapshot" );
	}

	/// <summary>Put the world back as the timeline started: drop props spawned since, return or re-create the rest.</summary>
	void ResetWorld()
	{
		var keep = new HashSet<GameObject>();
		for ( int i = 0; i < _worldSnapshot.Count; i++ )
		{
			var (live, at, template) = _worldSnapshot[i];
			if ( !live.IsValid() )
			{
				if ( template.IsValid() && Restore( template, at ) is { } again ) live = again;
				else continue;
				_worldSnapshot[i] = (live, at, template);
			}
			else
			{
				live.WorldTransform = at;
				foreach ( var rb in live.Components.GetAll<Rigidbody>( FindMode.EverythingInSelfAndDescendants ) )
				{
					rb.Velocity = Vector3.Zero;
					rb.AngularVelocity = Vector3.Zero;
				}
			}
			keep.Add( live );
		}

		var removed = 0;
		foreach ( var go in RemovableProps().ToList() )
			if ( !keep.Contains( go ) ) { go.Destroy(); removed++; }

		_knownProps.Clear();
		_knownProps.UnionWith( keep );
		if ( removed > 0 ) EchoLog.Info( $"World reset: removed {removed} spawned props" );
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
