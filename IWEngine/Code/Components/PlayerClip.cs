namespace IWEngine;

/// <summary>
/// A level's unseen brushes round what players are not to walk through, such as cars. Only what walks meets them in the
/// game, but other weapons count them as walls: blasts are held back by them and blows land on them.
/// </summary>
[Alias( "IW3.Cod4PlayerClip", "Cod4PlayerClip" )]
public sealed class IWPlayerClip : Component, Component.IDamageable
{
	protected override void OnStart()
	{
		// what blasts and projectiles pass. It goes on the shapes alone: an object that has it can be removed with a tool
		foreach ( var body in Scene.PhysicsWorld.Bodies )
			if ( body.GameObject == GameObject )
				foreach ( var shape in body.Shapes ) shape.Tags.Add( "debris" );
	}

	void IDamageable.OnDamage( in DamageInfo damage ) { }

	/// <summary>A blow that lands on the brush goes on to what is behind it, as far as an arm reaches.</summary>
	bool IDamageable.OnTraceAttack( in DamageInfo hit )
	{
		const float reach = 128;
		var along = (hit.Position - hit.Origin).Normal;
		var trace = Scene.Trace.Ray( hit.Origin, hit.Origin + along * reach ).WithoutTags( "playerclip", "playercontroller", "trigger" ).UseHitboxes();
		if ( hit.Attacker.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( hit.Attacker );
		BaseCombatWeapon.ShootBullet( trace.Run(), hit.Damage, hit.Impulse?.Length ?? 0, hit.Attacker, hit.Weapon, hit.Tags );
		return true;
	}
}
