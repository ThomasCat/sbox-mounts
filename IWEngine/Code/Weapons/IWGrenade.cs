using IWEngine.Formats;
using IWEngine.IW4;

namespace IWEngine;

/// <summary>
/// A grenade that has been thrown, or a charge that has been set. The host flies it as the game does: it falls, bounces by
/// what it strikes, comes to rest or sticks, and goes off when its fuse is out, its thrower says so, someone walks past it
/// or it is shot, going by which it is.
/// </summary>
[Hide]
[Alias( "IW3.Cod4Grenade", "Cod4Grenade" )]
public sealed partial class IWGrenade : Component, Component.IDamageable
{
	/// <summary>The game it is from, by the ident of its mount.</summary>
	[Property, Hide] public string GameIdent { get; set; } = IWGameMount.FirstIdent;
	IWGameMount ContentMount => IWGameMount.Of( GameIdent );

	internal const string ThrownTag = "cod4thrown";

	const float Gravity = 800;
	/// <summary>How long one lasts that has no fuse and never lands.</summary>
	const float LongestFlight = 30;
	/// <summary>The scripts wait for a charge to lie still before it can be set off.</summary>
	const float ArmTime = 0.2f;

	[Property] public string WeaponName { get; set; }
	[Property] public GameObject Thrower { get; set; }
	/// <summary>Whether it is a charge that has been set and is ready.</summary>
	[Sync( SyncFlags.FromHost )] public bool Armed { get; set; }

	WeaponInfo _info;
	ThrowData Thrown => (_info ??= ContentMount?.GetWeaponInfo( WeaponName ))?.Data is { } data ? data.Thrown ?? data.Launched : null;
	/// <summary>Smoke that marks where an airdrop is to come down.</summary>
	StreakInfo Marks => Streaks.Of( WeaponName );
	bool IsCharge => Thrown is { Timed: false, Flight: null, Breaks: false } && Marks is null;

	Vector3 _velocity, _normal = Vector3.Up;
	Angles _angles;
	float _pitchRate, _rollRate;
	bool _still;
	int _surface;
	GameObject _on;
	Transform _onAt;
	TimeSince _lain, _thrownAt = 0;
	TimeUntil _fuse;
	TimeUntil? _blow;
	GameObject _blownBy;
	bool _gone;
	readonly HashSet<GameObject> _struck = [];

	/// <summary>Throws one. On the host.</summary>
	internal static IWGrenade Throw( Scene scene, string game, WeaponInfo info, GameObject thrower, Vector3 position, Vector3 velocity, float fuse )
	{
		var go = scene.CreateObject( true );
		go.Name = info.Title;
		go.NetworkMode = NetworkMode.Object;
		go.Tags.Add( ThrownTag );
		go.Tags.Add( "removable" );
		go.WorldPosition = position;

		var grenade = go.AddComponent<IWGrenade>();
		grenade.GameIdent = game;
		grenade.WeaponName = info.Data.Name;
		grenade.Thrower = thrower;
		grenade.Launch( info.Data.Thrown ?? info.Data.Launched, velocity, fuse );
		go.NetworkSpawn();
		return grenade;
	}

	void Launch( ThrowData thrown, Vector3 velocity, float fuse )
	{
		_velocity = velocity;
		_fuse = thrown.Timed || thrown.Flight is not null ? fuse : LongestFlight;
		_angles = velocity.IsNearZeroLength ? default : Rotation.LookAt( velocity ).Angles();
		if ( thrown.Tumbles )
		{
			_angles.pitch -= 120;
			_pitchRate = Either( 320, 800 );
			_rollRate = Either( 180, 540 );
		}
		WorldRotation = _angles.ToRotation();
	}

	/// <summary>Has its fuse burn from the start again.</summary>
	internal void Rewind() { if ( Thrown is { Timed: true } thrown ) _fuse = thrown.Fuse; }

	static float Either( float least, float most ) => Game.Random.Float( least, most ) * (Game.Random.Int( 0, 1 ) == 0 ? -1 : 1);

	/// <summary>The charges of a kind that someone has out.</summary>
	internal static IEnumerable<IWGrenade> Charges( Scene scene, GameObject thrower, string weapon ) =>
		scene.GetAllComponents<IWGrenade>().Where( g => g.Thrower == thrower && !g._gone && string.Equals( g.WeaponName, weapon, StringComparison.OrdinalIgnoreCase ) );

	protected override async Task OnLoad()
	{
		if ( ContentMount is null ) await Sandbox.Mounting.Directory.Mount( GameIdent );
	}

	protected override void OnStart()
	{
		if ( Thrown is not { } thrown || ContentMount.LoadModel( thrown.Model ) is not { } model ) return;
		var renderer = AddComponent<ModelRenderer>();
		renderer.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		renderer.Model = model;
		ContentMount.Threw( this );
		if ( !IsCharge ) return;

		// a charge can be shot, but is no more in the way of a player than the rest of what lies about
		IWMapCollision.Ensure( Scene );
		if ( !IsProxy ) Tags.Add( IWMapCollision.ModelTag );
		var box = AddComponent<BoxCollider>();
		box.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		box.Center = model.Bounds.Center;
		box.Scale = model.Bounds.Size;
	}

	protected override void OnDestroy()
	{
		_light?.End();
		_trail?.Stop();
		EndFlight();
	}

	// ---- flight ------------------------------------------------------------------------------

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _gone || Thrown is not { } thrown ) return;

		// what someone has set goes when they do
		if ( IsCharge && !Thrower.IsValid() )
		{
			_gone = true;
			GameObject.Destroy();
			return;
		}
		if ( Marks is { } streak && _still && _lain > thrown.Fuse ) { Signal( streak, thrown ); return; }
		if ( _blow is { } blow && blow <= 0 || _fuse <= 0 && (thrown.Timed || !_still) )
		{
			Explode( thrown );
			return;
		}

		if ( thrown.Flight is { } flight )
		{
			FlyLaunched( thrown, flight, Time.Delta );
			return;
		}

		if ( _leaping ) { Rise( Time.Delta ); return; }
		if ( _still && !KeepStill() )
		{
			_still = Armed = false;
			_velocity = Vector3.Zero;
			if ( !thrown.Timed ) _fuse = LongestFlight;
		}
		if ( !_still ) Fly( thrown, Time.Delta );
		else if ( IsCharge && !Armed && _lain > ArmTime ) Armed = true;

		if ( Armed && thrown.Leap is { } leap ) WatchAbout( leap );
		else if ( Armed && thrown.Sticks == Stickiness.GroundWithYaw && _blow is null ) Watch();
	}

	/// <summary>Goes along with what it lies on. Returns false once there is nothing there any more.</summary>
	bool KeepStill()
	{
		if ( !_on.IsValid() || !_on.Active ) return false;
		var at = _on.WorldTransform.ToWorld( _onAt );
		if ( !at.Position.AlmostEqual( WorldPosition, 0.01f ) || at.Rotation.Distance( WorldRotation ) > 0.1f )
		{
			WorldPosition = at.Position;
			WorldRotation = at.Rotation;
		}
		return true;
	}

	SceneTrace Path( Vector3 from, Vector3 to )
	{
		var trace = Scene.Trace.Ray( from, to ).WithoutTags( "trigger", "playerclip", "bulletclip", "debris", ThrownTag ).UseHitboxes().IgnoreGameObjectHierarchy( GameObject );
		return Thrower.IsValid() ? trace.IgnoreGameObjectHierarchy( Thrower ) : trace;
	}

	void Fly( ThrowData thrown, float dt )
	{
		_angles.pitch += _pitchRate * dt;
		_angles.roll += _rollRate * dt;

		float gravity = thrown.Flight is { Rocket: true } ? 0 : Gravity;
		var position = WorldPosition;
		float left = dt;
		for ( int i = 0; i < 4 && left > 0.0001f && !_still; i++ )
		{
			var next = position + _velocity * left + Vector3.Down * (0.5f * gravity * left * left);
			var trace = Path( position, next );
			var tr = trace.Run();
			// thrown right up against someone it begins inside them, which must not hide the ground under them both
			for ( int k = 0; k < 4 && tr.StartedSolid && Person( tr.GameObject ) is { } inside; k++ )
			{
				trace = trace.IgnoreGameObjectHierarchy( inside );
				tr = trace.Run();
			}
			if ( !tr.Hit || tr.StartedSolid )
			{
				position = next;
				_velocity += Vector3.Down * gravity * left;
				break;
			}
			float spent = left * tr.Fraction;
			_velocity += Vector3.Down * gravity * spent;
			left -= spent;
			position = tr.EndPosition + tr.Normal * 0.1f;
			if ( thrown.Flight is { } flight )
			{
				WorldPosition = position;
				if ( Lands( thrown, flight, tr ) ) return;
			}
			else if ( thrown.Breaks )
			{
				WorldPosition = position;
				Explode( thrown, tr.Normal, IWSurface.Of( tr ) );
				return;
			}
			Bounce( thrown, tr );
		}

		// a launched grenade points the way it falls until it has struck something
		if ( thrown.Flight is { Rocket: false } && !thrown.Tumbles && !_dud ) _angles = Rotation.LookAt( _velocity ).Angles();
		WorldPosition = position;
		WorldRotation = _angles.ToRotation();
		if ( !_still ) return;
		_lain = 0;
		_onAt = _on.WorldTransform.ToLocal( new Transform( WorldPosition, WorldRotation ) );
	}

	/// <summary>
	/// The game's BounceMissile: it keeps a share of its speed that goes by the surface and by how squarely it struck, and
	/// stops where it sticks or once it is slow on ground that is level enough.
	/// </summary>
	void Bounce( ThrowData thrown, in SceneTraceResult tr )
	{
		var normal = tr.Normal;
		int surface = IWSurface.Of( tr );
		var before = _velocity;
		float speed = before.Length, into = before.Dot( normal );
		_velocity = before - normal * (2 * into);
		if ( speed > 0 && into < 0 )
		{
			float along = thrown.BounceAlong[surface];
			_velocity *= along + -into / speed * (thrown.BounceInto[surface] - along);
		}

		var person = Person( tr.GameObject );
		Strike( tr, person ?? tr.GameObject, before );

		bool level = normal.z > 0.7f;
		// semtex stays on people as well
		if ( (person is null || thrown.SticksToPeople) && tr.GameObject.IsValid()
			&& (thrown.Sticks == Stickiness.All || level && (thrown.Sticks is Stickiness.Ground or Stickiness.GroundWithYaw || _velocity.Length < 20)) )
		{
			_still = true;
			_velocity = Vector3.Zero;
			_normal = normal;
			_surface = surface;
			_on = person ?? tr.GameObject;
			Settle( thrown, normal );
		}
		else Turn( normal );

		if ( (_velocity - before).Length > 100 ) HearBounce( tr.EndPosition, normal, surface );
	}

	/// <summary>The player or character an object is part of, if it is one's.</summary>
	static GameObject Person( GameObject go )
	{
		if ( !go.IsValid() ) return null;
		if ( go.GetComponentInParent<PlayerController>() is { } player ) return player.GameObject;
		return go.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is { } npc ? npc.GameObject : null;
	}

	/// <summary>Being hit by one hurts, if not by much.</summary>
	void Strike( in SceneTraceResult tr, GameObject target, Vector3 velocity )
	{
		if ( _info.Data.Damage <= 0 || IsCharge || velocity.Length < 100 || !target.IsValid() || !_struck.Add( target ) ) return;
		if ( target.GetComponentInParent<IDamageable>() is not { } victim ) return;
		var damage = new DamageInfo { Damage = _info.Data.Damage, Attacker = Thrower, Weapon = GameObject, Origin = WorldPosition, Position = tr.EndPosition };
		if ( Thrown.Flight is not null && !_dud )
		{
			damage.Tags.Add( "explosion" );
			if ( !Ragdolled( target ) ) damage.Impulse = velocity.Normal * 30000;
		}
		else damage.Tags.Add( "impact" );
		victim.OnDamage( damage );
	}

	static float Turned( float angle ) => MathX.DeltaDegrees( 0, angle );

	/// <summary>How far it has to lean for its length to lie along a slope, facing the way it does.</summary>
	static float LeanOn( float yaw, Vector3 normal )
	{
		if ( MathF.Abs( normal.z ) < 0.001f ) return 0;
		return MathF.Atan( normal.Dot( Rotation.FromYaw( yaw ).Forward ) / normal.z ).RadianToDegree();
	}

	/// <summary>How it lies: a grenade along the ground on whichever side is nearer, a charge with its back to what it is on.</summary>
	void Settle( ThrowData thrown, Vector3 normal )
	{
		_pitchRate = _rollRate = 0;
		if ( thrown.Sticks == Stickiness.None )
		{
			bool over = MathF.Abs( Turned( _angles.pitch ) ) > 90;
			_angles.pitch = LeanOn( _angles.yaw, normal ) + (over ? 180 : 0);
			return;
		}
		var ahead = thrown.Sticks == Stickiness.GroundWithYaw ? Rotation.FromYaw( _angles.yaw ).Forward : _angles.ToRotation().Forward;
		ahead -= normal * ahead.Dot( normal );
		if ( ahead.Length < 0.01f ) ahead = MathF.Abs( normal.z ) < 0.9f ? Vector3.Up - normal * normal.z : Vector3.Forward - normal * normal.x;
		_angles = Rotation.LookAt( ahead.Normal, normal ).Angles();
	}

	/// <summary>What a bounce does to how it turns over: near enough flat and it lands flat, and it spins back the other way.</summary>
	void Turn( Vector3 normal )
	{
		if ( normal.z <= 0.1f )
		{
			_pitchRate += Game.Random.Float( -63, 64 );
			return;
		}
		float lean = LeanOn( _angles.yaw, normal ), pitch = Turned( _angles.pitch );
		float flat = MathF.Abs( pitch ) > 90 ? lean + 180 : lean;
		float off = Turned( flat - pitch );
		float share = Game.Random.Float( 0.85f, 1.15f );
		_angles.pitch = MathF.Abs( off ) < 45 ? flat : MathF.Abs( off ) < 80 ? pitch + 0.25f * off : pitch;
		_pitchRate *= MathF.Abs( off ) >= 80 ? share : -share;
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void HearBounce( Vector3 position, Vector3 normal, int surface )
	{
		if ( Application.IsDedicatedServer || Thrown is not { } thrown || ContentMount is not { } mount ) return;
		if ( surface < 0 || surface >= thrown.BounceSounds.Length ) return;
		mount.PlaySound( thrown.BounceSounds[surface], position );
		IWFx.Play( Scene, ContentMount, mount.ImpactEffect( mount.BounceRow, surface ), new Transform( position, Rotation.LookAt( normal ) ) );
	}

	// ---- setting it off ----------------------------------------------------------------------

	/// <summary>Its thrower's signal, which reaches it a moment later.</summary>
	internal void Detonate()
	{
		if ( Armed ) BlowIn( 0.1f, Thrower );
	}

	void BlowIn( float time, GameObject by )
	{
		if ( _blow is { } blow && blow <= time ) return;
		_blow = time;
		_blownBy = by;
	}

	// when the last charge was set off by damage: others caught by the same blast follow it one after another
	static float _lastShot = -1;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || !IsCharge || _gone || _blow is not null || damage.Damage < 5 ) return;
		BlowIn( _lastShot == Time.Now ? Game.Random.Float( 0.1f, 0.5f ) : 0.05f, damage.Attacker.IsValid() ? damage.Attacker : Thrower );
		_lastShot = Time.Now;
	}

	/// <summary>The game's claymoreDetectRadius, claymoreDetectMinDist, claymoreDetectionDot (70 degrees) and claymoreDetectGracePeriod.</summary>
	const float TripRadius = 192, TripNearest = 20, TripAngle = 70, TripDelay = 0.75f;

	// where everyone about was when last looked at, to tell who is moving
	readonly Dictionary<GameObject, Vector3> _seen = [];
	TimeSince _looked = 1;

	/// <summary>A claymore goes off at whoever moves in front of it but the one who set it.</summary>
	void Watch()
	{
		const float often = 0.05f;
		if ( _looked < often ) return;
		float passed = _looked;
		_looked = 0;

		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) Look( player.GameObject );
		foreach ( var npc in Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() ) Look( npc.GameObject );

		void Look( GameObject who )
		{
			if ( who == Thrower || _blow is not null ) return;
			var feet = who.WorldPosition;
			var offset = feet - WorldPosition;
			if ( offset.WithZ( 0 ).Length > TripRadius || MathF.Abs( offset.z ) > TripRadius )
			{
				_seen.Remove( who );
				return;
			}
			bool known = _seen.TryGetValue( who, out var last );
			_seen[who] = feet;
			if ( !known || (feet - last).LengthSquared < 10 * passed * passed ) return;

			var middle = feet + Vector3.Up * 32;
			var to = middle - WorldPosition;
			var ahead = WorldRotation.Forward;
			if ( to.Dot( ahead ) < TripNearest || to.Normal.Dot( ahead ) < MathF.Cos( TripAngle.DegreeToRadian() ) ) return;
			if ( !Sees( WorldPosition + WorldRotation.Up * 4, middle, who ) ) return;
			HearTrip();
			BlowIn( TripDelay, Thrower );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void HearTrip() => ContentMount?.PlaySound( "claymore_activated", WorldPosition );

	/// <summary>It lies where it came to rest, gives off its smoke, and what was asked for comes to it.</summary>
	void Signal( StreakInfo streak, ThrowData thrown )
	{
		_gone = true;
		ShowSignal();
		StreakCalls.Call( Scene, streak.Kind, Thrower, WorldPosition, 0 );
		_ = BurnOut();

		async Task BurnOut()
		{
			const float smokes = 20;
			await Task.DelaySeconds( smokes );
			if ( IsValid ) GameObject.Destroy();
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowSignal()
	{
		if ( Thrown is not { } thrown || ContentMount is not { } mount ) return;
		IWFx.Play( Scene, mount, thrown.BlastEffect, new Transform( WorldPosition, Rotation.LookAt( Vector3.Up ) ) );
		mount.PlaySound( thrown.BlastSound, WorldPosition );
	}

	// ---- the blast ---------------------------------------------------------------------------

	void Explode( ThrowData thrown )
	{
		// what it goes off at is what it lies on, or what is close below it
		var normal = _still ? _normal : Vector3.Up;
		var at = Path( WorldPosition + normal, WorldPosition - normal * 16 ).Run();
		if ( at.Hit && !_still ) normal = at.Normal;
		Explode( thrown, normal, at.Hit ? IWSurface.Of( at ) : 0 );
	}

	void Explode( ThrowData thrown, Vector3 normal, int surface )
	{
		_gone = true;
		var origin = WorldPosition;
		// clear of the surface, so that it does not hide everything from the blast
		origin += normal;

		// under water it shows at the surface, or not at all from deep down
		if ( !IWWater.Covers( Scene, origin, out var over ) ) ShowBlast( origin, normal, WorldRotation.Forward, surface );
		else if ( over is { } top ) ShowBlast( top, Vector3.Up, WorldRotation.Forward, IWSurface.Index( "water" ) );
		FlashSoldiers( thrown, origin );
		Hurt( thrown, origin );
		ContentMount?.WentOff( Scene, _info.Data, Thrower, origin, _spared );
		Scene.GetSystem<IWBattle>()?.HearBlast( _blownBy.IsValid() ? _blownBy : Thrower, origin );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowBlast( Vector3 origin, Vector3 normal, Vector3 ahead, int surface )
	{
		if ( Application.IsDedicatedServer || Thrown is not { } thrown || ContentMount is not { } mount ) return;
		_light?.End();
		_light = null;
		var frame = new Transform( origin, Rotation.LookAt( normal ) );
		if ( thrown.ImpactRow >= 0 && surface >= 0 && surface < Contents.SurfaceTypes.Length )
		{
			IWFx.Play( Scene, ContentMount, mount.ImpactEffect( thrown.ImpactRow, surface ) ?? mount.ImpactEffect( thrown.ImpactRow, 0 ), frame );
			var sound = thrown.Blast == BlastKind.Rocket ? "rocket_explode_" : "grenade_explode_";
			if ( mount.PlaySound( sound + Contents.SurfaceTypes[surface], origin ) is null ) mount.PlaySound( sound + "default", origin );
		}
		IWFx.Play( Scene, ContentMount, thrown.BlastEffect, frame );
		mount.PlaySound( thrown.BlastSound, origin );

		// the quakes the games' scripts have: Call of Duty 4 for its grenades and its charges, and Modern Warfare 2 for its
		// grenades, thrown and launched, its rockets and its C4, with none for a claymore
		if ( mount.Engine < 4 )
		{
			if ( thrown.Blast == BlastKind.Grenade && thrown.Flight is null )
			{
				if ( IsCharge ) IWShake.Add( Scene, origin, 0.4f, 0.5f, 512 );
				else IWShake.Add( Scene, origin, 0.3f, 0.5f, 400 );
			}
		}
		else if ( thrown.Blast is BlastKind.Grenade or BlastKind.Rocket )
		{
			if ( thrown.HasDetonator ) IWShake.Add( Scene, origin, 0.4f, 0.75f, 512 );
			else if ( !IsCharge ) IWShake.Add( Scene, origin, 0.5f, 0.75f, 800 );
		}
		Daze( thrown, origin, ahead );
	}

	/// <summary>A flashbang blinds the game's soldiers as it does players: the nearer, and the more they face it, the longer.</summary>
	void FlashSoldiers( ThrowData thrown, Vector3 origin )
	{
		if ( thrown.Blast != BlastKind.Flashbang ) return;
		IW3.Cod4Course.Flashed( Scene, origin );
		foreach ( var soldier in Scene.GetSystem<IWBattle>()?.Soldiers.ToList() ?? [] )
		{
			if ( !soldier.IsValid() || soldier.GameObject == Thrower ) continue;
			var eye = soldier.Eye;
			float distance = eye.Distance( origin );
			if ( distance > thrown.Radius || !Sees( origin, eye, soldier.GameObject ) ) continue;
			float near = 1 - Math.Clamp( (distance - thrown.RadiusMin) / MathF.Max( thrown.Radius - thrown.RadiusMin, 1 ), 0, 1 );
			float facing = 0.5f * (1 + soldier.WorldRotation.Forward.Dot( (origin - eye).Normal ));
			soldier.Flash( 4.5f * near * MathX.Lerp( 0.5f, 1, facing ) );
		}
	}

	PlayerController LocalPlayer => Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );

	/// <summary>What the blast does to the senses of the player at this machine.</summary>
	void Daze( ThrowData thrown, Vector3 origin, Vector3 ahead )
	{
		// a blast of no kind stuns when it is a grenade's, and is a blast like any other when it is fired
		bool stuns = thrown.Blast == BlastKind.None && thrown.Flight is null;
		if ( thrown.Blast is not (BlastKind.Grenade or BlastKind.Rocket or BlastKind.Flashbang or BlastKind.None) || LocalPlayer is not { } player ) return;

		if ( thrown.Blast == BlastKind.Flashbang )
		{
			var eye = player.EyeTransform;
			float distance = eye.Position.Distance( origin );
			if ( distance > thrown.Radius || !Sees( origin, eye.Position, player.GameObject ) ) return;
			float near = 1 - Math.Clamp( (distance - thrown.RadiusMin) / MathF.Max( thrown.Radius - thrown.RadiusMin, 1 ), 0, 1 );
			float facing = 0.5f * (eye.Rotation.Forward.Dot( (origin - eye.Position).Normal ) + 1);
			facing = facing < 0.5f ? 0.5f : facing > 0.8f ? 1 : facing;
			float time = near * facing * 6;
			if ( time >= 0.25f ) IWShellShock.Begin( player, ContentMount, ShockKind.Flash, time );
			return;
		}

		var bounds = BoundsOf( player.GameObject );
		float off = bounds.ClosestPoint( origin ).Distance( origin );
		if ( off >= thrown.Radius ) return;
		float share = Reach( thrown, origin, ahead, player.GameObject, bounds, true );
		if ( share <= 0 ) return;
		if ( stuns )
			IWShellShock.Begin( player, ContentMount, ShockKind.Stun, 2 + 4 * (1 - MathF.Min( player.WorldPosition.Distance( origin ) / thrown.Radius, 1 )) );
		else if ( Damage( thrown, off ) * share > 10 ) IWShellShock.Begin( player, ContentMount, ShockKind.Blast, 0.5f );
	}

	static float Damage( ThrowData thrown, float distance ) =>
		thrown.OuterDamage + (1 - distance / thrown.Radius) * (thrown.InnerDamage - thrown.OuterDamage);

	/// <summary>Whether nothing but people is between two points, leaving out this and what is looked for.</summary>
	bool Sees( Vector3 a, Vector3 b, GameObject target = null )
	{
		var trace = Scene.Trace.Ray( a, b ).WithoutTags( "trigger", "playerclip", "bulletclip", "debris", "player", "playercontroller", "npc", ThrownTag ).IgnoreGameObjectHierarchy( GameObject );
		if ( target.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( target );
		return !trace.Run().Hit;
	}

	internal static BBox BoundsOf( GameObject go )
	{
		if ( go.GetComponent<PlayerController>() is { } player )
			return new BBox( go.WorldPosition + new Vector3( -15, -15, 0 ), go.WorldPosition + new Vector3( 15, 15, player.CurrentHeight ) );
		if ( go.GetComponent<Rigidbody>() is { } body && body.PhysicsBody.IsValid() ) return body.GetWorldBounds();
		BBox? all = null;
		foreach ( var collider in go.GetComponents<Collider>() )
			all = all is { } known ? known.AddBBox( collider.GetWorldBounds() ) : collider.GetWorldBounds();
		return all ?? go.GetBounds();
	}

	/// <summary>
	/// The game's CanDamage: how much of something the blast reaches, going by five points of it that nothing is in the way
	/// of and that are within the angle it goes off in. Three points of a person are as good as all; any one of anything else.
	/// </summary>
	float Reach( ThrowData thrown, Vector3 origin, Vector3 ahead, GameObject target, BBox bounds, bool person )
	{
		var middle = bounds.Center;
		var side = Vector3.Cross( (middle - origin).WithZ( 0 ).Normal, Vector3.Up );
		if ( side.IsNearZeroLength ) side = Vector3.Left;
		var half = bounds.Size / 2;
		float across = person ? 15 : MathF.Min( half.x, half.y ), up = half.z / 2;
		Vector3[] points =
		[
			middle, middle + side * across + Vector3.Up * up, middle - side * across + Vector3.Up * up,
			middle + side * across + Vector3.Down * up, middle - side * across + Vector3.Down * up,
		];

		float least = thrown.ConeAngle < 180 ? MathF.Cos( thrown.ConeAngle.DegreeToRadian() ) : -2;
		int reached = points.Count( p => (p - origin).Normal.Dot( ahead ) >= least && Sees( origin, p, target ) );
		return person ? MathF.Min( reached / 3f, 1 ) : reached > 0 ? 1 : 0;
	}

	/// <summary>How fast a blast throws a body that has gone limp.</summary>
	const float RagdollSpeed = 320;

	internal static bool Ragdolled( GameObject go ) => go.GetComponentInParent<ModelPhysics>() is { Enabled: true };

	/// <summary>
	/// A dead body is many light pieces: a blast throws it all together, and no faster than the game throws one. False for
	/// anything else, which is left as it was.
	/// </summary>
	internal static bool ThrowRagdoll( Rigidbody body, Vector3 push, float damage )
	{
		if ( !Ragdolled( body.GameObject ) ) return false;
		body.Velocity = (body.Velocity + push.Normal * RagdollSpeed * MathF.Min( damage / 100, 1 )).ClampLength( RagdollSpeed * 1.5f );
		return true;
	}

	/// <summary>The game's G_RadiusDamage, with the engine's own push for what is loose.</summary>
	void Hurt( ThrowData thrown, Vector3 origin )
	{
		if ( thrown.Radius <= 0 || thrown.InnerDamage <= 0 || thrown.Blast is BlastKind.Flashbang or BlastKind.Smoke ) return;
		var ahead = WorldRotation.Forward;
		var by = _blownBy.IsValid() ? _blownBy : Thrower;

		var victims = new HashSet<IDamageable>();
		var bodies = new HashSet<Rigidbody>();
		foreach ( var go in Scene.FindInPhysics( new Sphere( origin, thrown.Radius ) ).ToList() )
		{
			if ( go == GameObject ) continue;
			foreach ( var victim in go.Components.GetAll<IDamageable>( FindMode.InSelf | FindMode.InAncestors | FindMode.Enabled ) ) victims.Add( victim );
			if ( go.GetComponent<Rigidbody>() is { IsProxy: false, MotionEnabled: true } body ) bodies.Add( body );
		}
		victims.Remove( this );
		// the game leaves what it struck out of the blast
		if ( _spared.IsValid() )
			foreach ( var victim in _spared.Components.GetAll<IDamageable>( FindMode.InSelf | FindMode.InAncestors | FindMode.Enabled ) ) victims.Remove( victim );

		// each thing's share is found once, however many parts of it are to be told
		var shares = new Dictionary<GameObject, (float Damage, Vector3 At, Vector3 Push)>();
		(float Damage, Vector3 At, Vector3 Push) ShareOf( GameObject go )
		{
			if ( shares.TryGetValue( go, out var known ) ) return known;
			var bounds = BoundsOf( go );
			var at = bounds.ClosestPoint( origin );
			float off = at.Distance( origin );
			float reach = off >= thrown.Radius ? 0 : Reach( thrown, origin, ahead, go, bounds, Person( go ) is not null );
			float damage = reach > 0 ? Damage( thrown, off ) * reach : 0;
			var push = (bounds.Center - origin + Vector3.Up * 24).Normal * 75 * MathF.Min( damage * 4, 400 );
			return shares[go] = (damage, at, push);
		}

		foreach ( var body in bodies )
		{
			if ( Person( body.GameObject ) is not null ) continue;
			var (damage, at, push) = ShareOf( body.GameObject );
			if ( damage > 0 && !ThrowRagdoll( body, push, damage ) ) body.ApplyImpulseAt( at, push );
		}
		foreach ( var victim in victims )
		{
			if ( victim is not Component { IsValid: true } part || part is IWPlayerClip ) continue;
			var (damage, at, push) = ShareOf( part.GameObject );
			if ( damage <= 0 ) continue;
			var info = new DamageInfo { Damage = damage, Attacker = by, Weapon = GameObject, Origin = origin, Position = at, Impulse = Ragdolled( part.GameObject ) ? default : push };
			info.Tags.Add( "explosion" );
			victim.OnDamage( info );
		}
	}

	// ---- at each machine ---------------------------------------------------------------------

	IWFx.Instance _light;
	// what it leaves behind it as it flies: smoke, or the red streak of semtex
	IWFx.Instance _trail;
	GameObject _tag;
	// the two presses of use that set off charges with another weapon out
	TimeSince _usePressed = 10, _useTapped = 10;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Thrown is not { } thrown || ContentMount is not { } mount ) return;
		_trail ??= IWFx.Play( Scene, mount, thrown.Trail, WorldTransform, GameObject );
		if ( thrown.Flight is { } flight )
		{
			ShowFlight( flight, mount );
			return;
		}

		// the lights on C4 and semtex, and the claymore's beams
		bool lit = (Armed || thrown.SticksToPeople) && mount.HasChargeLights;
		if ( lit && _light is null )
		{
			if ( !_tag.IsValid() )
			{
				_tag = new GameObject( GameObject, true, "tag_fx" );
				_tag.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				if ( mount.GetShape( thrown.Model )?.Bones.TryGetValue( "tag_fx", out var pose ) == true ) _tag.LocalTransform = pose;
			}
			_light = IWFx.Play( Scene, ContentMount, thrown.HasDetonator ? "misc/light_c4_blink" : thrown.SticksToPeople ? "misc/light_semtex_blink" : "misc/claymore_laser", _tag.WorldTransform, _tag );
		}
		else if ( !lit && _light is not null )
		{
			_light.End();
			_light = null;
		}

		if ( thrown.HasDetonator && Thrower.IsValid() && Thrower.GetComponent<PlayerController>() is { IsProxy: false } ) ListenForTaps();
		// the smoke that marks where a delivery goes is nothing to run from
		if ( !IsCharge && Marks is null && thrown.Blast is BlastKind.Grenade or BlastKind.Flashbang ) DrawWarning( thrown, mount );
	}

	/// <summary>The game's other way to set off C4: use, tapped twice.</summary>
	void ListenForTaps()
	{
		const float quick = 0.5f;
		if ( Input.Pressed( "use" ) ) _usePressed = 0;
		if ( !Input.Released( "use" ) || _usePressed >= quick ) return;
		if ( _useTapped < quick * 2 )
		{
			_useTapped = 10;
			HostTapped();
		}
		else _useTapped = 0;
	}

	[Rpc.Host]
	void HostTapped()
	{
		if ( Thrower.IsValid() && Thrower.Network.Owner == Rpc.Caller ) Detonate();
	}

	/// <summary>How near a grenade and a flashbang are when the game points them out, and how far above or below.</summary>
	const float WarnGrenade = 250, WarnFlash = 500, WarnHeight = 104;

	/// <summary>The game's grenade indicator: its icon to the side of the middle of the view that the grenade is on, pointed at it.</summary>
	void DrawWarning( ThrowData thrown, IWGameMount mount )
	{
		if ( !Scene.Camera.IsValid() || LocalPlayer is not { } player ) return;
		bool flash = thrown.Blast == BlastKind.Flashbang;
		var to = WorldPosition - player.WorldPosition;
		if ( to.Length > (flash ? WarnFlash : WarnGrenade) || MathF.Abs( to.z ) > WarnHeight ) return;
		if ( mount.MaterialImage( flash ? "hud_flashbangicon" : "hud_grenadeicon" ) is not { } icon ) return;

		const float offset = 50, size = 25, pointerWidth = 25, pointerHeight = 12, pivotX = 12, pivotY = 27;
		var screen = Scene.Camera.ScreenRect.Size;
		float unit = screen.y / 480f;
		float yaw = Rotation.LookAt( to.WithZ( 0 ) ).Yaw() - player.EyeAngles.yaw, turn = yaw.DegreeToRadian();
		var at = screen / 2 - new Vector2( MathF.Sin( turn ), MathF.Cos( turn ) ) * offset * unit;
		var hud = Scene.Camera.Hud;
		hud.DrawTexture( icon, new Rect( at - size * unit / 2, size * unit ) );

		if ( mount.MaterialImage( "hud_grenadepointer" ) is not { } pointer ) return;
		float pulse = Math.Clamp( 0.3f + 0.775f * (1 + MathF.Sin( Time.Now * MathF.PI * 2 * 1.7f )), 0, 1 );
		hud.SetMatrix( Matrix.CreateRotationZ( -yaw ) * Matrix.CreateTranslation( new Vector3( at.x, at.y, 0 ) ) );
		hud.DrawTexture( pointer, new Rect( -pivotX * unit, -pivotY * unit, pointerWidth * unit, pointerHeight * unit ), Color.White.WithAlpha( pulse ) );
		hud.SetMatrix( Matrix.Identity );
	}
}
