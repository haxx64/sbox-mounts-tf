namespace Source1.Tf2;

/// <summary>Told on the host when a player is pushed by their own blast, as in a rocket jump.</summary>
public interface ITf2SelfBlastListener
{
	void OnSelfBlastPush( PlayerController player, Vector3 velocity );
}

/// <summary>A launcher whose own blasts hurt its user less while airborne, like the Soldier's rocket launchers.</summary>
public interface ITf2BlastJumper
{
}
