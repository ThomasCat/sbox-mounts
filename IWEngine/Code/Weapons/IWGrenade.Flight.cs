using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// What launchers fire. A launched grenade falls as a thrown one does but goes off at what it strikes, if it has come far
/// enough to be live. A rocket flies straight, then begins to wander, and goes off at what it strikes or when its time is up.
/// </summary>
public sealed partial class IWGrenade
{
	float _flown;
	// struck something before it was live, and will not go off any more
	bool _dud;
	// a rocket's wander: when it next changes, and how fast it is turning
	float _wander;
	bool _wandering;
	Angles _turning;

	/// <summary>Fires one. On the host.</summary>
	internal static IWGrenade Fire( Scene scene, string game, WeaponInfo info, GameObject shooter, Vector3 position, Vector3 velocity ) =>
		Throw( scene, game, info, shooter, position, velocity, info.Data.Launched.Flight.LifeTime );

	void FlyLaunched( ThrowData thrown, FlightData flight, float dt )
	{
		if ( flight.Rocket ) Wander( flight, dt );
		var from = WorldPosition;
		Fly( thrown, dt );
		if ( _gone ) return;
		_flown += WorldPosition.Distance( from );
		// one that has come to rest without going off breaks up where it lies
		if ( _still ) Fizzle( _normal, _surface );
	}

	/// <summary>
	/// The game's rocket wander (G_RunMissile): after its first stretch a rocket takes a new rate of turn every so often,
	/// any at first, and from then on always back against the last.
	/// </summary>
	void Wander( FlightData flight, float dt )
	{
		if ( flight.WanderTime <= 0 || flight.WanderTurn <= 0 ) return;
		float speed = _velocity.Length;
		if ( speed <= 0 ) return;
		if ( !_wandering )
		{
			if ( _thrownAt < flight.WanderDistance / speed ) return;
			_wandering = true;
			_wander = flight.WanderTime;
			_turning = new Angles( Any(), Any(), Any() );
		}
		else if ( (_wander -= dt) <= 0 )
		{
			_wander += flight.WanderTime;
			float pitch = Game.Random.Float( 0, flight.WanderTurn ), yaw = Game.Random.Float( 0, flight.WanderTurn ), roll = Game.Random.Float( 0, flight.WanderTurn );
			_turning = new Angles( _turning.yaw < 0 ? -pitch : pitch, _turning.pitch > 0 ? -yaw : yaw, roll );
		}
		_angles += _turning * dt;
		_velocity = _angles.ToRotation().Forward * speed;

		float Any() => Game.Random.Float( -flight.WanderTurn, flight.WanderTurn );
	}

	/// <summary>
	/// What it does at something it strikes (MissileImpact). Live, it does its damage to that and goes off. Not yet live it
	/// is a dud from then on: it breaks up when it strikes hard and square, and bounces when it does not. Returns false for
	/// a bounce.
	/// </summary>
	bool Lands( ThrowData thrown, FlightData flight, in SceneTraceResult tr )
	{
		_dud |= _flown + tr.Distance < flight.ActivateDistance;
		var target = Person( tr.GameObject ) ?? tr.GameObject;
		if ( _dud )
		{
			const float square = 0.707f, hard = 500;
			if ( -_velocity.Normal.Dot( tr.Normal ) <= square || _velocity.Length < hard ) return false;
			Strike( tr, target, _velocity );
			Fizzle( tr.Normal, IWSurface.Of( tr ) );
			return true;
		}
		// the blast comes first, while all it might reach is still there, and leaves what was struck to its own damage
		int surface = IWSurface.Of( tr );
		_spared = target;
		Explode( thrown, tr.Normal, surface );
		Strike( tr, target, _velocity );
		return true;
	}

	// what it struck, which has had its damage already
	GameObject _spared;

	/// <summary>A dud's end.</summary>
	void Fizzle( Vector3 normal, int surface )
	{
		_gone = true;
		ShowDud( WorldPosition, normal, surface );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowDud( Vector3 position, Vector3 normal, int surface )
	{
		if ( Application.IsDedicatedServer || Thrown is not { Flight: { } flight } thrown || ContentMount is not { } mount ) return;
		const int dudRow = 11;
		var frame = new Transform( position, Rotation.LookAt( normal ) );
		IWFx.Play( Scene, mount, flight.DudEffect ?? mount.ImpactEffect( dudRow, surface ), frame );
		mount.PlaySound( flight.DudSound, position );
	}

	// ---- at each machine ---------------------------------------------------------------------

	IWFx.Instance _trail;
	SoundHandle _hum;

	/// <summary>Its smoke, and the sound of it going by, which is played again each time it runs out.</summary>
	void ShowFlight( FlightData flight, IWGameMount mount )
	{
		_trail ??= IWFx.Play( Scene, mount, flight.Trail, WorldTransform, GameObject );
		if ( flight.Sound is null ) return;
		if ( _hum is not { IsPlaying: true } ) _hum = mount.PlaySound( flight.Sound, WorldPosition );
		if ( _hum is not null ) _hum.Position = WorldPosition;
	}

	void EndFlight()
	{
		_trail?.Stop();
		_hum?.Stop();
	}
}
