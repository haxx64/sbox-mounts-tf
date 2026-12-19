using System;

namespace Source1.Tf2;

/// <summary>
/// Engineer building stats from the mounted game's scripts/objects.txt: build time, cost, upgrade cost and time, and
/// explosion sound. Values TF2 doesn't ship there (health per level, the wrench's repair and upgrade amounts) are
/// the TF2 wiki's and stay in <see cref="Building"/>.
/// </summary>
internal sealed record BuildingData( float BuildTime, int Cost, int UpgradeCost, float UpgradeDuration, string ExplodeSound )
{
	const string ObjectsPath = "scripts/objects.txt";
	static Dictionary<string, BuildingData> _objects;

	/// <summary>The stats for an objects.txt block such as OBJ_SENTRYGUN, or <paramref name="fallback"/> when it can't be read.</summary>
	public static BuildingData Get( string objectName, BuildingData fallback )
	{
		if ( _objects is not { Count: > 0 } )
		{
			var loaded = Load();
			if ( loaded.Count > 0 ) _objects = loaded;
			else return fallback;
		}
		return _objects.GetValueOrDefault( objectName ) ?? fallback;
	}

	static Dictionary<string, BuildingData> Load()
	{
		var result = new Dictionary<string, BuildingData>( StringComparer.OrdinalIgnoreCase );
		if ( Sandbox.Mounting.Directory.Get( "tf2" ) is not SourceGameMount mount || !mount.TryOpenContentFile( ObjectsPath, out var stream ) )
			return result;
		string text;
		using ( var reader = new StreamReader( stream ) ) text = reader.ReadToEnd();
		var root = VmtFile.ParseKeyValues( text, ObjectsPath, diagnostic => Log.Trace( $"objects.txt:{diagnostic.Line}: {diagnostic.Message}" ) )
			.FirstOrDefault( x => x.IsBlock && x.Name.Equals( "objects", StringComparison.OrdinalIgnoreCase ) );
		if ( root is null ) return result;
		foreach ( var block in root.Children.Where( x => x.IsBlock ) )
		{
			var values = block.Values;
			float Number( string key, float fallback ) => values.GetValueOrDefault( key ) is { } v && float.TryParse( v, System.Globalization.CultureInfo.InvariantCulture, out var n ) ? n : fallback;
			result[block.Name] = new BuildingData( Number( "BuildTime", 20 ), (int)Number( "Cost", 0 ), (int)Number( "UpgradeCost", 200 ),
				Number( "UpgradeDuration", 1.5f ), values.GetValueOrDefault( "ExplodeSound" ) );
		}
		return result;
	}
}
