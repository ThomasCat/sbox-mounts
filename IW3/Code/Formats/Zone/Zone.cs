using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace IW3.Formats;

/// <summary>Asset types stored in an IW3 (CoD4, PC) fastfile.</summary>
public enum XAssetType
{
	XModelPieces = 0,
	PhysPreset = 1,
	XAnim = 2,
	XModel = 3,
	Material = 4,
	TechniqueSet = 5,
	Image = 6,
	Sound = 7,
	SoundCurve = 8,
	LoadedSound = 9,
	ClipMap = 10,
	ClipMapPvs = 11,
	ComWorld = 12,
	GameWorldSp = 13,
	GameWorldMp = 14,
	MapEnts = 15,
	GfxWorld = 16,
	LightDef = 17,
	UiMap = 18,
	Font = 19,
	MenuList = 20,
	Menu = 21,
	Localize = 22,
	Weapon = 23,
	SndDriverGlobals = 24,
	Fx = 25,
	ImpactFx = 26,
	AiType = 27,
	MpType = 28,
	Character = 29,
	XModelAlias = 30,
	RawFile = 31,
	StringTable = 32,
}

public sealed class ZoneException( string message ) : Exception( message );

/// <summary>
/// A loaded fastfile (.ff). A fastfile is a zlib stream holding a memory image split over nine blocks;
/// structures are stored in load order, with pointers either inline (the pointee follows in the stream)
/// or as an offset into a block that was filled earlier. Loading replays that order into block buffers,
/// after which every structure can be read at random through its address.
///
/// Addresses use the file's own encoding: ((block &lt;&lt; 28) | offset) + 1, with 0 as null.
/// </summary>
public sealed partial class Zone
{
	public const int BlockTemp = 0;
	public const int BlockRuntime = 1;
	public const int BlockLargeRuntime = 2;
	public const int BlockPhysicalRuntime = 3;
	public const int BlockVirtual = 4;
	public const int BlockLarge = 5;
	public const int BlockPhysical = 6;
	public const int BlockVertex = 7;
	public const int BlockIndex = 8;
	public const int BlockCount = 9;
	/// <summary>Scratch space for structures the game keeps outside the zone blocks.</summary>
	const int BlockScratch = 14;
	/// <summary>Permanent home for data the game reads through the temp block (asset headers, pixels, samples).</summary>
	const int BlockPool = 13;

	public const uint Inline = 0xFFFFFFFF;
	public const uint InlineInsert = 0xFFFFFFFE;

	readonly byte[][] _blocks = new byte[16][];
	readonly uint[] _blockPos = new uint[16];
	readonly (uint Pos, int Block)[] _stack = new (uint, int)[64];
	int _stackIndex;
	int _block;
	uint _pos;

	byte[] _src;
	int _srcPos;
	readonly List<(uint Addr, int Len)> _delayed = [];

	public string Name { get; }
	public string[] ScriptStrings { get; private set; } = [];
	public List<(XAssetType Type, uint Address)> Assets { get; } = [];

	Zone( string name ) { Name = name; }

	/// <summary>Is this a fastfile we can read (unsigned, version 5)?</summary>
	public static bool IsSupported( ReadOnlySpan<byte> header )
	{
		return header.Length >= 12 && header[..8].SequenceEqual( "IWffu100"u8 ) && BinaryPrimitives.ReadInt32LittleEndian( header[8..] ) == 5;
	}

	/// <summary>
	/// Reads a fastfile. Given <paramref name="upTo"/>, only that much of what it unpacks to is unpacked and read, which
	/// is as far as the assets that end by there: see <see cref="AssetEnds"/>. Most of the time a fastfile takes to open
	/// is its unpacking.
	/// </summary>
	public static Zone Load( string name, Stream file, int upTo = int.MaxValue )
	{
		Span<byte> header = stackalloc byte[12];
		file.ReadExactly( header );
		if ( !IsSupported( header ) )
			throw new ZoneException( $"{name}: not an IW3 fastfile" );

		// a zlib stream is a two byte header around deflate data
		file.ReadByte();
		file.ReadByte();
		using var inflate = new DeflateStream( file, CompressionMode.Decompress, true );
		Span<byte> xfile = stackalloc byte[44];
		inflate.ReadExactly( xfile );
		int size = BinaryPrimitives.ReadInt32LittleEndian( xfile );
		if ( size < 0 ) throw new ZoneException( $"{name}: bad size" );

		var zone = new Zone( name );
		zone.Covers = upTo >= size ? int.MaxValue : Math.Max( upTo, 0 );
		// what is read from the file cannot fill a block with more than was read, but for the gaps that line things up
		long most = zone.IsWhole ? long.MaxValue : zone.Covers + zone.Covers / 4L + (1 << 20);
		for ( int i = 0; i < BlockCount; i++ )
		{
			uint blockSize = BinaryPrimitives.ReadUInt32LittleEndian( xfile[(8 + i * 4)..] );
			if ( blockSize > 0x0FFFFFFF ) throw new ZoneException( $"{name}: bad block size" );
			zone._blocks[i] = new byte[i >= BlockVirtual ? Math.Min( blockSize, most ) : blockSize];
		}
		zone._blocks[BlockScratch] = new byte[64];
		zone._blocks[BlockPool] = new byte[1 << 20];

		if ( zone.Covers < size ) size = zone.Covers;
		zone._src = new byte[size];
		int read = inflate.ReadAtLeast( zone._src, size, false );
		if ( read < size ) Array.Resize( ref zone._src, read );

		zone.LoadAssetList();
		if ( !zone.IsWhole )
		{
			// the blocks are as large as the whole file needs, which is several times what part of it filled
			zone._blockPos[zone._block] = zone._pos;
			for ( int i = BlockRuntime; i < BlockCount; i++ )
				if ( zone._blockPos[i] < zone._blocks[i].Length ) Array.Resize( ref zone._blocks[i], (int)zone._blockPos[i] );
		}
		zone.Unread = zone.IsWhole ? zone._src.Length - zone._srcPos : 0;
		zone._src = null;
		return zone;
	}

	void LoadAssetList()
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
				if ( !IsWhole && _srcPos >= _src.Length ) break;
				uint asset = assets + (uint)i * 8;
				var type = (XAssetType)I32( asset );
				_currentAsset = i;
				LoadAssetHeader( type, asset + 4 );
				Assets.Add( (type, U32( asset + 4 )) );
				AssetEnds.Add( _srcPos );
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

	/// <summary>How much of what the file unpacks to was read: all of it, or as far as was asked for.</summary>
	public int Covers { get; private set; } = int.MaxValue;
	public bool IsWhole => Covers == int.MaxValue;
	/// <summary>
	/// For each of <see cref="Assets"/>, how far into what the file unpacks to it ends. Reading that far is enough to have
	/// it and everything stored within it.
	/// </summary>
	public List<int> AssetEnds { get; } = [];
	/// <summary>For each of <see cref="Loaded"/>, which of <see cref="Assets"/> it was stored as or within.</summary>
	public List<int> LoadedIn { get; } = [];
	/// <summary>Whether some of its data is stored after all its assets, so that none can be had without reading it all.</summary>
	public bool HasDelayed { get; private set; }

	int _currentAsset;

	// ---- stream primitives -------------------------------------------------------------------

	static uint Encode( int block, uint offset ) => (((uint)block << 28) | offset) + 1;

	uint Here => Encode( _block, _pos );

	/// <summary>Switch the stream to another block until the matching <see cref="Pop"/>.</summary>
	void Push( int block )
	{
		_stack[_stackIndex].Block = _block;
		_stackIndex++;
		if ( _block != block )
		{
			_blockPos[_block] = _pos;
			_block = block;
			_pos = _blockPos[block];
		}
		_stack[_stackIndex].Pos = _pos;
	}

	void Pop()
	{
		// the temp block is released when it is left
		if ( _block == BlockTemp ) _pos = _stack[_stackIndex].Pos;
		_stackIndex--;
		int previous = _stack[_stackIndex].Block;
		if ( _block != previous )
		{
			_blockPos[_block] = _pos;
			_block = previous;
			_pos = _blockPos[previous];
		}
	}

	/// <summary>Align the stream (mask = alignment - 1) and return the address the next data loads to.</summary>
	uint Alloc( uint mask )
	{
		_pos = ~mask & (_pos + mask);
		return Here;
	}

	/// <summary>Reserve a pointer slot in the virtual block, used to share an inline asset with later references.</summary>
	uint InsertPointer()
	{
		Push( BlockVirtual );
		uint slot = Alloc( 3 );
		_pos += 4;
		Pop();
		return slot;
	}

	/// <summary>
	/// Fill <paramref name="len"/> bytes at <paramref name="addr"/> from the stream. Only the first read of a
	/// structure (<paramref name="atStreamStart"/>) consumes data; nested reads of members were already covered.
	/// </summary>
	void Load( bool atStreamStart, uint addr, int len )
	{
		if ( !atStreamStart || len == 0 ) return;
		if ( len < 0 ) throw new ZoneException( $"{Name}: negative read at asset {_currentAsset}" );
		if ( addr != Here )
			throw new ZoneException( $"{Name}: stream out of step at asset {_currentAsset} ({addr:x8} != {Here:x8})" );

		if ( _block == BlockRuntime )
		{
			// runtime memory is not stored, it starts zeroed
		}
		else if ( _block is BlockLargeRuntime or BlockPhysicalRuntime )
		{
			_delayed.Add( (addr, len) );
		}
		else
		{
			ReadSource( addr, len );
		}
		_pos += (uint)len;
	}

	void ReadSource( uint addr, int len )
	{
		var dest = Span( addr, len );
		if ( _srcPos + len > _src.Length )
			throw new ZoneException( $"{Name}: read past end of zone at asset {_currentAsset}" );
		_src.AsSpan( _srcPos, len ).CopyTo( dest );
		_srcPos += len;
	}

	/// <summary>Load a pointer-to-string member: inline strings follow in the stream, others already exist.</summary>
	void XString( uint ptrAddr )
	{
		uint value = U32( ptrAddr );
		if ( value != Inline ) return;
		uint addr = Alloc( 0 );
		W32( ptrAddr, addr );
		var block = _blocks[_block];
		while ( true )
		{
			if ( _srcPos >= _src.Length || _pos >= block.Length )
				throw new ZoneException( $"{Name}: unterminated string at asset {_currentAsset}" );
			byte c = _src[_srcPos++];
			block[_pos++] = c;
			if ( c == 0 ) break;
		}
	}

	/// <summary>Copy data out of the temp block into the pool, returning its new address.</summary>
	uint Keep( uint addr, int len )
	{
		uint offset = (_poolSize + 3) & ~3u;
		long end = (long)offset + len;
		if ( end > 0x0FFFFFFF ) throw new ZoneException( $"{Name}: zone too large" );
		var pool = _blocks[BlockPool];
		if ( end > pool.Length )
		{
			Array.Resize( ref pool, (int)Math.Max( end, Math.Min( pool.Length * 2L, 0x0FFFFFFF ) ) );
			_blocks[BlockPool] = pool;
		}
		Span( addr, len ).CopyTo( pool.AsSpan( (int)offset, len ) );
		_poolSize = (uint)end;
		return Encode( BlockPool, offset );
	}

	uint _poolSize;

	/// <summary>Replace a reference to a shared pointer slot with the pointer stored in it.</summary>
	void Alias( uint ptrAddr ) => W32( ptrAddr, U32( U32( ptrAddr ) ) );

	// ---- memory access -----------------------------------------------------------------------

	public bool IsValid( uint addr, int len = 1 )
	{
		if ( addr == 0 || len < 0 ) return false;
		uint a = addr - 1;
		var block = _blocks[a >> 28];
		return block is not null && (long)(a & 0x0FFFFFFF) + len <= block.Length;
	}

	public Span<byte> Span( uint addr, int len )
	{
		uint a = addr - 1;
		var block = _blocks[a >> 28];
		uint offset = a & 0x0FFFFFFF;
		if ( addr == 0 || block is null || len < 0 || (long)offset + len > block.Length )
			throw new ZoneException( $"{Name}: bad address {addr:x8}+{len} at asset {_currentAsset}" );
		return block.AsSpan( (int)offset, len );
	}

	public byte U8( uint addr ) => Span( addr, 1 )[0];
	public ushort U16( uint addr ) => BinaryPrimitives.ReadUInt16LittleEndian( Span( addr, 2 ) );
	public short I16( uint addr ) => BinaryPrimitives.ReadInt16LittleEndian( Span( addr, 2 ) );
	public uint U32( uint addr ) => BinaryPrimitives.ReadUInt32LittleEndian( Span( addr, 4 ) );
	public int I32( uint addr ) => BinaryPrimitives.ReadInt32LittleEndian( Span( addr, 4 ) );
	public float F32( uint addr ) => BinaryPrimitives.ReadSingleLittleEndian( Span( addr, 4 ) );
	void W32( uint addr, uint value ) => BinaryPrimitives.WriteUInt32LittleEndian( Span( addr, 4 ), value );

	/// <summary>Read a NUL-terminated string; null for a null or invalid pointer.</summary>
	public string String( uint addr )
	{
		if ( !IsValid( addr ) ) return null;
		uint a = addr - 1;
		var block = _blocks[a >> 28];
		int start = (int)(a & 0x0FFFFFFF);
		int end = Array.IndexOf( block, (byte)0, start );
		if ( end < 0 ) end = block.Length;
		return Encoding.Latin1.GetString( block, start, end - start );
	}

	/// <summary>The string a script-string index refers to.</summary>
	public string ScriptString( int index ) => index >= 0 && index < ScriptStrings.Length ? ScriptStrings[index] : null;

	/// <summary>Bytes of the stream not consumed by loading (0 for a fully understood zone).</summary>
	public int Unread { get; private set; }
}
