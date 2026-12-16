namespace IWEngine.IW4;

public enum CrateKind { Package, Sentry, Emergency }

/// <summary>
/// What answers the smoke: a little bird that brings one crate, or for the emergency airdrop a transport that lets four go
/// as it passes over.
/// </summary>
[Title( "Modern Warfare 2 Airdrop" ), Hide]
public sealed class Mw2Delivery : Mw2Craft
{
	const float From = 15000, ComeSpeed = 250 * StreakWorld.Mph, SlowSpeed = 20 * StreakWorld.Mph;

	[Property] public CrateKind Kind { get; set; }
	[Property] public Vector3 Place { get; set; }

	Vector3 _velocity, _goal;
	bool _dropped;
	TimeSince _sinceDrop;
	GameObject _slung;

	protected override float BulletShare => 1;

	internal static void Call( Scene scene, GameObject caller, Vector3 at, CrateKind kind )
	{
		float yaw = Game.Random.Float( 0, 360 );
		bool transport = kind == CrateKind.Emergency;
		// the transport comes from over whoever called it
		if ( transport && caller.IsValid() && (at - caller.WorldPosition).WithZ( 0 ) is { Length: > 1 } to ) yaw = Rotation.LookAt( to ).Yaw();
		var over = at.WithZ( StreakWorld.DropHeight( scene, at, Rotation.FromYaw( yaw ).Forward, transport ? 8000 : 4000, transport ? 450 : 150 ) );
		if ( transport )
		{
			Mw2Transport.Send( scene, caller, over, yaw );
			return;
		}
		var way = Rotation.FromYaw( yaw );
		Make<Mw2Delivery>( scene, caller, "Airdrop", new Transform( over - way.Forward * From, way ), d =>
		{
			(d.ModelName, d.Vehicle, d.MaxHealth) = ("vehicle_little_bird_armed", "littlebird_mp", 500);
			(d.Kind, d.Place) = (kind, over);
		} );
	}

	protected override void OnStart()
	{
		base.OnStart();
		_goal = Place;
		_velocity = WorldRotation.Forward * ComeSpeed;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		// the crate under it, until it lets go
		if ( !IsValid || Application.IsDedicatedServer || Letgo == _slung is null ) return;
		if ( Letgo ) { _slung.Destroy(); _slung = null; return; }
		if ( Mount?.LoadModel( Mw2Crate.Friendly ) is not { } model ) return;
		_slung = new GameObject( GameObject, true, "crate" );
		_slung.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_slung.LocalPosition = BoneLocal( "tag_ground" ) + Vector3.Down * 5;
		var renderer = _slung.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.LodOverride = 0;
	}

	[Sync( SyncFlags.FromHost )] bool Letgo { get; set; }

	Vector3 BoneLocal( string bone ) => Shape?.Bones.TryGetValue( bone, out var at ) == true ? at.Position : Vector3.Zero;

	protected override void Work( float dt )
	{
		if ( Gone ) return;
		float away = WorldPosition.Distance( _goal );
		float top = _dropped ? MathF.Min( 60 * StreakWorld.Mph + _sinceDrop * 900, ComeSpeed ) : MathF.Min( ComeSpeed, MathF.Max( away * 0.8f, SlowSpeed ) );
		_velocity = Vector3.Lerp( _velocity, (_goal - WorldPosition).Normal * top, Math.Clamp( dt * 2.5f, 0, 1 ) );
		WorldPosition += _velocity * dt;

		float yaw = WorldRotation.Yaw();
		if ( _velocity.WithZ( 0 ).Length > 100 ) yaw += Math.Clamp( MathX.DeltaDegrees( yaw, Rotation.LookAt( _velocity ).Yaw() ), -120 * dt, 120 * dt );
		float pitch = Math.Clamp( _velocity.Length / ComeSpeed * 18, 0, 18 ) * (_dropped ? 1 : away < 4000 ? -0.5f : 1);
		WorldRotation = Rotation.Slerp( WorldRotation, Rotation.From( pitch, yaw, 0 ), Math.Clamp( dt * 3, 0, 1 ) );

		if ( !_dropped && away < 60 )
		{
			_dropped = Letgo = true;
			_sinceDrop = 0;
			Mw2Crate.Drop( Scene, Caller, BoneAt( "tag_ground" ).Position + Vector3.Down * 5, WorldRotation, Vector3.Zero, Kind );
			// off to one side
			_goal = WorldPosition + Rotation.FromYaw( yaw + 90 ).Forward * 18000 + Vector3.Up * 1500;
		}
		else if ( _dropped && (away < 1000 || _sinceDrop > 20) ) Retire();
	}

	internal override void BringDown()
	{
		if ( Gone ) return;
		GoOff( "explosions/aerial_explosion_littlebird_mp", "littlebird_helicopter_crash", WorldPosition, Vector3.Up, 0.3f, 1, 3000, 0 );
		if ( !_dropped ) Mw2Crate.Drop( Scene, Caller, WorldPosition + Vector3.Down * 120, WorldRotation, _velocity * 0.3f, Kind );
		base.BringDown();
	}
}

/// <summary>Lets four crates go from the transport as it passes over.</summary>
[Hide]
public sealed class Mw2Transport : Mw2Streak
{
	const float From = 24000, Speed = 2000, Spread = 256;
	const int Crates = 4;

	[Property] public Vector3 Over { get; set; }
	[Property] public float Yaw { get; set; }
	TimeSince _began;
	int _let;

	internal static void Send( Scene scene, GameObject caller, Vector3 over, float yaw )
	{
		Mw2Flyby.Send( scene, caller, "vehicle_ac130_low_mp", over, yaw, From, From, Speed, f =>
		{
			(f.EngineSound, f.PassSound, f.PassQuake) = ("veh_ac130_dist_loop", "veh_ac130_sonic_boom", 0.15f);
			f.MaxHealth = 1000;
		} );
		Make<Mw2Transport>( scene, caller, "Emergency Airdrop", new Transform( over ), t => (t.Over, t.Yaw) = (over, yaw) );
	}

	protected override void OnStart() => _began = 0;

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		float first = From / Speed;
		while ( _let < Crates && _began >= first + _let * 0.12f )
		{
			_let++;
			var way = Rotation.FromYaw( Yaw );
			var at = Over + Vector3.Down * 100 + way.Forward * ((_let - 2.5f) * Spread * 0.6f) + way.Right * Game.Random.Float( -Spread, Spread ) * 0.5f;
			Mw2Crate.Drop( Scene, Caller, at, Rotation.FromYaw( Game.Random.Float( 0, 360 ) ), way.Forward * 120, CrateKind.Emergency );
		}
		if ( _let >= Crates ) GameObject.Destroy();
	}
}

/// <summary>
/// A crate that has come down. Holding use on it opens it: a killstreak of the game's to keep, or ammunition for all that
/// is carried.
/// </summary>
[Title( "Modern Warfare 2 Crate" ), Hide]
public sealed class Mw2Crate : Mw2Streak, Component.IPressable
{
	internal const string Friendly = "com_plasticcase_friendly", Enemy = "com_plasticcase_enemy";
	const float LifeTime = 90, OwnTime = 0.5f, OthersTime = 3, Ammo = -1;

	/// <summary>Which killstreak is in it, or less than none for ammunition.</summary>
	[Property, Sync( SyncFlags.FromHost )] public int Inside { get; set; } = (int)Ammo;

	TimeSince _dropped;
	bool _landed, _taken;
	// whoever has their hands on it at this machine, and since when
	TimeSince? _opening;
	// when the player at this machine last looked at it from close by
	TimeSince _looked = 100;

	internal static void Drop( Scene scene, GameObject caller, Vector3 at, Rotation turned, Vector3 velocity, CrateKind kind )
	{
		if ( Mount?.LoadModel( Friendly ) is not { } model ) return;
		var go = scene.CreateObject( true );
		go.Name = "Care Package";
		go.NetworkMode = NetworkMode.Object;
		go.Tags.Add( "removable" );
		go.WorldPosition = at;
		go.WorldRotation = Rotation.FromYaw( turned.Yaw() );
		var crate = go.AddComponent<Mw2Crate>();
		crate.Caller = caller;
		crate.Inside = Fill( caller, kind );
		var box = go.AddComponent<BoxCollider>();
		box.Center = model.Bounds.Center;
		box.Scale = model.Bounds.Size;
		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = 150;
		go.NetworkSpawn();
		body.Velocity = velocity;
	}

	/// <summary>Picks what is in one by the game's chances, passing over what whoever called it in has already.</summary>
	static int Fill( GameObject caller, CrateKind kind )
	{
		if ( kind == CrateKind.Sentry ) return (int)StreakKind.Sentry;
		bool mega = kind == CrateKind.Emergency;
		var carried = caller.IsValid() ? caller.GetComponent<BaseInventoryComponent>()?.Items.OfType<IWWeapon>().Select( w => w.WeaponName ).ToHashSet( StringComparer.OrdinalIgnoreCase ) : null;
		var chances = Streaks.All.Where( s => (mega ? s.MegaChance : s.Chance) > 0 && carried?.Contains( s.Weapon ) != true && Mount.GetWeaponData( s.Weapon ) is not null )
			.Select( s => ((int)s.Kind, mega ? s.MegaChance : s.Chance) ).Append( ((int)Ammo, mega ? Streaks.AmmoMegaChance : Streaks.AmmoChance) ).ToList();
		int at = Game.Random.Int( 0, chances.Sum( c => c.Item2 ) - 1 );
		foreach ( var (what, chance) in chances )
			if ( (at -= chance) < 0 ) return what;
		return (int)Ammo;
	}

	StreakInfo Streak => Inside < 0 ? null : Streaks.Of( (StreakKind)Inside );

	protected override void OnStart()
	{
		_dropped = 0;
		if ( Mount?.LoadModel( Mine || !Caller.IsValid() ? Friendly : Enemy ) is not { } model ) return;
		var renderer = AddComponent<ModelRenderer>();
		renderer.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		renderer.Model = model;
		renderer.LodOverride = 0;
	}

	protected override void OnUpdate()
	{
		DrawInside();
		if ( !Networking.IsHost ) return;
		if ( !_landed && _dropped > 0.3f && GetComponent<Rigidbody>() is { } body && body.Velocity.Length < 60
			&& Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 60 ).IgnoreGameObjectHierarchy( GameObject ).Run().Hit )
		{
			_landed = true;
			Hear( "crate_impact", WorldPosition );
		}
		if ( _dropped > LifeTime ) GameObject.Destroy();
	}

	/// <summary>The game shows what is in a crate over it, and how far it has been opened.</summary>
	void DrawInside()
	{
		const float seen = 1500, size = 14;
		if ( Application.IsDedicatedServer || !Scene.Camera.IsValid() || Mw2RideView.Local is not null || Mw2TargetMap.Local is not null ) return;
		if ( _opening is { } since ) Mw2Text.Progress( Scene, Mw2Text.Say( "MP_CAPTURING_CRATE", "Capturing..." ), since / OpenTime );
		else if ( _looked < 0.1f ) Mw2Text.Hint( Scene, Offer );
		float away = Scene.Camera.WorldPosition.Distance( WorldPosition );
		if ( away > seen ) return;
		var at = Scene.Camera.PointToScreenPixels( WorldPosition + Vector3.Up * 40, out bool behind );
		if ( behind ) return;
		float unit = Scene.Camera.ScreenRect.Size.y / 480f, wide = size * unit;
		var hud = Scene.Camera.Hud;
		var color = Color.White.WithAlpha( Math.Clamp( 2 - away / seen * 2, 0.2f, 0.9f ) );
		if ( Streak is { } streak && Mount?.MaterialImage( streak.Icon ) is { } icon ) hud.DrawTexture( icon, new Rect( at.x - wide / 2, at.y - wide / 2, wide, wide ), color );
		else Mw2Text.Draw( hud, Streak?.Title ?? "Ammo", at - new Vector2( 0, 6 * unit ), 12 * unit, color, 0.5f );
	}

	/// <summary>The game's words for taking what is in it, with the player's own key in them.</summary>
	string Offer
	{
		get
		{
			if ( Streak is not { } streak ) return Mw2Text.Say( "MP_AMMO_PICKUP", "Press and hold ^3[{+activate}]^7 for ammo resupply" );
			var key = streak.Kind switch
			{
				StreakKind.Uav => "UAV",
				StreakKind.CounterUav => "COUNTER_UAV",
				StreakKind.Sentry => "SENTRY",
				StreakKind.Predator => "PREDATOR_MISSILE",
				StreakKind.Precision => "PRECISION_AIRSTRIKE",
				StreakKind.Stealth => "STEALTH_AIRSTRIKE",
				StreakKind.Harrier => "HARRIER_AIRSTRIKE",
				StreakKind.Helicopter => "HELICOPTER",
				StreakKind.PaveLow => "HELICOPTER_FLARES",
				StreakKind.Gunner => "HELICOPTER_MINIGUN",
				StreakKind.Ac130 => "AC130",
				StreakKind.Emp => "EMP",
				StreakKind.Nuke => "NUKE",
				_ => null,
			};
			return Mw2Text.Say( key is null ? null : $"MP_{key}_PICKUP", $"Press and hold ^3[{{+activate}}]^7 for {streak.Title}" );
		}
	}

	float OpenTime => Mine ? OwnTime : OthersTime;

	/// <summary>How far whoever opens it may stand from it, from the middle of them, which is half as much from their side.</summary>
	const float Near = 34;

	/// <summary>Whether the player at this machine is right up against it.</summary>
	bool Touching()
	{
		if ( StreakWorld.LocalPlayer( Scene ) is not { } player || GetComponent<BoxCollider>() is not { } box ) return false;
		var bounds = BBox.FromPositionAndSize( box.Center, box.Scale );
		for ( int i = 0; i <= 4; i++ )
		{
			var body = player.WorldPosition + Vector3.Up * player.CurrentHeight * i / 4;
			if ( WorldTransform.PointToWorld( bounds.ClosestPoint( WorldTransform.PointToLocal( body ) ) ).Distance( body ) < Near ) return true;
		}
		return false;
	}

	bool IPressable.CanPress( IPressable.Event e ) => !_taken && Touching();

	void IPressable.Look( IPressable.Event e )
	{
		if ( Touching() ) _looked = 0;
	}

	bool IPressable.Press( IPressable.Event e )
	{
		if ( _taken || !Touching() ) return false;
		_opening = 0;
		return true;
	}

	bool IPressable.Pressing( IPressable.Event e )
	{
		if ( _taken || _opening is not { } since ) return false;
		if ( since < OpenTime ) return true;
		_opening = null;
		HostTake();
		return false;
	}

	void IPressable.Release( IPressable.Event e ) => _opening = null;

	[Rpc.Host]
	void HostTake()
	{
		if ( _taken || Mount is not { } mount ) return;
		var caller = Rpc.Caller;
		var taker = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => p.Network.Owner == caller ) ?? StreakWorld.LocalPlayer( Scene );
		if ( !taker.IsValid() || taker.WorldPosition.Distance( WorldPosition ) > 250 || taker.GetComponent<BaseInventoryComponent>() is not { } inventory ) return;

		bool given = false;
		if ( Streak is { } streak && !inventory.Items.OfType<IWWeapon>().Any( w => w.WeaponName.Equals( streak.Weapon, StringComparison.OrdinalIgnoreCase ) ) )
			given = inventory.Pickup( mount.ResourcePath( mount.PickupPath( streak.Weapon ), "" ) ).IsValid();
		if ( !given )
			foreach ( var weapon in inventory.Items.OfType<BaseCombatWeapon>().ToList() )
				if ( weapon.PrimaryAmmoType is { } ammo ) inventory.GiveAmmo( ammo, ammo.MaxReserve );
		_taken = true;
		Hear( "ammo_crate_use", WorldPosition );
		Show( "props/crateexp_dust", WorldPosition, Vector3.Up );
		GameObject.Destroy();
	}
}
