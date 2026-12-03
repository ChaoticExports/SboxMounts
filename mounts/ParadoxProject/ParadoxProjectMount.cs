using Sandbox;
using SboxMounts.ParadoxProject.Echo;
using SboxMounts.Unity;

namespace SboxMounts.ParadoxProject;

/// <summary>
/// The Paradox Project (Chaotic Exports LLC, Steam app 5008600), Unity 6 Mono build.
/// Reads the player's own Steam install in place; nothing is copied or redistributed.
/// </summary>
public class ParadoxProjectMount : UnityGameMount
{
	public override string Ident => "paradoxproject";
	public override string Title => "The Paradox Project";
	protected override long AppId => 5008600;
	protected override string DataFolder => "TheParadoxProject_Data";

	/// <summary>Every Paradox level runs the echo loop.</summary>
	protected internal override void OnLevelBuilt( GameObject root, string levelFile )
	{
		ParadoxCellShade.AddTo( root, this );

		var echo = root.Scene.CreateObject( true );
		echo.Name = "Echo Director";
		echo.Parent = root;
		var director = echo.AddComponent<EchoDirector>();

		// The Safe Room card readers that end the cycle / collapse the timeline in the game.
		foreach ( var go in Descendants( root ) )
		{
			EchoButton.Kind? kind = go.Name switch
			{
				"EndCycle_Button" => EchoButton.Kind.EndCycle,
				"Collapse_Button" => EchoButton.Kind.Collapse,
				_ => null
			};
			if ( kind is null ) continue;

			go.AddComponent<EchoButton>().Action = kind.Value;
			// The card readers live in the spawn room (FMF3_SpawnRoom), so this level has the game's safe room.
			director.SafeRoom = SpawnRoomZone.Transform( root.WorldTransform );
			// Pressing traces against colliders; the card readers had none in Unity.
			if ( go.Components.Get<Collider>() is null && go.Components.Get<ModelRenderer>() is { Model: { } model } )
			{
				var collider = go.AddComponent<ModelCollider>();
				collider.Model = model;
				collider.Static = true;
			}
		}
	}

	/// <summary>
	/// SpawnRoom/SpawnRoomZone in FacilityDraft3: the FMF3_SpawnRoom trigger box (size 30x12x45 m, centre (7, 5, -22.65)) in
	/// the instance at (7.5, 15, 15) turned 180 degrees about Y, i.e. Unity world x -14.5..15.5, y 14..26, z 15.15..60.15,
	/// converted with (x, y, z) -> (z, -x, y) x 39.37.
	/// </summary>
	static readonly BBox SpawnRoomZone = new( new Vector3( 15.15f, -15.5f, 14f ) * 39.37f, new Vector3( 60.15f, 14.5f, 26f ) * 39.37f );

	static IEnumerable<GameObject> Descendants( GameObject root )
	{
		var stack = new Stack<GameObject>( root.Children );
		while ( stack.Count > 0 )
		{
			var go = stack.Pop();
			yield return go;
			foreach ( var child in go.Children ) stack.Push( child );
		}
	}
}
