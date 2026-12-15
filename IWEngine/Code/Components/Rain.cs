namespace IWEngine;

/// <summary>
/// Rain or snow over a level whose effects call for it. The game plays its weather effect around the player; here it
/// falls through a box that stays over the camera. As the game's own drops and flakes do, each one ends on the first
/// thing it meets, so none falls under a roof.
/// </summary>
[Hide]
[Alias( "IW3.Cod4Rain", "Cod4Rain" )]
public sealed class IWRain : Component
{
	/// <summary>The game it is from, by the ident of its mount.</summary>
	[Property, Hide] public string GameIdent { get; set; } = IWGameMount.FirstIdent;
	IWGameMount ContentMount => IWGameMount.Of( GameIdent );

	const float Reach = 700, Height = 500;

	/// <summary>Snowflakes drifting down in place of rain.</summary>
	[Property] public bool Snow { get; set; }
	float Speed => Snow ? 90 : 1400;

	ParticleEffect _effect;

	// What is open to the sky, in squares around the camera: the height of the highest solid thing over each square, found by
	// a ray down from above the level. A drop or flake below that height is under cover and goes.
	const float Cell = 40;
	const int Cells = 46;
	const int RaysAFrame = 160;
	sealed class Cover
	{
		public int X, Y;
		public readonly float[] Height = new float[Cells * Cells];
	}
	readonly Dictionary<(int, int), float> _heights = new();
	// the steps read one while the other is filled in between them
	Cover _cover = new(), _spare = new();
	bool _coverKnown;

	protected override void OnEnabled()
	{
		if ( Application.IsDedicatedServer || _effect.IsValid() ) return;

		var go = new GameObject( GameObject, true, "streaks" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		_effect = go.AddComponent<ParticleEffect>();
		_effect.Lifetime = Height * 1.6f / Speed;
		_effect.ApplyShape = true;
		_effect.ApplyColor = true;
		_effect.ApplyAlpha = true;
		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		renderer.Lighting = false;
		renderer.Shadows = false;
		renderer.CameraFadeNear = 24;
		_effect.OnStep = Sheltered;
		var emitter = go.AddComponent<ParticleBoxEmitter>();
		emitter.Size = new Vector3( Reach * 2, Reach * 2, 16 );
		emitter.Loop = true;
		emitter.Burst = 0;

		if ( Snow )
		{
			// flakes of the level's own snowflake image, a couple of units across, drifting with the wind as they fall
			_effect.MaxParticles = 6000;
			_effect.InitialVelocity = new Vector3( 25, 10, -Speed );
			_effect.InitialScale = new ParticleFloat { Type = ParticleFloat.ValueType.Range, ConstantA = 1.2f, ConstantB = 2.4f };
			_effect.Tint = Color.White;
			_effect.Alpha = 0.7f;
			_effect.ApplyRotation = true;
			_effect.Roll = new ParticleFloat { Type = ParticleFloat.ValueType.Range, ConstantA = 0, ConstantB = 360 };
			emitter.Rate = 6000 / (Height * 1.6f / Speed);
			var flake = ContentMount?.MaterialImage( "cloud_snowflake01" );
			renderer.Sprite = Sprite.FromTexture( flake ?? Texture.White );
			renderer.FaceVelocity = false;
			return;
		}

		_effect.MaxParticles = 2500;
		_effect.InitialVelocity = new Vector3( 120, 40, -Speed );
		// the game's streaks are a unit and a half wide and about 150 long, grey, and barely there
		_effect.InitialScale = new ParticleFloat { Type = ParticleFloat.ValueType.Range, ConstantA = 0.35f, ConstantB = 0.55f };
		_effect.Tint = new Color( 0.75f, 0.75f, 0.75f );
		// the game blends it over stored colour, where so faint a streak lifts the dark far less than it does blended over true
		// brightness here, so it is fainter again
		_effect.Alpha = 0.012f;
		emitter.Rate = 2200;
		renderer.Sprite = Sprite.FromTexture( Texture.White );
		renderer.FaceVelocity = true;
		renderer.VelocityStretch = true;
		renderer.StretchTime = 0.1f;
	}

	protected override void OnDisabled()
	{
		if ( _effect.IsValid() ) _effect.GameObject.Destroy();
		_effect = null;
	}

	protected override void OnPreRender()
	{
		if ( !_effect.IsValid() || !Scene.Camera.IsValid() ) return;
		var camera = Scene.Camera.WorldPosition + Scene.Camera.WorldRotation.Forward.WithZ( 0 ) * Reach * 0.4f;
		_effect.WorldPosition = camera + Vector3.Up * Height;
		UpdateCover( camera );
	}

	// Run for every drop as it moves, off the main thread: it only reads the squares.
	void Sheltered( Particle p, float life )
	{
		var cover = _cover;
		var at = p.Position;
		int x = (int)MathF.Floor( at.x / Cell ) - cover.X, y = (int)MathF.Floor( at.y / Cell ) - cover.Y;
		// outside the squares, or over one not looked at yet, nothing is known to be open
		if ( !_coverKnown || x < 0 || y < 0 || x >= Cells || y >= Cells || at.z < cover.Height[y * Cells + x] ) p.Kill();
	}

	void UpdateCover( Vector3 centre )
	{
		int left = (int)MathF.Floor( centre.x / Cell ) - Cells / 2, bottom = (int)MathF.Floor( centre.y / Cell ) - Cells / 2;
		bool moved = !_coverKnown || left != _cover.X || bottom != _cover.Y;

		// the squares not looked at yet, a few each frame, from the middle outward so the nearest are known first
		int rays = 0;
		float top = centre.z + 4000, floor = centre.z - 4000;
		for ( int ring = 0; ring <= Cells / 2 && rays < RaysAFrame; ring++ )
		{
			for ( int y = Cells / 2 - ring; y <= Cells / 2 + ring && rays < RaysAFrame; y++ )
			{
				if ( y < 0 || y >= Cells ) continue;
				bool edge = y == Cells / 2 - ring || y == Cells / 2 + ring;
				for ( int x = Cells / 2 - ring; x <= Cells / 2 + ring && rays < RaysAFrame; x += edge ? 1 : Math.Max( ring * 2, 1 ) )
				{
					if ( x < 0 || x >= Cells || _heights.ContainsKey( (left + x, bottom + y) ) ) continue;
					var from = new Vector3( (left + x + 0.5f) * Cell, (bottom + y + 0.5f) * Cell, top );
					var hit = Scene.Trace.Ray( from, from.WithZ( floor ) ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "playerclip", "bulletclip", "player", "trigger" ).Run();
					_heights[(left + x, bottom + y)] = hit.Hit ? hit.HitPosition.z : floor;
					rays++;
				}
			}
		}
		if ( !moved && rays == 0 ) return;

		var next = _spare;
		next.X = left;
		next.Y = bottom;
		for ( int y = 0; y < Cells; y++ )
			for ( int x = 0; x < Cells; x++ )
				next.Height[y * Cells + x] = _heights.TryGetValue( (left + x, bottom + y), out float height ) ? height : float.MaxValue;
		_spare = _cover;
		_cover = next;
		_coverKnown = true;
	}
}
