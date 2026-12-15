using IW3.Formats;

namespace IW3;

/// <summary>
/// The smaller things of the game that break: the fuel barrels that burn and then blow up, the televisions that can be
/// shot out or switched on and off, and the things levels leave about that shatter when hit (plates, melons, a
/// television's screen). Each does what the game's script or its level data says. The host decides what happens to them;
/// everyone else is told how each looks now, and plays the effects of a change as it happens.
/// </summary>
[Title( "Call of Duty 4 Breakable" ), Category( "Call of Duty 4" ), Icon( "broken_image" )]
public sealed class Cod4Breakable : Component, Component.IDamageable, Component.IPressable
{
	[Property] public PropKind Kind { get; set; }
	[Property] public string ModelName { get; set; }
	/// <summary>Collides as a solid shape that physics can move, rather than staying where the level put it.</summary>
	[Property] public bool Movable { get; set; }
	/// <summary>For a thing a level leaves about: the health it has and the effect it breaks with, where the level says.</summary>
	[Property] public float BreakHealth { get; set; }
	[Property] public string BreakFx { get; set; }

	/// <summary>The damage a barrel takes before it blows up, and how far its blast reaches and how hard it hits.</summary>
	const float BarrelHealth = 150, BarrelRadius = 250, BarrelDamage = 250;

	Cod4Mount _mount;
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
		_mount = Cod4Weapon.ContentMount;
		if ( _mount is null ) return;
		_renderer = GetOrAddComponent<ModelRenderer>();
		if ( Kind == PropKind.Breakable && BreakHealth <= 0 && _mount.GetBreakable( ModelName ) is { } data )
			(BreakHealth, BreakFx) = (data.Health, data.DestroyFx);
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
		if ( Kind == PropKind.Barrel && name.StartsWith( "com_barrel_piece", StringComparison.OrdinalIgnoreCase ) ) Tags.Add( Cod4MapCollision.ModelTag );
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
		Cod4Fx.Play( Scene, name, at );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayAlias( string alias )
	{
		Cod4Weapon.ContentMount?.PlaySound( alias, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Shatter( Transform at )
	{
		// a plate has no effect of its own to break with, so it takes the one the game has for stacks of them
		if ( !string.IsNullOrEmpty( BreakFx ) ) Cod4Fx.Play( Scene, BreakFx, at );
		else if ( IsPlate ) Cod4Fx.Play( Scene, Cod4Weapon.ContentMount?.PlateShatter, new Transform( at.Position, Rotation.LookAt( Vector3.Up ) ) );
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
				// the game gives a plate health for two or three shots, the first of which throws it out of sight; here any
				// shot, blow or blast shatters it, and only knocks wear it down
				bool knock = damage.Tags.Has( "impact" ) || damage.Tags.Has( "physics" );
				if ( Taken < BreakHealth && (!IsPlate || knock) ) return;
				Broken = true;
				Shatter( WorldTransform.WithScale( 1 ) );
				GameObject.Destroy();
				break;
		}
	}

	bool IsPlate => BreakHealth < float.MaxValue && ModelName?.StartsWith( "com_plate_round", StringComparison.OrdinalIgnoreCase ) == true;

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
		Cod4Fx.Play( Scene, "props/barrel_fire_top", new Transform( WorldPosition + BarrelOffsets().Top ) );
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
