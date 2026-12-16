using IWEngine.Formats;
using System.Buffers.Binary;
using System.IO.Compression;

namespace IWEngine.IW4;

/// <summary>
/// A fastfile of Modern Warfare 2 on PC: version 0x114, with eight blocks. The game is a 64-bit program, so pointers take
/// 8 bytes, of which the low half holds all there is of an address.
/// </summary>
sealed partial class IW4Zone( string name ) : Zone( name )
{
	const int BlockRuntime = 2;
	const int BlockVirtual = 3;
	const int BlockLarge = 4;
	const int BlockVertex = 6;
	const int BlockIndex = 7;
	const int BlockCount = 8;

	const int HeaderSize = 21, FileVersion = 0x114;

	/// <summary>
	/// The kinds of asset, in the order the game numbers them, each with the size of its header structure: none for those the
	/// PC game never stores.
	/// </summary>
	static readonly (XAssetType Type, int Size)[] Types =
	[
		(XAssetType.PhysPreset, 0x38), (XAssetType.PhysCollmap, 0x58), (XAssetType.XAnim, 0x88), (XAssetType.XModelSurfs, 0x30),
		(XAssetType.XModel, 0x198), (XAssetType.Material, 0x78), (XAssetType.PixelShader, 0x20), (XAssetType.VertexShader, 0x20),
		(XAssetType.VertexDecl, 0xB0), (XAssetType.TechniqueSet, 0x198), (XAssetType.Image, 0x28), (XAssetType.Sound, 0x18),
		(XAssetType.SoundCurve, 0x90), (XAssetType.LoadedSound, 0x40), (XAssetType.ClipMap, 0x200), (XAssetType.ClipMapPvs, 0x200),
		(XAssetType.ComWorld, 0x18), (XAssetType.GameWorldSp, 0x70), (XAssetType.GameWorldMp, 0x10), (XAssetType.MapEnts, 0x58),
		(XAssetType.FxWorld, 0xB0), (XAssetType.GfxWorld, 0x3B0), (XAssetType.LightDef, 0x20), (XAssetType.UiMap, 0),
		(XAssetType.Font, 0x28), (XAssetType.MenuList, 0x18), (XAssetType.Menu, 0x1E8), (XAssetType.Localize, 0x10),
		(XAssetType.Weapon, 0xA0), (XAssetType.SndDriverGlobals, 0), (XAssetType.Fx, 0x28), (XAssetType.ImpactFx, 0x10),
		(XAssetType.AiType, 0), (XAssetType.MpType, 0), (XAssetType.Character, 0), (XAssetType.XModelAlias, 0),
		(XAssetType.RawFile, 0x18), (XAssetType.StringTable, 0x18), (XAssetType.LeaderboardDef, 0x20), (XAssetType.StructuredDataDef, 0x18),
		(XAssetType.Tracer, 0x78), (XAssetType.Vehicle, 0x3F0), (XAssetType.AddonMapEnts, 0x48),
	];

	static readonly Dictionary<XAssetType, int> HeaderSizes = Types.ToDictionary( t => t.Type, t => t.Size );

	static XAssetType TypeOf( int number ) => number >= 0 && number < Types.Length ? Types[number].Type : (XAssetType)(-1);

	/// <summary>
	/// Is this a fastfile we can read? The header (21 bytes) is a magic word, the version, a flag for online play and the
	/// time it was built. Campaign zones are plain ("IWffu100"); multiplayer ones are signed ("IWff0100").
	/// </summary>
	public static bool IsSupported( ReadOnlySpan<byte> header )
	{
		return header.Length >= 12 && (header[..8].SequenceEqual( "IWffu100"u8 ) || header[..8].SequenceEqual( "IWff0100"u8 ))
			&& BinaryPrimitives.ReadInt32LittleEndian( header[8..] ) == FileVersion;
	}

	/// <summary>Reads a fastfile, or as much of it as <paramref name="upTo"/> says: see <see cref="Zone.Unpack"/>.</summary>
	public static IW4Zone Load( string name, Stream file, int upTo = int.MaxValue )
	{
		Span<byte> header = stackalloc byte[HeaderSize];
		file.ReadExactly( header );
		if ( !IsSupported( header ) )
			throw new ZoneException( $"{name}: not an IW4 fastfile" );

		using var signed = header[4] == (byte)'0' ? new SignedStream( file ) : null;
		Stream body = signed ?? file;

		// a zlib stream is a two byte header around deflate data
		body.ReadByte();
		body.ReadByte();
		using var inflate = new DeflateStream( body, CompressionMode.Decompress, true );

		// XFile (0x28): size, size of what is kept elsewhere, then the size of each block
		Span<byte> xfile = stackalloc byte[0x28];
		inflate.ReadExactly( xfile );
		var blockSizes = new uint[BlockCount];
		for ( int i = 0; i < BlockCount; i++ ) blockSizes[i] = BinaryPrimitives.ReadUInt32LittleEndian( xfile[(8 + i * 4)..] );

		var zone = new IW4Zone( name );
		zone.Unpack( inflate, BinaryPrimitives.ReadInt32LittleEndian( xfile ), blockSizes, BlockVirtual, upTo );
		return zone;
	}

	/// <summary>
	/// The data of a signed fastfile. After one block of signatures come groups of a block of hashes and the 256 blocks of
	/// data it covers, each 0x2000 bytes. Nothing is encrypted: the hashes are only for the game to check, and are passed over.
	/// </summary>
	sealed class SignedStream : Stream
	{
		const int Block = 0x2000, GroupSize = 256 * Block;
		readonly Stream _file;
		int _left;

		public SignedStream( Stream file )
		{
			_file = file;
			Pass();
		}

		void Pass()
		{
			var hashes = new byte[Block];
			_file.ReadAtLeast( hashes, Block, false );
		}

		public override int Read( byte[] buffer, int offset, int count ) => Read( buffer.AsSpan( offset, count ) );

		public override int Read( Span<byte> buffer )
		{
			if ( buffer.Length == 0 ) return 0;
			if ( _left == 0 )
			{
				Pass();
				_left = GroupSize;
			}
			int read = _file.Read( buffer[..Math.Min( buffer.Length, _left )] );
			_left -= read;
			return read;
		}

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override long Seek( long offset, SeekOrigin origin ) => throw new NotSupportedException();
		public override void SetLength( long value ) => throw new NotSupportedException();
		public override void Write( byte[] buffer, int offset, int count ) => throw new NotSupportedException();
	}

	protected override void LoadAssetList()
	{
		// XAssetList (0x20) { int stringCount; char** strings; int assetCount; XAsset* assets; }
		uint list = Encode( BlockScratch, 0 );
		ReadSource( list, 0x20 );

		Push( BlockVirtual );
		int stringCount = I32( list );
		if ( U32( list + 8 ) != 0 )
		{
			uint strings = Data( list + 8, 3, 8 * stringCount );
			XStrings( strings, stringCount );
			ScriptStrings = new string[stringCount];
			for ( int i = 0; i < stringCount; i++ )
				ScriptStrings[i] = String( U32( strings + (uint)i * 8 ) );
		}
		Pop();

		Push( BlockVirtual );
		if ( U32( list + 0x18 ) != 0 )
		{
			// XAsset (0x10): type, then the header at +8
			int assetCount = I32( list + 0x10 );
			uint assets = Data( list + 0x18, 3, 0x10 * assetCount );
			for ( int i = 0; i < assetCount; i++ )
			{
				// read in part: the assets after this one are beyond what was unpacked
				if ( RanOut ) break;
				uint asset = assets + (uint)i * 0x10;
				var type = TypeOf( I32( asset ) );
				CurrentAsset = i;
				Asset( type, asset + 8 );
				Add( type, U32( asset + 8 ) );
			}
		}
		Pop();
	}

	protected override void Fill( uint addr, int len )
	{
		// runtime memory is not stored, it starts zeroed
		if ( Block != BlockRuntime ) ReadSource( addr, len );
	}

	/// <summary>Reserve a pointer slot in the virtual block, used to share an inline asset with later references.</summary>
	uint InsertPointer() => Reserve( BlockVirtual, 7, 8 );
}
