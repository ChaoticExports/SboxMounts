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

		// The event doesn't say which trigger: attack2 alone is the secondary.
		var secondary = Input.Down( "attack2" ) && !Input.Down( "attack1" );
		Director!.TapeShot( secondary, weapon.AimRay );
	}
}
