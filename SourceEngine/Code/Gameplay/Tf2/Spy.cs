using System;

namespace Source1.Tf2;

/// <summary>
/// The Spy's watch and disguises, kept on each player's <see cref="Tf2SpyState"/> by the host and shown through the
/// <see cref="Tf2Cond.Cloaked"/>, <see cref="Tf2Cond.Disguised"/> and <see cref="Tf2Cond.FeignDeath"/> conditions.
/// Attack2 with a Spy weapon out cloaks and uncloaks: a full meter lasts 10 seconds and refills in 30 (TF2 wiki).
/// A cloaked or fading Spy can't attack; attacking drops a disguise. The carried watch's attributes change the meter:
/// mult_cloak_meter_consume_rate, mult_cloak_meter_regen_rate, and set_weapon_mode 1 (Dead Ringer) or 2 (Cloak and
/// Dagger). Fade times are tuned by eye.
/// </summary>
public sealed class Tf2Spy : GameObjectSystem<Tf2Spy>, Component.IDamageable.IEvents
{
	public const float CloakDrain = 10, CloakRegen = 100 / 30f, FadeOut = 1, FadeIn = 2, DisguiseTime = 2;
	/// <summary>The Dead Ringer (TF2 wiki): the hit that sets it off is cut by 75%, then 65% less damage easing to 20% over 3 s.</summary>
	public const float FeignFirstHit = 0.25f, FeignStartResist = 0.35f, FeignEndResist = 0.8f, FeignTime = 3;

	readonly Dictionary<Tf2SpyState, (string Class, bool Blue, RealTimeUntil Done)> _disguising = new();
	readonly Dictionary<GameObject, RealTimeSince> _feigned = new();

	public Tf2Spy( Scene scene ) : base( scene )
	{
		// Before the player's own update, so a cloaked Spy's attack never reaches the weapon.
		Listen( Stage.StartUpdate, -1, ReadInput, "Tf2SpyInput" );
		Listen( Stage.FinishFixedUpdate, 0, Tick, "Tf2Spy" );
		Listen( Stage.FinishUpdate, 24, DrawMeter, "Tf2SpyMeter" );
	}

	static bool IsSpy( PlayerController player ) => Tf2SpyState.IsSpy( player );

	static BaseInventoryItem Held( PlayerController player ) => player.GameObject.GetComponent<BaseInventoryComponent>()?.ActiveItem;

	/// <summary>
	/// Whether attack2 is the cloak: always for a player whose class is Spy, and without classes while a weapon only
	/// the Spy can use is out (from the item schema's used_by_classes), so other weapons keep their own attack2.
	/// </summary>
	internal static bool HoldsSpyTool( PlayerController player )
	{
		if ( Tf2Teams.ClassOf( player ) == "spy" ) return true;
		return Held( player ) switch
		{
			DisguiseKit or SpyWatch => true,
			Component item when ItemAttributes.Of( item ) is { Classes: ["spy"] } => true,
			_ => false
		};
	}

	/// <summary>The watch <paramref name="player"/> carries, if any.</summary>
	internal static SpyWatch WatchOf( PlayerController player ) =>
		player?.GameObject.GetComponent<BaseInventoryComponent>()?.Items.OfType<SpyWatch>().FirstOrDefault();

	void ReadInput()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor ) return;
		var player = Tf2Teams.Local( Scene );
		if ( !player.IsValid() ) return;
		var blocked = Tf2SpyState.BlocksAttack( player );
		if ( blocked && (Input.Pressed( "attack1" ) || Input.Down( "attack1" )) )
			Input.ReleaseAction( "attack1" );
		if ( !IsSpy( player ) || Tf2Teams.Of( player ) is not { } state ) return;
		if ( !blocked && Input.Pressed( "attack1" ) && state.DisguiseClass is { Length: > 0 } && Held( player ) is Weapon { IsDeploying: false } weapon
			&& weapon is not DisguiseKit and not SpyWatch )
			DropDisguise();
		if ( Tf2Teams.Rules.MenuOpen || !HoldsSpyTool( player ) ) return;
		// The Disguise Kit's menu uses attack2 to close.
		if ( Held( player ) is DisguiseKit { MenuOpen: true } ) return;
		if ( !Input.Pressed( "attack2" ) ) return;
		Input.ReleaseAction( "attack2" );
		ToggleCloak();
	}

	static PlayerController Caller( Scene scene ) => scene.GetAllComponents<PlayerController>().FirstOrDefault( x =>
		Rpc.Caller is null || Rpc.Caller == Connection.Local ? !x.IsProxy : x.Network.Owner == Rpc.Caller );

	static void SetCloak( PlayerController player, bool on )
	{
		if ( on ) Tf2Status.Add( player.GameObject, Tf2Cond.Cloaked, -1, player.GameObject );
		else Tf2Status.Remove( player.GameObject, Tf2Cond.Cloaked );
		PlayerSound( player.GameObject, on ? "Player.Spy_Cloak" : "Player.Spy_UnCloak" );
	}

	[Rpc.Host]
	static void ToggleCloak()
	{
		var player = Caller( Game.ActiveScene );
		if ( !IsSpy( player ) || Tf2Teams.Of( player, create: true ) is not { } state ) return;
		var watch = WatchOf( player );
		if ( state.Cloaked )
		{
			SetCloak( player, false );
			return;
		}
		// The Dead Ringer is readied rather than cloaking: the next hit taken sets it off.
		if ( watch is { Mode: SpyWatch.WatchMode.FeignDeath } )
		{
			watch.Ready = !watch.Ready;
			PlayerSound( player.GameObject, watch.Ready ? "Player.Spy_Cloak" : "Player.Spy_UnCloak" );
			return;
		}
		// The stock watch needs a full meter to start; the Cloak and Dagger only needs some.
		if ( state.Invisibility <= 0 && state.CloakMeter >= (watch is { Mode: SpyWatch.WatchMode.Movement } ? 1 : 100) )
			SetCloak( player, true );
	}

	/// <summary>Starts a disguise as <paramref name="cls"/> on the given team. Empty removes it.</summary>
	[Rpc.Host]
	public static void Disguise( string cls, bool blue )
	{
		var player = Caller( Game.ActiveScene );
		if ( !IsSpy( player ) || Tf2Teams.Of( player, create: true ) is not { } state || Current is not { } system ) return;
		if ( string.IsNullOrEmpty( cls ) )
		{
			Undisguise( player );
			return;
		}
		// Your Eternal Reward requires a full cloak meter and spends it once the disguise completes.
		if ( ItemAttributes.HookCarried( player.GameObject, "mod_disguise_consumes_cloak", 0 ) > 0 && state.CloakMeter < 100 )
			return;
		system._disguising[state] = (cls, blue, DisguiseTime);
		PlayerSound( player.GameObject, "Player.Spy_Disguise" );
		DisguiseSmoke( player.GameObject, Tf2Teams.IsBlue( player ) );
	}

	/// <summary>Drops the disguise, as attacking does. Host only.</summary>
	public static void Undisguise( PlayerController player )
	{
		if ( !Networking.IsHost || Tf2Teams.Of( player ) is not { } state ) return;
		Current?._disguising.Remove( state );
		Tf2Status.Remove( player.GameObject, Tf2Cond.Disguised );
		if ( string.IsNullOrEmpty( state.DisguiseClass ) ) return;
		state.DisguiseClass = "";
		DisguiseSmoke( player.GameObject, Tf2Teams.IsBlue( player ) );
	}

	[Rpc.Host]
	static void DropDisguise()
	{
		if ( Caller( Game.ActiveScene ) is { } player && IsSpy( player ) ) Undisguise( player );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlayerSound( GameObject player, string name )
	{
		if ( !Application.IsDedicatedServer && player.IsValid() && Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, player.WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void DisguiseSmoke( GameObject player, bool blue )
	{
		if ( Application.IsDedicatedServer || !player.IsValid() ) return;
		var effect = MountedEffects.Spawn( blue ? "spy_start_disguise_blue" : "spy_start_disguise_red", new Transform( player.WorldPosition ), "tf2" );
		if ( effect.IsValid() ) effect.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 3;
	}

	/// <summary>Adds cloak, as L'Etranger's hits and the Big Earner's kills do. Host only.</summary>
	internal static void AddCloak( GameObject player, float amount )
	{
		if ( Networking.IsHost && player?.GetComponent<PlayerController>() is { } controller && Tf2Teams.Of( controller ) is { } state )
			state.CloakMeter = Math.Clamp( state.CloakMeter + amount, 0, 100 );
	}

	void Tick()
	{
		if ( !Networking.IsHost || Scene.IsEditor ) return;
		var dt = Time.Delta;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( Tf2Teams.Of( player ) is not { } state ) continue;
			var spy = IsSpy( player );
			if ( !spy || Npcs.HealthOf( player.GameObject ) is not { Health: > 0 } )
			{
				if ( state.Cloaked ) Tf2Status.Remove( player.GameObject, Tf2Cond.Cloaked );
				if ( state.Invisibility != 0 ) state.Invisibility = 0;
				if ( !spy && !string.IsNullOrEmpty( state.DisguiseClass ) ) Undisguise( player );
				if ( !spy && state.CloakMeter != 100 ) state.CloakMeter = 100;
				continue;
			}
			var watch = WatchOf( player );
			if ( state.Cloaked )
			{
				var drain = CloakDrain * ItemAttributes.HookCarried( player.GameObject, "mult_cloak_meter_consume_rate", 1 );
				// The Cloak and Dagger only drains while moving, faster the faster the Spy goes.
				if ( watch is { Mode: SpyWatch.WatchMode.Movement } )
				{
					var speed = player.Velocity.WithZ( 0 ).Length;
					drain *= speed < 5 ? 0 : Math.Clamp( speed / 320, 0.1f, 1 );
				}
				state.CloakMeter = MathF.Max( 0, state.CloakMeter - drain * dt );
				if ( state.CloakMeter <= 0 ) SetCloak( player, false );
			}
			else state.CloakMeter = MathF.Min( 100, state.CloakMeter + CloakRegen * ItemAttributes.HookCarried( player.GameObject, "mult_cloak_meter_regen_rate", 1 ) * dt );
			var target = state.Cloaked ? 1 : 0;
			var step = dt / (state.Cloaked ? FadeOut : FadeIn);
			var next = target > state.Invisibility ? MathF.Min( 1, state.Invisibility + step ) : MathF.Max( 0, state.Invisibility - step );
			if ( next != state.Invisibility ) state.Invisibility = next;
		}
		foreach ( var (state, pending) in _disguising.ToList() )
		{
			if ( !state.IsValid() )
			{
				_disguising.Remove( state );
				continue;
			}
			if ( pending.Done > 0 ) continue;
			_disguising.Remove( state );
			if ( state.Owner is { } owner && ItemAttributes.HookCarried( owner.GameObject, "mod_disguise_consumes_cloak", 0 ) > 0 )
			{
				if ( state.CloakMeter < 100 ) continue;
				state.CloakMeter = 0;
			}
			state.DisguiseClass = pending.Class;
			state.DisguiseBlue = pending.Blue;
			if ( state.Owner is { } disguised ) Tf2Status.Add( disguised.GameObject, Tf2Cond.Disguised, -1, disguised.GameObject );
		}
		foreach ( var (spy, since) in _feigned.ToList() )
		{
			if ( spy.IsValid() && since < FeignTime ) continue;
			_feigned.Remove( spy );
			if ( spy.IsValid() ) Tf2Status.Remove( spy, Tf2Cond.FeignDeath );
		}
	}

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || !e.Victim.IsValid() || e.Victim.GetComponent<PlayerController>() is not { } player ) return;
		if ( _feigned.TryGetValue( player.GameObject, out var since ) && since < FeignTime )
		{
			e.AcceptedDamage *= float.Lerp( FeignStartResist, FeignEndResist, since / FeignTime );
			return;
		}
		if ( WatchOf( player ) is not { Mode: SpyWatch.WatchMode.FeignDeath, Ready: true } ringer || Tf2Teams.Of( player ) is not { } state
			|| state.Cloaked || state.CloakMeter < 100 ) return;
		// Feigns death: cloaks at once with a burst of speed, for half the meter.
		ringer.Ready = false;
		_feigned[player.GameObject] = 0;
		var consume = ringer.Definition?.Has( "cloak_consume_on_feign_death_activate" ) == true
			? ringer.Definition.Hook( "cloak_consume_on_feign_death_activate", 1 )
			: 0.5f;
		state.CloakMeter *= 1 - consume;
		SetCloak( player, true );
		Tf2Status.Add( player.GameObject, Tf2Cond.FeignDeath, FeignTime, player.GameObject );
		Tf2Status.Add( player.GameObject, Tf2Cond.SpeedBoosted, FeignTime, player.GameObject );
		e.AcceptedDamage *= FeignFirstHit;
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		// L'Etranger refills the cloak on every hit (add_cloak_on_hit).
		if ( !Networking.IsHost || e.AcceptedDamage <= 0 || !e.Victim.IsValid() || !Npcs.IsCharacter( e.Victim )
			|| e.DamageInfo is not { } info || info.Attacker?.Root == e.Victim.Root
			|| info.Tags.Has( "afterburn" ) || info.Tags.Has( "bleed" ) ) return;
		if ( info.Weapon is { } weapon && weapon.GetComponent<BaseCombatWeapon>() is { } gun && ItemAttributes.Hook( gun, "add_cloak_on_hit", 0 ) is var cloak and > 0 )
			AddCloak( info.Attacker?.Root, cloak );
	}

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		// The Big Earner refills a third of the cloak on a kill (add_cloak_on_kill).
		if ( !Networking.IsHost || !death.Victim.IsValid() || !Npcs.IsCharacter( death.Victim )
			|| death.DamageInfo is not { } info || info.Attacker?.Root == death.Victim.Root
			|| info.Weapon?.GetComponent<BaseCombatWeapon>() is not { } weapon ) return;
		if ( ItemAttributes.Hook( weapon, "add_cloak_on_kill", 0 ) is var cloak and > 0 ) AddCloak( info.Attacker?.Root, cloak );
	}

	/// <summary>The local Spy's cloak meter, bottom right, while a Spy's weapon is out.</summary>
	void DrawMeter()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor || Scene.Camera is not { } camera ) return;
		if ( Tf2Teams.Local( Scene ) is not { } player || player.ThirdPerson || !IsSpy( player ) || !HoldsSpyTool( player ) ) return;
		if ( Tf2Teams.Of( player ) is not { } state ) return;
		using var painter = camera.BeginOverlay();
		var screen = camera.ScreenRect.Size;
		var label = state.DisguiseClass is { Length: > 0 } disguise ? $"{Tf2ClassNames.Find( disguise )?.Title ?? disguise}" : "CLOAK";
		Tf2Hud.CounterPanel( painter, screen, Tf2Teams.IsBlue( player ), null, label, row: 0, fill: state.CloakMeter / 100 );
	}
}

/// <summary>
/// A Spy watch from the item schema: the Invis Watch, Dead Ringer or Cloak and Dagger. It does nothing in the hand;
/// carrying it changes how the cloak works (see <see cref="Tf2Spy"/>).
/// </summary>
[Title( "TF2 Spy Watch" )]
[Category( "Team Fortress 2" )]
public sealed class SpyWatch : Weapon
{
	public enum WatchMode { Cloak, FeignDeath, Movement }

	/// <summary>The item's name in TF2's item schema, such as "The Dead Ringer".</summary>
	[Property] public string ItemName { get; set; }
	internal ItemDefinition Definition => ItemSchema.Find( ItemName );
	/// <summary>From set_weapon_mode: 1 is the Dead Ringer's feign death, 2 the Cloak and Dagger's movement cloak.</summary>
	public WatchMode Mode => Definition?.Hook( "set_weapon_mode", 0 ) switch { 1 => WatchMode.FeignDeath, 2 => WatchMode.Movement, _ => WatchMode.Cloak };
	/// <summary>A Dead Ringer readied with attack2.</summary>
	[Sync( SyncFlags.FromHost )] public bool Ready { get; internal set; }

	public override bool CanPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => false;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( WorldModel.IsValid() && WorldModel.Enabled ) WorldModel.Enabled = false;
	}

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions()
	{
		foreach ( var (schema, name, title) in new[] { ("TF_WEAPON_INVIS", "invis_watch", "Invisibility Watch"), ("The Dead Ringer", "dead_ringer", "Dead Ringer"),
			("The Cloak and Dagger", "cloak_and_dagger", "Cloak and Dagger") } )
		{
			var model = ItemSchema.Find( schema )?.Model ?? "models/weapons/v_models/v_watch_spy.mdl";
			foreach ( var definition in Tf2Teams.WeaponPair<SpyWatch>( 4, name, title, model, "models/weapons/c_models/c_spy_arms.mdl", w =>
			{
				w.ItemName = schema;
				w.DisplayName = title;
				w.HoldType = WeaponHolds.Item;
				w.UsesAmmo = false;
				w.UsesClips = false;
				w.UsableByNpcs = false;
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; v.Idle = "knife_idle"; v.Draw = "knife_draw"; } ) )
				yield return definition;
		}
	}
}

/// <summary>
/// The Spy's Disguise Kit, from tf_weapon_pda_spy. Taking it out opens TF2's disguise menu: 1 to 9 pick a class
/// (Scout, Soldier, Pyro, Demoman, Heavy, Engineer, Medic, Sniper, Spy), minus switches between the enemy's team and
/// your own, 0 removes the disguise. The kit then goes away again.
/// </summary>
[Title( "Disguise Kit" )]
[Category( "Team Fortress 2" )]
public sealed class DisguiseKit : Weapon
{
	static readonly string[] Classes = ["scout", "soldier", "pyro", "demo", "heavy", "engineer", "medic", "sniper", "spy"];
	static readonly string[] Keys = ["Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8", "Slot9"];

	bool _ownTeam;
	IDisposable _menuInput;
	public bool MenuOpen => IsActive && HasOwner && !Owner.IsProxy;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		Tf2Teams.WeaponPair<DisguiseKit>( 3, "pda_spy", "Disguise Kit", "models/weapons/w_models/w_cigarette_case.mdl",
			"models/weapons/v_models/v_pda_spy.mdl", w =>
			{
				w.DisplayName = "Disguise Kit";
				w.HoldType = WeaponHolds.Item;
				w.UsesClips = false;
				w.UsesAmmo = false;
				w.UsableByNpcs = false;
			}, v => { v.ReplaceHands = false; v.FieldOfView = 70; } );

	public override bool CanPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => false;
	public override void DrawCrosshair( Painter painter, Vector2 center ) { }

	protected override void OnEnabled()
	{
		base.OnEnabled();
		_menuInput = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, 0, ReadKeys, nameof( DisguiseKit ), "Pick a disguise with the number keys" );
	}

	protected override void OnDisabled()
	{
		_menuInput?.Dispose();
		_menuInput = null;
		base.OnDisabled();
	}

	void ReadKeys()
	{
		if ( !MenuOpen || IsDeploying ) return;
		if ( Input.Keyboard.Pressed( "-" ) || Input.Keyboard.Pressed( "minus" ) ) _ownTeam = !_ownTeam;
		if ( Input.Pressed( "attack2" ) || Input.Pressed( "Slot0" ) || Input.Keyboard.Pressed( "0" ) )
		{
			Input.ReleaseAction( "attack2" );
			if ( Input.Keyboard.Pressed( "0" ) || Input.Pressed( "Slot0" ) ) Tf2Spy.Disguise( "", false );
			PutAway();
			return;
		}
		for ( var i = 0; i < Keys.Length; i++ )
		{
			if ( !Input.Pressed( Keys[i] ) ) continue;
			Input.ReleaseAction( Keys[i] );
			var blue = Tf2Teams.IsBlue( Owner );
			Tf2Spy.Disguise( Classes[i], _ownTeam ? blue : !blue );
			PutAway();
			return;
		}
	}

	/// <summary>TF2 goes back to the last weapon once a disguise is picked.</summary>
	void PutAway()
	{
		var inventory = Owner?.GameObject.GetComponent<BaseInventoryComponent>();
		var back = inventory?.Items.FirstOrDefault( x => x != this && x is BaseCombatWeapon && x is not SpyWatch && x.GameObject.PrefabInstanceSource?.Contains( "/tf2/" ) == true );
		if ( back.IsValid() ) inventory.Switch( back, true );
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !MenuOpen ) return;
		var screen = crosshair * 2;
		var view = Tf2Hud.Layout.Centered( screen, -225, -80 );
		Tf2Hud.MenuBackground( painter, view, 0, 0, 450, 170 );
		var enemyBlue = !Tf2Teams.IsBlue( Owner );
		var showBlue = _ownTeam ? !enemyBlue : enemyBlue;
		Tf2Hud.Label( painter, $"DISGUISE AS {(showBlue ? "BLU" : "RED")}", view.Area( 20, 10, 410, 24 ), view.Units( 14 ), Tf2Hud.TanLight, TextFlag.Left );
		Tf2Hud.Label( painter, "[-] switch team   [0] remove   [right-click] cancel", view.Area( 20, 140, 410, 20 ), view.Units( 9 ), Tf2Hud.TanLight, TextFlag.Left, 400 );
		for ( var i = 0; i < Classes.Length; i++ )
		{
			var info = Tf2ClassNames.Find( Classes[i] );
			var x = 20 + (i % 5) * 84;
			var y = 40 + (i / 5) * 48;
			var area = view.Area( x, y, 78, 42 );
			Tf2Hud.Fill( painter, area, showBlue ? new Color( 0.3f, 0.38f, 0.5f, 0.9f ) : new Color( 0.62f, 0.19f, 0.18f, 0.9f ) );
			Tf2Hud.Label( painter, $"{i + 1}", view.Area( x + 4, y + 2, 20, 14 ), view.Units( 10 ), Tf2Hud.TanLight, TextFlag.Left );
			Tf2Hud.Label( painter, info?.Title ?? Classes[i], view.Area( x, y + 14, 78, 24 ), view.Units( 10 ), Color.White, TextFlag.Center );
		}
	}
}
