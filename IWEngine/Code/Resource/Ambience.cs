using IWEngine.Formats;
using System.Collections.Concurrent;

namespace IWEngine;

public abstract partial class IWGameMount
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
			ResourceLoader<IWGameMount> loader = Has( XAssetType.LoadedSound, file ) ? new ZoneSoundLoader( file, true ) { Flags = ResourceFlags.DeveloperOnly }
				: FileExists( "sound/" + file ) ? new SoundLoader( "sound/" + file, true ) { Flags = ResourceFlags.DeveloperOnly } : null;
			if ( loader is not null && added.Add( LoopPath( file ) ) ) context.Add( ResourceType.Sound, LoopPath( file ), loader );
		}
	}

	/// <summary>What is heard all over a level.</summary>
	internal AmbienceData Ambience( string map )
	{
		if ( GetZone( map ) is not { } loaded ) return new AmbienceData();
		var scripts = loaded.Zone.AmbienceScripts().ToList();
		// the gunship's is a script of every campaign level's
		if ( map == "ac130" && GetZone( CampaignZone ) is { } common ) scripts.Add( common.Zone.ReadRawFile( "maps/_ac130_amb.gsc" ) );
		return Scripts.ReadAmbience( scripts );
	}

	/// <summary>
	/// An alias's sounds as a level has them: from the level itself, then from what every level of its game shares, since
	/// the campaign and multiplayer have aliases of the same name that differ, and then from the level's zone of speech.
	/// What none of those has is taken from any level that does, but for a game that says not to.
	/// </summary>
	List<SoundAliasData> Aliases( string alias, string map ) => _aliases.GetOrAdd( (alias.ToLowerInvariant(), map), _ =>
	{
		var sounds = ReadAliases( alias, map );
		Mix( sounds );
		return sounds;
	} );

	/// <summary>How loud to play a sound that is started on its own, as a share of its file, for a game that mixes its sounds.</summary>
	internal float Level( string alias, string map = null ) =>
		!LayersSounds || string.IsNullOrEmpty( alias ) ? 1 : Aliases( alias, map ?? CampaignZone ).Select( s => s.MaxVolume ).DefaultIfEmpty( 0.5f ).Max();

	/// <summary>How far off a sound is heard at all.</summary>
	internal float Reach( string alias, string map ) => Aliases( alias, map ).Select( s => s.MaxDistance ).DefaultIfEmpty( 0 ).Max();

	List<SoundAliasData> ReadAliases( string alias, string map )
	{
		bool multiplayer = map.StartsWith( "mp_", StringComparison.OrdinalIgnoreCase );
		var key = Key( XAssetType.Sound, alias );
		foreach ( var name in (string[])[map, multiplayer ? MultiplayerSoundZone : CampaignZone, "localized_" + map] )
		{
			if ( !_contents.TryGetValue( name, out var contents ) || !contents.ContainsKey( key ) ) continue;
			if ( GetZone( name ) is { } loaded && loaded.Assets.TryGetValue( key, out var address ) ) return loaded.Zone.ReadSoundAliases( address );
		}
		if ( !BorrowsSounds && _contents.ContainsKey( map ) && Array.IndexOf( SharedZones, map ) < 0 && !SharedZones.Any( z => _contents.TryGetValue( z, out var shared ) && shared.ContainsKey( key ) ) ) return [];
		return Find( XAssetType.Sound, alias, out var zone, out var found ) ? zone.ReadSoundAliases( found ) : [];
	}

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

	/// <summary>Plays one of a level's sounds at a place in it.</summary>
	internal SoundHandle PlayAt( string alias, string map, Vector3 position ) => PlayAll( alias, map, position ).FirstOrDefault();

	/// <summary>
	/// Plays a sound with all those its alias has the game play along with it, at a place or, without one, in the head. The
	/// first is the alias's own, and null if there is nothing to be heard of that one. What is played along is left out where
	/// it goes round and round, as nobody would stop it, and where it would be too far off to hear.
	/// </summary>
	internal List<SoundHandle> PlayAll( string alias, string map, Vector3? at = null )
	{
		var started = new List<SoundHandle>();
		var done = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		while ( !string.IsNullOrEmpty( alias ) && done.Add( alias ) && PickAlias( alias, map ) is { } sound )
		{
			alias = sound.Secondary;
			if ( done.Count > 1 && (sound.Loops || at is { } far && far.Distance( Sound.Listener.Position ) > sound.MaxDistance) ) continue;
			var handle = PlayAlias( sound, 1 );
			started.Add( at is { } place ? IWAmbience.Place( handle, sound, place ) : IWAmbience.InHead( handle ) );
		}
		return started;
	}

	/// <summary>
	/// Plays a sound in all its layers, at a place or, without one, in the head, and gives the first there is to hear. The
	/// level being played has its own say in what they are. Null if the game has no layers, if there is nothing to hear, or
	/// for a sound that goes round and round, which whoever wants it has to stop.
	/// </summary>
	internal SoundHandle PlayLayers( string alias, string zone, Vector3? at )
	{
		if ( !LayersSounds || Application.IsDedicatedServer || string.IsNullOrEmpty( alias ) ) return null;
		var level = Game.ActiveScene?.GetAllComponents<IWAmbience>().FirstOrDefault( a => a.GameIdent == Ident )?.Map;
		if ( level is not null && _contents.TryGetValue( level, out var contents ) && contents.ContainsKey( Key( XAssetType.Sound, alias ) ) ) zone = level;
		if ( Aliases( alias, zone ).Any( s => s.Loops ) ) return null;
		return PlayAll( alias, zone, at ).FirstOrDefault( h => h is not null );
	}

	readonly ConcurrentDictionary<string, VehicleSounds> _vehicleSounds = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The engine sounds of one of the game's vehicles.</summary>
	internal VehicleSounds EngineOf( string vehicle ) => vehicle is not null && _vehicleSounds.TryGetValue( vehicle, out var sounds ) ? sounds : null;
}
