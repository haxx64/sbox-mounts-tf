// Damage rules adapted from TF: Source 2's GameRules/Damage.cs and WeaponBase.Criticals.cs
// (https://github.com/FractureENT/TF-Source-3). Copyright (c) 2022 Amper Software. MIT License: see LICENSE-TFS2.txt.
// Changed from TF: Source 2 to match TF2: the distance curve is spline-remapped on each side of the optimal distance,
// crits ignore distance entirely, mini-crits ignore only falloff, and random crits are rolled (TF: Source 2 had them off).

using System;
using System.Runtime.CompilerServices;
using Sandbox.Npcs;

namespace Source1.Tf2;

public static class Tf2DamageTags
{
	public const string Critical = "critical";
	public const string MiniCritical = "mini_critical";
}

public enum Tf2Crit { None, Mini, Full }

/// <summary>TF2's shared damage rules: distance ramp-up and falloff, crits, mini-crits and random crit rolls.</summary>
public static partial class Tf2Damage
{
	public const float CritMultiplier = 3f;
	public const float MiniCritMultiplier = 1.35f;
	/// <summary>Damage is exactly the base damage at this distance. Ramp-up peaks at 0, falloff bottoms out at twice this.</summary>
	public const float OptimalDistance = 512f;

	[ConVar( "tf_weapon_criticals", ConVarFlags.Server | ConVarFlags.Replicated, Help = "Whether TF2 weapons can crit at random." )]
	public static bool RandomCrits { get; set; } = true;

	/// <summary>The damage one hit deals, after distance and crits.</summary>
	public static float Scale( float damage, float distance, Tf2WeaponProfile profile, Tf2Crit crit )
	{
		if ( crit == Tf2Crit.Full ) return damage * CritMultiplier;
		var distanceScale = profile.UsesDistance ? DistanceScale( distance, profile ) : 1f;
		if ( crit == Tf2Crit.Mini ) return damage * Math.Max( 1f, distanceScale ) * MiniCritMultiplier;
		return damage * distanceScale;
	}

	/// <summary>TF2's distance curve: 1 at <see cref="OptimalDistance"/>, easing to the ramp-up close in and to the falloff at twice the distance.</summary>
	public static float DistanceScale( float distance, Tf2WeaponProfile profile )
	{
		var center = Math.Clamp( 1f - Math.Max( 1f, distance ) / (OptimalDistance * 2f), 0f, 1f );
		return center > 0.5f
			? SplineRemap( center, 0.5f, 1f, 1f, profile.Rampup )
			: SplineRemap( center, 0f, 0.5f, profile.Falloff, 1f );
	}

	static float SplineRemap( float value, float a, float b, float c, float d )
	{
		var t = Math.Clamp( (value - a) / (b - a), 0f, 1f );
		return c + (d - c) * (t * t * (3 - 2 * t));
	}

	// ---- Random crits ----

	const float RecentSeconds = 20f;
	const float RecentDamageForMaxChance = 800f;
	const float RapidFireRollSeconds = 1f;
	const float RapidFireCritSeconds = 2f;

	sealed class CritState
	{
		public readonly Queue<(RealTimeSince Age, float Damage)> Recent = new();
		public RealTimeUntil NextRapidRoll, RapidCritEnds;
	}

	static readonly ConditionalWeakTable<GameObject, CritState> States = new();

	/// <summary>
	/// Rolls whether this attack is a random crit for <paramref name="attacker"/>. TF2's chance grows with the damage the
	/// attacker dealt in the last 20 seconds: 2% to 12% for guns and 15% to 60% for melee. Rapid-fire weapons roll once a
	/// second and then crit every shot for 2 seconds.
	/// </summary>
	public static Tf2Crit RollCrit( GameObject attacker, Tf2WeaponProfile profile )
	{
		// A crit boost crits every shot; a mini-crit boost turns what would be a normal hit into a mini-crit.
		if ( Boost( attacker ) == Tf2Crit.Full ) return Tf2Crit.Full;
		var rolled = Roll( attacker, profile );
		return rolled == Tf2Crit.None ? Boost( attacker ) : rolled;
	}

	/// <summary>The crit <paramref name="attacker"/>'s conditions give every hit: Kritzkrieg crits or the Buff Banner's mini-crits.</summary>
	public static Tf2Crit Boost( GameObject attacker ) =>
		Tf2Status.Has( attacker, Tf2Cond.CritBoosted ) ? Tf2Crit.Full : Tf2Status.Has( attacker, Tf2Cond.MiniCritBoosted | Tf2Cond.CritCola | Tf2Cond.EnergyBuff ) ? Tf2Crit.Mini : Tf2Crit.None;

	static Tf2Crit Roll( GameObject attacker, Tf2WeaponProfile profile )
	{
		if ( !RandomCrits || profile.Crits == Tf2CritKind.None || !attacker.IsValid() ) return Tf2Crit.None;
		var state = States.GetOrCreateValue( attacker );
		var fraction = Math.Clamp( RecentDamage( state ) / RecentDamageForMaxChance, 0f, 1f );
		var chance = profile.Crits == Tf2CritKind.Melee ? 0.15f + 0.45f * fraction : 0.02f + 0.10f * fraction;
		if ( profile.Crits != Tf2CritKind.RapidFire ) return Game.Random.Float() < chance ? Tf2Crit.Full : Tf2Crit.None;
		if ( state.RapidCritEnds > 0 ) return Tf2Crit.Full;
		if ( state.NextRapidRoll > 0 ) return Tf2Crit.None;
		state.NextRapidRoll = RapidFireRollSeconds;
		if ( Game.Random.Float() >= chance ) return Tf2Crit.None;
		state.RapidCritEnds = RapidFireCritSeconds;
		return Tf2Crit.Full;
	}

	/// <summary>Counts damage toward the attacker's random crit chance. Crit damage doesn't count, as in TF2.</summary>
	public static void RecordDamage( GameObject attacker, float damage, Tf2Crit crit )
	{
		if ( !attacker.IsValid() || crit != Tf2Crit.None || damage <= 0 ) return;
		States.GetOrCreateValue( attacker ).Recent.Enqueue( (0, damage) );
	}

	static float RecentDamage( CritState state )
	{
		while ( state.Recent.TryPeek( out var oldest ) && oldest.Age > RecentSeconds ) state.Recent.Dequeue();
		return state.Recent.Sum( x => x.Damage );
	}

	/// <summary>Damage tags for a hit, with the crit tag the victim's effects look for.</summary>
	public static TagSet Tags( Tf2Crit crit, params string[] tags )
	{
		var set = new TagSet();
		foreach ( var tag in tags ) set.Add( tag );
		if ( crit == Tf2Crit.Full ) set.Add( Tf2DamageTags.Critical );
		else if ( crit == Tf2Crit.Mini ) set.Add( Tf2DamageTags.MiniCritical );
		return set;
	}

	/// <summary>TF2's crit feedback at the hit: the "CRITICAL HIT!!!" text and the crit sound, on every client.</summary>
	[Rpc.Broadcast]
	public static void CritEffect( Vector3 position, bool mini )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( mini ? "minicrit_text" : "crit_text", new Transform( position + Vector3.Up * 16 ), "tf2" );
		if ( Sounds.Sound( mini ? "TFPlayer.CritHitMini" : "TFPlayer.CritHit", "tf2" ) is { } sound ) Sound.Play( sound, position );
	}
}

/// <summary>Who a TF2 hit landed on, and what follows from it.</summary>
public static class Tf2Hits
{
	/// <summary>The player or NPC a hit belongs to, or null for the world, props and buildings.</summary>
	public static GameObject CharacterOf( GameObject hit )
	{
		if ( !hit.IsValid() ) return null;
		if ( hit.GetComponentInParent<PlayerController>() is { } player ) return player.GameObject;
		return hit.GetComponentInParent<BaseNpc>()?.GameObject;
	}

	/// <summary>Whether a character that was just hit died of it: removed, turned into a ragdoll, or at no health.</summary>
	public static bool IsDead( GameObject character ) =>
		!character.IsValid() || Npcs.HealthOf( character ) is not { } health || health.Health <= 0;

	/// <summary>Heals the attacker's player on the host, up to their maximum, as TF2's on-hit health (the Black Box).</summary>
	public static void HealOwner( GameObject attacker, float amount )
	{
		if ( !Networking.IsHost || amount <= 0 || attacker?.GetComponentInParent<PlayerController>() is not { } player ) return;
		if ( Npcs.HealthOf( player.GameObject ) is not { } health || health.Health >= health.MaxHealth ) return;
		health.Health = MathF.Min( health.MaxHealth, health.Health + MathF.Round( amount ) );
	}

	/// <summary>Whether the line from <paramref name="aim"/> meets the head hitbox of what <paramref name="hit"/> struck.</summary>
	public static bool IsHeadshot( Scene scene, Ray aim, SceneTraceResult hit, GameObject ignore )
	{
		if ( !hit.Hit || !hit.GameObject.IsValid() ) return false;
		if ( hit.Hitbox is { } box ) return box.Tags?.Has( DamageTags.Headshot ) == true;
		var boxes = scene.Trace.Ray( aim.Position, hit.EndPosition + aim.Forward * 64 ).UseHitboxes().UsePhysicsWorld( false )
			.IgnoreGameObjectHierarchy( ignore ).Run();
		return boxes.Hit && boxes.GameObject?.Root == hit.GameObject.Root && boxes.Hitbox?.Tags?.Has( DamageTags.Headshot ) == true;
	}
}
