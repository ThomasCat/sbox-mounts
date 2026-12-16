using IWEngine.Formats;

namespace IWEngine;

/// <summary>A character as one model: its body and all it wears, with the parts shots hit and the bodies it falls as.</summary>
sealed class CharacterLoader( string character ) : ResourceLoader<IWGameMount>
{
	/// <summary>What a character stands as when it is only looked at, for people and for dogs.</summary>
	internal const string Standing = "casual_stand_idle", DogStanding = "german_shepherd_idle", ZombieStanding = "ai_zombie_idle_v1_delta";

	static readonly (string Bone, string End, float Radius, string[] Tags)[] Hits =
	[
		("j_head", null, 4.6f, ["head"]), ("j_neck", "j_head", 2.6f, ["neck"]),
		("j_spineupper", "j_neck", 6.6f, ["chest"]), ("j_spinelower", "j_spineupper", 6.2f, ["stomach"]), ("j_mainroot", "j_spinelower", 6.6f, ["pelvis"]),
		("j_shoulder_le", "j_elbow_le", 2.6f, ["arm", "left"]), ("j_shoulder_ri", "j_elbow_ri", 2.6f, ["arm", "right"]),
		("j_elbow_le", "j_wrist_le", 2.1f, ["arm", "left", "lower"]), ("j_elbow_ri", "j_wrist_ri", 2.1f, ["arm", "right", "lower"]),
		("j_wrist_le", null, 2.4f, ["hand", "left"]), ("j_wrist_ri", null, 2.4f, ["hand", "right"]),
		("j_hip_le", "j_knee_le", 3.9f, ["leg", "left"]), ("j_hip_ri", "j_knee_ri", 3.9f, ["leg", "right"]),
		("j_knee_le", "j_ankle_le", 2.8f, ["leg", "left", "lower"]), ("j_knee_ri", "j_ankle_ri", 2.8f, ["leg", "right", "lower"]),
		("j_ankle_le", "j_ball_le", 2.2f, ["foot", "left"]), ("j_ankle_ri", "j_ball_ri", 2.2f, ["foot", "right"]),
	];

	protected override object Load()
	{
		var models = Host.ReadCharacterModels( character, out var rig );
		if ( models is null ) return null;

		// each of the character's detail levels has the parts' own level that the game shows at that distance
		var cuts = models[0].Model.Lods.Select( l => l.Distance ).ToList();
		var levels = new List<List<SurfaceData>>();
		float near = 0;
		for ( int i = 0; i < cuts.Count; i++ )
		{
			var surfaces = new List<SurfaceData>();
			foreach ( var (model, map) in models )
			{
				if ( map is null || model.Lods.Count == 0 ) continue;
				var lod = model.Lods.FirstOrDefault( l => l.Distance > near || l.Distance <= 0 ) ?? model.Lods[^1];
				surfaces.AddRange( lod.Surfaces.Select( s => rig.Moved( s, model, map ) ) );
			}
			levels.Add( surfaces );
			near = cuts[i];
		}
		if ( levels.Count == 0 ) return null;

		var builder = Model.Builder.WithName( Path );
		var boxes = ModelBuild.BoneBoxes( rig.Bones.Select( b => b.Bind ).ToList(), levels[0] );
		for ( int i = 0; i < rig.Bones.Count; i++ )
		{
			var bone = rig.Bones[i];
			builder.AddBone( bone.Name, bone.Bind.Position, bone.Bind.Rotation, boxes[i], bone.Parent >= 0 ? rig.Bones[bone.Parent].Name : null );
		}
		for ( int i = 0; i < levels.Count; i++ )
			ModelBuild.AddMeshes( Host, builder, levels[i], levels.Count > 1 ? i : -1, true );
		ModelBuild.SetDistances( builder, cuts, levels.Count );

		AddHitboxes( builder, rig, boxes );
		int eye = rig.Find( "tag_eye" );
		if ( eye >= 0 ) builder.AddAttachment( "eyes", Vector3.Zero, Rotation.Identity, "tag_eye" );
		if ( rig.Find( "j_shoulder_le" ) >= 0 ) Host.Ragdoll?.Build( builder, rig );

		// the rest is played by whoever wears the model
		bool dog = rig.Find( "tag_mouth_fx" ) >= 0;
		if ( rig.Clip( dog ? DogStanding : character.Contains( "zombie", StringComparison.OrdinalIgnoreCase ) ? ZombieStanding : Standing ) is { } idle )
		{
			var animation = builder.AddAnimation( idle.Name, Math.Max( 1, idle.Data.FrameRate ) ).WithLooping( true );
			var pose = new RigPose( rig );
			for ( int frame = 0; frame <= idle.Data.FrameCount; frame++ )
			{
				pose.Clear();
				pose.Blend( idle, frame * idle.Length / Math.Max( 1, idle.Data.FrameCount ), 1 );
				pose.Settle();
				animation.AddFrame( Enumerable.Range( 0, rig.Bones.Count ).Select( i => new Transform( pose.Positions[i], pose.Rotations[i] ) ).ToList() );
			}
		}
		return builder.Create();
	}

	static void AddHitboxes( ModelBuilder builder, Rig rig, BBox[] boxes )
	{
		var set = builder.AddHitboxSet();
		if ( rig.Find( "j_shoulder_le" ) < 0 || rig.Find( "tag_mouth_fx" ) >= 0 )
		{
			// not a person: each bone is hit where it has something on it
			for ( int i = 0; i < rig.Bones.Count; i++ )
				if ( boxes[i].Size.Length > 4 && boxes[i].Size.Length < 60 )
					set.AddBox( rig.Bones[i].Name, rig.Bones[i].Name, boxes[i] ).WithSurface( "flesh" ).AddTag( rig.Bones[i].Name.Contains( "head", StringComparison.OrdinalIgnoreCase ) ? "head" : "chest" );
			return;
		}
		foreach ( var (bone, end, radius, tags) in Hits )
		{
			int from = rig.Find( bone ), to = rig.Find( end );
			if ( from < 0 ) continue;
			var pose = rig.Bones[from].Bind;
			// a head is round its box's middle, and a hand goes on as its arm does
			var tip = to >= 0 ? pose.PointToLocal( rig.Bones[to].Bind.Position ) : bone == "j_head" ? boxes[from].Center : Vector3.Forward * 3.5f * (tags.Contains( "right" ) ? -1 : 1);
			var start = bone == "j_head" ? tip * 0.6f : Vector3.Zero;
			set.AddCapsule( bone, bone, new Capsule( start, tip, radius ) ).WithSurface( "flesh" ).AddTags( tags );
		}
	}
}
