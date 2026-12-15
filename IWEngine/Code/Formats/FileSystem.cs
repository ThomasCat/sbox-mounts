using System.IO.Compression;

namespace IWEngine.Formats;

/// <summary>
/// A source of files: an iwd archive.
/// Paths are normalized (lowercase, forward slashes, relative to the game directory).
/// </summary>
public interface IFileSource
{
	string Name { get; }
	IEnumerable<string> Files { get; }
	bool Contains( string path );
	byte[] Read( string path );
}

/// <summary>
/// An iwd archive. These are plain zip files. Several threads can read one at once, each through an open copy of its own.
/// </summary>
public sealed class ZipSource : IFileSource, IDisposable
{
	readonly Func<Stream> _open;
	readonly object _lock = new();
	readonly Dictionary<string, string> _entries = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Open copies that nothing is reading through.</summary>
	readonly Stack<ZipArchive> _idle = new();
	bool _disposed;

	public string Name { get; }
	public IEnumerable<string> Files => _entries.Keys;

	public ZipSource( string name, Func<Stream> open )
	{
		Name = name;
		_open = open;

		if ( Rent() is not { } zip ) return;
		foreach ( var entry in zip.Entries )
		{
			// directories end in '/'
			if ( entry.FullName.Length == 0 || entry.FullName.EndsWith( "/" ) || entry.FullName.EndsWith( "\\" ) )
				continue;

			var path = PathUtil.Normalize( entry.FullName );
			_entries.TryAdd( path, entry.FullName );
		}
		Return( zip );
	}

	/// <summary>An open copy of the archive to read through, or null if it can't be opened.</summary>
	ZipArchive Rent()
	{
		lock ( _lock )
		{
			if ( _disposed ) return null;
			if ( _idle.Count > 0 ) return _idle.Pop();
		}

		Stream stream = null;
		try
		{
			stream = _open();
			return stream is null ? null : new ZipArchive( stream, ZipArchiveMode.Read, false );
		}
		catch ( Exception )
		{
			stream?.Dispose();
			return null;
		}
	}

	void Return( ZipArchive zip )
	{
		lock ( _lock )
		{
			if ( !_disposed )
			{
				_idle.Push( zip );
				return;
			}
		}
		zip.Dispose();
	}

	public bool Contains( string path ) => _entries.ContainsKey( path );

	public byte[] Read( string path )
	{
		if ( !_entries.TryGetValue( path, out var fullName ) || Rent() is not { } zip )
			return null;

		try
		{
			var entry = zip.GetEntry( fullName );
			if ( entry is null ) return null;

			using var s = entry.Open();
			var result = new byte[entry.Length];
			int read = 0;
			while ( read < result.Length )
			{
				int n = s.Read( result, read, result.Length - read );
				if ( n <= 0 ) break;
				read += n;
			}
			return read == result.Length ? result : result[..read];
		}
		catch ( Exception )
		{
			return null;
		}
		finally
		{
			Return( zip );
		}
	}

	/// <summary>Closes the copies opened for reading on several threads, but for one.</summary>
	public void Trim() => Close( 1 );

	public void Dispose()
	{
		lock ( _lock ) _disposed = true;
		Close( 0 );
	}

	void Close( int keep )
	{
		lock ( _lock )
			while ( _idle.Count > keep ) _idle.Pop().Dispose();
	}
}
