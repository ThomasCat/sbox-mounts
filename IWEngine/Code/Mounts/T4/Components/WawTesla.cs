using IWEngine.Formats;

namespace IWEngine.T4;

/// <summary>
/// The lightning of the Wunderwaffe, by its script (_zombiemode_tesla): whoever the bolt strikes dies of it, and it goes on
/// from them to everyone near, and from each of those again, until it has gone far enough or killed enough. Run by the host.
/// </summary>
[Title( "World at War Chain Lightning" ), Category( "Call of Duty" ), Hide]
public sealed class WawTesla : Component
{
	const int MostArcs = 5, MostKilled = 20;
	const float Radius = 300, RadiusDecay = 20, TravelTime = 0.5f, NearestBolt = 128;
	const float Fatal = 100000;
	/// <summary>How many it takes for the gun to be pleased with itself.</summary>
	const int Pleased = 4;

	GameObject _shooter;
	readonly HashSet<GameObject> _hit = [];
	int _waiting;

	/// <summary>Begins at whoever was struck, or is nearest to where the bolt struck within its blast.</summary>
	internal static void Begin( Scene scene, GameObject shooter, Vector3 origin, GameObject struck, float blast )
	{
		var first = Victims( scene, shooter ).Where( v => v == struck || IWGrenade.BoundsOf( v ).ClosestPoint( origin ).Distance( origin ) < blast )
			.OrderBy( v => v == struck ? -1 : Middle( v ).Distance( origin ) ).FirstOrDefault();
		if ( !first.IsValid() ) return;
		var go = scene.CreateObject( true );
		go.Name = "chain lightning";
		go.NetworkMode = NetworkMode.Object;
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = origin;
		var chain = go.AddComponent<WawTesla>();
		chain._shooter = shooter;
		go.NetworkSpawn();
		chain._hit.Add( first );
		chain.Strike( first, null, 1 );
	}

	static IEnumerable<GameObject> Victims( Scene scene, GameObject shooter ) =>
		scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Where( n => n.IsValid() && n.GameObject != shooter && n.Active ).Select( n => n.GameObject );

	static Vector3 Middle( GameObject who ) => IWGrenade.BoundsOf( who ).Center + Vector3.Up * 12;

	bool Reaches( Vector3 from, GameObject who ) =>
		!Scene.Trace.Ray( from, Middle( who ) ).WithoutTags( "trigger", "playerclip", "bulletclip", "debris", "player", "playercontroller", "npc", IWGrenade.ThrownTag ).IgnoreGameObjectHierarchy( who ).Run().Hit;

	void Strike( GameObject who, GameObject from, int arc )
	{
		_ = Kill( who, from.IsValid() ? Middle( from ) : null, arc );
		if ( arc + 1 >= MostArcs ) return;
		var middle = Middle( who );
		float reach = Radius - RadiusDecay * arc;
		var near = Victims( Scene, _shooter ).Where( v => !_hit.Contains( v ) && Middle( v ).Distance( middle ) <= reach && Reaches( middle, v ) ).OrderBy( v => Middle( v ).Distance( middle ) ).ToList();
		// those near are all this one's, before any of them looks for more
		near = near.Take( Math.Max( MostKilled - _hit.Count, 0 ) ).ToList();
		foreach ( var next in near ) _hit.Add( next );
		foreach ( var next in near ) Strike( next, who, arc + 1 );
	}

	async Task Kill( GameObject who, Vector3? from, int arc )
	{
		_waiting++;
		try
		{
			if ( arc > 1 ) await Task.DelaySeconds( Game.Random.Float( 0.2f, 0.6f ) * arc );
			if ( !who.IsValid() ) return;
			if ( from is { } start && start.Distance( Middle( who ) ) >= NearestBolt )
			{
				ShowBolt( start, Middle( who ) );
				await Task.DelaySeconds( TravelTime );
				if ( !who.IsValid() ) return;
			}
			var at = Middle( who );
			ShowShock( at, arc > 1 );
			var origin = from ?? (_shooter.IsValid() ? _shooter.WorldPosition : at);
			var damage = new DamageInfo { Damage = Fatal, Attacker = _shooter, Weapon = GameObject, Origin = origin, Position = at };
			damage.Tags.Add( "shock" );
			foreach ( var victim in who.Components.GetAll<IDamageable>( FindMode.EnabledInSelf ).ToList() ) victim.OnDamage( damage );
		}
		finally
		{
			if ( --_waiting == 0 && IsValid )
			{
				if ( _hit.Count >= Pleased ) Please( _shooter );
				await Task.DelaySeconds( 1 );
				if ( IsValid ) GameObject.Destroy();
			}
		}
	}

	static IWGameMount Mount => IWGameMount.Of( WawMount.Name );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Please( GameObject shooter )
	{
		if ( !shooter.IsValid() || shooter.IsProxy ) return;
		foreach ( var view in Scene.GetAllComponents<WawTeslaView>() ) view.Please();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowBolt( Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		var go = Scene.CreateObject( true );
		go.Name = "lightning bolt";
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.WorldPosition = from;
		go.WorldRotation = Rotation.LookAt( to - from );
		var bolt = go.AddComponent<WawBolt>();
		(bolt.From, bolt.To, bolt.Over) = (from, to, TravelTime);
		IWFx.Play( Scene, mount, "maps/zombie/fx_zombie_tesla_bolt_secondary", go.WorldTransform, go );
		mount.PlaySound( "tesla_bounce", from );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowShock( Vector3 at, bool secondary )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		IWFx.Play( Scene, mount, secondary ? "maps/zombie/fx_zombie_tesla_shock_secondary" : "maps/zombie/fx_zombie_tesla_shock", new Transform( at ) );
		mount.PlaySound( "imp_tesla", at );
	}
}

/// <summary>Carries a bolt's effect from one to the next.</summary>
[Hide]
public sealed class WawBolt : Component
{
	internal Vector3 From, To;
	internal float Over = 0.5f;
	readonly TimeSince _began = 0;

	protected override void OnUpdate()
	{
		WorldPosition = Vector3.Lerp( From, To, Math.Clamp( _began / Over, 0, 1 ) );
		if ( _began > Over ) GameObject.Destroy();
	}
}

/// <summary>
/// The lightning about the Wunderwaffe in the hands (clientscripts/_zombiemode_tesla): its tubes glow for the rounds left in
/// it, and now and then it arcs along its rail. Events of its animations, as its switch is thrown, turn it off and on.
/// </summary>
[Hide]
public sealed class WawTeslaView : Component
{
	const float TubeEvery = 0.1f, HappyAfter = 3.5f, HappyFor = 2;

	bool _on;
	TimeUntil _tube = 0, _rail = Game.Random.Float( 8, 12 );
	RealTimeUntil? _happy;
	TimeUntil _quiet = 0;

	IWWeaponView View => GetComponent<IWWeaponView>();

	internal void Noted( string note )
	{
		switch ( note )
		{
			case "tesla_switch_flip_off" or "tesla_first_raise_start": _on = false; break;
			case "tesla_switch_flip_on" or "tesla_pullout_start" or "tesla_idle_start": _on = true; break;
		}
	}

	internal void Please() => _happy = HappyAfter;

	protected override void OnUpdate()
	{
		if ( View is not { } view || view.Weapon is not { } weapon || !weapon.IsValid() || weapon.ContentMount is not { } mount || !view.Renderer.IsValid() ) return;
		bool upgraded = weapon.WeaponName == "tesla_gun_upgraded";
		if ( _happy is { } happy && happy )
		{
			_happy = null;
			if ( !upgraded )
			{
				weapon.PlayAlias( "tesla_happy" );
				_quiet = HappyFor;
			}
		}

		int rounds = weapon.Clip1;
		if ( _tube )
		{
			_tube = TubeEvery;
			// the upgraded gun has twice the rounds to its three tubes
			int tubes = upgraded ? (rounds + 1) / 2 : rounds;
			if ( _on && rounds > 0 ) Show( "tube_view" + tubes switch { 1 => "3", 2 => "2", _ => "" }, "tag_brass" );
		}
		if ( !_rail ) return;
		_rail = Game.Random.Float( 8, 12 );
		if ( !_on || !_quiet || rounds <= 0 || weapon.Aim > 0.5f ) return;
		Show( "rail_view", "tag_flash" );
		weapon.PlayAlias( "tesla_effects" );

		void Show( string which, string tag )
		{
			if ( view.Renderer.GetBoneObject( tag ) is not { } bone || !bone.IsValid() ) return;
			IWFx.Play( Scene, mount, $"maps/zombie/fx_zombie_tesla_{which}{(upgraded ? "_ug" : "")}", bone.WorldTransform, bone );
		}
	}
}
