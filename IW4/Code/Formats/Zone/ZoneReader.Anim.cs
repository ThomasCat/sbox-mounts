namespace IW4.Formats;

/// <summary>One bone's keys in an animation. Frames are key frame numbers; values are 4 (rotation) or 3 floats a key.</summary>
public sealed class AnimTrack
{
	public string Bone;
	public int[] RotationFrames;
	public float[] Rotations;
	public int[] TranslationFrames;
	public float[] Translations;
}

public sealed class AnimData
{
	public string Name;
	/// <summary>The number of the last frame.</summary>
	public int FrameCount;
	public float FrameRate;
	public bool Loop;
	public List<AnimTrack> Tracks = [];
	/// <summary>Named events at a fraction of the animation's length.</summary>
	public List<(string Name, float Time)> Notifies = [];
	/// <summary>How the animation carries whoever plays it: where it has moved to and turned to since its start, or null for one that stays put.</summary>
	public AnimTrack Motion;

	/// <summary>Seconds it lasts at its own rate.</summary>
	public float Length => FrameCount <= 0 ? 0 : FrameCount / (FrameRate > 0 ? FrameRate : 30);

	/// <summary>A track's rotation at a frame as x, y, z, w; false if the track has none.</summary>
	public static bool Rotation( AnimTrack track, float frame, Span<float> result )
	{
		if ( track.RotationFrames is null ) return false;
		Find( track.RotationFrames, frame, out int a, out int b, out float t );
		float dot = 0;
		for ( int k = 0; k < 4; k++ ) dot += track.Rotations[a * 4 + k] * track.Rotations[b * 4 + k];
		float sign = dot < 0 ? -1 : 1, length = 0;
		for ( int k = 0; k < 4; k++ )
		{
			result[k] = track.Rotations[a * 4 + k] * (1 - t) + track.Rotations[b * 4 + k] * t * sign;
			length += result[k] * result[k];
		}
		length = MathF.Sqrt( length );
		if ( length < 1e-6f ) { result[0] = result[1] = result[2] = 0; result[3] = 1; return true; }
		for ( int k = 0; k < 4; k++ ) result[k] /= length;
		return true;
	}

	/// <summary>A track's translation at a frame; false if the track has none.</summary>
	public static bool Translation( AnimTrack track, float frame, Span<float> result )
	{
		if ( track.TranslationFrames is null ) return false;
		Find( track.TranslationFrames, frame, out int a, out int b, out float t );
		for ( int k = 0; k < 3; k++ ) result[k] = track.Translations[a * 3 + k] * (1 - t) + track.Translations[b * 3 + k] * t;
		return true;
	}

	static void Find( int[] frames, float frame, out int a, out int b, out float t )
	{
		a = 0;
		while ( a + 1 < frames.Length && frames[a + 1] <= frame ) a++;
		b = Math.Min( a + 1, frames.Length - 1 );
		int span = frames[b] - frames[a];
		t = span <= 0 ? 0 : Math.Clamp( (frame - frames[a]) / span, 0, 1 );
	}
}

public static partial class ZoneReader
{
	/// <summary>
	/// XAnimParts (0x88). Bones are grouped by how their rotation is stored (none, about Z only, full, then the two again as
	/// a single value), in bone order; then by how their translation is stored (byte keys, short keys, a single value,
	/// none), each naming its bone with a byte. The values come from several streams read front to back. Rotations are
	/// shorts scaled by 1/32767, and translation keys are scaled by a range and added to a minimum.
	/// </summary>
	public static AnimData ReadAnim( Zone zone, uint anim )
	{
		var data = new AnimData
		{
			Name = NameOf( zone, XAssetType.XAnim, anim ),
			FrameCount = zone.U16( anim + 0x12 ),
			Loop = (zone.U8( anim + 0x14 ) & 1) != 0,
			FrameRate = zone.F32( anim + 0x2C ),
		};

		data.Motion = ReadMotion( zone, zone.U32( anim + 0x80 ), data.FrameCount );

		int boneCount = zone.U8( anim + 0x1E );
		uint names = zone.U32( anim + 0x38 );
		if ( boneCount == 0 || !zone.IsValid( names, 2 * boneCount ) ) return data;
		for ( uint i = 0; i < boneCount; i++ )
			data.Tracks.Add( new AnimTrack { Bone = zone.ScriptString( zone.U16( names + i * 2 ) ) ?? "" } );

		var streams = new Streams( zone, anim );
		try
		{
			int bone = 0;
			bone += zone.U8( anim + 0x15 );
			for ( int i = zone.U8( anim + 0x16 ); i > 0 && bone < boneCount; i-- ) Rotations( data.Tracks[bone++], streams, 2 );
			for ( int i = zone.U8( anim + 0x17 ); i > 0 && bone < boneCount; i-- ) Rotations( data.Tracks[bone++], streams, 4 );
			for ( int i = zone.U8( anim + 0x18 ); i > 0 && bone < boneCount; i-- ) Single( data.Tracks[bone++], streams, 2 );
			for ( int i = zone.U8( anim + 0x19 ); i > 0 && bone < boneCount; i-- ) Single( data.Tracks[bone++], streams, 4 );

			for ( int size = 1; size <= 2; size++ )
			{
				for ( int i = zone.U8( anim + 0x19 + (uint)size ); i > 0; i-- )
				{
					var track = data.Tracks[Math.Min( streams.Byte(), boneCount - 1 )];
					var frames = streams.KeyFrames();
					var range = new float[6];
					for ( int k = 0; k < 6; k++ ) range[k] = streams.Float();
					track.TranslationFrames = frames;
					track.Translations = new float[frames.Length * 3];
					for ( int k = 0; k < frames.Length * 3; k++ )
						track.Translations[k] = (size == 1 ? streams.RandomByte() : streams.RandomShort()) * range[3 + k % 3] + range[k % 3];
				}
			}

			for ( int i = zone.U8( anim + 0x1C ); i > 0; i-- )
			{
				var track = data.Tracks[Math.Min( streams.Byte(), boneCount - 1 )];
				track.TranslationFrames = [0];
				track.Translations = [streams.Float(), streams.Float(), streams.Float()];
			}
		}
		catch ( IndexOutOfRangeException )
		{
			// a stream ran short: keep what was read
		}

		// notifies: a script string and the time as a fraction of the animation
		int notifyCount = zone.U8( anim + 0x1F );
		uint notifies = zone.U32( anim + 0x78 );
		if ( notifyCount > 0 && zone.IsValid( notifies, 8 * notifyCount ) )
		{
			for ( uint i = 0; i < notifyCount; i++ )
			{
				var name = zone.ScriptString( zone.U16( notifies + i * 8 ) );
				if ( !string.IsNullOrEmpty( name ) ) data.Notifies.Add( (name, zone.F32( notifies + i * 8 + 4 )) );
			}
		}
		return data;
	}

	/// <summary>
	/// XAnimDeltaPart (0x18): where the animation carries its player, as a translation stored like a bone's and a rotation
	/// about Z or a full one. Each is a count of keys less one, then either the one value or the keys' frames and a pointer
	/// to their values.
	/// </summary>
	static AnimTrack ReadMotion( Zone zone, uint delta, int frameCount )
	{
		if ( !zone.IsValid( delta, 0x18 ) ) return null;
		var track = new AnimTrack { Bone = "" };
		int[] Frames( uint at, int keys ) =>
			Enumerable.Range( 0, keys ).Select( i => frameCount < 256 ? zone.U8( at + (uint)i ) : (int)zone.U16( at + (uint)i * 2 ) ).ToArray();

		if ( zone.U32( delta ) is var move && zone.IsValid( move, 0x14 ) )
		{
			int keys = zone.U16( move ) + 1;
			if ( keys == 1 )
			{
				track.TranslationFrames = [0];
				track.Translations = [zone.F32( move + 8 ), zone.F32( move + 0xC ), zone.F32( move + 0x10 )];
			}
			else if ( zone.U32( move + 0x20 ) is var values && zone.IsValid( values, keys * 3 ) )
			{
				bool small = zone.U8( move + 2 ) != 0;
				track.TranslationFrames = Frames( move + 0x28, keys );
				track.Translations = new float[keys * 3];
				for ( uint i = 0; i < keys * 3; i++ )
					track.Translations[i] = (small ? zone.U8( values + i ) : zone.U16( values + i * 2 )) * zone.F32( move + 0x14 + i % 3 * 4 ) + zone.F32( move + 8 + i % 3 * 4 );
			}
		}

		bool flat = zone.IsValid( zone.U32( delta + 8 ), 0x10 );
		uint turn = zone.U32( delta + (flat ? 8u : 0x10u) );
		if ( zone.IsValid( turn, 0x10 ) )
		{
			int keys = zone.U16( turn ) + 1, parts = flat ? 2 : 4;
			uint values = keys == 1 ? turn + 8 : zone.U32( turn + 8 );
			if ( zone.IsValid( values, keys * parts * 2 ) )
			{
				track.RotationFrames = keys == 1 ? [0] : Frames( turn + 0x10, keys );
				track.Rotations = new float[keys * 4];
				for ( int i = 0; i < keys * parts; i++ )
					track.Rotations[i / parts * 4 + 4 - parts + i % parts] = zone.I16( values + (uint)i * 2 ) / 32767f;
			}
		}
		return track.TranslationFrames is null && track.RotationFrames is null ? null : track;
	}

	static void Rotations( AnimTrack track, Streams streams, int components )
	{
		var frames = streams.KeyFrames();
		track.RotationFrames = frames;
		track.Rotations = new float[frames.Length * 4];
		for ( int key = 0; key < frames.Length; key++ ) Quat( track.Rotations.AsSpan( key * 4, 4 ), streams, components, true );
	}

	static void Single( AnimTrack track, Streams streams, int components )
	{
		track.RotationFrames = [0];
		track.Rotations = new float[4];
		Quat( track.Rotations, streams, components, false );
	}

	/// <summary>Two components are a rotation about Z: its z and w.</summary>
	static void Quat( Span<float> q, Streams streams, int components, bool random )
	{
		const float scale = 1f / 32767f;
		if ( components == 2 ) { q[0] = 0; q[1] = 0; }
		for ( int k = 4 - components; k < 4; k++ ) q[k] = (random ? streams.RandomSignedShort() : streams.Short()) * scale;
	}

	/// <summary>An animation's data streams, read front to back.</summary>
	sealed class Streams
	{
		readonly Zone _zone;
		readonly bool _shortFrames;
		uint _bytes, _shorts, _floats, _randomShorts, _randomBytes, _indices;
		uint _bytesEnd, _shortsEnd, _floatsEnd, _randomShortsEnd, _randomBytesEnd, _indicesEnd;

		public Streams( Zone zone, uint anim )
		{
			_zone = zone;
			_shortFrames = zone.U16( anim + 0x12 ) >= 0x100;
			Set( ref _bytes, ref _bytesEnd, zone.U32( anim + 0x40 ), zone.U16( anim + 8 ) );
			Set( ref _shorts, ref _shortsEnd, zone.U32( anim + 0x48 ), zone.U16( anim + 0xA ) * 2 );
			Set( ref _floats, ref _floatsEnd, zone.U32( anim + 0x50 ), zone.U16( anim + 0xC ) * 4 );
			Set( ref _randomShorts, ref _randomShortsEnd, zone.U32( anim + 0x58 ), zone.I32( anim + 0x24 ) * 2 );
			Set( ref _randomBytes, ref _randomBytesEnd, zone.U32( anim + 0x60 ), zone.U16( anim + 0xE ) );
			Set( ref _indices, ref _indicesEnd, zone.U32( anim + 0x70 ), zone.I32( anim + 0x28 ) * 2 );
		}

		void Set( ref uint start, ref uint end, uint address, int length )
		{
			bool valid = length > 0 && _zone.IsValid( address, length );
			start = valid ? address : 0;
			end = valid ? address + (uint)length : 0;
		}

		uint Take( ref uint position, uint end, uint size )
		{
			if ( position == 0 || position + size > end ) throw new IndexOutOfRangeException();
			uint at = position;
			position += size;
			return at;
		}

		public int Byte() => _zone.U8( Take( ref _bytes, _bytesEnd, 1 ) );
		public int Short() => _zone.I16( Take( ref _shorts, _shortsEnd, 2 ) );
		public float Float() => _zone.F32( Take( ref _floats, _floatsEnd, 4 ) );
		public int RandomByte() => _zone.U8( Take( ref _randomBytes, _randomBytesEnd, 1 ) );
		public int RandomShort() => _zone.U16( Take( ref _randomShorts, _randomShortsEnd, 2 ) );
		public int RandomSignedShort() => _zone.I16( Take( ref _randomShorts, _randomShortsEnd, 2 ) );

		/// <summary>
		/// A key count, stored as one less, then each key's frame number: bytes in short animations, otherwise shorts,
		/// which with more than 64 keys are in the index stream behind a table of every 256th key.
		/// </summary>
		public int[] KeyFrames()
		{
			var frames = new int[(ushort)Short() + 1];
			if ( !_shortFrames )
			{
				for ( int i = 0; i < frames.Length; i++ ) frames[i] = Byte();
			}
			else if ( frames.Length <= 0x40 )
			{
				for ( int i = 0; i < frames.Length; i++ ) frames[i] = (ushort)Short();
			}
			else
			{
				Take( ref _shorts, _shortsEnd, (uint)(((frames.Length - 2) >> 8) + 2) * 2 );
				for ( int i = 0; i < frames.Length; i++ ) frames[i] = _zone.U16( Take( ref _indices, _indicesEnd, 2 ) );
			}
			return frames;
		}
	}
}
