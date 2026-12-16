namespace IWEngine.IW4;

/// <summary>
/// Jets called in on a place: three with cluster bombs, a bomber that lays a line of bombs, or two with bombs and a third
/// that stays to hover over it. The host keeps the time and lets the bombs go.
/// </summary>
[Title( "Modern Warfare 2 Airstrike" ), Hide]
public sealed class Mw2Airstrike : Mw2Streak
{
	/// <summary>How far off the jets start, how fast they go, and what their bombs fall at.</summary>
	const float JetFrom = 24000, JetSpeed = 7000, BombGravity = 800;
	/// <summary>How far off the bomber starts, how fast it goes, and how far either side of the place it lays its bombs.</summary>
	const float StealthFrom = 12000, StealthSpeed = 2000, StealthReach = 4500, StealthSpread = 512, StealthEvery = 0.1f;

	[Property] public StreakKind Kind { get; set; }
	[Property] public Vector3 Target { get; set; }
	[Property] public float Yaw { get; set; }

	/// <summary>What is still to happen, by when.</summary>
	readonly List<(float Time, Action What)> _due = [];
	TimeSince _began;

	internal static void Call( Scene scene, GameObject caller, StreakKind kind, Vector3 at, float yaw )
	{
		var target = StreakWorld.Ground( scene, at, out _ );
		Make<Mw2Airstrike>( scene, caller, Streaks.Of( kind ).Title, new Transform( target ), s => (s.Kind, s.Target, s.Yaw) = (kind, target, yaw) );
	}

	void At( float time, Action what ) => _due.Add( (time, what) );

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		_began = 0;
		switch ( Kind )
		{
			case StreakKind.Precision:
				float wait = 0;
				for ( int i = 0; i < 3; i++ )
				{
					At( wait, () => Jet( "vehicle_mig29_desert", "veh_mig29_dist_loop", "veh_mig29_sonic_boom", "fire/jet_afterburner" ) );
					wait += Game.Random.Float( 1.5f, 2.5f );
				}
				break;

			case StreakKind.Harrier:
				for ( int i = 0; i < 2; i++ ) At( i * Game.Random.Float( 1.5f, 2.5f ), () => Jet( "vehicle_av8b_harrier_jet_mp", "veh_mig29_dist_loop", "veh_mig29_sonic_boom", "fire/jet_afterburner_harrier" ) );
				At( 5, () => Mw2Harrier.Call( Scene, Caller, Target, Yaw ) );
				break;

			case StreakKind.Stealth:
				Stealth();
				break;
		}
	}

	/// <summary>One jet comes over and lets go a cluster bomb in time for it to come down on the place.</summary>
	void Jet( string model, string engine, string pass, string burner )
	{
		var side = Rotation.FromYaw( Yaw ).Right * Game.Random.Float( -100, 100 );
		var target = Target + side;
		var over = target.WithZ( StreakWorld.JetHeight( Scene, Target ) );
		var way = Rotation.FromYaw( Yaw ).Forward;
		Mw2Flyby.Send( Scene, Caller, model, over, Yaw, JetFrom, JetFrom, JetSpeed, f =>
		{
			f.EngineSound = engine;
			(f.PassSound, f.PassQuake) = (pass, 0.15f);
			(f.TrailEffect, f.TrailBones) = (burner, "tag_engine_right,tag_engine_left");
		} );

		// the bomb goes on at some of the jet's speed as it falls, and opens above the ground a little short of the place
		const float open = 366, before = 367;
		over -= way * before;
		float fall = MathF.Sqrt( 2 * MathF.Max( over.z - target.z - open, 50 ) / BombGravity ), bombSpeed = JetSpeed / 1.5f;
		float release = MathF.Max( (float)_began + (JetFrom - before - bombSpeed * fall) / JetSpeed, 0 );
		At( release, () => Mw2Bomb.Drop( Scene, Caller, over - way * bombSpeed * fall, way * bombSpeed, fall ) );
		At( release + fall + 0.1f, () => Cluster( target - way * before + Vector3.Up * open, way ) );
	}

	/// <summary>The bomb opens, and a second later what was in it strikes from the place on ahead, one after another.</summary>
	void Cluster( Vector3 at, Vector3 way )
	{
		const int bombs = 12;
		const float after = 1;
		GoOff( "explosions/clusterbomb", null, at, way, 0, 0, 0, 0 );
		float now = _began;
		for ( int i = 0; i < bombs; i++ )
		{
			int n = i;
			At( now + after + 0.05f * i, () =>
			{
				float pitch = MathX.Lerp( 55, 5, n / (float)bombs );
				var ray = Rotation.From( pitch, Yaw + Game.Random.Float( -5, 5 ), 0 ).Forward;
				var tr = Scene.Trace.Ray( at, at + ray * 10000 ).WithoutTags( "trigger", "playerclip", "bulletclip", "debris", "player", "npc", StreakWorld.Tag ).Run();
				if ( !tr.Hit ) return;
				var hit = tr.EndPosition + tr.Normal * 2;
				bool heard = n % 3 == 0;
				if ( heard ) GoOff( "explosions/clusterbomb_exp", "exp_airstrike_bomb", hit, tr.Normal, 0.7f, 0.75f, 1000, 400 );
				else Show( "explosions/clusterbomb_exp", hit, tr.Normal );
				StreakWorld.Blast( this, Caller, hit, 512, 200, 30 );
			} );
		}
	}

	void Stealth()
	{
		var way = Rotation.FromYaw( Yaw ).Forward;
		float height = StreakWorld.JetHeight( Scene, Target, 950 );
		var over = Target.WithZ( height );
		Mw2Flyby.Send( Scene, Caller, "vehicle_b2_bomber", over, Yaw, StealthFrom, StealthFrom * 2, StealthSpeed, f =>
		{
			f.EngineSound = "veh_b2_dist_loop";
			f.PassSound = "veh_b2_sonic_boom";
		} );

		float first = (StealthFrom - StealthReach) / StealthSpeed, last = (StealthFrom + StealthReach) / StealthSpeed;
		int count = 0;
		for ( float t = first; t < last; t += StealthEvery )
		{
			int n = count++;
			float time = t;
			At( time, () =>
			{
				var from = over + way * ((time * StealthSpeed) - StealthFrom);
				if ( n % 5 == 0 )
					foreach ( int side in (int[])[-1, 1] ) Show( "explosions/stealth_bomb_mp", from + Rotation.FromYaw( Yaw ).Right * side * 60, Vector3.Down );
				var about = Vector3.Random.WithZ( 0 ) * StealthSpread;
				var hit = StreakWorld.Ground( Scene, (from + about).WithZ( Target.z ), out var normal );
				At( time + 0.85f * MathF.Max( height - hit.z, 0 ) / 2000, () =>
				{
					if ( n % 2 == 0 ) GoOff( "explosions/artilleryexp_dirt_brown", "exp_airstrike_bomb", hit, normal, 1, 0.6f, 2000, 512 );
					StreakWorld.Blast( this, Caller, hit + normal * 16, 896, 300, 50 );
				} );
			} );
		}
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		// what is due may add more
		float now = _began;
		var ready = _due.Where( d => d.Time <= now ).OrderBy( d => d.Time ).ToList();
		if ( ready.Count > 0 )
		{
			_due.RemoveAll( d => d.Time <= now );
			foreach ( var (_, what) in ready ) what();
		}
		if ( _due.Count == 0 ) GameObject.Destroy();
	}
}

/// <summary>A cluster bomb on its way down.</summary>
[Hide]
public sealed class Mw2Bomb : Mw2Streak
{
	[Property] public Vector3 Velocity { get; set; }
	[Property] public float Fall { get; set; }
	TimeSince _dropped;

	internal static void Drop( Scene scene, GameObject caller, Vector3 from, Vector3 velocity, float fall ) =>
		Make<Mw2Bomb>( scene, caller, "Cluster Bomb", new Transform( from, Rotation.LookAt( velocity ) ), b => (b.Velocity, b.Fall) = (velocity, fall) );

	protected override void OnStart()
	{
		_dropped = 0;
		if ( Mount?.LoadModel( "projectile_cbu97_clusterbomb" ) is not { } model ) return;
		var renderer = AddComponent<ModelRenderer>();
		renderer.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		renderer.Model = model;
		renderer.LodOverride = 0;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _dropped >= Fall ) { GameObject.Destroy(); return; }
		Velocity += Vector3.Down * 800 * Time.Delta;
		WorldPosition += Velocity * Time.Delta;
		WorldRotation = Rotation.LookAt( Velocity );
	}
}

/// <summary>
/// The harrier that stays: it comes in, hovers about where everyone is and fires its gun at whoever it can see, then goes
/// up and away.
/// </summary>
[Title( "Modern Warfare 2 Harrier" ), Hide]
public sealed class Mw2Harrier : Mw2Craft
{
	const float HoverTime = 45, HoverHeight = 1200, ComeSpeed = 250 * StreakWorld.Mph, HoverSpeed = 25 * StreakWorld.Mph, Reach = 4500;
	const float ShotEvery = 0.1f, Rest = 1, LostAfter = 1;
	const int Burst = 25;

	enum Stage { Coming, Hovering, Leaving }

	[Property] public Vector3 Place { get; set; }
	[Sync( SyncFlags.FromHost )] bool Firing { get; set; }

	Stage _stage;
	Vector3 _velocity, _goal;
	GameObject _target;
	TimeSince _hovered, _seen;
	TimeUntil _move, _look, _shot;
	int _left;
	Mw2GunSound _gun;

	protected override IEnumerable<(string Effect, string Bone)> Trails =>
		((string[])["tag_engine_right", "tag_engine_left", "tag_engine_right2", "tag_engine_left2"]).Select( b => ("fire/jet_afterburner_harrier", b) );

	internal static void Call( Scene scene, GameObject caller, Vector3 at, float yaw )
	{
		float height = MathF.Min( at.z + HoverHeight, StreakWorld.Ceiling( scene, at ) - 150 );
		var way = Rotation.FromYaw( yaw );
		Make<Mw2Harrier>( scene, caller, "Harrier", new Transform( at.WithZ( height ) - way.Forward * 15000, way ), h =>
		{
			h.ModelName = "vehicle_av8b_harrier_jet_mp";
			h.Vehicle = "harrier_mp";
			h.MaxHealth = 3000;
			h.Place = at.WithZ( height );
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
		if ( !IsValid ) return;
		_gun ??= new Mw2GunSound( "weap_cobra_20mm_fire_npc", null );
		_gun.Work( Firing, BoneAt( "tag_flash" ).Position );
		if ( Firing ) Mw2GunSound.Flash( Scene, ref _flash, "muzzleflashes/cobra_20mm_flash_mp", BoneAt( "tag_flash" ), PointOn( "tag_flash" ) );
	}

	TimeUntil _flash;

	protected override void Work( float dt )
	{
		if ( Gone ) return;
		float away = WorldPosition.Distance( _goal );
		if ( _stage == Stage.Coming )
		{
			// slowing so as to stop over the place
			float speed = MathF.Min( ComeSpeed, MathF.Max( away * 0.9f, 200 ) );
			Fly( (_goal - WorldPosition).Normal * speed, dt, 4 );
			Face( _velocity, dt, 90 );
			if ( away > 250 ) return;
			_stage = Stage.Hovering;
			_hovered = 0;
		}
		else if ( _stage == Stage.Hovering )
		{
			if ( _hovered > HoverTime || !Caller.IsValid() )
			{
				_stage = Stage.Leaving;
				Firing = false;
				Hear( "harrier_fly_away", WorldPosition );
				_goal = WorldPosition + Vector3.Up * 500 + WorldRotation.Forward * 30000;
				return;
			}
			if ( _move )
			{
				// on to somewhere near the middle of everyone
				_move = Game.Random.Float( 3, 6 );
				var enemies = StreakWorld.Enemies( Scene, Caller ).Where( e => e.WorldPosition.Distance( Place ) < Reach * 1.5f ).ToList();
				var middle = enemies.Count == 0 ? Place : enemies.Aggregate( Vector3.Zero, ( sum, e ) => sum + e.WorldPosition ) / enemies.Count;
				var next = (middle + Vector3.Random.WithZ( 0 ).Normal * Game.Random.Float( 200, 900 )).WithZ( Place.z + Game.Random.Float( -100, 100 ) );
				if ( StreakWorld.Clear( Scene, WorldPosition, next ) ) _goal = next;
			}
			Fly( (_goal - WorldPosition).ClampLength( HoverSpeed ), dt, 1.5f );
			Fight( dt );
		}
		else
		{
			Fly( (_goal - WorldPosition).Normal * ComeSpeed, dt, 1 );
			Face( _velocity, dt, 60 );
			if ( away < 2000 || WorldPosition.Distance( Place ) > 25000 ) Retire();
		}
	}

	void Fly( Vector3 wanted, float dt, float quickness )
	{
		_velocity = Vector3.Lerp( _velocity, wanted, Math.Clamp( dt * quickness, 0, 1 ) );
		WorldPosition += _velocity * dt;
	}

	void Face( Vector3 way, float dt, float rate )
	{
		if ( way.WithZ( 0 ).Length < 1 ) return;
		float yaw = WorldRotation.Yaw(), turn = Math.Clamp( MathX.DeltaDegrees( yaw, Rotation.LookAt( way ).Yaw() ), -rate * dt, rate * dt );
		var lean = WorldRotation.Inverse * _velocity / ComeSpeed * 15;
		WorldRotation = Rotation.From( Math.Clamp( lean.x, -12, 12 ), yaw + turn, Math.Clamp( -lean.y, -15, 15 ) );
	}

	void Fight( float dt )
	{
		if ( _look )
		{
			_look = 0.25f;
			var eye = BoneAt( "tag_flash" ).Position + Vector3.Down * 40;
			if ( StreakWorld.IsUp( _target ) && StreakWorld.Clear( Scene, eye, StreakWorld.MiddleOf( _target ), _target ) ) _seen = 0;
			else if ( !StreakWorld.IsUp( _target ) || _seen > LostAfter )
			{
				_target = StreakWorld.Enemies( Scene, Caller ).Where( e => e.WorldPosition.Distance( WorldPosition ) < Reach )
					.OrderBy( e => e.WorldPosition.Distance( WorldPosition ) ).FirstOrDefault( e => StreakWorld.Clear( Scene, eye, StreakWorld.MiddleOf( e ), e ) );
				_seen = 0;
				if ( _target is not null ) (_left, _shot) = (Burst, 0.5f);
			}
		}
		if ( !StreakWorld.IsUp( _target ) ) { Firing = false; return; }

		var gun = BoneAt( "tag_flash" ).Position;
		var to = StreakWorld.MiddleOf( _target ) - gun;
		Face( to, dt, 90 );
		bool ready = MathF.Abs( MathX.DeltaDegrees( WorldRotation.Yaw(), Rotation.LookAt( to ).Yaw() ) ) < 25;
		Firing = ready && _left > 0 && _seen < 0.5f && _shot <= ShotEvery;
		if ( !Firing || !_shot ) return;
		_shot = ShotEvery;
		var tr = StreakWorld.Bullet( this, Caller, gun, StreakWorld.Stray( to.Normal, 0.8f ), DamageAt( Gun( "harrier_20mm_mp" ), to.Length, 40 ) );
		Traced( "harrier_20mm_mp", gun, tr.EndPosition );
		if ( tr.Hit ) Struck( Gun( "harrier_20mm_mp" )?.ImpactKind ?? 3, tr.EndPosition, tr.Normal, IWSurface.Of( tr ) );
		if ( --_left <= 0 ) (_left, _shot) = (Burst, Rest);
	}

	protected override void Hurt()
	{
		if ( _smoking || Taken < MaxHealth * 0.5f ) return;
		_smoking = true;
		Trail( "smoke/smoke_trail_black_heli_emitter", "tag_engine_left" );
	}

	bool _smoking;

	internal override void BringDown()
	{
		if ( Gone ) return;
		GoOff( "explosions/aerial_explosion_harrier", "harrier_jet_crash", WorldPosition, Vector3.Up, 0.6f, 1.2f, 5000, 0 );
		base.BringDown();
	}

	protected override void OnDestroy()
	{
		_gun?.Stop();
		base.OnDestroy();
	}
}

/// <summary>The sound of a gun going on for as long as it fires, with one for when it stops.</summary>
sealed class Mw2GunSound( string loop, string end )
{
	SoundHandle _handle;
	bool _on;

	internal void Work( bool firing, Vector3 at )
	{
		if ( Mw2Streak.Mount is not { } mount || Application.IsDedicatedServer ) return;
		if ( firing && _handle is not { IsPlaying: true } ) _handle = mount.PlayAt( loop, Mw2Streak.SoundZone, at );
		else if ( !firing && _on )
		{
			Stop();
			if ( end is not null ) mount.PlayAt( end, Mw2Streak.SoundZone, at );
		}
		if ( _handle is not null ) _handle.Position = at;
		_on = firing;
	}

	internal void Stop()
	{
		_handle?.Stop( 0.05f );
		_handle = null;
	}

	/// <summary>Flashes at a muzzle as often as the gun fires, for whoever is looking.</summary>
	internal static void Flash( Scene scene, ref TimeUntil next, string effect, Transform at, GameObject follow )
	{
		if ( !next || Application.IsDedicatedServer ) return;
		next = 0.1f;
		IWFx.Play( scene, Mw2Mount.Current, effect, at, follow );
	}
}
