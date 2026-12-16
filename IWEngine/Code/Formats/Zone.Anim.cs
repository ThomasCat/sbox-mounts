namespace IWEngine.Formats;

// The same from Call of Duty 4 to World at War; later games read their own.
public abstract partial class Zone
{
	/// <summary>
	/// XAnimParts (0x58). Bones are grouped by how their rotation is stored (none, about Z only, full, then the two again as
	/// a single value), in bone order; then by how their translation is stored (byte keys, short keys, a single value,
	/// none), each naming its bone with a byte. The values come from several streams read front to back. Rotations are
	/// shorts scaled by 1/32767, and translation keys are scaled by a range and added to a minimum.
	/// </summary>
	public virtual AnimData ReadAnim( uint anim )
	{
		var data = new AnimData
		{
			Name = NameOf( XAssetType.XAnim, anim ),
			FrameCount = U16( anim + 0xE ),
			Loop = U8( anim + 0x10 ) != 0,
			FrameRate = F32( anim + 0x28 ),
		};

		data.Motion = ReadMotion( U32( anim + 0x54 ), data.FrameCount );

		int boneCount = U8( anim + 0x1B );
		uint names = U32( anim + 0x30 );
		if ( boneCount == 0 || !IsValid( names, 2 * boneCount ) ) return data;
		for ( uint i = 0; i < boneCount; i++ )
			data.Tracks.Add( new AnimTrack { Bone = ScriptString( U16( names + i * 2 ) ) ?? "" } );

		var streams = new Streams( this, anim );
		try
		{
			int bone = 0;
			bone += U8( anim + 0x12 );
			for ( int i = U8( anim + 0x13 ); i > 0 && bone < boneCount; i-- ) Rotations( data.Tracks[bone++], streams, 2 );
			for ( int i = U8( anim + 0x14 ); i > 0 && bone < boneCount; i-- ) Rotations( data.Tracks[bone++], streams, 4 );
			for ( int i = U8( anim + 0x15 ); i > 0 && bone < boneCount; i-- ) Single( data.Tracks[bone++], streams, 2 );
			for ( int i = U8( anim + 0x16 ); i > 0 && bone < boneCount; i-- ) Single( data.Tracks[bone++], streams, 4 );

			for ( int size = 1; size <= 2; size++ )
			{
				for ( int i = U8( anim + 0x16 + (uint)size ); i > 0; i-- )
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

			for ( int i = U8( anim + 0x19 ); i > 0; i-- )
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
		int notifyCount = U8( anim + 0x1C );
		uint notifies = U32( anim + 0x50 );
		if ( notifyCount > 0 && IsValid( notifies, 8 * notifyCount ) )
		{
			for ( uint i = 0; i < notifyCount; i++ )
			{
				var name = ScriptString( U16( notifies + i * 8 ) );
				if ( !string.IsNullOrEmpty( name ) ) data.Notifies.Add( (name, F32( notifies + i * 8 + 4 )) );
			}
		}
		return data;
	}

	/// <summary>
	/// XAnimDeltaPart: where the animation carries its player, as a translation stored like a bone's and a rotation about Z.
	/// Each is a count of keys less one, then either the one value or the keys' frames and a pointer to their values.
	/// </summary>
	AnimTrack ReadMotion( uint delta, int frameCount )
	{
		if ( !IsValid( delta, 8 ) ) return null;
		var track = new AnimTrack { Bone = "" };
		uint indexSize = frameCount < 256 ? 1u : 2u;
		int[] Frames( uint at, int keys )
		{
			var frames = new int[keys];
			for ( uint i = 0; i < keys; i++ ) frames[i] = indexSize == 1 ? U8( at + i ) : U16( at + i * 2 );
			return frames;
		}

		if ( U32( delta ) is var move && IsValid( move, 16 ) )
		{
			int keys = U16( move ) + 1;
			if ( keys == 1 )
			{
				track.TranslationFrames = [0];
				track.Translations = [F32( move + 4 ), F32( move + 8 ), F32( move + 12 )];
			}
			else if ( U32( move + 0x1C ) is var values && IsValid( values, keys * 3 ) )
			{
				bool small = U8( move + 2 ) != 0;
				track.TranslationFrames = Frames( move + 0x20, keys );
				track.Translations = new float[keys * 3];
				for ( uint i = 0; i < keys * 3; i++ )
					track.Translations[i] = (small ? U8( values + i ) : U16( values + i * 2 )) * F32( move + 0x10 + i % 3 * 4 ) + F32( move + 4 + i % 3 * 4 );
			}
		}

		if ( U32( delta + 4 ) is var turn && IsValid( turn, 8 ) )
		{
			int keys = U16( turn ) + 1;
			uint values = keys == 1 ? turn + 4 : U32( turn + 4 );
			if ( IsValid( values, keys * 4 ) )
			{
				track.RotationFrames = keys == 1 ? [0] : Frames( turn + 8, keys );
				track.Rotations = new float[keys * 4];
				for ( uint i = 0; i < keys; i++ )
				{
					track.Rotations[i * 4 + 2] = I16( values + i * 4 ) / 32767f;
					track.Rotations[i * 4 + 3] = I16( values + i * 4 + 2 ) / 32767f;
				}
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
			_shortFrames = zone.U16( anim + 0xE ) >= 0x100;
			Set( ref _bytes, ref _bytesEnd, zone.U32( anim + 0x34 ), zone.U16( anim + 4 ) );
			Set( ref _shorts, ref _shortsEnd, zone.U32( anim + 0x38 ), zone.U16( anim + 6 ) * 2 );
			Set( ref _floats, ref _floatsEnd, zone.U32( anim + 0x3C ), zone.U16( anim + 8 ) * 4 );
			Set( ref _randomShorts, ref _randomShortsEnd, zone.U32( anim + 0x40 ), zone.I32( anim + 0x20 ) * 2 );
			Set( ref _randomBytes, ref _randomBytesEnd, zone.U32( anim + 0x44 ), zone.U16( anim + 0xA ) );
			Set( ref _indices, ref _indicesEnd, zone.U32( anim + 0x4C ), zone.I32( anim + 0x24 ) * 2 );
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
