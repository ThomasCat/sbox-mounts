using IW4.Formats;
using System.Globalization;
using Sandbox.Rendering;

namespace IW4;

/// <summary>
/// A level: the world's surfaces as one model, its collision, its static models, the sun and sky, and spawn points and
/// script models from its entities.
/// </summary>
sealed class MapLoader( string zoneName, string worldName ) : SceneLoader<Mw2Mount>
{
	// the saved scene refers to the models built here by name: they have to outlive the building of it
	readonly List<Model> _models = [];
	/// <summary>The scenery that stands for something broken, or is a television, and the destructible each is here instead.</summary>
	readonly Dictionary<StaticModelData, string> _mended = [];
	List<(float[] Min, float[] Max)> _triggers = [];

	Model Keep( Model model )
	{
		if ( model is not null ) _models.Add( model );
		return model;
	}

	/// <summary>The campaign and special ops levels whose picture in the mission list is not under the level's own name.</summary>
	static readonly Dictionary<string, string> LevelPictures = new( StringComparer.OrdinalIgnoreCase )
	{
		["ending"] = "mw2_af_chase",
		["iw4_credits"] = "mw2_museum",
		["co_hunted"] = "so_ac130_co_hunted",
		["so_bridge"] = "so_crossing_so_bridge",
		["so_ghillies"] = "so_hidden_so_ghillies",
	};

	/// <summary>
	/// The picture the game shows while a multiplayer level loads. The campaign loads behind a film, so its levels have the
	/// picture the list of missions shows for them. Failing both, the level's overhead map.
	/// </summary>
	protected override Texture GetThumbnail()
	{
		var map = PathUtil.StripExtension( worldName );
		map = map[(map.LastIndexOf( '/' ) + 1)..];
		return Host.LoadImage( "loadscreen_" + map ) ?? Host.LoadImage( LevelPictures.GetValueOrDefault( map, "mw2_" + map ) ) ?? Host.LoadImage( "compass_map_" + map );
	}

	protected override void BuildScene()
	{
		_models.Clear();
		_mended.Clear();
		_triggers = [];
		// assets are read from the level's own zone where it has them; this stays set for resources loaded afterwards
		Host.PreferredZone = zoneName;

		// what levels share is opened meanwhile: the level's models, sounds and effects go on to ask for it
		var shared = new Mw2Mount.SideRead( () => Host.GetZone( zoneName.StartsWith( "mp_", StringComparison.OrdinalIgnoreCase ) ? Mw2Mount.MultiplayerZone : Mw2Mount.CampaignZone ) );
		var loaded = Host.GetZone( zoneName );
		if ( loaded is null || !loaded.Assets.TryGetValue( Mw2Mount.Key( XAssetType.GfxWorld, worldName ), out var address ) ) return;
		var zone = loaded.Zone;

		ClipMapData clip = null;
		List<Dictionary<string, string>> entities = [];
		var rest = new Mw2Mount.SideRead( () =>
		{
			foreach ( var (type, at) in zone.Loaded )
			{
				if ( type is XAssetType.ClipMapSp or XAssetType.ClipMapMp ) clip ??= ZoneReader.ReadClipMap( zone, at );
				else if ( type == XAssetType.MapEnts && entities.Count == 0 )
				{
					entities = ParseEntities( ZoneReader.ReadMapEnts( zone, at ) );
					_triggers = ZoneReader.ReadTriggerBoxes( zone, at );
				}
			}
		} );
		var world = ZoneReader.ReadWorld( zone, address );
		if ( rest.Finish() is { } error ) throw new ZoneException( $"{zoneName}: {error.Message}" );
		// a level can do without it: whatever needs it asks again
		if ( shared.Finish() is { } missing ) Log.Warning( $"{missing.Message}" );

		// what only a game mode uses (bomb sites, flags, headquarters) the game keeps hidden until
		// that mode starts; there are no modes here, so it is left out. So are the pieces of an exploder (a bomb site's wrecked
		// crates), which the game hides until the exploder is set off, what the level deletes as it starts, and whatever a left-out entity points at.
		var gone = entities.Where( e => !string.IsNullOrEmpty( e.GetValueOrDefault( "script_gameobjectname" ) )
			|| e.GetValueOrDefault( "targetname" ) is "delete_on_load" or "exploder" or "exploderchunk" ).ToHashSet();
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
		foreach ( var surface in world.Surfaces )
		{
			if ( surface.BrushModel == 0 ) continue;
			var origin = brushModels[surface.BrushModel];
			for ( int i = 0; i < surface.Positions.Length; i++ ) surface.Positions[i] += origin[i % 3];
		}
		Host.ReadImagesAhead( Materials( world, entities ) );
		try { BuildObjects( zone, address, world, clip, entities, brushModels, worldspawn ); }
		finally { Host.StopReadingAhead(); }
	}

	/// <summary>Swaps what the level places already broken for the destructible it was, whole, and has its televisions break.</summary>
	void Mend( WorldData world, List<Dictionary<string, string>> entities )
	{
		// a type can start as more than one model (a screen that is on or off): the one this level has most of
		var starts = entities.Where( e => e.GetValueOrDefault( "destructible_type" ) is { Length: > 0 } && e.GetValueOrDefault( "model" ) is { Length: > 0 } )
			.GroupBy( e => e["destructible_type"], StringComparer.OrdinalIgnoreCase )
			.ToDictionary( t => t.Key, t => t.GroupBy( e => e["model"], StringComparer.OrdinalIgnoreCase ).OrderByDescending( m => m.Count() ).First().Key, StringComparer.OrdinalIgnoreCase );

		foreach ( var inst in world.StaticModels )
		{
			if ( Host.GetScreen( inst.Model ) is { } screen ) _mended[inst] = screen;
			if ( Host.GetMended( inst.Model ) is not { } whole ) continue;
			inst.Model = starts.GetValueOrDefault( whole.Type, whole.Model );
			_mended[inst] = whole.Type;
		}
		// those the level's scripts have no name for are scenery as well
		foreach ( var e in entities )
		{
			if ( e.GetValueOrDefault( "classname" ) != "script_model" || e.ContainsKey( "targetname" ) || e.ContainsKey( "destructible_type" ) ) continue;
			if ( Host.GetMended( e.GetValueOrDefault( "model" ) ) is not { } whole ) continue;
			e["model"] = starts.GetValueOrDefault( whole.Type, whole.Model );
			e["destructible_type"] = whole.Type;
		}
	}

	/// <summary>The materials of the level and its models, in the order building it comes to them.</summary>
	IEnumerable<string> Materials( WorldData world, List<Dictionary<string, string>> entities )
	{
		foreach ( var surface in world.Surfaces ) yield return surface.Material;

		var models = world.StaticModels.Select( m => m.Model )
			.Concat( entities.Where( e => e.GetValueOrDefault( "classname" ) == "script_model" ).Select( e => e.GetValueOrDefault( "model" ) ) );
		foreach ( var name in models.Where( m => !string.IsNullOrEmpty( m ) ).Distinct( StringComparer.OrdinalIgnoreCase ) )
			if ( Host.Find( XAssetType.XModel, name, out var zone, out var model ) )
				foreach ( var material in ZoneReader.ModelMaterials( zone, model ) ) yield return material;
	}

	void BuildObjects( Zone zone, uint address, WorldData world, ClipMapData clip, List<Dictionary<string, string>> entities, Dictionary<int, Vector3> brushModels, Dictionary<string, string> worldspawn )
	{
		BuildWorld( zone, world, address );

		new GameObject( true, "collision rules" ).AddComponent<Mw2MapCollision>();
		BuildCollision( clip, world, brushModels, BuildGlass( zone ) );
		BuildStaticModels( world );
		BuildLighting( zone, world, worldspawn );
		BuildLights( zone );
		BuildProbes( zone, address );
		var (vision, fog) = ZoneReader.ReadLook( zone, name => Host.Has( XAssetType.RawFile, $"vision/{name}.vision" ) );
		BuildFog( fog, BuildLook( vision ) );
		// the level's own effects, where its createfx script puts them, played once the level runs
		new GameObject( true, "level effects" ).AddComponent<Mw2LevelEffects>().Map = zone.Name;
		new GameObject( true, "ambience" ).AddComponent<Mw2Ambience>().Map = zone.Name;
		if ( ZoneReader.HasRain( zone ) ) new GameObject( true, "rain" ).AddComponent<Mw2Rain>();
		else if ( ZoneReader.HasSnow( zone ) )
		{
			var snow = new GameObject( true, "snow" ).AddComponent<Mw2Rain>( false );
			snow.Snow = true;
			snow.Enabled = true;
		}

		// what walks finds its way over the level's collision; what only stops shots is not in its way
		var nav = Game.ActiveScene.NavMesh;
		nav.ExcludedBodies.Add( Mw2MapCollision.ModelTag );
		nav.AgentStepSize = 18;
		nav.IsEnabled = true;
		Mw2MapInfo.Build( zone.Name, entities, worldspawn );
		BuildVendingMachines( entities );
		BuildEntities( entities );
		BuildTriggers( entities );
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
		var map = Mw2Mount.SafeName( worldName );
		for ( int i = 0; i < world.Lightmaps.Count; i++ )
		{
			var image = ZoneReader.ReadImage( zone, world.Lightmaps[i].Secondary );
			var rgba = image is null || image.Cube ? null : TextureUtil.ToRgba( image );
			if ( rgba is null ) { sheets.Add( default ); continue; }

			// the game adds both halves where a surface faces the way the light comes from: their sum, roughly
			int half = rgba.Length / 2;
			for ( int p = 0; p + 3 < half; p += 4 * 7 )
			{
				float sr = (rgba[p] + rgba[p + half]) / 255f, sg = (rgba[p + 1] + rgba[p + 1 + half]) / 255f, sb = (rgba[p + 2] + rgba[p + 2 + half]) / 255f;
				if ( sr + sg + sb == 0 ) continue;
				r += sr * sr; g += sg * sg; b += sb * sb;
				count++;
			}
			var light = Texture.Create( image.Width, image.Height ).WithName( $"mw2map/{map}/light_{i}.vtex" ).WithData( rgba ).Finish();
			_sheets.Add( light );

			Texture shadow = null;
			var primary = ZoneReader.ReadImage( zone, world.Lightmaps[i].Primary );
			if ( primary is { Cube: false } && TextureUtil.ToRgba( primary ) is { } shade )
			{
				shadow = Texture.Create( primary.Width, primary.Height ).WithName( $"mw2map/{map}/shadow_{i}.vtex" ).WithData( shade ).Finish();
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
		return Host.LoadImage( ZoneReader.NameOf( zone, XAssetType.Image, zone.U32( address + 4 ) ) );
	}

	void BuildWorld( Zone zone, WorldData world, uint address )
	{
		// a name outside the mount, so the saved scene finds the model again
		var builder = Model.Builder.WithName( $"mw2map/{Mw2Mount.SafeName( worldName )}" );
		var sheets = BakedLight( zone, world );
		var probes = new Dictionary<int, Texture>();
		var probeList = ZoneReader.ReadProbes( zone, address );
		Texture Probe( int index )
		{
			if ( probes.TryGetValue( index, out var made ) ) return made;
			made = index > 0 && index < probeList.Count ? ProbeTextureLoader.GameProbe( zone, probeList[index].Image, $"mw2map/{Mw2Mount.SafeName( worldName )}/probe_{index}.vtex", false ) : null;
			if ( made is not null ) _sheets.Add( made );
			return probes[index] = made;
		}

		var sun = world.HasSun ? LightColor( world.SunColor[0], world.SunColor[1], world.SunColor[2] ) : Color.Black;
		var lamps = ZoneReader.ReadLights( zone ).ToDictionary( l => l.Index );
		var materials = new Dictionary<(string, int), Material>();
		Material Baked( string name, int key )
		{
			int sheet = key < 0 ? -1 : (key >> 8 & 255) - 1, probe = key < 0 ? 0 : key & 255, main = key < 0 ? 0 : key >> 16;
			if ( Host.GetMaterialData( name ) is not { Unlit: false } data ) return null;
			// the water is lit by its probe and the sun alone
			bool water = data.IsWater;
			if ( !water && (sheet < 0 || sheet >= sheets.Count || sheets[sheet].Light is null) ) return null;
			if ( materials.TryGetValue( (name, key), out var made ) ) return made;
			var material = Host.CreateMaterial( name, $"mw2map/{Mw2Mount.SafeName( worldName )}/{Mw2Mount.SafeName( name )}_{sheet}_{probe}_{main}.vmat", level: true );
			if ( material is not null )
			{
				if ( !water )
				{
					material.Set( "g_tLightmap", sheets[sheet].Light );
					if ( sheets[sheet].Shadow is { } shadow ) material.Set( "g_tLightmapPrimary", shadow );
				}
				// a surface's baked shadow is of one light: the sun, a lamp, or none at all
				var lamp = lamps.GetValueOrDefault( main );
				material.Set( "g_vSunColor", water || lamp?.Kind == LightKind.Sun ? new Vector3( sun.r, sun.g, sun.b ) : Vector3.Zero );
				if ( !water && lamp is { Kind: LightKind.Spot or LightKind.Omni, Radius: > 0 } )
				{
					material.Set( "g_vLamp", new Vector4( ModelBuild.ToVector( lamp.Origin ), 1 / lamp.Radius ) );
					var glow = LightColor( lamp.Color[0], lamp.Color[1], lamp.Color[2] );
					material.Set( "g_vLampColor", new Vector3( glow.r, glow.g, glow.b ) );
					if ( lamp.Kind == LightKind.Spot )
					{
						float scale = 1 / MathF.Max( lamp.CosInner - lamp.CosOuter, 0.0001f );
						material.Set( "g_vLampDirection", ModelBuild.ToVector( lamp.Direction ) );
						material.Set( "g_vLampCone", new Vector4( scale, -lamp.CosOuter * scale, lamp.Exponent, 1 ) );
					}
					material.Set( "g_tLampFalloff", LightFalloff( lamp.Definition ) ?? Texture.White );
				}
				material.Set( "g_vSunDirection", new Vector3( world.SunDirection[0], world.SunDirection[1], world.SunDirection[2] ).Normal );
				if ( water ) material.Set( "g_vEnvMapParms", Mw2Mount.Mirror( data ) );
				if ( Probe( probe ) is { } cube )
				{
					material.Set( "g_tProbe", cube );
					material.Set( "g_flHasProbe", 1f );
				}
				_materials.Add( material );
			}
			return materials[(name, key)] = material;
		}
		if ( ModelBuild.AddMeshes( Host, builder, world.Surfaces, baked: Baked ) == 0 ) return;

		var go = new GameObject( true, "world" ) { IsStatic = true };
		go.AddComponent<ModelRenderer>().Model = Keep( builder.Create() );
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
				if ( brush.Model != 0 && !brushModels.TryGetValue( brush.Model, out origin ) ) continue;
				var points = ModelBuild.Points( brush.Points ).Select( p => p + origin ).ToList();
				if ( brush.Ladder ) BuildLadder( points, ref ladders );
				if ( kind != CollisionKind.None ) Set( kind, brush.Surface ).Hulls.Add( points );
			}

			// the game's triangles wind the other way
			for ( int i = 0; i + 2 < clip.Indices.Length; i += 3 )
			{
				if ( clip.TriangleKinds[i / 3] == CollisionKind.None ) continue;
				var solid = Set( clip.TriangleKinds[i / 3], clip.TriangleSurfaces[i / 3] );
				foreach ( int corner in (int[])[i, i + 2, i + 1] )
				{
					solid.Indices.Add( solid.Vertices.Count );
					solid.Vertices.Add( ModelBuild.ToVector( clip.Vertices, clip.Indices[corner] * 3 ) );
				}
			}
		}

		var models = new Dictionary<string, List<(CollisionKind Kind, int Surface, float[] Triangles)>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var inst in world.StaticModels )
		{
			if ( _mended.ContainsKey( inst ) || IsBreakable( inst.Model ) ) continue;
			if ( !models.TryGetValue( inst.Model, out var surfaces ) )
			{
				models[inst.Model] = surfaces = [];
				if ( Host.Find( XAssetType.XModel, inst.Model, out var modelZone, out var model ) )
				{
					foreach ( var (contents, surface, triangles, _) in ZoneReader.ReadModelCollision( modelZone, model ) )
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
			var builder = Model.Builder.WithName( $"mw2map/{Mw2Mount.SafeName( worldName )}_{name}_{surface}" ).WithSurface( ModelBuild.SurfaceName( type ) );
			foreach ( var hull in set.Hulls ) builder.AddCollisionHull( hull );
			if ( set.Indices.Count >= 3 ) builder.AddCollisionMesh( set.Vertices, set.Indices );

			var go = new GameObject( true, $"{(ofModels ? "model collision" : kind == CollisionKind.Solid ? "collision" : name)} ({surface})" ) { IsStatic = true };
			if ( kind == CollisionKind.PlayerClip )
			{
				go.Tags.Add( "playerclip" );
				go.AddComponent<Mw2PlayerClip>();
			}
			else go.AddComponent<Mw2Surface>().Type = type;
			if ( kind == CollisionKind.ShotClip ) go.Tags.Add( "bulletclip" );
			if ( ofModels || kind == CollisionKind.ShotClip ) go.Tags.Add( Mw2MapCollision.ModelTag );
			var collider = go.AddComponent<ModelCollider>();
			collider.Model = Keep( builder.Create() );
			collider.Static = true;
		}
	}

	/// <summary>The level's panes of glass, each a thing of its own that can be broken. Returns how many there are.</summary>
	static int BuildGlass( Zone zone )
	{
		foreach ( var (type, address) in zone.Loaded )
		{
			if ( type != XAssetType.FxWorld ) continue;
			var panes = ZoneReader.ReadGlass( zone, address );
			foreach ( var pane in panes )
			{
				var go = new GameObject( true, "glass" ) { NetworkMode = NetworkMode.Object };
				go.WorldPosition = ModelBuild.ToVector( pane.Origin );
				go.WorldRotation = ModelBuild.ToRotation( pane.Rotation );
				var glass = go.AddComponent<Mw2Glass>();
				glass.PaneMaterial = pane.Material;
				glass.CrackedMaterial = pane.Cracked;
				glass.HalfThickness = pane.HalfThickness;
				glass.Corners = pane.Corners.Select( c => new Vector2( c.X, c.Y ) ).ToList();
				glass.TexCoords = pane.TexCoords.Select( c => new Vector2( c.X, c.Y ) ).ToList();
			}
			return panes.Count;
		}
		return 0;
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
		foreach ( var light in ZoneReader.ReadLights( zone ) )
		{
			if ( light.Kind is not (LightKind.Spot or LightKind.Omni) || light.Radius <= 0 ) continue;
			var color = LightColor( light.Color[0], light.Color[1], light.Color[2] );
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
				Mw2Light.Fade( spot, light.Radius );
				spot.ConeOuter = MathF.Acos( Math.Clamp( light.CosOuter, -1, 1 ) ).RadianToDegree();
				spot.ConeInner = MathF.Acos( Math.Clamp( light.CosInner, -1, 1 ) ).RadianToDegree();
				spot.Shadows = light.Shadows;
			}
			else
			{
				var point = go.AddComponent<PointLight>();
				point.LightColor = color;
				Mw2Light.Fade( point, light.Radius );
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
		var probes = ZoneReader.ReadProbes( zone, world );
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
			Add( "sky probe", Mw2Mount.ProbePath( worldName, 0 ), Vector3.Zero, everywhere, -10 );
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
			Add( $"probe {i}", Mw2Mount.ProbePath( worldName, i ), origins[i], new BBox( new Vector3( -reach ), new Vector3( reach ) ), 0 );
		}

		foreach ( var (i, box) in ShareOut( origins, [.. Enumerable.Range( 1, probes.Count - 1 )], everywhere ) )
			Add( $"probe {i} beyond", Mw2Mount.ProbePath( worldName, i ), origins[i], new BBox( box.Mins - origins[i], box.Maxs - origins[i] ), -10 );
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

		var look = go.AddComponent<Mw2Film>();
		look.LevelVision = vision ?? "default";
		look.Apply( Host );
		return go;
	}

	/// <summary>
	/// The game's fog hides 1 - 2^-t of what is t halfway distances past its start, towards a colour given as stored. It is
	/// mixed in true brightness, as the engine mixes its own; only the sprites of effects take it in stored colour. The
	/// game's sky is never fogged.
	/// </summary>
	void BuildFog( FogData level, GameObject look )
	{
		if ( level is null ) return;
		var fog = look.AddComponent<Fog>();
		fog.Mode = FogMode.Exponential;
		fog.ColorSource = FogColorSource.Constant;
		fog.Color = LightColor( level.Color[0], level.Color[1], level.Color[2] );
		fog.StartDistance = level.Start;
		fog.AttenuationDistance = level.Halfway / MathF.Log( 2 );
		fog.MaximumOpacity = level.MaxOpacity;
		fog.SunLightingEnabled = false;
		fog.SkyBlurDistanceEnabled = false;
		fog.SkyAffect = 0;
	}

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
			bool breaks = mended is not null || IsBreakable( inst.Model );
			var go = new GameObject( breaks ? null : parent, true, inst.Model ) { IsStatic = !breaks };
			go.WorldPosition = new Vector3( inst.Origin[0], inst.Origin[1], inst.Origin[2] );
			go.WorldRotation = Rotation.LookAt( forward, up );
			if ( inst.Scale > 0 && MathF.Abs( inst.Scale - 1 ) > 0.001f ) go.WorldScale = inst.Scale;
			if ( mended is not null )
			{
				go.NetworkMode = NetworkMode.Object;
				go.Tags.Add( Mw2MapCollision.ModelTag );
				Mw2Props.Build( go, PropKind.Vehicle, mended, inst.Model, movable: false );
				continue;
			}
			go.AddComponent<ModelRenderer>().Model = model;
			if ( !breaks ) continue;
			go.NetworkMode = NetworkMode.Object;
			go.Tags.Add( "debris", Mw2MapCollision.ModelTag );
			Mw2Props.Build( go, PropKind.Breakable, inst.Model, inst.Model, movable: false );
		}
	}

	/// <summary>
	/// Whether something placed as scenery is one of the plates, melons or suitcases that break where a level leaves them loose. The
	/// game's scenery never breaks, but nothing tells the two apart to look at, so here both do.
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

	static void AddModel( GameObject go, Model model )
	{
		go.AddComponent<ModelRenderer>().Model = model;
		var collider = go.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Static = true;
	}

	/// <summary>
	/// The game's files hold the colours of lights and fog as stored ones, strength and all, and the game brings them to true
	/// brightness before it lights with them.
	/// </summary>
	internal static Color LightColor( float r, float g, float b ) => new( Linear( MathF.Max( r, 0 ) ), Linear( MathF.Max( g, 0 ) ), Linear( MathF.Max( b, 0 ) ) );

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
				light.LightColor = LightColor( sun[0], sun[1], sun[2] );
			}
		}

		var tint = Floats( worldspawn.GetValueOrDefault( "_color" ), 3 ) ?? [1, 1, 1];
		var ambient = new GameObject( true, "ambient" );
		// The shade is lit by what the game baked: the level's surfaces take it from their sheets, and everything else
		// is given its average. A level with nothing baked has only its flat light.
		float flat = (Floats( worldspawn.GetValueOrDefault( "ambient" ), 1 ) ?? [0])[0];
		ambient.AddComponent<AmbientLight>().Color = _shade.r + _shade.g + _shade.b > 0 ? _shade.WithAlpha( 1 ) : LightColor( tint[0] * flat, tint[1] * flat, tint[2] * flat );

		if ( Host.LoadImage( world.SkyImage ) is not null && Material.Load( Host.ResourcePath( Mw2Mount.SkyPath( worldName ), ".vmat" ) ) is { } material )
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
				if ( !IsBarrel( e ) ) go.Tags.Add( Mw2MapCollision.ModelTag );

				// what the game's scripts let be destroyed is built to be: its vehicles, fuel barrels and televisions
				var targetname = e.GetValueOrDefault( "targetname" );
				if ( e.GetValueOrDefault( "destructible_type" ) is { } destructible && Host.GetDestructible( destructible ) is not null )
					Mw2Props.Build( go, PropKind.Vehicle, destructible, modelName, movable: false );
				else if ( IsBarrel( e ) )
					Mw2Props.Build( go, PropKind.Barrel, modelName, modelName, movable: false );
				else if ( targetname == "interactive_tv" )
					Mw2Props.Build( go, PropKind.Television, modelName, modelName, movable: false );
				else { AddModel( go, model ); continue; }
				// what can be destroyed is the host's to destroy, for everyone
				go.NetworkMode = NetworkMode.Object;
			}
		}
	}

	static Dictionary<string, string> Target( List<Dictionary<string, string>> entities, Dictionary<string, string> of ) =>
		of?.GetValueOrDefault( "target" ) is { Length: > 0 } target ? entities.FirstOrDefault( e => e.GetValueOrDefault( "targetname" ) == target ) : null;

	static Vector3 Origin( Dictionary<string, string> e ) => Floats( e.GetValueOrDefault( "origin" ), 3 ) is { } at ? ModelBuild.ToVector( at ) : Vector3.Zero;

	/// <summary>
	/// The things the game's shared script (common_scripts/_dynamic_world.gsc) has sound as a player walks into them: metal
	/// detectors, photocopiers, lights that come on for whoever moves under them, and a creaking board.
	/// </summary>
	void BuildTriggers( List<Dictionary<string, string>> entities )
	{
		GameObject parent = null;
		foreach ( var e in entities )
		{
			TriggerKind? kind = e.GetValueOrDefault( "classname" ) switch
			{
				"trigger_multiple_dyn_metal_detector" => TriggerKind.MetalDetector,
				"trigger_multiple_dyn_photo_copier" or "trigger_multiple_dyn_copier_no_light" => TriggerKind.Copier,
				"trigger_multiple_dyn_motion_light" => TriggerKind.MotionLight,
				"trigger_multiple_dyn_creaky_board" => TriggerKind.CreakyBoard,
				_ => null,
			};
			if ( kind is null || e.GetValueOrDefault( "model" ) is not { Length: > 1 } model || model[0] != '?' || !int.TryParse( model[1..], out int index ) || index < 0 || index >= _triggers.Count ) continue;
			var (min, max) = (ModelBuild.ToVector( _triggers[index].Min ), ModelBuild.ToVector( _triggers[index].Max ));

			parent ??= new GameObject( true, "sound triggers" );
			var go = new GameObject( parent, true, kind.ToString() );
			go.WorldPosition = Origin( e ) + (min + max) / 2;
			var trigger = go.AddComponent<Mw2SoundTrigger>();
			trigger.Kind = kind.Value;
			trigger.Map = zoneName;
			trigger.Size = max - min;
			trigger.SoundAt = Origin( e );

			if ( kind == TriggerKind.MotionLight && Target( entities, e ) is { } lamp ) trigger.SoundAt = Origin( lamp );
			if ( kind != TriggerKind.MetalDetector ) continue;
			// a detector points at the trigger for what is thrown through it, then two corners, then its two posts, over each of
			// which a light comes on at the height of the upper corner
			var corner = Target( entities, Target( entities, e ) );
			var opposite = Target( entities, corner );
			var post = Target( entities, opposite );
			if ( Target( entities, post ) is not { } other ) continue;
			float top = MathF.Max( Origin( corner ).z, Origin( opposite ).z );
			(trigger.HasLights, trigger.FirstLight, trigger.SecondLight) = (true, Origin( post ).WithZ( top ), Origin( other ).WithZ( top ));
		}
	}

	/// <summary>
	/// The drinks machines that work (vending_machine in the same script): a trigger to use points at the machine, that at
	/// where a can starts, that at where it stops, then at where it is thrown from and towards, and last at where the machine
	/// sparks. The machine names the model it is broken as.
	/// </summary>
	void BuildVendingMachines( List<Dictionary<string, string>> entities )
	{
		foreach ( var use in entities.Where( e => e.GetValueOrDefault( "targetname" ) == "vending_machine" ).ToList() )
		{
			var machine = Target( entities, use );
			var start = Target( entities, machine );
			var stop = Target( entities, start );
			var from = Target( entities, stop );
			if ( Target( entities, from ) is not { } to || machine.GetValueOrDefault( "model" ) is not { } modelName || Host.LoadModel( modelName ) is null ) continue;

			static Rotation Turn( Dictionary<string, string> e ) => Floats( e.GetValueOrDefault( "angles" ), 3 ) is { } a ? new Angles( a[0], a[1], a[2] ).ToRotation() : Rotation.Identity;
			var go = new GameObject( true, modelName );
			go.WorldPosition = Origin( machine );
			go.WorldRotation = Turn( machine );
			go.Tags.Add( Mw2MapCollision.ModelTag );
			go.NetworkMode = NetworkMode.Object;
			var vending = go.AddComponent<Mw2VendingMachine>();
			vending.Map = zoneName;
			vending.ModelName = modelName;
			vending.BrokenModel = machine.GetValueOrDefault( "script_noteworthy" );
			vending.CanModel = start.GetValueOrDefault( "model" );
			(vending.CanStart, vending.CanStop, vending.CanTurn) = (Origin( start ), Origin( stop ), Turn( stop ));
			(vending.LaunchFrom, vending.LaunchTo) = (Origin( from ), Origin( to ));
			vending.SparkAt = Target( entities, to ) is { } spark ? Origin( spark ) : Origin( machine ) + new Vector3( 37, -31, 52 );

			// the script takes away the two cans it took its places from, and the machine is built
			entities.RemoveAll( e => e == machine || e == start || e == stop );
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
			if ( type is not (XAssetType.ClipMapSp or XAssetType.ClipMapMp) ) continue;
			foreach ( var ent in ZoneReader.ReadDynEnts( zone, address ) )
			{
				if ( !Host.Has( XAssetType.XModel, ent.Model ) ) continue;
				parent ??= new GameObject( true, "loose objects" );
				// a thing that breaks is broken by the host for everyone; clutter is only knocked about, by each for themselves
				var go = new GameObject( ent.Breaks ? null : parent, true, ent.Model );
				if ( ent.Breaks ) go.NetworkMode = NetworkMode.Object;
				go.WorldPosition = ModelBuild.ToVector( ent.Origin );
				go.WorldRotation = ModelBuild.ToRotation( ent.Rotation );
				go.Tags.Add( "debris", Mw2MapCollision.ModelTag );
				Mw2Props.Build( go, PropKind.Breakable, ent.Model, ent.Model, movable: false );
				var prop = go.GetComponent<Mw2Breakable>();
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
sealed class SkyLoader( string zoneName, string worldName ) : ResourceLoader<Mw2Mount>
{
	protected override object Load()
	{
		var loaded = Host.GetZone( zoneName );
		if ( loaded is null || !loaded.Assets.TryGetValue( Mw2Mount.Key( XAssetType.GfxWorld, worldName ), out var address ) ) return null;
		var cube = Host.LoadImage( ZoneReader.SkyImage( loaded.Zone, address ) );
		if ( cube is null ) return null;
		var material = Material.Create( Path, "sky" );
		material?.Set( "g_tSkyTexture", cube );
		material?.Set( "SkyTexture", cube );
		return material;
	}
}
