using IWEngine.Formats;
using System.Buffers.Binary;
using System.IO.Compression;

namespace IWEngine.T4;

/// <summary>
/// A fastfile of World at War on PC: version 387, unsigned, with seven blocks. Its structures are Call of Duty 4's with more
/// to them, and its pointers hold their block in the top three bits rather than four.
/// </summary>
sealed partial class T4Zone( string name ) : Zone( name )
{
	const int BlockRuntime = 1;
	const int BlockLargeRuntime = 2;
	const int BlockPhysicalRuntime = 3;
	const int BlockVirtual = 4;
	const int BlockLarge = 5;
	const int BlockPhysical = 6;
	const int BlockCount = 7;

	/// <summary>The kinds only this game has.</summary>
	internal const XAssetType PhysConstraints = (XAssetType)100, Destructible = (XAssetType)101, PackIndex = (XAssetType)102;

	/// <summary>The kinds of asset, in the order the game numbers them.</summary>
	static readonly XAssetType[] Types =
	[
		XAssetType.XModelPieces, XAssetType.PhysPreset, PhysConstraints, Destructible, XAssetType.XAnim, XAssetType.XModel, XAssetType.Material,
		XAssetType.TechniqueSet, XAssetType.Image, XAssetType.Sound, XAssetType.LoadedSound,
		XAssetType.ClipMap, XAssetType.ClipMapPvs, XAssetType.ComWorld, XAssetType.GameWorldSp, XAssetType.GameWorldMp,
		XAssetType.MapEnts, XAssetType.GfxWorld, XAssetType.LightDef, XAssetType.UiMap, XAssetType.Font,
		XAssetType.MenuList, XAssetType.Menu, XAssetType.Localize, XAssetType.Weapon, XAssetType.SndDriverGlobals,
		XAssetType.Fx, XAssetType.ImpactFx, XAssetType.AiType, XAssetType.MpType, XAssetType.Character,
		XAssetType.XModelAlias, XAssetType.RawFile, XAssetType.StringTable, PackIndex,
	];

	static XAssetType TypeOf( int number ) => number >= 0 && number < Types.Length ? Types[number] : (XAssetType)(-1);

	readonly List<(uint Addr, int Len)> _delayed = [];

	/// <summary>Is this a fastfile we can read (unsigned, version 387)?</summary>
	public static bool IsSupported( ReadOnlySpan<byte> header )
	{
		return header.Length >= 12 && header[..8].SequenceEqual( "IWffu100"u8 ) && BinaryPrimitives.ReadInt32LittleEndian( header[8..] ) == 387;
	}

	/// <summary>Reads a fastfile, or as much of it as <paramref name="upTo"/> says: see <see cref="Zone.Unpack"/>.</summary>
	public static T4Zone Load( string name, Stream file, int upTo = int.MaxValue )
	{
		Span<byte> header = stackalloc byte[12];
		file.ReadExactly( header );
		if ( !IsSupported( header ) )
			throw new ZoneException( $"{name}: not a World at War fastfile" );

		// a zlib stream is a two byte header around deflate data
		file.ReadByte();
		file.ReadByte();
		using var inflate = new DeflateStream( file, CompressionMode.Decompress, true );

		// XFile (0x24): size, size of what is kept elsewhere, then the size of each block
		Span<byte> xfile = stackalloc byte[36];
		inflate.ReadExactly( xfile );
		var blockSizes = new uint[BlockCount];
		for ( int i = 0; i < BlockCount; i++ ) blockSizes[i] = BinaryPrimitives.ReadUInt32LittleEndian( xfile[(8 + i * 4)..] );

		var zone = new T4Zone( name );
		zone.Unpack( inflate, BinaryPrimitives.ReadInt32LittleEndian( xfile ), blockSizes, BlockVirtual, upTo );
		return zone;
	}

	protected override void LoadAssetList()
	{
		// XAssetList { int stringCount; char** strings; int assetCount; XAsset* assets; }
		uint list = Encode( BlockScratch, 0 );
		ReadSource( list, 16 );

		Push( BlockVirtual );
		int stringCount = I32( list );
		if ( U32( list + 4 ) != 0 )
		{
			uint strings = Alloc( 3 );
			W32( list + 4, strings );
			Load( true, strings, 4 * stringCount );
			for ( int i = 0; i < stringCount; i++ )
				XString( strings + (uint)i * 4 );
			ScriptStrings = new string[stringCount];
			for ( int i = 0; i < stringCount; i++ )
				ScriptStrings[i] = String( U32( strings + (uint)i * 4 ) );
		}
		Pop();

		Push( BlockVirtual );
		if ( U32( list + 12 ) != 0 )
		{
			int assetCount = I32( list + 8 );
			uint assets = Alloc( 3 );
			W32( list + 12, assets );
			Load( true, assets, 8 * assetCount );
			for ( int i = 0; i < assetCount; i++ )
			{
				// read in part: the assets after this one are beyond what was unpacked
				if ( RanOut ) break;
				uint asset = assets + (uint)i * 8;
				var type = TypeOf( I32( asset ) );
				CurrentAsset = i;
				Asset( type, asset + 4 );
				Add( type, U32( asset + 4 ) );
			}
		}
		Pop();

		HasDelayed = _delayed.Count > 0;
		// what is put off to the end of the stream is not there when only part was unpacked
		if ( !IsWhole && HasDelayed ) throw new ZoneException( $"{Name}: cannot be read in part" );
		foreach ( var (addr, len) in _delayed )
			ReadSource( addr, len );
		_delayed.Clear();
	}

	protected override void Fill( uint addr, int len )
	{
		// runtime memory is not stored, it starts zeroed, and what goes to these two others is stored after all the assets
		if ( Block is BlockLargeRuntime or BlockPhysicalRuntime ) _delayed.Add( (addr, len) );
		else if ( Block != BlockRuntime ) ReadSource( addr, len );
	}

	/// <summary>Reserve a pointer slot in the virtual block, used to share an inline asset with later references.</summary>
	uint InsertPointer() => Reserve( BlockVirtual, 3, 4 );
}
