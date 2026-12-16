namespace IWEngine.IW4;

/// <summary>
/// A sentry gun: it turns to whoever it sees ahead of it and fires in bursts, for as long as it lasts. Whoever stood it up
/// can take it down again with use, and stand it somewhere else.
/// </summary>
[Title( "Modern Warfare 2 Sentry Gun" ), Hide]
public sealed class Mw2Sentry : Mw2Craft, Component.IPressable
{
	const float LifeTime = 90, Reach = 2500, TurnRate = 220, Spread = 1.4f, SpinUp = 0.3f;
	static float ShotEvery => Gun( "sentry_minigun_mp" )?.FireTime ?? 0.05f;
	/// <summary>How far to either side and up and down it turns from how it was stood.</summary>
	const float SideArc = 80, UpArc = 50, DownArc = 30;
	/// <summary>It overheats after firing for so long, and has to cool for so long.</summary>
	const float HeatTime = 8, CoolTime = 5;

	[Sync( SyncFlags.FromHost )] float AimYaw { get; set; }
	[Sync( SyncFlags.FromHost )] float AimPitch { get; set; }
	[Sync( SyncFlags.FromHost )] bool Firing { get; set; }
	[Sync( SyncFlags.FromHost )] bool Dead { get; set; }

	TimeSince _stood, _died, _lost;
	TimeUntil _nextShot, _nextLook, _cool;
	GameObject _target;
	/// <summary>With nobody to fire at it looks from side to side: how far, how fast, how long it stays at each, and how long after it lost somebody.</summary>
	const float PanArc = 45, PanRate = 35, PanRest = 0.8f, PanAfter = 1.5f;
	float _panTo = PanArc;
	TimeUntil _panOn;
	// when the player at this machine last looked at it from close by, and since when they have been taking it down
	TimeSince _seen = 100;
	TimeSince? _taking;
	int _shots;
	float _heat;
	// how fast its barrels are going round, as a share, and how far round they are
	float _spin, _spun;
	Mw2GunSound _gun;
	TimeUntil _flash, _shell;

	protected override float BulletShare => 1;

	internal static void Stand( Scene scene, GameObject caller, Vector3 at, float yaw ) =>
		Make<Mw2Sentry>( scene, caller, "Sentry Gun", new Transform( at, Rotation.FromYaw( yaw ) ), s => (s.ModelName, s.MaxHealth) = ("sentry_minigun", 1000) );

	protected override void OnStart()
	{
		base.OnStart();
		_stood = 0;
		Mount?.PlayAt( "sentry_gun_plant", SoundZone, WorldPosition );
	}

	// ---- everywhere --------------------------------------------------------------------------

	protected override void MoveParts()
	{
		if ( Dead ) return;
		// the yoke on the tripod turns from side to side and takes the gun along, and the gun tips up and down in it
		TurnBone( "tag_aim_pivot", Rotation.FromYaw( AimYaw ) );
		TurnBone( "tag_aim_animated", Rotation.FromPitch( AimPitch ) );
		_spin = MathX.Lerp( _spin, Firing ? 1 : 0, Math.Clamp( Time.Delta * 4, 0, 1 ) );
		_spun = (_spun + _spin * 1400 * Time.Delta) % 360;
		TurnBone( "j_spin", Rotation.FromRoll( _spun ) );
	}

	/// <summary>The muzzle as it is turned now.</summary>
	Transform Muzzle
	{
		get
		{
			if ( Shape is null || !Shape.Bones.TryGetValue( "tag_aim", out var aim ) || !Shape.Bones.TryGetValue( "tag_flash", out var flash ) ) return WorldTransform.WithPosition( WorldPosition + Vector3.Up * 45 );
			var turn = Rotation.From( AimPitch, AimYaw, 0 );
			var here = WorldTransform.WithScale( 1 );
			return new Transform( here.PointToWorld( aim.Position + turn * (flash.Position - aim.Position) ), here.Rotation * turn );
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsValid ) return;
		_gun ??= new Mw2GunSound( "sentry_minigun_fire", "sentry_minigun_cooldown" );
		_gun.Work( Firing && !Dead, Muzzle.Position );
		if ( _seen < 0.1f && !Dead && Mw2RideView.Local is null ) Mw2Text.Hint( Scene, Mw2Text.Say( "SENTRY_PICKUP", "Press and hold ^3&&1^7 to pick up the turret.", Mw2Text.Key( "use" ) ) );
		if ( !Firing || Dead || Application.IsDedicatedServer ) return;
		Mw2GunSound.Flash( Scene, ref _flash, "muzzleflashes/minigun_flash", Muzzle, null );
		if ( !_shell ) return;
		_shell = 0.1f;
		IWFx.Play( Scene, Mw2Mount.Current, "shellejects/sentry_turret_shell", new Transform( Muzzle.Position - Muzzle.Rotation.Forward * 30, Muzzle.Rotation * Rotation.FromYaw( -90 ) ) );
	}

	protected override void OnDestroy()
	{
		_gun?.Stop();
		base.OnDestroy();
	}

	// ---- on the host -------------------------------------------------------------------------

	protected override void Work( float dt )
	{
		if ( Dead )
		{
			if ( _died > 8 ) GameObject.Destroy();
			return;
		}
		if ( !Caller.IsValid() ) { Retire(); return; }
		if ( _stood > LifeTime ) { BringDown(); return; }

		if ( _nextLook ) { _nextLook = 0.2f; Look(); }
		float yaw = AimYaw, pitch = 0;
		bool on = false, up = StreakWorld.IsUp( _target );
		if ( !up )
		{
			_target = null;
			if ( _lost > PanAfter && _panOn ) yaw = _panTo;
			if ( MathF.Abs( AimYaw - _panTo ) < 0.5f ) (_panTo, _panOn) = (-_panTo, PanRest);
		}
		else
		{
			var to = (WorldRotation.Inverse * (StreakWorld.MiddleOf( _target ) - Muzzle.Position)).EulerAngles;
			yaw = Math.Clamp( MathX.DeltaDegrees( 0, to.yaw ), -SideArc, SideArc );
			pitch = Math.Clamp( MathX.DeltaDegrees( 0, to.pitch ), -UpArc, DownArc );
			on = MathF.Abs( MathX.DeltaDegrees( AimYaw, yaw ) ) < 6 && MathF.Abs( MathX.DeltaDegrees( AimPitch, pitch ) ) < 6;
		}
		float rate = (up ? TurnRate : PanRate) * dt;
		AimYaw += Math.Clamp( yaw - AimYaw, -rate, rate );
		AimPitch += Math.Clamp( pitch - AimPitch, -rate, rate );

		Firing = on && _cool && _shots > 0 && _nextShot <= ShotEvery && _lost < 0.4f;
		_heat = MathF.Max( _heat + (Firing ? dt : -dt), 0 );
		if ( _heat > HeatTime )
		{
			_heat = 0;
			_cool = CoolTime;
			Show( "smoke/sentry_turret_overheat_smoke", Muzzle.Position, Vector3.Up );
			Hear( "sentry_steam", Muzzle.Position );
		}
		if ( !Firing || !_nextShot ) return;
		_nextShot = ShotEvery;
		var tr = StreakWorld.Bullet( this, Caller, Muzzle.Position, StreakWorld.Stray( Muzzle.Rotation.Forward, Spread ), DamageAt( Gun( "sentry_minigun_mp" ), _target.WorldPosition.Distance( WorldPosition ), 20 ), 8192 );
		Traced( "sentry_minigun_mp", Muzzle.Position, tr.EndPosition );
		if ( tr.Hit && _shots % 2 == 0 ) Struck( Gun( "sentry_minigun_mp" )?.ImpactKind ?? 4, tr.EndPosition, tr.Normal, IWSurface.Of( tr ) );
		if ( --_shots <= 0 ) (_shots, _nextShot) = (Game.Random.Int( 20, 120 ), Game.Random.Float( 0.15f, 0.35f ));
	}

	void Look()
	{
		bool Seen( GameObject who )
		{
			var to = StreakWorld.MiddleOf( who ) - Muzzle.Position;
			if ( to.Length > Reach ) return false;
			var way = (WorldRotation.Inverse * to).EulerAngles;
			if ( MathF.Abs( MathX.DeltaDegrees( 0, way.yaw ) ) > SideArc ) return false;
			float pitch = MathX.DeltaDegrees( 0, way.pitch );
			return pitch > -UpArc && pitch < DownArc && StreakWorld.Clear( Scene, WorldPosition + Vector3.Up * 50, StreakWorld.MiddleOf( who ), who );
		}
		if ( StreakWorld.IsUp( _target ) && Seen( _target ) ) { _lost = 0; return; }
		_target = StreakWorld.Enemies( Scene, Caller ).OrderBy( e => e.WorldPosition.Distance( WorldPosition ) ).FirstOrDefault( Seen );
		if ( _target is null ) return;
		_lost = 0;
		if ( _nextShot < -1 ) Hear( "sentry_gun_beep", WorldPosition );
		(_shots, _nextShot) = (Game.Random.Int( 20, 120 ), SpinUp);
	}

	protected override float Felt( in Sandbox.DamageInfo damage ) => damage.Tags.Has( "melee" ) ? MaxHealth : base.Felt( damage );

	/// <summary>It blows up, and what is left of it smokes for a while.</summary>
	internal override void BringDown()
	{
		if ( Gone ) return;
		Gone = Dead = true;
		Firing = false;
		_died = 0;
		ModelName = "sentry_minigun_destroyed";
		GoOff( "explosions/sentry_gun_explosion", "sentry_explode", WorldPosition + Vector3.Up * 40, Vector3.Up, 0, 0, 0, 0 );
		Trail( "smoke/car_damage_blacksmoke", "tag_aim" );
	}

	// ---- taking it down again ----------------------------------------------------------------

	const float TakeTime = 0.3f;

	bool IPressable.CanPress( IPressable.Event e ) => Mine && !Dead;

	void IPressable.Look( IPressable.Event e )
	{
		if ( Mine ) _seen = 0;
	}

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !Mine || Dead ) return false;
		_taking = 0;
		return true;
	}

	bool IPressable.Pressing( IPressable.Event e )
	{
		if ( Dead || _taking is not { } since ) return false;
		if ( since < TakeTime ) return true;
		_taking = null;
		HostTakeDown();
		return false;
	}

	void IPressable.Release( IPressable.Event e ) => _taking = null;

	[Rpc.Host]
	void HostTakeDown()
	{
		if ( Dead || !Caller.IsValid() || Caller.Network.Owner is { } owner && Rpc.Caller != owner ) return;
		Hear( "sentry_pickup", WorldPosition );
		// it is in their hands again, to be stood somewhere else
		if ( Mount is { } mount && Caller.GetComponent<BaseInventoryComponent>() is { } inventory )
		{
			var weapon = Streaks.Of( StreakKind.Sentry ).Weapon;
			BaseInventoryItem carried = inventory.Items.OfType<IWWeapon>().FirstOrDefault( w => w.WeaponName.Equals( weapon, StringComparison.OrdinalIgnoreCase ) );
			carried ??= inventory.Pickup( mount.ResourcePath( mount.PickupPath( weapon ), "" ) );
			if ( carried.IsValid() ) inventory.Switch( carried );
		}
		Retire();
	}
}
