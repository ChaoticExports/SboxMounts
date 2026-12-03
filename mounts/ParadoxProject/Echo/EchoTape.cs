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

	/// <summary>
	/// EquipTool: a Sandbox tool (physgun, toolgun...) shown in the echo's hand but never fired. Kill: a spawn of this run
	/// died (not undone), so the echo's copy is killed. Death: the player died here; the run ends and the echo drops.
	/// </summary>
	public enum ActionKind { Equip, Holster, Primary, Secondary, Spawn, Despawn, EquipTool, Kill, Death }

	/// <param name="Prefab">Equip: the weapon prefab path.</param>
	/// <param name="Aim">Primary/Secondary: the aim ray the shot left on.</param>
	/// <param name="Template">Spawn: a disabled copy of what was spawned, kept under the director.</param>
	/// <param name="At">Spawn: where it appeared.</param>
	/// <param name="Index">Spawn/Despawn: which of this run's spawns (0, 1, ...), so an undo removes the right copy.</param>
	public readonly record struct TapedAction( float Time, ActionKind Kind, string? Prefab = null, Ray Aim = default, GameObject? Template = null, Transform At = default, int Index = -1 );

	/// <summary>
	/// A prop the player carried (physgun or E) from <see cref="Start"/> to <see cref="End"/>: its path, and how it was let
	/// go. <see cref="Prop"/> is a spawn index (0+) of this run, or <c>-2 - i</c> for prop <c>i</c> of the world snapshot.
	/// </summary>
	public sealed class Hold
	{
		public int Prop { get; init; }
		public float Start { get; init; }
		public float End { get; set; } = float.MaxValue;
		public List<(float Time, Transform At)> Path { get; } = new();
		public Vector3 ReleaseVelocity { get; set; }
		public Vector3 ReleaseAngularVelocity { get; set; }
		public bool Frozen { get; set; }

		public Transform At( float time )
		{
			if ( Path.Count == 0 ) return default;
			if ( time <= Path[0].Time ) return Path[0].At;
			for ( int i = 1; i < Path.Count; i++ )
			{
				if ( Path[i].Time < time ) continue;
				var (ta, a) = Path[i - 1];
				var (tb, b) = Path[i];
				var t = (time - ta) / Math.Max( tb - ta, 0.0001f );
				return new Transform( Vector3.Lerp( a.Position, b.Position, t ), Rotation.Slerp( a.Rotation, b.Rotation, t ), a.Scale );
			}
			return Path[^1].At;
		}
	}

	/// <summary>Cycle time the player left the safe room and taping began (0 when there's no safe room).</summary>
	public float StartTime { get; set; }

	public List<Hold> Holds { get; } = new();

	public int Cycle { get; init; }

	/// <summary>Which run of the cycle: a death ends a run, and the respawned player's next exit starts the next one.</summary>
	public int Run { get; init; } = 1;
	public List<Sample> Samples { get; } = new();

	/// <summary>In time order (they're added as they happen).</summary>
	public List<TapedAction> Actions { get; } = new();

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
