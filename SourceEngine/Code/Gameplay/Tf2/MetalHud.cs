using System;

namespace Source1.Tf2;

/// <summary>
/// The Engineer's metal counter, bottom right. The wrench and the Construction PDA call this from their own DrawHud,
/// which only runs for the local player while that weapon is out, so it shows with those two and nothing else.
/// </summary>
internal static class MetalHud
{
	static readonly Color RedBackground = new( 0.62f, 0.19f, 0.18f, 0.92f );
	// clientscheme.res HUDBlueTeamSolid (104 124 155), darkened like the RED panel is from HUDRedTeamSolid.
	static readonly Color BlueBackground = new( 0.3f, 0.38f, 0.5f, 0.92f );
	static readonly Color Cream = new( 0.96f, 0.91f, 0.8f );
	static Texture _icon;

	public static void Draw( Painter painter, CameraComponent camera, PlayerController player )
	{
		if ( !camera.IsValid() || !player.IsValid() ) return;

		const float Width = 190, Height = 84, Margin = 40, Slant = 14;
		var screen = camera.ScreenRect.Size;
		var scale = screen.y / 1080;
		var left = screen.x - (Width + Margin) * scale;
		var top = screen.y - (Height + Margin) * scale;
		Vector2 At( float x, float y ) => new( left + x * scale, top + y * scale );

		using var scope = painter.Scope();
		Span<Vector2> shape = [At( Slant, 0 ), At( Width - Slant, 0 ), At( Width, Height ), At( 0, Height )];
		painter.Fill = Tf2Teams.IsBlue( player ) ? BlueBackground : RedBackground;
		painter.Stroke = new Stroke( Cream, 3 * scale );
		painter.Polygon( shape );
		painter.Stroke = Stroke.None;

		if ( !_icon.IsValid() ) _icon = Texture.Load( "mount://tf2/materials/hud/ico_metal_mask.vtf.vtex" );
		if ( _icon.IsValid() ) painter.Texture( _icon, new Rect( At( 26, 25 ), new Vector2( 34 * scale ) ), Cream );

		painter.TextStyle = new TextStyle { FontSize = 46 * scale, FontWeight = 700, Color = Cream, Alignment = TextFlag.Center | TextFlag.SingleLine };
		painter.Text( $"{EngineerMetal.Get( player.GameObject )}", new Rect( At( 62, 0 ), new Vector2( 112 * scale, Height * scale ) ) );
	}
}
