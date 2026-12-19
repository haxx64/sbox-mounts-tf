using System;
using System.Text;

namespace Source1.Tf2;

/// <summary>How values of one attribute class combine, from the attribute's <c>description_format</c> in items_game.txt.</summary>
internal enum AttributeFormat
{
	/// <summary>Multiplies: value_is_percentage and value_is_inverted_percentage.</summary>
	Multiply,
	/// <summary>Adds: value_is_additive and value_is_additive_percentage.</summary>
	Add,
	/// <summary>Bitwise OR of integer flags: value_is_or.</summary>
	Or,
	/// <summary>Not a number to combine, such as a date, an item or a particle index. The last value wins.</summary>
	Set
}

/// <summary>One attribute on an item: its name in items_game.txt, the class code looks it up by, and its value.</summary>
internal readonly record struct ItemAttribute( string Name, string Class, float Value, AttributeFormat Format );

/// <summary>An item definition from items_game.txt, with its prefabs merged in.</summary>
internal sealed class ItemDefinition
{
	public int Index { get; init; }
	/// <summary>The schema name, such as "The Direct Hit" or "TF_WEAPON_ROCKETLAUNCHER".</summary>
	public string Name { get; init; }
	/// <summary>The weapon family's entity class, such as tf_weapon_rocketlauncher_directhit, or tf_wearable.</summary>
	public string ItemClass { get; init; }
	/// <summary>primary, secondary, melee, pda, pda2, building or a cosmetic slot.</summary>
	public string Slot { get; init; }
	/// <summary>The classes that can equip it, in the class scripts' names (soldier, demoman, heavy, ...).</summary>
	public IReadOnlyList<string> Classes { get; init; }
	public string Model { get; init; }
	public IReadOnlyList<ItemAttribute> Attributes { get; init; }

	/// <summary>The combined value of every attribute of this class on the item, applied to <paramref name="value"/>.</summary>
	public float Hook( string attributeClass, float value )
	{
		foreach ( var attribute in Attributes )
			if ( attribute.Class == attributeClass ) value = ItemSchema.Combine( value, attribute );
		return value;
	}

	public bool Has( string attributeClass ) => Attributes.Any( x => x.Class == attributeClass );
}

/// <summary>
/// TF2's item schema (scripts/items/items_game.txt), read from the user's install the first time anything asks for it.
/// Items are found by defindex, or by a slug of their schema name (the names the mount's spawn entries use).
/// </summary>
internal static class ItemSchema
{
	const string SchemaPath = "scripts/items/items_game.txt";

	sealed record Data( Dictionary<int, ItemDefinition> ByIndex, Dictionary<string, ItemDefinition> BySlug,
		Dictionary<string, ItemDefinition> ByItemClass );

	static Data _data;
	static SourceGameMount _failedMount;
	static readonly object _loadLock = new();

	static Data CurrentData
	{
		get
		{
			if ( _data is { } loaded ) return loaded;
			var mount = Sandbox.Mounting.Directory.Get( "tf2" ) as SourceGameMount;
			if ( mount is null || ReferenceEquals( mount, _failedMount ) ) return null;
			lock ( _loadLock )
			{
				if ( _data is not null ) return _data;
				if ( ReferenceEquals( mount, _failedMount ) ) return null;
				var data = Load();
				if ( data is not null ) _data = data;
				else _failedMount = mount;
				return data;
			}
		}
	}

	/// <summary>Whether the schema was read. It isn't when TF2 isn't mounted.</summary>
	public static bool Loaded => CurrentData is not null;

	public static ItemDefinition Find( int index ) => CurrentData?.ByIndex.GetValueOrDefault( index );

	/// <summary>
	/// The item for a spawn entry name such as direct_hit, or for a stock weapon family such as rocketlauncher
	/// (TF_WEAPON_ROCKETLAUNCHER). Null when the schema has no such item.
	/// </summary>
	public static ItemDefinition Find( string name )
	{
		if ( string.IsNullOrEmpty( name ) || CurrentData is not { } data ) return null;
		name = Aliases.GetValueOrDefault( name, name );
		return data.BySlug.GetValueOrDefault( name ) ?? data.BySlug.GetValueOrDefault( "tf_weapon_" + name )
			?? data.BySlug.GetValueOrDefault( Slug( name ) );
	}

	/// <summary>Spawn entry names whose schema name doesn't slug to them.</summary>
	static readonly Dictionary<string, string> Aliases = new()
	{
		["sapper"] = "tf_weapon_builder_spy",
		["panic_attack"] = "panic_attack_shotgun",
		["huo_long_heater"] = "huo_long_heatmaker",
		["claidheamh_mor"] = "claidheamohmor",
	};

	/// <summary>The stock item for a weapon entity class, such as tf_weapon_rocketlauncher.</summary>
	public static ItemDefinition Stock( string itemClass ) => CurrentData?.ByItemClass.GetValueOrDefault( itemClass );

	public static IEnumerable<ItemDefinition> All => CurrentData?.ByIndex.Values ?? Enumerable.Empty<ItemDefinition>();

	/// <summary>A schema name as a spawn entry name: "The Loch-n-Load" is loch_n_load, "Pretty Boy's Pocket Pistol" is pretty_boys_pocket_pistol.</summary>
	public static string Slug( string name )
	{
		var text = name.Trim();
		if ( text.StartsWith( "The ", StringComparison.OrdinalIgnoreCase ) ) text = text[4..];
		var slug = new StringBuilder( text.Length );
		foreach ( var c in text )
		{
			if ( c is '\'' or '.' or '!' ) continue;
			if ( char.IsAsciiLetterOrDigit( c ) ) slug.Append( char.ToLowerInvariant( c ) );
			else if ( slug.Length > 0 && slug[^1] != '_' ) slug.Append( '_' );
		}
		return slug.ToString().TrimEnd( '_' );
	}

	internal static float Combine( float value, in ItemAttribute attribute ) => attribute.Format switch
	{
		AttributeFormat.Multiply => value * attribute.Value,
		AttributeFormat.Add => value + attribute.Value,
		AttributeFormat.Or => (int)value | (int)attribute.Value,
		_ => attribute.Value
	};

	static AttributeFormat Format( string format ) => format switch
	{
		"value_is_percentage" or "value_is_inverted_percentage" => AttributeFormat.Multiply,
		"value_is_additive" or "value_is_additive_percentage" => AttributeFormat.Add,
		"value_is_or" => AttributeFormat.Or,
		_ => AttributeFormat.Set
	};

	static Data Load()
	{
		if ( Sandbox.Mounting.Directory.Get( "tf2" ) is not SourceGameMount mount || !mount.TryOpenContentFile( SchemaPath, out var stream ) )
			return null;

		string text;
		using ( var reader = new StreamReader( stream ) ) text = reader.ReadToEnd();
		var root = VmtFile.ParseKeyValues( text, SchemaPath, diagnostic => Log.Trace( $"items_game.txt:{diagnostic.Line}: {diagnostic.Message}" ) )
			.FirstOrDefault( x => x.IsBlock && x.Name.Equals( "items_game", StringComparison.OrdinalIgnoreCase ) );
		if ( root is null ) return null;

		// Attribute definitions by name, for static_attrs (which give only a name and a value) and for each class's format.
		var definitions = new Dictionary<string, (string Class, AttributeFormat Format)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var attribute in root.GetBlock( "attributes" )?.Children ?? [] )
		{
			if ( !attribute.IsBlock || attribute.Values.GetValueOrDefault( "name" ) is not { } name ) continue;
			definitions[name] = (attribute.Values.GetValueOrDefault( "attribute_class" ), Format( attribute.Values.GetValueOrDefault( "description_format" ) ));
		}

		var prefabs = new Dictionary<string, VmtNode>( StringComparer.OrdinalIgnoreCase );
		foreach ( var prefab in root.GetBlock( "prefabs" )?.Children ?? [] )
			if ( prefab.IsBlock ) prefabs[prefab.Name] = prefab;

		var data = new Data( new(), new( StringComparer.OrdinalIgnoreCase ), new( StringComparer.OrdinalIgnoreCase ) );
		foreach ( var node in root.GetBlock( "items" )?.Children ?? [] )
		{
			if ( !node.IsBlock || !int.TryParse( node.Name, out var index ) ) continue;
			var item = Read( index, node, prefabs, definitions );
			data.ByIndex[index] = item;
			if ( item.Name is null ) continue;
			// The first item with a slug keeps it: later entries are usually event or promotional copies.
			data.BySlug.TryAdd( Slug( item.Name ), item );
			if ( item.Name.StartsWith( "TF_WEAPON_", StringComparison.Ordinal ) && item.ItemClass is { } itemClass )
				data.ByItemClass.TryAdd( itemClass, item );
		}
		Log.Trace( $"TF2 item schema: {data.ByIndex.Count} items, {definitions.Count} attributes" );
		return data;
	}

	/// <summary>An item's keys after its prefabs, in order, with the item's own keys applied last.</summary>
	static ItemDefinition Read( int index, VmtNode node, Dictionary<string, VmtNode> prefabs, Dictionary<string, (string Class, AttributeFormat Format)> definitions )
	{
		var values = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var classes = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		// Later layers replace an attribute of the same name, as an item overrides its prefab.
		var attributes = new Dictionary<string, ItemAttribute>( StringComparer.OrdinalIgnoreCase );

		void Apply( VmtNode layer, int depth )
		{
			if ( depth > 16 ) return;
			if ( layer.Values.GetValueOrDefault( "prefab" ) is { } names )
				foreach ( var name in names.Split( ' ', StringSplitOptions.RemoveEmptyEntries ) )
					if ( prefabs.TryGetValue( name, out var prefab ) ) Apply( prefab, depth + 1 );

			foreach ( var (key, value) in layer.Values ) values[key] = value;
			if ( layer.GetBlock( "used_by_classes" ) is { } used )
				foreach ( var entry in used.Children )
					if ( entry.Value != "0" ) classes.Add( entry.Name );

			foreach ( var attribute in layer.GetBlock( "attributes" )?.Children ?? [] )
			{
				if ( !attribute.IsBlock || !float.TryParse( attribute.Values.GetValueOrDefault( "value" ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number ) )
					continue;
				var known = definitions.GetValueOrDefault( attribute.Name );
				var attributeClass = attribute.Values.GetValueOrDefault( "attribute_class" ) ?? known.Class;
				if ( attributeClass is null ) continue;
				attributes[attribute.Name] = new( attribute.Name, attributeClass, number, known.Class is null ? AttributeFormat.Multiply : known.Format );
			}
			foreach ( var attribute in layer.GetBlock( "static_attrs" )?.Children ?? [] )
			{
				if ( attribute.IsBlock || !definitions.TryGetValue( attribute.Name, out var known ) || known.Class is null ) continue;
				if ( !float.TryParse( attribute.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number ) ) continue;
				attributes[attribute.Name] = new( attribute.Name, known.Class, number, known.Format );
			}
		}

		Apply( node, 0 );
		return new ItemDefinition
		{
			Index = index,
			Name = values.GetValueOrDefault( "name" ),
			ItemClass = values.GetValueOrDefault( "item_class" ),
			Slot = values.GetValueOrDefault( "item_slot" ),
			Classes = [.. classes],
			Model = values.GetValueOrDefault( "model_player" ),
			Attributes = [.. attributes.Values]
		};
	}
}
