using System;

namespace Source1.Tf2;

/// <summary>
/// Item attributes that change a hit, read from TF2's item schema: on the weapon that dealt it (damage against players or
/// buildings, crits and mini-crits against some targets, effects on hit and on kill) and on what the victim carries (damage
/// taken by type). Weapon code only handles what no attribute describes.
/// </summary>
public sealed partial class Tf2Status
{
	/// <summary>How long attributes' conditions last, from the TF2 wiki: a Fan O'War mark and a kill's crits.</summary>
	public const float MarkTime = 15, SpeedOnHitTime = 3;

	static BaseCombatWeapon WeaponOf( DamageInfo info ) => info.Weapon?.GetComponent<BaseCombatWeapon>();

	static GameObject DealerOf( DamageInfo info ) => info.Attacker?.GetComponentInParent<PlayerController>()?.GameObject ?? info.Attacker;

	static bool IsAirborne( GameObject target ) => target.GetComponent<PlayerController>() is { } player && (!player.IsOnGround || Tf2Blast.IsLaunched( player ));

	/// <summary>The crit a hit gets from its weapon's attributes and the target, before any boost the attacker has.</summary>
	static Tf2Crit AttributeCrit( Component.IDamageable.DamageEvent e, DamageInfo info, BaseCombatWeapon weapon, GameObject dealer )
	{
		if ( weapon is null ) return Tf2Crit.None;
		var crit = Tf2Crit.None;
		// The Sun-on-a-Stick: crits against burning targets (condition 1 is burning).
		if ( ((int)ItemAttributes.Hook( weapon, "or_crit_vs_playercond", 0 ) & 1) != 0 && IsBurning( e.Victim ) ) crit = Tf2Crit.Full;
		// The Market Gardener: crits while blast jumping.
		if ( ItemAttributes.Has( weapon, "crit_while_airborne" ) && dealer.GetComponent<PlayerController>() is { } player && Tf2Blast.IsLaunched( player ) )
			crit = Tf2Crit.Full;
		// The Direct Hit: mini-crits targets in the air.
		if ( crit == Tf2Crit.None && ItemAttributes.Has( weapon, "mini_crit_airborne" ) && IsAirborne( e.Victim ) ) crit = Tf2Crit.Mini;
		// The Axtinguisher and Postal Pummeler: mini-crits burning targets.
		if ( crit == Tf2Crit.None && ItemAttributes.Has( weapon, "attack_minicrits_and_consumes_burning" ) && IsBurning( e.Victim ) ) crit = Tf2Crit.Mini;
		return crit;
	}

	/// <summary>Weapon and carried attributes on a hit that is about to land.</summary>
	static void AttributeDamage( Component.IDamageable.DamageEvent e, DamageInfo info )
	{
		var weapon = WeaponOf( info );
		var dealer = DealerOf( info );
		if ( weapon is not null && !SelfInflicted( e, info ) )
		{
			var building = e.Victim.GetComponentInParent<ITf2Building>() is not null;
			e.AcceptedDamage = ItemAttributes.Hook( weapon, building ? "mult_dmg_vs_buildings" : "mult_dmg_vs_players", e.AcceptedDamage );
			// The Huo-Long Heater against burning targets; the Shahanshah by its holder's health.
			if ( IsBurning( e.Victim ) ) e.AcceptedDamage = ItemAttributes.Hook( weapon, "mult_dmg_vs_burning", e.AcceptedDamage );
			if ( Npcs.HealthOf( dealer ) is { } health )
				e.AcceptedDamage = ItemAttributes.Hook( weapon, health.Health < health.MaxHealth * 0.5f ? "mult_dmg_bonus_while_half_dead" : "mult_dmg_penalty_while_half_alive", e.AcceptedDamage );
		}
		// What the victim carries changes what they take.
		var kind = ResistKind( info );
		var taken = ItemAttributes.HookCarried( e.Victim, "mult_dmgtaken", 1 );
		var melee = info.Tags.Has( DamageTags.Melee );
		if ( kind == Tf2Resist.Fire ) taken = ItemAttributes.HookCarried( e.Victim, "mult_dmgtaken_from_fire", ItemAttributes.HookCarried( e.Victim, "mult_dmgtaken_from_fire_active", taken ) );
		if ( kind == Tf2Resist.Blast ) taken = ItemAttributes.HookCarried( e.Victim, "mult_dmgtaken_from_explosions", taken );
		if ( kind == Tf2Resist.Bullet ) taken = ItemAttributes.HookCarried( e.Victim, "mult_dmgtaken_from_bullets", taken );
		// The Fists of Steel's are only while they're out.
		if ( melee ) taken = ItemAttributes.HookCarried( e.Victim, "mult_dmgtaken_from_melee", ItemAttributes.HookCarried( e.Victim, "dmg_from_melee", taken, activeOnly: true ) );
		else if ( !SelfInflicted( e, info ) ) taken = ItemAttributes.HookCarried( e.Victim, "dmg_from_ranged", taken, activeOnly: true );
		// Natascha and the Brass Beast while spun up and below half health.
		if ( e.Victim.GetComponent<BaseInventoryComponent>()?.ActiveItem is Minigun { SpunUp: true } minigun && Npcs.HealthOf( e.Victim ) is { } own && own.Health < own.MaxHealth * 0.5f )
			taken = ItemAttributes.Hook( minigun, "spunup_damage_resistance", taken );
		e.AcceptedDamage *= taken;
	}

	/// <summary>Attributes that act once a hit has landed: healing, slows, marks, bleeding and fire.</summary>
	static void AttributeOnHit( Component.IDamageable.DamageEvent e, DamageInfo info )
	{
		var weapon = WeaponOf( info );
		var dealer = DealerOf( info );
		if ( weapon is null || !dealer.IsValid() || dealer.Root == e.Victim.Root || !Npcs.IsCharacter( e.Victim ) ) return;
		// Afterburn's own ticks don't count as hits.
		if ( info.Tags.Has( "afterburn" ) || info.Tags.Has( "bleed" ) ) return;
		if ( ItemAttributes.Hook( weapon, "add_onhit_addhealth", 0 ) is > 0 and var heal ) Tf2Hits.HealOwner( dealer, heal );
		if ( ItemAttributes.Hook( weapon, "speed_boost_on_hit", 0 ) is > 0 and var boost ) Add( dealer, Tf2Cond.SpeedBoosted, boost, dealer, weapon );
		if ( ItemAttributes.Has( weapon, "mark_for_death" ) ) Add( e.Victim, Tf2Cond.MarkedForDeath, MarkTime, dealer, weapon );
		if ( ItemAttributes.Hook( weapon, "bleeding_duration", 0 ) is > 0 and var bleed ) Add( e.Victim, Tf2Cond.Bleeding, bleed, dealer, weapon );
		if ( ItemAttributes.Has( weapon, "set_dmgtype_ignite" ) ) Ignite( e.Victim, dealer, weapon, 7.5f );
		if ( ItemAttributes.Has( weapon, "attack_minicrits_and_consumes_burning" ) ) Extinguish( e.Victim );
	}

	/// <summary>Attributes that act when the weapon kills.</summary>
	static void AttributeOnKill( GameObject victim, DamageInfo info )
	{
		var weapon = WeaponOf( info );
		var dealer = DealerOf( info );
		if ( weapon is null || !dealer.IsValid() || dealer.Root == victim.Root ) return;
		if ( ItemAttributes.Hook( weapon, "heal_on_kill", 0 ) is > 0 and var heal ) Tf2Hits.HealOwner( dealer, heal );
		if ( ItemAttributes.Hook( weapon, "restore_health_on_kill", 0 ) is > 0 and var restore && Npcs.HealthOf( dealer ) is { } health )
			Tf2Hits.HealOwner( dealer, health.MaxHealth * restore / 100 );
		if ( ItemAttributes.Hook( weapon, "add_onkill_critboost_time", 0 ) is > 0 and var crits ) Add( dealer, Tf2Cond.CritBoosted, crits, dealer, weapon );
	}

	/// <summary>Attributes the holder has while carrying an item, such as the Escape Plan marking its holder for death.</summary>
	RealTimeUntil _nextRegen;

	void AttributeTick()
	{
		// Health regenerates or drains once a second, such as the Cozy Camper's and the Blutsauger's (add_health_regen).
		var regen = _nextRegen <= 0;
		if ( regen ) _nextRegen = 1;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( regen && ItemAttributes.HookCarried( player.GameObject, "add_health_regen", 0 ) is var amount and not 0
				&& Npcs.HealthOf( player.GameObject ) is { Health: > 0 } health )
			{
				if ( amount > 0 ) Tf2Hits.HealOwner( player.GameObject, amount );
				else health.Health = MathF.Max( 1, health.Health + amount );
			}
			if ( ItemAttributes.HookCarried( player.GameObject, "self_mark_for_death", 0, activeOnly: true ) > 0 )
				Add( player.GameObject, Tf2Cond.MarkedForDeath, 0.1f, player.GameObject );
		}
	}
}

public sealed partial class Tf2Status
{
	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		if ( !Networking.IsHost || !death.Victim.IsValid() || death.DamageInfo is not { } info ) return;
		AttributeOnKill( death.Victim, info );
	}
}

/// <summary>TF2's random crits and its distance ramp-up and falloff, for hits from the mount's TF2 weapons.</summary>
public sealed partial class Tf2Status
{
	/// <summary>How close together a weapon's hits count as one attack, so a shotgun's pellets crit together.</summary>
	const float SameAttack = 0.05f;

	readonly Dictionary<BaseCombatWeapon, (RealTimeSince At, Tf2Crit Crit)> _attackCrits = new();

	static Tf2WeaponProfile ProfileOf( BaseCombatWeapon weapon ) =>
		weapon is Melee ? Tf2WeaponProfile.Melee : Tf2WeaponProfile.For( ItemAttributes.Of( weapon )?.ItemClass );

	/// <summary>
	/// The crit an attack gets from the attacker's boosts and a random roll. The roll is made once for all the hits of one
	/// attack, and only for the mount's TF2 weapons whose crit chance the item allows (mult_crit_chance 0 turns it off).
	/// </summary>
	Tf2Crit AttackCrit( BaseCombatWeapon weapon, GameObject dealer, DamageInfo info )
	{
		var boost = Tf2Damage.Boost( dealer );
		if ( weapon is null || ItemAttributes.Of( weapon ) is null || info.Tags.Has( "afterburn" ) || info.Tags.Has( "bleed" ) ) return boost;
		if ( _attackCrits.TryGetValue( weapon, out var last ) && last.At < SameAttack ) return last.Crit;
		var profile = ProfileOf( weapon );
		if ( ItemAttributes.Hook( weapon, "mult_crit_chance", 1 ) <= 0 ) profile = profile with { Crits = Tf2CritKind.None };
		var crit = Tf2Damage.RollCrit( dealer, profile );
		_attackCrits[weapon] = (0, crit);
		if ( _attackCrits.Count > 64 )
			foreach ( var gone in _attackCrits.Keys.Where( x => !x.IsValid() ).ToList() ) _attackCrits.Remove( gone );
		return crit;
	}

	/// <summary>Ramp-up close in and falloff far away, by the attacker's distance: none on a crit, and only ramp-up on a mini-crit.</summary>
	static void DistanceDamage( Component.IDamageable.DamageEvent e, DamageInfo info )
	{
		var weapon = WeaponOf( info );
		var dealer = DealerOf( info );
		if ( weapon is null || !dealer.IsValid() || SelfInflicted( e, info ) || info.Tags.Has( Tf2DamageTags.Critical ) ) return;
		if ( info.Tags.Has( "afterburn" ) || info.Tags.Has( "bleed" ) || ItemAttributes.Of( weapon ) is null ) return;
		var profile = ProfileOf( weapon );
		if ( !profile.UsesDistance ) return;
		var scale = Tf2Damage.DistanceScale( dealer.WorldPosition.Distance( e.Victim.WorldPosition ), profile );
		if ( info.Tags.Has( Tf2DamageTags.MiniCritical ) ) scale = MathF.Max( 1, scale );
		e.AcceptedDamage *= scale;
	}
}
