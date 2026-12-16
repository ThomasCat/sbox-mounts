using IWEngine.Formats;
using IWEngine.IW3;

namespace IWEngine;

// Pieces of a level its script moves, which are built apart from the rest, and the training course of the SAS's that has them.
sealed partial class MapLoader
{
	/// <summary>A brush of the level's that moves: what is drawn of it and what it stops, about the point it turns on.</summary>
	sealed class MovingPiece
	{
		public Dictionary<string, string> Entity, Hinge;
		public int Model;
		public Vector3 Origin, Pivot;
		public List<SurfaceData> Surfaces = [];
		public GameObject Object;
		public string Noteworthy => Entity.GetValueOrDefault( "script_noteworthy" );
		public string Name => Entity.GetValueOrDefault( "targetname" );
	}

	readonly List<MovingPiece> _moving = [];
	Dictionary<string, BBox> _courseTriggers;

	static Dictionary<string, string> Named( List<Dictionary<string, string>> entities, string name ) =>
		string.IsNullOrEmpty( name ) ? null : entities.FirstOrDefault( e => e.GetValueOrDefault( "targetname" ) == name );

	static bool BrushOf( Dictionary<string, string> e, out int model )
	{
		model = 0;
		return e.GetValueOrDefault( "model" ) is { Length: > 1 } m && m[0] == '*' && int.TryParse( m[1..], out model );
	}

	bool IsCourse => Host.Engine < 4 && zoneName.Equals( "killhouse", StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// Takes the pieces that move out of what the level is built of. The course's targets stand on hinges, each with a
	/// marker for the controller's aim that the game hides. Its doors are put where the script has them once the player has
	/// been let in.
	/// </summary>
	void TakeMoving( WorldData world, ClipMapData clip, List<Dictionary<string, string>> entities )
	{
		if ( !IsCourse ) return;
		foreach ( var e in entities.ToList() )
		{
			if ( e.GetValueOrDefault( "classname" ) != "script_brushmodel" || !BrushOf( e, out int model ) ) continue;
			var name = e.GetValueOrDefault( "targetname" );
			var kind = e.GetValueOrDefault( "script_noteworthy" );
			if ( name == "ship_hanger_clip" || kind == "launcher_aim_assist" ) { entities.Remove( e ); continue; }
			if ( name == "ship_hanger_door" ) { e["origin"] = string.Join( ' ', (Origin( e ) + new Vector3( 150, 0, 0 )) is var at ? (string[])[$"{at.x:R}", $"{at.y:R}", $"{at.z:R}"] : [] ); continue; }
			if ( kind is not ("rifle_target_dummy" or "cargoship_target" or "deck_target" or "plywood") && name is not ("rifle_range_door" or "aim_up_target" or "aim_down_target") ) continue;

			var hinge = Named( entities, e.GetValueOrDefault( "target" ) );
			var piece = new MovingPiece { Entity = e, Hinge = hinge, Model = model, Origin = Origin( e ), Pivot = Origin( hinge ?? e ) };
			_moving.Add( piece );
			entities.Remove( e );
			if ( Named( entities, hinge?.GetValueOrDefault( "target" ) ) is { } marker ) entities.Remove( marker );
		}

		var pieces = _moving.ToDictionary( p => p.Model );
		foreach ( var surface in world.Surfaces )
		{
			if ( surface.BrushModel == 0 || !pieces.TryGetValue( surface.BrushModel, out var piece ) ) continue;
			var shift = piece.Origin - piece.Pivot;
			for ( int i = 0; i < surface.Positions.Length; i++ ) surface.Positions[i] += shift[i % 3];
			piece.Surfaces.Add( surface );
		}
		world.Surfaces.RemoveAll( s => s.BrushModel != 0 && pieces.ContainsKey( s.BrushModel ) );

		// where the script waits for the player to come, by name, or by the flag that being there sets
		_courseTriggers = new( StringComparer.OrdinalIgnoreCase );
		if ( clip is null ) return;
		var brushes = clip.Brushes.Where( b => b.Model != 0 ).ToLookup( b => b.Model );
		foreach ( var e in entities )
		{
			if ( e.GetValueOrDefault( "classname" ) is not ("trigger_multiple" or "trigger_use" or "info_volume") || !BrushOf( e, out int model ) || !brushes[model].Any() ) continue;
			var name = e.GetValueOrDefault( "targetname" ) == "flag_set" ? e.GetValueOrDefault( "script_flag" ) : e.GetValueOrDefault( "targetname" );
			if ( string.IsNullOrEmpty( name ) ) continue;
			_courseTriggers.TryAdd( name, BBox.FromPoints( brushes[model].SelectMany( b => ModelBuild.Points( b.Points ) ) ).Translate( Origin( e ) ) );
		}
	}

	/// <summary>What is seen of the pieces that move, with the level's own light on them.</summary>
	void BuildMoving( Func<string, int, Material> baked )
	{
		foreach ( var piece in _moving )
		{
			piece.Object = new GameObject( true, piece.Noteworthy ?? piece.Name );
			piece.Object.WorldPosition = piece.Pivot;
			var builder = Model.Builder.WithName( $"{Host.Ident}map/{IWGameMount.SafeName( worldName )}_piece_{piece.Model}" );
			if ( ModelBuild.AddMeshes( Host, builder, piece.Surfaces, baked: baked ) > 0 ) piece.Object.AddComponent<ModelRenderer>().Model = Keep( builder.Create() );
		}
	}

	/// <summary>What the pieces that move stop.</summary>
	void BuildMovingCollision( ClipMapData clip )
	{
		if ( clip is null ) return;
		foreach ( var piece in _moving )
		{
			var brushes = clip.Brushes.Where( b => b.Model == piece.Model && Contents.Kind( b.Contents ) != CollisionKind.None ).ToList();
			if ( brushes.Count == 0 || !piece.Object.IsValid() ) continue;
			int type = Math.Clamp( brushes[0].Surface, 0, Contents.SurfaceTypes.Length - 1 );
			var builder = Model.Builder.WithName( $"{Host.Ident}map/{IWGameMount.SafeName( worldName )}_piece_{piece.Model}_solid" ).WithSurface( ModelBuild.SurfaceName( type ) );
			foreach ( var brush in brushes ) builder.AddCollisionHull( ModelBuild.Points( brush.Points ).Select( p => p + piece.Origin - piece.Pivot ).ToList() );
			piece.Object.AddComponent<IWSurface>().Type = type;
			piece.Object.AddComponent<ModelCollider>().Model = Keep( builder.Create() );
		}
	}

	/// <summary>The course of the game's first mission: its rope, its targets and what sets them going.</summary>
	void BuildCourse( Zone zone, List<Dictionary<string, string>> entities )
	{
		if ( !IsCourse || _moving.Count == 0 ) return;
		static Rotation Turn( Dictionary<string, string> e ) => Floats( e?.GetValueOrDefault( "angles" ), 3 ) is { } a ? new Angles( a[0], a[1], a[2] ).ToRotation() : Rotation.Identity;
		BBox Trigger( string name ) => _courseTriggers.GetValueOrDefault( name );

		foreach ( var piece in _moving )
		{
			var hinge = Turn( piece.Hinge );
			if ( piece.Name == "rifle_range_door" ) { piece.Object.WorldRotation = Rotation.FromYaw( 88 ); continue; }
			// the board to shoot through is only up for that lesson
			if ( piece.Noteworthy == "plywood" ) { piece.Object.WorldRotation = Rotation.FromRoll( -90 ); continue; }

			var target = piece.Object.AddComponent<Cod4Target>();
			target.GameIdent = Host.Ident;
			target.Piece = $"{Host.Ident}map/{IWGameMount.SafeName( worldName )}_piece_{piece.Model}";
			Cod4Target.Pieces[target.Piece] = (piece.Object.GetComponent<ModelRenderer>()?.Model, piece.Object.GetComponent<ModelCollider>()?.Model);
			bool back = piece.Hinge?.GetValueOrDefault( "script_noteworthy" ) == "reverse";
			target.Lowered = hinge * Rotation.FromPitch( back ? 90 : -90 ) * hinge.Inverse;
			// the boards at the front of the range tip about the other way, one up out of sight and one down
			if ( piece.Name is "aim_up_target" or "aim_down_target" )
			{
				bool over = piece.Name == "aim_up_target";
				target.Lowered = Rotation.FromRoll( over ? 90 : -90 );
				target.Position = over ? Cod4Target.BoardUp : Cod4Target.BoardDown;
			}
			else target.Position = piece.Noteworthy switch
			{
				"rifle_target_dummy" => Cod4Target.Range,
				"cargoship_target" => piece.Name switch { "position_one_targets" => 1, "position_two_targets" => 2, "position_4_targets" => 4, "position_5_targets" => 5, "position_6_targets" => 6, _ => Cod4Target.Unused },
				// a second course on the deck behind, that the game was shipped without the start of
				_ => Cod4Target.Unused,
			};
			// the lamp over a lane of the range is lit while its target is up
			if ( target.Position == Cod4Target.Range )
			{
				var lamp = entities.Where( e => e.GetValueOrDefault( "classname" ) == "light" && e.ContainsKey( "targetname" ) ).OrderBy( e => MathF.Abs( Origin( e ).x - piece.Origin.x ) ).FirstOrDefault();
				if ( lamp is not null ) target.LampAt = Origin( lamp );
			}
			piece.Object.WorldRotation = target.Lowered;
			piece.Object.NetworkMode = NetworkMode.Object;
		}

		new GameObject( true, "rifle range" ) { NetworkMode = NetworkMode.Object }.AddComponent<Cod4Range>();

		if ( Named( entities, "top_of_rope" ) is not { } top || Named( entities, "bottom_of_rope" ) is not { } bottom ) return;
		var go = new GameObject( true, "training course" ) { NetworkMode = NetworkMode.Object };
		var hold = Trigger( "top_of_rope_trigger" );
		go.WorldPosition = hold.Center;
		var box = go.AddComponent<BoxCollider>();
		box.IsTrigger = true;
		box.Static = true;
		box.Scale = hold.Size;

		var course = go.AddComponent<Cod4Course>();
		course.GameIdent = Host.Ident;
		// the script holds the player by his feet, sixty below his eyes
		(course.Top, course.Bottom) = (Origin( top ) - Vector3.Up * 60, Origin( bottom ) - Vector3.Up * 60);
		course.Triggers = [.. ((string[])["position_one", "position_two", "position_three", "position_four", "position_five", "position_six"]).Select( Trigger )];
		(course.RoomThree, course.RoomSix) = (Trigger( "position_three_vol" ), Trigger( "position_6_vol" ));
		(course.Sprint, course.Finish) = (Trigger( "sprint" ), Trigger( "at_finish" ));
		if ( Named( entities, "glowing_rope" ) is { } glow ) course.GlowAt = Origin( glow );
		course.Words = [.. Cod4Course.WordNames.Select( name => zone.Localized( name ) ?? "" )];
	}
}
