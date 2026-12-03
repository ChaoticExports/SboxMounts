using System.Text.RegularExpressions;

namespace SboxMounts.Unity;

/// <summary>
/// Sorts meshes into spawn-menu folders from their names. Built for Synty POLYGON / Sidekick naming
/// (SM_Wep_, SM_Prop_, SM_Veh_, SM_Bld_, SM_Env_, SK_ parts), which many Unity games ship as-is.
/// Anything else lands in "other". Hidden meshes stay loadable by path but aren't listed in the spawn menu.
/// </summary>
public static partial class UnityCategories
{
	/// <param name="Folder">Folder under models/ in the mount.</param>
	/// <param name="Hidden">Mark DeveloperOnly (outfit parts, LODs, collision meshes).</param>
	/// <param name="StaticCollision">Use the exact triangle mesh for collision (walkable buildings) instead of a convex hull.</param>
	public readonly record struct Category( string Folder, bool Hidden, bool StaticCollision );

	[GeneratedRegex( @"_LOD[1-9]\d*$", RegexOptions.IgnoreCase )]
	private static partial Regex LowerLod();

	[GeneratedRegex( @"^(?<base>.+?)_(Convex|Collision|Collider|Col)$", RegexOptions.IgnoreCase )]
	private static partial Regex CollisionSuffix();

	/// <summary>"SM_Wep_Pistol_01_Convex" -> "SM_Wep_Pistol_01"; null when the name isn't a collision mesh.</summary>
	public static string? CollisionBaseName( string name )
	{
		var m = CollisionSuffix().Match( name );
		return m.Success ? m.Groups["base"].Value : null;
	}

	/// <summary>Inline meshes bigger than this (~50k vertices) are hidden: thumbnailing them froze the spawn menu.</summary>
	public const long MaxListedMeshBytes = 2_000_000;

	/// <param name="name">Mesh name.</param>
	/// <param name="serializedBytes">Size of the Mesh object in its serialized file (inline vertex data counts; streamed doesn't).</param>
	public static Category ForMesh( string name, long serializedBytes = 0 )
	{
		var n = name.ToUpperInvariant();

		// Baked scene chunks, point clouds and combined static batches: level pieces, not spawnable props.
		if ( n.StartsWith( "HOLOCHUNK_" ) || n.StartsWith( "COMBINED MESH" ) || n.StartsWith( "COL_" ) )
			return new( "parts/level", true, false );
		if ( serializedBytes > MaxListedMeshBytes ) return new( "parts/large", true, false );

		if ( CollisionBaseName( name ) is not null ) return new( "parts/collision", true, false );
		if ( LowerLod().IsMatch( name ) ) return new( "parts/lod", true, false );

		// Sidekick modular character parts (SK_<FACTION>_...). Whole characters get assembled separately.
		if ( n.StartsWith( "SK_" ) )
		{
			var faction = n.Split( '_' ) is { Length: > 2 } parts ? parts[1].ToLowerInvariant() : "misc";
			if ( faction.Length == 0 || !faction.All( char.IsLetterOrDigit ) ) faction = "misc";
			return new( $"parts/sidekick/{faction}", true, false );
		}

		if ( n.StartsWith( "SM_WEP_" ) ) return new( "weapons", false, false );
		if ( n.StartsWith( "SM_VEH_" ) ) return new( "vehicles", false, false );
		if ( n.StartsWith( "SM_PROP_" ) || n.StartsWith( "SM_ITEM_" ) || n.StartsWith( "SM_TOOL_" ) ) return new( "props", false, false );
		if ( n.StartsWith( "SM_BLD_" ) ) return new( "buildings", false, true );
		if ( n.StartsWith( "SM_ENV_" ) ) return new( "environment", false, true );
		// Character attachments (helmets, hair, armour bits) are outfit pieces too.
		if ( n.StartsWith( "SM_CHR_ATTACH_" ) ) return new( "parts/attachments", true, false );
		if ( n.StartsWith( "SM_CHR_" ) ) return new( "characters", false, false );
		if ( n.StartsWith( "SM_SIGN_" ) ) return new( "props/signs", false, false );
		if ( n.StartsWith( "SM_FX_" ) ) return new( "effects", true, false );

		return new( "other", false, false );
	}
}
