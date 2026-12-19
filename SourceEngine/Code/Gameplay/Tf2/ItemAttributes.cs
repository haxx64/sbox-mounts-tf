using System;

namespace Source1.Tf2;

/// <summary>
/// Looks up item attributes by attribute class, as TF2's items do: a value starts at its base and each attribute of
/// that class on the relevant items changes it (see <see cref="AttributeFormat"/>). Items are identified by their
/// schema entry, which every peer resolves locally, so clients compute the same values as the host.
/// </summary>
internal static class ItemAttributes
{
	/// <summary>The schema entry of a TF2 weapon, or null for anything else.</summary>
	public static ItemDefinition Of( Component item ) => item switch
	{
		Wearable wearable => wearable.Definition,
		SpyWatch watch => watch.Definition,
		Weapon { Setup.Data: WeaponData data } => data.Definition,
		_ => null
	};

	/// <summary><paramref name="value"/> changed by the attributes on <paramref name="item"/> itself, such as its mult_dmg.</summary>
	public static float Hook( Component item, string attributeClass, float value ) => Of( item )?.Hook( attributeClass, value ) ?? value;

	/// <summary>Whether <paramref name="item"/> has any attribute of this class.</summary>
	public static bool Has( Component item, string attributeClass ) => Of( item )?.Has( attributeClass ) == true;

	sealed class Cache
	{
		public int Signature;
		public readonly Dictionary<string, float> Values = new();
	}

	static readonly Dictionary<GameObject, Cache> _caches = new();

	/// <summary>
	/// <paramref name="value"/> changed by every item <paramref name="owner"/> carries, such as boots that reduce blast
	/// damage. With <paramref name="activeOnly"/>, or for classes ending in _active, only the active weapon counts, for
	/// effects that apply while it's out (the Winger's jump height).
	/// The result is cached until the inventory or the active weapon changes.
	/// </summary>
	public static float HookCarried( GameObject owner, string attributeClass, float value, bool activeOnly = false )
	{
		if ( !owner.IsValid() || owner.GetComponent<BaseInventoryComponent>() is not { } inventory ) return value;

		var signature = inventory.ActiveItem?.GetHashCode() ?? 0;
		foreach ( var item in inventory.Items ) signature = HashCode.Combine( signature, item );
		if ( !_caches.TryGetValue( owner, out var cache ) )
		{
			// Drop owners that were destroyed before adding another.
			if ( _caches.Count > 64 )
				foreach ( var gone in _caches.Keys.Where( x => !x.IsValid() ).ToList() ) _caches.Remove( gone );
			_caches[owner] = cache = new Cache();
		}
		if ( cache.Signature != signature )
		{
			cache.Signature = signature;
			cache.Values.Clear();
		}
		// Cached as the factor, offset or flags from a base of 1 or 0, so callers can pass any base value.
		// A Set class starts at NaN, which stays NaN until an item sets it.
		var format = FormatOf( attributeClass );
		activeOnly |= attributeClass.EndsWith( "_active", StringComparison.Ordinal );
		var key = activeOnly ? attributeClass + "@active" : attributeClass;
		if ( !cache.Values.TryGetValue( key, out var combined ) )
		{
			combined = format switch { AttributeFormat.Multiply => 1, AttributeFormat.Set => float.NaN, _ => 0 };
			foreach ( var item in inventory.Items )
			{
				// Items with provide_on_active, such as the Equalizer, only count while they're out.
				var definition = Of( item );
				if ( definition is null || (activeOnly || definition.Has( "provide_on_active" )) && item != inventory.ActiveItem ) continue;
				combined = definition.Hook( attributeClass, combined );
			}
			cache.Values[key] = combined;
		}
		return format switch
		{
			AttributeFormat.Add => value + combined,
			AttributeFormat.Or => (int)value | (int)combined,
			AttributeFormat.Set => float.IsNaN( combined ) ? value : combined,
			_ => value * combined
		};
	}

	/// <summary>How a class combines, judged from the first schema attribute using it.</summary>
	static AttributeFormat FormatOf( string attributeClass )
	{
		lock ( _formats )
		{
			if ( _formats.TryGetValue( attributeClass, out var known ) ) return known;
			var format = ItemSchema.All.SelectMany( x => x.Attributes ).FirstOrDefault( x => x.Class == attributeClass ).Format;
			return _formats[attributeClass] = format;
		}
	}

	static readonly Dictionary<string, AttributeFormat> _formats = new();
}
