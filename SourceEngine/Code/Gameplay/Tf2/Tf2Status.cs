using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>Conditions TF2's weapons put on characters, as flags a character can carry at once.</summary>
[Flags]
/// <summary>The three kinds of damage the Vaccinator resists.</summary>
public enum Tf2Resist { Bullet, Blast, Fire }

[Flags]
public enum Tf2Cond
{
	None = 0,
	/// <summary>Invulnerable, from a Medi Gun's ÜberCharge.</summary>
	Ubercharged = 1 << 0,
	/// <summary>Every hit is a critical hit, from the Kritzkrieg.</summary>
	CritBoosted = 1 << 1,
	/// <summary>Every hit is at least a mini-crit, from the Buff Banner.</summary>
	MiniCritBoosted = 1 << 2,
	/// <summary>Soaked in Jarate: takes mini-crits.</summary>
	Jarated = 1 << 3,
	/// <summary>Soaked in Mad Milk: whoever hurts them heals.</summary>
	Milked = 1 << 4,
	/// <summary>Marked by the Fan O'War: takes mini-crits.</summary>
	MarkedForDeath = 1 << 5,
	/// <summary>Losing health over time, from the Tribalman's Shiv.</summary>
	Bleeding = 1 << 6,
	/// <summary>Afterburn: see <see cref="Tf2Status.Ignite"/>.</summary>
	Burning = 1 << 7,
	/// <summary>The Quick-Fix's Megaheal: knockback can't move them.</summary>
	Megaheal = 1 << 8,
	/// <summary>A Vaccinator beam's 10% resistance to bullets, blasts or fire.</summary>
	BulletResist = 1 << 9,
	BlastResist = 1 << 10,
	FireResist = 1 << 11,
	/// <summary>A Vaccinator bubble: 75% less damage of that kind, and no crits of it.</summary>
	BulletShield = 1 << 12,
	BlastShield = 1 << 13,
	FireShield = 1 << 14,
	/// <summary>Hit by Natascha: can't move faster than <see cref="Tf2Status.SlowedSpeed"/>.</summary>
	Slowed = 1 << 15,
	/// <summary>Bonk! Atomic Punch: takes no damage and can't attack.</summary>
	Bonked = 1 << 16,
	/// <summary>Slowed to a fraction of their speed, <see cref="Tf2Status.SpeedScale"/>: after Bonk!, or hit by a Sandman ball.</summary>
	Dazed = 1 << 17,
	/// <summary>Crit-a-Cola: mini-crits, and each attack marks the drinker for death.</summary>
	CritCola = 1 << 18,
	/// <summary>The Battalion's Backup: no crits or mini-crits taken, and 35% less damage (50% from sentries).</summary>
	Defended = 1 << 19,
	/// <summary>A speed boost, such as from the Disciplinary Action: see <see cref="Tf2Status.AdjustSpeed"/>.</summary>
	SpeedBoosted = 1 << 20,
	/// <summary>The Concheror: a speed boost, and 35% of the damage dealt comes back as health.</summary>
	Conched = 1 << 21,
	/// <summary>Soaked by the Gas Passer: the next damage from an enemy sets them alight for 10 seconds.</summary>
	Gassed = 1 << 22,
	/// <summary>The Buffalo Steak Sandvich: mini-crits, a speed boost, and 20% more damage taken (TF2 wiki).</summary>
	EnergyBuff = 1 << 23,
	/// <summary>Extra health on top of the maximum, such as the Dalokohs Bar's: see <see cref="Tf2Status.AddBonusHealth"/>.</summary>
	BonusHealth = 1 << 24,
	/// <summary>A Spy with the cloak on, which may still be fading in or out (see <see cref="Tf2SpyState.Invisibility"/>).</summary>
	Cloaked = 1 << 25,
	/// <summary>A Spy in disguise (see <see cref="Tf2SpyState.DisguiseClass"/>).</summary>
	Disguised = 1 << 26,
	/// <summary>A Spy who just feigned death with the Dead Ringer: takes less damage while it lasts.</summary>
	FeignDeath = 1 << 27,
}

/// <summary>
/// Timed conditions on players and NPCs. The host keeps the timers and applies the rules the TF2 wiki describes:
/// Jarate and a Fan O'War mark make hits mini-crits (1.35 times the damage), Mad Milk gives attackers 60% of the damage
/// back as health, and bleeding takes 4 health every half second. Every client gets each character's flags to show them:
/// the Über skin, Jarate's yellow and drips, overhead icons and crit and buff glows.
/// </summary>
public sealed partial class Tf2Status : GameObjectSystem<Tf2Status>, Component.IDamageable.IEvents, ITf2WeaponEvents
{
	public const float BleedDamage = 4, BleedInterval = 0.5f, BleedTime = 5, MilkHeal = 0.6f, MiniCritScale = 1.35f;

	sealed class Timer
	{
		/// <summary>Seconds left; below zero lasts until removed.</summary>
		public float Remaining;
		public GameObject Provider;
		public BaseCombatWeapon Weapon;
		public RealTimeUntil NextTick;
	}

	// Host: the timers. Everyone: the flags the host last sent, and the effects showing them.
	readonly Dictionary<GameObject, Dictionary<Tf2Cond, Timer>> _timers = new();
	readonly Dictionary<GameObject, Tf2Cond> _flags = new();
	readonly Dictionary<GameObject, Looks> _looks = new();
	// Host: damage soaked up under Bonk!, for the slow afterwards. Everyone: how slow each dazed character is.
	readonly Dictionary<GameObject, float> _bonkAbsorbed = new();
	readonly Dictionary<GameObject, (float Scale, float Cap)> _daze = new();
	readonly HashSet<GameObject> _lookTargets = new();
	RealTimeUntil _resend;

	sealed class Looks
	{
		public Tf2Cond Shown;
		public readonly Dictionary<Tf2Cond, GameObject> Effects = new();
		public string BaseSkin;
	}

	public Tf2Status( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishFixedUpdate, 1, Tick, "Tf2Status" );
		Listen( Stage.FinishUpdate, 20, UpdateLooks, "Tf2Status.Looks" );
	}

	/// <summary>Whether <paramref name="target"/> has the condition, on any machine.</summary>
	public static bool Has( GameObject target, Tf2Cond cond ) =>
		Current is { } system && target.IsValid() && system._flags.TryGetValue( target, out var flags ) && (flags & cond) != 0;

	/// <summary>How fast a <see cref="Tf2Cond.Slowed"/> character can move, in units a second.</summary>
	public const float SlowedSpeed = 180;

	/// <summary>The most a character's conditions let them move, or null for no limit. Game modes apply it to run speed.</summary>
	public static float? SpeedCap( GameObject target )
	{
		float? cap = Has( target, Tf2Cond.Slowed ) ? SlowedSpeed : null;
		if ( Daze( target ) is { Cap: < float.MaxValue } daze ) cap = MathF.Min( cap ?? float.MaxValue, daze.Cap );
		return cap;
	}

	/// <summary>
	/// A character's run speed under their conditions: sped up by a boost (40% faster, but at most 105 units a second more,
	/// which gives the TF2 wiki's speeds for every class), slowed by a daze, then capped by any slow. Game modes apply it.
	/// </summary>
	public static float AdjustSpeed( GameObject target, float speed )
	{
		if ( Has( target, Tf2Cond.SpeedBoosted | Tf2Cond.Conched | Tf2Cond.EnergyBuff ) ) speed = MathF.Min( speed * BoostScale, speed + BoostMax );
		speed *= SpeedScale( target );
		if ( SpeedCap( target ) is { } cap ) speed = MathF.Min( speed, cap );
		return speed;
	}

	public const float GasBurn = 10;
	public const float BoostScale = 1.4f, BoostMax = 105, ConchHeal = 0.35f, DefendedResist = 0.35f, DefendedSentryResist = 0.5f;

	/// <summary>Multiplies a character's run speed for their conditions, such as a daze. Game modes apply it.</summary>
	public static float SpeedScale( GameObject target ) => Daze( target )?.Scale ?? 1;

	static (float Scale, float Cap)? Daze( GameObject target ) =>
		Has( target, Tf2Cond.Dazed ) && Current is { } system && system._daze.TryGetValue( target, out var daze ) ? daze : null;

	/// <summary>
	/// Slows <paramref name="target"/> for <paramref name="seconds"/> on the host: to <paramref name="scale"/> of their speed,
	/// and no faster than <paramref name="cap"/> units a second if one is given.
	/// </summary>
	public static void Daze( GameObject target, float seconds, float scale, float? cap = null, GameObject provider = null, BaseCombatWeapon weapon = null )
	{
		if ( Has( target, Tf2Cond.Ubercharged | Tf2Cond.Bonked ) ) return;
		ApplyDaze( target, seconds, scale, cap, provider, weapon );
	}

	static void ApplyDaze( GameObject target, float seconds, float scale, float? cap, GameObject provider, BaseCombatWeapon weapon )
	{
		if ( Current is null || !Networking.IsHost || !target.IsValid() ) return;
		var limit = cap ?? float.MaxValue;
		// A stronger slow isn't weakened by a lighter one.
		if ( Daze( target ) is { } old ) { scale = MathF.Min( scale, old.Scale ); limit = MathF.Min( limit, old.Cap ); }
		SendDaze( target, scale, limit );
		Add( target, Tf2Cond.Dazed, seconds, provider, weapon );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void SendDaze( GameObject target, float scale, float cap )
	{
		if ( Current is { } system && target.IsValid() ) system._daze[target] = (scale, cap);
	}

	/// <summary>Bonk!'s slow afterwards: 25% for a little damage soaked up, rising to 50% at 200 (TF2 wiki).</summary>
	public const float BonkSlowTime = 5, BonkSlowMin = 0.25f, BonkSlowMax = 0.5f, BonkSlowFullAt = 200;

	void BonkEnded( GameObject target )
	{
		var absorbed = _bonkAbsorbed.GetValueOrDefault( target );
		_bonkAbsorbed.Remove( target );
		var slow = BonkSlowMin + (BonkSlowMax - BonkSlowMin) * Math.Clamp( absorbed / BonkSlowFullAt, 0, 1 );
		// Bonk! is still on the flags as it ends, so this skips the immunity check.
		ApplyDaze( target, BonkSlowTime, 1 - slow, null, null, null );
	}

	/// <summary>Crit-a-Cola: every attack while it lasts marks the drinker for death for 5 seconds.</summary>
	public const float CritColaMark = 5;

	void ITf2WeaponEvents.OnAttacked( GameObject attacker )
	{
		if ( Has( attacker, Tf2Cond.CritCola ) ) Attacked( attacker );
	}

	[Rpc.Host]
	static void Attacked( GameObject attacker )
	{
		if ( attacker.IsValid() && Has( attacker, Tf2Cond.CritCola ) ) Add( attacker, Tf2Cond.MarkedForDeath, CritColaMark, attacker );
	}

	public static Tf2Cond Of( GameObject target ) =>
		Current is { } system && target.IsValid() && system._flags.TryGetValue( target, out var flags ) ? flags : Tf2Cond.None;

	/// <summary>
	/// Gives <paramref name="target"/> a condition on the host for <paramref name="seconds"/>, or keeps it longer if they
	/// already have it. Below zero it lasts until <see cref="Remove"/>. An ÜberCharged character can't be soaked, marked or cut.
	/// </summary>
	public static void Add( GameObject target, Tf2Cond cond, float seconds, GameObject provider = null, BaseCombatWeapon weapon = null )
	{
		if ( Current is not { } system || !Networking.IsHost || !target.IsValid() ) return;
		const Tf2Cond debuffs = Tf2Cond.Jarated | Tf2Cond.Milked | Tf2Cond.Gassed | Tf2Cond.MarkedForDeath | Tf2Cond.Bleeding;
		if ( (cond & debuffs) != 0 && Has( target, Tf2Cond.Ubercharged ) ) return;
		if ( !system._timers.TryGetValue( target, out var timers ) ) system._timers[target] = timers = new();
		if ( !timers.TryGetValue( cond, out var timer ) ) timers[cond] = timer = new Timer { NextTick = BleedInterval };
		timer.Remaining = seconds < 0 || timer.Remaining < 0 ? -1 : MathF.Max( timer.Remaining, seconds );
		timer.Provider = provider;
		timer.Weapon = weapon;
		system.Publish( target );
	}

	public static void Remove( GameObject target, Tf2Cond cond )
	{
		if ( Current is not { } system || !Networking.IsHost || !target.IsValid() ) return;
		if ( system._timers.TryGetValue( target, out var timers ) && timers.Remove( cond ) ) system.Publish( target );
	}

	/// <summary>Who gave the condition, such as the Pyro whose flames are burning them.</summary>
	public static GameObject ProviderOf( GameObject target, Tf2Cond cond ) =>
		Current is { } system && system._timers.TryGetValue( target, out var timers ) && timers.TryGetValue( cond, out var timer ) ? timer.Provider : null;

	void Publish( GameObject target )
	{
		var flags = Tf2Cond.None;
		if ( _timers.TryGetValue( target, out var timers ) )
			foreach ( var cond in timers.Keys ) flags |= cond;
		if ( _flags.GetValueOrDefault( target ) == flags ) return;
		SendFlags( target, flags );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void SendFlags( GameObject target, Tf2Cond flags )
	{
		if ( Current is not { } system || !target.IsValid() ) return;
		var before = system._flags.GetValueOrDefault( target );
		if ( flags == Tf2Cond.None ) system._flags.Remove( target );
		else system._flags[target] = flags;
		if ( !Application.IsDedicatedServer ) ConditionSounds( target, before, flags );
	}

	/// <summary>TF2's sounds as a condition starts or ends.</summary>
	static void ConditionSounds( GameObject target, Tf2Cond before, Tf2Cond after )
	{
		var added = after & ~before;
		var removed = before & ~after;
		void Play( string name )
		{
			if ( Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, target.WorldPosition );
		}
		if ( (added & Tf2Cond.CritBoosted) != 0 ) Play( "TFPlayer.CritBoostOn" );
		if ( (removed & Tf2Cond.CritBoosted) != 0 ) Play( "TFPlayer.CritBoostOff" );
		if ( (added & Tf2Cond.MarkedForDeath) != 0 ) Play( "Weapon_Marked_for_Death.Initial" );
		if ( (added & Tf2Cond.MiniCritBoosted) != 0 ) Play( "Weapon_BuffBanner.BuffOn" );
		if ( (removed & Tf2Cond.MiniCritBoosted) != 0 ) Play( "Weapon_BuffBanner.BuffOff" );
		if ( (added & Tf2Cond.Megaheal) != 0 ) Play( "TFPlayer.MegaHealOn" );
		if ( (removed & Tf2Cond.Megaheal) != 0 ) Play( "TFPlayer.MegaHealOff" );
		const Tf2Cond shields = Tf2Cond.BulletShield | Tf2Cond.BlastShield | Tf2Cond.FireShield;
		if ( (added & shields) != 0 ) Play( "WeaponMedigun_Vaccinator.InvulnerableOn" );
		if ( (removed & shields) != 0 && (after & shields) == 0 ) Play( "WeaponMedigun_Vaccinator.InvulnerableOff" );
	}

	void Tick()
	{
		if ( !Networking.IsHost || Scene.IsEditor ) return;
		HealthTick();
		AttributeTick();
		foreach ( var (target, timers) in _timers.ToList() )
		{
			if ( !target.IsValid() || Npcs.HealthOf( target ) is not { Health: > 0 } )
			{
				_timers.Remove( target );
				if ( target.IsValid() ) Publish( target );
				else _flags.Remove( target );
				continue;
			}
			foreach ( var (cond, timer) in timers.ToList() )
			{
				if ( cond == Tf2Cond.Bleeding && timer.NextTick <= 0 )
				{
					timer.NextTick = BleedInterval;
					Bleed( target, timer );
				}
				if ( timer.Remaining < 0 ) continue;
				timer.Remaining -= Time.Delta;
				if ( timer.Remaining > 0 ) continue;
				timers.Remove( cond );
				if ( cond == Tf2Cond.Bonked ) BonkEnded( target );
			}
			if ( timers.Count == 0 ) _timers.Remove( target );
			Publish( target );
		}
		// Players who join late get everyone's conditions.
		if ( _resend <= 0 )
		{
			_resend = 2;
			foreach ( var (target, flags) in _flags.ToList() )
				if ( target.IsValid() ) SendFlags( target, flags );
			foreach ( var (target, daze) in _daze.ToList() )
			{
				if ( !target.IsValid() || !HostHas( target, Tf2Cond.Dazed ) ) { _daze.Remove( target ); continue; }
				SendDaze( target, daze.Scale, daze.Cap );
			}
		}
	}

	static void Bleed( GameObject target, Timer timer )
	{
		var position = target.WorldPosition + Vector3.Up * 48;
		var info = new DamageInfo { Damage = BleedDamage, Position = position, Attacker = timer.Provider.IsValid() ? timer.Provider : target,
			Weapon = timer.Weapon.IsValid() ? timer.Weapon.GameObject : null };
		info.Tags.Add( "bleed" );
		foreach ( var victim in target.GetComponents<Component.IDamageable>() ) victim.OnDamage( info );
		BleedEffect( position );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BleedEffect( Vector3 position )
	{
		if ( !Application.IsDedicatedServer ) MountedEffects.Spawn( "blood_impact_red_01", new Transform( position ), "tf2" );
	}

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || !e.Victim.IsValid() || e.DamageInfo is not { } info ) return;
		if ( IsInvulnerable( e.Victim ) )
		{
			e.Cancelled = true;
			return;
		}
		// Bonk! soaks up everything, bleeding and afterburn included; how much counts toward the slow afterwards.
		if ( Has( e.Victim, Tf2Cond.Bonked ) )
		{
			_bonkAbsorbed[e.Victim] = _bonkAbsorbed.GetValueOrDefault( e.Victim ) + e.AcceptedDamage;
			e.Cancelled = true;
			return;
		}
		// Crit-a-Cola: hurting someone marks the drinker for death.
		if ( info.Attacker?.GetComponentInParent<PlayerController>()?.GameObject is { } dealer && dealer.Root != e.Victim.Root && Has( dealer, Tf2Cond.CritCola ) )
			Add( dealer, Tf2Cond.MarkedForDeath, CritColaMark, dealer );
		AttributeDamage( e, info );
		MiniCrit( e, info );
		DistanceDamage( e, info );
		Defend( e, info );
		Resist( e, info );
		if ( Has( e.Victim, Tf2Cond.EnergyBuff ) && !SelfInflicted( e, info ) ) e.AcceptedDamage *= EnergyBuffTaken;
		SoakBonusHealth( e );
	}

	/// <summary>Jarate and a mark turn any hit from someone else that isn't already a crit into a mini-crit.</summary>
	static void MiniCrit( Component.IDamageable.DamageEvent e, DamageInfo info )
	{
		if ( info.Tags.Has( Tf2DamageTags.Critical ) || info.Tags.Has( Tf2DamageTags.MiniCritical ) ) return;
		if ( SelfInflicted( e, info ) ) return;
		var dealer = DealerOf( info );
		var weapon = WeaponOf( info );
		// A crit-boosted attacker's hits crit, as do some weapons against some targets. Weapons that roll their own crits
		// tag the hit first and skip this.
		var crit = Current?.AttackCrit( weapon, dealer, info ) ?? Tf2Damage.Boost( dealer );
		var attribute = AttributeCrit( e, info, weapon, dealer );
		if ( attribute > crit ) crit = attribute;
		if ( crit == Tf2Crit.None && Has( e.Victim, Tf2Cond.Jarated | Tf2Cond.MarkedForDeath ) ) crit = Tf2Crit.Mini;
		if ( crit == Tf2Crit.None ) return;
		// The Bushwacka and Fan O'War crit whenever they would mini-crit; the Cow Mangler only ever mini-crits.
		if ( crit == Tf2Crit.Mini && ItemAttributes.Has( weapon, "minicrits_become_crits" ) ) crit = Tf2Crit.Full;
		if ( crit == Tf2Crit.Full && ItemAttributes.Has( weapon, "crits_become_minicrits" ) ) crit = Tf2Crit.Mini;
		var full = crit == Tf2Crit.Full;
		e.AcceptedDamage *= full ? Tf2Damage.CritMultiplier : MiniCritScale;
		info.Tags.Add( full ? Tf2DamageTags.Critical : Tf2DamageTags.MiniCritical );
		Tf2Damage.CritEffect( info.Position, !full );
	}

	/// <summary>The Battalion's Backup takes the crit off a hit, then resists what's left.</summary>
	static void Defend( Component.IDamageable.DamageEvent e, DamageInfo info )
	{
		if ( !Has( e.Victim, Tf2Cond.Defended ) || info.Attacker.IsValid() && info.Attacker.Root == e.Victim.Root ) return;
		if ( info.Tags.Has( Tf2DamageTags.Critical ) ) e.AcceptedDamage /= Tf2Damage.CritMultiplier;
		else if ( info.Tags.Has( Tf2DamageTags.MiniCritical ) ) e.AcceptedDamage /= MiniCritScale;
		var sentry = info.Attacker?.GetComponentInParent<SentryGun>().IsValid() == true;
		e.AcceptedDamage *= 1 - (sentry ? DefendedSentryResist : DefendedResist);
	}

	public const float PassiveResist = 0.1f, ShieldResist = 0.75f;

	/// <summary>The Vaccinator resistance and bubble conditions for one kind of damage.</summary>
	public static (Tf2Cond Passive, Tf2Cond Shield) ResistFlags( Tf2Resist kind ) => kind switch
	{
		Tf2Resist.Bullet => (Tf2Cond.BulletResist, Tf2Cond.BulletShield),
		Tf2Resist.Blast => (Tf2Cond.BlastResist, Tf2Cond.BlastShield),
		_ => (Tf2Cond.FireResist, Tf2Cond.FireShield)
	};

	/// <summary>Which Vaccinator resistance a hit counts against: bullets, explosions or fire.</summary>
	public static Tf2Resist? ResistKind( DamageInfo info ) =>
		info.Tags.Has( DamageTags.Bullet ) ? Tf2Resist.Bullet
		: info.Tags.Has( DamageTags.Explosion ) ? Tf2Resist.Blast
		: info.Tags.Has( "burn" ) ? Tf2Resist.Fire : null;

	/// <summary>A Vaccinator bubble takes 75% off a hit of its kind and cancels any crit; its beam alone takes 10%.</summary>
	static void Resist( Component.IDamageable.DamageEvent e, DamageInfo info )
	{
		if ( ResistKind( info ) is not { } kind ) return;
		var (passive, shield) = ResistFlags( kind );
		if ( Has( e.Victim, shield ) )
		{
			if ( info.Tags.Has( Tf2DamageTags.Critical ) ) e.AcceptedDamage /= Tf2Damage.CritMultiplier;
			else if ( info.Tags.Has( Tf2DamageTags.MiniCritical ) ) e.AcceptedDamage /= Tf2Damage.MiniCritMultiplier;
			e.AcceptedDamage *= 1 - ShieldResist;
		}
		else if ( Has( e.Victim, passive ) ) e.AcceptedDamage *= 1 - PassiveResist;
	}

	static bool SelfInflicted( Component.IDamageable.DamageEvent e, DamageInfo info ) => info.Attacker.IsValid() && info.Attacker.Root == e.Victim.Root;

	/// <summary>How much more damage the Buffalo Steak Sandvich's buff takes (TF2 wiki).</summary>
	public const float EnergyBuffTaken = 1.2f;

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || !e.Victim.IsValid() || e.AcceptedDamage <= 0 ) return;
		_lastHurt[e.Victim] = 0;
		if ( e.DamageInfo is { } hitInfo )
		{
			AttributeOnHit( e, hitInfo );
			// Random crit chances grow with recent damage that wasn't a crit.
			if ( !hitInfo.Tags.Has( Tf2DamageTags.Critical ) && !hitInfo.Tags.Has( Tf2DamageTags.MiniCritical ) && DealerOf( hitInfo ) is { } scorer && scorer.Root != e.Victim.Root )
				Tf2Damage.RecordDamage( scorer, e.AcceptedDamage, Tf2Crit.None );
			if ( hitInfo.Tags.Has( DamageTags.Explosion ) && e.Victim.GetComponent<PlayerController>() is { } launched ) Tf2Blast.Launched( launched );
		}
		var dealer = e.DamageInfo?.Attacker?.GetComponentInParent<PlayerController>()?.GameObject;
		if ( dealer.IsValid() && dealer.Root != e.Victim.Root )
		{
			if ( Has( dealer, Tf2Cond.Conched ) ) Tf2Hits.HealOwner( dealer, e.AcceptedDamage * ConchHeal );
		}
		// Gas Passer: any hit from an enemy lights the gas.
		if ( Has( e.Victim, Tf2Cond.Gassed ) && e.DamageInfo is { } gasHit && gasHit.Attacker.IsValid() && gasHit.Attacker.Root != e.Victim.Root )
		{
			Remove( e.Victim, Tf2Cond.Gassed );
			Ignite( e.Victim, gasHit.Attacker, null, GasBurn );
		}
		// Mad Milk: whoever hurts them gets 60% of it back.
		if ( Has( e.Victim, Tf2Cond.Milked ) && e.DamageInfo?.Attacker is { } attacker && attacker.Root != e.Victim.Root )
			Tf2Hits.HealOwner( attacker, e.AcceptedDamage * MilkHeal );
	}

	// ---- Looks, on every client ----

	/// <summary>The colour a character's body is tinted with for its conditions: Jarate's yellow.</summary>
	public static Color TintOf( GameObject target ) => Has( target, Tf2Cond.Jarated ) ? new Color( 1f, 0.85f, 0.2f ) : Color.White;

	void UpdateLooks()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor ) return;
		if ( _flags.Count == 0 && _looks.Count == 0 ) return;
		_lookTargets.Clear();
		foreach ( var target in _flags.Keys ) _lookTargets.Add( target );
		foreach ( var target in _looks.Keys ) _lookTargets.Add( target );
		foreach ( var target in _lookTargets )
		{
			if ( !target.IsValid() )
			{
				if ( _looks.Remove( target, out var gone ) ) foreach ( var effect in gone.Effects.Values ) effect?.Destroy();
				_flags.Remove( target );
				continue;
			}
			var flags = _flags.GetValueOrDefault( target );
			if ( !_looks.TryGetValue( target, out var looks ) )
			{
				if ( flags == Tf2Cond.None ) continue;
				_looks[target] = looks = new Looks();
			}
			if ( looks.Shown != flags ) Show( target, looks, flags );
			UpdateNpcBody( target, looks, flags );
			if ( flags == Tf2Cond.None && looks.Effects.Count == 0 && looks.BaseSkin is null ) _looks.Remove( target );
		}
	}

	void Show( GameObject target, Looks looks, Tf2Cond flags )
	{
		var player = target.GetComponent<PlayerController>();
		var blue = player.IsValid() ? Tf2Teams.HasTeam( player ) && Tf2Teams.IsBlue( player ) : target.Name.Contains( "blu", StringComparison.OrdinalIgnoreCase );
		var local = player.IsValid() && !player.IsProxy;
		var height = player.IsValid() ? player.CurrentHeight : target.GetBounds().Size.z;
		foreach ( var cond in Enum.GetValues<Tf2Cond>() )
		{
			if ( cond == Tf2Cond.None ) continue;
			var want = (flags & cond) != 0;
			if ( want == looks.Effects.ContainsKey( cond ) ) continue;
			if ( !want )
			{
				if ( looks.Effects.Remove( cond, out var old ) ) old?.Destroy();
				continue;
			}
			// The local player doesn't see their own overhead icons or the glow around them, as in TF2.
			var (name, offset) = cond switch
			{
				Tf2Cond.Jarated => ("peejar_drips", Vector3.Zero),
				Tf2Cond.Gassed => (blue ? "gas_can_drips_blue" : "gas_can_drips_red", Vector3.Zero),
				Tf2Cond.Milked => ("peejar_drips_milk", Vector3.Zero),
				Tf2Cond.MarkedForDeath when !local => ("mark_for_death", Vector3.Up * (height + 56)),
				Tf2Cond.CritBoosted when !local => (blue ? "critgun_weaponmodel_blu" : "critgun_weaponmodel_red", Vector3.Up * (height * 0.5f)),
				Tf2Cond.MiniCritBoosted => (blue ? "soldierbuff_blue_buffed" : "soldierbuff_red_buffed", Vector3.Zero),
				Tf2Cond.Megaheal => (blue ? "medic_megaheal_blue" : "medic_megaheal_red", Vector3.Zero),
				Tf2Cond.BulletResist when !local => ("medic_resist_bullet", Vector3.Up * (height + 24)),
				Tf2Cond.BlastResist when !local => ("medic_resist_blast", Vector3.Up * (height + 24)),
				Tf2Cond.FireResist when !local => ("medic_resist_fire", Vector3.Up * (height + 24)),
				Tf2Cond.BulletShield => ($"vaccinator_{(blue ? "blue" : "red")}_buff1", Vector3.Up * (height * 0.5f)),
				Tf2Cond.BlastShield => ($"vaccinator_{(blue ? "blue" : "red")}_buff2", Vector3.Up * (height * 0.5f)),
				Tf2Cond.FireShield => ($"vaccinator_{(blue ? "blue" : "red")}_buff3", Vector3.Up * (height * 0.5f)),
				Tf2Cond.Bonked => (blue ? "scout_dodge_blue" : "scout_dodge_red", Vector3.Zero),
				Tf2Cond.CritCola => (blue ? "soldierbuff_blue_buffed" : "soldierbuff_red_buffed", Vector3.Zero),
				Tf2Cond.Defended => (blue ? "soldierbuff_blue_buffed" : "soldierbuff_red_buffed", Vector3.Zero),
				Tf2Cond.SpeedBoosted or Tf2Cond.Conched => ("speed_boost_trail", Vector3.Zero),
				Tf2Cond.Dazed when !local => ("conc_stars", Vector3.Up * (height + 8)),
				_ => (null, Vector3.Zero)
			};
			var effect = (cond & Shields) != 0 ? Bubble( target, blue, height, local, name )
				: name is null ? null : MountedEffects.Attach( name, target, "tf2", new Transform( offset ) );
			looks.Effects[cond] = effect;
			// Jarate also shows its jar above the head.
			if ( cond == Tf2Cond.Jarated && !local && MountedEffects.Attach( "peejar_icon", target, "tf2", new Transform( Vector3.Up * (height + 24) ) ) is { } icon )
				icon.SetParent( effect.IsValid() ? effect : target );
		}
		looks.Shown = flags;
	}

	const Tf2Cond Shields = Tf2Cond.BulletShield | Tf2Cond.BlastShield | Tf2Cond.FireShield;

	/// <summary>
	/// A Vaccinator bubble: the team-coloured shield around the character, which the player inside doesn't see, and the
	/// resistance's sparkle.
	/// </summary>
	static GameObject Bubble( GameObject target, bool blue, float height, bool local, string sparkle )
	{
		var bubble = new GameObject( target, true, "Vaccinator bubble" ) { NetworkMode = NetworkMode.Never };
		bubble.LocalPosition = Vector3.Zero;
		if ( !local && Model.Load( "mount://tf2/models/effects/resist_shield/resist_shield.mdl.vmdl" ) is { IsError: false } model )
		{
			var renderer = bubble.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.MaterialGroup = blue ? "Skin 1" : "Skin 0";
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
		if ( MountedEffects.Attach( sparkle, target, "tf2", new Transform( Vector3.Up * (height * 0.5f) ) ) is { } effect ) effect.SetParent( bubble );
		return bubble;
	}

	/// <summary>
	/// NPCs have no player body to drive, so their Über skin and Jarate tint are set here. TF2 models carry the Über
	/// skins two after the team's (Skin 2 RED, Skin 3 BLU).
	/// </summary>
	static void UpdateNpcBody( GameObject target, Looks looks, Tf2Cond flags )
	{
		if ( target.GetComponent<PlayerController>().IsValid() ) return;
		if ( target.GetComponentInChildren<SkinnedModelRenderer>() is not { Model: { } model } renderer ) return;
		var uber = (flags & Tf2Cond.Ubercharged) != 0;
		if ( uber && looks.BaseSkin is null && model.MaterialGroupCount >= 4 )
		{
			looks.BaseSkin = renderer.MaterialGroup ?? "Skin 0";
			var team = looks.BaseSkin.EndsWith( '1' ) ? 1 : 0;
			renderer.MaterialGroup = $"Skin {team + 2}";
		}
		else if ( !uber && looks.BaseSkin is not null )
		{
			renderer.MaterialGroup = looks.BaseSkin;
			looks.BaseSkin = null;
		}
		var tint = TintOf( target );
		foreach ( var part in target.GetComponentsInChildren<ModelRenderer>() )
			if ( part.Tint != tint ) part.Tint = tint;
	}
}
