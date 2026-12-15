using System.Buffers.Binary;
using System.Text;

namespace IWEngine.Formats;

/// <summary>
/// Little-endian reader over a byte array with bounds-checked absolute offsets.
/// </summary>
public readonly struct Bin
{
	public readonly byte[] Data;
	public Bin( byte[] data ) { Data = data ?? Array.Empty<byte>(); }

	public int Length => Data.Length;

	public bool Has( int offset, int size ) => offset >= 0 && size >= 0 && (long)offset + size <= Data.Length;

	public int I32( int o ) => Has( o, 4 ) ? BinaryPrimitives.ReadInt32LittleEndian( Data.AsSpan( o, 4 ) ) : 0;
	public uint U32( int o ) => Has( o, 4 ) ? BinaryPrimitives.ReadUInt32LittleEndian( Data.AsSpan( o, 4 ) ) : 0;
	public short I16( int o ) => Has( o, 2 ) ? BinaryPrimitives.ReadInt16LittleEndian( Data.AsSpan( o, 2 ) ) : (short)0;
	public ushort U16( int o ) => Has( o, 2 ) ? BinaryPrimitives.ReadUInt16LittleEndian( Data.AsSpan( o, 2 ) ) : (ushort)0;
	public byte U8( int o ) => o >= 0 && o < Data.Length ? Data[o] : (byte)0;
	public float F32( int o ) => Has( o, 4 ) ? BitConverter.Int32BitsToSingle( BinaryPrimitives.ReadInt32LittleEndian( Data.AsSpan( o, 4 ) ) ) : 0f;
	public Vector3 V3( int o ) => new( F32( o ), F32( o + 4 ), F32( o + 8 ) );
	public Vector2 V2( int o ) => new( F32( o ), F32( o + 4 ) );
	public Color32 Color( int o ) => new( U8( o ), U8( o + 1 ), U8( o + 2 ), U8( o + 3 ) );

	/// <summary>Fixed-size, NUL-terminated string.</summary>
	public string Str( int o, int max )
	{
		if ( o < 0 || o >= Data.Length ) return string.Empty;
		max = Math.Min( max, Data.Length - o );
		int len = 0;
		while ( len < max && Data[o + len] != 0 ) len++;
		return Encoding.ASCII.GetString( Data, o, len );
	}

	/// <summary>NUL-terminated string of unknown length; advances <paramref name="o"/> past the terminator.</summary>
	public string CStr( ref int o )
	{
		int start = o;
		while ( o < Data.Length && Data[o] != 0 ) o++;
		var s = Encoding.ASCII.GetString( Data, start, Math.Max( 0, o - start ) );
		o++;
		return s;
	}

	public byte[] Slice( int o, int size )
	{
		if ( !Has( o, size ) ) return Array.Empty<byte>();
		var r = new byte[size];
		Buffer.BlockCopy( Data, o, r, 0, size );
		return r;
	}
}

public static class PathUtil
{
	/// <summary>Normalize to lowercase forward-slash relative path (idTech3 paths are case-insensitive).</summary>
	public static string Normalize( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return string.Empty;
		var p = path.Replace( '\\', '/' ).Trim();
		while ( p.StartsWith( "/" ) ) p = p[1..];
		while ( p.Contains( "//" ) ) p = p.Replace( "//", "/" );
		return p.ToLowerInvariant();
	}

	public static string StripExtension( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return path ?? string.Empty;
		int slash = path.LastIndexOf( '/' );
		int dot = path.LastIndexOf( '.' );
		return dot > slash ? path[..dot] : path;
	}

	public static string Extension( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return string.Empty;
		int slash = path.LastIndexOf( '/' );
		int dot = path.LastIndexOf( '.' );
		return dot > slash ? path[dot..].ToLowerInvariant() : string.Empty;
	}

	static readonly HashSet<string> ImageExtensions = new( StringComparer.OrdinalIgnoreCase ) { ".tga", ".jpg", ".jpeg", ".png", ".dds", ".iwi", ".bmp", ".pcx", ".ftx" };

	public static bool IsImage( string path ) => ImageExtensions.Contains( Extension( path ) );

	/// <summary>Shader and texture names are referenced without extension; strip image extensions only.</summary>
	public static string StripExtensionIfImage( string path ) => IsImage( path ) ? StripExtension( path ) : path;

	public static string Directory( string path )
	{
		int slash = path.LastIndexOf( '/' );
		return slash >= 0 ? path[..slash] : string.Empty;
	}

	public static string FileName( string path )
	{
		int slash = path.LastIndexOf( '/' );
		return slash >= 0 ? path[(slash + 1)..] : path;
	}
}
