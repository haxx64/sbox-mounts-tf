using System;
using Sandbox.UI;

namespace Source1.Tf2;

/// <summary>Who built a building with the Construction PDA, and when. Added by the PDA; ones spawned from the menu have none.</summary>
[Hide]
public sealed class BuiltBy : Component
{
	[Sync( SyncFlags.FromHost )] public Guid Player { get; set; }
	[Sync( SyncFlags.FromHost )] public float Time { get; set; }
}

/// <summary>
/// The Engineer's Destruction PDA: a menu of the player's own buildings, each blown up with its number key.
///
/// Menu:      1 to 4 demolish, attack2 closes the menu so the number keys switch weapons again.
/// Closed:    attack1 opens the menu.
///
/// Model and icon names were checked against the TF2 files.
/// </summary>
[Title( "Destruction PDA" )]
[Category( "Team Fortress 2" )]
public sealed class DestroyPda : Weapon, ITf2HeldWeapon
{
	string ITf2HeldWeapon.AnimationSet => "PDA";

	// resource/ui/destroy_menu/*_active.res: each building's name, status icon and where the icon sits on its card.
	static readonly (string Title, string NameToken, string Icon, float X, float Y, float Size)[] Kinds =
	[
		("Sentry Gun", "TF_Object_Sentry", "hud_obj_status_sentry_1", 10, 8, 80),
		("Dispenser", "TF_Object_Dispenser", "hud_obj_status_dispenser", 10, 16, 80),
		("Entrance", "TF_Object_Tele_Entrance_360", "hud_obj_status_tele_entrance", 20, 30, 60),
		("Exit", "TF_Object_Tele_Exit_360", "hud_obj_status_tele_exit", 20, 30, 60)
	];
	static readonly string[] SlotActions = ["Slot1", "Slot2", "Slot3", "Slot4"];

	bool _menuOpen = true;
	IDisposable _menuInput;

	public DestroyPda()
	{
		UsesAmmo = false;
	}

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		Tf2Teams.WeaponPair<DestroyPda>( 4, "pda_engineer_destroy", "Destruction PDA",
			"models/weapons/w_models/w_pda_engineer.mdl", "models/weapons/v_models/v_pda_engineer.mdl", w =>
			{
				w.DisplayName = "Destruction PDA";
				w.HoldType = WeaponHolds.Item;
				w.UsesAmmo = false;
				w.UsableByNpcs = false;
			}, v =>
			{
				v.ReplaceHands = false;
				// The same TF2 settings as the Construction PDA: viewmodel_fov 70 and minimized viewmodels.
				v.FieldOfView = 70;
				v.PositionOffset = new Vector3( 10, 0, -10 );
			} );

	bool IsLocal => IsActive && Owner is { IsProxy: false, UseInputControls: true };

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_menuOpen = true;
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		// Before the player's own update, which would open the weapon selection with the same keys.
		_menuInput = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, 0, ReadMenuKeys, nameof( DestroyPda ), "Demolish a building with the number keys" );
	}

	protected override void OnDisabled()
	{
		_menuInput?.Dispose();
		_menuInput = null;
		base.OnDisabled();
	}

	void ReadMenuKeys()
	{
		if ( !_menuOpen || !IsLocal ) return;
		for ( var kind = 0; kind < Kinds.Length; kind++ )
		{
			if ( !Input.Pressed( SlotActions[kind] ) ) continue;
			Input.ReleaseAction( SlotActions[kind] );
			if ( BuildingsOf( Owner, kind ).Any() ) RequestDemolish( kind );
			return;
		}
	}

	protected override void OnControl()
	{
		if ( _menuOpen )
		{
			if ( Input.Pressed( "attack2" ) ) _menuOpen = false;
		}
		else if ( !IsDeploying && Input.Pressed( "attack1" ) ) _menuOpen = true;
	}

	/// <summary>The newest one of that kind goes first.</summary>
	[Rpc.Host( NetFlags.OwnerOnly )]
	void RequestDemolish( int kind )
	{
		if ( kind < 0 || kind >= Kinds.Length || !IsActive || !Owner.IsValid() ) return;
		var building = BuildingsOf( Owner, kind ).OrderByDescending( x => x.GetComponent<BuiltBy>()?.Time ?? -1 ).FirstOrDefault();
		if ( building.IsValid() && building is Building engineer ) engineer.Demolish();
	}

	// Nobody is known to own one from the spawn menu, so those only count when there is no one else they could belong to.
	IEnumerable<Component> BuildingsOf( PlayerController player, int kind ) =>
		BuildingsOf( Scene, player, kind, includeUnowned: Connection.All.Count <= 1 );

	/// <summary>
	/// The player's standing buildings of one kind: 0 sentry, 1 dispenser, 2 entrance, 3 exit (the Construction PDA's order).
	/// <paramref name="includeUnowned"/> also counts ones spawned from the menu, which have no <see cref="BuiltBy"/>.
	/// </summary>
	internal static IEnumerable<Component> BuildingsOf( Scene scene, PlayerController player, int kind, bool includeUnowned )
	{
		var blue = Tf2Teams.IsBlue( player );
		IEnumerable<Component> all = kind switch
		{
			0 => scene.GetAllComponents<SentryGun>().Where( x => x.Blue == blue && x.Health > 0 ),
			1 => scene.GetAllComponents<Dispenser>().Where( x => x.Blue == blue && x.Health > 0 ),
			_ => scene.GetAllComponents<Teleporter>().Where( x => x.Blue == blue && x.Health > 0 && x.Exit == (kind == 3) )
		};
		var id = Tf2Teams.IdOf( player );
		return all.Where( x => x.GetComponent<BuiltBy>() is { } builder ? builder.Player == id : includeUnowned );
	}

	// ---- Menu ----
	// Laid out from TF2's resource/ui/destroy_menu/hudmenuengydestroy.res and its base_active and base_inactive item panels,
	// placed where scripts/hudlayout.res puts HudMenuEngyDestroy.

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
		if ( _menuOpen ) DrawMenu( painter, Tf2Hud.Layout.Centered( screen, -225, -59 ) );
		else BuildPda.DrawHint( painter, screen, $"{BuildPda.Key( "attack1" )}: open demolish menu" );
	}

	void DrawMenu( Painter painter, Tf2Hud.Layout menu )
	{
		var title = Tf2Hud.Localize( "Hud_Menu_Demolish_Title", "Demolish" );
		Tf2Hud.MenuBackground( painter, menu, 0, 14, 450, 170 );
		Tf2Hud.Fill( painter, menu.Area( 20, 51, 410, 2 ), Tf2Hud.ProgressOffWhite );
		Tf2Hud.Icon( painter, "ico_demolish", menu.Area( 0, -2, 64, 64 ), Color.White );
		Tf2Hud.Glyphs( painter, "tf2build", title, menu.Area( 69, 5, 300, 38 ), menu.Units( 27 ), Tf2Hud.Black, TextFlag.LeftCenter );
		Tf2Hud.Glyphs( painter, "tf2build", title, menu.Area( 68, 4, 300, 38 ), menu.Units( 27 ), Tf2Hud.TanLight, TextFlag.LeftCenter );
		Tf2Hud.Label( painter, BuildPda.CancelHint(), menu.Area( 218, 39, 200, 13 ), menu.Units( 8 ), Tf2Hud.TanLight, TextFlag.RightCenter, 500 );

		for ( var i = 0; i < Kinds.Length; i++ )
			DrawItem( painter, menu.Offset( 25 + i * 100, 51 ), i, BuildingsOf( Owner, i ).Count() );
	}

	void DrawItem( Painter painter, Tf2Hud.Layout item, int kind, int count )
	{
		var (title, token, icon, x, y, size) = Kinds[kind];
		var name = Tf2Hud.Localize( token, title );
		Tf2Hud.Label( painter, count > 1 ? $"{name} x{count}" : name, item.Area( 6, 0, 84, 15 ), item.Units( 8.9f ), Tf2Hud.TanLight, TextFlag.LeftCenter );

		if ( count > 0 )
		{
			Tf2Hud.ItemOutline( painter, item, Tf2Hud.ProgressOffWhite );
			Tf2Hud.Icon( painter, "ico_demolish", item.Area( 13, 18, 70, 70 ), Color.White );
			Tf2Hud.Icon( painter, icon, item.Area( x, y, size, size ), Color.White.WithAlpha( 0.5f ) );
		}
		else
		{
			Tf2Hud.ItemOutline( painter, item, Tf2Hud.ProgressOffWhiteTransparent );
			Tf2Hud.Label( painter, Tf2Hud.Localize( "TF_NotBuilt", "Not Built" ), item.Area( 10, 48, 80, 18 ), item.Units( 8.9f ), Tf2Hud.TanLight, TextFlag.Center );
		}
		BuildPda.DrawKey( painter, item, BuildPda.Key( SlotActions[kind] ), count > 0 ? 1 : 0.5f );
	}
}
