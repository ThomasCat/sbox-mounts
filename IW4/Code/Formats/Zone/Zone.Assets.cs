namespace IW4.Formats;

// Stream layout of every asset type other than models and the worlds. Offsets and sizes are those of the 64-bit game.
public sealed partial class Zone
{
	/// <summary>Size of each asset type's header structure (0 for types the PC game never stores).</summary>
	static readonly int[] HeaderSizes =
	[
		0x38, 0x58, 0x88, 0x30, 0x198, 0x78, 0x20, 0x20, 0xB0, 0x198, 0x28, 0x18, 0x90, 0x40, 0x200, 0x200, 0x18, 0x70, 0x10,
		0x58, 0xB0, 0x3B0, 0x20, 0, 0x28, 0x18, 0x1E8, 0x10, 0xA0, 0, 0x28, 0x10, 0, 0, 0, 0, 0x18, 0x18, 0x20, 0x18, 0x78, 0x3F0, 0x48,
	];

	/// <summary>Offset of the name pointer within an asset header.</summary>
	public static uint NameOffset( XAssetType type ) => type switch
	{
		XAssetType.Image => 0x20,
		XAssetType.Localize => 8,
		_ => 0,
	};

	/// <summary>The name of an asset; a leading ',' marks a reference to an asset stored in another zone.</summary>
	public string AssetName( XAssetType type, uint address ) => IsValid( address, 8 ) ? String( U32( address + NameOffset( type ) ) ) : null;

	/// <summary>
	/// A pointer to an asset. Inline assets are read into the temp block (and optionally published through a
	/// shared slot so later pointers can refer to them), so the header is moved somewhere permanent afterwards.
	/// </summary>
	void Asset( XAssetType type, uint p )
	{
		int size = (uint)type < HeaderSizes.Length ? HeaderSizes[(int)type] : 0;
		// the game stores nothing for the remaining types (console-only or source-only assets)
		if ( size == 0 ) return;

		Push( BlockTemp );
		uint value = U32( p );
		if ( value is Inline or InlineInsert )
		{
			uint header = Alloc( 3 );
			uint slot = value == InlineInsert ? InsertPointer() : 0;
			Load( true, header, size );
			Push( BlockVirtual );
			LoadAssetBody( type, header );
			Pop();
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

	/// <summary>What follows an asset's header. Every type but images starts with a string, which is its name or a text's value.</summary>
	void LoadAssetBody( XAssetType type, uint p )
	{
		// what a menu's expressions share comes before even its name
		if ( type == XAssetType.Menu ) Load_ExpressionData( p + 0x1E0 );
		if ( type != XAssetType.Image ) XString( p );
		switch ( type )
		{
			case XAssetType.PhysPreset: XString( p + 0x20 ); break;
			case XAssetType.PhysCollmap: Load_PhysCollmap( p ); break;
			case XAssetType.XAnim: Load_XAnimParts( p ); break;
			case XAssetType.XModelSurfs: Load_XModelSurfs( p ); break;
			case XAssetType.XModel: Load_XModel( p ); break;
			case XAssetType.Material: Load_Material( p ); break;
			case XAssetType.PixelShader:
			case XAssetType.VertexShader: Data( p + 0x10, 3, 4 * U16( p + 0x18 ) ); break;
			case XAssetType.TechniqueSet: Load_TechniqueSet( p ); break;
			case XAssetType.Image: Load_GfxImage( p ); break;
			case XAssetType.Sound: Load_SoundAliasList( p ); break;
			case XAssetType.LoadedSound: Load_LoadedSound( p ); break;
			case XAssetType.ClipMapSp:
			case XAssetType.ClipMapMp: Load_ClipMap( p ); break;
			case XAssetType.ComWorld: Load_ComWorld( p ); break;
			case XAssetType.GameWorldSp: Load_GameWorldSp( p ); break;
			case XAssetType.GameWorldMp: Load_GlassData( p + 8 ); break;
			case XAssetType.MapEnts: Load_MapEnts( p ); break;
			case XAssetType.FxWorld: Load_FxWorld( p ); break;
			case XAssetType.GfxWorld: Load_GfxWorld( p ); break;
			case XAssetType.LightDef: Asset( XAssetType.Image, p + 8 ); break;
			case XAssetType.Font: Load_Font( p ); break;
			case XAssetType.MenuList: Load_MenuList( p ); break;
			case XAssetType.Menu: Load_Menu( p ); break;
			case XAssetType.Localize: XString( p + 8 ); break;
			case XAssetType.Weapon: Load_Weapon( p ); break;
			case XAssetType.Fx: Load_Fx( p ); break;
			case XAssetType.ImpactFx: Load_ImpactFx( p ); break;
			case XAssetType.RawFile: Load_RawFile( p ); break;
			case XAssetType.StringTable: Load_StringTable( p ); break;
			case XAssetType.LeaderboardDef: Load_LeaderboardDef( p ); break;
			case XAssetType.StructuredDataDef: Load_StructuredDataDefs( p ); break;
			case XAssetType.Tracer: Asset( XAssetType.Material, p + 8 ); break;
			case XAssetType.Vehicle: Load_Vehicle( p ); break;
			case XAssetType.AddonMapEnts: Load_AddonMapEnts( p ); break;
		}
	}

	void XStrings( uint p, int count )
	{
		for ( uint i = 0; i < count; i++ ) XString( p + i * 8 );
	}

	void AssetArray( XAssetType type, uint p, int count )
	{
		for ( uint i = 0; i < count; i++ ) Asset( type, p + i * 8 );
	}

	void SoundNames( uint p, int count )
	{
		for ( uint i = 0; i < count; i++ ) SoundName( p + i * 8 );
	}

	// ---- simple assets -----------------------------------------------------------------------

	// RawFile (0x18): the length it is stored in, if compressed, at +8, then its own length
	void Load_RawFile( uint p )
	{
		int stored = I32( p + 8 );
		Data( p + 0x10, 0, stored != 0 ? stored : I32( p + 0xC ) + 1 );
	}

	// StringTable (0x18): columns, rows, then cells of a string and its hash (0x10)
	void Load_StringTable( uint p )
	{
		int count = I32( p + 8 ) * I32( p + 0xC );
		uint cells = Data( p + 0x10, 3, 0x10 * count );
		for ( uint i = 0; cells != 0 && i < count; i++ ) XString( cells + i * 0x10 );
	}

	// LeaderboardDef (0x20): columns of 0x30
	void Load_LeaderboardDef( uint p )
	{
		int count = I32( p + 0xC );
		uint columns = Data( p + 0x18, 3, 0x30 * count );
		for ( uint i = 0; columns != 0 && i < count; i++ )
		{
			XString( columns + i * 0x30 );
			XString( columns + i * 0x30 + 0x18 );
		}
	}

	// StructuredDataDefSet (0x18): definitions of 0x58, each with enums, structs, indexed arrays and enumed arrays
	void Load_StructuredDataDefs( uint p )
	{
		int count = I32( p + 8 );
		uint defs = Data( p + 0x10, 3, 0x58 * count );
		for ( uint i = 0; defs != 0 && i < count; i++ )
		{
			uint def = defs + i * 0x58;
			int enumCount = I32( def + 8 );
			uint enums = Data( def + 0x10, 3, 0x10 * enumCount );
			for ( uint j = 0; enums != 0 && j < enumCount; j++ ) Load_NamedEntries( enums + j * 0x10, 0x10 );

			int structCount = I32( def + 0x18 );
			uint structs = Data( def + 0x20, 3, 0x18 * structCount );
			for ( uint j = 0; structs != 0 && j < structCount; j++ ) Load_NamedEntries( structs + j * 0x18, 0x18 );

			Data( def + 0x30, 3, 0x10 * I32( def + 0x28 ) );
			Data( def + 0x40, 3, 0x10 * I32( def + 0x38 ) );
		}
	}

	// a count, then at +8 entries that each start with a name
	void Load_NamedEntries( uint p, int size )
	{
		int count = I32( p );
		uint entries = Data( p + 8, 3, size * count );
		for ( uint i = 0; entries != 0 && i < count; i++ ) XString( entries + i * (uint)size );
	}

	// Font_s (0x28): glyphs of 0x18
	void Load_Font( uint p )
	{
		AssetArray( XAssetType.Material, p + 0x10, 2 );
		DataOpt( p + 0x20, 3, 0x18 * I32( p + 0xC ) );
	}

	// PhysCollmap (0x58): geoms of 0x48, each a brush and the box around it
	void Load_PhysCollmap( uint p )
	{
		int count = I32( p + 8 );
		uint geoms = Data( p + 0x10, 3, 0x48 * count );
		for ( uint i = 0; geoms != 0 && i < count; i++ )
		{
			// BrushWrapper (0x58): its sides are counted at +0x18 and held at +0x20, edges at +0x28, planes at +0x50
			uint brush = Data( geoms + i * 0x48, 3, 0x58 );
			if ( brush == 0 ) continue;
			int sideCount = U16( brush + 0x18 );
			Load_Planed( brush + 0x20, sideCount );
			Data( brush + 0x28, 0, I32( brush + 0x48 ) );
			DataOpt( brush + 0x50, 3, 0x14 * sideCount );
		}
	}

	// ---- images and materials ----------------------------------------------------------------

	// GfxImage (0x28). Images too small to stream carry their pixels as a load def: a 16 byte header
	// (levelCount, flags, format, size) followed by the data.
	void Load_GfxImage( uint p )
	{
		XString( p + 0x20 );
		Push( BlockTemp );
		uint value = U32( p );
		if ( value is Inline or InlineInsert )
		{
			uint def = Alloc( 3 );
			uint slot = value == InlineInsert ? InsertPointer() : 0;
			Load( true, def, 16 );
			int size = I32( def + 12 );
			Load( true, def + 16, size );
			uint kept = Keep( def, 16 + size );
			W32( p, kept );
			if ( slot != 0 ) W32( slot, kept );
		}
		else if ( value != 0 )
		{
			Alias( p );
		}
		Pop();
	}

	// Material (0x78)
	void Load_Material( uint p )
	{
		Asset( XAssetType.TechniqueSet, p + 0x58 );

		int textureCount = U8( p + 0x50 );
		uint textures = DataOpt( p + 0x60, 3, 0x10 * textureCount );
		for ( uint i = 0; textures != 0 && i < textureCount; i++ )
		{
			uint texture = textures + i * 0x10;
			if ( U8( texture + 7 ) == 11 )
			{
				// water semantic: an animated height field (0x60) instead of an image
				uint water = DataOpt( texture + 8, 3, 0x60 );
				if ( water == 0 ) continue;
				int cells = I32( water + 0x20 ) * I32( water + 0x24 );
				for ( uint k = 0; k < 3; k++ ) Data( water + 8 + k * 8, 3, 4 * cells );
				Asset( XAssetType.Image, water + 0x58 );
			}
			else
			{
				Asset( XAssetType.Image, texture + 8 );
			}
		}

		DataOpt( p + 0x68, 15, 0x20 * U8( p + 0x51 ) );  // constants
		DataOpt( p + 0x70, 3, 8 * U8( p + 0x52 ) );      // state bits
	}

	// MaterialTechniqueSet (0x198): 48 techniques from +0x18
	void Load_TechniqueSet( uint p )
	{
		for ( uint i = 0; i < 48; i++ )
		{
			uint technique = DataOpt( p + 0x18 + i * 8, 3, 0x10 );
			if ( technique == 0 ) continue;

			// MaterialPass (0x28): the vertex layout, the two shaders, then the arguments
			int passCount = U16( technique + 0xA );
			Load( true, technique + 0x10, 0x28 * passCount );
			for ( uint j = 0; j < passCount; j++ )
			{
				uint pass = technique + 0x10 + j * 0x28;
				Asset( XAssetType.VertexDecl, pass );
				Asset( XAssetType.VertexShader, pass + 8 );
				Asset( XAssetType.PixelShader, pass + 0x10 );
				int count = U8( pass + 0x18 ) + U8( pass + 0x19 ) + U8( pass + 0x1A );
				uint args = Data( pass + 0x20, 3, 0x10 * count );
				for ( uint k = 0; args != 0 && k < count; k++ )
				{
					// literal constants point at their value
					if ( U16( args + k * 0x10 ) is 1 or 7 ) DataOpt( args + k * 0x10 + 8, 3, 0x10 );
				}
			}
			XString( technique );
		}
	}

	// ---- sounds ------------------------------------------------------------------------------

	// snd_alias_list_t (0x18): aliases of 0x88
	void Load_SoundAliasList( uint p )
	{
		int count = I32( p + 0x10 );
		uint aliases = DataOpt( p + 8, 3, 0x88 * count );
		for ( uint i = 0; aliases != 0 && i < count; i++ )
		{
			uint alias = aliases + i * 0x88;
			XStrings( alias, 5 );

			uint file = DataOpt( alias + 0x28, 3, 0x18 );
			if ( file != 0 )
			{
				if ( U8( file ) == 1 ) Asset( XAssetType.LoadedSound, file + 8 );
				else XStrings( file + 8, 2 );            // streamed: directory and name
			}

			Asset( XAssetType.SoundCurve, alias + 0x68 );

			// speaker map (0x50): for mono and stereo sounds on two kinds of speakers, the levels of each channel
			uint speakerMap = DataOpt( alias + 0x80, 3, 0x50 );
			if ( speakerMap == 0 ) continue;
			XString( speakerMap + 8 );
			for ( uint k = 0; k < 4; k++ )
			{
				uint channel = speakerMap + 0x10 + k * 0x10;
				Data( channel + 8, 3, 8 * U8( channel ) );
			}
		}
	}

	// LoadedSound (0x40): its sample data is read into the temp block
	void Load_LoadedSound( uint p )
	{
		Push( BlockTemp );
		uint value = U32( p + 0x38 );
		if ( value is Inline or InlineInsert )
		{
			uint data = Alloc( 0 );
			uint slot = value == InlineInsert ? InsertPointer() : 0;
			int size = I32( p + 0x20 );
			Load( true, data, size );
			uint kept = Keep( data, size );
			W32( p + 0x38, kept );
			if ( slot != 0 ) W32( slot, kept );
		}
		else if ( value != 0 )
		{
			Alias( p + 0x38 );
		}
		Pop();
	}

	/// <summary>A sound referenced by name: the pointer leads to a { name } stub.</summary>
	void SoundName( uint p )
	{
		uint stub = DataOpt( p, 3, 8 );
		if ( stub != 0 ) XString( stub );
	}

	// ---- animation ---------------------------------------------------------------------------

	// XAnimParts (0x88)
	void Load_XAnimParts( uint p )
	{
		Data( p + 0x38, 1, 2 * U8( p + 0x1E ) );         // bone names
		Data( p + 0x78, 3, 8 * U8( p + 0x1F ) );         // notifies

		int frames = U16( p + 0x12 );
		uint delta = Data( p + 0x80, 3, 0x18 );
		if ( delta != 0 )
		{
			Load_DeltaTranslation( delta, frames );
			Load_DeltaRotation( delta + 8, frames, 4 );
			Load_DeltaRotation( delta + 0x10, frames, 8 );
		}

		Data( p + 0x40, 0, U16( p + 8 ) );
		Data( p + 0x48, 1, 2 * U16( p + 0xA ) );
		Data( p + 0x50, 3, 4 * U16( p + 0xC ) );
		Data( p + 0x58, 1, 2 * I32( p + 0x24 ) );
		Data( p + 0x60, 0, U16( p + 0xE ) );
		Data( p + 0x68, 3, 4 * U16( p + 0x10 ) );
		if ( frames < 256 ) Data( p + 0x70, 0, I32( p + 0x28 ) );
		else Data( p + 0x70, 1, 2 * I32( p + 0x28 ) );
	}

	// the key count less one, whether keys are bytes, then one value or a range and keys
	void Load_DeltaTranslation( uint ptrAddr, int frames )
	{
		uint p = Data( ptrAddr, 3, 8 );
		if ( p == 0 ) return;
		int keys = U16( p ) + 1;
		if ( keys == 1 )
		{
			Load( true, p + 8, 12 );
			return;
		}
		Load( true, p + 8, 0x20 );
		Load( true, p + 0x28, keys * (frames < 256 ? 1 : 2) );
		if ( U8( p + 2 ) != 0 ) Data( p + 0x20, 0, keys * 3 );
		else Data( p + 0x20, 3, keys * 6 );
	}

	void Load_DeltaRotation( uint ptrAddr, int frames, int size )
	{
		uint p = Data( ptrAddr, 3, 8 );
		if ( p == 0 ) return;
		int keys = U16( p ) + 1;
		if ( keys == 1 )
		{
			Load( true, p + 8, size );
			return;
		}
		Load( true, p + 8, 8 );
		Load( true, p + 0x10, keys * (frames < 256 ? 1 : 2) );
		Data( p + 8, 3, keys * size );
	}

	// ---- effects -----------------------------------------------------------------------------

	// FxEffectDef (0x28)
	void Load_Fx( uint p )
	{
		int count = I32( p + 0x14 ) + I32( p + 0x18 ) + I32( p + 0x1C );
		uint elems = Data( p + 0x20, 3, 0x120 * count );
		for ( uint i = 0; elems != 0 && i < count; i++ ) Load_FxElem( elems + i * 0x120 );
	}

	// FxElemDef (0x120)
	void Load_FxElem( uint p )
	{
		Data( p + 0xB8, 3, 0x60 * (U8( p + 0xB2 ) + 1) );
		Data( p + 0xC0, 3, 0x30 * (U8( p + 0xB3 ) + 1) );

		int type = U8( p + 0xB0 ), visualCount = U8( p + 0xB1 );
		if ( type == 11 )
		{
			// decals: pairs of mark materials
			uint marks = Data( p + 0xC8, 3, 0x10 * visualCount );
			if ( marks != 0 ) AssetArray( XAssetType.Material, marks, visualCount * 2 );
		}
		else if ( visualCount <= 1 )
		{
			Load_FxVisual( p + 0xC8, type );
		}
		else
		{
			uint visuals = Data( p + 0xC8, 3, 8 * visualCount );
			for ( uint i = 0; visuals != 0 && i < visualCount; i++ ) Load_FxVisual( visuals + i * 8, type );
		}

		XStrings( p + 0xE8, 3 );                         // effects spawned on impact, death and emission, by name

		// what only some types have: a trail's shape, a spark fountain's settings
		if ( type == 3 )
		{
			uint trail = Data( p + 0x110, 3, 0x30 );
			if ( trail == 0 ) return;
			Data( trail + 0x18, 3, 0x14 * I32( trail + 0x14 ) );
			Data( trail + 0x28, 1, 2 * I32( trail + 0x20 ) );
		}
		else if ( type == 6 ) Data( p + 0x110, 3, 0x34 );
		else Data( p + 0x110, 0, 1 );
	}

	void Load_FxVisual( uint p, int type )
	{
		switch ( type )
		{
			case 7: Asset( XAssetType.XModel, p ); break;
			case 8 or 9: break;                          // lights have no visual
			case 10 or 12: XString( p ); break;          // sound alias or effect, by name
			default: Asset( XAssetType.Material, p ); break;
		}
	}

	// FxImpactTable (0x10): for each of 15 impact types, an effect per surface type (31) and four for flesh
	void Load_ImpactFx( uint p )
	{
		uint entries = Data( p + 8, 3, 15 * 0x118 );
		if ( entries != 0 ) AssetArray( XAssetType.Fx, entries, 15 * 35 );
	}

	// ---- weapons -----------------------------------------------------------------------------

	// WeaponVariantDef (0xA0): what attachments change, with the rest in a WeaponDef
	void Load_Weapon( uint p )
	{
		uint def = DataOpt( p + 8, 3, 0x890 );
		if ( def != 0 ) Load_WeaponDef( def, p );
		XString( p + 0x10 );
		DataOpt( p + 0x18, 1, 0x40 );                    // hidden tags
		StringArrayOpt( p + 0x20, 37 );                  // animation names
		XString( p + 0x50 );
		AssetArray( XAssetType.Material, p + 0x60, 2 );
		DataOpt( p + 0x88, 3, 8 * U16( p + 0x84 ) );     // accuracy graph knots
		DataOpt( p + 0x90, 3, 8 * U16( p + 0x86 ) );
	}

	void StringArrayOpt( uint ptrAddr, int count )
	{
		uint strings = DataOpt( ptrAddr, 3, 8 * count );
		if ( strings != 0 ) XStrings( strings, count );
	}

	void ModelArrayOpt( uint ptrAddr )
	{
		uint models = DataOpt( ptrAddr, 3, 8 * 16 );
		if ( models != 0 ) AssetArray( XAssetType.XModel, models, 16 );
	}

	// WeaponDef (0x890)
	void Load_WeaponDef( uint p, uint variant )
	{
		XString( p );
		ModelArrayOpt( p + 8 );                          // gun models
		Asset( XAssetType.XModel, p + 0x10 );            // hands
		StringArrayOpt( p + 0x18, 37 );                  // animations for the right hand, then the left
		StringArrayOpt( p + 0x20, 37 );
		XString( p + 0x28 );
		// animation events and the sounds, then the rumbles, they play: 16 script strings each
		for ( uint i = 0; i < 4; i++ ) DataOpt( p + 0x30 + i * 8, 1, 0x20 );
		AssetArray( XAssetType.Fx, p + 0x70, 2 );        // muzzle flashes
		SoundNames( p + 0x80, 47 );

		uint bounce = DataOpt( p + 0x1F8, 3, 8 * 31 );
		if ( bounce != 0 ) SoundNames( bounce, 31 );

		AssetArray( XAssetType.Fx, p + 0x200, 4 );       // shells
		AssetArray( XAssetType.Material, p + 0x220, 2 ); // cross hair
		ModelArrayOpt( p + 0x2E0 );                      // world models
		AssetArray( XAssetType.XModel, p + 0x2E8, 4 );
		Asset( XAssetType.Material, p + 0x308 );
		Asset( XAssetType.Material, p + 0x318 );
		Asset( XAssetType.Material, p + 0x328 );
		XString( p + 0x340 );
		XString( p + 0x350 );
		XString( p + 0x368 );
		AssetArray( XAssetType.Material, p + 0x450, 4 ); // scope overlays
		Asset( XAssetType.PhysCollmap, p + 0x520 );
		Asset( XAssetType.XModel, p + 0x580 );           // projectile
		AssetArray( XAssetType.Fx, p + 0x590, 2 );
		SoundNames( p + 0x5A0, 2 );
		DataOpt( p + 0x5C0, 3, 4 * 31 );                 // bounce by surface type
		DataOpt( p + 0x5C8, 3, 4 * 31 );
		AssetArray( XAssetType.Fx, p + 0x5D0, 2 );
		Asset( XAssetType.Fx, p + 0x5F8 );
		SoundName( p + 0x600 );
		XString( p + 0x6A0 );
		DataOpt( p + 0x6B0, 3, 8 * U16( variant + 0x84 ) );
		XString( p + 0x6A8 );
		DataOpt( p + 0x6B8, 3, 8 * U16( variant + 0x86 ) );
		XStrings( p + 0x710, 2 );
		XString( p + 0x740 );
		DataOpt( p + 0x770, 3, 4 * 20 );                 // damage by body part
		XStrings( p + 0x778, 2 );
		Asset( XAssetType.Tracer, p + 0x788 );
		SoundName( p + 0x7A8 );
		Asset( XAssetType.Fx, p + 0x7B0 );
		XString( p + 0x7B8 );
		SoundNames( p + 0x7D0, 11 );
	}

	// VehicleDef (0x3F0)
	void Load_Vehicle( uint p )
	{
		XString( p + 0x10 );
		XString( p + 0xC0 );                             // physics, from +0xB8
		Asset( XAssetType.PhysPreset, p + 0xC8 );
		XString( p + 0xD0 );
		XString( p + 0x1C0 );
		Asset( XAssetType.Weapon, p + 0x1C8 );
		SoundNames( p + 0x1E8, 2 );
		AssetArray( XAssetType.Material, p + 0x218, 2 );
		SoundNames( p + 0x230, 4 );
		SoundName( p + 0x258 );
		SoundNames( p + 0x268, 4 );
		for ( uint i = 0; i < 5; i++ ) SoundName( p + 0x290 + i * 0x10 );
		XString( p + 0x2E0 );
		SoundNames( p + 0x2E8, 31 );
	}

	// ---- menus -------------------------------------------------------------------------------

	// MenuList (0x18)
	void Load_MenuList( uint p )
	{
		int count = I32( p + 8 );
		uint menus = Data( p + 0x10, 3, 8 * count );
		if ( menus != 0 ) AssetArray( XAssetType.Menu, menus, count );
	}

	// menuDef_t (0x1E8): starts with a window, whose name is the menu's
	void Load_Menu( uint p )
	{
		Load_WindowRest( p );
		XString( p + 0xB0 );
		foreach ( uint events in (uint[])[0xE0, 0xF0, 0xE8, 0xF8] ) Load_EventHandlers( p + events );
		Load_KeyHandlers( p + 0x100 );
		Load_Statement( p + 0x108 );
		XStrings( p + 0x110, 2 );
		for ( uint i = 0; i < 6; i++ ) Load_Statement( p + 0x138 + i * 8 );

		int count = I32( p + 0xBC );
		uint items = Data( p + 0x168, 3, 8 * count );
		for ( uint i = 0; items != 0 && i < count; i++ )
		{
			uint item = Data( items + i * 8, 3, 0x1E8 );
			if ( item != 0 ) Load_Item( item );
		}
	}

	// windowDef_t (0xB0), after its name
	void Load_WindowRest( uint p )
	{
		XString( p + 0x30 );
		Asset( XAssetType.Material, p + 0xA8 );
	}

	// itemDef_t (0x1E8)
	void Load_Item( uint p )
	{
		XString( p );
		Load_WindowRest( p );
		XString( p + 0xF0 );
		for ( uint i = 0; i < 8; i++ ) Load_EventHandlers( p + 0x108 + i * 8 );
		XStrings( p + 0x148, 2 );
		Load_KeyHandlers( p + 0x158 );
		XStrings( p + 0x160, 2 );
		Asset( XAssetType.Sound, p + 0x178 );

		// type data is a union keyed by the item type
		uint data = p + 0x188;
		switch ( I32( p + 0xC4 ) )
		{
			case 6:
				uint listBox = Data( data, 3, 0x150 );
				if ( listBox == 0 ) break;
				Load_EventHandlers( listBox + 0x120 );
				Asset( XAssetType.Material, listBox + 0x148 );
				break;
			case 0 or 4 or 9 or 10 or 11 or 14 or 16 or 17 or 18 or 22 or 23:
				Data( data, 3, 0x20 );
				break;
			case 12:
				uint multi = Data( data, 3, 0x288 );
				if ( multi != 0 ) XStrings( multi, 64 );
				break;
			case 13:
				XString( data );
				break;
			case 20:
				Data( data, 3, 0x1C );
				break;
			case 21:
				Data( data, 3, 4 );
				break;
		}

		int count = I32( p + 0x194 );
		uint floats = Data( p + 0x198, 3, 0x10 * count );
		for ( uint i = 0; floats != 0 && i < count; i++ ) Load_Statement( floats + i * 0x10 + 8 );
		for ( uint i = 0; i < 4; i++ ) Load_Statement( p + 0x1A0 + i * 8 );
	}

	// ItemKeyHandler (0x18): a linked list
	void Load_KeyHandlers( uint ptrAddr )
	{
		while ( true )
		{
			uint handler = Data( ptrAddr, 3, 0x18 );
			if ( handler == 0 ) return;
			Load_EventHandlers( handler + 8 );
			ptrAddr = handler + 0x10;
		}
	}

	// MenuEventHandlerSet (0x10): handlers of 0x10, their kind at +8
	void Load_EventHandlers( uint ptrAddr )
	{
		uint set = Data( ptrAddr, 3, 0x10 );
		if ( set == 0 ) return;
		int count = I32( set );
		uint handlers = Data( set + 8, 3, 8 * count );
		for ( uint i = 0; handlers != 0 && i < count; i++ )
		{
			uint handler = Data( handlers + i * 8, 3, 0x10 );
			if ( handler == 0 ) continue;
			switch ( U8( handler + 8 ) )
			{
				case 0:
					XString( handler );
					break;
				case 1:
					// what to do if a statement holds
					uint condition = Data( handler, 3, 0x10 );
					if ( condition == 0 ) break;
					Load_Statement( condition + 8 );
					Load_EventHandlers( condition );
					break;
				case 2:
					Load_EventHandlers( handler );
					break;
				case >= 3 and <= 6:
					// a variable set to the value of a statement
					uint variable = Data( handler, 3, 0x10 );
					if ( variable == 0 ) break;
					XString( variable );
					Load_Statement( variable + 8 );
					break;
			}
		}
	}

	// Statement_s (0x30): entries of 0x18, then what the expressions of a menu share
	void Load_Statement( uint ptrAddr )
	{
		uint p = DataOpt( ptrAddr, 3, 0x30 );
		if ( p == 0 ) return;
		int count = I32( p );
		uint entries = Data( p + 8, 3, 0x18 * count );
		for ( uint i = 0; entries != 0 && i < count; i++ )
		{
			// an operand is a string or another statement; numbers are held in place
			uint entry = entries + i * 0x18;
			if ( I32( entry ) == 0 ) continue;
			int kind = I32( entry + 8 );
			if ( kind == 2 ) XString( entry + 0x10 );
			else if ( kind == 3 ) Load_Statement( entry + 0x10 );
		}
		Load_ExpressionData( p + 0x10 );
	}

	// ExpressionSupportingData (0x30): functions, dvars and strings
	void Load_ExpressionData( uint ptrAddr )
	{
		uint p = DataOpt( ptrAddr, 3, 0x30 );
		if ( p == 0 ) return;

		int functionCount = I32( p );
		uint functions = Data( p + 8, 3, 8 * functionCount );
		for ( uint i = 0; functions != 0 && i < functionCount; i++ ) Load_Statement( functions + i * 8 );

		int dvarCount = I32( p + 0x10 );
		uint dvars = Data( p + 0x18, 3, 8 * dvarCount );
		for ( uint i = 0; dvars != 0 && i < dvarCount; i++ )
		{
			uint dvar = Data( dvars + i * 8, 3, 0x10 );
			if ( dvar != 0 ) XString( dvar + 8 );
		}

		int stringCount = I32( p + 0x20 );
		uint strings = Data( p + 0x28, 3, 8 * stringCount );
		if ( strings != 0 ) XStrings( strings, stringCount );
	}
}
