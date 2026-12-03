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
}
