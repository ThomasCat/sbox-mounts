using System;

namespace NS2;

internal sealed class CinematicEmitter
{
	readonly Sprite sprite;
	readonly float emission = 1;
	readonly CinematicChannel originX, originY, originZ;
	readonly Rotation rotation;
	readonly string name;
	readonly Model model;
	readonly Texture normal;
	readonly CinematicValue visibility;
	readonly int capacity, alignment;
	readonly CinematicChannel emissionRate, sizeMin, sizeMax;
	readonly bool additive, continuous, loop;
	readonly float duration, clipDuration, stretch, radius, bounce, friction, maxSpeed;
	readonly Vector3 force;
	readonly CinematicChannel accelerationX, accelerationY, accelerationZ;
	readonly float lifetime, framesPerSecond, minCos;
	readonly int frameCount;
	readonly CinematicChannel playback;
	readonly Vector2 speed, opacity, roll;
	readonly CinematicChannel red, green, blue;
	readonly CinematicChannel sizeScale, opacityScale, rotationScale, velocityX, velocityY, velocityZ;

	internal CinematicEmitter( CinematicNode node, float clipDuration )
	{
		CinematicChannel Channel( string key, int component = 0 ) => new( node.Get( key ), component );
		float Value( string key, int component = 0 ) => Channel( key, component ).At( 0 );
		Vector2 Range( string key ) => new( Value( key ), Value( key, 1 ) );

		this.clipDuration = clipDuration;
		name = node.Get( "Name" ).AsString();
		visibility = node.Get( "Visible" );
		duration = Value( "Emitter Life Span" );
		emissionRate = Channel( "Emission Rate" );
		continuous = node.Get( "Emission Behavior" ).AsInt() == 0;
		loop = node.Get( "Life Span Behavior" ).AsInt() == 0;
		capacity = Math.Max( 1, node.Get( "max_particles" ).AsInt( (int)emissionRate.At( 0 ) ) );
		minCos = MathF.Cos( Value( "Cone Angle" ) );
		originX = Channel( "Origin", 2 );
		originY = Channel( "Origin" );
		originZ = Channel( "Origin", 1 );
		rotation = Rotation.From( new Angles( Value( "Angles", 1 ), Value( "Angles", 2 ), Value( "Angles" ) ) * (180f / MathF.PI) );

		if ( node.Name == "Physics Emitter" )
		{
			model = Model.Load( $"mount://ns2/ns2/{node.Get( "particle_model" ).AsString()}.vmdl" );
			lifetime = Value( "particle_life_span" );
			radius = Value( "particle_radius" ) * MapLoader.Scale;
			bounce = Value( "particle_restitution" );
			friction = Value( "particle_dynamic_friction" );
			maxSpeed = Value( "max_particle_speed" ) * MapLoader.Scale;
			speed = Range( "particle_velocity" ) * MapLoader.Scale;
			force = new Vector3( Value( "particle_force", 2 ), Value( "particle_force" ), Value( "particle_force", 1 ) ) * MapLoader.Scale;
			return;
		}

		var material = $"mount://ns2/ns2/{node.Get( "Particle Material" ).AsString()}.vmat";
		if ( Sandbox.Mounting.Directory.Get( "ns2" )?.GetByPath( material ) is MaterialLoader { ParticleImage: not null } loader )
		{
			emission = loader.ParticleEmission;
			sprite = GameResource.Load<Sprite>( $"{material}/particle.sprite" );
		}
		if ( sprite is null ) normal = Material.Load( material )?.GetTexture( "g_tNormalMap" );
		lifetime = Value( "Particle Life Span" );
		var animation = sprite?.Animations[0];
		frameCount = animation?.Frames[0].Texture.GetSequenceFrameCount( 0 ) ?? 0;
		framesPerSecond = animation?.FrameRate ?? 0;
		playback = Channel( "Texture Animation Scale" );
		alignment = node.Get( "Particle Alignment" ).AsInt();
		additive = node.Get( "blendMode" ).AsInt() == 0;
		stretch = Value( "Particle Motion Stretch" );
		speed = Range( "Particle Velocity" ) * MapLoader.Scale;
		sizeMin = Channel( "Particle Size" );
		sizeMax = Channel( "Particle Size", 1 );
		roll = Range( "Particle Rotation" ) * (180f / MathF.PI);
		opacity = Range( "Particle Opacity" );
		red = Channel( "Particle Color" );
		green = Channel( "Particle Color", 1 );
		blue = Channel( "Particle Color", 2 );
		sizeScale = Channel( "Particle Size Scale" );
		opacityScale = Channel( "Particle Opacity Scale" );
		rotationScale = Channel( "Particle Rotation Scale" );
		accelerationX = Channel( "Particle Force", 2 );
		accelerationY = Channel( "Particle Force" );
		accelerationZ = Channel( "Particle Force", 1 );
		velocityX = Channel( "Particle Velocity Scale", 2 );
		velocityY = Channel( "Particle Velocity Scale" );
		velocityZ = Channel( "Particle Velocity Scale", 1 );
	}

	internal void Play( Vector3 position, Rotation facing, GameObject parent, bool endless = false )
	{
		if ( sprite is null && normal is null && model is null ) return;
		var emitter = new GameObject( false, name ) { NetworkMode = NetworkMode.Never };
		emitter.Parent = parent;
		emitter.WorldPosition = position;
		var direction = facing * rotation;
		var particles = emitter.AddComponent<ParticleEffect>();
		particles.Lifetime = lifetime;
		particles.MaxParticles = capacity;
		Vector3 camera = default;
		Component renderer;
		if ( model is not null )
		{
			particles.Collision = true;
			particles.CollisionRadius = radius;
			particles.Bounce = bounce;
			particles.Friction = friction;
			particles.Force = true;
			particles.ForceDirection = force;
			var models = emitter.AddComponent<ParticleModelRenderer>();
			models.Choices = [model];
			renderer = models;
		}
		else
		{
			particles.OnStep = ( p, fraction ) => Step( p, facing, fraction, camera );
			var sprites = emitter.AddComponent<ParticleSpriteRenderer>();
			sprites.Sprite = sprite;
			particles.SnapToFrame = true;
			sprites.Additive = additive && normal is null;
			sprites.Refraction = normal is not null;
			sprites.NormalTexture = normal;
			sprites.DepthFeather = 0.5f * MapLoader.Scale;
			if ( alignment == 1 )
			{
				// Spark centres the quad on the particle and stretches its local Y axis along velocity.
				sprites.Alignment = ParticleSpriteRenderer.BillboardAlignment.Particle;
				camera = emitter.Scene.Camera?.WorldPosition ?? position;
				particles.OnPreStep += _ => camera = emitter.Scene.Camera?.WorldPosition ?? camera;
			}
			else if ( alignment == 2 )
			{
				sprites.Alignment = ParticleSpriteRenderer.BillboardAlignment.Object;
				emitter.WorldRotation = Rotation.LookAt( Vector3.Up, Vector3.Forward );
			}
			sprites.SortMode = ParticleSpriteRenderer.ParticleSortMode.ByDistance;
			renderer = sprites;
		}
		renderer.Enabled = visibility.IsVisibleAt( 0 );
		if ( !endless || !loop )
			emitter.AddComponent<TemporaryEffect>().DestroyAfterSeconds = (loop ? clipDuration : continuous ? duration : 0) + lifetime;
		emitter.Enabled = true;

		if ( !continuous ) Emit( (int)emissionRate.At( 0 ), 0 );
		if ( !loop && !continuous && !visibility.HasVisibilityKeys ) return;

		float elapsed = 0;
		float remainder = 0;
		particles.OnPreStep += dt =>
		{
			float before = elapsed;
			elapsed += dt;
			if ( endless && parent.IsValid() )
			{
				facing = parent.WorldRotation;
				direction = facing * rotation;
			}
			renderer.Enabled = visibility.IsVisibleAt( elapsed );
			float end = loop ? (endless ? float.PositiveInfinity : clipDuration) : duration;
			if ( before >= end ) return;

			float time = Math.Min( elapsed, end );
			float phase = loop && duration > 0 ? time % duration : time;
			if ( continuous )
			{
				remainder += emissionRate.At( phase ) * (time - before);
				int amount = (int)remainder;
				if ( amount <= 0 ) return;
				remainder -= amount;
				Emit( amount, phase );
			}
			else if ( loop && duration > 0 && phase < time - before )
			{
				Emit( (int)emissionRate.At( phase ), phase );
			}
		};

		void Emit( int amount, float time )
		{
			var offset = new Vector3( originX.At( time ), originY.At( time ), originZ.At( time ) );
			var spawn = emitter.WorldPosition + facing * (offset * MapLoader.Scale);
			var min = sizeMin.At( time ) * MapLoader.Scale;
			var max = sizeMax.At( time ) * MapLoader.Scale;
			int available = Math.Min( amount, capacity - particles.ParticleCount );
			for ( int i = 0; i < available; i++ )
			{
				var p = particles.Emit( spawn );
				if ( model is not null )
				{
					p.Size = Vector3.One;
					p.Velocity = InitialVelocity( p, direction ).ClampLength( maxSpeed );
					continue;
				}
				p.StartScale = MathX.Lerp( min, max, p.Rand( 4 ) );
				p.StartAngles.roll = MathX.Lerp( roll.x, roll.y, p.Rand( 5 ) );

				Step( p, facing, 0, camera );
			}
		}
	}

	Vector3 InitialVelocity( Particle p, Rotation direction )
	{
		float cosine = MathX.Lerp( minCos, 1, p.Rand( 1 ) );
		float radius = MathF.Sqrt( MathF.Max( 0, 1 - cosine * cosine ) );
		float angle = p.Rand( 2 ) * MathF.Tau;
		var velocity = direction * new Vector3( cosine, radius * MathF.Cos( angle ), radius * MathF.Sin( angle ) );
		return velocity * MathX.Lerp( speed.x, speed.y, p.Rand( 3 ) );
	}

	void Step( Particle p, Rotation facing, float fraction, Vector3 camera )
	{
		float age = fraction * lifetime;
		if ( frameCount > 1 )
			p.SequenceTime.y = MathF.Floor( age * playback.At( age ) * framesPerSecond ) / frameCount;
		var accelerationDelta = new Vector3( accelerationX.Integral( age ), accelerationY.Integral( age ), accelerationZ.Integral( age ) ) * MapLoader.Scale;
		var scale = new Vector3( velocityX.At( age ), velocityY.At( age ), velocityZ.At( age ) );
		p.Velocity = (InitialVelocity( p, facing * rotation ) + accelerationDelta) * scale;
		p.Size = p.StartScale * sizeScale.At( age );
		float angle = p.StartAngles.roll * rotationScale.At( age );
		if ( alignment == 1 && !p.Velocity.IsNearlyZero() )
		{
			var up = p.Velocity.Normal;
			var eye = camera - p.Position;
			var normal = eye - up * Vector3.Dot( eye, up );
			if ( !normal.IsNearlyZero() ) p.Angles = (Rotation.LookAt( normal, up ) * Rotation.FromRoll( angle )).Angles();
			p.Size.y *= stretch;
		}
		else p.Angles.roll = angle;
		p.Color = new Color( red.At( age ) * emission, green.At( age ) * emission, blue.At( age ) * emission );
		p.Alpha = Math.Clamp( MathX.Lerp( opacity.x, opacity.y, p.Rand( 6 ) ) * opacityScale.At( age ), 0, 1 );
	}
}
