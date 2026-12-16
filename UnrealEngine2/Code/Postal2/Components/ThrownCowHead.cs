using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ThrownCowHead : Component, Component.ICollisionListener, Component.IDamageable
{
	[Property] public float Damage { get; set; }
	[Property] public int Health { get; set; }
	[Property] public float SelfDamageSpeed { get; set; }
	[Property] public Material BurnSkin { get; set; }
	[Property] public GameObject Burst { get; set; }
	[Property] public SoundFile BurstSound { get; set; }
	[Property] public float Momentum { get; set; }
	[Property] public float Rebound { get; set; }
	[Property] public float MinimumBounceSpeed { get; set; }
	[Property] public float MinimumRepeatSoundSpeed { get; set; }
	[Property] public SoundFile BounceSound { get; set; }
	[Property] public GameObject ImpactPuff { get; set; }
	[Property] public GameObject CloudPrefab { get; set; }
	[Property] public float CloudOffset { get; set; }
	[Property] public CowHeadCloud RestingCloud { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( UpdateRestingEffect ) )] bool settled { get; set; }
	internal GameObject Thrower { get; set; }
	[RequireComponent] public Rigidbody Body { get; set; }
	Vector3 incoming;
	SoundHandle slowBounce;
	GameObject lastCloud;
	bool cloudOnBounce = true;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnBurned ) )] bool burned { get; set; }

	void UpdateRestingEffect( bool before, bool after ) => RestingCloud.GameObject.Enabled = after && !burned;
	void OnBurned( bool before, bool after )
	{
		if ( !after ) return;
		GetComponent<ModelRenderer>().Materials.SetOverride( 0, BurnSkin );
		RestingCloud.GameObject.Enabled = false;
	}

	bool IDamageable.OnTraceAttack( in DamageInfo hit )
	{
		OnDamage( hit );
		hit.Impulse = null;
		return true;
	}

	public void OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Health <= 0 || GameObject.IsDestroyed ) return;
		if ( hit.Tags.Has( "burn" ) ) { burned = true; return; }
		if ( hit.Damage <= 0 || hit.Tags.Has( "poison" ) || hit.Tags.Has( "anthrax" ) || hit.Tags.Has( "shock" ) ) return;
		if ( hit.Impulse is { } impulse && !impulse.IsNearZeroLength && !hit.Tags.Has( "bullet" ) && !hit.Tags.Has( "buckshot" ) && !hit.Tags.Has( "slash" ) )
		{
			settled = false;
			if ( !Explosion.AlreadyPushed( Body, hit ) )
			{
				Body.MotionEnabled = true;
				Body.ApplyImpulse( impulse );
			}
		}
		if ( hit.Attacker.IsValid() )
		{
			if ( hit.Tags.Has( "blunt" ) ) cloudOnBounce = true;
			else ReleaseCloud( Vector3.Up );
		}
		TakeDamage( (int)hit.Damage, hit.Position );
	}

	void TakeDamage( int amount, Vector3 position )
	{
		Health -= amount;
		if ( Health > 0 ) return;
		Burst.Clone( position ).NetworkSpawn();
		PlayBurst( position );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBurst( Vector3 position )
	{
		if ( !Application.IsDedicatedServer && Sound.PlayFile( BurstSound, pitch: Game.Random.Float( 0.96f, 1.04f ) ) is { } sound && sound.IsValid() )
			sound.Position = position;
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost ) incoming = Body.Velocity;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		var other = collision.Other.GameObject;
		if ( !Networking.IsHost || collision.Other.IsTrigger || !other.IsValid() || (Thrower.IsValid() && Thrower.IsDescendant( other )) ) return;
		if ( !settled ) Bounce( collision, other );
		if ( Health <= 0 ) return;
		if ( other.GetComponentInParent<IDamageable>() is not { } target ) return;
		var hit = new DamageInfo( Damage, Thrower, GameObject )
		{
			Origin = WorldPosition, Position = collision.Contact.Point, Impulse = incoming.Normal * Momentum
		};
		hit.Tags.Add( "blunt" );
		target.OnDamage( hit );
	}

	void Bounce( Collision collision, GameObject other )
	{
		var speed = incoming.Length;
		if ( speed < MinimumBounceSpeed && Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * (100 * Units.InchesPerUnit) )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "trigger" ).Run().Hit )
		{
			Body.Velocity = Body.AngularVelocity = Vector3.Zero;
			Body.MotionEnabled = false;
			RestingCloud.Attacker = Thrower;
			settled = true;
			return;
		}
		bool pawn = other.GetComponentInParent<PlayerController>() is not null || other.GetComponentInParent<BaseNpc>() is not null;
		var rebound = pawn ? Vector3.Cross( incoming, Vector3.Up ) * (Game.Random.Int( 0, 1 ) == 0 ? -1 : 1)
			: Vector3.Reflect( incoming, collision.Contact.Normal );
		Body.Velocity = rebound * Rebound;
		if ( speed > SelfDamageSpeed )
		{
			TakeDamage( (int)(System.MathF.Abs( Vector3.Dot( incoming, collision.Contact.Normal ) ) * (0.01f / Units.InchesPerUnit)), WorldPosition );
			if ( Health <= 0 ) return;
		}
		if ( !burned && speed > 700 * Units.InchesPerUnit )
		{
			var normal = collision.Contact.Normal;
			if ( Vector3.Dot( normal, incoming ) > 0 ) normal = -normal;
			var puff = ImpactPuff.Clone( WorldPosition, Rotation.LookAt( normal ) );
			puff.GetComponent<CowHeadPuff>().Attacker = Thrower;
			puff.NetworkSpawn();
			if ( cloudOnBounce && ReleaseCloud( normal ) ) cloudOnBounce = false;
		}
		PlayBounce( pawn, Body.Velocity.Length < MinimumRepeatSoundSpeed );
	}

	bool ReleaseCloud( Vector3 normal )
	{
		if ( lastCloud.IsValid() && WorldPosition.Distance( lastCloud.WorldPosition ) <= 200 * Units.InchesPerUnit ) return false;
		var cloud = CloudPrefab.Clone( WorldPosition + normal * CloudOffset );
		cloud.GetComponent<ExpandingCowHeadCloud>().StartCloud( Thrower );
		cloud.NetworkSpawn();
		lastCloud = cloud;
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBounce( bool pawn, bool slow )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !pawn && slowBounce.IsValid() && !slowBounce.Finished ) return;
		if ( Sound.PlayFile( BounceSound, 1, Game.Random.Float( 0.96f, 1.04f ) ) is { } sound && sound.IsValid() )
		{
			sound.Position = WorldPosition;
			sound.Distance = 200 * Units.InchesPerUnit;
			if ( slow && !pawn ) slowBounce = sound;
		}
	}
}
