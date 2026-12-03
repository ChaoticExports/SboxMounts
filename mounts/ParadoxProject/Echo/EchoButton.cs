using Sandbox;

namespace SboxMounts.ParadoxProject.Echo;

/// <summary>
/// The Safe Room control buttons (EndCycle_Button, Collapse_Button in FacilityDraft3): press E on them, as in the
/// game's LobbySafeRoomControlButton.
/// </summary>
public sealed class EchoButton : Component, Component.IPressable
{
	public enum Kind { EndCycle, Collapse }

	[Property] public Kind Action { get; set; }

	EchoDirector Director => Scene.GetAllComponents<EchoDirector>().FirstOrDefault();

	bool IPressable.Press( IPressable.Event e )
	{
		var director = Director;
		EchoDirector.EchoLog.Info( $"{GameObject.Name} pressed ({Action}), director {(director is null ? "missing" : "found")}" );
		if ( director is null ) return false;
		if ( Action == Kind.EndCycle ) director.EndCycle(); else director.Collapse();
		return true;
	}

	bool IPressable.CanPress( IPressable.Event e ) => Director is not null;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Action == Kind.EndCycle
		? new IPressable.Tooltip( "End Cycle", "fast_forward", "Your run becomes an echo" )
		: new IPressable.Tooltip( "Collapse Timeline", "delete_forever", "Clear every echo, back to Cycle 1" );
}
