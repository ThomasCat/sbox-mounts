using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class FragGrenade : Grenade, Component.IDamageable
{
	[Property, Sync( SyncFlags.FromHost )] public float Health { get; set; }

	bool IDamageable.OnTraceAttack( in DamageInfo hit )
	{
		OnDamage( hit );
		// The grenade resolves the strike momentum itself, including kicks that replace its velocity.
		hit.Impulse = null;
		return true;
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || Health <= 0 || damage.Damage <= 0 || GameObject.IsDestroyed ) return;
		if ( damage.Tags.Has( "shock" ) || damage.Tags.Has( "anthrax" ) ) return;
		bool blunt = damage.Tags.Has( "blunt" );
		bool cut = damage.Tags.Has( "slash" );
		bool bullet = damage.Tags.Has( "bullet" ) || damage.Tags.Has( "buckshot" );
		if ( !Settled && !blunt && !cut && !(bullet && Thrower?.GetComponent<PlayerController>() is null) ) return;

		var attacker = damage.Attacker;
		if ( attacker.IsValid() && (attacker.GetComponent<PlayerController>().IsValid() || Networking.IsActive && (!blunt || cut)) )
			Thrower = attacker;
		if ( PickupAmmo is not null && attacker != Thrower )
		{
			Health = 0;
			Explode( damage.Position, normal: Vector3.Up );
			return;
		}
		if ( blunt && !cut && attacker.IsValid() ) Thrower = attacker;
		var body = GetComponent<Rigidbody>();
		if ( !Explosion.AlreadyPushed( body, damage ) && damage.Impulse is { } impulse )
		{
			if ( blunt && !cut && body.Mass > 0 ) body.Velocity = impulse / body.Mass;
			else body.ApplyImpulse( impulse );
		}
		Settled = false;
		Health -= blunt && !cut ? 1 : damage.Damage;
		if ( Health <= 0 ) Explode( damage.Position, normal: Vector3.Up );
	}
}
