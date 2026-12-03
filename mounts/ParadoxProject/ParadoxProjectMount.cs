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
		var echo = new GameObject( true, "Echo Director" );
		echo.Parent = root;
		echo.AddComponent<EchoDirector>();
	}
}
