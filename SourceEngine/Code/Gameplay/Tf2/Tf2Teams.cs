using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>
/// The Spy's cloak and disguise for one player. It lives on a small object the host creates and owns, keyed by the
/// player's connection, because a component the host adds to a client's player wouldn't reach that client.
/// </summary>
[Hide]
public sealed class Tf2SpyState : Component
{
	/// <summary>The connection this belongs to, as <see cref="Tf2Teams.IdOf"/> gives it.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Player { get; set; }
	/// <summary>The Invis Watch's meter, 0 to 100.</summary>
	[Sync( SyncFlags.FromHost )] public float CloakMeter { get; set; } = 100;
	PlayerController _player;
	/// <summary>The player this belongs to, if they're in the scene.</summary>
	public PlayerController Owner => _player.IsValid() && Tf2Teams.IdOf( _player ) == Player ? _player
		: _player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => Tf2Teams.IdOf( x ) == Player );
	/// <summary>Whether the Spy has the cloak on (it may still be fading in or out): the <see cref="Tf2Cond.Cloaked"/> condition.</summary>
	public bool Cloaked => Owner is { } player && Tf2Status.Has( player.GameObject, Tf2Cond.Cloaked );
	/// <summary>How invisible the Spy is, 0 to 1.</summary>
	[Sync( SyncFlags.FromHost )] public float Invisibility { get; set; }
	/// <summary>The class others see the Spy as, or empty when undisguised.</summary>
	[Sync( SyncFlags.FromHost )] public string DisguiseClass { get; set; }
	[Sync( SyncFlags.FromHost )] public bool DisguiseBlue { get; set; }

	/// <summary>Whether the player may use the Spy's tools: a Spy, or anyone at all when the rules give out no classes.</summary>
	public static bool IsSpy( PlayerController player ) => player.IsValid() && Tf2Teams.ClassOf( player ) is null or "spy";

	/// <summary>Whether this player's weapons are held back: a Spy who is cloaked or still fading, or a Scout under Bonk!.</summary>
	public static bool BlocksAttack( PlayerController player ) =>
		player.IsValid() && Tf2Status.Has( player.GameObject, Tf2Cond.Bonked )
		|| IsSpy( player ) && Tf2Teams.Of( player ) is { } state && (state.Cloaked || state.Invisibility > 0);

	/// <summary>Whether others should see this player at all, for sentries and other targeting.</summary>
	public static bool IsHidden( GameObject target ) =>
		target?.GetComponent<PlayerController>() is { } player && Tf2Teams.Of( player ) is { Invisibility: >= 0.9f };

	/// <summary>The disguise's apparent team, for sentries and friendly checks; null when not disguised.</summary>
	public static bool? DisguisedAs( GameObject target ) =>
		target?.GetComponent<PlayerController>() is { } player && Tf2Teams.Of( player ) is { DisguiseClass.Length: > 0 } state ? state.DisguiseBlue : null;
}

/// <summary>
/// Teams and classes as the mount's weapons and buildings see them, from the current <see cref="ITf2Rules"/>. A player
/// without a team counts as RED, so RED buildings help players and BLU buildings attack them.
/// </summary>
public static class Tf2Teams
{
	/// <summary>Whether <paramref name="target"/> is on the same TF2 team as <paramref name="attacker"/>, or is them.</summary>
	public static bool IsTeammate( GameObject attacker, GameObject target )
	{
		var player = attacker?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || !Tf2Teams.HasTeam( player ) ) return false;
		if ( target.GetComponentInParent<PlayerController>() == player ) return true;
		return Tf2Teams.DispositionOf( Tf2Teams.IsBlue( player ), target ) == Disposition.Friendly;
	}

	public static Vector3 CenterOf( GameObject target ) =>
		target.GetComponent<PlayerController>() is { } player ? player.WorldPosition + Vector3.Up * (player.CurrentHeight * 0.5f) : target.GetBounds().Center;

	static ITf2Rules _rules;
	static readonly SandboxTf2Rules Sandbox = new();

	/// <summary>The rules in force. A game mode sets its own; set null to go back to the sandbox rules.</summary>
	public static ITf2Rules Rules
	{
		// Rules that belong to a scene count only while that scene is the active one, so a stopped game's rules lapse.
		get => _rules is GameObjectSystem system && system.Scene != Game.ActiveScene ? Sandbox : _rules ?? Sandbox;
		set => _rules = value;
	}

	/// <summary>
	/// A RED and a BLU spawn-menu entry for a TF2 tool that isn't in the item schema's weapon list, such as the PDAs.
	/// <paramref name="slot"/> counts from 0, so 3 is the 4 key.
	/// </summary>
	internal static IEnumerable<EntityDefinition> WeaponPair<T>( int slot, string name, string title, string worldModel, string viewModel,
		Action<T> configure, Action<ViewModel> configureView = null ) where T : Weapon, new()
	{
		foreach ( var blue in new[] { false, true } )
			foreach ( var definition in EntityPrefab.WeaponSet<T>( "tf2", (WeaponBucket)slot, VariantName( name, blue ), $"{title} ({(blue ? "BLU" : "RED")})",
				worldModel, viewModel, w =>
				{
					configure( w );
					w.GameObject.AddComponent<TeamSkin>().Blue = blue;
				}, v =>
				{
					configureView?.Invoke( v );
					v.GameObject.AddComponent<TeamSkin>().Blue = blue;
				} ) )
				yield return definition;
	}

	/// <summary>The suffix of a BLU spawn-menu entry: <c>directhit</c> is RED, <c>directhit_blu</c> BLU.</summary>
	public const string BlueSuffix = "_blu";

	/// <summary>Splits a weapon or building entity name into the item it is and whether it's the BLU entry.</summary>
	public static (string Name, bool Blue) SplitVariant( string name ) =>
		name is not null && name.EndsWith( BlueSuffix, StringComparison.OrdinalIgnoreCase ) ? (name[..^BlueSuffix.Length], true) : (name, false);

	/// <summary>The spawn-menu entity name of <paramref name="name"/> for a team.</summary>
	public static string VariantName( string name, bool blue ) => blue ? name + BlueSuffix : name;

	public static Tf2Team TeamOf( PlayerController player ) => player.IsValid() ? Rules.TeamOf( player ) : Tf2Team.None;

	public static bool HasTeam( PlayerController player ) => TeamOf( player ) != Tf2Team.None;

	public static bool IsBlue( PlayerController player ) => TeamOf( player ) == Tf2Team.Blue;

	/// <summary>The player's TF2 class, such as "soldier", or null.</summary>
	public static string ClassOf( PlayerController player ) => player.IsValid() ? Rules.ClassOf( player ) : null;

	/// <summary>
	/// How a RED (<paramref name="blue"/> false) or BLU side sees <paramref name="actor"/>. Buildings and players go by
	/// team; NPCs go by faction, with RED on the player's side and BLU on the enemies' side.
	/// </summary>
	public static Disposition DispositionOf( bool blue, GameObject actor )
	{
		if ( !actor.IsValid() ) return Disposition.Neutral;
		if ( actor.GetComponentInParent<ITf2Building>() is { } building )
			return building.Blue == blue ? Disposition.Friendly : Disposition.Hostile;
		if ( actor.GetComponentInParent<PlayerController>() is { } player && player.IsValid() )
			return IsBlue( player ) == blue ? Disposition.Friendly : Disposition.Hostile;
		return actor.GetComponentInParent<BaseNpc>()?.Faction switch
		{
			Factions.Enemy => blue ? Disposition.Friendly : Disposition.Hostile,
			Factions.Player or Factions.Ally or Factions.Citizen => blue ? Disposition.Hostile : Disposition.Friendly,
			Factions.Monster => Disposition.Hostile,
			_ => Disposition.Neutral
		};
	}

	/// <summary>
	/// Whether <paramref name="attacker"/>'s weapons spare <paramref name="target"/>: themselves, and teammates when the
	/// attacker is on a team.
	/// </summary>
	public static bool AreFriends( GameObject attacker, GameObject target )
	{
		var player = attacker?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || !target.IsValid() ) return false;
		if ( target.GetComponentInParent<PlayerController>() == player ) return true;
		return HasTeam( player ) && DispositionOf( IsBlue( player ), target ) == Disposition.Friendly;
	}

	/// <summary>The id a player's own things carry (buildings, metal, Spy state). It belongs to their connection, so it survives dying.</summary>
	public static Guid IdOf( PlayerController player ) => player.Network.Owner?.Id ?? Guid.Empty;

	/// <summary>The player this machine controls, if any.</summary>
	public static PlayerController Local( Scene scene ) =>
		scene?.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );

	/// <summary>The player's Spy state. The host creates it when <paramref name="create"/> is set.</summary>
	public static Tf2SpyState Of( PlayerController player, bool create = false )
	{
		if ( !player.IsValid() ) return null;
		var id = Tf2Teams.IdOf( player );
		var state = player.Scene.GetAllComponents<Tf2SpyState>().FirstOrDefault( x => x.Player == id );
		if ( state.IsValid() || !create || !Networking.IsHost ) return state.IsValid() ? state : null;
		var holder = new GameObject( false, "Spy" );
		state = holder.AddComponent<Tf2SpyState>();
		state.Player = id;
		holder.Enabled = true;
		holder.NetworkSpawn();
		return state;
	}
}

/// <summary>Host housekeeping for players who leave: their metal and Spy objects are removed.</summary>
public sealed class Tf2PlayerCleanup : GameObjectSystem<Tf2PlayerCleanup>
{
	TimeUntil _nextCheck;

	public Tf2PlayerCleanup( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 0, Check, "Tf2PlayerCleanup" );
	}

	void Check()
	{
		if ( !Networking.IsHost || Scene.IsEditor || !Networking.IsActive || _nextCheck > 0 ) return;
		_nextCheck = 1;
		var connected = Connection.All.Select( x => x.Id ).ToHashSet();
		bool Gone( Guid id ) => id != Guid.Empty && !connected.Contains( id );
		foreach ( var metal in Scene.GetAllComponents<PlayerMetal>().Where( x => Gone( x.Player ) ).ToList() )
			metal.GameObject.Destroy();
		foreach ( var spy in Scene.GetAllComponents<Tf2SpyState>().Where( x => Gone( x.Player ) ).ToList() )
			spy.GameObject.Destroy();
	}
}

/// <summary>
/// Shows a weapon in its team's colours: skin 0 is RED and skin 1 BLU on TF2's class arms and team-coloured items. The
/// spawn-menu entry sets the default; once the holder picks a team, it follows theirs.
/// </summary>
[Hide]
public sealed class TeamSkin : Component
{
	[Property] public bool Blue { get; set; }

	protected override void OnUpdate()
	{
		var player = GetComponentInParent<PlayerController>();
		var blue = Tf2Teams.HasTeam( player ) ? Tf2Teams.IsBlue( player ) : Blue;
		var group = blue ? "Skin 1" : "Skin 0";
		foreach ( var renderer in GetComponentsInChildren<SkinnedModelRenderer>( true ) )
			if ( renderer.Model is { MaterialGroupCount: > 1 } && renderer.MaterialGroup != group ) renderer.MaterialGroup = group;
	}
}
