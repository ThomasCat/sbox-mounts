using IWEngine.Formats;

namespace IWEngine.IW4;

sealed partial class IW4Zone
{
	/// <summary>Reads a font: 0x28 bytes, with letters of 0x18 each.</summary>
	public override FontData ReadFont( uint font )
	{
		int count = I32( font + 0xC );
		uint letters = U32( font + 0x20 ), material = U32( font + 0x10 );
		if ( count <= 0 || !IsValid( letters, 0x18 * count ) ) return null;
		var data = new FontData { Name = NameOf( XAssetType.Font, font ), PixelHeight = Math.Max( 1, I32( font + 8 ) ) };
		if ( IsValid( material ) ) data.Image = ReadMaterial( material ).ColorMap;
		for ( uint i = 0; i < count; i++ )
		{
			uint at = letters + i * 0x18;
			var glyph = new FontGlyph
			{
				Letter = (char)U16( at ),
				Left = (sbyte)U8( at + 2 ),
				Top = (sbyte)U8( at + 3 ),
				Advance = U8( at + 4 ),
				Width = U8( at + 5 ),
				Height = U8( at + 6 ),
				U0 = F32( at + 8 ),
				V0 = F32( at + 12 ),
				U1 = F32( at + 16 ),
				V1 = F32( at + 20 ),
			};
			data.Glyphs.TryAdd( glyph.Letter, glyph );
		}
		return data;
	}
}
