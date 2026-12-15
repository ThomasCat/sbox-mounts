namespace IWEngine.Formats;

/// <summary>
/// The .iwi formats 6 to 10, which the game packs as wavelets (Wavelet_DecompressLevel). The smallest levels are stored
/// plain; each larger one is made from the one before it, with every pixel split into a block of four by three
/// differences. The differences are prefix codes in a stream of bits, lowest bit first.
/// </summary>
static class Wavelet
{
	/// <summary>The largest level as stored, its channels in the file's order, or null for data that ends early.</summary>
	public static byte[] Decode( ReadOnlySpan<byte> data, int width, int height, int channels, bool mips )
	{
		int levels = 1;
		if ( mips ) while ( Math.Max( width, height ) >> levels > 0 ) levels++;

		var bits = new Bits( data );
		byte[] parent = null;
		for ( int level = levels - 1; level >= 0; level-- )
		{
			int w = Math.Max( 1, width >> level ), h = Math.Max( 1, height >> level );
			var pixels = new byte[w * h * channels];
			if ( w <= 1 || h <= 1 || parent is null )
			{
				for ( int i = 0; i < pixels.Length; i++ ) pixels[i] = (byte)bits.Read( 8 );
			}
			else
			{
				Split( ref bits, parent, pixels, w, h, channels );
			}
			if ( bits.Ended ) return null;
			parent = pixels;
		}
		return parent;
	}

	static void Split( ref Bits bits, byte[] parent, byte[] pixels, int w, int h, int channels )
	{
		// the level before was rounded, or packed on its own, and is put right first
		if ( bits.Read( 1 ) != 0 )
		{
			for ( int i = 0; i < w * h / 4 * channels; i++ ) parent[i] += (byte)bits.Code( Alpha, 9, 255 );
		}

		int row = w * channels, from = 0;
		Span<int> first = stackalloc int[3], delta = stackalloc int[3];
		for ( int y = 0; y + 1 < h; y += 2 )
		{
			for ( int x = 0; x + 1 < w; x += 2, from += channels )
			{
				for ( int c = 0; c < channels; c++ )
				{
					int round = bits.Read( 1 );
					bool lone = channels == 1 || c == 3 || (channels == 2 && c == 1);
					bool relative = channels >= 3 && c is 1 or 2;
					for ( int k = 0; k < 3; k++ )
					{
						delta[k] = lone ? bits.Code( Alpha, 9, 255 )
							: relative ? first[k] + bits.Code( RedGreen, 10, 510 )
							: bits.Code( Blue, 9, 255 );
						if ( c == 0 ) first[k] = delta[k];
					}

					int twice = parent[from + c] * 2, at = y * row + x * channels + c;
					pixels[at] = (byte)(round + ((twice + delta[0] + delta[1] + delta[2]) >> 1));
					pixels[at + channels] = (byte)((twice + delta[0] - delta[1] - delta[2]) >> 1);
					pixels[at + row] = (byte)((twice - delta[0] + delta[1] - delta[2]) >> 1);
					pixels[at + row + channels] = (byte)((twice - delta[0] - delta[1] + delta[2]) >> 1);
				}
			}
		}
	}

	ref struct Bits( ReadOnlySpan<byte> data )
	{
		readonly ReadOnlySpan<byte> _data = data;
		int _at;

		public readonly bool Ended => _at > _data.Length * 8;

		readonly int Peek( int count )
		{
			int at = _at >> 3, value = 0;
			for ( int i = 0; i < 3; i++ ) if ( at + i < _data.Length ) value |= _data[at + i] << (i * 8);
			return (value >> (_at & 7)) & ((1 << count) - 1);
		}

		public int Read( int count )
		{
			int value = Peek( count );
			_at += count;
			return value;
		}

		/// <summary>The next coded number; one the table has no code for is written out after an escape.</summary>
		public int Code( short[] table, int plainBits, int plainOffset )
		{
			int entry = Peek( 12 ) * 2;
			_at += table[entry + 1];
			return table[entry] == Escape ? Read( plainBits ) - plainOffset : table[entry];
		}
	}

	const short Escape = short.MinValue;

	/// <summary>
	/// A value and a length for every twelve bits that may come next. The codes are given as value, code and length; the
	/// same value below zero has the code with its last bit set.
	/// </summary>
	static short[] BuildTable( int escape, int escapeLength, int[] codes )
	{
		var table = new short[4096 * 2];
		void Add( int value, int code, int length )
		{
			for ( int i = code; i < 4096; i += 1 << length ) (table[i * 2], table[i * 2 + 1]) = ((short)value, (short)length);
		}
		Add( Escape, escape, escapeLength );
		for ( int i = 0; i < codes.Length; i += 3 )
		{
			Add( codes[i], codes[i + 1], codes[i + 2] );
			if ( codes[i] != 0 ) Add( -codes[i], codes[i + 1] | 1 << (codes[i + 2] - 1), codes[i + 2] );
		}
		return table;
	}

	// the codes of a lone channel and of alpha
	static readonly short[] Alpha = BuildTable( 0, 4, [
		0,1,1, 1,2,4, 2,12,5, 3,22,6, 4,24,6, 5,46,7, 6,52,7, 7,4,7, 8,126,8, 9,30,8, 10,102,8, 11,6,8, 12,20,8, 13,104,8,
		14,8,8, 15,72,8, 16,222,9, 17,142,9, 18,198,9, 19,70,9, 20,84,9, 21,228,9, 22,164,9, 23,40,9, 24,168,9, 25,318,10, 26,350,10, 27,462,10,
		28,78,10, 29,14,10, 30,294,10, 31,38,10, 32,190,10, 33,212,10, 34,356,10, 35,100,10, 36,292,10, 37,36,10, 38,958,11, 39,446,11, 40,574,11, 41,62,11,
		42,606,11, 43,94,11, 44,718,11, 45,846,11, 46,782,11, 47,678,11, 48,206,11, 49,270,11, 50,166,11, 64,334,11, 127,422,10, 128,468,10,
	] );

	// how far red and green are from blue
	static readonly short[] RedGreen = BuildTable( 104, 7, [
		0,3,2, 1,2,3, 2,1,4, 3,13,5, 4,4,5, 5,21,6, 6,12,6, 7,16,6, 8,37,7, 9,28,7, 10,24,7, 11,32,7, 12,69,8, 13,124,8,
		14,56,8, 15,72,8, 16,64,8, 17,133,9, 18,188,9, 19,248,9, 20,168,9, 21,136,9, 22,128,9, 23,261,10, 24,316,10, 25,60,10, 26,120,10, 27,296,10,
		28,264,10, 29,256,10, 30,0,10, 31,5,11, 32,888,11, 33,376,11, 34,552,11, 35,40,11, 36,520,11, 37,8,11, 38,1541,12, 39,517,12,
	] );

	// the codes of the first of several channels
	static readonly short[] Blue = BuildTable( 60, 6, [
		0,1,3, 1,7,5, 2,5,5, 3,10,5, 4,4,5, 5,31,6, 6,11,6, 7,3,6, 8,30,6, 9,6,6, 10,2,6, 11,24,6, 12,0,6, 13,15,7,
		14,27,7, 15,61,7, 16,45,7, 17,46,7, 18,22,7, 19,18,7, 20,44,7, 21,40,7, 22,48,7, 23,47,8, 24,59,8, 25,51,8, 26,19,8, 27,29,8,
		28,13,8, 29,14,8, 30,114,8, 31,92,8, 32,76,8, 33,72,8, 34,8,8, 35,239,9, 36,251,9, 37,123,9, 38,211,9, 39,221,9, 40,205,9, 41,206,9,
		42,246,9, 43,118,9, 44,54,9, 45,50,9, 46,28,9, 47,12,9, 48,80,9, 49,144,9, 50,367,10, 51,499,10, 52,371,10, 53,339,10, 54,349,10, 55,93,10,
		56,77,10, 57,78,10, 58,438,10, 59,434,10, 60,412,10, 61,156,10, 62,140,10, 63,464,10, 64,272,10, 65,16,10, 66,111,11, 67,755,11, 68,627,11, 69,115,11,
		70,83,11, 71,845,11, 72,846,11, 73,334,11, 74,694,11, 75,182,11, 76,690,11, 77,178,11, 78,908,11, 79,396,11, 80,720,11, 81,208,11, 82,1647,12, 83,623,12,
		84,1267,12, 85,243,12, 86,1619,12, 87,595,12, 88,1357,12, 89,333,12,
	] );
}
