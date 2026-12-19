namespace Source1.Tf2;

/// <summary>Thrown liquids splash every character in range: enemies get the liquid's condition, teammates are put out.</summary>
internal static class JarCoating
{
	/// <summary>How long Jarate, Mad Milk and gas last on someone they splash (TF2 wiki).</summary>
	public const float Duration = 10;

	internal static void Splash( LaunchedRound shot, Payload liquid, HashSet<GameObject> affected )
	{
		var cond = liquid switch { Payload.Milk => Tf2Cond.Milked, Payload.Gas => Tf2Cond.Gassed, _ => Tf2Cond.Jarated };
		foreach ( var hit in shot.Scene.FindInPhysics( new Sphere( shot.WorldPosition, 200 ) ) )
		{
			var actor = LaunchedRound.Character( hit );
			if ( !actor.IsValid() || affected.Contains( actor ) ) continue;
			if ( shot.Scene.Trace.Ray( shot.WorldPosition, Npcs.CapturePoint( actor ) ).WithTag( "world" ).Run().Hit ) continue;
			affected.Add( actor );
			if ( shot.Friendly( actor ) ) Tf2Status.Extinguish( actor );
			else Tf2Status.Add( actor, cond, ItemAttributes.Hook( shot.Weapon, "jarate_duration", Duration ), shot.Attacker, shot.Weapon );
		}
	}
}
