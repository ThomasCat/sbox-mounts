using IWEngine.Formats;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace IWEngine.IW4;

sealed partial class IW4Zone
{
	/// <summary>ComWorld's primary lights (0x48 each) at +0x10, with their count at +0xC.</summary>
	public override List<LightData> ReadLights()
	{
		var result = new List<LightData>();
		foreach ( var (type, world) in Loaded )
		{
			if ( type != XAssetType.ComWorld ) continue;
			int count = I32( world + 0xC );
			uint lights = U32( world + 0x10 );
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

	/// <summary>A world's reflection probes: their cube images at +0x80 and where each is at +0x88, counted at +0x78.</summary>
	public override List<ProbeData> ReadProbes( uint world )
	{
		var result = new List<ProbeData>();
		int count = Math.Clamp( I32( world + 0x78 ), 0, 256 );
		uint images = U32( world + 0x80 ), origins = U32( world + 0x88 );
		if ( count <= 0 || !IsValid( images, 8 * count ) || !IsValid( origins, 12 * count ) ) return result;
		for ( uint i = 0; i < count; i++ )
		{
			var probe = new ProbeData { Image = U32( images + i * 8 ) };
			for ( uint k = 0; k < 3; k++ ) probe.Origin[k] = F32( origins + i * 12 + k * 4 );
			result.Add( probe );
		}
		return result;
	}

	/// <summary>
	/// The text of a raw file: its length packed at +8, or 0 when it is stored as it is, its length at +0xC and the text at
	/// +0x10. Null if it has none.
	/// </summary>
	public override string RawFileText( uint file )
	{
		int packed = I32( file + 8 ), length = I32( file + 0xC );
		uint buffer = U32( file + 0x10 );
		if ( length <= 0 || packed < 0 || !IsValid( buffer, packed > 0 ? packed : length ) ) return null;
		if ( packed == 0 ) return Encoding.Latin1.GetString( Span( buffer, length ) );

		var text = new byte[length];
		// zlib: two bytes of header, then the deflated text
		if ( packed <= 2 ) return null;
		using var stream = new DeflateStream( new MemoryStream( Span( buffer, packed ).ToArray(), 2, packed - 2 ), CompressionMode.Decompress );
		int read = stream.ReadAtLeast( text, length, false );
		return Encoding.Latin1.GetString( text, 0, read );
	}

	/// <summary>
	/// The look a level starts with: the name of its vision file and its fog. Its art scripts (raw files under
	/// maps/createart) set both as the level starts, either apart (a vision set and setExpFog) or as one: each vision set is
	/// given a fog of its own, and the level then changes to one of them over no time. Failing those the vision is the one
	/// of the level's own name, or the first its own script changes to at once.
	/// </summary>
	public override (string Vision, FogData Fog) ReadLook( Func<string, bool> hasVision )
	{
		FogData art = null, level = null;
		string named = null, started = null;
		var fogs = new Dictionary<string, FogData>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (type, file) in Loaded )
		{
			if ( type != XAssetType.RawFile ) continue;
			var name = (AssetName( type, file ) ?? "").Replace( '\\', '/' );
			bool isArt = name.Contains( "createart", StringComparison.OrdinalIgnoreCase );
			bool isLevel = name.Equals( $"maps/{Name}.gsc", StringComparison.OrdinalIgnoreCase ) || name.Equals( $"maps/mp/{Name}.gsc", StringComparison.OrdinalIgnoreCase );
			if ( !isArt && !isLevel ) continue;
			if ( RawFileText( file ) is not { } text ) continue;

			var script = Scripts.Comments.Replace( text, " " );
			foreach ( var (set, fog) in FogsOfVisions( script ) ) fogs.TryAdd( set, fog );
			var sets = VisionStart.Matches( script ).Select( m => m.Groups["set"].Value ).Where( hasVision ).ToList();
			if ( isLevel )
			{
				level ??= Scripts.FogIn( Scripts.MainOf( script ), opacity: true );
				started ??= sets.FirstOrDefault();
			}
			else
			{
				art ??= Scripts.FogIn( script, opacity: true );
				// where both are there, the one that brings its fog along has the last word
				if ( sets.Count > 0 && (named is null || fogs.ContainsKey( sets[^1] )) ) named = sets[^1];
			}
		}
		var vision = named ?? (hasVision( Name ) ? Name : started);
		return (vision, vision is not null && fogs.TryGetValue( vision, out var own ) ? own : level ?? art ?? fogs.Values.FirstOrDefault());
	}

	/// <summary>A change to a vision set that takes no time.</summary>
	static readonly Regex VisionStart = new( @"(?:VisionSetNaked|set_vision_set|vision_set_fog_changes)\s*\(\s*""(?<set>\w+)""\s*(?:,\s*0\s*)?\)", RegexOptions.IgnoreCase );

	/// <summary>The fogs a script gives vision sets: each a create_vision_set_fog or create_fog, then the settings of what it made.</summary>
	static IEnumerable<(string Set, FogData Fog)> FogsOfVisions( string script )
	{
		var blocks = Regex.Split( script, @"create_(?:vision_set_)?fog\s*\(", RegexOptions.IgnoreCase );
		foreach ( var block in blocks.Skip( 1 ) )
		{
			if ( Regex.Match( block, @"^\s*""(\w+)""" ) is not { Success: true } set ) continue;
			float? Setting( string key ) => Regex.Match( block, $@"\.{key}\s*=\s*(-?[\d.]+)\s*;", RegexOptions.IgnoreCase ) is { Success: true } m
				&& float.TryParse( m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float v ) ? v : null;
			if ( Setting( "startDist" ) is not { } start || Setting( "halfwayDist" ) is not { } half || half <= 0 ) continue;
			yield return (set.Groups[1].Value, new FogData
			{
				Start = start,
				Halfway = half,
				Color = [Setting( "red" ) ?? 0, Setting( "green" ) ?? 0, Setting( "blue" ) ?? 0],
				MaxOpacity = Math.Clamp( Setting( "maxOpacity" ) ?? 1, 0, 1 ),
			});
		}
	}

	public override string LocalizedText( uint entry ) => String( U32( entry ) );

	/// <summary>GfxLightDef (0x20): its name, then its image.</summary>
	public override string LightDefImage( uint definition ) => NameOf( XAssetType.Image, U32( definition + 8 ) );
}
