using IWEngine.Formats;
using Sandbox.Rendering;

namespace IWEngine.IW4;

/// <summary>
/// A helicopter called in, which goes round the level: the attack helicopter and the Pave Low fire at whoever they see, and
/// the chopper gunner's gun is in the hands of whoever called it in.
/// </summary>
[Title( "Modern Warfare 2 Helicopter" ), Hide]
public sealed class Mw2Helicopter : Mw2Craft, IRidden
{
	const float Reach = 3500, LookEvery = 0.5f, LeaveSpeed = 100 * StreakWorld.Mph;
	/// <summary>The gunner's gun: its time between shots, what a hit does, and what its burst does about it.</summary>
	// the weapon's 0.08 between shots is counted down a twentieth of a second at a time, and the next shot goes the step after
	// it has run out: three steps in all
	static float GunnerEvery => (MathF.Ceiling( (GunnerGun?.FireTime ?? 0.08f) / 0.05f - 0.001f ) + 1) * 0.05f;
	static WeaponData GunnerGun => Gun( "cobra_player_minigun_mp" );
	/// <summary>What its bullets do against the 75 the game gives them, which felt weak: short of killing a player with one.</summary>
	const float GunnerStrength = 1.3f;
	/// <summary>The round flown where the level has none of its own.</summary>
	const float PlainRadius = 2200, PlainHeight = 1300;
	/// <summary>
	/// How far above the level's round they fly, as a helicopter hangs below what its round is given for, and how much room
	/// they keep about them. The gunner goes higher, to see over the roofs.
	/// </summary>
	const float Lift = 150, GunnerLift = 500, Room = 350;

	enum Stage { Coming, Round, Leaving, Falling }

	[Property, Sync( SyncFlags.FromHost )] public StreakKind Kind { get; set; }
	[Property] public Vector3 Centre { get; set; }
	[Sync( SyncFlags.FromHost )] bool Firing { get; set; }
	[Sync( SyncFlags.FromHost )] bool Leaving { get; set; }
	[Sync( SyncFlags.FromHost )] float Left { get; set; }

	bool IsGunner => Kind == StreakKind.Gunner;
	bool IsPaveLow => Kind == StreakKind.PaveLow;
	float StayTime => IsGunner ? 40 : 60;

	Stage _stage;
	readonly Queue<Vector3> _way = new();
	List<Vector3> _round = [];
	int _at;
	Vector3 _velocity, _goal;
	TimeSince _came = 0, _falling;
	float _topSpeed = 40 * StreakWorld.Mph;
	int _flares;
	bool _whiteSmoke, _blackSmoke;

	protected override IEnumerable<(string Effect, string Bone)> Trails => IsPaveLow
		? [("misc/aircraft_light_wingtip_green", "tag_light_l_wing1"), ("misc/aircraft_light_wingtip_red", "tag_light_r_wing1"), ("misc/aircraft_light_red_blink", "tag_light_belly"), ("misc/aircraft_light_white_blink", "tag_light_tail")]
		: [("misc/aircraft_light_wingtip_green", "tag_light_l_wing"), ("misc/aircraft_light_wingtip_red", "tag_light_r_wing"), ("misc/aircraft_light_red_blink", "tag_light_belly"), ("misc/aircraft_light_white_blink", "tag_light_tail")];

	internal override bool HiddenFromCaller => IsGunner;

	internal static void Call( Scene scene, GameObject caller, StreakKind kind, Vector3 at )
	{
		var info = Mw2MapInfo.Of( scene );
		var centre = StreakWorld.Middle( scene, at );
		var way = info?.RandomWayIn() ?? [];
		// the game has places for the gunner to hover at on some levels, but they are down among the houses
		var lift = Vector3.Up * (kind == StreakKind.Gunner ? GunnerLift : Lift);
		List<Vector3> round = info is null ? [] : info.Round.Select( p => p + lift ).ToList();
		way = way.Select( p => p + lift ).ToList();
		if ( round.Count < 2 )
		{
			round = PlainRound( scene, centre );
		}
		RiseOver( scene, round );
		if ( way.Count == 0 ) way = [round[0] + (round[0] - centre).WithZ( 0 ).Normal * 9000 + Vector3.Up * 300];

		var start = new Transform( way[0], Rotation.LookAt( (centre - way[0]).WithZ( 0 ) ) );
		Make<Mw2Helicopter>( scene, caller, Streaks.Of( kind ).Title, start, h =>
		{
			h.Kind = kind;
			h.Centre = centre;
			(h.ModelName, h.Vehicle, h.MaxHealth, h._flares) = kind switch
			{
				StreakKind.PaveLow => ("vehicle_pavelow", "pavelow_mp", 3000, 1),
				StreakKind.Gunner => ("vehicle_apache_mp", "cobra_minigun_mp", 1500, 1),
				_ => ("vehicle_cobra_helicopter_fly_low", "cobra_mp", 1500, 0),
			};
			foreach ( var point in way.Skip( 1 ) ) h._way.Enqueue( point );
			h._round = round;
			h._at = round.IndexOf( round.OrderBy( p => p.Distance( way[^1] ) ).First() );
		} );
	}

	/// <summary>A ring of points clear of what stands below them, under the sky's roof if there is one.</summary>
	internal static List<Vector3> PlainRound( Scene scene, Vector3 centre )
	{
		float roof = StreakWorld.Ceiling( scene, centre ) - 200;
		return Enumerable.Range( 0, 8 ).Select( i =>
		{
			var point = centre + Rotation.FromYaw( i * 45 ).Forward * PlainRadius;
			float ground = MathF.Max( StreakWorld.Ground( scene, point, out _ ).z, centre.z );
			return point.WithZ( MathF.Min( ground + PlainHeight, MathF.Max( roof, centre.z + 400 ) ) );
		} ).ToList();
	}

	/// <summary>Raises the round over whatever of the level stands in its way. Where no height would do, it is left as it is.</summary>
	internal static void RiseOver( Scene scene, List<Vector3> round )
	{
		for ( int i = 0; i < round.Count; i++ )
		{
			int next = (i + 1) % round.Count;
			for ( float more = 0; more <= 1500; more += 250 )
			{
				var up = Vector3.Up * more;
				var tr = scene.Trace.Sphere( Room, round[i] + up, round[next] + up ).WithoutTags( "trigger", "playerclip", "bulletclip", "debris", "player", "playercontroller", "npc", StreakWorld.Tag ).Run();
				if ( tr.Hit && !StreakWorld.IsSky( tr ) ) continue;
				(round[i], round[next]) = (round[i] + up, round[next] + up);
				break;
			}
		}
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( Networking.IsHost )
		{
			_goal = _way.Count > 0 ? _way.Dequeue() : _round[_at];
			_velocity = WorldRotation.Forward * _topSpeed;
			Left = StayTime;
		}
		_look = WorldRotation.Angles().WithPitch( 25 ).WithRoll( 0 );
		if ( IsGunner && Mine ) Mw2RideView.Begin( Caller.GetComponent<PlayerController>(), this );
	}

	// ---- flying ------------------------------------------------------------------------------

	protected override void Work( float dt )
	{
		if ( Gone ) return;
		if ( _stage == Stage.Falling ) { Fall( dt ); return; }

		float away = WorldPosition.Distance( _goal );
		switch ( _stage )
		{
			case Stage.Coming:
				if ( away > 400 ) break;
				if ( _way.Count > 0 ) { _goal = _way.Dequeue(); break; }
				_stage = Stage.Round;
				_came = 0;
				_goal = _round[_at];
				break;

			case Stage.Round:
				Left = MathF.Max( StayTime - _came, 0 );
				if ( Left <= 0 || !Caller.IsValid() ) { GoAway(); break; }
				if ( away > 250 ) break;
				_at = (_at + 1) % _round.Count;
				_goal = _round[_at];
				_topSpeed = Game.Random.Float( 30, 50 ) * StreakWorld.Mph * (IsPaveLow ? 0.5f : 1);
				break;

			case Stage.Leaving:
				if ( away < 1000 ) { Retire(); return; }
				break;
		}

		// it slows to a quarter while it is firing at somebody who is not hurting it, and to stop where it is going
		float top = _stage == Stage.Leaving ? LeaveSpeed : _topSpeed;
		if ( _stage == Stage.Round && !IsGunner && _target.IsValid() && _hurt > 3 ) top *= 0.25f;
		var wanted = away < 1 ? Vector3.Zero : (_goal - WorldPosition) / away * top;
		float quicken = (_stage == Stage.Leaving ? 40 : 25) * StreakWorld.Mph * (IsPaveLow ? 0.5f : 1);
		_velocity += (wanted - _velocity).ClampLength( quicken * dt );
		WorldPosition += _velocity * dt;

		var face = _stage == Stage.Round && _target.IsValid() && !IsGunner && !IsPaveLow ? _target.WorldPosition - WorldPosition : _velocity;
		// the gunner sits with the level to the left
		if ( IsGunner && _stage == Stage.Round ) face = Rotation.FromYaw( 90 ) * (Centre - WorldPosition).WithZ( 0 );
		Turn( face, dt );
		if ( _stage == Stage.Round && !IsGunner ) Fight( dt );
		else if ( !IsGunner ) Firing = false;
	}

	void Turn( Vector3 face, float dt )
	{
		float yaw = WorldRotation.Yaw();
		if ( face.WithZ( 0 ).Length > 5 ) yaw += Math.Clamp( MathX.DeltaDegrees( yaw, Rotation.LookAt( face ).Yaw() ), -70 * dt, 70 * dt );
		var along = Rotation.FromYaw( yaw ).Inverse * _velocity / (50 * StreakWorld.Mph);
		var lean = Rotation.From( Math.Clamp( along.x * 12, -14, 14 ), yaw, Math.Clamp( -along.y * 12, -14, 14 ) );
		WorldRotation = Rotation.Slerp( WorldRotation, lean, Math.Clamp( dt * 3, 0, 1 ) );
	}

	void GoAway()
	{
		_stage = Stage.Leaving;
		Leaving = true;
		Firing = false;
		var ways = Mw2MapInfo.Of( Scene )?.WaysOut;
		_goal = ways?.Count > 0 ? ways[Game.Random.Int( 0, ways.Count - 1 )] : Centre + (WorldPosition - Centre).WithZ( 0 ).Normal * 14000 + Vector3.Up * 2500;
	}

	// ---- its own guns --------------------------------------------------------------------------

	GameObject _target;
	TimeUntil _nextLook, _nextShot;
	TimeSince _hurt = 100;
	int _shots;
	float _astray;

	void Fight( float dt )
	{
		var eye = WorldPosition + Vector3.Down * 120;
		if ( _nextLook )
		{
			_nextLook = LookEvery;
			bool Seen( GameObject e ) => e.WorldPosition.Distance( WorldPosition ) < Reach && StreakWorld.Clear( Scene, eye, StreakWorld.MiddleOf( e ), e );
			if ( !StreakWorld.IsUp( _target ) || !Seen( _target ) )
			{
				var last = _target;
				_target = StreakWorld.Enemies( Scene, Caller ).OrderBy( e => e.WorldPosition.Distance( WorldPosition ) ).FirstOrDefault( Seen );
				if ( _target is not null && _target != last ) StartBurst( 0.5f );
			}
		}
		if ( !StreakWorld.IsUp( _target ) ) { Firing = false; return; }

		var gun = Muzzle( _target ).Position;
		var to = StreakWorld.MiddleOf( _target ) - gun;
		// the gun under the nose only reaches so far round; the Pave Low's are at its doors
		bool bears = IsPaveLow || MathF.Abs( MathX.DeltaDegrees( WorldRotation.Yaw(), Rotation.LookAt( to ).Yaw() ) ) < 60;
		Firing = bears && _shots > 0 && _nextShot <= 0.15f;
		if ( !Firing || !_nextShot ) return;
		float every = IsPaveLow ? 0.1f : 0.05f;
		_nextShot = every;

		// each burst starts off the mark and closes on it
		_astray = MathF.Max( _astray - 5, 8 );
		var aim = to + Vector3.Random * _astray;
		var name = IsPaveLow ? "pavelow_minigun_mp" : "cobra_20mm_mp";
		var weapon = Gun( name );
		float damage = DamageAt( weapon, to.Length, IsPaveLow ? 40 : 10 );
		var tr = StreakWorld.Bullet( this, Caller, gun, aim.Normal, damage );
		Traced( name, gun, tr.EndPosition );
		Struck( weapon?.ImpactKind ?? 4, tr );
		if ( --_shots <= 0 ) StartBurst( IsPaveLow ? Game.Random.Float( 1, 2 ) : Game.Random.Float( 0.5f, 2 ) );
	}

	void StartBurst( float after )
	{
		_shots = IsPaveLow ? Game.Random.Int( 40, 80 ) : 40;
		_astray = 96;
		_nextShot = after;
	}

	/// <summary>Where it fires from: for the Pave Low whichever door the target is on the side of.</summary>
	Transform Muzzle( GameObject target )
	{
		if ( !IsPaveLow ) return BoneAt( "tag_flash" );
		bool left = !target.IsValid() || (WorldRotation.Inverse * (target.WorldPosition - WorldPosition)).y > 0;
		return BoneAt( left ? "tag_gunner_left" : "tag_gunner_right" );
	}

	Mw2GunSound _gun;
	TimeUntil _flash;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsValid ) return;
		if ( IsGunner ) { WorkGunner(); return; }
		_gun ??= IsPaveLow ? new Mw2GunSound( "pavelow_mg_loop", "pavelow_mg_cooldown" ) : new Mw2GunSound( "weap_cobra_20mm_fire_npc", null );
		_gun.Work( Firing, WorldPosition );
		if ( !Firing ) return;
		foreach ( var bone in IsPaveLow ? (string[])["tag_gunner_left", "tag_gunner_right"] : ["tag_flash"] )
		{
			var at = BoneAt( bone );
			if ( IsPaveLow ) at.Rotation = WorldRotation * Rotation.FromYaw( bone == "tag_gunner_left" ? 90 : -90 );
			TimeUntil now = _flash;
			Mw2GunSound.Flash( Scene, ref now, "muzzleflashes/cobra_20mm_flash_mp", at, null );
		}
		if ( _flash ) _flash = 0.1f;
	}

	// ---- in the gunner's hands -----------------------------------------------------------------

	Angles _look;
	bool _blackHot;
	RealTimeUntil _nextPull = 0;

	bool IRidden.Riding => IsValid && !Gone && !Leaving && Taken < MaxHealth;
	string IRidden.Vision => _blackHot ? Mw2RideView.BlackHot : Mw2RideView.WhiteHot;
	float IRidden.ComesUp => 3;

	void IRidden.Steer( Angles look )
	{
		_look.yaw += look.yaw * 0.6f;
		_look.pitch = Math.Clamp( _look.pitch + look.pitch * 0.6f, -5, 89 );
	}

	Vector3 Seat => BoneAt( "tag_player" ).Position + Vector3.Down * 30;

	void IRidden.Place( ref Vector3 position, ref Rotation rotation, ref float fov ) => (position, rotation, fov) = (Seat, _look.ToRotation(), 55);

	void IRidden.Draw( HudPainter hud, Vector2 screen, float unit )
	{
		Mw2RideView.DrawTargets( hud, Scene, Caller, screen, unit );
		Mw2RideView.DrawMiddle( hud, "viper_overlay_mp", screen / 2, 854 * unit, 480 * unit );
		// which way it is looked, over the top
		Mw2RideView.DrawHeading( hud, new Rect( screen.x / 2 - 200 * unit, screen.y / 2 - 190 * unit, 400 * unit, 20 * unit ), (Mw2MapInfo.Of( Scene )?.NorthYaw ?? 90) - _look.yaw );
		float tall = 0.625f * Mw2Text.MenuScale * unit;
		Mw2Text.Draw( hud, Mw2Text.Say( "AC130_HUD_WEAPON_25MM", "25 mm" ), new Vector2( Mw2RideView.Edge * unit, screen.y - 30 * unit ), tall, Color.White );
	}

	/// <summary>At the gunner's own machine.</summary>
	void WorkGunner()
	{
		if ( !Mine || !((IRidden)this).Riding ) return;
		if ( Mw2RideView.Local is null )
		{
			if ( !_toldToLeave ) HostLeave();
			_toldToLeave = true;
			return;
		}
		if ( Input.Pressed( "use" ) ) _blackHot = !_blackHot;
		if ( !Input.Down( "attack1" ) || _nextPull > 0 ) return;
		_nextPull = GunnerEvery;
		PlayShot( GunnerGun?.Sounds.GetValueOrDefault( "fire" ) );
		IWShake.Add( Scene, WorldPosition, 0.2f, 1, 1000 );
		HostFire( _look.ToRotation().Forward );
	}

	bool _toldToLeave;

	/// <summary>The tablet has been put away, and there is nobody at the gun any more.</summary>
	[Rpc.Host]
	void HostLeave()
	{
		if ( Gone || _stage is Stage.Leaving or Stage.Falling || !Caller.IsValid() || Caller.Network.Owner is { } owner && Rpc.Caller != owner ) return;
		GoAway();
	}

	TimeSince _fired = 10;
	float _allowed = 4;

	[Rpc.Host]
	void HostFire( Vector3 way )
	{
		if ( !IsGunner || Gone || Leaving || !Caller.IsValid() || Caller.Network.Owner is { } owner && Rpc.Caller != owner ) return;
		// shots may come bunched together, but no faster than the gun fires
		_allowed = MathF.Min( _allowed + _fired / GunnerEvery, 4 );
		_fired = 0;
		if ( _allowed < 1 ) return;
		_allowed--;

		if ( GunnerGun is not { } gun ) return;
		way = StreakWorld.Stray( way.Normal, 0.15f );
		var tr = StreakWorld.Bullet( this, Caller, Seat, way, gun.Damage * GunnerStrength, 30000, true );
		Traced( "cobra_player_minigun_mp", BoneAt( "tag_flash" ).Position, tr.EndPosition );
		GunnerShot( Seat );
		// its file has numbers for a blast too, but the game only makes one of them for shells, and this fires bullets
		Struck( gun.ImpactKind, tr );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void GunnerShot( Vector3 at )
	{
		if ( Mine ) return;
		PlayShot( GunnerGun?.Sounds.GetValueOrDefault( "fire_world" ), at );
		IWFx.Play( Scene, Mw2Mount.Current, "muzzleflashes/cobra_20mm_flash_mp", BoneAt( "tag_flash" ), PointOn( "tag_flash" ) );
	}

	// ---- coming down ---------------------------------------------------------------------------

	protected override float Felt( in DamageInfo damage )
	{
		if ( _stage == Stage.Falling ) return 0;
		bool blast = damage.Tags.Has( "explosion" ) || damage.Tags.Has( "blast" );
		if ( !blast || damage.Damage < 100 ) return base.Felt( damage );
		// a rocket brings it down outright, but for those its flares draw off
		if ( _flares > 0 )
		{
			_flares--;
			Show( "misc/flares_cobra", BoneAt( "tag_flare" ).Position, Vector3.Down );
			return 0;
		}
		return MaxHealth;
	}

	protected override void Hurt()
	{
		_hurt = 0;
		Hear( "cobra_helicopter_hit", WorldPosition );
		if ( !_whiteSmoke && Taken > MaxHealth * 0.33f )
		{
			_whiteSmoke = true;
			Trail( "smoke/smoke_trail_white_heli_emitter", "tag_engine_left" );
		}
		if ( !_blackSmoke && Taken > MaxHealth * 0.66f )
		{
			_blackSmoke = true;
			Trail( "smoke/smoke_trail_black_heli_emitter", "tag_engine_left" );
		}
	}

	internal override void BringDown()
	{
		if ( Gone || _stage == Stage.Falling ) return;
		_stage = Stage.Falling;
		_falling = 0;
		Taken = MaxHealth;
		Firing = false;
		Trail( "fire/fire_smoke_trail_l_emitter", "tag_engine_left" );
		GoOff( "explosions/helicopter_explosion_secondary_small", "cobra_helicopter_secondary_exp", BoneAt( "tag_engine_left" ).Position, Vector3.Up, 0, 0, 0, 0 );
		EngineSound = "cobra_helicopter_dying_loop";
	}

	/// <summary>It spins as it goes down, and blows up on what it meets.</summary>
	void Fall( float dt )
	{
		_velocity = (_velocity * (1 - 0.3f * dt) + Vector3.Down * 260 * dt).ClampLength( 1200 );
		var next = WorldPosition + _velocity * dt;
		var tr = Scene.Trace.Sphere( 60, WorldPosition, next ).WithoutTags( "trigger", "playerclip", "debris", "player", "npc", StreakWorld.Tag ).Run();
		if ( tr.Hit && !tr.StartedSolid || _falling > 8 )
		{
			Gone = true;
			string effect = IsPaveLow ? "explosions/helicopter_explosion_pavelow" : IsGunner ? "explosions/helicopter_explosion_apache" : "explosions/helicopter_explosion_cobra_low";
			GoOff( effect, "cobra_helicopter_crash", WorldPosition, Vector3.Up, 0.6f, 1.2f, 3000, 600 );
			StreakWorld.Blast( this, Caller, WorldPosition, 400, 200, 20 );
			GameObject.Destroy();
			return;
		}
		WorldPosition = next;
		WorldRotation = Rotation.FromYaw( 180 * dt ) * WorldRotation;
	}

	protected override void OnDestroy()
	{
		_gun?.Stop();
		base.OnDestroy();
	}
}
