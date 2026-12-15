namespace IW4.Formats;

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
	/// <summary>What each triangle stops.</summary>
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

	/// <summary>The game's surface types, in the order surface flags number them (bits 20 to 24).</summary>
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

public static partial class ZoneReader
{
	/// <summary>How many vertices of the collision map a partition's block number counts in.</summary>
	const int VertexBlock = 1024;

	/// <summary>The collision map: brushes at +0x110 and terrain triangles at +0xA8 and +0xB8.</summary>
	public static ClipMapData ReadClipMap( Zone zone, uint clipMap )
	{
		var data = new ClipMapData();

		// materials (0x10): a name, then surface flags at +8 and contents at +0xC
		int materialCount = zone.I32( clipMap + 0x28 );
		uint materials = zone.U32( clipMap + 0x30 );
		bool hasMaterials = zone.IsValid( materials, 0x10 * materialCount );
		int MaterialSurface( int index ) => hasMaterials && index >= 0 && index < materialCount ? Contents.SurfaceType( zone.U32( materials + (uint)index * 0x10 + 8 ) ) : 0;
		bool MaterialLadder( long index ) => hasMaterials && index >= 0 && index < materialCount && (zone.U32( materials + (uint)index * 0x10 + 8 ) & Contents.SurfaceLadder) != 0;

		int MaterialContents( int index ) => hasMaterials && index >= 0 && index < materialCount ? zone.I32( materials + (uint)index * 0x10 + 0xC ) : Contents.Solid;

		// cbrush_t (0x30), then beside them the box around each (0x18) and what each holds
		int brushCount = zone.U16( clipMap + 0x110 );
		uint brushes = zone.U32( clipMap + 0x118 ), bounds = zone.U32( clipMap + 0x120 ), contents = zone.U32( clipMap + 0x128 );
		if ( zone.IsValid( brushes, 0x30 * brushCount ) && zone.IsValid( bounds, 0x18 * brushCount ) && zone.IsValid( contents, 4 * brushCount ) )
		{
			var owned = EntityBrushes( zone, clipMap );
			for ( uint i = 0; i < brushCount; i++ )
			{
				uint at = brushes + i * 0x30;
				var brush = ReadBrush( zone, at, bounds + i * 0x18 );
				if ( brush is null ) continue;
				brush.Contents = zone.I32( contents + i * 4 );
				brush.Glass = zone.U16( at + 2 );
				// triggers and the like belong to entities, and are not part of the level's own collision
				brush.Model = owned.GetValueOrDefault( (int)i );

				// the six sides along the axes name their materials at +0x18, the last being the top; a side with a tool
				// texture says nothing of what the brush is made of, so the first that does is taken
				foreach ( uint side in (uint[])[5, 4, 0, 1, 2, 3] )
				{
					brush.Surface = MaterialSurface( zone.I16( at + 0x18 + side * 2 ) );
					if ( brush.Surface != 0 ) break;
				}

				// any side can carry the ladder: the six along the axes, or the others (16 bytes, the material at +8)
				for ( uint side = 0; side < 6 && !brush.Ladder; side++ )
					brush.Ladder = MaterialLadder( zone.I16( at + 0x18 + side * 2 ) );
				int sideCount = zone.U16( at );
				uint sides = zone.U32( at + 8 );
				for ( uint side = 0; !brush.Ladder && side < sideCount && zone.IsValid( sides, 16 * sideCount ); side++ )
					brush.Ladder = MaterialLadder( zone.U16( sides + side * 16 + 8 ) );
				data.Brushes.Add( brush );
			}
		}

		int vertCount = zone.I32( clipMap + 0xA8 ), triCount = zone.I32( clipMap + 0xB8 );
		uint verts = zone.U32( clipMap + 0xB0 ), tris = zone.U32( clipMap + 0xC0 );
		if ( vertCount > 0 && triCount > 0 && zone.IsValid( verts, 12 * vertCount ) && zone.IsValid( tris, 6 * triCount ) )
		{
			data.Vertices = new float[vertCount * 3];
			for ( uint i = 0; i < vertCount * 3; i++ ) data.Vertices[i] = zone.F32( verts + i * 4 );
			data.Indices = new int[triCount * 3];
			for ( uint i = 0; i < triCount * 3; i++ ) data.Indices[i] = Math.Min( (int)zone.U16( tris + i * 2 ), vertCount - 1 );

			// a partition is a run of triangles (16 bytes: their count, the block of vertices at +2, the first triangle at
			// +4). Indices are 16 bits, so a level with more vertices than those reach counts them from its partition's block
			data.TriangleSurfaces = new int[triCount];
			data.TriangleKinds = new CollisionKind[triCount];
			Array.Fill( data.TriangleKinds, CollisionKind.Solid );
			int partitionCount = zone.I32( clipMap + 0xE0 ), treeCount = zone.I32( clipMap + 0xF0 );
			uint partitions = zone.U32( clipMap + 0xE8 ), trees = zone.U32( clipMap + 0xF8 );
			if ( zone.IsValid( partitions, 16 * partitionCount ) )
			{
				for ( uint i = 0; i < partitionCount; i++ )
				{
					int count = zone.U8( partitions + i * 16 ), start = zone.U8( partitions + i * 16 + 2 ) * VertexBlock, first = zone.I32( partitions + i * 16 + 4 );
					if ( start == 0 || first < 0 ) continue;
					for ( int k = first * 3; k < Math.Min( first + count, triCount ) * 3; k++ )
						data.Indices[k] = Math.Min( start + zone.U16( tris + (uint)k * 2 ), vertCount - 1 );
				}
			}

			// leaves of the collision tree (0x20: material at +0xC, child count at +0xE, partition at +0x1C) name the
			// material of a partition's triangles
			if ( zone.IsValid( partitions, 16 * partitionCount ) && zone.IsValid( trees, 0x20 * treeCount ) )
			{
				for ( uint i = 0; i < treeCount; i++ )
				{
					uint tree = trees + i * 0x20;
					if ( zone.U16( tree + 0xE ) != 0 ) continue;
					int partition = zone.I32( tree + 0x1C );
					if ( partition < 0 || partition >= partitionCount ) continue;
					int surface = MaterialSurface( zone.U16( tree + 0xC ) );
					var kind = Contents.TriangleKind( MaterialContents( zone.U16( tree + 0xC ) ), surface );
					int count = zone.U8( partitions + (uint)partition * 16 ), first = zone.I32( partitions + (uint)partition * 16 + 4 );
					for ( int t = first; t < first + count && t >= 0 && t < triCount; t++ ) (data.TriangleSurfaces[t], data.TriangleKinds[t]) = (surface, kind);
				}
			}
		}

		return data;
	}

	/// <summary>
	/// cbrush_t (0x30): the count of sides and the sides at +8 (16 bytes, a pointer to the plane first), inside a box given
	/// by its middle and half its size. A point is inside a plane when dot(normal, point) is no more than its distance.
	/// </summary>
	public static BrushData ReadBrush( Zone zone, uint brush, uint bounds )
	{
		var planes = new List<(double X, double Y, double Z, double D)>();
		for ( int axis = 0; axis < 3; axis++ )
		{
			double middle = zone.F32( bounds + (uint)axis * 4 ), half = zone.F32( bounds + 0xC + (uint)axis * 4 );
			if ( half <= 0 ) return null;
			planes.Add( (axis == 0 ? -1 : 0, axis == 1 ? -1 : 0, axis == 2 ? -1 : 0, half - middle) );
			planes.Add( (axis == 0 ? 1 : 0, axis == 1 ? 1 : 0, axis == 2 ? 1 : 0, middle + half) );
		}

		int sideCount = zone.U16( brush );
		uint sides = zone.U32( brush + 8 );
		if ( sideCount > 0 && zone.IsValid( sides, 16 * sideCount ) )
		{
			for ( uint i = 0; i < sideCount; i++ )
			{
				uint plane = zone.U32( sides + i * 16 );
				if ( !zone.IsValid( plane, 16 ) ) continue;
				planes.Add( (zone.F32( plane ), zone.F32( plane + 4 ), zone.F32( plane + 8 ), zone.F32( plane + 12 )) );
			}
		}

		var points = HullPoints( planes );
		if ( points.Count < 12 ) return null;
		return new BrushData { Points = points.ToArray() };
	}

	/// <summary>
	/// The brushes of the level's entities. Each brush model after the first, which is the level (0x44 each at +0x108),
	/// names at +0x40 the root of a tree of nodes (24 bytes) whose leaves list brush indices: a node holds a count of
	/// brushes at +2 and a pointer to them at +8, or failing that the offsets of its two children at +16.
	/// </summary>
	static Dictionary<int, int> EntityBrushes( Zone zone, uint clipMap )
	{
		var result = new Dictionary<int, int>();
		int modelCount = zone.I32( clipMap + 0x100 ), nodeCount = zone.I32( clipMap + 0x78 );
		uint models = zone.U32( clipMap + 0x108 ), nodes = zone.U32( clipMap + 0x80 );
		if ( modelCount <= 1 || !zone.IsValid( models, 0x44 * modelCount ) || !zone.IsValid( nodes, 24 * nodeCount ) ) return result;

		var pending = new Stack<int>();
		var seen = new HashSet<int>();
		for ( uint m = 1; m < modelCount; m++ )
		{
			int root = zone.I32( models + m * 0x44 + 0x40 );
			if ( root > 0 ) pending.Push( root );
			while ( pending.Count > 0 )
			{
				int index = pending.Pop();
				if ( index <= 0 || index >= nodeCount || !seen.Add( index ) ) continue;
				uint node = nodes + (uint)index * 24;
				int count = zone.I16( node + 2 );
				if ( count > 0 )
				{
					uint list = zone.U32( node + 8 );
					if ( !zone.IsValid( list, 2 * count ) ) continue;
					for ( uint i = 0; i < count; i++ ) result[zone.U16( list + i * 2 )] = (int)m;
				}
				else
				{
					pending.Push( index + zone.U16( node + 16 ) );
					pending.Push( index + zone.U16( node + 18 ) );
				}
			}
		}
		return result;
	}

	/// <summary>The corners of the solid a set of planes encloses: where three planes meet inside all the others.</summary>
	static List<float> HullPoints( List<(double X, double Y, double Z, double D)> planes )
	{
		var points = new List<float>();
		const double epsilon = 0.05;
		for ( int a = 0; a < planes.Count; a++ )
		{
			for ( int b = a + 1; b < planes.Count; b++ )
			{
				for ( int c = b + 1; c < planes.Count; c++ )
				{
					var (ax, ay, az, ad) = planes[a];
					var (bx, by, bz, bd) = planes[b];
					var (cx, cy, cz, cd) = planes[c];

					// cross products of the normals, and the determinant
					double bcx = by * cz - bz * cy, bcy = bz * cx - bx * cz, bcz = bx * cy - by * cx;
					double det = ax * bcx + ay * bcy + az * bcz;
					if ( Math.Abs( det ) < 1e-6 ) continue;
					double cax = cy * az - cz * ay, cay = cz * ax - cx * az, caz = cx * ay - cy * ax;
					double abx = ay * bz - az * by, aby = az * bx - ax * bz, abz = ax * by - ay * bx;
					double x = (ad * bcx + bd * cax + cd * abx) / det;
					double y = (ad * bcy + bd * cay + cd * aby) / det;
					double z = (ad * bcz + bd * caz + cd * abz) / det;

					bool inside = true;
					for ( int i = 0; i < planes.Count && inside; i++ )
						inside = planes[i].X * x + planes[i].Y * y + planes[i].Z * z <= planes[i].D + epsilon;
					if ( !inside ) continue;

					bool known = false;
					for ( int i = 0; i < points.Count && !known; i += 3 )
						known = Math.Abs( points[i] - x ) < epsilon && Math.Abs( points[i + 1] - y ) < epsilon && Math.Abs( points[i + 2] - z ) < epsilon;
					if ( known ) continue;
					points.Add( (float)x );
					points.Add( (float)y );
					points.Add( (float)z );
				}
			}
		}
		return points;
	}

	/// <summary>Inverse of a 3x3 matrix; false when it has none.</summary>
	static bool Invert( float[] m, float[] result )
	{
		double a = m[0], b = m[1], c = m[2], d = m[3], e = m[4], f = m[5], g = m[6], h = m[7], i = m[8];
		double det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
		if ( Math.Abs( det ) < 1e-12 ) return false;
		result[0] = (float)((e * i - f * h) / det); result[1] = (float)((c * h - b * i) / det); result[2] = (float)((b * f - c * e) / det);
		result[3] = (float)((f * g - d * i) / det); result[4] = (float)((a * i - c * g) / det); result[5] = (float)((c * d - a * f) / det);
		result[6] = (float)((d * h - e * g) / det); result[7] = (float)((b * g - a * h) / det); result[8] = (float)((a * e - b * d) / det);
		return true;
	}

	/// <summary>
	/// A model's collision triangles, in model space: XModelCollSurf (0x30) at +0x148 with their count at +0x150, each a list
	/// of 48 byte triangles stored as a plane and two vectors giving a point's coordinates along two edges, with the bone
	/// the surface belongs to at +0x24.
	/// </summary>
	public static List<(int Contents, int Surface, float[] Triangles, int Bone)> ReadModelCollision( Zone zone, uint model )
	{
		var result = new List<(int, int, float[], int)>();
		uint surfs = zone.U32( model + 0x148 );
		int count = zone.I32( model + 0x150 );
		if ( count <= 0 || !zone.IsValid( surfs, 0x30 * count ) ) return result;

		for ( uint s = 0; s < count; s++ )
		{
			uint surf = surfs + s * 0x30;
			uint tris = zone.U32( surf );
			int triCount = zone.I32( surf + 8 );
			if ( triCount <= 0 || !zone.IsValid( tris, 48 * triCount ) ) continue;

			var points = new List<float>();
			var m = new float[9];
			var inverse = new float[9];
			for ( uint t = 0; t < triCount; t++ )
			{
				uint tri = tris + t * 48;
				for ( uint k = 0; k < 3; k++ )
				{
					m[k] = zone.F32( tri + k * 4 );
					m[3 + k] = zone.F32( tri + 16 + k * 4 );
					m[6 + k] = zone.F32( tri + 32 + k * 4 );
				}
				if ( !Invert( m, inverse ) ) continue;
				float d = zone.F32( tri + 12 ), sw = zone.F32( tri + 28 ), tw = zone.F32( tri + 44 );

				// corners are where the two edge coordinates are (0,0), (1,0) and (0,1)
				Span<float> corners = stackalloc float[9];
				for ( int corner = 0; corner < 3; corner++ )
				{
					float sv = sw + (corner == 1 ? 1 : 0), tv = tw + (corner == 2 ? 1 : 0);
					for ( int axis = 0; axis < 3; axis++ )
						corners[corner * 3 + axis] = inverse[axis * 3] * d + inverse[axis * 3 + 1] * sv + inverse[axis * 3 + 2] * tv;
				}

				// wind them so the face points the way the plane does
				float ux = corners[3] - corners[0], uy = corners[4] - corners[1], uz = corners[5] - corners[2];
				float vx = corners[6] - corners[0], vy = corners[7] - corners[1], vz = corners[8] - corners[2];
				float facing = (uy * vz - uz * vy) * m[0] + (uz * vx - ux * vz) * m[1] + (ux * vy - uy * vx) * m[2];
				foreach ( int corner in facing >= 0 ? stackalloc int[] { 0, 1, 2 } : stackalloc int[] { 0, 2, 1 } )
					for ( int axis = 0; axis < 3; axis++ ) points.Add( corners[corner * 3 + axis] );
			}
			if ( points.Count > 0 ) result.Add( (zone.I32( surf + 0x28 ), Contents.SurfaceType( zone.U32( surf + 0x2C ) ), points.ToArray(), zone.I32( surf + 0x24 )) );
		}
		return result;
	}
}
