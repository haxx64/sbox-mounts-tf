using System;

namespace Source1.Tf2;

public sealed partial class Mount
{
	// The three secondary shotgun scripts ship with a different root key.
	private protected override string WeaponScriptBlock( string path ) => Path.GetFileNameWithoutExtension( path ) is
		"tf_weapon_shotgun_hwg" or "tf_weapon_shotgun_pyro" or "tf_weapon_shotgun_soldier" ? "fWeaponData" : base.WeaponScriptBlock( path );

	// The shared Spy arms tag only the sapper with generic draw and idle activities.
	// Let every item (including the sapper) use its own named sequences instead.
	internal override void ConfigureSequenceEvents( SourceModelSequenceData[] sequences )
	{
		foreach ( var sequence in sequences )
			if ( sequence.Name is "c_sapper_draw" or "c_sapper_idle" ) sequence.Activity = null;
	}

	internal override SourceModelWeaponData CreateWeaponData( VmtParameters script ) => new WeaponData();

	// TF2 shares a .ctx across items. Give each variant its own script identity so
	// shared arms or identical world models never select another item's settings.
	private protected override IEnumerable<(string Path, string Hud, SourceModelWeaponData Data)> WeaponDefinitions( VmtNode root, string path, SkillConfig skill )
	{
		if ( root is null ) yield break;
		var family = Path.GetFileNameWithoutExtension( path )["tf_weapon_".Length..];
		Item.ByScript.TryGetValue( family, out var items );
		if ( items is null || !items.Any( x => x.Name == family ) )
			yield return (path, "weapon", ReadWeaponScript( root, path, skill ));
		if ( items is null ) yield break;

		var script = new VmtParameters( root.Values, path );
		foreach ( var item in items )
		{
			// RED and BLU are separate spawn-menu entries, so each needs a script under its own entity name.
			foreach ( var blue in new[] { false, true } )
			{
				var data = (WeaponData)ReadWeaponScript( root, path, skill );
				data.ClassName = WeaponScriptClass( Tf2Teams.VariantName( item.Name, blue ) );
				data.Blue = blue;
				data.Configure( family, item, script );
				yield return ($"scripts/{data.ClassName}{Path.GetExtension( path )}", "weapon", data);
			}
		}
	}

	private protected override IEnumerable<EntityDefinition> WeaponDefinitions( IEnumerable<SourceModelWeaponData> scripts ) =>
		scripts.OfType<WeaponData>().Where( data => data.Item is not null ).SelectMany( data => data.Prefabs() ).Concat( Wearable.Definitions() );
}

internal sealed class WeaponData : SourceModelWeaponData
{
	internal Item Item { get; private set; }
	/// <summary>Whether this is the BLU spawn-menu entry of <see cref="Item"/>.</summary>
	internal bool Blue;
	/// <summary>The item's entry in TF2's item schema, whose attributes set its stats.</summary>
	internal ItemDefinition Definition { get; private set; }
	Loadout Arms;
	string Family;
	internal string Flash, Tracer, Brass;
	ShellEjection InstantBrass;
	internal override ShellEjection ShotBrass => InstantBrass;
	float Spread, SmackDelay;

	internal void Configure( string family, Item item, VmtParameters script )
	{
		Family = family;
		Item = item;
		Arms = Loadout.For( family, item.Name );
		Definition = ItemSchema.Find( item.Name ) ?? ItemSchema.Stock( "tf_weapon_" + family );
		if ( Definition is null ) Log.Warning( $"TF2 item {item.Name} has no items_game entry; using the mount's own multipliers." );
		PrintName = item.Title;
		// The original scripts predate the right-handed class arm models.
		BuiltRightHanded = true;
		WorldModel = item.Model;
		ViewModel = item.Name switch
		{
			"gunslinger" => item.Model,
			_ => $"models/weapons/c_models/c_{Arms.Class}_arms.mdl"
		};
		// The parachute and spellbook have no matching hand bones.
		if ( ViewModel != WorldModel && item.Name is not ("spellbook" or "base_jumper" or "fists") && ViewModel.StartsWith( "models/weapons/c_models/" ) )
			SeparateHandsModel = WorldModel;

		var damage = family switch
		{
			"sniperrifle" or "sniperrifle_classic" or "sniperrifle_decap" => 50,
			"drg_pomson" => 60,
			"rocketlauncher_fireball" => 25,
			"raygun" => 20,
			"cleaver" => 50,
			"spellbook" => 80,
			"medigun" when item.Name == "quick_fix" => 33.6f,
			_ => ScriptDamage ?? 0
		};
		PlayerDamage = NpcDamage = damage * Attribute( "mult_dmg", item.Damage );
		CycleTime = Arms.ToolType switch
		{
			Tool.Wrangler => 0.1f,
			not null => 0.3f,
			_ => Math.Max( 0.04f, script.Float( "TimeFireDelay", 0.8f ) * Attribute( "mult_postfiredelay", item.Delay ) )
		};
		Bullets = Arms.Round is null ? Scale( script.Integer( "BulletsPerShot", 1 ), Attribute( "mult_bullets_per_shot", item.Pellets ) ) : 1;
		SmackDelay = script.Float( "SmackDelay", 0.2f );
		Spread = MathF.Atan( script.Float( "Spread" ) ).RadianToDegree();
		Spread *= Attribute( "mult_spread_scale", 1 );
		if ( family == "medigun" ) Range = 450;
		if ( Arms.Reserve > 0 )
		{
			PrimaryAmmo ??= "TF_AMMO_PRIMARY";
			var reserve = Reserve( script );
			if ( family != "minigun" ) PrimaryReserveMax = reserve;
			if ( item.Name == "widowmaker" )
			{
				PrimaryAmmo = "TF_AMMO_METAL";
				ClipSize = -1;
			}
			else if ( family is "raygun" or "drg_pomson" or "particle_cannon" ) ClipSize = 4;
			else if ( ClipSize > 0 ) ClipSize = Scale( ClipSize, Attribute( "mult_clipsize", item.Clip ) );
			DefaultClip = item.Name == "beggars_bazooka" ? reserve : Math.Max( ClipSize, 0 ) + reserve;
			if ( Arms.Shells && script.Float( "TimeReload" ) is > 0 and var time ) ShellInsertTime = time * Attribute( "mult_reload_time", 1 ) * Attribute( "mult_reload_time_hidden", 1 );
			if ( family == "raygun" ) ShellInsertTime = 1f / 3;
		}
		else PrimaryAmmo = null;

		Flash = Arms.Round == Payload.Arrow ? null : script.String( "MuzzleFlashParticleEffect" );
		Tracer = script.String( "TracerEffect" );
		switch ( item.Name )
		{
			case "force_a_nature" or "shortstop" or "soda_popper":
				Flash = "muzzle_bignasty";
				Tracer = "bullet_bignasty_tracer01";
				break;
			case "machina":
				Flash = "dxhr_sniper_muzzleflash";
				Tracer = "dxhr_sniper_rail";
				break;
			case "short_circuit": Flash = "dxhr_sniper_fizzle"; break;
			case "cow_mangler_5000": Flash = "drg_cow_muzzleflash_normal"; break;
			case "manmelter": Flash = "drg_manmelter_muzzleflash"; break;
			case "righteous_bison": Flash = "drg_bison_muzzleflash"; break;
			case "pomson_6000": Flash = "drg_pomson_muzzleflash"; break;
		}
		if ( item.Name == "classic" ) Tracer = "tfc_sniper_distortion_trail";
		else if ( !string.IsNullOrEmpty( Tracer ) ) Tracer += "_red";
		if ( family != "minigun" && script.String( "BrassModel" ) is { Length: > 0 } brass )
		{
			Brass = brass;
			if ( script.Boolean( "DoInstantEjectBrass", true ) ) InstantBrass = new( brass, "eject_brass" );
		}

		if ( item.Swing is not null ) Sounds["melee_miss"] = item.Swing;
		if ( item.Hit is not null ) Sounds["melee_hit"] = item.Hit;
		if ( item.Reload is not null ) Sounds["reload"] = item.Reload;
		if ( item.Name == "beggars_bazooka" )
		{
			Sounds["reload_world"] = item.Reload;
			Sounds["reload"] = "Weapon_DumpsterRocket.Reload_FP";
		}
		if ( (item.Fire ?? Sounds.GetValueOrDefault( "melee_miss" )) is { } fire ) Sounds["single_shot"] = fire;
	}

	/// <summary>
	/// An attribute class's combined value on this item, from a base of 1. Without a schema entry it falls back to
	/// <paramref name="fallback"/>, the mount's own multiplier.
	/// </summary>
	float Attribute( string attributeClass, float fallback ) => Definition?.Hook( attributeClass, 1 ) ?? fallback;

	/// <summary>
	/// The spare ammo the item's class carries for the script's ammo type (scripts/playerclasses AmmoMax), changed by
	/// the item's max ammo attributes. Falls back to the loadout's number when the class script can't be read.
	/// </summary>
	int Reserve( VmtParameters script )
	{
		// mod_use_metal_ammo_type (the Widowmaker) fires the class's metal instead.
		var ammo = Definition?.Has( "mod_use_metal_ammo_type" ) == true ? "tf_ammo_metal"
			: script.String( "primary_ammo" )?.ToLowerInvariant() is { Length: > 0 } name && name != "none" ? name : "tf_ammo_primary";
		var pool = PlayerClasses.Get( Arms.Class )?.MaxAmmo( ammo ) ?? 0;
		if ( pool <= 0 ) return Arms.Reserve;
		var scale = ammo switch
		{
			"tf_ammo_primary" => Attribute( "mult_maxammo_primary", 1 ),
			"tf_ammo_secondary" => Attribute( "mult_maxammo_secondary", 1 ),
			"tf_ammo_metal" => Attribute( "mult_maxammo_metal", 1 ),
			_ => 1
		};
		return Math.Max( 1, (int)MathF.Round( pool * scale ) );
	}

	static int Scale( int count, float factor ) => Math.Max( 1, (int)MathF.Round( count * factor ) );

	internal IEnumerable<EntityDefinition> Prefabs()
	{
		if ( Arms.ToolType is { } tool ) return Set<Equipment>( WeaponBucket.Equipment, w => w.ActionType = tool );
		if ( Item.Name == "beggars_bazooka" ) return Set<BeggarsBazooka>( WeaponBucket.Primary, w =>
		{
			w.Round = Payload.Rocket;
			w.AutoReload = false;
			w.IncrementalReloading = true;
		} );
		if ( Arms.Round is { } round ) return Set<Launcher>( Arms.Hold == WeaponHolds.Throwable ? WeaponBucket.Explosive : WeaponBucket.Primary, w => w.Round = round );
		return Family switch
		{
			"shotgun_primary" when Item.Name == "widowmaker" => Set<Widowmaker>( WeaponBucket.ShotgunOrPrecision ),
			"minigun" => Set<Minigun>( WeaponBucket.Primary, w =>
			{
				w.SecondaryAutomatic = true;
				w.Prefix = Arms.Prefix;
				// The stock spin-up, scaled by mult_minigun_spinup_time (Natascha, Brass Beast, Tomislav).
				w.WindUpTime = 0.75f * Attribute( "mult_minigun_spinup_time", 1 );
				w.SoundSet = Item.Name switch
				{
					"natascha" => "Weapon_Minifun", "brass_beast" => "Weapon_Gatling",
					"tomislav" => "Weapon_Tomislav", "huo_long_heater" => "Dragon_Minigun",
					_ => "Weapon_Minigun"
				};
			} ),
			"flamethrower" => Set<FlameThrower>( WeaponBucket.Primary, w =>
			{
				w.ContinuousFireRate = true;
				// 20 ammo per airblast, scaled by mult_airblast_cost (Backburner, Degreaser). The Phlogistinator can't airblast.
				w.AirblastCost = Definition?.Has( "airblast_disabled" ) == true ? 0 : (int)MathF.Round( 20 * Attribute( "mult_airblast_cost", 1 ) );
				w.SoundSet = Item.Fire?.Split( '.' )[0];
				if ( Item.Name == "phlogistinator" ) w.FlameParticle = "drg_phlo_stream";
				if ( Item.Name == "rainblower" ) w.FlameParticle = "flamethrower_rainbow";
			} ),
			"medigun" => Set<MediGun>( WeaponBucket.Equipment, w => w.Boost = Item.Name switch
			{
				"kritzkrieg" => MedicBoost.Crits, "quick_fix" => MedicBoost.Healing, "vaccinator" => MedicBoost.Resistance,
				_ => MedicBoost.Invulnerability
			} ),
			"sniperrifle" or "sniperrifle_classic" or "sniperrifle_decap" => Set<SniperRifle>( WeaponBucket.ShotgunOrPrecision, w =>
			{
				w.Secondary = Weapon.SecondaryFires.Zoom;
				w.TracerFrequency = 1;
				w.SecondaryDelay = 0.3f;
			} ),
			_ when Item.Shield is not null => Set<Shield>( WeaponBucket.Melee, w =>
			{
				ConfigureMelee( w );
				w.ShieldModel = Item.Shield;
				w.HoldType = WeaponHolds.Melee;
			} ),
			_ when Arms.Reserve == 0 => Set<Melee>( WeaponBucket.Melee, ConfigureMelee ),
			_ => Set<Gun>( Arms.Hold switch { "shotgun" => WeaponBucket.ShotgunOrPrecision, "pistol" => WeaponBucket.Sidearm, _ => WeaponBucket.Primary } )
		};
	}

	void ConfigureMelee( Melee w )
	{
		w.Damage = PlayerDamage.Value;
		w.Range = Family is "sword" or "katana" ? 72 : 48;
		w.SwingDelay = w.MissSwingDelay = CycleTime.Value;
		w.IsWrench = Family is "wrench" or "robot_arm";
		w.Prefix = Arms.Prefix;
		w.SmackDelay = SmackDelay;
		w.IsKnife = Family == "knife";
		w.Ball = Family switch { "bat_wood" => Payload.Baseball, "bat_giftwrap" => Payload.Ornament, _ => null };
	}

	IEnumerable<EntityDefinition> Set<T>( WeaponBucket bucket, Action<T> configure = null ) where T : Weapon, new() =>
		EntityPrefab.WeaponSet<T>( "tf2", bucket, Tf2Teams.VariantName( Item.Name, Blue ), $"{Item.Title} ({(Blue ? "BLU" : "RED")})", WorldModel, ViewModel, w =>
		{
			w.DisplayName = Item.Title;
			w.GameObject.AddComponent<TeamSkin>().Blue = Blue;
			w.HoldType = Arms.Hold;
			// The stock fist and Gunslinger assets contain an entire pair of first-person arms.
			if ( Item.Name is "fists" or "gunslinger" ) w.WorldModelPrefab = null;
			if ( Arms.ToolType is Tool.Parachute or Tool.Thruster )
			{
				w.HoldType = WeaponHolds.None;
				w.HoldBone = "spine_2";
			}
			w.DeployTime = 0.5f;
			w.UsesAmmo = Arms.Reserve > 0;
			w.UsesClips = ClipSize > 0 && w.UsesAmmo;
			w.PrimaryDelay = CycleTime.Value;
			w.PrimaryAutomatic = Arms.ToolType is null or Tool.Wrangler;
			w.SecondaryDelay = 0.2f;
			if ( w is Gun and not (Minigun or Equipment or MediGun or FlameThrower) ) w.MuzzleFlashParticle = Flash;
			w.UsableByNpcs = w is Gun and not (Launcher or Equipment or FlameThrower or MediGun or Minigun);
			w.Ballistics = w.Ballistics with { Damage = PlayerDamage.Value, Pellets = Bullets.Value, Range = Range ?? 8192, Radius = 0, SpreadBase = Spread, SpreadGrowth = 0 };
			configure?.Invoke( w );
		}, view =>
		{
			Arms.Configure( view, Item.Name );
			view.GameObject.AddComponent<TeamSkin>().Blue = Blue;
			view.MuzzleAttachment = Item.Name == "iron_curtain" ? "muzzle_firstperson" : "muzzle";
			view.ShellAttachment = "eject_brass";
			// The standard reload role is for other players. Our arms supply timed first-person sounds.
			view.UseScriptReloadSound = Item.Reload is not null;
			if ( Arms.Round == Payload.Rocket && Item.Reload is not null ) view.ReloadSoundEvent = "Weapon_RPG.Reload";
		}, worldGrip: Arms.WorldGrip );
}
