using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace IW4.Formats;

public enum LightKind { None, Sun, Spot, Omni }

/// <summary>A light the level was lit with. Its direction points from what it lights back toward the light.</summary>
public sealed class LightData
{
	public LightKind Kind;
	/// <summary>Its place among the level's lights, by which surfaces name it.</summary>
	public int Index;
	/// <summary>How sharply a spot fades across its cone, and the light definition that says how it fades over its radius.</summary>
	public int Exponent;
	public string Definition;
	public bool Shadows;
	public float[] Color = new float[3], Direction = new float[3], Origin = new float[3];
	public float Radius, CosOuter, CosInner;
}

public sealed class ProbeData
{
	public float[] Origin = new float[3];
	/// <summary>The address of the probe's cube image.</summary>
	public uint Image;
}

public sealed class FogData
{
	/// <summary>Where fog starts, and how far past its start it has hidden half of what is behind it.</summary>
	public float Start, Halfway;
	public float[] Color = new float[3];
	/// <summary>The most it hides, however far away.</summary>
	public float MaxOpacity = 1;
}

public static partial class ZoneReader
{
	/// <summary>ComWorld's primary lights (0x48 each) at +0x10, with their count at +0xC.</summary>
	public static List<LightData> ReadLights( Zone zone )
	{
		var result = new List<LightData>();
		foreach ( var (type, world) in zone.Loaded )
		{
			if ( type != XAssetType.ComWorld ) continue;
			int count = zone.I32( world + 0xC );
			uint lights = zone.U32( world + 0x10 );
			if ( count <= 0 || !zone.IsValid( lights, 0x48 * count ) ) break;
			for ( uint i = 0; i < count; i++ )
			{
				uint l = lights + i * 0x48;
				int kind = zone.U8( l );
				if ( kind is < 1 or > 3 ) continue;
				var light = new LightData
				{
					Kind = (LightKind)kind,
					Index = (int)i,
					Exponent = zone.U8( l + 2 ),
					Definition = zone.IsValid( zone.U32( l + 0x40 ) ) ? zone.String( zone.U32( l + 0x40 ) ) : "",
					Shadows = zone.U8( l + 1 ) != 0,
					Radius = zone.F32( l + 0x28 ),
					CosOuter = zone.F32( l + 0x2C ),
					CosInner = zone.F32( l + 0x30 ),
				};
				for ( uint k = 0; k < 3; k++ )
				{
					light.Color[k] = zone.F32( l + 4 + k * 4 );
					light.Direction[k] = zone.F32( l + 0x10 + k * 4 );
					light.Origin[k] = zone.F32( l + 0x1C + k * 4 );
				}
				result.Add( light );
			}
			break;
		}
		return result;
	}

	/// <summary>A world's reflection probes: their cube images at +0x80 and where each is at +0x88, counted at +0x78.</summary>
	public static List<ProbeData> ReadProbes( Zone zone, uint world )
	{
		var result = new List<ProbeData>();
		int count = ProbeCount( zone, world );
		uint images = zone.U32( world + 0x80 ), origins = zone.U32( world + 0x88 );
		if ( count <= 0 || !zone.IsValid( images, 8 * count ) || !zone.IsValid( origins, 12 * count ) ) return result;
		for ( uint i = 0; i < count; i++ )
		{
			var probe = new ProbeData { Image = zone.U32( images + i * 8 ) };
			for ( uint k = 0; k < 3; k++ ) probe.Origin[k] = zone.F32( origins + i * 12 + k * 4 );
			result.Add( probe );
		}
		return result;
	}

	public static int ProbeCount( Zone zone, uint world ) => Math.Clamp( zone.I32( world + 0x78 ), 0, 256 );

	/// <summary>
	/// The text of a raw file: its length packed at +8, or 0 when it is stored as it is, its length at +0xC and the text at
	/// +0x10. Null if it has none.
	/// </summary>
	static string RawText( Zone zone, uint file )
	{
		int packed = zone.I32( file + 8 ), length = zone.I32( file + 0xC );
		uint buffer = zone.U32( file + 0x10 );
		if ( length <= 0 || packed < 0 || !zone.IsValid( buffer, packed > 0 ? packed : length ) ) return null;
		if ( packed == 0 ) return Encoding.Latin1.GetString( zone.Span( buffer, length ) );

		var text = new byte[length];
		// zlib: two bytes of header, then the deflated text
		if ( packed <= 2 ) return null;
		using var stream = new DeflateStream( new MemoryStream( zone.Span( buffer, packed ).ToArray(), 2, packed - 2 ), CompressionMode.Decompress );
		int read = stream.ReadAtLeast( text, length, false );
		return Encoding.Latin1.GetString( text, 0, read );
	}

	/// <summary>The text of a raw file, by name, or null.</summary>
	public static string ReadRawFile( Zone zone, string fileName )
	{
		foreach ( var (type, file) in zone.Loaded )
		{
			if ( type != XAssetType.RawFile || !string.Equals( zone.AssetName( type, file ), fileName, StringComparison.OrdinalIgnoreCase ) ) continue;
			return RawText( zone, file );
		}
		return null;
	}

	/// <summary>
	/// The settings of a vision file: lines of a setting and its value in quotes, up to the first comment block (the
	/// files keep old values commented out below).
	/// </summary>
	public static Dictionary<string, string> ReadVision( string text )
	{
		var values = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		if ( text is null ) return values;
		foreach ( var raw in text.Split( '\n' ) )
		{
			var line = raw.Trim();
			if ( line.StartsWith( "/*" ) ) break;
			if ( line.Length == 0 || line.StartsWith( "//" ) ) continue;
			int quote = line.IndexOf( '"' );
			if ( quote <= 0 ) continue;
			values[line[..quote].Trim()] = line[(quote + 1)..].TrimEnd( '"', ' ', '\t', '\r' );
		}
		return values;
	}

	/// <summary>Whether a level's effects script, a raw file named for the level and ending _fx.gsc, loads a rain effect.</summary>
	public static bool HasRain( Zone zone ) => LoadsEffect( zone, "weather/rain" );

	/// <summary>Whether a level's effects script loads a snow effect.</summary>
	public static bool HasSnow( Zone zone ) => LoadsEffect( zone, "weather/snow" );

	static bool LoadsEffect( Zone zone, string effect )
	{
		foreach ( var (type, file) in zone.Loaded )
		{
			if ( type != XAssetType.RawFile ) continue;
			var name = zone.AssetName( type, file ) ?? "";
			if ( !name.EndsWith( "_fx.gsc", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( RawText( zone, file ) is not { } text ) continue;
			foreach ( var raw in text.Split( '\n' ) )
			{
				var line = raw.Trim();
				if ( !line.StartsWith( "//" ) && line.Contains( "loadfx", StringComparison.OrdinalIgnoreCase ) && line.Contains( effect, StringComparison.OrdinalIgnoreCase ) ) return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The look a level starts with: the name of its vision file and its fog. Its art scripts (raw files under
	/// maps/createart) set both as the level starts, either apart (a vision set and setExpFog) or as one: each vision set is
	/// given a fog of its own, and the level then changes to one of them over no time. Failing those the vision is the one
	/// of the level's own name, or the first its own script changes to at once.
	/// </summary>
	public static (string Vision, FogData Fog) ReadLook( Zone zone, Func<string, bool> hasVision )
	{
		FogData art = null, level = null;
		string named = null, started = null;
		var fogs = new Dictionary<string, FogData>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (type, file) in zone.Loaded )
		{
			if ( type != XAssetType.RawFile ) continue;
			var name = (zone.AssetName( type, file ) ?? "").Replace( '\\', '/' );
			bool isArt = name.Contains( "createart", StringComparison.OrdinalIgnoreCase );
			bool isLevel = name.Equals( $"maps/{zone.Name}.gsc", StringComparison.OrdinalIgnoreCase ) || name.Equals( $"maps/mp/{zone.Name}.gsc", StringComparison.OrdinalIgnoreCase );
			if ( !isArt && !isLevel ) continue;
			if ( RawText( zone, file ) is not { } text ) continue;

			var script = Comments.Replace( text, " " );
			foreach ( var (set, fog) in FogsOfVisions( script ) ) fogs.TryAdd( set, fog );
			var sets = VisionStart.Matches( script ).Select( m => m.Groups["set"].Value ).Where( hasVision ).ToList();
			if ( isLevel )
			{
				level ??= FogIn( MainOf( script ) );
				started ??= sets.FirstOrDefault();
			}
			else
			{
				art ??= FogIn( script );
				// where both are there, the one that brings its fog along has the last word
				if ( sets.Count > 0 && (named is null || fogs.ContainsKey( sets[^1] )) ) named = sets[^1];
			}
		}
		var vision = named ?? (hasVision( zone.Name ) ? zone.Name : started);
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

	static readonly Regex Comments = new( @"/\*.*?\*/|//[^\n]*", RegexOptions.Singleline );
	static readonly Regex FogStatements = new( @"(?<name>level\.[\w\.]+(\[\s*""\w+""\s*\])?)\s*=\s*(?<value>[^;=]+);|setExpFog\s*\((?<fog>[^;]*)\)\s*;", RegexOptions.IgnoreCase );

	/// <summary>The body of a script's main function: what runs when the level starts.</summary>
	static string MainOf( string script )
	{
		var main = Regex.Match( script, @"^\s*main\s*\(\s*\)\s*\{", RegexOptions.Multiline );
		if ( !main.Success ) return "";
		int start = main.Index + main.Length, depth = 1, at = start;
		for ( ; at < script.Length && depth > 0; at++ )
		{
			if ( script[at] == '{' ) depth++;
			else if ( script[at] == '}' ) depth--;
		}
		return script[start..at];
	}

	/// <summary>The last fog a piece of script sets: the start, how far past it half is hidden, and the colour.</summary>
	static FogData FogIn( string script )
	{
		// cargoship gives its fog through variables it has just set
		var known = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );
		float? Value( string text )
		{
			float result = 0;
			var parts = text.Split( '/' );
			for ( int i = 0; i < parts.Length; i++ )
			{
				var part = parts[i].Trim();
				if ( !float.TryParse( part, NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) && !known.TryGetValue( part, out value ) ) return null;
				if ( i == 0 ) result = value;
				else if ( value != 0 ) result /= value;
				else return null;
			}
			return result;
		}

		FogData fog = null;
		foreach ( Match match in FogStatements.Matches( script ) )
		{
			if ( match.Groups["name"].Success )
			{
				if ( Value( match.Groups["value"].Value ) is { } value ) known[match.Groups["name"].Value] = value;
				continue;
			}
			var values = match.Groups["fog"].Value.Split( ',' ).Select( Value ).ToArray();
			if ( values.Length < 5 || values.Take( 5 ).Any( v => v is null ) || values[1] <= 0 ) continue;
			fog = new FogData { Start = values[0].Value, Halfway = values[1].Value, Color = [values[2].Value, values[3].Value, values[4].Value], MaxOpacity = Math.Clamp( values.ElementAtOrDefault( 5 ) ?? 1, 0, 1 ) };
		}
		return fog;
	}
}
