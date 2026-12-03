using Sandbox;
using Sandbox.Citizen;

namespace SboxMounts.ParadoxProject.Echo;

/// <summary>
/// An echo: a deterministic replay of one recorded cycle (no AI), like the Paradox EchoActor.
/// Wears the player's own body and clothing, walks the taped movement, and redoes the taped weapon actions with real
/// weapons: it holds them (as a <see cref="BaseCombatWeapon.IHolder"/> with its own inventory) and fires them along
/// the taped aim, so its shots hit and do damage. Weapons are picked up host-side (single player is the host).
/// </summary>
public sealed class EchoGhost : Component, BaseCombatWeapon.IHolder, Component.IDamageable
{
	/// <summary>Echoes can be shot and killed; a dead echo drops as a ragdoll and stops for the rest of the cycle.</summary>
	[Property] public float Health { get; set; } = 100f;

	public EchoTape Tape { get; set; }

	SkinnedModelRenderer _body;
	CitizenAnimationHelper _anim;
	BaseInventoryComponent _inventory;
	bool _finished, _dead;
	CapsuleCollider _collider;
	GameObject? _toolModel;
	LineRenderer? _beam;
	readonly List<Vector3> _beamPoints = new();
	int _nextAction;
	(string, int)? _toolHold;
	(string, int) _appliedHold = ("none", 0);
	Ray? _shotAim;
	EchoTape.Sample _pose;

	/// <summary>Build the body as a copy of <paramref name="source"/> (the player's body renderer), minus anything a weapon owns.</summary>
	public void Setup( SkinnedModelRenderer? source )
	{
		_body = AddComponent<SkinnedModelRenderer>();
		_body.Model = source?.Model ?? Model.Load( "models/citizen/citizen.vmdl" );
		_body.UseAnimGraph = true;
		// Weapons attach their world model to the holder's hand bone (hold_r); without bone objects it lands at the feet.
		_body.CreateBoneObjects = true;
		if ( source.IsValid() )
		{
			_body.Tint = source!.Tint;
			_body.MaterialGroup = source.MaterialGroup;
			_body.BodyGroups = source.BodyGroups;

			// Clothing is bone-merged onto the body. The held weapon's world model is too, so skip anything under a weapon.
			foreach ( var r in source.GameObject.Components.GetAll<SkinnedModelRenderer>( FindMode.EverythingInDescendants ) )
			{
				if ( r == source || r.Model is null || !r.Enabled || r.BoneMergeTarget != source ) continue;
				if ( r.GameObject.Components.GetInAncestorsOrSelf<BaseCombatWeapon>( true ) is not null ) continue;

				var piece = Scene.CreateObject( true );
				piece.Name = "clothing";
				piece.Parent = GameObject;
				var copy = piece.AddComponent<SkinnedModelRenderer>();
				copy.Model = r.Model;
				copy.Tint = r.Tint;
				copy.MaterialGroup = r.MaterialGroup;
				copy.BodyGroups = r.BodyGroups;
				copy.BoneMergeTarget = _body;
			}
		}

		_anim = AddComponent<CitizenAnimationHelper>();
		_anim.Target = _body;

		// A body: the player bumps into it, props bounce off it, and bullets hit it.
		// No Rigidbody on purpose: a non-static collider on its own gets a keyframed body that the physics step moves to
		// the transform *with velocity* (Collider.UpdateKeyframeTransform), so a walking echo kicks a ball like the player.
		// A Rigidbody (even with motion off) is teleported on every transform change instead: zero velocity, no push.
		_collider = AddComponent<CapsuleCollider>();
		_collider.Start = Vector3.Up * 16f;
		_collider.End = Vector3.Up * 56f;
		_collider.Radius = 16f;
		_collider.Static = false;

		_inventory = AddComponent<BaseInventoryComponent>();
		// Left on automatic pumping, the inventory would run the active weapon's OnControl, which reads the real
		// player's input: every click would fire the echo's gun too. The echo only fires what the tape says.
		_inventory.ManualPumping = true;
	}

	/// <summary>
	/// Sandbox tools (toolgun, physgun, camera...) assume a player owner (undo, screen, grab state), so echoes show
	/// them in hand (ShowTool) but never create or fire them; their effects come back as taped spawns and carries.
	/// </summary>
	internal static bool IsTool( BaseCombatWeapon weapon )
	{
		var name = weapon.GetType().Name;
		return name.Contains( "Toolgun", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Physgun", StringComparison.OrdinalIgnoreCase )
			|| name is "CameraWeapon" or "ScreenWeapon";
	}

	SkinnedModelRenderer BaseCombatWeapon.IHolder.Renderer => _body;

	/// <summary>Shots leave on the taped aim; anything else aims from the eyes along the taped look.</summary>
	Ray BaseCombatWeapon.IHolder.CalculateAimRay( BaseCombatWeapon weapon ) =>
		_shotAim ?? new Ray( WorldPosition + Vector3.Up * (_pose.Ducking ? 36f : 64f), _pose.Look.Forward );

	/// <summary>Pose the echo at cycle time <paramref name="time"/> and redo the actions up to it.</summary>
	public void Apply( float time )
	{
		if ( Tape is null || _anim is null || _dead ) return;

		// A run that ended in death: drop at its end even if a frame hitch skipped past the Death action's moment.
		if ( time > Tape.Length && Tape.Samples.Count > 0 && time >= Tape.Samples[0].Time && Tape.Actions.Any( a => a.Kind == EchoTape.ActionKind.Death ) )
		{
			if ( _finished ) { _finished = false; GameObject.Enabled = true; }
			var end = Tape.At( Tape.Length );
			WorldPosition = end.Position;
			WorldRotation = Rotation.FromYaw( end.Yaw );
			Die( null, "its run's death" );
			return;
		}

		// Not out of the spawn room yet (the run's exit time), or the recorded run is over: the echo isn't there.
		if ( Tape.Samples.Count == 0 || time < Tape.Samples[0].Time || time > Tape.Length + 0.5f )
		{
			if ( !_finished ) { _finished = true; GameObject.Enabled = false; }
			return;
		}
		if ( _finished ) { _finished = false; GameObject.Enabled = true; _appliedHold = ("", -1); } // re-enabled body: pose again

		_pose = Tape.At( time );
		var top = Vector3.Up * (_pose.Ducking ? 36f : 56f);
		if ( _collider.End != top ) _collider.End = top;
		WorldPosition = _pose.Position;
		WorldRotation = Rotation.FromYaw( _pose.Yaw );

		_anim.WithVelocity( _pose.Velocity );
		_anim.WithWishVelocity( _pose.Velocity );
		_anim.IsGrounded = _pose.Grounded;
		_anim.DuckLevel = _pose.Ducking ? 1f : 0f;
		_anim.WithLook( _pose.Look.Forward );
		UpdateHold();

		while ( !_dead && _nextAction < Tape.Actions.Count && Tape.Actions[_nextAction].Time <= time )
		{
			var action = Tape.Actions[_nextAction++];
			try { Redo( action ); }
			catch ( Exception e ) { EchoDirector.EchoLog.Warning( $"Echo (cycle {Tape.Cycle}) couldn't redo {action.Kind}: {e.Message}" ); }
		}
	}

	void Redo( EchoTape.TapedAction action )
	{
		switch ( action.Kind )
		{
			case EchoTape.ActionKind.EquipTool:
				_inventory.ForceHolster();
				ShowTool( action.Prefab );
				break;
			case EchoTape.ActionKind.Equip:
				{
					ShowTool( null );
					var item = _inventory.Items.FirstOrDefault( i => i.IsValid() && SourceOf( i.GameObject ) == action.Prefab )
						?? (action.Prefab is null ? null : _inventory.Pickup( action.Prefab ));
					if ( item.IsValid() ) _inventory.Switch( item );
					break;
				}
			case EchoTape.ActionKind.Death:
				// The run's player died here: drop where the replay stands.
				Die( null, "its run's death" );
				break;
			case EchoTape.ActionKind.Holster:
				_inventory.ForceHolster();
				ShowTool( null );
				break;
			case EchoTape.ActionKind.Primary:
			case EchoTape.ActionKind.Secondary:
				{
					if ( _inventory.ActiveItem is not BaseCombatWeapon weapon || !weapon.IsValid() ) break;
					var primary = action.Kind == EchoTape.ActionKind.Primary;

					// The tape already paced the shots and the echo's ammo is endless: top up, clear the cooldown, fire.
					if ( primary && weapon.UsesPrimaryClip ) weapon.Clip1 = Math.Max( weapon.Clip1, weapon.ClipMaxSize );
					if ( !primary && weapon.UsesSecondaryClip ) weapon.Clip2 = Math.Max( weapon.Clip2, weapon.SecondaryClipSize );
					if ( weapon.PrimaryAmmoType is { } a1 ) _inventory.SetAmmo( a1, 9999 );
					if ( weapon.SecondaryAmmoType is { } a2 ) _inventory.SetAmmo( a2, 9999 );
					if ( primary ) weapon.SetNextPrimaryFire( 0 ); else weapon.SetNextSecondaryFire( 0 );

					_shotAim = action.Aim;
					try { if ( primary ) weapon.FirePrimary( GameObject ); else weapon.FireSecondary( GameObject ); }
					finally { _shotAim = null; }
					Trigger( "b_attack" ); // the recoil gesture the player's body plays
					break;
				}
		}
	}

	/// <summary>
	/// Put a tool's world model in the echo's hand without creating the tool itself (tools assume a player owner).
	/// Reads WorldModelPrefab / HoldBone off the prefab's weapon component.
	/// </summary>
	void ShowTool( string? prefabPath )
	{
		if ( _toolModel.IsValid() ) _toolModel!.Destroy();
		_toolModel = null;
		_toolHold = null;
		if ( prefabPath is null ) return;

		var prefab = GameObject.GetPrefab( prefabPath );
		var weapon = prefab?.Components.Get<BaseCombatWeapon>( FindMode.EverythingInSelfAndDescendants );
		if ( weapon?.WorldModelPrefab is not { } model ) return;

		var parent = _body.GetBoneObject( weapon.HoldBone ) ?? GameObject;
		_toolModel = model.Clone( new CloneConfig { Parent = parent, StartEnabled = true, Transform = global::Transform.Zero } );
		_toolModel.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_toolHold = (HoldOption( weapon.HoldType, weapon.HoldFallback, "physgun" ), (int)weapon.Handedness);
	}

	/// <summary>
	/// Pose the body for what's in hand, as the player's body is posed (PlayerController.UpdateWeaponHold). The engine
	/// only does this for a player holder, so a weapon held by the echo would otherwise hang at its side. Unlike the
	/// engine, a weapon that names no hold gets "pistol": nothing else poses the echo, and a gun at the hip is the bug.
	/// </summary>
	void UpdateHold()
	{
		var hold = _inventory.ActiveItem is BaseCombatWeapon weapon && weapon.IsValid()
			? (HoldOption( weapon.HoldType, weapon.HoldFallback, "pistol" ), (int)weapon.Handedness)
			: _toolHold ?? ("none", 0);
		if ( hold == _appliedHold ) return;
		_appliedHold = hold;
		SetParameter( "holdtype", hold.Item1 );
		SetParameter( "holdtype_handedness", hold.Item2 );
	}

	/// <summary>
	/// The citizen graph's holdtype option for a weapon's HoldType/HoldFallback (a copy of the engine's internal
	/// CitizenHoldTypes mapping), or <paramref name="otherwise"/> when neither names one.
	/// </summary>
	internal static string HoldOption( string? holdType, string? fallback, string otherwise ) =>
		CitizenHold( holdType ) ?? CitizenHold( fallback ) ?? otherwise;

	static string? CitizenHold( string? hold ) => hold?.ToLowerInvariant() switch
	{
		"none" or "pistol" or "rifle" or "shotgun" or "holditem" or "melee_punch" or "melee_weapons" or "rpg" or "physgun" => hold.ToLowerInvariant(),
		"pistol_two_handed" or "dual_pistols" or "throwable" => "pistol",
		"smg" => "rifle",
		"shoulder" => "rpg",
		"melee" or "melee_two_handed" or "knife" => "melee_weapons",
		"fists" => "melee_punch",
		"item" => "holditem",
		"tool" => "physgun",
		_ => null
	};

	/// <summary>Pulse a gesture bool (b_attack): a trigger on AnimGraph2, an auto-reset parameter on the legacy graph.</summary>
	void Trigger( string name )
	{
		if ( !_body.IsValid() ) return;
		if ( _body.Animation.Graph is not null ) { _body.Animation.Parameters.TryTrigger( name ); return; }
#pragma warning disable CS0618
		_body.Set( name, true );
#pragma warning restore CS0618
	}

	/// <summary>Set an animgraph parameter on the body, whichever graph system the model uses.</summary>
	void SetParameter( string name, object value )
	{
		if ( !_body.IsValid() ) return;
		if ( _body.Animation.Graph is not null )
		{
			var p = _body.Animation.Parameters;
			_ = value switch { bool b => p.TrySet( name, b ), int i => p.TrySet( name, i ), string s => p.TrySet( name, s ), _ => false };
			return;
		}
#pragma warning disable CS0618 // the citizen model still runs the AnimGraph1 graph that CitizenAnimationHelper drives
		switch ( value )
		{
			case bool b: _body.Set( name, b ); break;
			case int i: _body.Set( name, i ); break;
			case string s: _body.Set( name, s ); break;
		}
#pragma warning restore CS0618
	}

	/// <summary>The physgun beam while the echo's run was carrying something with it; null hides it.</summary>
	public void SetBeam( Vector3? target )
	{
		if ( target is null || !_toolModel.IsValid() || _dead )
		{
			if ( _beam.IsValid() ) _beam!.Enabled = false;
			return;
		}
		if ( !_beam.IsValid() )
		{
			_beam = AddComponent<LineRenderer>();
			_beam.UseVectorPoints = true;
			_beam.Color = new Color( 0.3f, 0.75f, 1f );
			_beam.Width = 1.5f;
		}
		_beam!.Enabled = true;
		// LineRenderer points are local to its GameObject (the echo).
		_beamPoints.Clear();
		_beamPoints.Add( WorldTransform.PointToLocal( _toolModel!.WorldPosition + _toolModel.WorldRotation.Forward * 12f ) );
		_beamPoints.Add( WorldTransform.PointToLocal( target.Value ) );
		_beam.VectorPoints = _beamPoints;
	}

	/// <remarks>
	/// Damage from other echoes counts too: a later echo's taped shot that hits an earlier echo hit it during the run as
	/// well, so the loop stays the same each cycle.
	/// </remarks>
	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( _dead ) return;
		Health -= damage.Damage;
		if ( Health > 0 ) return;

		Die( damage, damage.Attacker?.Name ?? "something" );
	}

	/// <summary>
	/// Down: leave a body and go. The body is a separate ragdoll prop posed like the echo (as BaseNpc.CreateRagdoll
	/// does), tagged "ragdoll" so the world reset clears it next cycle; the echo itself is hidden for the rest of the cycle.
	/// </summary>
	void Die( DamageInfo? damage, string cause )
	{
		if ( _dead ) return;
		_dead = true;
		EchoDirector.EchoLog.Info( $"{GameObject.Name} killed by {cause}" );
		try { MakeBody( damage ); }
		catch ( Exception e ) { EchoDirector.EchoLog.Warning( $"{GameObject.Name}: couldn't leave a body: {e.Message}" ); }
		_inventory.ForceHolster();
		ShowTool( null );
		SetBeam( null );
		GameObject.Enabled = false;
	}

	void MakeBody( DamageInfo? damage )
	{
		if ( !_body.IsValid() || _body.Model is null ) return;
		var go = Scene.CreateObject( false );
		go.Name = $"{GameObject.Name} body";
		go.Tags.Add( "ragdoll" );
		go.WorldTransform = WorldTransform;

		var prop = go.AddComponent<Prop>();
		prop.Model = _body.Model;
		prop.BodyGroups = _body.BodyGroups;
		prop.MaterialGroup = _body.MaterialGroup;
		prop.Tint = _body.Tint;
		// The prop builds its renderer and ModelPhysics on enable, deferred to the end of the batch.
		using ( Scene.BatchGroup() ) go.Enabled = true;

		var main = go.Components.Get<SkinnedModelRenderer>();
		if ( main.IsValid() )
		{
			main.CopyFrom( _body );
			main.UseAnimGraph = false;
			foreach ( var piece in GameObject.Children )
			{
				if ( piece.Components.Get<SkinnedModelRenderer>() is not { } clothing || clothing.BoneMergeTarget != _body ) continue;
				var copy = Scene.CreateObject( true );
				copy.Name = piece.Name;
				copy.Parent = go;
				var r = copy.AddComponent<SkinnedModelRenderer>();
				r.CopyFrom( clothing );
				r.BoneMergeTarget = main;
			}
		}

		var physics = go.Components.Get<ModelPhysics>();
		if ( !physics.IsValid() ) return;
		physics.CopyBonesFrom( _body, true );
		// The hit's push goes to the body part nearest the hit, not to every part.
		if ( damage?.Impulse is { } impulse )
		{
			var hit = damage.Position;
			var nearest = physics.Bodies.Where( b => b.Component.IsValid() )
				.OrderBy( b => b.Component.WorldPosition.Distance( hit ) ).FirstOrDefault();
			if ( nearest.Component.IsValid() ) nearest.Component.ApplyImpulse( impulse );
		}
	}

	/// <summary>The prefab a weapon was made from: its own GameObject's, or the nearest ancestor's below the holder.</summary>
	internal static string? SourceOf( GameObject go )
	{
		for ( var g = go; g.IsValid() && g.Components.Get<BaseInventoryComponent>() is null; g = g.Parent )
			if ( !string.IsNullOrEmpty( g.PrefabInstanceSource ) ) return g.PrefabInstanceSource;
		return null;
	}
}
