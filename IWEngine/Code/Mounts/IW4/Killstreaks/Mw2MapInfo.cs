namespace IWEngine.IW4;

/// <summary>What a level has for its killstreaks: its overhead map, and where aircraft come in, go round and leave.</summary>
[Title( "Modern Warfare 2 Map Info" ), Category( "Modern Warfare 2" ), Icon( "map" )]
public sealed class Mw2MapInfo : Component
{
	/// <summary>Which game the level is of.</summary>
	[Property] public string GameIdent { get; set; } = Mw2Mount.GameIdent;
	/// <summary>The level's zone.</summary>
	[Property] public string Map { get; set; }
	/// <summary>The two corners its overhead map covers.</summary>
	[Property] public Vector3 CornerA { get; set; }
	[Property] public Vector3 CornerB { get; set; }
	/// <summary>The way that is up on the overhead map, in degrees.</summary>
	[Property] public float NorthYaw { get; set; } = 90;
	/// <summary>How high jets fly, or nothing if the level does not say.</summary>
	[Property] public float JetHeight { get; set; }
	/// <summary>The ways helicopters come in, each a run of points, end to end, with how many are in each.</summary>
	[Property] public List<Vector3> WaysIn { get; set; } = [];
	[Property] public List<int> WayLengths { get; set; } = [];
	/// <summary>The round a helicopter flies.</summary>
	[Property] public List<Vector3> Round { get; set; } = [];
	[Property] public List<Vector3> WaysOut { get; set; } = [];
	/// <summary>Where the chopper gunner waits about.</summary>
	[Property] public List<Vector3> Stands { get; set; } = [];

	internal static Mw2MapInfo Of( Scene scene ) => scene.GetAllComponents<Mw2MapInfo>().FirstOrDefault();

	internal static void Build( string game, string map, List<Dictionary<string, string>> entities, Dictionary<string, string> worldspawn )
	{
		Vector3 At( Dictionary<string, string> e ) => MapLoader.Floats( e.GetValueOrDefault( "origin" ), 3 ) is { } o ? ModelBuild.ToVector( o ) : Vector3.Zero;
		var byName = entities.Where( e => !string.IsNullOrEmpty( e.GetValueOrDefault( "targetname" ) ) ).ToLookup( e => e["targetname"], StringComparer.OrdinalIgnoreCase );
		var corners = byName["minimap_corner"].Select( At ).ToList();
		if ( corners.Count != 2 ) return;

		// a run of points, each naming the next; a round comes back on itself
		List<Vector3> Follow( Dictionary<string, string> from )
		{
			var seen = new HashSet<Dictionary<string, string>>();
			var run = new List<Vector3>();
			for ( var e = from; e is not null && seen.Add( e ); e = e.GetValueOrDefault( "target" ) is { Length: > 0 } next ? byName[next].FirstOrDefault() : null ) run.Add( At( e ) );
			return run;
		}

		var info = new GameObject( true, "map info" ).AddComponent<Mw2MapInfo>();
		(info.GameIdent, info.Map) = (game, map);
		(info.CornerA, info.CornerB) = (corners[0], corners[1]);
		// up is along the first axis to the games where a level does not say
		info.NorthYaw = (MapLoader.Floats( worldspawn.GetValueOrDefault( "northyaw" ), 1 ) ?? [0])[0];
		info.JetHeight = byName["airstrikeheight"].Select( At ).FirstOrDefault().z;
		foreach ( var start in byName["heli_start"] )
		{
			var way = Follow( start );
			info.WaysIn.AddRange( way );
			info.WayLengths.Add( way.Count );
		}
		if ( byName["heli_loop_start"].FirstOrDefault() is { } round ) info.Round = Follow( round );
		info.WaysOut = byName["heli_leave"].Select( At ).ToList();
		info.Stands = byName["heli_attack_area"].Select( At ).ToList();
	}

	internal List<Vector3> RandomWayIn()
	{
		if ( WayLengths.Count == 0 ) return [];
		int pick = Game.Random.Int( 0, WayLengths.Count - 1 );
		return WaysIn.Skip( WayLengths.Take( pick ).Sum() ).Take( WayLengths[pick] ).ToList();
	}
}

/// <summary>
/// The ground killstreaks are called in on, seen from above: the level's own overhead map where it is one of the game's,
/// and anywhere else a picture taken from above of what is round the player.
/// </summary>
sealed class Overhead
{
	/// <summary>How far across the picture is of a level that is not the game's.</summary>
	const float PictureSize = 8192;

	public Texture Picture;
	public Vector3 Middle;
	/// <summary>The way that is up on it, and the size of what it shows that way and across.</summary>
	public float NorthYaw = 90, Height = PictureSize, Width = PictureSize;

	Vector3 North => Rotation.FromYaw( NorthYaw ).Forward;
	Vector3 East => Rotation.FromYaw( NorthYaw ).Right;

	/// <summary>Where a place is on it, from none to one across and down.</summary>
	public Vector2 ToMap( Vector3 world )
	{
		var off = world - Middle;
		return new Vector2( off.Dot( East ) / Width + 0.5f, 0.5f - off.Dot( North ) / Height );
	}

	public Vector3 ToWorld( Vector2 map ) => Middle + East * (map.x - 0.5f) * Width + North * (0.5f - map.y) * Height;

	/// <summary>The yaw of a way drawn on it.</summary>
	public float YawOf( Vector2 way ) => Rotation.LookAt( East * way.x - North * way.y ).Yaw();

	public static Overhead Take( Scene scene, Vector3 about )
	{
		var map = new Overhead { Middle = about };
		if ( Mw2MapInfo.Of( scene ) is { } info && IWGameMount.Of( info.GameIdent ) is { } mount )
		{
			map.NorthYaw = info.NorthYaw;
			map.Middle = (info.CornerA + info.CornerB) / 2;
			var across = info.CornerA - info.CornerB;
			map.Width = MathF.Max( MathF.Abs( across.Dot( map.East ) ), 1 );
			map.Height = MathF.Max( MathF.Abs( across.Dot( map.North ) ), 1 );
			// the games' maps are square, and reach as far past the corners as that takes (_compass.gsc)
			map.Width = map.Height = MathF.Max( map.Width, map.Height );
			map.Picture = mount.LoadImage( "compass_map_" + info.Map ) ?? mount.MaterialImage( "compass_map_" + info.Map );
			if ( map.Picture is not null ) return map;
		}
		map.Photograph( scene );
		return map;
	}

	/// <summary>Takes the picture from straight above, from under the roof of the sky if there is one.</summary>
	void Photograph( Scene scene )
	{
		var picture = Texture.CreateRenderTarget().WithSize( 1024, 1024 ).WithFormat( ImageFormat.RGBA8888 ).Create( "mw2 overhead" );
		var go = new GameObject( true, "overhead camera" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var camera = go.AddComponent<CameraComponent>();
		camera.IsMainCamera = false;
		camera.Enabled = false;
		camera.Orthographic = true;
		camera.OrthographicHeight = MathF.Max( Width, Height );
		(Width, Height) = (camera.OrthographicHeight, camera.OrthographicHeight);
		float top = StreakWorld.Ceiling( scene, Middle );
		camera.ZNear = 1;
		camera.ZFar = top - Middle.z + 8192;
		camera.BackgroundColor = Color.Black;
		camera.EnablePostProcessing = false;
		camera.RenderExcludeTags.Add( "viewmodel" );
		go.WorldPosition = Middle.WithZ( top );
		go.WorldRotation = Rotation.LookAt( Vector3.Down, North );
		if ( camera.RenderToTexture( picture ) ) Picture = picture;
		go.Destroy();
	}
}
