using IW4.Formats;

namespace IW4;

/// <summary>One bone of a character, and where it is when nothing moves it.</summary>
sealed class RigBone
{
	public string Name;
	public int Parent = -1;
	/// <summary>Where it is in the model it was built in, and in its parent.</summary>
	public Transform Bind, Local;
}

/// <summary>An animation with its tracks put against the bones of one character.</summary>
sealed class RigClip
{
	public AnimData Data;
	/// <summary>The track that moves each bone, or null.</summary>
	public AnimTrack[] Tracks;
	public float Length;
	public string Name => Data.Name;

	/// <summary>How far it has carried its player by a time, in seconds, and turned it, in degrees.</summary>
	public (Vector3 Move, float Yaw) Motion( float time ) => MotionAt( Frame( time ) );
	public (Vector3 Move, float Yaw) WholeMotion => MotionAt( Data.FrameCount );

	(Vector3 Move, float Yaw) MotionAt( float frame )
	{
		if ( Data.Motion is not { } motion ) return default;
		Span<float> t = stackalloc float[3];
		Span<float> q = stackalloc float[4];
		var move = AnimData.Translation( motion, frame, t ) ? new Vector3( t[0], t[1], t[2] ) : default;
		float yaw = AnimData.Rotation( motion, frame, q ) ? (2 * MathF.Atan2( q[2], q[3] )).RadianToDegree() : 0;
		return (move, yaw > 180 ? yaw - 360 : yaw < -180 ? yaw + 360 : yaw);
	}
	/// <summary>How fast it carries its player, in units a second.</summary>
	public float Speed => Length <= 0 ? 0 : WholeMotion.Move.WithZ( 0 ).Length / Length;

	public float Frame( float time ) => Length <= 0 ? 0 : Math.Clamp( time / Length, 0, 1 ) * Data.FrameCount;

	/// <summary>When it calls for something by this name, in seconds, or a fallback.</summary>
	public float NoteTime( string note, float otherwise )
	{
		foreach ( var (name, at) in Data.Notifies )
			if ( string.Equals( name, note, StringComparison.OrdinalIgnoreCase ) ) return at * Length;
		return otherwise;
	}
	public bool HasNote( string note ) => NoteTime( note, -1 ) >= 0;
}

/// <summary>
/// A character's skeleton: the body's, with the head's and the hat's added to it. The game draws the parts as models of
/// their own that share the bones they both have by name, and animations move the bones of all of them by name.
/// </summary>
sealed class Rig( Mw2Mount mount )
{
	/// <summary>The most bones a model can have.</summary>
	const int MostBones = 255;

	public readonly List<RigBone> Bones = [];
	readonly Dictionary<string, int> _index = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, RigClip> _clips = new( StringComparer.OrdinalIgnoreCase );

	public int Find( string bone ) => bone is not null && _index.TryGetValue( bone, out int index ) ? index : -1;

	/// <summary>
	/// Adds a part's bones that are not there yet, and gives which bone here each of its own is. The bone the part hangs
	/// from is the one it starts at, if the skeleton has it, or else the one asked for. Null if there is no room.
	/// </summary>
	public int[] Join( XModelData part, string attach = null )
	{
		var map = new int[part.Bones.Count];
		for ( int i = 0; i < map.Length; i++ )
		{
			var bone = part.Bones[i];
			int known = Find( bone.Name );
			if ( known >= 0 ) { map[i] = known; continue; }
			if ( Bones.Count >= MostBones ) return null;

			var bind = new Transform( ModelBuild.ToVector( bone.Position ), ModelBuild.ToRotation( bone.Rotation ) );
			int parent = bone.Parent >= 0 ? map[bone.Parent] : Bones.Count == 0 ? -1 : Math.Max( 0, Find( attach ) );
			var local = bone.Parent >= 0 ? Bind( part.Bones[bone.Parent] ).ToLocal( bind ) : bind;
			map[i] = Bones.Count;
			_index[bone.Name] = Bones.Count;
			Bones.Add( new RigBone { Name = bone.Name, Parent = parent, Local = local, Bind = parent >= 0 ? Bones[parent].Bind.ToWorld( local ) : local } );
		}
		return map;
	}

	static Transform Bind( BoneData bone ) => new( ModelBuild.ToVector( bone.Position ), ModelBuild.ToRotation( bone.Rotation ) );

	/// <summary>A copy of a part's surface as it is on this skeleton: each vertex goes with the bones that move it.</summary>
	public SurfaceData Moved( SurfaceData from, XModelData part, int[] map )
	{
		var moves = new Transform[map.Length];
		for ( int i = 0; i < map.Length; i++ ) moves[i] = Bones[map[i]].Bind.ToWorld( Bind( part.Bones[i] ).ToLocal( Transform.Zero ) );

		var s = new SurfaceData
		{
			Material = from.Material,
			VertexCount = from.VertexCount,
			Indices = from.Indices,
			TexCoords = from.TexCoords,
			Colors = from.Colors,
			Positions = new float[from.VertexCount * 3],
			Normals = new float[from.VertexCount * 3],
			Tangents = [.. from.Tangents],
			BoneWeights = from.BoneWeights ?? Enumerable.Range( 0, from.VertexCount * 4 ).Select( i => (byte)(i % 4 == 0 ? 255 : 0) ).ToArray(),
			BoneIndices = new byte[from.VertexCount * 4],
		};
		for ( int v = 0; v < s.VertexCount; v++ )
		{
			var position = ModelBuild.ToVector( from.Positions, v * 3 );
			var normal = ModelBuild.ToVector( from.Normals, v * 3 );
			var tangent = ModelBuild.ToVector( from.Tangents, v * 4 );
			Vector3 p = default, n = default, t = default;
			float total = 0;
			for ( int k = 0; k < 4; k++ )
			{
				int bone = from.BoneIndices is null ? 0 : Math.Min( (int)from.BoneIndices[v * 4 + k], map.Length - 1 );
				s.BoneIndices[v * 4 + k] = (byte)map[bone];
				float weight = s.BoneWeights[v * 4 + k] / 255f;
				if ( weight <= 0 ) continue;
				total += weight;
				p += moves[bone].PointToWorld( position ) * weight;
				n += moves[bone].Rotation * normal * weight;
				t += moves[bone].Rotation * tangent * weight;
			}
			if ( total > 0 ) p /= total;
			else (p, n, t) = (position, normal, tangent);
			(n, t) = (n.Normal, t.Normal);
			(s.Positions[v * 3], s.Positions[v * 3 + 1], s.Positions[v * 3 + 2]) = (p.x, p.y, p.z);
			(s.Normals[v * 3], s.Normals[v * 3 + 1], s.Normals[v * 3 + 2]) = (n.x, n.y, n.z);
			(s.Tangents[v * 4], s.Tangents[v * 4 + 1], s.Tangents[v * 4 + 2]) = (t.x, t.y, t.z);
		}
		return s;
	}

	/// <summary>An animation of the game's by name, or null if it has none. Read once, when it is first wanted.</summary>
	public RigClip Clip( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		if ( _clips.TryGetValue( name, out var clip ) ) return clip;
		if ( mount.GetAnim( name ) is { } data )
		{
			clip = new RigClip { Data = data, Tracks = new AnimTrack[Bones.Count], Length = Math.Max( data.Length, 0.01f ) };
			foreach ( var track in data.Tracks )
				if ( Find( track.Bone ) is var bone and >= 0 ) clip.Tracks[bone] ??= track;
		}
		return _clips[name] = clip;
	}
}

/// <summary>
/// A pose being worked out, as each bone's place in its parent. Animations are blended into it by weight, and then the ones
/// that only add to what is there, such as aiming up or the kick of a shot, are laid over it.
/// </summary>
sealed class RigPose( Rig rig )
{
	public readonly Rig Rig = rig;
	public readonly Vector3[] Positions = new Vector3[rig.Bones.Count];
	public readonly Rotation[] Rotations = new Rotation[rig.Bones.Count];
	/// <summary>Where each bone is in the model, once <see cref="Finish"/> has run.</summary>
	public readonly Transform[] Model = new Transform[rig.Bones.Count];
	float _weight;

	public void Clear()
	{
		_weight = 0;
		Array.Clear( Positions );
		for ( int i = 0; i < Rotations.Length; i++ ) Rotations[i] = new Rotation( 0, 0, 0, 0 );
	}

	/// <summary>Adds a share of an animation at a time in it, in seconds.</summary>
	public void Blend( RigClip clip, float time, float weight )
	{
		if ( clip is null || weight <= 0.0001f ) return;
		_weight += weight;
		float frame = clip.Frame( time );
		for ( int i = 0; i < Positions.Length; i++ )
		{
			var local = Sample( clip, i, frame );
			Positions[i] += local.Position * weight;
			Rotations[i] = Sum( Rotations[i], local.Rotation, weight );
		}
	}

	/// <summary>Evens out what was blended. With nothing blended, the character stands as it was built.</summary>
	public void Settle()
	{
		for ( int i = 0; i < Positions.Length; i++ )
		{
			if ( _weight <= 0 ) { (Positions[i], Rotations[i]) = (Rig.Bones[i].Local.Position, Rig.Bones[i].Local.Rotation); continue; }
			Positions[i] /= _weight;
			Rotations[i] = Normal( Rotations[i] );
		}
	}

	/// <summary>Lays an animation that holds only differences over the pose, or a share of it.</summary>
	public void Add( RigClip clip, float time, float weight )
	{
		if ( clip is null || weight <= 0.0001f ) return;
		float frame = clip.Frame( time );
		Span<float> q = stackalloc float[4];
		Span<float> t = stackalloc float[3];
		for ( int i = 0; i < Positions.Length; i++ )
		{
			if ( clip.Tracks[i] is not { } track ) continue;
			if ( AnimData.Translation( track, frame, t ) ) Positions[i] += new Vector3( t[0], t[1], t[2] ) * weight;
			if ( AnimData.Rotation( track, frame, q ) )
				Rotations[i] = Rotations[i] * Normal( new Rotation( q[0] * weight, q[1] * weight, q[2] * weight, 1 - weight + q[3] * weight ) );
		}
	}

	/// <summary>Moves the pose part of the way to another.</summary>
	public void Toward( Vector3[] positions, Rotation[] rotations, float share )
	{
		for ( int i = 0; i < Positions.Length; i++ )
		{
			Positions[i] = Vector3.Lerp( Positions[i], positions[i], share );
			Rotations[i] = Normal( Sum( Sum( default, Rotations[i], 1 - share ), rotations[i], share ) );
		}
	}

	/// <summary>Works out where each bone is in the model.</summary>
	public void Finish()
	{
		for ( int i = 0; i < Positions.Length; i++ )
		{
			var local = new Transform( Positions[i], Rotations[i] );
			Model[i] = Rig.Bones[i].Parent >= 0 ? Model[Rig.Bones[i].Parent].ToWorld( local ) : local;
		}
	}

	/// <summary>
	/// A bone in its parent at a frame. One the animation has takes its rotation, or none, and its translation added to
	/// where the bone was built; one it lacks stays as it was built.
	/// </summary>
	Transform Sample( RigClip clip, int bone, float frame )
	{
		var rest = Rig.Bones[bone].Local;
		if ( clip.Tracks[bone] is not { } track ) return rest;
		Span<float> q = stackalloc float[4];
		Span<float> t = stackalloc float[3];
		var rotation = AnimData.Rotation( track, frame, q ) ? new Rotation( q[0], q[1], q[2], q[3] ) : Rotation.Identity;
		var position = AnimData.Translation( track, frame, t ) ? rest.Position + new Vector3( t[0], t[1], t[2] ) : rest.Position;
		return new Transform( position, rotation );
	}

	static Rotation Sum( Rotation sum, Rotation add, float weight )
	{
		if ( sum.x * add.x + sum.y * add.y + sum.z * add.z + sum.w * add.w < 0 ) weight = -weight;
		return new Rotation( sum.x + add.x * weight, sum.y + add.y * weight, sum.z + add.z * weight, sum.w + add.w * weight );
	}

	static Rotation Normal( Rotation q )
	{
		float length = MathF.Sqrt( q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w );
		return length < 1e-6f ? Rotation.Identity : new Rotation( q.x / length, q.y / length, q.z / length, q.w / length );
	}
}
