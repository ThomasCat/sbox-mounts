using IW3.Formats;
using System.Collections.Concurrent;

namespace IW3;

public sealed partial class Cod4Mount
{
	/// <summary>The sounds that some sound alias loops.</summary>
	readonly ConcurrentDictionary<string, bool> _loopingSounds = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<(string, string), List<SoundAliasData>> _aliases = new();

	static string LoopPath( string file ) => SafeName( "sound/looped/" + PathUtil.StripExtension( file ) );

	/// <summary>
	/// Whether a sound goes round is settled when it is loaded, and the game decides it by alias, so each sound that some
	/// alias loops is there a second time as one that does.
	/// </summary>
	void MountLoops( MountContext context )
	{
		var added = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var file in _loopingSounds.Keys )
		{
			ResourceLoader<Cod4Mount> loader = Has( XAssetType.LoadedSound, file ) ? new ZoneSoundLoader( file, true ) { Flags = ResourceFlags.DeveloperOnly }
				: FileExists( "sound/" + file ) ? new SoundLoader( "sound/" + file, true ) { Flags = ResourceFlags.DeveloperOnly } : null;
			if ( loader is not null && added.Add( LoopPath( file ) ) ) context.Add( ResourceType.Sound, LoopPath( file ), loader );
		}
	}

	/// <summary>What is heard all over a level.</summary>
	internal AmbienceData Ambience( string map )
	{
		if ( GetZone( map ) is not { } loaded ) return new AmbienceData();
		var scripts = ZoneReader.AmbienceScripts( loaded.Zone ).ToList();
		// the gunship's is a script of every campaign level's
		if ( map == "ac130" && GetZone( "common" ) is { } common ) scripts.Add( ZoneReader.ReadRawFile( common.Zone, "maps/_ac130_amb.gsc" ) );
		return ZoneReader.ReadAmbience( scripts );
	}

	/// <summary>
	/// An alias's sounds as a level has them: from the level itself, then from what every level of its game shares, since
	/// the campaign and multiplayer have aliases of the same name that differ.
	/// </summary>
	List<SoundAliasData> Aliases( string alias, string map ) => _aliases.GetOrAdd( (alias.ToLowerInvariant(), map), _ =>
	{
		bool multiplayer = map.StartsWith( "mp_", StringComparison.OrdinalIgnoreCase );
		var key = Key( XAssetType.Sound, alias );
		foreach ( var name in (string[])[map, multiplayer ? "localized_common_mp" : "common"] )
		{
			if ( !_contents.TryGetValue( name, out var contents ) || !contents.ContainsKey( key ) ) continue;
			if ( GetZone( name ) is { } loaded && loaded.Assets.TryGetValue( key, out var address ) ) return ZoneReader.ReadSoundAliases( loaded.Zone, address );
		}
		return Find( XAssetType.Sound, alias, out var zone, out var found ) ? ZoneReader.ReadSoundAliases( zone, found ) : [];
	} );

	/// <summary>One of an alias's sounds, by how likely each is.</summary>
	internal SoundAliasData PickAlias( string alias, string map )
	{
		if ( string.IsNullOrEmpty( alias ) ) return null;
		SoundAliasData picked = null;
		float total = 0;
		foreach ( var sound in Aliases( alias, map ) )
		{
			total += sound.Probability;
			if ( picked is null || Game.Random.Float( 0, total ) < sound.Probability ) picked = sound;
		}
		return picked;
	}

	/// <summary>Starts a sound as the game plays it, at the volume and pitch its alias gives it.</summary>
	internal SoundHandle PlayAlias( SoundAliasData sound, float volume, float fadeIn = 0 )
	{
		if ( Application.IsDedicatedServer || sound is null ) return null;
		var path = ResourcePath( sound.Loops ? LoopPath( sound.File ) : SafeName( "sound/" + PathUtil.StripExtension( sound.File ) ), ".vsnd" );
		if ( GetByPath( path ) is null || SoundFile.Load( path ) is not { IsValid: true } file ) return null;
		var handle = Sound.PlayFile( file, Game.Random.Float( sound.MinVolume, sound.MaxVolume ) * volume, Game.Random.Float( sound.MinPitch, sound.MaxPitch ), 0, fadeIn );
		return handle.IsValid() ? handle : null;
	}
}
