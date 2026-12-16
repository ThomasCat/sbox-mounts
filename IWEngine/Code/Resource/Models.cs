using IWEngine.Formats;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace IWEngine;

[StructLayout( LayoutKind.Sequential )]
public struct IwVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord( 0 )] public Vector2 TexCoord;
	[VertexLayout.TexCoord( 1 )] public Vector2 LightmapCoord;
	[VertexLayout.Color] public Color32 Color;
}

/// <summary>A vertex of a level surface of several layers, with where each layer lies on it.</summary>
[StructLayout( LayoutKind.Sequential )]
public struct IwLayerVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord( 0 )] public Vector2 TexCoord;
	[VertexLayout.TexCoord( 1 )] public Vector2 LightmapCoord;
	[VertexLayout.Color] public Color32 Color;
	[VertexLayout.TexCoord( 2 )] public Vector4 Layers;
	[VertexLayout.TexCoord( 3 )] public Vector4 Turn1;
	[VertexLayout.TexCoord( 4 )] public Vector4 Turn2;
}

[StructLayout( LayoutKind.Sequential )]
public struct IwSkinVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord( 0 )] public Vector2 TexCoord;
	[VertexLayout.TexCoord( 1 )] public Vector2 LightmapCoord;
	[VertexLayout.Color] public Color32 Color;
	[VertexLayout.BlendIndices] public Color32 BlendIndices;
	[VertexLayout.BlendWeight] public Color32 BlendWeights;
}

public abstract partial class IWGameMount
{
	/// <summary>
	/// How much of its surroundings a material mirrors seen straight on and edge on, and the power the angle is raised to
	/// between them. The last is how strongly the main light glints off it in Call of Duty 4. Since, it is the power that
	/// brings the stored colour of a reflection probe to true brightness: the material's own only for the techniques named
	/// for it ("p0"), where the others square it.
	/// </summary>
	internal Vector4 Mirror( MaterialData data )
	{
		if ( data.EnvMapParms is not { Length: >= 4 } env ) return new Vector4( 0, 0, 1, LightsTruly ? 2 : 0 );
		return Mirror( env, data );
	}

	Vector4 Mirror( float[] env, MaterialData data )
	{
		float last = !LightsTruly || data.TechniqueSet?.EndsWith( "p0", StringComparison.OrdinalIgnoreCase ) == true && env[3] > 0 ? env[3] : 2;
		return new Vector4( env[0], env[1], env[2], last );
	}

	internal string Shader => $"{ShaderFolder}/generic.shader";

	/// <summary>
	/// Draws what a level is made of, lit by its baked light alone. It has none of the engine's lighting, which makes it a
	/// quarter the size of <see cref="Shader"/>: a graphics driver takes seconds to make that one ready the first time it draws.
	/// </summary>
	string LevelShader => $"{ShaderFolder}/level.shader";

	/// <summary>The same, for surfaces that have layers laid over them in one go.</summary>
	const string LayersShader = "shaders/iw3/layers.shader";

	readonly ConcurrentDictionary<string, MaterialData> _materialData = new( StringComparer.OrdinalIgnoreCase );
	Material _fallbackMaterial;

	/// <summary>The registered texture of an image, or null for the engine's built-in images.</summary>
	internal Texture LoadImage( string image )
	{
		if ( string.IsNullOrEmpty( image ) || image[0] is '$' or '*' ) return null;
		if ( !FileExists( $"images/{image}.iwi" ) && !Has( XAssetType.Image, image ) ) return null;
		var texture = Texture.Load( ResourcePath( "images/" + SafeName( image ), ".vtex" ) );
		// an image that cannot be read comes back as the engine's pink checkers
		return texture is null || texture.IsError ? null : texture;
	}

	internal MaterialData GetMaterialData( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		if ( _materialData.TryGetValue( name, out var data ) ) return data;
		if ( !Find( XAssetType.Material, name, out var zone, out var address ) ) return null;
		return _materialData[name] = zone.ReadMaterial( address );
	}

	internal Material FallbackMaterial => _fallbackMaterial ??= Material.Load( "materials/dev/dev_measuregeneric01.vmat" );

	/// <summary>The registered material of a model or world surface.</summary>
	internal Material LoadMaterial( string name )
	{
		if ( string.IsNullOrEmpty( name ) || name[0] is '$' or '*' || !Has( XAssetType.Material, name ) ) return FallbackMaterial;
		return Material.Load( ResourcePath( "materials/" + SafeName( name ), ".vmat" ) ) ?? FallbackMaterial;
	}

	/// <summary>
	/// A material of the game's. <paramref name="level"/> is for a surface of a level that has baked light, which the caller
	/// gives it: water, the unlit and a sight's dot are the engine's to draw even there.
	/// </summary>
	internal Material CreateMaterial( string name, string path, bool level = false )
	{
		var data = GetMaterialData( name );
		if ( data is null ) return null;
		if ( data.IsSkyModel ) return CreateSkyLayer( data, path );

		if ( data.IsWater ) return CreateWater( data, path );

		var material = Material.Create( path, !level || data.Unlit || data.Reflex ? Shader : data.Layers.Count > 0 ? LayersShader : LevelShader );
		if ( data.AlphaTest ) material.SetFeature( "F_ALPHA_TEST", 1 );
		else if ( data.Blend ) material.SetFeature( "F_TRANSLUCENT", 1 );
		if ( data.TwoSided ) material.SetFeature( "F_RENDER_BACKFACES", 1 );
		if ( data.DepthOffset > 0 ) material.Set( "g_flDepthOffset", (float)data.DepthOffset );
		if ( data.Scroll is { } scroll ) material.Set( "g_vScroll", new Vector3( scroll[0], scroll[1], scroll[2] ) );
		if ( data.IsFlag ) material.Set( "g_flFlag", 1f );
		if ( data.Unlit ) material.Set( "g_flUnlit", 1f );
		if ( data.GlowFace is { } face && data.GlowEdge is { } edge )
		{
			material.Set( "g_flUnlit", 1f );
			material.Set( "g_vGlowFace", new Vector3( face[0], face[1], face[2] ) );
			material.Set( "g_vGlowEdge", new Vector3( edge[0], edge[1], edge[2] ) );
		}
		if ( data.Falloff ) material.Set( "g_flFalloff", 1f );
		if ( data.Reflex )
		{
			// the game lights the dot red whatever its picture's colour
			var tint = data.Tint is { Length: >= 3 } t && t[0] + t[1] + t[2] > 0.01f && MathF.Abs( t[0] - t[1] ) + MathF.Abs( t[0] - t[2] ) > 0.05f ? new Vector3( t[0], t[1], t[2] ) : new Vector3( 1, 0.08f, 0.04f );
			material.Set( "g_flReflex", 1f );
			material.Set( "g_vTint", tint );
		}
		if ( data.Multiply ) material.Set( "g_flBlendMode", 1f );
		else if ( data.Additive ) material.Set( "g_flBlendMode", 2f );

		material.Set( "g_tColor", LoadImage( data.ColorMap ) ?? Texture.White );
		if ( LoadImage( data.NormalMap ) is { } normal )
		{
			material.Set( "g_tNormal", normal );
			material.Set( "g_flHasNormal", 1f );
		}
		if ( data.DetailScale is { } detail && LoadImage( data.DetailMap ) is { } fine )
		{
			material.Set( "g_tDetail", fine );
			material.Set( "g_vDetailScale", new Vector2( detail[0], detail[1] ) );
		}
		if ( data.WhiteWater ) material.Set( "g_flWhiteWater", 1f );
		if ( LoadImage( data.SpecularMap ) is { } specular )
		{
			material.Set( "g_tSpecular", specular );
			material.Set( "g_flHasSpecular", 1f );
			if ( !data.Unlit && data.EnvMapParms is not null )
			{
				material.Set( "g_vEnvMapParms", Mirror( data ) );
				material.Set( "g_flMirror", 1f );
			}
		}
		if ( level && !data.Unlit && !data.Reflex && data.Layers.Count > 0 ) SetLayers( material, data );
		return material;
	}

	/// <summary>Water, which has no picture: its look is all in its colour, what it mirrors, and the waves the game simulates on it.</summary>
	Material CreateWater( MaterialData data, string path )
	{
		var material = Material.Create( path, "shaders/iw/water.shader" );
		// a blended one can be seen into, as far as the level's vertices let it; what World at War's keep there is not that
		if ( data.Blend && data.Ripples is null ) material.SetFeature( "F_TRANSLUCENT", 1 );
		if ( data.TwoSided ) material.SetFeature( "F_RENDER_BACKFACES", 1 );
		material.Set( "g_flStored", LightsTruly ? 0f : 1f );
		if ( data.WaterColor is { } color ) material.Set( "g_vWaterColor", new Vector3( color[0], color[1], color[2] ) );
		if ( data.EnvMapParms is { } env ) material.Set( "g_vEnvMapParms", new Vector4( env[0], env[1], env[2], env[3] ) );
		if ( data.Waves is { } waves )
		{
			material.Set( "g_tWaves", Waves.Of( waves ) );
			material.Set( "g_vWavesShape", Waves.Shape( waves ) );
		}
		else material.Set( "g_tWaves", Waves.Flat );
		if ( data.Ripples is { } ripples && LoadImage( data.NormalMap ) is { } picture )
		{
			material.Set( "g_tRipples", picture );
			material.Set( "g_vRipples", new Vector3( 1, ripples.Strength, ripples.Size ) );
			material.Set( "g_vRippleSlides", new Vector4( ripples.Slides[0][0], ripples.Slides[0][1], ripples.Slides[1][0], ripples.Slides[1][1] ) );
			material.Set( "g_vRippleSlide3", new Vector2( ripples.Slides[2][0], ripples.Slides[2][1] ) );
			material.Set( "g_vRippleSky", new Vector3( ripples.Sky[0], ripples.Sky[1], ripples.Sky[2] ) );
			material.Set( "g_vRippleGround", new Vector3( ripples.Ground[0], ripples.Ground[1], ripples.Ground[2] ) );
			material.Set( "g_vRippleSun", new Vector2( ripples.Sun[0], MathF.Max( ripples.Sun[1], 0.0001f ) ) );
		}
		return material;
	}

	void SetLayers( Material material, MaterialData data )
	{
		static Vector3 Tint( float[] t ) => t is { Length: >= 3 } ? new Vector3( t[0], t[1], t[2] ) : Vector3.One;
		material.Set( "g_vTint", Tint( data.Tint ) );
		for ( int i = 0; i < 2; i++ )
		{
			int n = i + 1;
			var layer = i < data.Layers.Count ? data.Layers[i] : null;
			if ( layer is null )
			{
				material.Set( $"g_vLayer{n}", Vector4.Zero );
				continue;
			}
			var normal = LoadImage( layer.NormalMap );
			var specular = LoadImage( layer.SpecularMap );
			material.Set( $"g_tColor{n}", LoadImage( layer.ColorMap ) ?? Texture.White );
			if ( normal is not null ) material.Set( $"g_tNormal{n}", normal );
			if ( specular is not null ) material.Set( $"g_tSpecular{n}", specular );
			material.Set( $"g_vLayer{n}", new Vector4( 1, layer.Cut ? 1 : 0, normal is null ? 0 : 1, specular is null ? 0 : 1 ) );
			material.Set( $"g_vTint{n}", Tint( layer.Tint ) );
			if ( layer.EnvMapParms is { Length: >= 4 } env ) material.Set( $"g_vEnvMapParms{n}", Mirror( env, data ) );
		}
	}
}

/// <summary>Builds engine models out of surfaces.</summary>
static class ModelBuild
{
	/// <summary>Models no larger than this collide as one convex solid, so they can be moved by physics.</summary>
	const float HullSize = 128;

	public static Model Create( IWGameMount host, Zone zone, uint address, string name, SwayData sway = null )
	{
		var data = zone.ReadModel( address );
		if ( data.Surfaces.Count == 0 ) return null;

		var builder = Model.Builder.WithName( name );
		if ( data.Bones.Count == 0 ) sway = null;
		bool skinned = data.Bones.Count > 1 || sway is not null;
		if ( skinned ) AddBones( builder, data.Bones, data.Lods.SelectMany( l => l.Surfaces ) );

		// A detail level takes over where the one before it ends, and past the last the game draws nothing at all: a
		// clump of grass is gone two thousand units off, a tree never.
		int levels = data.Lods.Count;
		float end = data.Lods[^1].Distance;
		bool ends = levels < MostLevels && end > 0 && end < Forever;
		for ( int i = 0; i < levels; i++ )
			AddMeshes( host, builder, data.Lods[i].Surfaces, levels > 1 || ends ? i : -1, skinned );
		if ( ends ) AddNothing( host, builder, data.Lods[^1].Surfaces, levels, skinned );
		SetDistances( builder, data.Lods.Select( l => l.Distance ).ToList(), ends ? levels + 1 : levels );

		AddCollision( builder, zone, address );
		if ( sway is not null ) AddSway( host, builder, data.Bones, sway );
		var model = builder.Create();
		if ( ends && model is not null ) _reach.AddOrUpdate( model, end );
		return model;
	}

	/// <summary>
	/// What one of the game's detail distances is to the engine. The game switches by distance, the engine by how wide the
	/// thing is on screen: on a screen 1920 across with a view some 88 degrees wide the two agree at a twentieth. A wider
	/// screen or a narrower view carries every level further, as the game's own zoom does, and so does a larger copy.
	/// </summary>
	public const float DetailScale = 1 / 20f;

	static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Model, object> _reach = new();

	/// <summary>How far off the game stops drawing a model made here at its own size, or 0 where it never does.</summary>
	public static float Reach( Model model ) => model is not null && _reach.TryGetValue( model, out var reach ) ? (float)reach : 0;

	/// <summary>The engine's most detail levels.</summary>
	const int MostLevels = 8;

	/// <summary>The distance the game gives a level that never ends.</summary>
	const float Forever = 100000;

	/// <summary>
	/// Sets where each of a model's levels takes over from the one before, given where each of the game's ends. The
	/// engine has eight whether or not a model does, and tries them all: the ones left over are put out of reach.
	/// </summary>
	public static void SetDistances( ModelBuilder builder, IReadOnlyList<float> ends, int levels )
	{
		for ( int i = 1; i < MostLevels; i++ )
		{
			float end = i <= ends.Count ? ends[i - 1] : 0;
			builder.WithLodDistance( i, i < levels && end > 0 && end < Forever ? end * DetailScale : 1e9f );
		}
	}

	/// <summary>
	/// Adds a detail level with nothing to see in it: one triangle too small to cover a pixel, since a level has to
	/// hold something. It takes a material the model already has.
	/// </summary>
	static void AddNothing( IWGameMount host, ModelBuilder builder, List<SurfaceData> surfaces, int lod, bool skinned )
	{
		var surface = surfaces.FirstOrDefault( s => s.VertexCount > 0 && host.GetMaterialData( s.Material ?? "" ) is not { IsSky: true } and not { IsHidden: true } );
		if ( surface is null ) return;

		var at = new Vector3( surface.Positions[0], surface.Positions[1], surface.Positions[2] );
		Vector3[] corners = [at, at + Vector3.Forward * 0.004f, at + Vector3.Left * 0.004f];
		var mesh = new Mesh( host.LoadMaterial( surface.Material ?? "" ) );
		if ( skinned )
			mesh.CreateVertexBuffer( 3, corners.Select( c => new IwSkinVertex { Position = c, Normal = Vector3.Up, Tangent = new Vector4( 1, 0, 0, 1 ), Color = new Color32( 255, 255, 255, 255 ), BlendWeights = new Color32( 255, 0, 0, 0 ) } ).ToList() );
		else
			mesh.CreateVertexBuffer( 3, corners.Select( c => new IwVertex { Position = c, Normal = Vector3.Up, Tangent = new Vector4( 1, 0, 0, 1 ), Color = new Color32( 255, 255, 255, 255 ) } ).ToList() );
		mesh.CreateIndexBuffer( 3, new List<int> { 0, 1, 2 } );
		mesh.Bounds = BBox.FromPoints( corners );
		builder.AddMesh( mesh, lod );
	}

	public static Rotation ToRotation( float[] q ) => new( q[0], q[1], q[2], q[3] );
	public static Vector3 ToVector( float[] v, int at = 0 ) => new( v[at], v[at + 1], v[at + 2] );

	/// <summary>
	/// Gives a model its animations in the wind. A bone an animation has takes its rotation, or none, and its translation
	/// added to the bone's stored position; a bone it lacks stays where it rests.
	/// </summary>
	static void AddSway( IWGameMount host, ModelBuilder builder, List<BoneData> bones, SwayData sway )
	{
		var still = sway.Still is null ? null : host.GetAnim( sway.Still );
		foreach ( var name in sway.Campaign.Union( sway.Multiplayer ) )
		{
			if ( host.GetAnim( name ) is not { } anim ) continue;
			int frames = Math.Max( 1, anim.FrameCount );
			var animation = builder.AddAnimation( name, anim.FrameRate > 0 ? anim.FrameRate : 30 ).WithLooping( true );
			for ( int frame = 0; frame <= frames; frame++ )
			{
				var pose = Pose( anim, frame );
				if ( still is not null && sway.Campaign.Contains( name ) )
				{
					var other = Pose( still, frame * (float)still.FrameCount / frames );
					for ( int i = 0; i < pose.Length; i++ )
						pose[i] = new Transform( (pose[i].Position + other[i].Position) / 2, Rotation.Slerp( other[i].Rotation, pose[i].Rotation, 0.5f ) );
				}
				animation.AddFrame( pose );
			}
		}

		Transform[] Pose( AnimData anim, float frame )
		{
			Span<float> q = stackalloc float[4], t = stackalloc float[3];
			var pose = new Transform[bones.Count];
			for ( int i = 0; i < pose.Length; i++ )
			{
				var bone = bones[i];
				pose[i] = new Transform( ToVector( bone.LocalPosition ), ToRotation( bone.LocalRotation ) );
				if ( anim.Tracks.Find( a => a.Bone.Equals( bone.Name, StringComparison.OrdinalIgnoreCase ) ) is not { } track ) continue;
				pose[i].Rotation = AnimData.Rotation( track, frame, q ) ? new Rotation( q[0], q[1], q[2], q[3] ) : Rotation.Identity;
				if ( AnimData.Translation( track, frame, t ) ) pose[i].Position += new Vector3( t[0], t[1], t[2] );
			}
			return pose;
		}
	}

	static void AddBones( ModelBuilder builder, List<BoneData> bones, IEnumerable<SurfaceData> surfaces )
	{
		var binds = bones.Select( b => new Transform( ToVector( b.Position ), ToRotation( b.Rotation ) ) ).ToList();
		var boxes = BoneBoxes( binds, surfaces );
		for ( int i = 0; i < bones.Count; i++ )
			builder.AddBone( bones[i].Name, binds[i].Position, binds[i].Rotation, boxes[i], bones[i].Parent >= 0 ? bones[bones[i].Parent].Name : null );
	}

	/// <summary>
	/// The box around all that each bone moves, in the bone's own space. The engine draws a model with bones only while
	/// one of these boxes is in view, and left to itself it takes each as a point: a tank stood on, with the middle of it
	/// out of sight underfoot, was not drawn at all.
	/// </summary>
	public static BBox[] BoneBoxes( IReadOnlyList<Transform> binds, IEnumerable<SurfaceData> surfaces )
	{
		var boxes = new BBox?[binds.Count];
		foreach ( var s in surfaces )
		{
			for ( int v = 0; v < s.VertexCount; v++ )
			{
				var position = ToVector( s.Positions, v * 3 );
				for ( int k = 0; k < 4; k++ )
				{
					// a vertex that does not say is moved by one bone alone
					if ( s.BoneWeights is null ? k > 0 : s.BoneWeights[v * 4 + k] == 0 ) continue;
					int bone = s.BoneIndices is null ? 0 : s.BoneIndices[v * 4 + k];
					if ( bone >= boxes.Length ) continue;
					var local = binds[bone].PointToLocal( position );
					boxes[bone] = boxes[bone]?.AddPoint( local ) ?? new BBox( local, local );
				}
			}
		}
		return boxes.Select( b => b ?? default ).ToArray();
	}

	/// <summary>
	/// A model collides with its physics solids when it has them, otherwise with the triangles the game traces against.
	/// </summary>
	static void AddCollision( ModelBuilder builder, Zone zone, uint address )
	{
		var hulls = zone.ReadPhysicsHulls( address );
		if ( hulls.Count > 0 )
		{
			foreach ( var hull in hulls ) builder.AddCollisionHull( HullPoints( Points( hull ) ) );
			return;
		}

		var vertices = new List<Vector3>();
		var indices = new List<int>();
		var surfaces = new Dictionary<int, int>();
		foreach ( var (contents, surface, triangles, _) in zone.ReadModelCollision( address ) )
		{
			if ( Contents.Kind( contents ) is CollisionKind.None or CollisionKind.ShotClip ) continue;
			surfaces[surface] = surfaces.GetValueOrDefault( surface ) + triangles.Length;
			for ( int i = 0; i < triangles.Length; i += 3 )
			{
				indices.Add( vertices.Count );
				vertices.Add( ToVector( triangles, i ) );
			}
		}
		if ( indices.Count < 3 ) return;

		// a model is one thing to physics, so it is made of whatever most of it is
		builder.WithSurface( SurfaceName( surfaces.MaxBy( s => s.Value ).Key ) );

		var size = BBox.FromPoints( vertices ).Size;
		if ( MathF.Max( size.x, MathF.Max( size.y, size.z ) ) <= HullSize ) builder.AddCollisionHull( HullPoints( vertices ) );
		else builder.AddCollisionMesh( vertices, indices );
	}

	/// <summary>The engine's surface for one of the game's surface types.</summary>
	public static string SurfaceName( int type ) => Contents.SurfaceTypes[Math.Clamp( type, 0, Contents.SurfaceTypes.Length - 1 )] switch
	{
		"bark" or "wood" => "wood",
		"carpet" or "cloth" or "cushion" => "fabric",
		"dirt" or "gravel" or "mud" or "sand" or "snow" => "dirt",
		"flesh" or "fruit" => "flesh",
		"foliage" or "grass" => "grass",
		"glass" or "ice" => "glass",
		"metal" or "paintedmetal" => "metal",
		"paper" => "cardboard",
		"water" => "water",
		"ceramic" => "ceramic",
		"plastic" => "plastic",
		"rubber" => "rubber",
		_ => "default",
	};

	/// <summary>The most points given to a convex solid.</summary>
	const int MaxHullPoints = 48;

	/// <summary>
	/// The points of a convex solid, each once and few enough for physics: a solid of too many (a melon's) comes out with no
	/// shape at all, and shots and everything else go through it. Those kept are the furthest out in directions all round.
	/// </summary>
	public static List<Vector3> HullPoints( List<Vector3> points )
	{
		var distinct = points.Distinct().ToList();
		if ( distinct.Count <= MaxHullPoints ) return distinct;

		var kept = new HashSet<Vector3>();
		for ( int i = 0; i < MaxHullPoints; i++ )
		{
			float z = 1 - (2 * i + 1f) / MaxHullPoints, ring = MathF.Sqrt( 1 - z * z ), turn = i * 2.3999632f;
			var direction = new Vector3( MathF.Cos( turn ) * ring, MathF.Sin( turn ) * ring, z );
			kept.Add( distinct.MaxBy( p => p.Dot( direction ) ) );
		}
		return kept.ToList();
	}

	public static List<Vector3> Points( float[] values )
	{
		var points = new List<Vector3>( values.Length / 3 );
		for ( int i = 0; i + 2 < values.Length; i += 3 ) points.Add( ToVector( values, i ) );
		return points;
	}

	/// <summary>
	/// Adds one mesh per material, to a detail level if one is given. Surfaces drawn with a sky material are left out.
	/// </summary>
	public static int AddMeshes( IWGameMount host, ModelBuilder builder, IEnumerable<SurfaceData> surfaces, int lod = -1, bool skinned = false, Func<string, int, Material> baked = null )
	{
		int meshes = 0;
		// a level's surfaces are also told apart by which sheet of baked light they are on, their probe and their main light
		// (the key holds one more than the sheet, times 256, plus the surface's reflection probe)
		foreach ( var set in surfaces.GroupBy( s => ((s.Material ?? "").ToLowerInvariant(), baked is null ? -1 : s.PrimaryLight << 16 | (s.Lightmap + 1) << 8 | s.Probe) ) )
		{
			var group = new { Key = set.First().Material ?? "", Items = set };
			var info = host.GetMaterialData( group.Key );
			if ( info is not null && (info.IsSky || info.IsHidden) ) continue;

			var vertices = new List<IwSkinVertex>();
			var layers = new List<(Vector4 Coords, Vector4 Turn1, Vector4 Turn2)>();
			bool layered = baked is not null && info is { Layers.Count: > 0 };
			var indices = new List<int>();
			var bounds = new BBox();
			bool first = true;

			foreach ( var s in group.Items )
			{
				int baseVertex = vertices.Count;
				// the colour of leaves is how they sway, all but the shade a tree's are in
				Color32 Tinted( int at )
				{
					if ( info is not { IsFoliage: true } ) return new Color32( s.Colors[at], s.Colors[at + 1], s.Colors[at + 2], s.Colors[at + 3] );
					if ( !info.IsCanopy ) return new Color32( 255, 255, 255, 255 );
					byte shade = (byte)(255 * (1 + (s.Colors[at + 3] / 255f - 1) * info.CanopyShade));
					return new Color32( shade, shade, shade, 255 );
				}

				for ( int i = 0; i < s.VertexCount; i++ )
				{
					var position = new Vector3( s.Positions[i * 3], s.Positions[i * 3 + 1], s.Positions[i * 3 + 2] );
					vertices.Add( new IwSkinVertex
					{
						Position = position,
						Normal = new Vector3( s.Normals[i * 3], s.Normals[i * 3 + 1], s.Normals[i * 3 + 2] ),
						Tangent = new Vector4( s.Tangents[i * 4], s.Tangents[i * 4 + 1], s.Tangents[i * 4 + 2], s.Tangents[i * 4 + 3] ),
						TexCoord = new Vector2( s.TexCoords[i * 2], s.TexCoords[i * 2 + 1] ),
						LightmapCoord = s.LightmapCoords is null ? default : new Vector2( s.LightmapCoords[i * 2], s.LightmapCoords[i * 2 + 1] ),
						Color = Tinted( i * 4 ),
						BlendIndices = s.BoneIndices is null ? default : new Color32( s.BoneIndices[i * 4], s.BoneIndices[i * 4 + 1], s.BoneIndices[i * 4 + 2], s.BoneIndices[i * 4 + 3] ),
						BlendWeights = s.BoneWeights is null ? new Color32( 255, 0, 0, 0 ) : new Color32( s.BoneWeights[i * 4], s.BoneWeights[i * 4 + 1], s.BoneWeights[i * 4 + 2], s.BoneWeights[i * 4 + 3] ),
					} );
					if ( layered && s.LayerCoords is { } at && s.LayerTurns is { } turn )
					{
						Vector4 Turn( int from ) => new( turn[from] / 255f, turn[from + 1] / 255f, turn[from + 2] / 255f, turn[from + 3] / 255f );
						layers.Add( (new Vector4( at[i * 4], at[i * 4 + 1], at[i * 4 + 2], at[i * 4 + 3] ), Turn( i * 8 ), Turn( i * 8 + 4 )) );
					}
					else if ( layered ) layers.Add( default );
					if ( first ) { bounds = new BBox( position, position ); first = false; }
					else bounds = bounds.AddPoint( position );
				}

				// the game's triangles wind the other way
				for ( int i = 0; i + 2 < s.Indices.Length; i += 3 )
				{
					indices.Add( baseVertex + s.Indices[i] );
					indices.Add( baseVertex + s.Indices[i + 2] );
					indices.Add( baseVertex + s.Indices[i + 1] );
				}
			}
			if ( indices.Count == 0 ) continue;

			var mesh = new Mesh( baked?.Invoke( group.Key, set.Key.Item2 ) ?? host.LoadMaterial( group.Key ) );
			if ( skinned )
			{
				mesh.CreateVertexBuffer( vertices.Count, vertices );
			}
			else if ( layered )
			{
				var made = new List<IwLayerVertex>( vertices.Count );
				for ( int i = 0; i < vertices.Count; i++ )
				{
					var v = vertices[i];
					made.Add( new IwLayerVertex { Position = v.Position, Normal = v.Normal, Tangent = v.Tangent, TexCoord = v.TexCoord, LightmapCoord = v.LightmapCoord, Color = v.Color, Layers = layers[i].Coords, Turn1 = layers[i].Turn1, Turn2 = layers[i].Turn2 } );
				}
				mesh.CreateVertexBuffer( made.Count, made );
			}
			else
			{
				var plain = new List<IwVertex>( vertices.Count );
				foreach ( var v in vertices )
					plain.Add( new IwVertex { Position = v.Position, Normal = v.Normal, Tangent = v.Tangent, TexCoord = v.TexCoord, LightmapCoord = v.LightmapCoord, Color = v.Color } );
				mesh.CreateVertexBuffer( plain.Count, plain );
			}
			mesh.CreateIndexBuffer( indices.Count, indices );
			// a flag is blown up to twelve units either way
			mesh.Bounds = info is { IsFlag: true } ? bounds.Grow( 12 ) : bounds;
			if ( lod >= 0 ) builder.AddMesh( mesh, lod );
			else builder.AddMesh( mesh );
			meshes++;
		}
		return meshes;
	}
}
