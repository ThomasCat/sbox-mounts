using Sandbox.Rendering;

namespace IWEngine.IW4;

/// <summary>A missile let go high above the level and steered down by whoever called it in, through its own eye.</summary>
[Title( "Modern Warfare 2 Predator Missile" ), Hide]
public sealed class Mw2Predator : Mw2Streak, IRidden
{
	/// <summary>
	/// How fast it falls, and how fast with its motor going. What the game's weapon says of its speed is not how fast it is
	/// seen to go, so these are by eye: some six seconds from where it starts.
	/// </summary>
	const float Speed = 2400, Boosted = 5200, Quicken = 3500;
	const float TurnRate = 70, Life = 12, High = 14000, Behind = 7000, Ahead = 1500;

	[Sync( SyncFlags.FromHost )] bool Spent { get; set; }

	Angles _aim, _wanted;
	float _speed = Speed;
	bool _boost;
	TimeSince _flown;
	TimeUntil _send;
	SoundHandle _hum;

	internal static void Call( Scene scene, GameObject caller, Vector3 at, float yaw )
	{
		// from behind the player and down on to what is ahead of them, or from no higher than the sky's own roof
		var way = Rotation.FromYaw( yaw ).Forward;
		var target = at + way * Ahead;
		var start = at - way * Behind + Vector3.Up * High;
		float roof = StreakWorld.Ceiling( scene, at );
		if ( Mw2MapInfo.Of( scene ) is null && roof < start.z - 1 )
		{
			float share = (roof - 100 - target.z) / (start.z - target.z);
			if ( roof < at.z + 7900 ) start = target + (start - target) * MathF.Max( share, 0.02f );
		}
		Make<Mw2Predator>( scene, caller, "Predator Missile", new Transform( start, Rotation.LookAt( target - start ) ) );
	}

	protected override void OnStart()
	{
		_flown = 0;
		_aim = _wanted = WorldRotation.Angles();
		if ( Mount?.LoadModel( "projectile_javelin_missile" ) is { } model )
		{
			var renderer = AddComponent<ModelRenderer>();
			renderer.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
			renderer.Model = model;
			renderer.LodOverride = 0;
			if ( Mine ) renderer.RenderType = ModelRenderer.ShadowRenderType.ShadowsOnly;
		}
		if ( Application.IsDedicatedServer ) return;
		if ( !Mine )
		{
			_trail = IWFx.Play( Scene, Mw2Mount.Current, "smoke/jet_contrail", WorldTransform, GameObject, 0, 0.2f );
			Mount?.PlayAt( "remote_missile_fire_npc", SoundZone, WorldPosition );
			return;
		}
		PlayInHead( "remote_missile_fire" );
		_hum = PlayInHead( "move_remotemissile_proj_loop1" );
		Mw2RideView.Begin( Caller.GetComponent<PlayerController>(), this );
	}

	IWFx.Instance _trail;

	protected override void OnUpdate()
	{
		if ( Mine && !Spent )
		{
			_boost |= Input.Pressed( "attack1" );
			// it comes round to where it is pointed only so fast
			_aim = Toward( _aim, _wanted, TurnRate * Time.Delta );
			if ( _send )
			{
				_send = 0.03f;
				HostSteer( _aim, _boost );
			}
		}
		if ( !Networking.IsHost || Spent ) return;
		if ( _flown > Life ) { BurnOut(); return; }

		WorldRotation = _aim.ToRotation();
		_speed = _speed.Approach( _boost ? Boosted : Speed, Quicken * Time.Delta );
		var next = WorldPosition + WorldRotation.Forward * _speed * Time.Delta;
		var tr = Scene.Trace.Ray( WorldPosition, next ).WithoutTags( "trigger", "playerclip", "bulletclip", "debris", StreakWorld.Tag ).UseHitboxes().Run();
		// it begins above some levels' own sky
		if ( !tr.Hit || tr.StartedSolid ) { WorldPosition = next; return; }
		var at = tr.EndPosition + tr.Normal * 4;
		WorldPosition = at;
		var gun = Gun( "remotemissile_projectile_mp" );
		GoOff( gun?.ShellBlast, gun?.ShellSound, at, tr.Normal, 0.7f, 1, 3000, 600 );
		StreakWorld.Blast( this, Caller, at, gun?.ExplosionRadius ?? 450, gun?.ExplosionDamage ?? 1000, gun?.ExplosionMinDamage ?? 10 );
		BurnOut();
	}

	static Angles Toward( Angles from, Angles to, float most ) => new(
		from.pitch + Math.Clamp( to.pitch - from.pitch, -most, most ),
		from.yaw + Math.Clamp( MathX.DeltaDegrees( from.yaw, to.yaw ), -most, most ), 0 );

	[Rpc.Host( NetFlags.Unreliable )]
	void HostSteer( Angles aim, bool boost )
	{
		if ( Spent || !Caller.IsValid() || Caller.Network.Owner is { } owner && Rpc.Caller != owner ) return;
		if ( !Mine ) _aim = aim.WithRoll( 0 );
		_boost |= boost;
	}

	/// <summary>It is gone. On the host.</summary>
	internal void BurnOut()
	{
		Spent = true;
		GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		_hum?.Stop( 0.1f );
		_trail?.End();
		base.OnDestroy();
	}

	bool IRidden.Riding => IsValid && !Spent;
	string IRidden.Vision => Mw2RideView.WhiteHot;
	float IRidden.ComesUp => 1;
	bool IRidden.EndsInStatic => true;

	void IRidden.Steer( Angles look )
	{
		_wanted.yaw = _aim.yaw + Math.Clamp( MathX.DeltaDegrees( _aim.yaw, _wanted.yaw + look.yaw * 0.5f ), -25, 25 );
		_wanted.pitch = Math.Clamp( Math.Clamp( _wanted.pitch + look.pitch * 0.5f, _aim.pitch - 25, _aim.pitch + 25 ), -10, 89 );
	}

	void IRidden.Place( ref Vector3 position, ref Rotation rotation, ref float fov ) => (position, rotation, fov) = (WorldPosition, _aim.ToRotation(), _boost ? 70 : 60);

	void IRidden.Draw( HudPainter hud, Vector2 screen, float unit )
	{
		Mw2RideView.DrawTargets( hud, Scene, Caller, screen, unit );
		Mw2RideView.DrawMiddle( hud, "missilecam_reticle", screen / 2, 640 * unit, 480 * unit );
		Mw2RideView.DrawKeys( hud, screen, unit, Mw2Text.Say( "PLATFORM_PREDATOR_MISSILE_AIM", "Steer" ), Mw2Text.Say( "PLATFORM_PREDATOR_MISSILE_BOOST", "[{+attack}] Boost" ) );
	}
}
