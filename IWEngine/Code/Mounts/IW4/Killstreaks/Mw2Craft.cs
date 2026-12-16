using IWEngine.Formats;

namespace IWEngine.IW4;

/// <summary>
/// A machine a killstreak sends, in the air or on the ground: its model with its blades turning, its engine, and how much
/// it can take. The host flies it and everyone sees it where the host has it.
/// </summary>
[Hide]
public abstract class Mw2Craft : Mw2Streak, Component.IDamageable
{
	[Property, Sync( SyncFlags.FromHost )] public string ModelName { get; set; }
	/// <summary>Which of the game's vehicles it is, which has its engine's sounds.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string Vehicle { get; set; }
	/// <summary>The sound it makes for as long as it is there, in place of a vehicle's.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string EngineSound { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public float MaxHealth { get; set; } = 1000;
	[Sync( SyncFlags.FromHost )] public float Taken { get; set; }
	/// <summary>Whether whoever called it in looks out from inside it, and so does not see it.</summary>
	internal virtual bool HiddenFromCaller => false;

	public float Health => MathF.Max( MaxHealth - Taken, 0 );

	/// <summary>The share of a bullet's damage it feels.</summary>
	protected virtual float BulletShare => 0.3f;
	/// <summary>Effects that stay on it, with the bone each is at.</summary>
	protected virtual IEnumerable<(string Effect, string Bone)> Trails => [];

	internal ModelShape Shape { get; private set; }
	protected SkinnedModelRenderer Renderer { get; private set; }
	string _shownModel;
	readonly List<IWFx.Instance> _trails = [];
	readonly Dictionary<string, GameObject> _points = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Whether it is finished with, and only its end is still to be seen.</summary>
	protected bool Gone;

	protected override void OnStart()
	{
		ShowModel();
		foreach ( var (effect, bone) in Trails )
			if ( IWFx.Play( Scene, Content, effect, PointOn( bone ).WorldTransform, PointOn( bone ) ) is { } trail ) _trails.Add( trail );
	}

	void ShowModel()
	{
		if ( _shownModel == ModelName || Content?.LoadModel( ModelName ) is not { } model ) return;
		_shownModel = ModelName;
		Shape = Content.GetShape( ModelName );
		if ( !Renderer.IsValid() )
		{
			var body = new GameObject( GameObject, true, "body" );
			body.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			Renderer = body.AddComponent<SkinnedModelRenderer>();
			Renderer.UseAnimGraph = false;
			Renderer.CreateBoneObjects = true;
			// always at its best: the game's own switch to plainer models is made for screens of its day
			Renderer.LodOverride = 0;
		}
		Renderer.Model = model;
		_turned.Clear();
		foreach ( var old in Renderer.GetComponents<Collider>().ToList() ) old.Destroy();
		Collider collider;
		if ( model.Physics is { Parts.Count: > 0 } )
		{
			var solid = Renderer.AddComponent<ModelCollider>();
			solid.Model = model;
			collider = solid;
		}
		else
		{
			var box = Renderer.AddComponent<BoxCollider>();
			box.Center = model.Bounds.Center;
			box.Scale = model.Bounds.Size.ComponentMax( new Vector3( 8 ) ) * new Vector3( 0.6f, 0.4f, 0.8f );
			collider = box;
		}
		collider.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		// there to be shot at, and nothing to walk into or be pushed by
		Renderer.GameObject.Tags.Add( StreakWorld.Tag, IWMapCollision.ModelTag );
		IWMapCollision.Ensure( Scene );
	}

	/// <summary>Where one of its model's bones is, as the model stands.</summary>
	internal Transform BoneAt( string bone )
	{
		var here = WorldTransform.WithScale( 1 );
		return bone is not null && Shape?.Bones.TryGetValue( bone, out var at ) == true ? here.ToWorld( at ) : here;
	}

	/// <summary>Something for effects to follow, at one of its bones.</summary>
	protected GameObject PointOn( string bone )
	{
		if ( _points.TryGetValue( bone ?? "", out var point ) && point.IsValid() ) return point;
		point = new GameObject( GameObject, true, bone ?? "middle" );
		point.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		if ( bone is not null && Shape?.Bones.TryGetValue( bone, out var at ) == true ) point.LocalTransform = at;
		return _points[bone ?? ""] = point;
	}

	/// <summary>Plays an effect that stays on it until it is gone, for everyone.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void Trail( string effect, string bone )
	{
		var point = PointOn( bone );
		if ( IWFx.Play( Scene, Content, effect, point.WorldTransform, point, 0, 0.2f ) is { } trail ) _trails.Add( trail );
	}

	// ---- moving parts ------------------------------------------------------------------------

	readonly Dictionary<string, GameObject> _turned = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Turns a bone from how it stands in the model, by a turn of the model's own.</summary>
	protected void TurnBone( string bone, Rotation turn )
	{
		if ( !Renderer.IsValid() || Shape is null || !Shape.Bones.TryGetValue( bone, out var rest ) ) return;
		if ( !_turned.TryGetValue( bone, out var part ) || !part.IsValid() )
		{
			part = Renderer.GetBoneObject( bone );
			if ( !part.IsValid() ) return;
			part.Flags |= GameObjectFlags.ProceduralBone;
			_turned[bone] = part;
		}
		var under = Shape.Parents.TryGetValue( bone, out var parent ) && Shape.Bones.TryGetValue( parent, out var above ) ? above : global::Transform.Zero;
		part.LocalTransform = under.ToLocal( new Transform( rest.Position, turn * rest.Rotation ) );
	}

	/// <summary>Moves what moves on it, at each machine.</summary>
	protected virtual void MoveParts()
	{
		TurnBone( "main_rotor_jnt", Rotation.FromAxis( Vector3.Up, Time.Now * 1400 % 360 ) );
		TurnBone( "tail_rotor_jnt", Rotation.FromAxis( Vector3.Left, Time.Now * 1900 % 360 ) );
	}

	// ---- each frame --------------------------------------------------------------------------

	protected override void OnUpdate()
	{
		ShowModel();
		if ( Networking.IsHost ) Work( Time.Delta );
		if ( !IsValid || Application.IsDedicatedServer ) return;
		if ( Renderer.IsValid() )
			Renderer.RenderType = HiddenFromCaller && Mine && Mw2RideView.Local is not null ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
		MoveParts();
		HearEngine();
	}

	/// <summary>What the host does with it each frame.</summary>
	protected virtual void Work( float dt ) { }

	/// <summary>A loop of its engine's: the same sound at its quietest and its loudest, and whether it rises with speed or falls.</summary>
	sealed class EngineLoop( SoundAliasData low, SoundAliasData high, bool rises )
	{
		SoundHandle _handle;
		TimeUntil _again;

		internal void Work( IWGameMount mount, Vector3 at, float speed )
		{
			float share = rises ? speed : 1 - speed;
			if ( _handle is not { IsPlaying: true } )
			{
				if ( !_again || at.Distance( Sound.Listener.Position ) > high.MaxDistance ) return;
				_again = 1;
				_handle = IWAmbience.Place( mount.PlayAlias( high, 1, 0.3f ), high, at );
				if ( _handle is null ) return;
			}
			_handle.Position = at;
			if ( low == high ) return;
			_handle.Volume = MathX.Lerp( low.MaxVolume, high.MaxVolume, share );
			_handle.Pitch = MathX.Lerp( low.MaxPitch, high.MaxPitch, share );
		}

		internal void Stop( float fade )
		{
			_handle?.Stop( fade );
			_handle = null;
		}
	}

	readonly List<EngineLoop> _engines = [];
	string _engineName;
	float _fullSpeed, _heardSpeed;
	Vector3 _heardAt;

	/// <summary>
	/// The game has a vehicle's idling fall and its engine rise as it gathers speed. What is only a model to it has the one
	/// sound, with those that are played along with that.
	/// </summary>
	void HearEngine()
	{
		if ( Content is not { } mount ) return;
		var name = string.IsNullOrEmpty( EngineSound ) ? Vehicle : EngineSound;
		if ( _engineName != name )
		{
			foreach ( var engine in _engines ) engine.Stop( 0.3f );
			_engines.Clear();
			_engineName = name;
			_heardAt = WorldPosition;
			void Add( SoundAliasData low, SoundAliasData high, bool rises )
			{
				if ( low is not null && high is not null ) _engines.Add( new EngineLoop( low, high, rises ) );
			}
			if ( string.IsNullOrEmpty( EngineSound ) )
			{
				if ( mount.EngineOf( Vehicle ) is { } sounds )
				{
					_fullSpeed = sounds.Speed;
					Add( mount.PickAlias( sounds.IdleLow, GameSounds ), mount.PickAlias( sounds.IdleHigh, GameSounds ), false );
					Add( mount.PickAlias( sounds.EngineLow, GameSounds ), mount.PickAlias( sounds.EngineHigh, GameSounds ), true );
				}
			}
			else
			{
				var next = EngineSound;
				for ( int i = 0; i < 4 && mount.PickAlias( next, GameSounds ) is { Loops: true } sound; i++ )
				{
					Add( sound, sound, true );
					next = sound.Secondary;
				}
			}
		}
		if ( Time.Delta > 0 ) _heardSpeed = MathX.Lerp( _heardSpeed, WorldPosition.Distance( _heardAt ) / Time.Delta, Math.Clamp( Time.Delta * 5, 0, 1 ) );
		_heardAt = WorldPosition;
		float share = Math.Clamp( _heardSpeed / MathF.Max( _fullSpeed, 1 ), 0, 1 );
		foreach ( var engine in _engines ) engine.Work( mount, WorldPosition, share );
	}

	protected override void OnDestroy()
	{
		foreach ( var engine in _engines ) engine.Stop( 0.2f );
		_engines.Clear();
		foreach ( var trail in _trails ) trail.End();
		_trails.Clear();
		base.OnDestroy();
	}

	// ---- taking damage -----------------------------------------------------------------------

	/// <summary>What is left of a hit by the time it has got through to it.</summary>
	protected virtual float Felt( in DamageInfo damage ) =>
		damage.Damage * (damage.Tags.Has( "explosion" ) || damage.Tags.Has( "blast" ) ? 1 : BulletShare);

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || Gone || damage.Damage <= 0 || damage.Tags.Has( "impact" ) || damage.Tags.Has( "physics" ) ) return;
		float felt = Felt( damage );
		if ( felt <= 0 ) return;
		Taken += felt;
		if ( Taken >= MaxHealth ) BringDown();
		else Hurt();
	}

	/// <summary>It has been hit, and is still going. On the host.</summary>
	protected virtual void Hurt() { }

	/// <summary>The end of it, shot down or burnt out by an EMP. On the host.</summary>
	internal virtual void BringDown()
	{
		if ( Gone ) return;
		Gone = true;
		GameObject.Destroy();
	}

	/// <summary>Its work over, it is taken away. On the host.</summary>
	internal virtual void Retire()
	{
		Gone = true;
		GameObject.Destroy();
	}
}

/// <summary>An aircraft that comes over in a straight line, and is gone.</summary>
[Hide]
public sealed class Mw2Flyby : Mw2Craft
{
	[Property] public float Speed { get; set; }
	[Property] public float Distance { get; set; }
	/// <summary>How far along it is overhead, and the sound and shake of it passing.</summary>
	[Property] public float Overhead { get; set; }
	[Property] public string PassSound { get; set; }
	[Property] public float PassQuake { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public string TrailEffect { get; set; }
	/// <summary>The bones its trails come from, with commas between.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string TrailBones { get; set; }
	/// <summary>The trail from its wing tips, and what it sounds like while it is near, if that is different.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string WingEffect { get; set; }
	[Property] public string NearSound { get; set; }
	const float Near = 3000;
	string _farSound;

	float _flown;

	protected override IEnumerable<(string Effect, string Bone)> Trails =>
		(string.IsNullOrEmpty( TrailEffect ) ? [] : (TrailBones ?? "").Split( ',' ).Select( b => (TrailEffect, b) ))
			.Concat( string.IsNullOrEmpty( WingEffect ) ? [] : [(WingEffect, "tag_right_wingtip"), (WingEffect, "tag_left_wingtip")] );

	/// <summary>Sends one over a place, from so far before it to so far past it.</summary>
	internal static Mw2Flyby Send( Scene scene, GameObject caller, string model, Vector3 over, float yaw, float before, float past, float speed, Action<Mw2Flyby> setup = null )
	{
		var way = Rotation.FromYaw( yaw );
		return Make<Mw2Flyby>( scene, caller, model, new Transform( over - way.Forward * before, way ), f =>
		{
			f.ModelName = model;
			(f.Speed, f.Distance, f.Overhead) = (speed, before + past, before);
			setup?.Invoke( f );
		} );
	}

	protected override void Work( float dt )
	{
		if ( Gone ) return;
		float last = _flown;
		_flown += Speed * dt;
		WorldPosition += WorldRotation.Forward * Speed * dt;
		if ( NearSound is not null )
		{
			_farSound ??= EngineSound;
			EngineSound = MathF.Abs( _flown - Overhead ) < Near ? NearSound : _farSound;
		}
		if ( last < Overhead && _flown >= Overhead )
		{
			if ( PassSound is not null ) Hear( PassSound, WorldPosition );
			if ( PassQuake > 0 ) GoOff( null, null, WorldPosition + Vector3.Down * 800, Vector3.Up, PassQuake, 1.5f, 2500, 0 );
		}
		if ( _flown >= Distance ) Retire();
	}
}
