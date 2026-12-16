using IWEngine.Formats;
using System.Collections.Concurrent;
using System.Text;
using System.Threading;

namespace IWEngine;

/// <summary>
/// A game on Infinity Ward's engine as it has been since Call of Duty 4. Images and sounds come from the .iwd archives in
/// main/, and models, materials and maps from the fastfiles in zone/.
/// <para>
/// A game of its own is a small class that says where it is and what it calls things, with the zones of its version of the
/// engine (see <see cref="Zone"/>) in a folder beside it. Everything else is the same code for all of them.
/// </para>
/// </summary>
public abstract partial class IWGameMount : BaseGameMount
{
	/// <summary>
	/// The number of its version of the engine, for where one game goes about the same thing in another way: 3 is Call of
	/// Duty 4's, and 4 is Modern Warfare 2's.
	/// </summary>
	internal abstract int Engine { get; }

	/// <summary>The game's number on Steam.</summary>
	protected abstract long AppId { get; }
	public override long? SteamAppId => AppId;

	/// <summary>Reads a fastfile, or only as much of it as is asked for.</summary>
	protected abstract Zone ReadZone( string name, Stream file, int upTo = int.MaxValue );

	/// <summary>What a level is called and the image it is shown by, where that isn't to be had from its own name.</summary>
	internal virtual (string Title, string Picture) LevelCard( string map ) => default;
	/// <summary>A material of a sky that is a model.</summary>
	private protected virtual Material CreateSkyLayer( MaterialData data, string path ) => null;
	/// <summary>Whether the game has a zone of this name.</summary>
	protected bool HasZone( string name ) => _zoneFiles.ContainsKey( name );
	/// <summary>The text of a raw file of a zone, as each zone is gone through. Called for several zones at once.</summary>
	protected virtual void NoteFile( Zone zone, uint address, string name ) { }

	/// <summary>The zones that levels share, which own the assets that they and levels both have: the first has the first say.</summary>
	protected virtual string[] SharedZones { get; } = ["code_post_gfx_mp", "code_post_gfx", "common_mp", "common"];
	/// <summary>The zone multiplayer levels share, which also holds the weapons, and the one the campaign's share.</summary>
	internal virtual string MultiplayerZone => "common_mp";
	internal virtual string CampaignZone => "common";
	/// <summary>The zone with the table of what is seen of what strikes each surface.</summary>
	internal virtual string ImpactZone => MultiplayerZone;
	/// <summary>
	/// Whether what weapons and explosions sound like is in layers, each alias naming the next: the dirt a grenade throws up,
	/// then its bang, then that far off.
	/// </summary>
	internal virtual bool LayersSounds => false;
	/// <summary>Makes sounds as loud as the game's own mix has them, where it has one apart from them.</summary>
	private protected virtual void Mix( List<SoundAliasData> sounds ) { }
	/// <summary>Whether a level may play a sound that only another level has.</summary>
	internal virtual bool BorrowsSounds => true;
	/// <summary>Whether an effect's streaks reach ahead from where they are the way they move, and do not trail behind.</summary>
	internal virtual bool StreaksLead => false;
	/// <summary>The zone with the sounds multiplayer levels share.</summary>
	internal virtual string MultiplayerSoundZone => "localized_" + MultiplayerZone;
	/// <summary>Whether a world is one to go to, and not a room the game keeps for something else.</summary>
	protected virtual bool IsLevel( string path ) => true;
	/// <summary>A level whose zone has the sounds of being stunned.</summary>
	internal abstract string StunSoundLevel { get; }

	/// <summary>Where the shaders are that draw its models and levels: each version of the engine lights them its own way.</summary>
	string ShaderFolder => $"shaders/iw{Engine}";

	/// <summary>Whether it adds light up in true brightness. Call of Duty 4 does its sums on colours as they are stored.</summary>
	internal bool LightsTruly => Engine >= 4;

	/// <summary>The colour of one of its lights, which is kept as a stored one, strength and all, in true brightness.</summary>
	internal Color LightColor( float r, float g, float b )
	{
		float True( float c )
		{
			c = MathF.Max( c, 0 );
			return !LightsTruly ? MathF.Pow( c, 2.2f ) : c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );
		}
		return new( True( r ), True( g ), True( b ) );
	}

	/// <summary>Lets go of what only this game keeps.</summary>
	protected virtual void ForgetOwn() { }

	/// <summary>
	/// The game of what was saved before each thing kept which it is from, when there was only Call of Duty 4.
	/// </summary>
	internal const string FirstIdent = "cod4";

	/// <summary>A game by its ident, or null when there is none. It need not be mounted.</summary>
	internal static IWGameMount Of( string ident ) => Sandbox.Mounting.Directory.Get( ident ) as IWGameMount;

	/// <summary>Every one of these games there is.</summary>
	internal static IEnumerable<IWGameMount> All => Sandbox.Mounting.Directory.GetAll().Select( m => Of( m.Ident ) ).Where( m => m is not null );

	BaseFileSystem _fs;
	readonly List<ZipSource> _archives = [];
	readonly Dictionary<string, ZipSource> _files = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Zone name to the path of its fastfile.</summary>
	readonly Dictionary<string, string> _zoneFiles = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>The zone an asset is read from when the preferred zone doesn't have it.</summary>
	readonly Dictionary<string, string> _owners = new( StringComparer.Ordinal );
	readonly Dictionary<string, string> _modelFolders = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Models are filed as weapons, or else under the zone they were first found in.</summary>
	static string ModelFolder( string name, string zone )
	{
		if ( name.StartsWith( "weapon_", StringComparison.OrdinalIgnoreCase ) ) return "weapons";
		if ( name.StartsWith( "viewmodel_", StringComparison.OrdinalIgnoreCase ) ) return "weapons/view";
		return SafeName( zone );
	}

	/// <summary>Where a model is found under the mount, without its extension.</summary>
	internal string ModelPath( string name ) => $"xmodel/{_modelFolders.GetValueOrDefault( name ?? "", CampaignZone )}/{SafeName( name )}";
	/// <summary>
	/// The assets of every zone, each with how far into what the zone's file unpacks to the asset ends: a zone read that
	/// far has it.
	/// </summary>
	readonly Dictionary<string, Dictionary<string, int>> _contents = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>How much each zone's file unpacks to, for those that can be read in part.</summary>
	readonly Dictionary<string, int> _zoneSizes = new( StringComparer.OrdinalIgnoreCase );

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;
		_fs = context.GetFileSystem( AppId );
		if ( _fs is null ) return;
		if ( !ListFiles( "main" ).Any( f => f.EndsWith( ".iwd", StringComparison.OrdinalIgnoreCase ) ) ) return;
		IsInstalled = true;
	}

	IEnumerable<string> ListFiles( string dir )
	{
		foreach ( var file in _fs.FindFile( dir, "*", false ) )
			yield return file.Replace( '\\', '/' ).Trim( '/' );
	}

	IEnumerable<string> ListDirectories( string dir )
	{
		foreach ( var sub in _fs.FindDirectory( dir ) )
		{
			var clean = sub.Replace( '\\', '/' ).Trim( '/' );
			yield return clean.Contains( '/' ) ? clean[(clean.LastIndexOf( '/' ) + 1)..] : clean;
		}
	}

	internal static string Key( XAssetType type, string name ) => $"{(int)type}/{name.ToLowerInvariant()}";

	/// <summary>A resource path can't hold every character an asset name can.</summary>
	internal static string SafeName( string name )
	{
		var sb = new StringBuilder( name.Length );
		// some of World at War's have one slash after another, which no file is found by
		foreach ( var c in name.Replace( "//", "/" ).ToLowerInvariant() )
			sb.Append( c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '/' or '-' or '.' ? c : c == '\\' ? '/' : '_' );
		return sb.ToString();
	}

	/// <summary>Resource path of a level's sky material.</summary>
	internal static string ProbePath( string worldName, int index ) => SafeName( PathUtil.StripExtension( worldName ) ) + $"_probe{index}";
	internal static string SkyPath( string worldName ) => SafeName( PathUtil.StripExtension( worldName ) ) + "_sky";

	internal string ResourcePath( string relative, string extension ) => $"mount://{Ident}/{relative}{extension}";

	protected override Task Mount( MountContext context )
	{
		// things asked for while the game was unmounted are remembered as missing
		Forget();
		var registered = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		MountArchives( context, registered );
		FindZones();
		MountZones( context, registered );
		IsMounted = true;
		return Task.CompletedTask;
	}

	// ---- iwd archives ------------------------------------------------------------------------

	void MountArchives( MountContext context, HashSet<string> registered )
	{
		// later archives replace the files of earlier ones
		var names = ListFiles( "main" ).Where( f => f.EndsWith( ".iwd", StringComparison.OrdinalIgnoreCase ) ).ToList();
		names.Sort( StringComparer.OrdinalIgnoreCase );
		names.Reverse();

		foreach ( var name in names )
		{
			var full = $"main/{name}";
			ZipSource zip;
			try { zip = new ZipSource( name, () => _fs.OpenRead( full ) ); }
			catch ( Exception e ) { context.AddError( $"{name}: {e.Message}" ); continue; }
			_archives.Add( zip );
			foreach ( var file in zip.Files )
				_files.TryAdd( file, zip );
		}

		foreach ( var file in _files.Keys )
		{
			var ext = PathUtil.Extension( file );
			if ( ext == ".iwi" && file.StartsWith( "images/", StringComparison.OrdinalIgnoreCase ) )
			{
				var path = "images/" + SafeName( PathUtil.StripExtension( file["images/".Length..] ) );
				if ( registered.Add( "t:" + path ) ) context.Add( ResourceType.Texture, path, new TextureLoader( file ) );
			}
			else if ( ext is ".wav" or ".mp3" && file.StartsWith( "sound/", StringComparison.OrdinalIgnoreCase ) )
			{
				var path = SafeName( PathUtil.StripExtension( file ) );
				if ( registered.Add( "s:" + path ) ) context.Add( ResourceType.Sound, path, new SoundLoader( file ) );
			}
		}
	}

	internal bool FileExists( string path ) => _files.ContainsKey( path );

	internal byte[] ReadFile( string path )
	{
		if ( !_files.TryGetValue( path, out var zip ) ) return null;
		return zip.Read( path );
	}

	// ---- fastfiles ---------------------------------------------------------------------------

	void FindZones()
	{
		foreach ( var language in ListDirectories( "zone" ) )
		{
			foreach ( var file in ListFiles( $"zone/{language}" ) )
			{
				var name = file.Contains( '/' ) ? file[(file.LastIndexOf( '/' ) + 1)..] : file;
				if ( name.EndsWith( ".ff", StringComparison.OrdinalIgnoreCase ) )
					_zoneFiles.TryAdd( name[..^3].ToLowerInvariant(), $"zone/{language}/{name}" );
			}
		}
	}

	void MountZones( MountContext context, HashSet<string> registered )
	{
		// zones shared by every level own their assets, then the others in name order
		var zones = _zoneFiles.Keys.OrderBy( z => { int i = Array.IndexOf( SharedZones, z ); return i < 0 ? SharedZones.Length : i; } )
			.ThenBy( z => z, StringComparer.Ordinal ).ToArray();

		var results = new List<(XAssetType Type, string Name, int Ends)>[zones.Length];
		var sizes = new int[zones.Length];
		var probeCounts = new int[zones.Length];
		var errors = new ConcurrentQueue<string>();
		using ( var limit = new SemaphoreSlim( 4 ) )
		{
			Sandbox.Utility.Parallel.For( 0, zones.Length, i =>
			{
				limit.Wait();
				try
				{
					var zone = OpenZone( zones[i], _zoneFiles[zones[i]] );
					// kept open, or the first weapon taken out would have to wait for it to be opened again
					if ( zones[i] == MultiplayerZone )
						lock ( _zoneLock ) CacheZone( zones[i], () => Index( zone ) );
					if ( !zone.HasDelayed && zone.AssetEnds.Count > 0 ) sizes[i] = zone.AssetEnds[^1];
					var list = new List<(XAssetType, string, int)>();
					for ( int at = 0; at < zone.Loaded.Count; at++ )
					{
						var (type, address) = zone.Loaded[at];
						if ( type is XAssetType.RawFile or XAssetType.ClipMap or XAssetType.ClipMapPvs or XAssetType.MapEnts ) NoteProps( zone, type, address, zone.AssetName( type, address ) );
						if ( type is not (XAssetType.XModel or XAssetType.Material or XAssetType.Image or XAssetType.LoadedSound or XAssetType.GfxWorld
							or XAssetType.XAnim or XAssetType.Sound or XAssetType.Weapon or XAssetType.Localize or XAssetType.RawFile or XAssetType.Fx or XAssetType.PhysPreset or XAssetType.Font or XAssetType.Vehicle or XAssetType.LightDef) ) continue;
						var name = zone.AssetName( type, address );
						// of the raw files, only the levels' vision settings are looked up by name
						if ( type == XAssetType.RawFile )
						{
							NoteNpcs( zone, name );
							NoteSway( zone, name );
							if ( name is not null ) NoteFile( zone, address, name );
						}
						if ( type == XAssetType.RawFile && name?.StartsWith( "vision/", StringComparison.OrdinalIgnoreCase ) != true ) continue;
						if ( string.IsNullOrEmpty( name ) || name[0] == ',' ) continue;
						if ( !zone.Plays( type, address ) ) continue;
						NoteWords( zone, type, address, name );
						if ( type == XAssetType.Font ) continue;
						if ( type == XAssetType.Vehicle )
						{
							if ( zone.ReadVehicleSounds( address ) is { } engine ) _vehicleSounds.TryAdd( name, engine );
							continue;
						}
						if ( type == XAssetType.Localize )
						{
							// only the names of weapons are wanted here
							if ( NamesWeapon( name ) && zone.LocalizedText( address ) is { } title )
								_weaponTitles.TryAdd( name, title );
							continue;
						}
						if ( type == XAssetType.Sound && (zones[i] == CampaignZone || zones[i] == MultiplayerSoundZone) )
							_sharedSounds.TryAdd( (zones[i], name.ToLowerInvariant()), zone.ReadSoundAlias( address ) );
						if ( type == XAssetType.Sound )
							foreach ( var sound in zone.ReadSoundAliases( address ) )
								if ( sound.Loops ) _loopingSounds.TryAdd( sound.File, true );
						if ( type == XAssetType.GfxWorld ) probeCounts[i] = Math.Clamp( zone.ReadProbes( address ).Count, 0, 256 );
						if ( type == XAssetType.Weapon ) _weaponData.TryAdd( name, zone.ReadWeapon( address ) );
						NoteGoggles( zone, type, address, name );
						if ( type == XAssetType.Image && zone.ReadImage( address ) is null ) continue;
						list.Add( (type, name, zone.AssetEnds[zone.LoadedIn[at]]) );
					}
					results[i] = list;
				}
				catch ( Exception e )
				{
					errors.Enqueue( $"{zones[i]}.ff: {e.Message}" );
				}
				finally
				{
					limit.Release();
				}
			} );
		}
		foreach ( var error in errors ) context.AddError( error );

		for ( int i = 0; i < zones.Length; i++ )
		{
			if ( results[i] is null ) continue;
			var contents = _contents[zones[i]] = new Dictionary<string, int>( StringComparer.Ordinal );
			if ( sizes[i] > 0 ) _zoneSizes[zones[i]] = sizes[i];
			foreach ( var (type, name, ends) in results[i] )
			{
				var key = Key( type, name );
				// the first of a name is the one a zone is asked for
				contents.TryAdd( key, ends );
				if ( !_owners.TryAdd( key, zones[i] ) && type != XAssetType.GfxWorld ) continue;

				switch ( type )
				{
					case XAssetType.XModel:
						{
							_modelFolders.TryAdd( name, ModelFolder( name, zones[i] ) );
							var path = ModelPath( name );
							if ( registered.Add( "m:" + path ) ) context.Add( ResourceType.Model, path, new ModelLoader( name ) );
							break;
						}
					case XAssetType.Material:
						{
							if ( name[0] is '$' or '*' ) break;
							var path = "materials/" + SafeName( name );
							if ( registered.Add( "v:" + path ) ) context.Add( ResourceType.Material, path, new MaterialLoader( name ) { Flags = ResourceFlags.DeveloperOnly } );
							break;
						}
					case XAssetType.Image:
						{
							if ( name[0] is '$' or '*' ) break;
							var path = "images/" + SafeName( name );
							if ( registered.Add( "t:" + path ) ) context.Add( ResourceType.Texture, path, new ZoneTextureLoader( name ) );
							break;
						}
					case XAssetType.LoadedSound:
						{
							var path = SafeName( "sound/" + PathUtil.StripExtension( name ) );
							if ( registered.Add( "s:" + path ) ) context.Add( ResourceType.Sound, path, new ZoneSoundLoader( name ) );
							break;
						}
					case XAssetType.GfxWorld:
						{
							var path = SafeName( PathUtil.StripExtension( name ) );
							if ( !IsLevel( path ) ) break;
							if ( !registered.Add( "w:" + path ) ) break;
							context.Add( ResourceType.Scene, path, new MapLoader( zones[i], name ) );
							context.Add( ResourceType.Material, SkyPath( name ), new SkyLoader( zones[i], name ) { Flags = ResourceFlags.DeveloperOnly } );
							for ( int probe = 0; probe < Math.Max( 1, probeCounts[i] ); probe++ )
								context.Add( ResourceType.Texture, ProbePath( name, probe ), new ProbeTextureLoader( zones[i], name, probe ) { Flags = ResourceFlags.DeveloperOnly } );
							break;
						}
				}
			}
		}

		MountLoops( context );
		MountWeapons( context );
		MountProps( context );
		MountNpcs( context );
	}

	Zone OpenZone( string name, string path, int upTo = int.MaxValue )
	{
		if ( upTo != int.MaxValue )
		{
			// should reading it in part not work out, it is read whole as it always was
			try
			{
				using var part = _fs.OpenRead( path );
				return ReadZone( name, part, upTo );
			}
			catch ( ZoneException ) { }
		}
		using var stream = _fs.OpenRead( path );
		return ReadZone( name, stream );
	}

	/// <summary>A loaded zone with its assets by name.</summary>
	internal sealed class LoadedZone
	{
		public Zone Zone;
		public Dictionary<string, uint> Assets = new( StringComparer.Ordinal );
	}

	/// <summary>How many zones are kept open, and how many of those read whole. One read in part holds far less.</summary>
	const int ZoneCacheSize = 8, WholeZones = 4;
	/// <summary>The least that is read beyond what was asked of a zone read in part.</summary>
	const int ReadAhead = 8 << 20;

	/// <summary>A zone in the cache, opened by whichever thread asks for it first while any others wait.</summary>
	sealed class CachedZone
	{
		public Lazy<LoadedZone> Zone;
		public long LastUse;
		/// <summary>How far into what its file unpacks to it was read, which for one read whole is as far as can be.</summary>
		public int Covers = int.MaxValue;
	}

	readonly Dictionary<string, CachedZone> _zones = new( StringComparer.OrdinalIgnoreCase );
	readonly object _zoneLock = new();
	long _zoneClock;

	/// <summary>The zone a map being loaded reads from, tried before an asset's usual owner.</summary>
	internal volatile string PreferredZone;

	/// <summary>
	/// A zone by name, opened if it isn't already. Can be called from any thread: different zones open side by side.
	/// <para>
	/// Nearly all the time a zone takes to open is the unpacking of its file, and an asset needs only what comes before
	/// its end. Given <paramref name="need"/>, how far that is, the zone may be read no further, and then has only the
	/// assets up to there: a level's file is a hundred megabytes and more, with its models in the first tenth or so.
	/// </para>
	/// </summary>
	internal LoadedZone GetZone( string name, int need = int.MaxValue )
	{
		CachedZone cached;
		lock ( _zoneLock )
		{
			if ( !_zones.TryGetValue( name, out cached ) || cached.Covers < need )
			{
				if ( !_zoneFiles.TryGetValue( name, out var path ) ) return null;
				int upTo = ReadUpTo( name, need, cached?.Covers ?? 0 );
				cached = CacheZone( name, () => Index( OpenZone( name, path, upTo ) ), upTo );
			}
			cached.LastUse = ++_zoneClock;
		}

		try { return cached.Zone.Value; }
		catch
		{
			// the next to ask tries again
			lock ( _zoneLock )
				if ( _zones.TryGetValue( name, out var current ) && current == cached ) _zones.Remove( name );
			throw;
		}
	}

	/// <summary>Puts a zone in the cache in place of the one longest unused. The zone lock must be held.</summary>
	CachedZone CacheZone( string name, Func<LoadedZone> open, int covers = int.MaxValue )
	{
		_zones.Remove( name );
		while ( _zones.Count >= ZoneCacheSize )
			_zones.Remove( _zones.MinBy( z => z.Value.LastUse ).Key );
		while ( covers == int.MaxValue && _zones.Count( z => z.Value.Covers == int.MaxValue ) >= WholeZones )
			_zones.Remove( _zones.Where( z => z.Value.Covers == int.MaxValue ).MinBy( z => z.Value.LastUse ).Key );
		return _zones[name] = new CachedZone { Zone = new Lazy<LoadedZone>( open ), LastUse = ++_zoneClock, Covers = covers };
	}

	/// <summary>How far to read a zone that is needed as far as <paramref name="need"/> and was read as far as <paramref name="had"/>.</summary>
	int ReadUpTo( string name, int need, int had )
	{
		if ( need == int.MaxValue || !_zoneSizes.TryGetValue( name, out int size ) ) return int.MaxValue;
		// a little further than asked, since what is wanted next is often stored nearby: a car's other colours come right
		// after it. One that still fell short is read at least twice as far, or being asked for a little more each time
		// would read it over and over
		long wanted = had > 0 ? Math.Max( need, had * 2L ) : need + Math.Max( need / 4, ReadAhead );
		// it can only be read as far as the end of an asset, and the next may be the level itself, tens of megabytes on
		long upTo = need;
		if ( _contents.TryGetValue( name, out var contents ) )
			foreach ( int ends in contents.Values )
				if ( ends <= wanted && ends > upTo ) upTo = ends;
		return upTo >= size * 3L / 4 ? int.MaxValue : (int)upTo;
	}

	static LoadedZone Index( Zone zone )
	{
		var loaded = new LoadedZone { Zone = zone };
		foreach ( var (type, address) in zone.Loaded )
		{
			var assetName = zone.AssetName( type, address );
			if ( string.IsNullOrEmpty( assetName ) || assetName[0] == ',' ) continue;
			loaded.Assets.TryAdd( Key( type, assetName ), address );
		}
		return loaded;
	}

	/// <summary>
	/// Something read on a worker thread while the main thread gets on with the rest of a load. What reads must not touch
	/// the engine. Resources are loaded this way rather than with LoadAsync because the engine waits for one of those by
	/// running its queue of async work, which does nothing when the load was itself started from that queue: the load
	/// would never finish. An ordinary wait runs that queue too, in the middle of the load, so this one just watches
	/// for the end: it is some tens of milliseconds at most, where the main thread would have been reading anyway.
	/// </summary>
	internal sealed class SideRead
	{
		readonly Action _read;
		int _taken;
		volatile bool _done;
		Exception _error;

		public SideRead( Action read )
		{
			_read = read;
			_ = GameTask.RunInThreadAsync( Run );
		}

		void Run()
		{
			if ( Interlocked.Exchange( ref _taken, 1 ) != 0 ) return;
			try { _read(); }
			catch ( Exception e ) { _error = e; }
			finally { _done = true; }
		}

		/// <summary>Returns once it is read, reading it here if no worker has got to it. What went wrong, if anything did.</summary>
		public Exception Finish()
		{
			Run();
			while ( !_done ) { }
			return _error;
		}
	}

	/// <summary>Finds an asset by name, in the preferred zone or the zone that owns it.</summary>
	internal bool Find( XAssetType type, string name, out Zone zone, out uint address )
	{
		zone = null;
		address = 0;
		if ( string.IsNullOrEmpty( name ) ) return false;
		var key = Key( type, name );
		var loaded = ZoneWith( key );
		if ( loaded is null || !loaded.Assets.TryGetValue( key, out address ) ) return false;
		zone = loaded.Zone;
		return true;
	}

	/// <summary>
	/// The zone to read an asset from. A level being loaded comes first, then what every level shares. What only levels
	/// hold is read from one that is open and has it, and failing that from the level whose file has it nearest its start,
	/// read no further than the asset.
	/// </summary>
	LoadedZone ZoneWith( string key )
	{
		var preferred = PreferredZone;
		if ( preferred is not null && _contents.TryGetValue( preferred, out var contents ) && contents.ContainsKey( key ) ) return GetZone( preferred );
		if ( !_owners.TryGetValue( key, out var owner ) ) return null;
		if ( Array.IndexOf( SharedZones, owner ) >= 0 ) return GetZone( owner );

		lock ( _zoneLock )
		{
			CachedZone open = null;
			foreach ( var (zoneName, cached) in _zones )
			{
				if ( !cached.Zone.IsValueCreated || !_contents.TryGetValue( zoneName, out var held ) || !held.TryGetValue( key, out int ends ) || ends > cached.Covers ) continue;
				if ( open is null || cached.LastUse > open.LastUse ) open = cached;
			}
			if ( open is not null )
			{
				open.LastUse = ++_zoneClock;
				return open.Zone.Value;
			}
		}

		int need = int.MaxValue;
		foreach ( var (zoneName, held) in _contents )
			if ( _zoneSizes.ContainsKey( zoneName ) && held.TryGetValue( key, out int ends ) && ends < need ) (owner, need) = (zoneName, ends);
		return GetZone( owner, need );
	}

	internal bool Has( XAssetType type, string name ) => !string.IsNullOrEmpty( name ) && _owners.ContainsKey( Key( type, name ) );

	const string VisionFolder = "vision/", VisionEnding = ".vision";

	/// <summary>The text of a vision file, by its name without folder or ending, or nothing if there is none.</summary>
	internal string ReadVision( string name ) =>
		Find( XAssetType.RawFile, $"{VisionFolder}{name}{VisionEnding}", out var zone, out _ ) ? zone.ReadRawFile( $"{VisionFolder}{name}{VisionEnding}" ) : null;

	/// <summary>The names of every vision file there is, without folder or ending.</summary>
	internal IEnumerable<string> VisionNames()
	{
		var start = Key( XAssetType.RawFile, VisionFolder );
		return _owners.Keys.Where( k => k.StartsWith( start, StringComparison.Ordinal ) && k.EndsWith( VisionEnding, StringComparison.Ordinal ) )
			.Select( k => k[start.Length..^VisionEnding.Length] ).Order( StringComparer.Ordinal );
	}

	protected override void Shutdown() => Forget();

	/// <summary>
	/// Lets go of everything read from the game. The same mount is used again when the game is mounted again, and an asset
	/// that still had an owner from before would not be registered a second time.
	/// </summary>
	void Forget()
	{
		lock ( _zoneLock )
		{
			_zones.Clear();
			_zoneFiles.Clear();
		}
		StopReadingAhead();
		foreach ( var archive in _archives ) archive.Dispose();
		_archives.Clear();
		_files.Clear();
		_owners.Clear();
		_modelFolders.Clear();
		_contents.Clear();
		_zoneSizes.Clear();
		PreferredZone = null;

		_loopingSounds.Clear();
		_aliases.Clear();
		_aliasSounds.Clear();
		_sharedSounds.Clear();
		_vehicleSounds.Clear();
		_impacts = null;

		_materialData.Clear();
		_fallbackMaterial = null;

		_effects.Clear();
		_effectMaterials.Clear();
		_effectModels.Clear();
		_plateShatter = null;

		_destructibleScripts.Clear();
		_destructibles.Clear();
		_destructibleModels.Clear();
		_screens.Clear();
		_mended = null;
		_breakables.Clear();
		_shapes.Clear();
		_presets.Clear();

		_weaponData.Clear();
		_weaponTitles.Clear();
		_weaponInfo.Clear();
		_goggleAnims.Clear();
		_goggles = null;

		ForgetNpcs();
		ForgetWords();
		_sways.Clear();
		ForgetOwn();
	}
}
