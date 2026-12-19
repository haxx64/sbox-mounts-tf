using System;

namespace Source1.Tf2;

/// <summary>
/// A TF2 item worn instead of held, such as the Gunboats or the Razorback. It takes a weapon slot as in TF2, does nothing
/// when used, and changes its wearer only through its item attributes (see <see cref="ItemAttributes.HookCarried"/>).
/// The world model is hidden in the hand, since TF2 shows these on the body.
/// </summary>
[Title( "TF2 Wearable" )]
[Category( "Team Fortress 2" )]
public sealed class Wearable : Weapon
{
	/// <summary>The item's name in TF2's item schema, such as "The Gunboats".</summary>
	[Property] public string ItemName { get; set; }

	internal ItemDefinition Definition => ItemSchema.Find( ItemName );

	/// <summary>Seconds until a single-use wearable, such as the Razorback, is ready again; 0 when ready.</summary>
	[Sync( SyncFlags.FromHost )] public float BrokenFor { get; private set; }
	public bool Ready => BrokenFor <= 0;

	public override bool CanPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => false;

	/// <summary>Uses the item up on the host, for <paramref name="seconds"/>.</summary>
	internal void Break( float seconds )
	{
		if ( Networking.IsHost && Ready ) BrokenFor = seconds;
	}

	/// <summary>Makes it ready again now, as a resupply cabinet does.</summary>
	internal void Restore()
	{
		if ( Networking.IsHost ) BrokenFor = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( WorldModel.IsValid() && WorldModel.Enabled ) WorldModel.Enabled = false;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( Networking.IsHost && BrokenFor > 0 ) BrokenFor = MathF.Max( 0, BrokenFor - Time.Delta );
	}

	/// <summary>The wearable <paramref name="character"/> carries with the attribute class, if any.</summary>
	public static Wearable WornWith( GameObject character, string attributeClass ) =>
		character?.GetComponent<BaseInventoryComponent>()?.Items.OfType<Wearable>().FirstOrDefault( x => x.Definition?.Has( attributeClass ) == true );

	/// <summary>The TF2 classes whose arms the viewmodel shows, with an idle that holds nothing.</summary>
	static readonly Dictionary<string, string> Idles = new()
	{
		["soldier"] = "s_idle",
		["demoman"] = "b_idle",
		["sniper"] = "m_idle",
	};

	/// <summary>
	/// The spawn-menu entries for every wearable in TF2's item schema that takes a weapon slot and changes how its wearer
	/// plays, as a RED and a BLU pair. Shields are left out: they come with their swords.
	/// </summary>
	internal static IEnumerable<EntityDefinition> Definitions()
	{
		foreach ( var item in ItemSchema.All )
		{
			if ( item.ItemClass is not ("tf_wearable" or "tf_wearable_razorback") || item.Slot is not ("primary" or "secondary") ) continue;
			if ( item.Attributes.Count == 0 || string.IsNullOrEmpty( item.Model ) || item.Classes.Count != 1 ) continue;
			if ( item.Name.StartsWith( "Festive", StringComparison.OrdinalIgnoreCase ) ) continue;
			var cls = item.Classes[0];
			if ( !Idles.TryGetValue( cls, out var idle ) ) continue;
			var arms = $"models/weapons/c_models/c_{(cls == "demoman" ? "demo" : cls)}_arms.mdl";
			var name = ItemSchema.Slug( item.Name );
			var title = item.Name.StartsWith( "The ", StringComparison.Ordinal ) ? item.Name[4..] : item.Name;
			foreach ( var blue in new[] { false, true } )
			{
				var bucket = item.Slot == "primary" ? WeaponBucket.Primary : WeaponBucket.ShotgunOrPrecision;
				foreach ( var definition in EntityPrefab.WeaponSet<Wearable>( "tf2", bucket, Tf2Teams.VariantName( name, blue ),
					$"{title} ({(blue ? "BLU" : "RED")})", item.Model, arms, w =>
					{
						w.ItemName = item.Name;
						w.DisplayName = title;
						w.HoldType = WeaponHolds.None;
						w.UsesAmmo = false;
						w.UsesClips = false;
						w.UsableByNpcs = false;
						w.DeployTime = 0.5f;
						w.GameObject.AddComponent<TeamSkin>().Blue = blue;
					}, view =>
					{
						view.ReplaceHands = false;
						view.FieldOfView = 54;
						view.Idle = idle;
						view.Draw = idle;
						view.GameObject.AddComponent<TeamSkin>().Blue = blue;
					} ) )
					yield return definition;
			}
		}
	}
}
