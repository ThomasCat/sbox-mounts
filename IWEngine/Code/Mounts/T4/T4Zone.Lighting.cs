using IWEngine.Formats;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace IWEngine.T4;

sealed partial class T4Zone
{
	/// <summary>ComWorld's primary lights (0x48 each) at +0xC, with their count at +8.</summary>
	public override List<LightData> ReadLights()
	{
		var result = new List<LightData>();
		foreach ( var (type, world) in Loaded )
		{
			if ( type != XAssetType.ComWorld ) continue;
			int count = I32( world + 8 );
			uint lights = U32( world + 0xC );
			if ( count <= 0 || !IsValid( lights, 0x48 * count ) ) break;
			for ( uint i = 0; i < count; i++ )
			{
				uint l = lights + i * 0x48;
				int kind = U8( l );
				if ( kind is < 1 or > 3 ) continue;
				var light = new LightData
				{
					Kind = (LightKind)kind,
					Index = (int)i,
					Exponent = U8( l + 2 ),
					Definition = IsValid( U32( l + 0x44 ) ) ? String( U32( l + 0x44 ) ) : "",
					Shadows = U8( l + 1 ) != 0,
					Radius = F32( l + 0x2C ),
					CosOuter = F32( l + 0x30 ),
					CosInner = F32( l + 0x34 ),
				};
				for ( uint k = 0; k < 3; k++ )
				{
					light.Color[k] = F32( l + 8 + k * 4 );
					light.Direction[k] = F32( l + 0x14 + k * 4 );
					light.Origin[k] = F32( l + 0x20 + k * 4 );
				}
				result.Add( light );
			}
			break;
		}
		return result;
	}

	/// <summary>A world's reflection probes (16 bytes: where it is, then its cube image) at +0xF8, counted at +0xF4.</summary>
	public override List<ProbeData> ReadProbes( uint world )
	{
		var result = new List<ProbeData>();
		int count = I32( world + 0xF4 );
		uint probes = U32( world + 0xF8 );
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

	/// <summary>What a script gives a screen shared by two players, which is none of ours.</summary>
	static readonly Regex Split = new( @"if\s*\(\s*IsSplitScreen\s*\(\s*\)\s*\)\s*\{[^{}]*\}", RegexOptions.IgnoreCase );
	static readonly Regex LowFog = new( @"(?<![\w.\]])(?<name>[a-z]\w*)\s*=\s*(?<value>-?[\d.]+)\s*;|setVolFog\s*\((?<fog>[^;]*)\)\s*;", RegexOptions.IgnoreCase );
	static readonly Regex Vision = new( @"(?:set_all_players_visionset|VisionSetNaked|set_vision_set)\s*\(\s*""(?<set>\w+)""", RegexOptions.IgnoreCase );

	/// <summary>
	/// The fog a script sets first: where it starts, how far past that half is hidden, how far up it is half as thick, the
	/// height that is measured from, and its colour. The scripts give it through variables of their own more often than not.
	/// </summary>
	static FogData LowFogIn( string script )
	{
		var known = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );
		float? Value( string text ) => float.TryParse( text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) || known.TryGetValue( text.Trim(), out value ) ? value : null;
		foreach ( Match match in LowFog.Matches( Split.Replace( script, " " ) ) )
		{
			if ( match.Groups["name"].Success )
			{
				if ( Value( match.Groups["value"].Value ) is { } set ) known[match.Groups["name"].Value] = set;
				continue;
			}
			var v = match.Groups["fog"].Value.Split( ',' ).Select( Value ).ToArray();
			if ( v.Length < 7 || v.Take( 7 ).Any( x => x is null ) || v[1] <= 0 ) continue;
			// half as thick in less than a unit is the game's way to say it is the same all the way up
			return new FogData { Start = v[0].Value, Halfway = v[1].Value, HalfHeight = v[2] >= 1 ? v[2].Value : 0, Base = v[3].Value, Color = [v[4].Value, v[5].Value, v[6].Value] };
		}
		return null;
	}

	/// <summary>
	/// The vision file a level is seen through and its fog, which its art script (a raw file under maps/createart) sets as
	/// the level starts. Failing that its own script does, and failing both the vision is the one of the level's own name.
	/// </summary>
	public override (string Vision, FogData Fog) ReadLook( Func<string, bool> hasVision )
	{
		(string Vision, FogData Fog) art = default, level = default;
		foreach ( var (type, file) in Loaded )
		{
			if ( type != XAssetType.RawFile ) continue;
			var name = (AssetName( type, file ) ?? "").Replace( '\\', '/' );
			bool isArt = name.Contains( "createart", StringComparison.OrdinalIgnoreCase );
			bool isLevel = name.Equals( $"maps/{Name}.gsc", StringComparison.OrdinalIgnoreCase ) || name.Equals( $"maps/mp/{Name}.gsc", StringComparison.OrdinalIgnoreCase );
			if ( !isArt && !isLevel || RawFileText( file ) is not { } text ) continue;

			var script = Scripts.Comments.Replace( text, " " );
			ref var look = ref isArt ? ref art : ref level;
			look.Fog ??= LowFogIn( script );
			look.Vision ??= Vision.Matches( script ).Select( m => m.Groups["set"].Value ).FirstOrDefault( hasVision );
		}
		return (art.Vision ?? level.Vision ?? Name, art.Fog ?? level.Fog ?? ReadFog());
	}
}
