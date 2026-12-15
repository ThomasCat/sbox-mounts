using Vec2 = System.Numerics.Vector2;

namespace IW4.Formats;

/// <summary>A pane of glass that can be broken: a flat outline about its own origin, with the glass through its z axis.</summary>
public sealed class GlassPane
{
	/// <summary>The materials of the pane whole and once it has cracked.</summary>
	public string Material, Cracked;
	/// <summary>Half of how thick the glass is.</summary>
	public float HalfThickness;
	/// <summary>A quaternion, x y z w.</summary>
	public float[] Rotation = new float[4];
	public float[] Origin = new float[3];
	/// <summary>The corners in order, in the pane's plane, and the material's coordinates at each.</summary>
	public Vec2[] Corners, TexCoords;
}

public static partial class ZoneReader
{
	/// <summary>
	/// The panes of a level, from its FxWorld. Its glass system at +8 holds the kinds of glass (0x30 each, counted at +8,
	/// listed at +0x30), the panes (0x34 each, counted at +0x14, listed at +0x88), and the corners of them all, one pane
	/// after another, at +0x90: two 16 bit numbers each, in 32nds of a unit. A pane's collision brush names it by its place
	/// in this list, counted from one.
	/// </summary>
	public static List<GlassPane> ReadGlass( Zone zone, uint fxWorld )
	{
		const float unit = 1 / 32f;
		var panes = new List<GlassPane>();
		uint glass = fxWorld + 8;
		int kindCount = zone.I32( glass + 8 ), paneCount = zone.I32( glass + 0x14 ), cornerCount = zone.I32( glass + 0x2C );
		uint kinds = zone.U32( glass + 0x30 ), list = zone.U32( glass + 0x88 ), corners = zone.U32( glass + 0x90 );
		if ( paneCount <= 0 || kindCount <= 0 || !zone.IsValid( kinds, 0x30 * kindCount ) || !zone.IsValid( list, 0x34 * paneCount ) || !zone.IsValid( corners, 4 * cornerCount ) ) return panes;

		int next = 0;
		for ( uint i = 0; i < paneCount; i++ )
		{
			// rotation, then the origin at +0x10, the material's coordinates there at +0x20, the kind at +0x30, and how many
			// corners it has, with how many points more for an outline that is not convex
			uint at = list + i * 0x34;
			int kindIndex = zone.U8( at + 0x30 ), count = zone.U8( at + 0x31 ), extra = zone.U8( at + 0x32 );
			if ( next + count > cornerCount || kindIndex >= kindCount ) break;

			// half the thickness, the material's two coordinates along x and y at +4, and its two materials at +0x18
			uint kind = kinds + (uint)kindIndex * 0x30;
			var pane = new GlassPane
			{
				HalfThickness = zone.F32( kind ),
				Material = NameOf( zone, XAssetType.Material, zone.U32( kind + 0x18 ) ),
				Cracked = NameOf( zone, XAssetType.Material, zone.U32( kind + 0x20 ) ),
				Corners = new Vec2[count],
				TexCoords = new Vec2[count],
			};
			for ( uint k = 0; k < 4; k++ ) pane.Rotation[k] = zone.F32( at + k * 4 );
			for ( uint k = 0; k < 3; k++ ) pane.Origin[k] = zone.F32( at + 0x10 + k * 4 );
			for ( int k = 0; k < count; k++ )
			{
				uint corner = corners + (uint)(next + k) * 4;
				float x = zone.I16( corner ), y = zone.I16( corner + 2 );
				pane.Corners[k] = new Vec2( x, y ) * unit;
				pane.TexCoords[k] = new Vec2(
					zone.F32( at + 0x20 ) + zone.F32( kind + 4 ) * x + zone.F32( kind + 8 ) * y,
					zone.F32( at + 0x24 ) + zone.F32( kind + 0xC ) * x + zone.F32( kind + 0x10 ) * y );
			}
			next += count + extra;
			panes.Add( pane );
		}
		return panes;
	}
}
