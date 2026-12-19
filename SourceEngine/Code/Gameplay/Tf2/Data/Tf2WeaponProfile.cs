// Falloff and ramp-up values from TF: Source 2's data/weapons/*.tfweapon (https://github.com/FractureENT/TF-Source-3).
// Copyright (c) 2022 Amper Software. MIT License: see LICENSE-TFS2.txt in this folder.

namespace Source1.Tf2;

/// <summary>
/// How a TF2 weapon's damage scales, keyed by its TF2 class name. TF2's own weapon scripts in the mount already give
/// damage, clip size and fire rate (see WeaponSetup); what TF2 keeps in code instead is here: the distance ramp-up and
/// falloff limits and how the weapon rolls random crits.
/// </summary>
/// <param name="Rampup">Damage multiplier point blank. 1 means no ramp-up.</param>
/// <param name="Falloff">Damage multiplier at twice the optimal distance and beyond. 1 means no falloff.</param>
/// <param name="Crits">Which random crit rule the weapon uses.</param>
public readonly record struct Tf2WeaponProfile( float Rampup, float Falloff, Tf2CritKind Crits )
{
	public bool UsesDistance => Rampup != 1 || Falloff != 1;

	public static readonly Tf2WeaponProfile Melee = new( 1, 1, Tf2CritKind.Melee );
	public static readonly Tf2WeaponProfile NoCrits = new( 1, 1, Tf2CritKind.None );

	static readonly Dictionary<string, Tf2WeaponProfile> ByClass = new()
	{
		// Hitscan
		["tf_weapon_scattergun"] = new( 1.75f, 0.5f, Tf2CritKind.Ranged ),
		["tf_weapon_shotgun"] = new( 1.5f, 0.5f, Tf2CritKind.Ranged ),
		["tf_weapon_pistol"] = new( 1.5f, 0.5f, Tf2CritKind.RapidFire ),
		["tf_weapon_smg"] = new( 1.5f, 0.5f, Tf2CritKind.RapidFire ),
		["tf_weapon_minigun"] = new( 1.5f, 0.5f, Tf2CritKind.RapidFire ),
		["tf_weapon_revolver"] = new( 1.5f, 0.5f, Tf2CritKind.Ranged ),
		["tf_weapon_sniperrifle"] = new( 1, 1, Tf2CritKind.None ), // crits come from headshots instead
		// Projectiles
		["tf_weapon_rocketlauncher"] = new( 1.25f, 0.5f, Tf2CritKind.Ranged ),
		["tf_weapon_syringegun"] = new( 1.5f, 0.5f, Tf2CritKind.RapidFire ),
		["tf_weapon_grenadelauncher"] = new( 1, 1, Tf2CritKind.Ranged ),
		["tf_weapon_stickybomblauncher"] = new( 1, 1, Tf2CritKind.Ranged ),
		["tf_weapon_flamethrower"] = new( 1, 1, Tf2CritKind.RapidFire ),
		// Engineer unlocks, from the TF2 wiki's damage tables
		["tf_weapon_drg_pomson"] = new( 1.2f, 0.53f, Tf2CritKind.Ranged ),
		["tf_weapon_shotgun_building_rescue"] = new( 1.5f, 0.525f, Tf2CritKind.Ranged ),
		["tf_weapon_mechanical_arm"] = new( 1, 1, Tf2CritKind.Ranged ),
		// Melee
		["tf_weapon_bat"] = Melee,
		["tf_weapon_shovel"] = Melee,
		["tf_weapon_fireaxe"] = Melee,
		["tf_weapon_bottle"] = Melee,
		["tf_weapon_fists"] = Melee,
		["tf_weapon_wrench"] = Melee,
		["tf_weapon_bonesaw"] = Melee,
		["tf_weapon_kukri"] = Melee,
		["tf_weapon_knife"] = Melee, // backstabs are separate and always crit
		// No damage of their own
		["tf_weapon_medigun"] = NoCrits,
	};

	/// <summary>The profile for a TF2 weapon class name, or a plain ranged weapon for one that isn't listed.</summary>
	public static Tf2WeaponProfile For( string weaponClass ) =>
		weaponClass is not null && ByClass.TryGetValue( weaponClass, out var profile ) ? profile : new( 1, 1, Tf2CritKind.Ranged );
}

public enum Tf2CritKind
{
	/// <summary>Never crits at random.</summary>
	None,
	/// <summary>Each shot rolls on its own: 2% to 12%.</summary>
	Ranged,
	/// <summary>Rolls once a second; a hit makes every shot for the next 2 seconds crit.</summary>
	RapidFire,
	/// <summary>Each swing rolls: 15% to 60%.</summary>
	Melee
}
