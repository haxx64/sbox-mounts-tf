using System;

namespace Source1.Tf2;

/// <summary>
/// Applies item attributes that change how a player moves. For now, jump height from the active weapon
/// (mod_jump_height_from_weapon, the Winger). Jump height grows with the square of jump speed, so speed scales by its root.
/// </summary>
internal sealed class ItemMovement : GameObjectSystem
{
	readonly Dictionary<PlayerController, (float Base, float Scale)> _jumps = new();

	public ItemMovement( Scene scene ) : base( scene ) => Listen( Stage.StartUpdate, 0, Update, "TF2 item movement" );

	void Update()
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var scale = ItemAttributes.HookCarried( player.GameObject, "mod_jump_height_from_weapon", 1, activeOnly: true );
			if ( !_jumps.TryGetValue( player, out var jump ) )
			{
				if ( scale == 1 ) continue;
				jump = (player.JumpSpeed, 1);
			}
			if ( scale == jump.Scale ) continue;
			// Someone else changed the jump speed since: take theirs as the new base.
			var expected = jump.Base * MathF.Sqrt( jump.Scale );
			if ( MathF.Abs( player.JumpSpeed - expected ) > 0.01f ) jump.Base = player.JumpSpeed;
			player.JumpSpeed = jump.Base * MathF.Sqrt( scale );
			if ( scale == 1 ) _jumps.Remove( player );
			else _jumps[player] = (jump.Base, scale);
		}
		if ( _jumps.Count > 0 )
			foreach ( var gone in _jumps.Keys.Where( x => !x.IsValid() ).ToList() ) _jumps.Remove( gone );
	}
}
