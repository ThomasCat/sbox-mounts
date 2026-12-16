using IWEngine.Formats;
using IWEngine.T4;
using System.Globalization;
using Sandbox.Rendering;

namespace IWEngine;

/// <summary>
/// A level: the world's surfaces as one model, its collision, its static models, the sun and sky, and spawn points and
/// script models from its entities.
/// </summary>
sealed partial class MapLoader( string zoneName, string worldName ) : SceneLoader<IWGameMount>
{
	// the saved scene refers to the models built here by name: they have to outlive the building of it
	readonly List<Model> _models = [];
	/// <summary>The scenery that stands for something broken, or is a television, and the destructible each is here instead.</summary>
	readonly Dictionary<StaticModelData, string> _mended = [];

	Model Keep( Model model )
	{
		if ( model is not null ) _models.Add( model );
		return model;
	}

	/// <summary>
	/// The campaign and special ops levels whose picture in the mission list is not under the level's own name. These are
	/// tried first: "jeepride" by itself is that level's overhead map.
	/// </summary>
	static readonly Dictionary<string, string> LevelPictures = new( StringComparer.OrdinalIgnoreCase )
	{
		["jeepride"] = "jeep_ride",
		["launchfacility_a"] = "launch_facility_a",
		["launchfacility_b"] = "launch_facility_b",
		["scoutsniper"] = "scout_sniper",
		["sniperescape"] = "sniper_escape",
		["ending"] = "mw2_af_chase",
		["iw4_credits"] = "mw2_museum",
		["co_hunted"] = "so_ac130_co_hunted",
		["so_bridge"] = "so_crossing_so_bridge",
		["so_ghillies"] = "so_hidden_so_ghillies",
	};

	/// <summary>The level's own name, without a folder or an ending.</summary>
	string MapName => PathUtil.StripExtension( worldName ) is var map ? map[(map.LastIndexOf( '/' ) + 1)..] : null;

	public override string Title => Host.LevelCard( MapName ).Title ?? base.Title;

	/// <summary>
	/// The picture the game shows while a multiplayer level loads. The campaign loads behind a film, so its levels have the
	/// picture the list of missions shows for them. Failing both, the level's overhead map.
	/// </summary>
	protected override Texture GetThumbnail()
	{
		var map = MapName;
		return (Host.LevelCard( map ).Picture is { } card ? Host.LoadImage( card ) : null)
			?? (LevelPictures.TryGetValue( map, out var picture ) ? Host.LoadImage( picture ) : null)
			?? Host.LoadImage( "loadscreen_" + map ) ?? Host.LoadImage( "mw2_" + map ) ?? Host.LoadImage( map ) ?? Host.LoadImage( "compass_map_" + map );
	}

	protected override void BuildScene()
	{
		_models.Clear();
		_mended.Clear();
		_triggers = [];
		// assets are read from the level's own zone where it has them; this stays set for resources loaded afterwards
		Host.PreferredZone = zoneName;

		// what levels share is opened meanwhile: the level's models, sounds and effects go on to ask for it
		var shared = new IWGameMount.SideRead( () => Host.GetZone( zoneName.StartsWith( "mp_", StringComparison.OrdinalIgnoreCase ) ? Host.MultiplayerZone : Host.CampaignZone ) );
		var loaded = Host.GetZone( zoneName );
		if ( loaded is null || !loaded.Assets.TryGetValue( IWGameMount.Key( XAssetType.GfxWorld, worldName ), out var address ) ) return;
		var zone = loaded.Zone;

		ClipMapData clip = null;
		List<Dictionary<string, string>> entities = [];
		var rest = new IWGameMount.SideRead( () =>
		{
			foreach ( var (type, at) in zone.Loaded )
			{
				if ( type is XAssetType.ClipMap or XAssetType.ClipMapPvs ) clip ??= zone.ReadClipMap( at );
				else if ( type == XAssetType.MapEnts && entities.Count == 0 )
				{
					entities = ParseEntities( zone.ReadMapEnts( at ) );
					_triggers = zone.ReadTriggerBoxes( at );
				}
			}
		} );
		var world = zone.ReadWorld( address );
		if ( rest.Finish() is { } error ) throw new ZoneException( $"{zoneName}: {error.Message}" );
		// a level can do without it: whatever needs it asks again
		if ( shared.Finish() is { } missing ) Log.Warning( $"{missing.Message}" );

		// what only a game mode uses (bomb sites, flags, headquarters, the old school pickups) the game keeps hidden until
		// that mode starts; there are no modes here, so it is left out. So are the pieces of an exploder (a bomb site's wrecked
		// crates), which the game hides until the exploder is set off, what the level deletes as it starts, and whatever a
		// left-out entity points at.
		var gone = entities.Where( e => !string.IsNullOrEmpty( e.GetValueOrDefault( "script_gameobjectname" ) )
			|| e.GetValueOrDefault( "targetname" ) is "oldschool_pickup" or "delete_on_load" or "exploder" or "exploderchunk" ).ToHashSet();
		var targets = new Queue<string>( gone.Select( e => e.GetValueOrDefault( "target" ) ).Where( t => !string.IsNullOrEmpty( t ) ) );
		var seen = new HashSet<string>();
		while ( targets.TryDequeue( out var target ) )
		{
			if ( !seen.Add( target ) ) continue;
			foreach ( var e in entities )
				if ( e.GetValueOrDefault( "targetname" ) == target && gone.Add( e ) && e.GetValueOrDefault( "target" ) is { Length: > 0 } next )
					targets.Enqueue( next );
		}
		entities.RemoveAll( gone.Contains );
		Mend( world, entities );
		TakeMoving( world, clip, entities );
		var worldspawn = entities.FirstOrDefault( e => e.GetValueOrDefault( "classname" ) == "worldspawn" ) ?? [];

		// Brushes that entities own are stored about their entity's origin, and belong in the level only where the entity is
		// a piece of it rather than a trigger. None of the game's are turned.
		// A fuel barrel points at the brush that stops players walking into it, which goes when it blows up; the barrel is
		// solid itself here, and the brush would stay behind and stop what is meant for the barrel.
		var barrelClips = entities.Where( IsBarrel ).Select( e => e.GetValueOrDefault( "target" ) ).Where( t => !string.IsNullOrEmpty( t ) ).ToHashSet();
		var brushModels = new Dictionary<int, Vector3>();
		foreach ( var e in entities )
			if ( !barrelClips.Contains( e.GetValueOrDefault( "targetname" ) ?? "" ) && e.GetValueOrDefault( "classname" ) == "script_brushmodel" && e.GetValueOrDefault( "model" ) is { Length: > 1 } m && m[0] == '*' && int.TryParse( m[1..], out int index ) )
				brushModels[index] = Floats( e.GetValueOrDefault( "origin" ), 3 ) is { } at ? ModelBuild.ToVector( at ) : Vector3.Zero;
		world.Surfaces.RemoveAll( surface => surface.BrushModel != 0 && !brushModels.ContainsKey( surface.BrushModel ) );
		NotePieces( entities );
		foreach ( var surface in world.Surfaces )
		{
			if ( surface.BrushModel == 0 || _pieces.ContainsKey( surface.BrushModel ) ) continue;
			var origin = brushModels[surface.BrushModel];
			for ( int i = 0; i < surface.Positions.Length; i++ ) surface.Positions[i] += origin[i % 3];
		}
		// What can be seen through is drawn in the order it is in here, and nothing but that says what lies on what. The game
		// goes by its materials: first what stains a river bed, then the river, then the leaves on it.
		var layers = world.Surfaces.OrderBy( s => Host.GetMaterialData( s.Material ) is { } data ? data.Order * 2 + (data.IsWater ? 0 : 1) : 0 ).ToList();
		world.Surfaces.Clear();
		world.Surfaces.AddRange( layers );
		Host.ReadImagesAhead( Materials( world, entities ) );
		try { BuildObjects( zone, address, world, clip, entities, brushModels, worldspawn ); }
		finally { Host.StopReadingAhead(); }
	}

	/// <summary>The materials of the level and its models, in the order building it comes to them.</summary>
	IEnumerable<string> Materials( WorldData world, List<Dictionary<string, string>> entities )
	{
		foreach ( var surface in world.Surfaces ) yield return surface.Material;

		var models = world.StaticModels.Select( m => m.Model )
			.Concat( entities.Where( e => e.GetValueOrDefault( "classname" ) == "script_model" ).Select( e => e.GetValueOrDefault( "model" ) ) );
		foreach ( var name in models.Where( m => !string.IsNullOrEmpty( m ) ).Distinct( StringComparer.OrdinalIgnoreCase ) )
			if ( Host.Find( XAssetType.XModel, name, out var zone, out var model ) )
				foreach ( var material in zone.ModelMaterials( model ) ) yield return material;
	}

	void BuildObjects( Zone zone, uint address, WorldData world, ClipMapData clip, List<Dictionary<string, string>> entities, Dictionary<int, Vector3> brushModels, Dictionary<string, string> worldspawn )
	{
		NoteWalked( entities );
		BuildWorld( zone, world, address );

		new GameObject( true, "collision rules" ).AddComponent<IWMapCollision>();
		BuildCollision( clip, world, brushModels, BuildGlass( zone ) );
		BuildMovingCollision( clip );
		BuildStaticModels( world );
		BuildLighting( zone, world, worldspawn );
		BuildLights( zone );
		BuildProbes( zone, address );
		var (vision, fog) = zone.ReadLook( name => Host.Has( XAssetType.RawFile, $"vision/{name}.vision" ) );
		BuildFog( fog, BuildLook( vision ) );
		// the level's own effects, where its createfx script puts them, played once the level runs
		var effects = new GameObject( true, "level effects" ).AddComponent<IWLevelEffects>();
		(effects.GameIdent, effects.Map) = (Host.Ident, zone.Name);
		var ambience = new GameObject( true, "ambience" ).AddComponent<IWAmbience>();
		(ambience.GameIdent, ambience.Map) = (Host.Ident, zone.Name);
		if ( zone.HasRain() ) new GameObject( true, "rain" ).AddComponent<IWRain>().GameIdent = Host.Ident;
		else if ( zone.HasSnow() )
		{
			var snow = new GameObject( true, "snow" ).AddComponent<IWRain>( false );
			snow.GameIdent = Host.Ident;
			snow.Snow = true;
			snow.Enabled = true;
		}

		// what walks finds its way over the level's collision; what only stops shots is not in its way
		var nav = Game.ActiveScene.NavMesh;
		nav.ExcludedBodies.Add( IWMapCollision.ModelTag );
		nav.AgentStepSize = 18;
		nav.IsEnabled = true;
		BuildLater( zone, entities, worldspawn );
		BuildWaw( zone, clip, entities );
		BuildEntities( entities );
		BuildCourse( zone, entities );
		BuildLooseObjects( zone );
	}

	readonly List<Material> _materials = [];
	readonly List<Texture> _sheets = [];
	/// <summary>The light in the level's shade, from its baked light: what lights the things the baking does not cover.</summary>
	Color _shade;

	/// <summary>
	/// The level's sheets of baked light as textures: each pairs a sheet of the sun's baked shadow with one of the rest
	/// of the light, whose top half is the light from all round and bottom half the light from one way (its alpha
	/// holding the way). From the all-round light, the light of the level's shade, for what the sheets do not cover.
	/// </summary>
	List<(Texture Light, Texture Shadow)> BakedLight( Zone zone, WorldData world )
	{
		var sheets = new List<(Texture, Texture)>();
		double r = 0, g = 0, b = 0;
		long count = 0;
		var map = IWGameMount.SafeName( worldName );
		for ( int i = 0; i < world.Lightmaps.Count; i++ )
		{
			var image = zone.ReadImage( world.Lightmaps[i].Secondary );
			var rgba = image is null || image.Cube ? null : TextureUtil.ToRgba( image );
			if ( rgba is null ) { sheets.Add( default ); continue; }

			// the game adds both halves where a surface faces the way the light comes from: their sum, roughly
			int half = rgba.Length / 2;
			for ( int p = 0; p + 3 < half; p += 4 * 7 )
			{
				float sr = (rgba[p] + rgba[p + half]) / 255f, sg = (rgba[p + 1] + rgba[p + 1 + half]) / 255f, sb = (rgba[p + 2] + rgba[p + 2 + half]) / 255f;
				if ( sr + sg + sb == 0 ) continue;
				if ( Host.LightsTruly ) { r += sr * sr; g += sg * sg; b += sb * sb; }
				else { r += Linear( sr ); g += Linear( sg ); b += Linear( sb ); }
				count++;
			}
			var light = Texture.Create( image.Width, image.Height ).WithName( $"{Host.Ident}map/{map}/light_{i}.vtex" ).WithData( rgba ).Finish();
			_sheets.Add( light );

			Texture shadow = null;
			var primary = zone.ReadImage( world.Lightmaps[i].Primary );
			if ( primary is { Cube: false } && TextureUtil.ToRgba( primary ) is { } shade )
			{
				shadow = Texture.Create( primary.Width, primary.Height ).WithName( $"{Host.Ident}map/{map}/shadow_{i}.vtex" ).WithData( shade ).Finish();
				_sheets.Add( shadow );
			}
			sheets.Add( (light, shadow) );
		}
		_shade = count > 0 ? new Color( (float)(r / count), (float)(g / count), (float)(b / count) ) : default;
		return sheets;
	}

	static float Linear( float c ) => c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );

	/// <summary>The image of how a light of a kind fades from its middle to its radius.</summary>
	Texture LightFalloff( string definition )
	{
		if ( string.IsNullOrEmpty( definition ) ) definition = "light_point_linear";
		if ( !Host.Find( XAssetType.LightDef, definition, out var zone, out var address ) ) return null;
		return Host.LoadImage( zone.LightDefImage( address ) );
	}

	void BuildWorld( Zone zone, WorldData world, uint address )
	{
		// a name outside the mount, so the saved scene finds the model again
		var builder = Model.Builder.WithName( $"{Host.Ident}map/{IWGameMount.SafeName( worldName )}" );
		var sheets = BakedLight( zone, world );
		var probes = new Dictionary<int, Texture>();
		var probeList = zone.ReadProbes( address );
		Texture Probe( int index )
		{
			if ( probes.TryGetValue( index, out var made ) ) return made;
			made = index > 0 && index < probeList.Count ? ProbeTextureLoader.GameProbe( zone, probeList[index].Image, $"{Host.Ident}map/{IWGameMount.SafeName( worldName )}/probe_{index}.vtex", true, Host.LightsTruly ) : null;
			if ( made is not null ) _sheets.Add( made );
			return probes[index] = made;
		}

		// as the level's own shader wants it: in true brightness, or as it is stored
		Vector3 Light( float[] c ) => Host.LightsTruly ? (Vector3)Host.LightColor( c[0], c[1], c[2] ) : ModelBuild.ToVector( c );
		var sun = world.HasSun ? Light( world.SunColor ) : Vector3.Zero;
		var lamps = zone.ReadLights().ToDictionary( l => l.Index );
		var materials = new Dictionary<(string, int), Material>();
		Material Baked( string name, int key )
		{
			int sheet = key < 0 ? -1 : (key >> 8 & 255) - 1, probe = key < 0 ? 0 : key & 255, main = key < 0 ? 0 : key >> 16;
			if ( Host.GetMaterialData( name ) is not { Unlit: false } data ) return null;
			// the water is lit by its probe and the sun alone
			bool water = data.IsWater;
			if ( !water && (sheet < 0 || sheet >= sheets.Count || sheets[sheet].Light is null) ) return null;
			if ( materials.TryGetValue( (name, key), out var made ) ) return made;
			var material = Host.CreateMaterial( name, $"{Host.Ident}map/{IWGameMount.SafeName( worldName )}/{IWGameMount.SafeName( name )}_{sheet}_{probe}_{main}.vmat", level: true );
			if ( material is not null )
			{
				if ( !water )
				{
					material.Set( "g_tLightmap", sheets[sheet].Light );
					if ( sheets[sheet].Shadow is { } shadow ) material.Set( "g_tLightmapPrimary", shadow );
				}
				// a surface's baked shadow is of one light: the sun, a lamp, or none at all
				var lamp = lamps.GetValueOrDefault( main );
				material.Set( "g_vSunColor", lamp?.Kind == LightKind.Sun ? sun : Vector3.Zero );
				if ( !water && lamp is { Kind: LightKind.Spot or LightKind.Omni, Radius: > 0 } )
				{
					material.Set( "g_vLamp", new Vector4( ModelBuild.ToVector( lamp.Origin ), 1 / lamp.Radius ) );
					material.Set( "g_vLampColor", Light( lamp.Color ) );
					if ( lamp.Kind == LightKind.Spot )
					{
						float scale = 1 / MathF.Max( lamp.CosInner - lamp.CosOuter, 0.0001f );
						material.Set( "g_vLampDirection", ModelBuild.ToVector( lamp.Direction ) );
						material.Set( "g_vLampCone", new Vector4( scale, -lamp.CosOuter * scale, lamp.Exponent, 1 ) );
					}
					material.Set( "g_tLampFalloff", LightFalloff( lamp.Definition ) ?? Texture.White );
				}
				material.Set( "g_vSunDirection", new Vector3( world.SunDirection[0], world.SunDirection[1], world.SunDirection[2] ).Normal );
				if ( !water && !Host.LightsTruly ) material.Set( "g_vEnvMapParms", Host.Mirror( data ) );
				if ( Probe( probe ) is { } cube )
				{
					material.Set( "g_tProbe", cube );
					material.Set( "g_flHasProbe", 1f );
				}
				_materials.Add( material );
			}
			return materials[(name, key)] = material;
		}
		BuildPieces( world, Baked );
		if ( ModelBuild.AddMeshes( Host, builder, world.Surfaces, baked: Baked ) == 0 ) return;

		var go = new GameObject( true, "world" ) { IsStatic = true };
		go.AddComponent<ModelRenderer>().Model = Keep( builder.Create() );
		BuildMoving( Baked );
	}

	/// <summary>Hulls and triangles that stop the same things and are made of the same thing.</summary>
	sealed class CollisionSet
	{
		public List<List<Vector3>> Hulls = [];
		public List<Vector3> Vertices = [];
		public List<int> Indices = [];
	}

	/// <summary>
	/// Collision comes from the level's collision map rather than from what is drawn: its brushes as convex solids, its
	/// terrain triangles, and the collision triangles of each static model. What only stops players or only stops shots,
	/// as a static model does, goes on objects of its own, tagged for traces to leave out.
	/// </summary>
	void BuildCollision( ClipMapData clip, WorldData world, Dictionary<int, Vector3> brushModels, int panes )
	{
		var sets = new Dictionary<(CollisionKind Kind, int Surface, bool Models), CollisionSet>();
		GameObject ladders = null;
		var water = new List<List<Vector3>>();
		CollisionSet Set( CollisionKind kind, int surface, bool models = false )
		{
			// only what stops shots needs to know what it is made of
			var key = (kind, kind == CollisionKind.PlayerClip ? 0 : Math.Clamp( surface, 0, Contents.SurfaceTypes.Length - 1 ), models);
			return sets.TryGetValue( key, out var set ) ? set : sets[key] = new CollisionSet();
		}

		if ( clip is not null )
		{
			foreach ( var brush in clip.Brushes )
			{
				// a pane of glass collides for itself, since it can be broken
				if ( brush.Glass > 0 && brush.Glass <= panes ) continue;
				var kind = Contents.Kind( brush.Contents );
				var origin = Vector3.Zero;
				if ( _pieces.TryGetValue( brush.Model, out var piece ) )
				{
					// what moves has its own
					if ( kind != CollisionKind.None ) piece.Add( kind, brush );
					continue;
				}
				if ( brush.Model != 0 && !brushModels.TryGetValue( brush.Model, out origin ) ) continue;
				var points = ModelBuild.Points( brush.Points ).Select( p => p + origin ).ToList();
				if ( brush.Ladder ) BuildLadder( points, ref ladders );
				if ( kind != CollisionKind.None ) Set( kind, brush.Surface ).Hulls.Add( points );
				else if ( (brush.Contents & Contents.Water) != 0 ) water.Add( points );
			}

			// the game's triangles wind the other way
			for ( int i = 0; i + 2 < clip.Indices.Length; i += 3 )
			{
				var kind = clip.TriangleKinds.Length > 0 ? clip.TriangleKinds[i / 3] : CollisionKind.Solid;
				if ( kind == CollisionKind.None ) continue;
				var solid = Set( kind, clip.TriangleSurfaces[i / 3] );
				foreach ( int corner in (int[])[i, i + 2, i + 1] )
				{
					solid.Indices.Add( solid.Vertices.Count );
					solid.Vertices.Add( ModelBuild.ToVector( clip.Vertices, clip.Indices[corner] * 3 ) );
				}
			}
		}

		BuildWater( water );

		var models = new Dictionary<string, List<(CollisionKind Kind, int Surface, float[] Triangles)>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var inst in world.StaticModels )
		{
			if ( _mended.ContainsKey( inst ) || IsBreakable( inst.Model ) || Host.IsTelevision( inst.Model ) ) continue;
			if ( !models.TryGetValue( inst.Model, out var surfaces ) )
			{
				models[inst.Model] = surfaces = [];
				if ( Host.Find( XAssetType.XModel, inst.Model, out var modelZone, out var model ) )
				{
					foreach ( var (contents, surface, triangles, _) in modelZone.ReadModelCollision( model ) )
						if ( Contents.Kind( contents ) is var kind and not (CollisionKind.None or CollisionKind.PlayerClip) ) surfaces.Add( (kind, surface, triangles) );
				}
			}
			if ( surfaces.Count == 0 ) continue;

			float scale = inst.Scale > 0 ? inst.Scale : 1;
			var origin = ModelBuild.ToVector( inst.Origin );
			var forward = ModelBuild.ToVector( inst.Axis, 0 ) * scale;
			var left = ModelBuild.ToVector( inst.Axis, 3 ) * scale;
			var up = ModelBuild.ToVector( inst.Axis, 6 ) * scale;
			foreach ( var (kind, surface, triangles) in surfaces )
			{
				var set = Set( kind, surface, true );
				for ( int i = 0; i < triangles.Length; i += 3 )
				{
					set.Indices.Add( set.Vertices.Count );
					set.Vertices.Add( origin + forward * triangles[i] + left * triangles[i + 1] + up * triangles[i + 2] );
				}
			}
		}

		foreach ( var ((kind, type, ofModels), set) in sets )
		{
			var surface = Contents.SurfaceTypes[type];
			if ( set.Hulls.Count == 0 && set.Indices.Count < 3 ) continue;
			var name = (ofModels ? "models_" : "") + kind.ToString().ToLowerInvariant();
			var builder = Model.Builder.WithName( $"{Host.Ident}map/{IWGameMount.SafeName( worldName )}_{name}_{surface}" ).WithSurface( ModelBuild.SurfaceName( type ) );
			foreach ( var hull in set.Hulls ) builder.AddCollisionHull( hull );
			if ( set.Indices.Count >= 3 ) builder.AddCollisionMesh( set.Vertices, set.Indices );

			var go = new GameObject( true, $"{(ofModels ? "model collision" : kind == CollisionKind.Solid ? "collision" : name)} ({surface})" ) { IsStatic = true };
			if ( kind == CollisionKind.PlayerClip )
			{
				go.Tags.Add( "playerclip" );
				go.AddComponent<IWPlayerClip>();
			}
			else go.AddComponent<IWSurface>().Type = type;
			if ( kind != CollisionKind.Solid && Host is WawMount ) go.AddComponent<WawReach>();
			if ( kind == CollisionKind.ShotClip ) go.Tags.Add( "bulletclip" );
			if ( ofModels || kind == CollisionKind.ShotClip ) go.Tags.Add( IWMapCollision.ModelTag );
			var collider = go.AddComponent<ModelCollider>();
			collider.Model = Keep( builder.Create() );
			collider.Static = true;
		}
	}

	/// <summary>The level's brushes of water, as a trigger that nothing is stopped by.</summary>
	void BuildWater( List<List<Vector3>> hulls )
	{
		var go = new GameObject( true, "water" ) { IsStatic = true };
		go.AddComponent<IWWater>().GameIdent = Host.Ident;
		if ( hulls.Count == 0 ) return;
		go.Tags.Add( IWWater.Tag, "trigger", IWMapCollision.ModelTag );
		var builder = Model.Builder.WithName( $"{Host.Ident}map/{IWGameMount.SafeName( worldName )}_water" );
		foreach ( var hull in hulls ) builder.AddCollisionHull( hull );
		var collider = go.AddComponent<ModelCollider>();
		collider.Model = Keep( builder.Create() );
		collider.IsTrigger = true;
		collider.Static = true;
	}

	/// <summary>How far a ladder's trigger reaches past its brush, so a player the brush has stopped is still inside it.</summary>
	const float LadderReach = 4;

	/// <summary>
	/// A ladder brush as a trigger box tagged "ladder", which the player's ladder movement climbs. The brush keeps its own
	/// collision as well, as in the game. The box is turned to fit the brush, since the side it is thin along is taken as
	/// the way a climber faces.
	/// </summary>
	void BuildLadder( List<Vector3> points, ref GameObject parent )
	{
		if ( points.Count < 4 ) return;

		// the turn about the upright that boxes the brush tightest: one of its edges lies along the box
		float bestYaw = 0, bestArea = float.MaxValue;
		for ( int a = 0; a < points.Count; a++ )
		{
			for ( int b = a + 1; b < points.Count; b++ )
			{
				var edge = (points[b] - points[a]).WithZ( 0 );
				if ( edge.Length < 1 ) continue;
				float yaw = MathF.Atan2( edge.y, edge.x ).RadianToDegree();
				var turned = BBox.FromPoints( points.Select( p => p * Rotation.FromYaw( -yaw ) ) );
				float area = turned.Size.x * turned.Size.y;
				if ( area < bestArea - 0.01f ) (bestYaw, bestArea) = (yaw, area);
			}
		}

		var rotation = Rotation.FromYaw( bestYaw );
		var bounds = BBox.FromPoints( points.Select( p => p * rotation.Inverse ) ).Grow( LadderReach );
		parent ??= new GameObject( true, "ladders" );
		var go = new GameObject( parent, true, "ladder" );
		go.Tags.Add( "ladder" );
		go.WorldRotation = rotation;
		go.WorldPosition = bounds.Center * rotation;
		var box = go.AddComponent<BoxCollider>();
		box.Scale = bounds.Size;
		box.IsTrigger = true;
		box.Static = true;
	}

	/// <summary>
	/// The lamps the level was lit with. The level's own surfaces have their light baked; these light everything else. A
	/// spot's direction is stored pointing back at it.
	/// </summary>
	void BuildLights( Zone zone )
	{
		GameObject parent = null;
		foreach ( var light in zone.ReadLights() )
		{
			if ( light.Kind is not (LightKind.Spot or LightKind.Omni) || light.Radius <= 0 ) continue;
			var color = Host.LightColor( light.Color[0], light.Color[1], light.Color[2] );
			if ( color.r + color.g + color.b <= 0.01f ) continue;

			parent ??= new GameObject( true, "lights" );
			var go = new GameObject( parent, true, light.Kind == LightKind.Spot ? "spot light" : "light" );
			go.WorldPosition = ModelBuild.ToVector( light.Origin );
			if ( light.Kind == LightKind.Spot )
			{
				var toLight = ModelBuild.ToVector( light.Direction );
				if ( toLight.Length > 0.01f ) go.WorldRotation = Rotation.LookAt( -toLight.Normal );
				var spot = go.AddComponent<SpotLight>();
				spot.LightColor = color;
				IWLight.Fade( spot, light.Radius, Host is WawMount ? LightFalloff( light.Definition ) : null );
				spot.ConeOuter = MathF.Acos( Math.Clamp( light.CosOuter, -1, 1 ) ).RadianToDegree();
				spot.ConeInner = MathF.Acos( Math.Clamp( light.CosInner, -1, 1 ) ).RadianToDegree();
				spot.Shadows = light.Shadows;
			}
			else
			{
				var point = go.AddComponent<PointLight>();
				point.LightColor = color;
				IWLight.Fade( point, light.Radius, Host is WawMount ? LightFalloff( light.Definition ) : null );
				point.Shadows = light.Shadows;
			}
		}
	}

	/// <summary>
	/// The level's reflection probes, each with the cube the game captured there. The game gives a surface its nearest
	/// probe; here each covers a box reaching toward its neighbours, and what no box reaches is shared out between them all.
	/// The first is the level's default. The sky is never a stand-in for them: it is far brighter than any probe, and
	/// whatever mirrored it in the gaps shone white.
	/// </summary>
	void BuildProbes( Zone zone, uint world )
	{
		var probes = zone.ReadProbes( world );
		var parent = new GameObject( true, "reflection probes" );

		void Add( string name, string path, Vector3 origin, BBox bounds, int priority )
		{
			var texture = Texture.Load( Host.ResourcePath( path, ".vtex" ) );
			if ( texture is null || texture.IsError ) return;
			var go = new GameObject( parent, true, name );
			go.WorldPosition = origin;
			var probe = go.AddComponent<EnvmapProbe>();
			probe.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
			probe.Texture = texture;
			probe.Bounds = bounds;
			probe.Priority = priority;
			probe.Feathering = 0.6f;
		}

		var everywhere = new BBox( new Vector3( -200000 ), new Vector3( 200000 ) );
		if ( probes.Count < 2 )
		{
			// the level has none of its own: all there is to reflect is its sky, blurred as rough surfaces show it
			Add( "sky probe", IWGameMount.ProbePath( worldName, 0 ), Vector3.Zero, everywhere, -10 );
			return;
		}

		var origins = probes.Select( p => ModelBuild.ToVector( p.Origin ) ).ToList();
		for ( int i = 1; i < probes.Count; i++ )
		{
			float nearest = 2048;
			for ( int k = 1; k < probes.Count; k++ )
				if ( k != i ) nearest = MathF.Min( nearest, origins[i].Distance( origins[k] ) );

			// far enough to meet its neighbours' boxes with room to blend into them
			float reach = Math.Clamp( nearest * 1.25f, 192, 2048 );
			Add( $"probe {i}", IWGameMount.ProbePath( worldName, i ), origins[i], new BBox( new Vector3( -reach ), new Vector3( reach ) ), 0 );
		}

		foreach ( var (i, box) in ShareOut( origins, [.. Enumerable.Range( 1, probes.Count - 1 )], everywhere ) )
			Add( $"probe {i} beyond", IWGameMount.ProbePath( worldName, i ), origins[i], new BBox( box.Mins - origins[i], box.Maxs - origins[i] ), -10 );
	}

	/// <summary>
	/// Divides a box of the world between the probes in it, half way between neighbours and always across the way they are
	/// spread furthest, until each has a part to itself. Every place is then in one part, that of a probe near it.
	/// </summary>
	internal static IEnumerable<(int Probe, BBox Box)> ShareOut( List<Vector3> origins, List<int> among, BBox box )
	{
		if ( among.Count == 1 ) return [(among[0], box)];
		float Along( int probe, int axis ) => origins[probe][axis];
		int across = Enumerable.Range( 0, 3 ).MaxBy( axis => among.Max( p => Along( p, axis ) ) - among.Min( p => Along( p, axis ) ) );
		among = [.. among.OrderBy( p => Along( p, across ) )];

		// the widest gap between neighbours, so that those close together stay together the longest
		int cut = Enumerable.Range( 1, among.Count - 1 ).MaxBy( i => Along( among[i], across ) - Along( among[i - 1], across ) );
		float middle = (Along( among[cut - 1], across ) + Along( among[cut], across )) / 2;
		Vector3 low = box.Maxs, high = box.Mins;
		low[across] = high[across] = middle;
		return [.. ShareOut( origins, among[..cut], new BBox( box.Mins, low ) ), .. ShareOut( origins, among[cut..], new BBox( high, box.Maxs ) )];
	}

	/// <summary>
	/// The picture as the game finishes it: shown at the brightness it was drawn at, with no adjusting to how dark the
	/// view is (which made the game's dim levels glow), and graded and glowing by the level's settings in its vision file.
	/// </summary>
	GameObject BuildLook( string vision )
	{
		var go = new GameObject( true, "look" );
		var volume = go.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		volume.Priority = 10;
		var tone = go.AddComponent<Tonemapping>();
		tone.Mode = Tonemapping.TonemappingMode.Linear;
		tone.AutoExposureEnabled = false;

		// The game's only glow is its vision file's. Sandbox's camera has a bloom of its own, which takes in the whole picture
		// however dim and counts on a tone curve to hold it back: cut off at white as here, a muzzle flash became a white ball
		// over half the screen.
		go.AddComponent<Bloom>().Strength = 0;

		var look = go.AddComponent<IWFilm>();
		look.GameIdent = Host.Ident;
		look.LevelVision = vision ?? "default";
		look.Apply( Host );
		return go;
	}

	/// <summary>
	/// The game's fog hides 1 - 2^-t of what is t halfway distances past its start, towards a colour given as stored. The
	/// level's own shaders mix it as the game does: in stored colour for Call of Duty 4, and since in true brightness, as the
	/// engine mixes its own. The game's sky is never fogged.
	/// </summary>
	void BuildFog( FogData level, GameObject look )
	{
		if ( level is null ) return;
		var fog = look.AddComponent<Fog>();
		fog.Mode = FogMode.Exponential;
		fog.ColorSource = FogColorSource.Constant;
		fog.Color = new Color( Linear( level.Color[0] ), Linear( level.Color[1] ), Linear( level.Color[2] ) );
		fog.StartDistance = level.Start;
		fog.AttenuationDistance = level.Halfway / MathF.Log( 2 );
		fog.MaximumOpacity = level.MaxOpacity;
		fog.SunLightingEnabled = false;
		fog.SkyBlurDistanceEnabled = false;
		fog.SkyAffect = 0;
		if ( level.HalfHeight > 0 ) BuildLowFog( level, fog );
	}

	/// <summary>The furthest the game draws what is too slight to cast a shadow worth having.</summary>
	const float SlightReach = 3500;

	void BuildStaticModels( WorldData world )
	{
		if ( world.StaticModels.Count == 0 ) return;
		var parent = new GameObject( true, "static models" ) { IsStatic = true };
		var models = new Dictionary<string, Model>( StringComparer.OrdinalIgnoreCase );

		foreach ( var inst in world.StaticModels )
		{
			var model = GetModel( models, inst.Model );
			if ( model is null ) continue;

			var forward = new Vector3( inst.Axis[0], inst.Axis[1], inst.Axis[2] );
			var up = new Vector3( inst.Axis[6], inst.Axis[7], inst.Axis[8] );
			var mended = _mended.GetValueOrDefault( inst );
			// the game's scenery never breaks, but a television that is scenery looks just like the ones that do
			bool screen = Host.IsTelevision( inst.Model ), breaks = screen || mended is not null || IsBreakable( inst.Model );
			var go = new GameObject( breaks ? null : parent, true, inst.Model ) { IsStatic = !breaks };
			go.WorldPosition = new Vector3( inst.Origin[0], inst.Origin[1], inst.Origin[2] );
			go.WorldRotation = Rotation.LookAt( forward, up );
			if ( inst.Scale > 0 && MathF.Abs( inst.Scale - 1 ) > 0.001f ) go.WorldScale = inst.Scale;
			if ( mended is not null )
			{
				go.NetworkMode = NetworkMode.Object;
				go.Tags.Add( IWMapCollision.ModelTag );
				IWProps.Build( go, Host.Ident, PropKind.Vehicle, mended, inst.Model, false, movable: false );
				continue;
			}
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			// What the game stops drawing a little way off is grass, flowers and stones. The one shadow worth having from
			// such a thing falls on the ground under it, and the ground's shade is baked: it casts none here.
			if ( ModelBuild.Reach( model ) is > 0 and <= SlightReach ) renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			if ( !breaks ) continue;
			go.NetworkMode = NetworkMode.Object;
			go.Tags.Add( IWMapCollision.ModelTag );
			if ( !screen ) go.Tags.Add( "debris" );
			IWProps.Build( go, Host.Ident, screen ? PropKind.Television : PropKind.Breakable, inst.Model, inst.Model, false, movable: false );
		}
	}

	/// <summary>
	/// Whether something placed as scenery is one of the plates, melons or suitcases that break where a level leaves them
	/// loose. The game's scenery never breaks, but nothing tells the two apart to look at, so here both do.
	/// </summary>
	bool IsBreakable( string model ) =>
		(model.StartsWith( "com_plate_round", StringComparison.OrdinalIgnoreCase ) || model.StartsWith( "me_fruit_watermelon", StringComparison.OrdinalIgnoreCase ) || model.StartsWith( "ap_luggage", StringComparison.OrdinalIgnoreCase ))
		&& Host.GetBreakable( model ) is not null;

	Model GetModel( Dictionary<string, Model> models, string name )
	{
		if ( models.TryGetValue( name, out var model ) ) return model;
		if ( Host.Has( XAssetType.XModel, name ) )
			model = Model.Load( Host.ResourcePath( Host.ModelPath( name ), ".vmdl" ) );
		if ( model is not null && model.IsError ) model = null;
		return models[name] = model;
	}

	/// <summary>One of the trees, bushes or fans the level's scripts keep moving, with the animation it asks for or any of its model's.</summary>
	bool AddSwaying( GameObject go, Model model, string name, string wanted, bool multiplayer )
	{
		if ( Host.Sway( name ) is not { } sway ) return false;
		var anims = (multiplayer && sway.Multiplayer.Count > 0 ? sway.Multiplayer : sway.Campaign).Where( a => Host.Has( XAssetType.XAnim, a ) ).ToList();
		if ( anims.Count == 0 ) return false;

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.UseAnimGraph = false;
		renderer.Model = model;
		renderer.Sequence.Name = anims.Find( a => a.Equals( wanted, StringComparison.OrdinalIgnoreCase ) ) ?? Random.Shared.FromList( anims );
		renderer.Sequence.Looping = true;
		// the campaign's wind is a slow one (_animatedmodels.gsc)
		if ( !multiplayer && sway.Still is not null ) renderer.PlaybackRate = Random.Shared.Float( 0.4f, 0.6f );
		go.AddComponent<IWSway>();
		AddCollider( go, model );
		return true;
	}

	static void AddModel( GameObject go, Model model )
	{
		go.AddComponent<ModelRenderer>().Model = model;
		AddCollider( go, model );
	}

	static void AddCollider( GameObject go, Model model )
	{
		var collider = go.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Static = true;
	}

	void BuildLighting( Zone zone, WorldData world, Dictionary<string, string> worldspawn )
	{
		if ( world.HasSun )
		{
			// the sun the game lights with is the first of the level's lights; the world keeps a dimmer copy
			// the sun the level's shaders light with
			var sun = world.SunColor;
			var toSun = new Vector3( world.SunDirection[0], world.SunDirection[1], world.SunDirection[2] );
			if ( toSun.Length > 0.01f )
			{
				var go = new GameObject( true, "sun" );
				go.WorldRotation = Rotation.LookAt( -toSun.Normal );
				var light = go.AddComponent<DirectionalLight>();
				light.Shadows = true;
				light.LightColor = Host.LightColor( sun[0], sun[1], sun[2] );
			}
		}

		var tint = Floats( worldspawn.GetValueOrDefault( "_color" ), 3 ) ?? [1, 1, 1];
		var ambient = new GameObject( true, "ambient" );
		// The shade is lit by what the game baked: the level's surfaces take it from their sheets, and everything else
		// is given its average. A level with nothing baked has only its flat light.
		float flat = (Floats( worldspawn.GetValueOrDefault( "ambient" ), 1 ) ?? [0])[0];
		ambient.AddComponent<AmbientLight>().Color = _shade.r + _shade.g + _shade.b > 0 ? _shade.WithAlpha( 1 ) : Host.LightColor( tint[0] * flat, tint[1] * flat, tint[2] * flat );

		if ( BuildSkyModel( worldspawn ) ) return;
		if ( Host.LoadImage( world.SkyImage ) is not null && Material.Load( Host.ResourcePath( IWGameMount.SkyPath( worldName ), ".vmat" ) ) is { } material )
		{
			var sky = new GameObject( true, "sky" );
			var box = sky.AddComponent<SkyBox2D>();
			box.SkyMaterial = material;

			// the sky lights the level through a probe made from it, blurred for rough surfaces
			box.SkyIndirectLighting = false;
		}
	}

	static bool IsBarrel( Dictionary<string, string> e ) => e.GetValueOrDefault( "classname" ) == "script_model"
		&& (e.GetValueOrDefault( "targetname" ) == "explodable_barrel" || e.GetValueOrDefault( "script_noteworthy" ) == "explodable_barrel");

	void BuildEntities( List<Dictionary<string, string>> entities )
	{
		var models = new Dictionary<string, Model>( StringComparer.OrdinalIgnoreCase );
		// the multiplayer levels' scripts are their own
		bool multiplayer = zoneName.StartsWith( "mp_", StringComparison.OrdinalIgnoreCase );
		bool deathmatch = entities.Any( e => e.GetValueOrDefault( "classname" ) == "mp_dm_spawn" );

		foreach ( var e in entities )
		{
			var classname = e.GetValueOrDefault( "classname" ) ?? "";
			var origin = Floats( e.GetValueOrDefault( "origin" ), 3 ) ?? [0, 0, 0];
			var angles = Floats( e.GetValueOrDefault( "angles" ), 3 ) ?? [0, 0, 0];
			var position = new Vector3( origin[0], origin[1], origin[2] );

			bool spawn = classname == "info_player_start" || (deathmatch ? classname == "mp_dm_spawn" : classname.StartsWith( "mp_" ) && classname.Contains( "spawn" ));
			if ( spawn )
			{
				var go = new GameObject( true, classname );
				go.WorldPosition = position;
				go.WorldRotation = Rotation.FromYaw( angles[1] );
				go.AddComponent<SpawnPoint>();
			}
			else if ( classname == "script_model" && e.GetValueOrDefault( "model" ) is { Length: > 0 } modelName )
			{
				var model = GetModel( models, modelName );
				if ( model is null ) continue;
				var go = new GameObject( true, modelName );
				go.WorldPosition = position;
				go.WorldRotation = new Angles( angles[0], angles[1], angles[2] ).ToRotation();

				// a barrel stops players itself, its brush being left out above
				if ( !IsBarrel( e ) ) go.Tags.Add( IWMapCollision.ModelTag );

				// what the game's scripts let be destroyed is built to be: its vehicles, fuel barrels and televisions
				var targetname = e.GetValueOrDefault( "targetname" );
				if ( (Host.Engine >= 4 || targetname == "destructible") && e.GetValueOrDefault( "destructible_type" ) is { } destructible && Host.GetDestructible( destructible, multiplayer ) is not null )
					IWProps.Build( go, Host.Ident, PropKind.Vehicle, destructible, modelName, multiplayer, movable: false );
				else if ( IsBarrel( e ) )
					IWProps.Build( go, Host.Ident, PropKind.Barrel, modelName, modelName, multiplayer, movable: false );
				else if ( targetname == "interactive_tv" )
					IWProps.Build( go, Host.Ident, PropKind.Television, modelName, modelName, multiplayer, movable: false );
				else if ( targetname == "animated_model" && AddSwaying( go, model, modelName, e.GetValueOrDefault( "animation" ), multiplayer ) ) continue;
				else { AddModel( go, model ); continue; }
				// what can be destroyed is the host's to destroy, for everyone
				go.NetworkMode = NetworkMode.Object;
			}
		}
	}

	/// <summary>
	/// The loose things a level leaves about: clutter that lies still until something knocks it, and things that break.
	/// Physics has each from the start, asleep.
	/// </summary>
	void BuildLooseObjects( Zone zone )
	{
		GameObject parent = null;
		foreach ( var (type, address) in zone.Loaded )
		{
			if ( type is not (XAssetType.ClipMap or XAssetType.ClipMapPvs) ) continue;
			foreach ( var ent in zone.ReadDynEnts( address ) )
			{
				if ( !Host.Has( XAssetType.XModel, ent.Model ) ) continue;
				parent ??= new GameObject( true, "loose objects" );
				// a thing that breaks is broken by the host for everyone; clutter is only knocked about, by each for themselves
				var go = new GameObject( ent.Breaks ? null : parent, true, ent.Model );
				if ( ent.Breaks ) go.NetworkMode = NetworkMode.Object;
				go.WorldPosition = ModelBuild.ToVector( ent.Origin );
				go.WorldRotation = ModelBuild.ToRotation( ent.Rotation );
				go.Tags.Add( "debris", IWMapCollision.ModelTag );
				IWProps.Build( go, Host.Ident, PropKind.Breakable, ent.Model, ent.Model, false, movable: false );
				var prop = go.GetComponent<IWBreakable>();
				// clutter does not break: it has no health to lose
				prop.BreakHealth = ent.Breaks ? Math.Max( ent.Health, 1 ) : float.MaxValue;
				prop.BreakFx = ent.DestroyFx;
			}
			break;
		}
	}

	internal static float[] Floats( string text, int count )
	{
		if ( string.IsNullOrWhiteSpace( text ) ) return null;
		var parts = text.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( parts.Length < count ) return null;
		var values = new float[count];
		for ( int i = 0; i < count; i++ )
			if ( !float.TryParse( parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i] ) ) return null;
		return values;
	}

	/// <summary>Entities are blocks of quoted key and value pairs in braces.</summary>
	internal static List<Dictionary<string, string>> ParseEntities( string text )
	{
		var list = new List<Dictionary<string, string>>();
		Dictionary<string, string> current = null;
		string key = null;
		int i = 0;
		while ( i < text.Length )
		{
			char c = text[i];
			if ( c == '{' ) { current = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase ); key = null; i++; }
			else if ( c == '}' ) { if ( current is not null ) list.Add( current ); current = null; i++; }
			else if ( c == '"' )
			{
				int end = text.IndexOf( '"', i + 1 );
				if ( end < 0 ) break;
				var token = text[(i + 1)..end];
				if ( current is not null )
				{
					if ( key is null ) key = token;
					else { current[key] = token; key = null; }
				}
				i = end + 1;
			}
			else i++;
		}
		return list;
	}
}

/// <summary>The sky of a level: its world's sky cube on the engine's sky shader.</summary>
sealed class SkyLoader( string zoneName, string worldName ) : ResourceLoader<IWGameMount>
{
	protected override object Load()
	{
		var loaded = Host.GetZone( zoneName );
		if ( loaded is null || !loaded.Assets.TryGetValue( IWGameMount.Key( XAssetType.GfxWorld, worldName ), out var address ) ) return null;
		var cube = Host.LoadImage( loaded.Zone.SkyImage( address ) );
		if ( cube is null ) return null;
		var material = Material.Create( Path, "sky" );
		material?.Set( "g_tSkyTexture", cube );
		material?.Set( "SkyTexture", cube );
		return material;
	}
}
