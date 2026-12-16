using Sandbox;
using Sandbox.Npcs;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class LaunchedBox : Component
{
	[Property] public float Speed { get; set; }
	[Property] public float TossZ { get; set; }
	[Property] public float Spin { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public Vector3 Acceleration { get; set; }
	[Property] public float Lifetime { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float Momentum { get; set; }
	[Property] public SoundFile BounceSound { get; set; }
	[Property] public Material ContactSkin { get; set; }
	internal BoxLauncher Controller { get; set; }
	internal BoxLauncher Launcher { get; set; }
	int controlStrength;
	GameObject owner;
	Vector3 velocity;
	Angles spin;
	TimeUntil expiry;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnAttached ) )] bool attached { get; set; }

	void OnAttached( bool before, bool after )
	{
		if ( !after ) return;
		var renderer = GetComponent<ModelRenderer>();
		renderer.Materials.SetOverride( 0, ContactSkin );
		renderer.Tint = Color.White;
	}

	[Property] public float DamageRadius { get; set; }
	[Property] public float MultiplayerDamage { get; set; }

	internal void BlowUp()
	{
		var damage = new DamageInfo( Networking.IsActive ? MultiplayerDamage : Damage, owner, GameObject );
		damage.Tags.Add( "blast" );
		RadiusDamage.ApplyDamage( new Sphere( WorldPosition, DamageRadius ), damage, Units.BlastForceScale( damage.Damage, Momentum ), GameObject );
	}

	internal void Launch( GameObject attacker, Vector3 direction, Vector3 ownerVelocity )
	{
		owner = attacker;
		float forward = Vector3.Dot( ownerVelocity, direction );
		velocity = direction * (Speed + Math.Max( 0, forward ) * 0.6f + forward * 0.5f) + Vector3.Up * TossZ;
		float Rate() => Game.Random.Float( -Spin, Spin );
		spin = new( Rate(), Rate(), Rate() );
		expiry = Lifetime;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( expiry <= 0 ) { GameObject.Destroy(); return; }
		if ( attached ) return;
		var dt = Time.Delta;
		if ( Controller.IsValid() )
		{
			var steer = Controller.Steering;
			if ( steer.LengthSquared > 0 && float.IsFinite( steer.LengthSquared ) )
			{
				controlStrength = Math.Min( 10, controlStrength + 1 );
				var turn = WorldRotation.Left * steer.x.Clamp( -1, 1 ) + WorldRotation.Up * steer.y.Clamp( -1, 1 );
				velocity += turn * ((750 + 250 * controlStrength) * Units.InchesPerUnit * dt);
				WorldRotation = Rotation.LookAt( velocity );
			}
			else controlStrength = Math.Max( 0, controlStrength - 1 );
		}
		velocity += Acceleration * dt;
		var end = WorldPosition + velocity * dt;
		var trace = Scene.Trace.Ray( WorldPosition, end ).Radius( Radius ).WithoutTags( "trigger" ).IgnoreGameObjectHierarchy( GameObject );
		if ( owner.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( owner );
		WorldRotation *= Rotation.From( spin * dt );
		SceneTraceResult hit;
		while ( true )
		{
			hit = trace.Run();
			WorldPosition = hit.EndPosition;
			if ( !hit.Hit || !hit.GameObject.IsValid() ) return;
			var pawn = hit.GameObject.GetComponentInParent<BaseNpc>()?.GameObject ?? hit.GameObject.GetComponentInParent<PlayerController>()?.GameObject;
			bool wall = !pawn.IsValid() && (hit.Body is null || hit.Body.BodyType == PhysicsBodyType.Static);
			if ( wall )
			{
				if ( hit.GameObject.GetComponentInParent<IDamageable>() is { } target )
				{
					var damage = new DamageInfo( 10, owner, GameObject )
					{
						Origin = hit.StartPosition, Position = hit.HitPosition, Shape = hit.Shape,
						Impulse = -hit.Normal * Momentum, Tags = ["blunt"]
					};
					if ( !target.OnTraceAttack( damage ) ) target.OnDamage( damage );
				}
				break;
			}
			if ( pawn.IsValid() )
			{
				if ( Launcher.IsValid() && Launcher.Holder?.GameObject == owner ) Launcher.Comment( true );
				var pelvis = pawn.GetComponentInChildren<SkinnedModelRenderer>()?.GetBoneObject( "MALE01 pelvis" );
				GameObject.SetParent( pelvis ?? pawn );
				if ( pelvis.IsValid() ) LocalPosition = Vector3.Zero;
				attached = true;
			}
			if ( pawn.IsValid() || !hit.StartedSolid )
				BaseCombatWeapon.ShootBullet( hit, Damage, pawn.IsValid() ? 2 * Momentum : Momentum, owner, GameObject, ["blunt"], hitboxTags: false );
			if ( attached ) return;
			// A movable prop receives a touch as the box passes through it.
			trace = trace.IgnoreGameObjectHierarchy( hit.GameObject );
		}
		velocity -= (2 + Game.Random.Float()) * hit.Normal * Vector3.Dot( velocity, hit.Normal );
		velocity += Game.Random.Float( -0.5f, 0.5f ) * Vector3.Cross( velocity, hit.Normal );
		WorldPosition += hit.Normal * 0.1f;
		WorldRotation = Rotation.LookAt( velocity );
		Bounce( hit.HitPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Bounce( Vector3 position )
	{
		if ( Application.IsDedicatedServer ) return;
		var sound = Sound.PlayFile( BounceSound, 1, Game.Random.Float( 0.96f, 1.04f ) );
		if ( sound.IsValid() ) sound.Position = position;
	}
}
