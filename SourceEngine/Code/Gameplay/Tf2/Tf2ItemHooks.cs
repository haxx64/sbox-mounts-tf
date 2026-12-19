namespace Source1.Tf2;

/// <summary>
/// How a carried TF2 item changes the player carrying it. The shared damage, burning, knockback and resupply rules ask
/// every item a player carries, so a class's weapons and wearables plug in without the shared code naming them.
/// <paramref name="held"/> is true while the item is the active weapon.
/// </summary>
public interface ITf2CarriedEffects
{
	/// <summary>Multiplies damage the carrier takes; <paramref name="kind"/> is null for damage with no TF2 type.</summary>
	float DamageTakenScale( DamageInfo info, Tf2Resist? kind, bool held ) => 1;

	/// <summary>Whether the carrier takes mini-crits from every hit, as with the Gloves of Running Urgently out.</summary>
	bool TakesMiniCrits( bool held ) => false;

	/// <summary>Whether hits that would mini-crit crit instead when the carrier deals them.</summary>
	bool CritsInsteadOfMiniCrits( bool held ) => false;

	/// <summary>Multiplies knockback from someone else's hit.</summary>
	float KnockbackScale( PlayerController carrier ) => 1;

	/// <summary>Multiplies the carrier's run speed.</summary>
	float RunSpeedScale => 1;

	/// <summary>Whether the carrier can't be set on fire.</summary>
	bool PreventsIgnite => false;

	/// <summary>Whether the carrier can't be healed past their maximum health.</summary>
	bool PreventsOverheal => false;

	/// <summary>Stops a backstab from <paramref name="knife"/> on the host, returning true if it was blocked.</summary>
	bool TryBlockBackstab( BaseCombatWeapon knife ) => false;

	/// <summary>Whether a resupply cabinet has something to restore for this item.</summary>
	bool NeedsResupply => false;

	/// <summary>Restores the item at a resupply cabinet, on the host.</summary>
	void Resupply() { }

	/// <summary>Jumps in mid-air on top of the class's own, such as the Atomizer's third jump.</summary>
	int ExtraAirJumps( bool held ) => 0;

	/// <summary>Multiplies how high the carrier jumps, such as the Winger's 25%.</summary>
	float JumpHeightScale( bool held ) => 1;

	/// <summary>Told on the carrier's machine when they jump in mid-air: 1 for the first jump off the ground, and so on.</summary>
	void OnAirJump( int jump ) { }

	/// <summary>Added to the carrier's maximum health, such as the Sandman's -15. Game modes apply it.</summary>
	float MaxHealthBonus => 0;

	/// <summary>Told on the host after the carrier hurts someone else.</summary>
	void OnCarrierDealtDamage( Component.IDamageable.DamageEvent e ) { }

	/// <summary>Told on the host after the carrier is hurt.</summary>
	void OnCarrierHurt( Component.IDamageable.DamageEvent e ) { }

	/// <summary>Multiplies damage the carrier takes from their own blasts, such as the Gunboats' 60% less.</summary>
	float SelfBlastDamageScale => 1;

	/// <summary>Multiplies healing the carrier gets from a Medic, such as the Equalizer's 90% less while it's out.</summary>
	float MedicHealScale( bool held ) => 1;
	/// <summary>
	/// Told on the swinger's machine as the carrier starts a melee swing, with the crit it rolled; returns the crit to use,
	/// such as a shield charge's crit at the end of a long charge.
	/// </summary>
	Tf2Crit OnCarrierSwing( Tf2Crit rolled, bool held ) => rolled;
}

/// <summary>Told on the host when a player is pushed by their own blast, as in a rocket jump.</summary>
public interface ITf2SelfBlastListener
{
	void OnSelfBlastPush( PlayerController player, Vector3 velocity );
}

/// <summary>Something that sets things passing through it on fire, such as a flamethrower's flames.</summary>
/// <remarks>Implemented by weapons.</remarks>
public interface ITf2FlameSource
{
	bool FlameNear( Vector3 position, float radius );
}

/// <summary>A projectile an airblast can turn around: it mini-crits once reflected, and a stickybomb is only pushed.</summary>
public interface ITf2Reflectable
{
	Tf2Crit Crit { get; set; }
	bool PushedNotReflected => false;
}

/// <summary>A launcher whose own blasts hurt its user less while airborne, like the Soldier's rocket launchers.</summary>
public interface ITf2BlastJumper
{
}

/// <summary>Lookups over <see cref="ITf2CarriedEffects"/>.</summary>
public static class Tf2Carried
{
	/// <summary>Every item <paramref name="character"/> carries that has carried effects, with whether it's held.</summary>
	public static IEnumerable<(ITf2CarriedEffects Effects, bool Held)> Of( GameObject character )
	{
		if ( character?.GetComponent<BaseInventoryComponent>() is not { } inventory ) yield break;
		var active = inventory.ActiveItem;
		foreach ( var item in inventory.Items )
			if ( item is ITf2CarriedEffects effects )
				yield return (effects, item == active);
	}

	public static float DamageTakenScale( GameObject character, DamageInfo info, Tf2Resist? kind ) =>
		Of( character ).Aggregate( 1f, ( scale, x ) => scale * x.Effects.DamageTakenScale( info, kind, x.Held ) );

	public static bool TakesMiniCrits( GameObject character ) => Of( character ).Any( x => x.Effects.TakesMiniCrits( x.Held ) );

	public static bool CritsInsteadOfMiniCrits( GameObject character ) => Of( character ).Any( x => x.Effects.CritsInsteadOfMiniCrits( x.Held ) );

	public static float KnockbackScale( PlayerController player ) =>
		Of( player.GameObject ).Aggregate( 1f, ( scale, x ) => scale * x.Effects.KnockbackScale( player ) );

	public static float RunSpeedScale( PlayerController player ) => Of( player.GameObject ).Aggregate( 1f, ( scale, x ) => scale * x.Effects.RunSpeedScale );

	public static bool PreventsIgnite( GameObject character ) => Of( character ).Any( x => x.Effects.PreventsIgnite );

	public static bool PreventsOverheal( GameObject character ) => Of( character ).Any( x => x.Effects.PreventsOverheal );

	public static bool TryBlockBackstab( GameObject victim, BaseCombatWeapon knife ) => Of( victim ).Any( x => x.Effects.TryBlockBackstab( knife ) );

	/// <summary>Jumps the player can make in mid-air on top of their class's own.</summary>
	public static int ExtraAirJumps( PlayerController player ) => Of( player.GameObject ).Sum( x => x.Effects.ExtraAirJumps( x.Held ) );

	/// <summary>Multiplies how high the player jumps.</summary>
	public static float JumpHeightScale( PlayerController player ) =>
		Of( player.GameObject ).Aggregate( 1f, ( scale, x ) => scale * x.Effects.JumpHeightScale( x.Held ) );

	/// <summary>Tells the player's items they jumped in mid-air, counting from 1. Game modes call it on the player's machine.</summary>
	public static void AirJumped( PlayerController player, int jump )
	{
		foreach ( var (effects, _) in Of( player.GameObject ).ToList() ) effects.OnAirJump( jump );
	}

	public static float SelfBlastDamageScale( GameObject character ) => Of( character ).Aggregate( 1f, ( scale, x ) => scale * x.Effects.SelfBlastDamageScale );

	/// <summary>Tells the character's items about a melee swing, returning the crit the swing lands with.</summary>
	public static Tf2Crit Swing( GameObject character, Tf2Crit rolled )
	{
		var crit = rolled;
		foreach ( var (effects, held) in Of( character ).ToList() )
		{
			var raised = effects.OnCarrierSwing( rolled, held );
			if ( raised > crit ) crit = raised;
		}
		return crit;
	}
	public static float MedicHealScale( GameObject character ) => Of( character ).Aggregate( 1f, ( scale, x ) => scale * x.Effects.MedicHealScale( x.Held ) );

	/// <summary>Added to the character's maximum health by what they carry.</summary>
	public static float MaxHealthBonus( GameObject character ) => Of( character ).Sum( x => x.Effects.MaxHealthBonus );

	public static bool FlameNear( Scene scene, Vector3 position, float radius ) =>
		scene.GetAllComponents<BaseCombatWeapon>().OfType<ITf2FlameSource>().Any( x => x.FlameNear( position, radius ) );
}

/// <summary>A weapon with an ÜberCharge meter, which the Pomson 6000's hits drain.</summary>
public interface ITf2ChargeMeter
{
	/// <summary>Takes up to <paramref name="amount"/> of the meter, as a fraction of a full charge. Host only.</summary>
	void DrainCharge( float amount );
}

/// <summary>A projectile the Short Circuit's orb can't destroy, such as a syringe.</summary>
public interface ITf2OrbProof { }
