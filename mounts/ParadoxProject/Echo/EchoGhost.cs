using Sandbox;
using Sandbox.Citizen;

namespace SboxMounts.ParadoxProject.Echo;

/// <summary>
/// An echo: a deterministic replay of one recorded cycle (no AI), like the Paradox EchoActor.
/// Wears the player's own body and clothing, walks the taped movement, and redoes the taped weapon actions with real
/// weapons: it holds them (as a <see cref="BaseCombatWeapon.IHolder"/> with its own inventory) and fires them along
/// the taped aim, so its shots hit and do damage. Weapons are picked up host-side (single player is the host).
/// </summary>
public sealed class EchoGhost : Component, BaseCombatWeapon.IHolder
{
	public EchoTape Tape { get; set; }

	SkinnedModelRenderer _body;
	CitizenAnimationHelper _anim;
	BaseInventoryComponent _inventory;
	bool _finished;
	int _nextAction;
	Ray? _shotAim;
	EchoTape.Sample _pose;

	/// <summary>Build the body as a copy of <paramref name="source"/> (the player's body renderer), minus anything a weapon owns.</summary>
	public void Setup( SkinnedModelRenderer? source )
	{
		_body = AddComponent<SkinnedModelRenderer>();
		_body.Model = source?.Model ?? Model.Load( "models/citizen/citizen.vmdl" );
		_body.UseAnimGraph = true;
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

		_inventory = AddComponent<BaseInventoryComponent>();
		// Left on automatic pumping, the inventory would run the active weapon's OnControl, which reads the real
		// player's input: every click would fire the echo's gun too. The echo only fires what the tape says.
		_inventory.ManualPumping = true;
	}

	/// <summary>
	/// Sandbox tools (toolgun, physgun, camera...) assume a player owner (undo, screen, grab state), so echoes don't
	/// carry them; a toolgun spawn still comes back through the taped Spawn action.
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
		if ( Tape is null || _anim is null ) return;

		// Not out of the spawn room yet (the run's exit time), or the recorded run is over: the echo isn't there.
		if ( Tape.Samples.Count == 0 || time < Tape.Samples[0].Time || time > Tape.Length + 0.5f )
		{
			if ( !_finished ) { _finished = true; GameObject.Enabled = false; }
			return;
		}
		if ( _finished ) { _finished = false; GameObject.Enabled = true; }

		_pose = Tape.At( time );
		WorldPosition = _pose.Position;
		WorldRotation = Rotation.FromYaw( _pose.Yaw );

		_anim.WithVelocity( _pose.Velocity );
		_anim.WithWishVelocity( _pose.Velocity );
		_anim.IsGrounded = _pose.Grounded;
		_anim.DuckLevel = _pose.Ducking ? 1f : 0f;
		_anim.WithLook( _pose.Look.Forward );

		while ( _nextAction < Tape.Actions.Count && Tape.Actions[_nextAction].Time <= time )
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
			case EchoTape.ActionKind.Equip:
				{
					var item = _inventory.Items.FirstOrDefault( i => i.IsValid() && SourceOf( i.GameObject ) == action.Prefab )
						?? (action.Prefab is null ? null : _inventory.Pickup( action.Prefab ));
					if ( item.IsValid() ) _inventory.Switch( item );
					break;
				}
			case EchoTape.ActionKind.Holster:
				_inventory.ForceHolster();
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
					break;
				}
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
