namespace IW3.Formats;

// Stream layout of every asset type other than the render world.
public sealed partial class Zone
{
	/// <summary>Size of each asset type's header structure (0 for types the PC game never stores).</summary>
	static readonly int[] HeaderSizes =
	[
		0, 0x2C, 0x58, 0xDC, 0x50, 0x94, 0x24, 0xC, 0x48, 0x2C, 0x11C, 0x11C, 0x10, 0x2C, 0x4, 0xC, 0x2DC,
		0x10, 0, 0x18, 0xC, 0x11C, 0x8, 0x878, 0, 0x20, 0x8, 0, 0, 0, 0, 0xC, 0x10,
	];

	/// <summary>Offset of the name pointer within an asset header.</summary>
	public static uint NameOffset( XAssetType type ) => type switch
	{
		XAssetType.Image => 0x20,
		XAssetType.Localize => 4,
		_ => 0,
	};

	/// <summary>The name of an asset; a leading ',' marks a reference to an asset stored in another zone.</summary>
	public string AssetName( XAssetType type, uint address ) => IsValid( address, 4 ) ? String( U32( address + NameOffset( type ) ) ) : null;

	void LoadAssetHeader( XAssetType type, uint p ) => Asset( type, p );

	/// <summary>
	/// A pointer to an asset. Inline assets are read into the temp block (and optionally published through a
	/// shared slot so later pointers can refer to them), so the header is moved somewhere permanent afterwards.
	/// </summary>
	void Asset( XAssetType type, uint p )
	{
		if ( type == XAssetType.StringTable )
		{
			// string tables are loaded in place
			uint table = PlaceOpt( p, 3 );
			if ( table != 0 ) Load_StringTable( table );
			return;
		}

		int size = (uint)type < HeaderSizes.Length ? HeaderSizes[(int)type] : 0;
		// the game stores nothing for the remaining types (console-only or source-only assets)
		if ( size == 0 ) return;

		Push( BlockTemp );
		uint value = U32( p );
		if ( value is Inline or InlineInsert )
		{
			uint slot = value == InlineInsert ? InsertPointer() : 0;
			uint header = Alloc( 3 );
			Load( true, header, size );
			LoadAssetBody( type, header );
			uint kept = Keep( header, size );
			W32( p, kept );
			if ( slot != 0 ) W32( slot, kept );
			Loaded.Add( (type, kept) );
			LoadedIn.Add( _currentAsset );
		}
		else if ( value != 0 )
		{
			Alias( p );
		}
		Pop();
	}

	/// <summary>Every asset stored in this zone, including those nested inside other assets, in load order.</summary>
	public List<(XAssetType Type, uint Address)> Loaded { get; } = [];

	void LoadAssetBody( XAssetType type, uint p )
	{
		switch ( type )
		{
			case XAssetType.PhysPreset: Load_PhysPreset( p ); break;
			case XAssetType.XAnim: Load_XAnimParts( p ); break;
			case XAssetType.XModel: Load_XModel( false, p ); break;
			case XAssetType.Material: Load_Material( p ); break;
			case XAssetType.TechniqueSet: Load_TechniqueSet( p ); break;
			case XAssetType.Image: Load_GfxImage( p ); break;
			case XAssetType.Sound: Load_SoundAliasList( p ); break;
			case XAssetType.SoundCurve: Load_NameOnly( p ); break;
			case XAssetType.LoadedSound: Load_LoadedSound( p ); break;
			case XAssetType.ClipMap:
			case XAssetType.ClipMapPvs: Load_ClipMap( p ); break;
			case XAssetType.ComWorld: Load_ComWorld( false, p ); break;
			case XAssetType.GameWorldSp: Load_GameWorldSp( p ); break;
			case XAssetType.GameWorldMp: Load_NameOnly( p ); break;
			case XAssetType.MapEnts: Load_MapEnts( false, p ); break;
			case XAssetType.GfxWorld: Load_GfxWorld( false, p ); break;
			case XAssetType.LightDef: Load_LightDef( p ); break;
			case XAssetType.Font: Load_Font( p ); break;
			case XAssetType.MenuList: Load_MenuList( p ); break;
			case XAssetType.Menu: Load_Menu( p ); break;
			case XAssetType.Localize: Load_Localize( p ); break;
			case XAssetType.Weapon: Load_Weapon( p ); break;
			case XAssetType.Fx: Load_Fx( p ); break;
			case XAssetType.ImpactFx: Load_ImpactFx( p ); break;
			case XAssetType.RawFile: Load_RawFile( false, p ); break;
		}
	}

	void XStrings( uint p, int count )
	{
		for ( uint i = 0; i < count; i++ ) XString( p + i * 4 );
	}

	void AssetArray( XAssetType type, uint p, int count )
	{
		for ( uint i = 0; i < count; i++ ) Asset( type, p + i * 4 );
	}

	// ---- simple assets -----------------------------------------------------------------------

	// SndCurve (0x48), GameWorldMp (4): just a name
	void Load_NameOnly( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		Pop();
	}

	// PhysPreset (0x2C)
	void Load_PhysPreset( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		XString( p + 28 );
		Pop();
	}

	// LocalizeEntry (8): value, then name
	void Load_Localize( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		XString( p + 4 );
		Pop();
	}

	// StringTable (16)
	void Load_StringTable( uint p )
	{
		Load( true, p, 16 );
		XString( p );
		uint cells = PlaceOpt( p + 12, 3 );
		if ( cells == 0 ) return;
		int count = I32( p + 4 ) * I32( p + 8 );
		Load( true, cells, 4 * count );
		XStrings( cells, count );
	}

	// GfxLightDef (16)
	void Load_LightDef( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		Asset( XAssetType.Image, p + 4 );
		Pop();
	}

	// Font_s (0x18)
	void Load_Font( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		Asset( XAssetType.Material, p + 12 );
		Asset( XAssetType.Material, p + 16 );
		DataOpt( p + 20, 3, 24 * I32( p + 8 ) );
		Pop();
	}

	// ---- images and materials ----------------------------------------------------------------

	// GfxImage (0x24). Images too small to stream carry their pixels as a load def: a 16 byte header
	// (levelCount, flags, width/height/depth, format, size) followed by the data.
	void Load_GfxImage( uint p )
	{
		Push( BlockVirtual );
		XString( p + 32 );
		Push( BlockTemp );
		uint value = U32( p + 4 );
		if ( value is Inline or InlineInsert )
		{
			uint slot = value == InlineInsert ? InsertPointer() : 0;
			uint def = Alloc( 3 );
			Load( true, def, 16 );
			int size = I32( def + 12 );
			Load( true, def + 16, size );
			uint kept = Keep( def, 16 + size );
			W32( p + 4, kept );
			if ( slot != 0 ) W32( slot, kept );
		}
		else if ( value != 0 )
		{
			Alias( p + 4 );
		}
		Pop();
		Pop();
	}

	// Material (0x50)
	void Load_Material( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		Asset( XAssetType.TechniqueSet, p + 64 );

		int textureCount = U8( p + 58 );
		uint textures = DataOpt( p + 68, 3, 12 * textureCount );
		for ( uint i = 0; textures != 0 && i < textureCount; i++ )
		{
			uint texture = textures + i * 12;
			if ( U8( texture + 7 ) == 11 )
			{
				// water semantic: an animated height field instead of an image
				uint water = PlaceOpt( texture + 8, 3 );
				if ( water != 0 ) Load_water_t( true, water );
			}
			else
			{
				Asset( XAssetType.Image, texture + 8 );
			}
		}

		DataOpt( p + 72, 15, 32 * U8( p + 59 ) );        // constants
		DataOpt( p + 76, 3, 8 * U8( p + 60 ) );          // state bits
		Pop();
	}

	// MaterialTechniqueSet (0x94): 34 techniques
	void Load_TechniqueSet( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		for ( uint i = 0; i < 34; i++ )
		{
			uint technique = PlaceOpt( p + 12 + i * 4, 3 );
			if ( technique == 0 ) continue;

			Load( true, technique, 8 );
			int passCount = U16( technique + 6 );
			Load( true, technique + 8, 20 * passCount );
			for ( uint j = 0; j < passCount; j++ ) Load_MaterialPass( technique + 8 + j * 20 );
			XString( technique );
		}
		Pop();
	}

	// MaterialPass (20)
	void Load_MaterialPass( uint p )
	{
		DataOpt( p, 3, 0x64 );                           // vertex declaration
		Load_Shader( PlaceOpt( p + 4, 3 ) );
		Load_Shader( PlaceOpt( p + 8, 3 ) );

		uint args = Place( p + 16, 3 );
		if ( args == 0 ) return;
		int count = U8( p + 12 ) + U8( p + 13 ) + U8( p + 14 );
		Load( true, args, 8 * count );
		for ( uint i = 0; i < count; i++ )
		{
			// literal constants point at their value
			uint arg = args + i * 8;
			if ( U16( arg ) is 1 or 7 ) DataOpt( arg + 4, 3, 16 );
		}
	}

	// MaterialVertexShader / MaterialPixelShader (16)
	void Load_Shader( uint p )
	{
		if ( p == 0 ) return;
		Load( true, p, 16 );
		XString( p );
		Data( p + 8, 3, 4 * U16( p + 12 ) );
	}

	// ---- sounds ------------------------------------------------------------------------------

	// snd_alias_list_t (12)
	void Load_SoundAliasList( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		uint aliases = PlaceOpt( p + 4, 3 );
		if ( aliases != 0 )
		{
			int count = I32( p + 8 );
			Load( true, aliases, 0x5C * count );
			for ( uint i = 0; i < count; i++ )
			{
				uint alias = aliases + i * 0x5C;
				XStrings( alias, 4 );

				uint file = PlaceOpt( alias + 16, 3 );
				if ( file != 0 )
				{
					Load( true, file, 12 );
					if ( U8( file ) == 1 )
					{
						Asset( XAssetType.LoadedSound, file + 4 );
					}
					else
					{
						XString( file + 4 );             // streamed: directory and name
						XString( file + 8 );
					}
				}

				Asset( XAssetType.SoundCurve, alias + 0x48 );
				uint speakerMap = PlaceOpt( alias + 0x58, 3 );
				if ( speakerMap != 0 )
				{
					Load( true, speakerMap, 0x198 );
					XString( speakerMap + 4 );
				}
			}
		}
		Pop();
	}

	// LoadedSound (0x2C): name, then an MssSound whose sample data is read into the temp block
	void Load_LoadedSound( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		Push( BlockTemp );
		uint sound = p + 4;
		uint value = U32( sound + 36 );
		if ( value is Inline or InlineInsert )
		{
			uint slot = value == InlineInsert ? InsertPointer() : 0;
			uint data = Alloc( 0 );
			int size = I32( sound + 8 );
			Load( true, data, size );
			uint kept = Keep( data, size );
			W32( sound + 36, kept );
			if ( slot != 0 ) W32( slot, kept );
		}
		else if ( value != 0 )
		{
			Alias( sound + 36 );
		}
		Pop();
		Pop();
	}

	/// <summary>A sound referenced by name: the pointer leads to a { name } stub.</summary>
	void SoundName( uint p )
	{
		uint stub = PlaceOpt( p, 3 );
		if ( stub == 0 ) return;
		Load( true, stub, 4 );
		XString( stub );
	}

	// ---- animation ---------------------------------------------------------------------------

	// XAnimParts (0x58)
	void Load_XAnimParts( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		Data( p + 0x30, 1, 2 * U8( p + 0x1B ) );         // bone names
		Data( p + 0x50, 3, 8 * U8( p + 0x1C ) );         // notifies

		int frames = U16( p + 0xE );
		int indexSize = frames < 256 ? 1 : 2;
		uint delta = Data( p + 0x54, 3, 8 );
		if ( delta != 0 )
		{
			uint translation = Place( delta, 3 );
			if ( translation != 0 )
			{
				Load( true, translation, 4 );
				int keys = U16( translation ) + 1;
				if ( keys == 1 )
				{
					Load( true, translation + 4, 12 );
				}
				else
				{
					Load( true, translation + 4, 0x1C );
					Load( true, translation + 0x20, keys * indexSize );
					if ( U8( translation + 2 ) != 0 ) Data( translation + 0x1C, 0, keys * 3 );
					else Data( translation + 0x1C, 3, keys * 6 );
				}
			}

			uint rotation = Place( delta + 4, 3 );
			if ( rotation != 0 )
			{
				Load( true, rotation, 4 );
				int keys = U16( rotation ) + 1;
				Load( true, rotation + 4, 4 );
				if ( keys != 1 )
				{
					Load( true, rotation + 8, keys * indexSize );
					Data( rotation + 4, 3, keys * 4 );
				}
			}
		}

		Data( p + 0x34, 0, U16( p + 4 ) );
		Data( p + 0x38, 1, 2 * U16( p + 6 ) );
		Data( p + 0x3C, 3, 4 * U16( p + 8 ) );
		Data( p + 0x40, 1, 2 * I32( p + 0x20 ) );
		Data( p + 0x44, 0, U16( p + 10 ) );
		Data( p + 0x48, 3, 4 * U16( p + 12 ) );
		if ( frames < 256 ) Data( p + 0x4C, 0, I32( p + 0x24 ) );
		else Data( p + 0x4C, 1, 2 * I32( p + 0x24 ) );
		Pop();
	}

	// ---- model parts -------------------------------------------------------------------------

	// XSurface (56): vertices go to the vertex block, triangles to the index block
	void Load_XSurface( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 56 );
		int weights = I16( p + 16 ) + 3 * I16( p + 18 ) + 5 * I16( p + 20 ) + 7 * I16( p + 22 );
		DataOpt( p + 24, 1, 2 * weights );

		Push( BlockVertex );
		DataOpt( p + 28, 15, 32 * U16( p + 2 ) );
		Pop();

		int listCount = I32( p + 32 );
		uint lists = DataOpt( p + 36, 3, 12 * listCount );
		for ( uint i = 0; lists != 0 && i < listCount; i++ )
		{
			uint tree = PlaceOpt( lists + i * 12 + 8, 3 );
			if ( tree == 0 ) continue;
			Load( true, tree, 0x28 );
			Data( tree + 0x1C, 15, 16 * I32( tree + 0x18 ) );
			Data( tree + 0x24, 1, 2 * I32( tree + 0x20 ) );
		}

		Push( BlockIndex );
		DataOpt( p + 12, 15, 6 * U16( p + 4 ) );
		Pop();
	}

	// PhysGeomList (0x2C)
	void Load_PhysGeomList( bool atStreamStart, uint p )
	{
		Load( atStreamStart, p, 0x2C );
		int count = I32( p );
		uint geoms = Data( p + 4, 3, 0x44 * count );
		for ( uint i = 0; geoms != 0 && i < count; i++ )
		{
			uint brush = PlaceOpt( geoms + i * 0x44, 3 );
			if ( brush == 0 ) continue;

			Load( true, brush, 0x50 );
			int sideCount = I32( brush + 0x1C );
			uint sides = Data( brush + 0x20, 3, 12 * sideCount );
			for ( uint j = 0; sides != 0 && j < sideCount; j++ ) DataOpt( sides + j * 12, 3, 20 );
			Data( brush + 0x30, 0, I32( brush + 0x48 ) );
			DataOpt( brush + 0x4C, 3, 20 * sideCount );
		}
	}

	// XModelPieces (12)
	void Load_XModelPieces( uint p )
	{
		Load( true, p, 12 );
		XString( p );
		int count = I32( p + 4 );
		uint pieces = Data( p + 8, 3, 16 * count );
		for ( uint i = 0; pieces != 0 && i < count; i++ ) Asset( XAssetType.XModel, pieces + i * 16 );
	}

	// ---- render world parts ------------------------------------------------------------------

	// GfxPortal (68): a portal's cell is stored where it is first referenced
	void Load_GfxPortal( uint p )
	{
		uint cell = PlaceOpt( p + 32, 3 );
		if ( cell != 0 ) Load_GfxCell( true, cell );
		Data( p + 36, 3, 12 * U8( p + 40 ) );
	}

	void Load_GfxWorldDpvsPlanes( uint p, uint world )
	{
		DataOpt( p + 4, 3, 20 * I32( world + 8 ) );
		Data( p + 8, 1, 2 * I32( world + 12 ) );
		RuntimeData( p + 12, 3, 0x400 * I32( p ) );
	}

	void Load_GfxLightGrid( uint p )
	{
		uint rowAxis = U32( p + 0x14 ) * 2;
		int rows = U16( p + 0xE + rowAxis ) - U16( p + 8 + rowAxis ) + 1;
		Data( p + 0x1C, 1, 2 * rows );
		Data( p + 0x24, 0, I32( p + 0x20 ) );
		Data( p + 0x2C, 3, 4 * I32( p + 0x28 ) );
		Data( p + 0x34, 3, 0xA8 * I32( p + 0x30 ) );
	}

	void Load_GfxShadowGeometry( uint p )
	{
		Data( p + 4, 1, 2 * U16( p ) );
		Data( p + 8, 1, 2 * U16( p + 2 ) );
	}

	void Load_GfxLightRegion( uint p )
	{
		int count = I32( p );
		uint hulls = Data( p + 4, 3, 0x50 * count );
		for ( uint i = 0; hulls != 0 && i < count; i++ )
		{
			uint hull = hulls + i * 0x50;
			Data( hull + 0x4C, 3, 20 * I32( hull + 0x48 ) );
		}
	}

	void Load_GfxWorldDpvsStatic( uint p, uint world )
	{
		int models = I32( p ), surfaces = I32( p + 4 );
		RuntimeData( p + 0x2C, 0, models );
		RuntimeData( p + 0x30, 0, models );
		RuntimeData( p + 0x34, 0, models );
		RuntimeData( p + 0x38, 0, surfaces );
		RuntimeData( p + 0x3C, 0, surfaces );
		RuntimeData( p + 0x40, 0, surfaces );
		RuntimeData( p + 0x44, 127, 8 * I32( p + 0x24 ) );
		Data( p + 0x48, 1, 2 * (I32( p + 8 ) + surfaces) );      // sorted surface indices
		Data( p + 0x4C, 3, 0x1C * models );                      // static model cull info

		int surfaceCount = I32( world + 0x18 );
		uint surfs = Data( p + 0x50, 3, 0x30 * surfaceCount );   // GfxSurface
		for ( uint i = 0; surfs != 0 && i < surfaceCount; i++ ) Asset( XAssetType.Material, surfs + i * 0x30 + 0x10 );

		Data( p + 0x54, 3, 32 * I32( world + 0xE0 ) );           // cull groups
		uint insts = Data( p + 0x58, 3, 0x4C * models );         // GfxStaticModelDrawInst
		for ( uint i = 0; insts != 0 && i < models; i++ ) Asset( XAssetType.XModel, insts + i * 0x4C + 0x38 );

		RuntimeData( p + 0x5C, 3, 8 * surfaces );
		RuntimeData( p + 0x60, 127, 4 * I32( p + 0x28 ) );
	}

	void Load_GfxWorldDpvsDynamic( uint p, int cells )
	{
		int models = I32( p ), brushes = I32( p + 4 );
		RuntimeData( p + 0x10, 3, 4 * cells * models );
		RuntimeData( p + 0x14, 3, 4 * cells * brushes );
		RuntimeData( p + 0x18, 15, 32 * models );
		RuntimeData( p + 0x24, 15, 32 * brushes );
		RuntimeData( p + 0x1C, 15, 32 * models );
		RuntimeData( p + 0x28, 15, 32 * brushes );
		RuntimeData( p + 0x20, 15, 32 * models );
		RuntimeData( p + 0x2C, 15, 32 * brushes );
	}

	// ---- collision and game world ------------------------------------------------------------

	// clipMap_t (0x11C)
	void Load_ClipMap( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		DataOpt( p + 0xC, 3, 20 * I32( p + 8 ) );                // planes

		int modelCount = I32( p + 0x10 );
		uint models = Data( p + 0x14, 3, 0x50 * modelCount );    // static models
		for ( uint i = 0; models != 0 && i < modelCount; i++ ) Asset( XAssetType.XModel, models + i * 0x50 + 4 );

		Data( p + 0x1C, 3, 0x48 * I32( p + 0x18 ) );             // materials

		int sideCount = I32( p + 0x20 );
		uint sides = Data( p + 0x24, 3, 12 * sideCount );
		for ( uint i = 0; sides != 0 && i < sideCount; i++ ) DataOpt( sides + i * 12, 3, 20 );

		Data( p + 0x2C, 0, I32( p + 0x28 ) );                    // brush edges

		int nodeCount = I32( p + 0x30 );
		uint nodes = Data( p + 0x34, 3, 8 * nodeCount );
		for ( uint i = 0; nodes != 0 && i < nodeCount; i++ ) DataOpt( nodes + i * 8, 3, 20 );

		Data( p + 0x3C, 3, 0x2C * I32( p + 0x38 ) );             // leafs
		Data( p + 0x4C, 1, 2 * I32( p + 0x48 ) );                // leaf brushes

		int leafNodeCount = I32( p + 0x40 );
		uint leafNodes = Data( p + 0x44, 3, 20 * leafNodeCount );
		for ( uint i = 0; leafNodes != 0 && i < leafNodeCount; i++ )
		{
			uint node = leafNodes + i * 20;
			int brushes = I16( node + 2 );
			if ( brushes > 0 ) DataOpt( node + 8, 1, 2 * brushes );
		}

		Data( p + 0x54, 3, 4 * I32( p + 0x50 ) );                // leaf surfaces
		Data( p + 0x5C, 3, 12 * I32( p + 0x58 ) );               // vertices
		Data( p + 0x64, 1, 6 * I32( p + 0x60 ) );                // triangle indices
		Data( p + 0x68, 0, ((I32( p + 0x60 ) * 3 + 31) >> 3) & ~3 );
		Data( p + 0x70, 3, 0x1C * I32( p + 0x6C ) );             // borders

		int partitionCount = I32( p + 0x74 );
		uint partitions = Data( p + 0x78, 3, 12 * partitionCount );
		for ( uint i = 0; partitions != 0 && i < partitionCount; i++ ) DataOpt( partitions + i * 12 + 8, 3, 0x1C );

		Data( p + 0x80, 3, 0x20 * I32( p + 0x7C ) );             // aabb trees
		Data( p + 0x88, 3, 0x48 * I32( p + 0x84 ) );             // submodels

		int brushCount = U16( p + 0x8C );
		uint brushList = Data( p + 0x90, 15, 0x50 * brushCount );
		for ( uint i = 0; brushList != 0 && i < brushCount; i++ ) Load_ClipBrush( brushList + i * 0x50 );

		Data( p + 0x9C, 0, I32( p + 0x94 ) * I32( p + 0x98 ) );  // visibility
		Asset( XAssetType.MapEnts, p + 0xA4 );

		uint box = PlaceOpt( p + 0xA8, 15 );
		if ( box != 0 )
		{
			Load( true, box, 0x50 );
			Load_ClipBrush( box );
		}

		int dynEnts = U16( p + 0xF4 ), dynEntsColl = U16( p + 0xF6 );
		Load_DynEntityDefs( Place( p + 0xF8, 3 ), dynEnts );
		Load_DynEntityDefs( Place( p + 0xFC, 3 ), dynEntsColl );
		RuntimeData( p + 0x100, 3, 0x20 * dynEnts );
		RuntimeData( p + 0x104, 3, 0x20 * dynEntsColl );
		RuntimeData( p + 0x108, 3, 12 * dynEnts );
		RuntimeData( p + 0x10C, 3, 12 * dynEntsColl );
		RuntimeData( p + 0x110, 3, 20 * dynEnts );
		RuntimeData( p + 0x114, 3, 20 * dynEntsColl );
		Pop();
	}

	// cbrush_t (0x50): stored with one side and one adjacency byte
	void Load_ClipBrush( uint p )
	{
		uint side = DataOpt( p + 0x20, 3, 12 );
		if ( side != 0 ) DataOpt( side, 3, 20 );
		DataOpt( p + 0x30, 0, 1 );
	}

	// DynEntityDef (0x60)
	void Load_DynEntityDefs( uint p, int count )
	{
		if ( p == 0 ) return;
		Load( true, p, 0x60 * count );
		for ( uint i = 0; i < count; i++ )
		{
			uint def = p + i * 0x60;
			Asset( XAssetType.XModel, def + 0x20 );
			Asset( XAssetType.Fx, def + 0x28 );
			uint pieces = PlaceOpt( def + 0x2C, 3 );
			if ( pieces != 0 ) Load_XModelPieces( pieces );
			Asset( XAssetType.PhysPreset, def + 0x30 );
		}
	}

	// GameWorldSp (0x2C): name and path data
	void Load_GameWorldSp( uint p )
	{
		Push( BlockVirtual );
		XString( p );

		uint path = p + 4;
		int nodeCount = I32( path );
		uint nodes = Data( path + 4, 3, 0x80 * nodeCount );
		for ( uint i = 0; nodes != 0 && i < nodeCount; i++ )
		{
			uint node = nodes + i * 0x80;
			Data( node + 0x40, 3, 12 * U16( node + 0x3E ) );     // links
		}

		RuntimeData( path + 8, 15, 16 * nodeCount );
		Data( path + 0x10, 1, 2 * nodeCount );
		Data( path + 0x14, 1, 2 * nodeCount );
		Data( path + 0x1C, 0, I32( path + 0x18 ) );

		int treeCount = I32( path + 0x20 );
		uint trees = Data( path + 0x24, 3, 16 * treeCount );
		for ( uint i = 0; trees != 0 && i < treeCount; i++ ) Load_PathNodeTree( trees + i * 16 );
		Pop();
	}

	// pathnode_tree_t (16): a negative axis marks a leaf holding node indices
	void Load_PathNodeTree( uint p )
	{
		if ( I32( p ) < 0 )
		{
			Data( p + 12, 1, 2 * I32( p + 8 ) );
			return;
		}

		for ( uint i = 0; i < 2; i++ )
		{
			uint child = PlaceOpt( p + 8 + i * 4, 3 );
			if ( child == 0 ) continue;
			Load( true, child, 16 );
			Load_PathNodeTree( child );
		}
	}

	// ---- effects -----------------------------------------------------------------------------

	// FxEffectDef (0x20)
	void Load_Fx( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		int count = I32( p + 0x10 ) + I32( p + 0x14 ) + I32( p + 0x18 );
		uint elems = Data( p + 0x1C, 3, 0xFC * count );
		for ( uint i = 0; elems != 0 && i < count; i++ ) Load_FxElem( elems + i * 0xFC );
		Pop();
	}

	// FxElemDef (0xFC)
	void Load_FxElem( uint p )
	{
		Data( p + 0xB4, 3, 0x60 * (U8( p + 0xB2 ) + 1) );
		Data( p + 0xB8, 3, 0x30 * (U8( p + 0xB3 ) + 1) );

		int type = U8( p + 0xB0 ), visualCount = U8( p + 0xB1 );
		if ( type == 9 )
		{
			// decals: pairs of mark materials
			uint marks = Data( p + 0xBC, 3, 8 * visualCount );
			if ( marks != 0 ) AssetArray( XAssetType.Material, marks, visualCount * 2 );
		}
		else if ( visualCount <= 1 )
		{
			Load_FxVisual( p + 0xBC, type );
		}
		else
		{
			uint visuals = Data( p + 0xBC, 3, 4 * visualCount );
			for ( uint i = 0; visuals != 0 && i < visualCount; i++ ) Load_FxVisual( visuals + i * 4, type );
		}

		XStrings( p + 0xD8, 3 );                         // effects spawned on impact, death and emission, by name

		uint trail = Data( p + 0xF4, 3, 0x1C );
		if ( trail != 0 )
		{
			Data( trail + 0x10, 3, 20 * I32( trail + 0xC ) );
			Data( trail + 0x18, 1, 2 * I32( trail + 0x14 ) );
		}
	}

	void Load_FxVisual( uint p, int type )
	{
		switch ( type )
		{
			case 5: Asset( XAssetType.XModel, p ); break;
			case 6 or 7: break;                          // lights have no visual
			case 8 or 10: XString( p ); break;           // sound alias or effect, by name
			default: Asset( XAssetType.Material, p ); break;
		}
	}

	// FxImpactTable (8): an effect per surface type for each of 12 impact types
	void Load_ImpactFx( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		uint entries = Data( p + 4, 3, 12 * 0x84 );
		if ( entries != 0 ) AssetArray( XAssetType.Fx, entries, 12 * 33 );
		Pop();
	}

	// ---- weapons -----------------------------------------------------------------------------

	// WeaponDef (0x878)
	void Load_Weapon( uint p )
	{
		Push( BlockVirtual );
		XStrings( p, 3 );
		AssetArray( XAssetType.XModel, p + 0xC, 17 );        // gun models, hand model
		XStrings( p + 0x50, 34 );                        // anim names, mode name
		AssetArray( XAssetType.Fx, p + 0x14C, 2 );
		for ( uint i = 0; i < 45; i++ ) SoundName( p + 0x154 + i * 4 );

		uint bounce = PlaceOpt( p + 0x208, 3 );
		if ( bounce != 0 )
		{
			Load( true, bounce, 4 * 29 );
			for ( uint i = 0; i < 29; i++ ) SoundName( bounce + i * 4 );
		}

		AssetArray( XAssetType.Fx, p + 0x20C, 4 );
		AssetArray( XAssetType.Material, p + 0x21C, 2 );
		AssetArray( XAssetType.XModel, p + 0x2BC, 20 );
		Asset( XAssetType.Material, p + 0x30C );
		Asset( XAssetType.Material, p + 0x314 );
		XString( p + 0x324 );
		XString( p + 0x32C );
		XString( p + 0x340 );
		AssetArray( XAssetType.Material, p + 0x430, 2 );
		Asset( XAssetType.Material, p + 0x518 );
		Asset( XAssetType.Material, p + 0x524 );
		XString( p + 0x53C );
		Asset( XAssetType.XModel, p + 0x584 );
		Asset( XAssetType.Fx, p + 0x58C );
		Asset( XAssetType.Fx, p + 0x594 );
		SoundName( p + 0x598 );
		SoundName( p + 0x59C );
		Asset( XAssetType.Fx, p + 0x6A8 );
		Asset( XAssetType.Fx, p + 0x6C4 );
		SoundName( p + 0x6C8 );

		// two accuracy graphs: name, knots, original knots
		for ( uint i = 0; i < 2; i++ )
		{
			int knots = 8 * I32( p + 0x784 + i * 4 );
			XString( p + 0x76C + i * 4 );
			DataOpt( p + 0x774 + i * 4, 3, knots );
			DataOpt( p + 0x77C + i * 4, 3, knots );
		}

		XString( p + 0x7DC );
		XString( p + 0x7E0 );
		XString( p + 0x7F4 );
		XString( p + 0x868 );
		XString( p + 0x86C );
		Pop();
	}

	// ---- menus -------------------------------------------------------------------------------

	// MenuList (12)
	void Load_MenuList( uint p )
	{
		Push( BlockVirtual );
		XString( p );
		int count = I32( p + 4 );
		uint menus = Data( p + 8, 3, 4 * count );
		if ( menus != 0 ) AssetArray( XAssetType.Menu, menus, count );
		Pop();
	}

	// menuDef_t (0x11C)
	void Load_Menu( uint p )
	{
		Push( BlockVirtual );
		Load_Window( p );
		XString( p + 0x9C );
		XStrings( p + 0xC4, 3 );
		Load_KeyHandlers( p + 0xD0 );
		Load_Statement( p + 0xD4 );
		XStrings( p + 0xDC, 2 );
		Load_Statement( p + 0x108 );
		Load_Statement( p + 0x110 );

		int count = I32( p + 0xA4 );
		uint items = Data( p + 0x118, 3, 4 * count );
		for ( uint i = 0; items != 0 && i < count; i++ )
		{
			uint item = Data( items + i * 4, 3, 0x174 );
			if ( item != 0 ) Load_Item( item );
		}
		Pop();
	}

	// windowDef_t
	void Load_Window( uint p )
	{
		XString( p );
		XString( p + 0x34 );
		Asset( XAssetType.Material, p + 0x98 );
	}

	// itemDef_t (0x174)
	void Load_Item( uint p )
	{
		Load_Window( p );
		XString( p + 0xE0 );
		XStrings( p + 0xEC, 10 );
		Load_KeyHandlers( p + 0x114 );
		XString( p + 0x118 );
		Asset( XAssetType.Sound, p + 0x120 );

		// type data is a union keyed by the item type
		uint data = p + 0x12C;
		switch ( I32( p + 0xB4 ) )
		{
			case 6:
				uint listBox = Data( data, 3, 0x154 );
				if ( listBox != 0 )
				{
					XString( listBox + 0x120 );
					Asset( XAssetType.Material, listBox + 0x150 );
				}
				break;
			case 0 or 4 or 9 or 10 or 11 or 14 or 16 or 17 or 18:
				Data( data, 3, 0x20 );
				break;
			case 12:
				uint multi = Data( data, 3, 0x188 );
				if ( multi != 0 )
				{
					XStrings( multi, 32 );
					XStrings( multi + 0x80, 32 );
				}
				break;
			case 13:
				XString( data );
				break;
		}

		for ( uint i = 0; i < 8; i++ ) Load_Statement( p + 0x134 + i * 8 );
	}

	// ItemKeyHandler (12): a linked list
	void Load_KeyHandlers( uint ptrAddr )
	{
		while ( true )
		{
			uint handler = Data( ptrAddr, 3, 12 );
			if ( handler == 0 ) return;
			XString( handler + 4 );
			ptrAddr = handler + 8;
		}
	}

	// statement_s (8): a count and an array of expression entries
	void Load_Statement( uint p )
	{
		int count = I32( p );
		uint entries = Data( p + 4, 3, 4 * count );
		for ( uint i = 0; entries != 0 && i < count; i++ )
		{
			uint entry = Data( entries + i * 4, 3, 12 );
			if ( entry != 0 && I32( entry ) != 0 && I32( entry + 4 ) == 2 ) XString( entry + 8 );
		}
	}
}
