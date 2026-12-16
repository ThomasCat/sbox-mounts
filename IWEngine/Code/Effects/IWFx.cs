using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// Plays the games' effects as they do (FX_SpawnElem, FX_UpdateElement, FX_EvaluateVisualState): each element
/// spawns on a loop or once, moves by its sampled velocities in its own frame and the world, falls by its gravity, and
/// changes colour, size and rotation through its visual samples over its life. Sprites are drawn here; models, lights and
/// the effects runners carry are made as they spawn.
/// </summary>
[Alias( "IW3.Cod4Fx", "Cod4Fx" )]
public sealed partial class IWFx : Component
{
	/// <summary>
	/// How far the distances an effect goes by reach, against the game's own: the range of the camera its elements spawn
	/// in, and the distances they fade over. At 1 a deck's rain ripples show within 450 units, as in the game; at 2, 900.
	/// </summary>
	[ConVar( "cod4.fxdistance", ConVarFlags.Saved, Help = "Scales how far away Call of Duty effects spawn and fade (1 is the game's own distance)" )]
	public static float DistanceScale { get; set; } = 1;

	static float Reach => Math.Clamp( DistanceScale, 0.1f, 16 );

	/// <summary>A playing effect: what it is, where it is, and how far its elements have spawned.</summary>
	public sealed class Instance
	{
		/// <summary>The game it is from, which what it goes on to start is too.</summary>
		internal IWGameMount Mount;
		internal FxEffectData Def;
		internal float Start;
		// the element each of the effect's lights is with now
		internal Dictionary<FxElemData, Particle> Lights;
		internal Transform Frame;
		/// <summary>The object the effect moves with, if any.</summary>
		public GameObject Follow;
		internal Particle Carrier;
		internal int[] Spawned;
		internal bool OneShotsDone, Emitted;
		/// <summary>Seconds between plays of an effect that repeats, or 0.</summary>
		internal float Repeat;
		internal bool Stopped, Ended;
		/// <summary>The effect whose runner started this one, if one did.</summary>
		internal Instance Parent;
		public bool Done { get; internal set; }
		/// <summary>The trails it leaves as it moves, how far it has gone, and where it last was.</summary>
		internal List<Trail> Trails;
		internal float Distance;
		internal Transform? Last;

		/// <summary>Stops the effect spawning; what it spawned lives out its life.</summary>
		public void Stop() => Stopped = true;

		/// <summary>Stops the effect and takes away what it spawned at once, as when its level goes.</summary>
		public void End() => Stopped = Ended = true;

		internal Transform CurrentFrame
		{
			get
			{
				if ( Carrier is not null && !Carrier.Dead ) Frame = new Transform( Carrier.Position, Carrier.Axis );
				else if ( Follow.IsValid() ) Frame = Follow.WorldTransform.WithScale( 1 );
				return Frame;
			}
		}
	}

	internal sealed class Particle
	{
		public Instance Owner;
		public FxElemData Elem;
		public float Born, Life;
		public bool Dead, Started;
		public Vector3 SpawnOffset, Local, World, Fall, Position, Previous, Velocity;
		public Rotation SpawnRotation, Axis;
		public Vector3 Random3, VelocityRandom;
		public float R0, R1, R2, R3, R4, R5;
		public int Visual;
		public float Travelled, NextEmit;
		public GameObject Object;
		public PointLight Light;
		/// <summary>For a thrown model, what physics moves it by.</summary>
		public Rigidbody Body;
		/// <summary>When the light was last handed to the level's surfaces.</summary>
		public float LightShared = -1;
		public Instance Child;
		public bool Resting;
		/// <summary>Whether a frame has shown it: an element is drawn once however short its life, as a flash lasting no time is.</summary>
		public bool Drawn;
		/// <summary>How it was turned when it spawned, how fast it turns, and how far a bouncing one has.</summary>
		public Angles SpawnAngles, Spin, Turned;
		/// <summary>Seconds into its life that it first lay still, or less than none while it has not.</summary>
		public float RestAt = -1;
		/// <summary>How far it has been run, and the frame it spawned in when it doesn't move with its effect.</summary>
		public float Time;
		public Transform? SpawnFrame;
	}

	static readonly Random Rng = new();
	static float Rand() => (float)Rng.NextDouble();

	readonly List<Instance> _instances = new();
	readonly List<Particle> _particles = new();
	SceneCustomObject _drawer;
	// what the game draws with the view model (the gun's own flash and shells), drawn over the level as the gun is, so a
	// wall close in front of the gun does not hide it
	SceneCustomObject _viewDrawer;
	Material _material;

	/// <summary>The scene's player, made when first needed.</summary>
	public static IWFx For( Scene scene )
	{
		if ( scene is null ) return null;
		var found = scene.GetAllComponents<IWFx>().FirstOrDefault();
		if ( found.IsValid() ) return found;
		var go = scene.CreateObject( true );
		go.Name = "Call of Duty effects";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		return go.AddComponent<IWFx>();
	}

	/// <summary>Plays an effect by name at a place, following an object if given. Returns null when there is no such effect.</summary>
	public static Instance Play( Scene scene, IWGameMount mount, string name, Transform frame, GameObject follow = null, float delay = 0, float repeat = 0 )
	{
		return Play( scene, mount, mount?.GetEffect( name ), frame, follow, delay, repeat );
	}

	internal static Instance Play( Scene scene, IWGameMount mount, FxEffectData def, Transform frame, GameObject follow = null, float delay = 0, float repeat = 0 )
	{
		if ( def is null || Application.IsDedicatedServer ) return null;
		return For( scene )?.Start( mount, def, frame, follow, delay, repeat );
	}

	internal Instance Start( IWGameMount mount, FxEffectData def, Transform frame, GameObject follow = null, float delay = 0, float repeat = 0, bool emitted = false )
	{
		var instance = new Instance
		{
			Mount = mount,
			Def = def,
			Start = Time.Now + delay,
			Frame = frame.WithScale( 1 ),
			Follow = follow,
			Spawned = new int[def.Elems.Length],
			Repeat = repeat,
			Emitted = emitted,
		};
		_instances.Add( instance );
		return instance;
	}

	protected override void OnEnabled()
	{
		_material = Material.FromShader( "shaders/iw/fx.shader" );
		_drawer = new SceneCustomObject( Scene.SceneWorld ) { RenderOverride = o => Draw( o, false ) };
		_viewDrawer = new SceneCustomObject( Scene.SceneWorld ) { RenderOverride = o => Draw( o, true ) };
		_viewDrawer.Flags.OverlayLayer = true;
		_viewDrawer.Flags.ExcludeGameLayer = true;
		_viewDrawer.Flags.IsTranslucent = true;
	}

	protected override void OnDisabled()
	{
		_drawer?.Delete();
		_drawer = null;
		_viewDrawer?.Delete();
		_viewDrawer = null;
		foreach ( var p in _particles ) Remove( p );
		_particles.Clear();
		_instances.Clear();
		_lights.Clear();
		ShareLights( default );
	}

	// The scene's time as of its last update. The drawing reads this, not the clock: the game's window draws the sprites
	// after the scene's own update is over, when the clock is no longer the scene's, and every particle that lives for a
	// moment (flames, dark smoke, muzzle flashes) then looked long dead and was left out.
	float _now;

	/// <summary>How many of the effects' lights the level's surfaces take at once: the nearest to the camera.</summary>
	const int LevelLights = 6;
	readonly List<(Vector3 Position, float Radius, Vector3 Color)> _lights = new();
	int _lightsSet;
	// two to a light: where it is with one over its radius, and its colour. A buffer, as the renderer would keep a new
	// record of every material in the level for each value that constants took
	GpuBuffer<Vector4> _lightBuffer;
	readonly Vector4[] _lightData = new Vector4[LevelLights * 2];

	// The level's surfaces are lit by the game's baked light, not the engine's lights, so the lights of effects (a fire's
	// flicker, a muzzle flash) are handed to their shader, which adds them as the game's own pass for a dynamic light does.
	void ShareLights( Vector3 camera )
	{
		_lights.Sort( ( a, b ) => a.Position.DistanceSquared( camera ).CompareTo( b.Position.DistanceSquared( camera ) ) );
		int count = Math.Min( _lights.Count, LevelLights );
		if ( count == 0 && _lightsSet == 0 ) return;
		Array.Clear( _lightData );
		for ( int i = 0; i < count; i++ )
		{
			var light = _lights[i];
			_lightData[i * 2] = new Vector4( light.Position, 1 / light.Radius );
			_lightData[i * 2 + 1] = new Vector4( light.Color, 0 );
		}
		_lightsSet = count;
		if ( _lightBuffer is null )
		{
			_lightBuffer = new GpuBuffer<Vector4>( _lightData.Length, debugName: "IWFxLights" );
			Scene.RenderAttributes.Set( "IWFxLights", _lightBuffer );
		}
		_lightBuffer.SetData( _lightData );
	}

	protected override void OnDestroy()
	{
		if ( _lightBuffer is null ) return;
		Scene?.RenderAttributes?.Set( "IWFxLights", (GpuBuffer)null );
		_lightBuffer.Dispose();
		_lightBuffer = null;
	}

	protected override void OnUpdate()
	{
		float now = _now = Time.Now;
		var camera = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : Vector3.Zero;
		_lights.Clear();

		for ( int i = 0; i < _instances.Count; i++ )
		{
			// an effect a runner started stops with the effect that ran it: left alone, what loops in it would go on for
			// ever, and a level's rain on the deck was still there in the next level
			var instance = _instances[i];
			if ( instance.Parent is { Stopped: true } parent )
			{
				instance.Stopped = true;
				instance.Ended |= parent.Ended;
			}
			SpawnFrom( instance, now, camera );
		}

		for ( int i = 0; i < _particles.Count; i++ )
		{
			var p = _particles[i];
			if ( now < p.Born ) continue;
			Advance( p, now );
		}

		_particles.RemoveAll( p =>
		{
			if ( !p.Dead && !p.Owner.Ended ) return false;
			if ( !p.Owner.Ended && !p.Drawn && IsSprite( p.Elem.Type ) && now - p.Born < 0.25f ) return false;
			Remove( p );
			return true;
		} );

		ShareLights( camera );
		foreach ( var instance in _instances ) TrimTrails( instance );

		// an effect is done when it spawns no more and nothing it spawned lives
		foreach ( var instance in _instances )
		{
			if ( instance.Done || !instance.OneShotsDone ) continue;
			if ( !instance.Stopped && (instance.Repeat > 0 || !LoopsFinished( instance )) ) continue;
			if ( !_particles.Any( p => p.Owner == instance ) ) instance.Done = true;
		}
		_instances.RemoveAll( i => i.Done );
	}

	static bool IsSprite( FxElemType type ) => type is FxElemType.Billboard or FxElemType.Oriented or FxElemType.Tail or FxElemType.Cloud;

	static bool LoopsFinished( Instance instance )
	{
		for ( int e = 0; e < instance.Def.LoopingCount; e++ )
		{
			var elem = instance.Def.Elems[e];
			// a trail goes on for as long as there is something to leave it
			if ( elem.Type == FxElemType.Trail && instance.Follow is not null ) return false;
			if ( elem.LoopInterval <= 0 || elem.Type == FxElemType.Trail ) continue;
			if ( elem.LoopCount == int.MaxValue || instance.Spawned[e] < elem.LoopCount ) return false;
		}
		return true;
	}

	void SpawnFrom( Instance instance, float now, Vector3 camera )
	{
		if ( instance.Done || now < instance.Start ) return;
		var def = instance.Def;
		if ( instance.Follow is not null && !instance.Follow.IsValid() && instance.Carrier is null ) instance.Stopped = true;

		// elements spawned once, then again for an effect that repeats
		if ( !instance.OneShotsDone )
		{
			instance.OneShotsDone = true;
			int from = def.LoopingCount, to = def.LoopingCount + def.OneShotCount + (instance.Emitted ? def.Elems.Length - def.LoopingCount - def.OneShotCount : 0);
			for ( int e = from; e < Math.Min( to, def.Elems.Length ); e++ )
			{
				var elem = def.Elems[e];
				int count = (int)elem.OneShotCount.Base + Rng.Next( (int)Math.Max( elem.OneShotCount.Amplitude, 0 ) + 1 );
				for ( int k = 0; k < count; k++ ) Spawn( instance, elem, instance.Start + elem.SpawnDelay.Pick( Rand() ) / 1000f, now, camera );
			}
		}
		if ( instance.Repeat > 0 && !instance.Stopped && now >= instance.Start + instance.Repeat )
		{
			instance.Start += instance.Repeat;
			instance.OneShotsDone = false;
		}

		// looping elements spawn every interval from the start; those whose life is already over are passed by
		if ( instance.Stopped ) return;
		LeaveTrails( instance, now, camera );
		for ( int e = 0; e < def.LoopingCount && e < def.Elems.Length; e++ )
		{
			var elem = def.Elems[e];
			if ( elem.LoopInterval <= 0 || elem.Type == FxElemType.Trail ) continue;
			float interval = elem.LoopInterval / 1000f;
			int due = (int)MathF.Floor( (now - instance.Start) / interval ) + 1;
			if ( elem.LoopCount != int.MaxValue ) due = Math.Min( due, elem.LoopCount );
			float longest = (elem.LifeSpan.Base + elem.LifeSpan.Amplitude + elem.SpawnDelay.Base + elem.SpawnDelay.Amplitude) / 1000f;
			while ( instance.Spawned[e] < due )
			{
				float born = instance.Start + instance.Spawned[e]++ * interval + elem.SpawnDelay.Pick( Rand() ) / 1000f;
				if ( born + longest < now ) continue;
				Spawn( instance, elem, born, now, camera );
			}
		}
	}

	void Spawn( Instance instance, FxElemData elem, float born, float now, Vector3 camera )
	{
		// a trail goes by how far the effect has moved, not by time
		if ( elem.Type is FxElemType.Decal or FxElemType.Trail or FxElemType.SpotLight ) return;
		SpawnAt( instance, elem, born, now, camera, instance.CurrentFrame );
	}

	Particle SpawnAt( Instance instance, FxElemData elem, float born, float now, Vector3 camera, Transform frame )
	{
		// a sound is played once, and one long over is not worth starting
		if ( elem.Type == FxElemType.Sound && (elem.Looping || born < now - 0.5f) ) return null;

		// elements only spawn while the camera is within their range of the effect
		if ( elem.SpawnRange.Amplitude > 0 )
		{
			float distance = camera.Distance( frame.Position ) / Reach;
			if ( distance < elem.SpawnRange.Base || distance > elem.SpawnRange.Base + elem.SpawnRange.Amplitude ) return null;
		}
		if ( _particles.Count > 8000 ) return null;

		var p = new Particle
		{
			Owner = instance,
			Elem = elem,
			Born = born,
			Life = MathF.Max( elem.LifeSpan.Pick( Rand() ), 1 ) / 1000f,
			Random3 = new Vector3( Rand(), Rand(), Rand() ),
			VelocityRandom = new Vector3( Rand(), Rand(), Rand() ),
			R0 = Rand(),
			R1 = Rand(),
			R2 = Rand(),
			R3 = Rand(),
			R4 = Rand(),
			R5 = Rand(),
			Visual = elem.Visuals.Length > 0 ? Rng.Next( elem.Visuals.Length ) : -1,
		};

		// the spawn point (FX_GetSpawnOrigin, FX_OffsetSpawnOrigin): along the effect's axes when it spawns relative to them,
		// else along the world's, then pushed out over a sphere or around a cylinder about the effect's forward axis; kept in
		// the effect's frame for elements that move with it
		var offset = new Vector3( elem.SpawnOrigin[0].Pick( Rand() ), elem.SpawnOrigin[1].Pick( Rand() ), elem.SpawnOrigin[2].Pick( Rand() ) );
		if ( (elem.Flags & FxElemData.SpawnRelative) == 0 ) offset = frame.Rotation.Inverse * offset;
		int shape = elem.Flags & FxElemData.OffsetMask;
		if ( shape == FxElemData.OffsetSphere )
		{
			offset += Vector3.Random.Normal * elem.OffsetRadius.Pick( Rand() );
		}
		else if ( shape == FxElemData.OffsetCylinder )
		{
			float turn = Rand() * MathF.PI * 2;
			offset += new Vector3( elem.OffsetHeight.Pick( Rand() ), MathF.Cos( turn ) * elem.OffsetRadius.Pick( Rand() ), MathF.Sin( turn ) * elem.OffsetRadius.Pick( Rand() ) );
		}
		p.SpawnOffset = offset;

		const float toDegrees = 180f / MathF.PI;
		p.SpawnAngles = new Angles( elem.SpawnAngles[0].Pick( Rand() ), elem.SpawnAngles[1].Pick( Rand() ), elem.SpawnAngles[2].Pick( Rand() ) ) * toDegrees;
		p.SpawnRotation = p.SpawnAngles.ToRotation();
		p.Spin = new Angles( elem.AngularVelocity[0].Pick( Rand() ), elem.AngularVelocity[1].Pick( Rand() ), elem.AngularVelocity[2].Pick( Rand() ) ) * (toDegrees * 1000f);
		p.Axis = frame.Rotation * p.SpawnRotation;
		p.Position = p.Previous = frame.Position + frame.Rotation * offset;
		p.NextEmit = elem.EmitDistance.Pick( Rand() ) + elem.EmitVariance.Pick( Rand() );
		// what is left along the way stays there
		if ( elem.Type == FxElemType.Trail ) p.SpawnFrame = frame;
		_particles.Add( p );

		// an element born before now, as a level's effects are when it starts, is run on to now
		if ( born < now ) Advance( p, now );
		return p;
	}

	static Vector3 Sample( FxVelocitySample[] samples, float f, Vector3 random, bool world )
	{
		if ( samples.Length == 0 ) return Vector3.Zero;
		float t = Math.Clamp( f, 0, 1 ) * (samples.Length - 1);
		int i = Math.Min( (int)t, samples.Length - 1 );
		int j = Math.Min( i + 1, samples.Length - 1 );
		Vector3 At( int k )
		{
			var s = samples[k];
			var b = world ? s.World : s.Local;
			var a = world ? s.WorldAmplitude : s.LocalAmplitude;
			return new Vector3( b.X + random.x * a.X, b.Y + random.y * a.Y, b.Z + random.z * a.Z );
		}
		return Vector3.Lerp( At( i ), At( j ), t - i );
	}

	void Advance( Particle p, float now )
	{
		var elem = p.Elem;
		if ( !p.Started )
		{
			p.Started = true;
			OnBorn( p );
		}

		float end = MathF.Min( now, p.Born + p.Life );
		var begun = p.Position;
		var (localBegun, worldBegun) = (p.Local, p.World);

		// steps of at most 50 milliseconds, as the game takes when it runs an element on
		float from = MathF.Max( p.Time, p.Born );
		bool ran = from < end - 0.0001f;
		bool relative = (elem.Flags & FxElemData.RunMask) is FxElemData.RunRelativeToEffect or FxElemData.RunRelativeToOffset;
		bool physics = (elem.Flags & FxElemData.ModelPhysics) != 0 && elem.Type == FxElemType.Model;
		bool gravity = (elem.Flags & FxElemData.Gravity) != 0;
		bool collides = (elem.Flags & FxElemData.UseCollision) != 0 && !physics;
		while ( from < end - 0.0001f )
		{
			float dt = MathF.Min( end - from, 0.05f );
			float f = (from + dt * 0.5f - p.Born) / p.Life;

			if ( p.Body.IsValid() )
			{
				// physics has it
			}
			else if ( physics )
			{
				Physics( p, dt, f );
			}
			else if ( !p.Resting )
			{
				var before = p.World;
				var own = p.Local;
				if ( (elem.Flags & FxElemData.LocalVelocity) != 0 ) p.Local += Sample( elem.Velocity, f, p.VelocityRandom, false ) * (dt * 1000);
				if ( (elem.Flags & FxElemData.WorldVelocity) != 0 ) p.World += Sample( elem.Velocity, f, p.Random3, true ) * (dt * 1000);
				if ( gravity )
				{
					p.Fall.z -= elem.GravityScale.Pick( p.R5 ) * 800 * dt;
				}
				p.World += p.Fall * dt;
				if ( collides ) Collide( p, own, before, dt, f );
				if ( p.Dead ) return;
			}
			if ( physics ) p.Turned += p.Spin * dt;
			from += dt;
		}
		// the game looks at whether an element moved since it last ran it, and keeps when it first did not
		if ( p.RestAt < 0 && ran && (p.Resting || !collides && !physics && p.Local == localBegun && p.World == worldBegun) )
			p.RestAt = MathF.Max( MathF.Ceiling( (end - p.Born) / p.Life * 255 - 0.25f ), 0 ) / 255 * p.Life;
		p.Time = from;
		if ( p.Body.IsValid() )
		{
			p.Previous = p.Position;
			p.Position = p.Body.WorldPosition;
			p.Axis = p.Body.WorldRotation;
		}

		if ( !physics )
		{
			Transform frame;
			if ( relative && elem.Type != FxElemType.Trail ) frame = p.Owner.CurrentFrame;
			else frame = p.SpawnFrame ??= p.Owner.Frame;
			var origin = frame.Position + frame.Rotation * p.SpawnOffset;
			var axes = AxesOf( p, frame );
			p.Axis = axes * (elem.Type == FxElemType.Model ? (p.SpawnAngles + p.Spin * SpinTime( p, end - p.Born )).ToRotation() : p.SpawnRotation);
			p.Previous = p.Position;
			// local motion goes by the effect's axes; the element's own angles only turn what it shows
			p.Position = origin + axes * p.Local + p.World;
			// the way it goes by its own numbers, not by how far it came since the last frame: one that has only just
			// spawned has come no way at all, and a claymore's beams then pointed backwards for a frame in every few
			p.Velocity = p.Resting ? Vector3.Zero : VelocityOf( p, frame, (end - p.Born) / p.Life );
		}

		// effects left along the way, and one where it dies
		if ( !string.IsNullOrEmpty( elem.Emitted ) && p.NextEmit > 0 )
		{
			p.Travelled += p.Position.Distance( begun );
			while ( p.Travelled >= p.NextEmit )
			{
				p.Travelled -= p.NextEmit;
				p.NextEmit = MathF.Max( elem.EmitDistance.Pick( Rand() ) + elem.EmitVariance.Pick( Rand() ), 1 );
				if ( p.Owner.Mount?.GetEffect( elem.Emitted ) is { } emitted ) Start( p.Owner.Mount, emitted, new Transform( p.Position, p.Axis ), emitted: true );
			}
		}

		if ( now >= p.Born + p.Life )
		{
			p.Dead = true;
			if ( !string.IsNullOrEmpty( elem.OnDeath ) && p.Owner.Mount?.GetEffect( elem.OnDeath ) is { } death ) Start( p.Owner.Mount, death, new Transform( p.Position, p.Axis ) );
		}

		UpdateObjects( p, now );
	}

	/// <summary>The axes an element turns and moves by (FX_GetOrientation): its effect's, or the world's when it runs relative to nothing.</summary>
	static Rotation AxesOf( Particle p, Transform frame ) => (p.Elem.Flags & FxElemData.RunMask) == 0 ? Rotation.Identity : frame.Rotation;

	/// <summary>How long a model has been turning (FX_DrawElem_Model): once it lies still the turn eases out over a third of a second.</summary>
	static float SpinTime( Particle p, float age )
	{
		const float ease = 0.3f;
		float since = age - p.RestAt;
		if ( p.RestAt < 0 || since <= 0 ) return age;
		return since >= ease ? p.RestAt + ease / 2 : age - since * since / (ease * 2);
	}

	/// <summary>How fast an element moves, in units a second: by its own motion, and by its fall and what it has bounced off.</summary>
	static Vector3 VelocityOf( Particle p, Transform frame, float f )
	{
		var velocity = p.Fall;
		if ( (p.Elem.Flags & FxElemData.LocalVelocity) != 0 ) velocity += AxesOf( p, frame ) * Sample( p.Elem.Velocity, f, p.VelocityRandom, false ) * 1000;
		if ( (p.Elem.Flags & FxElemData.WorldVelocity) != 0 ) velocity += Sample( p.Elem.Velocity, f, p.Random3, true ) * 1000;
		return velocity;
	}

	/// <summary>Slower than this on ground no steeper than the game lets things lie on, an element that collides has come to rest.</summary>
	const float RestSpeed = 20, RestSlope = 0.7f;

	/// <summary>
	/// An element that collides (FX_UpdateElementPosition_CollidingStep) dies on what it strikes, as rain does on a roof,
	/// or bounces off it with a share of its speed until it lies still. The effect it has for striking something plays for
	/// each real knock and not for lying there: a spent stun grenade's is the best part of a minute of smoke.
	/// </summary>
	void Collide( Particle p, Vector3 localBefore, Vector3 worldBefore, float dt, float f )
	{
		var elem = p.Elem;
		bool relative = (elem.Flags & FxElemData.RunMask) is FxElemData.RunRelativeToEffect or FxElemData.RunRelativeToOffset;
		var frame = relative ? p.Owner.CurrentFrame : p.SpawnFrame ??= p.Owner.Frame;
		var origin = frame.Position + frame.Rotation * p.SpawnOffset;
		var axes = AxesOf( p, frame );
		var from = origin + axes * localBefore + worldBefore;
		var to = origin + axes * p.Local + p.World;
		if ( from == to ) return;
		// a few of the games' boxes are inside out
		Vector3 mins = elem.CollideMins, maxs = elem.CollideMaxs;
		bool point = mins == maxs;
		var trace = point ? Scene.Trace.Ray( from, to ) : Scene.Trace.Box( new BBox( Vector3.Min( mins, maxs ), Vector3.Max( mins, maxs ) ), from, to );
		var tr = trace.WithoutTags( "player", "trigger", "debris" ).Run();
		if ( !tr.Hit || tr.StartedSolid ) return;

		var velocity = VelocityOf( p, frame, f );
		// clear of the surface, or the next step would start in it and go through
		p.World += tr.EndPosition + tr.Normal * 0.1f - to;
		p.Position = tr.EndPosition;
		bool dies = (elem.Flags & FxElemData.DieOnTouch) != 0;
		if ( (dies || velocity.Length > RestSpeed) && !string.IsNullOrEmpty( elem.OnImpact ) && p.Owner.Mount?.GetEffect( elem.OnImpact ) is { } impact )
			Start( p.Owner.Mount, impact, new Transform( tr.EndPosition, Rotation.LookAt( tr.Normal ) ) );
		if ( dies ) { p.Dead = true; return; }

		var kept = velocity * elem.Bounce.Pick( p.R4 );
		var after = kept - tr.Normal * (2 * kept.Dot( tr.Normal ));
		p.Fall += after - velocity;
		if ( after.Length < RestSpeed && tr.Normal.z > RestSlope ) { p.Resting = true; p.Fall = 0; }
	}

	/// <summary>Thrown models smaller than this (shells, splinters) only bounce as points, being too small for physics.</summary>
	const float BodySize = 4;

	/// <summary>
	/// Gives a thrown model to physics, as the game does (FX_SpawnElem): a body shaped as the model with its preset's mass,
	/// bounce and friction, sent off with the element's first velocity and spin. It topples and settles as it should, where
	/// a point would stop at whatever angle it had turned to.
	/// </summary>
	static void Throw( Particle p, GameObject go, Model model, IWGameMount mount, string name )
	{
		var elem = p.Elem;
		var frame = p.SpawnFrame ??= p.Owner.Frame;
		p.Axis = frame.Rotation * p.SpawnRotation;
		go.WorldRotation = p.Axis;
		go.Tags.Add( "debris", IWMapCollision.ModelTag );

		Collider collider;
		if ( model.Physics is { Parts.Count: > 0 } shape && shape.Parts.Any( x => x.Hulls.Count > 0 ) && shape.Parts.All( x => x.Meshes.Count == 0 ) )
		{
			var solid = go.AddComponent<ModelCollider>();
			solid.Model = model;
			collider = solid;
		}
		else
		{
			var box = go.AddComponent<BoxCollider>();
			box.Scale = model.Bounds.Size.ComponentMax( new Vector3( 1 ) );
			box.Center = model.Bounds.Center;
			collider = box;
		}

		var body = go.AddComponent<Rigidbody>();
		if ( mount.GetPreset( mount.GetShape( name )?.Preset ) is { } preset )
		{
			body.MassOverride = MathF.Max( preset.Mass, 0.5f );
			collider.Friction = Math.Clamp( preset.Friction, 0, 1 );
			collider.Elasticity = Math.Clamp( preset.Bounce, 0, 1 );
		}
		body.Velocity = frame.Rotation * (Sample( elem.Velocity, 0, p.VelocityRandom, false ) * 1000) + Sample( elem.Velocity, 0, p.Random3, true ) * 1000;
		// the element's spin is radians a millisecond about its own axes
		body.AngularVelocity = p.Axis * (new Vector3( p.Spin.roll, p.Spin.pitch, p.Spin.yaw ) * (MathF.PI / 180));
		p.Body = body;
	}

	// models that bounce move by their own velocity from the moment they spawn, and stop on what they hit
	void Physics( Particle p, float dt, float f )
	{
		var elem = p.Elem;
		if ( !p.Resting )
		{
			if ( p.Fall == Vector3.Zero && p.Local == Vector3.Zero )
			{
				var frame = p.SpawnFrame ??= p.Owner.Frame;
				p.Axis = frame.Rotation * p.SpawnRotation;
				p.Fall = frame.Rotation * (Sample( elem.Velocity, 0, p.VelocityRandom, false ) * 1000) + Sample( elem.Velocity, 0, p.Random3, true ) * 1000;
				p.Local = Vector3.One;
			}
			p.Fall.z -= elem.GravityScale.Pick( p.R5 ) * 800 * dt;
			var next = p.Position + p.Fall * dt;
			// thrown models land on what they reach, whether or not the effect asks to collide
			{
				var tr = Scene.Trace.Ray( p.Position, next ).WithoutTags( "player", "trigger", "debris" ).Run();
				if ( tr.Hit && !tr.StartedSolid )
				{
					next = tr.HitPosition + tr.Normal * 0.5f;
					float bounce = MathF.Max( elem.Bounce.Pick( p.R4 ), 0.2f );
					p.Fall = Vector3.Reflect( p.Fall, tr.Normal ) * bounce;
					p.Spin *= bounce;
					if ( p.Fall.Length < 40 ) { p.Resting = true; p.Fall = 0; p.Spin = default; }
				}
			}
			p.Previous = p.Position;
			p.Position = next;
		}
	}

	void OnBorn( Particle p )
	{
		var elem = p.Elem;
		var mount = p.Owner.Mount;
		if ( mount is null ) return;
		var visual = p.Visual >= 0 ? elem.Visuals[p.Visual] : null;

		if ( elem.Type == FxElemType.Sound ) mount.PlaySound( visual, p.Position );
		else if ( elem.Type == FxElemType.Runner && visual is not null && mount.GetEffect( visual ) is { } child )
		{
			// The game starts a runner's effect once, where the element spawns, turned as the effect that ran it is (and
			// rolled at random about its forward axis when the element asks). The element's own angles and motion are not
			// passed on: a shell ejector's 180 degree turn is the shell model's, and with it the shells flew backwards.
			var axis = p.Owner.CurrentFrame.Rotation;
			if ( (elem.Flags & FxElemData.RandomRoll) != 0 ) axis *= Rotation.FromRoll( Rand() * 360 );
			p.Child = Start( mount, child, new Transform( p.Position, axis ) );
			p.Child.Parent = p.Owner;
		}
		else if ( elem.Type == FxElemType.Model && visual is not null && mount.EffectModel( visual ) is { } model )
		{
			var go = Scene.CreateObject( true );
			go.Name = "effect model";
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.WorldPosition = p.Position;
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			if ( WithViewModel( elem ) )
			{
				renderer.RenderOptions.Game = false;
				renderer.RenderOptions.Overlay = true;
				renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			}
			else if ( (elem.Flags & FxElemData.ModelPhysics) != 0 && MathF.Max( model.Bounds.Size.x, MathF.Max( model.Bounds.Size.y, model.Bounds.Size.z ) ) >= BodySize )
				Throw( p, go, model, mount, visual );
			p.Object = go;
		}
		else if ( elem.Type == FxElemType.OmniLight )
		{
			// A fire's light is a new element every millisecond or so, each lit for about as long, as the game adds a light to
			// the scene each frame. One light goes from each element to the next rather than a light being made and thrown
			// away every frame, which flickered harshly.
			var lights = p.Owner.Lights ??= new();
			if ( lights.TryGetValue( elem, out var before ) && before.Light.IsValid() )
			{
				(p.Object, p.Light) = (before.Object, before.Light);
				(before.Object, before.Light) = (null, null);
				lights[elem] = p;
				return;
			}
			lights[elem] = p;
			var go = Scene.CreateObject( true );
			go.Name = "effect light";
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.WorldPosition = p.Position;
			p.Light = go.AddComponent<PointLight>();
			p.Light.Shadows = false;
			p.Object = go;
		}
	}

	void UpdateObjects( Particle p, float now )
	{
		if ( p.Object.IsValid() )
		{
			if ( p.Body.IsValid() ) return;
			var look = Look( p, now );
			p.Object.WorldPosition = p.Position;
			if ( p.Light.IsValid() )
			{
				// the game lights with the element's colour alone, which is a stored one
				var glow = p.Owner.Mount.LightColor( look.Color.r, look.Color.g, look.Color.b );
				p.Light.LightColor = glow;
				IWLight.Fade( p.Light, look.Size.x );
				// once a frame for each light: an element is moved when it spawns and again with the rest
				if ( p.Light.Active && p.LightShared != now )
				{
					p.LightShared = now;
					_lights.Add( (p.Position, p.Light.Radius, new Vector3( glow.r, glow.g, glow.b )) );
				}
			}
			else
			{
				p.Object.WorldRotation = p.Axis * p.Turned.ToRotation();
				p.Object.WorldScale = MathF.Max( look.Scale, 0.01f );
			}
		}
		if ( p.Child is not null && p.Dead ) p.Child.Carrier = null;
	}

	static void Remove( Particle p )
	{
		if ( p.Object.IsValid() ) p.Object.Destroy();
		p.Object = null;
		if ( p.Child is not null ) p.Child.Carrier = null;
	}

	internal readonly record struct Appearance( Color Color, Vector2 Size, float Scale, float Rotation );

	/// <summary>How an element looks at its age: its colour and alpha, half its width and height, its scale and its turn.</summary>
	static Appearance Look( Particle p, float now )
	{
		var elem = p.Elem;
		var samples = elem.Visual;
		if ( samples.Length == 0 ) return new Appearance( Color.White, new Vector2( 1, 1 ), 1, 0 );
		float f = Math.Clamp( (now - p.Born) / p.Life, 0, 1 );
		float t = f * (samples.Length - 1);
		int i = Math.Min( (int)t, samples.Length - 1 ), j = Math.Min( i + 1, samples.Length - 1 );
		float fr = t - i;
		var a = samples[i];
		var b = samples[j];

		var ca = System.Numerics.Vector4.Lerp( a.ColorA, a.ColorB, p.R0 );
		var cb = System.Numerics.Vector4.Lerp( b.ColorA, b.ColorB, p.R0 );
		var c = System.Numerics.Vector4.Lerp( ca, cb, fr );

		float width = float.Lerp( a.Size.X + p.R1 * a.SizeAmplitude.X, b.Size.X + p.R1 * b.SizeAmplitude.X, fr );
		float height = (elem.Flags & FxElemData.NonUniformScale) != 0 || elem.Type is FxElemType.Tail or FxElemType.Cloud
			? float.Lerp( a.Size.Y + p.R2 * a.SizeAmplitude.Y, b.Size.Y + p.R2 * b.SizeAmplitude.Y, fr )
			: width;
		float scale = float.Lerp( a.Scale + p.R3 * a.ScaleAmplitude, b.Scale + p.R3 * b.ScaleAmplitude, fr );

		// the turn: where it starts, plus the turn so far at the sample and what its rate adds within the interval
		float lifeMs = p.Life * 1000;
		float total = a.RotationTotal + p.R4 * a.RotationTotalAmplitude;
		float turn = elem.InitialRotation.Pick( p.R5 ) + (total + (a.RotationDelta + p.R4 * a.RotationDeltaAmplitude) * (fr - fr * fr * 0.5f) + (b.RotationDelta + p.R4 * b.RotationDeltaAmplitude) * (fr * fr * 0.5f)) * lifeMs / Math.Max( samples.Length - 1, 1 );

		// faded by the camera's distance: in past one distance, out within another
		var camera = Graphics.IsActive ? Graphics.CameraPosition : Vector3.Zero;
		float alpha = c.W;
		if ( elem.FadeIn.Amplitude != 0 || elem.FadeOut.Amplitude != 0 )
		{
			float d = camera.Distance( p.Position ) / Reach;
			float fadeIn = elem.FadeIn.Amplitude == 0 || d < elem.FadeIn.Base ? 1 : MathF.Max( 1 - (d - elem.FadeIn.Base) / elem.FadeIn.Amplitude, 0 );
			float fadeOut = elem.FadeOut.Amplitude == 0 ? 1 : d < elem.FadeOut.Base ? 0 : MathF.Min( (d - elem.FadeOut.Base) / elem.FadeOut.Amplitude, 1 );
			alpha *= MathF.Min( fadeIn, fadeOut );
		}
		return new Appearance( new Color( c.X, c.Y, c.Z, alpha ), new Vector2( width, height ), scale, turn );
	}

	// ---- drawing -----------------------------------------------------------------------------

	struct Quad
	{
		public float Distance;
		public int Sort;
		public Texture Texture;
		public int Blend;
		/// <summary>Whether it blends over enough of the view to lie in a cloud with others.</summary>
		public bool Cloud;
		public Vertex A, B, C, D;
	}

	// How many sprites of a cloud are blended against one copy of the frame, and the most copies taken. Each sprite's share
	// is worked out against the copy, so the deeper a cloud lies over it the further out the shares are: with one copy for
	// all, what is behind a smoke grenade's many puffs still shows through where the game hides it.
	const int CloudStep = 32, MostCopies = 6;
	/// <summary>Half a sprite's width over its distance, beyond which it counts towards a cloud: not rain, sparks or splinters.</summary>
	const float CloudSize = 0.05f;

	readonly List<Quad> _quads = new();
	Vertex[] _vertices = new Vertex[1024];
	RenderAttributes _attributes;

	static bool WithViewModel( FxElemData elem ) => (elem.Flags & FxElemData.DrawWithViewModel) != 0;

	void Draw( SceneObject _, bool withViewModel )
	{
		if ( _material is null ) return;
		float now = _now;
		var camera = Graphics.CameraPosition;
		var view = Graphics.CameraRotation;

		_quads.Clear();
		foreach ( var p in _particles )
		{
			if ( p.Dead && p.Drawn || now < p.Born || p.Visual < 0 ) continue;
			var elem = p.Elem;
			if ( !IsSprite( elem.Type ) || WithViewModel( elem ) != withViewModel ) continue;
			p.Drawn = true;
			var material = p.Owner.Mount.EffectMaterial( elem.Visuals[p.Visual] );
			var (texture, blend, featherDepth) = (material.Texture, material.Blend, material.Feather);
			if ( texture is null || blend == 4 ) continue;
			var look = Look( p, now );
			if ( look.Color.a <= 0.002f || look.Size.x <= 0 ) continue;

			Vector3 right, up, baseRight, baseUp;
			var pos = p.Position;
			if ( elem.Type == FxElemType.Tail )
			{
				// a streak that trails the way it moves (FX_DrawElem_Tail): its middle is its second size behind the element
				// (or ahead of it, in World at War),
				// it lies along the motion and across the line to the camera, and turns in that plane as any sprite does
				var along = p.Velocity.LengthSquared > 0.01f ? p.Velocity.Normal : p.Axis.Forward;
				pos += along * (p.Owner.Mount.StreaksLead ? look.Size.y : -look.Size.y);
				var side = Vector3.Cross( along, (camera - pos).Normal );
				if ( side.LengthSquared < 0.0001f ) side = view.Right;
				baseRight = side.Normal;
				baseUp = along;
			}
			else if ( elem.Type == FxElemType.Oriented ) { baseRight = p.Axis.Right; baseUp = p.Axis.Up; }
			else { baseRight = view.Right; baseUp = view.Up; }
			{
				float s = MathF.Sin( look.Rotation ), c = MathF.Cos( look.Rotation );
				right = (baseRight * c + baseUp * s) * look.Size.x;
				up = (baseUp * c - baseRight * s) * look.Size.y;
			}

			// the frame of an atlas the sprite shows
			var uv = Atlas( p, now );
			// the game fades a sprite in over its material's own depth in front of what is behind it (10 to 40 units for most);
			// over the gun there is no level depth to soften against
			float feather = blend == 3 || withViewModel ? 0 : featherDepth;
			// What the game's vertex shader does at each corner. A feathered sprite also fades as it comes within that depth
			// of the camera, so smoke does not cut across the view. A falloff material (wind streaks, flames, beams) fades by
			// the angle it is seen at: a streak looked along its length goes, where it would be a flat sheet in the air.
			var normal = material.Falloff ? Vector3.Cross( baseRight, baseUp ).Normal : default;
			Vertex Corner( Vector3 at, float u, float v ) => Shade( material, look.Color, at, u, v, normal, feather, camera, view.Forward );
			_quads.Add( new Quad
			{
				Distance = camera.DistanceSquared( pos ),
				Sort = elem.SortOrder,
				Texture = texture,
				Blend = blend,
				Cloud = blend == 0 && look.Size.x > camera.Distance( pos ) * CloudSize,
				A = Corner( pos - right + up, uv.x, uv.y ),
				B = Corner( pos + right + up, uv.z, uv.y ),
				C = Corner( pos + right - up, uv.z, uv.w ),
				D = Corner( pos - right - up, uv.x, uv.w ),
			} );
		}
		if ( !withViewModel ) DrawTrails( now, camera, view );
		if ( _quads.Count == 0 ) return;

		// far to near, so what blends lays over what is behind it
		_quads.Sort( ( x, y ) => y.Distance.CompareTo( x.Distance ) );

		_attributes ??= new RenderAttributes();
		// the frame as it is before the effects, which the shader blends against as the game blends in stored colour
		GrabFrame();
		int clouds = 0;
		foreach ( var quad in _quads ) if ( quad.Cloud ) clouds++;
		int step = Math.Max( CloudStep, clouds / MostCopies + 1 ), since = 0;
		int start = 0;
		while ( start < _quads.Count )
		{
			// the frame again, with what of the cloud is drawn so far in it
			if ( since >= step )
			{
				GrabFrame();
				since = 0;
			}
			int end = start;
			while ( end < _quads.Count && since < step && _quads[end].Texture == _quads[start].Texture && _quads[end].Blend == _quads[start].Blend )
				if ( _quads[end++].Cloud ) since++;
			int count = (end - start) * 6;
			if ( _vertices.Length < count ) _vertices = new Vertex[count * 2];
			int v = 0;
			for ( int q = start; q < end; q++ )
			{
				var quad = _quads[q];
				_vertices[v++] = quad.A; _vertices[v++] = quad.B; _vertices[v++] = quad.C;
				_vertices[v++] = quad.A; _vertices[v++] = quad.C; _vertices[v++] = quad.D;
			}
			_attributes.Set( "EffectTexture", _quads[start].Texture );
			_attributes.SetCombo( "D_FX_BLEND", _quads[start].Blend );
			Graphics.Draw( _vertices.AsSpan( 0, count ), count, _material, _attributes );
			start = end;
		}
	}

	static Vertex Shade( IWGameMount.FxMaterial material, Color c, Vector3 at, float u, float v, Vector3 normal, float feather, Vector3 camera, Vector3 ahead )
	{
		if ( material.Falloff )
		{
			float fade = material.Fade( at - camera, normal );
			var tint = Vector3.Lerp( material.FalloffEnd, material.FalloffBegin, fade );
			c = new Color( c.r * tint.x, c.g * tint.y, c.b * tint.z, c.a * fade );
		}
		float depth = Vector3.Dot( at - camera, ahead ), nearer = material.EyeOffset;
		if ( feather > 0 ) c.a *= Math.Clamp( depth / feather, 0, 1 );
		// Some are drawn nearer the eye than they are (the eyeoffset techniques), at the same place on the screen. They still
		// soften against what is behind them from where they are, so the shader is told how far they were brought.
		if ( nearer > 0 && depth > nearer ) at = camera + (at - camera) * ((depth - nearer) / depth);
		else nearer = 0;
		return new Vertex( at, new Vector4( u, v, feather, material.NoFog ? -1 - nearer : nearer ), c.ToColor32() );
	}

	void GrabFrame()
	{
		bool grabbed = false;
		try { grabbed = Graphics.GrabFrameTexture( "FxFrame", _attributes ) is not null; }
		catch ( Exception ) { }
		_attributes.Set( "FxFrameValid", grabbed );
	}

	static Vector4 Atlas( Particle p, float now )
	{
		var elem = p.Elem;
		int columns = 1 << elem.AtlasColumnBits, rows = 1 << elem.AtlasRowBits;
		int entries = Math.Max( elem.AtlasEntries, 1 );
		if ( columns * rows <= 1 || entries <= 1 ) return new Vector4( 0, 0, 1, 1 );

		// the first frame is fixed, random or the element's index; then it plays over the life or at a rate
		int first = (elem.AtlasBehavior & 3) switch
		{
			1 => (int)(p.R5 * entries),
			2 => elem.AtlasIndex,
			_ => elem.AtlasIndex,
		};
		int frame = first;
		float age = now - p.Born;
		if ( (elem.AtlasBehavior & 4) != 0 )
		{
			int loops = (elem.AtlasBehavior & 8) != 0 ? Math.Max( elem.AtlasLoops, 1 ) : 1;
			frame = first + (int)(Math.Clamp( age / p.Life, 0, 0.9999f ) * entries * loops);
		}
		else if ( elem.AtlasFps > 0 )
		{
			frame = first + (int)(age * elem.AtlasFps);
			if ( (elem.AtlasBehavior & 8) != 0 ) frame = Math.Min( frame, first + entries * Math.Max( elem.AtlasLoops, 1 ) - 1 );
		}
		frame %= entries;
		float w = 1f / columns, h = 1f / rows;
		float u = frame % columns * w, v = frame / columns % rows * h;
		return new Vector4( u, v, u + w, v + h );
	}
}
