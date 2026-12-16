namespace IWEngine.IW4;

/// <summary>
/// A pane of a level's glass. As in the game it cracks once it has taken a little damage and shatters once it has taken
/// more; a blow or a blast does more to it than a bullet. The host decides what happens to it and tells everyone else.
/// </summary>
[Title( "Modern Warfare 2 Glass" ), Category( "Modern Warfare 2" ), Icon( "window" )]
public sealed class Mw2Glass : Component, Component.IDamageable
{
	/// <summary>The game's glass_damageToWeaken, glass_damageToDestroy and glass_radiusDamageMultiplier.</summary>
	const float CrackDamage = 25, BreakDamage = 100, BlastScale = 4;
	/// <summary>How far behind a pane another still takes the same bullet: the two sheets of a double window.</summary>
	const float NextPane = 24;
	/// <summary>How many units of cracked glass its material covers once (glass_shattered_scale).</summary>
	const float CrackedScale = 48;

	/// <summary>The game's names for the materials of the pane whole and cracked.</summary>
	[Property] public string PaneMaterial { get; set; }
	[Property] public string CrackedMaterial { get; set; }
	[Property] public float HalfThickness { get; set; }
	/// <summary>The corners in order, in the pane's own plane, and the material's coordinates at each.</summary>
	[Property] public List<Vector2> Corners { get; set; }
	[Property] public List<Vector2> TexCoords { get; set; }

	[Sync( SyncFlags.FromHost )] bool Cracked { get; set; }
	float _taken;
	bool _broken, _showsCracked;
	ModelRenderer _renderer;

	protected override void OnStart()
	{
		if ( Mw2Mount.Current is null || Corners is not { Count: >= 3 } || TexCoords?.Count != Corners.Count ) return;

		_renderer = AddComponent<ModelRenderer>();
		_renderer.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		_renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		Show();

		// an outline that is not convex collides as the triangles it is made of
		var builder = Model.Builder.WithName( $"mw2glass/{Id}" ).WithSurface( "glass" );
		float depth = MathF.Max( HalfThickness, 0.25f );
		void Hull( IEnumerable<Vector2> outline ) => builder.AddCollisionHull( outline.SelectMany( c => new[] { new Vector3( c.x, c.y, depth ), new Vector3( c.x, c.y, -depth ) } ).ToList() );
		if ( GlassShape.IsConvex( Corners ) ) Hull( Corners );
		else foreach ( var (a, b, c) in GlassShape.Triangles( Corners ) ) Hull( [Corners[a], Corners[b], Corners[c]] );

		var collider = AddComponent<ModelCollider>();
		collider.Model = builder.Create();
		collider.Static = true;
		collider.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
	}

	void Show()
	{
		_showsCracked = Cracked;
		_renderer.Model = GlassShape.Build( Corners, Cracked ? Corners.Select( c => c / CrackedScale ).ToList() : TexCoords, HalfThickness, Mw2Mount.Current.LoadMaterial( Cracked ? CrackedMaterial : PaneMaterial ) );
	}

	protected override void OnUpdate()
	{
		if ( Cracked != _showsCracked && _renderer.IsValid() ) Show();
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _broken || damage.Damage <= 0 ) return;
		bool blast = damage.Tags.Has( "explosion" ) || damage.Tags.Has( "blast" );
		_taken += damage.Tags.Has( "melee" ) ? BreakDamage : damage.Damage * (blast ? BlastScale : 1);
		if ( !blast ) GoThrough( damage );

		if ( _taken >= BreakDamage )
		{
			_broken = true;
			var at = blast || damage.Position == default ? WorldPosition : damage.Position;
			var way = (at - damage.Origin).Normal;
			if ( way.IsNearZeroLength ) way = WorldRotation.Up;
			Shatter( at, way, blast );
			GameObject.Destroy();
		}
		else if ( _taken >= CrackDamage && !Cracked )
		{
			Cracked = true;
			PlayAlias( "glass_pane_shatter", damage.Position == default ? WorldPosition : damage.Position );
		}
	}

	/// <summary>
	/// Bullets go through glass. Without this the far sheet of a double window could only be broken from its own side for as
	/// long as the near one stood.
	/// </summary>
	void GoThrough( in DamageInfo damage )
	{
		if ( damage.Position == default ) return;
		var way = (damage.Position - damage.Origin).Normal;
		if ( way.IsNearZeroLength ) return;
		var next = Scene.Trace.Ray( damage.Position, damage.Position + way * NextPane ).WithoutTags( "trigger", "playerclip", "player", "playercontroller" ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( !next.Hit || next.GameObject?.GetComponent<Mw2Glass>() is not { } pane ) return;
		var on = new DamageInfo { Damage = damage.Damage, Attacker = damage.Attacker, Weapon = damage.Weapon, Origin = damage.Origin, Position = next.EndPosition };
		foreach ( var tag in damage.Tags ) on.Tags.Add( tag );
		pane.OnDamage( on );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayAlias( string alias, Vector3 at )
	{
		Mw2Mount.Current?.PlaySound( alias, at );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Shatter( Vector3 at, Vector3 way, bool blast )
	{
		if ( Application.IsDedicatedServer || Mw2Mount.Current is not { } mount || Corners is not { Count: >= 3 } ) return;
		mount.PlaySound( blast ? "glass_pane_blowout" : "glass_pane_breakout", at );

		// it bursts out of the side away from what broke it
		var normal = WorldRotation.Up;
		if ( normal.Dot( way ) < 0 ) normal = -normal;
		Burst( at, normal );

		var go = Scene.CreateObject( true );
		go.Name = "glass shards";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.AddComponent<Mw2GlassShards>().Scatter( Corners, WorldTransform, HalfThickness, mount.LoadMaterial( CrackedMaterial ), CrackedScale, at, normal, blast );
	}

	/// <summary>The game's burst of dust and splinters, over every 64 units of the pane or the 32 of a small one, a few at most.</summary>
	void Burst( Vector3 at, Vector3 normal )
	{
		const int most = 6;
		var low = new Vector2( Corners.Min( c => c.x ), Corners.Min( c => c.y ) );
		var size = new Vector2( Corners.Max( c => c.x ), Corners.Max( c => c.y ) ) - low;
		int cell = MathF.Min( size.x, size.y ) < 48 ? 32 : 64;
		int across = Math.Max( 1, (int)MathF.Round( size.x / cell ) ), along = Math.Max( 1, (int)MathF.Round( size.y / cell ) );
		var centres = new List<Vector3>();
		for ( int x = 0; x < across; x++ )
			for ( int y = 0; y < along; y++ )
				centres.Add( WorldTransform.PointToWorld( new Vector3( low.x + size.x * (x + 0.5f) / across, low.y + size.y * (y + 0.5f) / along, 0 ) ) );
		foreach ( var centre in centres.OrderBy( c => c.DistanceSquared( at ) ).Take( most ) )
			IWFx.Play( Scene, Mw2Mount.Current, $"code/glass_shatter_{cell}x{cell}", new Transform( centre, Rotation.LookAt( normal ) ) );
	}
}

/// <summary>The pieces of a pane that has shattered: they fly, fall, and lie about for a few seconds.</summary>
[Hide]
public sealed class Mw2GlassShards : Component
{
	/// <summary>The largest a piece is, in square units, and the most pieces a pane makes: larger panes make larger ones.</summary>
	const float LargestShard = 300;
	const int MostShards = 48;
	/// <summary>The game's glass_fall_gravity, and the speeds of glass_linear_vel.</summary>
	const float Gravity = 800, Slowest = 200, Fastest = 400;

	sealed class Shard
	{
		public GameObject Object;
		public Vector3 Velocity, Axis;
		public float Spin;
		public bool Resting;
	}

	readonly List<Shard> _shards = [];
	TimeUntil _gone;

	internal void Scatter( List<Vector2> corners, Transform pane, float halfThickness, Material material, float scale, Vector3 at, Vector3 normal, bool blast )
	{
		_gone = 5;
		var pieces = GlassShape.Triangles( corners ).Select( t => new List<Vector2> { corners[t.A], corners[t.B], corners[t.C] } ).ToList();
		if ( GlassShape.IsConvex( corners ) ) pieces = [corners.ToList()];
		float largest = MathF.Max( LargestShard, pieces.Sum( GlassShape.Area ) / MostShards * 1.5f );

		for ( int i = 0; i < pieces.Count; i++ )
		{
			// what is too large is cut in two, over and over
			while ( pieces.Count < MostShards * 2 && GlassShape.Area( pieces[i] ) > largest && GlassShape.Cut( pieces[i], out var one, out var other ) )
			{
				pieces[i] = one;
				pieces.Add( other );
			}

			var piece = pieces[i];
			if ( piece.Count < 3 || GlassShape.Area( piece ) < 1 ) continue;
			var centre = piece.Aggregate( Vector2.Zero, ( sum, c ) => sum + c ) / piece.Count;
			var go = new GameObject( GameObject, true, "shard" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.WorldPosition = pane.PointToWorld( new Vector3( centre.x, centre.y, 0 ) );
			go.WorldRotation = pane.Rotation;
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = GlassShape.Build( piece.Select( c => c - centre ).ToList(), piece.Select( c => c / scale ).ToList(), halfThickness, material );
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;

			// the nearer a piece is to the blow the harder it is thrown; the rest little more than drops
			float share = blast ? 1 : Math.Clamp( 1 - go.WorldPosition.Distance( at ) / 96, 0.08f, 1 );
			_shards.Add( new Shard
			{
				Object = go,
				Velocity = (normal + Vector3.Random * 0.35f) * Game.Random.Float( Slowest, Fastest ) * share,
				Axis = Vector3.Random.Normal,
				Spin = Game.Random.Float( 40, 360 ) * (0.3f + share),
			} );
		}
	}

	protected override void OnUpdate()
	{
		if ( _gone ) { GameObject.Destroy(); return; }
		float dt = MathF.Min( Time.Delta, 0.05f );
		foreach ( var shard in _shards )
		{
			if ( shard.Resting || !shard.Object.IsValid() ) continue;
			shard.Velocity += Vector3.Down * Gravity * dt;
			var from = shard.Object.WorldPosition;
			var to = from + shard.Velocity * dt;
			var hit = Scene.Trace.Ray( from, to ).WithoutTags( "player", "trigger", "debris", "playerclip" ).Run();
			if ( hit.Hit && !hit.StartedSolid )
			{
				to = hit.HitPosition + hit.Normal * 0.3f;
				if ( hit.Normal.z > 0.7f )
				{
					// on the ground it lies flat
					shard.Resting = true;
					shard.Object.WorldRotation = Rotation.LookAt( hit.Normal ) * Rotation.FromPitch( 90 ) * Rotation.FromYaw( Game.Random.Float( 0, 360 ) );
				}
				else shard.Velocity = Vector3.Reflect( shard.Velocity, hit.Normal ) * 0.2f;
			}
			else shard.Object.WorldRotation = Rotation.FromAxis( shard.Axis, shard.Spin * dt ) * shard.Object.WorldRotation;
			shard.Object.WorldPosition = to;
		}
	}
}

/// <summary>Flat pieces of glass: measuring them, cutting them up and building them.</summary>
static class GlassShape
{
	static float Cross( Vector2 a, Vector2 b, Vector2 c ) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

	static float SignedArea( IReadOnlyList<Vector2> corners )
	{
		float sum = 0;
		for ( int i = 0; i < corners.Count; i++ )
		{
			var (a, b) = (corners[i], corners[(i + 1) % corners.Count]);
			sum += a.x * b.y - b.x * a.y;
		}
		return sum * 0.5f;
	}

	public static float Area( IReadOnlyList<Vector2> corners ) => MathF.Abs( SignedArea( corners ) );

	public static bool IsConvex( IReadOnlyList<Vector2> corners )
	{
		bool left = false, right = false;
		for ( int i = 0; i < corners.Count; i++ )
		{
			float turn = Cross( corners[i], corners[(i + 1) % corners.Count], corners[(i + 2) % corners.Count] );
			left |= turn > 0.01f;
			right |= turn < -0.01f;
		}
		return !(left && right);
	}

	/// <summary>The triangles of an outline, each winding the positive way round, by cutting off its corners one at a time.</summary>
	public static List<(int A, int B, int C)> Triangles( IReadOnlyList<Vector2> corners )
	{
		var left = Enumerable.Range( 0, corners.Count ).ToList();
		if ( SignedArea( corners ) < 0 ) left.Reverse();
		var result = new List<(int, int, int)>();
		while ( left.Count >= 3 )
		{
			bool cut = false;
			for ( int i = 0; i < left.Count && !cut; i++ )
			{
				int a = left[(i + left.Count - 1) % left.Count], b = left[i], c = left[(i + 1) % left.Count];
				if ( Cross( corners[a], corners[b], corners[c] ) <= 0 ) continue;
				if ( left.Any( p => p != a && p != b && p != c && Cross( corners[a], corners[b], corners[p] ) > 0 && Cross( corners[b], corners[c], corners[p] ) > 0 && Cross( corners[c], corners[a], corners[p] ) > 0 ) ) continue;
				result.Add( (a, b, c) );
				left.RemoveAt( i );
				cut = true;
			}
			// what is left has no area
			if ( !cut ) break;
		}
		return result;
	}

	/// <summary>Cuts a convex piece in two, roughly across its longer way, at an angle of chance. False if it would not cut.</summary>
	public static bool Cut( List<Vector2> piece, out List<Vector2> one, out List<Vector2> other )
	{
		var centre = piece.Aggregate( Vector2.Zero, ( sum, c ) => sum + c ) / piece.Count;
		var far = piece.MaxBy( c => (c - centre).LengthSquared ) - centre;
		// the cut's own normal lies near the long way
		float angle = MathF.Atan2( far.y, far.x ) + Game.Random.Float( -0.6f, 0.6f );
		var normal = new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) );
		centre += far * Game.Random.Float( -0.25f, 0.25f );

		(one, other) = ([], []);
		for ( int i = 0; i < piece.Count; i++ )
		{
			var (a, b) = (piece[i], piece[(i + 1) % piece.Count]);
			float da = (a.x - centre.x) * normal.x + (a.y - centre.y) * normal.y, db = (b.x - centre.x) * normal.x + (b.y - centre.y) * normal.y;
			(da >= 0 ? one : other).Add( a );
			if ( da >= 0 == db >= 0 ) continue;
			var between = a + (b - a) * (da / (da - db));
			one.Add( between );
			other.Add( between );
		}
		return one.Count >= 3 && other.Count >= 3;
	}

	/// <summary>A piece as a model with a face to either side.</summary>
	public static Model Build( IReadOnlyList<Vector2> corners, IReadOnlyList<Vector2> texCoords, float halfThickness, Material material )
	{
		var triangles = Triangles( corners );
		if ( triangles.Count == 0 ) return null;

		// the way across the piece that the material's first coordinate rises, and whether its second rises to the left of it
		var along = Vector2.Zero;
		float turned = 0;
		foreach ( var (a, b, c) in triangles )
		{
			var (e, f) = (corners[b] - corners[a], corners[c] - corners[a]);
			var (s, t) = (texCoords[b] - texCoords[a], texCoords[c] - texCoords[a]);
			along += e * t.y - f * s.y;
			turned += s.x * t.y - t.x * s.y;
		}
		if ( turned < 0 ) along = -along;
		var tangent = new Vector3( along.x, along.y, 0 ).Normal;
		if ( tangent.IsNearZeroLength ) tangent = Vector3.Forward;

		var vertices = new List<IwVertex>();
		var indices = new List<int>();
		foreach ( int side in (int[])[1, -1] )
		{
			int first = vertices.Count;
			for ( int i = 0; i < corners.Count; i++ )
				vertices.Add( new IwVertex
				{
					Position = new Vector3( corners[i].x, corners[i].y, halfThickness * side ),
					Normal = Vector3.Up * side,
					Tangent = new Vector4( tangent, turned < 0 ? -side : side ),
					TexCoord = texCoords[i],
					Color = new Color32( 255, 255, 255, 255 ),
				} );
			foreach ( var (a, b, c) in triangles )
			{
				indices.Add( first + a );
				indices.Add( first + (side > 0 ? b : c) );
				indices.Add( first + (side > 0 ? c : b) );
			}
		}

		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( vertices.Count, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		mesh.Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
		return Model.Builder.AddMesh( mesh ).Create();
	}
}
