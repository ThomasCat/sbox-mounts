using IWEngine.Formats;

namespace IWEngine.IW3;

// Stream layout of models and the render world (GfxWorld).
sealed partial class IW3Zone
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

	// ---- XModel ------------------------------------------------------------------------------

	// XModel (0xDC)
	void Load_XModel( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 0xDC );
		Push( BlockVirtual );
		XString( p );
		int bones = U8( p + 4 ), roots = U8( p + 5 ), surfs = U8( p + 6 );
		DataOpt( p + 8, 1, 2 * bones );                  // bone names (script strings)
		DataOpt( p + 12, 0, bones - roots );             // parents
		DataOpt( p + 16, 1, 8 * (bones - roots) );       // rotations
		DataOpt( p + 20, 3, 16 * (bones - roots) );      // translations
		DataOpt( p + 24, 0, bones );                     // part classification
		DataOpt( p + 28, 3, 32 * bones );                // base matrices

		uint surfaces = Data( p + 32, 3, 56 * surfs );
		for ( uint i = 0; surfaces != 0 && i < surfs; i++ ) Load_XSurface( false, surfaces + i * 56 );

		uint materials = Data( p + 36, 3, 4 * surfs );
		for ( uint i = 0; materials != 0 && i < surfs; i++ ) Asset( XAssetType.Material, materials + i * 4 );

		int collCount = I32( p + 156 );
		uint coll = Data( p + 152, 3, 44 * collCount );
		for ( uint i = 0; coll != 0 && i < collCount; i++ )
		{
			uint surf = coll + i * 44;
			Data( surf, 3, 48 * I32( surf + 4 ) );
		}

		Data( p + 164, 3, 40 * bones );                  // bone info
		Asset( XAssetType.PhysPreset, p + 212 );
		uint geoms = PlaceOpt( p + 216, 3 );
		if ( geoms != 0 ) Load_PhysGeomList( true, geoms );
		Pop();
	}


	// ---- small assets ------------------------------------------------------------------------

	// MapEnts (12)
	void Load_MapEnts( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 12 );
		Push( BlockVirtual );
		XString( p );
		Data( p + 4, 0, I32( p + 8 ) );
		Pop();
	}


	// RawFile (12)
	void Load_RawFile( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 12 );
		Push( BlockVirtual );
		XString( p );
		Data( p + 8, 0, I32( p + 4 ) + 1 );
		Pop();
	}


	// water_t (0x44)
	void Load_water_t( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 0x44 );
		int cells = I32( p + 16 ) * I32( p + 12 );
		Data( p + 4, 3, 8 * cells );
		Data( p + 8, 3, 4 * cells );
		Asset( XAssetType.Image, p + 64 );
	}

	// ComWorld (16)
	void Load_ComWorld( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 16 );
		Push( BlockVirtual );
		XString( p );
		int count = I32( p + 8 );
		uint lights = Data( p + 12, 3, 68 * count );
		for ( uint i = 0; lights != 0 && i < count; i++ ) XString( lights + i * 68 + 64 );
		Pop();
	}


	// ---- GfxWorld ----------------------------------------------------------------------------

	// GfxCell (56)
	void Load_GfxCell( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 56 );

		int treeCount = I32( p + 24 );
		uint trees = Data( p + 28, 3, 44 * treeCount );
		for ( uint i = 0; trees != 0 && i < treeCount; i++ )
		{
			uint tree = trees + i * 44;
			DataOpt( tree + 36, 1, 2 * U16( tree + 34 ) );
		}

		int portalCount = I32( p + 32 );
		uint portals = Data( p + 36, 3, 68 * portalCount );
		for ( uint i = 0; portals != 0 && i < portalCount; i++ ) Load_GfxPortal( portals + i * 68 );

		Data( p + 44, 3, 4 * I32( p + 40 ) );
		Data( p + 52, 0, U8( p + 48 ) );
	}

	// GfxWorld (0x2DC)
	void Load_GfxWorld( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 0x2DC );
		Push( BlockVirtual );
		XString( p );
		XString( p + 4 );
		Data( p + 20, 1, 2 * I32( p + 16 ) );            // indices
		Data( p + 36, 3, 4 * I32( p + 32 ) );
		Asset( XAssetType.Image, p + 40 );

		uint sun = PlaceOpt( p + 200, 3 );
		if ( sun != 0 )
		{
			Load( true, sun, 0x40 );
			Asset( XAssetType.LightDef, sun + 60 );
		}

		int probeCount = I32( p + 228 );
		uint probes = Data( p + 232, 3, 16 * probeCount );
		for ( uint i = 0; probes != 0 && i < probeCount; i++ ) Asset( XAssetType.Image, probes + i * 16 + 12 );
		RuntimeData( p + 236, 3, 4 * probeCount );

		Load_GfxWorldDpvsPlanes( p + 240, p );

		int cellCount = I32( p + 240 );
		uint cells = Data( p + 260, 3, 56 * cellCount );
		for ( uint i = 0; cells != 0 && i < cellCount; i++ ) Load_GfxCell( false, cells + i * 56 );

		int lightmapCount = I32( p + 264 );
		uint lightmaps = Data( p + 268, 3, 8 * lightmapCount );
		for ( uint i = 0; lightmaps != 0 && i < lightmapCount; i++ )
		{
			Asset( XAssetType.Image, lightmaps + i * 8 );
			Asset( XAssetType.Image, lightmaps + i * 8 + 4 );
		}

		Load_GfxLightGrid( p + 272 );
		RuntimeData( p + 328, 3, 4 * lightmapCount );
		RuntimeData( p + 332, 3, 4 * lightmapCount );
		Data( p + 340, 3, 56 * I32( p + 336 ) );         // brush models

		int materialCount = I32( p + 372 );
		uint materials = Data( p + 376, 3, 8 * materialCount );
		for ( uint i = 0; materials != 0 && i < materialCount; i++ ) Asset( XAssetType.Material, materials + i * 8 );

		Data( p + 52, 3, 44 * I32( p + 48 ) );           // vertices
		Data( p + 64, 0, I32( p + 60 ) );                // vertex layer data
		Asset( XAssetType.Material, p + 384 );           // sun flare
		Asset( XAssetType.Material, p + 388 );
		Asset( XAssetType.Image, p + 540 );

		int dynModels = I32( p + 692 ), dynBrushes = I32( p + 696 );
		int lights = I32( p + 220 ) - I32( p + 216 );
		RuntimeData( p + 544, 3, 4 * ((cellCount + 31) >> 5) * cellCount );
		RuntimeData( p + 548, 3, 6 * dynModels );
		RuntimeData( p + 552, 3, 4 * dynBrushes );
		RuntimeData( p + 556, 3, (lights << 14) - 0x4000 );
		RuntimeData( p + 560, 3, 4 * dynModels * (lights - 1) );
		RuntimeData( p + 564, 3, 4 * dynBrushes * (lights - 1) );
		RuntimeData( p + 568, 0, dynModels );

		int lightCount = I32( p + 220 );
		uint shadows = Data( p + 572, 3, 12 * lightCount );
		for ( uint i = 0; shadows != 0 && i < lightCount; i++ ) Load_GfxShadowGeometry( shadows + i * 12 );
		uint regions = Data( p + 576, 3, 8 * lightCount );
		for ( uint i = 0; regions != 0 && i < lightCount; i++ ) Load_GfxLightRegion( regions + i * 8 );

		Load_GfxWorldDpvsStatic( p + 580, p );
		Load_GfxWorldDpvsDynamic( p + 684, cellCount );
		Pop();
	}

}
