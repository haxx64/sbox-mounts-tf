namespace Source1.Tf2;

/// <summary>What drinks, lunchboxes and banners do, as conditions on <see cref="Tf2Status"/>. Durations are the TF2 wiki's.</summary>
internal static class EquipmentEffects
{
	public const float BannerTime = 10, DrinkTime = 8, SteakTime = 16, ChocolateTime = 30, ChocolateHealth = 50;

	internal static void Apply( PlayerController player, Tool tool, string item )
	{
		if ( !Networking.IsHost || !player.IsValid() ) return;
		var target = player.GameObject;
		var point = player.WorldPosition + Vector3.Up * 42;
		switch ( tool )
		{
			case Tool.Lunch:
				Eat( target, item );
				Equipment.Play( "Heavy.SandwichEat", point, "healthgained_red_large" );
				break;
			case Tool.Drink:
				Tf2Status.Add( target, item == "crit_a_cola" ? Tf2Cond.CritCola : Tf2Cond.Bonked, DrinkTime );
				Equipment.Play( "Scout.DodgeCanDrink", point, "bonk_text" );
				break;
			case Tool.Banner:
				var cond = item switch
				{
					"concheror" => Tf2Cond.Conched,
					"battalions_backup" => Tf2Cond.Defended,
					_ => Tf2Cond.MiniCritBoosted
				};
				Tf2Status.Add( target, cond, BannerTime );
				Equipment.Play( "Weapon_BuffBanner.BuffOn", point );
				break;
		}
	}

	static void Eat( GameObject target, string item )
	{
		switch ( item )
		{
			case "buffalo_steak_sandvich":
				Tf2Status.Add( target, Tf2Cond.EnergyBuff, SteakTime );
				break;
			case "dalokohs_bar":
			case "fishcake":
				Tf2Status.AddBonusHealth( target, ChocolateHealth, ChocolateTime );
				Heal( target, 100 );
				break;
			default:
				Heal( target, item == "second_banana" ? 200 : 300 );
				break;
		}
	}

	static void Heal( GameObject target, float amount )
	{
		if ( Npcs.HealthOf( target ) is { Health: > 0 } health && health.Health < health.MaxHealth )
			health.Health = System.Math.Min( health.MaxHealth, health.Health + amount );
	}
}
