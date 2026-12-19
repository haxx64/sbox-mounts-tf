using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>
/// Explosions for TF2's rockets, pipes and stickybombs. Damage drops to half at the edge of the blast; others also take the
/// shooter's distance ramp-up and falloff. Teammates are spared, and everyone caught is pushed away from the blast.
/// </summary>
/// <remarks>
/// Values follow the TF2 wiki and Valve's TF2 mapper's reference: a Soldier's own rockets hurt him 40% less while he's in
/// the air, a single rocket jump climbs roughly 450 units standing and close to 650 crouched, and the Heavy is pushed half as far.
/// </remarks>
public static class Tf2Blast
{
	/// <summary>Speed in units a second that one point of damage adds, for a player's own blast and for anyone else's.</summary>
	const float SelfPushPerDamage = 9f, OtherPushPerDamage = 5f;
	/// <summary>Crouching makes a blast jump go higher.</summary>
	const float CrouchedPush = 1.25f;
	const float MaxPush = 1000;
	/// <summary>A Soldier in the air takes 40% less from his own rockets.</summary>
	const float SoldierAirborneSelfDamage = 0.6f;

	public readonly record struct Settings( float Damage, float Radius, float SelfRadius, Tf2Crit Crit, Tf2WeaponProfile Profile )
	{
		/// <summary>The Direct Hit: players in the air take at least a mini-crit.</summary>
		public bool MiniCritAirborne { get; init; }
		/// <summary>Multiplies what the shooter's own blast does to him, such as the Liberty Launcher's 25% less.</summary>
		public float SelfDamageScale { get; init; } = 1;
		/// <summary>The Rocket Jumper: the blast only moves its own shooter.</summary>
		public bool OnlySelf { get; init; }
		/// <summary>Multiplies what the blast does to buildings, such as the Cow Mangler's 80% less.</summary>
		public float BuildingDamageScale { get; init; } = 1;
		/// <summary>Told about each enemy the blast hurts, such as for the Cow Mangler's charged shot setting them alight.</summary>
		public Action<GameObject> OnVictim { get; init; }
	}

	/// <summary>
	/// Applies one explosion on the host. <paramref name="source"/> is the projectile, which the line-of-sight traces ignore.
	/// Returns the damage dealt to others, for weapons that heal on hit.
	/// </summary>
	public static float Apply( GameObject source, Vector3 origin, GameObject direct, GameObject attacker, BaseCombatWeapon weapon, Settings blast )
	{
		var scene = source.Scene;
		var shooter = attacker?.GetComponentInParent<PlayerController>();
		var directVictim = direct?.GetComponentInParent<Component.IDamageable>() as Component;
		var reach = MathF.Max( blast.Radius, blast.SelfRadius );
		var caught = scene.FindInPhysics( new Sphere( origin, reach ) )
			.Select( x => x.GetComponentInParent<Component.IDamageable>() as Component )
			.Where( x => x.IsValid() ).ToHashSet();
		if ( directVictim.IsValid() ) caught.Add( directVictim );

		var dealt = 0f;
		foreach ( var victim in caught )
		{
			var target = victim.GameObject;
			var player = target.GetComponentInParent<PlayerController>();
			var own = shooter.IsValid() && player == shooter;
			if ( !own && (blast.OnlySelf || Tf2Teams.AreFriends( attacker, target )) ) continue;

			var middle = player.IsValid() ? player.WorldPosition + Vector3.Up * (player.CurrentHeight * 0.5f) : target.GetBounds().Center;
			if ( !Exposed( scene, source, origin, target, middle ) ) continue;

			var range = victim == directVictim ? 0 : Nearest( origin, target, player, middle );
			var radius = own ? blast.SelfRadius : blast.Radius;
			if ( range > radius ) continue;

			var crit = blast.Crit;
			var inAir = player.IsValid() && !player.IsOnGround;
			if ( !own && blast.MiniCritAirborne && crit == Tf2Crit.None && inAir ) crit = Tf2Crit.Mini;
			var full = own ? blast.Damage
				: Tf2Damage.Scale( blast.Damage, attacker.IsValid() ? attacker.WorldPosition.Distance( middle ) : 512, blast.Profile, crit );
			var amount = full * (1 - 0.5f * range / radius);
			if ( target.GetComponentInParent<ITf2Building>() is not null ) amount *= blast.BuildingDamageScale;
			if ( amount <= 0 ) continue;

			// The push comes from the whole hit, before a jumping Soldier's own blast is softened.
			var pushFrom = amount;
			if ( own && inAir && weapon is ITf2BlastJumper ) amount *= SoldierAirborneSelfDamage;
			if ( own ) amount *= blast.SelfDamageScale * Tf2Carried.SelfBlastDamageScale( target );

			var away = (middle - origin).Normal;
			Hurt( source, target, player, attacker, weapon, amount, origin, middle, away, own, crit );
			if ( !own )
			{
				Tf2Damage.RecordDamage( attacker, amount, crit );
				dealt += amount;
				blast.OnVictim?.Invoke( target );
			}
			if ( !player.IsValid() ) continue;
			var velocity = away * PushSpeed( player, pushFrom, own );
			Launched( player );
			if ( own )
			{
				Push( player, velocity );
				foreach ( var listener in player.Scene.GetAllComponents<BaseCombatWeapon>().OfType<ITf2SelfBlastListener>().ToList() )
					listener.OnSelfBlastPush( player, velocity );
			}
			else Shove( player, velocity );
		}
		if ( blast.Crit != Tf2Crit.None && directVictim.IsValid() ) Tf2Damage.CritEffect( origin, blast.Crit == Tf2Crit.Mini );
		return dealt;
	}

	/// <summary>How fast a blast of <paramref name="damage"/> throws <paramref name="player"/>.</summary>
	static float PushSpeed( PlayerController player, float damage, bool own )
	{
		var speed = damage * (own ? SelfPushPerDamage : OtherPushPerDamage);
		if ( player.IsDucking ) speed *= CrouchedPush;
		if ( !own && Tf2Teams.ClassOf( player ) == "heavy" ) speed *= 0.5f;
		return MathF.Min( speed, MaxPush );
	}

	/// <summary>Whether the world lets the blast reach the target. Players and projectiles don't shield anyone.</summary>
	static bool Exposed( Scene scene, GameObject source, Vector3 origin, GameObject target, Vector3 middle )
	{
		var tr = scene.Trace.Ray( origin, middle ).WithoutTags( "trigger", "player", "projectile", "debris" ).IgnoreGameObjectHierarchy( source ).Run();
		return !tr.Hit || !tr.GameObject.IsValid() || tr.GameObject == target || target.IsDescendant( tr.GameObject );
	}

	/// <summary>How far the target's nearest part is from the blast: feet or middle for a player, the closest edge otherwise.</summary>
	static float Nearest( Vector3 origin, GameObject target, PlayerController player, Vector3 middle ) =>
		player.IsValid() ? MathF.Min( origin.Distance( middle ), origin.Distance( player.WorldPosition ) )
			: origin.Distance( target.GetBounds().ClosestPoint( origin ) );

	static void Hurt( GameObject source, GameObject target, PlayerController player, GameObject attacker, BaseCombatWeapon weapon,
		float amount, Vector3 origin, Vector3 middle, Vector3 away, bool own, Tf2Crit crit )
	{
		// Players get the push below, so their hit carries no origin for the sandbox player to push from as well.
		var info = new DamageInfo
		{
			Damage = amount,
			Origin = player.IsValid() ? Vector3.Zero : origin,
			Position = middle,
			Attacker = attacker.IsValid() ? attacker : source,
			Weapon = weapon.IsValid() ? weapon.GameObject : source
		};
		info.Tags.Add( DamageTags.Explosion );
		if ( !own ) foreach ( var tag in Tf2Damage.Tags( crit ) ) info.Tags.Add( tag );
		if ( !player.IsValid() ) info.Impulse = away * Projectile.ExplosiveImpulse( amount );
		if ( target.Network.IsProxy ) RemoteHit( target, attacker, info.Damage, info.Origin, middle, info.Impulse ?? Vector3.Zero, own, crit );
		else DamageTarget( target, info );
	}

	static void DamageTarget( GameObject target, DamageInfo info )
	{
		foreach ( var victim in target.GetComponents<Component.IDamageable>() ) victim.OnDamage( info );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void RemoteHit( GameObject target, GameObject attacker, float damage, Vector3 origin, Vector3 position, Vector3 impulse, bool self, Tf2Crit crit )
	{
		if ( !target.IsValid() || target.Network.IsProxy ) return;
		var info = new DamageInfo { Damage = damage, Origin = origin, Position = position, Impulse = impulse, Attacker = attacker };
		info.Tags.Add( DamageTags.Explosion );
		if ( !self ) foreach ( var tag in Tf2Damage.Tags( crit ) ) info.Tags.Add( tag );
		DamageTarget( target, info );
	}

	/// <summary>Knocks a player back from someone else's hit, unless a Quick-Fix Megaheal holds them in place.</summary>
	internal static void Shove( PlayerController player, Vector3 velocity )
	{
		if ( !player.IsValid() || Tf2Status.Has( player.GameObject, Tf2Cond.Megaheal ) ) return;
		velocity *= Tf2Carried.KnockbackScale( player );
		Push( player, velocity );
	}

	/// <summary>Adds to the player's velocity on their owner's machine, which moves them.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Push( PlayerController player, Vector3 velocity )
	{
		if ( !player.IsValid() || player.IsProxy ) return;
		Launched( player );
		player.PreventGrounding( 0.2f );
		player.Body.Velocity += velocity;
	}

	sealed class LaunchedAt { public float Time; }
	static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PlayerController, LaunchedAt> _launched = new();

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

	/// <summary>Whether this hit is a player, NPC or building, for TF2's mid-air explosion effect and contact detonation.</summary>
	public static bool IsCharacter( GameObject hit ) =>
		hit.IsValid() && (hit.GetComponentInParent<PlayerController>().IsValid() || hit.GetComponentInParent<BaseNpc>().IsValid()
			|| hit.GetComponentInParent<ITf2Building>() is not null);
}
