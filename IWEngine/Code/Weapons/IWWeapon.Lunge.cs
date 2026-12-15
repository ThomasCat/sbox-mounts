using Sandbox.Movement;

namespace IWEngine;

/// <summary>
/// The lunge of the knife. Someone near the middle of the view and within <see cref="LungeRange"/> has the view turned to
/// them as the knife is swung, and the player thrown at them if they are out of its reach.
/// </summary>
public sealed partial class IWWeapon
{
	/// <summary>The game's aim_automelee_range, player_meleeChargeFriction and aim_automelee_lerp.</summary>
	const float LungeRange = 128, LungeFriction = 1200, LungeTurn = 40;

	/// <summary>
	/// How far from the middle of the view someone can be, as the tangent of the angle: the game's aim_automelee_region, half
	/// the width and height of a 4:3 screen at its field of view of 65.
	/// </summary>
	const float LungeAcross = 0.3185f, LungeUp = 0.2389f;

	/// <summary>How near the player is brought, at which two players touch in the game.</summary>
	const float LungeStop = 32;

	GameObject _target;
	Vector3 _lungeDirection;
	float _lungeSpeed;
	TimeSince _lungeBegan;

	/// <summary>Finds who the knife is swung at, and throws the player at them if they are too far to reach.</summary>
	bool Lunge( PlayerController player )
	{
		_lungeSpeed = 0;
		_target = FindTarget( player );
		if ( _target is null || player.Mode is not MoveModeWalk ) return false;

		var to = _target.WorldPosition - player.WorldPosition;
		if ( to.Length < MeleeRange ) return false;
		_lungeDirection = to.WithZ( 0 ).Normal;
		// just fast enough for the friction to stop them where the other stands
		_lungeSpeed = MathF.Sqrt( 2 * to.Length * LungeFriction );
		_lungeBegan = 0;
		return true;
	}

	/// <summary>The one nearest the middle of the view of those in it, in range and in sight.</summary>
	GameObject FindTarget( PlayerController player )
	{
		GameObject best = null;
		float nearest = float.MaxValue;
		var eye = player.EyeTransform;

		void Consider( GameObject other, float height )
		{
			if ( other.WorldPosition.Distance( player.WorldPosition ) > LungeRange ) return;
			if ( !InView( eye, other.WorldPosition, height, out float off ) || off >= nearest ) return;
			var tr = BulletTrace( new Ray( eye.Position, (Chest( other, height ) - eye.Position).Normal ), eye.Position.Distance( Chest( other, height ) ), 0 ).Run();
			if ( tr.Hit && !(tr.GameObject.IsValid() && other.IsDescendant( tr.GameObject )) ) return;
			(best, nearest) = (other, off);
		}

		foreach ( var other in Scene.GetAllComponents<PlayerController>() )
			if ( other != player ) Consider( other.GameObject, other.CurrentHeight );
		foreach ( var npc in Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() )
			Consider( npc.GameObject, TargetHeight( npc.GameObject ) );
		return best;
	}

	static float TargetHeight( GameObject target )
	{
		float height = target.GetBounds().Maxs.z - target.WorldPosition.z;
		return height is > 8 and < 128 ? height : 72;
	}

	/// <summary>Whether a body's box, 20 across as the game has it, reaches into the middle of the view.</summary>
	static bool InView( Transform eye, Vector3 feet, float height, out float off )
	{
		Vector2 low = float.MaxValue, high = float.MinValue;
		for ( int i = 0; i < 8; i++ )
		{
			var corner = feet + new Vector3( (i & 1) != 0 ? 10 : -10, (i & 2) != 0 ? 10 : -10, (i & 4) != 0 ? height : 0 );
			var local = eye.PointToLocal( corner );
			if ( local.x <= 1 ) continue;
			var at = new Vector2( local.y, local.z ) / local.x;
			low = Vector2.Min( low, at );
			high = Vector2.Max( high, at );
		}
		off = ((low + high) / 2).LengthSquared;
		return low.x <= LungeAcross && high.x >= -LungeAcross && low.y <= LungeUp && high.y >= -LungeUp;
	}

	/// <summary>The top of the spine, where the game aims the knife.</summary>
	static Vector3 Chest( GameObject target, float height ) => target.WorldPosition + Vector3.Up * height * 0.75f;

	/// <summary>Turns the view to who the knife is swung at, until it lands.</summary>
	void TurnToTarget( PlayerController player )
	{
		if ( !_target.IsValid() ) return;
		float height = _target.GetComponent<PlayerController>() is { } other ? other.CurrentHeight : TargetHeight( _target );
		var wanted = Rotation.LookAt( Chest( _target, height ) - player.EyeTransform.Position ).Angles();
		float share = Math.Min( 1, LungeTurn * Time.Delta );
		var angles = player.EyeAngles;
		angles.pitch += MathX.DeltaDegrees( angles.pitch, wanted.pitch ) * share;
		angles.yaw += MathX.DeltaDegrees( angles.yaw, wanted.yaw ) * share;
		player.EyeAngles = angles;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		MoveLunge();
		StandStill();
	}

	// the controller may read the player's input after the weapon has had its turn
	void IScenePhysicsEvents.PrePhysicsStep()
	{
		MoveLunge();
		StandStill();
	}

	/// <summary>
	/// Carries the player along in the lunge, whatever they press. It is asked for as their own movement too, or the
	/// controller would brake it.
	/// </summary>
	void MoveLunge()
	{
		if ( _lungeSpeed <= 0 ) return;
		float speed = _lungeSpeed - LungeFriction * _lungeBegan;
		if ( IsProxy || speed <= 0 || Holder is not PlayerController { Mode: MoveModeWalk } player || !player.Body.IsValid()
			|| _target.IsValid() && (_target.WorldPosition - player.WorldPosition).WithZ( 0 ).Dot( _lungeDirection ) <= LungeStop )
		{
			_lungeSpeed = 0;
			return;
		}
		// the game has them walk on as the lunge runs out
		var velocity = _lungeDirection * MathF.Max( speed, player.WalkSpeed );
		player.WishVelocity = velocity;
		player.Body.Velocity = (velocity + player.GroundVelocity).WithZ( player.Body.Velocity.z );
	}
}
