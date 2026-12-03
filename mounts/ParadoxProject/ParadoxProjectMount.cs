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
		var echo = root.Scene.CreateObject( true );
		echo.Name = "Echo Director";
		echo.Parent = root;
		echo.AddComponent<EchoDirector>();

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
			// Pressing traces against colliders; the card readers had none in Unity.
			if ( go.Components.Get<Collider>() is null && go.Components.Get<ModelRenderer>() is { Model: { } model } )
			{
				var collider = go.AddComponent<ModelCollider>();
				collider.Model = model;
				collider.Static = true;
			}
		}
	}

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
