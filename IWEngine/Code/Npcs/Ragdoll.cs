using System.Globalization;

namespace IWEngine;

/// <summary>
/// How the game's bodies fall: capsules from bone to bone, how they are joined, how far each joint gives and which of them
/// run into each other. It comes from the game's ragdoll settings, of which the second set is the one it uses.
/// </summary>
sealed class RagdollData
{
	const int Used = 1;
	/// <summary>How far past the wrist a half closed hand reaches, less its own thickness, and how thick it is.</summary>
	const float HandLength = 4.5f, HandRadius = 2;

	public sealed class Part
	{
		public string Bone, End;
		public float Radius, Mass, Friction;
		public int Parent;
		/// <summary>Whether its bone is of the right side, which the game has the other way round to the left.</summary>
		public bool Mirrored;
		public bool Hinge;
		/// <summary>How far it can turn around each axis of its bone from where it was built, in degrees.</summary>
		public Vector2[] Limits = new Vector2[3];
	}

	public readonly List<Part> Parts = [];
	public readonly HashSet<(int, int)> Collide = [];

	public static RagdollData Read( string text )
	{
		var data = new RagdollData();
		var joints = new List<(int Bone, bool Hinge)>();
		var limits = new List<(int Joint, int Axis, Vector2 Range)>();
		foreach ( var raw in text.Split( '\n' ) )
		{
			var line = raw.Split( "//" )[0].Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( line.Length < 4 || !int.TryParse( line[1], out int set ) || set != Used ) continue;
			float F( int i ) => i < line.Length && float.TryParse( line[i], CultureInfo.InvariantCulture, out float value ) ? value : 0;
			switch ( line[0] )
			{
				case "ragdoll_bone":
					data.Parts.Add( new Part { Bone = line[2], End = line[3], Radius = F( 4 ), Mass = F( 6 ), Friction = F( 7 ), Parent = (int)F( 8 ), Mirrored = F( 9 ) != 0 } );
					break;
				case "ragdoll_selfpair": data.Collide.Add( Pair( (int)F( 2 ), (int)F( 3 ) ) ); break;
				case "ragdoll_joint": joints.Add( ((int)F( 2 ), line[3] == "hinge") ); break;
				case "ragdoll_limit": limits.Add( ((int)F( 2 ), "xyz".IndexOf( line[3][^1] ), new Vector2( F( 5 ), F( 6 ) )) ); break;
			}
		}
		foreach ( var (bone, hinge) in joints )
			if ( bone < data.Parts.Count ) data.Parts[bone].Hinge = hinge;
		foreach ( var (joint, axis, range) in limits )
			if ( joint < joints.Count && joints[joint].Bone < data.Parts.Count && axis >= 0 ) data.Parts[joints[joint].Bone].Limits[axis] = range;
		return data.Parts.Count == 0 ? null : data;
	}

	static (int, int) Pair( int a, int b ) => a < b ? (a, b) : (b, a);

	/// <summary>
	/// The engine turns a joint around its frame's Z, and measures the turn of the parent against the bone, so limits go in
	/// the other way round. This frame has the turn along the bone.
	/// </summary>
	static readonly Rotation AlongBone = Rotation.LookAt( Vector3.Up, Vector3.Forward );
	/// <summary>The right side's bones have their first two axes the other way round.</summary>
	static readonly Rotation Mirror = new( 0, 0, 1, 0 );

	/// <summary>Adds the bodies and joints to a model with this skeleton.</summary>
	public void Build( ModelBuilder builder, Rig rig )
	{
		var bones = Parts.Select( p => rig.Find( p.Bone ) ).ToArray();
		if ( bones.Contains( -1 ) || Parts.Any( p => rig.Find( p.End ) < 0 ) ) return;

		var flesh = Surface.FindByName( "flesh" );
		for ( int i = 0; i < Parts.Count; i++ )
		{
			var part = Parts[i];
			var pose = rig.Bones[bones[i]].Bind;
			var end = pose.PointToLocal( rig.Bones[rig.Find( part.End )].Bind.Position );
			var body = builder.AddBody( part.Mass, flesh, part.Bone ).SetBindPose( pose ).SetDamping( 0.1f, 0.6f );
			body.AddCapsule( new Capsule( Vector3.Zero, end, part.Radius ) );
			// the neck's capsule ends where the head begins, and the game lets the head sink into things; the skull is a ball here
			if ( part.End == "j_head" ) body.AddSphere( new Sphere( end + end.Normal * part.Radius, part.Radius + 0.6f ) );
			// nor has it anything for the hands, which could then be neither hit nor taken hold of
			if ( part.End.StartsWith( "j_wrist" ) ) body.AddCapsule( new Capsule( end, end + end.Normal * HandLength, HandRadius ) );

			if ( part.Parent < 0 ) continue;
			var parent = rig.Bones[bones[part.Parent]].Bind;
			var axes = part.Mirrored ? Mirror : Rotation.Identity;
			if ( part.Hinge )
			{
				var frame = new Transform( Vector3.Zero, axes );
				builder.AddHingeJoint( i, part.Parent, frame, parent.ToLocal( pose.ToWorld( frame ) ), false ).WithTwistLimit( -part.Limits[2].y, -part.Limits[2].x );
			}
			else
			{
				// the bone can swing as far one way as the other from the middle of what its limits allow
				var (twist, pitch, yaw) = (part.Limits[0], part.Limits[1], part.Limits[2]);
				var middle = axes * Rotation.FromAxis( Vector3.Up, (yaw.x + yaw.y) / 2 ) * Rotation.FromAxis( Vector3.Left, (pitch.x + pitch.y) / 2 );
				float swing = MathF.Sqrt( (pitch.y - pitch.x) / 2 * ((yaw.y - yaw.x) / 2) );
				builder.AddBallJoint( i, part.Parent, new Transform( Vector3.Zero, axes * AlongBone ), parent.ToLocal( pose.ToWorld( new Transform( Vector3.Zero, middle * AlongBone ) ) ), false )
					.WithSwingLimit( swing ).WithTwistLimit( -twist.y, -twist.x );
			}
		}

		for ( int a = 0; a < Parts.Count; a++ )
			for ( int b = a + 1; b < Parts.Count; b++ )
				if ( !Collide.Contains( (a, b) ) ) builder.AddCollisionExclusion( a, b );
		builder.WithMass( Parts.Sum( p => p.Mass ) );
	}
}
