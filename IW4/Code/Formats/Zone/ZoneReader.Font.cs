namespace IW4.Formats;

/// <summary>One letter of a font: where it is on the sheet, and where it goes from where the line has got to.</summary>
public sealed class FontGlyph
{
	public char Letter;
	/// <summary>From the writing line to the top left of its picture, and how far on the next letter is, in the font's own pixels.</summary>
	public int Left, Top, Advance;
	public int Width, Height;
	/// <summary>Its corners on the sheet, from none to one.</summary>
	public float U0, V0, U1, V1;
}

/// <summary>One of the game's fonts.</summary>
public sealed class FontData
{
	public string Name, Image;
	public int PixelHeight;
	public readonly Dictionary<char, FontGlyph> Glyphs = [];
}

public static partial class ZoneReader
{
	/// <summary>Reads a font: 0x28 bytes, with letters of 0x18 each.</summary>
	public static FontData ReadFont( Zone zone, uint font )
	{
		int count = zone.I32( font + 0xC );
		uint letters = zone.U32( font + 0x20 ), material = zone.U32( font + 0x10 );
		if ( count <= 0 || !zone.IsValid( letters, 0x18 * count ) ) return null;
		var data = new FontData { Name = NameOf( zone, XAssetType.Font, font ), PixelHeight = Math.Max( 1, zone.I32( font + 8 ) ) };
		if ( zone.IsValid( material ) ) data.Image = ReadMaterial( zone, material ).ColorMap;
		for ( uint i = 0; i < count; i++ )
		{
			uint at = letters + i * 0x18;
			var glyph = new FontGlyph
			{
				Letter = (char)zone.U16( at ),
				Left = (sbyte)zone.U8( at + 2 ),
				Top = (sbyte)zone.U8( at + 3 ),
				Advance = zone.U8( at + 4 ),
				Width = zone.U8( at + 5 ),
				Height = zone.U8( at + 6 ),
				U0 = zone.F32( at + 8 ),
				V0 = zone.F32( at + 12 ),
				U1 = zone.F32( at + 16 ),
				V1 = zone.F32( at + 20 ),
			};
			data.Glyphs.TryAdd( glyph.Letter, glyph );
		}
		return data;
	}
}
