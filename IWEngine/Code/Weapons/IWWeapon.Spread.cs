using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// How far shots stray. As in the game it is one number, from settled to wide open, which moving, jumping, firing, being
/// hurt, drawing the gun and using the knife open, and which settles otherwise. The cross hair shows that same number.
/// </summary>
public sealed partial class IWWeapon : PlayerController.IEvents
{
	/// <summary>The game's bg_aimSpreadMoveSpeedThreshold and g_speed.</summary>
	const float SpreadMoveSpeed = 11, SpreadRunSpeed = 190;

	/// <summary>What a jump adds (jump_spreadAdd, 64 of 255), and what being off the ground adds each second.</summary>
	const float SpreadJumpAdd = 64 / 255f, SpreadAirAdd = 2.56f;

	// how open it is, from 0 to 1
	float _spread;
	// how far down the player has crouched, which takes the game a fifth of a second
	float _crouch;
	float _lastHealth;
	Angles? _lastAim;
	TimeUntil _drawn;

	/// <summary>
	/// The width of the cone, where the game has the angle off the middle. The sights only steady a shot once they are all
	/// the way up. Whoever is not a player keeps the engine's own sum, which their skill is worked into.
	/// </summary>
	public override Vector2 CurrentSpread
	{
		get
		{
			if ( Holder is not PlayerController || Info?.Data is not { } data ) return base.CurrentSpread;
			float least = MathX.Lerp( data.SpreadMin, data.CrouchSpreadMin, _crouch );
			float most = MathX.Lerp( data.SpreadMax, data.CrouchSpreadMax, _crouch );
			if ( Aim >= 1 ) least = data.AimSpread;
			return new Vector2( (least + (most - least) * _spread) * 2 );
		}
	}

	/// <summary>The game's PM_AdjustAimSpreadScale: what opens the spread holds off its settling.</summary>
	void UpdateSpread( PlayerController player, WeaponData data )
	{
		float dt = Time.Delta;
		if ( dt <= 0 ) return;
		_crouch = _crouch.Approach( player.IsDucking ? 1 : 0, dt / 0.2f );

		var aim = player.EyeAngles;
		var last = _lastAim ?? aim;
		_lastAim = aim;

		float add = 0;
		if ( Aim < 1 && data.SpreadDecay > 0 )
		{
			add += (MathF.Abs( MathX.DeltaDegrees( last.pitch, aim.pitch ) ) + MathF.Abs( MathX.DeltaDegrees( last.yaw, aim.yaw ) )) * 0.01f * data.SpreadTurnAdd;
			float speed = player.Velocity.WithZ( 0 ).Length;
			if ( speed > SpreadMoveSpeed && !player.WishVelocity.IsNearZeroLength ) add += data.SpreadMoveAdd * speed / SpreadRunSpeed * dt;
			if ( !player.IsOnGround ) add += SpreadAirAdd * dt;
		}

		if ( add > 0 ) _spread += add;
		// a weapon that gives no rate settles at once
		else if ( data.SpreadDecay <= 0 ) _spread = 0;
		else _spread -= data.SpreadDecay * (!player.IsOnGround ? 0.5f : player.IsDucking ? data.CrouchSpreadDecay : 1) * dt;

		_spread += HurtSpread( player );
		// the knife, and pulling the gun out after it
		if ( CrosshairKnifed ) _spread = 1;
		_spread = Math.Clamp( _spread, 0, 1 );
	}

	/// <summary>
	/// What being hurt adds: each hundredth of the player's health one part of 255, and no more than 127. Health is watched
	/// because only the host hears of the damage itself.
	/// </summary>
	float HurtSpread( PlayerController player )
	{
		foreach ( var body in player.GetComponents<IDamageable>() )
		{
			if ( body.MaxHealth <= 0 ) continue;
			float lost = _lastHealth - body.Health;
			_lastHealth = body.Health;
			return lost > 0 ? MathF.Min( MathF.Floor( 100 * lost / body.MaxHealth ), 127 ) / 255 : 0;
		}
		return 0;
	}

	/// <summary>A shot opens it for those after, but not with the sights all the way up.</summary>
	void OpenSpreadForShot( WeaponData data )
	{
		if ( Aim < 1 ) _spread = Math.Min( 1, _spread + data.SpreadFireAdd );
	}

	void PlayerController.IEvents.OnJumped()
	{
		if ( IsActive && !IsProxy ) _spread = Math.Min( 1, _spread + SpreadJumpAdd );
	}

	protected override void OnEquipped()
	{
		_spread = 1;
		_crouch = Holder is PlayerController { IsDucking: true } ? 1 : 0;
		_lastAim = null;
		_lastHealth = 0;
		_drawn = DeployTime;
		WatchHands();
		base.OnEquipped();
		QuickEquip();
	}

	bool CrosshairKnifed => Busy && _knifing;

	/// <summary>The game has no cross hair while the gun is drawn, a round or magazine goes in, or the knife is used.</summary>
	bool CrosshairAway => _drawn > 0 || CrosshairKnifed || IsReloading && ViewModel?.GetComponent<IWWeaponView>() is { Reloading: true };

	/// <summary>The game's Bullet_Endpos: thrown off by up to the spread in any direction, more often near the middle.</summary>
	static Vector3 Stray( Vector3 forward, float degrees )
	{
		float angle = Game.Random.Float( 0, MathF.PI * 2 );
		float off = Game.Random.Float( 0, 1 ) * MathF.Tan( degrees.DegreeToRadian() );
		var look = Rotation.LookAt( forward );
		return (look.Forward + look.Right * MathF.Cos( angle ) * off + look.Up * MathF.Sin( angle ) * off).Normal;
	}
}
