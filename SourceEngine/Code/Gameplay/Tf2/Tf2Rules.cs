using System;

namespace Source1.Tf2;

/// <summary>Anything that belongs to a TF2 team, such as an Engineer's building.</summary>
public interface ITf2Building
{
	bool Blue { get; }
}

public enum Tf2Team
{
	/// <summary>No team: in sandbox, players are on RED's side.</summary>
	None,
	Red,
	Blue
}

/// <summary>
/// What a TF2 game mode decides for the mount's weapons and buildings: each player's team and class, and their metal.
/// Set <see cref="Tf2Teams.Rules"/> to a game mode's own rules; without one, <see cref="SandboxTf2Rules"/> applies.
/// </summary>
public interface ITf2Rules
{
	Tf2Team TeamOf( PlayerController player );

	/// <summary>The player's TF2 class, such as "soldier", or null for none.</summary>
	string ClassOf( PlayerController player );

	int MetalOf( PlayerController player );

	/// <summary>Removes up to <paramref name="amount"/> metal on the host and returns how much was taken.</summary>
	int TakeMetal( PlayerController player, int amount );

	/// <summary>Adds up to <paramref name="amount"/> metal on the host and returns how much was added.</summary>
	int GiveMetal( PlayerController player, int amount );

	/// <summary>Whether a game mode menu has the keyboard, so weapons ignore their keys.</summary>
	bool MenuOpen { get; }
}

/// <summary>
/// The mount's rules when no game mode sets its own: nobody has a team or class, and each player keeps up to 200
/// metal, starting full.
/// </summary>
public sealed class SandboxTf2Rules : ITf2Rules
{
	public const int MaxMetal = 200;

	public Tf2Team TeamOf( PlayerController player ) => Tf2Team.None;
	public string ClassOf( PlayerController player ) => null;
	public bool MenuOpen => false;

	public int MetalOf( PlayerController player ) => Wallet( player, false ) is { } wallet ? wallet.Metal : MaxMetal;

	public int TakeMetal( PlayerController player, int amount )
	{
		if ( !Networking.IsHost || amount <= 0 || Wallet( player, true ) is not { } wallet ) return 0;
		var taken = Math.Min( amount, wallet.Metal );
		wallet.Metal -= taken;
		return taken;
	}

	public int GiveMetal( PlayerController player, int amount )
	{
		if ( !Networking.IsHost || amount <= 0 || Wallet( player, true ) is not { } wallet ) return 0;
		var given = Math.Clamp( MaxMetal - wallet.Metal, 0, amount );
		wallet.Metal += given;
		return given;
	}

	/// <summary>
	/// The player's metal lives on a small object the host owns, keyed by connection: a component the host added to a
	/// client's player wouldn't reach that client.
	/// </summary>
	static PlayerMetal Wallet( PlayerController player, bool create )
	{
		if ( !player.IsValid() ) return null;
		var id = Tf2Teams.IdOf( player );
		var wallet = player.Scene.GetAllComponents<PlayerMetal>().FirstOrDefault( x => x.Player == id );
		if ( wallet.IsValid() || !create || !Networking.IsHost ) return wallet.IsValid() ? wallet : null;
		var holder = new GameObject( false, "Engineer Metal" );
		wallet = holder.AddComponent<PlayerMetal>();
		wallet.Player = id;
		wallet.Metal = MaxMetal;
		holder.Enabled = true;
		holder.NetworkSpawn();
		return wallet;
	}
}

/// <summary>A player's metal under <see cref="SandboxTf2Rules"/>.</summary>
[Hide]
public sealed class PlayerMetal : Component
{
	/// <summary>The connection this metal belongs to, as <see cref="Tf2Teams.IdOf"/> gives it.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Player { get; set; }
	[Sync( SyncFlags.FromHost )] public int Metal { get; set; }
}
