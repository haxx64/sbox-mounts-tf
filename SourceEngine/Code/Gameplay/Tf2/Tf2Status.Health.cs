using System;

namespace Source1.Tf2;

/// <summary>
/// The conditions that work on health: afterburn, ÜberCharge, overheal and its drain, and the Dalokohs Bar's bonus health.
/// Burning and ÜberCharge are ordinary <see cref="Tf2Cond"/> flags; this part only keeps what their handlers need between ticks.
/// </summary>
public sealed partial class Tf2Status
{
	/// <summary>A medigun heals to 150% of maximum health; the extra drains away over 15 seconds once it stops (TF2 wiki).</summary>
	public const float MaxBoost = 1.5f, BoostDrainTime = 15;
	/// <summary>An ÜberCharge stays on for a second after the beam lets go.</summary>
	public const float InvulnLinger = 1;
	/// <summary>Afterburn deals 4 every half second (TF2 wiki); weapons set how long it lasts.</summary>
	public const float BurnDamage = 4, BurnInterval = 0.5f;

	sealed class Fire
	{
		public RealTimeUntil Tick;
		public GameObject Source;
		public BaseCombatWeapon Weapon;
		/// <summary>Multiplies each tick: the burning weapon's mult_wpn_burndmg, such as the Degreaser's.</summary>
		public float Scale = 1;
	}

	readonly Dictionary<GameObject, RealTimeSince> _lastHurt = new();
	readonly Dictionary<GameObject, RealTimeSince> _lastHealed = new();
	readonly Dictionary<GameObject, float> _overhealCarry = new();
	readonly Dictionary<GameObject, Fire> _fires = new();
	readonly Dictionary<GameObject, float> _bonusHealth = new();
	static readonly Dictionary<GameObject, GameObject> _flames = new();

	// ---- Afterburn ----

	/// <summary>
	/// Sets <paramref name="target"/> alight on the host for at least <paramref name="seconds"/>, scaled by the weapon's
	/// burn time attribute; burning again refreshes it without stacking. Pyros, Übered characters and fireproof items don't burn.
	/// </summary>
	public static void Ignite( GameObject target, GameObject attacker, BaseCombatWeapon weapon, float seconds )
	{
		if ( Current is not { } self || !target.IsValid() || !Networking.IsHost || IsInvulnerable( target ) || Has( target, Tf2Cond.Bonked ) ) return;
		if ( Npcs.HealthOf( target ) is not { Health: > 0 } ) return;
		var player = target.GetComponent<PlayerController>();
		if ( player.IsValid() && Tf2Teams.ClassOf( player ) == "pyro" ) return;
		if ( ItemAttributes.HookCarried( target, "afterburn_immunity", 0 ) > 0 ) return;
		seconds = ItemAttributes.Hook( weapon, "mult_wpn_burntime", seconds );
		if ( seconds <= 0 ) return;
		if ( !self._fires.TryGetValue( target, out var fire ) )
		{
			self._fires[target] = fire = new Fire { Tick = BurnInterval };
			BurnEffect( target, true, player.IsValid() && Tf2Teams.IsBlue( player ) );
		}
		fire.Source = attacker;
		fire.Weapon = weapon;
		fire.Scale = ItemAttributes.Hook( weapon, "mult_wpn_burndmg", 1 );
		Add( target, Tf2Cond.Burning, seconds, attacker, weapon );
	}

	public static bool IsBurning( GameObject target ) => Current is { } self && target.IsValid() && self.HostHas( target, Tf2Cond.Burning );

	/// <summary>Puts the fire out, as airblast, a jar, an ÜberCharge or a resupply cabinet do.</summary>
	public static void Extinguish( GameObject target )
	{
		if ( Current is not { } self || !target.IsValid() || !Networking.IsHost ) return;
		Remove( target, Tf2Cond.Burning );
		self.StopBurning( target );
	}

	void StopBurning( GameObject target )
	{
		if ( _fires.Remove( target ) && target.IsValid() ) BurnEffect( target, false, false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BurnEffect( GameObject target, bool on, bool blue )
	{
		if ( !target.IsValid() || Application.IsDedicatedServer ) return;
		if ( _flames.Remove( target, out var old ) && old.IsValid() ) Component.ITemporaryEffect.DisableLoopingEffects( old );
		var sound = Sounds.Sound( on ? "Fire.Engulf" : "TFPlayer.FlameOut", "tf2" );
		if ( sound is not null ) Sound.Play( sound, target.WorldPosition );
		if ( !on ) return;
		// TF2 characters burn on their own body, in their team's colour.
		var character = target.GetComponent<Character>();
		var renderer = character?.Renderer?.GameObject ?? target.GetComponent<PlayerController>()?.Renderer?.GameObject ?? target;
		var flames = MountedEffects.Attach( blue || character is { Blue: true } ? "burningplayer_blue" : "burningplayer_red", renderer, "tf2" );
		if ( flames.IsValid() ) _flames[target] = flames;
	}

	void Burn()
	{
		foreach ( var (target, fire) in _fires.ToList() )
		{
			// The Burning timer ran out, or the target is gone, dead or underwater.
			if ( !target.IsValid() || !HostHas( target, Tf2Cond.Burning ) || Npcs.HealthOf( target ) is not { Health: > 0 }
				|| SourceWaterMap.IsUnderwater( Scene, Npcs.CapturePoint( target ) ) )
			{
				if ( target.IsValid() ) Remove( target, Tf2Cond.Burning );
				StopBurning( target );
				continue;
			}
			if ( fire.Tick > 0 ) continue;
			fire.Tick = BurnInterval;
			var hit = new DamageInfo
			{
				Damage = BurnDamage * fire.Scale,
				Position = target.WorldPosition + Vector3.Up * 40,
				Attacker = fire.Source.IsValid() ? fire.Source : target,
				Weapon = fire.Weapon.IsValid() ? fire.Weapon.GameObject : null
			};
			hit.Tags.Add( "burn" );
			hit.Tags.Add( "afterburn" );
			foreach ( var victim in target.GetComponents<Component.IDamageable>() ) victim.OnDamage( hit );
		}
	}

	// ---- Healing and ÜberCharge ----

	/// <summary>
	/// The most a medigun can heal this character to: 150% of their maximum, rounded down to a multiple of 5. What they
	/// carry can shrink the extra, such as the Razorback taking it all away (mult_patient_overheal_penalty).
	/// </summary>
	public static float MaxBuffedHealth( Component.IDamageable health, float boost = MaxBoost )
	{
		var penalty = health is Component part ? ItemAttributes.HookCarried( part.GameObject, "mult_patient_overheal_penalty", 1 ) : 1;
		return health.MaxHealth + MathF.Floor( health.MaxHealth * (boost - 1) * penalty / 5 ) * 5;
	}

	/// <summary>Seconds since <paramref name="target"/> last took damage, or a long time if never.</summary>
	public static float SinceDamaged( GameObject target ) =>
		Current is { } self && target.IsValid() && self._lastHurt.TryGetValue( target, out var since ) ? since : 999;

	/// <summary>Marks a medigun topping <paramref name="target"/> up, which holds off the overheal drain.</summary>
	internal static void Healed( GameObject target )
	{
		if ( Current is { } self && target.IsValid() ) self._lastHealed[target] = 0;
	}

	/// <summary>Keeps <paramref name="target"/> invulnerable for <see cref="InvulnLinger"/> more seconds, and puts out any fire.</summary>
	internal static void Invulnerable( GameObject target )
	{
		Add( target, Tf2Cond.Ubercharged, InvulnLinger );
		Extinguish( target );
	}

	/// <summary>Whether this character is under an ÜberCharge, on the host.</summary>
	public static bool IsInvulnerable( GameObject target ) => Current is { } self && target.IsValid() && self.HostHas( target, Tf2Cond.Ubercharged );

	/// <summary>Whether the host's timers have the condition, without waiting for the flags to be published.</summary>
	bool HostHas( GameObject target, Tf2Cond cond ) => _timers.TryGetValue( target, out var timers ) && timers.ContainsKey( cond );

	/// <summary>Overheal above maximum drains at a steady rate, so a full overheal is gone in 15 seconds.</summary>
	void DrainOverheal()
	{
		foreach ( var (target, healed) in _lastHealed.ToList() )
		{
			if ( !target.IsValid() || Npcs.HealthOf( target ) is not { Health: > 0 } health || health.Health <= health.MaxHealth )
			{
				_lastHealed.Remove( target );
				_overhealCarry.Remove( target );
				continue;
			}
			if ( healed < 0.2f ) continue;
			var carry = _overhealCarry.GetValueOrDefault( target ) + (MaxBuffedHealth( health ) - health.MaxHealth) / BoostDrainTime * Time.Delta;
			var lose = MathF.Floor( carry );
			_overhealCarry[target] = carry - lose;
			if ( lose > 0 ) health.Health = MathF.Max( health.MaxHealth, health.Health - lose );
		}
	}

	// ---- Bonus health ----

	/// <summary>
	/// Gives <paramref name="target"/> <paramref name="amount"/> extra health for <paramref name="seconds"/>, such as the
	/// Dalokohs Bar's 50. Sandbox's maximum health is read-only, so the bonus soaks up damage before normal health.
	/// </summary>
	public static void AddBonusHealth( GameObject target, float amount, float seconds )
	{
		if ( Current is not { } self || !Networking.IsHost || !target.IsValid() ) return;
		self._bonusHealth[target] = amount;
		Add( target, Tf2Cond.BonusHealth, seconds );
	}

	void SoakBonusHealth( Component.IDamageable.DamageEvent e )
	{
		if ( !HostHas( e.Victim, Tf2Cond.BonusHealth ) || !_bonusHealth.TryGetValue( e.Victim, out var bonus ) || bonus <= 0 ) return;
		var absorbed = MathF.Min( e.AcceptedDamage, bonus );
		_bonusHealth[e.Victim] = bonus - absorbed;
		e.AcceptedDamage -= absorbed;
	}

	void HealthTick()
	{
		Burn();
		DrainOverheal();
		foreach ( var gone in _lastHurt.Keys.Where( x => !x.IsValid() ).ToList() ) _lastHurt.Remove( gone );
		foreach ( var gone in _bonusHealth.Keys.Where( x => !x.IsValid() || !HostHas( x, Tf2Cond.BonusHealth ) ).ToList() ) _bonusHealth.Remove( gone );
		foreach ( var gone in _flames.Keys.Where( x => !x.IsValid() ).ToList() ) _flames.Remove( gone );
	}
}
