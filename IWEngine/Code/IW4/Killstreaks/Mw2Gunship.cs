using IWEngine.Formats;
using Sandbox.Rendering;

namespace IWEngine.IW4;

/// <summary>
/// The AC130: a gunship going round the level, with its three guns in the hands of whoever called it in. The second
/// trigger goes to the next gun and use turns the picture over between white hot and black hot.
/// </summary>
[Title( "Modern Warfare 2 AC130" ), Hide]
public sealed class Mw2Gunship : Mw2Craft, IRidden
{
	/// <summary>How long it stays, how long once round takes, and how far out and up from the middle of the level it is.</summary>
	const float StayTime = 40, TurnTime = 70, Out = 4566, Up = 4212, LeaveTime = 12;
	/// <summary>How far the guns turn from the middle of the level.</summary>
	const float LookLimit = 35;

	/// <param name="Data">What the game's own file says of it.</param>
	sealed record Cannon( string Overlay, WeaponData Data, string Muzzle, string Flash, float Kick, (float Scale, float Time, float Reach) Quake )
	{
		internal string Sound( string what ) => Data.Sounds.GetValueOrDefault( what );
	}

	Cannon[] _guns;
	Cannon[] Guns => _guns ??=
	[
		new( "ac130_overlay_105mm", Gun( "ac130_105mm_mp" ) ?? new(), "tag_flash_105mm", "muzzleflashes/ac130_105mm", 0.2f, (0.4f, 1, 3500) ),
		new( "ac130_overlay_40mm", Gun( "ac130_40mm_mp" ) ?? new(), "tag_flash_40mm", "muzzleflashes/ac130_40mm", 0.1f, (0.2f, 0.5f, 2000) ),
		new( "ac130_overlay_25mm", Gun( "ac130_25mm_mp" ) ?? new(), "tag_flash_25mm", null, 0, (0, 0, 0) ),
	];

	[Property, Sync( SyncFlags.FromHost )] public Vector3 Centre { get; set; }
	[Sync( SyncFlags.FromHost )] float Angle { get; set; }
	[Sync( SyncFlags.FromHost )] bool Leaving { get; set; }
	[Sync( SyncFlags.FromHost )] float Left { get; set; }
	[Property] public float Height { get; set; }

	TimeSince _came, _left;
	int _flares = 2;
	Vector3 _away;
	TimeUntil _cloud;

	internal override bool HiddenFromCaller => true;

	internal static void Call( Scene scene, GameObject caller, Vector3 at )
	{
		var centre = StreakWorld.Middle( scene, at );
		float height = MathF.Max( MathF.Min( Up, StreakWorld.Ceiling( scene, centre ) - centre.z - 200 ), 600 );
		Make<Mw2Gunship>( scene, caller, "AC130", new Transform( centre + Vector3.Up * height ), g =>
		{
			(g.ModelName, g.EngineSound, g.MaxHealth) = ("vehicle_ac130_coop", "veh_ac130_ext_dist", 1000);
			(g.Centre, g.Height, g.Angle, g.Left) = (centre, height, Game.Random.Float( 0, 360 ), StayTime);
			g.Circle();
		} );
	}

	protected override void OnStart()
	{
		base.OnStart();
		_came = 0;
		_cloud = Game.Random.Float( 10, 25 );
		if ( !Mine ) return;
		for ( int i = 0; i < Guns.Length; i++ ) _rounds[i] = Guns[i].Data.ClipSize;
		_hum = PlayInHead( "ambient_ac130_int" );
		Mw2RideView.Begin( Caller.GetComponent<PlayerController>(), this );
	}

	void Circle()
	{
		// as far out as it is high, or it could not see down into a low sky's level
		float out_ = Out * MathF.Min( 1, Height / Up * 1.2f );
		var side = Rotation.FromYaw( Angle ).Forward;
		WorldPosition = Centre + side * out_ + Vector3.Up * Height;
		// the guns are on its left, and it goes round leaning on them
		WorldRotation = Rotation.LookAt( Vector3.Cross( Vector3.Up, side ) ) * Rotation.FromRoll( -15 );
	}

	protected override void Work( float dt )
	{
		Land();
		if ( Gone ) return;
		if ( Leaving )
		{
			WorldPosition += _away * dt;
			if ( _left > LeaveTime ) Retire();
			return;
		}
		Angle += 360 / TurnTime * dt;
		Left = MathF.Max( StayTime - _came, 0 );
		Circle();
		if ( Left > 0 && Caller.IsValid() ) return;
		Leaving = true;
		_left = 0;
		_away = WorldRotation.Right.WithZ( 0.1f ).Normal * 1700;
	}

	/// <summary>The tablet has been put away, and there is nobody at the guns any more.</summary>
	[Rpc.Host]
	void HostLeave()
	{
		if ( !Caller.IsValid() || Caller.Network.Owner is { } owner && Rpc.Caller != owner ) return;
		_left = 0;
		_came = StayTime;
	}

	// ---- shells ------------------------------------------------------------------------------

	/// <summary>Shells on their way down, with when each lands.</summary>
	readonly List<(float Time, int Gun, Vector3 From, Vector3 Way)> _shells = [];
	readonly float[] _readyAt = new float[3];

	[Rpc.Host]
	void HostFire( int gun, Vector3 way )
	{
		if ( Gone || Leaving || gun < 0 || gun >= Guns.Length || !Caller.IsValid() || Caller.Network.Owner is { } owner && Rpc.Caller != owner ) return;
		// a little leeway for shots that come bunched together
		if ( Time.Now < _readyAt[gun] - 0.15f ) return;
		var g = Guns[gun];
		_readyAt[gun] = MathF.Max( _readyAt[gun], Time.Now - 0.15f ) + (g.Data.ClipSize > 1 ? g.Data.FireTime : g.Data.ReloadTime);
		var tr = ShellPath( WorldPosition, way.Normal );
		_shells.Add( (Time.Now + tr.Distance / MathF.Max( g.Data.ProjectileSpeed, 1 ), gun, WorldPosition, way.Normal) );
		Fired( gun, WorldPosition, way.Normal, tr.Distance );
	}

	SceneTraceResult ShellPath( Vector3 from, Vector3 way ) =>
		Scene.Trace.Ray( from, from + way * 30000 ).WithoutTags( "trigger", "playerclip", "debris", StreakWorld.Tag ).UseHitboxes().Run();

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Fired( int gun, Vector3 from, Vector3 way, float distance )
	{
		if ( Application.IsDedicatedServer || gun < 0 || gun >= Guns.Length ) return;
		Trace( Guns[gun], from, way, distance );
		if ( Mine ) return;
		PlayShot( Guns[gun].Sound( "fire_world" ), WorldPosition );
		if ( Guns[gun].Flash is { } flash ) IWFx.Play( Scene, Mw2Mount.Current, flash, BoneAt( Guns[gun].Muzzle ), PointOn( Guns[gun].Muzzle ) );
	}

	/// <summary>The shells seen on their way down at this machine.</summary>
	readonly List<(GameObject Shell, IWFx.Instance Tracer, Vector3 From, Vector3 Way, float Speed, float Distance, TimeSince Since)> _seen = [];

	void Trace( Cannon gun, Vector3 from, Vector3 way, float distance )
	{
		var shell = new GameObject( true, "shell" );
		shell.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		shell.WorldTransform = new Transform( from, Rotation.LookAt( way ) );
		_seen.Add( (shell, IWFx.Play( Scene, Mw2Mount.Current, gun.Data.ShellTrail, shell.WorldTransform, shell ), from, way, MathF.Max( gun.Data.ProjectileSpeed, 1 ), distance, 0) );
	}

	void MoveShells()
	{
		for ( int i = _seen.Count - 1; i >= 0; i-- )
		{
			var (shell, tracer, from, way, speed, distance, since) = _seen[i];
			float gone = since * speed;
			if ( gone < distance && shell.IsValid() ) { shell.WorldPosition = from + way * gone; continue; }
			tracer?.End();
			shell?.Destroy();
			_seen.RemoveAt( i );
		}
	}

	/// <summary>The shells whose time has come go off at whatever is in their way by now.</summary>
	void Land()
	{
		for ( int i = _shells.Count - 1; i >= 0; i-- )
		{
			var (time, gun, from, way) = _shells[i];
			if ( Time.Now < time ) continue;
			_shells.RemoveAt( i );
			var g = Guns[gun];
			var tr = ShellPath( from, way );
			if ( !tr.Hit ) continue;
			var at = tr.EndPosition + tr.Normal * 4;
			if ( g.Data.ShellBlast is null ) Struck( g.Data.ImpactKind, at, tr.Normal, IWSurface.Of( tr ) );
			else GoOff( g.Data.ShellBlast, g.Data.ShellSound, at, tr.Normal, g.Quake.Scale, g.Quake.Time, g.Quake.Reach, gun == 0 ? 600 : 0 );
			// whoever it strikes takes the shell itself as well
			if ( StreakWorld.IsPerson( tr.GameObject ) ) StreakWorld.Bullet( this, Caller, from, way, g.Data.Damage, 30000, true );
			StreakWorld.Blast( this, Caller, at, g.Data.ExplosionRadius, g.Data.ExplosionDamage, g.Data.ExplosionMinDamage );
		}
	}

	// ---- in the gunner's hands -----------------------------------------------------------------

	readonly int[] _rounds = new int[3];
	readonly TimeUntil[] _loaded = new TimeUntil[3];
	int _gun;
	TimeUntil _next;
	TimeSince _shot = 10;
	Angles _turned;
	bool _blackHot, _toldToLeave;
	SoundHandle _hum;

	bool IRidden.Riding => IsValid && !Gone && !Leaving;
	string IRidden.Vision => _blackHot ? Mw2RideView.BlackHot : Mw2RideView.WhiteHot;
	float IRidden.ComesUp => 1;

	void IRidden.Steer( Angles look )
	{
		float slow = Guns[_gun].Data.AimFov / 65;
		_turned.yaw = Math.Clamp( _turned.yaw + look.yaw * slow, -LookLimit, LookLimit );
		_turned.pitch = Math.Clamp( _turned.pitch + look.pitch * slow, -LookLimit, LookLimit );
	}

	/// <summary>Which way the guns point: at the middle of the level, and off that by as much as they are turned.</summary>
	Rotation Bearing
	{
		get
		{
			var to = Rotation.LookAt( Centre - WorldPosition ).Angles();
			return new Angles( Math.Clamp( to.pitch + _turned.pitch, -20, 89 ), to.yaw + _turned.yaw, 0 ).ToRotation();
		}
	}

	void IRidden.Place( ref Vector3 position, ref Rotation rotation, ref float fov ) => (position, rotation, fov) = (WorldPosition, Bearing, Guns[_gun].Data.AimFov);

	void IRidden.Draw( HudPainter hud, Vector2 screen, float unit )
	{
		Mw2RideView.DrawTargets( hud, Scene, Caller, screen, unit );
		Mw2RideView.DrawMiddle( hud, Guns[_gun].Overlay, screen / 2, 640 * unit, 480 * unit );
		// the big gun's flash blinds its own sight for a moment
		if ( _gun == 0 && _shot < 1.4f )
		{
			float since = _shot, dark = since < 0.2f ? since / 0.2f : since < 0.6f ? 1 : 1 - (since - 0.6f) / 0.8f;
			hud.DrawRect( new Rect( 0, 0, screen.x, screen.y ), Color.Black.WithAlpha( dark * 0.6f ) );
		}
		DrawWords( hud, screen, unit );
	}

	/// <summary>The words round the edge of the game's screen: the guns, how long is left, where the plane is, and the letters that are only for show.</summary>
	void DrawWords( HudPainter hud, Vector2 screen, float unit )
	{
		float tall = 0.625f * Mw2Text.MenuScale * unit, left = Mw2RideView.Edge * unit, right = screen.x - left;
		var plain = Color.White.WithAlpha( 0.85f );
		for ( int i = 0; i < Guns.Length; i++ )
		{
			var name = ((string[])["105", "40", "25"])[i];
			Mw2Text.Draw( hud, Mw2Text.Say( $"AC130_HUD_WEAPON_{name}MM", name + " mm" ), new Vector2( left, screen.y - 30 * (i + 1) * unit ), tall, i == _gun ? Color.White : Color.White.WithAlpha( 0.35f ) );
		}
		// its first line is empty
		Mw2Text.Draw( hud, Mw2Text.Say( "AC130_HUD_TOP_BAR", "\n0         A-G        MAN    NARO" ), new Vector2( left, -15 * unit ), tall, plain );
		Mw2Text.Draw( hud, Mw2Text.Say( "AC130_HUD_LEFT_BLOCK", "RAY\nFF 30\nLIR\n\nBORE" ), new Vector2( left, 60 * unit ), tall, plain );
		Mw2Text.Draw( hud, Mw2Text.Say( "AC130_HUD_RIGHT_BLOCK", "N\nT\n\nS\nF\n\nQ\nZ\n\nT\nG\nT" ), new Vector2( right, 50 * unit ), tall, plain, 1 );
		Mw2Text.Draw( hud, Mw2Text.Say( "AC130_HUD_BOTTOM_BLOCK", "L1514    RDY" ), new Vector2( screen.x / 2, screen.y - 30 * unit ), tall, plain, 0.5f );

		if ( _nextHeight )
		{
			_nextHeight = 0.5f;
			_above = (int)((WorldPosition.z - StreakWorld.Ground( Scene, WorldPosition, out _ ).z) * 1.5f);
			(_long, _lat) = ((int)MathF.Abs( WorldPosition.x ), (int)MathF.Abs( WorldPosition.y ));
		}
		Mw2Text.Draw( hud, $"{_long}", new Vector2( right - 100 * unit, 0 ), tall, plain, 1 );
		Mw2Text.Draw( hud, $"{_lat}", new Vector2( right, 0 ), tall, plain, 1 );
		Mw2Text.Draw( hud, Mw2Text.Say( "AC130_HUD_AGL", "&&1 AGL", $"{Math.Abs( _above )}" ), new Vector2( right, 20 * unit ), tall, plain, 1 );
		int seconds = (int)MathF.Ceiling( Left );
		Mw2Text.Draw( hud, $"{seconds / 60}:{seconds % 60:00}", new Vector2( right - 100 * unit, screen.y - 30 * unit ), tall, plain, 1 );

		if ( _rounds[_gun] <= 0 ) Mw2Text.Draw( hud, Mw2Text.Say( "AC130_RELOADING", "Reloading" ), new Vector2( screen.x / 2, screen.y / 2 + 115 * unit ), tall, Color.White, 0.5f );
		Mw2RideView.DrawKeys( hud, screen, unit, Mw2Text.Say( "PLATFORM_UI_AC130_TOGGLE_THERMAL", "^3 [{+activate}] ^7 Toggle Thermal" ), Mw2Text.Say( "PLATFORM_UI_AC130_CHANGE_WEAPON", "^3 [{weapnext}] ^7 Change Weapon" ) );
	}

	TimeUntil _nextHeight;
	int _above, _long, _lat;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		MoveShells();
		if ( !IsValid || !Mine ) return;
		if ( !((IRidden)this).Riding ) { _hum?.Stop( 0.5f ); _hum = null; return; }
		for ( int i = 0; i < Guns.Length; i++ )
		{
			if ( _rounds[i] > 0 || !_loaded[i] ) continue;
			_rounds[i] = Guns[i].Data.ClipSize;
			if ( i == _gun && i < 2 ) PlayInHead( "ac130_gunready" );
		}
		if ( Mw2RideView.Local is null )
		{
			if ( !_toldToLeave ) HostLeave();
			_toldToLeave = true;
			return;
		}
		if ( _cloud )
		{
			_cloud = Game.Random.Float( 40, 80 );
			IWFx.Play( Scene, Mw2Mount.Current, "misc/ac130_cloud", new Transform( WorldPosition + Bearing.Forward * 1500, Bearing ) );
		}
		if ( Input.Pressed( "attack2" ) )
		{
			_gun = (_gun + 1) % Guns.Length;
			_next = 0.3f;
			_shot = 10;
			PlayInHead( "ac130_weapon_switch" );
		}
		if ( Input.Pressed( "use" ) ) _blackHot = !_blackHot;

		var gun = Guns[_gun];
		if ( !Input.Down( "attack1" ) || !_next || _rounds[_gun] <= 0 ) return;
		_next = gun.Data.FireTime;
		_shot = 0;
		PlayShot( gun.Sound( "fire" ) );
		if ( gun.Kick > 0 ) IWShake.Add( Scene, WorldPosition, gun.Kick, _gun == 0 ? 1 : 0.5f, 1000 );
		// the sound of it being loaded again comes with that of the shot
		if ( --_rounds[_gun] <= 0 ) _loaded[_gun] = gun.Data.ReloadTime;
		HostFire( _gun, Bearing.Forward );
	}

	// ---- being shot at -------------------------------------------------------------------------

	protected override float Felt( in DamageInfo damage )
	{
		// bullets do nothing to it
		if ( !damage.Tags.Has( "explosion" ) && !damage.Tags.Has( "blast" ) ) return 0;
		if ( _flares <= 0 ) return damage.Damage;
		_flares--;
		Show( "misc/flares_cobra", BoneAt( "tag_flash_flares" ).Position, Vector3.Down );
		Hear( "ac130_flare_burst", WorldPosition );
		return 0;
	}

	internal override void BringDown()
	{
		if ( Gone ) return;
		GoOff( "explosions/aerial_explosion_ac130_coop", "exp_ac130_105mm", BoneAt( "tag_deathfx" ).Position, Vector3.Up, 0.3f, 1, 8000, 0 );
		base.BringDown();
	}

	protected override void OnDestroy()
	{
		_hum?.Stop( 0.2f );
		foreach ( var (shell, tracer, _, _, _, _, _) in _seen )
		{
			tracer?.End();
			shell?.Destroy();
		}
		_seen.Clear();
		base.OnDestroy();
	}
}
