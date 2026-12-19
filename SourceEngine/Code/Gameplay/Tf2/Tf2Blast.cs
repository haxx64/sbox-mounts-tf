using System.Runtime.CompilerServices;

namespace Source1.Tf2;

/// <summary>Which players a blast or knockback has thrown into the air, for attributes that care.</summary>
public static class Tf2Blast
{
	sealed class LaunchedAt { public float Time; }
	static readonly ConditionalWeakTable<PlayerController, LaunchedAt> _launched = new();

	internal static void Launched( PlayerController player ) => _launched.GetOrCreateValue( player ).Time = Time.Now;

	/// <summary>
	/// Whether a blast or knockback has thrown the player into the air and they haven't landed since, as for the Market
	/// Gardener's crits and the Reserve Shooter's mini-crits. Known on the host and on the player's own machine.
	/// </summary>
	public static bool IsLaunched( PlayerController player )
	{
		if ( !player.IsValid() || !_launched.TryGetValue( player, out var at ) ) return false;
		// The push holds the player off the ground briefly; after that, landing ends it.
		if ( player.IsOnGround && Time.Now - at.Time > 0.3f ) { _launched.Remove( player ); return false; }
		return true;
	}

}
