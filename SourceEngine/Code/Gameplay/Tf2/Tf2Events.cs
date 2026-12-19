namespace Source1.Tf2;

/// <summary>
/// Scene events the shared TF2 weapons raise, so class tools and unlocks can join in without the shared code knowing
/// about them. Implement on a component or a <see cref="GameObjectSystem"/>.
/// </summary>
public interface ITf2WeaponEvents : ISceneEvent<ITf2WeaponEvents>
{
	/// <summary>A player's weapon attacked: fired, swung or threw. Raised where the attack runs.</summary>
	void OnAttacked( GameObject attacker ) { }
}

/// <summary>A weapon that tells the TF2 player model which of its animation sets to hold it with, such as PDA or MELEE.</summary>
public interface ITf2HeldWeapon
{
	string AnimationSet { get; }
}
