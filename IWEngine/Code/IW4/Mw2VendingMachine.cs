using IWEngine.Formats;

namespace IWEngine.IW4;

/// <summary>
/// A drinks machine, worked as the game's script works it (vending_machine in common_scripts/_dynamic_world.gsc): it hums,
/// using it drops a can into the slot and knocks out the one that was there, and shot enough it sparks, goes dark and
/// throws out all it has left. The host works it; everyone hears and sees it.
/// </summary>
[Title( "Modern Warfare 2 Vending Machine" ), Category( "Modern Warfare 2" ), Icon( "local_drink" )]
public sealed class Mw2VendingMachine : Component, Component.IDamageable, Component.IPressable
{
	/// <summary>The level's zone.</summary>
	[Property] public string Map { get; set; }
	[Property] public string ModelName { get; set; }
	[Property] public string BrokenModel { get; set; }
	[Property] public string CanModel { get; set; }
	/// <summary>Where a can drops from, where it comes to lie in the slot, and how it is turned there.</summary>
	[Property] public Vector3 CanStart { get; set; }
	[Property] public Vector3 CanStop { get; set; }
	[Property] public Rotation CanTurn { get; set; }
	/// <summary>Where a can is thrown out from, and towards.</summary>
	[Property] public Vector3 LaunchFrom { get; set; }
	[Property] public Vector3 LaunchTo { get; set; }
	[Property] public Vector3 SparkAt { get; set; }

	/// <summary>The script's numbers: its health, the cans it holds, how much more a blast does it, and the seconds a can takes to drop.</summary>
	const float FullHealth = 400, BlastScale = 3, DropTime = 0.1f, EmptyInterval = 0.15f;
	const int Cans = 12;
	/// <summary>
	/// The push the script gives a can, and the fastest one leaves here. How the game turns the push into speed isn't
	/// known, so the limit is a guess at what looks right.
	/// </summary>
	const float LaunchForce = 1000, LaunchLimit = 220;

	[Sync( SyncFlags.FromHost )] float Taken { get; set; }
	[Sync( SyncFlags.FromHost )] bool Broken { get; set; }
	[Sync( SyncFlags.FromHost )] int Left { get; set; } = Cans;
	[Sync( SyncFlags.FromHost )] bool InSlot { get; set; }

	Mw2Mount _mount;
	ModelRenderer _renderer;
	GameObject _can;
	bool _shownBroken;
	TimeSince _dropped;
	TimeUntil _nextCan, _nextCheck;
	SoundAliasData _humSound;
	SoundHandle _hum;

	public float Health => MathF.Max( FullHealth - Taken, 0 );
	public float MaxHealth => FullHealth;

	protected override void OnStart()
	{
		_mount = Mw2Mount.Current;
		if ( _mount?.LoadModel( ModelName ) is not { } model ) { _mount = null; return; }
		_renderer = GetOrAddComponent<ModelRenderer>();
		_renderer.Model = model;
		Collider collider;
		if ( model.Physics is { Parts.Count: > 0 } )
		{
			var solid = AddComponent<ModelCollider>();
			solid.Model = model;
			collider = solid;
		}
		else
		{
			var box = AddComponent<BoxCollider>();
			box.Scale = model.Bounds.Size;
			box.Center = model.Bounds.Center;
			collider = box;
		}
		collider.Static = true;
		collider.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		_humSound = _mount.PickAlias( "vending_machine_hum", Map );
	}

	protected override void OnDisabled()
	{
		_hum?.Stop( 0.1f );
		_hum = null;
		_can?.Destroy();
		_can = null;
	}

	public bool CanPress( Component.IPressable.Event e ) => !Broken && _mount is not null;

	public bool Press( Component.IPressable.Event e )
	{
		if ( !CanPress( e ) ) return false;
		Use();
		return true;
	}

	[Rpc.Host]
	void Use()
	{
		// the script is ready for the next press once the can has dropped
		if ( Broken || _mount is null || !_nextCan ) return;
		_nextCan = EmptyInterval;
		Play( "vending_machine_button_press" );
		if ( Left > 0 ) Drop();
	}

	/// <summary>On the host: knocks out the can in the slot, if one is there, and drops another into it.</summary>
	void Drop()
	{
		if ( InSlot ) Eject();
		Left--;
		InSlot = true;
		Dropped();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Dropped()
	{
		_dropped = 0;
		_mount?.PlayAt( "vending_machine_soda_drop", Map, SoundAt );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Play( string alias ) => _mount?.PlayAt( alias, Map, SoundAt );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Spark() => IWFx.Play( Scene, Mw2Mount.Current, "explosions/tv_explosion", new Transform( SparkAt ) );

	Vector3 SoundAt => LaunchFrom;

	void Eject()
	{
		if ( _mount.LoadModel( CanModel ) is not { } model ) return;
		var go = new GameObject( true, CanModel );
		go.WorldPosition = LaunchFrom;
		go.WorldRotation = CanTurn;
		go.Tags.Add( "debris", IWMapCollision.ModelTag );
		go.AddComponent<ModelRenderer>().Model = model;
		var box = go.AddComponent<BoxCollider>();
		box.Scale = model.Bounds.Size.ComponentMax( new Vector3( 1 ) );
		box.Center = model.Bounds.Center;
		var body = go.AddComponent<Rigidbody>();
		float mass = MathF.Max( _mount.GetPreset( _mount.GetShape( CanModel )?.Preset )?.Mass ?? 0, 0.5f );
		body.MassOverride = mass;
		go.NetworkSpawn();
		body.Velocity = ((LaunchTo - LaunchFrom).Normal * LaunchForce * Game.Random.Float( 0.85f, 1.3f ) / mass).ClampLength( LaunchLimit * Game.Random.Float( 0.8f, 1 ) );
		body.AngularVelocity = Vector3.Random * 6;
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _mount is null || Broken || damage.Damage <= 0 ) return;
		if ( damage.Tags.Has( "impact" ) || damage.Tags.Has( "physics" ) ) return;
		Taken += damage.Damage * (damage.Tags.Has( "explosion" ) || damage.Tags.Has( "blast" ) ? BlastScale : 1);
		if ( Taken < FullHealth ) return;
		Broken = true;
		Spark();
	}

	protected override void OnUpdate()
	{
		if ( _mount is null ) return;
		if ( Broken && !_shownBroken )
		{
			_shownBroken = true;
			if ( _mount.LoadModel( BrokenModel ) is { } broken ) _renderer.Model = broken;
		}
		// broken, it throws out what it has left, one after another
		if ( Networking.IsHost && Broken && Left > 0 && _nextCan )
		{
			_nextCan = EmptyInterval;
			Drop();
		}
		ShowCan();
		Hum();
	}

	/// <summary>The can in the slot, which each has for themselves: only those thrown out are physics' to move.</summary>
	void ShowCan()
	{
		if ( InSlot && !_can.IsValid() && _mount.LoadModel( CanModel ) is { } model )
		{
			_can = new GameObject( true, "can" );
			_can.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_can.AddComponent<ModelRenderer>().Model = model;
			_can.WorldRotation = CanTurn;
		}
		if ( _can.IsValid() ) _can.WorldPosition = Vector3.Lerp( CanStart, CanStop, _dropped / DropTime );
	}

	void Hum()
	{
		if ( Application.IsDedicatedServer || _humSound is null || !_nextCheck ) return;
		_nextCheck = 0.2f;
		float away = SoundAt.Distance( Sound.Listener.Position );
		if ( Broken || away > _humSound.MaxDistance * 1.1f + 50 )
		{
			_hum?.Stop( 0.1f );
			_hum = null;
		}
		else if ( _hum is not { IsPlaying: true } && away < _humSound.MaxDistance )
			_hum = IWAmbience.Place( _mount.PlayAlias( _humSound, 1, 0.2f ), _humSound, SoundAt );
	}
}
