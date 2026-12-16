using IWEngine.Formats;
using System.Collections.Concurrent;

namespace IWEngine;

/// <summary>The game's fonts and the words it puts on the screen with them.</summary>
public abstract partial class IWGameMount
{
	/// <summary>What the strings that are kept begin with.</summary>
	static readonly string[] KeptStrings = ["MP_", "SENTRY_", "PLATFORM_", "AC130_", "SPLASHES_DESTROYED_INSERTION"];

	readonly ConcurrentDictionary<string, FontData> _fonts = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, string> _strings = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(string Font, char Letter), Texture> _letters = [];
	readonly Dictionary<string, (byte[] Alpha, int Width, int Height)> _letterSheets = new( StringComparer.OrdinalIgnoreCase );

	internal FontData GameFont( string name ) => _fonts.GetValueOrDefault( "fonts/" + name );

	/// <summary>One of the game's strings in the language it is installed in, or null.</summary>
	internal string GameString( string key ) => key is not null && _strings.TryGetValue( key, out var text ) && !string.IsNullOrWhiteSpace( text ) ? text : null;

	/// <summary>Keeps a font or a string that is wanted for the screen. Called for several zones at once.</summary>
	void NoteWords( Zone zone, XAssetType type, uint address, string name )
	{
		if ( type == XAssetType.Font && zone.ReadFont( address ) is { Image: not null } font ) _fonts.TryAdd( name, font );
		if ( type == XAssetType.Localize && KeptStrings.Any( k => name.StartsWith( k, StringComparison.Ordinal ) ) && zone.IsValid( zone.U32( address ) ) )
			_strings.TryAdd( name, zone.String( zone.U32( address ) ) );
	}

	/// <summary>
	/// A letter by itself, white, with a clear edge a pixel wide about it. The screen's painter only draws whole pictures,
	/// so the letters are cut out of the sheet they come on as they are first needed.
	/// </summary>
	internal Texture LetterImage( FontData font, FontGlyph glyph )
	{
		if ( _letters.TryGetValue( (font.Name, glyph.Letter), out var made ) ) return made;
		return _letters[(font.Name, glyph.Letter)] = Cut();

		Texture Cut()
		{
			if ( font.Image is null || glyph.Width <= 0 || glyph.Height <= 0 ) return null;
			if ( !_letterSheets.TryGetValue( font.Image, out var sheet ) )
			{
				var file = $"images/{font.Image}.iwi";
				if ( FileExists( file ) && ReadImageFile( file ) is { } image )
				{
					var rgba = image.ToRgba();
					var alpha = new byte[image.Width * image.Height];
					for ( int i = 0; i < alpha.Length; i++ ) alpha[i] = rgba[i * 4 + 3];
					sheet = (alpha, image.Width, image.Height);
				}
				_letterSheets[font.Image] = sheet;
			}
			if ( sheet.Alpha is null ) return null;

			int left = (int)MathF.Round( glyph.U0 * sheet.Width ), top = (int)MathF.Round( glyph.V0 * sheet.Height );
			int wide = glyph.Width + 2, tall = glyph.Height + 2;
			var data = new byte[wide * tall * 4];
			for ( int y = 0; y < tall; y++ )
				for ( int x = 0; x < wide; x++ )
				{
					int o = (y * wide + x) * 4, fromX = left + x - 1, fromY = top + y - 1;
					data[o] = data[o + 1] = data[o + 2] = 255;
					bool inside = x > 0 && y > 0 && x < wide - 1 && y < tall - 1 && fromX >= 0 && fromY >= 0 && fromX < sheet.Width && fromY < sheet.Height;
					data[o + 3] = inside ? sheet.Alpha[fromY * sheet.Width + fromX] : (byte)0;
				}
			return Texture.Create( wide, tall ).WithData( data ).Finish();
		}
	}

	void ForgetWords()
	{
		_fonts.Clear();
		_strings.Clear();
		_letters.Clear();
		_letterSheets.Clear();
	}
}
