using System.Globalization;
using System.Text.RegularExpressions;

namespace IW4.Formats;

/// <summary>One of the sounds a sound alias can play, with how the game plays it.</summary>
public sealed class SoundAliasData
{
	/// <summary>The sound's file, or the name of one held in a zone.</summary>
	public string File;
	public float MinVolume, MaxVolume, MinPitch, MaxPitch, Probability;
	/// <summary>How far it is at its full, and how far it is heard at all.</summary>
	public float MinDistance, MaxDistance;
	public bool Loops;
	/// <summary>Another alias the game plays along with it, if any.</summary>
	public string Secondary;
}

/// <summary>The sounds of a vehicle's engine, and the speed at which it is at its loudest, in units a second.</summary>
public sealed class VehicleSounds
{
	public string IdleLow, IdleHigh, EngineLow, EngineHigh;
	public float Speed;
}

/// <summary>What is heard all over a level: a track that loops, and sounds now and then.</summary>
public sealed class AmbienceData
{
	public string Track;
	/// <summary>The seconds between one sound and the next.</summary>
	public float MinDelay, MaxDelay;
	public List<(string Alias, float Weight)> Events = [];
}

public static partial class ZoneReader
{
	/// <summary>The engine sounds of a VehicleDef: four names from +0x230, each a pointer to the pointer to it, and the speed at +0x250.</summary>
	public static VehicleSounds ReadVehicleSounds( Zone zone, uint vehicle )
	{
		string Name( uint at )
		{
			uint stub = zone.U32( vehicle + at );
			uint text = zone.IsValid( stub, 8 ) ? zone.U32( stub ) : 0;
			return zone.IsValid( text ) ? zone.String( text ) : null;
		}
		return new VehicleSounds { IdleLow = Name( 0x230 ), IdleHigh = Name( 0x238 ), EngineLow = Name( 0x240 ), EngineHigh = Name( 0x248 ), Speed = zone.F32( vehicle + 0x250 ) };
	}

	/// <summary>
	/// The sounds of a sound alias list: 0x88 byte entries, each with a file at +0x28, its least and greatest volume, pitch
	/// and distance from +0x34, its flags at +0x50 (the first is that it loops) and how likely it is at +0x58.
	/// </summary>
	public static List<SoundAliasData> ReadSoundAliases( Zone zone, uint list )
	{
		var sounds = new List<SoundAliasData>();
		uint aliases = zone.U32( list + 8 );
		int count = zone.I32( list + 0x10 );
		if ( count <= 0 || count > 256 || !zone.IsValid( aliases, 0x88 * count ) ) return sounds;

		for ( uint i = 0; i < count; i++ )
		{
			uint alias = aliases + i * 0x88;
			if ( SoundAliasFile( zone, alias ) is not { } file ) continue;
			sounds.Add( new SoundAliasData
			{
				File = file,
				MinVolume = zone.F32( alias + 0x34 ),
				MaxVolume = zone.F32( alias + 0x38 ),
				MinPitch = zone.F32( alias + 0x3C ),
				MaxPitch = zone.F32( alias + 0x40 ),
				MinDistance = zone.F32( alias + 0x44 ),
				MaxDistance = zone.F32( alias + 0x48 ),
				Loops = (zone.U32( alias + 0x50 ) & 1) != 0,
				Probability = zone.F32( alias + 0x58 ),
				Secondary = zone.U32( alias + 0x10 ) is var second && zone.IsValid( second ) ? zone.String( second ) : null,
			} );
		}
		return sounds;
	}

	/// <summary>
	/// What a level's scripts play all over it as it starts. A multiplayer level's script names its track; a campaign
	/// level's ambience script names several, sets one, and lists the sounds heard now and then with how likely each is.
	/// </summary>
	public static AmbienceData ReadAmbience( IEnumerable<string> scripts )
	{
		const RegexOptions Any = RegexOptions.IgnoreCase;
		var ambience = new AmbienceData();
		foreach ( var script in scripts )
		{
			var text = Regex.Replace( Regex.Replace( script ?? "", @"/\*.*?\*/", "", RegexOptions.Singleline ), @"//[^\n]*", "" );
			if ( Regex.Match( text, @"ambientPlay\s*\(\s*""(\w+)""", Any ) is { Success: true } play ) ambience.Track ??= play.Groups[1].Value;

			var tracks = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			foreach ( Match m in Regex.Matches( text, @"ambient_track\s*\[\s*""([^""]+)""\s*\]\s*=\s*""(\w+)""", Any ) ) tracks[m.Groups[1].Value] = m.Groups[2].Value;
			if ( tracks.Count == 0 ) continue;
			var set = Regex.Matches( text, @"set_ambient\s*\(\s*""([^""]+)""", Any ).Select( m => m.Groups[1].Value ).Where( tracks.ContainsKey );
			// one level begins inside a helicopter, which nobody who walks about it is in
			var names = set.Concat( tracks.Keys ).ToList();
			ambience.Track ??= tracks[names.FirstOrDefault( n => !n.Contains( "helicopter", StringComparison.OrdinalIgnoreCase ) ) ?? names[0]];

			var events = new Dictionary<string, List<(string, float)>>( StringComparer.OrdinalIgnoreCase );
			foreach ( Match m in Regex.Matches( text, @"ambientEvent\s*\(\s*""([^""]+)""\s*,\s*""(\w+)""\s*,\s*([\d.]+)", Any ) )
			{
				if ( !events.TryGetValue( m.Groups[1].Value, out var list ) ) events[m.Groups[1].Value] = list = [];
				list.Add( (m.Groups[2].Value, Number( m.Groups[3].Value )) );
			}
			if ( events.Count == 0 || ambience.Events.Count > 0 ) continue;
			var start = Regex.Matches( text, @"ambientEventStart\s*\(\s*""([^""]+)""", Any ).Select( m => m.Groups[1].Value ).FirstOrDefault( events.ContainsKey ) ?? events.Keys.First();
			if ( Regex.Match( text, $@"ambientDelay\s*\(\s*""{Regex.Escape( start )}""\s*,\s*([\d.]+)\s*,\s*([\d.]+)", Any ) is not { Success: true } delay ) continue;
			ambience.Events = events[start];
			(ambience.MinDelay, ambience.MaxDelay) = (Number( delay.Groups[1].Value ), Number( delay.Groups[2].Value ));
		}
		return ambience;

		static float Number( string s ) => float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : 0;
	}

	/// <summary>The scripts of a level that say what is heard all over it.</summary>
	public static IEnumerable<string> AmbienceScripts( Zone zone )
	{
		foreach ( var (type, file) in zone.Loaded )
		{
			if ( type != XAssetType.RawFile || zone.AssetName( type, file ) is not { } name ) continue;
			if ( name.EndsWith( "_amb.gsc", StringComparison.OrdinalIgnoreCase ) || name.StartsWith( "maps/mp/mp_", StringComparison.OrdinalIgnoreCase ) && name.EndsWith( ".gsc", StringComparison.OrdinalIgnoreCase ) )
				yield return ReadRawFile( zone, name );
		}
	}
}
