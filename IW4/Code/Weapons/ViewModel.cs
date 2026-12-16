using IW4.Formats;

namespace IW4;

/// <summary>
/// A weapon as its holder sees it: the hands and the gun as one model, with the weapon's animations. The game draws the
/// two as separate models sharing a skeleton, with the gun hanging from a bone of the hands, and animations move bones of
/// both by name.
/// </summary>
sealed class ViewModelLoader( string weaponName ) : ResourceLoader<Mw2Mount>
{
	const string AttachBone = "tag_weapon", KnifeBone = "tag_knife_attach", GogglesBone = "tag_gasmask", RocketBone = "tag_clip";
	/// <summary>An animation that moves a part further than this is broken.</summary>
	const float FarthestMove = 10000;

	sealed class Bone
	{
		public string Name;
		public int Parent = -1;
		/// <summary>Bind pose in the model.</summary>
		public Transform World;
		/// <summary>The position animations add to. The hands store none: their animations hold whole positions.</summary>
		public Vector3 Stored;
		/// <summary>
		/// Where the bone is when an animation leaves it out: as stored, which for the hands is at its parent. Their bind pose
		/// will not do, as it has them at the height of a standing player's eyes, where the game puts them at the eye itself.
		/// </summary>
		public Transform Rest;
	}

	protected override object Load()
	{
		var weapon = Host.GetWeaponData( weaponName );
		if ( weapon is null ) return null;
		if ( !Host.Find( XAssetType.XModel, weapon.HandModel, out var zone, out var address ) ) return null;
		var hands = ZoneReader.ReadModel( zone, address );
		if ( !Host.Find( XAssetType.XModel, weapon.GunModel, out zone, out address ) ) return null;
		var gun = ZoneReader.ReadModel( zone, address );
		if ( hands.Bones.Count == 0 || gun.Bones.Count == 0 ) return null;

		var bones = new List<Bone>();
		foreach ( var b in hands.Bones )
			bones.Add( new Bone { Name = b.Name, Parent = b.Parent, World = Bind( b ), Stored = ModelBuild.ToVector( b.LocalPosition ), Rest = Stored( b ) } );

		// the gun's bones follow, placed where the hands hold it, then those of the knife and the goggles where they are held
		var surfaces = new List<SurfaceData>( hands.Surfaces );
		surfaces.AddRange( Join( bones, gun, Math.Max( 0, bones.FindIndex( b => b.Name == AttachBone ) ) ) );
		var knife = Extra( Host.Find( XAssetType.XModel, weapon.KnifeModel, out zone, out address ) ? ZoneReader.ReadModel( zone, address ) : null, KnifeBone );
		var goggles = Extra( Host.Goggles, GogglesBone );
		var loaded = Host.Find( XAssetType.XModel, weapon.RocketModel, out zone, out address ) ? ZoneReader.ReadModel( zone, address ) : null;
		// the rocket's bone has the name of the one that holds it, and needs its own to be hidden by
		foreach ( var b in loaded?.Bones ?? [] ) b.Name = "rocket_" + b.Name;
		var rocket = Extra( loaded, RocketBone );

		HashSet<string> Extra( XModelData part, string at )
		{
			int bone = bones.FindIndex( b => b.Name == at );
			if ( part is null || bone < 0 || part.Bones.Any( b => bones.Any( x => x.Name == b.Name ) ) ) return [];
			surfaces.AddRange( Join( bones, part, bone ) );
			return part.Bones.Select( b => b.Name ).ToHashSet();
		}

		if ( bones.Count > 255 ) return null;

		// a grenade is gone from the hand once it has been thrown
		float left = weapon is { Thrown: { } thrown } && (weapon.IsGrenade || Streaks.Of( weaponName )?.Use == StreakUse.Marker) ? thrown.Delay : float.MaxValue;
		var held = gun.Bones.Select( b => b.Name ).ToHashSet();

		foreach ( var surface in hands.Surfaces ) surface.BoneIndices ??= new byte[surface.VertexCount * 4];

		var builder = Model.Builder.WithName( Path );
		var boxes = ModelBuild.BoneBoxes( bones.Select( b => b.World ).ToList(), surfaces );
		for ( int i = 0; i < bones.Count; i++ )
			builder.AddBone( bones[i].Name, bones[i].World.Position, bones[i].World.Rotation, boxes[i], bones[i].Parent >= 0 ? bones[bones[i].Parent].Name : null );
		if ( ModelBuild.AddMeshes( Host, builder, surfaces, -1, true ) == 0 ) return null;

		var hidden = new HashSet<string>( weapon.HideTags, StringComparer.OrdinalIgnoreCase );

		// raising the gun to the eye moves one bone, which the weapon does itself so that it blends with everything else
		foreach ( var role in Mw2Mount.ViewAnims )
		{
			if ( role is "ads_up" or "ads_down" || Host.WeaponAnim( weapon, role ) is not { } anim ) continue;
			// the knife and the goggles are only in the hands while they are used
			var away = new HashSet<string>( hidden, StringComparer.OrdinalIgnoreCase );
			if ( role is not ("melee" or "melee_charge") ) away.UnionWith( knife );
			// once over the eyes the goggles are looked through, behind a view gone black, and are not seen again until it is back
			float duration = Mw2Mount.AnimDuration( weapon, role, anim );
			bool Hidden( string bone, float time ) => away.Contains( bone ) || role == "fire" && time >= left && held.Contains( bone ) || goggles.Contains( bone ) && role switch
			{
				"nvg_on" => time > weapon.GogglesOnBlack,
				"nvg_off" => time < weapon.GogglesOffBlack,
				_ => true,
			};
			Bake( builder, role, duration, anim, bones, null, ( bone, time ) => Hidden( bone, time ) || rocket.Contains( bone ) && role switch
			{
				"fire" or "fire_last" or "ads_fire" or "ads_fire_last" or "idle_empty" => true,
				"reload" or "reload_empty" => time < weapon.RocketShownTime,
				_ => false,
			} );
			// and again with nothing in the launcher, for whatever else is done while it is empty
			if ( rocket.Count > 0 && Mw2Mount.EmptyRole( role ) is { } empty )
				Bake( builder, empty, duration, anim, bones, null, ( bone, time ) => Hidden( bone, time ) || rocket.Contains( bone ) );
		}
		return builder.Create();
	}

	static Transform Bind( BoneData bone ) => new( ModelBuild.ToVector( bone.Position ), ModelBuild.ToRotation( bone.Rotation ) );

	static Transform Stored( BoneData bone ) => new( ModelBuild.ToVector( bone.LocalPosition ), ModelBuild.ToRotation( bone.LocalRotation ) );

	/// <summary>
	/// Hangs something held from a bone of the hands: adds its bones to theirs, and gives its surfaces as they are there.
	/// </summary>
	static List<SurfaceData> Join( List<Bone> bones, XModelData part, int attach )
	{
		var hold = bones[attach].World;
		var map = new int[part.Bones.Count];
		for ( int i = 0; i < part.Bones.Count; i++ )
		{
			var b = part.Bones[i];
			int known = bones.FindIndex( x => x.Name == b.Name );
			if ( known >= 0 ) { map[i] = known; continue; }
			map[i] = bones.Count;
			bones.Add( new Bone { Name = b.Name, Parent = b.Parent >= 0 ? map[b.Parent] : attach, World = hold.ToWorld( Bind( b ) ), Stored = ModelBuild.ToVector( b.LocalPosition ), Rest = Stored( b ) } );
		}
		return part.Surfaces.Select( s => Moved( s, hold, map ) ).ToList();
	}

	/// <summary>A copy of a surface where it is held, with its vertices pointed at the shared skeleton's bones.</summary>
	static SurfaceData Moved( SurfaceData from, Transform hold, int[] map )
	{
		var s = new SurfaceData
		{
			Material = from.Material,
			VertexCount = from.VertexCount,
			Indices = from.Indices,
			TexCoords = from.TexCoords,
			Colors = from.Colors,
			Positions = [.. from.Positions],
			Normals = [.. from.Normals],
			Tangents = [.. from.Tangents],
			BoneWeights = from.BoneWeights,
			BoneIndices = from.BoneIndices is null ? null : [.. from.BoneIndices],
		};
		for ( int i = 0; i < s.VertexCount; i++ )
		{
			var position = hold.PointToWorld( new Vector3( s.Positions[i * 3], s.Positions[i * 3 + 1], s.Positions[i * 3 + 2] ) );
			var normal = hold.Rotation * new Vector3( s.Normals[i * 3], s.Normals[i * 3 + 1], s.Normals[i * 3 + 2] );
			var tangent = hold.Rotation * new Vector3( s.Tangents[i * 4], s.Tangents[i * 4 + 1], s.Tangents[i * 4 + 2] );
			(s.Positions[i * 3], s.Positions[i * 3 + 1], s.Positions[i * 3 + 2]) = (position.x, position.y, position.z);
			(s.Normals[i * 3], s.Normals[i * 3 + 1], s.Normals[i * 3 + 2]) = (normal.x, normal.y, normal.z);
			(s.Tangents[i * 4], s.Tangents[i * 4 + 1], s.Tangents[i * 4 + 2]) = (tangent.x, tangent.y, tangent.z);
		}

		s.BoneWeights ??= Enumerable.Range( 0, s.VertexCount * 4 ).Select( i => (byte)(i % 4 == 0 ? 255 : 0) ).ToArray();
		s.BoneIndices ??= new byte[s.VertexCount * 4];
		for ( int i = 0; i < s.BoneIndices.Length; i++ )
			s.BoneIndices[i] = (byte)map[Math.Min( (int)s.BoneIndices[i], map.Length - 1 )];
		return s;
	}

	/// <summary>
	/// An animation's pose at a frame. A bone it has takes its rotation, or none, and its translation added to the
	/// bone's stored position; a bone it lacks takes the pose underneath, or failing that where it rests.
	/// </summary>
	static List<Transform> Pose( AnimData anim, int frame, List<Bone> bones, List<Transform> under )
	{
		var tracks = new Dictionary<string, AnimTrack>( StringComparer.OrdinalIgnoreCase );
		if ( anim is not null ) foreach ( var track in anim.Tracks ) tracks.TryAdd( track.Bone, track );

		Span<float> q = stackalloc float[4];
		Span<float> t = stackalloc float[3];
		var pose = new List<Transform>( bones.Count );
		for ( int i = 0; i < bones.Count; i++ )
		{
			var bone = bones[i];
			var local = under is null ? bone.Rest : under[i];
			if ( tracks.TryGetValue( bone.Name, out var track ) )
			{
				var rotation = AnimData.Rotation( track, frame, q ) ? new Rotation( q[0], q[1], q[2], q[3] ) : Rotation.Identity;
				var position = bone.Stored;
				// the Barrett's bolt is a million units off as it is drawn and put away: it stays on the gun instead
				if ( AnimData.Translation( track, frame, t ) && new Vector3( t[0], t[1], t[2] ) is { Length: < FarthestMove } moved ) position += moved;
				local = new Transform( position, rotation );
			}
			pose.Add( local );
		}
		return pose;
	}

	/// <summary>Samples an animation at each of its frames, at the rate that makes it last as long as it should. What is hidden at a time, in seconds, is shrunk away.</summary>
	static void Bake( ModelBuilder builder, string role, float duration, AnimData anim, List<Bone> bones, List<Transform> under, Func<string, float, bool> hidden )
	{
		float rate = Math.Max( 1, anim.FrameCount ) / duration;
		var animation = builder.AddAnimation( role, rate )
			.WithLooping( role is "idle" or "idle_empty" or "sprint_loop" or "idle_norocket" or "sprint_loop_norocket" );

		for ( int frame = 0; frame <= anim.FrameCount; frame++ )
		{
			var pose = Pose( anim, frame, bones, under );
			for ( int i = 0; i < bones.Count; i++ )
				if ( hidden( bones[i].Name, frame / rate ) ) pose[i] = pose[i].WithScale( 0.001f );
			animation.AddFrame( pose );
		}
	}
}
