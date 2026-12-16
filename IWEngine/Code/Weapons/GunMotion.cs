using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// How the game moves the view and the gun in the hands, worked as it does: the gun lags the view as it turns, drifts
/// at rest, bobs and sinks as the player walks, and the view bobs with the steps and dips on landing. Positions are
/// against the view (forward, left, up) and angles are added to it.
/// </summary>
sealed class GunMotion
{
	/// <summary>The speed the game's players run at, which the walking sums are measured against.</summary>
	const float RunSpeed = 190, CrouchSpeed = 190 * 0.65f;

	/// <summary>Where the walk is in its cycle of two steps, as the game keeps it: 0 to 256.</summary>
	float _cycle;
	float _speed;
	bool _crouched, _sprinting;

	Angles _lastView;
	bool _hasLast;
	/// <summary>How far the gun has lagged the turn: across and up, and in its own pitch and yaw.</summary>
	float _swayLeft, _swayUp, _swayPitch, _swayYaw;

	Vector3 _move, _turn;
	/// <summary>How far into its sprint the gun is, from 0 to 1, where the weapon says where that takes it.</summary>
	float _sprint;
	float _idleTime, _idleShare = 1;

	float _clock, _landed = -10, _dip, _falling;
	bool _wasOnGround = true;

	/// <summary>The view's bob, up the world and along its right, and its dip on landing.</summary>
	public float ViewUp { get; private set; }
	public float ViewRight { get; private set; }
	/// <summary>The gun against the view.</summary>
	public Vector3 GunOffset { get; private set; }
	public Angles GunAngles { get; private set; }
	/// <summary>How the view itself turns with the sights up: a scope drifts and bobs, and iron sights bob a little.</summary>
	public Angles ViewTurn { get; private set; }

	/// <summary>The gun's own throw from a shot: how far it has turned up and across, and how fast.</summary>
	float _kickPitch, _kickYaw, _kickPitchSpeed, _kickYawSpeed;
	float _viewIdleTime, _viewIdleShare = 1;
	float _viewBobShare = 1;

	/// <summary>
	/// Whether the view bobs at a sprint as it does in the game. Off unless asked for: the player here sprints faster than
	/// the game's, and the steps then shake the view too quickly.
	/// </summary>
	[ConVar( "cod4.sprintbob", ConVarFlags.Saved, Help = "Bob the view while sprinting with a Call of Duty weapon" )]
	public static bool SprintViewBob { get; set; }

	public void Update( WeaponData d, float dt, Angles view, Vector3 velocity, bool onGround, bool crouched, float aim, float gravity, bool sprinting = false )
	{
		_sprinting = sprinting;
		if ( dt <= 0 ) return;
		_clock += dt;
		float speed = velocity.WithZ( 0 ).Length;
		_speed = speed;
		_crouched = crouched;
		float runSpeed = crouched ? CrouchSpeed : RunSpeed;
		bool aimed = aim > 0.5f;

		// the steps: the cycle goes round faster the nearer the player is to running
		if ( onGround && speed >= 10 )
		{
			float factor = crouched ? (aimed ? 0.315f : 0.34f) : (aimed ? 0.305f : 0.335f);
			if ( sprinting ) factor *= d.SprintPace;
			_cycle = (_cycle + factor * MathF.Min( speed / runSpeed, 2 ) * dt * 1000) % 256;
		}
		else if ( speed < 1 ) _cycle = 0;

		// landing: the view sinks by more the further the fall, over 150 ms, and comes back over 300
		if ( !onGround ) _falling = MathF.Min( _falling, velocity.z );
		else if ( !_wasOnGround )
		{
			float height = _falling * _falling / (2 * MathF.Max( gravity, 1 ));
			if ( height > 12 )
			{
				_dip = -MathF.Min( (int)((height - 12) / 26 * 4 + 4), 24 );
				_landed = _clock;
			}
			_falling = 0;
		}
		_wasOnGround = onGround;

		_sprint = d.SprintMove is null ? 0 : _sprint.Approach( sprinting ? 1 : 0, dt / MathF.Max( sprinting ? d.SprintIn : d.SprintOut, 0.001f ) );
		UpdateSway( d, dt, view, aim );
		UpdateKick( d, dt, aim );
		UpdateMove( d, dt, speed, crouched, aim );

		// the view's bob
		float vertical = Amplitude( crouched, true ), across = Amplitude( crouched, false );
		float c = _cycle / 255 * MathF.PI * 2 + MathF.PI * 2;
		// at a sprint only the view's bob goes, over a fifth of a second: the gun's own bob and the dip on landing stay
		_viewBobShare = _viewBobShare.Approach( sprinting && !SprintViewBob ? 0 : 1, dt * 5 );
		ViewUp = MathF.Min( 8, speed * vertical ) * (MathF.Sin( c + c ) + MathF.Sin( c * 4 + MathF.PI / 2 ) * 0.2f) * 0.75f * _viewBobShare + Land( 1 );
		ViewRight = MathF.Min( 8, speed * across ) * MathF.Sin( c ) * _viewBobShare;

		// the walking and crouching shift of the gun goes as the sights come up, and is gone by halfway
		float moveShare = aim < 0.5f ? 1 - aim * 2 : 0;
		GunOffset = new Vector3( _move.x * moveShare, _move.y * moveShare - _swayLeft, _move.z * moveShare + _swayUp + Land( 0.25f ) );
		GunAngles = GunTurn( d, dt, speed, crouched, aim );
		ViewTurn = AimedView( d, dt, speed, crouched, aim );
	}

	/// <summary>A shot sets the gun turning, up and to a side by a random amount in the weapon's range.</summary>
	public void Kick( WeaponData d, float aim )
	{
		var kick = aim > 0 ? d.AimGunKick : d.HipGunKick;
		_kickPitchSpeed += Game.Random.Float( kick[2], kick[3] );
		_kickYawSpeed += Game.Random.Float( kick[4], kick[5] );
	}

	/// <summary>
	/// The gun is pulled back toward rest, and its turn slows in proportion and steadily, in 5 ms steps until both
	/// axes settle, as the game works it.
	/// </summary>
	void UpdateKick( WeaponData d, float dt, float aim )
	{
		float Mix( int i ) => d.HasAim ? d.HipGunKick[i] + (d.AimGunKick[i] - d.HipGunKick[i]) * aim : d.HipGunKick[i];
		float accel = Mix( 6 ), most = Mix( 7 ), slowing = Mix( 8 ), steady = Mix( 9 );
		while ( dt > 0 )
		{
			float step = MathF.Min( dt, 0.005f );
			dt -= step;
			bool pitchDone = KickAxis( ref _kickPitch, ref _kickPitchSpeed, step, d.GunMaxPitch, accel, most, slowing, steady );
			bool yawDone = KickAxis( ref _kickYaw, ref _kickYawSpeed, step, d.GunMaxYaw, accel, most, slowing, steady );
			if ( pitchDone && yawDone ) break;
		}
	}

	static bool KickAxis( ref float angle, ref float speed, float dt, float max, float accel, float most, float slowing, float steady )
	{
		if ( MathF.Abs( angle ) < 0.25f && MathF.Abs( speed ) < 1 )
		{
			angle = speed = 0;
			return true;
		}
		angle += speed * dt;
		if ( angle > max ) { angle = max; if ( speed > 0 ) speed = 0; }
		else if ( angle < -max ) { angle = -max; if ( speed < 0 ) speed = 0; }
		if ( angle > 0 ) speed -= accel * dt;
		else if ( angle < 0 ) speed += accel * dt;
		speed -= slowing * speed * dt;
		speed = speed > 0 ? MathF.Max( speed - steady * dt, 0 ) : MathF.Min( speed + steady * dt, 0 );
		speed = Math.Clamp( speed, -most, most );
		return false;
	}

	/// <summary>
	/// With the sights up the game turns the view as well as the gun. A scoped weapon hands its whole drift and bob to
	/// the view, since no gun is shown to carry them; any weapon then bobs the view by its own share as the player walks.
	/// </summary>
	Angles AimedView( WeaponData d, float dt, float speed, bool crouched, float aim )
	{
		float pitch = 0, yaw = 0, roll = 0;
		if ( aim <= 0 ) return default;
		if ( d.AimOverlayed )
		{
			float amount = d.HasAim ? d.HipIdle + (d.AimIdle - d.HipIdle) * aim : d.HipIdle;
			float rate = d.HasAim ? d.HipIdleSpeed + (d.AimIdleSpeed - d.HipIdleSpeed) * aim : d.HipIdleSpeed;
			if ( amount == 0 ) { amount = 80; rate = 1; }
			float stance = crouched ? d.CrouchIdle : 1;
			_viewIdleShare = _viewIdleShare < stance ? MathF.Min( _viewIdleShare + dt * 0.5f, stance ) : MathF.Max( _viewIdleShare - dt * 0.5f, stance );
			float size = amount * _viewIdleShare * aim;
			_viewIdleTime += rate * dt * 1000;
			yaw += MathF.Sin( _viewIdleTime * 0.0007f ) * size * 0.01f;
			pitch += MathF.Sin( _viewIdleTime * 0.001f ) * size * 0.01f;

			var (bobPitch, bobYaw, bobRoll) = GunBob( d, speed, crouched );
			float keep = (1 - (1 - d.AimBob) * aim) * aim;
			pitch += bobPitch * keep;
			yaw += bobYaw * keep;
			roll += bobRoll * keep;
		}
		if ( d.AimViewBob != 0 )
		{
			float c = _cycle / 255 * MathF.PI * 2;
			float share = aim * d.AimViewBob;
			pitch -= MathF.Min( speed * Amplitude( crouched, true ), 45 ) * (MathF.Sin( c + c ) + MathF.Sin( c * 4 + MathF.PI / 2 ) * 0.2f) * 0.75f * share;
			yaw -= MathF.Min( speed * Amplitude( crouched, false ), 45 ) * MathF.Sin( c ) * share;
		}
		return new Angles( pitch, yaw, roll );
	}

	/// <summary>The walking bob's turn of the gun, a quarter turn ahead of the view's.</summary>
	(float Pitch, float Yaw, float Roll) GunBob( WeaponData d, float speed, bool crouched )
	{
		float c = _cycle / 255 * MathF.PI * 2 + MathF.PI / 4;
		float pace = 0.16f * speed, across = Amplitude( crouched, false ), vertical = Amplitude( crouched, true );
		if ( _sprinting ) (across, vertical) = (across * d.SprintBobAcross, vertical * d.SprintBobUp);
		float pitch = -(MathF.Sin( c + c ) + MathF.Sin( c * 4 + MathF.PI / 2 ) * 0.2f) * 0.75f * MathF.Min( pace * vertical, 10 );
		float yaw = -MathF.Min( pace * across, 10 ) * MathF.Sin( c );
		float roll = MathF.Min( MathF.Sin( c - 0.4712389f ) * MathF.Min( pace * 1.5f * across, 10 ), 0 );
		return (pitch, yaw, roll);
	}

	/// <summary>The game's walking bob: the same size each way, a little more crouched, and much more at a sprint.</summary>
	float Amplitude( bool crouched, bool vertical ) => _sprinting ? (vertical ? 0.014f : 0.02f) : crouched ? 0.0075f : 0.007f;

	float Land( float share )
	{
		float t = (_clock - _landed) * 1000;
		if ( t <= 0 ) return 0;
		if ( t < 150 ) return t / 150 * _dip * share;
		if ( t < 450 ) return (1 - (t - 150) / 300) * _dip * share;
		return 0;
	}

	static float Mix( float[] hip, float[] aimed, int i, float aim, bool hasAim ) => hasAim ? hip[i] + (aimed[i] - hip[i]) * aim : hip[i];

	/// <summary>
	/// The turn of the view since the last frame, per sixtieth of a second and no more than the weapon answers to,
	/// sets where the gun is going; it closes on that at the weapon's rate.
	/// </summary>
	void UpdateSway( WeaponData d, float dt, Angles view, float aim )
	{
		if ( !_hasLast ) { _lastView = view; _hasLast = true; }
		float pitch = Delta( view.pitch, _lastView.pitch ), yaw = Delta( view.yaw, _lastView.yaw );
		_lastView = view;
		// a scope shows no gun, and the gun stops where it was
		if ( aim > 0 && d.AimOverlayed ) return;

		float most = Mix( d.HipSway, d.AimSway, 0, aim, d.HasAim ), rate = Mix( d.HipSway, d.AimSway, 1, aim, d.HasAim );
		float perTick = 1 / (dt * 60);
		pitch = Math.Clamp( pitch * perTick, -most, most );
		yaw = Math.Clamp( yaw * perTick, -most, most );

		_swayLeft = Track( yaw * Mix( d.HipSway, d.AimSway, 4, aim, d.HasAim ), _swayLeft, rate, dt );
		_swayUp = Track( pitch * Mix( d.HipSway, d.AimSway, 5, aim, d.HasAim ), _swayUp, rate, dt );
		_swayPitch = Track( pitch * Mix( d.HipSway, d.AimSway, 2, aim, d.HasAim ), _swayPitch, rate, dt );
		_swayYaw = Track( yaw * Mix( d.HipSway, d.AimSway, 3, aim, d.HasAim ), _swayYaw, rate, dt );
	}

	static float Delta( float a, float b )
	{
		float d = (a - b) % 360;
		if ( d > 180 ) d -= 360;
		if ( d < -180 ) d += 360;
		return d;
	}

	/// <summary>The game's chase: a share of the way each second, the whole way once that would overshoot.</summary>
	static float Track( float target, float current, float rate, float dt )
	{
		float gap = target - current, step = gap * rate * dt;
		return MathF.Abs( gap ) > 0.001f && MathF.Abs( step ) <= MathF.Abs( gap ) ? current + step : target;
	}

	/// <summary>The game's steady chase: a share of the way each second, but never slower than a tenth of a unit a second.</summary>
	static float Approach( float target, float current, float rate, float dt )
	{
		if ( current == target ) return current;
		float step = (target - current) * dt * rate;
		return target > current ? MathF.Min( current + MathF.Max( dt * 0.1f, step ), target ) : MathF.Max( current + MathF.Min( dt * -0.1f, step ), target );
	}

	/// <summary>Moving shifts the gun by a share of the weapon's move offset that grows with speed; crouching shifts it too.</summary>
	void UpdateMove( WeaponData d, float dt, float speed, bool crouched, float aim )
	{
		float runSpeed = crouched ? CrouchSpeed : RunSpeed;
		float least = crouched ? d.CrouchMoveMinSpeed : d.StandMoveMinSpeed;
		var target = Vector3.Zero;
		if ( speed > least && runSpeed > least )
		{
			float share = Math.Clamp( (speed - least) / (runSpeed - least), 0, 1 );
			var move = crouched ? d.CrouchMove : d.StandMove;
			target = new Vector3( move[0], move[1], move[2] ) * share;
		}
		if ( crouched ) target += new Vector3( d.CrouchOffset[0], d.CrouchOffset[1], d.CrouchOffset[2] );
		_move = new Vector3( Approach( target.x, _move.x, d.MoveRate, dt ), Approach( target.y, _move.y, d.MoveRate, dt ), Approach( target.z, _move.z, d.MoveRate, dt ) );
		_move = Sprinted( _move, d.SprintMove, dt );
	}

	/// <summary>
	/// Draws the gun toward where a sprint has it, harder the further into the sprint it is, until it is held there; as it
	/// ends the gun is let go again by the same measure. The game does this once a frame, of which it is taken to have sixty.
	/// </summary>
	Vector3 Sprinted( Vector3 at, float[] to, float dt )
	{
		if ( _sprint <= 0 || to is null ) return at;
		return Vector3.Lerp( at, new Vector3( to[0], to[1], to[2] ) * _sprint, 1 - MathF.Pow( 1 - _sprint, dt * 60 ) );
	}

	Angles GunTurn( WeaponData d, float dt, float speed, bool crouched, float aim )
	{
		float pitch = 0, yaw = 0, roll = 0;

		// moving turns the gun too, less as the sights come up
		float runSpeed = crouched ? CrouchSpeed : RunSpeed;
		float least = crouched ? d.CrouchRotMinSpeed : d.StandRotMinSpeed;
		var target = Vector3.Zero;
		if ( speed > least && runSpeed > least )
		{
			float share = Math.Clamp( (speed - least) / (runSpeed - least), 0, 1 );
			var turn = crouched ? d.CrouchRot : d.StandRot;
			target = new Vector3( turn[0], turn[1], turn[2] ) * share * (1 - aim);
		}
		_turn = new Vector3( Approach( target.x, _turn.x, d.RotRate, dt ), Approach( target.y, _turn.y, d.RotRate, dt ), Approach( target.z, _turn.z, d.RotRate, dt ) );
		_turn = Sprinted( _turn, d.SprintRot, dt );
		if ( aim < 0.5f )
		{
			float share = 1 - aim * 2;
			pitch += _turn.x * share;
			yaw += _turn.y * share;
			roll += _turn.z * share;
		}

		// the drift at rest: three slow waves of a few tenths of a degree
		float amount = d.HasAim ? d.HipIdle + (d.AimIdle - d.HipIdle) * aim : d.HipIdle;
		float rate = d.HasAim ? d.HipIdleSpeed + (d.AimIdleSpeed - d.HipIdleSpeed) * aim : d.HipIdleSpeed;
		if ( amount == 0 ) { amount = 80; rate = 1; }
		float stance = crouched ? d.CrouchIdle : 1;
		_idleShare = _idleShare < stance ? MathF.Min( _idleShare + dt * 0.5f, stance ) : MathF.Max( _idleShare - dt * 0.5f, stance );
		amount *= _idleShare;
		if ( d.AimOverlayed ) amount *= 1 - aim;
		_idleTime += rate * dt * 1000;
		roll += MathF.Sin( _idleTime * 0.0005f ) * amount * 0.01f;
		yaw += MathF.Sin( _idleTime * 0.0007f ) * amount * 0.01f;
		pitch += MathF.Sin( _idleTime * 0.001f ) * amount * 0.01f;

		// the walking bob
		var (bobPitch, bobYaw, bobRoll) = GunBob( d, speed, crouched );
		float keep = 1 - (1 - d.AimBob) * aim;
		if ( d.AimOverlayed ) keep *= 1 - aim;
		pitch += bobPitch * keep;
		yaw += bobYaw * keep;
		roll += bobRoll * keep;

		// the sights tip by the weapon's own amount when up, and a shot throws the gun
		if ( d.HasAim ) pitch += d.AimPitch * aim;
		return new Angles( pitch - _swayPitch + _kickPitch, yaw - _swayYaw + _kickYaw, roll );
	}
}
