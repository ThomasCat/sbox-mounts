namespace IWEngine.Formats;

/// <summary>A convex solid of the collision map, as the corner points of its hull.</summary>
public sealed class BrushData
{
	public int Contents;
	/// <summary>The brush model it belongs to: 0 is the level itself, the others belong to entities that name them *1, *2...</summary>
	public int Model;
	/// <summary>What its top is made of, as an index into <see cref="Contents.SurfaceTypes"/>.</summary>
	public int Surface;
	/// <summary>Whether a side of it is a ladder's, which players climb.</summary>
	public bool Ladder;
	/// <summary>The pane of glass it is the solid of, counted from one in the level's list of them, or 0.</summary>
	public int Glass;
	/// <summary>3 floats per point.</summary>
	public float[] Points;
}

public sealed class ClipMapData
{
	public List<BrushData> Brushes = [];
	/// <summary>Terrain and patch triangles: 3 floats per vertex, 3 indices per triangle.</summary>
	public float[] Vertices = [];
	public int[] Indices = [];
	/// <summary>What each triangle is made of.</summary>
	public int[] TriangleSurfaces = [];
	/// <summary>What each triangle stops, or nothing here when all of them stop everything.</summary>
	public CollisionKind[] TriangleKinds = [];
}

public enum CollisionKind { None, Solid, PlayerClip, ShotClip }

/// <summary>What a brush or collision surface blocks.</summary>
public static class Contents
{
	public const int Solid = 1, Glass = 0x10, Water = 0x20, CanShootClip = 0x40, MissileClip = 0x80, VehicleClip = 0x200, ItemClip = 0x400;
	/// <summary>The surface flag of what players climb.</summary>
	public const uint SurfaceLadder = 8;
	public const int Sky = 0x800, AiNoSight = 0x1000, ClipShot = 0x2000, PlayerClip = 0x10000, MonsterClip = 0x20000;

	/// <summary>The surface types, in the order surface flags number them (bits 20 to 24). Call of Duty 4 has all but the last two.</summary>
	public static readonly string[] SurfaceTypes =
	[
		"default", "bark", "brick", "carpet", "cloth", "concrete", "dirt", "flesh", "foliage", "glass", "grass", "gravel", "ice",
		"metal", "mud", "paper", "plaster", "rock", "sand", "snow", "water", "wood", "asphalt", "ceramic", "plastic", "rubber",
		"cushion", "fruit", "paintedmetal", "riotshield", "slush",
	];

	public static int SurfaceType( uint surfaceFlags ) => (int)((surfaceFlags >> 20) & 0x1F) is var type && type < SurfaceTypes.Length ? type : 0;

	/// <summary>
	/// What a collision triangle with these contents stops. Cloth that only stops shots is taken to stop nothing: the game's
	/// bullets go through it, and a curtain would otherwise keep them from the window behind it. The rest of what only stops
	/// shots (kerbs, rubble) stays solid, and so does the surface of water, as many levels have nothing under theirs.
	/// </summary>
	public static CollisionKind TriangleKind( int contents, int surface )
	{
		if ( (contents & Water) != 0 && (contents & PlayerClip) == 0 ) return CollisionKind.Solid;
		var kind = Kind( contents );
		if ( kind != CollisionKind.ShotClip ) return kind;
		return SurfaceTypes[surface] == "cloth" ? CollisionKind.None : CollisionKind.Solid;
	}

	/// <summary>What something with these contents stops: everything, only players, only shots, or nothing.</summary>
	public static CollisionKind Kind( int contents )
	{
		if ( (contents & (Solid | Glass)) != 0 ) return CollisionKind.Solid;
		if ( (contents & PlayerClip) != 0 ) return CollisionKind.PlayerClip;
		if ( (contents & ClipShot) != 0 ) return CollisionKind.ShotClip;
		return CollisionKind.None;
	}
}
