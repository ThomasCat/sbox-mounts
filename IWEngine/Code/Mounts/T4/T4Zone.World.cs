using IWEngine.Formats;

namespace IWEngine.T4;

// Stream layout of models and the render world (GfxWorld).
sealed partial class T4Zone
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
		uint value = U32( ptrAddr );
		if ( value is not (Inline or InlineInsert) )
		{
			if ( value != 0 ) W32( ptrAddr, Address( value ) );
			return 0;
		}
		uint slot = value == InlineInsert ? InsertPointer() : 0;
		uint addr = Alloc( mask );
		W32( ptrAddr, addr );
		if ( slot != 0 ) W32( slot, addr );
		return addr;
	}

	/// <summary>The address of what a stored pointer refers to: the file has the block in its top three bits.</summary>
	static uint Address( uint stored ) => Encode( (int)((stored - 1) >> 29), (stored - 1) & 0x1FFFFFFF );

	new void XString( uint ptrAddr )
	{
		uint value = U32( ptrAddr );
		if ( value is not (0 or Inline) ) W32( ptrAddr, Address( value ) );
		else base.XString( ptrAddr );
	}

	/// <summary>Replaces a reference to a shared pointer slot with the pointer stored in it.</summary>
	new void Alias( uint ptrAddr ) => W32( ptrAddr, U32( Address( U32( ptrAddr ) ) ) );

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

	// XModel (0xE4)
	void Load_XModel( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 0xE4 );
		Push( BlockVirtual );
		XString( p );
		int bones = U8( p + 4 ), roots = U8( p + 5 ), surfs = U8( p + 6 );
		DataOpt( p + 8, 1, 2 * bones );                  // bone names (script strings)
		DataOpt( p + 12, 0, bones - roots );             // parents
		DataOpt( p + 16, 1, 8 * (bones - roots) );       // rotations
		DataOpt( p + 20, 3, 16 * (bones - roots) );      // translations
		DataOpt( p + 24, 0, bones );                     // part classification
		DataOpt( p + 28, 3, 32 * bones );                // base matrices

		uint surfaces = Data( p + 32, 3, 64 * surfs );
		for ( uint i = 0; surfaces != 0 && i < surfs; i++ ) Load_XSurface( false, surfaces + i * 64 );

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
		geoms = PlaceOpt( p + 220, 3 );                  // the shape it is hit by, where it has one of its own
		if ( geoms != 0 ) Load_PhysGeomList( true, geoms );
		Asset( PhysConstraints, p + 224 );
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

	// ComWorld (0x40)
	void Load_ComWorld( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 0x40 );
		Push( BlockVirtual );
		XString( p );
		int count = I32( p + 8 );
		uint lights = Data( p + 12, 3, 72 * count );
		for ( uint i = 0; lights != 0 && i < count; i++ ) XString( lights + i * 72 + 68 );
		Data( p + 0x24, 3, 8 * I32( p + 0x20 ) );        // water cells
		int burnable = I32( p + 0x38 );
		uint cells = Data( p + 0x3C, 3, 12 * burnable );
		for ( uint i = 0; cells != 0 && i < burnable; i++ ) Data( cells + i * 12 + 8, 0, 32 );
		Pop();
	}


	// ---- GfxWorld ----------------------------------------------------------------------------

	// GfxCell (56)
	void Load_GfxCell( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 56 );

		int treeCount = I32( p + 24 );
		uint trees = Data( p + 28, 3, 40 * treeCount );
		for ( uint i = 0; trees != 0 && i < treeCount; i++ )
		{
			uint tree = trees + i * 40;
			DataOpt( tree + 32, 1, 2 * U16( tree + 30 ) );
		}

		int portalCount = I32( p + 32 );
		uint portals = Data( p + 36, 3, 68 * portalCount );
		for ( uint i = 0; portals != 0 && i < portalCount; i++ ) Load_GfxPortal( portals + i * 68 );

		Data( p + 44, 3, 4 * I32( p + 40 ) );
		Data( p + 52, 0, U8( p + 48 ) );
	}

	// GfxWorld (0x320)
	void Load_GfxWorld( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 0x320 );
		Push( BlockVirtual );
		XString( p );
		XString( p + 4 );
		Data( p + 0x14, 1, 2 * I32( p + 0x10 ) );        // indices
		Data( p + 0x24, 3, 4 * I32( p + 0x20 ) );
		Asset( XAssetType.Image, p + 0x28 );
		XString( p + 0x30 );

		uint sun = DataOpt( p + 0xD8, 3, 0x40 );
		if ( sun != 0 ) Asset( XAssetType.LightDef, sun + 0x3C );

		int probeCount = I32( p + 0xF4 );
		uint probes = Data( p + 0xF8, 3, 16 * probeCount );
		for ( uint i = 0; probes != 0 && i < probeCount; i++ ) Asset( XAssetType.Image, probes + i * 16 + 12 );
		RuntimeData( p + 0xFC, 3, 4 * probeCount );
		Data( p + 0x104, 3, 32 * I32( p + 0x100 ) );

		Load_GfxWorldDpvsPlanes( p + 0x108, p );

		int cellCount = I32( p + 0x108 );
		uint cells = Data( p + 0x11C, 3, 56 * cellCount );
		for ( uint i = 0; cells != 0 && i < cellCount; i++ ) Load_GfxCell( false, cells + i * 56 );

		int lightmapCount = I32( p + 0x120 );
		uint lightmaps = Data( p + 0x124, 3, 8 * lightmapCount );
		if ( lightmaps != 0 ) AssetArray( XAssetType.Image, lightmaps, lightmapCount * 2 );

		Load_GfxLightGrid( p + 0x128 );
		RuntimeData( p + 0x160, 3, 4 * lightmapCount );
		RuntimeData( p + 0x164, 3, 4 * lightmapCount );
		Data( p + 0x16C, 3, 56 * I32( p + 0x168 ) );     // brush models

		int materialCount = I32( p + 0x18C );
		uint materials = Data( p + 0x190, 3, 8 * materialCount );
		for ( uint i = 0; materials != 0 && i < materialCount; i++ ) Asset( XAssetType.Material, materials + i * 8 );

		Data( p + 0x38, 3, 44 * I32( p + 0x34 ) );       // vertices
		Data( p + 0x44, 0, I32( p + 0x40 ) );            // vertex layer data
		AssetArray( XAssetType.Material, p + 0x198, 2 ); // sun flare
		Asset( XAssetType.Image, p + 0x234 );

		int dynModels = I32( p + 0x2C8 ), dynBrushes = I32( p + 0x2CC );
		int lightCount = I32( p + 0xEC ), shadowed = lightCount - I32( p + 0xE8 ) - 1;
		RuntimeData( p + 0x238, 3, 4 * ((cellCount + 31) >> 5) * cellCount );
		RuntimeData( p + 0x23C, 3, 6 * dynModels );
		RuntimeData( p + 0x240, 3, 4 * dynBrushes );
		RuntimeData( p + 0x244, 3, shadowed * 0x8000 );
		RuntimeData( p + 0x248, 3, 4 * dynModels * shadowed );
		RuntimeData( p + 0x24C, 3, 4 * dynBrushes * shadowed );
		RuntimeData( p + 0x250, 0, dynModels );

		uint shadows = Data( p + 0x254, 3, 12 * lightCount );
		for ( uint i = 0; shadows != 0 && i < lightCount; i++ ) Load_GfxShadowGeometry( shadows + i * 12 );
		uint regions = Data( p + 0x258, 3, 8 * lightCount );
		for ( uint i = 0; regions != 0 && i < lightCount; i++ ) Load_GfxLightRegion( regions + i * 8 );

		Load_GfxWorldDpvsStatic( p + 0x25C, p );
		Load_GfxWorldDpvsDynamic( p + 0x2C0, cellCount );

		Data( p + 0x2F4, 3, 0x18 * I32( p + 0x2F0 ) );
		Data( p + 0x2FC, 3, 12 * I32( p + 0x2F8 ) );
		Data( p + 0x304, 3, 4 * I32( p + 0x300 ) );
		for ( uint i = 0; i < 2; i++ ) Data( p + 0x310 + i * 8, 3, I32( p + 0x30C + i * 8 ) / 16 * 16 );
		Asset( XAssetType.Material, p + 0x31C );
		Pop();
	}
}
