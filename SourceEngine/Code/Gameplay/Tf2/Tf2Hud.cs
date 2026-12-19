using System;
using System.Text.RegularExpressions;

namespace Source1.Tf2;

/// <summary>
/// Drawing helpers for HUD panels laid out like TF2's own .res files: TF2's colors, its English strings, its HUD icons and
/// its TF2 Build / TF2 Secondary fonts, all read from the tf2 mount. Positions are in TF2's units, where the screen is 480 tall.
/// </summary>
internal static class Tf2Hud
{
	// resource/clientscheme.res
	public static readonly Color TanLight = Rgb( 235, 226, 202 );
	public static readonly Color TanDark = Rgb( 117, 107, 94 );
	public static readonly Color TanDarker = Rgb( 46, 43, 42 );
	public static readonly Color Black = Rgb( 46, 43, 42 );
	public static readonly Color RedSolid = Rgb( 192, 28, 0 );
	public static readonly Color ProgressOffWhite = Rgb( 251, 235, 202 );
	public static readonly Color ProgressOffWhiteTransparent = Rgb( 251, 235, 202, 128 );

	// materials/hud/color_dark and the white outline of the eng_build_* materials
	static readonly Color PanelFill = new( 0.2f, 0.19f, 0.18f, 0.68f );
	static readonly Color PanelOutline = new( 0.78f, 0.73f, 0.63f );

	// TF2 multiplies a material's own color by the panel's iconColor.
	static Color Tint( Color a, Color b ) => new( a.r * b.r, a.g * b.g, a.b * b.b, a.a * b.a );

	static Color Rgb( int r, int g, int b, int a = 255 ) => new( r / 255f, g / 255f, b / 255f, a / 255f );

	/// <summary>A panel's position on screen, in TF2's 480-tall units.</summary>
	public readonly record struct Layout( Vector2 Origin, float Scale )
	{
		/// <summary>Placed like hudlayout.res's "c-225" and "c-55": offsets from the middle of the screen.</summary>
		public static Layout Centered( Vector2 screen, float x, float y )
		{
			var scale = screen.y / 480;
			return new( screen / 2 + new Vector2( x, y ) * scale, scale );
		}

		public Layout Offset( float x, float y ) => this with { Origin = Origin + new Vector2( x, y ) * Scale };
		public Rect Area( float x, float y, float w, float h ) => new( Origin.x + x * Scale, Origin.y + y * Scale, w * Scale, h * Scale );
		public float Units( float value ) => value * Scale;
	}

	// ---- Panels ----

	/// <summary>
	/// The dark menu background (hud_menu_bg). TF2 draws it with a distance-field mask whose edge is inset from the panel's
	/// rectangle, so the visible panel is smaller than the 450x170 the layout gives it.
	/// </summary>
	public static void MenuBackground( Painter painter, Layout layout, float x, float y, float w, float h )
	{
		var area = layout.Area( x + w * 0.041f, y + h * 0.091f, w * 0.918f, h * 0.832f );
		Box( painter, area, PanelFill, PanelOutline, layout.Units( 3 ), layout.Units( 1.2f ) );
	}

	/// <summary>The filled card behind an available building (hud_menu_item_bg, no outline).</summary>
	public static void ItemCard( Painter painter, Layout layout, Color color ) =>
		Box( painter, CardArea( layout ), color, Color.Transparent, layout.Units( 3 ), 0 );

	/// <summary>The outlined card of a building that can't be chosen, or one in the demolish menu (hud_menu_item_bg_outline).</summary>
	public static void ItemOutline( Painter painter, Layout layout, Color tint ) =>
		Box( painter, CardArea( layout ), Tint( PanelFill, tint ), Tint( PanelOutline, tint ), layout.Units( 3 ), layout.Units( 1.2f ) );

	// The item background is 98x105 at (4, 14). Its mask rounds the corners and leaves room under it for the key.
	static Rect CardArea( Layout layout ) => layout.Area( 6, 15, 88, 80 );

	static void Box( Painter painter, Rect area, Color fill, Color outline, float radius, float outlineWidth )
	{
		using var scope = painter.Scope();
		painter.Fill = fill;
		painter.Stroke = outlineWidth > 0 ? new Stroke( outline, outlineWidth ) : Stroke.None;
		painter.Rect( area, radius );
	}

	/// <summary>A solid line, like the menus' "Divider" ImagePanel.</summary>
	public static void Fill( Painter painter, Rect area, Color color )
	{
		using var scope = painter.Scope();
		painter.Stroke = Stroke.None;
		painter.Fill = color;
		painter.Rect( area );
	}

	// ---- Icons ----

	static readonly Dictionary<string, Texture> _icons = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>A texture from materials/hud, by file name (scripts/mod_textures.txt maps TF2's icon names to these).</summary>
	public static void Icon( Painter painter, string file, Rect area, Color color )
	{
		if ( !_icons.TryGetValue( file, out var texture ) || !texture.IsValid() )
			_icons[file] = texture = Texture.Load( file.StartsWith( "materials/", StringComparison.Ordinal ) ? $"mount://tf2/{file}.vtf.vtex" : $"mount://tf2/materials/hud/{file}.vtf.vtex" );
		if ( texture.IsValid() ) painter.Texture( texture, area, color );
	}

	// ---- Crosshair ----

	static readonly Color CrosshairColor = new( 200 / 255f, 200 / 255f, 200 / 255f, 200 / 255f );

	/// <summary>
	/// The weapon script's own crosshair: its TextureData "crosshair" region of sprites/crosshairs, drawn at
	/// cl_crosshair_scale 32 in TF2's default cl_crosshair_red/green/blue/alpha of 200, scaled with screen height from 1080p.
	/// </summary>
	public static void Crosshair( Weapon weapon, Painter painter, Vector2 center, float screenHeight )
	{
		if ( Tf2Teams.Rules.MenuOpen || weapon.Setup.Data?.CrosshairTexture is not { File: { } file, Width: > 0, Height: > 0 } sprite ) return;
		if ( !_crosshairs.TryGetValue( file, out var texture ) || !texture.IsValid() )
			_crosshairs[file] = texture = MountedEffects.SpriteTexture( file, "tf2" );
		if ( !texture.IsValid() ) return;

		var scale = screenHeight / 1080;
		var size = new Vector2( sprite.Width, sprite.Height ) * scale;
		var corner = center - size * 0.5f;
		using var scope = painter.Scope();
		painter.Clip( new Rect( corner, size ) );
		painter.Texture( texture, new Rect( corner - new Vector2( sprite.X, sprite.Y ) * scale, new Vector2( texture.Width, texture.Height ) * scale ), CrosshairColor );
	}

	static readonly Dictionary<string, Texture> _crosshairs = new( StringComparer.OrdinalIgnoreCase );

	// ---- Text ----

	/// <summary>
	/// A label in TF2's "Default" scheme font, Verdana bold. <paramref name="size"/> is the font's "tall" in TF2 units.
	/// Text containing a line break is drawn on several lines.
	/// </summary>
	public static void Label( Painter painter, string text, Rect area, float size, Color color, TextFlag alignment, int weight = 800 )
	{
		using var scope = painter.Scope();
		var lines = text.Contains( '\n' ) ? TextFlag.None : TextFlag.SingleLine;
		painter.TextStyle = new TextStyle { FontName = "Verdana", FontSize = size, FontWeight = weight, Color = color, Alignment = alignment | lines };
		painter.Text( text, area );
	}

	/// <summary>
	/// Capitals, digits and spaces in one of TF2's own fonts (tf2build or tf2secondary from the mount's resource folder).
	/// Each glyph is drawn <paramref name="capHeight"/> tall, so this is only for text with no lowercase letters or punctuation.
	/// Falls back to <see cref="Label"/> when the font can't be read.
	/// </summary>
	public static void Glyphs( Painter painter, string font, string text, Rect area, float capHeight, Color color, TextFlag alignment )
	{
		text = text.ToUpperInvariant();
		var glyphs = new (Texture Texture, float Width)[text.Length];
		var gap = capHeight * 0.1f;
		var total = 0f;
		for ( var i = 0; i < text.Length; i++ )
		{
			var texture = Glyph( font, text[i] );
			if ( texture is null && text[i] != ' ' )
			{
				Label( painter, text, area, capHeight * 1.45f, color, alignment );
				return;
			}
			var width = texture is null ? capHeight * 0.3f : capHeight * texture.Width / texture.Height;
			glyphs[i] = (texture, width);
			total += width + (i > 0 ? gap : 0);
		}

		var x = alignment.HasFlag( TextFlag.Right ) ? area.Right - total
			: alignment.HasFlag( TextFlag.CenterHorizontally ) ? area.Left + (area.Width - total) / 2
			: area.Left;
		var y = area.Top + (area.Height - capHeight) / 2;
		foreach ( var (texture, width) in glyphs )
		{
			if ( texture is not null ) painter.Texture( texture, new Rect( x, y, width, capHeight ), color );
			x += width + gap;
		}
	}

	const int GlyphPixels = 96;
	static readonly Dictionary<(string Font, char Character), Texture> _glyphs = new();
	static readonly Dictionary<string, byte[]> _fonts = new( StringComparer.OrdinalIgnoreCase );

	static Texture Glyph( string font, char character )
	{
		if ( character == ' ' ) return null;
		if ( _glyphs.TryGetValue( (font, character), out var texture ) ) return texture;
		if ( FontBytes( font ) is { } bytes )
		{
			try
			{
				using var bitmap = Bitmap.CreateFromGlyph( bytes, character, GlyphPixels );
				texture = bitmap?.ToTexture( true );
			}
			catch ( Exception e ) when ( e is InvalidDataException or ArgumentException )
			{
				texture = null;
			}
		}
		return _glyphs[(font, character)] = texture;
	}

	static byte[] FontBytes( string font )
	{
		if ( _fonts.TryGetValue( font, out var bytes ) ) return bytes;
		if ( Sandbox.Mounting.Directory.Get( "tf2" ) is SourceGameMount mount && mount.TryOpenContentFile( $"resource/{font}.ttf", out var stream ) )
		{
			using ( stream )
			{
				var file = new byte[checked((int)stream.Length)];
				stream.ReadExactly( file );
				bytes = SourceHudGlyph.FontBytes( file );
			}
		}
		return _fonts[font] = bytes;
	}

	// ---- Strings ----

	static Dictionary<string, string> _english;

	/// <summary>A "#Token" from resource/tf_english.txt, or <paramref name="fallback"/> when the mount doesn't have it.</summary>
	public static string Localize( string token, string fallback )
	{
		if ( _english is null && Sandbox.Mounting.Directory.Get( "tf2" ) is SourceGameMount mount
			&& mount.TryOpenContentFile( "resource/tf_english.txt", out var stream ) )
		{
			var english = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			using ( var reader = new StreamReader( stream, System.Text.Encoding.Unicode, true ) )
			{
				foreach ( Match m in Regex.Matches( reader.ReadToEnd(), "^\\s*\"([^\"]+)\"\\s+\"([^\"]*)\"", RegexOptions.Multiline ) )
					english.TryAdd( m.Groups[1].Value, m.Groups[2].Value.Replace( "\\n", "\n" ) );
			}
			_english = english;
		}
		return token is not null && _english is not null && _english.TryGetValue( token.TrimStart( '#' ), out var text ) ? text : fallback;
	}

	// ---- Class panels ----

	static readonly Color RedPanel = new( 0.62f, 0.19f, 0.18f, 0.92f );
	static readonly Color BluePanel = new( 0.3f, 0.38f, 0.5f, 0.92f );
	static readonly Color Cream = new( 0.96f, 0.91f, 0.8f );

	/// <summary>
	/// A slanted counter panel at the bottom right, in the style of TF2's metal and stickybomb counters. <paramref name="row"/>
	/// stacks panels upward. <paramref name="fill"/>, from 0 to 1, draws a meter bar across the bottom.
	/// </summary>
	public static void CounterPanel( Painter painter, Vector2 screen, bool blue, string icon, string text, int row = 0, float? fill = null )
	{
		const float Width = 190, Height = 84, Margin = 40, Slant = 14;
		var scale = screen.y / 1080;
		var left = screen.x - (Width + Margin) * scale;
		var top = screen.y - (Height + Margin) * scale - row * (Height + 12) * scale;
		Vector2 At( float x, float y ) => new( left + x * scale, top + y * scale );

		using var scope = painter.Scope();
		Span<Vector2> shape = [At( Slant, 0 ), At( Width - Slant, 0 ), At( Width, Height ), At( 0, Height )];
		painter.Fill = blue ? BluePanel : RedPanel;
		painter.Stroke = new Stroke( Cream, 3 * scale );
		painter.Polygon( shape );
		painter.Stroke = Stroke.None;
		if ( icon is not null ) Icon( painter, icon, new Rect( At( 22, 21 ), new Vector2( 42 * scale ) ), Color.White );
		painter.TextStyle = new TextStyle { FontSize = (text.Length > 4 ? 28 : 40) * scale, FontWeight = 700, Color = Cream, Alignment = TextFlag.Center | TextFlag.SingleLine };
		painter.Text( text, new Rect( At( 62, fill.HasValue ? -8 : 0 ), new Vector2( 112 * scale, Height * scale ) ) );
		if ( fill is { } amount )
		{
			var bar = new Rect( At( 66, Height - 22 ), new Vector2( 104 * scale, 9 * scale ) );
			painter.Fill = Black.WithAlpha( 0.7f );
			painter.Rect( bar );
			painter.Fill = Cream;
			painter.Rect( bar with { Width = bar.Width * Math.Clamp( amount, 0, 1 ) } );
		}
	}

	/// <summary>The Demoman's stickybomb count, and the charge meter under the crosshair while a shot charges.</summary>
	public static void StickyPanel( Painter painter, Vector2 screen, PlayerController player, int count, float charge )
	{
		var blue = Tf2Teams.HasTeam( player ) && Tf2Teams.IsBlue( player );
		CounterPanel( painter, screen, blue, blue ? "ico_stickybomb_blue" : "ico_stickybomb_red", $"{count}" );
		if ( charge <= 0 ) return;
		var scale = screen.y / 1080;
		var bar = new Rect( screen.x / 2 - 50 * scale, screen.y / 2 + 40 * scale, 100 * scale, 8 * scale );
		using var scope = painter.Scope();
		painter.Stroke = Stroke.None;
		painter.Fill = Black.WithAlpha( 0.6f );
		painter.Rect( bar );
		painter.Fill = Cream;
		painter.Rect( bar with { Width = bar.Width * Math.Clamp( charge, 0, 1 ) } );
	}
}
