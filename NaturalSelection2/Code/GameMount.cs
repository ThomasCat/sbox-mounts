using System;
using System.Collections.Concurrent;

namespace NS2;

/// <summary>
/// A mounting implementation for Natural Selection 2
/// </summary>
public class GameMount : BaseGameMount
{
	public override string Ident => "ns2";
	public override string Title => "Natural Selection 2";

	const long appId = 4920;

	public override long? SteamAppId => appId;

	internal readonly Dictionary<string, string[]> SoundBanks = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, SoundProject> soundProjects = new( StringComparer.OrdinalIgnoreCase );

	internal SoundProject.Event FindSoundEvent( string name )
	{
		int split = name?.IndexOf( ".fev/", StringComparison.OrdinalIgnoreCase ) ?? -1;
		if ( split < 0 ) return null;
		var project = name[..(split + 4)];
		if ( !soundProjects.TryGetValue( project, out var events ) )
		{
			if ( TryResolve( FileSystem, project, out var path ) )
				events = SoundProject.Read( ReadAllBytes( path ), path[..path.LastIndexOf( '/' )], SoundBanks );
			soundProjects[project] = events;
		}
		return events?.Events.GetValueOrDefault( name[(split + 5)..] );
	}

	internal Dictionary<string, Material> SkyMaterials { get; } = new( StringComparer.OrdinalIgnoreCase );
	internal ConcurrentDictionary<string, (string Key, string Path)[]> ShaderDefaults { get; } = new( StringComparer.OrdinalIgnoreCase );

	protected override void Shutdown()
	{
		ProjectedSpotLight.ClearCookies();
		SkyMaterials.Clear();
		SoundBanks.Clear();
		soundProjects.Clear();
		ShaderDefaults.Clear();
	}

	internal Color32[] InventoryIcons => field ??= Texture.Load( "mount://ns2/ns2/ui/inventory_icons.dds.vtex", false ).GetPixels();

	internal BaseFileSystem FileSystem { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( appId ) )
			return;

		FileSystem = context.GetFileSystem( appId );
		IsInstalled = FileSystem is not null;
	}

	internal Surface MaterialSurface( string relative )
	{
		if ( relative?.StartsWith( "ns2/", StringComparison.OrdinalIgnoreCase ) == true ) relative = relative[4..];
		var name = TryResolve( FileSystem, relative, out var path ) && GetByPath( $"mount://ns2/{path}.vmat" ) is MaterialLoader loader
			? loader.SurfaceName : "metal";
		return GameResource.Load<Surface>( SurfaceLoader.PathFor( name ) );
	}

	internal byte[] ReadAllBytes( string path )
	{
		using var stream = FileSystem.OpenRead( path );
		var bytes = new byte[checked((int)stream.Length)];
		stream.ReadExactly( bytes );
		return bytes;
	}

	private static readonly string[] Branches = ["ns2", "core"];

	/// <summary>Spark resolves content against ns2 first, then core.</summary>
	internal static bool TryResolve( BaseFileSystem fs, string relative, out string path )
	{
		if ( !string.IsNullOrWhiteSpace( relative ) )
		{
			foreach ( var branch in Branches )
			{
				path = $"{branch}/{relative}".Replace( '\\', '/' );
				if ( fs.FileExists( path ) ) return true;
			}
		}

		path = null;
		return false;
	}

	private static ResourceType GetFileType( string extension ) => extension.ToLowerInvariant() switch
	{
		".cinematic" => ResourceType.Binary,
		".model" => ResourceType.Model,
		".animation_graph" => ResourceType.AnimationGraph,
		".dds" => ResourceType.Texture,
		".material" => ResourceType.Material,
		".fsb" => ResourceType.Sound,
		".level" => ResourceType.Scene,
		_ => ResourceType.None
	};

	protected override Task Mount( MountContext context )
	{
		if ( FileSystem is null )
			return Task.CompletedTask;

		Skulk.RegisterSounds( context );
		Fade.RegisterSounds( context );
		Gorge.RegisterSounds( context );
		Lerk.RegisterSounds( context );
		Babbler.RegisterSounds( context );
		Hydra.RegisterSounds( context );
		Mac.RegisterSounds( context );
		foreach ( var cue in new[] { Mac.PainSound, Drifter.PainSound, Hydra.PainSound, Harvester.PainSound, Crag.PainSound, Hive.PainSound, Hive.DeathSound } )
			context.Add( ResourceType.GameResource, $"sounds/{cue}.sound", new SparkSoundLoader( cue, 0 ) );
		context.Add( ResourceType.GameResource, $"sounds/{Mac.PainSound}_impact.sound", new SparkSoundLoader( Mac.PainSound, 1 ) );
		Marine.RegisterRifleSounds( context );
		WeaponPrefab.Register( context );
		foreach ( var cue in new[] { Marine.PistolSound, "marine/rifle/reload", "marine/pistol/reload",
			"marine/rifle/draw", "marine/pistol/draw", "marine/axe/draw", "marine/shotgun/deploy",
			"marine/flamethrower/draw", "marine/flamethrower/attack_start", "marine/welder/deploy", "marine/grenades/draw",
			"marine/rifle/alt_swing", "marine/rifle/fire_grenade", "marine/rifle/explode", "marine/axe/attack",
			"marine/hmg/hmg_fire_loop_w0_0", "marine/hmg/hmg_fire_loop_end_w0", "marine/hmg/hmg_reload",
			"marine/flamethrower/attack_loop", "marine/flamethrower/attack_end", "marine/flamethrower/reload", "marine/welder/weld",
			"marine/shotgun/fire", "marine/shotgun/start_reload", "marine/shotgun/load_shell", "marine/shotgun/end_reload",
			"marine/grenade_launcher/reload_start", "marine/grenade_launcher/reload", "marine/grenade_launcher/reload_end",
			"marine/grenades/pin", "marine/grenades/throw", "marine/grenades/cluster/primary_explode", "marine/grenades/cluster/secondary_explode",
			"marine/grenades/pulse/explode", "marine/grenades/gas/explode", "marine/common/mine_drop", "marine/common/mine_explode",
			"marine/pistol/idle_spin", "marine/pistol/idle_gangster", "marine/common/sprint_start", "marine/common/sprint_tired",
			"marine/common/health", "marine/common/pickup_ammo", "marine/common/wound", "marine/common/wound_serious", "marine/common/spore_wound", "marine/common/death" } )
			context.Add( ResourceType.GameResource, $"sounds/{cue}.sound", new SparkSoundLoader( cue ) );
		context.Add( ResourceType.GameResource, $"sounds/{Drifter.ConstructSound}.sound", new SparkSoundLoader( Drifter.ConstructSound ) );
		context.Add( ResourceType.GameResource, "sounds/alien/common/regeneration_ability.sound", new SparkSoundLoader( "alien/common/regeneration_ability" ) );
		Exo.RegisterSounds( context );
		Onos.RegisterSounds( context );
		var npcModels = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
		{
			NpcPrefab.Register( context, "Skulk", Skulk.Configure ),
			NpcPrefab.Register( context, "Fade", Fade.Configure ),
			NpcPrefab.Register( context, "Gorge", Gorge.Configure ),
			NpcPrefab.Register( context, "Lerk", Lerk.Configure ),
			NpcPrefab.Register( context, "Drifter", Drifter.Configure, "ns2_drifter", painSound: Drifter.PainSound ),
			NpcPrefab.Register( context, "Harvester", Harvester.Configure, "ns2_harvester", painSound: Harvester.PainSound ),
			NpcPrefab.Register( context, "Hive", Hive.Configure, "ns2_hive", painSound: Hive.PainSound ),
			NpcPrefab.Register( context, "Crag", Crag.Configure, "ns2_crag", painSound: Crag.PainSound ),
			NpcPrefab.Register( context, "Marine", Marine.Configure, "ns2_marine", "marine", "male/male" ),
			NpcPrefab.Register( context, "Minigun Exo", ( root, renderer ) => Exo.Configure( root, renderer, false ), "ns2_exo", "marine", "exosuit/exosuit_mm" ),
			NpcPrefab.Register( context, "Railgun Exo", ( root, renderer ) => Exo.Configure( root, renderer, true ), "ns2_exo", "marine", "exosuit/exosuit_rr" ),
			NpcPrefab.Register( context, "Armory", Armory.Configure, "ns2_armory", "marine" ),
			NpcPrefab.Register( context, "MAC", Mac.Configure, "ns2_mac", "marine", painSound: Mac.PainSound ),
			NpcPrefab.Register( context, "Hydra", Hydra.Configure, "ns2_hydra", painSound: Hydra.PainSound ),
			NpcPrefab.Register( context, "Babbler", Babbler.Configure, "ns2_babbler" ),
			NpcPrefab.Register( context, "Onos", ( root, renderer ) => Onos.Configure( root, renderer, this ) )
		};
		foreach ( var path in FileSystem.FindFile( "", "*", true ) )
		{
			var resourceType = GetFileType( Path.GetExtension( path ) );

			if ( resourceType == ResourceType.Model )
			{
				context.Add( resourceType, path, new ModelLoader( path ) { IsNpc = npcModels.Contains( path ) } );
			}
			else if ( resourceType == ResourceType.AnimationGraph )
			{
				var model = Path.ChangeExtension( path, ".model" );
				if ( GetByPath( $"mount://{Ident}/{path}.ag" ) is null && FileSystem.FileExists( model ) )
					context.Add( resourceType, path, new AnimationGraphLoader( model, path ) );
			}
			else if ( resourceType == ResourceType.Binary )
			{
				context.Add( resourceType, path, new CinematicLoader( path ) );
			}
			else if ( resourceType == ResourceType.Texture )
			{
				context.Add( resourceType, path, new DdsTextureLoader( path ) );
			}
			else if ( resourceType == ResourceType.Material )
			{
				context.Add( resourceType, path, new MaterialLoader( path ) );
			}
			else if ( resourceType == ResourceType.Scene )
			{
				context.Add( resourceType, path, new MapLoader( path ) );
			}
			else if ( resourceType == ResourceType.Sound )
			{
				SoundBanks[path] = SoundBankLoader.AddSoundsFromBank( context, FileSystem, path );
			}
		}

		SurfaceLoader.Register( context );
		IsMounted = true;

		return Task.CompletedTask;
	}
}
