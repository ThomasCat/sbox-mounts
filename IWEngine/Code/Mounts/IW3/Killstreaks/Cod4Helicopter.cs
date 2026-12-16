using IWEngine.Formats;
using IWEngine.IW4;

namespace IWEngine.IW3;

/// <summary>
/// Call of Duty 4's attack helicopter, flown as _helicopter.gsc flies it: in by one of the level's ways to the middle, once
/// round the level, and away. Its cannon takes whoever is the greatest threat, and its rockets whoever is the next. The
/// players' side has the Cobra.
/// </summary>
[Title( "Call of Duty 4 Helicopter" ), Hide]
public sealed class Cod4Helicopter : Mw2Craft
{
	/// <summary>How much it takes in all, before bullets tell in full and it goes round at once, and before it is on fire.</summary>
	const float Full = 1100, Armor = 500, Burning = Full * 0.8f;
	/// <summary>How far it sees, how often it looks, and how near to a place is near enough.</summary>
	const float Reach = 3500, LookEvery = 0.5f, NearEnough = 256;
	/// <summary>The cannon: how fast it turns and how far round, the time it takes to spin up, its burst and the wait after.</summary>
	const float TurnRate = 80, TurnSide = 120, TurnUp = 25, SpinUp = 0.75f, Reload = 1.5f;
	const int Burst = 40;
	/// <summary>The rockets: how many it has, how long until it has another, the time between two, and how far off ahead it can fire.</summary>
	const int MostRockets = 3;
	const float RocketBack = 10, RocketEvery = 5, RocketCone = 0.3f;
	/// <summary>How fast the whole of it turns, and how far it keeps above the places its way is marked with.</summary>
	const float YawRate = 75, Above = 30;
	const string Cannon = "cobra_20mm_mp", Rocket = "cobra_FFAR_mp";

	enum Stage { Coming, Waiting, Round, Leaving, Crashing }

	[Property] public Vector3 Centre { get; set; }
	[Sync( SyncFlags.FromHost )] bool Firing { get; set; }
	[Sync( SyncFlags.FromHost )] bool Down { get; set; }

	Stage _stage;
	List<Waypoint> _round = [], _down = [];
	readonly Queue<Waypoint> _way = new();
	Waypoint _goal;
	bool _stops, _faces;
	float _speed, _quicken;
	Vector3 _velocity;
	TimeUntil _moves;
	TimeSince _crashing;

	protected override IEnumerable<(string Effect, string Bone)> Trails =>
		[("misc/aircraft_light_wingtip_green", "tag_light_l_wing"), ("misc/aircraft_light_wingtip_red", "tag_light_r_wing"), ("misc/aircraft_light_red_blink", "tag_light_belly"), ("misc/aircraft_light_white_blink", "tag_light_tail")];

	protected override float BulletShare => Taken >= Armor ? 1 : 0.3f;

	internal static void Call( Scene scene, GameObject caller, Vector3 at )
	{
		var centre = StreakWorld.Middle( scene, at );
		List<Waypoint> way, round, down = [];
		if ( Cod4MapInfo.Of( scene ) is { } info ) (way, round, down) = (info.RandomWayIn(), info.Round, info.WayDown);
		else
		{
			// the level has none for it: the later game's round if it is one of its levels, and else a ring about the place
			var ring = Mw2MapInfo.Of( scene )?.Round is { Count: > 1 } own ? own.ToList() : Mw2Helicopter.PlainRound( scene, centre );
			Mw2Helicopter.RiseOver( scene, ring );
			round = ring.Select( p => new Waypoint( p, 0, 0, 0, 0 ) ).ToList();
			way = [new( ring[0] + (ring[0] - centre).WithZ( 0 ).Normal * 7000 + Vector3.Up * 300, 0, 0, 0, 0 ), round[0]];
		}
		var start = new Transform( way[0].At, Rotation.LookAt( (centre - way[0].At).WithZ( 0 ) ) );
		Make<Cod4Helicopter>( scene, caller, "Helicopter", start, h =>
		{
			h.GameIdent = "cod4";
			(h.ModelName, h.EngineSound, h.MaxHealth, h.Centre) = ("vehicle_cobra_helicopter_fly", "mp_cobra_helicopter", Full, centre);
			(h._round, h._down) = (round, down);
			foreach ( var point in way ) h._way.Enqueue( point );
		} );
	}

	protected override void OnStart()
	{
		base.OnStart();
		Cod4Uav.Announce( this, "friendlyheli", "enemyheli" );
		if ( !Networking.IsHost ) return;
		_rockets = MostRockets;
		_aimYaw = WorldRotation.Yaw();
		// the script gives it two seconds before it sets off
		_goal = _way.Dequeue();
		_moves = 2;
		Next();
	}

	// ---- flying ------------------------------------------------------------------------------

	/// <summary>On to the next place. How it goes there is told by the one it leaves.</summary>
	bool Next()
	{
		if ( _way.Count == 0 ) return false;
		var from = _goal;
		_goal = _way.Dequeue();
		(_speed, _quicken) = from is { Speed: > 0, Quicken: > 0 } ? (from.Speed, from.Quicken) : (Game.Random.Float( 30, 50 ), Game.Random.Float( 15, 30 ));
		_faces = _goal.Wait > 0 && Taken < Armor;
		_stops = _faces || _way.Count == 0 && _stage == Stage.Coming;
		return true;
	}

	/// <summary>Once round the level, back to where the round starts.</summary>
	void GoRound()
	{
		_stage = Stage.Round;
		_way.Clear();
		foreach ( var point in _round.Skip( 1 ) ) _way.Enqueue( point );
		_way.Enqueue( _round[0] );
		_goal = _round[0];
		Next();
		_moves = 2;
	}

	void GoAway()
	{
		_stage = Stage.Leaving;
		Firing = false;
		_way.Clear();
		var ways = Mw2MapInfo.Of( Scene )?.WaysOut;
		var at = ways?.Count > 0 ? ways[Game.Random.Int( 0, ways.Count - 1 )] : Centre + (WorldPosition - Centre).WithZ( 0 ).Normal * 9000 + Vector3.Up * 1500;
		_goal = new Waypoint( at, 0, 0, 0, 0 );
		(_speed, _quicken, _stops, _faces, _moves) = (100, 45, false, false, 0);
	}

	protected override void Work( float dt )
	{
		if ( Gone ) return;
		if ( !Caller.IsValid() && _stage is not (Stage.Leaving or Stage.Crashing) ) GoAway();
		Fly( dt );
		if ( !IsValid || Gone || _stage is Stage.Leaving or Stage.Crashing ) return;
		Look();
		Aim( dt );
		WorkRockets();
	}

	void Fly( float dt )
	{
		if ( _stage == Stage.Crashing && _down.Count == 0 ) { Fall( dt ); return; }

		var off = _goal.At + Vector3.Up * Above - WorldPosition;
		if ( _moves && off.Length < (_stops ? 24 : NearEnough) )
		{
			if ( _stage == Stage.Leaving ) { Retire(); return; }
			if ( _stage == Stage.Crashing && _way.Count == 0 ) { Explode(); return; }
			if ( _stage == Stage.Waiting ) GoRound();
			else
			{
				float wait = _stops ? _goal.Wait : 0;
				if ( Next() ) { if ( wait > 0 ) _moves = wait; }
				else if ( _stage == Stage.Coming ) (_stage, _moves) = (Stage.Waiting, 2);
				else GoAway();
			}
			off = _goal.At + Vector3.Up * Above - WorldPosition;
		}

		float away = off.Length, top = _speed * StreakWorld.Mph, quicken = _quicken * StreakWorld.Mph;
		// slowing in time to stop there
		if ( _stops ) top = MathF.Min( top, MathF.Sqrt( 2 * quicken * away ) + 8 );
		var wanted = !_moves && _stage != Stage.Crashing || away < 1 ? Vector3.Zero : off / away * top;
		_velocity += (wanted - _velocity).ClampLength( (_stops ? 2 : 1) * quicken * dt );
		WorldPosition += _velocity * dt;

		float yaw = WorldRotation.Yaw();
		if ( _stage == Stage.Crashing ) yaw += 180 * dt;
		else
		{
			float want = _faces && away < 600 ? _goal.Yaw : _velocity.WithZ( 0 ).Length > 60 ? Rotation.LookAt( _velocity ).Yaw() : yaw;
			yaw += Math.Clamp( MathX.DeltaDegrees( yaw, want ), -YawRate * dt, YawRate * dt );
		}
		var along = Rotation.FromYaw( yaw ).Inverse * _velocity / (60 * StreakWorld.Mph);
		var lean = Rotation.From( Math.Clamp( along.x * 14, -30, 30 ), yaw, Math.Clamp( -along.y * 14, -30, 30 ) );
		WorldRotation = _stage == Stage.Crashing ? lean : Rotation.Slerp( WorldRotation, lean, Math.Clamp( dt * 3, 0, 1 ) );
	}

	// ---- who it goes for -----------------------------------------------------------------------

	GameObject _first, _second, _attacker;
	readonly Dictionary<GameObject, float> _dealtWith = [];
	TimeUntil _look;

	void Look()
	{
		if ( !_look ) return;
		_look = LookEvery;
		var eye = WorldPosition + Vector3.Down * 160 + WorldRotation.Forward * 144;
		// the nearer the worse, and worse again if they have shot it, but less once they have been fired at
		float Threat( GameObject e ) =>
			MathF.Max( (Reach - e.WorldPosition.Distance( WorldPosition )) / Reach * 100 + (e == _attacker ? 100 : 0) - _dealtWith.GetValueOrDefault( e ), 1 );
		var seen = StreakWorld.Enemies( Scene, Caller )
			.Where( e => StreakWorld.IsUp( e ) && e.WorldPosition.Distance( WorldPosition ) < Reach && StreakWorld.Clear( Scene, eye, StreakWorld.MiddleOf( e ), e ) )
			.OrderByDescending( Threat ).Take( 2 ).ToList();
		_first = seen.FirstOrDefault();
		_second = seen.Count > 1 ? seen[1] : null;
		foreach ( var gone in _dealtWith.Keys.Where( k => !k.IsValid() ).ToList() ) _dealtWith.Remove( gone );
	}

	void Dealt( GameObject with )
	{
		if ( with.IsValid() ) _dealtWith[with] = _dealtWith.GetValueOrDefault( with ) + 100;
	}

	// ---- its cannon ------------------------------------------------------------------------------

	float _aimYaw, _aimPitch;
	int _rounds;
	TimeUntil _nextShot, _reloaded;
	TimeSince _turning;
	GameObject _shotAt;
	Vector3 _lastSeen;

	void Aim( float dt )
	{
		if ( StreakWorld.IsUp( _first ) )
		{
			_shotAt = _first;
			_lastSeen = StreakWorld.MiddleOf( _first );
		}
		// a burst that has begun is finished at where they were last seen
		else if ( _rounds <= 0 )
		{
			Firing = false;
			_turning = 0;
			return;
		}

		var muzzle = BoneAt( "tag_flash" ).Position;
		var want = Rotation.LookAt( _lastSeen - muzzle ).Angles();
		_aimYaw += Math.Clamp( MathX.DeltaDegrees( _aimYaw, want.yaw ), -TurnRate * dt, TurnRate * dt );
		_aimPitch += Math.Clamp( want.pitch - _aimPitch, -TurnRate * dt, TurnRate * dt );
		// it reaches only so far round from the nose
		float side = MathX.DeltaDegrees( WorldRotation.Yaw(), _aimYaw );
		if ( MathF.Abs( side ) > TurnSide ) _aimYaw = WorldRotation.Yaw() + Math.Clamp( side, -TurnSide, TurnSide );
		_aimPitch = MathF.Max( _aimPitch, -TurnUp );

		if ( _rounds <= 0 )
		{
			Firing = false;
			if ( !_reloaded ) { _turning = 0; return; }
			if ( MathF.Abs( MathX.DeltaDegrees( _aimYaw, want.yaw ) ) > 2 || MathF.Abs( want.pitch - _aimPitch ) > 2 ) return;
			_rounds = Burst;
			_nextShot = SpinUp;
		}
		_turning = 0;
		Firing = _nextShot <= 0.1f;
		if ( !_nextShot ) return;

		var gun = Content?.GetWeaponData( Cannon );
		_nextShot = MathF.Max( gun?.FireTime ?? 0, 0.05f );
		Struck( gun?.BulletRow ?? 6, StreakWorld.Bullet( this, Caller, muzzle, Rotation.From( _aimPitch, _aimYaw, 0 ).Forward, gun?.Damage ?? 10 ) );
		if ( --_rounds > 0 ) return;
		_reloaded = Reload;
		Dealt( _shotAt );
	}

	// ---- its rockets -----------------------------------------------------------------------------

	int _rockets;
	TimeUntil _another, _nextRocket;

	void WorkRockets()
	{
		// the worse it is hurt the sooner it has another, and the less it waits for the cannon to come round
		float hurry = Taken >= Burning ? 4 : Taken >= Armor ? 2 : 1;
		if ( _rockets >= MostRockets ) _another = RocketBack / hurry;
		else if ( _another )
		{
			_rockets++;
			_another = RocketBack / hurry;
		}
		if ( _rockets <= 0 || !_nextRocket ) return;
		var target = CanHit( _second ) ? _second : _turning > 2 / hurry && CanHit( _first ) ? _first : null;
		if ( target is null ) return;
		_rockets--;
		_nextRocket = RocketEvery;
		Dealt( target );
		var from = BoneAt( "tag_store_r_2" ).Position;
		var gun = Content?.GetWeaponData( Rocket );
		Hear( gun?.Sounds.GetValueOrDefault( "fire_world" ), from );
		Show( gun?.WorldFlash, from, WorldRotation.Forward );
		Cod4Rocket.Fire( this, Rocket, from, StreakWorld.MiddleOf( target ) );
	}

	bool CanHit( GameObject target ) => StreakWorld.IsUp( target ) && (target.WorldPosition - WorldPosition).Normal.Dot( WorldRotation.Forward ) >= RocketCone;

	// ---- seen and heard --------------------------------------------------------------------------

	TimeUntil _shotHeard, _flash, _puff;

	/// <summary>Its trails are single puffs, which the script lets off twenty times a second.</summary>
	void Smoke()
	{
		if ( !_puff || Taken < Armor ) return;
		_puff = 0.05f;
		void Puff( string effect, string bone ) => IWFx.Play( Scene, Content, effect, BoneAt( bone ) );
		Puff( Down ? "fire/fire_smoke_trail_l" : Taken >= Burning ? "smoke/smoke_trail_black_heli" : "smoke/smoke_trail_white_heli", "tag_engine_left" );
		if ( Down ) Puff( "smoke/smoke_trail_white_heli", "tail_rotor_jnt" );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsValid || Application.IsDedicatedServer ) return;
		Smoke();
		if ( !Firing ) return;
		var gun = Content?.GetWeaponData( Cannon );
		if ( _shotHeard )
		{
			_shotHeard = 0.05f;
			PlayShot( gun?.Sounds.GetValueOrDefault( "fire_world" ), BoneAt( "tag_flash" ).Position );
		}
		if ( !_flash ) return;
		_flash = 0.1f;
		IWFx.Play( Scene, Content, gun?.WorldFlash, BoneAt( "tag_flash" ), PointOn( "tag_flash" ) );
	}

	// ---- being shot down ---------------------------------------------------------------------------

	bool _reeled;

	/// <summary>Once it is on its way off nothing more is done to it.</summary>
	protected override float Felt( in DamageInfo damage )
	{
		if ( _stage is Stage.Leaving or Stage.Crashing ) return 0;
		_attacker = damage.Attacker;
		return base.Felt( damage );
	}

	protected override void Hurt()
	{
		Hear( "cobra_helicopter_hit", WorldPosition );
		if ( !_reeled && Taken >= Armor )
		{
			_reeled = true;
			// hurt this badly it makes its round at once
			if ( _stage is Stage.Coming or Stage.Waiting ) GoRound();
		}
	}

	internal override void BringDown()
	{
		if ( Gone || _stage == Stage.Crashing ) return;
		_stage = Stage.Crashing;
		_crashing = 0;
		Taken = MaxHealth;
		Firing = false;
		Show( "explosions/aerial_explosion", BoneAt( "tail_rotor_jnt" ).Position, Vector3.Up );
		GoOff( "explosions/aerial_explosion_large", "cobra_helicopter_secondary_exp", BoneAt( "tag_engine_left" ).Position, Vector3.Up, 0, 0, 0, 0 );
		Down = true;
		EngineSound = "cobra_helicopter_dying_loop";

		// the level has a way down for it
		_way.Clear();
		foreach ( var point in _down ) _way.Enqueue( point );
		if ( _way.Count == 0 ) return;
		_goal = _way.Dequeue();
		(_speed, _quicken) = (50, 25);
		Next();
		(_stops, _faces) = (false, false);
	}

	/// <summary>Where the level has no way down for it, it spins to the ground.</summary>
	void Fall( float dt )
	{
		_velocity = (_velocity * (1 - 0.3f * dt) + Vector3.Down * 260 * dt).ClampLength( 1200 );
		var next = WorldPosition + _velocity * dt;
		var tr = Scene.Trace.Sphere( 60, WorldPosition, next ).WithoutTags( "trigger", "playerclip", "debris", "player", "npc", StreakWorld.Tag ).Run();
		if ( tr.Hit && !tr.StartedSolid || _crashing > 8 ) { Explode(); return; }
		WorldPosition = next;
		WorldRotation = Rotation.FromYaw( 180 * dt ) * WorldRotation;
	}

	void Explode()
	{
		Gone = true;
		GoOff( "explosions/helicopter_explosion_cobra", "cobra_helicopter_crash", WorldPosition, Vector3.Up, 0, 0, 0, 0 );
		GameObject.Destroy();
	}
}

/// <summary>One of the helicopter's rockets, on its way straight at where somebody was.</summary>
[Hide]
public sealed class Cod4Rocket : Mw2Streak
{
	[Property, Sync( SyncFlags.FromHost )] public string Weapon { get; set; }

	IWFx.Instance _trail;
	TimeSince _flown;

	internal static void Fire( Mw2Streak from, string weapon, Vector3 at, Vector3 target ) =>
		Make<Cod4Rocket>( from.Scene, from.Caller, "Rocket", new Transform( at, Rotation.LookAt( target - at ) ), r => (r.GameIdent, r.Weapon) = (from.GameIdent, weapon) );

	protected override void OnStart()
	{
		_flown = 0;
		if ( Content?.GetWeaponData( Weapon )?.Launched is not { } shot || Content.LoadModel( shot.Model ) is not { } model ) return;
		var renderer = AddComponent<ModelRenderer>();
		renderer.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		renderer.Model = model;
		renderer.LodOverride = 0;
		if ( !Application.IsDedicatedServer ) _trail = IWFx.Play( Scene, Content, shot.Trail, WorldTransform, GameObject );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( Content?.GetWeaponData( Weapon ) is not { Launched: { } shot } gun || _flown > 5 ) { GameObject.Destroy(); return; }
		var next = WorldPosition + WorldRotation.Forward * shot.Speed * Time.Delta;
		var tr = Scene.Trace.Ray( WorldPosition, next ).WithoutTags( "trigger", "playerclip", "bulletclip", "debris", StreakWorld.Tag ).UseHitboxes().Run();
		if ( !tr.Hit || tr.StartedSolid ) { WorldPosition = next; return; }
		var at = tr.EndPosition + tr.Normal * 4;
		int surface = IWSurface.Of( tr );
		Struck( shot.ImpactRow, at, tr.Normal, surface );
		var sound = "rocket_explode_" + Contents.SurfaceTypes[Math.Clamp( surface, 0, Contents.SurfaceTypes.Length - 1 )];
		Hear( Content.PickAlias( sound, GameSounds ) is null ? "rocket_explode_default" : sound, at );
		StreakWorld.Blast( this, Caller, at, gun.ExplosionRadius, gun.ExplosionDamage, gun.ExplosionMinDamage );
		GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		_trail?.End();
		base.OnDestroy();
	}
}
