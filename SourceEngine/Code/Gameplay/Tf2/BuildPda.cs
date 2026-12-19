using System;
using Sandbox.Npcs;
using Sandbox.UI;

namespace Source1.Tf2;

/// <summary>
/// The Engineer's Construction PDA: a build menu for the sentry gun, dispenser and teleporters, then a blueprint to place.
///
/// Menu:      1 to 4 choose a building, attack2 closes the menu so the number keys switch weapons again.
/// Closed:    attack1 opens the menu.
/// Placing:   attack1 builds, attack2 turns it 90 degrees, reload goes back to the menu.
///
/// The owning client shows the menu and blueprint. The host repeats the placement and metal checks before building.
/// Model, icon and animation names were checked against the TF2 files.
/// </summary>
[Title( "Construction PDA" )]
[Category( "Team Fortress 2" )]
public sealed class BuildPda : Weapon, ITf2HeldWeapon
{
	string ITf2HeldWeapon.AnimationSet => "PDA";

	/// <summary>One entry in the menu. To add a building, add it here and in <see cref="SlotActions"/>.</summary>
	sealed record Blueprint( string Title, string NameToken, int Cost, string Prefab, string Model, string Icon, float HalfWidth, float Height,
		string ValidClip = "idle", string RejectClip = "reject" );

	static readonly Blueprint[] Blueprints =
	[
		new( "Sentry Gun", "TF_Object_Sentry", 130, "sentrygun", "models/buildables/sentry1_blueprint.mdl", "eng_build_sentry_blueprint", 20, 66 ),
		new( "Dispenser", "TF_Object_Dispenser", 100, "dispenser", "models/buildables/dispenser_blueprint.mdl", "eng_build_dispenser_blueprint", 24, 56 ),
		// The height leaves room for someone to stand on the pad.
		new( "Entrance", "TF_Object_Tele_Entrance_360", 50, "teleporter_entrance", "models/buildables/teleporter_blueprint_enter.mdl", "eng_build_tele_entrance_blueprint",
			Teleporter.HalfWidth, Teleporter.PadHeight + 76, "enter_idle", "enter_reject" ),
		new( "Exit", "TF_Object_Tele_Exit_360", 50, "teleporter_exit", "models/buildables/teleporter_blueprint_exit.mdl", "eng_build_tele_exit_blueprint",
			Teleporter.HalfWidth, Teleporter.PadHeight + 76, "exit_idle", "exit_reject" )
	];
	/// <summary>The building's cost from TF2's scripts/objects.txt; the blueprint's own cost if that can't be read.</summary>
	/// <summary>
	/// What <paramref name="player"/> pays for a building: the Gunslinger's Mini-Sentry costs 100 and the Eureka Effect's
	/// mod_teleporter_cost scales teleporters.
	/// </summary>
	static int CostFor( PlayerController player, int choice )
	{
		var cost = CostOf( Blueprints[choice] );
		if ( choice == 0 && IsMini( player ) ) cost = Math.Min( cost, SentryGun.MiniCost );
		if ( choice >= 2 ) cost = (int)(cost * ItemAttributes.HookCarried( player.GameObject, "mod_teleporter_cost", 1 ));
		return cost;
	}

	static bool IsMini( PlayerController player ) => ItemAttributes.HookCarried( player.GameObject, "wrench_builds_minisentry", 0 ) > 0;

	static int CostOf( Blueprint blueprint ) =>
		BuildingData.Get( blueprint.Prefab.StartsWith( "teleporter" ) ? "OBJ_TELEPORTER" : blueprint.Prefab == "sentrygun" ? "OBJ_SENTRYGUN" : "OBJ_DISPENSER", null )?.Cost ?? blueprint.Cost;

	static readonly string[] SlotActions = ["Slot1", "Slot2", "Slot3", "Slot4"];

	const float PlayerHalfWidth = 16;
	/// <summary>How far a corner's ground may drop below the building, about a stair step.</summary>
	const float CornerDrop = 20;
	/// <summary>Ground steeper than about 45 degrees won't hold a building.</summary>
	const float MinGroundUp = 0.7f;

	enum Mode { Menu, Closed, Placing }

	/// <summary>The building this Engineer packed up with the wrench, disabled while it's carried. Set by the host.</summary>
	[Sync( SyncFlags.FromHost )] public GameObject Carried { get; private set; }

	/// <summary>True while the player is carrying a building: they hold its blueprint and can't put the PDA away.</summary>
	public static bool IsCarrying( PlayerController player ) => player.IsValid()
		&& player.GameObject.GetComponent<BaseInventoryComponent>()?.Items.OfType<BuildPda>().Any( x => x.Carried.IsValid() ) == true;

	// A carried building is disabled, so its components are looked up including disabled ones.
	static int KindOf( GameObject building ) => building.GetComponent<SentryGun>( true ).IsValid() ? 0
		: building.GetComponent<Dispenser>( true ).IsValid() ? 1
		: building.GetComponent<Teleporter>( true ) is { } teleporter ? teleporter.Exit ? 3 : 2 : -1;

	/// <summary>
	/// The wrench's attack2 asks to pick a building up. The host checks it's the caller's own, finished and in reach, then
	/// disables it and hands the caller's Construction PDA the blueprint to place it again.
	/// </summary>
	/// <summary>Metal the Rescue Ranger's long-range pickup costs.</summary>
	public const int LongRangePickupCost = 100;
	static int PickupCost( PlayerController player ) => ItemAttributes.HookCarried( player.GameObject, "building_teleporting_pickup", 0, activeOnly: true ) is var cost and > 0 ? (int)cost : LongRangePickupCost;

	[Rpc.Host]
	public static void RequestPickup( GameObject building ) => Pickup( building, false );

	/// <summary>The Rescue Ranger's pickup: any distance in sight, for 100 metal.</summary>
	[Rpc.Host]
	public static void RequestLongRangePickup( GameObject building ) => Pickup( building, true );

	static void Pickup( GameObject building, bool longRange )
	{
		if ( !building.IsValid() || building.GetComponent<Building>( true ) is not { CanPickUp: true } ) return;
		var scene = building.Scene;
		var player = scene.GetAllComponents<PlayerController>().FirstOrDefault( x =>
			Rpc.Caller is null || Rpc.Caller == Connection.Local ? !x.IsProxy : x.Network.Owner == Rpc.Caller );
		if ( !player.IsValid() || building.GetComponent<BuiltBy>()?.Player != Tf2Teams.IdOf( player ) ) return;
		if ( !longRange && player.EyeTransform.Position.Distance( building.WorldPosition ) > 200 || IsCarrying( player ) ) return;
		if ( longRange && (EngineerMetal.Get( player.GameObject ) < PickupCost( player )
			|| ItemAttributes.HookCarried( player.GameObject, "building_teleporting_pickup", 0, activeOnly: true ) <= 0) ) return;
		var inventory = player.GameObject.GetComponent<BaseInventoryComponent>();
		if ( inventory?.Items.OfType<BuildPda>().FirstOrDefault() is not { } pda ) return;
		building.Enabled = false;
		pda.Carried = building;
		pda._choice = KindOf( building );
		if ( longRange ) EngineerMetal.Take( player.GameObject, PickupCost( player ) );
		inventory.Switch( pda, true );
		pda.StartCarrying();
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	void StartCarrying()
	{
		_choice = Carried.IsValid() ? KindOf( Carried ) : _choice;
		_quarterTurns = 0;
		SetMode( Mode.Placing );
	}

	Mode _mode;
	int _choice;
	int _quarterTurns;
	IDisposable _menuInput;

	GameObject _ghost;
	SkinnedModelRenderer _ghostRenderer;
	readonly AnimationPlayer _ghostAnimation = new();
	int _ghostChoice = -1;


	public BuildPda()
	{
		UsesAmmo = false;
	}

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		Tf2Teams.WeaponPair<BuildPda>( 3, "pda_engineer_build", "Construction PDA",
			"models/weapons/w_models/w_builder.mdl", "models/weapons/v_models/v_builder_engineer.mdl", w =>
			{
				w.DisplayName = "Construction PDA";
				w.HoldType = WeaponHolds.Item;
				w.UsesAmmo = false;
				w.UsableByNpcs = false;
			}, v =>
			{
				v.ReplaceHands = false;
				// Matches TF2 with viewmodel_fov 70 and minimized viewmodels: smaller, further away and lower.
				v.FieldOfView = 70;
				v.PositionOffset = new Vector3( 10, 0, -10 );
			} );

	bool IsLocal => IsActive && Owner is { IsProxy: false, UseInputControls: true };

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_mode = Carried.IsValid() ? Mode.Placing : Mode.Menu;
		_quarterTurns = 0;
		if ( Carried.IsValid() ) _choice = KindOf( Carried );
	}

	/// <summary>Switches mode. The PDA is put out of view while placing, so only the blueprint shows, and drawn again after.</summary>
	void SetMode( Mode mode )
	{
		_mode = mode;
		if ( mode == Mode.Placing ) DestroyViewModel();
		// Building can switch to the wrench first: don't bring the PDA back once it is put away.
		else if ( IsActive ) CreateViewModel();
	}

	protected override void OnHolstered()
	{
		RemoveGhost();
		base.OnHolstered();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlaceSound( Vector3 position )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "Building_Sentrygun.Built", "tf2" ) is { } sound ) Sound.Play( sound, position );
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		// Before the player's own update, which would open the weapon selection with the same keys.
		_menuInput = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, 0, ReadMenuKeys, nameof( BuildPda ), "Choose a building with the number keys" );
	}

	protected override void OnDisabled()
	{
		_menuInput?.Dispose();
		_menuInput = null;
		RemoveGhost();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		RemoveGhost();
		// Dying or losing the PDA while carrying loses the building too, as in TF2.
		if ( Networking.IsHost && Carried.IsValid() ) Carried.Destroy();
		base.OnDestroy();
	}

	// ---- Input ----

	void ReadMenuKeys()
	{
		if ( _mode != Mode.Menu || !IsLocal ) return;
		for ( var i = 0; i < Blueprints.Length; i++ )
		{
			if ( !Input.Pressed( SlotActions[i] ) ) continue;
			Input.ReleaseAction( SlotActions[i] );
			if ( EngineerMetal.Get( Owner.GameObject ) < CostFor( Owner, i ) || AlreadyBuilt( Owner, i ) ) return;
			_choice = i;
			_quarterTurns = 0;
			SetMode( Mode.Placing );
			return;
		}
	}

	protected override void OnControl()
	{
		if ( !Owner.IsValid() ) return;
		switch ( _mode )
		{
			case Mode.Menu:
				if ( Input.Pressed( "attack2" ) ) _mode = Mode.Closed;
				break;
			case Mode.Closed:
				if ( !IsDeploying && Input.Pressed( "attack1" ) ) _mode = Mode.Menu;
				break;
			case Mode.Placing:
				ControlPlacing();
				break;
		}
		if ( _mode != Mode.Placing ) RemoveGhost();
	}

	void ControlPlacing()
	{
		if ( Input.Pressed( "reload" ) && !Carried.IsValid() )
		{
			SetMode( Mode.Menu );
			return;
		}
		if ( Input.Pressed( "attack2" ) ) _quarterTurns = (_quarterTurns + 1) % 4;

		var blueprint = Blueprints[_choice];
		var yaw = Owner.EyeAngles.yaw;
		var valid = FindSpot( Owner, yaw, blueprint, out var position );
		UpdateGhost( blueprint, position, BuildRotation( yaw, _quarterTurns ), valid );

		if ( !valid || !Input.Pressed( "attack1" ) ) return;
		RequestBuild( _choice, yaw, _quarterTurns );
		SetMode( Carried.IsValid() ? Mode.Closed : Mode.Menu );
	}

	// ---- Building ----

	/// <summary>TF2 allows one of each building per Engineer. Ones spawned from the menu don't count.</summary>
	bool AlreadyBuilt( PlayerController player, int choice ) => DestroyPda.BuildingsOf( Scene, player, choice, includeUnowned: false ).Any();

	static Rotation BuildRotation( float yaw, int quarterTurns ) => Rotation.FromYaw( yaw + quarterTurns * 90 );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void RequestBuild( int choice, float yaw, int quarterTurns )
	{
		if ( choice < 0 || choice >= Blueprints.Length || !float.IsFinite( yaw ) || !IsActive ) return;
		var player = Owner;
		if ( !player.IsValid() ) return;

		var blueprint = Blueprints[choice];
		if ( Carried.IsValid() )
		{
			// Redeploy where the blueprint stands. It keeps its level, health and upgrades, as TF2's carried buildings do.
			if ( KindOf( Carried ) != choice || !FindSpot( player, yaw, blueprint, out var spot ) ) return;
			var carried = Carried;
			carried.WorldPosition = spot;
			carried.WorldRotation = BuildRotation( yaw, quarterTurns & 3 );
			carried.Enabled = true;
			Carried = null;
			PlaceSound( spot );
			if ( Inventory.IsValid() && EngineerMetal.WrenchOf( player.GameObject ) is { } tool ) Inventory.Switch( tool );
			return;
		}
		if ( EngineerMetal.Get( player.GameObject ) < CostFor( player, choice ) || AlreadyBuilt( player, choice ) ) return;
		if ( !FindSpot( player, yaw, blueprint, out var position ) ) return;
		// The building takes the builder's team. BLU buildings are the _blu prefabs.
		var team = Tf2Teams.IsBlue( player ) ? "_blu" : "";
		if ( GameObject.GetPrefab( $"mount://tf2/entities/items/{blueprint.Prefab}{team}.prefab" ) is not { } prefab )
		{
			Log.Warning( $"Construction PDA: no prefab for {blueprint.Title}" );
			return;
		}

		var building = prefab.Clone( new CloneConfig { Transform = new Transform( position, BuildRotation( yaw, quarterTurns & 3 ) ), StartEnabled = true } );
		// Pairs this player's entrance with their own exit.
		if ( building.GetComponent<Building>() is { } owned ) owned.Builder = player.Network.Owner;
		// Lets this player remove it with the Destruction PDA.
		var builder = building.AddComponent<BuiltBy>();
		builder.Player = Tf2Teams.IdOf( player );
		builder.Time = Time.Now;
		// The Gunslinger builds a Combat Mini-Sentry in place of the sentry, for 100 metal rather than 130.
		var cost = CostFor( player, choice );
		if ( building.GetComponent<SentryGun>() is { } sentry && IsMini( player ) )
		{
			sentry.Mini = true;
			sentry.MiniBuildRate = ItemAttributes.HookCarried( player.GameObject, "sentry_build_rate_multiplier", 1 );
			building.WorldScale = 0.75f;
		}
		building.NetworkSpawn();
		EngineerMetal.Take( player.GameObject, cost );

		// Take the wrench out, if there is one, ready to speed up construction.
		var inventory = Inventory;
		if ( inventory.IsValid() && EngineerMetal.WrenchOf( player.GameObject ) is { } wrench )
			inventory.Switch( wrench );
	}

	/// <summary>
	/// Where a building would stand in front of the player: on ground found below the spot, flat enough and level enough
	/// at every corner, with room for the whole building and in sight of the player. Returns false if it can't be built;
	/// <paramref name="position"/> is then only where to show the rejected blueprint.
	/// </summary>
	bool FindSpot( PlayerController player, float yaw, Blueprint blueprint, out Vector3 position )
	{
		var half = blueprint.HalfWidth;
		var height = blueprint.Height;
		var feet = player.WorldPosition;
		// Far enough that the building's corner clears the player's, however either is turned.
		position = feet + Rotation.FromYaw( yaw ).Forward * ((half + PlayerHalfWidth) * 1.42f + 4);

		SceneTrace Ray( Vector3 from, Vector3 to ) =>
			Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger", "debris", MapClipRules.WeaponPickup );

		// Drop a thin slab of the building's footprint from about head height to a building's height below the feet.
		var slab = new BBox( new Vector3( -half, -half, 0 ), new Vector3( half, half, 1 ) );
		var ground = Ray( position.WithZ( feet.z + player.CurrentHeight ), position.WithZ( feet.z - height ) ).Size( slab ).Run();
		if ( ground.StartedSolid || !ground.Hit || ground.Normal.z < MinGroundUp ) return false;
		position = position.WithZ( ground.EndPosition.z );

		// Not on top of another building, a character or anything that moves.
		var under = ground.GameObject;
		if ( under.IsValid() && (under.GetComponentInParent<Building>().IsValid() || under.GetComponentInParent<BaseNpc>().IsValid()
			|| under.GetComponentInParent<PlayerController>().IsValid()) ) return false;

		// Every corner needs ground close beneath it, so the building doesn't hang over a ledge.
		foreach ( var corner in new[] { new Vector2( -1, -1 ), new Vector2( -1, 1 ), new Vector2( 1, -1 ), new Vector2( 1, 1 ) } )
		{
			var top = position + new Vector3( corner.x * half, corner.y * half, 4 );
			var below = Ray( top, top + Vector3.Down * (CornerDrop + 4) ).Run();
			if ( below.StartedSolid || !below.Hit || below.Normal.z < MinGroundUp ) return false;
		}

		// Room for the whole building, and not built through a wall.
		var room = Ray( position + Vector3.Up * 2, position + Vector3.Up * 3 ).Size( new BBox( new Vector3( -half, -half, 0 ), new Vector3( half, half, height - 3 ) ) ).Run();
		if ( room.Hit || room.StartedSolid ) return false;
		return !Ray( player.EyeTransform.Position, position + Vector3.Up * (height * 0.5f) ).Run().Hit;
	}

	// ---- Blueprint ----

	void UpdateGhost( Blueprint blueprint, Vector3 position, Rotation rotation, bool valid )
	{
		if ( !_ghost.IsValid() || _ghostChoice != _choice )
		{
			RemoveGhost();
			_ghostChoice = _choice;
			// Disabled until it is set up: MountedModel loads its model as it wakes.
			_ghost = new GameObject( false, "Blueprint" ) { NetworkMode = NetworkMode.Never };
			_ghostRenderer = _ghost.AddComponent<SkinnedModelRenderer>();
			_ghostRenderer.UseAnimGraph = false;
			var model = _ghost.AddComponent<MountedModel>();
			model.MountName = "tf2";
			model.ModelPath = blueprint.Model;
			model.Renderer = _ghostRenderer;
			_ghost.Enabled = true;
		}

		_ghost.WorldPosition = position;
		_ghost.WorldRotation = rotation;
		_ghostRenderer.Tint = valid ? Color.White : new Color( 1, 0.35f, 0.3f );
		if ( !_ghostRenderer.Enabled || !_ghostRenderer.Model.IsValid() ) return;
		if ( !_ghostAnimation.Ensure( _ghostRenderer, [(blueprint.ValidClip, true), (blueprint.RejectClip, true)], blueprint.ValidClip ) ) return;
		_ghostAnimation.Play( valid ? blueprint.ValidClip : blueprint.RejectClip );
		_ghostAnimation.Tick();
	}

	void RemoveGhost()
	{
		if ( _ghostChoice < 0 ) return;
		_ghostChoice = -1;
		_ghostAnimation.Dispose();
		if ( _ghost.IsValid() ) _ghost.Destroy();
		_ghost = null;
		_ghostRenderer = null;
	}

	// ---- Menu ----
	// Laid out from TF2's resource/ui/build_menu/hudmenuengybuild.res and its base_active, base_cant_afford and
	// base_already_built item panels, placed where scripts/hudlayout.res puts HudMenuEngyBuild.

	// The PDA reads its own keys in OnControl. Code that pulls the trigger directly, such as a seat or an NPC, would
	// otherwise get the base weapon's bullets.
	public override bool CanPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => false;
	public override void DrawCrosshair( Painter painter, Vector2 center ) { }

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !IsLocal || !Scene.Camera.IsValid() ) return;
		MetalHud.Draw( painter, Scene.Camera, Owner );

		var screen = Scene.Camera.ScreenRect.Size;
		if ( _mode == Mode.Menu ) DrawMenu( painter, Tf2Hud.Layout.Centered( screen, -225, -55 ) );
		else if ( _mode == Mode.Closed ) DrawHint( painter, screen, $"{Key( "attack1" )}: open build menu" );
	}

	void DrawMenu( Painter painter, Tf2Hud.Layout menu )
	{
		var title = Tf2Hud.Localize( "Hud_Menu_Build_Title", "Build" );
		Tf2Hud.MenuBackground( painter, menu, 0, 10, 450, 170 );
		Tf2Hud.Fill( painter, menu.Area( 20, 47, 410, 2 ), Tf2Hud.ProgressOffWhite );
		Tf2Hud.Icon( painter, "ico_build", menu.Area( 16, -7, 48, 48 ), Tf2Hud.Black );
		Tf2Hud.Icon( painter, "ico_build", menu.Area( 15, -8, 48, 48 ), Color.White );
		Tf2Hud.Glyphs( painter, "tf2build", title, menu.Area( 69, 1, 300, 38 ), menu.Units( 27 ), Tf2Hud.Black, TextFlag.LeftCenter );
		Tf2Hud.Glyphs( painter, "tf2build", title, menu.Area( 68, 0, 300, 38 ), menu.Units( 27 ), Tf2Hud.TanLight, TextFlag.LeftCenter );
		Tf2Hud.Label( painter, CancelHint(), menu.Area( 218, 35, 200, 13 ), menu.Units( 8 ), Tf2Hud.TanLight, TextFlag.RightCenter, 500 );

		var metal = EngineerMetal.Get( Owner.GameObject );
		for ( var i = 0; i < Blueprints.Length; i++ )
		{
			var state = AlreadyBuilt( Owner, i ) ? ItemState.AlreadyBuilt : metal < CostFor( Owner, i ) ? ItemState.CantAfford : ItemState.Active;
			DrawItem( painter, menu.Offset( 25 + i * 100, 47 ), i, state );
		}
	}

	enum ItemState { Active, CantAfford, AlreadyBuilt }

	void DrawItem( Painter painter, Tf2Hud.Layout item, int index, ItemState state )
	{
		var blueprint = Blueprints[index];
		Tf2Hud.Label( painter, Tf2Hud.Localize( blueprint.NameToken, blueprint.Title ), item.Area( 6, 0, 84, 15 ), item.Units( 8.9f ),
			Tf2Hud.TanLight, TextFlag.LeftCenter );

		var costColor = state switch { ItemState.Active => Tf2Hud.TanDarker, ItemState.CantAfford => Tf2Hud.RedSolid, _ => Tf2Hud.TanDark };
		if ( state == ItemState.Active )
		{
			Tf2Hud.ItemCard( painter, item, Tf2Hud.ProgressOffWhite );
			Tf2Hud.Icon( painter, blueprint.Icon, item.Area( 22, 33, 56, 56 ), Color.White );
		}
		else
		{
			Tf2Hud.ItemOutline( painter, item, Tf2Hud.ProgressOffWhiteTransparent );
			var reason = state == ItemState.CantAfford
				? Tf2Hud.Localize( "Hud_Menu_Build_Cant_Afford", "Not Enough\nMetal" )
				: Tf2Hud.Localize( "Hud_Menu_Build_Already_Built", "Already Built" );
			Tf2Hud.Label( painter, reason, item.Area( 10, 40, 80, 34 ), item.Units( 8.9f ),
				state == ItemState.CantAfford ? Tf2Hud.RedSolid : Tf2Hud.TanLight, TextFlag.Center );
		}

		Tf2Hud.Icon( painter, "ico_metal_mask", item.Area( 10, 18, 10, 10 ), costColor );
		Tf2Hud.Glyphs( painter, "tf2secondary", $"{CostFor( Owner, index )}", item.Area( 23, 17, 84, 13 ), item.Units( 8.5f ), costColor, TextFlag.LeftCenter );
		DrawKey( painter, item, Key( SlotActions[index] ), 1 );
	}

	/// <summary>The key to press under an item: ico_key_blank with the key on it in black.</summary>
	internal static void DrawKey( Painter painter, Tf2Hud.Layout item, string key, float alpha )
	{
		Tf2Hud.Icon( painter, "ico_key_blank", item.Area( 41, 99, 18, 18 ), Color.White.WithAlpha( alpha ) );
		if ( key.Length == 1 )
			Tf2Hud.Glyphs( painter, "tf2build", key, item.Area( 0, 98, 100, 18 ), item.Units( 9 ), Tf2Hud.Black, TextFlag.Center );
		else
			Tf2Hud.Label( painter, key, item.Area( 41, 98, 18, 18 ), item.Units( 6 ), Tf2Hud.Black, TextFlag.Center );
	}

	/// <summary>TF2's "Hit '%lastinv%' to Cancel", with the key that closes these menus.</summary>
	internal static string CancelHint() =>
		Tf2Hud.Localize( "Hud_Menu_Build_Cancel", "Hit '%lastinv%' to Cancel" ).Replace( "%lastinv%", Key( "attack2" ) );

	/// <summary>The line shown while a PDA's menu is closed. TF2 has no closed menu; this uses the same panel and fonts.</summary>
	internal static void DrawHint( Painter painter, Vector2 screen, string text )
	{
		var hint = Tf2Hud.Layout.Centered( screen, -90, 105 );
		Tf2Hud.MenuBackground( painter, hint, 0, 0, 180, 24 );
		Tf2Hud.Label( painter, text, hint.Area( 0, 2, 180, 20 ), hint.Units( 8.9f ), Tf2Hud.TanLight, TextFlag.Center );
	}

	/// <summary>The key the player has bound to an action.</summary>
	internal static string Key( string action ) => Input.GetButtonOrigin( action )?.ToUpperInvariant() ?? action;
}
