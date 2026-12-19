namespace Source1.Tf2;

[Category( "Team Fortress 2" )]
public class Melee : MeleeWeapon
{
	[Property] public string Prefix { get; set; } = "";
	[Property] public float SmackDelay { get; set; } = 0.2f;
	[Property] public bool IsKnife { get; set; }
	internal bool IsBackstab { get; private set; }
	[Property] public bool IsWrench { get; set; }
	[Property] public Payload? Ball { get; set; }

	protected string Variant => (Setup.Data as WeaponData)?.Item?.Name;
	/// <summary>The holder's team: a player's when they're on one, a TF2 character's, else the team the weapon was spawned for.</summary>
	internal bool Blue => GetComponentInParent<PlayerController>() is { } holder && Tf2Teams.HasTeam( holder ) ? Tf2Teams.IsBlue( holder ) : Holder is Character npc ? npc.Blue : (Setup.Data as WeaponData)?.Blue == true;
	bool Fists => HoldType == WeaponHolds.Fists;
	bool Slap => Prefix == "slap_";
	bool SingleSwing => Prefix == "melee_allclass_" && HoldType != WeaponHolds.MeleeTwoHanded;
	bool _backhand, _raised, _spent;
	TimeUntil? _contact, _launch;
	TimeUntil _checkBack;

	internal override bool ShouldPlayIdle => !_raised;
	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences
	{
		get
		{
			if ( IsKnife )
			{
				yield return (Prefix + "stab_b", false);
				yield return (Prefix + "stab_c", false);
				yield return (Prefix + "backstab", false);
				yield return (Prefix + "backstab_up", false);
				yield return (Prefix + "backstab_idle", true);
				yield return (Prefix + "backstab_down", false);
			}
			else if ( Fists ) yield return (Prefix + "swing_right", false);
			else if ( Slap )
			{
				yield return ("slap2", false);
				yield return ("slap3", false);
			}
			else if ( !SingleSwing && Prefix != "gun_" ) yield return (Prefix + "swing_b", false);
		}
	}

	internal override string ViewTransition( WeaponClips clips, string current, AnimationPlayer player, bool reloading ) =>
		_raised && player.Finished && current == Prefix + "backstab_up" ? Prefix + "backstab_idle" : null;

	protected override void Think()
	{
		base.Think();
		if ( !IsKnife || IsDeploying || !CanAttack() || _checkBack > 0 ) return;
		_checkBack = 0.05f;
		var aim = AimRay;
		var raised = CanBackstab( aim, TraceSwing( aim ) );
		if ( raised == _raised ) return;
		_raised = raised;
		(WeaponModel as ViewModel)?.PlaySequence( Prefix + (raised ? "backstab_up" : "backstab_down") );
	}

	static bool CanBackstab( Ray aim, SceneTraceResult hit )
	{
		if ( !hit.Hit || !hit.GameObject.IsValid() ) return false;
		var player = hit.GameObject.GetComponentInParent<PlayerController>();
		var target = player?.GameObject ?? hit.GameObject.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject;
		if ( !target.IsValid() ) return false;
		var facing = (player.IsValid() ? player.EyeTransform.Forward : target.WorldRotation.Forward).WithZ( 0 ).Normal;
		var toward = (target.WorldPosition - aim.Position).WithZ( 0 ).Normal;
		var forward = aim.Forward.WithZ( 0 ).Normal;
		return toward.Dot( facing ) > 0 && toward.Dot( forward ) > 0.5f && forward.Dot( facing ) > -0.3f;
	}

	string SwingClip( bool right )
	{
		if ( Fists ) return Prefix + (right ? "swing_right" : "swing_left");
		if ( Slap ) return Game.Random.Int( 0, 2 ) switch { 0 => "slap", 1 => "slap2", _ => "slap3" };
		if ( IsBackstab ) return Prefix + "backstab";
		if ( IsKnife ) return Prefix + (Game.Random.Int( 0, 2 ) switch { 0 => "stab_a", 1 => "stab_b", _ => "stab_c" });
		if ( SingleSwing ) return Prefix + "swing";
		// Gunslinger's second swing and other weapons' third swings are critical attacks.
		return Prefix + (Prefix == "gun_" || Game.Random.Int( 0, 1 ) == 0 ? "swing_a" : "swing_b");
	}

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		if ( Fists || Slap ) ArmWearable.Fit( WorldModel, HolderRenderer );
	}

	public override void PrimaryAttack() => Swing( right: false );

	void Swing( bool right )
	{
		var aim = AimRay;
		var hit = IsKnife ? TraceSwing( aim ) : default;
		// The swing event, animation and damage all use the same knife trace.
		IsBackstab = IsKnife && CanBackstab( aim, hit );
		_raised = _backhand = false;
		SetNextPrimaryFire( SwingDelay );
		MeleeSwingEffects( aim.Position, aim.Project( Range ), right, true, SwingClip( right ), IsBackstab ? "burst" : "melee_miss" );
		if ( Attacker.IsValid() ) ITf2WeaponEvents.Post( x => x.OnAttacked( Attacker ) );

		// Spy checks and strikes immediately. Other weapons trace where the player aims at contact.
		if ( IsKnife ) Strike( aim, hit );
		else _contact = (TimeUntil)SmackDelay;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( IsProxy ) return;
		if ( _launch is { } launch && launch <= 0 )
		{
			_launch = null;
			Throw( AimRay );
		}
		if ( _contact is not { } contact || contact > 0 ) return;
		_contact = null;
		var aim = AimRay;
		Strike( aim, TraceSwing( aim ) );
		if ( Slap && !_backhand )
		{
			_backhand = true;
			_contact = (TimeUntil)0.3f;
		}
	}

	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( !shot.Hit || Application.IsDedicatedServer ) return;
		if ( !Character.TryImpact( shot, GetShotDirection( shot ), Damage ) ) base.OnShootImpact( shot );
	}

	void Strike( Ray aim, SceneTraceResult hit )
	{
		if ( !hit.Hit || !hit.GameObject.IsValid() ) return;
		if ( IsWrench && hit.GameObject.GetComponentInParent<Building>() is { } building && building.Blue == Blue )
		{
			if ( Holder is Character npc ) building.Wrench( npc.GameObject, npc.EyePosition );
			else Service( building );
			return;
		}
		if ( Slap ) SlapSound( hit.HitPosition, _backhand, Npcs.IsCharacter( hit.GameObject ) );
		ResolveSwing( aim, hit, impactOnly: true );
		if ( Variant == "ullapool_caber" ) Detonate( hit.HitPosition + hit.Normal * 2 );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Detonate( Vector3 point )
	{
		if ( _spent || Variant != "ullapool_caber" || !IsActive || point.Distance( AimRay.Position ) > Range + 32 ) return;
		_spent = true;
		LaunchedRound.Effect( point, "ExplosionCore_MidAir", "BaseExplosionEffect.Sound" );
		new Explosion { Source = GameObject, Attacker = Attacker, Position = point, Radius = 100, Damage = 75, ForceScale = 1 }
			.Spawn( playPrefabSound: false, playPrefabParticle: false );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void SlapSound( Vector3 position, bool backhand, bool flesh )
	{
		if ( Application.IsDedicatedServer ) return;
		var name = backhand ? "Weapon_Slap.BackHand" : "Weapon_Slap.OpenHand";
		if ( Sounds.Sound( flesh ? name : name + "HitWorld", "tf2" ) is { } sound ) Sound.Play( sound, position );
	}

	protected override void ApplySwing( SceneTraceResult contact, float damage )
	{
		if ( IsBackstab && contact.GameObject.GetComponentInParent<IDamageable>() is { } victim )
		{
			// The Razorback blocks one backstab, cracking and leaving the Spy unable to attack for 2 seconds (TF2 wiki).
			if ( Networking.IsHost && Wearable.WornWith( ((Component)victim).GameObject.Root, "set_blockbackstab_once" ) is { Ready: true } shield )
			{
				shield.Break( shield.Definition.Hook( "item_meter_charge_rate", 30 ) );
				SetNextPrimaryFire( 2 );
				LaunchedRound.Effect( contact.HitPosition, null, "Player.Spy_Shield_Break" );
				return;
			}
			damage = System.Math.Max( damage, victim.Health * 6 );
		}
		base.ApplySwing( contact, damage );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Service( Building building )
	{
		if ( IsWrench && building.IsValid() && HasOwner ) building.Wrench( Owner );
	}

	internal override bool UseDefaultMuzzleFlash => false;
	protected override bool WantsSecondaryAttack() => Fists ? Input.Down( "attack2" ) : (Ball.HasValue || IsWrench) && base.WantsSecondaryAttack();
	public override bool CanSecondaryAttack() => (Fists || Ball.HasValue || IsWrench) && !IsDeploying && CanAttack() && NextSecondaryFire <= 0;

	public override void SecondaryAttack()
	{
		if ( Fists ) { Swing( right: true ); return; }
		if ( IsWrench )
		{
			// Attack2 at one of your own buildings packs it up to carry with the Construction PDA, as in TF2.
			SetNextSecondaryFire( 0.5f );
			var tr = Scene.Trace.Ray( AimRay, 150 ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "trigger" ).Run();
			if ( tr.GameObject?.GetComponentInParent<Building>() is { } building ) BuildPda.RequestPickup( building.GameObject );
			return;
		}
		if ( Ball is not { } ball ) return;
		SetNextSecondaryFire( ball == Payload.Baseball ? 10 : 7.5f );
		SetNextPrimaryFire( 0.25f );
		MeleeSwingEffects( AimRay.Position, AimRay.Project( Range ), true, false, "wb_fire" );
		_launch = (TimeUntil)0.1f;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Throw( Ray ray )
	{
		if ( IsActive && HasOwner && Ball is { } ball )
		{
			Launcher.LaunchBall( this, ray, ball );
			Equipment.Play( "Weapon_BaseballBat.HitBall", ray.Position );
		}
	}

	protected override void OnHolstered()
	{
		_contact = _launch = null;
		_raised = false;
		base.OnHolstered();
	}
}
