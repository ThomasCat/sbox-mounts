using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace IW3.Formats;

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
}

public static partial class ZoneReader
{
	/// <summary>ComWorld's primary lights (0x44 each) at +0xC, with their count at +8.</summary>
	public static List<LightData> ReadLights( Zone zone )
	{
		var result = new List<LightData>();
		foreach ( var (type, world) in zone.Loaded )
		{
			if ( type != XAssetType.ComWorld ) continue;
			int count = zone.I32( world + 8 );
			uint lights = zone.U32( world + 0xC );
			if ( count <= 0 || !zone.IsValid( lights, 0x44 * count ) ) break;
			for ( uint i = 0; i < count; i++ )
			{
				uint l = lights + i * 0x44;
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

	/// <summary>A world's reflection probes (16 bytes: where it is, then its cube image) at +232, counted at +228.</summary>
	public static List<ProbeData> ReadProbes( Zone zone, uint world )
	{
		var result = new List<ProbeData>();
		int count = zone.I32( world + 228 );
		uint probes = zone.U32( world + 232 );
		if ( count <= 0 || !zone.IsValid( probes, 16 * count ) ) return result;
		for ( uint i = 0; i < count; i++ )
		{
			var probe = new ProbeData { Image = zone.U32( probes + i * 16 + 12 ) };
			for ( uint k = 0; k < 3; k++ ) probe.Origin[k] = zone.F32( probes + i * 16 + k * 4 );
			result.Add( probe );
		}
		return result;
	}

	/// <summary>The text of a raw file, by name, or null.</summary>
	public static string ReadRawFile( Zone zone, string fileName )
	{
		foreach ( var (type, file) in zone.Loaded )
		{
			if ( type != XAssetType.RawFile || !string.Equals( zone.AssetName( type, file ), fileName, StringComparison.OrdinalIgnoreCase ) ) continue;
			int length = zone.I32( file + 4 );
			uint buffer = zone.U32( file + 8 );
			return length > 0 && zone.IsValid( buffer, length ) ? Encoding.ASCII.GetString( zone.Span( buffer, length ) ) : null;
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
			int length = zone.I32( file + 4 );
			uint buffer = zone.U32( file + 8 );
			if ( length <= 0 || !zone.IsValid( buffer, length ) ) continue;
			foreach ( var raw in Encoding.ASCII.GetString( zone.Span( buffer, length ) ).Split( '\n' ) )
			{
				var line = raw.Trim();
				if ( !line.StartsWith( "//" ) && line.Contains( "loadfx", StringComparison.OrdinalIgnoreCase ) && line.Contains( effect, StringComparison.OrdinalIgnoreCase ) ) return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The fog a level starts with. Its art script (a raw file under maps/createart) sets it, and the main function of the
	/// level's own script has the last word where it sets fog too.
	/// </summary>
	public static FogData ReadFog( Zone zone )
	{
		FogData art = null, level = null;
		foreach ( var (type, file) in zone.Loaded )
		{
			if ( type != XAssetType.RawFile ) continue;
			var name = (zone.AssetName( type, file ) ?? "").Replace( '\\', '/' );
			bool isArt = name.Contains( "createart", StringComparison.OrdinalIgnoreCase );
			bool isLevel = name.Equals( $"maps/{zone.Name}.gsc", StringComparison.OrdinalIgnoreCase ) || name.Equals( $"maps/mp/{zone.Name}.gsc", StringComparison.OrdinalIgnoreCase );
			if ( !isArt && !isLevel ) continue;
			int length = zone.I32( file + 4 );
			uint buffer = zone.U32( file + 8 );
			if ( length <= 0 || !zone.IsValid( buffer, length ) ) continue;

			var script = Comments.Replace( Encoding.ASCII.GetString( zone.Span( buffer, length ) ), " " );
			if ( isLevel ) level ??= FogIn( MainOf( script ) );
			else art ??= FogIn( script );
		}
		return level ?? art;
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
			fog = new FogData { Start = values[0].Value, Halfway = values[1].Value, Color = [values[2].Value, values[3].Value, values[4].Value] };
		}
		return fog;
	}
}
