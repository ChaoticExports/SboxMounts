using System.Reflection;
using Sandbox;

namespace SboxMounts.ParadoxProject.Echo;

/// <summary>
/// The parts of the Sandbox player the loop needs that live in the sandbox package (Player.Health, Physgun's grab state,
/// PlayerCarry.Held), so the mount can't reference them: read and written by name through reflection. Everything here
/// degrades to "not found" on another gamemode.
/// </summary>
static class EchoPlayerState
{
	static readonly Dictionary<(Type, string), MemberInfo?> Members = new();

	static MemberInfo? Member( Type type, string name )
	{
		if ( Members.TryGetValue( (type, name), out var m ) ) return m;
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		m = (MemberInfo?)type.GetProperty( name, flags ) ?? type.GetField( name, flags );
		Members[(type, name)] = m;
		return m;
	}

	public static object? Get( object target, string name ) => Member( target.GetType(), name ) switch
	{
		PropertyInfo p when p.CanRead => p.GetValue( target ),
		FieldInfo f => f.GetValue( target ),
		_ => null
	};

	public static bool Set( object target, string name, object value )
	{
		switch ( Member( target.GetType(), name ) )
		{
			case PropertyInfo p when p.CanWrite: p.SetValue( target, Convert.ChangeType( value, p.PropertyType ) ); return true;
			case FieldInfo f: f.SetValue( target, Convert.ChangeType( value, f.FieldType ) ); return true;
			default: return false;
		}
	}

	static IEnumerable<Component> All( PlayerController player ) =>
		player.GameObject.Root.Components.GetAll<Component>( FindMode.EverythingInSelfAndDescendants );

	/// <summary>The Sandbox "Player" component (Health, Armour), or null.</summary>
	public static Component? Vitals( PlayerController player ) =>
		All( player ).FirstOrDefault( c => c.GetType().Name == "Player" && Member( c.GetType(), "Health" ) is not null );

	/// <summary>The prop the player is carrying with the physgun or with E, as its root GameObject; null if none.</summary>
	public static GameObject? Held( PlayerController player )
	{
		foreach ( var c in All( player ) )
		{
			var type = c.GetType().Name;
			if ( type == "PlayerCarry" )
			{
				if ( Get( c, "Held" ) is GameObject held && held.IsValid() ) return held.Root;
			}
			else if ( type == "Physgun" && c is BaseInventoryItem { IsActive: true } )
			{
				// GrabState is a struct: Active + GameObject.
				if ( Get( c, "_state" ) is { } state && Get( state, "Active" ) is true && Get( state, "GameObject" ) is GameObject grabbed && grabbed.IsValid() )
					return grabbed.Root;
			}
		}
		return null;
	}

	/// <summary>What to put back each cycle: health, armour, weapons (by prefab), the one in hand, and reserve ammo.</summary>
	public sealed record Snapshot( float? Health, float? Armour, List<string> Weapons, string? Active, Dictionary<BaseAmmoResource, int> Ammo );

	public static Snapshot Take( PlayerController player, BaseInventoryComponent? inventory )
	{
		var vitals = Vitals( player );
		float? health = vitals is null ? null : Get( vitals, "Health" ) is float h ? h : null;
		float? armour = vitals is null ? null : Get( vitals, "Armour" ) is float a ? a : null;

		var weapons = new List<string>();
		var ammo = new Dictionary<BaseAmmoResource, int>();
		string? active = null;
		if ( inventory.IsValid() )
		{
			foreach ( var item in inventory!.Items.OfType<BaseCombatWeapon>() )
			{
				if ( EchoGhost.SourceOf( item.GameObject ) is not { } source ) continue;
				weapons.Add( source );
				if ( item.IsActive ) active = source;
				foreach ( var type in new[] { item.PrimaryAmmoType, item.SecondaryAmmoType } )
					if ( type is not null ) ammo[type] = inventory.GetAmmo( type );
			}
		}
		return new Snapshot( health, armour, weapons, active, ammo );
	}

	/// <summary>Put the player back as the snapshot: vitals, the same weapons with full clips, the same ammo, same gun in hand.</summary>
	public static void Restore( PlayerController player, BaseInventoryComponent? inventory, Snapshot snapshot )
	{
		if ( Vitals( player ) is { } vitals )
		{
			if ( snapshot.Health is { } h ) Set( vitals, "Health", h );
			if ( snapshot.Armour is { } a ) Set( vitals, "Armour", a );
		}

		if ( !inventory.IsValid() ) return;

		// Drop what wasn't there, keeping one of each snapshot weapon.
		var wanted = new List<string>( snapshot.Weapons );
		foreach ( var item in inventory!.Items.ToList() )
		{
			if ( item is not BaseCombatWeapon weapon ) continue;
			var source = EchoGhost.SourceOf( weapon.GameObject );
			// Weapons with no prefab can't be told apart or re-given (Take skips them too): leave them alone.
			if ( source is null || wanted.Remove( source ) )
			{
				if ( weapon.UsesPrimaryClip ) weapon.Clip1 = weapon.ClipMaxSize;
				continue;
			}
			inventory.Remove( weapon ); // destroys it
		}
		foreach ( var source in wanted )
			inventory.Pickup( source );

		foreach ( var (type, amount) in snapshot.Ammo )
			inventory.SetAmmo( type, amount );

		var hand = snapshot.Active is null ? null
			: inventory.Items.FirstOrDefault( i => i.IsValid() && EchoGhost.SourceOf( i.GameObject ) == snapshot.Active );
		if ( hand.IsValid() ) inventory.Switch( hand! );
		else if ( snapshot.Active is null ) inventory.ForceHolster();
	}
}
