using System;

namespace Source1;

/// <summary>
/// Source's "Position Along Path Random": each particle starts at a random point on the curve from the start control point
/// to the end one, bulged out like <see cref="SourceParticlePathConstraint"/>'s. The end is a runtime control point (a beam's
/// target), so it stays unset until the game aims the effect with <see cref="MountedEffects.SetPathEnds"/>; until then
/// particles start at the effect's origin as before.
/// </summary>
[Category( "Source 1" )]
public sealed class SourceParticleRandomPath : SourceParticleInitializer
{
	[Property] public float Midpoint { get; set; } = 0.5f;
	[Property] public float Bulge { get; set; }
	[Property] public int BulgeControl { get; set; }
	[Property] public float Spread { get; set; }
	internal GameObject Start { get; set; }
	internal GameObject End { get; set; }

	internal override void Initialize( Particle particle )
	{
		if ( !End.IsValid() ) return;
		var start = Start.IsValid() ? Start : GameObject;
		var a = start.WorldPosition;
		var b = End.WorldPosition;
		var span = b - a;
		var mid = a + span * Midpoint;
		var direction = BulgeControl == 2 ? End.WorldRotation.Forward : start.WorldRotation.Forward;
		mid += BulgeControl == 0 ? Vector3.Random * Bulge
			: direction * (Bulge * span.Length * (1 - MathF.Abs( span.Normal.Dot( direction ) )));
		var t = Random.Shared.NextSingle();
		var u = 1 - t;
		var position = a * (u * u) + mid * (2 * u * t) + b * (t * t);
		if ( Spread > 0 ) position += Vector3.Random * Spread;
		particle.StartPosition = particle.Position = position;
	}
}
