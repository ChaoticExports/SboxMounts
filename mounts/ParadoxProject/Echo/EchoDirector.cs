using Sandbox;
using Sandbox.Npcs;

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
/// there are put back (re-created if destroyed), decals and debris are cleared, and the player gets back the health and
/// loadout they started with. Echoes also undo their spawns and carry/throw props as the run did. Single player.
/// Added to every Paradox level by the mount; paradox_echo adds it to any other map.
/// </summary>
// IUpdateSubscriber: s&box only calls OnUpdate on components carrying this marker. Its code generator adds it to
// game code; a mount DLL built with plain dotnet has to declare it itself.
public sealed class EchoDirector : Component, Sandbox.Internal.IUpdateSubscriber, Component.IDamageable.IEvents
{
	/// <summary>Cycle length; the shipped game uses 300 s.</summary>
	[Property] public float CycleSeconds { get; set; } = 300f;

	/// <summary>Taping rate. 20 Hz is plenty for interpolated replay.</summary>
	[Property] public float SamplesPerSecond { get; set; } = 20f;

	/// <summary>Oldest echoes drop off past this many, to keep the replay cheap.</summary>
	[Property] public int MaxEchoes { get; set; } = 16;

	/// <summary>
	/// The spawn room, in world space. As in the game (SafeRoomZone), taping starts when the player's feet + 0.9 m leave
	/// it; in Cycle 1 with no echoes the clock also waits for that. Echoes appear at the moment their run left. Null: tape
	/// from the start.
	/// </summary>
	[Property] public BBox? SafeRoom { get; set; }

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
	bool _taping;
	EchoPlayerState.Snapshot? _playerSnapshot;
	// Decals and root objects that existed when the timeline started; anything newer of those kinds is cleared each cycle.
	readonly HashSet<GameObject> _baselineDecals = new(), _baselineRoots = new();
	// This run's spawns (live object -> index), and each echo's re-created copies (index -> object).
	// The tape is the run that spawned it: a run that ended in death keeps taping what happens to its spawns.
	readonly Dictionary<GameObject, (EchoTape Tape, int Index)> _tapedSpawns = new();
	// Runs of this cycle that ended with the player's death, committed with the current one at End Cycle.
	readonly List<EchoTape> _deadRuns = new();
	(string Players, string Npcs)? _corpseSettings;
	// Taped spawns that died (an NPC killed, a prop broken) rather than being undone or removed.
	readonly HashSet<GameObject> _diedSpawns = new();
	int _spawnCount;
	readonly Dictionary<EchoTape, Dictionary<int, GameObject>> _echoCopies = new();
	EchoTape.Hold? _hold;
	GameObject? _holdTarget;
	Vector3 _heldVelocity, _heldAngularVelocity; // last seen while held: the release is only noticed a sample later
	readonly HashSet<EchoTape.Hold> _released = new();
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
			// The taped player is gone (died; Sandbox respawns a new one): the run ends here, as in the game.
			if ( _lastPlayer is not null && _taping && _recording is not null ) PlayerDied();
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
		if ( player is null && _timelineStart is not null )
		{
			// The loop keys work while dead too.
			if ( Input.Keyboard.Pressed( EndCycleKey ) ) { EndCycle(); return; }
			if ( Input.Keyboard.Pressed( CollapseKey ) ) { Collapse(); return; }
		}
		if ( player is null )
		{
			// Dead and not respawned yet: the cycle goes on (echoes, their spawns) but nothing is taped.
			if ( _timelineStart is not null && (_catalog.Count > 0 || _deadRuns.Count > 0) ) Advance();
			DrawHud( _timelineStart is null ? "Waiting for a player..." : null );
			return;
		}

		if ( _timelineStart is null )
		{
			_timelineStart = player.WorldTransform;
			_startLook = player.EyeAngles;
			_playerSnapshot = EchoPlayerState.Take( player, _playerInventory );
			EchoLog.Info( $"Timeline start: player has {_playerSnapshot.Weapons.Count} weapons, health {_playerSnapshot.Health?.ToString() ?? "n/a"}; in safe room: {(SafeRoom is null ? "no safe room" : InSafeRoom( player ).ToString())}" );
			SnapshotWorld();
			KeepCorpses();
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
		if ( !_taping )
		{
			if ( SafeRoom is null || !InSafeRoom( player ) )
			{
				_taping = true;
				_recording.StartTime = Clock;
				_nextSample = Clock;
				if ( SafeRoom is not null ) EchoLog.Info( $"Left the safe room at {Clock:0.0}s: taping Cycle {Cycle}" );
			}
			// Cycle 1 with nothing to replay: the clock waits for the exit, as in the game (once a run has died, it runs on).
			else if ( _catalog.Count == 0 && _deadRuns.Count == 0 ) return;
		}

		if ( _taping )
		{
			if ( Clock >= _nextSample )
			{
				// The controller root stays unrotated; facing lives in the eye angles (and the body renderer).
				_recording.Samples.Add( new EchoTape.Sample(
					Clock, player.WorldPosition, player.EyeAngles.yaw, player.EyeAngles,
					player.Velocity, player.IsOnGround, player.IsDucking ) );
				TapeHold( player );
				_nextSample = Clock + 1f / Math.Max( SamplesPerSecond, 1f );
			}

			TapeWeapon( player );
			if ( Clock >= _nextPropScan )
			{
				TapeSpawns();
				TapeDespawns();
				_nextPropScan = Clock + 0.1f;
			}
		}

		Advance();
	}

	/// <summary>Run the cycle clock and the replay.</summary>
	void Advance()
	{
		Clock += Time.Delta;

		// Spawns of runs that ended in death keep taping how they go (the barrel the dead player shot still explodes).
		if ( !_taping && Clock >= _nextPropScan )
		{
			TapeDespawns();
			_nextPropScan = Clock + 0.1f;
		}

		foreach ( var echo in _echoes )
			echo.Apply( Clock );
		ReplaySpawns();
		ReplayHolds();

		if ( Clock >= CycleSeconds )
			EndCycle();
	}

	/// <summary>
	/// Bodies stay for the cycle, as in the game: Sandbox otherwise removes the player's corpse on respawn and NPC corpses
	/// after 30 s. The world reset clears "ragdoll" roots each cycle. The old values come back when the level unloads.
	/// </summary>
	void KeepCorpses()
	{
		try
		{
			_corpseSettings ??= (ConsoleSystem.GetValue( "sandbox.keepcorpses.players", "" ), ConsoleSystem.GetValue( "sandbox.keepcorpses.npcs", "" ));
			ConsoleSystem.SetValue( "sandbox.keepcorpses.players", true );
			ConsoleSystem.SetValue( "sandbox.keepcorpses.npcs", true );
		}
		catch ( Exception e ) { EchoLog.Warning( $"Couldn't keep corpses (not the Sandbox gamemode?): {e.Message}" ); }
	}

	void RestoreCorpseSettings()
	{
		if ( _corpseSettings is not { } old ) return;
		_corpseSettings = null;
		try
		{
			if ( !string.IsNullOrEmpty( old.Players ) ) ConsoleSystem.SetValue( "sandbox.keepcorpses.players", old.Players );
			if ( !string.IsNullOrEmpty( old.Npcs ) ) ConsoleSystem.SetValue( "sandbox.keepcorpses.npcs", old.Npcs );
		}
		catch ( Exception e ) { EchoLog.Warning( $"Couldn't restore the corpse settings: {e.Message}" ); }
	}

	/// <summary>
	/// The player died: tape the death and close this run. The respawned player's next exit from the safe room starts a
	/// new run of the same cycle; its echo drops dead at this moment, and its body stays until the reset.
	/// </summary>
	void PlayerDied()
	{
		EndHold();
		AddAction( new EchoTape.TapedAction( Clock, EchoTape.ActionKind.Death ) );
		EchoLog.Info( $"Player died at {Clock:0.0}s: run {_recording.Run} of Cycle {Cycle} ends ({_recording.Samples.Count} samples)" );
		if ( _recording.Samples.Count > 1 ) _deadRuns.Add( _recording );
		else _recording.Dispose();
		_recording = new EchoTape { Cycle = Cycle, Run = _recording.Run + 1 };
		_taping = false;
		_lastWeapon = null;
		_hadWeapon = false;
		_spawnCount = 0;
	}

	/// <summary>The game's test: feet + 0.9 m inside the zone shrunk by 0.1 m.</summary>
	bool InSafeRoom( PlayerController player )
	{
		if ( SafeRoom is not { } box ) return false;
		const float margin = 3.94f; // 0.1 m
		var p = player.WorldPosition + Vector3.Up * 35.4f; // 0.9 m
		return p.x > box.Mins.x + margin && p.x < box.Maxs.x - margin
			&& p.y > box.Mins.y + margin && p.y < box.Maxs.y - margin
			&& p.z > box.Mins.z + margin && p.z < box.Maxs.z - margin;
	}

	/// <summary>Finish this cycle: keep the tape, reset to the timeline start, replay every run so far.</summary>
	public void EndCycle()
	{
		EndHold();
		EchoLog.Info( $"End Cycle {Cycle}: {_recording?.Samples.Count ?? 0} samples, {_recording?.Actions.Count ?? 0} actions, {_recording?.Holds.Count ?? 0} carries, {_catalog.Count} echoes in catalog" );
		_catalog.AddRange( _deadRuns );
		_deadRuns.Clear();
		if ( _recording is not null && _recording.Samples.Count > 1 ) _catalog.Add( _recording );
		else _recording?.Dispose();
		while ( _catalog.Count > MaxEchoes ) { _catalog[0].Dispose(); _catalog.RemoveAt( 0 ); }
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
		foreach ( var tape in _deadRuns ) tape.Dispose();
		_deadRuns.Clear();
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
		_taping = false;
		_spawnCount = 0;
		_tapedSpawns.Clear();
		_diedSpawns.Clear();
		_echoCopies.Clear();
		_hold = null;
		_holdTarget = null;
		_released.Clear();
		ResetWorld();

		var player = FindPlayer();
		if ( player is not null && _timelineStart is { } start )
		{
			// Already in the spawn room (End Cycle pressed in the war room): stay put, as in the game. Otherwise teleport
			// the body back and kill its momentum; facing is the eye angles (the root stays unrotated).
			if ( SafeRoom is null || !InSafeRoom( player ) )
			{
				player.WorldPosition = start.Position;
				if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
				player.IsDucking = false;
				player.EyeAngles = _startLook;
			}

			// The game's ResetForCycle: same loadout and health as when the timeline began.
			if ( _playerSnapshot is not null )
			{
				try { EchoPlayerState.Restore( player, _playerInventory, _playerSnapshot ); }
				catch ( Exception e ) { EchoLog.Warning( $"Couldn't reset the player: {e.Message}" ); }
			}
		}

		foreach ( var echo in _echoes )
			if ( echo.IsValid() ) echo.GameObject.Destroy();
		_echoes.Clear();

		if ( _catalog.Count == 0 ) return;

		foreach ( var tape in _catalog )
		{
			// Created in the director's own scene and parented to it, so they go away with it.
			var go = Scene.CreateObject( true );
			go.Name = tape.Run > 1 ? $"Echo (cycle {tape.Cycle}, run {tape.Run})" : $"Echo (cycle {tape.Cycle})";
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
		foreach ( var tape in _deadRuns ) tape.Dispose();
		_recording?.Dispose();
		RestoreCorpseSettings();
		foreach ( var (_, _, template) in _worldSnapshot )
			if ( template.IsValid() ) template.Destroy();
	}

	// ---- Taping actions ----

	/// <summary>Called by <see cref="EchoWeaponHook"/> when the player's weapon fires.</summary>
	internal void TapeShot( bool secondary, Ray aim ) =>
		AddAction( new EchoTape.TapedAction( Clock, secondary ? EchoTape.ActionKind.Secondary : EchoTape.ActionKind.Primary, Aim: aim ) );

	void AddAction( EchoTape.TapedAction action, EchoTape? tape = null )
	{
		tape ??= _recording;
		if ( tape is null ) return;
		// Keep the list in time order even if an event lands mid-frame.
		if ( tape.Actions.Count > 0 && tape.Actions[^1].Time > action.Time )
			action = action with { Time = tape.Actions[^1].Time };
		tape.Actions.Add( action );
	}

	/// <summary>Tape weapon switches by watching what the player holds (the first frame tapes what they start with).</summary>
	void TapeWeapon( PlayerController player )
	{
		var active = _playerInventory.IsValid() ? _playerInventory!.ActiveItem : null;
		var weapon = active.IsValid() ? active as BaseCombatWeapon : null;
		var source = weapon is not null ? EchoGhost.SourceOf( weapon.GameObject ) : null;
		var holding = source is not null;

		// Tools are shown in the echo's hand but never used (their effect comes back through the taped spawns/carries).
		if ( holding && source != _lastWeapon )
			AddAction( new EchoTape.TapedAction( Clock, EchoGhost.IsTool( weapon! ) ? EchoTape.ActionKind.EquipTool : EchoTape.ActionKind.Equip, Prefab: source ) );
		else if ( !holding && _hadWeapon )
			AddAction( new EchoTape.TapedAction( Clock, EchoTape.ActionKind.Holster ) );

		_lastWeapon = source;
		_hadWeapon = holding;
	}

	/// <summary>
	/// What the Sandbox spawners make: root objects tagged "removable" with a Prop (props, ragdolls) or a BaseNpc (NPCs from
	/// the entity spawner). Death corpses are tagged "removable" too but also "ragdoll": those are leftovers that the reset
	/// clears (<see cref="IsDebris"/>), not spawns; the echo's copy of the NPC makes its own corpse when it dies again.
	/// </summary>
	IEnumerable<GameObject> RemovableProps() => Scene.GetAllComponents<Prop>().Select( p => p.GameObject.Root )
		.Concat( Scene.GetAllComponents<BaseNpc>().Select( n => n.GameObject.Root ) )
		.Where( g => g.IsValid() && g != GameObject && g.Tags.Has( RemovableTag ) && !g.Tags.Has( "ragdoll" ) )
		.Distinct();

	static bool IsNpc( GameObject go ) => go.Components.Get<BaseNpc>( FindMode.EverythingInSelfAndDescendants ) is not null;

	/// <summary>Tape every new removable prop as the player's spawn, with a disabled copy to re-create it from.</summary>
	void TapeSpawns()
	{
		foreach ( var go in RemovableProps().ToList() )
		{
			if ( !_knownProps.Add( go ) ) continue;
			var template = Template( go );
			if ( template is null ) continue;
			var index = _spawnCount++;
			_tapedSpawns[go] = (_recording, index);
			// Props don't raise IDamageable.IEvents.OnDied; their break callback says it broke rather than was undone.
			if ( go.Components.Get<Prop>( FindMode.EverythingInSelfAndDescendants ) is { } prop )
				prop.OnPropBreak += () => _diedSpawns.Add( go );
			AddAction( new EchoTape.TapedAction( Clock, EchoTape.ActionKind.Spawn, Template: template, At: go.WorldTransform, Index: index ) );
			EchoLog.Info( $"Taped spawn #{index} '{go.Name}' at {Clock:0.0}s" );
		}
	}

	/// <summary>A spawn that's gone (undo, remover, broken) is taped so the echo's copy goes at the same moment.</summary>
	void TapeDespawns()
	{
		foreach ( var (go, (tape, index)) in _tapedSpawns.ToList() )
		{
			if ( go.IsValid() ) continue;
			_tapedSpawns.Remove( go );
			var died = _diedSpawns.Remove( go );
			AddAction( new EchoTape.TapedAction( Clock, died ? EchoTape.ActionKind.Kill : EchoTape.ActionKind.Despawn, Index: index ), tape );
			EchoLog.Info( $"Taped {(died ? "death" : "despawn")} #{index} at {Clock:0.0}s" );
		}
	}

	/// <summary>Which prop this is in tape terms: a spawn index of this run, or -2 - i for world snapshot prop i.</summary>
	int? PropRef( GameObject go )
	{
		// Another run's spawn has no index on this run's tape.
		if ( _tapedSpawns.TryGetValue( go, out var spawn ) ) return spawn.Tape == _recording ? spawn.Index : null;
		for ( int i = 0; i < _worldSnapshot.Count; i++ )
			if ( _worldSnapshot[i].Live == go ) return -2 - i;
		return null;
	}

	GameObject? Resolve( EchoTape tape, int prop )
	{
		if ( prop >= 0 )
			return _echoCopies.TryGetValue( tape, out var copies ) && copies.TryGetValue( prop, out var copy ) ? copy : null;
		var i = -2 - prop;
		return i < _worldSnapshot.Count ? _worldSnapshot[i].Live : null;
	}

	/// <summary>Tape what the player carries (physgun or E): its path while held, and how it was let go.</summary>
	void TapeHold( PlayerController player )
	{
		GameObject? held = null;
		try { held = EchoPlayerState.Held( player ); }
		catch ( Exception e ) { EchoLog.Trace( $"Couldn't read the held prop: {e.Message}" ); }

		if ( _hold is not null && held != _holdTarget ) EndHold();
		if ( held is not null && _hold is null && PropRef( held ) is { } prop )
		{
			_hold = new EchoTape.Hold { Prop = prop, Start = Clock };
			_heldVelocity = _heldAngularVelocity = Vector3.Zero;
			_holdTarget = held;
			_recording?.Holds.Add( _hold );
			EchoLog.Info( $"Taped pickup of '{held.Name}' at {Clock:0.0}s" );
		}
		if ( _hold is not null && _holdTarget.IsValid() )
		{
			_hold.Path.Add( (Clock, _holdTarget!.WorldTransform) );
			if ( _holdTarget.Components.Get<Rigidbody>( FindMode.EverythingInSelfAndDescendants ) is { } body )
			{
				_heldVelocity = body.Velocity;
				_heldAngularVelocity = body.AngularVelocity;
			}
		}
	}

	void EndHold()
	{
		if ( _hold is null ) return;
		_hold.End = Clock;
		if ( _holdTarget.IsValid() && _holdTarget!.Components.Get<Rigidbody>( FindMode.EverythingInSelfAndDescendants ) is { } rb )
		{
			_hold.ReleaseVelocity = _heldVelocity;
			_hold.ReleaseAngularVelocity = _heldAngularVelocity;
			_hold.Frozen = !rb.MotionEnabled;
		}
		_hold = null;
		_holdTarget = null;
	}

	/// <summary>Echoes carry what their run carried: the prop follows the taped path, then gets the taped throw or freeze.</summary>
	void ReplayHolds()
	{
		foreach ( var tape in _catalog )
		{
			EchoGhost? echo = null;
			foreach ( var e in _echoes ) if ( e.IsValid() && e.Tape == tape ) { echo = e; break; }
			Vector3? beam = null;
			foreach ( var hold in tape.Holds )
			{
				if ( Clock < hold.Start || _released.Contains( hold ) ) continue;
				var target = Resolve( tape, hold.Prop );
				if ( !target.IsValid() ) continue; // the game's "fumble": the item is gone, the echo mimes on
				var bodies = target!.Components.GetAll<Rigidbody>( FindMode.EverythingInSelfAndDescendants ).ToList();

				if ( Clock <= hold.End )
				{
					target.WorldTransform = hold.At( Clock );
					beam = target.WorldPosition;
					foreach ( var rb in bodies )
					{
						rb.MotionEnabled = true;
						rb.Velocity = Vector3.Zero;
						rb.AngularVelocity = Vector3.Zero;
					}
					continue;
				}

				_released.Add( hold );
				target.WorldTransform = hold.At( hold.End );
				foreach ( var rb in bodies )
				{
					rb.MotionEnabled = !hold.Frozen;
					if ( hold.Frozen ) continue;
					rb.Velocity = hold.ReleaseVelocity;
					rb.AngularVelocity = hold.ReleaseAngularVelocity;
				}
			}
			// Only shows while the echo holds a tool (an E-carry stays bare-handed, as in the game).
			echo?.SetBeam( beam );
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
				if ( a.Kind == EchoTape.ActionKind.Spawn && a.Template.IsValid() && Restore( a.Template!, a.At ) is { } go )
				{
					_knownProps.Add( go );
					if ( !_echoCopies.TryGetValue( tape, out var copies ) ) _echoCopies[tape] = copies = new();
					copies[a.Index] = go;
				}
				else if ( a.Kind == EchoTape.ActionKind.Despawn && _echoCopies.TryGetValue( tape, out var made )
					&& made.Remove( a.Index, out var copy ) && copy.IsValid() )
					copy.Destroy();
				else if ( a.Kind == EchoTape.ActionKind.Kill && _echoCopies.TryGetValue( tape, out var mine )
					&& mine.Remove( a.Index, out var victim ) && victim.IsValid() )
					Kill( victim, _echoes.FirstOrDefault( e => e.IsValid() && e.Tape == tape )?.GameObject );
			}
			_spawnCursor[tape] = i;
		}
	}

	/// <summary>
	/// A taped spawn died in the run (shot, blown up): note it, so its despawn is taped as a death and the echo's copy
	/// dies too, leaving its body, instead of vanishing. NPC AI isn't replayed, so the echo's own shots can miss it.
	/// </summary>
	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e )
	{
		var root = e.Victim.IsValid() ? e.Victim.Root : null;
		if ( root is not null && _tapedSpawns.ContainsKey( root ) ) _diedSpawns.Add( root );
	}

	/// <summary>
	/// Kill an echo's copy the game's way: an NPC takes a lethal hit from that echo (ragdoll), a prop breaks (gibs,
	/// explosion). Anything else that can't be hurt is removed.
	/// </summary>
	void Kill( GameObject victim, GameObject? attacker )
	{
		var hit = new DamageInfo( 0f, attacker, null ) { Position = victim.WorldPosition + Vector3.Up * 40f };
		try
		{
			if ( victim.Components.Get<BaseNpc>( FindMode.EverythingInSelfAndDescendants ) is { } npc )
			{
				hit.Damage = npc.Health + 10000f;
				((Component.IDamageable)npc).OnDamage( hit );
			}
			else if ( victim.Components.Get<Prop>( FindMode.EverythingInSelfAndDescendants ) is { } prop ) prop.Kill( hit );
			else if ( victim.Components.Get<Component.IDamageable>( FindMode.EverythingInSelfAndDescendants ) is { } other )
			{
				hit.Damage = 1e6f;
				other.OnDamage( hit );
			}
			else victim.Destroy();
		}
		catch ( Exception ex ) { EchoLog.Warning( $"Couldn't kill '{victim.Name}': {ex.Message}" ); }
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

		_baselineDecals.Clear();
		_baselineDecals.UnionWith( Scene.GetAllComponents<Decal>().Select( d => d.GameObject ) );
		_baselineRoots.Clear();
		_baselineRoots.UnionWith( Scene.Children );
		EchoLog.Info( $"Timeline start: {_worldSnapshot.Count} props, {_baselineDecals.Count} decals in the world snapshot" );
	}

	/// <summary>Put the world back as the timeline started: drop props spawned since, return or re-create the rest.</summary>
	void ResetWorld()
	{
		var keep = new HashSet<GameObject>();
		for ( int i = 0; i < _worldSnapshot.Count; i++ )
		{
			var (live, at, template) = _worldSnapshot[i];
			// An NPC can't be put back by moving it (health, AI state, its target), so it's replaced by a fresh copy.
			var replace = live.IsValid() && template.IsValid() && IsNpc( live );
			if ( replace ) live.Destroy();
			if ( replace || !live.IsValid() )
			{
				if ( template.IsValid() && Restore( template, at ) is { } again ) live = again;
				else continue;
				_worldSnapshot[i] = (live, at, template);
			}
			else
			{
				live.WorldTransform = at;
				// The template is the prop as it was at timeline start, frozen or not (physgun freezes persist otherwise).
				var motion = template.IsValid() && template.Components.Get<Rigidbody>( FindMode.EverythingInSelfAndDescendants ) is { } original
					? original.MotionEnabled : true;
				foreach ( var rb in live.Components.GetAll<Rigidbody>( FindMode.EverythingInSelfAndDescendants ) )
				{
					rb.MotionEnabled = motion;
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

		// Scorch marks, bullet holes and blood (decals), gibs, ragdolls, debris and projectiles made since the timeline began.
		var cleared = 0;
		foreach ( var decal in Scene.GetAllComponents<Decal>().ToList() )
			if ( decal.IsValid() && !_baselineDecals.Contains( decal.GameObject ) ) { decal.GameObject.Destroy(); cleared++; }
		foreach ( var root in Scene.Children.ToList() )
			if ( root.IsValid() && root != GameObject && !_baselineRoots.Contains( root ) && IsDebris( root ) ) { root.Destroy(); cleared++; }

		if ( removed > 0 || cleared > 0 ) EchoLog.Info( $"World reset: removed {removed} spawned props, cleared {cleared} decals/debris" );
	}

	/// <summary>
	/// Leftovers worth clearing, by the tags the Sandbox gamemode uses (gibs "effect"/"debris", corpses "ragdoll",
	/// "projectile"). Broad on purpose for this mount; another gamemode's long-lived "effect" objects would go too.
	/// </summary>
	static bool IsDebris( GameObject root )
	{
		if ( root.Components.Get<PlayerController>( FindMode.EverythingInSelfAndDescendants ) is not null ) return false;
		var tags = root.Tags;
		return tags.Has( "debris" ) || tags.Has( "effect" ) || tags.Has( "ragdoll" ) || tags.Has( "projectile" )
			|| root.Components.Get<Gib>( FindMode.EverythingInSelfAndDescendants ) is not null
			// A gun lying loose (dropped by the player, an NPC or an echo, or spawned): held ones sit under their holder.
			|| (root.Components.Get<BaseCombatWeapon>( FindMode.EverythingInSelfAndDescendants ) is not null
				&& root.Components.Get<BaseInventoryComponent>( FindMode.EverythingInSelfAndDescendants ) is null);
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
		if ( !_taping )
			hud.DrawText( _catalog.Count == 0 ? "Leave the spawn room to start the cycle" : "Taping starts when you leave the spawn room",
				16, new Color( 0.6f, 0.85f, 1f ), center + new Vector2( 0, 64 ), TextFlag.CenterTop );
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
