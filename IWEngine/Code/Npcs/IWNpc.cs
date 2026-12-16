using IWEngine.Formats;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using System.Collections;

namespace IWEngine;

/// <summary>
/// One of the game's soldiers, or a dog, who fights as the game's do: he takes cover by what he can shoot from it, leans and
/// steps out of it to fire in bursts, keeps his head down under fire, runs at those who stay hidden and throws grenades to
/// shift them. The engine's own body, health and path finding carry him; none of its thinking is used.
/// </summary>
[Hide]
public sealed partial class IWNpc : BaseCombatNpc
{
	[Property, Hide] public string GameIdent { get; set; } = IWGameMount.FirstIdent;
	internal IWGameMount ContentMount => IWGameMount.Of( GameIdent );

	/// <summary>Which of the game's kinds of soldier he is.</summary>
	[Property, Hide] public string Soldier { get; set; }
	[Property, Hide] public IWNpcBody Body { get; set; }

	/// <summary>Whether he keeps with the nearest player, if he is on the players' side.</summary>
	[Property] public bool FollowsPlayer { get; set; } = true;

	SoldierData _data;
	SoldierData Data => _data ??= ContentMount?.GetSoldier( Soldier );
	bool IsDog => Data?.Dog == true;
	bool IsZombie => Data?.Zombie == true;
	/// <summary>Whether he is one of the dead, who always know where the living are.</summary>
	bool Undead => Data?.Undead == true;
	IWWeapon Gun => Weapon as IWWeapon;
	WeaponData GunData => Gun.IsValid() ? Gun.Info?.Data : null;

	IWBattle Battle => Scene.GetSystem<IWBattle>();
	NavigationLayer Nav => Movement as NavigationLayer;
	NavMeshAgent _agent;

	internal Vector3 Eye => Body.IsValid() && Body.TryGetBone( "tag_eye", out var eye ) ? eye.Position : EyePosition;
	internal bool SameSide( IWNpc other ) => other.Faction == Faction;

	protected override void OnStart()
	{
		if ( Networking.IsHost )
		{
			if ( Body.IsValid() && string.IsNullOrEmpty( Body.Character ) && Data is { Characters.Count: > 0 } data ) Body.Character = Game.Random.FromList( data.Characters );
			Scene.GetSystem<IWBattle>()?.Soldiers.Add( this );
		}
		base.OnStart();
		ContentMount?.ReadyWounds();
		if ( !Networking.IsHost ) return;
		_agent = GetComponent<NavMeshAgent>( true );
		if ( Nav is { } nav )
		{
			nav.MovementMode = NavigationLayer.MovementModes.Kinematic;
			// he turns by his own rules
			nav.TurnSpeed = 0;
		}
		Animation.TurnsBody = false;
		if ( Body.IsValid() ) Body.Noted += OnNote;
		(_home, _yaw) = (WorldPosition, WorldRotation.Yaw());
		_grenades = IsDog || Undead ? 0 : Math.Max( Data?.Grenades ?? 0, Game.Random.Int( 1, 3 ) );
		_voice = Game.Random.Int( 1, 8 );
	}

	protected override void OnDestroy()
	{
		Drop();
		LeaveCover();
		if ( Body.IsValid() ) Body.Noted -= OnNote;
		base.OnDestroy();
	}

	// ---- thinking in steps -------------------------------------------------------------------------

	// What he is doing, as the game's scripts run: each step is one thing after another, and may call for others inside it.
	// A step waits a frame by giving null and longer by giving a time; being hurt throws away all of it.
	readonly Stack<IEnumerator> _doing = [];
	float _wakes;

	void Drop()
	{
		while ( _doing.TryPop( out var step ) ) (step as IDisposable)?.Dispose();
		_wakes = 0;
	}

	/// <summary>Gives up whatever he is doing for something else.</summary>
	void Become( IEnumerator step )
	{
		Drop();
		StopShooting();
		_doing.Push( step );
	}

	void Step()
	{
		if ( Time.Now < _wakes ) return;
		if ( _doing.Count == 0 ) _doing.Push( IsZombie ? LiveAsZombie() : IsDog ? LiveAsDog() : Live() );
		// steps that finish at once go straight on to the next, but not for ever
		for ( int i = 0; i < 32 && _doing.TryPeek( out var step ); i++ )
		{
			if ( !step.MoveNext() )
			{
				// what it did may have thrown it away already
				if ( _doing.TryPeek( out var top ) && top == step ) _doing.Pop();
				continue;
			}
			if ( !_doing.TryPeek( out var still ) || still != step ) return;
			if ( step.Current is IEnumerator inner ) { _doing.Push( inner ); continue; }
			if ( step.Current is float wait ) _wakes = Time.Now + wait;
			return;
		}
	}

	protected override void Think()
	{
		if ( Data is null || !Body.IsValid() || Body.Rig is null ) return;
		Look();
		Step();
		Turn();
		TrackAim();
		Shoot();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost ) OffFeet();
		if ( Body.IsValid() ) Body.Advance();
		if ( !Networking.IsHost || _dying is null ) return;
		// the last of him is played out with no more thinking
		if ( !_dying.MoveNext() ) { _dying = null; FinishDeath(); }
	}

	// ---- off his feet ------------------------------------------------------------------------------

	bool _limp, _inAir, _getsUp;
	float _airTime;

	/// <summary>
	/// Picked up, thrown or knocked over, which the games have no notion of: the engine moves his body, and does no thinking
	/// for him meanwhile. In the air he kicks about as the game's soldiers do who fall out of a helicopter. Knocked over, he
	/// lies limp until the engine has him get up.
	/// </summary>
	void OffFeet()
	{
		if ( _gone || Data is null || !Body.IsValid() || Body.Rig is null ) return;
		if ( Body.Limp )
		{
			if ( !_limp ) LoseFooting();
			(_limp, _inAir, _getsUp) = (true, false, false);
			return;
		}
		if ( _limp )
		{
			_limp = false;
			StayHere();
			Become( GetUp() );
			_getsUp = true;
		}
		// the engine does not let him think until it has him up, which he does himself
		if ( _getsUp ) Step();

		_airTime = IsAirborne ? _airTime + Time.Delta : 0;
		// a step down is no fall
		bool air = PhysicsCarrier.IsValid() || _airTime > 0.25f;
		if ( air && !_inAir )
		{
			LoseFooting();
			_getsUp = false;
			Body.Play( IsDog ? "german_shepherd_run" : "fastrope_fall", 0.25f, loops: true );
		}
		else if ( !air && _inAir )
		{
			Drop();
			StayHere();
		}
		_inAir = air;
		if ( air ) Body.TakeMotion();
	}

	/// <summary>Whether he is in no state to play out being hurt.</summary>
	bool Helpless => _inAir || Body.IsValid() && Body.Limp;

	void LoseFooting()
	{
		Drop();
		StopShooting();
		LeaveCover();
		Plant();
		(Body.Aim, Body.Breathes) = (AimSet.None, false);
		_crouched = false;
	}

	/// <summary>Where he was put down is where he belongs now, and not where he was taken from.</summary>
	void StayHere() => (_home, _yaw) = (WorldPosition, WorldRotation.Yaw());

	/// <summary>Off his front he pushes himself up as the game has him do, and off his back he sits up into a crouch first.</summary>
	IEnumerator GetUp()
	{
		if ( IsDog ) yield return Do( "german_shepherd_idle", 0.1f );
		else if ( _crawls ) yield return Crawl();
		else yield return Do( Body.OnFront ? "prone_2_stand" : "exposed_crouch_2_stand", 0.1f );
		_getsUp = false;
	}

	// ---- the way he faces --------------------------------------------------------------------------

	float _yaw, _turnRate = 360;
	/// <summary>Something else turns him: an animation, or the way he runs.</summary>
	bool _turnHeld;

	float BodyYaw => WorldRotation.Yaw();

	void Turn()
	{
		if ( _turnHeld ) return;
		float off = MathX.DeltaDegrees( BodyYaw, _yaw );
		float step = _turnRate * Time.Delta;
		Face( MathF.Abs( off ) <= step ? _yaw : BodyYaw + MathF.Sign( off ) * step );
	}

	void Face( float yaw ) => WorldRotation = Rotation.FromYaw( yaw );
	float YawTo( Vector3 at ) => Rotation.LookAt( (at - WorldPosition).WithZ( 0 ) ).Yaw();
	float YawOff( Vector3 at ) => MathX.DeltaDegrees( BodyYaw, YawTo( at ) );

	// ---- playing animations ------------------------------------------------------------------------

	readonly HashSet<string> _said = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>What the bullets an animation itself calls for are fired for, if it does.</summary>
	bool _sprays;

	void OnNote( string note )
	{
		_said.Add( note );
		switch ( note.ToLowerInvariant() )
		{
			case "fire_spray" when _sprays: Spray(); break;
			case "fire" when IsZombie: Claw(); break;
			case "board" when IsZombie: TearBoard(); break;
			case "fire" when _sprays: Spray(); break;
			case "fire" when _swings: Swing(); break;
			case "dog_melee": Bite(); break;
			case "grenade_throw" or "grenade throw": LetGo(); break;
			case "reload_done": Gun?.Refill(); break;
			case "dropgun" or "gun_drop" when _dying is not null || _crawls: DropGun(); break;
			case "anim_pose = \"crouch\"": _crouched = true; break;
			case "anim_pose = \"stand\"": _crouched = false; break;
		}
	}

	/// <summary>
	/// Plays an animation to its end, or until it calls for something, moving him as it does. Given where he is to end up, he
	/// is brought there over the length of it.
	/// </summary>
	IEnumerator Do( string name, float blend = 0.2f, string until = null, float rate = 1, Transform? end = null, bool turns = true )
	{
		Plant();
		_said.Clear();
		if ( Body.Play( name, blend, rate, again: true ) is not { } clip ) yield break;
		(Body.Aim, Body.Breathes) = (AimSet.None, false);
		var start = new Transform( WorldPosition, Rotation.FromYaw( BodyYaw ) );
		var (whole, wholeYaw) = clip.WholeMotion;
		var began = start;
		if ( end is { } goal )
		{
			// where he would have to start to come out right, which he is eased to from where he really is
			var turn = Rotation.FromYaw( goal.Rotation.Yaw() - wholeYaw );
			began = new Transform( goal.Position - turn * whole, turn );
		}
		bool held = _turnHeld;
		_turnHeld = true;
		try
		{
			while ( true )
			{
				yield return null;
				float at = Body.Playing == name ? Body.ActionTime : clip.Length;
				var (move, yaw) = clip.Motion( at );
				if ( whole.Length > 1 || MathF.Abs( wholeYaw ) > 1 || end is not null )
				{
					var place = start.Position + start.Rotation * move;
					float facing = start.Rotation.Yaw() + yaw;
					if ( end is not null )
					{
						float share = clip.Length > 0 ? MathF.Min( 1, at / clip.Length * 1.5f ) : 1;
						place = Vector3.Lerp( place, began.Position + began.Rotation * move, share );
						facing += MathX.DeltaDegrees( facing, began.Rotation.Yaw() + yaw ) * share;
					}
					if ( turns ) Face( facing );
					Slide( place, end is not null );
				}
				if ( until is not null && _said.Contains( until ) || Body.ActionDone ) break;
			}
		}
		finally
		{
			_turnHeld = held;
			_yaw = BodyYaw;
		}
	}

	/// <summary>Moves him along the ground to where an animation has him, unless something is in the way.</summary>
	void Slide( Vector3 to, bool sure = false )
	{
		var from = WorldPosition;
		to.z = from.z;
		if ( !sure && from.Distance( to ) > 0.05f )
		{
			var ahead = (to - from).Normal;
			if ( Solid( from + Vector3.Up * 36, to + Vector3.Up * 36 + ahead * 14 ).Run().Hit ) return;
		}
		// down or up a step with it
		var floor = Solid( to + Vector3.Up * 20, to - Vector3.Up * 24 ).Run();
		if ( floor.Hit && !floor.StartedSolid ) to.z = floor.HitPosition.z;
		else if ( !sure ) return;
		WorldPosition = to;
	}

	SceneTrace Solid( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playerclip", "player", "playercontroller", "npc", "debris", "ragdoll" );

	/// <summary>Holds a pose, for an animation that goes round or one that is a single frame.</summary>
	void Pose( string name, AimSet aim = AimSet.None, float blend = 0.2f, bool breathes = false )
	{
		Plant();
		Body.Play( name, blend, loops: true );
		(Body.Aim, Body.Breathes) = (aim, breathes);
	}

	// ---- standing and crouching ----------------------------------------------------------------------

	bool _crouched;

	IEnumerator Stance( bool crouch )
	{
		if ( crouch == _crouched ) yield break;
		_crouched = crouch;
		yield return Do( crouch ? "exposed_stand_2_crouch" : "exposed_crouch_2_stand", turns: false );
		_crouched = crouch;
	}

	// ---- what he says -----------------------------------------------------------------------------------

	int _voice;
	string Voice => ContentMount?.GetCharacter( Body?.Character )?.Voice?.ToLowerInvariant();

	/// <summary>The sounds of a SEAL are named otherwise than his voice.</summary>
	string Nation => Voice switch { null => Data.Friendly ? "american" : ContentMount?.EnemyVoice, "seal" => "navyseal", var voice => voice };

	void Cry( string what )
	{
		if ( IsDog || Undead ) return;
		// World at War's have no numbers, and one is picked as it is played
		var alias = $"generic_{what}_{Nation}";
		Body.Say( ContentMount?.PickSound( $"{alias}_{_voice}" ) is null ? alias : $"{alias}_{_voice}" );
	}

	/// <summary>Calls something out to his side, in his own language.</summary>
	void Call( string what, float pause = 4 ) => Call( pause, what );

	/// <summary>Calls out one of several things, whichever his side has words for.</summary>
	void Call( float pause, params string[] whats )
	{
		if ( IsDog || Undead || ContentMount is not { } mount || !Battle.MaySpeak( Faction, pause ) ) return;
		var country = Nation switch
		{
			"american" => "us",
			"british" => "uk",
			"navyseal" => "ns",
			"taskforce" => "tf",
			"secretservice" => "ss",
			"arab" => "ab",
			"portuguese" => "pg",
			"shadowcompany" => "sc",
			"german" => "ge",
			"japanese" => "ja",
			_ => "ru",
		};
		foreach ( var what in whats.OrderBy( _ => Game.Random.Float() ) )
			for ( int i = 0; i < 4; i++ )
			{
				var alias = $"{country}_{(_voice + i) % 4}_{what}";
				if ( mount.PickSound( alias ) is null ) continue;
				Body.Say( alias );
				return;
			}
	}
}
