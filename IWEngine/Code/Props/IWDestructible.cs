using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// One of the game's destructibles, a vehicle or a piece of street furniture, worked as its script works them. It is a
/// list of parts, the first being the object itself, and each part goes through states: when the health of a part's state is gone the part moves
/// to its next state, and what the state it left names happens (smoke from the bonnet, a window shattering, the
/// explosion). A shot damages the part whose bone it lands on, and a blast every part by how near it is.
/// <para>
/// They are one model whose parts are bones, hidden and shown as they change, but for those of Call of Duty 4's campaign,
/// which are a body with each part a model of its own fixed to one of the body's bones.
/// </para>
/// <para>
/// The host works all of this. Everyone else is given how the vehicle looks now, and is told as a part leaves a state, to
/// play what comes with it.
/// </para>
/// </summary>
[Title( "Call of Duty Destructible" ), Category( "Call of Duty" ), Icon( "car_crash" )]
[Alias( "IW3.Cod4Destructible", "Cod4Destructible" )]
public sealed class IWDestructible : Component, Component.IDamageable
{
	/// <summary>The game it is from, by the ident of its mount.</summary>
	[Property, Hide] public string GameIdent { get; set; } = IWGameMount.FirstIdent;
	IWGameMount ContentMount => IWGameMount.Of( GameIdent );

	/// <summary>The name the game's script knows the destructible by.</summary>
	[Property] public string TypeName { get; set; }
	/// <summary>The model it starts as, unbroken.</summary>
	[Property] public string ModelName { get; set; }
	/// <summary>Whether it is the multiplayer game's, declared in that game's script.</summary>
	[Property] public bool Multiplayer { get; set; }
	/// <summary>Collides as solid shapes so that physics can move it, rather than as the triangles the game traces.</summary>
	[Property] public bool Movable { get; set; }

	/// <summary>The most pieces thrown off destructibles that lie about at once, as in the game.</summary>
	const int PieceLimit = 25;
	/// <summary>How much more a blast does them than it would a person, where one does not say itself.</summary>
	const float BlastScale = 13, FirstBlastScale = 2.75f;
	/// <summary>Whether its parts are models of their own fixed to a body.</summary>
	bool Attaches => _type.First && !Multiplayer;
	/// <summary>The pieces lying about in each scene, which go with the scene.</summary>
	static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Scene, List<GameObject>> Pieces = new();

	sealed class Part
	{
		public List<DestructibleState> States;
		public int State;
		public float? Health;
		/// <summary>For the campaign's vehicles, the part's own model on the body.</summary>
		public GameObject Attached;
		/// <summary>Thrown off the vehicle.</summary>
		public bool Gone;
		public List<(string Name, string Tag, float Rate)> LoopFx = [];
		public List<TimeUntil> NextLoopFx = [];
		public float DrainAmount, DrainInterval;
		public TimeUntil NextDrain;
		public bool Draining;
		public List<(string Alias, string Tag, SoundHandle Handle)> LoopSounds = [];
		public DestructibleState Now => State < States.Count ? States[State] : null;
	}

	/// <summary>Where shots land: a bone's triangles in the vehicle's space, and the object that collides for them.</summary>
	sealed class Zone
	{
		public string Tag;
		public List<Vector3> Triangles;
		public BBox Bounds;
		public ModelCollider Collider;
		/// <summary>The part it came with, for the campaign's vehicles.</summary>
		public Part Owner;
	}

	IWGameMount _mount;
	DestructibleType _type;
	SkinnedModelRenderer _renderer;
	ModelShape _shape;
	string _model;
	readonly List<Part> _parts = [];
	readonly List<Zone> _zones = [];
	readonly HashSet<string> _hidden = new( StringComparer.OrdinalIgnoreCase );
	readonly List<Model> _models = [];
	bool _exploded, _stopped, _changed = true;
	GameObject _attacker;
	/// <summary>How it looks: its model, the bones hidden, and each part's state and whether it is gone.</summary>
	[Sync( SyncFlags.FromHost )] string Look { get; set; }
	string _look;

	// the explosion comes in steps a moment apart, as the script waits between them
	int _explodeStep;
	TimeUntil _explodeNext;
	int _explodePart;
	DestructibleState _explosion;
	Vector3 _explosionOrigin;
	// damage a part hands on to the whole object, or the object to a part, arrives the frame after
	readonly List<(float Damage, string Tag, Vector3 Point, GameObject Attacker, string Cause)> _passedOn = [];

	public float Health => _parts.Count > 0 ? MathF.Max( _parts[0].Health ?? 0, 0 ) : 0;
	public float MaxHealth => _type?.Parts[0][0].Health ?? 0;

	/// <summary>Whether it has been hit hard enough to have changed.</summary>
	internal bool Damaged => _parts.Count > 0 && _parts[0].State > 0;

	protected override void OnStart()
	{
		_mount = ContentMount;
		_type = _mount?.GetDestructible( TypeName, Multiplayer );
		if ( _type is null ) return;

		foreach ( var states in _type.Parts ) _parts.Add( new Part { States = states, Health = states[0].Health } );
		_renderer = GetOrAddComponent<SkinnedModelRenderer>();
		_renderer.CreateBoneObjects = true;
		SetModel( ModelName ?? _type.BaseModel );
		if ( _shape is null ) { _type = null; return; }

		for ( int i = 1; i < _parts.Count; i++ )
		{
			var part = _parts[i];
			var first = part.States[0];
			if ( !Attaches )
			{
				// the later states of a part are bones of their own, hidden until the part reaches them
				foreach ( var state in part.States.Skip( 1 ) )
					if ( state.Tag is not null && state.Tag != first.Tag ) Hide( state.Tag );
			}
			else Attach( part, first );
		}
		BuildZones();
	}

	protected override void OnDestroy()
	{
		foreach ( var part in _parts ) StopLoopSounds( part );
		_models.Clear();
	}

	// ---- how it looks ------------------------------------------------------------------------

	/// <summary>On the host: tells everyone how it looks now.</summary>
	void ShareLook()
	{
		var look = $"{_model}|{string.Join( ' ', _hidden )}|{string.Join( ' ', _parts.Select( p => p.Gone ? -1 - p.State : p.State ) )}";
		if ( look != Look ) Look = look;
	}

	/// <summary>Away from the host: takes on the look it has there.</summary>
	void TakeLook()
	{
		if ( Look is null || Look == _look ) return;
		bool first = _look is null;
		_look = Look;
		var fields = Look.Split( '|' );
		if ( fields.Length != 3 ) return;

		bool rebuild = fields[0] != _model;
		if ( rebuild ) SetModel( fields[0] );

		var hidden = fields[1].Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		foreach ( var tag in _hidden.Except( hidden, StringComparer.OrdinalIgnoreCase ).ToArray() ) Show( tag );
		foreach ( var tag in hidden ) if ( !_hidden.Contains( tag ) ) Hide( tag );

		var states = fields[2].Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		for ( int i = 0; i < _parts.Count && i < states.Length; i++ )
		{
			if ( !int.TryParse( states[i], out int state ) ) continue;
			var part = _parts[i];
			bool gone = state < 0;
			if ( gone ) state = -1 - state;
			if ( state == part.State && gone == part.Gone ) continue;
			(part.State, part.Gone) = (state, gone);
			if ( Attaches && i > 0 )
			{
				Attach( part, part.States[Math.Clamp( state, 0, part.States.Count - 1 )] );
				rebuild = true;
			}
			// joined with it already alight: take up what still goes on from the states it has been through
			if ( first ) for ( int s = 0; s < Math.Min( state, part.States.Count ); s++ ) BeginLoops( part, part.States[s], null );
		}
		if ( rebuild ) BuildZones();
	}

	/// <summary>Starts the smoke and the sounds that go on after a part has left a state, ending those it had.</summary>
	void BeginLoops( Part part, DestructibleState left, string cause )
	{
		StopLoopSounds( part );
		if ( left.LoopFx.Count > 0 || _type.First && left.Fx.Count > 0 )
		{
			part.LoopFx = left.LoopFx;
			part.NextLoopFx = left.LoopFx.Select( _ => (TimeUntil)0 ).ToList();
		}
		foreach ( var (alias, why) in left.LoopSounds )
			if ( why is null || why == cause ) part.LoopSounds.Add( (alias, left.Tag, _mount.PlaySound( alias, BoneWorld( left.Tag ).Position )) );
	}

	/// <summary>What is seen and heard as a part leaves a state, for everyone.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayLeave( int index, int state, string cause, bool silent )
	{
		if ( _type is null || index < 0 || index >= _parts.Count || state < 0 || state >= _parts[index].States.Count ) return;
		var part = _parts[index];
		var left = part.States[state];
		foreach ( var (name, tag, useTagAngles, why) in left.Fx )
		{
			if ( why is not null && why != cause ) continue;
			var at = BoneWorld( tag );
			IWFx.Play( Scene, _mount, name, useTagAngles ? at : new Transform( at.Position, Rotation.LookAt( Vector3.Up ) ) );
		}
		if ( !silent )
		{
			foreach ( var (alias, why) in left.Sounds )
				if ( why is null || why == cause ) _mount.PlaySound( alias, BoneWorld( left.Tag ).Position );
		}
		BeginLoops( part, left, cause );
	}

	void SetModel( string name )
	{
		if ( _mount.LoadModel( name ) is not { } model ) return;
		_model = name;
		_shape = _mount.GetShape( name );
		_renderer.Model = model;
		// the new model's bones start afresh, so what was hidden is hidden again
		foreach ( var tag in _hidden.ToArray() ) Hide( tag );
	}

	IEnumerable<string> Descendants( string bone )
	{
		foreach ( var (child, parent) in _shape.Parents )
		{
			if ( !parent.Equals( bone, StringComparison.OrdinalIgnoreCase ) ) continue;
			yield return child;
			foreach ( var below in Descendants( child ) ) yield return below;
		}
	}

	/// <summary>Hides a bone and what hangs from it by shrinking it to nothing, as the game does.</summary>
	void Hide( string tag )
	{
		if ( tag is null ) return;
		_hidden.Add( tag );
		if ( _renderer.GetBoneObject( tag ) is not { } bone ) return;
		bone.Flags |= GameObjectFlags.ProceduralBone;
		bone.LocalScale = 0.0001f;
		foreach ( var child in Descendants( tag ) )
			if ( _renderer.GetBoneObject( child ) is { } below ) below.Flags |= GameObjectFlags.ProceduralBone;
		UpdateZones();
	}

	void Show( string tag )
	{
		if ( tag is null || !_hidden.Remove( tag ) ) return;
		if ( _renderer.GetBoneObject( tag ) is { } bone ) bone.LocalScale = 1;
		UpdateZones();
	}

	bool IsHidden( string bone )
	{
		for ( int guard = 0; bone is not null && guard < 64; guard++ )
		{
			if ( _hidden.Contains( bone ) ) return true;
			bone = _shape.Parents.GetValueOrDefault( bone );
		}
		return false;
	}

	/// <summary>Where a bone is, in the vehicle's own space.</summary>
	Transform BoneLocal( string tag ) => tag is not null && _shape.Bones.TryGetValue( tag, out var pose ) ? pose : global::Transform.Zero;

	Transform BoneWorld( string tag ) => WorldTransform.ToWorld( BoneLocal( tag ) );

	/// <summary>Fixes a campaign vehicle's part to the body: the part's model on the bone the state names.</summary>
	void Attach( Part part, DestructibleState state )
	{
		part.Attached?.Destroy();
		part.Attached = null;
		if ( part.Gone || state?.Model is null || state.Tag is null || _mount.LoadModel( state.Model ) is not { } model ) return;
		var go = new GameObject( GameObject, true, state.Tag );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.LocalTransform = BoneLocal( state.Tag );
		go.AddComponent<ModelRenderer>().Model = model;
		part.Attached = go;
	}

	// ---- where shots land ---------------------------------------------------------------------

	void BuildZones()
	{
		foreach ( var zone in _zones ) zone.Collider?.Destroy();
		_zones.Clear();
		_models.Clear();
		if ( _shape is null ) return;

		foreach ( var hit in _shape.Zones )
			AddZone( hit.Bone, hit.Triangles, hit.Surface, null );

		// the campaign's parts bring their own triangles, moved to where the part sits
		if ( Attaches )
		{
			foreach ( var part in _parts.Skip( 1 ) )
			{
				if ( part.Gone || part.Now is not { Model: not null, Tag: not null } state ) continue;
				var pose = BoneLocal( state.Tag );
				foreach ( var hit in _mount.GetShape( state.Model ).Zones )
					AddZone( state.Tag, hit.Triangles.Select( p => pose.PointToWorld( p ) ).ToList(), hit.Surface, part );
			}
		}
		UpdateZones();
	}

	void AddZone( string tag, List<Vector3> triangles, string surface, Part owner )
	{
		if ( triangles.Count < 3 ) return;
		var zone = new Zone { Tag = tag, Triangles = triangles, Bounds = BBox.FromPoints( triangles ).Grow( 1 ), Owner = owner };

		var builder = Model.Builder.WithName( $"{_mount.Ident}destructible/{TypeName}/{_model}/{tag}/{_zones.Count}" ).WithSurface( surface );
		if ( Movable ) builder.AddCollisionHull( ModelBuild.HullPoints( triangles ) );
		else builder.AddCollisionMesh( triangles, Enumerable.Range( 0, triangles.Count ).ToList() );
		var model = builder.Create();
		_models.Add( model );

		// on the vehicle itself and not an object of its own: a shot is reported to the host by the object it hit, which has
		// to be one that the host knows too
		var collider = zone.Collider = AddComponent<ModelCollider>();
		collider.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		collider.Model = model;
		collider.Static = !Movable;
		_zones.Add( zone );
	}

	void UpdateZones()
	{
		foreach ( var zone in _zones )
			if ( zone.Collider.IsValid() ) zone.Collider.Enabled = zone.Owner is { Gone: true } ? false : zone.Owner is not null || !IsHidden( zone.Tag );
	}

	/// <summary>The bone a shot along a line lands on first, or null when it lands on none.</summary>
	string ZoneAlong( Vector3 from, Vector3 to )
	{
		var start = WorldTransform.PointToLocal( from );
		var direction = WorldTransform.PointToLocal( to ) - start;
		if ( direction.Length < 0.01f ) return null;
		direction = direction.Normal;
		var ray = new Ray( start, direction );

		float best = float.MaxValue;
		string tag = null;
		foreach ( var zone in _zones )
		{
			if ( !zone.Collider.IsValid() || !zone.Collider.Enabled ) continue;
			// tracing a box from within it finds nothing, and the line begins within that of a sloping window
			if ( !zone.Bounds.Contains( start ) && !zone.Bounds.Trace( ray, 100000, out _ ) ) continue;
			var t = zone.Triangles;
			for ( int i = 0; i + 2 < t.Count; i += 3 )
			{
				// where the line crosses the triangle's plane, and whether that is within its three edges
				var edge1 = t[i + 1] - t[i];
				var edge2 = t[i + 2] - t[i];
				var p = Vector3.Cross( direction, edge2 );
				float det = edge1.Dot( p );
				if ( MathF.Abs( det ) < 1e-6f ) continue;
				var s = start - t[i];
				float u = s.Dot( p ) / det;
				if ( u < 0 || u > 1 ) continue;
				var q = Vector3.Cross( s, edge1 );
				float v = direction.Dot( q ) / det;
				if ( v < 0 || u + v > 1 ) continue;
				float distance = edge2.Dot( q ) / det;
				if ( distance > 0 && distance < best ) (best, tag) = (distance, zone.Tag);
			}
		}
		return tag;
	}

	// ---- damage ------------------------------------------------------------------------------

	static string Cause( DamageInfo damage )
	{
		if ( damage.Tags.Has( "explosion" ) || damage.Tags.Has( "blast" ) ) return "splash";
		if ( damage.Tags.Has( "melee" ) ) return "melee";
		if ( damage.Tags.Has( "impact" ) || damage.Tags.Has( "physics" ) || damage.Tags.Has( "crush" ) ) return "impact";
		if ( damage.Tags.Has( "bullet" ) || damage.Tags.Has( "buckshot" ) ) return "bullet";
		return "unknown";
	}

	/// <summary>The least a bullet does to a vehicle: what one from the game's own rifles does.</summary>
	const float LeastBullet = 30;

	// vehicles have health to suit the game's weapons, and a bullet from most others does less than half what one of its
	// does. Each pellet of a shot is counted here, before they are added together
	bool IDamageable.OnTraceAttack( in DamageInfo hit )
	{
		bool bullet = hit.Tags.Has( "bullet" ) || hit.Tags.Has( "buckshot" );
		if ( bullet && hit.Damage > 0 && !(hit.Weapon.IsValid() && hit.Weapon.GetComponent<IWWeapon>().IsValid()) ) hit.Damage = MathF.Max( hit.Damage, LeastBullet );
		return false;
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _type is null || _stopped || damage.Damage <= 0 ) return;
		if ( damage.Attacker.IsValid() ) _attacker = damage.Attacker;

		var cause = Cause( damage );
		if ( cause == "splash" )
		{
			// a blast counts for more against an object than it does against a person, by the object's own measure
			float scale = _type.Parts[0][0].SplashScale ?? (_type.First ? FirstBlastScale : BlastScale);
			Splash( MathF.Floor( damage.Damage * scale ), damage.Origin, damage.Attacker );
			return;
		}

		// the shot carries on along its line into the vehicle; the bone it meets first is the part that is hit
		var along = (damage.Position - damage.Origin).Normal;
		var tag = ZoneAlong( damage.Position - along * 8, damage.Position + along * 64 );
		if ( tag is not null && ((string[])["tag_body", "body_animate_jnt", _type.BaseTag]).Contains( tag, StringComparer.OrdinalIgnoreCase ) ) tag = null;
		Hit( MathF.Floor( damage.Damage ), tag, tag is null, damage.Position, damage.Attacker, cause );
	}

	/// <summary>A blast damages each part by how far it is from the blast, less for each part further than the nearest.</summary>
	void Splash( float damage, Vector3 point, GameObject attacker )
	{
		if ( damage <= 0 || _exploded ) return;
		var hits = new List<(string Tag, bool Whole, float Distance)>();
		for ( int i = 0; i < _parts.Count; i++ )
		{
			if ( !_type.First )
			{
				if ( i == 0 ) hits.Add( (null, true, point.Distance( WorldTransform.PointToWorld( _shape.Zones.Count > 0 ? _shape.Zones[0].Bounds.Center : 0 ) )) );
				else if ( !_parts[i].Gone && _parts[i].Now?.Tag is { } tag ) hits.Add( (tag, false, point.Distance( BoneWorld( tag ).Position )) );
				continue;
			}
			foreach ( var state in _parts[i].States )
			{
				// the first game's script goes through every state that has a model, so the vehicle itself is hit once for each of its
				// states that looks as it does now, and a part once for the state it is in
				if ( i == 0 ) { if ( (state.Model ?? ModelName) == _model ) hits.Add( (null, true, point.Distance( WorldPosition )) ); }
				else if ( state.Model is not null ) hits.Add( (state.Tag, false, point.Distance( BoneWorld( state.Tag ).Position )) );
			}
		}
		if ( hits.Count == 0 ) return;

		float nearest = hits.Min( h => h.Distance );
		foreach ( var (hit, whole, distance) in hits )
		{
			float amount = damage - (distance * 1.4f - nearest);
			if ( amount <= 0 || _exploded ) continue;
			Hit( amount, hit, whole, point, attacker, "splash" );
		}
	}

	int PartFor( string tag, bool whole )
	{
		if ( whole ) return 0;
		for ( int i = 1; i < _parts.Count; i++ )
			if ( !_parts[i].Gone && _parts[i].Now is { Tag: not null } state && (state.Model is not null || !_type.First) && state.Tag.Equals( tag, StringComparison.OrdinalIgnoreCase ) ) return i;
		return -1;
	}

	/// <summary>
	/// Takes damage off a part, moving it on through its states for as long as the damage outlasts each state's health.
	/// </summary>
	void Hit( float damage, string tag, bool whole, Vector3 point, GameObject attacker, string cause )
	{
		int index = PartFor( tag, whole );
		if ( index < 0 || _stopped ) return;
		var part = _parts[index];
		bool renew = false;

		for ( int guard = 0; guard < 32; guard++ )
		{
			var state = part.Now;
			if ( state is null ) break;

			// a hit on a part can count against the whole object too, and one on the object against its parts
			if ( guard == 0 && cause != "splash" && !_exploded )
			{
				if ( part.States[0].AlsoDamageParent is { } share ) _passedOn.Add( (MathF.Floor( damage * share ), null, point, attacker, cause) );
				if ( index == 0 )
					foreach ( var other in _parts )
						if ( other.States[0] is { ReceiveFromParent: { } taken, Tag: { } to } ) _passedOn.Add( (MathF.Floor( damage * taken ), to, point, attacker, cause) );
			}

			if ( state.Health is null || part.Health is null ) break;
			if ( renew ) part.Health = state.Health;
			renew = false;

			bool harms = !(state.DamageCause == "no_melee" && cause is "melee" or "impact");
			if ( harms ) part.Health -= cause is "melee" or "impact" ? 100000 : damage;
			if ( part.Health > 0 ) return;

			// what is left of the damage carries into the next state
			damage = MathF.Floor( MathF.Abs( part.Health.Value ) );
			part.State++;
			_changed = true;
			Leave( index, state, point, attacker, cause );
			if ( part.Gone ) return;
			renew = true;
		}
	}

	/// <summary>A part has left a state: it takes on the look of the next, and what the state it left names happens.</summary>
	void Leave( int index, DestructibleState left, Vector3 point, GameObject attacker, string cause )
	{
		var part = _parts[index];

		if ( part.Now is { } next )
		{
			if ( index == 0 ) { if ( next.Model is not null && next.Model != _model ) { SetModel( next.Model ); BuildZones(); } }
			else if ( !Attaches )
			{
				Hide( left.Tag );
				if ( next.Tag is not null && (next.Model is not null || !_type.First) ) Show( next.Tag );
			}
			else
			{
				Attach( part, next );
				BuildZones();
			}
		}

		PlayLeave( index, part.States.IndexOf( left ), cause, _exploded );

		// a fire goes on eating at the part through the states after the one that lit it, until another drain takes over
		if ( left.DrainAmount > 0 )
		{
			part.Draining = true;
			(part.DrainAmount, part.DrainInterval) = (left.DrainAmount, MathF.Max( left.DrainInterval, 0.05f ));
			part.NextDrain = part.DrainInterval;
		}

		if ( left.Explodes && !_exploded )
		{
			_exploded = true;
			(_explodePart, _explosion, _explodeStep, _explodeNext) = (index, left, 1, 0.05f);
		}

		foreach ( var (tag, velocity) in left.Physics )
		{
			int thrown = tag is null ? index : _type.Parts.FindIndex( s => tag.Equals( s[0].Tag, StringComparison.OrdinalIgnoreCase ) );
			if ( thrown < (_type.First ? 0 : 1) || _parts[thrown].Gone ) continue;
			var state = tag is null ? left : _parts[thrown].States[0];
			if ( velocity is not null )
			{
				// along the bone's own axes, the second of which the game counts to the right
				var at = BoneWorld( state.Tag );
				float Along( int axis ) => (velocity[axis] + Game.Random.Float( -5, 5 )) * Game.Random.Float( 80, 110 );
				Launch( thrown, state, at.Position, at.Rotation * new Vector3( Along( 0 ), -Along( 1 ), Along( 2 ) ) );
			}
			// knocked away from whoever hit it
			else Launch( thrown, state, point, attacker.IsValid() ? (point - attacker.WorldPosition).Normal * 200 : Vector3.Zero );
		}
	}

	static void StopLoopSounds( Part part )
	{
		foreach ( var (_, _, handle) in part.LoopSounds ) handle?.Stop( 0.2f );
		part.LoopSounds.Clear();
	}

	/// <summary>Takes a part off the vehicle and leaves it to physics, thrown from a point.</summary>
	void Launch( int index, DestructibleState state, Vector3 point, Vector3 impulse )
	{
		var part = _parts[index];
		var at = BoneWorld( state.Tag );
		if ( !Attaches ) Hide( state.Tag );
		else
		{
			part.Attached?.Destroy();
			part.Attached = null;
		}
		part.Gone = true;
		_changed = true;
		if ( Attaches ) BuildZones();
		if ( _mount.LoadModel( state.Model ) is not { } model ) return;

		var pieces = Pieces.GetOrCreateValue( Scene );
		pieces.RemoveAll( p => !p.IsValid() );
		while ( pieces.Count >= PieceLimit )
		{
			pieces[0].Destroy();
			pieces.RemoveAt( 0 );
		}

		IWMapCollision.Ensure( Scene );
		var go = new GameObject( true, state.Model );
		go.WorldTransform = at.WithScale( WorldScale );
		go.Tags.Add( "debris", IWMapCollision.ModelTag );
		go.AddComponent<ModelRenderer>().Model = model;
		// the pieces are thin and oddly shaped; a box of their size is enough for them to tumble
		var box = go.AddComponent<BoxCollider>();
		box.Scale = model.Bounds.Size.ComponentMax( new Vector3( 2 ) );
		box.Center = model.Bounds.Center;
		var body = go.AddComponent<Rigidbody>();
		if ( GameObject.NetworkMode == NetworkMode.Object ) go.NetworkSpawn();
		pieces.Add( go );

		// the script's figure is a push, which a heavier piece answers less to
		float mass = MathF.Max( _mount.GetPreset( _mount.GetShape( state.Model ).Preset )?.Mass ?? 0, 20 );
		body.Velocity = (impulse / mass).ClampLength( 900 );
		body.AngularVelocity = Vector3.Random * 4;
	}

	// ---- over time ---------------------------------------------------------------------------

	protected override void OnUpdate()
	{
		if ( _type is null ) return;
		if ( !Networking.IsHost ) TakeLook();
		// the bones' objects come a little after the model does, and afresh with each model
		foreach ( var tag in _hidden )
			if ( _renderer.GetBoneObject( tag ) is { } bone && bone.LocalScale.x > 0.001f ) { Hide( tag ); break; }
		if ( Networking.IsHost ) Work();

		foreach ( var part in _parts )
		{
			for ( int f = 0; f < part.LoopFx.Count; f++ )
			{
				if ( !part.NextLoopFx[f] ) continue;
				var (name, tag, rate) = part.LoopFx[f];
				part.NextLoopFx[f] = MathF.Max( rate, 0.05f );
				IWFx.Play( Scene, _mount, name, BoneWorld( tag ) );
			}

			// a looping sound is played again each time it runs out
			for ( int s = 0; s < part.LoopSounds.Count; s++ )
			{
				var (alias, tag, handle) = part.LoopSounds[s];
				if ( handle is { IsPlaying: true } ) { handle.Position = BoneWorld( tag ).Position; continue; }
				part.LoopSounds[s] = (alias, tag, _mount.PlaySound( alias, BoneWorld( tag ).Position ));
			}
		}
	}

	/// <summary>The host's part of it: damage handed on, fires eating at parts, and the explosion.</summary>
	void Work()
	{
		var passed = _passedOn.ToArray();
		_passedOn.Clear();
		foreach ( var (damage, tag, point, attacker, cause) in passed )
			if ( !_exploded ) Hit( damage, tag, tag is null, point, attacker, cause );

		for ( int i = 0; i < _parts.Count; i++ )
		{
			var part = _parts[i];
			// a fire eats at the part until it gives
			if ( part.Draining && part.NextDrain && !_stopped )
			{
				part.NextDrain = part.DrainInterval;
				if ( part.Health is not > 0 ) part.Draining = false;
				else Hit( part.DrainAmount, i == 0 ? null : part.Now?.Tag, i == 0, WorldPosition, null, "unknown" );
			}
		}

		if ( _explodeStep > 0 && _explodeNext ) Explode();
		if ( _changed ) { _changed = false; ShareLook(); }
	}

	/// <summary>
	/// The explosion: a moment after the state that sets it off, the parts it throws come off; a moment after that the
	/// blast does its damage.
	/// </summary>
	void Explode()
	{
		if ( _explodeStep == 1 )
		{
			var tag = _parts[_explodePart].Now?.Tag;
			_explosionOrigin = tag is not null ? BoneWorld( tag ).Position : WorldPosition;
			for ( int i = _parts.Count - 1; i >= 1; i-- )
			{
				var part = _parts[i];
				if ( i == _explodePart || part.Gone ) continue;
				var state = part.States[Math.Min( part.State, part.States.Count - 1 )];
				if ( state.Model is null || state.Tag is null || part.States[0].PhysicsOnExplosion is not > 0 ) continue;
				var from = BoneWorld( state.Tag ).Position;
				var push = (from - _explosionOrigin).Normal * Game.Random.Float( _explosion.ForceMin, _explosion.ForceMax ) * part.States[0].PhysicsOnExplosion.Value;
				Launch( i, state, from, push );
			}
			_stopped = true;
			(_explodeStep, _explodeNext) = (2, 0.05f);
			return;
		}

		_explodeStep = 0;
		var damage = new DamageInfo { Damage = _explosion.MaxDamage, Attacker = _attacker, Weapon = GameObject, Origin = _explosionOrigin + Vector3.Up * _explosion.OriginOffset };
		damage.Tags.Add( "explosion" );
		RadiusDamage.ApplyDamage( new Sphere( damage.Origin, _explosion.Range ), damage, 1, GameObject );
	}
}
