namespace NS2;

public sealed partial class MarineWeapon
{
	SoundHandle loop;
	TimeUntil loopEnd;
	GameObject emitter;
	TimeUntil nextImpact;
	IDamageable weldTarget;
	GameObject[] trail;

	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( Kind != WeaponKind.Axe )
		{
			base.OnShootImpact( shot );
			return;
		}
		if ( !shot.Hit ) return;

		var material = AxeMaterial( shot.HitObject, shot.Surface );
		var path = SurfaceLoader.SoundPath( SurfaceLoader.AxeSound( material ) );
		if ( GameResource.Load<SoundEvent>( $"mount://ns2/{path}" ) is { } sound )
			Sound.Play( sound, shot.HitPosition );

		CinematicLoader.Play( $"cinematics/materials/{material}/axe.cinematic", shot.HitPosition,
			Rotation.FromToRotation( Vector3.Up, shot.Normal ) );
	}

	static string AxeMaterial( GameObject target, Surface surface )
	{
		if ( target.IsValid() )
		{
			if ( target.Tags.Has( "burning" ) ) return "flame";
			if ( target.GetComponentInParent<Ns2Npc>() is { } npc )
				return npc is Marine ? "flesh" : npc is Mac or Exo ? "metal" : "organic";
			if ( target.GetComponentInParent<PlayerController>() is not null ) return "flesh";
		}

		if ( surface?.ResourceName is { } name && name.StartsWith( "ns2_", System.StringComparison.Ordinal ) )
		{
			var material = name[4..];
			return material is "glass" or "infestation" or "flame" ? material : SurfaceLoader.Impact( material );
		}

		return surface?.AudioSurface switch
		{
			AudioSurface.Metal or AudioSurface.Steel => "metal",
			AudioSurface.Glass => "glass",
			AudioSurface.Wood => "organic",
			_ => "rock"
		};
	}

	void StartLoop()
	{
		// Remote players and NPCs only send shots. A missed release must never leave a loop running.
		loopEnd = PrimaryDelay + 0.08f;
		if ( loop is { IsPlaying: true } ) return;
		if ( Kind == WeaponKind.Flamethrower ) GameObject.PlaySound( SoundFor( "flamethrower/attack_start" ) );
		loop = GameObject.PlaySound( LoopSound );
		if ( loop.IsValid() && Network.IsOwner ) loop.SpacialBlend = 0;

		if ( emitter.IsValid() || Kind is not (WeaponKind.Flamethrower or WeaponKind.Welder) ) return;
		emitter = new GameObject( GameObject, true, "Muzzle" ) { NetworkMode = NetworkMode.Never };
		if ( Kind == WeaponKind.Welder )
		{
			emitter.WorldTransform = GetMuzzleTransform();
			CinematicLoader.AttachEmitters( "cinematics/marine/welder/welder_muzzle.cinematic", emitter );
			return;
		}

		// The trail clips emit back towards the preceding segment.
		trail = new GameObject[8];
		for ( int i = 0; i < trail.Length; i++ )
			trail[i] = new GameObject( emitter, true, "Flame" ) { NetworkMode = NetworkMode.Never, LocalRotation = Rotation.FromYaw( 180 ) };
		UpdateLoop();
		var prefix = WeaponModel?.GameObject == ViewModel ? "flame_trail_1p" : "flame_trail";
		for ( int i = 0; i < trail.Length; i++ )
		{
			int part = i == 0 ? 1 : i >= 6 ? 3 : 2;
			CinematicLoader.AttachEmitters( $"cinematics/marine/flamethrower/{prefix}_part{part}.cinematic", trail[i] );
		}
	}

	void UpdateLoop()
	{
		var weld = Kind == WeaponKind.Welder;
		if ( (loop is not null || emitter.IsValid()) && (loopEnd <= 0 || !IsActive || IsReloading) ) StopLoop();
		if ( !emitter.IsValid() && !(weld && panel is not null) ) return;

		var aim = AimRay;
		var hit = BulletTrace( aim, Ballistics.Range, weld ? 3 : 12 ).Run();
		if ( weld ) weldTarget = hit.GameObject?.GetComponentInParent<IDamageable>();

		if ( !emitter.IsValid() ) return;
		UpdateImpact( hit );
		var muzzle = GetMuzzleTransform();
		if ( trail is null )
		{
			emitter.WorldPosition = muzzle.Position;
			emitter.WorldRotation = Rotation.LookAt( aim.Forward );
			return;
		}

		var origin = WeaponModel?.GameObject == ViewModel
			? aim.Position + ViewModel.WorldRotation * new Vector3( 0.5f, -0.09f, -0.08f ) * Scale
			: muzzle.Position;
		var distance = (hit.EndPosition - origin).Length;
		emitter.WorldPosition = origin;
		emitter.WorldRotation = Rotation.LookAt( hit.EndPosition - origin );
		for ( int i = 0; i < trail.Length; i++ )
		{
			float offset = i * Scale;
			trail[i].Enabled = offset < distance;
			trail[i].LocalPosition = Vector3.Forward * offset;
		}
	}

	void UpdateImpact( SceneTraceResult hit )
	{
		if ( !hit.Hit || hit.StartedSolid || nextImpact > 0 ) return;

		// Contact clips are one-shot bursts. Leave the particles where they hit.
		var effect = Kind == WeaponKind.Welder ? "welder/welder_hit" : "flamethrower/flame_impact3";
		var rotation = Rotation.FromToRotation( Vector3.Up, hit.Normal );
		nextImpact = CinematicLoader.Play( $"cinematics/marine/{effect}.cinematic", hit.HitPosition, rotation );
	}

	void StopLoop( bool playEnd = true )
	{
		emitter?.Destroy();
		emitter = null;
		nextImpact = 0;
		trail = null;
		if ( loop is null ) return;
		loop.Stop();
		loop = null;
		if ( !playEnd ) return;
		if ( Kind == WeaponKind.Rifle ) GameObject.PlaySound( SoundFor( "rifle/end_upgrade_0" ) );
		if ( Kind == WeaponKind.Hmg ) GameObject.PlaySound( SoundFor( "hmg/hmg_fire_loop_end_w0" ) );
		if ( Kind == WeaponKind.Flamethrower ) GameObject.PlaySound( SoundFor( "flamethrower/attack_end" ) );
	}
}
