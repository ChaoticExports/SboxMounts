using Sandbox;

namespace SboxMounts.ParadoxProject.Echo;

/// <summary>
/// Sits on the taped player's GameObject. Weapons post their events to their ancestors, so this hears every shot the
/// player's weapon fires and hands it to the director with the aim ray it left on.
/// </summary>
public sealed class EchoWeaponHook : Component, BaseCombatWeapon.IEvents
{
	public EchoDirector? Director { get; set; }

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( !Director.IsValid() || !string.Equals( name, WeaponEvents.Attack, StringComparison.OrdinalIgnoreCase ) ) return;
		// Only the gun in hand: a weapon just put away can still post. Tools aren't replayed (see EchoGhost.IsTool).
		if ( !weapon.IsValid() || !weapon.IsActive || EchoGhost.IsTool( weapon ) ) return;

		// The event doesn't say which trigger. Attack2 held alone is the secondary; anything else counts as primary,
		// which is right for every Sandbox gun (secondary is aim or alt-fire on attack2).
		var secondary = Input.Down( "attack2" ) && !Input.Down( "attack1" );
		Director!.TapeShot( secondary, weapon.AimRay );
	}
}
