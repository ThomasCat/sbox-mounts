using IWEngine.Formats;
using System.Text;

namespace IWEngine.IW3;

sealed partial class IW3Zone
{
	/// <summary>ComWorld's primary lights (0x44 each) at +0xC, with their count at +8.</summary>
	public override List<LightData> ReadLights()
	{
		var result = new List<LightData>();
		foreach ( var (type, world) in Loaded )
		{
			if ( type != XAssetType.ComWorld ) continue;
			int count = I32( world + 8 );
			uint lights = U32( world + 0xC );
			if ( count <= 0 || !IsValid( lights, 0x44 * count ) ) break;
			for ( uint i = 0; i < count; i++ )
			{
				uint l = lights + i * 0x44;
				int kind = U8( l );
				if ( kind is < 1 or > 3 ) continue;
				var light = new LightData
				{
					Kind = (LightKind)kind,
					Index = (int)i,
					Exponent = U8( l + 2 ),
					Definition = IsValid( U32( l + 0x40 ) ) ? String( U32( l + 0x40 ) ) : "",
					Shadows = U8( l + 1 ) != 0,
					Radius = F32( l + 0x28 ),
					CosOuter = F32( l + 0x2C ),
					CosInner = F32( l + 0x30 ),
				};
				for ( uint k = 0; k < 3; k++ )
				{
					light.Color[k] = F32( l + 4 + k * 4 );
					light.Direction[k] = F32( l + 0x10 + k * 4 );
					light.Origin[k] = F32( l + 0x1C + k * 4 );
				}
				result.Add( light );
			}
			break;
		}
		return result;
	}

	/// <summary>A world's reflection probes (16 bytes: where it is, then its cube image) at +232, counted at +228.</summary>
	public override List<ProbeData> ReadProbes( uint world )
	{
		var result = new List<ProbeData>();
		int count = I32( world + 228 );
		uint probes = U32( world + 232 );
		if ( count <= 0 || !IsValid( probes, 16 * count ) ) return result;
		for ( uint i = 0; i < count; i++ )
		{
			var probe = new ProbeData { Image = U32( probes + i * 16 + 12 ) };
			for ( uint k = 0; k < 3; k++ ) probe.Origin[k] = F32( probes + i * 16 + k * 4 );
			result.Add( probe );
		}
		return result;
	}

	/// <summary>RawFile (0xC): its name, length and text.</summary>
	public override string RawFileText( uint file )
	{
		int length = I32( file + 4 );
		uint buffer = U32( file + 8 );
		return length > 0 && IsValid( buffer, length ) ? Encoding.ASCII.GetString( Span( buffer, length ) ) : null;
	}

	public override string LocalizedText( uint entry ) => String( U32( entry ) );

	/// <summary>GfxLightDef (0x10): its name, then its image.</summary>
	public override string LightDefImage( uint definition ) => NameOf( XAssetType.Image, U32( definition + 4 ) );

	public override string SkyImage( uint world ) => NameOf( XAssetType.Image, U32( world + 0x28 ) );

	/// <summary>
	/// The vision file a level is seen through is the one of its name, but for two. The gunship's level has the thermal
	/// picture of the gunship's camera, which is no way to see it on foot, so it has the game's plain one. The sniper's
	/// escape has a strong glow that the game's scripts take away once the player leaves the hotel room it starts in, so
	/// it has the one they change to for the rest of the level.
	/// </summary>
	public override (string Vision, FogData Fog) ReadLook( Func<string, bool> hasVision ) => (Name.ToLowerInvariant() switch
	{
		"ac130" => "default",
		"sniperescape" => "sniperescape_outside",
		_ => Name,
	}, ReadFog());
}
