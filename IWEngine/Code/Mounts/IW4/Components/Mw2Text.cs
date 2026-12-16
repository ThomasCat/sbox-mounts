using IWEngine.Formats;
using Sandbox.Rendering;
using System.Text;

namespace IWEngine.IW4;

/// <summary>
/// Writes on the screen as the game does: in its fonts, at its sizes, with its colour codes and the shadow it puts behind
/// words. It is Modern Warfare 2 that writes unless another game is given. Sizes are in pixels; the game lays its screen out 480 lines tall.
/// </summary>
static class Mw2Text
{
	/// <summary>The font of headings. The rest is in whichever of the plain fonts fits its size.</summary>
	internal const string Heading = "hudBigFont";

	/// <summary>How many lines of the game's screen tall its menus' text is at a scale of one, and its scripts'.</summary>
	internal const float MenuScale = 48;

	static readonly Color[] Codes =
	[
		Color.Black, new( 1, 0.36f, 0.36f ), new( 0, 1, 0 ), new( 1, 1, 0 ), new( 0, 0, 1 ), new( 0, 1, 1 ), new( 1, 0.36f, 1 ), Color.White,
	];

	/// <summary>The plain font the game picks for a size, the way its menus do.</summary>
	static FontData Pick( IWGameMount mount, string named, float tall )
	{
		float scale = tall / MenuScale;
		return mount.GameFont( named ?? (scale <= 0.25f ? "smallFont" : scale < 0.4f ? "normalFont" : scale < 0.55f ? "bigFont" : "extraBigFont") );
	}

	static float Width( FontData font, ReadOnlySpan<char> line, float scale )
	{
		float wide = 0;
		for ( int i = 0; i < line.Length; i++ )
		{
			if ( IsCode( line, i ) ) i++;
			else if ( font.Glyphs.TryGetValue( line[i], out var glyph ) ) wide += glyph.Advance * scale;
		}
		return wide;
	}

	static bool IsCode( ReadOnlySpan<char> line, int at ) => line[at] == '^' && at + 1 < line.Length && char.IsAsciiDigit( line[at + 1] );

	/// <summary>Writes lines of text down from a point.</summary>
	/// <param name="tall">How tall a line is, in pixels.</param>
	/// <param name="side">Which part of each line is at the point: 0 its start, 0.5 its middle, 1 its end.</param>
	/// <param name="mount">The game that writes.</param>
	internal static void Draw( HudPainter hud, string text, Vector2 at, float tall, Color color, float side = 0, string font = null, IWGameMount mount = null )
	{
		if ( string.IsNullOrEmpty( text ) ) return;
		mount ??= Mw2Mount.Current;
		var lines = text.Split( '\n' );
		if ( mount is null || Pick( mount, font, tall ) is not { } letters )
		{
			// without the game, or with a copy whose fonts cannot be read, it still says what it has to
			var flags = side < 0.25f ? TextFlag.LeftTop : side > 0.75f ? TextFlag.RightTop : TextFlag.CenterTop;
			foreach ( var line in lines )
			{
				hud.DrawText( Plain( line ), tall * 0.8f, color, at, flags );
				at.y += tall;
			}
			return;
		}

		float scale = tall / letters.PixelHeight, drop = MathF.Max( 1, tall / 18 );
		foreach ( var line in lines )
		{
			var start = new Vector2( at.x - Width( letters, line, scale ) * side, at.y + tall );
			Line( hud, mount, letters, line, start + drop, scale, Color.Black.WithAlpha( color.a * 0.8f ), false );
			Line( hud, mount, letters, line, start, scale, color, true );
			at.y += tall;
		}
	}

	/// <summary>One line, from where its writing line starts.</summary>
	static void Line( HudPainter hud, IWGameMount mount, FontData font, string line, Vector2 at, float scale, Color color, bool coloured )
	{
		var now = color;
		for ( int i = 0; i < line.Length; i++ )
		{
			if ( IsCode( line, i ) )
			{
				int code = line[++i] - '0';
				if ( coloured ) now = code >= 7 ? color : Codes[code].WithAlpha( color.a );
				continue;
			}
			if ( !font.Glyphs.TryGetValue( line[i], out var glyph ) ) continue;
			if ( line[i] != ' ' && mount.LetterImage( font, glyph ) is { } picture )
				hud.DrawTexture( picture, new Rect( at.x + (glyph.Left - 1) * scale, at.y + (glyph.Top - 1) * scale, (glyph.Width + 2) * scale, (glyph.Height + 2) * scale ), now );
			at.x += glyph.Advance * scale;
		}
	}

	static string Plain( string line )
	{
		var plain = new StringBuilder();
		for ( int i = 0; i < line.Length; i++ )
		{
			if ( IsCode( line, i ) ) i++;
			else plain.Append( line[i] );
		}
		return plain.ToString();
	}

	/// <summary>The game's hints, low in the middle of the view.</summary>
	internal static void Hint( Scene scene, string text )
	{
		if ( Application.IsDedicatedServer || !scene.Camera.IsValid() ) return;
		var screen = scene.Camera.ScreenRect.Size;
		float unit = screen.y / 480f;
		Draw( scene.Camera.Hud, text, new Vector2( screen.x / 2, screen.y - 125 * unit ), 0.375f * MenuScale * unit, Color.White, 0.5f );
	}

	/// <summary>The bar the game fills while something is being held, with what it says over it.</summary>
	internal static void Progress( Scene scene, string text, float done )
	{
		if ( Application.IsDedicatedServer || !scene.Camera.IsValid() ) return;
		var screen = scene.Camera.ScreenRect.Size;
		var hud = scene.Camera.Hud;
		const float wide = 120, tall = 9, below = 154;
		float unit = screen.y / 480f;
		var bar = new Rect( (screen.x - wide * unit) / 2, screen.y / 2 + (below - tall / 2) * unit, wide * unit, tall * unit );
		hud.DrawRect( bar, Color.Black.WithAlpha( 0.5f ) );
		hud.DrawRect( new Rect( bar.Left + unit, bar.Top + unit, (bar.Width - 2 * unit) * Math.Clamp( done, 0, 1 ), bar.Height - 2 * unit ), Color.White );
		Draw( hud, text, new Vector2( screen.x / 2, bar.Top - 18 * unit ), 15 * unit, Color.White, 0.5f, Heading );
	}

	/// <summary>One of the game's strings with the player's own keys in it, or what is given should the game not have it.</summary>
	/// <param name="with">What goes where the string has its &amp;&amp;1, &amp;&amp;2 and so on.</param>
	internal static string Say( string key, string otherwise, params string[] with ) => Say( Mw2Mount.Current, key, otherwise, with );

	internal static string Say( IWGameMount mount, string key, string otherwise, params string[] with )
	{
		var text = mount?.GameString( key ) ?? otherwise;
		for ( int i = 0; i < with.Length; i++ ) text = text.Replace( "&&" + (i + 1), with[i] );
		while ( text.IndexOf( "[{", StringComparison.Ordinal ) is >= 0 and var open && text.IndexOf( "}]", open, StringComparison.Ordinal ) is > 0 and var close )
			text = text[..open] + KeyFor( text[(open + 2)..close].Trim() ) + text[(close + 2)..];
		return text.TrimEnd( '\n' );
	}

	/// <summary>The key the player has for one of the game's commands, as this game does it.</summary>
	static string KeyFor( string command ) => Key( command.ToLowerInvariant() switch
	{
		"+attack" => "attack1",
		"weapnext" or "+speed_throw" or "+toggleads_throw" => "attack2",
		_ => "use",
	} );

	internal static string Key( string action ) => Input.GetButtonOrigin( action )?.ToUpperInvariant() ?? action.ToUpperInvariant();
}
