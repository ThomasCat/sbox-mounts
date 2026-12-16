using System;

namespace GoldSrc;

internal interface INpcRegistry
{
	Func<int, char> HitgroupMaterial( string relativePath );
	void Mount( MountContext context, GameplayModels models );
}

/// <summary>
/// Shared resource registration for GoldSrc games.
/// </summary>
public abstract partial class GameMount : BaseGameMount
{
	public abstract long AppId { get; }

	public override long? SteamAppId => AppId;

	public abstract IReadOnlyList<string> GameDirs { get; }
	internal virtual Maps.UseType ConfigureRelay( Maps.Relay relay, Bsp.Entity entity ) => entity.GetInt( "triggerstate" ) switch
	{
		0 => Maps.UseType.Off,
		2 => Maps.UseType.Toggle,
		_ => Maps.UseType.On
	};

	internal virtual bool UseOverviewThumbnails => true;
	internal virtual Maps.BspSceneLoader CreateMapLoader( string path ) => new Maps.MapLoader( path );
	internal virtual string PushableSlideSample => null;
	internal virtual IReadOnlyList<string> CdTracks => [];
	internal virtual IReadOnlyList<string> SpeakerPresets => [];
	internal virtual bool UseModelHull( string path ) => false;
	internal virtual bool BuildRagdoll( string path, ModelBuilder builder, Mdl.Bone[] bones, Transform[] poses ) => false;
	internal virtual INpcRegistry CreateNpcRegistry() => null;
	internal virtual HashSet<string> GetWeaponViewModels() => null;
	internal virtual void MountGameEntities( MountContext context, GameplayModels models ) { }
	internal virtual string BreakableDropPath( int index ) => null;
	internal virtual void ApplySoundCaptions( SoundFile sound, string path ) { }
	internal virtual bool TrySpawnPointEntity( Maps.MapBuilder map, Bsp.BspFile bsp, Bsp.Entity entity ) => false;
	internal virtual Maps.MapEntity CreateVolumeEntity( Bsp.Entity entity, BBox bounds, Bsp.BspFile bsp ) => null;
	internal virtual Maps.MapEntity CreateBrushEntity( Maps.MapBuilder map, GameObject brush, Bsp.Entity entity ) => null;
	internal virtual Maps.MapEntity CreatePointEntity( Bsp.Entity entity ) => null;
	internal virtual void ConfigurePush( Maps.PushTrigger trigger ) { }
	internal virtual void ShowExplosionBurst( Vector3 origin ) { }
	internal virtual void ConfigureLadder( GameObject ladder ) { }
	internal virtual void ConfigureWater( GameObject world ) { }
	internal virtual void ConfigurePlayerStarts( List<SpawnPoint> starts ) { }
	internal virtual bool IsPlayerStart( string name ) => false;

	internal BaseFileSystem FileSystem { get; private set; }

	NpcAudio _npcAudio;
	internal NpcAudio NpcAudio => IsMounted ? _npcAudio ??= new( this ) : GoldSrc.NpcAudio.Empty;

	protected override void Shutdown()
	{
		_indexedSpriteFrames.Clear();
		_trailMaterials.Clear();
		_indexedSprites.Clear();
		_npcAudio = null;
		base.Shutdown();
	}

	internal virtual string ReadText( string path ) => FileSystem.ReadAllText( path );
	internal virtual bool HasContent( string path ) => FileSystem.FileExists( path );
	internal virtual byte[] ReadContent( string path ) => FileSystem.ReadAllBytes( path ).ToArray();

	private readonly Dictionary<string, Wad> wads = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Every WAD3 found in the mounted game directories, keyed by file name without extension.
	/// Maps reference these by name in their worldspawn "wad" key.
	/// </summary>
	public IReadOnlyDictionary<string, Wad> Wads => wads;

	/// <summary>
	/// Resolve a game relative path (like "gfx/env/desertup.tga") against the mounted game
	/// directories, in priority order, so HD content wins over the base game.
	/// </summary>
	public string FindFile( string relativePath )
	{
		if ( FileSystem is null || GameDirs is null )
			return null;

		foreach ( var dir in GameDirs )
		{
			var fullPath = Path.Combine( dir, relativePath ).Replace( '\\', '/' );
			if ( HasContent( fullPath ) )
				return fullPath;
		}

		return FindFallbackFile( relativePath );
	}

	protected virtual string FindFallbackFile( string relativePath ) => null;

	/// <summary>
	/// Resolve the game-relative path for building "mount://" resource paths.
	/// </summary>
	public string FindMountPath( string relativePath ) => FindFile( relativePath );

	protected override void Initialize( InitializeContext context )
	{
		FileSystem = context.GetFileSystem( AppId );
		IsInstalled = FileSystem is not null;
	}

	protected override Task Mount( MountContext context )
	{
		if ( FileSystem is null || GameDirs is null || GameDirs.Count == 0 )
			return Task.CompletedTask;

		wads.Clear();
		_sprites.Clear();
		var registry = CreateNpcRegistry();
		var viewModels = GetWeaponViewModels();
		var gameplayModels = registry is not null || viewModels is not null ? new GameplayModels() : null;
		var dirs = GameDirs;
		foreach ( var dir in dirs )
		{
			if ( !FileSystem.DirectoryExists( dir ) )
				continue;

			foreach ( var relativePath in FileSystem.FindFile( dir, "*.*", true ) )
			{
				var fullPath = Path.Combine( dir, relativePath );
				var ext = Path.GetExtension( fullPath )?.ToLowerInvariant();
				if ( string.IsNullOrEmpty( ext ) )
					continue;

				var path = fullPath.Replace( '\\', '/' );

				if ( ext == ".wad" )
				{
					try
					{
						var wad = new Wad();
						wad.LoadWadFile( FileSystem, fullPath );
						var wadName = Path.GetFileNameWithoutExtension( path );

						wads.TryAdd( wadName, wad );

						foreach ( var lump in wad.Lumps )
						{
							if ( lump.Type != 67 ) continue;

							var texture = new WadTextureLoader( wad, lump.Name, wadName.Equals( "decals", System.StringComparison.OrdinalIgnoreCase ) );
							context.Add( ResourceType.Texture, $"{dir}/textures/{wadName}/{lump.Name}", texture );
							context.Add( ResourceType.Material, $"{dir}/materials/{wadName}/{lump.Name}", new MaterialLoader( texture.Path, lump.Name ) );
						}
					}
					catch ( System.Exception ex )
					{
						Log.Trace( $"Failed to load WAD {fullPath}: {ex.Message}" );
					}

					continue;
				}

				if ( ext == ".mdl" )
				{
					using var stream = FileSystem.OpenRead( fullPath );
					using var reader = new BinaryReader( stream );

					if ( reader.BaseStream.Length < 244 || reader.ReadInt32() != 0x54534449 || reader.ReadInt32() != 10 )
						continue;

					stream.Seek( 204, SeekOrigin.Begin );
					if ( reader.ReadInt32() <= 0 )
						continue;

					var modelPath = relativePath.Replace( '\\', '/' );
					var hitgroupMaterial = registry?.HitgroupMaterial( modelPath );
					var animated = hitgroupMaterial is not null || viewModels?.Contains( modelPath ) == true;
					context.Add( ResourceType.Model, path, new ModelLoader( fullPath, animated, hitgroupMaterial ) );
					gameplayModels?.Add( modelPath, path, dir == dirs[^1] );
				}
				else if ( ext == ".wav" )
				{
					context.Add( ResourceType.Sound, path, new WavSoundLoader( fullPath ) );
				}
				else if ( ext == ".mp3" && relativePath.Replace( '\\', '/' ).StartsWith( "media/", StringComparison.OrdinalIgnoreCase ) )
				{
					context.Add( ResourceType.Sound, path, new MusicLoader( fullPath ) );
				}
				else if ( ext == ".spr" )
				{
					MountSprite( context, path );
				}
				else if ( ext == ".bsp" )
				{
					context.Add( ResourceType.Scene, path, CreateMapLoader( fullPath ) );
				}
			}
		}

		MountSurfaces( context );
		MountDecals( context );
		registry?.Mount( context, gameplayModels );
		MountGameEntities( context, gameplayModels );

		IsMounted = true;
		return Task.CompletedTask;
	}
}

public class CounterStrikeMount : GameMount
{
	internal override GoldSrcSurfaceProfile SurfaceProfile => GoldSrcSurfaceProfile.CounterStrike;
	internal override bool IsPlayerStart( string name ) => name == "info_vip_start";
	public override string Ident => "cstrike";
	public override string Title => "Counter-Strike";
	public override long AppId => 10;
	public override IReadOnlyList<string> GameDirs => ["cstrike_hd", "cstrike"];
}

public class ConditionZeroMount : CounterStrikeMount
{
	public override string Ident => "czero";
	public override string Title => "Counter-Strike: Condition Zero";
	public override long AppId => 80;
	public override IReadOnlyList<string> GameDirs => ["czero_hd", "czero"];
}

public class RicochetMount : GameMount
{
	internal override void ConfigurePush( Maps.PushTrigger trigger ) => trigger.ScaleByTickRate = true;
	public override string Ident => "ricochet";
	public override string Title => "Ricochet";
	public override long AppId => 60;
	public override IReadOnlyList<string> GameDirs => ["ricochet_hd", "ricochet"];
}

public class TeamFortressClassicMount : GameMount
{
	internal override GoldSrcSurfaceProfile SurfaceProfile => GoldSrcSurfaceProfile.TeamFortressClassic;
	internal override bool IsPlayerStart( string name ) => name is "info_player_teamspawn" or "i_p_t";
	public override string Ident => "tfc";
	public override string Title => "Team Fortress Classic";
	public override long AppId => 20;
	public override IReadOnlyList<string> GameDirs => ["tfc_hd", "tfc"];
}

public class DeathmatchClassicMount : GameMount
{
	internal override GoldSrcSurfaceProfile SurfaceProfile => GoldSrcSurfaceProfile.DeathmatchClassic;
	internal override void ConfigurePush( Maps.PushTrigger trigger )
	{
		trigger.PlayersOnly = true;
		trigger.ScaleByTickRate = true;
	}

	public override string Ident => "dmc";
	public override string Title => "Deathmatch Classic";
	public override long AppId => 40;
	public override IReadOnlyList<string> GameDirs => ["dmc_hd", "dmc"];
}

public class DayOfDefeatMount : GameMount
{
	internal override GoldSrcSurfaceProfile SurfaceProfile => GoldSrcSurfaceProfile.DayOfDefeat;
	internal override bool IsPlayerStart( string name ) => name is "info_player_allies" or "info_player_axis" or "info_initial_player_allies" or "info_initial_player_axis";
	public override string Ident => "dod";
	public override string Title => "Day of Defeat";
	public override long AppId => 30;
	public override IReadOnlyList<string> GameDirs => ["dod_hd", "dod"];
}

public partial class CryOfFearMount : GameMount
{
	internal override bool IsPlayerStart( string name ) => name is "cof_coop_spawn1" or "cof_coop_spawn2" or "cof_coop_spawn3" or "cof_coop_spawn4";
	public override string Ident => "cof";
	public override string Title => "Cry of Fear";
	public override long AppId => 223710;
	public override IReadOnlyList<string> GameDirs => ["cryoffear"];
}
