namespace NS2;

public sealed class Ordnance : Component, Component.ICollisionListener
{
	const float Scale = MapLoader.Scale;
	[Property] public WeaponKind Kind { get; set; }
	float radius;
	GameObject attacker, weapon;
	float damage;
	TimeUntil detonate;
	bool spent;
	SphereCollider trigger;

	static Ordnance Create( MarineWeapon source, Vector3 position, Rotation rotation )
	{
		var go = new GameObject( false, source.DisplayName ) { WorldPosition = position, WorldRotation = rotation };
		go.Tags.Add( "projectile" );
		var shot = go.AddComponent<Ordnance>();
		shot.Kind = source.Kind;
		shot.weapon = source.GameObject;
		shot.attacker = source.Holder.GameObject;
		shot.damage = source.Ballistics.Damage;
		var model = source.Kind switch
		{
			WeaponKind.GrenadeLauncher => "rifle/rifle_grenade",
			WeaponKind.Cluster => "grenades/gr_cluster_world",
			WeaponKind.Gas => "grenades/gr_nerve_world",
			WeaponKind.Pulse => "grenades/gr_pulse_world",
			_ => "mine/mine"
		};
		go.AddComponent<ModelRenderer>().Model = Model.Load( $"mount://ns2/ns2/models/marine/{model}.model.vmdl" );
		return shot;
	}

	internal static void Place( MarineWeapon source, SceneTraceResult hit )
	{
		var mine = Create( source, hit.EndPosition + hit.Normal, Rotation.FromToRotation( Vector3.Up, hit.Normal ) );
		mine.trigger = mine.GameObject.AddComponent<SphereCollider>();
		mine.trigger.IsTrigger = true;
		mine.trigger.Radius = 1.5f * Scale;
		mine.radius = 5;
		mine.detonate = 4;
		mine.Spawn();
	}

	internal static void Launch( MarineWeapon source, Ray aim )
	{
		var shot = Create( source, aim.Position, Rotation.LookAt( aim.Forward ) );
		(shot.detonate, shot.radius) = shot.Kind switch
		{
			WeaponKind.Cluster => (1.2f, 8f),
			WeaponKind.Pulse => (1.2f, 4f),
			WeaponKind.Gas => (2f, 7f),
			_ => (2f, 4.8f)
		};
		var go = shot.GameObject;
		var shape = go.AddComponent<SphereCollider>();
		shape.Radius = (source.Throwable ? 0.085f : 0.05f) * Scale;
		shape.Elasticity = source.Throwable ? 0.7f : 0.15f;
		var body = go.AddComponent<Rigidbody>();
		body.EnhancedCcd = true;
		body.EnableImpactDamage = false;
		body.CollisionEventsEnabled = true;
		float speed = source.Throwable ? 18 : 25;
		body.Velocity = aim.Forward * (speed * Scale);
		go.AddComponent<PhysicsFilter>().Body = shot.attacker;
		shot.Spawn();
	}

	void Spawn()
	{
		GameObject.Enabled = true;
		if ( Networking.IsActive ) GameObject.NetworkSpawn();
	}

	protected override void OnStart()
	{
		if ( Kind == WeaponKind.GrenadeLauncher && !Application.IsDedicatedServer )
			CinematicLoader.AttachEmitters( "cinematics/marine/gl/trail.cinematic", GameObject );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || detonate > 0 || spent ) return;
		if ( Kind == WeaponKind.Mine && !trigger.Touching.Any( IsTarget ) ) return;
		_ = Explode();
	}

	bool IsTarget( Collider other ) => other.GameObject.Root != attacker && other.GetComponentInParent<IDamageable>() is { Health: > 0 };

	void ICollisionListener.OnCollisionStart( Collision hit )
	{
		if ( !Networking.IsHost || spent || Kind is WeaponKind.Gas or WeaponKind.Mine ) return;
		if ( Kind != WeaponKind.GrenadeLauncher || IsTarget( hit.Other.Collider ) ) _ = Explode();
	}

	async Task Explode()
	{
		spent = true;
		Burst( WorldPosition );
		if ( Kind != WeaponKind.Gas ) Damage( WorldPosition, radius, damage );

		if ( Kind is WeaponKind.Gas or WeaponKind.Cluster )
		{
			GetComponent<Rigidbody>().Enabled = false;
			GetComponent<SphereCollider>().Enabled = false;
			GetComponent<ModelRenderer>().Enabled = false;
			if ( Kind == WeaponKind.Gas )
			{
				const float lifetime = 6;
				const float tick = 0.3f;
				for ( float time = 0; time < lifetime; time += tick )
				{
					Damage( WorldPosition, radius, damage * System.MathF.Min( tick, lifetime - time ) );
					await Task.DelaySeconds( tick );
					if ( !IsValid ) return;
				}
			}
			else
			{
				const float blastRadius = 5;
				const float amount = 20;
				await Task.DelaySeconds( 0.5f );
				for ( int i = 0; i < 8; i++ )
				{
					if ( !IsValid ) return;
					var direction = Rotation.FromYaw( i * 135 ).Forward;
					var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + direction * Game.Random.Float( 1, 4 ) * Scale ).WithoutTags( "trigger" ).Run();
					Burst( hit.EndPosition, true );
					Damage( hit.EndPosition, blastRadius, amount );
					await Task.DelaySeconds( 0.125f );
				}
				if ( !IsValid ) return;
			}
		}
		GameObject.Destroy();
	}

	void Damage( Vector3 origin, float range, float amount )
	{
		var info = new DamageInfo( amount, attacker.IsValid() ? attacker : GameObject, weapon.IsValid() ? weapon : GameObject );
		info.Tags.Add( Kind == WeaponKind.Gas ? "poison" : "explosion" );
		RadiusDamage.ApplyDamage( new Sphere( origin, range * Scale ), info, Kind == WeaponKind.Gas ? 0 : 1, GameObject );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 origin, bool fragment = false )
	{
		if ( Application.IsDedicatedServer ) return;
		var (cue, effect) = Kind switch
		{
			WeaponKind.Mine => ("common/mine_explode", "mac/mine_explode"),
			WeaponKind.Cluster when fragment => ("grenades/cluster/secondary_explode", "grenades/cluster_small_explos"),
			WeaponKind.Cluster => ("grenades/cluster/primary_explode", "grenades/cluster_main_explo"),
			WeaponKind.Pulse => ("grenades/pulse/explode", "grenades/pulse_explo"),
			WeaponKind.Gas => ("grenades/gas/explode", "grenades/nerve_explo"),
			_ => ("rifle/explode", "grenades/cluster_main_explo")
		};
		Sound.Play( MarineWeapon.SoundFor( cue ), origin );
		CinematicLoader.Play( $"cinematics/marine/{effect}.cinematic", origin, Rotation.Identity );
	}
}
