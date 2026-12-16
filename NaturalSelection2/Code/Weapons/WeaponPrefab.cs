using System;

namespace NS2;

internal sealed class WeaponPrefab( WeaponKind kind ) : ResourceLoader<GameMount>
{
	internal const string GrenadeGraph = "ns2/models/marine/grenades/grenade_view.animation_graph";

	internal static void Register( MountContext context )
	{
		foreach ( var kind in System.Enum.GetValues<WeaponKind>() )
		{
			var loader = new WeaponPrefab( kind );
			loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, $"entities/weapons/{kind.ToString().ToLowerInvariant()}.prefab", loader );
		}
	}

	enum Bucket { Melee, Sidearm, Primary, Shotgun, Explosive, Equipment }

	record Stats( string Title, string Hold, Bucket Slot, int IconRow, float Delay, float Damage, string Attack,
		int Clip = 0, int Clips = 4, float Spread = 0, string ReloadSound = null, string Model = null, int Count = 0 )
	{
		public int Reserve => Clip > 0 ? Clip * Clips : Count;
	}

	Stats Data => field ??= kind switch
	{
		WeaponKind.Rifle => new( "Rifle", "rifle", Bucket.Primary, 1, 0.1f, 10, "rifle/fire_loop_1_upgrade_0",
			50, Spread: 2.8f, ReloadSound: "rifle/reload" ),
		WeaponKind.Pistol => new( "Pistol", "pistol", Bucket.Sidearm, 3, 0.1f, 20, "pistol/fire",
			10, Spread: 0.4f, ReloadSound: "pistol/reload" ),
		WeaponKind.Axe => new( "Axe", "melee", Bucket.Melee, 4, 0.5f, 27.5f, "axe/attack" ),
		WeaponKind.Shotgun => new( "Shotgun", "shotgun", Bucket.Shotgun, 5, 0.85f, 10, "shotgun/fire",
			6, Spread: 6.45f, ReloadSound: "shotgun/start_reload" ),
		WeaponKind.Hmg => new( "Heavy Machine Gun", "rifle", Bucket.Primary, 50, 1f / 15, 7, "hmg/hmg_fire_loop_w0_0",
			100, Spread: 3.2f, ReloadSound: "hmg/hmg_reload" ),
		WeaponKind.Flamethrower => new( "Flamethrower", "rifle", Bucket.Primary, 6, 0.1f, 9, "flamethrower/attack_loop",
			50, ReloadSound: "flamethrower/reload" ),
		WeaponKind.Welder => new( "Welder", "pistol", Bucket.Equipment, 9, 0.2f, 30, "welder/weld" ),
		WeaponKind.GrenadeLauncher => new( "Grenade Launcher", "rifle", Bucket.Explosive, 2, 0.75f, 65, "rifle/fire_grenade",
			4, 7, ReloadSound: "grenade_launcher/reload_start" ),
		WeaponKind.Cluster => Grenade( "Cluster", "cluster", 42, 72 ),
		WeaponKind.Pulse => Grenade( "Pulse", "pulse", 44, 15 ),
		WeaponKind.Gas => Grenade( "Gas", "nerve", 43, 50 ),
		WeaponKind.Mine => new( "Mines", "grenade", Bucket.Explosive, 8, 0.7f, 130, "common/mine_drop", Count: 1 ),
		_ => throw new ArgumentOutOfRangeException( nameof( kind ) )
	};

	static Stats Grenade( string title, string model, int row, float damage ) =>
		new( $"{title} Grenade", "grenade", Bucket.Explosive, row, 1, damage, "grenades/throw", Model: $"grenades/gr_{model}", Count: 1 );

	string ModelPath => Data.Model ?? $"{Name}/{Name}";
	string World => kind == WeaponKind.Mine ? "mount://ns2/ns2/models/marine/mine/mine_pile.model.vmdl" : $"mount://ns2/ns2/models/marine/{ModelPath}.model.vmdl";
	string Held => kind == WeaponKind.Mine ? "mount://ns2/ns2/models/marine/mine/mine_3p.model.vmdl" : World;
	string View => $"mount://ns2/ns2/models/marine/{ModelPath}_view.model.vmdl";

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.PrefabFile;
		switch ( name )
		{
			case "icon.vtex":
				type = ResourceType.Texture;
				return new Icon( Data.IconRow );
			case "view.prefab": return new ModelPrefab( kind, View, true );
			case "view.ag":
				type = ResourceType.AnimationGraph;
				var path = $"ns2/models/marine/{ModelPath}_view";
				var graph = kind is WeaponKind.Cluster or WeaponKind.Gas or WeaponKind.Pulse ? GrenadeGraph : $"{path}.animation_graph";
				return new AnimationGraphLoader( $"{path}.model", graph, npcPlayback: true );
			case "world.prefab": return new ModelPrefab( kind, Held, false );
			case "reserve.ammo" when Data.Reserve > 0:
				type = ResourceType.GameResource;
				return new Ammo( Data );
			default: return null;
		}
	}

	sealed class Icon( int row ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			const int width = 128, height = 64;
			var pixels = Host.InventoryIcons;
			var start = row * width * height;
			if ( pixels.Length < start + width * height ) return null;
			return Texture.Create( width, height ).WithName( Path ).WithData<Color32>( pixels.AsSpan( start, width * height ) ).WithMips().Finish();
		}
	}

	sealed class Ammo( Stats stats ) : ResourceLoader<GameMount>
	{
		protected override object Load() => new BaseAmmoResource { Title = stats.Title, MaxReserve = stats.Reserve };
	}

	PrefabFile prefab;

	protected override object Load()
	{
		var data = Data;
		var view = (ModelLoader)Host.GetByPath( View );
		float Duration( string name ) => view.SequenceDuration( view.SequenceIndex( name ) );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", data.Title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", World );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, data.Title ) { NetworkMode = NetworkMode.Object };
			var dropped = root.AddComponent<ModelRenderer>();
			dropped.Model = Model.Load( World );
			var box = root.AddComponent<BoxCollider>();
			box.Center = dropped.Model.Bounds.Center;
			box.Scale = dropped.Model.Bounds.Size;
			root.AddComponent<Rigidbody>();

			var weapon = root.AddComponent<MarineWeapon>();
			weapon.Kind = kind;
			weapon.DisplayName = data.Title;
			weapon.PreferredSlot = (int)data.Slot;
			weapon.SlotOrder = (int)kind + 1;
			if ( !Application.IsDedicatedServer ) weapon.DisplayIcon = Texture.Load( $"{Path}/icon.vtex", false );
			weapon.HoldType = data.Hold;
			weapon.WorldModelPrefab = GameObject.GetPrefab( $"{Path}/world.prefab" );
			weapon.ViewModelPrefab = GameObject.GetPrefab( $"{Path}/view.prefab" );
			weapon.PrimaryDelay = data.Delay;
			weapon.PrimaryAutomatic = kind is not (WeaponKind.Pistol or WeaponKind.Mine or WeaponKind.GrenadeLauncher) && !weapon.Throwable;
			weapon.UsableByNpcs = data.Clip > 0 && kind is not (WeaponKind.Flamethrower or WeaponKind.GrenadeLauncher);
			weapon.DeployTime = weapon.Throwable ? Duration( "deploy" ) / 2 : Duration( kind == WeaponKind.Welder ? "deploy" : "draw" );
			if ( kind == WeaponKind.Rifle )
			{
				weapon.SecondaryDelay = Duration( "secondary" );
				weapon.MeleeDamage = 10;
			}
			if ( weapon.Throwable ) weapon.PrimaryDelay = Duration( "pinpull" );
			if ( kind == WeaponKind.Welder ) weapon.WeldRate = 20;
			weapon.UsesAmmo = data.Reserve > 0;
			weapon.UsesClips = data.Clip > 0;
			weapon.ClipMaxSize = data.Clip;
			weapon.StartingAmmo = data.Reserve;
			if ( weapon.UsesAmmo )
				weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"{Path}/reserve.ammo" );
			weapon.ReloadTime = kind switch
			{
				WeaponKind.Shotgun => Duration( "reload_insert" ),
				WeaponKind.GrenadeLauncher => Duration( "reload_insert1" ),
				WeaponKind.Hmg => 3.5f,
				_ => Duration( "reload" )
			};
			weapon.IncrementalReloading = kind is WeaponKind.Shotgun or WeaponKind.GrenadeLauncher;
			if ( weapon.IncrementalReloading ) weapon.ReloadStartTime = Duration( "reload_start" );
			weapon.CanCancelReload = weapon.IncrementalReloading;
			if ( kind is WeaponKind.Rifle or WeaponKind.Hmg or WeaponKind.Flamethrower or WeaponKind.Welder )
				weapon.LoopSound = MarineWeapon.SoundFor( data.Attack );
			else
				weapon.AttackSound = MarineWeapon.SoundFor( data.Attack );
			weapon.ReloadSound = MarineWeapon.SoundFor( data.ReloadSound );
			weapon.Ballistics = new()
			{
				Damage = kind == WeaponKind.Welder ? data.Damage * data.Delay : data.Damage,
				Pellets = kind == WeaponKind.Shotgun ? 17 : 1,
				SpreadBase = new Vector2( data.Spread ), SpreadGrowth = Vector2.Zero,
				Range = MapLoader.Scale * (kind switch
				{
					WeaponKind.Pistol => 200,
					WeaponKind.Flamethrower => 9,
					WeaponKind.Welder => 2.4f,
					WeaponKind.Axe => 1,
					_ => 41
				}),
				Radius = 0
			};
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		base.Shutdown();
	}
}
