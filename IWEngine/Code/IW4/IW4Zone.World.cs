using IWEngine.Formats;

namespace IWEngine.IW4;

// Stream layout of models, collision and the render world. Offsets and sizes are those of the 64-bit game.
sealed partial class IW4Zone
{
	// ---- layout helpers ----------------------------------------------------------------------

	/// <summary>A pointer whose data always follows when it is set. Returns where the data goes, or 0.</summary>
	uint Place( uint ptrAddr, uint mask )
	{
		if ( U32( ptrAddr ) == 0 ) return 0;
		uint addr = Alloc( mask );
		W32( ptrAddr, addr );
		return addr;
	}

	/// <summary>A pointer whose data follows only when marked inline (otherwise it refers to earlier data).</summary>
	uint PlaceOpt( uint ptrAddr, uint mask )
	{
		if ( U32( ptrAddr ) != Inline ) return 0;
		uint addr = Alloc( mask );
		W32( ptrAddr, addr );
		return addr;
	}

	/// <summary>Plain data behind an always-inline pointer.</summary>
	uint Data( uint ptrAddr, uint mask, int len )
	{
		uint addr = Place( ptrAddr, mask );
		if ( addr != 0 ) Load( true, addr, len );
		return addr;
	}

	/// <summary>Plain data behind a pointer that may refer to earlier data instead.</summary>
	uint DataOpt( uint ptrAddr, uint mask, int len )
	{
		uint addr = PlaceOpt( ptrAddr, mask );
		if ( addr != 0 ) Load( true, addr, len );
		return addr;
	}

	/// <summary>Plain data in the zero-filled runtime block.</summary>
	void RuntimeData( uint ptrAddr, uint mask, int len )
	{
		Push( BlockRuntime );
		Data( ptrAddr, mask, len );
		Pop();
	}

	// ---- models ------------------------------------------------------------------------------

	// XModelSurfs (0x30): the surfaces of one detail level, 0x58 each
	void Load_XModelSurfs( uint p )
	{
		int count = U16( p + 0x10 );
		uint surfs = Data( p + 8, 3, 0x58 * count );
		for ( uint i = 0; surfs != 0 && i < count; i++ ) Load_XSurface( surfs + i * 0x58 );
	}

	// XSurface (0x58): vertices go to the vertex block, triangles to the index block
	void Load_XSurface( uint p )
	{
		int weights = I16( p + 0x18 ) + 3 * I16( p + 0x1A ) + 5 * I16( p + 0x1C ) + 7 * I16( p + 0x1E );
		DataOpt( p + 0x20, 1, 2 * weights );

		Push( BlockVertex );
		DataOpt( p + 0x28, 15, 0x20 * U16( p + 2 ) );
		Pop();

		int listCount = I32( p + 0x30 );
		uint lists = DataOpt( p + 0x38, 3, 0x10 * listCount );
		for ( uint i = 0; lists != 0 && i < listCount; i++ )
		{
			// XSurfaceCollisionTree (0x38)
			uint tree = DataOpt( lists + i * 0x10 + 8, 3, 0x38 );
			if ( tree == 0 ) continue;
			Data( tree + 0x20, 15, 0x10 * I32( tree + 0x18 ) );
			Data( tree + 0x30, 1, 2 * I32( tree + 0x28 ) );
		}

		Push( BlockIndex );
		DataOpt( p + 0x10, 15, 6 * U16( p + 4 ) );
		Pop();
	}

	// XModel (0x198)
	void Load_XModel( uint p )
	{
		int bones = U8( p + 8 ), roots = U8( p + 9 ), surfs = U8( p + 0xA );
		DataOpt( p + 0x28, 1, 2 * bones );               // bone names (script strings)
		DataOpt( p + 0x30, 0, bones - roots );           // parents
		DataOpt( p + 0x38, 1, 8 * (bones - roots) );     // rotations
		DataOpt( p + 0x40, 3, 12 * (bones - roots) );    // translations
		DataOpt( p + 0x48, 0, bones );                   // part classification
		DataOpt( p + 0x50, 3, 0x20 * bones );            // base matrices

		uint materials = Data( p + 0x58, 3, 8 * surfs );
		if ( materials != 0 ) AssetArray( XAssetType.Material, materials, surfs );

		// XModelLodInfo (0x38)
		for ( uint i = 0; i < 4; i++ ) Asset( XAssetType.XModelSurfs, p + 0x60 + i * 0x38 + 8 );

		int collCount = I32( p + 0x150 );
		uint coll = Data( p + 0x148, 3, 0x30 * collCount );
		for ( uint i = 0; coll != 0 && i < collCount; i++ ) Data( coll + i * 0x30, 3, 0x30 * I32( coll + i * 0x30 + 8 ) );

		Data( p + 0x158, 3, 0x1C * bones );              // bone bounds
		Asset( XAssetType.PhysPreset, p + 0x188 );
		Asset( XAssetType.PhysCollmap, p + 0x190 );
	}

	// ---- collision and game world ------------------------------------------------------------

	// clipMap_t (0x200)
	void Load_ClipMap( uint p )
	{
		DataOpt( p + 0x10, 3, 0x14 * I32( p + 0xC ) );           // planes

		int modelCount = I32( p + 0x18 );
		uint models = Data( p + 0x20, 3, 0x50 * modelCount );    // static models
		for ( uint i = 0; models != 0 && i < modelCount; i++ ) Asset( XAssetType.XModel, models + i * 0x50 );

		int materialCount = I32( p + 0x28 );
		uint materials = Data( p + 0x30, 3, 0x10 * materialCount );
		for ( uint i = 0; materials != 0 && i < materialCount; i++ ) XString( materials + i * 0x10 );

		Load_Planed( p + 0x40, I32( p + 0x38 ) );                // brush sides
		Data( p + 0x50, 0, I32( p + 0x48 ) );                    // brush edges
		Load_Planed( p + 0x60, I32( p + 0x58 ) );                // nodes
		Data( p + 0x70, 3, 0x28 * I32( p + 0x68 ) );             // leafs
		Data( p + 0x90, 1, 2 * I32( p + 0x88 ) );                // leaf brushes

		int leafNodeCount = I32( p + 0x78 );
		uint leafNodes = Data( p + 0x80, 3, 0x18 * leafNodeCount );
		for ( uint i = 0; leafNodes != 0 && i < leafNodeCount; i++ )
		{
			uint node = leafNodes + i * 0x18;
			int count = I16( node + 2 );
			if ( count > 0 ) DataOpt( node + 8, 1, 2 * count );
		}

		Data( p + 0xA0, 3, 4 * I32( p + 0x98 ) );                // leaf surfaces
		Data( p + 0xB0, 3, 12 * I32( p + 0xA8 ) );               // vertices
		Data( p + 0xC0, 1, 6 * I32( p + 0xB8 ) );                // triangle indices
		Data( p + 0xC8, 0, ((I32( p + 0xB8 ) * 3 + 31) >> 3) & ~3 );
		Data( p + 0xD8, 3, 0x1C * I32( p + 0xD0 ) );             // borders

		int partitionCount = I32( p + 0xE0 );
		uint partitions = Data( p + 0xE8, 3, 0x10 * partitionCount );
		for ( uint i = 0; partitions != 0 && i < partitionCount; i++ ) DataOpt( partitions + i * 0x10 + 8, 3, 0x1C );

		Data( p + 0xF8, 15, 0x20 * I32( p + 0xF0 ) );            // aabb trees
		Data( p + 0x108, 3, 0x44 * I32( p + 0x100 ) );           // submodels

		// cbrush_t (0x30), then the box around each (0x18: middle and half size) and what it holds
		int brushCount = U16( p + 0x110 );
		uint brushes = Data( p + 0x118, 127, 0x30 * brushCount );
		for ( uint i = 0; brushes != 0 && i < brushCount; i++ )
		{
			uint side = DataOpt( brushes + i * 0x30 + 8, 3, 0x10 );
			if ( side != 0 ) DataOpt( side, 3, 0x14 );
			DataOpt( brushes + i * 0x30 + 0x10, 0, 1 );
		}
		Data( p + 0x120, 127, 0x18 * brushCount );
		Data( p + 0x128, 3, 4 * brushCount );

		Data( p + 0x140, 3, 0x1C * U16( p + 0x138 ) );           // static model nodes
		Asset( XAssetType.MapEnts, p + 0x130 );

		int dynEnts = U16( p + 0x148 ), dynEntsColl = U16( p + 0x14A );
		Load_DynEntityDefs( p + 0x150, dynEnts );
		Load_DynEntityDefs( p + 0x158, dynEntsColl );
		RuntimeData( p + 0x160, 3, 0x20 * dynEnts );
		RuntimeData( p + 0x168, 3, 0x20 * dynEntsColl );
		RuntimeData( p + 0x170, 3, 0x10 * dynEnts );
		RuntimeData( p + 0x178, 3, 0x10 * dynEntsColl );
		RuntimeData( p + 0x180, 3, 0x14 * dynEnts );
		RuntimeData( p + 0x188, 3, 0x14 * dynEntsColl );
	}

	// entries of 0x10 that each start with a pointer to a plane
	void Load_Planed( uint ptrAddr, int count )
	{
		uint entries = Data( ptrAddr, 3, 0x10 * count );
		for ( uint i = 0; entries != 0 && i < count; i++ ) DataOpt( entries + i * 0x10, 3, 0x14 );
	}

	// DynEntityDef (0x70)
	void Load_DynEntityDefs( uint ptrAddr, int count )
	{
		uint defs = Data( ptrAddr, 3, 0x70 * count );
		for ( uint i = 0; defs != 0 && i < count; i++ )
		{
			uint def = defs + i * 0x70;
			Asset( XAssetType.XModel, def + 0x20 );
			Asset( XAssetType.Fx, def + 0x30 );
			Asset( XAssetType.PhysPreset, def + 0x38 );
		}
	}

	// MapEnts (0x58)
	void Load_MapEnts( uint p )
	{
		Load_AddonMapEnts( p );
		int count = U8( p + 0x50 );
		uint stages = Data( p + 0x48, 3, 0x18 * count );
		for ( uint i = 0; stages != 0 && i < count; i++ ) XString( stages + i * 0x18 );
	}

	// AddonMapEnts (0x48): the entities, then the models, hulls and slabs of triggers
	void Load_AddonMapEnts( uint p )
	{
		Data( p + 8, 0, I32( p + 0x10 ) );
		Data( p + 0x20, 3, 8 * I32( p + 0x18 ) );
		Data( p + 0x30, 3, 0x20 * I32( p + 0x28 ) );
		Data( p + 0x40, 3, 0x14 * I32( p + 0x38 ) );
	}

	// ComWorld (0x18): lights of 0x48
	void Load_ComWorld( uint p )
	{
		int count = I32( p + 0xC );
		uint lights = Data( p + 0x10, 3, 0x48 * count );
		for ( uint i = 0; lights != 0 && i < count; i++ ) XString( lights + i * 0x48 + 0x40 );
	}

	// GameWorldSp (0x70): paths, vehicle tracks and glass
	void Load_GameWorldSp( uint p )
	{
		uint path = p + 8;
		int nodeCount = I32( path );
		uint nodes = Data( path + 8, 3, 0xA8 * nodeCount );
		for ( uint i = 0; nodes != 0 && i < nodeCount; i++ )
		{
			uint node = nodes + i * 0xA8;
			Data( node + 0x40, 3, 12 * U16( node + 0x38 ) );     // links
		}

		RuntimeData( path + 0x10, 15, 0x10 * nodeCount );
		Data( path + 0x20, 1, 2 * nodeCount );
		Data( path + 0x28, 1, 2 * nodeCount );
		Data( path + 0x38, 0, I32( path + 0x30 ) );

		int treeCount = I32( path + 0x40 );
		uint trees = Data( path + 0x48, 3, 0x18 * treeCount );
		for ( uint i = 0; trees != 0 && i < treeCount; i++ ) Load_PathNodeTree( trees + i * 0x18 );

		int trackCount = I32( p + 0x60 );
		uint tracks = DataOpt( p + 0x58, 3, 0x48 * trackCount );
		for ( uint i = 0; tracks != 0 && i < trackCount; i++ ) Load_VehicleTrack( tracks + i * 0x48 );
		Load_GlassData( p + 0x68 );
	}

	// pathnode_tree_t (0x18): a negative axis marks a leaf holding node indices
	void Load_PathNodeTree( uint p )
	{
		if ( I32( p ) < 0 )
		{
			Data( p + 0x10, 1, 2 * I32( p + 8 ) );
			return;
		}

		for ( uint i = 0; i < 2; i++ )
		{
			uint child = DataOpt( p + 8 + i * 8, 3, 0x18 );
			if ( child != 0 ) Load_PathNodeTree( child );
		}
	}

	// VehicleTrackSegment (0x48): sectors of 0x48 with their obstacles, then the segments after and before it
	void Load_VehicleTrack( uint p )
	{
		XString( p );
		int sectorCount = I32( p + 0x10 );
		uint sectors = Data( p + 8, 3, 0x48 * sectorCount );
		for ( uint i = 0; sectors != 0 && i < sectorCount; i++ ) Data( sectors + i * 0x48 + 0x38, 3, 12 * I32( sectors + i * 0x48 + 0x40 ) );

		for ( uint k = 0; k < 2; k++ )
		{
			int count = I32( p + 0x20 + k * 0x10 );
			uint branches = Data( p + 0x18 + k * 0x10, 3, 8 * count );
			for ( uint i = 0; branches != 0 && i < count; i++ )
			{
				uint branch = DataOpt( branches + i * 8, 3, 0x48 );
				if ( branch != 0 ) Load_VehicleTrack( branch );
			}
		}
	}

	// G_GlassData (0x90): pieces, then names that each cover a list of pieces
	void Load_GlassData( uint ptrAddr )
	{
		uint p = Data( ptrAddr, 3, 0x90 );
		if ( p == 0 ) return;
		Data( p, 3, 12 * I32( p + 8 ) );
		int count = I32( p + 0x10 );
		uint names = Data( p + 0x18, 3, 0x18 * count );
		for ( uint i = 0; names != 0 && i < count; i++ )
		{
			uint name = names + i * 0x18;
			XString( name );
			Data( name + 0x10, 1, 2 * U16( name + 0xA ) );
		}
	}

	// FxWorld (0xB0): the glass that can be broken, a system of 0xA8 at +8
	void Load_FxWorld( uint p )
	{
		uint glass = p + 8;
		int defCount = I32( glass + 8 );
		uint defs = Data( glass + 0x30, 3, 0x30 * defCount );
		for ( uint i = 0; defs != 0 && i < defCount; i++ )
		{
			uint def = defs + i * 0x30;
			Asset( XAssetType.PhysPreset, def + 0x28 );
			AssetArray( XAssetType.Material, def + 0x18, 2 );
		}

		int limit = I32( glass + 0xC ), words = I32( glass + 0x10 ), initial = I32( glass + 0x14 );
		RuntimeData( glass + 0x38, 3, 0x20 * limit );
		RuntimeData( glass + 0x40, 3, 0x20 * limit );
		RuntimeData( glass + 0x48, 3, 0x30 * limit );
		RuntimeData( glass + 0x50, 3, 4 * I32( glass + 0x24 ) );
		RuntimeData( glass + 0x58, 3, 4 * words );
		RuntimeData( glass + 0x60, 3, 4 * I32( glass + 0x18 ) * words );
		RuntimeData( glass + 0x68, 15, (limit + 15) & ~15 );
		RuntimeData( glass + 0x70, 3, 12 * limit );
		RuntimeData( glass + 0x78, 15, 4 * ((limit + 3) & ~3) );
		Data( glass + 0x80, 1, 2 * initial );
		Data( glass + 0x88, 3, 0x34 * initial );
		Data( glass + 0x90, 3, 4 * I32( glass + 0x2C ) );
	}

	// ---- GfxWorld ----------------------------------------------------------------------------

	// GfxWorld (0x3B0)
	void Load_GfxWorld( uint p )
	{
		XString( p + 8 );

		int skyCount = I32( p + 0x1C );
		uint skies = Data( p + 0x20, 3, 0x20 * skyCount );
		for ( uint i = 0; skies != 0 && i < skyCount; i++ )
		{
			uint sky = skies + i * 0x20;
			Data( sky + 8, 3, 4 * I32( sky ) );
			Asset( XAssetType.Image, sky + 0x10 );
		}

		// planes and nodes
		int cellCount = I32( p + 0x40 );
		DataOpt( p + 0x48, 3, 0x14 * I32( p + 0x10 ) );
		Data( p + 0x50, 1, 2 * I32( p + 0x14 ) );
		RuntimeData( p + 0x58, 3, 0x800 * cellCount );

		// trees, counted by cell
		uint treeCounts = Data( p + 0x60, 3, 4 * cellCount );
		uint cellTrees = Data( p + 0x68, 127, 8 * cellCount );
		for ( uint i = 0; cellTrees != 0 && i < cellCount; i++ )
		{
			int count = I32( treeCounts + i * 4 );
			uint trees = Data( cellTrees + i * 8, 3, 0x38 * count );
			for ( uint j = 0; trees != 0 && j < count; j++ ) DataOpt( trees + j * 0x38 + 0x28, 1, 2 * U16( trees + j * 0x38 + 0x22 ) );
		}

		// cells, with the portals between them
		uint cells = Data( p + 0x70, 3, 0x38 * cellCount );
		for ( uint i = 0; cells != 0 && i < cellCount; i++ )
		{
			uint cell = cells + i * 0x38;
			int portalCount = I32( cell + 0x18 );
			uint portals = Data( cell + 0x20, 3, 0x50 * portalCount );
			for ( uint j = 0; portals != 0 && j < portalCount; j++ ) Data( portals + j * 0x50 + 0x28, 3, 12 * U8( portals + j * 0x50 + 0x32 ) );
			Data( cell + 0x30, 0, U8( cell + 0x28 ) );
		}

		Load_GfxWorldDraw( p + 0x78 );
		Load_GfxLightGrid( p + 0x108 );

		Data( p + 0x168, 3, 0x3C * I32( p + 0x160 ) );           // brush models

		int materialCount = I32( p + 0x18C );
		uint materials = Data( p + 0x190, 3, 0x10 * materialCount );
		for ( uint i = 0; materials != 0 && i < materialCount; i++ ) Asset( XAssetType.Material, materials + i * 0x10 );

		AssetArray( XAssetType.Material, p + 0x1A0, 2 );         // sun flare
		Asset( XAssetType.Image, p + 0x248 );

		int firstLight = I32( p + 0x28 ), lightCount = I32( p + 0x2C ), lights = lightCount - firstLight;
		int dynModels = I32( p + 0x350 ), dynBrushes = I32( p + 0x354 );
		RuntimeData( p + 0x250, 3, 4 * ((cellCount + 31) >> 5) * cellCount );
		RuntimeData( p + 0x258, 3, 4 * ((cellCount + 31) >> 5) );
		RuntimeData( p + 0x260, 3, 6 * dynModels );
		RuntimeData( p + 0x268, 3, 4 * dynBrushes );
		RuntimeData( p + 0x270, 3, lights * 0x8000 - 0x8000 );
		RuntimeData( p + 0x278, 3, 4 * (lights - 1) * dynModels );
		RuntimeData( p + 0x280, 3, 4 * (lights - 1) * dynBrushes );
		RuntimeData( p + 0x288, 0, dynModels );

		uint shadows = Data( p + 0x290, 3, 0x18 * lightCount );
		for ( uint i = 0; shadows != 0 && i < lightCount; i++ )
		{
			uint shadow = shadows + i * 0x18;
			Data( shadow + 8, 1, 2 * U16( shadow ) );
			Data( shadow + 0x10, 1, 2 * U16( shadow + 2 ) );
		}

		uint regions = Data( p + 0x298, 3, 0x10 * lightCount );
		for ( uint i = 0; regions != 0 && i < lightCount; i++ )
		{
			int hullCount = I32( regions + i * 0x10 );
			uint hulls = Data( regions + i * 0x10 + 8, 3, 0x58 * hullCount );
			for ( uint j = 0; hulls != 0 && j < hullCount; j++ ) Data( hulls + j * 0x58 + 0x50, 3, 0x14 * I32( hulls + j * 0x58 + 0x48 ) );
		}

		Load_GfxWorldDpvsStatic( p + 0x2A0, I32( p + 0x18 ) );
		Load_GfxWorldDpvsDynamic( p + 0x348, cellCount );
		Data( p + 0x3A0, 3, 0x38 * I32( p + 0x39C ) );           // hero only lights
	}

	// GfxWorldDraw (0x90): reflection probes, lightmaps, vertices and indices
	void Load_GfxWorldDraw( uint p )
	{
		int probeCount = I32( p );
		uint probes = Data( p + 8, 3, 8 * probeCount );
		if ( probes != 0 ) AssetArray( XAssetType.Image, probes, probeCount );
		Data( p + 0x10, 3, 12 * probeCount );
		RuntimeData( p + 0x18, 3, 8 * probeCount );

		int lightmapCount = I32( p + 0x20 );
		uint lightmaps = Data( p + 0x28, 3, 0x10 * lightmapCount );
		if ( lightmaps != 0 ) AssetArray( XAssetType.Image, lightmaps, lightmapCount * 2 );
		RuntimeData( p + 0x30, 3, 8 * lightmapCount );
		RuntimeData( p + 0x38, 3, 8 * lightmapCount );
		AssetArray( XAssetType.Image, p + 0x40, 2 );

		Data( p + 0x58, 3, 0x2C * I32( p + 0x50 ) );             // vertices
		Data( p + 0x70, 0, I32( p + 0x68 ) );                    // vertex layer data
		Data( p + 0x88, 1, 2 * I32( p + 0x80 ) );                // indices
	}

	// GfxLightGrid (0x58)
	void Load_GfxLightGrid( uint p )
	{
		uint axis = U32( p + 0x14 ) * 2;
		int rows = U16( p + 0xE + axis ) - U16( p + 8 + axis ) + 1;
		Data( p + 0x20, 1, 2 * rows );
		Data( p + 0x30, 0, I32( p + 0x28 ) );
		Data( p + 0x40, 3, 4 * I32( p + 0x38 ) );
		Data( p + 0x50, 3, 0xA8 * I32( p + 0x48 ) );
	}

	// GfxWorldDpvsStatic (0xA8)
	void Load_GfxWorldDpvsStatic( uint p, int surfaceCount )
	{
		int models = I32( p ), surfaces = I32( p + 4 );
		for ( uint i = 0; i < 3; i++ ) RuntimeData( p + 0x38 + i * 8, 0, models );
		for ( uint i = 0; i < 3; i++ ) RuntimeData( p + 0x50 + i * 8, 0, surfaces );
		Data( p + 0x68, 1, 2 * (I32( p + 8 ) + surfaces) );      // sorted surface indices
		Data( p + 0x70, 3, 0x24 * models );                      // static model cull info

		uint surfs = Data( p + 0x78, 3, 0x20 * surfaceCount );   // GfxSurface
		for ( uint i = 0; surfs != 0 && i < surfaceCount; i++ ) Asset( XAssetType.Material, surfs + i * 0x20 + 0x10 );
		Data( p + 0x80, 3, 0x18 * surfaceCount );                // surface bounds

		uint insts = Data( p + 0x88, 3, 0x58 * models );         // GfxStaticModelDrawInst
		for ( uint i = 0; insts != 0 && i < models; i++ ) Asset( XAssetType.XModel, insts + i * 0x58 + 0x38 );

		RuntimeData( p + 0x90, 7, 8 * surfaceCount );
		RuntimeData( p + 0x98, 127, 4 * I32( p + 0x30 ) );
	}

	// GfxWorldDpvsDynamic (0x50)
	void Load_GfxWorldDpvsDynamic( uint p, int cells )
	{
		int models = I32( p ), brushes = I32( p + 4 );
		RuntimeData( p + 0x10, 3, 4 * cells * models );
		RuntimeData( p + 0x18, 3, 4 * cells * brushes );
		for ( uint i = 0; i < 3; i++ )
		{
			RuntimeData( p + 0x20 + i * 8, 15, 0x20 * models );
			RuntimeData( p + 0x38 + i * 8, 15, 0x20 * brushes );
		}
	}
}
