namespace Source1.Tf2;

/// <summary>The Engineer's metal, kept by the current <see cref="ITf2Rules"/> (200 each in Sandbox).</summary>
internal static class EngineerMetal
{
	static PlayerController ControllerOf( GameObject player ) =>
		player.IsValid() ? player.GetComponentInParent<PlayerController>() ?? player.GetComponentInChildren<PlayerController>() : null;

	public static int Get( GameObject player ) => ControllerOf( player ) is { } controller ? Tf2Teams.Rules.MetalOf( controller ) : 0;

	/// <summary>Removes up to <paramref name="amount"/> metal and returns what was taken. Host only.</summary>
	public static int Take( GameObject player, int amount ) => ControllerOf( player ) is { } controller ? Tf2Teams.Rules.TakeMetal( controller, amount ) : 0;

	/// <summary>The wrench <paramref name="player"/> carries, if any.</summary>
	public static Melee WrenchOf( GameObject player ) =>
		player?.GetComponent<BaseInventoryComponent>()?.Items.OfType<Melee>().FirstOrDefault( x => x.IsWrench );
}
