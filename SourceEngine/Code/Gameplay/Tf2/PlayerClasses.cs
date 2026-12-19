using System;

namespace Source1.Tf2;

/// <summary>A class's numbers from its script in scripts/playerclasses: health, run speed and how much of each ammo it carries.</summary>
internal sealed record PlayerClassData( string Name, int Health, float Speed, IReadOnlyDictionary<string, int> AmmoMax )
{
	/// <summary>The most of <paramref name="ammo"/> (tf_ammo_primary, tf_ammo_secondary, tf_ammo_metal) this class carries, or 0.</summary>
	public int MaxAmmo( string ammo ) => AmmoMax.GetValueOrDefault( ammo );
}

/// <summary>TF2's class scripts, read from the user's install the first time a class is asked for.</summary>
internal static class PlayerClasses
{
	static readonly Dictionary<string, PlayerClassData> _loaded = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The class scripts' names, which differ from the arms and item names for two classes.</summary>
	public static string ScriptName( string name ) => name?.ToLowerInvariant() switch
	{
		"heavy" => "heavyweapons",
		"demo" => "demoman",
		var other => other
	};

	/// <summary>The data for a class (soldier, demo or demoman, heavy or heavyweapons, ...), or null when it can't be read.</summary>
	public static PlayerClassData Get( string name )
	{
		var script = ScriptName( name );
		if ( string.IsNullOrEmpty( script ) ) return null;
		lock ( _loaded )
		{
			if ( _loaded.TryGetValue( script, out var known ) ) return known;
			var data = Load( script );
			if ( data is not null ) _loaded[script] = data;
			return data;
		}
	}

	static PlayerClassData Load( string script )
	{
		if ( Sandbox.Mounting.Directory.Get( "tf2" ) is not SourceGameMount mount ) return null;
		var path = $"scripts/playerclasses/{script}.txt";
		if ( !mount.TryOpenContentFile( path, out var stream ) )
		{
			path = Path.ChangeExtension( path, ".ctx" );
			if ( !mount.TryOpenContentFile( path, out stream ) ) return null;
		}

		byte[] bytes;
		using ( stream )
		using ( var copy = new MemoryStream() )
		{
			stream.CopyTo( copy );
			bytes = copy.ToArray();
		}
		var root = WeaponScript.Parse( WeaponScript.Decode( bytes, path, Mount.ScriptKey ), path, "PlayerClass" );
		if ( root is null ) return null;

		var p = new VmtParameters( root.Values, path );
		var ammo = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		foreach ( var entry in root.GetBlock( "AmmoMax" )?.Children ?? [] )
			if ( !entry.IsBlock && int.TryParse( entry.Value, out var count ) ) ammo[entry.Name] = count;
		return new PlayerClassData( p.String( "name" ) ?? script, p.Integer( "health_max", 125 ), p.Float( "speed_max", 300 ), ammo );
	}
}
