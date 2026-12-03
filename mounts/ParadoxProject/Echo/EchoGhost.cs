using Sandbox;
using Sandbox.Citizen;

namespace SboxMounts.ParadoxProject.Echo;

/// <summary>
/// An echo: a deterministic replay of one recorded cycle (no AI), like the Paradox EchoActor.
/// Drives a citizen body (the player's own model and clothing) through the tape's movement.
/// </summary>
public sealed class EchoGhost : Component
{
	public EchoTape Tape { get; set; }

	SkinnedModelRenderer _body;
	CitizenAnimationHelper _anim;
	bool _finished;

	static readonly Color GhostTint = new( 0.55f, 0.8f, 1f, 0.65f );

	/// <summary>Build the body. <paramref name="clothing"/> are bone-merged onto it.</summary>
	public void Setup( Model body, IEnumerable<Model> clothing )
	{
		_body = AddComponent<SkinnedModelRenderer>();
		_body.Model = body;
		_body.Tint = GhostTint;
		_body.UseAnimGraph = true;

		foreach ( var model in clothing )
		{
			var piece = Scene.CreateObject( true );
			piece.Name = "clothing";
			piece.Parent = GameObject;
			var r = piece.AddComponent<SkinnedModelRenderer>();
			r.Model = model;
			r.BoneMergeTarget = _body;
			r.Tint = GhostTint;
		}

		_anim = AddComponent<CitizenAnimationHelper>();
		_anim.Target = _body;
	}

	/// <summary>Pose the echo at cycle time <paramref name="time"/>.</summary>
	public void Apply( float time )
	{
		if ( Tape is null || _anim is null ) return;

		if ( time > Tape.Length + 0.5f )
		{
			// The recorded run is over: the echo leaves, as in the game.
			if ( !_finished ) { _finished = true; GameObject.Enabled = false; }
			return;
		}
		if ( _finished ) { _finished = false; GameObject.Enabled = true; }

		var s = Tape.At( time );
		WorldPosition = s.Position;
		WorldRotation = Rotation.FromYaw( s.Yaw );

		_anim.WithVelocity( s.Velocity );
		_anim.WithWishVelocity( s.Velocity );
		_anim.IsGrounded = s.Grounded;
		_anim.DuckLevel = s.Ducking ? 1f : 0f;
		_anim.WithLook( s.Look.Forward );
	}
}
