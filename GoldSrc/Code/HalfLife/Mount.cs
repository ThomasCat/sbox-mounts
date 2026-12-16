using GoldSrc.Bsp;
using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc;

public partial class HalfLifeMount : GameMount
{
	public override string Ident => "hl1";
	public override string Title => "Half-Life";
	public override long AppId => 70;
	public override IReadOnlyList<string> GameDirs => ["valve_hd", "valve"];

	// Half-Life supplies rendered map thumbnails.
	internal override bool UseOverviewThumbnails => false;
	internal override BspSceneLoader CreateMapLoader( string path ) => new CampaignMapLoader( path );
	internal const string PushboxSample = "debris/pushbox";
	internal override string PushableSlideSample => PushboxSample;
	internal override IReadOnlyList<string> CdTracks => Soundtrack;
	internal override IReadOnlyList<string> SpeakerPresets => ChapterAnnouncements;
	internal static readonly IReadOnlyList<string> ChapterAnnouncements = ["C1A0_", "C1A1_", "C1A2_", "C1A3_", "C1A4_",
		"C2A1_", "C2A2_", "C2A3_", "C2A4_", "C2A5_", "C3A1_", "C3A2_"];

	internal static readonly IReadOnlyList<string> Soundtrack = [null, null, "Half-Life01", "Prospero01", "Half-Life12", "Half-Life07",
		"Half-Life10", "Suspense01", "Suspense03", "Half-Life09", "Half-Life02", "Half-Life13", "Half-Life04",
		"Half-Life15", "Half-Life14", "Half-Life16", "Suspense02", "Half-Life03", "Half-Life08", "Prospero02",
		"Half-Life05", "Prospero04", "Half-Life11", "Half-Life06", "Prospero03", "Half-Life17", "Prospero05",
		"Suspense05", "Suspense07"];

	internal override bool UseModelHull( string path ) =>
		System.IO.Path.GetFileName( path ).ToLowerInvariant() is "shell.mdl" or "shotgunshell.mdl" or "w_grenade.mdl";

	internal override bool BuildRagdoll( string path, ModelBuilder builder, Mdl.Bone[] bones, Transform[] poses ) =>
		NpcRagdoll.Build( path.Replace( '\\', '/' ), builder, bones, poses, GetSurface( 'F' ) );

	internal override void ApplySoundCaptions( SoundFile sound, string path ) => VoiceCaptions.Apply( sound, path );

	internal override INpcRegistry CreateNpcRegistry() => new NpcRegistry();

	internal override void ConfigurePlayerStarts( List<SpawnPoint> starts )
	{
		var campaign = starts.FirstOrDefault( x => x.GameObject.Name == "info_player_start" );
		var multiplayerClass = starts.Any( x => x.GameObject.Name == "info_player_deathmatch" ) ? "info_player_deathmatch" : "info_player_coop";
		var multiplayer = starts.Where( x => x.GameObject.Name == multiplayerClass ).ToList();
		if ( multiplayer.Count == 0 && !campaign.IsValid() ) return;
		foreach ( var start in starts )
			if ( start != campaign && start.GameObject.Name != multiplayerClass ) start.Destroy();

		if ( !campaign.IsValid() || multiplayer.Count == 0 ) return;
		var selector = campaign.GameObject.AddComponent<PlayerStarts>( false );
		selector.Campaign = campaign;
		selector.Multiplayer = multiplayer;
		selector.Enabled = true;
	}

	internal override void ConfigureWater( GameObject world ) => world.AddComponent<UnderwaterBreathing>();

	internal override void ShowExplosionBurst( Vector3 origin ) => ExplosionParticles.Spawn( origin, null, this );

	internal override void ConfigureLadder( GameObject ladder ) => ladder.AddComponent<HalfLifeLadder>();

	internal override void MountGameEntities( MountContext context, GameplayModels models )
	{
		MountWeapons( context, models );
		context.Add( ResourceType.GameResource, Rifle.GrenadeAmmoPath, new AmmoLoader( "AR grenades", 10 ) );
		MountAmmoPickups( context, models );
		MountSuitItems( context, models );
		XenSceneryPrefab.Register( context, models );
	}

	internal override MapEntity CreateVolumeEntity( Entity entity, BBox bounds, BspFile bsp ) =>
		entity.ClassName switch
		{
			"env_bubbles" => BubbleVolume.Create( entity, bounds ),
			"game_zone_player" => PlayerZone.Create( entity, bsp ),
			"func_vehiclecontrols" => VehicleControls.Create( entity, bounds ),
			"func_tankcontrols" => TurretControls.Create( entity, bounds ),
			"func_mortar_field" => MortarField.Create( entity, bounds ),
			_ => null
		};

	internal override MapEntity CreateBrushEntity( MapBuilder map, GameObject brush, Entity entity ) =>
		entity.ClassName switch
		{
			"func_healthcharger" or "func_recharge" => WallCharger.Create( map, brush, entity.ClassName == "func_recharge" ),
			"func_vehicle" => BrushVehicle.Create( this, brush, entity ),
			"func_guntarget" => GunTarget.Create( brush, entity ),
			"func_tank" or "func_tankrocket" or "func_tankmortar" or "func_tanklaser" => BrushTurret.Create( map, brush, entity ),
			_ => null
		};

	private MapEntity CreateMapProjectile( Entity entity )
	{
		var point = MapBuilder.CreatePoint( entity );
		point.NetworkMode = NetworkMode.Object;
		var angles = entity.Angles;
		switch ( entity.ClassName )
		{
			case "grenade":
				return MapGrenade.Create( this, point, entity );
			case "hornet":
				var hornet = point.AddComponent<Hornet>();
				hornet.ModelPath = Hornet.ModelAsset;
				hornet.Velocity = entity.GetVector3( "velocity" );
				hornet.DamageTag = hornet.HitTag;
				hornet.PrepareLaunch();
				break;
			case "rpg_rocket":
				var rpg = point.AddComponent<PlayerRocket>();
				rpg.ModelPath = PlayerRocket.ModelAsset;
				rpg.Damage = PlayerRocket.BaseDamage;
				rpg.PrepareLaunch();
				point.WorldRotation = Rotation.From( -angles.pitch, angles.yaw, angles.roll );
				break;
			case "hvr_rocket":
				var hvr = point.AddComponent<HelicopterRocket>();
				if ( FindMountPath( "models/hvr.mdl" ) is { } model ) hvr.ModelPath = $"mount://{Ident}/{model}.vmdl";
				hvr.Velocity = entity.GetVector3( "velocity" );
				hvr.Damage = HelicopterRocket.BlastDamage;
				point.WorldRotation = Rotation.From( -angles.pitch, angles.yaw, angles.roll );
				break;
			case "crossbow_bolt":
				var bolt = point.AddComponent<CrossbowBolt>();
				bolt.ModelPath = CrossbowBolt.ModelAsset;
				bolt.Damage = Crossbow.BoltDamage;
				bolt.RollSpeed = entity.GetVector3( "avelocity" ).z;
				bolt.Velocity = entity.GetVector3( "velocity" );
				break;
		}
		return point.AddComponent<Relay>();
	}

	internal override MapEntity CreatePointEntity( Entity entity )
	{
		if ( entity.ClassName is "grenade" or "hornet" or "rpg_rocket" or "hvr_rocket" or "crossbow_bolt" ) return CreateMapProjectile( entity );
		// Their owning systems configure these at runtime. Direct BSP placements stay dormant.
		if ( entity.ClassName is "beam" or "bodyque" or "testhull" or "xen_hull" or "xen_ttrigger" or "monster_mortar" )
			return MapBuilder.CreatePoint( entity ).AddComponent<MapPoint>();
		if ( entity.ClassName == "laser_spot" ) return MapBuilder.CreatePoint( entity ).AddComponent<LaserSpot>();
		if ( entity.ClassName == "garg_stomp" )
		{
			var go = MapBuilder.CreatePoint( entity );
			go.NetworkMode = NetworkMode.Object;
			var wave = go.AddComponent<StompWave>();
			var distance = entity.GetFloat( "scale" );
			wave.TravelDistance = distance;
			wave.End = entity.Origin + entity.GetVector3( "movedir" ) * distance;
			wave.Speed = entity.GetFloat( "speed" );
			return wave;
		}
		if ( entity.ClassName == "streak_spiral" )
		{
			var spiral = MapBuilder.CreatePoint( entity ).AddComponent<StreakSpiral>();
			spiral.Height = entity.GetFloat( "dmg" );
			spiral.Radius = entity.GetFloat( "scale" );
			spiral.Duration = entity.GetFloat( "speed" );
			spiral.Elapsed = entity.GetFloat( "health" );
			return spiral;
		}
		if ( entity.ClassName is "env_shooter" or "gibshooter" ) return GibShooter.Create( this, entity );
		if ( entity.ClassName == "monster_tripmine" ) return PlacedCharge.CreateMapMine( entity );
		if ( entity.ClassName == "monster_satchel" )
		{
			var point = MapBuilder.CreatePoint( entity );
			point.NetworkMode = NetworkMode.Object;
			return PlacedCharge.AddSatchel( point );
		}
		if ( entity.ClassName == "monster_flyer_flock" ) return BoidFlock.Create( entity );
		if ( entity.ClassName == "monster_grunt_repel" ) return MapBuilder.CreatePoint( entity ).AddComponent<GruntRepel>();
		if ( entity.ClassName == "monster_tentaclemaw" ) return TentacleMaw.Create( this, entity );
		if ( entity.ClassName == "env_blood" ) return BloodEmitter.Create( entity );
		if ( entity.ClassName is "node_viewer" or "node_viewer_human" or "node_viewer_large" or "node_viewer_fly" )
			return NodeViewer.Create( entity );
		if ( entity.ClassName == "test_effect" )
		{
			var go = MapBuilder.CreatePoint( entity );
			go.NetworkMode = NetworkMode.Object;
			return go.AddComponent<TestEffect>();
		}
		if ( entity.ClassName == "cine_blood" )
		{
			var go = MapBuilder.CreatePoint( entity );
			go.NetworkMode = NetworkMode.Object;
			return go.AddComponent<CinematicBlood>();
		}
		if ( entity.ClassName == "env_smoker" ) return SmokeEmitter.Create( entity );
		if ( entity.ClassName == "cycler_sprite" ) return SpriteCycler.Create( this, entity );
		if ( entity.ClassName is "cycler" or "cycler_prdroid" ) return ModelCycler.Create( this, entity );
		if ( entity.ClassName.StartsWith( "monster_cine", System.StringComparison.Ordinal ) )
			return CinematicActor.Create( this, entity );
		if ( entity.ClassName == "cycler_wreckage" ) return SmokingWreckage.Create( this, entity );
		if ( entity.ClassName == "game_end" )
		{
			var go = MapBuilder.CreatePoint( entity );
			go.NetworkMode = NetworkMode.Object;
			return go.AddComponent<GameEnd>();
		}
		if ( entity.ClassName == "game_score" )
		{
			var go = MapBuilder.CreatePoint( entity );
			go.NetworkMode = NetworkMode.Object;
			var rule = go.AddComponent<GameScore>();
			rule.Points = entity.GetInt( "points" );
			rule.AllowNegative = (entity.SpawnFlags & 1) != 0;
			rule.AwardToTeam = (entity.SpawnFlags & 2) != 0;
			return rule;
		}
		if ( entity.ClassName == "game_player_equip" ) return PlayerEquip.Create( this, entity );
		if ( entity.ClassName == "game_player_hurt" )
		{
			var hurt = MapBuilder.CreatePoint( entity ).AddComponent<PlayerHurt>();
			hurt.Damage = entity.GetFloat( "dmg" );
			hurt.FireOnce = (entity.SpawnFlags & 1) != 0;
			hurt.OutputDelay = entity.GetFloat( "delay" );
			hurt.OutputKillTarget = entity.GetString( "killtarget" );
			return hurt;
		}
		if ( entity.ClassName == "game_team_master" ) return TeamMaster.Create( entity );
		if ( entity.ClassName == "game_player_team" )
		{
			var rule = MapBuilder.CreatePoint( entity ).AddComponent<PlayerTeam>();
			rule.FireOnce = (entity.SpawnFlags & 1) != 0;
			return rule;
		}
		if ( entity.ClassName == "game_team_set" )
		{
			var setter = MapBuilder.CreatePoint( entity ).AddComponent<CounterSetter>();
			setter.Value = (entity.SpawnFlags & 2) != 0 ? -1 : 0;
			setter.FireOnce = (entity.SpawnFlags & 1) != 0;
			setter.UsesTargetOutput = true;
			setter.OutputUse = UseType.Set;
			return setter;
		}
		if ( entity.ClassName == "game_text" ) return GameText.Create( entity );
		if ( entity.ClassName == "info_bigmomma" ) return GonarchNode.Create( entity );
		if ( entity.ClassName == "xen_plantlight" ) return XenPlantLight.Create( this, entity );
		if ( entity.ClassName == "player_weaponstrip" ) return MapBuilder.CreatePoint( entity ).AddComponent<WeaponStrip>();
		if ( entity.ClassName is "env_beverage" or "item_sodacan" )
		{
			var canPath = FindMountPath( "models/can.mdl" );
			if ( canPath is null || Model.Load( $"mount://{Ident}/{canPath}.vmdl" ) is not { IsError: false } model ) return null;
			var point = MapBuilder.CreatePoint( entity );
			var skin = entity.GetInt( "skin" );
			if ( entity.ClassName == "item_sodacan" ) return SodaCan.Create( point, model, skin );
			var dispenser = point.AddComponent<BeverageDispenser>();
			dispenser.CanModel = model;
			dispenser.Skin = skin;
			var stock = entity.GetFloat( "health" );
			dispenser.Stock = stock == 0 ? 10 : stock;
			return dispenser;
		}
		if ( !entity.ClassName.StartsWith( "xen_", System.StringComparison.Ordinal ) ) return null;
		var path = $"mount://{Ident}/entities/scenery/{entity.ClassName}.prefab";
		if ( GetByPath( path ) is not XenSceneryPrefab || PrefabFile.Load( path ) is not { } prefab ) return null;
		var plant = GameObject.Clone( prefab, new Transform( entity.Origin ), startEnabled: false );
		plant.Name = MapBuilder.EntityName( entity );
		var scenery = plant.GetComponent<XenScenery>( true );
		if ( !scenery.IsValid() || !scenery.Renderer.IsValid() )
		{
			plant.Destroy();
			return null;
		}
		scenery.SynchronizedHair = entity.ClassName == "xen_hair" && (entity.SpawnFlags & 1) != 0;
		scenery.Renderer.LocalRotation = entity.Rotation;
		// GoldSrc rotates the leg offsets but keeps each collision box world-aligned.
		foreach ( var box in plant.GetComponents<BoxCollider>( true ) )
			box.Center = entity.Rotation * box.Center.WithZ( 0 ) + Vector3.Up * box.Center.z;
		plant.Enabled = true;
		return scenery;
	}

	private static void MountSuitItems( MountContext context, GameplayModels models )
	{
		(string ClassName, string Title, string Model)[] pickups =
		[
			("item_healthkit", "Health Kit", "w_medkit"),
			("item_airtank", "Air Tank", "w_oxygen"),
			("item_antidote", "Antidote", "w_antidote"),
			("item_security", "Security Card", "w_security"),
			("item_battery", "HEV Battery", "w_battery"),
			("item_suit", "HEV Suit", "w_suit"),
			("item_longjump", "Long Jump Module", "w_longjump"),
		];
		foreach ( var (className, title, model) in pickups )
		foreach ( var variant in models.Variants( $"models/{model}.mdl" ) )
		{
			var loader = new SuitItemLoader( className, variant.Title( title ), variant.Path );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/items/{variant.Name( className )}.prefab", loader );
		}
	}

	private static void MountAmmoPickups( MountContext context, GameplayModels models )
	{
		(string ClassName, string Title, string Model, string Pool, int Amount)[] pickups =
		[
			("ammo_9mmclip", "9mm Pistol Magazine", "w_9mmclip", "9mm", 17),
			("ammo_9mmar", "MP5 Magazine", "w_9mmarclip", "9mm", 50),
			("ammo_9mmbox", "9mm Ammo Box", "w_chainammo", "9mm", 200),
			("ammo_argrenades", "MP5 Grenades", "w_argrenade", "argrenades", 2),
			("ammo_buckshot", "Shotgun Shells", "w_shotbox", "buckshot", 12),
			("ammo_357", ".357 Rounds", "w_357ammobox", "357", 6),
			("ammo_gaussclip", "Uranium", "w_gaussammo", "uranium", 20),
			("ammo_egonclip", "Uranium Box", "w_chainammo", "uranium", 20),
			("ammo_crossbow", "Crossbow Bolts", "w_crossbow_clip", "bolts", 5),
			("ammo_rpgclip", "RPG Rocket", "w_rpgammo", "rockets", 1),
		];
		foreach ( var (className, title, model, pool, amount) in pickups )
		foreach ( var variant in models.Variants( $"models/{model}.mdl" ) )
		{
			var loader = new AmmoPickupLoader( variant.Title( title ), variant.Path, pool, amount, className == "ammo_rpgclip" ? 1 : 0 );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/items/{variant.Name( className )}.prefab", loader );
		}
	}
}
