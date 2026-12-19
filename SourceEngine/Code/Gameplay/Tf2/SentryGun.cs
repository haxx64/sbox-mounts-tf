namespace Source1.Tf2;

[Title( "Engineer Sentry Gun" )]
[Category( "Team Fortress 2" )]
public sealed partial class SentryGun : Building
{
	public override Vector3 EyePosition => WorldTransform.PointToWorld( Vector3.Up * (Level switch { 1 => 32, 2 => 40, _ => 46 }) );
	[Sync( SyncFlags.FromHost )] public int Shells { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Rockets { get; private set; }
	int ShellCapacity => Level == 1 ? 150 : 200;
	BaseInventoryComponent _inventory;
	Equipment Wrangler
	{
		get
		{
			// A sentry spawned from the menu has no builder; in singleplayer the local player can still wrangle it, as
			// the Destruction PDA lets them demolish it.
			var unowned = Builder is null && Connection.All.Count <= 1;
			if ( !unowned && (Builder is null || !Builder.IsActive) ) return null;
			var owner = unowned
				? Tf2Teams.Local( Scene )
				: Scene.GetAllComponents<PlayerController>().FirstOrDefault( player => player.Network.Owner == Builder );
			if ( !owner.IsValid() || (Tf2Teams.HasTeam( owner ) ? Tf2Teams.IsBlue( owner ) != Blue : Blue) ) return null;
			if ( !_inventory.IsValid() || _inventory.GameObject != owner.GameObject )
				_inventory = owner.GetComponent<BaseInventoryComponent>();
			return _inventory?.ActiveItem is Equipment { ActionType: Tool.Wrangler } device ? device : null;
		}
	}
	TimeUntil _shield;
	protected override bool Shielded => _shield > 0 && !Sapped;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions()
	{
		foreach ( var blue in new[] { false, true } )
			yield return Prefab<SentryGun>( "sentrygun", "Sentry Gun", "sentry1_heavy", "sentry1", "idle_off", new Vector3( 40, 40, 66 ), blue );
		foreach ( var blue in new[] { false, true } )
			yield return Prefab<SentryGun>( "minisentry", "Combat Mini-Sentry", "sentry1_heavy", "sentry1", "idle_off", new Vector3( 40, 40, 66 ), blue, sentry =>
			{
				sentry.Mini = true;
				sentry.GameObject.WorldScale = 0.75f;
			} );
	}

	protected override string ModelName => $"sentry{Level}{(Constructing ? "_heavy" : "")}";
	protected override string SapperModel => $"sentry{Level}";
	protected override string ObjectName => "OBJ_SENTRYGUN";

	/// <summary>The Combat Mini-Sentry's metal cost (TF2 wiki).</summary>
	public const int MiniCost = 100;
	/// <summary>
	/// A Combat Mini-Sentry, built with the Gunslinger: 100 health, 75% size, 8 a bullet every 0.18 s, never upgraded,
	/// and built faster by the Gunslinger's sentry_build_rate_multiplier (TF2 wiki and items_game).
	/// </summary>
	[Property, Sync( SyncFlags.FromHost )] public bool Mini { get; set; }
	[Sync( SyncFlags.FromHost )] internal float MiniBuildRate { get; set; } = 2.5f;
	public override float MaxHealth => Mini ? 100 : base.MaxHealth;
	protected override int MaxLevel => Mini ? 1 : 3;
	protected override float BuildTime => Mini ? base.BuildTime / System.Math.Max( 0.1f, MiniBuildRate ) : base.BuildTime;
	// The sentry models' third and fourth skins are the Mini-Sentry's RED and BLU.
	protected override int Skin => Mini ? (Blue ? 3 : 2) : base.Skin;
	protected override string Label => "sentry";
	protected override string Status => $"Resupply sentry ({Shells}/{ShellCapacity} shells, {Rockets}/20 rockets)";
	protected override string DamageEffect => "sentrydamage";
	protected override string DamageAttachment => Level == 3 ? "sentrydamage" : "build_point_0";
	protected override string Idle => "idle_off";
	protected override (string, bool)[] Sequences => [("idle_off", true), ("aim_nat", true)];

	protected override void ConfigureAnimation( Dictionary<string, IReadOnlyList<string>> layers )
	{
		_animation.Gestures = ["fire", "fire_empty"];
		if ( !Constructing && Level == 3 ) layers["rockets"] = ["fire_rocket"];
	}

	protected override void OnBuilt()
	{
		Shells = ShellCapacity;
		if ( Level == 3 ) Rockets = 20;
		PlaySound( "Building_Sentrygun.Built" );
	}

	protected override void OnDowngraded()
	{
		Rockets = 0;
		Shells = System.Math.Min( Shells, ShellCapacity );
	}

	// A wrench hit loads up to 40 shells at 1 metal each and 8 rockets at 2 each (TF2 wiki).
	protected override int Resupply( int metal )
	{
		var shells = System.Math.Min( System.Math.Min( 40, ShellCapacity - Shells ), metal );
		Shells += shells;
		var rockets = Level == 3 ? System.Math.Min( System.Math.Min( 8, 20 - Rockets ), (metal - shells) / 2 ) : 0;
		Rockets += rockets;
		return shells + rockets * 2;
	}
}
