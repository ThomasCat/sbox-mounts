using IWEngine.Formats;
using System.Threading;

namespace IWEngine;

/// <summary>
/// Unpacks images on worker threads in the order a level will ask for them, so the main thread finds most of them ready.
/// Only so much is kept waiting: the workers stop when that much is, and go on as images are taken.
/// </summary>
sealed class ImageQueue
{
	const long MaxWaiting = 96 << 20;
	const int Workers = 6;

	sealed class Item
	{
		public ZipSource Archive;
		public string File;
		public IwiImage Image;
		public int Claimed;
		public volatile bool Done;

		public bool Claim() => Interlocked.Exchange( ref Claimed, 1 ) == 0;
	}

	readonly object _lock = new();
	readonly List<Item> _items = [];
	readonly Dictionary<string, Item> _byFile = new( StringComparer.OrdinalIgnoreCase );
	int _next, _running;
	long _waiting;
	bool _stopped;

	public ImageQueue( IEnumerable<(string File, ZipSource Archive)> files )
	{
		foreach ( var (file, archive) in files )
		{
			var item = new Item { File = file, Archive = archive };
			if ( _byFile.TryAdd( file, item ) ) _items.Add( item );
		}
		Start();
	}

	/// <summary>Sets more workers going if there is something for them to do.</summary>
	void Start()
	{
		int more;
		lock ( _lock )
		{
			if ( _stopped || _waiting >= MaxWaiting ) return;
			more = Math.Min( Workers - _running, _items.Count - _next );
			if ( more > 0 ) _running += more;
		}
		for ( int i = 0; i < more; i++ ) _ = GameTask.RunInThreadAsync( Work );
	}

	void Work()
	{
		while ( true )
		{
			Item item;
			lock ( _lock )
			{
				if ( _stopped || _waiting >= MaxWaiting || _next >= _items.Count )
				{
					_running--;
					return;
				}
				item = _items[_next++];
			}
			if ( !item.Claim() ) continue;

			try { item.Image = IwiImage.Decode( item.Archive.Read( item.File ) ); }
			catch ( Exception ) { } // it is read again where it is asked for, which reports it
			lock ( _lock ) _waiting += item.Image?.Data?.Length ?? 0;
			item.Done = true;
		}
	}

	/// <summary>An image that is unpacked or just being unpacked, or null if whoever asks has to read it.</summary>
	public IwiImage Take( string file )
	{
		Item item;
		lock ( _lock )
			if ( !_byFile.Remove( file, out item ) ) return null;
		if ( item.Claim() ) return null;

		// never more than the one image's unpacking; see SideRead for why it is watched for
		while ( !item.Done ) { }
		var image = item.Image;
		item.Image = null;
		lock ( _lock ) _waiting -= image?.Data?.Length ?? 0;
		Start();
		return image;
	}

	/// <summary>Lets go of what nothing asked for.</summary>
	public void Stop()
	{
		lock ( _lock )
		{
			_stopped = true;
			_items.Clear();
			_byFile.Clear();
			_next = 0;
		}
	}
}

public abstract partial class IWGameMount
{
	volatile ImageQueue _images;

	/// <summary>An image of the archives, from those unpacked ahead if it is among them.</summary>
	internal IwiImage ReadImageFile( string file ) => _images?.Take( file ) ?? IwiImage.Decode( ReadFile( file ) );

	/// <summary>Starts unpacking the images that materials show, in the order given, leaving out those already loaded.</summary>
	internal void ReadImagesAhead( IEnumerable<string> materials )
	{
		var files = new List<(string, ZipSource)>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in materials )
		{
			if ( string.IsNullOrEmpty( name ) || !seen.Add( name ) ) continue;
			if ( GetMaterialData( name ) is not { IsWater: false, IsSky: false, IsHidden: false } data ) continue;
			foreach ( var image in (string[])[data.ColorMap, data.NormalMap, data.DetailMap, data.SpecularMap] )
			{
				if ( string.IsNullOrEmpty( image ) || image[0] is '$' or '*' ) continue;
				if ( GetByPath( ResourcePath( "images/" + SafeName( image ), ".vtex" ) ) is not TextureLoader { Loaded: false } loader ) continue;
				if ( _files.TryGetValue( loader.File, out var archive ) ) files.Add( (loader.File, archive) );
			}
		}
		StopReadingAhead();
		_images = new ImageQueue( files );
	}

	internal void StopReadingAhead()
	{
		_images?.Stop();
		_images = null;
		foreach ( var archive in _archives ) archive.Trim();
	}
}
