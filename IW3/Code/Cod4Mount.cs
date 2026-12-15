using IW3.Formats;
using System.Collections.Concurrent;
using System.Text;
using System.Threading;

namespace IW3;

/// <summary>
/// Call of Duty 4: Modern Warfare (Steam, PC). Images and sounds come from the .iwd archives in main/, and models,
/// materials and maps from the fastfiles in zone/.
/// </summary>
public sealed partial class Cod4Mount : BaseGameMount
{
	const long AppId = 7940;

	public override string Ident => "cod4";
	public override string Title => "Call of Duty 4: Modern Warfare";
	public override long? SteamAppId => AppId;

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
	internal string ModelPath( string name ) => $"xmodel/{_modelFolders.GetValueOrDefault( name ?? "", "common" )}/{SafeName( name )}";
	/// <summary>The assets of every zone.</summary>
	readonly Dictionary<string, HashSet<string>> _contents = new( StringComparer.OrdinalIgnoreCase );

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
		foreach ( var c in name.ToLowerInvariant() )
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

	static readonly string[] SharedZones = ["code_post_gfx_mp", "code_post_gfx", "common_mp", "common"];

	void MountZones( MountContext context, HashSet<string> registered )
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

		// zones shared by every level own their assets, then the others in name order
		var zones = _zoneFiles.Keys.OrderBy( z => { int i = Array.IndexOf( SharedZones, z ); return i < 0 ? SharedZones.Length : i; } )
			.ThenBy( z => z, StringComparer.Ordinal ).ToArray();

		var results = new List<(XAssetType Type, string Name)>[zones.Length];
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
					var list = new List<(XAssetType, string)>();
					foreach ( var (type, address) in zone.Loaded )
					{
						if ( type is XAssetType.RawFile or XAssetType.ClipMap or XAssetType.ClipMapPvs ) NoteProps( zone, type, address, zone.AssetName( type, address ) );
						if ( type is not (XAssetType.XModel or XAssetType.Material or XAssetType.Image or XAssetType.LoadedSound or XAssetType.GfxWorld
							or XAssetType.XAnim or XAssetType.Sound or XAssetType.Weapon or XAssetType.Localize or XAssetType.RawFile or XAssetType.Fx or XAssetType.PhysPreset) ) continue;
						var name = zone.AssetName( type, address );
						// of the raw files, only the levels' vision settings are looked up by name
						if ( type == XAssetType.RawFile && name?.StartsWith( "vision/", StringComparison.OrdinalIgnoreCase ) != true ) continue;
						if ( string.IsNullOrEmpty( name ) || name[0] == ',' ) continue;
						if ( type == XAssetType.Localize )
						{
							// only the names of weapons are wanted
							if ( name.StartsWith( "WEAPON_", StringComparison.Ordinal ) && zone.IsValid( zone.U32( address ) ) )
								_weaponTitles.TryAdd( name, zone.String( zone.U32( address ) ) );
							continue;
						}
						if ( type == XAssetType.Sound )
							foreach ( var sound in ZoneReader.ReadSoundAliases( zone, address ) )
								if ( sound.Loops ) _loopingSounds.TryAdd( sound.File, true );
						if ( type == XAssetType.GfxWorld ) probeCounts[i] = Math.Clamp( zone.I32( address + 228 ), 0, 256 );
						if ( type == XAssetType.Weapon ) _weaponData.TryAdd( name, ZoneReader.ReadWeapon( zone, address ) );
						NoteGoggles( zone, type, address, name );
						if ( type == XAssetType.Image && ZoneReader.ReadImage( zone, address ) is null ) continue;
						list.Add( (type, name) );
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
			var contents = _contents[zones[i]] = new HashSet<string>( StringComparer.Ordinal );
			foreach ( var (type, name) in results[i] )
			{
				var key = Key( type, name );
				contents.Add( key );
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
							// the room the credits roll in is a level to the game, but there is nothing in it to see or play
							if ( path.EndsWith( "/simplecredits" ) ) break;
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
	}

	Zone OpenZone( string name, string path )
	{
		using var stream = _fs.OpenRead( path );
		return Zone.Load( name, stream );
	}

	/// <summary>A loaded zone with its assets by name.</summary>
	internal sealed class LoadedZone
	{
		public Zone Zone;
		public Dictionary<string, uint> Assets = new( StringComparer.Ordinal );
	}

	const int ZoneCacheSize = 4;

	/// <summary>The zone multiplayer levels share, which also holds the weapons.</summary>
	internal const string MultiplayerZone = "common_mp", CampaignZone = "common";

	/// <summary>A zone in the cache, opened by whichever thread asks for it first while any others wait.</summary>
	sealed class CachedZone
	{
		public Lazy<LoadedZone> Zone;
		public long LastUse;
	}

	readonly Dictionary<string, CachedZone> _zones = new( StringComparer.OrdinalIgnoreCase );
	readonly object _zoneLock = new();
	long _zoneClock;

	/// <summary>The zone a map being loaded reads from, tried before an asset's usual owner.</summary>
	internal volatile string PreferredZone;

	/// <summary>A zone by name, opened if it isn't already. Can be called from any thread: different zones open side by side.</summary>
	internal LoadedZone GetZone( string name )
	{
		CachedZone cached;
		lock ( _zoneLock )
		{
			if ( !_zones.TryGetValue( name, out cached ) )
			{
				if ( !_zoneFiles.TryGetValue( name, out var path ) ) return null;
				cached = CacheZone( name, () => Index( OpenZone( name, path ) ) );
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
	CachedZone CacheZone( string name, Func<LoadedZone> open )
	{
		while ( _zones.Count >= ZoneCacheSize )
			_zones.Remove( _zones.MinBy( z => z.Value.LastUse ).Key );
		return _zones[name] = new CachedZone { Zone = new Lazy<LoadedZone>( open ), LastUse = ++_zoneClock };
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

		string zoneName = null;
		var preferred = PreferredZone;
		if ( preferred is not null && _contents.TryGetValue( preferred, out var contents ) && contents.Contains( key ) ) zoneName = preferred;
		else if ( !_owners.TryGetValue( key, out zoneName ) ) return false;

		var loaded = GetZone( zoneName );
		if ( loaded is null || !loaded.Assets.TryGetValue( key, out address ) ) return false;
		zone = loaded.Zone;
		return true;
	}

	internal bool Has( XAssetType type, string name ) => !string.IsNullOrEmpty( name ) && _owners.ContainsKey( Key( type, name ) );

	const string VisionFolder = "vision/", VisionEnding = ".vision";

	/// <summary>The text of a vision file, by its name without folder or ending, or nothing if there is none.</summary>
	internal string ReadVision( string name ) =>
		Find( XAssetType.RawFile, $"{VisionFolder}{name}{VisionEnding}", out var zone, out _ ) ? ZoneReader.ReadRawFile( zone, $"{VisionFolder}{name}{VisionEnding}" ) : null;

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
		PreferredZone = null;

		_loopingSounds.Clear();
		_aliases.Clear();
		_aliasSounds.Clear();
		_impacts = null;

		_materialData.Clear();
		_fallbackMaterial = null;

		_effects.Clear();
		_effectMaterials.Clear();
		_effectModels.Clear();
		_plateShatter = null;

		_destructibleScripts.Clear();
		_destructibles.Clear();
		_breakables.Clear();
		_shapes.Clear();
		_presets.Clear();

		_weaponData.Clear();
		_weaponTitles.Clear();
		_weaponInfo.Clear();
		_goggleAnims.Clear();
		_goggles = null;
	}
}
