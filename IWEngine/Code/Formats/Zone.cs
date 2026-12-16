using System.Buffers.Binary;
using System.Text;

namespace IWEngine.Formats;

/// <summary>The kinds of asset fastfiles store. Each game numbers them its own way, which its zone turns into these.</summary>
public enum XAssetType
{
	XModelPieces,
	PhysPreset,
	PhysCollmap,
	XAnim,
	XModelSurfs,
	XModel,
	Material,
	PixelShader,
	VertexShader,
	VertexDecl,
	TechniqueSet,
	Image,
	Sound,
	SoundCurve,
	LoadedSound,
	ClipMap,
	ClipMapPvs,
	ComWorld,
	GameWorldSp,
	GameWorldMp,
	MapEnts,
	FxWorld,
	GfxWorld,
	LightDef,
	UiMap,
	Font,
	MenuList,
	Menu,
	Localize,
	Weapon,
	SndDriverGlobals,
	Fx,
	ImpactFx,
	AiType,
	MpType,
	Character,
	XModelAlias,
	RawFile,
	StringTable,
	LeaderboardDef,
	StructuredDataDef,
	Tracer,
	Vehicle,
	AddonMapEnts,
}

public sealed class ZoneException( string message ) : Exception( message );

/// <summary>
/// A loaded fastfile (.ff): a zlib stream holding a memory image split over several blocks. Structures are stored in load
/// order, with pointers either inline (the pointee follows in the stream) or as an offset into a block that was filled
/// earlier. Loading replays that order into block buffers, after which every structure can be read at random through its
/// address.
///
/// Addresses use the file's own encoding: ((block &lt;&lt; 28) | offset) + 1, with 0 as null.
///
/// All that is the same in every game since Call of Duty 4. What each has its own of is which blocks there are and how its
/// structures are laid out, and that is in a class for each version of the engine: one that replays its load order, and
/// reads what it loaded into the data the rest of the mount goes by (see Zone.Reading.cs).
/// </summary>
public abstract partial class Zone
{
	/// <summary>The block released each time the stream leaves it, which is the first in every game.</summary>
	protected const int BlockTemp = 0;
	/// <summary>Scratch space for structures the game keeps outside the zone blocks.</summary>
	protected const int BlockScratch = 14;
	/// <summary>Permanent home for data the game reads through the temp block (asset headers, pixels, samples).</summary>
	const int BlockPool = 13;

	protected const uint Inline = 0xFFFFFFFF, InlineInsert = 0xFFFFFFFE;

	readonly byte[][] _blocks = new byte[16][];
	readonly uint[] _blockPos = new uint[16];
	readonly (uint Pos, int Block)[] _stack = new (uint, int)[64];
	int _stackIndex;
	int _block;
	uint _pos;

	byte[] _src;
	int _srcPos;

	public string Name { get; }
	public string[] ScriptStrings { get; protected set; } = [];
	public List<(XAssetType Type, uint Address)> Assets { get; } = [];
	/// <summary>Every asset stored in this zone, including those nested inside other assets, in load order.</summary>
	public List<(XAssetType Type, uint Address)> Loaded { get; } = [];

	protected Zone( string name ) { Name = name; }

	/// <summary>Loads the list of script strings and then the assets.</summary>
	protected abstract void LoadAssetList();

	/// <summary>The name of an asset; a leading ',' marks a reference to an asset stored in another zone.</summary>
	public abstract string AssetName( XAssetType type, uint address );

	/// <summary>
	/// Unpacks the blocks and replays the load order. Given <paramref name="upTo"/>, only that much of what the file
	/// unpacks to is unpacked and read, which is as far as the assets that end by there: see <see cref="AssetEnds"/>. Most
	/// of the time a fastfile takes to open is its unpacking.
	/// </summary>
	/// <param name="inflate">What the file unpacks to, from just after the header that gives these sizes.</param>
	/// <param name="size">How much that is.</param>
	/// <param name="blockSizes">The size of each block.</param>
	/// <param name="firstStored">The first of the blocks that are filled from the file alone.</param>
	/// <param name="upTo">How far to read.</param>
	protected void Unpack( Stream inflate, int size, uint[] blockSizes, int firstStored, int upTo )
	{
		if ( size < 0 ) throw new ZoneException( $"{Name}: bad size" );
		Covers = upTo >= size ? int.MaxValue : Math.Max( upTo, 0 );
		// what is read from the file cannot fill a block with more than was read, but for the gaps that line things up
		long most = IsWhole ? long.MaxValue : Covers + Covers / 4L + (1 << 20);
		for ( int i = 0; i < blockSizes.Length; i++ )
		{
			if ( blockSizes[i] > 0x0FFFFFFF ) throw new ZoneException( $"{Name}: bad block size" );
			_blocks[i] = new byte[i >= firstStored ? Math.Min( blockSizes[i], most ) : blockSizes[i]];
		}
		_blocks[BlockScratch] = new byte[64];
		_blocks[BlockPool] = new byte[1 << 20];

		if ( Covers < size ) size = Covers;
		_src = new byte[size];
		int read = inflate.ReadAtLeast( _src, size, false );
		if ( read < size ) Array.Resize( ref _src, read );

		LoadAssetList();
		if ( !IsWhole )
		{
			// the blocks are as large as the whole file needs, which is several times what part of it filled
			_blockPos[_block] = _pos;
			for ( int i = BlockTemp + 1; i < blockSizes.Length; i++ )
				if ( _blockPos[i] < _blocks[i].Length ) Array.Resize( ref _blocks[i], (int)_blockPos[i] );
		}
		Unread = IsWhole ? _src.Length - _srcPos : 0;
		_src = null;
	}

	/// <summary>Whether a zone being read in part has come to the end of what was unpacked of it.</summary>
	protected bool RanOut => !IsWhole && _srcPos >= _src.Length;

	/// <summary>Notes one of the list's assets as loaded, once all that is stored with it is.</summary>
	protected void Add( XAssetType type, uint address )
	{
		Assets.Add( (type, address) );
		AssetEnds.Add( _srcPos );
	}

	/// <summary>Notes an asset as stored here, whether one of the list's or within another.</summary>
	protected void Store( XAssetType type, uint address )
	{
		Loaded.Add( (type, address) );
		LoadedIn.Add( CurrentAsset );
	}

	/// <summary>Reserves room in a block without loading anything to it, and returns its address.</summary>
	protected uint Reserve( int block, uint mask, uint size )
	{
		Push( block );
		uint slot = Alloc( mask );
		_pos += size;
		Pop();
		return slot;
	}

	/// <summary>The block the stream is in.</summary>
	protected int Block => _block;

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
	public bool HasDelayed { get; protected set; }

	/// <summary>The asset being read, for saying where something went wrong.</summary>
	protected int CurrentAsset;

	// ---- stream primitives -------------------------------------------------------------------

	protected static uint Encode( int block, uint offset ) => (((uint)block << 28) | offset) + 1;

	protected uint Here => Encode( _block, _pos );

	/// <summary>Switch the stream to another block until the matching <see cref="Pop"/>.</summary>
	protected void Push( int block )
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

	protected void Pop()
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
	protected uint Alloc( uint mask )
	{
		_pos = ~mask & (_pos + mask);
		return Here;
	}

	/// <summary>
	/// Fill <paramref name="len"/> bytes at <paramref name="addr"/> from the stream. Only the first read of a
	/// structure (<paramref name="atStreamStart"/>) consumes data; nested reads of members were already covered.
	/// </summary>
	protected void Load( bool atStreamStart, uint addr, int len )
	{
		if ( !atStreamStart || len == 0 ) return;
		if ( len < 0 ) throw new ZoneException( $"{Name}: negative read at asset {CurrentAsset}" );
		if ( addr != Here )
			throw new ZoneException( $"{Name}: stream out of step at asset {CurrentAsset} ({addr:x8} != {Here:x8})" );

		Fill( addr, len );
		_pos += (uint)len;
	}

	/// <summary>Where what is loaded to the current block comes from: the stream, but for the blocks a game treats otherwise.</summary>
	protected virtual void Fill( uint addr, int len ) => ReadSource( addr, len );

	protected void ReadSource( uint addr, int len )
	{
		var dest = Span( addr, len );
		if ( _srcPos + len > _src.Length )
			throw new ZoneException( $"{Name}: read past end of zone at asset {CurrentAsset}" );
		_src.AsSpan( _srcPos, len ).CopyTo( dest );
		_srcPos += len;
	}

	/// <summary>Load a pointer-to-string member: inline strings follow in the stream, others already exist.</summary>
	protected void XString( uint ptrAddr )
	{
		uint value = U32( ptrAddr );
		if ( value != Inline ) return;
		uint addr = Alloc( 0 );
		W32( ptrAddr, addr );
		var block = _blocks[_block];
		while ( true )
		{
			if ( _srcPos >= _src.Length || _pos >= block.Length )
				throw new ZoneException( $"{Name}: unterminated string at asset {CurrentAsset}" );
			byte c = _src[_srcPos++];
			block[_pos++] = c;
			if ( c == 0 ) break;
		}
	}

	/// <summary>Copy data out of the temp block into the pool, returning its new address.</summary>
	protected uint Keep( uint addr, int len )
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
	protected void Alias( uint ptrAddr ) => W32( ptrAddr, U32( U32( ptrAddr ) ) );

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
			throw new ZoneException( $"{Name}: bad address {addr:x8}+{len} at asset {CurrentAsset}" );
		return block.AsSpan( (int)offset, len );
	}

	/// <summary>The waves of a water material, whose two parts of a height are each so many bytes apart. Null where they are not whole.</summary>
	protected WaveData ReadWaves( int size, int across, uint real, uint imaginary, uint step, uint speed )
	{
		int count = size * across;
		if ( size != across || size is < 4 or > 256 || !System.Numerics.BitOperations.IsPow2( size ) ) return null;
		if ( !IsValid( real, (int)step * count ) || !IsValid( imaginary, 4 ) || !IsValid( imaginary + step * (uint)(count - 1), 4 ) || !IsValid( speed, 4 * count ) ) return null;

		var waves = new WaveData { Size = size, Real = new float[count], Imaginary = new float[count], Speed = new float[count] };
		for ( uint i = 0; i < count; i++ )
		{
			waves.Real[i] = F32( real + i * step );
			waves.Imaginary[i] = F32( imaginary + i * step );
			waves.Speed[i] = F32( speed + i * 4 );
		}
		return waves;
	}

	public byte U8( uint addr ) => Span( addr, 1 )[0];
	public ushort U16( uint addr ) => BinaryPrimitives.ReadUInt16LittleEndian( Span( addr, 2 ) );
	public short I16( uint addr ) => BinaryPrimitives.ReadInt16LittleEndian( Span( addr, 2 ) );
	public uint U32( uint addr ) => BinaryPrimitives.ReadUInt32LittleEndian( Span( addr, 4 ) );
	public int I32( uint addr ) => BinaryPrimitives.ReadInt32LittleEndian( Span( addr, 4 ) );
	public float F32( uint addr ) => BinaryPrimitives.ReadSingleLittleEndian( Span( addr, 4 ) );
	protected void W32( uint addr, uint value ) => BinaryPrimitives.WriteUInt32LittleEndian( Span( addr, 4 ), value );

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
