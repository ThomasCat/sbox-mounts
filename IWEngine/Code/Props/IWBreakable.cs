using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// The smaller things of the game that break: the fuel barrels that burn and then blow up, the televisions that can be
/// shot out or switched on and off, and the things levels leave about that shatter when hit (plates, melons, a
/// television's screen). Each does what the game's script or its level data says. The host decides what happens to them;
/// everyone else is told how each looks now, and plays the effects of a change as it happens.
/// </summary>
[Title( "Call of Duty Breakable" ), Category( "Call of Duty" ), Icon( "broken_image" )]
[Alias( "IW3.Cod4Breakable", "Cod4Breakable" )]
public sealed class IWBreakable : Component, Component.IDamageable, Component.IPressable
{
	/// <summary>The game it is from, by the ident of its mount.</summary>
	[Property, Hide] public string GameIdent { get; set; } = IWGameMount.FirstIdent;
	IWGameMount ContentMount => IWGameMount.Of( GameIdent );

	[Property] public PropKind Kind { get; set; }
	[Property] public string ModelName { get; set; }
	/// <summary>Collides as a solid shape that physics can move, rather than staying where the level put it.</summary>
	[Property] public bool Movable { get; set; }
	/// <summary>For a thing a level leaves about: the health it has and the effect it breaks with, where the level says.</summary>
	[Property] public float BreakHealth { get; set; }
	[Property] public string BreakFx { get; set; }

	/// <summary>The damage a barrel takes before it blows up, and how far its blast reaches and how hard it hits.</summary>
	const float BarrelHealth = 150, BarrelRadius = 250, BarrelDamage = 250;

	/// <summary>
	/// How fast a loose thing leaves a player who is all the way into it, past the speed they walk into it at, and how
	/// quickly it gets up to that speed.
	/// </summary>
	const float ShoveSpeed = 200, ShoveAcceleration = 6000;

	IWGameMount _mount;
	ModelRenderer _renderer;
	Collider _collider;
	string _model;
	/// <summary>The model it shows now, where that is no longer the one it began with.</summary>
	[Sync( SyncFlags.FromHost )] string Shown { get; set; }
	[Sync( SyncFlags.FromHost )] float Taken { get; set; }
	[Sync( SyncFlags.FromHost )] bool Burning { get; set; }
	[Sync( SyncFlags.FromHost )] bool Broken { get; set; }
	int _burnCount;
	TimeUntil _burnNext;
	GameObject _attacker;

	public float Health => Kind == PropKind.Barrel ? MathF.Max( BarrelHealth - Taken, 0 ) : Broken ? 0 : MathF.Max( BreakHealth - Taken, 1 );
	public float MaxHealth => Kind == PropKind.Barrel ? BarrelHealth : MathF.Max( BreakHealth, 1 );

	protected override void OnStart()
	{
		_mount = ContentMount;
		if ( _mount is null ) return;
		_renderer = GetOrAddComponent<ModelRenderer>();
		if ( Kind == PropKind.Breakable && BreakHealth <= 0 && _mount.GetBreakable( ModelName ) is { } data )
			(BreakHealth, BreakFx) = (data.Health, data.DestroyFx);
		// players walk through what is loose, and through a burst barrel, wherever it has been spawned
		IWMapCollision.Ensure( Scene );
		if ( Kind == PropKind.Breakable ) Tags.Add( IWMapCollision.ModelTag );
		SetModel( Shown ?? ModelName );

		if ( GetComponent<Rigidbody>() is { } body )
		{
			var preset = _mount.GetPreset( _mount.GetShape( ModelName )?.Preset );
			if ( preset is { Mass: > 0 } ) body.MassOverride = MathF.Max( preset.Mass, 0.5f );
		}
	}

	/// <summary>Shows a model and collides as it: by its own solid shape where it has one, or else a box of its size.</summary>
	void SetModel( string name )
	{
		if ( _mount.LoadModel( name ) is not { } model ) return;
		_model = name;
		// the brush that keeps players out of a barrel goes when it blows up
		if ( Kind == PropKind.Barrel && name.StartsWith( "com_barrel_piece", StringComparison.OrdinalIgnoreCase ) ) Tags.Add( IWMapCollision.ModelTag );
		_renderer.Model = model;
		_collider?.Destroy();

		bool dynamic = GetComponent<Rigidbody>().IsValid();
		bool solid = model.Physics is { Parts.Count: > 0 } physics && (!dynamic || physics.Parts.All( p => p.Meshes.Count == 0 ) && physics.Parts.Any( p => p.Hulls.Count > 0 ));
		if ( solid )
		{
			var collider = AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = !dynamic;
			_collider = collider;
		}
		else
		{
			var box = AddComponent<BoxCollider>();
			box.Scale = model.Bounds.Size.ComponentMax( new Vector3( 1 ) );
			box.Center = model.Bounds.Center;
			box.Static = !dynamic;
			_collider = box;
		}
		_collider.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
	}

	/// <summary>On the host: changes the model for everyone.</summary>
	void Show( string name )
	{
		Shown = name;
		SetModel( name );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayEffect( string name, Transform at )
	{
		IWFx.Play( Scene, ContentMount, name, at );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayAlias( string alias )
	{
		ContentMount?.PlaySound( alias, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Shatter( Transform at )
	{
		// a plate has no effect of its own to break with, so it takes the one the game has for stacks of them
		if ( !string.IsNullOrEmpty( BreakFx ) ) IWFx.Play( Scene, ContentMount, BreakFx, at );
		else if ( IsPlate ) IWFx.Play( Scene, ContentMount, ContentMount?.PlateShatter, new Transform( at.Position, Rotation.LookAt( Vector3.Up ) ) );
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _mount is null || Broken || damage.Damage <= 0 ) return;
		if ( damage.Attacker.IsValid() ) _attacker = damage.Attacker;

		switch ( Kind )
		{
			case PropKind.Barrel:
				// blows and knocks do a barrel no harm; anything else sets it alight
				if ( damage.Tags.Has( "melee" ) || damage.Tags.Has( "impact" ) || damage.Tags.Has( "physics" ) ) return;
				Taken += damage.Damage;
				if ( !Burning )
				{
					Burning = true;
					_burnCount = 0;
					_burnNext = 0;
					PlayEffect( "props/barrel_ignite", new Transform( WorldPosition + BarrelOffsets().Base ) );
				}
				break;

			case PropKind.Television:
				Broken = true;
				// the game shows the one broken set for either television
				Show( _mount.Has( XAssetType.XModel, "com_tv2_d" ) ? "com_tv2_d" : _model.Replace( "_testpattern", "" ) + "_d" );
				PlayEffect( "explosions/tv_explosion", WorldTransform.ToWorld( _mount.GetShape( _model )?.Bones.GetValueOrDefault( "tag_fx", global::Transform.Zero ) ?? global::Transform.Zero ) );
				PlayAlias( "tv_shot_burst" );
				break;

			case PropKind.Breakable:
				Taken += damage.Damage;
				// the game gives a plate health for two or three shots, the first of which throws it out of sight, a suitcase
				// health for three to nine, and a cardboard box or a potted plant for two or three; here any shot, blow or
				// blast is enough, and only knocks wear them down
				bool knock = damage.Tags.Has( "impact" ) || damage.Tags.Has( "physics" );
				if ( Taken < BreakHealth && (!IsFlimsy || knock) ) return;
				Broken = true;
				Shatter( WorldTransform.WithScale( 1 ) );
				GameObject.Destroy();
				break;
		}
	}

	/// <summary>A plate, a suitcase, a box of cardboard or paper, or a plant in its pot.</summary>
	bool IsFlimsy => BreakHealth < float.MaxValue
		&& ((string[])["com_plate_round", "ap_luggage", "com_cardboardbox", "com_copypaper", "com_potted_"]).Any( p => ModelName?.StartsWith( p, StringComparison.OrdinalIgnoreCase ) == true );

	bool IsPlate => BreakHealth < float.MaxValue && ModelName?.StartsWith( "com_plate_round", StringComparison.OrdinalIgnoreCase ) == true;

	protected override void OnFixedUpdate()
	{
		if ( Kind == PropKind.Breakable && !IsProxy && !Broken ) MakeWay();
	}

	// the players there are, looked up once a step for all the hundreds of things a level leaves about
	static readonly List<PlayerController> _players = [];
	static Scene _playersIn;
	static float _playersAt;

	/// <summary>
	/// Shoves a loose thing out of the way of the players in it, the harder the further in they are. Physics does not do
	/// it: a thing that stopped a player could be stood on, and one that slides or tips underfoot carries the player off and
	/// turns the view with it. The game leaves its clutter where it lies, and players walk through it.
	/// </summary>
	void MakeWay()
	{
		if ( _playersIn != Scene || _playersAt != Time.Now )
		{
			(_playersIn, _playersAt) = (Scene, Time.Now);
			_players.Clear();
			_players.AddRange( Scene.GetAll<PlayerController>() );
		}

		foreach ( var player in _players )
		{
			if ( !player.IsValid() ) continue;
			var feet = player.WorldPosition;
			if ( feet.DistanceSquared( WorldPosition ) > 200 * 200 || player.Tags.Has( "noclip" ) ) continue;
			if ( !_collider.IsValid() || GetComponent<Rigidbody>() is not { MotionEnabled: true } body ) return;
			var bounds = _collider.GetWorldBounds();
			if ( bounds.Maxs.z < feet.z || bounds.Mins.z > feet.z + player.CurrentHeight ) continue;

			// how far into the player's reach the nearest of it is: a little wider than the player, whose box is as wide as
			// this is far, so that it is on its way before it is walked into
			float radius = MathF.Max( player.BodyRadius, 1 );
			var middle = feet.WithZ( Math.Clamp( bounds.Center.z, feet.z, feet.z + player.CurrentHeight ) );
			float depth = radius - (_collider.FindClosestPoint( middle ) - middle).WithZ( 0 ).Length;
			if ( depth <= 0 ) continue;

			var away = (bounds.Center - middle).WithZ( 0 );
			away = away.Length > 1 ? away.Normal : player.EyeAngles.WithPitch( 0 ).Forward;
			// the speed they mean to go at is known of everyone's player, where the speed they do go at is not
			float share = MathF.Min( depth / radius, 1 );
			float walked = MathF.Max( player.WishVelocity.Dot( away ), 0 ) * MathF.Min( share * 2, 1 );
			float lacking = ShoveSpeed * share + walked - body.Velocity.Dot( away );
			if ( lacking > 0 ) body.Velocity += away * MathF.Min( lacking, ShoveAcceleration * Time.Delta );
		}
	}

	/// <summary>Where a barrel's fire starts and where it burns: at its foot and top, or along its side when it lies tipped over.</summary>
	(Vector3 Base, Vector3 Top, bool Tipped) BarrelOffsets()
	{
		var up = WorldRotation.Up;
		if ( up.z >= 0.5f ) return (Vector3.Zero, up * 44, false);
		return (up * 22 - Vector3.Up * 30, up * 22 + Vector3.Up * 14, true);
	}

	protected override void OnUpdate()
	{
		if ( _mount is null ) return;
		if ( !Networking.IsHost && Shown is not null && Shown != _model ) SetModel( Shown );
		if ( Kind != PropKind.Barrel || !Burning || Broken || !_burnNext ) return;
		_burnNext = 0.05f;

		if ( Networking.IsHost && Taken >= BarrelHealth ) { Explode(); return; }
		IWFx.Play( Scene, ContentMount, "props/barrel_fire_top", new Transform( WorldPosition + BarrelOffsets().Top ) );
		if ( !Networking.IsHost ) return;
		// the fire eats at the barrel once a second
		if ( _burnCount == 0 ) Taken += 10 + Game.Random.Float( 0, 10 );
		_burnCount = _burnCount >= 20 ? 0 : _burnCount + 1;
	}

	void Explode()
	{
		Broken = true;
		var (_, _, tipped) = BarrelOffsets();
		var up = WorldRotation.Up;
		var offset = Vector3.Up * 4;
		Vector3? ground = null;
		if ( tipped )
		{
			// a barrel on its side blows up from where it rests on the ground
			var start = WorldPosition + up * 22;
			var trace = Scene.Trace.Ray( start, start + Vector3.Down * 64 ).IgnoreGameObjectHierarchy( GameObject ).Run();
			ground = trace.Hit ? trace.HitPosition : start + Vector3.Down * 64;
			offset += ground.Value - WorldPosition;
		}

		PlayAlias( "explo_metal_rand" );
		PlayEffect( "props/barrelExp", new Transform( WorldPosition + offset ) );

		var damage = new DamageInfo { Damage = BarrelDamage, Attacker = _attacker, Weapon = GameObject, Origin = WorldPosition + Vector3.Up * 30 };
		damage.Tags.Add( "explosion" );
		RadiusDamage.ApplyDamage( new Sphere( damage.Origin, BarrelRadius ), damage, 1, GameObject );

		// what is left is one of two burst barrels
		var rotation = WorldRotation;
		Show( Game.Random.Int( 0, 1 ) == 0 ? "com_barrel_piece" : "com_barrel_piece2" );
		if ( ground is { } rest )
		{
			Rest( new Transform( rest, rotation * Rotation.From( 0, 0, 90 ) ) );
		}
	}

	// whoever is moving the barrel is the one to put it down
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Rest( Transform at )
	{
		if ( IsProxy ) return;
		WorldPosition = at.Position;
		WorldRotation = at.Rotation;
	}

	// a television that is not broken is switched on and off by using it
	public bool CanPress( Component.IPressable.Event e ) => Kind == PropKind.Television && !Broken && _mount is not null;

	public bool Press( Component.IPressable.Event e )
	{
		if ( !CanPress( e ) ) return false;
		Switch();
		return true;
	}

	[Rpc.Host]
	void Switch()
	{
		if ( Kind != PropKind.Television || Broken || _mount is null ) return;
		bool one = _model.Contains( '1' );
		string off = one ? "com_tv1" : "com_tv2", on = off + "_testpattern";
		Show( _model == off && _mount.Has( XAssetType.XModel, on ) ? on : off );
	}
}
