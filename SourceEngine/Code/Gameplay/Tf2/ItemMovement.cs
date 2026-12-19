using System;

namespace Source1.Tf2;

/// <summary>
/// Applies what changes how a player moves: item attributes (move speed while carried or out, and the Winger's jump
/// height while out) and <see cref="Tf2Status"/> conditions (speed boosts, dazes and slows). It remembers each player's own
/// speeds and reapplies on top of them, taking any outside change as the new base.
/// Jump height grows with the square of jump speed, so jump speed scales by the attribute's root.
/// </summary>
internal sealed class ItemMovement : GameObjectSystem
{
	sealed class Applied
	{
		public float BaseWalk, BaseRun, BaseJump;
		public float Walk, Run, Jump;
	}

	readonly Dictionary<PlayerController, Applied> _players = new();

	public ItemMovement( Scene scene ) : base( scene ) => Listen( Stage.StartUpdate, 0, Update, "TF2 item movement" );

	void Update()
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var owner = player.GameObject;
			var speed = ItemAttributes.HookCarried( owner, "mult_player_movespeed", 1 ) * ItemAttributes.HookCarried( owner, "mult_player_movespeed_active", 1 );
			// Ali Baba's Wee Booties and the Bootlegger only speed up a Demoman who also carries a shield.
			if ( owner.GetComponent<BaseInventoryComponent>()?.Items.OfType<Shield>().Any() == true )
				speed = ItemAttributes.HookCarried( owner, "mult_player_movespeed_shieldrequired", speed );
			var jump = MathF.Sqrt( ItemAttributes.HookCarried( owner, "mod_jump_height_from_weapon", 1, activeOnly: true ) );
			var conditions = Tf2Status.Of( owner ) != Tf2Cond.None;

			if ( !_players.TryGetValue( player, out var applied ) )
			{
				if ( speed == 1 && jump == 1 && !conditions ) continue;
				applied = new Applied { BaseWalk = player.WalkSpeed, BaseRun = player.RunSpeed, BaseJump = player.JumpSpeed };
				applied.Walk = applied.BaseWalk;
				applied.Run = applied.BaseRun;
				applied.Jump = applied.BaseJump;
				_players[player] = applied;
			}

			// Someone else changed a speed since: take theirs as the new base.
			if ( MathF.Abs( player.WalkSpeed - applied.Walk ) > 0.01f ) applied.BaseWalk = player.WalkSpeed;
			if ( MathF.Abs( player.RunSpeed - applied.Run ) > 0.01f ) applied.BaseRun = player.RunSpeed;
			if ( MathF.Abs( player.JumpSpeed - applied.Jump ) > 0.01f ) applied.BaseJump = player.JumpSpeed;

			applied.Walk = player.WalkSpeed = Tf2Status.AdjustSpeed( owner, applied.BaseWalk * speed );
			applied.Run = player.RunSpeed = Tf2Status.AdjustSpeed( owner, applied.BaseRun * speed );
			applied.Jump = player.JumpSpeed = applied.BaseJump * jump;

			if ( speed == 1 && jump == 1 && !conditions ) _players.Remove( player );
		}
		if ( _players.Keys.Any( x => !x.IsValid() ) )
			foreach ( var gone in _players.Keys.Where( x => !x.IsValid() ).ToList() ) _players.Remove( gone );
	}
}
