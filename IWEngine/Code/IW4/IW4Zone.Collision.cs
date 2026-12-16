using IWEngine.Formats;

namespace IWEngine.IW4;

sealed partial class IW4Zone
{
	/// <summary>How many vertices of the collision map a partition's block number counts in.</summary>
	const int VertexBlock = 1024;

	/// <summary>The collision map: brushes at +0x110 and terrain triangles at +0xA8 and +0xB8.</summary>
	public override ClipMapData ReadClipMap( uint clipMap )
	{
		var data = new ClipMapData();

		// materials (0x10): a name, then surface flags at +8 and contents at +0xC
		int materialCount = I32( clipMap + 0x28 );
		uint materials = U32( clipMap + 0x30 );
		bool hasMaterials = IsValid( materials, 0x10 * materialCount );
		int MaterialSurface( int index ) => hasMaterials && index >= 0 && index < materialCount ? Contents.SurfaceType( U32( materials + (uint)index * 0x10 + 8 ) ) : 0;
		bool MaterialLadder( long index ) => hasMaterials && index >= 0 && index < materialCount && (U32( materials + (uint)index * 0x10 + 8 ) & Contents.SurfaceLadder) != 0;

		int MaterialContents( int index ) => hasMaterials && index >= 0 && index < materialCount ? I32( materials + (uint)index * 0x10 + 0xC ) : Contents.Solid;

		// cbrush_t (0x30), then beside them the box around each (0x18) and what each holds
		int brushCount = U16( clipMap + 0x110 );
		uint brushes = U32( clipMap + 0x118 ), bounds = U32( clipMap + 0x120 ), contents = U32( clipMap + 0x128 );
		if ( IsValid( brushes, 0x30 * brushCount ) && IsValid( bounds, 0x18 * brushCount ) && IsValid( contents, 4 * brushCount ) )
		{
			var owned = EntityBrushes( clipMap );
			for ( uint i = 0; i < brushCount; i++ )
			{
				uint at = brushes + i * 0x30;
				var brush = ReadBrush( at, bounds + i * 0x18 );
				if ( brush is null ) continue;
				brush.Contents = I32( contents + i * 4 );
				brush.Glass = U16( at + 2 );
				// triggers and the like belong to entities, and are not part of the level's own collision
				brush.Model = owned.GetValueOrDefault( (int)i );

				// the six sides along the axes name their materials at +0x18, the last being the top; a side with a tool
				// texture says nothing of what the brush is made of, so the first that does is taken
				foreach ( uint side in (uint[])[5, 4, 0, 1, 2, 3] )
				{
					brush.Surface = MaterialSurface( I16( at + 0x18 + side * 2 ) );
					if ( brush.Surface != 0 ) break;
				}

				// any side can carry the ladder: the six along the axes, or the others (16 bytes, the material at +8)
				for ( uint side = 0; side < 6 && !brush.Ladder; side++ )
					brush.Ladder = MaterialLadder( I16( at + 0x18 + side * 2 ) );
				int sideCount = U16( at );
				uint sides = U32( at + 8 );
				for ( uint side = 0; !brush.Ladder && side < sideCount && IsValid( sides, 16 * sideCount ); side++ )
					brush.Ladder = MaterialLadder( U16( sides + side * 16 + 8 ) );
				data.Brushes.Add( brush );
			}
		}

		int vertCount = I32( clipMap + 0xA8 ), triCount = I32( clipMap + 0xB8 );
		uint verts = U32( clipMap + 0xB0 ), tris = U32( clipMap + 0xC0 );
		if ( vertCount > 0 && triCount > 0 && IsValid( verts, 12 * vertCount ) && IsValid( tris, 6 * triCount ) )
		{
			data.Vertices = new float[vertCount * 3];
			for ( uint i = 0; i < vertCount * 3; i++ ) data.Vertices[i] = F32( verts + i * 4 );
			data.Indices = new int[triCount * 3];
			for ( uint i = 0; i < triCount * 3; i++ ) data.Indices[i] = Math.Min( (int)U16( tris + i * 2 ), vertCount - 1 );

			// a partition is a run of triangles (16 bytes: their count, the block of vertices at +2, the first triangle at
			// +4). Indices are 16 bits, so a level with more vertices than those reach counts them from its partition's block
			data.TriangleSurfaces = new int[triCount];
			data.TriangleKinds = new CollisionKind[triCount];
			Array.Fill( data.TriangleKinds, CollisionKind.Solid );
			int partitionCount = I32( clipMap + 0xE0 ), treeCount = I32( clipMap + 0xF0 );
			uint partitions = U32( clipMap + 0xE8 ), trees = U32( clipMap + 0xF8 );
			if ( IsValid( partitions, 16 * partitionCount ) )
			{
				for ( uint i = 0; i < partitionCount; i++ )
				{
					int count = U8( partitions + i * 16 ), start = U8( partitions + i * 16 + 2 ) * VertexBlock, first = I32( partitions + i * 16 + 4 );
					if ( start == 0 || first < 0 ) continue;
					for ( int k = first * 3; k < Math.Min( first + count, triCount ) * 3; k++ )
						data.Indices[k] = Math.Min( start + U16( tris + (uint)k * 2 ), vertCount - 1 );
				}
			}

			// leaves of the collision tree (0x20: material at +0xC, child count at +0xE, partition at +0x1C) name the
			// material of a partition's triangles
			if ( IsValid( partitions, 16 * partitionCount ) && IsValid( trees, 0x20 * treeCount ) )
			{
				for ( uint i = 0; i < treeCount; i++ )
				{
					uint tree = trees + i * 0x20;
					if ( U16( tree + 0xE ) != 0 ) continue;
					int partition = I32( tree + 0x1C );
					if ( partition < 0 || partition >= partitionCount ) continue;
					int surface = MaterialSurface( U16( tree + 0xC ) );
					var kind = Contents.TriangleKind( MaterialContents( U16( tree + 0xC ) ), surface );
					int count = U8( partitions + (uint)partition * 16 ), first = I32( partitions + (uint)partition * 16 + 4 );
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
	public BrushData ReadBrush( uint brush, uint bounds )
	{
		var planes = new List<(double X, double Y, double Z, double D)>();
		for ( int axis = 0; axis < 3; axis++ )
		{
			double middle = F32( bounds + (uint)axis * 4 ), half = F32( bounds + 0xC + (uint)axis * 4 );
			if ( half <= 0 ) return null;
			planes.Add( (axis == 0 ? -1 : 0, axis == 1 ? -1 : 0, axis == 2 ? -1 : 0, half - middle) );
			planes.Add( (axis == 0 ? 1 : 0, axis == 1 ? 1 : 0, axis == 2 ? 1 : 0, middle + half) );
		}

		int sideCount = U16( brush );
		uint sides = U32( brush + 8 );
		if ( sideCount > 0 && IsValid( sides, 16 * sideCount ) )
		{
			for ( uint i = 0; i < sideCount; i++ )
			{
				uint plane = U32( sides + i * 16 );
				if ( !IsValid( plane, 16 ) ) continue;
				planes.Add( (F32( plane ), F32( plane + 4 ), F32( plane + 8 ), F32( plane + 12 )) );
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
	Dictionary<int, int> EntityBrushes( uint clipMap )
	{
		var result = new Dictionary<int, int>();
		int modelCount = I32( clipMap + 0x100 ), nodeCount = I32( clipMap + 0x78 );
		uint models = U32( clipMap + 0x108 ), nodes = U32( clipMap + 0x80 );
		if ( modelCount <= 1 || !IsValid( models, 0x44 * modelCount ) || !IsValid( nodes, 24 * nodeCount ) ) return result;

		var pending = new Stack<int>();
		var seen = new HashSet<int>();
		for ( uint m = 1; m < modelCount; m++ )
		{
			int root = I32( models + m * 0x44 + 0x40 );
			if ( root > 0 ) pending.Push( root );
			while ( pending.Count > 0 )
			{
				int index = pending.Pop();
				if ( index <= 0 || index >= nodeCount || !seen.Add( index ) ) continue;
				uint node = nodes + (uint)index * 24;
				int count = I16( node + 2 );
				if ( count > 0 )
				{
					uint list = U32( node + 8 );
					if ( !IsValid( list, 2 * count ) ) continue;
					for ( uint i = 0; i < count; i++ ) result[U16( list + i * 2 )] = (int)m;
				}
				else
				{
					pending.Push( index + U16( node + 16 ) );
					pending.Push( index + U16( node + 18 ) );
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
	public override List<(int Contents, int Surface, float[] Triangles, int Bone)> ReadModelCollision( uint model )
	{
		var result = new List<(int, int, float[], int)>();
		uint surfs = U32( model + 0x148 );
		int count = I32( model + 0x150 );
		if ( count <= 0 || !IsValid( surfs, 0x30 * count ) ) return result;

		for ( uint s = 0; s < count; s++ )
		{
			uint surf = surfs + s * 0x30;
			uint tris = U32( surf );
			int triCount = I32( surf + 8 );
			if ( triCount <= 0 || !IsValid( tris, 48 * triCount ) ) continue;

			var points = new List<float>();
			var m = new float[9];
			var inverse = new float[9];
			for ( uint t = 0; t < triCount; t++ )
			{
				uint tri = tris + t * 48;
				for ( uint k = 0; k < 3; k++ )
				{
					m[k] = F32( tri + k * 4 );
					m[3 + k] = F32( tri + 16 + k * 4 );
					m[6 + k] = F32( tri + 32 + k * 4 );
				}
				if ( !Invert( m, inverse ) ) continue;
				float d = F32( tri + 12 ), sw = F32( tri + 28 ), tw = F32( tri + 44 );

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
			if ( points.Count > 0 ) result.Add( (I32( surf + 0x28 ), Contents.SurfaceType( U32( surf + 0x2C ) ), points.ToArray(), I32( surf + 0x24 )) );
		}
		return result;
	}
}
