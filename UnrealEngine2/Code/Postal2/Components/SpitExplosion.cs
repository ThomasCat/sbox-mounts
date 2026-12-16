using Sandbox;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class SpitExplosion : Explosion
{
	[Property] public float Impulse { get; set; }

	protected override void Apply( RadiusDamage blast )
	{
		var origin = WorldPosition;
		// A spit ball can burst against the head, outside the blast radius measured from the feet.
		var contacts = new Dictionary<Component, Vector3>();
		foreach ( var obj in Scene.FindInPhysics( new Sphere( origin, blast.Radius ) ) )
		{
			if ( obj.GetComponentInParent<IDamageable>() is not Component victim || obj.GetComponent<Collider>() is not { } collider ) continue;
			var point = collider.GetWorldBounds().ClosestPoint( origin );
			if ( !contacts.TryGetValue( victim, out var previous ) || origin.DistanceSquared( point ) < origin.DistanceSquared( previous ) )
				contacts[victim] = point;
		}
		foreach ( var (victim, point) in contacts )
		{
			if ( !victim.IsValid() ) continue;
			var delta = point - origin;
			float fraction = 1 - delta.Length / blast.Radius;
			if ( fraction <= 0 || (delta.LengthSquared > 0.01f && Scene.Trace.Ray( origin, point ).IgnoreGameObjectHierarchy( victim.GameObject )
				.IgnoreGameObjectHierarchy( GameObject ).IgnoreDynamic().WithoutTags( "trigger" ).Run().Hit) ) continue;
			var direction = (victim.GameObject.GetBounds().Center - origin).Normal;
			var impulse = direction * (Impulse * fraction);
			var hit = new DamageInfo( blast.DamageAmount * fraction, blast.Attacker, GameObject )
				{ Origin = origin, Position = point, Impulse = impulse };
			hit.Tags.Add( "vomit" );
			if ( victim.GetComponent<Rigidbody>() is { IsProxy: false, MotionEnabled: true } body ) body.ApplyImpulseAt( point, impulse );
			((IDamageable)victim).OnDamage( hit );
		}
	}
}
