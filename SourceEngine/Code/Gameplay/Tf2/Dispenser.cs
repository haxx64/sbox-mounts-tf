using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

[Title( "Engineer Dispenser" )]
[Category( "Team Fortress 2" )]
public sealed class Dispenser : Building
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions()
	{
		foreach ( var blue in new[] { false, true } )
			yield return Prefab<Dispenser>( "dispenser", "Dispenser", "dispenser", "dispenser_light", "ref", new Vector3( 48, 48, 55 ), blue );
	}

	protected override string Label => "dispenser";
	protected override string ObjectName => "OBJ_DISPENSER";
	protected override string DamageEffect => "dispenserdamage";
	protected override string ModelName => (Level == 1 ? "dispenser" : $"dispenser_lvl{Level}") + (Constructing ? "" : "_light");
	protected override string Idle => Constructing && Level > 1 ? "upgrade" : "ref";

	[Sync( SyncFlags.FromHost )] public NetList<GameObject> Patients { get; set; } = [];
	readonly HashSet<BaseAmmoResource> _supplied = [];
	readonly Dictionary<GameObject, HealingBeam> _beams = [];
	readonly List<GameObject> _stale = [];
	TimeUntil _nextAmmo, _nextMetal;
	/// <summary>Metal it hands each Engineer in range every 6 seconds: 40, 50 or 60 by level (TF2 wiki).</summary>
	int MetalPerTick => 30 + Level * 10;
	float _elapsed;
	SoundHandle _loop;
	string _sound;

	protected override void Think()
	{
		_elapsed += Time.Delta;
		if ( _elapsed < 0.1f ) return;
		for ( int i = Patients.Count - 1; i >= 0; i-- )
			if ( !InRange( Patients[i] ) ) Patients.RemoveAt( i );

		if ( !Blue )
			foreach ( var player in Scene.GetAllComponents<PlayerController>() ) Supply( player.GameObject );
		foreach ( var npc in Scene.GetSystem<NpcSystem>().Npcs )
		{
			if ( npc.Health <= 0 || npc.WorldPosition.DistanceSquared( EyePosition ) > 128 * 128 ) continue;
			if ( DispositionOf( npc.GameObject ) == Disposition.Friendly ) Supply( npc.GameObject );
		}
		_elapsed = 0;
		if ( _nextAmmo <= 0 ) _nextAmmo = 1;
		if ( _nextMetal <= 0 ) _nextMetal = 6;
	}

	bool InRange( GameObject target )
	{
		if ( !target.IsValid() || Npcs.HealthOf( target ) is { Health: <= 0 } ) return false;
		var point = Npcs.CapturePoint( target );
		return EyePosition.DistanceSquared( point ) <= 128 * 128 && !Scene.Trace.Ray( EyePosition, point )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( target ).WithoutTags( "trigger" ).Run().Hit;
	}

	void Supply( GameObject target )
	{
		if ( !Patients.Contains( target ) )
		{
			if ( !InRange( target ) ) return;
			Patients.Add( target );
		}
		if ( Npcs.HealthOf( target ) is { Health: > 0 } health && health.Health < health.MaxHealth )
			health.Health = Math.Min( health.MaxHealth, health.Health + _elapsed * (Level + 1) * 5 );

		if ( _nextMetal <= 0 && target.GetComponent<PlayerController>() is { } player && player.GetComponent<BaseInventoryComponent>()?.Items.OfType<Melee>().Any( x => x.IsWrench ) == true )
			Tf2Teams.Rules.GiveMetal( player, MetalPerTick );
		if ( _nextAmmo > 0 || target.GetComponent<BaseInventoryComponent>() is not { } inventory ) return;
		_supplied.Clear();
		foreach ( var item in inventory.Items )
		{
			if ( item is not BaseCombatWeapon { UsesAmmo: true, PrimaryAmmoType: { MaxReserve: > 0 } ammo } || !_supplied.Add( ammo ) ) continue;
			inventory.GiveAmmo( ammo, Math.Max( 1, ammo.MaxReserve * (Level + 1) / 10 ) );
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;
		var active = !Constructing && !Sapped && Health > 0;
		var sound = !active ? null : Patients.Count > 0 ? "Building_Dispenser.Heal" : "Building_Dispenser.Idle";
		if ( _sound != sound )
		{
			_sound = sound;
			_loop?.Stop();
			if ( sound is not null && Sounds.Sound( sound, "tf2" ) is { } audio ) _loop = GameObject.PlaySound( audio );
		}

		_stale.Clear();
		foreach ( var patient in _beams.Keys )
			if ( !active || !patient.IsValid() || !Patients.Contains( patient ) ) _stale.Add( patient );
		foreach ( var patient in _stale )
		{
			_beams[patient].Stop();
			_beams.Remove( patient );
		}
		if ( !active || Patients.Count == 0 ) return;
		var origin = Renderer.GetAttachment( "heal_origin" )?.Position ?? EyePosition;
		foreach ( var patient in Patients )
		{
			if ( !patient.IsValid() ) continue;
			if ( !_beams.TryGetValue( patient, out var beam ) )
				_beams[patient] = beam = new HealingBeam( GameObject, Blue );
			beam.Update( origin, Rotation.LookAt( Npcs.CapturePoint( patient ) - origin ), patient );
		}
	}

	protected override void OnTeamChanged() => Patients.Clear();

	protected override void OnTeamShown()
	{
		foreach ( var beam in _beams.Values ) beam.Stop();
		_beams.Clear();
	}

	protected override void OnDestroy()
	{
		_loop?.Stop();
		foreach ( var beam in _beams.Values ) beam.Stop();
		base.OnDestroy();
	}
}
