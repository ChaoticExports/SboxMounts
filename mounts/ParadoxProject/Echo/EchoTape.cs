using Sandbox;

namespace SboxMounts.ParadoxProject.Echo;

/// <summary>
/// One recorded cycle of the player: timed movement samples. Mirrors the Paradox PerformanceRecording's
/// TransformSamples (time, position, rotation, look pitch, crouch/grounded), plus the timed actions the echo redoes
/// (weapon switches, shots, prop spawns), like the game's taped interactions.
/// </summary>
public sealed class EchoTape
{
	public readonly record struct Sample( float Time, Vector3 Position, float Yaw, Angles Look, Vector3 Velocity, bool Grounded, bool Ducking );

	public enum ActionKind { Equip, Holster, Primary, Secondary, Spawn }

	/// <param name="Prefab">Equip: the weapon prefab path.</param>
	/// <param name="Aim">Primary/Secondary: the aim ray the shot left on.</param>
	/// <param name="Template">Spawn: a disabled copy of what was spawned, kept under the director.</param>
	/// <param name="At">Spawn: where it appeared.</param>
	public readonly record struct Action( float Time, ActionKind Kind, string? Prefab = null, Ray Aim = default, GameObject? Template = null, Transform At = default );

	public int Cycle { get; init; }
	public List<Sample> Samples { get; } = new();

	/// <summary>In time order (they're added as they happen).</summary>
	public List<Action> Actions { get; } = new();

	/// <summary>Index of the first action with Time > <paramref name="time"/>.</summary>
	public int FirstActionAfter( float time )
	{
		int lo = 0, hi = Actions.Count;
		while ( lo < hi )
		{
			var mid = (lo + hi) / 2;
			if ( Actions[mid].Time <= time ) lo = mid + 1; else hi = mid;
		}
		return lo;
	}

	/// <summary>Destroy the spawn templates; call when the tape leaves the catalog.</summary>
	public void Dispose()
	{
		foreach ( var a in Actions )
			if ( a.Template.IsValid() ) a.Template.Destroy();
	}
	public float Length => Samples.Count == 0 ? 0 : Samples[^1].Time;

	/// <summary>Interpolated sample at <paramref name="time"/>; clamps to the ends.</summary>
	public Sample At( float time )
	{
		if ( Samples.Count == 0 ) return default;
		if ( time <= Samples[0].Time ) return Samples[0];
		if ( time >= Samples[^1].Time ) return Samples[^1];

		// Binary search for the last sample at or before time.
		int lo = 0, hi = Samples.Count - 1;
		while ( hi - lo > 1 )
		{
			var mid = (lo + hi) / 2;
			if ( Samples[mid].Time <= time ) lo = mid; else hi = mid;
		}

		var a = Samples[lo];
		var b = Samples[hi];
		var t = (time - a.Time) / Math.Max( b.Time - a.Time, 0.0001f );
		return new Sample(
			time,
			Vector3.Lerp( a.Position, b.Position, t ),
			LerpDegrees( a.Yaw, b.Yaw, t ),
			new Angles( LerpDegrees( a.Look.pitch, b.Look.pitch, t ), LerpDegrees( a.Look.yaw, b.Look.yaw, t ), 0 ),
			Vector3.Lerp( a.Velocity, b.Velocity, t ),
			t < 0.5f ? a.Grounded : b.Grounded,
			t < 0.5f ? a.Ducking : b.Ducking );
	}

	/// <summary>Lerp between two angles in degrees the short way round.</summary>
	static float LerpDegrees( float a, float b, float t )
	{
		var delta = ((b - a) % 360f + 540f) % 360f - 180f;
		return a + delta * t;
	}
}
